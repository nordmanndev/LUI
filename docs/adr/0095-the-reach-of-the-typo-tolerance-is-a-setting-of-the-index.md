# 0095 — The reach of the typo tolerance is a setting of the index, with three steps

- **Status:** Accepted (owner, 2026-12-27)
- **Date:** 2026-12-27
- **Builds on:** [0012](./0012-typo-tolerance.md) (the dictionary of the word beginnings, three to ten letters),
  [0020](./0020-the-performance-budgets-measured.md) (the budget of the dictionary),
  [0054](./0054-the-typo-distance-is-an-enumeration.md) (the distance is an enumeration of the index),
  [0033](./0033-the-read-path-opens-an-index-without-writing.md) (the definition of an index is compared),
  [0071](./0071-the-freeze-comes-with-1-0-0.md) (the API may grow until 1.0.0)
- **Affects:**
  - `src/Nordmann.LUI/LuiTypoReach.cs` (the new type), `src/Nordmann.LUI/LuiEmbeddedIndexBuilder.cs`,
    `src/Nordmann.LUI/LuiLinkedIndexBuilder.cs`, `src/Nordmann.LUI/LuiLinkedIndexBuilderOfPayload.cs` (`TypoReach`),
    `src/Nordmann.LUI/LuiIndexOfKey.cs`, `src/Nordmann.LUI/LuiIndexOfKeyAndPayload.cs`, `src/Nordmann.LUI/LuiIndexInfo.cs`
    (the reach of an index that exists), `src/Nordmann.LUI/Schema/IndexOptions.cs`, `src/Nordmann.LUI/Schema/IndexDefinition.cs`,
    `src/Nordmann.LUI/Schema/IndexDescription.cs`, `src/Nordmann.LUI/Indexes/IndexStore.cs` (the stored definition and its
    comparison), `src/Nordmann.LUI/Typos/TypoDictionary.cs`, `src/Nordmann.LUI/Typos/TypoDictionaries.cs`,
    `src/Nordmann.LUI/PublicAPI.Unshipped.txt`
  - `tests/Nordmann.LUI.Integration.Tests/Typos/TypoReachTests.cs` (new), `tools/mutation-check.sh`
  - `docs/api.md`, `docs/typo-dictionary.md`, `docs/testing.md`, the CHANGELOG
- **Issue:** #437, from the measurement of #384. The owner's decision of 2026-12-25: a setting with fixed steps — 10, 12
  and 15 —, and 10 stays the default.

## Context

The typo dictionary holds the beginnings of three to ten letters of every word (ADR-0012), and a correction looks a word
up by its first ten letters. An error behind the tenth letter is not corrected: the input is a beginning the dictionary
knows, and the rest of the word is kept as it was typed. For a list of long words that is most of a word — of the 685,829
words of the German word list, 380,875 are longer than ten letters.

Issue #384 measured what a longer beginning costs and gains, on that list, with one error:

| Longest beginning | Memory | Build | Errors in the letters 11 and 12 corrected (1,194) | Errors in the letters 13 to 15 corrected (1,806) |
|---:|---:|---:|---:|---:|
| 10 | 130–138 MB | 2.7–3.2 s | 0 | 0 |
| 12 | 177–185 MB | 3.7–3.8 s | 726 (61 %) | 0 |
| 15 | 203–212 MB | 3.9–4.4 s | 1,190 (99.7 %) | 1,410 (78 %) |

With two errors the memory is 232, 319 and 383–391 MB. (Two runs of #384 with a constant changed in a copy, and one of #437
with the setting itself: the corrections are the same to the word, the memory of a run differs by up to 9 MB.) An error in the first letters is not slower with a longer
beginning and is found a little more often. The cost is real and the gain depends on the words: a list of short words
gains nothing and pays nothing, a list of long words pays a third to a half more memory.

## Decision

**How far into a word a typo is corrected is a setting of the index: `LuiTypoReach`, with the steps `TenLetters`,
`TwelveLetters` and `FifteenLetters`. Ten letters is the default.**

1. **The name.** The setting is called the *reach* of the typo tolerance: `LuiTypoReach`. The values are the numbers of
   letters, `TenLetters = 10`, `TwelveLetters = 12`, `FifteenLetters = 15`. It is the longest beginning the dictionary
   holds, and the head a correction looks a word up by.
2. **An enumeration of fixed steps, not a number** — as the distance is (ADR-0054), and for the same reason: the
   dictionary grows with every letter, the steps are the ones that were measured, and a caller cannot ask for a
   fourteenth. A value that is none of the three is refused with an `ArgumentOutOfRangeException` when the index is
   described. A step below ten is not offered: a short word only has the beginnings it has, so a shorter reach saves
   nothing that a list of short words does not save by itself.
