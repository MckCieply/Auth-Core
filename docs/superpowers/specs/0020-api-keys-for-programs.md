# Spec 0020 — API keys for programs

- **Status:** Approved by the orchestrator under the owner's autonomous mandate, 2026-12-03; the owner reviews afterwards
  (see `docs/decisions-log.md`, D1 to D12)
- **Date:** 2026-12-03
- **Author:** Alex
- **Issue:** [#11](https://github.com/MckCieply/Auth-Core/issues/11). Related, not implemented here: #3 (a member limit
  set by a product backend) and #4 (delegated access for agents through OAuth).
- **Release:** 0.5.0.
- **Context:** specs [0005](0005-tenancy-and-rbac.md) (companies, the manifest, the operator CLI, the permission
  catalog), [0006](0006-python-consumer-package.md) (the Python package), [0008](0008-hardening-and-release.md) (per-IP
  limits, the audit log, the secret scan), [0010](0010-private-accounts.md) (personal spaces) and
  [0015](0015-multiple-companies.md) (the session's company); [ADR 0003](../../adr/0003-openiddict-jwt-tokens.md), which
  this spec amends through the new [ADR 0005](../../adr/0005-api-keys-verified-by-introspection.md).

## Goal

A program (a script, a backend, an AI agent) gets one static credential, an **API key**, and sends it as
`Authorization: Bearer <key>` to a product built on Auth-Core. The operator issues the key for one company with the
CLI, with a label, a set of the product's permissions and a mandatory expiry, and can revoke it with one command. The
key is shown once and stored only as a hash. There is no login step, no cookie and no refresh.

The product's backend asks Auth-Core whether a key is valid and caches the answer for at most 30 seconds, so a
revocation reaches every product endpoint within 30 seconds. The answer gives the backend a stable, non-secret key id,
the company, the permissions and the expiry. A product endpoint accepts keys only when its code says so; every endpoint
that does not, and every endpoint of Auth-Core itself, refuses a key as it refuses a malformed token.

The product turns the feature on in its manifest; it is off by default. With it off, Auth-Core behaves exactly as 0.4.0.

The first product that needs it is a second consumer app: each program it admits gets one time-limited key and sends
the same key to every endpoint it calls. Keys are a target for deliberate attack, so the feature must hold under one
from the first day.
The product keeps its own per-key request limits and cost budgets; Auth-Core only answers "who is this, and is the
credential still valid".

Concretely, this is met when this sequence works against the development stack with the notes sample (its manifest
turns keys on; the development company is `A`, a second company `B` is made as in `scripts/e2e-notes.sh`):

```
$C run --rm -T --no-deps auth admin create-key --org <A> --label "eval bot" --permissions notes:read --days 7
#   -> stdout: id <kid> / key authcore_<kid>_<secret> / expires 2026-12-10T...Z ; exit 0
curl -i -H "Authorization: Bearer authcore_<kid>_<secret>" .../api/notes            # -> 200, company A's notes only
curl -i -H "Authorization: Bearer authcore_<kid>_<secret>" .../api/notes/<B's note>  # -> 404 (another company's note)
curl -i -X POST -H "Authorization: Bearer authcore_<kid>_<secret>" .../api/notes -d '{"text":"x"}'  # -> 403 forbidden (no notes:write)
curl -i -X DELETE -H "Authorization: Bearer authcore_<kid>_<secret>" .../api/me      # -> 401 (people only)
curl -i -H "Authorization: Bearer authcore_<kid>_<secret>" .../auth/me               # -> 401 (Auth-Core's own API)
$C run --rm -T --no-deps auth admin revoke-key --key <kid>                           # -> stdout: revoked <kid> ; exit 0
sleep 31; curl -i -H "Authorization: Bearer authcore_<kid>_<secret>" .../api/notes   # -> 401, as for an unknown key
```

## In scope

- The `api_keys` block of the manifest (on/off and the maximum lifetime).
- The CLI commands `create-key`, `revoke-key` and `list-keys`.
- The key format, its storage as a hash, and the expiry recorder.
- `POST /auth/keys/verify`, the verification endpoint a product backend calls, with its own credential (the verifier
  secret) and two limits: per caller address and per end-client address for refused keys.
- Four audit kinds.
- The Python package: keys accepted on the endpoints that opt in, a `Principal` that says "key, not person", a cache
  bounded by the answer.
- The notes sample accepts keys on its notes endpoints; a new end-to-end script.
- ADR 0005 (amends ADR 0003), the threat model, the FastAPI integration guide, the operator documents, the release notes.

## Out of scope

- The OAuth flows of #4 (authorization code with PKCE, consent, device flow, token exchange). Nothing here registers an
  OpenIddict client, a grant type or a scope.
- A key that acts on behalf of a person. A key is its own principal inside one company.
- An HTTP endpoint that issues keys (for company admins or anyone else), and key screens in the sample frontend.
- Automatic rotation; renaming or extending a key (a new key is issued instead).
- Per-key request limits and cost budgets: the product's job (it has the key id for them).
- #3's member limit and its product-level identity (see Decision 10 for how this spec relates to it).

## Contract

### General rules

Request bodies follow spec 0001: `application/json`, at most 8 KiB, a JSON object, unknown members ignored; anything
else is `400 {"error":"invalid_request"}`, and another charset is the `415` of spec 0008. Every answer under `/auth`
carries `Cache-Control: no-store` and `Pragma: no-cache`, as today. Nothing below changes the login, refresh, switch,
sign-up, provider, settings, account or company endpoints, their bodies or their status codes.

### Manifest (changes spec 0005, Manifest)

A new optional top-level block:

```yaml
api_keys:
  enabled: true
  max_lifetime_days: 90
```

- `enabled` is exactly the plain lowercase scalar `true` or `false`. `true` turns the feature on. The block absent,
  the block with no value, or `enabled: false` is off. `enabled` missing from a present block, or any other spelling
  (`True`, `yes`, `on`, `1`, a quoted `"true"`, an empty value) makes the manifest invalid.
- `max_lifetime_days` is optional, a whole number from 1 to 365; absent means 90. Any other value makes the manifest
  invalid. It bounds `--days` of `create-key`; lowering it later does not shorten keys already issued.
- Any other key inside the block makes the manifest invalid (the parser refuses unknown keys, as everywhere).
- The manifest is read once at the start (`ManifestHolder` is set once), so turning the feature on or off takes a
  restart; everything below that depends on the switch is decided at the start.
- An invalid manifest follows spec 0005: the last valid manifest stays active and `/auth/health` reports `Degraded`.
- The stored form writes the block only when the feature is on, so a manifest without it is stored as in 0.4.0, and a
  manifest stored by 0.4.0 reads as off.
- `GET /auth/options` does **not** change: no member is added (the frontend has no use for it, and its body stays that
  of 0.4.0).
- `deploy/auth.yaml` and `samples/notes-api/auth.yaml` turn the feature on, with a comment line in the style of the
  other keys.

### Configuration

| Key | Environment variable | Rule |
| --- | --- | --- |
| `Auth:ApiKeys:VerifierSecret` | `AUTH_API_KEYS_VERIFIER_SECRET` (optional, may be empty) | The secret a product backend presents to `POST /auth/keys/verify`. At least 32 characters and at least 16 distinct ones, printable ASCII without spaces (the documents generate it with `openssl rand -base64 48`). Absent, blank or shorter while the manifest turns keys on: the verification endpoint answers `503 {"error":"api_keys_unavailable"}` and `/auth/health` reports `Degraded` (check `api_keys`), as a provider without its keys does (spec 0011); people's sign-in is not affected. With keys off it is never read. |
| `Auth:ApiKeys:RefusalsPerMinute` | `AUTH_API_KEYS_REFUSALS_PER_MINUTE` | Refused verifications allowed per end-client address per sliding minute, **10** by default; a whole number from 1 to 10000, blank means the default; any other value stops the start, naming the key. |

The settings are loaded by the service only, not by the CLI. `.env.example`, `deploy/.env.prod.example`, both compose
files and the configuration table of `docs/deployment/vps.md` list them. The development `.env` generation (if any
script writes it) writes a random verifier secret; the development compose passes the same value to the notes sample.

### The key

```
authcore_<id>_<secret>
authcore_k3v9q2m8x1c7d4f0_Zr8f...   (69 characters in all)
```

- `authcore_` is a fixed prefix so that secret scanners recognise a leaked key. The repository ships a gitleaks rule
  for it (`.gitleaks.toml`, regex `authcore_[a-z0-9]{16}_[A-Za-z0-9]{43}`) and `docs/operations/api-keys.md` gives the
  same regex for a product's own scanner. The file starts with `[extend] useDefault = true`, so the default rules stay
  on; `scripts/secret-scan.sh` passes it to gitleaks; the made-up keys in tests and documents are listed in
  `.gitleaksignore` (or built at run time), so the scan stays green.
- `<id>` is the **key id**: 16 characters of `a-z0-9`, random (about 82 bits), unique. It is not secret: it is what the
  CLI lists, what the audit log records and what the product receives as `key_id`.
- `<secret>` is 43 characters of `A-Za-z0-9`, drawn uniformly from the system's cryptographic random source
  (`RandomNumberGenerator`): 256.03 bits.
- A string that does not match `^authcore_[a-z0-9]{16}_[A-Za-z0-9]{43}$` exactly is not a key ("malformed").
- Stored: the key id, and the SHA-256 of the whole key string (UTF-8). No column holds the secret or anything it can be
  recovered from; a 256-bit random secret needs no slow hash. Verification compares the SHA-256 of the presented key
  with the stored one with `CryptographicOperations.FixedTimeEquals`. When the key id is unknown, the presented hash is
  compared the same way with a fixed dummy hash, so an unknown id and a wrong secret do the same work.

### Storage

A new table `ApiKeys` (migration, real current id):

| Column | Rule |
| --- | --- |
| `Id` | the key id, `varchar(16)`, primary key |
| `CompanyId` | the company, foreign key to `Companies`, **cascade delete** (deleting a company deletes its keys) |
| `Label` | the operator's label, the company-name rule of spec 0005 (1 to 100 characters, no control or format characters), not unique |
| `Permissions` | the granted permission names (a `text[]` or `jsonb` array; the plan picks one) |
| `SecretHash` | `bytea`, 32 bytes, SHA-256 of the whole key |
| `CreatedAt`, `ExpiresAt` | `timestamptz`; `ExpiresAt` is mandatory |
| `RevokedAt` | `timestamptz`, null until revoked |
| `ExpiryRecordedAt` | `timestamptz`, null until the expiry recorder wrote `api_key.expired` |

A key is **active** when `RevokedAt` is null, `ExpiresAt` is in the future and its company exists. Rows are kept after
expiry or revocation (the operator lists them); they go with their company.

### Operator CLI (changes spec 0005, Operator CLI)

Three new commands, with the existing conventions: every option is required, results on stdout, refusals as
`error: <code>` on stderr, exit codes `0` done, `1` refused, `2` usage, `3` failed. Each row they write carries
`"via": "cli"`.

`create-key --org <company id> --label <text> --permissions <a,b,...> --days <n>`

- Refused `api_keys_disabled` when the active manifest has the feature off.
- `not_found` for an unknown company id, and for a personal space (as every CLI command treats one, spec 0010): a key
  belongs to a company.
- `invalid_label` when the label breaks the company-name rule.
- `invalid_permissions` when the list is empty, has an empty item or a duplicate, names a permission the manifest's
  catalog does not have, names `*`, or names a built-in permission (`members:manage`, `roles:manage`, `org:manage`,
  `org:delete`). Built-ins guard Auth-Core's own company API, which never accepts a key, so granting one would only
  mislead a product that checks them.
- `invalid_lifetime` when `--days` is not a whole number from 1 to the manifest's `max_lifetime_days`.
- Done: writes the row and `api_key.created` in one transaction, then prints exactly three lines:
  `id <key id>`, `key <key>`, `expires <ExpiresAt, ISO 8601 UTC>`. `ExpiresAt` is the creation time plus `n` days. The
  key is printed this once and is never shown again by any command. Nothing else (no log line, no audit field) holds it.

`revoke-key --key <key id>`

- Works whether the feature is on or off (an operator can always stop a key).
- `not_found` for an unknown key id. A whole key given instead of an id is `not_found` too, and is not echoed.
- Done: sets `RevokedAt` and writes `api_key.revoked` in one transaction; prints `revoked <key id>`. An already revoked
  key prints `already revoked <key id>`, exit `0`, and writes nothing. An expired key can be revoked (the row is
  written).

`list-keys --org <company id>`

- Works whether the feature is on or off; `not_found` as for `create-key`.
- Prints one line per key of the company, newest first, tab-separated:
  `<key id>\t<label>\t<permissions, comma-separated>\t<ExpiresAt>\t<state>`, state `active`, `expired` or `revoked`
  (revoked wins over expired). Never the key or its hash.

The usage text lists the three commands. `docs/operations/api-keys.md` (new) is the operator's page: issuing, handing
the key over, listing, revoking, what the product sees, the revocation delay, the scanner regex. It runs `create-key`
only as `docker compose run --rm -T ...`: without `--rm` the stopped container keeps the printed key in its log.

### `POST /auth/keys/verify` — `{"key", "client_ip"?}`

Called by a product backend, never by the end client: the backend forwards the key it received. It should be called on
Auth-Core's internal address (for example `http://auth:8080/auth/keys/verify` in compose), not through the public
proxy, though the verifier secret makes either safe.

**When the feature is off**, every request to this path (any method, any headers, any body) gets exactly what a
request with the same method to an unmapped path under `/auth` gets: the same status, headers and body, counted under
the same per-IP policy. The OpenAPI document is that of 0.4.0.

**When it is on**, in this order:

1. The path is **not** under the per-IP policies of spec 0008 (`RatePolicies.Classify` gives it no policy while the
   feature is on, for every method). Its caller is the product backend, so a per-caller budget that counts refused
   keys would let one attacker spend it and lock every other end client out (Decision 3). Its work is bounded by the
   two limits of steps 4 and 6 instead. Any method other than `POST` is `405` with `Allow: POST`.
2. The charset guard: `415`.
3. Verifier secret not configured (see Configuration): `503 {"error":"api_keys_unavailable"}`.
4. The header `Auth-Core-Verifier: <verifier secret>` must be present once and equal to the configured secret
   (SHA-256 of both, `FixedTimeEquals`). Otherwise `401 {"error":"invalid_verifier"}`, before the body is read. Only
   wrong or missing secrets count: a caller partition (the caller's address, `ClientAddress.Of`) gets at most 10 such
   `401` answers a minute (a constant), and past that a wrong or missing secret gets
   `429 {"error":"too_many_requests","retry_after_seconds":n}` with `Retry-After` instead. A correct secret is never
   limited, so an attacker who shares a backend's address cannot lock that backend out; guessing the secret stays
   hopeless by its length (Configuration), and the limit only bounds the work and the log lines of wrong ones. A `401` here writes `api_key.verification_refused` with reason `invalid_verifier` at most once per caller
   partition per minute (its own dedup key, not the one of `rate_limit.hit`).
5. The body: a JSON object with `key` a string; `client_ip`, when present, a string of at most 45 characters that
   parses as an IPv4 or IPv6 address. Anything else is `400 {"error":"invalid_request"}`. The **end-client address**
   is `client_ip` when given, otherwise the caller's address. It is normalised before use: an IPv4-mapped IPv6
   address becomes its IPv4 address (as `ClientAddress.Of` does for a connection) and a zone (`%...`) is dropped (new
   in this normaliser: `ClientAddress.Of` keeps it); its partition then follows `ClientAddress.PartitionOf` (IPv4 address, IPv6 `/64`).
6. The refusal limit: each verification **reserves** one refusal slot of its end-client partition atomically before
   any lookup or hash (`Auth:ApiKeys:RefusalsPerMinute` slots per sliding 60 seconds), and gives the slot back when
   the key turns out active. When no slot is free the answer is
   `429 {"error":"too_many_requests","retry_after_seconds":n}` with `Retry-After`, the shape of spec 0008, with no
   lookup; it writes `rate_limit.hit` with `details.policy` `api_key_refusals`, deduped once per partition per minute
   under its own key. So parallel requests cannot pass the limit together, and successful verifications do not count.
7. Verification. The key is **active** when it is well-formed, its id is known, its hash matches, it is not revoked
   and its expiry is more than one second away (a deleted company's keys are deleted with it, so they are unknown).
   Then:

   ```json
   200 {"active": true, "key_id": "k3v9q2m8x1c7d4f0", "org_id": "<company id>",
        "permissions": ["notes:read"], "expires_at": "2026-12-10T18:00:00Z", "cache_for": 30}
   ```

   - `permissions`: the stored names that the active manifest's catalog still holds, in the stored order. A
     permission removed from the manifest stops being granted at once; the key stays active with what is left (an
     empty list included).
   - `cache_for`: whole seconds the backend may reuse this answer: `min(30, seconds until ExpiresAt, rounded down)`,
     at least 1. A backend must not reuse an answer longer.
   - `expires_at`: ISO 8601 UTC with `Z`, seconds precision.

   Otherwise, for a malformed key, an unknown id, a wrong secret, a revoked key and an expired key alike:

   ```json
   200 {"active": false}
   ```

   with the same status, headers and body for every one of these reasons, and about the same time (one lookup by id
   and one fixed-time comparison in every case, a malformed key included: its lookup uses the dummy path). It counts
   one refusal for the end-client partition and writes `api_key.verification_refused` (see Audit).

The endpoint never echoes the key, in any answer, log line or audit field. It is not under `RequireAuthorization`
and takes no access token; an `Authorization` header on it is ignored.

### What a key reaches

- **Auth-Core's own endpoints:** none. A key is not a JWT, so OpenIddict's validation refuses it on every endpoint that
  requires authorization (`/auth/me`, `/auth/orgs`, `/auth/org/*`, `/auth/account/*`, the settings endpoints, …) with
  the `401` of a malformed token. Auth-Core never issues a JWT for a key (Decision 1), so no token minted for a key can
  pass the audience check either. The token endpoints (`/auth/login`, `/auth/refresh`, `/auth/switch`, the provider
  and sign-up completions) treat a key in a header as they treat any other unexpected header today: ignored, the
  request fails or succeeds on its own credentials.
- **A product's endpoints:** only those whose code opts in (the Python package's `allow_keys=True`, below). Everywhere
  else the package refuses a key with its usual `401`, without calling Auth-Core.
- **Another company's data:** the answer names the key's company; the product filters by `org_id` exactly as it does
  for a person (guide step 5). The notes sample's `404` for another company's note is the guard.

### Revocation and expiry: the documented delay

- At Auth-Core, revocation and expiry take effect at once: the next verification answers `active: false`.
- At a product backend, an answer is reused for at most `cache_for` seconds (at most 30), counted on the backend's
  monotonic clock **from the moment the request was sent**, so the reuse never outlasts 30 seconds after Auth-Core
  computed the answer: a revoked key is refused **within 30 seconds** of the revocation; an expired key is refused at
  its expiry, because `cache_for` never reaches past it (to within one second; clock differences between hosts do not
  matter).
- The Python package enforces this; another backend must honour `cache_for` (the guide says so). The 30 seconds are a
  constant of this release, not a setting (Decision 4).

### Expiry recorder

A hosted service of the server (not of the CLI) runs once a minute: every key with `ExpiresAt` passed, `RevokedAt`
null and `ExpiryRecordedAt` null gets `ExpiryRecordedAt` set and one `api_key.expired` row, in one transaction per
pass. So the row is written at most about a minute after the expiry; refusal does not wait for it. A failed pass logs
one warning and is retried at the next.

### Limits (changes spec 0008)

- `RatePolicies.Classify` gains the switch (read once at the start): while the feature is on, `/auth/keys/verify`
  gets no per-IP policy, for every method; while it is off, the path is classified exactly as today (as any unmapped
  path). The other policies and their settings are unchanged.
- Two new in-memory limits, held per instance (one instance per product, ADR 0001), both reserved atomically before the
  work they guard, both with partitions capped like the sliding-window limiter's (200,000, then a shared overflow
  partition): the refusal limit per end-client partition (step 6), and the `invalid_verifier` limit per caller
  partition (step 4, 10 a minute).
- `rate_limit.hit` and the `invalid_verifier` row use dedup keys of their own, so one never suppresses the other.
- An attacker who controls many end-client addresses can still cause up to `RefusalsPerMinute` refusals (one indexed
  read, one audit row each) per address per minute; this is a residual risk in the threat model. A backend that
  reports a wrong `client_ip` (no proxy headers, or trusting too much) makes all end clients share one partition, or
  lets an attacker choose theirs; the guide and the e2e script check that the address is the end client's.

### Audit events (changes spec 0008, Audit)

Four new kinds (37 in all):

| Kind | Written when | Fields |
| --- | --- | --- |
| `api_key.created` | `create-key` succeeds, in its transaction | `org_id`, `org_name`, `details.key_id`, `details.label`, `details.permissions`, `details.expires_at`, `details.via` `cli` |
| `api_key.revoked` | `revoke-key` revokes a key, in its transaction | `org_id`, `org_name`, `details.key_id`, `details.via` `cli` |
| `api_key.expired` | the expiry recorder, once per key, unless it was revoked first | `org_id`, `details.key_id`, `details.expires_at` |
| `api_key.verification_refused` | a verification answers `active: false`, or a `401 invalid_verifier` (deduped, see step 4) | client address = the end-client address (step 5); `details.reason`: `malformed`, `unknown`, `wrong_secret`, `revoked`, `expired` or `invalid_verifier`; `details.key_id` and `org_id` only when the id matched a stored key (`wrong_secret`, `revoked`, `expired`); `details.caller_ip` the backend's address. Written on its own (`WriteAloneAsync`). |

`target_id` is a Guid column and stays null for these rows: the key id goes in `details.key_id`. `AuditEntry` gains an
optional client address that, when set, replaces the one `AuditLog.Build` takes from the request, so the refusal row
can record the end client.

`details.reason` is for the operator only; the caller never sees it. No row and no field holds a key, a secret part, a
hash or the verifier secret. The refusal limit bounds `api_key.verification_refused` rows to
`RefusalsPerMinute` per end-client partition per minute, plus one `rate_limit.hit`.

### Health

A new check `api_keys`: `Healthy` when the feature is off, or on with a valid verifier secret; `Degraded` when on
without one. The reason goes to the log only, as for the other checks.

### OpenAPI

With the feature off: unchanged from 0.4.0. With it on: `POST /auth/keys/verify` with its body, the `200` bodies
(`active` true and false), `400`, `401 invalid_verifier`, `415`, `429` and `503 api_keys_unavailable`, and the header
`Auth-Core-Verifier` as an API-key security scheme. The counts pinned by `OpenApiHardeningTests` stay those of 0.4.0
for the off case; the plan pins the on case.

### Python package (`clients/python`)

Additive; a product that changes nothing behaves as before.

- `AuthCore(issuer, audience, jwks_url=None, *, jwks_cache=None, key_verify_url=None, key_verifier_secret=None,
  key_cache=None)`. Keys are accepted only when `key_verifier_secret` is given. `key_verify_url` defaults to
  `issuer + "/keys/verify"`; the guide recommends Auth-Core's internal address. Giving `key_verify_url` without the
  secret is a `ValueError` at construction.
- `Principal` gains `kind: str = "person"` (`"person"` or `"key"`), `key_id: str | None = None` and
  `expires_at: datetime | None = None`, and a property `is_key`. For a key: `sub` is the key id, `org_id` the company,
  `roles` empty, `permissions` from the answer, `org_kind` `"organization"`, `expires_at` from the answer (aware UTC).
  A person's principal is unchanged (`kind "person"`, the new fields `None`).
- `auth.require_permission(name, allow_keys=False)` (one name, as today) and a new dependency `auth.current_caller` (a person or, when
  keys are configured, a key). `auth.current_user` stays people only. Without `allow_keys=True` (or `current_caller`),
  a bearer value that starts with `authcore_` is a `401` like a malformed token, and Auth-Core is not called.
- With keys accepted: the bearer value must match the key pattern exactly (else `401`, no call). The package looks it
  up in its cache, keyed by the SHA-256 of the key (the key itself is never a cache key and never logged); on a miss it
  calls `POST <key_verify_url>` with `Auth-Core-Verifier`, `{"key", "client_ip": request.client.host}`. When
  `request.client` is unknown (no address from the server), a request with a key is refused with
  `503 {"error":"auth_unavailable"}` and no call, because the refusal limit cannot tell its clients apart; people's
  tokens are not affected. The call has no redirects, a 5 s deadline for the whole exchange and a 64 KiB body cap (the download helper of
  `_jwks.py`, which bounds the total time, not each read). Concurrent misses for one key make one call (single flight
  per key hash); the others wait for its answer.
  - Before calling, the package applies the refusal limit itself, per `client_ip` partition (IPv4 address, IPv6 `/64`,
    normalised as Auth-Core does), with the same default of 10 refusals a minute (`key_refusals_per_minute`): a
    client over it gets `429 {"error":"too_many_requests"}` with `Retry-After` and no call. After a `429` from
    Auth-Core it answers that client `429` without calling until Auth-Core's `Retry-After` passes. So a flood of wrong
    keys from one client costs Auth-Core at most its limit, and never touches the answers for other clients.
  - `active: true`: the principal is cached for `min(cache_for, 30)` seconds on a monotonic clock started when the
    request was sent, then the permission check runs (`403 {"error":"forbidden"}` as today).
  - `active: false`: `401`, empty body, `WWW-Authenticate: Bearer`, the same answer as an invalid token. Not cached.
  - `429` from Auth-Core: `429 {"error":"too_many_requests"}` with Auth-Core's `Retry-After`.
  - `401 invalid_verifier`, `503`, a timeout, a connection error, or an answer that is not the contract:
    `503 {"error":"auth_unavailable"}`; the first two also log an error naming the setting (never the secret). A
    cached answer past its time is never used, even when Auth-Core is down: the revocation bound holds.
  - The cache is a bounded dictionary of at most 10,000 entries (the oldest goes first); the refusal counters are
    bounded the same way. `key_cache` lets a test inject one. `current_user` and `current_caller` are sync `def`
    (FastAPI runs them in its thread pool, so the blocking call never holds the event loop); the dependency
    `require_permission` returns stays the `async def` wrapper it is today, depending on one of them.
- The package logs no key, no secret and no claim value (a refused key at debug level, by reason only).
- The package version follows the release (the plan checks how `__version__` and the tag are bumped).

### Sample backend (`samples/notes-api`)

- Reads `AUTH_API_KEYS_VERIFIER_SECRET` and `AUTH_KEY_VERIFY_URL` (Auth-Core's internal address in the compose) and
  passes them to `AuthCore`.
- `GET /api/notes`, `GET /api/notes/{id}` and `POST /api/notes` accept keys (`allow_keys=True`); `DELETE /api/me` and
  `DELETE /api/org` stay people only. A note added with a key records the key id where a person's `sub` would go.
- Its tests cover a key on each endpoint (accepted, refused for permission, refused on people-only endpoints, another
  company's note `404`), with a fake verification endpoint.
- uvicorn takes the client address from the proxy (`--proxy-headers` with the proxy's network trusted), so
  `request.client.host` is the end client's; the guide says the same for products.

### End-to-end script

`scripts/e2e-api-keys.sh` (new), on the stack of `scripts/e2e-notes.sh`, through the proxy, runs the Goal sequence and
also: a key with a changed secret, an unknown id and a malformed string all get the sample's `401`, and the same
`active:false` answer (status, headers, body) at `POST /auth/keys/verify` on the internal address; the verify endpoint
without the verifier header is `401 invalid_verifier`; twelve wrong keys from one end-client address get `429` while a
valid key from another end-client address still gets `200` (the 1000-key run is an integration test, criterion 13);
the address the sample sends as `client_ip` is the end client's, not the proxy's; a key in the query string (`?access_token=` and `?key=`) is refused; `list-keys` shows the key `revoked`; the audit table holds
the four kinds and no row contains the key's secret part; `docker compose logs` of every service holds no secret part.

### Documents

- `docs/adr/0005-api-keys-verified-by-introspection.md` (new, Accepted); ADR 0003 gains a "Amended by ADR 0005" line.
- `docs/design.md`, Architecture and contracts: the sentence "the backend contacts the auth service only to refresh its
  JWKS cache, never per request" gains the exception for API keys, pointing to ADR 0005.
- `docs/security/threat-model.md`: a section "API keys" (STRIDE rows: a leaked key, guessing, replay after revocation,
  a key used against another company, a key used on people-only endpoints, log exposure, the verification endpoint as
  an oracle, a leaked verifier secret, a flood of refusals, an operator mistake), the diagram gains the backend's call
  to `POST /auth/keys/verify`, the CLI table gains the three commands, the audit count becomes 37, and the residual
  risks gain the ones of this spec.
- `docs/integration/python-fastapi.md`: a section "API keys for programs (spec 0020)": configuration, `allow_keys`,
  `current_caller`, `is_key`, the delay, the client address behind the proxy, an MCP client with one fixed header,
  testing with an injected cache or a fake endpoint, and what a non-Python backend must do (header, body, `cache_for`).
- `docs/operations/api-keys.md` (new), `docs/deployment/vps.md` (configuration rows, the CLI commands),
  `CHANGELOG.md` (0.5.0, naming the four audit kinds), the README's feature list, and the site's summary files at the
  release (CLAUDE.md, Release condition; stage C3).
- `docs/decisions-log.md` (new): D1 to D12 of this spec and every later decision of the run.

## Acceptance criteria (Done when)

Manifest and configuration

1. `api_keys: {enabled: true}` turns the feature on; absent, empty or `enabled: false` is off; each other spelling of
   `enabled` listed in the Manifest section, a missing `enabled` in a present block, a `max_lifetime_days` outside 1..365 or not a whole number, and
   an unknown key in the block each make the manifest invalid (last valid stays, health `Degraded`); the stored form
   writes the block only when on; a 0.4.0 stored manifest reads as off.
2. With the feature on and no valid verifier secret (absent, blank, short, or fewer than 16 distinct characters):
   health `Degraded`, verify `503 api_keys_unavailable`, login still works. `Auth:ApiKeys:RefusalsPerMinute` follows its
   rule (a bad value stops the start, naming the key).

Issuing, listing, revoking (issue #11, requirements 1, 2, 5)

3. `create-key` prints exactly `id`, `key`, `expires` lines; the key matches the pattern; the row holds the id, the
   SHA-256 of the key and no other value derived from the secret; `api_key.created` is written in the same
   transaction.
4. `create-key` refusals: `api_keys_disabled`, `not_found` (unknown id, personal space), `invalid_label`,
   `invalid_permissions` (empty, duplicate, unknown, `*`, each built-in), `invalid_lifetime` (0, above the maximum,
   not a number); each writes nothing.
5. Two keys never share an id or a secret (a test creates many and checks); the secret has 43 characters from the
   62-character alphabet.
6. `revoke-key` revokes and writes `api_key.revoked`; again prints `already revoked` and writes nothing; unknown id
   and a whole key given as the id are `not_found` and the key is not echoed; it works with the feature off.
7. `list-keys` lists the company's keys newest first with the right state (`revoked` wins over `expired`), never the
   key or the hash; works with the feature off.
8. The expiry recorder writes one `api_key.expired` per expired, unrevoked key, once, and none for a revoked one.

Verification (requirements 3, 4, 6)

9. An active key: `200` with `active`, `key_id`, `org_id`, `permissions`, `expires_at`, `cache_for`; `cache_for` is
   30, or less near the expiry; a permission removed from the manifest is dropped from the answer at once.
10. Malformed, unknown id, wrong secret, revoked and expired keys, and a key of a deleted company, get byte-identical
    answers (status, body, and every header except `Date`), and each writes `api_key.verification_refused` with its reason (`unknown` for the
    deleted company's key); `details.key_id` is set only when the id matched.
11. Timing: the median times for unknown id, wrong secret and revoked are within 0.5 to 2 times of each other (as
    `LoginTimingTests`); the code uses `FixedTimeEquals` for the key hash and for the verifier secret.
12. Without or with a wrong `Auth-Core-Verifier`: `401 invalid_verifier` before the body is read; the deduped audit
    row; the 11th wrong or missing secret in a minute from one caller is `429`, while a request with the correct
    secret from the same caller still gets its normal answer.
13. The refusal limit: the 11th refusal in a minute from one end-client address, and every verification from it after
    that (a valid key included), gets `429` with `Retry-After` and no lookup (a test counts statements or uses a probe
    on the store); another end-client address through the same backend is not affected; successes do not count;
    1000 wrong keys from one address give at most 10 lookups and `429` for the rest; 200 concurrent wrong keys from one
    address give at most 10 lookups; an IPv4-mapped IPv6 `client_ip` counts as its IPv4 address, a zone suffix is
    dropped, and a `client_ip` over 45 characters is `400`.
14. While the feature is on, no per-IP policy of spec 0008 counts requests to the verify path, so 1000 wrong keys from
    one end client leave a valid key from another end client through the same backend at `200`; the other paths keep
    their policies unchanged.
15. A key is never accepted in a URL: verify reads only the body, the package reads only the header (a key in the
    query string gets `401` from the package).
16. Revocation: after `revoke-key`, the next verification is `active: false`. Expiry: a key whose `ExpiresAt` has
    passed is `active: false` at once, before the recorder runs.

What a key reaches (requirements 8, 10 and the done-when sketch)

17. Every endpoint of Auth-Core that requires authorization, enumerated from the endpoint data source (not a hand
    list), answers a valid active key with `401`, and none of them reads the `ApiKeys` table.
18. A key cannot reach another company: the notes sample answers `404` for company B's note with company A's key, and
    the package's principal carries the key's `org_id` only.

Feature off (requirement 8)

19. With the feature off, every method on `/auth/keys/verify` gets exactly the status, headers and body of the same
    method on an unmapped `/auth` path, under the same per-IP policy; the OpenAPI document equals 0.4.0's; health has
    no `Degraded` from `api_keys`; `GET /auth/options` is unchanged; every test of 0.4.0 stays green unchanged (except
    the counts that the on case adds, which are pinned separately).

Audit and logs (requirement 7)

20. The four kinds exist and are written as specified; `AssertNoSecretsAsync` is extended to look for the key, its
    secret part, its hash (hex and base64) and the verifier secret in every column of every row.
21. A test captures every log line (server and CLI, every level down to Trace, OpenIddict's included) across create,
    verify (active, refused, rate-limited, invalid verifier), revoke, the recorder, and a key sent as a bearer to
    `/auth/me` and to `/auth/org`, and finds neither the key, its secret part, nor the verifier secret; the CLI's
    stderr holds no key; the package's log test does the same on the Python side.

Python package and sample (requirement 9)

22. Package: a key on an `allow_keys=True` route gives a principal with `is_key`, `key_id`, `org_id`, `permissions`,
    `expires_at`; a missing permission is `403 forbidden`; the same key on `current_user` or a route without
    `allow_keys` is `401` with no call to Auth-Core; `active:false` is the `401` of an invalid token; `429` is passed
    on with `Retry-After`; Auth-Core down, `invalid_verifier` or a contract violation is `503 auth_unavailable`; a JWT
    still works on every route as before.
23. Package cache and limits: one call per key per `cache_for`, also for concurrent requests (single flight); the
    time counted from the moment the request was sent; never longer than 30 s even if the answer says more; never
    beyond the answer's time when Auth-Core is down; keyed by the key's hash; at most 10,000 entries; the `client_ip`
    sent is the request's client address; the package's own refusal limit answers `429` without a call, and an
    Auth-Core `429` is remembered per client until its `Retry-After`; a key on a request with no client
    address is `503 auth_unavailable` without a call.
24. The notes sample's key tests pass, and `scripts/e2e-api-keys.sh` passes end to end.

Documents and release (requirements 9, 10)

25. ADR 0005 exists and ADR 0003 points to it; the threat model has the API keys section with every row named in
    Documents; the FastAPI guide has its section; the operator page exists; the gitleaks rule finds a key planted in a
    scratch file while the default rules still run (a test of `scripts/secret-scan.sh` or a documented manual check),
    and the scan of the repository stays green; `CHANGELOG.md` for 0.5.0 names the
    four audit kinds.
26. The whole suite passes on Windows and on Linux (`scripts/test-linux.sh`), the Python package's and the sample's
    tests pass, and `scripts/check-docs.py` passes.

### Acceptance map for issue #11

| Issue #11 requirement | Where in this spec | Criteria |
| --- | --- | --- |
| 1. Issuing (CLI, label, permissions from the catalog, mandatory expiry, maximum in configuration; HTTP issuing optional) | Operator CLI `create-key`; Manifest `max_lifetime_days`; no HTTP issuing (Out of scope, Decision 9) | 1, 3, 4 |
| 2. Secret handling (shown once, hash only, ≥256 bits, recognisable prefix) | The key; Storage; `create-key` output | 3, 5, 20, 25 (scanner rule) |
| 3. Use (static Bearer header; REST and MCP; never in a URL) | Python package; What a key reaches; guide's MCP note | 15, 22, 24 |
| 4. What the backend learns (key id, company, permissions, expiry) | `POST /auth/keys/verify` answer; `Principal` | 9, 22 |
| 5. Revocation and expiry in a bounded, documented time (≤60 s) | Revocation and expiry: 30 s; Expiry recorder | 6, 8, 16, 23 |
| 6. Abuse resistance (429 per IP before work, constant time, same answer) | Verify steps 1, 6, 7; Limits | 10, 11, 12, 13, 14 |
| 7. Audit (four kinds; key never in logs, rows, errors) | Audit events | 3, 6, 8, 10, 20, 21 |
| 8. Opt-in, off = 0.4.0, existing flows unchanged | Manifest; verify "when off"; What a key reaches | 1, 17, 19 |
| 9. Consumers (FastAPI dependency, principal flag, guide section) | Python package; Sample; Documents | 22, 23, 24, 25 |
| 10. Threat model | Documents (threat-model rows) | 25 |

The issue's "Done when" sketch maps to criteria 3 and 22 (permission `x` passes, `y` is `403`), 18 (company B), 16
and 23 (revocation and expiry within the delay), 17 (people-only endpoints), 10 and 13 (1000 wrong keys, identical
answers), 3, 20 and 21 (no recoverable value, no key in logs), 19 (off), 25 (documents and release notes).

## Decisions (orchestrator, 2026-12-03; owner reviews afterwards)

1. **Verification by introspection, not by exchange for a JWT.** The backend calls `POST /auth/keys/verify` and caches
   the answer. Rejected: exchanging the key for a short-lived JWT. Why: (a) every JWT the instance signs passes
   `RequireAuthorization()` on all of Auth-Core's own endpoints, which today refuse a foreign principal only because
   `sub` is not a member's id; a key-JWT would make that accident the only wall in front of the people-only endpoints;
   (b) the exchange's revocation delay is the JWT's lifetime plus the package's 5-minute clock leeway, far above
   60 seconds unless the leeway changes for everyone; (c) it needs a new grant in the token pipeline that login and
   refresh share, which risks the "existing flows unchanged" rule; (d) the backend would still call Auth-Core once per
   key per lifetime, so the offline benefit is small. Undo: an exchange can be added later on top of the same key store
   without changing the key. Recorded in ADR 0005, which amends ADR 0003's "never per request" for keys only.
2. **The verification endpoint needs a verifier secret** (`Auth-Core-Verifier`), configured in Auth-Core and in the
   product backend. Without it, the endpoint would tell anyone on the internet whether a found key is live; with it,
   an outsider can test a key only by using it against the product, which they can do anyway. It also makes the
   backend's `client_ip` trustworthy, which the per-client refusal limit needs. Rejected: a path denylist at the proxy
   (issue #3 shows why such lists leak), and an unauthenticated endpoint relying on 256-bit keys alone (it stops
   guessing but not liveness checks of leaked keys). Undo: drop the header check; nothing else depends on it.
3. **Refusals are limited per end-client address, reported by the backend, and the verify path has no per-caller
   policy.** The caller is the backend, so any per-caller budget that refused keys can spend would let one attacker
   lock every other end client out. The package applies the same limit before calling, so a flood never reaches Auth-Core
   beyond the limit. Rejected: a per-caller policy (the lockout above) and a per-caller refusal ceiling (the same
   lockout with more attacker addresses). Residual: many attacker addresses each get the limit (threat model).
4. **30 seconds of cache, fixed.** Inside the 60-second target with room for slow calls; a constant is easier to
   reason about and to change than a setting. `cache_for` carries it, so a later release can change it without a
   client change.
5. **Key format `authcore_<16-char id>_<43-char base62 secret>`**, the id in the key, looked up by id, compared by
   SHA-256 with `FixedTimeEquals`, a dummy hash for an unknown id. Rejected: a lookup by hash alone (works, but the
   comparison would be the database's, not a fixed-time one), a checksum suffix (it reduces scanner false positives
   but adds no security; the format can gain one later behind a new prefix).
6. **Built-in permissions and `*` cannot be granted to a key.** They guard Auth-Core's own API, which never accepts a
   key. Easier to allow later than to take back.
7. **Keys only for companies**, never for a personal space (`not_found`, as the CLI treats personal spaces).
8. **Off means unmapped**: with the feature off the path answers as any unknown path, and `GET /auth/options` gains
   nothing either way, so 0.4.0's response shapes are untouched.
9. **CLI only**; no HTTP issuing endpoint in this release (the issue makes it optional; it would need rule 1 checks and
   screens).
10. **Issue #3:** an API key does **not** cover #3's machine identity. A key is a principal inside one company; #3 needs
    the product backend to act on any company (set a member limit), which no company-scoped credential should do. The
    verifier secret introduced here is the first product-level backend credential; the recommendation for #3's spec is
    to grow it into a backend credential with explicit capabilities rather than add an OpenIddict client-credentials
    client, so that Auth-Core keeps one backend credential model. #3's spec decides.
11. **Keys stay after expiry or revocation** (listable; deleted with their company). Pruning old rows can come later.
12. **Branch and commits:** written on `claude/api-keys-programs-fe6369`, built on `feat/0020-api-keys` from `main`
    after this spec merges; real dates, author `Alex`, no trailers; integration through pull requests.

### Settled in this spec

- `api_key.verification_refused` records the end-client address as the row's client address and the backend's in
  `details.caller_ip`, so the operator sees who tried.
- `active: false` is a `200`, not a `401`, so a backend tells "this key is no good" from "my own credential is wrong"
  (`401 invalid_verifier`) without parsing bodies; the end client never sees either.
- Two keys may have the same label; the id tells them apart.
- `revoke-key` and `list-keys` work with the feature off, so turning the feature off never strands a key the operator
  wants gone.

## Open questions for the owner

None blocking. For the morning review: D1 (introspection), D2 (verifier secret), D4 (30 s), D10 (answer to #3).

## Verification notes (for the local verifiers)

- Criteria 13 and 11 need many requests; run them against PostgreSQL in the integration host, as the login timing and
  rate-limit tests do. Criterion 13's "no lookup" is proven by counting the statements the request runs (as
  `SignupRequestTests` does) or by a store that counts calls.
- Criterion 17 must enumerate endpoints from `EndpointDataSource` and select those with authorization metadata, so a
  future endpoint is covered without editing the test.
- Criterion 19 compares the verify path with a fixed unmapped path (for example `/auth/no-such-path`) for `GET`,
  `POST` with a body, `PUT` and `DELETE`.
- The e2e verifier runs `scripts/e2e-api-keys.sh` and `scripts/e2e-notes.sh` (regression) on a clean stack.

## To verify during implementation

- **The switch at the start:** `ManifestHolder` is set once, so the endpoint is mapped only when the feature is on, and
  `RatePolicies.Classify` takes the switch as a parameter fixed at the start. Criterion 19's comparison is the guard.
- **What an unmapped `/auth` path answers today** (status, headers, body, per-IP policy), captured once and pinned.
- **Where the verify handler sits in the pipeline:** after `RateLimitMiddleware` and the charset guard, outside
  authentication; check that OpenIddict's validation does not reject the request for an `Authorization` header it does
  not understand (the endpoint has no authorization metadata, so it should not).
- **The two new limiters:** reserve-then-refund on a sliding window per partition (like `SlidingWindowLimiter`'s
  acquire, `SlidingWindowLimiter.cs`), thread-safe and bounded; `RateLimitAudit` dedups by the `RatePolicy` enum today,
  so the two new rows need string keys of their own.
- **OpenIddict's logging of a bearer value** it cannot read (criterion 21 at Trace): if it logs the value, the server's
  logging configuration raises OpenIddict's minimum level, and the test pins it.
- **A time source for tests:** expiry, `cache_for` near expiry and the recorder need a controllable clock
  (`TimeProvider` if the code already uses it, else a test hook on `ExpiresAt`).
- **`AdminArguments`** requires every option; `create-key` has four, the other two one each. The usage text and
  `AdminCliTests` gain them.
- **The permissions column type** (`text[]` with Npgsql or `jsonb`), chosen to match how roles store permissions.
- **The package version and tag** (`__version__` is `0.1.1` in the source, while `org_kind` shipped in 0.2.0): check
  how earlier releases bumped it and follow that.
- **The notes sample's author field** for a note added with a key.
- **The dev stack's `.env`**: which script writes it, so the verifier secret is generated and passed to both services.
