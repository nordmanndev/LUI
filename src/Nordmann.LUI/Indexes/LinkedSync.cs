using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Nordmann.LUI.Schema;
using Nordmann.LUI.Storage;

namespace Nordmann.LUI.Indexes;

/// <summary>
/// The sync of a <c>Linked</c> index with the table of the application (ADR-0077, extending ADR-0016): the rows are read in the order of
/// their key, <see cref="LuiSyncOptions.BatchSize"/> at a time, and each batch is written in a transaction of its own — added or
/// replaced by key, with the generation of the sync. There is no clear at the start: a search during the sync sees the old state plus
/// the batches that are committed, never an empty index. Then the entries that still carry an older generation are removed, in batches
/// too, and the search index is merged in steps; the transaction of the last step clears <c>NeedsInitialSync</c>.
/// <para>
/// <b>One sync at a time.</b> The run takes the <b>lease</b> of the index — a row of <c>lui_meta</c>: an owner and the time it expires — in
/// a short transaction of its own, and renews it in <i>every</i> transaction, in the same transaction that checks the guard and does the
/// work: a run that lost its lease finds out at its next transaction, before it writes, and stops. A lease of a run that died expires on
/// its own. The run releases it in <c>finally</c>, and only its own.
/// </para>
/// <para>
/// A run that is cancelled or fails keeps the batches it committed, removes nothing that was not removed yet, does not finish the merge,
/// and leaves <c>NeedsInitialSync</c> as it was. Running it again is always correct: it takes the next generation, writes the rows that
/// changed and gives every other indexable row that generation (ADR-0081).
/// </para>
/// </summary>
internal sealed class LinkedSync
{
    /// <summary>
    /// The pages of FTS5 that one step of the merge merges. FTS5 counts in pages of about 4 KB of the search index, and a step that
    /// merges 4,096 of them wrote some 16 MB — about the work of one batch of the default size, the order the step has to stay in so that
    /// no step holds the write lock for much longer than a batch does. Chosen from a probe on a trigram index (400,000 rows: 4,096 pages
    /// took 130–190 ms, a batch of 10,000 rows about 700 ms), and checked by <c>LongestLock</c> of the million-row run of #275 — the number
    /// is measured again there.
    /// </summary>
    internal const int DefaultMergePages = 4_096;

    /// <summary>
    /// What a sync leaves of the write-ahead log at most, unless its last transaction after a restart is larger: 4 MB (issue #342). A limit of 64 MB
    /// was measured as well and is no faster; it leaves the largest transaction of the sync beside the file, 40 MB at a million rows.
    /// </summary>
    internal const long LogLimitBytes = 4 * 1024 * 1024;

    /// <summary>How long a lease is good for without being renewed — a crashed process holds its index for no longer than this.</summary>
    internal static readonly TimeSpan LeaseDuration = TimeSpan.FromSeconds(60);

    /// <summary>FTS5's default for <c>automerge</c>: the merge a batch turns off while it loads is turned on again with it.</summary>
    private const int DefaultAutomerge = 4;

    private static long _runs;

    private readonly Database _database;
    private readonly LinkedSource _source;
    private readonly IndexGuard? _guard;
    private readonly string _owner;
    private readonly string _name;

    private long _generation;
    private bool _taken;
    private bool _notNeeded;
    private bool _released;
    private TimeSpan _longestLock;
    private int _batches;
    private long _read;
    private long _withoutText;
    private long _outOfRange;
    private long _removed;
    private long _written;
    private long _indexed;

    internal LinkedSync(Database database, LinkedSource source, IndexGuard? guard)
    {
        _database = database;
        _source = source;
        _guard = guard;
        _name = source.IndexName;

        // who holds the lease, as the exception that refuses a second sync names it: the process, the catalog, and the run — two syncs of
        // one catalog must not take each other for the owner
        _owner = $"pid{Environment.ProcessId}-{database.InstanceId}-{Interlocked.Increment(ref _runs)}";
    }

    /// <summary>Runs the sync (ADR-0077).</summary>
    /// <param name="options">The options of the sync.</param>
    /// <param name="cancellationToken">Checked between the batches and the steps.</param>
    /// <returns>What the sync did.</returns>
    internal LuiLinkedSyncReport Run(LuiSyncOptions options, CancellationToken cancellationToken) => Run(options, onlyWhenNeeded: false, cancellationToken)!;

