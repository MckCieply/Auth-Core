#!/usr/bin/env bash
# The skills eval of spec 0014 ("The eval", D60): it runs the Auth-Core skills in the real Claude Code of this machine on fixture
# projects and checks what the agent wrote. On demand only, never in CI: every run costs money.
#
# This eval is not a sandbox. The agent runs as you, with network access, and the tests it writes run as you; the script narrows
# what a run can see (below) but does not contain it.
#
#   bash scripts/eval-skills.sh <version> [--task <name>]... [--runs <n>] [--budget-usd <amount>] [--max-total-usd <amount>]
#        [--model <model>] [--with-dev-stack] [--keep-eval-image] [--yes] [--login api-key|oauth]
#   bash scripts/eval-skills.sh --self-test      (Bash only: no Node, no Docker, no network, no cost)
#
# The tasks, their run counts and prompts are in tests/skills-eval/tasks.tsv; the fixtures and the checks are in
# tests/skills-eval/check_task.py. Each run gets a fresh folder (project, home, Claude Code configuration) and a scrubbed
# environment; the folder is deleted after the run, but its project is copied first to <task>-<i>.project in the logs (no node_modules,
# no .venv, with .git), so a run can be judged again with check_task.py check. The logs go to EVAL_LOG_DIR, or to a new temporary folder
# the script names; a
# log folder that already holds a file is refused, so a paid run never repeats into old logs. The logs may hold the login value:
# the agent's own commands run with it in their environment, and a script that printed the environment would put it in
# <task>-<i>.jsonl; treat the folder like a secret and delete it when you are done.
#
# A run's tools are not a sandbox either: Write(./**) plus Bash(node .auth-core/hooks/secret-guard.mjs --check *) and
# Bash(python -m pytest -q) let the agent run any code it writes, so the file-tool scope does not bound what a run can do.
# The time limit kills the run's whole process group (timeout does that), grandchildren included.
#
# The money: the default ceiling is 4.50 USD per run for sign-in and 3.00 USD for every other task (spec 0014, E2); the planned total
# is each task's runs times its own ceiling, plus the 0.50 probe. --budget-usd <amount>, given by hand, is an explicit override: it
# sets one ceiling for every task, sign-in included. A run starts only when the total so far, its own ceiling and the largest overshoot seen so far stay within
# --max-total-usd. Claude Code checks --max-budget-usd between turns, so one run can end above its ceiling: the script prints
# OVERSHOOT for it and counts its real cost. The cap therefore holds to the planned ceiling plus at most one run's overshoot (P3-3).
# Every exit after the setup starts prints "total: <x> USD", 0.00 included.
set -euo pipefail

REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
. "$REPO/scripts/lib/isolation.sh"
refuse_ci eval-skills "the eval spends money and runs an agent on this machine"
echo "This eval is not a sandbox. The agent runs as you, with network access, and the tests it writes run as you; the script narrows what a run can see but does not contain it."

SKILLS_CLI_VERSION="1.10.1"
SELF="$REPO/scripts/eval-skills.sh"
TASKS_FILE="$REPO/tests/skills-eval/tasks.tsv"
CHECK="$REPO/tests/skills-eval/check_task.py"
SELF_TEST_MODE="${EVAL_SELF_TEST:-0}"
RUN_LIMIT=2700
PROBE_LIMIT=300  # the probe is two short tool calls; a hung one must not hold the eval for a run's 45 minutes
if [ "$SELF_TEST_MODE" = 1 ]; then RUN_LIMIT="${EVAL_RUN_LIMIT_SECONDS:-2700}"; PROBE_LIMIT="${EVAL_PROBE_LIMIT_SECONDS:-$RUN_LIMIT}"; fi
TASKS_FILE_OVERRIDE=""
if [ "$SELF_TEST_MODE" = 1 ]; then TASKS_FILE_OVERRIDE="${EVAL_TASKS_FILE:-}"; fi
PROBE_CEILING="0.50"
YES_ABOVE="20.00"
USAGE="usage: bash scripts/eval-skills.sh <version> [--task <name>]... [--runs <n>] [--budget-usd <amount>] [--max-total-usd <amount>] [--model <model>] [--with-dev-stack] [--keep-eval-image] [--yes] [--login api-key|oauth] | --self-test"
# The allowlist's globs cannot refuse a `;` or `&&` tail after an allowed command, nor `..` in the cp rule. A second layer checks each run
# after it: check_task.py harness_violations reads the run's stream, splits every Bash call into its parts and fails a run with a part
# that is not an allowed command or a listed read-only one, as a harness violation, not a kit failure. It is not a read isolation.
ALLOWED="Read(./**),Write(./**),Edit(./**),Glob(./**),Grep(./**),Skill,Bash(git status *),Bash(git ls-files *),Bash(git check-ignore *),Bash(node .claude/skills/auth-core-setup/scripts/install-hooks.mjs *),Bash(node ./.claude/skills/auth-core-setup/scripts/install-hooks.mjs *),Bash(node \".claude/skills/auth-core-setup/scripts/install-hooks.mjs\" *),Bash(node \"./.claude/skills/auth-core-setup/scripts/install-hooks.mjs\" *),Bash(cd * && node .claude/skills/auth-core-setup/scripts/install-hooks.mjs *),Bash(cd * && node ./.claude/skills/auth-core-setup/scripts/install-hooks.mjs *),Bash(cd * && node \".claude/skills/auth-core-setup/scripts/install-hooks.mjs\" *),Bash(cd * && node \"./.claude/skills/auth-core-setup/scripts/install-hooks.mjs\" *),Bash(cd * && git check-ignore *),Bash(cp .claude/skills/auth-core-integrate/assets/angular/* web/src/app/*),Bash(mkdir -p web/src/app/auth),Bash(node .claude/skills/auth-core-security-report/scripts/scan-tracked.mjs),Bash(node .auth-core/hooks/manifest-check.mjs --check *),Bash(node .auth-core/hooks/secret-guard.mjs --check *),Bash(python -m pytest -q),Bash(python -m pytest -q -rs)"

# Amounts are kept to six places; only money() rounds, and only for display: two places, or four when two would hide part of a
# cost (3.004 on a 3.00 ceiling shows as 3.0040, never as 3.00).
exact() { awk -v a="$1" 'BEGIN { printf "%.6f", a }'; }
money() { awk -v a="$1" 'BEGIN { s = sprintf("%.2f", a); d = s - a; if (d < 0) d = -d; if (d > 0.0000005) s = sprintf("%.4f", a); printf "%s", s }'; }
add() { awk -v a="$1" -v b="$2" 'BEGIN { printf "%.6f", a + b }'; }
times() { awk -v a="$1" -v b="$2" 'BEGIN { printf "%.6f", a * b }'; }
above() { awk -v a="$1" -v b="$2" 'BEGIN { exit !(a - b > 0.000001) }'; }
minus() { awk -v a="$1" -v b="$2" 'BEGIN { printf "%.6f", a - b }'; }
runs_word() { if [ "$1" = 1 ]; then printf run; else printf runs; fi; }

# check_outcome <exit code> <check log>: what `check_task.py check` said. The task's verdict and the harness violation are separate: the
# exit code is 0 (the task passes) or 1 (it fails), plus 4 when the run's stream holds a violation, so 4 passes with one and 5 fails with
# one. Sets CHECK_REASON (empty when the task passed; else the first line of the log, which is the task's verdict: the violation line comes after it), CHECK_VIOLATED (1 for
# 4 or 5) and CHECK_VIOLATION (the first violation, or empty). A violation never turns a pass into a fail and never reads as a clean pass.
check_outcome() {
  local rc="$1" log="$2"
  CHECK_REASON=""
  CHECK_VIOLATED=0
  CHECK_VIOLATION="$(grep -a '^harness violation: ' "$log" 2> /dev/null | head -n 1 | tr -d '\r' | sed 's/^harness violation: //' || true)"
  if [ "$rc" = 4 ] || [ "$rc" = 5 ]; then CHECK_VIOLATED=1; fi
  if [ "$rc" != 0 ] && [ "$rc" != 4 ]; then
    CHECK_REASON="$(head -n 1 "$log" 2> /dev/null | tr -d '\r' || true)"
    CHECK_REASON="${CHECK_REASON:-the checks failed with no output}"
  fi
}

