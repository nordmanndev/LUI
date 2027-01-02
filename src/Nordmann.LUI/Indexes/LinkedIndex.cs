using System.Text;
using Microsoft.Data.Sqlite;
using Nordmann.LUI.Querying;
using Nordmann.LUI.Schema;
using Nordmann.LUI.Storage;
using Nordmann.LUI.Typos;
using SQLitePCL;
using static Nordmann.LUI.Storage.Sql;

namespace Nordmann.LUI.Indexes;

/// <summary>
/// An index over a table of the application (ADR-0014, ADR-0015, ADR-0015, ADR-0015). It writes only its own tables;
/// what it indexes it reads from the application's table, by the statements of its <see cref="LinkedSource"/>.
/// <para>
/// Whether it may write is decided by the file, not by the index (ADR-0033): an index of a catalog that was
/// opened read-only refuses every write with a <see cref="LuiReadOnlyException"/>.
/// </para>
/// </summary>
#pragma warning disable CA1001 // see TypoDictionary: the lock of the dictionary needs no disposal, and an index lives as long as its catalog
internal sealed class LinkedIndex : IMaintainedIndex
#pragma warning restore CA1001
{
    /// <summary>The savepoint around a write in the transaction of the application.</summary>
    private const string Savepoint = "lui_write";

    /// <summary>The keys of the outbox that <c>ApplyPending</c> brings in step per transaction.</summary>
    internal const int PendingBatch = 1_000;

    /// <summary><c>SQLITE_ERROR</c>: among others, a table or a column that is not there.</summary>
    private const int SqliteError = 1;

    private static readonly LuiQueryOptions DefaultOptions = new();

    private readonly Database _database;
    private readonly LinkedSource _source;
    private readonly TypoDictionary _typos;
    private readonly QueryRunner _runner;
    private readonly IReadOnlyList<string> _payloadColumns;

    // asks, on the connection of every operation, whether the definition of the index is still the one in the file
    // (ADR-0075); null for an index that is built without a definition (the maintenance by name)
    private readonly IndexGuard? _guard;

    internal LinkedIndex(
        Database database,
        TypoDictionaries typoDictionaries,
        LinkedSource source,
        PayloadReader payload,
        ILuiSimilarity similarity,
        LuiTypoDistance typoDistance,
        IndexGuard? guard = null)
    {
        _database = database;
        _guard = guard;
        _source = source;
        Name = source.IndexName;
        Kind = source.Rules.Kind;
        _typos = typoDictionaries.For(Name, source.Normalization, () => TypoSource.Read(database, source.Statements.Texts), typoDistance, source.Definition.ToJson(), source.Definition.Reach);
        _runner = new QueryRunner(database, source, payload, similarity, _typos, typoDistance, guard);
        _payloadColumns = payload.Columns;
    }

    public string Name { get; }

    public LuiIndexKind Kind { get; }

    public LuiTypoDistance TypoDistance => _runner.TypoDistance;

    public LuiTypoReach TypoReach => _source.Definition.Reach;

    public LuiTypoDictionaryState TypoDictionaryState => _typos.State;

    public long Count()
    {
        using var scope = _database.Begin();
        using var connection = _database.OpenReadConnection();

        // the check and the count in one snapshot (ADR-0075)
        using var snapshot = _guard is null ? null : connection.BeginTransaction(deferred: true);
        _guard?.Check(connection, snapshot);
        return Scalar(connection, snapshot, _source.Statements.Count);
    }

    /// <summary>
    /// Whether the first complete <see cref="Sync(LuiSyncOptions?, CancellationToken)"/> is still to be done (ADR-0077). It is read from the file on every call — in the
    /// snapshot that the guard checked — because another process can complete the sync without a change of the SQLite schema.
    /// </summary>
    /// <returns><see langword="true"/> from the creation of the index until its first complete sync.</returns>
    public bool NeedsInitialSync()
    {
        using var scope = _database.Begin();
        using var connection = _database.OpenReadConnection();

        // the check and the read in one snapshot (ADR-0075): the answer is the one of the index the guard judged
        using var snapshot = connection.BeginTransaction(deferred: true);
        _guard?.Check(connection, snapshot);
        return IndexStore.ReadNeedsInitialSync(connection, snapshot, Name) ?? throw new LuiIndexNotFoundException(Name);
    }

    public LuiTriggerState Triggers()
    {
        using var scope = _database.Begin();
        using var connection = _database.OpenReadConnection();
        using var snapshot = _guard is null ? null : connection.BeginTransaction(deferred: true);
        _guard?.Check(connection, snapshot);
        return TriggerState(connection, snapshot);
    }

    /// <summary>
    /// The state of the triggers, the flag of the first sync and the lease, in one snapshot that the guard checked (ADR-0075, ADR-0076): the answer is the one of the index
    /// the guard judged. It is what <c>Initialize()</c> decides on, and what <c>Indexes()</c> turns into <see cref="LuiInitializationNeeds"/>.
    /// </summary>
    /// <returns>The state.</returns>
    internal LinkedInitialization ReadInitializationState()
    {
        using var scope = _database.Begin();
        using var connection = _database.OpenReadConnection();
        using var snapshot = connection.BeginTransaction(deferred: true);
        _guard?.Check(connection, snapshot);

        var triggers = TriggerState(connection, snapshot);
        var due = IndexStore.ReadNeedsInitialSync(connection, snapshot, Name) ?? throw new LuiIndexNotFoundException(Name);

        // a lease says something only about a sync that is due: the owner and its expiry, as the sync of #271 writes them
        var running = false;
        if (due)
        {
            using var read = Command(connection, snapshot, SyncLease.ReadSql);
            read.Parameters.AddWithValue("$name", Name);
            using var lease = read.ExecuteReader();
            running = lease.Read()
                && !lease.IsDBNull(0)
                && !lease.IsDBNull(1)
                && lease.GetInt64(1) > _database.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds()

                // the lease of a sync of this catalog that ended and could not give it back is no sync that runs: the next one takes it (ADR-0092)
                && !_database.AbandonedLeases(Name).Contains(lease.GetString(0), StringComparer.Ordinal);
        }

        return new LinkedInitialization(triggers, due, running);
    }

    private LuiTriggerState TriggerState(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var command = Command(connection, transaction, _source.Statements.StoredTriggers);

        var stored = new Dictionary<string, string>(StringComparer.Ordinal);
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                stored[reader.GetString(0)] = reader.GetString(1);
            }
        }

        if (stored.Count == 0)
        {
            return LuiTriggerState.None;
        }

        var expected = _source.Statements.Triggers;
        return expected.Count == stored.Count
            && expected.All(trigger => stored.TryGetValue(trigger.Name, out var sql) && SqlText.Same(sql, trigger.Sql))
            ? LuiTriggerState.Current
            : LuiTriggerState.Stale;
    }

    public RawResult Search(
        string text,
        LuiQueryOptions? options,
        HitSink hits,
        CancellationToken cancellationToken)
    {
        try
        {
            return _runner.Execute(text, options ?? DefaultOptions, hits, cancellationToken);
        }
        catch (SqliteException exception) when (TableChanged(exception))
        {
            throw TableNoLongerFits(exception);
        }
    }

    public void WarmUpTypoDictionary(CancellationToken cancellationToken = default)
    {
        using var scope = _database.Begin();
        _guard?.Check();
        try
        {
            _typos.EnsureBuilt(cancellationToken);

            // the index may have been created again while the texts were read: the dictionary is of another definition then
            CheckAfterTheWork();
        }
        catch (SqliteException exception) when (_guard is not null)
        {
            // the texts are read on a connection of their own: a table that is missing under the check is the check's answer
            _guard.Explain(exception);
            throw;
        }
    }

    public void RebuildTypoDictionary(CancellationToken cancellationToken = default)
    {
        using var scope = _database.Begin();
        _guard?.Check();
        try
        {
            _typos.Rebuild(cancellationToken);

            // the index may have been created again while the texts were read: the dictionary is of another definition then
            CheckAfterTheWork();
        }
        catch (SqliteException exception) when (_guard is not null)
        {
            _guard.Explain(exception);
            throw;
        }
    }

    public bool Refresh(LinkedKey key, SqliteTransaction? transaction = null) =>
        RefreshMany([key], transaction) == 1;

    public int RefreshMany(IEnumerable<LinkedKey> keys, SqliteTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(keys);

        // a key that comes twice is refreshed once and counted once (review of pull request 16, N2); the keys are read before
        // the write begins: a sequence of the application that writes while it is read stays outside the savepoint (#478)
        var distinct = keys.Distinct().ToList();

        using var scope = _database.Begin();
        var learned = new List<(string Text, int Weight)>();
        try
        {
            Write(transaction, (connection, inTransaction) => RefreshAll(connection, inTransaction, distinct, learned, cancellationToken));
        }
        catch (SqliteException exception) when (TableChanged(exception))
        {
            throw TableNoLongerFits(exception);
        }

        // the new word beginnings join the typo dictionary, if it is built (ADR-0012)
        _typos.AddRange(learned);
        return learned.Count;
    }

    private void RefreshAll(
        SqliteConnection connection,
        SqliteTransaction inTransaction,
        IEnumerable<LinkedKey> keys,
        List<(string Text, int Weight)> learned,
        CancellationToken cancellationToken)
    {
        using var refresher = new Refresher(connection, inTransaction, _source, FileEncoding(connection, inTransaction));
        foreach (var key in keys)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_source.IsInRange(key))
            {
                throw new ArgumentOutOfRangeException(nameof(keys), key.Value, _source.OutOfRangeMessage(Name));
            }

            refresher.Refresh(key, learned);
        }
    }

    public int ApplyPending(CancellationToken cancellationToken = default)
    {
        using var scope = _database.Begin();
        var applied = 0;
        var learned = new List<(string Text, int Weight)>();
        while (true)
        {
            // the count of the batch leaves the write through a captured variable: Write has callers that give nothing back, and
            // a second Write that returns a value would be a generic method or a copy (ADR-0035)
            var batch = 0;
            try
            {
                Write(null, (connection, transaction) => batch = ApplyBatch(connection, transaction, learned, cancellationToken));
            }
            catch (SqliteException exception) when (TableChanged(exception))
            {
                throw TableNoLongerFits(exception);
            }

            // a batch is committed: its words join the typo dictionary, if it is built
            _typos.AddRange(learned);
            learned.Clear();
            applied += batch;

            if (batch < PendingBatch)
            {
                return applied;
            }
        }
    }

    public long Pending()
    {
        using var scope = _database.Begin();
        using var connection = _database.OpenReadConnection();
        using var snapshot = _guard is null ? null : connection.BeginTransaction(deferred: true);
        _guard?.Check(connection, snapshot);
        try
        {
            return Scalar(connection, snapshot, _source.Statements.PendingCount);
        }
        catch (SqliteException exception) when (TableChanged(exception))
        {
            throw TableNoLongerFits(exception);
        }
    }

    /// <summary>Brings up to <see cref="PendingBatch"/> keys of the outbox in step, the smallest first, and takes them out.</summary>
    private int ApplyBatch(
        SqliteConnection connection,
        SqliteTransaction transaction,
        List<(string Text, int Weight)> learned,
        CancellationToken cancellationToken)
    {
        var keys = new List<LinkedKey>(PendingBatch);
        using (var next = Command(connection, transaction, _source.Statements.PendingBatch))
        {
            next.Parameters.AddWithValue("$n", PendingBatch);
            using var reader = next.ExecuteReader();
            while (reader.Read())
            {
                keys.Add(_source.ReadKey(reader, 0));
            }
        }

        if (_source.Statements.ForgetPendingBatch is { } forgetTheBatch)
        {
            // text keys: the batch leaves the outbox as it is stored — a key the reader changed could not be forgotten by its value
            using var forget = Command(connection, transaction, forgetTheBatch);
            forget.Parameters.AddWithValue("$n", PendingBatch);
            forget.ExecuteNonQuery();
        }

        using var refresher = new Refresher(connection, transaction, _source, FileEncoding(connection, transaction));
        foreach (var key in keys)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // a key that cannot be a document id of this index (above the int range, for an int index) is not indexed — it only leaves the outbox (M2)
            if (!_source.IsInRange(key))
            {
                refresher.Forget(key);
            }
            else
            {
                refresher.Refresh(key, learned);
            }
        }

        return keys.Count;
    }

    public LuiLinkedSyncReport Sync(CancellationToken cancellationToken = default) => Sync(null, cancellationToken);

    /// <summary>
    /// Takes the whole table into the index, in batches (ADR-0077): see <see cref="LinkedSync"/>. A built typo dictionary is rebuilt once, at
    /// the end, from the table as it is then — when the sync wrote or removed a row (<see cref="LuiLinkedSyncReport.Written"/>) or an earlier sync ended half way or ended while the dictionary was being built,
    /// not after a sync that changed nothing (ADR-0083).
    /// </summary>
    /// <param name="options">The options of the sync; <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">Checked between the batches and the steps.</param>
    /// <returns>What was indexed, what was left out, and how the sync worked.</returns>
    public LuiLinkedSyncReport Sync(LuiSyncOptions? options, CancellationToken cancellationToken = default) =>
        SyncCore(options, onlyWhenNeeded: false, cancellationToken)!; // never null without onlyWhenNeeded

    /// <summary>
    /// The first sync of <c>Initialize()</c> (ADR-0076): the sync of <see cref="Sync(LuiSyncOptions?, CancellationToken)"/>, but only while the first complete sync is still
    /// due — checked in the transaction that takes the lease, so of two callers exactly one syncs.
    /// </summary>
    /// <param name="options">The options of the sync; <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">Checked between the batches and the steps.</param>
    /// <returns>The report; <see langword="null"/> when nothing was due.</returns>
    /// <exception cref="LuiSyncInProgressException">Another sync holds the lease.</exception>
    internal LuiLinkedSyncReport? SyncWhenNeeded(LuiSyncOptions? options, CancellationToken cancellationToken) =>
        SyncCore(options, onlyWhenNeeded: true, cancellationToken);

    private LuiLinkedSyncReport? SyncCore(LuiSyncOptions? options, bool onlyWhenNeeded, CancellationToken cancellationToken)
    {
        using var scope = _database.Begin();
        LuiLinkedSyncReport? result;
        try
        {
            result = RunSync(options ?? new LuiSyncOptions(), onlyWhenNeeded, cancellationToken);
        }
        catch
        {
            // a sync that ends half way has written rows the dictionary does not know: the next sync that ends rebuilds it, changed or not
            _typos.Behind = true;
            throw;
        }

        if (result is null)
        {
            return null;
        }

        // a build that is still running has read the table before this sync ended, maybe: it publishes a dictionary without the words of the sync,
        // and the next sync finds those rows unchanged — so the next one rebuilds (ADR-0083)
        if ((result.Written > 0 || result.Removed > 0) && _typos.State == LuiTypoDictionaryState.Building)
        {
            _typos.Behind = true;
        }

        // a built dictionary is built anew from the table — when the sync wrote or removed a row, or an earlier one ended half way (ADR-0083)
        if (_typos.IsBuilt && (result.Written > 0 || result.Removed > 0 || _typos.Behind))
        {
            // the mark goes before the build and comes back when the build or the check fails: a sync of another thread that ends half way
            // meanwhile sets it too, and nothing clears what it set
            _typos.Behind = false;
            try
            {
                _guard?.Check();
                _typos.Rebuild(cancellationToken);
                CheckAfterTheWork();
            }
            catch (SqliteException exception) when (_guard is not null)
            {
                // the texts are read on a connection of their own: a table that is missing under the check is the check's answer
                _typos.Behind = true;
                _guard.Explain(exception);
                throw;
            }
            catch
            {
                _typos.Behind = true;
                throw;
            }
        }

        return result;
    }

    // the encoding of the file never changes once it has tables: read once per index, not per refresh (issue #336)
    private Encoding? _fileEncoding;

    /// <summary>
    /// The encoding the file stores its texts in (<c>PRAGMA encoding</c>): <c>CAST(text AS BLOB)</c> gives the bytes as the file holds them, UTF-8
    /// for every file LUI creates — an application's file can hold UTF-16. The fingerprint is taken from the bytes in either case, as a sync does;
    /// the string for the dictionary is decoded from them. Ill-formed UTF-16 (a lone surrogate, an odd byte) decodes a little differently than
    /// SQLite's own conversion: the dictionary learns a word that differs in that character.
    /// </summary>
    private Encoding FileEncoding(SqliteConnection connection, SqliteTransaction transaction)
    {
        if (_fileEncoding is { } known)
        {
            return known;
        }

        using var command = Command(connection, transaction, "PRAGMA encoding;");
        _fileEncoding = ((string)command.ExecuteScalar()!).ToUpperInvariant() switch
        {
            "UTF-16LE" => Encoding.Unicode,
            "UTF-16BE" => Encoding.BigEndianUnicode,
            _ => Encoding.UTF8,
        };
        return _fileEncoding;
    }

    public void Optimize()
    {
        using var scope = _database.Begin();
        Write(null, (connection, transaction) => Execute(connection, transaction, _source.Statements.Optimize));
    }

    public LuiIntegrityReport Check()
    {
        using var scope = _database.Begin();
        List<string> problems = [];
        var fits = false;
        try
        {
            using (_database.EnterWriter())
            {
                // the integrity check of FTS5 is an insert: it runs on a connection that may write, and the transaction is rolled back
                using var writer = _database.OpenConnection();
                using var transaction = writer.BeginTransaction(deferred: false);
                _guard?.Check(writer, transaction);
                fits = IndexCheck.Definition(writer, transaction, _source, problems) && TableFits(writer, transaction, problems);
                if (fits)
                {
                    if (TriggerState(writer, transaction) == LuiTriggerState.Stale)
                    {
                        problems.Add(
                            $"The triggers of '{Name}' on the table '{_source.Link.Table}' are not the ones the index writes now: "
                            + "CreateTriggers() creates them anew — or put TriggerScript() into a migration.");
                    }

                    IndexCheck.SearchIndex(writer, transaction, _source, problems, "DropIndex, Create and Sync() build the index anew; a sync writes the changed rows only.");
                }

                transaction.Rollback();
            }
        }
        catch (SqliteException exception) when (WriteRefusal.Is(exception))
        {
            throw WriteRefusal.Of(exception, _database, "checking an index", Name, linked: true);
        }

        if (!fits)
        {
            return new LuiIntegrityReport { Problems = problems };
        }

        // the comparison with the table and of the entries with the search index only reads: a snapshot of its own, beside the writers (review of pull request 18, S3)
        using var connection = _database.OpenReadConnection();
        using var snapshot = connection.BeginTransaction(deferred: true);
        _guard?.Check(connection, snapshot);
        return CompareWithTable(connection, snapshot, problems);
    }

    /// <summary>The table still has what the link reads — a finding, not an exception, when it does not.</summary>
    private bool TableFits(SqliteConnection connection, SqliteTransaction transaction, List<string> problems)
    {
        try
        {
            LinkedTable.Verify(connection, transaction, _source.Link, _payloadColumns, _source.TextKeys);
            return true;
        }
        catch (LuiLinkedTableException exception)
        {
            problems.Add($"{exception.Message} The index cannot read the table: drop the index and create it anew.");
            return false;
        }
    }

    /// <summary>The entries against the rows of the table — missing, extra, with another weight, priority or beginning — and against the search index.</summary>
    private LuiIntegrityReport CompareWithTable(SqliteConnection connection, SqliteTransaction transaction, List<string> problems)
    {
        var (missing, missingKeys) = Finding(connection, transaction, _source.Statements.MissingCount, _source.Statements.MissingKeys);
        var (extra, extraKeys) = Finding(connection, transaction, _source.Statements.ExtraCount, _source.Statements.ExtraKeys);
        var (different, differentKeys) = Finding(connection, transaction, _source.Statements.DifferentCount, _source.Statements.DifferentKeys);
        var (unsearchable, unsearchableKeys) = Finding(connection, transaction, _source.Statements.UnsearchableCount, _source.Statements.UnsearchableKeys);

        var repair = Scalar(connection, transaction, _source.Statements.PendingCount) is var pending and > 0
            ? $"ApplyPending() brings the {pending:N0} rows the triggers noted in step, Sync() all of them"
            : "Refresh(id) or Sync() brings them in step";

        if (missing > 0)
        {
            problems.Add($"{missing:N0} rows of '{_source.Link.Table}' are not in the index ({IndexCheck.Keys(missingKeys, missing)}): {repair}.");
        }

        if (extra > 0)
        {
            problems.Add($"{extra:N0} entries of the index have no row to index any more ({IndexCheck.Keys(extraKeys, extra)}): {repair}.");
        }

        if (different > 0)
        {
            problems.Add(
                $"{different:N0} entries of the index have another weight, priority or beginning than their row "
                + $"({IndexCheck.Keys(differentKeys, different)}): {repair}.");
        }

        if (unsearchable > 0)
        {
            // a sync leaves a row alone that has not changed (ADR-0081), so it does not write these entries again: a refresh does
            problems.Add(
                $"{unsearchable:N0} entries of the index are not in its search index, so no search finds them "
                + $"({IndexCheck.Keys(unsearchableKeys, unsearchable)}): Refresh(id) writes an entry again; DropIndex, Create and Sync() build the index anew.");
        }

        return new LuiIntegrityReport { Problems = problems, Missing = missing, Extra = extra, Different = different };
    }

    private (long Count, List<string> Keys) Finding(SqliteConnection connection, SqliteTransaction transaction, string countSql, string keysSql)
    {
        var count = Scalar(connection, transaction, countSql);
        using var command = Command(connection, transaction, keysSql);
        command.Parameters.AddWithValue("$n", IndexCheck.Examples);
        using var reader = command.ExecuteReader();
        var keys = new List<string>();
        while (reader.Read())
        {
            keys.Add(_source.ReadKey(reader, 0).Display());
        }

        return (count, keys);
    }

    public string TriggerScript() => _source.Statements.TriggerScript();

    public void CreateTriggers()
    {
        using var scope = _database.Begin();

        // the state is read and acted on in the one write transaction that the guard checked (ADR-0075, ADR-0077): another process
        // cannot create, drop or change the triggers between the reading and the work
        Write(null, (connection, transaction) =>
        {
            var state = TriggerState(connection, transaction);
            if (state == LuiTriggerState.Current)
            {
                return;
            }

            if (state == LuiTriggerState.Stale)
            {
                Execute(connection, transaction, LinkedStatements.DropTriggers(Name));
            }

            Execute(connection, transaction, _source.Statements.TriggerScript());
        });
    }

    public void DropTriggers()
    {
        using var scope = _database.Begin();
        Write(null, (connection, transaction) => Execute(connection, transaction, LinkedStatements.DropTriggers(Name)));
    }

    /// <summary>
    /// Runs a write in the transaction of the application, or in one of LUI's own on a connection from the pool — then the
    /// lock of the writes is held for the whole of it (one writer per file anyway, ADR-0015, ADR-0046), and an error or a cancellation
    /// rolls it back.
    /// </summary>
    private void Write(SqliteTransaction? transaction, Action<SqliteConnection, SqliteTransaction> write)
    {
        _database.RefuseTheTransactionOfTheApplication("writing to a linked index", Name, transaction);

        try
        {
            if (transaction is not null)
            {
                var connection = transaction.Connection
                    ?? throw new ArgumentException("The transaction is complete.", nameof(transaction));
                _guard?.ThrowIfFailed();
                EnsureSameDatabase(connection, transaction);
                _guard?.Check(connection, transaction, application: true);
                WriteOrNothing(connection, transaction, write);
                return;
            }

            using (_database.EnterWriter())
            {
                using var connection = _database.OpenConnection();
                using var own = connection.BeginTransaction(deferred: false);
                _guard?.Check(connection, own);
                write(connection, own);
                own.Commit();
            }
        }
        catch (SqliteException exception) when (WriteRefusal.Is(exception))
        {
            throw WriteRefusal.Of(exception, _database, "writing to a linked index", Name, linked: true);
        }
    }

    /// <summary>
    /// A write in the transaction of the application is several statements, and an error of one of them undoes only that one.
    /// A savepoint around them makes the call whole (issue #478): when it fails, the index is as it was before the call, and
    /// the application may go on with its transaction or roll it back.
    /// <para>
    /// SQLite opens no savepoint while a statement that writes is running on the connection — the application reads the rows
    /// of an <c>UPDATE … RETURNING</c> and refreshes each one. The write runs without a savepoint then, as it did before:
    /// refusing it would break an application that works.
    /// </para>
    /// <para>
    /// The statements of the savepoint are run on SQLite directly, not as commands: the provider answers a "busy" by
    /// trying again until the timeout of the command, 30 seconds, and this "busy" does not pass — the statement that is
    /// running is the one of the caller.
    /// </para>
    /// </summary>
    private static void WriteOrNothing(SqliteConnection connection, SqliteTransaction transaction, Action<SqliteConnection, SqliteTransaction> write)
    {
        var handle = connection.Handle!;
        if (raw.sqlite3_exec(handle, $"SAVEPOINT {Savepoint};") is var opened && opened == raw.SQLITE_BUSY)
        {
            write(connection, transaction);
            return;
        }

        SqliteException.ThrowExceptionForRC(opened, handle);
        try
        {
            write(connection, transaction);
        }
        catch
        {
            // an error that ended the whole transaction took the savepoint with it: nothing is left to undo, SQLite says so,
            // and the first error is the one to show
            _ = raw.sqlite3_exec(handle, $"ROLLBACK TO {Savepoint}; RELEASE {Savepoint};");
            throw;
        }

        SqliteException.ThrowExceptionForRC(raw.sqlite3_exec(handle, $"RELEASE {Savepoint};"), handle);
    }

    /// <summary>
    /// A transaction of another database would end in a bare "no such table" (review of pull request 16, N5): the
    /// table of the index has to be on the connection.
    /// </summary>
    private void EnsureSameDatabase(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var check = Command(connection, transaction, "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = $name;");
        check.Parameters.AddWithValue("$name", _source.EntryTable);
        if ((long)check.ExecuteScalar()! == 0)
        {
            throw new ArgumentException(
                $"The transaction belongs to another database: the table '{_source.EntryTable}' of the index '{Name}' is not there.",
                nameof(transaction));
        }
    }

    /// <summary>The check after the texts were read on a connection of their own: a dictionary of an index that was created again under it is let go.</summary>
    private void CheckAfterTheWork()
    {
        try
        {
            _guard?.Check();
        }
        catch (Exception exception) when (exception is LuiIndexNotFoundException or LuiDefinitionMismatchException)
        {
            _typos.Discard();
            throw;
        }
    }

    private LuiLinkedSyncReport? RunSync(LuiSyncOptions options, bool onlyWhenNeeded, CancellationToken cancellationToken)
    {
        try
        {
            return new LinkedSync(_database, _source, _guard).Run(options, onlyWhenNeeded, cancellationToken);
        }
        catch (SqliteException exception) when (TableChanged(exception))
        {
            throw TableNoLongerFits(exception);
        }
    }

    /// <summary>
    /// Whether an error of SQLite says that the table changed under the index — a column renamed, the table dropped. Every
    /// operation that reads the table of the application asks it in one form of <c>catch</c>, and answers with
    /// <see cref="TableNoLongerFits"/>: a statement that names what is missing, not a bare SQLite error (review of pull
    /// request 16, S4).
    /// </summary>
    private static bool TableChanged(SqliteException exception) =>
        exception.SqliteErrorCode == SqliteError
        && (exception.Message.Contains("no such column", StringComparison.Ordinal)
            || exception.Message.Contains("no such table", StringComparison.Ordinal));

    /// <summary>The exception for a table that changed under the index (<see cref="TableChanged"/>).</summary>
    private LuiLinkedTableException TableNoLongerFits(SqliteException exception) =>
        new(
            $"The table '{_source.Link.Table}' does not fit the index '{Name}' any more ({exception.Message}). Create the index "
            + "again to see what is missing; a changed table is a new definition: drop the index and create it anew.",
            exception);

    /// <summary>
    /// The statements of a refresh, prepared once for a batch: read the row (for the typo dictionary), bring its entry in
    /// step, and take its key out of the outbox — it is current now.
    /// </summary>
    private sealed class Refresher : IDisposable
    {
        private readonly SqliteCommand _read;
        private readonly SqliteCommand _refresh;
        private readonly SqliteCommand _forget;
        private readonly SqliteParameter _readKey;
        private readonly SqliteParameter _refreshKey;
        private readonly SqliteParameter _refreshHash;
        private readonly SqliteParameter _forgetKey;
        private readonly Encoding _encoding;

        internal Refresher(SqliteConnection connection, SqliteTransaction transaction, LinkedSource source, Encoding encoding)
        {
            _encoding = encoding;
            _read = Command(connection, transaction, source.Statements.ReadRow);
            _refresh = Command(connection, transaction, source.Statements.Refresh);
            _forget = Command(connection, transaction, source.Statements.ForgetPending);
            _readKey = _read.Parameters.Add("$id", source.KeyParameterType);
            _refreshKey = _refresh.Parameters.Add("$id", source.KeyParameterType);
            _refreshHash = _refresh.Parameters.Add("$hash", SqliteType.Integer);
            _forgetKey = _forget.Parameters.Add("$id", source.KeyParameterType);
        }

        internal void Refresh(LinkedKey key, List<(string Text, int Weight)> learned)
        {
            _readKey.Value = key.Value;
            object hash = DBNull.Value;
            using (var reader = _read.ExecuteReader())
            {
                if (reader.Read())
                {
                    // the bytes of the text, read once (issue #336): the fingerprint of the bytes the file holds (ADR-0081), as the batches of a
                    // sync take it, and the string for the typo dictionary from the same bytes — a row without them is not indexed
                    var bytes = reader.GetFieldValue<byte[]>(0);
                    learned.Add((_encoding.GetString(bytes), reader.GetInt32(1)));
                    hash = TextHash.Compute(bytes)!;
                }
            }

            _refreshKey.Value = key.Value;
            _refreshHash.Value = hash;
            _refresh.ExecuteNonQuery();
            Forget(key);
        }

        internal void Forget(LinkedKey key)
        {
            _forgetKey.Value = key.Value;
            _forget.ExecuteNonQuery();
        }

        public void Dispose()
        {
            _read.Dispose();
            _refresh.Dispose();
            _forget.Dispose();
        }
    }
}
