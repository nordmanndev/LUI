#!/usr/bin/env bash
#
# mutation-check.sh — prove that the guards actually bite.
#
# A green test proves nothing until it has been seen red. Every rule that the
# test suite holds up is mutated here in a copy of the repository, and the
# guard must react.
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
# A run has one copy of the repository, under git, and every mutation starts
# on the tree as it was: git puts the copy back before the next one, or the run
# stops. What the build wrote (bin, obj) stays, so a control builds what its
# mutation changed and no more — a copy per mutation built everything again
# for every mutation, and caught nothing more (issue #458). Two runs of the script
# have two copies: against the same files they would destroy each other's
# evidence.
#
# The controls are not in this file: tools/mutations holds one file per theme —
# the repository, the public API, a linked index, the typo tolerance … — and this
# script reads them in the order of their names (issue #454). This file is the
# runner: the options, the four ways a control is caught, the summary.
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
# never runs: that would prove the compiler, not the rule of the test. It writes the file of Nordmann.LUI;
# declare_public_api_of_hosting writes the one of Nordmann.LUI.Hosting.
declare_public_api() {
  printf '%s\n' "$@" >> src/Nordmann.LUI/PublicAPI.Unshipped.txt
}

declare_public_api_of_hosting() {
  printf '%s\n' "$@" >> src/Nordmann.LUI.Hosting/PublicAPI.Unshipped.txt
}

# under_git <copy> — the copy becomes a repository of its own with one commit: git says whether a mutation changed
# a file, and puts the copy back. The copy has to be clean before the first control: a commit that failed (a signing
# key, a hook) leaves every file staged, and no mutation could be told from the tree before it.
# (and the settings of the machine must not decide what counts as a change: no conversion of line ends)
under_git() {
  git -C "$1" init -q \
    && git -C "$1" config core.autocrlf false \
    && git -C "$1" add -A -f \
    && git -C "$1" -c user.name=check -c user.email=check@localhost -c commit.gpgsign=false \
         commit -q --no-verify -m "the tree before a mutation" \
    && [ -z "$(git -C "$1" status --porcelain --ignored --untracked-files=all)" ]
}

# prepare_copy <name> — prints the path of the copy of the run, with the tree as the repository has it. The first
# call makes the copy; every later one puts it back: the files of the tree as they were, and no file beside them
# except what is in a directory called bin or obj — the output of the build, also that of a project a mutation
# made. The repository ignores both names, so git calls the copy clean with them. A copy that kept the mutation of the control before would decide the
# result of this one, so the run stops when git cannot put it back — the callers stop with it, because the function
# runs in a subshell and its exit ends only that.
prepare_copy() {
  local name="$1"
  local target="${WORK}/tree"

  if [ -d "${target}/.git" ]; then
    git -C "${target}" reset -q --hard && git -C "${target}" clean -ffdxq -e bin -e obj \
      && [ -z "$(git -C "${target}" status --porcelain --untracked-files=all)" ] \
      || { echo "ABORT the copy of the run could not be put back before ${name}" >&2; exit 2; }
  else
    mkdir -p "${target}" \
      && tar -C "${ROOT}" \
           --exclude=bin --exclude=obj --exclude=artifacts --exclude=.git \
           -cf - . | tar -C "${target}" -xf - \
      && under_git "${target}" \
      || { echo "ABORT the copy of the run could not be made and put under git" >&2; exit 2; }
  fi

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
        if [ -z "$(git -C "${CHECK_COPY}" status --porcelain --ignored --untracked-files=all -- . ':(exclude)src/Nordmann.LUI/PublicAPI.Unshipped.txt' ':(exclude)src/Nordmann.LUI.Hosting/PublicAPI.Unshipped.txt')" ]; then
          echo "FAIL  $1: the mutation changes nothing — its pattern no longer matches the line it was written for"
          failures=$((failures + 1))
        fi
        # the copy goes back to the tree before the mutation, or the check stops: a copy that kept a change would
        # call every later control changed
        git -C "${CHECK_COPY}" checkout -q -- . && git -C "${CHECK_COPY}" clean -fdxq \
          || { echo "ABORT the copy of the check could not be put back after $1" >&2; exit 2; }
        checked=$((checked + 1))
      fi
      return 0 ;;
  esac
  return 1
}

