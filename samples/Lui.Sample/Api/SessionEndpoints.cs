using System.Text.Json;
using Nordmann.LUI.Sample.Indexes;

namespace Nordmann.LUI.Sample.Api;

/// <summary>
/// The <c>sessions</c> index (<see cref="SearchIndexes.Sessions"/>): <see cref="Guid"/> keys, no payload — the key type is the type
/// argument of the definition, so <c>hit.Key</c> is a <see cref="Guid"/> and a key of another type does not compile. The page does
/// not show this index; the routes are for the ones that read this file.
/// <para>
/// <c>POST /api/sessions/import</c> is an asynchronous import: the entries are read from the body of the request, one after the other,
/// and <c>Sync(IAsyncEnumerable&lt;…&gt;)</c> makes the index equal to them. The API of LUI is synchronous (ADR-0016) — the call
/// blocks until the sync is done — so it runs on a thread that may block, and not on the thread that awaits the body.
/// </para>
/// </summary>
internal static class SessionEndpoints
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    internal static void Map(IEndpointRouteBuilder routes)
    {
        var sessions = routes.MapGroup("/api/sessions");

        sessions.MapPut("/{id:guid}", (Guid id, SessionRow row, LuiCatalog catalog) =>
        {
            catalog.Index(SearchIndexes.Sessions).Upsert(id, row.Text, row.Weight);
            return Results.Ok(new { id });
        });

        sessions.MapDelete("/{id:guid}", (Guid id, LuiCatalog catalog) =>
            catalog.Index(SearchIndexes.Sessions).Remove(id) ? Results.NoContent() : Problems.NotFound($"There is no session {id}."));

        sessions.MapGet("", (string q, LuiCatalog catalog, CancellationToken cancellationToken) =>
            Results.Ok(catalog.Index(SearchIndexes.Sessions).Search(q, options: null, cancellationToken).Hits
                .Select(hit => new { id = hit.Key, text = hit.Text, weight = hit.Weight })));

        sessions.MapPost("/import", async (HttpRequest request, LuiCatalog catalog, CancellationToken cancellationToken) =>
        {
            var rows = JsonSerializer.DeserializeAsyncEnumerable<SessionRow>(request.Body, Web, cancellationToken);
            var index = catalog.Index(SearchIndexes.Sessions);

            // Sync blocks until the sync is done: a thread of the pool, not the thread that reads the body.
            var report = await Task.Run(() => index.Sync(Entries(rows, cancellationToken), new LuiSyncOptions { BatchSize = 1_000 }, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(report);
        });
    }

    /// <summary>The rows of the body as entries — an asynchronous source, read while the sync runs.</summary>
    private static async IAsyncEnumerable<LuiEntry<Guid>> Entries(
        IAsyncEnumerable<SessionRow?> rows,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var row in rows.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            if (row is not null)
            {
                yield return new LuiEntry<Guid>(row.Id, row.Text) { Weight = row.Weight };
            }
        }
    }
}
