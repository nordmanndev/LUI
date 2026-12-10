using Microsoft.Data.Sqlite;
using Nordmann.LUI.Sample.Data;
using Nordmann.LUI.Sample.Indexes;
using Shouldly;

namespace Nordmann.LUI.Sample.Tests;

/// <summary>
/// How an application tests its search (the tutorial, "3 — The payload"): with a real <see cref="LuiCatalog"/> on a temporary
/// file, the application's own <see cref="SearchIndexes"/> and the settings of its catalog, a few entries and a search — no mock.
/// The handles are concrete classes, and the catalog costs a file and a few milliseconds, so nothing needs to be faked: what the
/// test runs is what the application runs.
/// </summary>
public sealed class SearchIndexesTests
{
    [Fact]
    public void The_applications_search_works_against_a_real_catalog()
    {
        // a real catalog on a temporary file, opened with the settings of the application — its registry of payload types included
        using var database = new TestDatabase();
        using var catalog = database.Open(SampleApp.CatalogOptions());

        // the application's own definitions: the same objects the host creates at its start
        catalog.Create(SearchIndexes.Recipes, SearchIndexes.Sessions);

        // a few entries, written the way the application writes them
        var recipes = catalog.Index(SearchIndexes.Recipes);
        recipes.Upsert(1, "Gedeckter Apfelkuchen", new RecipePayload("Kuchen", 90, "🥧"), weight: 900);
        recipes.Upsert(2, "Kartoffelsuppe", new RecipePayload("Suppe", 40, "🥣"), weight: 500);
        recipes.Upsert(3, "Bratapfelkuchen", new RecipePayload("Kuchen", 60, "🍎"), weight: 100);

        // a search: the key and the payload come back in their types
        var hits = recipes.Search("apfelkuch").Hits;

        hits.Select(hit => hit.Key).ShouldBe([1L, 3L]);
        hits[0].Text.ShouldBe("Gedeckter Apfelkuchen");
        hits[0].Payload.ShouldBe(new RecipePayload("Kuchen", 90, "🥧"));
        recipes.Search("suppe").Hits.Single().Payload.Category.ShouldBe("Suppe");

        // a key of another type: a Guid, declared once in the definition
        var sessionId = Guid.NewGuid();
        catalog.Index(SearchIndexes.Sessions).Upsert(sessionId, "Anna Müller");
        catalog.Index(SearchIndexes.Sessions).Search("mueller").Hits.Single().Key.ShouldBe(sessionId);
    }

    [Fact]
    public void A_linked_index_is_tested_with_the_table_of_the_application_and_the_start_of_the_application()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open(SampleApp.CatalogOptions());

        // the table of the application is its own: the migration of the application creates it — the same call the host makes
        SampleDatabase.Initialize(database.FilePath);
        var tags = catalog.Create(SearchIndexes.Tags);

        // nothing happens on its own: the index is empty and needs its triggers and its first sync
        tags.NeedsInitialSync.ShouldBeTrue();
        catalog.Indexes().Single().NeedsInitialization.ShouldBe(LuiInitializationNeeds.Triggers | LuiInitializationNeeds.InitialSync | LuiInitializationNeeds.TypoDictionary);

        // the start of the application, in one call — what the background service of the host does
        catalog.Initialize().Ready.ShouldBeTrue();

        var first = tags.Search("ve").Hits[0];
        first.Text.ShouldBe("vegan");
        first.Payload.Kind.ShouldBe("Ernährung");

        // a row the application writes reaches the index through the triggers and the outbox — also in a test
        using (var connection = new SqliteConnection(database.ConnectionString))
        {
            connection.Open();
            using var insert = connection.CreateCommand();
            insert.CommandText = $"INSERT INTO {SampleDatabase.TagTable} (name, kind, color) VALUES ('Testkuchen', 'Test', '#112233')";
            insert.ExecuteNonQuery();
        }

        catalog.ApplyPending();
        tags.Search("testkuch").Hits.Single().Payload.Color.ShouldBe("#112233");
    }

    [Fact]
    public void Every_index_of_the_application_is_created_by_its_definition_and_found_by_name()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open(SampleApp.CatalogOptions());
        SampleDatabase.Initialize(database.FilePath);

        catalog.Create(SearchIndexes.Recipes, SearchIndexes.Names, SearchIndexes.Tags, SearchIndexes.Sessions);

        // the maintenance works by name: no definition and no payload type
        catalog.Indexes().Select(info => info.Name).ShouldBe(["names", "recipes", "sessions", "tags"]);
        catalog.Indexes().Single(info => string.Equals(info.Name, "sessions", StringComparison.Ordinal)).KeyType.ShouldBe(LuiKeyType.Guid);
        catalog.Indexes().Single(info => string.Equals(info.Name, "recipes", StringComparison.Ordinal)).PayloadType.ShouldBe("recipe");
        catalog.Count("recipes").ShouldBe(0);
        catalog.Check("names").IsHealthy.ShouldBeTrue();
    }
}
