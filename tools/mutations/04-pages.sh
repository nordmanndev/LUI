# The pages: the tables of the benchmarks and of the budgets, the index and the paths of the records, the links.
#
# Read by tools/mutation-check.sh, in the order of the file names. A control is a call of expect_caught,
# expect_refused, expect_command_caught or expect_pass; docs/testing.md says how to write one.

# A benchmark number in the record is edited by hand (ADR-0022, issue #456):
# the tables of docs/benchmarks.md are rendered from benchmarks/results/, and
# the guard notices. The mutation edits the rendered section only, between its
# markers — the page has tables above it that are written by hand.
expect_caught "a-benchmark-number-in-the-record-edited-by-hand" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~BenchmarkTablesTests" \
  "sed -i '/<!-- benchmarks:begin -->/,/<!-- benchmarks:end -->/s/ μs |/ ms |/' docs/benchmarks.md"

# A number in a committed BenchmarkDotNet report is edited by hand, and the
# tables are not rendered anew (review of pull request 37, M2): the two no
# longer agree, and the guard notices from the other side.
# The report carries no bold — the writer of the reports drops it (ADR-0060)
# — so the number is edited as it stands.
expect_caught "a-benchmark-report-edited-by-hand" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~BenchmarkTablesTests" \
  "sed -i '0,/ μs |/s// ms |/' benchmarks/results/Nordmann.LUI.Benchmarks.QueryBenchmarks-report-github.md"

# A report loses the cases of a group (review of pull request 299, #275): the writer of
# the reports took the empty row between two groups of a benchmark with a baseline for a
# separator and dropped the first group — two of the eight rows of PayloadQueryBenchmarks.
# The mutation cuts the same two rows out of the committed report; the section of that
# report is not rendered anew, but the filter asks only for the guard of the cases.
expect_caught "a-report-without-the-first-group-of-its-cases" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_case_of_a_benchmark_class_is_a_row_of_its_report" \
  "sed -i '/| titles | 200000 | haus |/d' benchmarks/results/Nordmann.LUI.Benchmarks.PayloadQueryBenchmarks-report-github.md"

# A limit of the file of the budgets is edited by hand (issue #38, ADR-0056): the limit is the promise, and a
# promise that drifts from the tables of the entrance and of the record is a promise nobody checked. The guard
# reads the file and compares.
expect_caught "a-budget-limit-in-the-readme-edited-by-hand" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~ReadmeBudgetsTests" \
  "sed -i '0,/\"limit\": 5,/s/\"limit\": 5,/\"limit\": 6,/' tests/Nordmann.LUI.Testing/Budgets/budgets.json"

# Another limit of the file of the budgets is edited by hand (issue #38, ADR-0056): the summary of the run
# promises what the file does not. The guard reads the file and compares.
expect_caught "a-budget-limit-in-the-record-edited-by-hand" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~ReadmeBudgetsTests" \
  "sed -i '0,/\"limit\": 20,/s/\"limit\": 20,/\"limit\": 21,/' tests/Nordmann.LUI.Testing/Budgets/budgets.json"

# A link of the documentation points at nothing (issue #66): the promise of the link check is that every
# relative link of every markdown file names a file that exists. A link that points at nothing is a broken
# promise, and the guard `LinkCheckTests` has to name it.
expect_caught "a-link-in-the-documentation-points-at-nothing" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~LinkCheckTests" \
  "echo '[a link that points at nothing](./this-file-does-not-exist.md)' >> docs/benchmarks.md"

# A record that names a file that is not there (issue #137): the files of the measurements moved
# twice, and a path that points at nothing is a broken promise.
expect_caught "a-record-that-names-a-file-that-is-not-there" "${ARCHITECTURE_PROJECT}" \
  "Every_path_of_a_record_names_a_file_that_exists" \
  "sed -i 's|tests/Nordmann.LUI.Performance.Tests/BudgetPerformance.cs|tests/Nordmann.LUI.Performance.Tests/BudgetPerformanceGone.cs|' docs/adr/0056-the-budgets-live-in-a-file.md"

# A record that is not in the index of the records (issue #129): the index is written by hand, and a
# record that is missing from it is invisible until a reader looks for it.
expect_caught "a-record-that-is-not-in-the-index" "${ARCHITECTURE_PROJECT}" \
  "Every_record_of_the_decisions_has_a_row_in_the_index" \
  "sed -i '/| \[0063\](\.\/0063-the-surface-of-0-1-0-is-the-review-of-2026-11-04-applied\.md)/d' docs/adr/README.md"

# A row of the index that points at a record that is not there (issue #129): a broken pointer in the
# place a reader looks for a decision.
expect_caught "a-row-that-points-at-a-record-that-is-not-there" "${ARCHITECTURE_PROJECT}" \
  "Every_row_of_the_index_points_at_a_record_that_exists" \
  "sed -i 's|(\./0063-the-surface-of-0-1-0-is-the-review-of-2026-11-04-applied\.md)|(./0063-the-surface-of-0-1-0-is-gone.md)|' docs/adr/README.md"
