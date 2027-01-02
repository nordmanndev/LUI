namespace Nordmann.LUI.Schema;

/// <summary>
/// The directory of the statements of a source (issue #348): every statement an index runs, complete, under its name,
/// built once when the source is built. This is what every source has — the statements the query path, the typo
/// dictionary and the merge run (ADR-0014); <see cref="EmbeddedStatements"/> and <see cref="LinkedStatements"/> add
/// their own.
/// <para>
/// Every statement keeps the columns the query path reads in the same places, whatever the source calls them: the
/// candidates <c>(rowid, text)</c> — or <c>(rowid)</c> alone, <see cref="CandidateRows"/> —, the prefix path
/// <c>(rowid, text)</c> — or <c>(rowid)</c> alone when <see cref="ContentSource.PrefixReadsText"/> is false —, the hits
/// <c>(doc_id, key, payload …)</c> — and, last, <c>text</c> for the candidates that were read without it —, the typo
/// dictionary <c>(text, weight)</c>. Every name that reaches a statement has been checked against
/// <see cref="Identifier.Pattern"/>.
/// </para>
/// <para>
/// A statement that takes a number of parameters or the name of a temporary table of one call is a method: it is put
/// together here, and the caller keeps what it built.
/// </para>
/// </summary>
/// <param name="ftsTable">The search index of the source.</param>
internal abstract class SourceStatements(string ftsTable)
{
    /// <summary>The rows the last <c>INSERT</c>, <c>UPDATE</c> or <c>DELETE</c> of the connection changed.</summary>
    internal const string Changes = "SELECT changes();";

    /// <summary>
    /// What a step of the merge reports with: SQLite's <c>total_changes()</c>, read before and after <see cref="Merge"/> on the
    /// connection of the step. A step that merged something wrote into the shadow tables of FTS5, and the count moves by more than
    /// the one change of the <c>INSERT</c> itself; a step that found nothing left moves it by exactly that one. <c>changes()</c>
    /// says 1 after every step and is not the signal (<c>LinkedMergeStepTests</c>).
    /// </summary>
    internal const string TotalChanges = "SELECT total_changes();";

    /// <summary>The statements that create the index, in the order they have to run.</summary>
    internal abstract IReadOnlyList<string> Create { get; }

    /// <summary>The candidates of an input of three or more characters (ADR-0008): <c>(rowid, text)</c> in the order of the rowid.</summary>
    internal abstract string Candidate { get; }

    /// <summary>
    /// The same candidates as <see cref="Candidate"/> without their text: <c>(rowid)</c> alone, in the order of the rowid — for a
    /// query that uses no text of a candidate (the weight alone orders, and no correction asks for a word start; issue #344). The
    /// text of a hit then comes from <see cref="HitsWithText"/>. <see langword="null"/> for a source that has no such statement:
    /// one whose texts can change under the index checks every candidate against its text. A source that has one has
    /// <see cref="HitsWithText"/> too.
    /// </summary>
    internal virtual string? CandidateRows => null;

    /// <summary>The prefix path (ADR-0008) of an input of one character: see <see cref="Prefix2"/>.</summary>
    internal abstract string Prefix1 { get; }

    /// <summary>The prefix path (ADR-0008): <c>(rowid, text)</c> — <c>(rowid)</c> alone when <see cref="ContentSource.PrefixReadsText"/> is false — of the best entries whose text begins with one or two characters.</summary>
    internal abstract string Prefix2 { get; }

    /// <summary>
    /// Key and payload of the hits (ADR-0036): <c>(doc_id, key, payload …)</c> for the doc_ids <paramref name="parameters"/>,
    /// the payload being <paramref name="payloadColumns"/> in their order.
    /// </summary>
    internal abstract string Hits(string parameters, IReadOnlyList<string> payloadColumns);

    /// <summary>
    /// The statement of the hits when the candidates did not carry their text: the key, the payload columns and, <b>last</b>,
    /// the text.
    /// </summary>
    internal virtual string HitsWithText(string parameters, IReadOnlyList<string> payloadColumns) =>
        throw new NotSupportedException("The candidate statements of this source read the text of their candidates.");

    /// <summary>The number of entries.</summary>
    internal abstract string Count { get; }

