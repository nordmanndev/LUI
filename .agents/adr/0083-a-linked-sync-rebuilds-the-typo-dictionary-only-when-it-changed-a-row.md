# 0083 — A linked sync rebuilds a built typo dictionary only when it wrote or removed a row

- **Status:** Accepted (owner, 2026-12-07: "dann ziehen wir das noch durch" — the plan of #329)
- **Date:** 2026-12-07
- **Amends:** [0025](./0025-the-typo-dictionary-only-grows.md), point 8 (the `Sync()` of a linked index builds a built dictionary anew at its end)
- **Builds on:** [0081](./0081-a-linked-sync-writes-the-search-entries-of-the-changed-rows-only.md) (a sync writes the changed rows only),
  [0077](./0077-the-state-of-a-linked-index.md) (the sync in batches, the generations)
- **Affects:** `src/Nordmann.LUI/Indexes/LinkedIndex.cs`, `src/Nordmann.LUI/Indexes/LinkedSync.cs`, `src/Nordmann.LUI/Schema/LinkedSource.cs`,
  `src/Nordmann.LUI/LuiLinkedSyncReport.cs` (the new property `Written`),
  `CHANGELOG.md`, `docs/api.md`, `docs/typo-dictionary.md`, `docs/testing.md`
- **Issues:** [#329](https://github.com/nordmanndev/LUI/issues/329) (finding B15), [#335](https://github.com/nordmanndev/LUI/issues/335)

## Context

ADR-0025 (point 8) let `Sync()` of a linked index build a built typo dictionary anew at its end, "an explicit start over": the sync was a full refill of the
index, and the words of the table may have changed without LUI seeing them. Since ADR-0081 (#298) a sync compares every row with its entry (a fingerprint
of the text, the packed rowid) and writes the rows that differ. The reason of point 8 is therefore carried by the sync itself: a row whose text changed
without LUI seeing it is a row the sync **writes**, and it counts.

An unchanged second sync is the normal case, and it paid for a rebuild that changed nothing (measured on 2026-12-07 on `dev` at `40004e9`, 1 million rows,
a built dictionary of 685,739 words):

| | Value |
|---|---:|
| an unchanged second sync (`docs/benchmarks.md`, since #317) | 5.5 s |
| the rebuild of the dictionary behind it | 5.4 s |
| allocated by the build | 1,687 MB |
| peak of the managed heap in a rebuild (old and new dictionary side by side) | 575 MB, for a dictionary of 194 MB |

## Decision

1. **A sync counts what it wrote and what it removed.** `LuiLinkedSyncReport.Written` is the number of rows whose search entry the sync wrote — a row
   without an entry, or with another text, weight or priority than its entry holds. It is an additive `init` property beside `Removed`, not a positional
   parameter. `Removed` counts, besides the entries removed at the end, the entries a batch removed because a refresh had written them beside the sync and
   their row is gone now. `Indexed` stays what it was: the entries in the index when the sync is through, not what this sync wrote.
2. **A built dictionary is rebuilt after `Sync()` only when `Written + Removed > 0`.** A sync that changed nothing leaves it as it is. A dictionary that is
   not built stays not built, as before.
3. **A sync that ended half way is not forgotten.** A sync that throws (cancelled, a lost lease, a failing table) has written rows before it ended, and
   the next sync finds them unchanged. The index remembers in memory that a sync ended without a rebuild; the next sync that ends rebuilds the built
   dictionary whether it changed a row or not. A sync that wrote or removed a row while a build of the dictionary was running sets the mark too: the build may have read the table before the sync ended. The mark belongs to the dictionary, which every handle of the index shares. The rebuild of a sync clears it before it builds and sets it again when the build or the check fails; `RebuildTypoDictionary()` leaves it (one rebuild more, never one less). A restart
   needs no flag: the dictionary is not built then.
4. **What lingers** (the rule of ADR-0025, point 2, unchanged): a word of a row that `Refresh` removed — the entry goes at once, the word stays — stays
   until the next sync that writes or removes something, `RebuildTypoDictionary()` or a restart. A sync that changed nothing does not clean it.
   The dictionary is shared by every instance of the index of a catalog, and so is the mark. **Not covered:** rows that another catalog or
   another process wrote (its `Sync`, `Refresh`, `ApplyPending`) are unchanged when this catalog syncs; a dictionary that was built here learns
   them at the next `RebuildTypoDictionary()` or restart, as ADR-0025 point 2 says for every write beside this catalog. Before this record any
   local `Sync()` did it; the same holds for a row that the application changed and changed back between the build of the dictionary and the sync (the dictionary reads the table as it is at the build, the sync finds the row unchanged); an application with a reader process and a writer process calls `RebuildTypoDictionary()` in a quiet phase.
5. **Not done here:** teaching the dictionary the changed words one by one instead of a rebuild. A sync that changes one row still rebuilds; that is a
   further step and gets an issue of its own if the numbers ask for it.

## Consequences

- An unchanged sync with a built dictionary ends where the table ends: the 5.4 s and the 575 MB peak of the rebuild are gone for it (measured on 2026-12-07,
  685,739 rows, a built dictionary, `dev` at `40004e9` against this change, alternating, two runs each, three unchanged syncs per run: 9.1–9.5 s and 1,933 MB
  allocated before, 4.0–4.4 s (one run 5.6 s) and 165 MB after; `Written` is 0).
- The report grows by one property; code that reads the record keeps working.
- `Removed` is not only the removal at the end any more; its documentation says both.
- Tests: the report counts written and removed rows; an unchanged sync leaves a lingering word; a changed row and a removed row rebuild; a dictionary that is
  not built stays so; a sync after one that ended half way (also on another handle) rebuilds although it writes nothing, the rebuild clears the mark, and a sync that ends while the dictionary is being built makes the next one rebuild. Mutations 43a–43g of `tools/mutation-check.sh` each break one
  of the rules.
