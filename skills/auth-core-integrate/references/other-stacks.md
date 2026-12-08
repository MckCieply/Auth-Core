# Any other stack

Before you change a file, say exactly:

"This is an untested path: Auth-Core has no sample for <stack>, so I am working from the API description and the FastAPI and
Angular samples. Review what I write and test it before you rely on it."

Work from the API contract: https://mckcieply.github.io/Auth-Core/openapi/<server version>.json, or `GET /auth/openapi/v1.json`
of a running server, and from the rules below.

## Checking a token (the backend)

- RS256 only; refuse every other `alg`, `none` included.
- The header carries `typ: at+jwt` and a `kid`; fetch the key of that `kid` from the issuer plus `/.well-known/jwks.json`
  (`AUTH_JWKS_URL` overrides it), cache it, and fetch again for an unknown `kid`.
- `iss` equals `AUTH_ISSUER`; `aud` equals `AUTH_AUDIENCE`; `exp` and `iat` hold, with 5 minutes of skew at most.
- The claims `sub`, `org_id`, `roles` and `permissions` are present; `org_kind` is `organization` or `personal`.
- The company is `org_id`, and nothing else. Every query filters by it.

## What the backend answers

| Case | Answer |
| --- | --- |
| no token, a malformed one, a bad signature, a wrong `iss` or `aud`, expired | `401` |
| a valid token without the permission | `403 {"error":"forbidden"}` |
| the keys cannot be fetched and none is cached | `503 {"error":"auth_unavailable"}` |

## The frontend

- One origin for the app, `/auth` and the API; no CORS for `/auth`.
- The access token in memory only. At start, `POST /auth/refresh` once (the cookie goes by itself); on `401` from an API call,
  one refresh and the request again, once.
- The token goes only to the app's own origin and only to the product's API prefixes, any path that starts with `/auth/org`, and
  exactly these paths: `/auth/me`, `/auth/account`, `/auth/account/confirm`, `/auth/providers/connect`,
  `/auth/account/logins/unlink` and `/auth/account/password`. No other `/auth` path gets it.
