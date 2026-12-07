namespace Nordmann.LUI;

/// <summary>
/// The answer of a query as the handle receives it (ADR-0073): what <see cref="LuiResult{TKey}"/> carries besides the hits; the hits
/// went to the <see cref="HitSink"/> of the handle while the query read them (issue #280).
/// </summary>
internal readonly record struct RawResult
{
    /// <summary>The input that was searched.</summary>
    internal required string Query { get; init; }

    /// <summary>How many candidates were ranked.</summary>
    internal int CandidatesConsidered { get; init; }

    /// <summary>Whether more candidates were there than were ranked.</summary>
    internal bool Truncated { get; init; }

    /// <summary>What was searched when the typo tolerance corrected the input.</summary>
    internal string? CorrectedQuery { get; init; }

    /// <summary>Whether a correction was wanted and not searched.</summary>
    internal bool CorrectionSkipped { get; init; }

    /// <summary>Where the time went; only set with <see cref="LuiQueryOptions.TrackTimings"/>.</summary>
    internal LuiTimings? Timings { get; init; }
}
