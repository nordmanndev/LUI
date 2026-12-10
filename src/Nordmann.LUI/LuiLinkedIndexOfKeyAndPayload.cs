#pragma warning disable MA0048 // the generic form of a name that has a non-generic file: <Name>OfKeyAndPayload.cs (ADR-0073)
using Nordmann.LUI.Schema;
using Microsoft.Data.Sqlite;
using Nordmann.LUI.Indexes;
using Nordmann.LUI.Storage;

namespace Nordmann.LUI;

/// <summary>
/// The handle of a <c>Linked</c> index (ADR-0073): the read side and what keeps the index current. The content lives in a
/// table of the application; LUI keeps no copy of the row, and the write path belongs to the application — it tells the
/// index with <see cref="Refresh"/> and <see cref="Sync"/>, or through triggers it created on purpose. It comes from the
/// catalog: <c>catalog.Create(definition)</c> or <c>catalog.Index(definition)</c>.
/// </summary>
/// <typeparam name="TKey">The type of the keys — <see cref="long"/> or <see cref="int"/>: the <c>INTEGER PRIMARY KEY</c> of the table — or <see cref="string"/>: its text primary key (ADR-0080).</typeparam>
/// <typeparam name="TPayload">The type the map of the definition builds from a row.</typeparam>
public sealed class LuiLinkedIndex<TKey, TPayload> : LuiIndex<TKey, TPayload>
    where TKey : notnull
    where TPayload : notnull
{
    private readonly LinkedIndex _index;

    internal LuiLinkedIndex(Database database, LinkedIndex index)
        : base(database, index) => _index = index;

    /// <summary>
    /// Takes the whole table into the index, in batches (ADR-0077): <see cref="LuiSyncOptions.BatchSize"/> rows at a time, each in a transaction
    /// of its own, with no clear at the start — <b>a linked sync is not atomic</b>, while it runs the index is partly old and partly new. What
    /// the table no longer has is removed at the end by the generation of the sync, the search index is merged in steps, and the last step
    /// clears <c>NeedsInitialSync</c>. One sync of an index runs at a time: a second one throws a <see cref="LuiSyncInProgressException"/>.
    /// </summary>
    /// <param name="options">The options of the sync; <see langword="null"/> for the defaults.</param>
    /// <param name="cancellationToken">Checked between the batches and the steps; a cancelled sync keeps the batches it committed.</param>
    /// <returns>What was indexed, what was left out, and how the sync worked.</returns>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    /// <exception cref="LuiLinkedTableException">The table of the application is not what the link says.</exception>
    /// <exception cref="LuiSyncInProgressException">Another sync of this index is running, or this one lost its lease.</exception>
    public LuiLinkedSyncReport Sync(LuiSyncOptions? options = null, CancellationToken cancellationToken = default)
    {
        try
        {
            return _index.Sync(options, cancellationToken);
        }
        catch (Exception exception) when (IsDropped(exception))
        {
            throw Dropped();
        }
    }

    /// <summary>Takes one row of the table into the index.</summary>
    /// <param name="key">The key of the row.</param>
    /// <param name="transaction">A transaction of the application, or <see langword="null"/> for the own one of the call.</param>
    /// <returns><see langword="true"/> when the row was taken in.</returns>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    public bool Refresh(TKey key, SqliteTransaction? transaction = null) =>
        RefreshMany([key], transaction) == 1;

    /// <summary>Takes many rows of the table into the index.</summary>
    /// <param name="keys">The keys of the rows; a key that comes twice counts once.</param>
    /// <param name="transaction">A transaction of the application, or <see langword="null"/> for the own one of the call.</param>
    /// <param name="cancellationToken">Checked between the rows.</param>
    /// <returns>How many rows were taken in.</returns>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    public int RefreshMany(
        IEnumerable<TKey> keys,
        SqliteTransaction? transaction = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(keys);
        try
        {
            return _index.RefreshMany(keys.Select(key => KeyConversion.ToLinkedKey(key)), transaction, cancellationToken);
        }
        catch (Exception exception) when (IsDropped(exception))
        {
            throw Dropped();
        }
    }

    /// <summary>Applies the changes a trigger collected — the outbox.</summary>
    /// <param name="cancellationToken">Checked between the batches.</param>
    /// <returns>How many rows were brought in.</returns>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    public int ApplyPending(CancellationToken cancellationToken = default)
    {
        try
        {
            return _index.ApplyPending(cancellationToken);
        }
        catch (Exception exception) when (IsDropped(exception))
        {
            throw Dropped();
        }
    }

    /// <summary>How many changes are waiting in the outbox.</summary>
    /// <returns>The number.</returns>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    public long Pending()
    {
        try
        {
            return _index.Pending();
        }
        catch (Exception exception) when (IsDropped(exception))
        {
            throw Dropped();
        }
    }

    /// <summary>
    /// The SQL of the triggers, for the application that wants to install them itself. It is <b>pure</b>: the script is built
    /// from the definition, no database is read — so it also answers on a handle whose index was dropped, where every other
    /// operation throws <see cref="LuiIndexNotFoundException"/>.
    /// </summary>
    /// <returns>The script.</returns>
    public string TriggerScript() => _index.TriggerScript();

    /// <summary>
    /// Brings the triggers on the table of the application to the current ones — only when the application asks for it, and it is
    /// <b>idempotent</b> (ADR-0077): on <see cref="LuiTriggerState.None"/> it creates them, on <see cref="LuiTriggerState.Stale"/> it
    /// replaces them, on <see cref="LuiTriggerState.Current"/> it does nothing. It never throws because triggers exist. The state is
    /// read and acted on in one transaction.
    /// </summary>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    /// <exception cref="LuiDefinitionMismatchException">The index was created again with another definition.</exception>
    /// <exception cref="LuiReadOnlyException">The catalog is read-only and the triggers would have to be written (<c>None</c> or <c>Stale</c>).</exception>
    public void CreateTriggers()
    {
        try
        {
            _index.CreateTriggers();
        }
        catch (Exception exception) when (IsDropped(exception))
        {
            throw Dropped();
        }
    }

    /// <summary>Drops the triggers again.</summary>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    public void DropTriggers()
    {
        try
        {
            _index.DropTriggers();
        }
        catch (Exception exception) when (IsDropped(exception))
        {
            throw Dropped();
        }
    }

    /// <summary>
    /// Whether the first complete <see cref="Sync"/> is still to be done: <see langword="true"/> from the creation of the index until
    /// a sync has run to its end — the application decides what to do with it, LUI does nothing on its own (ADR-0077). The value is
    /// <b>read from the file on every call</b>, so another process that completed the sync is seen at once, without a reopen. A sync
    /// that is cancelled or fails leaves it <see langword="true"/>: the flag is written in the transaction that commits the sync.
    /// (A cancellation while the typo dictionary is rebuilt <i>after</i> that commit leaves it <see langword="false"/> — the index
    /// itself is complete.)
    /// </summary>
    /// <value>The state.</value>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    /// <exception cref="LuiDefinitionMismatchException">The index was created again with another definition.</exception>
    public bool NeedsInitialSync
    {
        get
        {
            try
            {
                return _index.NeedsInitialSync();
            }
            catch (Exception exception) when (IsDropped(exception))
            {
                throw Dropped();
            }
        }
    }

    /// <summary>Whether the triggers on the table are there: <c>None</c>, <c>Current</c> or <c>Stale</c>.</summary>
    /// <returns>The state.</returns>
    /// <exception cref="LuiIndexNotFoundException">The index was dropped.</exception>
    public LuiTriggerState Triggers()
    {
        try
        {
            var state = _index.Triggers();
            return state == LuiTriggerState.None && !IndexStore.Exists(Database, Name) ? throw Dropped() : state;
        }
        catch (Exception exception) when (IsDropped(exception))
        {
            throw Dropped();
        }
    }
}
#pragma warning restore MA0048
