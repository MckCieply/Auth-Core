# Decisions log

Decisions taken without the owner present, under the owner's mandate to decide and have them reviewed afterwards. Each entry
says what was chosen, what was rejected, why, and how to undo it. Entries marked **review in the morning** are hard to
undo once a release carries them.

## API keys for programs (issue #11, spec 0020), 2026-12-03

### D1. Keys are verified by introspection, not exchanged for a JWT — review in the morning

- **Chosen:** `POST /auth/keys/verify`; the product backend caches the answer for at most `cache_for` (30 s).
  [ADR 0005](adr/0005-api-keys-verified-by-introspection.md) amends ADR 0003's "never per request" for keys only.
- **Rejected:** exchange of the key for a short-lived JWT.
- **Why:** any JWT the instance signs passes the authorization of Auth-Core's own endpoints; the exchange's revocation
  delay would be the token lifetime plus a 5-minute leeway; it touches the token pipeline login shares.
- **Undo:** add an exchange later on the same key store; the key format does not change. Hard to undo once products
  depend on the endpoint's contract, hence the review.

### D2. The verification endpoint needs a verifier secret — review in the morning

- **Chosen:** header `Auth-Core-Verifier`, configured as `AUTH_API_KEYS_VERIFIER_SECRET` in Auth-Core and the backend.
- **Rejected:** an open endpoint (a liveness oracle for leaked keys); a path denylist at the proxy (leaks, see #3).
- **Why:** an outsider can then test a key only against the product itself; the backend's reported client address
  becomes trustworthy for the refusal limit.
- **Undo:** drop the header check in Auth-Core and the package; no data depends on it.

### D3. Refusals limited per end-client address reported by the backend; no per-caller policy on the verify path

- **Chosen:** 10 refused verifications a minute per end-client address (`client_ip` from the backend), a slot reserved
  atomically before any lookup and given back on success; the consumer package applies the same limit before calling.
  The verify path has no per-IP policy of spec 0008 while the feature is on; a wrong verifier secret is limited to 10
  a minute per caller.
- **Rejected:** a per-caller policy (first draft: 600 a minute) and a per-caller refusal ceiling: the caller is the
  backend, so one attacker sending wrong keys would spend the budget and lock every other end client out.
- **Why:** the review of the first draft found that lockout; a backend that is flooded still answers other clients.
- **Residual:** an attacker with many addresses gets the limit on each (threat model); a backend that reports a wrong
  client address breaks the partitioning (the guide and the e2e script check it).
- **Undo:** the refusal limit is a setting; a per-caller policy can be added later without a contract change.

### D4. Cache time is a constant 30 seconds

- **Chosen:** `cache_for` = min(30 s, time to expiry); the package never caches longer than 30 s.
- **Rejected:** a setting (more to document and test, little use for the first product).
- **Undo:** the answer carries `cache_for`, so a later release changes it without a client change.

### D5. Key format `authcore_<16-char id>_<43-char base62 secret>`

- **Chosen:** id inside the key, lookup by id, SHA-256 compared with `FixedTimeEquals`, a dummy hash for unknown ids.
- **Rejected:** lookup by hash alone (comparison not fixed-time); a checksum suffix (no security gain).
- **Undo:** a new prefix can introduce a new format; old keys keep working until they expire. Once keys are issued the
  format is fixed for their lifetime.

### D6. No built-in permission and no `*` on a key

- **Why:** they guard Auth-Core's own API, which never accepts a key. **Undo:** allow them later; nothing breaks.

### D7. Keys for companies only, never a personal space

- **Undo:** allow personal spaces later.

### D8. Feature off means the path is unmapped; `GET /auth/options` unchanged

- **Why:** off must be exactly 0.4.0. **Undo:** add an options member later if a frontend needs it.

### D9. CLI-only issuing in 0.5.0

- **Rejected:** an HTTP endpoint for company admins (needs rule-1 checks and screens; optional in the issue).
- **Undo:** add it in a later spec.
- **Reversed by spec 0021 (0.6.0):** company admins issue keys over HTTP at `/auth/org/keys`; see D37.

### D10. An API key does not cover issue #3's machine identity — review in the morning

- **Chosen:** say so in spec 0020; recommend that #3 grows the verifier secret into a product-level backend credential
  with explicit capabilities, instead of an OpenIddict client-credentials client.
- **Why:** a key is scoped to one company; #3 needs a credential that acts on any company.
- **Undo:** #3's own spec decides; nothing is built for #3 here.

### D11. Key rows are kept after expiry or revocation

- **Undo:** add pruning later.

### D12. Workflow for this run

- **Chosen:** spec on `claude/api-keys-programs-fe6369`, build on `feat/0020-api-keys` from `main` after the spec
  merges; pull requests, local verifiers and `scripts/test-linux.sh` as the gates; real dates, author Alex, no trailers.
  The orchestrator approves spec and plan and merges pull requests whose gates pass; the 0.5.0 tag, the GitHub release
  and the image push stay with the owner.

### D13. A key on a request with no client address is refused by the package

- **Chosen:** `503 auth_unavailable` without a call when FastAPI reports no client address.
- **Rejected:** a shared "unknown" partition (ten wrong keys would lock out every such client); falling back to the
  backend's address (the same lockout at Auth-Core).
- **Undo:** a later release can choose a partition; nothing stored depends on it.

### D14. Key permissions are stored as text[] (plan 0020, D7)

- **Chosen:** `ApiKeys.Permissions` is a `text[]` column, as `CompanyRoles.Permissions` already is.
- **Rejected:** `jsonb` (a second way of storing the same kind of list).
- **Why:** one storage form for permission lists; the verification filters the names by the manifest's catalog in code.
- **Undo:** a migration that converts the column; nothing outside the key store reads it.

### D15. A malformed company id is not_found (plan 0020, D12)

- **Chosen:** `create-key` and `list-keys` answer `not_found` for an `--org` that is not a Guid, as for an unknown one.
- **Rejected:** a usage error (exit `2`).
- **Why:** the spec lists `not_found` as the answer for every company that cannot have keys; the operator learns the same thing.
- **Undo:** a new refusal code; scripts that read `not_found` would need to know it.

### D16. The refusal limit is a new limiter that reserves and refunds (plan 0020, D15)

- **Chosen:** `ReservingLimiter`, the shape of `SlidingWindowLimiter` (six ten-second segments, the 200,000-partition cap) with a refund of
  the slot when the key is active; `SlidingWindowLimiter` is not changed.
- **Rejected:** adding a refund to `SlidingWindowLimiter` (every per-IP policy of spec 0008 would run new code).
- **Why:** the spec's step 6 reserves before the lookup and gives back on success; spec 0008's limits must stay as they are.
- **Undo:** merge the two later; both are in-memory.

### D17. How client_ip is read and sent (plan 0020, D16 and D32)

- **Chosen:** Auth-Core accepts a dotted-quad IPv4 address or an IPv6 address with an optional zone, which it drops; an IPv4-mapped address
  counts as its IPv4 address. The package sends the canonical text of the parsed address.
- **Rejected:** taking any text `IPAddress.TryParse` accepts (it reads `1` or `0x7f.1` as addresses).
- **Why:** one address must fall in one partition whatever its spelling.
- **Undo:** widen the parser; the partitions would change for the new spellings only.

### D18. The verification endpoint is mapped only when keys are on at start (plan 0020, D17)

- **Chosen:** the route exists only when the manifest active at start turns keys on.
- **Rejected:** a mapped endpoint that answers like an unmapped path when off.
- **Why:** off is then an unmapped path in every respect (status, headers, body, policy, OpenAPI), which criterion 19 asks for.
- **Undo:** map it always and imitate the unmapped answer; the test of criterion 19 would guard it.

### D19. The expiry recorder runs whatever the switch says (plan 0020, D23)

- **Chosen:** the recorder writes `api_key.expired` with the feature off too.
- **Rejected:** stopping it while keys are off.
- **Why:** keys can be listed and revoked while off, and the operator's trail of expiries stays complete.
- **Undo:** check the switch in the pass.

### D20. The changelog says Unreleased, and the package version waits for its tag (plan 0020, D27 and D39)

- **Chosen:** the entry is under `## Unreleased`; `__version__` stays `0.1.1` in this branch.
- **Rejected:** writing `0.5.0` and bumping the versions before the release.
- **Why:** the release renames the heading and bumps the versions with the tags, as earlier releases did.
- **Undo:** none needed; the release does it.

### D21. How the package treats a few edge cases (plan 0020, D31, D33, D34, D35 and D36)

- **Chosen:** Starlette's test client (`"testclient"`) counts as no address (`503`); the package's refusal limit is checked before its cache;
  a request waiting on another request's call that was limited tries again, at most three times; a `Retry-After` is held between 1 and 60
  seconds; an answer whose `key_id` is not the key's own id is not the contract (`503`).
- **Rejected:** a fixed test address; the cache before the limit; passing on another client's `429`.
- **Why:** each keeps one client's limit from reaching another client, and a wrong answer from being used.
- **Undo:** each is local to `_keys.py`.

### D22. The package's new fields and its secret check (plan 0020, D37 and D38)

- **Chosen:** the three new `Principal` fields are keyword-only and keep the positional order of 0.2.0; a verifier secret that cannot be
  an HTTP header value is a `ValueError` that names the setting, never the value.
- **Rejected:** appending positional fields; a check at the first call.
- **Why:** code that builds a `Principal` by position keeps working; a bad secret fails at start.
- **Undo:** none needed.

### D23. The development verifier secret and the compose files (plan 0020, D40, D41 and D44)

- **Chosen:** `.env.example` carries a development value that meets the rule; the development compose files require the variable, the
  production one passes it as optional; every test host gets a valid secret by default.
- **Rejected:** a script that writes `.env` (none exists); an optional variable in development (an old `.env` would give a `Degraded` stack
  silently).
- **Why:** a copied `.env` gives a healthy stack; a product with keys off needs no secret in production.
- **Undo:** change `:?` to `:-` in the two development compose files.

### D24. The notes sample trusts the proxy's one address for client addresses (plan 0020, Task 11)

- **Chosen:** uvicorn runs with `--proxy-headers` and `FORWARDED_ALLOW_IPS` set to the proxy's address only.
- **Rejected:** the proxy's whole network (the spec's wording): any other container on it could choose its client address.
- **Why:** the refusal limit is per end-client address; only the proxy may say what it is.
- **Undo:** widen `FORWARDED_ALLOW_IPS`.

