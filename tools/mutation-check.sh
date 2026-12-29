#!/usr/bin/env bash
#
# mutation-check.sh — prove that the guards actually bite.
#
# A green test proves nothing until it has been seen red. Every rule that the
# test suite holds up is mutated here in an isolated copy of the repository,
# and the guard must react.
#
# Two mechanisms can catch a mutation, and every mutation says which one it
# expects (issue #73):
#
#   expect_caught    the test of the filter runs and fails → the rule is a real
#                    test. A build that refuses the mutation is a FAIL here: the
#                    test was never asked, and a mutation that is caught for the
#                    wrong reason is worth nothing (pull request #69 had one).
#   expect_refused   the build refuses it with a named error → the rule is
#                    enforced by the toolchain on purpose (central package
#                    management). A test that runs, or another error, is a FAIL.
#
# Each mutation runs on its own copy: two runs against the same files destroy
# each other's evidence.
#
# The check takes a shard — `--shard 2/4` or MUTATION_SHARD=2/4 — and runs every
# fourth mutation, starting at the second. The CI runs the shards side by side;
# without a shard the script runs every mutation.
#
# Two ways to look at the controls without running them (issue #451):
#
#   --list    prints every control: its name, how it is caught, the project and the filter.
#   --check   applies every mutation to one copy of the repository and builds nothing. A mutation that changes no
#             file is a control whose pattern no longer matches its line — the code moved, the control did not. It
#             takes seconds, and the CI runs it before the build. What it does not see: a control that changes
#             more than one thing — two patterns, or a pattern and a new file — still changes a file when one of
#             them went stale. The long run stays the proof.
#
# The architecture rules are mutated in the architecture project, the rules of
# the library itself in the unit project — the fast one, because it needs no
# database and a mutation that takes 40 seconds is a mutation nobody runs.
# The rules of the concurrency need a database, so their mutations run in the
# integration project: they are the slow ones.
#
set -uo pipefail

readonly ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
readonly WORK="$(mktemp -d)"

readonly ARCHITECTURE_PROJECT="tests/Nordmann.LUI.Architecture.Tests/Nordmann.LUI.Architecture.Tests.csproj"
readonly UNIT_PROJECT="tests/Nordmann.LUI.Unit.Tests/Nordmann.LUI.Unit.Tests.csproj"
readonly INTEGRATION_PROJECT="tests/Nordmann.LUI.Integration.Tests/Nordmann.LUI.Integration.Tests.csproj"

# The interpreter of the tools of the repository: Python (tools/link-check.py, tools/tutorial-check.py).
# The name is python3 on Linux and python on Windows — the first one that is there is the one.
readonly PYTHON="$(command -v python3 || command -v python || echo python3)"

cleanup() { rm -rf "${WORK}"; }
trap cleanup EXIT

export HOME="${HOME:-/root}"
export DOTNET_CLI_HOME="${DOTNET_CLI_HOME:-${HOME}/.dotnet-home}"
export DOTNET_NOLOGO=1

# The shard: "i/n" runs the mutations whose number modulo n is i - 1.
shard="${MUTATION_SHARD:-1/1}"
only=""
mode="run"
while [ $# -gt 0 ]; do
  case "$1" in
    --shard) shard="$2"; shift 2 ;;
    --shard=*) shard="${1#--shard=}"; shift ;;
    --only) only="$2"; shift 2 ;;
    --only=*) only="${1#--only=}"; shift ;;
    --check) mode="check"; shift ;;
    --list) mode="list"; shift ;;
    *) echo "usage: $0 [--shard i/n] [--only <name of a mutation>] [--check | --list]" >&2; exit 2 ;;
  esac
done
if ! [[ "${shard}" =~ ^([1-9][0-9]*)/([1-9][0-9]*)$ ]] || [ "${BASH_REMATCH[1]}" -gt "${BASH_REMATCH[2]}" ]; then
  echo "ABORT the shard ${shard} is not i/n with 1 <= i <= n" >&2
  exit 2
fi
readonly SHARD_INDEX="${BASH_REMATCH[1]}"
readonly SHARD_COUNT="${BASH_REMATCH[2]}"
mutation_number=0
mutations_run=0
checked=0

# in_shard <name> — counts every mutation and says whether this run runs it. Every expectation calls it first, so
# that the numbering is the same in every shard and every mutation runs in exactly one of them. `--only <name>` runs
# one mutation, whatever its shard — for the developer who is writing it.
in_shard() {
  mutation_number=$((mutation_number + 1))
  if [ -n "${only}" ]; then
    [ "$1" = "${only}" ] || return 1
  elif [ "${mode}" != "run" ]; then
    : # --check and --list look at every control, whatever the shard
  elif [ $(((mutation_number - 1) % SHARD_COUNT)) -ne $((SHARD_INDEX - 1)) ]; then
    return 1
  fi
  mutations_run=$((mutations_run + 1))
  return 0
}
export DOTNET_CLI_TELEMETRY_OPTOUT=1

failures=0

# declare_public_api <line>… — inside a copy: the developer who changes the public surface also records it in
# src/Nordmann.LUI/PublicAPI.Unshipped.txt (ADR-0089), so the compiler lets the change through and the test behind it has to
# catch it. A removed member is written *REMOVED*<line>. Without it the analyzer refuses the build (RS0016, RS0017) and the test
# never runs: that would prove the compiler, not the rule of the test. It writes the file of Nordmann.LUI only: no mutation
# touches the surface of Nordmann.LUI.Hosting yet; one that does needs the file of that package.
declare_public_api() {
  printf '%s\n' "$@" >> src/Nordmann.LUI/PublicAPI.Unshipped.txt
}

prepare_copy() {
  local name="$1"
  local target="${WORK}/${name}"

  rm -rf "${target}"
  mkdir -p "${target}"
  tar -C "${ROOT}" \
    --exclude=bin --exclude=obj --exclude=artifacts --exclude=.git \
    -cf - . | tar -C "${target}" -xf -

  echo "${target}"
}

# looked_at <name> <how it is caught> <project or command> <filter or text> <mutation-command>
#
# Every expectation calls it after in_shard. In a run it does nothing and says so (1). With --list it prints the
# control; with --check it applies the mutation to the one copy of the check, says whether a file changed, and puts
# the copy back. In both it returns 0, and the expectation is done.
looked_at() {
  case "${mode}" in
    list)
      printf '%s\t%s\t%s\t%s\n' "$1" "$2" "$(basename "$3" .csproj)" "$4"
      return 0 ;;
    check)
      if [ -n "$5" ]; then
        ( cd "${CHECK_COPY}" && eval "$5" ) >/dev/null 2>&1
        # The declaration of a changed public API is left out: a control that writes it changes that file whatever
        # its pattern does (declare_public_api), and a stale pattern would hide behind it.
        if [ -z "$(git -C "${CHECK_COPY}" status --porcelain --ignored -- . ':(exclude)src/Nordmann.LUI/PublicAPI.Unshipped.txt')" ]; then
          echo "FAIL  $1: the mutation changes nothing — its pattern no longer matches the line it was written for"
          failures=$((failures + 1))
        fi
        git -C "${CHECK_COPY}" checkout -q -- . && git -C "${CHECK_COPY}" clean -fdxq
        checked=$((checked + 1))
      fi
      return 0 ;;
  esac
  return 1
}

# changed_nothing <copy> — true when the copy of a control equals the repository: its mutation did not change a file.
# Asked only when a control failed, to say which of the two failures it is.
changed_nothing() {
  diff -rq -x bin -x obj -x artifacts -x .git -x TestResults -x PublicAPI.Unshipped.txt "${ROOT}" "$1" >/dev/null 2>&1
}

# expect_caught <name> <project-file> <test-filter> <mutation-command>
expect_caught() {
  in_shard "$1" || return 0
  looked_at "$1" "test" "$2" "$3" "$4" && return 0
  local name="$1"
  local project="$2"
  local filter="$3"
  local mutation="$4"
  local copy
  copy="$(prepare_copy "${name}")"

  ( cd "${copy}" && eval "${mutation}" ) >/dev/null 2>&1

  local output
  output="$( cd "${copy}" && dotnet test "${project}" \
      --filter "${filter}" --nologo 2>&1 )"

  if echo "${output}" | grep -q "No test matches the given testcase filter"; then
    # The filter names a test that does not exist — the script is broken, and
    # a broken script reports a green that proves nothing.
    echo "FAIL  ${name}: the filter matches no test — the script is broken"
    echo "${output}" | tail -6
    failures=$((failures + 1))
  elif echo "${output}" | grep -q "Failed!"; then
    echo "PASS  ${name}: CAUGHT BY TEST"
  elif echo "${output}" | grep -qE "error (NU|MSB|CS|RS)[0-9]+"; then
    # The build refused the mutation, and the test of the filter never ran: it proves nothing about the test.
    echo "FAIL  ${name}: REFUSED BY BUILD — the mutation was meant for a test; rewrite it so that it builds"
    echo "${output}" | grep -E "error (NU|MSB|CS|RS)[0-9]+" | head -3
    failures=$((failures + 1))
  elif changed_nothing "${copy}"; then
    # The test is green because nothing was mutated: the control is stale, the test is not accused.
    echo "FAIL  ${name}: the mutation changed nothing — its pattern no longer matches the line it was written for"
    failures=$((failures + 1))
  else
    echo "FAIL  ${name}: no test caught the mutation"
    echo "${output}" | tail -6
    failures=$((failures + 1))
  fi
}

# expect_refused <name> <project-file> <error-code> <reason> <mutation-command>
#
# The toolchain is the guard on purpose: the build has to refuse the mutation with exactly this error. A test that
# runs, or another error, means that the guard is not the one the script names.
expect_refused() {
  in_shard "$1" || return 0
  looked_at "$1" "build ($3)" "$2" "" "$5" && return 0
  local name="$1"
  local project="$2"
  local code="$3"
  local mutation="$5"
  local copy
  copy="$(prepare_copy "${name}")"

  ( cd "${copy}" && eval "${mutation}" ) >/dev/null 2>&1

  local output
  output="$( cd "${copy}" && dotnet build "${project}" --nologo 2>&1 )"

  if echo "${output}" | grep -qE "error ${code}\b"; then
    echo "PASS  ${name}: REFUSED BY BUILD (${code})"
  elif echo "${output}" | grep -qE "error (NU|MSB|CS|RS)[0-9]+"; then
    echo "FAIL  ${name}: refused by the build, but not with ${code} — the guard is not the one the script names"
    echo "${output}" | grep -E "error (NU|MSB|CS|RS)[0-9]+" | head -3
    failures=$((failures + 1))
  elif changed_nothing "${copy}"; then
    echo "FAIL  ${name}: the mutation changed nothing — its pattern no longer matches the line it was written for"
    failures=$((failures + 1))
  else
    echo "FAIL  ${name}: the build accepted the mutation — the toolchain does not guard this rule"
    echo "${output}" | tail -6
    failures=$((failures + 1))
  fi
}

# expect_command_caught <name> <command> <mutation-command> <text-the-output-has-to-name>
#
# The guard is a command and not a test (issue #128): the tutorial check compiles the C# blocks of the
# documentation and compares what they print with the pages. The mutation is run in a copy of the
# repository, and the command has to fail — and it has to name what it found, so that a command that
# fails for another reason is not a proof.
expect_command_caught() {
  in_shard "$1" || return 0
  looked_at "$1" "command" "$2" "$4" "$3" && return 0
  local name="$1"
  local command="$2"
  local mutation="$3"
  local expected="$4"
  local copy
  copy="$(prepare_copy "${name}")"

  ( cd "${copy}" && eval "${mutation}" ) >/dev/null 2>&1

  local output status
  output="$( cd "${copy}" && eval "${command}" 2>&1 )"
  status=$?

  if [ "${status}" -eq 127 ]; then
    # The command does not exist — a broken script reports a green that proves nothing.
    echo "FAIL  ${name}: the command does not exist — the script is broken"
    failures=$((failures + 1))
  elif [ "${status}" -eq 0 ] && changed_nothing "${copy}"; then
    echo "FAIL  ${name}: the mutation changed nothing — its pattern no longer matches the line it was written for"
    failures=$((failures + 1))
  elif [ "${status}" -eq 0 ]; then
    echo "FAIL  ${name}: the command accepted the mutation"
    echo "${output}" | tail -8
    failures=$((failures + 1))
  elif ! grep -qF "${expected}" <<<"${output}"; then
    # It failed, but it did not name what the mutation broke.
    echo "FAIL  ${name}: the command failed, but it did not name '${expected}'"
    echo "${output}" | tail -8
    failures=$((failures + 1))
  else
    echo "PASS  ${name}: CAUGHT BY THE COMMAND"
  fi
}

# expect_pass <name> <project-file> <test-filter>
expect_pass() {
  in_shard "$1" || return 0
  looked_at "$1" "clean tree" "$2" "$3" "" && return 0
  local name="$1"
  local project="$2"
  local filter="$3"
  local copy
  copy="$(prepare_copy "${name}")"

  local output
  output="$( cd "${copy}" && dotnet test "${project}" \
      --filter "${filter}" --nologo 2>&1 )"

  if echo "${output}" | grep -q "No test matches the given testcase filter"; then
    echo "FAIL  ${name}: the filter matches no test — the script is broken"
    echo "${output}" | tail -8
    failures=$((failures + 1))
  elif echo "${output}" | grep -q "Passed!"; then
    echo "PASS  ${name}: the guard is green on the clean tree"
  else
    echo "FAIL  ${name}: the guard is red on the clean tree"
    echo "${output}" | tail -8
    failures=$((failures + 1))
  fi
}

if [ "${mode}" = "check" ]; then
  # One copy for every control, under git: git says whether a mutation changed a file, and puts the copy back. The
  # corpora are left out — no control touches them, and they are most of the bytes.
  readonly CHECK_COPY="${WORK}/check"
  mkdir -p "${CHECK_COPY}"
  tar -C "${ROOT}" \
    --exclude=bin --exclude=obj --exclude=artifacts --exclude=.git --exclude=tests/TestData/corpora \
    -cf - . | tar -C "${CHECK_COPY}" -xf -
  # The copy has to be clean under git before the first control: a commit that failed (a signing key, a hook) leaves
  # every file staged, and the check would call every control changed — a green that proves nothing.
  git -C "${CHECK_COPY}" init -q \
    && git -C "${CHECK_COPY}" add -A -f \
    && git -C "${CHECK_COPY}" -c user.name=check -c user.email=check@localhost -c commit.gpgsign=false \
         commit -q --no-verify -m "the tree before a mutation" \
    && [ -z "$(git -C "${CHECK_COPY}" status --porcelain --ignored)" ] \
    || { echo "ABORT the copy of the check could not be put under git — the check would call every control changed" >&2; exit 2; }
  echo "=== mutation check: do the controls still change a file? ==="
elif [ "${mode}" = "run" ]; then
echo "=== mutation check (shard ${SHARD_INDEX}/${SHARD_COUNT}) ==="

# 0. Pre-flight: the guards are green on the clean tree. When they are not, every mutation below would "fail" for
#    the same reason — an environment that cannot run dotnet test — and the report would be ten false alarms.
preflight="$(prepare_copy "preflight")"
if ! ( cd "${preflight}" && dotnet test "${ARCHITECTURE_PROJECT}" \
    --filter "FullyQualifiedName~RepositoryLayoutTests" --nologo 2>&1 ) | grep -q "Passed!"; then
  echo "ABORT the architecture tests do not pass on the clean tree — fix the environment first"
  echo "      (dotnet on the PATH, a writable DOTNET_CLI_HOME: ${DOTNET_CLI_HOME}, packages restorable)"
  exit 2
fi
fi

# 1. A package version sneaks into a project file. Central package management refuses it at restore time (NU1008)
#    — the toolchain is the guard; the test No_PackageReference_carries_a_Version is the second line, for a tree
#    that turns central management off.
expect_refused "package-version-in-csproj" "${ARCHITECTURE_PROJECT}" NU1008 \
  "central package management: a version belongs in Directory.Packages.props" \
  "sed -i 's|<PackageReference Include=\"symspell\" />|<PackageReference Include=\"symspell\" Version=\"6.7.3\" />|' src/Nordmann.LUI/Nordmann.LUI.csproj"

# 2. A package without a central version. Central package management refuses
#    this at restore time (NU1010) — the toolchain is the guard here, the test
#    Every_PackageReference_has_a_Central_PackageVersion is the second line.
expect_refused "package-without-central-version" "${ARCHITECTURE_PROJECT}" NU1010 \
  "central package management: every package has a central version" \
  "sed -i 's|<PackageReference Include=\"NetArchTest.Rules\" />|<PackageReference Include=\"NetArchTest.Rules\" /><PackageReference Include=\"Serilog\" />|' ${ARCHITECTURE_PROJECT}"

# 3. The sample becomes packable.
expect_caught "sample-is-packable" "${ARCHITECTURE_PROJECT}" \
  "Only_the_library_project_is_packable" \
  "sed -i 's|<IsPackable>false</IsPackable>|<IsPackable>true</IsPackable>|' samples/Lui.Sample/Lui.Sample.csproj"

# 4. The library reaches for another project. The stub has no reference back,
#    so the build stays valid and the test has to be the one that reacts.
expect_caught "library-references-another-project" "${ARCHITECTURE_PROJECT}" \
  "The_library_project_references_no_other_project" \
  "mkdir -p tests/Stub && printf '<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>' > tests/Stub/Stub.csproj && sed -i 's|</Project>|  <ItemGroup><ProjectReference Include=\"../../tests/Stub/Stub.csproj\" /></ItemGroup></Project>|' src/Nordmann.LUI/Nordmann.LUI.csproj"

# 5. An undocumented dependency — with its central version, so the build
#    stays valid and the *test* has to be the one that reacts.
expect_caught "undocumented-dependency" "${ARCHITECTURE_PROJECT}" \
  "The_library_references_only_the_documented_dependencies" \
  "sed -i 's|<PackageReference Include=\"symspell\" />|<PackageReference Include=\"symspell\" /><PackageReference Include=\"Serilog\" />|' src/Nordmann.LUI/Nordmann.LUI.csproj && sed -i 's|<PackageVersion Include=\"symspell\" Version=\"6.7.3\" />|<PackageVersion Include=\"symspell\" Version=\"6.7.3\" /><PackageVersion Include=\"Serilog\" Version=\"4.3.1\" />|' Directory.Packages.props"

# 6. A source file in the wrong namespace.
expect_caught "namespace-folder-mismatch" "${ARCHITECTURE_PROJECT}" \
  "Every_source_file_declares_the_namespace_of_its_folder" \
  "mkdir -p src/Nordmann.LUI/Schema && printf 'namespace Nordmann.LUI.Wrong;\n\ninternal static class Probe\n{\n}\n' > src/Nordmann.LUI/Schema/Probe.cs"

# 7. The licence or the readme of the package changes.
expect_caught "package-readme-missing" "${ARCHITECTURE_PROJECT}" \
  "The_library_ships_the_readme_and_the_mit_license" \
  "sed -i 's|<PackageReadmeFile>README.md</PackageReadmeFile>|<PackageReadmeFile>Handbook.md</PackageReadmeFile>|' src/Nordmann.LUI/Nordmann.LUI.csproj"

# 8. The query path reaches up to the catalog — the named exception of ADR-0014 is gone (review DevEx D4, PR-007).
expect_caught "query-path-uses-the-catalog" "${ARCHITECTURE_PROJECT}" \
  "No_layer_goes_up_through_the_facade" \
  "printf 'namespace Nordmann.LUI.Querying;\n\ninternal static class Probe\n{\n    internal static string Name(LuiCatalog catalog) => catalog.Path;\n}\n' > src/Nordmann.LUI/Querying/Probe.cs"

# 9. The connections reach up to the schema: Storage is the bottom layer.
expect_caught "storage-knows-the-schema" "${ARCHITECTURE_PROJECT}" \
  "A_namespace_knows_only_the_ones_below_it" \
  "printf 'namespace Nordmann.LUI.Storage;\n\ninternal static class Probe\n{\n    internal static System.Type Type => typeof(Nordmann.LUI.Schema.RowId);\n}\n' > src/Nordmann.LUI/Storage/Probe.cs"

# 10. The core takes a dependency of the hosting (ADR-0018): the console application would carry it.
expect_caught "core-references-the-hosting-abstractions" "${ARCHITECTURE_PROJECT}" \
  "The_library_ships_only_the_documented_runtime_dependencies" \
  "sed -i 's|<PackageReference Include=\"symspell\" />|<PackageReference Include=\"symspell\" /><PackageReference Include=\"Microsoft.Extensions.DependencyInjection.Abstractions\" />|' src/Nordmann.LUI/Nordmann.LUI.csproj"

# 11. A pinned version nobody references (ADR-0019) — the pin that Alba was.
expect_caught "unused-central-package-version" "${ARCHITECTURE_PROJECT}" \
  "Every_Central_PackageVersion_is_referenced_somewhere" \
  "sed -i 's|<PackageVersion Include=\"symspell\" Version=\"6.7.3\" />|<PackageVersion Include=\"symspell\" Version=\"6.7.3\" /><PackageVersion Include=\"Alba\" Version=\"8.5.3\" />|' Directory.Packages.props"

# 12. A test file in a folder that the map of the tests does not list (ADR-0019; the map has a row per folder, issue #452).
expect_caught "test-file-missing-from-the-map" "${ARCHITECTURE_PROJECT}" \
  "Every_folder_that_holds_a_test_is_listed_in_the_map" \
  "printf 'namespace Nordmann.LUI.Unit.Tests;\n\npublic sealed class UnlistedTests\n{\n    [Fact]\n    public void A_test()\n    {\n    }\n}\n' > tests/Nordmann.LUI.Unit.Tests/UnlistedTests.cs"

# 13. A row of the map that points at a folder which holds no test (ADR-0019).
expect_caught "map-row-without-a-file" "${ARCHITECTURE_PROJECT}" \
  "Every_folder_the_map_lists_holds_a_test" \
  "sed -i 's|Unit\.Tests/Similarity)|Unit.Tests/SimilarityGone)|' docs/testing.md"

