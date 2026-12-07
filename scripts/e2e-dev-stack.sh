#!/usr/bin/env bash
# End-to-end check of spec 0022, part C: scripts/dev-stack.sh (criteria 14, 15, 22). It runs dev-stack.sh as the Compose project
# auth-core-dev-e2e with its own key file, so the developer's own stack and .secrets/dev-api-key are not touched. Steps:
#   1. Refusals before any Docker call: COMPOSE_PROJECT_NAME=auth-core and COMPOSE_PROJECT_NAME=other-project; a .env without the member lines. A .env with CRLF line ends
#      passes the .env step. (A docker stand-in on PATH records any call.)
#   2. Port 8088 held by a listener of this script (outside Compose): up stops naming the port and starts no container.
#   3. up: exit 0 and the block; the admin and the member sign in; the member's token holds notes:read and notes:write and not
#      members:manage; the admin's holds members:manage too; the unverified user gets 403 email_not_verified with docs_url; the
#      admin's GET /auth/orgs lists both companies; the printed key reads the notes (200).
#   4. A second up prints the same block (the key is reused). reset, then up: a new key that works.
#   5. The built image with only ASPNETCORE_ENVIRONMENT=Production and Auth__DevSeed__Enabled=true exits non-zero within 30 seconds
#      naming the key.
# Needs: Docker with Compose, curl, Python 3, a repo-root .env with the lines of .env.example (AUTH_DEV_SEED_MEMBER_* included), the
# dev keys in .secrets/ (scripts/dev-keys.sh), and the ports 8080, 8088, 8443, 8025 and 8099 free. Removes its project with down -v at
# the end. Prints "PASS <step>" per step; never prints a password, a token or the key.
set -euo pipefail

# E2E_STEPS selects steps, for a host where some ports are taken by another program (default: all). Steps 3 and 4 need all five
# ports; step 2 needs 8088 free before its own listener starts; steps 1 and 5 bind no host port.
STEPS=" ${E2E_STEPS:-1 2 3 4 5} "
want() { [[ "$STEPS" == *" $1 "* ]]; }

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
export COMPOSE_PROJECT_NAME=auth-core-dev-e2e
BASE_URL=http://localhost:8088
PORTS=(8080 8088 8443 8025 8099)
DOCS_BASE="https://mckcieply.github.io/Auth-Core/developers/errors/#"
err_body() { printf '{"error":"%s","docs_url":"%s%s"}' "$1" "$DOCS_BASE" "$1"; }

tmp="$(mktemp -d)"
export DEV_STACK_KEY_FILE="$tmp/dev-api-key"
LISTENER=""
compose=(docker compose -f "$root/deploy/docker-compose.yml" -f "$root/samples/notes-api/compose.yml" -f "$root/samples/notes-web/compose.yml"
  -f "$root/tests/Auth.FakeOidc/compose.yml" --env-file "$root/.env")
cleanup() {
  if [[ -n "$LISTENER" ]]; then kill "$LISTENER" 2> /dev/null || true; fi
  docker rm -f auth-core-dev-e2e-refusal > /dev/null 2>&1 || true
  "${compose[@]}" down -v > /dev/null 2>&1 || echo "WARNING: down -v of $COMPOSE_PROJECT_NAME failed; run it by hand" >&2
  rm -rf "$tmp"
}
trap cleanup EXIT

fail() { echo "FAIL $*" >&2; exit 1; }
pass() { echo "PASS $*"; }
BS_R="$(printf '\r')"
py=python3; "$py" -c '' 2> /dev/null || py=python

held() { # held <port>: 0 when something accepts a connection on 127.0.0.1:<port>
  local rc=0
  # 5 seconds: a refused connection takes about 2 on Windows, and a shorter limit would make every free port look held
  curl -s -o /dev/null --max-time 5 "http://127.0.0.1:$1/" || rc=$?
  [[ "$rc" != "7" ]]
}

[[ -f "$root/.env" ]] || fail "missing $root/.env (copy .env.example)"
if want 3 || want 4; then
  for port in "${PORTS[@]}"; do held "$port" && fail "port $port is held: stop the other stack first"; done
elif want 2; then
  held 8088 && fail "port 8088 is held: stop the other stack first"
fi
# down -v of this script's own project only (COMPOSE_PROJECT_NAME above); nothing of another project is named
"${compose[@]}" down -v > /dev/null 2>&1 || true

