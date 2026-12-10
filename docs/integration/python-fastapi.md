# Connecting a Python (FastAPI) product to Auth-Core

This guide takes a FastAPI backend from "no login" to "each user sees and does only what their company and role allow",
in eight steps. It points at a small working product in this repository, the **notes** sample in
[`samples/notes-api/`](../../samples/notes-api/), and every file it names exists there: when a step is unclear, read the
file.

What you get: your backend trusts Auth-Core's access tokens with a few lines of code, knows the company (`org_id`) and
the permissions of every caller, and never calls Auth-Core to find out. Users log in, refresh and manage their company
through Auth-Core's own API ([spec 0005](../superpowers/specs/0005-tenancy-and-rbac.md)); your product only checks tokens.

Needs: Python 3.12, FastAPI 0.142 or newer, PostgreSQL (for the data steps), Docker with Compose (for the stack).

## 1. Install the package at a tag

The package is `auth-core-fastapi` (import name `auth_core_fastapi`). It is installed from this repository at a tag;
its only dependencies are FastAPI and `PyJWT[crypto]`. In your `requirements.txt` or `pyproject.toml`:

```
auth-core-fastapi @ git+https://github.com/MckCieply/Auth-Core@python-v0.3.0#subdirectory=clients/python
```

Pin the tag: the package is versioned with the token contract. A git tag can be moved, so for production pin the install
to the commit the tag points at (`@<40-character commit SHA>` in place of the tag name). The sample's
[`requirements.txt`](../../samples/notes-api/requirements.txt) lists the rest of its dependencies at exact versions (all
of them, not only the ones it asks for) and [`Dockerfile`](../../samples/notes-api/Dockerfile) installs the package from the
clone (`clients/python`) instead of a tag, so that the sample builds from one clone with no GitHub. The image installs
[`requirements-image.txt`](../../samples/notes-api/requirements-image.txt), the same versions with the hash of each file
(`pip install --require-hashes`): a product that builds an image can do the same. The build tool of the package is pinned and hashed the same way
([`requirements-build.txt`](../../samples/notes-api/requirements-build.txt)), and the package is built from it with `--no-build-isolation`.

## 2. Write your `auth.yaml`

The manifest tells Auth-Core which permissions your product checks and which roles every new company starts with. The
sample's is [`samples/notes-api/auth.yaml`](../../samples/notes-api/auth.yaml):

```yaml
permissions: [notes:read, notes:write]
signup: self-service
default_roles:
  admin:  ["*"]
  user:   [notes:read, notes:write]
  viewer: [notes:read]
```

- `permissions` are the strings your code passes to `require_permission`. Name them `resource:action`.
- `members:manage`, `roles:manage`, `org:manage` and `org:delete` (and, while `api_keys` is on, `keys:manage`) are built in: they guard Auth-Core's company API, so you do
  not list them, but a role may hold them. `"*"` stands for every permission of the catalog (so the admin holds `org:delete`,
  which lets them delete the whole company).
- At least one default role must hold `members:manage` or `"*"`, so that the first admin of a company can manage it.
- `signup` is optional. `self-service` lets a visitor start a company of their own: they become its first admin, with the first default role that holds `"*"`
  (else the first that holds `members:manage`). It also needs the address of your frontend's completion screen
  (`Auth:App:FrontendUrls:CompleteSignup`; [the Angular guide](angular.md), step 4, and [the deployment guide](../deployment/vps.md)). The default,
  `invite-only`, means the operator makes the companies.
- `private` is optional (spec 0010). `private: {signup: self-service, permissions: [notes:read, notes:write]}` lets a private person sign up alone,
  into a hidden space of their own, and gives the private role of every such space the listed permissions. They must be in the catalog;
  `members:manage`, `roles:manage`, `org:manage`, `org:delete`, `keys:manage` (while `api_keys` is on) and `*` are refused, and so is any other key in the block (the manifest is then
  invalid: the last valid one stays active and `/auth/health` says `Degraded`). The permissions are read from the active manifest at every login
  and refresh, so a change reaches every private account at its next refresh; a manifest that drops the block leaves the private accounts
  signing in with `permissions: []`. It needs the same completion address as `signup`.