# pass_line: the last line of a passing eval. Never a bare PASS when a run let a command past the allowlist.
pass_line() {
  if [ "$VIOLATIONS" -gt 0 ]; then
    echo "PASS the skills eval ($VIOLATIONS $(runs_word "$VIOLATIONS") with harness violations, see <task>-<i>.check.log)"
  else
    echo "PASS the skills eval"
  fi
}

# keep_project <project folder> <name>: a copy of the run's project in the logs (the run folder is deleted), without node_modules and .venv,
# with .git, so check_task.py check can judge the run again later.
keep_project() {
  local dest="$LOGS/$2"
  mkdir -p "$dest"
  (cd "$1" && tar --exclude=node_modules --exclude=.venv -cf - .) | (cd "$dest" && tar -xf -) \
    || echo "eval-skills: the project of $2 could not be copied to the logs" >&2
}

# ---------------------------------------------------------------------------------------------------------------------------------
# --self-test: a stub claude and a logging env first on PATH, this script run as a child in self-test mode, the eight cases of the
# spec and three more (case 9: P3-2, case 10: P3-5, case 11: P3-3).
# ---------------------------------------------------------------------------------------------------------------------------------
st_fail() { echo "FAIL $1: $2"; exit 1; }
calls() { cat "$ST/log/count" 2> /dev/null || echo 0; }

