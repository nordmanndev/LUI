using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Shouldly;

namespace Nordmann.LUI.Integration.Tests.Concurrency;

/// <summary>
/// The write lock of a process has the limit of the busy timeout (issue #340, ADR-0092): a write of LUI's own that waits for
/// another write of its own process — a batch, a sync, <c>Optimize</c>, <c>Rebuild</c> — gives up after
/// <c>LuiPragmas.BusyTimeout</c>, with the <c>SQLITE_BUSY</c> a writer of another process causes (ADR-0046). It waited without
/// a limit before. A write that gives up has not begun its transaction: it leaves nothing behind.
/// </summary>
[Trait("Category", "Timing")]
public sealed class WriterLockTests(ITestOutputHelper output)
{
    private const string Table = "CREATE TABLE tag (id INTEGER PRIMARY KEY, name TEXT NOT NULL, usage_count INTEGER NOT NULL DEFAULT 0);";

    private const string Leases = "SELECT count(*) FROM lui_meta WHERE index_name = 'linked' AND sync_lease_owner IS NOT NULL;";

    private static readonly LuiIndexDefinition<long> Tags = new("tags", index => index.SingleWord());

    private static readonly LuiIndexDefinition<long> Words = new("words", index => index.SingleWord());

    private static readonly LuiLinkedIndexDefinition<long> Linked =
        new("linked", index => index.SingleWord().LinkTo("tag", "id", "name", weight: "usage_count"));

    private static readonly LuiCatalogOptions OneSecond = new() { Pragmas = new LuiPragmas { BusyTimeout = TimeSpan.FromSeconds(1) } };

    // The bounds, in the way of BusyTimeoutTests (issue #78): the lower bound is the claim, the upper bound proves the order
    // of magnitude on a loaded runner — and it is far below the wait of the batch, which ends only when the test lets it.
    // The lower bound leaves fifty milliseconds: the wait is the timer of the runtime, and the watch starts on another thread.
    private static readonly TimeSpan AtLeast = TimeSpan.FromMilliseconds(950);

    private static readonly TimeSpan Below = TimeSpan.FromSeconds(6);

    [Fact]
    public void A_single_write_gives_up_while_a_batch_of_its_process_holds_the_lock()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open(OneSecond);
        var tags = catalog.Create(Tags);
        tags.Upsert(1, "vegan");

        using var batch = new HeldBatch(tags);

        var (failure, waited) = Attempt(() => tags.Upsert(2, "vegetarian"), batch);

        output.WriteLine($"[writer lock] BusyTimeout = 1000 ms → the write waited {waited.TotalMilliseconds:F0} ms");
        var busy = failure.ShouldBeOfType<SqliteException>("the write gave up; without the limit it waits until the batch ends");
        busy.SqliteErrorCode.ShouldBe(5, "SQLITE_BUSY — the exception a writer of another process causes (ADR-0046)");
        busy.Message.ShouldContain("of this process", Case.Sensitive, "the message says who held the lock");
        busy.Message.ShouldContain("LuiPragmas.BusyTimeout", Case.Sensitive, "and names the setting");
        waited.ShouldBeGreaterThanOrEqualTo(AtLeast, "the write waited the busy timeout");
        waited.ShouldBeLessThan(Below, "and not longer");