- Auth-Core reads the file at startup (`Auth__Manifest__Path`; the overlay of step 6 mounts it). A broken file never stops
  the service: the last valid manifest stays active and `/auth/health` says `Degraded`.
- The default roles are **copied** when a company is created. Changing the manifest later changes the catalog and the
  default roles of companies created afterwards; a company's own roles stay its own.

## 3. Configure the package

Three values, all from your environment ([`samples/notes-api/src/notes_api/settings.py`](../../samples/notes-api/src/notes_api/settings.py)):

| Value | Meaning |
| --- | --- |
| `issuer` | Must equal the `iss` of the tokens: Auth-Core's `Auth:Tokens:Issuer`, the origin your users see plus `/auth`, for example `https://app.example.com/auth` |
| `audience` | Must equal the `aud`: Auth-Core's `Auth:Tokens:Audience` |
| `jwks_url` | Optional. Where the signing keys are fetched. Defaults to `issuer` + `/.well-known/jwks.json`. A backend that reaches Auth-Core over an internal network sets it, for example `http://auth:8080/auth/.well-known/jwks.json` |

Create one object when the application starts, and let it answer for the dependencies
([`samples/notes-api/src/notes_api/app.py`](../../samples/notes-api/src/notes_api/app.py)):

```python
from auth_core_fastapi import AuthCore

auth = AuthCore(issuer=settings.auth_issuer, audience=settings.auth_audience, jwks_url=settings.auth_jwks_url)
auth.install(app)  # makes the 401, 403 and 503 of the dependencies the responses described in step 4
```

`auth.install(app)` covers only the app it is called on: call it on each mounted sub-app (`app.mount(...)`) whose endpoints
use the dependencies.

Creating the object makes **no network call**: your product starts even while Auth-Core is down. The keys are fetched on
first use, kept in memory, fetched again after 5 minutes, and at once (but at most every 10 seconds) when a token names
a key the package does not know, which is how a key rotation reaches you. If a fetch fails the package keeps the keys it
holds, so tokens signed by known keys keep working while Auth-Core is down, for at most 24 hours after the last fetch that
worked; after that the answer is the `503` of step 8 until a fetch works.

**Use HTTPS, or an address on a network you trust, for `jwks_url`.** Whoever controls that address controls which tokens
your product accepts. The URL is fetched without proxies (the proxy environment variables are ignored) and without
following redirects, so a proxy or a redirect cannot stand in for it.

## 4. Guard your endpoints

Two FastAPI dependencies, each giving a `Principal` (`sub`, `org_id`, `roles` as a tuple, `permissions` as a frozenset, and `org_kind`, `"organization"` or `"personal"`):

```python
from fastapi import Depends
from auth_core_fastapi import Principal

# `app` and `auth` are the objects of step 3
@app.get("/api/me")
def me(user: Principal = Depends(auth.current_user)): ...

@app.post("/api/notes")
def add(user: Principal = Depends(auth.require_permission("notes:write"))): ...
```

`require_permission` checks the token's `permissions` and nothing else; it never calls Auth-Core. Declare endpoints that
touch a database or the network as plain `def`: FastAPI then runs them in its thread pool, as it does the package's own
dependencies (the key fetch blocks a thread, never the event loop). If an endpoint must be `async def`, hand its blocking
work to `fastapi.concurrency.run_in_threadpool`, as the sample's `add_note` does.

The package answers for you:

| Situation | Response |
| --- | --- |
| No token, a malformed header, or an invalid token | `401`, empty body, `WWW-Authenticate: Bearer` |
| A valid token without the permission | `403 {"error":"forbidden"}` |
| The key of the token is not known and Auth-Core cannot be reached | `503 {"error":"auth_unavailable"}` |

A token is valid when it has exactly one `Authorization: Bearer <token>` header, is signed with RS256 by a key of the
instance (the header says `typ: at+jwt` and a `kid`), has the configured `iss` and `aud`, has not expired, and carries a
`sub` and an `org_id` (non-empty strings) and `roles` and `permissions` (arrays of strings). No other algorithm is
accepted. A clock skew of 5 minutes is allowed, the same as Auth-Core allows itself.