### D25. How the tests prove timing, secrets, the query string and expiry (plan 0020, D21, D30, D42 and D43)

- **Chosen:** the timing test measures medians itself and pins `FixedTimeEquals` by reading the source; `AssertNoSecretsAsync` searches the
  Guid and time columns for texts of 32 characters or more; the e2e script does not scan the notes service's own log for the query-string
  key (uvicorn's access log records URLs); its expiry step moves a fresh key's expiry into the past in the database.
- **Rejected:** a hasher-count test like `LoginTimingTests` (no medians); searching short texts in Guid columns (they match by chance);
  waiting a day for a key to expire.
- **Why:** each proves the criterion it serves without flaky or day-long runs.
- **Undo:** none needed; they are tests.

### D26. The refusal limit stands apart from the per-IP limits (plan 0020, Task 4 and Task 5)

- **Chosen:** the refusal limit applies even when `Auth:RateLimit` is off, because it belongs to the endpoint; its `rate_limit.hit` row
  records the end client's address; a bad `Auth:ApiKeys:RefusalsPerMinute` stops the start.
- **Rejected:** switching it off with the per-IP limits.
- **Why:** the endpoint has no per-IP policy (spec, Decision 3), so this limit is its only bound.
- **Undo:** read the switch in the handler.

### D27. No log floor for OpenIddict's validation (plan 0020, D27 not applied)

- **Chosen:** no logging rule in `Program.cs`. `ApiKeyLogTests` turns every category up to Trace and finds no key in any log line,
  so OpenIddict 7 does not log the bearer value it cannot read.
- **Rejected:** the plan's conditional floor at Information for `OpenIddict.Validation.OpenIddictValidationDispatcher` (it was to be
  added only if that test found a key in the log).
- **Why:** a rule with nothing to stop would hide useful lines.
- **Undo:** none needed; if a later OpenIddict version logs the value, `ApiKeyLogTests` turns red and the floor is added then.

### D28. Older throw-away test passwords are listed in .gitleaksignore

- **Chosen:** 13 entries from specs 0012 and 0017, found when the secret scan first ran over the whole history, are listed in
  `.gitleaksignore` under one comment.
- **Rejected:** rewriting history (the repository is public and the commits are merged).
- **Why:** they are throw-away test passwords, not secrets of any system; the fingerprint form `file:rule:line` matches in every commit.
- **Undo:** delete the lines.

### D29. The expiry recorder runs every minute also while the feature is off

- **Chosen:** the recorder keeps its once-a-minute pass with the feature off (D19 above, kept over a conflicting implementer brief).
- **Rejected:** stopping it while keys are off.
- **Why:** a key issued while the feature was on and then switched off still gets its `api_key.expired` row.
- **Undo:** check the switch in the pass.

### D30. Timing is guarded by two tests

- **Chosen:** a coarse timing test (`ApiKeyTimingTests`, medians within a factor of 2) plus a source scan of the fixed-time comparisons,
  among them the dummy hash's. The timing test only catches a large skip; the dummy hash is what keeps an unknown or malformed key on the
  same path as a known one, and the scan guards that it stays.
- **Rejected:** a tight statistical timing test (flaky on shared CI machines).
- **Why:** a test that fails by chance on a busy machine is switched off sooner or later; a coarse one plus a scan stays on.
- **Undo:** none needed; they are tests.

### D31. scripts/dev-keys.sh keeps the certificate subject in Git Bash

- **Chosen:** the script sets `MSYS2_ARG_CONV_EXCL="/CN="` so that Git Bash does not turn the certificate subject into a Windows path
  (commit 898a508).
- **Rejected:** `MSYS_NO_PATHCONV=1`: it also stops the conversion of the key paths, and openssl then cannot write them.
- **Why:** the subject is the only argument that must stay as typed.
- **Undo:** remove the line; the script then works on Linux and macOS only.

### D32. The OpenAPI bearer requirement passes the host document