if want 1; then
# --- Step 1: refusals before any Docker call ----------------------------------------------------------------------------
mkdir -p "$tmp/bin"
cat > "$tmp/bin/docker" << 'EOF'
#!/usr/bin/env bash
echo "$*" >> "$DOCKER_CALLS"
exit 1
EOF
chmod +x "$tmp/bin/docker"
export DOCKER_CALLS="$tmp/docker-calls"

rc=0; COMPOSE_PROJECT_NAME=auth-core PATH="$tmp/bin:$PATH" bash "$root/scripts/dev-stack.sh" up > "$tmp/out" 2>&1 || rc=$?
[[ "$rc" != "0" ]] || fail "step 1: COMPOSE_PROJECT_NAME=auth-core was not refused"
grep -q "COMPOSE_PROJECT_NAME=auth-core" "$tmp/out" || fail "step 1: the refusal does not name the project"
[[ ! -e "$DOCKER_CALLS" ]] || fail "step 1: docker was called before the project name was refused"
rc=0; COMPOSE_PROJECT_NAME=other-project PATH="$tmp/bin:$PATH" bash "$root/scripts/dev-stack.sh" reset > "$tmp/out" 2>&1 || rc=$?
[[ "$rc" != "0" ]] || fail "step 1: COMPOSE_PROJECT_NAME=other-project was not refused"
grep -q "COMPOSE_PROJECT_NAME=other-project" "$tmp/out" || fail "step 1: the refusal of an unrelated name does not name it"
[[ ! -e "$DOCKER_CALLS" ]] || fail "step 1: docker was called before the unrelated project name was refused"

grep -v -E '^AUTH_DEV_SEED_MEMBER_(EMAIL|PASSWORD)=' "$root/.env" > "$tmp/no-member.env"
rc=0; DEV_STACK_ENV_FILE="$tmp/no-member.env" PATH="$tmp/bin:$PATH" bash "$root/scripts/dev-stack.sh" up > "$tmp/out" 2>&1 || rc=$?
[[ "$rc" != "0" ]] || fail "step 1: a .env without the member lines was not refused"
grep -qx "AUTH_DEV_SEED_MEMBER_EMAIL=member@example.com" "$tmp/out" || fail "step 1: the refusal does not print the member lines to add"
[[ ! -e "$DOCKER_CALLS" ]] || fail "step 1: docker was called before the .env was checked"

"$py" -c 'import sys; d=open(sys.argv[1],"rb").read().replace(b"\r\n",b"\n"); open(sys.argv[2],"wb").write(d.replace(b"\n",b"\r\n"))' \
  "$root/.env" "$tmp/crlf.env"
rc=0; DEV_STACK_ENV_FILE="$tmp/crlf.env" PATH="$tmp/bin:$PATH" bash "$root/scripts/dev-stack.sh" up > "$tmp/out" 2>&1 || rc=$?
grep -q "lacks" "$tmp/out" && fail "step 1: a .env with CRLF line ends lost its member lines"
[[ -e "$DOCKER_CALLS" ]] || fail "step 1: a .env with CRLF line ends did not reach the port check"
rm -f "$DOCKER_CALLS"

# A CRLF .env: accounts prints the values of .env.example without a CR (no Docker needed: the stand-in fails, so no stack is seen)
rc=0; DEV_STACK_ENV_FILE="$tmp/crlf.env" PATH="$tmp/bin:$PATH" bash "$root/scripts/dev-stack.sh" accounts > "$tmp/accounts" 2>&1 || rc=$?
[[ "$rc" == "0" ]] || fail "step 1: accounts failed on a .env with CRLF line ends"
if grep -q "$BS_R" "$tmp/accounts"; then fail "step 1: accounts printed a CR from a .env with CRLF line ends"; fi
ex() { local l; l="$(grep -E "^$1=" "$root/.env.example" | tail -n1)"; printf '%s' "${l#*=}" | tr -d '\r'; }
grep -q "^  admin        $(ex AUTH_DEV_SEED_EMAIL) / $(ex AUTH_DEV_SEED_PASSWORD)   " "$tmp/accounts" || fail "step 1: accounts shows another admin than .env.example"
grep -qx "  member       $(ex AUTH_DEV_SEED_MEMBER_EMAIL) / $(ex AUTH_DEV_SEED_MEMBER_PASSWORD)   role \"user\" in \"Development\"" "$tmp/accounts" || fail "step 1: accounts shows another member than .env.example"
rm -f "$DOCKER_CALLS"
pass "step 1: auth-core refused and a .env without the member lines refused, both before any docker call; a CRLF .env passes the .env step"
fi

