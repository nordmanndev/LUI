using Microsoft.Data.Sqlite;
using Nordmann.LUI.Normalization;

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
/// statements that write the index: <see cref="RefreshSql"/> for one row, <see cref="BatchEntriesSql"/> and <see cref="BatchSearchSql"/>
/// for a batch of rows — and, if the application wants them, the same statements in three triggers (<see cref="TriggerScript"/>).
/// Every name of the application is checked against <see cref="Identifier.ApplicationPattern"/> and quoted.
/// </para>
/// </summary>
internal class LinkedSource : ContentSource
{
    /// <summary>The name of the source in <c>lui_meta</c> and in the definition.</summary>
    internal const string SourceName = "Linked";

    private protected readonly string _key;
    private protected readonly string _text;
    private protected readonly string _weight;
    private protected readonly string _priority;
    private protected readonly string _norm;
    private readonly IReadOnlyList<string> _payloadColumns;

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
        _payloadColumns = Link.PayloadColumns is { } columns
            ? [.. columns.Select(column => Identifier.ValidateApplicationName(column, "the payload columns of the definition"))]
            : [];

        ContentTable = Identifier.Quote(Link.Table);
        FtsTable = Fts(indexName);
        EntryTable = Entries(indexName);
        PendingTable = Pending(indexName);
        _key = $"h.{Identifier.Quote(Link.Key)}";
        _text = $"h.{Identifier.Quote(Link.Text)}";

        // A weight or a priority out of range would break the packed rowid; the application's table may hold
        // anything, so they are brought into range: a negative weight is 0, a priority outside 0 … 3 is normal.
        _weight = Link.Weight is { } weight
            ? $"min(max(coalesce(CAST(h.{Identifier.Quote(weight)} AS INTEGER), 0), 0), {RowId.MaxWeight})"
            : "0";
        _priority = Link.Priority is { } priority
            ? $"CASE WHEN CAST(h.{Identifier.Quote(priority)} AS INTEGER) BETWEEN 0 AND 3 THEN CAST(h.{Identifier.Quote(priority)} AS INTEGER) ELSE 3 END"
            : "3";
        _norm = SqlNormalizer.Transliteration(_text, definition.GermanTransliteration);

        CandidateSql =
            $"SELECT f.rowid, {_text} FROM {FtsTable} f JOIN {ContentTable} h ON {_key} = (f.rowid & {RowId.MaxDocId}) "
            + $"WHERE {FtsTable} MATCH $expr ORDER BY f.rowid LIMIT $n;";
        CountSql = $"SELECT count(*) FROM {EntryTable};";
        TextsSql = $"SELECT {_text}, {_weight} FROM {EntryTable} s JOIN {ContentTable} h ON {_key} = s.doc_id;";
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

    /// <summary>
    /// The rows that have a text and no key the index can hold, where the batches of a sync do not read them — counted once per sync into
    /// <c>KeyOutOfRange</c>. <see langword="null"/> when the batches count every such row themselves (whole-number keys).
    /// </summary>
    internal virtual string? RowsWithoutAKeySql => null;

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

    /// <summary>The next keys of the outbox, the smallest first, at most <c>$n</c>.</summary>
    internal virtual string PendingBatchSql => $"SELECT doc_id FROM {PendingTable} ORDER BY doc_id LIMIT $n;";

    /// <summary>Takes <c>$id</c> out of the outbox: its entry is in step with its row.</summary>
    /// <summary>
    /// Takes the keys that <see cref="PendingBatchSql"/> just read out of the outbox in one statement, or <see langword="null"/> when the
    /// keys are forgotten one by one (whole numbers: every key that is read can be bound again).
    /// </summary>
    internal virtual string? ForgetPendingBatchSql => null;

    internal virtual string ForgetPendingSql => $"DELETE FROM {PendingTable} WHERE doc_id = $id;";

    /// <summary>The number of keys in the outbox.</summary>
    internal string PendingCountSql => $"SELECT count(*) FROM {PendingTable};";

