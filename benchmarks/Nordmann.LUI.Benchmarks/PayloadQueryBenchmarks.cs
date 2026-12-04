using System.Text.Json;
using System.Text.Json.Serialization;
using BenchmarkDotNet.Attributes;
using Nordmann.LUI.Testing;

namespace Nordmann.LUI.Benchmarks;

/// <summary>
/// A query of twenty hits with and without a payload, on the same entries (ADR-0074): what loading the payloads of the hits
/// with the query costs. The two cases are one benchmark with the baseline on the query without payload, so the ratio column
/// of the report is the "+15 %" of the budget of #258; the memory diagnoser gives the allocation per query for the budget of ADR-0032.
/// The two indexes live in one file, were built from the same entries and have the same definition but the payload type.
/// <code>dotnet run -c Release --project benchmarks/Nordmann.LUI.Benchmarks -- --filter *PayloadQueryBenchmarks*</code>
/// </summary>
[MemoryDiagnoser]
#pragma warning disable CA1001 // BenchmarkDotNet owns the lifetime
public class PayloadQueryBenchmarks
{
    private TestDatabase? _database;
    private LuiCatalog? _catalog;
    private LuiEmbeddedIndex<long>? _plain;
    private LuiEmbeddedIndex<long, SuggestionPayload>? _withPayload;

    /// <summary>The corpus the indexes are built from.</summary>
    [Params(QuerySettings.CorpusWords, QuerySettings.CorpusTitles)]
    public string Corpus { get; set; } = string.Empty;

    /// <summary>The entries of each index.</summary>
    [Params(200_000)]
    public int Entries { get; set; }

    /// <summary>What a user typed: two letters and a short word, as in <c>QueryBenchmarks</c> — twenty hits come back for both (the setup checks).</summary>
    [Params("ka", "haus")]
    public string Input { get; set; } = string.Empty;

    /// <summary>How many candidates are ranked.</summary>
    [Params(500)]
    public int Candidates { get; set; }

    /// <summary>The order of the ranking.</summary>
    [Params(QuerySettings.OrderStartSimilarity)]
    public string Order { get; set; } = string.Empty;

    /// <summary>The measure of the similarity.</summary>
    [Params(nameof(LuiSimilarity.JaroWinkler))]
    public string Similarity { get; set; } = string.Empty;

    /// <summary>Whether an input without a word start is corrected.</summary>
    [Params(false)]
    public bool Correction { get; set; }

    /// <summary>Where the content of the indexes lives.</summary>
    [Params(QuerySettings.Embedded)]
    public string Source { get; set; } = string.Empty;

    [GlobalSetup]
    public void Setup()
    {
        var corpus = Testing.Corpus.From(CorpusFile.Open(QuerySettings.FileOf(Corpus), Entries, 0));
        _database = new TestDatabase();
        _catalog = _database.Open(new LuiCatalogOptions
        {
            Pragmas = new LuiPragmas { CacheSizeMegabytes = 512 },
            Payloads = new LuiPayloadRegistry().Use(SuggestionJsonContext.Default),
        });

        _plain = _catalog.Create(new LuiIndexDefinition<long>("bench_plain", index => Describe(corpus, index)));
        _withPayload = _catalog.Create(new LuiIndexDefinition<long, SuggestionPayload>("bench_payload", index => Describe(corpus, index)));
        var sync = new LuiSyncOptions { BatchSize = 100_000 };
        _plain.Sync(corpus.Entries(), sync);
        _withPayload.Sync(
            corpus.Entries().Select(entry => new LuiEntry<long, SuggestionPayload>(entry.Key, entry.Text, PayloadOf(entry.Text)) { Weight = entry.Weight }),
            sync);

        // the payload is about 200 bytes of JSON; a case that is not is not the case of the budget
        var bytes = corpus.Texts.Take(10_000).Average(text => JsonSerializer.SerializeToUtf8Bytes(PayloadOf(text), SuggestionJsonContext.Default.SuggestionPayload).Length);
        if (bytes is < 170 or > 230)
        {
            throw new InvalidOperationException($"The payload of the benchmark is {bytes:F0} bytes of JSON on average; the case is about 200.");
        }

        // twenty hits from both, and as many candidates ranked: a query that finds fewer is not the case of the budget, and a case
        // that ranks a different number of candidates compares two different amounts of work (the keys are not compared)
        var settings = Settings;
        var without = settings.Run(_plain);
        var with = settings.Run(_withPayload);
        if (with.Hits.Count != 20 || without.Hits.Count != 20 || without.CandidatesConsidered != with.CandidatesConsidered)
        {
            throw new InvalidOperationException(
                $"The query '{Input}' finds {without.Hits.Count} hits without and {with.Hits.Count} with the payload (ranked: {without.CandidatesConsidered} / {with.CandidatesConsidered}); "
                + "the case is twenty hits from both.");
        }
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _catalog?.Dispose();
        _database?.Dispose();
    }

    /// <summary>The query without payload: the baseline of the ratio.</summary>
    /// <returns>The number of hits.</returns>
    [Benchmark(Baseline = true, Description = "Search_without_payload")]
    public int SearchWithoutPayload() => Settings.Run(_plain!).Hits.Count;

    /// <summary>The same query with a payload of about 200 bytes of JSON: read and deserialized for each hit.</summary>
    /// <returns>The number of hits.</returns>
    [Benchmark(Description = "Search_with_payload")]
    public int SearchWithPayload() => Settings.Run(_withPayload!).Hits.Count;

    /// <summary>The settings of this case — the query the report names.</summary>
    private QuerySettings Settings => new()
    {
        Corpus = Corpus,
        Entries = Entries,
        Input = Input,
        Candidates = Candidates,
        Order = Order,
        Similarity = Similarity,
        Correction = Correction,
        Source = Source
    };

    private static LuiEmbeddedIndexBuilder Describe(Corpus corpus, LuiIndexKindBuilder index) =>
        corpus.Kind == CorpusKind.MultiWord ? index.MultiWord().TypoTolerance() : index.SingleWord().TypoTolerance();

    /// <summary>The payload of an entry: its text and four fields that do not depend on it, about 200 bytes of JSON in all.</summary>
    private static SuggestionPayload PayloadOf(string text) =>
        new(text, "A moist cake with fresh apples, cinnamon and almonds, easy to make in an hour for six people.", 45, 4.5, "Cakes and tarts");
}
#pragma warning restore CA1001
