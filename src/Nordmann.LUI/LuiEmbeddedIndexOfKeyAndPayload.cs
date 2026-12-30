#pragma warning disable MA0048 // the generic form of a name that has a non-generic file: <Name>OfKeyAndPayload.cs (ADR-0073)
using Microsoft.Data.Sqlite;
using Nordmann.LUI.Indexes;
using Nordmann.LUI.Storage;

namespace Nordmann.LUI;

/// <summary>
/// The handle of an <c>Embedded</c> index <b>with a payload</b> (ADR-0073): the read side and the write path. The content lives
/// in a table of the library, and the application writes through this handle. It comes from the catalog —
/// <c>catalog.Create(definition)</c> or <c>catalog.Index(definition)</c> — and a catalog that was opened with
/// <c>OpenReadOnly</c> refuses every write of it with a <see cref="LuiReadOnlyException"/>.
/// <para>
/// <b>Every write carries a payload</b>: there is no <c>Upsert(key, text, weight)</c>, no <see cref="LuiEntry{TKey}"/> and no
/// payload-less <c>Sync</c> on this handle, so an entry without a payload cannot reach the index — and with
/// <c>TPayload = int</c>, <c>Upsert(1, "x", 5)</c> means the payload <c>5</c>, never a weight. The payload is serialized with the
/// serializer that the <see cref="LuiCatalogOptions.Payloads"/> registry of the catalog holds for <typeparamref name="TPayload"/> — found
/// once, when the index is created or opened (ADR-0072), so a write never looks it up and never fails for want of one.
/// </para>
/// </summary>
/// <typeparam name="TKey">The type of the keys — <see cref="long"/>, <see cref="int"/>, <see cref="string"/> or <see cref="Guid"/> (ADR-0073).</typeparam>
/// <typeparam name="TPayload">The type of the payload of the index.</typeparam>
public sealed class LuiEmbeddedIndex<TKey, TPayload> : LuiIndex<TKey, TPayload>
    where TKey : notnull
    where TPayload : notnull
{
    private readonly EmbeddedIndex _index;

    internal LuiEmbeddedIndex(Database database, EmbeddedIndex index)
        : base(database, index)
    {
        _index = index;
    }

    /// <summary>Writes one entry: a new one, or the new text, payload, weight and priority of the entry with that key.</summary>
    /// <param name="key">The key of the entry.</param>
    /// <param name="text">The text — what the search finds.</param>
    /// <param name="payload">The payload, written with the serializer of its type; never <see langword="null"/>.</param>
    /// <param name="weight">The weight, 0 to 536,870,911.</param>
    /// <param name="priority">The priority.</param>
    /// <param name="transaction">A transaction of the application, or <see langword="null"/> for the own one of the call.</param>
    /// <exception cref="ArgumentNullException"><paramref name="payload"/> is <see langword="null"/>.</exception>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    /// <exception cref="LuiReadOnlyException">The file may not be written.</exception>
    public void Upsert(
        TKey key,
        string text,
        TPayload payload,
        int weight = 0,
        LuiPriority priority = LuiPriority.Normal,
        SqliteTransaction? transaction = null) =>
        Upsert(new LuiEntry<TKey, TPayload>(key, text, payload) { Weight = weight, Priority = priority }, transaction);

    /// <summary>Writes one entry.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="transaction">A transaction of the application, or <see langword="null"/> for the own one of the call.</param>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    /// <exception cref="LuiReadOnlyException">The file may not be written.</exception>
    public void Upsert(LuiEntry<TKey, TPayload> entry, SqliteTransaction? transaction = null)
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
        IEnumerable<LuiEntry<TKey, TPayload>> entries,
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
        IEnumerable<LuiEntry<TKey, TPayload>> entries,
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
        IAsyncEnumerable<LuiEntry<TKey, TPayload>> entries,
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
    public LuiIntegrityReport Check(IEnumerable<LuiEntry<TKey, TPayload>> entries, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return Calls.Run((Self: this, entries, cancellationToken), static call => call.Self.Calls.StillThere(call.Self._index.Check(Convert(call.entries), call.cancellationToken)));
    }

    /// <summary>
    /// Reads every stored payload and lists the entries whose payload cannot be read (ADR-0074) — <b>a full read of the index</b>, for
    /// maintenance and not for every probe: <see cref="LuiIndex{TKey, TPayload}.Check()"/> stays the cheap structural check and reads no
    /// payload. What cannot be read is the serializer's verdict: with <c>LuiPayloadSerializer.Json</c> a payload of an old shape does not
    /// read. An entry on the list is written again — <c>Upsert</c>, <c>UpsertMany</c> or <c>Sync</c> — and is gone from the next check.
    /// The index is read in one snapshot, on a connection that only reads; a read-only catalog may call it.
    /// </summary>
    /// <param name="cancellationToken">Checked between the entries.</param>
    /// <returns>The entries that cannot be read, by key; healthy when there are none.</returns>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    /// <exception cref="LuiDefinitionMismatchException">The index is another one than the definition of the handle.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public LuiPayloadCheck<TKey> CheckPayloads(CancellationToken cancellationToken = default)
    {
        return Calls.Run((Self: this, cancellationToken), static call =>
        {
            // the index hands over what the file holds; the handle reads it in its types
            var payloads = call.Self._index.Payloads;
            var unreadable = new List<LuiUnreadablePayload<TKey>>();
            call.Self._index.ReadPayloads(
                (key, bytes) =>
                {
                    // the key of every row is converted before its payload is read, as the query does: a damaged key is a LuiKeyException
                    var typedKey = KeyConversion.FromText<TKey>(key, call.Self.Name);
                    // asked, not thrown: on an index whose payload type changed that would be one exception for every entry (issue #440)
                    if (payloads.Failure<TPayload>(bytes, key) is { } failure)
                    {
                        unreadable.Add(new LuiUnreadablePayload<TKey> { Key = typedKey, Message = failure.Message });
                    }
                },
                call.cancellationToken);
            return new LuiPayloadCheck<TKey> { Unreadable = unreadable };
        });
    }

    /// <summary>Rebuilds the search index from the content table.</summary>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    /// <exception cref="LuiReadOnlyException">The file may not be written.</exception>
    public void Rebuild() =>
        Calls.Run(this, static call => call._index.Rebuild());

    private static IEnumerable<RawEntry> Convert(IEnumerable<LuiEntry<TKey, TPayload>> entries) =>
        entries.Select(entry => (entry ?? throw new ArgumentNullException(nameof(entries))).ToEntry());
}
#pragma warning restore MA0048
