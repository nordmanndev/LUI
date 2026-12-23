# 0092 — The write lock of a process has the limit of the busy timeout

- **Status:** Accepted (owner, 2026-12-23)
- **Date:** 2026-12-23
- **Builds on:** [0046](./0046-the-busy-timeout-is-the-wait-for-a-lock.md) (the busy timeout is the wait for a lock),
  [0015](./0015-the-linked-index-is-loosely-coupled.md) (one writer per file),
  [0070](./0070-the-catalogue-holds-no-connection.md) (a write takes a connection from the pool and the lock of the writes)
- **Affects:**
  - `src/Nordmann.LUI/Storage/Database.cs` (`EnterWriter`, the only way to the lock), `WriterGate.cs` (new: the lock, handed on in order)
  - `src/Nordmann.LUI/Indexes/` (`EmbeddedIndex.cs`, `EmbeddedCheck.cs`, `EmbeddedSync.cs`, `LinkedIndex.cs`, `LinkedSync.cs`: every write;
    `LinkedSync.cs` and `LinkedIndex.cs`: the lease that was not given back)
  - `tests/Nordmann.LUI.Integration.Tests/Concurrency/WriterLockTests.cs` and
    `tests/Nordmann.LUI.Unit.Tests/Storage/WriterGateTests.cs` (new), `tools/mutation-check.sh` (six mutations)
  - `docs/api.md`, the CHANGELOG
- **Issue:** #340

