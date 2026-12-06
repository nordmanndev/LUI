using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Shouldly;

namespace Nordmann.LUI.Performance.Tests;

/// <summary>
/// What a text key costs a <c>Linked</c> index (issue #267, step 4; ADR-0080): the same rows, the same texts and weights, once with a
/// whole-number key — the path that was there before — and with text keys of the two forms the issue names: a ULID (26 characters, in
/// the order the rows were written) and a UUID (36 characters, in random order), each in a table with a rowid and in one without.
/// Measured: the first sync and a second one over the indexed table, the queries through the prefix path (1–2 characters) and through
/// FTS5 (3–8 characters), the refresh of one row, the size of the index, and the pass that counts the rows without a key.
/// <para>
/// A measurement, no budget: the owner decided that the text path is measured and documented first (#267). The only assertion is
/// that every variant finds the same number of hits for the same input — the measurement is of one index, five times.
/// </para>
/// <code>dotnet test tests/Nordmann.LUI.Performance.Tests -c Release --filter LinkedTextKeyPerformance --logger "console;verbosity=detailed"</code>
/// The number of rows is the <c>prefixLength</c> of the scenario (<c>performance.scenario.json</c>, ADR-0058), 200,000 by default.
/// </summary>
[Trait("Category", "Timing")]
public sealed class LinkedTextKeyPerformance(ITestOutputHelper output)
{
    private const int Queries = 2_000;
    private const int Refreshes = 500;

    /// <summary>The alphabet of a ULID (Crockford's base 32).</summary>
    private const string Crockford = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    private static PerformanceScenario Scenario => PerformanceScenario.Current;

    [Fact]
    public void Text_keys_against_whole_number_keys()
    {
        var rows = Scenario.PrefixLength ?? 200_000;
        var corpus = Scenario.CorpusOf("query-p50", out var corpusName);
        Report(Scenario.Describe(corpusName, corpus.Count, rows));
        Report($"  {rows:N0} rows, {Environment.ProcessorCount} cores, .NET {Environment.Version}");
        corpus.Count.ShouldBeGreaterThanOrEqualTo(rows, "every row is an entry of the corpus of its own");

        var random = new Random(42);

        // the rows are the entries of the corpus in a shuffled order: the corpus is sorted by weight, and a key that follows the
        // weight would put the best candidates of a query on neighbouring pages of the table — which no real key does (review of #312)
        var order = Enumerable.Range(0, rows).ToArray();
        new Random(3).Shuffle(order);
        var variants = Variants(rows);

        var runs = new List<Run>();
        try
        {
            foreach (var variant in variants)
            {
                runs.Add(Prepare(variant, corpus, order));
            }

            var inputs = Enumerable.Range(0, Queries).Select(_ =>
            {
                var text = corpus.Texts[random.Next(rows)];
                return text[..Math.Min(text.Length, random.Next(1, 9))];
            }).ToList();

            // warm every index, then measure them in turn, input by input: a drift of the machine meets all five alike
            foreach (var input in inputs.Take(200))
            {
                runs.ForEach(run => run.Search(input));
            }

            foreach (var input in inputs)
            {
                var hits = runs.Select(run => run.TimedSearch(input)).ToList();
                hits.Distinct().Count().ShouldBe(1, $"every variant finds as many hits for '{input}'");
            }

            var picks = Enumerable.Range(0, Refreshes).Select(_ => random.Next(rows)).ToList();
            runs.ForEach(run => run.MeasureRefreshes(picks));
            runs.ForEach(run => run.MeasureSecondSync());
            runs.ForEach(run => run.MeasureRowsWithoutAKey());

            ReportTable(runs);
        }
        finally
        {
            runs.ForEach(run => run.Dispose());
        }
    }

    /// <summary>The five forms of the key, over the same rows.</summary>
    private static Variant[] Variants(int rows)
    {
        var ulids = Ulids(rows, new Random(7));
        var uuids = Uuids(rows, new Random(11));
        return
        [
            new("long", "INTEGER PRIMARY KEY", WithoutRowId: false, i => i + 1L),
            new("ULID, rowid", "TEXT PRIMARY KEY", WithoutRowId: false, i => ulids[i]),
            new("ULID, without rowid", "TEXT PRIMARY KEY", WithoutRowId: true, i => ulids[i]),
            new("UUID, rowid", "TEXT PRIMARY KEY", WithoutRowId: false, i => uuids[i]),
            new("UUID, without rowid", "TEXT PRIMARY KEY", WithoutRowId: true, i => uuids[i]),
        ];
    }

