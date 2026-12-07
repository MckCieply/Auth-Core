#!/usr/bin/env bash
# One command for a development stack (spec 0022, C1): PostgreSQL, Auth-Core, the mail catcher, the notes sample's backend and
# frontend behind Caddy, and the fake OpenID provider, with seeded accounts and an API key.
#
#   scripts/dev-stack.sh [up]     prepares, starts and seeds the stack, then prints the URLs, the accounts and the key
#   scripts/dev-stack.sh accounts prints them again; starts nothing
#   scripts/dev-stack.sh down     stops the stack; the volumes stay
#   scripts/dev-stack.sh reset    removes the stack with its volumes, and the key file
#
# Compose project: COMPOSE_PROJECT_NAME, else auth-core-dev. The name must be auth-core-dev or auth-core-dev-<suffix>; anything else
# is refused before any Docker call, for every command ("auth-core" is the plain development stack of deploy/docker-compose.yml, and
# a name of another project would make down and reset remove that project's containers and volumes). Every stack of a clone binds
# the ports 8080, 8088, 8443, 8025 and 8099, so up stops when another one
# holds them. .env is read line by line and never sourced. The script prints development passwords and a key: never run it against
# a .env that holds real secrets, and never reuse a development volume or .env for anything else (docs/integration/dev-stack.md).
# Test hooks: DEV_STACK_ENV_FILE (default .env) and DEV_STACK_KEY_FILE (default .secrets/dev-api-key); scripts/e2e-dev-stack.sh sets them.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
command="${1:-up}"
export COMPOSE_PROJECT_NAME="${COMPOSE_PROJECT_NAME:-auth-core-dev}"
env_file="${DEV_STACK_ENV_FILE:-$root/.env}"
key_file="${DEV_STACK_KEY_FILE:-$root/.secrets/dev-api-key}"
PORTS=(8080 8088 8443 8025 8099)
ORG=Development   # the seed's default company name (Auth:DevSeed:OrgName); deploy/docker-compose.yml does not change it

die() { echo "dev-stack: $*" >&2; exit 1; }

[[ "$COMPOSE_PROJECT_NAME" =~ ^auth-core-dev(-[a-z0-9][a-z0-9_-]*)?$ ]] \
  || die "COMPOSE_PROJECT_NAME=$COMPOSE_PROJECT_NAME is refused: the name must be auth-core-dev or auth-core-dev-<suffix> (unset the variable for the default); other names belong to other stacks or projects"

compose() {
  docker compose -f "$root/deploy/docker-compose.yml" -f "$root/samples/notes-api/compose.yml" -f "$root/samples/notes-web/compose.yml" \
    -f "$root/tests/Auth.FakeOidc/compose.yml" --env-file "$env_file" "$@"
}

