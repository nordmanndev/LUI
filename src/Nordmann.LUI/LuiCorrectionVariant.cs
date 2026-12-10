namespace Nordmann.LUI;

/// <summary>One correction a query searched (ADR-0085): its text, how far it is from the input, and what its search found.</summary>
public sealed record LuiCorrectionVariant
{
    /// <summary>The corrected input, in the search form the index compares (case and diacritics folded).</summary>
    public required string Text { get; init; }

    /// <summary>The edits between the input and <see cref="Text"/>, as <see cref="LuiCorrectionExplanation.Distance"/> counts them.</summary>
    public int Distance { get; init; }

    /// <summary>
    /// How many candidates its search read — at most the candidate budget of the query, counted before its candidates and those
    /// of the input were capped to the budget together; 0 when it found none.
    /// </summary>
    public int Candidates { get; init; }
}
