using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;
using Shouldly;
using static Nordmann.LUI.Integration.Tests.Linked.LinkedTable;

namespace Nordmann.LUI.Integration.Tests.Linked;

/// <summary>
/// What the tests of the linked sync in batches share: the definitions of their indexes, the table they fill, the clock
/// they move by hand, and what they read from the file.
/// </summary>
internal static class LinkedSyncScene
{
    internal static readonly LuiLinkedIndexDefinition<long> LinkedTags =
        new("tags", index => index.SingleWord().LinkTo("tag", "id", "name", weight: "usage_count"));

    internal static readonly LuiLinkedIndexDefinition<long> LinkedTagsOfWords =
        new("tags", index => index.MultiWord().LinkTo("tag", "id", "name", weight: "usage_count"));

    internal static readonly LuiLinkedIndexDefinition<long> Corrected =
        new("tags", index => index.SingleWord().TypoTolerance().LinkTo("tag", "id", "name", weight: "usage_count"));

    internal static readonly LuiQueryOptions Everything = new() { MaxResults = 1_000 };

    internal static readonly TimeSpan Deadline = TimeSpan.FromSeconds(30);

    internal static void AfterTheRefreshes(TestDatabase database, LuiCatalog catalog, LuiLinkedIndex<long> tags)
    {
        // the lease went with the last step: the next sync takes it, and with nothing refreshed beside it its merge leaves one segment
        tags.Search("torte").Hits.Select(hit => hit.Key).ShouldContain(7L);
        catalog.Database.Seams.AfterSyncTransaction = null;
        tags.Sync(new LuiSyncOptions { BatchSize = 2_000 });
        Entries(database, "SELECT count(DISTINCT segid) FROM lui_tags_fts_idx").ShouldBe(1);
        tags.Check().IsHealthy.ShouldBeTrue();
    }

    /// <summary>The first call of the progress after the first batch: another catalog drops the index and creates it again — a swap, between two batches.</summary>
    internal static void SwapOnce(LuiSyncReport report, LuiCatalog other, LuiLinkedIndexDefinition<long> definition)
    {
        if (report.Batches != 1)
        {
            return;
        }

        other.DropIndex("tags");
        _ = other.Create(definition);
    }

    /// <summary>Batches of 10; after the first one the sync tells the test and waits — outside of every lock — until the test lets it go.</summary>
    internal static LuiSyncOptions PausingAfterTheFirstBatch(ManualResetEventSlim paused, ManualResetEventSlim mayGo) =>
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

    internal static int Count(List<string> phases, string phase) => phases.Count(seen => string.Equals(seen, phase, StringComparison.Ordinal));

    internal static Inline<LuiSyncReport> Hear(Action<LuiSyncReport> action) => new(action);

    /// <summary>A progress that runs on the thread of the sync, right where it is told: <c>Progress&lt;T&gt;</c> would post it to the pool.</summary>
    internal sealed class Inline<T>(Action<T> action) : IProgress<T>
    {
        public void Report(T value) => action(value);
    }

    /// <summary>A clock that stands still until the test moves it, and whose local time is not UTC.</summary>
    internal sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 11, 22, 9, 0, 0, TimeSpan.Zero);

        public DateTimeOffset Start { get; } = new(2026, 11, 22, 9, 0, 0, TimeSpan.Zero);

        public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.CreateCustomTimeZone("lui-test-zone", TimeSpan.FromHours(14), "lui-test-zone", "lui-test-zone");

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    internal static void Fill(TestDatabase database, int count, string prefix = "kuchen") =>
        Run(
            database,
            $"WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < {count}) "
            + $"INSERT INTO tag(id, name, usage_count) SELECT i, '{prefix}' || i, i % 7 FROM n;");

    /// <summary>Threads that refresh the rows of the table one after the other, without a pause, until they are told to stop.</summary>
    internal static Task[] RefreshWithoutAPause(LuiLinkedIndex<long> tags, int threads, int rows, StrongBox<int> refreshed, CancellationToken stop) =>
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

    internal static async Task Refreshed(StrongBox<int> refreshed, int enough, Task[] refreshing)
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
    internal static List<long> BusyTimeoutsOfThePool(LuiCatalog catalog) => PragmaOfThePool(catalog, "busy_timeout");

    /// <summary>The <c>journal_size_limit</c> of write connections of the pool, as they are handed out.</summary>
    internal static List<long> LogLimitsOfThePool(LuiCatalog catalog) => PragmaOfThePool(catalog, "journal_size_limit");

    internal static long LogBytes(TestDatabase database)
    {
        var log = new FileInfo(database.FilePath + "-wal");
        return log.Exists ? log.Length : 0;
    }

    internal static List<long> PragmaOfThePool(LuiCatalog catalog, string pragma)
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

    internal static long Generation(TestDatabase database) =>
        database.Scalar<long>("SELECT sync_generation FROM lui_meta WHERE index_name = 'tags'");

    internal static long Entries(TestDatabase database, string sql) => database.Scalar<long>(sql);

    internal static (string? Owner, long? Expires) Lease(TestDatabase database)
    {
        using var connection = database.Connect();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT sync_lease_owner, sync_lease_expires FROM lui_meta WHERE index_name = 'tags';";
        using var reader = command.ExecuteReader();
        reader.Read().ShouldBeTrue("the index has its row in lui_meta");
        return (reader.IsDBNull(0) ? null : reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetInt64(1));
    }

    internal static void PlantLease(TestDatabase database, string owner, DateTimeOffset expires)
    {
        using var connection = database.Connect();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE lui_meta SET sync_lease_owner = $owner, sync_lease_expires = $expires WHERE index_name = 'tags';";
        command.Parameters.AddWithValue("$owner", owner);
        command.Parameters.AddWithValue("$expires", expires.ToUnixTimeMilliseconds());
        command.ExecuteNonQuery();
    }

    internal static long Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)command.ExecuteScalar()!;
    }
}
