# Architecture Decision Records

This directory is LUI's changelog. Every decision that changes the public API,
the schema, the dependency set or the shape of the repository becomes an ADR
here — in the **same pull request** as the change it describes.

## The rules of the records

- **A decision is an ADR, and it is written in the pull request that makes it.** A change of the public API, of the
  schema or of the dependency set needs one — see the *Never* rules of [`AGENTS.md`](../../AGENTS.md).
- **A changed decision gets a new ADR.** A record that is superseded stays and says so; a record that is *restated* —
  the same decision, sharper — is marked in the index below.
- **A record keeps the words it was written with.** It is history: the guards of the documentation do not read it, and
  a path it names may be gone. ADR-0049 is the key to the old names of the files; the records from it on name the tree
  as it is.

The records of before 2026-11-13 were written against a specification that is
deleted ([ADR-0061](./0061-the-specification-is-deleted-and-every-section-of-it-has-a-home.md)). Every section of it
has a home — the ADR or the page that carries the same rule; the mapping is in that record. A record that names the
specification carries a note that says so.

## Format

```text
# NNNN — Title

- **Status:** Accepted | Proposed | Superseded by NNNN | Rejected
- **Date:** YYYY-MM-DD
- **Supersedes:** NNNN | —
- **Affects:** paths, files, packages

## Context
## Decision
## Consequences
```

## Status lifecycle

| Status | Meaning |
|---|---|
| `Proposed` | written, not decided — a discussion |
| `Accepted` | decided and in force |
| `Superseded by NNNN` | replaced by a later ADR — kept for the reasoning |
| `Rejected` | considered and declined — kept so it is not re-proposed |

## The topics of the index

Every decision belongs to a topic — what it is about. The column is there so that a developer finds "what was
decided about the query path" without opening 36 files.

| Topic | What it decides |
|---|---|
| `API` | the shape of the public API: the names, the types, the overloads, the promise of compatibility |
| `Storage` | the schema, the tables, the indexes, the bulk path |
| `Normalisation` | the rule that folds a text into a searchable form |
| `Query path` | the way a query runs, the ranking, the similarity |
| `Typo tolerance` | the dictionary, the correction, when it triggers |
| `Measurement` | the budgets, the benchmarks, the allocation of a query |
| `Runtime` | the host, the container, the pools, the work in the background |
| `Probe` | the checks LUI runs on its environment before it starts |
| `Packages` | what ships, and what it depends on |
| `Architecture` | how the code is put together, and where it may grow |
| `Testing` | the test tree, the map, the guards |
| `Sample` | the sample application |
| `Documentation` | where a document belongs |
| `Build` | the pipelines of the repository and the release |
| `Scope` | what is deferred, and what is out of scope |

## Index

