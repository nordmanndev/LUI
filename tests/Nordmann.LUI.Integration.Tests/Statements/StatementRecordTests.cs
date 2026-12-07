using System.Reflection;
using Nordmann.LUI.Schema;
using Shouldly;

namespace Nordmann.LUI.Integration.Tests.Statements;

/// <summary>
/// Every statement LUI runs against an index, with its query plan, is a file in the repository (issue #330): one per shape of an index —
/// embedded single-word and multi-word, linked with whole-number and with text keys. A test runs every operation of the public API once
/// against a real file, takes down what LUI ran, and holds it against the file. A statement that changes, a plan that changes and a
/// statement that is new all show as a difference in a pull request — in the file, where a reviewer reads it, and not in a benchmark
/// weeks later.
/// </summary>
/// <remarks>
/// The files are recorded anew with <c>LUI_RECORD_STATEMENTS=1</c> (docs/testing.md), never by a run that fails. The wording of a plan
/// belongs to the SQLite the provider brings: an update of the provider may change the files, and the difference is read before they
/// are recorded anew.
/// </remarks>
public sealed class StatementRecordTests
{
    /// <summary>Few hits: the hits statement has one parameter per hit, and three say as much as twenty.</summary>
    private static readonly LuiQueryOptions ThreeHits = new() { MaxResults = 3 };

    private static readonly LuiSyncOptions SmallBatches = new() { BatchSize = 10 };

    [Fact]
    public void The_statements_of_an_embedded_single_word_index_are_the_recorded_ones() =>
        Compare(
            "embedded-single-word",
            Embedded(
                multiWord: false,
                "The statements of an embedded single-word index",
                "An index `tags` with keys of the type `long` and a payload, created with `SingleWord()`."));

    [Fact]
    public void The_statements_of_an_embedded_multi_word_index_are_the_recorded_ones() =>
        Compare(
            "embedded-multi-word",
            Embedded(
                multiWord: true,
                "The statements of an embedded multi-word index",
                "An index `tags` with keys of the type `long` and a payload, created with `MultiWord()`."));

    [Fact]
    public void The_statements_of_a_linked_index_with_whole_number_keys_are_the_recorded_ones() =>
        Compare(
            "linked-whole-number-keys",
            Linked(
                "INTEGER",
                row => (long)row,
                "The statements of a linked index with whole-number keys",
                "An index `tags` over the table `tag` of the application (`id INTEGER PRIMARY KEY`), with a weight, a priority and one payload column."));

    [Fact]
    public void The_statements_of_a_linked_index_with_text_keys_are_the_recorded_ones() =>
        Compare(
            "linked-text-keys",
            Linked(
                "TEXT",
                row => $"k{row:D4}",
                "The statements of a linked index with text keys",
                "An index `tags` over the table `tag` of the application (`id TEXT PRIMARY KEY`), with a weight, a priority and one payload column."));

    private static string Embedded(bool multiWord, string heading, string about)
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var record = new StatementRecord();
        catalog.Database.CommandCounter = record.Counter;
        var definition = new LuiIndexDefinition<long, Chip>("tags", index => (multiWord ? index.MultiWord() : index.SingleWord()).TypoTolerance());

        var tags = record.Run("Create the index", () => catalog.Create(definition));
        record.Run("Create the index again: it is there", () => catalog.Create(definition));

        record.Run("Upsert: a new entry", () => tags.Upsert(Entry(1, "Apfelkuchen", weight: 5)));
        record.Run("Upsert: an entry that is there", () => tags.Upsert(Entry(1, "Apfelkuchen mit Sahne", weight: 5)));
        record.Run("UpdateWeight", () => tags.UpdateWeight(1, 9)).ShouldBeTrue();
        record.Run("UpdatePriority", () => tags.UpdatePriority(1, LuiPriority.High)).ShouldBeTrue();
        record.Run("Remove", () => tags.Remove(1)).ShouldBeTrue();
        record.Run("UpsertMany", () => tags.UpsertMany(Entries(1, 30))).ShouldBe(30);