`org_kind` (spec 0010) may be absent: a token issued before spec 0010 is a company member's and reads as `"organization"`. When it is
there it must be `"organization"` or `"personal"`; anything else is a `401`. `Principal.org_kind` is in the package released with `v0.2.0`;
`python-v0.1.1` has no `org_kind`; `python-v0.2.0` has it.

A token is trusted for its lifetime (10 minutes, plus the skew). A member who is demoted or removed keeps what the token
says at your endpoints until it expires; the next refresh gives the new permissions. Auth-Core's own company API reads the
database on every call and does not have this delay.

The package never logs a token or a claim value. A rejected token is logged at debug level, by reason only
(`logging.getLogger("auth_core_fastapi")`).

### Testing your endpoints

Generate an RSA key in the test, sign tokens with it, and give the package a key cache that serves its public half, so
that no network and no Auth-Core is needed ([`samples/notes-api/tests/conftest.py`](../../samples/notes-api/tests/conftest.py) of the sample):

```python
from auth_core_fastapi import AuthCore, JwksCache

cache = JwksCache(jwks_url, fetch=lambda url, timeout: {"keys": [public_jwk]})
auth = AuthCore(issuer, audience, jwks_url, jwks_cache=cache)
```

Tokens must carry `typ: at+jwt` and a `kid` in their header, and `iss`, `aud`, `sub`, `org_id`, `roles`, `permissions`,
`iat` and `exp` in their claims.

## 5. Every table a company owns gets `org_id`, and every query filters by it

Add a non-null, indexed `org_id` (UUID) to each table that belongs to a company, in a migration
([`migrations/versions/0001_create_notes.py`](../../samples/notes-api/migrations/versions/0001_create_notes.py), applied at
startup by [`samples/notes-api/src/notes_api/db.py`](../../samples/notes-api/src/notes_api/db.py)). Then follow three rules, as
[`samples/notes-api/src/notes_api/app.py`](../../samples/notes-api/src/notes_api/app.py) does:

1. **The company is always the token's `org_id`.** Never read a company id from a path, a query string or a body: a
   request that cannot name a company cannot reach another company's rows. `org_id` is the company the person works in
   now (spec 0015): a person may belong to several companies and switch between them, so two requests of one person can
   carry different `org_id` values, each token naming exactly one company. Read it from every token and keep no company
   in your own session.
2. **Every query is filtered by it**: reads, updates, deletes, and the lookup by id (`WHERE org_id = :org AND id = :id`).
   A row of another company is answered exactly as a row that does not exist (`404`), so ids reveal nothing.
3. **Writes set it from the token**, whatever the body says. Unique constraints that should hold per company include
   `org_id`.

The sample's list endpoint returns every note of the company with no paging. A real product should page its lists. The sample's
[README](../../samples/notes-api/README.md) walks through these rules with several companies per account, and names the tests that show them.

A product that **already has data** takes one more step, because the old rows belong to nobody yet. Create the first
company with the CLI (step 7), which prints its id, and give that id to the migration that adds the column, so that the
column is added, filled and made `NOT NULL` in the same migration (PostgreSQL):

```python
import os

import sqlalchemy as sa
from alembic import op


def upgrade() -> None:
    first_company = os.environ["FIRST_COMPANY_ID"]  # printed by `admin create-org`
    op.add_column("reports", sa.Column("org_id", sa.Uuid(), nullable=True))
    op.execute(sa.text("UPDATE reports SET org_id = CAST(:org AS uuid)").bindparams(org=first_company))
    op.alter_column("reports", "org_id", nullable=False)
    op.create_index("ix_reports_org_id", "reports", ["org_id"])
```

The sample requires a token from its first migration and has no "no login" mode; the package does not provide one either.
A product that has to keep running both ways decides that itself.

## 6. Add Auth-Core and the proxy to your compose

Your browser talks to **one origin**: `/auth` goes to Auth-Core and `/api` to your backend, behind one proxy
([ADR 0004](../adr/0004-same-origin-cookie-refresh.md): the refresh cookie has `Path=/auth` and is `SameSite=Strict`).
The sample does this with a compose overlay on top of the repository's development stack,
[`samples/notes-api/compose.yml`](../../samples/notes-api/compose.yml), and a 24-line proxy file,
[`samples/notes-api/Caddyfile`](../../samples/notes-api/Caddyfile):

