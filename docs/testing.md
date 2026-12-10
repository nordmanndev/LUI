# The test landscape

> Which test proves what. The behaviour of the library is written down in the
> decisions; this file says which test holds which part of it up — so that a
> change to a rule can be answered in one minute, without reading thirty test
> files.

**The map is a guard, not a document.** The architecture test
[`TestLandscapeTests.cs`](../tests/Nordmann.LUI.Architecture.Tests/TestLandscapeTests.cs)
reads this file and the tree, and fails when they disagree: a test file that
is not listed here, a row that points at a file that does not exist, a layer
that does not match the project the file lives in. A map that rots is worse
than no map — it sends the reader to a test that no longer proves the rule.

The **why** of the tests is a chapter of its own: [the testing
strategy](./testing-strategy.md) — the layers, the techniques and their
reason, what is deliberately not done, and what a new test brings with it.

---

## The four layers

The test pyramid has three layers: unit, architecture, integration. LUI has
three test projects, one per layer, plus the shared infrastructure they all
build on — and the sample application has a test project of its own, beside it.
The fourth row of the table is the measurement layer: it stands beside the
pyramid, not in it (a measurement is not a test of behaviour), and it is a
project of the tree like the three others (ADR-0058).

| Project | What it holds | How long it takes | Needs a database |
|---|---|---|---|
| [`Nordmann.LUI.Unit.Tests`](../tests/Nordmann.LUI.Unit.Tests) | the rules of the library on their own — the normalisation, the word start, the similarity, the FTS5 expression | **seconds** | no |
| [`Nordmann.LUI.Integration.Tests`](../tests/Nordmann.LUI.Integration.Tests) | the library against a real SQLite file — the schema, the writes, the query, the sync | **a minute** | yes, one file per test |
| [`Nordmann.LUI.Architecture.Tests`](../tests/Nordmann.LUI.Architecture.Tests) | the shape of the repository and of the public API | **seconds** | no |
| [`Nordmann.LUI.Performance.Tests`](../tests/Nordmann.LUI.Performance.Tests) | **the measurements** — the numbers of [`docs/benchmarks.md`](./benchmarks.md), and nothing else. A layer of its own, because a measurement is not a test of behaviour (ADR-0058) | minutes — and only when somebody runs it | yes, one file per measurement |
| [`Lui.Sample.Tests`](../samples/Lui.Sample.Tests) | the sample application against its API, on a real Kestrel — beside the sample, not among the tests of the library | **seconds** | yes, one file per test class |
| [`Nordmann.LUI.Testing`](../tests/Nordmann.LUI.Testing) | the shared infrastructure — the database, the corpora, the fixtures, the budgets of the repository. No tests of its own. | — | — |

**The unit layer is the fast one.** It is where a change to a rule is proved:
no file, no connection, no schema — a rule and its table. Everything that needs
SQLite is in the integration layer, because SQLite *is* the behaviour under
test there.

## The gates

Some tests do not run in an ordinary test run. They are not skipped silently —
the reason is in the report.