        Reads(record, tags);

        record.Run("Sync: the entries of the index, unchanged", () => tags.Sync(Entries(1, 30))).Unchanged.ShouldBe(30);
        var report = record.Run("Sync: an entry changed, one is new, one is gone", () => tags.Sync([.. Entries(2, 30).Select(Changed), Entry(31, "Zimtschnecke", 1)]));
        (report.Changed, report.Added, report.Removed).ShouldBe((1, 1, 1));

        record.Run("Check", () => tags.Check()).IsHealthy.ShouldBeTrue();
        record.Run("Check against a set of entries", () => tags.Check(Entries(1, 30))).IsHealthy.ShouldBeFalse("the index is not these entries any more");
        record.Run("CheckPayloads", () => tags.CheckPayloads());
        record.Run("Optimize", () => tags.Optimize());
        record.Run("Rebuild", () => tags.Rebuild());

        record.Run("LuiCatalog.Indexes", () => catalog.Indexes());
        record.Run("LuiCatalog.Initialize", () => catalog.Initialize());
        var source = new EmbeddedSource("tags", StoredDefinition(database));
        record.Run("LuiCatalog.DropIndex", () => catalog.DropIndex("tags")).ShouldBeTrue();

        EveryStatementOfTheSourceRan(source, record);

        record.OutsideAnOperation.ShouldBeEmpty("every statement belongs to an operation of the record");
        return record.Render(heading, about);

