# The tests of LUI

> What kinds of test this repository has, why each exists, how to run it, and what to do when it is red.
>
> A rule of the library is written down in a decision ([`docs/adr`](./adr/README.md)); a test holds it up. This page is
> the way from one to the other: you changed something, a test is red — here is what it protects and where to look.

## In one minute

| Kind | Project | It answers | Time |
|---|---|---|---|
| **Unit** | [`tests/Nordmann.LUI.Unit.Tests`](../tests/Nordmann.LUI.Unit.Tests) | is a rule of the library right on its own — the normalisation, the similarity, the keys? No database. | seconds |
| **Integration** | [`tests/Nordmann.LUI.Integration.Tests`](../tests/Nordmann.LUI.Integration.Tests) | does the library do what it says against a real SQLite file — the schema, the writes, the query, the sync? | a minute |
| **Architecture** | [`tests/Nordmann.LUI.Architecture.Tests`](../tests/Nordmann.LUI.Architecture.Tests) | do the code, the pages and the pipelines keep the rules of the repository? It reads the compiled library and the files on disk. | seconds |
| **Sample** | [`samples/Lui.Sample.Tests`](../samples/Lui.Sample.Tests) | does the sample application work against its own API? | seconds |
| **Measurement** | [`tests/Nordmann.LUI.Performance.Tests`](../tests/Nordmann.LUI.Performance.Tests) | how fast and how large, on this machine? Not a test of behaviour; it runs on purpose. | minutes |

Beside them stands the **mutation check**: it breaks a rule on purpose and expects a test to turn red. It is the proof
that the tests above can fail.

What the CI runs on every pull request, in the order a contributor runs it:

```bash
dotnet build Nordmann.LUI.slnx -c Release
dotnet test tests/Nordmann.LUI.Unit.Tests
dotnet test tests/Nordmann.LUI.Architecture.Tests
dotnet test tests/Nordmann.LUI.Integration.Tests
dotnet test samples/Lui.Sample.Tests
```

## How to run what

