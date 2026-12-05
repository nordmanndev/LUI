using Microsoft.Data.Sqlite;
using Shouldly;

namespace Nordmann.LUI.Integration.Tests.Catalog;

/// <summary>
/// The catalogue takes a path, not a connection string (ADR-0066): the application names a file, and LUI builds every
/// connection itself — pooling on, a private cache. The keywords of the provider are LUI's, not the application's.
/// </summary>
public sealed class PathTests
{
    [Fact]
    public void A_bare_path_opens_the_catalogue()
    {
        using var database = new TestDatabase();
        using (var created = LuiCatalog.OpenOrCreate(database.FilePath))
        {
            created.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord())).Upsert(1, "vegan");
        }

        using var catalog = LuiCatalog.Open(database.FilePath);

        catalog.Index(new LuiIndexDefinition<long>("tags", index => index.SingleWord())).Search("vegan").Hits.ShouldHaveSingleItem().Text.ShouldBe("vegan");
    }

    [Fact]
    public void The_catalogue_keeps_the_path_of_the_file()
    {
        using var database = new TestDatabase();

        using var catalog = LuiCatalog.OpenOrCreate(database.FilePath);

        catalog.Path.ShouldBe(Path.GetFullPath(database.FilePath), "the path of the file is kept");
    }

    [Theory]
    [InlineData("")]
    [InlineData(":memory:")]
    [InlineData("file:app.db?mode=ro")]
    public void A_path_that_is_no_file_path_is_refused(string path)
    {
        var exception = Should.Throw<ArgumentException>(() => LuiCatalog.Open(path));

        exception.ParamName.ShouldBe("path", "the parameter is the path of the file");
    }

    /// <summary>
    /// A connection string is no path (issue #233): until 0.2.0 the catalogue took one, and a caller that changes the
    /// method but keeps the string would get a file that is literally called <c>Data Source=app.db</c> — without an
    /// error. Every way to open refuses it, and nothing is created.
    /// </summary>
    [Theory]
    [InlineData("Data Source=app.db")]
    [InlineData("data source = app.db")]
    [InlineData("DataSource=app.db")]
    [InlineData("Filename=app.db")]
    [InlineData("Mode=ReadWrite;Data Source=app.db")]
    [InlineData("Data Source=app.db;Cache=Shared")]
    public void A_connection_string_is_no_file_path(string connectionString)
    {
        var asAFile = Path.GetFullPath(connectionString);
        try
        {
            foreach (var open in new Func<string, LuiCatalog>[]
                     {
                         path => LuiCatalog.OpenOrCreate(path),
                         path => LuiCatalog.Open(path),
                         path => LuiCatalog.OpenReadOnly(path),
                     })
            {
                var exception = Should.Throw<ArgumentException>(() => open(connectionString).Dispose());

                exception.ParamName.ShouldBe("path", "the parameter is the path of the file");
                exception.Message.ShouldContain("connection string", Case.Insensitive, "the message names the mistake");
            }

            File.Exists(asAFile).ShouldBeFalse("a refused path creates no file with the name of the connection string");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var file in new[] { asAFile, asAFile + "-wal", asAFile + "-shm" })
            {
                File.Delete(file);
            }
        }
    }

    /// <summary>
    /// The refusal is about the keywords of the provider, not about the sign: a file whose name has an equals sign is
    /// a file (issue #233).
    /// </summary>
    [Fact]
    public void A_file_name_with_an_equals_sign_is_a_file_path()
    {
        using var database = new TestDatabase();
        var path = Path.Combine(Path.GetDirectoryName(database.FilePath)!, $"lui-test-{Guid.NewGuid():N}-a=b.db");
        try
        {
            using var catalog = LuiCatalog.OpenOrCreate(path);

            catalog.Path.ShouldBe(Path.GetFullPath(path));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var file in new[] { path, path + "-wal", path + "-shm" })
            {
                File.Delete(file);
            }
        }
    }

    [Fact]
    public void A_directory_is_no_file_path()
    {
        using var database = new TestDatabase();
        var directory = Path.GetDirectoryName(database.FilePath)!;

        Should.Throw<ArgumentException>(() => LuiCatalog.OpenOrCreate(directory)).ParamName.ShouldBe("path");
    }

    [Fact]
    public void The_connections_lui_builds_pool_and_keep_their_cache_private()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();

        var plan = new SqliteConnectionStringBuilder(catalog.Database.ConnectionString);

        plan.Pooling.ShouldBeTrue("the pooling is LUI's, not the application's");
        plan.Cache.ShouldBe(
            SqliteCacheMode.Private,
            "a shared cache puts the connections of a process into SQLite's shared-cache mode, with table locks");
    }
}
