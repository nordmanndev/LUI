using Nordmann.LUI.Querying;
using Shouldly;

namespace Nordmann.LUI.Unit.Tests.Querying;

/// <summary>
/// The names of the parameters of the hits statement (issue #336, ADR-0032): a table made once, so that a query creates no string for a name.
/// </summary>
public sealed class HitParameterNameTests
{
    [Theory]
    [InlineData(0, "$d0")]
    [InlineData(19, "$d19")]
    [InlineData(999, "$d999")]
    public void The_name_of_a_parameter_is_dollar_d_and_its_place(int index, string name) =>
        HitReader.ParameterName(index).ShouldBe(name);

    [Fact]
    public void A_query_takes_the_same_instance_every_time_it_asks_for_a_name()
    {
        for (var index = 0; index < LuiQueryOptions.MaxResultsLimit; index++)
        {
            ReferenceEquals(HitReader.ParameterName(index), HitReader.ParameterName(index)).ShouldBeTrue($"the name {index} is made once");
        }
    }

    [Fact]
    public void There_is_a_name_for_every_hit_up_to_the_limit_and_none_beyond_it() =>
        Should.Throw<IndexOutOfRangeException>(() => HitReader.ParameterName(LuiQueryOptions.MaxResultsLimit));
}
