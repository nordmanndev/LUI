using Nordmann.LUI.Normalization;
using Nordmann.LUI.Schema;
using Shouldly;

namespace Nordmann.LUI.Integration.Tests.Querying;

/// <summary>
/// A query that the weight alone orders, and that corrects no typo, uses no text of a candidate (issue #344): an embedded
/// index reads the search index alone for it — the rowid of a candidate is its rank — and the text of the hits with the hits.
/// The result is what the statement with the texts gives, field by field.
/// </summary>
public sealed class WeightOnlyCandidateTests
{
    private const int Rows = 90;

    /// <summary>
    /// The same query through the statement that reads the text of every candidate: the correction is on, so the candidates get
    /// their word start — and some have one, so nothing is corrected.
    /// </summary>
    private static LuiQueryOptions WithTexts(int candidates, LuiPriorityMode priorities) =>
        new() { Rank = LuiRankingOrder.WeightOnly, MaxResults = 20, Candidates = candidates, PriorityMode = priorities, TypoTolerance = true };

    private static LuiQueryOptions WithoutTexts(int candidates, LuiPriorityMode priorities) =>
        WithTexts(candidates, priorities) with { TypoTolerance = false };

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void A_query_by_the_weight_alone_answers_what_the_statement_with_the_texts_answers_field_by_field(bool multiWord, bool linked)
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var index = linked ? Linked(database, catalog, multiWord) : Embedded(catalog, multiWord);

