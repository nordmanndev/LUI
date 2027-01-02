using Nordmann.LUI.Normalization;

namespace Nordmann.LUI.Schema;

/// <summary>
/// Where the content of an index lives (ADR-0014, ADR-0015), and everything that depends on it: the
/// names of the tables and the directory of the statements (<see cref="Statements"/>) — those that create the
/// tables, and the SQL that the query path and the typo dictionary read with. The query path knows this class, not a
/// table name — so a second source (<c>Linked</c>, a table of the application) is a second subclass, not a second
/// query path (ADR-0014).
/// </summary>
internal abstract class ContentSource
{
    protected ContentSource(string indexName, IndexDefinition definition)
    {
        IndexName = indexName;
        Definition = definition;
        Rules = IndexKindRules.For(definition.Kind);
        Normalization = new NormalizationOptions { GermanTransliteration = definition.GermanTransliteration };
    }

    /// <summary>The name of the index.</summary>
    internal string IndexName { get; }

    /// <summary>The stored definition of the index.</summary>
    internal IndexDefinition Definition { get; }

    /// <summary>The rules of the kind of the index — everything that follows from the kind.</summary>
    internal IndexKindRules Rules { get; }

    /// <summary>The normalisation the content was stored with — the one every input is read with.</summary>
    internal NormalizationOptions Normalization { get; }

    /// <summary>
    /// Whether the text of an entry can change without the index (<c>Linked</c>: the application writes its table, and
    /// the index follows when it is told). Then every candidate is checked against its text as it is now.
    /// </summary>
    internal virtual bool TextCanChangeUnderTheIndex => false;

    /// <summary>The table that holds the texts and the generated search columns.</summary>
    internal abstract string ContentTable { get; }

    /// <summary>The FTS5 table over <see cref="IndexKindRules.IndexedColumn"/>.</summary>
    internal abstract string FtsTable { get; }

    /// <summary>The directory of the statements of the source: each one complete, under its name, built once (issue #348).</summary>
    internal abstract SourceStatements Statements { get; }

    /// <summary>
    /// Whether the statement of the prefix path reads the text of its candidates. A source whose texts cannot change under the
    /// index (<see cref="TextCanChangeUnderTheIndex"/>) does not: the ranking of the prefix path is the weight alone, and the
    /// text of a hit comes from <see cref="SourceStatements.HitsWithText"/> (ADR-0028, issue #173).
    /// </summary>
    internal virtual bool PrefixReadsText => true;
}
