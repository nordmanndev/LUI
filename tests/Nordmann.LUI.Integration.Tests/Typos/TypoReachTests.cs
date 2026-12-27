using Nordmann.LUI.Integration.Tests.Catalog;
using Nordmann.LUI.Normalization;
using Nordmann.LUI.Typos;
using Shouldly;
using static Nordmann.LUI.Integration.Tests.Linked.LinkedTable;

namespace Nordmann.LUI.Integration.Tests.Typos;

/// <summary>
/// The reach of the typo tolerance (ADR-0095): how far into a word a typo is corrected — ten, twelve or fifteen letters. It
/// is the longest beginning the dictionary holds, a setting of the index beside the distance, and part of the stored
/// definition unless it is the default.
/// </summary>
public sealed class TypoReachTests
{
    // d o n a u d a m p f  s  c  h  i  f  f  f  a  h  r  t
    // 1 2 3 4 5 6 7 8 9 10 11 12 13 14 15 16 17 18 19 20 21
    private const string Word = "donaudampfschifffahrt";

    public static TheoryData<LuiTypoReach, string, bool> Errors => new()
    {
        // an early error: every step
        { LuiTypoReach.TenLetters, "doxaudampfschifffahrt", true },
        { LuiTypoReach.TwelveLetters, "doxaudampfschifffahrt", true },
        { LuiTypoReach.FifteenLetters, "doxaudampfschifffahrt", true },

        // the tenth letter, the last of the default
        { LuiTypoReach.TenLetters, "donaudampxschifffahrt", true },

        // letter 11: twelve and fifteen
        { LuiTypoReach.TenLetters, "donaudampfxchifffahrt", false },
        { LuiTypoReach.TwelveLetters, "donaudampfxchifffahrt", true },
        { LuiTypoReach.FifteenLetters, "donaudampfxchifffahrt", true },

        // letter 12, the last of twelve
        { LuiTypoReach.TenLetters, "donaudampfsxhifffahrt", false },
        { LuiTypoReach.TwelveLetters, "donaudampfsxhifffahrt", true },
        { LuiTypoReach.FifteenLetters, "donaudampfsxhifffahrt", true },

        // letters 13, 14 and 15: fifteen only
        { LuiTypoReach.TenLetters, "donaudampfscxifffahrt", false },
        { LuiTypoReach.TwelveLetters, "donaudampfscxifffahrt", false },
        { LuiTypoReach.FifteenLetters, "donaudampfscxifffahrt", true },
        { LuiTypoReach.TwelveLetters, "donaudampfschxfffahrt", false },
        { LuiTypoReach.FifteenLetters, "donaudampfschxfffahrt", true },
        { LuiTypoReach.TwelveLetters, "donaudampfschixffahrt", false },
        { LuiTypoReach.FifteenLetters, "donaudampfschixffahrt", true },

        // letter 16: behind every reach
        { LuiTypoReach.FifteenLetters, "donaudampfschifxfahrt", false },

        // a letter left out behind the tenth: the shorter heads of the reach are asked (issue #381, at every step)
        { LuiTypoReach.TenLetters, "donaudampfchifffahrt", false },
        { LuiTypoReach.TwelveLetters, "donaudampfchifffahrt", true },
        { LuiTypoReach.FifteenLetters, "donaudampfshifffahrt", true },
        { LuiTypoReach.TwelveLetters, "donaudampfscifffahrt", false },
        { LuiTypoReach.FifteenLetters, "donaudampfscifffahrt", true },
    };

    [Theory]
    [MemberData(nameof(Errors))]
    public void An_error_is_corrected_as_far_into_the_word_as_the_reach_goes(LuiTypoReach reach, string typed, bool corrected)
    {
        var dictionary = Dictionary(reach, LuiTypoDistance.OneError, Word);

        // the dictionary has one word: its first correction is that word, or there is none at all
        var corrections = dictionary.Corrections(typed);
        if (corrected)
        {
            corrections.ShouldNotBeEmpty($"{typed} at {reach}");
            corrections[0].ShouldBe(Word, $"{typed} at {reach}");
        }
        else
        {
            corrections.ShouldBeEmpty($"{typed} at {reach}");
        }
    }

