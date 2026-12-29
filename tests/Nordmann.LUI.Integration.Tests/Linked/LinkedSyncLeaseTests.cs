using Shouldly;
using static Nordmann.LUI.Integration.Tests.Linked.LinkedSyncScene;
using static Nordmann.LUI.Integration.Tests.Linked.LinkedTable;

namespace Nordmann.LUI.Integration.Tests.Linked;

/// <summary>
/// One sync of a linked index runs at a time (#271, ADR-0077): it holds a <b>lease</b> in <c>lui_meta</c> that it renews with
/// every transaction and that another sync takes over only when it has expired. The expiry is the <c>TimeProvider</c> of the
/// catalog; the tests move it by hand.
/// <para>
/// The sync is driven from inside: <c>LuiSyncOptions.Progress</c> is called after every batch, outside of every lock, on the
/// thread of the sync — a test that wants something to happen between two batches does it there, and nothing waits for a clock.
/// </para>
/// </summary>
public sealed class LinkedSyncLeaseTests
{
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
}
