using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Nordmann.LUI.Schema;
using Nordmann.LUI.Storage;
using static Nordmann.LUI.Storage.Sql;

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
        catch (SqliteException exception) when (WriteRefusal.Is(exception))
        {
            throw WriteRefusal.Of(exception, _database, "writing to a linked index", _name, linked: true);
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
        string[] abandoned;
        using (var step = Begin(writer, "lease", ownsTheLease: false))
        {
            abandoned = TakeIn(writer, step.Transaction, onlyWhenNeeded);
            step.Commit();
        }

        // committed: they are given back
        _database.ForgetLeases(_name, abandoned);
    }

    /// <summary>The statements of <see cref="Take"/>, in its transaction.</summary>
    /// <returns>The leases of syncs of this catalog that ended and could not give them back: released here, with the commit.</returns>
    private string[] TakeIn(SqliteConnection connection, SqliteTransaction transaction, bool onlyWhenNeeded)
    {
        // read under the write lock: a sync that ends on another thread has given up on its lease before this one got the lock, or not yet
        var abandoned = _database.AbandonedLeases(_name);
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
            return abandoned;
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
        return abandoned;
    }

    /// <summary>
    /// Begins a step of the sync: a write transaction on the connection of the run, under the write lock of LUI's own writes. The caller
    /// does its work in <see cref="Step.Transaction"/>, calls <see cref="Step.Commit"/> and disposes the step; a step that is disposed
    /// without a commit is rolled back. <b>The check and the work are one step</b> (ADR-0075): the guard is asked in the
    /// transaction, and so is the lease — a run that is not the owner of the lease any more stops here, before its first statement, and
    /// the lease is renewed again before the commit, so that a long batch does not leave the lease at the time the batch began.
    /// </summary>
    private Step Begin(SqliteConnection writer, string phase, bool ownsTheLease)
    {
        var gate = _database.EnterWriter();
        SqliteTransaction? transaction = null;
        try
        {
            // the checkpoint takes the writer lock of SQLite while it backfills: its time is time that the sync keeps another writer out
            var checkpoint = Stopwatch.StartNew();
            ResetTheLog(writer);
            var checkpointed = checkpoint.Elapsed;
            transaction = writer.BeginTransaction(deferred: false);

            // the begin may have waited for a lock that the application held — that is not time that the sync held it: the lock of the sync is from here
            var held = Stopwatch.StartNew();

            _guard?.Check(writer, transaction);
            if (ownsTheLease)
            {
                Renew(writer, transaction, throwWhenLost: true);
            }

            return new Step(this, gate, writer, transaction, phase, ownsTheLease, checkpointed, held);
        }
        catch
        {
            // the step was never handed out: what it took goes back in the order a step gives it back
            transaction?.Dispose();
            gate.Dispose();
            throw;
        }
    }

    /// <summary>
    /// One transaction of the sync, begun (<see cref="Begin"/>) and not yet ended (issue #355): the result of the work leaves it as a
    /// value of the caller, not through a variable that a delegate captured. It lives on the stack of the step.
    /// </summary>
    private ref struct Step
    {
        private readonly LinkedSync _sync;
        private readonly Database.WriterScope _gate;
        private readonly SqliteConnection _writer;
        private readonly string _phase;
        private readonly bool _ownsTheLease;
        private readonly TimeSpan _checkpointed;
        private readonly Stopwatch _held;
        private bool _committed;

        internal Step(
            LinkedSync sync,
            Database.WriterScope gate,
            SqliteConnection writer,
            SqliteTransaction transaction,
            string phase,
            bool ownsTheLease,
            TimeSpan checkpointed,
            Stopwatch held)
        {
            _sync = sync;
            _gate = gate;
            _writer = writer;
            Transaction = transaction;
            _phase = phase;
            _ownsTheLease = ownsTheLease;
            _checkpointed = checkpointed;
            _held = held;
        }

        /// <summary>The transaction of the step.</summary>
        internal SqliteTransaction Transaction { get; }

        /// <summary>Renews the lease a last time and commits; the time the step held the write lock counts from its checkpoint.</summary>
        internal void Commit()
        {
            if (_ownsTheLease)
            {
                _sync.Renew(_writer, Transaction, throwWhenLost: false);
            }

            Transaction.Commit();
            var lockTime = _checkpointed + _held.Elapsed;
            if (lockTime > _sync._longestLock)
            {
                _sync._longestLock = lockTime;
            }

            _committed = true;
        }

        /// <summary>
        /// Ends the transaction — a step without a commit is rolled back —, gives the write lock back, and tells the seam of the tests
        /// once the step has committed.
        /// </summary>
        public void Dispose()
        {
            try
            {
                Transaction.Dispose();
            }
            finally
            {
                _gate.Dispose();
            }

            if (_committed)
            {
                _sync._database.Seams.AfterSyncTransaction?.Invoke(_phase);
            }
        }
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
            using var checkpoint = Command(writer, transaction: null, "PRAGMA wal_checkpoint(RESTART);");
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
            BatchResult batch;
            using (var step = Begin(writer, "batch", ownsTheLease: true))
            {
                batch = WriteBatch(writer, step.Transaction, last, options.BatchSize, cancellationToken);
                step.Commit();
            }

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
        if (_source.Statements.RowsWithoutAKey is not { } sql)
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
        using (var end = Command(connection, transaction, _source.Statements.ChunkEnd))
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
        using (var rows = Command(connection, transaction, _source.Statements.BatchRows))
        {
            rows.Parameters.AddWithValue("$from", from.Value);
            rows.Parameters.AddWithValue("$to", to);
            using var reader = rows.ExecuteReader();
            reader.Read();
            (read, withoutText, outOfRange) = (reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2));
        }

        // a batch that read no row still runs: the range can hold the entry that a refresh wrote for a row that is gone now
        // FTS5 does not merge while the batch loads — one merge at the end, in steps — and the setting is back before the commit
        Execute(connection, transaction, _source.Statements.AutomergeOff);
        long dropped = 0, written = 0;
        var drop = DropUnreached(connection, transaction, size);
        foreach (var sql in (string[])[.. drop, _source.Statements.BatchChanged, _source.Statements.BatchDropReplaced, _source.Statements.BatchEntries, _source.Statements.BatchKeep, _source.Statements.BatchSearch, _source.Statements.BatchForgetPending, _source.Statements.BatchClearChanged])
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
            if (drop.Length > 0 && ReferenceEquals(sql, drop[^1]))
            {
                dropped = Count(connection, transaction, SourceStatements.Changes);
            }
            else if (string.Equals(sql, _source.Statements.BatchChanged, StringComparison.Ordinal))
            {
                written = Count(connection, transaction, _source.Statements.BatchChangedCount);
            }
        }

        Execute(connection, transaction, _source.Statements.AutomergeOn);
        return new BatchResult(upper, read, withoutText, outOfRange, written, dropped);
    }

    /// <summary>
    /// The statements with which this batch drops what a refresh wrote beside the sync. A source with text keys chooses them by the
    /// number of such entries (issue #430), which is counted here.
    /// </summary>
    private string[] DropUnreached(SqliteConnection connection, SqliteTransaction transaction, int size)
    {
        if (_source.Statements.WrittenBesideTheSync is not { } sql)
        {
            return _source.Statements.BatchDropUnreached(size, size);
        }

        using var count = Command(connection, transaction, sql);
        count.Parameters.AddWithValue("$gen", _generation);
        count.Parameters.AddWithValue("$size", size);
        return _source.Statements.BatchDropUnreached((long)count.ExecuteScalar()!, size);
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
            int removed;
            using (var step = Begin(writer, "removal", ownsTheLease: true))
            {
                removed = RemoveBatch(writer, step.Transaction, options.BatchSize, cancellationToken);
                step.Commit();
            }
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
        Execute(connection, transaction, _source.Statements.AutomergeOff);
        var stale = new List<long>(Math.Min(size, 10_000));
        using (var select = Command(connection, transaction, _source.Statements.StaleEntries))
        {
            select.Parameters.AddWithValue("$gen", _generation);
            select.Parameters.AddWithValue("$n", size);
            using var reader = select.ExecuteReader();
            while (reader.Read())
            {
                stale.Add(reader.GetInt64(0));
            }
        }

        using var remove = Command(connection, transaction, _source.Statements.RemoveStale);
        var id = remove.Parameters.Add("$id", SqliteType.Integer);
        foreach (var key in stale)
        {
            cancellationToken.ThrowIfCancellationRequested();
            id.Value = key;
            remove.ExecuteNonQuery();
        }

        Execute(connection, transaction, _source.Statements.AutomergeOn);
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
    /// leaves at most one segment of the writer per level beside it. The steps and their end are in one place for both kinds of
    /// index (<see cref="MergeSteps"/>): the merge is through when a step finds nothing left, or after as many steps as the bytes of
    /// the file take — the rule that ends it beside threads that refresh without a pause (issue #428). The step it is through with
    /// is the last one of the sync: in its transaction the sync is complete — <c>NeedsInitialSync</c> is cleared, the lease is
    /// released — or none of it is.
    /// </summary>
    private void Merge(SqliteConnection writer, LuiSyncOptions options, CancellationToken cancellationToken)
    {
        var steps = new MergeSteps(_source.Statements, _database.Seams.MergePages ?? DefaultMergePages);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool done;
            using (var step = Begin(writer, "merge", ownsTheLease: true))
            {
                // through: a step found nothing left, or the merge took the steps that the bytes of the file allow (MergeSteps) — the
                // rule that ends it beside threads that refresh without a pause (issue #428)
                done = steps.Step(writer, step.Transaction);
                if (done)
                {
                    Complete(writer, step.Transaction);
                }

                step.Commit();
            }

            if (done)
            {
                // the commit of the last step has gone through: the lease went with it (set before it, a failing commit would leave the lease to expire)
                _released = true;
                options.Progress?.Report(Progress(merged: true));
                return;
            }
        }
    }

    /// <summary>The end of the sync, in the transaction of its last step: the flag, the count of the report and the lease commit together.</summary>
    private void Complete(SqliteConnection connection, SqliteTransaction transaction)
    {
        IndexStore.MarkSynced(connection, transaction, _name);
        using (var count = Command(connection, transaction, _source.Statements.Count))
        {
            _indexed = (long)count.ExecuteScalar()!;
        }

        ReleaseIn(connection, transaction);
    }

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

    /// <summary>
    /// What a batch found: the key that ends it (none for the last one), the rows it read, the rows it left out, the rows it wrote and the entries
    /// it dropped because a refresh wrote them beside the sync and their row is gone.
    /// </summary>
    private sealed record BatchResult(LinkedKey? Upper, long Read, long WithoutText, long OutOfRange, long Written, long Dropped);
}
