using Nordmann.LUI.Indexes;
using Shouldly;
using static Nordmann.LUI.Integration.Tests.Linked.LinkedSyncScene;
using static Nordmann.LUI.Integration.Tests.Linked.LinkedTable;

namespace Nordmann.LUI.Integration.Tests.Linked;

/// <summary>
/// What a linked sync leaves on the file and on its connection (#342, ADR-0077): the write-ahead log stays within its limit,
/// the connection goes back to the pool with the settings it had, a write after the sync waits for a lock, and the report
/// counts the lock of LUI and not the wait for the application.
/// <para>
/// The sync is driven from inside: <c>LuiSyncOptions.Progress</c> is called after every batch, outside of every lock, on the
/// thread of the sync — a test that wants something to happen between two batches does it there, and nothing waits for a clock.
/// </para>
/// </summary>
public sealed class LinkedSyncLogAndLockTests
{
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
        catalog.Database.Seams.AfterSyncTransaction = _ =>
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
        catalog.Database.Seams.AfterSyncTransaction = _ => peak = Math.Max(peak, LogBytes(database));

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
        // review of #291, round 3, B2: the application holds the write lock for two seconds while the sync starts. The sync waits — that is the application's
        // lock, not the sync's. The bound (#473): what the sync held is at most the time it ran after the application let go of the lock, and the checkpoint
        // before its first transaction, which runs while the application still holds the lock and is counted. The first is measured here and grows with a
        // slow machine; the second gets a second. A wait that is counted is nearly the two seconds, on every machine
        var hold = TimeSpan.FromSeconds(2);
        var forTheFirstCheckpoint = TimeSpan.FromSeconds(1);
        using var database = new TestDatabase();
        using var catalog = database.Open(new LuiCatalogOptions { Pragmas = new LuiPragmas { BusyTimeout = TimeSpan.FromSeconds(15) } });
        Run(database, Table);
        Fill(database, 30);
        var tags = catalog.Create(LinkedTags);

        // the end of every transaction of the sync, for the message of a failure: it says which transaction was the long one
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var transactions = new System.Collections.Concurrent.ConcurrentQueue<string>();
        catalog.Database.Seams.AfterSyncTransaction = phase => transactions.Enqueue(FormattableString.Invariant($"{phase} ended at {clock.Elapsed.TotalMilliseconds:F0} ms"));

        using var holder = database.Connect();
        using (var begin = holder.CreateCommand())
        {
            begin.CommandText = "BEGIN IMMEDIATE;";
            begin.ExecuteNonQuery();
        }

        var started = TimeSpan.Zero;
        var sync = Task.Run(() =>
        {
            started = clock.Elapsed;
            return tags.Sync(new LuiSyncOptions { BatchSize = 10 });
        });
        await Task.Delay(hold);
        sync.IsCompleted.ShouldBeFalse("the sync waits for the lock of the application");
        var letGo = clock.Elapsed;
        using (var commit = holder.CreateCommand())
        {
            commit.CommandText = "COMMIT;";
            commit.ExecuteNonQuery();
        }

        var report = await sync.WaitAsync(Deadline);
        var theSyncAlone = clock.Elapsed - letGo;

        report.Indexed.ShouldBe(30);
        report.LongestLock.ShouldBeLessThan(
            theSyncAlone + forTheFirstCheckpoint,
            FormattableString.Invariant(
                $"the wait for the lock is not time that the sync held it — the sync started at {started.TotalMilliseconds:F0} ms, the application let go at {letGo.TotalMilliseconds:F0} ms, the sync ended {theSyncAlone.TotalMilliseconds:F0} ms later; {string.Join(", ", transactions)}"));
    }
}
