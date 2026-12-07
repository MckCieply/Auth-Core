#!/usr/bin/env bash
# Real-network end-to-end check of spec 0020 (API keys for programs) and spec 0021 (company admins manage their own keys) on
# the stack of scripts/e2e-notes.sh: Auth-Core,
# PostgreSQL, Mailpit, the notes service, Caddy and the fake OpenID provider. The notes routes are called through the proxy
# (http://localhost:8088/api), as a program would; POST /auth/keys/verify is also called directly on Auth-Core's own port
# (http://localhost:8080), as a product backend would on the internal network.
#
# This script STARTS the stack itself (docker compose up -d --build) and leaves it running. What it checks, in order
# (SEED = the development seed user, the admin of the development company A; B = a second company made by the CLI):
#   1. The stack is up; the sample is configured with the verify address and the verifier secret of .env; SEED adds a note.
#   2. A key of B with notes:read and notes:write adds a note (201) recorded under the key id; B's list holds only that note.
#   3. The Goal sequence with a key of A with notes:read: its list holds A's note and not B's; B's note is a 404; adding a
#      note is 403 forbidden; DELETE /api/me and /api/org and Auth-Core's /auth/me are 401; revoke-key prints
#      "revoked <id>", a second time "already revoked <id>"; list-keys shows it revoked; the key is a 401 at the notes
#      service within 35 seconds of the revoke command returning (the documented 30 seconds of cache plus 5 of margin;
#      the seconds are measured and printed).
#  3b. Spec 0021: SEED signs in again (so the confirmation window of spec 0012 is open) and keeps the session cookie;
#      through the proxy SEED lists A's keys (200) and creates a key with notes:read for 7 days (201, no-store), which
#      reads A's notes (200); the key itself is 401 on GET, POST and DELETE /auth/org/keys; list-keys shows it active;
#      SEED revokes it with DELETE /auth/org/keys/<id> (204) and the sample refuses it within 35 seconds (the seconds are
#      measured and printed) and 31 seconds after the revocation; api_key.created and api_key.revoked of the key say
#      via api with SEED as actor. Steps 9 and 10 cover its secret part.
#   4. A second key of A works; the same key with a changed secret, an unknown key and a malformed string are each the
#      sample's 401; at POST /auth/keys/verify they and the revoked key get the same answer (status, headers but Date,
#      body {"active":false}); without the verifier header, and with a wrong one, the answer is 401 invalid_verifier.
#   5. A key in the query string (?access_token= and ?key=) is a 401, while the same key in the header is a 200.
#   6. The client_ip the sample sends for the end client is the address the proxy saw: not the proxy's, not the sample's,
#      not one the client wrote into X-Forwarded-For; and positively, a wrong key sent through the proxy from a one-off
#      container leaves an audit row whose client address is exactly that container's address.
#   7. Expiry: a key never used, whose expiry is moved into the past in the database, is refused at once, list-keys shows
#      it expired, and the expiry recorder writes api_key.expired for it within two minutes. On the running stack, a key
#      whose expiry is set to 20 seconds ahead works, then is a 401 at the notes service within 55 seconds (20 plus the
#      30 of cache plus 5 of margin; the seconds are measured and printed).
#   8. The refusal limit: twelve wrong keys from the host get 401 ten times, then 429 with Retry-After; a valid key from
#      another end-client address (the notes container, through the proxy) still gets 200. Directly at Auth-Core's own
#      port, with the verifier header and a client_ip of this run's own: ten unknown keys answer active:false, the 11th
#      is 429 with Retry-After.
#   9. The audit table holds api_key.created, api_key.revoked, api_key.expired and api_key.verification_refused for this
#      run's keys, and no row holds a secret part of any key of the run or the verifier secret.
#  10. `docker compose logs` of every service holds no secret part and no verifier secret. The notes service's own log is
#      not scanned for the query-string key of step 5: uvicorn's access log records URLs with their query strings.
#
# Full sequence, from the repo root (a clean stack, as for scripts/e2e-notes.sh):
#   cp .env.example .env                  # then set real local values (git-ignored); the verifier secret line is there
#   scripts/dev-keys.sh                   # dev signing/encryption keys into .secrets/ (git-ignored)
#   export COMPOSE_PROJECT_NAME=auth-core-notes
#   docker compose -f deploy/docker-compose.yml -f samples/notes-api/compose.yml -f tests/Auth.FakeOidc/compose.yml --env-file .env down -v
#   scripts/e2e-api-keys.sh
#   docker compose -f deploy/docker-compose.yml -f samples/notes-api/compose.yml -f tests/Auth.FakeOidc/compose.yml --env-file .env down -v
# It also runs on a stack that scripts/e2e-notes.sh left running: every company and key is made for the run.
#
# Not covered here: the feature-off case (the path /auth/keys/verify unmapped, the OpenAPI document equal to 0.4.0). That
# case needs a stack with API keys off, and the integration tests cover it (spec 0020); this script runs with keys on.
#
# Reads AUTH_DEV_SEED_EMAIL, AUTH_DEV_SEED_PASSWORD, NOTES_DB_PASSWORD, AUTH_API_KEYS_VERIFIER_SECRET and
# AUTH_API_KEYS_REFUSALS_PER_MINUTE (must be blank: the limit step counts on the default of 10) from the repo-root .env
# (parsed, never sourced). The operator commands run as `docker compose run --rm -T --no-deps auth admin ...`: with --rm
# no stopped container keeps the printed key in its log. Needs: curl, python3 (standard library only), docker compose,
# and host ports 8088, 8080, 8025 and 8099 free. Env: BASE_URL (default http://localhost:8088), AUTH_URL (default
# http://localhost:8080). Takes about six minutes after the images are built (up to 35 seconds for each of the two revocation delays, up to
# 55 for the short expiry, up to two minutes for the expiry recorder, up to a minute before the limit step). Exits non-zero on the first failure; prints
# "PASS <step>" per step; never prints a key, a secret part, the verifier secret, a password or a token.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
BASE_URL="${BASE_URL:-http://localhost:8088}"
AUTH_URL="${AUTH_URL:-http://localhost:8080}"
# deploy/docker-compose.yml names the project "auth-core", which every other stack of the clone uses; run apart from them
export COMPOSE_PROJECT_NAME="${COMPOSE_PROJECT_NAME:-auth-core-notes}"
[[ "$COMPOSE_PROJECT_NAME" != "auth-core" ]] || { echo "FAIL COMPOSE_PROJECT_NAME=auth-core is the development stack; use another name" >&2; exit 1; }
compose=(docker compose -f "$root/deploy/docker-compose.yml" -f "$root/samples/notes-api/compose.yml" -f "$root/tests/Auth.FakeOidc/compose.yml"
  --env-file "$root/.env")

tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
: > "$tmp/secrets.txt"       # the secret part of every key of the run, one per line (grep -F -f reads it)
: > "$tmp/query-secret.txt"  # the secret part of the query-string key of step 5

fail() { echo "FAIL $*" >&2; exit 1; }
pass() { echo "PASS $*"; }

env_get() { # read KEY from .env without executing it; strips one pair of surrounding quotes
  local line
  line="$(grep -E "^$1=" "$root/.env" | tail -n1 || true)"
  line="${line#*=}"
  line="${line%$'\r'}"
  if [[ "$line" =~ ^\"(.*)\"$ || "$line" =~ ^\'(.*)\'$ ]]; then line="${BASH_REMATCH[1]}"; fi
  printf '%s' "$line"
}

[[ -f "$root/.env" ]] || fail "missing $root/.env (copy .env.example and set local values)"
SEED_EMAIL="$(env_get AUTH_DEV_SEED_EMAIL)"
SEED_PASSWORD="$(env_get AUTH_DEV_SEED_PASSWORD)"
[[ -n "$SEED_EMAIL" && -n "$SEED_PASSWORD" ]] || fail "AUTH_DEV_SEED_EMAIL / AUTH_DEV_SEED_PASSWORD not set in .env"
[[ -n "$(env_get NOTES_DB_PASSWORD)" ]] || fail "NOTES_DB_PASSWORD not set in .env (see .env.example)"
[[ -n "$(env_get AUTH_API_KEYS_VERIFIER_SECRET)" ]] || fail "AUTH_API_KEYS_VERIFIER_SECRET not set in .env (copy the line from .env.example)"
[[ -z "$(env_get AUTH_API_KEYS_REFUSALS_PER_MINUTE)" ]] || fail "AUTH_API_KEYS_REFUSALS_PER_MINUTE is set in .env: step 8 counts on the default of 10; leave it blank"

run="$RANDOM$RANDOM"
export E2E_SEED_EMAIL="$SEED_EMAIL" E2E_SEED_PASSWORD="$SEED_PASSWORD"
export E2E_NOTE_TEXT="note of A, run $run" E2E_B_TEXT="note of B, run $run"

wait_ok() { # wait_ok <url> <seconds>: waits until the URL answers 200, for <seconds> by the clock (plus one last try)
  local deadline=$((SECONDS + $2))
  while (( SECONDS < deadline )); do
    if [[ "$(curl -s -o /dev/null --max-time 3 -w '%{http_code}' "$1" || true)" == "200" ]]; then
      return 0
    fi
    sleep 1
  done
  [[ "$(curl -s -o /dev/null --max-time 3 -w '%{http_code}' "$1" || true)" == "200" ]]
}

# call_url <method> <url> [body-file] [header-file...] -> sets HTTP_CODE and BODY; response headers in $tmp/hdr
call_url() {
  local args=(-sS --max-time 20 -o "$tmp/body" -D "$tmp/hdr" -w '%{http_code}' -X "$1" "$2") file
  if [[ -n "${3:-}" ]]; then args+=(-H 'Content-Type: application/json' --data-binary "@$3"); fi
  for file in "${@:4}"; do args+=(-H "@$file"); done
  HTTP_CODE="$(curl "${args[@]}")"
  BODY="$(cat "$tmp/body")"
}

call() { call_url "$1" "$BASE_URL$2" "${@:3}"; }  # call <method> <path> [body-file] [header-file...], through the proxy

header() { # value of a response header of the last response, CR stripped (empty when absent)
  { grep -i "^$1:" "$tmp/hdr" || true; } | head -n1 | cut -d: -f2- | tr -d '\r' | sed 's/^ *//'
}

# fingerprint: the status, every header of the last response but Date (lower-case names, sorted) and the body, as the
# integration tests compare answers (ResponseFingerprint)
fingerprint() {
  printf '%s\n' "$HTTP_CODE"
  tail -n +2 "$tmp/hdr" | tr -d '\r' | { grep -v -i -e '^date:' -e '^$' || true; } \
    | awk '{ i = index($0, ":"); print tolower(substr($0, 1, i - 1)) substr($0, i) }' | LC_ALL=C sort
  printf '\n%s' "$BODY"
}

# The python3 of some machines is a Windows interpreter, which ends its lines with CR LF: the helpers below that print a
# value strip the CR, so that the value compares equal in bash.

# val <python-expression-of-d>: evaluates it against the JSON of $BODY and prints the result. The expression is the
# script's own text: a value that came from the service under test is never put into it, it is read from os.environ.
val() { python3 -c 'import json,os,sys; d=json.load(sys.stdin); print(eval(sys.argv[1]))' "$1" <<< "$BODY" | tr -d '\r'; }

UUID_PATTERN='^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'
uuid_or_fail() { # uuid_or_fail <what> <value>: a value of the service is used further on only when it is a UUID
  [[ "$2" =~ $UUID_PATTERN ]] || fail "$1 is not a UUID"
}

# jwt_payload <auth-header-file>: the payload of the bearer token in the file, as JSON (the token is never printed)
jwt_payload() {
  python3 -c '
import base64, json, sys
token = sys.stdin.read().split("Bearer ", 1)[1].strip().split(".")[1]
print(json.dumps(json.loads(base64.urlsafe_b64decode(token + "=" * (-len(token) % 4)))))
' < "$1" | tr -d '\r'
}

json_body() { # json_body <file> <python-expression>: writes the JSON of the expression, which may read os.environ
  python3 -c 'import json,os,sys; print(json.dumps(eval(sys.argv[1])))' "$2" > "$1"
}

expect_status() { # expect_status <what> <code> [exact-body]
  [[ "$HTTP_CODE" == "$2" ]] || fail "$1: HTTP $HTTP_CODE, expected $2"
  if [[ $# -ge 3 ]]; then [[ "$BODY" == "$3" ]] || fail "$1: unexpected body"; fi
}

DOCS_BASE="https://mckcieply.github.io/Auth-Core/developers/errors/#"   # spec 0022, B1: every Auth-Core error body ends with docs_url
err_body() { printf '{"error":"%s","docs_url":"%s%s"}' "$1" "$DOCS_BASE" "$1"; }
expect_error() { expect_status "$1" "$2" "$(err_body "$3")"; }
# The notes service's own answers (the Python package, under /api/) keep their 0.6.0 bodies: no docs_url (spec 0022, Out of scope).
expect_api_error() { expect_status "$1" "$2" "{\"error\":\"$3\"}"; }

expect_unauthorized() { # a 401 of the package: an empty body and WWW-Authenticate: Bearer
  [[ "$HTTP_CODE" == "401" ]] || fail "$1: HTTP $HTTP_CODE, expected 401"
  [[ -z "$BODY" ]] || fail "$1: the body of a 401 must be empty"
  [[ "$(header www-authenticate)" == "Bearer" ]] || fail "$1: WWW-Authenticate must be Bearer"
}

expect_eq() { [[ "$2" == "$3" ]] || fail "$1: got '$2', expected '$3'"; }

# login <name> <email-env> <password-env>: logs in, keeps the bearer header in $tmp/<name>.auth and the session cookie (auth_rt, of
# Path=/auth) as a header file in $tmp/<name>.cookie
login() {
  json_body "$tmp/$1.login" "{'email': os.environ['$2'], 'password': os.environ['$3']}"
  call POST /auth/login "$tmp/$1.login"
  expect_status "login of $1" 200
  local access pair
  access="$(val 'd["access_token"]')" || fail "the response for $1 holds no access_token"
  [[ -n "$access" ]] || fail "the access_token for $1 is empty"
  printf 'Authorization: Bearer %s\n' "$access" > "$tmp/$1.auth"
  pair="$({ grep -i '^set-cookie:[[:space:]]*auth_rt=[^;]' "$tmp/hdr" || true; } | head -n1 | tr -d '\r' | cut -d: -f2- | sed 's/^ *//' | cut -d';' -f1)"
  [[ -n "$pair" ]] || fail "the login of $1 set no auth_rt cookie"
  printf 'Cookie: %s\n' "$pair" > "$tmp/$1.cookie"
}

# sql <statement>: runs it in Auth-Core's database; prints the rows only (unaligned, space-separated), CR stripped
sql() { "${compose[@]}" exec -T postgres psql -q -U auth -d auth -tA -F ' ' -c "$1" | tr -d '\r'; }

# --- the operator CLI and the keys --------------------------------------------------------------------------------

# cli <args...>: runs `auth-server admin <args>` in a one-off container; sets CLI_OUT (stdout), CLI_EXIT, and keeps stderr in $tmp/cli.err
cli() {
  CLI_EXIT=0
  CLI_OUT="$("${compose[@]}" run --rm -T --no-deps auth admin "$@" 2> "$tmp/cli.err")" || CLI_EXIT=$?
  if [[ "$CLI_EXIT" != "0" ]]; then cat "$tmp/cli.err" >&2; fi
  CLI_OUT="${CLI_OUT//$'\r'/}"
}

# key_files <name> <secrets-file>: from $tmp/<name>.raw (the key, no newline) writes the header file $tmp/<name>.key and
# appends the key's secret part (what follows the last "_") to <secrets-file>
key_files() {
  local key
  key="$(cat "$tmp/$1.raw")"
  printf 'Authorization: Bearer %s\n' "$key" > "$tmp/$1.key"
  printf '%s\n' "${key##*_}" >> "$2"
}

# create_key <name> <org> <label> <permissions> <days> [secrets-file]: runs create-key and checks its three lines; keeps
# the key in $tmp/<name>.raw and $tmp/<name>.key; sets NEW_KID. Never prints the key.
create_key() {
  cli create-key --org "$2" --label "$3" --permissions "$4" --days "$5"
  expect_eq "create-key $1: exit code" "$CLI_EXIT" "0"
  local pattern
  pattern='^id ([a-z0-9]{16})'$'\n''key (authcore_([a-z0-9]{16})_([A-Za-z0-9]{43}))'$'\n''expires ([0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z)$'
  [[ "$CLI_OUT" =~ $pattern ]] || fail "create-key $1: the output is not exactly the lines id, key and expires"
  [[ "${BASH_REMATCH[1]}" == "${BASH_REMATCH[3]}" ]] || fail "create-key $1: the id line and the key name different ids"
  NEW_KID="${BASH_REMATCH[1]}"
  printf '%s' "${BASH_REMATCH[2]}" > "$tmp/$1.raw"
  CLI_OUT=""
  key_files "$1" "${6:-$tmp/secrets.txt}"
}

# random_key <name>: a key of the pattern that Auth-Core never issued, in $tmp/<name>.raw and $tmp/<name>.key
random_key() {
  python3 -c '
import secrets, string
low, mixed = string.ascii_lowercase + string.digits, string.ascii_letters + string.digits
print("authcore_" + "".join(secrets.choice(low) for _ in range(16)) + "_" + "".join(secrets.choice(mixed) for _ in range(43)), end="")
' | tr -d '\r' > "$tmp/$1.raw"
  key_files "$1" "$tmp/secrets.txt"
}

# changed_secret <from> <to>: the key of <from> with the last character of its secret part changed
changed_secret() {
  python3 -c 'import sys; k = sys.stdin.read().strip(); print(k[:-1] + ("B" if k[-1] == "A" else "A"), end="")' \
    < "$tmp/$1.raw" | tr -d '\r' > "$tmp/$2.raw"
  key_files "$2" "$tmp/secrets.txt"
}

# verify_direct <name> [header-file]: POST /auth/keys/verify on Auth-Core's own port with the key of <name> and
# client_ip $VERIFY_IP (default 192.0.2.10, a partition of its own), with the verifier header unless another header file is given
verify_direct() {
  python3 -c 'import json,sys; print(json.dumps({"key": sys.stdin.read().strip(), "client_ip": sys.argv[1]}))' "${VERIFY_IP:-192.0.2.10}" \
    < "$tmp/$1.raw" > "$tmp/verify.json"
  call_url POST "$AUTH_URL/auth/keys/verify" "$tmp/verify.json" "${2:-$tmp/verifier.hdr}"
}

# --- Step 1: the stack, the sample's settings, SEED and A's note -------------------------------------------------------
echo "bringing the stack up (the first build takes a few minutes)..."
"${compose[@]}" up -d --build > "$tmp/up.log" 2>&1 || { cat "$tmp/up.log" >&2; fail "step 1: docker compose up failed"; }
wait_ok "$BASE_URL/auth/health" 120 || fail "step 1: $BASE_URL/auth/health (Auth-Core through Caddy) did not return 200 within 120s"
wait_ok "$BASE_URL/api/health" 60 || fail "step 1: $BASE_URL/api/health (the sample through Caddy) did not return 200 within 60s"
wait_ok "$AUTH_URL/auth/health" 30 || fail "step 1: $AUTH_URL/auth/health (Auth-Core's own port) did not return 200"
call GET /auth/health
expect_status "step 1: GET /auth/health (Healthy: keys on and the verifier secret set)" 200 "Healthy"
SAMPLE_CONTAINER="$("${compose[@]}" ps -q notes-api)"
[[ -n "$SAMPLE_CONTAINER" ]] || fail "step 1: the notes-api service is not running"
# Only the named variables are read: the container's environment also holds the database URL.
sample_env() { docker inspect -f '{{range .Config.Env}}{{println .}}{{end}}' "$SAMPLE_CONTAINER" | tr -d '\r' | { grep -E "^$1=" || true; } | head -n1 | cut -d= -f2-; }
expect_eq "step 1: the sample's AUTH_KEY_VERIFY_URL" "$(sample_env AUTH_KEY_VERIFY_URL)" "http://auth:8080/auth/keys/verify"
[[ -n "$(sample_env FORWARDED_ALLOW_IPS)" ]] || fail "step 1: the sample's FORWARDED_ALLOW_IPS is not set"
VERIFIER="$(sample_env AUTH_API_KEYS_VERIFIER_SECRET)"
[[ -n "$VERIFIER" ]] || fail "step 1: the sample's AUTH_API_KEYS_VERIFIER_SECRET is not set"
[[ "$VERIFIER" == "$(env_get AUTH_API_KEYS_VERIFIER_SECRET)" ]] || fail "step 1: the sample's verifier secret is not the one of .env"
printf '%s\n' "$VERIFIER" > "$tmp/verifier.txt"
printf 'Auth-Core-Verifier: %s\n' "$VERIFIER" > "$tmp/verifier.hdr"
unset VERIFIER

login seed E2E_SEED_EMAIL E2E_SEED_PASSWORD
BODY="$(jwt_payload "$tmp/seed.auth")"
A="$(val 'd["org_id"]')"
uuid_or_fail "step 1: the id of company A" "$A"
json_body "$tmp/note-a.json" "{'text': os.environ['E2E_NOTE_TEXT']}"
call POST /api/notes "$tmp/note-a.json" "$tmp/seed.auth"
expect_status "step 1: SEED adds a note" 201
A_NOTE="$(val 'd["id"]')"
uuid_or_fail "step 1: the id of A's note" "$A_NOTE"
pass "step 1: the stack is Healthy; the sample has the verify address, the proxy's address and the verifier secret of .env; SEED added a note of A"

# --- Step 2: company B and a key that writes ---------------------------------------------------------------------------
cli create-org --name "E2E Keys $run"
expect_eq "step 2: create-org exit code" "$CLI_EXIT" "0"
[[ "$CLI_OUT" =~ $UUID_PATTERN ]] || fail "step 2: create-org printed more than the company id"
B="$CLI_OUT"
[[ "$B" != "$A" ]] || fail "step 2: companies A and B are the same"
create_key b "$B" "e2e writer $run" "notes:read,notes:write" 7
B_KID="$NEW_KID"
export E2E_B_KID="$B_KID"
json_body "$tmp/note-b.json" "{'text': os.environ['E2E_B_TEXT']}"
call POST /api/notes "$tmp/note-b.json" "$tmp/b.key"
expect_status "step 2: B's key adds a note" 201
B_NOTE="$(val 'd["id"]')"
uuid_or_fail "step 2: the id of B's note" "$B_NOTE"
export E2E_B_NOTE="$B_NOTE"
expect_eq "step 2: the author of B's note" "$(val 'd["author_sub"]')" "$B_KID"
call GET /api/notes "" "$tmp/b.key"
expect_status "step 2: B's key lists" 200
[[ "$(val '[n["id"] for n in d] == [os.environ["E2E_B_NOTE"]]')" == "True" ]] || fail "step 2: B's list is not exactly B's note"
pass "step 2: the CLI made company B and a key of B with notes:write; the key added a note recorded under its key id, and B's list holds only it"

# --- Step 3: the Goal sequence -------------------------------------------------------------------------------------------
create_key a "$A" "e2e reader $run" "notes:read" 7
A_KID="$NEW_KID"
export E2E_A_NOTE="$A_NOTE"
call GET /api/notes "" "$tmp/a.key"
expect_status "step 3: A's key lists" 200
[[ "$(val 'any(n["id"] == os.environ["E2E_A_NOTE"] for n in d) and not any(n["id"] == os.environ["E2E_B_NOTE"] for n in d)')" == "True" ]] \
  || fail "step 3: A's list does not hold A's note, or holds B's"
call GET "/api/notes/$B_NOTE" "" "$tmp/a.key"
expect_api_error "step 3: B's note with A's key" 404 not_found
call POST /api/notes "$tmp/note-a.json" "$tmp/a.key"
expect_api_error "step 3: A's key adds a note without notes:write" 403 forbidden
call DELETE /api/me "" "$tmp/a.key"
expect_unauthorized "step 3: DELETE /api/me with a key"
call DELETE /api/org "" "$tmp/a.key"
expect_unauthorized "step 3: DELETE /api/org with a key"
call GET /auth/me "" "$tmp/a.key"
expect_status "step 3: Auth-Core's /auth/me with a key" 401
cli revoke-key --key "$A_KID"
expect_eq "step 3: revoke-key exit code" "$CLI_EXIT" "0"
expect_eq "step 3: revoke-key output" "$CLI_OUT" "revoked $A_KID"
REVOKED_AT=$SECONDS  # the revocation is done at Auth-Core; from here the sample may reuse its old answer for 30 seconds
while :; do
  call GET /api/notes "" "$tmp/a.key"
  [[ "$HTTP_CODE" == "401" ]] && break
  [[ "$HTTP_CODE" == "200" ]] || fail "step 3: the revoked key got HTTP $HTTP_CODE, expected 200 (still cached) or 401"
  (( SECONDS - REVOKED_AT <= 35 )) || fail "step 3: the revoked key is still accepted $((SECONDS - REVOKED_AT)) seconds after the revocation (documented: 30, allowed: 35)"
  sleep 1
done
REVOKE_SECONDS=$((SECONDS - REVOKED_AT))
expect_unauthorized "step 3: the revoked key at the sample"
(( REVOKE_SECONDS <= 35 )) || fail "step 3: the revoked key was refused only after $REVOKE_SECONDS seconds (documented: 30, allowed: 35)"
echo "revoked key refused at the notes service $REVOKE_SECONDS seconds after the revoke command returned (bound 30, allowed 35)"
cli revoke-key --key "$A_KID"
expect_eq "step 3: second revoke-key exit code" "$CLI_EXIT" "0"
expect_eq "step 3: second revoke-key output" "$CLI_OUT" "already revoked $A_KID"
cli list-keys --org "$A"
expect_eq "step 3: list-keys exit code" "$CLI_EXIT" "0"
printf '%s\n' "$CLI_OUT" > "$tmp/list.txt"
expect_eq "step 3: the state list-keys shows for A's key" "$(awk -F'\t' -v id="$A_KID" '$1 == id { print $5 }' "$tmp/list.txt")" "revoked"
! grep -F -q -f "$tmp/secrets.txt" "$tmp/list.txt" || fail "step 3: list-keys printed a secret part"
pass "step 3: the Goal sequence: A's key reads A's notes only, B's note is a 404, writing is 403, the people-only routes and Auth-Core's API are 401; revoked (and again: already revoked), listed as revoked, and refused at the sample $REVOKE_SECONDS seconds after the revocation (bound 30)"

# --- Step 3b: spec 0021, the company admin manages A's keys over HTTP ----------------------------------------------------
# A fresh sign-in: its session's confirmation window (spec 0012, five minutes) is open for the creation, whatever steps 1 to 3 took.
login seed E2E_SEED_EMAIL E2E_SEED_PASSWORD
BODY="$(jwt_payload "$tmp/seed.auth")"
SEED_SUB="$(val 'd["sub"]')"
uuid_or_fail "step 3b: SEED's user id" "$SEED_SUB"
expect_eq "step 3b: SEED's company" "$(val 'd["org_id"]')" "$A"
call GET /auth/org/keys "" "$tmp/seed.auth"
expect_status "step 3b: SEED lists A's keys" 200
[[ "$(val 'isinstance(d["keys"], list) and isinstance(d["max_lifetime_days"], int) and isinstance(d["active_limit"], int)')" == "True" ]] \
  || fail "step 3b: the list is not {keys, max_lifetime_days, active_limit}"
export E2E_HTTP_LABEL="e2e http $run"
json_body "$tmp/org-key.json" "{'label': os.environ['E2E_HTTP_LABEL'], 'permissions': ['notes:read'], 'days': 7}"
call POST /auth/org/keys "$tmp/org-key.json" "$tmp/seed.auth" "$tmp/seed.cookie"
expect_status "step 3b: SEED creates a key" 201
[[ "$(header cache-control)" == *no-store* ]] || fail "step 3b: the 201 of the creation is not Cache-Control: no-store"
H_KID="$(val 'd["id"]')"
[[ "$H_KID" =~ ^[a-z0-9]{16}$ ]] || fail "step 3b: the created key's id is not 16 characters of a-z and 0-9"
export E2E_H_KID="$H_KID" E2E_SEED_SUB="$SEED_SUB"
[[ "$(val 'd["label"] == os.environ["E2E_HTTP_LABEL"] and d["permissions"] == ["notes:read"]')" == "True" ]] \
  || fail "step 3b: the 201 body does not carry the label and the permissions asked for"
[[ "$(val 'd["key"].startswith("authcore_" + os.environ["E2E_H_KID"] + "_") and len(d["key"]) == 69')" == "True" ]] \
  || fail "step 3b: the created key does not name its id or is not of the documented length"
python3 -c 'import json,sys; sys.stdout.write(json.load(sys.stdin)["key"])' <<< "$BODY" | tr -d '\r' > "$tmp/h.raw"
BODY=""
# the list as the screen reads it: the key is there, active, made over the API by SEED, with the label and about 7 days of life
call GET /auth/org/keys "" "$tmp/seed.auth"
expect_status "step 3b: SEED lists A's keys again" 200
H_ENTRY='next(k for k in d["keys"] if k["id"] == os.environ["E2E_H_KID"])'
[[ "$(val "$H_ENTRY"'["state"] == "active" and '"$H_ENTRY"'["created_via"] == "api" and '"$H_ENTRY"'["created_by"]["user_id"] == os.environ["E2E_SEED_SUB"] and '"$H_ENTRY"'["permissions"] == ["notes:read"] and '"$H_ENTRY"'["label"] == os.environ["E2E_HTTP_LABEL"]')" == "True" ]] \
  || fail "step 3b: the list does not show the new key as active, made over the API by SEED, with its label and notes:read"
[[ "$(val 'True if 6.5 <= (__import__("datetime").datetime.fromisoformat(next(k for k in d["keys"] if k["id"] == os.environ["E2E_H_KID"])["expires_at"].replace("Z", "+00:00")[:19] + "+00:00") - __import__("datetime").datetime.now(__import__("datetime").timezone.utc)).total_seconds() / 86400 <= 7.5 else False')" == "True" ]] \
  || fail "step 3b: the new key's expiry is not about 7 days ahead"
key_files h "$tmp/secrets.txt"
call GET /api/notes "" "$tmp/h.key"
expect_status "step 3b: the key made over HTTP lists A's notes" 200
[[ "$(val 'any(n["id"] == os.environ["E2E_A_NOTE"] for n in d)')" == "True" ]] || fail "step 3b: the key's list does not hold A's note"
call GET /auth/org/keys "" "$tmp/h.key"
expect_status "step 3b: the key itself lists keys" 401
call POST /auth/org/keys "$tmp/org-key.json" "$tmp/h.key"
expect_status "step 3b: the key itself creates a key" 401
call DELETE "/auth/org/keys/$H_KID" "" "$tmp/h.key"
expect_status "step 3b: the key itself revokes itself" 401
cli list-keys --org "$A"
expect_eq "step 3b: list-keys exit code" "$CLI_EXIT" "0"
printf '%s\n' "$CLI_OUT" > "$tmp/list.txt"
expect_eq "step 3b: the state list-keys shows for the key made over HTTP" \
  "$(awk -F'\t' -v id="$H_KID" '$1 == id { print $5 }' "$tmp/list.txt")" "active"
! grep -F -q -f "$tmp/secrets.txt" "$tmp/list.txt" || fail "step 3b: list-keys printed a secret part"
call DELETE "/auth/org/keys/$H_KID" "" "$tmp/seed.auth"
expect_status "step 3b: SEED revokes the key" 204
[[ -z "$BODY" ]] || fail "step 3b: the 204 of the revocation has a body"
call GET /auth/org/keys "" "$tmp/seed.auth"
expect_status "step 3b: SEED lists A's keys after the revocation" 200
[[ "$(val "$H_ENTRY"'["state"] == "revoked"')" == "True" ]] || fail "step 3b: the list does not show the revoked key as revoked"
H_REVOKED_AT=$SECONDS  # the sample may reuse its old answer for 30 seconds from here
while :; do
  call GET /api/notes "" "$tmp/h.key"
  [[ "$HTTP_CODE" == "401" ]] && break
  [[ "$HTTP_CODE" == "200" ]] || fail "step 3b: the revoked key got HTTP $HTTP_CODE, expected 200 (still cached) or 401"
  (( SECONDS - H_REVOKED_AT <= 35 )) || fail "step 3b: the revoked key is still accepted $((SECONDS - H_REVOKED_AT)) seconds after the revocation (documented: 30, allowed: 35)"
  sleep 1
done
H_REVOKE_SECONDS=$((SECONDS - H_REVOKED_AT))
expect_unauthorized "step 3b: the key revoked over HTTP at the sample"
# The spec's own wording: 31 seconds after the revocation the sample answers 401 (and stays at it).
(( SECONDS - H_REVOKED_AT >= 31 )) || sleep $((31 - (SECONDS - H_REVOKED_AT)))
call GET /api/notes "" "$tmp/h.key"
expect_unauthorized "step 3b: the key revoked over HTTP, 31 seconds after the revocation"
echo "key revoked over HTTP refused at the notes service $H_REVOKE_SECONDS seconds after the revocation (bound 30, allowed 35)"
for kind in api_key.created api_key.revoked; do
  expect_eq "step 3b: $kind rows of the key made over HTTP, with via api and SEED as actor" \
    "$(sql "SELECT count(*) FROM audit_events WHERE kind = '$kind' AND details->>'key_id' = '$H_KID' AND details->>'via' = 'api' AND actor_user_id = '$SEED_SUB'")" "1"
done
pass "step 3b: SEED listed A's keys, created a key (201, no-store) that reads A's notes; the key itself is 401 on GET, POST and DELETE /auth/org/keys; list-keys shows it active; SEED revoked it (204) and the sample refused it $H_REVOKE_SECONDS seconds later (bound 30) and at 31 seconds; the audit rows say via api with SEED as actor"

# --- Step 4: refusals that look the same ---------------------------------------------------------------------------------
create_key a2 "$A" "e2e second reader $run" "notes:read" 7
A2_KID="$NEW_KID"
export E2E_A2_KID="$A2_KID" E2E_A="$A"
call GET /api/notes "" "$tmp/a2.key"
expect_status "step 4: a second key of A" 200
changed_secret a2 a2x
call GET /api/notes "" "$tmp/a2x.key"
expect_unauthorized "step 4: the second key with a changed secret"
random_key unknown
call GET /api/notes "" "$tmp/unknown.key"
expect_unauthorized "step 4: a key Auth-Core never issued"
printf '%s' "authcore_short" > "$tmp/malformed.raw"
printf 'Authorization: Bearer authcore_short\n' > "$tmp/malformed.key"
call GET /api/notes "" "$tmp/malformed.key"
expect_unauthorized "step 4: a malformed key"
verify_direct a2
expect_status "step 4: verify of the active key" 200
[[ "$(val 'd["active"] is True and d["key_id"] == os.environ["E2E_A2_KID"] and d["org_id"] == os.environ["E2E_A"] and d["permissions"] == ["notes:read"] and 1 <= d["cache_for"] <= 30')" == "True" ]] \
  || fail "step 4: the answer for the active key is not the contract's"
verify_direct a2x
expect_status "step 4: verify of the changed secret" 200 '{"active":false}'
FIRST="$(fingerprint)"
for name in unknown malformed a; do
  verify_direct "$name"
  expect_status "step 4: verify of $name" 200 '{"active":false}'
  [[ "$(fingerprint)" == "$FIRST" ]] || fail "step 4: the answer for $name differs from the one for a changed secret (status, headers or body)"
done
printf 'X-Nothing: 1\n' > "$tmp/no-verifier.hdr"
verify_direct a2x "$tmp/no-verifier.hdr"
expect_error "step 4: verify without the verifier header" 401 invalid_verifier
printf 'Auth-Core-Verifier: wrong-verifier-%s\n' "$run" > "$tmp/wrong-verifier.hdr"
verify_direct a2x "$tmp/wrong-verifier.hdr"
expect_error "step 4: verify with a wrong verifier header" 401 invalid_verifier
printf 'X-Forwarded-For: 203.0.113.99\n' > "$tmp/forged-xff.hdr"
call GET /api/notes "" "$tmp/a2x.key" "$tmp/forged-xff.hdr"
expect_unauthorized "step 4: the changed secret with a forged X-Forwarded-For (step 6 reads its audit row)"
pass "step 4: a changed secret, an unknown key and a malformed string are each the sample's 401; at verify they and the revoked key get one identical active:false answer; no verifier header and a wrong one are each 401 invalid_verifier"

# --- Step 5: never in the URL ----------------------------------------------------------------------------------------------
create_key q "$A" "e2e query $run" "notes:read" 1 "$tmp/query-secret.txt"
call GET /api/notes "" "$tmp/q.key"
expect_status "step 5: the key in the header" 200
Q_KEY="$(cat "$tmp/q.raw")"
call GET "/api/notes?access_token=$Q_KEY"
expect_unauthorized "step 5: the key as ?access_token="
call GET "/api/notes?key=$Q_KEY"
expect_unauthorized "step 5: the key as ?key="
unset Q_KEY
Q_KID="$NEW_KID"
cli revoke-key --key "$Q_KID"
expect_eq "step 5: revoke the query-string key" "$CLI_OUT" "revoked $Q_KID"
pass "step 5: a key in the query string (?access_token= and ?key=) is a 401; the same key in the header is a 200"

# --- Step 6: the end client's address reaches Auth-Core ------------------------------------------------------------------
addresses_of() { docker inspect -f '{{range .NetworkSettings.Networks}}{{println .IPAddress}}{{end}}' "$1" | tr -d '\r' | { grep -E '^[0-9a-f.:]+$' || true; }; }
PROXY_CONTAINER="$("${compose[@]}" ps -q caddy)"
[[ -n "$PROXY_CONTAINER" ]] || fail "step 6: the proxy (caddy) is not running"
addresses_of "$PROXY_CONTAINER" > "$tmp/proxy-addresses.txt"
addresses_of "$SAMPLE_CONTAINER" > "$tmp/notes-addresses.txt"
[[ -s "$tmp/proxy-addresses.txt" && -s "$tmp/notes-addresses.txt" ]] || fail "step 6: could not read the addresses of the proxy and the sample"
sql "SELECT client_ip, details->>'caller_ip' FROM audit_events WHERE kind = 'api_key.verification_refused' AND details->>'key_id' = '$A2_KID' AND details->>'reason' = 'wrong_secret'" \
  > "$tmp/refused-rows.txt"
from_sample=0
while read -r client caller; do
  [[ -n "$client" ]] || continue
  grep -F -x -q "$caller" "$tmp/notes-addresses.txt" || continue  # the direct calls of step 4 came from the host
  from_sample=$((from_sample + 1))
  [[ "$client" =~ ^[0-9a-f.:]+$ ]] || fail "step 6: the recorded end-client address is not one address"
  [[ "$client" != "203.0.113.99" ]] || fail "step 6: the recorded address is the one the client wrote into X-Forwarded-For"
  ! grep -F -x -q "$client" "$tmp/proxy-addresses.txt" || fail "step 6: the recorded address is the proxy's: uvicorn does not take the forwarded address"
  ! grep -F -x -q "$client" "$tmp/notes-addresses.txt" || fail "step 6: the recorded address is the sample's: it sends no client_ip"
done < "$tmp/refused-rows.txt"
(( from_sample >= 2 )) || fail "step 6: fewer than two wrong_secret rows of the changed key came from the sample (found $from_sample)"
# Positive check: a wrong key from a one-off container (an address of its own, neither the proxy's nor the sample's) through
# the proxy. The container prints its own address; the audit row of this fresh key must hold exactly that address.
create_key s "$A" "e2e client address $run" "notes:read" 1
S_KID="$NEW_KID"
changed_secret s sx
SENDER="$("${compose[@]}" run --rm -T --no-deps notes-api python -c '
import socket, sys, urllib.error, urllib.request
print(socket.gethostbyname(socket.gethostname()), end=" ")
request = urllib.request.Request("http://caddy:8088/api/notes", headers={"Authorization": "Bearer " + sys.stdin.read().strip()})
try:
    print(urllib.request.urlopen(request, timeout=20).status)
except urllib.error.HTTPError as error:
    print(error.code)
' < "$tmp/sx.raw" 2> "$tmp/sender.err" | tr -d '\r')" || { cat "$tmp/sender.err" >&2; fail "step 6: the call from the one-off container failed"; }
read -r SENDER_IP SENDER_CODE <<< "$SENDER"
[[ "$SENDER_IP" =~ ^[0-9]{1,3}(\.[0-9]{1,3}){3}$ ]] || fail "step 6: the one-off container did not print its address"
expect_eq "step 6: the wrong key from the one-off container" "$SENDER_CODE" "401"
! grep -F -x -q "$SENDER_IP" "$tmp/proxy-addresses.txt" || fail "step 6: the one-off container has the proxy's address"
! grep -F -x -q "$SENDER_IP" "$tmp/notes-addresses.txt" || fail "step 6: the one-off container has the sample's address"
expect_eq "step 6: the audit row of the key from the one-off container holds that container's address" \
  "$(sql "SELECT count(*) FROM audit_events WHERE kind = 'api_key.verification_refused' AND details->>'key_id' = '$S_KID' AND details->>'reason' = 'wrong_secret' AND client_ip = '$SENDER_IP'")" "1"
pass "step 6: the address the sample sends for the end client is the one the proxy saw: not the proxy's, not the sample's, not a forged one; a request from a one-off container is recorded under that container's own address"

# --- Step 7: expiry --------------------------------------------------------------------------------------------------------
create_key e "$A" "e2e expiring $run" "notes:read" 7
E_KID="$NEW_KID"
# Never used: no backend holds an answer for it. Its expiry moves one minute into the past, as if a week had gone by.
expect_eq "step 7: move the expiry into the past" \
  "$(sql "UPDATE \"ApiKeys\" SET \"ExpiresAt\" = now() - interval '1 minute' WHERE \"Id\" = '$E_KID' RETURNING \"Id\"")" "$E_KID"
call GET /api/notes "" "$tmp/e.key"
expect_unauthorized "step 7: the expired key at the sample"
LAST_HOST_REFUSAL=$SECONDS  # the last refused key from the host before step 8
verify_direct e
expect_status "step 7: verify of the expired key" 200 '{"active":false}'
[[ "$(fingerprint)" == "$FIRST" ]] || fail "step 7: the answer for an expired key differs from the other refusals"
cli list-keys --org "$A"
printf '%s\n' "$CLI_OUT" > "$tmp/list.txt"
expect_eq "step 7: the state list-keys shows for the expired key" "$(awk -F'\t' -v id="$E_KID" '$1 == id { print $5 }' "$tmp/list.txt")" "expired"
echo "waiting for the expiry recorder (it runs once a minute)..."
recorded=0
deadline=$((SECONDS + 120))
while (( SECONDS < deadline )); do
  if [[ "$(sql "SELECT count(*) FROM audit_events WHERE kind = 'api_key.expired' AND details->>'key_id' = '$E_KID'")" == "1" ]]; then
    recorded=1
    break
  fi
  sleep 5
done
[[ "$recorded" == "1" ]] || fail "step 7: no api_key.expired row for the expired key within 120s"
pass "step 7: a key past its expiry is refused at once (the same answer as every refusal), listed as expired, and the recorder wrote api_key.expired for it"

# The same on the running stack: an expiry 20 seconds ahead (the CLI's smallest is a day), the key in use, then the clock.
create_key x "$A" "e2e short expiry $run" "notes:read" 7
X_KID="$NEW_KID"
expect_eq "step 7: move the expiry 20 seconds ahead" \
  "$(sql "UPDATE \"ApiKeys\" SET \"ExpiresAt\" = now() + interval '20 seconds' WHERE \"Id\" = '$X_KID' RETURNING \"Id\"")" "$X_KID"
EXPIRY_SET_AT=$SECONDS
call GET /api/notes "" "$tmp/x.key"
expect_status "step 7: the key works before its expiry" 200
while :; do
  call GET /api/notes "" "$tmp/x.key"
  [[ "$HTTP_CODE" == "401" ]] && break
  [[ "$HTTP_CODE" == "200" ]] || fail "step 7: the expiring key got HTTP $HTTP_CODE, expected 200 or 401"
  (( SECONDS - EXPIRY_SET_AT <= 55 )) || fail "step 7: the key is still accepted $((SECONDS - EXPIRY_SET_AT)) seconds after the expiry was set (expiry 20, cache 30, allowed 55)"
  sleep 1
done
EXPIRY_SECONDS=$((SECONDS - EXPIRY_SET_AT))
expect_unauthorized "step 7: the key past its short expiry at the sample"
(( EXPIRY_SECONDS <= 55 )) || fail "step 7: the key was refused only after $EXPIRY_SECONDS seconds (expiry 20, cache 30, allowed 55)"
echo "expiring key refused at the notes service $EXPIRY_SECONDS seconds after its expiry was set to 20 seconds ahead (allowed 55)"
LAST_HOST_REFUSAL=$SECONDS
pass "step 7: a key that expired on the running stack worked before, and was refused $EXPIRY_SECONDS seconds after its expiry was set to 20 seconds ahead (allowed 55)"

# --- Step 8: the refusal limit (last: the host stays limited for a minute) --------------------------------------------------
while (( SECONDS - LAST_HOST_REFUSAL < 61 )); do sleep 1; done  # the host's window holds no refusal of the earlier steps
for i in $(seq 1 12); do
  random_key "flood-$i"
  call GET /api/notes "" "$tmp/flood-$i.key"
  # The package counts refusals before it calls Auth-Core, so its own 429 answers here; Auth-Core's 429 for the same
  # end client is covered by the integration tests of Task 7 (criterion 13).
  if (( i <= 10 )); then
    expect_unauthorized "step 8: wrong key $i of 12"
  else
    expect_api_error "step 8: wrong key $i of 12" 429 too_many_requests
    [[ "$(header retry-after)" =~ ^[1-9][0-9]*$ ]] || fail "step 8: the 429 has no Retry-After in seconds"
  fi
done
INSIDE="$("${compose[@]}" exec -T notes-api python -c '
import sys, urllib.error, urllib.request
request = urllib.request.Request("http://caddy:8088/api/notes", headers={"Authorization": "Bearer " + sys.stdin.read().strip()})
try:
    print(urllib.request.urlopen(request, timeout=20).status)
except urllib.error.HTTPError as error:
    print(error.code)
' < "$tmp/b.raw" | tr -d '\r')" || fail "step 8: the call from inside the notes container failed"
expect_eq "step 8: B's key from another end-client address (the notes container, through the proxy)" "$INSIDE" "200"
pass "step 8: ten wrong keys from one address are 401, the 11th and 12th are 429 with Retry-After; a valid key from another address is 200"

# Auth-Core's own 429, called directly as a backend would (the sample's package counts first, so only a direct call reaches it).
DIRECT_IP="$(printf '2001:db8:%x:%x::1' "$RANDOM" "$RANDOM")"  # a documentation address, a /64 partition of this run alone
for i in $(seq 1 11); do
  random_key "dflood-$i"
  VERIFY_IP="$DIRECT_IP" verify_direct "dflood-$i"
  if (( i <= 10 )); then
    expect_status "step 8: direct verify of unknown key $i of 11" 200 '{"active":false}'
  else
    expect_status "step 8: direct verify of unknown key 11 of 11 (past the limit)" 429
    [[ "$(val 'd["error"]')" == "too_many_requests" ]] || fail "step 8: the direct 429 does not say too_many_requests"
    [[ "$(header retry-after)" =~ ^[1-9][0-9]*$ ]] || fail "step 8: the direct 429 has no Retry-After in seconds"
  fi
done
pass "step 8: directly at Auth-Core, ten unknown keys from one client_ip are active:false and the 11th is 429 with Retry-After"

# --- Step 9: the audit table -----------------------------------------------------------------------------------------------
for check in \
  "api_key.created:$A_KID" "api_key.created:$B_KID" "api_key.revoked:$A_KID" "api_key.revoked:$Q_KID" \
  "api_key.expired:$E_KID" "api_key.verification_refused:$A2_KID"; do
  kind="${check%%:*}"
  kid="${check#*:}"
  count="$(sql "SELECT count(*) FROM audit_events WHERE kind = '$kind' AND details->>'key_id' = '$kid'")"
  [[ "$count" =~ ^[1-9][0-9]*$ ]] || fail "step 9: no $kind row for the key $kid"
done
expect_eq "step 9: api_key.revoked rows of A's key (the second revoke writes nothing)" \
  "$(sql "SELECT count(*) FROM audit_events WHERE kind = 'api_key.revoked' AND details->>'key_id' = '$A_KID'")" "1"
sql "SELECT a::text FROM audit_events a" > "$tmp/audit.txt"
[[ -s "$tmp/audit.txt" ]] || fail "step 9: could not read the audit table"
! grep -F -q -f "$tmp/secrets.txt" "$tmp/audit.txt" || fail "step 9: an audit row holds a secret part of a key"
! grep -F -q -f "$tmp/query-secret.txt" "$tmp/audit.txt" || fail "step 9: an audit row holds the secret part of the query-string key"
! grep -F -q -f "$tmp/verifier.txt" "$tmp/audit.txt" || fail "step 9: an audit row holds the verifier secret"
pass "step 9: the audit table holds the four kinds for this run's keys, and no row holds a secret part or the verifier secret"

# --- Step 10: the logs -----------------------------------------------------------------------------------------------------
"${compose[@]}" config --services | tr -d '\r' > "$tmp/services.txt"
[[ -s "$tmp/services.txt" ]] || fail "step 10: compose lists no service"
while read -r service; do
  [[ -n "$service" ]] || continue
  "${compose[@]}" logs --no-color "$service" > "$tmp/service.log" 2>&1 || fail "step 10: could not read the log of $service"
  # An empty log would pass the checks below vacuously: the two services that handled the keys must have logged something.
  if [[ "$service" == "auth" || "$service" == "notes-api" ]]; then [[ -s "$tmp/service.log" ]] || fail "step 10: the log of $service is empty"; fi
  ! grep -F -q -f "$tmp/secrets.txt" "$tmp/service.log" || fail "step 10: the log of $service holds a secret part of a key"
  ! grep -F -q -f "$tmp/verifier.txt" "$tmp/service.log" || fail "step 10: the log of $service holds the verifier secret"
  if [[ "$service" != "notes-api" ]]; then  # uvicorn's access log records the URL of step 5, query string included (D42)
    ! grep -F -q -f "$tmp/query-secret.txt" "$tmp/service.log" || fail "step 10: the log of $service holds the query-string key"
  fi
done < "$tmp/services.txt"
pass "step 10: no service's log holds a secret part of a key or the verifier secret"

echo "ALL PASS"
