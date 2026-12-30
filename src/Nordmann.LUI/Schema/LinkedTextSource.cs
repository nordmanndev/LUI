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
/// is not stable (<c>VACUUM</c> may renumber it), and a <c>WITHOUT ROWID</c> table has none. Every statement is the statement of
/// <see cref="LinkedSource"/> with the join on the key instead of the document id — the rules (normalisation, prefix keys, rank,
/// generations) are the same, and the ranking of a query is the same.
/// </para>
/// <para>
/// What is a key: a text that is not empty. A row whose key is <c>NULL</c>, empty or not a text (a table with a rowid allows all three in
/// a <c>TEXT PRIMARY KEY</c>) is left out, never refused, and counted in <c>KeyOutOfRange</c> (<see cref="RowsWithoutAKeySql"/>). The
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
        CandidateSql =
            $"SELECT f.rowid, {_text} FROM {FtsTable} f JOIN {EntryTable} s ON s.doc_id = (f.rowid & {RowId.MaxDocId}) "
            + $"JOIN {ContentTable} h ON {Key} = s.key WHERE {FtsTable} MATCH $expr ORDER BY f.rowid LIMIT $n;";
        TextsSql = $"SELECT {_text}, {_weight} FROM {EntryTable} s JOIN {ContentTable} h ON {Key} = s.key;";
    }

    // ---- the kind of key ---------------------------------------------------------------------------------------------------------

    internal override SqliteType KeyParameterType => SqliteType.Text;

    internal override LinkedKey ReadKey(SqliteDataReader reader, int ordinal) => LinkedKey.Of(reader.GetString(ordinal));

    /// <summary>A key of the index is a text that is not empty.</summary>
    internal override bool IsInRange(LinkedKey key) => key.Text is { Length: > 0 };

    internal override string OutOfRangeMessage(string indexName) =>
        $"The key of the linked index '{indexName}' is the text key of its table: a text that is not empty.";

    /// <summary>The lower end of a sync: the empty text — no key, and before every key.</summary>
    internal override LinkedKey BeforeTheFirstKey => LinkedKey.Of(string.Empty);

    internal override object EndOfTheKeys => AfterEveryText;

    /// <summary>
    /// The rows with a text and no key: a key that is <c>NULL</c>, the empty text, or a blob. The empty text and the blobs are seeks in
    /// the index of the primary key; the <c>NULL</c> is one too with a rowid, and without one SQLite knows that the key cannot be
    /// <c>NULL</c> and skips that part. Below 2 ms at a million rows, with and without a rowid (#267). The ranges of the batches begin after the empty text and take texts only, so no row is counted twice.
    /// </summary>
    internal override string? RowsWithoutAKeySql =>
        $"SELECT (SELECT count(*) FROM {ContentTable} h WHERE {Key} IS NULL AND {HasText}) "
        + $"+ (SELECT count(*) FROM {ContentTable} h WHERE {Key} = '' AND {HasText}) "
        + $"+ (SELECT count(*) FROM {ContentTable} h WHERE {Key} >= x'' AND {HasText});";

    // ---- the read path -------------------------------------------------------------------------------------------------------------

    internal override string CandidateSql { get; }

    internal override string TextsSql { get; }

    internal override string PrefixSql(int length) =>
        $"SELECT s.fts_rowid, {_text} FROM {EntryTable} s JOIN {ContentTable} h ON {Key} = s.key "
        + $"WHERE s.prefix_{length} = $q ORDER BY s.fts_rowid LIMIT $n;";

    internal override string HitsSql(string parameters, IReadOnlyList<string> payloadColumns) =>
        $"SELECT s.doc_id, {Key}{string.Concat(payloadColumns.Select(column => $", h.{Identifier.Quote(column)}"))} "
        + $"FROM {EntryTable} s JOIN {ContentTable} h ON {Key} = s.key WHERE s.doc_id IN ({parameters});";

    // ---- the outbox ----------------------------------------------------------------------------------------------------------------

    internal override string PendingBatchSql => $"SELECT key FROM {PendingTable} ORDER BY key LIMIT $n;";

    /// <summary>
    /// The batch that was read leaves the outbox <b>as it is stored</b>, not key by key: a text whose bytes are no valid UTF-8 comes
    /// back from the reader changed, a statement that binds it again finds nothing, and its note would stay in the outbox for ever
    /// (review of pull request 309).
    /// </summary>
    internal override string? ForgetPendingBatchSql =>
        $"DELETE FROM {PendingTable} WHERE key IN (SELECT key FROM {PendingTable} ORDER BY key LIMIT $n);";

    internal override string ForgetPendingSql => $"DELETE FROM {PendingTable} WHERE key = $id;";

    /// <summary>A trigger notes a key — and only a key: a row without one is not a row of the index, and nothing would take its note out again.</summary>
    private protected override string Note(string id) =>
        $"INSERT OR IGNORE INTO {PendingTable}(key) SELECT {id} WHERE typeof({id}) = 'text' AND {id} COLLATE BINARY <> '';";

    // ---- the sync in batches (ADR-0077) --------------------------------------------------------------------------------------------

    internal override string ChunkEndSql =>
        $"SELECT {Key} FROM {ContentTable} h WHERE {RowsOfTheBatch("$from")} ORDER BY {Key} LIMIT 2 OFFSET $size - 1;";

    /// <summary>
    /// <c>(rows read, rows without a text, 0)</c>: a batch reads rows that have a key only — the rows without one are counted by
    /// <see cref="RowsWithoutAKeySql"/>.
    /// </summary>
    internal override string BatchRowsSql =>
        $"SELECT count(*), coalesce(sum(CASE WHEN NOT ({HasText}) THEN 1 ELSE 0 END), 0), 0 FROM {ContentTable} h "
        + $"WHERE {RowsOfTheBatch("$from")} AND {Key} <= $to;";

    internal override string BatchDropUnreachedFtsSql =>
        $"DELETE FROM {FtsTable} WHERE rowid IN (SELECT s.fts_rowid FROM {EntryTable} s WHERE {EntriesOfTheBatch("s.key")} AND s.sync_generation = -$gen "
        + $"AND NOT EXISTS (SELECT 1 FROM {ContentTable} h WHERE {Key} = s.key AND {Indexable}));";

    internal override string BatchDropUnreachedEntriesSql =>
        $"DELETE FROM {EntryTable} WHERE {EntriesOfTheBatch("key")} AND sync_generation = -$gen "
        + $"AND NOT EXISTS (SELECT 1 FROM {ContentTable} h WHERE {Key} = {EntryTable}.key AND {Indexable});";

    /// <summary>
    /// <see cref="BatchDropUnreachedFtsSql"/> with another plan: the entries of the range of the batch, read by the index on their key
    /// (the <c>+</c> keeps SQLite from the index on the generation). What it removes is the same.
    /// </summary>
    internal string BatchDropUnreachedFtsByKeySql =>
        $"DELETE FROM {FtsTable} WHERE rowid IN (SELECT s.fts_rowid FROM {EntryTable} s WHERE {EntriesOfTheBatch("s.key")} AND +s.sync_generation = -$gen "
        + $"AND NOT EXISTS (SELECT 1 FROM {ContentTable} h WHERE {Key} = s.key AND {Indexable}));";

    /// <summary><see cref="BatchDropUnreachedEntriesSql"/> with the plan of <see cref="BatchDropUnreachedFtsByKeySql"/>.</summary>
    internal string BatchDropUnreachedEntriesByKeySql =>
        $"DELETE FROM {EntryTable} WHERE {EntriesOfTheBatch("key")} AND +sync_generation = -$gen "
        + $"AND NOT EXISTS (SELECT 1 FROM {ContentTable} h WHERE {Key} = {EntryTable}.key AND {Indexable});";

    /// <summary>How many entries a refresh wrote beside the sync and no batch has taken over, counted up to <c>$size</c>.</summary>
    internal override string WrittenBesideTheSyncSql =>
        $"SELECT count(*) FROM (SELECT 1 FROM {EntryTable} WHERE sync_generation = -$gen LIMIT $size);";

    /// <summary>
    /// With text keys the index on the generation holds LUI's number of an entry and not its key. The statements that go through it
    /// read every entry written beside the sync, in every batch: little beside a few refreshes, and seconds of every sync beside
    /// very many (issue #430). The statements that go through the index on the key read every entry of the range of the batch, which
    /// is as much whether one was refreshed or not. A batch runs the pair that reads fewer entries — and neither when no entry was
    /// written beside the sync, which is most syncs.
    /// </summary>
    internal override string[] BatchDropUnreached(long writtenBeside, int size) =>
        writtenBeside == 0 ? []
        : writtenBeside < size ? [BatchDropUnreachedFtsSql, BatchDropUnreachedEntriesSql]
        : [BatchDropUnreachedFtsByKeySql, BatchDropUnreachedEntriesByKeySql];

    /// <summary>The changed rows of the batch by their key: <c>(key, text_hash)</c> (<see cref="LinkedSource.BatchChangedSql"/>).</summary>
    internal override string BatchChangedSql =>
        $"CREATE TEMP TABLE IF NOT EXISTS {ChangedRows} (key TEXT PRIMARY KEY, text_hash INTEGER NOT NULL) WITHOUT ROWID; DELETE FROM {ChangedRows}; "
        + $"INSERT INTO {ChangedRows}(key, text_hash) SELECT {Key}, {TextHash.Of(_text)} FROM {ContentTable} h "
        + $"LEFT JOIN {EntryTable} s ON s.key = {Key} WHERE {RowsOfTheBatch("$from")} AND {Key} <= $to AND {Indexable} "
        + $"AND (s.key IS NULL OR s.sort_rank IS NOT {RankValue} OR {HasOldPrefixKeys} OR s.text_hash IS NOT {TextHash.Of(_text)});";

    internal override string BatchDropReplacedSql =>
        $"DELETE FROM {FtsTable} WHERE rowid IN (SELECT s.fts_rowid FROM {ChangedRows} c CROSS JOIN {EntryTable} s ON s.key = c.key);";

    /// <summary>
    /// The entries of the changed rows of the batch, added or updated <b>by key</b>: an entry that exists keeps its document id, and its
    /// packed rowid follows its new rank.
    /// </summary>
    internal override string BatchEntriesSql =>
        $"INSERT INTO {EntryTable}(key, sort_rank, prefix_1, prefix_2, sync_generation, text_hash) "
        + $"SELECT {Key}, {RankValue}, substr({Prefix}, 1, 1), substr({Prefix}, 1, 2), $gen, c.text_hash "
        + $"FROM {ChangedRows} c CROSS JOIN {ContentTable} h ON {Key} = c.key WHERE true ORDER BY c.key "
        + "ON CONFLICT(key) DO UPDATE SET sort_rank = excluded.sort_rank, prefix_1 = excluded.prefix_1, prefix_2 = excluded.prefix_2, sync_generation = excluded.sync_generation, "
        + "text_hash = excluded.text_hash;";

    internal override string BatchKeepSql =>
        $"UPDATE {EntryTable} SET sync_generation = $gen WHERE {EntriesOfTheBatch("key")} AND sync_generation <> $gen AND key NOT IN (SELECT key FROM {ChangedRows}) "
        + $"AND EXISTS (SELECT 1 FROM {ContentTable} h WHERE {Key} = {EntryTable}.key AND {Indexable});";

    internal override string BatchSearchSql =>
        $"INSERT INTO {FtsTable}(rowid, {Rules.IndexedColumn}) "
        + $"SELECT s.fts_rowid, {Rules.IndexedValue(_norm)} FROM {ChangedRows} c CROSS JOIN {EntryTable} s ON s.key = c.key "
        + $"CROSS JOIN {ContentTable} h ON {Key} = c.key ORDER BY s.fts_rowid;";

    /// <summary>
    /// The keys of the outbox in the range of the batch whose entry carries the generation of the sync. It starts from the outbox and
    /// looks each of its keys up in the entry table by the key, which is unique there; the generation is checked on that one row
    /// (the <c>+</c> keeps SQLite from the index on the generation). The index on the generation holds LUI's number of an entry and not
    /// its key: a statement that went through it read every entry that the sync had reached so far, in every batch (issue #321).
    /// </summary>
    internal override string BatchForgetPendingSql =>
        $"DELETE FROM {PendingTable} WHERE {EntriesOfTheBatch("key")} "
        + $"AND EXISTS (SELECT 1 FROM {EntryTable} s WHERE s.key = {PendingTable}.key AND +s.sync_generation = $gen);";

    // ---- the check -----------------------------------------------------------------------------------------------------------------

    private protected override string EntryKeyColumn => "key";

    internal override string MissingSql(bool count) =>
        $"SELECT {(count ? "count(*)" : Key)} FROM {ContentTable} h WHERE {Key} > '' AND {Indexable} "
        + $"AND NOT EXISTS (SELECT 1 FROM {EntryTable} s WHERE s.key = {Key}){(count ? ";" : $" ORDER BY {Key} LIMIT $n;")}";

    internal override string ExtraSql(bool count) =>
        $"SELECT {(count ? "count(*)" : "s.key")} FROM {EntryTable} s WHERE NOT EXISTS "
        + $"(SELECT 1 FROM {ContentTable} h WHERE {Key} = s.key AND {Indexable}){(count ? ";" : " ORDER BY s.key LIMIT $n;")}";

    internal override string DifferentSql(bool count) =>
        $"SELECT {(count ? "count(*)" : "s.key")} FROM {EntryTable} s JOIN {ContentTable} h ON {Key} = s.key "
        + $"WHERE {Indexable} AND (s.sort_rank IS NOT {RankValue} OR s.prefix_1 IS NOT substr({Prefix}, 1, 1) "
        + $"OR s.prefix_2 IS NOT substr({Prefix}, 1, 2)){(count ? ";" : " ORDER BY s.key LIMIT $n;")}";

    // ---- the tables ----------------------------------------------------------------------------------------------------------------

    internal override IReadOnlyList<string> CreateStatements() =>
    [
        $"""
        CREATE TABLE {EntryTable} (
            doc_id          INTEGER PRIMARY KEY CHECK (doc_id BETWEEN 0 AND {RowId.MaxDocId}),
            key             TEXT    NOT NULL UNIQUE CHECK (typeof(key) = 'text' AND key <> ''),
            sort_rank       INTEGER NOT NULL,
            fts_rowid       INTEGER GENERATED ALWAYS AS (sort_rank | doc_id) STORED,
            prefix_1        TEXT    NOT NULL,
            prefix_2        TEXT    NOT NULL,
            sync_generation INTEGER NOT NULL,
            text_hash       INTEGER NOT NULL
        );
        """,
        $"CREATE INDEX {EntryTable}_prefix_1 ON {EntryTable}(prefix_1, fts_rowid);",
        $"CREATE INDEX {EntryTable}_prefix_2 ON {EntryTable}(prefix_2, fts_rowid);",
        $"CREATE INDEX {EntryTable}_sync_generation ON {EntryTable}(sync_generation);",
        $"CREATE TABLE {PendingTable} (key TEXT PRIMARY KEY) WITHOUT ROWID;",
        $"""
        CREATE VIRTUAL TABLE {FtsTable} USING fts5(
            {Rules.IndexedColumn},
            content = '', contentless_delete = 1,
            tokenize = 'trigram remove_diacritics 1');
        """,
    ];

    // ---- one row -------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Brings the entry of the key <paramref name="id"/> in step with its row. The search entry goes; the entry itself goes only when its
    /// row is gone or not indexable any more — otherwise it is updated in place and <b>keeps its document id</b> (a remove and an insert
    /// would take the next free one with every refresh, and the ids of an index are 2³²).
    /// </summary>
    internal override string RefreshSql(string id) =>
        $"DELETE FROM {FtsTable} WHERE rowid = (SELECT fts_rowid FROM {EntryTable} WHERE key = {id}); "
        + $"DELETE FROM {EntryTable} WHERE key = {id} AND NOT EXISTS (SELECT 1 FROM {ContentTable} h WHERE {Key} = {id} AND {Indexable}); "
        + $"INSERT INTO {EntryTable}(key, sort_rank, prefix_1, prefix_2, sync_generation, text_hash) "
        + $"SELECT {Key}, {RankValue}, substr({Prefix}, 1, 1), substr({Prefix}, 1, 2), {CurrentGeneration}, $hash "
        + $"FROM {ContentTable} h WHERE {Key} = {id} AND {Indexable} "
        + "ON CONFLICT(key) DO UPDATE SET sort_rank = excluded.sort_rank, prefix_1 = excluded.prefix_1, prefix_2 = excluded.prefix_2, sync_generation = excluded.sync_generation, "
        + "text_hash = excluded.text_hash; "
        + $"INSERT INTO {FtsTable}(rowid, {Rules.IndexedColumn}) "
        + $"SELECT s.fts_rowid, {Rules.IndexedValue(_norm)} FROM {EntryTable} s JOIN {ContentTable} h ON {Key} = s.key "
        + $"WHERE s.key = {id} ORDER BY s.fts_rowid;";

    /// <summary>
    /// The key column, compared <b>binary</b> whatever collation the column declares: a table may give the column one collation and its
    /// primary key another (<c>id TEXT COLLATE NOCASE, PRIMARY KEY (id COLLATE BINARY)</c>), and a comparison without this would take
    /// the column's. The index of the primary key is binary (<c>LinkedTable.Verify</c>), so every seek still uses it.
    /// </summary>
    private string Key => $"{_key} COLLATE BINARY";

    internal override string ReadRowSql => $"SELECT CAST({_text} AS BLOB), {_weight} FROM {ContentTable} h WHERE {Key} = $id AND {Indexable};";

    /// <summary>A row is indexed when it has a text and a key: a text that is not empty.</summary>
    private protected override string Indexable => $"{HasText} AND typeof({Key}) = 'text' AND {Key} <> ''";

    /// <summary>The rank of a row: the packed rowid (ADR-0006) without the document id.</summary>
    private string RankValue => $"(({_priority} << 61) | (({RowId.MaxWeight} - {_weight}) << 32))";

    private protected override string ChangedRows => "temp.lui_changed_keys";

    /// <summary>The rows of the table after <paramref name="from"/> that have a key: texts — the blobs after them are no keys.</summary>
    private string RowsOfTheBatch(string from) => $"{Key} > {from} AND typeof({Key}) = 'text'";

    /// <summary>The entries (or the keys of the outbox) of the batch <c>($from, $to]</c>.</summary>
    private static string EntriesOfTheBatch(string key) => $"{key} > $from AND {key} <= $to";
}
