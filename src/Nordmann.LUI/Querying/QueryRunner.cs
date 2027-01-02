using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Nordmann.LUI.Schema;
using Nordmann.LUI.Storage;
using Nordmann.LUI.Typos;

namespace Nordmann.LUI.Querying;

/// <summary>
/// Runs a query (ADR-0008, ADR-0008) as a pipeline: the candidates out of SQLite in the order of the
/// rowid (<see cref="CandidateReader"/>), the typo correction when it is wanted (<see cref="TypoCorrection"/>),
/// the ranking in memory (<see cref="Ranker"/>), key and payload of the hits in one more statement
/// (<see cref="HitReader"/>) — all in one snapshot. Where the content lives is the content
/// source's business, how the input is searched the kind's (ADR-0014).
/// </summary>
internal sealed class QueryRunner
{
    private readonly Database _database;
    private readonly ContentSource _source;
    private readonly ILuiSimilarity _defaultSimilarity;
    private readonly LuiTypoDistance _typoDefault;
    private readonly CandidateReader _candidates;
    private readonly TypoCorrection _correction;
    private readonly HitReader _hits;
    private readonly IConnectionGuard? _guard;

    internal QueryRunner(
        Database database,
        ContentSource source,
        PayloadReader payload,
        ILuiSimilarity defaultSimilarity,
        TypoDictionary typos,
        LuiTypoDistance typoDefault,
        IConnectionGuard? guard = null)
    {
        _database = database;
        _guard = guard;
        _source = source;
        _defaultSimilarity = defaultSimilarity;
        _typoDefault = typoDefault;
        _candidates = new CandidateReader(source);
        _correction = new TypoCorrection(typos, _candidates, source);
        _hits = new HitReader(source, payload);
    }

    /// <summary>How many errors a query of this instance forgives unless its options say otherwise.</summary>
    internal LuiTypoDistance TypoDistance => _typoDefault;

    internal RawResult Execute(string input, LuiQueryOptions options, HitSink hits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(options);

        var started = Stopwatch.GetTimestamp();
        using var scope = _database.Begin();

        var query = PreparedQuery.Create(input, _source.Normalization, _source.Rules);
        if (query.IsEmpty)
        {
            return Empty(input, options, started);
        }

        using var connection = _database.OpenReadConnection();

        // One snapshot for the candidates and for the hits. A deferred transaction pins the WAL snapshot
        // at its first read; without it a writer can commit between the two statements, and a freed
        // doc_id that is handed to a new entry would give a hit the text of the old one and the key and
        // payload of the new one (review B2).
        using var snapshot = connection.BeginTransaction(deferred: true);

        // the definition of the index is still the one in the file (ADR-0075): one statement, in the snapshot of the query
        _guard?.Check(connection, snapshot);
        var similarity = options.Similarity ?? _defaultSimilarity;

        // the buffers of the candidates are reused between the queries of a thread (issue #30); which candidates get a word
        // start is NeedsWordStarts' business (issue #174)
        var order = query.IsPrefixPath ? LuiRankingOrder.WeightOnly : options.Rank;
        var wordStarts = NeedsWordStarts(query, options, order);
        var candidates = _candidates.Read(connection, snapshot, query, options, variant: 0, wordStarts, cancellationToken, out var count, out var truncated);
        var original = candidates;
        Scored[]? ranked = null;

        try
        {
            var read = Stopwatch.GetTimestamp();
            var corrected = Correct(connection, snapshot, query, options, candidates, count, truncated, cancellationToken);
            candidates = corrected.Candidates; // the buffer that goes back in the end
            var corrections = corrected.Correction.Ran ? Stopwatch.GetTimestamp() : read;

            // A one- or two-character input carries no similarity worth ranking by: the
            // candidates all begin with it, and "the most popular first" is the answer (ADR-0028).
            ranked = Ranker.Rank(
                candidates, corrected.Count, corrected.Queries, order, options.PriorityMode, similarity, _source.Normalization, options.MaxResults, cancellationToken);
            var rankedAt = Stopwatch.GetTimestamp();

            _hits.Read(
                connection, snapshot, ranked, corrected.Queries, similarity, order,
                textFromHits: !_candidates.CarriesText(query, wordStarts),
                wordStartFromHits: !wordStarts && !_candidates.Verifies,
                query.Compact, hits);
            var done = Stopwatch.GetTimestamp();

            var correction = corrected.Correction;
            return Result(input, corrected.Count, corrected.Truncated, correction, Timings(options, started, read, corrections, rankedAt, done), Explain(options, correction));
        }
        finally
        {
            ReturnBuffers(original, candidates, ranked);
        }
    }

