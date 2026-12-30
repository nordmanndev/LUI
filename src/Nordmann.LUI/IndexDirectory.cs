using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;
using Nordmann.LUI.Indexes;
using Nordmann.LUI.Querying;
using Nordmann.LUI.Schema;
using Nordmann.LUI.Storage;
using Nordmann.LUI.Typos;

namespace Nordmann.LUI;

/// <summary>
/// The directory of the indexes of a catalog and their handles (issue #351, ADR-0075): a definition of the application is
/// created in the file, it finds its stored index, and it gets its handle — the same handle for the same definition, for
/// as long as the index is not dropped. Dropping an index is here too: it makes the handles that were handed out stale.
/// </summary>
/// <param name="database">The database of the catalog.</param>
/// <param name="storedIndexes">The definitions the file holds, as the catalog read them.</param>
/// <param name="runtimes">What builds the runtime of an index.</param>
/// <param name="typoDictionaries">The typo dictionaries of the catalog.</param>
/// <param name="payloads">The registry of the payload types as it was when the catalog was opened; <see langword="null"/> when the catalog has none.</param>
/// <param name="timeProvider">The clock of the catalog.</param>
internal sealed class IndexDirectory(
    Database database,
    StoredIndexes storedIndexes,
    IndexRuntimes runtimes,
    TypoDictionaries typoDictionaries,
    FrozenPayloadRegistry? payloads,
    TimeProvider timeProvider)
{
    private readonly FrozenPayloadRegistry? _payloads = payloads;

    private Database Database { get; } = database;

    private StoredIndexes StoredIndexes { get; } = storedIndexes;

    private IndexRuntimes Runtimes { get; } = runtimes;

    private TypoDictionaries TypoDictionaries { get; } = typoDictionaries;

    private TimeProvider TimeProvider { get; } = timeProvider;

    // The handles that were handed out, by the definition object (ADR-0075): the same definition gets the same handle, and
    // the lookup allocates nothing and executes no SQL. The table does not keep a definition alive.
    private readonly ConditionalWeakTable<LuiIndexDefinitionBase, HandleOfDefinition> _handles = [];
    private readonly Lock _handleGate = new();

    // The guards of the handles that are alive — held weakly, so that a handle which outlives its definition object is still found
    // by DropIndex (the table above lets go of a definition that is collected).
    private readonly List<WeakReference<IndexGuard>> _guards = [];
    private int _pruneAt = 64;

    /// <summary>How many handles of definitions are alive in the catalog — the seam of the tests of the lifetime (ADR-0075).</summary>
    internal int CachedHandles => _handles.Count();

    /// <summary>Creates the indexes of a list of definitions in one transaction: all of them, or none (ADR-0073).</summary>
    /// <param name="definitions">The definitions; the caller has checked that the list is there.</param>
    internal void CreateAll(LuiIndexDefinitionBase[] definitions)
    {
        Database.ThrowIfDisposed();

        // every definition is resolved, and its serializer is found in the registry, before the first write: a definition that is not
        // valid, or whose payload type is not registered, fails here with its name and nothing is created
        var resolved = new List<(ResolvedIndex Index, IndexDefinition Declared)>(definitions.Length);
        foreach (var definition in definitions)
        {
            ArgumentNullException.ThrowIfNull(definition, nameof(definitions));
            var index = definition.Resolve();
            resolved.Add((index, DeclaredOf(definition, index, out _)));
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in resolved.Select(index => index.Index.Name).Where(name => !names.Add(name)))
        {
            throw new ArgumentException($"The index '{name}' is declared twice: a name occurs once in a call of Create.", nameof(definitions));
        }

        if (resolved.Count == 0)
        {
            return;
        }

        var sources = resolved.Select(index => PrepareCreate(index.Index.Name, index.Index.Description, index.Declared)).ToArray();
        IndexStore.CreateAll(Database, [.. sources.Select(source => (source.Source, source.Verify))], TimeProvider.GetUtcNow());
        _ = StoredIndexes.Reload();
    }

    /// <summary>
    /// Creates the index of a definition in the file, or checks that it is there with the same definition — the typed way
    /// (ADR-0073): the file and the definitions in memory are written, the handle comes from <c>Index(definition)</c>.
    /// </summary>
    /// <param name="definition">The declaration of the index.</param>
    internal void Create(LuiIndexDefinitionBase definition)
    {
        Database.ThrowIfDisposed();
        var resolved = definition.Resolve();
        _ = CreateInFile(resolved.Name, resolved.Description, DeclaredOf(definition, resolved, out _));
    }

    /// <summary>
    /// The definition as it is declared, in the form <c>lui_meta</c> stores it (ADR-0072): the description, the key type — and, for an
    /// embedded definition with a payload, the <b>name of the payload type and the format</b> of the serializer that the registry of the
    /// catalog holds for it. The serializer is looked up here, <b>before</b> anything is written or opened: a type that the registry does
    /// not know (or that two contexts know) is a <see cref="LuiConfigurationException"/> that names the definition, and no index is
    /// created for it. A linked definition, and an embedded one without a payload, store neither field and need no registry.
    /// </summary>
    /// <param name="definition">The declaration of the index.</param>
    /// <param name="resolved">The definition after its first use.</param>
    /// <param name="codec">The serializer of the payload type; <see langword="null"/> when the definition has none to find.</param>
    /// <returns>The definition as it would be stored.</returns>
    /// <exception cref="LuiConfigurationException">The catalog has no registry, the registry does not know the payload type, or two contexts do.</exception>
    private IndexDefinition DeclaredOf(LuiIndexDefinitionBase definition, ResolvedIndex resolved, out PayloadCodec? codec)
    {
        codec = null;
        if (definition.PayloadType is null || definition.Source != LuiIndexSource.Embedded)
        {
            return resolved.Description.ToStored(resolved.KeyType);
        }

        if (_payloads is null)
        {
            throw new LuiConfigurationException(
                $"The index definition '{resolved.Name}' has the payload type '{definition.PayloadType.FullName}', and the catalog has no payload "
                + "registry: set LuiCatalogOptions.Payloads = new LuiPayloadRegistry().Use(context), with the type listed in the JSON context "
                + "([JsonSerializable]) or registered with Use<T>(serializer).");
        }

        codec = definition.ResolveCodec(_payloads, resolved.Name);
        return resolved.Description.ToStored(resolved.KeyType, codec is null ? null : new PayloadFingerprint(codec.TypeName, codec.Format));
    }

    /// <summary>
    /// Creates the index in one transaction that holds the write lock and reads <c>lui_meta</c> inside it — two processes
    /// cannot both create it: one creates, the other finds it and compares (ADR-0075) — and reads the definitions of the file
    /// into memory.
    /// </summary>
    /// <returns>The source of the index.</returns>
    private ContentSource CreateInFile(string name, IndexDescription description, IndexDefinition declared)
    {
        var (source, verify) = PrepareCreate(name, description, declared);
        IndexStore.Create(Database, source, TimeProvider.GetUtcNow(), verify);
        _ = StoredIndexes.Reload();
        return source;
    }

    /// <summary>The source of a description, and — for a linked index — the check of the application's table.</summary>
    private static (ContentSource Source, Action<SqliteConnection, SqliteTransaction>? Verify) PrepareCreate(
        string name,
        IndexDescription description,
        IndexDefinition definition)
    {
        if (description.Source == LuiIndexSource.Embedded)
        {
            return (new EmbeddedSource(name, definition), null);
        }

        var link = description.Link!;
        var columns = link.PayloadColumns ?? [];
        var source = LinkedSource.For(name, definition);
        return (source, (connection, transaction) => LinkedTable.Verify(connection, transaction, link, columns, source.TextKeys));
    }

    /// <summary>
    /// The handle of a definition (ADR-0075): the one that was handed out for this definition object, or — at the first call —
    /// the handle over the runtime of the index. After the first call it is a lookup: no allocation, no SQL, and the
    /// definition is not compared again; a handle whose runtime failed (the index was dropped, or created again with another
    /// definition) is replaced by looking at the stored definitions once more.
    /// </summary>
    /// <param name="definition">The declaration of the index.</param>
    /// <param name="make">Puts the handle over the runtime.</param>
    /// <returns>The handle.</returns>
    internal THandle HandleOf<THandle>(LuiIndexDefinitionBase definition, Func<IndexRuntime, Database, THandle> make)
        where THandle : class
    {
        ArgumentNullException.ThrowIfNull(definition);
        Database.ThrowIfDisposed();

        return _handles.TryGetValue(definition, out var handed) && !handed.Guard.HasFailed
            ? (THandle)handed.Handle
            : OpenFirst(definition, make);
    }

    /// <summary>A seam of the tests (ADR-0075): runs when a call has entered the slow path of the open call, before it judges anything.</summary>
    internal Action? AfterSlowPathStarted { get; set; }

    /// <summary>A seam of the tests (ADR-0075): runs when a call has judged the stored definition and has not yet taken the lock of the handles.</summary>
    internal Action? BeforeHandleLock { get; set; }

    /// <summary>A seam of the tests (ADR-0075): runs in <c>DropIndex</c>, under the lock of the handles, after the handles are marked and before the definitions are read again.</summary>
    internal Action? AfterHandlesMarked { get; set; }

    /// <summary>A seam of the tests (ADR-0075, #413): whether the calling thread holds the lock of the handles.</summary>
    internal bool HoldsHandleLock => _handleGate.IsHeldByCurrentThread;

    /// <summary>
    /// The first call of a definition, and the call after its handle failed: the stored definition is found in memory, compared
    /// with the declared one, and the runtime is built. The handles are made and replaced under one lock, and a handle that failed
    /// is removed only there, and only when it is still the one in the table: a definition object has <b>one</b> handle, and no
    /// handle that was handed out escapes <c>DropIndex</c>. <c>DropIndex</c> moves the schema counter of the file (#287), marks the
    /// handles and reads the definitions again under the same lock, so a call that judged a snapshot from before it — its counter
    /// is not the one of the current snapshot when the call has the lock — judges again instead of building on it.
    /// </summary>
    private THandle OpenFirst<THandle>(LuiIndexDefinitionBase definition, Func<IndexRuntime, Database, THandle> make)
        where THandle : class
    {
        AfterSlowPathStarted?.Invoke();

        while (true)
        {
            ResolvedIndex resolved;
            IndexStoreEntry entry;
            StoredIndexes.Snapshot snapshot;
            PayloadCodec? codec;
            try
            {
                resolved = definition.Resolve();

                // the serializer of the payload type is looked up here, once for the runtime that is built below (ADR-0072): an unregistered
                // type is refused at this call, and the name and the format it stands for are compared with the stored ones
                entry = FindStored(resolved.Name, DeclaredOf(definition, resolved, out codec), out snapshot);
            }
            catch
            {
                // a handle that failed is not kept — whether the definition finds its index again or not
                lock (_handleGate)
                {
                    if (_handles.TryGetValue(definition, out var failed) && failed.Guard.HasFailed)
                    {
                        _ = _handles.Remove(definition);
                    }
                }

                throw;
            }

            BeforeHandleLock?.Invoke();
            lock (_handleGate)
            {
                if (_handles.TryGetValue(definition, out var handed) && !handed.Guard.HasFailed)
                {
                    return (THandle)handed.Handle;
                }

                // DropIndex changes the counter, and replaces the snapshot under this lock: a reload that read the same counter is no reason to judge again
                if (StoredIndexes.Current.Counter != snapshot.Counter)
                {
                    continue;
                }

                var runtime = Runtimes.Build(resolved, entry, snapshot.Counter, codec);
                var handle = make(runtime, Database);
                _handles.AddOrUpdate(definition, new HandleOfDefinition(handle, runtime.Guard));
                Track(runtime.Guard);
                return handle;
            }
        }
    }

    /// <summary>
    /// The stored index of a name, from the definitions in memory, after the comparison with the declared one. The definitions in
    /// memory may be old — another process may have created, dropped or created the index again — so an answer that is "not
    /// found" or a mismatch is thrown only when the file has been looked at for the snapshot it was judged on: while
    /// <see cref="StoredIndexes.Refresh"/> says that the snapshot of the catalog is of another counter now or the file moved, the
    /// decision is made again from the current snapshot, and the call throws only from one whose counter is still the file's.
    /// </summary>
    /// <param name="name">The validated name of the index.</param>
    /// <param name="declared">The definition the application declared.</param>
    /// <param name="snapshot">The definitions the answer was read from.</param>
    /// <returns>What <c>lui_meta</c> holds about the index.</returns>
    /// <exception cref="LuiIndexNotFoundException">There is no index of that name in the database.</exception>
    /// <exception cref="LuiDefinitionMismatchException">The stored definition is another one; the message names the fields.</exception>
    private IndexStoreEntry FindStored(string name, IndexDefinition declared, out StoredIndexes.Snapshot snapshot)
    {
        while (true)
        {
            var entry = StoredIndexes.Find(name, out snapshot) ?? throw new LuiIndexNotFoundException(name);

            // an entry that cannot be read — another fold table, another key type, another LUI format — is a mismatch like another
            // definition: it is thrown only from a snapshot that has been compared with the file, because the migrator who drops the
            // index and creates it again is seen only there
            LuiDefinitionMismatchException? unreadable = null;
            try
            {
                entry.EnsureReadable(name);
            }
            catch (LuiDefinitionMismatchException exception)
            {
                unreadable = exception;
            }

            if (unreadable is null && entry.Definition == declared)
            {
                return entry;
            }

            if (!StoredIndexes.Refresh(snapshot))
            {
                throw unreadable ?? IndexStore.Mismatch(name, entry.Definition, declared);
            }
        }
    }

    /// <summary>
    /// The index was dropped by this catalog: every handle that was handed out for it is stale from now on — the guard of its
    /// runtime says so — and the next open call builds a new one.
    /// </summary>
    /// <param name="name">The name of the index.</param>
    private void StaleHandlesOf(string name)
    {
        // the guards that were marked or are dead are let go: a failed guard fails for ever, and its handle is replaced
        _ = _guards.RemoveAll(reference =>
        {
            if (!reference.TryGetTarget(out var guard))
            {
                return true;
            }

            if (!string.Equals(guard.Name, name, StringComparison.Ordinal))
            {
                return false;
            }

            guard.Dropped();
            return true;
        });
    }

    /// <summary>Remembers the guard of a handle that was made, weakly; the list is cleaned of the dead ones when it has doubled.</summary>
    /// <param name="guard">The guard of the runtime of the handle.</param>
    private void Track(IndexGuard guard)
    {
        if (_guards.Count >= _pruneAt)
        {
            _ = _guards.RemoveAll(reference => !reference.TryGetTarget(out _));
            _pruneAt = Math.Max(64, _guards.Count * 2);
        }

        _guards.Add(new WeakReference<IndexGuard>(guard));
    }

    /// <summary>A handle that was handed out for a definition, and the guard of the runtime it is a view of.</summary>
    private sealed record HandleOfDefinition(object Handle, IndexGuard Guard);

    /// <summary>Removes an index from the file and lets go of what the catalog holds of it: its typo dictionary, its handles, its definition in memory.</summary>
    /// <param name="name">The name of the index; the caller has validated it.</param>
    /// <param name="dropTriggers">Removes the triggers of a linked index on the application's table, too.</param>
    /// <returns><see langword="true"/> when the index existed.</returns>
    internal bool Drop(string name, bool dropTriggers)
    {
        var existed = IndexStore.Drop(Database, name, dropTriggers);

        // under the lock of the handles: a call that makes a handle takes it, too, and finds either its handle marked or the snapshot
        // of the definitions at the counter the drop moved
        lock (_handleGate)
        {
            // the words of the dropped index are not the words of the next one
            TypoDictionaries.Forget(name);

            // the handles that were handed out for it are stale from now on, and the definitions in memory are the file's
            StaleHandlesOf(name);
            AfterHandlesMarked?.Invoke();
            _ = StoredIndexes.Reload();
        }

        return existed;
    }
}
