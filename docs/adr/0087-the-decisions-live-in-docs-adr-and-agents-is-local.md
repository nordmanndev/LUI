# 0087 — The decisions live in `docs/adr/`, and `.agents/` is a local working folder

- **Status:** Accepted (owner, 2026-12-19)
- **Date:** 2026-12-19
- **Supersedes:** [0037](./0037-the-papers-of-the-work-live-under-agents.md) (the papers of the work live under `.agents/`)
- **Affects:**
  - `docs/adr/` — the records of the decisions and their index, moved from `.agents/adr/` with `git mv`
  - `docs/release.md` — the release, moved from `.agents/`
  - `.agents/plan/`, `.agents/state/` and `.agents/README.md` — **deleted**
  - `.gitignore`, `.github/workflows/ci.yml` — `.agents/` is ignored, and the CI fails when git tracks a file in it
  - `docs/README.md`, `AGENTS.md`, `README.md`, `CHANGELOG.md`, `docs/api.md`, `docs/benchmarks.md`,
    `docs/typo-dictionary.md`, `docs/tutorial/03-the-payload.md`, `docs/architecture/alignment.md`,
    `.github/ISSUE_TEMPLATE/adr.md` (**deleted** with #398: an ADR has no template), `.github/ISSUE_TEMPLATE/bug.md`, `.github/workflows/publish.yml` — the new paths
  - `tests/Nordmann.LUI.Testing/Repository.cs`, `tests/Nordmann.LUI.Architecture.Tests/Documentation/AdrIndexTests.cs`,
    `tests/Nordmann.LUI.Architecture.Tests/Documentation/AdrPathTests.cs`, `tests/Nordmann.LUI.Architecture.Tests/ReleaseThreeTests.cs` (**deleted** with #453),
    `tests/Nordmann.LUI.Architecture.Tests/SpecificationIsGoneTests.cs` (**deleted** with #453),
    `tests/Nordmann.LUI.Architecture.Tests/History/RemovedMembersTests.cs`,
    `tests/Nordmann.LUI.Architecture.Tests/Documentation/ReadmeBenchmarksTests.cs`, `tests/Nordmann.LUI.Architecture.Tests/Build/LtsLineTests.cs`,
    `tools/link-check.py`, `tools/mutation-check.sh`, `tools/perf-record.sh` — the records in their new place, and the
    local folder left out
- **Issues:** [#393](https://github.com/nordmanndev/LUI/issues/393) (Feature
  [#221](https://github.com/nordmanndev/LUI/issues/221))

## Context

ADR-0037 split the repository into two trees: `docs/` for the documentation of the package, and `.agents/` for the
papers of the work — the decisions, the delivery plans, the state of a session and, later, the release. Git tracked
both.

Three things changed since then.

1. **The repository is public, and its decisions are part of what it publishes.** A user of the package reads
   `docs/api.md`, and that page links the records that carry its rules (ADR-0066, ADR-0071, ADR-0074 and others). The
   README links the records of the freeze. The decisions are read by more than the agent that works here; a folder
   whose name says "for the agents" hides them.
2. **The plans and the state are done.** The twelve delivery plans, their index and the two state files describe rounds that are
   released. Nothing reads them, and the history of git keeps them.
3. **LUI aligns with the Nordmann standards (Feature #221).** Their sync writes its own copy into `.agents/` and
   refuses to run while git tracks a file there. The folder becomes a local one: the copy of the standards and the
   notes of a session live in it, and none of it belongs to LUI.

## Decision

1. **The decisions live in `docs/adr/`**, with their index (`docs/adr/README.md`), beside the documentation they carry.
   The records are moved with `git mv`, so the history of every line follows them. Only their paths change, and their
   links to the deleted plans and state become permalinks to a commit that held them.
2. **The release lives in `docs/release.md`.**
3. **`.agents/` is a local working folder.** Git ignores it (`.gitignore`). Nothing in it is committed, and no file of
   the repository links into it. The job `Build · Test` of the CI fails when `git ls-files .agents` lists a file, and
   names the files.
4. **A rule that walks the tree does not read `.agents/`.** The link check, the architecture tests and the list of the
   project files leave it out: a local copy of somebody else's files must not turn a check of LUI red on one machine
   and green on another.
5. **The plans and the state are deleted.** Their history stays in git; the permalinks of the records point at
   `682c54df8c52feec8bf2dfe1d7dd6c30485d3703`, a commit that holds them.
6. **The records keep the words they were written with**, as before: the guards that treat the decisions as history
   (`SpecificationIsGoneTests`, `RemovedMembersTests`, `ReadmeBenchmarksTests`) read `docs/adr/` as that history.

## Consequences

- **The map of `docs/` lists the decisions and the release.** They are under `docs/` now, and a file of `docs/` that
  nothing links to is a file nobody reads.
- **The rules of the papers move into the index of the decisions.** A decision is an ADR, written in the pull request
  that makes it; a changed decision gets a new ADR, and the old one stays and says so.
- **The records before this one name `.agents/`.** Where they name a record or the release, the path is the new one;
  where they name a plan, the state or the specification, they name a file that is gone, as history. ADR-0037 keeps
  its words.
- **The public API does not change.** Nothing here touches a type, a member or a signature, and nothing here travels
  into the package.
