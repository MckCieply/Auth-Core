#!/usr/bin/env bash
# Real-network end-to-end check of spec 0023 (MCP authorization) on the stack of scripts/e2e-notes.sh: Auth-Core, PostgreSQL,
# Mailpit, the notes service with its /mcp, Caddy and the fake OpenID provider. Everything goes through the proxy at
# http://localhost:8088, as an MCP client and a browser would. The stack's configuration names that address (the issuer
# http://localhost:8088/auth, the resource http://localhost:8088/mcp, the consent URL http://localhost:8088/connect-agent), so it is
# fixed here.
#
# This script STARTS the stack itself (docker compose up -d --build) and leaves it running. What it checks, in order
# (SEED = the development seed user, the admin of the development company; the agent is this script):
#   1. The stack is up.
#   2. Discovery: /mcp without a token is 401 with the exact challenge; the protected resource metadata names the resource and the
#      issuer; the server metadata answers at its three addresses with the same issuer, the registration endpoint and S256.
#   3. SEED signs in (the confirmation window of spec 0012 opens) and adds a note.
#   4. A dynamic registration of a native client with a loopback redirect URI: 201, a 24-character id, auth method none.
#   5. Consent: authorize answers 302 to the consent URL with a handle and sets the request's binding cookie; the consent GET shows
#      the client and the resource; with the window ended, approve is 403 confirmation_required; after /auth/account/confirm it is
#      200 with redirect_to; loading redirect_to answers 302 to the redirect URI with code, state and iss.
#   6. The code is exchanged: 200, Bearer, 600 seconds, the scope, no-store, no cookie; the token's aud is the resource, it names the
#      client and the grant and carries no session claim.
#   7. MCP: server/discover names 2026-07-28 first and the tools capability; tools/call list_notes returns SEED's note.
#   8. A request to /mcp with Origin: http://evil.example is 403 forbidden_origin.
#   9. The agent token is the package's 401 at /api/notes; SEED's own token is 401 with the challenge at /mcp.
#  10. Without PKCE, and with an unregistered redirect URI, authorize ends at the consent URL with error=invalid_request and
#      error=invalid_redirect_uri, and never at the client.
#  11. The grant refreshes; SEED disconnects it (DELETE /auth/account/agents/<id>, 204); the next refresh is invalid_grant; the audit
#      row agent.grant_revoked names the grant with reason person.
#  12. A second consent for the same company and client: the first grant still refreshes until the new code is redeemed, then is
#      invalid_grant, and its agent.grant_revoked row says replaced.
#  13. `docker compose logs` of auth and notes-api hold no access token, refresh token, code or verifier of the run.
#
# Full sequence, from the repo root (a clean stack, as for scripts/e2e-notes.sh):
#   cp .env.example .env                  # then set real local values (git-ignored)
#   scripts/dev-keys.sh                   # dev signing/encryption keys into .secrets/ (git-ignored)
#   export COMPOSE_PROJECT_NAME=auth-core-notes
#   docker compose -f deploy/docker-compose.yml -f samples/notes-api/compose.yml -f tests/Auth.FakeOidc/compose.yml --env-file .env down -v
#   scripts/e2e-mcp.sh
#   docker compose -f deploy/docker-compose.yml -f samples/notes-api/compose.yml -f tests/Auth.FakeOidc/compose.yml --env-file .env down -v
#
# Reads AUTH_DEV_SEED_EMAIL, AUTH_DEV_SEED_PASSWORD, NOTES_DB_PASSWORD and AUTH_API_KEYS_VERIFIER_SECRET from the repo-root .env
# (parsed, never sourced). Needs: curl, Python 3 (standard library only; E2E_PYTHON names the interpreter, default python3), docker
# compose, and host ports 8088, 8080, 8025 and 8099 free. Takes about two minutes after the images are built. Exits non-zero on the
# first failure; prints "PASS <step>" per step.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
BASE_URL="http://localhost:8088"
ISSUER="$BASE_URL/auth"
RESOURCE="$BASE_URL/mcp"
CONSENT_URL="$BASE_URL/connect-agent"
METADATA_URL="$BASE_URL/.well-known/oauth-protected-resource/mcp"
REDIRECT="http://127.0.0.1:33418/callback"
VERSION="2026-07-28"
CHALLENGE="Bearer resource_metadata=\"$METADATA_URL\", scope=\"notes:read\""   # no token
REFUSED="Bearer error=\"invalid_token\", scope=\"notes:read\", resource_metadata=\"$METADATA_URL\""   # a token that was refused
PY="${E2E_PYTHON:-python3}"
export E2E_ISSUER="$ISSUER" E2E_RESOURCE="$RESOURCE" E2E_REDIRECT="$REDIRECT"
# deploy/docker-compose.yml names the project "auth-core", which every other stack of the clone uses; run apart from them
export COMPOSE_PROJECT_NAME="${COMPOSE_PROJECT_NAME:-auth-core-notes}"
[[ "$COMPOSE_PROJECT_NAME" != "auth-core" ]] || { echo "FAIL COMPOSE_PROJECT_NAME=auth-core is the development stack; use another name" >&2; exit 1; }
compose=(docker compose -f "$root/deploy/docker-compose.yml" -f "$root/samples/notes-api/compose.yml" -f "$root/tests/Auth.FakeOidc/compose.yml"
  --env-file "$root/.env")

tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
: > "$tmp/secrets.txt"   # every token, code, verifier, request handle and approval ticket of the run, one per line (grep -F -f reads it)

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

run="$RANDOM$RANDOM"
export E2E_SEED_EMAIL="$SEED_EMAIL" E2E_SEED_PASSWORD="$SEED_PASSWORD" E2E_NOTE_TEXT="note for the agent, run $run"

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

# form_call <path> <body-file>: POST of a form-encoded body through the proxy, as an OAuth client sends it; sets HTTP_CODE and BODY
form_call() {
  HTTP_CODE="$(curl -sS --max-time 20 -o "$tmp/body" -D "$tmp/hdr" -w '%{http_code}' -X POST \
    -H 'Content-Type: application/x-www-form-urlencoded' --data-binary "@$2" "$BASE_URL$1")"
  BODY="$(cat "$tmp/body")"
}

header() { # value of a response header of the last response, CR stripped (empty when absent)
  { grep -i "^$1:" "$tmp/hdr" || true; } | head -n1 | cut -d: -f2- | tr -d '\r' | sed 's/^ *//'
}

# A Windows python ends its lines with CR LF: the helpers below that print a value strip the CR.
# val <python-expression-of-d>: evaluates it against the JSON of $BODY. The expression is the script's own text: a value that came
# from the service under test is never put into it, it is read from os.environ.
val() { "$PY" -c 'import json,os,sys; d=json.load(sys.stdin); print(eval(sys.argv[1]))' "$1" <<< "$BODY" | tr -d '\r'; }

json_body() { # json_body <file> <python-expression>: writes the JSON of the expression, which may read os.environ
  "$PY" -c 'import json,os,sys; print(json.dumps(eval(sys.argv[1])))' "$2" > "$1"
}

form_body() { # form_body <file> <python-expression of a dict>: writes it form-encoded; the values may read os.environ
  "$PY" -c 'import os,sys,urllib.parse; sys.stdout.write(urllib.parse.urlencode(eval(sys.argv[1])))' "$2" > "$1"
}

UUID_PATTERN='^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'
uuid_or_fail() { # uuid_or_fail <what> <value>: a value of the service is used further on only when it is a UUID
  [[ "$2" =~ $UUID_PATTERN ]] || fail "$1 is not a UUID"
}

# jwt_payload <auth-header-file>: the payload of the bearer token in the file, as JSON (the token is never printed)
jwt_payload() {
  "$PY" -c '
import base64, json, sys
token = sys.stdin.read().split("Bearer ", 1)[1].strip().split(".")[1]
print(json.dumps(json.loads(base64.urlsafe_b64decode(token + "=" * (-len(token) % 4)))))
' < "$1" | tr -d '\r'
}

