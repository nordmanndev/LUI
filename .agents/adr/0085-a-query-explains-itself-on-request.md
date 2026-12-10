# 0085 — A query explains itself on request, and its correction fields say what they hold

- **Status:** Accepted (owner, 2026-12-10: the opt-in like the timings, the names `CorrectedTo` and `TypoDictionaryNotReady`, the old names removed without an obsolete step); point 2 accepted by the owner the same day
- **Date:** 2026-12-10
- **Builds on:** [0012](./0012-typo-tolerance.md) (the correction), [0021](./0021-a-stale-typo-dictionary-and-a-query-that-does-not-wait.md) (a query does not wait for the dictionary), [0054](./0054-the-typo-distance-is-an-enumeration.md) (the distance belongs to the index), [0071](./0071-the-freeze-comes-with-1-0-0.md) (breaks are allowed before 1.0)
- **Affects:** `src/Nordmann.LUI/LuiResultOfKey.cs`, `src/Nordmann.LUI/LuiResultOfKeyAndPayload.cs`, `src/Nordmann.LUI/LuiQueryOptions.cs`, the two query builders,
  `src/Nordmann.LUI/LuiExplanation.cs`, `src/Nordmann.LUI/LuiCorrectionExplanation.cs`, `src/Nordmann.LUI/LuiCorrectionVariant.cs`, `src/Nordmann.LUI/LuiCorrectionOutcome.cs`,
  `src/Nordmann.LUI/Querying/QueryRunner.cs`, `src/Nordmann.LUI/Querying/TypoCorrection.cs`, `src/Nordmann.LUI/Typos/TypoDictionary.cs`, `docs/api.md`, the sample, `CHANGELOG.md`
- **Issues:** [#380](https://github.com/nordmanndev/LUI/issues/380)

## Context

Two outside probes of 0.5.0 could not tell from a result what the typo correction did. An input of two letters, an input with a candidate at a
word start, a query with the correction switched off and a query whose dictionary was not built all answered `CorrectedQuery = null,
CorrectionSkipped = false` — or `true` for the last, and also for a query that asked an index of `LuiTypoDistance.None` to correct. A correction
carried no measure, so `Mudatn → mundaneres` looked as good as `apfle → apfel`, and an interface could not drop the corrections of three typos
that `TwoErrors` still makes. The query knew all of it (whether it ran, the corrections it searched, the distance SymSpell counted) and dropped it.

The two fields did not say what they held: `CorrectedQuery` did not say whether it was the input or what was searched instead, and
`CorrectionSkipped` read as "not corrected, for whatever reason", but was set for one reason only.

## Decision

1. **The two fields are renamed, and the old names are gone.** `CorrectedQuery` is `CorrectedTo`, `CorrectionSkipped` is
   `TypoDictionaryNotReady`, on both results. There is no `[Obsolete]` step: LUI is not announced yet, and the owner wants no ballast
   before the freeze of 1.0 (ADR-0071). The meaning of `CorrectedTo` is unchanged. They stay on the result: an interface needs them every
   day — "did you mean" and "the results may get better".
2. **`TypoDictionaryNotReady` means only that.** A query that asks an index of `None` to correct is no longer told that a dictionary is
   not ready: there is none and never will be. The correction of that query is off (ADR-0054: a query cannot widen the distance).
3. **A query explains itself on request**, like the timings: `Query(text).Explain()` or `LuiQueryOptions.Explain`. Without it
   `result.Explanation` is `null`, and nothing more is made than before — the list of the searched corrections, and the distances of the
   corrections, are made only when the query explains itself. The result carries one reference more, `null` (8 bytes). Measured in the
   review of #387 (the least of 50 queries after a warm-up, on `dev` and on the branch): a corrected query, a query with nothing near and a
   query found at a word start allocate the same as before within those 8 bytes.
4. **The explanation is a general type** — `LuiExplanation`, today with one member, `Correction` — so that a later diagnosis joins it without
   a new switch.
5. **The correction tells one outcome** (`LuiCorrectionOutcome`) instead of a flag and a reason: `Corrected` and `NothingNear` (it ran),
   `TooShort`, `SwitchedOff`, `FoundAtWordStart`, `DictionaryNotReady` (it did not, in the order the query asks). With it: `CorrectedTo`,
   `Distance` and the `Variants` that were searched (text, distance, candidates found).
6. **The distance is the one the dictionary counted**: the edits SymSpell found on the beginning of each word it looked up — at most the
   first ten letters (ADR-0012) — summed over the words of the input. It is not a distance over the whole text: a typo after the tenth
   letter is never corrected, so it is never counted either. The documentation of the field says so.

## Consequences

- A break for every caller of the two old names: the compiler names each one, and the changelog has the migration.
- The sample serialises `correctedTo` and `typoDictionaryNotReady`; its client reads the new names.
- `TypoDictionary.Corrections` stays the list of texts the contract tests read; given a list of distances, it adds the distance of each
  correction to it, and only then counts them. No more memory, and the same corrections.
- The documentation guard of removed members (`RemovedMembersTests`) keeps the old names out of the pages.
