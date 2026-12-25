using Nordmann.LUI.Normalization;

namespace Nordmann.LUI.Schema;

/// <summary>
/// The content source <c>Embedded</c> (ADR-0014, ADR-0015, ADR-0006, ADR-0011): the content lives in a table of the
/// library, <c>lui_&lt;name&gt;_content</c>, with its generated columns, three indexes, an FTS5 table and three
/// triggers; the application writes through the index.
/// </summary>
internal sealed class EmbeddedSource : ContentSource
{
    /// <summary>The name of the source in <c>lui_meta</c> and in the definition.</summary>
    internal const string SourceName = "Embedded";

    internal EmbeddedSource(string indexName, IndexDefinition definition)
        : base(indexName, definition)
    {
        ContentTable = Content(indexName);
        FtsTable = Fts(indexName);
        CandidateSql =
            $"SELECT f.rowid, c.text FROM {FtsTable} f JOIN {ContentTable} c ON c.doc_id = (f.rowid & {RowId.MaxDocId}) "
            + $"WHERE {FtsTable} MATCH $expr ORDER BY f.rowid LIMIT $n;";
        CandidateRowsSql = $"SELECT rowid FROM {FtsTable} WHERE {FtsTable} MATCH $expr ORDER BY rowid LIMIT $n;";
        CountSql = $"SELECT count(*) FROM {ContentTable};";
        TextsSql = $"SELECT text, weight FROM {ContentTable};";
    }

    internal override string ContentTable { get; }

    internal override string FtsTable { get; }

    /// <summary>
    /// The text is fetched by <c>doc_id</c>, the low 32 bits of the rowid: one seek in the table itself, where
    /// a join on <c>fts_rowid</c> would first seek in an index (ADR-0006).
    /// </summary>
    internal override string CandidateSql { get; }

    /// <summary>
    /// The search index alone, without the content table: it holds the rowid of every entry, and the rowid is the rank. In an
    /// index that is whole an entry of the search index always has its row — the triggers write both in one statement —, so the
    /// candidates are the same. In a damaged one (<c>Check()</c> reports it) an entry without a row counts as a candidate here.
    /// </summary>
    internal override string? CandidateRowsSql { get; }

    internal override string CountSql { get; }

    internal override string TextsSql { get; }

    // ---- the writes (ADR-0016) --------------------------------------------------------------------

    internal string Upsert =>
        $"INSERT INTO {ContentTable}(key, text, weight, priority, payload) "
        + "VALUES ($key, $text, $weight, $priority, $payload) "
        + "ON CONFLICT(key) DO UPDATE SET text = excluded.text, weight = excluded.weight, "
        + "priority = excluded.priority, payload = excluded.payload;";

    /// <summary>
    /// The key and the stored payload of every entry, in the order of the rows: what <c>CheckPayloads()</c> reads — a full read of
    /// the index, one row at a time, in the snapshot of its transaction (ADR-0074).
    /// </summary>
    internal string PayloadsSql => $"SELECT key, payload FROM {ContentTable} ORDER BY doc_id;";

    internal string UpdateWeight => $"UPDATE {ContentTable} SET weight = $weight WHERE key = $key;";

    // ---- the weights of many entries (ADR-0094, issue #435) ---------------------------------------------------------

    /// <summary>
    /// The table of a call of <c>UpdateWeightMany</c>, on its connection (a temporary table lives and dies with its connection): the
    /// pairs of a piece of the call — a key once, with the weight of its last pair and the number of its pairs.
    /// </summary>
    internal static string CreateWeightsSql(string weights) =>
        $"CREATE TEMP TABLE {weights} (key TEXT PRIMARY KEY, weight INTEGER NOT NULL, pairs INTEGER NOT NULL) WITHOUT ROWID;";

    /// <summary>Notes the pair <c>($key, $weight)</c>: a key that comes again gets the weight of this pair and counts once more.</summary>
    internal static string NoteWeightSql(string weights) =>
        $"INSERT INTO {weights}(key, weight, pairs) VALUES ($key, $weight, 1) "
        + "ON CONFLICT(key) DO UPDATE SET weight = excluded.weight, pairs = pairs + 1;";

