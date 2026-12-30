using Microsoft.Data.Sqlite;
using Nordmann.LUI.Indexes;
using Nordmann.LUI.Normalization;
using Nordmann.LUI.Querying;
using Nordmann.LUI.Schema;
using Nordmann.LUI.Storage;

namespace Nordmann.LUI;

/// <summary>
/// The file of a catalog and its opening (issue #351): the path is checked, the file is created when it may be, the
/// catalog is set up or verified in it, and an error of the opening is said in the words of LUI (ADR-0068, ADR-0078).
/// The three ways to open of <see cref="LuiCatalog"/> come here. It builds the catalog, so it is the one part that knows
/// it; of the indexes it knows only that their definitions are read once the file is open.
/// </summary>
internal static class CatalogFile
{
    /// <summary>The oldest SQLite the library runs on: the trigram tokenizer needs <c>remove_diacritics</c>.</summary>
    internal static readonly Version MinimumSqliteVersion = new(3, 45, 0);

    /// <summary>The primary result code of SQLite for a file that cannot be opened (<c>SQLITE_CANTOPEN</c>).</summary>
    private const int SqliteCannotOpen = 14;

    /// <summary>The primary result code of SQLite for a file that is no database (<c>SQLITE_NOTADB</c>).</summary>
    private const int SqliteNotADatabase = 26;

    /// <summary>
    /// Opens the catalog: the path is checked, the settings are checked, the environment is checked — and only then the
    /// file is touched. A value that is out of its bounds is refused <b>before</b> a connection is opened, so a file that
    /// is not written is not created either (ADR-0066).
    /// </summary>
    internal static LuiCatalog Open(string path, LuiCatalogOptions? options, SqliteOpenMode mode, bool create)
    {
        var fullPath = ValidatePath(path);
        options ??= new LuiCatalogOptions();
        ValidatePragmas(options.Pragmas);
        var payloads = FreezePayloads(options);

        EnsureSqliteVersion(LoadedSqliteVersion());
        FoldProbe.EnsureVerified();

        var createdTheFile = create && CreateTheFile(fullPath);

        var catalog = new LuiCatalog(fullPath, mode, createdTheFile, options, payloads);
        try
        {
            if (create)
            {
                IndexStore.SetUp(catalog.Database);
            }
            else
            {
                IndexStore.Verify(catalog.Database);
            }

            // every stored definition, once (ADR-0075): opening an index afterwards is a lookup
            _ = catalog.StoredIndexes.Reload();
            return catalog;
        }
        catch (SqliteException exception) when (MeansNoCatalog(exception, fullPath))
        {
            catalog.Dispose();
            DiscardTheFileWhenItIsStillEmpty(fullPath, createdTheFile);
            throw Translate(exception, fullPath, create);
        }
        catch (SqliteException exception) when (Database.IsReadOnlyRefusal(exception))
        {
            catalog.Dispose();
            DiscardTheFileWhenItIsStillEmpty(fullPath, createdTheFile);
            throw new LuiReadOnlyException(
                "opening the catalog",
                create
                    ? $"SQLite refuses to set up '{fullPath}': the file or its directory may not be written, so 'lui_meta' cannot be "
                      + "created. Give the process write access, or open the catalog with LuiCatalog.Open or LuiCatalog.OpenReadOnly."
                    : $"SQLite refuses to open '{fullPath}': the directory '{System.IO.Path.GetDirectoryName(fullPath)}' (or the file) may not "
                      + "be written, and a catalog in write-ahead logging needs its '-wal' and '-shm' files even to read. Give the "
                      + "process write access to the directory, or open a copy of the file in a directory that may be written.",
                exception);
        }
        catch
        {
            catalog.Dispose();
            DiscardTheFileWhenItIsStillEmpty(fullPath, createdTheFile);
            throw;
        }
    }

    /// <summary>
    /// Whether SQLite's error says that there is no catalogue at the path (ADR-0068): the file is not there
    /// (<c>SQLITE_CANTOPEN</c>, and the file system confirms that there is no file — a directory that may not be searched
    /// is a problem of rights, not a missing file), or it is no database (<c>SQLITE_NOTADB</c>). Every other error stays what
    /// it is.
    /// </summary>
    private static bool MeansNoCatalog(SqliteException exception, string fullPath) =>
        exception.SqliteErrorCode == SqliteNotADatabase
        || (exception.SqliteErrorCode == SqliteCannotOpen && FileIsMissing(fullPath));

