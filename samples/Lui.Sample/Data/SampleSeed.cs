using Nordmann.LUI.Sample.Indexes;

namespace Nordmann.LUI.Sample.Data;

/// <summary>
/// The entries the sample starts with, as the sources of the embedded indexes (<c>Sync</c> compares an index with them)
/// and as the first fill of an empty one.
/// </summary>
internal static class SampleSeed
{
    internal static IReadOnlyList<LuiEntry<long, RecipePayload>> Recipes() =>
        [.. RecipeData.All.Select((recipe, i) => new LuiEntry<long, RecipePayload>(i + 1, recipe.Text, new RecipePayload(recipe.Category, recipe.Minutes, recipe.Emoji))
        {
            Weight = recipe.Weight,
            Priority = recipe.Priority,
        })];

    internal static IReadOnlyList<LuiEntry<long>> Names() =>
        [.. NameData.All.Select((name, i) => new LuiEntry<long>(i + 1, name.Text) { Weight = name.Weight })];

    /// <summary>
    /// Fills what is empty, once: the embedded indexes of the application with the seed. This is the application's own data and is not
    /// the start of LUI: the triggers and the first sync of the linked index and the typo dictionaries are <c>catalog.Initialize()</c>,
    /// which the background service of the host calls after this (ADR-0076).
    /// </summary>
    internal static void Apply(SampleIndexes indexes)
    {
        // A bulk index is no IEmbeddedSampleIndex: it is filled by the button of the index panel, not by the seed (ADR-0029) —
        // its source is what the user asks for, and nothing is asked for until then.
        foreach (var index in indexes.All.OfType<IEmbeddedSampleIndex>())
        {
            if (index.Describe().Count == 0)
            {
                index.Sync(CancellationToken.None);
            }
        }
    }
}
