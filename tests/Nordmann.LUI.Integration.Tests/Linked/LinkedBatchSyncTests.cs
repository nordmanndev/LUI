using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;
using Nordmann.LUI.Indexes;
using Nordmann.LUI.Schema;
using Shouldly;
using static Nordmann.LUI.Integration.Tests.Linked.LinkedTable;

namespace Nordmann.LUI.Integration.Tests.Linked;

/// <summary>
/// The linked sync in batches (#271, ADR-0077, extending ADR-0016): the rows of the application's table are read in the order of their
/// key, <c>BatchSize</c> at a time, each batch in a transaction of its own — there is no clear at the start. What is left of the previous
/// state is removed at the end by its <b>generation</b>, in batches too, and the search index is merged in steps. One sync of an index
/// runs at a time: it holds a <b>lease</b> in <c>lui_meta</c> that it renews with every transaction and that another sync takes over
/// only when it has expired. A sync that is cancelled or fails keeps the batches it committed, removes nothing that was not removed yet,
/// does not finish the merge, leaves <c>NeedsInitialSync</c> as it was and releases its lease.
/// <para>
/// The sync is driven from inside: <c>LuiSyncOptions.Progress</c> is called after every batch, outside of every lock, on the thread
/// of the sync — a test that wants something to happen between two batches does it there, and nothing waits for a clock. The
/// expiry of a lease is the <c>TimeProvider</c> of the catalog; the tests move it by hand.
/// </para>
/// </summary>
public sealed class LinkedBatchSyncTests
{
    private static readonly LuiLinkedIndexDefinition<long> LinkedTags =
        new("tags", index => index.SingleWord().LinkTo("tag", "id", "name", weight: "usage_count"));

    private static readonly LuiLinkedIndexDefinition<long> LinkedTagsOfWords =
        new("tags", index => index.MultiWord().LinkTo("tag", "id", "name", weight: "usage_count"));

    private static readonly LuiLinkedIndexDefinition<long> Corrected =
        new("tags", index => index.SingleWord().TypoTolerance().LinkTo("tag", "id", "name", weight: "usage_count"));

    private static readonly LuiQueryOptions Everything = new() { MaxResults = 1_000 };

    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(30);

    // ---- the batches ------------------------------------------------------------------------------------------------