    [Theory]
    [InlineData(LuiTypoReach.TenLetters)]
    [InlineData(LuiTypoReach.TwelveLetters)]
    [InlineData(LuiTypoReach.FifteenLetters)]
    public void A_word_shorter_than_the_reach_is_corrected_at_every_step(LuiTypoReach reach)
    {
        var dictionary = Dictionary(reach, LuiTypoDistance.OneError, "kartoffel", "apfelkuchen", "zitronenkuchen");

        Corrects(dictionary, "kartofel", "kartoffel").ShouldBeTrue();
        Corrects(dictionary, "kartoffek", "kartoffel").ShouldBeTrue("the last letter of a word of nine");
        Corrects(dictionary, "apfelkuchex", "apfelkuchen").ShouldBe(reach != LuiTypoReach.TenLetters, "the eleventh letter");
        dictionary.Corrections("kartoffel").ShouldBeEmpty("a word of the index is not corrected");
    }

    [Theory]
    [InlineData(LuiTypoReach.TenLetters)]
    [InlineData(LuiTypoReach.TwelveLetters)]
    [InlineData(LuiTypoReach.FifteenLetters)]
    public void At_two_errors_two_letters_left_out_at_the_end_of_the_reach_are_corrected(LuiTypoReach reach)
    {
        var dictionary = Dictionary(reach, LuiTypoDistance.TwoErrors, Word);

        // two letters left out among the last three of the reach: the head two letters shorter finds the beginning of the reach
        var last = (int)reach;
        var typed = Word.Remove(last - 3, 2);

        Corrects(dictionary, typed, Word).ShouldBeTrue($"{typed} at {reach}");
    }

    [Theory]
    [InlineData(LuiTypoReach.TenLetters)]
    [InlineData(LuiTypoReach.TwelveLetters)]
    [InlineData(LuiTypoReach.FifteenLetters)]
    public void A_surrogate_pair_at_the_end_of_the_reach_is_never_cut(LuiTypoReach reach)
    {
        // the last letter of the reach is a letter of two UTF-16 units (a Gothic letter), and so is the one behind it
        const string Pair = "\U00010330";
        const string Other = "\U00010331";
        var letters = (int)reach;
        var word = new string('a', 1) + "bcdefghijklmnopq"[..(letters - 2)] + Pair + Other + "xyz";
        var dictionary = Dictionary(reach, LuiTypoDistance.OneError, word);

        // an error in the second letter: the head ends with the whole pair, and the rest starts with the whole next one
        var typed = string.Concat("a", "z", word.AsSpan(2));
        dictionary.Corrections(typed).ShouldBe([word]);

        // the letter of the reach itself is wrong, a pair for a pair
        var wrongPair = string.Concat(word.AsSpan(0, letters - 1), Other, word.AsSpan(letters + 1));
        dictionary.Corrections(wrongPair).ShouldBe([word]);

        // an error behind the reach is not corrected, and the input is a beginning of the word up to there
        var behind = string.Concat(word.AsSpan(0, letters + 1), Pair, "xyz");
        dictionary.Corrections(behind).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(LuiTypoReach.TenLetters, false)]
    [InlineData(LuiTypoReach.TwelveLetters, true)]
    [InlineData(LuiTypoReach.FifteenLetters, true)]
    public void A_single_write_is_learned_with_the_reach_of_the_index(LuiTypoReach reach, bool corrected)
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        var words = catalog.Create(new LuiIndexDefinition<long>("words", index => index.SingleWord().TypoTolerance().TypoReach(reach)));
        words.Upsert(1, "Kartoffel", 1);
        words.WarmUpTypoDictionary();

        // written after the build: the dictionary learns it, with the beginnings of its reach
        words.Upsert(2, "Donaudampfschifffahrt", 1);
        words.UpsertMany([new LuiEntry<long>(3, "Zitronenkuchenrezept")]);

