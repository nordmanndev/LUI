# 0086 — One long-lived branch, `main`

- **Status:** Accepted (owner, 2026-12-19)
- **Date:** 2026-12-19
- **Supersedes:** §6 of [0060](./0060-the-report-names-the-hits-and-the-place-of-the-measurement.md) (the CI runs on the pull
  requests that target `dev`)
- **Affects:**
  - `.github/workflows/ci.yml` — the triggers: every pull request, and a push to `main`
  - `.github/workflows/performance.yml`, `docs/benchmarks.md`,
    `tests/Nordmann.LUI.Architecture.Tests/PerformanceLaneTests.cs` — the branches they name
  - `AGENTS.md` — the workflow; `.agents/release.md` — the release
  - `.agents/adr/0060-the-report-names-the-hits-and-the-place-of-the-measurement.md` — the status names the record that
    supersedes §6
  - `.agents/adr/README.md` — the index
- **Issues:** [#392](https://github.com/nordmanndev/LUI/issues/392) (Feature
  [#221](https://github.com/nordmanndev/LUI/issues/221))

## Context

LUI worked with two long-lived branches. A series branched from `dev` and targeted `dev`, and a release was the pull
request `dev` → `main`, with a review of its own. Two rounds (0.3.0 and 0.4.0) had a third branch for themselves, with an
exception written into `AGENTS.md` for each.

The second branch bought little. `dev` never held a commit for long that `main` did not get with the next release, and on
2026-12-19 it held none. Each release had to be reviewed twice, once per pull request into `dev` and once as the whole
series into `main`. Every new branch had to be added to the triggers of the CI, or its pull requests went unchecked —
point 6 of ADR-0060 exists only for that reason. And Dependabot targets the default branch, so its pull requests already
went to `main` and skipped `dev`.

LUI also aligns with the Nordmann standards (Feature #221), which work on one branch.

## Decision

**LUI has one long-lived branch, `main` (GitHub Flow).**

1. **An issue branches from `main`** as `<type>/<issue>-<slug>` and comes back through one pull request, merged by squash.
2. **A Feature that takes several pull requests has a branch of its own**, `feature/<issue>-<slug>`, cut from `main`. The
   pull requests of its Tasks target that branch, and one pull request brings it to `main`. The branch is deleted after
   that merge.
3. **A release is a pull request on `main`** that stamps the version and the CHANGELOG. Then the owner tags `vX.Y.Z` on
   that commit of `main` (`.agents/release.md`); `publish.yml` refuses a tag on a commit that is not on `main`, as before.
4. **The CI runs on every pull request**, whatever it targets, and on every push to `main`. A branch needs no line in the
   workflow to be checked.

## Consequences

- **`dev` goes.** The owner deletes it after this record is merged. A round never again gets a branch and an exception of
  its own; a large piece of work is a Feature with its branch (point 2).
- **A change is reviewed once**, in the pull request of its issue. A Feature's pull request into `main` is reviewed as the
  sum of its Tasks; it brings nothing that was not reviewed in one of them.
- **`main` is always releasable.** What is merged into `main` is either a whole issue or a whole Feature.
- **The schedule of the measurement is unchanged.** It runs on the default branch, `main`, as before. A branch is
  measured by hand.
- **The squash merge and the deletion of a merged branch become settings of the repository**, with the rules that protect
  `main`. They come with the rest of Feature #221.
- **The records before this one** talk of `dev` and of the branches of 0.3.0 and 0.4.0. They stay as they are, as the
  history of those decisions.
