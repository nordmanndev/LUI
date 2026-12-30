using Microsoft.Data.Sqlite;
using Shouldly;
using static Nordmann.LUI.Integration.Tests.Linked.LinkedTable;

namespace Nordmann.LUI.Integration.Tests.Linked;

/// <summary>
/// A linked index over a table whose primary key is a text (issue #267, ADR-0080): the table is read by its key, with and without a
/// rowid; the ranking is the ranking of a whole-number index over the same rows; a row without a key is left out and counted; an entry
/// keeps its document id for as long as it lives; and the sync, the refresh, the outbox and the check work with the text key.
/// </summary>
public sealed class LinkedTextKeyTests
{
    private const string Ulid1 = "01JC0FFEE0000000000000000A";
    private const string Ulid2 = "01JC0FFEE0000000000000000B";
    private const string Ulid3 = "01JC0FFEE0000000000000000C";

    /// <summary>The table with a text key — with a rowid, and without one.</summary>
    private static string Articles(bool withoutRowId) =>
        $"CREATE TABLE article (id TEXT PRIMARY KEY, title TEXT, hits INTEGER NOT NULL DEFAULT 0, rank INTEGER, slug TEXT){(withoutRowId ? " WITHOUT ROWID" : string.Empty)};";

    private static readonly LuiLinkedIndexDefinition<string> Definition =
        new("articles", index => index.SingleWord().LinkTo("article", "id", "title", weight: "hits", priority: "rank"));

    // ---- create, sync, search ------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_table_with_a_text_key_is_linked_synced_and_searched(bool withoutRowId)
    {
        using var database = new TestDatabase();
        Run(database, Articles(withoutRowId));
        Insert(database, (Ulid1, "vegan", 5), (Ulid2, "vegetarisch", 9), (Ulid3, null, 7));
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);

        articles.Count().ShouldBe(0, "Create syncs nothing");
        var report = articles.Sync();

