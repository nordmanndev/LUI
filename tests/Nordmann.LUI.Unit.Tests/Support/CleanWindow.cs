using System.Globalization;
using System.Text;

namespace Nordmann.LUI.Unit.Tests.Support;

/// <summary>
/// The rule of a measure that allocates nothing (issue #285, ADR-0079): a window of a hundred
/// calls has to be clean — 0 bytes, no tolerance.
/// <para>
/// A window can be dirtied from outside: the runtime allocated on the test thread inside the
/// window once, in one iteration, out of many runs (issues #134, #165, #192, #251 — 1832 to
/// 7312 bytes, always gone on the re-run). A first window with exactly one allocating iteration
/// is forgiven when the next two windows — two hundred calls — are both clean. What the rule
/// does <b>not</b> forgive:
/// </para>
/// <list type="bullet">
///   <item>a first window in which more than one iteration allocated — an allocation of the
///   measure recurs, a one-off of the runtime does not;</item>
///   <item>any allocation in the two windows after a one-off — an allocation that comes back
///   within two hundred calls is the measure's.</item>
/// </list>
/// </summary>
internal static class CleanWindow
{
    /// <summary>The windows the rule measures at most.</summary>
    public const int Windows = 3;

    /// <summary>
    /// Warms the call up and measures windows of <see cref="AllocationProbe.IterationsPerWindow"/>
    /// calls until one is clean, or until the rule fails.
    /// </summary>
    public static CleanWindowResult Measure(Func<double> call)
    {
        // the warm-up repeats and uses its result: the type initialisation, the first call and
        // the tiering of the measure belong to the start of the run, not to the measured window
        // (issue #132).
        var warm = 0d;
        for (var i = 0; i < AllocationProbe.IterationsPerWindow; i++)
        {
            warm += call();
        }

        // the probes are allocated before the first window, and the report is written after
        // the last one: nothing of the rule's own may land inside a window.
        var probes = new AllocationProbe[Windows];
        for (var w = 0; w < Windows; w++)
        {
            probes[w] = new AllocationProbe(windows: 1, iterations: AllocationProbe.IterationsPerWindow);
        }

        // the first window: clean passes, more than one allocating iteration fails at once
        var measured = 1;
        var first = probes[0];
        var clean = first.Measure(call) == 0;

        // a one-off in the first window: the next two windows have to be clean, both of them —
        // an allocation that comes back within two hundred calls is not forgiven
        if (!clean && first.AllocatingIterations == 1)
        {
            clean = true;
            while (measured < Windows)
            {
                if (probes[measured++].Measure(call) != 0)
                {
                    clean = false;
                    break;
                }
            }
        }

        return new CleanWindowResult(clean, warm, Report(probes, measured));
    }

    private static string Report(AllocationProbe[] probes, int measured)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"windows measured: {measured} of {Windows}");
        for (var w = 0; w < measured; w++)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"## window {w + 1}");
            text.Append(probes[w].Report());
        }

        return text.ToString();
    }
}
