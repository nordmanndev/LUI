using Shouldly;

namespace Nordmann.LUI.Integration.Tests.Embedded;

/// <summary>
/// The schema and the definition of an <c>Embedded</c> single-word index (ADR-0006, ADR-0011, docs/api.md): what
/// <c>Ensure</c> creates, what the definition holds, and what refuses an index that is not the one asked for.
/// </summary>
public sealed class EmbeddedSchemaTests
{
    [Fact]
    public void Ensure_creates_the_tables_the_indexes_the_search_index_and_the_triggers()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();

        catalog.Create(new LuiIndexDefinition<long>("recipes", index => index.SingleWord()));

        var tables = Names(database, "type = 'table'");
        tables.Contains("lui_recipes_content", StringComparer.Ordinal).ShouldBeTrue();
        tables.Contains("lui_recipes_fts", StringComparer.Ordinal).ShouldBeTrue();
        Names(database, "type = 'index' AND tbl_name = 'lui_recipes_content' AND name NOT LIKE 'sqlite_%'")
            .ShouldBe(["lui_recipes_content_prefix_1", "lui_recipes_content_prefix_2"]);
        Names(database, "type = 'trigger'").ShouldBe(["lui_recipes_content_after_delete", "lui_recipes_content_after_insert", "lui_recipes_content_after_update"]);
    }

    [Fact]
    public void No_unique_index_on_the_packed_rowid_and_the_maintenance_works_without_one()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var recipes = catalog.Create(new LuiIndexDefinition<long>("recipes", index => index.SingleWord()));
        recipes.UpsertMany([new LuiEntry<long>(1, "Apfelkuchen") { Weight = 5 }, new LuiEntry<long>(2, "Apfelstrudel") { Weight = 9 }]).ShouldBe(2);

        // the join from the search index runs over doc_id, the primary key: nothing reads or keeps fts_rowid in an index of its own
        database.Scalar<long>("SELECT count(*) FROM pragma_index_list('lui_recipes_content') WHERE \"unique\" = 1 AND origin <> 'pk' AND name <> 'sqlite_autoindex_lui_recipes_content_1';").ShouldBe(0);
        recipes.Count().ShouldBe(2);
        recipes.Check().IsHealthy.ShouldBeTrue();
        recipes.Optimize();
        recipes.Rebuild();
        recipes.Check().IsHealthy.ShouldBeTrue();
        recipes.Search("apfel").Hits.Select(hit => hit.Key).Order().ShouldBe([1L, 2L]);
    }

    [Theory]
    [InlineData(false, "search_text")]
    [InlineData(true, "search_text_compact")]
    public void The_text_is_stored_once_and_the_column_the_search_index_reads_is_computed(bool multiWord, string column)
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var recipes = catalog.Create(new LuiIndexDefinition<long>("recipes", index => multiWord ? index.MultiWord() : index.SingleWord()));
        recipes.UpsertMany([new LuiEntry<long>(1, "Apfelkuchen mit Sahne") { Weight = 5 }, new LuiEntry<long>(2, "Äpfel & Birnen") { Weight = 9 }]).ShouldBe(2);

        // hidden = 2: a VIRTUAL generated column, computed when it is read; hidden = 3: a STORED one (ADR-0082)
        Hidden(database, "search_text").ShouldBe(2);
        Hidden(database, column).ShouldBe(2);
        Hidden(database, "prefix_1").ShouldBe(3);
        Hidden(database, "prefix_2").ShouldBe(3);
        Hidden(database, "fts_rowid").ShouldBe(3);

        // the search index is written by the triggers from the computed column, and rebuilt and checked from it
        recipes.Search("apfelkuchen").Hits.Select(hit => hit.Key).ShouldBe([1L]);
        recipes.Search("aepfel").Hits.Select(hit => hit.Key).ShouldBe([2L]);
        recipes.UpdateWeight(1, 1).ShouldBeTrue();
        recipes.Check().IsHealthy.ShouldBeTrue();
        recipes.Rebuild();
        recipes.Check().IsHealthy.ShouldBeTrue();
        recipes.Search("aepfel").Hits.Select(hit => hit.Key).ShouldBe([2L]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_search_index_keeps_no_table_of_entry_sizes_and_a_drop_leaves_nothing_behind(bool multiWord)
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var recipes = catalog.Create(new LuiIndexDefinition<long>("recipes", index => multiWord ? index.MultiWord() : index.SingleWord()));
        recipes.UpsertMany([new LuiEntry<long>(1, "Apfelkuchen mit Sahne") { Weight = 5 }, new LuiEntry<long>(2, "Apfelstrudel") { Weight = 9 }]).ShouldBe(2);
        recipes.UpdateWeight(2, 3).ShouldBeTrue();
        recipes.Remove(1).ShouldBeTrue();

        // only bm25 reads the sizes, and LUI ranks by the packed rowid and its own similarity (ADR-0082, columnsize = 0)
        Names(database, "type = 'table' AND name LIKE '%docsize%'").ShouldBeEmpty();
        recipes.Check().IsHealthy.ShouldBeTrue();
        recipes.Optimize();
        recipes.Rebuild();
        recipes.Check().IsHealthy.ShouldBeTrue();
        recipes.Search("apfel").Hits.Select(hit => hit.Key).ShouldBe([2L]);

        catalog.DropIndex("recipes").ShouldBeTrue();
        Names(database, "name LIKE '%recipes%'").ShouldBeEmpty();
    }

    [Fact]
    public void Ensure_writes_the_definition_into_the_meta_table()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();

        catalog.Create(new LuiIndexDefinition<long>("recipes", index => index.SingleWord()));

        database.Scalar<string>("SELECT kind FROM lui_meta WHERE index_name = 'recipes'").ShouldBe("SingleWord");
        database.Scalar<string>("SELECT source FROM lui_meta WHERE index_name = 'recipes'").ShouldBe("Embedded");
        database.Scalar<string>("SELECT definition FROM lui_meta WHERE index_name = 'recipes'")
            .ShouldContain("\"germanTransliteration\":true");
    }

    [Fact]
    public void Ensure_is_idempotent_and_keeps_the_entries()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var first = catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord()));
        first.Upsert(1, "vegan", 5);

        var second = catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord()));

        second.Count().ShouldBe(1);
        database.Scalar<long>("SELECT count(*) FROM lui_meta").ShouldBe(1);
    }

    [Fact]
    public void Ensure_with_another_definition_fails_and_names_both()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord()));

        var exception = Should.Throw<LuiDefinitionMismatchException>(
            () => catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord().GermanTransliteration(false))));

        exception.IndexName.ShouldBe("tags");
        exception.Stored.ShouldContain("\"germanTransliteration\":true");
        exception.Requested.ShouldContain("\"germanTransliteration\":false");
        exception.Message.ShouldContain("stored:");
        exception.Message.ShouldContain("requested:");
    }

    [Fact]
    public void A_definition_without_a_payload_type_names_no_payload()
    {
        // ADR-0072: the type of a payload is part of the stored definition — only where the definition declares one; an index
        // without a payload type stores no payload and its definition names none
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord())).Upsert(new LuiEntry<long>(1, "vegan"));

        Should.NotThrow(() => catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord())));

        var definition = database.Scalar<string>("SELECT definition FROM lui_meta WHERE index_name = 'tags';");
        definition.ShouldNotContain("payload", Case.Insensitive);
        definition.ShouldNotContain(nameof(Chip));
    }

    [Fact]
    public void A_key_of_another_type_changes_the_definition()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord()));

        Should.Throw<LuiDefinitionMismatchException>(
            () => catalog.Create(new LuiIndexDefinition<string>("tags", index => index.SingleWord())));
    }

    [Fact]
    public void An_index_stored_with_another_fold_table_is_refused()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord()));

        using (var connection = database.Connect())
        {
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE lui_meta SET definition = replace(definition, '\"foldTable\":\"', '\"foldTable\":\"old-')";
            command.ExecuteNonQuery();
        }

        var exception = Should.Throw<LuiDefinitionMismatchException>(
            () => catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord())));
        exception.Stored.ShouldContain("old-");
    }

    [Fact]
    public void Drop_removes_everything_and_the_way_out_of_a_mismatch()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord())).Upsert(1, "vegan", 5);

        catalog.DropIndex("tags").ShouldBeTrue();

        database.Scalar<long>("SELECT count(*) FROM sqlite_master WHERE name LIKE 'lui_tags%'").ShouldBe(0);
        database.Scalar<long>("SELECT count(*) FROM lui_meta").ShouldBe(0);
        catalog.DropIndex("tags").ShouldBeFalse();

        // and the index can be ensured again, with another definition
        Should.NotThrow(() => catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord().GermanTransliteration(false))));
    }

    [Fact]
    public void Indexes_are_independent_of_each_other()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var tags = catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord()));
        var words = catalog.Create(new LuiIndexDefinition<long>("words", index => index.SingleWord()));

        tags.Upsert(1, "vegan", 5);
        words.Upsert(1, "apfelkuchen", 5);

        tags.Query("vegan").Execute().Hits.Count.ShouldBe(1);
        tags.Query("apfel").Execute().Hits.ShouldBeEmpty();
        words.Query("apfel").Execute().Hits.Count.ShouldBe(1);
    }

    [Fact]
    public void The_entries_survive_a_new_catalog_on_the_same_file()
    {
        using var database = new TestDatabase();
        using (var catalog = database.Open())
        {
            catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord())).Upsert(1, "vegan", 5);
        }

        using var again = database.Open();
        var tags = again.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord()));

        tags.Query("vegan").Execute().Hits.ShouldHaveSingleItem().Key.ShouldBe(1);
    }

    private static long Hidden(TestDatabase database, string column) =>
        database.Scalar<long>($"SELECT hidden FROM pragma_table_xinfo('lui_recipes_content') WHERE name = '{column}';");

    private static List<string> Names(TestDatabase database, string condition)
    {
        using var connection = database.Connect();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT name FROM sqlite_master WHERE {condition} ORDER BY name;";

        var names = new List<string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }
}
