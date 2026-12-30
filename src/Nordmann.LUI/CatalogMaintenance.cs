using Nordmann.LUI.Indexes;
using Nordmann.LUI.Querying;
using Nordmann.LUI.Schema;
using Nordmann.LUI.Storage;
using Nordmann.LUI.Typos;

namespace Nordmann.LUI;

/// <summary>
/// The maintenance of a catalog (issue #351, ADR-0076): the operations that take the name of an index and need no
/// definition of the application — count, check, optimize, rebuild, the outbox of the linked indexes, the typo
/// dictionaries, and the list of what the file holds. Each one works on the index as the file holds it now.
/// </summary>
/// <param name="database">The database of the catalog.</param>
/// <param name="storedIndexes">The definitions the file holds, as the catalog read them.</param>
/// <param name="runtimes">What builds the runtime of an index.</param>
/// <param name="typoDictionaries">The typo dictionaries of the catalog.</param>
/// <param name="payloadSerialization">The serialisation of an index that is opened by name: none.</param>
internal sealed class CatalogMaintenance(
    Database database,
    StoredIndexes storedIndexes,
    IndexRuntimes runtimes,
    TypoDictionaries typoDictionaries,
    PayloadSerialization payloadSerialization)
{
    private Database Database { get; } = database;

    private StoredIndexes StoredIndexes { get; } = storedIndexes;

    private IndexRuntimes Runtimes { get; } = runtimes;

    private TypoDictionaries TypoDictionaries { get; } = typoDictionaries;

    private PayloadSerialization PayloadSerialization { get; } = payloadSerialization;

    /// <summary>Builds the typo dictionary of every index of the catalog that has none in this process.</summary>
    /// <param name="cancellationToken">Ends the builds between two indexes and inside one.</param>
    internal void WarmUpAll(CancellationToken cancellationToken) =>
        WarmUpEach(IndexStore.ReadIndexNames(Database), cancellationToken);

    /// <summary>Builds the typo dictionaries of the indexes of a list of names; every name is checked before the first build.</summary>
    /// <param name="names">The names; the caller has checked that the list is there.</param>
    /// <param name="cancellationToken">Ends the builds between two indexes and inside one.</param>
    internal void WarmUp(IEnumerable<string> names, CancellationToken cancellationToken)
    {
        // every name is checked before the first build: a typo in the list fails at once, not after minutes of building
        var checkedNames = names.ToArray();
        foreach (var name in checkedNames)
        {
            ReadEntry(name);
        }

        WarmUpEach(checkedNames, cancellationToken);
    }

    /// <summary>Builds the dictionary of each index of the list, one after the other.</summary>
    /// <param name="names">The names of the indexes.</param>
    /// <param name="cancellationToken">Checked between the indexes.</param>
    private void WarmUpEach(IEnumerable<string> names, CancellationToken cancellationToken)
    {
        foreach (var name in names)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var entry = ReadEntry(name);
            if (string.Equals(entry.Source, EmbeddedSource.SourceName, StringComparison.Ordinal))
            {
                OpenEmbedded(name, entry).WarmUpTypoDictionary(cancellationToken);
            }
            else
            {
                OpenLinked(name, entry.Definition, new NoPayload(name)).WarmUpTypoDictionary(cancellationToken);
            }
        }
    }

    /// <summary>What the file holds about every index of the catalog, by name, with what each needs at its start (ADR-0076).</summary>
    /// <returns>One entry per index, in the order of the names.</returns>
    internal IReadOnlyList<LuiIndexInfo> Indexes()
    {
        _ = StoredIndexes.ReloadIfChanged();

        var infos = new List<LuiIndexInfo>();
        foreach (var (name, stored) in StoredIndexes.Current.Entries.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            // a row that cannot be read says what is wrong with it when it is read again; an index that was dropped meanwhile is not listed
            var entry = stored ?? IndexStore.ReadIndex(Database, name);
            if (entry is null)
            {
                continue;
            }

            entry.EnsureReadable(name);
            var definition = entry.Definition;
            var linked = string.Equals(entry.Source, LinkedSource.SourceName, StringComparison.Ordinal);
            var typoState = TypoDictionaries.StateOf(name, definition.ToJson());

            // what the index needs at its start (ADR-0076): the dictionary of this process — and for a linked index the state of the file, read by
            // name with the guard of every operation. An index that was dropped under the call is not listed, as one dropped before it is not
            LuiInitializationNeeds needs;
            try
            {
                needs = NeedsOf(name, linked, definition.TypoDistance, typoState);
            }
            catch (LuiIndexNotFoundException)
            {
                continue;
            }

            infos.Add(
                new LuiIndexInfo
                {
                    Name = name,
                    Source = linked ? LuiIndexSource.Linked : LuiIndexSource.Embedded,
                    Kind = entry.Kind,
                    PayloadType = definition.PayloadTypeName,
                    PayloadFormat = definition.PayloadFormat,
                    KeyType = KeyCodec.TypeOf(definition.KeyType),
                    TypoDistance = definition.TypoDistance,
                    TypoReach = definition.Reach,
                    TypoDictionaryState = typoState,
                    NeedsInitialization = needs,
                });
        }

        return infos;
    }

    /// <summary>
    /// What an index needs at its start (ADR-0076): the dictionary of this process, and for a linked index the state of the file — the triggers, the flag of the first sync, the lease —
    /// read by name with the guard of every operation.
    /// </summary>
    private LuiInitializationNeeds NeedsOf(string name, bool linked, LuiTypoDistance distance, LuiTypoDictionaryState typoState)
    {
        var needs = distance != LuiTypoDistance.None && typoState != LuiTypoDictionaryState.Current ? LuiInitializationNeeds.TypoDictionary : LuiInitializationNeeds.None;
        return linked ? needs | Maintain(name, runtime => ((LinkedIndex)runtime.Index).ReadInitializationState().Needs) : needs;
    }

    /// <summary>The number of entries of an index, by name.</summary>
    /// <param name="name">The name of the index.</param>
    /// <returns>The number of entries.</returns>
    internal long Count(string name) => Maintain(name, runtime => runtime.Index.Count());

    /// <summary>The integrity check of an index, by name.</summary>
    /// <param name="name">The name of the index.</param>
    /// <returns>The findings.</returns>
    internal LuiIntegrityReport Check(string name) => Maintain(name, runtime => runtime.Index.Check());

    /// <summary>Merges the search index of an index, by name.</summary>
    /// <param name="name">The name of the index.</param>
    internal void Optimize(string name) =>
        Maintain(
            name,
            runtime =>
            {
                runtime.Index.Optimize();
                return true;
            });

    /// <summary>Builds the search index of an embedded index anew, by name; a linked index is refused.</summary>
    /// <param name="name">The name of the index.</param>
    internal void Rebuild(string name) =>
        Maintain(
            name,
            runtime =>
            {
                ((EmbeddedIndex)runtime.Index).Rebuild();
                return true;
            },
            entry => string.Equals(entry.Source, LinkedSource.SourceName, StringComparison.Ordinal)
                ? new InvalidOperationException($"'{name}' is a linked index; drop it with DropIndex, create it and Sync() it to build its search index anew.")
                : null);

    /// <summary>
    /// The runtime of an index by its stored definition, for one operation by name (ADR-0076). The name is looked up in the definitions
    /// in memory — an unknown name reloads them once and is remembered as missing until the schema counter changes
    /// (<see cref="StoredIndexes.Find"/>, ADR-0075) — and the operation runs on a runtime that is built from what was found, with the guard
    /// of every operation: the schema counter is read inside the snapshot or the transaction of the work, so the check and the work are
    /// one step. A call by name declares no definition, so an index that another process created again with another definition is not a
    /// mismatch: when the guard says that the stored definition is not the one this call looked up, the call is made again from the
    /// definitions as the file holds them — it stops when the file stops moving, and then the exception of the guard is the answer.
    /// </summary>
    /// <typeparam name="T">What the operation returns.</typeparam>
    /// <param name="name">The name of the index.</param>
    /// <param name="work">The operation, on the internal index.</param>
    /// <param name="refuse">Whether the stored index is the wrong kind for the operation; the exception to throw, once the file has been looked at.</param>
    /// <returns>What the operation returned.</returns>
    internal T Maintain<T>(string name, Func<IndexRuntime, T> work, Func<IndexStoreEntry, Exception?>? refuse = null)
    {
        var validated = Identifier.ValidateIndexName(name, nameof(name));
        Database.ThrowIfDisposed();

        while (true)
        {
            var entry = FindStoredByName(validated, out var snapshot);
            if (refuse?.Invoke(entry) is { } refusal)
            {
                // thrown only from a snapshot that has been compared with the file: an index that another process created again
                // as the other kind is not refused for what it was
                if (StoredIndexes.Refresh(snapshot))
                {
                    continue;
                }

                throw refusal;
            }

            var runtime = Runtimes.BuildStored(validated, entry, snapshot.Counter);
            try
            {
                return work(runtime);
            }
            catch (Exception exception) when (exception is LuiIndexNotFoundException or LuiDefinitionMismatchException && runtime.Guard.HasFailed)
            {
                // the guard judged the index as the file holds it now; the definitions are read again, and the call is made again from
                // them unless nobody has moved the file since — then this is the answer
                if (StoredIndexes.Refresh(snapshot))
                {
                    continue;
                }

                throw;
            }
        }
    }

    /// <summary>
    /// The stored index of a name for an operation by name: from the definitions in memory, thrown as "not found" or as unreadable only
    /// when the file has been looked at for the snapshot the answer was judged on (<see cref="StoredIndexes.Refresh"/>).
    /// </summary>
    /// <param name="name">The validated name of the index.</param>
    /// <param name="snapshot">The definitions the answer was read from.</param>
    /// <returns>What <c>lui_meta</c> holds about the index.</returns>
    /// <exception cref="LuiIndexNotFoundException">There is no index of that name in the database.</exception>
    /// <exception cref="LuiDefinitionMismatchException">The LUI format, the key type or the folding of the stored index is another one.</exception>
    private IndexStoreEntry FindStoredByName(string name, out StoredIndexes.Snapshot snapshot)
    {
        while (true)
        {
            var entry = StoredIndexes.Find(name, out snapshot) ?? throw new LuiIndexNotFoundException(name);
            try
            {
                entry.EnsureReadable(name);
                return entry;
            }
            catch (LuiDefinitionMismatchException)
            {
                // the same discipline as the open call: the unreadable index is thrown only when the file has not moved since
                if (StoredIndexes.Refresh(snapshot))
                {
                    continue;
                }

                throw;
            }
        }
    }

    /// <summary>Applies the changes the triggers collected, for every linked index of the catalog.</summary>
    /// <param name="cancellationToken">Ends the work between two indexes and inside one.</param>
    /// <returns>The number of changes that were applied.</returns>
    internal int ApplyPending(CancellationToken cancellationToken)
    {
        var applied = 0;

        foreach (var name in IndexStore.ReadIndexNames(Database))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var entry = ReadEntry(name);
            if (!string.Equals(entry.Source, LinkedSource.SourceName, StringComparison.Ordinal))
            {
                continue;
            }

            applied += OpenLinked(name, entry.Definition, new NoPayload(name)).ApplyPending(cancellationToken);
        }

        return applied;
    }

    /// <summary>
    /// The read path of an embedded index (ADR-0033): built from the stored definition, without writing anything.
    /// </summary>
    /// <param name="name">The name of the index.</param>
    /// <param name="entry">What the file holds about the index.</param>
    /// <param name="similarity">The similarity of the definition — code, not stored; <see langword="null"/> for the default of the kind.</param>
    /// <returns>The index; it reads, and it writes if the file allows it.</returns>
    private EmbeddedIndex OpenEmbedded(string name, IndexStoreEntry entry, ILuiSimilarity? similarity = null)
    {
        var source = new EmbeddedSource(name, entry.Definition);

        // An opened index takes the default of its kind and the distance of its stored definition: the
        // dictionary is built with it, and the queries of the instance correct unless they say otherwise
        // (LuiQueryOptions.TypoTolerance).
        return new EmbeddedIndex(
            Database,
            TypoDictionaries,
            source,
            PayloadSerialization,
            similarity ?? source.Rules.DefaultSimilarity,
            typoDistance: entry.Definition.TypoDistance);
    }

    /// <summary>The stored index of a name, with the two checks every index has to pass: the LUI format version it was written
    /// with, and the folding it was stored with.
    /// </summary>
    /// <param name="name">The name of the index.</param>
    /// <returns>What <c>lui_meta</c> holds about the index.</returns>
    /// <exception cref="LuiIndexNotFoundException">There is no index of that name in the database.</exception>
    /// <exception cref="LuiDefinitionMismatchException">The LUI format or the folding is another one.</exception>
    private IndexStoreEntry ReadEntry(string name)
    {
        var validated = Identifier.ValidateIndexName(name, nameof(name));
        Database.ThrowIfDisposed();

        var entry = IndexStore.ReadIndex(Database, validated)
            ?? throw new LuiIndexNotFoundException(validated);

        entry.EnsureReadable(validated);
        return entry;
    }

    /// <summary>
    /// The read path of a linked index (ADR-0033): built from the stored definition, without writing anything. Both
    /// overloads of <c>LinkedIndex</c> come here, so they cannot drift apart.
    /// </summary>
    /// <param name="name">The name of the index.</param>
    /// <param name="definition">The stored definition.</param>
    /// <param name="payload">How the payload is read: none, or the map of the application.</param>
    /// <param name="similarity">The similarity of the definition — code, not stored; <see langword="null"/> for the default of the kind.</param>
    /// <returns>The index; it reads, and it writes if the file allows it.</returns>
    private LinkedIndex OpenLinked(string name, IndexDefinition definition, PayloadReader payload, ILuiSimilarity? similarity = null)
    {
        var source = LinkedSource.For(name, definition);
        return new LinkedIndex(
            Database,
            TypoDictionaries,
            source,
            payload,
            similarity ?? source.Rules.DefaultSimilarity,
            typoDistance: definition.TypoDistance);
    }
}