    /// <summary>
    /// Whether the candidates get their word start (issue #174). Three things use it: a ranking that sorts by it, a ranking that
    /// measures the similarity — it is measured <b>from the word start</b>, so every order but <see cref="LuiRankingOrder.WeightOnly"/>
    /// — and a typo correction, which asks whether any candidate has one. The weight alone needs none: the hits make it.
    /// </summary>
    private bool NeedsWordStarts(PreparedQuery query, LuiQueryOptions options, LuiRankingOrder order) =>
        order != LuiRankingOrder.WeightOnly
        || (!query.IsPrefixPath && CorrectionIsOn(options));

    /// <summary>
    /// Whether a query corrects a typo: the index forgives one, and the query did not switch it off (ADR-0054). A query cannot widen the
    /// distance — <c>TypoTolerance(true)</c> on an index of <see cref="LuiTypoDistance.None"/> is off: it has no dictionary, and never will,
    /// so it is not a dictionary that is "not ready" (issue #380).
    /// </summary>
    private bool CorrectionIsOn(LuiQueryOptions options) => _typoDefault != LuiTypoDistance.None && (options.TypoTolerance ?? true);

    /// <summary>
    /// Gives the buffers of the candidates back to the thread (issue #30).
    /// </summary>
    private static void ReturnBuffers(Scored[] original, Scored[] current, Scored[]? ranked)
    {
        ScoredBuffer.Return(original);
        if (!ReferenceEquals(current, original))
        {
            ScoredBuffer.Return(current);
        }

        if (ranked is not null)
        {
            ScoredBuffer.Return(ranked);
        }
    }

    /// <summary>
    /// The result of a query: what the query did; the hits went to the sink of the handle.
    /// </summary>
    private static RawResult Result(
        string input,
        int count,
        bool truncated,
        Correction correction,
        LuiTimings? timings,
        LuiExplanation? explanation) =>
        new()
        {
            Query = input,
            CandidatesConsidered = count,
            Truncated = truncated,
            CorrectedTo = correction.CorrectedTo,
            TypoDictionaryNotReady = correction.Outcome == LuiCorrectionOutcome.DictionaryNotReady,
            Timings = timings,
            Explanation = explanation,
        };

    /// <summary>The result of an input with nothing to search for: no candidate, and a correction that was too short to run.</summary>
    private static RawResult Empty(string input, LuiQueryOptions options, long started) =>
        new()
        {
            Query = input,
            Timings = Timings(options, started, started, started, started, started),
            Explanation = Explain(options, new Correction(LuiCorrectionOutcome.TooShort)),
        };

    /// <summary>What the correction of a query did (ADR-0085): the outcome, the correction the result names, its distance, and — only when the query explains itself — every correction that was searched.</summary>
    private readonly record struct Correction(
        LuiCorrectionOutcome Outcome, string? CorrectedTo = null, int Distance = 0, List<LuiCorrectionVariant>? Variants = null)
    {
        /// <summary>Whether the dictionary was asked.</summary>
        internal bool Ran => Outcome is LuiCorrectionOutcome.Corrected or LuiCorrectionOutcome.NothingNear;
    }