# changed_nothing <copy> — true when the copy is the tree before a mutation: the mutation of the control did not
# change a file. Asked only when a control failed, to say which of the two failures it is. git answers, as it does
# for --check: what the build wrote is ignored by the repository (bin, obj, the results of the tests), and the
# declaration of a changed public API is left out for the reason given there.
changed_nothing() {
  [ -z "$(git -C "$1" status --porcelain --untracked-files=all -- . ':(exclude)src/Nordmann.LUI/PublicAPI.Unshipped.txt' ':(exclude)src/Nordmann.LUI.Hosting/PublicAPI.Unshipped.txt')" ]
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
  copy="$(prepare_copy "${name}")" || exit 2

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
  elif echo "${output}" | grep -qE "error (NU|MSB|CS|RS|CA|MA)[0-9]+"; then
    # The build refused the mutation, and the test of the filter never ran: it proves nothing about the test.
    echo "FAIL  ${name}: REFUSED BY BUILD — the mutation was meant for a test; rewrite it so that it builds"
    echo "${output}" | grep -E "error (NU|MSB|CS|RS|CA|MA)[0-9]+" | head -3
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
  copy="$(prepare_copy "${name}")" || exit 2

  ( cd "${copy}" && eval "${mutation}" ) >/dev/null 2>&1

  local output
  output="$( cd "${copy}" && dotnet build "${project}" --nologo 2>&1 )"

  if echo "${output}" | grep -qE "error ${code}\b"; then
    echo "PASS  ${name}: REFUSED BY BUILD (${code})"
  elif echo "${output}" | grep -qE "error (NU|MSB|CS|RS|CA|MA)[0-9]+"; then
    echo "FAIL  ${name}: refused by the build, but not with ${code} — the guard is not the one the script names"
    echo "${output}" | grep -E "error (NU|MSB|CS|RS|CA|MA)[0-9]+" | head -3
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
  copy="$(prepare_copy "${name}")" || exit 2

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
  copy="$(prepare_copy "${name}")" || exit 2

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
  under_git "${CHECK_COPY}" \
    || { echo "ABORT the copy of the check could not be put under git — the check would call every control changed" >&2; exit 2; }
  echo "=== mutation check: do the controls still change a file? ==="
elif [ "${mode}" = "run" ]; then
echo "=== mutation check (shard ${SHARD_INDEX}/${SHARD_COUNT}) ==="

# 0. Pre-flight: the guards are green on the clean tree. When they are not, every mutation below would "fail" for
#    the same reason — an environment that cannot run dotnet test — and the report would be ten false alarms.
preflight="$(prepare_copy "preflight")" || exit 2
if ! ( cd "${preflight}" && dotnet test "${ARCHITECTURE_PROJECT}" \
    --filter "FullyQualifiedName~RepositoryLayoutTests" --nologo 2>&1 ) | grep -q "Passed!"; then
  echo "ABORT the architecture tests do not pass on the clean tree — fix the environment first"
  echo "      (dotnet on the PATH, a writable DOTNET_CLI_HOME: ${DOTNET_CLI_HOME}, packages restorable)"
  exit 2
fi
fi

# The controls: one file per theme under tools/mutations, read in the order of the file names (issue #454).
# A file that cannot be read stops the run: bash skips a file with a syntax error, and its controls would be gone
# from a run that stays green.
themes=("${ROOT}"/tools/mutations/*.sh)
[ -f "${themes[0]}" ] || { echo "ABORT no file of controls under tools/mutations" >&2; exit 2; }
for theme in "${themes[@]}"; do
  # (asked of the syntax, not of the result of the file: that is the result of its last control)
  bash -n "${theme}" || { echo "ABORT the controls of ${theme} could not be read" >&2; exit 2; }
  # shellcheck source=/dev/null
  . "${theme}"
done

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