    internal override string CandidateSql { get; }

    internal override string CountSql { get; }

    /// <summary>The texts of the entries that are in the index — not of every row of the table.</summary>
    internal override string TextsSql { get; }

    /// <summary>
    /// The bytes of the text of one row, if it would be indexed, and its weight: <c>(bytes, weight)</c> for <c>$id</c>. The text is read once
    /// (issue #336): the fingerprint is taken from the bytes, the string for the typo dictionary is decoded from them.
    /// </summary>
    internal virtual string ReadRowSql => $"SELECT CAST({_text} AS BLOB), {_weight} FROM {ContentTable} h WHERE {_key} = $id AND {Indexable};";

    // ---- the sync in batches (ADR-0077) ----------------------------------------------------------------------------------------

    /// <summary>
    /// The keys that end the next batch of a sync and begin the one after it: the <c>$size</c>-th key after <c>$from</c> and the one that
    /// follows it — none, when the batch is the last one, and one, when the batch is exactly the rest of the table.
    /// </summary>
    internal virtual string ChunkEndSql =>
        $"SELECT {_key} FROM {ContentTable} h WHERE {_key} > $from ORDER BY {_key} LIMIT 2 OFFSET $size - 1;";

    /// <summary>
    /// What the rows of the batch <c>($from, $to]</c> are: <c>(rows read, rows without a text, rows with a text and a key out of range)</c>.
    /// The rows that are left out are counted where they are read — the batches add up to what the table has, without a second pass over it.
    /// </summary>
    internal virtual string BatchRowsSql =>
        $"SELECT count(*), coalesce(sum(CASE WHEN NOT ({HasText}) THEN 1 ELSE 0 END), 0), "
        + $"coalesce(sum(CASE WHEN ({HasText}) AND NOT ({KeyInRange}) THEN 1 ELSE 0 END), 0) FROM {ContentTable} h "
        + $"WHERE {_key} > $from AND {_key} <= $to;";

    /// <summary>
    /// A statement of a batch, before the others: the search entries of the keys of <c>($from, $to]</c> that a refresh wrote beside this sync
    /// (<c>sync_generation = -$gen</c>) and whose row is gone, or has no text, or a key out of range now. The batch would not take such a row, and the
    /// removal at the end leaves the entry — so the batch removes it, as the refresh would have, had it run now. Entries that exist from
    /// the previous state are the removal's, not the batch's.
    /// </summary>
    internal virtual string BatchDropUnreachedFtsSql =>
        $"DELETE FROM {FtsTable} WHERE rowid IN (SELECT s.fts_rowid FROM {EntryTable} s WHERE s.doc_id > $from AND s.doc_id <= $to AND s.sync_generation = -$gen "
        + $"AND NOT EXISTS (SELECT 1 FROM {ContentTable} h WHERE {_key} = s.doc_id AND {Indexable}));";

    /// <summary>The entries themselves, after <see cref="BatchDropUnreachedFtsSql"/>.</summary>
    internal virtual string BatchDropUnreachedEntriesSql =>
        $"DELETE FROM {EntryTable} WHERE doc_id > $from AND doc_id <= $to AND sync_generation = -$gen "
        + $"AND NOT EXISTS (SELECT 1 FROM {ContentTable} h WHERE {_key} = {EntryTable}.doc_id AND {Indexable});";

    /// <summary>
    /// A statement that counts the entries written beside the sync (<c>$gen</c>, up to <c>$size</c>), for a source whose batch chooses
    /// its statements by that number (<see cref="BatchDropUnreached"/>); <see langword="null"/> for a source that does not.
    /// </summary>
    internal virtual string? WrittenBesideTheSyncSql => null;

    /// <summary>
    /// The statements with which a batch of <paramref name="size"/> rows drops what a refresh wrote beside the sync: the search entries
    /// first, then the entries. With whole-number keys the index on the generation ends with the key, and the two statements read the
    /// range of the batch only: they run in every batch.
    /// </summary>
    internal virtual string[] BatchDropUnreached(long writtenBeside, int size) => [BatchDropUnreachedFtsSql, BatchDropUnreachedEntriesSql];

