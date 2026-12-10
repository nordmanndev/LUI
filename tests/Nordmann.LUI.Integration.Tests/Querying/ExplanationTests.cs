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
    public void A_correction_whose_search_finds_nothing_is_listed_with_no_candidates()
    {
        using var database = new TestDatabase();
        var recipes = Recipes(database);
        recipes.Upsert(5, "Zwetschgenkuchen", 100);
        recipes.WarmUpTypoDictionary();
        recipes.Remove(5);

        // the dictionary keeps a removed word until it is built anew (ADR-0012): its correction is searched and finds nothing
        var correction = recipes.Query("zwetchgenkuchen").Explain().Execute().Explanation!.Correction;

        correction.Outcome.ShouldBe(LuiCorrectionOutcome.NothingNear);
        correction.CorrectedTo.ShouldBeNull();
        correction.Distance.ShouldBeNull();
        correction.Variants.ShouldContain(variant => variant.Text == "zwetschgenkuchen" && variant.Distance == 1 && variant.Candidates == 0);
    }

    [Theory]
    [InlineData(LuiTypoDistance.OneError, "zitrnenkuchen", 1)]
    [InlineData(LuiTypoDistance.TwoErrors, "zitrnenkuchen", 1)]
    [InlineData(LuiTypoDistance.TwoErrors, "zitrnnkuchen", 2)]
    public void A_letter_left_out_of_a_long_word_counts_as_one_edit(LuiTypoDistance distance, string typed, int edits)
    {
        using var database = new TestDatabase();
        var recipes = Recipes(database, distance);
        recipes.Upsert(5, "Zitronenkuchen", 300);
        recipes.WarmUpTypoDictionary();

        // corrected by a shorter head (issue #381): its distance is counted all the same
        var correction = recipes.Query(typed).Explain().Execute().Explanation!.Correction;

        correction.Outcome.ShouldBe(LuiCorrectionOutcome.Corrected);
        correction.CorrectedTo.ShouldBe("zitronenkuchen");
        correction.Distance.ShouldBe(edits);
        correction.Variants[0].ShouldBe(new LuiCorrectionVariant { Text = "zitronenkuchen", Distance = edits, Candidates = 1 });
    }

    [Fact]
    public void A_correction_named_from_a_later_variant_has_the_distance_of_that_variant()
    {
        using var database = new TestDatabase();
        var recipes = Recipes(database, LuiTypoDistance.TwoErrors);
        recipes.Upsert(5, "Zitronenkuchen", 300);
        recipes.Upsert(6, "Zitronenkuhen", 1);
        recipes.WarmUpTypoDictionary();
        recipes.Remove(5);

        // the first variant finds nothing now (the dictionary keeps the removed word until it is built anew): the second is named
        var correction = recipes.Query("zitrnenkuchen").Explain().Execute().Explanation!.Correction;

        correction.Variants[0].ShouldBe(new LuiCorrectionVariant { Text = "zitronenkuchen", Distance = 1, Candidates = 0 });
        correction.CorrectedTo.ShouldBe("zitronenkuhen");
        correction.Distance.ShouldBe(2, "the distance of the variant the result names, not of the first");
    }

    [Fact]
    public void A_short_input_on_an_index_that_forgives_nothing_is_too_short()
    {
        using var database = new TestDatabase();
        var strict = Recipes(database, LuiTypoDistance.None, "strict");

        // the order of the questions: the length comes before the distance
        strict.Query("ap").Explain().Execute().Explanation!.Correction.Outcome.ShouldBe(LuiCorrectionOutcome.TooShort);
    }

    [Fact]
    public void A_query_without_explain_allocates_less_than_one_with_it()
    {
        using var database = new TestDatabase();
        var recipes = Recipes(database);

        // the explanation, its list and the distances are made only on request (ADR-0085): a query without it pays for none of them
        var plain = Allocated(() => recipes.Query("apflekuchen sahen").Execute());
        var explained = Allocated(() => recipes.Query("apflekuchen sahen").Explain().Execute());

        plain.ShouldBeLessThan(explained);
    }

    /// <summary>The least a query allocates over 30 runs after a warm-up — the least is free of the noise of the runtime.</summary>
    private static long Allocated(Action query)
    {
        for (var i = 0; i < 10; i++)
        {
            query();
        }

        var least = long.MaxValue;
        for (var i = 0; i < 30; i++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            query();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return least;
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
