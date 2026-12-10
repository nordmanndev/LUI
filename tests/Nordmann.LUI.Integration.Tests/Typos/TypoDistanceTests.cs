using Shouldly;
using static Nordmann.LUI.Integration.Tests.Linked.LinkedTable;

namespace Nordmann.LUI.Integration.Tests.Typos;

/// <summary>
/// The typo distance is an enumeration (ADR-0012): the dictionary of the word beginnings grows with every
/// additional error, so the distances are the ones that were measured and a caller cannot ask for a tenth. The distance
/// belongs to the <b>index</b>: it is part of the stored definition, an index that is opened again knows how its
/// dictionary was built, and a distance of <c>None</c> builds no dictionary at all.
/// </summary>
[Collection("Heap measurement")]
public sealed class TypoDistanceTests
{
    /// <summary>
    /// The heap a rebuild of an index that forgives nothing may grow: nothing. The dictionary of SymSpell takes at
    /// least its initial capacity of 65,536 entries — megabytes — so the bound is far below the smallest possible one.
    /// </summary>
    private const long HeapGrowthOfARebuildWithoutCorrection = 1_048_576;

    [Fact]
    public void The_distance_is_part_of_the_stored_definition()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Create(new LuiIndexDefinition<long>("words", index => index.SingleWord().TypoTolerance(LuiTypoDistance.TwoErrors)));

        var definition = database.Scalar<string>("SELECT definition FROM lui_meta WHERE index_name = 'words';");