    /// <summary>How many of the noted pairs name an entry of the index — what a call of <c>UpdateWeight</c> for each would have answered with <c>true</c>.</summary>
    internal string CountWeightsSql(string weights) =>
        $"SELECT coalesce(sum(w.pairs), 0) FROM {weights} w JOIN {ContentTable} c ON c.key = w.key;";

    /// <summary>
    /// Gives every entry that has a noted pair its weight, in one statement: the search index then writes one segment for a change
    /// where a statement for each change writes two (measured in issue #435).
    /// </summary>
    internal string UpdateWeightsSql(string weights) =>
        $"UPDATE {ContentTable} SET weight = w.weight FROM {weights} w WHERE {ContentTable}.key = w.key;";

    /// <summary>Empties the table of the call for its next piece.</summary>
    internal static string ClearWeightsSql(string weights) => $"DELETE FROM {weights};";

    internal string UpdatePriority => $"UPDATE {ContentTable} SET priority = $priority WHERE key = $key;";

    internal string Remove => $"DELETE FROM {ContentTable} WHERE key = $key;";

    // ---- the sync and the check (ADR-0016, ADR-0016, ADR-0016, ADR-0046) -------------------------------------------------

    /// <summary>
    /// The stored entry of <c>$key</c>: <c>(doc_id, same)</c>, <c>same</c> being 1 when text, weight, priority and payload
    /// are those of the parameters — a sync writes only what differs, so a sync that runs again after an abort skips what
    /// the first one committed.
    /// </summary>
    internal string CompareSql =>
        $"SELECT doc_id, text IS $text AND weight IS $weight AND priority IS $priority AND payload IS $payload "
        + $"FROM {ContentTable} WHERE key = $key;";

    /// <summary>
    /// The table of a sync, on the connection of the run (a temporary table lives and dies with its connection, ADR-0070): the keys that were in the index when the sync began, and that it
    /// has not found in the source yet. What is left at the end is removed — by key, so the outcome does not depend on
    /// the document ids: a key the application adds meanwhile stays, a key that was there and is not in the source goes.
    /// </summary>
    /// <remarks>
    /// Without a rowid: the table is its primary key, so a key is stored once. With a rowid it was stored twice, in the table and in
    /// the index of its primary key (issue #338).
    /// </remarks>
    internal static string CreateStartSql(string start) => $"CREATE TEMP TABLE {start} (key TEXT PRIMARY KEY) WITHOUT ROWID;";

    /// <summary>Notes every key of the index in the table of a sync.</summary>
    internal string SnapshotSql(string start) => $"INSERT INTO {start}(key) SELECT key FROM {ContentTable};";

    /// <summary>Crosses the key <c>$key</c> off the table of a sync: the source has it.</summary>
    internal static string FoundInSourceSql(string start) => $"DELETE FROM {start} WHERE key = $key;";

    internal static string DropTempSql(string table) => $"DROP TABLE IF EXISTS temp.{table};";

    /// <summary>
    /// The next <c>$n</c> keys the source did not have: the first ones of the table of the run, in the order of the keys. A batch
    /// of the removal takes them out of the table when it is done (<see cref="TakeNotFoundSql"/>), so the next one begins where
    /// this one ended.
    /// </summary>
    internal static string NotFoundSql(string start) => $"SELECT key FROM {start} ORDER BY key LIMIT $n;";

    /// <summary>
    /// Takes the keys of <see cref="NotFoundSql"/> out of the table of the run. The table says where the removal stands, and no
    /// key that was read does: a key that does not come back as it is stored — one that somebody else wrote into the index, as
    /// bytes or as text that is not UTF-8 — would lead a removal that goes on "after the last key" astray.
    /// </summary>
    internal static string TakeNotFoundSql(string start) =>
        $"DELETE FROM {start} WHERE key IN (SELECT key FROM {start} ORDER BY key LIMIT $n);";

    /// <summary>Removes the entry of the key <c>$key</c>, if it is still there.</summary>
    internal string RemoveNotFoundSql => $"DELETE FROM {ContentTable} WHERE key = $key;";

    /// <summary>The entries whose key a check did not find in the source: their count, or the keys of the first <c>$n</c>.</summary>
    internal string NotInSourceSql(string found, bool count) =>
        count
            ? $"SELECT count(*) FROM {ContentTable} WHERE key NOT IN (SELECT key FROM {found});"
            : $"SELECT key FROM {ContentTable} WHERE key NOT IN (SELECT key FROM {found}) ORDER BY doc_id LIMIT $n;";

