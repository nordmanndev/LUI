#pragma warning disable MA0048 // the generic form of a name that has a non-generic file: <Name>OfKeyAndPayload.cs (ADR-0073)
namespace Nordmann.LUI;

/// <summary>
/// The answer of a search through a handle with a payload (ADR-0073). It is a class with reference equality: a result holds a
/// list, and a value equality over a list would be a lie.
/// </summary>
/// <typeparam name="TKey">The type of the keys of the index.</typeparam>
/// <typeparam name="TPayload">The type of the payload of the index.</typeparam>
public sealed class LuiResult<TKey, TPayload>
    where TKey : notnull
    where TPayload : notnull
{
    /// <summary>The query that was run.</summary>
    public required string Query { get; init; }

    /// <summary>The hits, in the order of the ranking.</summary>
    public required IReadOnlyList<LuiHit<TKey, TPayload>> Hits { get; init; }

    /// <summary>How many candidates the query looked at.</summary>
    public int CandidatesConsidered { get; init; }

    /// <summary>Whether more candidates were found than the query took.</summary>
    public bool Truncated { get; init; }

    /// <summary>
    /// The text that was searched instead of the input when the typo tolerance corrected it, in the search form the index
    /// compares (case and diacritics folded) — what a "did you mean" shows; <see langword="null"/> when nothing was corrected.
    /// Why nothing was corrected, and how far the correction is, says <see cref="Explanation"/>.
    /// </summary>
    public string? CorrectedTo { get; init; }

    /// <summary>
    /// Whether the input wanted a correction and the typo dictionary of the index was not ready for it — not built (a query
    /// never builds it, ADR-0042) or being built. The hits are what the input found on its own; they can be better once the
    /// dictionary is built. Every other reason the correction did not run is in <see cref="Explanation"/>.
    /// </summary>
    public bool TypoDictionaryNotReady { get; init; }

    /// <summary>The phases of the query, when <c>TrackTimings</c> was on.</summary>
    public LuiTimings? Timings { get; init; }

    /// <summary>What the query did besides its hits, when <c>Explain</c> was on (ADR-0085); <see langword="null"/> otherwise.</summary>
    public LuiExplanation? Explanation { get; init; }

    /// <summary>The result of the index below the handle, with the hits its sink made while the query read them (issue #280).</summary>
    internal static LuiResult<TKey, TPayload> From(in RawResult result, LuiHit<TKey, TPayload>[] hits) =>
        new()
        {
            Query = result.Query,
            Hits = hits,
            CandidatesConsidered = result.CandidatesConsidered,
            Truncated = result.Truncated,
            CorrectedTo = result.CorrectedTo,
            TypoDictionaryNotReady = result.TypoDictionaryNotReady,
            Timings = result.Timings,
            Explanation = result.Explanation,
        };
}
#pragma warning restore MA0048
