using Shouldly;

namespace Nordmann.LUI.Integration.Tests.Catalog;

/// <summary>
/// The LUI format version (ADR-0073, issue #270): format 3 is the format of 0.5.0, 0.6.0, 0.7.0, 0.7.1, 0.8.0 and 0.9.0 (ADR-0081), and a file of another format is rejected
/// when the catalog is <b>opened</b> — not with a misleading "another definition" when the first index is used. The format
/// is <c>lui_meta.schema_version</c>, not SQLite's own schema counter. 0.5.0, 0.6.0, 0.7.0, 0.7.1, 0.8.0 and 0.9.0 do not read the files of 0.3.0 (format 1) and of 0.4.0
/// (format 2), and migrate nothing (#258, ADR-0081).
/// </summary>
public sealed class FormatVersionTests
{
    [Fact]
    public void A_new_index_is_written_in_format_3()
    {
        using var database = new TestDatabase();
        using (var catalog = database.Open())
        {
            catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord()));
        }

        database.Scalar<long>("SELECT schema_version FROM lui_meta WHERE index_name = 'tags';").ShouldBe(3);
    }

    [Theory]
    [InlineData("Open")]
    [InlineData("OpenReadOnly")]
    [InlineData("OpenOrCreate")]
    public void A_file_of_format_1_is_rejected_on_open_with_the_message(string way)
    {
        using var database = AFileOfFormat(1);

        var exception = Should.Throw<LuiFormatException>(() => OpenWay(way, database.FilePath));

        exception.Message.ShouldBe(
            $"The file '{Path.GetFileName(database.FilePath)}' was written by LUI 0.3.0 (format 1); this version reads format 3. Recreate the indexes.");
        exception.FoundFormat.ShouldBe(1);
        exception.SupportedFormat.ShouldBe(3);
        exception.Path.ShouldBe(Path.GetFullPath(database.FilePath));
        exception.ShouldBeAssignableTo<LuiException>();
        exception.ShouldNotBeAssignableTo<LuiDefinitionMismatchException>();
    }

    [Theory]
    [InlineData("Open")]
    [InlineData("OpenReadOnly")]
    [InlineData("OpenOrCreate")]
    public void A_file_of_0_4_0_is_rejected_on_open_with_the_message(string way)
    {
        // ADR-0081: format 3 adds the fingerprint of the texts to the table of a linked index — and LUI migrates no file. A file that 0.4.0
        // wrote on after 0.5.0 would carry a fingerprint 0.4.0 did not keep, and a sync would take a changed text for an unchanged one
        using var database = AFileOfFormat(2);

        var exception = Should.Throw<LuiFormatException>(() => OpenWay(way, database.FilePath));

        exception.Message.ShouldBe(
            $"The file '{Path.GetFileName(database.FilePath)}' was written by LUI 0.4.0 (format 2); this version reads format 3. Recreate the indexes.");
        exception.FoundFormat.ShouldBe(2);
        exception.SupportedFormat.ShouldBe(3);
    }

    [Fact]
    public void A_file_of_an_early_build_of_0_4_0_is_rejected_as_a_file_of_0_4_0()
    {
        // the early builds of 0.4.0 wrote format 2 without the columns of the state and of the sync (ADR-0077): the format says enough
        using var database = AFileOfFormat(2);
        Run(database, "ALTER TABLE lui_meta DROP COLUMN needs_initial_sync;");

        var exception = Should.Throw<LuiFormatException>(() => LuiCatalog.Open(database.FilePath));

        exception.Message.ShouldContain("was written by LUI 0.4.0 (format 2)");
        exception.FoundFormat.ShouldBe(2);
    }

    [Theory]
    [InlineData("Open", 4)]
    [InlineData("OpenReadOnly", 4)]
    [InlineData("OpenOrCreate", 99)]
    public void A_file_of_a_newer_format_is_rejected_on_open(string way, int format)
    {
        using var database = AFileOfFormat(format);

        var exception = Should.Throw<LuiFormatException>(() => OpenWay(way, database.FilePath));

        exception.Message.ShouldBe(
            $"The file '{Path.GetFileName(database.FilePath)}' was written by a newer version of LUI (format {format}); this version reads format 3. "
            + "Open it with the version that wrote it, or recreate the indexes.");
        exception.FoundFormat.ShouldBe(format);
        exception.SupportedFormat.ShouldBe(3);
    }

    [Theory]
    [InlineData("Open")]
    [InlineData("OpenReadOnly")]
    [InlineData("OpenOrCreate")]
    public void A_file_of_the_format_without_the_state_column_is_rejected_on_open(string way)
    {
        // #272, ADR-0077: a file of the format whose lui_meta lacks the column needs_initial_sync was written by no release. It is refused
        // when the catalog opens, with a clear exception — not with a SQLite error at the first read or write of the state
        using var database = new TestDatabase();
        using (var catalog = database.Open())
        {
            catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord()));
        }

        Run(database, "ALTER TABLE lui_meta DROP COLUMN needs_initial_sync;");

        var exception = Should.Throw<LuiFormatException>(() => OpenWay(way, database.FilePath));

        exception.Message.ShouldBe(
            $"The file '{Path.GetFileName(database.FilePath)}' was not written by a release of LUI: its table 'lui_meta' has no column "
            + "'needs_initial_sync' of format 3. Recreate the indexes.");
        exception.FoundFormat.ShouldBe(3);
        exception.SupportedFormat.ShouldBe(3);
    }

    [Theory]
    [InlineData("Open")]
    [InlineData("OpenReadOnly")]
    [InlineData("OpenOrCreate")]
    public void A_catalog_of_0_3_0_without_an_index_still_opens_and_its_first_create_adds_the_state_column(string way)
    {
        // review of #290, round 2: a lui_meta of 0.3.0 with no row has no format to reject (#270), and the check of the state column
        // must not turn it into an "early build" — also after its last index was dropped. The column is added by the first Create, in its own transaction
        using var database = new TestDatabase();
        Run(database, Linked.LinkedTable.Table);
        Run(
            database,
            "CREATE TABLE lui_meta (index_name TEXT PRIMARY KEY, kind TEXT NOT NULL, source TEXT NOT NULL, definition TEXT NOT NULL, "
            + "schema_version INTEGER NOT NULL, created_at TEXT NOT NULL);");
        using (var catalog = OpenWay(way, database.FilePath))
        {
            if (string.Equals(way, "OpenReadOnly", StringComparison.Ordinal))
            {
                return;
            }

            var tags = catalog.Create(new LuiLinkedIndexDefinition<long>("tags", index => index.SingleWord().LinkTo("tag", "id", "name")));
            _ = catalog.Create(new LuiIndexDefinition<long>("embedded", index => index.SingleWord()));

            tags.NeedsInitialSync.ShouldBeTrue();
            tags.Sync();
            tags.NeedsInitialSync.ShouldBeFalse();
        }

        using var reopened = LuiCatalog.Open(database.FilePath);
        reopened.Index(new LuiLinkedIndexDefinition<long>("tags", index => index.SingleWord().LinkTo("tag", "id", "name"))).NeedsInitialSync.ShouldBeFalse();
    }

    [Theory]
    [InlineData("Open", "sync_generation")]
    [InlineData("OpenReadOnly", "sync_lease_owner")]
    [InlineData("OpenOrCreate", "sync_lease_expires")]
    public void A_file_of_the_format_without_a_column_of_the_sync_is_rejected_on_open(string way, string column)
    {
        // #271, ADR-0077: the same for the generation of the sync and its lease — the file is refused when the catalog opens, naming the
        // column that is missing
        using var database = new TestDatabase();
        using (var catalog = database.Open())
        {
            catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord()));
        }

        Run(database, $"ALTER TABLE lui_meta DROP COLUMN {column};");

        var exception = Should.Throw<LuiFormatException>(() => OpenWay(way, database.FilePath));

        exception.Message.ShouldContain(column);
        exception.Message.ShouldContain(Path.GetFileName(database.FilePath));
        exception.Message.ShouldContain("Recreate the indexes");
        exception.FoundFormat.ShouldBe(3);
        exception.SupportedFormat.ShouldBe(3);
    }

    [Fact]
    public void A_file_with_every_column_of_the_sync_missing_names_the_first_one()
    {
        using var database = new TestDatabase();
        using (var catalog = database.Open())
        {
            catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord()));
        }

        Run(database, "ALTER TABLE lui_meta DROP COLUMN sync_generation; ALTER TABLE lui_meta DROP COLUMN sync_lease_owner; ALTER TABLE lui_meta DROP COLUMN sync_lease_expires;");

        Should.Throw<LuiFormatException>(() => LuiCatalog.Open(database.FilePath)).Message.ShouldContain("sync_generation");
    }

    [Fact]
    public void The_first_create_in_a_catalog_of_0_3_0_adds_every_column_of_the_state_and_the_sync()
    {
        using var database = new TestDatabase();
        Run(
            database,
            "CREATE TABLE lui_meta (index_name TEXT PRIMARY KEY, kind TEXT NOT NULL, source TEXT NOT NULL, definition TEXT NOT NULL, "
            + "schema_version INTEGER NOT NULL, created_at TEXT NOT NULL);");
        using (var catalog = database.Open())
        {
            catalog.Create(new LuiIndexDefinition<long>("embedded", index => index.SingleWord()));
        }

        database.Scalar<string>("SELECT group_concat(name, ',') FROM (SELECT name FROM pragma_table_info('lui_meta') ORDER BY cid)")
            .ShouldBe("index_name,kind,source,definition,schema_version,created_at,needs_initial_sync,sync_generation,sync_lease_owner,sync_lease_expires");
        using var reopened = LuiCatalog.Open(database.FilePath);
    }

    [Fact]
    public void A_file_with_one_index_of_another_format_is_rejected_as_a_whole()
    {
        using var database = new TestDatabase();
        using (var catalog = database.Open())
        {
            catalog.Create(
                new LuiIndexDefinition<long>("first", index => index.SingleWord()),
                new LuiIndexDefinition<long>("second", index => index.SingleWord()));
        }

        Run(database, "UPDATE lui_meta SET schema_version = 1 WHERE index_name = 'second';");

        Should.Throw<LuiFormatException>(() => LuiCatalog.Open(database.FilePath)).FoundFormat.ShouldBe(1);
    }

    [Fact]
    public void The_rejection_writes_nothing_and_leaves_the_file_as_it_was()
    {
        using var database = AFileOfFormat(1);
        var before = database.Scalar<string>("SELECT group_concat(index_name || ':' || schema_version || ':' || definition, '|') FROM lui_meta;");

        Should.Throw<LuiFormatException>(() => LuiCatalog.OpenOrCreate(database.FilePath));
        Should.Throw<LuiFormatException>(() => LuiCatalog.Open(database.FilePath));

        File.Exists(database.FilePath).ShouldBeTrue("a file that LUI did not create is not deleted");
        database.Scalar<string>("SELECT group_concat(index_name || ':' || schema_version || ':' || definition, '|') FROM lui_meta;").ShouldBe(before);
    }

    [Fact]
    public void The_format_is_checked_when_the_catalog_opens_not_when_an_index_is_used()
    {
        using var database = AFileOfFormat(1);

        // the call that used to say "another definition" for the first index is not reached: the catalog does not open
        Should.Throw<LuiFormatException>(() => LuiCatalog.Open(database.FilePath));
    }

    [Fact]
    public void A_catalog_without_an_index_has_no_format_to_reject_and_a_file_of_the_current_format_opens()
    {
        using var database = new TestDatabase();
        database.Open().Dispose();

        Should.NotThrow(() => LuiCatalog.Open(database.FilePath).Dispose());

        using (var catalog = database.Open())
        {
            catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord()));
        }

        Should.NotThrow(() => LuiCatalog.Open(database.FilePath).Dispose());
        Should.NotThrow(() => LuiCatalog.OpenReadOnly(database.FilePath).Dispose());
        Should.NotThrow(() => LuiCatalog.OpenOrCreate(database.FilePath).Dispose());
    }

    [Fact]
    public void An_index_of_another_format_that_appears_after_the_open_is_still_a_mismatch_of_that_index()
    {
        // the check at open is the front door; an index that is read from a file that changed under an open catalog keeps its own check.
        // A change of a definition comes with a change of the schema of the file — here the table of another version, created
        // beside — and the catalog notices it at the schema counter (ADR-0075): the handle's first operation throws
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord()));
        Run(database, "UPDATE lui_meta SET schema_version = 1 WHERE index_name = 'tags'; CREATE TABLE written_by_another_version(id INTEGER PRIMARY KEY);");

        var exception = Should.Throw<LuiDefinitionMismatchException>(
            () => catalog.Index(new LuiIndexDefinition<long>("tags", index => index.SingleWord())).Count());

        exception.IndexName.ShouldBe("tags");
        exception.Message.ShouldContain("format 1");
        exception.Message.ShouldContain("format 3");
        exception.Message.ShouldNotContain("schema version", Case.Insensitive);
    }

    private static LuiCatalog OpenWay(string way, string path) => way switch
    {
        "Open" => LuiCatalog.Open(path),
        "OpenReadOnly" => LuiCatalog.OpenReadOnly(path),
        _ => LuiCatalog.OpenOrCreate(path),
    };

    /// <summary>A file with an index whose row says <paramref name="format"/> — the one place that writes <c>lui_meta</c> by hand, to stand for a file of another version.</summary>
    private static TestDatabase AFileOfFormat(int format)
    {
        var database = new TestDatabase();
        using (var catalog = database.Open())
        {
            catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord())).Upsert(1, "vegan");
        }

        Run(database, $"UPDATE lui_meta SET schema_version = {format};");
        return database;
    }

    private static void Run(TestDatabase database, string sql)
    {
        using var connection = database.Connect();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
