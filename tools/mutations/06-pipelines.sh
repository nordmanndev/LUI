# The pipelines (WorkflowRulesTests).
#
# Read by tools/mutation-check.sh, in the order of the file names. A control is a call of expect_caught,
# expect_refused, expect_command_caught or expect_pass; docs/testing.md says how to write one.

# An action is used by its tag again (issue #74, ADR-0047): a tag can be moved by whoever owns the action, a
# commit cannot. The guard of the workflows has to name it. The pattern names no commit and no version: the pins
# move with every update of Dependabot, and a mutation that named one ran into nothing after the first.
expect_caught "an-action-pinned-by-its-tag" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_action_is_pinned_by_its_commit_and_names_its_version" \
  "sed -i -E '0,/actions\/checkout@[0-9a-f]{40} # v[0-9.]+/s//actions\/checkout@v4/' .github/workflows/ci.yml"

# A job loses its timeout (issue #74, ADR-0047): the default of GitHub is six hours of a hanging test.
expect_caught "a-job-without-a-timeout" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_job_has_a_timeout" \
  "sed -i '0,/    timeout-minutes: 10/{/    timeout-minutes: 10/d}' .github/workflows/ci.yml"

# The SDK of global.json becomes a channel (review of pull request 83): setup-dotnet turns "10.0.x" into the channel
# 10.0 and installs the latest 10.0 of the image — the pin is gone. The guard of the SDK has to name it. The pattern
# names no version, for the same reason as the control an-action-pinned-by-its-tag.
expect_caught "the-sdk-version-is-a-channel" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_sdk_is_the_one_of_global_json" \
  "sed -i -E 's/\"version\": \"[0-9]+\\.[0-9]+\\.[0-9]+\"/\"version\": \"10.0.x\"/' global.json"

# The release pushes before the gates are green (issue #75, ADR-0048): the push no longer needs the call of
# ci.yml. The guard of the release has to name it.
expect_caught "the-release-skips-the-gate" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_release_runs_the_gates_of_every_pull_request_and_stores_no_key" \
  "sed -i 's/    needs: \\[tag, gate\\]/    needs: [tag]/' .github/workflows/publish.yml"

# A download of a pipeline that gives up on the first gateway error (issue #91): one 504 of github.com is a red check.
expect_caught "a-download-without-a-retry" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_download_of_a_pipeline_retries_a_transient_error" \
  "sed -i 's/curl -sSfL --retry 5 --retry-delay 10 /curl -sSfL /' .github/workflows/ci.yml"

# The same download without a retry, written as a command substitution (review of pull request 92, I1): a guard that
# read lines looked for "curl " at the start and did not see "$(curl".
expect_caught "a-download-in-a-substitution-without-a-retry" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_download_of_a_pipeline_retries_a_transient_error" \
  "sed -i 's/          curl -sSfL --retry 5 --retry-delay 10 /          archive_body=\$(curl -sSfL /' .github/workflows/ci.yml"

# The download no longer says who answered (issue #91, review of pull request 92, M2): after -L the failing host can
# be either one, and only the log can tell.
expect_caught "a-download-that-does-not-say-who-answered" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_download_of_a_pipeline_says_who_answered" \
  "sed -i 's/%{url_effective}/%{size_download}/' .github/workflows/ci.yml"

# An action under the other spelling (issue #93): GitHub reads action.yaml as well as action.yml, and an action
# pinned by its tag there was invisible to every rule of the pipelines.
expect_caught "an-action-yaml-pinned-by-its-tag" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_action_is_pinned_by_its_commit_and_names_its_version" \
  "mkdir -p .github/actions/probe && printf 'name: Probe\ndescription: x\nruns:\n  using: composite\n  steps:\n    - uses: actions/checkout@v4\n' > .github/actions/probe/action.yaml"

# The allocation of a query is no longer asserted below the scenario (issue #456): the scenario of three million
# entries is not reached by the corpus, so the lane would report the allocation and assert nothing — a measurement
# that cannot fail. The rule lives in PerformanceBudget, and the unit layer notices.
expect_caught "the-allocation-is-asserted-in-the-scenario-only" "${UNIT_PROJECT}" \
  "FullyQualifiedName~BudgetMachineTests.A_size_that_holds_at_every_number_of_entries_is_asserted_below_the_scenario_and_fails" \
  "sed -i 's/var asserted = scenario || everySize;/var asserted = scenario;/' tests/Nordmann.LUI.Testing/PerformanceBudget.cs"

# The measurement asks for the allocation in the scenario only (review of pull request 468): the rule of
# PerformanceBudget stands, and the measurement does not use it — the lane would report the allocation again.
expect_caught "the-measurement-asserts-the-allocation-in-the-scenario-only" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~LuiBudgetsTests.The_allocation_of_a_query_is_asserted_at_every_number_of_entries" \
  "sed -i 's/budget.AtMostAtEverySize(\"allocation-p95\"/budget.AtMost(\"allocation-p95\"/' tests/Nordmann.LUI.Performance.Tests/BudgetPerformance.cs"
