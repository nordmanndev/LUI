# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- **`Check()` of a linked index finds an entry that is not in its search index** (#480): the entry is in the table of
  the entries, `Count()` counts it, and no search finds it. The report says how many there are, names a few keys and
  the way out: `Refresh(id)` writes such an entry again — `Sync()` does not as long as the row is unchanged. LUI does
  not leave such an entry behind; the check is for a file that was damaged or written by hand.

### Changed

- **Every SQL statement of an index stands in one directory** (#348), inside the library — no statement changes, and
  no behaviour: the record of the statements and their plans (`StatementRecordTests`) is the same, file by file.
  - An embedded index has `EmbeddedStatements`, a linked index `LinkedStatements`; what every source has is
    `SourceStatements`. Each statement stands there complete, under its name, and is built once when the source is
    built. The code that runs one takes it by its name (`source.Statements.BatchKeep`); before, a statement was put
    together from parts each time it was asked for, in the class of the source.
  - The two kinds of key of a linked index share one directory. `LinkedTextSource` overrode 36 members of
    `LinkedSource`, two families kept alike by hand; it overrides six now, none of them a statement. Where the two
    kinds differ, both forms stand side by side — in `LinkedStatements`, and for the parts in `LinkedParts`.
  - A write allocates a little less (an upsert 4,064 bytes instead of 4,600, a change of the weight 3,192 instead of
    3,344, measured on a small index); a query allocates what it did.
  - The price is paid where a source is built: all its statements at once, about 25 µs and 120 to 130 KB for a linked
    index and 10 µs and 39 KB for an embedded one (multi-word, with transliteration; best of 15 rounds of 5,000). A
    source that built a statement when it was asked for one took 2 to 6 µs and 9 KB, and 0.3 µs and 1 KB. A handle
    builds its source once. A call by name on the catalog (`ApplyPending()`, a warm-up) builds one per index and
    call, as before. No query and no write builds one.
  - What is not a statement of a source stays where it was — among it the statements over `lui_meta`, the lease of a
    sync, the pragmas, the checks of the application's table and the probe of the folding.

- **The data of a query and of a sync is passed on as a value with a name** (#355), inside the library — no behaviour
  changes, and no public member.
  - The result of a typo correction was a tuple of five and of six values; it is `Corrected` and
    `CorrectedCandidates` now, two `struct`s whose members are named. A query allocates no more for it.
  - A linked index asked "did the table change under the index" in one helper that took the operation as a delegate,
    so the result left the operation through a captured variable. `Search`, `Pending` and `Sync` return their result
    now, each with the same `catch`; a search and `Pending` allocate one delegate less for it — 160 and 112 bytes on
    a small index (47,592 to 47,432 bytes for a corrected search, 2,992 to 2,880 for `Pending`). The time is the same
    within what the measurement shows.
  - A transaction of the linked sync is a `Step` that the caller begins, works in, commits and disposes; the order is
    what it was — the write lock, the checkpoint, the transaction, the guard, the lease, the work, the lease, the
    commit. A batch, a removal and a merge step return what they did.
  - One case keeps its captured variable: `ApplyPending()` counts a batch through the one helper that runs a write in
    the transaction of the application or in its own. A second helper that returns a value would be a copy of it.
- **One spelling: "catalog"** (#355) — in the comments, the names of the tests, `README.md` and `docs/api.md`. The
  decision records, their file names and the released sections of this file keep "catalogue": they are history.
- **`LuiCatalog` is divided into three parts** (#351), inside the library — its public surface is the same, member by
  member, and no behaviour changes. Behind it stand `CatalogFile` (the path, the file and its opening),
  `IndexDirectory` (creating, opening and dropping an index, and the handles) and `CatalogMaintenance` (the calls by
  name). `LuiCatalog.cs` went from 1,437 lines to 557, most of them the documentation of the public members.

- **The test seams of `Database` stand in one type** (#354), inside the library: `DatabaseSeams` holds the five members
  that only tests set, and `Database` holds one reference to it. Nothing changes for an application, and a query
  allocates what it did.

- **One place says what an error means** (#350), inside the library — the public API is unchanged, and so is every
  exception with its message but the one named below.
  - The typed handles run every operation through one place that knows an index that was dropped: 47 equal `catch`
    blocks in six classes are gone. Running through it allocates nothing: a query allocates what it did, to the byte.
  - A write that SQLite refuses — the file may not be written, or the index has used up its document ids — is explained
    by one place, `WriteRefusal`; the fifteen operations that write ask it in one form of `catch`.
  - **A linked index with a text key that has used up its document ids says so**: `Sync`, `ApplyPending`, `Refresh` and
    `RefreshMany` throw an `InvalidOperationException` that names the index and the way out (drop it, create it again,
    sync it), as an embedded index does. Before, the bare `SqliteException` of the failed CHECK reached the application.
  - One helper makes and runs a command (`Storage.Sql`); six classes lose their private copies.
  - Five architecture tests keep the three rules, and nine controls of the mutation check show that the tests bite.

### Fixed

- **A refresh of a linked index that fails in a transaction of the application changes nothing** (#478). `Refresh`
  and `RefreshMany` are several statements, and an error of one of them undid only that one: an application that caught
  the exception and committed kept an entry that the search no longer found — seen with document ids that are used up.
  A savepoint around the statements makes the call whole. That holds for `RefreshMany` as a whole too: a key that is
  out of range, a cancellation or an error at the n-th key undoes the keys before it, where they stayed before — as
  with a transaction of LUI itself, which was always rolled back. The one case without the savepoint: the call runs
  while a statement of the application that writes is still returning rows (`UPDATE … RETURNING`); SQLite opens no
  savepoint there, and the refresh works as it did — a call that fails there still leaves a half: roll back.

- **A test of the linked sync has a bound that moves with the machine** (#473), in the tests only — the library is
  unchanged. `LongestLock_does_not_count_the_time_the_sync_waited_for_the_lock_of_the_application` compared
  `LongestLock` with a fixed bound of one second and failed once on the Windows lane with 1.25 s. The bound is now the
  time the sync ran after the application let go of the lock, and a second for the checkpoint before its first
  transaction. A wait that is counted is still found. The cause of the one failure is not known: a failure now says
  when the sync started, when the application let go and when each transaction of the sync ended.

## [0.9.0] — 2026-12-29

The round of **0.9.0**: the test set-up, put on a basis that can be read. **The library is unchanged** — no member of the
public API, no behaviour and no number of the format differs from 0.8.0, and an application has nothing to do but take the
version. What changed is around it: the tests are named and ordered by what they prove, one page says for every kind of test
why it exists and how to read a failure, the mutation check is one file per theme and takes a quarter less time, one place asserts a
budget, and a checkout carries 26 MB of corpora instead of 162 MB.

### Removed

- **Two corpora that no measurement read** (#457), from the tests only — the library is unchanged. `places.tsv.gz`
  (82 MB) and `movies.tsv.gz` (8 MB) were read by one unit test each; `wiki-titles.tsv.gz` holds its first million
  titles (11 MB, it was 57 MB), which is all a budget or a benchmark reads. A checkout carries 26 MB of corpora
  instead of 162 MB. The entries a measurement reads are the same, so no number moves.
- **Guards of the past and lists the compiler holds** (#453), from the tests only — the library is unchanged.
  `ReleaseThreeTests` (the shape of 0.3.0 and the version of the round), `SpecificationIsGoneTests`,
  `CatalogueIsOneFileDocumentationTests` and `QueryPlanTests` (its four plans are in the recorded statements) are gone;
  `RemovedMembersTests` no longer reads the CHANGELOG of 0.4.0; `PublicApiShapeTests` no longer lists the names retired
  before 0.1.0 and with 0.4.0 — a member that comes back is a line of the API file (ADR-0089). The rules of the design that
  ADR-0089 leaves to the tests stay, all of them. Two helpers of the tests that nothing used are gone. A release edits no test for its version: the test
  of the package version reads `Directory.Build.props`.

### Changed

- **The tutorial check runs the steps on one file** (#328), in the tools only. The tutorial says that every step
  uses the same `app.db` and builds on the step before; the check ran every page in a folder of its own and could
  not see one step breaking a later one. It runs the pages in their order in one folder now, and a control of the
  mutation check proves it: an index of step 2 with the name of an index of step 4 fails the check at step 4.
- **Seven more rules of the public API are guarded** (#406), in the tests only — the library is unchanged. A new
  public member with its line in `PublicAPI.Unshipped.txt` builds, so these rules need a test: the catalog has its
  named members and none writes an entry; a call by name takes no piece of a definition; a builder only describes;
  the hosting package extends only the service collection; `LuiIntegrityReport` has no keys; what a report computes
  cannot be set; a text is also a span or a memory of `char`. Each has its control in the mutation check. A second
  equality through `IEquatable<T>` is refused by the build (CA1067). ADR-0089 has the note.
- **The mutation check builds what a mutation changed, and no more** (#458), in the tools only — the library is
  unchanged. A run has one copy of the repository under git instead of a copy per control: git puts it back before
  the next control, and the output of the build stays. Measured on four cores, the four shards one after the other:
  2802 s instead of 3850 s (27 % less), and each of the 326 controls ends with the same result as before. A copy
  that cannot be put back stops the run.
- **One place asserts a budget** (#456). `QueryPerformance` is gone: it measured what `BudgetPerformance` measures
  and asserted against limits that stood in its code. The allocation of a query is now asserted at every number of
  entries against the limits of `budgets.json` (p50 ≤ 60 KB, p95 ≤ 100 KB; it was 250 KB in the code), because the
  scenario of three million entries is not reached and the lane asserted nothing about it. The members `optimize`
  and `database` of `performance.scenario.json`, which only that measurement read, are gone.
- **`docs/benchmarks.md` is the picture of today, and the records by issue are `docs/benchmarks-history.md`** (#456).
  The record had grown to 1,750 lines in which the targets of today stood above runs of every round. The page keeps
  the status, the targets, the rules, the corpora, the machine, the lane and the tables of the last benchmark run;
  every record of a run moved to the history, unchanged but for the words that pointed at the other part of the page. The links to a record point there, and the guard of the
  budget tables reads both pages.
- **The tables of the benchmarks stand in `docs/benchmarks.md`** (#456), not in the README: the README keeps the table
  of the limits and links to them. The guard of the tables is called `BenchmarkTablesTests` (it was
  `ReadmeBenchmarksTests`) and reads the record; `tools/benchmarks.sh` writes the tables there.
- **The integration tests are named by what they prove** (#455). Renamed: `ThinHandleTests` → `HandleLookupTests`,
  `GuardTests` → `StaleHandleTests`, `OneFileTests` → `JournalModeTests`, `AtomicCheckTests` → `RecreatedIndexTests`,
  `PoolIsolationTests` → `ConnectionPoolPerFileTests`, `ConcurrencyTests` → `ReadersBesideAWriterTests`,
  `EmbeddedIndexTests` → `EmbeddedSchemaTests`, `LinkedIndexTests` → `LinkedDefinitionTests`. `CatalogTests` is gone:
  its tests are with their subject (`OpenWaysTests`, `JournalModeTests`, `PragmasTests`, `KeyTypeTests`, and the new
  `CatalogDisposeTests`, `SqliteVersionTests`, `IndexNameTests`, `CatalogBasicsTests`). `LinkedBatchSyncTests` (1,815
  lines) is seven files: `LinkedSyncBatchTests`, `…CancelTests`, `…LeaseTests`, `…RecreatedIndexTests`, `…MergeTests`,
  `…LogAndLockTests`, `…TypoDictionaryTests`. The measurements of allocation have a folder, `Allocation`. No test
  changed its name or its body.
- **The architecture tests have four folders** (#455): `Code`, `Documentation`, `Build` and `History`.
  `PublicApiShapeTests` (1,500 lines) is four files by theme. No test changed its name or its body.
- **The tests of the test helpers have a folder of their own in the unit tests** (#455): `Testing` holds
  `BudgetMachineTests` and `CorpusFileTests`. The test of the package version takes a prerelease label
  (`0.9.0-alpha`).
- **The controls of the mutation check live in one file per theme** (#454): `tools/mutations` holds twenty files — the
  repository, the public API, a linked index, the typo tolerance and so on — and `tools/mutation-check.sh` is the runner
  that reads them. No control changed what it mutates or what catches it. One control is new (the
  catalog gets no `CheckKeys()`), and `--check` no longer depends on the git settings of the machine.
- **One page on the tests** (#452): [`docs/testing.md`](docs/testing.md) says for every kind of test why it exists, how to
  run it and how to read a failure — the unit, integration, architecture and sample tests, the measurements, the mutation
  check and what the compiler already checks. The testing strategy (`docs/testing-strategy.md`) is a part of it and no page
  of its own any more. The map of the tests has a row per folder instead of a row per file; what a file proves is the
  comment of its class, and the guard of the map holds that every test file has one.
- **The mutation check checks its own controls in seconds** (#451): `tools/mutation-check.sh --check` applies every
  mutation and builds nothing; a control whose pattern no longer matches its line is named before the long run. The CI
  runs it before the build, and `--list` prints every control.

### Fixed

- **A test of the N-gram Dice no longer fails now and then** (#325), in the tests only: `A_comparison_allocates_nothing`
  measured one window, and an allocation of the runtime in it failed the test. It asks for one clean window now, and
  the bound is 0 bytes where it was 1,000.

## [0.8.0] — 2026-12-27

The round of **0.8.0**: two additions to the public API — **`UpdateWeightMany`**, which changes the weights of many entries in
one transaction, and **`TypoReach`**, which sets how far into a word a typo is corrected — and a round of measurements that made
the syncs, the query ordered by the weight alone and `CheckPayloads()` faster. The LUI format stays 3, files of 0.5.0 to 0.7.1 are
read as they are, and no index has to be built again.

**One thing to look at when upgrading:** a write that waits for another write of its own process now gives up after
`LuiPragmas.BusyTimeout` (five seconds by default) with `SQLITE_BUSY`, where it waited without a limit (#340, below). An
application whose writes wait longer than that behind a long `UpsertMany`, `Rebuild` or sync repeats the write or sets a longer
timeout.

The packages now ask for the patch 10.0.16 of `Microsoft.Data.Sqlite`, `System.IO.Hashing` and the `Microsoft.Extensions`
abstractions, where 0.7.1 asked for 10.0.15 (#415, below): an application that pins one of them at 10.0.15 moves its pin.

### Added

- **`UpdateWeightMany` changes the weights of many entries of an embedded index in one transaction** (#339, ADR-0094):
  `tags.UpdateWeightMany(counters)` takes pairs of a key and a weight — a dictionary as it is — and returns how many of them
  named an entry; a key without an entry changes nothing, as with `UpdateWeight`. In its own transaction the call is all or
  nothing. Measured at 200,000 entries: 1,000 changes in 0.12 s instead of 0.31 s with 8.8 MB of log instead of 49.6 MB,
  100,000 changes in 7 s instead of 27 s with 46 MB instead of 4.8 GB. The call holds the lock of the writes while it runs, so
  very many weights are best passed in pieces. Nothing that exists changes.
- **How far into a word a typo is corrected is a setting of the index: `TypoReach`** (#437, ADR-0095).
  `index.SingleWord().TypoTolerance().TypoReach(LuiTypoReach.TwelveLetters)` — the steps are `TenLetters` (the default, what
  every index did before), `TwelveLetters` and `FifteenLetters`, on the embedded and both linked builders. The typo dictionary
  holds the beginnings of every word up to the reach, and an error behind it is not corrected. Measured on a German word list
  of 685,829 words with one error (#384): ten letters 130–138 MB and none of the errors in the letters 11 to 15 corrected,
  twelve 177–185 MB and 61 per cent of those in the letters 11 and 12, fifteen 203–212 MB and 99.7 per cent of those and 78 per cent of
  those in the letters 13 to 15. The numbers are of one word list: short words pay and gain nothing. The reach is part of the
  stored definition unless it is the default, so an index of an earlier version opens unchanged; an index that exists is not
  created again with another reach (`DropIndex` first). `LuiIndex.TypoReach` and `LuiIndexInfo.TypoReach` read it.

### Changed

- **`CheckPayloads()` is a third faster on an index whose payloads cannot be read** (#440). It threw and caught an exception
  of its own for every such entry, beside the one of the serializer; it now asks for the reason. The list it returns is the same.
  Measured at 100,000 entries, none readable: 0.36 to 0.47 s instead of 0.65 to 0.71 s. `docs/api.md` says what the one
  snapshot of the call means for the write-ahead log beside writes. The allocations of the payload path of a query and of a
  write were measured and are left as they are (`docs/benchmarks.md`).

- **A sync of a linked index is 6 to 9 per cent faster, and leaves up to 4 MB of write-ahead log beside the file** (#342). Before
  each of its transactions the sync started the log over and cut the file to nothing; it now starts the log over and lets a
  limit of 4 MB cut the file, so the file is not grown again for every transaction. Measured at a million rows: a first sync
  38.8 s instead of 41.6 s, an unchanged one 7.29 s instead of 7.91 s. The largest size of the log during a sync (one
  transaction) and the longest lock are the same. **The `-wal` file is up to 4 MB after a sync where it was empty before** — or
  as large as the last transaction that followed a restart, if that is larger; it goes when the last connection closes. The limit
  is a setting of the sync's own connection and is taken back before the connection returns to the pool.
- **A write waits for another write of its own process no longer than `LuiPragmas.BusyTimeout`** (#340, ADR-0092). It waited
  without a limit before: a single `Upsert` waited as long as an `UpsertMany`, a `Rebuild` or a batch of a sync of the same
  process ran. It now gives up after the busy timeout (five seconds by default) with the `SqliteException` `SQLITE_BUSY`, the
  exception a writer of another process causes, and it has written nothing. **An application whose writes waited longer than
  that and then succeeded now sees the exception:** repeat the write, or set a longer `BusyTimeout` (up to ten minutes). A sync
  whose batch waits that long ends the same way: run it again; a lease it could not give back does not keep the next sync of
  the same catalog out. The writes of a process get the lock in the order in which they asked. Threads that write single
  entries at the same time therefore take turns and write fewer entries per second than before (ADR-0092 has the numbers); one
  thread loses nothing, and many entries at once belong in `UpsertMany`. The public API does not move.

- **An embedded sync that changes little is 10 to 20 per cent faster** (#338). The temporary table in which a sync notes the
  keys of the index stored every key twice; it stores it once now (a table without a rowid). Measured at a million entries: a
  sync of an unchanged source 6.0 s before, 5.0 s after. The first sync into an empty index takes the time it took. The keys the
  source does not have are removed in the order of the keys, as before; the report and the state of the index after the sync
  are the same. The file format and the public API do not move.

- **A query that the weight alone orders is up to twice as fast on an embedded index** (#344). With
  `LuiRankingOrder.WeightOnly` and no typo correction (the index forgives none, or the query says `TypoTolerance = false`) the
  query uses no text of a candidate, and no longer reads it: it reads the search index alone and the text of the hits with the
  hits. Measured at 200,000 entries over 400 inputs: 0.46 ms before, 0.21 ms after, and half the memory; a single input
  gained between a quarter and 60 per cent. The result is the same, field by field, the count of the candidates included. Every other order, a query with a correction and a linked index are unchanged. The
  public API does not move.

- **A linked sync over a table with text keys no longer reads every refreshed row in every batch** (#430). The two statements
  of a batch that drop what a `Refresh` or `ApplyPending` wrote beside the running sync read every such entry, in every batch
  — beside a sync of a million rows with 100,000 rows refreshed, 4 of its 10 seconds (measured: 6 s after). A batch now counts
  those entries and reads whichever is fewer: them, or the entries of its own range by their key; when there is none it runs
  neither statement. Beside fewer refreshed rows than a batch holds nothing changes. Tables with whole-number keys were not
  affected. The schema, the file format and the public API do not move.

- **A linked sync over a table with text keys no longer gets slower with every batch** (#321). The last statement of a batch,
  which takes the keys the batch brought in step out of the outbox, read every entry that the sync had reached so far — half
  of the time of a sync of a million rows that changed nothing (measured: 9.0 s before, 4.5 s after). It now reads the keys of
  the outbox in the range of the batch, and nothing when the outbox is empty. Tables with whole-number keys were not affected.
  The schema, the file format and the public API do not move.

- **An embedded sync, and `Optimize()` of an embedded index, merge the search index in steps** (#337, ADR-0093). They ran one
  `optimize` of FTS5 before: one transaction that wrote the whole search index, with the write lock held for all of it — after a
  sync that changed a single entry too. The merge now runs in steps of about 4 MB, each in a transaction of its own. Another
  write gets its turn between two steps, and the write-ahead log stays at a few megabytes (measured beside a search index of
  57 MB: about 5 MB, where it was 59 MB). **What `LuiSyncReport.Merged` means does not change:** an embedded sync merges when it
  changed anything, down to one segment, and `Merged` is `true` in the report of a sync that returned. A sync is not cancelled
  in its merge, as before. New is what a merge leaves that **fails between two steps** (the file or the write lock was busy for
  the whole busy timeout): every entry is written and the index answers every query, but its search index has more than one
  segment until `Optimize()` or the next sync that changes something. Beside threads that write without a pause a merge ends
  after a number of steps that the size of the file sets, and can leave a few small segments. The query times, the file format
  and the public API do not move.

- **The runtime family moves to the patch 10.0.16** (#415): `Microsoft.Data.Sqlite`, `System.IO.Hashing` and the `Microsoft.Extensions`
  packages, together. **The bundled SQLite moves with it, from 3.53.3 to 3.54.0** (`SQLitePCLRaw` 2.1.13 to 2.1.14). LUI folds the
  characters as before (ADR-0091), and no index has to be built again, except as 0.7.1 says. The public API does not move.

### Fixed

- **A sync of a linked index ends while threads refresh without a pause** (#428). The merge at the end of the sync ended only
  with a step that found nothing left to merge. Two or more threads that call `Refresh` on the index all the
  time commit new segments between any two steps, so every step had work: the sync did not end while they went on (seen: 16,465
  steps in 45 seconds), kept its lease and left `NeedsInitialSync` as it was. The merge now also ends after a number of steps
  that the size of the file sets, as the merge of an embedded index does (ADR-0093); the two share one rule. What the refreshes
  wrote beside the merged index stays in a few small segments, which the next sync or `Optimize()` takes in. No change of the
  file format or of the public API.

## [0.7.1] — 2026-12-22

A patch for one fault: **LUI opens a catalog with SQLite 3.54**, which `Microsoft.Data.Sqlite` 10.0.16 brings. The public API, the
dependencies and the LUI format do not change, and files of 0.5.0, 0.6.0 and 0.7.0 are read as they are.

### Fixed

- **A catalog opens with `Microsoft.Data.Sqlite` 10.0.16** (#416, ADR-0091). It brings SQLite 3.54.0, whose tokenizer no longer folds the
  noncharacters U+FFFE and U+FFFF, and LUI refused it with a `LuiEnvironmentException`. LUI folds the two itself now and works with both
  versions of SQLite. No index has to be built again, and the LUI format stays 3. Only an index that 0.7.0 or an earlier version created
  **and** that holds a text with one of the two characters needs a look: `Sync()` a linked one; drop an embedded one,
  create it again and load its entries. ADR-0091 says what happens without it.

## [0.7.0] — 2026-12-20

The round of **0.7.0**: the repository follows the Nordmann standards (#221). **The public API does not change**, the two
packages carry the same dependencies and the same files as in 0.6.0, and the LUI format stays 3: files of 0.5.0 and 0.6.0 are
read as they are. It is a minor and not a patch because the build, the checks and the way a change reaches `main` changed
underneath the packages. Nothing needs to migrate.

### Changed

- **The compiler checks the public API** (#397, ADR-0089): both packages carry `PublicAPI.Shipped.txt`, which holds the API of
  0.6.0, and `PublicAPI.Unshipped.txt`. A public member that changes fails the build until the file says so. The solution is
  `Nordmann.LUI.slnx`.
- **The build settings are the standards' files** (#396, ADR-0088): `.editorconfig` and `Directory.Build.props` come with
  the standards, LUI's own settings live beside them (`.globalconfig`, `Directory.Build.targets`), the version is the
  line `<Version>`, and every project commits its `packages.lock.json`, which the CI restores in locked mode.
- **The checks of a pull request are the standards' three** (#395): `build-and-test`, `static-analysis` and
  `dependency-scan`, the same steps as `scripts/ci-local.sh` on a developer's machine.
- **One long-lived branch, `main`** (#392, ADR-0086): an issue branches from `main` and comes back through one squash-merged
  pull request; a release is a pull request on `main` and then the tag.
- **The decisions live in `docs/adr/`** (#393, ADR-0087) and the working rules in `CONTRIBUTING.md` (#394); `.agents/`
  is local and never tracked.
- **Issues carry a type** — Feature, Task or Bug — and their state and priority are four labels: `ready`, `blocked`,
  `prio:high` and `prio:low` (#398).

## [0.6.0] — 2026-12-10

The round of **0.6.0**: a query explains itself on request — what the typo correction did, why, and how far its correction is (#380,
ADR-0085); a letter left out of a long word is corrected (#381); an index that forgives no typo no longer reports a dictionary that is not
ready (#380); and the documentation says what the probes of 0.5.0 found missing (#382).
**The two correction fields of the result are renamed — read the migration note.** The LUI format stays 3: files of 0.5.0 are read as
they are.

### Added

- **A query explains itself on request** (#380, ADR-0085): `Query(text).Explain()` or `LuiQueryOptions.Explain`, and the result carries
  `Explanation` — what the typo correction did (`LuiCorrectionOutcome`: `Corrected`, `NothingNear`, `TooShort`, `SwitchedOff`,
  `FoundAtWordStart`, `DictionaryNotReady`), the correction, its distance (counted on at most the first ten letters of each word) and the
  corrections that were searched. Without it `Explanation` is `null` and no object or list of it is made. New types: `LuiExplanation`,
  `LuiCorrectionExplanation`, `LuiCorrectionVariant`, `LuiCorrectionOutcome`.

### Changed

- **Breaking: `CorrectedQuery` is `CorrectedTo`, `CorrectionSkipped` is `TypoDictionaryNotReady`** (#380, ADR-0085), on
  `LuiResult<TKey>` and `LuiResult<TKey, TPayload>`. The old names are removed, without an obsolete step. The sample answers with
  `correctedTo` and `typoDictionaryNotReady`.
- **The documentation says what the probes of 0.5.0 found missing** (#382): when a sync reports `Merged` (an embedded sync that changed
  anything, a linked sync always), that `Refresh` and `RefreshMany` take their keys out of the outbox and out of `Pending`, and that the
  ranking hands a similarity measure the search form of the query and of the text, with the case folded.

### Fixed

- **A letter left out of a word of eleven letters or more is corrected** (#381) — an input of ten letters or more, in its first
  nine letters, when the first ten find nothing at one edit. The typo dictionary holds beginnings of up to ten letters, so the beginning such an input should
  match was never in it: `zitrnenkuchen` found nothing. The first nine (at `TwoErrors` also the first eight) are now looked
  up for beginnings of ten letters, and the rest of the word is kept. No more memory; one or two more lookups per such word
  on the correction path. The tenth letter left out is still not corrected, and a letter moved (one left out, one too many
  further on) can get a correction that finds nothing before the right one; ADR-0012 has the note and the measurements.
- **A query that asks an index of `LuiTypoDistance.None` to correct is not told that the dictionary is not ready** (#380): such an index
  has no dictionary and never will; `TypoDictionaryNotReady` is `false`, and the explanation says `SwitchedOff`.

### Migration

- Rename `result.CorrectedQuery` to `result.CorrectedTo` and `result.CorrectionSkipped` to `result.TypoDictionaryNotReady`. A client of
  the sample reads `correctedTo` and `typoDictionaryNotReady`.
- On an index of `LuiTypoDistance.None`, a query with `TypoTolerance(true)` had `CorrectionSkipped == true`; its
  `TypoDictionaryNotReady` is `false`. A caller that waited for that dictionary waits no more: there is none.

## [0.5.0] — 2026-12-10

The round of **0.5.0**: a linked index over a table with a text key (#267), a linked sync that writes the changed rows only (#298, ADR-0081), a
smaller file and a cheaper sync from the performance analysis of 2026-12-07 (#329: #330–#336, ADR-0082, ADR-0083), self-explanatory names of the
schema objects (#316, ADR-0084), and the sample and the documentation of the typed API (#263). **The LUI format is 3: files of 0.4.0 are refused —
read the migration note first.** No public member is removed and no signature changes (one member is added, `LuiLinkedSyncReport.Written`). The
changes the compiler does not see are named below: a connection string passed as a path is refused (#233), the endings `_content` and `_entries`
of an index name are reserved (#316), `Create` throws `LuiDefinitionMismatchException` where it threw `LuiLinkedTableException` for a changed
definition (#267), `LuiLinkedSyncReport.Removed` also counts the entries of rows that are gone (#335), and a linked `Sync()` that writes and
removes nothing no longer rebuilds a built typo dictionary (#335, ADR-0083).

### Added

- **The sample and the documentation show the typed API end to end** (#263): the sample declares its indexes once
  (`SearchIndexes`), types its payloads (`[LuiPayloadName]`, the registry) and follows the host pattern — the factory of `AddLui`
  only opens the catalog, `Create` after `Build()`, a background `Initialize()` and a readiness check; its tests show how an
  application tests its search with a real catalog. The README and `docs/api.md` start the typed section with a before / after
  example, step 3 of the tutorial is the payload in the application's type, and the migration notes of 0.4.0 name every removed
  member row by row (in the section of 0.4.0, which promised them). A test keeps the removed members out of every page but this
  changelog and the *before* halves of the examples.
- **A linked index over a table with a text key** (#267, step 2): `LuiLinkedIndexDefinition<string>` links a table whose primary key is
  one text column — a ULID, a UUID written as text —, with or without a rowid. `Create`, `Sync`, `Refresh`, the triggers with
  `ApplyPending`, `Check` and the queries work as for a whole-number key, and the ranking is the same. The column must be the whole
  primary key and of a text type, and the primary key of the collation `BINARY`; another table is a `LuiLinkedTableException` that says why. A row whose key
  is `NULL`, the empty text or a blob is left out and counted in `LuiLinkedSyncReport.KeyOutOfRange`. The index gives every key a number
  of its own and keeps it while the row stays indexed (4,294,967,295 numbers over the life of an index; updates use none). Indexes with
  `long` and `int` keys keep their schema and their statements beside it (the fingerprint of #298, below, changes both kinds). 0.4.0 cannot use an index with text keys. A `Guid` key of a
  linked index stays refused and now names the way — `string` keys in the form the table holds — and #307. What the text path costs is
  measured against a whole-number key on the same rows: at a million rows a query 1.7 to 2.9 times as much (median), ULID and UUID
  within 7 % of each other, a table without a rowid 19–25 % less than one with a rowid; the sync as long as with a number; an
  index 25 % (ULID) to 35 % (UUID) larger
  ([`docs/benchmarks-history.md`](docs/benchmarks-history.md#text-keys-of-a-linked-index), `LinkedTextKeyPerformance`;
  [ADR-0080](docs/adr/0080-a-linked-index-reads-a-table-with-a-text-key-by-its-key.md)).

### Changed

- **The tables, columns, indexes and triggers of LUI say what they are** (ADR-0084, #316; names only, the file format stays 3, every statement keeps its
  query plan — the plan records show it): the columns `s_norm`, `s_compact`, `s_p1`, `s_p2`, `s_rowid`, `s_rank`, `gen` are `search_text`,
  `search_text_compact`, `prefix_1`, `prefix_2`, `fts_rowid`, `sort_rank`, `sync_generation`; the table of an embedded index `lui_<name>` is
  `lui_<name>_content`, the table of LUI of a linked index `lui_<name>` is `lui_<name>_entries`; their indexes end in `_prefix_1`, `_prefix_2` and (linked)
  `_sync_generation`; the triggers `_ai`, `_au`, `_ad` are `_after_insert`, `_after_update`, `_after_delete` (`lui_<name>_content_…` for an embedded
  index, `lui_<name>_…` on the application's table for a linked one). Since an embedded and a linked index no longer name their triggers alike, the
  refusal of `DropIndex` for triggers "named like its own on a table that is not its own" is gone. The names of an index may no longer end in `_content` or `_entries`
  (reserved, like `_fts` and `_pending`: the triggers of an embedded `x` and of a linked `x_content` would carry the same names). Release 0.5.0 is the
  first that has these names; no file of 0.4.0 is read (see the migration note).
- **A query creates no string for the names of its parameters, and `Refresh` of a linked row reads the text once** (#336): the names `$d0` …
  of the hits statement are made once and shared (one `Search` with 20 hits allocates 0.6 KB less), and `Refresh` reads the bytes of the text and
  takes the fingerprint and the string from them (decoded as the file stores its texts: UTF-8, or UTF-16 in a file of the application), where it read the text twice. The fingerprint is the one a `Sync` takes for the same row, and
  the hits and the result of a `Refresh` are unchanged.

- **A linked sync rebuilds a built typo dictionary only when it changed something** (ADR-0083, #335, amends ADR-0025 point 8): a `Sync()` that
  wrote or removed no row leaves the dictionary as it is — an unchanged second sync of a million rows no longer pays 5.4 s and a 575 MB peak for a
  rebuild that changes nothing. `LuiLinkedSyncReport` has a new property `Written` (the rows whose search entry the sync wrote), and `Removed` counts
  the entries a batch removed for a row that is gone, too. A sync that ended half way, or while the dictionary was being built, makes the next one rebuild. A word of a row that `Refresh`
  removed lingers until a sync that changes something, `RebuildTypoDictionary()` or a restart, and so do the rows another catalog or process wrote: a reader process
  calls `RebuildTypoDictionary()` in a quiet phase.

- **The file is smaller: the text is stored once** (ADR-0082, #333): `search_text` of a single-word index and `search_text_compact` of a multi-word index are `VIRTUAL` generated columns,
  computed by the triggers, by FTS5 `rebuild` and by the integrity check instead of being stored a second time (−7 % of the file at 200,000 entries, both kinds; the load and the
  queries are unchanged). The price is maintenance: at 200,000 entries `Check()` takes 0.6 s instead of 0.3 s (single-word) and 2.5 s instead of 0.4 s (multi-word), `Rebuild()` 6.8 s instead of 4.2 s
  (multi-word). The file format stays 3.

- **The file is smaller: no `_docsize` table in an embedded index** (ADR-0082, #332): the FTS5 table of an embedded index (single-word and multi-word) is created with
  `columnsize = 0`, so FTS5 keeps no length of its entries (3.1 MB of 46 MB at 200,000 entries). Only `bm25` reads them, and LUI never calls it. A linked index is
  unchanged — SQLite refuses `columnsize = 0` together with `contentless_delete = 1`. Hits and their order are the same. The file format stays 3.

- **The file is smaller: no unique index on `fts_rowid`** (ADR-0082, #331): an embedded index is created without `lui_<name>_rowid` (3.7 MB of 46 MB at
  200,000 entries), a linked index with whole-number keys without `UNIQUE` on `fts_rowid`. The join from the search index runs over `doc_id` since ADR-0006,
  so no query, write or sync changes; `Count()` of an embedded index reads the index on its key. The file format stays 3.

- **The LUI format is 3: a file of 0.4.0 is refused** (#298): a linked index keeps the fingerprint of its texts in its table (below), and
  `Open`, `OpenReadOnly` and `OpenOrCreate` of a file whose indexes 0.4.0 wrote throw a `LuiFormatException`: "The file 'app.db' was written
  by LUI 0.4.0 (format 2); this version reads format 3. Recreate the indexes." There is no migration — a file that 0.4.0 could still write
  on would carry fingerprints 0.4.0 does not keep. See *Migration* below
  ([ADR-0081](docs/adr/0081-a-linked-sync-writes-the-search-entries-of-the-changed-rows-only.md)).
- **`Nordmann.LUI` depends on `System.IO.Hashing`** (#298): Microsoft's package of the line of .NET 10 (10.0.15, MIT, no dependency of its
  own on `net10.0`), for the fingerprint of the texts of a linked index. It moves with `Microsoft.Data.Sqlite`
  ([ADR-0081](docs/adr/0081-a-linked-sync-writes-the-search-entries-of-the-changed-rows-only.md), [ADR-0004](docs/adr/0004-dependencies.md)).
- **`Create` compares the stored definition before it checks the table** (#267): an index that exists under the name with another
  definition — another table, another key type — is a `LuiDefinitionMismatchException` naming the fields, as `Index` says it. Until now the
  table was checked first: `Create` of a linked definition over a table that is not there (yet), under the name of an index over another
  table, was a `LuiLinkedTableException` about the new table instead. A changed definition whose table is not ready is now a mismatch first —
  `DropIndex`, then `Create` checks the table.
- **The runtime family moves to the patch 10.0.15** (#223): `Microsoft.Data.Sqlite` and the `Microsoft.Extensions` packages, together. The SQLite
  engine stays the same — SQLitePCLRaw 2.1.13, checked on the resolved packages — and the public API does not move. The repository stays on the
  LTS line of .NET 10: Dependabot proposes no new major of `Microsoft.Data.Sqlite*`, `Microsoft.Extensions.*` and `Microsoft.SourceLink.*` and no SDK
  outside the band of 10.0.4xx, and `LtsLineTests` holds the rule ([ADR-0047](docs/adr/0047-the-pipelines-change-only-with-the-repository.md), note of 2026-12-06).
- **A connection string is refused as a path** (#233): `LuiCatalog.Open`, `OpenOrCreate` and `OpenReadOnly` throw an `ArgumentException` when the
  path is a connection string of the provider — a part of it names the file with `Data Source`, `DataSource` or `Filename`
  (`"Data Source=app.db"`, `"Mode=ReadWrite;Data Source=app.db"`). Until now the string was taken as a file name: `OpenOrCreate` created a file
  that was literally called `Data Source=app.db`, without an error. The message does not repeat the string (it can carry a password). An equals
  sign alone makes no connection string; a path of which a part is exactly one of the three keywords before its equals sign is refused — pass
  it with a prefix (`./Filename=x/app.db`)
  ([ADR-0078](docs/adr/0078-a-connection-string-is-refused-as-a-path.md)).
- **A dirty window is measured again when it is a one-off** (#285): the three tests that hold that the similarity of a query allocates
  nothing (`The_measure_allocates_nothing` of Damerau-Levenshtein, Jaro-Winkler and Levenshtein) failed four times on CI with 1832 to 7312 bytes
  in one iteration and were green on the re-run (#251, #192, #165). A clean first window of a hundred calls passes — 0 bytes, the bound does
  not move —; a first window with one allocating iteration passes only when the next two windows are clean, two allocating iterations fail at
  once, and the failure names the windows, the iterations and the bytes. An allocation rarer than once in 200 calls is caught less often than
  by the single window — accepted by the owner
  ([ADR-0079](docs/adr/0079-a-dirty-window-is-measured-again-when-it-is-a-one-off.md)).

### Fixed

- **`DropIndex` moves the schema counter also when the tables of the index are gone** (#287): when a migration of the application had
  removed them already, `DropIndex` removed only the row in `lui_meta` — a `DELETE`, which SQLite's schema counter does not see. An open
  call that had judged the definitions just before, or a reload that had read the file just before, could then hand out a handle that the
  drop had not stopped, and after a new `Create` of the name that handle answered on the new index; a handle of another catalog that was
  used between the drop and the next `Create` came back after it instead of failing. The drop now creates and drops a table no index
  can have (`lui_meta-drop`) in its transaction, so the counter moves. Every process that writes the file needs this version for it
  ([ADR-0075](docs/adr/0075-the-catalog-holds-the-definitions-and-the-runtime-of-an-index.md)).
- **A linked sync leaves its search index in one segment** (#298): the merge in steps at the end of a sync stopped at FTS5's own
  measure of "nothing left", which leaves up to three segments on each level, and every segment is one more look-up for every query of
  the index — a query without a hit was 23 % slower than on 0.3.0, whose sync ended with `optimize`. The first step of the merge now
  gives a negative page count (`'merge', -N`), which puts the segments into one merge, and the later steps a positive one with
  `usermerge` 2, which goes on with that merge until one segment is left — each step still about `N` pages in a transaction of its
  own, and a refresh between two steps does not start the merge over ([ADR-0077](docs/adr/0077-the-state-of-a-linked-index.md)).
- **A query builds its hits once** (#298): the typed handle converted the hits of a query a second time; the query now makes the typed hit
  while it reads it. A query with twenty hits allocates about 1.2 KB less. `LuiTimings.Payload` and `Total` now include the conversion of
  key and payload, as the documentation of `Payload` says ([ADR-0073](docs/adr/0073-the-index-definition-and-the-typed-handles.md)).
- **A linked sync writes the changed rows only** (#298): every batch of a sync deleted the search entries of its rows and wrote them again,
  whatever changed — at a million rows the second sync took twice as long as on 0.3.0. LUI's table of a linked index now keeps the
  fingerprint of the text each search entry was written from (`text_hash`, XxHash3 over the bytes of the text), and a batch writes a row
  only when it is new or its text, weight or priority changed; the entries of the other rows only take the generation of the sync.
  At a million rows a sync that changes nothing takes 5.5 s instead of 31 s (17.5 s on 0.3.0), and a sync after 14 % of the texts
  changed 10.7 s instead of 28 s (15.5 s on 0.3.0) ([ADR-0081](docs/adr/0081-a-linked-sync-writes-the-search-entries-of-the-changed-rows-only.md)).

- **The numbers of the typo dictionary name their word list** (#246): the documentation said that the 138 MB of the first records
  could not be reproduced and that the 194 MB of the budget were unexplained. Both are reproduced: the budgets are measured on the corpus
  `words.txt`, the first records and `TypoContractTests` on the list of `tools/fetch-wordlist.sh`, whose words are shorter (138 MB and
  241 MB against 194 MB and 388 MB). The size does not depend on the runtime, the GC or the machine. No limit changed
  ([the typo dictionary](docs/typo-dictionary.md#2-what-every-distance-costs)).

### Migration

- **Rebuild the typo dictionary of a linked index yourself where a sync no longer does it** (#335, ADR-0083): a process whose dictionary must
  learn rows that another catalog or process wrote, or forget a word that `Refresh` removed, calls `RebuildTypoDictionary()`; its own `Sync()`
  rebuilds only when it wrote or removed a row.
- **Rename an index whose name ends in `_content` or `_entries`** (#316, ADR-0084): such a name is refused now (an `ArgumentException`, inside a
  `LuiConfigurationException` where a definition is used — `Create`, `Index` —, bare for maintenance by name and for `LuiInitializeOptions.Indexes`). Choose another name for the definition; the index is created again anyway, because a file of 0.4.0 is
  refused (below).
- **Recreate the indexes of a file of 0.4.0** (#298, format 3): `Open`, `OpenReadOnly` and `OpenOrCreate` refuse it, and `DropIndex` is out
  of reach with them. Once, before the first start of 0.5.0: a file that holds only LUI is deleted; in the application's own database a
  migration of the application drops `lui_meta`, the tables `lui_<name>`, `lui_<name>_fts` and, for a linked index, `lui_<name>_pending` of
  every index, and the triggers of a linked index on the application's table (`lui_<name>_ai`, `lui_<name>_au`, `lui_<name>_ad`) — they
  write into the outbox and would fail until it is there again. The application's own tables stay. Then `Create` the indexes again and
  fill them: `Sync()` for a linked one, `UpsertMany` or `Sync` for an embedded one
  ([ADR-0081](docs/adr/0081-a-linked-sync-writes-the-search-entries-of-the-changed-rows-only.md)). The triggers carry new names in 0.5.0
  (`lui_<name>_after_insert`, `_after_update`, `_after_delete`, above): if your own migration emits `TriggerScript()`, emit the script of 0.5.0 again, and
  drop the triggers of 0.4.0 (`_ai`, `_au`, `_ad`) there — LUI does not look for them, and a trigger of 0.4.0 left on the table would write into an outbox that is gone.
- **Pass the file, not the connection string** (#233): `LuiCatalog.OpenOrCreate("Data Source=app.db")` → `LuiCatalog.OpenOrCreate("app.db")`. A call
  that still passes a connection string fails at start with an `ArgumentException` that says so. If an earlier version created a file named
  `Data Source=app.db` next to the application, it is an empty catalog of its own — delete it (with its `-wal` and `-shm`).

## [0.4.0] — 2026-12-04

The public API may change until 1.0.0 ([ADR-0071](docs/adr/0071-the-freeze-comes-with-1-0-0.md)): every break has a reason that makes the API clearer, a
minor version, a migration note and its own record, and no member is marked `[Obsolete]` before 1.0.0.

The round of **0.4.0**: the index definition and the typed handles (ADR-0073), the payload registry (ADR-0072), the hit that carries its payload (ADR-0074),
definitions in the catalog (ADR-0075), the host pattern and maintenance by name (ADR-0076), the linked sync in batches (ADR-0077), and the removal of every replaced
member. **Format 1 files are not read — read the migration note first.** The performance budget against 0.3.0 was read once at the end (#275,
[`docs/benchmarks-history.md`](docs/benchmarks-history.md#the-budget-of-040-issue-275)): two of four budgets were missed and the values ship as measured; the optimization is
[#298](https://github.com/nordmanndev/LUI/issues/298). The sample application is adapted only as far as the new API needs; its showcase, the tutorial of the payload
and the rest of the documentation follow the new API in 0.5.0 (#263).

### Added

- **The index definition** ([ADR-0073](docs/adr/0073-the-index-definition-and-the-typed-handles.md), #261): an index is
  declared once, as `LuiIndexDefinition<long>` (embedded) or `LuiLinkedIndexDefinition<long>` (linked) — typically a
  `static readonly` field — and the catalog hands out **typed handles** for it: `catalog.Create(definition)` creates the index or
  opens it (and compares the stored definition), `catalog.Index(definition)` opens one that is there, and
  `catalog.Create(a, b, c)` creates several in one transaction. The handles are concrete classes — `LuiEmbeddedIndex<long>`,
  `LuiLinkedIndex<long>`, the read side `LuiIndex<long>` — with typed `LuiEntry<long>`, `LuiQuery<long>`, `LuiResult<long>` and
  `LuiHit<long>`. New: `LuiIndexDefinitionBase`, `LuiIndexSource`, `LuiConfigurationException`. An invalid definition throws
  a `LuiConfigurationException` on its first use, not where its field is initialised; a mismatch names the fields that differ,
  and the similarity is never one of them. The API stays synchronous: `Sync(IAsyncEnumerable<LuiEntry<long>>)` blocks.

- **The payload variants of the definitions and handles** ([ADR-0073](docs/adr/0073-the-index-definition-and-the-typed-handles.md), #269):
  `LuiIndexDefinition<long, RecipePayload>` and `LuiLinkedIndexDefinition<long, ChefView>` declare the payload type once;
  `catalog.Create(definition)` / `catalog.Index(definition)` return `LuiEmbeddedIndex<long, RecipePayload>` /
  `LuiLinkedIndex<long, ChefView>` with the typed `LuiIndex<TKey, TPayload>`, `LuiEntry<TKey, TPayload>`, `LuiQuery<TKey, TPayload>`,
  `LuiResult<TKey, TPayload>` and `LuiHit<TKey, TPayload>`. The payload comes right after the text in
  `Upsert(key, text, payload, weight, priority, transaction)`; a handle with a payload has **no write without a payload**, a `null`
  payload throws, and `entry with { … }` cannot set one to `null`. The payload is written with the serializer that the
  payload registry of the catalog holds for its type (#260, below). The hit carries it as `hit.Payload` (#262, below). The new `LuiLinkedIndexBuilder<TPayload>` has the options of the untyped builder, so `WithPayload` and the
  options can be called in any order; the map of a linked definition is code, never stored or compared, and each definition uses its own.

- **The payload registry — a serializer per payload type** ([ADR-0072](docs/adr/0072-the-serializer-is-bound-to-the-payload-type-through-a-registry.md), #260):
  the serializer is bound to the **type** of the payload, not to the catalog, so two indexes of one file can use two formats.
  `LuiPayloadRegistry` — `Use(JsonSerializerContext)` registers every type of a source-generated context as strict JSON, `Use<TPayload>(serializer)`
  registers a serializer for exactly one type (MessagePack, protocol buffers, a format of the application) — is set in the new
  `LuiCatalogOptions.Payloads`. There is **no silent precedence and no catch-all**: `Use<T>` wins over the contexts, a type registered twice
  with it, and two contexts that both know a type an index needs, are a `LuiConfigurationException` (the second one naming both contexts), and
  a type that no registration knows is one too — thrown by `catalog.Create(definition)` and `catalog.Index(definition)`, with the name of the
  definition, before anything is written. The registry is frozen when the catalog is opened. New: `ILuiPayloadSerializer<TPayload>`
  (`Format`, `Serialize`, `Deserialize`; **a serializer that changes its wire format must change its `Format`**),
  `LuiPayloadSerializer.Json<TPayload>(context)` (the format `json-strict-v1`), `LuiPayloadRegistry` and `LuiPayloadNameAttribute`.

- **The fingerprint of an embedded payload index** (ADR-0072, #260): an embedded index with a payload stores the **name of its payload
  type** and the **format** of its serializer (`payloadTypeName`, `payloadFormat` in `lui_meta`, part of LUI format 2) and compares both when it is
  created or opened — another type, or the same type in another format, is a `LuiDefinitionMismatchException` that says what differs
  (*stored 'recipe', declared 'MyApp.Other'*; *the payloads of 'recipes' were written in format 'json-strict-v1', the registered serializer writes
  'msgpack-v1'*). The name is the value of **`[LuiPayloadName("recipe")]`**, or a stable name that LUI computes from the namespace and the class
  — without assembly name or version (`MyApp.Envelope<MyApp.Tag>`, `Outer+Inner`, `MyApp.Tag[]`): **put the attribute on every payload type**,
  because renaming the class or its namespace is otherwise a changed definition (drop and fill again). An index stored with a payload type opens
  only with a `LuiIndexDefinition<TKey, TPayload>`, and one stored without only with a `LuiIndexDefinition<TKey>`. A linked index stores neither
  field and needs no registry entry. Two different types with the same name look the same to LUI. A payload type is one concrete type:
  `object`, an interface and an abstract class are a `LuiConfigurationException` (an index of one would be a catch-all).

- **The key types `int`, `string` and `Guid`** ([ADR-0073](docs/adr/0073-the-index-definition-and-the-typed-handles.md), #270): a definition
  takes `long`, `int`, `string` or `Guid` as its first type argument — `LuiIndexDefinition<Guid>`, `LuiLinkedIndexDefinition<int>` — and
  `hit.Key` and every key parameter of the handle have that type. An embedded index takes all four; a linked index takes `long` and `int`
  (`string` and `Guid` on a linked definition is a `LuiConfigurationException` that names #267). The stored definition names the exact key
  type (`long`, `int`, `string`, `guid`), and opening an index with another one — `int` against `long` included — is a
  `LuiDefinitionMismatchException` naming `keyType`. A `Guid` is stored in the canonical form `"D"`, lower case. A linked `int` index leaves
  the rows whose key is outside the `int` range out of `Sync`, `Refresh` and `ApplyPending` and counts them in
  `LuiLinkedSyncReport.KeyOutOfRange`. Any other key type is a `LuiConfigurationException` on first use that names the allowed types.
  New: `LuiKeyType` (`Long`, `Int`, `String`, `Guid`; `LuiKeyKind` is removed in #268), `LuiKeyException` (a stored key that does not convert — a
  damaged file; it names the index and the key; there is no `CheckKeys()`, because a stored key always converts) and `LuiFormatException`.

- **`hit.Payload` — the hit carries its payload, loaded with the query** ([ADR-0074](docs/adr/0074-the-hit-carries-its-payload.md), #262):
  `LuiHit<TKey, TPayload>.Payload` is a plain value, set when `Search` or `Execute` returns — no I/O, no serializer call, no map call, no
  exception, no cache — and it works after the catalog has been disposed. An embedded index reads the payload bytes of the hits **with the hit
  rows, in the snapshot of the query**, and deserializes them before the query returns (one call per hit); a linked index runs the map once per
  hit. **A payload that cannot be read fails the query**: a serializer that throws, a stored payload that is missing, a map that throws or
  returns `null` throw a `LuiPayloadException` naming the index, the key and the type — one broken payload fails the whole query instead of
  returning a partial result, and accessing a hit never throws. What "unreadable" means is the serializer's verdict: the strict JSON of LUI
  refuses a payload of an old shape, a tolerant serializer may read it. The cost is bounded by `MaxResults`; **"a payload that is never read
  costs nothing" (ADR-0035) no longer holds** for an index with a payload — and a hit of an index **without** a payload type has none and
  its query selects no payload column. The untyped `LuiHit` and its `GetPayload<T>()` are removed in #268.

- **`CheckPayloads()` — finding the payloads that cannot be read** (ADR-0074, #262): `LuiEmbeddedIndex<TKey, TPayload>.CheckPayloads(ct)` returns a
  `LuiPayloadCheck<TKey>` (`Unreadable`, `IsHealthy`) of `LuiUnreadablePayload<TKey>` (`Key`, `Message`): **a full read of the index** — every stored
  payload once, in one snapshot, with the guard of the handle inside it — for maintenance, not for every probe. `Check()` stays the structural
  check and reads **no payload** and calls **no map**. A linked index has no `CheckPayloads()`: its payload is not stored. **Changing a payload
  type** (with `LuiPayloadSerializer.Json`): removing or renaming a field makes the old payloads unreadable, and every query whose result holds one
  fails — **the search of that index is down until the entries are rewritten**, about 40 seconds per million entries at the rate of `UpsertMany`
  (26,052/s, `docs/benchmarks-history.md`), and longer for a whole large index (87 s per million in "The build"); adding a field with a default keeps the
  old payloads readable. The ways: a new index (`recipes_v2`) filled from the source and switched to — no window —, or deploy the new type and
  rewrite every entry with `Upsert`, `UpsertMany` or `Sync`, `CheckPayloads()` listing the ones still missing. Upgrading payloads belongs to the
  migration topic of a later release (`docs/api.md`, "Changing a payload type").

- **The state of a linked index — `NeedsInitialSync`** ([ADR-0077](docs/adr/0077-the-state-of-a-linked-index.md), #272): `LuiLinkedIndex<TKey>.NeedsInitialSync` and
  `LuiLinkedIndex<TKey, TPayload>.NeedsInitialSync` are `true` from the creation of the index until its first complete `Sync()`. The flag is the new
  column `needs_initial_sync` of `lui_meta` (part of LUI format 2; the stored definition of an index does not change), it is **read from the file on every call**,
  so a second catalog sees a sync that another process completed at once, and it is cleared in the transaction that commits a complete sync — a cancelled
  or failing sync leaves it `true`. LUI does nothing on its own: the application reads the state and decides. `Create(definition)` of a linked index
  still syncs nothing and installs no trigger, and checks that the table of the application exists (a `LuiLinkedTableException` naming the index otherwise).

- **The linked sync in batches** ([ADR-0077](docs/adr/0077-the-state-of-a-linked-index.md), extending ADR-0016, #271): `Sync(options, cancellationToken)` of a linked index
  reads the rows of the application's table in the order of their key, `LuiSyncOptions.BatchSize` (10,000 by default) rows at a time, and writes each batch — added or replaced
  by key — in a transaction of its own; `options.Progress` is told after every batch. There is **no clear at the start**: a search during the sync sees the old state plus the
  batches committed so far, never an empty index. **A linked sync is not atomic**: while it runs the index is partly old and partly new. The entries of rows that are gone
  are removed at the end **by generation** — every sync takes the next generation number (`lui_meta.sync_generation`) and every row it writes carries it in the new column `gen` of
  LUI's table of the index —, in batches of `BatchSize`, each in a transaction of its own, and only when every batch is written; then FTS5's index is merged in **steps** (FTS5
  `merge`, 4,096 pages a step, each in a transaction of its own) instead of one `optimize`, and the transaction of the last step clears `NeedsInitialSync`. FTS5's automatic
  merge is off while a batch loads and back on before its commit. A sync that is cancelled or fails keeps the batches it committed, removes nothing that was not removed yet,
  does not finish the merge, leaves `NeedsInitialSync` as it was and releases its lease; running it again is always correct. The sync truncates the write-ahead log (a best-effort checkpoint that never waits) right before each of its transactions, so the log grows by one transaction at a time — a few tens of megabytes at a million rows (measured: 16 MB in the batches of a first sync, 42 MB in the batches of a second sync, which replace every entry, 37 MB in a step of the removal; the database was 322 MB) — and not by the whole index, also beside writers of the application; a reader of the application that holds a snapshot for long still stops the log from starting over. A built typo dictionary is rebuilt once, at the end.
  `LuiLinkedSyncReport` gets `Batches`, `Removed` and `LongestLock` (the longest time the sync held the write lock of the file in one transaction).

- **One sync of a linked index at a time — `LuiSyncInProgressException`** (ADR-0077, #271): a sync takes a **lease** on its index — the owner and the expiry (60 seconds, UTC, from
  `LuiCatalogOptions.TimeProvider`) in `lui_meta` — and renews it in every transaction. A second `Sync()` of the same index, in this process or another, while the lease is valid
  throws the new `LuiSyncInProgressException` (`IndexName`, `Owner`, `ExpiresAt`); it does not wait. The lease of a process that stopped expires and is taken over; a sync that
  finds at its next batch that it lost its lease — it paused for longer than the lease and another sync took it over, or the index was dropped and created again — stops with the
  same exception and writes nothing more.

- **Linked indexes and the sync — the README says how to deal with it** (#271): a section "Linked indexes and the sync" — triggers first, then the first sync
  (`if (index.NeedsInitialSync) index.Sync()`), before the application accepts writes; the write-ahead log grows by a transaction at a time and not by the whole index; a cancelled sync keeps its
  batches; one sync per index; and the **starvation that is not fixed**: SQLite has no lock queue, so a very large sync beside a busy application can make
  the application's writes wait — give them a generous busy timeout, retry on `SQLITE_BUSY`, begin write transactions with `BEGIN IMMEDIATE`.

- **Maintenance by name — `Indexes()`, `Count(name)`, `Check(name)`, `Optimize(name)`, `Rebuild(name)`** ([ADR-0076](docs/adr/0076-maintenance-works-by-name.md), #273): a tool, an admin
  endpoint or a health check inspects and maintains every index of a catalog **without its definition and without its payload type**. `catalog.Indexes()` returns one `LuiIndexInfo` per
  index — `Name`, `Source` (`LuiIndexSource.Embedded` or `Linked`), `Kind`, `PayloadType` and `PayloadFormat` (stored for an embedded index with a payload type, `null` otherwise), `KeyType`,
  `TypoDistance`, `TypoDictionaryState` — in the order of the names; the definition fields come from the memory of the catalog, with no statement that reads them (one statement asks whether the
  schema counter moved), and the state of the typo dictionary is read when it is called. `Count(name)`, `Check(name)` (structure only: **it reads no payload and calls no map**) and
  `Optimize(name)` work for embedded and linked indexes; `Rebuild(name)` for an embedded index only — for a linked one it throws an `InvalidOperationException`
  (`'chefs' is a linked index; rebuild it from its table with Sync() on its handle.`). None of them returns a handle or writes an entry. They meet the guards of every operation
  (ADR-0075): the check of the schema counter and the work are one step, an index that is gone is a `LuiIndexNotFoundException` that names it, and a call by name declares no definition, so
  an index that another process created again with another definition is used as it is stored. A name that is not known reloads the definitions once and is remembered as missing until the
  schema counter changes. A catalog opened with `OpenReadOnly` lists and counts; `Optimize`, `Rebuild` and `Check` are a `LuiReadOnlyException` that names the index. **Migration: none — the members are new** (two existing members change a detail: see *Changed*). Which check for what: `Check()` / `catalog.Check(name)` reads no payload but holds the write lock of the file while FTS5 checks the index, and a linked index's payload columns are checked (health checks on a schedule), `CheckPayloads()` reads every stored payload (maintenance, after a change
  of the payload type). New public type: `LuiIndexInfo`.

- **`catalog.Initialize()` — the one explicit start call** ([ADR-0076](docs/adr/0076-maintenance-works-by-name.md), #266): `Initialize(LuiInitializeOptions? options = null, CancellationToken cancellationToken = default)`
  returns a `LuiInitializeReport` and does everything an index needs at the start of a process, **in LUI's order and by the state of each index**: (1) the triggers of every linked index whose
  triggers are missing or stale (`CreateTriggers()`), (2) the first sync of every linked index that still needs one, one after the other, in batches, (3) the outbox, (4) the typo dictionaries — last, so
  that they know the words of the syncs and the outbox, and **one after the other**, so that the peak memory is that of the largest dictionary. A second call does nothing. It is **synchronous** — there is no
  `InitializeAsync` — and LUI never calls it on its own. `LuiInitializeOptions` switches each step off (`InstallTriggers`, `InitialSync`, `ApplyPending`, `WarmUpTypoDictionaries`), limits the run to some
  indexes by definition (`Indexes`; `null` is every index, from the stored definitions; a definition of an index that does not exist is a `LuiIndexNotFoundException` before any step), and takes the options of the
  syncs (`Sync`) and a progress (`Progress`, a `LuiInitializeProgress` before each step and after each batch). **Several processes:** the first sync is guarded by the lease of #271 — of two processes that start together
  exactly one runs it, and the other skips it and reports `InitialSyncRunningElsewhere` without waiting or failing; a typo dictionary is per process, and an index with a file step left gets none yet.
  **One failing index does not stop the others**: the call ends with a `LuiInitializeException` that carries the complete `Report` and the `Errors` by index name. A cancelled call keeps what it finished.
  **A catalog opened with `OpenReadOnly`** builds the dictionaries and leaves the file steps to the writing process. The report has one `LuiInitializeIndexReport` per index (`TriggersInstalled`,
  `Sync`, `PendingApplied`, `TypoDictionaryBuilt`, `Skipped`, `Failed`, `FailedStep`, `Elapsed`) and a total; `ToString()` is a log line. Each dictionary takes seconds and some hundred MB at the size of the German word list.
  **Migration: none — the members are new.** New public types: `LuiInitializeOptions`, `LuiInitializeProgress`, `LuiInitializeStep`, `LuiInitializeReport`, `LuiInitializeIndexReport`, `LuiInitializeException`, `LuiInitializationNeeds`;
  `LuiCatalog.IsReadOnly` says how the catalog was opened.

- **Forgetting is visible — `LuiIndexInfo.NeedsInitialization`** (ADR-0076, #266): a `[Flags]` `LuiInitializationNeeds` — `None` when the index is ready; `Triggers`, `StaleTriggers`, `InitialSync`,
  `InitialSyncRunningElsewhere`, `TypoDictionary` — read from the state like `Initialize()` reads it. Without `Initialize()` a typo-tolerant index reports `TypoDictionary` and a linked one
  `InitialSync | Triggers`. A readiness check is `catalog.Indexes().All(index => index.NeedsInitialization == LuiInitializationNeeds.None)`; on a read-only catalog it asks for `TypoDictionary` only.
  `Indexes()` now reads the file for each **linked** index (the triggers, the flag of the first sync and its lease, in one snapshot); an embedded index costs no statement.
  **Migration: `LuiIndexInfo` has a new `required` property** — code that constructs one (a test double) sets `NeedsInitialization`; code that reads one is unchanged.

- **`AddLuiOutbox` — the one background loop LUI needs** (ADR-0076, #266): `AddLuiOutbox(TimeSpan interval)` or `AddLuiOutbox(Action<LuiOutboxOptions>)` (`Interval`, 30 s by default; `MaxBackoff`, 5 minutes by
  default) registers a service of the host that calls `catalog.ApplyPending()` every `Interval` and stops with the host. **It does nothing at the start** — that is `Initialize()`, which the application calls; LUI
  offers no hosted service that calls it. **A failing round never stops the host**: it is logged through the logger of the host (a warning, with the exception), the next round waits with exponential backoff up to
  `MaxBackoff`, and the first round that works goes back to the interval. On a catalog opened with `OpenReadOnly` the host does not start (`a read-only catalog cannot apply the outbox`). `AddLuiWarmup` is removed (#268);
  `Initialize()` with `AddLuiOutbox` replaces it. **Migration: none — the members are new.** New public type: `LuiOutboxOptions`.

- **The host pattern** (ADR-0076, #266; README "Starting up", `docs/api.md`): the factory of `AddLui` only **opens** the catalog; `catalog.Create(…)` and `catalog.Initialize()` are explicit steps after `Build()`, so that
  every configuration error stops the start at a line of `Program.cs`. The documented default for a container is a background service of the application that **repeats `Initialize()` until the report says `Ready`** (also after a failure that may pass, with a growing pause; an exception that escapes it would stop the host): the host is up at once, a readiness check says
  "not ready" until it is done, and a long first sync does not fail a liveness probe. The short form for a small application is `catalog.Initialize();` before `app.Run()`.

### Changed

- **The freeze comes with 1.0.0** (ADR-0071, #259): until 1.0.0 a `0.x` minor may break the public API where it makes it clearer — with a migration note and its own record, and no `[Obsolete]` before 1.0.0.

- **The baseline and the budget of 0.4.0 are measured** (#274, #275; `docs/benchmarks.md`): the noise of `QueryBenchmarks` on `v0.3.0` against itself, and the budget of #258 read at the end of the round against that baseline.
  Two of four budgets were missed and 0.4.0 ships with the values as measured; no limit of `budgets.json` was lowered. The optimization is #298 (0.5.0).

- **The comment of `LuiTypoDictionaryState.NotBuilt` is true again** (#266): it said that the first correction builds the dictionary, which stopped being true with ADR-0042 — a query never builds it; `Initialize()` or `WarmUpTypoDictionary()` does.

- **A stored definition that cannot be read is a `LuiDefinitionMismatchException` that names the index; `DropIndex` takes such a row** (ADR-0076, #273): a row of `lui_meta`
  whose definition is `null` or malformed JSON used to surface as an `InvalidOperationException` or as the bare `JsonException` of the parser, naming no index; now every read of it —
  `Indexes()`, `Count`, `Check`, `Optimize`, `Rebuild(name)`, the open calls — throws `LuiDefinitionMismatchException` with the parser error as inner exception, and `Indexes()` throws for
  one damaged row instead of listing around it. **Migration:** where you caught the old exception types for a damaged row, catch `LuiDefinitionMismatchException` and call
  `DropIndex(name)`. `DropIndex` of such a row now removes it and returns `true` (it returned `false` for a `null` definition and threw for malformed JSON): a row whose source column
  says `Linked` is dropped as a linked index — its outbox, search index and entries, and its triggers only with `dropTriggers: true` —, one that says `Embedded` as an embedded index
  (also refused without `dropTriggers` when a trigger of its names sits on another table), and a row whose source is neither is refused with a `LuiDefinitionMismatchException` and nothing is removed.

- **A payload definition needs a payload registry** (#260, ADR-0072): `LuiIndexDefinition<TKey, TPayload>` is created and opened with the serializer
  that `LuiCatalogOptions.Payloads` holds for `TPayload`. It no longer uses `LuiCatalogOptions.PayloadSerializer` — a typed definition on a catalog
  that has only that is a `LuiConfigurationException` at `Create` or `Index`, which says where to set the registry —, and `LuiCatalogOptions.PayloadSerializer` with the non-generic `ILuiPayloadSerializer` is removed (#268): the registry is the one way to serialize.

  **Migration:**

  ```text
  // before (0.3.0)
  new LuiCatalogOptions { PayloadSerializer = LuiPayloadSerializer.Json(AppJsonContext.Default) }
  ```

  ```csharp
  // after (0.4.0) — and put [LuiPayloadName("recipe")] on every payload type
  new LuiCatalogOptions { Payloads = new LuiPayloadRegistry().Use(AppJsonContext.Default) }
  ```

- **LUI format version 2 — 0.4.0 does not read the files of 0.3.0** (#270, ADR-0073): the LUI format version (the `schema_version` of
  `lui_meta`, not SQLite's own schema counter) goes from 1 to 2, and `Open`, `OpenReadOnly` and `OpenOrCreate` of a file whose indexes
  were written in another format throw a `LuiFormatException` **when the catalog is opened**: "The file 'app.db' was written by LUI 0.3.0
  (format 1); this version reads format 2. Recreate the indexes." A file of a newer format is rejected the same way. The later changes of
  0.4.0 add to format 2 before the release. There is no migration.

- The stored definition of an index names its key type exactly: an embedded index with `long` or `string` keys is stored as before, and
  `int` and `guid` are new names. The word of the mismatch about the version of an index is now "LUI format", not "schema version".

- **`LuiLinkedIndexBuilder.WithPayload<TPayload>` returns `LuiLinkedIndexBuilder<TPayload>`** (it returned the untyped
  `LuiLinkedIndexBuilder`), and `TPayload` is `where TPayload : notnull`. The map stays typed end to end: the cast per hit and the
  "the map built an 'X'" error of the payload path are gone for a definition. A `LuiLinkedIndexDefinition<long>` (no payload) no
  longer takes a builder with `WithPayload`, and it is a compile error rather than a `LuiConfigurationException`. The old
  `catalog.CreateLinked(name, …)` is removed (#268): a linked definition with `WithPayload` is a `LuiLinkedIndexDefinition<TKey, TPayload>`. Only a call that kept the result of `WithPayload` in a variable of the type
  `LuiLinkedIndexBuilder` has to change its type.

- **The builders describe, the catalog creates.** `LuiIndexKindBuilder`, `LuiEmbeddedIndexBuilder` and `LuiLinkedIndexBuilder`
  hold no catalog and no name any more, and their public `Create()` — documented as "the catalog calls this; an application does
  not" — is gone: the catalog creates an index from a definition.

- The message of a `LuiLinkedTableException` thrown while an index is created now starts with `Index '<name>': `, and the original
  exception is its inner exception (ADR-0073: every creation names the index that failed). The type is unchanged.

- **The catalog holds the definitions and the runtime of each index; a handle is thin** ([ADR-0075](docs/adr/0075-the-catalog-holds-the-definitions-and-the-runtime-of-an-index.md), #265).
  `LuiCatalog.Open`, `OpenOrCreate` and `OpenReadOnly` read every stored definition once, and the runtime of an index — its source,
  its statements, its query runner — is built once and kept. `catalog.Index(definition)` (and `Create(definition)`) returns **the same
  handle instance for the same definition object**: after the first call it allocates nothing and executes no SQL, so a request can
  take its handle where it needs it (0.3.0: 23 µs and 20 KB per open call). The definitions are the catalog's memory, the **content is
  never cached** — what another process writes is visible at once. Every operation of a handle reads SQLite's schema counter
  (`PRAGMA schema_version`) on the connection it uses, before its first statement: when another process dropped the index, the
  operation throws a `LuiIndexNotFoundException`, when it created the index again with another definition, a
  `LuiDefinitionMismatchException` — **a handle of an index that was dropped and created again under the same name no longer works on the new
  index** (0.3.0 and the first versions of 0.4.0 did; take a new handle from `Create` or `Index`). An index created again with the same
  definition is not stale. An unknown name reloads the definitions once. `Create` is atomic across processes: two that create the same
  index at once leave one index. A section on several processes on one file is on `docs/api.md`. The SQLite schema counter is not the LUI
  format version of `lui_meta.schema_version`.

- **`CreateTriggers()` is idempotent** (#272, ADR-0077): on `LuiTriggerState.None` it creates the triggers, on `Stale` it replaces them, on `Current` it
  does nothing — it never throws because triggers exist. Before, every call dropped the three triggers and created them anew, also when they were current.
  The state is read and acted on in one guarded write transaction.

- **The linked `Sync()` is no longer one transaction** (#271, ADR-0077): until 0.3.0 it cleared LUI's table of the index and filled it again in chunks, all in one
  transaction — other writers of the file waited for the whole sync (26.7 s for a million rows), a cancelled sync changed nothing and a search saw the old state until the commit.
  Now it works in batches (see *Added*): other writers wait for one transaction at a time, a cancelled sync keeps its batches, and the index is partly old and partly new while it runs.

### Migration

**A break the compiler does not see — read it first: files of 0.3.0 are not read.** A catalog file that holds an index written by 0.3.0
(format 1) cannot be opened by 0.4.0: `LuiCatalog.Open`, `OpenReadOnly` and `OpenOrCreate` throw a `LuiFormatException` before any index is
used — and `DropIndex` is out of reach too, because the catalog does not open. Recreate the indexes once, before the first start of 0.4.0:

1. a file that holds only LUI (a search file next to the application's database): delete it — the indexes are created again by
   `catalog.Create(definition)` and filled from their source (`UpsertMany` or `Sync` for an embedded index, `Sync()` for a linked one);
2. a catalog in the application's own database: drop the tables of LUI from a migration of the application — `lui_meta`, and the
   tables `lui_<name>`, `lui_<name>_fts` (and, for a linked index, `lui_<name>_pending`) of every index; the triggers of a linked index on
   the application's table (`lui_<name>_ai`, `lui_<name>_au`, `lui_<name>_ad`) are dropped by the same migration. The application's own tables stay.

The typed key is a break in how a key is written: `LuiKey` is gone and the key type is the type argument of the definition (see *Removed* below). The
files of 0.3.0 are not read at all (see above): an index that 0.3.0 created with text keys (`WithKey(LuiKeyKind.Text)`) is created again, with
`LuiIndexDefinition<string>`, after the file is recreated.

**Removed (#268, [ADR-0073](docs/adr/0073-the-index-definition-and-the-typed-handles.md)) — the members that the definitions and the
typed handles replace.** There are no `[Obsolete]` bridges (ADR-0071): the compiler names every place. Where 0.3.0 had the left side, write the right side:

| removed in 0.4.0 | replacement |
|---|---|
| `ILuiIndex`, `ILuiEmbeddedIndex`, `ILuiLinkedIndex` — with their `Sync(IAsyncEnumerable<LuiEntry>)` | `LuiIndex<TKey>`, `LuiEmbeddedIndex<TKey>`, `LuiLinkedIndex<TKey>` (and the `<TKey, TPayload>` forms); the same synchronous overload `Sync(IAsyncEnumerable<LuiEntry<TKey>>, LuiSyncOptions?, CancellationToken)` on the handle — the API stays synchronous |
| the non-generic `LuiHit`, `LuiResult`, `LuiEntry`, `LuiQuery` | `LuiHit<TKey[, TPayload]>`, `LuiResult<TKey[, TPayload]>`, `LuiEntry<TKey[, TPayload]>`, `LuiQuery<TKey[, TPayload]>` |
| `LuiTypedIndex<T>`, `LuiTypedResult<T>`, `LuiTypedHit<T>`, `index.As<T>()`, `LuiResult.As<T>()` | declare `LuiIndexDefinition<TKey, T>` and use `catalog.Index(definition)` |
| `catalog.Create(name, …)`, `CreateLinked(name, …)`, `CreateLinked<TPayload>(name, …)`, `Index(name)`, `LinkedIndex(name)`, `LinkedIndex<T>(name, map)` | `catalog.Create(definition)`, `catalog.Index(definition)`; the maintenance by name (`Indexes()`, `Count(name)`, `Check(name)`, `Optimize(name)`, `Rebuild(name)`) needs no definition |
| the builders' `Create()` and `WithKey(LuiKeyKind)` | the definition (`LuiIndexDefinition<string>` for text keys) |
| `LuiKey`, `LuiKeyKind` | the type argument `TKey` of the definition (`long`, `int`, `string`, `Guid`) and `LuiKeyType` (the report of `Indexes()`); `LuiPayloadException.Key` is now the stored key as a `string` |
| `LuiCatalogOptions.PayloadSerializer`, the non-generic `ILuiPayloadSerializer`, `LuiPayloadSerializer.Json(context)` | `LuiCatalogOptions.Payloads = new LuiPayloadRegistry().Use(context)`, `ILuiPayloadSerializer<T>`, `LuiPayloadSerializer.Json<T>(context)`; an entry with a payload is a `LuiEntry<TKey, TPayload>` |
| `hit.GetPayload<T>()`, `TryGetPayload<T>(…)`, `HasPayload`, the typed `GetPayload()` / `TryGetPayload(…)` | `hit.Payload` |
| `AddLuiWarmup`, `LuiWarmupOptions` (hosting) | `catalog.Initialize()` and `AddLuiOutbox` |

The whole picture, before and after — a definition declared once, the registry of the catalog, a write, a read:

```text
// before (0.3.0)
using var catalog = LuiCatalog.OpenOrCreate("app.db", new LuiCatalogOptions { PayloadSerializer = LuiPayloadSerializer.Json(AppJson.Default) });
var recipes = catalog.Create("recipes", index => index.MultiWord());
recipes.Upsert(new LuiEntry(1, "Apfelkuchen") { Weight = 900, Payload = new Recipe("Kuchen", 90) });
var minutes = catalog.Index("recipes").Search("apfel").Hits[0].GetPayload<Recipe>()!.Minutes;
```

```csharp
// after (0.4.0)
public static readonly LuiIndexDefinition<long, Recipe> Recipes = new("recipes", index => index.MultiWord());

using var catalog = LuiCatalog.OpenOrCreate("app.db", new LuiCatalogOptions { Payloads = new LuiPayloadRegistry().Use(AppJson.Default) });
var recipes = catalog.Create(Recipes);
recipes.Upsert(new LuiEntry<long, Recipe>(1, "Apfelkuchen", new Recipe("Kuchen", 90)) { Weight = 900 });
var minutes = catalog.Index(Recipes).Search("apfel").Hits[0].Payload.Minutes;
```

**Row by row** (#263). Every removed member of the table above, with what to write instead. The code of the *before* halves is 0.3.0 and does not compile
against 0.4.0; the code of the *after* halves does. They share the definitions of the application:

```csharp
// the definitions of the examples below — declared once, the payload types named once
public static class SearchIndexes
{
    public static readonly LuiIndexDefinition<long> Tags = new("tags", index => index.SingleWord());
    public static readonly LuiIndexDefinition<long, Recipe> Recipes = new("recipes", index => index.MultiWord());
    public static readonly LuiIndexDefinition<string> Slugs = new("slugs", index => index.SingleWord());

    public static readonly LuiLinkedIndexDefinition<long, Chef> Chefs = new("chefs", index => index.SingleWord()
        .LinkTo(table: "chef", key: "id", text: "name")
        .WithPayload(["city"], row => new Chef(row.GetString("city"))));
}

[LuiPayloadName("recipe")]
public sealed record Recipe(string Category, int Minutes);

[LuiPayloadName("chef")]
public sealed record Chef(string City);
```

1. **`ILuiIndex`, `ILuiEmbeddedIndex`, `ILuiLinkedIndex` (with their `Sync(IAsyncEnumerable<LuiEntry>)`)** — the concrete handles. `Sync` stays synchronous: it blocks until the sync is done (there is no `SyncAsync`).

   ```text
   // before (0.3.0)
   void Reindex(ILuiEmbeddedIndex index, IAsyncEnumerable<LuiEntry> entries) => index.Sync(entries);
   ILuiIndex reader = catalog.Index("tags");
   ```

   ```csharp
   // after (0.4.0)
   void Reindex(LuiEmbeddedIndex<long> index, IAsyncEnumerable<LuiEntry<long>> entries) => index.Sync(entries);
   LuiIndex<long> reader = catalog.Index(SearchIndexes.Tags);   // where a method only reads
   ```

2. **The non-generic `LuiHit`, `LuiResult`, `LuiEntry`, `LuiQuery`** — the same names with the key type (and the payload type) as type arguments.

   ```text
   // before (0.3.0)
   index.Upsert(new LuiEntry(1, "Apfelkuchen") { Weight = 900 });
   LuiResult result = index.Search("apfel");
   foreach (LuiHit hit in result.Hits) Console.WriteLine($"{hit.Key}: {hit.Text}");   // hit.Key was a LuiKey
   LuiQuery query = index.Query("apfel").Take(5);
   ```

   ```csharp
   // after (0.4.0)
   var tags = catalog.Index(SearchIndexes.Tags);
   tags.Upsert(new LuiEntry<long>(1, "Apfelkuchen") { Weight = 900 });
   LuiResult<long> result = tags.Search("apfel");
   foreach (LuiHit<long> hit in result.Hits) Console.WriteLine($"{hit.Key}: {hit.Text}");   // hit.Key is a long
   LuiQuery<long> query = tags.Query("apfel").Take(5);
   ```

3. **`LuiTypedIndex<T>`, `LuiTypedResult<T>`, `LuiTypedHit<T>`, `index.As<T>()`, `LuiResult.As<T>()`** — a definition with a payload type, and the handle that `catalog.Index(definition)` gives for it.

   ```text
   // before (0.3.0)
   LuiTypedIndex<Recipe> view = catalog.Index("recipes").As<Recipe>();
   LuiTypedHit<Recipe> hit = view.Search("apfel").Hits[0];
   var minutes = hit.GetPayload()!.Minutes;
   ```

   ```csharp
   // after (0.4.0)
   LuiHit<long, Recipe> hit = catalog.Index(SearchIndexes.Recipes).Search("apfel").Hits[0];
   var minutes = hit.Payload.Minutes;
   ```

4. **`hit.GetPayload<T>()`, `TryGetPayload<T>(…)`, `HasPayload`, the typed `GetPayload()` / `TryGetPayload(…)`** — `hit.Payload`, a plain value that was loaded with the query. A payload that cannot be read fails the
   query with a `LuiPayloadException`; `CheckPayloads()` lists such entries. A hit of an index without a payload type has no payload, and `HasPayload` has no counterpart.

   ```text
   // before (0.3.0)
   var recipe = hit.GetPayload<Recipe>();
   if (hit.TryGetPayload<Recipe>(out var found)) Console.WriteLine(found.Minutes);
   if (hit.HasPayload) Console.WriteLine("has one");
   ```

   ```csharp
   // after (0.4.0)
   var recipe = catalog.Index(SearchIndexes.Recipes).Search("apfel").Hits[0].Payload;
   Console.WriteLine(recipe.Minutes);
   var check = catalog.Index(SearchIndexes.Recipes).CheckPayloads();   // maintenance: the entries whose payload cannot be read
   ```

5. **`catalog.Create(name, …)`, `CreateLinked(name, …)`, `CreateLinked<TPayload>(name, …)`, `Index(name)`, `LinkedIndex(name)`, `LinkedIndex<T>(name, map)`** — `catalog.Create(definition)` and `catalog.Index(definition)`, one name for both sources.
   The map of a linked payload is part of the definition and is never passed when an index is opened. The maintenance by name (`Indexes()`, `Count(name)`, `Check(name)`, `Optimize(name)`, `Rebuild(name)`) needs no definition at all.

   ```text
   // before (0.3.0)
   var chefs = catalog.CreateLinked("chefs", index => index.SingleWord().LinkTo("chef", "id", "name")
       .WithPayload(["city"], row => new Chef(row.GetString("city"))));
   var opened = catalog.LinkedIndex<Chef>("chefs", row => new Chef(row.GetString("city")));
   var count = catalog.Index("recipes").Count();
   ```

   ```csharp
   // after (0.4.0)
   var chefs = catalog.Create(SearchIndexes.Chefs);                 // at the start of the application
   var opened = catalog.Index(SearchIndexes.Chefs);                 // everywhere else — a lookup
   var count = catalog.Count("recipes");                            // by name, no definition
   ```

6. **The builders' `Create()` and `WithKey(LuiKeyKind)`** — the key type is the type argument of the definition; the builder describes and the catalog creates.

   ```text
   // before (0.3.0)
   var slugs = catalog.Create("slugs", index => index.SingleWord().WithKey(LuiKeyKind.Text));
   slugs.Upsert("apfelkuchen", "Apfelkuchen");
   ```

   ```csharp
   // after (0.4.0)
   var slugs = catalog.Create(SearchIndexes.Slugs);                 // LuiIndexDefinition<string>
   slugs.Upsert("apfelkuchen", "Apfelkuchen");
   ```

7. **`LuiKey`, `LuiKeyKind`** — the key is the `TKey` of the definition, stored exactly (`long`, `int`, `string`, `Guid`), and `LuiKeyType` names it in the report of `Indexes()`. There is no implicit conversion and no `Number` / `Text`.

   ```text
   // before (0.3.0)
   LuiKey key = 42;
   long number = hit.Key.ToInt64();       // threw for a text key
   LuiKeyKind kind = index.KeyKind;
   ```

   ```csharp
   // after (0.4.0)
   long key = catalog.Index(SearchIndexes.Tags).Search("apfel").Hits[0].Key;                 // already a long
   LuiKeyType keyType = catalog.Indexes().Single(info => info.Name == "tags").KeyType;       // LuiKeyType.Long
   ```

8. **`LuiCatalogOptions.PayloadSerializer`, the non-generic `ILuiPayloadSerializer`, `LuiPayloadSerializer.Json(context)`** — the registry of the catalog and one serializer per payload type. A serializer of your own implements
   `ILuiPayloadSerializer<TPayload>` and **changes its `Format` when its wire format changes**. The example is the migration of the options (the one in *Changed* above shows the JSON case):

   ```text
   // before (0.3.0)
   new LuiCatalogOptions { PayloadSerializer = new MessagePackSerializer() }     // one serializer for every payload of the catalog
   ```

   ```csharp
   // after (0.4.0)
   var options = new LuiCatalogOptions
   {
       Payloads = new LuiPayloadRegistry()
           .Use(LuiPayloadSerializer.Json<Recipe>(AppJson.Default))      // strict JSON, the format "json-strict-v1"
           .Use<Badge>(new BadgeSerializer()),                             // any other format, for exactly this (embedded) type
   };

   // the serializer of one type
   public sealed class BadgeSerializer : ILuiPayloadSerializer<Badge>
   {
       public string Format => "badge-text-v1";

       public byte[] Serialize(Badge payload) => System.Text.Encoding.UTF8.GetBytes(payload.Colour);

       public Badge Deserialize(ReadOnlySpan<byte> bytes) => new(System.Text.Encoding.UTF8.GetString(bytes));
   }

   [LuiPayloadName("badge")]
   public sealed record Badge(string Colour);   // the payload of an embedded index of the application

   [System.Text.Json.Serialization.JsonSerializable(typeof(Recipe))]
   public sealed partial class AppJson : System.Text.Json.Serialization.JsonSerializerContext;
   ```

9. **`AddLuiWarmup`, `LuiWarmupOptions` (hosting)** — `catalog.Initialize()` in the application's own background service, and `AddLuiOutbox` for the loop of the outbox (the host pattern is in the README).

   ```text
   // before (0.3.0)
   builder.Services.AddLuiWarmup(options =>
   {
       options.TypoDictionaryIndexes.Add("recipes");
       options.OutboxInterval = TimeSpan.FromSeconds(10);
   });
   ```

   ```csharp
   // after (0.4.0)
   builder.Services.AddLuiOutbox(TimeSpan.FromSeconds(10));              // the one background loop
   builder.Services.AddHostedService<SearchInitializer>();               // the application's own start: repeats catalog.Initialize() until Ready
   // … after Build(): catalog.Create(SearchIndexes.Recipes, SearchIndexes.Chefs);
   // a start that needs only some indexes: catalog.Initialize(new LuiInitializeOptions { Indexes = [SearchIndexes.Recipes] });
   ```

**The start of an application** (#266): replace the sequence you wrote yourself — `CreateTriggers()`, `if (NeedsInitialSync) Sync()`, `ApplyPending()`, `WarmUpTypoDictionary()` of every index, or `AddLuiWarmup()` of the host —
with one call after `Create`: `catalog.Initialize();` (in the background in a container: see the host pattern in the README). A host that applied the outbox on an interval with `AddLuiWarmup()` adds
`AddLuiOutbox(TimeSpan.FromSeconds(10))` for the loop. `AddLuiWarmup` and `LuiWarmupOptions` are removed (#268). A readiness check reads `catalog.Indexes()` — `NeedsInitialization == None` for every index —
instead of asking each index.

**Changed, not removed (#269):** `WithPayload<TPayload>(columns, map)` returns `LuiLinkedIndexBuilder<TPayload>` — a linked definition with a payload is a
`LuiLinkedIndexDefinition<TKey, TPayload>`, and the map is part of the definition (no call takes a map when an index is opened). **The equality of a hit with
a payload includes the payload:** two `LuiHit<TKey, TPayload>` are equal when their values and their payloads are equal by the payload's own equality (a hit of 0.3.0
compared the stored bytes).

A definition that is not valid is a `LuiConfigurationException` that names the definition (its cause is the `ArgumentException` the old call threw); a handle of an index
that was dropped or created again with another definition throws `LuiIndexNotFoundException` / `LuiDefinitionMismatchException` instead of reporting a problem in `Check()`.

A changed definition is still not migrated: `DropIndex(name)`, `Create(definition)`, fill it again — or a new name next to the
old index (`docs/api.md`, "Changing a definition").

**The payload of a hit** (#262): on a handle with a payload type, read `hit.Payload` where you read `hit.GetPayload()` of the typed view, or
`hit.GetPayload<T>()` of an untyped hit, and declare the index with `LuiIndexDefinition<long, T>`. A payload that cannot be read now fails the
whole query with a `LuiPayloadException` instead of throwing where the hit is read — find the entries with `CheckPayloads()` and write them
again. A hit of an index without a payload type has no payload; `HasPayload` has no counterpart. A map of a linked index that throws is wrapped
in a `LuiPayloadException` on a typed handle (the inner exception is the one the map threw).

A handle that was taken before the index was dropped and created again (by your code or another process) used to work on the new
index; it throws now, and the open call gives a new handle. Take the handle from `catalog.Index(definition)` where you use it — it is
a lookup now — instead of holding it across a recreate.

**`CreateTriggers()` and the state of a linked index** (#272): a call on triggers that are current no longer rewrites them — the triggers an application
installed itself with its own white space stay as they are — and no code needs to guard the call with `Triggers()` any more. A start that wants a
working linked index reads the state instead of remembering an event: `index.CreateTriggers(); if (index.NeedsInitialSync) index.Sync();`. **The triggers come first**: a
row that the application writes between the two calls then lands in the outbox (`ApplyPending()` or the sync takes it), whereas a sync that came first would miss it —
and the flag, already `false`, would never ask for another one.
The new column of `lui_meta` belongs to LUI format 2, which no release has had: a file that an early build of 0.4.0 wrote without it is refused when the catalog is
opened, with a `LuiFormatException` that names the column — recreate its indexes like the files of 0.3.0. A catalog of 0.3.0 that holds no index opens as before; its first
`Create` adds the column.

**The linked `Sync()` in batches** (#271): the sync is **no longer one transaction**, and what relied on that changes. (1) A search during a sync no longer sees the old state until
the commit and then the new one: it sees the old state with the batches that are committed — partly old, partly new. Do not read a linked index for a decision that needs a
consistent state while `Sync()` runs; `NeedsInitialSync` tells whether the first complete sync is done. (2) A cancelled or failing `Sync()` no longer changes nothing: the batches it committed stay,
the entries of rows that are gone stay until a complete sync, and `NeedsInitialSync` is as it was — run `Sync()` again; it is always correct. (3) **A second `Sync()` of the same index, in this
process or another, throws `LuiSyncInProgressException`** while the first one runs: catch it where you start a sync from more than one place (a startup job and an admin endpoint), and
try again — or leave it, the other sync is doing the work. A lease that its process did not release (a crash) expires after 60 seconds. (4) Other writers of the file wait for **one
transaction of the sync at a time** (`LuiLinkedSyncReport.LongestLock`), not for the whole sync — but SQLite has no queue, and **a writer can starve beside a very large sync**: give the
application's writes a generous busy timeout (30 seconds), retry on `SQLITE_BUSY`, begin them with `BEGIN IMMEDIATE`, and run the first sync before the application accepts writes. (5) **Create the triggers before the first
sync**: a row the application deletes in a part of the table the sync has done is noted by the triggers' outbox (`ApplyPending()`) — without triggers the next `Sync()` removes it.
(6) `LuiLinkedSyncReport.Batches`, `Removed` and `LongestLock` are new; `LuiSyncOptions.BatchSize` and `Progress` now apply to a linked index (the progress tells `Read`, `Batches`,
`Removed`, and `Merged` at the very end; there is no `Added`, `Changed` or `Unchanged` — a linked sync does not compare). The columns `sync_generation`, `sync_lease_owner` and
`sync_lease_expires` of `lui_meta` and the column `gen` of LUI's table of a linked index belong to LUI format 2: a file that an early build of 0.4.0 wrote without them is refused when
the catalog is opened with a `LuiFormatException` that names the column — recreate its indexes like the files of 0.3.0; a catalog of 0.3.0 that holds no index opens as before and its
first `Create` adds the columns.

## [0.3.0] — 2026-11-19

The round of **0.3.0**: the catalogue takes a **path** and owns its connections, there are **three ways** to open it, the read
path is read-only, and the findings of the audit are in. **The public API breaks in named places** — the freeze of
[ADR-0026](docs/adr/0026-the-public-api-from-0-1-0-on-grows-only-additively.md) is lifted for this version and holds again
from it ([ADR-0069](docs/adr/0069-the-freeze-of-0-1-0-is-lifted-for-0-3-0.md)); the migration note comes first.

### Migration from 0.2.x

**Two breaks the compiler does not see — read them first.**

1. **`Open` no longer creates or sets up anything.** It opens a catalogue that is there, and a file that is missing or has no
   `lui_meta` is a `LuiCatalogNotFoundException` that names `OpenOrCreate`. An application that called `Open` on a new file
   compiles — and fails at its first start on a new machine. Call `OpenOrCreate`:

   ```csharp
   // before (0.2.x): created the file, switched it to WAL, created lui_meta
   var catalog = LuiCatalog.Open("Data Source=app.db");

   // after (0.3.0)
   var catalog = LuiCatalog.OpenOrCreate("app.db");
   ```

   **The argument is a path now.** A connection string still compiles — the parameter is a `string` — and is taken as a file
   name: `OpenOrCreate("Data Source=app.db")` creates a file that is called exactly that. Change the argument, not only the
   method.

2. **Read-only is the method `OpenReadOnly`.** There is no connection string left to say `Mode=ReadOnly`. A write on such a
   catalogue is a `LuiReadOnlyException` whose message names the reason:

   ```csharp
   // before (0.2.x)
   var catalog = LuiCatalog.Open("Data Source=app.db;Mode=ReadOnly");

   // after (0.3.0)
   var catalog = LuiCatalog.OpenReadOnly("app.db");
   ```

**Every moved member**, with the old and the new form:

| before (0.2.x) | after (0.3.0) |
|---|---|
| `LuiCatalog.Open(string connectionString, LuiCatalogOptions? options = null)` | `LuiCatalog.Open(string path, …)`, and the new `OpenOrCreate(string path, …)` and `OpenReadOnly(string path, …)` |
| `LuiCatalog.ConnectionString` | `LuiCatalog.Path` — the full path of the file |
| `new LuiCatalogOptions { BusyTimeout = TimeSpan.FromSeconds(2) }` | `new LuiCatalogOptions { Pragmas = new LuiPragmas { BusyTimeout = TimeSpan.FromSeconds(2) } }` — one second to ten minutes |
| `new LuiCatalogOptions { CacheSizeMegabytes = 64 }` | `new LuiCatalogOptions { Pragmas = new LuiPragmas { CacheSizeMegabytes = 64 } }` — 1 to 1024, per connection |
| `LuiCatalogOptions.MemoryMapMegabytes` | **gone** — measured: no gain |
| `LuiCatalogOptions.WriteAheadLog` | **gone** — the journal mode is not a setting: LUI sets WAL once, in a file it creates itself |
| `services.AddLui("Data Source=app.db", options)` and `services.AddLui(sp => connectionString, sp => options)` | `services.AddLui(_ => LuiCatalog.OpenOrCreate("app.db", options))` — one `AddLui`, which takes a factory |

**New:** `LuiPragmas` (`BusyTimeout`, `Synchronous`, `CacheSizeMegabytes`), `LuiSynchronous` (`Normal`, `Full`) and
`LuiCatalogNotFoundException` (with `Path`). `LuiReadOnlyException` stays and means less: SQLite refused a write, and the
message says why.

**Not supported any more, on purpose:** an encrypted database (`Password`), a VFS of your own, a URI file name and `:memory:` —
the path is a file path, and LUI builds every connection itself (pooling on, a private cache). An application that needs one of
them cannot upgrade to 0.3.0.

### Changed

- **The catalogue owns the connection: a path, and the settings are typed** (#169,
  [ADR-0066](docs/adr/0066-the-catalogue-owns-the-connection.md)): the entry points take the **path** of the file,
  and LUI builds every connection itself — pooling on, a private cache, the mode of the method that opened it. The
  application never hands LUI a connection string any more.

  | before | after |
  |---|---|
  | `LuiCatalog.Open(connectionString, options?)` | `LuiCatalog.Open(path, options?)` |
  | `LuiCatalog.ConnectionString` | `LuiCatalog.Path` — the full path of the file |
  | `LuiCatalogOptions.BusyTimeout` | `LuiCatalogOptions.Pragmas.BusyTimeout` |
  | `LuiCatalogOptions.CacheSizeMegabytes` | `LuiCatalogOptions.Pragmas.CacheSizeMegabytes` |
  | `services.AddLui(connectionString, options?)` | `services.AddLui(_ => LuiCatalog.OpenOrCreate(path))` |
  | `services.AddLui(sp => sp.GetRequiredService<IConfiguration>().GetConnectionString("app")!, options?)` | `services.AddLui(sp => LuiCatalog.OpenOrCreate(sp.GetRequiredService<IConfiguration>().GetValue<string>("App:Path")!))` |

  A path is a **file path**: an empty path, `:memory:` and a URI (`file:…`) are refused with an `ArgumentException`.

- **The values of the connections are checked when the catalogue is opened** — not when they are set. A value out of
  range is an `ArgumentOutOfRangeException`, **before** a connection is opened: a file that is not written is not created
  either. The busy timeout is **one second to ten minutes** (below a second, Microsoft.Data.Sqlite retries a busy
  command until a second has passed anyway, [ADR-0046](docs/adr/0046-the-busy-timeout-is-the-wait-for-a-lock.md)).

- **The journal mode is set once, and only in a file LUI creates.** `OpenOrCreate` puts a file it creates itself into
  WAL; a file that is there — the database of an application, a catalogue that is already there, even an empty file —
  keeps the mode it has. `Open` and `OpenReadOnly` never set it. The mode is not a setting any more, and nothing
  overrides it.

- **Three ways to open a catalogue** (#171, [ADR-0068](docs/adr/0068-three-ways-to-open-a-catalogue.md)) — **the
  first behaviour change comes first: `Open` no longer creates anything.**

  | | the file is missing | the file is a database without `lui_meta` | the file is a catalogue |
  |---|---|---|---|
  | `Open` | `LuiCatalogNotFoundException` | `LuiCatalogNotFoundException` | opened — **nothing is written** |
  | `OpenOrCreate` | created and set up (WAL, `lui_meta`) | `lui_meta` is added; the journal mode stays | opened |
  | `OpenReadOnly` | `LuiCatalogNotFoundException` | `LuiCatalogNotFoundException` | opened, read only |

  An application that called `Open` on a new file **compiles and fails at its first start**: call `OpenOrCreate`. A file
  that is no catalogue — an application's database without `lui_meta`, or a file that is no SQLite database — is no longer
  turned into one by `Open`.

- **The read path opens a read-only connection** (#170, [ADR-0067](docs/adr/0067-the-read-path-opens-a-read-only-connection.md)):
  every query, every `Count` and every check of the file runs on a connection with `Mode=ReadOnly`, **whichever way the
  catalogue was opened** — SQLite refuses a write, not a convention. The statements of a query are prepared. Behaviour you
  may notice: a catalogue opened with `Open` or `OpenOrCreate` now has **two pools** (the writer's and the read path's), and
  a catalogue in write-ahead logging in a directory that may not be written is refused when it is opened, with a
  `LuiReadOnlyException` that names the directory (a read-only connection needs the `-wal` and `-shm` files even to read).
  A catalogue in write-ahead logging that was **only read** leaves its `-wal` (empty) and `-shm` next to the file when it is
  closed — a read-only connection cannot remove them; a catalogue that was written is checkpointed and clean, as before.
  Measured on the same corpus, the query is no slower and allocates no more.

- **The catalogue holds no connection** (#227, [ADR-0070](docs/adr/0070-the-catalogue-holds-no-connection.md)): a write takes a
  connection from the pool of the provider and gives it back (`Sync` keeps one for its run), instead of the long-lived writer
  connection of ADR-0009. Behaviour you may notice: a **single** `Upsert`, `UpdateWeight` or `Remove` is slower — measured, the
  median of an `Upsert` goes from 0,03 ms to 0,09 ms, p95 from 0,12 ms to 0,21 ms, far inside the budget of p95 ≤ 1 ms — while
  a batch (`UpsertMany`) and `Sync` take as long as before. Nothing in the API changes.

- **The prefix path reads only the rowid of its candidates** (#173, R3 of the audit): the statement of the prefix path of an
  `Embedded` index (one or two characters) no longer reads the text of up to 500 candidates; the ranking there is the weight
  alone, and the text of a hit — and its word start — comes from the statement that reads the hits anyway. The answer is the
  same (a test holds the hits of fifteen prefixes against the output of the code before). Measured on the same corpus and
  machine (200,000 entries, 4 cores, 2026-11-19): one and two characters p50 0,46 / 0,52 ms → 0,23 / 0,23 ms, the allocation
  of a query that spends its budget of candidates p50 40 KB → 15 KB, all queries p50 24 KB → 15 KB. The search index (three
  characters and more) is unchanged — measured alone and mixed in, base and branch alternating, its median (three characters
  0,6–0,7 ms, five to eight 0,3–0,4 ms) does not move beyond the noise. A `Linked` index reads
  the text as before: it checks it against the table.

- **The word start is made when the ranking needs it** (#174, R4 of the audit): the search form of each of up to 500 candidates
  was made for a word start that only the ranking and the typo correction use — every ranking but `WeightOnly` (it sorts by the
  word start, or it measures the similarity from it) and a typo correction that asks whether any candidate has one. With
  `WeightOnly` and no typo tolerance the hits make it instead, for the twenty that are left, from the one search form they make
  anyway for their similarity (the prefix path made two for each hit before). The answer is the same. Measured (200,000 entries,
  4 cores, 2026-11-19, base and branch alternating, two rounds): with `Rank = WeightOnly` and no typo tolerance the median of
  three and four characters goes from 0,61–0,66 to 0,49–0,52 ms; with every other ranking, and with the typo tolerance on,
  nothing changes. A `Linked` index makes it as before: it makes the search form to check the text against the table.

- **A refused write is a `LuiReadOnlyException` that says why.** SQLite refuses (`SQLITE_READONLY`), LUI translates, and the
  message names the reason: the catalogue was opened with `OpenReadOnly` (with the operation, the index, and how to write),
  or the file or its directory may not be written. The error of SQLite is the inner exception. A write in the transaction
  of the application on a catalogue opened with `OpenReadOnly` is refused the same way. **A write that has nothing to
  write is no longer refused:** `Create` of an index that exists with the same definition, `ApplyPending` and `DropTriggers`
  with nothing to do now return on a catalogue opened with `OpenReadOnly` — SQLite refuses a write, not a call.

- **The benchmark of the correction measures the correction** (#179, D7/R2 of the audit): the fixture of the benchmarks built its
  indexes without `.TypoTolerance()` — the distance was `None`, there was no dictionary, a query with the correction on skipped
  it and found nothing (`Hits = 0` in all four lines of the report). The lines measured the path without the correction, and
  the price of the typo tolerance was measured nowhere. The fixture has the tolerance now; the run **stops** if a case with the
  correction on ranks no candidate, and a test holds the committed reports to the same rule. The four corrected queries find
  72–402 candidates and cost 266–1,315 μs with 24–43 KB (the lines of before: 58–330 μs, 5.5 KB, uncorrected). **All five
  reports are measured again on one machine** (a test requires it): the container of this round, 4 cores, .NET 10.0.14 —
  not the machine of the earlier reports. The new reports differ from the old in three things at once — the machine, the code
  of the round (#173, #174, #170) and the fixture — so no line is a comparison with the line of before. The tolerance of the
  fixture is not the cause of the higher allocation of the write benchmarks (436 B → 2.7 KB, 820 B → 4 KB): measured with and
  without it in one run, the allocation is the same (2.73 / 3.96 KB); where it comes from in the code of the round is not
  examined here. The guard is narrow: the harness stops a case that corrects and ranks no candidate, and the Hits of the
  lines of `SettingsBenchmarks` with the correction on (prefix inputs that hit without it) do not prove that the correction ran.

- **The write benchmark runs on a local disk, and every report names its disk** (#178, R1 of the audit): the 2.04 ms of the
  write benchmark against the ≤ 1 ms of the budget were an artifact of the file system — measured per entry (p95), the same
  write took 1.85 ms on the network drive of the audit's workplace and 0.225 ms on a local disk (those numbers are of the
  audit, not of a report of this repository). Every report now carries a `[Disk]` line (the file system
  of the directory of the databases, `local` or `network`, and the directory), and a test fails on a report that was measured
  on a network disk. `tools/benchmarks.sh` puts `TMPDIR` on a local disk and, if the repository is on a network file system,
  copies the **whole** tree there first (with `tar`, without `bin/`, `obj/` and `.git`; a part of the tree is a build that
  breaks), and a failed run keeps its files instead of throwing an hour of measurements away. New reports (ext4, local,
  2026-11-19, the container of the round — not the machine of the record): `Upsert` 0.13–0.31 ms, `UpdateWeight` 0.33 ms,
  the mean of one write in a transaction of its own.

- **The column "Error" of the benchmark tables is called "CI 99.9 %"** (#180, D6/D8 of the audit): it is the half width of the
  99.9 % confidence interval of the mean (BenchmarkDotNet's own legend), not a spread and not a percentile — the old name
  invited a misreading. The report writer renames it, the committed reports and the tables of the README carry the new name, and
  a test fails on a table of benchmarks with a column "Error". The audit (#168) found two runs of the same class on the same class of machine that differed
  by 1.55–1.66× in the latency with the allocation equal to the byte, so a latency line is quoted with its run (date, number
  of measurements, machine, journal mode and disk — all in the report since #124 and #178); `docs/benchmarks.md` says so.
  The name is written with a dot (`99.9`), as the English text of the repository writes numbers.

- **The lane of the schedule leaves its numbers behind** (#177, D3/R5 of the audit): the lane wrote its `[perf]` lines only
  into the step summary of the run, which is gone after the run — the last record in the repository was of 2026-11-12.
  `tools/perf-record.sh` now makes a file of them with the date, the iteration and the disk of the run, and a job of its own
  (`record`, the only one with the token to write; it runs no code of the repository) publishes it as
  `docs/benchmarks-latest.md` on the branch `perf/latest` — not on `main`, `dev` or the branch of a release, so a person looks
  at it before it goes anywhere. A run without a `[perf]` line writes no record. Where the file lives is a decision of the
  owner that can change in one line (the branch, or a pull request); this is the narrowest one.

- **The limit of the dictionary of two errors is 260 MB** (#175, decision of the owner, 2026-11-14): it was 240 MB — exactly what
  was measured, 100 % of the limit, no reserve. The limit moves to 260 MB (+ 8.3 %) in the file of the budgets, the README and
  `docs/benchmarks.md`; the measured 240 MB stays in `docs/typo-dictionary.md` as an observation. A test holds the number in
  the file and the tables against it (#181). Superseded by #242 (below): the limit is 420 MB.

- **The dictionary of two errors is measured against its limit — and the numbers of the record were wrong** (#242): no test held
  a size against the limit of 240, then 260 MB; now one does (`BudgetPerformance`, on every run of the lane, and a test that holds
  every budget of the file to a measurement). It measured **388 MB**, and the dictionary of one error **194 MB** — not the
  240 MB and 138 MB of the record of 2026-11-12, which could not be reproduced: the code of `0.1.1`, `0.2.0` and this version
  gives the same sizes, on the container and on a hosted runner. The limit of the dictionary of two errors is now **420 MB**
  (+ 8 % over the measurement, decision of the owner), the record and the documentation of the public API carry 194 and
  388 MB (times: 4.0–5.2 s and 10.7–12.2 s, the container of the round). The limit of one error stays at 200 MB — it is met
  with 194 MB, **a reserve of 3 %**.

- **A catalogue is one file** (#183): `docs/api.md` and the README say that `Embedded` and `Linked` indexes live side by side in
  one catalogue — mixing them is defined — with the tables of the application beside the tables of LUI, that what separates
  them is **who owns the content table**, and that the file of the application becomes a catalogue with `OpenOrCreate` (write-ahead
  logging only if `OpenOrCreate` creates the file itself, otherwise the mode of the file stays — empty or not; LUI never
  switches it again). A test per document
  holds the sentences; integration tests hold the behaviour in both orders (LUI first, the application first) and that a later
  `Open` writes nothing. The behaviour itself is the one of #169 to #172 — nothing in the library changed for this issue.

- **A write no longer applies the pragmas of its connection again** (#237): since the catalogue holds no connection (ADR-0070) every write
  takes one from the pool of the provider, and every one of them ran the pragma statement again — a command and two
  statements, about a kilobyte per write: `UpdateWeight` allocated 2,430 B and `Upsert` 3,693 B (0.2.0: 422 B and 869 B). The
  pragmas stay with the physical connection, so a connection that comes out of the pool is not given them again (a
  connection of another catalogue with other pragmas still is). Now: 1,494 B and 2,733 B. **A kilobyte per write remains
  compared with 0.2.0** — not the checkout of the connection (about 170 B) but the write path, which makes its statement objects
  again on every write; that is not changed here (#248). The settings do not change; tests read them back from the connections of the
  pool, also for two catalogues of one file with other pragmas.

- **The README carries the measurements of the round** (2026-11-19): the table of the budgets names the lane of 2026-11-19 (a hosted
  runner, not the machine of the budgets): query p50 0.87 ms, p95 ≤ 1.7 ms (1–4 characters) and ≤ 4.5 ms (5–8), with a
  correction 8.4 ms, 20 / 44 KB per query, 67.0 s for the 1.9 million entries of the word list, 243 MB for a million titles. It no
  longer says that every target is asserted in its scenario: the three-million scenario is not reached yet (#176).

### Added

- **`LuiPragmas`** — the settings of the connections of a catalogue: `BusyTimeout` (5 s), `Synchronous` (`Normal` or
  `Full`) and `CacheSizeMegabytes` (1 to 1024, **per connection**; without a value SQLite's own 2 MB).
  **`LuiSynchronous`** — the two values of `synchronous` that make sense: `Off` would put the file at risk on a power
  loss, `Extra` costs without a gain in the write-ahead log.
- **`LuiCatalog.OpenOrCreate(path, options?)`** and **`LuiCatalog.OpenReadOnly(path, options?)`** — the ways to open a
  catalogue that a path makes possible.
- **`LuiCatalogNotFoundException`** (with `Path`) — there is no catalogue at the path of `Open` or `OpenReadOnly`: the file is
  missing, it is no SQLite database, or it has no `lui_meta`.

### Removed

- **`LuiCatalogOptions.MemoryMapMegabytes`** — measured: no gain (0,490 → 0,474 ms on a local disk, 3,440 → 3,305 ms on
  a network mount, and 4 µs per opened connection).
- **`LuiCatalogOptions.WriteAheadLog`** — the journal mode is a property of the file, and LUI sets it once.
- **The two `AddLui` overloads with a connection string** — replaced by
  `AddLui(this IServiceCollection services, Func<IServiceProvider, LuiCatalog> open)`. The container owns the catalogue
  and disposes it; the way it is opened is the caller's.

## [0.2.0] — 2026-11-15

The release of **0.2.0**: the round of the measured work — six pull requests, and every one of them ends in a number, with
the machine beside it in the record. The public API does not move — the freeze of
[ADR-0026](docs/adr/0026-the-public-api-from-0-1-0-on-grows-only-additively.md) holds, and nothing in this release
needs a migration note.

### Added

- **The probe of the measured window** (#134): the unit lane can be dispatched with the probe armed, and the probe
  names the iteration of a dirty window that allocated and the amount — the run of 43228720565 said only that
  1912 bytes had been allocated inside the window of `The_measure_allocates_nothing`.
  `tools/allocation-probe.sh` dispatches the runs, collects their reports and says how many runs there were.
- **The run under load** (#154): `tools/load-run.sh` runs the four lanes of the suite at once, with the measurement
  layer beside them, keeps the whole output and the trx of every lane, and names the test that failed — the name of the
  failure of that day was lost with the filtered output of the run. The hunt named it:
  `LuiWarmupTests.The_host_waits_for_a_round_that_runs_when_it_is_disposed`, in 4 of the 30 runs.
- **The contract with SymSpell is measured** (#44, [ADR-0064](docs/adr/0064-the-dependency-on-symspell-stays.md)):
  the dependency of the core on `symspell` **stays** — the owner decided it on 2026-11-14 — and the contract between
  LUI and the package is pinned: the beginnings of three to ten letters, the count of a word (its weight plus one), the
  count threshold of one, the order of the corrections, and the head of ten letters. Over the whole word list: 685,739
  words, 138 MB, and a fingerprint of the corrections that an own implementation would have to reproduce.

### Changed

- **The first load keeps its path, and its budget is three minutes again** (#32,
  [ADR-0065](docs/adr/0065-the-first-load-keeps-its-path-and-its-budget-is-three-minutes.md)): the lever of the issue — a
  longer write-ahead log while the first load runs — was measured on two machines and **rejected** (no gain, and a log of
  424 MB instead of 229 MB); the two other levers of the issue are **moot**, because the target holds again. The build of
  the whole corpus of the repository (1,908,798 entries) by `Sync`, in batches of 1,000,000, takes **120.4 s** on the
  machine of the record and **165.1–172.9 s** on the machine of the report, so the budget `build-3m` goes **back to
  3 minutes** (ADR-0020). The public API does not move.

### Fixed

- **The warm-up of the host waits for the round itself** (#185): the host that stops the service waits for the **task**
  of the round, and not for the flag of the service — the flag is cleared a moment before the round itself is over. The
  service also counts the rounds that have begun: a claim that stays true, where the claim of a round that *runs* holds
  only while the round runs. The test of the hunt of issue #154 waited for that momentary claim, and a loaded machine
  delayed the poll of the test by more than the life of the round (1841 ms against 1.16 s) — the round began and ended
  between two polls, and the claim was never seen. The public API does not move.

## [0.1.1] — 2026-11-13

The release of **0.1.1**: the guards of the repository and the dead paths of the records. The public API does not move —
the freeze of [ADR-0026](docs/adr/0026-the-public-api-from-0-1-0-on-grows-only-additively.md) holds, and nothing in this
release needs a migration note.

### Added

- **The guards of the round** — four of them, and each of them comes with a mutation that proves it bites:
  - the paths of the affected files of a record name files that exist (#137);
  - the index of the records names the records that exist, and every record has a row (#129);
  - the API page names only the members that the types have (#130);
  - the C# blocks of the tutorial are compiled, run, and compared with the pages (#128).

### Fixed

- **The dead paths of the records**: six paths in ADR-0032, ADR-0041 and ADR-0056 named files that had moved with the
  measurements of the repository (#137).
- **The index of the records**: two rows carried a topic that the table of the index does not name (#129).
- **The API page**: it wrote `TypoTolerance` on a type that has `TypoDistance` — the guard of the types did not see it,
  because it compared types and not members (#130).
- **The tutorial**: the typed view of the payload declared `chip` again, the name that the block above had already
  declared — a reader who pasted the two blocks into one scope got CS0128 (#128).

## [0.1.0] — 2026-11-13

The release of **0.1.0**. The public API freezes with it
([ADR-0026](docs/adr/0026-the-public-api-from-0-1-0-on-grows-only-additively.md)): from this version on it grows only
additively, and a breaking change needs a new minor version, a migration note here and an ADR. The changes below stand
between `0.1.0-alpha` and `0.1.0` — three of them break the API of the alpha, and each says what to write instead.

### Added

- **The chapter that says why the tests are built the way they are**
  (the testing strategy, `docs/testing-strategy.md`, #81; since #452 a part of [`docs/testing.md`](docs/testing.md)). The layers, the techniques and their reason — real SQLite and no
  mocks, a file and not `:memory:`, the names as sentences, the three kinds of oracle, a measurement that is not a test,
  the guards that read the documentation, the mutation check — what is deliberately not done, and what a new test brings
  with it. The drift of the prose is gone: the durations of the map are orders of magnitude now, and the soak of the
  concurrency tests says six readers over four thousand entries, as the code does. **No change to the public API.**
- **The surface of 0.1.0, written against the review of 2026-11-04**
  ([ADR-0063](docs/adr/0063-the-surface-of-0-1-0-is-the-review-of-2026-11-04-applied.md), #144). Every point of the
  independent review of 2026-11-04 — the ones that were decided and the ones that were declined — and the type or the
  member that carries it today; the two changes that came after the review; and the points that later decisions took
  away, with the record that took them. The member-by-member list stays where it was: in
  [`docs/api.md`](docs/api.md). **No change to the public API.**

### Changed

- **The creation names the route**
  ([ADR-0062](docs/adr/0062-the-creation-names-the-route-create-and-createlinked.md), #145). `LuiCatalog.Create`
  creates an **embedded** index, `LuiCatalog.CreateLinked` a **linked** one — the route is named in the call, as it is on
  the side of opening (`Index` / `LinkedIndex`). **A breaking change** — and still free: the freeze of
  [ADR-0026](docs/adr/0026-the-public-api-from-0-1-0-on-grows-only-additively.md) begins with the tag `v0.1.0`, and
  there is no such tag yet.
  - **Migration**: `catalog.Create(name, index => index.…LinkTo(…))` → `catalog.CreateLinked(name, index => index.…LinkTo(…))`.
    An embedded index is created with `Create` as before — the compiler does not choose the route any more.
- **The typo distance is an enumeration, and it belongs to the index**
  ([ADR-0054](docs/adr/0054-the-typo-distance-is-an-enumeration.md), #118). **A breaking change** — and still
  free: the freeze of
  [ADR-0026](docs/adr/0026-the-public-api-from-0-1-0-on-grows-only-additively.md) begins with the tag `v0.1.0`,
  and there is no such tag yet.
  - **`LuiTypoDistance`** (`None`, `OneError`, `TwoErrors`) is the new public type. The distance is an enumeration and
    not a number: the dictionary of the word beginnings keeps the delete variants of SymSpell, and their number grows
    with the distance — so the distances are the ones that were measured, and a caller cannot ask for a tenth. What the
    distances cost is measured in [`docs/typo-dictionary.md`](docs/typo-dictionary.md).
  - **The builder takes the distance**: `TypoTolerance(LuiTypoDistance distance = LuiTypoDistance.OneError)`. The bool
    overload is gone — `TypoTolerance(false)` was "no correction", which is `LuiTypoDistance.None` now, and
    `TypoTolerance(true)` is `LuiTypoDistance.OneError`.
  - **The query keeps the bool**: `Query(text).TypoTolerance(bool)` and `LuiQueryOptions.TypoTolerance` are unchanged. A
    query switches the correction on or off; the distance belongs to the index, because the dictionary is built with it.
    **A query cannot exceed the distance of the index**: `TypoTolerance(true)` asks for the correction, but a distance of
    `None` forgives nothing at all — the query asks, the index does not correct, and the query says so
    (`CorrectionSkipped`).
  - **The distance is part of the stored definition.** An index that is opened again knows how its dictionary was
    built, and its queries correct — unless the query says otherwise. Before this change an opened index never
    corrected, and only a query that asked for it did.
  - **A distance of `None` builds no dictionary at all.** The state of the dictionary stays `NotBuilt`, and the memory
    of one is not taken.
  - **Migration.**
    - `TypoTolerance()` and `TypoTolerance(true)` → `TypoTolerance(LuiTypoDistance.OneError)` (or `TypoTolerance()`
      without an argument — its parameter default is `OneError`; **not calling it at all means `None`**, an index that
      forgives nothing).
    - `TypoTolerance(false)` → `TypoTolerance(LuiTypoDistance.None)`. **The difference is the query:** the old `false`
      meant "the index corrects nothing by itself, a query may still ask for it", and `None` means "nothing is
      corrected at all" — a query cannot widen the distance of its index. An application that used the builder's `false`
      together with a query's `true` loses its correction; it wants `OneError` on the builder now.
    - `index.TypoTolerance` (a bool) → `index.TypoDistance` (a `LuiTypoDistance`).
    - An application that reads `ILuiIndex` itself (an own implementation of the interface) has to implement
      `TypoDistance` instead of `TypoTolerance`.
    - **An index of the old library has no distance in its stored definition** — it reads back as `None`, an index that
      corrected nothing. The step that decides whether the application comes up after the upgrade is its `Create`:
      - An index that is created again **with** a distance is a `LuiDefinitionMismatchException` (the stored
        definition says `None`, the new one says `OneError`): **the application does not come up.**
      - An index that is created again **without** a distance (the default of the builder) matches the stored one: the
        application comes up, but the index corrects nothing at all — not even what it corrected before.
      - The way out is `DropIndex(name)` and a new `Create` — **and for an embedded index that empties the index**: its
        entries live in the content table of the library, and the drop takes them with it, so the application has to
        load its data again. For a linked index the content lives in the table of the application and survives; the
        index is empty after the drop, and `Sync()` fills it again.
    - An application that creates its indexes in its migration **describes an index the same way every time** — also
      after the upgrade, because the distance is part of the definition: a change of the distance wants a
      `DropIndex(name)` and a new index.
- **The budgets live in one file**
  ([ADR-0056](docs/adr/0056-the-budgets-live-in-a-file.md), #120). The budgets of ADR-0020 were written down three
  times — in the specification, in the tables of the entrance and of the record, and as a number at the call site of
  the measurement. They live in one file now
  ([`tests/Nordmann.LUI.Testing/Budgets/budgets.json`](./tests/Nordmann.LUI.Testing/Budgets/budgets.json)), an
  embedded resource of the shared test infrastructure. Every budget carries its scenario (the corpus file, the prefix
  length, the condition), its limit, its unit and its kind — a time or a size. The measured value does not belong in
  the file: it stays in the record, beside the machine it was measured on.
  - The table of the entrance and the two tables of the record are checked against the file; a limit that drifts fails
    the build. The mutation check has two mutations for it: a limit of the file edited by hand turns the build red.
  - A new row: the typo dictionary of the distance `TwoErrors` — 685,739 words, 240 MB, measured 2026-11-12. It has
    no time limit: a build time is a property of the machine it was measured on, and it is measured in the record, not
    promised.
  - **No change to the public API** — the file and its reader live in a test project, and the package ships neither.

- **The repository states its own rules** ([ADR-0056](docs/adr/0056-the-budgets-live-in-a-file.md), #120).
  `AGENTS.md` does not inherit a contract from outside the repository any more: it states the rules of this
  repository, and the references to that contract are out of the documentation, of the build files and of the CI. The
  specification keeps its number and its paragraph references, and points at the file of the budgets.
  - **No change to the public API.**
- **The repository is English, and its decisions speak in its own terms**
  ([ADR-0057](docs/adr/0057-the-repository-of-a-public-library-is-english.md), #121). The working papers under
  `.agents/plan/` are translated, the five tutorials carry English file names, and the six ADRs that named the external
  contract of the time are restated in the terms of this repository — each with a dated note, so that the history of the
  work stays visible. **No change to the public API.**
### Removed

- **`DistinctText` is gone** ([ADR-0055](docs/adr/0055-the-uniqueness-of-a-text-belongs-to-the-data.md), #119).
  The option showed one hit per normalised text — the system tag "vegan" and the ordinary tag "Vegan" were one hit
  instead of two. It was the most expensive option in the library: it kept the folded text of every candidate (**+28 KB**
  per query with one word, **+84 KB** with several, ADR-0032), and a duplicate used up a place of the candidate budget,
  so the option made the search shallower, not only the answer shorter.
  - **Gone**: `LuiQueryOptions.DistinctText` and `LuiQuery.DistinctText(bool)`. The option was **off by default**, so a
    query that did not ask for it behaves exactly as before — only an application that asked for it sees a difference.
  - **Migration**: an application that used the option takes the uniqueness of a text into its own data — **the
    application keeps its own text unique, in its own data, over its own column, with its own rule**, and that rule is
    not the fold of the library. The table of the library holds the **transliterated** text in the generated column
    `s_norm` (case and diacritics untouched); the **folded** text, the one the tokenizer compares, lives inside the
    search index, and the **search form** of the C# side is computed by an internal helper — the fold is not part of the
    public API. A constraint over `s_norm` therefore does not catch "vegan" and "Vegan", and `lower(s_norm)` is an ASCII
    approximation of the fold, not the fold (see [the normalisation](docs/normalization.md)). In the `Linked` case the
    table is the application's own, and the constraint is the application's own over its own column, with the same
    caveat. Without a rule of its own, an application gets two hits for a text in two spellings — the library does not
    hide the second one, because it cannot know which of them the application means.
  - The sample's checkbox and its `distinct` parameter are gone; the tutorial, the README and
    [`docs/api.md`](docs/api.md) follow.

### Fixed

- **The host waits for a round of the outbox that runs when it stops**
  ([ADR-0043](docs/adr/0043-the-warm-up-is-a-service-of-the-host.md), #148). The warm-up is a service of the host:
  the host runs it, the host stops it, the host disposes it. What was missing is the round that **runs** when the host
  stops — the timer died, the round went on, it held the file of the application, and the host that stopped the service
  was gone while LUI still wrote. The stop and the disposal wait for that round now, and a round that begins after the
  stop does not begin at all. **No change to the public API.**
- **The repository speaks one language, down to the comments**
  ([ADR-0057](docs/adr/0057-the-repository-of-a-public-library-is-english.md), #142). The pull requests of the
  series left nine files in German — the comment of the schedule of the lane, the documentation of the corpus of
  the measurements, two comments of the report writer — and two quotations of names that exist in English now.
  They are translated. The sample data stays German on purpose: it shows what the normalisation is for.
  **No change to the public API.**

## [0.1.0-alpha] — 2026-11-11

The first release, and a **prerelease** of 0.1.0
([ADR-0053](docs/adr/0053-the-first-release-is-a-prerelease.md), #115). It is a release to try out: the public API
may still change until `0.1.0`, each change with an ADR and an entry here; the freeze of
[ADR-0026](docs/adr/0026-the-public-api-from-0-1-0-on-grows-only-additively.md) begins with `0.1.0`. Install it with
`dotnet add package Nordmann.LUI --prerelease`.

It ships the packages `Nordmann.LUI` and `Nordmann.LUI.Hosting` with the API of the
decisions ([docs/adr/](docs/adr/README.md)):

- `SingleWord` and `MultiWord` indices, `Embedded` and `Linked` content sources
- FTS5 trigram search with priority-first candidates, word-start ranking and
  similarity scoring
- typo tolerance over a prefix dictionary
- `Sync`, `Check`, `Rebuild`, `Optimize`
- dependency injection (`AddLui`, the catalog in the container) in the second package `Nordmann.LUI.Hosting`,
  released with the same version
- a sample application with a search field in the browser

The sections below are the changes made on the way to it.

### Added

- **The typed view over the untyped index** ([ADR-0044](docs/adr/0044-the-typed-view-over-the-untyped-index.md),
  #59). The index knows no type ([ADR-0035](docs/adr/0035-the-index-knows-no-types.md)) — the type of the payload
  stands where the payload is used, and a typo in it is a runtime error instead of a compile error. The view is the
  way out: `index.As<TagChip>()` gives the index as the application sees it, with the payload in the type of the
  application.
  - `LuiIndexExtensions.As<TPayload>()` is an extension method — the type stays out of the index, and the index keeps
    no type. The view opens nothing, writes nothing, and holds no index of its own.
  - `LuiTypedIndex<TPayload>` (the view), `LuiTypedResult<TPayload>` (the answer) and `LuiTypedHit<TPayload>` (the
    hit) mirror the three untyped types — `ILuiIndex`, `LuiResult` and `LuiHit`. The key stays `LuiKey`; the payload
    is not cached, it is read on every call of `LuiTypedHit<TPayload>.GetPayload()` / `TryGetPayload(out …)`, exactly
    like `GetPayload<T>()` — a method, not a property, because it does work and can fail.
  - `LuiResult.As<TPayload>()` is the typed end of the fluent query: `index.Query("veg").Take(5).Execute().As<TagChip>()`.
  - The untyped way stays: `hit.GetPayload<T>()` is still there, and still the one way for the application that does
    not want a view. The view is additive ([ADR-0026](docs/adr/0026-the-public-api-from-0-1-0-on-grows-only-additively.md)).

- **The warm-up is a service of the host** ([ADR-0043](docs/adr/0043-the-warm-up-is-a-service-of-the-host.md), #68).
  After [ADR-0042](#unreleased) the application builds the typo dictionary — and an application forgets. The warm-up is
  the opt-in answer: the host asks for it, the library starts nothing on its own.
  - `AddLuiWarmup(Action<LuiWarmupOptions>? configure = null)` in `Nordmann.LUI.Hosting` registers a hosted service
    that applies the outbox of every linked index at the start of the host, builds the typo dictionaries, and applies
    the outbox on an interval. **Off by default** — without the call the host starts nothing of LUI. Once per
    container. The start of the host waits for the dictionaries.
  - `LuiWarmupOptions`: `WarmUpTypoDictionaries` (default `true`), `TypoDictionaryIndexes` (the indexes that get a
    dictionary; empty: every index — a dictionary costs 138 MB for 685,829 words) and `OutboxInterval` (default 30 s).
  - `LuiCatalog.WarmUpTypoDictionaries()`, `LuiCatalog.WarmUpTypoDictionaries(IEnumerable<string> names)` and
    `LuiCatalog.ApplyPending()` do the same work in one call, for an application that warms the catalog itself. All
    are additive ([ADR-0026](docs/adr/0026-the-public-api-from-0-1-0-on-grows-only-additively.md)).
  - **The warm-up tells the logger of the host** what it did and what failed
    ([ADR-0045](docs/adr/0045-the-warm-up-tells-the-logger-of-the-host.md)): the dictionaries it built
    (`Information`), the rows it applied (`Debug`), and a round of the outbox that failed (`Warning`, with the
    exception) — instead of swallowing it.
  - The hosting package carries `Microsoft.Extensions.Hosting.Abstractions` again — a hosted service is a type of a
    host, and the dependency set of a package is its contract ([ADR-0034](docs/adr/0034-the-hosting-package-carries-only-the-dependency-injection.md)) —
    and names `Microsoft.Extensions.Logging.Abstractions`, which was in its closure already.

- **The read path opens an index without writing** ([ADR-0033](docs/adr/0033-the-read-path-opens-an-index-without-writing.md),
  #56). A second way into an index: the definition is read out of `lui_meta`, the index is rebuilt from it, and the
  file is not touched — no table, no definition, no write lock. It is the way into a database that is written
  elsewhere: a replica, a file that is read-only, a service that may not write.
  - `LuiCatalog.Index(name)` opens an embedded index, `LuiCatalog.LinkedIndex(name)` and
    `LuiCatalog.LinkedIndex(name, map)` a linked one — the columns of the payload are in the definition, the map is the
    one of the application. None of them names a type ([ADR-0035](docs/adr/0035-the-index-knows-no-types.md), below).
  - The existence of the index, the version of its schema, the version of its folding and its content source are
    checked when it is opened, and a mismatch says what is wrong: the new `LuiIndexNotFoundException` (with the name of
    the index) and `LuiDefinitionMismatchException`.
  - The similarity is the default of the kind of the index and the typo tolerance is off; a query asks for a
    correction (`LuiQueryOptions.TypoTolerance`).
  - The index it hands out is a view on the file: it writes when the file allows it.
  - **The file decides what may happen — not the index**: a catalog that was opened with `Mode=ReadOnly` writes
    nothing — no WAL, no `lui_meta` — and refuses every write with the new `LuiReadOnlyException` (`Create`,
    `DropIndex`, `Upsert`, `Sync`). The same application code therefore runs in the service that writes and in the
    service that only reads.

- **The sample fills its own bulk indexes** ([ADR-0029](docs/adr/0029-the-sample-fills-its-own-bulk-indexes-on-demand.md)). Three
  indexes beside the curated ones — `words` (the German word list, one word per entry), `people` (the full names of Bogus's
  German locale) and `hashtags` (a place and a surname, joined by a hyphen) — are created and loaded by a button in the tab of
  the index: you say how many entries it should hold, and the fill runs in the background while the page shows its progress.
  The indexes do not exist before the button is pressed, and the sample downloads the German word list itself (685,829 words,
  CC0) when it is not on the machine — the same source and the same place as `tools/fetch-wordlist.sh`; the panel says which
  list it found. Bogus is a dependency of the sample alone — the two packages keep theirs. Every index has a tab of its own in
  the panel of the indexes, the settings of the query keep their own column and never lie over the page, and one thing that
  breaks says so instead of taking the rest of the page down with it. No change to the public API.

- **The sample** ([ADR-0027](docs/adr/0027-the-sample-flexdatalist-modular-client-one-fetch-boundary.md), #51). `samples/Lui.Sample` is an
  ASP.NET Core application with three autocompletes built with flexdatalist — recipes (embedded, JSON payload), tags (linked to
  the application's table, column payload, priority System, add-new through triggers and the outbox) and names (typo
  tolerance, a dictionary of its own) — every query setting as a control, the whole `LuiResult`, the hits as ranked, the
  write side and the maintenance. The client is plain ES modules with one fetch boundary that aborts a request on every
  keystroke and escapes everything flexdatalist writes with `innerHTML`; a corrected input is shown as "Did you mean …?".
  No change to the public API.

- **The README of the first release** ([ADR-0022](docs/adr/0022-the-benchmark-results-in-the-readme.md), #36): the
  query options with their defaults, the ranking and the priority, the typo tolerance, the ADR-0020 budgets and the results
  of BenchmarkDotNet. The benchmark tables are rendered from BenchmarkDotNet's reports in `benchmarks/results/` by the
  architecture test `Readme_Benchmarks`, which fails when the README and the reports differ; `tools/benchmarks.sh`
  makes a new run.

- **A typo dictionary that only grows, a query that does not wait** ([ADR-0021](docs/adr/0021-a-stale-typo-dictionary-and-a-query-that-does-not-wait.md),
  [ADR-0025](docs/adr/0025-the-typo-dictionary-only-grows.md), #19, #48). A built typo dictionary learns the words of every
  write at once and is never built anew by itself: `Sync` of an embedded index does not touch it, a removed word lingers
  until `RebuildTypoDictionary()` (the index is the filter, so a correction towards it falls away), and the build uses
  SymSpell's bulk path (the warm-up of a 300,000-entry index: 2.8 → 2.3 s). Every index has a dictionary of its own — a search among tags is
  never corrected towards names. New API:
  - `LuiTypoDictionaryState` (`NotBuilt`, `Building`, `Current`) and `ILuiIndex.TypoDictionaryState` — an application's own
    implementation of `ILuiIndex` (a test double) adds the property;
  - `LuiResult.CorrectionSkipped`: a query that would correct while another thread builds the dictionary no longer
    waits for it, and one whose own build fails no longer throws; it answers with what its input found and sets the
    flag. The build a query starts no longer takes the query's token: a cancelled request leaves the dictionary built.
  The sync of a linked index still builds its dictionary anew at its end (a full refill, called by the application).
  `WarmUpTypoDictionary` and `RebuildTypoDictionary` now end their wait for a build another thread runs when their token
  is cancelled.

- **The performance budgets of ADR-0020, measured** ([ADR-0020](docs/adr/0020-the-performance-budgets-measured.md)): a test per
  target in its scenario (`PerformanceBudgets`, gated), a generated corpus for the measurements, and the benchmark
  project (`benchmarks/Nordmann.LUI.Benchmarks`, BenchmarkDotNet). At three million entries the query median (1.6 ms),
  the single write (p95 0.5–0.8 ms) and the typo dictionary are met. Four targets of ADR-0020 are
  stated anew by the owner after the measurement: the query p95 per input length (≤ 5 ms for 1–4 characters, ≤ 20 ms
  for 5–8), the corrected query (p95 ≤ 35 ms), the allocation (p50 ≤ 250 KB, p95 ≤ 350 KB — too much, bug #30) and the
  file of a million titles (≤ 500 MB) and the build (≤ 4 min — it follows the disk, 172–206 s on two machines; a faster
  first load is #32). Every target is asserted.

- **Dependency injection, in a second package `Nordmann.LUI.Hosting`** ([ADR-0017](docs/adr/0017-dependency-injection-and-hosted-services.md),
  [ADR-0018](docs/adr/0018-two-packages-core-and-hosting.md),
  [ADR-0034](docs/adr/0034-the-hosting-package-carries-only-the-dependency-injection.md)), released with `Nordmann.LUI` under the same version:
  `services.AddLui(connectionString, options?)` (or with delegates that read the container) puts the **catalog** into the
  container — and nothing else ([ADR-0033](docs/adr/0033-the-read-path-opens-an-index-without-writing.md)): an index is
  not registered and not injected, the application asks the catalog for what it needs — `catalog.Create(name, …)` in its
  migration, `catalog.Index(…)` in the runtime path. The catalog is a singleton the container disposes. The package
  references `Microsoft.Extensions.DependencyInjection.Abstractions` (10.0.14) and nothing else: the abstractions of the
  host are gone (ADR-0034); the core
  `Nordmann.LUI` does not carry them either — a console application carries none of them.
- `ILuiIndex.TypoTolerance`: whether a query of the instance corrects typos unless it says otherwise. An application's
  own implementation of `ILuiIndex` (a test double) has to add it.

- **Sync, check, rebuild and optimize** ([ADR-0016](docs/adr/0016-sync-check-rebuild.md)). An embedded index:
  `Sync(entries, options?, cancellationToken)` (and an overload for an `IAsyncEnumerable` source) adds what is missing,
  writes what differs, keeps what is the same and removes the keys that were there when it began and that the source
  does not have — in batches of
  `LuiSyncOptions.BatchSize` (default 10,000), each in a transaction of its own, written in the order of the search
  index and merged once at the end. A sync cancelled while it reads the source keeps its committed batches and removes
  nothing (one cancelled during the removal at the end leaves the rest of it); run again, it skips what is done. It returns a `LuiSyncReport` (`Read`, `Added`, `Changed`, `Unchanged`, `Removed`, `Batches`, `Merged`) and
  reports the same after every batch to `LuiSyncOptions.Progress`. `Check(entries)` compares and changes nothing;
  `Rebuild()` creates the triggers and the search index anew; `Optimize()` merges. Every index has `Check()` (on
  `ILuiEmbeddedIndex` and `ILuiLinkedIndex`): the definition, the triggers, FTS5's integrity check — for a linked index also the table and the
  entries against its rows. It returns a `LuiIntegrityReport` (`Problems`, `IsHealthy`, `Missing`, `Extra`,
  `Different`). 1,000,000 entries: sync 78 s (batches of 10,000) or 55 s (100,000), query p95 afterwards 3.9 ms
  (5.4 ms after `UpsertMany`).

- **The linked index** ([ADR-0015](docs/adr/0015-the-linked-index-is-loosely-coupled.md)), loosely coupled to a table
  of the application: `lui.Create(name, index => index.SingleWord().LinkTo(table, key, text, weight?, priority?))`
  returns an `ILuiLinkedIndex<TPayload>`. LUI never changes the application's table on its own — no column, no index, no trigger;
  `Create()` checks the table and creates LUI's own tables (a contentless FTS5 table, the text is not stored twice).
  The application keeps it current: `Sync()`, `Refresh(key, transaction = null)`, `RefreshMany(keys, transaction = null)`,
  `Optimize()`; triggers only on request: `TriggerScript()`, `CreateTriggers()`, `DropTriggers()` — they only note the
  key of a changed row in an outbox (plain SQL, any SQLite can write the table); `ApplyPending()` brings the noted rows
  into the index, `Pending()` counts them. A payload from columns:
  `WithPayload(columns, row => …)` with `LuiPayloadRow`. `LuiLinkedTableException` when the table is not what the link says.
  `Sync()` returns a `LuiLinkedSyncReport` (indexed, without text, key out of range); `Triggers()` returns a
  `LuiTriggerState` (`None`, `Current`, `Stale`); `DropIndex(name, dropTriggers)` removes the triggers of a linked
  index only when asked. A candidate whose current text no longer matches is not a hit.
  200,000 rows: sync 3.5–3.9 s, query p95 1.11–1.17 ms, refresh p95 0.51–0.58 ms.

- `ILuiEmbeddedIndex.UpsertMany(entries, transaction, cancellationToken)` — many entries in one transaction, all or
  nothing in LUI's own; 100,000 entries in 3.8 s instead of 16.9 s one by one (4.4×).
  The typo dictionary learns the words at once, also inside the application's transaction: a rollback leaves
  them there until `RebuildTypoDictionary()` (documented and pinned by a test).
- A quick start in the README, run by the package smoke test.

- **Typo tolerance** ([ADR-0012](docs/adr/0012-typo-tolerance.md)): `TypoTolerance()` on the builder
  (off unless asked for), `LuiQuery.TypoTolerance(bool)` and `LuiQueryOptions.TypoTolerance`.
  An input without a word start is corrected by one edit with a SymSpell dictionary of the word
  beginnings (3 … 10 letters) of the index; the three best corrections are searched and united with
  the candidates of the input. `LuiResult.CorrectedQuery` says what was searched, `LuiTimings.Correction`
  what it cost, `WarmUpTypoDictionary()` builds the dictionary ahead of the first typo,
  `RebuildTypoDictionary()` builds it anew (both are on `ILuiEmbeddedIndex` and `ILuiLinkedIndex`, and take a `CancellationToken`); the dictionary is shared by all
  instances of an index and its build never holds up a write. The dictionary of the whole
  German word list takes 4.2 s and 138 MB.

- **The multi-word index** (`MultiWord`, `Embedded`): `catalog.Create(name, index => index.MultiWord())`
  for names and titles ([ADR-0011](docs/adr/0011-the-multi-word-index.md)). The input is split
  into words that are ANDed and also searched compactly, so `kuchen apfel` and `apfelkuch` both
  find „Apfel Kuchen"; the word start is decided on the compact form; the default similarity is
  N-gram Dice. A multi-word index has a compact column `s_compact`, and its search index holds
  that column alone — ADR-0011 and ADR-0008 say so. One and two letters
  are read on the compact text (`a b` = `ab` = `a-b`); at most the eight longest words go into the
  expression.
- `LuiSimilarity.NgramDice` no longer allocates: a query that compared 500 candidates allocated
  3.6 MB at the 95th percentile, now 263 KB; the number is the one of `F23.SorensenDice(2)`.

- **The single-word index** (`SingleWord`, `Embedded`) — the first index that
  answers a query ([ADR-0006](docs/adr/0006-the-single-word-index.md),
  [ADR-0008](docs/adr/0008-the-query-path.md)):
  - `LuiCatalog.Open(connectionString, options)` with `LuiCatalogOptions`
    (`CacheSizeMegabytes`, `MemoryMapMegabytes`, `BusyTimeout`, `TimeProvider`), and
    `lui_meta`. `Dispose()` waits for the operations that are running.
  - `catalog.Create(name, index => index.SingleWord().WithKey(…)
    .Similarity(…).GermanTransliteration(…))` and `DropIndex(name)`; the
    result is an `ILuiEmbeddedIndex` (no type parameter, ADR-0035).
  - Writes: `Upsert`, `UpdateWeight`, `UpdatePriority`, `Remove`, `Count` —
    also inside the application's `SqliteTransaction`
    ([ADR-0009](docs/adr/0009-writes-use-prepared-statements.md)).
  - Queries: the prefix path for one and two characters, FTS5 trigram
    candidates from three, ranked by priority → word start → similarity →
    weight (`LuiRankingOrder`, `LuiPriorityMode`, `DistinctText`, `Take`,
    `Candidates`, `TrackTimings`), fluent (`LuiQuery`) or with
    `Search(text, LuiQueryOptions)`. The answer is a `LuiResult` of `LuiHit`s.
  - `LuiPriority` (`System` … `Normal`) in the rowid: a system tag is a
    candidate for every input that matches it.
  - `LuiCatalogOptions.WriteAheadLog`: `Open` switches the database to
    WAL by default; this keeps the application's journal mode.
  - `LuiSimilarity.JaroWinkler`, `NgramDice`, `DamerauLevenshtein`,
    `Levenshtein` and `ILuiSimilarity` for your own.
  - Payloads: one `ILuiPayloadSerializer` per catalog, `LuiPayloadSerializer.Json`
    over the source-generated `JsonSerializerContext` of the application, read
    with `hit.GetPayload<T>()` (ADR-0035).
  - `LuiDefinitionMismatchException` and `LuiEnvironmentException`.
- **The catalog checks the SQLite it runs on** — the version and the folding
  of the tokenizer against the measured table
  ([ADR-0007](docs/adr/0007-the-catalog-checks-the-sqlite-it-runs-on.md)).

- The (internal) `Normalizer` — the C# side of the normalisation
  rule: the search form, the compact form and the map back to the original
  text, with the German transliteration on or off.
- The measured fold table that keeps the C# side and SQLite's tokenizer in
  step — see [`docs/normalization.md`](./docs/normalization.md) and
  [ADR-0005](docs/adr/0005-measured-normalisation.md).
- `Normalizer.TryWriteSearchForm` — the search form without an allocation,
  for the path that normalises every candidate.

### Removed

- **`Highlight` is struck from the contract** ([ADR-0028](docs/adr/0028-lui-has-no-highlight-a-correction-is-shown-as-a-question.md), #20
  closed): LUI delivers no found positions (`LuiHit.Highlight`, `.Highlight(…)`, a map from the search form to the original). It never
  existed in the code; ADR-0028 says "falls away". An application shows a correction with `LuiResult.CorrectedQuery`.

- **The freeze** ([ADR-0026](docs/adr/0026-the-public-api-from-0-1-0-on-grows-only-additively.md), #43). From the tag `v0.1.0` on, the
  public API of `Nordmann.LUI` and `Nordmann.LUI.Hosting` grows only additively. A breaking change — a removed or renamed
  member, a changed signature (a new optional parameter counts), a changed meaning of a documented behaviour — needs a new
  minor version, a migration note in this file and an ADR. A new interface member comes as a default member; a new enum value
  is a line here ("adds `X` to `Y`"). The record also lists the points of the architecture review of 2026-11-04 that were
  decided against, by name, with their reasons.

### Fixed

- **`BusyTimeout` is the wait for a lock** ([ADR-0046](docs/adr/0046-the-busy-timeout-is-the-wait-for-a-lock.md),
  #70). A write that waited for a lock waited **31 s**, whatever `LuiCatalogOptions.BusyTimeout` said:
  Microsoft.Data.Sqlite retries a busy command on its own until the timeout of the command (30 s), and every retry
  waited the busy timeout of SQLite again. Every connection of the catalog sets the timeout of its commands to one
  second now, and the wait is the busy timeout — 1,011 ms for `BusyTimeout = 1 s`, 2,006 ms for 2 s. Below a second
  the wait is about one second. A statement that runs is not interrupted.
  - **What an application may notice:** a writer of the catalog that waited for a long `Sync` of a linked index and got
    through on the 30 s of the provider now gets `SQLITE_BUSY` after its busy timeout (5 s by default). Give the
    catalog the busy timeout the wait needs — `new LuiCatalogOptions { BusyTimeout = TimeSpan.FromSeconds(60) }` —
    as ADR-0015 and ADR-0016 advise for a large sync.

- **The distance of two long texts no longer depends on what the pool handed out before.** The table of the
  Damerau-Levenshtein distance does not fit on the stack for texts of more than about 45 characters, so it comes from
  the pool — and the pool hands out arrays that still hold what the last tenant wrote in them. The cell at the corner
  of the table was never written by the measure, and the transposition reads it when neither text has seen the
  character yet: the number was then the rubbish of the pool, and on a machine where the pool held a large number in
  that cell the distance overflowed (the CI found it: the similarity of two long texts came out as 2,404,636 instead of
  a number between zero and one). The corner is zero now, like in the library the measure replaces. The guard
  `DamerauEquivalenceTests.The_measure_survives_a_table_that_the_pool_handed_out_before` fills a rented table with
  rubbish before the comparison (#30).

- **The pool of the buffers no longer fills up** ([ADR-0031](docs/adr/0031-the-pool-displaces-instead-of-discarding.md), #30).
  The length of the buffers follows the budget of the candidates, and the pool had twelve places for one budget: after
  the budget had changed, every query allocated the big buffers anew — 294.9 KB at a budget of 1,000, against 83.4 KB
  of the base that has no pool at all. Now the smallest buffer makes room for the new one. The same query allocates
  59.7 KB; the guard `AllocationPoolTests` measures it after the budget has changed (39.8 KB, limit 64 KB).

- `Nordmann.LUI.Hosting` pins `Nordmann.LUI` exactly (`[x.y.z]`), not as a lower bound: a newer core referenced beside
  an older hosting package is named at restore (`NU1608`, an error with `TreatWarningsAsErrors`) instead of surfacing at
  run time (#24, ADR-0018).

- A host disposed without a stop no longer waits for the warm-up of the typo dictionaries: the hosted services are
  disposed before the catalog and cancel it; a round of `ApplyPending` that meets a disposed catalog ends quietly
  instead of logging an error (#26). The hosted services are gone with #56 — the application warms the dictionaries
  itself now.
- `Truncated` is no longer set for a linked index when the only row after the budget is an outdated one (#26).

### Changed

- **`LuiPayloadRow.Get<T>` reads a `NULL` as `null` when `T` can hold it**
  ([ADR-0052](docs/adr/0052-a-null-column-is-null-for-a-type-that-can-hold-it.md), #111). `Get<long?>`,
  `Get<DateTime?>` and `Get<string>` gave an `InvalidOperationException` for a `NULL`; they give `null`. `Get<object>`
  gave `DBNull.Value`; it gives `null`. A `T` that cannot hold null (`Get<long>`) still throws, and `GetString`,
  `GetInt64` and `GetDouble` are unchanged.

- **The budget table of the README is the promise of ADR-0020, and a test holds it up**
  ([ADR-0040](docs/adr/0040-the-budget-table-of-the-entrance-is-a-promise.md), #38). The limits of the table were
  copied by hand, and they had drifted: the allocation still promised the old target of ≤ 250 / ≤ 350 KB, while the
  budgets and the budget test have held ≤ 60 / ≤ 100 KB since ADR-0032.
  - A new architecture test (`Readme_Budgets`) reads the target table of ADR-0020 out of the budgets and compares it
    with the budget table of the README, with the target table of the record and with its status table — in order, so
    a swapped limit is caught as well as a changed one.
  - The status table of the record stood apart from the contract twice: it promised the old limits, and it listed the
    allocation before the correction. Its rows follow the order of the contract now.
  - The allocation row of both tables carries the limits of ADR-0020 and the measured values of the run of 2026-11-06
    (46 / 51 KB — bytes, so the machine does not matter).
  - The mutation check has two mutations for it: a limit of the README and a limit of the record edited by hand turn
    the build red.
  - **No change to the public API.**

- **The entrance shows the measurement, the bulk path, the kinds and the sources**
  ([ADR-0039](docs/adr/0039-the-entrance-shows-the-measurement.md),
  [ADR-0038](docs/adr/0038-the-public-api-has-a-page-of-its-own.md),
  [ADR-0037](docs/adr/0037-the-papers-of-the-work-live-under-agents.md), #61). The review of the README of the release:
  - **The measurement is in the entrance.** The tables of a **fresh** BenchmarkDotNet run are rendered into the README
    between two markers, and the guard follows them: `Readme_Benchmarks` fails when the file and the committed reports
    differ ([ADR-0022](docs/adr/0022-the-benchmark-results-in-the-readme.md)). The record,
    [`docs/benchmarks.md`](docs/benchmarks.md), keeps the method, the corpus and the budgets.
  - **The bulk path has an example.** `Sync` with a `BatchSize`, the report it returns and the difference to
    `UpsertMany` — a C# block that the package smoke test executes, with the output it prints.
  - **The kinds are a matrix and the sources are a decision.** `SingleWord` and `MultiWord` with the typo tolerance on
    and off, so that the four combinations can be read off directly; and "embedded or linked" as three questions with an
    answer, before the table that compares them. Every example of the matrix was run against the library before it was
    written down.
  - **The sample moves.** A GIF of the page: the autocompletes, the correction of a typo and the fill of a bulk index on
    demand.
  - **The public API has a page of its own.** [`docs/api.md`](docs/api.md) describes every public type of the two
    packages — thirty-eight in the core, one in the hosting — with a sentence for each. A new test
    (`Public_API_Documentation`) fails when a public type is missing on the page, or when the page or the README names a
    type the code does not have.
  - **No change to the public API.**

- **The papers of the work live under `.agents/`**
  ([ADR-0037](docs/adr/0037-the-papers-of-the-work-live-under-agents.md)). The ADRs, the delivery plans and the
  specification are not the documentation of the package: they move to [`.agents/`](https://github.com/nordmanndev/LUI/blob/682c54df8c52feec8bf2dfe1d7dd6c30485d3703/.agents/README.md), with an index of
  their own, and neither the README nor the documentation under [`docs/`](docs/README.md) links them any more. The
  documentation of the library is the map, the tutorial, the API, the benchmarks, the normalisation, the test map, the
  alignment and the domain. The paths of every link in the repository follow.

- **The documentation has an entrance, a contract and a way** ([ADR-0036](docs/adr/0036-the-readme-the-specification-and-the-tutorial.md),
  [ADR-0022](docs/adr/0022-the-benchmark-results-in-the-readme.md), #61). The README is rewritten: 571 lines with two
  truths for one rule become 241 lines — what LUI is, what it is **not**, the problem, the highlights, a linked table
  of contents, the install, one quick start with its output, the budgets of ADR-0020, one table for the two index kinds and
  the two content sources, the payload, `AddLui` in a host, reading only, the most important types, the sample and the
  map of the documentation.
  - The five concept sections (the kinds of index, the sources of the content, the query, the ranking and the
    priority, the typo tolerance) leave the README: the [decisions](docs/adr/README.md) have them, in
    full, and they are the contract.
  - The raw tables of a BenchmarkDotNet run move to [`docs/benchmarks.md`](docs/benchmarks.md) — with the machine, the
    corpus and the method. The guard follows them: `Readme_Benchmarks` renders the section there and fails when the
    file and the committed reports differ; the README keeps the budgets (target, measured value, limit) and links to
    the record. *(They moved back into the README with ADR-0039, above.)*
  - A new [tutorial](docs/tutorial/README.md) takes the reader from an empty database to a working autocomplete, in
    five steps, with code that compiles.
  - Every C# block of the README is still executed by the package smoke test, against the packed `.nupkg`.
  - **No change to the public API.**

- **The index knows no types** ([ADR-0035](docs/adr/0035-the-index-knows-no-types.md), #58). The file stores a key as
  text and a payload as bytes, so the index has no type parameters any more: `ILuiIndex`, `ILuiEmbeddedIndex`,
  `ILuiLinkedIndex`, `LuiEntry`, `LuiHit`, `LuiResult`, `LuiQuery` and the builders. The serialiser of the payloads
  belongs to the catalog (`LuiCatalogOptions.PayloadSerializer`), and the type of a payload stands where it is used —
  `hit.GetPayload<T>()`. Nothing is deserialised during a query: a query whose payloads are not read allocates 7.6 %
  less (35.5 KB instead of 38.4 KB, 200,000 entries, 20 hits); one without a payload 1.8 % more (34.3 KB instead of
  33.7 KB, the larger hit).
  - **New**: `LuiKey` (a number or a text, made from `long` and `string` without a cast, read back with one; `1` is not
    `"1"`), `LuiKeyKind`, `ILuiIndex.KeyKind`, `ILuiPayloadSerializer` (one per catalog, no type parameter),
    `LuiPayloadSerializer.Json(context)`, `LuiCatalogOptions.PayloadSerializer`, `LuiHit.GetPayload<T>()`,
    `LuiHit.TryGetPayload<T>(out T)`, `LuiHit.HasPayload`, `LuiCatalog.LinkedIndex(name)`,
    `LuiCatalog.LinkedIndex(name, map)`, `LuiPayloadException` (the index, the key and the type that cannot be read).
  - **Gone**: `LuiNoPayload`, `ILuiPayloadSerializer<T>`, `LuiJsonPayloadSerializer<T>`, `LuiEmbeddedIndexBuilderExtensions`,
    the payload type in the definition (a definition that still has it is read, and it is ignored).
  - **Migration** (from `main` before #58):
    - `LuiCatalog.Open(cs)` with a payload — now: `LuiCatalog.Open(cs, new LuiCatalogOptions { PayloadSerializer =
      LuiPayloadSerializer.Json(AppJsonContext.Default) })`; the context lists every payload type
      (`[JsonSerializable(typeof(TagChip))]`).
    - `index => index.SingleWord().WithPayload(ctx.TagChip)` — now: `index => index.SingleWord()`; every entry of an
      embedded index may carry a payload.
    - `index => index.SingleWord().WithKey<string>()` — now: `index => index.SingleWord().WithKey(LuiKeyKind.Text)`.
    - `catalog.Index<long, TagChip>(name, ctx.TagChip)`, `catalog.Index<long, LuiNoPayload>(name)` — now:
      `catalog.Index(name)`.
    - `catalog.Index<TagChip>(name, map)`, `catalog.Index(name)` of a linked index — now:
      `catalog.LinkedIndex(name, map)`, `catalog.LinkedIndex(name)`.
    - `ILuiEmbeddedIndex<long, TagChip>`, `LuiEntry<long, TagChip>`, `LuiHit<long, TagChip>`, `LuiResult<…>` — now:
      `ILuiEmbeddedIndex`, `LuiEntry`, `LuiHit`, `LuiResult`.
    - `hit.Payload` — now: `hit.GetPayload<TagChip>()` (or `TryGetPayload`); `hit.Payload is null` — now:
      `!hit.HasPayload`.
    - `hit.Key` as a `long` — now: `(long)hit.Key` or `hit.Key.ToInt64()`; `index.Remove(42)` stays as it is.
    - A serialiser of the application: `ILuiPayloadSerializer<T>` with `Serialize(T)` / `T Deserialize(bytes)` — now:
      `ILuiPayloadSerializer` with `Serialize(object)` / `T Deserialize<T>(bytes)`, given to the catalog.
    - A value-type payload that is its default (`0`) was not stored; it is now — only `null` means "no payload".
    - `LuiPayloadSerializer.Json` reads **strictly**: a payload read as a type of another shape (a member in the bytes
      the type does not have, a constructor parameter the bytes do not have) is a `LuiPayloadException`, not an object
      of defaults. A member removed from a payload type, or a constructor parameter added without a default, makes the
      payloads written before unreadable: write them again (`Sync`).
    - Two hits are equal when their values are, the payload compared by its content (as before, when the hit held the
      deserialised payload).
    - A definition with a key type this version does not know is a `LuiDefinitionMismatchException` when it is opened.
  - **`Linked` is documented precisely** (ADR-0015): LUI keeps no copy of the row — the normalised text in the search
    index, the weight and the priority in the order of the candidates; the text and the payload of a hit are read from
    the table when the hit is read.

- **The catalog creates and opens an index** ([ADR-0033](docs/adr/0033-the-read-path-opens-an-index-without-writing.md), #56).
  The catalog is the entry point: it creates an index once — in the migration of the application — and opens it in the
  runtime path. The builder is no longer reachable from the catalog, so the runtime path cannot create an index. The
  write path of an index creates it — or opens it when it is there with the same definition. The name said "ensure",
  which is a promise the method cannot keep: it does not create a definition that is missing, it compares it.
  - **Migration** (the forms *before* this change are the ones named "before"):
    - before: `lui.Index(name).SingleWord().Ensure()` — now: `lui.Create(name, index => index.SingleWord())`. The old
      name is gone, not deprecated.
    - before: `lui.OpenIndex<TKey, TPayload>(name, payload)` — now: `lui.Index(name)` (and `lui.LinkedIndex(…)` for a
      linked index, ADR-0035). The name is `Index`: `LuiCatalog.Open(connectionString, options)` opens the *catalog* and
      stays as it is.
    - before: `lui.OpenIndex(name)` with the untyped facade `ILuiDocumentIndex` — the key as the text it is stored as,
      the payload as the raw JSON, a hit a `LuiDocumentHit` — now: nothing. The facade is gone; there is one way into
      an index.
    - before: `services.AddIndex(…)`, `services.AddLinkedIndex(…)` and `services.AddOpenIndex(…)` — now:
      `services.AddLui(…)`. The container holds the catalog and nothing else; the registrations and the hosted services
      are gone.
    - before: `services.AddIndex(…).EnsureOnStart()` and `WarmUpTypoDictionariesOnStart()` — now: the application
      calls `catalog.Create(…)` in its migration and `WarmUpTypoDictionary()` itself, when it wants to.


- **A query allocates far less** ([ADR-0032](docs/adr/0032-the-allocation-of-a-query.md), #30). A single-word query with the
  budget of 500 candidates allocates **26.6 KB instead of 153.3 KB** (−83 %), a multi-word query **105.7 KB instead of
  185.2 KB** (−43 %); the cost per candidate falls from 302 B to 40 B. Three changes, all inside the library:
  - **LUI's own Jaro-Winkler** (`src/Nordmann.LUI/Similarity/JaroWinklerMeasure.cs`), bit-exact to
    `F23.StringSimilarity.JaroWinkler` 7.0.1 — including its quirks (single precision, a common prefix that is not capped
    at four characters, a weight that shrinks for long texts) — but without its four arrays per comparison. The default
    measure of the library allocated 55.9 KB per query; now it allocates 0.9 KB.
  - **The similarity is measured on spans.** The ranking writes the search form of a candidate into a buffer and measures
    it there; neither the form nor the part the match begins at becomes a string any more (−44.1 KB per query). A measure
    of an application that only speaks strings is measured as before — the difference is 40 KB per query.
  - **The buffers of the candidates are reused** per thread: the arrays of the candidates, of the groups and of the hits
    are kept instead of being thrown away after every query (−40 KB per query).
  The public API is unchanged — `ISpanSimilarity` is internal, and the exported types against the base of the branch are
  byte-identical. ADR-0020 carries the new target (p50 ≤ 60 KB, p95 ≤ 100 KB; measured p50 42 KB, p95 60 KB).

- **The four similarity measures are LUI's own** ([ADR-0030](docs/adr/0030-the-similarity-measures-are-luis-own.md), #30). With
  the Jaro-Winkler of the entry above, the **Damerau-Levenshtein** and the **Levenshtein** move into the library too, and
  the runtime dependency on `F23.StringSimilarity` ends: the core ships **two** runtime dependencies now
  (`Microsoft.Data.Sqlite`, `symspell`), and the library becomes a **test** dependency — the parity tests compare
  against it.
  - The numbers do not change: both measures are **bit-exact** to `F23.StringSimilarity` **7.0.1** — the packed version,
    not the branch `main` (the two differ) — including the quirks that make up the definition: the Damerau-Levenshtein
    is the **unrestricted** distance (a substring may be edited more than once), and the division by the longer text
    and the subtraction from one keep the library's order, because the order decides where the rounding happens.
  - The proof is a test **without a tolerance**: known pairs, 10,000 random pairs, every length against every length
    up to 12, a long text — and **zero allocation** per comparison (the library allocated 5 KB for the
    Damerau-Levenshtein and 350 B for the Levenshtein, per comparison, and a query compares up to 500 candidates).
  - No change to the public API: the same four measures, with the same names and the same semantics.

- **The public API before the freeze** ([ADR-0024](docs/adr/0024-the-api-polish-before-the-freeze.md), #42, from the
  architecture review of 2026-11-04). Renamed and tidied before the first release, so nobody has to migrate:
  - The registrations of the indexes — an embedded one and a linked one — are gone with #56
    ([ADR-0033](docs/adr/0033-the-read-path-opens-an-index-without-writing.md)): the container holds the catalog and
    nothing else.
  - `LuiPriorityRanking` → `LuiPriorityMode`; `LuiQuery.Priorities(…)` and `LuiQueryOptions.Priorities` → `PriorityMode`.
  - `LuiTimings.Candidates` → `CandidateRead`: a duration, not the budget (`LuiQueryOptions.Candidates`) and not the count
    (`LuiResult.CandidatesConsidered`).
  - `Sync(source, …)` and `Check(source)` of `ILuiEmbeddedIndex` take `entries`.
  - `LuiRow` → `LuiPayloadRow`. A row that is kept and read after the mapping of `WithPayload` throws an
    `InvalidOperationException` instead of reading the next hit.
  - `LuiSyncResult` → `LuiLinkedSyncReport`: the linked index's sync is a different operation from the embedded one, with
    other counts, and now says so in its name.
  - New: `LuiException`, abstract and still an `InvalidOperationException`, is the base of `LuiEnvironmentException`,
    `LuiDefinitionMismatchException` and `LuiLinkedTableException`.
  - `ILuiIndex` only reads. `Check()`, `WarmUpTypoDictionary()` and `RebuildTypoDictionary()` moved to `ILuiEmbeddedIndex`
    and `ILuiLinkedIndex`; `TypoTolerance` and `TypoDictionaryState` stay.
  - `ILuiSimilarity.Name` is gone: nothing read it, and a measure of your own no longer has to invent one.

- **`Owned` is `Embedded`** ([ADR-0023](docs/adr/0023-owned-becomes-embedded.md), #41). The content source in LUI's own
  table, `lui_<index>`, is named after where its rows live, and pairs with `Linked`. In .NET "owned" is the word of
  lifetime (Autofac's `Owned<T>`, an owned `IDisposable`), and the index is a singleton that is never disposed. Renamed
  before the first release, so nobody has to migrate:
  - `ILuiOwnedIndex<TKey, TPayload>` → `ILuiEmbeddedIndex<TKey, TPayload>`;
  - `LuiIndexBuilder<TKey, TPayload>` → `LuiEmbeddedIndexBuilder<TKey, TPayload>`, the builder of the embedded route as
    `LuiLinkedIndexBuilder` is that of the linked one; `LuiIndexBuilderExtensions` →
    `LuiEmbeddedIndexBuilderExtensions` (`LinkTo` stays an extension of the embedded builder);
  - the stored content source, `lui_meta.source`: `Owned` → `Embedded`. Nothing was released, so there is nothing to migrate.

- **The test tree** ([ADR-0019](docs/adr/0019-the-test-tree-three-layers-one-map.md)). The one test project
  becomes three — `Nordmann.LUI.Unit.Tests` (the rules, without a database), `Nordmann.LUI.Integration.Tests`
  (the library against a real SQLite file) and `Nordmann.LUI.Architecture.Tests` — plus
  `Nordmann.LUI.Testing`, a library that holds the shared setup: the database, the corpora, the fixtures. The
  infrastructure that was copied, pasted and `<Compile Include>`-linked is in one place now. The unit lane takes
  about one second; it used to be part of a process of thirty-six seconds.
- **The map of the tests** is [`docs/testing.md`](docs/testing.md): which test holds which rule of the
  specification up. It is a guard, not a document — `Test_Landscape` fails when the map and the tree disagree.
- The pin of `Alba` is gone: no project referenced it.
- Two letters of the German transliteration had no test — the lower-case "ä" and the upper-case "Ö". The
  mutation check found them: it changed the "ä" to "a" instead of "ae" and the suite stayed green.
- A candidate of a linked index whose current text no longer matches does not count against the candidate budget any
  more: the read goes on past it, up to another budget of such rows (review of PR #16, F1).
- `Highlight` is not part of the library (owner's decision; struck, ADR-0028).
- Every index has `Check()` (on `ILuiEmbeddedIndex` and `ILuiLinkedIndex`). Inside, the catalog is taken apart (review DevEx D4, D6): no change to
  the public API besides.
- **The builder: an embedded index is the default** (ADR-0015). The builder starts with the kind: `SingleWord()`/`MultiWord()`
  return a `LuiEmbeddedIndexBuilder<long, LuiNoPayload>` — an embedded index, or with
  `LinkTo(…)` a linked one (review of PR #16, N1); the builder types and the `…<TKey>()` steps of earlier pre-release
  builds are gone, `WithKey<string>()` chooses a text key. The builder is the **parameter** of `Create` now
  ([ADR-0033](docs/adr/0033-the-read-path-opens-an-index-without-writing.md)): `lui.Create("tags", index => index.SingleWord())`
  is a whole index.
- `DropIndex` decides by the stored source and refuses a source it does not know.

- **The query does not build the typo dictionary — the application asks for it**
  ([ADR-0042](docs/adr/0042-the-query-does-not-build-the-typo-dictionary.md), #35). The dictionary was built by the
  first query that needed a correction, inside the read transaction of that query: the build takes seconds at three
  million entries, the WAL grows while it runs, and with the WAL switched off a writer that waits and the query that
  builds held each other up until the busy timeout.
  - **A query never builds the dictionary.** It asks whether one is there; if not, it answers with what the input found
    and sets `CorrectionSkipped` — as it always did while another build ran.
  - **The application asks for the build**: `WarmUpTypoDictionary()`, `RebuildTypoDictionary()`, and the writes that
    learn the new beginnings. A failed build now says so where it was asked for: the warm-up throws, instead of the
    query swallowing it.
  - **The state of the dictionary stays** `NotBuilt`, `Building`, `Current`.
  - **No change to the public API**: `WarmUpTypoDictionary()` and `RebuildTypoDictionary()` exist already, on the
    embedded and on the linked index.
  - **What an application has to do:** call `WarmUpTypoDictionary()` after it has loaded its entries, if it wants the
    correction. The sample does it — after the seed and after a fill.

- **The API shape before the first release** ([ADR-0013](docs/adr/0013-the-api-shape-before-the-first-release.md)) —
  a break on purpose, while it costs nothing:
  - A staged builder: `lui.Create(name, index => index.SingleWord().WithPayload(…).TypoTolerance())`. An index
    without a kind does not compile; the key type is checked at `WithKey<TKey>()`; a payload is optional
    (`LuiNoPayload` until `WithPayload`). `TypoTolerance(int maxEdits)` is `TypoTolerance(bool enabled = true)`.
    `Drop()` is `LuiCatalog.DropIndex(name)`.
  - Reading and writing are two interfaces: `ILuiIndex<TKey, TPayload>` (`Query`, `Search`, `Count`, the typo
    dictionary) and `ILuiEmbeddedIndex<TKey, TPayload>` (the writes). `Query(text, options)` is
    `Search(text, options = null)`.
  - `LuiEntry<TKey, TPayload>(Key, Text) { Weight, Priority, Payload }` is what an upsert stores; the short form
    `Upsert(key, text, weight, priority, transaction)` carries no payload.
  - `LuiHit`, `LuiResult` and `LuiTimings` have named `init` properties instead of positions; `LuiHit.Highlight`
    and `Highlight` are gone (struck, ADR-0028).
  - `LuiCatalogOptions` is a record with `init` properties (`CacheSizeMegabytes`, `MemoryMapMegabytes`,
    `BusyTimeout`, `WriteAheadLog`, `TimeProvider`), checked when set and bindable from configuration;
    `LuiCatalog.Open(connectionString, options)` takes it as a value. `LuiQueryOptions` checks its values when they
    are set, so `Take(0)` throws at the call.
  - Every public type lives in `Nordmann.LUI` and starts with `Lui`/`ILui`: `Priority` → `LuiPriority`,
    `IndexKind` → `LuiIndexKind`, `RankingOrder` → `LuiRankingOrder`, `PriorityRanking` → `LuiPriorityRanking`,
    `ITextSimilarity` → `ILuiSimilarity`, `Similarity` → `LuiSimilarity`, `IPayloadSerializer<T>` →
    `ILuiPayloadSerializer<T>`, `JsonPayloadSerializer<T>` → `LuiJsonPayloadSerializer<T>`.
  - `Normalizer`, `NormalizedText` and `NormalizationOptions` are internal.
  - The package no longer depends on `Microsoft.Extensions.DependencyInjection.Abstractions`,
    `Microsoft.Extensions.Hosting.Abstractions` and `Microsoft.Extensions.Logging.Abstractions`: no code used them.

[Unreleased]: https://github.com/nordmanndev/LUI/compare/v0.9.0...HEAD
[0.9.0]: https://github.com/nordmanndev/LUI/compare/v0.8.0...v0.9.0
[0.8.0]: https://github.com/nordmanndev/LUI/compare/v0.7.1...v0.8.0
[0.7.1]: https://github.com/nordmanndev/LUI/compare/v0.7.0...v0.7.1
[0.7.0]: https://github.com/nordmanndev/LUI/compare/v0.6.0...v0.7.0
[0.6.0]: https://github.com/nordmanndev/LUI/compare/v0.5.0...v0.6.0
[0.5.0]: https://github.com/nordmanndev/LUI/compare/v0.4.0...v0.5.0
[0.4.0]: https://github.com/nordmanndev/LUI/compare/v0.3.0...v0.4.0
[0.3.0]: https://github.com/nordmanndev/LUI/compare/v0.2.0...v0.3.0
[0.2.0]: https://github.com/nordmanndev/LUI/compare/v0.1.1...v0.2.0
[0.1.1]: https://github.com/nordmanndev/LUI/compare/v0.1.0...v0.1.1
[0.1.0]: https://github.com/nordmanndev/LUI/compare/v0.1.0-alpha...v0.1.0
[0.1.0-alpha]: https://github.com/nordmanndev/LUI/releases/tag/v0.1.0-alpha