    /// <summary>
    /// Whether the entry <c>s</c> has the prefix keys of LUI 0.7.0 or an earlier version, which stored U+FFFE and U+FFFF where this one
    /// stores U+FFFD (ADR-0091); the fingerprint of the text does not tell. Two questions. The first reads the two stored letters alone,
    /// and is false for every other entry: whether the folding changes them — not whether they hold the character, because in a
    /// UTF-16 file SQLite 3.53 makes U+FFFD of <c>char(65534)</c>. The second compares with the key the row gives now: a text that is no
    /// valid UTF-8 can give a noncharacter again, and such an entry is in step.
    /// </summary>
    private protected string HasOldPrefixKeys =>
        $"(s.prefix_2 IS NOT {SqlNormalizer.Transliteration("s.prefix_2", germanTransliteration: false)} AND s.prefix_2 IS NOT substr({Prefix}, 1, 2))";

    /// <summary>
    /// A statement of a batch after the drops of the unreached entries (issue #298, ADR-0081): the rows of <c>($from, $to]</c> that the batch
    /// writes — an indexable row without an entry, or whose packed rowid or text fingerprint is another one than its entry holds — go into
    /// a temporary table of the connection, <c>(doc_id, text_hash)</c>. Every other indexable row of the batch is in the index as it is
    /// now, and <see cref="BatchKeepSql"/> only marks its entry. The table is emptied first: it lives on with the connection.
    /// An entry that LUI 0.7.0 wrote with a noncharacter in its prefix keys counts as changed (<see cref="HasOldPrefixKeys"/>).
    /// </summary>
    internal virtual string BatchChangedSql =>
        $"CREATE TEMP TABLE IF NOT EXISTS {ChangedRows} (doc_id INTEGER PRIMARY KEY, text_hash INTEGER NOT NULL); DELETE FROM {ChangedRows}; "
        + $"INSERT INTO {ChangedRows}(doc_id, text_hash) SELECT {_key}, {TextHash.Of(_text)} FROM {ContentTable} h "
        + $"LEFT JOIN {EntryTable} s ON s.doc_id = {_key} WHERE {_key} > $from AND {_key} <= $to AND {Indexable} "
        + $"AND (s.doc_id IS NULL OR s.fts_rowid IS NOT {RowIdValue} OR {HasOldPrefixKeys} OR s.text_hash IS NOT {TextHash.Of(_text)});";

    /// <summary>
    /// The search entries of the rows that <see cref="BatchChangedSql"/> found changed and that have an entry leave the search index. An
    /// entry whose row is not indexable any more stays until the removal at the end: nothing of the previous state goes before the new
    /// one is complete.
    /// </summary>
    internal virtual string BatchDropReplacedSql =>
        $"DELETE FROM {FtsTable} WHERE rowid IN (SELECT s.fts_rowid FROM {ChangedRows} c CROSS JOIN {EntryTable} s ON s.doc_id = c.doc_id);";

    /// <summary>
    /// The entries of the changed rows, added or replaced by key, with the generation <c>$gen</c> of the sync and the fingerprint of their
    /// text.
    /// </summary>
    internal virtual string BatchEntriesSql =>
        $"INSERT INTO {EntryTable}(doc_id, fts_rowid, prefix_1, prefix_2, sync_generation, text_hash) "
        + $"SELECT {_key}, {RowIdValue}, substr({Prefix}, 1, 1), substr({Prefix}, 1, 2), $gen, c.text_hash "
        + $"FROM {ChangedRows} c CROSS JOIN {ContentTable} h ON {_key} = c.doc_id WHERE true "
        + "ON CONFLICT(doc_id) DO UPDATE SET fts_rowid = excluded.fts_rowid, prefix_1 = excluded.prefix_1, prefix_2 = excluded.prefix_2, sync_generation = excluded.sync_generation, "
        + "text_hash = excluded.text_hash;";

