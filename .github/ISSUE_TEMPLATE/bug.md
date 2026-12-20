---
name: Bug
about: A reproducible defect
title: ""
type: Bug
labels: []
---

## What happened

**Observed:** <error, log line, wrong output>

**Expected:** <what should have happened — in the criterion's sentence form: "When <trigger>, the <subject> shall <outcome>.">

**Frequency:** <always / intermittent / once>

## How to reproduce

1. <step>
2. <step>

**Environment:** <branch or commit, tenant if any>

## Acceptance criteria

<!--
One criterion = one check. Behaviour and artefacts are listed apart.
Delete a heading that has no criterion.

Behaviour: the first criterion is the Expected sentence above — one sentence
with a trigger and an outcome ("When <trigger>, the <subject> shall
<outcome>."; or "While <state>, ...", "If <condition>, then ...", "Where
<feature> is enabled, ...", "The <subject> shall ..."). The test's name shows
the trigger and the outcome; shortened is fine.

Artefact: a fact — a file, a record or a state that exists — and the file or
the step that shows it. The regression test is one.

Each line names its test or its check, so the PR's table can be written from
the issue. A criterion is ticked only when that test or check is named and
green.
-->

### Behaviour

- [ ] When <trigger>, the <subject> shall <the expected outcome>. — test: <test name>

### Artefacts

- [ ] A regression test reproduces the bug and is green after the fix — check: <test name>

## Risk

**Blast radius:** <low / medium / high>
