# AGENTS.md — LUI

LUI is a **NuGet library** (`Nordmann.LUI`, `Nordmann.LUI.Hosting`): autocomplete
suggestions for .NET out of your own SQLite database. It is not an application. The working rules
are in [`CONTRIBUTING.md`](./CONTRIBUTING.md) — read it before you change
anything; this file is the short form for an agent.

## Commands

```bash
dotnet build Nordmann.LUI.slnx -c Release  # warnings are errors
dotnet test tests/Nordmann.LUI.Architecture.Tests -c Release   # and the Unit, Integration and Sample suites
bash tools/package-smoke-test.sh          # packs and runs the README against the packages
```

The full list is in [`CONTRIBUTING.md`](./CONTRIBUTING.md#before-a-pull-request).

## Boundaries

- **The repository is public.** Nothing internal is quoted or named in a
  committed file, a commit message, an issue, a pull request or a comment. A
  decision is argued in LUI's own words, in its ADR.
- A change of the public API, the schema or the dependency set needs an ADR in
  the same pull request; a change of the public API also a `CHANGELOG.md`
  migration note, `docs/api.md` and the `PublicAPI.Unshipped.txt` of its
  package — the build fails until the file says it (ADR-0089).
- Never lower a budget in passing, never edit `Directory.Build.props`,
  `Directory.Build.targets`, `.globalconfig` or `Directory.Packages.props`
  without an ADR. `.editorconfig` and `Directory.Build.props` are the
  standards' files, taken with the sync (ADR-0088). A test that cannot prove its rule
  is skipped with a reason (ADR-0010), never made green.
- Ask before changing the normalisation rule, the schema of a `Linked` index's host table or
  raising the candidate budget above 500, and before publishing a release.

## Git workflow

- One issue, one branch `<type>/<issue>-<slug>` from `main`, one pull request,
  merged by squash ([ADR-0086](./docs/adr/0086-one-long-lived-branch-main.md)).
- A Feature of several pull requests has its branch `feature/<issue>-<slug>`;
  its Tasks' pull requests target it.
- Commits: `<type>(<scope>): <subject> (#<issue>, ADR-<number>)`, the body says
  why; the agent commits as `Claude <noreply@anthropic.com>`.
- **Who merges:** the owner, or the agent when the owner lets it and the pull
  request's review found nothing to fix and its CI is green. Nobody pushes to
  `main` directly, and nobody merges with a red check.

## Where things are

| Path | What |
|---|---|
| `src/` | the two packages |
| `tests/`, `samples/` | the test suites, the measurement layer, the shared test code and the sample; the map is [`docs/testing.md`](./docs/testing.md) |
| [`docs/adr/`](./docs/adr/README.md) | the decisions — the contract of the library (ADR-0061) |
| [`docs/`](./docs/README.md) | the documentation, the API page, the benchmarks, the release |
| `tools/` | the link check, the smoke test, the mutation check, the scripts of the measurement |

## The local folder

`.agents/` is a local working folder that git ignores
([ADR-0087](./docs/adr/0087-the-decisions-live-in-docs-adr-and-agents-is-local.md)).
`.agents/standards/` is written by the sync of the Nordmann standards, once
after every fresh clone, with the target `.`; session notes go to
`.agents/scratchpad/<session-id>.md`. Nothing in it is committed, and nothing links into it.
