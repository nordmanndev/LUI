using Shouldly;

namespace Nordmann.LUI.Integration.Tests.Catalog;

/// <summary>
/// The end of a catalog (ADR-0009): an operation after <c>Dispose</c> says so, a second <c>Dispose</c> does nothing, and
/// <c>Dispose</c> waits for a query that is running.
/// </summary>
public sealed class CatalogDisposeTests
{
    [Fact]
    public void An_operation_after_dispose_throws_object_disposed()
    {
        using var database = new TestDatabase();
        var catalog = database.Open();
        var tags = catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord()));
        tags.Upsert(1, "vegan", 5);

        catalog.Dispose();

        Should.Throw<ObjectDisposedException>(() => tags.Query("veg").Execute());
        Should.Throw<ObjectDisposedException>(() => tags.Upsert(2, "vegetarisch", 5));
        Should.Throw<ObjectDisposedException>(() => catalog.Index(new LuiIndexDefinition<long>("other", index => index.SingleWord())));
    }

    [Fact]
    public void Dispose_is_idempotent()
    {
        using var database = new TestDatabase();
        var catalog = database.Open();

        catalog.Dispose();

        Should.NotThrow(catalog.Dispose);
    }

    [Fact]
    [Trait("Category", "Timing")]
    public async Task Dispose_waits_for_a_query_that_is_running()
    {
        using var database = new TestDatabase();
        var catalog = database.Open();
        var blocking = new BlockingSimilarity();
        var tags = catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord().Similarity(blocking)));
        tags.Upsert(new LuiEntry<long>(1, "vegan") { Weight = 5 });

        var query = Task.Run(() => tags.Query("vegan").Execute());
        blocking.Entered.Wait(TimeSpan.FromSeconds(10)).ShouldBeTrue("the query reached the ranking");

        var dispose = Task.Run(catalog.Dispose);
        // a lower bound (issue #78): the query is held until the test lets it go, so a dispose that waits is still
        // running after 300 ms on any machine — load makes it wait longer, never shorter.
        (await Task.WhenAny(dispose, Task.Delay(300, TestContext.Current.CancellationToken))).ShouldNotBe(dispose, "Dispose has to wait for the query");

        blocking.Release.Set();
        var result = await query;
        await dispose;

        result.Hits.Count.ShouldBe(1);
    }

    /// <summary>
    /// Holds a query in its ranking until the test lets it go. The payload is not read during a query any more
    /// (ADR-0035: the hit reads it when it is asked), so the ranking is where a query is caught running.
    /// </summary>
    private sealed class BlockingSimilarity : ILuiSimilarity
    {
        internal ManualResetEventSlim Entered { get; } = new();

        internal ManualResetEventSlim Release { get; } = new();

        public double Similarity(string query, string text)
        {
            Entered.Set();
            Release.Wait(TimeSpan.FromSeconds(30));
            return 1;
        }
    }
}
