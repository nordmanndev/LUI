using Shouldly;

namespace Nordmann.LUI.Integration.Tests.Embedded;

/// <summary>
/// The merge of the search index of an <c>Embedded</c> index (ADR-0093, issue #337): at the end of a sync that changed something and in
/// <c>Optimize()</c>, down to one segment, in steps — each step in a transaction of its own, with the write lock taken for that step only.
/// </summary>
public sealed class EmbeddedMergeTests
{
    private const string Segments = "SELECT count(DISTINCT segid) FROM lui_words_fts_idx";

    /// <summary>The pages of the search index: its blocks are one page each.</summary>
    private const string SearchIndexPages = "SELECT count(*) FROM lui_words_fts_data";

    [Fact]
    public void The_merge_of_a_sync_runs_in_steps_each_in_a_transaction_of_its_own()
    {
        var source = Source(3_000);
        var steps = new List<string>();
        using (var database = new TestDatabase())
        using (var catalog = database.Open())
        {
            catalog.Database.MergePages = 1;
            catalog.Database.AfterSyncTransaction = steps.Add;

            var report = Words(catalog).Sync(source, new LuiSyncOptions { BatchSize = 500 });

            report.Merged.ShouldBeTrue();
            report.Batches.ShouldBe(6);
            database.Scalar<long>(Segments).ShouldBe(1, "the merge goes down to one segment, as optimize does");
        }

        steps.ShouldAllBe(phase => phase == "merge");
        steps.Count.ShouldBeGreaterThan(2, "one page per step: the merge of six segments is several transactions");

        var fewer = new List<string>();
        using (var database = new TestDatabase())
        using (var catalog = database.Open())
        {
            catalog.Database.AfterSyncTransaction = fewer.Add;
            Words(catalog).Sync(source, new LuiSyncOptions { BatchSize = 500 });
            database.Scalar<long>(Segments).ShouldBe(1);
        }

        fewer.Count.ShouldBeLessThan(steps.Count, "with the pages of a step at their default the same merge takes fewer steps");
        fewer.Count.ShouldBeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public void A_sync_that_changed_one_entry_merges_its_segment_and_the_merged_index_into_one()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Database.MergePages = 4;
        var words = Words(catalog);
        var source = Source(2_000);
        words.Sync(source, new LuiSyncOptions { BatchSize = 100 });
        database.Scalar<long>(Segments).ShouldBe(1, "the first sync merged down to one segment");

        // one changed entry is one small segment on level 0 beside the merged index on a higher level: every segment that is left is
        // one more look-up for every query (ADR-0093, the measurement)
        source[6] = new LuiEntry<long>(7, "torte");
        var report = words.Sync(source, new LuiSyncOptions { BatchSize = 100 });

        report.Changed.ShouldBe(1);
        report.Merged.ShouldBeTrue();
        database.Scalar<long>(Segments).ShouldBe(1, "the second sync merged the two levels into one segment");
        words.Search("torte").Hits.Select(hit => hit.Key).ShouldBe([7L]);
    }

    [Fact]
    public void No_step_of_the_merge_writes_more_than_a_part_of_the_search_index_to_the_log()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var words = Words(catalog);
        var source = Source(20_000);
        words.Sync(source, new LuiSyncOptions { BatchSize = 5_000 });
        var searchIndex = database.Scalar<long>(SearchIndexPages);
        searchIndex.ShouldBeGreaterThan(200, "the search index is large enough for a merge of many steps");
        var pageSize = database.Scalar<long>("PRAGMA page_size");

        catalog.Database.MergePages = 16;
        var logs = new List<long>();
        catalog.Database.AfterSyncTransaction = _ =>
        {
            // what the step and whatever came before it wrote to the write-ahead log, in pages; then the log is given back, so that the
            // next number is the next step's alone
            logs.Add(new FileInfo(database.FilePath + "-wal").Length / pageSize);
            Checkpoint(database);
        };
        Checkpoint(database);
        source[6] = new LuiEntry<long>(7, "torte");

        words.Sync(source, new LuiSyncOptions { BatchSize = 5_000 });

