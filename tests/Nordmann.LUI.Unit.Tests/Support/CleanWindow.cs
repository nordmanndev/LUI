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
    /// Warms the call up, measures the windows of <see cref="AllocationProbe.IterationsPerWindow"/>
    /// calls that <see cref="Decide"/> asks for, and gives its verdict with the report of the
    /// windows measured.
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

        // the probes and the two delegates are allocated before the first window, and the report
        // is written after the last one: nothing of the rule's own may land inside a window.
        var probes = new AllocationProbe[Windows];
        for (var w = 0; w < Windows; w++)
        {
            probes[w] = new AllocationProbe(windows: 1, iterations: AllocationProbe.IterationsPerWindow);
        }

        Func<int, long> measure = w => probes[w].Measure(call);
        Func<int, int> allocatingIterations = w => probes[w].AllocatingIterations;

        var clean = Decide(measure, allocatingIterations, out var measured);
        return new CleanWindowResult(clean, warm, measured, Report(probes, measured));
    }

    /// <summary>
    /// The decision of the rule, apart from the measurement (review of pull request 306): it asks
    /// for the windows it needs, one after the other, and is tested on windows that are written
    /// down — a one-off of the runtime cannot change what the tests of the rule see.
    /// </summary>
    /// <param name="measure">Measures the window of the number and gives its bytes.</param>
    /// <param name="allocatingIterations">The iterations of a measured window that allocated.</param>
    /// <param name="measured">The windows that were measured.</param>
    /// <returns>Whether the measure allocates nothing by the rule.</returns>
    public static bool Decide(Func<int, long> measure, Func<int, int> allocatingIterations, out int measured)
    {
        // the first window: clean passes, more than one allocating iteration fails at once
        measured = 1;
        var clean = measure(0) == 0;

        // a one-off in the first window: the next two windows have to be clean, both of them —
        // an allocation that comes back within two hundred calls is not forgiven
        if (!clean && allocatingIterations(0) == 1)
        {
            clean = true;
            while (measured < Windows)
            {
                if (measure(measured++) != 0)
                {
                    clean = false;
                    break;
                }
            }
        }

        return clean;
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