# 13b. A unit test that opens a database (ADR-0019) — the unit layer is the rules on their own.
expect_caught "unit-test-opens-a-database" "${ARCHITECTURE_PROJECT}" \
  "The_unit_layer_opens_no_database" \
  "printf 'namespace Nordmann.LUI.Unit.Tests;\n\ninternal static class Probe\n{\n    internal static object Open() => LuiCatalog.Open(\"probe.db\");\n}\n' > tests/Nordmann.LUI.Unit.Tests/Probe.cs"

# 13c. A test file whose only test is skipped is still a test file, and its folder one the map has to list (review of PR #25).
expect_caught "skipped-test-file-missing-from-the-map" "${ARCHITECTURE_PROJECT}" \
  "Every_folder_that_holds_a_test_is_listed_in_the_map" \
  "printf 'namespace Nordmann.LUI.Unit.Tests;\n\npublic sealed class SkippedTests\n{\n    [Fact(Skip = \"later\")]\n    public void A_test()\n    {\n    }\n}\n' > tests/Nordmann.LUI.Unit.Tests/SkippedTests.cs"

# 13d. A folder of tests of the sample is not listed (issue #76): the tests of the sample sit beside it, outside tests/ — the
#      guard of the map has to see them there too.
expect_caught "sample-test-file-missing-from-the-map" "${ARCHITECTURE_PROJECT}" \
  "Every_folder_that_holds_a_test_is_listed_in_the_map" \
  "mkdir -p samples/Lui.Sample.Tests/Unlisted && printf 'namespace Nordmann.LUI.Sample.Tests.Unlisted;\n\npublic sealed class UnlistedSampleTests\n{\n    [Fact]\n    public void A_test()\n    {\n    }\n}\n' > samples/Lui.Sample.Tests/Unlisted/UnlistedSampleTests.cs"

# 13e. A row of the map names a layer its file does not sit in (issue #89): the link points at the sample, the row says
#      "Integration" — the guard compared the project of the link and never the layer of the row.
expect_caught "map-row-names-another-layer" "${ARCHITECTURE_PROJECT}" \
  "Every_folder_the_map_lists_sits_in_the_layer_the_map_names" \
  "sed -i 's#^\(| \[\`Lui.Sample.Tests\`\]([^)]*) | \)Sample |#\1Integration |#' docs/testing.md"

# 13e2. A test file whose class has no comment (issue #452): the map lists folders, so the sentence on what a file proves is
#       the comment of its class — a file without one is a test nobody can place. A commented helper beside the class
#       does not speak for it (review of pull request 460).
expect_caught "test-file-without-a-comment" "${ARCHITECTURE_PROJECT}" \
  "Every_test_file_says_in_the_comment_of_its_class_what_it_proves" \
  "printf 'namespace Nordmann.LUI.Unit.Tests.Text;\n\n/// <summary>A helper of the tests.</summary>\npublic sealed class SilentHelper\n{\n}\n\npublic sealed class SilentTests\n{\n    [Fact]\n    public void A_test()\n    {\n    }\n}\n' > tests/Nordmann.LUI.Unit.Tests/Text/SilentTests.cs"

# 13f. A test project the map has no layer for (issue #89): a fixed list of projects did not see a new one at all.
expect_caught "test-project-without-a-layer" "${ARCHITECTURE_PROJECT}" \
  "Every_test_project_of_the_tree_has_a_layer_of_the_map" \
  "mkdir -p samples/Lui.Sample.Tests2 && printf '<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup></Project>\n' > samples/Lui.Sample.Tests2/Lui.Sample.Tests2.csproj"

# 13g. A test project that does not write IsTestProject down (review of pull request 90, M1): the test SDK sets the
#      property itself, so the project is a test project all the same — and the map has to have a layer for it.
expect_caught "test-sdk-project-without-a-layer" "${ARCHITECTURE_PROJECT}" \
  "Every_test_project_of_the_tree_has_a_layer_of_the_map" \
  "mkdir -p samples/Lui.Sample.Tests3 && printf '<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /></ItemGroup></Project>\n' > samples/Lui.Sample.Tests3/Lui.Sample.Tests3.csproj"

# 13h. A test whose namespace is not its folder (issue #77): the folders of the tests are their subjects, as in the library.
expect_caught "test-file-in-another-namespace" "${ARCHITECTURE_PROJECT}" \
  "Every_test_source_file_declares_the_namespace_of_its_folder" \
  "printf 'namespace Nordmann.LUI.Integration.Tests;\n\ninternal static class Probe\n{\n}\n' > tests/Nordmann.LUI.Integration.Tests/Linked/Probe.cs"

# 14. The lazy similarity of ADR-0008 — the ranking measures every candidate
#     again, and the promise that a group that cannot reach the hits costs
#     nothing is gone.
expect_caught "the-lazy-similarity-is-gone" "${UNIT_PROJECT}" \
  "A_group_that_cannot_reach_the_hits_never_has_its_similarity_computed" \
  "sed -i 's|for (var g = 0; g < GroupCount \&\& result.Count < take; g++)|for (var g = 0; g < GroupCount; g++)|' src/Nordmann.LUI/Querying/Ranker.cs"

# 15. The German transliteration of ADR-0005 changes — "ä" becomes "a" instead of
#     "ae" — and the unit layer is the one that has to notice.
expect_caught "the-transliteration-is-gone" "${UNIT_PROJECT}" \
  "FullyQualifiedName~NormalizerTests" \
  "sed -i \"s|\\['ä'\\] = \\\"ae\\\";|['ä'] = \\\"a\\\";|\" src/Nordmann.LUI/Normalization/Normalizer.cs"

# 16. Two indexes share one typo dictionary (ADR-0025, owner's requirement in #48):
#     the registry is keyed by a constant, not by the name of the index — a search
#     among tags would be corrected towards names.
expect_caught "two-indexes-share-one-typo-dictionary" "${UNIT_PROJECT}" \
  "FullyQualifiedName~TypoDictionaryStateTests" \
  "sed -i 's|^            indexName,\$|            \"shared\",|' src/Nordmann.LUI/Typos/TypoDictionaries.cs"

# 16b. The bulk build of the typo dictionary forgets to commit its staging area
#      (ADR-0025): SymSpell has the words, and none of them is searchable.
expect_caught "a-build-never-commits-its-staging-area" "${UNIT_PROJECT}" \
  "FullyQualifiedName~TypoDictionaryStateTests" \
  "sed -i 's|symSpell.CommitStaged(stage);|_ = stage;|' src/Nordmann.LUI/Typos/TypoDictionary.cs"

# 17. A benchmark number in the entrance is edited by hand (ADR-0022, ADR-0039):
#     the tables of the README are rendered from benchmarks/results/, and the
#     guard notices.
expect_caught "a-benchmark-number-in-the-entrance-edited-by-hand" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~ReadmeBenchmarksTests" \
  "sed -i '0,/ μs |/s// ms |/' README.md"

# 18. A number in a committed BenchmarkDotNet report is edited by hand, and the
#     tables are not rendered anew (review of pull request 37, M2): the two no
#     longer agree, and the guard notices from the other side.
#     The report carries no bold — the writer of the reports drops it (ADR-0060)
#     — so the number is edited as it stands.
expect_caught "a-benchmark-report-edited-by-hand" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~ReadmeBenchmarksTests" \
  "sed -i '0,/ μs |/s// ms |/' benchmarks/results/Nordmann.LUI.Benchmarks.QueryBenchmarks-report-github.md"

# 18b. A report loses the cases of a group (review of pull request 299, #275): the writer of
#      the reports took the empty row between two groups of a benchmark with a baseline for a
#      separator and dropped the first group — two of the eight rows of PayloadQueryBenchmarks.
#      The mutation cuts the same two rows out of the committed report; the README of that
#      report is not rendered anew, but the filter asks only for the guard of the cases.
expect_caught "a-report-without-the-first-group-of-its-cases" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_case_of_a_benchmark_class_is_a_row_of_its_report" \
  "sed -i '/| titles | 200000 | haus |/d' benchmarks/results/Nordmann.LUI.Benchmarks.PayloadQueryBenchmarks-report-github.md"

# 19. The retired word returns to the public surface (ADR-0023, issue #41): a
#     public member is named "Owned…" again — renamed everywhere, so the tree
#     still builds and only the guard of the vocabulary can react.
expect_caught "the-old-word-returns-to-the-public-surface" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Embedded_and_Linked" \
  "grep -rl --include=*.cs --include=PublicAPI.Shipped.txt TypoDictionaryNotReady src tests | xargs sed -i 's/TypoDictionaryNotReady/OwnedSkipped/g'"

# 20. A setting of the query exists only on one side (review of 2026-11-04, B.2):
#     LuiQueryOptions gets a property that LuiQuery has no method for.
expect_caught "an-option-without-a-method-on-the-query" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_option_of_a_query_can_be_set_on_the_query" \
  "sed -i 's|    public bool TrackTimings { get; init; }|    public bool TrackTimings { get; init; }\n\n    /// <summary>x</summary>\n    public bool Extra { get; init; }|' src/Nordmann.LUI/LuiQueryOptions.cs && declare_public_api 'Nordmann.LUI.LuiQueryOptions.Extra.get -> bool' 'Nordmann.LUI.LuiQueryOptions.Extra.init -> void'"

# 21. A member joins the base of the handles that only reads (B.3, ADR-0073). The tree builds, and only the guard can react.
expect_caught "a-member-joins-the-read-interface" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_read_side_of_a_handle_only_reads" \
  "perl -0pi -e 's|(    internal Database Database => _database;)|    /// <summary>x</summary>\n    public void Extra() { }\n\n\$1|' src/Nordmann.LUI/LuiIndexOfKey.cs && declare_public_api 'Nordmann.LUI.LuiIndex<TKey>.Extra() -> void'"

# 22. An event joins the base of the handles that only reads (review of pull request 47, M5): an event
#     is neither a property nor a method without a special name, so the guard has to ask for events.
expect_caught "an-event-joins-the-read-interface" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_read_side_of_a_handle_only_reads" \
  "perl -0pi -e 's|(    internal Database Database => _database;)|    /// <summary>x</summary>\n    public event System.EventHandler? Extra { add { } remove { } }\n\n\$1|' src/Nordmann.LUI/LuiIndexOfKey.cs && declare_public_api 'Nordmann.LUI.LuiIndex<TKey>.Extra -> System.EventHandler?'"

# 23. The base of the handles loses a maintenance member (B.3): the engine keeps the method, so the tree builds.
expect_caught "a-write-interface-loses-a-maintenance-member" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_read_side_of_a_handle_only_reads" \
  "sed -i 's|    public void Optimize()|    internal void Optimize()|' src/Nordmann.LUI/LuiIndexOfKey.cs && declare_public_api '*REMOVED*Nordmann.LUI.LuiIndex<TKey>.Optimize() -> void'"

# 24. The client of the sample (PR-011, ADR-0027). Each mutation is a thing that would go wrong on a tired day, and the
#     guard `SampleClientTests` has to notice — the client has no build, so nothing else does.
SAMPLE_JS="samples/Lui.Sample/wwwroot/js"

#     a module outside net/ calls fetch: the page has one fetch boundary
expect_caught "a-module-calls-fetch-outside-the-boundary" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~SampleClientTests" \
  "echo \"export const leak = () => fetch('/api/health');\" >> ${SAMPLE_JS}/core/format.js"

#     a module writes HTML from a string
expect_caught "a-module-writes-html-from-a-string" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~SampleClientTests" \
  "echo \"export const leak = (node, text) => { node.innerHTML = text; };\" >> ${SAMPLE_JS}/core/format.js"

#     the vendored library is edited without its provenance
expect_caught "the-vendored-library-is-edited" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~SampleClientTests" \
  "echo '// edited' >> ${SAMPLE_JS}/vendor/flexdatalist.es.js"

#     a low-level module reaches up into a panel
expect_caught "core-imports-a-panel" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~SampleClientTests" \
  "sed -i \"1i import '../panels/hits-panel.js';\" ${SAMPLE_JS}/core/format.js"

#     the page gets an inline script (its policy would refuse it, but only in a browser)
expect_caught "the-page-gets-an-inline-script" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~SampleClientTests" \
  "sed -i 's|</head>|<script>window.x = 1</script></head>|' samples/Lui.Sample/wwwroot/index.html"

# 24b2. The hit of a handle without a payload type gets a payload property (ADR-0074): a hit has a payload only where
#       the type of the payload is declared. It builds; the guard of the public API reacts.
expect_caught "the-key-hit-gets-a-payload-property" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_hit_carries_its_payload_only_when_the_handle_knows_its_type" \
  "sed -i 's|    /// <summary>The weight of the entry.</summary>|    /// <summary>x</summary>\n    public object? Payload => null;\n\n    /// <summary>The weight of the entry.</summary>|' src/Nordmann.LUI/LuiHitOfKey.cs && declare_public_api 'Nordmann.LUI.LuiHit<TKey>.Payload.get -> object?'"

# 24b3. The payload is not loaded with the query (ADR-0074): the hit holds the default of its type, where the payload was to
#       be. It builds; the test that reads the payload of a hit has to see the value.
expect_caught "the-payload-is-not-loaded-with-the-query" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~HitPayloadTests" \
  "sed -i 's|Payload = hit.RequirePayload<TPayload>(),|Payload = default!,|' src/Nordmann.LUI/LuiHitOfKeyAndPayload.cs"

# 24b4. A map that returns null is no failure (ADR-0074): the null check is skipped for a payload that was built.
expect_caught "a-map-that-returns-null-is-no-failure" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~HitPayloadTests" \
  "sed -i -e 's|^        if (stored is null)\$|        if (stored is null \&\& serialized)|' -e 's|stored.GetType()|stored!.GetType()|' -e 's|(byte\[\])stored,|(byte[])stored!,|' src/Nordmann.LUI/Querying/PayloadSource.cs"

# 24b5. An entry whose payload is not stored is read as a payload (ADR-0074): the null check is skipped for stored bytes.
expect_caught "a-payload-that-is-not-stored-is-no-failure" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~CheckPayloadsTests" \
  "sed -i -e 's|^        if (stored is null)\$|        if (stored is null \&\& !serialized)|' -e 's|stored.GetType()|stored!.GetType()|' -e 's|(byte\[\])stored,|(byte[])stored!,|' src/Nordmann.LUI/Querying/PayloadSource.cs"

# 24b6. A map that throws escapes as it threw (ADR-0074): the query does not name the index, the key and the type.
expect_caught "a-throwing-map-is-not-wrapped" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~HitPayloadTests" \
  "sed -i 's|when (_payloadType is not null && exception is not (OperationCanceledException or LuiPayloadException))|when (_payloadType is not null \&\& exception.Message.Length < 0)|' src/Nordmann.LUI/Querying/ColumnPayload.cs"

# 24b7. The runtime of a handle without a payload type selects the payload column again (ADR-0074): the bytes that the old
#       calls stored are copied for every hit of a query that has no use for them.
expect_caught "a-handle-without-a-payload-type-reads-the-payload-column" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~HitPayloadTests" \
  "sed -i 's|hitPayload: codec is null ? new NoPayload(name) : null),|hitPayload: null),|' src/Nordmann.LUI/Indexes/IndexRuntimes.cs"

# 24b10. CheckPayloads converts the key only of an unreadable payload (ADR-0074, #268): a damaged stored key of a readable entry is reported healthy,
#       while the query throws a LuiKeyException. The test of the damaged key has to notice.
expect_caught "check-payloads-skips-the-key-of-a-readable-entry" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~CheckPayloadsTests.A_damaged_stored_key_fails_CheckPayloads" \
  "sed -i 's|                    var typedKey = KeyConversion.FromText<TKey>(key, Name);|                    var typedKey = default(TKey)!;|' src/Nordmann.LUI/LuiEmbeddedIndexOfKeyAndPayload.cs"

# 24b8. CheckPayloads reads without the guard of the handle (ADR-0075, ADR-0074): an index that was created again with
#       another definition is read as if it were the old one.
expect_caught "check-payloads-skips-the-guard" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~CheckPayloadsTests" \
  "perl -0pi -e 's|(using var snapshot = connection.BeginTransaction\(deferred: true\);\n)        guard\?\.Check\(connection, snapshot\);\n(\n        using var command = Command\(connection, snapshot, source.PayloadsSql\))|\$1\$2|' src/Nordmann.LUI/Indexes/EmbeddedCheck.cs"

# 24b9. CheckPayloads stops at the first entry it cannot read (ADR-0074): the list is not every entry.
expect_caught "check-payloads-stops-at-the-first-unreadable-entry" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~CheckPayloadsTests" \
  "sed -i 's|                        unreadable.Add(new LuiUnreadablePayload<TKey> { Key = typedKey, Message = failure.Message });|                        if (unreadable.Count == 0) { unreadable.Add(new LuiUnreadablePayload<TKey> { Key = typedKey, Message = failure.Message }); }|' src/Nordmann.LUI/LuiEmbeddedIndexOfKeyAndPayload.cs"

# 24b9a. CheckPayloads throws the exception of an entry it cannot read, and catches it (issue #440): on an index whose payload type
#        changed, one exception of the library for every entry, beside the one of the serializer.
expect_caught "check-payloads-throws-for-every-unreadable-entry" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~CheckPayloadsTests.CheckPayloads_throws_no_exception_of_its_own_for_an_entry_it_cannot_read" \
  "perl -0pi -e 's|if \(payloads\.Failure<TPayload>\(bytes, key\) is \{ \} failure\)|LuiPayloadException? failure = null; try { _ = payloads.Require<TPayload>(bytes, key); } catch (LuiPayloadException thrown) { failure = thrown; } if (failure is not null)|' src/Nordmann.LUI/LuiEmbeddedIndexOfKeyAndPayload.cs"

# 24d1. The index layer holds a type parameter (ADR-0035, ADR-0073): the way an application type enters it. The tree builds, and only the
#       guard of the layer can react.
expect_caught "the-index-layer-gets-a-type-parameter" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_index_layer_references_no_application_types" \
  "printf 'namespace Nordmann.LUI.Indexes;\n\ninternal sealed class PayloadHolder<TPayload>\n{\n    internal TPayload? Value { get; set; }\n}\n' > src/Nordmann.LUI/Indexes/PayloadHolder.cs"

# 24d2. The index layer names a serializer (ADR-0072, ADR-0073): a field of the registry in a type of the layer.
expect_caught "the-index-layer-names-a-serializer" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_index_layer_references_no_application_types" \
  "sed -i 's|^internal sealed record IndexRuntime(IMaintainedIndex Index, IndexGuard Guard);|internal sealed record IndexRuntime(IMaintainedIndex Index, IndexGuard Guard)\n{\n    internal LuiPayloadRegistry? Registry { get; init; }\n}|' src/Nordmann.LUI/Indexes/IndexRuntime.cs"

# 24d2b. The index layer names a JSON serializer (ADR-0072, ADR-0073): the untyped shape that #268 removed — a payload read with a context in the layer.
expect_caught "the-index-layer-names-a-json-serializer" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_index_layer_references_no_application_types" \
  "printf 'using System.Text.Json;\nusing System.Text.Json.Serialization;\n\nnamespace Nordmann.LUI.Indexes;\n\ninternal static class JsonReading\n{\n    internal static object? Read(byte[] bytes, Type type, JsonSerializerContext context) => JsonSerializer.Deserialize(bytes, type, context);\n}\n' > src/Nordmann.LUI/Indexes/JsonReading.cs"

# 24d2c. The index layer names a JSON serializer in a nested internal type (ADR-0073): NetArchTest's namespace selection does not see a nested type that is
#        not private; the guard reads every type with Cecil.
expect_caught "the-index-layer-names-a-json-serializer-in-a-nested-type" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_index_layer_references_no_application_types" \
  "printf 'using System.Text.Json;\nusing System.Text.Json.Serialization;\n\nnamespace Nordmann.LUI.Indexes;\n\ninternal sealed class NestedReading\n{\n    internal static class Inner\n    {\n        internal static object? Read(byte[] bytes, Type type, JsonSerializerContext context) => JsonSerializer.Deserialize(bytes, type, context);\n    }\n}\n' > src/Nordmann.LUI/Indexes/NestedReading.cs"

# 24d3. The index layer gets a generic method (ADR-0073, #268): the guard of the layer reads the methods too, not only the types.
expect_caught "the-index-layer-gets-a-generic-method" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_index_layer_references_no_application_types" \
  "printf 'namespace Nordmann.LUI.Indexes;\n\ninternal static class PayloadReading\n{\n    internal static TPayload? Read<TPayload>(byte[] bytes) => default;\n}\n' > src/Nordmann.LUI/Indexes/PayloadReading.cs"

# 24c. A text that is no GUID in the form D is read as a GUID key (ADR-0073): a damaged key would read as another key instead of
#      failing the read. (A key of the other kind can no longer be written: the type argument of the definition is the key type.)
expect_caught "a-damaged-guid-key-is-read-leniently" "${UNIT_PROJECT}" \
  "FullyQualifiedName~KeyCodecTests" \
  "sed -i 's|Guid.TryParseExact(text, \"D\", out var guid)|Guid.TryParse(text, out var guid)|' src/Nordmann.LUI/KeyConversion.cs"

# 24d. The JSON payload is read tolerantly again (review of PR 60, I1): a chip read as a recipe comes back as a recipe
#      of defaults — wrong data that looks like right data — instead of an error.
expect_caught "the-json-payload-is-read-tolerantly" "${UNIT_PROJECT}" \
  "FullyQualifiedName~LuiPayloadSerializerTests" \
  "sed -i '/UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,/d; /RespectRequiredConstructorParameters = true,/d' src/Nordmann.LUI/LuiPayloadSerializer.cs"

