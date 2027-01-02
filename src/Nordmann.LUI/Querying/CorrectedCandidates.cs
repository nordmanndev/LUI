namespace Nordmann.LUI.Querying;

/// <summary>
/// What the typo correction gives back (ADR-0012, issue #355): the candidates of the input united with those of its
/// corrections, and what was searched. A value, not an object: the read path allocates nothing for it.
/// </summary>
/// <param name="Candidates">The buffer of the candidates: the one of the input when no correction found anything, a united one otherwise.</param>
/// <param name="Count">How many candidates the buffer holds.</param>
/// <param name="Truncated">Whether a read, or the union, was cut at the limit of the candidates.</param>
/// <param name="Queries">The inputs that were searched, the input of the caller first.</param>
/// <param name="CorrectedTo">The correction that was taken — the first one that still has a candidate after the cap —, or <see langword="null"/>.</param>
/// <param name="Distance">The distance of that correction, when the query asked for an explanation (ADR-0085); 0 otherwise.</param>
internal readonly record struct CorrectedCandidates(
    Scored[] Candidates,
    int Count,
    bool Truncated,
    IReadOnlyList<string> Queries,
    string? CorrectedTo,
    int Distance);