```
docker compose -f deploy/docker-compose.yml -f samples/notes-api/compose.yml -f tests/Auth.FakeOidc/compose.yml --env-file .env up -d --build
```

The last file is the fake Google and Microsoft of the repository's end-to-end checks (development only). The sample's manifest lists both
providers, and the fake supplies their keys so that `/auth/health` says `Healthy`. Without it the stack starts the same, but the health says
`Degraded` and the start logs a warning that names the missing Google and Microsoft keys.

What the overlay does, and what yours must do:

- **A proxy** (Caddy) on one port, routing `/auth/*` to Auth-Core and `/api/*` to your backend. Your backend publishes
  no port and is reachable only through the proxy. Auth-Core's own port is published on the loopback interface, for
  development only; in production only the proxy faces the network.
- **The proxy has a fixed address on its network, and Auth-Core trusts only that address.** The overlay gives the proxy one
  (`ipv4_address` in a network with a fixed subnet) and tells Auth-Core to trust that address and no other:
  `Auth__Proxy__KnownProxies__0: <ip>`, or `Auth__Proxy__KnownNetworks__0: <ip>/32` as the overlay does. Without it Auth-Core reads no forwarded
  header: every user behind the proxy shares one set of rate limits, and the audit log records only the proxy's address.
- **Auth-Core's issuer is the origin the browser uses** (`Auth__Tokens__Issuer: http://localhost:8088/auth` in the
  overlay), and its audience is yours (`Auth__Tokens__Audience`). The backend gets the same two values and fetches the keys
  over the internal network (`AUTH_JWKS_URL: http://auth:8080/auth/.well-known/jwks.json`).
- **Your manifest** is mounted into Auth-Core at `/etc/auth-core/auth.yaml`.
- **Your database**: a database and a login of its own on the PostgreSQL server of the stack. An init script of the
  `postgres` image runs on a fresh volume only, so the overlay uses a one-shot `notes-db-init` service that is safe to run
  again and again: it creates the login and the database when they are missing and sets the password again otherwise.
- **Your backend starts after the database exists**, and applies its migrations itself at startup.

The overlay is for development: plain HTTP, ports on the loopback interface only. A deployment needs HTTPS at the proxy
(the refresh cookie is `Secure`), and real secrets in place of the `.env` of the development stack.

## 7. Create the first company and invite its admin

Companies are made by the operator, with a command of Auth-Core's own binary, run from its image
([spec 0005](../superpowers/specs/0005-tenancy-and-rbac.md)):

```bash
auth() { docker compose -f deploy/docker-compose.yml -f samples/notes-api/compose.yml --env-file .env run --rm -T --no-deps auth admin "$@"; }
auth create-org --name "Acme"                                   # prints the company id
auth invite --org <company-id> --email boss@acme.test --role admin
```

The invitation is mailed (in development, to the mail catcher at `http://localhost:8025`) at the server's next poll,
within a minute. The mail links to the screen of your frontend that accepts it; accepting sets the person's password and
makes them the company's admin. From then on the admin invites, re-roles and removes members and defines roles through
`/auth/org/...`, with no operator. [`scripts/e2e-notes.sh`](../../scripts/e2e-notes.sh) does all of this, its steps 3 to 5: the
operator's part (create the company, invite its first admin) with the CLI, the rest over HTTP.

## 8. What your frontend must handle

| Answer | Where from | What to do |
| --- | --- | --- |
| `401` | your backend | `POST /auth/refresh` (the cookie goes along by itself) and retry once. If the refresh is a `401` too, show the login screen. |
| `403 {"error":"forbidden"}` | your backend | The user has no access to this: show "no access". Do not refresh. |
| `503 {"error":"auth_unavailable"}` | your backend | Auth-Core cannot be reached and the backend holds no key for the token. Show "try again shortly" and keep the user signed in; do not log them out. |
| `503 {"error":"database_unavailable"}` | your backend (the sample answers it when its own database does not answer, or has no free connection) | The data cannot be read or written just now; the user's sign-in is fine. Show "try again shortly" and retry after a moment; do not refresh the token and do not log them out. |
| `403 {"error":"permissions_changed"}` | Auth-Core's company API (`/auth/org/...`) | The token still claims a permission the database no longer grants. Refresh and retry once. |

