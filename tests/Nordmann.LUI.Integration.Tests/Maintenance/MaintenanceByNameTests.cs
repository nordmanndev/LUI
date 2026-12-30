using Nordmann.LUI.Integration.Tests.Embedded;
using Shouldly;
using static Nordmann.LUI.Integration.Tests.Linked.LinkedTable;

namespace Nordmann.LUI.Integration.Tests.Maintenance;

/// <summary>
/// Maintenance by name (ADR-0076, issue #273): a tool, an admin endpoint or a health check inspects and maintains every index of a
/// catalog <b>without its definitions and without a payload type</b> — <c>Indexes()</c>, <c>Count(name)</c>, <c>Check(name)</c>,
/// <c>Optimize(name)</c>, <c>Rebuild(name)</c>. They open the internal runtime from the stored definition, return no handle, read no
/// payload and call no map, and they meet the same guards as a typed handle: the check of the schema counter and the work are one
/// step, an index that is gone is a <see cref="LuiIndexNotFoundException"/> that names it, and a name that is not known reloads the
/// definitions once and is remembered as missing until the schema counter changes.
/// </summary>
public sealed class MaintenanceByNameTests
{
    private const string Corrupt = "X'7B226F6C64223A317D'";

    private static readonly LuiIndexDefinition<long> Recipes = new("recipes", index => index.SingleWord());

    private static readonly LuiIndexDefinition<long> RecipesOfWords = new("recipes", index => index.MultiWord());

    private static readonly LuiIndexDefinition<string, Chip> Chips = new("chips", index => index.MultiWord().TypoTolerance(LuiTypoDistance.TwoErrors));

    private static readonly LuiLinkedIndexDefinition<int> LinkedTags =
        new("linked_tags", index => index.SingleWord().LinkTo("tag", "id", "name", weight: "usage_count"));

    private static readonly LuiLinkedIndexDefinition<long, string> Slugs =
        new("slugs", index => index.SingleWord().LinkTo("tag", "id", "name").WithPayload(["slug"], row => row.GetString("slug")));

    private static readonly string[] AllNames = ["recipes", "chips", "linked_tags", "slugs"];

    private static LuiCatalogOptions Lines(LinesChipSerializer serializer) => new() { Payloads = new LuiPayloadRegistry().Use(serializer) };

    /// <summary>The four kinds of index in one file — embedded and linked, with and without a payload type — written by a catalog that knows their definitions.</summary>
    private static void WriteAllKinds(TestDatabase database)
    {
        Run(database, Table);
        Insert(database, (1, "vegan", 5), (2, "veganer", 4), (3, "vegetarisch", 3));
        Run(database, "UPDATE tag SET slug = name;");
        using var catalog = database.Open(Lines(new LinesChipSerializer()));
        var recipes = catalog.Create(Recipes);
        recipes.Upsert(1, "kuchen");
        recipes.Upsert(2, "torte");
        var chips = catalog.Create(Chips);
        chips.Upsert("alpha", "vegan", new Chip("one"));
        chips.Upsert("beta", "veganer", new Chip("two"));
        chips.Upsert("gamma", "vegetarisch", new Chip("three"));
        _ = catalog.Create(LinkedTags).Sync();
        _ = catalog.Create(Slugs).Sync();
    }

    private static string StoredPayloadType(TestDatabase database) =>
        database.Scalar<string>("SELECT json_extract(definition, '$.payloadTypeName') FROM lui_meta WHERE index_name = 'chips';");

    // ---- every kind, no definition in the calling code ------------------------------------------------------------

