# The checks

Sixteen checks, worst first. Each finding names one place, `<path>:<line>`. The fix texts below are the defaults; fit them to
the code you read.

## Critical

### 1. A secret value in a file git tracks or would track

How: the scanner, step 3 of the skill. Each printed line is one finding; its title is `<detector> in a file git tracks or would track`.
Why: anyone who can read the repository can use the value, and it stays in git's history after the file changes.
Fix: move the value to `.env` (ignored by git) or to the server's secret store, put a reference in its place, and replace the
value itself (a new password, a new key): removing it from the file does not remove it from the history.

### 2. A key file tracked by git

How: step 4 of the skill (`*.key`, `*.pem`, `*.p12`, `*.pfx`); a PEM private key inside another file is check 1's `private key`.
Why: a signing or encryption key in git lets anyone who reads the repository sign tokens or read data as the product.
Fix: `git rm --cached <file>`, add the file's name to `.gitignore`, and make a new key; the old one is in the history.

## High

### 3. An endpoint with no guard

How: every route of the backend (FastAPI: `@app.get(...)`, `@router.post(...)` and the other methods, `app.add_api_route`). A
route is guarded when its parameters, or the `dependencies` of its router or app, use `auth.current_user`, `auth.current_caller`
or `auth.require_permission(...)`; in another stack, the stack's check of the token. Public endpoints (step 5 of the skill) are
not findings. Location: the line of the decorator.
Why: anyone on the network can call it, without signing in.
Fix: `user: Principal = Depends(auth.require_permission("<permission>"))`, or `auth.current_user` for a route any member may use.

### 4. A query without the company filter, or a company id from the request

How: find the tables with an `org_id` column (models, migrations). Every query that reads, changes or deletes rows of such a
table filters by the caller's `org_id` from the token (`user.org_id`). Also a finding: a company id read from the request body,
the path or a query parameter and used to choose rows. Location: the line of the query.
Why: one company's members see or change another company's rows.
Fix: `.where(Table.org_id == uuid.UUID(user.org_id))` on every query; take the company only from the token.

### 5. A token, an API key or a provider ticket in browser storage, a cookie of the app or a URL

How: in the frontend's source (not its tests): `localStorage.setItem`, `sessionStorage.setItem`, `localStorage[...] =`,
`document.cookie =`, or a URL built with the value (a query parameter, `router.navigate`, `window.location`), when the key or
the value is the access token, an API key (`authcore_...`) or the ticket of a provider's return. Location: the line of the write.
Why: any script on the page, and every extension, can read storage; a URL ends up in history, logs and `Referer` headers.
Fix: keep the token in memory only, as the Angular service of `auth-core-integrate` does; the session lives in Auth-Core's
`HttpOnly` cookie.

### 6. The token sent to another origin, or to a path of `/auth` that does not need it

How: the code that adds `Authorization: Bearer` (the Angular interceptor's `TOKEN_PATH_PREFIXES` and `TOKEN_PATHS`, a fetch
wrapper). A finding: a full URL of another origin in those lists, a header added to every request with no path check, or a
prefix that covers all of `/auth` (`'/auth'`, `'/auth/'`).
Why: another origin receives a token that signs in as the person; a path of `/auth` that does not read the token only gets it
into its logs.
Fix: list the product's API prefix and the exact paths of `/auth` that need the token, as the skill's copy of the interceptor does.

### 7. CORS that allows credentials, or any origin

How: the backend (`CORSMiddleware` with `allow_origins=["*"]`, an `allow_origin_regex` that matches any origin, or either of
these together with `allow_credentials=True`) and the proxy (`Access-Control-Allow-Origin: *`, or the request's origin sent
back), on `/auth` or on the backend. `allow_credentials=True` with a fixed, explicit list of origins is the normal cross-origin
setup: it is not this finding; note it as Low, because the app should still have one origin. Credentials together with a
wildcard, a regex for any origin or a reflected origin is the finding. Location: the line of the setting.
Why: a page on another site can call the API with the person's cookies or read the answers.
Fix: serve the app, `/auth` and `/api` from one origin behind one proxy, with no CORS.

### 8. Token keys or key checks over plain `http` to a host outside the internal network

How: `jwks_url` and `key_verify_url` of the package (`AUTH_JWKS_URL` and `AUTH_KEY_VERIFY_URL` in the environment). Internal:
`localhost`, `127.0.0.1`, `[::1]`, a compose service name (no dot), `10.x.x.x`, `172.16.x.x` to `172.31.x.x`, `192.168.x.x`,
names that end in `.internal` or `.local`. Any other host with `http://` is a finding. Known limits: a name with no dot can be a
public intranet alias, and `100.64.0.0/10` (carrier-grade NAT, used by some VPNs) is not on the list, so it is a finding; say in
the finding that the developer knows whether the host is private.
Why: on the way, someone can swap the signing keys or the answer of a key check, and the backend then accepts their tokens.
Fix: `https://`, or the internal service name.

