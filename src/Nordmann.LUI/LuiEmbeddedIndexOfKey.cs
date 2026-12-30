#pragma warning disable MA0048 // the generic form of a name that has a non-generic file: <Name>OfKey.cs (ADR-0073)
using Microsoft.Data.Sqlite;
using Nordmann.LUI.Indexes;
using Nordmann.LUI.Storage;

namespace Nordmann.LUI;

/// <summary>
/// The handle of an <c>Embedded</c> index (ADR-0073): the read side and the write path. The content lives in a table of the
/// library, and the application writes through this handle. It comes from the catalog —
/// <c>catalog.Create(definition)</c> or <c>catalog.Index(definition)</c> — and a catalog that was opened with
/// <c>OpenReadOnly</c> refuses every write of it with a <see cref="LuiReadOnlyException"/>.
/// </summary>
/// <typeparam name="TKey">The type of the keys — <see cref="long"/>, <see cref="int"/>, <see cref="string"/> or <see cref="Guid"/> (ADR-0073).</typeparam>
public sealed class LuiEmbeddedIndex<TKey> : LuiIndex<TKey>
    where TKey : notnull
{
    private readonly EmbeddedIndex _index;

    internal LuiEmbeddedIndex(Database database, EmbeddedIndex index)
        : base(database, index) => _index = index;

    /// <summary>Writes one entry: a new one, or the new text, weight and priority of the entry with that key.</summary>
    /// <param name="key">The key of the entry.</param>
    /// <param name="text">The text — what the search finds.</param>
    /// <param name="weight">The weight, 0 to 536,870,911.</param>
    /// <param name="priority">The priority.</param>
    /// <param name="transaction">A transaction of the application, or <see langword="null"/> for the own one of the call.</param>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    /// <exception cref="LuiReadOnlyException">The file may not be written.</exception>
    public void Upsert(
        TKey key,
        string text,
        int weight = 0,
        LuiPriority priority = LuiPriority.Normal,
        SqliteTransaction? transaction = null) =>
        Upsert(new LuiEntry<TKey>(key, text) { Weight = weight, Priority = priority }, transaction);

    /// <summary>Writes one entry.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="transaction">A transaction of the application, or <see langword="null"/> for the own one of the call.</param>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    /// <exception cref="LuiReadOnlyException">The file may not be written.</exception>
    public void Upsert(LuiEntry<TKey> entry, SqliteTransaction? transaction = null)
    {
        ArgumentNullException.ThrowIfNull(entry);

        // converted before the call: the entry of the short form above then never leaves this method, and the runtime keeps it off the heap
        var raw = entry.ToEntry();
        Calls.Run((Self: this, raw, transaction), static call => call.Self._index.Upsert(call.raw, call.transaction));
    }

    /// <summary>Writes many entries in one transaction.</summary>
    /// <param name="entries">The entries.</param>
    /// <param name="transaction">A transaction of the application, or <see langword="null"/> for the own one of the call.</param>
    /// <param name="cancellationToken">Checked between the entries.</param>
    /// <returns>How many were written.</returns>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    /// <exception cref="LuiReadOnlyException">The file may not be written.</exception>
    public int UpsertMany(
        IEnumerable<LuiEntry<TKey>> entries,
        SqliteTransaction? transaction = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return Calls.Run((Self: this, entries, transaction, cancellationToken), static call => call.Self._index.UpsertMany(Convert(call.entries), call.transaction, call.cancellationToken));
    }

    /// <summary>
    /// Makes the index equal to the given entries — <b>the bulk path</b>: what is new is added, what changed is changed,
    /// what the entries no longer have is removed.
    /// </summary>
    /// <param name="entries">The entries the index should hold.</param>
    /// <param name="options">The options of the sync; <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">Checked between the batches.</param>
    /// <returns>What was read, added, changed, unchanged and removed.</returns>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    /// <exception cref="LuiReadOnlyException">The file may not be written.</exception>
    public LuiSyncReport Sync(
        IEnumerable<LuiEntry<TKey>> entries,
        LuiSyncOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return Calls.Run((Self: this, entries, options, cancellationToken), static call => call.Self._index.Sync(Convert(call.entries), call.options, call.cancellationToken));
    }

    /// <summary>
    /// The same from a stream: the source may be asynchronous, the writes to SQLite are not — <b>the call blocks until the
    /// sync is done</b>, as the whole API is synchronous. Run it on a thread that may block.
    /// </summary>
    /// <param name="entries">The entries the index should hold.</param>
    /// <param name="options">The options of the sync; <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">Checked between the entries.</param>
    /// <returns>The same report as <c>Sync(IEnumerable&lt;…&gt;)</c> gives for the same entries.</returns>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    /// <exception cref="LuiReadOnlyException">The file may not be written.</exception>
    public LuiSyncReport Sync(
        IAsyncEnumerable<LuiEntry<TKey>> entries,
        LuiSyncOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);

        // the source may be asynchronous, the writes to SQLite are not (ADR-0016): the entries are awaited one by one
        return Sync(entries.ToBlockingEnumerable(cancellationToken), options, cancellationToken);
    }

    /// <summary>Removes an entry.</summary>
    /// <param name="key">The key of the entry.</param>
    /// <param name="transaction">A transaction of the application, or <see langword="null"/> for the own one of the call.</param>
    /// <returns><see langword="true"/> when there was such an entry.</returns>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    /// <exception cref="LuiReadOnlyException">The file may not be written.</exception>
    public bool Remove(TKey key, SqliteTransaction? transaction = null) =>
        Calls.Run((Self: this, key, transaction), static call => call.Self._index.Remove(KeyConversion.ToText(call.key, call.Self.Name), call.transaction));

    /// <summary>Changes the weight of an entry.</summary>
    /// <param name="key">The key of the entry.</param>
    /// <param name="weight">The weight, 0 to 536,870,911.</param>
    /// <param name="transaction">A transaction of the application, or <see langword="null"/> for the own one of the call.</param>
    /// <returns><see langword="false"/> when there is no such entry.</returns>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    /// <exception cref="LuiReadOnlyException">The file may not be written.</exception>
    public bool UpdateWeight(TKey key, int weight, SqliteTransaction? transaction = null) =>
        Calls.Run((Self: this, key, weight, transaction), static call => call.Self._index.UpdateWeight(KeyConversion.ToText(call.key, call.Self.Name), call.weight, call.transaction));

    /// <summary>
    /// Changes the weights of many entries in one transaction. A weight change writes the entry into the search index again,
    /// and a call for each key commits a transaction for each: many changes take a fraction of the time and of the log in
    /// one call.
    /// </summary>
    /// <param name="weights">
    /// The keys and their new weights, 0 to 536,870,911 — a dictionary, or any sequence of pairs. A key that comes twice gets
    /// the weight of its last pair, and is counted twice.
    /// </param>
    /// <param name="transaction">A transaction of the application, or <see langword="null"/> for the own one of the call.</param>
    /// <param name="cancellationToken">Checked between the entries. A cancelled call of its own transaction changes nothing.</param>
    /// <returns>
    /// How many pairs named an entry of the index. A key without an entry changes nothing and is not counted, as
    /// <see cref="UpdateWeight"/> answers <see langword="false"/> for it.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="weights"/> is <see langword="null"/>, or a key in it is.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A weight is out of its range. In its own transaction the call changes nothing then; in a transaction of the application the
    /// pairs before it are part of that transaction.
    /// </exception>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    /// <exception cref="LuiReadOnlyException">The file may not be written.</exception>
    public int UpdateWeightMany(
        IEnumerable<KeyValuePair<TKey, int>> weights,
        SqliteTransaction? transaction = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(weights);
        return Calls.Run((Self: this, weights, transaction, cancellationToken), static call =>
        {
            return call.Self._index.UpdateWeightMany(
                call.weights.Select(pair => KeyValuePair.Create(KeyConversion.ToText(pair.Key, call.Self.Name), pair.Value)), call.transaction, call.cancellationToken);
        });
    }

    /// <summary>Changes the priority of an entry.</summary>
    /// <param name="key">The key of the entry.</param>
    /// <param name="priority">The priority.</param>
    /// <param name="transaction">A transaction of the application, or <see langword="null"/> for the own one of the call.</param>
    /// <returns><see langword="false"/> when there is no such entry.</returns>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    /// <exception cref="LuiReadOnlyException">The file may not be written.</exception>
    public bool UpdatePriority(TKey key, LuiPriority priority, SqliteTransaction? transaction = null) =>
        Calls.Run((Self: this, key, priority, transaction), static call => call.Self._index.UpdatePriority(KeyConversion.ToText(call.key, call.Self.Name), call.priority, call.transaction));

    /// <summary>Compares the index with a set of entries: what is missing, what is extra, what differs.</summary>
    /// <param name="entries">The entries the index should hold.</param>
    /// <param name="cancellationToken">Checked between the entries.</param>
    /// <returns>The report.</returns>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    public LuiIntegrityReport Check(IEnumerable<LuiEntry<TKey>> entries, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return Calls.Run((Self: this, entries, cancellationToken), static call => call.Self.Calls.StillThere(call.Self._index.Check(Convert(call.entries), call.cancellationToken)));
    }

    /// <summary>Rebuilds the search index from the content table.</summary>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    /// <exception cref="LuiReadOnlyException">The file may not be written.</exception>
    public void Rebuild() =>
        Calls.Run(this, static call => call._index.Rebuild());

    private static IEnumerable<RawEntry> Convert(IEnumerable<LuiEntry<TKey>> entries) =>
        entries.Select(entry => (entry ?? throw new ArgumentNullException(nameof(entries))).ToEntry());
}
#pragma warning restore MA0048