if want 2; then
# --- Step 2: a held port ------------------------------------------------------------------------------------------------
"$py" -m http.server 8088 --bind 127.0.0.1 > /dev/null 2>&1 &
LISTENER=$!
for _ in $(seq 1 20); do held 8088 && break; sleep 0.5; done
held 8088 || fail "step 2: the listener on 8088 did not start"
rc=0; bash "$root/scripts/dev-stack.sh" up > "$tmp/out" 2>&1 || rc=$?
[[ "$rc" != "0" ]] || fail "step 2: up started while port 8088 was held"
grep -q "another stack or program holds port 8088: stop it first" "$tmp/out" || fail "step 2: the refusal does not name port 8088"
[[ -z "$(docker ps -aq --filter "label=com.docker.compose.project=$COMPOSE_PROJECT_NAME")" ]] || fail "step 2: a container was started"
kill "$LISTENER"; wait "$LISTENER" 2> /dev/null || true; LISTENER=""
pass "step 2: port 8088 held by another program: up stops naming it and starts nothing"
fi

if want 3; then
# --- Step 3: up, the accounts and the key -------------------------------------------------------------------------------
env_get() { local line; line="$(grep -E "^$1=" "$root/.env" | tail -n1 || true)"; line="${line#*=}"; line="${line%$'\r'}"
  if [[ "$line" =~ ^\"(.*)\"$ || "$line" =~ ^\'(.*)\'$ ]]; then line="${BASH_REMATCH[1]}"; fi; printf '%s' "$line"; }
bash "$root/scripts/dev-stack.sh" up > "$tmp/up1" 2> "$tmp/up1.err" || { tail -n 20 "$tmp/up1.err" >&2; fail "step 3: up failed"; }
grep -qx "Development values from .env; never use them elsewhere." "$tmp/up1" || fail "step 3: no warning line above the block"
KEY="$(cat "$DEV_STACK_KEY_FILE")"
[[ "$KEY" =~ ^authcore_[a-z0-9]{16}_[A-Za-z0-9]{43}$ ]] || fail "step 3: the key file does not hold one key"
grep -q "API key      $KEY   notes:read,notes:write in \"Development\", expires " "$tmp/up1" || fail "step 3: the block does not show the key"

login() { # login <name> <email-var> <password-var>: POST /auth/login; HTTP_CODE, BODY
  E2E_EMAIL="$(env_get "$2")" E2E_PASSWORD="$(env_get "$3")" "$py" -c \
    'import json,os; print(json.dumps({"email": os.environ["E2E_EMAIL"], "password": os.environ["E2E_PASSWORD"]}))' > "$tmp/$1.json"
  HTTP_CODE="$(curl -sS --max-time 20 -o "$tmp/$1.body" -w '%{http_code}' -X POST "$BASE_URL/auth/login" \
    -H 'Content-Type: application/json' --data-binary "@$tmp/$1.json")"
  BODY="$(tr -d '\r' < "$tmp/$1.body")"
}
permissions() { # permissions <body-file>: the access token's permissions claim, one per line
  "$py" -c 'import base64,json,sys; t=json.load(open(sys.argv[1]))["access_token"].split(".")[1]; print("\n".join(json.loads(base64.urlsafe_b64decode(t + "=" * (-len(t) % 4)))["permissions"]))' "$1" | tr -d '\r'
}
login admin AUTH_DEV_SEED_EMAIL AUTH_DEV_SEED_PASSWORD
[[ "$HTTP_CODE" == "200" ]] || fail "step 3: the admin's login: HTTP $HTTP_CODE"
ADMIN_TOKEN="$("$py" -c 'import json,sys; print(json.load(open(sys.argv[1]))["access_token"])' "$tmp/admin.body" | tr -d '\r')"
permissions "$tmp/admin.body" > "$tmp/admin.perms"
for p in members:manage notes:read notes:write; do grep -qx "$p" "$tmp/admin.perms" || fail "step 3: the admin's token lacks $p"; done
login member AUTH_DEV_SEED_MEMBER_EMAIL AUTH_DEV_SEED_MEMBER_PASSWORD
[[ "$HTTP_CODE" == "200" ]] || fail "step 3: the member's login: HTTP $HTTP_CODE"
permissions "$tmp/member.body" > "$tmp/member.perms"
grep -qx notes:read "$tmp/member.perms" && grep -qx notes:write "$tmp/member.perms" || fail "step 3: the member's token lacks a notes permission"
grep -qx members:manage "$tmp/member.perms" && fail "step 3: the member's token holds members:manage"
login unverified AUTH_DEV_SEED_UNVERIFIED_EMAIL AUTH_DEV_SEED_UNVERIFIED_PASSWORD
[[ "$HTTP_CODE" == "403" && "$BODY" == "$(err_body email_not_verified)" ]] || fail "step 3: the unverified user: HTTP $HTTP_CODE, unexpected body"
printf 'Authorization: Bearer %s\n' "$ADMIN_TOKEN" > "$tmp/admin.auth"
curl -sS --max-time 20 -o "$tmp/orgs" -H "@$tmp/admin.auth" "$BASE_URL/auth/orgs"
SECOND="$(env_get AUTH_DEV_SEED_SECOND_ORG_NAME)"; SECOND="${SECOND:-Beta}"
[[ "$("$py" -c 'import json,sys; print(sorted(o["name"] for o in json.load(open(sys.argv[1]))["orgs"]))' "$tmp/orgs" | tr -d '\r')" \
  == "$("$py" -c 'import sys; print(sorted(["Development", sys.argv[1]]))' "$SECOND" | tr -d '\r')" ]] || fail "step 3: GET /auth/orgs does not list both companies"
printf 'Authorization: Bearer %s\n' "$KEY" > "$tmp/key.auth"
[[ "$(curl -sS --max-time 20 -o /dev/null -w '%{http_code}' -H "@$tmp/key.auth" "$BASE_URL/api/notes")" == "200" ]] || fail "step 3: the key does not read the notes"
pass "step 3: up prints the block; admin and member sign in with their permissions; the unverified user gets 403 email_not_verified with docs_url; both companies listed; the key reads the notes"
fi

if want 4; then
# --- Step 4: a second up reuses the key; reset makes a new one ----------------------------------------------------------
bash "$root/scripts/dev-stack.sh" up > "$tmp/up2" 2> "$tmp/up2.err" || fail "step 4: the second up failed"
diff -q <(sed -n '/^Development values/,$p' "$tmp/up1") <(sed -n '/^Development values/,$p' "$tmp/up2") > /dev/null \
  || fail "step 4: the second up printed another block"
bash "$root/scripts/dev-stack.sh" reset > /dev/null 2>&1 || fail "step 4: reset failed"
[[ ! -e "$DEV_STACK_KEY_FILE" ]] || fail "step 4: reset left the key file"
bash "$root/scripts/dev-stack.sh" up > "$tmp/up3" 2> "$tmp/up3.err" || fail "step 4: up after reset failed"
NEW_KEY="$(cat "$DEV_STACK_KEY_FILE")"
[[ "$NEW_KEY" != "$KEY" ]] || fail "step 4: reset then up kept the old key"
printf 'Authorization: Bearer %s\n' "$NEW_KEY" > "$tmp/key.auth"
[[ "$(curl -sS --max-time 20 -o /dev/null -w '%{http_code}' -H "@$tmp/key.auth" "$BASE_URL/api/notes")" == "200" ]] || fail "step 4: the new key does not read the notes"
pass "step 4: a second up prints the same block; reset then up makes a new key that works"
fi

if want 5; then
# --- Step 5: the image refuses the seed opt-in outside Development ------------------------------------------------------
image="$("${compose[@]}" images -q auth | head -n1 | tr -d '\r')"
if [[ -z "$image" ]]; then   # steps 3 and 4 did not run: build the image of this project (no container, no port)
  "${compose[@]}" build auth > "$tmp/build.log" 2>&1 || { tail -n 20 "$tmp/build.log" >&2; fail "step 5: the image build failed"; }
  image="$(docker image inspect "${COMPOSE_PROJECT_NAME}-auth" --format '{{.Id}}' | tr -d '\r')"
fi
[[ -n "$image" ]] || fail "step 5: no image of the auth service"
rc=0
timeout 30 docker run --name auth-core-dev-e2e-refusal --rm -e ASPNETCORE_ENVIRONMENT=Production -e Auth__DevSeed__Enabled=true "$image" \
  > "$tmp/refusal" 2>&1 || rc=$?
[[ "$rc" != "0" && "$rc" != "124" ]] || fail "step 5: the image exited $rc (124 = still running after 30 seconds)"
grep -q "'Auth:DevSeed:Enabled' is for the Development environment only" "$tmp/refusal" || fail "step 5: the output does not name the key"
pass "step 5: the image with Production and the seed opt-in exits $rc within 30 seconds naming 'Auth:DevSeed:Enabled'"
fi
