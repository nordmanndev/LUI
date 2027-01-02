using Microsoft.Data.Sqlite;

namespace Nordmann.LUI.Schema;

/// <summary>
/// The content source <c>Linked</c> over a table whose primary key is a <b>text</b> — a ULID, a UUID as text — (issue #267, ADR-0080).
/// The key of the application cannot be the document id, so LUI's table of the index maps one to the other, as the table of an embedded
/// index does: <c>lui_&lt;name&gt;_entries(doc_id, key, sort_rank, fts_rowid, prefix_1, prefix_2, sync_generation, text_hash)</c>. <c>doc_id</c> is LUI's own number, given by SQLite
/// when the entry is first written and <b>kept as long as the entry lives</b> — a sync and a refresh update an entry in place, so a row
/// that changes does not use up a new one. The packed rowid is generated from the rank (priority and weight) and the document id.
/// <para>
/// The rows of the application's table are read <b>by its primary key</b>, never by its rowid: the hidden rowid of a table with a text key
/// is not stable (<c>VACUUM</c> may renumber it), and a <c>WITHOUT ROWID</c> table has none. Every statement
/// (<see cref="LinkedStatements"/>) is the statement of whole-number keys with the join on the key instead of the document id — the rules (normalisation, prefix keys, rank,
/// generations) are the same, and the ranking of a query is the same.
/// </para>
/// <para>
/// What is a key: a text that is not empty. A row whose key is <c>NULL</c>, empty or not a text (a table with a rowid allows all three in
/// a <c>TEXT PRIMARY KEY</c>) is left out, never refused, and counted in <c>KeyOutOfRange</c> (<see cref="LinkedStatements.RowsWithoutAKey"/>). The
/// ranges of a sync run from <c>''</c> (exclusive) to a blob (every blob is greater than every text). Every comparison of the key is
/// binary (<c>COLLATE BINARY</c>), as LUI's own column compares, and <c>LinkedTable.Verify</c> holds the primary key to that collation.
/// </para>
/// </summary>
internal sealed class LinkedTextSource : LinkedSource
{
    /// <summary>The value that ends the last batch of a sync: a blob — SQLite orders every blob after every text.</summary>
    private static readonly byte[] AfterEveryText = [0];

    internal LinkedTextSource(string indexName, IndexDefinition definition)
        : base(indexName, definition)
    {
    }

    // ---- the kind of key: the statements of a text key are in LinkedStatements and LinkedParts, beside those of a whole number ----

    internal override SqliteType KeyParameterType => SqliteType.Text;

    internal override LinkedKey ReadKey(SqliteDataReader reader, int ordinal) => LinkedKey.Of(reader.GetString(ordinal));

    /// <summary>A key of the index is a text that is not empty.</summary>
    internal override bool IsInRange(LinkedKey key) => key.Text is { Length: > 0 };

    internal override string OutOfRangeMessage(string indexName) =>
        $"The key of the linked index '{indexName}' is the text key of its table: a text that is not empty.";

    /// <summary>The lower end of a sync: the empty text — no key, and before every key.</summary>
    internal override LinkedKey BeforeTheFirstKey => LinkedKey.Of(string.Empty);

    internal override object EndOfTheKeys => AfterEveryText;
}
