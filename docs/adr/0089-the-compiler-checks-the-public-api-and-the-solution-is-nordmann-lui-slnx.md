# 0089 — The compiler checks the public API, and the solution is `Nordmann.LUI.slnx`

- **Status:** Accepted (owner, 2026-12-19)
- **Date:** 2026-12-19
- **Supersedes:** —
- **Builds on:** [0004](./0004-dependencies.md) (the dependency set),
  [0026](./0026-the-public-api-from-0-1-0-on-grows-only-additively.md) and
  [0071](./0071-the-freeze-comes-with-1-0-0.md) (what a change of the public API may be),
  [0048](./0048-the-release-is-the-pull-request-gate-the-owner-and-a-key-of-one-hour.md) (the release)
- **Affects:**
  - `src/Nordmann.LUI/PublicAPI.Shipped.txt`, `src/Nordmann.LUI/PublicAPI.Unshipped.txt`,
    `src/Nordmann.LUI.Hosting/PublicAPI.Shipped.txt`, `src/Nordmann.LUI.Hosting/PublicAPI.Unshipped.txt` (new)
  - `src/Nordmann.LUI/Nordmann.LUI.csproj`, `src/Nordmann.LUI.Hosting/Nordmann.LUI.Hosting.csproj`,
    `Directory.Packages.props`, `.github/dependabot.yml` — the analyzer, at build time only
  - `tests/Nordmann.LUI.Architecture.Tests/Code/PublicApiResultTests.cs`, `tests/Nordmann.LUI.Architecture.Tests/Code/PublicApiHandleTests.cs` — the member lists the compiler now checks are
    gone; what the files do not record stays
  - `tests/Nordmann.LUI.Architecture.Tests/Build/RepositoryLayoutTests.cs`, `tests/Nordmann.LUI.Architecture.Tests/Build/LtsLineTests.cs`
    — the analyzer is a documented dependency, with versions of its own
  - `Nordmann.LUI.slnx` (new, replaces `Lui.sln`), `.github/actions/setup/action.yml`, `.github/workflows/ci.yml`,
    `.github/workflows/performance.yml`, `tools/load-run.sh`, `AGENTS.md`, `CONTRIBUTING.md`,
    `.github/pull_request_template.md`, `docs/testing.md` — the new name
  - `docs/release.md` — the release ships the public API
  - `tools/mutation-check.sh` — a mutation of the public surface records its change (`declare_public_api`), and an `RS`
    error counts as a refusal of the build
  - `src/Nordmann.LUI/packages.lock.json`, `src/Nordmann.LUI.Hosting/packages.lock.json`,
    `tests/Nordmann.LUI.Architecture.Tests/Documentation/AdrPathTests.cs` (`.slnx`), `docs/adr/README.md`,
    `docs/architecture/alignment.md`
  - a note in ADR-0004, and a sentence in ADR-0076
