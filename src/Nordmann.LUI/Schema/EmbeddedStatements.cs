using Nordmann.LUI.Normalization;

namespace Nordmann.LUI.Schema;

/// <summary>
/// The directory of the statements of an embedded index (issue #348): every statement the index runs, complete, under
/// its name, built once when the source is built. The code that runs a statement takes it from here; none is put
/// together where it is used.
/// </summary>
/// <param name="indexName">The name of the index.</param>
/// <param name="definition">The stored definition of the index.</param>
/// <param name="rules">The rules of the kind of the index.</param>
internal sealed class EmbeddedStatements(string indexName, IndexDefinition definition, IndexKindRules rules)
    : SourceStatements(FtsTable(indexName))
{
    // ---- the tables --------------------------------------------------------------------------------------------------

    /// <inheritdoc/>
    internal override IReadOnlyList<string> Create { get; } =
        [
        ContentTableOf(indexName, definition, rules),
        $"CREATE INDEX {ContentTable(indexName)}_prefix_1 ON {ContentTable(indexName)}(prefix_1, fts_rowid);",
        $"CREATE INDEX {ContentTable(indexName)}_prefix_2 ON {ContentTable(indexName)}(prefix_2, fts_rowid);",
        $"""
        CREATE VIRTUAL TABLE {FtsTable(indexName)} USING fts5(
            {rules.IndexedColumn},
            content = '{ContentTable(indexName)}', content_rowid = 'fts_rowid', columnsize = 0,
            tokenize = 'trigram remove_diacritics 1');
        """,
        .. TriggersOf(ContentTable(indexName), FtsTable(indexName), rules.IndexedColumn),
    ];

    /// <summary>The three triggers that keep the search index in step: <c>(name, sql)</c> as SQLite stores them.</summary>
    internal IReadOnlyList<(string Name, string Sql)> Triggers { get; } =
        [
        .. TriggersOf(ContentTable(indexName), FtsTable(indexName), rules.IndexedColumn)
            .Select(sql => (Name: sql.Split(' ', 4)[2], Sql: sql.Trim().TrimEnd(';'))),
    ];

    /// <summary>The statements that read the triggers as SQLite stores them: <c>(name, sql)</c>.</summary>
    internal string StoredTriggers { get; } =
        $"SELECT name, sql FROM sqlite_master WHERE type = 'trigger' AND tbl_name = '{ContentTable(indexName)}' "
    + $"AND name IN ('{ContentTable(indexName)}_after_insert', '{ContentTable(indexName)}_after_delete', '{ContentTable(indexName)}_after_update');";

    /// <summary>Removes the three triggers, if they are there.</summary>
    internal string DropTriggers { get; } =
        $"DROP TRIGGER IF EXISTS {ContentTable(indexName)}_after_insert; DROP TRIGGER IF EXISTS {ContentTable(indexName)}_after_delete; "
    + $"DROP TRIGGER IF EXISTS {ContentTable(indexName)}_after_update;";

    // ---- the read path ------------------------------------------------------------------------------------------------

    /// <summary>
    /// The text is fetched by <c>doc_id</c>, the low 32 bits of the rowid: one seek in the table itself, where
    /// a join on <c>fts_rowid</c> would first seek in an index (ADR-0006).
    /// </summary>
    internal override string Candidate { get; } =
        $"SELECT f.rowid, c.text FROM {FtsTable(indexName)} f JOIN {ContentTable(indexName)} c ON c.doc_id = (f.rowid & {RowId.MaxDocId}) "
    + $"WHERE {FtsTable(indexName)} MATCH $expr ORDER BY f.rowid LIMIT $n;";

    /// <summary>
    /// The search index alone, without the content table: it holds the rowid of every entry, and the rowid is the rank. In an
    /// index that is whole an entry of the search index always has its row — the triggers write both in one statement —, so the
    /// candidates are the same. In a damaged one (<c>Check()</c> reports it) an entry without a row counts as a candidate here.
    /// </summary>
    internal override string? CandidateRows { get; } =
        $"SELECT rowid FROM {FtsTable(indexName)} WHERE {FtsTable(indexName)} MATCH $expr ORDER BY rowid LIMIT $n;";

    internal override string Count { get; } = $"SELECT count(*) FROM {ContentTable(indexName)};";

    internal override string Texts { get; } = $"SELECT text, weight FROM {ContentTable(indexName)};";

    /// <inheritdoc/>
    internal override string Prefix1 { get; } =
        $"SELECT fts_rowid FROM {ContentTable(indexName)} WHERE prefix_1 = $q ORDER BY fts_rowid LIMIT $n;";

    /// <inheritdoc/>
    internal override string Prefix2 { get; } =
        $"SELECT fts_rowid FROM {ContentTable(indexName)} WHERE prefix_2 = $q ORDER BY fts_rowid LIMIT $n;";

    /// <inheritdoc/>
    internal override string Hits(string parameters, IReadOnlyList<string> payloadColumns) =>
        $"SELECT doc_id, key{string.Concat(payloadColumns.Select(column => ", " + column))} FROM {ContentTable(indexName)} WHERE doc_id IN ({parameters});";

    /// <inheritdoc/>
    internal override string HitsWithText(string parameters, IReadOnlyList<string> payloadColumns) =>
        $"SELECT doc_id, key{string.Concat(payloadColumns.Select(column => ", " + column))}, text FROM {ContentTable(indexName)} WHERE doc_id IN ({parameters});";

    /// <summary>
    /// The key and the stored payload of every entry, in the order of the rows: what <c>CheckPayloads()</c> reads — a full read of
    /// the index, one row at a time, in the snapshot of its transaction (ADR-0074).
    /// </summary>
    internal string Payloads { get; } = $"SELECT key, payload FROM {ContentTable(indexName)} ORDER BY doc_id;";

    // ---- the writes (ADR-0016) ----------------------------------------------------------------------------------------

    internal string Upsert { get; } =
        $"INSERT INTO {ContentTable(indexName)}(key, text, weight, priority, payload) "
    + "VALUES ($key, $text, $weight, $priority, $payload) "
    + "ON CONFLICT(key) DO UPDATE SET text = excluded.text, weight = excluded.weight, "
    + "priority = excluded.priority, payload = excluded.payload;";

    internal string UpdateWeight { get; } = $"UPDATE {ContentTable(indexName)} SET weight = $weight WHERE key = $key;";

    internal string UpdatePriority { get; } = $"UPDATE {ContentTable(indexName)} SET priority = $priority WHERE key = $key;";

    internal string Remove { get; } = $"DELETE FROM {ContentTable(indexName)} WHERE key = $key;";

    // ---- the sync and the check (ADR-0016, ADR-0046) ------------------------------------------------------------------

    /// <summary>
    /// The stored entry of <c>$key</c>: <c>(doc_id, same)</c>, <c>same</c> being 1 when text, weight, priority and payload
    /// are those of the parameters — a sync writes only what differs, so a sync that runs again after an abort skips what
    /// the first one committed.
    /// </summary>
    internal string Compare { get; } =
        $"SELECT doc_id, text IS $text AND weight IS $weight AND priority IS $priority AND payload IS $payload "
    + $"FROM {ContentTable(indexName)} WHERE key = $key;";

    /// <summary>Removes the entry of the key <c>$key</c>, if it is still there.</summary>
    internal string RemoveNotFound { get; } = $"DELETE FROM {ContentTable(indexName)} WHERE key = $key;";

    /// <summary>Builds the search index anew from the content table — FTS5 reads it in the order of the rowid.</summary>
    internal string Rebuild { get; } = $"INSERT INTO {FtsTable(indexName)}({FtsTable(indexName)}) VALUES ('rebuild');";

    /// <summary>
    /// The integrity check of the search index <b>against the content table</b> (<c>rank = 1</c>): a row the triggers
    /// did not carry into the search index is found too.
    /// </summary>
    internal override string IntegrityCheck { get; } =
        $"INSERT INTO {FtsTable(indexName)}({FtsTable(indexName)}, rank) VALUES ('integrity-check', 1);";

    // ---- with a temporary table of one call: the caller names it ------------------------------------------------------

    /// <summary>
    /// The table of a sync, on the connection of the run (a temporary table lives and dies with its connection, ADR-0070): the keys that were in the index when the sync began, and that it
    /// has not found in the source yet. What is left at the end is removed — by key, so the outcome does not depend on
    /// the document ids: a key the application adds meanwhile stays, a key that was there and is not in the source goes.
    /// </summary>
    /// <remarks>
    /// Without a rowid: the table is its primary key, so a key is stored once. With a rowid it was stored twice, in the table and in
    /// the index of its primary key (issue #338).
    /// </remarks>
    internal static string CreateStart(string start) => $"CREATE TEMP TABLE {start} (key TEXT PRIMARY KEY) WITHOUT ROWID;";

    /// <summary>Notes every key of the index in the table of a sync.</summary>
    internal string Snapshot(string start) => $"INSERT INTO {start}(key) SELECT key FROM {ContentTable(indexName)};";

    /// <summary>Crosses the key <c>$key</c> off the table of a sync: the source has it.</summary>
    internal static string FoundInSource(string start) => $"DELETE FROM {start} WHERE key = $key;";


    internal static string DropTemp(string table) => $"DROP TABLE IF EXISTS temp.{table};";

    /// <summary>
    /// The next <c>$n</c> keys the source did not have: the first ones of the table of the run, in the order of the keys. A batch
    /// of the removal takes them out of the table when it is done (<see cref="TakeNotFound"/>), so the next one begins where
    /// this one ended.
    /// </summary>
    internal static string NotFound(string start) => $"SELECT key FROM {start} ORDER BY key LIMIT $n;";

    /// <summary>
    /// Takes the keys of <see cref="NotFound"/> out of the table of the run. The table says where the removal stands, and no
    /// key that was read does: a key that does not come back as it is stored — one that somebody else wrote into the index, as
    /// bytes or as text that is not UTF-8 — would lead a removal that goes on "after the last key" astray.
    /// </summary>
    internal static string TakeNotFound(string start) =>
        $"DELETE FROM {start} WHERE key IN (SELECT key FROM {start} ORDER BY key LIMIT $n);";

    /// <summary>The entries whose key a check did not find in the source: their count, or the keys of the first <c>$n</c>.</summary>
    internal string NotInSource(string found, bool count) =>
        count
            ? $"SELECT count(*) FROM {ContentTable(indexName)} WHERE key NOT IN (SELECT key FROM {found});"
            : $"SELECT key FROM {ContentTable(indexName)} WHERE key NOT IN (SELECT key FROM {found}) ORDER BY doc_id LIMIT $n;";

    /// <summary>A key of the source that is not in the index.</summary>
    internal const int FoundMissing = 0;

    /// <summary>A key of the source whose entry is as in the source.</summary>
    internal const int FoundSame = 1;

    /// <summary>A key of the source whose entry differs.</summary>
    internal const int FoundDifferent = 2;

    /// <summary>The table of a check: every key of the source, with what it found (<see cref="FoundMissing"/> …).</summary>
    internal static string CreateFound(string found) => $"CREATE TEMP TABLE {found} (key TEXT PRIMARY KEY, state INTEGER NOT NULL);";

    /// <summary>Notes what <c>$key</c> found; a later entry of the same key replaces it.</summary>
    internal static string Found(string found) => $"INSERT OR REPLACE INTO {found}(key, state) VALUES ($key, $state);";

    /// <summary>The first <c>$n</c> keys with a state, each with the count of all of them: <c>(key, count)</c>.</summary>
    internal static string FoundKeys(string found, int state) =>
        $"SELECT key, count(*) OVER () FROM {found} WHERE state = {state.ToString(System.Globalization.CultureInfo.InvariantCulture)} ORDER BY key LIMIT $n;";

    // ---- by the name of an index --------------------------------------------------------------------------------------

    /// <summary>The statements that remove an <c>Embedded</c> index, in the order they have to run.</summary>
    internal static IReadOnlyList<string> Drop(string indexName)
    {
        var content = ContentTable(indexName);
        return
        [
            $"DROP TRIGGER IF EXISTS {content}_after_insert;",
            $"DROP TRIGGER IF EXISTS {content}_after_delete;",
            $"DROP TRIGGER IF EXISTS {content}_after_update;",
            $"DROP TABLE IF EXISTS {FtsTable(indexName)};",
            $"DROP TABLE IF EXISTS {content};",
        ];
    }

    /// <summary>The name of the content table of an index.</summary>
    internal static string ContentTable(string indexName) => $"lui_{indexName}_content";

    /// <summary>The name of the search index of an index.</summary>
    internal static string FtsTable(string indexName) => $"lui_{indexName}_fts";

    /// <summary>
    /// The content table. The prefix columns hold the first letters of the text a query is read against, the
    /// columns of the kind decide which (<see cref="IndexKindRules"/>). lower() folds ASCII only (ADR-0005).
    /// </summary>
    private static string ContentTableOf(string indexName, IndexDefinition definition, IndexKindRules rules) =>
        $"""
        CREATE TABLE {ContentTable(indexName)} (
            doc_id      INTEGER PRIMARY KEY CHECK (doc_id BETWEEN 0 AND {RowId.MaxDocId}),
            key         TEXT    NOT NULL UNIQUE,
            text        TEXT    NOT NULL,
            weight      INTEGER NOT NULL CHECK (weight BETWEEN 0 AND {RowId.MaxWeight}),
            priority    INTEGER NOT NULL DEFAULT 3 CHECK (priority BETWEEN 0 AND 3),
            payload     BLOB,
            search_text TEXT GENERATED ALWAYS AS ({SqlNormalizer.Transliteration("text", definition.GermanTransliteration)}) VIRTUAL{CompactColumn(rules)},
            prefix_1    TEXT GENERATED ALWAYS AS (substr(lower({rules.PrefixSource}), 1, 1)) STORED,
            prefix_2    TEXT GENERATED ALWAYS AS (substr(lower({rules.PrefixSource}), 1, 2)) STORED,
            fts_rowid   INTEGER GENERATED ALWAYS AS ((priority << 61) | (({RowId.MaxWeight} - weight) << 32) | doc_id) STORED
        );
        """;

    private static string CompactColumn(IndexKindRules rules) =>
        rules.CompactColumnDefinition is { } definition ? $",\n    {definition}" : string.Empty;

    /// <summary>The triggers; <paramref name="column"/> is the one column the search index holds.</summary>
    private static string[] TriggersOf(string content, string fts, string column)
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