    /// <summary>
    /// Asks the file system after SQLite refused: the file is missing, or it is not known (no rights, a broken link). Asked
    /// <b>after</b> the refusal, never before the open — there is no window between the check and the open.
    /// </summary>
    private static bool FileIsMissing(string fullPath)
    {
        try
        {
            _ = File.GetAttributes(fullPath);
            return false;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>The exception of LUI for an error that <see cref="MeansNoCatalog"/> recognised.</summary>
    private static LuiCatalogNotFoundException Translate(SqliteException exception, string fullPath, bool create) =>
        exception.SqliteErrorCode != SqliteNotADatabase
            ? new LuiCatalogNotFoundException(fullPath)
            : new LuiCatalogNotFoundException(
                fullPath,
                create
                    ? $"The file '{fullPath}' exists and is no SQLite database, so LuiCatalog.OpenOrCreate cannot set it up. "
                      + "Correct the path, or remove the file."
                    : $"The file '{fullPath}' is no SQLite database, so it is no catalog. Correct the path; LuiCatalog.OpenOrCreate "
                      + "creates a catalog in a file that does not exist yet, or in a SQLite database.",
                exception);

    /// <summary>
    /// Takes back a file that LUI created and that is still empty when the opening failed (ADR-0066). A file that is
    /// empty has not got its write-ahead logging yet, and the next <see cref="LuiCatalog.OpenOrCreate"/> would find a file that is
    /// there and never set it. A file that has content already carries the mode LUI gave it, and stays. Best effort:
    /// a file that cannot be deleted is left as it is.
    /// </summary>
    /// <param name="fullPath">The full path of the file.</param>
    /// <param name="createdTheFile">Whether LUI created the file.</param>
    private static void DiscardTheFileWhenItIsStillEmpty(string fullPath, bool createdTheFile)
    {
        if (!createdTheFile)
        {
            return;
        }

        try
        {
            if (new FileInfo(fullPath) is { Exists: true, Length: 0 })
            {
                File.Delete(fullPath);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // the opening failed already; the file stays, and the error of the opening is the one that is reported
        }
    }

    /// <summary>The names the provider knows for the file of a connection string (ADR-0078).</summary>
    private static readonly string[] FileKeywords = ["Data Source", "DataSource", "Filename"];

    /// <summary>
    /// The keyword that makes the text a connection string of the provider and not a path (issue #233, ADR-0078), or
    /// <see langword="null"/>: one of its parts, split at the semicolon, names the file with a keyword of the provider —
    /// <c>Data Source</c>, <c>DataSource</c> or <c>Filename</c>, the three names the provider knows for the file. Until
    /// 0.2.0 the catalogue took such a string; taken as a path it would create a file that is literally called
    /// <c>Data Source=app.db</c>. An equals sign alone is no connection string: a file may have one in its name. The
    /// keyword is returned in the provider's spelling, never in the caller's: nothing of the input goes into a message.
    /// </summary>
    private static string? ConnectionStringKeyword(string path)
    {
        foreach (var part in path.Split(';'))
        {
            var sign = part.IndexOf('=', StringComparison.Ordinal);
            if (sign <= 0)
            {
                continue;
            }

            var keyword = part.AsSpan(0, sign).Trim();
            foreach (var known in FileKeywords)
            {
                if (keyword.Equals(known, StringComparison.OrdinalIgnoreCase))
                {
                    return known;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// The path of the file of the catalog (ADR-0066): a file path, resolved with <see cref="Path.GetFullPath(string)"/>.
    /// An empty path, <c>:memory:</c>, a URI (<c>file:…</c>), a connection string and a directory are refused — deliberately: an encrypted
    /// database, a VFS of its own and a URI file name are not supported.
    /// </summary>
    /// <param name="path">The path the application gave.</param>
    /// <returns>The full path of the file.</returns>
    /// <exception cref="ArgumentException">The path is empty, <c>:memory:</c>, a URI, a connection string, a directory or no path at all.</exception>
    private static string ValidatePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (path.Equals(":memory:", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "The path of the catalog is a file path: ':memory:' is not one.",
                nameof(path));
        }

        if (path.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "The path of the catalog is a file path: a URI ('file:…') is not one.",
                nameof(path));
        }

        if (ConnectionStringKeyword(path) is { } keyword)
        {
            // the text is not repeated: a connection string can carry a password, and this message lands in a log (ADR-0078)
            throw new ArgumentException(
                $"The path of the catalog is a file path, and this is a connection string: it names the file with '{keyword}='. Pass the file itself — the value of '{keyword}'.",
                nameof(path));
        }

        string fullPath;
        try
        {
            fullPath = System.IO.Path.GetFullPath(path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new ArgumentException($"The path of the catalog is a file path: '{path}' is not one.", nameof(path), exception);
        }

        return Directory.Exists(fullPath)
            ? throw new ArgumentException($"The path of the catalog is a file path: '{path}' is a directory.", nameof(path))
            : fullPath;
    }

    /// <summary>
    /// Creates the file — <see cref="LuiCatalog.OpenOrCreate"/> only (ADR-0068) — and it creates it itself, before SQLite does: that is
    /// how LUI knows the file is its own to set up (ADR-0066 — the journal mode). The file is created exclusively, so of two processes that
    /// open a missing file at the same time one creates it and sets the journal mode, and the other finds a file that is
    /// there and leaves it alone. <c>Open</c> and <c>OpenReadOnly</c> do not call this: their connections never create a file,
    /// and the refusal of SQLite is what says that it is missing.
    /// </summary>
    /// <param name="fullPath">The full path of the file.</param>
    /// <returns>Whether LUI created the file.</returns>
    private static bool CreateTheFile(string fullPath)
    {
        if (File.Exists(fullPath))
        {
            return false;
        }

        try
        {
            using var file = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite);
            return true;
        }
        catch (IOException) when (File.Exists(fullPath))
        {
            return false;
        }
        catch (UnauthorizedAccessException exception)
        {
            throw new LuiReadOnlyException(
                "creating the file of the catalog",
                $"The catalog '{fullPath}' cannot be created: the process may not write to the directory.",
                exception);
        }
    }

    /// <summary>The registry of the payload types is frozen when the catalog is opened (ADR-0072): the catalog works on a copy.</summary>
    /// <param name="options">The options of the catalog.</param>
    /// <returns>The copy of the registry; <see langword="null"/> when there is none.</returns>
    private static FrozenPayloadRegistry? FreezePayloads(LuiCatalogOptions options) => options.Payloads?.Freeze();

    /// <summary>
    /// The bounds of the settings of the connections (ADR-0066): the busy timeout is one second to ten minutes, the
    /// synchronous is one of the two values of <see cref="LuiSynchronous"/>, and the cache size is 1 to 1024 megabytes.
    /// </summary>
    /// <param name="pragmas">The settings of the connections.</param>
    /// <exception cref="ArgumentNullException">The settings are missing.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A value is out of its bounds.</exception>
    private static void ValidatePragmas(LuiPragmas pragmas)
    {
        ArgumentNullException.ThrowIfNull(pragmas);

        Setting.InRange(pragmas.BusyTimeout, TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(10), nameof(LuiPragmas.BusyTimeout));
        Setting.Defined(pragmas.Synchronous, nameof(LuiPragmas.Synchronous));

        if (pragmas.CacheSizeMegabytes is { } cache)
        {
            Setting.InRange(cache, 1, 1024, nameof(LuiPragmas.CacheSizeMegabytes));
        }
    }

    /// <summary>The version of the SQLite library of this process — the same for every connection.</summary>
    private static string LoadedSqliteVersion()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var command = Sql.Command(connection, transaction: null, "SELECT sqlite_version();");
        return (string)command.ExecuteScalar()!;
    }

    /// <summary>Refuses a SQLite older than <see cref="MinimumSqliteVersion"/>, naming both versions.</summary>
    internal static void EnsureSqliteVersion(string loaded)
    {
        if (!Version.TryParse(loaded, out var parsed) || parsed < MinimumSqliteVersion)
        {
            throw new LuiEnvironmentException(
                $"LUI needs SQLite {MinimumSqliteVersion} or newer (the trigram tokenizer with "
                + $"remove_diacritics); the loaded SQLite is {loaded}.");
        }
    }
}