    /// <summary>
    /// The entries of the rows of <c>($from, $to]</c> that are in the index as they are now — indexable, and not changed — take the
    /// generation <c>$gen</c> of the sync: the batch reached them, and the removal at the end leaves them. Their search entries stay.
    /// </summary>
    internal virtual string BatchKeepSql =>
        $"UPDATE {EntryTable} SET sync_generation = $gen WHERE doc_id > $from AND doc_id <= $to AND sync_generation <> $gen "
        + $"AND doc_id NOT IN (SELECT doc_id FROM {ChangedRows}) "
        + $"AND EXISTS (SELECT 1 FROM {ContentTable} h WHERE {_key} = {EntryTable}.doc_id AND {Indexable});";

    /// <summary>
    /// The last statement of a batch: the temporary table of <see cref="BatchChangedSql"/> is emptied — it lives on with the connection,
    /// which goes back to the pool.
    /// </summary>
    internal string BatchClearChangedSql => $"DELETE FROM {ChangedRows};";

    /// <summary>
    /// After <see cref="BatchChangedSql"/>: how many rows the batch writes (issue #335). The report counts them, and a sync that wrote and
    /// removed none leaves a built typo dictionary as it is.
    /// </summary>
    internal string BatchChangedCountSql => $"SELECT count(*) FROM {ChangedRows};";

    /// <summary>The rows the last <c>INSERT</c>, <c>UPDATE</c> or <c>DELETE</c> of the connection changed.</summary>
    internal const string ChangesSql = "SELECT changes();";

    /// <summary>The search index, in the order of the rowid, for the entries of the changed rows.</summary>
    internal virtual string BatchSearchSql =>
        $"INSERT INTO {FtsTable}(rowid, {Rules.IndexedColumn}) "
        + $"SELECT s.fts_rowid, {Rules.IndexedValue(_norm)} FROM {ChangedRows} c CROSS JOIN {EntryTable} s ON s.doc_id = c.doc_id "
        + $"CROSS JOIN {ContentTable} h ON {_key} = c.doc_id ORDER BY s.fts_rowid;";

    /// <summary>
    /// Last statement of a batch: the keys of the outbox that the batch brought in step leave it — their rows are current now. A key whose
    /// row is gone, or not indexable, stays for <c>ApplyPending</c>.
    /// </summary>
    internal virtual string BatchForgetPendingSql =>
        $"DELETE FROM {PendingTable} WHERE doc_id > $from AND doc_id <= $to "
        + $"AND doc_id IN (SELECT doc_id FROM {EntryTable} WHERE doc_id > $from AND doc_id <= $to AND sync_generation = $gen);";

    /// <summary>
    /// The entries of an earlier generation, the oldest first, at most <c>$n</c>, <b>except those that a refresh wrote beside this sync</b>
    /// (<c>-$gen</c>, see <see cref="CurrentGeneration"/>): <c>(doc_id, fts_rowid)</c>. The range is <c>(-$gen, $gen)</c> — nothing lies below
    /// <c>-$gen</c> — so the index on <c>sync_generation</c> starts above those entries and a step of the removal does not read them again and again. Generations only grow, and the
    /// lease holds that no other sync runs, so "another generation than the current one" is "an older one" — which the index on
    /// <c>sync_generation</c> reads as a range, where <c>&lt;&gt;</c> would read the whole table for every batch of the removal.
    /// </summary>
    internal string StaleEntriesSql =>
        $"SELECT doc_id, fts_rowid FROM {EntryTable} WHERE sync_generation > -$gen AND sync_generation < $gen ORDER BY sync_generation, doc_id LIMIT $n;";

    /// <summary>Removes the entry of <c>$id</c> and its search entry — one entry of the previous generation.</summary>
    internal string RemoveStaleSql => RemoveSql("$id");

    // ---- the merge in steps (ADR-0077): FTS5 'merge', N pages at a time ---------------------------------------------------------

