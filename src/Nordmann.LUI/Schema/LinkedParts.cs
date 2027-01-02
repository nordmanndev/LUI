using Nordmann.LUI.Normalization;

namespace Nordmann.LUI.Schema;

/// <summary>
/// The parts the statements of a linked index are made of (issue #348): the names of the tables and the expressions over
/// a row of the application's table. <see cref="LinkedStatements"/> puts every statement together from them, once.
/// <para>
/// Where a part differs between an index with whole-number keys and one with text keys (ADR-0080), both forms stand
/// here side by side; where a whole statement differs, they stand side by side in <see cref="LinkedStatements"/>.
/// </para>
/// </summary>
internal sealed class LinkedParts
{
    internal LinkedParts(string indexName, IndexDefinition definition, LinkDefinition link, IndexKindRules rules, long maxKey, bool textKeys)
    {
        IndexName = indexName;
        TextKeys = textKeys;
        Content = Identifier.Quote(link.Table);
        Fts = LinkedStatements.FtsTable(indexName);
        Entries = LinkedStatements.EntryTable(indexName);
        Pending = LinkedStatements.PendingTable(indexName);
        Changed = textKeys ? "temp.lui_changed_keys" : "temp.lui_changed_rows";
        EntryKey = textKeys ? "key" : "doc_id";
        KeyColumn = Identifier.Quote(link.Key);

        var key = $"h.{KeyColumn}";
        Key = textKeys ? $"{key} COLLATE BINARY" : key;
        Text = $"h.{Identifier.Quote(link.Text)}";

        // A weight or a priority out of range would break the packed rowid; the application's table may hold
        // anything, so they are brought into range: a negative weight is 0, a priority outside 0 … 3 is normal.
        Weight = link.Weight is { } weight
            ? $"min(max(coalesce(CAST(h.{Identifier.Quote(weight)} AS INTEGER), 0), 0), {RowId.MaxWeight})"
            : "0";
        var priority = link.Priority is { } column
            ? $"CASE WHEN CAST(h.{Identifier.Quote(column)} AS INTEGER) BETWEEN 0 AND 3 THEN CAST(h.{Identifier.Quote(column)} AS INTEGER) ELSE 3 END"
            : "3";

        var norm = SqlNormalizer.Transliteration(Text, definition.GermanTransliteration);
        IndexedColumn = rules.IndexedColumn;
        IndexedValue = rules.IndexedValue(norm);
        Prefix = $"lower({rules.PrefixValue(norm)})";
        TextHash = Schema.TextHash.Of(Text);
        HasText = $"{Text} IS NOT NULL AND {Text} <> ''";
        KeyInRange = $"{key} BETWEEN 0 AND {maxKey.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        Indexable = textKeys ? $"{HasText} AND typeof({Key}) = 'text' AND {Key} <> ''" : $"{HasText} AND {KeyInRange}";
        RowsFrom = textKeys ? $"{Key} > $from AND typeof({Key}) = 'text'" : $"{Key} > $from";

        // the rank of an entry: with whole-number keys the whole rowid of the search index, which holds the key; with text keys
        // the part above the document id, which the table of the entries gives out
        RankColumn = textKeys ? "sort_rank" : "fts_rowid";
        RankValue = textKeys
            ? $"(({priority} << 61) | (({RowId.MaxWeight} - {Weight}) << 32))"
            : $"({priority} << 61) | (({RowId.MaxWeight} - {Weight}) << 32) | {key}";
        RankChanged = $"s.{RankColumn} IS NOT {RankValue}";
        HasOldPrefixKeys =
            $"(s.prefix_2 IS NOT {SqlNormalizer.Transliteration("s.prefix_2", germanTransliteration: false)} AND s.prefix_2 IS NOT substr({Prefix}, 1, 2))";
        CurrentGeneration = $"-(SELECT sync_generation FROM lui_meta WHERE index_name = '{indexName}')";
        WatchedColumns = string.Join(
            ", ",
            new[] { link.Key, link.Text, link.Weight, link.Priority }.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Select(Identifier.Quote));
    }

    /// <summary>The name of the index.</summary>
    internal string IndexName { get; }

    /// <summary>Whether the key of the index is a text (ADR-0080) and not a whole number.</summary>
    internal bool TextKeys { get; }

    /// <summary>The table of the application, quoted.</summary>
    internal string Content { get; }

    /// <summary>The search index.</summary>
    internal string Fts { get; }

    /// <summary>The table of the entries: what the index knows about a row.</summary>
    internal string Entries { get; }

    /// <summary>The outbox: the keys the triggers noted.</summary>
    internal string Pending { get; }

    /// <summary>The temporary table of the rows of a batch that a sync writes.</summary>
    internal string Changed { get; }

    /// <summary>The column of the table of the entries that holds the key of the row: the document id, or the text key.</summary>
    internal string EntryKey { get; }

    /// <summary>The key column of the application's table, quoted, without the table.</summary>
    internal string KeyColumn { get; }

    /// <summary>The key of a row <c>h</c> of the application's table; a text key is compared byte by byte.</summary>
    internal string Key { get; }

    /// <summary>The text of a row <c>h</c>.</summary>
    internal string Text { get; }

    /// <summary>The weight of a row <c>h</c>, brought into range.</summary>
    internal string Weight { get; }

    /// <summary>The indexed column of the search index.</summary>
    internal string IndexedColumn { get; }

    /// <summary>The value of the indexed column for a row <c>h</c>.</summary>
    internal string IndexedValue { get; }

    /// <summary>The beginning of the text of a row <c>h</c>, as the prefix path stores it.</summary>
    internal string Prefix { get; }

    /// <summary>The fingerprint of the text of a row <c>h</c> (ADR-0081).</summary>
    internal string TextHash { get; }

    /// <summary>A row <c>h</c> has a text.</summary>
    internal string HasText { get; }

    /// <summary>A whole-number key of a row <c>h</c> can be a document id of the index.</summary>
    internal string KeyInRange { get; }

    /// <summary>A row <c>h</c> gets an entry: it has a text and a key the index can hold.</summary>
    internal string Indexable { get; }

    /// <summary>The rows <c>h</c> behind <c>$from</c>, in the order of the key — where a batch of a sync begins.</summary>
    internal string RowsFrom { get; }

    /// <summary>The column of the table of the entries that holds the rank.</summary>
    internal string RankColumn { get; }

    /// <summary>The rank a row <c>h</c> gives now.</summary>
    internal string RankValue { get; }

    /// <summary>The entry <c>s</c> holds another rank than its row <c>h</c> gives now.</summary>
    internal string RankChanged { get; }

    /// <summary>
    /// The entry <c>s</c> holds prefix keys of an older format of the folding, which the row <c>h</c> does not give any more.
    /// </summary>
    internal string HasOldPrefixKeys { get; }

    /// <summary>The generation a write beside a sync marks its entries with: the negative of the one the catalog holds.</summary>
    internal string CurrentGeneration { get; }

    /// <summary>The columns of the application's table whose change the update trigger notes, quoted.</summary>
    internal string WatchedColumns { get; }

    /// <summary>The entries of a batch: those whose <paramref name="key"/> is behind <c>$from</c> and not behind <c>$to</c>.</summary>
    /// <param name="key">The key column, as the statement names it.</param>
    /// <returns>The condition.</returns>
    internal static string OfTheBatch(string key) => $"{key} > $from AND {key} <= $to";
}