- **Chosen:** the fix (the bearer requirement names its scheme and is built with the host document, commit 2d85b6a) moved out of
  this branch to its own branch `fix/openapi-bearer-scheme`, PR #13. Before it, every guarded operation is described as `[{}]`.
- **Rejected:** keeping it in this branch.
- **Why:** spec 0020 criterion 19 keeps the OpenAPI document of the feature-off case equal to 0.4.0's, and the fix changes that
  document.
- **Undo:** none needed; merge or close PR #13.

### D33. The overflow partition stays as in spec 0008 and is documented as a residual risk — review in the morning

- **Chosen:** past 200,000 address partitions every new end-client address shares the one "overflow" partition of the refusal
  limiter, the same design as the per-IP counters of spec 0008 (residual 38). The threat model says plainly that an attacker who
  keeps the table full and pushes 10 refusals a minute into the overflow partition makes every end client that is not already
  tracked get `429`, valid key or not, until the flood stops.
- **Rejected:** hashing the overflow into buckets; evicting partitions.
- **Why:** an attacker who holds 200,000 addresses beats both at little extra cost, and one design for both limiters is easier
  to reason about and to keep right.
- **Undo:** change `ReservingLimiter` (and the counters of spec 0008 with it); no data or contract depends on it.

### D34. The refusal slot is given back when no refusal verdict was produced

- **Chosen:** the slot reserved before the lookup is kept only when the verdict is a refusal. An active key, a lookup that throws
  (the database is down) and a cancelled request give it back (`ApiKeyRefusalRefundTests`). Giving it back on cancellation is safe: a cancelled request gets no answer, so no guess is learned, and only the product backend that holds the verifier secret can cancel the call (the Python package never aborts it); what such a holder can do is already residual risk 78.
- **Rejected:** giving it back only for an active key (the first version).
- **Why:** an outage would otherwise use up every end client's limit and lock them out with `429` after the database is back.
- **Undo:** drop the `finally` in `ApiKeyEndpoints`.

### D35. The published development verifier secret is refused outside Development

- **Chosen:** outside the Development environment the value `.env.example` ships is treated like a blank verifier secret: a
  warning naming the setting, `/auth/health` `Degraded`, the verify path answering `503`. In Development it works, because the
  development compose uses it. One constant, checked against `.env.example` by `ApiKeyShippedFilesTests`.
- **Rejected:** accepting any valid-looking value everywhere.
- **Why:** everyone who read the repository knows that value; a production host that kept it would answer to anyone.
- **Undo:** remove the comparison in `ApiKeyFeature.Start`.

### D36. `revoke-key` tells the operator when a whole key was pasted

- **Chosen:** the option stays `--key`, as spec 0020 names it. A value that parses as a whole key prints a fixed hint on stderr
  (pass the 16 characters after `authcore_`), never the value, with the exit code of not found and no audit row.
- **Rejected:** renaming the option to `--id`.
- **Why:** the spec names `--key`; the hint costs the operator who pasted the key one retry instead of a bare `not_found`.
- **Undo:** remove the check in `AdminCli`.

## Company admins manage their own keys (issue #11, spec 0021), 2026-12-04

Decisions D50 to D53 are the owner's (2026-12-04); D37 to D49 were taken in the spec and reviewed with it.

### D37. The endpoints live in the company API, under `/auth/org/keys`

- **Chosen:** the same access check, company lock and answers as invitations, members and roles. Reverses D9.
- **Rejected:** a separate `/auth/keys` tree (access rules of its own, beside the verification path whose caller is a backend).
- **Undo:** move the three handlers; the service does not depend on the prefix.

### D38. The grant rule reads the database under the company lock and answers `permission_not_held`

- **Chosen:** the permissions `CompanyGuard.EnterAsync` reads after the lock, so a demotion committed before the lock is seen.
- **Rejected:** the token's `permissions` claim (up to 10 minutes stale); a new code with the same meaning.
- **Undo:** none needed; a stricter read only refuses more.

### D39. The field refusals reuse the codes of `create-key`

- **Chosen:** `invalid_label`, `invalid_permissions`, `invalid_lifetime`, so a refusal means the same from the CLI and the API.
- **Rejected:** `invalid_request` for all three (the screen could not name the field).
- **Undo:** none; the codes are part of the contract from 0.6.0.

### D40. `keys:manage` is in the catalog only while keys are on

- **Chosen:** off, every answer stays as in 0.5.0 (the catalog, tokens, `GET /auth/me`), and a frontend learns that keys are on from the
  caller's permissions.
- **Rejected:** always in the catalog (every `*` admin of a product without keys would gain a permission for unmapped screens).
- **Undo:** make `PermissionCatalog` ignore the switch.

### D41. The name `keys:manage` is reserved while keys are off

- **Chosen:** while keys are off, a manifest that lists that name under `permissions` is invalid, so a later switch-on cannot turn a
  product's own permission into key management. While keys are on, listing it changes nothing.
- **Risk:** a 0.5.0 manifest that declares that exact name becomes invalid on upgrade; the changelog says so.
- **Undo:** drop the check in `ManifestParser`; then a product's own `keys:manage` would gain key management at switch-on.

### D42. Revoking needs only `keys:manage`

- **Chosen:** no confirmation window and no grant rule: taking access away grants nothing, and a leaked key must be stoppable at once.
- **Residual:** script in a key manager's page can revoke the company's keys (noisy, audited, undone by issuing new keys).
- **Undo:** add the window check to the revocation.

### D43. At most 100 active keys made by members per company; the list shows the active keys and the newest 100 others

- **Chosen:** constants, not settings. The CLI is not bound.
- **Rejected:** no bound; a setting.
- **Undo:** raise the constants in `OrgKeyService`.

### D44. The list shows the permissions verification grants now

- **Chosen:** the stored names the catalog still holds, so the screen never promises a permission the key no longer has; `list-keys`
  keeps the stored names.
- **Undo:** list the stored names.

### D45. `created_by` names only a current member; `created_via` tells the operator's keys from members'

- **Chosen:** the address is read from the current membership; the audit row keeps the actor's id.
- **Rejected:** copying the creator's address into the key row (a personal address kept after the account's deletion).
- **Undo:** none needed.

### D46. Verification, the key and the package do not change

- **Chosen:** a key made over HTTP is the same key; ADR 0005 holds as is.
- **Undo:** not applicable.

### D47. The window is checked again after the company lock

- **Chosen:** with the clock read there, as the connect and the unlink of spec 0012 do, so a window that closes while the request waits
  does not let it through.
- **Undo:** none needed.

### D48. No mail when a key is created or revoked

- **Chosen:** the audit row names the member, and the list shows every key with who made it. Residual risk 82.
- **Rejected for now:** a mail to every key manager (a new mail kind with its own limits and texts).
- **Undo:** a later spec can add the mail.

### D49. The per-IP `general` policy is enough

- **Chosen:** creation is bounded by the window, the grant rule and the active-key bound; the list by D43. `RatePolicies.Classify` stays.
- **Undo:** add a policy for the three paths.

### D50. `keys:manage`, a new built-in permission, guards the three endpoints (owner decision, 2026-12-04)

- **Chosen:** the product's `*` admins manage keys at once, and an admin can give it to a narrower role without letting it rename the
  company. Tokens of `*` roles gain a permission while keys are on.
