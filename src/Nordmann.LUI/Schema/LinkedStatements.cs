namespace Nordmann.LUI.Schema;

/// <summary>
/// The directory of the statements of a linked index (issue #348): every statement the index runs, complete, under its
/// name, built once when the source is built. The code that runs a statement takes it from here; none is put together
/// where it is used.
/// <para>
/// One directory serves both kinds of key (ADR-0080). A statement that is alike for both stands once, over the parts of
/// <see cref="LinkedParts"/>. A statement that differs stands with both forms side by side — so the difference between the two kinds is read here and in <see cref="LinkedParts"/>, and nowhere else.
/// </para>
/// </summary>
/// <param name="p">The parts the statements are made of.</param>
internal sealed class LinkedStatements(LinkedParts p) : SourceStatements(p.Fts)
{
    // ---- the tables ---------------------------------------------------------------------------------------------------

    internal override IReadOnlyList<string> Create { get; } =
        [
        p.TextKeys
            ? $"""
              CREATE TABLE {p.Entries} (
                  doc_id          INTEGER PRIMARY KEY CHECK (doc_id BETWEEN 0 AND {RowId.MaxDocId}),
                  key             TEXT    NOT NULL UNIQUE CHECK (typeof(key) = 'text' AND key <> ''),
                  sort_rank       INTEGER NOT NULL,
                  fts_rowid       INTEGER GENERATED ALWAYS AS (sort_rank | doc_id) STORED,
                  prefix_1        TEXT    NOT NULL,
                  prefix_2        TEXT    NOT NULL,
                  sync_generation INTEGER NOT NULL,
                  text_hash       INTEGER NOT NULL
              );
              """
            : $"""
              CREATE TABLE {p.Entries} (
                  doc_id          INTEGER PRIMARY KEY CHECK (doc_id BETWEEN 0 AND {RowId.MaxDocId}),
                  fts_rowid       INTEGER NOT NULL,
                  prefix_1        TEXT    NOT NULL,
                  prefix_2        TEXT    NOT NULL,
                  sync_generation INTEGER NOT NULL,
                  text_hash       INTEGER NOT NULL
              );
              """,
        $"CREATE INDEX {p.Entries}_prefix_1 ON {p.Entries}(prefix_1, fts_rowid);",
        $"CREATE INDEX {p.Entries}_prefix_2 ON {p.Entries}(prefix_2, fts_rowid);",
        $"CREATE INDEX {p.Entries}_sync_generation ON {p.Entries}(sync_generation);",
        p.TextKeys
            ? $"CREATE TABLE {p.Pending} (key TEXT PRIMARY KEY) WITHOUT ROWID;"
            : $"CREATE TABLE {p.Pending} (doc_id INTEGER PRIMARY KEY);",
        $"""
        CREATE VIRTUAL TABLE {p.Fts} USING fts5(
            {p.IndexedColumn},
            content = '', contentless_delete = 1,
            tokenize = 'trigram remove_diacritics 1');
        """,
    ];

    // ---- the read path ------------------------------------------------------------------------------------------------

    /// <inheritdoc/>
    internal override string Candidate { get; } =
        $"SELECT f.rowid, {p.Text} FROM {p.Fts} f "
    + (p.TextKeys
        ? $"JOIN {p.Entries} s ON s.doc_id = (f.rowid & {RowId.MaxDocId}) JOIN {p.Content} h ON {p.Key} = s.key "
        : $"JOIN {p.Content} h ON {p.Key} = (f.rowid & {RowId.MaxDocId}) ")
    + $"WHERE {p.Fts} MATCH $expr ORDER BY f.rowid LIMIT $n;";

    /// <inheritdoc/>
    internal override string Count { get; } = $"SELECT count(*) FROM {p.Entries};";

    /// <inheritdoc/>
    internal override string Texts { get; } =
        $"SELECT {p.Text}, {p.Weight} FROM {p.Entries} s JOIN {p.Content} h ON {p.Key} = s.{p.EntryKey};";

    /// <inheritdoc/>
    internal override string Prefix1 { get; } = PrefixOf(p, 1);

    /// <inheritdoc/>
    internal override string Prefix2 { get; } = PrefixOf(p, 2);

