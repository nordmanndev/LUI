namespace Nordmann.LUI.Benchmarks;

/// <summary>The payload of a suggestion: five fields, about 200 bytes of JSON (ADR-0074, issue #262).</summary>
/// <param name="Title">The title; the text of the entry.</param>
/// <param name="Description">A line of text.</param>
/// <param name="Minutes">A number of minutes.</param>
/// <param name="Rating">A rating.</param>
/// <param name="Category">A category.</param>
public sealed record SuggestionPayload(string Title, string Description, int Minutes, double Rating, string Category);