# 24e. A limit of the file of the budgets is edited by hand (issue #38, ADR-0056): the limit is the promise, and a
#      promise that drifts from the tables of the entrance and of the record is a promise nobody checked. The guard
#      reads the file and compares.
expect_caught "a-budget-limit-in-the-readme-edited-by-hand" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~ReadmeBudgetsTests" \
  "sed -i '0,/\"limit\": 5,/s/\"limit\": 5,/\"limit\": 6,/' tests/Nordmann.LUI.Testing/Budgets/budgets.json"

# 24f. Another limit of the file of the budgets is edited by hand (issue #38, ADR-0056): the summary of the run
#      promises what the file does not. The guard reads the file and compares.
expect_caught "a-budget-limit-in-the-record-edited-by-hand" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~ReadmeBudgetsTests" \
  "sed -i '0,/\"limit\": 20,/s/\"limit\": 20,/\"limit\": 21,/' tests/Nordmann.LUI.Testing/Budgets/budgets.json"

# 24g. A link of the documentation points at nothing (issue #66): the promise of the link check is that every
#      relative link of every markdown file names a file that exists. A link that points at nothing is a broken
#      promise, and the guard `LinkCheckTests` has to name it.
expect_caught "a-link-in-the-documentation-points-at-nothing" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~LinkCheckTests" \
  "echo '[a link that points at nothing](./this-file-does-not-exist.md)' >> docs/benchmarks.md"

# 25. The concurrency of the round of issue #67: the write-ahead log is switched off. Without it a reader beside a
#      writer waits for the lock and gives up with an error — the promise of ADR-0015, ADR-0046 (many readers beside one writer)
#      is gone, and the test with the second catalog has to notice.
expect_caught "a-database-without-the-write-ahead-log" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~Two_catalogs_on_one_file_see_a_consistent_picture" \
  "sed -i 's|PRAGMA journal_mode = WAL;|PRAGMA journal_mode = DELETE;|' src/Nordmann.LUI/Storage/Database.cs"

# 26. The dispose waits for the running operations, but nobody wakes it (issue #67): the catalog waits for a warm-up
#      that is still running — and the warm-up and the dispose never come back. The test has to end the wait.
expect_caught "a-dispose-that-never-wakes-the-waiter" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_dispose_during_a_warm_up_ends_and_does_not_hang" \
  "sed -i '/Monitor.PulseAll(_lifetime);/d' src/Nordmann.LUI/Storage/Database.cs"

# 26a. A round of the outbox that fails is swallowed again (ADR-0045, ADR-0076, review of pull request 69): the loop catches
#      the failure and tells nobody. The test that renames the table under a running host has to miss the warning.
expect_caught "a-failed-round-of-the-outbox-is-silent" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_failing_round_is_logged_and_retried_with_backoff" \
  "sed -i 's|            LogRoundFailed(exception, failures, next.TotalSeconds);|            _ = exception;|' src/Nordmann.LUI.Hosting/Hosting/LuiOutboxService.cs"

# 26b2. The pragmas are applied again on every write (issue #237): a command and two statements, about 1 KB per write. The allocation test of a
#       write has to see it above its bounds (they include the definition check of the typed handle, #268).
expect_caught "the-pragmas-are-applied-on-every-write" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~WriteAllocationTests.A_write_takes_a_connection_of_the_pool_and_does_not_apply_its_pragmas_again" \
  "sed -i 's|if (handle is not null \&\& Configured.TryGetValue(handle, out var applied)|if (false \&\& handle is not null \&\& Configured.TryGetValue(handle, out var applied)|' src/Nordmann.LUI/Storage/Database.cs"

# 26b3. The check of a guard begins an operation of its own again (#268): a dispose that waits for the operation makes the check at the end of a
#       warm-up fail with ObjectDisposedException. The test of the dispose during a warm-up has to notice.
expect_caught "a-guard-check-that-begins-its-own-operation" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_dispose_during_a_warm_up_ends_and_does_not_hang" \
  "sed -i 's|^        using var connection = _stored.Database.OpenReadConnection();|        using var scope = _stored.Database.Begin();\n        using var connection = _stored.Database.OpenReadConnection();|' src/Nordmann.LUI/Indexes/IndexGuard.cs"

# 26b4. A null string key reaches the file (#268): the provider answers with "Value must be set." and no index, or an internal exception —
#       the rule of LuiKey.FromString(null) of 0.3.0 is gone.
expect_caught "a-null-string-key-reaches-the-provider" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_null_string_key_is_refused_at_every_entry_point" \
  "sed -i 's|        if (key is null)|        if (key is null) { return string.Empty; }\n        if (key is null)|' src/Nordmann.LUI/KeyConversion.cs"

# 26c. The provider retries a busy command for thirty seconds again (issue #70, ADR-0046): without the timeout of
#      the commands, a write waits 31 s whatever BusyTimeout says. The test of the wait has to notice.
expect_caught "the-provider-retries-for-thirty-seconds" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_write_that_waits_for_a_lock_waits_the_busy_timeout_of_the_catalog" \
  "sed -i '/connection.DefaultTimeout = ProviderRetrySeconds;/d' src/Nordmann.LUI/Storage/Database.cs"

# 26c-2. The write lock of a process has no limit again, or its wait ends with another result code than a busy file's
#        (issue #340, ADR-0092): a single write waits as long as a batch of its process runs. And a sync that gave up
#        and could not give its lease back keeps the next sync out until the lease expires. The lock is handed on in the order
#        the writes asked: otherwise a write gives up behind writes that each took a moment.
expect_caught "the-write-lock-of-a-process-waits-without-a-limit" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~WriterLockTests.A_single_write_gives_up_while_a_batch_of_its_process_holds_the_lock" \
  "sed -i 's/_writerGate.TryEnter(_options.Pragmas.BusyTimeout)/_writerGate.TryEnter(Timeout.InfiniteTimeSpan)/' src/Nordmann.LUI/Storage/Database.cs"
expect_caught "a-write-that-gives-up-is-not-a-busy-file" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~WriterLockTests.A_single_write_gives_up_while_a_batch_of_its_process_holds_the_lock" \
  "sed -i 's/internal const int SqliteBusy = 5;/internal const int SqliteBusy = 6;/' src/Nordmann.LUI/Storage/Database.cs"
expect_caught "the-write-lock-goes-to-the-thread-that-asked-last" "${UNIT_PROJECT}" \
  "FullyQualifiedName~WriterGateTests.The_lock_goes_to_the_threads_in_the_order_they_asked" \
  "sed -i 's/place = _waiting.AddLast(waiter);/place = _waiting.AddFirst(waiter);/' src/Nordmann.LUI/Storage/WriterGate.cs"
expect_caught "a-thread-that-left-the-queue-with-an-exception-is-handed-the-lock" "${UNIT_PROJECT}" \
  "FullyQualifiedName~WriterGateTests.A_thread_that_is_interrupted_while_it_waits_leaves_the_queue" \
  "sed -i '/^                if (LeaveTheQueue(waiter, place))\$/,/^                }\$/d' src/Nordmann.LUI/Storage/WriterGate.cs"
expect_caught "a-sync-that-gave-up-keeps-the-next-one-out-with-its-lease" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~WriterLockTests.A_sync_that_gives_up_half_way_does_not_keep_the_next_one_out" \
  "sed -i '/            _database.AbandonLease(_name, _owner);/d' src/Nordmann.LUI/Indexes/LinkedSync.cs"
expect_caught "initialize-takes-a-lease-that-was-left-for-a-sync-that-runs" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~WriterLockTests.A_first_sync_that_gives_up_half_way_is_run_by_the_next_initialize" \
  "sed -i 's/&& !_database.AbandonedLeases(Name).Contains(/\&\& !Array.Empty<string>().Contains(/' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# 26c-2b. The removal at the end of an embedded sync begins after the empty key instead of before every key (issue #338):
#          the table of the run has no rowid, the removal goes through it by the key, and the empty key is a key. Or a
#          batch of the removal takes every key that is left out of the table, and the next batch finds none.
expect_caught "the-removal-of-an-embedded-sync-begins-after-the-empty-key" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~SyncCheckRebuildTests.The_keys_the_source_did_not_have_are_removed_a_batch_at_a_time_in_the_order_of_the_keys" \
  "sed -i \"s/=> \\\$\\\"SELECT key FROM {start} ORDER BY key LIMIT \\\$n;\\\";/=> \\\$\\\"SELECT key FROM {start} WHERE key > '' ORDER BY key LIMIT \\\$n;\\\";/\" src/Nordmann.LUI/Schema/EmbeddedSource.cs"

expect_caught "a-batch-of-the-removal-forgets-every-key-that-is-left" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~SyncCheckRebuildTests.The_keys_the_source_did_not_have_are_removed_a_batch_at_a_time_in_the_order_of_the_keys" \
  "sed -i 's/WHERE key IN (SELECT key FROM {start} ORDER BY key LIMIT \$n);\";/WHERE key IN (SELECT key FROM {start});\";/' src/Nordmann.LUI/Schema/EmbeddedSource.cs"

# 26c-2c. The table of an embedded sync has a rowid again (issue #338): every key is stored twice, in the table and in the
#          index of its primary key, and an unchanged sync of a million entries takes a second longer.
expect_caught "the-table-of-an-embedded-sync-stores-every-key-twice" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~StatementRecordTests" \
  "sed -i 's/(key TEXT PRIMARY KEY) WITHOUT ROWID;\";/(key TEXT PRIMARY KEY);\";/' src/Nordmann.LUI/Schema/EmbeddedSource.cs"

# 26c-2d. A query that the weight alone orders reads the text of every candidate again (issue #344), or the hits of such a
#          query do not get their text.
expect_caught "a-query-by-the-weight-alone-reads-the-text-of-every-candidate" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~StatementRecordTests.The_statements_of_an_embedded" \
  "sed -i 's/query.IsPrefixPath ? _prefixReadsText : wordStarts || _candidateRowsSql is null;/query.IsPrefixPath ? _prefixReadsText : true;/' src/Nordmann.LUI/Querying/CandidateReader.cs"

expect_caught "the-hits-of-a-query-by-the-weight-alone-get-no-text" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~WeightOnlyCandidateTests.A_query_by_the_weight_alone_answers_what_the_statement_with_the_texts_answers_field_by_field" \
  "sed -i 's/textFromHits: !_candidates.CarriesText(query, wordStarts),/textFromHits: !_candidates.CarriesText(query, wordStarts: true),/' src/Nordmann.LUI/Querying/QueryRunner.cs"

# 26c-2e. UpdateWeightMany (issue #339, ADR-0094) counts every pair, whether its key is there or not; takes a weight
#          out of its range; or commits what it wrote before it was cancelled.
expect_caught "update-weight-many-counts-a-key-that-is-not-there" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~UpdateWeightManyTests.A_key_that_is_not_there_changes_nothing_and_is_not_counted" \
  "sed -i '/private static int UpdateWeights(/,/return updated;/ s/if (statements.UpdateWeight(key, weight, transaction))/if (statements.UpdateWeight(key, weight, transaction) || true)/' src/Nordmann.LUI/Indexes/EmbeddedIndex.cs"

expect_caught "update-weight-many-takes-a-weight-out-of-its-range" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~UpdateWeightManyTests.A_weight_out_of_its_range_changes_nothing_in_the_own_transaction_of_the_call" \
  "sed -i '/private static int UpdateWeights(/,/return updated;/ s/RowId.ValidateWeight(weight);//' src/Nordmann.LUI/Indexes/EmbeddedIndex.cs"

expect_caught "update-weight-many-is-not-cancelled" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~UpdateWeightManyTests.A_cancelled_call_changes_nothing" \
  "sed -i '/private static int UpdateWeights(/,/return updated;/ s/cancellationToken.ThrowIfCancellationRequested();//' src/Nordmann.LUI/Indexes/EmbeddedIndex.cs"

expect_caught "update-weight-many-does-not-check-the-index-in-a-transaction-of-the-application" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~StatementRecordTests.The_statements_of_an_embedded" \
  "sed -i '/public int UpdateWeightMany(/,/return UpdateWeights(statements, weights, transaction, cancellationToken);/ s/CheckIn(transaction);//' src/Nordmann.LUI/Indexes/EmbeddedIndex.cs"

# 26c-3. The merge of an embedded index is one transaction again, or its steps do not end where they should (issue #337,
#        ADR-0093): one optimize holds the write lock for the whole search index and writes all of it to the log, whatever
#        the number of entries that changed. A merge in steps that ends early leaves segments, and every segment is one
#        more look-up for every query; one that ends only with a step that finds nothing left does not end while two
#        threads write.
expect_caught "an-embedded-sync-merges-with-one-optimize" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedMergeTests.No_step_of_the_merge_writes_more_than_a_part_of_the_search_index_to_the_log" \
  "sed -i 's/                _merge.Run(writer);/                Write(writer, source.OptimizeSql);/' src/Nordmann.LUI/Indexes/EmbeddedSync.cs"
expect_caught "optimize-of-an-embedded-index-is-one-transaction" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedMergeTests.Optimize_merges_in_steps_down_to_one_segment" \
  "sed -i 's/        new EmbeddedMerge(database, source, guard).Run(writer);/        using (database.EnterWriter()) { Execute(writer, null, source.OptimizeSql); }/' src/Nordmann.LUI/Indexes/EmbeddedCheck.cs"
expect_caught "a-step-of-the-embedded-merge-ignores-its-pages" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedMergeTests.The_merge_of_a_sync_runs_in_steps_each_in_a_transaction_of_its_own" \
  "sed -i 's/            merge.Parameters.AddWithValue(\"\$pages\", pages);/            merge.Parameters.AddWithValue(\"\$pages\", 1_000_000);/' src/Nordmann.LUI/Indexes/MergeSteps.cs"
expect_caught "the-embedded-merge-stops-after-one-step" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedMergeTests.A_sync_that_changed_one_entry_merges_its_segment_and_the_merged_index_into_one" \
  "sed -i 's/        return Total(connection, transaction) - before <= 1;/        return Total(connection, transaction) - before <= 1_000_000_000;/' src/Nordmann.LUI/Indexes/MergeSteps.cs"
expect_caught "the-embedded-merge-holds-the-write-lock-between-its-steps" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedMergeTests.A_write_of_another_thread_between_the_steps_of_the_merge_gets_the_lock_and_the_merge_ends" \
  "sed -i 's/        var steps = new MergeSteps(source.FtsTable, database.MergePages ?? DefaultPages);/        using var held = database.EnterWriter();\n        var steps = new MergeSteps(source.FtsTable, database.MergePages ?? DefaultPages);/' src/Nordmann.LUI/Indexes/EmbeddedMerge.cs"
expect_caught "the-embedded-merge-starts-over-on-every-step" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedMergeTests.A_write_of_another_thread_between_the_steps_of_the_merge_gets_the_lock_and_the_merge_ends" \
  "sed -i 's/_first ? LinkedSource.MergeSql(ftsTable) : LinkedSource.LevelMergeSql(ftsTable)/LinkedSource.MergeSql(ftsTable)/' src/Nordmann.LUI/Indexes/MergeSteps.cs"
expect_caught "the-embedded-merge-leaves-usermerge-as-it-is" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedMergeTests.A_merge_of_two_segments_that_two_writes_come_beside_is_gone_on_with_to_its_end" \
  "sed -i '/            Execute(connection, transaction, LinkedSource.UserMergeSql(ftsTable));/d' src/Nordmann.LUI/Indexes/MergeSteps.cs"
expect_caught "the-embedded-merge-counts-its-steps-by-the-pages-of-the-file" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedMergeTests.A_merge_goes_to_its_end_in_a_file_of_any_page_size" \
  "sed -i 's/\"PRAGMA page_count;\") \* Scalar(connection, transaction, \"PRAGMA page_size;\");/\"PRAGMA page_count;\") * LeafBytes;/' src/Nordmann.LUI/Indexes/MergeSteps.cs"

expect_caught "the-embedded-merge-takes-a-quarter-of-its-steps" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedMergeTests.A_merge_goes_to_its_end_when_the_search_index_is_a_large_part_of_the_file" \
  "sed -i 's|return (bytes / LeafBytes / pages) + StepsBeside;|return (bytes / LeafBytes / pages / 4) + StepsBeside;|' src/Nordmann.LUI/Indexes/MergeSteps.cs"

expect_caught "the-embedded-merge-ends-only-with-a-step-that-finds-nothing-left" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedMergeTests.A_merge_ends_while_threads_write_single_entries_without_a_pause" \
  "sed -i 's/|| ++_steps >= _most;/|| ++_steps >= long.MaxValue;/' src/Nordmann.LUI/Indexes/MergeSteps.cs"

# The same rule ends the merge of a linked sync (issue #428): two refreshes between any two steps are work for every step. The test
# refreshes in the hook after a step, without threads: whether threads line their commits up that way is luck, and a mutation needs none.
expect_caught "the-merge-of-a-linked-sync-ends-only-with-a-step-that-finds-nothing-left" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.A_sync_ends_when_two_rows_are_refreshed_after_every_step_of_its_merge" \
  "sed -i 's/|| ++_steps >= _most;/|| ++_steps >= long.MaxValue;/' src/Nordmann.LUI/Indexes/MergeSteps.cs"

# 26d. An action is used by its tag again (issue #74, ADR-0047): a tag can be moved by whoever owns the action, a
#      commit cannot. The guard of the workflows has to name it. The pattern names no commit and no version: the pins
#      move with every update of Dependabot, and a mutation that named one ran into nothing after the first.
expect_caught "an-action-pinned-by-its-tag" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_action_is_pinned_by_its_commit_and_names_its_version" \
  "sed -i -E '0,/actions\/checkout@[0-9a-f]{40} # v[0-9.]+/s//actions\/checkout@v4/' .github/workflows/ci.yml"

# 26e. A job loses its timeout (issue #74, ADR-0047): the default of GitHub is six hours of a hanging test.
expect_caught "a-job-without-a-timeout" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_job_has_a_timeout" \
  "sed -i '0,/    timeout-minutes: 10/{/    timeout-minutes: 10/d}' .github/workflows/ci.yml"

# 26f. The SDK of global.json becomes a channel (review of pull request 83): setup-dotnet turns "10.0.x" into the channel
#      10.0 and installs the latest 10.0 of the image — the pin is gone. The guard of the SDK has to name it. The pattern
#      names no version, for the same reason as 26d.
expect_caught "the-sdk-version-is-a-channel" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_sdk_is_the_one_of_global_json" \
  "sed -i -E 's/\"version\": \"[0-9]+\\.[0-9]+\\.[0-9]+\"/\"version\": \"10.0.x\"/' global.json"

# 26g. The release pushes before the gates are green (issue #75, ADR-0048): the push no longer needs the call of
#      ci.yml. The guard of the release has to name it.
expect_caught "the-release-skips-the-gate" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_release_runs_the_gates_of_every_pull_request_and_stores_no_key" \
  "sed -i 's/    needs: \\[tag, gate\\]/    needs: [tag]/' .github/workflows/publish.yml"

# 26h. A download of a pipeline that gives up on the first gateway error (issue #91): one 504 of github.com is a red check.
expect_caught "a-download-without-a-retry" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_download_of_a_pipeline_retries_a_transient_error" \
  "sed -i 's/curl -sSfL --retry 5 --retry-delay 10 /curl -sSfL /' .github/workflows/ci.yml"

# 26i. The same download without a retry, written as a command substitution (review of pull request 92, I1): a guard that
#      read lines looked for "curl " at the start and did not see "$(curl".
expect_caught "a-download-in-a-substitution-without-a-retry" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_download_of_a_pipeline_retries_a_transient_error" \
  "sed -i 's/          curl -sSfL --retry 5 --retry-delay 10 /          archive_body=\$(curl -sSfL /' .github/workflows/ci.yml"

# 26j. The download no longer says who answered (issue #91, review of pull request 92, M2): after -L the failing host can
#      be either one, and only the log can tell.
expect_caught "a-download-that-does-not-say-who-answered" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_download_of_a_pipeline_says_who_answered" \
  "sed -i 's/%{url_effective}/%{size_download}/' .github/workflows/ci.yml"

# 26k. A test that reads the clock without the trait (issue #78): it would run in the fast loop of "Category!=Timing",
#      and a loaded machine would turn it red with no fault.
expect_caught "a-clock-test-without-the-trait" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_test_that_reads_the_clock_carries_the_timing_trait" \
  "printf 'namespace Nordmann.LUI.Unit.Tests;\n\npublic sealed class ClockTests\n{\n    [Fact]\n    public void A_test()\n    {\n        _ = System.Diagnostics.Stopwatch.StartNew();\n    }\n}\n' > tests/Nordmann.LUI.Unit.Tests/ClockTests.cs"

# 26l. The trait of a class is lost (issue #78): every test of BusyTimeoutTests reads the clock.
expect_caught "a-clock-class-without-the-trait" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_test_that_reads_the_clock_carries_the_timing_trait" \
  "sed -i '/^\[Trait(\"Category\", \"Timing\")\]\$/d' tests/Nordmann.LUI.Integration.Tests/Concurrency/BusyTimeoutTests.cs"

# 26m. A polling loop without the trait (review of pull request 95, M1): the form of the test of #94 — a loop around
#      Task.Delay — was not a reading of the clock to the first version of the guard.
expect_caught "a-polling-loop-without-the-trait" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_test_that_reads_the_clock_carries_the_timing_trait" \
  "printf 'namespace Nordmann.LUI.Unit.Tests;\n\npublic sealed class PollTests\n{\n    [Fact]\n    public async Task A_test()\n    {\n        for (var i = 0; i < 3; i++)\n        {\n            await Task.Delay(10);\n        }\n    }\n}\n' > tests/Nordmann.LUI.Unit.Tests/PollTests.cs"

# 26n. A test that reads the clock through a helper of its file (review of pull request 95, M1): the body of the test
#      names no clock, the helper it calls does.
expect_caught "a-clock-helper-without-the-trait" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_test_that_reads_the_clock_carries_the_timing_trait" \
  "printf 'namespace Nordmann.LUI.Unit.Tests;\n\npublic sealed class HelperTests\n{\n    [Fact]\n    public void A_test()\n    {\n        _ = Measure();\n    }\n\n    private static long Measure() => System.Diagnostics.Stopwatch.GetTimestamp();\n}\n' > tests/Nordmann.LUI.Unit.Tests/HelperTests.cs"

