namespace Nordmann.LUI.Schema;

/// <summary>
/// The content source <c>Embedded</c> (ADR-0014, ADR-0015, ADR-0006, ADR-0011): the content lives in a table of the
/// library, <c>lui_&lt;name&gt;_content</c>, with its generated columns, three indexes, an FTS5 table and three
/// triggers; the application writes through the index.
/// </summary>
internal sealed class EmbeddedSource : ContentSource
{
    /// <summary>The name of the source in <c>lui_meta</c> and in the definition.</summary>
    internal const string SourceName = "Embedded";

    internal EmbeddedSource(string indexName, IndexDefinition definition)
        : base(indexName, definition)
    {
        ContentTable = EmbeddedStatements.ContentTable(indexName);
        FtsTable = EmbeddedStatements.FtsTable(indexName);
        Statements = new EmbeddedStatements(indexName, definition, Rules);
    }

    internal override string ContentTable { get; }

    internal override string FtsTable { get; }

    /// <inheritdoc/>
    internal override EmbeddedStatements Statements { get; }

    internal override bool PrefixReadsText => false;
}
