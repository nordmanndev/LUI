using System.Globalization;
using System.Text;

namespace Nordmann.LUI.Unit.Tests.Support;

/// <summary>
/// The rule of a measure that allocates nothing (issue #285, ADR-0079): a window of a hundred
/// calls has to be clean — 0 bytes, no tolerance.
/// <para>
/// A window can be dirtied from outside: the runtime allocated on the test thread inside the
/// window once, in one iteration, out of many runs (issues #134, #165, #192, #251 — 1832 to
/// 7312 bytes, always gone on the re-run). Such a window is measured again, at most
/// <see cref="Windows"/> times in all. What the rule does <b>not</b> forgive:
/// </para>
/// <list type="bullet">
///   <item>a window in which more than one iteration allocated — an allocation of the measure
///   recurs, a one-off of the runtime does not;</item>
///   <item>no clean window at all — an allocation once in a hundred calls dirties every
///   window, and the rule fails on it as it failed before.</item>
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

        var measured = 0;
        var clean = false;
        while (measured < Windows)
        {
            var probe = probes[measured++];
            if (probe.Measure(call) == 0)
            {
                clean = true;
                break;
            }

            if (probe.AllocatingIterations > 1)
            {
                break;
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