Your backend never answers `permissions_changed`: it does not read the database.

Several companies (spec 0015): after `POST /auth/switch` (or a refresh that finds the session in another company because
another tab switched), the next token carries another `org_id` and your backend answers with that company's rows, so the
frontend must reload what it shows when `org_id` changes ([Angular guide](angular.md), "Several companies"). Your backend needs
no change. A person removed from a company is signed out only on the devices that work in that company, at their next
refresh; the access token they already hold works at your endpoints until it expires.

Creating a company (spec 0016): when the manifest says `org_creation: self-service`, `GET /auth/options` answers `org_creation`
`self-service` and your frontend offers "New company" ([Angular guide](angular.md), "Creating another company"): `POST /auth/orgs` makes the
company with the person as its first admin, and the frontend calls `POST /auth/switch` to go into it. Your backend needs no change: the
next token carries the new `org_id`, and your filter by `org_id` finds no rows yet, so the company's data starts empty. An account that is
still a member of a company cannot delete itself (`DELETE /auth/account` answers `403 company_member`); your own data-deletion endpoint is
called first, so have the frontend read `GET /auth/orgs` and stop when a company is listed, as the sample does, before it calls your endpoint.

A person who signs in with Google or Microsoft (spec 0011) gets exactly the access token a password sign-in gives: nothing changes for your
backend or for this package.

## Private accounts and a person's data (spec 0010)

A private account (`user.org_kind == "personal"`) has a space of its own, its `org_id`, which nobody else joins: filter by `org_id` as for a
company, and give it what your manifest's `private.permissions` grant. Before such a person deletes their account (`DELETE /auth/account`,
which your frontend calls), your frontend calls an endpoint of yours that deletes everything under the token's `org_id`: Auth-Core does not
tell your backend. The sample's, reduced ([`app.py`](../../samples/notes-api/src/notes_api/app.py)):

```python
@app.delete("/api/me", status_code=204)
def delete_my_data(user: Principal = Depends(auth.current_user)):
    if user.org_kind != "personal":
        return JSONResponse({"error": "forbidden"}, status_code=403)   # a company's data belongs to the company
    with Session(engine) as session:
        session.execute(delete(Note).where(Note.org_id == uuid.UUID(user.org_id)))
        session.commit()
    return Response(status_code=204)
```

No permission is needed: a person may always delete their own data. Answer `204` also when there is nothing to delete.

- What your product's frontend shows is the same as for any other backend ([the Angular guide](angular.md), "Private accounts (spec 0010)" and the
  table of screens): the sign-up choice "Organization / Private person" when `GET /auth/options` says both are on, and for a private person the
  email alone, then the completion at the link with `kind` `private` and the password twice. An invitation to an address that already has an
  account (spec 0017) shows one line and one button when the preview says `has_account`; the button sends the token and no password, and the
  acceptance adds the company to the account without ending a session or touching the account's other companies or personal space.
- An admin who removes a member, or deletes the company, deletes the person's account only when that was the person's last space (spec 0015):
  a person who belongs to another company or space keeps the account. A team screen of your product should say so: "This person's account
  will be deleted." (when it is their last space; the sample's sentence does not distinguish).
- An invitation can add a company to a person who already has one, or a private account: your API sees it as a new `org_id` in that person's
  tokens, after a sign-in or a switch (`POST /auth/switch`); the tokens already issued keep the `org_id` they have. The acceptance no longer
  answers `409 private_account_exists`, and a private account that accepts keeps its personal space and the data in it. Only a client that
  sends `leave_private_account: true` on purpose moves the account into the company and deletes the personal space; then its data stays in your
  tables under an `org_id` no token will carry again, and Auth-Core has no deletion feed yet.