    /// <summary>
    /// Runs the sync. With <paramref name="onlyWhenNeeded"/> it is the <b>first</b> sync that is wanted (<c>Initialize()</c>, ADR-0076): the flag
    /// <c>NeedsInitialSync</c> is read in the same transaction that takes the lease, so of two catalogs that both read "due" exactly one syncs — the
    /// other finds the flag cleared when it asks for the lease and does nothing.
    /// </summary>
    /// <param name="options">The options of the sync.</param>
    /// <param name="onlyWhenNeeded">Whether the sync runs only while the first complete sync is still due.</param>
    /// <param name="cancellationToken">Checked between the batches and the steps.</param>
    /// <returns>The report; <see langword="null"/> when <paramref name="onlyWhenNeeded"/> is set and nothing was due.</returns>
    internal LuiLinkedSyncReport? Run(LuiSyncOptions options, bool onlyWhenNeeded, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            // one connection for the whole run, as the sync of an embedded index has it (ADR-0070): the pool is not asked again for every batch
            using var writer = _database.OpenConnection();

            // the batches compare the fingerprints of the texts in SQL (ADR-0081): the function is the sync's, on its own connection
            TextHash.Register(writer);
            var limitOfTheLog = LimitTheLog(writer);
            try
            {
                Take(writer, onlyWhenNeeded);
                if (_notNeeded)
                {
                    return null;
                }

                WriteBatches(writer, options, cancellationToken);
                RemoveWhatIsOld(writer, options, cancellationToken);
                Merge(writer, options, cancellationToken);
            }
            finally
            {
                Release(writer);
                GiveTheLimitOfTheLogBack(writer, limitOfTheLog);
            }
        }
        catch (SqliteException exception) when (Database.IsReadOnlyRefusal(exception))
        {
            throw _database.ReadOnlyRefusal("writing to a linked index", _name, exception);
        }

