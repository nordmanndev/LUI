using Nordmann.LUI.Sample.Api;

namespace Nordmann.LUI.Sample.Indexes;

/// <summary>
/// An <c>Embedded</c> index (ADR-0014, ADR-0015) that stores no payload — the handle of a definition without a payload type: the entries
/// live in LUI's own table and the page writes through the library. The seed is the "source of truth" the sample syncs from; it stands
/// for the table of another database, or a file, that an application would sync from (<c>Sync(entries)</c>, ADR-0016).
/// </summary>
internal sealed class EmbeddedSampleIndex(
    LuiCatalog catalog,
    LuiIndexDefinition<long> definition,
    Func<IReadOnlyList<LuiEntry<long>>> seed,
    string description) : IEmbeddedSampleIndex
{
    /// <summary>The handle of the index — asked for where it is used: the call is a lookup, 0 bytes and no SQL (ADR-0075).</summary>
    private LuiEmbeddedIndex<long> Index => catalog.Index(definition);

    public string Name => definition.Name;

    public IndexInfo Describe() => new(
        Index.Name,
        Index.Kind.ToString(),
        "Embedded",
        Index.TypoDistance.ToString(),
        Index.TypoDictionaryState.ToString(),
        Index.Count(),
        "none",
        description,
        Pending: null,
        Triggers: null);

    public SuggestResponse Suggest(string text, LuiQueryOptions options, CancellationToken cancellationToken) =>
        SuggestMapper.Run(Index, text, options, cancellationToken);

    public long Upsert(UpsertRequest request)
    {
        var key = request.Key ?? Random.Shared.NextInt64(1_000_000, 1_000_000_000_000);
        if (request.Payload is { ValueKind: not (System.Text.Json.JsonValueKind.Null or System.Text.Json.JsonValueKind.Undefined) })
        {
            throw new ArgumentException($"The index '{definition.Name}' stores no payload.", nameof(request));
        }

        Index.Upsert(new LuiEntry<long>(key, request.Text) { Weight = request.Weight, Priority = request.Priority });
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