        definition.ShouldContain("\"typoDistance\":\"TwoErrors\"");
    }

    [Fact]
    public void An_opened_index_keeps_its_distance_and_corrects_without_the_query_asking_for_it()
    {
        using var database = new TestDatabase();
        using (var catalog = database.Open())
        {
            var words = catalog.Create(new LuiIndexDefinition<long>("words", index => index.SingleWord().TypoTolerance(LuiTypoDistance.TwoErrors)));
            words.Upsert(1, "Kartoffel", 10);
        }

        // a new process, the same file, no definition: the distance can only come from the file
        using var reopened = database.Open();
        var info = reopened.Indexes().ShouldHaveSingleItem();
        info.TypoDistance.ShouldBe(LuiTypoDistance.TwoErrors);
        info.TypoDictionaryState.ShouldBe(LuiTypoDictionaryState.NotBuilt);

        // the application asks for the build, by name (ADR-0042): the dictionary is built with the distance of the file
        reopened.WarmUpTypoDictionaries();
        reopened.Indexes().ShouldHaveSingleItem().TypoDictionaryState.ShouldBe(LuiTypoDictionaryState.Current);

        // the query does not ask for a correction either: the index forgives two errors, so it corrects them
        var index = reopened.Index(new LuiIndexDefinition<long>("words", index => index.SingleWord().TypoTolerance(LuiTypoDistance.TwoErrors)));
        var result = index.Search("krttoffel");

        result.CorrectedTo.ShouldBe("kartoffel");
        result.Hits.ShouldHaveSingleItem().Key.ShouldBe(1);
    }

    [Fact]
    public void An_index_opened_through_its_definition_keeps_its_distance_and_corrects_without_the_query_asking_for_it()
    {
        var definition = new LuiIndexDefinition<long>("words", index => index.SingleWord().TypoTolerance(LuiTypoDistance.TwoErrors));
        using var database = new TestDatabase();
        using (var catalog = database.Open())
        {
            catalog.Create(definition).Upsert(1, "Kartoffel", 10);
        }

        // a new process, the same file: the typed way in takes the distance of the stored definition, too
        using var reopened = database.Open();
        var index = reopened.Index(new LuiIndexDefinition<long>("words", index => index.SingleWord().TypoTolerance(LuiTypoDistance.TwoErrors)));

        index.TypoDistance.ShouldBe(LuiTypoDistance.TwoErrors);
        index.WarmUpTypoDictionary();
        var result = index.Search("krttoffel");

        result.CorrectedTo.ShouldBe("kartoffel");
        result.Hits.ShouldHaveSingleItem().Key.ShouldBe(1);
    }

    [Fact]
    public void An_index_that_forgives_nothing_builds_no_dictionary()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var words = catalog.Create(new LuiIndexDefinition<long>("words", index => index.SingleWord().TypoTolerance(LuiTypoDistance.None)));
        words.Upsert(1, "Kartoffel", 10);

        // the application asks for the build — and an index that forgives nothing has none to build
        words.WarmUpTypoDictionary();

        words.TypoDictionaryState.ShouldBe(LuiTypoDictionaryState.NotBuilt, "the memory of a dictionary would buy no correction");
        words.Search("krttoffel").CorrectedTo.ShouldBeNull();
        words.Search("krttoffel").Hits.ShouldBeEmpty();
    }

    [Fact]
    public void A_rebuild_of_an_index_that_forgives_nothing_builds_no_dictionary()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var words = catalog.Create(new LuiIndexDefinition<long>("words", index => index.SingleWord().TypoTolerance(LuiTypoDistance.None)));
        words.Upsert(1, "Kartoffel", 10);

        GC.Collect();
        var before = GC.GetTotalMemory(forceFullCollection: true);

        // the rebuild is asked for explicitly — and an index that forgives nothing has no dictionary to build
        words.RebuildTypoDictionary();

        GC.Collect();
        var after = GC.GetTotalMemory(forceFullCollection: true);

        words.TypoDictionaryState.ShouldBe(LuiTypoDictionaryState.NotBuilt, "the memory of a dictionary would buy no correction");
        (after - before).ShouldBeLessThan(
            HeapGrowthOfARebuildWithoutCorrection,
            $"a rebuild that forgives nothing takes no memory, and the dictionary of the whole list is 194 MB ({(after - before) / 1_048_576.0:F1} MB)");
    }

    [Fact]
    public void A_sync_of_an_index_that_forgives_nothing_builds_no_dictionary()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "Kartoffel", 10));
        using var catalog = database.Open();
        var tags = catalog.Create(new LuiLinkedIndexDefinition<long>("tags", index => index.SingleWord().LinkTo("tag", "id", "name", weight: "usage_count").TypoTolerance(LuiTypoDistance.None)));

        // the rebuild is asked for explicitly — and an index that forgives nothing has no dictionary to build
        tags.RebuildTypoDictionary();
        tags.TypoDictionaryState.ShouldBe(LuiTypoDictionaryState.NotBuilt);

        // the sync of a linked index builds the dictionary anew (ADR-0025) — and there is none to build
        tags.Sync();
        tags.TypoDictionaryState.ShouldBe(LuiTypoDictionaryState.NotBuilt);

        // the sync did its work all the same
        tags.Count().ShouldBe(1);
    }

    [Fact]
    public void A_query_cannot_widen_the_distance_of_its_index()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();

        var none = catalog.Create(new LuiIndexDefinition<long>("none", index => index.SingleWord().TypoTolerance(LuiTypoDistance.None)));
        var one = catalog.Create(new LuiIndexDefinition<long>("one", index => index.SingleWord().TypoTolerance(LuiTypoDistance.OneError)));
        none.Upsert(1, "Kartoffel", 10);
        one.Upsert(1, "Kartoffel", 10);

        // the application asks for the build (ADR-0042): a query never does
        none.WarmUpTypoDictionary();
        one.WarmUpTypoDictionary();

        // a query that asks for the correction of an index that forgives nothing is no error — the distance of the index is
        // the ceiling of the query. It is not told that a dictionary is not ready: there is none, and there never will be
        // (issue #380); the explanation says that the correction is off
        var asked = none.Query("kartofel").TypoTolerance(true).Explain().Execute();
        asked.CorrectedTo.ShouldBeNull("a distance of None forgives nothing, and a query cannot widen it");
        asked.TypoDictionaryNotReady.ShouldBeFalse();
        asked.Explanation!.Correction.Outcome.ShouldBe(LuiCorrectionOutcome.SwitchedOff);
        asked.Hits.ShouldBeEmpty();

        // a query may switch the correction off
        var off = one.Query("kartofel").TypoTolerance(false).Execute();
        off.CorrectedTo.ShouldBeNull();
        off.Hits.ShouldBeEmpty();

        // and it may ask for nothing: the distance of the index answers
        var on = one.Query("kartofel").Execute();
        on.CorrectedTo.ShouldBe("kartoffel");
        on.Hits.ShouldHaveSingleItem().Key.ShouldBe(1);
    }

    [Fact]
    public void A_typo_of_two_errors_is_corrected_by_the_index_that_forgives_two_and_by_no_other()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();

        var two = catalog.Create(new LuiIndexDefinition<long>("two", index => index.SingleWord().TypoTolerance(LuiTypoDistance.TwoErrors)));
        var one = catalog.Create(new LuiIndexDefinition<long>("one", index => index.SingleWord().TypoTolerance(LuiTypoDistance.OneError)));
        two.Upsert(1, "Kartoffel", 10);
        one.Upsert(1, "Kartoffel", 10);

        // the application asks for the build (ADR-0042): a query never does
        two.WarmUpTypoDictionary();
        one.WarmUpTypoDictionary();

        // "krttoffel" is two letters away from "kartoffel" — and one error is not two
        var corrected = two.Search("krttoffel");
        corrected.CorrectedTo.ShouldBe("kartoffel");
        corrected.Hits.ShouldHaveSingleItem().Key.ShouldBe(1);

        var refused = one.Search("krttoffel");
        refused.CorrectedTo.ShouldBeNull("one error is not two");
        refused.Hits.ShouldBeEmpty();
    }

    [Fact]
    public void An_index_that_exists_with_another_distance_is_a_mismatch()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Create(new LuiIndexDefinition<long>("words", index => index.SingleWord().TypoTolerance(LuiTypoDistance.OneError)));

        // the distance is part of the definition: an index that is created again with another one is another index
        Should.Throw<LuiDefinitionMismatchException>(
            () => catalog.Create(new LuiIndexDefinition<long>("words", index => index.SingleWord().TypoTolerance(LuiTypoDistance.TwoErrors))));

        Should.NotThrow(() => catalog.Create(new LuiIndexDefinition<long>("words", index => index.SingleWord().TypoTolerance(LuiTypoDistance.OneError))));
    }
}