    private void ReportTable(List<Run> runs)
    {
        Report(string.Empty);
        Report("| | first sync | second sync | size of the index | prefix p50 / p95 | FTS p50 / p95 | refresh p50 / p95 | rows without a key |");
        Report("|---|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var run in runs)
        {
            Report(run.Row());
        }
    }

    private static Run Prepare(Variant variant, Corpus corpus, int[] order)
    {
        var rows = order.Length;
        var database = new TestDatabase();
        var catalog = database.Open(new LuiCatalogOptions { Pragmas = new LuiPragmas { CacheSizeMegabytes = 512 } });
        try
        {
            Fill(database, variant, corpus, order);
            var before = Bytes(database);
            var run = new Run(variant, database, catalog);
            var clock = Stopwatch.StartNew();
            run.Sync().Indexed.ShouldBe(rows);
            run.FirstSync = clock.Elapsed;
            run.IndexBytes = Bytes(database) - before;
            return run;
        }
        catch
        {
            catalog.Dispose();
            database.Dispose();
            throw;
        }
    }

    /// <summary>The row <c>i</c> has the key <c>i</c> of the variant and the entry <c>order[i]</c> of the corpus.</summary>
    private static void Fill(TestDatabase database, Variant variant, Corpus corpus, int[] order)
    {
        using var connection = database.Connect();
        using (var create = connection.CreateCommand())
        {
            create.CommandText = $"CREATE TABLE tag (id {variant.KeyType}, name TEXT NOT NULL, usage_count INTEGER NOT NULL){(variant.WithoutRowId ? " WITHOUT ROWID" : string.Empty)};";
            create.ExecuteNonQuery();
        }

        using var transaction = connection.BeginTransaction();
        using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = "INSERT INTO tag VALUES ($id, $name, $weight);";
        var id = insert.Parameters.Add("$id", variant.IsText ? SqliteType.Text : SqliteType.Integer);
        var name = insert.Parameters.Add("$name", SqliteType.Text);
        var weight = insert.Parameters.Add("$weight", SqliteType.Integer);
        for (var i = 0; i < order.Length; i++)
        {
            id.Value = variant.Key(i);
            name.Value = corpus.Texts[order[i]];
            weight.Value = corpus.Weights[order[i]];
            insert.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    /// <summary>The bytes of the file as the pages of the database count them — the log included, which a reader sees.</summary>
    private static long Bytes(TestDatabase database) =>
        database.Scalar<long>("SELECT page_count * page_size FROM pragma_page_count(), pragma_page_size();");

    /// <summary>ULIDs in the order of the rows: a time part that grows with the row, and sixteen random characters.</summary>
    private static string[] Ulids(int count, Random random)
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var keys = new string[count];
        Span<char> key = stackalloc char[26];
        for (var i = 0; i < count; i++)
        {
            var time = start + i;
            for (var c = 9; c >= 0; c--)
            {
                key[c] = Crockford[(int)(time & 31)];
                time >>= 5;
            }

            for (var c = 10; c < 26; c++)
            {
                key[c] = Crockford[random.Next(32)];
            }

            keys[i] = new string(key);
        }

        return keys;
    }

    /// <summary>UUIDs as text, in random order — the form <c>Guid.ToString()</c> writes.</summary>
    private static string[] Uuids(int count, Random random)
    {
        var keys = new string[count];
        Span<byte> bytes = stackalloc byte[16];
        for (var i = 0; i < count; i++)
        {
            random.NextBytes(bytes);
            keys[i] = new Guid(bytes).ToString();
        }

        return keys;
    }

    /// <summary>
    /// The length LUI decides the path of a query by, near enough: the German transliteration is on by default and writes
    /// ä, ö, ü and ß as two letters — "Üb" goes through FTS5, not through the prefix path.
    /// </summary>
    private static int SearchLength(string input) => input.Sum(c => "äöüÄÖÜß".Contains(c, StringComparison.Ordinal) ? 2 : 1);

    private static double Percentile(List<double> values, double percentile)
    {
        var sorted = values.Order().ToArray();
        return sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(sorted.Length * percentile / 100.0) - 1)];
    }

    private static string Milliseconds(List<double> values) => $"{Percentile(values, 50):F2} / {Percentile(values, 95):F2} ms";