> **Note (ADR-0093, 2026-12-23, issue #337):** `Optimize` of an embedded index no longer holds the lock for its whole call: its merge
> runs in steps and takes the lock for a step at a time ([ADR-0093](./0093-an-embedded-index-is-merged-in-steps.md)).

## Context

The writes of LUI's own are serial inside a process: every write takes one lock of the catalog and holds it for its
transaction. A batch (`UpsertMany`), `Rebuild`, `Optimize` and `Check` hold it for their whole call, a sync for one batch at a
time.

A write that found the lock taken **waited without a limit**, and it could not be cancelled. A single `Upsert` of a web request
waited as long as a batch of the same process ran.

The same situation has a limit when the other writer is another process: there SQLite waits `LuiPragmas.BusyTimeout` and the
write ends with the `SqliteException` `SQLITE_BUSY` (ADR-0046). So "another writer is busy" ended after the busy timeout or
never, depending on where the other writer ran. An application cannot tell the two apart, and should not have to.

## Decision

1. **A write waits for the lock of its own process no longer than `LuiPragmas.BusyTimeout`.** The setting is the one that
   exists; there is no second one.
2. **A write that gives up throws the exception of a busy file:** a `SqliteException` with `SqliteErrorCode` 5
   (`SQLITE_BUSY`). An application handles one case, not two. The message says that a write of the same process held the lock,
   and names the setting.
3. **It gives up before its transaction begins.** The lock comes first, the connection and the transaction after it, so a write
   that gives up has written nothing and holds nothing.
4. **The lock is handed on in the order in which the writes asked.** The lock of the runtime (`System.Threading.Lock`) is not
   fair: a thread that gives it back and asks again at once gets it before a thread that waits already. Without a limit that
   is a longer wait. With one, a write gives up although no write held the lock for long: sixteen threads that each wrote
   single entries in a loop, with a busy timeout of one second, lost 10 and 11 of about 11,000 writes in two runs of four
   seconds. So the lock is one of LUI's own (`WriterGate`): the write that gives it back hands it to the one that has waited
   longest. A write waits for the writes that asked before it, and for nothing else.
5. **Every write takes the lock through one method** (`Database.EnterWriter`). The lock itself is private. The statements of a
   write ask for it only on a thread that holds it, and a thread that does not is refused, so no write can wait for it
   outside the limit.

6. **A sync that could not give its lease back does not keep the next one out.** A linked sync that gives up gives its lease back
   at its end, and that is a write too: it can give up as well. The catalog remembers such a lease, and the next sync of that
   index through the same catalog gives it back in the transaction that takes its own; `Initialize()` does not take it for a
   sync that runs elsewhere. The run that held it is over, so nothing is
   taken from a sync that runs.

This holds for every write of LUI's own that took the lock: `Upsert`, `UpsertMany`, `UpdateWeight`, `UpdatePriority`, `Remove`,
the syncs of both kinds of index, `Refresh`, `RefreshMany`, `ApplyPending`, `CreateTriggers`, `DropTriggers`, `Optimize`,
`Rebuild` and `Check`. A write in a transaction of the application never took this lock and does not take it now. Creating and
dropping an index never took it either: they wait for the file, with the busy timeout of SQLite.

## Consequences

- **A changed behaviour.** A write that waited longer than the busy timeout for a batch or a sync of its own process, and then
  succeeded, now fails after the busy timeout (five seconds by default). The ways out are the ones the documentation names for
  a writer of another process: a longer `BusyTimeout` (up to ten minutes), or repeating the write. The CHANGELOG says so.
- **A sync can give up too.** A sync takes the lock once per batch. A batch that waits longer than the busy timeout for an
  `UpsertMany` or a `Rebuild` of its process ends the sync with the same exception. The batches before it are committed, as
  they are when a writer of another process is in the way, and the sync is run again (decision 6). Another process, and another catalog object on the same file, still sees
  a lease that was not given back until it expires, after 60 seconds at most; that was so before, when the file was busy.
- **The longest wait of a single write is twice the busy timeout:** once for the lock of the process, then once for the lock
  of the file, when a writer of another process holds it at that moment. **A sync that gives up waits once more while it tidies
  up** (its lease, or the temporary table of an embedded sync), so its call can take about twice as long as that.
- **Many threads that write single entries at once write fewer of them.** Handing the lock on costs a change of thread for every
  write. Measured on 2026-12-23 (cloud container, 4 cores, .NET 10, `Upsert` of single entries in a loop for four seconds,
  one run each; the ratios hold, the numbers do not):

  | Threads | The lock of the runtime | Handed on in order |
  |---:|---:|---:|
  | 1 | 13,507 writes | 12,923 writes |
  | 2 | 8,942 | 6,189 |
  | 4 | 10,436 | 6,209 |
  | 16 | 11,611 and 11,062, with 10 and 11 that gave up | 6,240 and 6,584, none gave up |

  One thread loses nothing. Threads that compete write about 30 to 45 per cent fewer entries, and each write waits its turn, a
  few milliseconds, instead of a time nobody can name. Many entries at once belong in `UpsertMany`, which takes the lock once.
- **No public member changes.** The option keeps its name, its type, its range and its default.
- **Still not possible: to cancel the wait.** The single writes take no `CancellationToken`. That would be new public API and
  is not part of this decision.

## Alternatives

| The alternative | Why not |
|---|---|
| A setting of its own for the wait inside the process | A new public member, and two settings for one situation. An application that wants a longer wait wants it for both. |
| An exception of LUI's own | The application would handle two cases for "another writer is busy", and code that retries on `SQLITE_BUSY` today would miss the new one. |
| The lock of the runtime with the limit, and a note that a write can give up when many write at once | A write that fails although nothing was slow is a fault the application cannot reason about, and a sync could lose a batch the same way. |
| Hand the lock on only to a write that has waited long, and let the others overtake until then | It keeps more of the throughput in a burst, but under a steady load every write that waits is soon one that has waited long, and the result is the order of arrival again, with more states to get wrong. |
| Leave the wait as it is and document it | A web request that writes has no way to give up. |
| Wait the rest of the busy timeout for the file, so that both waits together are one busy timeout | The wait for the file is the `busy_timeout` of the connection, which stays with the pooled connection (issue #237). Setting it per write costs a statement on every write. |