    /// <summary>
    /// What a step of the merge reports with: SQLite's <c>total_changes()</c>, read before and after <see cref="MergeSql"/> on the
    /// connection of the step. A step that merged something wrote into the shadow tables of FTS5, and the count moves by more than
    /// the one change of the <c>INSERT</c> itself; a step that found nothing left moves it by exactly that one. <c>changes()</c>
    /// says 1 after every step and is not the signal (<c>LinkedMergeStepTests</c>).
    /// </summary>
    internal const string TotalChangesSql = "SELECT total_changes();";

    /// <summary>
    /// The first step of the incremental merge of a search index (issue #298): about <c>$pages</c> pages of FTS5's segments are merged.
    /// The number FTS5 gets is <b>negative</b>: FTS5 puts every segment on one level and into one merge, which <see cref="LevelMergeSql"/>
    /// goes on with until <b>one segment</b> is left, as <c>optimize</c> leaves it. A positive number alone stops when every level holds
    /// fewer than <c>usermerge</c> segments (FTS5's default is 4), and every segment that is left is one more look-up for every query. A
    /// negative number on every step can start the merge over when another writer commits a segment between two steps.
    /// </summary>
    /// <param name="ftsTable">The (quoted) search index.</param>
    /// <returns>The statement, with the parameter <c>$pages</c> (positive).</returns>
    internal static string MergeSql(string ftsTable) => $"INSERT INTO {ftsTable}({ftsTable}, rank) VALUES ('merge', -$pages);";

    /// <summary>
    /// Every later step of the merge (<c>'merge', N</c>): FTS5 goes on with the merge in progress — the one <see cref="MergeSql"/> began —
    /// and merges a level while it holds <c>usermerge</c> segments (2, <see cref="UserMergeSql"/>); a segment that another writer commits
    /// does not start it over (reviews of #315).
    /// </summary>
    /// <param name="ftsTable">The (quoted) search index.</param>
    /// <returns>The statement, with the parameter <c>$pages</c>.</returns>
    internal static string LevelMergeSql(string ftsTable) => $"INSERT INTO {ftsTable}({ftsTable}, rank) VALUES ('merge', $pages);";

    /// <summary>
    /// FTS5's <c>usermerge</c> to 2 (its default is 4): a positive merge step merges any level of two segments or more (issue #298, fourth
    /// review of #315). With 4, a level of two or three segments that another writer committed beside a merge in progress was taken
    /// before that merge, found too small, and the step said nothing was left with the merge unfinished. A setting of the search index,
    /// kept in its <c>_config</c> table; only FTS5's <c>'merge'</c> command reads it, and only the merges of LUI run that command — of a
    /// linked sync, and of an embedded index (ADR-0093).
    /// </summary>
    /// <param name="ftsTable">The (quoted) search index.</param>
    /// <returns>The statement.</returns>
    internal static string UserMergeSql(string ftsTable) => $"INSERT INTO {ftsTable}({ftsTable}, rank) VALUES ('usermerge', 2);";

    // ---- the check (ADR-0016, ADR-0016, ADR-0046): the entries against the table -------------------------------------

    /// <summary>The rows of the table the index should hold and does not: their count, or their first <c>$n</c> keys.</summary>
    internal virtual string MissingSql(bool count) =>
        $"SELECT {(count ? "count(*)" : _key)} FROM {ContentTable} h WHERE {Indexable} "
        + $"AND NOT EXISTS (SELECT 1 FROM {EntryTable} s WHERE s.doc_id = {_key}){(count ? ";" : $" ORDER BY {_key} LIMIT $n;")}";

    /// <summary>The entries whose row is gone or would not be indexed any more.</summary>
    internal virtual string ExtraSql(bool count) =>
        $"SELECT {(count ? "count(*)" : "s.doc_id")} FROM {EntryTable} s WHERE NOT EXISTS "
        + $"(SELECT 1 FROM {ContentTable} h WHERE {_key} = s.doc_id AND {Indexable}){(count ? ";" : " ORDER BY s.doc_id LIMIT $n;")}";