        words.Search("donaudampfsxhifffahrt").CorrectedTo.ShouldBe(corrected ? Word : null, "a single write");
        words.Search("zitronenkuxhenrezept").CorrectedTo.ShouldBe(corrected ? "zitronenkuchenrezept" : null, "many entries at once");
        words.Search("doxaudampfschifffahrt").CorrectedTo.ShouldBe(Word, "an early error, at every reach");
    }

    [Theory]
    [InlineData("\"TenLetters\"")]
    [InlineData("10")]
    [InlineData("null")]
    public void A_stored_definition_that_names_the_default_is_the_definition_without_a_reach(string stored)
    {
        using var database = new TestDatabase();
        var definition = new LuiIndexDefinition<long>("city", index => index.SingleWord().TypoTolerance());
        using (var first = database.Open())
        {
            first.Create(definition).Upsert(1, "Donaudampfschifffahrt", 1);
        }

        Run(database, $"UPDATE lui_meta SET definition = replace(definition, '}}', ',\"typoReach\":{stored}}}') WHERE index_name = 'city';");

        using var catalog = database.Open();
        var index = catalog.Index(definition);

        index.TypoReach.ShouldBe(LuiTypoReach.TenLetters);
        catalog.Indexes().Single().TypoReach.ShouldBe(LuiTypoReach.TenLetters);
        catalog.WarmUpTypoDictionaries();
        index.Search("donaudsmpfschifffahrt").CorrectedTo.ShouldBe(Word);
    }

    [Fact]
    public void A_stored_reach_of_an_index_that_corrects_nothing_is_not_compared()
    {
        using var database = new TestDatabase();
        var definition = new LuiIndexDefinition<long>("city", index => index.SingleWord());
        using (var first = database.Open())
        {
            first.Create(definition);
        }

        Run(database, "UPDATE lui_meta SET definition = replace(definition, '}', ',\"typoReach\":\"FifteenLetters\"}') WHERE index_name = 'city';");

        using var catalog = database.Open();

        Should.NotThrow(() => catalog.Index(definition));
        catalog.Indexes().Single().TypoReach.ShouldBe(LuiTypoReach.TenLetters);
    }

    [Theory]
    [InlineData("11")]
    [InlineData("0")]
    [InlineData("400")]
    [InlineData("13")]
    [InlineData("\"11\"")]
    public void A_stored_reach_that_is_none_of_the_steps_is_no_definition_of_this_version(string stored)
    {
        using var database = new TestDatabase();
        var definition = new LuiIndexDefinition<long>("city", index => index.SingleWord().TypoTolerance().TypoReach(LuiTypoReach.TwelveLetters));
        using (var first = database.Open())
        {
            first.Create(definition).Upsert(1, "Donaudampfschifffahrt", 1);
        }

        Run(database, $"UPDATE lui_meta SET definition = replace(definition, '\"TwelveLetters\"', '{stored}') WHERE index_name = 'city';");

        using var catalog = database.Open();

        var mismatch = Should.Throw<LuiDefinitionMismatchException>(() => catalog.Index(definition));
        mismatch.Message.ShouldContain("no JSON of this version");
        // and no dictionary is built with it: the warm-up of the indexes of the file refuses it as loudly
        Should.Throw<LuiDefinitionMismatchException>(() => catalog.WarmUpTypoDictionaries()).Message.ShouldContain("no JSON of this version");
    }

    [Fact]
    public void The_reach_is_part_of_the_stored_definition_and_the_default_is_not_stored()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Create(new LuiIndexDefinition<long>("plain", index => index.SingleWord().TypoTolerance()));
        catalog.Create(new LuiIndexDefinition<long>("ten", index => index.SingleWord().TypoTolerance().TypoReach(LuiTypoReach.TenLetters)));
        catalog.Create(new LuiIndexDefinition<long>("twelve", index => index.SingleWord().TypoReach(LuiTypoReach.TwelveLetters).TypoTolerance()));
        catalog.Create(new LuiIndexDefinition<long>("fifteen", index => index.MultiWord().TypoTolerance(LuiTypoDistance.TwoErrors).TypoReach(LuiTypoReach.FifteenLetters)));
        catalog.Create(new LuiIndexDefinition<long>("none", index => index.SingleWord().TypoReach(LuiTypoReach.FifteenLetters)));

        string Stored(string name) => database.Scalar<string>($"SELECT definition FROM lui_meta WHERE index_name = '{name}';");

        // the default leaves the definition as it was before the setting: an index of an earlier version is this text
        Stored("plain").ShouldNotContain("typoReach");
        Stored("ten").ShouldBe(Stored("plain"));
        Stored("twelve").ShouldContain("\"typoReach\":\"TwelveLetters\"");
        Stored("fifteen").ShouldContain("\"typoReach\":\"FifteenLetters\"");
        Stored("none").ShouldNotContain("typoReach", Case.Sensitive, "an index that corrects nothing has no dictionary");

        var reaches = catalog.Indexes().ToDictionary(info => info.Name, info => info.TypoReach, StringComparer.Ordinal);
        reaches["plain"].ShouldBe(LuiTypoReach.TenLetters);
        reaches["ten"].ShouldBe(LuiTypoReach.TenLetters);
        reaches["twelve"].ShouldBe(LuiTypoReach.TwelveLetters);
        reaches["fifteen"].ShouldBe(LuiTypoReach.FifteenLetters);
        reaches["none"].ShouldBe(LuiTypoReach.TenLetters);
    }

    [Fact]
    public void An_opened_index_keeps_its_reach_and_builds_its_dictionary_with_it()
    {
        var definition = new LuiIndexDefinition<long>("words", index => index.SingleWord().TypoTolerance().TypoReach(LuiTypoReach.FifteenLetters));
        using var database = new TestDatabase();
        using (var catalog = database.Open())
        {
            catalog.Create(definition).Upsert(1, "Donaudampfschifffahrt", 1);
        }

        // a new process, the same file: the reach can only come from the file
        using var reopened = database.Open();
        reopened.Indexes().ShouldHaveSingleItem().TypoReach.ShouldBe(LuiTypoReach.FifteenLetters);
        reopened.WarmUpTypoDictionaries();

        var index = reopened.Index(definition);
        index.TypoReach.ShouldBe(LuiTypoReach.FifteenLetters);
        index.Search("donaudampfschxfffahrt").CorrectedTo.ShouldBe(Word);
    }

    [Theory]
    [InlineData(LuiTypoReach.TenLetters, LuiTypoReach.TwelveLetters)]
    [InlineData(LuiTypoReach.TwelveLetters, LuiTypoReach.TenLetters)]
    [InlineData(LuiTypoReach.TwelveLetters, LuiTypoReach.FifteenLetters)]
    public void An_index_that_exists_is_not_created_again_or_opened_with_another_reach(LuiTypoReach stored, LuiTypoReach declared)
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Create(new LuiIndexDefinition<long>("words", index => index.SingleWord().TypoTolerance().TypoReach(stored)));

        var changed = new LuiIndexDefinition<long>("words", index => index.SingleWord().TypoTolerance().TypoReach(declared));

        Should.Throw<LuiDefinitionMismatchException>(() => catalog.Create(changed)).ShouldDifferIn("typoReach");
        Should.Throw<LuiDefinitionMismatchException>(() => catalog.Index(changed)).ShouldDifferIn("typoReach");
    }

    [Fact]
    public void The_reach_of_an_index_that_corrects_nothing_is_not_compared()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();
        catalog.Create(new LuiIndexDefinition<long>("words", index => index.SingleWord()));

        var index = Should.NotThrow(() => catalog.Create(new LuiIndexDefinition<long>("words", index => index.SingleWord().TypoReach(LuiTypoReach.TwelveLetters))));

        index.TypoReach.ShouldBe(LuiTypoReach.TenLetters);
    }

    [Fact]
    public void A_linked_index_takes_the_reach_before_and_behind_the_link_and_with_a_payload()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        Insert(database, (1, "Donaudampfschifffahrt", 1));
        using var catalog = database.Open();

        var before = catalog.Create(new LuiLinkedIndexDefinition<long>(
            "before", index => index.SingleWord().TypoTolerance().TypoReach(LuiTypoReach.TwelveLetters).LinkTo("tag", "id", "name")));
        var behind = catalog.Create(new LuiLinkedIndexDefinition<long>(
            "behind", index => index.SingleWord().LinkTo("tag", "id", "name").TypoTolerance().TypoReach(LuiTypoReach.TwelveLetters)));
        var payload = catalog.Create(new LuiLinkedIndexDefinition<long, string>(
            "payload",
            index => index.SingleWord().LinkTo("tag", "id", "name").TypoReach(LuiTypoReach.TwelveLetters).WithPayload(["color"], row => row.IsNull("color") ? "none" : row.GetString("color")).TypoTolerance()));

        foreach (var name in new[] { "before", "behind", "payload" })
        {
            database.Scalar<string>($"SELECT definition FROM lui_meta WHERE index_name = '{name}';").ShouldContain("\"typoReach\":\"TwelveLetters\"", Case.Sensitive, name);
        }

        before.Sync();
        behind.Sync();
        payload.Sync();
        catalog.WarmUpTypoDictionaries();

        before.TypoReach.ShouldBe(LuiTypoReach.TwelveLetters);
        before.Search("donaudampfsxhifffahrt").CorrectedTo.ShouldBe(Word);
        behind.Search("donaudampfsxhifffahrt").CorrectedTo.ShouldBe(Word);
        payload.Search("donaudampfsxhifffahrt").CorrectedTo.ShouldBe(Word);
        payload.TypoReach.ShouldBe(LuiTypoReach.TwelveLetters);
        before.Search("donaudampfscxifffahrt").CorrectedTo.ShouldBeNull("letter 13 is behind twelve");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    [InlineData(11)]
    [InlineData(16)]
    public void A_reach_that_is_none_of_the_steps_is_refused(int value)
    {
        var reach = (LuiTypoReach)value;
        using var database = new TestDatabase();
        Run(database, Table);
        using var catalog = database.Open();

        Refused(
                () => catalog.Create(new LuiIndexDefinition<long>("words", index => index.SingleWord().TypoTolerance().TypoReach(reach))));
        Refused(
                () => catalog.Create(new LuiLinkedIndexDefinition<long>("tags", index => index.SingleWord().LinkTo("tag", "id", "name").TypoReach(reach))));
        Refused(
                () => catalog.Create(new LuiLinkedIndexDefinition<long, string>(
                    "tags", index => index.SingleWord().LinkTo("tag", "id", "name").WithPayload(["color"], row => row.GetString("color")).TypoReach(reach))));
        catalog.Indexes().ShouldBeEmpty();
    }

    [Fact]
    public void The_distance_set_behind_the_reach_keeps_it_on_the_linked_builders_too()
    {
        using var database = new TestDatabase();
        Run(database, Table);
        using var catalog = database.Open();

        var plain = catalog.Create(new LuiLinkedIndexDefinition<long>(
            "plain", index => index.SingleWord().LinkTo("tag", "id", "name").TypoReach(LuiTypoReach.FifteenLetters).TypoTolerance()));
        var payload = catalog.Create(new LuiLinkedIndexDefinition<long, string>(
            "payload",
            index => index.SingleWord().LinkTo("tag", "id", "name").WithPayload(["color"], row => row.GetString("color"))
                .TypoReach(LuiTypoReach.FifteenLetters).TypoTolerance()));

        plain.TypoReach.ShouldBe(LuiTypoReach.FifteenLetters);
        payload.TypoReach.ShouldBe(LuiTypoReach.FifteenLetters);
    }

    [Fact]
    public void A_dictionary_that_replaces_one_of_another_definition_has_the_reach_of_its_own()
    {
        // an index that was created again under its name with another reach (by another process): the registry of the catalog
        // lets the dictionary of the old definition go and builds one with the reach of the new
        var dictionaries = new TypoDictionaries();
        var texts = new List<(string, int)> { (Word, 1) };
        _ = dictionaries.For("words", NormalizationOptions.Default, () => texts, LuiTypoDistance.OneError, "ten");

        var replaced = dictionaries.For("words", NormalizationOptions.Default, () => texts, LuiTypoDistance.OneError, "fifteen", LuiTypoReach.FifteenLetters);
        replaced.EnsureBuilt(CancellationToken.None);

        Corrects(replaced, "donaudampfschxfffahrt", Word).ShouldBeTrue();
    }

    [Fact]
    public void The_distance_set_again_keeps_the_reach()
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();

        var index = catalog.Create(new LuiIndexDefinition<long>(
            "words", index => index.SingleWord().TypoReach(LuiTypoReach.TwelveLetters).TypoTolerance(LuiTypoDistance.TwoErrors)));

        index.TypoReach.ShouldBe(LuiTypoReach.TwelveLetters);
        index.TypoDistance.ShouldBe(LuiTypoDistance.TwoErrors);
    }

    // the catalog reports what the description of an index threw as a configuration error, with the cause inside
    private static void Refused(Action create) =>
        Should.Throw<LuiConfigurationException>(create).InnerException.ShouldBeOfType<ArgumentOutOfRangeException>().ParamName.ShouldBe("reach");

    private static bool Corrects(TypoDictionary dictionary, string typed, string word) =>
        dictionary.Corrections(typed).Contains(word, StringComparer.Ordinal);

    private static TypoDictionary Dictionary(LuiTypoReach reach, LuiTypoDistance distance, params string[] words)
    {
        var texts = words.Select(word => (word, 1)).ToList();
        var dictionary = new TypoDictionary(NormalizationOptions.Default, () => texts, distance, reach);
        dictionary.EnsureBuilt(CancellationToken.None);
        return dictionary;
    }
}
