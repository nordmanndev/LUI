# 0093 — An embedded index is merged in steps, after every sync that changed something

- **Status:** Accepted (owner, 2026-12-23: an embedded sync goes on merging after every sync that changed something)
- **Date:** 2026-12-23
- **Builds on:** [0016](./0016-sync-check-rebuild.md) (the sync of an embedded index: batches, a merge at the end),
  [0077](./0077-the-state-of-a-linked-index.md) (the merge in steps of a linked sync),
  [0092](./0092-the-write-lock-of-a-process-has-the-limit-of-the-busy-timeout.md) (a write waits for the write lock no longer than the busy timeout)
- **Amends:** [0016](./0016-sync-check-rebuild.md) — the merge at the end of an embedded sync and `Optimize()` of an embedded index are no
  longer one `optimize` of FTS5
- **Affects:**
  - `src/Nordmann.LUI/Indexes/MergeSteps.cs` (new, #428: the steps and their end, shared with the linked sync)
  - `src/Nordmann.LUI/Indexes/EmbeddedMerge.cs` (new: the merge in steps), `EmbeddedSync.cs` (the end of a sync), `EmbeddedCheck.cs` (`Optimize`)
  - `tests/Nordmann.LUI.Integration.Tests/Embedded/EmbeddedMergeTests.cs` (new), the recorded statements of the embedded indexes,
    `tools/mutation-check.sh` (ten mutations)
  - `docs/api.md`, the CHANGELOG
- **Issue:** #337

## Context

An embedded sync ended with the FTS5 command `optimize` as soon as it had added, changed or removed a single entry (ADR-0016).
`optimize` writes the whole search index anew, as one segment, **in one transaction**. Two things follow, and neither depends on
how much the sync changed:

- the write lock is held for the whole of it — every other write of the process and of every other process waits;
- the write-ahead log grows by the size of the search index, because a transaction cannot be checkpointed while it runs.

Beside a search index of 14 MB (200,000 words) that is 15 MB of log and a fifth of a second; beside one of 57 MB (a million words)
59 MB and a second; the plan of the library goes to three million entries. A linked sync has merged in steps since ADR-0077.

The issue asked for two things: the merge in steps, and a merge "only when it pays", with a rule chosen by measurement.

## The measurement

Cloud container, 4 cores, .NET 10, `Microsoft.Data.Sqlite` 10.0.16 (SQLite 3.54.0), the corpus of budget `build-3m`, single-word
index, batches of 10,000, warm data. All numbers of a table are of one session; the two sides of a comparison ran alternating, two
runs each (the A/B rule of [`docs/benchmarks-history.md`](../benchmarks-history.md#the-ab-rule-for-the-rest-of-the-release)). The ratios hold, the absolute numbers are this container's.

### What a segment costs a query

Pairs of the same index of 200,000 entries, with the same entries: once as the syncs left it without a merge, once merged into
one segment. 2,000 queries (prefixes of one to eight letters of words of the index) per round, the two sides alternating; the
median of the rounds.

| The index was changed by | segments beside the merged one | median of a query, unmerged / merged | p95, unmerged / merged |
|---|---:|---:|---:|
| 1 sync of 1 entry (21 rounds) | 1 | 0.451 / 0.385 ms (+17 %) | 1.360 / 1.317 ms (+3 %) |
| 3 syncs of 1 entry (21 rounds) | 5 | 0.474 / 0.392 ms (+21 %) | 1.370 / 1.342 ms (+2 %) |
| 1 sync of 1,000 entries (21 rounds) | 10 | 0.516 / 0.375 ms (+38 %) | 1.407 / 1.278 ms (+10 %) |
| 7 syncs of 1,000 entries (5 rounds) | 25 | 0.735 / 0.380 ms (+94 %) | 1.679 / 1.304 ms (+29 %) |
| 1 sync of 20,000 entries (5 rounds) | 35 | 0.811 / 0.388 ms (+109 %) | 1.783 / 1.329 ms (+34 %) |
| 1 sync of 100,000 entries (5 rounds) | 55 | 1.264 / 0.460 ms (+175 %) | 2.706 / 1.605 ms (+69 %) |

The spread of a side between its rounds is up to 50 per cent of its median — a container gives no better — but every one of the
fourteen pairs measured has the unmerged side slower, and the smallest case was measured again with 21 rounds. **A single small
segment beside the merged index costs the median of a query about a sixth.** FTS5 answers a query over one segment on a shorter
path than over several; the cost is there from the second segment on and grows with their number and their size.

### What the merge costs, as one `optimize` and in steps

A sync of an index that is merged, with 1, 1,000 and 100,000 changed entries; `main` (one `optimize`) against this change (steps
of 1,024 pages). The log is the size of the `-wal` file after the sync, which was empty before it. The longest lock is the longest
transaction of the sync, from its begin to its commit: a batch, or the merge, or a step of it.

| Entries | Changed | Log: `optimize` → steps | Longest lock: `optimize` → steps | The merge: `optimize` → steps | The sync: `optimize` → steps |
|---:|---:|---:|---:|---:|---:|
| 200,000 | 1 | 14.9 → 4.3 MB | 209–221 → 119–150 ms | 209–221 → 207–239 ms | 1.20–1.31 → 1.29–1.48 s |
| 200,000 | 1,000 | 18.3–18.6 → 7.8–8.0 MB | 211–294 → 120–137 ms | 211–294 → 234–276 ms | 1.30–1.59 → 1.41–1.64 s |
| 200,000 | 100,000 | 16.3–16.5 → 6.8–7.1 MB | 413–504 → 389–467 ms | 413–474 → 464–516 ms | 6.64–7.33 → 7.08–7.76 s |
| 1,000,000 | 1 | 58.7–58.8 → 5.1 MB | 867–1,151 → 141–171 ms | 867–1,151 → 923–1,085 ms | 6.90–7.10 → 6.44–7.33 s |

The search index is 14.2 MB at 200,000 entries and 56.5 MB at a million. In steps the longest lock of a sync is a **batch** (the
comparison of 10,000 entries), no longer the merge; with 100,000 changed entries it is a batch on both sides. The query times
after the sync are the same on both sides — the index is the same one segment (median 0.40–0.51 ms against 0.41–0.57 ms at
200,000, the spread of the container).

The size of a step, measured with the prototype of this change (200,000 entries, one changed entry; a million in brackets):

| Pages of a step | Log | The merge |
|---:|---:|---:|
| 64 | 4.1–4.2 MB | 213 ms |
| 256 | 4.6 MB (4.7 MB) | 192–218 ms (920–926 ms) |
| 1,024 | 4.3 MB (5.1 MB) | 224–230 ms (911–999 ms) |
| 4,096, the step of a linked sync | 14.9 MB | 188–191 ms |

SQLite checkpoints the log on its own from 1,000 pages on (about 4 MB): no step makes the log smaller than that. A step of 4,096
pages is 16 MB, and a search index of 14 MB is merged in one of them — one transaction again.

## Decision

1. **The search index of an embedded index is merged in steps, each in a transaction of its own** — at the end of a sync and in
   `Optimize()`. The write lock of the catalog (ADR-0092) is taken for a step and given back after it.
2. **The steps are the ones of a linked sync** (ADR-0077): the first gives FTS5 a negative number of pages, which puts every segment
   into one merge; every later one a positive number, which goes on with that merge, with `usermerge` 2. A segment that another
   writer commits between two steps neither starts the merge over nor ends it early. The step that finds nothing left is the last.
   The result is one segment, as `optimize` leaves it.
3. **A merge ends after the steps that the bytes of the whole file take, and sixteen more, at the latest.** With `usermerge` 2 a
   step has work as often as two small segments are on a level. The write lock is handed on in order (ADR-0092), so two threads
   that write single entries commit two segments between any two steps: a merge that waited for a step with nothing left did not
   end while they wrote (the review of #337: 239,291 steps in 387 seconds, where one `optimize` took 30 ms). What FTS5 calls a
   page is a leaf of a segment, about 4,050 bytes, whatever the page size of the file; a step writes at least its number of them,
   and the merge of a search index writes no more than the index holds, which is a part of the file. So the most steps are the
   bytes of the file over 4,000 bytes and over the leaves of a step, and sixteen more: after them the merge the first step began
   is through. What writers left beside the merged index stays — a few small segments, which the next merge takes in. (The first
   form counted the pages of the file. In a file with pages of 16 KB a merge then ended before it was through with no writer
   beside it — 26 segments after a first sync of 250,000 entries, round 2 of the review.) **Since issue #428** the steps and
   their end are a class of their own, `src/Nordmann.LUI/Indexes/MergeSteps.cs`, which the merge of a linked sync uses as
   well: it did not end beside two threads that refresh without a pause, for the same reason.
4. **A step is 1,024 pages**, about 4 MB: the size from which SQLite checkpoints the log on its own. Smaller steps do not make the
   log smaller; larger ones make it larger.
5. **An embedded sync merges when it changed anything** (`Added + Changed + Removed > 0`), **as before, and down to one segment.**
   This is the rule the measurement gives: a merge pays from the second segment on, because that segment costs every query about a
   sixth of its median, and a sync that changed something has written at least one. A sync that changed nothing wrote none and merges
   nothing. **What `LuiSyncReport.Merged` means does not change.**
6. **The merge is not cancelled.** A sync looks at its token in its batches, not in its merge: a sync whose batches are through ends
   merged, as it did with one `optimize`. A sync that gave up there would leave its segments for good in the usual case — the
   application runs it again with the same source, it changes nothing, and a sync that changes nothing merges nothing (the review
   of #337: a first load cancelled in its merge and run again left 21 segments, with queries three times slower).
7. **A merge that fails between two steps leaves an index that is whole** — the file or the write lock was busy for the whole busy
   timeout (ADR-0092). Every entry of the sync is written, every query is answered, with more than one segment. `Optimize()` goes
   on with the merge, and so does the next sync that changes something.
8. **`Optimize()` of a linked index, and `Rebuild()`, are not changed here.** A linked index is merged in steps by its sync; its
   `Optimize()` is one `optimize`. `Rebuild()` builds the search index anew and merges it in one transaction, on purpose: a
   rebuild that fails leaves the index as it was.

## Consequences

- **The log of a sync no longer grows with the search index**: about 4 to 8 MB where it was 15 to 19 MB at 200,000 entries, 5 MB
  where it was 59 MB at a million.
- **No write waits for the merge**: it waits for one step. The longest lock of a sync is a batch, which the application sets with
  `LuiSyncOptions.BatchSize`.
- **The merge writes as much as before** — the whole search index, once — and takes as long (within the spread). A sync that
  changed one entry still pays it. What changed is that it is paid in pieces that the rest of the application can live with.
- **The query times do not move**: the index a sync leaves is the same one segment.
- **A sync is less atomic at its end than it was**: one `optimize` was through or was not; a merge in steps can fail between
  two steps (decision 7). Nothing of the content depends on it.
- **Beside writers the result is not always one segment.** Writes between two steps leave small segments of their own (in the
  review: one to seven of one leaf each beside the merged index, a few more with the small steps of the tests), until the next merge. One `optimize` kept every writer out and left one segment.
- **Beside writers without a pause, the steps of a merge are set by the file, not by the search index.** A small index in a large
  file is then merged in more steps than it needs: measured in the review, an index of 50,000 entries in a file of 1 GB, beside
  two writers, 274 steps in half a second where one step was the merge. Each step is a short transaction; at 100 GB it would be
  some 25,000 of them, about a minute. Without such writers a merge ends with the step that finds nothing left. A closer bound
  needs the size of the search index, which FTS5 gives only in its own record or for a read of the whole index.
- **The log stays small as long as SQLite can checkpoint it between two steps**: a reader that holds a snapshot open for the length
  of the merge keeps the log from being given back, as it does with every way of writing.
- **`usermerge` 2 is stored in the configuration of the search index** by the first step, as a linked sync stores it. Only FTS5's
  `merge` command reads it, and only the merge of LUI runs that command; the file format of LUI does not change.
- **The seam `Database.MergePages`** of the tests makes the steps of this merge small too, and `Database.AfterSyncTransaction` is
  called after each step with `merge`.

## Alternatives

- **Merge only above a number of segments** (the example of the issue), for instance from eight on. It would spare a sync that
  changed one entry the whole merge: its log was 0.2 MB in the prototype, against 4.3 MB. Not chosen, because of what it costs every
  query from then on: 17 per cent of the median with one segment more, 21 with five, and the criterion of the issue is that query
  times after a sync are not worse than before. The merge costs a fifth of a second of a sync that takes more than a second to
  compare 200,000 entries anyway (a second of seven at a million). If writes ever weigh more than the median of a query, this is the
  place to change, with the owner: the numbers above are what such a rule would be set against.
- **FTS5's own incremental merge** (`automerge`, or positive `merge` steps only): it keeps the number of segments per level small,
  and leaves several levels — two to five segments in the prototype. After a sync of 100,000 changed entries the median of a query
  was 0.79 to 1.09 ms there, against 0.38 to 0.53 ms over the merged index.
- **Merge when the index has more than one segment, whatever the sync changed.** It would also merge what single writes between two
  syncs left, and what a merge that failed left. Not chosen here: a sync that finds nothing to change would begin to write, which is
  a change of behaviour beyond the issue. `Optimize()` is the call for it.
- **Steps of 4,096 pages, as a linked sync** (one constant for both): the log beside a search index of 14 MB stays 15 MB.
- **End the merge when the segments it began with are gone** (read from the `_idx` table of FTS5), instead of after a number of
  steps: tried in the review of #337. FTS5 gives the id of a segment that is gone to the next one that is written, so the ids a
  merge began with come back with the writes beside it, and the rule did not end the merge.
- **Let the token end the merge** (the first form of this change): see decision 6.
- **One `optimize`, and a checkpoint after it**: the lock stays as long, and the log file keeps its size until it is truncated.