        return Report();
    }

    // ---- the lease and the transaction -------------------------------------------------------------------------------

    /// <summary>
    /// The first transaction: the lease and the generation. A lease that is held and not expired is refused — the sync does not wait, and
    /// it has written nothing; one that is free, or expired, is taken, and the generation of this run is the next one.
    /// </summary>
    private void Take(SqliteConnection writer, bool onlyWhenNeeded)
    {
        // a sync of this catalog that ended and could not give its lease back (the write lock was busy, ADR-0092): its run is over, so
        // its lease is given back here, in the transaction that takes the new one — the index is not closed until the lease expires
        string[] abandoned = [];
        InTransaction(writer, "lease", ownsTheLease: false, (connection, transaction) =>
        {
            // read under the write lock: a sync that ends on another thread has given up on its lease before this one got the lock, or not yet
            abandoned = _database.AbandonedLeases(_name);
            foreach (var owner in abandoned)
            {
                using var release = Command(connection, transaction, SyncLease.ReleaseSql);
                release.Parameters.AddWithValue("$name", _name);
                release.Parameters.AddWithValue("$owner", owner);
                release.ExecuteNonQuery();
            }

            // the first sync of Initialize(): nothing is due any more — another sync completed it since the state was read — and nothing is taken
            if (onlyWhenNeeded && !(IndexStore.ReadNeedsInitialSync(connection, transaction, _name) ?? throw new LuiIndexNotFoundException(_name)))
            {
                _notNeeded = true;
                return;
            }

            var now = Now();
            using (var take = Command(connection, transaction, SyncLease.TakeSql))
            {
                take.Parameters.AddWithValue("$name", _name);
                take.Parameters.AddWithValue("$owner", _owner);
                take.Parameters.AddWithValue("$now", now);
                take.Parameters.AddWithValue("$expires", now + (long)LeaseDuration.TotalMilliseconds);

                // the check and the take are one statement, in the transaction that holds the write lock: no one slips in between
                if (take.ExecuteNonQuery() == 0)
                {
                    throw Refused(connection, transaction, lost: false);
                }
            }

            _taken = true;
            using var generation = Command(connection, transaction, SyncLease.GenerationSql);
            generation.Parameters.AddWithValue("$name", _name);
            _generation = (long)generation.ExecuteScalar()!;
        });

        // committed: they are given back
        _database.ForgetLeases(_name, abandoned);
    }

    /// <summary>
    /// Runs <paramref name="work"/> in a write transaction on the connection of the run, under the write lock of LUI's own writes, and
    /// tells the seam of the tests once it has committed. <b>The check and the work are one step</b> (ADR-0075): the guard is asked in the
    /// transaction, and so is the lease — a run that is not the owner of the lease any more stops here, before its first statement, and
    /// the lease is renewed again before the commit, so that a long batch does not leave the lease at the time the batch began.
    /// </summary>
    private void InTransaction(
        SqliteConnection writer,
        string phase,
        bool ownsTheLease,
        Action<SqliteConnection, SqliteTransaction> work)
    {
        using (_database.EnterWriter())
        {
            // the checkpoint takes the writer lock of SQLite while it backfills: its time is time that the sync keeps another writer out
            var checkpoint = Stopwatch.StartNew();
            ResetTheLog(writer);
            var checkpointed = checkpoint.Elapsed;
            using var transaction = writer.BeginTransaction(deferred: false);

            // the begin may have waited for a lock that the application held — that is not time that the sync held it: the lock of the sync is from here
            var held = Stopwatch.StartNew();

            _guard?.Check(writer, transaction);
            if (ownsTheLease)
            {
                Renew(writer, transaction, throwWhenLost: true);
            }

            work(writer, transaction);
            if (ownsTheLease)
            {
                Renew(writer, transaction, throwWhenLost: false);
            }

            transaction.Commit();
            var lockTime = checkpointed + held.Elapsed;
            if (lockTime > _longestLock)
            {
                _longestLock = lockTime;
            }
        }

        _database.AfterSyncTransaction?.Invoke(phase);
    }

    /// <summary>
    /// Gives the write-ahead log back before a transaction of the sync begins (ADR-0077): a checkpoint that backfills the log and starts it over.
    /// SQLite starts a log over only when the connection that begins to write has read nothing from it — every frame is backfilled — and no
    /// reader holds it; the checkpoint at the commit of the transaction before is not enough once another writer has committed between that
    /// checkpoint and this begin, or a reader met it: then the log is not started over, the transaction appends to it, and beside a busy
    /// application the file grows by a batch at a time. Done right before the begin, in the same hold of the gate, the window is a few
    /// microseconds. <b>Best effort and never a wait</b>: the busy timeout is 0 for this one statement — a reader, or a writer, that is in the way
    /// leaves the log as it is and the sync goes on; a long reader of the application is not made to hold up a sync by five seconds a batch.
    /// A file that is not in write-ahead logging has nothing to do.
    /// <para>
    /// <c>RESTART</c> and not <c>TRUNCATE</c> (issue #342): the file is not cut to nothing and grown again for every transaction. The
    /// limit of the run (<see cref="LimitTheLog"/>) cuts it instead, at the commit of the transaction that begins here, to
    /// <see cref="LogLimitBytes"/> or to that transaction if it is larger. Measured at a million rows, six runs a way: a sync is 6 to 9
    /// per cent faster, the largest log and the longest lock are the same, and up to <see cref="LogLimitBytes"/> of log stay beside
    /// the file where <c>TRUNCATE</c> left none.
    /// </para>
    /// </summary>
    private void ResetTheLog(SqliteConnection writer)
    {
        try
        {
            Execute(writer, null, "PRAGMA busy_timeout = 0;");
        }
        catch (SqliteException)
        {
            // the timeout was not changed, and nothing is asked of the log: the transaction that begins says what is wrong with the file
            return;
        }

        try
        {
            using var checkpoint = writer.CreateCommand();
            checkpoint.CommandText = "PRAGMA wal_checkpoint(RESTART);";
            using var result = checkpoint.ExecuteReader();
            while (result.Read())
            {
                // (busy, frames in the log, frames backfilled): a busy 1 is the answer "not now" — nothing else is asked of it
            }
        }
        catch (SqliteException)
        {
            // the log is somebody else's business this time: a transaction that begins and finds the lock busy says so itself
        }

        try
        {
            Execute(writer, null, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"PRAGMA busy_timeout = {_database.BusyTimeoutMilliseconds};"));
        }
        catch (SqliteException)
        {
            // a connection that is left with a timeout of 0 must not go back to the pool as a configured one — the pool does not give it its pragmas again
            SqliteConnection.ClearPool(writer);
        }
    }

    /// <summary>
    /// Sets the size that the write-ahead log is cut to for the connection of the run, and returns the one the connection had: a log that
    /// is started over (<see cref="ResetTheLog"/>) keeps the size of its largest transaction otherwise. It is a setting of the connection
    /// and not of the file — <see cref="GiveTheLimitOfTheLogBack"/> takes it back before the connection returns to the pool (ADR-0066).
    /// Best effort: a connection that does not answer keeps what it has, and the transaction that begins says what is wrong.
    /// </summary>
    /// <returns>The limit the connection had; <see langword="null"/> when it was not changed.</returns>
    private static long? LimitTheLog(SqliteConnection writer)
    {
        try
        {
            using var read = Command(writer, null, "PRAGMA journal_size_limit;");
            var before = Convert.ToInt64(read.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
            SetTheLimitOfTheLog(writer, LogLimitBytes);
            return before;
        }
        catch (SqliteException)
        {
            return null;
        }
    }

    /// <summary>
    /// Puts the limit of the log back to what the connection had: <c>finally</c> of the run. A connection that keeps the limit of the
    /// sync must not go back to the pool as a configured one — the pool does not give it its pragmas again.
    /// </summary>
    private static void GiveTheLimitOfTheLogBack(SqliteConnection writer, long? before)
    {
        if (before is not { } limit)
        {
            return;
        }

        try
        {
            SetTheLimitOfTheLog(writer, limit);
        }
        catch (Exception exception) when (exception is SqliteException or InvalidOperationException or ObjectDisposedException)
        {
            SqliteConnection.ClearPool(writer);
        }
    }

    private static void SetTheLimitOfTheLog(SqliteConnection writer, long bytes)
    {
        // the pragma answers with the limit it set: read to the end, as a statement that is not stepped to its end is not done
        using var set = Command(writer, null, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"PRAGMA journal_size_limit = {bytes};"));
        using var answer = set.ExecuteReader();
        while (answer.Read())
        {
            // nothing is asked of the answer
        }
    }

    /// <summary>
    /// Sets the expiry of the lease to a lease duration from now, if the run still owns it — one statement that checks and renews. The first
    /// call of a transaction throws when the run does not own it; the one before the commit leaves the answer to the next transaction.
    /// </summary>
    private void Renew(SqliteConnection connection, SqliteTransaction transaction, bool throwWhenLost)
    {
        using var renew = Command(connection, transaction, SyncLease.RenewSql);
        renew.Parameters.AddWithValue("$name", _name);
        renew.Parameters.AddWithValue("$owner", _owner);
        renew.Parameters.AddWithValue("$expires", Now() + (long)LeaseDuration.TotalMilliseconds);
        if (renew.ExecuteNonQuery() == 0 && throwWhenLost)
        {
            throw Refused(connection, transaction, lost: true);
        }
    }

    /// <summary>
    /// The exception for a lease that is not the run's: the holder as the transaction sees it. An index that is not there any more is the
    /// exception of the guard — it names the index — and not a lease.
    /// </summary>
    private LuiException Refused(SqliteConnection connection, SqliteTransaction transaction, bool lost)
    {
        using var read = Command(connection, transaction, SyncLease.ReadSql);
        read.Parameters.AddWithValue("$name", _name);
        using var reader = read.ExecuteReader();
        if (!reader.Read())
        {
            return new LuiIndexNotFoundException(_name);
        }

        var owner = reader.IsDBNull(0) ? null : reader.GetString(0);
        DateTimeOffset? expires = owner is null || reader.IsDBNull(1) ? null : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(1));
        return new LuiSyncInProgressException(_name, owner, expires, lost);
    }

    /// <summary>
    /// Gives the lease back, if the run still holds it: <c>finally</c> of the run, also after a cancellation and a failure. A lease that
    /// cannot be released — the file is busy, the catalog is gone — expires on its own; that is no reason to hide the exception that ended
    /// the sync.
    /// </summary>
    private void Release(SqliteConnection writer)
    {
        if (!_taken || _released)
        {
            return;
        }

        try
        {
            using (_database.EnterWriter())
            {
                using var transaction = writer.BeginTransaction(deferred: false);
                ReleaseIn(writer, transaction);
                transaction.Commit();
                _released = true;
            }
        }
        catch (Exception exception) when (exception is SqliteException or InvalidOperationException or ObjectDisposedException)
        {
            // it expires: a sync that does not renew it loses it after LeaseDuration — and the next sync of this catalog gives it back first
            _database.AbandonLease(_name, _owner);
        }
    }

    private void ReleaseIn(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var release = Command(connection, transaction, SyncLease.ReleaseSql);
        release.Parameters.AddWithValue("$name", _name);
        release.Parameters.AddWithValue("$owner", _owner);
        release.ExecuteNonQuery();
    }

    private long Now() => _database.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds();

    // ---- the batches -----------------------------------------------------------------------------------------------

    private void WriteBatches(SqliteConnection writer, LuiSyncOptions options, CancellationToken cancellationToken)
    {
        // from the smallest key on, a batch of rows of the table at a time; a key out of range is left out by the statements and counted
        var last = _source.BeforeTheFirstKey;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            BatchResult batch = null!;
            InTransaction(writer, "batch", ownsTheLease: true, (connection, transaction) => batch = WriteBatch(connection, transaction, last, options.BatchSize, cancellationToken));

            // a batch that read no row can still drop the entry a refresh wrote for a row that is gone
            _written += batch.Written;
            _removed += batch.Dropped;
            if (batch.Read > 0)
            {
                _batches++;
                _read += batch.Read;
                _withoutText += batch.WithoutText;
                _outOfRange += batch.OutOfRange;
                options.Progress?.Report(Progress(merged: false));
            }

            if (batch.Upper is not { } upper)
            {
                // the last batch is written: the rows the batches never read, because they have no key
                CountRowsWithoutAKey(writer);
                return;
            }

            last = upper;
        }
    }

    /// <summary>
    /// The rows that have a text and no key the index can hold, where the batches do not read them (text keys: a key that is <c>NULL</c>,
    /// empty or not a text). They are left out like a key out of range, and counted with them. A read of its own, outside the batches.
    /// </summary>
    private void CountRowsWithoutAKey(SqliteConnection writer)
    {
        if (_source.RowsWithoutAKeySql is not { } sql)
        {
            return;
        }

        using var count = Command(writer, null, sql);
        _outOfRange += (long)count.ExecuteScalar()!;
    }

    /// <summary>One batch: the rows with a key in <c>(from, upper]</c> — <c>upper</c> is the key that ends a batch of <paramref name="size"/> rows.</summary>
    private BatchResult WriteBatch(SqliteConnection connection, SqliteTransaction transaction, LinkedKey from, int size, CancellationToken cancellationToken)
    {
        // the key that ends the batch, if the table has more rows than the batch — and the one after it, to know that there is a next batch
        LinkedKey? upper = null;
        using (var end = Command(connection, transaction, _source.ChunkEndSql))
        {
            end.Parameters.AddWithValue("$from", from.Value);
            end.Parameters.AddWithValue("$size", size);
            using var keys = end.ExecuteReader();
            if (keys.Read())
            {
                var boundary = _source.ReadKey(keys, 0);
                upper = keys.Read() ? boundary : null;
            }
        }

        var to = upper?.Value ?? _source.EndOfTheKeys;
        long read, withoutText, outOfRange;
        using (var rows = Command(connection, transaction, _source.BatchRowsSql))
        {
            rows.Parameters.AddWithValue("$from", from.Value);
            rows.Parameters.AddWithValue("$to", to);
            using var reader = rows.ExecuteReader();
            reader.Read();
            (read, withoutText, outOfRange) = (reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2));
        }

        // a batch that read no row still runs: the range can hold the entry that a refresh wrote for a row that is gone now
        // FTS5 does not merge while the batch loads — one merge at the end, in steps — and the setting is back before the commit
        Execute(connection, transaction, _source.AutomergeSql(0));
        long dropped = 0, written = 0;
        foreach (var sql in new[] { _source.BatchDropUnreachedFtsSql, _source.BatchDropUnreachedEntriesSql, _source.BatchChangedSql, _source.BatchDropReplacedSql, _source.BatchEntriesSql, _source.BatchKeepSql, _source.BatchSearchSql, _source.BatchForgetPendingSql, _source.BatchClearChangedSql })
        {
            cancellationToken.ThrowIfCancellationRequested();
            using (var statement = Command(connection, transaction, sql))
            {
                statement.Parameters.AddWithValue("$from", from.Value);
                statement.Parameters.AddWithValue("$to", to);
                if (sql.Contains("$gen", StringComparison.Ordinal))
                {
                    statement.Parameters.AddWithValue("$gen", _generation);
                }

                statement.ExecuteNonQuery();
            }

            // what the batch removed and what it writes, for the report (issue #335): the dictionary is rebuilt only when it was more than nothing
            if (string.Equals(sql, _source.BatchDropUnreachedEntriesSql, StringComparison.Ordinal))
            {
                dropped = Count(connection, transaction, LinkedSource.ChangesSql);
            }
            else if (string.Equals(sql, _source.BatchChangedSql, StringComparison.Ordinal))
            {
                written = Count(connection, transaction, _source.BatchChangedCountSql);
            }
        }

        Execute(connection, transaction, _source.AutomergeSql(DefaultAutomerge));
        return new BatchResult(upper, read, withoutText, outOfRange, written, dropped);
    }

    // ---- the removal ------------------------------------------------------------------------------------------------

    /// <summary>
    /// Removes the entries that carry an older generation than this sync's — the rows that are in the index and not in the table any more
    /// — in batches of <see cref="LuiSyncOptions.BatchSize"/>, each in a transaction of its own. It starts when every batch of rows is
    /// written: until then nothing of the previous state goes, so a sync that is cancelled leaves the index as it was plus what it wrote.
    /// </summary>
    private void RemoveWhatIsOld(SqliteConnection writer, LuiSyncOptions options, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var removed = 0;
            InTransaction(writer, "removal", ownsTheLease: true, (connection, transaction) => removed = RemoveBatch(connection, transaction, options.BatchSize, cancellationToken));
            _removed += removed;
            if (removed > 0)
            {
                options.Progress?.Report(Progress(merged: false));
            }

            if (removed < options.BatchSize)
            {
                return;
            }
        }
    }

    private int RemoveBatch(SqliteConnection connection, SqliteTransaction transaction, int size, CancellationToken cancellationToken)
    {
        // a delete writes into the search index, and with FTS5's own merge on, the commit of the batch can merge the segments of the whole
        // index in this one transaction: it is off while the sync runs — the removal included — and back on before the commit; the merge is
        // the business of the steps at the end
        Execute(connection, transaction, _source.AutomergeSql(0));
        var stale = new List<long>(Math.Min(size, 10_000));
        using (var select = Command(connection, transaction, _source.StaleEntriesSql))
        {
            select.Parameters.AddWithValue("$gen", _generation);
            select.Parameters.AddWithValue("$n", size);
            using var reader = select.ExecuteReader();
            while (reader.Read())
            {
                stale.Add(reader.GetInt64(0));
            }
        }

        using var remove = Command(connection, transaction, _source.RemoveStaleSql);
        var id = remove.Parameters.Add("$id", SqliteType.Integer);
        foreach (var key in stale)
        {
            cancellationToken.ThrowIfCancellationRequested();
            id.Value = key;
            remove.ExecuteNonQuery();
        }

        Execute(connection, transaction, _source.AutomergeSql(DefaultAutomerge));
        return stale.Count;
    }

    // ---- the merge --------------------------------------------------------------------------------------------------

    /// <summary>
    /// Merges the search index in steps, each in a transaction of its own, instead of one <c>optimize</c>, which over a large index is one
    /// long write transaction — down to one segment, as <c>optimize</c> leaves it: every segment that is left is one more look-up for every
    /// query (issue #298). The <b>first</b> step gives FTS5 a negative number (<c>'merge', -N</c>): it puts the segments into one merge.
    /// Every later step gives a positive one (<c>'merge', N</c>), which goes on with that merge until it is done — with <c>usermerge</c> 2,
    /// set by the first step, so that a level of two or three segments that another writer (a refresh, <c>ApplyPending</c>) commits
    /// beside it is merged too and is never taken for "nothing left" while the merge is unfinished. A negative number on every step can
    /// start the merge over when another writer commits a segment between two steps (reviews of #315); a positive one goes on with it and
    /// leaves at most one segment of the writer per level beside it. The step that finds nothing
    /// left is the last one of the sync: in its transaction the sync is complete — <c>NeedsInitialSync</c> is cleared, the lease is
    /// released — or none of it is.
    /// </summary>
    private void Merge(SqliteConnection writer, LuiSyncOptions options, CancellationToken cancellationToken)
    {
        var pages = _database.MergePages ?? DefaultMergePages;
        var first = true;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var done = false;
            InTransaction(writer, "merge", ownsTheLease: true, (connection, transaction) =>
            {
                if (first)
                {
                    // the positive steps merge a level from two segments on: a few segments that other writers commit beside the merge
                    // the first step began do not end it early (one rare case aside: a merge of a single segment beside a single new one)
                    Execute(connection, transaction, LinkedSource.UserMergeSql(_source.FtsTable));
                }

                var sql = first ? LinkedSource.MergeSql(_source.FtsTable) : LinkedSource.LevelMergeSql(_source.FtsTable);
                first = false;
                if (MergeStep(connection, transaction, sql, pages))
                {
                    Complete(connection, transaction);
                    done = true;
                }
            });

            if (done)
            {
                // the commit of the last step has gone through: the lease went with it (set before it, a failing commit would leave the lease to expire)
                _released = true;
                options.Progress?.Report(Progress(merged: true));
                return;
            }
        }
    }

    /// <summary>One step of a merge; whether it found nothing left.</summary>
    private static bool MergeStep(SqliteConnection connection, SqliteTransaction transaction, string sql, int pages)
    {
        // FTS5 does its work in its own tables: what it changed shows in total_changes(), not in changes() (LinkedMergeStepTests)
        var before = Total(connection, transaction);
        using (var merge = Command(connection, transaction, sql))
        {
            merge.Parameters.AddWithValue("$pages", pages);
            merge.ExecuteNonQuery();
        }

        return Total(connection, transaction) - before <= 1;
    }

    /// <summary>The end of the sync, in the transaction of its last step: the flag, the count of the report and the lease commit together.</summary>
    private void Complete(SqliteConnection connection, SqliteTransaction transaction)
    {
        IndexStore.MarkSynced(connection, transaction, _name);
        using (var count = Command(connection, transaction, _source.CountSql))
        {
            _indexed = (long)count.ExecuteScalar()!;
        }

        ReleaseIn(connection, transaction);
    }

    private static long Total(SqliteConnection connection, SqliteTransaction transaction) =>
        Count(connection, transaction, LinkedSource.TotalChangesSql);

    private static long Count(SqliteConnection connection, SqliteTransaction transaction, string sql)
    {
        using var command = Command(connection, transaction, sql);
        return (long)command.ExecuteScalar()!;
    }

    // ---- what it did ------------------------------------------------------------------------------------------------

    private LuiSyncReport Progress(bool merged) => new()
    {
        Read = _read,
        Batches = _batches,
        Removed = _removed,
        Merged = merged,
    };

    private LuiLinkedSyncReport Report() => new()
    {
        Indexed = _indexed,
        WithoutText = _withoutText,
        KeyOutOfRange = _outOfRange,
        Batches = _batches,
        Removed = _removed,
        Written = _written,
        LongestLock = _longestLock,
    };

    private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction, string sql)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command;
    }

    private static void Execute(SqliteConnection connection, SqliteTransaction? transaction, string sql)
    {
        using var command = Command(connection, transaction, sql);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// What a batch found: the key that ends it (none for the last one), the rows it read, the rows it left out, the rows it wrote and the entries
    /// it dropped because a refresh wrote them beside the sync and their row is gone.
    /// </summary>
    private sealed record BatchResult(LinkedKey? Upper, long Read, long WithoutText, long OutOfRange, long Written, long Dropped);
}
