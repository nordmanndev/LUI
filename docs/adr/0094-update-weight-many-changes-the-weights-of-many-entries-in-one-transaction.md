# 0094 — `UpdateWeightMany` changes the weights of many entries in one transaction

- **Status:** Accepted (owner, 2026-12-24)
- **Date:** 2026-12-24
- **Builds on:** [0006](./0006-the-single-word-index.md) (the weight is a part of the rowid of the search entry),
  [0009](./0009-writes-use-prepared-statements.md) (the writes), [0071](./0071-the-freeze-comes-with-1-0-0.md) (the API may grow until 1.0.0),
  [0046](./0046-the-busy-timeout-is-the-wait-for-a-lock.md) and
  [0092](./0092-the-write-lock-of-a-process-has-the-limit-of-the-busy-timeout.md) (a batch holds the lock of the writes)
- **Affects:**
  - `src/Nordmann.LUI/LuiEmbeddedIndexOfKey.cs`, `src/Nordmann.LUI/LuiEmbeddedIndexOfKeyAndPayload.cs` (the new member),
    `src/Nordmann.LUI/Indexes/EmbeddedIndex.cs`, `src/Nordmann.LUI/PublicAPI.Unshipped.txt`
  - `tests/Nordmann.LUI.Integration.Tests/Embedded/UpdateWeightManyTests.cs` (new), the tests that go through every write, the
    recorded statements of the embedded indexes, `tools/mutation-check.sh`
  - `docs/api.md`, `docs/benchmarks.md`, the CHANGELOG
- **Issue:** #339

