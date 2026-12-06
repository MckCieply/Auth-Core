# Spec 0021 — Company admins manage their own API keys

- **Status:** Draft until the implementation plan. The owner decided the three questions of the first draft on
  2026-12-04 (Decisions 14 to 16).
- **Date:** 2026-12-04
- **Author:** Alex
- **Issue:** [#11](https://github.com/MckCieply/Auth-Core/issues/11), requirement 1: "An HTTP endpoint for company admins
  is optional and may come later; if it exists, nobody grants a key more than they hold." The issue put self-service
  key screens in the sample app out of scope; this spec brings them in.
- **Release:** 0.6.0. 0.5.0 ships unchanged first.
- **Context:** specs [0005](0005-tenancy-and-rbac.md) (the company API, the permission catalog, safety rule 1, the
  company lock), [0012](0012-github-and-managing-logins.md) (the session of this device and its confirmation window, the
  "Confirm it's you" dialog), [0015](0015-multiple-companies.md) (the token's company) and
  [0020](0020-api-keys-for-programs.md) (the key, its storage, verification, the CLI, the four audit kinds), whose
  Decision 9 ("CLI only") this spec reverses. [ADR 0005](../../adr/0005-api-keys-verified-by-introspection.md) does not
  change.

## Goal

In 0.5.0 only the operator issues, lists and revokes keys, with the CLI. A company that wants a key for its program has
to ask the operator, and the operator has to judge which permissions the company may give it. In 0.6.0 a company admin
does it from inside the product: lists the company's keys, creates a key (shown once) and revokes a key, with no
operator involved. It feels like the invitations, members and roles the admin already manages under `/auth/org`: the
same token, the same permission check against the database, the same answers.

The key is the key of 0.5.0: same format, same storage, same expiry rule (`max_lifetime_days`), same verification, same
audit kinds, same off switch. A product backend cannot tell a key made by an admin from one made by the operator, and
needs no change.

Nobody grants a key more than they hold: the permissions of a new key must be product permissions of the manifest's
catalog **and** permissions the admin holds in that company at the moment of creation. A key never manages keys: no
request that carries a key reaches these endpoints, and the permission that guards them can never be given to a key.

Concretely, this is met when this sequence works against the development stack with the notes sample (company `A` and
its admin, signed in less than five minutes ago, so the confirmation window of spec 0012 is open; `$T` is the access
token, `jar` holds the refresh cookie):

```
curl -i -b jar -H "Authorization: Bearer $T" .../auth/org/keys
#   -> 200 {"keys":[],"max_lifetime_days":90,"active_limit":100}
curl -i -b jar -H "Authorization: Bearer $T" -X POST .../auth/org/keys \
     -d '{"label":"eval bot","permissions":["notes:read"],"days":7}'
#   -> 201 {"id":"<kid>","key":"authcore_<kid>_<secret>","label":"eval bot","permissions":["notes:read"],...}
curl -i -H "Authorization: Bearer authcore_<kid>_<secret>" .../api/notes            # -> 200, company A's notes only
curl -i -H "Authorization: Bearer authcore_<kid>_<secret>" .../auth/org/keys        # -> 401 (no key manages keys)
# a member of A whose role holds keys:manage and notes:read only:
curl -i -b jar2 -H "Authorization: Bearer $T2" -X POST .../auth/org/keys \
     -d '{"label":"x","permissions":["notes:write"],"days":7}'                     # -> 403 permission_not_held
curl -i -b jar -H "Authorization: Bearer $T" -X DELETE .../auth/org/keys/<kid>      # -> 204
sleep 31; curl -i -H "Authorization: Bearer authcore_<kid>_<secret>" .../api/notes  # -> 401, as for an unknown key
```

## In scope

- A built-in permission `keys:manage` that guards the three endpoints, in the catalog while keys are on (Decision 14).
- `GET /auth/org/keys`, `POST /auth/org/keys` and `DELETE /auth/org/keys/{id}`, mapped only while keys are on.
- The grant rule (catalog and the caller's own permissions), checked under the company lock.
- Creation behind the confirmation window of spec 0012 (Decision 16).
- Two columns on `ApiKeys` (who made the key, and how), one migration.
- A bound on the active keys members can make, and on the non-active keys the list shows.
- `api_key.created` and `api_key.revoked` written by the API, with `details.via` `api` and the acting member.
- The sample frontend's "API keys" screen; the end-to-end script and a Playwright spec.
- The threat model, the operator page, the Angular guide, the release notes and the decisions log.

## Out of scope

- Any change to verification: `POST /auth/keys/verify`, the verifier secret, the 30-second cache, the refusal limit,
  ADR 0005. The Python package does not change.
- Any change to the CLI: `create-key`, `list-keys` and `revoke-key` keep their options, output and rules. The operator
  is bound neither by the grant rule nor by the active-key bound, as the operator is not bound by safety rule 1.
- Renaming or extending a key, automatic rotation, per-key request limits or cost budgets (as in spec 0020).
- Issue #3's machine identity: a key is still a principal inside one company (spec 0020, Decision 10).
- Keys for a personal space (spec 0020, Decision 7).
- A mail to the company's admins when a key is created or revoked (the audit row and the list are the trail; Decision
  12).
- Revoking a member's keys when the member leaves (Decision 15).
- An HTTP endpoint for the operator, or one that acts across companies.
- `GET /auth/options`: unchanged (the screen learns that keys are on from the caller's permissions, Decision 4).
- Pruning old key rows (spec 0020, Decision 11).

## Contract

### General rules

Every rule of the company API holds (spec 0005, General rules; spec 0015): request bodies are `application/json`, at
most 8 KiB, a JSON object, unknown members ignored, else `400 {"error":"invalid_request"}`; another charset is the `415`
of spec 0008; every answer, the `201` with the key included, carries `Cache-Control: no-store` and `Pragma: no-cache`;
an error is `{"error":"<code>"}`. Before any check below, a request over the per-IP `general` limit (Limits) gets
`429 {"error":"too_many_requests","retry_after_seconds":n}` with `Retry-After`, as every endpoint does (spec 0008).

Every endpoint below acts on the token's company (its `org_id`), checked against the database on every call by
`CompanyAccess.AuthorizeAsync` with the permission `keys:manage`:

- No valid access token: `401` with an empty body (the route group's `RequireAuthorization()`). An API key is not a
  JWT, so a request that carries one gets the `401` of a malformed bearer token: the same status, headers and body,
  which `ApiKeyReachTests` compares (spec 0020, What a key reaches). This spec pins no header value of its own.
- The token's space is a personal space: `403 forbidden`.
- The database does not grant `keys:manage` in the token's company: `403 permissions_changed` when the token claims it,
  else `403 forbidden` (the rules of `CompanyAccess`).

Nothing below changes the other company endpoints, the login, refresh, switch, sign-up, provider, settings or account
endpoints, their bodies or their status codes.

### The switch

The three endpoints are mapped only when the manifest active at the start turns keys on (`api_keys.enabled: true`), as
`POST /auth/keys/verify` is (spec 0020, Manifest; decisions log D18). With keys off, every method on each of the three
paths answers exactly as the same method on an unmapped path under `/auth/org` (for example `/auth/org/no-such-path`),
with or without a token: the same status, headers and body, under the same per-IP policy. The OpenAPI document is
0.5.0's, and the catalog holds no `keys:manage`.

With keys on and no valid verifier secret, the three endpoints still work (managing keys does not use the secret);
`/auth/health` says `Degraded` and verification answers `503 api_keys_unavailable`, as in 0.5.0.

### The permission `keys:manage` (changes spec 0005, Concepts; Decision 14)

- **While keys are on** it is a fifth built-in permission, beside `members:manage`, `roles:manage`, `org:manage` and
  `org:delete`: in the catalog whether or not the manifest lists it. A role that holds `*` holds it, so the
  `permissions` of `GET /auth/me` and of the access token of every such member gain `keys:manage`, as they gained
  `org:delete` in spec 0008. `GET /auth/org/roles` lists it in `catalog`, and safety rule 1 applies when a role is given
  it (`Actor.MayGrant`).
- **While keys are off** it is not in the catalog. A stored role that holds it grants nothing and does not show it
  (`PermissionCatalog.Expand` and `Visible` drop names outside the catalog, as for any name that has left it), and saving
  a role with it is `400 unknown_permission`. A role replaced while keys are off loses it, as any name outside the
  catalog (spec 0005). A role that still stores it holds it again when keys are turned back on, as a name that returns
  to the catalog is granted again (the same behaviour as residual risk 80 for a key's permissions); an operator who
  turns keys off and on again checks the roles.
- **Never in a personal space.** A personal space never holds `keys:manage`: the private permissions drop every
  built-in, and while keys are on that list includes `keys:manage`.
- **The name is reserved.** A manifest that lists `keys:manage` under `permissions` while `api_keys` is off is invalid
  (the last valid manifest stays and `/auth/health` says `Degraded`, spec 0005); while keys are on, listing it there
  changes nothing, as listing `org:delete` does today. In `private.permissions` it is refused as every built-in is; in a
  default role it is accepted only while keys are on (only then is it in the catalog).
- **Never on a key.** `POST /auth/org/keys` refuses it as a built-in (`400 invalid_permissions`), and so does
  `create-key`: the CLI's rule ("names a built-in permission") does not change, but while keys are on the built-ins it
  refuses are five. A product's code should not check it: it guards Auth-Core's own API, which never accepts a key.
- **Who holds it at the start.** The shipped manifests (`deploy/auth.yaml`, `samples/notes-api/auth.yaml`) give the
  first admin `*`, so their admins hold it with no change. A product whose admin role lists permissions one by one adds
  `keys:manage` to that default role for new companies; in an existing company, a member whose role holds `*` adds it to
  a role (rule 1). A company with no member holding `*` cannot give it to anyone, as with `org:delete` today; the
  operator issues and revokes that company's keys with the CLI (`create-key`, `revoke-key`), and no member can revoke
  them.

### Storage (changes spec 0020, Storage)

One migration (real current id) adds two columns to `ApiKeys`:

| Column | Rule |
| --- | --- |
| `CreatedBy` | `uuid`, null; foreign key to the accounts table, `ON DELETE SET NULL`, as `Invitations.InvitedBy`. The member who created the key through the API; null for a key made by the CLI, and after the creator's account is deleted |
| `CreatedVia` | `varchar(8)`, not null, with a check constraint that allows only `cli` and `api`. The migration sets `cli` on every existing row; the column keeps no default, so every writer names it |

`CreatedBy` gets an index: the `SET NULL` of an account deletion and the list's lookup of current members read by it.
`create-key` writes `cli` and null; nothing else of the CLI changes. The key format, the hash, `ExpiresAt`,
`RevokedAt`, `ExpiryRecordedAt` and the cascade with the company do not change. A key is **active** as in spec 0020.
Nothing changes a key's row when its creator leaves the company, changes role or deletes the account, except the
`SET NULL` above (Decision 15).

### `GET /auth/org/keys`

Auth: the General rules. Reads nothing else and writes no row.

```json
200 {"keys": [{"id": "k3v9q2m8x1c7d4f0", "label": "eval bot", "permissions": ["notes:read"], "state": "active",
               "created_at": "2026-12-04T10:00:00Z", "expires_at": "2026-12-11T10:00:00Z", "revoked_at": null,
               "created_via": "api", "created_by": {"user_id": "<uuid>", "email": "admin@example.com"}}],
     "max_lifetime_days": 90, "active_limit": 100}
```

- **Which keys:** every active key of the token's company, and the 100 most recent of its other keys (expired or
  revoked). Members can make at most 100 active keys (`POST` step 8), so a company whose keys come from its members gets
  at most 200 rows. The operator's CLI is not bound: a company to which the operator issued more than 100 active keys
  gets all of them (Decision 7). Newest first by `created_at`, then by `id`, as `list-keys`.
- **`permissions`:** the stored names that the active manifest's catalog still holds, in the stored order: what
  verification grants now (Decision 8). `list-keys` keeps printing the stored names.
- **`state`:** `active`, `expired` or `revoked`, by the rule of `list-keys` (revoked wins over expired).
- **Times:** ISO 8601 UTC with `Z`, seconds precision (`ApiKeyFormat.Timestamp`); `revoked_at` null until revoked.
- **`created_via`:** `cli` (the operator made it) or `api` (a member made it).
- **`created_by`:** `{"user_id", "email"}` when `CreatedBy` is set and that account is a member of the token's company
  now; `null` otherwise. So the screen says "the operator" for `cli`, the address for a current member, and "a former
  member" for `api` with `null` (Decisions 9 and 15).
- **`max_lifetime_days`:** the active manifest's value, so the screen can offer only valid lifetimes. **`active_limit`:**
  the constant 100 (Decision 7).
- Never the key, its secret part or its hash.

### `POST /auth/org/keys` — `{"label", "permissions", "days"}`

The checks, in this order:

1. No valid access token: `401` (General rules; a key included).
2. The permission check of the General rules: `403 forbidden` or `403 permissions_changed`.
3. The body: a JSON object with `label` a string, `permissions` an array of strings and `days` a JSON number written
   without a fraction or an exponent. A missing member, `null`, another type (`"days": "7"`, `"permissions": null`, a
   permission that is not a string), a number with a fraction or an exponent (`7.5`, `7.0`, `7e0`), or a body that is
   not a JSON object: `400 invalid_request`. A string that is present is read as it is, the empty string included
   (it is judged at step 4, not taken as missing).
4. The field rules of `create-key`, in its order, each `400` with the code `create-key` prints:
   - `invalid_label`: the label breaks the company-name rule of spec 0005 (`NameInput`): empty, over 100 characters, a
     control or format character, or white space at the start or the end.
   - `invalid_permissions`: the array is empty, has an empty string or a duplicate, names `*`, names a built-in
     permission (the five of this spec while keys are on), or names a permission the catalog does not have. Names
     compare ordinally, so a name that differs from a catalog name only in case is a name the catalog does not have.
   - `invalid_lifetime`: `days` is below 1 or above the manifest's `max_lifetime_days`, whatever its size (`0`, `-0`,
     `-1`, and a number too large for any integer type included).
5. The session of this device, judged as the settings endpoints of spec 0012 judge it (`SettingsCallers.ReadAsync`, or
   the same checks): the refresh cookie names a live session of this account, the account exists, and the session is
   the one of the token's company and of the caller's membership there (the same company and the same `JoinedAt`, spec
   0012 Amendment B2). Otherwise `401 {"error":"session_required"}`: the cookie of a session in another space of the
   same account does not open this company's window. A membership gone since step 2 is `403 permissions_changed`, the
   company API's answer for it (where `SettingsCallers` would say `no_membership`). The window is closed:
   `403 {"error":"confirmation_required"}` (Decision 16).

   The fields are judged before the session, the reverse of the settings endpoints, which judge the session first.
   This is deliberate: a form error is shown without first sending the person through "Confirm it's you", and the
   session check reads nothing from the body.
6. In one transaction:
   - `CompanyGuard.EnterAsync` with `keys:manage` locks the company and reads the caller again. A company deleted
     while the request waited: `404 not_found`, as the role and invitation endpoints answer it. A caller who is no
     longer a member or no longer holds `keys:manage`: `403 permissions_changed`.
   - The session is read again by its token, with the clock read after the lock, as `SettingsCallers.ReadAgainAsync`
     reads it: gone (a sign-out, a revoked session): `401 session_required`; its window closed:
     `403 confirmation_required` (Decisions 11 and 16).
7. **The grant rule.** Every requested permission must be one the caller holds in this company as step 6 read it (the
   role's permissions expanded against the active catalog, `*` meaning the whole catalog: `TenantContext.Holds`).
   Otherwise `403 {"error":"permission_not_held"}`. The token's `permissions` claim plays no part (Decision 2).
8. **The active-key bound.** The company already has 100 active keys (made by the CLI or the API):
   `409 {"error":"key_limit_reached"}` (Decision 7).
9. Done: the row (`CreatedBy` the caller, `CreatedVia` `api`) and `api_key.created` are written in the same
   transaction. Nothing deletes the caller's account meanwhile. A removal and a company deletion take the company lock,
   which this transaction holds. A self-deletion of a company member is refused under the address lock
   (`403 company_member`). The start-up cleanup deletes only accounts with no membership. So the foreign key of
   `CreatedBy` always finds the account. `ExpiresAt` is the creation time, to the second, plus `days` days, as for `create-key`. The answer:

   ```json
   201 {"id": "k3v9q2m8x1c7d4f0", "key": "authcore_k3v9q2m8x1c7d4f0_Zr8f...", "label": "eval bot",
        "permissions": ["notes:read"], "created_at": "2026-12-04T10:00:00Z", "expires_at": "2026-12-11T10:00:00Z"}
   ```

   The key is in this answer once. No other answer, log line or audit field holds it, and no endpoint shows it again
   (the key travels only in this body, which no log of Auth-Core or of ASP.NET Core writes).

A refused creation writes nothing and no audit row, as a refused role creation does. The codes `invalid_label`,
`invalid_permissions` and `invalid_lifetime` are those of `ApiKeyErrors`; `key_limit_reached` is new (`409`).

### `DELETE /auth/org/keys/{id}`

The checks, in this order:

1. No valid access token: `401`; the permission check: `403 forbidden` or `403 permissions_changed` (General rules).
2. `{id}` is not exactly 16 characters of `a-z0-9` (`ApiKeyFormat.IdAlphabet`, `IdLength`): `404 not_found`. A whole
   key pasted into the path is one of these. Auth-Core's own code never echoes or logs it. ASP.NET Core's request lines
   (`Microsoft.AspNetCore.Hosting.Diagnostics` at `Information`, routing at `Debug`) carry the path; the shipped
   configuration keeps them off (`Microsoft.AspNetCore` at `Warning` in `appsettings.json`), and an operator who lowers
   that level logs the path (Decision 17, residual risk 84).
3. In one transaction: `CompanyGuard.EnterAsync` with `keys:manage` (a company deleted meanwhile `404 not_found`, a lost
   permission `403 permissions_changed`, as in creation step 6), then the key's row by its id **and** the token's company, locked for update. None (an unknown id, or a key of
   another company): `404 not_found`, the same answer.
4. An already revoked key: `204`, nothing written (as `revoke-key` writes nothing for one). Otherwise `RevokedAt` is set
   and `api_key.revoked` written in the transaction; `204`. An expired key can be revoked (the row is written), as with
   `revoke-key`.

Revocation needs no confirmation window and is not bound by the grant rule: any holder of `keys:manage` may revoke any
key of the company, one the CLI made or another member made included (Decision 6). A backend refuses a revoked key
within 30 seconds (spec 0020, Revocation and expiry; unchanged).

### What a key reaches (changes nothing in spec 0020)

- A request that carries a key on any of the three paths gets the `401` of a malformed token, before any handler runs
  (OpenIddict's validation; spec 0020, What a key reaches). The test of spec 0020 criterion 17 enumerates the endpoints
  that require authorization from the endpoint data source, so it covers these three without a new list.
- `keys:manage` can never be on a key (both issuing paths refuse built-ins). So even a later change that let a key reach
  Auth-Core's own API would find no key holding the permission.
- So no key creates, lists or revokes keys: a program cannot extend its own life or make a sibling key.

### When the creator leaves or loses the permission (Decision 15)

- The key stays as it is: it belongs to the company, not to the member who made it (a key is its own principal, spec
  0020). Removing the member, changing their role, deleting their account or changing the roles in the manifest revokes
  no key and takes no permission from a key. The grant rule is checked at creation only.
- What the admins see: `created_by` turns `null` as soon as the creator is no longer a member of the company (the list
  then says "a former member"); the account's deletion also sets `CreatedBy` to null. Any holder of `keys:manage` can
  still revoke the key (Decision 6). A company can so hold a key with a permission no remaining member holds; the
  list's "A former member" is the cue to judge it.

### Audit events (changes spec 0020, Audit events)

No new kind: 37 in all.

| Kind | Written by this spec when | Fields |
| --- | --- | --- |
| `api_key.created` | `POST /auth/org/keys` succeeds, in its transaction | `actor_user_id` the caller, `org_id`, `org_name`, `details.key_id`, `details.label`, `details.permissions`, `details.expires_at`, `details.via` `api` |
| `api_key.revoked` | `DELETE /auth/org/keys/{id}` revokes a key, in its transaction | `actor_user_id` the caller, `org_id`, `org_name`, `details.key_id`, `details.via` `api` |

The endpoints put `via` `api` in `Details` themselves: `AuditLog.Build` adds `via` `cli` only when the actor is the
operator, and adds nothing for a member. The rows the CLI writes do not change (`details.via` `cli`, no actor). `api_key.expired` and
`api_key.verification_refused` do not change. Refusals write no row. No row and no field holds a key, a secret part or
a hash.

### Limits

`RatePolicies.Classify` does not change: the three paths fall under the `general` policy of spec 0008 (300 requests a
minute per address), as the other company endpoints. No new in-memory limiter. The bounds of this spec are in the
database: members can make at most 100 active keys per company (checked under the company lock), and the list shows at
most 100 non-active keys (Decision 7).

### OpenAPI

With keys off: unchanged from 0.5.0. With keys on, three operations under the company group, tagged `API keys`, each
with `ProducesGuarded()`: the list (`200`); the creation (`ReadsJson` of its request, `201`, `400` with
`invalid_request`, `invalid_label`, `invalid_permissions`, `invalid_lifetime`, `401 session_required`, `403` with
`confirmation_required` and `permission_not_held`, `404 not_found`, `409 key_limit_reached`; `ReadsRefreshCookie` for the session of this
device); the revocation (`204`, `404 not_found`). The `429 too_many_requests` is covered as on every other endpoint, by
the document's description; with keys on, that description's list of built-in permissions names `keys:manage` too. The
counts pinned by `OpenApiHardeningTests` (keys off) stay 0.5.0's; `ApiKeyOpenApiTests` pins the on case (criterion 4).

### Configuration and health

No new setting. `max_lifetime_days` comes from the manifest as in spec 0020; the active-key bound and the list bound are
constants of this release. `/auth/health` does not change.

### Python package and sample backend

No change in `clients/python` or in `samples/notes-api`'s code: a key made through the API verifies exactly as one made
by the CLI, and the verification answer does not say who made it. The comment of the `api_keys` line in
`samples/notes-api/auth.yaml` and `deploy/auth.yaml` says that company admins also issue keys on the product's screen.

### Sample frontend (`samples/notes-web`)

- **The way in.** A link "API keys" in the notes header, beside "Team" and "Settings", for a member whose
  `GET /auth/me` says `org_kind` `organization` and whose `permissions` hold `keys:manage`. With keys
  off the permission does not exist, so the link is never shown; the sample does not read `GET /auth/options` for it.
- **`/keys`** (new, behind the auth guard), title "API keys". A member without `keys:manage` who opens it sees "You
  cannot manage this company's API keys." and nothing else.
- **The list**, from `GET /auth/org/keys`: one row per key with its label, its id, its permissions, its state
  ("Active", "Expired" or "Revoked"), its expiry date, its creation date and who made it ("You", the member's address,
  "A former member" or "The operator"). Active keys come first. An active key has "Revoke".
- **Revoke** asks inline first, as "Remove" does on the team screen: "Programs that use this key stop working within 30
  seconds." with "Revoke" and "Cancel". After `204` the list is read again; a `404` reads it again too.
- **"Create a key"**, a form: the label; the permissions as checkboxes, one per product permission the member holds
  (their `permissions` without the five built-ins); the lifetime in days, a number from 1 to `max_lifetime_days` of the
  list, 30 by default (or the maximum when it is lower). The form says "A key can do only what you can do." When the
  company has `active_limit` active keys, the form is replaced by "This company has the most active keys it may have.
  Revoke one first."
- **Confirming it's you** (Decision 16). Before sending, the screen reads `GET /auth/me`. When `confirmed_until` is
  `null` or past, the dialog of spec 0012 ("Confirm it's you", `ConfirmDialog`) opens. After a password confirmation
  the creation goes on at once. After a provider confirmation the browser comes back to `/keys` with the window open and
  the person clicks "Create" again: the one-shot flag of the return screen gains the target `confirm_keys`, and, as
  before, carries no ticket and no form value. A `403 confirmation_required` from the creation opens the dialog too.
- **The key, once.** After `201` a panel shows "Copy this key now. You will not see it again.", the key in a read-only
  field, "Copy" and "Done". The key lives in the component's memory only: never in storage, a cookie, the URL, the
  router's navigation state or the history entry. "Done", leaving the screen or a reload drops it; the list is read
  again.
- **Answers of the creation.** `400 invalid_label` "Give the key a name of 1 to 100 characters, with no space at the
  start or the end."; `400
  invalid_permissions` "Choose at least one permission."; `400 invalid_lifetime` "Choose a lifetime from 1 to {n}
  days."; `403 permission_not_held` "You can only give a key permissions you have yourself." and the screen reads
  `GET /auth/me` again; `409 key_limit_reached` as the form's sentence above; `401 session_required` signs the person
  out as on `/settings`; `403 permissions_changed`, `403 forbidden` and `404 not_found` (the company is gone) as on the
  team screen; `429` shows the wait. Each
  button is disabled while its request is in flight.
- Texts in `texts.ts`, English, as in spec 0007. Unit specs beside the page; a Playwright spec `15-keys.spec.ts`.

### End-to-end script

`scripts/e2e-api-keys.sh` gains, on the same stack: the development admin signs in (so the window of Decision 16 is
open), lists, creates a
key through `POST /auth/org/keys`, and the key gets `200` at `GET /api/notes`; the key itself on `GET`, `POST` and
`DELETE /auth/org/keys` gets `401`; `list-keys` shows the same key; `DELETE /auth/org/keys/<id>` revokes it and, after
31 seconds, the sample answers `401`; the audit table holds `api_key.created` and `api_key.revoked` with `via` `api` and
the admin as actor, and no row holds the key's secret part; `docker compose logs` of every service holds no secret
part. The CLI sequence of spec 0020 stays in the script unchanged.

### Documents

- `docs/security/threat-model.md`: the rows and residual risks of "Threat-model additions" below; the API keys section's
  introduction names the company admins beside the operator.
- `docs/operations/api-keys.md`: a section "Company admins manage their own keys" (the permission, who holds it, the
  grant rule, the active-key bound; `list-keys` shows their keys too, with no creator column).
- `docs/integration/angular.md`: a section "API keys (spec 0021)": the three endpoints, the window, the key shown once
  and kept in memory only.
- `docs/superpowers/specs/0012-github-and-managing-logins.md` is not edited; this spec states that the confirmation
  window now also covers key creation (Decision 16).
- `CHANGELOG.md` (0.6.0: the endpoints, the permission, that tokens of `*` roles gain `keys:manage` while keys are on,
  the reserved name, the migration), the README's feature list, and the site's summary files at the release
  (CLAUDE.md, Release condition).
- `docs/decisions-log.md`: this spec's decisions as D37 onward, and a line under D9 that spec 0021 reverses it.

## Acceptance criteria (Done when)

The switch and the permission

1. With keys off, `GET`, `POST`, `PUT` and `DELETE` on `/auth/org/keys` and `/auth/org/keys/<16 chars>`, with and
   without a valid token, get exactly the status, headers and body of the same request to `/auth/org/no-such-path`; the
   OpenAPI document equals 0.5.0's; the catalog of `GET /auth/org/roles` and the `permissions` of `GET /auth/me` for a
   `*` admin hold no `keys:manage`; every test of 0.5.0 stays and passes. A test of 0.5.0 changes only where this spec
   changes what it pins, and none is deleted: `ApiKeyOpenApiTests`, `ApiKeyFeatureOffTests`, `ApiKeyTableTests`,
   `ApiKeyCliTests` and `ApiKeyTestBase` (the plan names each change). Guard: integration (`OrgKeysFeatureOffTests`).
2. With keys on (Decision 14), `keys:manage` is in the catalog, a `*` role grants it (in `GET /auth/me` and in a new
   access token), and a member holding `roles:manage` but not `keys:manage` gets `403 permission_not_held` when giving
   it to a role. A personal space never holds it (`GET /auth/me` of a personal space). With keys off, a stored role
   holding it grants nothing and does not show it, and saving a role with it is `400 unknown_permission`; turned on
   again, that role grants it again. A manifest listing it under `permissions` is invalid while keys are off and
   accepted while they are on. Guard: integration (`KeysPermissionTests`) and `ManifestParserTests`.
3. `keys:manage` is refused on a key: `create-key` answers `invalid_permissions` and `POST /auth/org/keys` answers `400
   invalid_permissions`. Guard: `ApiKeyCliRefusalTests`, `OrgKeyCreateTests`.
4. With keys on and no valid verifier secret, the list, a creation and a revocation work while `/auth/health` says
   `Degraded`. Every answer of the three endpoints (`200`, `201`, `204` and each error) carries
   `Cache-Control: no-store` and `Pragma: no-cache`. A body over 8 KiB is `400 invalid_request` and another charset
   `415`. The migration leaves every row of 0.5.0 with `CreatedVia` `cli` and `CreatedBy` null, and the check
   constraint refuses any other `CreatedVia`. The OpenAPI document with keys on lists the three operations with the
   answers of the OpenAPI section. Guard: integration (`OrgKeyContractTests`), `ApiKeyOpenApiTests` (keys on: the on
   case's counts pinned).

Listing

5. `GET /auth/org/keys` answers the shape above: newest first, `state` by the `list-keys` rule, `permissions` filtered by
   the catalog, `created_via`, `created_by` set only for a current member (a CLI key, a key of a removed member and a
   key of a deleted account each `null`), `max_lifetime_days` and `active_limit`. With 3 active and 150 revoked keys it
   lists the 3 and the newest 100 revoked; with 120 active keys made by the CLI and 150 revoked, the 120 and the newest
   100 revoked. Keys of another company are never listed. No answer holds the key, its secret part or its hash (hex or
   base64). Guard: integration (`OrgKeyListTests`).
6. Each endpoint answers `401` without a token and with an active key; `403 forbidden` for a personal space and for a
   member without `keys:manage`; `403 permissions_changed` for a member whose token claims `keys:manage` but whose role
   no longer holds it. A malformed id sent by a member without `keys:manage` is `403 forbidden`, not `404` (the
   permission is judged first). A request over the `general` limit is `429 too_many_requests` with `Retry-After`. Guard:
   integration (`OrgKeyAccessTests`).

Creating (issue #11, requirement 1)

7. A creation answers `201` with the fields above; the key matches the pattern of spec 0020; the row holds the id, the
   SHA-256 of the key, `CreatedBy` the caller and `CreatedVia` `api`; `api_key.created` with the caller as actor and
   `via` `api` is written in the same transaction; the key verifies at `POST /auth/keys/verify` as active with exactly
   the requested permissions and the expiry `days` days after creation. Guard: integration (`OrgKeyCreateTests`).
8. Each refusal of steps 3 and 4 gets its status and code and writes no row of any table: `400 invalid_request` for a
   body that is not an object, a missing member, `"days": "7"`, `"days": 7.5`, `"days": 7.0`, `"days": 7e0`,
   `"permissions": null` and a non-string permission; `400 invalid_label` for `""`, a label of 101 characters and a
   label with a trailing space; `400 invalid_permissions` for an empty array, an empty item, a duplicate, an unknown
   permission, a catalog name in other case, `*` and each of the five built-ins; `400 invalid_lifetime` for `days` `0`,
   `-0`, the maximum plus one and `99999999999999999999`. Guard: integration (`OrgKeyCreateTests`).
9. The grant rule: a member whose role holds `keys:manage` and `notes:read` gets `403 permission_not_held` for
   `notes:write` and `201` for `notes:read`; a `*` admin may grant every product permission; a member whose token
   claims `notes:write` while the role no longer holds it gets `403 permission_not_held`; a refusal writes nothing.
   Guard: integration (`OrgKeyGrantRuleTests`).
10. Changes that land while a creation waits for the company lock (the test holds the lock, commits the change, then
    releases): the caller's removal, and a role change that takes `keys:manage` away, give `403 permissions_changed`; a
    role change that takes a requested permission away gives `403 permission_not_held`; the company's deletion gives
    `404 not_found`; a sign-out of the session gives `401 session_required`; the end of the window gives
    `403 confirmation_required`. Nothing is written in any of them. The same company deletion while a revocation waits
    gives `404 not_found`. Guard: integration (`OrgKeyRaceTests`).
11. The window (Decision 16): without the refresh cookie `401 session_required`; with the refresh cookie of a session of
    the same account in another space (its personal space, or another company) `401 session_required`; at 5 minutes and
    one second after the sign-in (a controlled clock) `403 confirmation_required`, nothing written; after
    `POST /auth/account/confirm`, `201`. Guard: integration (`OrgKeyConfirmationTests`).
12. The bound: with 100 active keys (some made by the CLI) the creation is `409 key_limit_reached`; revoked and expired
    keys do not count; two creations sent at once when 99 are active give one `201` and one `409`. Guard: integration
    (`OrgKeyLimitTests`).

Revoking (issue #11, requirement 5)

13. `DELETE /auth/org/keys/{id}` revokes and writes `api_key.revoked` with the actor and `via` `api`; again, `204` with
    nothing written; an expired key is revoked and written; an unknown id, a key of another company, a malformed id and
    a whole key in the path each get `404` with the body `{"error":"not_found"}` and nothing written. Under the shipped
    log configuration the whole key appears in no log line; with every category at Trace it appears only in lines of the
    `Microsoft.AspNetCore` categories (Decision 17). The next verification of a revoked key is `active: false`; a key
    made by the CLI and a key with a permission the revoking member does not hold are revoked too. Guard: integration
    (`OrgKeyRevokeTests`).

Keys never manage keys (brief rule; issue #11, requirement 8)

14. A valid active key sent to each of the three endpoints, with every method they map, gets the `401` of a malformed
    bearer token (the same status, headers and body), and no row of `ApiKeys` is read or written. Guard:
    `ApiKeyReachTests`, its code unchanged: it enumerates the endpoint data source with keys on, so the three routes are
    in its run.

The creator leaves (Decision 15)

15. After the creator is removed from the company, after their role loses `notes:read`, and after their account is
    deleted, the key still verifies as active with its permissions; the list shows `created_via` `api`, and
    `created_by` names the creator while they are still a member (after the role change) and is `null` after the
    removal and after the account deletion (Decision 15); `CreatedBy` is null after the account deletion; a key manager
    who is not the creator revokes the key (`204`). Guard: integration (`OrgKeyCreatorTests`).

Audit and logs (issue #11, requirement 7)

16. `AssertNoSecretsAsync` passes after every flow of this spec; a test that captures every log line (every level down to
    Trace) across the list, a creation, each refusal of criterion 8 and a revocation finds neither the key nor its
    secret part. A key pasted into the path is criterion 13's case. Guard: `ApiKeyAuditTests`, `ApiKeyLogTests`
    (extended).

Sample and end to end

17. The sample's unit specs: the link shows only with `keys:manage` in a company; the list's rows and "who made it"; the
    dialog opens when `confirmed_until` is null or past and after `403 confirmation_required` (Decision 16); the key is
    shown once and is in no storage, cookie, URL or navigation state, and is gone after "Done"; each answer's sentence;
    the inline revoke confirmation; the return screen's `confirm_keys` target lands on `/keys` and sends nothing else.
18. `15-keys.spec.ts`, the extended `scripts/e2e-api-keys.sh` and `scripts/e2e-notes.sh` (regression) pass on a clean
    stack.

Documents and release

19. The documents of the list above are updated; the whole suite passes on Windows and on Linux
    (`scripts/test-linux.sh`), the sample's tests pass, and `scripts/check-docs.py` passes.

### Acceptance map for issue #11

| Issue #11 requirement | Where in this spec | Criteria |
| --- | --- | --- |
| 1. HTTP issuing for company admins; nobody grants a key more than they hold | `POST /auth/org/keys` steps 4, 6 and 7 | 3, 7, 8, 9, 10 |
| 2. Shown once, hash only | `POST /auth/org/keys` step 9; Storage unchanged | 4, 7, 16, 17 |
| 5. Revocation in a bounded time | `DELETE /auth/org/keys/{id}`; spec 0020's 30 seconds | 13, 18 |
| 7. Audit; the key never in logs | Audit events | 7, 13, 16 |
| 8. Opt-in, off unchanged, existing flows unchanged | The switch; What a key reaches | 1, 6, 14 |

## Decisions

1. **The endpoints live in the company API, under `/auth/org/keys`.** They act on the token's company with the same
   access check, the same company lock and the same answers as invitations, members and roles. Rejected: a separate
   `/auth/keys` tree (it would need access rules of its own and sit beside the verification path, whose caller is a
   backend, not a person). This reverses spec 0020, Decision 9.
2. **The grant rule reads the database under the company lock, and answers `permission_not_held`.** The permissions are
   those `CompanyGuard.EnterAsync` reads after the lock, so a demotion committed before the lock is seen and none can
   interleave. `permission_not_held` already means "you do not hold what you are giving" (safety rule 1), so the
   screen handles one code. Rejected: the token's `permissions` claim (up to 10 minutes stale, spec 0005); a new code
   with the same meaning.
3. **The field refusals reuse the codes of `create-key`** (`invalid_label`, `invalid_permissions`, `invalid_lifetime`),
   so a refusal means the same from the CLI and the API (as `Outcome` intends), and the screen can name the field.
   Rejected: `invalid_request` for all three (the screen could not say which field is wrong).
4. **`keys:manage` is in the catalog only while keys are on** (with Decision 14). Off then stays 0.5.0
   in every answer (the catalog, tokens, `GET /auth/me`), and the frontend learns that keys are on from the caller's
   permissions without `GET /auth/options` changing. Rejected: always in the catalog (every `*` admin of a product
   without keys would gain a permission for screens that answer as unmapped paths).
5. **The name `keys:manage` is reserved** in `permissions` while keys are off, so a product cannot give it a meaning of
   its own that a later switch-on would turn into key management. Risk: a 0.5.0 manifest that declares a product
   permission of that exact name becomes invalid on upgrade; the release notes say so.
6. **Revoking needs only `keys:manage`**: no confirmation window and no grant rule. Taking access away grants nothing,
   and a leaked key must be stoppable at once by any key manager, whoever made it. Residual: script in a key manager's
   page can revoke the company's keys (noisy, audited, undone by issuing new keys).
7. **Members make at most 100 active keys per company, and the list shows the active keys plus the newest 100 others.**
   A self-service endpoint lets every holder of the permission write rows; the bound caps the active keys members can
   make, and so the list a company of member-made keys gets (at most 200 rows). Constants, not settings (no product has
   asked; easy to raise later). The CLI is not bound, as the operator is not bound by rule 1: a company to which the
   operator issues more than 100 active keys gets them all in the list, and its members can make none until it has
   fewer than 100. Rejected: no bound; a setting.
8. **The list shows the permissions verification grants now**, the stored names that the catalog still holds, so the
   screen never promises a permission the key no longer has. `list-keys` keeps the stored names (CLI unchanged).
9. **`created_by` names only a current member**; `created_via` tells the operator's keys from members'. A former
   member's address may have changed or the account may be gone, and the company has no claim on it any more; the
   audit row keeps the actor's id. Rejected: copying the creator's address into the key row (a personal address kept
   after the account's deletion).
10. **Verification, the key and the package do not change.** A key made over HTTP is the same key; ADR 0005 holds as is.
11. **The window is checked again after the company lock**, with the clock read there, as the connect and the unlink of
    spec 0012 do, so a window that closes while the request waits does not let it through (Decision 16).
12. **No mail when a key is created or revoked.** The audit row names the member, and the list shows every key with
    who made it. Rejected for now: a mail to every key manager (a new mail kind with its own limits and texts; a later
    spec can add it). Residual risk 82.
13. **The per-IP `general` policy is enough**: creation is bounded by the window, the grant rule and the active-key
    bound, and the list by Decision 7. `RatePolicies.Classify` stays as it is.
14. **`keys:manage`, a new built-in permission, guards the three endpoints** (owner decision, 2026-12-04). What the
    company admin sees: the product's admins (the role with every permission) manage keys at once, and an admin can
    give "may manage keys" to a narrower role, such as one for the person who runs the company's integrations, without
    letting them rename the company. The key's user sees nothing different. Why: issuing a credential that lasts up to
    a year is a different trust from renaming the company, and a product should be able to give one without the other.
    Cost: tokens of `*` roles gain a permission while keys are on (as `org:delete` did in spec 0008), and a product
    whose admin role lists permissions one by one must add it. Rejected: `org:manage` (whoever may rename the company
    could issue keys, and nobody else could).
15. **A key stays when its maker leaves the company or loses the permission; it belongs to the company** (owner
    decision, 2026-12-04). What the company admin sees: the list keeps the key and says "A former member" made it, and
    the admin decides whether to revoke it. The key's user sees the program keep working. Why: a key is the company's
    program, not a person (spec 0020); a program in production should not stop because an employee left; keys made by
    the operator have no maker at all; and the grant rule judges what the maker could give at that moment, as an
    invitation sent by a member stays valid after they leave. Cost: residual risk 83. Rejected: automatic revocation
    (removing a member or changing their role would stop every key they made within 30 seconds, with no warning to
    whoever runs the program; it would need the member removal, the role change and the account deletion of specs
    0005, 0010 and 0015 to revoke keys in their transactions, and a rule for a role change that removes only some of a
    key's permissions). Not in this release: a "revoke this member's keys" action at removal.
16. **Creating a key needs the confirmation window of spec 0012** (owner decision, 2026-12-04). What the company admin
    sees: who signed in or confirmed in the last five minutes creates at once; otherwise "Confirm it's you" asks for
    the password (or "Confirm with {Provider}") first. Listing and revoking need no confirmation. The key's user sees
    nothing different. Why: a key outlives the session that made it, by up to `max_lifetime_days`, so script injected
    into the product's page (an XSS) that could mint one would turn a few minutes of access into months; the window
    limits that to the five minutes after a sign-in or a confirmation, at the cost of one dialog at most per five
    minutes. It is the rule spec 0012 chose for connecting a provider, the other action that adds a lasting way in.
    Rejected: the permission only (residual risk 82 would cover the whole session); a confirmation at every key, as
    deleting the company asks (stricter for accounts with a password, but for accounts that sign in through a provider
    a round trip at every key, while a script can already drive a silent round trip at a provider that asks for no
    fresh sign-in, residual risk 71).
17. **For a key pasted into the revocation path, the promise not to log it holds under the shipped log
    configuration.** (owner decision, 2026-12-04) Auth-Core's own code never logs it. ASP.NET Core's request lines carry the path, and
    `appsettings.json` keeps `Microsoft.AspNetCore` at `Warning`, which turns them off. Rejected: a log floor or a
    redaction of the framework's request line in code. It would override a level an operator lowered to debug, and it
    is new code outside the three endpoints for a mistake the person repairs by revoking the key. The proxy's access
    log keeps the URL anyway, and no change in Auth-Core covers that. Residual risk 84.

### Settled in this spec

- Any holder of `keys:manage` sees the address of a current member who made a key, even without `members:manage`: they
  are members of the same company, and the key's maker is what they need to judge it.
- A refused creation writes no audit row, as a refused role creation does not.
- Revoking an already revoked key is `204` with nothing written, as `revoke-key` prints "already revoked" and exits `0`.
- Keys are listed only to holders of `keys:manage`; the other members of the company do not see them.

## Threat-model additions

Rows for the API keys section of `docs/security/threat-model.md`:

| | Threat | Mitigation | Residual |
| --- | --- | --- | --- |
| S | Script in a key manager's page (XSS) mints a key and sends it away | Creation needs the confirmation window of this device's session (Decision 16), the grant rule caps the key at the member's own product permissions, the key is listed with its maker and recorded in `api_key.created` with the member as actor (`OrgKeyConfirmationTests`, `OrgKeyCreateTests`) | Within five minutes of a sign-in or a confirmation, or through a silent provider round trip, such a script can mint a key that works until it is revoked or expires; no mail tells the admins (residual risk 82) |
| E | A member grants a key more than they hold | The grant rule against the database's permissions, read again under the company lock; built-ins and `*` refused (`OrgKeyGrantRuleTests`) | |
| E | A key manages keys | A key is not a JWT, so all three endpoints answer it `401` (`ApiKeyReachTests`, enumerated); `keys:manage` can never be on a key | |
| S | A former member keeps a copy of a key | The key stays by design (Decision 15); the list marks it "A former member", any key manager can revoke it, and it expires | Until someone revokes it or it expires, the copy works (residual risk 83) |
| I | The key in the creation answer | `no-store`, never logged or written in a row (`ApiKeyLogTests`, `ApiKeyAuditTests`); the sample keeps it in the component's memory only and drops it at "Done" | Anything that reads the page at that moment (an XSS, a browser extension) reads the key |
| I | A key pasted into the revocation path | `404 not_found`, never echoed; not logged by Auth-Core's code, nor by ASP.NET Core under the shipped log configuration (`OrgKeyRevokeTests`; Decision 17) | The proxy's access log keeps the URL, and so does ASP.NET Core's request log when an operator lowers `Microsoft.AspNetCore` below `Warning` (residual risk 84) |
| D | A key manager floods the table | Members make at most 100 active keys per company; the list shows at most 100 non-active keys; the per-IP `general` policy (`OrgKeyLimitTests`) | Creating and revoking in turn still adds rows, which are kept (residual risk 85) |
| R | Who issued or revoked a key | `api_key.created` and `api_key.revoked` carry the member as actor and `via` `api`; the list shows the maker of each key | |
| T | A demotion races a creation | `CompanyGuard.EnterAsync` reads the caller again after the company lock; the grant rule uses that read (`OrgKeyRaceTests`) | |

New residual risks (the list's introduction gains "82 to 85 are spec 0021's"):

82. **A key minted by script in the product's page.** For five minutes after a sign-in or a confirmation, or after a
    silent round trip at a provider that asks for no fresh sign-in (risk 71), script running in a key manager's page
    can create a key with the member's product permissions and read it from the answer. It works until it is revoked or
    expires. The list and the audit row show it; no mail is sent (spec 0021, Decisions 12 and 16).
83. **A key outlives its maker's membership.** A member who made a key and kept a copy can use it after leaving the
    company, until a key manager revokes it or it expires (spec 0021, Decision 15).
84. **A whole key pasted into the revocation path** is refused and never echoed, but the proxy's access log keeps the
    URL with the key, and so does ASP.NET Core's own request log when an operator lowers `Microsoft.AspNetCore` below
    `Warning` (the shipped configuration keeps it off). Revoke such a key by its id (spec 0021,
    `DELETE /auth/org/keys/{id}`, Decision 17).
85. **Key rows accumulate.** Rows stay after expiry or revocation (spec 0020, Decision 11); a key manager who creates
    and revokes keys in turn adds rows within the per-IP `general` limit, bounded only by the table's growth. The list
    shows every active key and at most 100 others: at most 200 rows unless the operator issues more than 100 active
    keys with the CLI (spec 0021, Decision 7).

## To verify during implementation

- **The catalog and the switch.** `PermissionCatalog.BuiltIn` is a static array of four, read at three places: the
  manifest parser (the catalog and the `private.permissions` rule), `MembershipReader.ToContext` (it filters a personal
  space's permissions with it) and `ApiKeyCommands` (the `create-key` refusal). The plan decides how each learns that
  keys are on (for example a list built from the manifest's `ApiKeys` option); if `MembershipReader` kept the static
  four while keys are on, a personal space could be given `keys:manage` (criterion 2). It also checks that
  `ManifestParser.Validate` has read the `api_keys` block before it builds the catalog the default roles are checked
  against.
- **`TenancyErrors.StatusOf`** throws for a code it does not know: the API's use of `invalid_label`,
  `invalid_permissions`, `invalid_lifetime` and `key_limit_reached` needs a status for each (`400`, `400`, `400`,
  `409`).
- **What an unmapped path under `/auth/org` answers today**, with and without a token (the group's
  `RequireAuthorization()` does not apply to a path no endpoint matches), captured once and pinned for criterion 1.
- **Reading the body:** whether `JsonObjectBody` reads an array of strings and a JSON number without a fraction or an
  exponent, of any size (`RoleBodyReader` reads a permissions array today). `JsonObjectBody.TryGetRequiredString` and
  `JsonFields.TryString` treat a blank string as missing; the label needs a reader that does not (`TryAnyString`), so
  that `""` is `invalid_label` (step 3).
- **The session of this device:** `SettingsCallers.ReadAsync` needs the token manager, as `GET /auth/me` takes it, and
  answers `no_membership` where this endpoint answers `permissions_changed` (step 5). The re-read after the lock follows
  `SettingsCallers.ReadAgainAsync` and `LoginUnlinkEndpoint`; the company lock already holds the membership in place.
- **Lock order:** the API's revocation takes the company lock, then the key row; `revoke-key` takes the key row only and
  the expiry recorder skips locked rows, so no cycle. The creation takes the company lock and inserts; `create-key`
  takes no lock, so the bound of step 8 is exact among API creations only (a CLI key made meanwhile can bring the
  company to 101). Check it against the plan's code.
- **The migration's default** of `CreatedVia` for existing rows, and the `SET NULL` of `CreatedBy` when an account is
  deleted by each path that deletes one (member removal, company deletion, account deletion).
- **The sample's return screen:** the one-shot flag's targets (`delete_account`, `delete_company`, `confirm`,
  `connect`) gain `confirm_keys`, and a return whose purpose does not fit the target still sends nothing.
- **`ApiKeyOpenApiTests`:** the on case's counts (criterion 4).
