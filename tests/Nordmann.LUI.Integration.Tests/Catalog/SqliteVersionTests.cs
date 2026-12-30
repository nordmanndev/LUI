using Shouldly;

namespace Nordmann.LUI.Integration.Tests.Catalog;

/// <summary>
/// The SQLite the library runs on (ADR-0007): the one that is loaded is new enough, and one that is too old is named
/// with the version it has and the version it needs.
/// </summary>
public sealed class SqliteVersionTests
{
    [Fact]
    public void The_sqlite_that_is_loaded_is_new_enough()
    {
        using var database = new TestDatabase();

        Version.Parse(database.Scalar<string>("SELECT sqlite_version()"))
            .ShouldBeGreaterThanOrEqualTo(CatalogFile.MinimumSqliteVersion);
    }

    // review of pull request 6, the version check
    [Fact]
    public void A_sqlite_that_is_too_old_is_named_precisely()
    {
        var exception = Should.Throw<LuiEnvironmentException>(() => CatalogFile.EnsureSqliteVersion("3.44.0"));
        exception.Message.ShouldContain("3.45");
        exception.Message.ShouldContain("3.44.0");

        Should.NotThrow(() => CatalogFile.EnsureSqliteVersion("3.45.0"));
        Should.NotThrow(() => CatalogFile.EnsureSqliteVersion("3.53.3"));
    }
}
