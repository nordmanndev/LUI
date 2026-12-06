using Shouldly;

namespace Nordmann.LUI.Unit.Tests.Similarity;

/// <summary>
/// The rule of the clean window (issue #285, ADR-0079): what it forgives and what it does not.
/// <para>
/// The calls here allocate on purpose, at the call they are told to: the rule is measured on
/// what it decides, not on a runner that happens to be quiet. The calls are counted from the
/// first call of the warm-up; the warm-up is a window long, so the call
/// <see cref="AllocationProbe.IterationsPerWindow"/> is the first of the first measured window.
/// </para>
/// </summary>
public sealed class CleanWindowTests
{
    private const int Window = AllocationProbe.IterationsPerWindow;

    private static object? _kept;

    [Fact]
    public void A_call_that_allocates_nothing_has_a_clean_window()
    {
        var result = CleanWindow.Measure(() => 1d);

        result.Clean.ShouldBeTrue(result.Report);
        result.Report.ShouldContain("windows measured: 1 of 3");
    }

    [Fact]
    public void A_one_off_inside_the_window_is_measured_again()
    {
        // one iteration of the first window allocates once — the shape of the runtime's
        // one-off (issue #165: 7312 bytes, one iteration, the first window); the two windows
        // after it are clean
        var result = CleanWindow.Measure(AllocatingAt(Window + 17));

        result.Clean.ShouldBeTrue(result.Report);
        result.Report.ShouldContain("windows measured: 3 of 3");
        result.Report.ShouldContain("iteration 17:");
    }

    [Fact]
    public void A_call_that_allocates_every_time_fails_in_the_first_window()
    {
        var result = CleanWindow.Measure(AllocatingEvery(1));

        result.Clean.ShouldBeFalse("an allocation of every call is the allocation of the measure");
        result.Report.ShouldContain("windows measured: 1 of 3");
    }

    [Fact]
    public void Two_allocating_iterations_in_one_window_are_no_one_off()
    {
        // an allocation that recurs inside a window is not forgiven, even when the next
        // window would have been clean
        var result = CleanWindow.Measure(AllocatingAt(Window + 3, Window + 60));

        result.Clean.ShouldBeFalse("two iterations that allocate are no one-off of the runtime");
        result.Report.ShouldContain("windows measured: 1 of 3");
    }

    [Fact]
    public void An_allocation_once_in_every_window_fails_the_rule()
    {
        // once in a hundred calls: the first window has a single allocating iteration, and the
        // next window has one too — the rule fails on it, as the single window did before
        var result = CleanWindow.Measure(AllocatingEvery(Window));

        result.Clean.ShouldBeFalse("an allocation in every window is the allocation of the measure");
        result.Report.ShouldContain("windows measured: 2 of 3");
    }

    [Fact]
    public void An_allocation_that_comes_back_within_two_hundred_calls_fails_the_rule()
    {
        // once in a hundred and fifty calls: the first window has one allocating iteration and
        // the second is clean — the third has the allocation again (review of pull request 306:
        // the single window caught this measure every time)
        var result = CleanWindow.Measure(AllocatingEvery(150));

        result.Clean.ShouldBeFalse("an allocation that comes back is the allocation of the measure");
        result.Report.ShouldContain("windows measured: 3 of 3");
    }

    /// <summary>A call that allocates at the given calls, counted from the first call of the warm-up.</summary>
    private static Func<double> AllocatingAt(params int[] calls)
    {
        var count = 0;
        return () =>
        {
            if (Array.IndexOf(calls, count++) >= 0)
            {
                _kept = new byte[64];
            }

            return 1d;
        };
    }

    /// <summary>A call that allocates at every call whose number is a multiple of the period.</summary>
    private static Func<double> AllocatingEvery(int period)
    {
        var count = 0;
        return () =>
        {
            if (count++ % period == 0)
            {
                _kept = new byte[64];
            }

            return _kept is null ? 0d : 1d;
        };
    }
}
