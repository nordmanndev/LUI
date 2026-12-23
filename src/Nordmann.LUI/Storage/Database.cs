using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;

namespace Nordmann.LUI.Storage;

/// <summary>
/// The database of a catalog (ADR-0046, ADR-0015, ADR-0066, ADR-0092): opens connections with the pragmas of the
/// catalog, holds no connection (ADR-0070) — an operation takes one from the pool of the provider and gives it back — keeps the lock that serialises LUI's own writes, and counts the
/// operations that are running, so that <see cref="Dispose"/> waits for them. It knows no index — the layers above it
/// ask it for connections (review DevEx D4: the catalog taken apart).
/// <para>
/// <b>LUI builds the connections</b> (ADR-0066): the path of the catalog, the mode of the method that opened it,
/// pooling on and a private cache — the application cannot set any of it.
/// </para>
/// <para>
/// It does not guard the file (ADR-0068): a catalogue opened with <c>OpenReadOnly</c> has read-only connections, SQLite
/// refuses every write on them, and <see cref="ReadOnlyRefusal"/> turns the refusal into a <see cref="LuiReadOnlyException"/>
/// that says why.
/// </para>
/// </summary>
internal sealed class Database : IDisposable
{
    /// <summary>
    /// The pragmas that a physical connection already has, by its handle (issue #237). The three pragmas stay with the
    /// physical connection — the pool of the provider hands it out again as it was — so a write that takes a connection out of
    /// the pool does not apply them again: that was a command and two statements, a kilobyte on every write. The table
    /// is the memory of the physical connections and it is <b>static</b>, because the pool belongs to the connection string and
    /// not to the catalogue: another catalogue of the same file with other pragmas gets the same physical connection, and the
    /// statement it finds there is not its own. The handle is held weakly; a connection that is closed takes its entry with it.
    /// An application that builds the same connection string itself shares the pool and could change a pragma of a physical
    /// connection behind LUI's back — that is not a case the catalogue guards.
    /// </summary>
    private static readonly ConditionalWeakTable<object, string> Configured = new();

    private readonly LuiCatalogOptions _options;
    private readonly string _pragmaStatement;
    private readonly object _owner;
    private readonly object _lifetime = new();
    private int _running;
    private bool _disposed;

    /// <summary>Whether LUI created the file and sets its journal mode — once, in <see cref="Initialize"/>.</summary>
    private readonly bool _setsJournalMode;

    /// <param name="owner">What an operation on a disposed database names: the catalog the application holds.</param>
    /// <param name="path">The full path of the file of the catalog.</param>
    /// <param name="mode">The mode of every connection of the catalog.</param>
    /// <param name="createdTheFile">Whether LUI created the file itself — the one case in which it sets the journal mode.</param>
    /// <param name="options">The settings of the catalog.</param>
    internal Database(object owner, string path, SqliteOpenMode mode, bool createdTheFile, LuiCatalogOptions options)
    {
        _owner = owner;
        _options = options;
        _pragmaStatement = Pragmas();
        _setsJournalMode = createdTheFile;
        Path = path;
        Mode = mode;
        ConnectionString = BuildConnectionString(path, mode).ToString();
        ReadConnectionString = BuildConnectionString(path, SqliteOpenMode.ReadOnly).ToString();
    }

    /// <summary>The full path of the file of the catalog.</summary>
    internal string Path { get; }

    /// <summary>The busy timeout of the connections of the catalog in milliseconds (<see cref="LuiPragmas.BusyTimeout"/>, ADR-0046).</summary>
    internal long BusyTimeoutMilliseconds => (long)_options.Pragmas.BusyTimeout.TotalMilliseconds;

    /// <summary>The clock of the catalog (<see cref="LuiCatalogOptions.TimeProvider"/>): <c>created_at</c> and the lease of a sync (ADR-0077).</summary>
    internal TimeProvider TimeProvider => _options.TimeProvider;

    /// <summary>A random id of this catalog instance: the part of the owner of a sync lease that says which catalog holds it (ADR-0077).</summary>
    internal string InstanceId { get; } = Guid.NewGuid().ToString("N")[..8];

    /// <summary>The mode of every connection of the catalog (ADR-0066).</summary>
    internal SqliteOpenMode Mode { get; }

