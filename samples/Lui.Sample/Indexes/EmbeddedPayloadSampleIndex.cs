using System.Text.Json;
using Nordmann.LUI.Sample.Api;
using Nordmann.LUI.Sample.Data;

namespace Nordmann.LUI.Sample.Indexes;

/// <summary>
/// An <c>Embedded</c> index (ADR-0014, ADR-0015) with a payload — the handle of a definition with a payload type: the entries carry the
/// payload, and so do the hits. The seed is the "source of truth" the sample syncs from (<c>Sync(entries)</c>, ADR-0016).
/// </summary>
internal sealed class EmbeddedPayloadSampleIndex(
    LuiCatalog catalog,
    LuiIndexDefinition<long, RecipePayload> definition,
    Func<IReadOnlyList<LuiEntry<long, RecipePayload>>> seed,
    string payloadDescription,
    string description) : IEmbeddedSampleIndex
{
    /// <summary>The handle of the index — asked for where it is used: the call is a lookup, 0 bytes and no SQL (ADR-0075).</summary>
    private LuiEmbeddedIndex<long, RecipePayload> Index => catalog.Index(definition);

    public string Name => definition.Name;

    public IndexInfo Describe() => new(
        Index.Name,
        Index.Kind.ToString(),
        "Embedded",
        Index.TypoDistance.ToString(),
        Index.TypoDictionaryState.ToString(),
        Index.Count(),
        payloadDescription,
        description,
        Pending: null,
        Triggers: null);

    public SuggestResponse Suggest(string text, LuiQueryOptions options, CancellationToken cancellationToken) =>
        SuggestMapper.Run(Index, text, options, cancellationToken);

    public long Upsert(UpsertRequest request)
    {
        var key = request.Key ?? Random.Shared.NextInt64(1_000_000, 1_000_000_000_000);
        if (request.Payload is not { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } json)
        {
            throw new ArgumentException($"The index '{definition.Name}' stores a payload with every entry.", nameof(request));
        }

        var payload = json.Deserialize(SampleJsonContext.Default.RecipePayload)!;
        Index.Upsert(new LuiEntry<long, RecipePayload>(key, request.Text, payload) { Weight = request.Weight, Priority = request.Priority });
        return key;
    }

    public bool Patch(long key, PatchRequest request)
    {
        var found = true;
        if (request.Weight is { } weight)
        {
            found &= Index.UpdateWeight(key, weight);
        }

        if (request.Priority is { } priority)
        {
            found &= Index.UpdatePriority(key, priority);
        }

        return found;
    }

    public bool Remove(long key) => Index.Remove(key);

    public LuiIntegrityReport Check() => Index.Check();

    public LuiIntegrityReport CheckAgainstSeed(CancellationToken cancellationToken) => Index.Check(seed(), cancellationToken);

    public void Rebuild() => Index.Rebuild();

    public void Optimize() => Index.Optimize();

    public void WarmUpTypoDictionary(CancellationToken cancellationToken) => Index.WarmUpTypoDictionary(cancellationToken);

    public void RebuildTypoDictionary(CancellationToken cancellationToken) => Index.RebuildTypoDictionary(cancellationToken);

    public object Sync(CancellationToken cancellationToken) => Index.Sync(seed(), options: null, cancellationToken);
}
