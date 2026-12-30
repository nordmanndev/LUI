using Shouldly;
using static Nordmann.LUI.Integration.Tests.Linked.LinkedSyncScene;
using static Nordmann.LUI.Integration.Tests.Linked.LinkedTable;

namespace Nordmann.LUI.Integration.Tests.Linked;

/// <summary>
/// The typo dictionary after a linked sync (#335, ADR-0077): it is rebuilt once after the batches, and only when the sync changed
/// something or an earlier one ended half way; a refresh teaches a built dictionary the words of the text as .NET reads it.
/// <para>
/// The sync is driven from inside: <c>LuiSyncOptions.Progress</c> is called after every batch, outside of every lock, on the
/// thread of the sync — a test that wants something to happen between two batches does it there, and nothing waits for a clock.
/// </para>
/// </summary>
public sealed class LinkedSyncTypoDictionaryTests
{
    [Fact]
    public void The_typo_dictionary_is_rebuilt_once_after_the_batches_and_not_while_they_run()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "kuchen", 5), (2, "torte", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(Corrected);
        tags.Sync();
        tags.WarmUpTypoDictionary();
        Run(database, "UPDATE tag SET name = 'zimtstern' WHERE id = 1; INSERT INTO tag(id, name) VALUES (3, 'kuchen2');");
        var states = new List<LuiTypoDictionaryState>();

        tags.Sync(new LuiSyncOptions { BatchSize = 1, Progress = Hear(_ => states.Add(tags.TypoDictionaryState)) });

        states.ShouldAllBe(state => state == LuiTypoDictionaryState.Current, "the batches do not touch the dictionary — it is rebuilt after them, from the table as it is then");
        tags.TypoDictionaryState.ShouldBe(LuiTypoDictionaryState.Current);
        tags.Search("zimtsten", new LuiQueryOptions { TypoTolerance = true }).Hits.Select(hit => hit.Text).Contains("zimtstern", StringComparer.Ordinal).ShouldBeTrue("the new word is in the dictionary again");
    }

    [Fact]
    public void A_sync_that_changed_nothing_leaves_the_typo_dictionary_as_it_is()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "kuchen", 5), (2, "kuchem", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(Corrected);
        tags.Sync();
        tags.WarmUpTypoDictionary();
        Run(database, "DELETE FROM tag WHERE id = 2;");
        tags.Refresh(2); // the entry goes, its word lingers in the dictionary (ADR-0025, point 2)

        var report = tags.Sync();

        (report.Written, report.Removed).ShouldBe((0, 0));
        tags.Search("kuchem", new LuiQueryOptions { TypoTolerance = true }).Hits.ShouldBeEmpty("the word that lingers is still known: a rebuild would have corrected the query to 'kuchen'");
    }

    [Fact]
    public void A_sync_that_wrote_a_row_rebuilds_the_typo_dictionary_and_the_word_of_a_row_that_is_gone_leaves_it()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "torte", 5), (2, "kuchem", 5), (3, "kuchen", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(Corrected);
        tags.Sync();
        tags.WarmUpTypoDictionary();
        Run(database, "DELETE FROM tag WHERE id = 2; UPDATE tag SET name = 'zimtstern' WHERE id = 1;");
        tags.Refresh(2);

        var report = tags.Sync();

        report.Written.ShouldBe(1);
        tags.Search("zimtsten", new LuiQueryOptions { TypoTolerance = true }).Hits.Select(hit => hit.Text).Contains("zimtstern", StringComparer.Ordinal).ShouldBeTrue("the new word is in the dictionary");
        tags.Search("kuchem", new LuiQueryOptions { TypoTolerance = true }).Hits.Select(hit => hit.Text).Contains("kuchen", StringComparer.Ordinal).ShouldBeTrue("the dictionary was rebuilt: 'kuchem' is not known any more, the query is corrected to 'kuchen'");
    }

    [Fact]
    public void A_sync_that_removed_a_row_rebuilds_the_typo_dictionary()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "kuchen", 5), (2, "kuchem", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(Corrected);
        tags.Sync();
        tags.WarmUpTypoDictionary();
        Run(database, "DELETE FROM tag WHERE id = 2;");

        var report = tags.Sync();

        (report.Written, report.Removed).ShouldBe((0, 1));
        tags.Search("kuchem", new LuiQueryOptions { TypoTolerance = true }).Hits.Select(hit => hit.Text).Contains("kuchen", StringComparer.Ordinal).ShouldBeTrue("'kuchem' left the dictionary: the query is corrected");
    }

    [Fact]
    public void A_typo_dictionary_that_is_not_built_stays_not_built_after_a_sync()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "kuchen", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(Corrected);

        tags.Sync();
        Run(database, "UPDATE tag SET name = 'zimtstern' WHERE id = 1;");
        tags.Sync();

        tags.TypoDictionaryState.ShouldBe(LuiTypoDictionaryState.NotBuilt);
    }

    [Fact]
    public void A_sync_after_one_that_ended_half_way_rebuilds_the_typo_dictionary_although_it_changes_nothing_itself()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "kuchen", 5), (2, "torte", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(Corrected);
        tags.Sync();
        tags.WarmUpTypoDictionary();
        Run(database, "UPDATE tag SET name = 'zimtstern' WHERE id = 1;");
        using var cancel = new CancellationTokenSource();
        var options = new LuiSyncOptions { BatchSize = 1, Progress = Hear(_ => cancel.Cancel()) };

        Should.Throw<OperationCanceledException>(() => tags.Sync(options, cancel.Token));
        var second = tags.Sync();

        second.Written.ShouldBe(0, "the first sync wrote the row before it was cancelled");
        tags.Search("zimtsten", new LuiQueryOptions { TypoTolerance = true }).Hits.Select(hit => hit.Text).Contains("zimtstern", StringComparer.Ordinal).ShouldBeTrue("the words of the half sync are in the dictionary now");
    }

    [Fact]
    public void A_sync_after_one_that_ended_half_way_on_another_handle_rebuilds_the_typo_dictionary_too()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "kuchen", 5), (2, "torte", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(Corrected);
        tags.Sync();
        tags.WarmUpTypoDictionary();
        Run(database, "UPDATE tag SET name = 'zimtstern' WHERE id = 1;");
        using var cancel = new CancellationTokenSource();
        var options = new LuiSyncOptions { BatchSize = 1, Progress = Hear(_ => cancel.Cancel()) };
        Should.Throw<OperationCanceledException>(() => tags.Sync(options, cancel.Token));

        var other = catalog.Index(Corrected); // another handle of the same index: the dictionary is the same
        var second = other.Sync();

        second.Written.ShouldBe(0);
        tags.Search("zimtsten", new LuiQueryOptions { TypoTolerance = true }).Hits.Select(hit => hit.Text).Contains("zimtstern", StringComparer.Ordinal).ShouldBeTrue("the mark belongs to the dictionary, not to the handle");
    }

    [Fact]
    public void The_mark_of_a_sync_that_ended_half_way_is_cleared_by_the_rebuild_after_it()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "torte", 5), (2, "kuchem", 5), (3, "kuchen", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(Corrected);
        tags.Sync();
        tags.WarmUpTypoDictionary();
        Run(database, "UPDATE tag SET name = 'torten' WHERE id = 1;");
        using var cancel = new CancellationTokenSource();
        Should.Throw<OperationCanceledException>(() => tags.Sync(new LuiSyncOptions { BatchSize = 1, Progress = Hear(_ => cancel.Cancel()) }, cancel.Token));
        tags.Sync().Written.ShouldBe(0, "the cancelled sync wrote the row"); // rebuilds because of the mark and clears it
        Run(database, "DELETE FROM tag WHERE id = 2;");
        tags.Refresh(2); // the entry goes, its word lingers

        var third = tags.Sync();

        (third.Written, third.Removed).ShouldBe((0, 0));
        tags.Search("kuchem", new LuiQueryOptions { TypoTolerance = true }).Hits.ShouldBeEmpty("no rebuild ran: the mark was cleared by the one before");
    }

    [Fact]
    public async Task A_sync_that_ends_while_the_dictionary_is_being_built_makes_the_next_sync_rebuild_it()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "kuchen", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(Corrected);
        tags.Sync();
        Run(database, "INSERT INTO tag(id, name) VALUES (2, 'zimtstern');");
        using var read = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        catalog.Database.Seams.TypoTextsReading = began =>
        {
            if (!began)
            {
                read.Set(); // the build has read the entries: the new row is not among them
                release.Wait(Deadline);
            }
        };
        var warming = Task.Run(() => tags.WarmUpTypoDictionary());
        read.Wait(Deadline).ShouldBeTrue();

        var during = tags.Sync();
        release.Set();
        await warming.WaitAsync(Deadline);
        var after = tags.Sync();

        during.Written.ShouldBe(1);
        after.Written.ShouldBe(0, "the row is in the index since the first sync");
        tags.Search("zimtsten", new LuiQueryOptions { TypoTolerance = true }).Hits.Select(hit => hit.Text).Contains("zimtstern", StringComparer.Ordinal).ShouldBeTrue("the sync after the build rebuilt it with the row of the sync before");
    }

    [Fact]
    public void A_refresh_teaches_a_built_dictionary_the_words_of_a_text_with_characters_that_are_more_than_one_byte()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "kuchen", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(Corrected);
        tags.Sync();
        tags.WarmUpTypoDictionary();
        Run(database, "UPDATE tag SET name = 'Käsekuchen' WHERE id = 1;");

        tags.Refresh(1).ShouldBeTrue();

        tags.Search("Käsekuchn", new LuiQueryOptions { TypoTolerance = true }).Hits.Select(hit => hit.Text).Contains("Käsekuchen", StringComparer.Ordinal).ShouldBeTrue("the string of the text is the one the file holds");
    }

    [Theory]
    [InlineData("UTF-16le")]
    [InlineData("UTF-16be")]
    public void A_refresh_in_a_file_that_stores_its_texts_as_utf_16_teaches_the_dictionary_the_real_words_and_a_sync_writes_nothing_after_it(string encoding)
    {
        // the file of the application can hold its texts in another encoding than the files LUI creates (issue #336, review of #363)
        using var database = new TestDatabase();
        Run(database, $"PRAGMA encoding = '{encoding}';");
        Run(database, Table);
        Insert(database, (1, "kuchen", 5));
        using var catalog = database.Open();
        var tags = catalog.Create(Corrected);
        tags.Sync();
        tags.WarmUpTypoDictionary();
        Run(database, "UPDATE tag SET name = 'Käsekuchen' WHERE id = 1;");

        tags.Refresh(1).ShouldBeTrue();
        var report = tags.Sync();

        report.Written.ShouldBe(0, "the fingerprint of a refresh is the one of a sync, in any encoding");
        tags.Search("Käsekuchn", new LuiQueryOptions { TypoTolerance = true }).Hits.Select(hit => hit.Text).Contains("Käsekuchen", StringComparer.Ordinal).ShouldBeTrue("the dictionary learned the word as the application wrote it");
    }
}
