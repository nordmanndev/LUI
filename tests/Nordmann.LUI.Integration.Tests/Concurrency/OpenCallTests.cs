using Microsoft.Data.Sqlite;
using Nordmann.LUI.Integration.Tests.Catalog;
using Shouldly;

namespace Nordmann.LUI.Integration.Tests.Concurrency;

/// <summary>
/// The open call under concurrency (ADR-0075, issue #265, review of pull request 286, round 2). The definitions in memory may be
/// stale — another process dropped the index and created it again — and many threads of a host take their handle at once:
/// <b>no call may throw for a stale snapshot</b> when the file holds the index that was declared (a mismatch says "drop it and
/// create it again" — a false one destroys an index), and a definition object has <b>one handle</b>, whoever replaces a handle that
/// failed. The interleavings that matter are made by seams, not by luck; the stress tests beside them only add pressure.
/// </summary>
public sealed class OpenCallTests
{
    private const int Threads = 16;

    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(30);

    private static readonly LuiIndexDefinition<long> Tags = new("tags", index => index.SingleWord());

    private static readonly LuiIndexDefinition<long> Unknown = new("unknown", index => index.SingleWord());

    private static readonly LuiIndexDefinition<long> TagsOfWords = new("tags", index => index.MultiWord());

    // ---- a stale snapshot, a reload that another thread made first -----------------------------------------------------

    [Fact]
    public void A_mismatch_that_was_judged_on_a_snapshot_another_thread_has_replaced_is_decided_again()
    {
        using var database = new TestDatabase();
        using var first = database.Open();
        using var second = database.Open();
        first.Create(TagsOfWords);
        _ = second.Index(TagsOfWords).Count();
        first.DropIndex("tags");
        first.Create(Tags);

        // the thread that judges the stale snapshot is overtaken: another thread reloads before it looks at the counter
        second.StoredIndexes.BeforeCounterCheck = () =>
        {
            second.StoredIndexes.BeforeCounterCheck = null;
            _ = second.StoredIndexes.Reload();
        };

        second.Index(Tags).Kind.ShouldBe(LuiIndexKind.SingleWord, "the file holds the declared index; a mismatch from the stale snapshot is false");
    }

    [Fact]
    public void A_missing_name_that_was_judged_on_a_snapshot_another_thread_has_replaced_is_decided_again()
    {
        using var database = new TestDatabase();
        using var first = database.Open();
        using var second = database.Open();
        Should.Throw<LuiIndexNotFoundException>(() => second.Index(Tags));
        first.Create(Tags);

        second.StoredIndexes.BeforeCounterCheck = () =>
        {
            second.StoredIndexes.BeforeCounterCheck = null;
            _ = second.StoredIndexes.Reload();
        };

        second.Index(Tags).Name.ShouldBe("tags", "the file holds the index now; the remembered missing name is a stale answer");
    }

    [Fact]
    public void Concurrent_open_calls_on_stale_definitions_throw_no_false_mismatch_and_no_false_not_found()
    {
        for (var round = 0; round < 20; round++)
        {
            using var database = new TestDatabase();
            using var first = database.Open();
            using var second = database.Open();
            first.Create(TagsOfWords);
            _ = second.Index(TagsOfWords).Count();
            first.DropIndex("tags");
            first.Create(Tags);

            var failures = new List<Exception>();
            AtTheSameTime.Run(Threads, number =>
            {
                try
                {
                    _ = second.Index(Tags).Name + number;
                }
                catch (Exception exception)
                {
                    lock (failures)
                    {
                        failures.Add(exception);
                    }
                }
            });

            failures.ShouldBeEmpty($"round {round} (stale mismatch): " + string.Join(" | ", failures.Select(failure => failure.GetType().Name)));
        }

        for (var round = 0; round < 20; round++)
        {
            using var database = new TestDatabase();
            using var first = database.Open();
            using var second = database.Open();
            Should.Throw<LuiIndexNotFoundException>(() => second.Index(Tags));
            first.Create(Tags);

            var failures = new List<Exception>();
            AtTheSameTime.Run(Threads, number =>
            {
                try
                {
                    _ = second.Index(Tags).Name + number;
                }
                catch (Exception exception)
                {
                    lock (failures)
                    {
                        failures.Add(exception);
                    }
                }
            });

            failures.ShouldBeEmpty($"round {round} (remembered missing name): " + string.Join(" | ", failures.Select(failure => failure.GetType().Name)));
        }
    }

    // ---- one handle for a definition object --------------------------------------------------------------------------