    [Fact]
    public void A_search_during_the_sync_never_sees_an_empty_index()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 60);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        tags.Sync();

        var counts = new List<long>();
        var hits = new List<int>();
        tags.Sync(new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = Hear(_ =>
            {
                counts.Add(tags.Count());
                hits.Add(tags.Search("kuchen", Everything).Hits.Count);
            }),
        });

        counts.Count.ShouldBeGreaterThanOrEqualTo(6, "the index is looked at after every batch");
        counts.ShouldAllBe(count => count == 60, "the old entries stay until the new ones replace them: the index is never empty and never short");
        hits.ShouldAllBe(found => found == 60, "and every search finds every row — from the first batch to the merge");
    }

    [Fact]
    public void During_the_sync_the_index_is_partly_old_and_partly_new_after_it_all_new()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 40);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        tags.Sync();
        Run(database, "UPDATE tag SET name = 'torte' || id;");

        var newOnes = new List<int>();
        tags.Sync(new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = Hear(report =>
            {
                if (report.Batches > 0 && report.Batches <= 4)
                {
                    newOnes.Add(tags.Search("torte", Everything).Hits.Count);
                    tags.Count().ShouldBe(40, "the entries of the old text are still there for the rows of the batches to come");
                }
            }),
        });

        newOnes.Take(4).ShouldBe([10, 20, 30, 40], "a batch makes its rows new, the rest is the old state — a linked sync is not atomic");
        tags.Search("torte", Everything).Hits.Count.ShouldBe(40);
        tags.Search("kuchen", Everything).Hits.ShouldBeEmpty();
    }

    [Fact]
    public void After_the_sync_the_index_holds_exactly_the_rows_of_the_table()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 45);
        Run(database, "UPDATE tag SET name = NULL WHERE id IN (3, 17); UPDATE tag SET name = '' WHERE id = 30;");
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);

        var report = tags.Sync(new LuiSyncOptions { BatchSize = 7 });

        report.Indexed.ShouldBe(42);
        report.WithoutText.ShouldBe(3);
        tags.Count().ShouldBe(42);
        tags.Check().IsHealthy.ShouldBeTrue();

        Run(database, "DELETE FROM tag WHERE id % 5 = 0; UPDATE tag SET name = 'apfel' || id WHERE id % 4 = 0; INSERT INTO tag(id, name) VALUES (100, 'neu'), (101, 'neuer');");

        var again = tags.Sync(new LuiSyncOptions { BatchSize = 7 });

        again.Indexed.ShouldBe(tags.Count());
        tags.Check().IsHealthy.ShouldBeTrue("every row of the table is in the index as it is now, and nothing else");
        tags.Search("apfel", Everything).Hits.Select(hit => hit.Key).Order().ShouldBe([4, 8, 12, 16, 24, 28, 32, 36, 44]);
        tags.Search("neu", Everything).Hits.Select(hit => hit.Key).Order().ShouldBe([100, 101]);
    }

    [Fact]
    public void The_report_counts_the_batches_what_was_removed_and_the_longest_lock()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 25);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);

        var first = tags.Sync(new LuiSyncOptions { BatchSize = 10 });

        first.Batches.ShouldBe(3);
        first.Removed.ShouldBe(0);
        first.Indexed.ShouldBe(25);
        first.LongestLock.ShouldBeGreaterThan(TimeSpan.Zero);
        first.LongestLock.ShouldBeLessThan(TimeSpan.FromMinutes(1));

        Run(database, "DELETE FROM tag WHERE id IN (2, 4, 6, 24);");
        var second = tags.Sync(new LuiSyncOptions { BatchSize = 10 });

        second.Batches.ShouldBe(3);
        second.Removed.ShouldBe(4, "the four entries whose rows are gone: the ones that kept the generation of the sync before");
        second.Indexed.ShouldBe(21);
        tags.Sync(new LuiSyncOptions { BatchSize = 1 }).Batches.ShouldBe(21, "a batch is BatchSize rows of the table");
    }

    [Fact]
    public void A_key_out_of_range_is_counted_once_wherever_the_batches_end()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 10);
        Run(database, "INSERT INTO tag(id, name) VALUES (-3, 'negativ'), (5000000000, 'riesig'), (6000000000, 'riesiger'), (-4, NULL);");
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);

        var report = tags.Sync(new LuiSyncOptions { BatchSize = 3 });

        report.KeyOutOfRange.ShouldBe(3);
        report.WithoutText.ShouldBe(1, "the row without a name is left out for that, whatever its key; the others for their keys");
        report.Indexed.ShouldBe(10);
        tags.Check().IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void Progress_is_told_after_every_batch_and_at_the_end_with_the_merge_done()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 25);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        var reports = new List<LuiSyncReport>();

        tags.Sync(new LuiSyncOptions { BatchSize = 10, Progress = Hear(reports.Add) });

        reports.Take(3).Select(report => (report.Read, report.Batches)).ShouldBe([(10L, 1), (20L, 2), (25L, 3)]);
        reports.Take(3).ShouldAllBe(report => !report.Merged);
        reports[^1].Merged.ShouldBeTrue("the last report says that the sync is through, the merge included");
        reports[^1].Batches.ShouldBe(3);
    }

    // ---- the generation ---------------------------------------------------------------------------------------------

    [Fact]
    public void Every_sync_takes_the_next_generation_and_every_row_of_the_index_carries_it()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 30);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);

        Generation(database).ShouldBe(0, "no sync yet");
        tags.Sync(new LuiSyncOptions { BatchSize = 8 });
        Generation(database).ShouldBe(1);
        Entries(database, "SELECT count(*) FROM lui_tags_entries WHERE sync_generation = 1").ShouldBe(30);

        tags.Sync(new LuiSyncOptions { BatchSize = 8 });
        Generation(database).ShouldBe(2);
        Entries(database, "SELECT count(*) FROM lui_tags_entries WHERE sync_generation = 2").ShouldBe(30, "two syncs in a row: the second one rewrote every row");
        Entries(database, "SELECT count(*) FROM lui_tags_entries WHERE sync_generation <> 2").ShouldBe(0);
    }

    [Fact]
    public void The_table_of_LUI_has_a_generation_column_that_cannot_be_null_and_an_index_on_it()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        using var catalog = database.Open();
        _ = catalog.Create(LinkedTags);

        database.Scalar<string>("SELECT type || ' ' || \"notnull\" FROM pragma_table_info('lui_tags_entries') WHERE name = 'sync_generation'").ShouldBe("INTEGER 1");
        Entries(database, "SELECT count(*) FROM sqlite_master WHERE type = 'index' AND tbl_name = 'lui_tags_entries' AND name = 'lui_tags_entries_sync_generation'").ShouldBe(1);
        database.Scalar<string>("SELECT sql FROM sqlite_master WHERE name = 'lui_tags_entries_sync_generation'").ShouldContain("(sync_generation)");
    }

    [Fact]
    public void A_row_that_a_refresh_wrote_beside_the_sync_stays_when_the_old_generation_is_removed()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 30);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        tags.Sync();

        tags.Sync(new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = Hear(report =>
            {
                if (report.Batches == 1)
                {
                    // a key below the ones the first batch took: its range is done, and no batch of this sync will see it
                    Insert(database, (0, "frisch", 5));
                    tags.Refresh(0).ShouldBeTrue();
                }
            }),
        });

        tags.Search("frisch").Hits.ShouldHaveSingleItem().Key.ShouldBe(0, "the row carries the generation of the sync beside which it was written");
        tags.Count().ShouldBe(31);
    }

    // ---- cancellation and failure -----------------------------------------------------------------------------------

    [Fact]
    public void A_cancelled_sync_keeps_its_batches_leaves_NeedsInitialSync_true_and_releases_the_lease()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 55);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        using var cancellation = new CancellationTokenSource();
        var batches = 0;

        Should.Throw<OperationCanceledException>(() => tags.Sync(
            new LuiSyncOptions
            {
                BatchSize = 10,
                Progress = Hear(_ =>
                {
                    if (++batches == 2)
                    {
                        cancellation.Cancel();
                    }
                }),
            },
            cancellation.Token));

        tags.Count().ShouldBe(20, "the two batches that were committed stay");
        tags.NeedsInitialSync.ShouldBeTrue("a sync that was not complete does not clear the flag");
        Lease(database).Owner.ShouldBeNull("the lease is released, also when the sync is cancelled");

        tags.Sync(new LuiSyncOptions { BatchSize = 10 }).Indexed.ShouldBe(55);
        tags.NeedsInitialSync.ShouldBeFalse();
        Lease(database).Owner.ShouldBeNull();
        tags.Check().IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void A_cancelled_sync_deletes_no_row_of_the_previous_generation()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 40);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        tags.Sync();
        Run(database, "DELETE FROM tag WHERE id <= 5;");
        using var cancellation = new CancellationTokenSource();

        Should.Throw<OperationCanceledException>(() => tags.Sync(
            new LuiSyncOptions { BatchSize = 10, Progress = Hear(report => { if (report.Batches == 1) { cancellation.Cancel(); } }) },
            cancellation.Token));

        Entries(database, "SELECT count(*) FROM lui_tags_entries").ShouldBe(40, "the five entries whose rows are gone are removed at the end of a complete sync — not before");
        Entries(database, "SELECT count(*) FROM lui_tags_entries WHERE sync_generation = 2").ShouldBe(10, "the first batch is ten rows of the table, 6 … 15: they carry the new generation");
        Entries(database, "SELECT count(*) FROM lui_tags_entries WHERE sync_generation = 1").ShouldBe(30);
        Entries(database, "SELECT count(*) FROM lui_tags_fts_docsize").ShouldBe(40, "and neither does the search index lose an entry");

        tags.Sync();

        Generation(database).ShouldBe(3, "the generation of the cancelled sync is spent: the next one takes the next number");
        Entries(database, "SELECT count(*) FROM lui_tags_entries").ShouldBe(35);
        Entries(database, "SELECT count(DISTINCT sync_generation) FROM lui_tags_entries").ShouldBe(1);
        Entries(database, "SELECT min(sync_generation) FROM lui_tags_entries").ShouldBe(3);
        tags.Check().IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void A_sync_that_fails_in_a_batch_keeps_the_earlier_ones_and_leaves_the_flag_and_no_lease()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 30);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);

        var failure = Should.Throw<LuiLinkedTableException>(() => tags.Sync(new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = Hear(report =>
            {
                if (report.Batches == 1)
                {
                    Run(database, "ALTER TABLE tag RENAME COLUMN name TO title;");
                }
            }),
        }));

        failure.Message.ShouldContain("'tags'");
        tags.Count().ShouldBe(10);
        tags.NeedsInitialSync.ShouldBeTrue();
        Lease(database).Owner.ShouldBeNull();
    }

    // ---- rows that are deleted ---------------------------------------------------------------------------------------

    [Fact]
    public void A_row_deleted_before_the_sync_is_gone_after_it()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 30);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        tags.Sync();
        tags.Search("kuchen12").Hits.ShouldHaveSingleItem();

        Run(database, "DELETE FROM tag WHERE id = 12;");
        tags.Sync(new LuiSyncOptions { BatchSize = 10 });

        tags.Search("kuchen12").Hits.ShouldBeEmpty();
        tags.Count().ShouldBe(29);
        tags.Check().IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void A_row_deleted_during_the_sync_is_gone_after_ApplyPending()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 30);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        tags.CreateTriggers();
        tags.Sync();

        tags.Sync(new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = Hear(report =>
            {
                if (report.Batches == 1)
                {
                    // 3 is in the range the first batch did; 25 is in one that is still to come
                    Run(database, "DELETE FROM tag WHERE id IN (3, 25);");
                }
            }),
        });

        tags.Search("kuchen25").Hits.ShouldBeEmpty("the batch of its range did not find the row, and the old entry went with the old generation");
        tags.Pending().ShouldBe(2, "the triggers noted both");
        tags.ApplyPending().ShouldBe(2);
        tags.Search("kuchen3", Everything).Hits.Select(hit => hit.Key).ShouldNotContain(3);
        tags.Count().ShouldBe(28);
        tags.Check().IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void A_row_deleted_during_the_sync_without_triggers_is_gone_after_the_next_sync()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 30);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        tags.Sync();

        tags.Sync(new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = Hear(report =>
            {
                if (report.Batches == 1)
                {
                    Run(database, "DELETE FROM tag WHERE id IN (3, 25);");
                }
            }),
        });

        tags.Search("kuchen25").Hits.ShouldBeEmpty();
        tags.Count().ShouldBe(29, "the entry of 3 is in a range that was done: nothing noted the delete");
        tags.Check().Extra.ShouldBe(1);

        tags.Sync();

        tags.Count().ShouldBe(28);
        tags.Check().IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void A_row_that_a_refresh_wrote_beside_the_sync_and_that_is_deleted_before_its_batch_is_gone_after_the_sync()
    {
        // review of #291, B1: the refresh writes an entry for a row in a range the sync has not reached; the row goes before the batch comes
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 30);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        tags.Sync();

        var report = tags.Sync(new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = Hear(report =>
            {
                if (report.Batches == 1 && !report.Merged)
                {
                    tags.Refresh(25).ShouldBeTrue();
                    tags.Refresh(26).ShouldBeTrue();
                    Run(database, "DELETE FROM tag WHERE id = 25; UPDATE tag SET name = NULL WHERE id = 26;");
                }
            }),
        });

        report.Removed.ShouldBe(2, "the two entries the refresh wrote beside the sync were removed by a batch, and the report counts them");
        tags.Count().ShouldBe(28, "neither the deleted row nor the one without a text is in the index: the batch of their range did not take them, and the entries a refresh wrote are not 'reached by the sync'");
        tags.Search("kuchen25").Hits.ShouldBeEmpty();
        tags.Search("kuchen26").Hits.ShouldBeEmpty();
        tags.Check().IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void A_row_that_ApplyPending_wrote_beside_the_sync_and_that_is_deleted_before_its_batch_is_gone_after_ApplyPending()
    {
        // review of #291, B1, with the triggers: the outbox must still hold the key when the sync is through
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 30);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        tags.CreateTriggers();
        tags.Sync();

        tags.Sync(new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = Hear(report =>
            {
                if (report.Batches == 1 && !report.Merged)
                {
                    Run(database, "UPDATE tag SET name = 'frisch' WHERE id = 25;");
                    tags.ApplyPending().ShouldBe(1);
                    Run(database, "DELETE FROM tag WHERE id = 25;");
                }
            }),
        });

        tags.Pending().ShouldBe(1, "the delete is noted, and nothing the batches did forgets the note: no batch wrote an entry for the row");
        tags.ApplyPending().ShouldBe(1);
        tags.Count().ShouldBe(29);
        tags.Check().IsHealthy.ShouldBeTrue();
        tags.Search("frisch").Hits.ShouldBeEmpty();
    }

    // ---- one sync at a time: the lease ------------------------------------------------------------------------------

    [Fact]
    public void A_second_concurrent_sync_throws_sync_in_progress_naming_the_owner_and_the_expiry()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 30);
        var clock = new ManualClock();
        using var first = database.Open(new LuiCatalogOptions { TimeProvider = clock });
        using var second = database.Open(new LuiCatalogOptions { TimeProvider = clock });
        var tags = first.Create(LinkedTags);
        var other = second.Index(LinkedTags);
        var refused = new List<LuiSyncInProgressException>();
        string? owner = null;

        tags.Sync(new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = Hear(report =>
            {
                if (report.Batches != 1)
                {
                    return;
                }

                owner = Lease(database).Owner;
                refused.Add(Should.Throw<LuiSyncInProgressException>(() => other.Sync(), "another catalog on the file"));
                refused.Add(Should.Throw<LuiSyncInProgressException>(() => tags.Sync(), "and the catalog that runs the sync itself: it is the run that holds the lease"));
            }),
        });

        owner.ShouldNotBeNullOrWhiteSpace();
        refused.Count.ShouldBe(2);
        refused.ShouldAllBe(exception => string.Equals(exception.IndexName, "tags", StringComparison.Ordinal) && string.Equals(exception.Owner, owner, StringComparison.Ordinal));
        refused.ShouldAllBe(exception => exception.ExpiresAt == clock.GetUtcNow().AddSeconds(60));
        refused[0].Message.ShouldContain("'tags'");
        refused[0].Message.ShouldContain(owner!);
        Lease(database).Owner.ShouldBeNull();
        other.Sync().Indexed.ShouldBe(30, "the lease is released: the next sync runs");
    }

    [Fact]
    public void A_valid_lease_of_another_owner_stops_the_sync_before_it_writes_anything()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 10);
        var clock = new ManualClock();
        using var catalog = database.Open(new LuiCatalogOptions { TimeProvider = clock });
        var tags = catalog.Create(LinkedTags);
        PlantLease(database, "another-process", clock.GetUtcNow().AddSeconds(1));

        var refused = Should.Throw<LuiSyncInProgressException>(() => tags.Sync());

        refused.Owner.ShouldBe("another-process");
        refused.ExpiresAt.ShouldBe(clock.GetUtcNow().AddSeconds(1));
        refused.IndexName.ShouldBe("tags");
        tags.Count().ShouldBe(0);
        tags.NeedsInitialSync.ShouldBeTrue();
        Generation(database).ShouldBe(0, "a sync that is refused takes no generation");
        Lease(database).Owner.ShouldBe("another-process", "and it does not touch the lease of the other");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public void An_expired_lease_is_taken_over(int millisecondsFromNow)
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 10);
        var clock = new ManualClock();
        using var catalog = database.Open(new LuiCatalogOptions { TimeProvider = clock });
        var tags = catalog.Create(LinkedTags);
        PlantLease(database, "crashed-process", clock.GetUtcNow().AddMilliseconds(millisecondsFromNow));

        tags.Sync().Indexed.ShouldBe(10);

        tags.NeedsInitialSync.ShouldBeFalse();
        Lease(database).Owner.ShouldBeNull("the sync took the lease over and released it");
    }

    [Fact]
    public void A_lease_is_a_row_of_lui_meta_in_utc_and_it_is_renewed_with_every_batch()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 30);

        // a clock whose local time is not UTC: the expiry is a point in time, not a wall-clock reading
        var clock = new ManualClock();
        using var catalog = database.Open(new LuiCatalogOptions { TimeProvider = clock });
        var tags = catalog.Create(LinkedTags);
        var expiries = new List<long>();
        var starts = new List<long>();

        tags.Sync(new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = Hear(report =>
            {
                if (report.Batches is >= 1 and <= 3 && !report.Merged)
                {
                    clock.Advance(TimeSpan.FromSeconds(10));
                    starts.Add(clock.GetUtcNow().ToUnixTimeMilliseconds());
                    expiries.Add(Lease(database).Expires ?? -1);
                }
            }),
        });

        // the lease read right after a batch is the one that batch wrote: its clock reading plus the 60 seconds of a lease
        expiries.Count.ShouldBe(3);
        expiries[0].ShouldBe(clock.Start.ToUnixTimeMilliseconds() + 60_000, "the first batch ran at the start of the clock");
        expiries[1].ShouldBe(starts[0] + 60_000, "the second batch renewed it, 10 seconds on");
        expiries[2].ShouldBe(starts[1] + 60_000);
    }

    [Fact]
    public async Task A_lease_that_was_taken_over_stops_the_old_owner_and_the_old_owner_leaves_the_lease_of_the_new_one_alone()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 40);
        var clock = new ManualClock();
        using var first = database.Open(new LuiCatalogOptions { TimeProvider = clock });
        using var second = database.Open(new LuiCatalogOptions { TimeProvider = clock });
        var old = first.Create(LinkedTags);
        var taker = second.Index(LinkedTags);
        using var oldPaused = new ManualResetEventSlim();
        using var oldMayGo = new ManualResetEventSlim();
        using var takerPaused = new ManualResetEventSlim();
        using var takerMayGo = new ManualResetEventSlim();

        var oldRun = Task.Run(() => Record.Exception(() => old.Sync(PausingAfterTheFirstBatch(oldPaused, oldMayGo))));
        oldPaused.Wait(Deadline).ShouldBeTrue();

        // the old owner stops renewing — it is stuck — and its lease runs out; another sync takes it over and is in the middle of its work
        clock.Advance(TimeSpan.FromSeconds(61));
        var takerRun = Task.Run(() => Record.Exception(() => taker.Sync(PausingAfterTheFirstBatch(takerPaused, takerMayGo))));
        takerPaused.Wait(Deadline).ShouldBeTrue();
        var takersLease = Lease(database).Owner;
        takersLease.ShouldNotBeNull();

        oldMayGo.Set();
        var stopped = await oldRun.WaitAsync(Deadline);

        var refusal = stopped.ShouldBeOfType<LuiSyncInProgressException>("the old owner notices at its next batch and stops");
        refusal.Owner.ShouldBe(takersLease, "the exception names the one that holds the lease now");
        refusal.IndexName.ShouldBe("tags");
        Lease(database).Owner.ShouldBe(takersLease, "the old owner releases only its own lease: it let the lease of the new owner alone");
        Entries(database, "SELECT count(*) FROM lui_tags_entries").ShouldBe(
            10,
            "the old owner wrote nothing after it lost the lease: the rows 1 … 10 are the ones its first batch wrote and the new owner's first batch wrote again");

        takerMayGo.Set();
        (await takerRun.WaitAsync(Deadline)).ShouldBeNull("the new owner completes");
        Lease(database).Owner.ShouldBeNull();
        taker.NeedsInitialSync.ShouldBeFalse();
        taker.Count().ShouldBe(40);
        taker.Check().IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void The_lease_of_the_old_owner_that_lost_it_while_nobody_holds_it_is_a_sync_in_progress_exception_with_no_owner()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 30);
        var clock = new ManualClock();
        using var first = database.Open(new LuiCatalogOptions { TimeProvider = clock });
        using var second = database.Open(new LuiCatalogOptions { TimeProvider = clock });
        var old = first.Create(LinkedTags);
        var taker = second.Index(LinkedTags);

        var failure = Should.Throw<LuiSyncInProgressException>(() => old.Sync(new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = Hear(report =>
            {
                if (report.Batches == 1)
                {
                    clock.Advance(TimeSpan.FromSeconds(61));
                    taker.Sync().Indexed.ShouldBe(30);
                }
            }),
        }));

        failure.IndexName.ShouldBe("tags");
        failure.Owner.ShouldBeNull("the sync that took it over has finished and released it");
        failure.ExpiresAt.ShouldBeNull();
        failure.Message.ShouldContain("'tags'");
        taker.NeedsInitialSync.ShouldBeFalse("what the old owner did not finish does not undo what the new one completed");
        Entries(database, "SELECT count(*) FROM lui_tags_entries WHERE sync_generation <> (SELECT sync_generation FROM lui_meta WHERE index_name = 'tags')").ShouldBe(0);
    }

    // ---- the index that is swapped under the sync -------------------------------------------------------------------

    [Fact]
    public void An_index_that_was_created_again_between_two_batches_stops_the_sync_and_gets_nothing_from_it()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 40);
        using var catalog = database.Open();
        using var other = database.Open();
        var tags = catalog.Create(LinkedTags);

        var failure = Should.Throw<LuiSyncInProgressException>(
            () => tags.Sync(new LuiSyncOptions { BatchSize = 10, Progress = Hear(report => SwapOnce(report, other, LinkedTags)) }),
            "the same definition is no stale definition for a handle — but the sync that was running belongs to the index that is gone");

        failure.IndexName.ShouldBe("tags");
        var created = other.Index(LinkedTags);
        created.Count().ShouldBe(0, "nothing of the old sync landed in the new index");
        created.NeedsInitialSync.ShouldBeTrue();
        Entries(database, "SELECT count(*) FROM lui_tags_entries").ShouldBe(0);
        Lease(database).Owner.ShouldBeNull();
    }

    [Fact]
    public void An_index_created_again_with_another_definition_between_two_batches_is_a_definition_mismatch()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 40);
        using var catalog = database.Open();
        using var other = database.Open();
        var tags = catalog.Create(LinkedTags);

        Should.Throw<LuiDefinitionMismatchException>(
            () => tags.Sync(new LuiSyncOptions { BatchSize = 10, Progress = Hear(report => SwapOnce(report, other, LinkedTagsOfWords)) })).IndexName.ShouldBe("tags");

        Entries(database, "SELECT count(*) FROM lui_tags_entries").ShouldBe(0, "no batch was written into the index that was created again");
        other.Index(LinkedTagsOfWords).NeedsInitialSync.ShouldBeTrue();
    }

    [Fact]
    public void An_index_that_was_dropped_between_two_batches_is_an_index_not_found()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 40);
        using var catalog = database.Open();
        using var other = database.Open();
        var tags = catalog.Create(LinkedTags);

        Should.Throw<LuiIndexNotFoundException>(() => tags.Sync(new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = Hear(report =>
            {
                if (report.Batches == 1)
                {
                    other.DropIndex("tags");
                }
            }),
        })).IndexName.ShouldBe("tags");
    }

    [Fact]
    public async Task The_swap_between_the_check_and_the_work_of_a_batch_cannot_get_in_and_the_next_batch_says_so()
    {
        // ADR-0075: the check is made inside the write transaction of the batch, so the drop and the create of the other catalog wait for
        // its commit; the batch lands in the index that it checked, and the next batch finds the index another one
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 40);
        using var catalog = database.Open();
        using var other = database.Open();
        var tags = catalog.Create(LinkedTags);
        var checks = 0;
        Task? swap = null;
        catalog.Database.AfterSchemaCheck = () =>
        {
            // the transactions of the sync: the lease, the first batch, the second batch — the swap starts inside the second one
            if (++checks != 3)
            {
                return;
            }

            catalog.Database.AfterSchemaCheck = null;
            swap = Task.Run(() =>
            {
                other.DropIndex("tags");
                other.Create(LinkedTagsOfWords);
            });
            _ = swap.Wait(TimeSpan.FromMilliseconds(400));
        };

        // the other writer gets the file when the batch has committed — and the next batch, started right after it, would take the lock before
        // the swap could (SQLite has no queue): the sync is held between the batches until the swap is through
        var failure = Record.Exception(() => tags.Sync(new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = Hear(report =>
            {
                if (report.Batches == 2 && swap is not null)
                {
                    swap.Wait(Deadline).ShouldBeTrue();
                }
            }),
        }));
        catalog.Database.AfterSchemaCheck = null;

        await (swap ?? throw new InvalidOperationException("the seam did not run")).WaitAsync(Deadline);
        failure.ShouldBeOfType<LuiDefinitionMismatchException>();
        Entries(database, "SELECT count(*) FROM lui_tags_entries").ShouldBe(0, "the new index is empty: the batches before the swap went into the index that was dropped");
    }

    // ---- the merge and the settings of FTS5 -------------------------------------------------------------------------

    [Fact]
    public void The_merge_runs_in_steps_each_in_a_transaction_of_its_own()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 3_000);
        var phases = new List<string>();

        using (var small = database.Open())
        {
            small.Database.MergePages = 1;
            small.Database.AfterSyncTransaction = phases.Add;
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
            catalog.Database.AfterSyncTransaction = fewer.Add;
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
        catalog.Database.MergePages = 4;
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
        catalog.Database.MergePages = 4;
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
        catalog.Database.MergePages = 16;
        var tags = catalog.Create(LinkedTags);
        var steps = 0;
        catalog.Database.AfterSyncTransaction = phase =>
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
        catalog.Database.MergePages = 16;

        // issue #428 without threads and without a clock: two refreshes after every step are the two segments that two threads
        // commit between any two steps. Each is work for the next step with usermerge 2, so no step finds nothing left — the merge
        // ends by the steps the bytes of the file take, and sixteen more (the pages of this file are 4,096 bytes; twice the file
        // for what the sync itself adds). Past that number the test refreshes no more, so that a merge without this end fails
        // here and does not hang
        var most = (int)(2 * file / 16) + 16;
        var steps = 0;
        catalog.Database.AfterSyncTransaction = phase =>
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
        catalog.Database.MergePages = 64;

        // a step writes at least its number of leaves of about 4,050 bytes, and the merge writes no more of them than the search
        // index holds: after the steps that the bytes of the whole file take, and sixteen more, the merge is through — the number
        // does not grow with the time the threads refresh (the pages of this file are 4,096 bytes). The test counts the steps and
        // not the time: a sync that takes more of them is cancelled, so that a merge without an end fails here and does not hang
        var most = (int)(2 * file / 64) + 16;
        var steps = 0;
        using var tooMany = new CancellationTokenSource();
        catalog.Database.AfterSyncTransaction = phase =>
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

    private static void AfterTheRefreshes(TestDatabase database, LuiCatalog catalog, LuiLinkedIndex<long> tags)
    {
        // the lease went with the last step: the next sync takes it, and with nothing refreshed beside it its merge leaves one segment
        tags.Search("torte").Hits.Select(hit => hit.Key).ShouldContain(7L);
        catalog.Database.AfterSyncTransaction = null;
        tags.Sync(new LuiSyncOptions { BatchSize = 2_000 });
        Entries(database, "SELECT count(DISTINCT segid) FROM lui_tags_fts_idx").ShouldBe(1);
        tags.Check().IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void A_merge_that_a_refresh_leaves_fewer_segments_beside_than_it_merges_is_gone_on_with_to_its_end()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 3_400);
        using var catalog = database.Open();
        catalog.Database.MergePages = 4;
        var tags = catalog.Create(LinkedTags);
        var steps = 0;
        catalog.Database.AfterSyncTransaction = phase =>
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
        catalog.Database.MergePages = 4;
        var tags = catalog.Create(LinkedTags);
        var flags = new List<bool>();
        catalog.Database.AfterSyncTransaction = phase =>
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
        merge.CommandText = LinkedSource.MergeSql("lui_tags_fts");
        merge.Parameters.AddWithValue("$pages", 4_096);
        var before = Scalar(connection, LinkedSource.TotalChangesSql);
        merge.ExecuteNonQuery();
        (Scalar(connection, LinkedSource.TotalChangesSql) - before).ShouldBe(1, "one more step finds nothing left");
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

    [Fact]
    public void The_write_ahead_log_is_not_the_whole_index_when_another_writer_commits_between_the_batches()
    {
        // review of #291, B2: SQLite starts the log over only when the connection that begins to write has read nothing from it. A writer of the
        // application that commits between two batches leaves frames that are not backfilled, the log is not started over, and without the sync's
        // own checkpoint right before its transaction it grows by every batch: to the size of the whole index
        using var database = new TestDatabase();

        // the catalog makes the file first: a file that LUI creates is in write-ahead logging, one that the application made keeps its mode
        using var catalog = database.Open();
        Run(database, Table);
        Fill(database, 6_000);
        var tags = catalog.Create(LinkedTags);
        var peak = 0L;
        catalog.Database.AfterSyncTransaction = _ =>
        {
            Run(database, "UPDATE tag SET usage_count = usage_count + 1 WHERE id = 1;");
            var log = new FileInfo(database.FilePath + "-wal");
            peak = Math.Max(peak, log.Exists ? log.Length : 0);
        };

        tags.Sync(new LuiSyncOptions { BatchSize = 100 });

        var size = (long)(database.FileMegabytes() * 1_048_576);
        peak.ShouldBeGreaterThan(0);
        ((double)peak).ShouldBeLessThan(size, "the log is smaller than the database — a batch and a little (a third of it, measured); without the checkpoint it is three and a third times the database: every batch went through it");
    }

    [Fact]
    public void A_sync_leaves_no_more_of_the_write_ahead_log_than_its_limit_however_large_its_largest_transaction_was()
    {
        // issue #342: the log is started over and not truncated before a transaction; what cuts the file is the limit of the run, at the
        // commit of the first transaction after a restart — without it the file keeps the size of the largest transaction for good
        using var database = new TestDatabase();
        using var catalog = database.Open();
        Run(database, Table);
        Fill(database, 60_000);
        var tags = catalog.Create(LinkedTags);
        var peak = 0L;
        catalog.Database.AfterSyncTransaction = _ => peak = Math.Max(peak, LogBytes(database));

        // one batch for the whole table: a transaction that is larger than the limit
        tags.Sync(new LuiSyncOptions { BatchSize = 60_000 });
        peak.ShouldBeGreaterThan(LinkedSync.LogLimitBytes, "the test needs a transaction that is larger than the limit");

        // the steps of the merge are small transactions after a restart: the file is cut by the end of the sync
        LogBytes(database).ShouldBeLessThanOrEqualTo(LinkedSync.LogLimitBytes, "after the sync with the large transaction");

        // and it stays so over a sync that changes nothing
        tags.Sync(new LuiSyncOptions { BatchSize = 1_000 });

        LogBytes(database).ShouldBeLessThanOrEqualTo(LinkedSync.LogLimitBytes);
    }

    [Fact]
    public void The_connection_of_a_sync_goes_back_to_the_pool_with_the_limit_of_the_log_it_had()
    {
        // issue #342: the limit is a setting of the connection, and the pool does not give a connection its pragmas again (issue #237): a
        // limit that stayed would cut the log of the application in every later write of LUI on that connection
        using var database = new TestDatabase();
        using var catalog = database.Open();
        Run(database, Table);
        Fill(database, 40);
        var tags = catalog.Create(LinkedTags);

        // a limit of their own, and not the default of SQLite: a sync that put back a fixed value would not be seen otherwise
        PragmaOfThePool(catalog, "journal_size_limit = 1234567");
        var before = LogLimitsOfThePool(catalog);
        before.ShouldAllBe(limit => limit == 1_234_567, "the test needs a limit that is neither the default nor the one of the sync");

        tags.Sync(new LuiSyncOptions { BatchSize = 10 });
        LogLimitsOfThePool(catalog).ShouldBe(before, "after a complete sync");

        using var cancellation = new CancellationTokenSource();
        Should.Throw<OperationCanceledException>(() => tags.Sync(
            new LuiSyncOptions { BatchSize = 10, Progress = Hear(report => { if (report.Batches == 1) { cancellation.Cancel(); } }) },
            cancellation.Token));
        LogLimitsOfThePool(catalog).ShouldBe(before, "after a cancelled sync");

        Run(database, "ALTER TABLE tag RENAME COLUMN name TO title;");
        Should.Throw<LuiLinkedTableException>(() => tags.Sync(new LuiSyncOptions { BatchSize = 10 }));
        LogLimitsOfThePool(catalog).ShouldBe(before, "after a sync that threw");
    }

    [Fact]
    public void The_connection_of_a_sync_goes_back_to_the_pool_with_the_busy_timeout_of_the_catalog()
    {
        // review of #291, round 2, B1: the sync sets the busy timeout to 0 for its checkpoint and puts it back; the pool does not give a connection that it
        // configured before its pragmas again (issue #237), so a timeout that stayed 0 would be the timeout of every later write of LUI for the life of the pool
        using var database = new TestDatabase();
        using var catalog = database.Open(new LuiCatalogOptions { Pragmas = new LuiPragmas { BusyTimeout = TimeSpan.FromSeconds(3) } });
        Run(database, Table);
        Fill(database, 40);
        var tags = catalog.Create(LinkedTags);

        // a sync that completes, one that is cancelled, one that throws
        tags.Sync(new LuiSyncOptions { BatchSize = 10 });
        BusyTimeoutsOfThePool(catalog).ShouldAllBe(timeout => timeout == 3_000, "after a complete sync");

        using var cancellation = new CancellationTokenSource();
        Should.Throw<OperationCanceledException>(() => tags.Sync(
            new LuiSyncOptions { BatchSize = 10, Progress = Hear(report => { if (report.Batches == 1) { cancellation.Cancel(); } }) },
            cancellation.Token));
        BusyTimeoutsOfThePool(catalog).ShouldAllBe(timeout => timeout == 3_000, "after a cancelled sync");

        Run(database, "ALTER TABLE tag RENAME COLUMN name TO title;");
        Should.Throw<LuiLinkedTableException>(() => tags.Sync(new LuiSyncOptions { BatchSize = 10 }));
        BusyTimeoutsOfThePool(catalog).ShouldAllBe(timeout => timeout == 3_000, "after a sync that threw");
    }

    [Fact]
    [Trait("Category", "Timing")]
    public async Task A_write_of_LUI_after_a_sync_waits_for_a_lock_that_is_held_for_a_while_and_does_not_fail_at_once()
    {
        // the busy timeout of the catalog is 15 s; the lock is held for 2.5 s — longer than the one second that the provider retries on its own (ADR-0046), shorter than
        // the timeout: a connection that came back from the sync with a timeout of 0 fails after that second, one that came back right waits and writes
        using var database = new TestDatabase();
        using var catalog = database.Open(new LuiCatalogOptions { Pragmas = new LuiPragmas { BusyTimeout = TimeSpan.FromSeconds(15) } });
        Run(database, Table);
        Fill(database, 20);
        var tags = catalog.Create(LinkedTags);
        var embedded = catalog.Create(new LuiIndexDefinition<long>("other", index => index.SingleWord()));
        tags.Sync(new LuiSyncOptions { BatchSize = 10 });

        using var holder = database.Connect();
        using (var begin = holder.CreateCommand())
        {
            begin.CommandText = "BEGIN IMMEDIATE;";
            begin.ExecuteNonQuery();
        }

        var write = Task.Run(() => embedded.Upsert(1, "vegan"));
        await Task.Delay(TimeSpan.FromMilliseconds(2_500));
        write.IsCompleted.ShouldBeFalse("the write waits for the lock — it did not fail after the retry of the provider");
        using (var commit = holder.CreateCommand())
        {
            commit.CommandText = "COMMIT;";
            commit.ExecuteNonQuery();
        }

        await write.WaitAsync(Deadline);
        embedded.Search("veg").Hits.ShouldHaveSingleItem();
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void The_checkpoint_of_the_sync_does_not_wait_for_a_reader_that_holds_a_snapshot_of_the_log()
    {
        // review of #291, round 3, B1: the checkpoint that starts the log over would wait for the reader — and with the busy timeout of the catalog, in every
        // transaction of the sync, holding SQLite's writer lock and locking out the writers of the application. It never waits. The busy timeout is 10 s; a wait
        // of it, in even one transaction, takes the sync past the bound of 8 s — the sync itself, five batches, takes a few hundred milliseconds
        using var database = new TestDatabase();
        using var catalog = database.Open(new LuiCatalogOptions { Pragmas = new LuiPragmas { BusyTimeout = TimeSpan.FromSeconds(10) } });
        Run(database, Table);
        Fill(database, 50);
        var tags = catalog.Create(LinkedTags);

        using var reader = database.Connect();
        using (var begin = reader.CreateCommand())
        {
            begin.CommandText = "BEGIN; SELECT count(*) FROM tag;";
            begin.ExecuteScalar();
        }

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var report = tags.Sync(new LuiSyncOptions { BatchSize = 10 });
        clock.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(8), "a checkpoint that waited for the reader would take the busy timeout, 10 s, in each transaction");

        report.Indexed.ShouldBe(50);
        using var end = reader.CreateCommand();
        end.CommandText = "COMMIT;";
        end.ExecuteNonQuery();
    }

    [Fact]
    [Trait("Category", "Timing")]
    public async Task LongestLock_does_not_count_the_time_the_sync_waited_for_the_lock_of_the_application()
    {
        // review of #291, round 3, B2: the application holds the write lock for 1.5 s while the sync starts. The sync waits — that is the application's lock, not
        // the sync's: no transaction of the sync held the file for more than a few milliseconds, and the report says so (bound: one second, headroom for a slow runner)
        using var database = new TestDatabase();
        using var catalog = database.Open(new LuiCatalogOptions { Pragmas = new LuiPragmas { BusyTimeout = TimeSpan.FromSeconds(15) } });
        Run(database, Table);
        Fill(database, 30);
        var tags = catalog.Create(LinkedTags);

        using var holder = database.Connect();
        using (var begin = holder.CreateCommand())
        {
            begin.CommandText = "BEGIN IMMEDIATE;";
            begin.ExecuteNonQuery();
        }

        var sync = Task.Run(() => tags.Sync(new LuiSyncOptions { BatchSize = 10 }));
        await Task.Delay(TimeSpan.FromMilliseconds(1_500));
        sync.IsCompleted.ShouldBeFalse("the sync waits for the lock of the application");
        using (var commit = holder.CreateCommand())
        {
            commit.CommandText = "COMMIT;";
            commit.ExecuteNonQuery();
        }

        var report = await sync.WaitAsync(Deadline);

        report.Indexed.ShouldBe(30);
        report.LongestLock.ShouldBeLessThan(TimeSpan.FromSeconds(1), "the wait for the lock is not time that the sync held it");
    }

    // ---- the catalog and the sync ------------------------------------------------------------------------------------

    [Fact]
    public async Task A_catalog_that_is_disposed_during_the_sync_waits_for_it_and_the_lease_is_released_at_its_end()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 30);
        var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        using var paused = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();

        var sync = Task.Run(() => tags.Sync(PausingAfterTheFirstBatch(paused, resume)));
        paused.Wait(Deadline).ShouldBeTrue();

        var disposing = Task.Run(catalog.Dispose);
        SpinWait.SpinUntil(() => Record.Exception(() => tags.Count()) is ObjectDisposedException, Deadline).ShouldBeTrue("a call after Dispose is refused");
        resume.Set();

        (await sync.WaitAsync(Deadline)).Indexed.ShouldBe(30, "the sync that was running is let finish: Dispose waits for it");
        await disposing.WaitAsync(Deadline);
        using var reopened = LuiCatalog.Open(database.FilePath);
        reopened.Index(LinkedTags).NeedsInitialSync.ShouldBeFalse();
        Lease(database).Owner.ShouldBeNull();
    }

    [Fact]
    public void The_typo_dictionary_is_rebuilt_once_after_the_batches_and_not_while_they_run()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "kuchen", 5), (2, "torte", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(Corrected);
        tags.Sync();
        tags.WarmUpTypoDictionary();
        Run(database, "UPDATE tag SET name = 'zimtstern' WHERE id = 1; INSERT INTO tag(id, name) VALUES (3, 'kuchen2');");
        var states = new List<LuiTypoDictionaryState>();

        tags.Sync(new LuiSyncOptions { BatchSize = 1, Progress = Hear(_ => states.Add(tags.TypoDictionaryState)) });

        states.ShouldAllBe(state => state == LuiTypoDictionaryState.Current, "the batches do not touch the dictionary — it is rebuilt after them, from the table as it is then");
        tags.TypoDictionaryState.ShouldBe(LuiTypoDictionaryState.Current);
        tags.Search("zimtsten", new LuiQueryOptions { TypoTolerance = true }).Hits.Select(hit => hit.Text).Contains("zimtstern", StringComparer.Ordinal).ShouldBeTrue("the new word is in the dictionary again");
    }

    [Fact]
    public void The_report_counts_the_rows_the_sync_wrote_and_the_rows_it_removed()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "kuchen", 5), (2, "torte", 5), (3, "keks", 5), (4, "brot", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);

        var first = tags.Sync();
        var unchanged = tags.Sync();
        Run(database, "UPDATE tag SET name = 'zimtstern' WHERE id = 1; UPDATE tag SET usage_count = 9 WHERE id = 2; DELETE FROM tag WHERE id = 4;");
        var changed = tags.Sync();

        first.Written.ShouldBe(4, "every row of a new index is written");
        (unchanged.Written, unchanged.Removed).ShouldBe((0, 0), "a sync of an unchanged table writes and removes nothing");
        unchanged.Indexed.ShouldBe(4, "Indexed counts the entries of the index, not what the sync wrote");
        (changed.Written, changed.Removed, changed.Indexed).ShouldBe((2, 1, 3), "a new text and a new weight are written, the row that is gone is removed");
    }

    [Fact]
    public void A_sync_that_changed_nothing_leaves_the_typo_dictionary_as_it_is()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "kuchen", 5), (2, "kuchem", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(Corrected);
        tags.Sync();
        tags.WarmUpTypoDictionary();
        Run(database, "DELETE FROM tag WHERE id = 2;");
        tags.Refresh(2); // the entry goes, its word lingers in the dictionary (ADR-0025, point 2)

        var report = tags.Sync();

        (report.Written, report.Removed).ShouldBe((0, 0));
        tags.Search("kuchem", new LuiQueryOptions { TypoTolerance = true }).Hits.ShouldBeEmpty("the word that lingers is still known: a rebuild would have corrected the query to 'kuchen'");
    }

    [Fact]
    public void A_sync_that_wrote_a_row_rebuilds_the_typo_dictionary_and_the_word_of_a_row_that_is_gone_leaves_it()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "torte", 5), (2, "kuchem", 5), (3, "kuchen", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(Corrected);
        tags.Sync();
        tags.WarmUpTypoDictionary();
        Run(database, "DELETE FROM tag WHERE id = 2; UPDATE tag SET name = 'zimtstern' WHERE id = 1;");
        tags.Refresh(2);

        var report = tags.Sync();

        report.Written.ShouldBe(1);
        tags.Search("zimtsten", new LuiQueryOptions { TypoTolerance = true }).Hits.Select(hit => hit.Text).Contains("zimtstern", StringComparer.Ordinal).ShouldBeTrue("the new word is in the dictionary");
        tags.Search("kuchem", new LuiQueryOptions { TypoTolerance = true }).Hits.Select(hit => hit.Text).Contains("kuchen", StringComparer.Ordinal).ShouldBeTrue("the dictionary was rebuilt: 'kuchem' is not known any more, the query is corrected to 'kuchen'");
    }

    [Fact]
    public void A_sync_that_removed_a_row_rebuilds_the_typo_dictionary()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "kuchen", 5), (2, "kuchem", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(Corrected);
        tags.Sync();
        tags.WarmUpTypoDictionary();
        Run(database, "DELETE FROM tag WHERE id = 2;");

        var report = tags.Sync();

        (report.Written, report.Removed).ShouldBe((0, 1));
        tags.Search("kuchem", new LuiQueryOptions { TypoTolerance = true }).Hits.Select(hit => hit.Text).Contains("kuchen", StringComparer.Ordinal).ShouldBeTrue("'kuchem' left the dictionary: the query is corrected");
    }

    [Fact]
    public void A_typo_dictionary_that_is_not_built_stays_not_built_after_a_sync()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "kuchen", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(Corrected);

        tags.Sync();
        Run(database, "UPDATE tag SET name = 'zimtstern' WHERE id = 1;");
        tags.Sync();

        tags.TypoDictionaryState.ShouldBe(LuiTypoDictionaryState.NotBuilt);
    }

    [Fact]
    public void A_sync_after_one_that_ended_half_way_rebuilds_the_typo_dictionary_although_it_changes_nothing_itself()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "kuchen", 5), (2, "torte", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(Corrected);
        tags.Sync();
        tags.WarmUpTypoDictionary();
        Run(database, "UPDATE tag SET name = 'zimtstern' WHERE id = 1;");
        using var cancel = new CancellationTokenSource();
        var options = new LuiSyncOptions { BatchSize = 1, Progress = Hear(_ => cancel.Cancel()) };

        Should.Throw<OperationCanceledException>(() => tags.Sync(options, cancel.Token));
        var second = tags.Sync();

        second.Written.ShouldBe(0, "the first sync wrote the row before it was cancelled");
        tags.Search("zimtsten", new LuiQueryOptions { TypoTolerance = true }).Hits.Select(hit => hit.Text).Contains("zimtstern", StringComparer.Ordinal).ShouldBeTrue("the words of the half sync are in the dictionary now");
    }

    [Fact]
    public void A_sync_after_one_that_ended_half_way_on_another_handle_rebuilds_the_typo_dictionary_too()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "kuchen", 5), (2, "torte", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(Corrected);
        tags.Sync();
        tags.WarmUpTypoDictionary();
        Run(database, "UPDATE tag SET name = 'zimtstern' WHERE id = 1;");
        using var cancel = new CancellationTokenSource();
        var options = new LuiSyncOptions { BatchSize = 1, Progress = Hear(_ => cancel.Cancel()) };
        Should.Throw<OperationCanceledException>(() => tags.Sync(options, cancel.Token));

        var other = catalog.Index(Corrected); // another handle of the same index: the dictionary is the same
        var second = other.Sync();

        second.Written.ShouldBe(0);
        tags.Search("zimtsten", new LuiQueryOptions { TypoTolerance = true }).Hits.Select(hit => hit.Text).Contains("zimtstern", StringComparer.Ordinal).ShouldBeTrue("the mark belongs to the dictionary, not to the handle");
    }

    [Fact]
    public void The_report_of_an_index_with_text_keys_counts_the_rows_the_sync_wrote_and_removed()
    {
        using var database = new TestDatabase();
        Run(database, "CREATE TABLE tag(id TEXT PRIMARY KEY, name TEXT, usage_count INTEGER NOT NULL DEFAULT 0) WITHOUT ROWID;");
        Run(database, "INSERT INTO tag VALUES ('a', 'kuchen', 5), ('b', 'torte', 5), ('c', 'keks', 5);");
        using var catalog = database.Open();
        var tags = catalog.Create(new LuiLinkedIndexDefinition<string>("tags_by_text", index => index.SingleWord().LinkTo("tag", "id", "name", weight: "usage_count")));

        var first = tags.Sync();
        var unchanged = tags.Sync();
        Run(database, "UPDATE tag SET name = 'zimtstern' WHERE id = 'a'; DELETE FROM tag WHERE id = 'c';");
        var changed = tags.Sync();

        (first.Written, unchanged.Written, unchanged.Removed).ShouldBe((3, 0, 0));
        (changed.Written, changed.Removed).ShouldBe((1, 1));
    }

    [Fact]
    public void The_mark_of_a_sync_that_ended_half_way_is_cleared_by_the_rebuild_after_it()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "torte", 5), (2, "kuchem", 5), (3, "kuchen", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(Corrected);
        tags.Sync();
        tags.WarmUpTypoDictionary();
        Run(database, "UPDATE tag SET name = 'torten' WHERE id = 1;");
        using var cancel = new CancellationTokenSource();
        Should.Throw<OperationCanceledException>(() => tags.Sync(new LuiSyncOptions { BatchSize = 1, Progress = Hear(_ => cancel.Cancel()) }, cancel.Token));
        tags.Sync().Written.ShouldBe(0, "the cancelled sync wrote the row"); // rebuilds because of the mark and clears it
        Run(database, "DELETE FROM tag WHERE id = 2;");
        tags.Refresh(2); // the entry goes, its word lingers

        var third = tags.Sync();

        (third.Written, third.Removed).ShouldBe((0, 0));
        tags.Search("kuchem", new LuiQueryOptions { TypoTolerance = true }).Hits.ShouldBeEmpty("no rebuild ran: the mark was cleared by the one before");
    }

    [Fact]
    public async Task A_sync_that_ends_while_the_dictionary_is_being_built_makes_the_next_sync_rebuild_it()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "kuchen", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(Corrected);
        tags.Sync();
        Run(database, "INSERT INTO tag(id, name) VALUES (2, 'zimtstern');");
        using var read = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        catalog.Database.TypoTextsReading = began =>
        {
            if (!began)
            {
                read.Set(); // the build has read the entries: the new row is not among them
                release.Wait(Deadline);
            }
        };
        var warming = Task.Run(() => tags.WarmUpTypoDictionary());
        read.Wait(Deadline).ShouldBeTrue();

        var during = tags.Sync();
        release.Set();
        await warming.WaitAsync(Deadline);
        var after = tags.Sync();

        during.Written.ShouldBe(1);
        after.Written.ShouldBe(0, "the row is in the index since the first sync");
        tags.Search("zimtsten", new LuiQueryOptions { TypoTolerance = true }).Hits.Select(hit => hit.Text).Contains("zimtstern", StringComparer.Ordinal).ShouldBeTrue("the sync after the build rebuilt it with the row of the sync before");
    }

    [Fact]
    public void A_sync_after_a_refresh_writes_nothing_also_for_texts_with_characters_that_are_more_than_one_byte()
    {
        // issue #336: a refresh reads the bytes of the text once and takes the fingerprint and the string from them — the fingerprint a sync takes
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "Äpfel & Öl", 5), (2, "Straße", 5), (3, "Schneemann ☃", 5), (4, "Pferd 🐎 und Käse", 5), (5, "plain", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        tags.Sync();
        Run(database, "UPDATE tag SET name = name || ' neu' WHERE id IN (1, 2, 3, 4);");
        for (var id = 1; id <= 4; id++)
        {
            tags.Refresh(id).ShouldBeTrue();
        }

        var report = tags.Sync();

        report.Written.ShouldBe(0, "the fingerprint of a refresh is the one a sync takes for the same row");
        tags.Search("Straße neu").Hits.ShouldHaveSingleItem().Key.ShouldBe(2);
        tags.Search("Käse neu").Hits.ShouldHaveSingleItem().Key.ShouldBe(4);
    }

    [Fact]
    public void A_refresh_teaches_a_built_dictionary_the_words_of_a_text_with_characters_that_are_more_than_one_byte()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "kuchen", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(Corrected);
        tags.Sync();
        tags.WarmUpTypoDictionary();
        Run(database, "UPDATE tag SET name = 'Käsekuchen' WHERE id = 1;");

        tags.Refresh(1).ShouldBeTrue();

        tags.Search("Käsekuchn", new LuiQueryOptions { TypoTolerance = true }).Hits.Select(hit => hit.Text).Contains("Käsekuchen", StringComparer.Ordinal).ShouldBeTrue("the string of the text is the one the file holds");
    }

    [Theory]
    [InlineData("UTF-16le")]
    [InlineData("UTF-16be")]
    public void A_refresh_in_a_file_that_stores_its_texts_as_utf_16_teaches_the_dictionary_the_real_words_and_a_sync_writes_nothing_after_it(string encoding)
    {
        // the file of the application can hold its texts in another encoding than the files LUI creates (issue #336, review of #363)
        using var database = new TestDatabase();
        Run(database, $"PRAGMA encoding = '{encoding}';");
        Run(database, Table);
        Insert(database, (1, "kuchen", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(Corrected);
        tags.Sync();
        tags.WarmUpTypoDictionary();
        Run(database, "UPDATE tag SET name = 'Käsekuchen' WHERE id = 1;");

        tags.Refresh(1).ShouldBeTrue();
        var report = tags.Sync();

        report.Written.ShouldBe(0, "the fingerprint of a refresh is the one of a sync, in any encoding");
        tags.Search("Käsekuchn", new LuiQueryOptions { TypoTolerance = true }).Hits.Select(hit => hit.Text).Contains("Käsekuchen", StringComparer.Ordinal).ShouldBeTrue("the dictionary learned the word as the application wrote it");
    }

    // ---- helpers ----------------------------------------------------------------------------------------------------

    /// <summary>The first call of the progress after the first batch: another catalog drops the index and creates it again — a swap, between two batches.</summary>
    private static void SwapOnce(LuiSyncReport report, LuiCatalog other, LuiLinkedIndexDefinition<long> definition)
    {
        if (report.Batches != 1)
        {
            return;
        }

        other.DropIndex("tags");
        _ = other.Create(definition);
    }

    /// <summary>Batches of 10; after the first one the sync tells the test and waits — outside of every lock — until the test lets it go.</summary>
    private static LuiSyncOptions PausingAfterTheFirstBatch(ManualResetEventSlim paused, ManualResetEventSlim mayGo) =>
        new()
        {
            BatchSize = 10,
            Progress = Hear(report =>
            {
                if (report.Batches == 1)
                {
                    paused.Set();
                    mayGo.Wait(Deadline).ShouldBeTrue();
                }
            }),
        };

    private static int Count(List<string> phases, string phase) => phases.Count(seen => string.Equals(seen, phase, StringComparison.Ordinal));

    private static Inline<LuiSyncReport> Hear(Action<LuiSyncReport> action) => new(action);

    /// <summary>A progress that runs on the thread of the sync, right where it is told: <c>Progress&lt;T&gt;</c> would post it to the pool.</summary>
    private sealed class Inline<T>(Action<T> action) : IProgress<T>
    {
        public void Report(T value) => action(value);
    }

    /// <summary>A clock that stands still until the test moves it, and whose local time is not UTC.</summary>
    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 11, 22, 9, 0, 0, TimeSpan.Zero);

        public DateTimeOffset Start { get; } = new(2026, 11, 22, 9, 0, 0, TimeSpan.Zero);

        public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.CreateCustomTimeZone("lui-test-zone", TimeSpan.FromHours(14), "lui-test-zone", "lui-test-zone");

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private static void Fill(TestDatabase database, int count, string prefix = "kuchen") =>
        Run(
            database,
            $"WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < {count}) "
            + $"INSERT INTO tag(id, name, usage_count) SELECT i, '{prefix}' || i, i % 7 FROM n;");

    /// <summary>Threads that refresh the rows of the table one after the other, without a pause, until they are told to stop.</summary>
    private static Task[] RefreshWithoutAPause(LuiLinkedIndex<long> tags, int threads, int rows, StrongBox<int> refreshed, CancellationToken stop) =>
    [
        .. Enumerable.Range(0, threads).Select(thread => Task.Run(
            () =>
            {
                for (var i = 0; !stop.IsCancellationRequested; i++)
                {
                    tags.Refresh(1 + (((thread * 1_000) + i) % rows)).ShouldBeTrue();
                    Interlocked.Increment(ref refreshed.Value);
                }
            },
            TestContext.Current.CancellationToken)),
    ];

    private static async Task Refreshed(StrongBox<int> refreshed, int enough, Task[] refreshing)
    {
        var deadline = DateTime.UtcNow.AddMinutes(1);
        while (Volatile.Read(ref refreshed.Value) < enough)
        {
            refreshing.ShouldAllBe(thread => !thread.IsCompleted, "the threads refresh");
            DateTime.UtcNow.ShouldBeLessThan(deadline, "the threads get to refresh");
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>The <c>busy_timeout</c> of write connections of the pool, as they are handed out — three at once, so that the one the sync used is among them.</summary>
    private static List<long> BusyTimeoutsOfThePool(LuiCatalog catalog) => PragmaOfThePool(catalog, "busy_timeout");

    /// <summary>The <c>journal_size_limit</c> of write connections of the pool, as they are handed out.</summary>
    private static List<long> LogLimitsOfThePool(LuiCatalog catalog) => PragmaOfThePool(catalog, "journal_size_limit");

    private static long LogBytes(TestDatabase database)
    {
        var log = new FileInfo(database.FilePath + "-wal");
        return log.Exists ? log.Length : 0;
    }

    private static List<long> PragmaOfThePool(LuiCatalog catalog, string pragma)
    {
        var connections = new List<SqliteConnection>();
        try
        {
            for (var i = 0; i < 3; i++)
            {
                connections.Add(catalog.Database.OpenConnection());
            }

            return [.. connections.Select(connection =>
            {
                using var command = connection.CreateCommand();
                command.CommandText = $"PRAGMA {pragma};";
                return (long)command.ExecuteScalar()!;
            })];
        }
        finally
        {
            foreach (var connection in connections)
            {
                connection.Dispose();
            }
        }
    }

    private static long Generation(TestDatabase database) =>
        database.Scalar<long>("SELECT sync_generation FROM lui_meta WHERE index_name = 'tags'");

    private static long Entries(TestDatabase database, string sql) => database.Scalar<long>(sql);

    private static (string? Owner, long? Expires) Lease(TestDatabase database)
    {
        using var connection = database.Connect();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT sync_lease_owner, sync_lease_expires FROM lui_meta WHERE index_name = 'tags';";
        using var reader = command.ExecuteReader();
        reader.Read().ShouldBeTrue("the index has its row in lui_meta");
        return (reader.IsDBNull(0) ? null : reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetInt64(1));
    }

    private static void PlantLease(TestDatabase database, string owner, DateTimeOffset expires)
    {
        using var connection = database.Connect();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE lui_meta SET sync_lease_owner = $owner, sync_lease_expires = $expires WHERE index_name = 'tags';";
        command.Parameters.AddWithValue("$owner", owner);
        command.Parameters.AddWithValue("$expires", expires.ToUnixTimeMilliseconds());
        command.ExecuteNonQuery();
    }

    private static long Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)command.ExecuteScalar()!;
    }
}
