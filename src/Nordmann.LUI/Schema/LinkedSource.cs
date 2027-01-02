using Microsoft.Data.Sqlite;

namespace Nordmann.LUI.Schema;

/// <summary>
/// The content source <c>Linked</c> (ADR-0014, ADR-0015, ADR-0015, ADR-0015): the content lives in a table of the
/// application, and LUI never changes that table on its own — no column, no index, no trigger unless the
/// application asks for one. LUI keeps two tables of its own: <c>lui_&lt;name&gt;_entries</c> without text (the document
/// id, the packed rowid, the two prefix keys, the generation of the sync that wrote the row and the fingerprint of its text,
/// <see cref="TextHash"/>) and a <b>contentless</b> FTS5 table over the search form. The text
/// and the payload are read from the application's table by its primary key, so the text is not stored twice.
/// <para>
/// The forms are computed by the same SQL expressions that generate the columns of <c>Embedded</c>, inside the
/// statements that write the index: <see cref="LinkedStatements.Refresh"/> for one row, <see cref="LinkedStatements.BatchEntries"/> and <see cref="LinkedStatements.BatchSearch"/>
/// for a batch of rows — and, if the application wants them, the same statements in three triggers (<see cref="LinkedStatements.TriggerScript"/>).
/// Every name of the application is checked against <see cref="Identifier.ApplicationPattern"/> and quoted.
/// </para>
/// </summary>
internal class LinkedSource : ContentSource
{
    /// <summary>The name of the source in <c>lui_meta</c> and in the definition.</summary>
    internal const string SourceName = "Linked";

    /// <summary>The source of a linked definition: the one of whole-number keys, or the one of text keys (issue #267).</summary>
    /// <param name="indexName">The name of the index.</param>
    /// <param name="definition">The stored definition.</param>
    /// <returns>The source.</returns>
    internal static LinkedSource For(string indexName, IndexDefinition definition) =>
        KeyCodec.TypeOf(definition.KeyType) == LuiKeyType.String
            ? new LinkedTextSource(indexName, definition)
            : new LinkedSource(indexName, definition);

    private protected LinkedSource(string indexName, IndexDefinition definition)
        : base(indexName, definition)
    {
        Link = definition.Link
            ?? throw new ArgumentException("A linked index needs the table it is linked to.", nameof(definition));

        // the key of a linked index is the document id: 0 … 2³²−1, and for an int index 0 … 2³¹−1 (ADR-0073)
        MaxKey = KeyCodec.TypeOf(definition.KeyType) == LuiKeyType.Int ? int.MaxValue : RowId.MaxDocId;

        // the columns of the payload come out of the definition: they reach SQL, so they are checked again
        PayloadColumns = Link.PayloadColumns is { } columns
            ? [.. columns.Select(column => Identifier.ValidateApplicationName(column, "the payload columns of the definition"))]
            : [];

        var parts = new LinkedParts(indexName, definition, Link, Rules, MaxKey, TextKeys);
        ContentTable = parts.Content;
        FtsTable = parts.Fts;
        EntryTable = parts.Entries;
        PendingTable = parts.Pending;
        Statements = new LinkedStatements(parts);
    }

    internal override bool TextCanChangeUnderTheIndex => true;

    /// <summary>The table of the application and its columns.</summary>
    internal LinkDefinition Link { get; }

    /// <summary>
    /// The largest key a row may have to be indexed: the largest document id, <c>2³²−1</c> — and for an <c>int</c> index
    /// <see cref="int.MaxValue"/>. A row with another key (below 0, or above this) is left out and counted in
    /// <c>KeyOutOfRange</c>; it never reaches a query.
    /// </summary>
    internal long MaxKey { get; }

    /// <summary>
    /// The columns of the payload, as the definition holds them — the columns the mapping of the application reads
    /// (ADR-0033).
    /// </summary>
    internal IReadOnlyList<string> PayloadColumns { get; }

    /// <inheritdoc/>
    internal sealed override LinkedStatements Statements { get; }

    // ---- the kind of key (issue #267): what LinkedIndex and LinkedSync ask the source, so that they hold no whole number of their own ----

    /// <summary>Whether the keys of the table are texts (issue #267): the check of the table asks for a text primary key then.</summary>
    internal bool TextKeys => this is LinkedTextSource;

    /// <summary>The type of the parameter that carries a key of the table into a statement.</summary>
    internal virtual SqliteType KeyParameterType => SqliteType.Integer;

    /// <summary>Reads the key of the table from a column of a result.</summary>
    /// <param name="reader">The reader.</param>
    /// <param name="ordinal">The column.</param>
    /// <returns>The key.</returns>
    internal virtual LinkedKey ReadKey(SqliteDataReader reader, int ordinal) => LinkedKey.Of(reader.GetInt64(ordinal));

    /// <summary>Whether a key can be a document id of the index: <c>0 … <see cref="MaxKey"/></c>. A row with another key is not indexed.</summary>
    /// <param name="key">The key.</param>
    /// <returns><see langword="true"/> when the key is in range.</returns>
    internal virtual bool IsInRange(LinkedKey key) => !key.IsText && key.Number >= 0 && key.Number <= MaxKey;

    /// <summary>The message of a key that is out of range, for the caller of a refresh.</summary>
    internal virtual string OutOfRangeMessage(string indexName) =>
        $"The key of the linked index '{indexName}' is its document id: 0 … {MaxKey:N0}.";

    /// <summary>The lower end of a sync: before every key of the table (<c>$from</c> of the first batch).</summary>
    internal virtual LinkedKey BeforeTheFirstKey => LinkedKey.Of(long.MinValue);

    /// <summary>The upper end of the last batch of a sync, as the value of the parameter <c>$to</c>: no key of the table lies after it.</summary>
    internal virtual object EndOfTheKeys => long.MaxValue;

    // ---- the tables ------------------------------------------------------------------------------------------------------

    /// <summary>The quoted table of the application.</summary>
    internal sealed override string ContentTable { get; }

    internal sealed override string FtsTable { get; }

    /// <summary>
    /// The table of LUI: <c>(doc_id, fts_rowid, prefix_1, prefix_2, sync_generation, text_hash)</c>, no text. <c>sync_generation</c> is the generation of the sync that wrote
    /// or kept the row (ADR-0077): a sync takes the next number, every batch writes it, and what still carries an older one when the batches
    /// are done is not in the table of the application any more. <c>text_hash</c> is the fingerprint of the text the search entry was
    /// written from (<see cref="TextHash"/>, ADR-0081): a batch writes the search entry of a row again only when it or the packed rowid changed.
    /// </summary>
    internal string EntryTable { get; }

    /// <summary>
    /// The outbox of the triggers: the keys of the rows that changed since the index was last brought in step —
    /// <c>(doc_id)</c>, plain SQL, no check, so that any SQLite can write it (review of pull request 16, M1).
    /// </summary>
    internal string PendingTable { get; }
}
