using Microsoft.Data.Sqlite;

namespace Nordmann.LUI.Testing;

/// <summary>
/// A database file of its own for one test, deleted afterwards. A file and not
/// <c>:memory:</c>, because every connection of the pool must see the same
/// database — that is how the library works.
/// </summary>
public sealed class TestDatabase : IDisposable
{
    private readonly string _path;
    private readonly bool _keep;

    private readonly List<LuiCatalog> _catalogs = [];

    public TestDatabase()
        : this(null)
    {
    }

    /// <summary>
    /// A database at a fixed path that is kept when the test ends — for the
    /// measurements, whose corpus takes minutes to build.
    /// </summary>
    public TestDatabase(string? keepAt)
    {
        _keep = keepAt is not null;
        _path = keepAt ?? Path.Combine(Path.GetTempPath(), $"lui-test-{Guid.NewGuid():N}.db");
        if (keepAt is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(keepAt))!);
        }
    }

    public string FilePath => _path;

    /// <summary>The connection string of the plain connections of the test — the catalog builds its own (ADR-0066).</summary>
    public string ConnectionString => $"Data Source={_path}";

    public LuiCatalog Open(LuiCatalogOptions? options = null)
    {
        // the payloads of the tests are chips and recipe cards (ADR-0072: the registry of the catalog); a test that wants
        // another registry, or none, says so in its options or opens the catalog itself
        options ??= new LuiCatalogOptions();
        options = options.Payloads is null ? options with { Payloads = new LuiPayloadRegistry().Use(ChipJsonContext.Default) } : options;

        var catalog = LuiCatalog.OpenOrCreate(FilePath, options);
        _catalogs.Add(catalog);
        return catalog;
    }

    /// <summary>
    /// Creates the file with a table of its own, as an application does: the file is there before LUI opens it, so LUI
    /// keeps its journal mode — LUI sets the mode only in a file it creates itself (ADR-0066 — the journal mode).
    /// </summary>
    public void PrepareWithATable()
    {
        using var connection = Connect();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE app(id INTEGER PRIMARY KEY);";
        command.ExecuteNonQuery();
    }

    /// <summary>A plain connection, for looking at what the library left in the file.</summary>
    public SqliteConnection Connect()
    {
        var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        return connection;
    }

    /// <summary>
    /// The size of the database file in megabytes, after a checkpoint has moved the write-ahead log into it — what an
    /// application has on its disk (ADR-0020, "Dateigröße").
    /// </summary>
    public double FileMegabytes()
    {
        using (var connection = Connect())
        using (var checkpoint = connection.CreateCommand())
        {
            checkpoint.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            checkpoint.ExecuteNonQuery();
        }

        return new FileInfo(_path).Length / 1_048_576.0;
    }

    /// <summary>Closes the idle connections of this file: see <see cref="ClearPoolOf"/>.</summary>
    public void ClearPool() => ClearPoolOf(_path);

    /// <summary>
    /// Closes the idle connections of one file and of no other (issue #311): the plain ones of the test
    /// (<c>Data Source=…</c>) and the ones of a catalog on the file, in each of its three modes. A catalog holds no
    /// connection of its own (ADR-0067), so once its pools are empty the file has no connection left.
    /// <para>
    /// Never the pools of the whole process (the provider's <c>ClearAllPools</c>): the test classes run in parallel, and when
    /// the last connection of a file closes, SQLite checkpoints the write-ahead log into the file and removes it; the next
    /// connection creates it again, empty. A test that compares the bytes of its file would see a write that nothing of its
    /// own made.
    /// </para>
    /// </summary>
    /// <param name="path">The path of the file.</param>
    public static void ClearPoolOf(string path)
    {
        // the connection strings of a catalog are the ones of Database.BuildConnectionString: the full path, the mode,
        // pooling and a private cache; ConnectionPoolPerFileTests holds the two in step. The read-only pool goes first: a read-only
        // connection that closes last cannot checkpoint the log and remove it (ADR-0067, ADR-0070).
        var fullPath = Path.GetFullPath(path);
        string OfTheCatalog(SqliteOpenMode mode) =>
            new SqliteConnectionStringBuilder { DataSource = fullPath, Mode = mode, Pooling = true, Cache = SqliteCacheMode.Private }.ToString();

        string[] connectionStrings =
        [
            OfTheCatalog(SqliteOpenMode.ReadOnly),
            $"Data Source={path}",
            OfTheCatalog(SqliteOpenMode.ReadWrite),
            OfTheCatalog(SqliteOpenMode.ReadWriteCreate),
        ];

        foreach (var connectionString in connectionStrings)
        {
            using var connection = new SqliteConnection(connectionString);
            SqliteConnection.ClearPool(connection);
        }
    }

    public T Scalar<T>(string sql)
    {
        using var connection = Connect();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (T)Convert.ChangeType(command.ExecuteScalar()!, typeof(T), System.Globalization.CultureInfo.InvariantCulture);
    }

    public void Dispose()
    {
        foreach (var catalog in _catalogs)
        {
            catalog.Dispose();
        }

        ClearPool();

        if (_keep)
        {
            return;
        }

        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            DeleteWhenTheFileIsFree(_path + suffix);
        }
    }

    /// <summary>
    /// Deletes a file of the database — and waits for the file to be free. A file that is still open cannot be deleted,
    /// and the handle of the operating system is released a moment after the last connection is closed: the teardown of
    /// a test waits for the event it needs, not for a fixed window, and the deadline only stops a hang (ADR-0050).
    /// </summary>
    /// <param name="path">The file to delete.</param>
    private static void DeleteWhenTheFileIsFree(string path)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);

        while (true)
        {
            try
            {
                File.Delete(path);
                return;
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                Thread.Sleep(25);
            }
        }
    }
}