    /// <inheritdoc/>
    internal override string Hits(string parameters, IReadOnlyList<string> payloadColumns)
    {
        var columns = string.Concat(payloadColumns.Select(column => $", h.{Identifier.Quote(column)}"));
        return p.TextKeys
            ? $"SELECT s.doc_id, {p.Key}{columns} FROM {p.Entries} s JOIN {p.Content} h ON {p.Key} = s.key WHERE s.doc_id IN ({parameters});"
            : $"SELECT {p.Key}, {p.Key}{columns} FROM {p.Content} h WHERE {p.Key} IN ({parameters});";
    }

    /// <summary>
    /// The bytes of the text of one row, if it would be indexed, and its weight: <c>(bytes, weight)</c> for <c>$id</c>. The text is read once
    /// (issue #336): the fingerprint is taken from the bytes, the string for the typo dictionary is decoded from them.
    /// </summary>
    internal string ReadRow { get; } =
        $"SELECT CAST({p.Text} AS BLOB), {p.Weight} FROM {p.Content} h WHERE {p.Key} = $id AND {p.Indexable};";

    /// <inheritdoc/>
    internal override string IntegrityCheck { get; } = $"INSERT INTO {p.Fts}({p.Fts}) VALUES ('integrity-check');";

    // ---- the outbox ---------------------------------------------------------------------------------------------------

    /// <summary>The next keys of the outbox, the smallest first, at most <c>$n</c>.</summary>
    internal string PendingBatch { get; } = $"SELECT {p.EntryKey} FROM {p.Pending} ORDER BY {p.EntryKey} LIMIT $n;";

    /// <summary>
    /// Takes the keys that <see cref="PendingBatch"/> just read out of the outbox in one statement, or <see langword="null"/> when the
    /// keys are forgotten one by one (whole numbers: every key that is read can be bound again). With text keys the batch
    /// leaves the outbox <b>as it is stored</b>, not key by key: a text whose bytes are no valid UTF-8 comes back from the reader
    /// changed, a statement that binds it again finds nothing, and its note would stay in the outbox for ever (review of pull
    /// request 309).
    /// </summary>
    internal string? ForgetPendingBatch { get; } =
        p.TextKeys ? $"DELETE FROM {p.Pending} WHERE key IN (SELECT key FROM {p.Pending} ORDER BY key LIMIT $n);" : null;

    /// <summary>Takes <c>$id</c> out of the outbox: its entry is in step with its row.</summary>
    internal string ForgetPending { get; } = $"DELETE FROM {p.Pending} WHERE {p.EntryKey} = $id;";

    /// <summary>The number of keys in the outbox.</summary>
    internal string PendingCount { get; } = $"SELECT count(*) FROM {p.Pending};";

    /// <summary>
    /// The rows that have a text and no key the index can hold, where the batches of a sync do not read them — counted once per sync into
    /// <c>KeyOutOfRange</c>. <see langword="null"/> when the batches count every such row themselves (whole-number keys).
    /// With text keys these are the rows whose key is <c>NULL</c>, the empty text, or a blob. The empty text and the blobs are seeks
    /// in the index of the primary key; the <c>NULL</c> is one too with a rowid, and without one SQLite knows that the key cannot be
    /// <c>NULL</c> and skips that part. Below 2 ms at a million rows, with and without a rowid (#267). The ranges of the batches begin
    /// after the empty text and take texts only, so no row is counted twice.
    /// </summary>
    internal string? RowsWithoutAKey { get; } =
        p.TextKeys
        ? $"SELECT (SELECT count(*) FROM {p.Content} h WHERE {p.Key} IS NULL AND {p.HasText}) "
          + $"+ (SELECT count(*) FROM {p.Content} h WHERE {p.Key} = '' AND {p.HasText}) "
          + $"+ (SELECT count(*) FROM {p.Content} h WHERE {p.Key} >= x'' AND {p.HasText});"
        : null;

    // ---- the sync in batches (ADR-0077) -------------------------------------------------------------------------------

    /// <summary>
    /// The keys that end the next batch of a sync and begin the one after it: the <c>$size</c>-th key after <c>$from</c> and the one that
    /// follows it — none, when the batch is the last one, and one, when the batch is exactly the rest of the table.
    /// </summary>
    internal string ChunkEnd { get; } =
        $"SELECT {p.Key} FROM {p.Content} h WHERE {p.RowsFrom} ORDER BY {p.Key} LIMIT 2 OFFSET $size - 1;";

