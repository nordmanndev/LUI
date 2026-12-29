# 0088 — The build settings are the standards' files, and LUI adds its own beside them

- **Status:** Accepted (owner, 2026-12-19)
- **Date:** 2026-12-19
- **Supersedes:** —
- **Builds on:** [0002](./0002-library-not-an-application.md) (the build wiring is part of the contract),
  [0018](./0018-two-packages-core-and-hosting.md) (two packages, one version),
  [0047](./0047-the-pipelines-change-only-with-the-repository.md) (the SDK of `global.json`),
  [0053](./0053-the-first-release-is-a-prerelease.md) (a release can be a prerelease)
- **Affects:**
  - `.editorconfig`, `Directory.Build.props` — the Nordmann standards' files, taken with the sync; the one line LUI sets
    is `<Version>`
  - `.globalconfig`, `tests/.editorconfig`, `samples/Lui.Sample.Tests/.editorconfig` (new) — LUI's own settings of the
    analyzers and the code style
  - `Directory.Build.targets` (new) — the metadata of the packages and the assemblies
  - every `*.csproj` — `Meziantou.Analyzer` is referenced once, in `Directory.Build.props`
  - every project's `packages.lock.json` (new), `.github/actions/setup/action.yml` — the restore in locked mode
  - `.github/workflows/publish.yml`, `tools/package-smoke-test.sh` (which also packs with the locked restore),
    `tests/Nordmann.LUI.Architecture.Tests/Documentation/ReadmeProseTests.cs`,
    `tests/Nordmann.LUI.Architecture.Tests/Build/RepositoryLayoutTests.cs`,
    `src/Nordmann.LUI.Hosting/Nordmann.LUI.Hosting.csproj` — the readers of the version and the metadata
  - `docs/release.md`, `docs/testing.md`, `CONTRIBUTING.md`, `AGENTS.md` — the texts; a note in ADR-0018 and ADR-0048
  - `tools/.editorconfig` (new) — the Python of the tools keeps its indent of four
  - the `using` directives of 30 files of the tests and the sample — `System` first
- **Issues:** [#396](https://github.com/nordmanndev/LUI/issues/396) (Feature
  [#221](https://github.com/nordmanndev/LUI/issues/221))

## Context

LUI aligns with the Nordmann standards (Feature #221). Their sync writes two files that every .NET project of theirs
shares — `.editorconfig` and `Directory.Build.props` — and compares the project's copies with them on every run. LUI's
copies differed in four ways:

1. **LUI's own analyzer settings sat in the shared files.** The root `.editorconfig` carried LUI's code style, the
   rules switched off for every C# file (CA1848, CA2007) and the rules of the tests (ADR-0049, ADR-0051).
   `Directory.Build.props` carried the metadata of the packages and the version.
2. **The version was `VersionPrefix` and `VersionSuffix`** (ADR-0053); the standards hold one `<Version>`.
3. **Each of the eleven projects referenced `Meziantou.Analyzer` on its own**; the standards reference it once, for
   every project.
4. **The restore was not locked**: what a restore resolved was not committed, so two restores of the same commit could
   take different packages.

## Decision

- **`.editorconfig` and `Directory.Build.props` are the standards' files**, taken with the sync, and the sync
  lists them as the same. Nobody edits them by hand: a change comes with a new version of the standards.
- **The one difference is the version.** `Directory.Build.props` holds `<Version>0.6.0</Version>` where the standards
  hold their placeholder; the release pull request stamps it. A prerelease is still possible: the line carries the
  suffix (`0.7.0-alpha`), and the tag check, the smoke test and the README guard read the whole line (ADR-0053 stands;
  only the place of the suffix moves). The standards are asked to let a project's version not make the file differ.
- **LUI's own settings live in files of their own, beside the shared ones:**
  - `.globalconfig` (`is_global = true`) — the settings for every C# file: CA1848 and CA2007 off, and LUI's code style.
    Where the root `.editorconfig` sets the same key, the `.editorconfig` wins; LUI's style settings that the standards
    set differently are theirs now, at the severity *suggestion*, which no build and no `dotnet format` enforces.
  - `tests/.editorconfig` and `samples/Lui.Sample.Tests/.editorconfig` — without `root = true` — CA1707 and xUnit1051
    off for the tests, with the reasons of ADR-0049 and ADR-0051.
  - `Directory.Build.targets` — the metadata of the packages and the assemblies (product, company, authors, copyright,
    repository, licence, project URL). The packages are the same: their nuspec and the attributes of their assemblies
    differ only in the commit.
- **`Meziantou.Analyzer` is referenced once**, by `Directory.Build.props`. `Every_Central_PackageVersion_is_referenced_somewhere`
  reads that file as well; its mutation in `tools/mutation-check.sh` still bites.
- **Every project restores with a committed `packages.lock.json`.** Every job that restores through
  `.github/actions/setup` restores with `--locked-mode`, and the package smoke test packs with `RestoreLockedMode`: a
  reference whose lock file was not updated fails the restore. The lock files carry no runtime identifier, so the
  Windows lane restores the same ones. `tools/mutation-check.sh` restores its copies without the lock, on purpose: its
  mutations change references.
- **The two files of the project stay LUI's.** The sync treats `global.json` and `Directory.Packages.props` as the
  project's own and does not compare them:
  - `global.json` keeps the SDK of ADR-0047 (`10.0.403`, `rollForward: latestPatch`, no prerelease): the band is
    LUI's decision, and ADR-0047 records why a roll-forward across bands is not a pin.
  - `Directory.Packages.props` keeps LUI's dependency set, the one its ADRs record; the runtime family has one
    version, guarded by `LtsLineTests`.
- **The standards' `.editorconfig` sorts `System` directives first.** `dotnet format` moved the `using` directives of 30
  files of the tests and the sample; nothing else changed in them.

## Consequences

- A sync after a new version of the standards replaces the two shared files without touching LUI's settings, and the
  sync's comparison says whether LUI follows the standards.
- A change of a package reference comes with its lock file (`dotnet restore Lui.sln` writes it); the CI refuses a stale
  one.
- `AGENTS.md` and `CONTRIBUTING.md` name the new files: a change of `Directory.Build.targets`, `.globalconfig` or
  `Directory.Packages.props` needs an ADR, as the build settings did before.