    private void Report(string line)
    {
        output.WriteLine(line);
        Console.Error.WriteLine("[perf] " + line);
    }

    /// <summary>One form of the key: its column, its table and the key of the row <c>i</c>.</summary>
    private sealed record Variant(string Name, string KeyType, bool WithoutRowId, Func<int, object> Key)
    {
        public bool IsText => !string.Equals(KeyType, "INTEGER PRIMARY KEY", StringComparison.Ordinal);
    }

    /// <summary>One index of the measurement, with what was measured of it.</summary>
    private sealed class Run : IDisposable
    {
        private readonly Variant _variant;
        private readonly TestDatabase _database;
        private readonly LuiCatalog _catalog;
        private readonly LuiLinkedIndex<long>? _numbers;
        private readonly LuiLinkedIndex<string>? _texts;
        private readonly List<double> _prefix = [];
        private readonly List<double> _fts = [];
        private readonly List<double> _refreshes = [];
        private TimeSpan _secondSync;
        private TimeSpan _rowsWithoutAKey;

        public Run(Variant variant, TestDatabase database, LuiCatalog catalog)
        {
            _variant = variant;
            _database = database;
            _catalog = catalog;
            if (variant.IsText)
            {
                _texts = catalog.Create(new LuiLinkedIndexDefinition<string>("tags", index => index.SingleWord().LinkTo("tag", "id", "name", weight: "usage_count")));
            }
            else
            {
                _numbers = catalog.Create(new LuiLinkedIndexDefinition<long>("tags", index => index.SingleWord().LinkTo("tag", "id", "name", weight: "usage_count")));
            }
        }

        public TimeSpan FirstSync { get; set; }

        public long IndexBytes { get; set; }

        public LuiLinkedSyncReport Sync() => _texts?.Sync() ?? _numbers!.Sync();

        public int Search(string input) => _texts?.Search(input).Hits.Count ?? _numbers!.Search(input).Hits.Count;

        public int TimedSearch(string input)
        {
            var started = Stopwatch.GetTimestamp();
            var hits = Search(input);
            (SearchLength(input) < 3 ? _prefix : _fts).Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            return hits;
        }

        public void MeasureRefreshes(List<int> rows)
        {
            using var connection = _database.Connect();
            foreach (var row in rows)
            {
                var key = _variant.Key(row);
                using (var update = connection.CreateCommand())
                {
                    update.CommandText = "UPDATE tag SET usage_count = usage_count + 1 WHERE id = $id;";
                    update.Parameters.AddWithValue("$id", key);
                    update.ExecuteNonQuery();
                }

                var started = Stopwatch.GetTimestamp();
                var found = _texts?.Refresh((string)key) ?? _numbers!.Refresh((long)key);
                _refreshes.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                found.ShouldBeTrue();
            }
        }

        public void MeasureSecondSync()
        {
            var clock = Stopwatch.StartNew();
            Sync();
            _secondSync = clock.Elapsed;
        }

        /// <summary>The statement a text index runs once per sync to count the rows without a key (ADR-0080, decision 6).</summary>
        public void MeasureRowsWithoutAKey()
        {
            if (!_variant.IsText)
            {
                return;
            }

            const string HasText = "h.\"name\" IS NOT NULL AND h.\"name\" <> ''";
            const string Key = "h.\"id\" COLLATE BINARY";
            var clock = Stopwatch.StartNew();
            _database.Scalar<long>(
                $"SELECT (SELECT count(*) FROM \"tag\" h WHERE {Key} IS NULL AND {HasText}) "
                + $"+ (SELECT count(*) FROM \"tag\" h WHERE {Key} = '' AND {HasText}) "
                + $"+ (SELECT count(*) FROM \"tag\" h WHERE {Key} >= x'' AND {HasText});").ShouldBe(0);
            _rowsWithoutAKey = clock.Elapsed;
        }

        public string Row() =>
            $"| {_variant.Name} | {FirstSync.TotalSeconds:F1} s | {_secondSync.TotalSeconds:F1} s | {IndexBytes / 1024.0 / 1024.0:F1} MB "
            + $"| {Milliseconds(_prefix)} | {Milliseconds(_fts)} | {Milliseconds(_refreshes)} "
            + $"| {(_variant.IsText ? $"{_rowsWithoutAKey.TotalMilliseconds:F1} ms" : "—")} |";

        public void Dispose()
        {
            _catalog.Dispose();
            _database.Dispose();
        }
    }
}
