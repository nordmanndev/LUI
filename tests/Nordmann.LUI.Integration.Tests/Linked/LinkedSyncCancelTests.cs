using Shouldly;
using static Nordmann.LUI.Integration.Tests.Linked.LinkedSyncScene;
using static Nordmann.LUI.Integration.Tests.Linked.LinkedTable;

namespace Nordmann.LUI.Integration.Tests.Linked;

/// <summary>
/// A linked sync that is cancelled or fails (#271, ADR-0077): it keeps the batches it committed, removes nothing that was not
/// removed yet, leaves <c>NeedsInitialSync</c> as it was and releases its lease.
/// <para>
/// The sync is driven from inside: <c>LuiSyncOptions.Progress</c> is called after every batch, outside of every lock, on the
/// thread of the sync — a test that wants something to happen between two batches does it there, and nothing waits for a clock.
/// </para>
/// </summary>
public sealed class LinkedSyncCancelTests
{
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
}