    [Fact]
    public void A_failed_handle_that_is_replaced_by_two_calls_at_once_gives_one_handle()
    {
        using var database = new TestDatabase();
        using var first = database.Open();
        using var second = database.Open();
        first.Create(Tags);
        var failed = second.Index(Tags);
        first.DropIndex("tags");
        Should.Throw<LuiIndexNotFoundException>(() => failed.Count());
        first.Create(Tags);

        // a second call comes into the slow path while the first one is in it, and finishes completely
        LuiEmbeddedIndex<long>? nested = null;
        second.IndexDirectory.AfterSlowPathStarted = () =>
        {
            second.IndexDirectory.AfterSlowPathStarted = null;
            nested = second.Index(Tags);
        };

        var outer = second.Index(Tags);

        outer.ShouldBeSameAs(nested, "a definition object has one handle");
        second.Index(Tags).ShouldBeSameAs(outer);
        second.DropIndex("tags");
        Should.Throw<LuiIndexNotFoundException>(() => outer.Count(), "the handle that was handed out is the one DropIndex marks — no orphan");
    }

    [Fact]
    public void Concurrent_open_calls_after_a_handle_failed_give_one_handle_that_a_drop_stops()
    {
        for (var round = 0; round < 20; round++)
        {
            using var database = new TestDatabase();
            using var first = database.Open();
            using var second = database.Open();
            first.Create(Tags);
            var failed = second.Index(Tags);
            first.DropIndex("tags");
            Should.Throw<LuiIndexNotFoundException>(() => failed.Count());
            first.Create(Tags);

            var handles = new LuiEmbeddedIndex<long>[Threads];
            AtTheSameTime.Run(Threads, number => handles[number] = second.Index(Tags));

            handles.Distinct().Count().ShouldBe(1, $"round {round}: one handle for one definition object");
            second.DropIndex("tags");
            Should.Throw<LuiIndexNotFoundException>(() => handles[0].Count(), $"round {round}: no handle escaped the drop");
        }
    }

    // ---- a handle that is opened while this catalog drops the index -----------------------------------------------------

    [Fact]
    public void A_handle_that_was_judged_before_a_drop_and_made_after_it_is_not_returned_on_the_old_snapshot()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Create(Tags).Upsert(1, "vegan");
        var fresh = new LuiIndexDefinition<long>("tags", index => index.SingleWord());

        // the call has found "tags" in the definitions of the catalog; DropIndex runs, completely, before the call takes the lock
        catalog.IndexDirectory.BeforeHandleLock = () =>
        {
            catalog.IndexDirectory.BeforeHandleLock = null;
            catalog.DropIndex("tags");
        };

        LuiEmbeddedIndex<long>? handle = null;
        var failure = Record.Exception(() => handle = catalog.Index(fresh));
        catalog.Create(Tags);