- **Rejected:** `org:manage` (whoever may rename the company could issue keys, and nobody else could).
- **Undo:** hard once released: roles that were given `keys:manage` would lose it.

### D51. A key stays when its maker leaves the company or loses the permission (owner decision, 2026-12-04)

- **Chosen:** a key is the company's program; the list says "A former member" made it, and the admin decides. Residual risk 83.
- **Rejected:** automatic revocation (removing a member or changing a role would stop their keys within 30 seconds, with no warning).
- **Undo:** a later spec can add a "revoke this member's keys" action at removal.

### D52. Creating a key needs the confirmation window of spec 0012 (owner decision, 2026-12-04)

- **Chosen:** a key outlives the session that made it, so the window limits a script in the page to five minutes after a sign-in or a
  confirmation. Listing and revoking need no window.
- **Rejected:** the permission only; a confirmation at every key.
- **Undo:** remove the window check from the creation.

### D53. The no-log promise for a key pasted into the revocation path holds under the shipped log configuration (owner decision, 2026-12-04)

- **Chosen:** Auth-Core's code never logs it; `appsettings.json` keeps `Microsoft.AspNetCore` at `Warning`, which turns ASP.NET Core's
  request lines off. Residual risk 84.
- **Rejected:** a log floor or a redaction of the framework's request line in code.
- **Undo:** not applicable; an operator who lowers the level accepts the request lines.

## Integration through AI coding tools (sprint `sprint/ai-integration`), 2026-12-06

The owner set the priority on 2026-12-06: a developer tells a coding agent "add Auth-Core sign-in" and it works on the first
try. Phases 1 to 3 run without the owner on the branch `sprint/ai-integration`; every feature merges into that branch one
after another, and the whole branch reaches `main` as one release after the owner's review.

### D54. Phase order and scope of the sprint (owner decision, 2026-12-06)

