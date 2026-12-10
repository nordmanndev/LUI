namespace Nordmann.LUI;

/// <summary>What the typo correction of a query did (ADR-0012, ADR-0085) — one value, whether it ran or not.</summary>
public enum LuiCorrectionOutcome
{
    /// <summary>The input was corrected, and a correction found candidates: <see cref="LuiResult{TKey}.CorrectedTo"/> names it.</summary>
    Corrected = 0,

    /// <summary>
    /// The correction ran and corrected nothing: the dictionary had nothing near the input, or no correction kept a candidate after
    /// the cap — a correction may have read some (<see cref="LuiCorrectionVariant.Candidates"/>) that the cap dropped for candidates
    /// at a word start.
    /// </summary>
    NothingNear = 1,

    /// <summary>Not run: a candidate stands at a word start, so the input is no typo (ADR-0012).</summary>
    FoundAtWordStart = 2,

    /// <summary>
    /// Not run: the input has fewer than three letters (in a multi-word index without its spaces). It takes the prefix path,
    /// and the dictionary holds no beginning that short (ADR-0008, ADR-0012).
    /// </summary>
    TooShort = 3,

    /// <summary>Not run: the index forgives no typo (<see cref="LuiTypoDistance.None"/>), or the query switched the correction off.</summary>
    SwitchedOff = 4,

    /// <summary>
    /// Not run: the correction was wanted, but the typo dictionary was not built or was being built, or was discarded while the
    /// query asked it — a query never builds it
    /// (ADR-0042). The same as <see cref="LuiResult{TKey}.TypoDictionaryNotReady"/>.
    /// </summary>
    DictionaryNotReady = 5,
}
