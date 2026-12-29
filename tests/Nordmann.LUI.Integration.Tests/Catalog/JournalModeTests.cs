using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Nordmann.LUI.Integration.Tests.Linked;
using Shouldly;

namespace Nordmann.LUI.Integration.Tests.Catalog;

/// <summary>
/// The journal mode of the file of a catalogue (issue #183, ADR-0066, ADR-0068): LUI sets a file it creates up in
/// write-ahead logging, and a file that is there keeps the mode it has — in either order the application and LUI set
/// the file up in. The first test is the ground the others stand on: the one file holds an <c>Embedded</c> and a
/// <c>Linked</c> index and the table of the application side by side.
/// </summary>
public sealed class JournalModeTests
{
    [Fact]
    public void An_embedded_and_a_linked_index_answer_in_one_catalogue_and_the_file_holds_both_and_the_table_of_the_application()
    {
        using var database = new TestDatabase();
        Application(database);
        LinkedTable.Insert(database, (1, "vegan", 3), (2, "veggie", 1));

        using (var catalog = LuiCatalog.OpenOrCreate(database.FilePath))
        {
            catalog.Create(new LuiIndexDefinition<long>("labels", index => index.SingleWord())).Upsert(1, "vegetarisch");
            var tags = LinkedTable.Tags(catalog);
            tags.Sync();

            catalog.Index(new LuiIndexDefinition<long>("labels", index => index.SingleWord())).Search("vegetar").Hits.ShouldHaveSingleItem();
            tags.Search("veg").Hits.Count.ShouldBe(2, "the linked index answers from the table of the application");
        }

        database.ClearPool();

        var tables = TablesOf(database);
        tables.Contains("lui_meta", StringComparer.Ordinal).ShouldBeTrue("the meta table of the catalogue");
        tables.ShouldContain(name => name.StartsWith("lui_labels_content", StringComparison.Ordinal), "the tables of the embedded index");
        tables.ShouldContain(name => name.StartsWith("lui_tags", StringComparison.Ordinal), "the tables of the linked index");
        tables.Contains("tag", StringComparer.Ordinal).ShouldBeTrue("the table of the application, beside the tables of LUI");
        tables.Contains("lui_labels_content", StringComparer.Ordinal).ShouldBeTrue("the embedded index owns its content table");

        Directory.GetFiles(Path.GetDirectoryName(database.FilePath)!, Path.GetFileName(database.FilePath) + "*")
            .Where(path => !path.EndsWith("-wal", StringComparison.Ordinal) && !path.EndsWith("-shm", StringComparison.Ordinal))
            .ShouldHaveSingleItem("a catalogue is one file");
    }

    [Fact]
    public void LUI_sets_up_a_new_file_in_write_ahead_logging_and_the_application_that_comes_after_does_not_change_it()
    {
        using var database = new TestDatabase();

        using (var catalog = LuiCatalog.OpenOrCreate(database.FilePath))
        {
            catalog.Create(new LuiIndexDefinition<long>("labels", index => index.SingleWord())).Upsert(1, "vegan");
        }

        database.ClearPool();
        database.Scalar<string>("PRAGMA journal_mode").ShouldBe("wal", "OpenOrCreate set up a file with an empty schema");

        Application(database);
        database.ClearPool();

        database.Scalar<string>("PRAGMA journal_mode").ShouldBe("wal", "the table of the application does not change the mode");
    }

    [Fact]
    public void A_file_that_is_already_there_keeps_its_mode_even_if_it_is_empty()
    {
        // ADR-0066, section 4 (2026-11-18): WAL only when OpenOrCreate creates the file itself — not when the schema is empty
        using var database = new TestDatabase();
        File.WriteAllBytes(database.FilePath, []);

        using (var catalog = LuiCatalog.OpenOrCreate(database.FilePath))
        {
            catalog.Create(new LuiIndexDefinition<long>("labels", index => index.SingleWord())).Upsert(1, "vegan");
        }

        database.ClearPool();
        database.Scalar<string>("PRAGMA journal_mode").ShouldBe("delete", "an empty file that is there has the mode it has — the rollback journal");
    }

