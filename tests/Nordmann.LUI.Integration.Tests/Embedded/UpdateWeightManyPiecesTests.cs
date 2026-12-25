using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;
using Nordmann.LUI.Storage;
using Shouldly;

namespace Nordmann.LUI.Integration.Tests.Embedded;

/// <summary>
/// How <c>UpdateWeightMany</c> writes (issue #435): a call of a few pairs runs the statement of <c>UpdateWeight</c> for each, a
/// larger one takes its pairs in pieces and writes a piece with one statement. The result and the count are the same either way,
/// at every number of pairs.
/// </summary>
public sealed class UpdateWeightManyPiecesTests
{
    private const int Entries = 300;

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(19)]
    [InlineData(20)]
    [InlineData(21)]
    [InlineData(9_999)]
    [InlineData(10_000)]
    [InlineData(10_001)]
    [InlineData(20_005)]
    public void The_call_writes_and_counts_what_a_call_of_UpdateWeight_for_each_pair_would_at_every_number_of_pairs(int count)
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var tags = Tags(catalog);
        var pairs = Pairs(count);

        // what a call of UpdateWeight for each pair does: a key that is not there counts nothing, a key that comes again counts again
        // and keeps the weight of its last pair
        var expected = Enumerable.Range(1, Entries).ToDictionary(key => (long)key, key => key);
        foreach (var (key, weight) in pairs.Where(pair => pair.Key <= Entries))
        {
            expected[key] = weight;
        }

        tags.UpdateWeightMany(pairs).ShouldBe(pairs.Count(pair => pair.Key <= Entries));

        Weights(database).ShouldBe(expected);
        tags.Check().IsHealthy.ShouldBeTrue();
        var heaviest = expected.MaxBy(pair => pair.Value);
        tags.Query("kuchen").Rank(LuiRankingOrder.WeightOnly).Take(1).Execute().Hits.Single().Weight.ShouldBe(heaviest.Value);
    }

    [Theory]
    [InlineData(1, 1, 0)]
    [InlineData(19, 19, 0)]
    [InlineData(20, 0, 1)]
    [InlineData(10_000, 0, 1)]
    [InlineData(10_001, 0, 2)]
    [InlineData(20_005, 0, 3)]
    public void A_few_pairs_are_a_statement_each_and_more_are_one_statement_for_a_piece(int count, int each, int pieces)
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var statements = new ConcurrentQueue<string>();
        catalog.Database.CommandCounter = new CommandCounter { Running = command => statements.Enqueue(command.CommandText) };
        var tags = Tags(catalog);
        statements.Clear();

        tags.UpdateWeightMany(Pairs(count));

        var ran = statements.ToArray();
        ran.Count(sql => sql.StartsWith("UPDATE lui_tags_content SET weight = $weight", StringComparison.Ordinal)).ShouldBe(each);
        ran.Count(sql => sql.StartsWith("UPDATE lui_tags_content SET weight = w.weight FROM lui_weights_", StringComparison.Ordinal)).ShouldBe(pieces);

        // the table of the call is made once, when its first piece is written, and dropped with the call
        var tables = pieces > 0 ? 1 : 0;
        ran.Count(sql => sql.StartsWith("CREATE TEMP TABLE lui_weights_", StringComparison.Ordinal)).ShouldBe(tables);
        ran.Count(sql => sql.StartsWith("DROP TABLE IF EXISTS temp.lui_weights_", StringComparison.Ordinal)).ShouldBe(tables);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(25)]
    [InlineData(10_003)]
    public void In_a_transaction_of_the_application_the_pairs_before_a_failure_are_part_of_it(int before)
    {
        // ADR-0094, decision 5: what a statement for each pair left behind — also when the pairs wait in a piece that is not full
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var tags = Tags(catalog);
        var pairs = Pairs(before);
        var expected = Enumerable.Range(1, Entries).ToDictionary(key => (long)key, key => key);
        foreach (var (key, weight) in pairs.Where(pair => pair.Key <= Entries))
        {
            expected[key] = weight;
        }

        using var connection = database.Connect();
        using (var transaction = connection.BeginTransaction())
        {
            Should.Throw<ArgumentOutOfRangeException>(() => tags.UpdateWeightMany([.. pairs, KeyValuePair.Create(1L, -1), KeyValuePair.Create(2L, 7)], transaction));
            TemporaryTables(connection, transaction).ShouldBe(0, "the table of the call is gone with the call");
            transaction.Commit();
        }

        Weights(database).ShouldBe(expected);
        tags.Check().IsHealthy.ShouldBeTrue();
    }

    [Theory]
    [InlineData(25)]
    [InlineData(10_003)]
    public void In_the_transaction_of_the_call_a_failure_after_many_pairs_changes_nothing(int before)
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var tags = Tags(catalog);
        using var cancel = new CancellationTokenSource();

        Should.Throw<ArgumentOutOfRangeException>(() => tags.UpdateWeightMany([.. Pairs(before), KeyValuePair.Create(1L, -1)]));
        Should.Throw<OperationCanceledException>(() => tags.UpdateWeightMany(ThenCancelled(), cancellationToken: cancel.Token));

        Weights(database).ShouldBe(Enumerable.Range(1, Entries).ToDictionary(key => (long)key, key => key));
        tags.Check().IsHealthy.ShouldBeTrue();

        IEnumerable<KeyValuePair<long, int>> ThenCancelled()
        {
            foreach (var pair in Pairs(before))
            {
                yield return pair;
            }

            cancel.Cancel();
            yield return KeyValuePair.Create(1L, 7);
        }
    }

    [Fact]
    public void A_transaction_of_the_application_that_is_rolled_back_takes_many_weights_with_it_and_the_connection_takes_the_next_call()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var tags = Tags(catalog);
        using var connection = database.Connect();

        using (var transaction = connection.BeginTransaction())
        {
            tags.UpdateWeightMany(Pairs(50), transaction).ShouldBeGreaterThan(20);
            transaction.Rollback();
        }

        Weights(database).ShouldBe(Enumerable.Range(1, Entries).ToDictionary(key => (long)key, key => key));

        using (var transaction = connection.BeginTransaction())
        {
            tags.UpdateWeightMany(Enumerable.Range(1, 40).Select(key => KeyValuePair.Create((long)key, 4_000 + key)), transaction).ShouldBe(40);
            TemporaryTables(connection, transaction).ShouldBe(0);
            transaction.Commit();
        }

        Weights(database).Where(pair => pair.Key <= 40).ShouldAllBe(pair => pair.Value == 4_000 + pair.Key);
        tags.Check().IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void The_pairs_can_be_read_from_the_connection_of_the_transaction_while_the_call_writes()
    {
        // a counter table of the application, read row by row on the connection the weights are written on: the reader is open
        // while the first piece is written
        const int Rows = 10_050;
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var tags = Tags(catalog);
        using var connection = database.Connect();
        using (var fill = connection.CreateCommand())
        {
            fill.CommandText =
                "CREATE TABLE counter (id INTEGER PRIMARY KEY, tag INTEGER NOT NULL, chosen INTEGER NOT NULL); "
                + "WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < $rows) "
                + "INSERT INTO counter(id, tag, chosen) SELECT i, 1 + i % 350, i FROM n;";
            fill.Parameters.AddWithValue("$rows", Rows);
            fill.ExecuteNonQuery();
        }

        using (var transaction = connection.BeginTransaction())
        {
            tags.UpdateWeightMany(Chosen(transaction), transaction).ShouldBe(Enumerable.Range(1, Rows).Count(row => 1 + (row % 350) <= Entries));
            transaction.Commit();
        }

        // the last row of a tag is the weight it keeps
        var expected = Enumerable.Range(1, Entries).ToDictionary(key => (long)key, key => Enumerable.Range(1, Rows).Last(row => 1 + (row % 350) == key));
        Weights(database).ShouldBe(expected);
        tags.Check().IsHealthy.ShouldBeTrue();

        IEnumerable<KeyValuePair<long, int>> Chosen(SqliteTransaction transaction)
        {
            using var read = connection.CreateCommand();
            read.Transaction = transaction;
            read.CommandText = "SELECT tag, chosen FROM counter ORDER BY id;";
            using var rows = read.ExecuteReader();
            while (rows.Read())
            {
                yield return KeyValuePair.Create(rows.GetInt64(0), rows.GetInt32(1));
            }
        }
    }

    [Fact]
    public void A_catalog_that_only_reads_refuses_many_weights_as_it_refuses_one()
    {
        using var database = new TestDatabase();
        using (var writer = LuiCatalog.OpenOrCreate(database.FilePath))
        {
            Tags(writer);
        }

        database.ClearPool();
        using var reader = LuiCatalog.OpenReadOnly(database.FilePath);
        var tags = reader.Index(new LuiIndexDefinition<long>("tags", index => index.SingleWord()));
        using var connection = database.Connect();
        using var transaction = connection.BeginTransaction();

        Should.Throw<LuiReadOnlyException>(() => tags.UpdateWeight(1, 5));
        Should.Throw<LuiReadOnlyException>(() => tags.UpdateWeightMany(Pairs(50)));
        Should.Throw<LuiReadOnlyException>(() => tags.UpdateWeightMany(Pairs(50), transaction));
        transaction.Rollback();

        Weights(database).ShouldBe(Enumerable.Range(1, Entries).ToDictionary(key => (long)key, key => key));
    }

    /// <summary>Pairs with keys that are there (1 to 300) and keys that are not (301 to 400): most keys come more than once.</summary>
    private static List<KeyValuePair<long, int>> Pairs(int count)
    {
        var random = new Random(435 + count);
        return [.. Enumerable.Range(0, count).Select(_ => KeyValuePair.Create((long)random.Next(1, 401), random.Next(1_000, 5_000)))];
    }

    private static LuiEmbeddedIndex<long> Tags(LuiCatalog catalog)
    {
        var tags = catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord()));
        tags.UpsertMany([.. Enumerable.Range(1, Entries).Select(key => new LuiEntry<long>(key, $"kuchen {key}") { Weight = key })]);
        return tags;
    }

    private static Dictionary<long, int> Weights(TestDatabase database)
    {
        using var connection = database.Connect();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT key, weight FROM lui_tags_content;";
        using var rows = command.ExecuteReader();
        var weights = new Dictionary<long, int>();
        while (rows.Read())
        {
            weights.Add(long.Parse(rows.GetString(0), System.Globalization.CultureInfo.InvariantCulture), rows.GetInt32(1));
        }

        return weights;
    }

    private static long TemporaryTables(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT count(*) FROM sqlite_temp_master;";
        return (long)command.ExecuteScalar()!;
    }
}
