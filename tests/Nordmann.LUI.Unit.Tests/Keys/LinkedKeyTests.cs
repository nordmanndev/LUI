using Nordmann.LUI.Schema;
using Shouldly;

namespace Nordmann.LUI.Unit.Tests.Keys;

/// <summary>
/// The key of a linked index as <c>LinkedIndex</c> and <c>LinkedSync</c> hold it (issue #267): a number today, a text for a
/// table with text keys. The equality is the one <c>RefreshMany</c> counts a key that comes twice with.
/// </summary>
public sealed class LinkedKeyTests
{
    [Fact]
    public void A_number_is_the_value_of_its_parameter_and_is_shown_in_invariant_digits()
    {
        var key = LinkedKey.Of(-42);

        key.IsText.ShouldBeFalse();
        key.Value.ShouldBe(-42L);
        key.Display().ShouldBe("-42");
    }

    [Fact]
    public void A_text_is_the_value_of_its_parameter_and_is_shown_as_it_is()
    {
        var key = LinkedKey.Of("01JC0FFEE");

        key.IsText.ShouldBeTrue();
        key.Value.ShouldBe("01JC0FFEE");
        key.Display().ShouldBe("01JC0FFEE");
    }

    [Fact]
    public void A_key_that_comes_twice_is_one_key()
    {
        LinkedKey[] keys = [LinkedKey.Of(7), LinkedKey.Of(8), LinkedKey.Of(7), LinkedKey.Of("a"), LinkedKey.Of("a"), LinkedKey.Of("A")];

        keys.Distinct().Count().ShouldBe(4, "7, 8, 'a' and 'A' — a text is compared as it is, and never with a number");
    }
}
