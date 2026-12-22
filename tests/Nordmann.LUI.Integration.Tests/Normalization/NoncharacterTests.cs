using Nordmann.LUI.Normalization;
using Shouldly;

namespace Nordmann.LUI.Integration.Tests.Normalization;

/// <summary>
/// LUI folds the noncharacters U+FFFE and U+FFFF to U+FFFD itself, on both sides of the rule (issue #416, ADR-0091): the
/// tokenizer of SQLite 3.53 does it, the one of 3.54 leaves them as they are — and an index has to work with both.
/// <para>
/// The assertions compare <see cref="Spelled"/> texts: a result of the test platform whose message holds a noncharacter is lost, and
/// the run reports green without the test that failed.
/// </para>
/// </summary>
public sealed class NoncharacterTests
{
    private const string Text = "kuchen\uFFFE\uFFFFblech";
    private const string Folded = "kuchen\uFFFD\uFFFDblech";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_sql_side_and_the_normalizer_fold_them_to_the_replacement_character(bool german)
    {
        using var probe = new TokenizerProbe();

        Spelled(probe.Scalar(SqlNormalizer.Transliteration("$value", german), Text))
            .ShouldBe(Spelled(Folded), "before the tokenizer reads the text");
        Spelled(Normalizer.ToSearchForm(Text, new NormalizationOptions { GermanTransliteration = german })).ShouldBe(Spelled(Folded));
    }

    [Fact]
    public void The_probe_does_not_ask_the_tokenizer_for_them()
    {
        // one of the two tables disagrees with the SQLite that is loaded, whichever it is: neither may refuse it
        var unchanged = TokenizerFold.Listed.Select(e => e.From is 0xFFFE or 0xFFFF ? (e.From, (char)e.From) : e).ToArray();

        TokenizerFold.Listed.Count(e => e.From is 0xFFFE or 0xFFFF).ShouldBe(2, "the table lists both");
        FoldProbe.Verify(TokenizerFold.Listed).Select(m => m.CodePoint).ShouldBeEmpty();
        FoldProbe.Verify(unchanged).Select(m => m.CodePoint).ShouldBeEmpty();
    }

    [Fact]
    public void The_probe_asks_for_the_replacement_character()
    {
        // what LUI makes of the two reaches the tokenizer, so the tokenizer has to leave it alone; the table does not list it
        var probed = FoldProbe.CodePoints(TokenizerFold.Listed.Select(e => e.From));

        TokenizerFold.Listed.Select(e => e.From).ShouldNotContain(0xFFFD);
        probed.ShouldContain(0xFFFD);
        probed.ShouldNotContain(0xFFFE);
        probed.ShouldNotContain(0xFFFF);
    }

    [Fact]
    public void The_fingerprint_of_the_table_is_the_one_the_files_since_0_5_0_hold()
    {
        // every index holds it, and another one refuses every index that is there: a change is a decision, not a side effect
        TokenizerFold.Version.ShouldBe("1b11178ed3315ff7");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_embedded_index_finds_a_text_that_holds_them(bool multiWord)
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var index = catalog.Create(new LuiIndexDefinition<long>("tags", i => _ = multiWord ? i.MultiWord() : i.SingleWord()));

        index.Upsert(1, Text);

        index.Search(Text).Hits.Select(hit => Spelled(hit.Text)).ShouldBe([Spelled(Text)], "the text itself is not changed");
        index.Search(Folded).Hits.Count.ShouldBe(1);
        index.Check().IsHealthy.ShouldBeTrue();
        index.Remove(1).ShouldBeTrue();
        index.Search("kuchen").Hits.Count.ShouldBe(0);
        index.Check().IsHealthy.ShouldBeTrue("the removal took every trigram");
    }

    [Fact]
    public void A_linked_index_finds_a_text_that_holds_them()
    {
        using var database = new TestDatabase();
        using (var connection = database.Connect())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "CREATE TABLE tag (id INTEGER PRIMARY KEY, name TEXT); INSERT INTO tag VALUES (1, $text);";
            command.Parameters.AddWithValue("$text", Text);
            command.ExecuteNonQuery();
        }

        using var catalog = database.Open();
        var index = catalog.Create(new LuiLinkedIndexDefinition<long>("tags", i => i.SingleWord().LinkTo("tag", key: "id", text: "name")));
        index.Sync();

        index.Search(Text).Hits.Select(hit => Spelled(hit.Text)).ShouldBe([Spelled(Text)], "the text itself is not changed");
        index.Search(Folded).Hits.Count.ShouldBe(1);
        index.Check().IsHealthy.ShouldBeTrue();
    }

    /// <summary>The text with every character outside ASCII written as its code point.</summary>
    private static string Spelled(string text) =>
        string.Concat(text.Select(c => c < 0x80 ? c.ToString() : $"<U+{(int)c:X4}>"));
}
