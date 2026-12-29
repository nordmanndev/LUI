# Contributing to LUI

> **The working rules of this repository.** They stand here, in full: a reader of
> the repository needs nothing outside it to work on it.
>
> LUI is a **NuGet library**. It is not an application, it has no domain, no
> tenants and no HTTP surface. The rules below are the rules of *this*
> repository — of a library, and of this one.

## Before a pull request

The gates of `.github/workflows/ci.yml`, as a contributor runs them:

```bash
dotnet build Nordmann.LUI.slnx -c Release   # warnings are errors
dotnet test tests/Nordmann.LUI.Unit.Tests -c Release
dotnet test tests/Nordmann.LUI.Architecture.Tests -c Release
dotnet test tests/Nordmann.LUI.Integration.Tests -c Release
dotnet test samples/Lui.Sample.Tests -c Release
(cd samples/Lui.Sample && npm test)      # the sample's client
dotnet format Nordmann.LUI.slnx --verify-no-changes
dotnet list Nordmann.LUI.slnx package --vulnerable --include-transitive   # no known vulnerable package
python3 tools/link-check.py              # every relative link resolves (the CI runs it in LinkCheckTests)
bash tools/package-smoke-test.sh         # packs the packages and runs the README against them
python3 tools/tutorial-check.py          # the C# blocks of the tutorial, against the library
bash tools/load-run.sh --self-test       # the run under load names the test that failed
bash tools/mutation-check.sh --check     # the controls of the mutation check still match their lines (seconds)
bash tools/mutation-check.sh             # the guards bite (long; the CI runs it in four shards)
```

The CI runs the suites in the zone `Asia/Kolkata` and the locale `de_DE.UTF-8`
(`TZ=Asia/Kolkata LANG=de_DE.UTF-8` before `dotnet test` does the same here):
what a test asserts must depend on neither. `git ls-files .agents` must print
nothing (the CI fails otherwise). Three gates
of the CI need more than the repository: the parity over the whole word list
(`bash tools/fetch-wordlist.sh` fetches it; the integration tests that need it
are skipped with a reason until it is there), `actionlint` over the workflows,
and the same suites on Windows.