- **Issues:** [#397](https://github.com/nordmanndev/LUI/issues/397) (Feature
  [#221](https://github.com/nordmanndev/LUI/issues/221))

## Context

LUI's public API is a contract (ADR-0026, ADR-0071). Until now three things held it:

- `docs/api.md` describes it member by member, and `PublicApiDocumentationTests` keeps the page and the code in step;
- `PublicApiShapeTests` holds the design rules of the surface (synchronous, one namespace, one prefix, the exceptions,
  the key types, the handles) — and, for the types of the rounds 0.4.0 and 0.5.0, the full list of their members,
  written out by hand in the test;
- a reviewer who reads the diff.

A list of members written by hand covers the types someone thought of. A public member added to any other type passed
every test, and the only place that showed it was the diff. The analyzer `Microsoft.CodeAnalysis.PublicApiAnalyzers`
does the same work for every public member of a package: the build compares the compiled surface with two files of
the project, and a difference fails it.

The solution file `Lui.sln` was in the old format, and its name was not the name of the package.

## Decision

- **Both packages reference `Microsoft.CodeAnalysis.PublicApiAnalyzers`**, at build time only (`PrivateAssets="all"`).
  The version is pinned in `Directory.Packages.props`; its versions are the ones of the compiler (5.x), not the ones of
  .NET, so the guard of the line of .NET 10 (`LtsLineTests`) names it beside `Microsoft.NET.Test.Sdk`, and Dependabot
  updates it in the group `test-and-build`.
- **The baseline is the API of 0.6.0.** `PublicAPI.Shipped.txt` of each package holds every public member of the
  release 0.6.0, written by the analyzer's own fix; `PublicAPI.Unshipped.txt` holds only `#nullable enable`. The
  nullability of every member is part of the line.
- **A change of the public API fails the build until the file says it.** A new member is RS0016, a changed or removed
  one RS0017. The pull request that changes the API adds the line to `PublicAPI.Unshipped.txt` (or marks a removed
  one `*REMOVED*`), beside the `CHANGELOG.md` note and `docs/api.md`. The diff of the file is the surface change,
  for every type.
- **The release ships the API.** The release pull request moves the lines of `Unshipped` to `Shipped` and leaves
  `#nullable enable` (`docs/release.md`).
- **No finding on the 0.6.0 API is suppressed.** With the baseline shipped, the analyzer's rules about members being
  added (RS0026, RS0027: optional parameters across overloads) have nothing to report; they apply to a member that
  is added from now on, and a finding then is decided in that pull request. The API of 0.6.0 is not changed to
  please the analyzer.
- **The tests keep what the files do not record.** The analyzer records the members, their signatures with
  nullability and optional values, `init` accessors, constructors, the values of the enums and the members a record
  generates. It does not record whether a class is sealed, which properties are `required`, the base type, generic
  constraints, `[Flags]`, the defaults of an option, or the rules of the design (synchronous, no web types, one
  namespace, the exceptions and that only the library throws them, one `Initialize`, no `Deconstruct`, no write on a
  linked handle, no handle, entry, type argument, definition or content in the maintenance by name, the named properties of `LuiIndexInfo`, no
  serializer on a definition, no catch-all in the payload registry, an
  immutable definition, every step of `Initialize` on by default, the one constructor of an entry, `init` and not `set`
  in the whole library and no collection handed out to be changed, no text on a linked handle and none without its payload on a handle with one, the named members
  of a linked handle, only the builder of its kind for a definition, no conversion by position and no tuple in or out, no found positions and the named members
  of a hit and a result, the catalog as the only way to a handle, no untyped payload, a payload check only on the embedded handle with a payload, a definition with reference equality, the key and text of an
  entry set once in its constructor, the vocabulary). A rule of the design is one that a new member breaks even with its line in
  `PublicAPI.Unshipped.txt`: the file then says the member is there on purpose, and only the test says it must not be. `PublicApiShapeTests` drops the
  member lists that the files now hold — the tables of the typed handles, the registry and the payload variants; the
  member lists of the options, the report, the progress and the exception of `Initialize` and of the outbox options;
  the properties of the key, format and sync-in-progress exceptions and of the linked sync report; the maintenance
  calls of the catalog and the typed properties of `LuiIndexInfo` (their names are kept); the names and numbers of `LuiKeyType`, `LuiIndexSource`,
  `LuiInitializeStep` and `LuiInitializationNeeds` — and keeps everything else.
  `PublicApiDocumentationTests` stays as it is: the analyzer knows nothing of `docs/api.md`.
- **The solution is `Nordmann.LUI.slnx`**, the XML format of the current SDK (`dotnet sln migrate`), named after the
  package. It holds the same projects and the same configurations as `Lui.sln`. Every script, workflow, action and
  document names it; the records and the CHANGELOG keep the old name as history.

## Consequences

- A public member cannot reach a release without a line in a file that the pull request shows.
- Two files per package grow with the API, and the release pull request touches them.
- The design rules of the surface stay in one test class, and the exact member list lives where the compiler reads it.

## Note (2026-12-29, issue #406) — proposed, until the owner accepts it

The rules of the design that the tests keep (decision "The tests keep what the files do not record") have seven more.
Each of them was a gap: a new public member with its line in `PublicAPI.Unshipped.txt` built and passed.

- **The catalog has its named members.** A `Write(name, key, text)` under a new name is no maintenance call; a
  member that joins the catalog is named in the test, with the reason that it writes no entry.
- **A call by name takes no piece of a definition**: no type of the library that a property of `LuiIndexInfo` has
  (a key type, a kind, a source, a typo setting or a state). An index is used as it is stored (ADR-0076, decision 3).
- **A builder only describes**: no public constructor and no static factory, nothing to read, and every method hands
  back a builder.
- **The hosting package extends the service collection with `AddLui` and `AddLuiOutbox`**, and nothing else.
- **`LuiIntegrityReport` has no keys**: it is no generic type, its properties are numbers, a switch and the
  problems as sentences, and it has no method of its own.
- **What a report computes cannot be set**: `IsHealthy`, `Ready` and `Failed` have no setter, not even `init`.
- **A text is a string or characters under another shape** (a span or a memory of `char`) in the two rules about
  texts on a handle.

One gap is closed by the build and needs no test: a second equality through `IEquatable<T>` on a type with reference
equality is refused by the analyzer (CA1067), and the `Equals(object)` it asks for is what the test reads. Every rule
has its control in the mutation check. The test class of the decision is four files since issue #455:
`PublicApiBoundaryTests`, `PublicApiHandleTests`, `PublicApiResultTests` and `PublicApiVocabularyTests`.
