using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;
using Nordmann.LUI.Indexes;
using Nordmann.LUI.Normalization;
using Nordmann.LUI.Querying;
using Nordmann.LUI.Schema;
using Nordmann.LUI.Storage;
using Nordmann.LUI.Typos;

namespace Nordmann.LUI;

/// <summary>
/// The entry point: knows the path of the file and all indexes of a
/// database (docs/api.md, ADR-0066). A catalog and its indexes are
/// meant to be singletons; they are safe to use from many threads.
/// <para>
/// Every operation opens its own connection from the pool of
/// <c>Microsoft.Data.Sqlite</c>, so reads run in parallel (ADR-0015, ADR-0046).
/// <see cref="Dispose"/> waits for the operations that are running.
/// </para>
/// <para>
/// The catalog is a facade (review DevEx D4): the connections (taken from the pool, ADR-0070) and the lifetime are its
/// <see cref="Storage.Database"/>, the stored definitions and their statements <see cref="IndexStore"/>, the typo
/// dictionaries <see cref="Typos.TypoDictionaries"/>. No layer below the public API knows the catalog.
/// </para>
/// <para>
/// It has two ways into an index (ADR-0033, ADR-0073), both with a definition: <c>Create(definition)</c> creates one — once, after
/// <c>Build()</c> or in the migration of the application — and <c>Index(definition)</c> opens one that is there, without writing
/// anything; the definition names the types, once. Which of them may write is decided by the file: a catalog that was opened
/// read-only refuses every write with a <see cref="LuiReadOnlyException"/>.
/// </para>
/// </summary>
public sealed class LuiCatalog : IDisposable
{
    private readonly LuiCatalogOptions _options;

    // The registry of the payload types, as it was when the catalog was opened (ADR-0072): a copy, so that a later call on the registry
    // the application holds changes nothing; null when the catalog has none
    private readonly FrozenPayloadRegistry? _payloads;

    internal LuiCatalog(string path, SqliteOpenMode mode, bool createdTheFile, LuiCatalogOptions options, FrozenPayloadRegistry? payloads)
    {
        _options = options;
        _payloads = payloads;

        // the serialisation of the indexes that have no declared payload type, and the read path by name: the registry resolves
        // the type the caller asks for (ADR-0072)
        PayloadSerialization = PayloadSerialization.None;
        Database = new Database(this, path, mode, createdTheFile, options);
        StoredIndexes = new StoredIndexes(Database);
        Runtimes = new IndexRuntimes(Database, TypoDictionaries, PayloadSerialization, StoredIndexes);
        IndexDirectory = new IndexDirectory(Database, StoredIndexes, Runtimes, TypoDictionaries, payloads, options.TimeProvider);
        Maintenance = new CatalogMaintenance(Database, StoredIndexes, Runtimes, TypoDictionaries, PayloadSerialization);
    }

    /// <summary>The path of the file the catalog was opened with (ADR-0066).</summary>
    public string Path => Database.Path;

    /// <summary>
    /// Whether the catalog was opened with <see cref="OpenReadOnly"/> (ADR-0068): it reads, and what writes — the triggers, the syncs, the outbox — is a
    /// <see cref="LuiReadOnlyException"/>. It is the way the catalog was opened and nothing else: there is no second switch. The hosting package asks it to refuse
    /// <c>AddLuiOutbox</c> on a catalog that cannot apply an outbox (ADR-0076).
    /// </summary>
    public bool IsReadOnly => Database.Mode == SqliteOpenMode.ReadOnly;

    internal TimeProvider TimeProvider => _options.TimeProvider;

    /// <summary>
    /// How the payloads of an index that has no declared payload type become bytes and back (ADR-0035, ADR-0072): not at all — an index with a
    /// payload type brings the codec of its type.
    /// </summary>
    internal PayloadSerialization PayloadSerialization { get; }

    /// <summary>How many payload types were looked up in the registry — the seam of the tests: once per type, however often it is used (ADR-0072).</summary>
    internal int PayloadLookups => _payloads?.Lookups ?? 0;

    /// <summary>The database: the connections it hands out, the lock of the writes, the operations that are running.</summary>
    internal Database Database { get; }

    /// <summary>The typo dictionaries of the indexes, one per index.</summary>
    internal TypoDictionaries TypoDictionaries { get; } = new();

    /// <summary>
    /// The stored definitions, in memory (ADR-0075): read when the catalog is opened, and again when the schema counter of
    /// the file changed, an index was created or dropped here, or an unknown name was asked for.
    /// </summary>
    internal StoredIndexes StoredIndexes { get; }

    /// <summary>The runtime of every index that was opened through a definition: built once, kept as long as its definition holds (ADR-0075).</summary>
    internal IndexRuntimes Runtimes { get; }