    [Theory]
    [InlineData("recipes", LuiIndexSource.Embedded, 2)]
    [InlineData("chips", LuiIndexSource.Embedded, 3)]
    [InlineData("linked_tags", LuiIndexSource.Linked, 3)]
    [InlineData("slugs", LuiIndexSource.Linked, 3)]
    public void Indexes_Count_Check_Optimize_work_for_every_kind(string name, LuiIndexSource source, long count)
    {
        using var database = new TestDatabase();
        WriteAllKinds(database);

        // a catalog that knows no definition, no payload type and no serializer: what a tool or an admin endpoint has
        using var tool = LuiCatalog.Open(database.FilePath);

        var info = tool.Indexes().Single(index => string.Equals(index.Name, name, StringComparison.Ordinal));
        info.Source.ShouldBe(source);
        tool.Count(name).ShouldBe(count);
        var report = tool.Check(name);
        report.IsHealthy.ShouldBeTrue(string.Join("; ", report.Problems));
        Should.NotThrow(() => tool.Optimize(name));
        tool.Count(name).ShouldBe(count, "optimizing changes no entry");
        tool.Check(name).IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void Indexes_describes_every_index_by_what_is_stored()
    {
        using var database = new TestDatabase();
        WriteAllKinds(database);
        using var tool = LuiCatalog.Open(database.FilePath);

        var indexes = tool.Indexes();

        indexes.Select(index => index.Name).ShouldBe(["chips", "linked_tags", "recipes", "slugs"], "in the order of the names");
        indexes.ShouldBe(
            [
                new LuiIndexInfo
                {
                    Name = "chips",
                    Source = LuiIndexSource.Embedded,
                    Kind = LuiIndexKind.MultiWord,
                    PayloadType = StoredPayloadType(database),
                    PayloadFormat = "lines-v1",
                    KeyType = LuiKeyType.String,
                    TypoDistance = LuiTypoDistance.TwoErrors,
                    TypoDictionaryState = LuiTypoDictionaryState.NotBuilt,
                    NeedsInitialization = LuiInitializationNeeds.TypoDictionary,
                },
                new LuiIndexInfo
                {
                    Name = "linked_tags",
                    Source = LuiIndexSource.Linked,
                    Kind = LuiIndexKind.SingleWord,
                    PayloadType = null,
                    PayloadFormat = null,
                    KeyType = LuiKeyType.Int,
                    TypoDistance = LuiTypoDistance.None,
                    TypoDictionaryState = LuiTypoDictionaryState.NotBuilt,
                    NeedsInitialization = LuiInitializationNeeds.Triggers,
                },
                new LuiIndexInfo
                {
                    Name = "recipes",
                    Source = LuiIndexSource.Embedded,
                    Kind = LuiIndexKind.SingleWord,
                    PayloadType = null,
                    PayloadFormat = null,
                    KeyType = LuiKeyType.Long,
                    TypoDistance = LuiTypoDistance.None,
                    TypoDictionaryState = LuiTypoDictionaryState.NotBuilt,
                    NeedsInitialization = LuiInitializationNeeds.None,
                },
                new LuiIndexInfo
                {
                    Name = "slugs",
                    Source = LuiIndexSource.Linked,
                    Kind = LuiIndexKind.SingleWord,
                    PayloadType = null,
                    PayloadFormat = null,
                    KeyType = LuiKeyType.Long,
                    TypoDistance = LuiTypoDistance.None,
                    TypoDictionaryState = LuiTypoDictionaryState.NotBuilt,
                    NeedsInitialization = LuiInitializationNeeds.Triggers,
                },
            ]);
        StoredPayloadType(database).ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public void An_empty_catalog_has_no_index()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();

        catalog.Indexes().ShouldBeEmpty();
    }

    [Fact]
    public void The_typo_dictionary_state_is_read_when_Indexes_is_called()
    {
        using var database = new TestDatabase();
        WriteAllKinds(database);
        using var tool = LuiCatalog.Open(database.FilePath);
        tool.Indexes().ShouldAllBe(index => index.TypoDictionaryState == LuiTypoDictionaryState.NotBuilt);

        tool.WarmUpTypoDictionaries(["chips"]);

        var states = tool.Indexes().ToDictionary(index => index.Name, index => index.TypoDictionaryState, StringComparer.Ordinal);
        states["chips"].ShouldBe(LuiTypoDictionaryState.Current, "the state of the dictionary of this catalog, at the call");
        states["recipes"].ShouldBe(LuiTypoDictionaryState.NotBuilt);
    }

    // issue #351: the warm-up of all goes index by index — it does not read every definition first, as the one of a list of names does
    [Fact]
    public void The_warm_up_of_all_builds_the_indexes_before_one_that_cannot_be_read()
    {
        using var database = new TestDatabase();
        using (var first = database.Open())
        {
            first.Create(new LuiIndexDefinition<long>("apples", index => index.SingleWord().TypoTolerance())).Upsert(1, "boskoop");
            first.Create(new LuiIndexDefinition<long>("pears", index => index.SingleWord().TypoTolerance().TypoReach(LuiTypoReach.TwelveLetters))).Upsert(1, "williams");
        }

        Run(database, "UPDATE lui_meta SET definition = replace(definition, '\"TwelveLetters\"', '13') WHERE index_name = 'pears';");
        using var catalog = database.Open();

        Should.Throw<LuiDefinitionMismatchException>(() => catalog.WarmUpTypoDictionaries());

        catalog.TypoDictionaries.IsBuilt("apples").ShouldBeTrue("the dictionary of 'apples' was built before 'pears' was read");
        Should.Throw<OperationCanceledException>(() => catalog.WarmUpTypoDictionaries(new CancellationToken(canceled: true)), "the cancellation is seen before the first index is read");
    }

    [Fact]
    public void The_dictionary_of_another_definition_is_not_the_dictionary_of_the_stored_one()
    {
        using var database = new TestDatabase();
        using var first = database.Open();
        using var second = database.Open();
        first.Create(new LuiIndexDefinition<long>("corrected", index => index.SingleWord().TypoTolerance())).Upsert(1, "kuchen");
        second.WarmUpTypoDictionaries(["corrected"]);
        second.Indexes().Single().TypoDictionaryState.ShouldBe(LuiTypoDictionaryState.Current);

        // another process: the same name, another definition — the dictionary of this catalog was built from the texts and the rules of the old one
        first.DropIndex("corrected");
        first.Create(new LuiIndexDefinition<long>("corrected", index => index.MultiWord().TypoTolerance())).Upsert(1, "torte");

        var info = second.Indexes().Single();
        info.Kind.ShouldBe(LuiIndexKind.MultiWord);
        info.TypoDictionaryState.ShouldBe(LuiTypoDictionaryState.NotBuilt, "the dictionary that was built is of the definition that is gone");
    }

    // ---- no SQL for the definition fields; no payload, no map ------------------------------------------------------

    [Fact]
    public void Indexes_executes_no_SQL_for_the_definition_fields()
    {
        // two embedded indexes: the state of an embedded index is in the memory of the catalog, so nothing but the question whether the
        // schema counter moved is asked. (The state of a linked index is read from the file — NeedsInitialization, #266 — and costs statements.)
        using var database = new TestDatabase();
        using (var writer = database.Open(Lines(new LinesChipSerializer())))
        {
            _ = writer.Create(Recipes);
            _ = writer.Create(Chips);
        }

        using var tool = LuiCatalog.Open(database.FilePath);
        var commands = new Nordmann.LUI.Storage.CommandCounter();
        tool.Database.Seams.CommandCounter = commands;
        var reloads = tool.StoredIndexes.Reloads;

        for (var call = 0; call < 20; call++)
        {
            tool.Indexes().Count.ShouldBe(2);
        }

        tool.StoredIndexes.Reloads.ShouldBe(reloads, "the definitions are those of the catalog's memory: lui_meta is not read while the schema counter is unchanged");
        commands.Count.ShouldBe(20, "exactly the statement that asks whether the schema counter moved, once per call — no statement for a field");

        // the file moved: one read of the definitions, and then no more
        Run(database, "CREATE TABLE somewhere_else(id INTEGER PRIMARY KEY);");
        _ = tool.Indexes();
        tool.StoredIndexes.Reloads.ShouldBe(reloads + 1);
        _ = tool.Indexes();
        tool.StoredIndexes.Reloads.ShouldBe(reloads + 1);
    }

    [Fact]
    public void Indexes_finds_an_index_that_another_catalog_created_after_the_open()
    {
        using var database = new TestDatabase();
        using var first = database.Open(Lines(new LinesChipSerializer()));
        using var second = database.Open();
        _ = first.Create(Recipes);
        second.Indexes().Select(index => index.Name).ShouldBe(["recipes"]);

        _ = first.Create(Chips);
        first.DropIndex("recipes");

        second.Indexes().Select(index => index.Name).ShouldBe(["chips"], "the stored definitions are not a stale list: the schema counter moved");
    }

    [Fact]
    public void Check_by_name_reads_no_payload_and_calls_no_map()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "vegan", 5), (2, "veganer", 4));
        Run(database, "UPDATE tag SET slug = name;");
        var serializer = new LinesChipSerializer();
        using var catalog = database.Open(Lines(serializer));
        var chips = catalog.Create(Chips);
        chips.Upsert("alpha", "vegan", new Chip("one"));
        chips.Upsert("beta", "veganer", new Chip("two"));
        Run(database, $"UPDATE lui_chips_content SET payload = {Corrupt} WHERE key = 'beta';");
        var calls = 0;
        var linked = catalog.Create(
            new LuiLinkedIndexDefinition<long, Chip>(
                "linked_chips",
                index => index.SingleWord().LinkTo("tag", "id", "name", weight: "usage_count")
                    .WithPayload(["slug"], row =>
                    {
                        Interlocked.Increment(ref calls);
                        return new Chip(row.GetString("slug"));
                    })));
        _ = linked.Sync();
        calls = 0;

        catalog.Check("chips").IsHealthy.ShouldBeTrue("the structural check does not look at a payload");
        catalog.Check("linked_chips").IsHealthy.ShouldBeTrue();
        catalog.Count("chips").ShouldBe(2);
        catalog.Count("linked_chips").ShouldBe(2);
        catalog.Optimize("chips");
        catalog.Optimize("linked_chips");
        _ = catalog.Indexes();

        serializer.Deserialized.ShouldBe(0, "no operation by name reads a payload");
        calls.ShouldBe(0, "no operation by name calls a map");
        chips.CheckPayloads().Unreadable.ShouldHaveSingleItem().Key.ShouldBe("beta", "the payload is damaged — the check by name just does not look");
    }

    [Fact]
    public void Check_by_name_finds_a_payload_column_that_is_gone_from_the_table_without_a_map()
    {
        using var database = new TestDatabase();
        WriteAllKinds(database);
        using var tool = LuiCatalog.Open(database.FilePath);
        tool.Check("slugs").IsHealthy.ShouldBeTrue();

        // the application dropped a column the payload of the index is built from: a query through the typed handle would fail
        Run(database, "ALTER TABLE tag DROP COLUMN slug;");

        var report = tool.Check("slugs");

        report.IsHealthy.ShouldBeFalse("the structure check looks at the payload COLUMNS, which are stored — it needs no map and reads no payload");
        report.Problems.ShouldContain(problem => problem.Contains("'slug'", StringComparison.Ordinal) && problem.Contains("'tag'", StringComparison.Ordinal));
    }

    // ---- a missing name -------------------------------------------------------------------------------------------

    [Fact]
    public void A_missing_name_asked_twice_reloads_once()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        _ = catalog.Create(Recipes);
        var reloads = catalog.StoredIndexes.Reloads;

        Should.Throw<LuiIndexNotFoundException>(() => catalog.Count("ghost")).IndexName.ShouldBe("ghost");
        catalog.StoredIndexes.Reloads.ShouldBe(reloads + 1, "an unknown name reloads the definitions once");

        Should.Throw<LuiIndexNotFoundException>(() => catalog.Count("ghost"));
        Should.Throw<LuiIndexNotFoundException>(() => catalog.Check("ghost")).IndexName.ShouldBe("ghost");
        Should.Throw<LuiIndexNotFoundException>(() => catalog.Optimize("ghost")).IndexName.ShouldBe("ghost");
        catalog.StoredIndexes.Reloads.ShouldBe(reloads + 1, "the missing name is remembered while the SQLite schema counter is unchanged");

        // the schema changes — a table of the application is enough: a harmless reload, and the name is looked for again
        Run(database, "CREATE TABLE somewhere_else(id INTEGER PRIMARY KEY);");
        Should.Throw<LuiIndexNotFoundException>(() => catalog.Count("ghost"));
        catalog.StoredIndexes.Reloads.ShouldBe(reloads + 2, "a changed schema counter reloads again");
        Should.Throw<LuiIndexNotFoundException>(() => catalog.Check("ghost"));
        catalog.StoredIndexes.Reloads.ShouldBe(reloads + 2);
    }

    [Fact]
    public void A_name_that_another_catalog_creates_in_the_meantime_is_found()
    {
        using var database = new TestDatabase();
        using var first = database.Open(Lines(new LinesChipSerializer()));
        using var second = database.Open();
        _ = first.Create(Recipes);
        Should.Throw<LuiIndexNotFoundException>(() => second.Count("chips"));

        var chips = first.Create(Chips);
        chips.Upsert("alpha", "vegan", new Chip("one"));

        second.Count("chips").ShouldBe(1, "the missing name is remembered only until the schema counter changes");
    }

    // ---- the guards of the operation -------------------------------------------------------------------------------

    [Fact]
    public void An_index_that_another_catalog_dropped_is_not_found_and_the_exception_names_it()
    {
        using var database = new TestDatabase();
        using var first = database.Open();
        using var second = database.Open();
        first.Create(Recipes).Upsert(1, "kuchen");
        second.Count("recipes").ShouldBe(1);

        first.DropIndex("recipes");

        Should.Throw<LuiIndexNotFoundException>(() => second.Count("recipes")).IndexName.ShouldBe("recipes");
        Should.Throw<LuiIndexNotFoundException>(() => second.Check("recipes")).IndexName.ShouldBe("recipes");
        Should.Throw<LuiIndexNotFoundException>(() => second.Optimize("recipes")).IndexName.ShouldBe("recipes");
    }

    [Fact]
    public void An_index_that_was_created_again_with_another_definition_is_used_as_it_is_stored_and_throws_no_mismatch()
    {
        using var database = new TestDatabase();
        using var first = database.Open();
        using var second = database.Open();
        first.Create(Recipes).Upsert(1, "kuchen");
        second.Count("recipes").ShouldBe(1);
        second.Indexes().Single().Kind.ShouldBe(LuiIndexKind.SingleWord);

        // another process: the same name, another definition and other content — the memory of `second` still holds the old definition
        first.DropIndex("recipes");
        var words = first.Create(RecipesOfWords);
        words.Upsert(1, "gedeckter apfelkuchen");
        words.Upsert(2, "rhabarbertorte");

        second.Count("recipes").ShouldBe(2, "a call by name declares no definition: there is nothing to mismatch");
        second.Check("recipes").IsHealthy.ShouldBeTrue();
        second.Indexes().Single().Kind.ShouldBe(LuiIndexKind.MultiWord);
    }

    [Fact]
    public void Count_answers_for_the_snapshot_it_checked_when_the_index_is_swapped_between_the_check_and_the_count()
    {
        using var database = new TestDatabase();
        using var first = database.Open();
        using var second = database.Open();
        first.Create(Recipes).Upsert(1, "kuchen");
        second.Count("recipes").ShouldBe(1);

        // the swap is by another catalog, at the place between the check of the schema counter and the work
        second.Database.Seams.AfterSchemaCheck = () =>
        {
            second.Database.Seams.AfterSchemaCheck = null;
            first.DropIndex("recipes");
            _ = first.Create(RecipesOfWords);
        };
        var counted = -1L;
        var failure = Record.Exception(() => counted = second.Count("recipes"));

        if (failure is null)
        {
            counted.ShouldBe(1, "the count of the snapshot the check was made in — never of the index that was created again");
        }
        else
        {
            failure.ShouldBeOfType<LuiIndexNotFoundException>().IndexName.ShouldBe("recipes");
        }
    }

    [Fact]
    public void Every_operation_by_name_reads_the_schema_counter_in_the_snapshot_of_its_work()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Create(Recipes).Upsert(1, "kuchen");
        for (var warm = 0; warm < 3; warm++)
        {
            _ = catalog.Count("recipes");
        }

        var commands = new Nordmann.LUI.Storage.CommandCounter();
        catalog.Database.Seams.CommandCounter = commands;

        _ = catalog.Count("recipes");

        commands.Count.ShouldBe(4, "Count: the snapshot (BEGIN), PRAGMA schema_version, the count, the end of the snapshot — the check and the count are one step, and the name costs no statement");
    }

    [Fact]
    public void A_catalog_whose_registry_lacks_the_stored_payload_type_still_maintains_by_name()
    {
        using var database = new TestDatabase();
        WriteAllKinds(database);

        // a tool that registers a payload type that is none of the stored ones — or none at all: the runtime by name never asks the registry
        using var tool = LuiCatalog.Open(database.FilePath, new LuiCatalogOptions { Payloads = new LuiPayloadRegistry().Use(new NoteSerializer()) });

        tool.Indexes().Single(index => string.Equals(index.Name, "chips", StringComparison.Ordinal)).PayloadFormat.ShouldBe("lines-v1");
        foreach (var name in AllNames)
        {
            tool.Count(name).ShouldBeGreaterThan(0);
            tool.Check(name).IsHealthy.ShouldBeTrue();
            tool.Optimize(name);
        }

        tool.Rebuild("chips");
        tool.Rebuild("recipes");
        tool.Check("chips").IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void A_held_typed_handle_keeps_its_dictionary_while_Optimize_and_Rebuild_run_by_name()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var corrected = catalog.Create(new LuiIndexDefinition<long>("corrected", index => index.SingleWord().TypoTolerance()));
        corrected.Upsert(1, "kuchen");
        corrected.WarmUpTypoDictionary();
        corrected.TypoDictionaryState.ShouldBe(LuiTypoDictionaryState.Current);

        catalog.Optimize("corrected");
        catalog.Rebuild("corrected");

        corrected.TypoDictionaryState.ShouldBe(LuiTypoDictionaryState.Current, "the runtime by name shares the dictionary of the catalog and builds none");
        catalog.Indexes().Single().TypoDictionaryState.ShouldBe(LuiTypoDictionaryState.Current);
        corrected.Count().ShouldBe(1, "the held handle goes on after the schema counter moved");
        corrected.Search("kuchen").Hits.ShouldHaveSingleItem();
    }

    // ---- a row that cannot be read ---------------------------------------------------------------------------------

    [Theory]
    [InlineData("null")]
    [InlineData("{bad")]
    [InlineData("")]
    public void A_row_that_cannot_be_read_is_a_mismatch_that_names_the_index_on_every_path_and_spoils_no_other_index(string definition)
    {
        using var database = new TestDatabase();
        WriteAllKinds(database);
        using (var connection = database.Connect())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE lui_meta SET definition = $definition WHERE index_name = 'recipes';";
            command.Parameters.AddWithValue("$definition", definition);
            command.ExecuteNonQuery();
        }

        using var tool = LuiCatalog.Open(database.FilePath);

        // the list says which index is damaged, so that the operator can DropIndex it; it does not list the rest around the hole
        Should.Throw<LuiDefinitionMismatchException>(() => tool.Indexes()).IndexName.ShouldBe("recipes");
        Should.Throw<LuiDefinitionMismatchException>(() => tool.Count("recipes")).IndexName.ShouldBe("recipes");
        Should.Throw<LuiDefinitionMismatchException>(() => tool.Check("recipes")).IndexName.ShouldBe("recipes");
        Should.Throw<LuiDefinitionMismatchException>(() => tool.Optimize("recipes")).IndexName.ShouldBe("recipes");
        Should.Throw<LuiDefinitionMismatchException>(() => tool.Rebuild("recipes")).IndexName.ShouldBe("recipes");
        Should.Throw<LuiDefinitionMismatchException>(() => tool.Count("recipes")).Message.ShouldContain("DropIndex");

        // the other indexes are as they were, by name
        tool.Count("chips").ShouldBe(3);
        tool.Check("linked_tags").IsHealthy.ShouldBeTrue();
        tool.DropIndex("recipes").ShouldBeTrue("the way out of a damaged row is the drop");
        tool.Indexes().Count.ShouldBe(3);
    }

    [Theory]
    [InlineData("{bad", false)]
    [InlineData("null", false)]
    [InlineData("{bad", true)]
    [InlineData("null", true)]
    public void A_damaged_row_of_a_linked_index_is_dropped_as_a_linked_index_and_its_triggers_go_only_with_the_flag(string definition, bool withTriggers)
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "vegan", 5), (2, "veganer", 4));
        using (var catalog = database.Open())
        {
            var tags = catalog.Create(new LuiLinkedIndexDefinition<long>("tags_x", index => index.SingleWord().LinkTo("tag", "id", "name", weight: "usage_count")));
            if (withTriggers)
            {
                tags.CreateTriggers();
            }

            _ = tags.Sync();
        }

        Run(database, $"UPDATE lui_meta SET definition = '{definition}' WHERE index_name = 'tags_x';");
        using var tool = LuiCatalog.Open(database.FilePath);

        if (withTriggers)
        {
            Should.Throw<InvalidOperationException>(() => tool.DropIndex("tags_x")).Message.ShouldContain("dropTriggers: true");
            database.Scalar<long>("SELECT count(*) FROM sqlite_master WHERE type = 'trigger' AND name LIKE 'lui_tags_x_%';").ShouldBe(3, "the triggers of the application stay without the flag");
            database.Scalar<long>("SELECT count(*) FROM lui_meta;").ShouldBe(1, "and so does the row");
        }

        tool.DropIndex("tags_x", dropTriggers: withTriggers).ShouldBeTrue();

        database.Scalar<long>("SELECT count(*) FROM sqlite_master WHERE name LIKE 'lui_tags_x%';").ShouldBe(0, "the outbox, the search index, the entries and the triggers are gone");
        tool.Create(new LuiLinkedIndexDefinition<long>("tags_x", index => index.SingleWord().LinkTo("tag", "id", "name", weight: "usage_count"))).Sync().Indexed.ShouldBe(2, "the index can be created again");
    }

    [Theory]
    [InlineData("{bad", "", false)]
    [InlineData("null", "", true)]
    [InlineData("{bad", "Foo", true)]
    [InlineData("null", "Foo", false)]
    public void A_row_whose_source_cannot_be_read_is_refused_and_nothing_is_dropped(string definition, string source, bool withTriggers)
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "vegan", 5));
        using (var catalog = database.Open())
        {
            var tags = catalog.Create(new LuiLinkedIndexDefinition<long>("tags_x", index => index.SingleWord().LinkTo("tag", "id", "name", weight: "usage_count")));
            if (withTriggers)
            {
                tags.CreateTriggers();
            }

            _ = tags.Sync();
        }

        Run(database, $"UPDATE lui_meta SET definition = '{definition}', source = '{source}' WHERE index_name = 'tags_x';");
        var tables = database.Scalar<long>("SELECT count(*) FROM sqlite_master;");
        using var tool = LuiCatalog.Open(database.FilePath);

        foreach (var dropTriggers in new[] { false, true })
        {
            var exception = Should.Throw<LuiDefinitionMismatchException>(() => tool.DropIndex("tags_x", dropTriggers));
            exception.IndexName.ShouldBe("tags_x");
            exception.Message.ShouldContain("source");
        }

        database.Scalar<long>("SELECT count(*) FROM sqlite_master;").ShouldBe(tables, "no statement ran: the tables and the triggers of the application are as they were");
        database.Scalar<long>("SELECT count(*) FROM lui_meta;").ShouldBe(1);
    }

    [Fact]
    public void An_embedded_drop_leaves_the_triggers_of_a_linked_index_alone_whatever_the_row_says()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "vegan", 5));
        using (var catalog = database.Open())
        {
            var tags = catalog.Create(new LuiLinkedIndexDefinition<long>("tags_x", index => index.SingleWord().LinkTo("tag", "id", "name", weight: "usage_count")));
            tags.CreateTriggers();
            _ = tags.Sync();
        }

        // the row says Embedded, and the triggers of the application's table are those of a linked index: their names
        // ("..._after_insert") are not those of an embedded index ("..._content_after_insert"), so the drop does not touch them
        Run(database, "UPDATE lui_meta SET definition = '{bad', source = 'Embedded' WHERE index_name = 'tags_x';");
        using var tool = LuiCatalog.Open(database.FilePath);

        tool.DropIndex("tags_x").ShouldBeTrue();
        database.Scalar<long>("SELECT count(*) FROM sqlite_master WHERE type = 'trigger' AND tbl_name = 'tag';").ShouldBe(3);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{bad")]
    public void A_damaged_row_of_an_embedded_index_is_dropped_and_created_again(string definition)
    {
        using var database = new TestDatabase();
        using (var catalog = database.Open())
        {
            catalog.Create(Recipes).Upsert(1, "kuchen");
        }

        Run(database, $"UPDATE lui_meta SET definition = '{definition}' WHERE index_name = 'recipes';");
        using var tool = LuiCatalog.Open(database.FilePath);

        tool.DropIndex("recipes").ShouldBeTrue();

        tool.Create(Recipes).Count().ShouldBe(0);
    }

    [Fact]
    public void A_row_that_was_damaged_after_the_open_is_found_when_the_schema_counter_moves()
    {
        using var database = new TestDatabase();
        WriteAllKinds(database);
        using var tool = LuiCatalog.Open(database.FilePath);
        tool.Count("recipes").ShouldBe(2);

        Run(database, "UPDATE lui_meta SET definition = '{bad' WHERE index_name = 'recipes'; CREATE TABLE somewhere_else(id INTEGER PRIMARY KEY);");

        var exception = Should.Throw<LuiDefinitionMismatchException>(() => tool.Count("recipes"));
        exception.IndexName.ShouldBe("recipes");
        exception.InnerException.ShouldNotBeNull("the error of the parser is kept");
        tool.Count("chips").ShouldBe(3);
    }

    // ---- the rest of the contract ---------------------------------------------------------------------------------

    [Fact]
    public void A_name_that_is_no_index_name_is_an_argument_exception()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();

        Should.Throw<ArgumentException>(() => catalog.Count("Not A Name")).ParamName.ShouldBe("name");
        Should.Throw<ArgumentException>(() => catalog.Check("")).ParamName.ShouldBe("name");
        Should.Throw<ArgumentException>(() => catalog.Optimize("1abc")).ParamName.ShouldBe("name");
    }

    [Fact]
    public void A_disposed_catalog_refuses_the_operations_by_name()
    {
        using var database = new TestDatabase();
        var catalog = database.Open();
        _ = catalog.Create(Recipes);
        catalog.Dispose();

        Should.Throw<ObjectDisposedException>(() => catalog.Indexes());
        Should.Throw<ObjectDisposedException>(() => catalog.Count("recipes"));
        Should.Throw<ObjectDisposedException>(() => catalog.Check("recipes"));
        Should.Throw<ObjectDisposedException>(() => catalog.Optimize("recipes"));
    }

    [Fact]
    public void A_read_only_catalog_lists_and_counts_and_refuses_what_writes_naming_the_index()
    {
        using var database = new TestDatabase();
        WriteAllKinds(database);
        using var reader = LuiCatalog.OpenReadOnly(database.FilePath);

        reader.Indexes().Count.ShouldBe(4);
        foreach (var name in AllNames)
        {
            reader.Count(name).ShouldBeGreaterThan(0);
            Should.Throw<LuiReadOnlyException>(() => reader.Optimize(name)).Message.ShouldContain($"'{name}'");
            Should.Throw<LuiReadOnlyException>(() => reader.Check(name)).Message.ShouldContain($"'{name}'", customMessage: "the integrity check of FTS5 is an insert that is rolled back");
        }
    }

    [Fact]
    public void Optimize_and_Check_change_no_entry_and_the_index_still_answers()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var recipes = catalog.Create(Recipes);
        recipes.UpsertMany(Enumerable.Range(1, 50).Select(key => new LuiEntry<long>(key, "kuchen" + key)));

        catalog.Optimize("recipes");
        catalog.Check("recipes").IsHealthy.ShouldBeTrue();

        catalog.Count("recipes").ShouldBe(50);
        recipes.Search("kuchen7").Hits.ShouldNotBeEmpty();
    }

    // ---- Rebuild: embedded indexes only ---------------------------------------------------------------------------

    [Theory]
    [InlineData("recipes")]
    [InlineData("chips")]
    public void Rebuild_works_for_an_embedded_index(string name)
    {
        using var database = new TestDatabase();
        WriteAllKinds(database);

        // a trigger that is gone and a row it did not carry: the search index and the content table differ
        Run(database, $"DROP TRIGGER lui_{name}_content_after_insert;");
        using (var writer = database.Open(Lines(new LinesChipSerializer())))
        {
            if (string.Equals(name, "recipes", StringComparison.Ordinal))
            {
                writer.Index(Recipes).Upsert(3, "strudel");
            }
            else
            {
                writer.Index(Chips).Upsert("delta", "vegetarier", new Chip("four"));
            }
        }

        using var tool = LuiCatalog.Open(database.FilePath);
        var broken = tool.Check(name);
        broken.IsHealthy.ShouldBeFalse();
        broken.Problems.ShouldContain(problem => problem.Contains($"lui_{name}_content_after_insert", StringComparison.Ordinal) && problem.Contains("Rebuild()", StringComparison.Ordinal));
        var count = tool.Count(name);

        tool.Rebuild(name);

        tool.Check(name).IsHealthy.ShouldBeTrue("the triggers and the search index are built anew from the content table");
        tool.Count(name).ShouldBe(count, "the entries, and their payloads, are what they were");
        using var reader = database.Open(Lines(new LinesChipSerializer()));
        if (string.Equals(name, "recipes", StringComparison.Ordinal))
        {
            reader.Index(Recipes).Search("strudel").Hits.ShouldHaveSingleItem();
        }
        else
        {
            reader.Index(Chips).Search("vegetarier").Hits.ShouldHaveSingleItem().Payload.ShouldBe(new Chip("four"));
        }
    }

    [Theory]
    [InlineData("linked_tags")]
    [InlineData("slugs")]
    public void Rebuild_of_a_linked_index_throws_with_the_message(string name)
    {
        using var database = new TestDatabase();
        WriteAllKinds(database);
        using var tool = LuiCatalog.Open(database.FilePath);
        var count = tool.Count(name);

        var exception = Record.Exception(() => tool.Rebuild(name));

        exception.ShouldBeOfType<InvalidOperationException>("not a LuiException: nothing is wrong with the index, the call is not for it");
        exception.Message.ShouldBe($"'{name}' is a linked index; drop it with DropIndex, create it and Sync() it to build its search index anew.");
        tool.Count(name).ShouldBe(count, "nothing was touched");
        tool.Check(name).IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void Rebuild_by_name_meets_the_guards_of_every_operation()
    {
        using var database = new TestDatabase();
        using var first = database.Open();
        using var second = database.Open();
        first.Create(Recipes).Upsert(1, "kuchen");
        var reloads = second.StoredIndexes.Reloads;

        Should.Throw<LuiIndexNotFoundException>(() => second.Rebuild("ghost")).IndexName.ShouldBe("ghost");
        Should.Throw<LuiIndexNotFoundException>(() => second.Rebuild("ghost"));
        second.StoredIndexes.Reloads.ShouldBe(reloads + 1, "a missing name asked twice reloads once");
        Should.Throw<ArgumentException>(() => second.Rebuild("Not A Name")).ParamName.ShouldBe("name");

        second.Rebuild("recipes");
        first.DropIndex("recipes");
        Should.Throw<LuiIndexNotFoundException>(() => second.Rebuild("recipes")).IndexName.ShouldBe("recipes");
    }

    [Fact]
    public void A_read_only_catalog_refuses_Rebuild_naming_the_index()
    {
        using var database = new TestDatabase();
        WriteAllKinds(database);
        using var reader = LuiCatalog.OpenReadOnly(database.FilePath);

        Should.Throw<LuiReadOnlyException>(() => reader.Rebuild("recipes")).Message.ShouldContain("'recipes'");
        reader.Count("recipes").ShouldBe(2);
    }

    [Fact]
    public void A_linked_name_that_another_catalog_created_again_as_an_embedded_index_is_rebuilt_and_not_refused()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        using var first = database.Open();
        using var second = database.Open();
        _ = first.Create(LinkedTags);
        second.Indexes().Single().Source.ShouldBe(LuiIndexSource.Linked);

        // the same name, created again by another process as an embedded index: the memory of `second` says "linked"
        first.DropIndex("linked_tags");
        first.Create(new LuiIndexDefinition<long>("linked_tags", index => index.SingleWord())).Upsert(1, "kuchen");

        Should.NotThrow(() => second.Rebuild("linked_tags"));
        second.Count("linked_tags").ShouldBe(1);
    }

    [Fact]
    public void An_embedded_name_that_another_catalog_created_again_as_a_linked_index_is_refused_with_the_message()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        using var first = database.Open();
        using var second = database.Open();
        first.Create(new LuiIndexDefinition<long>("linked_tags", index => index.SingleWord())).Upsert(1, "kuchen");
        second.Indexes().Single().Source.ShouldBe(LuiIndexSource.Embedded);

        first.DropIndex("linked_tags");
        _ = first.Create(LinkedTags);

        var exception = Should.Throw<InvalidOperationException>(() => second.Rebuild("linked_tags"));
        exception.Message.ShouldBe("'linked_tags' is a linked index; drop it with DropIndex, create it and Sync() it to build its search index anew.");
    }
}