env_get() { # env_get KEY: the value of KEY in the env file without executing it; strips a CR and one pair of quotes
  local line
  line="$(grep -E "^$1=" "$env_file" | tail -n1 || true)"
  line="${line#*=}"
  line="${line%$'\r'}"
  if [[ "$line" =~ ^\"(.*)\"$ || "$line" =~ ^\'(.*)\'$ ]]; then line="${BASH_REMATCH[1]}"; fi
  printf '%s' "$line"
}

cli() { # cli <args>: the operator CLI in a one-off container (--rm: no stopped container keeps its output; -T: no terminal codes)
  local out
  out="$(compose run --rm -T --no-deps auth admin "$@")" || die "admin $1 failed (its message is above)"
  printf '%s\n' "${out//$'\r'/}"
}

held_by_other() { # held_by_other <port>: 0 when a program or a container of another project holds 127.0.0.1:<port>
  local projects rc=0
  projects="$(docker ps --filter "publish=$1" --format '{{.Label "com.docker.compose.project"}}' | tr -d '\r' | sort -u)"
  if [[ -n "$projects" ]]; then
    [[ "$projects" != "$COMPOSE_PROJECT_NAME" ]]
    return
  fi
  # 5 seconds: a refused connection takes about 2 on Windows, and a shorter limit would make every free port look held
  curl -s -o /dev/null --max-time 5 "http://127.0.0.1:$1/" || rc=$?
  [[ "$rc" != "7" ]]   # 7: connection refused, nobody listens
}

wait_ok() { # wait_ok <url> <seconds>: until the URL answers 200
  local deadline=$((SECONDS + $2))
  while (( SECONDS < deadline )); do
    [[ "$(curl -s -o /dev/null --max-time 3 -w '%{http_code}' "$1" || true)" == "200" ]] && return 0
    sleep 1
  done
  [[ "$(curl -s -o /dev/null --max-time 3 -w '%{http_code}' "$1" || true)" == "200" ]]
}

use_example_env_if_missing() { # down and reset only name the project: without .env, Compose reads .env.example for the variables it requires
  if [[ ! -f "$env_file" ]]; then
    echo "dev-stack: $env_file is missing: using .env.example to address project $COMPOSE_PROJECT_NAME (the same project only)" >&2
    env_file="$root/.env.example"
  fi
}

check_env() { # step 1
  if [[ ! -f "$env_file" ]]; then
    cp "$root/.env.example" "$env_file"
    echo "dev-stack: $env_file was missing: copied .env.example to it"
  fi
  local missing=() name
  for name in AUTH_DEV_SEED_EMAIL AUTH_DEV_SEED_PASSWORD AUTH_DEV_SEED_MEMBER_EMAIL AUTH_DEV_SEED_MEMBER_PASSWORD; do
    [[ -n "$(env_get "$name")" ]] || missing+=("$name")
  done
  if (( ${#missing[@]} )); then
    echo "dev-stack: $env_file lacks lines the seed needs. Add these lines from .env.example, then run again:" >&2
    for name in "${missing[@]}"; do grep -E "^$name=" "$root/.env.example" | tr -d '\r' >&2; done
    exit 1
  fi
}

key_line() { # key_line <org-id> <kid>: the list-keys line of the key, or nothing
  cli list-keys --org "$1" | awk -F'\t' -v id="$2" '$1 == id'
}

ensure_key() { # step 5: reuse an active key of the key file, or make one; prints its list-keys line
  local org="$1" key="" kid="" line="" out
  if [[ -f "$key_file" ]]; then
    key="$(tr -d '\r\n' < "$key_file")"
    if [[ "$key" =~ ^authcore_([a-z0-9]{16})_[A-Za-z0-9]{43}$ ]]; then
      kid="${BASH_REMATCH[1]}"
      line="$(key_line "$org" "$kid")"
      [[ "$(cut -f5 <<< "$line")" == "active" ]] && { printf '%s\n' "$line"; return; }
    fi
  fi
  out="$(cli create-key --org "$org" --label dev-stack --permissions notes:read,notes:write --days 90)"
  key="$(sed -n 's/^key //p' <<< "$out")"
  [[ "$key" =~ ^authcore_([a-z0-9]{16})_[A-Za-z0-9]{43}$ ]] || die "admin create-key printed no key line"
  kid="${BASH_REMATCH[1]}"
  mkdir -p "$(dirname "$key_file")"
  (umask 077 && printf '%s' "$key" > "$key_file")
  chmod 600 "$key_file" 2> /dev/null || true
  key_line "$org" "$kid"
}

print_block() { # print_block [<list-keys line>]
  local line="${1:-}" second unverified key expiry
  second="$(env_get AUTH_DEV_SEED_SECOND_ORG_NAME)"
  unverified="$(env_get AUTH_DEV_SEED_UNVERIFIED_EMAIL)"
  key=""; if [[ -f "$key_file" ]]; then key="$(tr -d '\r\n' < "$key_file")"; fi
  echo
  echo "Development values from .env; never use them elsewhere."
  echo "  App          http://localhost:8088/"
  echo "  Auth-Core    http://localhost:8088/auth   (OpenAPI http://localhost:8088/auth/openapi/v1.json)"
  echo "  Mail         http://localhost:8025/"
  echo "  admin        $(env_get AUTH_DEV_SEED_EMAIL) / $(env_get AUTH_DEV_SEED_PASSWORD)   admin of \"$ORG\"${second:+, member of \"$second\"}"
  # the notes manifest's plain role (spec 0022, C2): the first default role without "*" and members:manage
  echo "  member       $(env_get AUTH_DEV_SEED_MEMBER_EMAIL) / $(env_get AUTH_DEV_SEED_MEMBER_PASSWORD)   role \"user\" in \"$ORG\""
  if [[ -n "$unverified" ]]; then
    echo "  unverified   $unverified / $(env_get AUTH_DEV_SEED_UNVERIFIED_PASSWORD)   cannot sign in until the address is confirmed"
  fi
  if [[ -n "$key" && -n "$line" ]]; then
    expiry="$(cut -f4 <<< "$line")"
    echo "  API key      $key   $(cut -f3 <<< "$line") in \"$ORG\", expires ${expiry%%T*}"
  elif [[ -n "$key" ]]; then
    echo "  API key      $key   (the stack is not running: its permissions and expiry are unknown)"
  else
    echo "  API key      none yet: run scripts/dev-stack.sh up"
  fi
}

org_id() { # step 4
  local id
  id="$(cli list-orgs | awk -F'\t' -v name="$ORG" '$2 == name { print $1 }')"
  [[ -n "$id" ]] || die "admin list-orgs shows no company named $ORG (a volume of an earlier stack? run scripts/dev-stack.sh reset)"
  printf '%s' "$id"
}

case "$command" in
  up)
    check_env
    taken=0
    for port in "${PORTS[@]}"; do   # every held port is named, not only the first
      if held_by_other "$port"; then echo "dev-stack: another stack or program holds port $port: stop it first" >&2; taken=1; fi
    done
    (( taken == 0 )) || exit 1
    if [[ ! -f "$root/.secrets/signing.crt" ]]; then
      MSYS2_ARG_CONV_EXCL='/CN=' bash "$root/scripts/dev-keys.sh"   # the variable keeps Git Bash from rewriting openssl's /CN=
    fi
    compose up -d --build
    wait_ok http://localhost:8088/auth/health 120 \
      || die "http://localhost:8088/auth/health did not answer 200 within 120 seconds; read the log: docker compose -p $COMPOSE_PROJECT_NAME logs auth"
    wait_ok http://localhost:8088/api/health 60 \
      || die "http://localhost:8088/api/health did not answer 200 within 60 seconds; read the log: docker compose -p $COMPOSE_PROJECT_NAME logs notes-api"
    id="$(org_id)"
    line="$(ensure_key "$id")"
    print_block "$line"
    ;;
  accounts)
    [[ -f "$env_file" ]] || die "$env_file is missing: run scripts/dev-stack.sh up"
    line=""
    if [[ -n "$(compose ps --status running -q auth 2> /dev/null)" && -f "$key_file" ]]; then
      key="$(tr -d '\r\n' < "$key_file")"
      if [[ "$key" =~ ^authcore_([a-z0-9]{16})_ ]]; then line="$(key_line "$(org_id)" "${BASH_REMATCH[1]}")"; fi
    fi
    print_block "$line"
    ;;
  down)
    use_example_env_if_missing
    compose down
    ;;
  reset)
    use_example_env_if_missing
    compose down -v
    rm -f "$key_file"
    ;;
  *)
    echo "usage: scripts/dev-stack.sh [up|accounts|down|reset]" >&2
    exit 2
    ;;
esac