    /// <summary>The directory of the indexes and their handles: creating, opening, dropping.</summary>
    internal IndexDirectory IndexDirectory { get; }

    /// <summary>The maintenance by name.</summary>
    internal CatalogMaintenance Maintenance { get; }

    /// <summary>
    /// Opens the catalog of a file that is there, and <b>writes nothing</b> (ADR-0068): it checks the SQLite that is loaded and
    /// that the file is a catalog — a SQLite database with a <c>lui_meta</c>. A file that is not there, or is no catalog,
    /// is a <see cref="LuiCatalogNotFoundException"/>: <c>Open</c> never creates a file and never turns one into a catalog;
    /// <see cref="OpenOrCreate"/> does.
    /// <para>
    /// <b>The journal mode of the file stays what it is</b>: <c>Open</c> never sets it. LUI sets the write-ahead logging
    /// only in the one case where it creates the file itself, in <see cref="OpenOrCreate"/>.
    /// </para>
    /// <para>
    /// The path is a <b>file path</b> (ADR-0066): LUI builds every connection itself — pooling on, a private cache — and
    /// the application never sees a connection string. An empty path, <c>:memory:</c>, a URI (<c>file:…</c>), a
    /// connection string (<c>Data Source=…</c>) and a directory are refused.
    /// </para>
    /// </summary>
    /// <param name="path">The file of the catalog: the one of the application, or a file of LUI's own (ADR-0014).</param>
    /// <param name="options">The settings; <see langword="null"/> takes the defaults.</param>
    /// <returns>The catalog; dispose it when the application ends.</returns>
    /// <exception cref="ArgumentException">The path is empty, <c>:memory:</c>, a URI, a connection string or a directory.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A value of <see cref="LuiCatalogOptions.Pragmas"/> is out of its bounds.</exception>
    /// <exception cref="LuiCatalogNotFoundException">There is no file at the path, or the file is no catalog.</exception>
    /// <exception cref="LuiReadOnlyException">A catalog in write-ahead logging in a directory that may not be written.</exception>
    /// <exception cref="LuiEnvironmentException">
    /// SQLite is too old, has no FTS5 trigram tokenizer, or folds text
    /// differently from the table the library was measured with.
    /// </exception>
    public static LuiCatalog Open(string path, LuiCatalogOptions? options = null) =>
        CatalogFile.Open(path, options, SqliteOpenMode.ReadWrite, create: false);

    /// <summary>
    /// Opens a catalog and sets the file up completely (ADR-0068): the file is created when it is missing, and
    /// <c>lui_meta</c> is created when the file has none — in a new file, and in the database of an application. A file
    /// that is a catalog already is not written.
    /// <para>
    /// <b>This sets the journal mode of the file — in one case only: when LUI creates the file itself.</b> A new file
    /// is put into write-ahead logging, once. A file that is there keeps the mode it has, whether it is empty or not:
    /// the file is the application's, and LUI does not change it.
    /// </para>
    /// <para>
    /// The path is a <b>file path</b> (ADR-0066): LUI builds every connection itself — pooling on, a private cache — and
    /// the application never sees a connection string. An empty path, <c>:memory:</c>, a URI (<c>file:…</c>), a
    /// connection string (<c>Data Source=…</c>) and a directory are refused.
    /// </para>
    /// </summary>
    /// <param name="path">The file of the catalog: the one of the application, or a file of LUI's own (ADR-0014).</param>
    /// <param name="options">The settings; <see langword="null"/> takes the defaults.</param>
    /// <returns>The catalog; dispose it when the application ends.</returns>
    /// <exception cref="ArgumentException">The path is empty, <c>:memory:</c>, a URI, a connection string or a directory.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A value of <see cref="LuiCatalogOptions.Pragmas"/> is out of its bounds.</exception>
    /// <exception cref="DirectoryNotFoundException">The directory of the file is missing: LUI creates the file, not its directory.</exception>
    /// <exception cref="LuiCatalogNotFoundException">The file is there and is no SQLite database.</exception>
    /// <exception cref="LuiReadOnlyException">The file or its directory may not be written.</exception>
    /// <exception cref="LuiEnvironmentException">
    /// SQLite is too old, has no FTS5 trigram tokenizer, or folds text
    /// differently from the table the library was measured with.
    /// </exception>
    public static LuiCatalog OpenOrCreate(string path, LuiCatalogOptions? options = null) =>
        CatalogFile.Open(path, options, SqliteOpenMode.ReadWriteCreate, create: true);