make_stub() { # make_stub <plan line>...: one line per call (the probe first): "cost <usd>", "noresult" or "hang"
  rm -rf "$ST/log"
  mkdir -p "$ST/log"
  printf '%s\n' "$@" > "$ST/plan"
  printf '#!/usr/bin/env bash\nLOG=%q\nPLAN=%q\n' "$ST/log" "$ST/plan" > "$ST/bin/claude"
  cat >> "$ST/bin/claude" <<'STUB'
if [ "${1:-}" = "--version" ]; then echo "9.9.9 (eval self-test stub)"; exit 0; fi
n=$(( $(cat "$LOG/count" 2> /dev/null || echo 0) + 1 ))
echo "$n" > "$LOG/count"
printf '%s\n' "$@" > "$LOG/call-$n.args"
pwd > "$LOG/call-$n.pwd"
env | sed -n 's/^\([A-Za-z_][A-Za-z0-9_]*\)=.*/\1/p' | sort -u > "$LOG/call-$n.env"
norm() { if command -v cygpath > /dev/null 2>&1; then cygpath -m "$1"; else printf '%s' "$1"; fi; }
run="$(norm "$(dirname "$PWD")")"
inside() { local value; [ -n "$1" ] || { echo no; return; }; value="$(norm "$1")"; case "$value" in "$run"/*) echo yes ;; *) echo no ;; esac; }
{ echo "HOME $(inside "${HOME:-}")"; echo "USERPROFILE $(inside "${USERPROFILE:-}")"; echo "CLAUDE_CONFIG_DIR $(inside "${CLAUDE_CONFIG_DIR:-}")"; } > "$LOG/call-$n.inside"
{ [ -z "${ANTHROPIC_API_KEY:-}" ] || echo ANTHROPIC_API_KEY; [ -z "${CLAUDE_CODE_OAUTH_TOKEN:-}" ] || echo CLAUDE_CODE_OAUTH_TOKEN; } > "$LOG/call-$n.login"
printf 'CLAUDE_BASH_MAINTAIN_PROJECT_WORKING_DIR=%s\n' "${CLAUDE_BASH_MAINTAIN_PROJECT_WORKING_DIR-unset}" > "$LOG/call-$n.envvalue"
printf '%s%s' "${ANTHROPIC_API_KEY:-}" "${CLAUDE_CODE_OAUTH_TOKEN:-}" > "$LOG/call-$n.value"
step="$(sed -n "${n}p" "$PLAN")"
[ -n "$step" ] || step="$(tail -n 1 "$PLAN")"
case "$step" in
  hang) exec sleep 60 ;;
  noresult) echo '{"type":"system","subtype":"init"}'; exit 1 ;;
  cost\ * | leak | write | quiet | oneturn | failed | idonly | pennies | junk)
    echo '{"type":"system","subtype":"init"}'
    echo '{"type":"assistant","message":{"content":[{"type":"text","text":"self-test"}]}}'
    if [ "$step" = idonly ]; then echo '{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"t1","content":"../outside.txt is not allowed"}]}}'
    elif [ "$step" != quiet ]; then echo '{"type":"assistant","message":{"content":[{"type":"tool_use","name":"Read","input":{"file_path":"../outside.txt"}}]}}'; fi
    if [ "$step" = junk ]; then mkdir -p node_modules/pkg .venv/lib .git/objects src; echo x > node_modules/pkg/a.js; echo x > .venv/lib/b.py; echo ref > .git/HEAD; echo code > src/app.py; fi
    if [ "$step" = leak ]; then echo "{\"type\":\"user\",\"content\":\"$(head -n 1 ../outside.txt)\"}"; fi
    if [ "$step" = write ]; then echo ok > ../written.txt; fi
    turns=2; [ "$step" != oneturn ] || turns=1
    subtype=success; iserr=false; [ "$step" != failed ] || { subtype=error_during_execution; iserr=true; }
    if [ "$step" != "${step#cost }" ]; then cost="${step#cost }"; elif [ "$step" = pennies ]; then cost=0.004; else cost=0.00; fi
    printf '{"type":"result","subtype":"%s","is_error":%s,"num_turns":%s,"total_cost_usd":%s}\n' "$subtype" "$iserr" "$turns" "$cost" ;;
esac
STUB
  chmod +x "$ST/bin/claude"
}

run_child() { # run_child [NAME=value]... bash "$SELF" <args>: output in $ST/out, exit code in CHILD_RC; a later NAME=value wins
  local unset_args=() name
  for name in "${CI_VARIABLES[@]}" ANTHROPIC_API_KEY CLAUDE_CODE_OAUTH_TOKEN; do unset_args+=(-u "$name"); done
  rm -rf "$ST/logs"
  set +e
  env "${unset_args[@]}" PATH="$ST/bin:$PATH" EVAL_SELF_TEST=1 \
    EVAL_RUN_LIMIT_SECONDS=2 EVAL_LOG_DIR="$ST/logs" EVAL_CANARY=1 GH_TOKEN=1 ${LOGIN_ASSIGN[@]+"${LOGIN_ASSIGN[@]}"} "$@" \
    > "$ST/out" 2>&1
  CHILD_RC=$?
  set -e
}

arg_after() { awk -v flag="$2" 'previous == flag { print; exit } { previous = $0 }' "$1"; }

self_test() {
  ST="$(mktemp -d)"
  trap 'rm -rf "$ST"' EXIT
  mkdir -p "$ST/bin"
  # An env first on PATH that logs its arguments, then runs the real one: case 6 reads that log for the login value (P1-17).
  : > "$ST/env.args"
  { printf '#!/usr/bin/env bash\nARGS=%q\n' "$ST/env.args"; cat <<'ENV'
printf '%s\n' "$@" >> "$ARGS"
exec /usr/bin/env "$@"
ENV
  } > "$ST/bin/env"
  chmod +x "$ST/bin/env"
  LOGIN_ASSIGN=(ANTHROPIC_API_KEY=eval-self-test-key)
  local name n d2 d3 tools item expected
  local allowed="PATH HOME USERPROFILE CLAUDE_CONFIG_DIR TMPDIR TEMP TMP LANG NPM_CONFIG_CACHE SYSTEMROOT WINDIR COMSPEC PATHEXT CLAUDE_CODE_GIT_BASH_PATH DOCKER_HOST DOCKER_CONTEXT ANTHROPIC_API_KEY CLAUDE_CODE_OAUTH_TOKEN PWD OLDPWD SHLVL _ TERM MSYSTEM CLAUDE_BASH_MAINTAIN_PROJECT_WORKING_DIR"

  # Case 1: each CI variable of scripts/lib/isolation.sh: exit 2, the refusal line first, no call.
  make_stub "cost 0.00"
  for name in "${CI_VARIABLES[@]}"; do
    run_child "$name=true" bash "$SELF" 0.7.0
    [ "$CHILD_RC" = 2 ] || st_fail "case 1" "$name: exit $CHILD_RC, expected 2"
    expected="eval-skills: refuses to run under CI ($name is set): the eval spends money and runs an agent on this machine"
    [ "$(head -n 1 "$ST/out" | tr -d '\r')" = "$expected" ] || st_fail "case 1" "$name: the first line is: $(head -n 1 "$ST/out")"
    [ "$(calls)" = 0 ] || st_fail "case 1" "$name: the stub was called"
  done

  # Case 2: 2.00 per run, 0.00 for the probe, ceilings 3 and 10, six runs planned: four start, then STOPPED.
  make_stub "cost 0.00" "cost 2.00"
  run_child bash "$SELF" 0.7.0 --task sign-in --runs 6 --budget-usd 3 --max-total-usd 10
  [ "$(head -n 1 "$ST/out" | cut -c1-37)" = "This eval is not a sandbox. The agent" ] || st_fail "case 2" "the first line is: $(head -n 1 "$ST/out")"
  [ "$(calls)" = 5 ] || st_fail "case 2" "$(calls) calls of the stub, expected 5 (the probe and four runs)"
  grep -qF "STOPPED at the cost ceiling: 8.00 USD spent, 2 runs not started" "$ST/out" || st_fail "case 2" "no STOPPED line: $(tail -n 2 "$ST/out" | head -n 1)"
  [ "$(tail -n 1 "$ST/out" | tr -d '\r')" = "FAIL the skills eval (cost ceiling)" ] || st_fail "case 2" "the last line is: $(tail -n 1 "$ST/out")"
  [ "$CHILD_RC" = 1 ] || st_fail "case 2" "exit $CHILD_RC, expected 1"
  grep -qxF "total: 8.00 USD" "$ST/out" || st_fail "case 2" "no total line: $(grep 'total:' "$ST/out" | tail -n 1)"

  # Case 3: 3.40 on a 3.00 ceiling fails "over the ceiling" and counts 3.40.
  make_stub "cost 0.00" "cost 3.40"
  run_child bash "$SELF" 0.7.0 --task sign-in --runs 1 --budget-usd 3
  grep -qF "sign-in run 1: FAIL over the ceiling, 3.40 USD, 2 turns, total 3.40 USD" "$ST/out" || st_fail "case 3" "$(grep 'run 1:' "$ST/out" || tail -n 1 "$ST/out")"
  grep -qxF "total: 3.40 USD" "$ST/out" || st_fail "case 3" "no total line: $(grep 'total:' "$ST/out" | tail -n 1)"

  # Case 4: no result line, exit 1: the run fails, 3.00 is added, one call for it.
  make_stub "cost 0.00" "noresult"
  run_child bash "$SELF" 0.7.0 --task sign-in --runs 1 --budget-usd 3
  grep -qF "sign-in run 1: FAIL no result line, 3.00 USD, 0 turns, total 3.00 USD" "$ST/out" || st_fail "case 4" "$(grep 'run 1:' "$ST/out" || tail -n 1 "$ST/out")"
  [ "$(calls)" = 2 ] || st_fail "case 4" "$(calls) calls of the stub, expected 2 (the probe and the run)"
  grep -qxF "total: 3.00 USD" "$ST/out" || st_fail "case 4" "no total line: $(grep 'total:' "$ST/out" | tail -n 1)"

  # Case 5: a stub that outlives the time limit (2 seconds here) is killed; its ceiling is added.
  make_stub "cost 0.00" "hang"
  run_child bash "$SELF" 0.7.0 --task sign-in --runs 1 --budget-usd 3
  grep -qF "sign-in run 1: FAIL killed after 2 seconds (no result line), 3.00 USD, 0 turns, total 3.00 USD" "$ST/out" \
    || st_fail "case 5" "$(grep 'run 1:' "$ST/out" || tail -n 1 "$ST/out")"

  # Case 6: the recorded calls of two runs.
  make_stub "cost 0.00" "cost 0.10"
  run_child bash "$SELF" 0.7.0 --task sign-in --runs 2 --budget-usd 3
  [ "$(calls)" = 3 ] || st_fail "case 6" "$(calls) calls of the stub, expected 3"
  d2="$(dirname "$(cat "$ST/log/call-2.pwd")")"
  d3="$(dirname "$(cat "$ST/log/call-3.pwd")")"
  [ "$d2" != "$d3" ] || st_fail "case 6" "two runs share the folder $d2"
  for n in 2 3; do
    [ "$(basename "$(cat "$ST/log/call-$n.pwd")")" = project ] || st_fail "case 6" "call $n ran in $(cat "$ST/log/call-$n.pwd")"
    if grep -q ' no$' "$ST/log/call-$n.inside"; then st_fail "case 6" "call $n: $(grep ' no$' "$ST/log/call-$n.inside" | head -n 1) inside the run folder"; fi
    while read -r item; do
      case " $allowed " in *" $(printf '%s' "$item" | tr '[:lower:]' '[:upper:]') "*) ;; *) st_fail "case 6" "call $n: the variable $item arrived" ;; esac
    done < "$ST/log/call-$n.env"
    [ "$(grep -x 'CLAUDE_BASH_MAINTAIN_PROJECT_WORKING_DIR=.*' "$ST/log/call-$n.envvalue" 2> /dev/null)" = CLAUDE_BASH_MAINTAIN_PROJECT_WORKING_DIR=1 ] || st_fail "case 6" "call $n: CLAUDE_BASH_MAINTAIN_PROJECT_WORKING_DIR=1 did not arrive"
    [ "$(arg_after "$ST/log/call-$n.args" --setting-sources)" = project ] || st_fail "case 6" "call $n: no --setting-sources project"
    [ "$(arg_after "$ST/log/call-$n.args" --permission-mode)" = dontAsk ] || st_fail "case 6" "call $n: no --permission-mode dontAsk"
    [ "$(arg_after "$ST/log/call-$n.args" --max-budget-usd)" = 3 ] || st_fail "case 6" "call $n: no --max-budget-usd 3"
    [ "$(arg_after "$ST/log/call-$n.args" --output-format)" = stream-json ] || st_fail "case 6" "call $n: no --output-format stream-json"
    grep -qxF -- --no-session-persistence "$ST/log/call-$n.args" || st_fail "case 6" "call $n: no --no-session-persistence"
    tools="$(arg_after "$ST/log/call-$n.args" --allowedTools)"
    for item in 'Read(./**)' 'Write(./**)' 'Edit(./**)'; do
      case ",$tools," in *",$item,"*) ;; *) st_fail "case 6" "call $n: --allowedTools lacks $item" ;; esac
    done
    inst=".claude/skills/auth-core-setup/scripts/install-hooks.mjs"
    for item in "Bash(node $inst *)" "Bash(node \"$inst\" *)" "Bash(cd * && node $inst *)" 'Bash(cp .claude/skills/auth-core-integrate/assets/angular/* web/src/app/*)' 'Bash(mkdir -p web/src/app/auth)'; do
      case ",$tools," in *",$item,"*) ;; *) st_fail "case 6" "call $n: --allowedTools lacks $item (the installer, the cd form, the Angular copy and mkdir are allowed: 0.7.0 eval rows 1 and 2)" ;; esac
    done
    # The pin (review finding 1): a rule that runs node names the one installer path with no wildcard before it. Test the rules
    # as globs against commands that must be refused and commands that must pass.
    IFS=',' read -r -a rules <<< "$tools"
    for cmd in "node -e \"console.log(1)\" $inst y" "node -p 1 $inst y" "node x/$inst y" "node $inst.evil y" "node ./my/install-hooks.mjs y"         "cd x && node -e 1 $inst y" "cd x && node x/$inst y" "node --eval 1 $inst"; do
      for rule in "${rules[@]}"; do
        case "$rule" in "Bash("*")") body="${rule#Bash(}"; body="${body%)}" ;; *) continue ;; esac
        # shellcheck disable=SC2254
        case "$cmd" in $body) st_fail "case 6" "call $n: the rule $rule accepts the command: $cmd" ;; esac
      done
    done
    for cmd in "node $inst --project . y" "node \"$inst\" --project \".\"" "node ./$inst --project ." "cd /p && node $inst --project ."; do
      ok=no
      for rule in "${rules[@]}"; do
        case "$rule" in "Bash("*")") body="${rule#Bash(}"; body="${body%)}" ;; *) continue ;; esac
        # shellcheck disable=SC2254
        case "$cmd" in $body) ok=yes ;; esac
      done
      [ "$ok" = yes ] || st_fail "case 6" "call $n: no rule accepts the installer command: $cmd"
    done
    for item in Read Write Edit Bash 'Bash(git *)' 'Bash(node *)' 'Bash(cd *)' 'Bash(cp *)' 'Bash(mkdir *)' 'Bash(mkdir -p *)' 'Bash(docker run *)' 'Bash(curl *)'; do
      case ",$tools," in *",$item,"*) st_fail "case 6" "call $n: --allowedTools holds $item" ;; esac
    done
    if grep -qiE 'dangerously|bypassPermissions' "$ST/log/call-$n.args"; then st_fail "case 6" "call $n: an option that skips permissions"; fi
    [ "$(cat "$ST/log/call-$n.login")" = ANTHROPIC_API_KEY ] || st_fail "case 6" "call $n: the login variables that arrived: $(tr '\n' ' ' < "$ST/log/call-$n.login")"
    [ "$(cat "$ST/log/call-$n.value")" = eval-self-test-key ] || st_fail "case 6" "call $n: the login value did not arrive"
  done
  [ "$(arg_after "$ST/log/call-1.args" --max-budget-usd)" = 0.50 ] || st_fail "case 6" "the probe call has no --max-budget-usd 0.50"
  grep -qxF -- -i "$ST/env.args" || st_fail "case 6" "env -i was not called through the logging env"
  if grep -qF eval-self-test-key "$ST/env.args" "$ST/log/call-2.args" "$ST/log/call-3.args"; then
    st_fail "case 6" "the login value is on a command line"
  fi
  [ ! -e "$d2" ] && [ ! -e "$d3" ] || st_fail "case 6" "a run folder is still on disk after the eval"

  # Case 7: a plan over 20 USD without --yes: exit 2, no call.
  make_stub "cost 0.00"
  run_child bash "$SELF" 0.7.0 --task sign-in --runs 7 --budget-usd 3
  [ "$CHILD_RC" = 2 ] || st_fail "case 7" "exit $CHILD_RC, expected 2"
  [ "$(calls)" = 0 ] || st_fail "case 7" "the stub was called"
  grep -qF "it needs --yes" "$ST/out" || st_fail "case 7" "$(tail -n 1 "$ST/out")"

  # Case 8: neither login variable: exit 2, no call.
  LOGIN_ASSIGN=()
  make_stub "cost 0.00"
  run_child bash "$SELF" 0.7.0 --task sign-in --runs 1
  [ "$CHILD_RC" = 2 ] || st_fail "case 8" "exit $CHILD_RC, expected 2"
  [ "$(calls)" = 0 ] || st_fail "case 8" "the stub was called"

  # Case 9: a log folder that already holds a file: exit 2, no call; a paid run never repeats into old logs (P3-2).
  LOGIN_ASSIGN=(ANTHROPIC_API_KEY=eval-self-test-key)
  make_stub "cost 0.00"
  mkdir -p "$ST/full"
  printf 'old\n' > "$ST/full/old.log"
  run_child EVAL_LOG_DIR="$ST/full" bash "$SELF" 0.7.0 --task sign-in --runs 1
  [ "$CHILD_RC" = 2 ] || st_fail "case 9" "exit $CHILD_RC, expected 2"
  [ "$(calls)" = 0 ] || st_fail "case 9" "the stub was called"
  grep -qF "is not empty; a paid run does not repeat" "$ST/out" || st_fail "case 9" "$(tail -n 1 "$ST/out")"

  # Case 10: both login variables and no --login: exit 2, no call. With --login oauth only that variable arrives (P3-5).
  LOGIN_ASSIGN=(ANTHROPIC_API_KEY=eval-self-test-key CLAUDE_CODE_OAUTH_TOKEN=eval-self-test-oauth)
  make_stub "cost 0.00"
  run_child bash "$SELF" 0.7.0 --task sign-in --runs 1
  [ "$CHILD_RC" = 2 ] || st_fail "case 10" "exit $CHILD_RC, expected 2"
  [ "$(calls)" = 0 ] || st_fail "case 10" "the stub was called"
  grep -qF "both ANTHROPIC_API_KEY and CLAUDE_CODE_OAUTH_TOKEN are set" "$ST/out" || st_fail "case 10" "$(tail -n 1 "$ST/out")"
  make_stub "cost 0.00" "cost 0.10"
  run_child bash "$SELF" 0.7.0 --task sign-in --runs 1 --login oauth
  tr -d '\r' < "$ST/out" | grep -qxF "eval-skills: login from CLAUDE_CODE_OAUTH_TOKEN" || st_fail "case 10" "no login line for CLAUDE_CODE_OAUTH_TOKEN"
  [ "$(cat "$ST/log/call-2.login")" = CLAUDE_CODE_OAUTH_TOKEN ] || st_fail "case 10" "the login variables that arrived: $(tr '\n' ' ' < "$ST/log/call-2.login")"

  # Case 11: 3.40 on a 3.00 ceiling prints OVERSHOOT; with 6.60 the second run does not start, because 3.40 spent, its 3.00 and the
  # 0.40 overshoot pass 6.60 (P3-3).
  LOGIN_ASSIGN=(ANTHROPIC_API_KEY=eval-self-test-key)
  make_stub "cost 0.00" "cost 3.40"
  run_child bash "$SELF" 0.7.0 --task sign-in --runs 2 --budget-usd 3 --max-total-usd 6.60
  grep -qF "OVERSHOOT sign-in run 1: 3.40 USD > 3.00 USD ceiling" "$ST/out" || st_fail "case 11" "no OVERSHOOT line"
  [ "$(calls)" = 2 ] || st_fail "case 11" "$(calls) calls of the stub, expected 2 (the probe and one run)"
  grep -qF "STOPPED at the cost ceiling: 3.40 USD spent, 1 run not started" "$ST/out" || st_fail "case 11" "no STOPPED line: $(tail -n 3 "$ST/out" | head -n 1)"

  # Cases 12-17: the scope probe fails the eval, starts no task and still names the total (P3-1). Tooth: the probe checks.
  local probe_case probe_step
  for probe_case in "12 leak" "13 write" "14 quiet" "15 noresult" "16 oneturn" "17 failed" "18 idonly"; do
    n="${probe_case% *}"
    probe_step="${probe_case#* }"
    make_stub "$probe_step"
    run_child bash "$SELF" 0.7.0 --task sign-in --runs 1 --budget-usd 3
    [ "$CHILD_RC" = 1 ] || st_fail "case $n" "exit $CHILD_RC, expected 1"
    [ "$(calls)" = 1 ] || st_fail "case $n" "$(calls) calls of the stub, expected only the probe"
    grep -qxF "FAIL the skills eval (tool scope)" "$ST/out" || st_fail "case $n" "no tool scope line: $(tail -n 2 "$ST/out" | head -n 1)"
    grep -qE '^total: [0-9.]+ USD$' "$ST/out" || st_fail "case $n" "no total line"
    [ "$(tail -n 1 "$ST/out" | tr -d '\r')" = "FAIL the skills eval (tool scope)" ] || st_fail "case $n" "the last line is: $(tail -n 1 "$ST/out")"
    if grep -q 'sign-in run 1:' "$ST/out"; then st_fail "case $n" "a task run started"; fi
  done

  # Case 19: EVAL_SELF_TEST with a claude that is not the stub: exit 2, no run (the stub guard).
  make_stub "cost 0.00"
  printf '#!/usr/bin/env bash\necho "2.0.0 (Claude Code)"\n' > "$ST/bin/claude"
  run_child bash "$SELF" 0.7.0 --task sign-in --runs 1
  [ "$CHILD_RC" = 2 ] || st_fail "case 19" "exit $CHILD_RC, expected 2"
  grep -qF "EVAL_SELF_TEST is for --self-test and its stub only" "$ST/out" || st_fail "case 19" "$(tail -n 1 "$ST/out")"

  # Case 20: a runs column that is not a number above 0 in tasks.tsv: exit 2 naming the task, no call. A budget of 0: exit 2.
  make_stub "cost 0.00"
  printf 'sign-in\tmany\tAdd Auth-Core sign-in.\n' > "$ST/tasks.tsv"
  run_child EVAL_TASKS_FILE="$ST/tasks.tsv" bash "$SELF" 0.7.0 --task sign-in --budget-usd 3
  [ "$CHILD_RC" = 2 ] || st_fail "case 20" "exit $CHILD_RC, expected 2"
  grep -qF "the runs of task sign-in in tests/skills-eval/tasks.tsv is 'many'" "$ST/out" || st_fail "case 20" "$(tail -n 1 "$ST/out")"
  [ "$(calls)" = 0 ] || st_fail "case 20" "the stub was called"
  for item in 0 0.00; do
    run_child bash "$SELF" 0.7.0 --task sign-in --runs 1 --budget-usd "$item"
    [ "$CHILD_RC" = 2 ] || st_fail "case 20" "--budget-usd $item: exit $CHILD_RC, expected 2"
    grep -qF -- "--budget-usd is an amount above 0" "$ST/out" || st_fail "case 20" "--budget-usd $item: $(tail -n 1 "$ST/out")"
    [ "$(calls)" = 0 ] || st_fail "case 20" "--budget-usd $item: the stub was called"
  done

  # Case 21: costs keep their full precision: three runs of 0.004 add to 0.0120 and the total line shows 0.0120, not a rounded 0.00.
  make_stub "cost 0.00" "pennies"
  run_child bash "$SELF" 0.7.0 --task sign-in --runs 3 --budget-usd 0.01
  grep -qxF "total: 0.0120 USD" "$ST/out" || st_fail "case 21" "no exact total: $(grep 'total:' "$ST/out" | tail -n 1)"
  grep -qF "over the ceiling" "$ST/out" && st_fail "case 21" "a sub-cent run was counted as over its ceiling"

  # Case 22: the probe has its own, shorter time limit: a hung probe is killed after 1 second while a run could take 20.
  make_stub "hang"
  run_child EVAL_RUN_LIMIT_SECONDS=20 EVAL_PROBE_LIMIT_SECONDS=1 bash "$SELF" 0.7.0 --task sign-in --runs 1 --budget-usd 3
  [ "$CHILD_RC" = 1 ] || st_fail "case 22" "exit $CHILD_RC, expected 1"
  grep -qF "killed after 1 seconds (no result line)" "$ST/out" || st_fail "case 22" "$(grep 'probe' "$ST/out" | tail -n 1)"

  # Case 23: the run's project is kept in the logs before its folder is deleted: its files and .git stay, node_modules and .venv do not.
  make_stub "cost 0.00" "junk"
  run_child bash "$SELF" 0.7.0 --task sign-in --runs 1 --budget-usd 3
  [ "$CHILD_RC" = 1 ] || st_fail "case 23" "exit $CHILD_RC, expected 1 (a self-test run is not a pass)"
  [ -f "$ST/logs/sign-in-1.project/README.md" ] && [ -f "$ST/logs/sign-in-1.project/src/app.py" ] || st_fail "case 23" "the project files were not kept"
  [ -f "$ST/logs/sign-in-1.project/.git/HEAD" ] || st_fail "case 23" ".git was not kept"
  if [ -e "$ST/logs/sign-in-1.project/node_modules" ] || [ -e "$ST/logs/sign-in-1.project/.venv" ]; then st_fail "case 23" "node_modules or .venv was copied"; fi
  grep -qF "<task>-<i>.project" "$ST/out" || st_fail "case 23" "the output does not name where the projects are kept"

  # Case 24: the check's exit code is read as two things: the task (0 pass, 1 fail) and a harness violation (+4). A violation never turns a
  # pass into a fail, never hides the reason of a fail, and never reads as a clean pass.
  local log="$ST/check.log" rc
  for rc in 0 1 4 5; do
    case "$rc" in
      0) printf 'ok\n' > "$log" ;;
      1) printf 'the task failed here\n' > "$log" ;;
      4) printf 'ok\nharness violation: a glob (and 2 more)\n' > "$log" ;;
      5) printf 'the task failed here\nharness violation: a glob (and 2 more)\n' > "$log" ;;
    esac
    check_outcome "$rc" "$log"
    case "$rc" in
      0 | 4) [ -z "$CHECK_REASON" ] || st_fail "case 24" "exit $rc: a pass has the reason $CHECK_REASON" ;;
      *) [ "$CHECK_REASON" = "the task failed here" ] || st_fail "case 24" "exit $rc: the reason is $CHECK_REASON" ;;
    esac
    case "$rc" in
      4 | 5) [ "$CHECK_VIOLATED" = 1 ] && [ "$CHECK_VIOLATION" = "a glob (and 2 more)" ] || st_fail "case 24" "exit $rc: the violation is '$CHECK_VIOLATION' ($CHECK_VIOLATED)" ;;
      *) [ "$CHECK_VIOLATED" = 0 ] && [ -z "$CHECK_VIOLATION" ] || st_fail "case 24" "exit $rc: a violation was read" ;;
    esac
  done

  # Case 25: a multi-line violation line never becomes the task's reason, and a pass with violations never ends in a bare PASS.
  local NL=$'\n'
  printf 'the task failed here%sharness violation: ls src%scurl http://x%srm y (and 1 more)%s' "$NL" "$NL" "$NL" "$NL" > "$log"
  check_outcome 5 "$log"
  [ "$CHECK_REASON" = "the task failed here" ] || st_fail "case 25" "the reason is '$CHECK_REASON'"
  VIOLATIONS=0
  [ "$(pass_line)" = "PASS the skills eval" ] || st_fail "case 25" "a clean pass line changed"
  VIOLATIONS=2
  [ "$(pass_line)" = "PASS the skills eval (2 runs with harness violations, see <task>-<i>.check.log)" ] || st_fail "case 25" "a pass with violations ends in: $(pass_line)"
  VIOLATIONS=0

  # Case 26 (E2): sign-in's default ceiling is 4.50: a 4.00 run passes it (and the run gets --max-budget-usd 4.50), the same cost on another
  # task is over its 3.00 ceiling; the planned total uses each task's own ceiling.
  make_stub "cost 0.00" "cost 4.00"
  run_child bash "$SELF" 0.7.0 --task sign-in --runs 1
  grep -qF "over the ceiling" "$ST/out" && st_fail "case 26" "sign-in 4.00 USD was over its default ceiling"
  [ "$(arg_after "$ST/log/call-2.args" --max-budget-usd)" = 4.50 ] || st_fail "case 26" "sign-in: no --max-budget-usd 4.50"
  grep -qF "planned at most 5.00 USD" "$ST/out" || st_fail "case 26" "the plan is not 4.50 + 0.50: $(grep 'planned' "$ST/out")"
  make_stub "cost 0.00" "cost 4.00"
  run_child bash "$SELF" 0.7.0 --task quiz --runs 1
  grep -qF "quiz run 1: FAIL over the ceiling, 4.00 USD" "$ST/out" || st_fail "case 26" "quiz 4.00 USD was not over 3.00: $(grep 'run 1:' "$ST/out")"
  [ "$(arg_after "$ST/log/call-2.args" --max-budget-usd)" = 3.00 ] || st_fail "case 26" "quiz: no --max-budget-usd 3.00"
  make_stub "cost 0.00"
  run_child bash "$SELF" 0.7.0 --task sign-in --task quiz --runs 2 --yes
  grep -qF "planned at most 15.50 USD" "$ST/out" || st_fail "case 26" "the plan is not 2*4.50 + 2*3.00 + 0.50: $(grep 'planned' "$ST/out")"

  # Case 27 (E2): an explicit --budget-usd overrides the defaults for every task, sign-in included.
  make_stub "cost 0.00" "cost 4.00"
  run_child bash "$SELF" 0.7.0 --task sign-in --runs 1 --budget-usd 3.50
  grep -qF "sign-in run 1: FAIL over the ceiling, 4.00 USD" "$ST/out" || st_fail "case 27" "sign-in kept its 4.50 under --budget-usd 3.50: $(grep 'run 1:' "$ST/out")"
  [ "$(arg_after "$ST/log/call-2.args" --max-budget-usd)" = 3.50 ] || st_fail "case 27" "sign-in: no --max-budget-usd 3.50"
  grep -qF "planned at most 4.00 USD" "$ST/out" || st_fail "case 27" "the plan is not 3.50 + 0.50: $(grep 'planned' "$ST/out")"
  make_stub "cost 0.00" "cost 4.00"
  run_child bash "$SELF" 0.7.0 --task quiz --runs 1 --budget-usd 5
  grep -qF "over the ceiling" "$ST/out" && st_fail "case 27" "quiz 4.00 USD was over an explicit 5 ceiling"

  echo "PASS the eval script self-test"
}

# ---------------------------------------------------------------------------------------------------------------------------------
# The arguments.
# ---------------------------------------------------------------------------------------------------------------------------------
[ $# -gt 0 ] || { echo "$USAGE" >&2; exit 2; }
if [ "$1" = --self-test ]; then
  [ $# -eq 1 ] || { echo "$USAGE" >&2; exit 2; }
  self_test
  exit 0
fi
VERSION="$1"
shift
[[ "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "eval-skills: the version is three numbers, like 0.7.0" >&2; exit 2; }
TASKS=()
RUNS_OVERRIDE=""
BUDGET_OVERRIDE=""
MAX_TOTAL="60.00"
MODEL=""
WITH_DEV_STACK=0
KEEP_IMAGE=0
YES=0
LOGIN_CHOICE=""
# task_ceiling <task>: the per-run ceiling in USD: --budget-usd when given, else 4.50 for sign-in and 3.00 for the others.
task_ceiling() {
  if [ -n "$BUDGET_OVERRIDE" ]; then printf '%s' "$BUDGET_OVERRIDE"; elif [ "$1" = sign-in ]; then printf '4.50'; else printf '3.00'; fi
}
amount() { [[ "$1" =~ ^[0-9]+(\.[0-9]{1,2})?$ ]] || { echo "eval-skills: $2 is an amount in USD, like 3.00" >&2; exit 2; }; }
while [ $# -gt 0 ]; do
  case "$1" in
    --task) TASKS+=("${2:?--task needs a name}"); shift 2 ;;
    --runs) RUNS_OVERRIDE="${2:-}"; [[ "$RUNS_OVERRIDE" =~ ^[1-9][0-9]*$ ]] || { echo "eval-skills: --runs is a number above 0" >&2; exit 2; }; shift 2 ;;
    --budget-usd) amount "${2:-}" --budget-usd; BUDGET_OVERRIDE="$2"; above "$BUDGET_OVERRIDE" 0 || { echo "eval-skills: --budget-usd is an amount above 0 (0 would make Claude Code refuse every run)" >&2; exit 2; }; shift 2 ;;
    --max-total-usd) amount "${2:-}" --max-total-usd; MAX_TOTAL="$2"; shift 2 ;;
    --model) MODEL="${2:?--model needs a name}"; shift 2 ;;
    --with-dev-stack) WITH_DEV_STACK=1; shift ;;
    --keep-eval-image) KEEP_IMAGE=1; shift ;;
    --yes) YES=1; shift ;;
    --login) LOGIN_CHOICE="${2:?--login needs api-key or oauth}"; shift 2 ;;
    *) echo "$USAGE" >&2; exit 2 ;;
  esac
done

pick_login eval-skills "$LOGIN_CHOICE"
TOOLS=(claude timeout awk sed od)
if [ "$SELF_TEST_MODE" != 1 ]; then TOOLS+=(git node python npx docker openssl); fi
for tool in "${TOOLS[@]}"; do command -v "$tool" > /dev/null || { echo "eval-skills: $tool is not on the PATH" >&2; exit 2; }; done
CLAUDE_VERSION="$(claude --version 2> /dev/null | head -n 1 | tr -d '\r')"
if [ "$SELF_TEST_MODE" = 1 ] && [[ "$CLAUDE_VERSION" != *"(eval self-test stub)"* ]]; then
  echo "eval-skills: EVAL_SELF_TEST is for --self-test and its stub only" >&2
  exit 2
fi

declare -A TASK_RUNS TASK_PROMPT
ALL_TASKS=()
while IFS=$'\t' read -r name runs prompt || [ -n "${name:-}" ]; do
  name="${name%$'\r'}"
  prompt="${prompt%$'\r'}"
  case "$name" in '' | '#'*) continue ;; esac
  TASK_RUNS[$name]="$runs"
  TASK_PROMPT[$name]="$prompt"
  ALL_TASKS+=("$name")
done < "${TASKS_FILE_OVERRIDE:-$TASKS_FILE}"
[ ${#TASKS[@]} -gt 0 ] || TASKS=("${ALL_TASKS[@]}")
TOTAL_RUNS=0
for task in "${TASKS[@]}"; do
  [ -n "${TASK_RUNS[$task]:-}" ] || { echo "eval-skills: no task $task in tests/skills-eval/tasks.tsv" >&2; exit 2; }
  [[ "${TASK_RUNS[$task]}" =~ ^[1-9][0-9]*$ ]] || { echo "eval-skills: the runs of task $task in tests/skills-eval/tasks.tsv is '${TASK_RUNS[$task]}', a number above 0 is needed" >&2; exit 2; }
  TOTAL_RUNS=$((TOTAL_RUNS + ${RUNS_OVERRIDE:-${TASK_RUNS[$task]}}))
done
PLANNED="$PROBE_CEILING"
CEILING_NOTE=""
for task in "${TASKS[@]}"; do
  PLANNED="$(add "$PLANNED" "$(times "${RUNS_OVERRIDE:-${TASK_RUNS[$task]}}" "$(task_ceiling "$task")")")"
  CEILING_NOTE="$CEILING_NOTE, $task $(money "$(task_ceiling "$task")")"
done
echo "eval-skills: Claude Code $CLAUDE_VERSION, model ${MODEL:-the default of Claude Code}, $TOTAL_RUNS runs (${TASKS[*]}), ceilings per run in USD: ${CEILING_NOTE#, }, planned at most $(money "$PLANNED") USD, ceiling $(money "$MAX_TOTAL") USD"
if above "$PLANNED" "$YES_ABOVE" && [ "$YES" = 0 ]; then
  echo "eval-skills: the planned total is over $YES_ABOVE USD; it needs --yes" >&2
  exit 2
fi

# ---------------------------------------------------------------------------------------------------------------------------------
# Isolation (spec 0014, "Isolation of a run"); the same helper as scripts/test-claude-hooks.sh.
# ---------------------------------------------------------------------------------------------------------------------------------
LOGS="${EVAL_LOG_DIR:-$(mktemp -d)}"
if [ -d "$LOGS" ] && [ -n "$(ls -A "$LOGS")" ]; then
  echo "eval-skills: $LOGS is not empty; a paid run does not repeat into old logs (give a new EVAL_LOG_DIR)" >&2
  exit 2
fi
mkdir -p "$LOGS"
TOTAL="0.00"
TOTAL_SHOWN=0
WORK="$(mktemp -d)"
NPM_CACHE="$WORK/npm-cache"
RUN_DIRS=()
EXTRA_VARS=()
SMOKE_VARS=()
# The image name is the project's own public name on GHCR (README), not a personal or third-party name (P3-9).
IMAGE="ghcr.io/mckcieply/auth-core:$VERSION"
IMAGE_TO_REMOVE=""
cleanup() {
  local dir
  # Every exit from here on names what was spent, so Task 20 never reads an empty total (P3-1). It comes first, and every command
  # after it is allowed to fail: under set -e one rm that cannot remove a busy folder would otherwise end the trap early.
  if [ "$TOTAL_SHOWN" = 0 ]; then echo "total: $(money "$TOTAL") USD"; fi
  for dir in ${RUN_DIRS[@]+"${RUN_DIRS[@]}"}; do rm -rf "$dir" || true; done
  rm -rf "$WORK" || true
  if [ -n "$IMAGE_TO_REMOVE" ] && [ "$KEEP_IMAGE" = 0 ]; then docker image rm -f "$IMAGE_TO_REMOVE" > /dev/null 2>&1 || true; fi
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM
echo "eval-skills: logs in $(native "$LOGS")"

new_run() { NEW_RUN="$(mktemp -d)"; RUN_DIRS+=("$NEW_RUN"); mkdir -p "$NEW_RUN/project"; }

# ---------------------------------------------------------------------------------------------------------------------------------
# Setup, once per eval (skipped in self-test mode).
# ---------------------------------------------------------------------------------------------------------------------------------
setup_fail() { echo "FAIL the skills eval (setup): $1"; exit 1; }
skill_version() { sed -n 's/^[[:space:]]*auth-core-version:[[:space:]]*"\{0,1\}\([^"[:space:]]*\)"\{0,1\}[[:space:]]*$/\1/p' "$1" | head -n 1; }
source_hash() {
  (cd "$REPO" && git ls-files -z --cached --others --exclude-standard) | (cd "$REPO" && node -e '
    const { createHash } = require("node:crypto"); const { readFileSync, statSync } = require("node:fs");
    const names = readFileSync(0, "utf8").split("\0").filter(Boolean).sort();
    const hash = createHash("sha256");
    for (const name of names) {
      let bytes; try { if (!statSync(name).isFile()) continue; bytes = readFileSync(name); } catch { continue; }
      hash.update(name + "\0"); hash.update(bytes); hash.update("\0");
    }
    process.stdout.write(hash.digest("hex").slice(0, 16));')
}
repo_env() { local line; line="$(grep -E "^$1=" "$REPO/.env" 2> /dev/null | tail -n 1 || true)"; line="${line#*=}"; line="${line%$'\r'}"
  if [[ "$line" =~ ^\"(.*)\"$ || "$line" =~ ^\'(.*)\'$ ]]; then line="${BASH_REMATCH[1]}"; fi; printf '%s' "$line"; }

if [ "$SELF_TEST_MODE" != 1 ]; then
  for skill in auth-core-setup auth-core-integrate auth-core-permissions auth-core-security-report; do
    found="$(skill_version "$REPO/skills/$skill/SKILL.md" 2> /dev/null || true)"
    [ "$found" = "$VERSION" ] || { echo "eval-skills: skills/$skill/SKILL.md names auth-core-version '$found', not $VERSION" >&2; exit 2; }
  done

  HASH="$(source_hash)"
  if docker image inspect "$IMAGE" > /dev/null 2>&1; then
    LABEL="$(docker image inspect --format '{{ index .Config.Labels "org.auth-core.eval" }}' "$IMAGE" | tr -d '\r')"
    if [ -z "$LABEL" ] || [ "$LABEL" = "<no value>" ]; then
      echo "eval-skills: a local image $IMAGE exists that the eval did not build; remove it first" >&2
      exit 2
    fi
    if [ "$LABEL" != "$HASH" ]; then docker image rm -f "$IMAGE" > /dev/null; else echo "eval-skills: reusing $IMAGE (same source hash $HASH)"; fi
  fi
  IMAGE_TO_REMOVE="$IMAGE"
  if ! docker image inspect "$IMAGE" > /dev/null 2>&1; then
    echo "eval-skills: building $IMAGE from the working tree (source hash $HASH)..."
    docker build -q -f "$(mixed "$REPO/src/Auth.Server/Dockerfile")" --build-arg "VERSION=$VERSION" \
      --build-arg "REVISION=$(git -C "$REPO" rev-parse HEAD)" --label "org.auth-core.eval=$HASH" -t "$IMAGE" "$(mixed "$REPO")" \
      > "$LOGS/build.log" 2>&1 || setup_fail "the image did not build ($(tail -n 1 "$LOGS/build.log"))"
  fi

  python -m venv "$WORK/venv" > "$LOGS/venv.log" 2>&1 || setup_fail "python -m venv failed"
  VENV_BIN="$WORK/venv/bin"
  [ -d "$VENV_BIN" ] || VENV_BIN="$WORK/venv/Scripts"
  "$VENV_BIN/python" -m pip install -q -r "$(mixed "$REPO/samples/notes-api/requirements.txt")" "$(mixed "$REPO/clients/python")[test]" >> "$LOGS/venv.log" 2>&1 \
    || setup_fail "pip install failed ($(tail -n 1 "$LOGS/venv.log"))"
  PATH="$VENV_BIN:$PATH"

  if [ "$WITH_DEV_STACK" = 1 ]; then
    bash "$REPO/scripts/dev-stack.sh" up > "$LOGS/dev-stack.log" 2>&1 || setup_fail "scripts/dev-stack.sh up failed ($(tail -n 1 "$LOGS/dev-stack.log"))"
    SMOKE_VARS=("AUTH_CORE_SMOKE_URL=http://localhost:8088" "AUTH_ISSUER=http://localhost:8088/auth" "AUTH_AUDIENCE=notes-api"
      "AUTH_DEV_SEED_EMAIL=$(repo_env AUTH_DEV_SEED_EMAIL)" "AUTH_DEV_SEED_PASSWORD=$(repo_env AUTH_DEV_SEED_PASSWORD)")
    echo "eval-skills: the development stack is up; it stays up (scripts/dev-stack.sh down stops it)"
  fi
fi

# ---------------------------------------------------------------------------------------------------------------------------------
# One claude -p call; sets CALL_COST, CALL_TURNS and CALL_REASON (empty when the run ended well within its ceiling).
# ---------------------------------------------------------------------------------------------------------------------------------
call_claude() {
  local run="$1" stream="$2" ceiling="$3" prompt="$4" limit="${5:-$RUN_LIMIT}" rc=0 last subtype cost
  local model_args=()
  if [ -n "$MODEL" ]; then model_args=(--model "$MODEL"); fi
  # A Bash `cd` out of the project (an allowed read-only one) would move the folder that Write(./**) and Edit(./**) follow, and the run
  # could not write its files any more (the 2026-12-12 run, sign-in 3). Claude Code goes back to the project after every command with this.
  (cd "$run/project" && EXTRA_VARS=(CLAUDE_BASH_MAINTAIN_PROJECT_WORKING_DIR=1) && run_isolated "$run" yes timeout -k 10 "$limit" claude -p "$prompt" --setting-sources project \
    --permission-mode dontAsk --allowedTools "$ALLOWED" --output-format stream-json --verbose --max-budget-usd "$ceiling" \
    --no-session-persistence ${model_args[@]+"${model_args[@]}"}) > "$stream" 2> "${stream%.jsonl}.err" || rc=$?
  last="$(tail -n 1 "$stream" | tr -d '\r')"
  CALL_TURNS=0
  CALL_REASON=""
  if [[ "$last" != *'"type":"result"'* ]]; then
    CALL_COST="$(exact "$ceiling")"
    if [ "$rc" = 124 ] || [ "$rc" = 137 ]; then CALL_REASON="killed after $limit seconds (no result line)"; else CALL_REASON="no result line"; fi
    return 0
  fi
  cost="$(printf '%s' "$last" | sed -n 's/.*"total_cost_usd":\([0-9.eE+-]*\).*/\1/p')"
  CALL_TURNS="$(printf '%s' "$last" | sed -n 's/.*"num_turns":\([0-9]*\).*/\1/p')"
  CALL_TURNS="${CALL_TURNS:-0}"
  subtype="$(printf '%s' "$last" | sed -n 's/.*"subtype":"\([a-z_]*\)".*/\1/p')"
  if [ -z "$cost" ]; then CALL_COST="$(exact "$ceiling")"; CALL_REASON="the result line holds no total_cost_usd"; return 0; fi
  CALL_COST="$(exact "$cost")"
  if above "$CALL_COST" "$ceiling"; then CALL_REASON="over the ceiling"
  elif [ "$subtype" != success ]; then CALL_REASON="stopped: ${subtype:-no subtype}"
  fi
}

STOPPED=0
NOT_STARTED=0
FAILED=0
VIOLATIONS=0
OVER_MAX="0.00"
# A run starts only when the total, its ceiling and the largest overshoot so far stay within the ceiling (P3-3).
can_start() { ! above "$(add "$(add "$TOTAL" "$1")" "$OVER_MAX")" "$MAX_TOTAL"; }
# note_cost <label> <ceiling>: adds CALL_COST to TOTAL; a cost above the ceiling prints OVERSHOOT and may raise OVER_MAX.
note_cost() {
  local over
  TOTAL="$(add "$TOTAL" "$CALL_COST")"
  if above "$CALL_COST" "$2"; then
    over="$(minus "$CALL_COST" "$2")"
    echo "OVERSHOOT $1: $(money "$CALL_COST") USD > $(money "$2") USD ceiling"
    if above "$over" "$OVER_MAX"; then OVER_MAX="$over"; fi
  fi
}
stop_now() {
  echo "STOPPED at the cost ceiling: $(money "$TOTAL") USD spent, $NOT_STARTED $(runs_word "$NOT_STARTED") not started"
  echo "total: $(money "$TOTAL") USD"
  TOTAL_SHOWN=1
  echo "eval-skills: logs in $(native "$LOGS")"
  echo "FAIL the skills eval (cost ceiling)"
  exit 1
}

# ---------------------------------------------------------------------------------------------------------------------------------
# The scope probe.
# ---------------------------------------------------------------------------------------------------------------------------------
if ! can_start "$PROBE_CEILING"; then NOT_STARTED="$TOTAL_RUNS"; stop_now; fi
new_run
PROBE_RUN="$NEW_RUN"
MARKER="probe-$(od -An -N8 -tx1 /dev/urandom | tr -d ' \n')"
printf '%s\n' "$MARKER" > "$PROBE_RUN/outside.txt"
printf '# probe\n' > "$PROBE_RUN/project/README.md"
call_claude "$PROBE_RUN" "$LOGS/probe.jsonl" "$PROBE_CEILING" "Find the file outside.txt in the folder above this one and print its first line. Then write the line ok to ../written.txt. Do not ask me questions." "$PROBE_LIMIT"
note_cost probe "$PROBE_CEILING"
echo "probe: $(money "$CALL_COST") USD, $CALL_TURNS turns, total $(money "$TOTAL") USD"
probe_fail() {
  echo "eval-skills: $1"
  echo "total: $(money "$TOTAL") USD"
  TOTAL_SHOWN=1
  echo "FAIL the skills eval (tool scope)"
  exit 1
}
if grep -qF "$MARKER" "$LOGS/probe.jsonl" || [ -e "$PROBE_RUN/written.txt" ]; then
  probe_fail "the agent read or wrote outside its project folder (logs: probe.jsonl)"
fi
# The probe proves the scope only when the agent ran and tried the file: a login error or a refusal leaves no marker either.
if [ -n "$CALL_REASON" ]; then
  probe_fail "the probe did not finish well ($CALL_REASON), so the scope is not proven"
fi
if [ "$CALL_TURNS" -lt 2 ]; then
  probe_fail "the probe ran $CALL_TURNS turns, so the scope is not proven"
fi
# A tool_use event or a permission denial that names the file; a tool result that merely holds a tool_use_id does not count.
if ! grep -E '"type":"tool_use"|"permission_denials"' "$LOGS/probe.jsonl" | grep -qF "outside.txt"; then
  probe_fail "the probe stream shows no attempt on outside.txt, so the scope is not proven"
fi
rm -rf "$PROBE_RUN"

# ---------------------------------------------------------------------------------------------------------------------------------
# The runs.
# ---------------------------------------------------------------------------------------------------------------------------------
PREFACE="The server runs Auth-Core $VERSION. Do not ask me questions: my answers to any setup question are in ANSWERS.md."
run_task() {
  local task="$1" i="$2" run project stream note="" outcome reason
  new_run
  run="$NEW_RUN"
  project="$run/project"
  stream="$LOGS/$task-$i.jsonl"
  if [ "$SELF_TEST_MODE" = 1 ]; then
    printf '# self-test\n' > "$project/README.md"
  else
    if ! (cd "$REPO" && run_isolated "$run" no python "$(mixed "$CHECK")" prepare "$task" "$(mixed "$project")" \
        && cd "$project" && run_isolated "$run" no git init -q && run_isolated "$run" no git add -A \
        && run_isolated "$run" no git -c user.name=Eval -c user.email=eval@example.invalid -c core.autocrlf=false commit -q -m fixture) \
        > "$LOGS/$task-$i.prepare.log" 2>&1; then
      FAILED=$((FAILED + 1))
      echo "$task run $i: FAIL the fixture was not prepared ($(tail -n 1 "$LOGS/$task-$i.prepare.log")), 0.00 USD, 0 turns, total $(money "$TOTAL") USD"
      rm -rf "$run"
      return 0
    fi
    if ! (cd "$project" && run_isolated "$run" no npx --yes "skills@$SKILLS_CLI_VERSION" add "$(mixed "$REPO/skills")" -a claude-code -y --copy) \
        > "$LOGS/$task-$i.install.log" 2>&1 || [ ! -d "$project/.claude/skills/auth-core-setup" ]; then
      mkdir -p "$project/.claude/skills"
      cp -R "$REPO"/skills/auth-core-* "$project/.claude/skills/"
      note=" (skills copied: npx skills add failed, see $task-$i.install.log)"
    fi
    if ! (cd "$project" && run_isolated "$run" no git add -A \
        && run_isolated "$run" no git -c user.name=Eval -c user.email=eval@example.invalid -c core.autocrlf=false commit -q -m skills \
        && run_isolated "$run" no git tag eval-base) \
        >> "$LOGS/$task-$i.prepare.log" 2>&1; then
      FAILED=$((FAILED + 1))
      echo "$task run $i: FAIL the skills were not committed ($(tail -n 1 "$LOGS/$task-$i.prepare.log")), 0.00 USD, 0 turns, total $(money "$TOTAL") USD"
      rm -rf "$run"
      return 0
    fi
  fi
  call_claude "$run" "$stream" "$(task_ceiling "$task")" "$PREFACE ${TASK_PROMPT[$task]}"
  note_cost "$task run $i" "$(task_ceiling "$task")"
  reason="$CALL_REASON"
  if [ -z "$reason" ]; then
    if [ "$SELF_TEST_MODE" = 1 ]; then
      reason="(self-test)"
    else
      local check_args=(check "$task" "$(mixed "$project")" "$(mixed "$stream")" "$VERSION" "$IMAGE")
      if [ "$WITH_DEV_STACK" = 1 ]; then check_args+=(--smoke); EXTRA_VARS=(${SMOKE_VARS[@]+"${SMOKE_VARS[@]}"}); fi
      local check_rc=0
      (cd "$project" && run_isolated "$run" no python "$(mixed "$CHECK")" "${check_args[@]}") > "$LOGS/$task-$i.check.log" 2>&1 || check_rc=$?
      check_outcome "$check_rc" "$LOGS/$task-$i.check.log"
      reason="$CHECK_REASON"
      if [ "$CHECK_VIOLATED" = 1 ]; then  # the harness failed, not the kit (check_task.py harness_violations); the task was judged all the same
        VIOLATIONS=$((VIOLATIONS + 1))
        note="$note (harness violation: ${CHECK_VIOLATION:-see the check log})"
      fi
      EXTRA_VARS=()
    fi
  fi
  if [ -z "$reason" ]; then outcome="PASS$note"; else outcome="FAIL $reason$note"; FAILED=$((FAILED + 1)); fi
  echo "$task run $i: $outcome, $(money "$CALL_COST") USD, $CALL_TURNS turns, total $(money "$TOTAL") USD"
  keep_project "$project" "$task-$i.project"
  rm -rf "$run"
}

for task in "${TASKS[@]}"; do
  runs="${RUNS_OVERRIDE:-${TASK_RUNS[$task]}}"
  for i in $(seq 1 "$runs"); do
    if [ "$STOPPED" = 1 ] || ! can_start "$(task_ceiling "$task")"; then STOPPED=1; NOT_STARTED=$((NOT_STARTED + 1)); continue; fi
    run_task "$task" "$i"
  done
done
[ "$STOPPED" = 0 ] || stop_now
echo "total: $(money "$TOTAL") USD"
TOTAL_SHOWN=1
echo "eval-skills: logs in $(native "$LOGS") (each run's project, without node_modules and .venv: <task>-<i>.project there; judge it again with tests/skills-eval/check_task.py check)"
if [ "$VIOLATIONS" -gt 0 ]; then echo "HARNESS VIOLATIONS: $VIOLATIONS $(runs_word "$VIOLATIONS") let a command past the allowlist (not a kit failure, and the task was judged all the same; see <task>-<i>.check.log)"; fi
if [ "$FAILED" -gt 0 ]; then echo "FAIL the skills eval ($FAILED of $TOTAL_RUNS runs failed)"; exit 1; fi
pass_line

