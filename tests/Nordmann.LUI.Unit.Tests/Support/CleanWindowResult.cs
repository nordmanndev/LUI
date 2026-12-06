namespace Nordmann.LUI.Unit.Tests.Support;

/// <summary>What the rule of <see cref="CleanWindow"/> saw.</summary>
/// <param name="Clean">Whether a window was clean before the rule failed.</param>
/// <param name="Warm">The sum of the warm-up — it keeps the calls of the warm-up alive.</param>
/// <param name="Report">The windows that were measured, iteration by iteration.</param>
internal sealed record CleanWindowResult(bool Clean, double Warm, string Report);
