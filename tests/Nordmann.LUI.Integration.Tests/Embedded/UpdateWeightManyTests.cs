using Microsoft.Data.Sqlite;
using Shouldly;

namespace Nordmann.LUI.Integration.Tests.Embedded;

/// <summary>
/// <c>UpdateWeightMany</c> (ADR-0094, issue #339): the weights of many entries in one transaction — what
/// <c>UpdateWeight</c> does for one key, for each pair.
/// </summary>
public sealed class UpdateWeightManyTests
{
    [Fact]
    public void The_weights_of_many_entries_change_and_so_do_their_positions()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var tags = Tags(catalog, 5);

        tags.UpdateWeightMany(new Dictionary<long, int> { [1] = 500, [3] = 400, [5] = 0 }).ShouldBe(3);

        var hits = tags.Query("kuchen").Rank(LuiRankingOrder.WeightOnly).Execute().Hits;
        hits.Select(hit => hit.Key).ShouldBe([1, 3, 4, 2, 5]);
        hits.Select(hit => hit.Weight).ShouldBe([500, 400, 40, 20, 0]);
        tags.Check().IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void A_key_that_is_not_there_changes_nothing_and_is_not_counted()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var tags = Tags(catalog, 3);

        // as UpdateWeight answers false for it
        tags.UpdateWeight(99, 7).ShouldBeFalse();
        tags.UpdateWeightMany([KeyValuePair.Create(99L, 7), KeyValuePair.Create(2L, 7), KeyValuePair.Create(98L, 7)]).ShouldBe(1);

