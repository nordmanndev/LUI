namespace Nordmann.LUI.Schema;

/// <summary>
/// The rules of a single-word index (ADR-0014): tags, words, compounds. The input is searched
/// as a whole, in <c>search_text</c>.
/// </summary>
internal sealed class SingleWordRules : IndexKindRules
{
    internal static readonly SingleWordRules Instance = new();

    private SingleWordRules()
    {
    }

    internal override LuiIndexKind Kind => LuiIndexKind.SingleWord;

    internal override ILuiSimilarity DefaultSimilarity => LuiSimilarity.JaroWinkler;

    internal override string IndexedColumn => "search_text";

    // search_text without its '#': the hash is not part of the word (ADR-0008). lower() folds ASCII only (ADR-0005).
    internal override string PrefixSource => "replace(search_text, '#', '')";

    internal override string? CompactColumnDefinition => null;

    internal override string IndexedValue(string searchForm) => searchForm;

    internal override string PrefixValue(string searchForm) => $"replace({searchForm}, '#', '')";

    internal override IReadOnlyList<string> Words(string search) => [];

    internal override string PrefixKey(string search, string compact) =>
        search.Replace("#", string.Empty, StringComparison.Ordinal);

    internal override bool IsPrefixPath(int searchLength, int compactLength) => searchLength < MinimumTrigramLength;

    internal override bool StillMatches(
        ReadOnlySpan<char> searchForm, bool prefixPath, string prefixKey, string search, string compact, IReadOnlyList<string> words)
    {
        if (!prefixPath)
        {
            return searchForm.Contains(search, StringComparison.Ordinal);
        }

        // the prefix columns hold the text without its '#'
        var start = searchForm.IndexOfAnyExcept('#');
        return start >= 0 && searchForm[start..].StartsWith(prefixKey, StringComparison.Ordinal);
    }

    /// <summary><c>search_text : "…"</c>.</summary>
    internal override string Expression(string search, string compact, IReadOnlyList<string> words) =>
        $"search_text : {Quote(search)}";
}