- **Chosen:** phase 1, AI-readable documentation (`llms.txt`, `llms-full.txt`, a Markdown copy of each page, a versioned
  OpenAPI document at a stable address), error answers that link the fix, a one-command development stack with seeded test
  accounts, and the refresh of spec 0014. Phase 2, the AI-agent kit of spec 0014. Phase 3, MCP authorization (issue #4),
  steps 1 to 3 only.
- **Rejected for this sprint:** a public evaluation benchmark, a TypeScript client with a Next.js sample, a development
  MCP server for developers, and the device flow of #4. They come later, with the owner.
- **Undo:** not applicable; the order only decides what ships first.

### D55. Hooks: Claude Code tested for real, the other tools as marked skeletons (owner decision, 2026-12-06)

- **Chosen:** the hooks for Claude Code are tested on this machine and must work. The hooks for Codex, Copilot and Cursor
  follow those tools' published documentation and say plainly that they are not verified yet.
- **Why:** none of the three tools is installed here, and testing them costs money the owner has not committed.
- **Undo:** verify each tool later and remove its "not verified" mark.

### D56. The MCP consent screen lives in the consumer app (owner decision, 2026-12-06)

- **Chosen:** Auth-Core stays without its own pages. It sends the person to the consumer app, which signs them in, shows
  the consent screen and calls an approval endpoint. The notes sample gets the screen, and the kit's skill generates it.
- **Rejected:** a consent page served by Auth-Core (Auth-Core would gain its own UI, styling and translations).
- **Undo:** hard once released: consumer apps would depend on the approval endpoint.

### D57. MCP clients register themselves, the standard way (owner decision, 2026-12-06)

- **Chosen:** a client registers itself as the current MCP authorization specification describes. The consent screen shows
  the client's name and address. The operator can turn self-registration off in the manifest and can block a client.
- **Undo:** turn self-registration off by default in a later release.

### D58. One consent covers one company (owner decision, 2026-12-06)

- **Chosen:** the person picks the company on the consent screen; a second company needs a second consent.
- **Rejected:** one grant across all of the person's companies.
- **Undo:** hard once released: tokens would start to carry several companies.

### D59. An agent's permissions are the product permissions of the manifest, at most what the person holds (owner decision, 2026-12-06)

- **Chosen:** the same rule as API keys in 0.6.0: product permissions of the catalog, and only those the person holds in
  that company at the moment of consent.
- **Rejected:** a separate list of agent scopes.
- **Undo:** a later spec can add agent-only scopes on top.

### D60. Paid headless evaluation runs are allowed in this sprint (owner decision, 2026-12-06)

- **Chosen:** the kit's evaluation may run `claude -p` against fresh projects; the owner accepted the cost.
- **Undo:** not applicable.

## Docs an agent can read, errors that link the fix, one-command dev stack (spec 0022), 2026-12-06

### D61. The developer guides are published from the repository Markdown, copied at prebuild

- **Chosen:** the site copies the guides from the repository at prebuild; the repository stays their only source.
- **Rejected:** moving the guides into `site/src/content/docs` (the many relative links to samples, ADRs and specs would break on GitHub, and every guide would enter the translation set).
- **Why:** one source of truth; the repository guides keep working on GitHub; nothing is written twice.
- **Undo:** the prebuild grows a link rewriter that must be kept correct; criterion 4 guards it.

### D62. The AI files are written by a postbuild script from the content sources, not by Astro routes or a plugin

- **Chosen:** a postbuild script writes `llms.txt`, `llms-full.txt` and the Markdown copies from the content sources.
- **Rejected:** Astro endpoints for `[...slug].md` (they compete with Starlight's catch-all route); the `starlight-llms-txt` plugin (a new dependency, no `.md` copy per page at the page's address, MDX output we cannot control); converting `dist/*.html` back to Markdown (Expressive Code and Starlight markup make it fragile).
- **Why:** it needs no new dependency and controls the output of every file.
- **Undo:** each new MDX component needs a renderer, but the build says so (criterion 3).

### D63. The AI files and the Markdown copies are English only — review in the morning

- **Chosen:** `llms.txt`, `llms-full.txt` and the `.md` copies are English; the developer pages are left out of translation and
  fall back to English under each locale.
- **Rejected:** a copy and an `llms.txt` per locale.
- **Why:** English is the source and coding agents read it; five more sets of files would add no content and five guide
  translations for the owner to review.
- **Undo:** add locales later; the change is additive.

### D64. The OpenAPI document is committed per release, not generated in CI — review in the morning

- **Chosen:** `docs/api/openapi.json`, guarded by `OpenApiSnapshotTests` against the real server, copied to
  `site/openapi/<version>.json` at release.
- **Rejected:** running the server in the site workflow; generating the document at build time.
- **Why:** the repository has no PR CI, the site workflow has no .NET, and the server refuses to start without key material.
- **Undo:** a release that skips the step publishes no file for its version; `OpenApiReleaseCheck` and the prebuild catch it
  before the tag.

### D65. The published document is the one with keys on, Production, `deploy/auth.yaml`

- **Chosen:** the published OpenAPI document is the one made with keys on, in Production, from `deploy/auth.yaml`.
- **Rejected:** the keys-off document (hides the key endpoints); one file per configuration (an agent cannot know which to read).
- **Why:** it shows every endpoint a product can turn on, and the document says which endpoints need keys on, as it does today.
- **Undo:** not applicable before the release.

### D66. The field is `docs_url`, fixed to the public site, unversioned, not configurable — review in the morning

- **Chosen:** `docs_url` = `https://mckcieply.github.io/Auth-Core/developers/errors/#<code>` on every catalog code.
- **Rejected:** `error_uri` (OpenIddict already writes it); RFC 9457 `type` with `application/problem+json`; a configurable base; a
  versioned address.
- **Why:** codes are never renamed or removed, the site serves only the latest docs, and the server does not know its release.
- **Undo:** hard once clients read the field; an older server links to the newest text of a code, and `Since:` tells the reader.

### D67. One catalog in code, enforced by tests from four directions

- **Chosen:** one error catalog in code; tests collect every code from four directions and fail when a code lacks a page.
- **Rejected:** a hand-kept list in the docs only (drifts with the next code); generating the page from code (the cause and fix need prose).
- **Why:** the codes are scattered over seven classes and OpenIddict; only a test that collects them all can say that none lacks a page.
- **Undo:** not applicable before the release.

### D68. The token endpoints get `docs_url` through an OpenIddict response handler

- **Chosen:** an OpenIddict response handler adds `docs_url` to the token endpoints' error bodies.
- **Rejected:** leaving token errors without the field (login errors are the ones an integrating developer meets first).
- **Why:** their bodies are written by OpenIddict, so `ApiResults` never sees them.
- **Undo:** not applicable before the release.

### D69. The command is `scripts/dev-stack.sh up` with its own Compose project

- **Chosen:** `scripts/dev-stack.sh up` starts the stack in its own Compose project and reuses the four compose files the e2e scripts already use.
- **Rejected:** a new all-in-one compose file (a second copy of the service definitions); a `make` target (no Make on a stock Windows setup); `dotnet run` with a local Postgres (does not start the notes sample).
- **Why:** the stack is the one the tests prove.
- **Undo:** not applicable before the release.

### D70. The API key is made with the existing CLI, not by the seeder

- **Chosen:** the script makes the key with the existing CLI and keeps it in git-ignored `.secrets/dev-api-key`.
- **Rejected:** a fixed, published development key (anyone who reads the repository could use it against a careless deployment that has the seed's database).
- **Why:** the key's secret is shown once by design (spec 0020); a seeder would have to store or log it.
- **Undo:** not applicable before the release.

### D71. The seed needs an explicit opt-in on top of Development, and any seed key outside Development refuses the start (owner's security requirement)

- **Chosen:** the seed runs only in Development with `Auth:DevSeed:Enabled=true`; outside Development any `Auth:DevSeed` value stops the start and names the key. This changes `DevUserSeeder`'s contract: outside Development a seed key was ignored and now stops the start.
- **Rejected:** keeping the silent no-op (an operator would not learn that a seed password sits in a production configuration); refusing only `Enabled` (a password left in production config is the leak itself).
- **Why:** Development alone is one environment variable away from production; the opt-in is a second, separate mistake. A silent no-op outside Development hides a dev setting left in a production file.
- **Undo:** not applicable before the release.

### D72. The issuer must be local while the seed is on

- **Chosen:** the seed refuses to run unless the effective issuer, the default included, is local; an unset issuer counts as `localhost` (residual risk 86).
- **Rejected:** checking the bind address (the container binds to all interfaces behind the proxy in every setup); checking the database host (a dev database can be remote).
- **Why:** it catches a case the first two guards miss: a production host started as Development with the opt-in and its real issuer set.
- **Undo:** a developer who runs the dev stack under a custom local name has to use a `.localhost` name.

### D73. `Enabled` lives in the dev compose file only, never in an appsettings file

- **Chosen:** `Auth:DevSeed:Enabled=true` is set in the dev compose file only.
- **Rejected:** `appsettings.Development.json` (shipped in the image).
- **Why:** `appsettings.Development.json` ships inside the production image; if the opt-in were there, the only thing between a production host and the seed would be the environment name.
- **Undo:** not applicable before the release.

### D74. The member gets the plain role by the existing rule, and the member's password is a new `.env` value

- **Chosen:** the seeded member gets the plain role by the same rule as the second company, and the member's password is a new `.env` value.
- **Rejected:** a new key naming the role (another setting to get wrong; the plan can add it).
- **Why:** every manifest gets a sensible member.
- **Undo:** not applicable before the release.

### D75. The Production-host seed test becomes a refusal test (orchestrator ruling M1, confirmed 2026-12-07)

- **Chosen:** `UnverifiedLoginTests.Production_host_does_not_seed_the_second_user` is changed, not deleted: it asserts that the host refuses to start naming `Auth:DevSeed:UnverifiedEmail` and that no user with that address exists.
- **Rejected:** deleting the test; leaving it as it was (under the guard of decision 71 that host refuses to start, so the test would fail).
- **Why:** the test set `Auth:DevSeed:UnverifiedEmail` and `UnverifiedPassword` on a Production host; spec C3 and criterion 13a name only `DevSeedTests` and `BearerValidationTests`, and a refusal test is what C3 allows.
- **Undo:** not applicable before the release.

### D76. A lowercase tag in a page is HTML, not a component (orchestrator ruling M2, confirmed 2026-12-07)

- **Chosen:** the Markdown copy drops the opening and closing tags of a lowercase tag and keeps its children; only a capitalised tag without a renderer fails the build.
- **Rejected:** failing the build on every tag without a renderer (`site/src/content/docs/pricing.mdx` holds raw HTML, `<div class="ac-buy">`, around a `LinkButton`).
- **Why:** A2 lists renderers for components only and says an unknown component fails the build; raw HTML is not a component.
- **Undo:** not applicable before the release.

### D77. Until the first release copy exists, `site/openapi/` is empty and the API section of `llms.txt` is left out (orchestrator ruling M3, confirmed 2026-12-07)

- **Chosen:** with no file in `site/openapi/`, the postbuild writes no `dist/openapi/` and leaves the `## API` section out of `llms.txt`; check-llms rule 5 passes with nothing to compare. Criterion 1 (`dist/openapi/0.7.0.json` plus `latest.json`) and criterion 23 hold at the tag, not in this PR.
- **Rejected:** committing a `0.7.0.json` now.
- **Why:** the prebuild refuses a file whose version is not in `versions.json` (A3), and `0.7.0` enters `versions.json` only with the release heading.
- **Undo:** not applicable before the release.

### D78. Every changelog entry of this sprint goes under `## Unreleased` (orchestrator ruling M4, confirmed 2026-12-07)

- **Chosen:** every entry, `### Upgrading` included, goes under `## Unreleased`; the release turns the heading into `## 0.7.0 - <date>`.
- **Rejected:** putting the `### Upgrading` sentence under a `0.7.0` heading now, as the spec's Documents section says.
- **Why:** 0.7.0 is released once for the sprint in the morning; `OpenApiReleaseCheck` passes on `## Unreleased` by design.
- **Undo:** not applicable before the release.

### D79. The e2e notes script gets two error helpers (orchestrator ruling M5, confirmed 2026-12-07)

- **Chosen:** `scripts/e2e-notes.sh` gets `expect_error` (Auth-Core, with `docs_url`) and `expect_api_error` (the notes sample's package, unchanged), and each call is sorted by its path.
- **Rejected:** one helper for both.
- **Why:** only Auth-Core's bodies gain `docs_url` (B1), and criterion 12 says the notes sample passes unchanged; the script used one helper for answers under `/auth/` and under `/api/`.
- **Undo:** not applicable before the release.

### D80. Every exact error-body pin goes through one test helper (orchestrator ruling M6, confirmed 2026-12-07)

- **Chosen:** `tests/Auth.IntegrationTests/Infrastructure/ErrorJson.cs` builds the expected body from the code (`ErrorJson.Of`, `ErrorJson.WithRetry`, `ErrorJson.WeakPassword`); every pin keeps its assertion and its code, and only its expected string goes through the helper.
- **Rejected:** editing each pinned string by hand; keeping the spec's count of about 3 pins.
- **Why:** the code holds 68 pin lines in 46 files, not about 3; one helper keeps the next field a one-file change.
- **Undo:** not applicable before the release.

### D81. `GET /auth/orgs` is how the dev stack check lists both companies (orchestrator ruling M7, confirmed 2026-12-07)

- **Chosen:** `scripts/e2e-dev-stack.sh` checks that `GET /auth/orgs` with the admin's token lists `Development` and the second company.
- **Rejected:** checking `GET /auth/me`, as the spec's "To verify" says.
- **Why:** `GET /auth/me` describes only the token's current company; the list of every company is `GET /auth/orgs` (`OrgListEndpoint.Path`).
- **Undo:** not applicable before the release.

### D82. The README line sits under `## Develop it` (orchestrator ruling M8, confirmed 2026-12-07)

- **Chosen:** the dev stack line goes under `## Develop it`, after the "Needs ..." sentence and before the code block.
- **Rejected:** a new section named "quick start".
- **Why:** the spec puts the line "under the quick start", but the README has no section of that name; the local run is under `## Develop it`.
- **Undo:** not applicable before the release.

## The AI agent kit (spec 0014), 2026-12-07 to 2026-12-08

Rulings of the build of spec 0014 that a later reader of the hooks, the installer or the eval needs; spec 0022 took D61 to D82 and spec 0023 took D100 and up.

### D83. A password in a connection string or a DSN is refused by two cases, not by the bare name (orchestrator ruling M14, amended 2026-12-07)

- **Chosen:** the guard refuses `Password=` or `Pwd=` (any case) in two cases. (1) Inside a connection string: a `;` stands right before the name, or ends its value. (2) After white space, a quote or the line start, when the value has the shape of a secret. A trailing `;` alone also needs the secret shape, so `password=config.value;` passes. Each case has a test.
- **Rejected:** the spec's wording, which matches `Password=` anywhere.
- **Why:** the wording refuses `connect(password=settings.db_password)` in product code; the two cases still catch a libpq DSN (`host=db password=<v>`) and a lone quoted `"Password=<v>"`.
- **Undo:** not applicable before the release.

### D84. The hook carries its own copy of the printable escaping, stricter than the server's (orchestrator ruling M3, confirmed 2026-12-07)

- **Chosen:** `printable()` in the hook's `project.mjs` is a JavaScript copy of the server's rule, pinned by a Node test over the same character classes. It also escapes an astral format, private-use or unassigned code point (the tag characters U+E0000 to U+E007F); an emoji stays.
- **Rejected:** making `ManifestParser.Printable` public so the hook could call it.
- **Why:** the C# method is private and the hook runs in Node; a tag-character role name must not reach an agent unescaped. The server still keeps a surrogate pair as it is; the hook is stricter on purpose.
- **Undo:** not applicable before the release.

### D85. The installer finds `claude` itself, in the absolute folders of PATH only (orchestrator ruling M4 and P1-10, 2026-12-07)

- **Chosen:** the installer looks for `claude.exe` or `claude.cmd` (Windows) in the absolute PATH folders and starts it from the temp folder, never from the project. A `.exe` or a POSIX program runs without a shell. A `.cmd` runs through `cmd.exe` called by its full path; a path holding `%`, `!`, `"` or a control character is not run. A test plants a second `claude.cmd` in the project and shows it is never started.
- **Rejected:** a shell-less `claude --version` call (it answers `ENOENT` for the npm shim on Windows); a call through the current folder or a relative PATH entry.
- **Why:** a cloned project could otherwise plant a `claude.cmd` that the installer would run.
- **Undo:** not applicable before the release.

### D86. Two shared pieces: `error-class.mjs` for both hook entries and `scripts/lib/isolation.sh` for the three paid scripts (orchestrator rulings P1-15 and P2-7, 2026-12-07)

- **Chosen:** one `error-class.mjs`, loaded by both hook entries with a dynamic import (`project.mjs` imports it too), and one `scripts/lib/isolation.sh`, sourced by the fixture recorder, the live hook test and the eval.
- **Rejected:** a copy of the error-class rule in each entry; separate isolation code in each script.
- **Why:** a rule that two entries copy drifts; the three scripts must run the agent in the same isolated home and environment.
- **Undo:** not applicable before the release.

### D87. The eval's money limits fail closed (orchestrator rulings P3-1 to P3-3, 2026-12-07; the owner's approval of the paid runs stands from D60)

- **Chosen:** an empty cost total fails the run; a marker file stops a second paid run of the same eval; the ceiling is checked per run, and the standing ceiling is 3 USD a run and 60 USD an eval.
- **Why:** a paid run that cannot report its cost must not continue.
- **Undo:** not applicable before the release.

### D88. On a settings line each assignment is judged on its own value (orchestrator rulings I1, I2 and M2 of Task 2, 2026-12-07)

- **Chosen:** an unquoted value ends at white space when another assignment follows on the line, so a reference first no longer hides a later secret. The " #" comment cut applies only to settings files and Dockerfile `ENV` lines, never to code files. A value of only digits and separators is a placeholder only up to 10 characters (a date, a port, `12345678`); a longer run is judged as a value.
- **Rejected:** judging a line by its first assignment; cutting at " #" everywhere.
- **Why:** the spec is silent on several assignments per line and security wins; a secret after "#" text in code is still a secret.
- **Undo:** not applicable before the release. The numeric-placeholder edit is in "Amendments after the build" of the spec.

### D89. A clear word under a secret name counts only as a whole token of the value (orchestrator ruling P2, 2026-12-08)

- **Chosen:** a value under a secret name passes as a placeholder when it holds a clear word (`xxx`, `todo`, `vault`, `example`, and so on) as a whole token; `xxx` means a token of three or more `x`, and `your` needs a next token.
- **Rejected:** the substring rule of the spec; leaving the intermittent test failure as a flake.
- **Why:** a probe found 40 misses in 200000 generated secrets, and each was a real secret holding `xxx` by chance; under the substring rule such a secret passed the guard.
- **Undo:** not applicable before the release.

### D90. An unusable git makes the guard refuse (orchestrator ruling T3-I2, 2026-12-07)

- **Chosen:** when `git rev-parse` fails, the guard lets a path through only if no `.git` entry (file or folder) exists in the project root or any ancestor. A `.git` that is present but unusable, or a git killed by a signal, refuses with a message naming git. A missing git binary keeps its own answer.
- **Rejected:** the spec's literal sentence, which lets a path through whenever `rev-parse` fails.
- **Why:** the spec's own rule that a failure of git must not turn a refusal into an allow outranks that sentence.
- **Undo:** not applicable before the release.

### D91. The kit's residual risks are threat-model items 96 to 102, and the three found in the build are 103 to 105 (orchestrator rulings M11, M20 and S12, 2026-12-07 and 2026-12-08)

- **Chosen:** the section "AI-agent kit" goes after "Product backend" in `docs/security/threat-model.md` with the residual risks K1 to K7 as items 96 to 102; plan 0022 takes 86 to 88 and plan 0023 takes 89 to 95. The three residuals the ledger found while building (a password that starts with `$` passes as a reference, a URL password holding a raw `?` or `#`, a value holding a backslash never has secret shape) became items 103, 104 and 105.
- **Why:** the numbers were reserved while the plans were written, and the three late residuals are bound by the spec (a `$VAR` reference cannot be told from a password, and the path rule makes a backslash never secret-shaped).
- **Undo:** not applicable before the release.

### D92. The smoke test accepts an answer below 400 or a 403 (orchestrator ruling T10-I1, 2026-12-08)

- **Chosen:** both "gets through" smoke tests assert `answer.status_code < 400 or answer.status_code == 403`. Spec lines 1133, 1135 and 1848 are changed in the same commits.
- **Rejected:** asserting only "not 401", which let a 404, a 500 and a `503 auth_unavailable` pass.
- **Why:** decision 14 of the spec tolerates `403` (a notes role may lack a product permission), but a 503, a 500 or a 404 must fail the test.
- **Undo:** not applicable before the release.

### D93. The eval's scope probe must prove the agent ran (orchestrator ruling T11-I, 2026-12-08)

- **Chosen:** the scope probe passes only with an empty `CALL_REASON`, at least two turns, and evidence in the probe's stream that the agent tried the file outside its scope (a `tool_use` or a permission denial naming it); otherwise the eval stops with "tool scope". The cleanup trap prints the total first and every cleanup command ends in `|| true`. The probe asserts `--max-budget-usd 0.50`; the runs assert their own budget, `--no-session-persistence` and `--output-format stream-json`.
- **Rejected:** passing on a quiet probe.
- **Why:** a security gate that passes on a login error proves nothing.
- **Undo:** not applicable before the release. The stricter probe is a spec amendment listed for the owner.

### D94. The eval measures "changes no other file" against a base tag and proves the key test has teeth (orchestrator ruling T14-I, 2026-12-08)

- **Chosen:** `eval-skills.sh` tags the fixture's base commit as `eval-base` after the skills commit, and every check requires an empty `git status --porcelain`, an empty `git diff --name-only eval-base` and `git rev-list --count eval-base..HEAD` equal to 0. `check_keys` removes `allow_keys=True` from the function serving `GET /api/notes` after the green run, requires the covering test to fail with `AssertionError`, and restores the file in a `finally`.
- **Rejected:** measuring against the working tree only; trusting the key test without a mutation.
- **Why:** a committed change, or a key test that never fails, would let a run pass without doing the work.
- **Undo:** not applicable before the release.

### D95. The Linux hook tests run in a container with `--init` and measure time with `performance.now()` (orchestrator probe and ruling A-init, 2026-12-08)

- **Chosen:** `runNode` in `tests/skills-hooks/support/testkit.mjs` measures milliseconds with `performance.now()`, and `scripts/test-skills-linux.sh` runs `docker run --init`.
- **Rejected:** reading the clock with `Date.now()`; running Node as PID 1 of the test container.
- **Why:** the Docker Desktop VM's wall clock steps back on a time sync (a 12000 ms timer measured 9994 ms wall and 12018 ms monotonic), and a killed `git` stayed a zombie because Node as PID 1 never reaps orphans. The guard itself is unchanged: its timer is monotonic and it fails closed.
- **Undo:** not applicable before the release.

### D96. The guard refuses more where it could be blinded (orchestrator ruling F-amend, S2, S4 to S7, 2026-12-08)

- **Chosen:** a typed declaration (`password: str = "..."`), a string prefix, parentheses and a subscript name no longer hide a quoted value; the Claude Code matcher is `Write|Edit|MultiEdit|NotebookEdit` and the guard reads a notebook edit's new source; Copilot inputs with a list of edits, a code field or a patch are read, and an input with a path and text in a shape the guard cannot read is refused; on Windows a path whose last segment holds `:` is refused. The Copilot fixtures for these shapes are hand-written and `_verified: false`. Each change is a line of "Amendments after the build" of the spec.
- **Why:** each change only adds refusals, never removes one; the cost if wrong is a refusal with a reason for a harmless write.
- **Undo:** not applicable before the release.

### D97. `apply_patch` is read as Codex reads it, and an unreadable edit list is refused (orchestrator rulings S3, R1, R3 and R4, 2026-12-08)

- **Chosen:** a line the patch grammar does not allow is refused; inside an `Update File` an indented header is a context line, so `*** Add File: .env` after a leading space cannot redirect the added lines; a line with no current file is refused. A Copilot list is refused past 100 entries or 3 levels when the cut part holds a path and text or a patch, or past a budget of 5000 nodes.
- **Rejected:** skipping lines the guard does not understand.
- **Why:** the final security reviews found that a mismatch between the guard's parser and Codex's could hide a write to `.env`; a fail-closed guard refuses what it cannot read.
- **Undo:** not applicable before the release.

### D98. The recording of the Claude Code fixtures and the live hook test wait for the owner's Claude token (orchestrator ruling T5-login, 2026-12-07; the owner gave the token on 2026-12-08)

- **Chosen:** Task 5 Steps 4 and 5, Task 7 and Task 20 waited for the owner's Claude token. Until the recording landed, `fixtures.test.mjs` and `hook-io.test.mjs` were the only allowed red files of the kit suite, and Tasks 6 and 8 to 19 went on in order. After the token came, the recording ran with it and the fixtures were scrubbed and checked.
- **Why:** a login secret is the owner's decision, and the later tasks consume the isolation and fixture code, not the recordings.
- **Undo:** not applicable before the release.

### D99. The live hook test removes the installer's `AGENTS.md` and `CLAUDE.md` before the project commit (orchestrator ruling T7-isolate; the owner decided the explicit last step and the fourth paid run, 2026-12-08)

- **Chosen:** the hook test deletes the two instruction files the installer wrote, then the agent is told its last step explicitly (restore `default_roles` with a `*` role and recheck until the check passes). The owner approved the fourth paid run, and the final `auth.yaml` check stays.
- **Rejected:** keeping the instruction files in the test project.
- **Why:** with them present the agent read the installed instructions and refused to write the secret itself, so the guard was never tried; the test is about the guard, and the instruction files are the eval's job. This is a spec deviation listed for the owner.
- **Undo:** not applicable before the release.

## MCP authorization (issue #4, spec 0023), 2026-12-07

### D100. The `mcp` health entry is read from the health service; the public body stays plain (orchestrator ruling, 2026-12-07)

- **Chosen:** the health check is registered as `mcp` and its description names the broken key; `/auth/health` still answers the plain
  text `Degraded`. The tests read the entry from the health service.
- **Rejected:** a JSON health body with entries, which changes a public answer pinned since 0.1.0.
- **Undo:** easy; a later spec can add a detailed health answer.

### D101. A personal space is locked by `CompanyLock.AcquireSpaceAsync` (orchestrator ruling, 2026-12-07)

- **Chosen:** a new method locks the row of either kind; only the approval API and the code issuance use it.
- **Rejected:** changing `AcquireAsync` for every caller.
- **Undo:** easy.

### D102. Auth-Core checks `resource` itself; OpenIddict's resource checks are off (orchestrator ruling, 2026-12-07)

- **Chosen:** `DisableResourceValidation()` and `IgnoreResourcePermissions()`; this spec's handlers normalize and check `resource` at the
  authorization and token endpoints.
- **Rejected:** registering the resources with OpenIddict, which compares exactly and refuses an upper-case host the spec accepts.
- **Undo:** medium; every resource would then be registered at start.

### D103. Tests use the test host's issuer and catalog (orchestrator ruling, 2026-12-07)

- **Chosen:** resource `http://localhost:8080/mcp`, consent URL `http://localhost:8080/connect-agent`, `reports:read` and
  `reports:approve` where the spec says `notes:read` and `notes:write`.
- **Rejected:** a second test catalog for this spec.
- **Undo:** not applicable.

### D104. A `429` on the OAuth paths has the OAuth shape (orchestrator ruling, 2026-12-07)

- **Chosen:** `{"error":"too_many_attempts","error_description":...}` with `Retry-After` on authorize, token, register and the three
  metadata paths; the JSON API keeps its own shape.
- **Rejected:** the JSON API shape, which an OAuth client cannot read.
- **Undo:** hard once released: clients may read the code.

### D105. `approve` and `deny` bind an unbound request (orchestrator ruling, 2026-12-07)

- **Chosen:** a call without an earlier `GET` binds the request to the caller by the same conditional update; another account then gets
  `403 request_not_yours`.
- **Rejected:** refusing a decision without a `GET`, which breaks a consent screen that skips it.
- **Undo:** easy.

### D106. `AUTH_TESTS_MCP=on` runs the existing flows with the feature on (orchestrator ruling, 2026-12-07)

- **Chosen:** the test factory reads the variable; the final task runs the login, refresh, switch, logout, sign-up and provider classes
  once with it.
- **Rejected:** copies of those classes.
- **Undo:** easy.

### D107. Grant and request rows cascade from the person; the pruner removes ended grants first (orchestrator ruling, 2026-12-07)

- **Chosen:** `AgentGrants.UserId` and `PendingAgentRequests.UserId` cascade from `AspNetUsers`; the pruner deletes a client's ended
  grant rows before the client, so `restrict` on `ApplicationId` never fires for it.
- **Rejected:** no foreign key, which leaves rows of deleted people.
- **Undo:** a migration.

### D108. A broken consent URL turns the feature off and does not stop the start (orchestrator ruling, 2026-12-07)

- **Chosen:** `McpSettings.Load` catches the frontend-URL loader's exception for this one key and names the key in the start warning.
- **Rejected:** letting the shared loader stop Auth-Core.
- **Undo:** easy.

### D109. The new rate-policy cases live in `RatePoliciesTests` (orchestrator ruling, 2026-12-07)

- **Chosen:** a new class with the name criterion 26 gives; `RatePolicyTests` keeps its name, and Task 8 updates its one enum-wide
  assertion (five names and permits to six).
- **Rejected:** renaming the existing class.
- **Undo:** trivial.

### D110. `permission_not_held` is `403` at approve too (orchestrator ruling, 2026-12-07)

- **Chosen:** the approval API answers `403 permission_not_held`, as every other endpoint does.
- **Rejected:** `400`, as the spec's text says, which gives one code two statuses and breaks the error catalog.
- **Undo:** hard once released.

### D111. The OAuth-shaped codes of registration are in the catalog and in OpenAPI (orchestrator ruling, 2026-12-07)

- **Chosen:** `ProducesOAuthError(status, codes)`; the catalog gains `invalid_redirect_uri`, `invalid_client_metadata`,
  `request_not_yours` and, if missing, `temporarily_unavailable`; their sections in `errors.md` say the OAuth endpoints answer without
  `docs_url`.
- **Rejected:** leaving them out, which fails the catalog test of spec 0022.
- **Undo:** easy.

### D112. Disconnecting an agent is confirmed in its row, without a password (orchestrator ruling, 2026-12-07)

- **Chosen:** an inline confirmation, as on the keys screen; taking access away needs no confirmation window.
- **Rejected:** the password dialog of spec 0012 that the spec names.
- **Undo:** easy.

### D113. The sample's `/mcp` is written by hand, without an MCP SDK (orchestrator ruling, 2026-12-07)

- **Chosen:** a small endpoint that serves 2026-07-28 and the legacy 2025-11-25 and 2025-06-18 without a session; the tests pin every
  header.
- **Rejected:** the `mcp` package, a large tree in the hashed `requirements-image.txt`.
- **Undo:** easy; the endpoint is sample code.

### D114. Agents are let in by a `caller(...)` factory; `current_caller` is unchanged (orchestrator ruling, 2026-12-07)

- **Chosen:** `caller(allow_keys=False, allow_agents=False)` and `require_permission(..., allow_agents=...)` decide at build time.
- **Rejected:** a defaulted parameter on `current_caller`, which FastAPI reads from the query string, so `?allow_agents=true` would let
  an agent in.
- **Undo:** hard once released: the package's interface.

### D115. A person without a password confirms an agent through a provider (orchestrator ruling, 2026-12-07)

- **Chosen:** a `confirm_agent` re-authentication target; the request handle waits in `sessionStorage` for 10 minutes and the provider
  return goes back to the consent screen.
- **Rejected:** a password-only confirmation, which locks out provider-only accounts.
- **Undo:** easy.

### D116. The provider sign-in keeps the return address (orchestrator ruling, 2026-12-07)

- **Chosen:** `rememberReturnUrl` and `takeReturnUrl` keep a path of the app for 10 minutes; the provider return uses it when it has no
  other target.
- **Rejected:** losing the consent request when the person signs in with a provider.
- **Undo:** easy.

### D117. Amendments A1 to A4, A6 and A7 of spec 0023 are approved (owner decision, 2026-12-10)

- **Chosen:** the six amendments stand as written: a second code redemption keeps its `agent.grant_revoked` row (A1); a refresh after
  `block-client` is `invalid_client` (A2); the query cap counts the `?` (A3); the name rule also refuses U+200E, U+200F and U+061C (A4); a
  deleted account at ticket use is `invalid_request` (A6); a session end denies the person's unused approved tickets (A7). The spec's body
  now says the same.
- **Rejected:** none; the owner approved them as the orchestrator had recorded them.
- **Undo:** easy before the release, a contract change after it.

### D118. The sample's `/mcp` sends `error="invalid_token"` for a refused token, and only there (owner decision, 2026-12-10)

- **Chosen:** option B (amendment A5): a request that carried a bearer token which was refused gets
  `Bearer error="invalid_token", scope="notes:read", resource_metadata="…"`; a request with no token keeps the challenge without `error`
  (RFC 6750 section 3.1). The package `clients/python` is unchanged.
- **Rejected:** option A, the bare challenge for both, which departs from the SHOULD of RFC 6750 section 3. Option C, `invalid_token` in the
  whole package, a contract change of spec 0006 for every consumer with no benefit to a client (MCP clients ignore `error` on a `401`).
- **Undo:** easy; it is sample code.
