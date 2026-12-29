using Shouldly;
using static Nordmann.LUI.Integration.Tests.Linked.LinkedSyncScene;
using static Nordmann.LUI.Integration.Tests.Linked.LinkedTable;

namespace Nordmann.LUI.Integration.Tests.Linked;

/// <summary>
/// The linked sync in batches (#271, ADR-0077, extending ADR-0016): the rows of the table are read in the order of their key,
/// <c>BatchSize</c> at a time, each batch in a transaction of its own — there is no clear at the start. What is left of the
/// previous state is removed at the end by its <b>generation</b>; a row that is deleted is gone after the sync; and the report
/// counts what was written and what was removed.
/// <para>
/// The sync is driven from inside: <c>LuiSyncOptions.Progress</c> is called after every batch, outside of every lock, on the
/// thread of the sync — a test that wants something to happen between two batches does it there, and nothing waits for a clock.
/// </para>
/// </summary>
public sealed class LinkedSyncBatchTests
{
    [Fact]
    public void A_search_during_the_sync_never_sees_an_empty_index()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 60);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        tags.Sync();

        var counts = new List<long>();
        var hits = new List<int>();
        tags.Sync(new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = Hear(_ =>
            {
                counts.Add(tags.Count());
                hits.Add(tags.Search("kuchen", Everything).Hits.Count);
            }),
        });

        counts.Count.ShouldBeGreaterThanOrEqualTo(6, "the index is looked at after every batch");
        counts.ShouldAllBe(count => count == 60, "the old entries stay until the new ones replace them: the index is never empty and never short");
        hits.ShouldAllBe(found => found == 60, "and every search finds every row — from the first batch to the merge");
    }

    [Fact]
    public void During_the_sync_the_index_is_partly_old_and_partly_new_after_it_all_new()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 40);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        tags.Sync();
        Run(database, "UPDATE tag SET name = 'torte' || id;");

        var newOnes = new List<int>();
        tags.Sync(new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = Hear(report =>
            {
                if (report.Batches > 0 && report.Batches <= 4)
                {
                    newOnes.Add(tags.Search("torte", Everything).Hits.Count);
                    tags.Count().ShouldBe(40, "the entries of the old text are still there for the rows of the batches to come");
                }
            }),
        });

        newOnes.Take(4).ShouldBe([10, 20, 30, 40], "a batch makes its rows new, the rest is the old state — a linked sync is not atomic");
        tags.Search("torte", Everything).Hits.Count.ShouldBe(40);
        tags.Search("kuchen", Everything).Hits.ShouldBeEmpty();
    }

    [Fact]
    public void After_the_sync_the_index_holds_exactly_the_rows_of_the_table()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 45);
        Run(database, "UPDATE tag SET name = NULL WHERE id IN (3, 17); UPDATE tag SET name = '' WHERE id = 30;");
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);

        var report = tags.Sync(new LuiSyncOptions { BatchSize = 7 });

        report.Indexed.ShouldBe(42);
        report.WithoutText.ShouldBe(3);
        tags.Count().ShouldBe(42);
        tags.Check().IsHealthy.ShouldBeTrue();

        Run(database, "DELETE FROM tag WHERE id % 5 = 0; UPDATE tag SET name = 'apfel' || id WHERE id % 4 = 0; INSERT INTO tag(id, name) VALUES (100, 'neu'), (101, 'neuer');");

        var again = tags.Sync(new LuiSyncOptions { BatchSize = 7 });

        again.Indexed.ShouldBe(tags.Count());
        tags.Check().IsHealthy.ShouldBeTrue("every row of the table is in the index as it is now, and nothing else");
        tags.Search("apfel", Everything).Hits.Select(hit => hit.Key).Order().ShouldBe([4, 8, 12, 16, 24, 28, 32, 36, 44]);
        tags.Search("neu", Everything).Hits.Select(hit => hit.Key).Order().ShouldBe([100, 101]);
    }

    [Fact]
    public void The_report_counts_the_batches_what_was_removed_and_the_longest_lock()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 25);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);

        var first = tags.Sync(new LuiSyncOptions { BatchSize = 10 });

        first.Batches.ShouldBe(3);
        first.Removed.ShouldBe(0);
        first.Indexed.ShouldBe(25);
        first.LongestLock.ShouldBeGreaterThan(TimeSpan.Zero);
        first.LongestLock.ShouldBeLessThan(TimeSpan.FromMinutes(1));

        Run(database, "DELETE FROM tag WHERE id IN (2, 4, 6, 24);");
        var second = tags.Sync(new LuiSyncOptions { BatchSize = 10 });

        second.Batches.ShouldBe(3);
        second.Removed.ShouldBe(4, "the four entries whose rows are gone: the ones that kept the generation of the sync before");
        second.Indexed.ShouldBe(21);
        tags.Sync(new LuiSyncOptions { BatchSize = 1 }).Batches.ShouldBe(21, "a batch is BatchSize rows of the table");
    }

    [Fact]
    public void A_key_out_of_range_is_counted_once_wherever_the_batches_end()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 10);
        Run(database, "INSERT INTO tag(id, name) VALUES (-3, 'negativ'), (5000000000, 'riesig'), (6000000000, 'riesiger'), (-4, NULL);");
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);

        var report = tags.Sync(new LuiSyncOptions { BatchSize = 3 });

        report.KeyOutOfRange.ShouldBe(3);
        report.WithoutText.ShouldBe(1, "the row without a name is left out for that, whatever its key; the others for their keys");
        report.Indexed.ShouldBe(10);
        tags.Check().IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void Progress_is_told_after_every_batch_and_at_the_end_with_the_merge_done()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 25);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        var reports = new List<LuiSyncReport>();

        tags.Sync(new LuiSyncOptions { BatchSize = 10, Progress = Hear(reports.Add) });

        reports.Take(3).Select(report => (report.Read, report.Batches)).ShouldBe([(10L, 1), (20L, 2), (25L, 3)]);
        reports.Take(3).ShouldAllBe(report => !report.Merged);
        reports[^1].Merged.ShouldBeTrue("the last report says that the sync is through, the merge included");
        reports[^1].Batches.ShouldBe(3);
    }

    [Fact]
    public void Every_sync_takes_the_next_generation_and_every_row_of_the_index_carries_it()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 30);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);

        Generation(database).ShouldBe(0, "no sync yet");
        tags.Sync(new LuiSyncOptions { BatchSize = 8 });
        Generation(database).ShouldBe(1);
        Entries(database, "SELECT count(*) FROM lui_tags_entries WHERE sync_generation = 1").ShouldBe(30);

        tags.Sync(new LuiSyncOptions { BatchSize = 8 });
        Generation(database).ShouldBe(2);
        Entries(database, "SELECT count(*) FROM lui_tags_entries WHERE sync_generation = 2").ShouldBe(30, "two syncs in a row: the second one rewrote every row");
        Entries(database, "SELECT count(*) FROM lui_tags_entries WHERE sync_generation <> 2").ShouldBe(0);
    }

    [Fact]
    public void The_table_of_LUI_has_a_generation_column_that_cannot_be_null_and_an_index_on_it()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        using var catalog = database.Open();
        _ = catalog.Create(LinkedTags);

        database.Scalar<string>("SELECT type || ' ' || \"notnull\" FROM pragma_table_info('lui_tags_entries') WHERE name = 'sync_generation'").ShouldBe("INTEGER 1");
        Entries(database, "SELECT count(*) FROM sqlite_master WHERE type = 'index' AND tbl_name = 'lui_tags_entries' AND name = 'lui_tags_entries_sync_generation'").ShouldBe(1);
        database.Scalar<string>("SELECT sql FROM sqlite_master WHERE name = 'lui_tags_entries_sync_generation'").ShouldContain("(sync_generation)");
    }

    [Fact]
    public void A_row_that_a_refresh_wrote_beside_the_sync_stays_when_the_old_generation_is_removed()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 30);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        tags.Sync();

        tags.Sync(new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = Hear(report =>
            {
                if (report.Batches == 1)
                {
                    // a key below the ones the first batch took: its range is done, and no batch of this sync will see it
                    Insert(database, (0, "frisch", 5));
                    tags.Refresh(0).ShouldBeTrue();
                }
            }),
        });

        tags.Search("frisch").Hits.ShouldHaveSingleItem().Key.ShouldBe(0, "the row carries the generation of the sync beside which it was written");
        tags.Count().ShouldBe(31);
    }

    [Fact]
    public void A_row_deleted_before_the_sync_is_gone_after_it()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 30);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        tags.Sync();
        tags.Search("kuchen12").Hits.ShouldHaveSingleItem();

        Run(database, "DELETE FROM tag WHERE id = 12;");
        tags.Sync(new LuiSyncOptions { BatchSize = 10 });

        tags.Search("kuchen12").Hits.ShouldBeEmpty();
        tags.Count().ShouldBe(29);
        tags.Check().IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void A_row_deleted_during_the_sync_is_gone_after_ApplyPending()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 30);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        tags.CreateTriggers();
        tags.Sync();

        tags.Sync(new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = Hear(report =>
            {
                if (report.Batches == 1)
                {
                    // 3 is in the range the first batch did; 25 is in one that is still to come
                    Run(database, "DELETE FROM tag WHERE id IN (3, 25);");
                }
            }),
        });

        tags.Search("kuchen25").Hits.ShouldBeEmpty("the batch of its range did not find the row, and the old entry went with the old generation");
        tags.Pending().ShouldBe(2, "the triggers noted both");
        tags.ApplyPending().ShouldBe(2);
        tags.Search("kuchen3", Everything).Hits.Select(hit => hit.Key).ShouldNotContain(3);
        tags.Count().ShouldBe(28);
        tags.Check().IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void A_row_deleted_during_the_sync_without_triggers_is_gone_after_the_next_sync()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 30);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        tags.Sync();

        tags.Sync(new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = Hear(report =>
            {
                if (report.Batches == 1)
                {
                    Run(database, "DELETE FROM tag WHERE id IN (3, 25);");
                }
            }),
        });

        tags.Search("kuchen25").Hits.ShouldBeEmpty();
        tags.Count().ShouldBe(29, "the entry of 3 is in a range that was done: nothing noted the delete");
        tags.Check().Extra.ShouldBe(1);

        tags.Sync();

        tags.Count().ShouldBe(28);
        tags.Check().IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void A_row_that_a_refresh_wrote_beside_the_sync_and_that_is_deleted_before_its_batch_is_gone_after_the_sync()
    {
        // review of #291, B1: the refresh writes an entry for a row in a range the sync has not reached; the row goes before the batch comes
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 30);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        tags.Sync();

        var report = tags.Sync(new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = Hear(report =>
            {
                if (report.Batches == 1 && !report.Merged)
                {
                    tags.Refresh(25).ShouldBeTrue();
                    tags.Refresh(26).ShouldBeTrue();
                    Run(database, "DELETE FROM tag WHERE id = 25; UPDATE tag SET name = NULL WHERE id = 26;");
                }
            }),
        });

        report.Removed.ShouldBe(2, "the two entries the refresh wrote beside the sync were removed by a batch, and the report counts them");
        tags.Count().ShouldBe(28, "neither the deleted row nor the one without a text is in the index: the batch of their range did not take them, and the entries a refresh wrote are not 'reached by the sync'");
        tags.Search("kuchen25").Hits.ShouldBeEmpty();
        tags.Search("kuchen26").Hits.ShouldBeEmpty();
        tags.Check().IsHealthy.ShouldBeTrue();
    }

    [Fact]
    public void A_row_that_ApplyPending_wrote_beside_the_sync_and_that_is_deleted_before_its_batch_is_gone_after_ApplyPending()
    {
        // review of #291, B1, with the triggers: the outbox must still hold the key when the sync is through
        using var database = new TestDatabase();
        Run(database, Table);
        Fill(database, 30);
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        tags.CreateTriggers();
        tags.Sync();

        tags.Sync(new LuiSyncOptions
        {
            BatchSize = 10,
            Progress = Hear(report =>
            {
                if (report.Batches == 1 && !report.Merged)
                {
                    Run(database, "UPDATE tag SET name = 'frisch' WHERE id = 25;");
                    tags.ApplyPending().ShouldBe(1);
                    Run(database, "DELETE FROM tag WHERE id = 25;");
                }
            }),
        });

        tags.Pending().ShouldBe(1, "the delete is noted, and nothing the batches did forgets the note: no batch wrote an entry for the row");
        tags.ApplyPending().ShouldBe(1);
        tags.Count().ShouldBe(29);
        tags.Check().IsHealthy.ShouldBeTrue();
        tags.Search("frisch").Hits.ShouldBeEmpty();
    }

    [Fact]
    public void The_report_counts_the_rows_the_sync_wrote_and_the_rows_it_removed()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "kuchen", 5), (2, "torte", 5), (3, "keks", 5), (4, "brot", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);

        var first = tags.Sync();
        var unchanged = tags.Sync();
        Run(database, "UPDATE tag SET name = 'zimtstern' WHERE id = 1; UPDATE tag SET usage_count = 9 WHERE id = 2; DELETE FROM tag WHERE id = 4;");
        var changed = tags.Sync();

        first.Written.ShouldBe(4, "every row of a new index is written");
        (unchanged.Written, unchanged.Removed).ShouldBe((0, 0), "a sync of an unchanged table writes and removes nothing");
        unchanged.Indexed.ShouldBe(4, "Indexed counts the entries of the index, not what the sync wrote");
        (changed.Written, changed.Removed, changed.Indexed).ShouldBe((2, 1, 3), "a new text and a new weight are written, the row that is gone is removed");
    }

    [Fact]
    public void The_report_of_an_index_with_text_keys_counts_the_rows_the_sync_wrote_and_removed()
    {
        using var database = new TestDatabase();
        Run(database, "CREATE TABLE tag(id TEXT PRIMARY KEY, name TEXT, usage_count INTEGER NOT NULL DEFAULT 0) WITHOUT ROWID;");
        Run(database, "INSERT INTO tag VALUES ('a', 'kuchen', 5), ('b', 'torte', 5), ('c', 'keks', 5);");
        using var catalog = database.Open();
        var tags = catalog.Create(new LuiLinkedIndexDefinition<string>("tags_by_text", index => index.SingleWord().LinkTo("tag", "id", "name", weight: "usage_count")));

        var first = tags.Sync();
        var unchanged = tags.Sync();
        Run(database, "UPDATE tag SET name = 'zimtstern' WHERE id = 'a'; DELETE FROM tag WHERE id = 'c';");
        var changed = tags.Sync();

        (first.Written, unchanged.Written, unchanged.Removed).ShouldBe((3, 0, 0));
        (changed.Written, changed.Removed).ShouldBe((1, 1));
    }

    [Fact]
    public void A_sync_after_a_refresh_writes_nothing_also_for_texts_with_characters_that_are_more_than_one_byte()
    {
        // issue #336: a refresh reads the bytes of the text once and takes the fingerprint and the string from them — the fingerprint a sync takes
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "Äpfel & Öl", 5), (2, "Straße", 5), (3, "Schneemann ☃", 5), (4, "Pferd 🐎 und Käse", 5), (5, "plain", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(LinkedTags);
        tags.Sync();
        Run(database, "UPDATE tag SET name = name || ' neu' WHERE id IN (1, 2, 3, 4);");
        for (var id = 1; id <= 4; id++)
        {
            tags.Refresh(id).ShouldBeTrue();
        }

        var report = tags.Sync();

        report.Written.ShouldBe(0, "the fingerprint of a refresh is the one a sync takes for the same row");
        tags.Search("Straße neu").Hits.ShouldHaveSingleItem().Key.ShouldBe(2);
        tags.Search("Käse neu").Hits.ShouldHaveSingleItem().Key.ShouldBe(4);
    }
}
