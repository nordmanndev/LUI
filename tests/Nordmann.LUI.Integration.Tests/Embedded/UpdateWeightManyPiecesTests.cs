using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;
using Nordmann.LUI.Schema;
using Nordmann.LUI.Storage;
using Shouldly;

namespace Nordmann.LUI.Integration.Tests.Embedded;

/// <summary>
/// How <c>UpdateWeightMany</c> writes (issue #435): the pairs are gathered in pieces of a hundred keys, a full piece is one
/// statement, and the keys that are left run the statement of <c>UpdateWeight</c> each. The result and the count are those of a
/// statement for each pair, at every number of pairs.
/// </summary>
public sealed class UpdateWeightManyPiecesTests
{
    private const int Entries = 300;

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(99)]
    [InlineData(100)]
    [InlineData(101)]
    [InlineData(130)]
    [InlineData(250)]
    [InlineData(1_000)]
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
    [InlineData(99, 99, 0)]
    [InlineData(100, 0, 1)]
    [InlineData(101, 1, 1)]
    [InlineData(250, 50, 2)]
    [InlineData(300, 0, 3)]
    public void A_full_piece_of_keys_is_one_statement_and_the_keys_that_are_left_are_a_statement_each(int keys, int each, int pieces)
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var statements = new ConcurrentQueue<string>();
        catalog.Database.CommandCounter = new CommandCounter { Running = command => statements.Enqueue(command.CommandText) };
        var tags = Tags(catalog);
        statements.Clear();

        tags.UpdateWeightMany(Enumerable.Range(1, keys).Select(key => KeyValuePair.Create((long)key, 1_000 + key))).ShouldBe(keys);

        var ran = statements.ToArray();
        ran.Count(sql => sql.StartsWith("UPDATE lui_tags_content SET weight = $weight", StringComparison.Ordinal)).ShouldBe(each);
        ran.Count(sql => sql.StartsWith("WITH w(key, weight) AS (VALUES ", StringComparison.Ordinal)).ShouldBe(pieces);
        ran.ShouldNotContain(sql => sql.Contains("TEMP", StringComparison.OrdinalIgnoreCase), "the call makes no table");
        Weights(database).Where(pair => pair.Key <= keys).ShouldAllBe(pair => pair.Value == 1_000 + pair.Key);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_statement_of_a_piece_seeks_each_key_whatever_the_statistics_of_the_file_say(bool analyzed)
    {
        // a first form of #435 joined a temporary table, and with the statistics of ANALYZE the planner read the whole content table
        // for it (its review). The pairs as parameters are a hundred rows the planner knows of: it seeks each key either way
        using var database = new TestDatabase();
        using var catalog = database.Open();
        Tags(catalog);
        using var connection = database.Connect();
        if (analyzed)
        {
            using var analyze = connection.CreateCommand();
            analyze.CommandText = "ANALYZE;";
            analyze.ExecuteNonQuery();
        }

        var source = new EmbeddedSource("tags", IndexDefinition.FromJson(database.Scalar<string>("SELECT definition FROM lui_meta WHERE index_name = 'tags';"))!);
        using var explain = connection.CreateCommand();
        explain.CommandText = "EXPLAIN QUERY PLAN " + source.UpdateWeightsSql;
        for (var slot = 0; slot < EmbeddedSource.WeightsOfAPiece; slot++)
        {
            explain.Parameters.AddWithValue($"$k{slot}", $"{slot}");
            explain.Parameters.AddWithValue($"$w{slot}", slot);
        }

        var plan = new List<string>();
        using (var rows = explain.ExecuteReader())
        {
            while (rows.Read())
            {
                plan.Add(rows.GetString(3));
            }
        }

        plan.ShouldContain(line => line.StartsWith("SEARCH lui_tags_content USING", StringComparison.Ordinal) && line.EndsWith("(key=?)", StringComparison.Ordinal), string.Join(" | ", plan));
        plan.ShouldNotContain(line => line.StartsWith("SCAN lui_tags_content", StringComparison.Ordinal), string.Join(" | ", plan));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(150)]
    [InlineData(10_003)]
    public void In_a_transaction_of_the_application_the_pairs_before_a_failure_are_part_of_it(int before)
    {
        // ADR-0094, decision 5: what a statement for each pair left behind — also the pairs that wait in a piece that is not full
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
            transaction.Commit();
        }

        Weights(database).ShouldBe(expected);
        tags.Check().IsHealthy.ShouldBeTrue();
    }

    [Theory]
    [InlineData(150)]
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
    public void A_key_that_comes_again_in_a_piece_is_written_once_with_its_last_weight_and_counts_for_each_pair()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var statements = new ConcurrentQueue<string>();
        catalog.Database.CommandCounter = new CommandCounter { Running = command => statements.Enqueue(command.CommandText) };
        var tags = Tags(catalog);
        statements.Clear();

        // sixty keys, each three times: one piece that is never full, sixty statements and not a hundred and eighty
        var pairs = Enumerable.Range(0, 180).Select(i => KeyValuePair.Create((long)(1 + (i % 60)), 1_000 + i));
        tags.UpdateWeightMany(pairs).ShouldBe(180);

        statements.Count(sql => sql.StartsWith("UPDATE lui_tags_content SET weight = $weight", StringComparison.Ordinal)).ShouldBe(60);
        Weights(database).Where(pair => pair.Key <= 60).ShouldAllBe(pair => pair.Value == 1_119 + pair.Key);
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
            tags.UpdateWeightMany(Pairs(500), transaction).ShouldBeGreaterThan(200);
            transaction.Rollback();
        }

        Weights(database).ShouldBe(Enumerable.Range(1, Entries).ToDictionary(key => (long)key, key => key));

        using (var transaction = connection.BeginTransaction())
        {
            tags.UpdateWeightMany(Enumerable.Range(1, 140).Select(key => KeyValuePair.Create((long)key, 4_000 + key)), transaction).ShouldBe(140);
            transaction.Commit();
        }

        Weights(database).Where(pair => pair.Key <= 140).ShouldAllBe(pair => pair.Value == 4_000 + pair.Key);
        tags.Check().IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void The_pairs_can_be_read_from_the_connection_of_the_transaction_while_the_call_writes()
    {
        // a counter table of the application, read row by row on the connection the weights are written on: the reader is open
        // while the pieces are written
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

    [Theory]
    [InlineData("SELECT id FROM counter ORDER BY id;")]
    [InlineData("SELECT key FROM lui_tags_content ORDER BY doc_id;")]
    [InlineData("SELECT name FROM sqlite_temp_master;")]
    public void A_reader_of_the_application_that_stays_open_on_the_connection_does_not_stop_the_call(string reading)
    {
        // review of #435: SQLite refuses to drop a table while another statement of the connection reads — the call makes none
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var tags = Tags(catalog);
        using var connection = database.Connect();
        using (var fill = connection.CreateCommand())
        {
            fill.CommandText = "CREATE TABLE counter (id INTEGER PRIMARY KEY); INSERT INTO counter(id) VALUES (1), (2), (3); CREATE TEMP TABLE mine (id INTEGER);";
            fill.ExecuteNonQuery();
        }

        using var transaction = connection.BeginTransaction();
        using var read = connection.CreateCommand();
        read.Transaction = transaction;
        read.CommandText = reading;
        using (var rows = read.ExecuteReader())
        {
            rows.Read().ShouldBeTrue();
            tags.UpdateWeightMany(Enumerable.Range(1, 250).Select(key => KeyValuePair.Create((long)key, 2_000 + key)), transaction).ShouldBe(250);
            Should.Throw<ArgumentOutOfRangeException>(() => tags.UpdateWeightMany(
                Enumerable.Range(1, 150).Select(key => KeyValuePair.Create((long)key, key == 150 ? -1 : 3_000 + key)), transaction));
        }

        transaction.Commit();
        Weights(database).Where(pair => pair.Key <= 149).ShouldAllBe(pair => pair.Value == 3_000 + pair.Key);
        Weights(database)[250].ShouldBe(2_250);
        tags.Check().IsHealthy.ShouldBeTrue();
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
        Should.Throw<LuiReadOnlyException>(() => tags.UpdateWeightMany(Pairs(500)));
        Should.Throw<LuiReadOnlyException>(() => tags.UpdateWeightMany(Pairs(500), transaction));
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
}
