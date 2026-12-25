using System.IO.Hashing;
using System.Text;
using Nordmann.LUI.Normalization;
using Nordmann.LUI.Schema;
using Shouldly;

namespace Nordmann.LUI.Integration.Tests.Linked;

/// <summary>
/// A sync writes the search entries of the changed rows only (issue #298, ADR-0081): LUI's table of a linked index keeps the fingerprint
/// of the text every search entry was written from (<c>text_hash</c>, XxHash3 over the bytes of the text), and a batch writes a row again
/// only when it is new, or its packed rowid (weight, priority) or its fingerprint changed. Every other row keeps its search entry — the
/// search index is not touched for it — and its entry only takes the generation of the sync. A refresh writes the fingerprint as a
/// sync takes it, for whole-number and text keys alike.
/// </summary>
public sealed class LinkedUnchangedRowsTests
{
    private static readonly LuiQueryOptions Everything = new() { MaxResults = 1_000 };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_sync_of_a_table_that_did_not_change_leaves_the_search_index_as_it_was(bool textKeys)
    {
        using var database = new TestDatabase();
        using var items = Items.Create(database, textKeys, rows: 60);
        items.Sync(batchSize: 10);
        var before = SearchIndex(database);

        var report = items.Sync(batchSize: 10);

        report.Indexed.ShouldBe(60, "every row is reached");
        report.Removed.ShouldBe(0, "and kept: the removal at the end takes none");
        SearchIndex(database).ShouldBe(before, "no search entry is written again");
        items.Count().ShouldBe(60);
        items.Search("kuchen").ShouldBe(60);
        items.Check().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_text_that_changed_behind_its_first_two_letters_is_written_again(bool textKeys)
    {
        // the prefix keys and the weight stay — only the fingerprint tells the change
        using var database = new TestDatabase();
        using var items = Items.Create(database, textKeys, rows: 30);
        items.Sync(batchSize: 10);
        items.Run($"UPDATE item SET name = 'kugel' WHERE id = {items.Id(17)};");

        items.Sync(batchSize: 10);

        items.Texts("kugel").ShouldBe(["kugel"]);
        items.Search("kuchen17").ShouldBe(0, "the search entry of the old text is gone");
        items.Search("kuchen").ShouldBe(29);
        items.Check().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_row_whose_weight_alone_changed_is_written_again(bool textKeys)
    {
        using var database = new TestDatabase();
        using var items = Items.Create(database, textKeys, rows: 3, text: "apfel");
        items.Sync(batchSize: 10);
        items.Texts("apfel").ShouldBe(["apfel3", "apfel2", "apfel1"], "the heaviest first");
        items.Run($"UPDATE item SET weight = 100 WHERE id = {items.Id(1)};");

        items.Sync(batchSize: 10);

        items.Texts("apfel").ShouldBe(["apfel1", "apfel3", "apfel2"], "the packed rowid follows the new weight");
        items.Check().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_text_that_changed_and_changed_back_between_two_syncs_is_found_as_it_is(bool textKeys)
    {
        // a refresh wrote "kugel" with its fingerprint; the row is "kuchen5" again when the sync reads it: the fingerprint is another one
        using var database = new TestDatabase();
        using var items = Items.Create(database, textKeys, rows: 10);
        items.Sync(batchSize: 4);
        items.Run($"UPDATE item SET name = 'kugel' WHERE id = {items.Id(5)};");
        items.Refresh(5);
        items.Texts("kugel").ShouldBe(["kugel"]);
        items.Run($"UPDATE item SET name = 'kuchen5' WHERE id = {items.Id(5)};");

        items.Sync(batchSize: 4);

        items.Search("kugel").ShouldBe(0);
        items.Texts("kuchen5").ShouldBe(["kuchen5"]);
        items.Check().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false, "kugel")]
    [InlineData(true, "kugel")]
    [InlineData(false, "küchenmaß")]
    [InlineData(true, "küchenmaß")]
    [InlineData(false, null)]
    [InlineData(true, null)]
    public void A_refresh_writes_the_fingerprint_that_the_next_sync_takes(bool textKeys, string? text)
    {
        // the refresh computes the fingerprint in .NET from the bytes it read, the sync in SQL: the two must agree, or every refreshed row
        // would be written again by the next sync. null stands for a text whose bytes are no valid UTF-8 — the reader of .NET would
        // change it, the bytes are taken as the file holds them
        using var database = new TestDatabase();
        using var items = Items.Create(database, textKeys, rows: 10);
        items.Sync(batchSize: 4);
        var value = text is null ? "CAST(x'6b75c3' AS TEXT)" : $"'{text}'";
        items.Run($"UPDATE item SET name = {value} WHERE id = {items.Id(5)};");
        items.Refresh(5);

        // the refresh left a segment of its own, which the merge of the sync would take: merged by hand, the sync has nothing to merge
        items.Run("INSERT INTO lui_items_fts(lui_items_fts) VALUES ('optimize');");
        var before = SearchIndex(database);

        items.Sync(batchSize: 4);

        SearchIndex(database).ShouldBe(before, "the sync finds the refreshed row unchanged");
        items.Check().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_fingerprint_is_xxhash3_over_the_bytes_of_the_text(bool textKeys)
    {
        using var database = new TestDatabase();
        using var items = Items.Create(database, textKeys, rows: 0);
        items.Run($"INSERT INTO item(id, name) VALUES ({items.Id(1)}, 'käsekuchen'), ({items.Id(2)}, 'vegan');");
        items.Sync(batchSize: 10);
        items.Run($"UPDATE item SET name = 'veganer' WHERE id = {items.Id(2)};");
        items.Refresh(2);

        database.Scalar<long>("SELECT text_hash FROM lui_items_entries WHERE doc_id = (SELECT min(doc_id) FROM lui_items_entries);")
            .ShouldBe(Hash("käsekuchen"), "written by the sync");
        database.Scalar<long>("SELECT text_hash FROM lui_items_entries WHERE doc_id = (SELECT max(doc_id) FROM lui_items_entries);")
            .ShouldBe(Hash("veganer"), "written by the refresh");
        database.Scalar<string>("SELECT type || ' ' || \"notnull\" FROM pragma_table_info('lui_items_entries') WHERE name = 'text_hash'").ShouldBe("INTEGER 1");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_outbox_forgets_the_key_of_a_row_that_did_not_change(bool textKeys)
    {
        // a trigger notes every write of a watched column, also one that writes the same value: the sync reaches the row and the note goes
        using var database = new TestDatabase();
        using var items = Items.Create(database, textKeys, rows: 10);
        items.CreateTriggers();
        items.Sync(batchSize: 4);
        items.Run($"UPDATE item SET name = name WHERE id = {items.Id(3)};");
        database.Scalar<long>("SELECT count(*) FROM lui_items_pending;").ShouldBe(1);
        var before = SearchIndex(database);

        items.Sync(batchSize: 4);

        database.Scalar<long>("SELECT count(*) FROM lui_items_pending;").ShouldBe(0);
        SearchIndex(database).ShouldBe(before);
    }

    [Theory]
    [InlineData(false, 0xFFFE)]
    [InlineData(false, 0xFFFF)]
    [InlineData(true, 0xFFFE)]
    [InlineData(true, 0xFFFF)]
    public void An_entry_of_0_7_0_that_begins_with_a_noncharacter_is_written_again_once(bool textKeys, int noncharacter)
    {
        // LUI 0.7.0 stored the character in the prefix keys, this version stores U+FFFD (issue #416, ADR-0091); the text is the same,
        // so its fingerprint is too, and Check() names Sync() as the way out
        using var database = new TestDatabase();
        using var items = Items.Create(database, textKeys, rows: 5);
        items.Run($"UPDATE item SET name = 'x' || char({noncharacter}) || 'apfel' WHERE id = {items.Id(3)};");
        items.Sync(batchSize: 10);
        items.Check().ShouldBeEmpty();
        items.Run($"UPDATE lui_items_entries SET prefix_2 = 'x' || char({noncharacter}) WHERE prefix_2 = 'x' || char(65533);");
        items.Check().ShouldNotBeEmpty("the entry is the one of 0.7.0");

        items.Sync(batchSize: 10);

        items.Check().ShouldBeEmpty();
        items.Search("x\uFFFD").ShouldBe(1, "a query of two letters reads the prefix keys");
        var before = SearchIndex(database);
        items.Sync(batchSize: 10);
        SearchIndex(database).ShouldBe(before, "the next sync leaves it alone");
    }

    [Theory]
    [InlineData(false, "UTF-8")]
    [InlineData(false, "UTF-16le")]
    [InlineData(false, "UTF-16be")]
    [InlineData(true, "UTF-8")]
    [InlineData(true, "UTF-16le")]
    [InlineData(true, "UTF-16be")]
    public void A_sync_of_texts_that_begin_with_the_replacement_character_or_a_noncharacter_writes_them_once(bool textKeys, string encoding)
    {
        // in a UTF-16 file SQLite 3.53 makes U+FFFD of char(65534): a question for that character finds what the sync itself wrote
        using var database = new TestDatabase();
        LinkedTable.Run(database, $"PRAGMA encoding = '{encoding}';");
        using var items = Items.Create(database, textKeys, rows: 5);
        items.Run(
            $"UPDATE item SET name = char(65533) || 'apfel' WHERE id = {items.Id(1)}; "
            + $"UPDATE item SET name = char(65534) || 'apfel' WHERE id = {items.Id(2)}; "
            + $"UPDATE item SET name = 'x' || char(65535) || 'apfel' WHERE id = {items.Id(3)};");
        items.Sync(batchSize: 10).Written.ShouldBe(5);

        items.Sync(batchSize: 10).Written.ShouldBe(0, "the table did not change");

        items.Check().ShouldBeEmpty();
        database.Scalar<string>("PRAGMA encoding;").ShouldBe(encoding);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_sync_of_a_broken_text_whose_prefix_becomes_a_noncharacter_writes_it_once(bool textKeys)
    {
        // no UTF-8: the bytes of U+FFFE with a '#' between them. The folding does not see the character, and it is there when the
        // separator is gone: the key the sync wrote is the key the row gives, whatever it holds
        using var database = new TestDatabase();
        using var items = Items.Create(database, textKeys, rows: 5);
        items.Run($"UPDATE item SET name = CAST(x'EF23BFBE616263' AS TEXT) WHERE id = {items.Id(2)};");
        items.Sync(batchSize: 10).Written.ShouldBe(5);

        items.Sync(batchSize: 10).Written.ShouldBe(0, "the table did not change");

        items.Check().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_row_that_is_gone_or_has_no_text_any_more_leaves_the_index_beside_unchanged_ones(bool textKeys)
    {
        using var database = new TestDatabase();
        using var items = Items.Create(database, textKeys, rows: 20);
        items.Sync(batchSize: 6);
        items.Run($"DELETE FROM item WHERE id = {items.Id(4)}; UPDATE item SET name = NULL WHERE id = {items.Id(11)};");

        var report = items.Sync(batchSize: 6);

        report.Indexed.ShouldBe(18);
        report.Removed.ShouldBe(2);
        items.Count().ShouldBe(18);
        items.Search("kuchen").ShouldBe(18);
        items.Check().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_statements_of_the_changed_rows_start_from_the_changed_rows_and_not_from_the_whole_table(bool textKeys)
    {
        // without statistics SQLite chose to walk every entry of the index in the order of the rowid and look each one up among the
        // changed rows: 2.4 s per sync of a million rows for each of two statements, with not one row changed (#298)
        using var database = new TestDatabase();
        using var items = Items.Create(database, textKeys, rows: 10);
        var source = LinkedSource.For(
            "items",
            new IndexDefinition(LuiIndexKind.SingleWord, LinkedSource.SourceName, textKeys ? "string" : "long", GermanTransliteration: true, TokenizerFold.Version,
                new LinkDefinition("item", "id", "name", "weight", Priority: null)));
        using var connection = database.Connect();
        TextHash.Register(connection);
        using (var changed = connection.CreateCommand())
        {
            changed.CommandText = source.BatchChangedSql;
            changed.Parameters.AddWithValue("$from", textKeys ? string.Empty : -1L);
            changed.Parameters.AddWithValue("$to", textKeys ? "z" : 100L);
            changed.Parameters.AddWithValue("$gen", 1L);
            changed.ExecuteNonQuery();
        }

        foreach (var sql in new[] { source.BatchDropReplacedSql, source.BatchEntriesSql, source.BatchSearchSql })
        {
            using var explain = connection.CreateCommand();
            explain.CommandText = "EXPLAIN QUERY PLAN " + sql;
            explain.Parameters.AddWithValue("$gen", 1L);
            var plan = new List<string>();
            using (var reader = explain.ExecuteReader())
            {
                while (reader.Read())
                {
                    plan.Add(reader.GetString(3));
                }
            }

            var described = $"{sql[..40]}…: {string.Join(" | ", plan)}";
            plan.ShouldContain(line => line.StartsWith("SCAN c", StringComparison.Ordinal), described);
            plan.ShouldNotContain(line => line.StartsWith("SCAN s", StringComparison.Ordinal) || line.StartsWith("SCAN h", StringComparison.Ordinal), described);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_statement_that_takes_the_keys_of_a_batch_out_of_the_outbox_reads_only_the_entries_of_its_range(bool textKeys)
    {
        // every entry that a sync reached carries its generation. With text keys the index on the generation holds LUI's number of
        // an entry and not its key: a statement that went through it read every entry that the sync had reached so far, in every
        // batch — 4.5 of the 9 seconds of a sync of a million rows with not one row changed (#321)
        using var database = new TestDatabase();
        using var items = Items.Create(database, textKeys, rows: 10);
        var source = LinkedSource.For(
            "items",
            new IndexDefinition(LuiIndexKind.SingleWord, LinkedSource.SourceName, textKeys ? "string" : "long", GermanTransliteration: true, TokenizerFold.Version,
                new LinkDefinition("item", "id", "name", "weight", Priority: null)));
        using var connection = database.Connect();
        using var explain = connection.CreateCommand();
        explain.CommandText = "EXPLAIN QUERY PLAN " + source.BatchForgetPendingSql;
        explain.Parameters.AddWithValue("$from", textKeys ? string.Empty : -1L);
        explain.Parameters.AddWithValue("$to", textKeys ? "z" : 100L);
        explain.Parameters.AddWithValue("$gen", 1L);
        var plan = new List<string>();
        using (var reader = explain.ExecuteReader())
        {
            while (reader.Read())
            {
                plan.Add(reader.GetString(3).Trim());
            }
        }

        var described = string.Join(" | ", plan);
        plan.ShouldContain(line => line.StartsWith("SEARCH lui_items_pending USING ", StringComparison.Ordinal) && line.Contains("PRIMARY KEY", StringComparison.Ordinal), described);
        if (textKeys)
        {
            // from the keys of the outbox to their entries, each by its key
            plan.ShouldContain(line => line.StartsWith("SEARCH s USING ", StringComparison.Ordinal) && line.EndsWith("(key=?)", StringComparison.Ordinal), described);
            plan.ShouldNotContain(line => line.Contains("sync_generation", StringComparison.Ordinal), described);
        }
        else
        {
            // the index on the generation ends with the number of the row, which is the key: it is read for the range only
            plan.ShouldContain(line => line.Contains("sync_generation=? AND rowid>? AND rowid<?", StringComparison.Ordinal), described);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_statements_that_drop_what_a_refresh_wrote_beside_the_sync_read_only_the_entries_of_the_range_of_their_batch(bool textKeys)
    {
        // an entry that a refresh wrote beside the sync carries the generation of the sync, negative. With text keys the index on the
        // generation holds LUI's number of an entry and not its key: the two statements read every such entry in every batch — 8 of
        // the 14 seconds of a sync of a million rows beside which 300,000 were refreshed (#430)
        using var database = new TestDatabase();
        using var items = Items.Create(database, textKeys, rows: 10);
        var source = LinkedSource.For(
            "items",
            new IndexDefinition(LuiIndexKind.SingleWord, LinkedSource.SourceName, textKeys ? "string" : "long", GermanTransliteration: true, TokenizerFold.Version,
                new LinkDefinition("item", "id", "name", "weight", Priority: null)));
        using var connection = database.Connect();
        foreach (var (sql, entries) in new[] { (source.BatchDropUnreachedFtsSql, "s"), (source.BatchDropUnreachedEntriesSql, "lui_items_entries") })
        {
            using var explain = connection.CreateCommand();
            explain.CommandText = "EXPLAIN QUERY PLAN " + sql;
            explain.Parameters.AddWithValue("$from", textKeys ? string.Empty : -1L);
            explain.Parameters.AddWithValue("$to", textKeys ? "z" : 100L);
            explain.Parameters.AddWithValue("$gen", 1L);
            var plan = new List<string>();
            using (var reader = explain.ExecuteReader())
            {
                while (reader.Read())
                {
                    plan.Add(reader.GetString(3).Trim());
                }
            }

            var described = $"{sql[..40]}…: {string.Join(" | ", plan)}";
            if (textKeys)
            {
                // the entries of the range by the index on their key. The index on the generation only says whether there is an
                // entry written beside the sync at all (the entries it reads are named g): once for the statement, not for the range
                plan.ShouldContain(line => line.StartsWith($"SEARCH {entries} USING ", StringComparison.Ordinal) && line.EndsWith("(key>? AND key<?)", StringComparison.Ordinal), described);
                plan.ShouldContain(line => line.StartsWith("SEARCH g ", StringComparison.Ordinal) && line.EndsWith("USING COVERING INDEX lui_items_entries_sync_generation (sync_generation=?)", StringComparison.Ordinal), described);
                plan.ShouldNotContain(line => line.StartsWith("CORRELATED", StringComparison.Ordinal) && plan[plan.IndexOf(line) + 1].StartsWith("SEARCH g ", StringComparison.Ordinal), described);
                plan.ShouldNotContain(line => line.Contains("sync_generation", StringComparison.Ordinal) && !line.StartsWith("SEARCH g ", StringComparison.Ordinal), described);
            }
            else
            {
                // the index on the generation ends with the number of the row, which is the key: it is read for the range only
                plan.ShouldContain(line => line.StartsWith($"SEARCH {entries} USING ", StringComparison.Ordinal) && line.Contains("sync_generation=? AND rowid>? AND rowid<?", StringComparison.Ordinal), described);
            }
        }
    }

    /// <summary>
    /// The search index as its blocks: equal when no search entry was written or removed. The structure record (id 10) without its first
    /// four bytes: a counter that FTS5 moves with every write of the structure, also one that changes nothing.
    /// </summary>
    private static string SearchIndex(TestDatabase database) =>
        database.Scalar<string>(
            "SELECT group_concat(id || ':' || hex(CASE WHEN id = 10 THEN substr(block, 5) ELSE block END), ',') "
            + "FROM (SELECT id, block FROM lui_items_fts_data ORDER BY id);");

    private static long Hash(string text) => unchecked((long)XxHash3.HashToUInt64(Encoding.UTF8.GetBytes(text)));

    /// <summary>The table <c>item</c> with a whole-number or a text key, and the linked index <c>items</c> over it.</summary>
    private sealed class Items : IDisposable
    {
        private readonly TestDatabase _database;
        private readonly LuiCatalog _catalog;
        private readonly LuiLinkedIndex<long>? _byNumber;
        private readonly LuiLinkedIndex<string>? _byText;

        private Items(TestDatabase database, bool textKeys)
        {
            _database = database;
            _catalog = database.Open();
            if (textKeys)
            {
                _byText = _catalog.Create(new LuiLinkedIndexDefinition<string>("items", index => index.SingleWord().LinkTo("item", "id", "name", weight: "weight")));
            }
            else
            {
                _byNumber = _catalog.Create(new LuiLinkedIndexDefinition<long>("items", index => index.SingleWord().LinkTo("item", "id", "name", weight: "weight")));
            }
        }

        internal static Items Create(TestDatabase database, bool textKeys, int rows, string text = "kuchen")
        {
            LinkedTable.Run(database, $"CREATE TABLE item (id {(textKeys ? "TEXT" : "INTEGER")} PRIMARY KEY, name TEXT, weight INTEGER NOT NULL DEFAULT 0);");
            if (rows > 0)
            {
                var key = textKeys ? "printf('k%04d', i)" : "i";
                LinkedTable.Run(
                    database,
                    $"WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < {rows}) "
                    + $"INSERT INTO item(id, name, weight) SELECT {key}, '{text}' || i, i FROM n;");
            }

            return new Items(database, textKeys);
        }

        internal string Id(int i) => _byText is null ? i.ToString(System.Globalization.CultureInfo.InvariantCulture) : $"'k{i:D4}'";

        internal void Run(string sql) => LinkedTable.Run(_database, sql);

        internal LuiLinkedSyncReport Sync(int batchSize) =>
            _byText?.Sync(new LuiSyncOptions { BatchSize = batchSize }) ?? _byNumber!.Sync(new LuiSyncOptions { BatchSize = batchSize });

        internal void Refresh(int i)
        {
            if (_byText is not null)
            {
                _byText.Refresh($"k{i:D4}");
            }
            else
            {
                _byNumber!.Refresh(i);
            }
        }

        internal void CreateTriggers()
        {
            if (_byText is not null)
            {
                _byText.CreateTriggers();
            }
            else
            {
                _byNumber!.CreateTriggers();
            }
        }

        internal long Count() => _byText?.Count() ?? _byNumber!.Count();

        internal int Search(string query) =>
            _byText?.Search(query, Everything).Hits.Count ?? _byNumber!.Search(query, Everything).Hits.Count;

        internal string[] Texts(string query) =>
            _byText is not null
                ? [.. _byText.Search(query, Everything).Hits.Select(hit => hit.Text)]
                : [.. _byNumber!.Search(query, Everything).Hits.Select(hit => hit.Text)];

        internal IReadOnlyList<string> Check() =>
            [.. (_byText?.Check() ?? _byNumber!.Check()).Problems.Select(problem => problem.ToString())];

        public void Dispose() => _catalog.Dispose();
    }
}