| # | Title | Topic | Status |
|---|---|---|---|
| [0001](./0001-single-package.md) | One NuGet package instead of three | Packages | Accepted |
| [0002](./0002-library-not-an-application.md) | LUI is a library, not an application — and it stands on the rules of this repository | Architecture | Accepted (restated 2026-11-12, issue #121, ADR-0057) |
| [0003](./0003-defer-the-open-questions.md) | The nine open questions of the specification are deferred | Scope | Accepted |
| [0004](./0004-dependencies.md) | The dependency set of the library, and the deviation from the closed list | Packages | Accepted (restated 2026-11-12, issue #121, ADR-0057) |
| [0005](./0005-measured-normalisation.md) | The normalisation rule is measured, not derived | Normalisation | Accepted |
| [0006](./0006-the-single-word-index.md) | The single-word index: one rowid, three indexes, one external-content FTS5 table | Storage | Accepted |
| [0007](./0007-the-catalog-checks-the-sqlite-it-runs-on.md) | The catalog checks the SQLite it runs on | Probe | Accepted |
| [0008](./0008-the-query-path.md) | The query path: groups, a lazy similarity, and what the result reserves | Query path | Accepted |
| [0009](./0009-writes-use-prepared-statements.md) | Writes use prepared statements on one writer connection | Storage | Accepted (the writer connection superseded 2026-11-18, ADR-0070) |
| [0010](./0010-the-query-budget-at-three-million-entries.md) | The query budget of ADR-0020 does not hold at three million entries on FTS5 alone | Measurement | Accepted (owner, 2026-11-04: the budget per input length) |
| [0011](./0011-the-multi-word-index.md) | The multi-word index: one indexed column, one expression, a Dice that allocates nothing | Storage | Accepted |
| [0012](./0012-typo-tolerance.md) | Typo tolerance: SymSpell over the word beginnings, corrected when nothing stands at a word start | Typo tolerance | Accepted |
| [0013](./0013-the-api-shape-before-the-first-release.md) | The API shape before the first release: steps, one namespace, entries, named results | API | Accepted |
| [0014](./0014-seams-for-the-second-content-source.md) | Seams for the second content source: the kind and the source as strategies, one direction inside | Architecture | Accepted |
| [0015](./0015-the-linked-index-is-loosely-coupled.md) | The linked index is loosely coupled: LUI never changes the application's table on its own | Storage | Accepted |
| [0016](./0016-sync-check-rebuild.md) | Sync, check and rebuild: batches that can be run again, a merge at the end, a catalog taken apart | Storage | Accepted |
| [0017](./0017-dependency-injection-and-hosted-services.md) | Dependency injection and hosted services, in the package; stale candidates past the budget | Runtime | Accepted |
| [0018](./0018-two-packages-core-and-hosting.md) | Two packages: the core and the hosting, released together | Packages | Accepted |
| [0019](./0019-the-test-tree-three-layers-one-map.md) | The test tree: three layers and the measurement layer, one shared infrastructure, one map that is a guard | Testing | Accepted (restated 2026-11-12, issue #122, ADR-0058) |
| [0020](./0020-the-performance-budgets-measured.md) | The performance budgets of ADR-0020, measured: a corpus, a test per target, waivers with reasons | Measurement | Accepted (restated 2026-11-12, issue #122, ADR-0058) |
| [0021](./0021-a-stale-typo-dictionary-and-a-query-that-does-not-wait.md) | A stale typo dictionary, a query that does not wait, a rebuild in the background | Typo tolerance | Accepted |
| [0022](./0022-the-benchmark-results-in-the-readme.md) | The BenchmarkDotNet results: the raw data in the record, the budgets in the README — committed reports, a rendered section, a guard | Documentation | Accepted (restated 2026-11-06, issue #61, ADR-0039) |
| [0023](./0023-owned-becomes-embedded.md) | `Owned` becomes `Embedded`: the name of the content source in LUI's own table | API | Accepted |
| [0024](./0024-the-api-polish-before-the-freeze.md) | The API polish before the freeze: `AddLinkedIndex`, `entries`, `CandidateRead`, `LuiPayloadRow`, `LuiException`, a read interface that only reads | API | Accepted |
| [0025](./0025-the-typo-dictionary-only-grows.md) | The typo dictionary only grows: no `Stale`, no background rebuild, one dictionary per index | Typo tolerance | Accepted |
| [0026](./0026-the-public-api-from-0-1-0-on-grows-only-additively.md) | The public API from 0.1.0 on grows only additively: a breaking change needs a minor version, a migration note and an ADR | API | Superseded by 0069 |
| [0027](./0027-the-sample-flexdatalist-modular-client-one-fetch-boundary.md) | The sample: flexdatalist against the whole API, a modular client, one fetch boundary | Sample | Accepted (restated 2026-11-12, issue #121, ADR-0057) |
| [0028](./0028-lui-has-no-highlight-a-correction-is-shown-as-a-question.md) | LUI has no Highlight: a correction is shown as a question (#20 struck) | API | Accepted |
| [0029](./0029-the-sample-fills-its-own-bulk-indexes-on-demand.md) | The sample fills its own bulk indexes on demand: a word list, Bogus names and tags, behind a button | Sample | Accepted |
| [0030](./0030-the-similarity-measures-are-luis-own.md) | The four similarity measures are LUI's own: the runtime dependency on F23 ends | Packages | Accepted (restated 2026-11-12, issue #121, ADR-0057) |
| [0031](./0031-the-pool-displaces-instead-of-discarding.md) | The pool of the buffers displaces instead of discarding | Runtime | Accepted |
| [0032](./0032-the-allocation-of-a-query.md) | The allocation of a query: what it costs, and what it may cost | Measurement | Accepted |
| [0033](./0033-the-read-path-opens-an-index-without-writing.md) | The read path opens an index without writing: `Create()` and `Index()` in the catalog, the file that decides what may be written | API | Accepted |
| [0034](./0034-the-hosting-package-carries-only-the-dependency-injection.md) | The hosting package carries only the dependency injection: the abstractions of the host are gone | Packages | Accepted |
| [0035](./0035-the-index-knows-no-types.md) | The index knows no types: the serialiser belongs to the catalog, the type stands where the payload is used | API | Accepted (superseded in part by 0072 and 0074) |
| [0036](./0036-the-readme-the-specification-and-the-tutorial.md) | The README is the entrance, the specification the contract, the tutorial the way | Documentation | Accepted (decisions 1 and 4 superseded 2026-11-06, ADR-0039; decision 2 superseded 2026-11-13, ADR-0061; restated 2026-11-12, issue #121, ADR-0057) |
| [0037](./0037-the-papers-of-the-work-live-under-agents.md) | The papers of the work live under `.agents/`, the documentation of the library under `docs/` | Documentation | Superseded by 0087 |
| [0038](./0038-the-public-api-has-a-page-of-its-own.md) | The public API has a page of its own, and a test holds it up | Documentation | Accepted |
| [0039](./0039-the-entrance-shows-the-measurement.md) | The entrance shows the measurement, the bulk path, the kinds and the sources | Documentation | Accepted (decision 1 taken back 2026-12-29, issue #456) |
| [0040](./0040-the-budget-table-of-the-entrance-is-a-promise.md) | The budget table of the entrance is the promise of ADR-0020, and a test holds it up | Measurement | Accepted |
| [0041](./0041-the-budgets-of-16-run-on-a-schedule.md) | The budgets of ADR-0020 run on a schedule: the bytes are asserted, the times are reported | Measurement | Accepted (restated 2026-11-12, issue #122, ADR-0058; note 2026-12-29, issue #456) |
| [0042](./0042-the-query-does-not-build-the-typo-dictionary.md) | The query does not build the typo dictionary: the application asks for it | Typo tolerance | Accepted |
| [0043](./0043-the-warm-up-is-a-service-of-the-host.md) | The warm-up is a service of the host: the host asks for it, the library starts nothing | Runtime | Accepted |
| [0044](./0044-the-typed-view-over-the-untyped-index.md) | The typed view over the untyped index: `index.As<T>()` gives the payload in the type of the application | API | Accepted (superseded in part by 0074) |
| [0045](./0045-the-warm-up-tells-the-logger-of-the-host.md) | The warm-up tells the logger of the host what it did and what failed | Runtime | Accepted |
| [0046](./0046-the-busy-timeout-is-the-wait-for-a-lock.md) | The busy timeout of the catalog is the wait for a lock — not the 30 s of the provider | Storage | Accepted |
| [0047](./0047-the-pipelines-change-only-with-the-repository.md) | The pipelines change only with the repository: the SDK of `global.json`, named images, actions pinned by commit, timeouts, Dependabot | Build | Accepted |
| [0048](./0048-the-release-is-the-pull-request-gate-the-owner-and-a-key-of-one-hour.md) | The release: the gates of every pull request, the owner's approval, a key of one hour (Trusted Publishing) | Build | Accepted; the approval in the run superseded by 0090 |
| [0049](./0049-the-tests-are-sorted-by-subject-and-carry-one-suffix.md) | The tests are sorted by subject, a folder is a namespace, and every test class carries one suffix | Testing | Accepted |
| [0050](./0050-the-tests-that-read-the-clock-carry-a-trait-and-argue-their-bounds.md) | The tests that read the clock carry a trait, and argue their bounds | Testing | Accepted (restated 2026-11-12, issue #122, ADR-0058) |
| [0051](./0051-xunit-v3-run-by-vstest.md) | xUnit.net v3, run by VSTest | Testing | Accepted (restated 2026-11-12, issue #122, ADR-0058) |
| [0052](./0052-a-null-column-is-null-for-a-type-that-can-hold-it.md) | A NULL column is null for a type that can hold it | API | Accepted |
| [0053](./0053-the-first-release-is-a-prerelease.md) | The first release is a prerelease: 0.1.0-alpha | Packages | Accepted (restated 2026-11-12, issue #121, ADR-0057) |
| [0054](./0054-the-typo-distance-is-an-enumeration.md) | The typo distance is an enumeration, and it belongs to the index | Typo tolerance | Accepted |
| [0055](./0055-the-uniqueness-of-a-text-belongs-to-the-data.md) | The uniqueness of a text belongs to the data: `DistinctText` is removed | Query path | Accepted |
| [0056](./0056-the-budgets-live-in-a-file.md) | The budgets live in a file: one source, two readers | Measurement | Accepted |
| [0057](./0057-the-repository-of-a-public-library-is-english.md) | The repository of a public library is English | Documentation | Accepted |
| [0058](./0058-the-measurement-is-a-layer-of-its-own.md) | The measurement is a layer of its own: the measurements live in `tests/Nordmann.LUI.Performance.Tests`, and the scenario of a run is a file | Measurement | Accepted (restated 2026-11-12, issue #123, ADR-0059; note 2026-12-29, issue #456) |
| [0059](./0059-the-corpora-are-four-fixed-files-in-the-repository.md) | The corpora are four fixed files in the repository, not generators: `tests/TestData/corpora/`, the file name is the identity, the budget names the corpus | Measurement | Accepted (note proposed 2026-12-29, issue #457: two files) |
| [0060](./0060-the-report-names-the-hits-and-the-place-of-the-measurement.md) | The report of a measurement names the hits of every line and the record of the run: the date, the measurements per case, the machine and the journal mode; the settings of a query are axes; the lane runs weekly | Measurement | Accepted; §6 superseded by 0086 |
| [0061](./0061-the-specification-is-deleted-and-every-section-of-it-has-a-home.md) | The specification is deleted, and every one of its sections has a home: the section becomes the ADR or the page that carries the same rule | Documentation | Accepted |
| [0062](./0062-the-creation-names-the-route-create-and-createlinked.md) | The creation names the route: `Create` creates an embedded index, `CreateLinked` a linked one | API | Accepted |
| [0063](./0063-the-surface-of-0-1-0-is-the-review-of-2026-11-04-applied.md) | The surface of 0.1.0 is the review of 2026-11-04, applied: every point of the review, and the type or the member that carries it today | API | Accepted |
| [0064](./0064-the-dependency-on-symspell-stays.md) | SymSpell stays, and the contract with it is measured: the rules of the contract are a test, and the whole word list carries the numbers | Packages | Accepted (owner, 2026-11-14) |
| [0065](./0065-the-first-load-keeps-its-path-and-its-budget-is-three-minutes.md) | The first load keeps its path, and its budget is three minutes again: the lever of the issue is measured and rejected, the others are moot | Measurement | Accepted (owner, 2026-11-15) |
| [0066](./0066-the-catalogue-owns-the-connection.md) | The catalogue owns the connection: a path, and the settings are typed — LUI builds the connections, the pragmas are typed, the host takes a factory | API | Accepted (owner, 2026-11-15) |
| [0067](./0067-the-read-path-opens-a-read-only-connection.md) | The read path opens a read-only connection: the statements are prepared, the pool of the provider is the pool — no session, no pool of LUI's own | Query path | Accepted (owner, 2026-11-18; note 2026-12-07, #248) |
| [0068](./0068-three-ways-to-open-a-catalogue.md) | Three ways to open a catalogue: `Open` checks and writes nothing, `OpenOrCreate` sets the file up and sets the journal mode only in a file it creates, `OpenReadOnly` only reads — and a refused write says why | API | Accepted (owner, 2026-11-18) |
| [0069](./0069-the-freeze-of-0-1-0-is-lifted-for-0-3-0.md) | The freeze of 0.1.0 is lifted for 0.3.0 — in named places, with a migration note — and holds again from 0.3.0 on | API | Accepted (owner, 2026-11-15); §4 superseded by 0071 |
| [0070](./0070-the-catalogue-holds-no-connection.md) | The catalogue holds no connection: a write takes one from the pool of the provider and gives it back, a sync keeps one for its run — measured: a single write is slower and far inside its budget; it compiles its statement on every call, the provider keeps none | Storage | Accepted (owner, 2026-11-18; note 2026-12-07, #248) |
| [0071](./0071-the-freeze-comes-with-1-0-0.md) | The freeze comes with 1.0.0: until then the public API may change in any part — for a reason that makes it clearer, with a minor version, a migration note and an ADR, and without `[Obsolete]` bridges | API | Accepted (owner, 2026-11-20) |
| [0072](./0072-the-serializer-is-bound-to-the-payload-type-through-a-registry.md) | The serializer is bound to the payload type through a registry (`LuiPayloadRegistry`, `ILuiPayloadSerializer<T>` with a `Format`, no catch-all, no silent precedence, frozen when the catalog opens), and an embedded index stores the name and the format of its payload as compared fields | API | Accepted (owner, 2026-11-20) |
| [0073](./0073-the-index-definition-and-the-typed-handles.md) | The index definition is the single declaration of an index and the catalog hands out typed handles: the builders describe and the catalog creates, the old calls are a thin layer, the API stays synchronous also for an asynchronous source | API | Accepted (owner, 2026-11-20) |
| [0074](./0074-the-hit-carries-its-payload.md) | The hit carries its payload: a query loads the payloads of its hits with the query (`hit.Payload` is a plain value), an unreadable payload fails the query naming index, key and type, `CheckPayloads()` finds the broken entries by key, and "a payload that is never read costs nothing" is withdrawn | API | Accepted (owner, 2026-11-20) |
| [0075](./0075-the-catalog-holds-the-definitions-and-the-runtime-of-an-index.md) | The catalog holds the stored definitions and the runtime of each index, not state: the handle is thin and cached per definition (0 B, no SQL), every operation checks SQLite's schema counter on its own connection, `Create` is atomic across processes — and the SQLite schema counter and the LUI format version are named apart | API | Accepted (owner, 2026-11-20) |
| [0076](./0076-maintenance-works-by-name.md) | Maintenance works by name: `catalog.Indexes()`, `Count(name)`, `Check(name)`, `Optimize(name)` and `Rebuild(name)` (embedded only) work without the definition or the payload type of an index — the runtime is built from the stored definition, reads no payload and calls no map, meets the guards of every operation, and a missing name reloads once; `LuiIndexInfo` and `LuiIndexSource` describe an index (#273); and `catalog.Initialize()` — one explicit, synchronous start call by state, in LUI's order, dictionaries per process and one after the other, guarded by the sync lease, one failing index not stopping the others — with `NeedsInitialization`, `AddLuiOutbox` with backoff and the host pattern (#266) | API | Accepted (owner, 2026-11-20) |
| [0077](./0077-the-state-of-a-linked-index.md) | The state of a linked index is a fact of the file: `NeedsInitialSync` is a column of `lui_meta`, read from the file on every access and cleared in the transaction of a complete `Sync()`, `Create` installs and syncs nothing, `CreateTriggers()` is idempotent (None creates, Stale replaces, Current does nothing), and the linked `Sync()` works in batches — no clear at the start, removal by generation, a merge in steps, one sync at a time by a lease (#271) | API | Accepted (owner, 2026-11-20) |
| [0078](./0078-a-connection-string-is-refused-as-a-path.md) | A connection string is refused as a path: `Open`, `OpenOrCreate` and `OpenReadOnly` throw an `ArgumentException` when a part of the text names the file with `Data Source`, `DataSource` or `Filename` — before anything is created, and with a message that does not repeat the text | API | Accepted (owner, 2026-12-05) |
| [0079](./0079-a-dirty-window-is-measured-again-when-it-is-a-one-off.md) | A dirty window is measured again when it is a one-off: the rule of a measure that allocates nothing passes a clean first window of a hundred calls (0 bytes); a first window with one allocating iteration passes only when the next two windows are clean; more than one iteration fails at once | Measurement | Accepted (owner, 2026-12-06) |
| [0080](./0080-a-linked-index-reads-a-table-with-a-text-key-by-its-key.md) | A linked index reads a table with a text key by its key: `LuiLinkedIndexDefinition<string>` links a table whose primary key is one `BINARY` text column (with or without a rowid); LUI's table maps the key to a document id that an entry keeps as long as it lives, the table is read by its primary key and never by its rowid, a row whose key is `NULL`, empty or a blob is left out and counted in `KeyOutOfRange`, the `long` and `int` path is unchanged, and a `Guid` key stays refused (#267, #307) | API | Accepted (owner, 2026-12-06) |
| [0081](./0081-a-linked-sync-writes-the-search-entries-of-the-changed-rows-only.md) | A linked sync writes the search entries of the changed rows only: LUI's table of a linked index keeps the fingerprint of the text of every entry (`text_hash`, XxHash3 over the bytes of the text, `System.IO.Hashing`), a batch writes a row only when it is new or its packed rowid or fingerprint changed and keeps the others, a refresh computes the fingerprint from the bytes it read, and the LUI format goes to 3 without a migration — a file of 0.4.0 is refused (#298) | Storage | Accepted (owner, 2026-12-06) |
| [0082](./0082-the-schema-of-0-5-0-drops-what-no-statement-reads.md) | The schema of 0.5.0 drops what no statement reads: no unique index on `s_rowid` (#331), the FTS5 table of an embedded index without `_docsize` (#332), `s_norm` and `s_compact` `VIRTUAL` (#333); the format stays 3, the suffix `_rowid` stays reserved | Storage | Accepted (owner, 2026-12-07) |
| [0083](./0083-a-linked-sync-rebuilds-the-typo-dictionary-only-when-it-changed-a-row.md) | A linked sync rebuilds a built typo dictionary only when it wrote or removed a row (amends ADR-0025, point 8) | Typo tolerance | Accepted (owner, 2026-12-07) |
| [0084](./0084-the-schema-objects-of-lui-say-what-they-are.md) | The tables, columns, indexes and triggers of LUI say what they are: `search_text`, `prefix_1`, `fts_rowid`, `sync_generation`, `lui_<name>_content` / `_entries`, `_after_insert` … (#316; names only, format 3) | Storage | Accepted (owner, 2026-12-08) |
| [0085](./0085-a-query-explains-itself-on-request.md) | A query explains itself on request (`Explain()`, `LuiExplanation`: the outcome, the corrections searched, their distance); `CorrectedQuery` and `CorrectionSkipped` are `CorrectedTo` and `TypoDictionaryNotReady` (#380) | API | Accepted (owner, 2026-12-10) |
| [0086](./0086-one-long-lived-branch-main.md) | One long-lived branch, `main` (GitHub Flow): an issue branches from `main` and comes back by squash; a Feature of several pull requests has a branch of its own; a release is a pull request on `main`, then the tag; the CI runs on every pull request | Build | Accepted (owner, 2026-12-19) |
| [0087](./0087-the-decisions-live-in-docs-adr-and-agents-is-local.md) | The decisions live in `docs/adr/` and the release in `docs/release.md`; `.agents/` is a local working folder that git ignores, the CI refuses a tracked file in it, and no rule that walks the tree reads it; the plans and the state are deleted | Documentation | Accepted (owner, 2026-12-19) |
| [0088](./0088-the-build-settings-are-the-standards-files-and-lui-adds-its-own-beside-them.md) | The build settings are the standards' files: `.editorconfig` and `Directory.Build.props` are taken with the sync, and only `<Version>` differs; LUI's own settings live in `.globalconfig`, the `.editorconfig` files of the tests and `Directory.Build.targets`; Meziantou is referenced once; every project restores with a committed lock file, the CI in locked mode | Build | Accepted (owner, 2026-12-19) |
| [0089](./0089-the-compiler-checks-the-public-api-and-the-solution-is-nordmann-lui-slnx.md) | The compiler checks the public API: both packages carry `PublicAPI.Shipped.txt` (the API of 0.6.0) and `PublicAPI.Unshipped.txt`, a change fails the build until the file says it, and the release moves the lines; the tests keep what the files do not record; the solution is `Nordmann.LUI.slnx` | Build | Accepted (owner, 2026-12-19; note proposed 2026-12-29, issue #406: seven more rules) |
| [0090](./0090-the-tag-is-the-owners-approval-of-a-release.md) | The tag is the owner's approval of a release: the push to nuget.org follows the gates with no approval in the run; the environment `nuget` stays, without a required reviewer, because the policy on nuget.org names it | Build | Accepted (owner, 2026-12-20) |
| [0091](./0091-lui-folds-the-noncharacters-itself.md) | LUI folds the noncharacters U+FFFE and U+FFFF to U+FFFD itself, on both sides, and the probe does not ask for them: SQLite 3.53 and 3.54 differ on them, the fingerprint of the fold table stays (amends ADR-0005, ADR-0007 and ADR-0081) | Normalisation | Accepted (owner, 2026-12-22) |
| [0092](./0092-the-write-lock-of-a-process-has-the-limit-of-the-busy-timeout.md) | A write of LUI's own waits for another write of its process no longer than the busy timeout, and gives up with the `SQLITE_BUSY` of a busy file, before its transaction begins | Storage | Accepted (owner, 2026-12-23) |
| [0093](./0093-an-embedded-index-is-merged-in-steps.md) | An embedded index is merged in steps of 1,024 pages, each in a transaction of its own, at the end of every sync that changed something and in `Optimize()`: a segment more costs every query about a sixth of its median, one `optimize` held the write lock and filled the log for the whole search index (amends ADR-0016) | Storage | Accepted (owner, 2026-12-23) |
| [0094](./0094-update-weight-many-changes-the-weights-of-many-entries-in-one-transaction.md) | `UpdateWeightMany` changes the weights of many entries of an embedded index in one transaction: pairs of key and weight, each handled as `UpdateWeight` handles one, the number of pairs that named an entry as the answer. It saves the transaction of each change (a third of the time, a sixth to a hundredth of the log), not the segments of the search index | API | Accepted (owner, 2026-12-24) |
| [0095](./0095-the-reach-of-the-typo-tolerance-is-a-setting-of-the-index.md) | How far into a word a typo is corrected is a setting of the index, `LuiTypoReach`, with the steps ten, twelve and fifteen letters: beside the distance on the three builders, part of the stored definition unless it is the default of ten, and another reach is another definition | API | Accepted (owner, 2026-12-27) |
