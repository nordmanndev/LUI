using Nordmann.LUI.Indexes;
using Nordmann.LUI.Normalization;
using Nordmann.LUI.Querying;
using Nordmann.LUI.Schema;

namespace Nordmann.LUI;

/// <summary>
/// Describes an index over a table of the application (<c>Linked</c>, ADR-0014, ADR-0015, ADR-0015, ADR-0015). It is
/// loosely coupled: the catalog creates LUI's own tables and only reads the application's table — no column, no index,
/// no trigger is added to it. Every method is optional and returns a builder, and the builder only <b>describes</b>
/// (ADR-0073): it holds no catalog and no name.
/// <para>
/// What the index keeps (ADR-0035): <b>no copy of the row</b>. The search index holds the normalised text of the
/// table's text column; LUI's own table holds the weight and the priority, packed into the order of the candidates, and
/// the first letters. The text and the payload of a hit are read from the table when the hit is read: a change of a
/// payload column is visible at once, and so is a new text of a row that is still found. A new text becomes
/// <i>searchable</i>, and a new weight or priority takes its place in the order and in the hit, after <c>Refresh</c>,
/// <c>Sync</c> or the triggers.
/// </para>
/// <para>
/// The builder is the parameter of <see cref="LuiLinkedIndexDefinition{TKey}"/>: it is the description of an index, not the way into it.
/// </para>
/// </summary>
public sealed class LuiLinkedIndexBuilder
{
    private readonly LuiIndexKind _kind;
    private readonly LinkDefinition _link;
    private IndexOptions _options;

    internal LuiLinkedIndexBuilder(LuiIndexKind kind, LinkDefinition link, IndexOptions options)
    {
        _options = options;
        _kind = kind;
        _link = link;
    }

    /// <summary>The options made so far — what <c>LinkTo</c> passes on.</summary>
    internal IndexOptions Options => _options;

    /// <summary>
    /// Reads a payload from columns of the application's table, for the hits only: the columns are selected with them,
    /// and <paramref name="map"/> builds the payload from the row. The map is code of the application — never stored, never
    /// compared — and stays typed end to end (ADR-0073): the result is a <see cref="LuiLinkedIndexBuilder{TPayload}"/>, and
    /// only a <see cref="LuiLinkedIndexDefinition{TKey, TPayload}"/> with the same <typeparamref name="TPayload"/> accepts it.
    /// A <see cref="LuiLinkedIndexDefinition{TKey}"/> (no payload) does not compile with it. The options before this call
    /// are kept; the typed builder has the same option methods, so the order of the calls is free.
    /// </summary>
    /// <typeparam name="TPayload">What the map builds.</typeparam>
    /// <param name="columns">The columns the payload is built from.</param>
    /// <param name="map">Builds the payload from the row; it sees only <paramref name="columns"/>.</param>
    /// <returns>The builder with the payload; it does not derive from this one.</returns>
    /// <exception cref="ArgumentException">A column is named twice, or is not a valid name.</exception>
    public LuiLinkedIndexBuilder<TPayload> WithPayload<TPayload>(IReadOnlyList<string> columns, Func<LuiPayloadRow, TPayload> map)
        where TPayload : notnull
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentOutOfRangeException.ThrowIfZero(columns.Count, nameof(columns));
        if (columns.Distinct(StringComparer.OrdinalIgnoreCase).Count() != columns.Count)
        {
            // the row would see one of two equal names only (review of pull request 16, N7)
            throw new ArgumentException("A payload column is named twice.", nameof(columns));
        }

        var validated = columns.Select(column => Identifier.ValidateApplicationName(column, nameof(columns))).ToArray();
        return new LuiLinkedIndexBuilder<TPayload>(_kind, _link, _options, validated, map);
    }

    /// <summary>
    /// The default similarity measure of the queries of this index — a property of <b>this instance</b>, as for an
    /// embedded index.
    /// </summary>
    /// <param name="similarity">The measure.</param>
    /// <returns>The builder.</returns>
    public LuiLinkedIndexBuilder Similarity(ILuiSimilarity similarity)
    {
        ArgumentNullException.ThrowIfNull(similarity);
        _options = _options with { Similarity = similarity };
        return this;
    }

    /// <summary>Turns the German transliteration on or off (ADR-0005); part of the definition.</summary>
    /// <param name="enabled">Whether the transliteration is applied.</param>
    /// <returns>The builder.</returns>
    public LuiLinkedIndexBuilder GermanTransliteration(bool enabled)
    {
        _options = _options with { GermanTransliteration = enabled };
        return this;
    }

    /// <summary>
    /// Typo tolerance (ADR-0012), as for an embedded index. The dictionary learns the words of <c>Refresh</c> and <c>Sync</c>;
    /// a write to the table that LUI is not told of — without a refresh and without the triggers — reaches it with
    /// <c>RebuildTypoDictionary()</c>.
    /// </summary>
    /// <param name="distance">How many errors are forgiven; <see cref="LuiTypoDistance.None"/> corrects nothing.</param>
    /// <returns>The builder.</returns>
    public LuiLinkedIndexBuilder TypoTolerance(LuiTypoDistance distance = LuiTypoDistance.OneError)
    {
        _options = _options with { TypoDistance = distance };
        return this;
    }

    /// <summary>
    /// How far into a word a typo is corrected (ADR-0095), beside the distance of <c>TypoTolerance</c>: the dictionary holds the
    /// beginnings of every word up to the reach, so an error behind it is not corrected — and a longer reach costs memory and
    /// time for the build (<c>docs/typo-dictionary.md</c> has the numbers of each step). Without this call the reach is ten
    /// letters. The reach is part of the stored definition, as the distance is: an index that exists is not created again with
    /// another one. An index that corrects nothing (<see cref="LuiTypoDistance.None"/>) has no dictionary, and its reach means
    /// nothing: it is not stored, and the index reads ten letters.
    /// </summary>
    /// <param name="reach">Ten, twelve or fifteen letters.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="reach"/> is none of the steps.</exception>
    public LuiLinkedIndexBuilder TypoReach(LuiTypoReach reach)
    {
        if (reach is not (LuiTypoReach.TenLetters or LuiTypoReach.TwelveLetters or LuiTypoReach.FifteenLetters))
        {
            throw new ArgumentOutOfRangeException(nameof(reach), reach, "The reach of the typo tolerance is ten, twelve or fifteen letters.");
        }

        _options = _options with { TypoReach = reach };
        return this;
    }

    /// <summary>What the chain described so far — what the catalog creates from.</summary>
    /// <returns>The description.</returns>
    internal IndexDescription Describe() =>
        new(
            LuiIndexSource.Linked,
            _kind,
            _options,
            _link);
}