        tags.Count().ShouldBe(3);
        tags.Query("kuchen").Execute().Hits.Single(hit => hit.Key == 2).Weight.ShouldBe(7);
        tags.UpdateWeightMany(new Dictionary<long, int>()).ShouldBe(0);
    }

    [Fact]
    public void A_key_that_comes_twice_gets_its_last_weight_and_a_weight_that_is_the_same_counts()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var tags = Tags(catalog, 2);

        tags.UpdateWeightMany([KeyValuePair.Create(1L, 5), KeyValuePair.Create(1L, 9), KeyValuePair.Create(2L, 20)]).ShouldBe(3);

        tags.Query("kuchen").Execute().Hits.Select(hit => (hit.Key, hit.Weight)).ShouldBe([(2, 20), (1, 9)], ignoreOrder: true);
    }

    [Fact]
    public void A_weight_out_of_its_range_changes_nothing_in_the_own_transaction_of_the_call()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var tags = Tags(catalog, 3);

        Should.Throw<ArgumentOutOfRangeException>(() => tags.UpdateWeightMany([KeyValuePair.Create(1L, 500), KeyValuePair.Create(2L, -1)]));
        Should.Throw<ArgumentOutOfRangeException>(() => tags.UpdateWeightMany([KeyValuePair.Create(1L, 500), KeyValuePair.Create(2L, 536_870_912)]));
        Should.Throw<ArgumentNullException>(() => tags.UpdateWeightMany(null!)).ParamName.ShouldBe("weights");

        tags.Query("kuchen").Execute().Hits.Select(hit => hit.Weight).ShouldBe([10, 20, 30], ignoreOrder: true);
        tags.UpdateWeightMany([KeyValuePair.Create(1L, 536_870_911)]).ShouldBe(1);
    }

    [Fact]
    public void A_cancelled_call_changes_nothing()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var tags = Tags(catalog, 3);
        using var cancel = new CancellationTokenSource();

        Should.Throw<OperationCanceledException>(() => tags.UpdateWeightMany(Pairs(), cancellationToken: cancel.Token));

        tags.Query("kuchen").Execute().Hits.Select(hit => hit.Weight).ShouldBe([10, 20, 30], ignoreOrder: true);

        IEnumerable<KeyValuePair<long, int>> Pairs()
        {
            yield return KeyValuePair.Create(1L, 500);
            cancel.Cancel();
            yield return KeyValuePair.Create(2L, 600);
        }
    }

    [Fact]
    public void In_a_transaction_of_the_application_the_weights_are_committed_and_rolled_back_with_it()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var tags = Tags(catalog, 2);
        using var connection = database.Connect();

        using (var transaction = connection.BeginTransaction())
        {
            tags.UpdateWeightMany(new Dictionary<long, int> { [1] = 500, [2] = 600 }, transaction).ShouldBe(2);
            transaction.Rollback();
        }

        tags.Query("kuchen").Execute().Hits.Select(hit => hit.Weight).ShouldBe([10, 20], ignoreOrder: true);

        using (var transaction = connection.BeginTransaction())
        {
            tags.UpdateWeightMany(new Dictionary<long, int> { [1] = 500, [2] = 600 }, transaction).ShouldBe(2);
            transaction.Commit();
        }

        tags.Query("kuchen").Execute().Hits.Select(hit => hit.Weight).ShouldBe([500, 600], ignoreOrder: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_call_leaves_the_index_as_a_call_of_UpdateWeight_for_each_pair_leaves_it(bool multiWord)
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var random = new Random(339);
        var pairs = Enumerable.Range(0, 300).Select(_ => KeyValuePair.Create((long)random.Next(1, 131), random.Next(0, 5000))).ToList();
        var one = Cakes(catalog, "one", multiWord);
        var many = Cakes(catalog, "many", multiWord);

        var changed = pairs.Count(pair => one.UpdateWeight(pair.Key, pair.Value));
        many.UpdateWeightMany(pairs).ShouldBe(changed);

        changed.ShouldBeInRange(200, 299, "some keys are not there, and most are");
        foreach (var input in new[] { "kuchen", "ku", "k", "apfel kuchen", "torte" })
        {
            foreach (var order in new[] { LuiRankingOrder.WeightOnly, LuiRankingOrder.WordStartThenWeight })
            {
                var options = new LuiQueryOptions { Rank = order, MaxResults = 200, Candidates = 1000 };
                many.Search(input, options).Hits.ShouldBe(one.Search(input, options).Hits, $"'{input}', {order}");
            }
        }

        string Rows(string name) => database.Scalar<string>(
            "SELECT group_concat(doc_id || ',' || key || ',' || text || ',' || weight || ',' || priority || ',' || fts_rowid, '|') "
            + $"FROM (SELECT * FROM lui_{name}_content ORDER BY doc_id);");
        Rows("many").ShouldBe(Rows("one"));
        many.Check().IsHealthy.ShouldBeTrue();

        LuiEmbeddedIndex<long> Cakes(LuiCatalog owner, string name, bool multi)
        {
            var cakes = owner.Create(new LuiIndexDefinition<long>(name, index => multi ? index.MultiWord() : index.SingleWord()));
            cakes.UpsertMany(
            [
                .. Enumerable.Range(1, 100).Select(key =>
                    new LuiEntry<long>(key, key % 3 == 0 ? $"Apfel Kuchen {key}" : key % 3 == 1 ? $"Kuchen {key}" : $"Torte {key}")
                    {
                        Weight = key * 7 % 50,
                        Priority = key % 10 == 0 ? LuiPriority.High : LuiPriority.Normal,
                    }),
            ]);
            return cakes;
        }
    }

    [Fact]
    public void An_index_with_a_payload_and_text_keys_has_the_call_too()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var chips = catalog.Create(new LuiIndexDefinition<string, Chip>("chips", index => index.MultiWord()));
        chips.UpsertMany([new LuiEntry<string, Chip>("a", "Apfel Kuchen", new Chip("a")) { Weight = 1 }, new LuiEntry<string, Chip>("b", "Birnen Kuchen", new Chip("b")) { Weight = 2 }]);

        chips.UpdateWeightMany(new Dictionary<string, int>(StringComparer.Ordinal) { ["a"] = 9, ["nicht da"] = 1 }).ShouldBe(1);

        var hits = chips.Query("kuchen").Rank(LuiRankingOrder.WeightOnly).Execute().Hits;
        hits.Select(hit => (hit.Key, hit.Weight, hit.Payload.Slug)).ShouldBe([("a", 9, "a"), ("b", 2, "b")]);
        Should.Throw<ArgumentNullException>(() => chips.UpdateWeightMany([KeyValuePair.Create<string, int>(null!, 1)])).ParamName.ShouldBe("key");
    }

    private static LuiEmbeddedIndex<long> Tags(LuiCatalog catalog, int count)
    {
        var tags = catalog.Create(new LuiIndexDefinition<long>("tags", index => index.SingleWord()));
        tags.UpsertMany([.. Enumerable.Range(1, count).Select(key => new LuiEntry<long>(key, $"kuchen {key}") { Weight = key * 10 })]);
        return tags;
    }
}
