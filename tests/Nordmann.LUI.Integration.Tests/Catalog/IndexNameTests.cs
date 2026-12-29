using Shouldly;

namespace Nordmann.LUI.Integration.Tests.Catalog;

/// <summary>
/// The name of an index (ADR-0006): it matches a pattern, and a name that could collide with the tables of another index
/// is refused.
/// </summary>
public sealed class IndexNameTests
{
    [Theory]
    [InlineData("")]
    [InlineData("Recipes")]
    [InlineData("1recipes")]
    [InlineData("re-cipes")]
    [InlineData("rezepte; drop table lui_meta")]
    [InlineData("a123456789012345678901234567890123456789012")]
    public void A_name_that_does_not_match_the_pattern_is_refused(string name)
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();

        // a definition that is not valid is a configuration error that names the definition (ADR-0073); the rule of the name is the cause
        var exception = Should.Throw<LuiConfigurationException>(() => catalog.Create(new LuiIndexDefinition<long>(name, index => index.SingleWord())));
        exception.Message.ShouldContain("^[a-z][a-z0-9_]{0,40}$");
        exception.InnerException.ShouldBeOfType<ArgumentException>().ParamName.ShouldBe("name");
    }

    [Theory]
    [InlineData("meta")]
    [InlineData("tags_fts")]
    [InlineData("tags_fts_data")]
    [InlineData("tags_rowid")]
    [InlineData("tags_p1")]
    [InlineData("tags_p2")]
    [InlineData("tags_content")]
    [InlineData("tags_entries")]
    public void A_name_that_could_collide_with_the_objects_of_another_index_is_refused(string name)
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();

        Should.Throw<LuiConfigurationException>(() => catalog.Create(new LuiIndexDefinition<long>(name, index => index.SingleWord()))).Message.ShouldContain("reserved");
    }

    [Theory]
    [InlineData("a")]
    [InlineData("recipes")]
    [InlineData("my_tags_2")]
    [InlineData("a1234567890123456789012345678901234567890")]
    public void A_name_that_matches_the_pattern_is_accepted(string name)
    {
        using var database = new TestDatabase();
        using var catalog = database.Open();

        Should.NotThrow(() => catalog.Create(new LuiIndexDefinition<long>(name, index => index.SingleWord())));
    }
}
