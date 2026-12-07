#!/usr/bin/env bash
# Rewrites docs/api/openapi.json from a Production host with deploy/auth.yaml (spec 0022, A3). Run it before a release and whenever
# OpenApiSnapshotTests fails; then review the diff and commit it. It needs Docker for the test database.
# The test fails on purpose after writing the file, so this script checks the log instead of the exit code.
set -euo pipefail
cd "$(dirname "$0")/.."
target=docs/api/openapi.json
mkdir -p artifacts "$(dirname "$target")"
log=artifacts/openapi-snapshot.log

fail() {
  echo "openapi-snapshot: $1" >&2
  echo "--- last 40 lines of $log ---" >&2
  tail -n 40 "$log" >&2 || true
  exit 1
}

before=""
if [ -f "$target" ]; then before=$(sha256sum "$target" | cut -d' ' -f1); fi

dotnet build Auth-Core.slnx -v q -nologo > "$log" 2>&1 || fail "the build failed"

set +e
AUTH_CORE_OPENAPI_WRITE=1 dotnet test --project tests/Auth.IntegrationTests --no-build \
  --filter-class "*OpenApiSnapshotTests" --max-threads 2 2>&1 | tee -a "$log"
set -e

count=$(grep -Eo '(total|suma): [0-9]+' "$log" | tail -n 1 | grep -Eo '[0-9]+' || true)
if [ -z "$count" ] || [ "$count" -eq 0 ]; then fail "no test ran (summary count ${count:-missing})"; fi
grep -q "the snapshot was rewritten" "$log" || fail "the test did not write the snapshot (a different failure, see the log)"
[ -f "$target" ] || fail "$target does not exist after the run"

after=$(sha256sum "$target" | cut -d' ' -f1)
if [ "$before" = "$after" ]; then
  echo "$target unchanged: nothing to commit. Log: $log"
else
  git --no-pager diff --stat -- "$target"
  echo "$target rewritten: review the diff above and commit it. Log: $log"
fi
