using Shouldly;
using static Nordmann.LUI.Integration.Tests.Linked.LinkedTable;

namespace Nordmann.LUI.Integration.Tests.Linked;

/// <summary>
/// The triggers of a <c>Linked</c> index — only on request (ADR-0015): the script, the outbox they write, and how a
/// refresh, a sync and a drop deal with it.
/// </summary>
public sealed class LinkedTriggerTests
{
    // ---- triggers, only on request ----------------------------------------------------------------------------------

    [Fact]
    public void The_trigger_script_is_text_and_changes_nothing()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        using var catalog = database.Open();
        var tags = Tags(catalog);

        var script = tags.TriggerScript();

        script.Split("CREATE TRIGGER").Length.ShouldBe(4);
        script.ShouldContain("AFTER INSERT ON \"tag\"");
        database.Scalar<long>("SELECT count(*) FROM sqlite_master WHERE type = 'trigger'").ShouldBe(0);
    }

    [Fact]
    public void With_the_triggers_every_write_to_the_table_is_noted_and_applied_and_without_them_none()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        using var catalog = database.Open();
        var tags = Tags(catalog);

        tags.CreateTriggers();
        tags.CreateTriggers();   // a second call finds them current and leaves them (#272)

        Run(database, "INSERT INTO tag(id, name, usage_count) VALUES (1, 'vegan', 5), (2, 'kuchen', 3);");
        tags.Pending().ShouldBe(2);
        tags.Search("vegan").Hits.ShouldBeEmpty("a query does not apply the outbox, a read stays a read");
        tags.ApplyPending().ShouldBe(2);
        tags.Pending().ShouldBe(0);
        tags.Search("vegan").Hits.ShouldHaveSingleItem();

        Run(database, "UPDATE tag SET usage_count = 99 WHERE id = 2;");
        tags.ApplyPending();
        tags.Search("kuchen").Hits.ShouldHaveSingleItem().Weight.ShouldBe(99);
        Run(database, "UPDATE tag SET name = 'torte' WHERE id = 2;");
        tags.ApplyPending();
        tags.Search("kuchen").Hits.ShouldBeEmpty();
        tags.Search("torte").Hits.ShouldHaveSingleItem();
        Run(database, "UPDATE tag SET id = 3 WHERE id = 2;");
        tags.ApplyPending().ShouldBe(2, "the old key and the new one");
        tags.Search("torte").Hits.ShouldHaveSingleItem().Key.ShouldBe(3);
        Run(database, "DELETE FROM tag WHERE id = 1;");
        tags.ApplyPending();
        tags.Search("vegan").Hits.ShouldBeEmpty();
        tags.Count().ShouldBe(1);

        tags.DropTriggers();
        tags.DropTriggers();     // and a second removal finds nothing to remove

        database.Scalar<long>("SELECT count(*) FROM sqlite_master WHERE type = 'trigger'").ShouldBe(0);
        Run(database, "INSERT INTO tag(id, name) VALUES (4, 'tofu');");
        tags.Pending().ShouldBe(0);
        tags.ApplyPending().ShouldBe(0);
        tags.Search("tofu").Hits.ShouldBeEmpty();
    }

    [Fact]
    public void The_triggers_write_only_the_outbox()
    {
        // review of pull request 16, M1: a trigger that writes FTS5 binds every writer of the table to LUI's SQLite
        using var database = new TestDatabase();
        Run(database, Table);
        using var catalog = database.Open();
        var script = Tags(catalog).TriggerScript();

        script.ShouldNotContain("_fts");
        script.ShouldNotContain("replace(");
        script.Split("INSERT OR IGNORE INTO lui_tags_pending(doc_id)").Length.ShouldBe(5, "one key per insert and delete, two per update");
    }

    [Fact]
    public void A_refresh_and_a_sync_take_their_rows_out_of_the_outbox()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        using var catalog = database.Open();
        var tags = Tags(catalog);
        tags.CreateTriggers();
        Run(database, "INSERT INTO tag(id, name) VALUES (1, 'vegan'), (2, 'tofu'), (3, 'zimt');");

        tags.Refresh(1);
        tags.Pending().ShouldBe(2);

        tags.Sync();
        tags.Pending().ShouldBe(0);
        tags.Count().ShouldBe(3);
    }

    [Fact]
    public void Apply_pending_works_through_more_rows_than_one_batch()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        using var catalog = database.Open();
        var tags = Tags(catalog);
        tags.CreateTriggers();
        Run(database, "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 2500) INSERT INTO tag(id, name) SELECT i, 'kuchen' || i FROM n;");

        tags.ApplyPending().ShouldBe(2500);

        tags.Count().ShouldBe(2500);
        tags.Pending().ShouldBe(0);
    }

    [Fact]
    public void The_triggers_of_the_script_work_when_the_application_runs_it_itself()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        using var catalog = database.Open();
        var tags = Tags(catalog);

        Run(database, tags.TriggerScript());
        Run(database, "INSERT INTO tag(id, name, usage_count) VALUES (1, 'vegan', 5);");
        tags.ApplyPending();

        tags.Search("vegan").Hits.ShouldHaveSingleItem().Key.ShouldBe(1);
    }

    // ---- review of pull request 16 ------------------------------------------------------------------------------------

    [Fact]
    public void A_drop_of_an_index_with_triggers_is_refused_unless_the_triggers_go_too()
    {
        // M3: a migration of the application may count on the triggers; their removal is not done silently
        using var database = new TestDatabase();
        Run(database, Table);
        using var catalog = database.Open();
        var tags = Tags(catalog);
        Run(database, tags.TriggerScript());

        Should.Throw<InvalidOperationException>(() => catalog.DropIndex("tags")).Message.ShouldContain("dropTriggers: true");
        database.Scalar<long>("SELECT count(*) FROM sqlite_master WHERE type = 'trigger'").ShouldBe(3);
        Run(database, "INSERT INTO tag(id, name) VALUES (1, 'vegan');");
        tags.ApplyPending();
        tags.Search("vegan").Hits.ShouldHaveSingleItem("the index and its triggers are still there");

        catalog.DropIndex("tags", dropTriggers: true).ShouldBeTrue();
        database.Scalar<long>("SELECT count(*) FROM sqlite_master WHERE type = 'trigger'").ShouldBe(0);
        Should.NotThrow(() => Run(database, "INSERT INTO tag(id, name) VALUES (2, 'tofu');"));

        // after a new ensure the index is empty and without triggers, and says so
        var again = Tags(catalog);
        again.Count().ShouldBe(0);
        again.Triggers().ShouldBe(LuiTriggerState.None);
    }

    [Fact]
    public void The_state_of_the_triggers_tells_none_current_and_stale_apart()
    {
        // M3: a migration's triggers after an update of LUI or a change of the table
        using var database = new TestDatabase();
        Run(database, Table);
        using var catalog = database.Open();
        var tags = Tags(catalog);

        tags.Triggers().ShouldBe(LuiTriggerState.None);

        Run(database, tags.TriggerScript().Replace(" ", "  ", StringComparison.Ordinal));
        tags.Triggers().ShouldBe(LuiTriggerState.Current, "white space does not make a trigger another one");

        Run(database, "DROP TRIGGER lui_tags_after_delete;");
        tags.Triggers().ShouldBe(LuiTriggerState.Stale);

        tags.CreateTriggers();
        tags.Triggers().ShouldBe(LuiTriggerState.Current);

        // an index whose name begins like this one's has triggers of its own
        catalog.Create(new LuiLinkedIndexDefinition<long>("tags_all", index => index.SingleWord().LinkTo("tag", "id", "name"))).CreateTriggers();
        tags.Triggers().ShouldBe(LuiTriggerState.Current);
    }

    // ---- the re-review of pull request 16 ------------------------------------------------------------------------------

    [Fact]
    public void Rows_noted_before_the_triggers_were_dropped_stay_in_the_outbox()
    {
        // F3: they changed; ApplyPending or Sync brings them in
        using var database = new TestDatabase();
        Run(database, Table);
        using var catalog = database.Open();
        var tags = Tags(catalog);
        tags.CreateTriggers();
        Run(database, "INSERT INTO tag(id, name) VALUES (1, 'vegan'), (2, 'tofu');");

        tags.DropTriggers();

        tags.Triggers().ShouldBe(LuiTriggerState.None);
        tags.Pending().ShouldBe(2);
        tags.ApplyPending().ShouldBe(2);
        tags.Search("vegan").Hits.ShouldHaveSingleItem();
    }

    // ---- the triggers are a state, and CreateTriggers() brings it about (#272, ADR-0077) -----------------------------

    private static readonly LuiLinkedIndexDefinition<long> LinkedTags =
        new("tags", index => index.SingleWord().LinkTo("tag", "id", "name", weight: "usage_count"));

    private const string TriggerSql = "SELECT name, sql FROM sqlite_master WHERE type = 'trigger' ORDER BY name;";

    private static List<(string Name, string Sql)> StoredTriggers(TestDatabase database)
    {
        using var connection = database.Connect();
        using var command = connection.CreateCommand();
        command.CommandText = TriggerSql;
        using var reader = command.ExecuteReader();
        var triggers = new List<(string, string)>();
        while (reader.Read())
        {
            triggers.Add((reader.GetString(0), reader.GetString(1)));
        }

        return triggers;
    }

    [Fact]
    public void CreateTriggers_creates_on_None()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        tags.Triggers().ShouldBe(LuiTriggerState.None);

        tags.CreateTriggers();

        tags.Triggers().ShouldBe(LuiTriggerState.Current);
        StoredTriggers(database).Select(trigger => trigger.Name).ShouldBe(["lui_tags_after_delete", "lui_tags_after_insert", "lui_tags_after_update"]);
    }

    [Fact]
    public void CreateTriggers_replaces_on_Stale()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        tags.CreateTriggers();

        // two ways to be stale: one trigger missing, and one trigger with a body the index no longer writes
        Run(database, "DROP TRIGGER lui_tags_after_delete;");
        tags.Triggers().ShouldBe(LuiTriggerState.Stale);
        tags.CreateTriggers();
        tags.Triggers().ShouldBe(LuiTriggerState.Current);
        StoredTriggers(database).Count.ShouldBe(3);

        Run(database, "DROP TRIGGER lui_tags_after_insert; CREATE TRIGGER lui_tags_after_insert AFTER INSERT ON tag BEGIN SELECT 1; END;");
        tags.Triggers().ShouldBe(LuiTriggerState.Stale);
        tags.CreateTriggers();
        tags.Triggers().ShouldBe(LuiTriggerState.Current);
        StoredTriggers(database).Single(trigger => string.Equals(trigger.Name, "lui_tags_after_insert", StringComparison.Ordinal)).Sql.ShouldContain("lui_tags_pending");
    }

    [Fact]
    public void CreateTriggers_does_nothing_on_Current()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);

        // triggers that the application installed with its own white space are current (SqlText.Same): a second creation must leave
        // exactly them in place — it neither throws nor drops and creates them anew
        Run(database, tags.TriggerScript().Replace(" ", "  ", StringComparison.Ordinal));
        tags.Triggers().ShouldBe(LuiTriggerState.Current);
        var before = StoredTriggers(database);
        var counter = database.Scalar<long>("PRAGMA schema_version");

        tags.CreateTriggers();
        tags.CreateTriggers();

        StoredTriggers(database).ShouldBe(before, "the triggers are the ones of the application, byte for byte");
        database.Scalar<long>("PRAGMA schema_version").ShouldBe(counter, "no DDL ran: the schema counter did not move");
        tags.Triggers().ShouldBe(LuiTriggerState.Current);
    }

    [Fact]
    public void CreateTriggers_never_throws_because_the_triggers_exist()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);

        for (var call = 0; call < 3; call++)
        {
            tags.CreateTriggers();
        }

        tags.Triggers().ShouldBe(LuiTriggerState.Current);
        StoredTriggers(database).Count.ShouldBe(3);
    }

    [Fact]
    public void Create_of_a_linked_index_installs_no_triggers()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "vegan", 5), (2, "kuchen", 3));
        using var catalog = database.Open();

        var tags = catalog.Create(LinkedTags);
        _ = catalog.Create(LinkedTags);   // and opening it again installs none either

        StoredTriggers(database).ShouldBeEmpty();
        tags.Triggers().ShouldBe(LuiTriggerState.None);
        tags.Count().ShouldBe(0, "Create syncs nothing");
        tags.Pending().ShouldBe(0);
    }

    [Fact]
    public void Create_of_a_linked_index_over_a_missing_table_names_the_index_and_creates_nothing()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();

        var exception = Should.Throw<LuiLinkedTableException>(() => catalog.Create(LinkedTags));

        exception.Message.ShouldContain("'tags'");
        exception.Message.ShouldContain("tag");
        database.Scalar<long>("SELECT count(*) FROM lui_meta").ShouldBe(0);
        database.Scalar<long>("SELECT count(*) FROM sqlite_master WHERE name = 'lui_tags_entries'").ShouldBe(0);
    }

    [Fact]
    public void CreateTriggers_goes_through_the_guard_of_the_handle()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        using var catalog = database.Open();
        using var other = database.Open();
        var tags = catalog.Create(LinkedTags);

        // another process drops the index: the handle fails with the exception of the guard, and installs nothing
        other.DropIndex("tags").ShouldBeTrue();

        Should.Throw<LuiIndexNotFoundException>(() => tags.CreateTriggers()).IndexName.ShouldBe("tags");
        StoredTriggers(database).ShouldBeEmpty();
    }

    [Fact]
    public void CreateTriggers_of_an_index_that_was_created_again_with_another_definition_is_a_mismatch()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        using var catalog = database.Open();
        using var other = database.Open();
        var tags = catalog.Create(LinkedTags);
        other.DropIndex("tags").ShouldBeTrue();
        _ = other.Create(new LuiLinkedIndexDefinition<long>("tags", index => index.SingleWord().LinkTo("tag", "id", "slug")));

        // the drop and the create happened before the handle's next operation: it sees another definition, not a quiet success
        Should.Throw<LuiDefinitionMismatchException>(() => tags.CreateTriggers()).IndexName.ShouldBe("tags");
        StoredTriggers(database).ShouldBeEmpty();
    }

    [Fact]
    public void CreateTriggers_on_a_read_only_catalog_does_nothing_when_current_and_is_refused_when_it_would_write()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        using (var writer = database.Open())
        {
            writer.Create(LinkedTags).CreateTriggers();
        }

        using var reader = LuiCatalog.OpenReadOnly(database.FilePath);
        var tags = reader.Index(LinkedTags);
        tags.Triggers().ShouldBe(LuiTriggerState.Current);
        Should.NotThrow(() => tags.CreateTriggers());   // there is nothing to write

        Run(database, "DROP TRIGGER lui_tags_after_delete;");
        tags.Triggers().ShouldBe(LuiTriggerState.Stale);
        Should.Throw<LuiReadOnlyException>(() => tags.CreateTriggers()).Message.ShouldContain("'tags'");
    }
}
