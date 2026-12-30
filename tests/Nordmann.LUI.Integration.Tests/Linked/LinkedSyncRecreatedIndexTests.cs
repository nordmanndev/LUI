using Shouldly;
using static Nordmann.LUI.Integration.Tests.Linked.LinkedSyncScene;
using static Nordmann.LUI.Integration.Tests.Linked.LinkedTable;

namespace Nordmann.LUI.Integration.Tests.Linked;

/// <summary>
/// An index that is dropped or created again between two batches of a linked sync (#271, ADR-0075, ADR-0077): the sync stops,
/// says which of the two happened, and the new index gets nothing from it.
/// <para>
/// The sync is driven from inside: <c>LuiSyncOptions.Progress</c> is called after every batch, outside of every lock, on the
/// thread of the sync — a test that wants something to happen between two batches does it there, and nothing waits for a clock.
/// </para>
/// </summary>
public sealed class LinkedSyncRecreatedIndexTests
{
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
        catalog.Database.Seams.AfterSchemaCheck = () =>
        {
            // the transactions of the sync: the lease, the first batch, the second batch — the swap starts inside the second one
            if (++checks != 3)
            {
                return;
            }

            catalog.Database.Seams.AfterSchemaCheck = null;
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
        catalog.Database.Seams.AfterSchemaCheck = null;

        await (swap ?? throw new InvalidOperationException("the seam did not run")).WaitAsync(Deadline);
        failure.ShouldBeOfType<LuiDefinitionMismatchException>();
        Entries(database, "SELECT count(*) FROM lui_tags_entries").ShouldBe(0, "the new index is empty: the batches before the swap went into the index that was dropped");
    }
}
