using Shouldly;

namespace Nordmann.LUI.Integration.Tests.Catalog;

/// <summary>
/// A test closes the connections of its own file and of no other (issue #311). The test classes run in parallel; when the
/// last connection of a file closes, SQLite checkpoints its write-ahead log into the file and removes the log. A test that
/// closed the connections of the whole process changed the bytes of another test's file — and
/// <c>ReadPathTests.Opening_an_index_writes_nothing</c>, which compares those bytes, saw a write that nothing had made.
/// </summary>
public sealed class ConnectionPoolPerFileTests
{
    private static readonly LuiIndexDefinition<long> Tags = new("tags", index => index.SingleWord());

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Clearing_the_pool_of_a_file_closes_every_connection_of_it_the_ones_of_its_catalog_too(bool openedWithOpen)
    {
        using var database = new TestDatabase();
        using (var created = database.Open())
        {
            created.Create(Tags).Upsert(1, "vegan");
        }

        using var catalog = openedWithOpen ? LuiCatalog.Open(database.FilePath) : database.Open();
        catalog.Index(Tags).Upsert(2, "veggie");
        catalog.Index(Tags).Search("veg").Hits.Count.ShouldBe(2);
        database.Scalar<long>("SELECT count(*) FROM lui_meta;");
        File.Exists(database.FilePath + "-wal").ShouldBeTrue("the idle connections of the pools keep the log");

        database.ClearPool();

        File.Exists(database.FilePath + "-wal").ShouldBeFalse(
            "the writes, the reads and the plain connections of the file are closed: the last one checkpointed and removed the log");
    }

    [Fact]
    public void Clearing_the_pool_of_one_file_leaves_the_connections_of_another_file_open()
    {
        using var other = new TestDatabase();
        using var catalog = other.Open();
        catalog.Create(Tags).Upsert(1, "vegan");
        other.Scalar<long>("SELECT count(*) FROM lui_meta;");
        var log = new FileInfo(other.FilePath + "-wal");
        log.Exists.ShouldBeTrue();
        var length = log.Length;

        using (var mine = new TestDatabase())
        {
            using (var mineCatalog = mine.Open())
            {
                mineCatalog.Create(Tags).Upsert(1, "vegan");
            }

            mine.ClearPool();
        }

        log.Refresh();
        log.Exists.ShouldBeTrue("the connections of the other file stay open, so its log is not checkpointed");
        log.Length.ShouldBe(length, "not a byte of the log of the other file moved");
    }
}
