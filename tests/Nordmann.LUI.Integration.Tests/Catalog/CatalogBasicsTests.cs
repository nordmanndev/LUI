using Shouldly;

namespace Nordmann.LUI.Integration.Tests.Catalog;

/// <summary>
/// What every catalog does (ADR-0006, ADR-0013, ADR-0015): it keeps its indexes in a meta table, its clock dates a new
/// index, its exceptions can be caught as one, and a dropped index is gone.
/// </summary>
public sealed class CatalogBasicsTests
{
    [Fact]
    public void Open_creates_the_meta_table()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();

        database.Scalar<long>("SELECT count(*) FROM sqlite_master WHERE name = 'lui_meta'").ShouldBe(1);
    }

    [Fact]
    public void The_clock_of_the_catalog_decides_created_at()
    {
        using var database = new TestDatabase();
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 11, 2, 12, 0, 0, TimeSpan.Zero));
        using var catalog = database.Open(new LuiCatalogOptions { TimeProvider = clock });

        catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord()));

        database.Scalar<string>("SELECT created_at FROM lui_meta WHERE index_name = 'tags'")
            .ShouldStartWith("2026-11-02T12:00:00");
    }

    // the shape of the API before 0.1.0 (ADR-0013), the builder and the interfaces
    [Fact]
    public void The_exceptions_of_the_library_can_be_caught_as_one_and_still_as_an_InvalidOperationException()
    {
        // Review of 2026-11-04, A.8: a caller that separates LUI's conditions from its own errors had no type for it
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Create(new LuiIndexDefinition<long>("words", index => index.SingleWord()));

        var mismatch = Record.Exception(() => catalog.Create(new LuiIndexDefinition<long>("words", index => index.MultiWord())));

        mismatch.ShouldBeOfType<LuiDefinitionMismatchException>();
        mismatch.ShouldBeAssignableTo<LuiException>();
        mismatch.ShouldBeAssignableTo<InvalidOperationException>("a catch that exists keeps catching it");
        new LuiEnvironmentException("too old").ShouldBeAssignableTo<LuiException>();
        new LuiLinkedTableException("no such table").ShouldBeAssignableTo<LuiException>();
    }

    // the shape of the API before 0.1.0 (ADR-0013), the builder and the interfaces
    [Fact]
    public void A_dropped_index_is_gone_and_a_drop_of_a_missing_one_says_so()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord())).Upsert(1, "vegan", 5);

        catalog.DropIndex("tags").ShouldBeTrue();
        catalog.DropIndex("tags").ShouldBeFalse();
        Should.Throw<ArgumentException>(() => catalog.DropIndex("Not A Name"));
        database.Scalar<long>("SELECT count(*) FROM sqlite_master WHERE name LIKE 'lui_tags%'").ShouldBe(0);
    }
}
