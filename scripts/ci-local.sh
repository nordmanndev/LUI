#!/usr/bin/env bash
# scripts/ci-local.sh — the local equivalent of the hosted CI.
#
# When the hosted CI cannot run (the Actions minutes of the account are spent,
# the runner is never assigned, the machine has no network), this script is
# the CI: every step below is a step of `.github/workflows/backend.yml` and
# `.github/workflows/frontend.yml`, in the same order, with the same
# configuration (Release), on the same deliberately hostile machine
# (TZ=Asia/Kolkata, LANG=de_DE.UTF-8 — a zone with a half-hour offset and no
# daylight saving, and a German locale: what the tests assert must not depend
# on either).
#
# The project may adapt the file: it is the project's own from the first sync.
#
# Two steps are not in the workflows, and both are marked:
#   - the project's own gates, if it declares them (a project that has its own
#     frontend outside `web/` keeps its own gates; the workflows only know the
#     browser starter);
#   - the Standards tests, when the project has them — the workflow runs them
#     only if they exist.
#
# The browser: `frontend` installs Chromium (npx playwright install) unless
# PLAYWRIGHT_CHROMIUM_PATH names one (playwright.config.js uses it).
#
# Usage: bash scripts/ci-local.sh [backend|frontend|all]
set -uo pipefail

WHAT="${1:-all}"
# The project this run belongs to: the folder the script sits in, unless PROJECT_ROOT says otherwise
# (then the script can live anywhere).
cd "${PROJECT_ROOT:-$(cd "$(dirname "$0")/.." && pwd)}"

APP_DIR="${APP_DIR:-web}"

export TZ=Asia/Kolkata
export LANG=de_DE.UTF-8

# The SDK that global.json asks for: the one on the PATH may be older. Try the
# usual roots until `dotnet --version` succeeds in the project — that is the
# test that matters, not the version number.
if ! dotnet --version > /dev/null 2>&1; then
  for root in /root/.dotnet "$HOME/.dotnet" /usr/share/dotnet; do
    [ -x "$root/dotnet" ] || continue
    export DOTNET_ROOT="$root"
    export PATH="$root:$PATH"
    dotnet --version > /dev/null 2>&1 && break
  done
fi

FAILED=()

step() {                      # step <name> <command...>
  local name="$1"; shift
  printf '\n=== %s\n' "$name"
  if "$@"; then
    printf '%s\n' "--- PASS  $name"
  else
    printf '%s\n' "--- FAIL  $name"
    FAILED+=("$name")
  fi
}

skip() { printf '\n--- SKIP  %s\n' "$1"; }

# --- backend (.github/workflows/backend.yml) -------------------------------

backend() {
  if [ ! -f global.json ] && [ ! -d src ]; then
    skip "backend (no backend in this project)"
    return
  fi
  step "dotnet restore --locked-mode" dotnet restore --locked-mode
  step "dotnet build --no-restore --configuration Release" \
    dotnet build --no-restore --configuration Release
  step "dotnet format --no-restore --verify-no-changes" \
    dotnet format --no-restore --verify-no-changes
  step "No known vulnerable package (dependency-scan)" bash -c \
    'out=$(dotnet list package --vulnerable --include-transitive 2>&1); echo "$out"; ! grep -q "has the following vulnerable packages" <<<"$out"'
  if compgen -G "tests/Standards.Tests/*.csproj" > /dev/null; then
    step "Standards tests" dotnet test --no-build --configuration Release tests/Standards.Tests --logger "console;verbosity=normal"
  else
    skip "Standards tests (tests/Standards.Tests does not exist yet)"
  fi
  # The CI checks out a fresh tree: it has no database from an earlier run. A
  # local run does, and a seeder that skips what exists keeps the old rows —
  # so the local run would test against data the CI never sees. The local
  # equivalent therefore starts with the same fresh tree: the test databases
  # (gitignored build output) go.
  step "Clear the local test databases (the CI starts with a fresh checkout)" \
    bash -c 'find tests -path "*/bin/*" -name "*.db" -print -delete 2>/dev/null; true'
  step "Tests, on a deliberately hostile machine" \
    dotnet test --no-build --configuration Release --logger "console;verbosity=normal"
}

# --- frontend (.github/workflows/frontend.yml) -----------------------------

frontend() {
  if [ ! -d "$APP_DIR" ]; then
    skip "frontend (no $APP_DIR/ folder)"
    return
  fi
  pushd "$APP_DIR" > /dev/null
  if [ -d node_modules ]; then
    # The CI's `npm ci` means "install exactly the lock file" — on a fresh
    # checkout there is no node_modules to wipe. Here it exists, and wiping it
    # fails on a network filesystem (EBUSY on the unlink). The tree `npm ci`
    # would produce is the tree that is there, so the mirror checks it.
    step "npm ci (node_modules present — the tree is checked, not wiped)" npm ls --depth=0
  else
    step "npm ci" npm ci
  fi
  step "npm run lint" npm run lint
  step "npm run test:unit" npm run test:unit
  step "The types are the types of the backend's api/openapi.json" bash -c \
    'npm run api -- --if-present && git diff --exit-code -- src/api'
  step "The services and every caller type-check against the contract" npm run check
  step "Build (hashed names, nothing from node_modules, no inline script)" npm run build
  # The workflow installs the browser with its system dependencies. Without root
  # (or without a network) that fails - then the browser alone is enough.
  # A browser the machine already has is named in PLAYWRIGHT_CHROMIUM_PATH (playwright.config.js uses it): then nothing is installed.
  if [ -z "${PLAYWRIGHT_CHROMIUM_PATH:-}" ]; then
    step "npx playwright install --with-deps chromium" bash -c \
      'npx playwright install --with-deps chromium || npx playwright install chromium'
  else
    skip "npx playwright install (PLAYWRIGHT_CHROMIUM_PATH names the browser)"
  fi
  step "E2E against the built app (boot under the strict CSP, the pages, axe)" npm run test:e2e
  if [ -f ../tools/vendor.py ]; then
    step "Vendored files match vendor.json and OSV knows no vulnerability" \
      python3 ../tools/vendor.py ./ check
  else
    skip "Vendored files match vendor.json (no tools/vendor.py)"
  fi
  if [ -f ../tools/audit-frontend.py ]; then
    step "The frontend audit" python3 ../tools/audit-frontend.py ./
  else
    skip "The frontend audit (no tools/audit-frontend.py)"
  fi
  popd > /dev/null
}

# --- the project's own gates (not in the workflows) ------------------------

project_gates() {
  if [ ! -f package.json ]; then
    skip "the project's own gates (no package.json)"
    return
  fi
  local script=""
  for candidate in verify:frontend verify; do
    if grep -q "\"$candidate\"" package.json; then script="$candidate"; break; fi
  done
  if [ -z "$script" ]; then
    skip "the project's own gates (the project declares no verify script)"
    return
  fi
  step "The project's own gates (npm run $script)" npm run "$script"
}

case "$WHAT" in
  backend) backend ;;
  frontend) frontend; project_gates ;;
  all) backend; frontend; project_gates ;;
  *) echo "usage: $0 [backend|frontend|all]" >&2; exit 2 ;;
esac

printf '\n=====================================================\n'
if [ ${#FAILED[@]} -eq 0 ]; then
  printf 'ALL STEPS PASS\n'
  exit 0
fi
printf 'FAILED STEPS (%d):\n' "${#FAILED[@]}"
for name in "${FAILED[@]}"; do printf '  - %s\n' "$name"; done
exit 1
