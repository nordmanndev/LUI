using System.Reflection;
using Microsoft.Data.Sqlite;
using Nordmann.LUI.Schema;
using Nordmann.LUI.Storage;
using Shouldly;

namespace Nordmann.LUI.Integration.Tests.Statements;

/// <summary>
/// Every statement LUI runs against an index, with its query plan, is a file in the repository (issue #330): one per shape of an index —
/// embedded single-word and multi-word, linked single-word with whole-number keys and linked multi-word with text keys. A test runs every operation of the public API once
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

    /// <summary>The query that uses no text of a candidate (issue #344): an embedded index reads the search index alone for it.</summary>
    private static readonly LuiQueryOptions ByWeightAlone = new() { MaxResults = 3, Rank = LuiRankingOrder.WeightOnly, TypoTolerance = false };

    private static readonly LuiSyncOptions SmallBatches = new() { BatchSize = 10 };

    /// <summary>
    /// The four shapes of an index, each run once: every test of this class reads the same four records. The key type and the kind of
    /// a linked index change its statements independently of each other, so the two linked records take one of each.
    /// </summary>
    private static readonly Lazy<Recorded> EmbeddedSingleWord = new(() => Embedded(
        multiWord: false,
        "The statements of an embedded single-word index",
        "An index `tags` with keys of the type `long` and a payload, created with `SingleWord()`."));

    private static readonly Lazy<Recorded> EmbeddedMultiWord = new(() => Embedded(
        multiWord: true,
        "The statements of an embedded multi-word index",
        "An index `tags` with keys of the type `long` and a payload, created with `MultiWord()`."));

    private static readonly Lazy<Recorded> LinkedWholeNumberKeys = new(() => Linked(
        "INTEGER",
        multiWord: false,
        row => (long)row,
        "The statements of a linked index with whole-number keys",
        "A single-word index `tags` over the table `tag` of the application (`id INTEGER PRIMARY KEY`), with a weight, a priority and one payload column."));

    private static readonly Lazy<Recorded> LinkedTextKeys = new(() => Linked(
        "TEXT",
        multiWord: true,
        row => $"k{row:D4}",
        "The statements of a linked index with text keys",
        "A multi-word index `tags` over the table `tag` of the application (`id TEXT PRIMARY KEY`), with a weight, a priority and one payload column."));

    /// <summary>
    /// The statements that are constants of the library and that no operation of the four records runs, each with the reason.
    /// A new one that is not here and not in a record fails <see cref="Every_statement_the_library_holds_as_a_constant_is_in_a_record"/>.
    /// </summary>
    private static readonly Dictionary<string, string> NotInARecord = new(StringComparer.Ordinal)
    {
    };

    [Fact]
    public void The_statements_of_an_embedded_single_word_index_are_the_recorded_ones() =>
        Compare("embedded-single-word", EmbeddedSingleWord.Value.Text);

    [Fact]
    public void The_statements_of_an_embedded_multi_word_index_are_the_recorded_ones() =>
        Compare("embedded-multi-word", EmbeddedMultiWord.Value.Text);

    [Fact]
    public void The_statements_of_a_linked_index_with_whole_number_keys_are_the_recorded_ones() =>
        Compare("linked-whole-number-keys", LinkedWholeNumberKeys.Value.Text);

    [Fact]
    public void The_statements_of_a_linked_index_with_text_keys_are_the_recorded_ones() =>
        Compare("linked-text-keys", LinkedTextKeys.Value.Text);

    /// <summary>
    /// The records are complete beyond the content sources: a statement the library holds as a constant or as a static property
    /// (the lease of a sync, the read of the stored definition) is run by an operation of one of the four records, or it is named
    /// in <see cref="NotInARecord"/> with the reason. (The properties of the directory of a source are held per record, see
    /// <c>EveryStatementOfTheSourceRan</c>; a statement that is built inside a method is in the record through the operation that runs it.)
    /// </summary>
    [Fact]
    public void Every_statement_the_library_holds_as_a_constant_is_in_a_record()
    {
        const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        StatementRecord[] records = [EmbeddedSingleWord.Value.Record, EmbeddedMultiWord.Value.Record, LinkedWholeNumberKeys.Value.Record, LinkedTextKeys.Value.Record];
        var statements = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var type in typeof(LuiCatalog).Assembly.GetTypes())
        {
            foreach (var field in type.GetFields(Static).Where(field => field.FieldType == typeof(string) && Named(type, field.Name) && !type.ContainsGenericParameters))
            {
                statements[$"{type.Name}.{field.Name}"] = (string)field.GetValue(null)!;
            }

            foreach (var property in type.GetProperties(Static).Where(property => property.PropertyType == typeof(string) && Named(type, property.Name) && !type.ContainsGenericParameters))
            {
                statements[$"{type.Name}.{property.Name}"] = (string)property.GetValue(null)!;
            }
        }

        statements.Count.ShouldBeGreaterThan(5, "the statements the library holds are its static members that end in 'Sql', and those of a directory of statements");
        var missing = statements
            .Where(statement => !NotInARecord.ContainsKey(statement.Key) && !Array.Exists(records, record => record.NotRun(statement.Value).Count == 0))
            .Select(statement => statement.Key)
            .ToArray();
        missing.ShouldBeEmpty("no operation of the four records runs these statements: add the operation that does, or name the statement in NotInARecord with the reason");

        var stale = NotInARecord.Keys.Where(name => !statements.ContainsKey(name) || Array.Exists(records, record => record.NotRun(statements[name]).Count == 0)).ToArray();
        stale.ShouldBeEmpty("these statements are excused, and are gone or in a record by now: take them out of NotInARecord");

        // every text a directory of statements (issue #348) holds is a statement: there the name needs no ending
        static bool Named(Type type, string name) =>
            name.EndsWith("Sql", StringComparison.Ordinal) || typeof(SourceStatements).IsAssignableFrom(type);
    }

    private static Recorded Embedded(bool multiWord, string heading, string about)
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var record = new StatementRecord();
        catalog.Database.Seams.CommandCounter = record.Counter;
        var definition = new LuiIndexDefinition<long, Chip>("tags", index => (multiWord ? index.MultiWord() : index.SingleWord()).TypoTolerance());

        var tags = record.Run("Create the index", () => catalog.Create(definition));
        record.Run("Create the index again: it is there", () => catalog.Create(definition));

        record.Run("Upsert: a new entry", () => tags.Upsert(Entry(1, "Apfelkuchen", weight: 5)));
        record.Run("Upsert: an entry that is there", () => tags.Upsert(Entry(1, "Apfelkuchen mit Sahne", weight: 5)));
        record.Run("UpdateWeight", () => tags.UpdateWeight(1, 9)).ShouldBeTrue();
        record.Run("UpdateWeightMany", () => tags.UpdateWeightMany([KeyValuePair.Create(1L, 3), KeyValuePair.Create(99L, 3)])).ShouldBe(1);
        record.Run("UpdatePriority", () => tags.UpdatePriority(1, LuiPriority.High)).ShouldBeTrue();
        record.Run("Remove", () => tags.Remove(1)).ShouldBeTrue();
        record.Run("UpsertMany", () => tags.UpsertMany(Entries(1, 30))).ShouldBe(30);
        InATransactionOfTheApplication(
            record,
            database,
            "Upsert, UpdateWeight, UpdateWeightMany, UpdatePriority and Remove: in a transaction of the application, on its connection",
            transaction =>
            {
                tags.Upsert(Entry(40, "Mohnkuchen", weight: 1), transaction);
                tags.UpdateWeight(40, 2, transaction).ShouldBeTrue();
                tags.UpdateWeightMany([KeyValuePair.Create(40L, 3)], transaction).ShouldBe(1);
                tags.UpdatePriority(40, LuiPriority.High, transaction).ShouldBeTrue();
                tags.Remove(40, transaction).ShouldBeTrue();
            });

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
        return new Recorded(record.Render(heading, about), record);

        static LuiEntry<long, Chip> Changed(LuiEntry<long, Chip> entry) =>
            entry.Key == 7 ? new LuiEntry<long, Chip>(7, "Birnenkuchen", entry.Payload) { Weight = entry.Weight } : entry;
    }

    private static Recorded Linked<TKey>(string keyType, bool multiWord, Func<int, TKey> key, string heading, string about)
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
        catalog.Database.Seams.CommandCounter = record.Counter;
        var definition = new LuiLinkedIndexDefinition<TKey, string>(
            "tags",
            index => (multiWord ? index.MultiWord() : index.SingleWord()).LinkTo("tag", "id", "name", weight: "usage_count", priority: "priority").WithPayload(["slug"], row => row.GetString("slug")).TypoTolerance());

        var tags = record.Run("Create the index", () => catalog.Create(definition));
        record.Run("Create the index again: it is there", () => catalog.Create(definition));
        record.Run("NeedsInitialSync", () => tags.NeedsInitialSync).ShouldBeTrue();
        record.Run("LuiCatalog.Indexes: the first sync is due", () => catalog.Indexes()).ShouldHaveSingleItem().NeedsInitialization.HasFlag(LuiInitializationNeeds.InitialSync).ShouldBeTrue();

        Syncs(record, database, catalog, tags, key);
        Outbox(record, database, catalog, tags, key);
        Reads(record, tags);

        record.Run("Check", () => tags.Check()).IsHealthy.ShouldBeTrue();
        record.Run("Optimize", () => tags.Optimize());

        record.Run("LuiCatalog.Indexes: nothing is due", () => catalog.Indexes()).ShouldHaveSingleItem().NeedsInitialization.ShouldBe(LuiInitializationNeeds.None);
        record.Run("LuiCatalog.Initialize: nothing is due", () => catalog.Initialize()).Ready.ShouldBeTrue();
        record.Run("DropTriggers", () => tags.DropTriggers());
        var source = LinkedSource.For("tags", StoredDefinition(database));
        record.Run("LuiCatalog.DropIndex", () => catalog.DropIndex("tags", dropTriggers: true)).ShouldBeTrue();

        EveryStatementOfTheSourceRan(source, record);

        record.OutsideAnOperation.ShouldBeEmpty("every statement belongs to an operation of the record");
        return new Recorded(record.Render(heading, about), record);
    }

    /// <summary>The syncs and the refreshes of a linked index: the application changes its table, and tells the index.</summary>
    private static void Syncs<TKey>(StatementRecord record, TestDatabase database, LuiCatalog catalog, LuiLinkedIndex<TKey, string> tags, Func<int, TKey> key)
        where TKey : notnull
    {
        // the first sync is the one of Initialize: it reads the lease, takes it, and syncs — without the triggers, which have their own part
        var start = record.Run(
            "LuiCatalog.Initialize: the first sync, in batches of ten rows",
            () => catalog.Initialize(new LuiInitializeOptions { InstallTriggers = false, Sync = SmallBatches }));
        var first = start.Indexes.ShouldHaveSingleItem().Sync.ShouldNotBeNull();
        (first.Indexed, first.WithoutText).ShouldBe((30, 1));
        record.Run("Sync: the table did not change, in batches of ten rows", () => tags.Sync(SmallBatches)).Removed.ShouldBe(0);
        Application(database, $"UPDATE tag SET name = 'Birnenkuchen' WHERE id = {Literal(key(7))};");
        Application(database, $"INSERT INTO tag(id, name, usage_count, slug) VALUES ({Literal(key(31))}, 'Zimtschnecke', 1, 'slug-31');");
        Application(database, $"DELETE FROM tag WHERE id = {Literal(key(30))};");
        record.Run("Sync: a row changed, one is new, one is gone", () => tags.Sync(SmallBatches)).Removed.ShouldBe(1);

        Application(database, $"UPDATE tag SET name = 'Kirschkuchen' WHERE id = {Literal(key(8))};");
        record.Run("Refresh: a row that changed", () => tags.Refresh(key(8))).ShouldBeTrue();
        Application(database, $"DELETE FROM tag WHERE id = {Literal(key(9))};");
        record.Run("Refresh: a row that is gone", () => tags.Refresh(key(9))).ShouldBeFalse();
        record.Run("RefreshMany", () => tags.RefreshMany([key(1), key(2), key(3)])).ShouldBe(3);
        Application(database, $"UPDATE tag SET name = 'Mohnkuchen' WHERE id = {Literal(key(13))};");
        InATransactionOfTheApplication(
            record,
            database,
            "Refresh: in a transaction of the application, on its connection",
            transaction => tags.Refresh(key(13), transaction).ShouldBeTrue());

        // a batch drops what a refresh wrote beside the sync; with text keys it chooses its statements by how much that is (issue #430)
        record.Run(
            "Sync: a row is refreshed between its first batch and its second",
            () => tags.Sync(RefreshingAfterTheFirstBatch(tags, [key(15)])));
        record.Run(
            "Sync: more rows than a batch holds are refreshed between its first batch and its second",
            () => tags.Sync(RefreshingAfterTheFirstBatch(tags, [.. Enumerable.Range(12, 16).Select(key)])));
    }

    /// <summary>A sync in batches of ten rows that refreshes <paramref name="keys"/> once, between the first batch and the second.</summary>
    private static LuiSyncOptions RefreshingAfterTheFirstBatch<TKey>(LuiLinkedIndex<TKey, string> tags, TKey[] keys)
        where TKey : notnull
    {
        var done = false;
        return new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = new Inline(report =>
            {
                if (report.Batches == 1 && !report.Merged && !done)
                {
                    done = true;
                    tags.RefreshMany(keys);
                }
            }),
        };
    }

    /// <summary>A progress that runs on the thread of the sync, between two of its transactions.</summary>
    private sealed class Inline(Action<LuiSyncReport> report) : IProgress<LuiSyncReport>
    {
        public void Report(LuiSyncReport value) => report(value);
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
        record.Run("Search: three characters and more, by the weight alone and without a correction", () => tags.Search("apfel", ByWeightAlone)).Hits.Count.ShouldBe(3);
        record.Run("Search: no hit", () => tags.Search("zzzzz", ThreeHits)).Hits.ShouldBeEmpty();
        record.Run("WarmUpTypoDictionary", () => tags.WarmUpTypoDictionary());
        tags.TypoDictionaryState.ShouldBe(LuiTypoDictionaryState.Current);
        var corrected = record.Run("Search: a typo that is corrected", () => tags.Search("apfle", ThreeHits));
        corrected.CorrectedTo.ShouldNotBeNull();
        corrected.Hits.Count.ShouldBe(3);
        record.Run("RebuildTypoDictionary", () => tags.RebuildTypoDictionary());
    }

    /// <summary>
    /// The record is complete: every statement the directory of the source holds as a property (<see cref="ContentSource.Statements"/>,
    /// issue #348) was run by an operation. A statement that is added to a directory for an operation this test does not run fails
    /// here, and not as a gap nobody sees. (A statement that takes arguments is a method, and is in the record through the operation
    /// that runs it; a statement the other kind of key has and this one has not is <see langword="null"/>.)
    /// </summary>
    private static void EveryStatementOfTheSourceRan(ContentSource source, StatementRecord record)
    {
        var directory = source.Statements;
        var statements = directory.GetType()
            .GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(property => property.PropertyType == typeof(string))
            .OrderBy(property => property.Name, StringComparer.Ordinal)
            .ToArray();
        statements.Length.ShouldBeGreaterThan(5, "the statements of a source are the properties of its directory");

        var missing = new List<string>();
        foreach (var property in statements)
        {
            if (property.GetValue(directory) is string sql && record.NotRun(sql) is { Count: > 0 } notRun)
            {
                missing.Add($"{directory.GetType().Name}.{property.Name}: {string.Join(" ", notRun)}");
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

    /// <summary>
    /// A write of LUI inside a transaction of the application (ADR-0005): the statements run on the connection of the application and
    /// not on one of the catalog. The connection is opened as a counting one so that the record sees them; opening it, <c>BEGIN</c> and
    /// <c>COMMIT</c> are the application's and are in the record with them.
    /// </summary>
    private static void InATransactionOfTheApplication(StatementRecord record, TestDatabase database, string title, Action<SqliteTransaction> writes) =>
        record.Run(
            title,
            () =>
            {
                using var connection = new CountingConnection(database.ConnectionString, record.Counter);
                connection.Open();
                using var transaction = connection.BeginTransaction();
                writes(transaction);
                transaction.Commit();
            });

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

    /// <summary>One shape of an index, run: the text of its record and the record itself.</summary>
    private sealed record Recorded(string Text, StatementRecord Record);
}
