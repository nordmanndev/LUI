namespace Nordmann.LUI;

/// <summary>
/// What a sync of a <c>Linked</c> index did (ADR-0015, ADR-0077): what it indexed, what it left out and why, and how it worked — the
/// batches it committed, the entries it removed at the end, and the longest time it held the write lock of the file.
/// </summary>
public sealed record LuiLinkedSyncReport
{
    /// <summary>
    /// The entries in the index now, when the sync is through — all of them, not what this sync wrote: that is <see cref="Written"/>.
    /// </summary>
    public long Indexed { get; init; }

    /// <summary>The rows left out because their text is <c>NULL</c> or empty. For a <c>string</c> index: of the rows that have a key.</summary>
    public long WithoutText { get; init; }

    /// <summary>
    /// The rows left out because their key cannot be a key of the index: outside 0 … 4,294,967,295 (0 … 2,147,483,647 for an <c>int</c>
    /// index), and for a <c>string</c> index a key that is <c>NULL</c>, the empty text or a blob.
    /// </summary>
    public long KeyOutOfRange { get; init; }

    /// <summary>The batches of the table that were written, each in a transaction of its own. A table without a row has none.</summary>
    public int Batches { get; init; }

    /// <summary>
    /// The entries that were removed because their row is not in the table any more (or has no text or no usable key now) — at the end,
    /// where they carried the generation of an earlier sync, not of this one, and in a batch, where a refresh had written them beside
    /// the sync.
    /// </summary>
    public long Removed { get; init; }

    /// <summary>
    /// The rows whose search entry the sync wrote because it was missing or the text, the weight or the priority of the row had changed
    /// (ADR-0081, issue #335). A sync of an unchanged table writes none. A built typo dictionary is rebuilt after the sync only when this
    /// or <see cref="Removed"/> is more than zero, or an earlier sync ended half way or ended while the dictionary was being built (ADR-0083). Not <see cref="Indexed"/>, which counts every entry of the index.
    /// </summary>
    public long Written { get; init; }

    /// <summary>
    /// The longest time the sync held the write lock of the file in one transaction — a batch, a step of the removal or of the merge, the
    /// lease — the checkpoint that precedes it plus the time from the begin of the transaction to its commit. The time the sync waited for the lock of the application to begin is not counted: it did not hold it. One transaction keeps another writer out at most this long; a writer can
    /// wait for several in a row, for SQLite has no queue.
    /// </summary>
    public TimeSpan LongestLock { get; init; }
}
