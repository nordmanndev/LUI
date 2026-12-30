using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;
using Nordmann.LUI.Storage;
using Shouldly;
using static Nordmann.LUI.Integration.Tests.Linked.LinkedTable;

namespace Nordmann.LUI.Integration.Tests.Linked;

/// <summary>
/// A linked index with text keys while a sync runs beside the application (issue #267, step 3; ADR-0080, ADR-0077): what a refresh, the
/// triggers and <c>ApplyPending</c> write between two batches, rows that are deleted or lose their text, keys that move from a range the
/// sync is done with into one it has still to come to and back, and a sync that is cancelled. The cases of the sync in batches
/// (<c>LinkedSyncBatchTests</c> and its neighbours) for whole numbers, with the ranges of text keys — and the document ids, which a whole-number index does not have.
/// <para>
/// The table holds the keys <c>k00</c> … <c>k29</c>; a sync in batches of ten takes <c>k00</c> … <c>k09</c> first, so after the first
/// batch a key before <c>k10</c> is in a range that is done and a key after <c>k19</c> in one that is still to come.
/// </para>
/// </summary>
public sealed class LinkedTextKeyBesideSyncTests
{
    private const int Rows = 30;

    private static readonly LuiLinkedIndexDefinition<string> Definition =
        new("articles", index => index.SingleWord().LinkTo("article", "id", "title", weight: "hits"));

    private static readonly LuiQueryOptions Everything = new() { MaxResults = 1_000 };

    // ---- what a refresh writes beside the sync ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_row_that_a_refresh_wrote_in_a_range_the_sync_is_done_with_stays_when_the_old_generation_is_removed(bool withoutRowId)
    {
        using var database = Filled(withoutRowId);
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);
        articles.Sync();

        articles.Sync(InBatches(afterTheFirst: () =>
        {
            // before every key of the table: its range is done, and no batch of this sync will see it
            Insert(database, ("a", "frisch", 5));
            articles.Refresh("a").ShouldBeTrue();
        }));

