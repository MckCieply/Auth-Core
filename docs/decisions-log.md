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
