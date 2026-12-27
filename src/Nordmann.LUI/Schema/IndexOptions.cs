namespace Nordmann.LUI.Schema;

/// <summary>
/// The options of an index description besides its kind, key and payload (review of 2026-11-04, C.1, issue #40): the
/// similarity of the queries, the German transliteration and the typo tolerance. One record, so that a builder that
/// becomes another builder — <c>LinkTo</c> — passes all of them on at once: an
/// option copied by hand is an option that can be forgotten (PR #12).
/// <para>
/// "Options", as in <c>LuiCatalogOptions</c>, <c>LuiQueryOptions</c>, <c>LuiSyncOptions</c>: what the builder holds, not
/// what is stored. The stored contract is the <see cref="IndexDefinition"/>; of these options only the transliteration
/// goes into it, when the index is created (review of pull request 45, M1).
/// </para>
/// </summary>
/// <param name="Similarity">The similarity measure; <see langword="null"/> takes the default of the kind.</param>
/// <param name="GermanTransliteration">Whether <c>ä → ae</c>, <c>ß → ss</c> is applied.</param>
/// <param name="TypoDistance">How many errors a query forgives; <see cref="LuiTypoDistance.None"/> is no correction.</param>
/// <param name="TypoReach">How far into a word a typo is corrected (ADR-0095); ten letters unless the definition says otherwise.</param>
internal sealed record IndexOptions(
    ILuiSimilarity? Similarity,
    bool GermanTransliteration,
    LuiTypoDistance TypoDistance,
    LuiTypoReach TypoReach = LuiTypoReach.TenLetters)
{
    /// <summary>The options of a description that changed none: the kind's similarity, transliteration on, no correction.</summary>
    internal static IndexOptions Default { get; } = new(Similarity: null, GermanTransliteration: true, TypoDistance: LuiTypoDistance.None);
}