3. **Where it is set.** Beside the distance, on the three builders — the embedded one and both linked ones:
   `index.SingleWord().TypoTolerance().TypoReach(LuiTypoReach.TwelveLetters)`. It is a method of its own and not a second
   parameter of `TypoTolerance`: `TypoTolerance(LuiTypoDistance distance = OneError)` is shipped with an optional
   parameter, and an overload with more parameters beside it is what the rules of a public API that only grows forbid
   (ADR-0071). The order of the two calls is free, and `LinkTo` and `WithPayload` carry the reach on with the other options.
4. **Where it is read.** `LuiIndex<TKey>.TypoReach`, `LuiIndex<TKey, TPayload>.TypoReach` and `LuiIndexInfo.TypoReach`
   (not `required`: a caller that builds a `LuiIndexInfo` of its own keeps compiling).
5. **It is part of the stored definition, and the default is not stored.** The definition of an index carries
   `"typoReach":"TwelveLetters"` or `"typoReach":"FifteenLetters"`; an index of ten letters carries no such field. So
   the definition of an index that does not set the reach is the text it was before this record, **an index of an
   earlier version opens unchanged**, and its dictionary is the one it had.
6. **An index that corrects nothing has no reach.** With `LuiTypoDistance.None` there is no dictionary (ADR-0054); the
   reach is not stored and not compared, and the index reads `TenLetters`.
7. **A change of the step is another definition.** The reach is compared when an index is created again or opened
   through its definition (ADR-0033): another reach is a `LuiDefinitionMismatchException` that names `typoReach` — as
   another distance is. The way to another step is `DropIndex(name)` and a new `Create()`; for an embedded index that
   empties it, a linked index is filled again by `Sync()`. Nothing in the file depends on the reach — it only says how
   the dictionary of the process is built —, but an index whose definition changed silently is what the comparison is
   there to prevent, and two processes on one file would otherwise correct differently without anyone having said so.
8. **Every place that used the ten letters uses the reach of its index:** the build of the dictionary, the single write
   and the write of many entries (the words they add), and the lookup of a correction — the head of the word, the shorter
   heads that are asked for a letter left out (issue #381: down to the reach minus the distance), and the filter that
   keeps only the beginnings of the full reach from a shorter head.
9. **The budget of ADR-0020 is for the default.** A longer reach costs more than it, as two errors do; the docs say so
   with the numbers of each step, and say that they are of one word list. The budget run measures the default and is
   unchanged.
10. **A stored definition is read into the form in which it is written.** A text that names the default, or a reach for
    an index that corrects nothing, is the definition without a reach — the library never writes such a text, but a
    file may carry one, and it must not be a mismatch that names no field. A reach that is none of the steps (a number
    that is no member of the enumeration) is no definition of this version, as an unknown name is: no dictionary is
    built with it.

## Consequences

- **Nothing changes for an index that does not set the reach** — not its definition, not its dictionary, not its
  corrections.
- **An older version of the library does not know the field.** It reads a definition with a reach of twelve or fifteen
  as one without, builds a dictionary of ten letters for it, and does not see a difference when it compares. A file
  that an older and a newer version share is corrected to ten letters by the older one. Nothing is damaged by it.
- **The dictionary of a longer reach is larger for the same words**, and so is what a single write adds to it.
- **At twelve letters an error in the twelfth letter is the last letter of the head** — the place where ten letters
  have their weak spot today (`docs/typo-dictionary.md`: the tenth letter left out). The measurement shows it: 61 per
  cent of the errors in the letters 11 and 12 are corrected at twelve, 99.7 per cent at fifteen.
- **The sample does not set the reach.** Its indexes keep the default.
- **The mutation check has new mutations**: the reach that never reaches the dictionary, the single write that learns
  ten letters whatever the reach, the reach that is not stored or not compared, the default that is stored, and a value
  outside the steps that is taken.

## Alternatives

- **A free number of letters.** Rejected, as for the distance (ADR-0054): the cost of every step would be unmeasured.
- **A longer beginning for every index** (15 for all). Rejected by the owner with the measurement: half more memory for
  every typo-tolerant index, whether its words are long or not, and more than the budget of ADR-0020.
- **A second parameter of `TypoTolerance`.** Rejected: see decision 3. A second method reads as well and keeps the
  shipped signature.
- **The reach outside the definition** — a setting of the catalog or of the process, since nothing in the file depends
  on it. Rejected: an index that is opened again would not know it, two processes would correct differently, and
  `Indexes()` could not say what an index does.
- **Storing the default.** Rejected: every definition in every file would differ from what an earlier version wrote,
  and a definition is compared as text in places (the fingerprint of a dictionary).
