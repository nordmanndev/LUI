using Nordmann.LUI.Sample.Data;

namespace Nordmann.LUI.Sample.Indexes;

/// <summary>
/// The indexes of the application, declared once (ADR-0073). Every call site — the host at its start, the facades behind the
/// routes, the tests — uses these objects: the name, the kind, the key type and the payload type are written here and nowhere
/// else, and a call site cannot name the wrong type. The class is called <c>SearchIndexes</c>: <c>Indexes</c> would collide
/// with the namespace of this folder.
/// </summary>
internal static class SearchIndexes
{
    /// <summary>Embedded, <c>long</c> keys, a JSON payload: several words, one typo forgiven. The payload type is declared here, once.</summary>
    internal static readonly LuiIndexDefinition<long, RecipePayload> Recipes =
        new("recipes", index => index.MultiWord().TypoTolerance());

    /// <summary>Embedded, <c>long</c> keys, no payload: people, with the typo dictionary of their own.</summary>
    internal static readonly LuiIndexDefinition<long> Names =
        new("names", index => index.MultiWord().TypoTolerance());

    /// <summary>
    /// Linked to the application's own <c>tag</c> table: LUI keeps no copy of the text. The payload is built from two columns of
    /// the row — the map is part of the definition and is code, never stored or compared.
    /// </summary>
    internal static readonly LuiLinkedIndexDefinition<long, TagPayload> Tags =
        new("tags", index => index.SingleWord()
            .LinkTo(SampleDatabase.TagTable, key: "id", text: "name", weight: "usage_count", priority: "rank")
            .WithPayload(["kind", "color"], row => new TagPayload(row.GetString("kind"), row.GetString("color")))
            .TypoTolerance());

    /// <summary>Embedded, <see cref="Guid"/> keys, no payload: the key type is the type argument, and <c>hit.Key</c> is a <see cref="Guid"/>.</summary>
    internal static readonly LuiIndexDefinition<Guid> Sessions =
        new("sessions", index => index.SingleWord());

    // The bulk indexes (ADR-0029): declared like the others, created when the page asks for them — an index of a million
    // entries is minutes of work, and nobody pays for it who does not want it.

    /// <summary>The words of the German word list.</summary>
    internal static readonly LuiIndexDefinition<long> Words =
        new("words", index => index.SingleWord());

    /// <summary>The names of Bogus's German locale — people misspell names, so this one forgives a typo.</summary>
    internal static readonly LuiIndexDefinition<long> People =
        new("people", index => index.MultiWord().TypoTolerance());

    /// <summary>The tags of Bogus's German locale.</summary>
    internal static readonly LuiIndexDefinition<long> Hashtags =
        new("hashtags", index => index.SingleWord());

    /// <summary>
    /// The indexes that exist from the start of the application: <c>catalog.Create</c> brings them all after <c>Build()</c>, and
    /// the readiness check of the host looks at them. The bulk indexes are not among them.
    /// </summary>
    internal static IReadOnlyList<LuiIndexDefinitionBase> AtTheStart { get; } = [Recipes, Names, Tags, Sessions];
}