        // one optimize writes the whole search index in one transaction (issue #337: 14.7 MB of log for one changed entry beside a
        // search index of 14.5 MB); a step writes about its pages, and the pages FTS5 needs around them
        logs.Count.ShouldBeGreaterThan(8, "the search index is merged in many steps");
        logs.Max().ShouldBeLessThan(searchIndex / 4, $"no step writes a large part of the search index ({searchIndex} pages) to the log");
        database.Scalar<long>(Segments).ShouldBe(1);
        words.Search("torte").Hits.Select(hit => hit.Key).ShouldBe([7L]);
    }

    [Fact]
    public void A_write_of_another_thread_between_the_steps_of_the_merge_gets_the_lock_and_the_merge_ends()
    {
        using var database = new TestDatabase();

        // a write that found the lock held for the whole merge would give up after this
        using var catalog = database.Open(new LuiCatalogOptions { Pragmas = new LuiPragmas { BusyTimeout = TimeSpan.FromSeconds(10) } });
        catalog.Database.MergePages = 16;
        var words = Words(catalog);
        var steps = 0;
        var written = new List<long>();
        catalog.Database.AfterSyncTransaction = _ =>
        {
            // a segment that another writer commits would start a negative merge over (ADR-0077): an application that writes more
            // often than the merge needs steps would keep the sync from ever ending
            steps++;
            steps.ShouldBeLessThan(5_000, "the steps after the first go on with the merge instead of starting it over");
            if (steps % 5 == 0)
            {
                var key = 100_000L + steps;
                var write = Task.Run(() => words.Upsert(new LuiEntry<long>(key, $"torte{steps}")), TestContext.Current.CancellationToken);
#pragma warning disable xUnit1031 // the seam is synchronous: it runs on the thread of the sync, outside the write lock
                write.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue("the write lock is free between two steps");
#pragma warning restore xUnit1031
                written.Add(key);
            }
        };

        words.Sync(Source(20_000), new LuiSyncOptions { BatchSize = 2_000 });

        written.Count.ShouldBeGreaterThan(1, "the merge took enough steps for writes between them");
        database.Scalar<long>(Segments)
            .ShouldBeLessThanOrEqualTo(4, "the merged index and a few small segments of the writes, not the dozen that restarts leave");
        words.Search("torte5").Hits.Select(hit => hit.Key).ShouldContain(100_005L, "a write beside the merge is in the index");
        words.Check().IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void A_merge_that_a_write_leaves_fewer_segments_beside_than_it_merges_is_gone_on_with_to_its_end()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Database.MergePages = 4;
        var words = Words(catalog);
        var steps = 0;
        catalog.Database.AfterSyncTransaction = _ =>
        {
            // seventeen batches leave a segment on each of two levels: the first step puts both into one merge, and the two segments of
            // the writes on level 0 are as many — with FTS5's own 'usermerge' (4) a step takes the lower level, finds it too small and
            // says nothing left in the middle of the merge (ADR-0077, the fourth review of #315)
            steps++;
            if (steps <= 2)
            {
                words.Upsert(new LuiEntry<long>(100_000 + steps, $"torte{steps}"));
            }
        };

        words.Sync(Source(3_400), new LuiSyncOptions { BatchSize = 200 });

        database.Scalar<long>(Segments)
            .ShouldBeLessThanOrEqualTo(2, "the merge went on to its end: the merged index and at most one segment of the writes beside it");
        words.Search("torte1").Hits.Select(hit => hit.Key).ShouldContain(100_001L);
    }

    [Fact]
    public void A_sync_cancelled_in_its_merge_has_written_every_entry_and_Optimize_merges_the_rest()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Database.MergePages = 1;
        var words = Words(catalog);
        var source = Source(3_000);
        using var cancellation = new CancellationTokenSource();
        var steps = 0;
        catalog.Database.AfterSyncTransaction = _ =>
        {
            if (++steps == 2)
            {
                cancellation.Cancel();
            }
        };

        Should.Throw<OperationCanceledException>(() => words.Sync(source, new LuiSyncOptions { BatchSize = 500 }, cancellation.Token));

        steps.ShouldBe(2, "the merge ends before its next step");
        words.Count().ShouldBe(3_000, "every batch of the sync is committed");
        database.Scalar<long>(Segments).ShouldBeGreaterThan(1, "the merge is not through");
        words.Check().IsHealthy.ShouldBeTrue("a merge that ended early leaves an index that is whole");
        words.Check(source).IsHealthy.ShouldBeTrue();
        words.Search(source[0].Text).Hits.ShouldNotBeEmpty();

        catalog.Database.AfterSyncTransaction = null;
        words.Optimize();

        database.Scalar<long>(Segments).ShouldBe(1, "Optimize() goes on to one segment");
        words.Check(source).IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void Optimize_merges_in_steps_down_to_one_segment()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var words = Words(catalog);
        var source = Source(3_000);
        foreach (var chunk in source.Chunk(500))
        {
            words.UpsertMany(chunk);
        }

        database.Scalar<long>(Segments).ShouldBeGreaterThan(1, "six batches left more than one segment");
        catalog.Database.MergePages = 1;
        var steps = new List<string>();
        catalog.Database.AfterSyncTransaction = steps.Add;

        words.Optimize();

        steps.ShouldAllBe(phase => phase == "merge");
        steps.Count.ShouldBeGreaterThan(2, "one page per step: the merge is several transactions");
        database.Scalar<long>(Segments).ShouldBe(1);
        words.Check(source).IsHealthy.ShouldBeTrue();

        steps.Clear();
        words.Optimize();
        steps.Count.ShouldBe(1, "an index of one segment has nothing to merge: one step finds that out");
        database.Scalar<long>(Segments).ShouldBe(1);
    }

    private static LuiEmbeddedIndex<long> Words(LuiCatalog catalog) =>
        catalog.Create(new LuiIndexDefinition<long>("words", index => index.SingleWord()));

    /// <summary>Entries with texts of their own, so that the search index has many terms and many pages.</summary>
    private static List<LuiEntry<long>> Source(int count)
    {
        var random = new Random(337);
        return
        [
            .. Enumerable.Range(1, count).Select(i =>
            {
                var letters = new char[9];
                for (var at = 0; at < letters.Length; at++)
                {
                    letters[at] = (char)('a' + random.Next(26));
                }

                return new LuiEntry<long>(i, new string(letters)) { Weight = random.Next(1_000) };
            }),
        ];
    }

    private static void Checkpoint(TestDatabase database)
    {
        using var connection = database.Connect();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
        using var reader = command.ExecuteReader();
        reader.Read().ShouldBeTrue();
        reader.GetInt64(0).ShouldBe(0, "nothing reads or writes the file between two steps: the checkpoint is not kept out");
    }
}