    /// <summary>The connection string LUI built (ADR-0066) — the application never sees one.</summary>
    internal string ConnectionString { get; }

    /// <summary>
    /// The connection string of the read path (ADR-0067): the same file, <c>Mode=ReadOnly</c>, pooling on, a private
    /// cache — whichever way the catalogue was opened. It is a pool of its own only because the provider keeps one pool per
    /// connection string.
    /// </summary>
    internal string ReadConnectionString { get; }

    /// <summary>
    /// The plan of a connection (ADR-0066): the path of the file, the mode of the catalog, pooling on and a private
    /// cache. Pooling and the cache mode are LUI's — an application that turned the pooling off would open a physical
    /// connection per query (136,6 µs instead of 13,0 µs), and a shared cache would put the connections of a process into
    /// SQLite's shared-cache mode, with table locks.
    /// </summary>
    /// <param name="path">The full path of the file of the catalog.</param>
    /// <param name="mode">The mode of the connection.</param>
    /// <returns>The plan; the connection string is what its <c>ToString</c> says.</returns>
    internal static SqliteConnectionStringBuilder BuildConnectionString(string path, SqliteOpenMode mode) =>
        new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            Pooling = true,
            Cache = SqliteCacheMode.Private,
        };

    /// <summary>SQLite's primary result code for a write into a database that may not be written (<c>SQLITE_READONLY</c>).</summary>
    private const int SqliteReadOnly = 8;

    /// <summary>
    /// Whether SQLite refused a write because the database may not be written (ADR-0068). <b>SQLite is the guard</b>: LUI
    /// asks nothing beforehand, it translates the refusal — <see cref="ReadOnlyRefusal"/>.
    /// </summary>
    /// <param name="exception">The error of SQLite.</param>
    /// <returns><see langword="true"/> when the write was refused for want of rights.</returns>
    internal static bool IsReadOnlyRefusal(SqliteException exception) => exception.SqliteErrorCode == SqliteReadOnly;

    /// <summary>
    /// The exception for a write that SQLite refused (ADR-0068): it names the reason — the catalogue was opened with
    /// <c>OpenReadOnly</c>, or the file or its directory may not be written — the operation and the index. The error of SQLite
    /// is its inner exception.
    /// </summary>
    /// <param name="operation">What was refused, in words: "writing an entry".</param>
    /// <param name="indexName">The index the write was meant for.</param>
    /// <param name="refusal">The error of SQLite.</param>
    /// <returns>The exception to throw.</returns>
    internal LuiReadOnlyException ReadOnlyRefusal(string operation, string indexName, SqliteException refusal) =>
        new(operation, Mode == SqliteOpenMode.ReadOnly ? OpenedReadOnly(operation, indexName) : FileRefused(operation, indexName), refusal);

    /// <summary>
    /// Refuses the transaction of the application on a catalogue that was opened with <c>OpenReadOnly</c> (ADR-0068). SQLite
    /// cannot guard it: the transaction is on the connection of the application, which may write. Everything else is
    /// SQLite's to refuse.
    /// </summary>
    /// <param name="operation">What is refused, in words: "writing an entry".</param>
    /// <param name="indexName">The index the write was meant for.</param>
    /// <param name="transaction">The transaction of the application, if there is one.</param>
    /// <exception cref="LuiReadOnlyException">The catalogue was opened with <c>OpenReadOnly</c>.</exception>
    internal void RefuseTheTransactionOfTheApplication(string operation, string indexName, SqliteTransaction? transaction)
    {
        if (transaction is not null && Mode == SqliteOpenMode.ReadOnly)
        {
            throw new LuiReadOnlyException(operation, OpenedReadOnly(operation, indexName), inner: null);
        }
    }

    private string OpenedReadOnly(string operation, string indexName) =>
        $"The catalog '{Path}' was opened with OpenReadOnly — {operation} (index '{indexName}') is not allowed. "
        + "Open it with LuiCatalog.Open or LuiCatalog.OpenOrCreate to write.";

    private string FileRefused(string operation, string indexName) =>
        $"SQLite refuses to write to '{Path}' — {operation} (index '{indexName}') failed: the file or its directory may not "
        + "be written (rights, a read-only medium, or the '-wal' and '-shm' files cannot be created).";

    /// <summary>
    /// How long Microsoft.Data.Sqlite retries a busy command, in seconds — its smallest value that is not "forever" (0).
    /// The busy timeout of the catalog is the wait of SQLite itself (ADR-0046).
    /// </summary>
    internal const int ProviderRetrySeconds = 1;

    /// <summary>The result code of SQLite for a file that another writer holds, <c>SQLITE_BUSY</c>.</summary>
    internal const int SqliteBusy = 5;

    /// <summary>The lock that serialises the writes of LUI's own: a write takes a connection from the pool, and takes this lock for as long as it writes (one writer per file anyway, ADR-0015, ADR-0046). Nobody outside takes it: <see cref="EnterWriter"/> does, with the limit (ADR-0092).</summary>
    private readonly WriterGate _writerGate = new();

    /// <summary>The lock of the statements of a write of LUI's own (<see cref="HeldWriterGate"/>): only the thread that holds the lock of the writes gets it, so nobody ever waits for it.</summary>
    private readonly Lock _statements = new();

    /// <summary>
    /// The lock for the statements of a write of LUI's own, for a thread that holds the lock of the writes already (<see cref="EnterWriter"/>):
    /// taking it never waits. A thread that does not hold the lock of the writes is a write that slipped past the limit (ADR-0092).
    /// </summary>
    internal Lock HeldWriterGate => _writerGate.IsHeldByCurrentThread
        ? _statements
        : throw new InvalidOperationException("The write lock of the catalog is not held: a write of LUI's own takes it with Database.EnterWriter.");

    /// <summary>
    /// Takes the lock of the writes, and waits for it no longer than the busy timeout of the catalog (ADR-0092): a write that
    /// waits for another write of its own process gives up as one that waits for another process does (ADR-0046) — with the
    /// same exception, <c>SQLITE_BUSY</c>, before its transaction begins. The scope has to be disposed on the thread that took it.
    /// </summary>
    internal WriterScope EnterWriter()
    {
        if (_writerGate.TryEnter(_options.Pragmas.BusyTimeout))
        {
            return new WriterScope(_writerGate);
        }

        throw new SqliteException(
            string.Create(
                CultureInfo.InvariantCulture,
                $"SQLite Error 5: 'database is locked'. The writes of this process that asked before this one held the write lock of the catalog '{Path}' for the whole busy timeout ({BusyTimeoutMilliseconds} ms, LuiPragmas.BusyTimeout): a batch, a sync, Optimize or Rebuild, or many writes at once. Repeat the write, or set a longer busy timeout."),
            SqliteBusy);
    }

    /// <summary>Marks the start of an operation. The returned scope has to be disposed when the operation ends.</summary>
    internal OperationScope Begin()
    {
        lock (_lifetime)
        {
            ThrowIfDisposed();
            _running++;
        }

        return new OperationScope(this);
    }

    /// <summary>Throws when the catalog is disposed.</summary>
    internal void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, _owner);

    /// <summary>Opens a connection with the pragmas of the catalog applied, in the mode of the catalogue.</summary>
    internal SqliteConnection OpenConnection() => Open(ConnectionString);

    /// <summary>
    /// Opens the connection of the read path (ADR-0067): <b>read-only</b>, always — the read path never writes
    /// (ADR-0033), and a read-only connection says it to SQLite instead of a convention. The pragmas are the three of a
    /// connection and not the journal mode, which a read-only connection cannot set.
    /// </summary>
    internal SqliteConnection OpenReadConnection() => Open(ReadConnectionString);

    /// <summary>
    /// The count of the commands LUI creates, and the watch on them — a seam of the tests (ADR-0075, issue #330);
    /// <see langword="null"/> in production, where the connections are plain ones.
    /// </summary>
    internal CommandCounter? CommandCounter { get; set; }

    /// <summary>
    /// Runs right after an operation read the schema counter — the place between the check and the work (ADR-0075). A seam of
    /// the tests: they swap the index there, from another catalog, to see that the check and the work are one step.
    /// </summary>
    internal Action? AfterSchemaCheck { get; set; }

    /// <summary>
    /// The pages of FTS5 that one step of a merge in steps merges — at the end of a linked sync (ADR-0077), at the end of an embedded
    /// sync and in <c>Optimize()</c> of an embedded index (ADR-0093); <see langword="null"/> is the default of each. A seam of the
    /// tests: they make the steps small to see the merge in steps.
    /// </summary>
    internal int? MergePages { get; set; }

    /// <summary>
    /// The leases that a sync of this catalog could not give back when it ended — the file or the write lock was busy (ADR-0092): the index
    /// and the owner. The run that held one is over, so the next sync of that index in this process gives it back before it takes its
    /// own, and does not wait for it to expire.
    /// </summary>
    private readonly HashSet<(string Index, string Owner)> _abandonedLeases = [];

    /// <summary>Remembers the lease of a sync that ended and could not give it back.</summary>
    internal void AbandonLease(string index, string owner)
    {
        lock (_abandonedLeases)
        {
            _abandonedLeases.Add((index, owner));
        }
    }

    /// <summary>The owners of the leases of an index that syncs of this catalog left behind.</summary>
    internal string[] AbandonedLeases(string index)
    {
        lock (_abandonedLeases)
        {
            return [.. _abandonedLeases.Where(lease => string.Equals(lease.Index, index, StringComparison.Ordinal)).Select(lease => lease.Owner)];
        }
    }

    /// <summary>Forgets leases that were given back.</summary>
    internal void ForgetLeases(string index, string[] owners)
    {
        lock (_abandonedLeases)
        {
            foreach (var owner in owners)
            {
                _abandonedLeases.Remove((index, owner));
            }
        }
    }

    /// <summary>
    /// Runs after each transaction of a linked sync has committed, with the phase it was — <c>lease</c>, <c>batch</c>, <c>removal</c>,
    /// <c>merge</c> — outside the write lock, on the thread of the sync; and after each step of the merge of an embedded index
    /// (ADR-0093), with <c>merge</c>. A seam of the tests (ADR-0077); <see langword="null"/> in production.
    /// </summary>
    internal Action<string>? AfterSyncTransaction { get; set; }

    /// <summary>
    /// Runs with <see langword="true"/> when the build of a typo dictionary begins to read the texts of its index and with <see langword="false"/> when it is done —
    /// on the thread of the build. A seam of the tests (ADR-0076): they see that two builds never run at once; <see langword="null"/> in production.
    /// </summary>
    internal Action<bool>? TypoTextsReading { get; set; }

    /// <summary>
    /// SQLite's schema counter — what <c>PRAGMA schema_version</c> reads: a number in the header of the file that changes
    /// whenever a table, an index or a trigger is created or dropped, and not when content is written (ADR-0075). It is
    /// <b>not</b> the LUI format version of <c>lui_meta.schema_version</c> (ADR-0073). One statement on the connection of
    /// the operation; it costs no table read.
    /// </summary>
    /// <param name="connection">A connection to the file.</param>
    /// <param name="transaction">Its transaction, when it has one.</param>
    /// <returns>The counter.</returns>
    internal static long ReadSchemaCounter(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "PRAGMA schema_version;";
        return (long)command.ExecuteScalar()!;
    }

    private SqliteConnection Open(string connectionString)
    {
        var connection = CommandCounter is { } counter
            ? new CountingConnection(connectionString, counter)
            : new SqliteConnection(connectionString);
        try
        {
            connection.Open();

            // Microsoft.Data.Sqlite retries a busy command on its own until the timeout of the command (30 s by default),
            // and every retry waits the busy timeout of SQLite again: the wait was 31 s whatever BusyTimeout said
            // (issue #70). The retries end after the first wait now — one second is the floor, 0 would mean "never" —
            // and the busy timeout of SQLite below is the wait. The timeout of the command bounds only the retries of
            // a busy command, not the time a statement runs (ADR-0046). Commands created afterwards inherit it.
            connection.DefaultTimeout = ProviderRetrySeconds;

            // a physical connection of the pool that has these pragmas already (issue #237) is not given them again
            var handle = connection.Handle;
            if (handle is not null && Configured.TryGetValue(handle, out var applied) && string.Equals(applied, _pragmaStatement, StringComparison.Ordinal))
            {
                return connection;
            }

            // the entry goes first and comes back after the statement ran: a statement that fails half-way leaves no entry that
            // would let the next checkout skip it
            if (handle is not null)
            {
                Configured.Remove(handle);
            }

            using var command = connection.CreateCommand();
            command.CommandText = _pragmaStatement;
            command.ExecuteNonQuery();
            if (handle is not null)
            {
                Configured.AddOrUpdate(handle, _pragmaStatement);
            }

            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Switches the file to write-ahead logging — once, and <b>only when LUI created the file itself</b> (ADR-0066 — the
    /// journal mode). A file that was there keeps its mode, whether it holds tables or not: LUI neither switches it nor
    /// resets it. <c>Open</c> and <c>OpenReadOnly</c> never create the file, so they never set the mode (ADR-0068).
    /// </summary>
    internal void Initialize(SqliteConnection connection)
    {
        if (!_setsJournalMode)
        {
            return;
        }

        using var wal = connection.CreateCommand();
        wal.CommandText = "PRAGMA journal_mode = WAL;";
        wal.ExecuteNonQuery();
    }

    /// <summary>
    /// Waits until the running operations are done, then releases the connections. The pool of
    /// <c>Microsoft.Data.Sqlite</c> belongs to the connection string: it is cleared for every connection that uses it.
    /// </summary>
    public void Dispose()
    {
        lock (_lifetime)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            while (_running > 0)
            {
                Monitor.Wait(_lifetime);
            }
        }

        // The pool of the read connections goes first, the pool of the writes last (ADR-0067, ADR-0070): only a connection
        // that may write checkpoints the write-ahead log into the file and removes the '-wal' and '-shm' when it is the
        // last one to close. A read-only connection cannot, so the connections that may write must not close while one of
        // them is still open.
        using (var reader = new SqliteConnection(ReadConnectionString))
        {
            SqliteConnection.ClearPool(reader);
        }

        // a file that stays locked by a pooled connection cannot be deleted
        using var connection = new SqliteConnection(ConnectionString);
        SqliteConnection.ClearPool(connection);
    }

    /// <summary>
    /// The pragmas of a connection: the three that belong to it (ADR-0066) — the busy timeout, the synchronous and the
    /// cache size. The journal mode is not among them: it is a property of the file, and a read-only connection cannot
    /// set it.
    /// </summary>
    internal string Pragmas()
    {
        var pragmas = _options.Pragmas;
        var timeout = (long)pragmas.BusyTimeout.TotalMilliseconds;
        var statement = string.Create(
            CultureInfo.InvariantCulture,
            $"PRAGMA busy_timeout = {timeout}; PRAGMA synchronous = {SqliteName(pragmas.Synchronous)};");

        if (pragmas.CacheSizeMegabytes is { } cache)
        {
            // a negative cache_size is a size in KiB
            statement += string.Create(CultureInfo.InvariantCulture, $" PRAGMA cache_size = -{cache * 1024L};");
        }

        return statement;
    }

    /// <summary>The name SQLite knows the value of the synchronous under.</summary>
    private static string SqliteName(LuiSynchronous synchronous) => synchronous switch
    {
        LuiSynchronous.Normal => "NORMAL",
        LuiSynchronous.Full => "FULL",
        _ => throw new ArgumentOutOfRangeException(
            nameof(synchronous),
            synchronous,
            $"The synchronous of a connection is {string.Join(" or ", Enum.GetNames<LuiSynchronous>())}."),
    };

    private void End()
    {
        lock (_lifetime)
        {
            _running--;
            if (_running == 0)
            {
                Monitor.PulseAll(_lifetime);
            }
        }
    }

    /// <summary>One running operation; disposing it lets <see cref="Dispose"/> proceed.</summary>
    internal readonly struct OperationScope(Database database) : IDisposable
    {
        public void Dispose() => database.End();
    }

    /// <summary>The lock of the writes, held (<see cref="EnterWriter"/>); disposing it, once and on the thread that took it, gives it back.</summary>
    internal readonly struct WriterScope(WriterGate gate) : IDisposable
    {
        public void Dispose() => gate.Exit();
    }
}