        // nothing half done: the batch commits as if nobody had waited, the write that gave up left no row, and it works when repeated
        batch.Finish().ShouldBe(2);
        tags.Count().ShouldBe(3);
        tags.Search("vegetarian").Hits.ShouldBeEmpty("the write that gave up wrote nothing");
        tags.Upsert(2, "vegetarian");
        tags.Search("vegetarian").Hits.Count.ShouldBe(1);
        tags.Check().IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void Every_write_of_the_process_gives_up_while_another_holds_the_lock()
    {
        using var database = new TestDatabase();
        using (var connection = database.Connect())
        {
            using var command = connection.CreateCommand();
            command.CommandText = Table + " INSERT INTO tag (id, name) VALUES (1, 'kuchen'), (2, 'torte');";
            command.ExecuteNonQuery();
        }

        using var catalog = database.Open(OneSecond);
        var tags = catalog.Create(Tags);
        var words = catalog.Create(Words);
        var linked = catalog.Create(Linked);
        linked.Sync();
        tags.Upsert(1, "vegan");

        // the lock is the lock of the catalog: a batch of one index keeps the writes of every index of the file out
        var writes = new (string Name, Action Write)[]
        {
            ("Upsert", () => tags.Upsert(2, "vegetarian")),
            ("UpdateWeight", () => tags.UpdateWeight(1, 5)),
            ("UpdateWeightMany", () => tags.UpdateWeightMany([KeyValuePair.Create(1L, 6)])),
            ("UpdatePriority", () => tags.UpdatePriority(1, LuiPriority.High)),
            ("Remove", () => tags.Remove(1)),
            ("UpsertMany", () => tags.UpsertMany([new LuiEntry<long>(3, "roh")])),
            ("Sync of an embedded index", () => tags.Sync([new LuiEntry<long>(1, "vegan")])),
            ("Optimize", tags.Optimize),
            ("Rebuild", tags.Rebuild),
            ("Check", () => tags.Check()),
            ("Upsert of another index", () => words.Upsert(1, "wort")),
            ("Sync of a linked index", () => linked.Sync()),
            ("Refresh of a linked index", () => linked.Refresh(1)),
            ("ApplyPending of a linked index", () => linked.ApplyPending()),
            ("Check of a linked index", () => linked.Check()),
            ("Optimize of a linked index", linked.Optimize),
        };

        using var batch = new HeldBatch(tags);
        foreach (var (name, write) in writes)
        {
            var (failure, waited) = Attempt(write, batch);
            output.WriteLine($"[writer lock] {name}: {failure?.GetType().Name ?? "no exception"} after {waited.TotalMilliseconds:F0} ms");
            var busy = failure.ShouldBeOfType<SqliteException>($"{name} gave up");
            busy.SqliteErrorCode.ShouldBe(5, $"{name}: SQLITE_BUSY");
            busy.Message.ShouldContain("of this process", Case.Sensitive, $"{name} waited for the lock of the process, not for the file");
            waited.ShouldBeGreaterThanOrEqualTo(AtLeast, $"{name} waited the busy timeout");
            waited.ShouldBeLessThan(Below, $"{name} did not wait longer");
        }

        batch.Finish().ShouldBe(2);

        // nothing of the sixteen writes is there
        tags.Count().ShouldBe(3, "the entry of before and the two of the batch");
        tags.Search("vegan").Hits.Count.ShouldBe(1, "it was neither removed nor written twice");
        words.Count().ShouldBe(0);
        linked.Count().ShouldBe(2);
        (tags.Check().IsHealthy && linked.Check().IsHealthy).ShouldBeTrue();

        // and the sync that gave up before it had a lease left none: the next one runs
        linked.Sync().Indexed.ShouldBe(2);
    }

    [Fact]
    public void A_sync_that_gives_up_half_way_does_not_keep_the_next_one_out()
    {
        using var database = new TestDatabase();
        using (var connection = database.Connect())
        {
            using var command = connection.CreateCommand();
            command.CommandText = Table + " INSERT INTO tag (id, name) VALUES (1, 'kuchen'), (2, 'torte');";
            command.ExecuteNonQuery();
        }

        using var catalog = database.Open(OneSecond);
        var tags = catalog.Create(Tags);
        var linked = catalog.Create(Linked);

        // the sync has its lease; then a batch of the process takes the write lock, and holds it while the sync waits for its
        // first batch and again while it tries to give the lease back
        HeldBatch? batch = null;
        catalog.Database.Seams.AfterSyncTransaction = phase =>
        {
            if (string.Equals(phase, "lease", StringComparison.Ordinal))
            {
                batch = new HeldBatch(tags);
            }
        };

        try
        {
            Should.Throw<SqliteException>(() => linked.Sync()).SqliteErrorCode.ShouldBe(5, "the sync gave up at its first batch");
            catalog.Database.Seams.AfterSyncTransaction = null;
            database.Scalar<long>(Leases).ShouldBe(1, "the lease could not be given back: the batch held the write lock");

            batch.ShouldNotBeNull().Finish().ShouldBe(2);

            // the run that held the lease is over: the next sync of the catalog gives it back and takes its own — it does not
            // wait the sixty seconds until the lease expires
            linked.Sync().Indexed.ShouldBe(2);
            database.Scalar<long>(Leases).ShouldBe(0);
            linked.Check().IsHealthy.ShouldBeTrue();
        }
        finally
        {
            batch?.Dispose();
        }
    }