    /// <summary>
    /// The entries that have no entry in the search index (issue #480): the search does not find them, and nothing else
    /// of the check sees it. The search index keeps a row per document, so this is a look-up by row id for every entry —
    /// the table of the application is not read, and no text is split into words.
    /// </summary>
    internal string UnsearchableSql(bool count) =>
        $"SELECT {(count ? "count(*)" : $"s.{EntryKeyColumn}")} FROM {EntryTable} s WHERE NOT EXISTS "
        + $"(SELECT 1 FROM {FtsTable} f WHERE f.rowid = s.fts_rowid){(count ? ";" : $" ORDER BY s.{EntryKeyColumn} LIMIT $n;")}";

    /// <summary>The column of the table of the entries that holds the key of the row.</summary>
    private protected virtual string EntryKeyColumn => "doc_id";

    /// <summary>
    /// The entries whose row has another weight, priority or beginning now: the stored rowid and prefix keys against the
    /// ones the row gives. A change of the text behind its first two letters is not seen here — a query never shows such
    /// a text (it is checked against the row), and <c>Sync()</c> repairs it.
    /// </summary>
    internal virtual string DifferentSql(bool count)
    {
        var prefix = $"lower({Rules.PrefixValue(_norm)})";
        return
            $"SELECT {(count ? "count(*)" : "s.doc_id")} FROM {EntryTable} s JOIN {ContentTable} h ON {_key} = s.doc_id "
            + $"WHERE {Indexable} AND (s.fts_rowid IS NOT {RowIdValue} OR s.prefix_1 IS NOT substr({prefix}, 1, 1) "
            + $"OR s.prefix_2 IS NOT substr({prefix}, 1, 2)){(count ? ";" : " ORDER BY s.doc_id LIMIT $n;")}";
    }

    internal override string PrefixSql(int length) =>
        $"SELECT s.fts_rowid, {_text} FROM {EntryTable} s JOIN {ContentTable} h ON {_key} = s.doc_id "
        + $"WHERE s.prefix_{length} = $q ORDER BY s.fts_rowid LIMIT $n;";

    internal override string HitsSql(string parameters, IReadOnlyList<string> payloadColumns) =>
        $"SELECT {_key}, {_key}{string.Concat(payloadColumns.Select(column => $", h.{Identifier.Quote(column)}"))} "
        + $"FROM {ContentTable} h WHERE {_key} IN ({parameters});";

    /// <summary>
    /// The columns of the payload, as the definition holds them — the columns the mapping of the application reads
    /// (ADR-0033).
    /// </summary>
    internal IReadOnlyList<string> PayloadColumns => _payloadColumns;

    internal override IReadOnlyList<string> CreateStatements() =>
    [
        $"""
        CREATE TABLE {EntryTable} (
            doc_id          INTEGER PRIMARY KEY CHECK (doc_id BETWEEN 0 AND {RowId.MaxDocId}),
            fts_rowid       INTEGER NOT NULL,
            prefix_1        TEXT    NOT NULL,
            prefix_2        TEXT    NOT NULL,
            sync_generation INTEGER NOT NULL,
            text_hash       INTEGER NOT NULL
        );
        """,
        $"CREATE INDEX {EntryTable}_prefix_1 ON {EntryTable}(prefix_1, fts_rowid);",
        $"CREATE INDEX {EntryTable}_prefix_2 ON {EntryTable}(prefix_2, fts_rowid);",
        $"CREATE INDEX {EntryTable}_sync_generation ON {EntryTable}(sync_generation);",
        $"CREATE TABLE {PendingTable} (doc_id INTEGER PRIMARY KEY);",
        $"""
        CREATE VIRTUAL TABLE {FtsTable} USING fts5(
            {Rules.IndexedColumn},
            content = '', contentless_delete = 1,
            tokenize = 'trigram remove_diacritics 1');
        """,
    ];