    /// <summary>
    /// What the rows of the batch <c>($from, $to]</c> are: <c>(rows read, rows without a text, rows with a text and a key out of range)</c>.
    /// The rows that are left out are counted where they are read — the batches add up to what the table has, without a second pass over it.
    /// With text keys the third number is 0: a batch reads rows that have a key only, and the rows without one are counted by
    /// <see cref="RowsWithoutAKey"/>.
    /// </summary>
    internal string BatchRows { get; } =
        $"SELECT count(*), coalesce(sum(CASE WHEN NOT ({p.HasText}) THEN 1 ELSE 0 END), 0), "
    + (p.TextKeys ? "0" : $"coalesce(sum(CASE WHEN ({p.HasText}) AND NOT ({p.KeyInRange}) THEN 1 ELSE 0 END), 0)")
    + $" FROM {p.Content} h WHERE {p.RowsFrom} AND {p.Key} <= $to;";

    /// <summary>
    /// A statement of a batch, before the others: the search entries of the keys of <c>($from, $to]</c> that a refresh wrote beside this sync
    /// (<c>sync_generation = -$gen</c>) and whose row is gone, or has no text, or a key out of range now. The batch would not take such a row, and the
    /// removal at the end leaves the entry — so the batch removes it, as the refresh would have, had it run now. Entries that exist from
    /// the previous state are the removal's, not the batch's.
    /// </summary>
    internal string BatchDropUnreachedFts { get; } =
        $"DELETE FROM {p.Fts} WHERE rowid IN (SELECT s.fts_rowid FROM {p.Entries} s WHERE {LinkedParts.OfTheBatch($"s.{p.EntryKey}")} AND s.sync_generation = -$gen "
    + $"AND NOT EXISTS (SELECT 1 FROM {p.Content} h WHERE {p.Key} = s.{p.EntryKey} AND {p.Indexable}));";

    /// <summary>The entries themselves, after <see cref="BatchDropUnreachedFts"/>.</summary>
    internal string BatchDropUnreachedEntries { get; } =
        $"DELETE FROM {p.Entries} WHERE {LinkedParts.OfTheBatch(p.EntryKey)} AND sync_generation = -$gen "
    + $"AND NOT EXISTS (SELECT 1 FROM {p.Content} h WHERE {p.Key} = {p.Entries}.{p.EntryKey} AND {p.Indexable});";

    /// <summary>
    /// <see cref="BatchDropUnreachedFts"/> with another plan: the entries of the range of the batch, read by the index on their key
    /// (the <c>+</c> keeps SQLite from the index on the generation). What it removes is the same.
    /// </summary>
    internal string? BatchDropUnreachedFtsByKey { get; } =
        p.TextKeys
        ? $"DELETE FROM {p.Fts} WHERE rowid IN (SELECT s.fts_rowid FROM {p.Entries} s WHERE {LinkedParts.OfTheBatch("s.key")} AND +s.sync_generation = -$gen "
          + $"AND NOT EXISTS (SELECT 1 FROM {p.Content} h WHERE {p.Key} = s.key AND {p.Indexable}));"
        : null;

    /// <summary><see cref="BatchDropUnreachedEntries"/> with the plan of <see cref="BatchDropUnreachedFtsByKey"/>.</summary>
    internal string? BatchDropUnreachedEntriesByKey { get; } =
        p.TextKeys
        ? $"DELETE FROM {p.Entries} WHERE {LinkedParts.OfTheBatch("key")} AND +sync_generation = -$gen "
          + $"AND NOT EXISTS (SELECT 1 FROM {p.Content} h WHERE {p.Key} = {p.Entries}.key AND {p.Indexable});"
        : null;

    /// <summary>
    /// A statement that counts the entries written beside the sync (<c>$gen</c>, up to <c>$size</c>), for a source whose batch chooses
    /// its statements by that number (<see cref="BatchDropUnreached"/>); <see langword="null"/> for a source that does not.
    /// </summary>
    internal string? WrittenBesideTheSync { get; } =
        p.TextKeys ? $"SELECT count(*) FROM (SELECT 1 FROM {p.Entries} WHERE sync_generation = -$gen LIMIT $size);" : null;

