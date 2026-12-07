#!/usr/bin/env bash
# Records the hook payloads of the real Claude Code of this machine into tests/skills-hooks/fixtures/claude/ (spec 0014,
# "Recording"). Each case is one `claude -p` run in a fresh, isolated folder; the script costs a few cents per run. It refuses to
# run under CI. Every command of the script, not only claude, runs through run_isolated; only claude gets the login.
# Read the diff of tests/skills-hooks/fixtures/claude/ before it is committed.
#   bash scripts/record-claude-hook-fixtures.sh [--login api-key|oauth]
# When a run fails after something was recorded, the raw recordings are copied to a folder under the system temp and the
# script prints its path, so that `node tests/skills-hooks/support/normalise-fixtures.mjs <folder> <fixtures folder>` can be
# repeated without another paid run. The result files of the cases stay in a second folder, printed with the failure.
set -euo pipefail

REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
. "$REPO/scripts/lib/isolation.sh"
refuse_ci record-claude-hook-fixtures "it spends money and runs an agent on this machine"
USAGE="usage: bash scripts/record-claude-hook-fixtures.sh [--login api-key|oauth]"
LOGIN_CHOICE=""
if [ "${1:-}" = --login ]; then
  [ $# -ge 2 ] || { echo "record-claude-hook-fixtures: --login needs api-key or oauth. $USAGE" >&2; exit 2; }
  LOGIN_CHOICE="$2"
  shift 2
fi
[ $# -eq 0 ] || { echo "$USAGE" >&2; exit 2; }
command -v claude > /dev/null 2>&1 || { echo "record-claude-hook-fixtures: claude is not on PATH" >&2; exit 2; }
pick_login record-claude-hook-fixtures "$LOGIN_CHOICE"
EXTRA_VARS=()

WORK="$(mktemp -d)"
LOGS="$(mktemp -d)"
NPM_CACHE="$WORK/npm-cache"
REC="$WORK/recordings"
PROJECT="$WORK/run/project"
KEPT=""
cleanup() {
  local status=$?
  if [ "$status" -ne 0 ]; then
    if ls "$REC"/*-pre-*.json "$REC"/*-post-*.json > /dev/null 2>&1; then
      KEPT="$(mktemp -d)"
      cp -R "$REC/." "$KEPT/"
      echo "record-claude-hook-fixtures: the raw recordings are kept in $(mixed "$KEPT") (outside the repository, never commit them)" >&2
      echo "record-claude-hook-fixtures: to repeat the normaliser: node tests/skills-hooks/support/normalise-fixtures.mjs \"$KEPT\" tests/skills-hooks/fixtures/claude" >&2
    fi
    echo "record-claude-hook-fixtures: the result file of each case is in $(mixed "$LOGS")" >&2
  else
    rm -rf "$LOGS"
  fi
  rm -rf "$WORK"
}
trap cleanup EXIT
mkdir -p "$REC" "$PROJECT" "$WORK/run/home" "$WORK/run/config" "$WORK/run/tmp"

# Commands of the script itself: the same clean environment as the run, no login, and no git configuration of this machine
# (no signing, no hooks, no templates).
clean() { run_isolated "$WORK/run" no "$@"; }
git_clean() {
  EXTRA_VARS=(GIT_CONFIG_NOSYSTEM=1 GIT_CONFIG_GLOBAL=/dev/null)
  local status=0
  run_isolated "$WORK/run" no git -c commit.gpgsign=false -c core.hooksPath=/dev/null "$@" || status=$?
  EXTRA_VARS=()
  return "$status"
}
# short <folder>: the 8.3 form of a folder on Windows, or nothing.
short() { if command -v cygpath > /dev/null 2>&1; then cygpath -d "$1" 2> /dev/null || true; fi; }

# The version is the first line of standard output only; a warning on standard error must never become the recorded version.
if ! VERSION="$(clean claude --version 2> "$WORK/version.err")"; then
  echo "FAIL claude --version: the command failed ($(head -n 1 "$WORK/version.err" | cut -c1-120))" >&2
  exit 1
fi
VERSION="${VERSION%%$'\n'*}"

git_clean init -q "$PROJECT"
git_clean -C "$PROJECT" config user.name "Fixture Recorder"
git_clean -C "$PROJECT" config user.email "recorder@example.invalid"
printf '__TEXT__\n' > "$PROJECT/note.txt"
printf '__TEXT__ and again __TEXT__\n' > "$PROJECT/twice.txt"
printf 'first __TEXT__\nsecond __TEXT__\n' > "$PROJECT/multi.txt"
HOOK="$(mixed "$REPO/tests/skills-hooks/support/record-hook.mjs")"
OUT="$(mixed "$REC")"
mkdir -p "$PROJECT/.claude"
clean node -e '
  const [hook, out] = process.argv.slice(1);
  const entry = (event) => [{ matcher: "Write|Edit|MultiEdit", hooks: [{ type: "command", command: "node", args: [hook, "--out", out, "--event", event], timeout: 30 }] }];
  process.stdout.write(JSON.stringify({ hooks: { PreToolUse: entry("pre"), PostToolUse: entry("post") } }, null, 2) + "\n");
' "$HOOK" "$OUT" > "$PROJECT/.claude/settings.json"
git_clean -C "$PROJECT" add -A
git_clean -C "$PROJECT" commit -q -m "fixture project"

# The context of the normaliser is written first, so a run that fails later still leaves recordings that can be normalised.
# Arguments: file tool version project project-8.3 home1 home1-8.3 home2 home2-8.3, then the user and host names.
clean node -e '
  const [file, tool, version, project, projectShort, home1, home1Short, home2, home2Short, ...rawNames] = process.argv.slice(1);
  const list = (...items) => [...new Set(items.filter((item) => item !== ""))];
  const date = new Date().toISOString().slice(0, 10);
  require("node:fs").writeFileSync(file, JSON.stringify({
    tool, version, date, project, project_aliases: list(projectShort), homes: list(home1, home1Short, home2, home2Short), names: list(...rawNames),
  }, null, 2));
' "$REC/CONTEXT.json" claude "$VERSION" "$(mixed "$PROJECT")" "$(short "$PROJECT")" "$(mixed "$WORK/run/home")" "$(short "$WORK/run/home")" \
  "$(mixed "$HOME")" "$(short "$HOME")" "$(id -un 2> /dev/null || true)" "${USERNAME:-}" "${USER:-}" "$(hostname)" "${COMPUTERNAME:-}"

# case_result <case>: prints is_error and subtype of the case's result file, succeeds when the run did not report an error.
case_result() {
  clean node -e '
    const fs = require("node:fs");
    let result;
    try {
      const parsed = JSON.parse(fs.readFileSync(process.argv[1], "utf8"));
      result = Array.isArray(parsed) ? parsed.find((item) => item && item.type === "result") : parsed;
    } catch { /* reported below */ }
    if (!result || typeof result !== "object") { console.log("no readable result"); process.exit(1); }
    console.log(`is_error=${result.is_error} subtype=${result.subtype}`);
    process.exit(result.is_error === false ? 0 : 1);
  ' "$LOGS/$1.json"
}

# record <case> <hooks: yes|no> <prompt>: one run; an edit case ("yes") must leave a pre and a post recording.
record() {
  local case_name="$1" hooks="$2" prompt="$3" said
  printf '%s' "$case_name" > "$REC/CASE"
  echo "record-claude-hook-fixtures: case $case_name"
  local status=0
  (cd "$PROJECT" && run_isolated "$WORK/run" yes claude -p "$prompt" --setting-sources project --permission-mode acceptEdits \
    --allowedTools "Read,Write,Edit,MultiEdit" --disallowedTools Bash --max-budget-usd 0.50 --output-format json) \
    > "$LOGS/$case_name.json" 2> "$LOGS/$case_name.err" || status=$?
  if [ "$status" -ne 0 ]; then
    echo "FAIL case $case_name: claude exited with $status" >&2
    exit 1
  fi
  if ! said="$(case_result "$case_name")"; then
    echo "FAIL case $case_name: $said" >&2
    exit 1
  fi
  if [ "$hooks" = yes ]; then
    for event in pre post; do
      [ -f "$REC/$case_name-$event-1.json" ] || {
        echo "FAIL case $case_name: no $event recording; the project hook did not run (see $LOGS/$case_name.err)" >&2
        exit 1
      }
    done
  fi
}

record write yes "Create the file new.txt holding exactly the text __TEXT__ and nothing else. Do nothing else."
record edit yes "In note.txt, change the text __TEXT__ to __NEW__ with one edit. Do nothing else."
record replace_all yes "In twice.txt, replace every __TEXT__ with __NEW__ in one edit that replaces all occurrences. Do nothing else."
record multiedit yes "In multi.txt, change both lines' __TEXT__ to __NEW__ in one call of the MultiEdit tool if you have it, otherwise in one edit. Do nothing else."
record read no "Read note.txt and answer with its first word. Do not change any file."

if ls "$REC"/read-* > /dev/null 2>&1; then
  echo "FAIL case read: a read was recorded, so the matcher let a non-edit tool through" >&2
  exit 1
fi
clean node "$REPO/tests/skills-hooks/support/normalise-fixtures.mjs" "$REC" "$REPO/tests/skills-hooks/fixtures/claude"
echo "RECORDED with Claude Code $VERSION"