# 26o. An action under the other spelling (issue #93): GitHub reads action.yaml as well as action.yml, and an action
#      pinned by its tag there was invisible to every rule of the pipelines.
expect_caught "an-action-yaml-pinned-by-its-tag" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_action_is_pinned_by_its_commit_and_names_its_version" \
  "mkdir -p .github/actions/probe && printf 'name: Probe\ndescription: x\nruns:\n  using: composite\n  steps:\n    - uses: actions/checkout@v4\n' > .github/actions/probe/action.yaml"

# 26p. The payload row reads an integer as an Int32 (issue #104): it compiles — an int widens to a long — and a count
#      beyond Int32 would be lost in the payload of a linked index.
expect_caught "a-payload-integer-read-as-int32" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~The_payload_row_reads_a_column_in_the_type_the_mapping_asks_for" \
  "sed -i 's|Reader.GetInt64(Ordinal(column))|Reader.GetInt32(Ordinal(column))|' src/Nordmann.LUI/LuiPayloadRow.cs"

# 26q. The linked builder drops the transliteration it was given (issue #105): a setting made after LinkTo would be
#      lost without a word, and the index would be another than the one described.
expect_caught "a-linked-setting-dropped" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~The_settings_made_after_LinkTo_reach_the_query_and_the_definition" \
  "sed -i 's|        _options = _options with { GermanTransliteration = enabled };||' src/Nordmann.LUI/LuiLinkedIndexBuilder.cs"

# 26r. The rebuild of a linked index only ensures a dictionary (issue #105): the frequencies would stay those of the
#      first build, whatever the weights of the table say now. Only RebuildTypoDictionary — the line of the sync is 26r' (#287).
expect_caught "a-linked-rebuild-that-builds-nothing" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_linked_index_rebuilds_its_typo_dictionary_from_the_table_as_it_is_now" \
  "sed -i 's|^            _typos.Rebuild(cancellationToken);|            _typos.EnsureBuilt(cancellationToken);|' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# 26r'. The sync of a linked index only ensures its dictionary after the batches (issue #105, #287): a built dictionary would not
#       learn the words of the table as the sync left it.
expect_caught "a-linked-sync-that-rebuilds-no-dictionary" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~The_typo_dictionary_is_rebuilt_once_after_the_batches_and_not_while_they_run" \
  "sed -i 's|^                _typos.Rebuild(cancellationToken);|                _typos.EnsureBuilt(cancellationToken);|' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# 26s. The stop of the outbox loop leaves the rounds running (issue #106, issue #148, ADR-0076): the rounds would go on against a
#      host that is shutting down. The wait of the loop ends with the stop — and a loop that swallows that end goes on into a
#      round at once, so that the test sees a round that began after the stop.
expect_caught "a-stop-that-keeps-the-rounds" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~After_the_host_stops_no_round_begins" \
  "perl -0pi -e 's|(await wait.ConfigureAwait\(false\);\n            \}\n            catch \(OperationCanceledException\)\n            \{\n)                return;|\$1                // the stop is swallowed|' src/Nordmann.LUI.Hosting/Hosting/LuiOutboxService.cs"

# 26t. A failing round stops the host (issue #106, ADR-0076): a round that fails is logged and tried again — a loop that lets the
#      failure escape ends the service, and the host with it. (The guard against overlapping rounds of the warm-up service
#      of 0.3.0 has no successor: the loop of AddLuiOutbox is one task that waits, runs a round and waits again.)
expect_caught "a-failing-round-stops-the-host" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_failing_round_is_logged_and_retried_with_backoff" \
  "sed -i 's|        catch (Exception exception)\$|        catch (TimeoutException exception)|' src/Nordmann.LUI.Hosting/Hosting/LuiOutboxService.cs"

# 26u. Two empty texts reach the division of the measure (issue #107): 0 / 0 is not a number, and a ranking that sorts by
#      it has no order.
expect_caught "two-empty-texts-divided-by-zero" "${UNIT_PROJECT}" \
  "FullyQualifiedName~SimilarityTests" \
  "sed -i '0,/        if (first.SequenceEqual(second))/s//        if (first.SequenceEqual(second) \&\& first.Length > 0)/' src/Nordmann.LUI/Similarity/DamerauMeasure.cs"

# 26u'. The same for the other measure whose branch was removed (review of pull request 113, M1): the rule is one, the
#       files are two.
expect_caught "two-empty-texts-divided-by-zero-levenshtein" "${UNIT_PROJECT}" \
  "FullyQualifiedName~SimilarityTests" \
  "sed -i '0,/        if (first.SequenceEqual(second))/s//        if (first.SequenceEqual(second) \&\& first.Length > 0)/' src/Nordmann.LUI/Similarity/LevenshteinMeasure.cs"

# 26v. A batch written during a build of the typo dictionary is not queued (issue #107): the words of a Sync during a
#      rebuild would be lost with the swap.
expect_caught "a-batch-lost-with-the-swap" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_batch_written_during_a_rebuild_is_not_lost_with_the_swap" \
  "sed -i 's|                    pending.Enqueue(text);|                    _ = text;|' src/Nordmann.LUI/Typos/TypoDictionary.cs"

# 26w. Get<T> asks no type whether it can hold null (issue #111, ADR-0052): a NULL read as a long? would throw again, as
#      it did before 0.1.0.
expect_caught "a-null-read-as-null-for-every-type-refused" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_null_column_is_null_for_a_type_that_can_hold_null_and_refused_for_one_that_cannot" \
  "sed -i 's|        return default(T) is null \&\& reader.IsDBNull(ordinal)|        return false \&\& reader.IsDBNull(ordinal)|' src/Nordmann.LUI/LuiPayloadRow.cs"

# 26x. The distance of the index is not the distance of its definition (ADR-0054): an opened index forgets how its
#       dictionary was built, and a query has to ask for the correction again. The test that opens the catalog a
#       second time has to notice.
expect_caught "the-distance-does-not-survive-a-restart" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~An_opened_index_keeps_its_distance_and_corrects_without_the_query_asking_for_it" \
  "sed -i 's|typoDistance: entry.Definition.TypoDistance,|typoDistance: LuiTypoDistance.None,|' src/Nordmann.LUI/Indexes/IndexRuntimes.cs"

# 26y. The distance of the index never reaches its dictionary (ADR-0054): every index forgives one error, whatever
#       its definition says. The index that forgives nothing would build a dictionary — and pay for it.
expect_caught "the-distance-of-the-index-never-reaches-its-dictionary" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~An_index_that_forgives_nothing_builds_no_dictionary" \
  "sed -i 's|Distance: distance, Reach: reach));|Distance: LuiTypoDistance.OneError, Reach: reach));|' src/Nordmann.LUI/Typos/TypoDictionaries.cs"

# 26z. The correction always forgives one error (ADR-0054): the enumeration is a number again, and the index that
#       forgives two errors forgives one. The typo of two errors has to stay uncorrected.
expect_caught "the-correction-always-forgives-one-error" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_typo_of_two_errors_is_corrected_by_the_index_that_forgives_two_and_by_no_other" \
  "sed -i 's|suggestions.Add(Suggest(symSpell, search.AsSpan(word.Start, word.Length), (int)_distance, _longestBeginning, edits));|suggestions.Add(Suggest(symSpell, search.AsSpan(word.Start, word.Length), 1, _longestBeginning, edits));|' src/Nordmann.LUI/Typos/TypoDictionary.cs"

# 26aa. The guard of the distance None sits in the caller that asks, not in the thing that builds
#       (ADR-0054, review of pull request #126, I1): the guard fires only when the dictionary is already
#       built — and it never is, while a build starts. A rebuild of an index that forgives nothing builds
#       the dictionary: 138 MB for a correction that is never made.
expect_caught "a-rebuild-that-forgives-nothing-builds-a-dictionary" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_rebuild_of_an_index_that_forgives_nothing_builds_no_dictionary" \
  "sed -i 's|        if (_distance == LuiTypoDistance.None)|        if (IsBuilt \&\& _distance == LuiTypoDistance.None)|' src/Nordmann.LUI/Typos/TypoDictionary.cs"
# 26y2. The query path drops a duplicate again (ADR-0055): the uniqueness of a text belongs to the data, so the
#      library answers with one hit per entry — a candidate whose search form was seen is dropped again, and the
#      four restated tests notice.
expect_caught "a-duplicate-of-a-text-is-dropped-again" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~Two_spellings_of_one_text_are_two_hits|FullyQualifiedName~The_priority_leads_the_hits|FullyQualifiedName~The_correction_is_not_swallowed|FullyQualifiedName~The_input_and_its_correction_keep" \
  "sed -i 's|        var read = 0;|        var seen = new HashSet<string>(StringComparer.Ordinal);\\n        var read = 0;|' src/Nordmann.LUI/Querying/CandidateReader.cs && sed -i 's|            candidates\\[count++\\] = new Scored { RowId = reader.GetInt64(0), Text = text, WordStart = start, Variant = variant };|            if (seen.Add(Normalizer.ToSearchForm(text, _normalization))) { candidates[count++] = new Scored { RowId = reader.GetInt64(0), Text = text, WordStart = start, Variant = variant }; }|' src/Nordmann.LUI/Querying/CandidateReader.cs"

# 26ab. The disposal of the outbox service does not wait for the round that runs (issue #148): the round holds the file of the
#      application, and the host that disposed the service is gone while LUI still writes (ADR-0076). The test of the
#      disposal has to notice.
expect_caught "a-stop-that-does-not-wait-for-the-round" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~The_host_waits_for_a_round_that_runs_when_it_is_disposed" \
  "sed -i 's|            ExecuteTask?.GetAwaiter().GetResult();|            _ = ExecuteTask;|' src/Nordmann.LUI.Hosting/Hosting/LuiOutboxService.cs"

# 27. A record that names a file that is not there (issue #137): the files of the measurements moved
#       twice, and a path that points at nothing is a broken promise.
expect_caught "a-record-that-names-a-file-that-is-not-there" "${ARCHITECTURE_PROJECT}" \
  "Every_path_of_a_record_names_a_file_that_exists" \
  "sed -i 's|tests/Nordmann.LUI.Performance.Tests/BudgetPerformance.cs|tests/Nordmann.LUI.Performance.Tests/BudgetPerformanceGone.cs|' docs/adr/0056-the-budgets-live-in-a-file.md"

# 28. A record that is not in the index of the records (issue #129): the index is written by hand, and a
#       record that is missing from it is invisible until a reader looks for it.
expect_caught "a-record-that-is-not-in-the-index" "${ARCHITECTURE_PROJECT}" \
  "Every_record_of_the_decisions_has_a_row_in_the_index" \
  "sed -i '/| \[0063\](\.\/0063-the-surface-of-0-1-0-is-the-review-of-2026-11-04-applied\.md)/d' docs/adr/README.md"

# 28b. A row of the index that points at a record that is not there (issue #129): a broken pointer in the
#       place a reader looks for a decision.
expect_caught "a-row-that-points-at-a-record-that-is-not-there" "${ARCHITECTURE_PROJECT}" \
  "Every_row_of_the_index_points_at_a_record_that_exists" \
  "sed -i 's|(\./0063-the-surface-of-0-1-0-is-the-review-of-2026-11-04-applied\.md)|(./0063-the-surface-of-0-1-0-is-gone.md)|' docs/adr/README.md"

# 29. A page that names a member the type does not have (issue #130): the page named `TypoTolerance` on a type
#       that has `TypoDistance`, and the guard of the types accepted it — it compared types, not members.
expect_caught "a-page-that-names-a-member-the-type-does-not-have" "${ARCHITECTURE_PROJECT}" \
  "The_page_names_no_member_that_the_type_does_not_have" \
  "sed -i 's|LuiTypoDistance TypoDistance { get; }|LuiTypoDistance TypoTolerance { get; }|' docs/api.md"

# 30. A block of the tutorial that does not compile (issue #128): the guard compiles the blocks of the
#      documentation and compares what they print with the pages — a block that names an API the
#      library does not have has to fail the lane.
expect_command_caught "a-tutorial-block-that-does-not-compile" \
  "${PYTHON} tools/tutorial-check.py" \
  "sed -i 's|index.SingleWord()|index.SingleWordTypo()|' docs/tutorial/01-first-index.md" \
  "docs/tutorial/01-first-index.md"

# 31. A page of the tutorial that says something else than the code does (issue #128): the text block
#      of the page is the output of the block above it, and the guard compares the two.
expect_command_caught "a-tutorial-page-that-says-something-else" \
  "${PYTHON} tools/tutorial-check.py" \
  "sed -i 's|^1: vegan (120)\$|1: vegan (999)|' docs/tutorial/01-first-index.md" \
  "docs/tutorial/01-first-index.md"

# 31b. An N-gram Dice that allocates (issue #325): the measure compares up to 500 candidates of a query on the stack. A buffer on the heap for
#      every call is what the clean window refuses — 0 bytes, by the rule of the other three measures (ADR-0079).
expect_caught "ngram-dice-allocates-its-buffer" "${UNIT_PROJECT}" \
  "NgramDiceEquivalenceTests.A_comparison_allocates_nothing" \
  "sed -i 's|var buffer = stack;|Span<uint> buffer = new uint[stack.Length];|' src/Nordmann.LUI/LuiSimilarity.cs"

# 31c. A control whose pattern is gone (issue #451): the line a control rewrites was changed, and its mutation changes nothing any
#      more. The check of the controls has to say so and name the control — in seconds, before the long run says "no test
#      caught it" about a test that was never asked.
expect_command_caught "a-control-whose-pattern-is-gone" \
  "bash tools/mutation-check.sh --check" \
  "sed -i 's|var buffer = stack;|var buffer  = stack;|' src/Nordmann.LUI/LuiSimilarity.cs" \
  "ngram-dice-allocates-its-buffer: the mutation changes nothing"

# 32. A probe that does not name the iteration that allocated (issue #134): the report of a dirty
#      window has to name the iteration and the amount. A report that says only "something
#      allocated" sends the next one after the wrong thing — and the run of 43228720565 said
#      only that 1912 bytes were allocated.
expect_caught "a-probe-that-does-not-name-the-iteration" "${UNIT_PROJECT}" \
  "The_probe_names_the_iteration_that_allocated" \
  "sed -i 's|  iteration {i}: {delta} bytes|  {i}: {delta}|' tests/Nordmann.LUI.Unit.Tests/Support/AllocationProbe.cs"

# 32a. A rule that forgives a one-off without measuring again (issue #285, ADR-0079): a one-off of the runtime inside
#      the window — one iteration, 1832 to 7312 bytes, gone on the re-run — failed the rule of the similarity four
#      times. It is forgiven only when the two windows after it are clean; forgiven at once, an allocation once in 150
#      calls would pass.
expect_caught "the-rule-measures-one-window" "${UNIT_PROJECT}" \
  "An_allocation_that_comes_back_within_two_hundred_calls_fails_the_rule" \
  "sed -i 's|        measured = 1;|        measured = Windows;|' tests/Nordmann.LUI.Unit.Tests/Support/CleanWindow.cs"

# 32b. A rule that measures one window after a one-off (issue #285, ADR-0079): both windows after it have to be clean.
expect_caught "the-rule-measures-one-window-after-a-one-off" "${UNIT_PROJECT}" \
  "An_allocation_that_comes_back_within_two_hundred_calls_fails_the_rule" \
  "sed -i 's|while (measured < Windows)|while (measured < 2)|' tests/Nordmann.LUI.Unit.Tests/Support/CleanWindow.cs"

# 32c. A rule that forgives an allocation that recurs (issue #285, ADR-0079): only a first window with one allocating
#      iteration is a one-off — two iterations are an allocation of the measure, not a one-off of the runtime.
expect_caught "the-rule-forgives-an-allocation-that-recurs" "${UNIT_PROJECT}" \
  "Two_allocating_iterations_in_one_window_are_no_one_off" \
  "sed -i 's|allocatingIterations(0) == 1|allocatingIterations(0) >= 1|' tests/Nordmann.LUI.Unit.Tests/Support/CleanWindow.cs"

# 33. A count threshold that drops the light words (issue #44): the contract with SymSpell says that a word with the
#      weight zero is a word — SymSpell drops a count of 0, so LUI adds one. A threshold of two would drop the light
#      words, and the correction of them would be gone.
expect_caught "a-count-threshold-that-drops-the-light-words" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoContractTests.The_count_threshold_is_one" \
  "sed -i 's|countThreshold: 1|countThreshold: 2|' src/Nordmann.LUI/Typos/TypoDictionary.cs"

# 34. A run that does not name the failing test (issue #154): the failure of that day was lost, because the
#      output of the run was filtered, and what was left of it was the count. A procedure that keeps the whole
#      output has to name the test that failed — the name is the answer the issue #154 is still missing.
expect_command_caught "a-run-that-does-not-name-the-failing-test" \
  "bash tools/load-run.sh --self-test" \
  "sed -i 's|printf(\"the failing test: %s|printf(\"a test failed:|' tools/load-run.sh" \
  "Nordmann.LUI.Integration.Tests.Catalog.A_test_that_failed"

# 35. A claim of a round that does not stay true (issue #185): the claim of a round that has begun is momentary — the
#      round of the test waits for the write lock of the file, which the test itself holds, so it lives about a second,
#      and a loaded machine can delay the poll of a test by more than that. A waiter that comes late must not miss the
#      round, so the claim has to stay true.
expect_caught "a-claim-of-a-round-that-does-not-stay-true" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~The_claim_of_a_round_that_has_begun_stays_true_when_the_round_is_over" \
  "sed -i 's|            Volatile.Write(ref _running, 0);|            Interlocked.Exchange(ref _roundsBegun, 0);\n            Volatile.Write(ref _running, 0);|' src/Nordmann.LUI.Hosting/Hosting/LuiOutboxService.cs"

# 35a. A handle that never looks at the SQLite schema counter (issue #265, ADR-0075): the index that another process dropped
#       and created again with another definition is read and written through the stale definition. The test with the two
#       catalogs has to see the old handle go on.
expect_caught "a-handle-that-never-looks-at-the-schema-counter" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TwoCatalogsTests.After_a_drop_and_a_recreate_by_one_catalog_the_old_handle_of_the_other_throws" \
  "sed -i 's#        if (counter == Volatile.Read(ref _validatedAt)#        if (true || counter == Volatile.Read(ref _validatedAt)#' src/Nordmann.LUI/Indexes/IndexGuard.cs"

# 35b. An open call that forgets the handle it handed out (issue #265, ADR-0075): every call builds a handle, and the thin
#       handle — the same instance for the same definition, nothing allocated — is gone.
expect_caught "an-open-call-that-forgets-its-handle" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~ThinHandleTests.Index_returns_the_same_instance_for_the_same_definition" \
  "sed -i 's|            _handles.AddOrUpdate(definition, new HandleOfDefinition(handle, runtime.Guard));|            _ = new HandleOfDefinition(handle, runtime.Guard);|' src/Nordmann.LUI/LuiCatalog.cs"

# 35c. A name that is not remembered as missing (issue #265, ADR-0075): the unknown name reloads the definitions at every
#       call, and a request for an index that is not there is a read of the whole of lui_meta.
expect_caught "a-missing-name-that-is-not-remembered" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~ThinHandleTests.An_unknown_name_reloads_once_then_throws_and_does_not_reload_again_while_the_counter_is_unchanged" \
  "sed -i 's|            _ = snapshot.Missing.TryAdd(name, 0);|            _ = snapshot.Missing.Count;|' src/Nordmann.LUI/Indexes/StoredIndexes.cs"

# 35d. A drop that leaves the runtime of the index alive (issue #265, ADR-0075): the handle of the dropped index is not
#       stale, and the next index of that name gets the typo dictionary and the handle of the old one.
expect_caught "a-drop-that-leaves-the-runtime-alive" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~ThinHandleTests.A_handle_of_an_index_that_this_catalog_dropped_stays_dropped_and_the_open_call_gives_a_new_one" \
  "sed -i 's|        StaleHandlesOf(name);|        _ = name;|' src/Nordmann.LUI/LuiCatalog.cs"

# 35e. A query that does not ask the guard (issue #265, ADR-0075): the search of a handle reads through the definition it was
#       built from, whatever the file says now.
expect_caught "a-query-that-does-not-ask-the-guard" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TwoCatalogsTests.After_a_drop_and_a_recreate_by_one_catalog_the_old_handle_of_the_other_throws" \
  "sed -i 's|        _guard?.Check(connection, snapshot);|        _ = _guard;|' src/Nordmann.LUI/Querying/QueryRunner.cs"

# 35f. A write whose transaction does not hold the write lock (issue #265, review of pull request 286): the check of the schema
#       counter and the statement are two steps again, and another process can drop the index and create it again in between —
#       the write lands in the new index, or fails with a bare SQLite error. The test that swaps the index between the two has
#       to see it.
expect_caught "a-write-that-does-not-hold-the-lock-between-check-and-statement" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~AtomicCheckTests.Upsert_never_lands_in_an_index_that_was_created_again_between_the_check_and_the_write" \
  "sed -i 's|^            var transaction = connection.BeginTransaction(deferred: false);|            var transaction = connection.BeginTransaction(deferred: true);|' src/Nordmann.LUI/Indexes/EmbeddedIndex.cs"

# 35g. A count that checks outside its snapshot (issue #265, review of pull request 286): the check and the read are two
#       snapshots, and the count can be the one of the index that was created again.
expect_caught "a-count-that-checks-outside-its-snapshot" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~AtomicCheckTests.Count_answers_for_the_index_it_checked_or_throws_and_never_reads_the_new_one" \
  "sed -i 's|        _guard?.Check(connection, snapshot);|        _guard?.Check(connection);|' src/Nordmann.LUI/Indexes/EmbeddedIndex.cs"