    /// <summary>Removes the entry of <paramref name="id"/> (an SQL expression) from the index, if it is there.</summary>
    internal string RemoveSql(string id) =>
        $"DELETE FROM {FtsTable} WHERE rowid = (SELECT fts_rowid FROM {EntryTable} WHERE doc_id = {id}); "
        + $"DELETE FROM {EntryTable} WHERE doc_id = {id};";

    /// <summary>
    /// Brings the entry of <paramref name="id"/> (an SQL expression) in step with its row: removes it, and indexes the
    /// row again if it is there and has a text — with the fingerprint <c>$hash</c> of its text, which the caller computed from the bytes
    /// <see cref="ReadRowSql"/> read in the same transaction (<see cref="TextHash.Compute"/>).
    /// </summary>
    internal virtual string RefreshSql(string id) => RemoveSql(id) + " " + Insert($"{_key} = {id}", $"s.doc_id = {id}");

    /// <summary>
    /// The three triggers that note the changed rows of the table in the outbox — for the application's own
    /// migration, or for <c>CreateTriggers()</c>. LUI creates them only when it is asked to (ADR-0015). They are plain
    /// SQL: any SQLite writes the table with them, and the index itself is written by <c>ApplyPending()</c> on LUI's
    /// checked connection.
    /// </summary>
    internal string TriggerScript() =>
        string.Join(Environment.NewLine, TriggerStatements().Select(trigger => trigger.Sql + ";"));

    /// <summary>The three triggers, each with its name and its <c>CREATE TRIGGER</c> statement as SQLite stores it.</summary>
    internal IReadOnlyList<(string Name, string Sql)> TriggerStatements()
    {
        var table = ContentTable;
        var key = Identifier.Quote(Link.Key);
        string[] watched = [Link.Key, Link.Text, .. new[] { Link.Weight, Link.Priority }.OfType<string>()];
        var columns = string.Join(", ", watched.Distinct(StringComparer.OrdinalIgnoreCase).Select(Identifier.Quote));
        var inserted = Trigger(IndexName, "after_insert");
        var updated = Trigger(IndexName, "after_update");
        var deleted = Trigger(IndexName, "after_delete");

        return
        [
            (inserted, $"CREATE TRIGGER {inserted} AFTER INSERT ON {table} BEGIN {Note($"new.{key}")} END"),
            (updated, $"CREATE TRIGGER {updated} AFTER UPDATE OF {columns} ON {table} BEGIN {Note($"old.{key}")} {Note($"new.{key}")} END"),
            (deleted, $"CREATE TRIGGER {deleted} AFTER DELETE ON {table} BEGIN {Note($"old.{key}")} END"),
        ];
    }

    /// <summary>
    /// The triggers of the index as SQLite stores them: <c>(name, sql)</c> — by their exact names, so that the triggers
    /// of an index <c>tags_all</c> are not taken for those of <c>tags</c>.
    /// </summary>
    internal string StoredTriggersSql =>
        TriggerCountSql(IndexName).Replace("SELECT count(*)", "SELECT name, sql", StringComparison.Ordinal);

    /// <summary>How many of the three triggers of an index are on its table.</summary>
    internal static string TriggerCountSql(string indexName) =>
        $"SELECT count(*) FROM sqlite_master WHERE type = 'trigger' AND name IN "
        + $"('{Trigger(indexName, "after_insert")}', '{Trigger(indexName, "after_update")}', '{Trigger(indexName, "after_delete")}');";

    /// <summary>Removes the triggers of <see cref="TriggerScript"/>, if they are there.</summary>
    internal static string DropTriggersSql(string indexName) =>
        $"DROP TRIGGER IF EXISTS {Trigger(indexName, "after_insert")}; DROP TRIGGER IF EXISTS {Trigger(indexName, "after_update")}; "
        + $"DROP TRIGGER IF EXISTS {Trigger(indexName, "after_delete")};";