    /// <summary>
    /// The statements with which a batch of <paramref name="size"/> rows drops what a refresh wrote beside the sync: the search entries
    /// first, then the entries. With whole-number keys the index on the generation ends with the key, and the two statements read the
    /// range of the batch only: they run in every batch.
    /// <para>
    /// With text keys the index on the generation holds LUI's number of an entry and not its key. The statements that go through it
    /// read every entry written beside the sync, in every batch: little beside a few refreshes, and seconds of every sync beside
    /// very many (issue #430). The statements that go through the index on the key read every entry of the range of the batch, which
    /// is as much whether one was refreshed or not. A batch runs the pair that reads fewer entries — and neither when no entry was
    /// written beside the sync (<paramref name="writtenBeside"/>, <see cref="WrittenBesideTheSync"/>), which is most syncs.
    /// </para>
    /// </summary>
    internal string[] BatchDropUnreached(long writtenBeside, int size) =>
        !p.TextKeys ? [BatchDropUnreachedFts, BatchDropUnreachedEntries]
        : writtenBeside == 0 ? []
        : writtenBeside < size ? [BatchDropUnreachedFts, BatchDropUnreachedEntries]
        : [BatchDropUnreachedFtsByKey!, BatchDropUnreachedEntriesByKey!];

    /// <summary>
    /// A statement of a batch after the drops of the unreached entries (issue #298, ADR-0081): the rows of <c>($from, $to]</c> that the batch
    /// writes — an indexable row without an entry, or whose packed rowid or text fingerprint is another one than its entry holds — go into
    /// a temporary table of the connection, <c>(doc_id, text_hash)</c> — with text keys <c>(key, text_hash)</c>. Every other indexable row of the batch is in the index as it is
    /// now, and <see cref="BatchKeep"/> only marks its entry. The table is emptied first: it lives on with the connection.
    /// An entry that LUI 0.7.0 wrote with a noncharacter in its prefix keys counts as changed (<see cref="LinkedParts.HasOldPrefixKeys"/>).
    /// </summary>
    internal string BatchChanged { get; } =
        $"CREATE TEMP TABLE IF NOT EXISTS {p.Changed} "
    + (p.TextKeys ? "(key TEXT PRIMARY KEY, text_hash INTEGER NOT NULL) WITHOUT ROWID; " : "(doc_id INTEGER PRIMARY KEY, text_hash INTEGER NOT NULL); ")
    + $"DELETE FROM {p.Changed}; "
    + $"INSERT INTO {p.Changed}({p.EntryKey}, text_hash) SELECT {p.Key}, {p.TextHash} FROM {p.Content} h "
    + $"LEFT JOIN {p.Entries} s ON s.{p.EntryKey} = {p.Key} WHERE {p.RowsFrom} AND {p.Key} <= $to AND {p.Indexable} "
    + $"AND (s.{p.EntryKey} IS NULL OR {p.RankChanged} OR {p.HasOldPrefixKeys} OR s.text_hash IS NOT {p.TextHash});";

    /// <summary>
    /// The search entries of the rows that <see cref="BatchChanged"/> found changed and that have an entry leave the search index. An
    /// entry whose row is not indexable any more stays until the removal at the end: nothing of the previous state goes before the new
    /// one is complete.
    /// </summary>
    internal string BatchDropReplaced { get; } =
        $"DELETE FROM {p.Fts} WHERE rowid IN (SELECT s.fts_rowid FROM {p.Changed} c CROSS JOIN {p.Entries} s ON s.{p.EntryKey} = c.{p.EntryKey});";

    /// <summary>
    /// The entries of the changed rows, added or replaced by key, with the generation <c>$gen</c> of the sync and the fingerprint of their
    /// text. With text keys an entry that exists keeps its document id, and its packed rowid follows its new rank.
    /// </summary>
    internal string BatchEntries { get; } =
        $"INSERT INTO {p.Entries}({p.EntryKey}, {p.RankColumn}, prefix_1, prefix_2, sync_generation, text_hash) "
    + $"SELECT {p.Key}, {p.RankValue}, substr({p.Prefix}, 1, 1), substr({p.Prefix}, 1, 2), $gen, c.text_hash "
    + $"FROM {p.Changed} c CROSS JOIN {p.Content} h ON {p.Key} = c.{p.EntryKey} WHERE true {(p.TextKeys ? "ORDER BY c.key " : string.Empty)}"
    + $"ON CONFLICT({p.EntryKey}) DO UPDATE SET {p.RankColumn} = excluded.{p.RankColumn}, prefix_1 = excluded.prefix_1, prefix_2 = excluded.prefix_2, "
    + "sync_generation = excluded.sync_generation, text_hash = excluded.text_hash;";