    /// <summary>
    /// Opens a catalog that may only be read (ADR-0068): every connection of it is read-only, SQLite refuses every write,
    /// and LUI turns the refusal into a <see cref="LuiReadOnlyException"/> that names the reason. Like <see cref="Open"/>
    /// it checks the file and writes nothing: the file has to be there, and it has to be a catalog. The journal mode is
    /// never touched.
    /// </summary>
    /// <param name="path">The file of the catalog.</param>
    /// <param name="options">The settings; <see langword="null"/> takes the defaults.</param>
    /// <returns>The catalog; dispose it when the application ends.</returns>
    /// <exception cref="ArgumentException">The path is empty, <c>:memory:</c>, a URI, a connection string or a directory.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A value of <see cref="LuiCatalogOptions.Pragmas"/> is out of its bounds.</exception>
    /// <exception cref="LuiCatalogNotFoundException">There is no file at the path, or the file is no catalog.</exception>
    /// <exception cref="LuiReadOnlyException">A catalog in write-ahead logging in a directory that may not be written: SQLite cannot create its <c>-wal</c> and <c>-shm</c> files.</exception>
    public static LuiCatalog OpenReadOnly(string path, LuiCatalogOptions? options = null) =>
        CatalogFile.Open(path, options, SqliteOpenMode.ReadOnly, create: false);

