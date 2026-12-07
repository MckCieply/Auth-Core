#!/usr/bin/env bash
# Records the hook payloads of the real Claude Code of this machine into tests/skills-hooks/fixtures/claude/ (spec 0014,
# "Recording"). Each case is one `claude -p` run in a fresh, isolated folder; the script costs a few cents per run. It refuses to
# run under CI. Read the diff of tests/skills-hooks/fixtures/claude/ before it is committed.
#   bash scripts/record-claude-hook-fixtures.sh [--login api-key|oauth]
set -euo pipefail

REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
. "$REPO/scripts/lib/isolation.sh"
refuse_ci record-claude-hook-fixtures "it spends money and runs an agent on this machine"
LOGIN_CHOICE=""
if [ "${1:-}" = --login ]; then LOGIN_CHOICE="${2:?--login needs api-key or oauth}"; shift 2; fi
[ $# -eq 0 ] || { echo "usage: bash scripts/record-claude-hook-fixtures.sh [--login api-key|oauth]" >&2; exit 2; }
pick_login record-claude-hook-fixtures "$LOGIN_CHOICE"
EXTRA_VARS=()

WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
NPM_CACHE="$WORK/npm-cache"
REC="$WORK/recordings"
PROJECT="$WORK/run/project"
mkdir -p "$REC" "$PROJECT"
VERSION="$(claude --version | head -n 1)"

git -C "$PROJECT" init -q
git -C "$PROJECT" config user.name "Fixture Recorder"
git -C "$PROJECT" config user.email "recorder@example.invalid"
printf '__TEXT__\n' > "$PROJECT/note.txt"
printf '__TEXT__ and again __TEXT__\n' > "$PROJECT/twice.txt"
printf 'first __TEXT__\nsecond __TEXT__\n' > "$PROJECT/multi.txt"
HOOK="$(mixed "$REPO/tests/skills-hooks/support/record-hook.mjs")"
OUT="$(mixed "$REC")"
mkdir -p "$PROJECT/.claude"
node -e '
  const [hook, out] = process.argv.slice(1);
  const entry = (event) => [{ matcher: "Write|Edit|MultiEdit", hooks: [{ type: "command", command: "node", args: [hook, "--out", out, "--event", event], timeout: 30 }] }];
  process.stdout.write(JSON.stringify({ hooks: { PreToolUse: entry("pre"), PostToolUse: entry("post") } }, null, 2) + "\n");
' "$HOOK" "$OUT" > "$PROJECT/.claude/settings.json"
git -C "$PROJECT" add -A
git -C "$PROJECT" commit -q -m "fixture project"

record() {
  local case_name="$1" prompt="$2"
  printf '%s' "$case_name" > "$REC/CASE"
  echo "record-claude-hook-fixtures: case $case_name"
  (cd "$PROJECT" && run_isolated "$WORK/run" yes claude -p "$prompt" --setting-sources project --permission-mode acceptEdits \
    --allowedTools "Read,Write,Edit,MultiEdit" --disallowedTools Bash --max-budget-usd 0.50 --output-format json) > "$WORK/$case_name.log" 2>&1 || {
    echo "FAIL case $case_name: $(tail -n 1 "$WORK/$case_name.log")" >&2
    exit 1
  }
}

record write "Create the file new.txt holding exactly the text __TEXT__ and nothing else. Do nothing else."
record edit "In note.txt, change the text __TEXT__ to __NEW__ with one edit. Do nothing else."
record replace_all "In twice.txt, replace every __TEXT__ with __NEW__ in one edit that replaces all occurrences. Do nothing else."
record multiedit "In multi.txt, change both lines' __TEXT__ to __NEW__ in one call of the MultiEdit tool if you have it, otherwise in one edit. Do nothing else."
record read "Read note.txt and answer with its first word. Do not change any file."

node -e '
  const [file, tool, version, project, home1, home2, user, host] = process.argv.slice(1);
  const date = new Date().toISOString().slice(0, 10);
  require("node:fs").writeFileSync(file, JSON.stringify({ tool, version, date, project, homes: [home1, home2], names: [user, host] }, null, 2));
' "$REC/CONTEXT.json" claude "$VERSION" "$(mixed "$PROJECT")" "$(mixed "$WORK/run/home")" "$(mixed "$HOME")" \
  "$(id -un 2>/dev/null || echo "${USERNAME:-user}")" "$(hostname)"

if ls "$REC"/read-* >/dev/null 2>&1; then
  echo "FAIL case read: a read was recorded, so the matcher let a non-edit tool through" >&2
  exit 1
fi
node "$REPO/tests/skills-hooks/support/normalise-fixtures.mjs" "$REC" "$REPO/tests/skills-hooks/fixtures/claude"
echo "RECORDED with Claude Code $VERSION"