    /// <summary>A key of the source that is not in the index.</summary>
    internal const int FoundMissing = 0;

    /// <summary>A key of the source whose entry is as in the source.</summary>
    internal const int FoundSame = 1;

    /// <summary>A key of the source whose entry differs.</summary>
    internal const int FoundDifferent = 2;

    /// <summary>The table of a check: every key of the source, with what it found (<see cref="FoundMissing"/> …).</summary>
    internal static string CreateFoundSql(string found) => $"CREATE TEMP TABLE {found} (key TEXT PRIMARY KEY, state INTEGER NOT NULL);";

    /// <summary>Notes what <c>$key</c> found; a later entry of the same key replaces it.</summary>
    internal static string FoundSql(string found) => $"INSERT OR REPLACE INTO {found}(key, state) VALUES ($key, $state);";

    /// <summary>The first <c>$n</c> keys with a state, each with the count of all of them: <c>(key, count)</c>.</summary>
    internal static string FoundKeysSql(string found, int state) =>
        $"SELECT key, count(*) OVER () FROM {found} WHERE state = {state.ToString(System.Globalization.CultureInfo.InvariantCulture)} ORDER BY key LIMIT $n;";

    /// <summary>Builds the search index anew from the content table — FTS5 reads it in the order of the rowid.</summary>
    internal string RebuildSql => $"INSERT INTO {FtsTable}({FtsTable}) VALUES ('rebuild');";

    /// <summary>
    /// The integrity check of the search index <b>against the content table</b> (<c>rank = 1</c>): a row the triggers
    /// did not carry into the search index is found too.
    /// </summary>
    internal override string IntegrityCheckSql => $"INSERT INTO {FtsTable}({FtsTable}, rank) VALUES ('integrity-check', 1);";

    /// <summary>The three triggers that keep the search index in step: <c>(name, sql)</c> as SQLite stores them.</summary>
    internal IReadOnlyList<(string Name, string Sql)> TriggerStatements()
    {
        var content = ContentTable;
        return
        [
            .. Triggers(content, FtsTable, Rules.IndexedColumn)
                .Select(sql => (Name: sql.Split(' ', 4)[2], Sql: sql.Trim().TrimEnd(';'))),
        ];
    }

    /// <summary>The statements that read the triggers as SQLite stores them: <c>(name, sql)</c>.</summary>
    internal string StoredTriggersSql =>
        $"SELECT name, sql FROM sqlite_master WHERE type = 'trigger' AND tbl_name = '{ContentTable}' "
        + $"AND name IN ('{ContentTable}_after_insert', '{ContentTable}_after_delete', '{ContentTable}_after_update');";

    /// <summary>Removes the three triggers, if they are there.</summary>
    internal string DropTriggersSql =>
        $"DROP TRIGGER IF EXISTS {ContentTable}_after_insert; DROP TRIGGER IF EXISTS {ContentTable}_after_delete; DROP TRIGGER IF EXISTS {ContentTable}_after_update;";

    internal override string PrefixSql(int length) =>
        $"SELECT fts_rowid FROM {ContentTable} WHERE prefix_{length} = $q ORDER BY fts_rowid LIMIT $n;";

    internal override bool PrefixReadsText => false;

    internal override string HitsWithTextSql(string parameters, IReadOnlyList<string> payloadColumns) =>
        $"SELECT doc_id, key{string.Concat(payloadColumns.Select(column => ", " + column))}, text FROM {ContentTable} WHERE doc_id IN ({parameters});";

    internal override string HitsSql(string parameters, IReadOnlyList<string> payloadColumns) =>
        $"SELECT doc_id, key{string.Concat(payloadColumns.Select(column => ", " + column))} FROM {ContentTable} WHERE doc_id IN ({parameters});";

    internal override IReadOnlyList<string> CreateStatements()
    {
        var content = ContentTable;
        var fts = FtsTable;
        var column = Rules.IndexedColumn;

        return
        [
            ContentTableStatement(),
            $"CREATE INDEX {content}_prefix_1 ON {content}(prefix_1, fts_rowid);",
            $"CREATE INDEX {content}_prefix_2 ON {content}(prefix_2, fts_rowid);",
            $"""
            CREATE VIRTUAL TABLE {fts} USING fts5(
                {column},
                content = '{content}', content_rowid = 'fts_rowid', columnsize = 0,
                tokenize = 'trigram remove_diacritics 1');
            """,
            .. Triggers(content, fts, column),
        ];
    }