    /// <summary>
    /// The statements that remove a <c>Linked</c> index: its tables, and the triggers, if the application had LUI create
    /// them. The application's table itself is not touched.
    /// </summary>
    internal static IReadOnlyList<string> Drop(string indexName) =>
    [
        DropTriggersSql(indexName),
        $"DROP TABLE IF EXISTS {Pending(indexName)};",
        $"DROP TABLE IF EXISTS {Fts(indexName)};",
        $"DROP TABLE IF EXISTS {Entries(indexName)};",
    ];

    private static string Entries(string indexName) => $"lui_{indexName}_entries";

    private static string Pending(string indexName) => $"lui_{indexName}_pending";

    /// <summary>What a trigger does: it notes the key in the outbox — nothing else, no FTS, no normalisation.</summary>
    private protected virtual string Note(string id) => $"INSERT OR IGNORE INTO {PendingTable}(doc_id) VALUES ({id});";

    private static string Fts(string indexName) => $"lui_{indexName}_fts";

    private static string Trigger(string indexName, string kind) => $"lui_{indexName}_{kind}";

    /// <summary>A row has a text the index can hold.</summary>
    private protected string HasText => $"{_text} IS NOT NULL AND {_text} <> ''";

    /// <summary>A key that can be a document id of the index: 0 … <see cref="MaxKey"/>. A row with another key is not indexed.</summary>
    private string KeyInRange => $"{_key} BETWEEN 0 AND {MaxKey.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    /// <summary>
    /// A row is indexed when it has a text and a key in range — a row that is neither is left out, never refused: a
    /// refusal in a trigger would roll back the application's own write, and in a sync the whole index (review of
    /// pull request 16, M2). <see cref="BatchRowsSql"/> counts what was left out.
    /// </summary>
    private protected virtual string Indexable => $"{HasText} AND {KeyInRange}";

    /// <summary>
    /// The generation a single row is written with: <b>minus</b> the one the last sync took (<c>lui_meta.sync_generation</c>, ADR-0077). The
    /// minus says "written by a refresh beside the sync of that generation". The removal at the end of the sync leaves such an entry — a
    /// refresh in a range that is done must survive it — but the sync does not count it as <i>reached</i>: a batch that finds its row gone,
    /// or without a text, removes it, and no outbox key is forgotten for it (<see cref="BatchDropUnreachedFtsSql"/>). A sync that comes later
    /// takes the next generation, and an entry of this kind is an old one then.
    /// </summary>
    private protected string CurrentGeneration => $"-(SELECT sync_generation FROM lui_meta WHERE index_name = '{IndexName}')";

    /// <summary>The packed rowid of a row (ADR-0006) — the same expression as the generated column of <c>Embedded</c>.</summary>
    private string RowIdValue => $"({_priority} << 61) | (({RowId.MaxWeight} - {_weight}) << 32) | {_key}";

    /// <summary>The lower-case search form the prefix keys are taken from.</summary>
    private protected string Prefix => $"lower({Rules.PrefixValue(_norm)})";

    /// <summary>The temporary table of a batch: the rows it writes (<see cref="BatchChangedSql"/>).</summary>
    private protected virtual string ChangedRows => "temp.lui_changed_rows";

    /// <summary>The two inserts that index the rows of a condition: the entry with its keys, then the search form.</summary>
    private string Insert(string rows, string entries)
    {
        return
            $"INSERT INTO {EntryTable}(doc_id, fts_rowid, prefix_1, prefix_2, sync_generation, text_hash) "
            + $"SELECT {_key}, {RowIdValue}, "
            + $"substr({Prefix}, 1, 1), substr({Prefix}, 1, 2), {CurrentGeneration}, $hash "
            + $"FROM {ContentTable} h WHERE {rows} AND {Indexable}; "
            + $"INSERT INTO {FtsTable}(rowid, {Rules.IndexedColumn}) "
            + $"SELECT s.fts_rowid, {Rules.IndexedValue(_norm)} FROM {EntryTable} s JOIN {ContentTable} h ON {_key} = s.doc_id "
            + $"WHERE {entries} ORDER BY s.fts_rowid;";
    }
}
