namespace Nordmann.LUI.Sample.Data;

/// <summary>
/// What a hit of <c>recipes</c> carries besides its text: the category the page groups by, the time the page shows
/// as meta, and an emoji. Stored as JSON next to the entry — an embedded index with a payload type, whose serializer the
/// registry of the catalog holds (ADR-0072). <c>[LuiPayloadName]</c> is the name the index stores for the type: the class
/// can be renamed or moved without changing the definition of the index.
/// </summary>
[LuiPayloadName("recipe")]
internal sealed record RecipePayload(string Category, int Minutes, string Emoji);
