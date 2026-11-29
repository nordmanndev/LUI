using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Nordmann.LUI.Sample.Api;
using Nordmann.LUI.Sample.Indexes;
using Shouldly;

namespace Nordmann.LUI.Sample.Tests;

/// <summary>
/// The host pattern of the documentation as the sample runs it (ADR-0076, issue #266): the factory of <c>AddLui</c> only opens the
/// catalog; after <c>Build()</c> the application creates its indexes; its own background service calls <c>Initialize()</c>; the
/// readiness check says "not ready" while an index needs something. And the rest of the new API as the sample's routes use it: the
/// maintenance by name, the <see cref="Guid"/> keys, the asynchronous import into the synchronous <c>Sync</c>.
/// </summary>
public sealed class SampleHostPatternTests(SampleHost host) : IClassFixture<SampleHost>
{
    private HttpClient Client => host.Client;

    private async Task<JsonNode> Get(string path)
    {
        var response = await Client.GetAsync(path).ConfigureAwait(false);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync().ConfigureAwait(false));
        return (await response.Content.ReadFromJsonAsync<JsonNode>().ConfigureAwait(false))!;
    }

    [Fact]
    public async Task The_host_is_ready_when_the_initializer_of_the_application_is_through()
    {
        host.Initializer.ExecuteTask!.IsCompletedSuccessfully.ShouldBeTrue("the background start ended: the report said Ready");

        (await Get("/api/ready"))["ready"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public async Task The_readiness_check_says_not_ready_while_an_index_needs_something_and_ready_again_when_it_has_it()
    {
        try
        {
            await Client.PostAsJsonAsync("/api/indexes/tags/triggers", new { create = false });

            var response = await Client.GetAsync("/api/ready");

            response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            var body = (await response.Content.ReadFromJsonAsync<JsonNode>())!;
            body["ready"]!.GetValue<bool>().ShouldBeFalse();
            var waiting = body["waiting"]!.AsArray().Single()!;
            waiting["name"]!.GetValue<string>().ShouldBe("tags");
            waiting["needs"]!.GetValue<string>().ShouldBe("Triggers");
        }
        finally
        {
            await Client.PostAsJsonAsync("/api/indexes/tags/triggers", new { create = true });
        }

        (await Get("/api/ready"))["ready"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public async Task Nothing_is_initialized_by_the_build_and_everything_by_one_call()
    {
        using var database = new TestDatabase();
        await using var app = SampleApp.Build(
        [
            $"--{SampleApp.PathKey}={database.FilePath}",
            $"--{SampleApp.WordListKey}={TestFiles.SampleWordListPath}",
            $"--contentRoot={Repository.SampleDirectory}",
        ]);

        // built, not started: the indexes are created and the seed is in, and the search is not initialized
        var catalog = app.Services.GetRequiredService<LuiCatalog>();
        var waiting = CatalogEndpoints.Waiting(catalog).ToDictionary(index => index.Name, index => index.Needs, StringComparer.Ordinal);

        waiting.Keys.OrderBy(name => name, StringComparer.Ordinal).ShouldBe(["names", "recipes", "tags"]);   // the sessions need nothing: no dictionary, no table
        waiting["recipes"].ShouldBe(LuiInitializationNeeds.TypoDictionary);
        waiting["tags"].ShouldBe(LuiInitializationNeeds.Triggers | LuiInitializationNeeds.InitialSync | LuiInitializationNeeds.TypoDictionary);
        catalog.Count("recipes").ShouldBeGreaterThan(0, "the seed is the application's own data and is loaded by Build()");
        catalog.Count("tags").ShouldBe(0, "the first sync of a linked index is Initialize()");

        catalog.Initialize().Ready.ShouldBeTrue();
        CatalogEndpoints.Waiting(catalog).ShouldBeEmpty();
        catalog.Count("tags").ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task The_maintenance_by_name_needs_no_definition()
    {
        var indexes = (await Get("/api/catalog/indexes")).AsArray().ToDictionary(index => index!["name"]!.GetValue<string>(), index => index!, StringComparer.Ordinal);

        indexes["recipes"]["source"]!.GetValue<string>().ShouldBe("Embedded");
        indexes["recipes"]["payloadType"]!.GetValue<string>().ShouldBe("recipe", "the name of [LuiPayloadName]");
        indexes["tags"]["source"]!.GetValue<string>().ShouldBe("Linked");
        indexes["sessions"]["keyType"]!.GetValue<string>().ShouldBe("Guid");
        indexes["recipes"]["count"]!.GetValue<long>().ShouldBeGreaterThan(0);
        indexes["recipes"]["needsInitialization"]!.GetValue<string>().ShouldBe("None");

        (await Get("/api/catalog/indexes/recipes/check"))["isHealthy"]!.GetValue<bool>().ShouldBeTrue();
        (await Client.GetAsync("/api/catalog/indexes/nope/check")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_session_has_a_guid_for_its_key_and_comes_back_with_it()
    {
        var id = Guid.NewGuid();
        (await Client.PutAsJsonAsync($"/api/sessions/{id}", new { text = "Anna Müller", weight = 5 })).StatusCode.ShouldBe(HttpStatusCode.OK);

        var hit = (await Get("/api/sessions?q=mueller")).AsArray().Single()!;

        hit["id"]!.GetValue<Guid>().ShouldBe(id);
        hit["text"]!.GetValue<string>().ShouldBe("Anna Müller");

        (await Client.DeleteAsync($"/api/sessions/{id}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await Get("/api/sessions?q=mueller")).AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task An_import_is_an_asynchronous_source_for_the_synchronous_sync()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var body = $$"""[{"id":"{{first}}","text":"Importiert Eins"},{"id":"{{second}}","text":"Importiert Zwei","weight":3}]""";

        var response = await Client.PostAsync("/api/sessions/import", new StringContent(body, Encoding.UTF8, "application/json"));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var report = (await response.Content.ReadFromJsonAsync<JsonNode>())!;
        report["read"]!.GetValue<long>().ShouldBe(2);
        report["added"]!.GetValue<long>().ShouldBe(2);

        var found = (await Get("/api/sessions?q=importiert")).AsArray().Select(hit => hit!["id"]!.GetValue<Guid>()).ToArray();
        found.ShouldBe([second, first], ignoreOrder: true);
    }
}
