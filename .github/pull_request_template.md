## What

Closes #<issue-number>.

<one-paragraph summary of the change, and why>

## What changes, and for whom

- **What changes in substance:** <the behaviour or the rule, not the files>
- **The public API:** <unchanged, or the members that move — with the `CHANGELOG.md` migration note, `docs/api.md` and `PublicAPI.Unshipped.txt`>
- **The decision:** <the ADR this pull request writes or relies on, or "none">
- **Which docs it touches:** <the docs that now say something else, or "none">

## Acceptance criteria

<!-- One row per criterion of the issue, verbatim. A criterion is ticked only when the test or the check that proves it
is named and green. -->

| Criterion | Test or check | Result |
|---|---|---|
| <the criterion, verbatim from the issue> | `<test name>` | green |

## Verification

<!-- The output, not the words "I ran the tests": the gates of ci.yml, as CONTRIBUTING.md lists them. -->

```text
dotnet build Nordmann.LUI.slnx -c Release   0 Warning(s), 0 Error(s)
Nordmann.LUI.Unit.Tests                  Passed: …, Skipped: …, Total: …
Nordmann.LUI.Architecture.Tests          Passed: …, Skipped: …, Total: …
Nordmann.LUI.Integration.Tests           Passed: …, Skipped: …, Total: …
Lui.Sample.Tests                         Passed: …, Skipped: …, Total: …
samples/Lui.Sample npm test              # pass …, # fail 0
dotnet format Nordmann.LUI.slnx --verify-no-changes   clean
dotnet list Nordmann.LUI.slnx package --vulnerable --include-transitive   no vulnerable packages
python3 tools/link-check.py              problems=0
bash tools/package-smoke-test.sh         <the packed version, and the README run against it>
python3 tools/tutorial-check.py          <the blocks of the tutorial, run>
bash tools/load-run.sh --self-test       <a failing test of the run under load is named>
```

## Notes for the reviewer

<anything the reviewer should know: surprising decisions, things to double-check, a measurement and its machine>