    [Fact]
    public void A_first_sync_that_gives_up_half_way_is_run_by_the_next_initialize()
    {
        using var database = new TestDatabase();
        using (var connection = database.Connect())
        {
            using var command = connection.CreateCommand();
            command.CommandText = Table + " INSERT INTO tag (id, name) VALUES (1, 'kuchen'), (2, 'torte');";
            command.ExecuteNonQuery();
        }

        using var catalog = database.Open(OneSecond);
        var tags = catalog.Create(Tags);
        var linked = catalog.Create(Linked);

        HeldBatch? batch = null;
        catalog.Database.Seams.AfterSyncTransaction = phase =>
        {
            if (string.Equals(phase, "lease", StringComparison.Ordinal))
            {
                batch = new HeldBatch(tags);
            }
        };

        try
        {
            Should.Throw<LuiInitializeException>(() => catalog.Initialize()).InnerException
                .ShouldBeOfType<SqliteException>().SqliteErrorCode.ShouldBe(5, "the first sync gave up at its first batch");
            catalog.Database.Seams.AfterSyncTransaction = null;
            database.Scalar<long>(Leases).ShouldBe(1, "the lease could not be given back");
            batch.ShouldNotBeNull().Finish().ShouldBe(2);

            // the lease that is left is not a sync that runs elsewhere: Initialize() runs the first sync itself
            catalog.Initialize().Ready.ShouldBeTrue();
            linked.NeedsInitialSync.ShouldBeFalse();
            linked.Count().ShouldBe(2);
            database.Scalar<long>(Leases).ShouldBe(0);
        }
        finally
        {
            batch?.Dispose();
        }
    }

    [Fact]
    public void Many_writers_at_once_take_turns_and_none_is_overtaken_for_long()
    {
        // Sixteen threads that write again at once. With a lock that lets the thread that asks again overtake the ones that wait,
        // a write waited while the others wrote thousands of entries, and gave up after the busy timeout (review of #340). The
        // writes get the lock in the order they asked: while one waits, each of the others writes once.
        // The test counts writes, not time: a slow disk or a pause of the runner makes the writes slower, not the order another.
        // The busy timeout is far above such a pause, so a write that gives up is a write that was overtaken, not one that was slow.
        const int Writers = 16;
        using var database = new TestDatabase();
        using var catalog = database.Open(new LuiCatalogOptions { Pragmas = new LuiPragmas { BusyTimeout = TimeSpan.FromMinutes(2) } });
        var tags = catalog.Create(Tags);

        var failures = new System.Collections.Concurrent.ConcurrentBag<Exception>();
        long written = 0;
        long mostOvertaken = 0;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var writers = Enumerable.Range(0, Writers).Select(writer => new Thread(() =>
        {
            try
            {
                for (var i = 0; !stop.IsCancellationRequested; i++)
                {
                    var before = Interlocked.Read(ref written);
                    tags.Upsert((writer * 1_000_000L) + (i % 500), $"wort{writer}x{i % 500}", i);
                    var others = Interlocked.Increment(ref written) - before - 1;
                    InterlockedMax(ref mostOvertaken, others);
                }
            }
            catch (Exception exception)
            {
                failures.Add(exception);
            }
        })
        { IsBackground = true }).ToArray();

        foreach (var writer in writers)
        {
            writer.Start();
        }

        writers.ShouldAllBe(writer => writer.Join(TimeSpan.FromMinutes(5)));
        output.WriteLine($"[writer lock] {Writers} writers wrote {written} entries in 4 s; while one write waited, the others wrote at most {mostOvertaken}");
        failures.ShouldBeEmpty();

        // in order, the others write once each while a write waits. The count is read a moment before the write joins the queue
        // and a moment after it left; a thread that loses its processor in one of these moments is charged what the others
        // write meanwhile. Measured: 15 to 33 in order, on one to four processors; 1,100 to 11,400 with the lock of the runtime.
        // Ten rounds are the bound, far from both.
        mostOvertaken.ShouldBeLessThanOrEqualTo(10 * Writers, "no write waited while the others wrote again and again");
        tags.Check().IsHealthy.ShouldBeTrue();
    }