# 35h. A decision that is made on a snapshot another thread has replaced (issue #265, review of pull request 286): the open
#       call throws a mismatch from the stale entry — and the message advises a drop. The test in which another thread
#       reloads first has to see the false exception.
expect_caught "an-open-call-that-throws-from-a-replaced-snapshot" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~OpenCallTests.A_mismatch_that_was_judged_on_a_snapshot_another_thread_has_replaced_is_decided_again" \
  "sed -i 's#        return ReloadIfChanged() || Current.Counter != judged.Counter;#        return ReloadIfChanged();#' src/Nordmann.LUI/Indexes/StoredIndexes.cs"

# 35i. A guard that judges the newest definitions and not the snapshot of its operation (issue #265, review of pull request 286):
#       a read that pinned its snapshot between a drop and a create runs on tables that are not there.
expect_caught "a-guard-that-judges-another-snapshot-than-the-operation" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~GuardTests.A_read_that_pinned_its_snapshot_between_a_drop_and_a_create_ends_in_the_proper_exception" \
  "sed -i 's|IndexStore.ReadIndex(connection, transaction, Name);|IndexStore.ReadIndex(_stored.Database, Name);|' src/Nordmann.LUI/Indexes/IndexGuard.cs"

# 35j. A dictionary that is not looked at after it was built (issue #265, review of pull request 286): the texts of an index that
#       was created again under the handle are the dictionary of the old one.
expect_caught "a-dictionary-that-is-not-checked-after-its-build" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~AtomicCheckTests.The_typo_dictionary_of_a_handle_does_not_take_in_the_texts_of_an_index_that_was_created_again_under_it" \
  "sed -i 's|            CheckAfterTheWork();|            _ = _guard;|' src/Nordmann.LUI/Indexes/EmbeddedIndex.cs"

# 35k. The distance of the stored definition does not reach the embedded index that the typed way opens (issue #265, ADR-0054, review of
#       pull request 286): the old mutation 26x bites on the old path only.
expect_caught "the-typed-path-forgets-the-distance-of-the-index" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~An_index_opened_through_its_definition_keeps_its_distance_and_corrects_without_the_query_asking_for_it" \
  "sed -i 's|^                    typoDistance: entry.Definition.TypoDistance,|                    typoDistance: LuiTypoDistance.None,|' src/Nordmann.LUI/Indexes/IndexRuntimes.cs"

# 35l. A call that builds its handle on a snapshot that DropIndex has replaced (issue #265, ADR-0075, review of pull request 286):
#       the handle escapes the drop and works on the index that is created again.
expect_caught "a-handle-built-on-a-snapshot-that-a-drop-replaced" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~OpenCallTests.A_handle_that_was_judged_before_a_drop_and_made_after_it_is_not_returned_on_the_old_snapshot" \
  "sed -i 's|                if (StoredIndexes.Current.Counter != snapshot.Counter)|                if (snapshot is null)|' src/Nordmann.LUI/LuiCatalog.cs"

# 35l'. A drop that moves no schema counter when the tables of the index were gone already (issue #287, ADR-0075): an open call of
#        the same catalog builds a handle on the old snapshot, a reload that read the file before the drop brings the index back, and
#        another catalog never sees the drop — each handle answers on the index that is created again.
expect_caught "a-drop-that-moves-no-counter-when-the-tables-are-gone" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~OpenCallTests&FullyQualifiedName~a_drop_whose_tables_were_gone" \
  "sed -i 's|^        if (existed)\$|        if (existed \\&\\& name is null)|' src/Nordmann.LUI/Indexes/IndexStore.cs"

# 35m. A DropIndex that does not hold the lock of the handles (issue #265, ADR-0075, review of pull request 286): a call that has
#       judged the stored definition comes to the lock while the handles are marked, and builds an unmarked handle that works on
#       the index that is created again.
expect_caught "a-drop-without-the-lock-of-the-handles" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~OpenCallTests.A_call_that_waits_for_the_lock_while_DropIndex_marks_and_reads_the_definitions_does_not_escape_it" \
  "perl -0pi -e 's|lock \(_handleGate\)\n        \{\n            // the words of the dropped|if (name is not null)\n        {\n            // the words of the dropped|' src/Nordmann.LUI/LuiCatalog.cs"

# 35n. A DropIndex that reads the definitions again after it let go of the lock (issue #265, ADR-0075, review of pull request 286):
#       a call that waits for the lock sees the old snapshot and builds on it.
expect_caught "a-drop-that-reads-the-definitions-after-the-lock" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~OpenCallTests.A_call_that_waits_for_the_lock_while_DropIndex_marks_and_reads_the_definitions_does_not_escape_it" \
  "perl -0pi -e 's|            _ = StoredIndexes.Reload\(\);\n        \}\n\n        return existed;|        }\n\n        _ = StoredIndexes.Reload();\n        return existed;|' src/Nordmann.LUI/LuiCatalog.cs"

# 35o. The distance of the stored definition does not reach the linked index that the typed way opens (the twin of 35k).
expect_caught "the-typed-path-forgets-the-distance-of-the-linked-index" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypedLinkedPayloadTests.WithPayload_and_options_in_any_order" \
  "sed -i 's|^                typoDistance: entry.Definition.TypoDistance,|                typoDistance: LuiTypoDistance.None,|' src/Nordmann.LUI/Indexes/IndexRuntimes.cs"

# 35p. An entry that cannot be read is thrown without a look at the file (issue #265, review of pull request 286): the host that
#       opened a file with an index of an older fold keeps throwing the mismatch after a migrator dropped and created the index.
expect_caught "an-unreadable-row-thrown-without-a-look-at-the-file" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~OpenCallTests.A_stale_snapshot_whose_row_is_of_another_fold_is_looked_at_against_the_file_and_does_not_fail_for_ever" \
  "sed -i 's|            if (!StoredIndexes.Refresh(snapshot))|            if (unreadable is not null \|\| !StoredIndexes.Refresh(snapshot))|' src/Nordmann.LUI/LuiCatalog.cs"

# 35q. The registry gets a catch-all (issue #260, ADR-0072): a method that takes any serializer (an `object`, since the untyped serializer interface is gone) registers one serializer for
#       every type — the owner's rule is that there is none. It builds; only the guard of the shape can react.
expect_caught "the-registry-gets-a-catch-all" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_payload_registry_has_no_catch_all_and_binds_the_serializer_to_the_type" \
  "sed -i 's|    /// <summary>The copy the catalog works on: what is registered now, and nothing that is registered later.</summary>|    /// <summary>x</summary>\n    public LuiPayloadRegistry Use(object serializer) => this;\n\n    /// <summary>The copy the catalog works on: what is registered now, and nothing that is registered later.</summary>|' src/Nordmann.LUI/LuiPayloadRegistry.cs && declare_public_api 'Nordmann.LUI.LuiPayloadRegistry.Use(object! serializer) -> Nordmann.LUI.LuiPayloadRegistry!'"

# 35r. Two contexts that know a type: the first one wins (issue #260, ADR-0072): the order of the Use calls decides — the silent precedence the
#       registry refuses.
expect_caught "two-contexts-that-know-a-type-the-first-wins" "${UNIT_PROJECT}" \
  "FullyQualifiedName~LuiPayloadRegistryTests.Two_contexts_that_know_a_type_throw_naming_both" \
  "sed -i 's|        switch (known.Count)|        switch (Math.Min(known.Count, 1))|' src/Nordmann.LUI/Querying/FrozenPayloadRegistry.cs"

# 35s. An explicit registration loses to a context (issue #260, ADR-0072): the lookup skips the registrations of Use<T>.
expect_caught "an-explicit-registration-loses-to-a-context" "${UNIT_PROJECT}" \
  "FullyQualifiedName~LuiPayloadRegistryTests.Use_of_T_wins_over_a_context" \
  "sed -i 's|if (_serializers.TryGetValue(type, out var registered))|if (_serializers.TryGetValue(typeof(void), out var registered))|' src/Nordmann.LUI/Querying/FrozenPayloadRegistry.cs"

# 35t. The registry is not frozen (issue #260, ADR-0072): the catalog works on the dictionary the application can still change.
expect_caught "the-registry-is-not-frozen" "${UNIT_PROJECT}" \
  "FullyQualifiedName~LuiPayloadRegistryTests.A_change_after_the_catalog_was_opened_has_no_effect" \
  "sed -i 's|new FrozenPayloadRegistry(new Dictionary<Type, PayloadCodec>(_serializers), _contexts)|new FrozenPayloadRegistry(_serializers, _contexts)|' src/Nordmann.LUI/LuiPayloadRegistry.cs"

# 35u. The format is not part of the stored definition (issue #260, ADR-0072): the same type in another format is read silently.
expect_caught "the-format-is-not-part-of-the-fingerprint" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~PayloadFingerprintTests.The_same_type_in_another_format_throws_a_mismatch_naming_both_formats" \
  "sed -i 's|PayloadFormat: payload?.Format,|PayloadFormat: null,|' src/Nordmann.LUI/Schema/IndexDescription.cs"

# 35v. A second way to serialize appears in the options (issue #260, ADR-0072, #268): a catalog has one way to serialize payloads, the registry.
expect_caught "a-second-serializer-option-appears" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~PayloadFingerprintTests.The_registry_is_the_only_way_to_serialize_payloads" \
  "sed -i 's|    public LuiPragmas Pragmas { get; init; } = new();|    public LuiPragmas Pragmas { get; init; } = new();\n\n    /// <summary>x</summary>\n    public object? PayloadSerializer { get; init; }|' src/Nordmann.LUI/LuiCatalogOptions.cs && declare_public_api 'Nordmann.LUI.LuiCatalogOptions.PayloadSerializer.get -> object?' 'Nordmann.LUI.LuiCatalogOptions.PayloadSerializer.init -> void'"

# 35w. A payload that cannot be read is made a configuration error (issue #260, ADR-0072): a payload error is not a configuration error.
#      (The other direction — a type the registry does not know wrapped as a payload error — cannot happen any more: the type is
#      asked of the registry when the index is created or opened.)
expect_caught "a-payload-error-is-made-a-configuration-error" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~PayloadFingerprintTests.A_payload_that_cannot_be_read_is_a_payload_exception_and_not_a_configuration_exception" \
  "perl -0pi -e 's|failure = new LuiPayloadException\(indexName, key, typeof\(T\), exception.Message, exception\);\n            return default;|throw new LuiConfigurationException(exception.Message, exception);|' src/Nordmann.LUI/Querying/PayloadSource.cs"

# 35x. The name of a payload type carries the assembly version (issue #260, ADR-0072): a rebuild with another version is a changed definition.
expect_caught "the-name-of-a-payload-type-carries-the-assembly-version" "${UNIT_PROJECT}" \
  "FullyQualifiedName~PayloadTypeNameTests" \
  "sed -i 's|_ = builder.Append(arity < 0 ? name : name\[..arity\]);|_ = builder.Append(arity < 0 ? name : name[..arity]).Append(type.Assembly.GetName().Version);|' src/Nordmann.LUI/Schema/PayloadTypeName.cs"

# 35y. Object is a payload type (issue #260, review of pull request 288): a source-generated context answers for System.Object, and an index of
#       object holds the payloads of any type — the catch-all that the registry refuses.
expect_caught "object-is-a-payload-type" "${UNIT_PROJECT}" \
  "FullyQualifiedName~LuiPayloadRegistryTests.A_payload_type_that_is_no_single_type_is_refused_also_when_a_context_answers_for_it" \
  "sed -i 's|type == typeof(object) ? \"object\"|type == typeof(void) ? \"object\"|' src/Nordmann.LUI/Schema/PayloadTypeName.cs"

# 35z. (The old write path by name ignored the fingerprint — the rule went with the calls by name (#268): a definition without a payload type
#       does not open an index that stores a format, which `the-format-is-not-part-of-the-fingerprint` and the mismatch tests hold.)

# 35za. A context that fails is cached as the exception it threw (issue #260, review of pull request 288): the same instance on every use, without
#       the name of the definition.
expect_caught "a-failing-context-is-cached-as-its-own-exception" "${UNIT_PROJECT}" \
  "FullyQualifiedName~LuiPayloadRegistryTests.A_context_that_fails_is_kept_as_a_failure_and_thrown_anew_naming_the_definition" \
  "sed -i 's|catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException or ThreadAbortException))|catch (LuiConfigurationException exception)|' src/Nordmann.LUI/Querying/FrozenPayloadRegistry.cs"

# 35zb. The first sync clears the flag before it has run (issue #272, ADR-0077; the sync of #271 in LinkedSync): a sync that is cancelled after some batches would leave the
#       index reporting that it is synced — an index that is half filled, which the application believes it need not fill.
expect_caught "a-cancelled-sync-clears-the-initial-sync-flag" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.A_cancelled_sync_keeps_its_batches_leaves_NeedsInitialSync_true_and_releases_the_lease" \
  "sed -i 's|            _taken = true;|            _taken = true;\n            IndexStore.MarkSynced(connection, transaction, _name);|' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# 35zc. A complete sync does not clear the flag (issue #272, ADR-0077): the application would sync at every start.
expect_caught "a-complete-sync-leaves-the-initial-sync-flag" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedStateTests.It_becomes_false_after_a_complete_sync" \
  "sed -i 's|        IndexStore.MarkSynced(connection, transaction, _name);||' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# 35zd. The state is read without the check of the guard (issue #272, ADR-0075, ADR-0077): an index that was created again with
#       another definition would answer as if nothing had happened.
expect_caught "the-initial-sync-flag-is-read-without-the-guard" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedStateTests.The_state_of_an_index_that_was_created_again_with_another_definition_is_a_mismatch" \
  "perl -0pi -e 's|        _guard\\?\\.Check\\(connection, snapshot\\);\\n        return IndexStore.ReadNeedsInitialSync|        return IndexStore.ReadNeedsInitialSync|' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# 35ze. CreateTriggers drops and creates the triggers that are current (issue #272, ADR-0077): the triggers an application installed
#       itself would be rewritten by a call that has nothing to do.
expect_caught "create-triggers-on-current-drops-and-recreates" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTriggerTests.CreateTriggers_does_nothing_on_Current" \
  "sed -i -e 's|            if (state == LuiTriggerState.Current)|            if (state == (LuiTriggerState)(-1))|' -e 's|            if (state == LuiTriggerState.Stale)|            if (state != LuiTriggerState.None)|' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# 35zf. Create installs the triggers of a linked index (issue #272, ADR-0077): LUI would change the application's table on its own
#       (ADR-0015).
expect_caught "create-installs-the-triggers-of-a-linked-index" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTriggerTests.Create_of_a_linked_index_installs_no_triggers" \
  "perl -0pi -e 's|(                WriteDefinition\\(connection, transaction, name, definition, createdAt\\);\\n)|\$1                if (source is LinkedSource linked)\\n                {\\n                    Execute(connection, transaction, linked.TriggerScript());\\n                }\\n|' src/Nordmann.LUI/Indexes/IndexStore.cs"

# 35zg. The open does not look for the column of the state (issue #272, ADR-0077, review of pull request 290): a file of an early build
#       would fail later, at the first read or write of the state, with a SQLite error.
expect_caught "an-early-build-file-without-the-state-column-is-opened" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~FormatVersionTests.A_file_of_the_format_without_the_state_column_is_rejected_on_open" \
  "sed -i 's#if (missing.Count > 0 \&\& HasAnyIndex(connection))#if (missing.Count > 0 \&\& !HasAnyIndex(connection))#' src/Nordmann.LUI/Indexes/IndexStore.cs"

# 35zh. The open refuses a lui_meta of 0.3.0 that has no row (issue #272, review of pull request 290, round 2): a catalog without an
#       index has no format to reject, and its first Create adds the column of the state.
expect_caught "an-empty-catalog-of-0-3-0-is-refused-as-an-early-build" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~FormatVersionTests.A_catalog_of_0_3_0_without_an_index_still_opens_and_its_first_create_adds_the_state_column" \
  "sed -i 's#if (missing.Count > 0 \\&\\& HasAnyIndex(connection))#if (missing.Count > 0)#' src/Nordmann.LUI/Indexes/IndexStore.cs"

# 35zi. The first Create does not add the column to an empty lui_meta (issue #272, ADR-0077): a linked index could not write its flag.
expect_caught "the-first-create-does-not-add-the-state-column" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~FormatVersionTests.A_catalog_of_0_3_0_without_an_index_still_opens_and_its_first_create_adds_the_state_column" \
  "sed -i 's#        EnsureStateColumns(database, connection, transaction);##' src/Nordmann.LUI/Indexes/IndexStore.cs"

# 35zj. The sync does not look at its lease (issue #271, ADR-0077): a sync that was stopped for longer than the lease and whose lease another sync took over would
#       write its next batch beside the new owner — two syncs of one index, and the removal of the first would delete what the second wrote.
expect_caught "a-batch-does-not-check-the-lease" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.A_lease_that_was_taken_over_stops_the_old_owner_and_the_old_owner_leaves_the_lease_of_the_new_one_alone" \
  "sed -i '/Renew(writer, transaction, throwWhenLost: true);/d' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# 35zk. A sync takes a lease that another sync still holds (issue #271, ADR-0077): two syncs of one index at once.
expect_caught "a-sync-takes-a-lease-that-is-still-valid" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.A_second_concurrent_sync_throws_sync_in_progress_naming_the_owner_and_the_expiry" \
  "sed -i 's/ AND (sync_lease_owner IS NULL OR sync_lease_expires IS NULL OR sync_lease_expires <= \$now)//' src/Nordmann.LUI/Indexes/SyncLease.cs"

# 35zl. A sync releases a lease that is not its own (issue #271, ADR-0077): the old owner that was taken over would free the lease of the new one in its finally.
expect_caught "a-release-frees-a-lease-of-another-owner" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.A_lease_that_was_taken_over_stops_the_old_owner_and_the_old_owner_leaves_the_lease_of_the_new_one_alone" \
  "sed -i 's/ WHERE index_name = \$name AND sync_lease_owner = \$owner;\";/ WHERE index_name = \$name;\";/' src/Nordmann.LUI/Indexes/SyncLease.cs"

# 35zm. The removal of the old generation runs before the batches (issue #271, ADR-0077): a sync that is cancelled would have deleted the previous state
#       before the new one is complete.
expect_caught "the-old-generation-is-removed-before-the-batches-are-done" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.A_cancelled_sync_deletes_no_row_of_the_previous_generation" \
  "perl -0pi -e 's|(                WriteBatches\\(writer, options, cancellationToken\\);\\n)(                RemoveWhatIsOld\\(writer, options, cancellationToken\\);\\n)|\$2\$1|' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# 35zn. The removal takes the current generation with the old ones (issue #271, ADR-0077): everything the batches wrote is removed again.
expect_caught "the-removal-takes-the-current-generation-too" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.After_the_sync_the_index_holds_exactly_the_rows_of_the_table" \
  "sed -i 's/WHERE sync_generation > -\$gen AND sync_generation < \$gen ORDER BY/WHERE sync_generation > -\$gen AND sync_generation <= \$gen ORDER BY/' src/Nordmann.LUI/Schema/LinkedSource.cs"

# 35zo. A batch does not set FTS5's automerge back (issue #271, ADR-0077, ADR-0016): the index would not merge on its own after the sync.
expect_caught "a-batch-leaves-the-automerge-off" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.The_automatic_merge_of_FTS5_is_back_on_after_every_batch_and_every_step_of_the_removal" \
  "sed -i '0,/        Execute(connection, transaction, _source.AutomergeSql(DefaultAutomerge));/{//d}' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# 35zp. A step of the removal does not set automerge back (issue #271, ADR-0077).
expect_caught "a-removal-step-leaves-the-automerge-off" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.The_automatic_merge_of_FTS5_is_back_on_after_every_batch_and_every_step_of_the_removal" \
  "perl -0pi -e 's|        Execute\\(connection, transaction, _source.AutomergeSql\\(DefaultAutomerge\\)\\);\\n        return stale.Count;|        return stale.Count;|' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# 35zq. A batch is not guarded (issue #271, ADR-0075, ADR-0077): the index that another process created again between two batches would be written with the old definition's statements.
expect_caught "a-batch-of-the-sync-is-not-guarded" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.An_index_created_again_with_another_definition_between_two_batches_is_a_definition_mismatch" \
  "sed -i '/            _guard?.Check(writer, transaction);/d' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# 35zr. The merge ends after its first step (issue #271, ADR-0077): an index that was written in a hundred segments stays in a hundred segments, and the flag is cleared by a step that was not the last.
expect_caught "the-merge-stops-after-one-step" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.The_merge_is_done_when_the_sync_returns_and_the_flag_is_cleared_by_its_last_step" \
  "sed -i 's/        return Total(connection, transaction) - before <= 1;/        return Total(connection, transaction) - before <= 1_000_000_000;/' src/Nordmann.LUI/Indexes/MergeSteps.cs"

# 35zs. A single refresh writes generation 0 (issue #271, ADR-0077): the row that a refresh wrote beside a sync is removed with the old generation at its end.
expect_caught "a-refresh-writes-the-wrong-generation" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.A_row_that_a_refresh_wrote_beside_the_sync_stays_when_the_old_generation_is_removed" \
  "sed -i 's|substr({Prefix}, 1, 2), {CurrentGeneration}, \$hash \"|substr({Prefix}, 1, 2), 0, \$hash \"|' src/Nordmann.LUI/Schema/LinkedSource.cs"

# 35zt. The lease reads the system clock and not the one of the catalog (issue #271, ADR-0077): a test — and an application that fakes its time — cannot say when a lease expires.
expect_caught "the-lease-ignores-the-clock-of-the-catalog" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.A_lease_is_a_row_of_lui_meta_in_utc_and_it_is_renewed_with_every_batch" \
  "sed -i 's/private long Now() => _database.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds();/private long Now() => _database.TimeProvider is null ? 0 : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();/' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# 35zu. The keys a batch brought in step stay in the outbox (issue #271, ADR-0077): ApplyPending would do the work of the sync again.