| Gate | What it switches | Who sets it |
|---|---|---|
| the **scenario file** [`performance.scenario.json`](../tests/Nordmann.LUI.Performance.Tests/performance.scenario.json) | the scenario of a measurement run: the prefix length of the corpus, the batch, the minimum weight, the optimization, the machine of the run, the database to keep | a person, on purpose, or the lane, which writes the file before it measures (ADR-0058, ADR-0059) |
| `LUI_WORDLIST` | where the full word list is | a person, on purpose |
| `LUI_ALLOCATION_PROBE` | whether the probe of the measured window runs — the probe is armed, not run once: the allocation happened once, in one run, out of many | the lane of the probe alone — a dispatch of `ci.yml` with the input `allocation_probe=1` (issue #134) |

**The gates are dynamic skips** (xUnit.net v3, ADR-0051): `[FullWordListFact]` asks
whether the whole word list is there when the test is about to run, not when
the tests are found, and a skipped test says why in the report. The measurements
have no attribute at all any more: they have a layer of their own, and the
layer is the gate (ADR-0058).

**A skipped test that reports itself as passed proves nothing.** The full-word-list
parity is skipped — and says so — when the list is missing, rather than
returning green. The lane of the parity fetches the list before it runs the
test — on every pull request, and in the release, which calls it — and the fetch
is the guard: it checks the 685,829 lines and fails loudly (ADR-0058, D19).

### The lanes of the CI

The lanes of [`ci.yml`](../.github/workflows/ci.yml) are the map above, spread over the runners — and the lane of the
schedule is a lane of its own ([`performance.yml`](../.github/workflows/performance.yml)). Every job sets itself up the
same way ([`.github/actions/setup`](../.github/actions/setup/action.yml): the SDK of [`global.json`](../global.json), the
cache of the packages, the restore), runs on a named image, has a timeout, and stops a test that hangs for ten minutes
with a full dump that is uploaded with the results (ADR-0047, guarded by `WorkflowRulesTests`).

| Lane | What it runs | What it is there for |
|---|---|---|
| Workflows · actionlint | `actionlint` over every workflow (the release, the budgets, this one) | `publish.yml` runs only on a tag — a mistake in it is found on the pull request, not at the release (ADR-0048) |
| Format | `dotnet format --verify-no-changes` | on its own and first: a format error is reported in a minute, not after every test |
| Build · Test | the three layers, the tests of the sample, the client of the sample | the whole tree, on every pull request |
| The normalisation parity over the whole word list | the one test of `NormalizationParityTests` that needs the full list (685,829 words) | the rule of ADR-0005 exists twice — as SQL and as C#; the rest of the layer runs in *Build · Test*, nothing twice |
| The probe of the measured window | the unit lane with the probe armed, and no other lane | the allocation of the measure landed inside a measured window once, in one run, out of many: the probe names the iteration that allocated, and the number of the runs is part of the evidence (issue #134) |
| The guards bite | the mutation check, in four shards side by side (`--shard i/4`), and one job of that name that waits for all four | a green test proves nothing until it has been seen red (ADR-0019) — and every mutation says how it must be caught: by its test (`expect_caught`), by the build with a named error where the toolchain is the guard on purpose (`expect_refused`), or by the command itself where the guard is a command and not a test — the tutorial check (`expect_command_caught`, issue #128). A mutation that the build refuses although a test was meant fails the check (issue #73) |
| Package · Smoke test | the packed library in a throwaway application, beside the other jobs, the C# blocks of the tutorial compiled and run against the library, and the self-test of the naming of a failing test | the README's code is part of the test — and so is the code of the tutorial: a block that names an API the library does not have fails the lane ([`tools/tutorial-check.py`](../tools/tutorial-check.py), issue #128). And the procedure of the run under load has to name the test that failed ([`tools/load-run.sh`](../tools/load-run.sh), issue #154) |
| **Windows** | the three layers and the tests of the sample on `windows-2025` | the paths, the pragmas and the case of the file names — the platform where a path is a promise (issue #67) |
| **Publish** (a tag `v*`) | the tag against `Directory.Build.props` and `main`, then **every lane above** (it calls `ci.yml`), then — after the owner's approval — the push with a key of one hour (Trusted Publishing) | a release passes exactly the gates of a pull request, and stores no key (ADR-0048) |
| Performance (every night, by hand) | the budgets of the file — the targets of ADR-0020, in the file of ADR-0056 | a time belongs to the machine it was measured on; a size is the same everywhere (ADR-0041) |

Dependabot ([`.github/dependabot.yml`](../.github/dependabot.yml)) moves the pins — the actions, the packages, the SDK —
weekly, each as a pull request through every lane above.

---

## Unit — the rules on their own

The folders are the subjects of the library (`Text/`, `Similarity/`, …), and the folder of a file is its namespace —
as in the library (`NamespaceConventionTests`). `Support/` holds the types the tests of several subjects share.

### Text

| Test file | Layer | Proves | The rule |
|---|---|---|
| [`NormalizerTests`](../tests/Nordmann.LUI.Unit.Tests/Text/NormalizerTests.cs) | Unit | the search form and the compact form of a text; the German transliteration, on and off; the separators | ADR-0005 |
| [`WordStartTests`](../tests/Nordmann.LUI.Unit.Tests/Text/WordStartTests.cs) | Unit | the word-start table — every row of it, and the hashtag and the hyphen | ADR-0008 |
| [`SearchFormParityTests`](../tests/Nordmann.LUI.Unit.Tests/Text/SearchFormParityTests.cs) | Unit | the search form in the buffer and as a string: the same form — the ranking measures in the buffer | issue #30, ADR-0032 |

### Similarity

| Test file | Layer | Proves | The rule |
|---|---|---|
| [`SimilarityTests`](../tests/Nordmann.LUI.Unit.Tests/Similarity/SimilarityTests.cs) | Unit | the four measures: identical texts (two empty ones included), unrelated texts, the range, the thread safety | ADR-0030, issue #107 |
| [`JaroWinklerEquivalenceTests`](../tests/Nordmann.LUI.Unit.Tests/Similarity/JaroWinklerEquivalenceTests.cs) | Unit | LUI's own Jaro-Winkler against the library it replaces: the same number for known pairs, 10,000 random pairs, the lengths 0 … 12 — without a tolerance —, and no allocation — a clean window by the rule of `CleanWindow` | issue #30, ADR-0032, ADR-0079 |
| [`DamerauEquivalenceTests`](../tests/Nordmann.LUI.Unit.Tests/Similarity/DamerauEquivalenceTests.cs) | Unit | LUI's own Damerau-Levenshtein against the library it replaces: the same number, without a tolerance, and no allocation — a clean window by the rule of `CleanWindow` | issue #30, ADR-0030, ADR-0079 |
| [`DamerauAllocationTests`](../tests/Nordmann.LUI.Unit.Tests/Similarity/DamerauAllocationTests.cs) | Unit | the probe of the measured window: the report of a dirty window names the iteration that allocated and the amount — and, when the probe is armed, a hundred windows of the shape of the window of the rule are measured one iteration at a time | issue #134, ADR-0032 |
| [`CleanWindowTests`](../tests/Nordmann.LUI.Unit.Tests/Similarity/CleanWindowTests.cs) | Unit | the rule of the clean window, decided on windows that are written down (a one-off of the runtime cannot change them): a clean first window passes, a one-off of one iteration passes when the next two windows are clean, an allocation of every call and two allocating iterations fail in the first window, an allocation once in every window and one that comes back within two hundred calls fail — and, measured for real, a call that allocates every time fails | issue #285, ADR-0079 |
| [`LevenshteinEquivalenceTests`](../tests/Nordmann.LUI.Unit.Tests/Similarity/LevenshteinEquivalenceTests.cs) | Unit | LUI's own Levenshtein against the library it replaces: the same number, without a tolerance, and no allocation — a clean window by the rule of `CleanWindow` | issue #30, ADR-0030, ADR-0079 |
| [`NgramDiceEquivalenceTests`](../tests/Nordmann.LUI.Unit.Tests/Similarity/NgramDiceEquivalenceTests.cs) | Unit | LUI's own N-gram Dice gives the same number as the library it replaces, without allocating | ADR-0011 |

### Keys, payload, querying, typos, package

| Test file | Layer | Proves | The rule |
|---|---|---|
| [`KeyCodecTests`](../tests/Nordmann.LUI.Unit.Tests/Keys/KeyCodecTests.cs) | Unit | the key between the application and the file: the stored text, the `int` key in its range (a stored key outside it is a `LuiKeyException`), a `Guid` key in the canonical lower case `D` form (a text that is no GUID refused), a stored key that does not convert (`long`, `int`, `Guid`) failing with a `LuiKeyException` that names the index and the key, the names of the four key types the files carry, a name that is none of them | ADR-0035, ADR-0073, #270, #268 |
| [`LinkedKeyTests`](../tests/Nordmann.LUI.Unit.Tests/Keys/LinkedKeyTests.cs) | Unit | the key of a linked index as the sync and the refresh hold it: a number or a text, the value of its parameter, the form a check shows, and the equality a key that comes twice is counted with | issue #267 |
| [`KeyConversionTests`](../tests/Nordmann.LUI.Unit.Tests/Keys/KeyConversionTests.cs) | Unit | the key between the handles and the file (it replaced the tests of the key struct of 0.3.0): a number becomes its invariant text and comes back, a text is itself and is compared ordinally, the type argument is the key type, a stored text that is no key of the type is a `LuiKeyException` | ADR-0035, ADR-0073, issue #268 |
| [`LuiPayloadSerializerTests`](../tests/Nordmann.LUI.Unit.Tests/Payload/LuiPayloadSerializerTests.cs) | Unit | the JSON serializer of a payload type, `Json<T>(context)`: the round trip, the UTF-8, the null colour, the bytes of the context, a type missing from the context a `LuiConfigurationException` naming both, the strict reading (a type of another shape refused, a missing constructor parameter refused, a type with every member and optional ones besides read), the refused JSON null, the format `json-strict-v1` | ADR-0013, ADR-0035, ADR-0072 |
| [`LuiPayloadRegistryTests`](../tests/Nordmann.LUI.Unit.Tests/Payload/LuiPayloadRegistryTests.cs) | Unit | the payload registry: it returns the serializer of a type (the format, the stable name); `Use<T>` wins over a context whatever the order; a second `Use<T>` of a type throws at the registration; two contexts that know a type throw naming both, and a type only one knows resolves; a type no registration knows names the definition, the type and how to register it; a failure is kept and thrown anew on every use; the lookup of a type happens once; `object`, an interface and an abstract class are no payload type, also with a context that answers for `object`; a context that throws is a kept failure, a new exception per use naming the definition; a change after the freeze has no effect; a null serializer, an empty format; registration from many threads | ADR-0072, issue #260 |
| [`PayloadTypeNameTests`](../tests/Nordmann.LUI.Unit.Tests/Payload/PayloadTypeNameTests.cs) | Unit | the stable name of a payload type: `[LuiPayloadName]` survives a rename and a move, and keeps the type arguments of a generic type; the computed name of a non-generic, nested, generic, nullable and array type (a theory) without assembly, version or key; the same name from two dynamic assemblies of different versions; an attribute without a name names the type | ADR-0072, issue #260 |
| [`MultiWordExpressionTests`](../tests/Nordmann.LUI.Unit.Tests/Querying/MultiWordExpressionTests.cs) | Unit | the FTS5 expression: the words ANDed, the quoting, the input never copied into the expression raw | ADR-0008 |
| [`HitParameterNameTests`](../tests/Nordmann.LUI.Unit.Tests/Querying/HitParameterNameTests.cs) | Unit | the names of the parameters of the hits statement (`$d0` … `$d999`) are made once: the same instance every time, one for every hit up to the limit and none beyond it | ADR-0032, #336 |
| [`RankingTests`](../tests/Nordmann.LUI.Unit.Tests/Querying/RankingTests.cs) | Unit | the ranking in groups, and the lazy similarity — the promise that a group that cannot reach the hits costs nothing | ADR-0008 |
| [`TypoDictionaryStateTests`](../tests/Nordmann.LUI.Unit.Tests/Typos/TypoDictionaryStateTests.cs) | Unit | the states of the typo dictionary — not built, being built, current —, that it only grows, that every index has its own, that a dictionary which forgives nothing is never built, and that a query's build does not wait behind another one | ADR-0021, ADR-0025, ADR-0054 |
| [`PackageIdentityTests`](../tests/Nordmann.LUI.Unit.Tests/Package/PackageIdentityTests.cs) | Unit | the package identity and the dependency set of the compiled assembly | ADR-0004 |

### Budgets

| Test file | Layer | Proves | The rule |
|---|---|---|---|
| [`BudgetMachineTests`](../tests/Nordmann.LUI.Unit.Tests/Budgets/BudgetMachineTests.cs) | Unit | the two kinds of target: a time belongs to the machine it was measured on and is reported elsewhere; a size is the same everywhere and is asserted; a run never builds more than the scenario of its target — the size of the scenario only makes it smaller | ADR-0020, ADR-0041, ADR-0056, ADR-0058, issue #99 |

### Corpora

| Test file | Layer | Proves | The rule |
|---|---|---|---|
| [`CorpusFileTests`](../tests/Nordmann.LUI.Unit.Tests/Corpora/CorpusFileTests.cs) | Unit | the corpora of the repository: four of them, each with more than 100,000 entries; the header names the source, the licence, the snapshot and the kind; a title that begins with `#` is an entry and not a comment; the weight of a place is its population; a prefix is sorted by the hash of its text and holds words beyond the letter f; the derived weight follows the rule of ADR-0059; the format that the header names is checked against the columns of the entries | ADR-0059, issue #123 |

## Integration — the library against SQLite

Sorted by subject, a folder per subject — and the folder is the namespace. A test lives with the behaviour it proves,
not with the review that found it: where a test came from is a comment above it (`// review of pull request 6, B1: …`).
`Support/` holds the attributes that gate a test on its input; `Performance/` holds the measurements and what they need.

### Catalog

| Test file | Layer | Proves | The rule |
|---|---|---|
| [`CatalogTests`](../tests/Nordmann.LUI.Integration.Tests/Catalog/CatalogTests.cs) | Integration | opening a catalog, the meta table, the journal mode (WAL only in a file LUI creates; a file that is there keeps its mode), `Open` refusing a missing file, the SQLite version, the names, the lifetime, the clock, the disposal while a query runs; the options of the catalog that check themselves and reach the connections; the exceptions of the library that are caught as one; a dropped index | docs/api.md, ADR-0046, ADR-0013, ADR-0024, review of PR #6 |
| [`IndexBuilderTests`](../tests/Nordmann.LUI.Integration.Tests/Catalog/IndexBuilderTests.cs) | Integration | the description of an index: a kind of key that is not defined fails where it is chosen, a payload keeps the settings made before it, every step keeps every setting | ADR-0013, ADR-0033, #40 |
| [`IndexDefinitionTests`](../tests/Nordmann.LUI.Integration.Tests/Catalog/IndexDefinitionTests.cs) | Integration | the index definition as the single declaration of an index: `Index(definition)` returns the handle of its source, `Create(definition)` creates or opens and compares the stored definition (a mismatch names the fields), `Create(a, b, c)` is all or nothing and refuses a duplicate name before it writes, a linked `Create` syncs nothing and installs no triggers, the similarity is no part of the comparison and every other field is, the builders create nothing and take no key kind, an invalid definition throws a `LuiConfigurationException` on first use and not in the initializer of its field, the builder function runs once under concurrent first use, a handle of a dropped index throws `LuiIndexNotFoundException` and of a disposed catalog `ObjectDisposedException` | ADR-0073, #261 |
| [`KeyTypeTests`](../tests/Nordmann.LUI.Integration.Tests/Catalog/KeyTypeTests.cs) | Integration | the key types of a definition: embedded keys of `long`, `int`, `string` and `Guid` round-trip (and `hit.Key` has the type of the definition), the stored definition names the exact key type, a `Guid` key is stored in the canonical lower case form, a `string` definition opens an index with text keys, a handle of a dropped `int` or `Guid` index throws `LuiIndexNotFoundException` also with a transaction of the application, a linked `int` index works and leaves the keys outside the `int` range out of `Sync`, `Refresh` and the triggers and counts them in `KeyOutOfRange`, another key type is another definition (a mismatch naming `keyType`, `int` against `long` included, a batch all or none), a key type that is none of the four is a `LuiConfigurationException` naming the definition and the allowed types — a new exception on every use —, a `string` key on a linked definition is allowed (ADR-0080) and `Guid` on one names the way with `string` keys and #307, a damaged stored key fails the read with a `LuiKeyException`, a null string key is refused at every entry point with an `ArgumentNullException` naming `key` | ADR-0073, #270 |
| [`FormatVersionTests`](../tests/Nordmann.LUI.Integration.Tests/Catalog/FormatVersionTests.cs) | Integration | the LUI format version (and the column of the state of a linked index, #272): a new index is written in format 3, a file of format 1 (0.3.0), of format 2 (0.4.0, also of its early builds) or of a newer format is rejected when the catalog is opened — `Open`, `OpenReadOnly` and `OpenOrCreate` — with a `LuiFormatException` and the message of the issue, nothing is written, a catalog without an index has no format to reject, an index that changes under an open catalog keeps its own check | ADR-0073, #270, ADR-0081 |
| [`InitializeTests`](../tests/Nordmann.LUI.Integration.Tests/Catalog/InitializeTests.cs) | Integration | `catalog.Initialize()`, the one explicit start call: with the defaults it brings a linked, a typo-tolerant and a plain index to ready with exactly the steps their state needs, announced in LUI's order — the triggers of every linked index, then the first syncs, the outbox, the dictionaries last — and across the indexes, not index by index; a row written between the triggers and the sync is not lost; a second call does nothing (no step is announced, no sync runs) and a new process builds only its own dictionaries; each option switches its step off and leaves the need standing; `Indexes` limits the run and a definition of a missing index throws before any step; without a list every stored index is initialized; a failing index (the table of the application is gone) does not stop the others, its later steps are skipped and the `LuiInitializeException` carries the report, the error of each index by name and the failing step; a run cancelled during a sync keeps what it finished and the next call continues by state; the dictionaries are built one after the other (the build is observed from inside the read of its texts); a dictionary of a linked index waits for its sync, and for every file step of its index — also one that an option switched off; a read-only catalog builds the dictionaries and reports the file steps as needs without failing; without `Initialize()` a typo-tolerant index reports `TypoDictionary`, a linked index `InitialSync \| Triggers`, and a query or a handle starts nothing; `NeedsInitialization` is read from the file (the triggers, stale triggers, the flag, a lease that is held or expired) and its text is readable; a sync that another process runs is skipped, reported and blocks that index's dictionary | ADR-0076, ADR-0077, #266 |
| [`ReadPathTests`](../tests/Nordmann.LUI.Integration.Tests/Catalog/ReadPathTests.cs) | Integration | the read path: an index that is opened and not created — the index that is not there, a foreign schema version, a foreign folding, nothing written, no write lock, a read-only file, the key type of the definition and the file that decides whether it fits, a key type that is not the stored one, the payload read by the serializer of the registry of the catalog that opens the file, a payload that cannot be read as its type, a payload of another shape, whatever a serializer of the application throws, the definition of an older version and of an unknown key type, an index opened as what it is, a linked index with a payload | ADR-0033, ADR-0035, ADR-0073, issues #56, #58, #268 |
| [`PoolIsolationTests`](../tests/Nordmann.LUI.Integration.Tests/Catalog/PoolIsolationTests.cs) | Integration | a test closes the connections of its own file and of no other: `TestDatabase.ClearPool` closes the plain connections and the ones of a catalog on the file (opened with `OpenOrCreate` or `Open`), so the last one checkpoints and removes the log, and it leaves the connections and the log of another file alone | issue #311, ADR-0067 |
| [`ReadOnlyCatalogTests`](../tests/Nordmann.LUI.Integration.Tests/Catalog/ReadOnlyCatalogTests.cs) | Integration | the catalog on a file that may not be written: it reads and searches, it writes nothing, and every write is refused with a `LuiReadOnlyException` | ADR-0033, issue #56 |
| [`PragmasTests`](../tests/Nordmann.LUI.Integration.Tests/Catalog/PragmasTests.cs) | Integration | the settings of the connections (ADR-0066): the busy timeout, the synchronous and the cache size are read back on a connection of the writes and on the connection of the read path, the pragma statement names the three of them and no journal mode, and a value out of its bounds is refused when the catalog is opened — before a connection is opened, so no file is created | ADR-0066, issue #169 |
| [`OpenWaysTests`](../tests/Nordmann.LUI.Integration.Tests/Catalog/OpenWaysTests.cs) | Integration | the three ways to open a catalogue (ADR-0068): `Open` writes nothing and refuses a foreign file, `OpenOrCreate` sets the file up and keeps the mode of the application's database, `OpenReadOnly` only reads, and a write that SQLite refuses is a `LuiReadOnlyException` that names the reason | ADR-0068, issue #171 |
| [`OneFileTests`](../tests/Nordmann.LUI.Integration.Tests/Catalog/OneFileTests.cs) | Integration | a catalogue is one file: an embedded and a linked index answer in it beside the table of the application; the journal mode is the one of ADR-0066 and ADR-0068 in either order of the application and LUI, and a later `Open` writes nothing and does not change it | issue #183, ADR-0066, ADR-0068 |
| [`WriteAllocationTests`](../tests/Nordmann.LUI.Integration.Tests/Catalog/WriteAllocationTests.cs) | Integration | a write takes a connection of the pool and does not apply the pragmas of the catalogue again: the allocation of `UpdateWeight` and `Upsert` is bounded (0.2.0: 422 / 869 B; 0.4.0: the bounds include the definition check of the typed handle, about 1.5 KB), and a connection that comes out of the pool has the busy timeout, the synchronous mode and the cache of its catalogue | issue #237, ADR-0070 |
| [`ThinHandleTests`](../tests/Nordmann.LUI.Integration.Tests/Catalog/ThinHandleTests.cs) | Integration | the handle is thin and the runtime lives in the catalog: after the first call `catalog.Index(definition)` allocates 0 B and creates no `SqliteCommand` — for the four kinds of definition —, also the first call after `Open` (the stored definitions are read once, when the catalog is opened), it returns the same handle instance for the same definition object (and `Create` the same one), a handle per request allocates as a held handle, an unknown name reloads the definitions once and is remembered until the SQLite schema counter changes, a change of the schema reloads once at the next operation, every operation reads the schema counter before its first statement, a handle of an index that this catalog dropped stays dropped (and the next index of the name has its own handle and typo dictionary), the first calls of one definition at once give one handle, and the operations of four readers run while the schema of the file changes under them | ADR-0075, #265 |
| [`SchemaCounterTests`](../tests/Nordmann.LUI.Integration.Tests/Catalog/SchemaCounterTests.cs) | Integration | SQLite's schema counter (`PRAGMA schema_version`, not the LUI format version): it changes when a table, an index or a trigger is created or dropped and not when content is written, it is read on a read-only connection and inside a transaction, and two connections of one file read the same value | ADR-0075, #265 |
| [`RuntimeLifetimeTests`](../tests/Nordmann.LUI.Integration.Tests/Catalog/RuntimeLifetimeTests.cs) | Integration | what the catalog keeps for a definition dies with the definition object: two thousand short-lived definitions with their own similarity or a capturing payload map leave no handle and no runtime behind, a runtime that another catalog made stale (the index created again with another definition) is not kept, and two definition objects of one index each use the similarity they declare | ADR-0075, #265 |
| [`GuardTests`](../tests/Nordmann.LUI.Integration.Tests/Catalog/GuardTests.cs) | Integration | what the guard of a handle remembers: a failure of another LUI format is kept and reloads nothing again, a transaction of another database is refused before its schema counter is looked at, a counter read inside a transaction of the application is not published to the other handles (it may be rolled back) and is trusted only inside that transaction, and a read that pinned its snapshot between a drop and a create ends in the proper exception, and a row of `lui_meta` edited without a change of the schema is the limit the counter does not see | ADR-0075, #265 |
| [`ReadConnectionTests`](../tests/Nordmann.LUI.Integration.Tests/Catalog/ReadConnectionTests.cs) | Integration | the connection of the read path (ADR-0067): read-only whichever way the catalogue was opened, refused by SQLite and not by a convention, the three pragmas without a journal mode, no transaction left open in the pool, a file that may not be written answers a query, and the catalogue holds no connection (ADR-0070), the read path no pool and no dictionary of statements | ADR-0067, issue #170 |
| [`PathTests`](../tests/Nordmann.LUI.Integration.Tests/Catalog/PathTests.cs) | Integration | the path of the file (ADR-0066): a bare path opens the catalogue, a path that is no file path is refused — a connection string too, in every way to open, and no file with its name is created; the message does not repeat the string; a file name with an equals sign is a path —, and the connections LUI builds pool and keep their cache private | ADR-0066, ADR-0078, issues #169, #233 |

### Embedded

| Test file | Layer | Proves | The rule |
|---|---|---|
| [`EmbeddedIndexTests`](../tests/Nordmann.LUI.Integration.Tests/Embedded/EmbeddedIndexTests.cs) | Integration | the schema and the definition of an embedded index: what `Create()` makes, the definition in the meta table, an index that is not the one asked for (another definition, another key, another fold table), the drop, the independence of two indexes, a new catalog on the same file, no unique index on the packed rowid and `Count`, `Check`, `Optimize` and `Rebuild` without it, no `_docsize` table (`columnsize = 0`), the text columns that are computed and not stored, and a drop that leaves nothing behind | ADR-0006, ADR-0011, ADR-0082, docs/api.md |
| [`EmbeddedWriteTests`](../tests/Nordmann.LUI.Integration.Tests/Embedded/EmbeddedWriteTests.cs) | Integration | the writes: the entry that checks its values, the upsert that replaces the whole entry, the updates, the removal, the transaction of the application and the refusal of another database's, the end of the document ids; a write that changes nothing leaves the search index alone | ADR-0006, ADR-0035, ADR-0016, ADR-0013, review of PR #6 |
| [`EmbeddedPayloadTests`](../tests/Nordmann.LUI.Integration.Tests/Embedded/EmbeddedPayloadTests.cs) | Integration | the payload: a type the registry does not know and a catalog without a registry refuse the index when it is created, the payloads of the hits are read with the query and those of the candidates are not, two hits of the same entry are equal, a value type as a payload | ADR-0046, ADR-0035, ADR-0072, ADR-0074, review of PR #6 |
| [`EmbeddedBatchTests`](../tests/Nordmann.LUI.Integration.Tests/Embedded/EmbeddedBatchTests.cs) | Integration | the batch: every entry written and counted, the last of a key that comes twice, all or nothing in its own transaction, a cancelled batch, the transaction of the application, the typo dictionary taught as by a single upsert, a batch beside the writes of other indexes | ADR-0016, ADR-0013 |
| [`TypedHandleTests`](../tests/Nordmann.LUI.Integration.Tests/Embedded/TypedHandleTests.cs) | Integration | the typed handles of a definition with `long` keys: write and search through `LuiEmbeddedIndex<long>`, the fluent `LuiQuery<long>`, `hit.Key` is a `long`, the entry checks itself, the two handles see the same index, `Sync` of an asynchronous source returns the report of the same entries (the API stays synchronous), and the linked handle syncs, refreshes and reports its triggers | ADR-0073, #261 |
| [`TypedPayloadHandleTests`](../tests/Nordmann.LUI.Integration.Tests/Embedded/TypedPayloadHandleTests.cs) | Integration | the payload variant of the embedded definition and handle: `Index(definition)` returns `LuiEmbeddedIndex<long, TPayload>`, typed writes (`Upsert`, `UpsertMany`, `Sync` of both kinds of source) store the payload, read back through the handle that `Index(definition)` returns; a `null` payload throws and `entry with { … }` cannot set one; with an `int` payload `Upsert(1, "x", 5)` writes the payload 5, never a weight; a payload definition on a catalog without a registry is refused at `Create`/`Index` before anything is written — the maintenance by name (`Count`, `Check`) of an index that is there needs no serializer; a payload definition and one without payload are two definitions (ADR-0072); an invalid payload definition names itself; a dropped index and a disposed catalog, also with a transaction of the application | ADR-0073, #269, ADR-0072 |
| [`PayloadFingerprintTests`](../tests/Nordmann.LUI.Integration.Tests/Embedded/PayloadFingerprintTests.cs) | Integration | the payload registry on the catalog and the fingerprint of an embedded payload index: an unregistered type, a catalog without a registry and two contexts that know a type are a `LuiConfigurationException` naming the definition at `Create` and at `Index` (a batch writes nothing); a registry changed after the open has no effect; the registry is the only way to serialize (`LuiCatalogOptions` has no second serializer option); two formats in one catalog, each index read with the serializer of its type; the type name and the format are stored; another type, another format, an index with and without a payload type are mismatches that name what differs (with the `[LuiPayloadName]` hint); the attribute name survives a rename; a stale handle of an index created again in another format throws; a linked payload index needs no registry and stores neither; the read path resolves through the registry; an unreadable payload stays a `LuiPayloadException`; the serializer is looked up once; `object`, an interface and an abstract class are refused for an embedded and a linked definition; a definition without a payload type does not open an index that stores a format | ADR-0072, issue #260 |
| [`SchemaGoldenTests`](../tests/Nordmann.LUI.Integration.Tests/Embedded/SchemaGoldenTests.cs) | Integration | the schema of an embedded index is the golden one — byte for byte | ADR-0014, ADR-0015 |
| [`RowIdTests`](../tests/Nordmann.LUI.Integration.Tests/Embedded/RowIdTests.cs) | Integration | the rowid carries the priority and the weight — and the SQL and the C# agree on it | ADR-0006 |

### Linked

The files of the linked index share one table of the application ([`LinkedTable`](../tests/Nordmann.LUI.Integration.Tests/Linked/LinkedTable.cs)).

| Test file | Layer | Proves | The rule |
|---|---|---|
| [`LinkedIndexTests`](../tests/Nordmann.LUI.Integration.Tests/Linked/LinkedIndexTests.cs) | Integration | a linked index over the table of the application: the table is not touched, the text is not stored twice, a table that is not what the link says, the names, the drop, another column is another definition, a column renamed under the index, the way out of a mismatch, the key type of a linked index (a `Guid` is refused, the stored type is read), no unique index on the packed rowid of a table with whole-number keys | ADR-0014, ADR-0015, ADR-0082 |
| [`LinkedSyncTests`](../tests/Nordmann.LUI.Integration.Tests/Linked/LinkedSyncTests.cs) | Integration | the application keeps the index current: the sync, the refresh with and without the transaction of the application, many rows at once, the weight and the priority from their columns | ADR-0016, ADR-0015 |
| [`LinkedStateTests`](../tests/Nordmann.LUI.Integration.Tests/Linked/LinkedStateTests.cs) | Integration | the state of a linked index: `NeedsInitialSync` is true after `Create`, stays true after a cancelled or failing sync, becomes false with the commit of a complete one, survives a reopen, is read from the file (a second catalog sees it at once) and goes through the guard of the handle | ADR-0077 |
| [`LinkedTriggerTests`](../tests/Nordmann.LUI.Integration.Tests/Linked/LinkedTriggerTests.cs) | Integration | the triggers, only on request: the script, the outbox they write and nothing else, a refresh and a sync take their rows out of it, the drop that refuses to leave the triggers behind, the state of the triggers, `CreateTriggers()` as a state (None creates, Stale replaces, Current does nothing), a creation installs none | ADR-0015, ADR-0077 |
| [`LinkedMergeStepTests`](../tests/Nordmann.LUI.Integration.Tests/Linked/LinkedMergeStepTests.cs) | Integration | FTS5's `'merge'` step as the linked sync uses it: `changes()` says 1 after every step and is no signal, `total_changes()` moves by more than the `INSERT` only when the step merged something, a step with nothing left changes only the `INSERT`, deleted rows and new segments give the next run work again and it ends too, a negative step and positive steps after it with `usermerge` 2 merge what positive steps alone leave down to one segment and report the same way (the facts the loop of the merge rests on) | ADR-0077, #271, #298 |
| [`LinkedBatchSyncTests`](../tests/Nordmann.LUI.Integration.Tests/Linked/LinkedBatchSyncTests.cs) | Integration | the linked sync in batches: a search during it never sees an empty index and sees the index partly old and partly new, after it exactly the rows of the table, the report (batches, removed, longest lock, out-of-range keys counted once), every sync takes the next generation and a refresh beside it writes that one, a cancelled or failing sync keeps its batches and deletes nothing of the previous generation, leaves `NeedsInitialSync` true and releases its lease, rows deleted before / during (with and without triggers), a second concurrent sync is a `LuiSyncInProgressException` (another catalog, the same catalog), an expired lease is taken over, the lease is UTC and renewed per batch, a lease taken over while the old owner is stuck stops it and spares the lease of the new owner, an index swapped between two batches or between the check and the work of a batch gets nothing, the merge runs in steps, leaves the search index in one segment, and ends with a few segments although a refresh commits between its steps, also when the refreshes leave as many segments as the merge takes in (#298), a second sync that writes one changed row merges its one segment and the merged index on another level into one (the negative first step), and its last step clears the flag, `automerge` is back on after every batch, `Dispose` waits for a running sync, the typo dictionary is rebuilt after the batches, the report counts the rows a sync wrote and removed (`Written`, `Removed`, not `Indexed`), a sync that changed nothing leaves a lingering word in a built dictionary, a sync that wrote or removed a row rebuilds it, one that is not built stays so, and a sync after one that ended half way rebuilds although it writes nothing — also through another handle of the index, the mark is cleared by the rebuild after it, a sync that ends while the dictionary is being built makes the next one rebuild — and the report of an index with text keys counts the same (#335); a sync after a refresh writes nothing also for texts with characters of more than one byte, and a refresh teaches a built dictionary the string of such a text, also in a file that stores its texts as UTF-16 (#336); a row that a refresh or `ApplyPending` wrote beside the sync and that goes before its batch is gone after it (with and without triggers), the log is not the whole index when another writer commits between the batches, the checkpoint that truncates it never waits for a reader, the connection of a sync goes back to the pool with the busy timeout of the catalog and a later write waits for a lock, `LongestLock` is not the wait for the lock of the application | ADR-0077, ADR-0075, ADR-0016, ADR-0083, ADR-0081, #271, #298, #335, #336 |
| [`LinkedUnchangedRowsTests`](../tests/Nordmann.LUI.Integration.Tests/Linked/LinkedUnchangedRowsTests.cs) | Integration | a linked sync writes the changed rows only, for whole-number and text keys: a sync of a table that did not change leaves the blocks of the search index as they were and removes nothing; a text that changed behind its first two letters and a weight that changed alone are written again; a text changed and changed back between two syncs with a refresh in between is found as it is; a refresh writes the fingerprint the next sync takes (also for bytes that are no valid UTF-8); the fingerprint is XxHash3 over the bytes of the text, `text_hash INTEGER NOT NULL`; the outbox forgets the key of a row that did not change; a row that is gone or lost its text leaves the index beside unchanged ones; the statements of the changed rows start from the temporary table and scan neither the entries nor the application's table (the plan) | ADR-0081, #298 |
| [`LinkedTextKeyBesideSyncTests`](../tests/Nordmann.LUI.Integration.Tests/Linked/LinkedTextKeyBesideSyncTests.cs) | Integration | a linked index with text keys while a sync runs: a row that a refresh wrote in a range that is done stays when the old generation goes, a row that a refresh wrote in a range still to come and that is gone before its batch is gone after it, the note of the delete of a row that `ApplyPending` wrote there stays, a row deleted during the sync (with triggers after `ApplyPending`, without after the next sync), a key that moves between a range that is done and one still to come (both ways, with and without triggers) and the document ids of the keys that stay, a cancelled sync deletes nothing of the previous generation and the next one keeps the document ids | ADR-0080, ADR-0077, #267 |
| [`LinkedTextKeyTests`](../tests/Nordmann.LUI.Integration.Tests/Linked/LinkedTextKeyTests.cs) | Integration | a linked index over a table with a text key: created, synced and searched with and without a rowid, the payload read by the key, the same ranking as a whole-number index over the same rows, small batches over keys of every look, a second sync follows the table and an entry keeps its document id, a row without a key (`NULL`, empty, a blob) is left out and counted in `KeyOutOfRange`, a `VACUUM` of the table changes nothing, a refresh follows an insert, an update and a delete and keeps the document id, the triggers note text keys and `ApplyPending` brings them in, a sync clears the outbox of what it brought in, the check names the keys, a table whose key is no single `BINARY` text primary key is refused (and says which), a `VARCHAR` key is a text key, a whole-number definition over a text key is refused, the typo dictionary reads the texts by the key; a key column whose collation is not that of its primary key is compared binary, a key that changes is a row that goes and one that comes (triggers, refresh), a refresh beside a running sync, the empty key and the blob in a table without a rowid, the triggers under a column collation that hides a key, a key of bytes that are no UTF-8 leaves the outbox, an outbox of more keys than a batch is applied whole, a `null` key is an `ArgumentNullException`, `Create` with another key type or over another table under the same name is a mismatch naming `keyType` or `link.table` | ADR-0080, #267, review of PR #309 |
| [`LinkedQueryTests`](../tests/Nordmann.LUI.Integration.Tests/Linked/LinkedQueryTests.cs) | Integration | what comes back: the payload read from the columns, the typed getters of the row (an integer beyond Int32, a double, a `DateTime`, a `NULL` read as `null` by `Get<long?>`, `Get<string>`, `Get<DateTime?>` and refused by `Get<long>`), the settings made after `LinkTo` (the transliteration, the measure), the rebuild of the typo dictionary from the weights of the table, the fluent query, a payload row that is kept throws, the keys at the end of the range, the multi-word index over a table, the same answer as an embedded index, the typo dictionary from the table; what is read live (the text, the payload) and what waits for a refresh (the weight); the stale candidates and the budget | ADR-0015, ADR-0035, ADR-0052, review of PR #16, issues #104, #105, #111 |
| [`TypedLinkedPayloadTests`](../tests/Nordmann.LUI.Integration.Tests/Linked/TypedLinkedPayloadTests.cs) | Integration | the linked definition with a payload and the typed builder `LuiLinkedIndexBuilder<TPayload>`: the handle syncs and searches with typed keys, `WithPayload` and the options in any order store the same definition, two definitions with the same view type each use their own map, a linked definition with `WithPayload` creates the handle and the same definition opens it, a changed payload column is a mismatch and a changed map is not, a missing column and an invalid definition name the index, a dropped index and a disposed catalog | ADR-0073, #269 |

### Querying

| Test file | Layer | Proves | The rule |
|---|---|---|
| [`SingleWordQueryTests`](../tests/Nordmann.LUI.Integration.Tests/Querying/SingleWordQueryTests.cs) | Integration | the query of a single-word index: the prefix path, the trigram candidates, the ranking, the options and their ranges, the defaults, the read interface; the snapshot of the candidates and the hits, the hash, the code points, the cancellation while ranking; the priority leads the hits even when a text is written in two spellings | ADR-0008, docs/api.md, ADR-0055, review of PR #6 |
| [`MultiWordIndexTests`](../tests/Nordmann.LUI.Integration.Tests/Querying/MultiWordIndexTests.cs) | Integration | the multi-word index: the schema, the candidates, the ranking of names and titles — and ADR-0028 | ADR-0008, ADR-0011 |
| [`GoldenQueryTests`](../tests/Nordmann.LUI.Integration.Tests/Querying/GoldenQueryTests.cs) | Integration | the golden queries as fixed expectations — the system tag first among 30,000 hits; two spellings of one text are two hits, and the data makes them one | ADR-0019, docs/testing.md, ADR-0028, ADR-0055 |
| [`WordStartDemandTests`](../tests/Nordmann.LUI.Integration.Tests/Querying/WordStartDemandTests.cs) | Integration | the word start is made when the ranking needs it: a prefix query makes one search form for each hit and none for its candidates, the search index makes the word start of every candidate for every ranking but the weight alone (it sorts by it, or measures the similarity from it) and for a typo correction that may ask, and leaves it to the hits when nothing does — with the same answer; the counter of the normaliser counts the search forms | ADR-0028, issue #174 |
| [`PrefixPathTests`](../tests/Nordmann.LUI.Integration.Tests/Querying/PrefixPathTests.cs) | Integration | the prefix path reads only the rowid of its candidates (the statement reads no text; the FTS5 statement still does) and answers what it answered before the change: the hits, their order, weights, priorities, word starts and similarities of fifteen prefixes over a fixed set of entries | ADR-0028, issue #173 |
| [`ExplanationTests`](../tests/Nordmann.LUI.Integration.Tests/Querying/ExplanationTests.cs) | Integration | a query explains itself on request: no explanation without `Explain`; every outcome of the correction (corrected, nothing near, a candidate at a word start, too short, switched off by the query or by an index that forgives nothing, a dictionary that is not built); the correction, its distance (summed over the words; a letter left out of a long word is one edit) and the corrections searched, one that finds nothing with no candidates, and a correction named from a later variant with its own distance; a short input on an index that forgives nothing is too short; a query without `Explain` allocates less than one with it; the handle with a payload and the options explain too | ADR-0085, #380 |
| [`QueryPlanTests`](../tests/Nordmann.LUI.Integration.Tests/Querying/QueryPlanTests.cs) | Integration | the plan of the candidate query: the search index in the rowid order, no sorter | ADR-0008, ADR-0019, docs/testing.md |
| [`AllocationPoolTests`](../tests/Nordmann.LUI.Integration.Tests/Querying/AllocationPoolTests.cs) | Integration | the allocation of a query **after the candidate budget has changed** — the pool of the buffers must not fill up with the lengths of the past | ADR-0020, ADR-0031 |
| [`HitPayloadTests`](../tests/Nordmann.LUI.Integration.Tests/Querying/HitPayloadTests.cs) | Integration | the payload of a hit is loaded with the query: `hit.Payload` is set when the query returns and reading it calls no serializer and no map, an unreadable payload, a throwing map and a map that returns `null` fail the query with a `LuiPayloadException` that names the index, the key and the type, the payload can be read after the catalog is disposed, a handle that is dropped or whose index was created again fails a payload query like any other operation, a query of twenty hits with a payload of about 200 bytes of JSON stays inside the allocation budget, and a query on an index without payload type reads no payload column | ADR-0074, #262 |
| [`TypedIndexTests`](../tests/Nordmann.LUI.Integration.Tests/Querying/TypedIndexTests.cs) | Integration | the handle of a definition with a payload type (it replaced the typed view of 0.3.0): the payload is read in the type of the application (`hit.Payload`), the handle answers as the handle without a payload answers, it describes the index as the catalog does (the kind, the key, the typo tolerance, the state of the dictionary), and the fluent path ends in the same answer | issue #59, ADR-0044, ADR-0073, issue #107, issue #268 |

### Statements

| Test file | Layer | Proves | The rule |
|---|---|---|---|
| [`StatementRecordTests`](../tests/Nordmann.LUI.Integration.Tests/Statements/StatementRecordTests.cs) | Integration | every statement LUI runs against an index, with its query plan, is the one of the record: a file per shape of an index — embedded single-word and multi-word, linked single-word with whole-number keys and linked multi-word with text keys — under [`Statements/Recorded`](../tests/Nordmann.LUI.Integration.Tests/Statements/Recorded). The test runs every operation of the handles once against a real file, takes down what LUI ran and holds it against the file: a statement that changes, a plan that changes and a schema that changes are a difference in a pull request. The writes inside a transaction of the application, which run on its connection, are in it too. Every statement a content source offers as a property, and every one the library holds as a constant, is run by an operation — one that is added for an operation the test does not run fails it | issue #330, ADR-0006, ADR-0008 |

The record is the place to **read** the SQL of LUI: the statements of an operation, complete, in the order LUI runs them, each with
the plan SQLite gives for it. It is recorded anew on purpose only — `LUI_RECORD_STATEMENTS=1` (below) — and the difference of the
files is read before it is committed. The wording of a plan belongs to the SQLite that the provider brings: an update of
`Microsoft.Data.Sqlite` may change the files. A statement an operation runs more than once says how often.

What the record does not hold: the statements that open a catalog (`lui_meta`, the pragmas of its first connections) — the record
watches the catalog that is open, and the pragmas of a connection the pool opens later stand under the operation that needed it.
An operation that only passes on to a recorded one has no part of its own (`LuiCatalog.Count`, `Check`, `Optimize` and `Rebuild`
by name, `LuiCatalog.Index`, `WarmUpTypoDictionaries`, `UpsertMany` and `RefreshMany` in a transaction of the application, `Sync`
of an asynchronous sequence, `LuiQuery`). And a definition has more variants than four records: an index without a payload, without
German transliteration, a linked index without a weight or a priority column leave parts out of the statements that are here.

### Typos

| Test file | Layer | Proves | The rule |
|---|---|---|
| [`TypoToleranceTests`](../tests/Nordmann.LUI.Integration.Tests/Typos/TypoToleranceTests.cs) | Integration | a typo does not lead nowhere: the four kinds of edit, the correction, the limits; the cap keeps the candidates of the correction, the correction survives a text that is written in two spellings, the builder takes a distance | ADR-0012, ADR-0054, ADR-0055, review of PR #10 |
| [`TypoDistanceTests`](../tests/Nordmann.LUI.Integration.Tests/Typos/TypoDistanceTests.cs) | Integration | the distance is an enumeration: it is part of the stored definition and survives a restart, an index that forgives nothing builds no dictionary — neither in the warm-up nor in a rebuild, and the sync of a linked index builds none either —, a query cannot widen the distance of its index, a typo of two errors is corrected by the index that forgives two and by no other, and an index that exists with another distance is a mismatch | ADR-0012, ADR-0054, issue #118 |
| [`TypoDictionaryLifecycleTests`](../tests/Nordmann.LUI.Integration.Tests/Typos/TypoDictionaryLifecycleTests.cs) | Integration | a query does not wait for a build that runs and says so; the build does not hold up the writers, and a rebuild loses nothing — neither a word nor a batch; a sync teaches the dictionary its new words, a removed word lingers until a rebuild, and a rolled-back write too; one dictionary per index — two instances share it, two indexes never correct towards each other's words, a dropped index leaves none behind | ADR-0012, ADR-0021, ADR-0025, review of PR #10, issue #107 |
| [`TypoQualityTests`](../tests/Nordmann.LUI.Integration.Tests/Typos/TypoQualityTests.cs) | Integration | the quality of the correction against a measured floor, by the length of the beginning | ADR-0012, ADR-0019, docs/testing.md, docs/benchmarks.md |
| [`TypoContractTests`](../tests/Nordmann.LUI.Integration.Tests/Typos/TypoContractTests.cs) | Integration | the contract with SymSpell: a beginning is of three to ten letters, the count of a word is its weight plus one, the count threshold is one, the order of the corrections is the distance, then the length that was typed, then the count, then the ordinal, and the head of a lookup is the first ten letters; a letter left out of a long word is corrected through the heads of nine and eight (#381), two letters left out at two errors, and a shorter head does not push out the right correction of two wrong letters — and the whole word list measured: the cost of the dictionary and the fingerprint of the corrections | ADR-0064, issue #44 |

### Maintenance, concurrency, hosting, normalisation

| Test file | Layer | Proves | The rule |
|---|---|---|
| [`CheckPayloadsTests`](../tests/Nordmann.LUI.Integration.Tests/Maintenance/CheckPayloadsTests.cs) | Integration | finding the payloads that cannot be read: `CheckPayloads()` lists every unreadable or missing payload by key in the type of the index and nothing else, a rewrite (`Upsert`, `UpsertMany`, `Sync`) takes the entry off the list and the query succeeds, `Check()` reads no payload and calls no map while `CheckPayloads()` reads each stored payload once, a field removed from the payload type fails the old entries until they are rewritten, a field added with a default keeps them readable, the new-index way never fails a query, the guards of the handle (a dropped or recreated index, a swap between the check and the read, a disposed catalog) and the cancellation token hold, and a read-only catalog may call it | ADR-0074, #262 |
| [`MaintenanceByNameTests`](../tests/Nordmann.LUI.Integration.Tests/Maintenance/MaintenanceByNameTests.cs) | Integration | maintenance by name without a definition or a payload type: `Indexes()`, `Count(name)`, `Check(name)` and `Optimize(name)` work for embedded and linked indexes with and without a payload type and describe each index by what is stored, `Indexes()` reads no definition from the file while the schema counter is unchanged, finds an index another catalog created or dropped and does not report the typo dictionary of another definition, `Check(name)` reads no payload and calls no map, a missing name asked twice reloads the definitions once until the schema counter changes, an index dropped or created again under the call is not found / is used as it is stored (no false mismatch), the check and the count are one step, a read-only catalog lists and counts and refuses what writes naming the index, `Rebuild(name)` rebuilds an embedded index and refuses a linked one with the message of the issue, `Check(name)` of a linked index sees a payload column that is gone from the table without a map, a row that cannot be read (`null`, malformed JSON) is a `LuiDefinitionMismatchException` that names the index on every path and is dropped as what its source says — a linked one with its outbox, its triggers only with `dropTriggers: true`, and created again —, a registry that lacks the stored payload type changes nothing, and a held typed handle keeps its dictionary while Optimize and Rebuild run by name | ADR-0076, #273 |
| [`SyncCheckRebuildTests`](../tests/Nordmann.LUI.Integration.Tests/Maintenance/SyncCheckRebuildTests.cs) | Integration | sync, check, rebuild and optimize — against a source and against itself | ADR-0016, ADR-0046 |
| [`ConcurrencyTests`](../tests/Nordmann.LUI.Integration.Tests/Concurrency/ConcurrencyTests.cs) | Integration | reads in parallel, writes serial — neither disturbs the other; the soak of six readers and one writer keeps the count; a second catalog on the same file sees a consistent picture while the first one writes; a dispose during a warm-up ends and does not hang | ADR-0015, ADR-0046, issue #67 |
| [`TwoCatalogsTests`](../tests/Nordmann.LUI.Integration.Tests/Concurrency/TwoCatalogsTests.cs) | Integration | two catalogs on one file stand in for two processes: an index created by one is opened by the other without reopening it, content is never cached, after a drop every operation of the old handle of the other throws `LuiIndexNotFoundException` (also with a transaction of the application), after a drop and a recreate with another definition it throws `LuiDefinitionMismatchException` while a new open call sees the new definition, a recreate with the same definition does not stop it, a change of the application's schema is a harmless reload, two concurrent `Create` calls with the same definition leave one index and with different definitions one of them throws | ADR-0075, #265 |
| [`TwoCatalogsInitializeTests`](../tests/Nordmann.LUI.Integration.Tests/Concurrency/TwoCatalogsInitializeTests.cs) | Integration | `Initialize()` in two processes on one file: while the first catalog runs the first sync of a linked index the second skips it and does not build that index's dictionary, reports `InitialSyncRunningElsewhere` and fails nothing, both build their own dictionaries of the other indexes, a later call of the second completes without a second sync (the generation is 1); a catalog that read "a first sync is due" and finds it completed by the other when it asks for the lease runs no second sync — the flag is read in the transaction that takes the lease | ADR-0076, ADR-0077, #266 |
| [`AtomicCheckTests`](../tests/Nordmann.LUI.Integration.Tests/Concurrency/AtomicCheckTests.cs) | Integration | the check of a handle and its operation are one step: another catalog drops and creates the index with another definition at the seam between the check and the work, and no write (`Upsert`, `UpsertMany`, `UpdateWeight`, `UpdatePriority`, `Remove`, `Sync`, `Rebuild`, `Optimize`) lands in the new index, no read (`Count`, `Search`, the linked `Count` and `Pending`) answers from it, the typo dictionary of a handle does not take in the texts of the new index and a recreate by another catalog does not hand the old dictionary to the new definition, the dictionary that a linked sync builds again after its commit is checked like every other, a dictionary that is forgotten while another definition replaces it does not fail, and nothing surfaces as a bare SQLite error — also while three workers run beside a catalog that swaps the index fifteen times | ADR-0075, #265 |
| [`OpenCallTests`](../tests/Nordmann.LUI.Integration.Tests/Concurrency/OpenCallTests.cs) | Integration | the open call under concurrency: a mismatch or a missing name that was judged on a snapshot another thread has replaced is decided again from the current one (no false `LuiDefinitionMismatchException` — its message advises a drop —, no false `LuiIndexNotFoundException`; sixteen threads, twenty rounds, zero exceptions), and a definition object has one handle whoever replaces its failed one, which `DropIndex` then stops — no orphan —, and no handle that was judged before a `DropIndex` and made after it, or returned before it returned, answers on the index that was created again — also not one that waits for the lock while `DropIndex` marks and reads the definitions —, and a stale snapshot whose row is of another fold is looked at against the file, so that a migrator's drop and create is seen; a drop whose tables a migration of the application removed already moves the schema counter, so that neither an open call across it, nor a reload that read the file before it, nor a handle of another catalog that met it answers on the index that is created again | ADR-0075, #265, #287 |
| [`BusyTimeoutTests`](../tests/Nordmann.LUI.Integration.Tests/Concurrency/BusyTimeoutTests.cs) | Integration | the busy timeout of the catalog is the wait for a lock — 1 s and 2 s wait at least what they say, and seconds, not the 30 s of the provider — and a statement that runs longer than a second is not interrupted | issue #70, ADR-0046, ADR-0050 |
| [`DependencyInjectionTests`](../tests/Nordmann.LUI.Integration.Tests/Hosting/DependencyInjectionTests.cs) | Integration | LUI in a host: the catalog is the one service of the container, no index is registered, the settings of the container are its own, the catalog goes with the host | ADR-0017, ADR-0034, ADR-0018, ADR-0033 |
| [`HostInitializerTests`](../tests/Nordmann.LUI.Integration.Tests/Hosting/HostInitializerTests.cs) | Integration | the start of the search in a host — the application's own initializer calls `catalog.Initialize()` (the successor of the warm-up tests of issue #68): the dictionaries are warmed, the outbox of a linked index is applied, only the indexes that are named get a dictionary, the outbox is applied without the dictionaries, an index the catalog does not have fails the start of the host, and without an initializer nothing happens; the rounds of the outbox on an interval are `OutboxTests` | issue #68, ADR-0043, ADR-0076, issue #268 |
| [`OutboxTests`](../tests/Nordmann.LUI.Integration.Tests/Hosting/OutboxTests.cs) | Integration | `AddLuiOutbox`, the outbox loop of the host, driven by a fake clock the test registers and by the signals of the service (it waits with this delay, a round began, a round finished — counted, so a late waiter loses none): a failing round is logged as a warning with its exception and retried with exponential backoff up to `MaxBackoff` (20 s, 40 s, then cut at the maximum), the first successful round goes back to the interval and the next failure starts the ladder again, the start applies nothing and the interval does, no round begins after the host stops, the stop and the disposal of the host wait for a round that waits for the write lock, the claim of a round that has begun stays true when the round is over, a read-only catalog throws at the start of the host ("a read-only catalog cannot apply the outbox"), and the registration is once, with either overload, and with positive values | ADR-0076, ADR-0045, issue #185, #266 |
| [`HostPatternTests`](../tests/Nordmann.LUI.Integration.Tests/Hosting/HostPatternTests.cs) | Integration | the documented host pattern in a generic host (no web dependency, ADR-0018): the factory of `AddLui` only opens the catalog, a broken definition, a missing table of a linked index and a mismatch stop the start at `Create` and create nothing, a failing factory is not cached, the background initializer of the docs leaves the host up while the readiness check is false (`NeedsInitialization != None`) until `Initialize()` is done and then true — held by a gate, not raced —, a run that stops after `Create` (a crash) and a second start leave every index ready, and a crash in the middle of the first sync is continued by the next start; the initializer class of the docs is character for character the one of the README, of `docs/api.md` and of the sample | ADR-0076, ADR-0018, #266, #263 |
| [`NormalizationParityTests`](../tests/Nordmann.LUI.Integration.Tests/Normalization/NormalizationParityTests.cs) | Integration | the rule exists twice — as SQL and as C# — and both give the same answer, for every code point and for every word of the list | ADR-0005, ADR-0019, docs/testing.md |
| [`FoldProbeTests`](../tests/Nordmann.LUI.Integration.Tests/Normalization/FoldProbeTests.cs) | Integration | the probe that asks the loaded SQLite how it folds — and that it finds a table which folds differently | ADR-0007 |

### The measurements — they run on purpose
They are not tests of behaviour; they are the numbers in
[`docs/benchmarks.md`](./benchmarks.md). They have a layer of their own
([`Nordmann.LUI.Performance.Tests`](../tests/Nordmann.LUI.Performance.Tests)) — the layer is the gate:
a run of that project measures, every other run does not (ADR-0058). The scenario of a run is the file
[`performance.scenario.json`](../tests/Nordmann.LUI.Performance.Tests/performance.scenario.json), and the
corpus it measures is generated by `Corpus` in `Nordmann.LUI.Testing` — the same one the benchmark project
(`benchmarks/Nordmann.LUI.Benchmarks`) measures (ADR-0020).

The lane of the schedule runs them every night on a shared runner: there the **times** are reported — a time belongs to the
machine it was measured on — and the **sizes** are asserted (ADR-0041).

| Test file | Layer | Measures | The number |
|---|---|---|
| [`BudgetPerformance`](../tests/Nordmann.LUI.Performance.Tests/BudgetPerformance.cs) | Performance | **the targets of ADR-0020 in their scenario** — 3 M entries, the whole word list, 1 M titles; each one met and asserted, or waived with a reason | ADR-0020, ADR-0058 |
| [`QueryPerformance`](../tests/Nordmann.LUI.Performance.Tests/QueryPerformance.cs) | Performance | the latency and the allocation of a query, the cost of a write, the build | ADR-0020, ADR-0058 |
| [`SyncPerformance`](../tests/Nordmann.LUI.Performance.Tests/SyncPerformance.cs) | Performance | what a sync costs, a cancelled one, the check, the rebuild — and a delta sync beside a built typo dictionary | the plan, step 7, ADR-0016, ADR-0021, ADR-0058 |
| [`TypoPerformance`](../tests/Nordmann.LUI.Performance.Tests/TypoPerformance.cs) | Performance | what the typo dictionary costs, and how good the correction is on the whole list | ADR-0020, ADR-0012, ADR-0058 |
| [`LinkedTextKeyPerformance`](../tests/Nordmann.LUI.Performance.Tests/LinkedTextKeyPerformance.cs) | Performance | what a text key costs a linked index: the same rows with a whole-number key and with ULID and UUID keys, with and without a rowid — the first and the second sync, the prefix and the FTS path of a query, a refresh, the size of the index, the count of the rows without a key; every variant finds as many hits for every input (asserted); run by hand — no CI lane runs it, no budget | ADR-0080, ADR-0058, #267 |
| [`LinkedPerformance`](../tests/Nordmann.LUI.Performance.Tests/LinkedPerformance.cs) | Performance | what a linked index costs against the table of the application — the sync, the queries, the refreshes, the write lock that a sync holds while it runs, and a linked sync of a million rows beside two writers: the one with a generous busy timeout is never refused, the sync is cancellable, never shows a short index and keeps the write-ahead log to a few batches in size (six times the peak of the first sync's batches), no step holds the lock absurdly long; run by hand — no CI lane runs it; the starvation of the one with a tight timeout is logged, not asserted | ADR-0015, ADR-0016, ADR-0077, ADR-0058, #271 |
| [`BatchPerformance`](../tests/Nordmann.LUI.Performance.Tests/BatchPerformance.cs) | Performance | what a batch saves over a loop of single upserts | ADR-0013, ADR-0058 |
| [`PerformanceScenarioTests`](../tests/Nordmann.LUI.Performance.Tests/PerformanceScenarioTests.cs) | Performance | the reader of the scenario file: a scenario with an unknown member is refused — a member that nobody reads would be a second truth beside the scenario — and a scenario with the members of the run is read | ADR-0058, ADR-0059 |

## Sample — the sample application against its API

The tests of the sample sit beside it, in [`samples/Lui.Sample.Tests`](../samples/Lui.Sample.Tests) (issue #76): the
library's tests do not reference the sample, and a change of the sample does not rebuild them. They host the sample on
a real Kestrel (`SampleHost`) over a database file of their own.

| Test file | Layer | Proves | The rule |
|---|---|---|
| [`SampleApiTests`](../samples/Lui.Sample.Tests/SampleApiTests.cs) | Sample | the sample's API on a real Kestrel, started the way an application starts (the host waits for the background initializer): every setting of a query is a parameter that reaches `LuiQueryOptions`; the three indexes (embedded + JSON payload, linked + column payload + priority, embedded without payload); a dictionary of its own per index; the write side and the maintenance; a text that is written in two spellings is two hits, and the constraint is the one of the application; an abandoned request stops the server's work (abandoned once the server has it, issue #94); the policy of the page | ADR-0027, ADR-0055, PR-011 |
| [`SampleBulkTests`](../samples/Lui.Sample.Tests/SampleBulkTests.cs) | Sample | the bulk indexes of the sample: the button that creates an index and loads it, the progress of the load, and exactly the number of entries that were asked for — and nothing else; the bulk indexes are not registered at startup, and the tests point the sample at the curated word list — a test never downloads 5.5 MB | ADR-0029 |
| [`SampleIndexPanelTests`](../samples/Lui.Sample.Tests/SampleIndexPanelTests.cs) | Sample | the panel of the indexes: one index that cannot be read does not take the others down with it — an empty panel looks like data that was lost | ADR-0029 |
| [`SearchIndexesTests`](../samples/Lui.Sample.Tests/SearchIndexesTests.cs) | Sample | how an application tests its search: a real `LuiCatalog` on a temporary file, the application's own `SearchIndexes` and the settings of its catalog, a few entries and a search — no mock; a linked index with the table of the application and the one call of its start; every index created by its definition and found by name | issue #263, ADR-0073 |
| [`SampleHostPatternTests`](../samples/Lui.Sample.Tests/SampleHostPatternTests.cs) | Sample | the host pattern as the sample runs it: the background initializer of the application is through when the host is ready, the readiness route says "not ready" while an index needs something, a built application is not initialized until one call does it; the maintenance by name without a definition; `Guid` keys; an asynchronous import into the synchronous `Sync` | issue #263, ADR-0076 |

## Architecture — the shape of the repository

One folder: the rules read the tree, not a subject of the library. The names carry the suffix of every other test class
(`…Tests`), so that a filter, the test explorer and the mutation check speak one language (issue #77).

| Test file | Layer | Proves | The rule |
|---|---|---|
| [`InternalLayeringTests`](../tests/Nordmann.LUI.Architecture.Tests/InternalLayeringTests.cs) | Architecture | the inside of the library has a direction: a namespace knows only the ones below it, and no layer reaches up through the facade | ADR-0014 |
| [`PublicApiShapeTests`](../tests/Nordmann.LUI.Architecture.Tests/PublicApiShapeTests.cs) | Architecture | the public API is a promise: no web stack, no `Task`, one namespace, one prefix, the results, hits and options have named properties, not positions (`LuiEntry<TKey>` has the one constructor `LuiEntry<TKey>(key, text)`, and no `Deconstruct`), the content sources are called `Embedded` and `Linked` (the retired word `Owned` is gone), every exception is a `LuiException`, every option of a query can be set on the query, the read side of a handle only reads and carries the maintenance, the catalog creates and opens an index by its definition (one name for both sources), the typed handles have exactly the members of the release, the key types are `Long`, `Int`, `String` and `Guid` (numbers fixed) (the key kind of 0.3.0 is gone), `LuiKeyException` and `LuiFormatException` carry what their messages name and only the library throws them, no builder holds a catalog, no type outside LUI derives from the definition base, the container holds the catalog and nothing else, and the retired names are gone; the index layer references no application type and no serializer — no type and no method with a type parameter in `Indexes` and `Storage`, no type of another assembly in their signatures, no serializer in their IL (`The_index_layer_references_no_application_types`, ADR-0035, ADR-0073); a hit carries a payload only where the handle knows its type; a registry bound to the payload type (`Payloads`, ADR-0072: the exact members of the registry, the generic serializer, the attribute and `Json<T>`, no catch-all, the options with `Payloads`), the retired names — the removed types and members of #268 are listed unfiltered — without `ILuiPayloadSerializer<T>`, which ADR-0072 brings back on purpose | ADR-0016, ADR-0013, ADR-0023, ADR-0024, ADR-0033, ADR-0035, ADR-0073, #270, ADR-0072 |
| [`LinkCheckTests`](../tests/Nordmann.LUI.Architecture.Tests/LinkCheckTests.cs) | Architecture | every relative link of every markdown file points at something that exists — a link that points at nothing is a broken promise | issue #66, review of 2026-11-06, D |
| [`PublicApiDocumentationTests`](../tests/Nordmann.LUI.Architecture.Tests/PublicApiDocumentationTests.cs) | Architecture | the public API has a page of its own: every public type of the two packages is on [`docs/api.md`](./api.md), the page names no type the code does not have, and the README names none either — and every member the page names for a type exists on that type (the page need not name every member) | ADR-0038, issue #130 |
| [`RemovedMembersTests`](../tests/Nordmann.LUI.Architecture.Tests/RemovedMembersTests.cs) | Architecture | the members that 0.4.0 removed are named in no page of the documentation except `CHANGELOG.md` and the before half of a before / after example (a `text` block that starts with `// before`); every pattern of the guard finds the name it stands for; the changelog carries a migration note for every row of the removal table | issue #263, ADR-0071, ADR-0073 |
| [`RepositoryLayoutTests`](../tests/Nordmann.LUI.Architecture.Tests/RepositoryLayoutTests.cs) | Architecture | the build wiring is part of the contract: one place for the versions, exactly one packable project, the documented dependency set | ADR-0001, ADR-0002, ADR-0004, ADR-0034 |
| [`NamespaceConventionTests`](../tests/Nordmann.LUI.Architecture.Tests/NamespaceConventionTests.cs) | Architecture | folder = namespace — in the library and in the tests —, every namespace below the root | ADR-0014, issue #77 |
| [`ReadmeBenchmarksTests`](../tests/Nordmann.LUI.Architecture.Tests/ReadmeBenchmarksTests.cs) | Architecture | the BenchmarkDotNet tables of the README are rendered from the committed reports of one run; every benchmark class has a report and a section; every line with the correction on found a candidate (a line of the correction that found nothing measures the path without it); every report has a row for every case — the `[Benchmark]` methods times the product of the `[Params]` (a report that lost a group measures less than it claims); no table of benchmarks has a column "Error" — it is "CI 99.9 %"; every report names its date, measurements, machine, journal mode and disk | ADR-0022, ADR-0039, issues #178, #179, #180 |
| [`PerformanceLaneTests`](../tests/Nordmann.LUI.Architecture.Tests/PerformanceLaneTests.cs) | Architecture | the lane of the schedule leaves its numbers behind: `tools/perf-record.sh` writes the `[perf]` lines with date, iteration, commit and disk (and fails on a run without a number); a job of its own with the token to write — and no code of the repository — pushes the file to the branch `perf/latest`, never to a protected branch | issue #177, ADR-0041 |
| [`CatalogueIsOneFileDocumentationTests`](../tests/Nordmann.LUI.Architecture.Tests/CatalogueIsOneFileDocumentationTests.cs) | Architecture | `docs/api.md` and the README say that a catalogue is one file, that Embedded and Linked differ in who owns the content table, that mixing them is defined, and how the file of the application becomes a catalogue (and in which journal mode) | issue #183, ADR-0066, ADR-0068 |
| [`ReadmeProseTests`](../tests/Nordmann.LUI.Architecture.Tests/ReadmeProseTests.cs) | Architecture | the prose of the README says a thing once: no sentence of eight words or more stands twice (whitespace made one), and the run of the typo dictionary is named once — a paragraph copied with one sentence more shares the others with its original | issue #182 |
| [`ReadmeBudgetsTests`](../tests/Nordmann.LUI.Architecture.Tests/ReadmeBudgetsTests.cs) | Architecture | the budget table of the README is the promise: the limits of the entrance and of every table of the record with the head Target, Measured, Limit (the target table, the status table of each scenario) are read out of the file of the budgets and compared with it — a limit that drifts fails the build | issue #38, #181, ADR-0056 |
| [`LuiBudgetsTests`](../tests/Nordmann.LUI.Architecture.Tests/LuiBudgetsTests.cs) | Architecture | the file of the budgets: every budget carries a scenario, a limit, a unit and a kind, the ids are unique, the kind follows the unit, and a budget carries nothing but its promise — the measured value belongs in the record; every budget of the file is asserted by a measurement (`AtMost(id, …)` in the performance layer), and the limit of the dictionary of two errors is 420 MB with a reserve over what was measured | ADR-0056, issue #242 |
| [`SampleClientTests`](../tests/Nordmann.LUI.Architecture.Tests/SampleClientTests.cs) | Architecture | the sample's client: modules by concern with the direction of the imports as a table, one fetch boundary, no HTML from a string, no inline script or style, no dependency, and the vendored flexdatalist is the file its provenance names | ADR-0027 |
| [`WorkflowRulesTests`](../tests/Nordmann.LUI.Architecture.Tests/WorkflowRulesTests.cs) | Architecture | the pipelines change only with the repository: every action pinned by its commit with its version, every image named, every job with a timeout, every test run with a hang timeout and a full dump, every job that tests uploads its results, the release calls the gates of every pull request and pushes after them, in the environment of the owner, without a stored key, the SDK only from `global.json` — exact, in its feature band, read by the setup action (a roll-forward across bands and a `10.0.x` pin nothing), every `curl` retries a transient error and says who answered (read as commands, not lines) — over `*.yml` and `*.yaml`, and the actions as `action.yml` and `action.yaml` | ADR-0047, issues #74, #91, #93, review of pull request 83 |
| [`LtsLineTests`](../tests/Nordmann.LUI.Architecture.Tests/LtsLineTests.cs) | Architecture | the repository stays on the long-term-support line of .NET 10: every project targets `net10.0`, the SDK pin stays in the band of 10.0.4xx, the packages of Microsoft stay on their 10.x line, the runtime family (`Microsoft.Data.Sqlite` and `Microsoft.Extensions.*`) has one version, and Dependabot proposes no new major of the line of .NET (`Microsoft.Data.Sqlite*`, `Microsoft.Extensions.*`, `Microsoft.SourceLink.*`) and no new band of the SDK — each rule at its place in its section, one ignore list per section | issue #223, ADR-0047 |
| [`TestLandscapeTests`](../tests/Nordmann.LUI.Architecture.Tests/TestLandscapeTests.cs) | Architecture | this map is the truth: every test file is listed here, every row points at a file that exists and names the layer of its project, every test project of the tree has a layer; the unit layer opens no database | this file, ADR-0019, issue #89 |
| [`PoolIsolationGuardTests`](../tests/Nordmann.LUI.Architecture.Tests/PoolIsolationGuardTests.cs) | Architecture | no code of the tests, the library or the sample closes every connection pool of the process (`SqliteConnection.ClearAllPools`, a call or a method group): the test classes run in parallel, and the checkpoint of another test's file would change the bytes that test compares | issue #311 |
| [`TimingTraitTests`](../tests/Nordmann.LUI.Architecture.Tests/TimingTraitTests.cs) | Architecture | a test whose verdict depends on the clock — it waits for a time or reads one (`Stopwatch`, `DateTime.UtcNow`, `Environment.TickCount`, `Task.Delay`, `Thread.Sleep`, a `CancellationTokenSource` after a time, `WaitUntil`), in its body or in a helper of its file it calls — carries the trait `Category=Timing`, on the test or on its class, in any spelling xUnit takes | issue #78, ADR-0050, review of pull request 95 |
| [`SpecificationIsGoneTests`](../tests/Nordmann.LUI.Architecture.Tests/SpecificationIsGoneTests.cs) | Architecture | the deleted document stays deleted: the file is gone, no file outside the papers names it, and every section reference names a document that exists | ADR-0061 |
| [`ReleaseThreeTests`](../tests/Nordmann.LUI.Architecture.Tests/ReleaseThreeTests.cs) | Architecture | the public API of 0.3.0 against the table of the record that lifts the freeze: the catalogue opens by path in three ways and keeps no connection string, the options carry the three pragmas and nothing of the old settings, the host takes a factory, the package is a version of the round of 0.6 (`0.6.`), the migration note of the changelog names every moved member with the two breaks the compiler does not see first, and ADR-0026 is superseded | ADR-0069, ADR-0071, issues #172, #276, #371, #383 |
| [`AdrPathTests`](../tests/Nordmann.LUI.Architecture.Tests/AdrPathTests.cs) | Architecture | the records name the files they are about: every path of the list of the affected files of a current record names a file that exists — a path that points at nothing is a broken promise (the records before ADR-0049 keep the names of their day; that record is the key to them) | issue #137 |
| [`AdrIndexTests`](../tests/Nordmann.LUI.Architecture.Tests/AdrIndexTests.cs) | Architecture | the index of the records is a promise: every record has a row, every row names a record that exists, the number of the row is the number of the record, and the topic of a row is one of the topics of the index | issue #129 |

---

## The shared infrastructure

[`Nordmann.LUI.Testing`](../tests/Nordmann.LUI.Testing) holds what the tests
share. It has no tests of its own — it is the setup, in one place.

| Type | What it is for |
|---|---|
| [`TestDatabase`](../tests/Nordmann.LUI.Testing/TestDatabase.cs) | a database file of its own for one test, deleted afterwards. A file and not `:memory:` — every connection of the pool must see the same database. |
| [`Corpus`](../tests/Nordmann.LUI.Testing/Corpus.cs) | the corpus of the measurements, read out of a corpus file: the entries, their weights and the kind of the index they live in — plus the inputs users type and the typos (ADR-0020, ADR-0059) |
| [`BenchmarkHits`](../tests/Nordmann.LUI.Testing/BenchmarkHits.cs) | the cell of a report line that measures no query — a dash. A line that measured **zero** hits says zero: the difference between a measurement and no measurement (issue #124, ADR-0060) |
| [`CorpusFile`](../tests/Nordmann.LUI.Testing/CorpusFile.cs) | the reader of a corpus file: gzip, the header as a block of comment lines, the three formats — the format that the header names is read and checked against the columns of the entries —, the derived weight of a text without a weight column. A `#` inside an entry is data — a title that begins with `#` is a title (ADR-0059) |
| [`TestFiles`](../tests/Nordmann.LUI.Testing/TestFiles.cs) | where the corpora are: the sample word list, the edge cases, the full word list, the golden schema. One place, because eight tests each built their own path out of the repository root — and a path that is spelled eight times is wrong once. |
| [`ApplicationTable`](../tests/Nordmann.LUI.Testing/ApplicationTable.cs) | the table of the application, as a linked index sees it |
| [`RecipeStock`](../tests/Nordmann.LUI.Testing/RecipeStock.cs) | the stock of recipe titles the multi-word tests ask for |
| [`Chip`](../tests/Nordmann.LUI.Testing/Chip.cs) | the payload the integration tests attach to an entry. The unit layer has one of its own, so that it does not depend on the infrastructure that opens databases |
| [`TypoMaker`](../tests/Nordmann.LUI.Testing/TypoMaker.cs) | makes the typos the tests type |
| [`LuiBudgets`](../tests/Nordmann.LUI.Testing/LuiBudgets.cs) | the budgets of the repository in one file: the scenario, the limit, the unit and the kind of every promise — read by the guard of the tables and by the measurements (ADR-0056) |
| [`Repository`](../tests/Nordmann.LUI.Testing/Repository.cs) | finds the repository on disk — the architecture rules read the *source*, not a hand-written list |
| [`PerformanceBudget`](../tests/Nordmann.LUI.Testing/PerformanceBudget.cs) | the promise of a budget: the scenario it belongs to, its limit, its unit and its kind — read out of the file of the budgets, without a test framework in it (ADR-0058) |
| [`BudgetMachine`](../tests/Nordmann.LUI.Testing/BudgetMachine.cs) | the machine of a run: the one of the record, or another one. A time belongs to the machine it was measured on; a size belongs to no machine (ADR-0041, ADR-0058) |
| [`BudgetTargetMissedException`](../tests/Nordmann.LUI.Testing/BudgetTargetMissedException.cs) | the exception of a missed target — the layer of the measurements reports it without a test framework in the infrastructure (ADR-0058) |
| [`FullWordListFactAttribute`](../tests/Nordmann.LUI.Testing/FullWordListFactAttribute.cs) | the fact that needs the whole word list: it is skipped with a reason when the list is not there, and the fetch is the guard that demands it (ADR-0058, D19) |

## The test data

[`TestData`](../tests/TestData) holds the corpora —
no project, no code, just the files the tests read.

| File | What it is |
|---|---|
| [`wordlist/german-words.sample.txt`](../tests/TestData/wordlist/german-words.sample.txt) | every 97th word of the German word list — 7,071 words, deterministic, checked in |
| [`wordlist/edge-cases.txt`](../tests/TestData/wordlist/edge-cases.txt) | the characters a stride cannot reach for: umlauts, ß, accents, ligatures, decomposed forms |
| [`golden/embedded-schema.txt`](../tests/TestData/golden/embedded-schema.txt) | the `sqlite_master` of an embedded index, as it was before the second content source |
| [`corpora/words.txt.gz`](../tests/TestData/corpora/words.txt.gz) | 1,908,798 German words with their derived weight — the corpus of the single-word index (ADR-0059) |
| [`corpora/places.tsv.gz`](../tests/TestData/corpora/places.tsv.gz) | 5,779,011 places of the world with their population and their country, region and district (ADR-0059) |
| [`corpora/movies.tsv.gz`](../tests/TestData/corpora/movies.tsv.gz) | 652,001 film titles with their votes (ADR-0059) |
| [`corpora/wiki-titles.tsv.gz`](../tests/TestData/corpora/wiki-titles.tsv.gz) | 5,167,623 titles of the German Wikipedia (ADR-0059) |

The full list (685,829 words) is **not** checked in — 5.5 MB that nobody
reviews. [`tools/fetch-wordlist.sh`](../tools/fetch-wordlist.sh) puts it in
`artifacts/wordlist/`, and the lane of the parity fetches it and demands it — on every pull request and in the release.
The fetch is the guard: it checks the 685,829 lines and fails loudly, so that a lane cannot run the parity on a
short list and call it a proof (ADR-0058, D19).

## How to run what

```bash
# the fast layer — the rules, without a database
dotnet test tests/Nordmann.LUI.Unit.Tests

# the layer against SQLite
dotnet test tests/Nordmann.LUI.Integration.Tests

# one subject — a folder is a namespace (ADR-0049)
dotnet test tests/Nordmann.LUI.Integration.Tests --filter "FullyQualifiedName~Integration.Tests.Linked"

# the shape of the repository
dotnet test tests/Nordmann.LUI.Architecture.Tests

# everything, as CI runs it — the four projects, one after the other
dotnet test tests/Nordmann.LUI.Unit.Tests
dotnet test tests/Nordmann.LUI.Architecture.Tests
dotnet test tests/Nordmann.LUI.Integration.Tests
dotnet test samples/Lui.Sample.Tests

# the whole solution, the measurement layer included
dotnet test Lui.sln

# the fast local loop: everything but the tests that read the clock (ADR-0050) — CI runs those too
dotnet test Lui.sln --filter "Category!=Timing"

# the modules of the sample's client — plain Node, no install, no build (ADR-0027)
(cd samples/Lui.Sample && npm test)

# the mutation check — all of it, one shard of it, or the one mutation you are writing
bash tools/mutation-check.sh
bash tools/mutation-check.sh --shard 2/4
bash tools/mutation-check.sh --only the-provider-retries-for-thirty-seconds

# the probe of the measured window — here, on this machine, and on the runner (issue #134)
bash tools/allocation-probe.sh --local
bash tools/allocation-probe.sh --runs 20 --parallel 4

# the run under load — the four lanes at once, the performance layer beside them, the whole output kept,
# and the failing test named (issue #154)
bash tools/load-run.sh --runs 20
bash tools/load-run.sh --serial --load none
bash tools/load-run.sh --name artifacts/load-run/<stamp>/run-01-integration.trx
bash tools/load-run.sh --self-test

# the record of the statements and their plans, anew — after a change of a statement or of the schema that is wanted
# (issue #330); read the difference of the files before you commit them
LUI_RECORD_STATEMENTS=1 dotnet test tests/Nordmann.LUI.Integration.Tests --filter "FullyQualifiedName~StatementRecordTests"

# the C# blocks of the tutorial: compiled, run, and compared with the pages (issue #128)
python tools/tutorial-check.py

# a measurement, on purpose — the layer of the measurements, and the scenario
# of the run in tests/Nordmann.LUI.Performance.Tests/performance.scenario.json
dotnet test tests/Nordmann.LUI.Performance.Tests --filter QueryPerformance
```

## The rules the tests follow

| Rule | Where it comes from |
|---|---|
| The name of a test is a sentence that names the rule, not the method | ADR-0049 |
| A test that proves nothing is not green — it is skipped with a reason | ADR-0010, the full-word-list gate |
| A measurement is never a test of behaviour | ADR-0010 |
| A test names the rule it holds up — the paragraph, the decision or the file it belongs to | `AGENTS.md` |
| A change to a rule comes with a change to the test that holds it | `AGENTS.md` |
| A test asserts the order of magnitude of a time, never its milliseconds: a lower bound is strict (load only makes a wait longer), an upper bound has room and says why in the code. A test whose verdict depends on the clock carries `[Trait("Category", "Timing")]` | ADR-0050, guarded by `TimingTraitTests` |
| A test waits for the event it needs, not for a fixed window: a deadline only stops a hang | ADR-0050, issue #94 |

---

## The sample's client

The page of the sample (`samples/Lui.Sample/wwwroot`) is plain ES modules; its tests are the ones Node runs on its own
(`samples/Lui.Sample/client-tests/*.test.js`, `npm test`, nothing to install). They are not rows of the map above — the map
lists C# files — but they are a lane of CI:

| Test file | Proves |
|---|---|
| `presenters.test.js` | for every scenario, with hostile data in every field: every displayed property has an escaped `_highlight` twin and no markup survives — flexdatalist writes the displayed values with `innerHTML` |
| `did-you-mean.test.js` | what counts as a correction worth a question: `correctedTo` there and different from what was typed |
| `settings.test.js` | only what differs from the library's default is sent; the three-valued typo tolerance; the demo latency; the storage that is blocked, broken or holds rubbish |
| `transport.test.js` | the fetch boundary: a new request for an index aborts the one in flight, `cancel(index)` on a keystroke, the envelope on the bus, a refused request and a network error as an empty list |
| `bus.test.js`, `format.test.js` | the event bus; the formatting and `escapeHtml` |

What a browser alone shows — the CSS the library expects from the stylesheet, a policy that refuses an inline style, the
list under the input — was checked in Chromium for PR-011 (typo correction and "Did you mean", groups, the tag picker and add-new, abort while
typing fast, a hostile entry in the recipes and in the tags table); the run is described in the pull request.
