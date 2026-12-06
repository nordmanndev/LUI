# 0079 — A dirty window is measured again when it is a one-off

- **Status:** Accepted (owner, 2026-12-06: the loosening above a period of 200 calls is accepted — see "Consequences")
- **Date:** 2026-12-06
- **Builds on:** [0030](./0030-the-similarity-measures-are-luis-own.md) (the measures are LUI's own and allocate
  nothing), [0032](./0032-the-allocation-of-a-query.md) (the allocation is measured, never estimated)
- **Affects:**
  - `tests/Nordmann.LUI.Unit.Tests/Support/CleanWindow.cs`, `CleanWindowResult.cs` (new),
    `tests/Nordmann.LUI.Unit.Tests/Support/AllocationProbe.cs` (`AllocatingIterations`)
  - `tests/Nordmann.LUI.Unit.Tests/Similarity/CleanWindowTests.cs` (new)
  - `The_measure_allocates_nothing` of `DamerauEquivalenceTests`, `JaroWinklerEquivalenceTests` and
    `LevenshteinEquivalenceTests`
  - `tools/mutation-check.sh`, `docs/testing.md`, `.agents/adr/README.md`
- **Issues:** [#285](https://github.com/nordmanndev/LUI/issues/285) (collects #251, #192, #165; the probe of #134)

## Context

The similarity of a query allocates nothing, and three tests hold it: a hundred calls of the measure after a warm-up
of a hundred, `GC.GetAllocatedBytesForCurrentThread()` before and after, **0 bytes**. Four times the window was dirty
on CI and clean on the re-run — 1832 bytes (Damerau, #251), 7296 bytes (Levenshtein, Windows, #192), 7312 bytes (#165)
and once more on the merge commit of #283 (#285). The probe of #134 caught one of them: **one iteration** of the first
window, never again in that run. The measure is not the source: an allocation of the measure is an allocation of
every call, or of every n-th call, and it comes back in the next window. A one-off of the runtime on the test thread
does not.

A red test that is green on the re-run teaches the reader to re-run red tests. The bound is not the problem — it is
right, and it stays 0.

## Decision

**The rule measures a first window, and after a one-off two more** (`CleanWindow`). Every window is a hundred calls,
measured iteration by iteration (`AllocationProbe`), with the probes allocated before the first window and the report
written after the last one.

1. A clean first window — **0 bytes** — passes the rule. No tolerance, no bound above zero.
2. A first window in which **more than one** iteration allocated fails the rule at once — an allocation that recurs is
   the allocation of the measure.
3. A first window in which **one** iteration allocated is a one-off when the **next two windows** — two hundred calls —
   are both clean; then the rule passes.
4. Any allocation in those two windows fails the rule: an allocation that comes back within two hundred calls is the
   measure's.

The failure names the windows, the iterations and the bytes (the report of the probe), so the next red run is
evidence, not a re-run.

## Consequences

- **What the rule gives up, computed.** An allocation of the measure that comes once every *p* calls (*p* ≥ 100), at
  any phase, is caught by the single window with the share 100/*p*. The rule catches it with the same share up to
  *p* = 200 (every phase computed: *p* = 110: 0.91, 133: 0.75, 150: 0.67, 200: 0.50 — the same in both). Above it the
  rule forgives what the single window caught in part: for 200 < *p* < 300 it catches (300 − *p*)/*p* (*p* = 250:
  0.20 against 0.40), from *p* = 300 on nothing (against 100/*p*). A first design (a clean window among three) gave
  up more — from *p* = 150 on nothing — and was dropped in the review of pull request 306.
- **That is a loosening, and the owner accepted it (2026-12-06).** It trades the chance to see an allocation rarer than once in two
  hundred calls — which the single window saw at most in half of the runs — for a test that does not fail on a
  one-off of the runtime (four times in 0.2.0–0.4.0). The bound stays 0; no test is skipped.
- A one-off of the runtime that spans two iterations still fails the rule. No run has shown one; if one does, the
  report of the probe shows it, and the rule is decided again here — not widened in the test.
- The decision (`CleanWindow.Decide`) is apart from the measurement: `CleanWindowTests` hold the rules on windows that
  are written down, so a one-off of the runtime cannot turn them red, and one test measures a call that allocates
  every time — a one-off can only add to it; its array escapes to a field, so that the JIT cannot remove it. Three mutations hold the rules (a one-off forgiven at once, one window
  after a one-off, a recurring allocation forgiven).
- The probe of #134 (`DamerauAllocationTests.The_measured_window_is_clean`, armed by `LUI_ALLOCATION_PROBE=1`)
  stays as it is: it watches a hundred windows and wants all of them clean — it is the instrument, not the rule.