expect_caught "a-batch-leaves-its-keys-in-the-outbox" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTriggerTests.A_refresh_and_a_sync_take_their_rows_out_of_the_outbox" \
  "sed -i 's/, _source.BatchForgetPendingSql//' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# 35zu-2. The statement that takes the keys of a batch out of the outbox goes through the index on the generation again
#          (issue #321): with text keys that index holds no key, so every batch reads every entry the sync reached so far.
expect_caught "the-outbox-step-of-text-keys-reads-every-entry-of-the-generation" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.The_statement_that_takes_the_keys_of_a_batch_out_of_the_outbox_reads_only_the_entries_of_its_range" \
  "sed -i 's/AND EXISTS (SELECT 1 FROM {EntryTable} s WHERE s.key = {PendingTable}.key AND +s.sync_generation = \$gen);\";/AND key IN (SELECT key FROM {EntryTable} WHERE {EntriesOfTheBatch(\"key\")} AND sync_generation = \$gen);\";/' src/Nordmann.LUI/Schema/LinkedTextSource.cs"

# 35zu-3. The statements with which a batch of text keys drops what very many refreshes wrote beside the sync go through the index on
#          the generation (issue #430): every batch reads every entry written beside the sync.
expect_caught "the-drop-of-a-batch-of-text-keys-by-the-key-goes-through-the-generation" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.The_statements_that_drop_what_a_refresh_wrote_beside_the_sync_read_only_the_entries_of_the_range_of_their_batch" \
  "sed -i 's/AND +s.sync_generation = -\$gen \"/AND s.sync_generation = -\$gen \"/; s/AND +sync_generation = -\$gen \"/AND sync_generation = -\$gen \"/' src/Nordmann.LUI/Schema/LinkedTextSource.cs"

# 35zu-4. A batch of text keys never takes the statements that read its range by the key (issue #430).
expect_caught "a-batch-of-text-keys-always-drops-by-the-generation" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyBesideSyncTests.A_batch_drops_what_a_refresh_wrote_beside_the_sync_with_the_statements_that_read_fewer_entries" \
  "sed -i 's/        : writtenBeside < size ? \[BatchDropUnreachedFtsSql/        : writtenBeside < long.MaxValue ? [BatchDropUnreachedFtsSql/' src/Nordmann.LUI/Schema/LinkedTextSource.cs"

# 35zu-5. A batch of text keys takes the statements that read its range by the key beside a single refresh (issue #430): some ten
#          thousand entries are read for one.
expect_caught "a-batch-of-text-keys-always-drops-by-the-key" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyBesideSyncTests.A_batch_drops_what_a_refresh_wrote_beside_the_sync_with_the_statements_that_read_fewer_entries" \
  "sed -i 's/        : writtenBeside < size ? \[BatchDropUnreachedFtsSql/        : writtenBeside < 0 ? [BatchDropUnreachedFtsSql/' src/Nordmann.LUI/Schema/LinkedTextSource.cs"

# 35zu-6. A batch of text keys runs its two statements although no entry was written beside the sync (issue #430).
expect_caught "a-batch-of-text-keys-drops-although-nothing-was-written-beside-the-sync" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyBesideSyncTests.A_batch_drops_what_a_refresh_wrote_beside_the_sync_with_the_statements_that_read_fewer_entries" \
  "sed -i 's/        writtenBeside == 0 ? \[\]/        writtenBeside < 0 ? []/' src/Nordmann.LUI/Schema/LinkedTextSource.cs"

# 35zu-7. Beside very many refreshes a batch of text keys drops nothing (issue #430): the entry of a row that is gone stays.
expect_caught "a-batch-of-text-keys-drops-nothing-beside-many-refreshes" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyBesideSyncTests.A_batch_drops_what_a_refresh_wrote_beside_the_sync_with_the_statements_that_read_fewer_entries" \
  "sed -i 's/        : \[BatchDropUnreachedFtsByKeySql, BatchDropUnreachedEntriesByKeySql\];/        : [];/' src/Nordmann.LUI/Schema/LinkedTextSource.cs"

# 35zu-8. The count of the entries written beside the sync counts every entry (issue #430): a batch takes the statements by the key
#          although nothing was refreshed.
expect_caught "the-count-of-the-entries-written-beside-the-sync-counts-every-entry" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyBesideSyncTests.A_batch_drops_what_a_refresh_wrote_beside_the_sync_with_the_statements_that_read_fewer_entries" \
  "sed -i 's/(SELECT 1 FROM {EntryTable} WHERE sync_generation = -\$gen LIMIT \$size);/(SELECT 1 FROM {EntryTable} WHERE sync_generation <> -\$gen LIMIT \$size);/' src/Nordmann.LUI/Schema/LinkedTextSource.cs"

# 35zv. The generation column has no index (issue #271, ADR-0077): every step of the removal would read the whole table of the index.
expect_caught "the-generation-column-has-no-index" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.The_table_of_LUI_has_a_generation_column_that_cannot_be_null_and_an_index_on_it" \
  "sed -i '/CREATE INDEX {EntryTable}_sync_generation ON {EntryTable}(sync_generation);/d' src/Nordmann.LUI/Schema/LinkedSource.cs"

# 35zw. The open check forgets a column of the sync (issue #271, ADR-0077): a file of the build of #272 would fail later, with a SQLite error, at the first sync.
expect_caught "an-early-file-without-the-lease-column-is-opened" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~FormatVersionTests.A_file_of_the_format_without_a_column_of_the_sync_is_rejected_on_open" \
  "sed -i '/(\"sync_lease_expires\", \"INTEGER\"),/d' src/Nordmann.LUI/Schema/Meta.cs"

# 35zx. The linked sync clears the table before it fills it (issue #271, ADR-0077): a search during the sync would see an empty index.
expect_caught "the-linked-sync-clears-the-index-first" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.A_search_during_the_sync_never_sees_an_empty_index" \
  "perl -0pi -e 's|            _taken = true;\\n|            _taken = true;\\n            Execute(connection, transaction, \\x22DELETE FROM lui_\\x22 + _name + \\x22; INSERT INTO lui_\\x22 + _name + \\x22_fts(lui_\\x22 + _name + \\x22_fts) VALUES (\\x27delete-all\\x27);\\x22);\\n|' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# 35zy. A batch does not remove the entry that a refresh wrote for a row that is gone before its batch (issue #271, review of pull request 291, B1): the row stays in the
#       index, and the removal at the end leaves it too.
expect_caught "a-batch-keeps-the-entry-of-a-row-that-is-gone" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.A_row_that_a_refresh_wrote_beside_the_sync_and_that_is_deleted_before_its_batch_is_gone_after_the_sync" \
  "sed -i 's/(string\\[\\])\\[.. drop, _source.BatchChangedSql,/(string[])[_source.BatchChangedSql,/' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# 35zz. The removal takes the entries that a refresh wrote beside the sync (issue #271, ADR-0077): a row refreshed in a range that is done would go with the old generation.
expect_caught "the-removal-takes-the-entries-a-refresh-wrote" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.A_row_that_a_refresh_wrote_beside_the_sync_stays_when_the_old_generation_is_removed" \
  "sed -i 's/WHERE sync_generation > -\$gen AND sync_generation < \$gen ORDER BY/WHERE sync_generation < \$gen ORDER BY/' src/Nordmann.LUI/Schema/LinkedSource.cs"

# 35zza. The sync does not give the write-ahead log back before a transaction (issue #271, review of pull request 291, B2): with another writer committing between the batches the log
#        is not started over and grows to the size of the whole index.
expect_caught "the-sync-does-not-give-the-log-back" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.The_write_ahead_log_is_not_the_whole_index_when_another_writer_commits_between_the_batches" \
  "sed -i '/^            ResetTheLog(writer);/d' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# 35zzb. The sync leaves the busy timeout of its connection at 0 after its checkpoint (issue #271, ADR-0077 decision 13, review of pull request 291, round 2): the connection goes back to the pool
#        configured, and every later write of LUI on it fails at once under contention for the life of the pool.
expect_caught "the-sync-leaves-the-busy-timeout-at-zero" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.The_connection_of_a_sync_goes_back_to_the_pool_with_the_busy_timeout_of_the_catalog" \
  "sed -i 's/PRAGMA busy_timeout = {_database.BusyTimeoutMilliseconds};/PRAGMA busy_timeout = {_database.BusyTimeoutMilliseconds * 0};/' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# 35zzc. The same mutation, seen from a write: a write of LUI after the sync fails after the retry of the provider instead of waiting for a lock that is held for a while.
expect_caught "a-write-after-the-sync-does-not-wait-for-the-lock" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.A_write_of_LUI_after_a_sync_waits_for_a_lock_that_is_held_for_a_while_and_does_not_fail_at_once" \
  "sed -i 's/PRAGMA busy_timeout = {_database.BusyTimeoutMilliseconds};/PRAGMA busy_timeout = {_database.BusyTimeoutMilliseconds * 0};/' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# 35zzd. The checkpoint of the sync waits for a reader that holds a snapshot of the log (issue #271, ADR-0077 decision 13, review of pull request 291, round 3): it takes SQLite's writer lock and
#        waits the busy timeout in every transaction of the sync, and the writers of the application are locked out.
expect_caught "the-checkpoint-waits-for-a-reader" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.The_checkpoint_of_the_sync_does_not_wait_for_a_reader_that_holds_a_snapshot_of_the_log" \
  "sed -i '/Execute(writer, null, \"PRAGMA busy_timeout = 0;\");/d' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# 35zzd-2. The sync starts the log over and sets no limit for it (issue #342): the file keeps the size of the largest transaction of the sync for good.
expect_caught "the-sync-sets-no-limit-for-the-log" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.A_sync_leaves_no_more_of_the_write_ahead_log_than_its_limit_however_large_its_largest_transaction_was" \
  "sed -i '/^            SetTheLimitOfTheLog(writer, LogLimitBytes);/d' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# 35zzd-3. The sync leaves its limit of the log on the connection (issue #342): the connection goes back to the pool configured, and every later write of LUI on it
#          cuts the log of the application.
expect_caught "the-sync-leaves-its-limit-of-the-log-on-the-connection" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.The_connection_of_a_sync_goes_back_to_the_pool_with_the_limit_of_the_log_it_had" \
  "sed -i '/^                GiveTheLimitOfTheLogBack(writer, limitOfTheLog);/d' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# 35zze. LongestLock counts the time the sync waited for the lock of the application (issue #271, review of pull request 291, round 3, B2): it is no time that the sync held it.
expect_caught "longest-lock-counts-the-wait-for-the-lock" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.LongestLock_does_not_count_the_time_the_sync_waited_for_the_lock_of_the_application" \
  "sed -i 's/var held = Stopwatch.StartNew();/var held = checkpoint;/' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# 35zzf. A call by name that takes a stale snapshot for the truth (issue #273, ADR-0076): the index that another process created again with another definition is
#        a mismatch for a caller that declared no definition — a false exception, thrown from a snapshot that the file has left.
expect_caught "a-call-by-name-throws-a-mismatch-from-a-stale-snapshot" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.An_index_that_was_created_again_with_another_definition_is_used_as_it_is_stored_and_throws_no_mismatch" \
  "sed -i 's|LuiDefinitionMismatchException \&\& runtime.Guard.HasFailed)|LuiDefinitionMismatchException \&\& runtime.Guard.HasFailed \&\& exception is null)|' src/Nordmann.LUI/LuiCatalog.cs"

# 35zzg. Indexes() reads the definitions from the file at every call (issue #273, ADR-0076): the definition fields come from memory, and only a move of the
#        schema counter reads lui_meta again.
expect_caught "indexes-reads-the-definitions-from-the-file-at-every-call" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.Indexes_executes_no_SQL_for_the_definition_fields" \
  "sed -i 's|        _ = StoredIndexes.ReloadIfChanged();|        _ = StoredIndexes.Reload();|' src/Nordmann.LUI/LuiCatalog.cs"

# 35zzh. Indexes() lists the memory of the catalog without asking whether the file moved (issue #273, ADR-0076): an index that another process created or dropped is
#        not in the list — a stale list.
expect_caught "indexes-lists-a-stale-snapshot" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.Indexes_finds_an_index_that_another_catalog_created_after_the_open" \
  "sed -i 's|        _ = StoredIndexes.ReloadIfChanged();|        _ = StoredIndexes.Current;|' src/Nordmann.LUI/LuiCatalog.cs"

# 35zzi. Rebuild of a linked index is not refused (issue #273, ADR-0076): the cast of the runtime fails instead of the message of the issue.
expect_caught "rebuild-of-a-linked-index-is-not-refused" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.Rebuild_of_a_linked_index_throws_with_the_message" \
  "sed -i 's|            entry => string.Equals(entry.Source, LinkedSource.SourceName, StringComparison.Ordinal)|            entry => entry is null|' src/Nordmann.LUI/LuiCatalog.cs"

# 35zzj. The refusal of Rebuild is thrown from a snapshot that the file has not been asked about (issue #273, ADR-0076): a linked name that another process
#        created again as an embedded index is refused for what it was.
expect_caught "rebuild-is-refused-on-the-word-of-a-stale-snapshot" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.A_linked_name_that_another_catalog_created_again_as_an_embedded_index_is_rebuilt_and_not_refused" \
  "perl -0pi -e 's|                if \(StoredIndexes.Refresh\(snapshot\)\)\n                \{\n                    continue;\n                \}\n\n                throw refusal;|                throw refusal;|' src/Nordmann.LUI/LuiCatalog.cs"

# 35zzk. A missing name reloads the definitions twice (issue #273, ADR-0076): the name that a user types on an admin endpoint costs two reads of lui_meta,
#        and the memory of the missing name does not save the second one.
expect_caught "a-missing-name-reloads-twice" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.A_missing_name_asked_twice_reloads_once" \
  "perl -0pi -e 's|(FindStoredByName\(string name, out StoredIndexes.Snapshot snapshot\)\n    \{\n        while \(true\)\n        \{\n)|\$1            _ = StoredIndexes.Reload();\n|' src/Nordmann.LUI/LuiCatalog.cs"

# 35zzl. The state of a typo dictionary in the list is the one of a dictionary of another definition (issue #273, ADR-0076): the index was created again under the same name,
#        and the dictionary of the old definition is reported as the dictionary of the new one.
expect_caught "indexes-reports-the-dictionary-of-another-definition" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.The_dictionary_of_another_definition_is_not_the_dictionary_of_the_stored_one" \
  "sed -i 's|_byIndex.TryGetValue(indexName, out var entry) \&\& string.Equals(entry.Fingerprint, fingerprint, StringComparison.Ordinal)|_byIndex.TryGetValue(indexName, out var entry)|' src/Nordmann.LUI/Typos/TypoDictionaries.cs"

# 35zzm. The runtime by name knows no payload columns (issue #273, review of pull request 292, B1): Check(name) of a linked index says healthy after the application dropped a column the payload is
#        built from.
expect_caught "check-by-name-ignores-the-payload-columns" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.Check_by_name_finds_a_payload_column_that_is_gone_from_the_table_without_a_map" \
  "sed -i 's|entry, counter, byName: true);|entry, counter);|' src/Nordmann.LUI/Indexes/IndexRuntimes.cs"

# 35zzn. A definition that is no JSON surfaces as the bare error of the parser (issue #273, review of pull request 292, B2): it names no index, and the operator of an admin endpoint cannot tell which one to drop.
expect_caught "a-malformed-definition-names-no-index" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.A_row_that_cannot_be_read_is_a_mismatch_that_names_the_index_on_every_path_and_spoils_no_other_index" \
  "sed -i 's|        catch (System.Text.Json.JsonException exception)\$|        catch (System.Text.Json.JsonException exception) when (json is null)|' src/Nordmann.LUI/Indexes/IndexStore.cs"

# 35zzo. A definition of 'null' is an InvalidOperationException that is no LuiException (issue #273, review of pull request 292, B2).
expect_caught "an-empty-definition-is-no-mismatch" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.A_row_that_cannot_be_read_is_a_mismatch_that_names_the_index_on_every_path_and_spoils_no_other_index" \
  "sed -i 's|throw new LuiDefinitionMismatchException(indexName, \"an empty definition\", \"a definition of this version\", advice)|throw new InvalidOperationException(\"empty\")|' src/Nordmann.LUI/Indexes/IndexStore.cs"

# 35zzp. The drop does not take a row it cannot read (issue #273, ADR-0076): the way out of a damaged row is closed.
expect_caught "the-drop-cannot-take-a-damaged-row" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.A_row_that_cannot_be_read_is_a_mismatch_that_names_the_index_on_every_path_and_spoils_no_other_index" \
  "sed -i 's|        catch (System.Text.Json.JsonException)\$|        catch (System.Text.Json.JsonException) when (indexName is null)|' src/Nordmann.LUI/Indexes/IndexStore.cs"

# 35zzq. A damaged row of a linked index is dropped as an embedded one (issue #273, review of pull request 292, round 2): the source column is not read, the outbox table stays and the next Create fails.
expect_caught "a-damaged-linked-row-is-dropped-as-an-embedded-index" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.A_damaged_row_of_a_linked_index_is_dropped_as_a_linked_index_and_its_triggers_go_only_with_the_flag" \
  "sed -i 's|        var source = stored?.Source ?? sourceName;|        var source = stored?.Source ?? EmbeddedSource.SourceName;|' src/Nordmann.LUI/Indexes/IndexStore.cs"

# 35zzr. The drop of a damaged linked row removes the triggers of the application without dropTriggers (issue #273, review of pull request 292, round 2).
expect_caught "a-damaged-linked-row-loses-its-triggers-without-the-flag" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.A_damaged_row_of_a_linked_index_is_dropped_as_a_linked_index_and_its_triggers_go_only_with_the_flag" \
  "sed -i 's|        if (!dropTriggers \&\& string.Equals(source, LinkedSource.SourceName, StringComparison.Ordinal) \&\& HasTriggers|        if (false \&\& string.Equals(source, LinkedSource.SourceName, StringComparison.Ordinal) \&\& HasTriggers|' src/Nordmann.LUI/Indexes/IndexStore.cs"

# 35zzs. A row whose source cannot be read is guessed instead of refused (issue #273, review of pull request 292, round 3): DropIndex runs the statements of an embedded index and takes the
#        triggers of the application's table without dropTriggers.
expect_caught "a-row-of-an-unknown-source-is-dropped-by-a-guess" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.A_row_whose_source_cannot_be_read_is_refused_and_nothing_is_dropped" \
  "sed -i 's|        if (existed \&\& stored is null \&\& source is not (|        if (false \&\& existed \&\& stored is null \&\& source is not (|' src/Nordmann.LUI/Indexes/IndexStore.cs"

# 35zzu. A step runs although the state of the index does not need it (issue #266, ADR-0076): the triggers are created and announced again by every call, and a second Initialize() is not a call that does nothing.
expect_caught "initialize-runs-a-step-the-state-does-not-need" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~InitializeTests.A_second_Initialize_does_nothing" \
  "sed -i 's|file.Triggers == LuiTriggerState.Current|false|' src/Nordmann.LUI/CatalogInitialization.cs"

# 35zzv. The first sync runs before the triggers exist (issue #266, ADR-0077): a row written between the two is in neither the sync nor the outbox — and the flag is false by then.
expect_caught "initialize-syncs-before-it-installs-the-triggers" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~InitializeTests.The_triggers_come_before_the_first_sync_so_that_a_row_written_between_the_two_is_not_lost" \
  "perl -0pi -e 's|(            if \\(options.InstallTriggers\\)\\n            \\{\\n                EachIndex\\(InstallTriggers\\);\\n            \\}\\n\\n)(            if \\(options.InitialSync\\)\\n            \\{\\n                EachIndex\\(RunInitialSync\\);\\n            \\}\\n)|\$2\\n\$1|' src/Nordmann.LUI/CatalogInitialization.cs"

# 35zzw. The error of one index ends the call (issue #266, ADR-0076): the other indexes are not initialized, and no report says what was done.
expect_caught "an-exception-of-one-index-stops-the-others" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~InitializeTests.One_failing_index_does_not_stop_the_others" \
  "sed -i 's|            run.Fail(step, exception);|            _ = exception; throw;|' src/Nordmann.LUI/CatalogInitialization.cs"

# 35zzx. The typo dictionaries are built before the file steps (issue #266, ADR-0076): they miss the words of the syncs, and an index with a file step left gets none.
expect_caught "dictionaries-are-built-before-the-file-steps" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~InitializeTests.Initialize_with_defaults_brings_three_indexes_to_ready_in_order" \
  "perl -0pi -e 's|(        // 1 the triggers, 2 the first syncs, 3 the outbox.*?\\n        \\}\\n\\n)(        // 4 the dictionaries.*?\\n        \\}\\n\\n)|\$2\$1|s' src/Nordmann.LUI/CatalogInitialization.cs"

# 35zzy. A dictionary is built for an index that has a file step left (issue #266, ADR-0076): it misses the words of a sync that is still to come — also when the call itself
#        switched the step off.
expect_caught "a-dictionary-is-built-for-an-index-with-a-file-step-left" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~InitializeTests.A_dictionary_waits_for_the_file_steps_of_its_index_also_when_an_option_switched_them_off" \
  "sed -i 's|if (!_readOnly \\&\\& state.File is|if (false \\&\\& state.File is|' src/Nordmann.LUI/CatalogInitialization.cs"

# 35zzz. The dictionaries are built in parallel (issue #266, ADR-0076): the peak memory is the sum of the dictionaries and not the largest.
expect_caught "the-dictionaries-are-built-in-parallel" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~InitializeTests.The_dictionaries_are_built_one_after_the_other" \
  "sed -i 's|            EachIndex(BuildTypoDictionary);|            _ = Parallel.ForEach(_runs.Where(run => run.Error is null), BuildTypoDictionary);|' src/Nordmann.LUI/CatalogInitialization.cs"

