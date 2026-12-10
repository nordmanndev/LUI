namespace Nordmann.LUI;

/// <summary>
/// What a query did besides finding its hits — made only when the query asks for it with <see cref="LuiQueryOptions.Explain"/>
/// (ADR-0085); otherwise <see cref="LuiResult{TKey}.Explanation"/> is <see langword="null"/>. It is a diagnosis for the
/// application that wants to see the engine at work, not part of the answer.
/// </summary>
public sealed class LuiExplanation
{
    /// <summary>What the typo correction did, and why.</summary>
    public required LuiCorrectionExplanation Correction { get; init; }
}
