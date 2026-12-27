namespace Nordmann.LUI;

/// <summary>
/// What the typo correction of one query did (ADR-0012, ADR-0085): whether it ran, and if not, why; what it searched, how
/// far each correction is from the input, and which one the result names. It is a class with reference equality: it holds
/// a list.
/// </summary>
public sealed class LuiCorrectionExplanation
{
    /// <summary>What happened: corrected, nothing near, or the reason the correction did not run.</summary>
    public LuiCorrectionOutcome Outcome { get; init; }

    /// <summary>
    /// The correction the result names — the same text as <see cref="LuiResult{TKey}.CorrectedTo"/>; <see langword="null"/>
    /// unless <see cref="Outcome"/> is <see cref="LuiCorrectionOutcome.Corrected"/>.
    /// </summary>
    public string? CorrectedTo { get; init; }

    /// <summary>
    /// The edits between the input and <see cref="CorrectedTo"/>; <see langword="null"/> when nothing was corrected. The edits are
    /// counted by the dictionary, on the beginning of each word it looked up — at most its first ten letters, or the reach of the
    /// index (ADR-0095) — and summed over the words; a typo behind the reach is never corrected, so it is never counted either (ADR-0012).
    /// </summary>
    public int? Distance { get; init; }

    /// <summary>
    /// The corrections that were searched, best first, at most three — empty when the correction did not run or the
    /// dictionary gave no correction. Under <see cref="LuiCorrectionOutcome.NothingNear"/> it may list corrections whose candidates
    /// were none or were capped away. The one the result names is the first that still had a candidate after the cap.
    /// </summary>
    public IReadOnlyList<LuiCorrectionVariant> Variants { get; init; } = [];
}