    [Fact]
    public void A_file_that_the_application_set_up_first_keeps_its_mode_when_LUI_comes_after()
    {
        using var database = new TestDatabase();
        Application(database);
        database.ClearPool();
        database.Scalar<string>("PRAGMA journal_mode").ShouldBe("delete", "the application's own file, the default mode");

        using (var catalog = LuiCatalog.OpenOrCreate(database.FilePath))
        {
            catalog.Create(new LuiIndexDefinition<long>("labels", index => index.SingleWord())).Upsert(1, "vegan");
            LinkedTable.Tags(catalog);
        }

        database.ClearPool();
        database.Scalar<string>("PRAGMA journal_mode").ShouldBe("delete", "a file with tables keeps its mode");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_later_Open_writes_nothing_and_does_not_change_the_journal_mode_of_the_file_of_the_application(bool applicationFirst)
    {
        using var database = new TestDatabase();
        if (applicationFirst)
        {
            Application(database);
        }

        using (var catalog = LuiCatalog.OpenOrCreate(database.FilePath))
        {
            catalog.Create(new LuiIndexDefinition<long>("labels", index => index.SingleWord())).Upsert(1, "vegan");
        }

        if (!applicationFirst)
        {
            Application(database);
        }

        database.ClearPool();
        var mode = database.Scalar<string>("PRAGMA journal_mode");
        database.ClearPool(); // Windows: a pooled connection keeps the file open, and the hash could not read it
        var before = Hash(database);

        using (var catalog = LuiCatalog.Open(database.FilePath))
        {
            catalog.Index(new LuiIndexDefinition<long>("labels", index => index.SingleWord())).Search("vegan").Hits.ShouldHaveSingleItem();
        }

        database.ClearPool();
        Hash(database).ShouldBe(before, "Open writes nothing");
        database.Scalar<string>("PRAGMA journal_mode").ShouldBe(mode, "Open does not switch the mode of the file of the application");
        database.ClearPool();
    }

    /// <summary>The application sets up its table.</summary>
    private static void Application(TestDatabase database)
    {
        using var connection = database.Connect();
        using var command = connection.CreateCommand();
        command.CommandText = LinkedTable.Table;
        command.ExecuteNonQuery();
    }

    private static List<string> TablesOf(TestDatabase database)
    {
        using var connection = database.Connect();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name;";
        using var reader = command.ExecuteReader();
        var names = new List<string>();
        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    private static string Hash(TestDatabase database) =>
        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(database.FilePath)));

    [Fact]
    public void Open_puts_the_database_into_wal_mode()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();

        database.Scalar<string>("PRAGMA journal_mode").ShouldBe("wal");
    }

    // review of pull request 6, B6: the journal mode — and ADR-0066
    [Fact]
    public void A_database_with_tables_keeps_its_journal_mode()
    {
        using var database = new TestDatabase();
        using (var connection = database.Connect())
        {
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA journal_mode = DELETE; CREATE TABLE app(id INTEGER PRIMARY KEY);";
            command.ExecuteNonQuery();
        }

        using var catalog = database.Open();
        var tags = catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord()));
        tags.Upsert(1, "vegan", 5);

        database.Scalar<string>("PRAGMA journal_mode").ShouldBe("delete", "a file with tables keeps its mode");
        tags.Query("vegan").Execute().Hits.Count.ShouldBe(1);
    }

    // ADR-0066: the journal mode is set once, when LUI creates the file
    [Fact]
    public void OpenOrCreate_puts_a_file_it_creates_into_wal_mode()
    {
        using var database = new TestDatabase();

        using var catalog = LuiCatalog.OpenOrCreate(database.FilePath);

        database.Scalar<string>("PRAGMA journal_mode").ShouldBe("wal");
    }

    // ADR-0066: a file that is there keeps its mode — even when it is empty
    [Fact]
    public void OpenOrCreate_keeps_the_mode_of_a_file_that_is_there_even_when_it_is_empty()
    {
        using var database = new TestDatabase();
        File.WriteAllBytes(database.FilePath, []);

        using var catalog = LuiCatalog.OpenOrCreate(database.FilePath);

        database.Scalar<string>("PRAGMA journal_mode").ShouldBe("delete", "LUI did not create the file, so it leaves the mode");
        catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord())).Upsert(1, "vegan");
    }

    [Fact]
    public void Open_keeps_the_mode_of_the_file_it_opens()
    {
        using var database = new TestDatabase();
        database.PrepareWithATable();
        using (var setUp = LuiCatalog.OpenOrCreate(database.FilePath))
        {
            setUp.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord()));
        }

        using (var catalog = LuiCatalog.Open(database.FilePath))
        {
            catalog.Index(new LuiIndexDefinition<long>("tags", index => index.SingleWord())).Upsert(1, "vegan");
        }

        database.Scalar<string>("PRAGMA journal_mode").ShouldBe("delete", "Open never sets the journal mode");
    }
}
