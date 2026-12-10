using Shouldly;

namespace Nordmann.LUI.Unit.Tests.Similarity;

/// <summary>
/// The rule of the clean window (issue #285, ADR-0079): what it forgives and what it does not.
/// <para>
/// The decision is tested on windows that are written down — the bytes and the allocating
/// iterations of each window —, not on windows that are measured: a one-off of the runtime in a
/// measured window would change what these tests see, and they exist to absorb it (review of
/// pull request 306). One test measures for real, and it asserts only what a one-off cannot
/// change: an allocation of every call fails — the allocation escapes to a field, so that the
/// JIT cannot remove it.
/// </para>
/// </summary>
public sealed class CleanWindowTests
{
    private const long Bytes = 64;

    /// <summary>
    /// Where the live allocation escapes to: an array that never leaves the call may be removed by
    /// the optimising JIT, and the window then measures nothing (review of pull request 306).
    /// </summary>
    private static byte[]? _sink;

    [Fact]
    public void A_clean_first_window_passes()
    {
        var (clean, measured) = Decide((0, 0), (Bytes, 1), (Bytes, 1));

        clean.ShouldBeTrue();
        measured.ShouldBe(1, "a clean first window needs no other");
    }

    [Fact]
    public void A_one_off_inside_the_window_is_measured_again()
    {
        // one iteration of the first window allocates once — the shape of the runtime's
        // one-off (issue #165: 7312 bytes, one iteration, the first window); the two windows
        // after it are clean
        var (clean, measured) = Decide((7312, 1), (0, 0), (0, 0));

        clean.ShouldBeTrue("a one-off with two clean windows after it is forgiven");
        measured.ShouldBe(3);
    }

    [Fact]
    public void A_call_that_allocates_every_time_fails_in_the_first_window()
    {
        var (clean, measured) = Decide((100 * Bytes, 100), (100 * Bytes, 100), (100 * Bytes, 100));

        clean.ShouldBeFalse("an allocation of every call is the allocation of the measure");
        measured.ShouldBe(1);
    }

    [Fact]
    public void Two_allocating_iterations_in_one_window_are_no_one_off()
    {
        // an allocation that recurs inside a window is not forgiven, even when the next
        // windows would have been clean
        var (clean, measured) = Decide((2 * Bytes, 2), (0, 0), (0, 0));

        clean.ShouldBeFalse("two iterations that allocate are no one-off of the runtime");
        measured.ShouldBe(1);
    }

    [Fact]
    public void An_allocation_once_in_every_window_fails_the_rule()
    {
        // once in a hundred calls: the first window has a single allocating iteration, and the
        // next window has one too — the rule fails on it, as the single window did before
        var (clean, measured) = Decide((Bytes, 1), (Bytes, 1), (Bytes, 1));

        clean.ShouldBeFalse("an allocation in every window is the allocation of the measure");
        measured.ShouldBe(2);
    }

    [Fact]
    public void An_allocation_that_comes_back_within_two_hundred_calls_fails_the_rule()
    {
        // once in a hundred and fifty calls: the first window has one allocating iteration and
        // the second is clean — the third has the allocation again (review of pull request 306:
        // the single window caught this measure every time)
        var (clean, measured) = Decide((Bytes, 1), (0, 0), (Bytes, 1));

        clean.ShouldBeFalse("an allocation that comes back is the allocation of the measure");
        measured.ShouldBe(3);
    }

    [Fact]
    public void A_measure_that_allocates_at_every_call_fails_the_rule_when_it_is_measured()
    {
        // the measurement itself: a call that allocates every time is seen. The array escapes to a
        // field — one that does not may be removed by the JIT, and the window is then clean. A
        // one-off of the runtime can only add to the allocation, so it cannot turn this test green.
        var result = CleanWindow.Measure(() => (_sink = new byte[64]).Length);

        result.Clean.ShouldBeFalse(result.Report);
        result.Report.ShouldContain("iteration 0:");
    }

    /// <summary>The decision of the rule over windows that are written down.</summary>
    private static (bool Clean, int Measured) Decide(params (long Bytes, int Iterations)[] windows)
    {
        var clean = CleanWindow.Decide(w => windows[w].Bytes, w => windows[w].Iterations, out var measured);
        return (clean, measured);
    }
}