| You want | Command | It needs |
|---|---|---|
| one kind | `dotnet test tests/Nordmann.LUI.Unit.Tests` (or another project) | — |
| one subject | `dotnet test tests/Nordmann.LUI.Integration.Tests --filter "FullyQualifiedName~Integration.Tests.Linked"` | a folder is a namespace (ADR-0049) |
| one test | `dotnet test <project> --filter "FullyQualifiedName~<Class>.<Name_of_the_test>"` | — |
| the fast local loop | `dotnet test Nordmann.LUI.slnx --filter "Category!=Timing"` | leaves out the tests that read the clock (ADR-0050); the CI runs those too |
| everything, the measurements included | `dotnet test Nordmann.LUI.slnx` | minutes |
| the client of the sample | `(cd samples/Lui.Sample && npm test)` | Node, nothing to install (ADR-0027) |
| the code of the README against the packed library | `bash tools/package-smoke-test.sh` | — |
| the code of the tutorial | `python3 tools/tutorial-check.py` | — |
| the links of the pages | `python3 tools/link-check.py` | — |
| the parity over the whole word list | `bash tools/fetch-wordlist.sh`, then the integration tests | the list of 685,829 words in `artifacts/wordlist/` (or `LUI_WORDLIST`) |
| the recorded statements, anew | `LUI_RECORD_STATEMENTS=1 dotnet test tests/Nordmann.LUI.Integration.Tests --filter "FullyQualifiedName~StatementRecordTests"` | read the difference of the files before you commit them |
| a measurement | `dotnet test tests/Nordmann.LUI.Performance.Tests --filter BudgetPerformance` | the scenario in `performance.scenario.json` |
| the mutation check | see [below](#the-mutation-check) | minutes for one control, an hour for all |

Two tools belong to a hunt and are run by hand: [`tools/allocation-probe.sh`](../tools/allocation-probe.sh) (the probe
of the measured window, issue #134) and [`tools/load-run.sh`](../tools/load-run.sh) (the four suites at once under load,
with the failing test named, issue #154).

The switches of the environment, all of them off in an ordinary run:

| Variable | What it switches |
|---|---|
| `LUI_WORDLIST` | where the whole word list is, when it is not in `artifacts/wordlist/` |
| `LUI_RECORD_STATEMENTS=1` | the recorded statements are written anew instead of compared |
| `LUI_UPDATE_README=1` | the benchmark tables of `docs/benchmarks.md` are written anew instead of compared — set by `tools/benchmarks.sh` |
| `LUI_ALLOCATION_PROBE` | the probe of the measured window runs — set by its tool and its lane alone |

## The rules every test follows

| Rule | Where it comes from |
|---|---|
| **The name of a test is a sentence that names the rule**, not the method: `A_drop_of_an_index_with_triggers_is_refused_unless_the_triggers_go_too`. A red build is then a list of rules that broke. | ADR-0049 |
| **A folder is a subject and a namespace**, in the tests as in the library. A class is `<Subject>Tests`; a measurement is `<Subject>Performance`. | ADR-0049 |
| **Every test file says in the comment of its class what it proves.** The map below has one row per folder; the sentence on a file lives in the file. | `TestLandscapeTests` |
| **A test that cannot run is skipped with a reason**, never green. | ADR-0051, ADR-0058 |
| **A measurement is never a test of behaviour.** | ADR-0058 |
| **A time is asserted by its order of magnitude**, never by its milliseconds, and a test whose verdict depends on the clock carries `[Trait("Category", "Timing")]`. A test waits for the event it needs, not for a fixed window. | ADR-0050 |
| **A test names the rule it holds up** — the decision or the issue, where there is one — in the comment of its class. The way from a decision to its tests is a search: `grep -rl --include='*.cs' "ADR-0012" tests samples`. | ADR-0019 |
| **A change to a rule comes with a change to its test**, and a new guard comes with a control that shows it red. | `CONTRIBUTING.md`, ADR-0019 |

## Unit tests

**Why.** A rule that needs no database is proved where it is fast: a rule and its table, no file, no connection. That
makes the rule cheap to check and its failure exact — one sentence, one pair of values.

**What belongs here.** The search form of a text, the word starts, the four similarity measures, the keys and their
codec, the payload registry, the ranking, the expression of a multi-word query. A unit test that names a database
(`LuiCatalog`, `TestDatabase`, SQLite) fails an architecture test: it belongs to the integration tests. `Support/`
holds what the tests of several subjects share (`CleanWindow`, the probe).

**The oracle.** LUI has similarity measures of its own. Each is compared with the library it replaces
(`F23.StringSimilarity`) for known pairs, ten thousand random pairs and the lengths 0 to 12, without a tolerance
(ADR-0030). The measures also allocate nothing: 0 bytes in a window of a hundred calls, by the rule of `CleanWindow`
(ADR-0079).

**When one is red.** The message names the two values. A red equivalence test means the measure no longer gives the
number of the reference; a red allocation test prints the windows it measured and the iteration that allocated. The
tests reach internal types of the library (`InternalsVisibleTo`): a unit test may break because an internal type moved,
and then the test moves with it.

## Integration tests

**Why real SQLite, and a file.** LUI is a search on SQLite: FTS5, the rowid, the write-ahead log, the busy timeout, the
size of the file. A mock would prove that the code calls what it thinks it calls — not that the query finds the hit or
that the write is atomic. So every test opens a database file of its own (`TestDatabase`) and deletes it afterwards. Not
`:memory:`: such a database belongs to one connection, and LUI opens a connection per operation out of a pool — every
connection has to see the same database, as in an application.

**What belongs here.** Everything that is visible only with a database: one folder per subject, see
[the map](#the-map-of-the-tests).

**Fixed expectations.** The golden queries write their expectation out — the entries and the order the ranking puts them
in — so that a change of the order is a line of the diff. The schema of an embedded index is compared with a file
([`tests/TestData/golden/embedded-schema.txt`](../tests/TestData/golden/embedded-schema.txt)).

**Two implementations of one rule.** The normalisation exists twice: as SQL — the expressions of the index and its
tokenizer — and as C# (`Normalizer`). `NormalizationParityTests` asks the live tokenizer what it makes of a word and
compares the answer with the C# side — over the sample of the word list in every run, over the whole list in its lane
(ADR-0005).

**The recorded statements.** `StatementRecordTests` runs every operation of the handles once against four shapes of an
index and holds every SQL statement LUI ran, with the plan SQLite gives for it, against the files under
[`Statements/Recorded`](../tests/Nordmann.LUI.Integration.Tests/Statements/Recorded). The record is the place to **read**
the SQL of LUI. A changed statement or plan turns the test red; when the change is wanted, record anew (the command is
above) and read the difference before you commit it. The wording of a plan belongs to the SQLite the provider brings, so
an update of `Microsoft.Data.Sqlite` may change the files. The record does not hold the statements that open a catalog
or the savepoint around a refresh in a transaction of the application (it is no command),
and an operation that only passes on to a recorded one has no part of its own.

**The seams.** Some tests of concurrency have to stop the library at an exact point. For that the library has a handful
of internal members that only the tests set: those of `Database` stand together in `DatabaseSeams`
(`catalog.Database.Seams`); the others stand where they fire, with "seam of the tests" in their comment (in `LuiCatalog`,
`IndexDirectory`, `StoredIndexes`, `TypoDictionaries`, `FrozenPayloadRegistry`). They are no public API.

**Skips.** Two tests need the whole word list and are skipped with a reason when it is not there
(`[FullWordListFact]`); the CI fetches it. The tests about a file or a directory that may not be written are skipped on Windows,
which has no Unix modes, and when the process runs as root, which may write to any file.

**When one is red.** Read the name: it is the rule. Then the message: the tests say what they expected in words. A test
of the folder `Concurrency` that is red once and green on the next run is not noise — open an issue with the output; a
rule that holds only most of the time does not hold.

## Architecture tests

They are four kinds of guard in one project, a folder each. Most read text from disk, not the compiled library.

**`Code` — rules of the code.** `InternalLayeringTests` (the direction of the namespaces), `NamespaceConventionTests` (a
folder is a namespace), the design rules of the public API in four files — `PublicApiBoundaryTests` (synchronous, no web
stack, one namespace, the hosting package extends only the service collection), `PublicApiHandleTests` (one way to a
handle, no write through a linked handle or through the catalog, a call by name takes no piece of a definition, a builder
only describes), `PublicApiResultTests` (results, options and exceptions are sealed and have named members, a report
has no keys and what it computes cannot be set), `PublicApiVocabularyTests` (the words of the surface) —,
`PoolIsolationGuardTests`, `TimingTraitTests`, `SampleClientTests` (the client of the sample: one fetch boundary, no
`innerHTML`).
*Red means:* the change broke a rule of the design. Read the decision the test names before you change the test.

**`Documentation` — guards of the pages.** `PublicApiDocumentationTests` (`docs/api.md` names every public type and
nothing that does not exist), `BenchmarkTablesTests` and `ReadmeBudgetsTests` (the tables equal the reports and the
budget file), `ReadmeProseTests`, `LinkCheckTests`, `AdrIndexTests`, `AdrPathTests`, `TestLandscapeTests` (the map
below).
*Red means:* a page and the code disagree. The usual fix is the page: a new public type gets its row in `docs/api.md`, a
new folder of tests its row in the map, a new decision its row in the index.

**`Build` — guards of the repository and the pipelines.** `RepositoryLayoutTests` (central package versions, two
packages with one version, the allowed dependencies), `LtsLineTests` (the LTS line of .NET), `WorkflowRulesTests`
(actions pinned, images named, timeouts), `PerformanceLaneTests`, `LuiBudgetsTests`.
*Red means:* a project file, a workflow or the budget file left a rule. The message names the file and the rule.

**`History` — guards of what is gone.** `RemovedMembersTests` (no page teaches a member that was removed; it stays
until 1.0.0).
*Red means:* a page names a member that no longer exists. Write the page with the member that replaced it.

## What the compiler already checks

No test is written for these; the build fails by itself.

- **The public API.** Every public member is a line of `PublicAPI.Shipped.txt` or `PublicAPI.Unshipped.txt` of its
  package (ADR-0089). A new, changed or removed member fails the build (RS0016, RS0017) until the file says so — and the
  line shows up in the pull request.
- **The comments of the public API.** A public member without an XML comment fails the build.
- **The analyzers and the format.** Warnings are errors; `dotnet format --verify-no-changes` is a check of its own.
- **The package versions.** A version in a project file instead of `Directory.Packages.props` is refused (NU1008).

## Measurements

**Why they are no tests.** A test asserts a rule: true or false on every machine. A measurement asserts a number about a
machine. Mixed into the tests they make the suite red when a runner is busy, and a suite that is red without a fault
teaches its readers to ignore red. So the measurements have a project of their own, and no lane of a pull request runs
it.

**The budgets.** One file, [`budgets.json`](../tests/Nordmann.LUI.Testing/Budgets/budgets.json), holds every promise:
its scenario, its limit, its unit, its kind (ADR-0056). `BudgetPerformance` measures against it. A **size** (a file, the
memory) is asserted on every machine. A **time** is asserted only on the machine of the record and reported elsewhere
(ADR-0041). A budget whose scenario the run does not reach — the corpus of words has 1.9 million entries, the scenario
of the query budgets names three million — is reported, not asserted (issue #176). One exception: the allocation of a
query is asserted at every number of entries, because a query reads at most its budget of candidates (issue #456).

**The scenario** of a run is
[`performance.scenario.json`](../tests/Nordmann.LUI.Performance.Tests/performance.scenario.json): the prefix length of
the corpus, the batch, the machine. The weekly lane ([`performance.yml`](../.github/workflows/performance.yml), Monday
night and by hand) writes its own before it measures. Change the file for a run of your own and do not commit it.

**The benchmarks** ([`benchmarks/Nordmann.LUI.Benchmarks`](../benchmarks/Nordmann.LUI.Benchmarks), BenchmarkDotNet) give
the means of a query, a write and an open; [`tools/benchmarks.sh`](../tools/benchmarks.sh) runs them (about forty
minutes) and writes the reports whose tables the record shows. The numbers, the machine and the rules of a comparison are in
[`docs/benchmarks.md`](./benchmarks.md).

**When one is red.** A missed size is a regression: find the change. A missed time on the machine of the record is one
too; on any other machine it is only reported.

## Sample tests

[`samples/Lui.Sample.Tests`](../samples/Lui.Sample.Tests) starts the sample application on a real Kestrel and asks its
API: the routes, the bulk indexes, the pattern of the host. The page of the sample is plain ES modules; their tests run
in Node (`samples/Lui.Sample/client-tests/*.test.js`, `npm test`): the presenters escape every displayed value, the
transport aborts the request in flight, the settings send only what differs from the default. They are a lane of the CI
and no rows of the map.

## The mutation check

**Why.** A test that never fails proves nothing: it may assert the wrong thing, or nothing at all.
[`tools/mutation-check.sh`](../tools/mutation-check.sh) runs about 320 **controls**; they are in
[`tools/mutations`](../tools/mutations), one file per theme — the repository, the public API, a linked index, the typo
tolerance and so on. Each breaks one rule on purpose in a copy of the
repository — one `sed` over one line, mostly — and expects a named guard to react. A run has one copy: git puts it back
before the next control, and what the build wrote stays, so a control builds only what its mutation changed (#458).

**How a control is caught.** It says so itself:

| The control | It passes when |
|---|---|
| `expect_caught <name> <project> <filter> <mutation>` | the test of the filter runs and **fails**. A build that refuses the mutation is a failure: the test was never asked. |
| `expect_refused <name> <project> <error> <reason> <mutation>` | the build refuses the mutation with exactly that error — the toolchain is the guard on purpose. |
| `expect_command_caught <name> <command> <mutation> <text>` | the command fails and its output names the text — the guard is a tool, not a test (the tutorial check). |
| `expect_pass <name> <project> <filter>` | the filter is green on the clean tree. |

**How to run it.**

```bash
bash tools/mutation-check.sh --only <name>   # the one control you are writing
bash tools/mutation-check.sh --check         # does every mutation still change a file? Seconds, nothing is built
bash tools/mutation-check.sh --list          # every control: its name, how it is caught, its project, its filter
bash tools/mutation-check.sh --shard 2/4     # every fourth control, as one job of the CI
bash tools/mutation-check.sh                 # all of them
```

**A control goes stale silently.** Its mutation is a pattern over a line of the code; when the line changes, the
pattern matches nothing, the mutation changes nothing and the control proves nothing. `--check` applies every mutation
to one copy of the repository and names the ones that change no file; the CI runs it before the build. It does not see
a control that changes more than one thing — two patterns, or a pattern and a new file — of which one went stale: the
long run stays the proof.

**How to read a line.**

| The line | It means | What to do |
|---|---|---|
| `PASS  <name>: CAUGHT BY TEST`, `CAUGHT BY THE COMMAND`, `REFUSED BY BUILD (<code>)` | the guard bites, in the way the control names | nothing |
| `FAIL  <name>: the mutation changed nothing — …` | the pattern of the control no longer matches the line it was written for | repair the pattern |
| `FAIL  <name>: no test caught the mutation` | the mutation was applied and the test stayed green | the test does not hold the rule: repair the test |
| `FAIL  <name>: REFUSED BY BUILD — …` | the mutation does not compile, so the test never ran | rewrite the mutation so that it builds |
| `FAIL  <name>: the filter matches no test — the script is broken` | the test was renamed or removed | repair the filter |

**How to write a control.** Write the test, see it green. Break the rule in the source by hand, see the test red, and
note the smallest change that did it. Put that change into a control in the file of its theme under `tools/mutations`, with a
comment that says which rule it breaks, and run it with `--only`. A change to a line that a control rewrites takes the control with
it: `--check` names it, and its pattern is repaired in the same pull request.

## A new test

1. **The kind.** A rule without a database is a unit test, a rule about SQLite an integration test, a rule about the
   shape of the code, the pages or the pipelines an architecture test.
2. **The file.** The subject of the rule is the folder. A new behaviour of a subject goes into the file of that subject,
   not into a new file named after the change that brought it.
3. **The name.** A sentence that names the rule.
4. **The comment of the class** says what the file proves. A new folder gets a row in the map.
5. **Seen red.** Run the test against the code before the change: it has to fail for the reason it was written for.
6. **The control.** A rule the guards hold up gets its control in the mutation check.
7. **The clock.** A verdict that depends on the clock carries the trait `Category=Timing`.

## What is deliberately not done

- **No mocks of SQLite.** The behaviour under test is the behaviour of the database.
- **No coverage gate.** Coverage counts the lines that ran; it says nothing about the rules that are held up.
- **No time budgets in the CI of a pull request.** A time belongs to the machine it was measured on.
- **No mutation-testing library.** A library changes the code by itself and counts what the tests catch; the controls
  here are named changes, each with the guard that has to catch it — in the pages and the pipelines too.

## The lanes of the CI

The gates of a pull request are in [`ci.yml`](../.github/workflows/ci.yml). Every job that builds sets itself up the same way
([`.github/actions/setup`](../.github/actions/setup/action.yml): the SDK of [`global.json`](../global.json), the restore
in locked mode — ADR-0088), and every job names its image and has a timeout; a `dotnet test` step of a
workflow stops a test that hangs for ten minutes with a dump (ADR-0047, `WorkflowRulesTests`).

| Lane | What it runs | What it is there for |
|---|---|---|
| static-analysis | `dotnet format --verify-no-changes`, then the build with the analyzers | required; a red job names a rule, not a test |
| dependency-scan | `dotnet list package --vulnerable --include-transitive` | required; a package with a known vulnerability fails the pull request |
| build-and-test | the check of the controls (`--check`), then unit, architecture, integration, the sample and its client — in the zone `Asia/Kolkata` and the locale `de_DE.UTF-8` | required; the whole tree, on a machine whose zone and locale the tests must not depend on |
| Workflows · actionlint | every workflow | a mistake in the workflow of the release is found on the pull request (ADR-0048) |
| The normalisation parity over the whole word list | the two tests that need the 685,829 words, after the fetch | the normalisation exists twice, as SQL and as C#, and the two have to agree (ADR-0005) |
| The guards bite | the mutation check in four shards, and one job that waits for the four | a green test proves nothing until it has been seen red (ADR-0019) |
| Package · Smoke test | the packed library in a throwaway application, the tutorial check, the self-test of the run under load | the code of the README and of the tutorial is part of the test (issues #128, #154) |
| Windows | unit, architecture, integration and the sample on `windows-2025` | the paths, the pragmas and the case of the file names (issue #67) |
| The probe of the measured window | the unit tests with the probe armed — only on a dispatch with `allocation_probe=1` | the hunt of issue #134 |
| **Publish** (a tag `v*`) | the tag against the version and `main`, then every lane above, then the push | a release passes exactly the gates of a pull request; the tag is the owner's approval (ADR-0048, ADR-0090) |
| **Performance** (Monday night, by hand) | `BudgetPerformance` | the budgets; a time is reported, a size is asserted (ADR-0041) |

Dependabot ([`.github/dependabot.yml`](../.github/dependabot.yml)) moves the pins — the actions, the packages, the SDK —
weekly, each as a pull request through every lane.

## The map of the tests

One row per folder that holds a test. **The map is a guard:**
[`TestLandscapeTests`](../tests/Nordmann.LUI.Architecture.Tests/Documentation/TestLandscapeTests.cs) fails when a folder with a test
is not listed, when a row names a folder that holds none, or when the kind of a row is not the kind of its project. What
a single file proves is the comment of its class — the guard holds that every test file has one.

| Folder | Kind | What its tests prove |
|---|---|---|
| [`Text`](../tests/Nordmann.LUI.Unit.Tests/Text) | Unit | the search form and the compact form of a text, the German transliteration, the word starts; the form in the buffer equals the form as a string |
| [`Similarity`](../tests/Nordmann.LUI.Unit.Tests/Similarity) | Unit | the four similarity measures: the number of the library they replace, no allocation; and the rule of the clean window itself |
| [`Keys`](../tests/Nordmann.LUI.Unit.Tests/Keys) | Unit | the key types: their codec, their conversion to and from text, the keys of a linked table |
| [`Payload`](../tests/Nordmann.LUI.Unit.Tests/Payload) | Unit | the payload registry, the serializer, the name under which a payload type is stored |
| [`Querying`](../tests/Nordmann.LUI.Unit.Tests/Querying) | Unit | the ranking, the FTS5 expression of a multi-word input, the names of the parameters of a hit |
| [`Typos`](../tests/Nordmann.LUI.Unit.Tests/Typos) | Unit | the state of a typo dictionary |
| [`Storage`](../tests/Nordmann.LUI.Unit.Tests/Storage) | Unit | the gate of the writers: one at a time, in the order they asked |
| [`Package`](../tests/Nordmann.LUI.Unit.Tests/Package) | Unit | the identity of the package: its name and its version |
| [`Testing`](../tests/Nordmann.LUI.Unit.Tests/Testing) | Unit | the helpers of the tests: when a budget is asserted and when it is only reported, and the reader of a corpus file |
| [`Catalog`](../tests/Nordmann.LUI.Integration.Tests/Catalog) | Integration | the catalog: the ways to open a file, the pragmas, read-only, the definition of an index and its mismatch, the handles and their lifetime, `Initialize`, the format of the file |
| [`Embedded`](../tests/Nordmann.LUI.Integration.Tests/Embedded) | Integration | an embedded index: single writes and batches, the payload and its fingerprint, the weights, the merge of the search index, the schema |
| [`Linked`](../tests/Nordmann.LUI.Integration.Tests/Linked) | Integration | a linked index over a table of the application: the sync in batches, the triggers and the outbox, text keys, the rows that did not change, the state of the index |
| [`Querying`](../tests/Nordmann.LUI.Integration.Tests/Querying) | Integration | a query: single-word and multi-word, the golden queries, the prefix path, the payload of a hit, the explanation |
| [`Typos`](../tests/Nordmann.LUI.Integration.Tests/Typos) | Integration | the typo tolerance: the distance, the reach, the dictionary and its life, the contract with the library behind it, the quality of the correction |
| [`Maintenance`](../tests/Nordmann.LUI.Integration.Tests/Maintenance) | Integration | `Check`, `Rebuild`, `Optimize` and `CheckPayloads`, by a handle and by name |
| [`Concurrency`](../tests/Nordmann.LUI.Integration.Tests/Concurrency) | Integration | readers beside a writer, the lock of the writers, the busy timeout, two catalogs on one file, calls that open at the same time |
| [`Hosting`](../tests/Nordmann.LUI.Integration.Tests/Hosting) | Integration | the package `Nordmann.LUI.Hosting`: the registration, the initializer of a host, the outbox service |
| [`Normalization`](../tests/Nordmann.LUI.Integration.Tests/Normalization) | Integration | the normalisation as SQL equals the normalisation as C# — over the sample and over the whole word list — and the noncharacters |
| [`Statements`](../tests/Nordmann.LUI.Integration.Tests/Statements) | Integration | every statement LUI runs, with its plan, equals the record |
| [`Allocation`](../tests/Nordmann.LUI.Integration.Tests/Allocation) | Integration | what a write and a query allocate: a write takes a connection of the pool and no more, a query lends its buffers again |
| [`Code`](../tests/Nordmann.LUI.Architecture.Tests/Code) | Architecture | the rules of the code: the direction of the namespaces, a folder is a namespace, the design of the public API, the trait of the clock, the pools of the connections, the client of the sample |
| [`Documentation`](../tests/Nordmann.LUI.Architecture.Tests/Documentation) | Architecture | the pages equal the code: the API page, the tables of the benchmarks and of the budgets, the links, the index and the paths of the decisions, this map |
| [`Build`](../tests/Nordmann.LUI.Architecture.Tests/Build) | Architecture | the wiring of the repository: one place for versions, the line of .NET, the pipelines, the lane of the measurements, the file of the budgets |
| [`History`](../tests/Nordmann.LUI.Architecture.Tests/History) | Architecture | no page teaches a member that was removed |
| [`Lui.Sample.Tests`](../samples/Lui.Sample.Tests) | Sample | the sample application against its API |
| [`Nordmann.LUI.Performance.Tests`](../tests/Nordmann.LUI.Performance.Tests) | Performance | the measurements: the budgets, a query, a sync, the typo dictionary, a linked index, a batch — and the reader of the scenario |

## What the tests share

[`tests/Nordmann.LUI.Testing`](../tests/Nordmann.LUI.Testing) holds the helpers; it has no tests of its own.

| Helper | What it is for |
|---|---|
| `TestDatabase` | a database file of its own for one test, deleted afterwards |
| `Repository` | the root of the repository on disk and its files — the architecture tests read the source, not a hand-written list |
| `TestFiles` | the paths of the test data, in one place |
| `Corpus`, `CorpusFile`, `CorpusKind` | a corpus of the measurements and the reader of its file (ADR-0059) |
| `LuiBudgets`, `PerformanceBudget`, `BudgetMachine`, `BudgetTargetMissedException` | the budgets out of their file, and the rule of the machine (ADR-0056, ADR-0041) |
| `BenchmarkHits` | the cell of a report line that measures no query (ADR-0060) |
| `FullWordListFactAttribute`, `WordListGate` | the gate of the whole word list |
| `Chip`, `RecipeCard`, `TypoMaker` | a payload, the data of the sample, and the typos the tests type |

[`tests/TestData`](../tests/TestData) holds the files the tests read.

| File | What it is |
|---|---|
| [`wordlist/german-words.sample.txt`](../tests/TestData/wordlist/german-words.sample.txt) | every 97th word of the German word list: 7,071 words |
| [`wordlist/edge-cases.txt`](../tests/TestData/wordlist/edge-cases.txt) | the characters a stride does not reach: umlauts, ß, accents, ligatures, decomposed forms |
| [`golden/embedded-schema.txt`](../tests/TestData/golden/embedded-schema.txt) | the schema of an embedded index |
| [`corpora/words.txt.gz`](../tests/TestData/corpora/words.txt.gz) | 1,908,798 German words with a derived weight (ADR-0059) |
| [`corpora/wiki-titles.tsv.gz`](../tests/TestData/corpora/wiki-titles.tsv.gz) | the first 1,000,000 of the 5,167,623 titles of the German Wikipedia, in the order of their hash |

The whole German word list (685,829 words) is not in the repository.
[`tools/fetch-wordlist.sh`](../tools/fetch-wordlist.sh) puts it into `artifacts/wordlist/` and counts its lines: a lane
cannot run the parity over a short list and call it a proof (ADR-0058).