        report.Indexed.ShouldBe(2);
        report.WithoutText.ShouldBe(1);
        report.KeyOutOfRange.ShouldBe(0);
        articles.Count().ShouldBe(2);
        articles.Search("veg").Hits.Select(hit => (hit.Key, hit.Text, hit.Weight)).ShouldBe([(Ulid1, "vegan", 5), (Ulid2, "vegetarisch", 9)]);
        articles.Search("v").Hits.Select(hit => hit.Key).ShouldBe([Ulid2, Ulid1], "the prefix path: the weight decides");
        articles.Check().Problems.ShouldBeEmpty();
    }

    // issue #350: before, the bare error of SQLite reached the application
    [Fact]
    public void Running_out_of_document_ids_says_so_and_names_the_way_out()
    {
        using var database = new TestDatabase();
        Run(database, Articles(withoutRowId: false));
        Insert(database, (Ulid1, "vegan", 5));
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);
        articles.Sync();
        Run(database, "UPDATE lui_articles_entries SET doc_id = 4294967295;");
        Insert(database, (Ulid2, "vegetarisch", 9));

        var sync = Should.Throw<InvalidOperationException>(() => articles.Sync());
        var refresh = Should.Throw<InvalidOperationException>(() => articles.Refresh(Ulid2));

        sync.Message.ShouldContain("'articles' has used up its document ids");
        sync.Message.ShouldContain("create it again and sync it", customMessage: "a linked index has nothing to export");
        sync.InnerException.ShouldBeOfType<SqliteException>();
        refresh.Message.ShouldBe(sync.Message);
    }

    // issue #478: the refresh is several statements; the first ones stayed when a later one failed
    [Fact]
    public void A_refresh_that_fails_in_a_transaction_of_the_application_changes_nothing()
    {
        using var database = new TestDatabase();
        Run(database, Articles(withoutRowId: false));
        Insert(database, (Ulid1, "vegan", 5));
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);

        // an entry of a row that is gone holds the last id but one: the sync gives the row the last one and takes this entry away
        Run(database, "INSERT INTO lui_articles_entries(doc_id, key, sort_rank, prefix_1, prefix_2, sync_generation, text_hash) VALUES (4294967294, 'gone', 0, 'g', 'go', 0, 0);");
        articles.Sync();
        articles.Search("veg").Hits.Select(hit => hit.Key).ShouldBe([Ulid1], "the scene is a whole index");
        articles.Check().Problems.ShouldBeEmpty();

        using (var connection = database.Connect())
        {
            using var transaction = connection.BeginTransaction();
            Run(connection, transaction, $"UPDATE article SET slug = 'kept' WHERE id = '{Ulid1}';");
            Should.Throw<InvalidOperationException>(() => articles.Refresh(Ulid1, transaction)).Message.ShouldContain("document ids");

            // the application goes on with its transaction: what it wrote itself is kept
            transaction.Commit();
        }

        articles.Search("veg").Hits.Select(hit => hit.Key).ShouldBe([Ulid1], "the entry is found as before the call that failed");
        articles.Count().ShouldBe(1);
        articles.Check().Problems.ShouldBeEmpty();
        using var read = database.Connect();
        using var slug = read.CreateCommand();
        slug.CommandText = "SELECT slug FROM article;";
        slug.ExecuteScalar().ShouldBe("kept", "what the application wrote in its transaction is kept");
    }

    // issue #480
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_check_finds_an_entry_that_is_not_in_the_search_index_and_a_refresh_repairs_it(bool withoutRowId)
    {
        using var database = new TestDatabase();
        Run(database, Articles(withoutRowId));
        Insert(database, (Ulid1, "vegan", 5), (Ulid2, "vegetarisch", 9));
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);
        articles.Sync();
        Run(database, $"DELETE FROM lui_articles_fts WHERE rowid = (SELECT fts_rowid FROM lui_articles_entries WHERE key = '{Ulid2}');");
        articles.Search("veg").Hits.Select(hit => hit.Key).ShouldBe([Ulid1], "the scene: the search does not find the second entry any more");

        var report = articles.Check();

        report.Problems.ShouldHaveSingleItem().ShouldContain($"1 entries of the index are not in its search index, so no search finds them ('{Ulid2}')");
        articles.Sync().Written.ShouldBe(0, "a sync leaves a row alone whose text it has seen");
        articles.Check().IsHealthy.ShouldBeFalse();

        articles.Refresh(Ulid2).ShouldBeTrue();

        articles.Check().IsHealthy.ShouldBeTrue();
        articles.Search("veg").Hits.Select(hit => hit.Key).Order(StringComparer.Ordinal).ShouldBe([Ulid1, Ulid2]);
    }

    [Fact]
    public void The_payload_of_a_hit_is_read_by_the_text_key()
    {
        using var database = new TestDatabase();
        Run(database, Articles(withoutRowId: true));
        Run(database, $"INSERT INTO article(id, title, slug) VALUES ('{Ulid1}', 'apfelkuchen', 'apfel'), ('{Ulid2}', 'apfelmus', 'mus');");
        using var catalog = database.Open();
        var articles = catalog.Create(new LuiLinkedIndexDefinition<string, string>(
            "articles", index => index.SingleWord().LinkTo("article", "id", "title").WithPayload(["slug"], row => row.GetString("slug"))));
        articles.Sync();

        articles.Search("apfel").Hits.Select(hit => (hit.Key, hit.Payload)).ShouldBe([(Ulid1, "apfel"), (Ulid2, "mus")], ignoreOrder: true);
    }

    [Fact]
    public void The_ranking_is_the_ranking_of_a_whole_number_index_over_the_same_rows()
    {
        // the same texts, weights and priorities under both kinds of key: every query gives the same texts in the same order
        (string Title, int Weight, int? Priority)[] rows =
        [
            ("apfelkuchen", 10, null), ("apfelmus", 30, null), ("apfel", 20, 1), ("birne", 5, null), ("birnenkuchen", 50, 0),
            ("kuchen", 7, null), ("käsekuchen", 9, 2), ("Kaffee", 3, null), ("kakao", 3, null), ("zimt", 1, null),
        ];
        using var database = new TestDatabase();
        Run(database, Articles(withoutRowId: false));
        Run(database, "CREATE TABLE numbered (id INTEGER PRIMARY KEY, title TEXT, hits INTEGER NOT NULL DEFAULT 0, rank INTEGER);");
        using (var connection = database.Connect())
        {
            for (var i = 0; i < rows.Length; i++)
            {
                using var command = connection.CreateCommand();

                // the text keys run against the order of the numbers: the order of the keys must not show in the ranking
                command.CommandText =
                    "INSERT INTO article(id, title, hits, rank) VALUES ($text, $title, $hits, $rank); "
                    + "INSERT INTO numbered(id, title, hits, rank) VALUES ($number, $title, $hits, $rank);";
                command.Parameters.AddWithValue("$text", $"key-{rows.Length - i:D3}");
                command.Parameters.AddWithValue("$number", i + 1);
                command.Parameters.AddWithValue("$title", rows[i].Title);
                command.Parameters.AddWithValue("$hits", rows[i].Weight);
                command.Parameters.AddWithValue("$rank", (object?)rows[i].Priority ?? DBNull.Value);
                command.ExecuteNonQuery();
            }
        }

        using var catalog = database.Open();
        var byText = catalog.Create(Definition);
        var byNumber = catalog.Create(new LuiLinkedIndexDefinition<long>(
            "numbered", index => index.SingleWord().LinkTo("numbered", "id", "title", weight: "hits", priority: "rank")));
        byText.Sync(new LuiSyncOptions { BatchSize = 3 });
        byNumber.Sync(new LuiSyncOptions { BatchSize = 3 });

        foreach (var query in new[] { "a", "k", "ap", "ka", "kuc", "apfel", "kuchen", "birn", "kaese", "zimt" })
        {
            var texts = byText.Search(query).Hits.Select(hit => (hit.Text, hit.Weight, hit.Priority)).ToArray();
            var numbers = byNumber.Search(query).Hits.Select(hit => (hit.Text, hit.Weight, hit.Priority)).ToArray();

            // two entries of one rank are ordered by their document id, and the ids of the two indexes run against each other
            texts.ShouldBe(numbers, ignoreOrder: true, $"the hits of '{query}'");
            texts.Select(hit => (hit.Priority, hit.Weight)).ShouldBe(numbers.Select(hit => (hit.Priority, hit.Weight)), $"the order of '{query}'");
        }
    }

    // ---- the sync ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_sync_in_small_batches_reaches_every_key_whatever_it_looks_like()
    {
        string[] keys = [" ", "!", "'quoted'", "0", "10", "9", "A", "Z", "a", "aa", "ä", "z", "ÿ", "日本", Ulid1, "00000000-0000-0000-0000-000000000000"];
        using var database = new TestDatabase();
        Run(database, Articles(withoutRowId: false));
        Insert(database, [.. keys.Select((key, i) => (key, (string?)$"wort{i:D2}", i))]);
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);

        var report = articles.Sync(new LuiSyncOptions { BatchSize = 3 });

        report.Indexed.ShouldBe(keys.Length);
        report.Batches.ShouldBe(6, "16 rows in batches of 3");
        articles.Query("wort").Take(50).Execute().Hits.Select(hit => hit.Key).ShouldBe(keys, ignoreOrder: true);
        articles.Check().Problems.ShouldBeEmpty();
    }

    [Fact]
    public void A_second_sync_follows_the_table_and_an_entry_keeps_its_document_id()
    {
        using var database = new TestDatabase();
        Run(database, Articles(withoutRowId: true));
        Insert(database, ("a", "vegan", 5), ("b", "kuchen", 9), ("c", "torte", 1));
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);
        articles.Sync();
        var before = DocIds(database);

        Run(database, "UPDATE article SET title = 'tofu', hits = 77 WHERE id = 'b'; DELETE FROM article WHERE id = 'a'; INSERT INTO article(id, title) VALUES ('d', 'zimt');");
        var report = articles.Sync(new LuiSyncOptions { BatchSize = 2 });

        report.Indexed.ShouldBe(3);
        report.Removed.ShouldBe(1);
        articles.Search("vegan").Hits.ShouldBeEmpty();
        articles.Search("kuchen").Hits.ShouldBeEmpty();
        var tofu = articles.Search("tofu").Hits.ShouldHaveSingleItem();
        (tofu.Key, tofu.Weight).ShouldBe(("b", 77));
        articles.Search("zimt").Hits.ShouldHaveSingleItem().Key.ShouldBe("d");

        var after = DocIds(database);
        after["b"].ShouldBe(before["b"], "an entry that is updated keeps its document id");
        after["c"].ShouldBe(before["c"]);
        after.ShouldNotContainKey("a");
        articles.Check().Problems.ShouldBeEmpty();
    }

    [Fact]
    public void A_row_without_a_key_is_left_out_and_counted()
    {
        using var database = new TestDatabase();

        // a table with a rowid allows NULL, the empty text and a blob in its TEXT PRIMARY KEY
        Run(database, Articles(withoutRowId: false));
        Run(database, "INSERT INTO article(id, title) VALUES ('a', 'apfel'), (NULL, 'apfelmus'), ('', 'apfelsaft'), (x'0102', 'apfelkuchen'), (x'', 'apfelwein'), (NULL, NULL);");
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);

        var report = articles.Sync(new LuiSyncOptions { BatchSize = 1 });

        report.Indexed.ShouldBe(1);
        report.KeyOutOfRange.ShouldBe(4, "NULL, the empty text and the two blobs — each with a text");
        report.WithoutText.ShouldBe(0, "the row without a key and without a text is no row of the index at all");
        articles.Search("apfel").Hits.ShouldHaveSingleItem().Key.ShouldBe("a");
        articles.Check().Problems.ShouldBeEmpty();
    }

    [Fact]
    public void A_vacuum_of_the_table_changes_nothing()
    {
        using var database = new TestDatabase();
        Run(database, Articles(withoutRowId: false));
        Insert(database, ("a", "apfel", 1), ("b", "birne", 2), ("c", "citrone", 3));
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);
        articles.Sync();

        // the hidden rowids of the table are renumbered: a row is deleted, and VACUUM packs the others
        Run(database, "DELETE FROM article WHERE id = 'a';");
        Run(database, "VACUUM;");
        articles.Refresh("a");

        articles.Search("birne").Hits.ShouldHaveSingleItem().Key.ShouldBe("b");
        articles.Search("citrone").Hits.ShouldHaveSingleItem().Key.ShouldBe("c");
        articles.Check().Problems.ShouldBeEmpty();
    }

    // ---- refresh, outbox, triggers -------------------------------------------------------------------------------------------------

    [Fact]
    public void A_refresh_follows_an_insert_an_update_and_a_delete_and_keeps_the_document_id()
    {
        using var database = new TestDatabase();
        Run(database, Articles(withoutRowId: true));
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);
        Insert(database, ("x", "anker", 1), ("k", "apfelkuchen", 10));
        articles.RefreshMany(["x", "k", "x"]).ShouldBe(2, "a key that comes twice counts once");
        var id = DocIds(database)["x"];

        Run(database, "UPDATE article SET title = 'birnenkuchen', hits = 20 WHERE id = 'x';");
        articles.Refresh("x").ShouldBeTrue();
        articles.Refresh("x").ShouldBeTrue();

        articles.Search("anker").Hits.ShouldBeEmpty();
        articles.Search("birnen").Hits.ShouldHaveSingleItem().Weight.ShouldBe(20);
        DocIds(database)["x"].ShouldBe(id, "a refresh updates the entry in place");

        Run(database, "DELETE FROM article WHERE id = 'x';");
        articles.Refresh("x").ShouldBeFalse();
        articles.Refresh("never-there").ShouldBeFalse();
        articles.Search("birnen").Hits.ShouldBeEmpty();
        articles.Count().ShouldBe(1);
        Should.Throw<ArgumentOutOfRangeException>(() => articles.Refresh(string.Empty));
        articles.Check().Problems.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_triggers_note_the_text_keys_and_the_outbox_brings_them_in(bool withoutRowId)
    {
        using var database = new TestDatabase();
        Run(database, Articles(withoutRowId));
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);
        articles.CreateTriggers();
        articles.Triggers().ShouldBe(LuiTriggerState.Current);

        Insert(database, ("a", "apfel", 1), ("b", "birne", 2));
        Run(database, "UPDATE article SET title = 'banane' WHERE id = 'b'; INSERT INTO article(id, title) VALUES ('c', 'citrone'); DELETE FROM article WHERE id = 'c';");
        if (!withoutRowId)
        {
            Run(database, "INSERT INTO article(id, title) VALUES (NULL, 'ohne'), (x'01', 'blob');");
        }

        articles.Pending().ShouldBe(3, "a, b and c — a row without a key leaves no note");
        articles.Search("apfel").Hits.ShouldBeEmpty("the triggers write the outbox, not the index");

        articles.ApplyPending().ShouldBe(3);

        articles.Pending().ShouldBe(0);
        articles.Search("apfel").Hits.ShouldHaveSingleItem().Key.ShouldBe("a");
        articles.Search("banane").Hits.ShouldHaveSingleItem().Key.ShouldBe("b");
        articles.Search("citrone").Hits.ShouldBeEmpty();
        articles.Check().Problems.ShouldBeEmpty();
    }

    [Fact]
    public void A_sync_takes_the_keys_it_brought_in_out_of_the_outbox()
    {
        using var database = new TestDatabase();
        Run(database, Articles(withoutRowId: false));
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);
        articles.CreateTriggers();
        Insert(database, ("a", "apfel", 1), ("b", "birne", 2));
        Run(database, "INSERT INTO article(id, title) VALUES ('c', 'citrone'); DELETE FROM article WHERE id = 'c';");

        articles.Sync(new LuiSyncOptions { BatchSize = 1 });

        articles.Pending().ShouldBe(1, "the key of the row that is gone stays for ApplyPending");
        articles.ApplyPending().ShouldBe(1);
        articles.Count().ShouldBe(2);
    }

    // ---- the check -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_check_names_the_text_keys_of_what_differs()
    {
        using var database = new TestDatabase();
        Run(database, Articles(withoutRowId: false));
        Insert(database, ("gone-key", "apfel", 1), ("heavier-key", "birne", 2), ("c", "citrone", 3));
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);
        articles.Sync();

        Run(database, "INSERT INTO article(id, title) VALUES ('new-key', 'neu'); DELETE FROM article WHERE id = 'gone-key'; UPDATE article SET hits = 99 WHERE id = 'heavier-key';");
        var report = articles.Check();

        (report.Missing, report.Extra, report.Different).ShouldBe((1, 1, 1));
        report.Problems.ShouldContain(problem => problem.Contains("new-key", StringComparison.Ordinal));
        report.Problems.ShouldContain(problem => problem.Contains("gone-key", StringComparison.Ordinal));
        report.Problems.ShouldContain(problem => problem.Contains("heavier-key", StringComparison.Ordinal));
    }

    // ---- the review of pull request 309 ----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_key_column_with_another_collation_than_its_primary_key_is_compared_binary(bool withoutRowId)
    {
        // the primary key is binary, so the table holds 'A' and 'a' — and the column says NOCASE, which every comparison would take
        using var database = new TestDatabase();
        Run(database, "CREATE TABLE article (id TEXT COLLATE NOCASE NOT NULL, title TEXT, hits INTEGER NOT NULL DEFAULT 0, rank INTEGER, "
            + $"PRIMARY KEY (id COLLATE BINARY)){(withoutRowId ? " WITHOUT ROWID" : string.Empty)};");
        Insert(database, ("B", "birne", 1), ("a", "apfel", 2), ("A", "apfelmus", 3));
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);

        var report = articles.Sync(new LuiSyncOptions { BatchSize = 1 });

        report.Indexed.ShouldBe(3);
        articles.Search("birne").Hits.ShouldHaveSingleItem().Key.ShouldBe("B");
        articles.Search("apfel").Hits.Select(hit => hit.Key).Order(StringComparer.Ordinal).ToArray().ShouldBe(["A", "a"]);

        Run(database, "UPDATE article SET title = 'ananas' WHERE id = 'a' COLLATE BINARY;");
        articles.Refresh("a").ShouldBeTrue();
        articles.Refresh("b").ShouldBeFalse("there is no row with the key b");

        articles.Search("ananas").Hits.ShouldHaveSingleItem().Key.ShouldBe("a");
        articles.Search("apfelmus").Hits.ShouldHaveSingleItem().Key.ShouldBe("A");
        articles.Check().Problems.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_key_that_changes_is_a_row_that_goes_and_a_row_that_comes(bool withTriggers)
    {
        using var database = new TestDatabase();
        Run(database, Articles(withoutRowId: true));
        Insert(database, ("a", "apfel", 1), ("b", "birne", 2));
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);
        articles.Sync();
        if (withTriggers)
        {
            articles.CreateTriggers();
        }

        Run(database, "UPDATE article SET id = 'z' WHERE id = 'a';");
        if (withTriggers)
        {
            articles.Pending().ShouldBe(2, "the old key and the new one");
            articles.ApplyPending().ShouldBe(2);
        }
        else
        {
            articles.RefreshMany(["a", "z"]).ShouldBe(1, "one of the two is a row");
        }

        articles.Search("apfel").Hits.ShouldHaveSingleItem().Key.ShouldBe("z");
        articles.Count().ShouldBe(2);
        DocIds(database).Keys.ShouldBe(["b", "z"], ignoreOrder: true);
        articles.Check().Problems.ShouldBeEmpty();
    }

    [Fact]
    public void A_refresh_beside_a_running_sync_leaves_the_index_as_the_table_is()
    {
        using var database = new TestDatabase();
        Run(database, Articles(withoutRowId: false));
        Insert(database, [.. Enumerable.Range(0, 30).Select(i => ($"k{i:D2}", (string?)$"wort{i:D2}", i))]);
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);
        articles.Sync();

        var done = false;
        articles.Sync(new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = new Inline(_ =>
            {
                if (done)
                {
                    return;
                }

                // after the first batch: k00 … k09 are reached, the others are not
                done = true;
                Run(database, "UPDATE article SET hits = 500 WHERE id IN ('k03', 'k25'); DELETE FROM article WHERE id IN ('k05', 'k27'); "
                    + "UPDATE article SET title = NULL WHERE id = 'k15'; INSERT INTO article(id, title, hits) VALUES ('k155', 'wortneu', 7), ('k99', 'wortende', 8);");
                articles.RefreshMany(["k03", "k25", "k05", "k27", "k15", "k155", "k99"]).ShouldBe(4);
            }),
        });

        var hits = articles.Query("wort").Take(50).Execute().Hits;
        hits.Select(hit => hit.Key).ShouldBe(
            [.. Enumerable.Range(0, 30).Where(i => i is not (5 or 27 or 15)).Select(i => $"k{i:D2}"), "k155", "k99"], ignoreOrder: true);
        hits.Where(hit => hit.Weight == 500).Select(hit => hit.Key).ShouldBe(["k03", "k25"], ignoreOrder: true);
        articles.Count().ShouldBe(29);
        Count(database, "SELECT count(*) FROM lui_articles_fts;").ShouldBe(29, "one search entry for every entry");
        articles.Check().Problems.ShouldBeEmpty();
    }

    [Fact]
    public void A_table_without_a_rowid_can_hold_an_empty_key_and_a_blob_and_they_are_left_out()
    {
        using var database = new TestDatabase();
        Run(database, Articles(withoutRowId: true));
        Run(database, "INSERT INTO article(id, title) VALUES ('a', 'apfel'), ('', 'apfelsaft'), (x'0102', 'apfelkuchen');");
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);
        articles.CreateTriggers();
        Run(database, "UPDATE article SET hits = 3;");

        articles.Pending().ShouldBe(1, "only the row with a key leaves a note");
        var report = articles.Sync();

        report.Indexed.ShouldBe(1);
        report.KeyOutOfRange.ShouldBe(2);
        articles.Search("apfel").Hits.ShouldHaveSingleItem().Key.ShouldBe("a");
        articles.Check().Problems.ShouldBeEmpty();
    }

    [Fact]
    public void The_triggers_note_a_key_that_the_collation_of_its_column_takes_for_empty()
    {
        // round 2: under RTRIM a blank is equal to the empty text — and it is a key, because the primary key is binary
        using var database = new TestDatabase();
        Run(database, "CREATE TABLE article (id TEXT COLLATE RTRIM NOT NULL, title TEXT, hits INTEGER NOT NULL DEFAULT 0, rank INTEGER, PRIMARY KEY (id COLLATE BINARY));");
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);
        articles.CreateTriggers();

        Insert(database, (" ", "apfel", 1), ("b", "birne", 2));

        articles.Pending().ShouldBe(2);
        articles.ApplyPending().ShouldBe(2);
        articles.Search("apfel").Hits.ShouldHaveSingleItem().Key.ShouldBe(" ");
        articles.Check().Problems.ShouldBeEmpty();
    }

    [Fact]
    public void A_key_of_bytes_that_are_no_text_leaves_the_outbox()
    {
        // round 2: the reader gives such a key back changed, and a statement that binds it again finds no note to take out
        using var database = new TestDatabase();
        Run(database, Articles(withoutRowId: false));
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);
        articles.CreateTriggers();
        Run(database, "INSERT INTO article(id, title) VALUES (CAST(x'61ff' AS TEXT), 'apfel'), ('b', 'birne');");
        articles.Pending().ShouldBe(2);

        articles.ApplyPending().ShouldBe(2);

        articles.Pending().ShouldBe(0, "a note that stays would be read again by every ApplyPending, for ever");
        articles.Search("birne").Hits.ShouldHaveSingleItem().Key.ShouldBe("b");
        articles.Sync().Indexed.ShouldBe(2, "a sync reaches the row all the same");
        articles.Search("apfel").Hits.ShouldHaveSingleItem();
        articles.Pending().ShouldBe(0);
    }

    [Fact]
    public void An_outbox_of_more_keys_than_a_batch_is_applied_whole()
    {
        // round 3: the batch that leaves the outbox is the batch that was read — not one note more
        const int Rows = 1_500;
        using var database = new TestDatabase();
        Run(database, Articles(withoutRowId: true));
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);
        articles.CreateTriggers();
        Insert(database, [.. Enumerable.Range(0, Rows).Select(i => ($"k{i:D4}", (string?)$"wort{i:D4}", i))]);
        articles.Pending().ShouldBe(Rows);

        articles.ApplyPending().ShouldBe(Rows);

        articles.Pending().ShouldBe(0);
        articles.Count().ShouldBe(Rows);
        articles.Search("wort1499").Hits.ShouldHaveSingleItem().Key.ShouldBe("k1499");
        articles.Check().Problems.ShouldBeEmpty();
    }

    [Fact]
    public void A_null_key_is_refused_as_null()
    {
        using var database = new TestDatabase();
        Run(database, Articles(withoutRowId: true));
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);

        Should.Throw<ArgumentNullException>(() => articles.Refresh(null!));
        Should.Throw<ArgumentNullException>(() => articles.RefreshMany(["a", null!]));
    }

    // ---- what the table must be ----------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("CREATE TABLE article (id TEXT PRIMARY KEY COLLATE NOCASE, title TEXT, hits INTEGER, rank INTEGER);", "BINARY")]
    [InlineData("CREATE TABLE article (id TEXT PRIMARY KEY COLLATE NOCASE, title TEXT, hits INTEGER, rank INTEGER) WITHOUT ROWID;", "BINARY")]
    [InlineData("CREATE TABLE article (id TEXT NOT NULL, title TEXT, hits INTEGER, rank INTEGER, PRIMARY KEY (id COLLATE NOCASE));", "BINARY")]
    [InlineData("CREATE TABLE article (id TEXT, part TEXT, title TEXT, hits INTEGER, rank INTEGER, PRIMARY KEY (id, part));", "primary key")]
    [InlineData("CREATE TABLE article (id TEXT UNIQUE, title TEXT, hits INTEGER, rank INTEGER);", "primary key")]
    [InlineData("CREATE TABLE article (id INTEGER PRIMARY KEY, title TEXT, hits INTEGER, rank INTEGER);", "LuiLinkedIndexDefinition<long>")]
    public void A_table_whose_key_is_no_binary_text_primary_key_is_refused(string table, string named)
    {
        using var database = new TestDatabase();
        Run(database, table);
        using var catalog = database.Open();

        Should.Throw<LuiLinkedTableException>(() => catalog.Create(Definition)).Message.ShouldContain(named, Case.Sensitive);
        catalog.Indexes().ShouldBeEmpty("a refused table leaves no index behind");
    }

    [Fact]
    public void A_text_type_by_another_name_is_a_text_key()
    {
        using var database = new TestDatabase();
        Run(database, "CREATE TABLE article (id VARCHAR(26) NOT NULL, title TEXT, hits INTEGER, rank INTEGER, PRIMARY KEY (id));");
        Run(database, $"INSERT INTO article(id, title) VALUES ('{Ulid1}', 'apfel');");
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);

        articles.Sync().Indexed.ShouldBe(1);
        articles.Search("apfel").Hits.ShouldHaveSingleItem().Key.ShouldBe(Ulid1);
    }

    [Fact]
    public void A_table_with_a_text_key_is_not_linked_with_whole_number_keys()
    {
        using var database = new TestDatabase();
        Run(database, Articles(withoutRowId: false));
        using var catalog = database.Open();

        Should.Throw<LuiLinkedTableException>(() => catalog.Create(new LuiLinkedIndexDefinition<long>("articles", index => index.SingleWord().LinkTo("article", "id", "title"))))
            .Message.ShouldContain("LuiLinkedIndexDefinition<string>", Case.Sensitive);
    }

    [Fact]
    public void Create_with_another_key_type_under_the_same_name_is_a_mismatch_naming_the_key_type()
    {
        // review of pull request 309: the stored definition is compared before the table, which the new definition would not fit either
        using var database = new TestDatabase();
        Run(database, "CREATE TABLE article (id INTEGER PRIMARY KEY, title TEXT);");
        using var catalog = database.Open();
        catalog.Create(new LuiLinkedIndexDefinition<long>("articles", index => index.SingleWord().LinkTo("article", "id", "title")));

        Should.Throw<LuiDefinitionMismatchException>(
            () => catalog.Create(new LuiLinkedIndexDefinition<string>("articles", index => index.SingleWord().LinkTo("article", "id", "title"))))
            .Message.ShouldContain("differs in: keyType" + Environment.NewLine, Case.Sensitive);
        catalog.Indexes().ShouldHaveSingleItem().KeyType.ShouldBe(LuiKeyType.Long);
    }

    [Fact]
    public void Create_over_another_table_that_is_not_there_is_a_mismatch_naming_the_table()
    {
        // the reordering for every linked index, not only for text keys: the stored index is what is wrong, not the table of the new one
        using var database = new TestDatabase();
        Run(database, "CREATE TABLE article (id INTEGER PRIMARY KEY, title TEXT);");
        using var catalog = database.Open();
        catalog.Create(new LuiLinkedIndexDefinition<long>("articles", index => index.SingleWord().LinkTo("article", "id", "title")));

        Should.Throw<LuiDefinitionMismatchException>(
            () => catalog.Create(new LuiLinkedIndexDefinition<long>("articles", index => index.SingleWord().LinkTo("post", "id", "title"))))
            .Message.ShouldContain("differs in: link.table" + Environment.NewLine, Case.Sensitive);
    }

    [Fact]
    public void The_typo_dictionary_reads_the_texts_by_the_text_key()
    {
        using var database = new TestDatabase();
        Run(database, Articles(withoutRowId: true));
        Insert(database, ("a", "apfelkuchen", 5), ("b", "birnenkuchen", 3));
        using var catalog = database.Open();
        var articles = catalog.Create(new LuiLinkedIndexDefinition<string>(
            "articles", index => index.SingleWord().TypoTolerance().LinkTo("article", "id", "title", weight: "hits")));
        articles.Sync();
        articles.WarmUpTypoDictionary();

        articles.Search("apfelkuhcen").Hits.ShouldHaveSingleItem().Key.ShouldBe("a");
    }

    private static void Insert(TestDatabase database, params (string Id, string? Title, int Weight)[] rows)
    {
        using var connection = database.Connect();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO article(id, title, hits) VALUES ($id, $title, $hits);";
        var id = command.Parameters.Add("$id", SqliteType.Text);
        var title = command.Parameters.Add("$title", SqliteType.Text);
        var hits = command.Parameters.Add("$hits", SqliteType.Integer);
        foreach (var row in rows)
        {
            id.Value = row.Id;
            title.Value = (object?)row.Title ?? DBNull.Value;
            hits.Value = row.Weight;
            command.ExecuteNonQuery();
        }
    }

    private static long Count(TestDatabase database, string sql)
    {
        using var connection = database.Connect();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)command.ExecuteScalar()!;
    }

    /// <summary>A progress that runs on the thread of the sync, right where it is told.</summary>
    private sealed class Inline(Action<LuiSyncReport> action) : IProgress<LuiSyncReport>
    {
        public void Report(LuiSyncReport value) => action(value);
    }

    /// <summary>The document ids of the entries, by key — LUI's own table of the index.</summary>
    private static Dictionary<string, long> DocIds(TestDatabase database)
    {
        using var connection = database.Connect();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT key, doc_id FROM lui_articles_entries;";
        using var reader = command.ExecuteReader();
        var ids = new Dictionary<string, long>(StringComparer.Ordinal);
        while (reader.Read())
        {
            ids[reader.GetString(0)] = reader.GetInt64(1);
        }

        return ids;
    }
}
