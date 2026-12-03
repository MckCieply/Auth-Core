# ADR 0005 — API keys are verified by introspection

- **Status:** Accepted
- **Date:** 2026-12-03
- **Deciders:** Alex (orchestrator, under the owner's mandate; the owner reviews afterwards)
- **Amends:** [ADR 0003](0003-openiddict-jwt-tokens.md)

## Context

ADR 0003 and the design brief let a product backend verify an access token offline against a cached key set: the
backend calls Auth-Core only to refresh that cache, never per request. [Spec 0020](../superpowers/specs/0020-api-keys-for-programs.md)
adds API keys: static, operator-issued, expiring, revocable credentials that a program sends as
`Authorization: Bearer <key>`. A static key cannot be checked offline: whether it is still valid is a fact that only
Auth-Core's database holds. Two ways were weighed:

- **Introspection:** the backend sends the key to an Auth-Core endpoint and caches the answer for a short time.
- **Exchange:** the backend trades the key for a short-lived JWT and keeps verifying JWTs offline.

## Decision

API keys are verified by **introspection**: `POST /auth/keys/verify`, called by the product backend with a verifier
secret of its own, answers whether the key is active and, if it is, its id, company, permissions and expiry, with
`cache_for` (at most 30 seconds). The backend reuses an answer for at most that long.

This amends the "never per request" rule of ADR 0003 for API keys only: a backend calls Auth-Core at most once per key
per `cache_for`. Access tokens of people are verified offline exactly as before.

Exchange was rejected because:

- every JWT the instance signs passes the authorization of Auth-Core's own endpoints; a token minted for a key would
  rely on a side effect (its `sub` is not a member) to stay out of the people-only endpoints;
- its revocation delay is the token's lifetime plus the consumer package's clock leeway (5 minutes), far above the
  60-second target unless that leeway changes for every product;
- it adds a grant to the token pipeline that login and refresh share.

## Consequences

- **Positive:** revocation reaches a product within 30 seconds; a key is never a token that Auth-Core itself accepts;
  the token pipeline is untouched.
- **Negative:** a product that accepts keys depends on Auth-Core being reachable for a key it has not seen in the last
  30 seconds (it answers `503 auth_unavailable` otherwise, as it does today for an unknown signing key); one more
  secret (the verifier secret) to configure in both services.
- **Reversible:** an exchange can be added later on top of the same key store without changing the key format.