expect_status() { # expect_status <what> <code> [exact-body]
  [[ "$HTTP_CODE" == "$2" ]] || fail "$1: HTTP $HTTP_CODE, expected $2"
  if [[ $# -ge 3 ]]; then [[ "$BODY" == "$3" ]] || fail "$1: unexpected body"; fi
}

expect_eq() { [[ "$2" == "$3" ]] || fail "$1: got '$2', expected '$3'"; }

expect_unauthorized() { # a 401 of the package: an empty body and WWW-Authenticate: Bearer
  [[ "$HTTP_CODE" == "401" ]] || fail "$1: HTTP $HTTP_CODE, expected 401"
  [[ -z "$BODY" ]] || fail "$1: the body of a 401 must be empty"
  [[ "$(header www-authenticate)" == "Bearer" ]] || fail "$1: WWW-Authenticate must be Bearer"
}

expect_oauth_error() { # expect_oauth_error <what> <code> <error>: an OAuth error answer (the body may also hold error_description)
  [[ "$HTTP_CODE" == "$2" ]] || fail "$1: HTTP $HTTP_CODE, expected $2"
  expect_eq "$1" "$(val 'd["error"]')" "$3"
}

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

# --- the agent's side ------------------------------------------------------------------------------------------------

pkce() { # pkce: sets VERIFIER and CHALLENGE_S256 to a fresh pair; the verifier is kept for the log scan
  read -r VERIFIER CHALLENGE_S256 < <("$PY" -c '
import base64, hashlib, secrets
verifier = secrets.token_urlsafe(48)
print(verifier, base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).rstrip(b"=").decode())
' | tr -d '\r')
  printf '%s\n' "$VERIFIER" >> "$tmp/secrets.txt"
}

# authorize_url <python-expression of a dict>: prints $ISSUER/oauth/authorize?<the dict, form-encoded>
authorize_url() {
  "$PY" -c 'import os,sys,urllib.parse; print(os.environ["E2E_ISSUER"] + "/oauth/authorize?" + urllib.parse.urlencode(eval(sys.argv[1])))' "$1" | tr -d '\r'
}

# authorize <url> [header-file...]: loads the URL as the person's browser does; sets LOCATION, and BINDING to the
# "auth_ar_<label>=<value>" pair of the binding cookie the answer sets (empty when it sets none)
authorize() {
  call_url GET "$1" "" "${@:2}"
  LOCATION="$(header location)"
  BINDING="$({ grep -iE '^set-cookie:[[:space:]]*auth_ar_[a-z0-9]{8}=[^;]' "$tmp/hdr" || true; } | head -n1 | tr -d '\r' | cut -d: -f2- | sed 's/^ *//' | cut -d';' -f1)"
}

location_param() { # location_param <name>: the value of a query parameter of LOCATION (empty when absent)
  E2E_LOCATION="$LOCATION" "$PY" -c '
import os, sys, urllib.parse
print(urllib.parse.parse_qs(urllib.parse.urlsplit(os.environ["E2E_LOCATION"]).query).get(sys.argv[1], [""])[0])
' "$1" | tr -d '\r'
}

consent_headers() { # consent_headers: $tmp/consent.hdr, the Cookie line of the consent page's calls: SEED's auth_rt and the binding cookie
  printf 'Cookie: %s; %s\n' "$(sed 's/^Cookie: //' "$tmp/seed.cookie" | tr -d '\r')" "$BINDING" > "$tmp/consent.hdr"
}

confirm_seed() { # confirm_seed: opens SEED's confirmation window with the password (spec 0012)
  json_body "$tmp/confirm.json" "{'password': os.environ['E2E_SEED_PASSWORD']}"
  call POST /auth/account/confirm "$tmp/confirm.json" "$tmp/seed.auth" "$tmp/seed.cookie"
  expect_status "confirm of SEED" 204
}

# start_consent <what>: a fresh PKCE pair and state, authorize, the consent GET; sets HANDLE, BINDING, ORG, STATE and the exported
# E2E_VERIFIER
start_consent() {
  pkce
  export E2E_VERIFIER="$VERIFIER" E2E_CHALLENGE="$CHALLENGE_S256"
  STATE="state-$1-$run"
  export E2E_STATE="$STATE"
  authorize "$(authorize_url "{'response_type': 'code', 'client_id': os.environ['E2E_CLIENT'], 'redirect_uri': os.environ['E2E_REDIRECT'],
    'code_challenge': os.environ['E2E_CHALLENGE'], 'code_challenge_method': 'S256', 'state': os.environ['E2E_STATE'],
    'resource': os.environ['E2E_RESOURCE'], 'scope': 'notes:read'}")"
  expect_status "$1: authorize" 302
  [[ "$LOCATION" =~ ^http://localhost:8088/connect-agent\?request=[A-Za-z0-9_-]{43}$ ]] || fail "$1: authorize did not answer the consent URL with a handle"
  HANDLE="${LOCATION##*request=}"
  printf '%s\n' "$HANDLE" >> "$tmp/secrets.txt"   # the spec: the handle is never logged
  [[ -n "$BINDING" ]] || fail "$1: authorize set no auth_ar_ binding cookie"
  consent_headers
  call GET "/auth/oauth/requests/$HANDLE" "" "$tmp/seed.auth" "$tmp/consent.hdr"
  expect_status "$1: consent GET" 200
  expect_eq "$1: the request's client" "$(val 'd["client"]["id"]')" "$E2E_CLIENT"
  expect_eq "$1: the request's resource" "$(val 'd["resource"]')" "$RESOURCE"
  expect_eq "$1: the client is local" "$(val 'd["client"]["local"]')" "True"
  ORG="$(val '[c["org_id"] for c in d["companies"] if c["current"]][0]')"
  uuid_or_fail "$1: the current company" "$ORG"
  export E2E_ORG="$ORG"
}

approve() { # approve <what> <expected-status>: POST approve for HANDLE with notes:read in ORG; sets REDIRECT_TO on 200
  json_body "$tmp/approve.json" "{'org_id': os.environ['E2E_ORG'], 'permissions': ['notes:read']}"
  call POST "/auth/oauth/requests/$HANDLE/approve" "$tmp/approve.json" "$tmp/seed.auth" "$tmp/consent.hdr"
  [[ "$HTTP_CODE" == "$2" ]] || fail "$1: approve answered HTTP $HTTP_CODE, expected $2"
  if [[ "$2" == "200" ]]; then
    REDIRECT_TO="$(val 'd["redirect_to"]')"
    [[ "$REDIRECT_TO" == "$ISSUER/oauth/authorize?"* ]] || fail "$1: redirect_to is not the issuer's authorize address"
    local ticket
    ticket="$(E2E_URL="$REDIRECT_TO" "$PY" -c 'import os,urllib.parse; print(urllib.parse.parse_qs(urllib.parse.urlsplit(os.environ["E2E_URL"]).query)["approval"][0])' | tr -d '\r')"
    [[ -n "$ticket" ]] || fail "$1: redirect_to has no approval ticket"
    printf '%s\n' "$ticket" >> "$tmp/secrets.txt"
  fi
}

finish_consent() { # finish_consent <what>: loads redirect_to with the binding cookie; checks the answer at the redirect URI; sets CODE
  printf 'Cookie: %s\n' "$BINDING" > "$tmp/binding.hdr"
  authorize "$REDIRECT_TO" "$tmp/binding.hdr"
  expect_status "$1: redirect_to" 302
  [[ "$LOCATION" == "$REDIRECT?"* ]] || fail "$1: redirect_to did not answer the client's redirect URI"
  expect_eq "$1: state" "$(location_param state)" "$STATE"
  expect_eq "$1: iss" "$(location_param iss)" "$ISSUER"
  CODE="$(location_param code)"
  [[ -n "$CODE" ]] || fail "$1: no code at the redirect URI"
  printf '%s\n' "$CODE" >> "$tmp/secrets.txt"
}

keep_tokens() { # keep_tokens <name>: from a 200 of the token endpoint, $tmp/<name>.agent (the bearer header) and E2E_REFRESH_<name>
  local access refresh
  access="$(val 'd["access_token"]')"
  refresh="$(val 'd["refresh_token"]')"
  [[ -n "$access" && -n "$refresh" ]] || fail "$1: the token answer lacks a token"
  printf 'Authorization: Bearer %s\n' "$access" > "$tmp/$1.agent"
  printf '%s\n%s\n' "$access" "$refresh" >> "$tmp/secrets.txt"
  export "E2E_REFRESH_$1=$refresh"
}

redeem() { # redeem <name>: exchanges CODE with E2E_VERIFIER; checks the answer's shape; keeps the tokens as <name>
  export E2E_CODE="$CODE"
  form_body "$tmp/redeem.form" "{'grant_type': 'authorization_code', 'code': os.environ['E2E_CODE'],
    'code_verifier': os.environ['E2E_VERIFIER'], 'redirect_uri': os.environ['E2E_REDIRECT'], 'client_id': os.environ['E2E_CLIENT'],
    'resource': os.environ['E2E_RESOURCE']}"
  form_call /auth/oauth/token "$tmp/redeem.form"
  expect_status "$1: code exchange" 200
  expect_eq "$1: token_type" "$(val 'd["token_type"]')" "Bearer"
  expect_eq "$1: expires_in" "$(val 'd["expires_in"]')" "600"
  expect_eq "$1: scope" "$(val 'd["scope"]')" "notes:read"
  expect_eq "$1: the answer's fields" "$(val 'sorted(d)')" "['access_token', 'expires_in', 'refresh_token', 'scope', 'token_type']"
  [[ "$(header cache-control)" == *no-store* ]] || fail "$1: the token answer is not no-store"
  [[ -z "$(header set-cookie)" ]] || fail "$1: the token answer sets a cookie"
  keep_tokens "$1"
}

refresh() { # refresh <name>: POST refresh_token with E2E_REFRESH_<name>; leaves the answer in HTTP_CODE and BODY
  form_body "$tmp/refresh.form" "{'grant_type': 'refresh_token', 'refresh_token': os.environ['E2E_REFRESH_$1'],
    'client_id': os.environ['E2E_CLIENT']}"
  form_call /auth/oauth/token "$tmp/refresh.form"
}

# mcp <method> <tool-name|""> <params-python-expression> [header-file...]: POST /mcp as an MCP client of revision 2026-07-28
mcp() {
  json_body "$tmp/mcp.json" "{'jsonrpc': '2.0', 'id': 1, 'method': '$1',
    'params': {**($3), '_meta': {'io.modelcontextprotocol/protocolVersion': '$VERSION'}}}"
  {
    printf 'MCP-Protocol-Version: %s\n' "$VERSION"
    printf 'Mcp-Method: %s\n' "$1"
    if [[ -n "$2" ]]; then printf 'Mcp-Name: %s\n' "$2"; fi
  } > "$tmp/mcp.hdr"
  call POST /mcp "$tmp/mcp.json" "$tmp/mcp.hdr" "${@:4}"
}

grant_of() { # grant_of <name>: the grant_id claim of <name>'s access token, checked to be a UUID
  local grant
  grant="$(jwt_payload "$tmp/$1.agent" | "$PY" -c 'import json,sys; print(json.load(sys.stdin)["grant_id"])' | tr -d '\r')"
  uuid_or_fail "$1: grant_id" "$grant"
  printf '%s' "$grant"
}

revoked_reason() { # revoked_reason <grant-id>: the reason of the grant's agent.grant_revoked rows (one line each)
  sql "select details->>'reason' from audit_events where kind = 'agent.grant_revoked' and details->>'grant_id' = '$1'"
}

# --- 1 ---------------------------------------------------------------------------------------------------------------
"${compose[@]}" up -d --build
wait_ok "$BASE_URL/auth/health" 120 || fail "Auth-Core is not healthy through the proxy"
wait_ok "$BASE_URL/api/health" 60 || fail "the notes service is not healthy through the proxy"
call GET /auth/health
expect_status "health" 200 "Healthy"
pass "1 the stack is up"

# --- 2 ---------------------------------------------------------------------------------------------------------------
mcp tools/list "" "{}"
expect_status "/mcp without a token" 401 ""
expect_eq "the challenge" "$(header www-authenticate)" "$CHALLENGE"
call_url GET "$METADATA_URL"
expect_status "protected resource metadata" 200
expect_eq "its resource" "$(val 'd["resource"]')" "$RESOURCE"
expect_eq "its authorization servers" "$(val 'd["authorization_servers"]')" "['$ISSUER']"
for address in /.well-known/oauth-authorization-server/auth /.well-known/openid-configuration/auth /auth/.well-known/openid-configuration; do
  call GET "$address"
  expect_status "server metadata at $address" 200
  expect_eq "issuer at $address" "$(val 'd["issuer"]')" "$ISSUER"
  expect_eq "registration_endpoint at $address" "$(val 'd["registration_endpoint"]')" "$ISSUER/oauth/register"
  expect_eq "authorization_endpoint at $address" "$(val 'd["authorization_endpoint"]')" "$ISSUER/oauth/authorize"
  expect_eq "token_endpoint at $address" "$(val 'd["token_endpoint"]')" "$ISSUER/oauth/token"
  expect_eq "PKCE methods at $address" "$(val 'd["code_challenge_methods_supported"]')" "['S256']"
done
pass "2 discovery: the challenge, the resource metadata, the server metadata at three addresses"

# --- 3 ---------------------------------------------------------------------------------------------------------------
login seed E2E_SEED_EMAIL E2E_SEED_PASSWORD
json_body "$tmp/note.json" "{'text': os.environ['E2E_NOTE_TEXT']}"
call POST /api/notes "$tmp/note.json" "$tmp/seed.auth"
expect_status "SEED adds a note" 201
pass "3 SEED signed in and added a note"

# --- 4 ---------------------------------------------------------------------------------------------------------------
json_body "$tmp/register.json" "{'client_name': 'e2e agent $run', 'redirect_uris': [os.environ['E2E_REDIRECT']], 'application_type': 'native'}"
call POST /auth/oauth/register "$tmp/register.json"
expect_status "registration" 201
E2E_CLIENT="$(val 'd["client_id"]')"
[[ "$E2E_CLIENT" =~ ^[a-z0-9]{24}$ ]] || fail "the client id is not 24 characters of a-z0-9"
export E2E_CLIENT
expect_eq "token_endpoint_auth_method" "$(val 'd["token_endpoint_auth_method"]')" "none"
pass "4 a dynamic registration"

# --- 5 ---------------------------------------------------------------------------------------------------------------
start_consent first
call POST /auth/testing/end-confirmation "" "$tmp/seed.auth" "$tmp/seed.cookie"
expect_status "end of the confirmation window" 204
approve "first, outside the window" 403
expect_eq "approve outside the window" "$(val 'd["error"]')" "confirmation_required"
confirm_seed
approve "first" 200
finish_consent first
pass "5 consent: authorize, the consent GET, confirmation_required, confirm, approve, the code at the redirect URI"

# --- 6 ---------------------------------------------------------------------------------------------------------------
redeem g1
claims="$(jwt_payload "$tmp/g1.agent")"
expect_eq "the token's audience" "$(BODY="$claims" val 'd["aud"] if isinstance(d["aud"], str) else d["aud"][0]')" "$RESOURCE"
expect_eq "the token's audiences" "$(BODY="$claims" val '[d["aud"]] if isinstance(d["aud"], str) else d["aud"]')" "['$RESOURCE']"
expect_eq "the token's client" "$(BODY="$claims" val 'd["client_id"]')" "$E2E_CLIENT"
expect_eq "no session claim" "$(BODY="$claims" val '[k for k in d if k.startswith("session_")]')" "[]"
GRANT1="$(grant_of g1)"
pass "6 the code exchange: the answer's shape and the token's claims"

# --- 7 ---------------------------------------------------------------------------------------------------------------
mcp server/discover "" "{}" "$tmp/g1.agent"
expect_status "server/discover" 200
expect_eq "the first supported version" "$(val 'd["result"]["supportedVersions"][0]')" "$VERSION"
expect_eq "the tools capability" "$(val '"tools" in d["result"]["capabilities"]')" "True"
mcp tools/call list_notes "{'name': 'list_notes', 'arguments': {}}" "$tmp/g1.agent"
expect_status "tools/call list_notes" 200
expect_eq "SEED's note through the agent" "$(val 'os.environ["E2E_NOTE_TEXT"] in [n["text"] for n in d["result"]["structuredContent"]["notes"]]')" "True"
pass "7 MCP: server/discover and list_notes with the agent's token"

# --- 8 ---------------------------------------------------------------------------------------------------------------
printf 'Origin: http://evil.example\n' > "$tmp/evil.hdr"
mcp tools/list "" "{}" "$tmp/g1.agent" "$tmp/evil.hdr"
expect_status "a foreign Origin" 403 '{"error":"forbidden_origin"}'
[[ -z "$(header access-control-allow-origin)" ]] || fail "a foreign Origin got CORS headers"
pass "8 a foreign Origin is refused"

# --- 9 ---------------------------------------------------------------------------------------------------------------
call GET /api/notes "" "$tmp/g1.agent"
expect_unauthorized "the agent's token at /api/notes"
mcp tools/list "" "{}" "$tmp/seed.auth"
expect_status "SEED's token at /mcp" 401
expect_eq "the challenge for SEED's token" "$(header www-authenticate)" "$REFUSED"
pass "9 audiences: the agent's token is refused at /api, the person's at /mcp"

# --- 10 --------------------------------------------------------------------------------------------------------------
pkce
export E2E_CHALLENGE="$CHALLENGE_S256"
authorize "$(authorize_url "{'response_type': 'code', 'client_id': os.environ['E2E_CLIENT'], 'redirect_uri': os.environ['E2E_REDIRECT'],
  'state': 'no-pkce', 'resource': os.environ['E2E_RESOURCE']}")"
expect_status "authorize without PKCE" 302
[[ "$LOCATION" == "$CONSENT_URL?"* ]] || fail "authorize without PKCE did not end at the consent URL"
expect_eq "the error without PKCE" "$(location_param error)" "invalid_request"
authorize "$(authorize_url "{'response_type': 'code', 'client_id': os.environ['E2E_CLIENT'], 'redirect_uri': 'http://127.0.0.1:33418/other',
  'code_challenge': os.environ['E2E_CHALLENGE'], 'code_challenge_method': 'S256', 'state': 'wrong-redirect',
  'resource': os.environ['E2E_RESOURCE']}")"
expect_status "authorize with an unregistered redirect URI" 302
[[ "$LOCATION" == "$CONSENT_URL?"* ]] || fail "an unregistered redirect URI did not end at the consent URL"
expect_eq "the error for an unregistered redirect URI" "$(location_param error)" "invalid_redirect_uri"
pass "10 broken requests end at the consent URL, never at the client"

# --- 11 --------------------------------------------------------------------------------------------------------------
refresh g1
expect_status "refresh of g1" 200
keep_tokens g1
call GET /auth/account/agents "" "$tmp/seed.auth"
expect_status "SEED's agent list" 200
expect_eq "g1 in SEED's list" "$(val '[a["id"] for a in d["agents"] if a["client"]["id"] == os.environ["E2E_CLIENT"]]')" "['$GRANT1']"
call DELETE "/auth/account/agents/$GRANT1" "" "$tmp/seed.auth"
expect_status "SEED disconnects g1" 204
refresh g1
expect_oauth_error "refresh of g1 after the disconnect" 400 invalid_grant
expect_eq "the audit row of g1" "$(revoked_reason "$GRANT1")" "person"
pass "11 refresh, disconnect, refresh refused; agent.grant_revoked with reason person"

# --- 12 --------------------------------------------------------------------------------------------------------------
confirm_seed
start_consent second
approve "second" 200
finish_consent second
redeem g2
GRANT2="$(grant_of g2)"
start_consent third
approve "third" 200
finish_consent third
refresh g2
expect_status "refresh of g2 before the new code is redeemed" 200
keep_tokens g2
redeem g3
refresh g2
expect_oauth_error "refresh of g2 after the new code is redeemed" 400 invalid_grant
expect_eq "the audit row of g2" "$(revoked_reason "$GRANT2")" "replaced"
pass "12 a new consent replaces the grant only when its code is redeemed"

# --- 13 --------------------------------------------------------------------------------------------------------------
"${compose[@]}" logs --no-color auth notes-api > "$tmp/logs.txt" || fail "docker compose logs failed"
# The scan proves something only if the logs are there and cover this run: the host's start line, uvicorn's start line, and the
# Information line of this run's registration (Decision 18), which names the client id.
[[ -s "$tmp/logs.txt" ]] || fail "the service logs are empty"
grep -F -q "Application started" "$tmp/logs.txt" || fail "the auth log has no start line"
grep -F -q "Application startup complete" "$tmp/logs.txt" || fail "the notes-api log has no start line"
grep -F -q "$E2E_CLIENT" "$tmp/logs.txt" || fail "the auth log does not name this run's client: the logs do not cover the run"
[[ "$(grep -c . "$tmp/secrets.txt")" -ge 5 ]] || fail "the secrets list is too short to mean anything"
# An empty pattern in grep -F -f matches every line: an empty value means a step lost its secret, so say that instead.
! grep -q -x "" "$tmp/secrets.txt" || fail "a value in the secrets list is empty: a step did not capture its token, code or handle"
if grep -F -q -f "$tmp/secrets.txt" "$tmp/logs.txt"; then fail "a token, code, verifier, handle or approval ticket of the run is in the service logs"; fi
pass "13 the logs of auth and notes-api hold no token, code, verifier, handle or approval ticket of the run"

echo "e2e-mcp: all steps passed"
