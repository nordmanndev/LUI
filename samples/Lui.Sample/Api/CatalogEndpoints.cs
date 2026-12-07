using Nordmann.LUI.Sample.Indexes;

namespace Nordmann.LUI.Sample.Api;

/// <summary>
/// The routes that need no definition and no payload type: what a health check, an admin page or a tool of the operator
/// uses. They ask the catalog by name — <c>Indexes()</c>, <c>Count(name)</c>, <c>Check(name)</c> (ADR-0076) — and
/// <c>/api/ready</c> is the readiness check of the host pattern.
/// </summary>
internal static class CatalogEndpoints
{
    internal static void Map(IEndpointRouteBuilder routes)
    {
        // Readiness: "not ready" while an index of the start needs something. The host is up at once; this is what a
        // load balancer asks, so that no request reaches a search that is still being initialized. It reads state only: one
        // small read of the file per linked index — cheap enough for every probe (Check() is not).
        routes.MapGet("/api/ready", (LuiCatalog catalog) =>
        {
            var waiting = Waiting(catalog);
            return waiting.Count == 0
                ? Results.Ok(new { ready = true })
                : Results.Json(new { ready = false, waiting }, statusCode: StatusCodes.Status503ServiceUnavailable);
        });

        var admin = routes.MapGroup("/api/catalog");

        // Every index of the catalog, without a definition and without a payload type.
        admin.MapGet("/indexes", (LuiCatalog catalog) => Results.Ok(catalog.Indexes().Select(info => new
        {
            info.Name,
            info.Source,
            info.KeyType,
            info.PayloadType,
            info.PayloadFormat,
            info.NeedsInitialization,
            Count = catalog.Count(info.Name),
        })));

        // Structure only: no payload is read and no map is called. It holds the write lock of the file while FTS5 checks the index —
        // maintenance, not a probe.
        admin.MapGet("/indexes/{name}/check", (string name, LuiCatalog catalog) =>
        {
            try
            {
                return Results.Ok(catalog.Check(name));
            }
            catch (LuiIndexNotFoundException e)
            {
                return Problems.NotFound(e.Message);
            }
        });
    }

    /// <summary>
    /// The indexes of the start that are not ready, with what each needs. The bulk indexes are loaded when the user asks for them and
    /// are no part of the start: a dictionary that waits for its fill must not turn the readiness of the whole application off. After a
    /// restart, a bulk index that was filled is initialized with the others — <c>Initialize()</c> without a list takes every index — and
    /// its dictionary may be built before theirs; an application that must not wait for it initializes in parts (README).
    /// </summary>
    internal static IReadOnlyList<WaitingIndex> Waiting(LuiCatalog catalog)
    {
        var atTheStart = SearchIndexes.AtTheStart.Select(definition => definition.Name).ToHashSet(StringComparer.Ordinal);

        return
        [
            .. catalog.Indexes()
                .Where(info => atTheStart.Contains(info.Name) && info.NeedsInitialization != LuiInitializationNeeds.None)
                .Select(info => new WaitingIndex(info.Name, info.NeedsInitialization)),
        ];
    }
}
