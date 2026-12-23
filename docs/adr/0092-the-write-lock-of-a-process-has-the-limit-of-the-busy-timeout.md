# 0092 — The write lock of a process has the limit of the busy timeout

- **Status:** Accepted (owner, 2026-12-23)
- **Date:** 2026-12-23
- **Builds on:** [0046](./0046-the-busy-timeout-is-the-wait-for-a-lock.md) (the busy timeout is the wait for a lock),
  [0015](./0015-the-linked-index-is-loosely-coupled.md) (one writer per file),
  [0070](./0070-the-catalogue-holds-no-connection.md) (a write takes a connection from the pool and the lock of the writes)
- **Affects:**
  - `src/Nordmann.LUI/Storage/Database.cs` (`EnterWriter`, the only way to the lock)
  - `src/Nordmann.LUI/Indexes/` (`EmbeddedIndex.cs`, `EmbeddedCheck.cs`, `EmbeddedSync.cs`, `LinkedIndex.cs`, `LinkedSync.cs`: every write)
  - `tests/Nordmann.LUI.Integration.Tests/Concurrency/WriterLockTests.cs` (new), `tools/mutation-check.sh` (two mutations)
  - `docs/api.md`, the CHANGELOG
- **Issue:** #340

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
4. **Every write takes the lock through one method** (`Database.EnterWriter`). The lock itself is private. The statements of a
   write ask for it only on a thread that holds it, and a thread that does not is refused, so no write can wait for it
   outside the limit.

This holds for every write of LUI's own: `Upsert`, `UpsertMany`, `UpdateWeight`, `UpdatePriority`, `Remove`, the syncs of both
kinds of index, `Refresh`, `RefreshMany`, `ApplyPending`, `Optimize`, `Rebuild` and `Check`. A write in a transaction of the
application never took this lock and does not take it now.

## Consequences

- **A changed behaviour.** A write that waited longer than the busy timeout for a batch or a sync of its own process, and then
  succeeded, now fails after the busy timeout (five seconds by default). The ways out are the ones the documentation names for
  a writer of another process: a longer `BusyTimeout` (up to ten minutes), or repeating the write. The CHANGELOG says so.
- **A sync can give up too.** A sync takes the lock once per batch. A batch that waits longer than the busy timeout for an
  `UpsertMany` or a `Rebuild` of its process ends the sync with the same exception. The batches before it are committed, as
  they are when a writer of another process is in the way, and the sync is run again. The lease of a linked sync that cannot
  be given back for the same reason expires on its own, as before.
- **The longest wait is twice the busy timeout:** once for the lock of the process, then once for the lock of the file, when a
  writer of another process holds it at that moment.
- **No public member changes.** The option keeps its name, its type, its range and its default.
- **Still not possible: to cancel the wait.** The single writes take no `CancellationToken`. That would be new public API and
  is not part of this decision.

## Alternatives

| The alternative | Why not |
|---|---|
| A setting of its own for the wait inside the process | A new public member, and two settings for one situation. An application that wants a longer wait wants it for both. |
| An exception of LUI's own | The application would handle two cases for "another writer is busy", and code that retries on `SQLITE_BUSY` today would miss the new one. |
| Leave the wait as it is and document it | A web request that writes has no way to give up. |
| Wait the rest of the busy timeout for the file, so that both waits together are one busy timeout | The wait for the file is the `busy_timeout` of the connection, which stays with the pooled connection (issue #237). Setting it per write costs a statement on every write. |
