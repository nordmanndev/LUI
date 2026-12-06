namespace Nordmann.LUI.Unit.Tests.Support;

/// <summary>What the rule of <see cref="CleanWindow"/> decided.</summary>
/// <param name="Clean">Whether the measure allocates nothing by the rule: a clean first window, or a one-off in the first
/// window and two clean windows after it.</param>
/// <param name="Warm">The sum of the warm-up — it keeps the calls of the warm-up alive.</param>
/// <param name="Measured">The windows that were measured.</param>
/// <param name="Report">The windows that were measured, iteration by iteration.</param>
internal sealed record CleanWindowResult(bool Clean, double Warm, int Measured, string Report);