- Personal data after deletion: Auth-Core keeps its audit rows, with the account's id, address and client addresses, for 90 days by default on the
  legitimate interest of security, and backups until they are rotated ([threat model](../security/threat-model.md), "Account deletion and
  personal data"). Your product deletes its own data.

## API keys for programs (spec 0020)

A company's program (a script, a job, an MCP client) can call your API with an API key instead of a person's token, on
the routes you choose. The key comes from the operator ([`api-keys.md`](../operations/api-keys.md)); Auth-Core must have
keys turned on in its manifest. Your backend asks Auth-Core about each key it has not seen in the last 30 seconds
([ADR 0005](../adr/0005-api-keys-verified-by-introspection.md)); people's tokens are still checked offline.

**Configure.** Give the package the verifier secret (the value of Auth-Core's `AUTH_API_KEYS_VERIFIER_SECRET`) and
Auth-Core's internal address:

```python
auth = AuthCore(
    issuer=os.environ["AUTH_ISSUER"],
    audience=os.environ["AUTH_AUDIENCE"],
    key_verify_url=os.environ.get("AUTH_KEY_VERIFY_URL") or None,    # http://auth:8080/auth/keys/verify in compose
    key_verifier_secret=os.environ.get("AUTH_API_KEYS_VERIFIER_SECRET") or None,
)
```

Without `key_verifier_secret` no key is accepted anywhere. `key_verify_url` defaults to the issuer plus `/keys/verify`
(through the proxy); prefer the internal address. A `key_verify_url` without the secret is a `ValueError` when the
object is made, so a half configuration fails at start. `key_refusals_per_minute` (10) is the package's own refusal
limit per client address.

**Accept keys on a route** with `allow_keys=True`; every other route refuses a key with the `401` of a malformed token
and does not ask Auth-Core:

```python
@app.get("/api/notes")
def list_notes(caller: Principal = Depends(auth.require_permission("notes:read", allow_keys=True))):
    with Session(engine) as session:
        return session.scalars(select(Note).where(Note.org_id == uuid.UUID(caller.org_id))).all()
```

`auth.current_caller` is the dependency without a permission (a person or a key); `auth.current_user` stays people
only. For a key, `caller.is_key` is true, `caller.sub` and `caller.key_id` are the key id, `caller.org_id` is its
company, `caller.permissions` what the operator gave it (those still in the manifest), `caller.roles` is empty and
`caller.expires_at` is the key's expiry. Filter by `org_id` exactly as for a person (step 5). Keep the routes that act
for a person (deleting one's own data, deleting the company) on `current_user` or without `allow_keys`.

What the client gets:

| Case | Answer |
| --- | --- |
| A key that is malformed, unknown, revoked or expired | `401`, empty body, `WWW-Authenticate: Bearer`: the answer of an invalid token |
| A key without the route's permission | `403 {"error":"forbidden"}` |
| Too many refused keys from one client address | `429 {"error":"too_many_requests"}` with `Retry-After` |
| Auth-Core down, a wrong verifier secret, an answer that is not the contract, or a request with no client address | `503 {"error":"auth_unavailable"}` |

**The delay.** An answer is reused for at most `cache_for` seconds (30 at most), counted from the moment the package
asked, and never past the key's expiry or while Auth-Core is down. So a revoked key is refused within 30 seconds, and
an expired one at its expiry. The cache holds at most 10,000 answers, keyed by the key's SHA-256; no key is logged.

**The client address behind the proxy.** The package sends Auth-Core the request's client address as `client_ip`, and
Auth-Core counts refused keys per end client by it. Behind the proxy that address must be the end client's: run uvicorn
with `--proxy-headers` and set `FORWARDED_ALLOW_IPS` to **the proxy's address only** (the sample's `compose.yml` does).
Without the headers every client shares the proxy's address, and one client's ten wrong keys lock out all the others for
a minute; with `*` or a whole subnet any container could choose its own address. A request with no client address at
all is refused for keys with `503`.

**An MCP client** or any other program sends the key in one fixed header, `Authorization: Bearer <key>`, on every
request. Never in a URL: the package reads the header only (`?access_token=` is ignored and the request is a `401`),
and a URL lands in access logs.

**Testing.** Inject a cache with your own clock (`key_cache=KeyCache(clock=...)`) and point `key_verify_url` at a fake
endpoint on `127.0.0.1` that answers the contract below (the notes sample's `samples/notes-api/tests/conftest.py` has one, `VerifyStandIn`).
Starlette's `TestClient` reports no client address unless you give one: `TestClient(app, client=("203.0.113.5", 50000))`.

**Another language.** Your backend does what the package does:

1. Take the key from `Authorization: Bearer` only; it must match `^authcore_[a-z0-9]{16}_[A-Za-z0-9]{43}$`, else `401`
   without a call.
2. Look in your cache, keyed by a hash of the key, never the key.
3. Count refusals per client address (IPv4 address, IPv6 `/64`) and answer `429` past 10 a minute without a call.
4. `POST` to the verify address with the header `Auth-Core-Verifier: <secret>` and the JSON body
   `{"key": "<key>", "client_ip": "<the end client's address>"}`, no redirects, a short deadline.
5. `200 {"active": true, "key_id", "org_id", "permissions", "expires_at", "cache_for"}`: use it, and reuse it for at
   most `cache_for` seconds counted from when you sent the request. `200 {"active": false}`: `401`, not cached. `429`:
   pass it on with its `Retry-After`. `401 invalid_verifier`, `503` or anything else: `503`, and log the setting, never
   the secret.

## Agent callers (spec 0023)

An AI agent (an MCP client) that a person connected to your product holds a token for one MCP server and one company
([`docs/integration/mcp.md`](mcp.md)). Install the package at `python-v0.3.0` or later (step 1). The notes sample's
[`mcp.py`](../../samples/notes-api/src/notes_api/mcp.py) is the working example.

**Give the MCP server its own audience.** Validate its tokens with a second object whose audience is the MCP resource, the value of
`Auth:Mcp:Resources` (`AUTH_MCP_RESOURCE`), for example `https://notes.example.com/mcp`. The people's object keeps its audience.

**Let agents in on a route.** `Principal.kind` is `"agent"` for an agent's token, with `client_id` and `grant_id` set (`None` for the
other kinds). `current_user` stays people only. Three ways to take an agent:

```python
mcp_auth = AuthCore(issuer=os.environ["AUTH_ISSUER"], audience=os.environ["AUTH_MCP_RESOURCE"])

def read_notes(agent: Principal = Depends(mcp_auth.current_agent)): ...                  # an agent only
def list_notes(caller: Principal = Depends(mcp_auth.require_permission("notes:read", allow_agents=True))): ...
only_people = mcp_auth.caller(allow_keys=False, allow_agents=False)                     # a dependency made once, at build time
```

`current_agent` accepts agents only. `require_permission(..., allow_agents=True)` accepts a person or an agent and checks the
permission; for an agent the permissions are those the person granted. `caller(allow_keys=..., allow_agents=...)` builds the
dependency without a permission. `current_caller` takes no such parameter on purpose: FastAPI would read a parameter of a
dependency from the query string, so `?allow_agents=true` would let an agent in.

Filter by `caller.org_id` exactly as for a person (step 5). Keep the routes that act for a person on `current_user`.

**The protected resource metadata and the challenge.** Two helpers build what the agent needs to find Auth-Core:

```python
@app.get("/.well-known/oauth-protected-resource/mcp")
def metadata():
    return protected_resource_metadata("https://notes.example.com/mcp", issuer, ["notes:read", "notes:write"])

challenge = bearer_challenge(
    "https://notes.example.com/.well-known/oauth-protected-resource/mcp", "notes:read"
)   # Bearer resource_metadata="...", scope="notes:read"; add error="insufficient_scope" for a 403, or error="invalid_token" for a 401 that answers a refused token
```

Send `challenge` as `WWW-Authenticate` on the `401` of `/mcp`, and the `insufficient_scope` form on a `403`. Auth-Core's own API
and your people's routes refuse an agent's token, and the MCP server refuses a person's, because the audiences differ. The
claim `grant_id` names the grant the token belongs to; log it with your own audit rows. Never forward the agent's token to
another service.

## Check that it works

With a clean stack, [`scripts/e2e-notes.sh`](../../scripts/e2e-notes.sh) starts the sample's stack and drives it through
the proxy: login, a note, the `401` cases, a second company that sees none of the first company's notes, a viewer that
reads and cannot write, a role change that reaches the next refresh, and Auth-Core going down and coming back.