    /// <summary>What the typo dictionary is built from: <c>(text, weight)</c> of every entry (ADR-0012).</summary>
    internal abstract string Texts { get; }

    /// <summary>Merges the segments of the search index into one (FTS5 <c>optimize</c>).</summary>
    internal string Optimize { get; } = $"INSERT INTO {ftsTable}({ftsTable}) VALUES ('optimize');";

    /// <summary>
    /// Stops FTS5 from merging segments while it is written (<c>automerge</c> 0). A sync turns it off while it loads and
    /// merges once at the end (ADR-0016).
    /// </summary>
    internal string AutomergeOff { get; } = $"INSERT INTO {ftsTable}({ftsTable}, rank) VALUES ('automerge', 0);";

    /// <summary>Lets FTS5 merge segments while it is written again, as eagerly as SQLite does by default (<c>automerge</c> 4).</summary>
    internal string AutomergeOn { get; } = $"INSERT INTO {ftsTable}({ftsTable}, rank) VALUES ('automerge', 4);";

    /// <summary>The integrity check of the search index (FTS5 <c>integrity-check</c>); an error is a finding.</summary>
    internal abstract string IntegrityCheck { get; }

    /// <summary>
    /// The first step of the incremental merge of a search index (issue #298): about <c>$pages</c> pages of FTS5's segments are merged.
    /// The number FTS5 gets is <b>negative</b>: FTS5 puts every segment on one level and into one merge, which <see cref="LevelMerge"/>
    /// goes on with until <b>one segment</b> is left, as <c>optimize</c> leaves it. A positive number alone stops when every level holds
    /// fewer than <c>usermerge</c> segments (FTS5's default is 4), and every segment that is left is one more look-up for every query. A
    /// negative number on every step can start the merge over when another writer commits a segment between two steps.
    /// </summary>
    /// <remarks>The statement has the parameter <c>$pages</c> (positive).</remarks>
    internal string Merge { get; } = MergeOf(ftsTable);

    /// <summary>
    /// Every later step of the merge (<c>'merge', N</c>): FTS5 goes on with the merge in progress — the one <see cref="Merge"/> began —
    /// and merges a level while it holds <c>usermerge</c> segments (2, <see cref="UserMerge"/>); a segment that another writer commits
    /// does not start it over (reviews of #315).
    /// </summary>
    /// <remarks>The statement has the parameter <c>$pages</c>.</remarks>
    internal string LevelMerge { get; } = LevelMergeOf(ftsTable);

    /// <summary>
    /// FTS5's <c>usermerge</c> to 2 (its default is 4): a positive merge step merges any level of two segments or more (issue #298, fourth
    /// review of #315). With 4, a level of two or three segments that another writer committed beside a merge in progress was taken
    /// before that merge, found too small, and the step said nothing was left with the merge unfinished. A setting of the search index,
    /// kept in its <c>_config</c> table; only FTS5's <c>'merge'</c> command reads it, and only the merges of LUI run that command — of a
    /// linked sync, and of an embedded index (ADR-0093).
    /// </summary>
    internal string UserMerge { get; } = UserMergeOf(ftsTable);

    /// <summary><see cref="Merge"/> for a search index by its name — for a test that merges a search index of its own.</summary>
    /// <param name="ftsTable">The (quoted) search index.</param>
    /// <returns>The statement.</returns>
    internal static string MergeOf(string ftsTable) => $"INSERT INTO {ftsTable}({ftsTable}, rank) VALUES ('merge', -$pages);";

    /// <summary><see cref="LevelMerge"/> for a search index by its name.</summary>
    /// <param name="ftsTable">The (quoted) search index.</param>
    /// <returns>The statement.</returns>
    internal static string LevelMergeOf(string ftsTable) => $"INSERT INTO {ftsTable}({ftsTable}, rank) VALUES ('merge', $pages);";

    /// <summary><see cref="UserMerge"/> for a search index by its name.</summary>
    /// <param name="ftsTable">The (quoted) search index.</param>
    /// <returns>The statement.</returns>
    internal static string UserMergeOf(string ftsTable) => $"INSERT INTO {ftsTable}({ftsTable}, rank) VALUES ('usermerge', 2);";
}