        static LuiEntry<long, Chip> Changed(LuiEntry<long, Chip> entry) =>
            entry.Key == 7 ? new LuiEntry<long, Chip>(7, "Birnenkuchen", entry.Payload) { Weight = entry.Weight } : entry;
    }

    private static string Linked<TKey>(string keyType, Func<int, TKey> key, string heading, string about)
        where TKey : notnull
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        Application(
            database,
            $"CREATE TABLE tag (id {keyType} PRIMARY KEY, name TEXT, usage_count INTEGER NOT NULL DEFAULT 0, priority INTEGER, slug TEXT);");
        for (var row = 1; row <= 30; row++)
        {
            Application(database, $"INSERT INTO tag(id, name, usage_count, slug) VALUES ({Literal(key(row))}, 'Apfelkuchen {row}', {row}, 'slug-{row}');");
        }

        // a row without a text: a sync reaches it and indexes nothing for it
        Application(database, $"INSERT INTO tag(id, name) VALUES ({Literal(key(40))}, NULL);");

        var record = new StatementRecord();
        catalog.Database.CommandCounter = record.Counter;
        var definition = new LuiLinkedIndexDefinition<TKey, string>(
            "tags",
            index => index.SingleWord().LinkTo("tag", "id", "name", weight: "usage_count", priority: "priority").WithPayload(["slug"], row => row.GetString("slug")).TypoTolerance());

        var tags = record.Run("Create the index", () => catalog.Create(definition));
        record.Run("Create the index again: it is there", () => catalog.Create(definition));
        record.Run("NeedsInitialSync", () => tags.NeedsInitialSync).ShouldBeTrue();

        Syncs(record, database, tags, key);
        Outbox(record, database, catalog, tags, key);
        Reads(record, tags);

        record.Run("Check", () => tags.Check()).IsHealthy.ShouldBeTrue();
        record.Run("Optimize", () => tags.Optimize());

        record.Run("LuiCatalog.Indexes", () => catalog.Indexes());
        record.Run("LuiCatalog.Initialize", () => catalog.Initialize());
        record.Run("DropTriggers", () => tags.DropTriggers());
        var source = LinkedSource.For("tags", StoredDefinition(database));
        record.Run("LuiCatalog.DropIndex", () => catalog.DropIndex("tags", dropTriggers: true)).ShouldBeTrue();

        EveryStatementOfTheSourceRan(source, record);

        record.OutsideAnOperation.ShouldBeEmpty("every statement belongs to an operation of the record");
        return record.Render(heading, about);
    }

    /// <summary>The syncs and the refreshes of a linked index: the application changes its table, and tells the index.</summary>
    private static void Syncs<TKey>(StatementRecord record, TestDatabase database, LuiLinkedIndex<TKey, string> tags, Func<int, TKey> key)
        where TKey : notnull
    {
        var first = record.Run("Sync: the first, in batches of ten rows", () => tags.Sync(SmallBatches));
        (first.Indexed, first.WithoutText).ShouldBe((30, 1));
        record.Run("Sync: the table did not change", () => tags.Sync(SmallBatches)).Removed.ShouldBe(0);
        Application(database, $"UPDATE tag SET name = 'Birnenkuchen' WHERE id = {Literal(key(7))};");
        Application(database, $"INSERT INTO tag(id, name, usage_count, slug) VALUES ({Literal(key(31))}, 'Zimtschnecke', 1, 'slug-31');");
        Application(database, $"DELETE FROM tag WHERE id = {Literal(key(30))};");
        record.Run("Sync: a row changed, one is new, one is gone", () => tags.Sync(SmallBatches)).Removed.ShouldBe(1);

        Application(database, $"UPDATE tag SET name = 'Kirschkuchen' WHERE id = {Literal(key(8))};");
        record.Run("Refresh: a row that changed", () => tags.Refresh(key(8))).ShouldBeTrue();
        Application(database, $"DELETE FROM tag WHERE id = {Literal(key(9))};");
        record.Run("Refresh: a row that is gone", () => tags.Refresh(key(9))).ShouldBeFalse();
        record.Run("RefreshMany", () => tags.RefreshMany([key(1), key(2), key(3)])).ShouldBe(3);
    }

    /// <summary>The triggers of a linked index and the outbox they fill.</summary>
    private static void Outbox<TKey>(StatementRecord record, TestDatabase database, LuiCatalog catalog, LuiLinkedIndex<TKey, string> tags, Func<int, TKey> key)
        where TKey : notnull
    {
        record.Run("Triggers: none", () => tags.Triggers()).ShouldBe(LuiTriggerState.None);
        record.Run("CreateTriggers", () => tags.CreateTriggers());
        record.Run("Triggers: the current ones", () => tags.Triggers()).ShouldBe(LuiTriggerState.Current);
        Application(database, $"UPDATE tag SET usage_count = 99 WHERE id = {Literal(key(10))};");
        Application(database, $"DELETE FROM tag WHERE id = {Literal(key(11))};");
        record.Run("Pending", () => tags.Pending()).ShouldBe(2);
        record.Run("ApplyPending", () => tags.ApplyPending()).ShouldBe(2);
        Application(database, $"UPDATE tag SET usage_count = 98 WHERE id = {Literal(key(12))};");
        record.Run("LuiCatalog.ApplyPending", () => catalog.ApplyPending()).ShouldBe(1);
    }

    /// <summary>The read side, which both sources share: the count, the three paths of a query and the typo dictionary.</summary>
    private static void Reads<TKey, TPayload>(StatementRecord record, LuiIndex<TKey, TPayload> tags)
        where TKey : notnull
        where TPayload : notnull
    {
        record.Run("Count", () => tags.Count()).ShouldBeGreaterThan(20);
        record.Run("Search: one character", () => tags.Search("a", ThreeHits)).Hits.Count.ShouldBe(3);
        record.Run("Search: two characters", () => tags.Search("ap", ThreeHits)).Hits.Count.ShouldBe(3);
        record.Run("Search: three characters and more", () => tags.Search("apfel", ThreeHits)).Hits.Count.ShouldBe(3);
        record.Run("Search: no hit", () => tags.Search("zzzzz", ThreeHits)).Hits.ShouldBeEmpty();
        record.Run("WarmUpTypoDictionary", () => tags.WarmUpTypoDictionary());
        tags.TypoDictionaryState.ShouldBe(LuiTypoDictionaryState.Current);
        var corrected = record.Run("Search: a typo that is corrected", () => tags.Search("apfle", ThreeHits));
        corrected.CorrectedQuery.ShouldNotBeNull();
        corrected.Hits.Count.ShouldBe(3);
        record.Run("RebuildTypoDictionary", () => tags.RebuildTypoDictionary());
    }

    /// <summary>
    /// The record is complete: every statement the content source of the index offers as a property was run by an operation. A statement
    /// that is added to a source for an operation this test does not run fails here, and not as a gap nobody sees. (A statement that
    /// takes arguments is a method, and is in the record through the operation that runs it.)
    /// </summary>
    private static void EveryStatementOfTheSourceRan(ContentSource source, StatementRecord record)
    {
        var statements = source.GetType()
            .GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(property => property.PropertyType == typeof(string) && property.Name.EndsWith("Sql", StringComparison.Ordinal))
            .OrderBy(property => property.Name, StringComparer.Ordinal)
            .ToArray();
        statements.Length.ShouldBeGreaterThan(5, "the statements of a source are its properties that end in 'Sql'");

        var missing = new List<string>();
        foreach (var property in statements)
        {
            if (property.GetValue(source) is string sql && record.NotRun(sql) is { Count: > 0 } notRun)
            {
                missing.Add($"{source.GetType().Name}.{property.Name}: {string.Join(" ", notRun)}");
            }
        }

        missing.ShouldBeEmpty("no operation of this test runs these statements: add the operation that does, so that they are in the record");
    }

    /// <summary>The definition of the index <c>tags</c> as the file stores it — what the runtime builds its content source from.</summary>
    private static IndexDefinition StoredDefinition(TestDatabase database) =>
        IndexDefinition.FromJson(database.Scalar<string>("SELECT definition FROM lui_meta WHERE index_name = 'tags';"))!;

    private static LuiEntry<long, Chip> Entry(long key, string text, int weight) => new(key, text, new Chip($"chip-{key}")) { Weight = weight };

    private static List<LuiEntry<long, Chip>> Entries(int from, int to) =>
        [.. Enumerable.Range(from, to - from + 1).Select(row => Entry(row, $"Apfelkuchen {row}", row))];

    private static string Literal<TKey>(TKey key)
        where TKey : notnull =>
        key is string text ? $"'{text}'" : Convert.ToString(key, System.Globalization.CultureInfo.InvariantCulture)!;

    /// <summary>A statement of the application, on a connection of its own: it is not LUI's, and the record does not see it.</summary>
    private static void Application(TestDatabase database, string sql)
    {
        using var connection = database.Connect();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>Holds what was recorded against the file of the repository, or writes the file when the switch says so.</summary>
    private static void Compare(string name, string recorded)
    {
        var path = Path.Combine(Repository.RootPath, "tests", "Nordmann.LUI.Integration.Tests", "Statements", "Recorded", name + ".md");
        if (string.Equals(Environment.GetEnvironmentVariable("LUI_RECORD_STATEMENTS"), "1", StringComparison.Ordinal))
        {
            Environment.GetEnvironmentVariable("CI").ShouldBeNull("LUI_RECORD_STATEMENTS is set on a build server: the record would never fail there");
            File.WriteAllText(path, recorded);
            return;
        }

        File.Exists(path).ShouldBeTrue($"the record '{path}' is missing: run the test once with LUI_RECORD_STATEMENTS=1 and commit the file");
        var expected = File.ReadAllText(path).ReplaceLineEndings("\n");
        if (!string.Equals(expected, recorded, StringComparison.Ordinal))
        {
            throw new ShouldAssertException(
                $"The statements LUI runs are not the ones of '{Path.GetFileName(path)}' — {StatementRecord.Difference(expected, recorded)}\n"
                + "A statement or a plan changed. If the change is wanted, run the test with LUI_RECORD_STATEMENTS=1, read the difference "
                + "of the file and commit it (docs/testing.md).");
        }
    }
}