    /// <summary>
    /// The entries of the rows of <c>($from, $to]</c> that are in the index as they are now — indexable, and not changed — take the
    /// generation <c>$gen</c> of the sync: the batch reached them, and the removal at the end leaves them. Their search entries stay.
    /// </summary>
    internal string BatchKeep { get; } =
        $"UPDATE {p.Entries} SET sync_generation = $gen WHERE {LinkedParts.OfTheBatch(p.EntryKey)} AND sync_generation <> $gen "
    + $"AND {p.EntryKey} NOT IN (SELECT {p.EntryKey} FROM {p.Changed}) "
    + $"AND EXISTS (SELECT 1 FROM {p.Content} h WHERE {p.Key} = {p.Entries}.{p.EntryKey} AND {p.Indexable});";

    /// <summary>
    /// The last statement of a batch: the temporary table of <see cref="BatchChanged"/> is emptied — it lives on with the connection,
    /// which goes back to the pool.
    /// </summary>
    internal string BatchClearChanged { get; } = $"DELETE FROM {p.Changed};";

    /// <summary>
    /// After <see cref="BatchChanged"/>: how many rows the batch writes (issue #335). The report counts them, and a sync that wrote and
    /// removed none leaves a built typo dictionary as it is.
    /// </summary>
    internal string BatchChangedCount { get; } = $"SELECT count(*) FROM {p.Changed};";

    /// <summary>The search index, in the order of the rowid, for the entries of the changed rows.</summary>
    internal string BatchSearch { get; } =
        $"INSERT INTO {p.Fts}(rowid, {p.IndexedColumn}) "
    + $"SELECT s.fts_rowid, {p.IndexedValue} FROM {p.Changed} c CROSS JOIN {p.Entries} s ON s.{p.EntryKey} = c.{p.EntryKey} "
    + $"CROSS JOIN {p.Content} h ON {p.Key} = c.{p.EntryKey} ORDER BY s.fts_rowid;";

    /// <summary>
    /// Last statement of a batch: the keys of the outbox that the batch brought in step leave it — their rows are current now. A key whose
    /// row is gone, or not indexable, stays for <c>ApplyPending</c>.
    /// <para>
    /// With text keys the statement starts from the outbox and looks each of its keys up in the table of the entries by the key,
    /// which is unique there; the generation is checked on that one row (the <c>+</c> keeps SQLite from the index on the generation).
    /// The index on the generation holds LUI's number of an entry and not its key: a statement that went through it read every entry
    /// that the sync had reached so far, in every batch (issue #321).
    /// </para>
    /// </summary>
    internal string BatchForgetPending { get; } =
        p.TextKeys
        ? $"DELETE FROM {p.Pending} WHERE {LinkedParts.OfTheBatch("key")} "
          + $"AND EXISTS (SELECT 1 FROM {p.Entries} s WHERE s.key = {p.Pending}.key AND +s.sync_generation = $gen);"
        : $"DELETE FROM {p.Pending} WHERE {LinkedParts.OfTheBatch("doc_id")} "
          + $"AND doc_id IN (SELECT doc_id FROM {p.Entries} WHERE {LinkedParts.OfTheBatch("doc_id")} AND sync_generation = $gen);";

    /// <summary>
    /// The entries of an earlier generation, the oldest first, at most <c>$n</c>, <b>except those that a refresh wrote beside this sync</b>
    /// (<c>-$gen</c>, see <see cref="LinkedParts.CurrentGeneration"/>): <c>(doc_id, fts_rowid)</c>. The range is <c>(-$gen, $gen)</c> — nothing lies below
    /// <c>-$gen</c> — so the index on <c>sync_generation</c> starts above those entries and a step of the removal does not read them again and again. Generations only grow, and the
    /// lease holds that no other sync runs, so "another generation than the current one" is "an older one" — which the index on
    /// <c>sync_generation</c> reads as a range, where <c>&lt;&gt;</c> would read the whole table for every batch of the removal.
    /// </summary>
    internal string StaleEntries { get; } =
        $"SELECT doc_id, fts_rowid FROM {p.Entries} WHERE sync_generation > -$gen AND sync_generation < $gen ORDER BY sync_generation, doc_id LIMIT $n;";