        articles.Search("frisch").Hits.ShouldHaveSingleItem().Key.ShouldBe("a", "the entry carries the generation of the sync beside which it was written");
        articles.Count().ShouldBe(Rows + 1);
        articles.Check().Problems.ShouldBeEmpty();
    }

    [Fact]
    public void A_row_that_a_refresh_wrote_in_a_range_still_to_come_and_that_is_gone_before_its_batch_is_gone_after_the_sync()
    {
        // the entries a refresh wrote are not "reached by the sync": the batch of their range must take them out
        using var database = Filled();
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);
        articles.Sync();

        articles.Sync(InBatches(afterTheFirst: () =>
        {
            articles.RefreshMany(["k25", "k26"]).ShouldBe(2);
            Run(database, "DELETE FROM article WHERE id = 'k25'; UPDATE article SET title = NULL WHERE id = 'k26';");
        }));

        articles.Count().ShouldBe(Rows - 2);
        articles.Search("kuchen25").Hits.ShouldBeEmpty();
        articles.Search("kuchen26").Hits.ShouldBeEmpty();
        Scalar(database, "SELECT count(*) FROM lui_articles_fts_docsize").ShouldBe(Rows - 2, "and no search entry is left behind");
        articles.Check().Problems.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(1, "generation")]
    [InlineData(9, "generation generation")]
    [InlineData(10, "key generation")]
    [InlineData(15, "key generation")]
    public void A_batch_drops_what_a_refresh_wrote_beside_the_sync_with_the_statements_that_read_fewer_entries(int refreshed, string expected)
    {
        // issue #430: the statements that go through the index on the generation read every entry written beside the sync, the ones
        // that go through the index on the key every entry of the range of the batch — ten here. A batch counts the entries written
        // beside the sync and runs the pair that reads fewer, and neither when there is none. The expectation names the pair of the
        // second batch (ten rows from k10 on: to k21, as two are gone) and of the third, which finds what the second did not take over
        using var database = Filled();
        using var catalog = database.Open();
        var ran = new ConcurrentQueue<string>();
        catalog.Database.Seams.CommandCounter = new CommandCounter { Running = command => ran.Enqueue(command.CommandText) };
        var articles = catalog.Create(Definition);
        articles.Sync();
        ran.Clear();

        // the rows from k15 on are refreshed after the first batch (k00 … k09); the first two of them are gone before their batch
        var keys = Enumerable.Range(15, refreshed).Select(i => $"k{i:D2}").ToArray();
        articles.Sync(InBatches(afterTheFirst: () =>
        {
            articles.RefreshMany(keys).ShouldBe(refreshed);
            Run(database, "DELETE FROM article WHERE id IN ('k15', 'k16');");
        }));

        // the statement on the search index, then the one on the entries: a pair for every batch that ran one
        var drops = ran.Where(sql => sql.Contains("-$gen", StringComparison.Ordinal) && sql.StartsWith("DELETE FROM lui_articles_", StringComparison.Ordinal))
            .Select(sql => sql.Contains("+s.sync_generation", StringComparison.Ordinal) || sql.Contains("+sync_generation", StringComparison.Ordinal) ? "key" : "generation")
            .ToList();
        (drops.Count % 2).ShouldBe(0);
        drops.Where((_, i) => i % 2 == 0).ShouldBe(drops.Where((_, i) => i % 2 == 1), "the two statements of a batch are of one pair");
        string.Join(' ', drops.Where((_, i) => i % 2 == 0)).ShouldBe(expected);

        // and whichever pair ran, the two rows that are gone are gone from the index
        articles.Count().ShouldBe(Rows - 2);
        articles.Search("kuchen15").Hits.ShouldBeEmpty();
        articles.Search("kuchen16").Hits.ShouldBeEmpty();
        Scalar(database, "SELECT count(*) FROM lui_articles_fts_docsize").ShouldBe(Rows - 2, "and no search entry is left behind");
        articles.Check().Problems.ShouldBeEmpty();
    }

    [Fact]
    public void A_row_that_ApplyPending_wrote_in_a_range_still_to_come_and_that_is_deleted_before_its_batch_keeps_the_note_of_its_delete()
    {
        using var database = Filled();
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);
        articles.CreateTriggers();
        articles.Sync();

        articles.Sync(InBatches(afterTheFirst: () =>
        {
            Run(database, "UPDATE article SET title = 'frisch' WHERE id = 'k25';");
            articles.ApplyPending().ShouldBe(1);
            Run(database, "DELETE FROM article WHERE id = 'k25';");
        }));

        articles.Pending().ShouldBe(1, "the delete is noted, and no batch wrote an entry for the row that would forget the note");
        articles.ApplyPending().ShouldBe(1);
        articles.Count().ShouldBe(Rows - 1);
        articles.Search("frisch").Hits.ShouldBeEmpty();
        articles.Check().Problems.ShouldBeEmpty();
    }

    // ---- rows that are deleted, keys that move -----------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_row_deleted_during_the_sync_is_gone_after_ApplyPending_or_after_the_next_sync(bool withTriggers)
    {
        using var database = Filled();
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);
        if (withTriggers)
        {
            articles.CreateTriggers();
        }

        articles.Sync();

        // k03 is in the range the first batch did; k25 is in one that is still to come
        articles.Sync(InBatches(afterTheFirst: () => Run(database, "DELETE FROM article WHERE id IN ('k03', 'k25');")));

        articles.Search("kuchen25").Hits.ShouldBeEmpty("the batch of its range did not find the row, and its old entry went with the old generation");
        if (withTriggers)
        {
            articles.Pending().ShouldBe(2, "the triggers noted both");
            articles.ApplyPending().ShouldBe(2);
        }
        else
        {
            articles.Check().Extra.ShouldBe(1, "the entry of k03 is in a range that was done, and nothing noted the delete");
            articles.Sync();
        }

        articles.Search("kuchen03", Everything).Hits.ShouldBeEmpty();
        articles.Count().ShouldBe(Rows - 2);
        articles.Check().Problems.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_key_that_moves_between_a_range_that_is_done_and_one_still_to_come_is_found_where_it_is(bool withTriggers)
    {
        using var database = Filled();
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);
        if (withTriggers)
        {
            articles.CreateTriggers();
        }

        articles.Sync();
        var before = DocIds(database);

        articles.Sync(InBatches(afterTheFirst: () =>
            Run(database, "UPDATE article SET id = 'k95' WHERE id = 'k05'; UPDATE article SET id = 'a25' WHERE id = 'k25';")));

        // forwards: the last batch finds k95. Backwards: no batch comes back for a25, and the entry of k05 was written by the first batch
        articles.Search("kuchen05").Hits.Select(hit => hit.Key).Contains("k95", StringComparer.Ordinal).ShouldBeTrue();
        if (withTriggers)
        {
            articles.Pending().ShouldBe(3, "k05, k25 and a25 — the batch that wrote k95 took its note out");
            articles.ApplyPending().ShouldBe(3);
        }
        else
        {
            var check = articles.Check();
            (check.Missing, check.Extra).ShouldBe((1L, 1L), "a25 is missing and k05 is left over until the next sync");
            articles.Sync();
        }

        articles.Search("kuchen05").Hits.ShouldHaveSingleItem().Key.ShouldBe("k95");
        articles.Search("kuchen25").Hits.ShouldHaveSingleItem().Key.ShouldBe("a25");
        articles.Count().ShouldBe(Rows);
        articles.Check().Problems.ShouldBeEmpty();

        var after = DocIds(database);
        after.Where(entry => before.ContainsKey(entry.Key)).ShouldAllBe(entry => before[entry.Key] == entry.Value, "every key that stayed keeps its document id");
    }

    // ---- a sync that is cancelled ------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_cancelled_sync_deletes_no_entry_of_the_previous_generation_and_the_next_one_keeps_the_document_ids(bool withoutRowId)
    {
        using var database = Filled(withoutRowId);
        using var catalog = database.Open();
        var articles = catalog.Create(Definition);
        articles.Sync();
        var before = DocIds(database);
        Run(database, "DELETE FROM article WHERE id < 'k05'; UPDATE article SET hits = 500 WHERE id IN ('k07', 'k27');");
        using var cancellation = new CancellationTokenSource();

        Should.Throw<OperationCanceledException>(() => articles.Sync(InBatches(afterTheFirst: cancellation.Cancel), cancellation.Token));

        Scalar(database, "SELECT count(*) FROM lui_articles_entries").ShouldBe(Rows, "the entries whose rows are gone are removed at the end of a complete sync — not before");
        Scalar(database, "SELECT count(*) FROM lui_articles_entries WHERE sync_generation = 2").ShouldBe(10, "the first batch is k05 … k14: they carry the new generation");
        Scalar(database, "SELECT count(*) FROM lui_articles_fts_docsize").ShouldBe(Rows, "and the search index loses no entry either");
        articles.Search("kuchen07").Hits.ShouldHaveSingleItem().Weight.ShouldBe(500, "the batch that was committed stays");
        articles.Search("kuchen27").Hits.ShouldHaveSingleItem().Weight.ShouldBe(27, "the batch of k27 did not run");
        articles.NeedsInitialSync.ShouldBeFalse("the first complete sync cleared it, and a cancelled one does not set it again");

        articles.Sync();

        Scalar(database, "SELECT count(*) FROM lui_articles_entries").ShouldBe(Rows - 5);
        Scalar(database, "SELECT count(DISTINCT sync_generation) FROM lui_articles_entries").ShouldBe(1);
        articles.Search("kuchen27").Hits.ShouldHaveSingleItem().Weight.ShouldBe(500);
        DocIds(database).ShouldAllBe(entry => before[entry.Key] == entry.Value, "a sync updates in place: no key that stayed got a new document id");
        articles.Check().Problems.ShouldBeEmpty();
    }

    // ---- helpers -----------------------------------------------------------------------------------------------------------------------

    /// <summary>The table with the keys <c>k00</c> … <c>k29</c>, the texts <c>kuchen00</c> … and the weights 0 … 29.</summary>
    private static TestDatabase Filled(bool withoutRowId = false)
    {
        var database = new TestDatabase();
        Run(database, $"CREATE TABLE article (id TEXT PRIMARY KEY, title TEXT, hits INTEGER NOT NULL DEFAULT 0){(withoutRowId ? " WITHOUT ROWID" : string.Empty)};");
        Insert(database, [.. Enumerable.Range(0, Rows).Select(i => ($"k{i:D2}", (string?)$"kuchen{i:D2}", i))]);
        return database;
    }

    /// <summary>A sync in batches of ten that runs <paramref name="afterTheFirst"/> once, between the first batch and the second.</summary>
    private static LuiSyncOptions InBatches(Action afterTheFirst)
    {
        var done = false;
        return new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = new Inline(report =>
            {
                if (report.Batches == 1 && !report.Merged && !done)
                {
                    done = true;
                    afterTheFirst();
                }
            }),
        };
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

    private static long Scalar(TestDatabase database, string sql) => database.Scalar<long>(sql);

    /// <summary>A progress that runs on the thread of the sync, right where it is told.</summary>
    private sealed class Inline(Action<LuiSyncReport> action) : IProgress<LuiSyncReport>
    {
        public void Report(LuiSyncReport value) => action(value);
    }
}