# 35zzza. A catalog that may not write tries the file steps (issue #266, ADR-0076): the triggers are refused, and the call fails for what a reader cannot do.
expect_caught "a-read-only-catalog-tries-the-file-steps" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~InitializeTests.On_a_read_only_catalog_only_the_dictionaries_are_built" \
  "sed -i 's|        if (!_readOnly)\$|        if (true)|' src/Nordmann.LUI/CatalogInitialization.cs"

# 35zzzb. The first sync does not look at the flag in the transaction that takes the lease (issue #266, ADR-0077): two catalogs that both read 'due' run the sync one after the other.
expect_caught "the-first-sync-does-not-look-at-the-flag-under-the-lease" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TwoCatalogsInitializeTests.A_sync_that_the_other_catalog_completed_after_the_state_was_read_is_not_run_again" \
  "sed -i 's|if (onlyWhenNeeded \&\& !(IndexStore.ReadNeedsInitialSync(|if (false \&\& !(IndexStore.ReadNeedsInitialSync(|' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# 35zzzc. NeedsInitialization says 'due' where another process holds the lease (issue #266, ADR-0076): the one flag no longer says what the call would do.
expect_caught "needs-initialization-reports-a-running-sync-as-due" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~InitializeTests.NeedsInitialization_reads_the_state_of_the_index_from_the_file_and_names_it_in_text" \
  "sed -i 's|(SyncRunning ? LuiInitializationNeeds.InitialSyncRunningElsewhere : LuiInitializationNeeds.InitialSync)|LuiInitializationNeeds.InitialSync|' src/Nordmann.LUI/Indexes/LinkedInitialization.cs"

# 35zzzd. The outbox loop does not back off (issue #266, ADR-0076): a round that fails is tried again at the interval, for ever, against a file that cannot be read.
expect_caught "the-outbox-service-does-not-back-off" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~OutboxTests.A_failing_round_is_logged_and_retried_with_backoff" \
  "sed -i 's|        return ticks >= _maxBackoff.Ticks ? _maxBackoff : TimeSpan.FromTicks((long)ticks);|        return _interval;|' src/Nordmann.LUI.Hosting/Hosting/LuiOutboxService.cs"

# 35zzze. The outbox loop never resets after a success (issue #266, ADR-0076): the next failure continues the ladder where it was, and the count of the failures in a row is a lie.
expect_caught "the-outbox-service-never-resets-after-a-success" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~OutboxTests.The_first_successful_round_returns_to_the_interval" \
  "sed -i 's|if (Interlocked.Exchange(ref _failures, 0) > 0)|if (Volatile.Read(ref _failures) > 0)|' src/Nordmann.LUI.Hosting/Hosting/LuiOutboxService.cs"

# 35zzzf. The outbox loop starts on a read-only catalog (issue #266, ADR-0076): every round fails, and the host that was told to apply an outbox applies none.
expect_caught "the-outbox-service-starts-on-a-read-only-catalog" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~OutboxTests.On_a_read_only_catalog_AddLuiOutbox_throws_at_start" \
  "sed -i 's|        if (_catalog.IsReadOnly)|        if (false)|' src/Nordmann.LUI.Hosting/Hosting/LuiOutboxService.cs"

# 35zzzg. The loser of the take of the lease fails (issue #266, review of #294, B2): two processes that start together both read 'the lease is free', and the one that loses the take
#         throws a LuiInitializeException — which stops a host whose initializer lets it escape.
expect_caught "the-loser-of-the-take-of-the-lease-fails" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~InitializeTests.A_lease_that_is_taken_between_the_read_and_the_take_is_running_elsewhere_and_no_failure" \
  "sed -i 's|catch (LuiSyncInProgressException exception) when (exception.Owner is not null)|catch (LuiSyncInProgressException exception) when (exception.Owner is null)|' src/Nordmann.LUI/CatalogInitialization.cs"

# 35zzzh. A wait that the timer cannot hold is accepted by the outbox registration (issue #266, review of #294, S2): the loop faults at the first wait and stops the host.
expect_caught "the-outbox-accepts-a-wait-the-timer-cannot-hold" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~OutboxTests.The_outbox_is_registered_once_with_an_interval_or_with_options_and_with_positive_values" \
  "sed -i 's/ || options.MaxBackoff > longest//' src/Nordmann.LUI.Hosting/LuiServiceCollectionExtensions.cs"

# 35zzzi. The initializer of the docs does not catch a failed call (issue #266, review of #294, round 2): it ends — or stops the host — at the first transient failure and the host stays 'not ready' for ever.
#         The class of the page is the class the tests run, so a page that teaches another one fails.
expect_caught "the-initializer-of-the-docs-gives-up-after-one-failure" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~HostPatternTests.The_initializer_the_tests_run_is_the_one_of_the_README_and_of_the_api_page" \
  "sed -i 's|                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)|                catch (InvalidOperationException exception) when (exception is null)|' README.md"

# 35zzzj. An Interval above what the timer can hold is accepted by the outbox registration (issue #266, review of #294): the loop faults at its first wait and stops the host.
expect_caught "the-outbox-accepts-an-interval-the-timer-cannot-hold" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~OutboxTests.The_outbox_is_registered_once_with_an_interval_or_with_options_and_with_positive_values" \
  "sed -i 's/ || options.Interval > longest//' src/Nordmann.LUI.Hosting/LuiServiceCollectionExtensions.cs"

# 35zzzk. The initializer of the docs catches only a LuiInitializeException (issue #266, review of #294, round 3): the error of SQLite before the first step escapes and stops the host.
expect_caught "the-initializer-of-the-docs-catches-only-its-own-exception" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~HostPatternTests.The_initializer_the_tests_run_is_the_one_of_the_README_and_of_the_api_page" \
  "sed -i 's|                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)|                catch (LuiInitializeException exception) when (!stoppingToken.IsCancellationRequested)|' docs/api.md"

# 35zzzl. The initializer of the sample (issue #263) is not the class of the docs: the application shows a start that no page teaches and no test has run.
expect_caught "the-initializer-of-the-sample-gives-up-after-one-failure" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~HostPatternTests.The_initializer_the_tests_run_is_the_one_of_the_README_and_of_the_api_page" \
  "sed -i 's|                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)|                catch (InvalidOperationException exception) when (exception is null)|' samples/Lui.Sample/SearchInitializer.cs"

# 35zzzm. A removed member is named in a page of the documentation (issue #263, criterion 2): the README teaches the warm-up service of 0.3.0, which 0.4.0 removed. Only the CHANGELOG
#         and the before half of a before / after example may name it.
expect_caught "a-removed-member-in-a-page-of-the-documentation" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~RemovedMembersTests.No_removed_member_is_named_in_the_documentation_outside_the_changelog_and_the_before_halves" \
  "sed -i '0,/^## Licence\$/s//Add the warm-up with AddLuiWarmup().\n\n## Licence/' README.md"

# 36. The clean trees stay green.
expect_pass "clean-tree-architecture" "${ARCHITECTURE_PROJECT}" "FullyQualifiedName~RepositoryLayoutTests"
expect_pass "clean-tree-unit" "${UNIT_PROJECT}" "FullyQualifiedName~NormalizerTests"

# A connection string is taken as a path again (issue #233): the catalogue would create a file that is literally called
# "Data Source=app.db". The test opens six forms of a connection string in the three ways and wants the refusal.
expect_caught "a-connection-string-is-taken-as-a-path" "${INTEGRATION_PROJECT}" \
  "A_connection_string_is_no_file_path" \
  "sed -i 's|if (ConnectionStringKeyword(path) is { } keyword)|if (ConnectionStringKeyword(path) is { } keyword \&\& path.Length == 0)|' src/Nordmann.LUI/LuiCatalog.cs"

# The refusal repeats the text it refuses (issue #233, ADR-0078): a password of the connection string would land in the
# log of the host.
expect_caught "the-refusal-repeats-the-connection-string" "${INTEGRATION_PROJECT}" \
  "The_refusal_of_a_connection_string_does_not_repeat_it" \
  "sed -i \"s|and this is a connection string: it names|and '{path}' is a connection string: it names|\" src/Nordmann.LUI/LuiCatalog.cs"

# Dependabot may propose the next major of the line of .NET again (issue #223, ADR-0047): the packages of 11.0 bring another
# SQLite engine.
expect_caught "dependabot-proposes-a-new-major-of-microsoft" "${ARCHITECTURE_PROJECT}" \
  "Dependabot_proposes_no_new_major_of_the_line_of_dotnet" \
  "sed -i \"s|- dependency-name: 'Microsoft.Data.Sqlite\\*'|- dependency-name: 'Microsoft.Data.Sqlite'|\" .github/dependabot.yml"

# Dependabot may propose the next band of the SDK (issue #223, ADR-0047): global.json and the CI name the band of 10.0.4xx.
expect_caught "dependabot-proposes-a-new-band-of-the-sdk" "${ARCHITECTURE_PROJECT}" \
  "Dependabot_proposes_no_new_band_of_the_sdk" \
  "sed -i \"s|versions: \\['>= 10.0.500'\\]|versions: ['>= 11.0.100']|\" .github/dependabot.yml"

# Dependabot moves the runtime family in parts again (issue #415, ADR-0047): the family has one version, so no part can be green.
expect_caught "dependabot-moves-the-runtime-family-in-parts" "${ARCHITECTURE_PROJECT}" \
  "Dependabot_moves_the_runtime_family_in_one_pull_request" \
  "sed -i \"/^          - 'System.IO.Hashing'\$/d\" .github/dependabot.yml"

# The noncharacters U+FFFE and U+FFFF (issue #416, ADR-0091): the SQL side leaves them to the tokenizer again, the probe asks for them again
# or forgets U+FFFD, a sync keeps the prefix keys of 0.7.0, and the table loses one of them — its fingerprint would refuse every index that exists.
expect_caught "the-sql-side-leaves-the-noncharacters-to-the-tokenizer" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~NoncharacterTests.The_sql_side_and_the_normalizer_fold_them_to_the_replacement_character" \
  "sed -i 's|var folded = .*;|var folded = expression;|' src/Nordmann.LUI/Normalization/SqlNormalizer.cs"
expect_caught "the-probe-asks-for-the-noncharacters" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~NoncharacterTests.The_probe_does_not_ask_the_tokenizer_for_them" \
  "sed -i '/probes.RemoveWhere(TokenizerFold.IsFoldedByLui);/d' src/Nordmann.LUI/Normalization/FoldProbe.cs"
expect_caught "the-probe-forgets-the-replacement-character" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~NoncharacterTests.The_probe_asks_for_the_replacement_character" \
  "sed -i '/probes.Add(0xFFFD);/d' src/Nordmann.LUI/Normalization/FoldProbe.cs"
expect_caught "a-sync-keeps-a-noncharacter-in-the-prefix-keys" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.An_entry_of_0_7_0_that_begins_with_a_noncharacter_is_written_again_once" \
  "sed -i 's| OR {HasOldPrefixKeys}||' src/Nordmann.LUI/Schema/LinkedSource.cs"
expect_caught "a-sync-of-text-keys-keeps-a-noncharacter-in-the-prefix-keys" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.An_entry_of_0_7_0_that_begins_with_a_noncharacter_is_written_again_once" \
  "sed -i 's| OR {HasOldPrefixKeys}||' src/Nordmann.LUI/Schema/LinkedTextSource.cs"
expect_caught "a-sync-asks-for-the-character-and-not-whether-the-folding-changes-the-key" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.A_sync_of_texts_that_begin_with_the_replacement_character_or_a_noncharacter_writes_them_once" \
  "sed -i 's/s.prefix_2 IS NOT {SqlNormalizer.Transliteration(\"s.prefix_2\", germanTransliteration: false)}/instr(s.prefix_2, char(65533)) > 0/; s/ AND s.prefix_2 IS NOT substr({Prefix}, 1, 2))/ AND {Prefix} IS NOT NULL)/' src/Nordmann.LUI/Schema/LinkedSource.cs"
expect_caught "a-sync-does-not-ask-what-the-row-gives" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.A_sync_of_a_broken_text_whose_prefix_becomes_a_noncharacter_writes_it_once" \
  "sed -i 's/ AND s.prefix_2 IS NOT substr({Prefix}, 1, 2))/ AND {Prefix} IS NOT NULL)/' src/Nordmann.LUI/Schema/LinkedSource.cs"
expect_caught "the-fold-table-loses-a-noncharacter" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~NoncharacterTests.The_fingerprint_of_the_table_is_the_one_the_files_since_0_5_0_hold" \
  "sed -i '/^FFFE FFFD\$/d' src/Nordmann.LUI/Normalization/tokenizer-fold.txt"

# 37. The text keys of a linked index (issue #267, ADR-0080).
# 37a. A refresh removes the entry and writes it again: the row would take a new document id with every refresh, and the ids of an index are finite.
expect_caught "a-refresh-of-a-text-key-takes-a-new-document-id" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyTests.A_refresh_follows_an_insert_an_update_and_a_delete_and_keeps_the_document_id" \
  "sed -i 's/WHERE key = {id} AND NOT EXISTS (SELECT 1 FROM {ContentTable} h WHERE {Key} = {id} AND {Indexable}); \"/WHERE key = {id}; \"/' src/Nordmann.LUI/Schema/LinkedTextSource.cs"

# 37b. A trigger notes a row that has no key: nothing takes the note out of the outbox again.
expect_caught "a-trigger-notes-a-row-without-a-key" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyTests.The_triggers_note_the_text_keys_and_the_outbox_brings_them_in" \
  "sed -i \"s/SELECT {id} WHERE typeof({id}) = 'text' AND {id} COLLATE BINARY <> '';/SELECT {id};/\" src/Nordmann.LUI/Schema/LinkedTextSource.cs"

# 37c. The last batch of a sync ends at a text instead of after every text: the keys behind it would never be indexed.
expect_caught "the-last-batch-of-text-keys-ends-at-a-text" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyTests.A_sync_in_small_batches_reaches_every_key_whatever_it_looks_like" \
  "sed -i 's/EndOfTheKeys => AfterEveryText;/EndOfTheKeys => \"zzzz\";/' src/Nordmann.LUI/Schema/LinkedTextSource.cs"

# 37d. A key column with another collation is linked: the table and the mapping of the index would not agree on what one key is.
expect_caught "a-text-key-with-another-collation-is-linked" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyTests.A_table_whose_key_is_no_binary_text_primary_key_is_refused" \
  "sed -i 's/if (!string.Equals(collation, \"BINARY\", StringComparison.OrdinalIgnoreCase))/if (collation is null)/' src/Nordmann.LUI/Indexes/LinkedTable.cs"

# 37e. The rows whose key is a blob are not counted: the report of a sync would hide rows that were left out.
expect_caught "a-row-with-a-blob-as-key-is-not-counted" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyTests.A_row_without_a_key_is_left_out_and_counted" \
  "sed -i \"s/{Key} >= x'' AND {HasText});\\\"/{Key} >= x'' AND 0);\\\"/\" src/Nordmann.LUI/Schema/LinkedTextSource.cs"

# 37f. The text source compares the key with the collation of the column (review of pull request 309): a column that says NOCASE under a binary primary
#      key would lose rows in the batches of a sync and join two rows to one entry.
expect_caught "a-text-key-is-compared-with-the-collation-of-its-column" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyTests.A_key_column_with_another_collation_than_its_primary_key_is_compared_binary" \
  "sed -i 's/private string Key => \$\"{_key} COLLATE BINARY\";/private string Key => _key;/' src/Nordmann.LUI/Schema/LinkedTextSource.cs"

# 37g. ApplyPending forgets the text keys one by one (review of pull request 309, round 2): the note of a key that the reader changed stays, and an outbox
#      with a batch of them is applied for ever.
expect_caught "a-key-of-no-text-stays-in-the-outbox" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyTests.A_key_of_bytes_that_are_no_text_leaves_the_outbox" \
  "sed -i 's/if (_source.ForgetPendingBatchSql is { } forgetTheBatch)/if (_source.ForgetPendingBatchSql is { Length: 0 } forgetTheBatch)/' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# 37h. A trigger compares the key with the collation of its column (review of pull request 309, round 2): a key that RTRIM takes for empty leaves no note.
expect_caught "a-trigger-compares-the-key-with-the-collation-of-its-column" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyTests.The_triggers_note_a_key_that_the_collation_of_its_column_takes_for_empty" \
  "sed -i \"s/AND {id} COLLATE BINARY <> '';/AND {id} <> '';/\" src/Nordmann.LUI/Schema/LinkedTextSource.cs"

# 37i. The batch that leaves the outbox is the whole outbox (review of pull request 309, round 3): the notes behind the first thousand are gone and their rows
#      are never brought in.
expect_caught "a-batch-of-text-keys-empties-the-whole-outbox" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyTests.An_outbox_of_more_keys_than_a_batch_is_applied_whole" \
  "sed -i 's/WHERE key IN (SELECT key FROM {PendingTable} ORDER BY key LIMIT \$n);/WHERE key IN (SELECT key FROM {PendingTable} WHERE \$n > 0);/' src/Nordmann.LUI/Schema/LinkedTextSource.cs"

# 37j. A batch of text keys leaves the entries a refresh wrote ahead of it (issue #267, step 3): a row that is gone before its batch stays in the index.
expect_caught "a-batch-of-text-keys-keeps-what-a-refresh-wrote-ahead-of-it" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyBesideSyncTests.A_row_that_a_refresh_wrote_in_a_range_still_to_come_and_that_is_gone_before_its_batch_is_gone_after_the_sync" \
  "sed -i 's/WHERE {Key} = {EntryTable}.key AND {Indexable});/WHERE {Key} = {EntryTable}.key AND {Indexable}) AND 0;/' src/Nordmann.LUI/Schema/LinkedTextSource.cs"

# 37k. A batch of text keys forgets every note of its range (issue #267, step 3): the note of a row the batch did not write — deleted beside the sync — is lost.
expect_caught "a-batch-of-text-keys-forgets-every-note-of-its-range" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyBesideSyncTests.A_row_that_ApplyPending_wrote_in_a_range_still_to_come_and_that_is_deleted_before_its_batch_keeps_the_note_of_its_delete" \
  "sed -i 's/AND EXISTS (SELECT 1 FROM {EntryTable} s WHERE s.key = {PendingTable}.key AND +s.sync_generation = \$gen)/AND 1/' src/Nordmann.LUI/Schema/LinkedTextSource.cs"

# 37l. Create reads the table before the stored definition (review of pull request 309): another key type under the same name is a complaint about the table.
expect_caught "create-checks-the-table-before-the-stored-definition" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyTests.Create_with_another_key_type_under_the_same_name_is_a_mismatch_naming_the_key_type" \
  "perl -0pi -e 's|(            onIndex\\(name\\);\\n)|\$1            Verify(verify, connection, transaction, name);\\n|' src/Nordmann.LUI/Indexes/IndexStore.cs"

# 38. The performance of a linked index (issue #298).
# 38a. The merge of a sync stops at FTS5's own measure of "nothing left" (fewer than usermerge segments on every level): several segments are left, and every query
#      of the index looks up each of them — the query that finds nothing was 23 % slower than on 0.3.0, which ended a sync with one optimize. The
#      test of FTS5 and the test of the two levels at the level of the sync each catch it on its own.
expect_caught "the-merge-of-a-sync-leaves-several-segments" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedMergeStepTests.One_negative_step_and_positive_steps_after_it_go_on_where_FTS5s_own_measure_stops_down_to_one_segment|FullyQualifiedName~LinkedBatchSyncTests.A_sync_that_writes_one_segment_beside_a_merged_index_merges_the_two_levels_into_one" \
  "sed -i \"s/VALUES ('merge', -\\\$pages);/VALUES ('merge', \\\$pages);/\" src/Nordmann.LUI/Schema/LinkedSource.cs"

# 38b. Every step of the merge is negative (issue #298, reviews of #315): a segment that a refresh commits between two steps starts the merge over, and
#      an application that writes more often than the merge needs steps keeps the sync from ever ending.
expect_caught "every-step-of-the-merge-is-negative" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.A_refresh_between_the_steps_of_the_merge_does_not_keep_the_sync_from_ending" \
  "sed -i '/^        _first = false;\$/d' src/Nordmann.LUI/Indexes/MergeSteps.cs"

# 38c. The merge keeps FTS5's usermerge of 4 (issue #298, fourth review of #315): a level of two or three segments that refreshes commit beside the merge
#      in progress is taken first, found too small, and a step says nothing is left with the merge unfinished — the sync ends with five segments.
expect_caught "the-merge-keeps-a-usermerge-of-four" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests.A_merge_that_a_refresh_leaves_fewer_segments_beside_than_it_merges_is_gone_on_with_to_its_end" \
  "sed -i '/^            Execute(connection, transaction, LinkedSource.UserMergeSql(ftsTable));\$/d' src/Nordmann.LUI/Indexes/MergeSteps.cs"

# 38d. A sync takes a row whose text changed for an unchanged one (issue #298, ADR-0081): the prefix keys and the weight stay, only the fingerprint of the
#      text tells the change — without it the search entry of the old text stays, whole-number keys and text keys alike.
expect_caught "a-sync-takes-a-changed-text-for-an-unchanged-one" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.A_text_that_changed_behind_its_first_two_letters_is_written_again" \
  "sed -i 's| OR s.text_hash IS NOT {TextHash.Of(_text)});\";|);\";|' src/Nordmann.LUI/Schema/LinkedSource.cs"

expect_caught "a-sync-of-text-keys-takes-a-changed-text-for-an-unchanged-one" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.A_text_that_changed_behind_its_first_two_letters_is_written_again" \
  "sed -i 's| OR s.text_hash IS NOT {TextHash.Of(_text)});\";|);\";|' src/Nordmann.LUI/Schema/LinkedTextSource.cs"

# 38e. A sync takes a row whose weight alone changed for an unchanged one (issue #298, ADR-0081): the packed rowid of its search entry keeps the old weight,
#      and the ranking with it.
expect_caught "a-sync-takes-a-new-weight-for-an-unchanged-row" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.A_row_whose_weight_alone_changed_is_written_again" \
  "sed -i 's| OR s.fts_rowid IS NOT {RowIdValue} OR | OR |' src/Nordmann.LUI/Schema/LinkedSource.cs"