        foreach (var priorities in new[] { LuiPriorityMode.First, LuiPriorityMode.CandidatesOnly })
        {
            // a budget that holds every candidate, and one that does not: the count and Truncated are fields of the result too
            foreach (var candidates in new[] { 500, 40 })
            {
                var expected = index.Search("kuchen", WithTexts(candidates, priorities));
                var result = index.Search("kuchen", WithoutTexts(candidates, priorities));
                var described = $"{(multiWord ? "multi-word" : "single-word")}, {(linked ? "linked" : "embedded")}, {priorities}, {candidates} candidates";

                expected.CorrectedTo.ShouldBeNull(described);
                result.Hits.Count.ShouldBe(20, described);
                result.Hits.ShouldBe(expected.Hits, described);
                result.CandidatesConsidered.ShouldBe(expected.CandidatesConsidered, described);
                result.CandidatesConsidered.ShouldBe(candidates == 500 ? 75 : 40, described);
                result.Truncated.ShouldBe(expected.Truncated, described);
                result.Truncated.ShouldBe(candidates == 40, described);
                result.CorrectedTo.ShouldBeNull(described);
                result.Query.ShouldBe(expected.Query, described);

                // and the hits are hits: the heaviest first within a priority, each with its own text, word start and similarity
                result.Hits.ShouldAllBe(hit => hit.Text.Contains("uchen", StringComparison.Ordinal) && hit.Similarity > 0 && hit.Similarity <= 1, described);
                result.Hits.Select(hit => hit.AtWordStart).Distinct().Count().ShouldBe(2, "some hits begin a word with the input, some do not: " + described);
                result.Hits.ShouldAllBe(hit => hit.AtWordStart == !hit.Text.StartsWith("Apfelkuchen", StringComparison.Ordinal), described);
                result.Hits.ShouldAllBe(hit => hit.Text == Text((int)hit.Key), "every hit has its own text: " + described);
                result.Hits.ShouldAllBe(hit => hit.Payload == $"slug-{hit.Key}", described);
                result.Hits.ShouldAllBe(hit => hit.Weight == (int)hit.Key * 3, described);
                if (priorities == LuiPriorityMode.First)
                {
                    // fifteen of the candidates have the high priority; with the budget of 40 the candidates are the best 40
                    result.Hits.Take(15).ShouldAllBe(hit => hit.Priority == LuiPriority.High, described);
                    result.Hits.Take(15).Select(hit => hit.Key).ShouldBe([80, 79, 70, 69, 60, 50, 49, 40, 39, 30, 20, 19, 10, 9, 0], described);
                    result.Hits.Skip(15).Select(hit => hit.Key).ShouldBe([88, 87, 86, 85, 84], described);
                }
                else if (candidates == 500)
                {
                    result.Hits.Select(hit => hit.Key).ShouldBe(Enumerable.Range(0, Rows).Reverse().Where(Matches).Take(20).Select(i => (long)i), described);
                }
            }
        }
    }

    [Fact]
    public void An_embedded_index_has_a_candidate_statement_without_the_text_and_a_linked_index_has_none()
    {
        foreach (var kind in new[] { LuiIndexKind.SingleWord, LuiIndexKind.MultiWord })
        {
            var embedded = new EmbeddedSource("words", new IndexDefinition(kind, EmbeddedSource.SourceName, "long", GermanTransliteration: true, TokenizerFold.Version));
            var sql = embedded.Statements.CandidateRows.ShouldNotBeNull();
            sql.ShouldNotContain("text", Case.Insensitive, "it reads the rowid and nothing else");
            sql.ShouldNotContain(embedded.ContentTable, Case.Insensitive, "and the search index alone: no row of the content table is looked up");
            sql.ShouldContain("ORDER BY rowid LIMIT $n", Case.Sensitive, "in the order of the rank, up to the budget");
            embedded.Statements.Candidate.ShouldContain("c.text", Case.Sensitive, "the statement of every other query is unchanged");
        }

        // a linked index checks every candidate against its text as it is now: it has no statement without it
        foreach (var keyType in new[] { "long", "string" })
        {
            LinkedSource.For(
                "items",
                new IndexDefinition(LuiIndexKind.SingleWord, LinkedSource.SourceName, keyType, GermanTransliteration: true, TokenizerFold.Version,
                    new LinkDefinition("item", "id", "name", "weight", Priority: null))).Statements.CandidateRows.ShouldBeNull();
        }
    }

    [Fact]
    public void The_candidate_statement_without_the_text_reads_the_search_index_in_the_order_of_the_rowid_and_sorts_nothing()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        Embedded(catalog, multiWord: false);
        var source = new EmbeddedSource("cakes", new IndexDefinition(LuiIndexKind.SingleWord, EmbeddedSource.SourceName, "long", GermanTransliteration: true, TokenizerFold.Version));
        using var connection = database.Connect();
        using var explain = connection.CreateCommand();
        explain.CommandText = "EXPLAIN QUERY PLAN " + source.Statements.CandidateRows;
        explain.Parameters.AddWithValue("$expr", "search_text : \"kuc\"");
        explain.Parameters.AddWithValue("$n", 21);
        var plan = new List<string>();
        using (var reader = explain.ExecuteReader())
        {
            while (reader.Read())
            {
                plan.Add(reader.GetString(3).Trim());
            }
        }

        plan.ShouldHaveSingleItem().ShouldStartWith("SCAN lui_cakes_fts VIRTUAL TABLE INDEX");
    }

    private static bool Matches(int i) => i % 6 != 5;

    /// <summary>
    /// The text of a row: the input at the start of the text, inside a word, at the start of a second word — and a row in six
    /// that does not match.
    /// </summary>
    private static string Text(int i) => (i % 6) switch
    {
        0 or 3 => $"Kuchen Nummer {i}",
        1 or 4 => $"Apfelkuchen {i}",
        2 => $"Obst Kuchen {i}",
        _ => $"Brot {i}",
    };

    private static bool High(int i) => i % 10 == 0 || i % 10 == 9;

    private static LuiIndex<long, string> Embedded(LuiCatalog catalog, bool multiWord)
    {
        var cakes = catalog.Create(new LuiIndexDefinition<long, string>("cakes", index => (multiWord ? index.MultiWord() : index.SingleWord()).TypoTolerance()));
        cakes.UpsertMany(
        [
            .. Enumerable.Range(0, Rows).Select(i =>
                new LuiEntry<long, string>(i, Text(i), $"slug-{i}") { Weight = i * 3, Priority = High(i) ? LuiPriority.High : LuiPriority.Normal }),
        ]);
        return cakes;
    }

    private static LuiIndex<long, string> Linked(TestDatabase database, LuiCatalog catalog, bool multiWord)
    {
        using (var connection = database.Connect())
        using (var command = connection.CreateCommand())
        {
            command.CommandText =
                "CREATE TABLE cake (id INTEGER PRIMARY KEY, name TEXT, weight INTEGER NOT NULL, priority INTEGER, slug TEXT);"
                + string.Concat(Enumerable.Range(0, Rows).Select(i =>
                    $"INSERT INTO cake(id, name, weight, priority, slug) VALUES ({i}, '{Text(i)}', {i * 3}, {(High(i) ? (int)LuiPriority.High : (int)LuiPriority.Normal)}, 'slug-{i}');"));
            command.ExecuteNonQuery();
        }

        var cakes = catalog.Create(new LuiLinkedIndexDefinition<long, string>(
            "cakes",
            index => (multiWord ? index.MultiWord() : index.SingleWord())
                .LinkTo("cake", "id", "name", weight: "weight", priority: "priority").WithPayload(["slug"], row => row.GetString("slug")).TypoTolerance()));
        cakes.Sync();
        return cakes;
    }
}
