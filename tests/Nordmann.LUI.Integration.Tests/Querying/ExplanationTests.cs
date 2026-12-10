using Shouldly;

namespace Nordmann.LUI.Integration.Tests.Querying;

/// <summary>
/// A query explains itself on request (ADR-0085, issue #380): what the typo correction did — whether it ran, why not, what it
/// searched and how far each correction is. Without <c>Explain</c> the result carries no explanation.
/// </summary>
public sealed class ExplanationTests
{
    [Fact]
    public void Without_explain_the_result_has_no_explanation()
    {
        using var database = new TestDatabase();
        var recipes = Recipes(database);

        recipes.Query("apflekuchen").Execute().Explanation.ShouldBeNull();
        recipes.Query("apflekuchen").Explain(false).Execute().Explanation.ShouldBeNull();
        recipes.Search("apflekuchen").Explanation.ShouldBeNull();
    }

    [Fact]
    public void A_corrected_query_names_its_correction_its_distance_and_what_it_searched()
    {
        using var database = new TestDatabase();
        var recipes = Recipes(database);

        var result = recipes.Query("apflekuchen").Explain().Execute();
        var correction = result.Explanation.ShouldNotBeNull().Correction;

        correction.Outcome.ShouldBe(LuiCorrectionOutcome.Corrected);
        correction.CorrectedTo.ShouldBe("apfelkuchen");
        correction.CorrectedTo.ShouldBe(result.CorrectedTo, "the explanation names the correction of the result");
        correction.Distance.ShouldBe(1, "two letters swapped are one edit");
        correction.Variants.ShouldNotBeEmpty();
        correction.Variants.Count.ShouldBeLessThanOrEqualTo(3);
        correction.Variants[0].ShouldBe(new LuiCorrectionVariant { Text = "apfelkuchen", Distance = 1, Candidates = correction.Variants[0].Candidates });
        correction.Variants[0].Candidates.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void The_distance_of_a_query_of_several_words_is_the_sum_of_its_words()
    {
        using var database = new TestDatabase();
        var recipes = Recipes(database, LuiTypoDistance.TwoErrors);

        var correction = recipes.Query("apflekuchen sahen").Explain().Execute().Explanation!.Correction;

        correction.Outcome.ShouldBe(LuiCorrectionOutcome.Corrected);
        correction.CorrectedTo.ShouldBe("apfelkuchen sahne");
        correction.Distance.ShouldBe(2, "one edit in each of the two words");
    }

    [Fact]
    public void An_input_with_a_candidate_at_a_word_start_is_not_corrected_and_says_so()
    {
        using var database = new TestDatabase();
        var recipes = Recipes(database);

        var result = recipes.Query("apfelkuch").Explain().Execute();

        result.CorrectedTo.ShouldBeNull();
        result.TypoDictionaryNotReady.ShouldBeFalse();
        result.Explanation!.Correction.ShouldSatisfyAllConditions(
            correction => correction.Outcome.ShouldBe(LuiCorrectionOutcome.FoundAtWordStart),
            correction => correction.CorrectedTo.ShouldBeNull(),
            correction => correction.Distance.ShouldBeNull(),
            correction => correction.Variants.ShouldBeEmpty());
    }

    [Theory]
    [InlineData("ap")]
    [InlineData("")]
    public void An_input_of_fewer_than_three_letters_is_too_short(string typed)
    {
        using var database = new TestDatabase();
        var recipes = Recipes(database);

        recipes.Query(typed).Explain().Execute().Explanation!.Correction.Outcome.ShouldBe(LuiCorrectionOutcome.TooShort);
    }

    [Fact]
    public void A_query_that_switches_the_correction_off_and_an_index_that_forgives_nothing_say_so()
    {
        using var database = new TestDatabase();
        var recipes = Recipes(database);
        var strict = Recipes(database, LuiTypoDistance.None, "strict");

        recipes.Query("apflekuchen").TypoTolerance(false).Explain().Execute().Explanation!.Correction.Outcome
            .ShouldBe(LuiCorrectionOutcome.SwitchedOff);
        strict.Query("apflekuchen").Explain().Execute().Explanation!.Correction.Outcome.ShouldBe(LuiCorrectionOutcome.SwitchedOff);
        strict.Query("apflekuchen").TypoTolerance().Explain().Execute().Explanation!.Correction.Outcome
            .ShouldBe(LuiCorrectionOutcome.SwitchedOff, "a query cannot widen the distance of the index");
        strict.Query("apflekuchen").TypoTolerance().Execute().TypoDictionaryNotReady
            .ShouldBeFalse("an index that forgives nothing has no dictionary to wait for");
    }

    [Fact]
    public void A_dictionary_that_is_not_built_says_so_twice()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var recipes = catalog.Create(new LuiIndexDefinition<long>("recipes", index => index.MultiWord().TypoTolerance()));
        recipes.Upsert(1, "Apfelkuchen", 900);

        var result = recipes.Query("apflekuchen").Explain().Execute();

        result.TypoDictionaryNotReady.ShouldBeTrue();
        result.Explanation!.Correction.Outcome.ShouldBe(LuiCorrectionOutcome.DictionaryNotReady);
        result.Explanation.Correction.Variants.ShouldBeEmpty();
    }

    [Fact]
    public void A_correction_that_finds_nothing_near_says_so()
    {
        using var database = new TestDatabase();
        var recipes = Recipes(database);

        var result = recipes.Query("zzzqqqxxx").Explain().Execute();

        result.CorrectedTo.ShouldBeNull();
        result.Explanation!.Correction.ShouldSatisfyAllConditions(
            correction => correction.Outcome.ShouldBe(LuiCorrectionOutcome.NothingNear),
            correction => correction.Distance.ShouldBeNull(),
            correction => correction.Variants.ShouldBeEmpty());
    }

    [Fact]
    public void The_handle_with_a_payload_and_the_options_explain_too()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var tags = catalog.Create(new LuiIndexDefinition<long, string>("tags", index => index.SingleWord().TypoTolerance()));
        tags.Upsert(new LuiEntry<long, string>(1, "vegetarisch", "green"));
        tags.WarmUpTypoDictionary();

        var result = tags.Search("vegetraisch", new LuiQueryOptions { Explain = true });

        result.CorrectedTo.ShouldBe("vegetarisch");
        result.Explanation!.Correction.Outcome.ShouldBe(LuiCorrectionOutcome.Corrected);
        result.Explanation.Correction.Distance.ShouldBe(1);
        tags.Query("vegetraisch").Explain().Execute().Explanation!.Correction.CorrectedTo.ShouldBe("vegetarisch");
    }

    private static LuiEmbeddedIndex<long> Recipes(TestDatabase database, LuiTypoDistance distance = LuiTypoDistance.OneError, string name = "recipes")
    {
        var catalog = database.Open();
        var recipes = catalog.Create(new LuiIndexDefinition<long>(name, index => index.MultiWord().TypoTolerance(distance)));
        recipes.Upsert(1, "Apfelkuchen", 900);
        recipes.Upsert(2, "Gedeckter Apfelkuchen", 800);
        recipes.Upsert(3, "Apfelkuchen mit Sahne", 400);
        recipes.Upsert(4, "Bratapfelkuchen", 9_000);

        // the application asks for the build (ADR-0042): a query never does
        recipes.WarmUpTypoDictionary();
        return recipes;
    }
}
