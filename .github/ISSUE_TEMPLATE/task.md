---
name: Task
about: One unit of work — exactly one PR
title: ""
type: Task
labels: []
---

## Context

**Parent:** the Feature this Task is a sub-issue of, or the Bug it fixes (or "none")

<!-- Why now? Which rules and which ADRs of this project apply? -->

**ADRs:** ADR-<number> (or "none"). A new decision is written as an ADR in the pull request of this Task: there is no ADR template.

**Affected area(s):**
- [ ] `src/Nordmann.LUI/`
- [ ] `src/Nordmann.LUI.Hosting/`
- [ ] `tests/`
- [ ] `benchmarks/`
- [ ] `samples/Lui.Sample/`
- [ ] `docs/`
- [ ] CI / build wiring

## Task

**Acceptance criteria:**
<!--
One criterion = one check. Behaviour and artefacts are listed apart.
Delete a heading that has no criterion.

Behaviour: one sentence — "When <trigger>, the <subject> shall <observable outcome>."
Example: "When the note does not exist, the endpoint shall return 404 with
errorCode `note.not_found`."
The other sentence forms: "While <state>, the <subject> shall <outcome>.",
"If <condition>, then the <subject> shall <outcome>.", "Where <feature> is
enabled, the <subject> shall <outcome>.", and "The <subject> shall <outcome>."
(always). The test's name shows the trigger and the outcome; shortened is
fine, the sentence is not needed word for word.

Artefact: a fact — a file, a record or a state that exists — and the file or
the step that shows it. Example: "`docs/domain/<context>.md` names the new
aggregate — check: `docs/domain/<context>.md`".

Never "works correctly": a criterion that cannot name its trigger and its
outcome is not ready — ask. A criterion is ticked only when the test or the
check that proves it is named and green.
-->

### Behaviour

- [ ] When <trigger>, the <subject> shall <observable outcome>. — test: <test name>
- [ ] If <condition>, then the <subject> shall <observable outcome>. — test: <test name>

### Artefacts

- [ ] <a fact: a file, a record or a state that exists> — check: <the file or the step>

**Out of scope (do NOT do):**
- <what the agent must not touch>

## Procedure

<!-- The skill or the steps to follow. -->

## Verification

- [ ] Build and all tests green; the PR shows the commands and the test counts
- [ ] Architecture tests green
- [ ] `dotnet pack` and `tools/package-smoke-test.sh` green (if the package changes)
- [ ] The measurement, before and after (if the Task touches performance)
- [ ] `CHANGELOG.md` updated (if public API changed)

## Risk

**Blast radius:** <low / medium / high>

**Rollback plan:** <one line>
