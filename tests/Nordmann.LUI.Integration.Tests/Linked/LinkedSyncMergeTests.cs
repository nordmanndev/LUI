using System.Runtime.CompilerServices;
using Nordmann.LUI.Schema;
using Shouldly;
using static Nordmann.LUI.Integration.Tests.Linked.LinkedSyncScene;
using static Nordmann.LUI.Integration.Tests.Linked.LinkedTable;

namespace Nordmann.LUI.Integration.Tests.Linked;

/// <summary>
/// The merge at the end of a linked sync (#271, #428, ADR-0077): the search index is merged in steps, each in a transaction of
/// its own, down to one segment — also while rows are refreshed beside it — and the automatic merge of FTS5 is back on after
/// every batch.
/// <para>
/// The sync is driven from inside: <c>LuiSyncOptions.Progress</c> is called after every batch, outside of every lock, on the
/// thread of the sync — a test that wants something to happen between two batches does it there, and nothing waits for a clock.
/// </para>
/// </summary>
public sealed class LinkedSyncMergeTests
{
    [Fact]
    public void The_merge_runs_in_steps_each_in_a_transaction_of_its_own()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 3_000);
        var phases = new List<string>();

        using (var small = database.Open())
        {
            small.Database.Seams.MergePages = 1;
            small.Database.Seams.AfterSyncTransaction = phases.Add;
            var tags = small.Create(LinkedTags);

            tags.Sync(new LuiSyncOptions { BatchSize = 500 });
        }

        Count(phases, "lease").ShouldBe(1);
        Count(phases, "batch").ShouldBe(6);
        Count(phases, "merge").ShouldBeGreaterThan(2, "one page per step: the merge of six segments is several transactions");
        phases.IndexOf("merge").ShouldBeGreaterThan(phases.LastIndexOf("removal"), "the merge comes after the batches and the removal");
        phases.LastIndexOf("batch").ShouldBeLessThan(phases.IndexOf("removal"));

        var steps = Count(phases, "merge");
        var fewer = new List<string>();
        using var big = new TestDatabase();
        Run(big, Table);
        Fill(big, 3_000);
        using (var catalog = big.Open())
        {
            catalog.Database.Seams.AfterSyncTransaction = fewer.Add;
            catalog.Create(LinkedTags).Sync(new LuiSyncOptions { BatchSize = 500 });
        }

        Count(fewer, "merge").ShouldBeLessThan(steps, "with the pages of a step at their default the same merge takes fewer steps");
        Count(fewer, "merge").ShouldBeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public void The_merge_leaves_the_search_index_in_one_segment_as_optimize_does()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 2_000);
        using var catalog = database.Open();
        catalog.Database.Seams.MergePages = 4;
        var tags = catalog.Create(LinkedTags);

        // a few pages a step, so that the positive steps after the first go on with its merge over many steps; twenty batches, and
        // every segment is one more look-up for every query of the index (issue #298). With usermerge 2 positive steps alone merge
        // these down to one segment too: the negative first step is shown by the test of the two levels below
        // (A_sync_that_writes_one_segment_beside_a_merged_index_merges_the_two_levels_into_one)
        tags.Sync(new LuiSyncOptions { BatchSize = 100 });
        Entries(database, "SELECT count(DISTINCT segid) FROM lui_tags_fts_idx").ShouldBe(1, "the first sync merged down to one segment");

        Run(database, "DELETE FROM tag WHERE id % 10 = 0;");
        tags.Sync(new LuiSyncOptions { BatchSize = 100 });
        Entries(database, "SELECT count(DISTINCT segid) FROM lui_tags_fts_idx").ShouldBe(1, "a sync over a full index, with a removal, too");
    }

    [Fact]
    public void A_sync_that_writes_one_segment_beside_a_merged_index_merges_the_two_levels_into_one()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 2_000);
        using var catalog = database.Open();
        catalog.Database.Seams.MergePages = 4;
        var tags = catalog.Create(LinkedTags);
        tags.Sync(new LuiSyncOptions { BatchSize = 100 });
        Entries(database, "SELECT count(DISTINCT segid) FROM lui_tags_fts_idx").ShouldBe(1, "the first sync merged down to one segment");

        // a sync writes the changed rows only (ADR-0081): one changed row is one small segment on level 0 beside the merged index on a
        // higher level — one segment on each of two levels, which positive steps leave as they are, even with usermerge 2: only the
        // negative first step puts the two into one merge (issue #298, the test gap of the last review of #315)
        Run(database, "UPDATE tag SET name = 'torte' WHERE id = 7;");
        tags.Sync(new LuiSyncOptions { BatchSize = 100 });

        Entries(database, "SELECT count(DISTINCT segid) FROM lui_tags_fts_idx").ShouldBe(1, "the second sync merged the two levels into one segment");
        tags.Search("torte").Hits.Select(hit => hit.Key).ShouldBe([7L]);
    }

    [Fact]
    public void A_refresh_between_the_steps_of_the_merge_does_not_keep_the_sync_from_ending()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 20_000);
        using var catalog = database.Open();
        catalog.Database.Seams.MergePages = 16;
        var tags = catalog.Create(LinkedTags);
        var steps = 0;
        catalog.Database.Seams.AfterSyncTransaction = phase =>
        {
            if (!string.Equals(phase, "merge", StringComparison.Ordinal))
            {
                return;
            }

            // a segment that another writer commits would start a negative merge over (issue #298, reviews of #315): an application
            // that writes more often than the merge needs steps would keep the sync from ever ending
            steps++;
            steps.ShouldBeLessThan(5_000, "the steps after the first go on with the merge instead of starting it over");
            if (steps % 5 == 0)
            {
                Run(database, $"UPDATE tag SET name = 'torte{steps}' WHERE id = {steps};");
                tags.Refresh(steps).ShouldBeTrue();
            }
        };

        tags.Sync(new LuiSyncOptions { BatchSize = 2_000 });

        tags.NeedsInitialSync.ShouldBeFalse("the sync ended, with its last step");
        Entries(database, "SELECT count(DISTINCT segid) FROM lui_tags_fts_idx")
            .ShouldBeLessThanOrEqualTo(4, "the merged index and a few small segments of the refreshes, not the dozen that restarts leave");
        tags.Search("torte5").Hits.Select(hit => hit.Key).ShouldContain(5L, "a refresh beside the merge is in the index");
    }

    [Fact]
    public void A_sync_ends_when_two_rows_are_refreshed_after_every_step_of_its_merge()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 20_000);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        tags.Sync(new LuiSyncOptions { BatchSize = 2_000 });
        var file = database.Scalar<long>("PRAGMA page_count");
        Run(database, "UPDATE tag SET name = 'torte' WHERE id = 7;");
        catalog.Database.Seams.MergePages = 16;

        // issue #428 without threads and without a clock: two refreshes after every step are the two segments that two threads
        // commit between any two steps. Each is work for the next step with usermerge 2, so no step finds nothing left — the merge
        // ends by the steps the bytes of the file take, and sixteen more (the pages of this file are 4,096 bytes; twice the file
        // for what the sync itself adds). Past that number the test refreshes no more, so that a merge without this end fails
        // here and does not hang
        var most = (int)(2 * file / 16) + 16;
        var steps = 0;
        catalog.Database.Seams.AfterSyncTransaction = phase =>
        {
            if (string.Equals(phase, "merge", StringComparison.Ordinal) && ++steps <= most)
            {
                tags.Refresh(101 + (2 * steps));
                tags.Refresh(102 + (2 * steps));
            }
        };

        tags.Sync(new LuiSyncOptions { BatchSize = 2_000 });

        steps.ShouldBeLessThanOrEqualTo(most, $"the merge beside a file of {file} pages ended");
        Entries(database, "SELECT count(DISTINCT segid) FROM lui_tags_fts_idx").ShouldBeGreaterThan(
            1, "the refreshes were work for the steps: a merge that ends with a step that found nothing left leaves one segment");
        tags.NeedsInitialSync.ShouldBeFalse("the last step of the merge cleared the flag");
        AfterTheRefreshes(database, catalog, tags);
    }

    [Theory]
    [Trait("Category", "Timing")]
    [InlineData(2)]
    [InlineData(4)]
    public async Task A_sync_ends_while_threads_refresh_without_a_pause(int writers)
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 20_000);
        using var catalog = database.Open(new LuiCatalogOptions { Pragmas = new LuiPragmas { BusyTimeout = TimeSpan.FromMinutes(1) } });
        var tags = catalog.Create(LinkedTags);
        tags.Sync(new LuiSyncOptions { BatchSize = 2_000 });
        var file = database.Scalar<long>("PRAGMA page_count");
        catalog.Database.Seams.MergePages = 64;

        // a step writes at least its number of leaves of about 4,050 bytes, and the merge writes no more of them than the search
        // index holds: after the steps that the bytes of the whole file take, and sixteen more, the merge is through — the number
        // does not grow with the time the threads refresh (the pages of this file are 4,096 bytes). The test counts the steps and
        // not the time: a sync that takes more of them is cancelled, so that a merge without an end fails here and does not hang
        var most = (int)(2 * file / 64) + 16;
        var steps = 0;
        using var tooMany = new CancellationTokenSource();
        catalog.Database.Seams.AfterSyncTransaction = phase =>
        {
            if (string.Equals(phase, "merge", StringComparison.Ordinal) && Interlocked.Increment(ref steps) > most)
            {
                tooMany.Cancel();
            }
        };

        // issue #428: a refresh writes its row anew whether it changed or not, a small segment each time. The write lock goes to
        // the threads in the order they asked (ADR-0092), so with two threads that refresh, two segments are committed between any
        // two steps of the merge — work for a step with usermerge 2. A merge that ended only with a step that found nothing left
        // did not end while they refreshed (seen: 16,465 steps in 45 seconds, and no end)
        //
        // the row the sync has to bring in changes before the threads start: a write of the application goes past the write lock of
        // LUI, and beside threads that take the file one after the other it would wait for the file itself, for as long as they go on
        Run(database, "UPDATE tag SET name = 'torte' WHERE id = 7;");
        using var stop = new CancellationTokenSource();
        var refreshed = new StrongBox<int>();
        var refreshing = RefreshWithoutAPause(tags, writers, rows: 20_000, refreshed, stop.Token);
        try
        {
            await Refreshed(refreshed, writers * 4, refreshing);
            var sync = Task.Run(() => tags.Sync(new LuiSyncOptions { BatchSize = 20_000 }, tooMany.Token), TestContext.Current.CancellationToken);
            await sync.WaitAsync(TimeSpan.FromMinutes(5), TestContext.Current.CancellationToken).ContinueWith(
                _ => { }, TestContext.Current.CancellationToken, TaskContinuationOptions.None, TaskScheduler.Default);

            Volatile.Read(ref steps).ShouldBeLessThanOrEqualTo(most, $"the merge beside a file of {file} pages ended");
            sync.IsCompletedSuccessfully.ShouldBeTrue("the sync ended, and by itself");
            tags.NeedsInitialSync.ShouldBeFalse("the last step of the merge cleared the flag");
        }
        finally
        {
            // a thread that failed is not allowed to cover what the test found: its exception is looked at after the assertions.
            // A sync that is still running is cancelled before its token is disposed
            await stop.CancelAsync();
            await tooMany.CancelAsync();
            await Task.WhenAll(refreshing).ContinueWith(_ => { }, TestContext.Current.CancellationToken, TaskContinuationOptions.None, TaskScheduler.Default);
        }

        refreshing.ShouldAllBe(writer => writer.IsCompletedSuccessfully, "every thread refreshed until it was told to stop");
        AfterTheRefreshes(database, catalog, tags);
    }

    [Fact]
    public void A_merge_that_a_refresh_leaves_fewer_segments_beside_than_it_merges_is_gone_on_with_to_its_end()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 3_400);
        using var catalog = database.Open();
        catalog.Database.Seams.MergePages = 4;
        var tags = catalog.Create(LinkedTags);
        var steps = 0;
        catalog.Database.Seams.AfterSyncTransaction = phase =>
        {
            if (!string.Equals(phase, "merge", StringComparison.Ordinal))
            {
                return;
            }

            // seventeen batches leave a segment on each of two levels: the first step puts both into one merge, and the two segments of
            // the refreshes on level 0 are as many — FTS5 then took the lower level, found it too small for 'usermerge' (4) and said
            // nothing left in the middle of the merge (issue #298, fourth review of #315)
            steps++;
            if (steps <= 2)
            {
                Run(database, $"UPDATE tag SET name = 'torte{steps}' WHERE id = {steps};");
                tags.Refresh(steps).ShouldBeTrue();
            }
        };

        tags.Sync(new LuiSyncOptions { BatchSize = 200 });

        tags.NeedsInitialSync.ShouldBeFalse();
        Entries(database, "SELECT count(DISTINCT segid) FROM lui_tags_fts_idx")
            .ShouldBeLessThanOrEqualTo(2, "the merge went on to its end: the merged index and at most one segment of the refreshes beside it");
    }

    [Fact]
    public void The_merge_is_done_when_the_sync_returns_and_the_flag_is_cleared_by_its_last_step()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 3_000);
        using var catalog = database.Open();
        catalog.Database.Seams.MergePages = 4;
        var tags = catalog.Create(LinkedTags);
        var flags = new List<bool>();
        catalog.Database.Seams.AfterSyncTransaction = phase =>
        {
            if (string.Equals(phase, "merge", StringComparison.Ordinal))
            {
                flags.Add(tags.NeedsInitialSync);
            }
        };

        tags.Sync(new LuiSyncOptions { BatchSize = 500 });

        flags.Count.ShouldBeGreaterThan(2);
        flags.Take(flags.Count - 1).ShouldAllBe(flag => flag, "the flag is still true after every step but the last");
        flags[^1].ShouldBeFalse("the last step — the one that found nothing left — cleared it in its own transaction");
        using var connection = database.Connect();
        using var merge = connection.CreateCommand();
        merge.CommandText = SourceStatements.MergeOf("lui_tags_fts");
        merge.Parameters.AddWithValue("$pages", 4_096);
        var before = Scalar(connection, SourceStatements.TotalChanges);
        merge.ExecuteNonQuery();
        (Scalar(connection, SourceStatements.TotalChanges) - before).ShouldBe(1, "one more step finds nothing left");
    }

    [Fact]
    public void The_automatic_merge_of_FTS5_is_back_on_after_every_batch_and_every_step_of_the_removal()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 60);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        tags.Sync();
        Run(database, "DELETE FROM tag WHERE id % 2 = 0;");
        var seen = new List<long>();

        var removals = new List<long>();
        tags.Sync(new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = Hear(report =>
            {
                var value = database.Scalar<long>("SELECT v FROM lui_tags_fts_config WHERE k = 'automerge'");
                (report.Removed > 0 ? removals : seen).Add(value);
            }),
        });

        seen.Count.ShouldBe(3, "thirty rows are left in three batches");
        seen.ShouldAllBe(value => value == 4, "a batch turns it off while it loads and sets the default again before its commit");
        removals.ShouldNotBeEmpty("thirty entries are removed, ten at a time");
        removals.ShouldAllBe(value => value == 4, "and so does a step of the removal: its deletes write into the search index, too");
        database.Scalar<long>("SELECT v FROM lui_tags_fts_config WHERE k = 'automerge'").ShouldBe(4);
    }
}
