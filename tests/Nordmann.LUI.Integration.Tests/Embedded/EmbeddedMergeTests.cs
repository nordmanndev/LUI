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
            catalog.Database.Seams.MergePages = 1;
            catalog.Database.Seams.AfterSyncTransaction = steps.Add;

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
            catalog.Database.Seams.AfterSyncTransaction = fewer.Add;
            Words(catalog).Sync(source, new LuiSyncOptions { BatchSize = 500 });
            database.Scalar<long>(Segments).ShouldBe(1);
        }

        fewer.Count.ShouldBeLessThan(steps.Count, "with the pages of a step at their default the same merge takes fewer steps");
        Nordmann.LUI.Indexes.EmbeddedMerge.DefaultPages.ShouldBe(1_024, "about 4 MB, the size from which SQLite checkpoints the log on its own (ADR-0093)");
        fewer.Count.ShouldBeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public void A_sync_that_changed_one_entry_merges_its_segment_and_the_merged_index_into_one()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Database.Seams.MergePages = 4;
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

        catalog.Database.Seams.MergePages = 16;
        var logs = new List<long>();
        catalog.Database.Seams.AfterSyncTransaction = _ =>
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
        catalog.Database.Seams.MergePages = 16;
        var words = Words(catalog);
        var steps = 0;
        var written = new List<long>();
        catalog.Database.Seams.AfterSyncTransaction = _ =>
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
    public void A_merge_of_two_segments_that_two_writes_come_beside_is_gone_on_with_to_its_end()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var words = Words(catalog);
        var source = Source(20_000);
        words.Sync(source, new LuiSyncOptions { BatchSize = 5_000 });
        database.Scalar<long>(Segments).ShouldBe(1);
        catalog.Database.Seams.MergePages = 4;
        var steps = 0;
        catalog.Database.Seams.AfterSyncTransaction = _ =>
        {
            // the merge is one of two segments, the merged index and the one of the changed entry; the two segments of the writes on
            // level 0 are as many — with FTS5's own 'usermerge' (4) a step takes the lower level, finds it too small and says nothing
            // left in the middle of the merge (ADR-0077, the fourth review of #315)
            steps++;
            if (steps <= 2)
            {
                words.Upsert(new LuiEntry<long>(100_000 + steps, $"torte{steps}"));
            }
        };
        source[6] = new LuiEntry<long>(7, "torte");

        words.Sync(source, new LuiSyncOptions { BatchSize = 5_000 });

        steps.ShouldBeGreaterThan(10, "the merge of the index took many steps after the two writes");
        database.Scalar<long>(Segments)
            .ShouldBeLessThanOrEqualTo(2, "the merge went on to its end: the merged index and the segment of the two writes beside it");
        words.Search("torte1").Hits.Select(hit => hit.Key).ShouldContain(100_001L);
    }

    [Theory]
    [InlineData(1_024)]
    [InlineData(8_192)]
    [InlineData(65_536)]
    public void A_merge_goes_to_its_end_in_a_file_of_any_page_size(int pageSize)
    {
        // the file is the application's, and so is its page size. What FTS5 counts in a step are leaves of a segment of about 4,050
        // bytes, not pages of the file: a page of 64 KB holds sixteen of them, and a merge that gave itself the steps of the pages
        // of the file ended before it was through, with no writer beside it (review of #337, round 2)
        using var database = new TestDatabase();
        using (var connection = database.Connect())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = $"PRAGMA page_size = {pageSize}; CREATE TABLE app(id INTEGER PRIMARY KEY);";
            command.ExecuteNonQuery();
        }

        database.Scalar<long>("PRAGMA page_size").ShouldBe(pageSize);
        using var catalog = database.Open();
        catalog.Database.Seams.MergePages = 16;
        var words = Words(catalog);
        var source = Source(30_000);

        words.Sync(source, new LuiSyncOptions { BatchSize = 1_000 }).Merged.ShouldBeTrue();

        database.Scalar<long>(Segments).ShouldBe(1, "the merge of thirty batches went to its end");
        source[6] = new LuiEntry<long>(7, "torte");
        words.Sync(source, new LuiSyncOptions { BatchSize = 1_000 }).Merged.ShouldBeTrue();
        database.Scalar<long>(Segments).ShouldBe(1, "and so did the merge of one changed entry");
        words.Check(source).IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void A_merge_goes_to_its_end_when_the_search_index_is_a_large_part_of_the_file()
    {
        // the most steps of a merge are those of the bytes of the whole file. A multi-word index is where that is closest to what
        // the merge needs: its search index, with a position for every word, is nearly half of the file
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Database.Seams.MergePages = 4;
        var steps = 0;
        catalog.Database.Seams.AfterSyncTransaction = phase => steps += string.Equals(phase, Nordmann.LUI.Indexes.EmbeddedMerge.Phase, StringComparison.Ordinal) ? 1 : 0;
        var titles = catalog.Create(new LuiIndexDefinition<long>("words", index => index.MultiWord()));
        var words = Source(4_000);
        List<LuiEntry<long>> source =
        [
            .. Enumerable.Range(1, 6_000).Select(i => new LuiEntry<long>(i, string.Join(' ', Enumerable.Range(0, 12).Select(w => words[((i * 31) + (w * 977)) % words.Count].Text)))),
        ];

        titles.Sync(source, new LuiSyncOptions { BatchSize = 500 }).Merged.ShouldBeTrue();

        database.Scalar<long>(Segments).ShouldBe(1, "the merge went to its end");
        var file = database.Scalar<long>("PRAGMA page_count");
        database.Scalar<long>(SearchIndexPages).ShouldBeGreaterThan(file / 3, "the search index is a large part of the file");
        steps.ShouldBeGreaterThan((int)(file / 4 / 4) + 16, "and the merge took more than a quarter of the steps that the file allows");
    }

    [Fact]
    public void A_sync_that_is_cancelled_while_it_merges_ends_merged()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Database.Seams.MergePages = 1;
        var words = Words(catalog);
        var source = Source(3_000);
        using var cancellation = new CancellationTokenSource();
        var steps = 0;
        catalog.Database.Seams.AfterSyncTransaction = _ =>
        {
            if (++steps == 2)
            {
                cancellation.Cancel();
            }
        };

        // the batches are through: with one optimize the sync ended merged, and it does so in steps. A sync that gave up here would
        // leave its segments for good — the same source again changes nothing, and a sync that changes nothing merges nothing
        var report = words.Sync(source, new LuiSyncOptions { BatchSize = 500 }, cancellation.Token);

        report.Merged.ShouldBeTrue();
        steps.ShouldBeGreaterThan(2, "the merge went on after the token was cancelled");
        database.Scalar<long>(Segments).ShouldBe(1);
        words.Check(source).IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void A_merge_that_fails_between_two_steps_leaves_an_index_that_is_whole_and_Optimize_merges_the_rest()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Database.Seams.MergePages = 1;
        var words = Words(catalog);
        var source = Source(3_000);
        var steps = 0;
        catalog.Database.Seams.AfterSyncTransaction = _ =>
        {
            if (++steps == 2)
            {
                // what a step does that finds the file or the write lock busy for the whole busy timeout (ADR-0092)
                throw new InvalidOperationException("the step after this one fails");
            }
        };

        Should.Throw<InvalidOperationException>(() => words.Sync(source, new LuiSyncOptions { BatchSize = 500 }));

        words.Count().ShouldBe(3_000, "every batch of the sync is committed");
        database.Scalar<long>(Segments).ShouldBeGreaterThan(1, "the merge is not through");
        words.Check().IsHealthy.ShouldBeTrue("a merge that ended early leaves an index that is whole");
        words.Check(source).IsHealthy.ShouldBeTrue();
        words.Search(source[0].Text).Hits.ShouldNotBeEmpty();
        words.Sync(source, new LuiSyncOptions { BatchSize = 500 }).Merged.ShouldBeFalse("a sync that changes nothing merges nothing");

        // the merge that was left half done is gone on with: the segment it writes into is one of those the next merge begins with
        steps = 2;
        words.Optimize();

        database.Scalar<long>(Segments).ShouldBe(1, "Optimize() goes on to one segment");
        words.Check(source).IsHealthy.ShouldBeTrue();
    }

    [Theory]
    [Trait("Category", "Timing")]
    [InlineData(2)]
    [InlineData(4)]
    public async Task A_merge_ends_while_threads_write_single_entries_without_a_pause(int writers)
    {
        using var database = new TestDatabase();
        using var catalog = database.Open(new LuiCatalogOptions { Pragmas = new LuiPragmas { BusyTimeout = TimeSpan.FromMinutes(1) } });
        var words = Words(catalog);
        var source = Source(20_000);
        words.Sync(source, new LuiSyncOptions { BatchSize = 2_000 });
        var file = database.Scalar<long>("PRAGMA page_count");
        catalog.Database.Seams.MergePages = 16;
        var steps = 0;
        catalog.Database.Seams.AfterSyncTransaction = _ => Interlocked.Increment(ref steps);

        // the write lock goes to the threads in the order they asked (ADR-0092): with two writers and more, two writes are committed
        // between any two steps of the merge. Each is a small segment, two of them are work for a step with usermerge 2 — a merge
        // that ended only with a step that found nothing left did not end while they wrote (review of #337)
        using var stop = new CancellationTokenSource();
        var written = 0;
        var writing = Enumerable.Range(0, writers).Select(writer => Task.Run(
            () =>
            {
                for (var i = 0; !stop.IsCancellationRequested; i++)
                {
                    words.Upsert(new LuiEntry<long>(1_000_000L * (writer + 1) + i, $"torte{writer}x{i}"));
                    Interlocked.Increment(ref written);
                }
            },
            TestContext.Current.CancellationToken)).ToArray();
        try
        {
            await Written(() => Volatile.Read(ref written) >= writers * 4, writing);

            source[6] = new LuiEntry<long>(7, "torte");
            var sync = Task.Run(() => words.Sync(source, new LuiSyncOptions { BatchSize = 2_000 }), TestContext.Current.CancellationToken);
            (await sync.WaitAsync(TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken)).Merged.ShouldBeTrue();
            var afterSync = Volatile.Read(ref steps);

            // a step writes at least its number of leaves of about 4,050 bytes, and the merge of the search index writes no more of
            // them than the index holds: after the steps that the bytes of the whole file take, and sixteen more, the merge is
            // through — the number does not grow with the time the writers write (the pages of this file are 4,096 bytes)
            afterSync.ShouldBeLessThanOrEqualTo((int)(2 * file / 16) + 16, $"the merge beside a file of {file} pages ended");

            var optimize = Task.Run(() => words.Optimize(), TestContext.Current.CancellationToken);
            await optimize.WaitAsync(TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken);
            (Volatile.Read(ref steps) - afterSync).ShouldBeLessThanOrEqualTo((int)(2 * file / 16) + 16, "the file grew by what the writers wrote, and not to twice its size");
        }
        finally
        {
            // a writer that failed is not allowed to cover what the test found: its exception is looked at after the assertions
            await stop.CancelAsync();
            await Task.WhenAll(writing).ContinueWith(_ => { }, TestContext.Current.CancellationToken, TaskContinuationOptions.None, TaskScheduler.Default);
        }

        writing.ShouldAllBe(writer => writer.IsCompletedSuccessfully, "every writer wrote until it was told to stop");

        words.Search("torte").Hits.Select(hit => hit.Key).ShouldContain(7L);
        words.Check().IsHealthy.ShouldBeTrue();
        catalog.Database.Seams.AfterSyncTransaction = null;
        words.Optimize();
        database.Scalar<long>(Segments).ShouldBe(1, "with the writers gone the merge leaves one segment");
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
        catalog.Database.Seams.MergePages = 1;
        var steps = new List<string>();
        catalog.Database.Seams.AfterSyncTransaction = steps.Add;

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

    [Fact]
    [Trait("Category", "Timing")]
    public async Task A_merge_that_goes_on_with_one_left_half_done_ends_while_threads_write()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open(new LuiCatalogOptions { Pragmas = new LuiPragmas { BusyTimeout = TimeSpan.FromMinutes(1) } });
        var words = Words(catalog);
        var source = Source(20_000);
        catalog.Database.Seams.MergePages = 16;
        var steps = 0;
        catalog.Database.Seams.AfterSyncTransaction = _ =>
        {
            if (Interlocked.Increment(ref steps) == 3)
            {
                throw new InvalidOperationException("the step after this one fails");
            }
        };
        Should.Throw<InvalidOperationException>(() => words.Sync(source, new LuiSyncOptions { BatchSize = 2_000 }));
        var file = database.Scalar<long>("PRAGMA page_count");

        // FTS5 goes on with the merge that was left half done; beside two threads that write, no step finds nothing left
        using var stop = new CancellationTokenSource();
        var written = 0;
        var writing = Enumerable.Range(0, 2).Select(writer => Task.Run(
            () =>
            {
                for (var i = 0; !stop.IsCancellationRequested; i++)
                {
                    words.Upsert(new LuiEntry<long>(1_000_000L * (writer + 1) + i, $"torte{writer}x{i}"));
                    Interlocked.Increment(ref written);
                }
            },
            TestContext.Current.CancellationToken)).ToArray();
        try
        {
            await Written(() => Volatile.Read(ref written) >= 8, writing);

            var before = Volatile.Read(ref steps);
            var optimize = Task.Run(() => words.Optimize(), TestContext.Current.CancellationToken);
            await optimize.WaitAsync(TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken);
            (Volatile.Read(ref steps) - before).ShouldBeLessThanOrEqualTo((int)(2 * file / 16) + 16, $"the merge beside a file of {file} pages ended");
        }
        finally
        {
            // a writer that failed is not allowed to cover what the test found: its exception is looked at after the assertions
            await stop.CancelAsync();
            await Task.WhenAll(writing).ContinueWith(_ => { }, TestContext.Current.CancellationToken, TaskContinuationOptions.None, TaskScheduler.Default);
        }

        writing.ShouldAllBe(writer => writer.IsCompletedSuccessfully, "every writer wrote until it was told to stop");

        words.Check().IsHealthy.ShouldBeTrue();
        catalog.Database.Seams.AfterSyncTransaction = null;
        words.Optimize();
        database.Scalar<long>(Segments).ShouldBe(1, "with the writers gone the merge leaves one segment");
    }

    /// <summary>Waits until the writers have written enough, and not for ever: a writer that failed ends the wait.</summary>
    private static async Task Written(Func<bool> enough, Task[] writing)
    {
        var deadline = DateTime.UtcNow.AddMinutes(1);
        while (!enough())
        {
            writing.ShouldAllBe(writer => !writer.IsCompleted, "the writers write");
            DateTime.UtcNow.ShouldBeLessThan(deadline, "the writers get to write");
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }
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