The measurement layer (`tests/Nordmann.LUI.Performance.Tests`, ADR-0058) runs
when somebody asks for it, not before every pull request; how is in
[`docs/testing.md`](./docs/testing.md), and the lane that runs it on a schedule is in
[`docs/benchmarks.md`](./docs/benchmarks.md#the-lane).

## Read these first, in order

1. [`README.md`](./README.md) — what LUI is, and what it is not
2. [`docs/adr/`](./docs/adr/README.md) — the decisions, and why. **They are the
   contract of the library** (ADR-0061): where the code and a decision disagree,
   the difference becomes a new ADR
3. [`docs/api.md`](./docs/api.md) — the public API, described member by member;
   a test holds it up against the assemblies
4. [`docs/normalization.md`](./docs/normalization.md) — the normalisation
   rule, and what was *measured* about the half of it that lives inside SQLite
5. [`docs/architecture/alignment.md`](./docs/architecture/alignment.md) — what
   applies to a library, and what does not
6. [`docs/testing.md`](./docs/testing.md) — the tests: the kinds, why each
   exists, how to run it, how to read a failure. Its map of the folders is a
   guard (ADR-0019)

## Always / Never / Ask

- ✅ Always keep `docs/adr/` current: a decision that changes the public API,
  the schema or the dependency set gets an ADR **in the same pull request**.
  Where the code and a decision disagree, the difference becomes an ADR, and
  the ADR is the newer truth (ADR-0061).
- ✅ Always update `CHANGELOG.md` when the public API changes — with a
  **migration note**, not a line of prose.
- ✅ Always update [`docs/api.md`](./docs/api.md) when the public API changes: a
  public type that is not on the page fails the build
  (`PublicApiDocumentationTests`).
- ✅ Always record a change of the public API in the `PublicAPI.Unshipped.txt`
  of its package (`src/Nordmann.LUI/`, `src/Nordmann.LUI.Hosting/`): the
  compiler compares every public member with `PublicAPI.Shipped.txt` and
  `PublicAPI.Unshipped.txt`, and a member that is not in them, or one that is
  gone, fails the build (RS0016, RS0017). The release moves the lines of
  `Unshipped` to `Shipped` (ADR-0089, [`docs/release.md`](./docs/release.md)).
- ✅ Always measure: a performance claim without a measurement is a rumour. The
  **budgets live in one file** —
  [`tests/Nordmann.LUI.Testing/Budgets/budgets.json`](./tests/Nordmann.LUI.Testing/Budgets/budgets.json)
  (ADR-0056) — and the measured values live in the record,
  [`docs/benchmarks.md`](./docs/benchmarks.md), beside the machine they were
  measured on.
- ✅ Always run `dotnet test` **and** `dotnet pack` before opening a pull request
  (the smoke test packs).
- ✅ Always write a test **red first**: a test that was never seen failing
  proves nothing. The guards of the repository are no exception —
  `tools/mutation-check.sh` mutates them and expects them to bite.
- ❌ Never edit `Directory.Build.props`, `Directory.Build.targets`,
  `.globalconfig` or `Directory.Packages.props` without an ADR — here it bites
  hardest, because the dependency set *is* the package's contract.
- ❌ Never change `.editorconfig` or `Directory.Build.props` by hand: they are
  the Nordmann standards' files, taken with the sync, and the only line LUI
  sets in them is the `<Version>` (ADR-0088). LUI's own settings live in
  `.globalconfig`, `tests/.editorconfig`, `samples/Lui.Sample.Tests/.editorconfig`
  and `Directory.Build.targets`.
- ✅ A change of a package reference comes with its `packages.lock.json`:
  `dotnet restore Nordmann.LUI.slnx` writes it, and CI restores with
  `--locked-mode`, so a stale lock file fails the build (ADR-0088).
- ❌ Never let the README show an API the code does not have. Every C# block
  in the README is compiled and executed by the package smoke test.
- ❌ Never break the public API without a new minor version, a migration note in `CHANGELOG.md` and an ADR of its own.
  Breaks are allowed until 1.0.0 (ADR-0071: `0.x` promises no stable API; the freeze begins with 1.0.0, and the freeze clause of ADR-0069 is
  superseded), but each one needs a reason that makes the API clearer. Old members are removed directly — **no `[Obsolete]`
  bridges before 1.0.0**; the migration note is the bridge. From 1.0.0 on the API grows and never shrinks, and a break needs a major version (ADR-0026, ADR-0071).
  A break is a removed or renamed member, a new optional parameter on an existing method (it is a new overload), a new abstract member of an
  interface (it is a default member, or a break), a renamed enum value, a renumbered enum value and a new positional
  parameter of a record.
- ❌ Never add a NuGet dependency to `Nordmann.LUI` or `Nordmann.LUI.Hosting`
  without an ADR — even a transitive one. The core takes no `Microsoft.Extensions.*`
  package: that is the hosting package's (ADR-0018).
- ❌ Never touch `lui_*` tables by hand. They belong to the library; the
  application writes through the index API, or (in `Linked` mode) to its own
  table and tells the index with `Refresh`/`Sync` — or through triggers it
  created on purpose.
- ❌ Never let the library change the schema of a `Linked` index's host table on
  its own: no column, no index, no trigger unless the application calls for one
  (owner's decision, ADR-0015).
- ❌ Never lower a promise quietly. A budget that is missed is measured again and
  decided again, with an ADR and a record — it is not lowered in passing
  (ADR-0020, ADR-0040).
- ❌ Never leave a folder of tests out of the map of the tests
  ([`docs/testing.md`](./docs/testing.md)), or a test file without a comment on
  its class that says what it proves: both fail the build
  (`TestLandscapeTests`).
- ❌ Never point at a document that is gone. The specification was deleted
  (ADR-0061): every reference to one of its sections points at the ADR or the
  page that carries the same rule. A link to a file that is gone fails the
  build (`LinkCheckTests`).
- ❌ Never commit anonymously: every commit carries the identity of its author —
  `Claude <noreply@anthropic.com>` for the work of the agent, the owner's own
  identity for the owner's commits.
- ❌ Never quote or name an internal document in a committed file, a commit
  message, an issue, a pull request or a comment: the repository is public. A
  decision is argued in LUI's own words, in its ADR.
- ❓ Ask before: changing the schema of a `Linked` index's host table, raising
  the candidate budget above 500, changing the normalisation rule, or
  publishing a release.

## The workflow

Work is **issue-driven**, one pull request per issue.

**The issues.** An issue says what it is by its GitHub issue type, and its
state and priority by four labels:

- a **Feature** is an outcome that takes two or more Tasks; its Tasks hang
  below it as sub-issues, and an epic is a Feature;
- a **Task** is one unit of work and exactly one pull request;
- a **Bug** is a difference between the code and the contract (the ADRs);
- `ready`: the issue is scoped — its acceptance criteria can be checked — and
  can be picked up;
- `blocked`: it waits on something outside it, named in the issue;
- `prio:high` and `prio:low`: the order within a milestone; an issue without
  either is in the middle;
- a milestone is named like the version it ships in (`v0.8.0`).

The templates are `feature.md`, `task.md` and `bug.md`; a blank issue stays
possible and gets its type in triage. A decision is written as an ADR in the
pull request of its Task: there is no ADR template. An issue that is being
worked on has its pull request linked; there is no label for it.

Only the four labels `ready`, `blocked`, `prio:high` and `prio:low` carry the
state and the priority of an issue. The labels of Dependabot (`dependencies`,
`.NET`, `github_actions`, `dotnet_sdk_package_manager`) mark its pull requests,
and GitHub's default labels, like any other label, carry no meaning of their
own.

Every pull request has:

1. a **Verification** section with the *test output*, not the words "I ran the
   tests";
2. the tests that changed — a new rule without a new test does not exist;
3. a `CHANGELOG.md` entry if the public API moved;
4. a commit whose subject says what the change is, and whose body says **why**:
   `<type>(<scope>): <subject> (#<issue>, ADR-<number>)`.

**One long-lived branch, `main`** (GitHub Flow, [ADR-0086](./docs/adr/0086-one-long-lived-branch-main.md)):

- every issue branches from `main` as `<type>/<issue>-<slug>` and comes back
  through **one pull request**, merged by squash;
- a Feature that takes several pull requests is built on its own branch
  `feature/<issue>-<slug>`, cut from `main`: the pull requests of its Tasks
  target that branch, and one pull request brings it to `main`;
- a release is a pull request on `main` that stamps the version and the
  CHANGELOG, then the tag `vX.Y.Z` on `main`
  ([the release](./docs/release.md)).

**`.agents/` is a local folder** that git ignores
([ADR-0087](./docs/adr/0087-the-decisions-live-in-docs-adr-and-agents-is-local.md)):
nothing in it is committed, and nothing links into it.

**Who merges.** The owner merges, or lets the agent merge a pull request whose
review found nothing to fix and whose CI is green on its last commit. Nobody
pushes to `main` directly, and nobody merges a pull request with a red check.

## The one rule that is specific to this repository

**The truth of this repository is in this repository.** The decisions live in
[`docs/adr/`](./docs/adr/README.md) with their reason, the behaviour of the library
is written down in the ADR that carries it and on the
[API page](./docs/api.md), and the budgets live in one file
([`tests/Nordmann.LUI.Testing/Budgets/budgets.json`](./tests/Nordmann.LUI.Testing/Budgets/budgets.json),
ADR-0056). No document outside the repository is part of it — a reader who has
only the repository knows everything a change needs to know.

Where the code and a decision disagree, the difference becomes an ADR, and the
ADR is the newer truth. A decision that changes gets a new ADR: the old record
stays and says that it was superseded.