> **Note (issue #435, 2026-12-25):** decision 3 says "the same statement". Since #435 the pairs are gathered in pieces of a
> hundred keys: a full piece is written with one statement for all its entries (the pairs are its parameters; no table is made),
> the keys that are left at the end with the statement of `UpdateWeight` each. It is the alternative "one statement for all rows"
> below, without its temporary table; `docs/benchmarks.md` ("Many weights in one statement") has the measurement — a fifth to a
> third faster, one segment for a change instead of two — and why the table was dropped. What holds as written: the range of
> the weight, the count (a key that comes twice counts twice and gets its last weight), all or nothing in the transaction of
> the call, and in a transaction of the application the pairs before a failure are part of it. What is new: **the pairs of a
> piece are written together**, when the piece is full or the sequence ends — a sequence that reads what the call has written
> (a weight computed from the weight the entry has in the same transaction) sees a pair only once its piece is written; and
> when the statement of a full piece fails in a transaction of the application, none of its hundred keys is written. The
> 7 to 8 seconds of the consequences are 5 to 6. Code: `src/Nordmann.LUI/Writing/WriteStatements.cs`,
> `src/Nordmann.LUI/Schema/EmbeddedSource.cs`; tests: `UpdateWeightManyPiecesTests`.

## Context

The weight of an entry is a part of the rowid of its search entry (ADR-0006). That makes a query by the weight a read in the order
of the rowid, and it makes a weight change as dear as a change of the text: the entry leaves the search index and is written into
it again with all its trigrams.

An application that changes weights often — a counter "how often chosen" — had two calls: `UpdateWeight`, one transaction for each
key, or `UpsertMany`, which wants the whole entry (text, priority, payload) for each key. A call that changes many weights in one
transaction was missing.

## The measurement

200,000 entries of the German word list, single-word, `long` keys; the container of this round, 4 cores, Release, two runs each.
A call of `UpdateWeight` for each change against one call of `UpdateWeightMany`. The log is what was written into it: a reader
held a snapshot for the length of the run, so the log could not be reset (in a run of its own, not the timed one).

| Changes | `UpdateWeight` each | `UpdateWeightMany` | Log, each | Log, many | Segments after, each | Segments after, many |
|---:|---:|---:|---:|---:|---:|---:|
| 1,000 (random keys) | 0.31 / 0.31 s | 0.12 / 0.13 s | 49.6 MB | 8.8 MB | 21 | 21 |
| 100,000 (every second key) | 26.5 / 27.6 s | 6.7 / 8.5 s | 4,777 MB | 46.0 MB | 18 | 18 |

- **The time** is 2.5 times shorter at 1,000 changes and 3 to 4 times at 100,000 (2.5 to 4 times in all); **the log** 6 times and 100 times smaller.
- **The segments of the search index are the same.** A weight change takes the entry out of the search index under its old
  rowid and puts it in under its new one. Counted in the record of FTS5: 500 changes that raise a weight end 1,000 segments, in
  one transaction as in 500, and 500 changes to random weights about 750. Two things begin a segment: a rowid that is not greater
  than the one written before it (the new rowid of a raised weight is smaller than the old one), and — as counted, the source of
  FTS5 was not read for it — each statement that changes the search index inside the transaction. No order of the pairs changes
  the count (sorted by the new weight: 999 to 1,001), and one statement for all rows writes one segment for each change (see the
  alternatives). FTS5 merges the segments as they come, which is why 18 to 21 are left either way. What the batch saves is the
  transaction of each change — its commit, and the pages it writes into the log a second time —, not the work in the search
  index.
- **The log of the batch is one piece.** A transaction cannot be checkpointed while it runs: the 46 MB of 100,000 changes are in
  the log file until the batch is done, where the single calls keep it at 4 to 6 MB.

## Decision

1. **An embedded index has `UpdateWeightMany`:**

   ```csharp
   int UpdateWeightMany(
       IEnumerable<KeyValuePair<TKey, int>> weights,
       SqliteTransaction? transaction = null,
       CancellationToken cancellationToken = default);
   ```

   on `LuiEmbeddedIndex<TKey>` and `LuiEmbeddedIndex<TKey, TPayload>`. The name follows `UpsertMany` and `RefreshMany`; the
   parameters after the first are those of `UpsertMany`.
2. **The weights are pairs of a key and a weight**, so a dictionary of counters is passed as it is, and any other sequence of
   pairs as well. There is no new type for them.
3. **Each pair is what `UpdateWeight` is for one key:** the same statement, the same range of the weight (0 to 536,870,911). A key
   without an entry changes nothing and is not an error.
4. **The call returns how many pairs named an entry of the index** — the number of calls of `UpdateWeight` that would have
   answered `true`. A weight that is the one the entry has counts (the entry is there), and a key that comes twice counts twice
   and gets the weight of its last pair.
5. **Without a transaction of the application the call is all or nothing:** one transaction of its own, under the lock of the
   writes for the whole call (as `UpsertMany`). A weight out of its range, a cancellation or any other failure changes nothing.
   In a transaction of the application the pairs before a failure are part of that transaction, which the application ends.
6. **A linked index gets no such call.** Its weights are a column of the application's table: the application changes them
   there in one statement, and tells the index with `RefreshMany`, `Sync()` or the triggers.
7. **`UpdatePriority` gets no batch call here.** The issue is about weights, which change with use; priorities are set by hand.
   The same shape would fit when it is asked for.

## Consequences

- **The API grows by one member on each of the two handles**, in `PublicAPI.Unshipped.txt`; nothing that exists changes.
- **A batch holds the lock of the writes for its whole call**, as `UpsertMany` does: another write of the same process waits for
  it up to the busy timeout (ADR-0092). 100,000 changes took 7 to 8 seconds here — more than the default of 5 seconds. An
  application that changes that many weights beside other writers passes them in pieces.
- **The typo dictionary is not touched**, as with `UpdateWeight`: it keeps the weight a word beginning had when it was added, until
  it is built again.
- **The search index is left as fragmented as by the single calls.** `Optimize()` merges it; the merge after the batch took a third
  of a second in the measurement.

## Alternatives

- **Take the rows out and put them in again in the order of their rowids** (delete the entries of the batch in the order of their
  old rowid, insert them in the order of the new one), so that FTS5 writes few segments: tried as a prototype. 100,000 changes
  took 3.9 to 4.6 s instead of 6.7 to 8.5 s, 1,000 changes 0.13 to 0.14 s instead of 0.12 to 0.13 s, the log was 43 MB and 11 MB
  (46 and 8.8), and 8 and 16 segments were left. Not chosen: it is a gain of less than a half for large batches and none for small
  ones, and it writes every row of the batch again — key, text, payload — where an update changes two columns. If large batches
  ever matter more, this is where to look.
- **One statement for all rows** (the pairs into a temporary table, then one `UPDATE … FROM` it), measured in the review of the
  pull request as a prototype in plain SQL: one segment for each change instead of two, 100,000 changes in 4.4 s, 10,000 in
  0.51 s instead of 1.02 s, 1,000 in 0.11 to 0.12 s instead of 0.14 to 0.15 s. It needs no change of the triggers. Not taken
  here: a key that comes twice has to be told apart before the statement, so the count of decision 4 would have to be made
  another way, and the gain begins at some thousands of changes. It is the first thing to try if large batches matter.
- **Two passes in the order of the rowids without writing the rows again** (take the entries of the batch out of the search
  index in the order of their old rowids, change the weights with the trigger switched off for the connection, put them in
  again in the order of the new ones), from the same review: 100,000 changes in 2.0 s, 10,000 in 0.34 s, 3 to 7 segments left.
  Not taken here: it repeats what the trigger does in code, switches a setting of a connection that goes back to the pool, and
  does not fit a transaction of the application.
- **A report type instead of a number** (changed, not found): `UpdateWeight` answers with a `bool`, and the number of pairs is
  known to the caller, so the count says both.
- **`IEnumerable<(TKey Key, int Weight)>`:** reads well at the call, and a dictionary would have to be converted.
- **`IReadOnlyDictionary<TKey, int>`:** rules out a key twice, and rules out a stream of pairs.
- **Count each key once:** the call would have to remember every key it has seen.