    /// <summary>
    /// What <see cref="Correct"/> gives back (issue #355): the candidates the ranking goes on with, and what the correction did.
    /// </summary>
    /// <param name="Candidates">The buffer of the candidates: the one that was read, or the union with those of the corrections.</param>
    /// <param name="Count">How many candidates the buffer holds.</param>
    /// <param name="Truncated">Whether the candidates were cut at their limit.</param>
    /// <param name="Queries">The inputs that were searched, the input of the caller first.</param>
    /// <param name="Correction">Whether the correction ran, and what it found.</param>
    private readonly record struct Corrected(
        Scored[] Candidates, int Count, bool Truncated, IReadOnlyList<string> Queries, Correction Correction);

    /// <summary>The explanation of a query, when it asked for one (ADR-0085); <see langword="null"/> otherwise — nothing is made.</summary>
    private static LuiExplanation? Explain(LuiQueryOptions options, in Correction correction) =>
        options.Explain
            ? new LuiExplanation
            {
                Correction = new LuiCorrectionExplanation
                {
                    Outcome = correction.Outcome,
                    CorrectedTo = correction.CorrectedTo,
                    Distance = correction.CorrectedTo is null ? null : correction.Distance,
                    Variants = correction.Variants is { } variants ? variants.AsReadOnly() : [],
                },
            }
            : null;

    /// <summary>
    /// The typo correction, when it is wanted (ADR-0012): the candidates of the corrections united with those of the input.
    /// While another build of the dictionary runs, or when the build fails, the query does not wait for it and does not
    /// fail: it answers with what the input found, and says so (ADR-0021).
    /// </summary>
    private Corrected Correct(
        SqliteConnection connection,
        SqliteTransaction snapshot,
        PreparedQuery query,
        LuiQueryOptions options,
        Scored[] candidates,
        int count,
        bool truncated,
        CancellationToken cancellationToken)
    {
        // the order of the reasons is the order of the questions: a short input never reaches the dictionary, whatever the index forgives
        var reason = query.IsPrefixPath ? LuiCorrectionOutcome.TooShort
            : !CorrectionIsOn(options) ? LuiCorrectionOutcome.SwitchedOff
            : !TypoCorrection.IsWanted(candidates, count) ? LuiCorrectionOutcome.FoundAtWordStart
            : !_correction.IsReady() ? LuiCorrectionOutcome.DictionaryNotReady
            : (LuiCorrectionOutcome?)null;
        if (reason is { } notRun)
        {
            return new Corrected(candidates, count, truncated, [query.Search], new Correction(notRun));
        }

        var explained = options.Explain ? new List<LuiCorrectionVariant>(TypoDictionary.MaxVariants) : null;
        var united = _correction.Apply(connection, snapshot, query, options, candidates, count, truncated, explained, cancellationToken);
        // a dictionary discarded between the question and the lookup (the index was created anew) gave no correction: it was not
        // ready, and the query says so rather than that nothing was near (review of #387)
        var outcome = united.CorrectedTo is not null ? LuiCorrectionOutcome.Corrected
            : united.Queries.Count == 1 && !_correction.IsReady() ? LuiCorrectionOutcome.DictionaryNotReady
            : LuiCorrectionOutcome.NothingNear;
        return new Corrected(
            united.Candidates,
            united.Count,
            united.Truncated,
            united.Queries,
            new Correction(outcome, united.CorrectedTo, united.Distance, explained));
    }

    private static LuiTimings? Timings(
        LuiQueryOptions options, long started, long read, long corrected, long ranked, long done) =>
        options.TrackTimings
            ? new LuiTimings
            {
                CandidateRead = Stopwatch.GetElapsedTime(started, read),
                Correction = Stopwatch.GetElapsedTime(read, corrected),
                Ranking = Stopwatch.GetElapsedTime(corrected, ranked),
                Payload = Stopwatch.GetElapsedTime(ranked, done),
                Total = Stopwatch.GetElapsedTime(started, done),
            }
            : null;
}
