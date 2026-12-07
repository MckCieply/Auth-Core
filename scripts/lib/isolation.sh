# The isolation helpers of spec 0014 ("Isolation of a run"), sourced by scripts/record-claude-hook-fixtures.sh,
# scripts/test-claude-hooks.sh and scripts/eval-skills.sh. Bash only: the eval's self-test sources it with no Node, no Docker and
# no network. Before run_isolated the caller sets NPM_CACHE and LOGIN_NAME (pick_login), and may set EXTRA_VARS (NAME=value items).

# The variables that CI services set. A script that spends money refuses when any of them is non-empty (P3-4). Most services also
# set CI, but not all: Jenkins sets JENKINS_URL and BUILD_NUMBER only.
CI_VARIABLES=(CI GITHUB_ACTIONS GITLAB_CI JENKINS_URL BUILD_NUMBER TF_BUILD CIRCLECI BUILDKITE TEAMCITY_VERSION TRAVIS CODEBUILD_BUILD_ID BITBUCKET_BUILD_NUMBER DRONE APPVEYOR SEMAPHORE BUILD_ID)

# refuse_ci <script name> <why>: exit 2, before anything else, when a CI variable is set.
refuse_ci() {
  local name
  for name in "${CI_VARIABLES[@]}"; do
    if [ -n "${!name:-}" ]; then
      echo "$1: refuses to run under CI ($name is set): $2" >&2
      exit 2
    fi
  done
}

# pick_login <script name> <choice: api-key, oauth or empty>: sets LOGIN_NAME to the variable that carries the login and prints its
# name, never its value. With both variables set and no choice it refuses: a stray metered ANTHROPIC_API_KEY would otherwise be
# billed without a word (P3-5).
pick_login() {
  local script="$1" choice="$2"
  case "$choice" in
    api-key) LOGIN_NAME=ANTHROPIC_API_KEY ;;
    oauth) LOGIN_NAME=CLAUDE_CODE_OAUTH_TOKEN ;;
    '')
      if [ -n "${ANTHROPIC_API_KEY:-}" ] && [ -n "${CLAUDE_CODE_OAUTH_TOKEN:-}" ]; then
        echo "$script: both ANTHROPIC_API_KEY and CLAUDE_CODE_OAUTH_TOKEN are set; choose one with --login api-key or --login oauth" >&2
        exit 2
      elif [ -n "${ANTHROPIC_API_KEY:-}" ]; then LOGIN_NAME=ANTHROPIC_API_KEY
      else LOGIN_NAME=CLAUDE_CODE_OAUTH_TOKEN
      fi ;;
    *) echo "$script: --login is api-key or oauth" >&2; exit 2 ;;
  esac
  if [ -z "${!LOGIN_NAME:-}" ]; then
    if [ -n "$choice" ]; then
      echo "$script: --login $choice needs $LOGIN_NAME, and it is not set" >&2
    else
      echo "$script: set ANTHROPIC_API_KEY or CLAUDE_CODE_OAUTH_TOKEN (made once with claude setup-token)" >&2
    fi
    exit 2
  fi
  echo "$script: login from $LOGIN_NAME"
}

native() { if command -v cygpath > /dev/null 2>&1; then cygpath -w "$1"; else printf '%s' "$1"; fi; }
mixed() { if command -v cygpath > /dev/null 2>&1; then cygpath -m "$1"; else printf '%s' "$1"; fi; }
# The value of an environment variable whatever the case of its name (Windows names are not case-sensitive).
env_value() { env | sed -n "s/^$1=//Ip" | head -n 1; }

# run_isolated <run folder> <login: yes|no> <command...>: env -i with only the variables of spec 0014, "Isolation of a run", and
# EXTRA_VARS. The login value is never on a command line, where another process of the same user could read it (P1-17, P2-13):
# it reaches a small bash on file descriptor 3, and that bash exports it under its name and then becomes the command.
run_isolated() {
  local dir="$1" login="$2" name value
  shift 2
  mkdir -p "$dir/home" "$dir/config" "$dir/tmp" || return 1
  local vars=("PATH=$PATH" "HOME=$dir/home" "USERPROFILE=$(native "$dir/home")" "CLAUDE_CONFIG_DIR=$(native "$dir/config")"
    "TMPDIR=$dir/tmp" "TEMP=$(native "$dir/tmp")" "TMP=$(native "$dir/tmp")" "LANG=${LANG:-C.UTF-8}"
    "npm_config_cache=$NPM_CACHE")
  for name in SYSTEMROOT WINDIR COMSPEC PATHEXT CLAUDE_CODE_GIT_BASH_PATH DOCKER_HOST DOCKER_CONTEXT; do
    value="$(env_value "$name")"
    if [ -n "$value" ]; then vars+=("$name=$value"); fi
  done
  if [ "$login" = yes ]; then
    env -i "${vars[@]}" ${EXTRA_VARS[@]+"${EXTRA_VARS[@]}"} \
      bash -c 'IFS= read -r -d "" value <&3 || true; exec 3<&-; [ -n "$value" ] || { echo "run_isolated: the login value did not arrive" >&2; exit 1; }; export "$0=$value"; exec "$@"' "$LOGIN_NAME" "$@" \
      3< <(printf '%s' "${!LOGIN_NAME}")
  else
    env -i "${vars[@]}" ${EXTRA_VARS[@]+"${EXTRA_VARS[@]}"} "$@"
  fi
}