    private static void InterlockedMax(ref long target, long value)
    {
        long seen;
        while (value > (seen = Interlocked.Read(ref target)) && Interlocked.CompareExchange(ref target, value, seen) != seen)
        {
        }
    }

    [Fact]
    public async Task A_write_that_waits_less_than_the_busy_timeout_gets_through()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open(new LuiCatalogOptions { Pragmas = new LuiPragmas { BusyTimeout = TimeSpan.FromSeconds(30) } });
        var tags = catalog.Create(Tags);

        using var batch = new HeldBatch(tags);
        var write = Task.Run(() => tags.Upsert(2, "vegetarian"), TestContext.Current.CancellationToken);
        var first = await Task.WhenAny(write, Task.Delay(TimeSpan.FromMilliseconds(300), TestContext.Current.CancellationToken));
        first.ShouldNotBe(write, "the write waits for the batch");

        batch.Finish().ShouldBe(2);
        await write.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        tags.Count().ShouldBe(3);
    }

    /// <summary>Runs a write on a thread of its own and says how it ended; a write that does not end is let through, so that the test fails and does not hang.</summary>
    private static (Exception? Failure, TimeSpan Waited) Attempt(Action write, HeldBatch batch)
    {
        Exception? failure = null;
        var watch = Stopwatch.StartNew();
        var thread = new Thread(() =>
        {
            try
            {
                write();
            }
            catch (Exception exception)
            {
                failure = exception;
            }

            watch.Stop();
        })
        { IsBackground = true };
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(15)))
        {
            batch.Finish();
            thread.Join(TimeSpan.FromSeconds(30)).ShouldBeTrue("the write ends once the batch is done");
        }

        return (failure, watch.Elapsed);
    }

    /// <summary>A batch that holds the write lock of the catalog: its entries come from a sequence that waits in the middle.</summary>
    private sealed class HeldBatch : IDisposable
    {
        private readonly ManualResetEventSlim _holds = new();
        private readonly ManualResetEventSlim _mayGo = new();
        private readonly Task<int> _batch;

        internal HeldBatch(LuiEmbeddedIndex<long> index)
        {
            _batch = Task.Run(() => index.UpsertMany(Entries()));
            _holds.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue("the batch holds the write lock");
        }

        /// <summary>Lets the batch go and returns what it wrote.</summary>
        internal int Finish()
        {
            _mayGo.Set();
            _batch.Wait(TimeSpan.FromSeconds(60)).ShouldBeTrue("the batch ends");
            return _batch.Result;
        }

        public void Dispose()
        {
            _mayGo.Set();
            try
            {
                _batch.Wait(TimeSpan.FromSeconds(60));
            }
            catch (AggregateException)
            {
                // the test has failed already; the batch is only let go
            }

            _holds.Dispose();
            _mayGo.Dispose();
        }

        private IEnumerable<LuiEntry<long>> Entries()
        {
            yield return new LuiEntry<long>(100, "erster");
            _holds.Set();
            _mayGo.Wait(TimeSpan.FromSeconds(120));
            yield return new LuiEntry<long>(101, "zweiter");
        }
    }
}