    /// <summary>The statements that remove an <c>Embedded</c> index, in the order they have to run.</summary>
    internal static IReadOnlyList<string> Drop(string indexName)
    {
        var content = Content(indexName);

        return
        [
            $"DROP TRIGGER IF EXISTS {content}_after_insert;",
            $"DROP TRIGGER IF EXISTS {content}_after_delete;",
            $"DROP TRIGGER IF EXISTS {content}_after_update;",
            $"DROP TABLE IF EXISTS {Fts(indexName)};",
            $"DROP TABLE IF EXISTS {content};",
        ];
    }

    private static string Content(string indexName) => $"lui_{indexName}_content";

    private static string Fts(string indexName) => $"lui_{indexName}_fts";

    /// <summary>
    /// The content table. The prefix columns hold the first letters of the text a query is read against, the
    /// columns of the kind decide which (<see cref="IndexKindRules"/>). lower() folds ASCII only (ADR-0005).
    /// </summary>
    private string ContentTableStatement() =>
        $"""
        CREATE TABLE {ContentTable} (
            doc_id      INTEGER PRIMARY KEY CHECK (doc_id BETWEEN 0 AND {RowId.MaxDocId}),
            key         TEXT    NOT NULL UNIQUE,
            text        TEXT    NOT NULL,
            weight      INTEGER NOT NULL CHECK (weight BETWEEN 0 AND {RowId.MaxWeight}),
            priority    INTEGER NOT NULL DEFAULT 3 CHECK (priority BETWEEN 0 AND 3),
            payload     BLOB,
            search_text TEXT GENERATED ALWAYS AS ({SqlNormalizer.Transliteration("text", Definition.GermanTransliteration)}) VIRTUAL{CompactColumn(Rules)},
            prefix_1    TEXT GENERATED ALWAYS AS (substr(lower({Rules.PrefixSource}), 1, 1)) STORED,
            prefix_2    TEXT GENERATED ALWAYS AS (substr(lower({Rules.PrefixSource}), 1, 2)) STORED,
            fts_rowid   INTEGER GENERATED ALWAYS AS ((priority << 61) | (({RowId.MaxWeight} - weight) << 32) | doc_id) STORED
        );
        """;

    /// <summary>The compact column of the kind after <c>search_text</c>, in the layout of the content table.</summary>
    private static string CompactColumn(IndexKindRules rules) =>
        rules.CompactColumnDefinition is { } definition ? $",\n    {definition}" : string.Empty;

    /// <summary>The triggers; <paramref name="column"/> is the one column the search index holds.</summary>
    private static string[] Triggers(string content, string fts, string column)
    {
        var added = $"new.{column}";
        var removed = $"old.{column}";

        return
        [
            $"""
            CREATE TRIGGER {content}_after_insert AFTER INSERT ON {content} BEGIN
                INSERT INTO {fts}(rowid, {column}) VALUES (new.fts_rowid, {added});
            END;
            """,
            $"""
            CREATE TRIGGER {content}_after_delete AFTER DELETE ON {content} BEGIN
                INSERT INTO {fts}({fts}, rowid, {column}) VALUES ('delete', old.fts_rowid, {removed});
            END;
            """,

            // Only a change of the rowid or of the indexed text reaches the search index: an identical
            // upsert and a change of the payload alone leave it alone (review P1) — every touch is a
            // delete and an insert, and a new small segment. For a multi-word index only a change of the
            // compact text counts: „Apfel Kuchen" to „Apfel-Kuchen" is none.
            $"""
            CREATE TRIGGER {content}_after_update AFTER UPDATE OF text, weight, priority ON {content}
            WHEN old.fts_rowid IS NOT new.fts_rowid OR old.{column} IS NOT new.{column}
            BEGIN
                INSERT INTO {fts}({fts}, rowid, {column}) VALUES ('delete', old.fts_rowid, {removed});
                INSERT INTO {fts}(rowid, {column}) VALUES (new.fts_rowid, {added});
            END;
            """,
        ];
    }
}