expect_caught "a-sync-of-text-keys-takes-a-new-weight-for-an-unchanged-row" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.A_row_whose_weight_alone_changed_is_written_again" \
  "sed -i 's| OR s.sort_rank IS NOT {RankValue} OR | OR |' src/Nordmann.LUI/Schema/LinkedTextSource.cs"

# 38f. A sync writes every row again (issue #298, ADR-0081): the second sync of an unchanged table of a million rows took 31 s instead of 5.5 s — a delete and
#      an insert in the search index for every row.
expect_caught "a-sync-writes-every-row-again" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.A_sync_of_a_table_that_did_not_change_leaves_the_search_index_as_it_was" \
  "sed -i 's|AND (s.doc_id IS NULL OR |AND (1 OR |' src/Nordmann.LUI/Schema/LinkedSource.cs"

expect_caught "a-sync-of-text-keys-writes-every-row-again" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.A_sync_of_a_table_that_did_not_change_leaves_the_search_index_as_it_was" \
  "sed -i 's|AND (s.key IS NULL OR |AND (1 OR |' src/Nordmann.LUI/Schema/LinkedTextSource.cs"

# 38g. A batch does not mark the entries of its unchanged rows (issue #298, ADR-0081): they keep an old generation, and the removal at the end of the sync
#      takes them out of the index.
expect_caught "a-batch-does-not-keep-its-unchanged-rows" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.A_sync_of_a_table_that_did_not_change_leaves_the_search_index_as_it_was" \
  "sed -i 's|_source.BatchKeepSql, ||' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# 38h. A refresh takes the fingerprint of the text as .NET reads it (issue #298, ADR-0081): a text whose bytes are no valid UTF-8 comes back changed, its
#      fingerprint is not the one the sync takes from the bytes, and the next sync writes the row again.
expect_caught "a-refresh-takes-the-fingerprint-of-the-text-as-dotnet-reads-it" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.A_refresh_writes_the_fingerprint_that_the_next_sync_takes" \
  "sed -i 's|hash = TextHash.Compute(bytes)!;|hash = TextHash.Compute(System.Text.Encoding.UTF8.GetBytes(_encoding.GetString(bytes)))!;|' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# 38i. The statements of the changed rows start from the whole table (issue #298, ADR-0081): without the fixed order of CROSS JOIN, SQLite walked every
#      entry of the index and looked each one up among the changed rows — 2.4 s per sync of a million rows for each of two statements, with no row changed.
expect_caught "the-statements-of-the-changed-rows-start-from-the-whole-table" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.The_statements_of_the_changed_rows_start_from_the_changed_rows_and_not_from_the_whole_table" \
  "sed -i 's|c CROSS JOIN|c JOIN|g' src/Nordmann.LUI/Schema/LinkedSource.cs"

expect_caught "the-statements-of-the-changed-keys-start-from-the-whole-table" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.The_statements_of_the_changed_rows_start_from_the_changed_rows_and_not_from_the_whole_table" \
  "sed -i 's|c CROSS JOIN|c JOIN|g' src/Nordmann.LUI/Schema/LinkedTextSource.cs"

# 39a. A statement of LUI changes and no file shows it (issue #330): the record of the statements and their plans is what a reviewer reads, and
#      a statement that is not the recorded one fails the test until the file is recorded anew.
expect_caught "a-statement-changes-and-the-record-does-not-show-it" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~StatementRecordTests.The_statements_of_an_embedded_single_word_index_are_the_recorded_ones" \
  "sed -i 's|FROM {ContentTable} ORDER BY doc_id;|FROM {ContentTable} ORDER BY key;|' src/Nordmann.LUI/Schema/EmbeddedSource.cs"

# 39b. The same for a linked index with text keys (issue #330): without the fixed order of CROSS JOIN the statements of the changed rows
#      have another text, and SQLite is free to plan them another way.
expect_caught "a-statement-of-a-linked-index-changes-and-the-record-does-not-show-it" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~StatementRecordTests.The_statements_of_a_linked_index_with_text_keys_are_the_recorded_ones" \
  "sed -i 's|c CROSS JOIN|c JOIN|g' src/Nordmann.LUI/Schema/LinkedTextSource.cs"

# 39c. A statement is added to a content source for an operation the record does not run (issue #330): the record has a gap, and nobody sees it.
expect_caught "a-statement-of-a-source-that-no-operation-of-the-record-runs" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~StatementRecordTests.The_statements_of_a_linked_index_with_whole_number_keys_are_the_recorded_ones" \
  "sed -i 's|    internal string PendingCountSql => |    internal string NobodyRunsThisSql => \$\"SELECT max(rowid) FROM {PendingTable};\";\n\n    internal string PendingCountSql => |' src/Nordmann.LUI/Schema/LinkedSource.cs"

# 39d. The same for a statement the library holds as a constant, outside a content source (issue #330).
expect_caught "a-constant-statement-that-no-operation-of-the-records-runs" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~StatementRecordTests.Every_statement_the_library_holds_as_a_constant_is_in_a_record" \
  "sed -i 's|    internal const string GenerationSql = |    internal const string NobodyRunsThisSql = \"SELECT max(sync_generation) FROM lui_meta;\";\n\n    internal const string GenerationSql = |' src/Nordmann.LUI/Indexes/SyncLease.cs"

# 40a. The unique index on fts_rowid comes back in an embedded index (issue #331, ADR-0082): 3.7 MB of 46 that no statement reads.
expect_caught "an-embedded-index-keeps-a-unique-index-on-the-packed-rowid" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedIndexTests" \
  "sed -i 's|            \$\"CREATE INDEX {content}_prefix_1 ON|            \$\"CREATE UNIQUE INDEX {content}_rowid ON {content}(fts_rowid);\",\n            \$\"CREATE INDEX {content}_prefix_1 ON|' src/Nordmann.LUI/Schema/EmbeddedSource.cs"

# 40b. The same for a linked index with whole-number keys: UNIQUE on fts_rowid.
expect_caught "a-linked-index-keeps-a-unique-constraint-on-the-packed-rowid" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedIndexTests" \
  "sed -i 's|            fts_rowid       INTEGER NOT NULL,|            fts_rowid       INTEGER NOT NULL UNIQUE,|' src/Nordmann.LUI/Schema/LinkedSource.cs"

# 41. FTS5 keeps the length of every entry again in an embedded index (issue #332, ADR-0082): 3.1 MB of 46 that no statement reads.
expect_caught "an-embedded-search-index-keeps-the-sizes-of-its-entries" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedIndexTests" \
  "sed -i \"s|content_rowid = 'fts_rowid', columnsize = 0,|content_rowid = 'fts_rowid',|\" src/Nordmann.LUI/Schema/EmbeddedSource.cs"

# 42a. The normalised text is stored again beside the text (issue #333, ADR-0082): a copy of every title that the triggers can compute.
expect_caught "an-embedded-index-stores-the-normalised-text-a-second-time" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedIndexTests" \
  "sed -i 's|) VIRTUAL{CompactColumn(Rules)},|) STORED{CompactColumn(Rules)},|' src/Nordmann.LUI/Schema/EmbeddedSource.cs"

# 42b. The same for the compact text of a multi-word index.
expect_caught "a-multi-word-index-stores-the-compact-text-a-second-time" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedIndexTests" \
  "sed -i 's|SqlNormalizer.Compact(\"search_text\")}) VIRTUAL\";|SqlNormalizer.Compact(\"search_text\")}) STORED\";|' src/Nordmann.LUI/Schema/MultiWordRules.cs"

# 43a. A sync rebuilds a built typo dictionary after every run again (issue #335, ADR-0083): 5.4 s that change nothing after an unchanged sync.
expect_caught "a-sync-that-changed-nothing-rebuilds-the-typo-dictionary" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests" \
  "sed -i 's#(result.Written > 0 || result.Removed > 0 || _typos.Behind)#(true || _typos.Behind)#' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# 43b. The rows a sync removed do not count for the rebuild: their words stay in the dictionary.
expect_caught "a-sync-that-removed-a-row-leaves-its-words-in-the-typo-dictionary" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests" \
  "sed -i 's# || result.Removed > 0##' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# 43c. A sync that ended half way is forgotten: the next one writes nothing and leaves the words of the first out of the dictionary.
expect_caught "a-sync-after-one-that-ended-half-way-leaves-the-typo-dictionary-behind" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests" \
  "sed -i 's# || _typos.Behind)# || (_typos.Behind \&\& false))#' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# 43d. The batches count no written row: the report says 0 and no changed text reaches the dictionary.
expect_caught "a-sync-reports-no-written-row" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests" \
  "sed -i 's#written = Count(connection, transaction, _source.BatchChangedCountSql);#written = 0;#' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# 43e. The entries a batch dropped are not counted: the report says 0 for a refresh beside the sync whose row is gone.
expect_caught "a-sync-does-not-count-the-entries-a-batch-dropped" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests" \
  "sed -i 's#            _removed += batch.Dropped;#            _removed += 0;#' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# 43f. The mark of a half sync is never cleared: every later sync rebuilds the dictionary, changed or not.
expect_caught "a-sync-never-clears-the-mark-of-a-sync-that-ended-half-way" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests" \
  "sed -i 's#            _typos.Behind = false;#            _typos.Behind = _typos.Behind;#' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# 43g. A sync that ends while the dictionary is being built forgets that the build may have missed its rows.
expect_caught "a-sync-during-the-build-of-the-typo-dictionary-is-forgotten" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests" \
  "sed -i 's#_typos.State == LuiTypoDictionaryState.Building#false#' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# 44a. The names of the parameters of the hits statement are made anew for every query (issue #336): 20 strings, up to 1,000.
expect_caught "a-query-makes-the-names-of-the-hit-parameters-anew" "${UNIT_PROJECT}" \
  "FullyQualifiedName~HitParameterNameTests" \
  "sed -i 's#internal static string ParameterName(int index) => ParameterNames\[index\];#internal static string ParameterName(int index) => \$\"\$d{index}\";#' src/Nordmann.LUI/Querying/HitReader.cs"

# 44b. A refresh takes the fingerprint of other bytes than a sync does: the next sync writes the row again.
expect_caught "a-refresh-takes-another-fingerprint-than-a-sync" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests" \
  "sed -i 's#hash = TextHash.Compute(bytes)!;#hash = TextHash.Compute(Encoding.Unicode.GetBytes(Encoding.UTF8.GetString(bytes)))!;#' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# 44c. A refresh decodes the bytes of the text as another encoding: the dictionary learns garbled words.
expect_caught "a-refresh-decodes-the-text-wrongly-for-the-dictionary" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests" \
  "sed -i 's#learned.Add((_encoding.GetString(bytes)#learned.Add((Encoding.Latin1.GetString(bytes)#' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# 44d. A refresh decodes the bytes of the text as UTF-8 whatever the file stores (a UTF-16 file of the application): the dictionary learns garbage.
expect_caught "a-refresh-decodes-a-utf-16-file-as-utf-8" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedBatchSyncTests" \
  "sed -i 's#\"UTF-16LE\" => Encoding.Unicode,#\"UTF-16LE\" => Encoding.UTF8,#; s#\"UTF-16BE\" => Encoding.BigEndianUnicode,#\"UTF-16BE\" => Encoding.UTF8,#' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# 45a. A letter left out of a long word is looked up by the head of ten letters only (#381): the shorter heads are never
#      asked, and `zitrnenkuchen` finds nothing again.
expect_caught "a-letter-left-out-of-a-long-word-is-not-corrected" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_letter_left_out_of_a_long_word_is_corrected" \
  "sed -i 's#length >= longestBeginning - distance; length--#length >= longestBeginning; length--#' src/Nordmann.LUI/Typos/TypoDictionary.cs"

# 45b. A shorter head offers every beginning it finds (review of #386): a letter fixed in the head of nine, with a second typo kept in
#      the rest, pushes the right correction of the head of ten out.
expect_caught "a-shorter-head-pushes-the-right-correction-out" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~Two_letters_wrong_in_a_long_word_are_not_pushed_out_by_a_shorter_head" \
  "sed -i 's#.FindAll(item => CodePointCount(item.term) == longestBeginning);#.FindAll(item => item.distance > 0);#' src/Nordmann.LUI/Typos/TypoDictionary.cs"

# 45c. At two errors the head of eight is never asked (review of #386): two letters left out of a long word are not corrected.
expect_caught "two-letters-left-out-are-not-corrected-at-two-errors" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~At_two_errors_two_letters_left_out_of_a_long_word_are_corrected" \
  "sed -i 's#length >= longestBeginning - distance; length--#length >= longestBeginning - 1; length--#' src/Nordmann.LUI/Typos/TypoDictionary.cs"

# 45d. A shorter head keeps only its closest suggestions before the filter (review round 3 of #386): a beginning of another length one
#      edit away hides the beginning of ten letters two edits away.
expect_caught "a-nearer-beginning-hides-the-beginning-of-ten" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~At_two_errors_two_letters_left_out_of_a_long_word_are_corrected" \
  "sed -i 's#symSpell.Lookup(shorter, SymSpell.Verbosity.All, distance)#symSpell.Lookup(shorter, SymSpell.Verbosity.Closest, distance)#' src/Nordmann.LUI/Typos/TypoDictionary.cs"

# 45e. The reach of the typo tolerance (issue #437, ADR-0095): the dictionary is built with ten letters whatever the index says;
#      a single write learns ten letters; the head of a lookup stays at ten; the reach is not stored, or the default is; another
#      reach is not a mismatch; the reach of an index that corrects nothing is stored; a value outside the steps is taken; the
#      distance set again takes the reach back; the linked builders do not take it.
expect_caught "the-dictionary-is-built-with-ten-letters-whatever-the-reach" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests.An_error_is_corrected_as_far_into_the_word_as_the_reach_goes" \
  "sed -i 's#_longestBeginning = (int)reach;#_longestBeginning = 10;#' src/Nordmann.LUI/Typos/TypoDictionary.cs"

expect_caught "the-words-of-the-dictionary-stop-at-ten-letters" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests" \
  "sed -i 's#if (++codePoints > _longestBeginning)#if (++codePoints > 10)#' src/Nordmann.LUI/Typos/TypoDictionary.cs"

expect_caught "the-head-of-a-lookup-stays-at-ten-letters" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests" \
  "sed -i 's#(int)_distance, _longestBeginning, edits)#(int)_distance, 10, edits)#' src/Nordmann.LUI/Typos/TypoDictionary.cs"

expect_caught "the-reach-does-not-reach-the-dictionary-of-an-embedded-index" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests.A_single_write_is_learned_with_the_reach_of_the_index" \
  "sed -i 's#typoDistance, source.Definition.ToJson(), source.Definition.Reach);#typoDistance, source.Definition.ToJson());#' src/Nordmann.LUI/Indexes/EmbeddedIndex.cs"

expect_caught "the-reach-does-not-reach-the-dictionary-of-a-linked-index" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests.A_linked_index_takes_the_reach" \
  "sed -i 's#typoDistance, source.Definition.ToJson(), source.Definition.Reach);#typoDistance, source.Definition.ToJson());#' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

expect_caught "a-dictionary-that-is-replaced-is-built-with-ten-letters" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests.A_dictionary_that_replaces_one_of_another_definition_has_the_reach_of_its_own" \
  "sed -i 's#: new TypoDictionary(normalization, texts, distance, reach);#: new TypoDictionary(normalization, texts, distance);#' src/Nordmann.LUI/Typos/TypoDictionaries.cs"

# A stored definition is read into the form in which it is written (ADR-0095, decision 10; review of pull request #443).
expect_caught "a-stored-default-reach-is-another-definition" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests.A_stored_definition_that_names_the_default_is_the_definition_without_a_reach" \
  "sed -i 's#return reach == LuiTypoReach.TenLetters || definition.TypoDistance == LuiTypoDistance.None#return definition.TypoDistance == LuiTypoDistance.None#' src/Nordmann.LUI/Schema/IndexDefinition.cs"

expect_caught "a-stored-reach-of-an-index-that-corrects-nothing-is-compared" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests.A_stored_reach_of_an_index_that_corrects_nothing_is_not_compared" \
  "sed -i 's#return reach == LuiTypoReach.TenLetters || definition.TypoDistance == LuiTypoDistance.None#return reach == LuiTypoReach.TenLetters#' src/Nordmann.LUI/Schema/IndexDefinition.cs"

expect_caught "a-stored-reach-that-is-no-step-is-read" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests.A_stored_reach_that_is_none_of_the_steps_is_no_definition_of_this_version" \
  "sed -i 's#if (reach is not (LuiTypoReach.TenLetters or LuiTypoReach.TwelveLetters or LuiTypoReach.FifteenLetters))#if (json.Length == 0 \&\& reach is not (LuiTypoReach.TenLetters or LuiTypoReach.TwelveLetters or LuiTypoReach.FifteenLetters))#' src/Nordmann.LUI/Schema/IndexDefinition.cs"

expect_caught "the-reach-is-not-stored" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests.The_reach_is_part_of_the_stored_definition" \
  "sed -i 's#Options.TypoReach == LuiTypoReach.TenLetters ? null : Options.TypoReach;#Options.TypoReach == LuiTypoReach.TenLetters ? null : LuiTypoReach.TenLetters;#' src/Nordmann.LUI/Schema/IndexDescription.cs"

expect_caught "the-default-reach-is-stored" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests.The_reach_is_part_of_the_stored_definition" \
  "sed -i 's#Options.TypoDistance == LuiTypoDistance.None || Options.TypoReach == LuiTypoReach.TenLetters ? null#Options.TypoDistance == LuiTypoDistance.None ? null#' src/Nordmann.LUI/Schema/IndexDescription.cs"

expect_caught "the-reach-of-an-index-that-corrects-nothing-is-stored" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests" \
  "sed -i 's#Options.TypoDistance == LuiTypoDistance.None || Options.TypoReach == LuiTypoReach.TenLetters ? null#Options.TypoReach == LuiTypoReach.TenLetters ? null#' src/Nordmann.LUI/Schema/IndexDescription.cs"

expect_caught "another-reach-is-not-a-mismatch" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests.An_index_that_exists_is_not_created_again_or_opened_with_another_reach" \
  "sed -i '/Add(fields, \"typoReach\", stored.Reach, declared.Reach);/d' src/Nordmann.LUI/Indexes/IndexStore.cs"

expect_caught "the-list-of-the-indexes-says-ten-letters-for-every-index" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests" \
  "sed -i '/TypoReach = definition.Reach,/d' src/Nordmann.LUI/LuiCatalog.cs"

for builder in LuiEmbeddedIndexBuilder LuiLinkedIndexBuilder LuiLinkedIndexBuilderOfPayload; do
  expect_caught "a-reach-outside-the-steps-is-taken-${builder}" "${INTEGRATION_PROJECT}" \
    "FullyQualifiedName~TypoReachTests.A_reach_that_is_none_of_the_steps_is_refused" \
    "sed -i 's#if (reach is not (LuiTypoReach.TenLetters or LuiTypoReach.TwelveLetters or LuiTypoReach.FifteenLetters))#if (reach is (LuiTypoReach)(-1))#' src/Nordmann.LUI/${builder}.cs"

  expect_caught "the-builder-drops-the-reach-${builder}" "${INTEGRATION_PROJECT}" \
    "FullyQualifiedName~TypoReachTests" \
    "sed -i 's#_options = _options with { TypoReach = reach };#_ = reach;#' src/Nordmann.LUI/${builder}.cs"

  expect_caught "the-distance-set-again-takes-the-reach-back-${builder}" "${INTEGRATION_PROJECT}" \
    "FullyQualifiedName~TypoReachTests" \
    "sed -i 's#_options = _options with { TypoDistance = distance };#_options = _options with { TypoDistance = distance, TypoReach = LuiTypoReach.TenLetters };#' src/Nordmann.LUI/${builder}.cs"
done

# 46a. A query that asks for an explanation gets none (#380, ADR-0085): the switch is read nowhere.
expect_caught "a-query-that-asks-for-an-explanation-gets-none" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~ExplanationTests" \
  "sed -i 's#^        options.Explain\$#        false#' src/Nordmann.LUI/Querying/QueryRunner.cs"

# 46b. The distance of a correction of several words is the distance of its last word, not their sum (#380).
expect_caught "the-distance-of-a-correction-is-not-summed-over-its-words" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~The_distance_of_a_query_of_several_words_is_the_sum_of_its_words" \
  "sed -i 's#distance += edits is null#distance = edits is null#' src/Nordmann.LUI/Typos/TypoDictionary.cs"

# 46c. A query widens the distance of an index that forgives nothing, and is told that a dictionary that never comes is not ready (#380).
expect_caught "a-query-of-an-index-that-forgives-nothing-waits-for-a-dictionary" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_query_cannot_widen_the_distance_of_its_index" \
  "sed -i 's#=> _typoDefault != LuiTypoDistance.None \&\& (options.TypoTolerance ?? true);#=> options.TypoTolerance ?? _typoDefault != LuiTypoDistance.None;#' src/Nordmann.LUI/Querying/QueryRunner.cs"

if [ "${mutations_run}" -eq 0 ]; then
  if [ -n "${only}" ]; then
    echo "FAIL  no mutation is called ${only}"
  else
    echo "FAIL  the shard ${SHARD_INDEX}/${SHARD_COUNT} ran no mutation — the shards are more than the mutations"
  fi
  failures=$((failures + 1))
fi

case "${mode}" in
  list) ;;
  check) echo "=== ${checked} mutation(s) applied, ${failures} change(s) nothing ===" ;;
  *) echo "=== shard ${SHARD_INDEX}/${SHARD_COUNT}: ${mutations_run} of ${mutation_number} mutation(s), ${failures} failure(s) ===" ;;
esac
exit "${failures}"