        // either the call saw the drop and said so, or the handle it returned is stale — never a handle that works on the index
        // that was created again after the drop
        if (handle is null)
        {
            failure.ShouldBeOfType<LuiIndexNotFoundException>();
        }
        else
        {
            Should.Throw<LuiIndexNotFoundException>(() => handle.Count(), "a handle that DropIndex did not mark escaped it");
        }
    }

    [Fact]
    public void A_handle_that_was_judged_before_a_drop_whose_tables_were_gone_is_not_returned_on_the_old_snapshot()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Create(Tags).Upsert(1, "vegan");
        var fresh = new LuiIndexDefinition<long>("tags", index => index.SingleWord());

        // a migration of the application removed the tables of the index, and the catalog has read the definitions since: the row of
        // the index is all that is left, and the drop below has no table to drop (#287)
        DropTheTablesOfTheIndex(database, "tags");
        Should.Throw<LuiIndexNotFoundException>(() => catalog.Index(Unknown));
        var before = database.Scalar<long>("PRAGMA schema_version;");
        var after = -1L;

        catalog.IndexDirectory.BeforeHandleLock = () =>
        {
            catalog.IndexDirectory.BeforeHandleLock = null;
            catalog.DropIndex("tags");
            after = database.Scalar<long>("PRAGMA schema_version;");
        };

        LuiEmbeddedIndex<long>? handle = null;
        var failure = Record.Exception(() => handle = catalog.Index(fresh));
        after.ShouldNotBe(-1, "the drop ran inside the call");
        catalog.Create(Tags).Upsert(2, "veggie");

        // either the call saw the drop and said so, or the handle it returned is stale — never a handle that works on the index
        // that was created again after the drop
        if (handle is null)
        {
            failure.ShouldBeOfType<LuiIndexNotFoundException>();
        }
        else
        {
            Should.Throw<LuiIndexNotFoundException>(() => handle.Count(), "a handle that DropIndex did not mark escaped it");
        }

        after.ShouldBeGreaterThan(before, "the drop moved the schema counter, though it had no table to drop");
    }

    [Fact]
    public void A_reload_that_read_the_file_before_a_drop_whose_tables_were_gone_does_not_bring_the_index_back()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Create(Tags).Upsert(1, "vegan");
        DropTheTablesOfTheIndex(database, "tags");

        // a reload of another call has read the row of "tags"; the drop runs, completely, before that reload swaps its snapshot in
        catalog.StoredIndexes.BeforeSwap = () =>
        {
            catalog.StoredIndexes.BeforeSwap = null;
            catalog.DropIndex("tags").ShouldBeTrue();
        };
        Should.Throw<LuiIndexNotFoundException>(() => catalog.Index(Unknown));

        Should.Throw<LuiIndexNotFoundException>(() => catalog.Index(new LuiIndexDefinition<long>("tags", index => index.SingleWord())),
            "the snapshot read before the drop is older than the drop's, and does not replace it");
        catalog.Create(Tags).Upsert(2, "veggie");
        catalog.Index(Tags).Count().ShouldBe(1, "the index that was created again, and nothing of the old one");
    }

    [Fact]
    public void Another_catalog_sees_a_drop_whose_tables_were_gone_and_its_handle_fails_for_good()
    {
        using var database = new TestDatabase();
        using var first = database.Open();
        using var second = database.Open();
        first.Create(Tags).Upsert(1, "vegan");
        var handle = second.Index(Tags);
        handle.Count().ShouldBe(1);

        // the other catalog reads the definitions after the migration, and its handle meets the missing tables: both are at the counter
        // of the migration now, and the drop below has no table to drop
        DropTheTablesOfTheIndex(database, "tags");
        Should.Throw<LuiIndexNotFoundException>(() => second.Index(Unknown));
        _ = Record.Exception(() => handle.Count());
        first.DropIndex("tags").ShouldBeTrue();

        // an open call of a known name is a lookup (ADR-0075): the handle it returns sees the drop at its first operation, by the counter
        var opened = second.Index(new LuiIndexDefinition<long>("tags", index => index.SingleWord()));
        Should.Throw<LuiIndexNotFoundException>(() => opened.Count(), "the other catalog sees the drop at its counter");
        Should.Throw<LuiIndexNotFoundException>(() => handle.Count(), "the handle met the drop");

        first.Create(Tags).Upsert(2, "veggie");
        Should.Throw<LuiIndexNotFoundException>(() => handle.Count(), "a handle that met the drop does not answer on the index created again");
        Should.Throw<LuiIndexNotFoundException>(() => opened.Count(), "neither does the one opened after the drop");
        second.Index(new LuiIndexDefinition<long>("tags", index => index.SingleWord())).Count().ShouldBe(1);
    }

    [Fact]
    public void No_handle_that_was_returned_before_DropIndex_returned_answers_after_the_index_was_created_again()
    {
        for (var round = 0; round < 25; round++)
        {
            using var database = new TestDatabase();
            using var catalog = database.Open();
            catalog.Create(Tags);
            var race = new OpenRace(catalog);
            race.Start(4);

            for (var spin = 0; spin < 200; spin++)
            {
                Thread.Yield();
            }

            catalog.DropIndex("tags");
            race.DropReturned();
            catalog.Create(Tags);

            foreach (var handle in race.Stop())
            {
                Should.Throw<LuiIndexNotFoundException>(() => handle.Count(), $"round {round}: a handle that was returned before DropIndex returned works on the new index");
            }
        }
    }

    [Fact]
    public void A_stale_snapshot_whose_row_is_of_another_fold_is_looked_at_against_the_file_and_does_not_fail_for_ever()
    {
        using var database = new TestDatabase();
        using var first = database.Open();
        first.Create(Tags);

        // an index that an older version wrote: the open checks only the LUI format, so the catalog opens
        using (var connection = database.Connect())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE lui_meta SET definition = replace(definition, $fold, 'fold-0') WHERE index_name = 'tags';";
            command.Parameters.AddWithValue("$fold", Nordmann.LUI.Normalization.TokenizerFold.Version);
            command.ExecuteNonQuery();
        }

        using var second = database.Open();
        Should.Throw<LuiDefinitionMismatchException>(() => second.Index(Tags)).Message.ShouldContain("fold-0");

        // a migrator does what the message says
        first.DropIndex("tags");
        first.Create(Tags);

        for (var call = 0; call < 5; call++)
        {
            second.Index(Tags).Count().ShouldBe(0, $"call {call}: the file holds the declared index now");
        }
    }

    [Fact]
    public void A_call_that_waits_for_the_lock_while_DropIndex_marks_and_reads_the_definitions_does_not_escape_it()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Create(Tags);
        using var judged = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        var fresh = new LuiIndexDefinition<long>("tags", index => index.SingleWord());
        LuiEmbeddedIndex<long>? handle = null;
        Exception? failure = null;

        // the call has judged the stored definition and waits in front of the lock of the handles
        catalog.IndexDirectory.BeforeHandleLock = () =>
        {
            catalog.IndexDirectory.BeforeHandleLock = null;
            judged.Set();
            go.Wait(Deadline).ShouldBeTrue("the drop lets the call go");
        };
        var opener = new Thread(() => failure = Record.Exception(() => handle = catalog.Index(fresh))) { IsBackground = true };
        opener.Start();
        judged.Wait(Deadline).ShouldBeTrue("the call judged the definition");

        // in the middle of DropIndex — its handles are marked, its definitions not read again — the call is let go: it comes to the lock,
        // and has to find it taken
        var reloaded = false;
        catalog.IndexDirectory.AfterHandlesMarked = () =>
        {
            catalog.IndexDirectory.AfterHandlesMarked = null;

            // the reload of DropIndex has read the file and not yet replaced the snapshot. With the lock the call cannot pass, and there is
            // nothing to wait for. Without it the call goes first, however late its thread runs: the fault shows every time (#413)
            catalog.StoredIndexes.BeforeSwap = () =>
            {
                catalog.StoredIndexes.BeforeSwap = null;
                reloaded = true;
                if (!catalog.IndexDirectory.HoldsHandleLock)
                {
                    opener.Join(Deadline).ShouldBeTrue("the call takes the lock that DropIndex let go of");
                }
            };
            go.Set();
            _ = opener.Join(TimeSpan.FromMilliseconds(500));
        };
        catalog.DropIndex("tags");
        reloaded.ShouldBeTrue("DropIndex read the definitions again");
        opener.Join(Deadline).ShouldBeTrue("the call ended");
        catalog.Create(Tags);

        if (handle is null)
        {
            failure.ShouldBeOfType<LuiIndexNotFoundException>();
        }
        else
        {
            Should.Throw<LuiIndexNotFoundException>(() => handle.Count(), "the handle was built between the marking and the new definitions: it escaped DropIndex");
        }
    }

    /// <summary>Drops the tables of an index behind the back of LUI, as a migration of the application could: its row in <c>lui_meta</c> stays.</summary>
    private static void DropTheTablesOfTheIndex(TestDatabase database, string name)
    {
        using var connection = database.Connect();
        var tables = new List<string>();
        using (var read = connection.CreateCommand())
        {
            read.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name LIKE $prefix ESCAPE '\\' AND name <> 'lui_meta' AND sql IS NOT NULL;";
            read.Parameters.AddWithValue("$prefix", "lui\\_" + name + "%");
            using var reader = read.ExecuteReader();
            while (reader.Read())
            {
                tables.Add(reader.GetString(0));
            }
        }

        tables.ShouldNotBeEmpty("the index has tables");
        foreach (var table in tables)
        {
            using var drop = connection.CreateCommand();
            drop.CommandText = $"DROP TABLE IF EXISTS \"{table}\";";
            drop.ExecuteNonQuery();
        }
    }

    /// <summary>Threads that open handles of fresh definition objects — every call a first call — and keep those returned before the drop returned.</summary>
    private sealed class OpenRace(LuiCatalog catalog)
    {
        private readonly List<LuiEmbeddedIndex<long>> _before = [];
        private readonly List<Thread> _threads = [];
        private volatile bool _stop;
        private volatile bool _dropReturned;

        internal void Start(int threads)
        {
            for (var number = 0; number < threads; number++)
            {
                var thread = new Thread(Open) { IsBackground = true };
                _threads.Add(thread);
                thread.Start();
            }
        }

        internal void DropReturned() => _dropReturned = true;

        internal LuiEmbeddedIndex<long>[] Stop()
        {
            _stop = true;
            foreach (var thread in _threads)
            {
                thread.Join(TimeSpan.FromSeconds(30)).ShouldBeTrue("the openers ended");
            }

            lock (_before)
            {
                return [.. _before];
            }
        }

        private void Open()
        {
            while (!_stop)
            {
                try
                {
                    var handle = catalog.Index(new LuiIndexDefinition<long>("tags", index => index.SingleWord()));
                    if (!_dropReturned)
                    {
                        lock (_before)
                        {
                            _before.Add(handle);
                        }
                    }
                }
                catch (LuiIndexNotFoundException)
                {
                    // after the drop, before the create
                }
            }
        }
    }
}