    /// <summary>Removes the entry of <c>$id</c> and its search entry — one entry of the previous generation.</summary>
    internal string RemoveStale { get; } = RemoveOf(p);

    // ---- the check (ADR-0016, ADR-0046): the entries against the table and against the search index -------------------

    /// <summary>How many rows of the table the index should hold and does not.</summary>
    internal string MissingCount { get; } = MissingOf(p, count: true);

    /// <summary>How many entries have a row that is gone or would not be indexed any more.</summary>
    internal string ExtraCount { get; } = ExtraOf(p, count: true);

    /// <summary>
    /// How many entries have a row with another weight, priority or beginning now: the stored rowid and prefix keys against the
    /// ones the row gives. A change of the text behind its first two letters is not seen here — a query never shows such
    /// a text (it is checked against the row), and <c>Sync()</c> repairs it.
    /// </summary>
    internal string DifferentCount { get; } = DifferentOf(p, count: true);

    /// <summary>
    /// How many entries have no row in the search index (issue #480): the search does not find them, and nothing else
    /// of the check sees it. The search index keeps a row per document, so this is a look-up by row id for every entry —
    /// the table of the application is not read, and no text is split into words.
    /// </summary>
    internal string UnsearchableCount { get; } = UnsearchableOf(p, count: true);

    /// <summary>The first <c>$n</c> keys of the rows <see cref="MissingCount"/> counts.</summary>
    internal string MissingKeys { get; } = MissingOf(p, count: false);

    /// <summary>The first <c>$n</c> keys of the entries <see cref="ExtraCount"/> counts.</summary>
    internal string ExtraKeys { get; } = ExtraOf(p, count: false);

    /// <summary>The first <c>$n</c> keys of the entries <see cref="DifferentCount"/> counts.</summary>
    internal string DifferentKeys { get; } = DifferentOf(p, count: false);

    /// <summary>The first <c>$n</c> keys of the entries <see cref="UnsearchableCount"/> counts.</summary>
    internal string UnsearchableKeys { get; } = UnsearchableOf(p, count: false);

    // ---- one row ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Brings the entry of the key <c>$id</c> in step with its row: removes it, and indexes the
    /// row again if it is there and has a text — with the fingerprint <c>$hash</c> of its text, which the caller computed from the bytes
    /// <see cref="ReadRow"/> read in the same transaction (<see cref="TextHash.Compute"/>).
    /// <para>
    /// With text keys the search entry goes; the entry itself goes only when its row is gone or not indexable any more — otherwise it
    /// is updated in place and <b>keeps its document id</b> (a remove and an insert would take the next free one with every refresh,
    /// and the ids of an index are 2³²).
    /// </para>
    /// </summary>
    internal string Refresh { get; } =
        p.TextKeys
        ? $"DELETE FROM {p.Fts} WHERE rowid = (SELECT fts_rowid FROM {p.Entries} WHERE key = $id); "
          + $"DELETE FROM {p.Entries} WHERE key = $id AND NOT EXISTS (SELECT 1 FROM {p.Content} h WHERE {p.Key} = $id AND {p.Indexable}); "
          + $"INSERT INTO {p.Entries}(key, sort_rank, prefix_1, prefix_2, sync_generation, text_hash) "
          + $"SELECT {p.Key}, {p.RankValue}, substr({p.Prefix}, 1, 1), substr({p.Prefix}, 1, 2), {p.CurrentGeneration}, $hash "
          + $"FROM {p.Content} h WHERE {p.Key} = $id AND {p.Indexable} "
          + "ON CONFLICT(key) DO UPDATE SET sort_rank = excluded.sort_rank, prefix_1 = excluded.prefix_1, prefix_2 = excluded.prefix_2, sync_generation = excluded.sync_generation, "
          + "text_hash = excluded.text_hash; "
          + $"INSERT INTO {p.Fts}(rowid, {p.IndexedColumn}) "
          + $"SELECT s.fts_rowid, {p.IndexedValue} FROM {p.Entries} s JOIN {p.Content} h ON {p.Key} = s.key "
          + "WHERE s.key = $id ORDER BY s.fts_rowid;"
        : RemoveOf(p) + " "
          + $"INSERT INTO {p.Entries}(doc_id, fts_rowid, prefix_1, prefix_2, sync_generation, text_hash) "
          + $"SELECT {p.Key}, {p.RankValue}, "
          + $"substr({p.Prefix}, 1, 1), substr({p.Prefix}, 1, 2), {p.CurrentGeneration}, $hash "
          + $"FROM {p.Content} h WHERE {p.Key} = $id AND {p.Indexable}; "
          + $"INSERT INTO {p.Fts}(rowid, {p.IndexedColumn}) "
          + $"SELECT s.fts_rowid, {p.IndexedValue} FROM {p.Entries} s JOIN {p.Content} h ON {p.Key} = s.doc_id "
          + "WHERE s.doc_id = $id ORDER BY s.fts_rowid;";