### 9. API keys on a person's routes, or on every route

How: `allow_keys=True` or `auth.current_caller` on a route that serves a person's own data or account (`/me`, `/account`,
`/profile`, a route that picks rows by `user.sub`, deleting a person's data), or on every route (a dependency of the router or
the app with `allow_keys=True`, or every guarded route has it). Location: the line of the route.
Why: a key belongs to a company, not to a person; on such a route a program acts as nobody, or as everybody.
Fix: take `allow_keys=True` off; keep it only on the routes the developer named for programs.

## Medium

### 10. A default role that holds `"*"` or `keys:manage`, other than the first admin's

How: in the manifest, the first admin's role is the first default role that holds `"*"` (else the first that holds
`members:manage`). Any other default role that holds `"*"` or `keys:manage` is a finding. Location: the role's line.
Why: `"*"` includes `org:delete`, the right to delete the whole company, and, with keys on, `keys:manage`, the right to make
keys with the holder's permissions.
Fix: list the permissions the role needs, by name.

### 11. Per-company data kept after the company changes

How: the frontend's stores, signals and caches of company data. When the token's `org_id` changes (a switch, a refresh), the app
reloads that data or the page. A finding: a list loaded once and never loaded again after `switchTo(...)` or a change of
`me().org_id`. Location: the line where the data is kept.
Why: after a switch, the screen still shows the first company's rows to someone who may not be a member of it.
Fix: load the data again whenever `me().org_id` changes, or reload the page after a switch.

### 12. A production template or compose file with unsafe settings

How: the files the developer names as production, or whose name holds `prod`: `http://` addresses in the `AUTH_FRONTEND_*`
variables, `AUTH_RATE_LIMIT_ENABLED=false`, or `AUTH_PROXY_KNOWN_NETWORKS` (in a compose file also `Auth__Proxy__KnownNetworks__0`, `__1` and so on; `KnownProxies` is the
single-address form and is fine) wider than one address (an IPv4 prefix shorter than
`/32`, an IPv6 prefix shorter than `/128`). Location: the line.
Why: mail links over `http` can be read on the way; without the limiter, passwords can be guessed at speed; a wide proxy network
lets any address in it claim to be any client.
Fix: `https://` addresses, the limiter on, the proxy's one address.

### 13. Proxy access logs kept for the paths that carry one-time tokens

How: the proxy's configuration (Caddyfile, nginx, Traefik). A finding: access logs on, with no exclusion for `/reset`,
`/verify`, `/invite`, `/complete-signup`, `/auth/providers/*/start` and `/auth/providers/*/callback`. Location: the line that
turns the log on.
Why: those URLs carry tokens and tickets that sign a person in or change their password; a log keeps them.
Fix: leave those paths out of the access log (Caddy: `log_skip` with a matcher of the paths; nginx: `access_log off;` in their
`location` blocks).

### 14. `.env` not ignored by git

How: `git check-ignore -q .env` exits 1 (the root `.env`; a nested `.env` is found by check 1 only when git does not ignore it).
Location: the end of `.gitignore`, or `.gitignore` itself when the file does not exist yet (it is to be created).
Why: the first `git add .` publishes every secret of the project.
Fix: add the line `.env` to `.gitignore`.

## Low

### 15. The app's responses without the headers

How: the configuration that serves the frontend (the proxy, the server of the built app). The headers of the Angular guide,
step 6 (https://github.com/MckCieply/Auth-Core/blob/v0.7.0/docs/integration/angular.md): `Referrer-Policy: no-referrer` first,
then `Content-Security-Policy`, `X-Content-Type-Options: nosniff`, and `Cache-Control: no-cache` on `index.html`. One finding per
missing header. When the repository has no such configuration, list the check under "Not checked".
Why: without `Referrer-Policy`, the token in a mail link's URL is sent to the next site the page loads from.
Fix: set the headers as the Angular sample's Caddyfile does.

### 16. The server version behind the skill's version

How: the server version of "Before you start", compared with 0.7.0. Location: where the version was found (`.auth-core/kit.json:<line>`,
the compose file's `image:` line).
Why: the checks and the skills describe 0.7.0; an older server lacks what they assume.
Fix: update the server to the skill's version, or install the skills of the server's version.
