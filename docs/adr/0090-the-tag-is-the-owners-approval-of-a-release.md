# 0090 — The tag is the owner's approval of a release

- **Status:** Accepted (owner, 2026-12-20)
- **Date:** 2026-12-20
- **Supersedes:** the approval in the run of [0048](./0048-the-release-is-the-pull-request-gate-the-owner-and-a-key-of-one-hour.md)
  (the environment `nuget` with the owner as its required reviewer)
- **Builds on:** [0048](./0048-the-release-is-the-pull-request-gate-the-owner-and-a-key-of-one-hour.md) (the release),
  [0086](./0086-one-long-lived-branch-main.md) (a release is a pull request on `main`, then the tag)
- **Affects:**
  - `.github/workflows/publish.yml` — the comments; the jobs do not change
  - `docs/release.md` — no required reviewer, no approval in the run
  - `docs/testing.md` — the row of the release
  - `tests/Nordmann.LUI.Architecture.Tests/Build/WorkflowRulesTests.cs` — the message of the guard of the release
  - `docs/adr/0048-the-release-is-the-pull-request-gate-the-owner-and-a-key-of-one-hour.md` — the status names this
    record, and a note in its decision
  - `docs/adr/README.md` — the index
- **Issues:** [#411](https://github.com/nordmanndev/LUI/issues/411)

## Context

ADR-0048 has the push to nuget.org wait twice: for the gates of every pull request, and for the owner, who approves it in
the run (the environment `nuget` with the owner as its required reviewer). "The tag says 'this version', the approval says
'now'."

The releases did not work like that. The environment `nuget` has no required reviewer, and the push of v0.6.0 started
three seconds after its gates went green, with no approval recorded. The documentation promised a second step that did
not exist.

Since ADR-0086, everything a release needs is already on `main` before the tag. The release pull request stamps the
version and the CHANGELOG and is reviewed, `main` is green, and the release runs every gate of a pull request again on
the tagged commit. The tag itself is the owner's own act: a push of `vX.Y.Z` to a commit of `main`, which the workflow
checks against `<Version>`.

Nothing but the rights on the repository says who may push such a tag: the owner is its only maintainer, and no
ruleset guards the tags `v*`. A tag ruleset is the lever when a second person gets write access.

## Decision

**The tag is the owner's approval of a release.** When the owner pushes `vX.Y.Z`, that version is released. The push to
nuget.org follows once the tag check and the gates of every pull request are green, with no second step.

- **The environment `nuget` stays.** The policy of Trusted Publishing on nuget.org names it: a token from a job outside
  it gets no key. It has no required reviewer.
- **The workflow does not change.** The push still needs the gates, runs in the environment `nuget` and pushes with a key
  of one hour; the guard of ADR-0048 still holds all of it.

## Consequences

- **A release is the release pull request, then the tag.** Nobody needs to wait for the run and come back to it. A tag
  pushed by mistake is a release unless the tag check or a gate fails, and a version on nuget.org can be unlisted, not
  deleted; the tag is pushed on purpose, by hand, after the release pull request is merged (`docs/release.md`).
- **The documentation says what happens.** `docs/release.md` no longer asks for a required reviewer or an approval,
  and the comments of `publish.yml` and the row of the release in `docs/testing.md` no longer speak of one.
- **A second look can come back** as a required reviewer on the environment `nuget`, a setting of the repository. It
  takes a record that supersedes this one, and the documentation changes with it.

## Alternatives

| The alternative | Why not |
|---|---|
| Set the owner as the required reviewer of `nuget`, as ADR-0048 wrote | A second click after the tag, about fifteen minutes later, on a commit that was reviewed and tagged by the same person. It says "now" where the tag already said it. The owner chose the tag (2026-12-20). |
| Leave the environment out of the push | The policy on nuget.org names the environment `nuget`; the push would get no key until the policy changed too. |