    // ---- the triggers (ADR-0046) --------------------------------------------------------------------------------------

    /// <summary>The three triggers, each with its name and its <c>CREATE TRIGGER</c> statement as SQLite stores it.</summary>
    internal IReadOnlyList<(string Name, string Sql)> Triggers { get; } =
        [
        (TriggerName(p.IndexName, "after_insert"),
            $"CREATE TRIGGER {TriggerName(p.IndexName, "after_insert")} AFTER INSERT ON {p.Content} BEGIN {NoteOf(p, $"new.{p.KeyColumn}")} END"),
        (TriggerName(p.IndexName, "after_update"),
            $"CREATE TRIGGER {TriggerName(p.IndexName, "after_update")} AFTER UPDATE OF {p.WatchedColumns} ON {p.Content} "
            + $"BEGIN {NoteOf(p, $"old.{p.KeyColumn}")} {NoteOf(p, $"new.{p.KeyColumn}")} END"),
        (TriggerName(p.IndexName, "after_delete"),
            $"CREATE TRIGGER {TriggerName(p.IndexName, "after_delete")} AFTER DELETE ON {p.Content} BEGIN {NoteOf(p, $"old.{p.KeyColumn}")} END"),
    ];

    /// <summary>
    /// The triggers of the index as SQLite stores them: <c>(name, sql)</c> — by their exact names, so that the triggers
    /// of an index <c>tags_all</c> are not taken for those of <c>tags</c>.
    /// </summary>
    internal string StoredTriggers { get; } =
        TriggerCount(p.IndexName).Replace("SELECT count(*)", "SELECT name, sql", StringComparison.Ordinal);

    /// <summary>
    /// The three triggers that note the changed rows of the table in the outbox — for the application's own
    /// migration, or for <c>CreateTriggers()</c>. LUI creates them only when it is asked to (ADR-0015). They are plain
    /// SQL: any SQLite writes the table with them, and the index itself is written by <c>ApplyPending()</c> on LUI's
    /// checked connection.
    /// </summary>
    internal string TriggerScript() => string.Join(Environment.NewLine, Triggers.Select(trigger => trigger.Sql + ";"));

    // ---- by the name of an index: what the catalog runs when it has no source of the index ----------------------------

    /// <summary>How many of the three triggers of an index are on its table.</summary>
    internal static string TriggerCount(string indexName) =>
        $"SELECT count(*) FROM sqlite_master WHERE type = 'trigger' AND name IN "
        + $"('{TriggerName(indexName, "after_insert")}', '{TriggerName(indexName, "after_update")}', '{TriggerName(indexName, "after_delete")}');";

    /// <summary>Removes the triggers of <see cref="TriggerScript"/>, if they are there.</summary>
    internal static string DropTriggers(string indexName) =>
        $"DROP TRIGGER IF EXISTS {TriggerName(indexName, "after_insert")}; DROP TRIGGER IF EXISTS {TriggerName(indexName, "after_update")}; "
        + $"DROP TRIGGER IF EXISTS {TriggerName(indexName, "after_delete")};";