    /// <summary>
    /// Creates the index of a definition, or opens it if it exists with the same definition — safe on every start
    /// (ADR-0073). An embedded definition gives an embedded handle. The index is created only: <b>nothing is synced and no
    /// trigger is installed</b>. A different stored definition throws a <see cref="LuiDefinitionMismatchException"/>
    /// that names the fields — the similarity is no part of the comparison. LUI does not migrate a definition: to change
    /// one, <see cref="DropIndex"/> the index, create it again and fill it, or give the new definition a new name.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <param name="definition">The declaration of the index.</param>
    /// <returns>The handle of the index; it reads and writes.</returns>
    /// <exception cref="LuiConfigurationException">The definition is not valid.</exception>
    /// <exception cref="LuiDefinitionMismatchException">The index exists with another definition.</exception>
    /// <exception cref="LuiReadOnlyException">The file may not be written.</exception>
    public LuiEmbeddedIndex<TKey> Create<TKey>(LuiIndexDefinition<TKey> definition)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(definition);
        IndexDirectory.Create(definition);
        return Index(definition);
    }

    /// <summary>
    /// Creates the index of a linked definition, or opens it if it exists with the same definition (ADR-0073), and checks
    /// the table of the application every time the stored definition is this one or there is none (another one is a mismatch first). The index starts empty: <b>nothing is synced and no trigger is
    /// installed</b> — <c>CreateTriggers()</c> installs the triggers if the application wants them, and then <c>Sync()</c> fills the index: the triggers come first, so that no row written in between is lost.
    /// The table is the application's own schema and has to exist before this call. A new index reports
    /// <c>NeedsInitialSync == true</c> until its first complete <c>Sync()</c>; LUI does nothing on its own (ADR-0077).
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <param name="definition">The declaration of the index.</param>
    /// <returns>The handle of the index; it reads and syncs.</returns>
    /// <exception cref="LuiConfigurationException">The definition is not valid.</exception>
    /// <exception cref="LuiDefinitionMismatchException">The index exists with another definition.</exception>
    /// <exception cref="LuiLinkedTableException">The table or a column is missing, or the key is not what the key type needs (the table's INTEGER PRIMARY KEY; for <c>string</c> one text column with a binary primary key).</exception>
    /// <exception cref="LuiReadOnlyException">The file may not be written.</exception>
    public LuiLinkedIndex<TKey> Create<TKey>(LuiLinkedIndexDefinition<TKey> definition)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(definition);
        IndexDirectory.Create(definition);
        return Index(definition);
    }

    /// <summary>
    /// Creates the index of a definition with a payload, or opens it if it exists with the same definition (ADR-0073). The
    /// handle writes typed payloads, which the serializer that the <see cref="LuiCatalogOptions.Payloads"/> registry of the catalog
    /// holds for <typeparamref name="TPayload"/> serializes; the type is looked up <b>before</b> anything is written, and the index
    /// stores the name of the payload type and the format of that serializer (ADR-0072). Everything else is as for
    /// <see cref="Create{TKey}(LuiIndexDefinition{TKey})"/>.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TPayload">The type of the payload.</typeparam>
    /// <param name="definition">The declaration of the index.</param>
    /// <returns>The handle of the index; it reads and writes.</returns>
    /// <exception cref="LuiConfigurationException">The definition is not valid, the catalog has no registry, or the registry does not know the payload type — or two contexts do.</exception>
    /// <exception cref="LuiDefinitionMismatchException">The index exists with another definition.</exception>
    /// <exception cref="LuiReadOnlyException">The file may not be written.</exception>
    public LuiEmbeddedIndex<TKey, TPayload> Create<TKey, TPayload>(LuiIndexDefinition<TKey, TPayload> definition)
        where TKey : notnull
        where TPayload : notnull
    {
        ArgumentNullException.ThrowIfNull(definition);
        IndexDirectory.Create(definition);
        return Index(definition);
    }

    /// <summary>
    /// Creates the index of a linked definition with a payload, or opens it if it exists with the same definition
    /// (ADR-0073), and checks the table of the application every time the stored definition is this one or there is none. The map of the definition builds the payload; the
    /// index starts empty: <b>nothing is synced and no trigger is installed</b>, and <c>NeedsInitialSync</c> is <see langword="true"/>
    /// until its first complete <c>Sync()</c> (ADR-0077).
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TPayload">The type the map builds.</typeparam>
    /// <param name="definition">The declaration of the index.</param>
    /// <returns>The handle of the index; it reads and syncs.</returns>
    /// <exception cref="LuiConfigurationException">The definition is not valid.</exception>
    /// <exception cref="LuiDefinitionMismatchException">The index exists with another definition.</exception>
    /// <exception cref="LuiLinkedTableException">The table or a column is missing, or the key is not what the key type needs (the table's INTEGER PRIMARY KEY; for <c>string</c> one text column with a binary primary key).</exception>
    /// <exception cref="LuiReadOnlyException">The file may not be written.</exception>
    public LuiLinkedIndex<TKey, TPayload> Create<TKey, TPayload>(LuiLinkedIndexDefinition<TKey, TPayload> definition)
        where TKey : notnull
        where TPayload : notnull
    {
        ArgumentNullException.ThrowIfNull(definition);
        IndexDirectory.Create(definition);
        return Index(definition);
    }

    /// <summary>
    /// Creates or opens several definitions <b>in one transaction</b> (ADR-0073): all or none. The exception names the
    /// definition that failed, and a name that occurs twice throws an <see cref="ArgumentException"/> before anything is
    /// written. It returns nothing — a variable typed <see cref="LuiIndexDefinitionBase"/> binds here; the handles come from
    /// <c>Index(definition)</c>.
    /// </summary>
    /// <param name="definitions">The declarations of the indexes.</param>
    /// <exception cref="ArgumentException">A name occurs twice, or a definition is missing.</exception>
    /// <exception cref="LuiConfigurationException">A definition is not valid.</exception>
    /// <exception cref="LuiDefinitionMismatchException">An index exists with another definition; nothing was created.</exception>
    /// <exception cref="LuiLinkedTableException">The table of a linked definition is missing or does not fit it; the message names the index, and nothing was created.</exception>
    /// <exception cref="LuiReadOnlyException">The file may not be written.</exception>
    public void Create(params LuiIndexDefinitionBase[] definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        IndexDirectory.CreateAll(definitions);
    }

    /// <summary>
    /// Opens the index of a definition that exists, and writes nothing (ADR-0073): one name for both sources — an
    /// embedded definition gives an embedded handle, a linked definition a linked one. The stored definition is compared with
    /// the declared one; the similarity of the definition takes effect, it is code. A catalog that was opened with
    /// <c>OpenReadOnly</c> checks its definitions with this call instead of <c>Create</c>.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <param name="definition">The declaration of the index.</param>
    /// <returns>The handle of the index; it reads, and it writes if the file allows it.</returns>
    /// <exception cref="LuiConfigurationException">The definition is not valid.</exception>
    /// <exception cref="LuiIndexNotFoundException">There is no index of that name in the database.</exception>
    /// <exception cref="LuiDefinitionMismatchException">The stored definition is another one; the message names the fields.</exception>
    public LuiEmbeddedIndex<TKey> Index<TKey>(LuiIndexDefinition<TKey> definition)
        where TKey : notnull =>
        IndexDirectory.HandleOf(definition, static (runtime, database) => new LuiEmbeddedIndex<TKey>(database, (EmbeddedIndex)runtime.Index));

    /// <summary>
    /// Opens the index of a linked definition that exists, and writes nothing (ADR-0073) — the same call as for an
    /// embedded definition: one name for both sources.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <param name="definition">The declaration of the index.</param>
    /// <returns>The handle of the index; it reads and syncs, if the file allows it.</returns>
    /// <exception cref="LuiConfigurationException">The definition is not valid.</exception>
    /// <exception cref="LuiIndexNotFoundException">There is no index of that name in the database.</exception>
    /// <exception cref="LuiDefinitionMismatchException">The stored definition is another one; the message names the fields.</exception>
    public LuiLinkedIndex<TKey> Index<TKey>(LuiLinkedIndexDefinition<TKey> definition)
        where TKey : notnull =>
        IndexDirectory.HandleOf(definition, static (runtime, database) => new LuiLinkedIndex<TKey>(database, (LinkedIndex)runtime.Index));

    /// <summary>
    /// Opens the index of a definition with a payload that exists, and writes nothing (ADR-0073); the stored definition is
    /// compared with the declared one, as for a definition without payload — and the name of the payload type and the format of its serializer are two of the compared fields (ADR-0072).
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TPayload">The type of the payload.</typeparam>
    /// <param name="definition">The declaration of the index.</param>
    /// <returns>The handle of the index; it reads, and it writes if the file allows it.</returns>
    /// <exception cref="LuiConfigurationException">The definition is not valid, the catalog has no registry, or the registry does not know the payload type — or two contexts do.</exception>
    /// <exception cref="LuiIndexNotFoundException">There is no index of that name in the database.</exception>
    /// <exception cref="LuiDefinitionMismatchException">The stored definition is another one; the message names the fields.</exception>
    public LuiEmbeddedIndex<TKey, TPayload> Index<TKey, TPayload>(LuiIndexDefinition<TKey, TPayload> definition)
        where TKey : notnull
        where TPayload : notnull =>
        IndexDirectory.HandleOf(
            definition,
            static (runtime, database) => new LuiEmbeddedIndex<TKey, TPayload>(database, (EmbeddedIndex)runtime.Index));

    /// <summary>
    /// Opens the index of a linked definition with a payload that exists, and writes nothing (ADR-0073). The columns of the
    /// payload are compared with the stored ones; the map of the definition is code and takes effect.
    /// </summary>
    /// <typeparam name="TKey">The type of the keys.</typeparam>
    /// <typeparam name="TPayload">The type the map builds.</typeparam>
    /// <param name="definition">The declaration of the index.</param>
    /// <returns>The handle of the index; it reads and syncs, if the file allows it.</returns>
    /// <exception cref="LuiConfigurationException">The definition is not valid.</exception>
    /// <exception cref="LuiIndexNotFoundException">There is no index of that name in the database.</exception>
    /// <exception cref="LuiDefinitionMismatchException">The stored definition is another one; the message names the fields.</exception>
    public LuiLinkedIndex<TKey, TPayload> Index<TKey, TPayload>(LuiLinkedIndexDefinition<TKey, TPayload> definition)
        where TKey : notnull
        where TPayload : notnull =>
        IndexDirectory.HandleOf(definition, static (runtime, database) => new LuiLinkedIndex<TKey, TPayload>(database, (LinkedIndex)runtime.Index));

    /// <summary>
    /// Builds the typo dictionary of every index of the catalog (ADR-0043) — the warm-up of a host in one call.
    /// <para>
    /// The dictionary belongs to the index of the catalog, not to the instance of it: an index that the application
    /// opens later sees the same dictionary and reports it as built (ADR-0025).
    /// </para>
    /// <para>
    /// The build takes seconds and needs memory — 194 MB for the 685,739 words of the corpus <c>words.txt</c> (<c>docs/typo-dictionary.md</c>). A host that wants corrections
    /// from its first query warms the catalog at the start; <see cref="Initialize"/> does it, with the rest of the start
    /// (ADR-0076).
    /// </para>
    /// </summary>
    /// <param name="cancellationToken">Checked between the indexes.</param>
    /// <exception cref="LuiDefinitionMismatchException">
    /// An index of the file was written by another version of the library (another LUI format, another folding).
    /// </exception>
    public void WarmUpTypoDictionaries(CancellationToken cancellationToken = default) => Maintenance.WarmUpAll(cancellationToken);

    /// <summary>
    /// Builds the typo dictionary of the named indexes (ADR-0043) — for a catalog whose indexes do not all correct typos:
    /// a dictionary costs memory, 194 MB for the 685,739 words of the corpus <c>words.txt</c> (<c>docs/typo-dictionary.md</c>), and an index whose queries correct nothing needs
    /// none.
    /// </summary>
    /// <param name="names">The names of the indexes, embedded or linked.</param>
    /// <param name="cancellationToken">Checked between the indexes.</param>
    /// <exception cref="LuiIndexNotFoundException">The catalog holds no index of one of the names.</exception>
    /// <exception cref="LuiDefinitionMismatchException">
    /// One of the indexes was written by another version of the library (another LUI format, another folding).
    /// </exception>
    public void WarmUpTypoDictionaries(IEnumerable<string> names, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(names);
        Maintenance.WarmUp(names, cancellationToken);
    }

    /// <summary>
    /// Describes every index of the catalog, by what is stored (ADR-0076) — for a tool, an admin endpoint or a health check that
    /// knows neither the definitions of the application nor its payload types. The list is in the order of the names.
    /// <para>
    /// <b>The definition fields</b> (the source, the kind, the payload type and its format, the key type, the typo distance) come from the
    /// definitions in the memory of the catalog (ADR-0075): no statement reads them. The only statement of the call asks whether the
    /// SQLite schema counter of the file moved; only then the definitions are read again — so an index that another process created or
    /// dropped is in the list. <b>The state fields</b> are read when the call is made: the state of the typo dictionary, from the dictionaries
    /// of this catalog — <c>NotBuilt</c> says that <i>this</i> catalog has not built it —, and <see cref="LuiIndexInfo.NeedsInitialization"/> (#266): the dictionary,
    /// and for each <b>linked</b> index the triggers, the flag of the first sync and its lease, read from the file in one snapshot with the guard of every
    /// operation (an embedded index costs no statement). Nothing else of the state is in the list — <see cref="Count(string)"/> and
    /// <see cref="Check(string)"/> are asked by name, and cost what they cost.
    /// </para>
    /// </summary>
    /// <returns>One record per index; empty when the catalog holds none. It is a snapshot.</returns>
    /// <exception cref="LuiDefinitionMismatchException">A row of the file cannot be read: another LUI format, another folding, a key type or a kind this version does not know, a definition of <c>null</c> or of malformed JSON (the error of the parser is the inner exception). It names the index, and the list is not given around it: <see cref="DropIndex"/> is the way out.</exception>
    /// <exception cref="ObjectDisposedException">The catalog is disposed.</exception>
    public IReadOnlyList<LuiIndexInfo> Indexes()
    {
        Database.ThrowIfDisposed();
        return Maintenance.Indexes();
    }

    /// <summary>
    /// Brings every index to the state an application needs at the start of a process (ADR-0076) — <b>one explicit, synchronous call</b> with good defaults, in LUI's order,
    /// driven by the state of each index. LUI never does it on its own: without this call — or the single steps — a linked index has no triggers and no first sync, and a typo-tolerant
    /// index never corrects (a query never builds its dictionary, ADR-0042), and <see cref="LuiIndexInfo.NeedsInitialization"/> says so. The application decides <b>when</b> and
    /// <b>on which thread</b>; there is no <c>InitializeAsync</c> — the work is synchronous SQLite, and a <c>Task.Run</c> around it would only pretend otherwise.
    /// <para>
    /// <b>The order</b>, step by step across the selected indexes: (1) the triggers of every linked index whose triggers are missing or stale — <c>CreateTriggers()</c>, idempotent,
    /// before the sync, so that a row written in between is noted (ADR-0077); (2) the first complete sync of every linked index that still needs one, one after the other and in batches;
    /// (3) the outbox of every linked index, once; (4) the typo dictionaries, last — so that they know the words of the syncs and the outbox — and <b>one after the other</b>, so that the
    /// peak memory is that of the largest dictionary and not the sum. Each step runs only for the index whose state needs it, read first: a second call right after the first does nothing.
    /// A typo dictionary is built only for an index that has no file step left (no triggers missing, no first sync due or running elsewhere); the reason stays, and the next call builds it.
    /// Typo dictionaries are per process: every process builds its own — expected work, not a repetition. Each takes seconds and some hundred MB at the size of the German word list, so with
    /// several typo-tolerant indexes the time adds up.
    /// </para>
    /// <para>
    /// <b>Several processes.</b> The first sync of a linked index is guarded by the lease of ADR-0077. When another process holds it, this call skips that sync — and the steps after
    /// it for that index — and reports <see cref="LuiInitializationNeeds.InitialSyncRunningElsewhere"/>: it does not wait and does not fail. Of two processes that start together exactly
    /// one runs the sync. The triggers are idempotent, and the outbox is applied by one writer at a time (ADR-0046).
    /// </para>
    /// <para>
    /// <b>A failing index</b> does not stop the others: its failing step is recorded, its later steps are skipped, the other indexes go on, and at the end the call throws a
    /// <see cref="LuiInitializeException"/> with the complete report and the error of every failed index. <b>Cancellation</b> is checked between the steps and inside the syncs; it throws
    /// an <see cref="OperationCanceledException"/>, what was finished stays, and the next call continues by state.
    /// </para>
    /// <para>
    /// <b>A catalog opened with <see cref="OpenReadOnly"/></b> builds the typo dictionaries and nothing else: the file steps cannot be done and are left to the writing process.
    /// <see cref="LuiIndexInfo.NeedsInitialization"/> reports them, so a reader can tell "not ready yet" from "ready" — but its readiness looks only at
    /// <see cref="LuiInitializationNeeds.TypoDictionary"/>.
    /// </para>
    /// </summary>
    /// <param name="options">What to do and for which indexes; <see langword="null"/> is everything, for every index of the catalog.</param>
    /// <param name="cancellationToken">Checked between the steps and inside the syncs.</param>
    /// <returns>What was done, one line per index.</returns>
    /// <exception cref="LuiIndexNotFoundException">A definition of <see cref="LuiInitializeOptions.Indexes"/> names an index that does not exist — before any step.</exception>
    /// <exception cref="LuiInitializeException">One or more indexes failed, after every other index was initialized.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled; what was finished stays. The errors of indexes that had failed by then are not carried: <see cref="LuiIndexInfo.NeedsInitialization"/> still names what they need, and the next call runs their steps again.</exception>
    /// <exception cref="ObjectDisposedException">The catalog is disposed.</exception>
    public LuiInitializeReport Initialize(LuiInitializeOptions? options = null, CancellationToken cancellationToken = default)
    {
        Database.ThrowIfDisposed();
        return new CatalogInitialization(this, options ?? new LuiInitializeOptions(), cancellationToken).Run();
    }

    /// <summary>
    /// The number of the entries of an index, by name (ADR-0076) — embedded or linked, without its definition and without a payload
    /// type. It meets the guard of ADR-0075 like the count of a handle: the schema counter is read in the snapshot of the count.
    /// </summary>
    /// <param name="name">The name of the index.</param>
    /// <returns>The count.</returns>
    /// <exception cref="ArgumentException">The name is no index name.</exception>
    /// <exception cref="LuiIndexNotFoundException">There is no index of that name in the database — or it was dropped under the call.</exception>
    /// <exception cref="LuiDefinitionMismatchException">The index was written by another version of the library (another LUI format, another folding), or its stored definition cannot be read (<c>null</c>, malformed JSON): the exception names the index, and <see cref="DropIndex"/> is the way out.</exception>
    /// <exception cref="ObjectDisposedException">The catalog is disposed.</exception>
    public long Count(string name) => Maintenance.Count(name);

    /// <summary>
    /// Checks the structure of an index, by name (ADR-0076): an embedded one — its definition, its triggers and FTS5's integrity check
    /// against the content table; a linked one — its definition, its table and its entries against the rows of the table. The report
    /// carries no keys. <b>It reads no payload and calls no map</b> (the payload columns of a linked index are stored, and the table is checked to still have them): whether the stored payloads can be read is the question of
    /// <c>CheckPayloads()</c> on a typed handle, which needs the payload type.
    /// <para>
    /// FTS5's integrity check is an insert that is rolled back and reads the whole index, so the check holds the write lock of the file for as long as it takes, and it needs a connection that may write: a catalog opened with
    /// <see cref="OpenReadOnly"/> refuses it with a <see cref="LuiReadOnlyException"/>, as the check of a handle does.
    /// </para>
    /// </summary>
    /// <param name="name">The name of the index.</param>
    /// <returns>The report.</returns>
    /// <exception cref="ArgumentException">The name is no index name.</exception>
    /// <exception cref="LuiIndexNotFoundException">There is no index of that name in the database — or it was dropped under the call.</exception>
    /// <exception cref="LuiDefinitionMismatchException">The index was written by another version of the library (another LUI format, another folding), or its stored definition cannot be read (<c>null</c>, malformed JSON): the exception names the index, and <see cref="DropIndex"/> is the way out.</exception>
    /// <exception cref="LuiReadOnlyException">The file may not be written.</exception>
    /// <exception cref="ObjectDisposedException">The catalog is disposed.</exception>
    public LuiIntegrityReport Check(string name) => Maintenance.Check(name);

    /// <summary>
    /// Merges the search index of an index into one segment, by name (ADR-0076) — embedded or linked, without its definition; of an
    /// embedded index in steps, each in a transaction of its own (ADR-0093).
    /// </summary>
    /// <param name="name">The name of the index.</param>
    /// <exception cref="ArgumentException">The name is no index name.</exception>
    /// <exception cref="LuiIndexNotFoundException">There is no index of that name in the database — or it was dropped under the call.</exception>
    /// <exception cref="LuiDefinitionMismatchException">The index was written by another version of the library (another LUI format, another folding), or its stored definition cannot be read (<c>null</c>, malformed JSON): the exception names the index, and <see cref="DropIndex"/> is the way out.</exception>
    /// <exception cref="LuiReadOnlyException">The file may not be written; the message names the index.</exception>
    /// <exception cref="ObjectDisposedException">The catalog is disposed.</exception>
    public void Optimize(string name) => Maintenance.Optimize(name);

    /// <summary>
    /// Rebuilds the search index of an embedded index from its content table, by name (ADR-0076): the triggers anew, the search index
    /// anew, merged — one transaction, whatever the payload type of the index is; no payload is read. It is for an <b>embedded</b> index
    /// only: the content of a linked index is the application's table, and its search index is built from it by <c>Sync()</c> on its handle.
    /// </summary>
    /// <param name="name">The name of the index.</param>
    /// <exception cref="ArgumentException">The name is no index name.</exception>
    /// <exception cref="LuiIndexNotFoundException">There is no index of that name in the database — or it was dropped under the call.</exception>
    /// <exception cref="InvalidOperationException">The index is a linked one: "'chefs' is a linked index; drop it with DropIndex, create it and Sync() it to build its search index anew."</exception>
    /// <exception cref="LuiDefinitionMismatchException">The index was written by another version of the library (another LUI format, another folding), or its stored definition cannot be read (<c>null</c>, malformed JSON): the exception names the index, and <see cref="DropIndex"/> is the way out.</exception>
    /// <exception cref="LuiReadOnlyException">The file may not be written; the message names the index.</exception>
    /// <exception cref="ObjectDisposedException">The catalog is disposed.</exception>
    public void Rebuild(string name) => Maintenance.Rebuild(name);

    /// <summary>
    /// Applies the outbox of every linked index of the catalog: the rows the triggers noted come into the index
    /// (ADR-0015, ADR-0043).
    /// <para>
    /// The table of the application is not touched — the outbox is brought into the index, and the index is as current
    /// as the last call.
    /// </para>
    /// </summary>
    /// <param name="cancellationToken">Checked between the indexes.</param>
    /// <returns>The number of rows brought in.</returns>
    /// <exception cref="LuiDefinitionMismatchException">
    /// An index of the file was written by another version of the library (another LUI format, another folding).
    /// </exception>
    public int ApplyPending(CancellationToken cancellationToken = default)
    {
        return Maintenance.ApplyPending(cancellationToken);
    }

    /// <summary>
    /// Removes an index with its tables, indexes and triggers and its row in <c>lui_meta</c>. It works whatever
    /// the stored definition is — it is the way out of a <see cref="LuiDefinitionMismatchException"/>. Index
    /// objects that were created before do not survive it: create the index again and use the new object.
    /// <para>
    /// For a <c>Linked</c> index the application's table and its rows stay. Its triggers, if the index has some on
    /// the table, are removed only with <paramref name="dropTriggers"/>: they write into the tables that go, so they
    /// cannot stay — but a migration of the application may count on them, and their removal is not done silently
    /// (review of pull request 16, M3). <b>After the drop and a new <c>Create()</c> a linked index is empty and has no
    /// triggers</b>: <c>CreateTriggers()</c> — or the migration — sets them again, <b>first</b>, and then <c>Sync()</c> fills it: a row written in between is noted by the triggers and not lost.
    /// </para>
    /// <para>
    /// <b>A row that cannot be read</b> — a definition of <c>null</c> or of malformed JSON — is dropped as what its source column says (ADR-0076):
    /// a <c>Linked</c> row with its outbox, search index and entries, and with the refusal of its triggers; an <c>Embedded</c> row as an embedded
    /// index. A row whose source is neither is refused, and nothing is removed.
    /// </para>
    /// </summary>
    /// <param name="name">The name of the index.</param>
    /// <param name="dropTriggers">Removes the triggers of a linked index on the application's table, too.</param>
    /// <returns><see langword="true"/> when the index existed.</returns>
    /// <exception cref="InvalidOperationException">A linked index has triggers, and <paramref name="dropTriggers"/> is not set.</exception>
    /// <exception cref="LuiDefinitionMismatchException">The row of the index cannot be read, and its source column is neither <c>Embedded</c> nor <c>Linked</c>: nothing is removed.</exception>
    /// <exception cref="LuiReadOnlyException">The file may not be written.</exception>
    public bool DropIndex(string name, bool dropTriggers = false)
    {
        Identifier.ValidateIndexName(name, nameof(name));
        return IndexDirectory.Drop(name, dropTriggers);
    }

    /// <summary>
    /// Waits until the running operations are done, then releases the
    /// connections. Operations that start afterwards throw
    /// <see cref="ObjectDisposedException"/>.
    /// <para>
    /// The connection pool of <c>Microsoft.Data.Sqlite</c> belongs to the connection
    /// string: disposing a catalog clears the pool of <b>every</b> connection that uses
    /// the same string, the application's own included. At the end of the process that
    /// is what is wanted; if a catalog is disposed and opened again at run time, give
    /// LUI its own connection string (for instance another <c>Default Timeout</c>).
    /// </para>
    /// </summary>
    public void Dispose() => Database.Dispose();

}