    /// <summary>
    /// The statements that remove a <c>Linked</c> index: its tables, and the triggers, if the application had LUI create
    /// them. The application's table itself is not touched.
    /// </summary>
    internal static IReadOnlyList<string> Drop(string indexName) =>
    [
        DropTriggers(indexName),
        $"DROP TABLE IF EXISTS {PendingTable(indexName)};",
        $"DROP TABLE IF EXISTS {FtsTable(indexName)};",
        $"DROP TABLE IF EXISTS {EntryTable(indexName)};",
    ];

    /// <summary>The name of the table of the entries of an index.</summary>
    internal static string EntryTable(string indexName) => $"lui_{indexName}_entries";

    /// <summary>The name of the outbox of an index.</summary>
    internal static string PendingTable(string indexName) => $"lui_{indexName}_pending";

    /// <summary>The name of the search index of an index.</summary>
    internal static string FtsTable(string indexName) => $"lui_{indexName}_fts";

    private static string TriggerName(string indexName, string kind) => $"lui_{indexName}_{kind}";

    // ---- the statements that stand twice or take a part ---------------------------------------------------------------

    private static string PrefixOf(LinkedParts p, int length) =>
        $"SELECT s.fts_rowid, {p.Text} FROM {p.Entries} s JOIN {p.Content} h ON {p.Key} = s.{p.EntryKey} "
        + $"WHERE s.prefix_{length} = $q ORDER BY s.fts_rowid LIMIT $n;";

    // by the document id for both kinds of key: the table of the entries of a text-key index has one, too
    private static string RemoveOf(LinkedParts p) =>
        $"DELETE FROM {p.Fts} WHERE rowid = (SELECT fts_rowid FROM {p.Entries} WHERE doc_id = $id); "
        + $"DELETE FROM {p.Entries} WHERE doc_id = $id;";

    // what a trigger does with the key of a row: it notes the key in the outbox — nothing else, no FTS, no normalisation. With
    // text keys it notes a key and only a key: a row without one is not a row of the index, and nothing would take its note out again
    private static string NoteOf(LinkedParts p, string id) =>
        p.TextKeys
            ? $"INSERT OR IGNORE INTO {p.Pending}(key) SELECT {id} WHERE typeof({id}) = 'text' AND {id} COLLATE BINARY <> '';"
            : $"INSERT OR IGNORE INTO {p.Pending}(doc_id) VALUES ({id});";

    // a text key that is the empty text or sorts before it is no key: the rows with one are not missing
    private static string MissingOf(LinkedParts p, bool count) =>
        $"SELECT {(count ? "count(*)" : p.Key)} FROM {p.Content} h WHERE {(p.TextKeys ? $"{p.Key} > '' AND " : string.Empty)}{p.Indexable} "
        + $"AND NOT EXISTS (SELECT 1 FROM {p.Entries} s WHERE s.{p.EntryKey} = {p.Key}){(count ? ";" : $" ORDER BY {p.Key} LIMIT $n;")}";

    private static string ExtraOf(LinkedParts p, bool count) =>
        $"SELECT {(count ? "count(*)" : $"s.{p.EntryKey}")} FROM {p.Entries} s WHERE NOT EXISTS "
        + $"(SELECT 1 FROM {p.Content} h WHERE {p.Key} = s.{p.EntryKey} AND {p.Indexable}){(count ? ";" : $" ORDER BY s.{p.EntryKey} LIMIT $n;")}";

    private static string DifferentOf(LinkedParts p, bool count) =>
        $"SELECT {(count ? "count(*)" : $"s.{p.EntryKey}")} FROM {p.Entries} s JOIN {p.Content} h ON {p.Key} = s.{p.EntryKey} "
        + $"WHERE {p.Indexable} AND ({p.RankChanged} OR s.prefix_1 IS NOT substr({p.Prefix}, 1, 1) "
        + $"OR s.prefix_2 IS NOT substr({p.Prefix}, 1, 2)){(count ? ";" : $" ORDER BY s.{p.EntryKey} LIMIT $n;")}";

    private static string UnsearchableOf(LinkedParts p, bool count) =>
        $"SELECT {(count ? "count(*)" : $"s.{p.EntryKey}")} FROM {p.Entries} s WHERE NOT EXISTS "
        + $"(SELECT 1 FROM {p.Fts} f WHERE f.rowid = s.fts_rowid){(count ? ";" : $" ORDER BY s.{p.EntryKey} LIMIT $n;")}";
}
