# Spec 0023 — AI agents sign in to a product's MCP server (MCP authorization)

- **Status:** Draft until the implementation plan. The owner decided the direction on 2026-12-06 (D56 to D59). The
  rulings marked "(orchestrator ruling, review in the morning)" wait for the owner's review.
- **Date:** 2026-12-06
- **Author:** Alex
- **Issue:** [#4](https://github.com/MckCieply/Auth-Core/issues/4), steps 1 to 3 (D54). The device flow of #4 is not in
  this spec.
- **Release:** 0.7.0, with the Python package `python-v0.3.0`.
- **Context:** specs [0001](0001-login-and-token-issuance.md) (the access token and its claims),
  [0002](0002-refresh-and-logout.md) (refresh rotation, reuse detection, the `auth_rt` cookie),
  [0005](0005-tenancy-and-rbac.md) (companies, the permission catalog, the company lock, safety rule 1),
  [0006](0006-python-consumer-package.md) (the Python package), [0012](0012-github-and-managing-logins.md) (the session
  of this device and its confirmation window), [0015](0015-multiple-companies.md) (the token's company) and
  [0021](0021-api-keys-self-service.md) (the grant rule "nobody grants more than they hold"). ADRs
  [0002](../../adr/0002-headless-rest-api.md) (no pages in Auth-Core) and
  [0004](../../adr/0004-same-origin-cookie-refresh.md) (Auth-Core and the consumer app share one origin) do not change.
  The protocol is the MCP authorization specification, revision 2026-07-28, with RFC 6749, RFC 7636 (PKCE), RFC 8414
  (server metadata), RFC 8707 (resource indicators), RFC 9068 (JWT access tokens), RFC 9207 (`iss` in the response),
  RFC 9728 (protected resource metadata), RFC 7591 (dynamic registration) and Client ID Metadata Documents.

## Goal

Today only a person signs in, through the consumer app, and gets a token for the product's own API. An AI agent (a
coding tool, a desktop assistant, the MCP Inspector) cannot act for that person. In 0.7.0 a product can put an MCP
server in front of its data, and any MCP client that follows the current MCP authorization specification connects to
it with no setup by the operator:

1. The agent calls the MCP server, gets `401` with a pointer to the server's protected resource metadata, and from
   there finds Auth-Core's server metadata.
2. The agent registers itself (a Client ID Metadata Document, or dynamic registration) and opens Auth-Core's
   authorization endpoint in the person's browser.
3. Auth-Core sends the browser to the consumer app's consent screen (D56). The person signs in there if needed, picks
   one company (D58) and approves permissions that are at most what they hold there (D59).
4. The browser goes back to the agent with a code. The agent exchanges it, with PKCE, for an access token whose
   audience is that MCP server only, and a refresh token.
5. The person, or a company admin, sees the connected agent and can disconnect it. Refresh stops at once; an access
   token already issued stops at its expiry, 10 minutes at most.

Nothing changes for a product that does not turn the feature on: every path this spec adds answers as an unmapped
path, and every existing answer stays byte for byte the same.

Concretely, this is met when this sequence works against the development stack with the notes sample
(`http://localhost:8088`, the development admin `admin@example.com`; `$T` is the admin's access token from
`POST /auth/login`):

```
curl -i -X POST http://localhost:8088/mcp -H 'Content-Type: application/json' -H 'Mcp-Method: server/discover' -d '{"jsonrpc":"2.0","id":1,"method":"server/discover",...}'
#   -> 401  WWW-Authenticate: Bearer resource_metadata="http://localhost:8088/.well-known/oauth-protected-resource/mcp", scope="notes:read"
curl http://localhost:8088/.well-known/oauth-protected-resource/mcp
#   -> 200 {"resource":"http://localhost:8088/mcp","authorization_servers":["http://localhost:8088/auth"],...}
curl http://localhost:8088/.well-known/oauth-authorization-server/auth
#   -> 200 {"issuer":"http://localhost:8088/auth","authorization_endpoint":".../auth/oauth/authorize",
#           "code_challenge_methods_supported":["S256"],"client_id_metadata_document_supported":true,...}
curl -X POST http://localhost:8088/auth/oauth/register -H 'Content-Type: application/json' \
  -d '{"client_name":"Test agent","redirect_uris":["http://127.0.0.1:33418/callback"],"application_type":"native"}'
#   -> 201 {"client_id":"<24 chars>","token_endpoint_auth_method":"none",...}
curl -i -c jar "http://localhost:8088/auth/oauth/authorize?response_type=code&client_id=$C&redirect_uri=http%3A%2F%2F127.0.0.1%3A33418%2Fcallback&code_challenge=$CC&code_challenge_method=S256&resource=http%3A%2F%2Flocalhost%3A8088%2Fmcp&scope=notes%3Aread&state=xyz"
#   -> 302 Location: http://localhost:8088/connect-agent?request=<handle>   (sets auth_ar_<label> in jar)
curl -b jar -H "Authorization: Bearer $T" http://localhost:8088/auth/oauth/requests/<handle>
#   -> 200 {"client":{"name":"Test agent","verified_host":null,...},"requested_permissions":["notes:read"],"companies":[...]}
curl -b jar -H "Authorization: Bearer $T" -H 'Content-Type: application/json' \
  -d '{"org_id":"<company>","permissions":["notes:read"]}' http://localhost:8088/auth/oauth/requests/<handle>/approve
#   -> 200 {"redirect_to":"http://localhost:8088/auth/oauth/authorize?...&approval=<ticket>"}
curl -i -b jar "<redirect_to>"
#   -> 302 Location: http://127.0.0.1:33418/callback?code=<code>&state=xyz&iss=http%3A%2F%2Flocalhost%3A8088%2Fauth
curl -X POST http://localhost:8088/auth/oauth/token -d grant_type=authorization_code -d code=<code> \
  -d client_id=$C -d redirect_uri=http://127.0.0.1:33418/callback -d code_verifier=$CV -d resource=http://localhost:8088/mcp
#   -> 200 {"access_token":"<A>","token_type":"Bearer","expires_in":600,"refresh_token":"<R>","scope":"notes:read"}
curl -X POST http://localhost:8088/mcp -H "Authorization: Bearer <A>" ...      -> 200 (tools work)
curl http://localhost:8088/api/notes -H "Authorization: Bearer <A>"            -> 401 (wrong audience)
curl -X DELETE -H "Authorization: Bearer $T" http://localhost:8088/auth/account/agents/<grant id>   -> 204
curl -X POST http://localhost:8088/auth/oauth/token -d grant_type=refresh_token -d refresh_token=<R> -d client_id=$C
#   -> 400 {"error":"invalid_grant",...}
```

`scripts/e2e-mcp.sh` runs this sequence headless, and the MCP Inspector connects to the sample by hand.

## In scope

- Server metadata (RFC 8414 and OpenID discovery paths) with an explicit issuer, never built from the request's host.
- Client registration: Client ID Metadata Documents and dynamic registration (RFC 7591), both public clients only; a
  manifest switch for each; operator commands to add, list, block and unblock clients.
- The authorization endpoint (code, PKCE S256 required, `resource` required), the consent hand-off to the consumer app
  and the approval API the consumer app calls with the person's own token.
- A form-encoded OAuth token endpoint for `authorization_code` and `refresh_token`, beside the JSON endpoints, which do
  not change.
- Agent access tokens with one audience per MCP server, the claims that tell them from a person's token, and the re-check
  of every grant at each refresh.
- Lists and disconnection of connected agents for the person and for a company admin.
- Storage, migration, audit kinds, rate limits, CORS on the public OAuth endpoints, configuration, health, OpenAPI.
- The Python package `python-v0.3.0` (the agent caller), an MCP endpoint in the notes sample backend, the consent
  screen and a "Connected agents" screen in the notes sample frontend, an end-to-end script and the documents.

## Out of scope

- The device flow of #4 (D54), and step 4 onward of #4.
- A consent page, a sign-in page or any other page served by Auth-Core (D56).
- Confidential clients: client secrets, `private_key_jwt`, mTLS. Every agent is a public client with PKCE.
- RFC 7592 (managing a registration), RFC 7009 (token revocation by the client), RFC 7662 (introspection) for agent
  tokens, pushed authorization requests (RFC 9126), DPoP.
- OpenID Connect sign-in for agents: no ID token and no userinfo endpoint. An `openid` scope is dropped (Decision 15).
- Agent-only scopes beside the product permissions (D59 rejected them; a later spec may add them).
- Silent re-authorization (`prompt=none`) and remembered consent: every authorization asks the person (Decision 8).
- A mail to the person when an agent connects (Decision 24).
- Token exchange, so an MCP server can call another API as the person (token passthrough stays forbidden).
- The kit's skill that generates a consent screen in a consumer app. Spec 0014's kit uses the contract of this spec.

## Contract

### General rules

- **The switch.** The feature exists only while the manifest's `mcp.enabled` is `true` and the configuration is
  complete (see Configuration and health). While it does not exist, every path of this spec, with any method, with and
  without a token, gets exactly the answer of an unmapped path of the same prefix: `/auth/oauth/...` and
  `/auth/account/agents...`, `/auth/org/agents...` and `/auth/.well-known/openid-configuration` as
  `/auth/no-such-path` and `/auth/org/no-such-path`, and `/.well-known/oauth-authorization-server/auth` and
  `/.well-known/openid-configuration/auth` as `/.well-known/no-such-path`. The OpenAPI document then equals 0.6.0's.
- **How the switch is built.** OpenIddict claims its endpoint paths when the builder runs, before the manifest is read,
  so its three endpoints of this spec are switched off by handlers, not by leaving them out:
  - `McpAuthorizationSwitch` on `ExtractAuthorizationRequestContext` and `McpConfigurationSwitch` on
    `ExtractConfigurationRequestContext` call `context.SkipRequest()` while `McpFeature.Enabled` is false.
  - `McpTokenSwitch` on `ExtractTokenRequestContext` does the same for the path `/auth/oauth/token` only. It is ordered
    before `JsonLoginRequestHandler` and `UnhandledTokenRequestGuard`, so the guard's `400` never answers that path.
  - A skipped request goes on through the pipeline and gets the unmapped answer. The other paths (the approval API, the
    lists, registration) are mapped by `Program.cs` only while the feature is on.
- **Existing contracts do not change.** `POST /auth/login`, `/auth/refresh`, `/auth/switch`, `/auth/logout`, the
  sign-up and provider endpoints keep their JSON bodies, their `auth_rt` cookie and their answers byte for byte, with the
  feature on and off. The error shape `{"error":"<code>"}` of Auth-Core's JSON API stays. The OAuth endpoints of this
  spec (`authorize`, `token`, `register`, the metadata) answer in the OAuth shape of their RFCs
  (`{"error":"<code>","error_description":"<text>"}`), because MCP clients parse that shape.
- **One origin.** The consent screen is on the issuer's origin (ADR 0004). The authorization endpoint sets a cookie the
  approval API needs, so a consent screen on another origin cannot work, and the configuration check refuses it.
- **No page.** Auth-Core answers JSON or a redirect. Every redirect goes to the consumer app's consent URL, or, after the
  person's decision, to a redirect URI registered by the client (Decision 7).
- **Every new JSON answer** carries `Cache-Control: no-store` and `Pragma: no-cache`, takes bodies of at most 8 KiB
  (`400 invalid_request` beyond) and `application/json; charset=utf-8` only (`415` for another charset), as the company
  API does today.

### The manifest block `mcp` (Decisions 26 and 29)

```yaml
mcp:
  enabled: true                 # default false; the block may be absent
  self_registration: true       # default true; false turns off both ways a client registers itself (D57)
  dynamic_registration: true    # default true; false turns off RFC 7591 only (deprecated by MCP 2026-07-28)
```

- Each value is a plain boolean, checked on the parser's events like `api_keys` (`ManifestParser`, a new
  `McpShapeError`). An unknown key, a non-boolean or `dynamic_registration: true` with `self_registration: false` makes
  the manifest invalid; the last valid manifest stays and `/auth/health` says `Degraded`, as today.
- The block is written into `ActiveManifests` only when `enabled` is `true`, so the stored form of every older manifest
  stays the same.
- `Manifest` gains an `Mcp` option (`McpOption`, beside `ApiKeysOption`). The manifest is read once at start, so
  `McpFeature.Enabled` (beside `ApiKeyFeature.Enabled`) decides what `Program.cs` maps.
- With `self_registration: false`, only clients the operator adds with `add-client` exist. With
  `dynamic_registration: false`, `POST /auth/oauth/register` answers as an unmapped path and the metadata has no
  `registration_endpoint`.

### Configuration

| Key | Production variable | Meaning |
| --- | --- | --- |
| `Auth:Mcp:Resources:<n>` | `AUTH_MCP_RESOURCE` (first entry) | The MCP servers' canonical URIs, 1 to 10 entries (Decision 4) |
| `Auth:App:FrontendUrls:AgentConsent` | `AUTH_FRONTEND_AGENT_CONSENT_URL` | The consumer app's consent screen (Decision 3) |
| `Auth:RateLimit:Register:PermitPerMinute` | none | The new `register` policy, default 10 |

A resource is an absolute URI with scheme `https`, a lowercase host, no default port, no query, no fragment, no user
info and no trailing slash (`https://notes.example.com/mcp`). Plain `http` is accepted only in the `Development`
environment and only for `localhost` or `127.0.0.1`. No resource may equal `Auth:Tokens:Audience`, the issuer, or a
prefix of the issuer, and no two resources may be equal. The consent URL is read by
`MailSettingsLoader.OptionalFrontendUrl` like the other frontend URLs; its origin must equal the origin of
`Auth:Tokens:Issuer`. `deploy/.env.prod.example` and `deploy/docker-compose.prod.yml` gain the two variables, empty by
default.

**Comparing a `resource`** (at the authorization and token endpoints). MCP 2026-07-28 asks servers to accept an
uppercase scheme and host. The requested value is normalized before the comparison:

- the scheme and host are lowercased;
- a default port (`:443` for `https`, `:80` for `http`) is removed;
- a path that is exactly `/` is removed, so `https://host/` equals `https://host`.

Nothing else is normalized: no percent-decoding and no dot-segment removal. A trailing slash on a longer path stays, so
`https://host/mcp/` differs from `https://host/mcp`. The normalized value is then compared character for character with
each configured resource. A requested `resource` with a query, a fragment or user info is refused. The token's `aud` is
always the configured form.

### Configuration and health

With `mcp.enabled: true` and a resource list or a consent URL that is missing or breaks a rule above, Auth-Core starts,
the feature does not exist (the switch's answers), `/auth/health` says `Degraded` with the entry `mcp` and a reason
naming the key, and the start logs one warning naming the key. This follows the providers' missing keys. With the
feature off, the keys are not read.

### Server metadata

For an issuer with a path, MCP clients try three addresses in order. Auth-Core serves one document at all three:

- `GET /.well-known/oauth-authorization-server/auth`: RFC 8414 for the issuer path `/auth`. It is outside `/auth`, so
  the proxy needs a route for it (see Proxy routes).
- `GET /.well-known/openid-configuration/auth`: the OpenID form with the path appended. Also outside `/auth`.
- `GET /auth/.well-known/openid-configuration`: the OpenID Connect Discovery form. It works through the existing `/auth`
  route.

A deployment whose proxy forwards only `/auth` still works through the third address. The first two save a client two
failed requests.

OpenIddict's configuration endpoint serves all three (`SetConfigurationEndpointUris` gains the three, replacing today's
empty list). OpenIddict builds its own document from its options; for example its `grant_types_supported` holds
`password`. So a handler, `McpMetadataWriter`, on `HandleConfigurationRequestContext` and ordered after OpenIddict's
built-in handlers, writes the whole document itself:

- every endpoint address from `Auth:Tokens:Issuer`: the issuer plus a fixed suffix. The request's `Host`,
  `X-Forwarded-Host` and `X-Forwarded-Proto` are never read;
- the arrays `response_types_supported`, `response_modes_supported`, `grant_types_supported`,
  `code_challenge_methods_supported`, `token_endpoint_auth_methods_supported` and `scopes_supported`, with the values
  below, replacing OpenIddict's;
- `client_id_metadata_document_supported` and `authorization_response_iss_parameter_supported`;
- and it removes every other field.

The document holds exactly these fields:

```json
{
  "issuer": "http://localhost:8088/auth",
  "authorization_endpoint": "http://localhost:8088/auth/oauth/authorize",
  "token_endpoint": "http://localhost:8088/auth/oauth/token",
  "registration_endpoint": "http://localhost:8088/auth/oauth/register",
  "jwks_uri": "http://localhost:8088/auth/.well-known/jwks.json",
  "response_types_supported": ["code"],
  "response_modes_supported": ["query"],
  "grant_types_supported": ["authorization_code", "refresh_token"],
  "code_challenge_methods_supported": ["S256"],
  "token_endpoint_auth_methods_supported": ["none"],
  "scopes_supported": ["notes:read", "notes:write", "offline_access"],
  "client_id_metadata_document_supported": true,
  "authorization_response_iss_parameter_supported": true
}
```

- `issuer` equals `Auth:Tokens:Issuer` character for character.
- `registration_endpoint` is present only while dynamic registration is on. `client_id_metadata_document_supported` is
  `true` only while self-registration is on, and `false` otherwise.
- `scopes_supported` lists the catalog's product permissions (no built-in, no `*`, no `keys:manage`), in catalog order,
  and then `offline_access`.
- The document never lists `password`, the JSON token paths, a userinfo, end-session, introspection or revocation
  endpoint.
- Agents get no ID token, so the fields that only OpenID Connect sign-in needs are among the removed ones:
  `id_token_signing_alg_values_supported`, `subject_types_supported`, `claims_supported`, `claims_parameter_supported`
  and `request_parameter_supported`. The plan pins the whole document, field by field (criterion 5).
- `/auth/.well-known/jwks.json` does not change.

### Proxy routes

The notes sample's `samples/notes-web/Caddyfile` and `samples/notes-api/Caddyfile` gain:

- `/.well-known/oauth-authorization-server/auth` and `/.well-known/openid-configuration/auth` to Auth-Core.
- `/.well-known/oauth-protected-resource/mcp` and `/mcp` to the notes backend.

`docs/operations/mcp.md` gives an operator the same four routes for their own proxy.

### CORS on the public OAuth endpoints (Decision 20)

Browser-based MCP clients (the MCP Inspector among them) call the metadata, registration and token endpoints from
another origin. These five paths answer CORS for any origin:

- the three metadata paths (`GET`);
- `POST /auth/oauth/register`;
- `POST /auth/oauth/token`.

The answer is `Access-Control-Allow-Origin: *`, never `Access-Control-Allow-Credentials`, with
`Access-Control-Expose-Headers: WWW-Authenticate, Retry-After`. A preflight allows `GET` and `POST` with the header
`Content-Type`, max age 600. These endpoints read no cookie and no `Authorization` header, so no ambient credential
crosses origins.

**Where it runs.** A new `McpCorsMiddleware` sits in `Program.cs` after `UseClientAddress` and before
`RateLimitMiddleware`, so before `UseAuthentication`, where OpenIddict claims its paths. It answers an `OPTIONS`
preflight to one of the five paths itself, with `204` and the headers above, and does not call the rest of the pipeline.
Without that, OpenIddict would claim `OPTIONS /auth/oauth/token` and `UnhandledTokenRequestGuard` would answer `400`.
For the other methods it adds the headers when the response starts, so a `429` from the rate limiter and every OAuth
error carry them too. With the feature off it does nothing, and the paths answer as unmapped paths. Every other path of
Auth-Core, the authorization endpoint and the approval API among them, keeps no CORS headers.

### Client registration (D57, Decision 1)

There are two ways a client registers itself, and one way the operator registers it. Each client is an OpenIddict
application (`OpenIddictApplications`), client type `public`, consent type `explicit`. Its permissions are exactly:
the authorization and token endpoints, the grant types `authorization_code` and `refresh_token`, and the response type
`code`. Its redirect URIs are exactly those registered. An `AgentClients` row describes it (see Storage).

**Redirect URI rule** (Decision 23). Each redirect URI is either `https` with a host, or `http` with the host
`127.0.0.1`, `[::1]` or `localhost`, with or without a port. It has no fragment, no user info and at most 2,000
characters. Every other scheme is refused, private-use schemes such as `myapp:` among them. A client has 1 to 5
redirect URIs. A client of `application_type` `web` has `https` redirect URIs only.

**Matching a redirect URI** (RFC 8252 §7.3, OAuth 2.1 §4.1.1). An `https` redirect URI is compared exactly, character
for character. A loopback `http` redirect URI matches a registered loopback URI when the scheme, host, path and query
are equal; the port is ignored, because a local agent listens on a port the system picks at each start. The host is not
interchangeable: `127.0.0.1` matches only `127.0.0.1`. OpenIddict 7.7.1 compares exactly, so the plan replaces its
client redirect URI check (`ValidateClientRedirectUri`) for applications that have an `AgentClients` row with a handler
that applies this rule. Other applications keep OpenIddict's check. At the token endpoint, `redirect_uri` must equal the
one of the authorization request exactly, port included.

**Name rule.** The `client_name` is 1 to 100 characters after Unicode NFC normalization. It has no control character,
no bidirectional control (U+202A to U+202E, U+2066 to U+2069, and the marks U+200E, U+200F and U+061C; A4) and no line break. It is shown as plain text, never as
HTML.

#### Client ID Metadata Documents (preferred by MCP 2026-07-28)

A `client_id` that starts with `https://` is a metadata document URL. The URL rules follow the Client ID Metadata
Document draft, with two stricter choices (Decision 28):

- scheme `https`, a host name (not an IP literal), and no port or port `443`;
- a path other than empty or `/`, with no `.` or `..` segment (also not percent-encoded);
- no query (the draft says "should not"; Auth-Core refuses it), no fragment, no user info;
- at most 512 characters.

The URL is the client id, in `OpenIddictApplications.ClientId` and in `AgentClients.ClientId`. OpenIddict's column is
`character varying(100)` today, so the migration widens it to 512 (see Storage).

Auth-Core resolves it when it first meets it at the authorization endpoint, before OpenIddict checks the client:

1. **Fetch.** `GET` the URL over `https` on port 443 only. The certificate is validated by the system's default rules;
   there is no custom validation callback. No redirect is followed. The whole fetch takes at most 5 seconds. The wait
   for one of the 8 fetch slots counts in those 5 seconds, and a fetch that finds no slot in time is refused like a
   timeout and is not remembered as a failed URL. Automatic decompression is off, and an answer with a
   `Content-Encoding` other than `identity` is refused. The body is read up to 5 KiB and refused beyond. The answer
   must be `200` with the media type `application/json`. At most 8 fetches run at once in the whole process, and one
   per URL: a second request for the same URL waits for the first fetch's result.
2. **Guard the address (SSRF).** A named `HttpClient` used for nothing else, with `UseProxy = false` and
   `AllowAutoRedirect = false`, connects through a `SocketsHttpHandler.ConnectCallback`. The callback resolves the host,
   checks each address, and connects to a checked address itself. So the checked address is the connected address, and
   a DNS change between check and connect changes nothing. Only global unicast addresses are allowed:
   - An IPv4-mapped IPv6 address (`::ffff:a.b.c.d`) is unwrapped and checked as IPv4.
   - IPv4: refused when in `0.0.0.0/8`, `10.0.0.0/8`, `100.64.0.0/10`, `127.0.0.0/8`, `169.254.0.0/16`,
     `172.16.0.0/12`, `192.0.0.0/24`, `192.0.2.0/24`, `192.88.99.0/24`, `192.168.0.0/16`, `198.18.0.0/15`,
     `198.51.100.0/24`, `203.0.113.0/24`, `224.0.0.0/4` or `240.0.0.0/4` (which holds `255.255.255.255`).
   - IPv6: allowed only inside `2000::/3`, and then refused when in `64:ff9b::/96`, `64:ff9b:1::/48` (NAT64),
     `2001::/23` (IETF protocol assignments, Teredo `2001::/32` among them), `2001:db8::/32`, `2002::/16` (6to4) or
     `3fff::/20`. This leaves out `::/128`, `::1/128`, `fc00::/7`, `fe80::/10`, `fec0::/10` and `ff00::/8`.
   - When no address of the host is allowed, the fetch fails.
3. **Check the document.** `client_id` equals the URL character for character. `client_name` follows the name rule.
   `redirect_uris` follows the redirect rule. `token_endpoint_auth_method` is absent or `none`. `grant_types` and
   `response_types`, if present, are subsets of `["authorization_code","refresh_token"]` and `["code"]`. `client_uri`,
   if present, is `https`. Other members are ignored, `logo_uri` among them, which is never stored or shown.
4. **Store.** Create or update the OpenIddict application (client id = the URL, redirect URIs from the document) and
   its `AgentClients` row (method `metadata_document`, `MetadataExpiresAt`).
5. **Cache.** `Cache-Control: max-age` is honoured within 5 minutes and 24 hours; without it the copy is kept 1 hour. A
   failed fetch is remembered 5 minutes per URL, so repeated requests do not repeat it. After expiry the next
   authorization request fetches again. If that fetch fails, the request is refused; the stored copy is never used
   past its expiry (Decision 27). The token endpoint never fetches.

Any failure is the authorization error `invalid_client` (see Authorization endpoint, step 1). With self-registration
off, an unknown `https://` client id is `invalid_client` with no fetch.

#### Dynamic registration: `POST /auth/oauth/register` (RFC 7591; deprecated by MCP 2026-07-28, kept for older clients)

Anonymous, JSON, at most 8 KiB. Request:

```json
{
  "client_name": "Test agent",
  "redirect_uris": ["http://127.0.0.1:33418/callback"],
  "application_type": "native",
  "client_uri": "https://agent.example",
  "grant_types": ["authorization_code", "refresh_token"],
  "response_types": ["code"],
  "token_endpoint_auth_method": "none"
}
```

- `client_name`, `redirect_uris` and `application_type` (`native` or `web`) are required.
- `client_uri` is optional; when present, it is `https`. It is stored for the operator's list and is never shown as
  verified.
- `grant_types` and `response_types` are optional and checked as for a metadata document.
- `token_endpoint_auth_method` is optional. Whatever it says, the client is registered as `none` and the answer says
  `none` (Decision 19).
- Other members are ignored.

`201`:

```json
{
  "client_id": "k3f9x0q2m7c8v1b6n4z5w8e2",
  "client_id_issued_at": 1796515200,
  "client_name": "Test agent",
  "redirect_uris": ["http://127.0.0.1:33418/callback"],
  "application_type": "native",
  "grant_types": ["authorization_code", "refresh_token"],
  "response_types": ["code"],
  "token_endpoint_auth_method": "none"
}
```

- The `client_id` is 24 characters of `a-z0-9`, random, and never starts with `https://`.
- No client secret and no registration access token are issued.

Errors, all `400`:

- `invalid_redirect_uri` for a redirect URI that breaks the rule.
- `invalid_client_metadata` for anything else: a missing or bad field, a body that is not a JSON object, or a host that
  the operator blocked (see Operator commands).

Either cap on unused clients (see Storage) is `503 {"error":"temporarily_unavailable"}` with `Retry-After: 3600`.

#### Operator commands (the CLI, `AdminArguments`)

The operator CLI grows from eight commands to twelve. `AdminArguments.Usage` and its count change.

- `add-client --name <name> --redirect-uri <uri> [--redirect-uri <uri> ...]` registers a client (method `operator`)
  under the same rules. It prints the `client_id` and writes `agent_client.added`. It works whatever the manifest says,
  so a product with self-registration off can still admit chosen agents.
- `list-clients [--blocked]` prints, newest first: client id, method, name, verified host, redirect hosts, registered,
  last used, active grants, blocked.
- `block-client --client <client id>` blocks one client. `block-client --host <host>` blocks a host. A host block
  covers every metadata-document client on that host and every client with a redirect URI on that host. It also covers
  future registrations from that host. `localhost`, `127.0.0.1` and `[::1]` cannot be blocked as hosts (Decision 18).
  Blocking revokes every grant of each blocked client, its authorizations and tokens (see Revocation). It writes one
  `agent_client.blocked`, plus `agent.grant_revoked` for each grant.
- `unblock-client --client <id>` and `unblock-client --host <host>` remove the block and write
  `agent_client.unblocked`. Revoked grants stay revoked.

A blocked client gets `invalid_client` at the authorization endpoint and `invalid_client` at the token endpoint.

### Authorization endpoint: `GET /auth/oauth/authorize`

An OpenIddict authorization endpoint (`SetAuthorizationEndpointUris("auth/oauth/authorize")`) in passthrough mode,
with `AllowAuthorizationCodeFlow()` and `RequireProofKeyForCodeExchange()`. Only `S256` is accepted: `plain` is
removed from the supported methods. The query parameters are:

- `response_type=code`, `client_id`, `redirect_uri` (required here even with one registered URI), `code_challenge`
  and `code_challenge_method=S256`, `state` (optional; passed back unchanged);
- `resource`: exactly one, equal to one configured resource after the normalization of Configuration;
- `scope` (optional; space-separated).

The request is handled in three steps.

**1. Checks before any decision.**

- the switch;
- sizes: the query string at most 8,192 bytes (counted with its leading `?`, so 8,191 after it; A3), `client_id` at most 512 characters, `state` at most 512 characters,
  `scope` at most 512 characters; `redirect_uri` follows the redirect rule (2,000 characters);
- the client: it exists or resolves from its metadata document, and it is not blocked;
- `redirect_uri`: registered for this client, under the matching rule above;
- `response_type`;
- PKCE: present, `S256`, and a `code_challenge` of exactly 43 base64url characters (RFC 7636 §4.2);
- `resource`;
- `scope`: each name is a product permission of the catalog or `offline_access`. The OpenID Connect names `openid`,
  `profile`, `email`, `address` and `phone` are dropped: not granted, not shown and not echoed. Built-ins, `*` and other
  unknown names are `invalid_scope`. Absent, or empty after the drop, means every product permission (Decision 15);
- no `prompt=none`, no `request`, no `request_uri`;
- no parameter given twice.

Every failure redirects the browser to the consent URL with only `?error=<code>`. The codes are `invalid_client`,
`invalid_redirect_uri`, `unsupported_response_type`, `invalid_request` (PKCE, sizes and other malformed requests),
`invalid_target` (the resource), `invalid_scope`, `temporarily_unavailable` (the caps on unused clients) and
`login_required` (for `prompt=none`). Where OpenIddict raises the error itself, its code stands; the tests pin the code
of each case. The browser is never sent to the client's redirect URI before a person decides (Decision 7). The consumer
app shows a fixed text per code, a general text for a code it does not know, and never echoes a parameter.

**How errors reach the consent URL** (Decision 7). OpenIddict 7.7.1 raises most of these errors in its own validation
handlers and, by default, redirects them to the client's redirect URI (RFC 6749 §4.1.2.1). Three handlers make
Decision 7 true:

- `AgentClientResolver`, on `ValidateAuthorizationRequestContext`, is ordered before OpenIddict's parameter check
  (`ValidateClientIdParameter`) and its client lookup (`OpenIddictServerHandlers.ValidateClientId`). It checks the sizes and resolves a metadata-document client, so the client exists when
  OpenIddict looks it up.
- `AgentAuthorizationRequestValidator`, on the same context, is ordered after OpenIddict's built-in validation
  handlers. It checks `resource`, `scope`, `prompt`, `request`, `request_uri` and duplicates, and calls
  `context.Reject(error, description)` on a failure.
- `AgentAuthorizationErrorRedirect`, on `ApplyAuthorizationResponseContext`, is ordered before every built-in handler of
  that event. When the response holds an `error` and the transaction has no `auth:agent_decision` property, it writes
  `302 Location: <consent URL>?error=<code>` to the HTTP response itself and calls `context.HandleRequest()`. So neither
  OpenIddict's redirect to the client nor its error page runs. This covers OpenIddict's own errors and this spec's
  alike, also when OpenIddict has already validated the redirect URI.

The passthrough endpoint sets `auth:agent_decision` on the transaction only when it signs in or forbids after a
person's decision (step 3). Only then does OpenIddict redirect to the client, with `state` and `iss`.
`EnableErrorPassthrough` is not used.

**2. First arrival: hand-off to the consent screen.**

- Auth-Core stores a `PendingAgentRequests` row with every checked parameter.
- It creates a **request handle**: 32 random bytes, base64url. Only the SHA-256 of the handle is stored.
- It creates a **browser binding**: 32 more random bytes, sent as the cookie `auth_ar_<label>`. `<label>` is 8 random
  characters of `a-z0-9`, stored in the row (`CookieLabel`). Only the hash of the binding is stored. The cookie is
  `HttpOnly; Secure` (not `Secure` in `Development`), `SameSite=Lax`, `Path=/auth/oauth`, and lives 10 minutes.
- It answers `302` to `<consent URL>?request=<handle>`.

The request lives 10 minutes and takes one decision (Decision 5). Each request has its own cookie, so two agents
authorized in the same browser at once do not overwrite each other's binding. The approval API and the second arrival
find the request by its handle or ticket, and then read the cookie named by the request's label.

**At most 5 binding cookies per browser.** A page could send a browser to the authorization endpoint again and again
and pile up cookies, until the browser drops older cookies of the host, `auth_rt` among them. So the first-arrival
answer also cleans up the `auth_ar_*` cookies the request carried:

- a cookie is kept only when its label names a request that is undecided and unexpired, or decided with a ticket that
  is unconsumed and unexpired (the second arrival still needs that cookie); every other cookie is deleted;
- of the rest, all but the 4 newest (by the request's `CreatedAt`) are deleted, so with the new one the browser holds
  at most 5;
- a deleted cookie's request is not changed: it simply ends in `403 request_not_yours` if someone uses it later.

Known limit: a sixth authorization started in one browser within 10 minutes cancels the oldest one's binding.

**3. Second arrival: issuing the code.** The approval API sends the browser back here with the same parameters and
`approval=<ticket>`. A request with an `approval` parameter is accepted only when every condition below holds:

- the ticket's hash matches a request with a decision;
- the ticket is unexpired (2 minutes) and unused;
- the `auth_ar_<label>` cookie matches that request's binding;
- every OAuth parameter equals the stored one, character for character.

The ticket is consumed by one conditional update, so a second use finds nothing. Then:

- **Approved.** Inside one transaction:
  - The company lock is taken (`CompanyLock.AcquireAsync`). Under it, the person, the client (not blocked) and the
    membership (`MembershipReader.ReadInCompanyAsync`, same `JoinedAt`) are read again. `CompanyGuard.EnterAsync` is not
    used, because consent checks a set of permissions, not one. A client or membership that is gone, or a
    different `JoinedAt`, is the `access_denied` of a denial. A person whose account is deleted has taken the pending request with
    it (the row cascades), so the second arrival finds no request and answers `invalid_request` to the consent URL (A6).
  - The granted permissions become the approved ones that the person still holds (Decision 10). If none remain, the
    answer is the `access_denied` of a denial.
  - A permanent OpenIddict authorization and an `AgentGrants` row are created. A live grant of the same person, company,
    client and resource is not touched here: it is revoked when the new code is first redeemed (Decision 22).
  - `agent.consent_granted` is written.
  - The handler signs in; OpenIddict issues the code to the registered redirect URI with `code`, `state` and `iss`.
- **Denied.** The handler forbids, and OpenIddict redirects to the registered redirect URI with
  `error=access_denied`, `state` and `iss`.

The `auth_ar_<label>` cookie is deleted in both answers.

A request with `approval` that fails a condition is `invalid_request` to the consent URL, as in step 1. A request with
`approval` never creates a new pending request.

The code lives 5 minutes and is single use. A second redemption revokes the tokens of its authorization (OpenIddict's
rule).

### The approval API (D56, D58, D59)

The consumer app calls it from the consent screen. Each call needs:

- the person's access token (`Authorization: Bearer`; audience `Auth:Tokens:Audience`, so an agent token is `401`);
- the request's `auth_ar_<label>` cookie, which the browser sends to `/auth/oauth/...` of the same origin.

There is no CORS. The handle in the path is never logged by Auth-Core's code.

Errors common to the three calls:

- `404 not_found`: the handle is unknown, expired, or already decided.
- `403 request_not_yours`: the cookie is missing or does not match. Also when the request is bound to another account.
  The request binds to the account of the first successful `GET`.
- `401`: the token is missing or invalid, as the company API answers.

#### `GET /auth/oauth/requests/{handle}`

`200`:

```json
{
  "client": {
    "id": "k3f9x0q2m7c8v1b6n4z5w8e2",
    "name": "Test agent",
    "method": "dynamic",
    "verified_host": null,
    "redirect_host": "127.0.0.1",
    "local": true
  },
  "resource": "http://localhost:8088/mcp",
  "requested_permissions": ["notes:read"],
  "companies": [
    {"org_id": "…", "name": "Acme", "kind": "organization", "current": true, "holds": ["notes:read"]},
    {"org_id": "…", "name": "Personal", "kind": "personal", "current": false, "holds": ["notes:read"]}
  ],
  "expires_at": "2026-12-06T10:10:00Z"
}
```

- `method` is `metadata_document`, `dynamic` or `operator`.
- `verified_host` is the host of a metadata-document client id. It is `null` for the other two methods, because
  nothing about them was verified.
- `redirect_host` is the host of the redirect URI in this request. `local` is `true` when that host is a loopback host,
  so the screen can warn that any program on this computer can receive the answer (MCP 2026-07-28 asks for the warning).
- `companies` lists every membership of the person, personal space included (Decision 14). `current` marks the token's
  company. `holds` is the requested permissions the person holds there today, read from the database (`MembershipReader`).

#### `POST /auth/oauth/requests/{handle}/approve` — `{"org_id": "<id>", "permissions": ["notes:read"]}`

The checks run in this order:

1. The confirmation window of this device's session is open (spec 0012, as key creation in spec 0021, Decision 16;
   Decision 9 here). Otherwise `401 session_required` or `403 confirmation_required`.
2. `org_id` is a membership of the person. Otherwise `403 no_membership`.
3. `permissions` is a non-empty array of distinct names, each among `requested_permissions`. Otherwise
   `400 invalid_permissions`.
4. Under the company lock (`CompanyLock.AcquireAsync`, then `MembershipReader.ReadInCompanyAsync`; not
   `CompanyGuard.EnterAsync`, which checks one permission), the membership is still there and each permission is held
   by the person in that company now. A membership gone under the lock is `403 no_membership`. A permission not held is
   `400 permission_not_held` (safety rule 1, as in spec 0021, Decision 2).

The request records the decision, the company, the permissions and a ticket (32 random bytes, hashed, 2 minutes).
`200 {"redirect_to": "<issuer>/oauth/authorize?<the stored parameters>&approval=<ticket>"}`. The consumer app loads it
in the same browser (`location.assign`).

#### `POST /auth/oauth/requests/{handle}/deny`

No body. It needs no confirmation window. It records the denial, writes `agent.consent_denied` and answers
`200 {"redirect_to": "<issuer>/oauth/authorize?...&approval=<ticket>"}`, which ends at the client with
`error=access_denied`.

### Token endpoint: `POST /auth/oauth/token` (form-encoded)

`SetTokenEndpointUris` gains `auth/oauth/token`, listed first so that OpenIddict names it in the metadata. The existing
JSON paths stay in the list unchanged.

**How the two kinds of token endpoint coexist.** Today form extraction is removed (`JsonLoginRequestHandler` reads JSON
per path, `UnhandledTokenRequestGuard` answers `400` for a path nobody claims). With the feature off, `McpTokenSwitch`
skips the path first (see General rules). With it on, a new `OAuthFormRequestHandler`, on `ExtractTokenRequestContext`
and ordered before `JsonLoginRequestHandler`, claims `/auth/oauth/token` only:

- It needs `Content-Type: application/x-www-form-urlencoded` and a body of at most 8 KiB. Otherwise `400 invalid_request`.
- It refuses a parameter given twice (`invalid_request`).
- It reads no cookie and no `Authorization` header.
- It accepts `grant_type` `authorization_code` or `refresh_token` only (`unsupported_grant_type` otherwise; `password`
  is refused here).
- It needs `client_id` (`invalid_client` without it, for an unknown client, and for a blocked one).

The response handlers that shape the JSON endpoints skip this path: `LoginResponseShaper`, `SessionResponseHandler` (no
cookie, no compact answer) and `JsonLoginRequestHandler`. `RefreshTokenIssuanceHandler`, `AccessTokenClaimFilter` and
`RefreshReuseAuditHandler` apply. The JSON paths still refuse a form body as they do today. The JSON paths never accept
`authorization_code`.

**`grant_type=authorization_code`** needs:

- `code` and `code_verifier`;
- `redirect_uri`, equal to the authorization request's;
- `client_id`, equal to the code's presenter;
- `resource`, optional, but if present equal to the code's.

The first redemption of a code sets the grant's `FirstUsedAt`. Before that, in the same transaction, every other
`AgentGrants` row of the same person, company, client and resource that has `RevokedAt` null and `FirstUsedAt` set is
revoked with reason `replaced` (Decision 22). This is every row the partial unique index covers, live or not: a grant
whose authorization OpenIddict already revoked (a password change, refresh reuse) or that is past `RefreshExpiresAt`,
and that `AgentGrantPruner` has not reached yet, is revoked here too, so setting `FirstUsedAt` never violates the
index. Its authorization is revoked if it is still `valid`. Before the replacement, the transaction locks the
client's `AgentClients` row `FOR UPDATE`, so two first redemptions for one client run one after the other and the
second replaces the first. The same transaction sets the client's `RegisteredFrom` to null, so the client leaves the
caps (see Storage). A person whose new authorization never completes keeps the agent's working grant.

**`grant_type=refresh_token`** needs `refresh_token` and `client_id` (equal to the presenter). `resource` is optional,
and if present equal to the grant's. `scope` is optional, and if present it can only narrow the grant (RFC 6749 §6).
A refresh principal without a `grant_id` claim is `invalid_grant` before any other check.

**Where it runs** (one transaction). `AgentTokenEndpoint` is a passthrough endpoint at `/auth/oauth/token`, as
`RefreshEndpoint` is for the JSON refresh. It handles both grant types and returns `AgentSignInResult`, built like
`AtomicSignInResult` (spec 0008, spec 0012 Amendment A8). One transaction on the request's `AuthDbContext` holds:

- the grant check's reads and locks, in this order: the membership and the account (key share, spec 0015 → Lock
  order), then the client's `AgentClients` row (`FOR UPDATE` at a first redemption, `FOR SHARE` at a refresh, so
  refreshes of one client do not wait on each other but do wait on `block-client`), then the grant rows;
- the grant's writes: `FirstUsedAt`, the replacement above, `RefreshExpiresAt`, the grant's `LastUsedAt`, and any
  revocation;
- OpenIddict's own saves: the redemption of the code or refresh token and the new token entries.

The answer's body is held until the transaction commits. On any failure nothing is committed: the code or refresh
token stays unredeemed, a replaced grant stays as it was, no new grant becomes live, and the answer is `500` or the
grant check's `invalid_grant`. A retry with the same code then works as a first try. A grant whose code is never
redeemed is removed by `AgentGrantPruner` one day after consent.

Each issuance runs the **grant check** (Decision 10):

1. The `AgentGrants` row of the token's `grant_id` exists and belongs to the token's authorization. For a code it has
   `RevokedAt` null, `FirstUsedAt` null and an authorization with the status `valid`. For a refresh token it is live
   (see Connected agents).
2. The client exists and is not blocked.
3. The resource is still configured.
4. The person exists, and the security stamp equals the one recorded at consent.
5. The membership in the grant's company exists with the same `JoinedAt` (to the microsecond, as `RefreshEndpoint`
   compares it).
6. The token's permissions are the grant's permissions ∩ what the person holds there now ∩ the catalog's product
   permissions. A promotion never widens a grant. A demotion narrows the next token. An empty set still issues a token
   with `permissions: []`, because the person may get the permission back.

Any failure is `400 invalid_grant`, except a blocked client, which is `invalid_client` (`401`, A2), and the grant is revoked when
the cause is final (blocked client, membership gone, person gone, past `ExpiresAt`). A refresh token that belongs to a person's
session has no `grant_id`, so it is `invalid_grant` here. An agent's refresh token sent as `auth_rt` to `/auth/refresh` or
`/auth/switch` gets exactly the answer of an unknown cookie there (see The agent principal).

`200`, with `Cache-Control: no-store` and no `Set-Cookie`:

```json
{"access_token":"<jwt>","token_type":"Bearer","expires_in":600,"refresh_token":"<opaque>","scope":"notes:read"}
```

Refresh tokens are reference tokens and rotate on every use, as today. Reuse of a redeemed one outside the 15-second
leeway of `SessionPolicy` revokes the grant's authorization and writes `refresh.reuse_detected`. For a principal with a
`grant_id`, `RefreshReuseAuditHandler` takes the company from the `AgentGrants` row, not from `SessionCompany` or the
sign-in space, and adds `grant_id` and `client_id` to the details.

An agent's refresh token slides 14 days: each issuance sets the grant's `RefreshExpiresAt` to now plus 14 days. The
grant itself ends 90 days after consent (`ExpiresAt`; Decision 11); after that the agent must ask the person again.
The grant's `LastUsedAt` is written at each issuance, inside the transaction. The client's `LastUsedAt` is not written
inside it: after the commit, one conditional update sets it to now where it is null or older than one minute. So one
client row is written at most once a minute however many people use the client, and never under the long lock. The
first arrival at the authorization endpoint writes it by the same rule. A failure of this update is logged and does
not change the answer.

### The agent access token (Decision 13)

A JWT signed like today's (`typ: at+jwt`, RS256, the same keys), 10 minutes (`TokenOptions.AccessTokenLifetime`; Decision
12). Claims:

| Claim | Value |
| --- | --- |
| `iss` | `Auth:Tokens:Issuer` |
| `aud` | the grant's resource, one string |
| `sub` | the person's user id |
| `org_id`, `org_kind` | the grant's company, as in a person's token |
| `roles` | `[]` (an agent has permissions, not roles) |
| `permissions` | the checked set, a JSON array |
| `scope` | the same set, space-separated (RFC 9068) |
| `client_id` | the client's id (RFC 9068) |
| `grant_id` | the `AgentGrants` id |
| `exp`, `iat`, `jti`, `oi_tkn_id` | as today |

There is no `session_*` claim and no `oi_au_id` (stripped by `AccessTokenClaimFilter` as today).

**The agent principal.** One helper, `AgentPrincipal.Create`, builds the principal of the code and of every agent
token. It never starts from `RefreshEndpoint.NextPrincipal` or a sign-in helper of the person flows. The principal:

- holds `sub`, `org_id`, `org_kind`, `roles`, `permissions`, `scope`, `client_id` and `grant_id`, with destinations
  access token and refresh token;
- has the client id as its presenter and the grant's resource as its only resource;
- carries the authorization id of the code or refresh token (`SetAuthorizationId`), so every token stays on the
  grant's authorization and OpenIddict makes no ad-hoc authorization (`AtomicSignInResult` opens one only when the id
  is missing);
- holds none of `session_start`, `session_stamp`, `session_org_id` and `session_org_joined`.

**The positive guard at `/auth/refresh` and `/auth/switch`.** `RefreshEndpoint.ReadSessionAsync`, which both use,
refuses a principal that has a `grant_id` claim or any presenter, before every other check. The answer is that of an
unknown cookie. This does not rest on the missing `session_*` claims: a principal that carries `grant_id` and all four
session claims is still refused. A person's principal has no presenter, because the person flows use anonymous clients.

**Telling an agent token from a person's token.** A person's token never carries `client_id` (the person's flows use
anonymous clients), and its `aud` is `Auth:Tokens:Audience`, which no resource may equal. A backend checks the audience
first. An MCP server accepts only its own resource; a product API accepts only its own audience. When a backend needs
to know the caller is an agent, it checks `client_id` too. Auth-Core's own API validates `AddAudiences(tokens.Audience)`
today, so it answers `401` to every agent token, the approval API and the agents lists among them. That validation
does not change.

The person's access token keeps the claims of `ContractClaims` (`AccessTokens.cs`), unchanged.

### Connected agents

A grant is **live** while all of these hold:

- its code was redeemed (`FirstUsedAt` is set);
- `RevokedAt` is null;
- `ExpiresAt` is in the future (90 days after consent);
- `RefreshExpiresAt` is in the future (the refresh token's 14-day slide; a grant idle for longer cannot refresh);
- its OpenIddict authorization has the status `valid`.

The last condition covers revocations made inside OpenIddict, which do not write `RevokedAt`: a password change or
reset (`RevokeBySubjectAsync`), refresh-token reuse and a second redemption of a code. Lists, `DELETE` and the grant
check see live grants only. `AgentGrantPruner` later records the end of a grant that is no longer live (see Storage).
A grant whose code was never redeemed is never listed and is removed one day after consent.

Each item of a list:

```json
{
  "id": "0193b2c4-…",
  "client": {"id": "…", "name": "Test agent", "method": "dynamic", "verified_host": null},
  "org_id": "…", "org_name": "Acme",
  "resource": "http://localhost:8088/mcp",
  "permissions": ["notes:read"],
  "created_at": "…", "last_used_at": "…", "expires_at": "…"
}
```

`permissions` is the granted set filtered by the catalog. Lists are newest first and hold live grants only.

- **`GET /auth/account/agents`**: the person's own grants in every company, personal space included. `200
  {"agents":[...]}`. Any valid person token.
- **`DELETE /auth/account/agents/{id}`**: revokes the person's own grant. `204`; `404 not_found` for an id that is not
  a live grant of this person. No confirmation window, because taking access away grants nothing.
- **`GET /auth/org/agents`**: the live grants in the token's company, each with
  `"member": {"user_id": "…", "email": "…"}`. Guarded like the members list: `CompanyAccess.AuthorizeAsync` with
  `members:manage` (Decision 16). A personal space gets `403 forbidden`.
- **`DELETE /auth/org/agents/{id}`**: revokes a grant in the token's company. Same guard. `204`; `404 not_found`
  outside the company.

### Revocation

Revoking a grant does three things in one transaction:

- it sets `RevokedAt` and the reason;
- it revokes its OpenIddict authorization and every token of it;
- it writes `agent.grant_revoked`.

From then on the grant's refresh token is `invalid_grant`. An access token already issued is a self-contained JWT. It
works at a backend that validates it locally until its `exp`, 10 minutes at most (residual risk 90).

What ends grants, and the recorded reason:

| Cause | Grants ended | `reason` |
| --- | --- | --- |
| `DELETE /auth/account/agents/{id}` | that one | `person` |
| `DELETE /auth/org/agents/{id}` | that one | `admin` |
| `block-client` | all of the client's | `client_blocked` |
| The first redemption of a new consent's code for the same person, company, client, resource | the older one | `replaced` |
| A member removed (`MemberService`), a company deleted (`CompanyDeletionService`) | that member's, or all, in that company, in the removal's transaction | `membership_ended` |
| Found at a refresh: membership gone, person gone, past `ExpiresAt` | that one | `membership_ended`, `expired` |
| Found by `AgentGrantPruner`: past `ExpiresAt`, or past `RefreshExpiresAt` | that one | `expired`, `idle` |
| Password change or reset (`AccountSessions`, `SessionRenewal`), refresh reuse, a second code redemption | all of the person's, or the authorization's, inside OpenIddict as today; the grant stops being live at once | `ended`, set later by `AgentGrantPruner` without an audit row; the password row or `refresh.reuse_detected` is the record (Decision 17). A second code redemption is the exception: it revokes at once through `AgentGrantRevoker` with `ended` and writes `agent.grant_revoked` (A1) |
| Account deletion (`AccountDeletion`) | all, rows deleted with the authorizations | none; `account.deleted` is the record |

Signing out (`/auth/logout`) and ending a device session do not end agent grants, but they deny the person's unused approved tickets (A7). A role change ends nothing; the next
refresh narrows the permissions. Turning the feature off leaves the grants in place. Refresh is impossible while the
switch is off, and the grants work again when it is turned back on. `TokenPruner` keeps valid permanent authorizations
and prunes revoked ones after 14 days, and the `AgentGrants` row goes with them (cascade).

### Storage (one migration, `AddAgentAuthorization`)

- **`OpenIddictApplications.ClientId`** is widened from `character varying(100)` to `character varying(512)`, through
  the model configuration of the OpenIddict application entity, so the snapshot and the migration agree. The unique
  index stays.
- **`AgentClients`**
  - Key: `ApplicationId`, cascade from the OpenIddict application.
  - `ClientId` (`character varying(512)`), unique, a copy for lookups.
  - `Method`: `metadata_document`, `dynamic` or `operator`, under a check constraint.
  - `Name`.
  - `ClientUri`, nullable.
  - `RegisteredFrom`, nullable: the /32 (IPv4) or /64 (IPv6) prefix of the address that registered or first named the
    client, for the per-address cap. It is set to null when a grant of the client is first redeemed (its
    `FirstUsedAt` set), not when the grant is created, and is null for `operator` clients.
  - `RegisteredAt`, `MetadataExpiresAt` (nullable), `LastUsedAt` (nullable), `BlockedAt` (nullable).
- **`AgentClientHostBlocks`**: `Host` (key, lowercase), `BlockedAt`.
- **`AgentGrants`**
  - Key: `Id` (GUID).
  - `AuthorizationId`, unique, cascade from the OpenIddict authorization, like `SessionStates`.
  - `UserId`.
  - `CompanyId`, cascade from the company.
  - `MembershipJoinedAt`.
  - `ApplicationId`, restrict.
  - `Resource`.
  - `Permissions` (`text[]`, like `ApiKey.Permissions`).
  - `SecurityStamp`.
  - `CreatedAt`, `ExpiresAt`, `RefreshExpiresAt`, `FirstUsedAt` (nullable), `LastUsedAt` (nullable), `RevokedAt`
    (nullable), `RevokedReason` (nullable; check constraint: `person`, `admin`, `client_blocked`, `replaced`,
    `membership_ended`, `expired`, `idle`, `ended`).
  - A partial unique index on (`UserId`, `CompanyId`, `ApplicationId`, `Resource`) where `RevokedAt` is null and
    `FirstUsedAt` is not null. A new grant whose code is not yet redeemed can exist beside the live one.
- **`PendingAgentRequests`**
  - Key: `Id`.
  - `HandleHash` (unique), `BindingHash`, `CookieLabel`.
  - `ApplicationId`, cascade.
  - `Parameters` (`jsonb`, the checked OAuth parameters), `Resource`, `RequestedPermissions`.
  - `UserId` (bound at the first `GET`), `Decision` (null, `approved` or `denied`), `CompanyId`,
    `ApprovedPermissions`.
  - `TicketHash` (unique, nullable), `TicketExpiresAt`, `ConsumedAt`.
  - `CreatedAt`, `ExpiresAt`.
  - Rows are deleted one hour after `ExpiresAt` by `AgentGrantPruner`.

`AgentGrantPruner` (a hosted service beside `TokenPruner`) runs every 10 minutes and does four things:

- It deletes expired pending requests.
- It removes grants whose code was never redeemed one day after consent.
- It ends grants that are no longer live but have no `RevokedAt`. Past `ExpiresAt` it records `expired`, and past
  `RefreshExpiresAt` it records `idle`. For both it revokes the authorization and writes `agent.grant_revoked` with no
  actor. A grant whose authorization is no longer `valid` gets `ended`, with no audit row, because the cause is
  audited where it happened.
- It deletes `dynamic` and `metadata_document` clients that never had a redeemed grant, 1 hour after the latest of
  three times: registration, the last fetch of the document, and the last authorization request that named the
  client (`LastUsedAt`, which the first arrival writes). An agent that keeps trying to connect keeps its client.
- It never deletes a client that has a grant row which is live, not yet redeemed, or revoked less than 14 days ago
  (the refresh token's lifetime). A client whose grants all ended longer ago, and whose `LastUsedAt` is older than
  90 days, is deleted.
- Blocked clients and `operator` clients are never deleted.

A deleted client's id is unknown afterwards. An agent that saved it gets `invalid_client` at the authorization
endpoint, which reaches the consumer app's page, not the agent (Decision 7). The page's text for `invalid_client` asks
the person to restart the agent, or to remove its saved registration, so that it registers again. A metadata-document
client is not affected: it is fetched again under the same id. The guide (`docs/integration/mcp.md`) says this for
agent authors, and residual risk 92 records it.

**Caps** (Decision 18). A client counts against two caps until a grant of it is first redeemed (`FirstUsedAt` set),
that is while its `RegisteredFrom` is not null. A client whose grant is approved but whose code is never redeemed
still counts. `operator` clients never count:

- At most 20 per address prefix (`RegisteredFrom`, the caller's /32 or /64 from `UseClientAddress`). Beyond it, a
  registration from that prefix is `503` and a new metadata-document client named from it is
  `temporarily_unavailable`, while other addresses still register.
- At most 1,000 in all, with the same answers.

The pruner frees a slot within an hour, or within a day when the client holds a grant whose code was never redeemed
(that grant is removed one day after consent). `Retry-After: 3600` is the usual wait.

Hashes are SHA-256 of 256-bit random values, as `ApiKey.SecretHash` is, and are compared in constant time.

### Audit events

Six kinds join `AuditKinds` and its `All` list (37 to 43):

| Kind | Actor | Details |
| --- | --- | --- |
| `agent_client.added` | none (operator) | `client_id`, `name` |
| `agent_client.blocked` | none (operator) | `client_id` or `host`, `grants_revoked` |
| `agent_client.unblocked` | none (operator) | `client_id` or `host` |
| `agent.consent_granted` | the person | `grant_id`, `client_id`, `client_name`, `method`, `resource`, `permissions`; with `OrgId`, `OrgName` |
| `agent.consent_denied` | the person | `client_id`, `client_name`, `resource` |
| `agent.grant_revoked` | the person, the admin, or none | `grant_id`, `client_id`, `reason`; with `OrgId`, `OrgName` |

A registration writes no audit row (Decision 18): it is anonymous and would let anyone fill the audit log. The
`AgentClients` row and the information log line are the record. No row ever holds a handle, a ticket, a code, a token
or the binding cookie.

### Rate limits

- A new policy guards `POST /auth/oauth/register`: 10 per minute per IP. It needs four changes in
  `src/Auth.Server/RateLimiting/RatePolicy.cs`:
  - the enum value `RatePolicy.Register = 5`, after `General`, because `RateLimitSettings` indexes its permits by the
    enum's value;
  - `"register"` in `RatePolicies.NameOf`;
  - `10` in `RatePolicies.DefaultPermitPerMinute`;
  - the path in `RatePolicies.Classify`.
- `RateLimitSettings.Load` already loops over every enum value, reads `Auth:RateLimit:Register:PermitPerMinute` through
  `PermitKey` and falls back to the default. So the permits list needs no change, and an `appsettings.json` key is
  optional.
- `GET /auth/oauth/authorize` is under `Login` (30): it writes a row and may fetch a document.
- `POST /auth/oauth/token` is under `Refresh` (60).
- The approval API, the agents lists and the three metadata paths are under `General` (300).
- `Classify` returns `null` outside `/auth` today. It gains a parameter `mcpOn`, beside `apiKeysOn`. With it, the two
  metadata paths outside `/auth` are `General`, and the token and register paths get their policies. Without it, every
  path of this spec is classified as the unmapped path it then is.
- A `429` answers in the shape of the endpoint (OAuth shape on the OAuth endpoints), with `Retry-After`, and writes
  `rate_limit.hit` as today.

### OpenAPI

With the feature on, the document lists:

- `GET /auth/oauth/requests/{handle}`, `POST .../approve`, `POST .../deny`;
- `GET` and `DELETE` on `/auth/account/agents` and `/auth/org/agents`;
- `POST /auth/oauth/register`.

Each lists its answers above. The authorization, token and metadata endpoints are protocol endpoints. They are
described by the metadata document and the guide, not by OpenAPI, as the JSON token endpoints are described today.
With the feature off, the document equals 0.6.0's.

### Python package (`clients/python`, `python-v0.3.0`; Decision 25)

- `Principal.kind` gains `"agent"`, with the new fields `client_id` and `grant_id` (`None` for the other kinds). A
  verified token with a `client_id` claim is an agent.
- `current_user` keeps returning persons only. An agent token is `401 invalid_token` there.
- A new dependency, `current_agent`, returns agents only.
- `current_caller` and `require_permission` gain `allow_agents=False`.
- `verify_token` already requires a string `aud`, lists for `roles` and `permissions`, and `org_kind`. An agent token
  passes those checks unchanged.
- A helper, `protected_resource_metadata(resource, issuer, scopes)`, returns the RFC 9728 document. A second helper,
  `bearer_challenge(resource_metadata_url, scope)`, returns the `WWW-Authenticate` value.

### The MCP endpoint of the sample backend (`samples/notes-api`; Decision 21)

The notes backend mounts a Streamable HTTP MCP endpoint at `/mcp`, beside `/api`, in the same process.

- **Protocol revision.** The endpoint implements MCP 2026-07-28, which is stateless: no `initialize`, a
  `server/discover` call, `_meta` on each request, and the `Mcp-Method` and `Mcp-Name` headers. It serves
  `server/discover`, `tools/list` and `tools/call`. If the pinned MCP Python SDK also serves 2025-11-25 (`initialize`
  and a session), the backend's tests cover both revisions; if it does not, only 2026-07-28 is served and tested.
- **`Origin` check** (DNS rebinding, required by the Streamable HTTP transport). A request with an `Origin` header that
  is not in `MCP_ALLOWED_ORIGINS` is `403`, before the token is read. The sample's value is its own origin
  (`http://localhost:8088`) and the MCP Inspector's development origin. A request without `Origin` (a desktop or CLI
  agent) passes on to the token check.
- **CORS.** `/mcp` and its protected resource metadata answer CORS only for an origin in `MCP_ALLOWED_ORIGINS`, never
  with credentials, and expose `WWW-Authenticate`, so a browser client can read the challenge.

- **Audience.** A second `AuthCore(issuer, audience=AUTH_MCP_RESOURCE)` validates its tokens. `AUTH_MCP_RESOURCE` is
  `http://localhost:8088/mcp` in `samples/notes-api/compose.yml`.
- **Discovery.** `GET /.well-known/oauth-protected-resource/mcp` answers
  `{"resource":"http://localhost:8088/mcp","authorization_servers":["http://localhost:8088/auth"],"scopes_supported":["notes:read","notes:write"],"bearer_methods_supported":["header"]}`.
  There is no `offline_access` in it.
- **The challenge.** A request with no token is `401` with
  `WWW-Authenticate: Bearer resource_metadata="…/.well-known/oauth-protected-resource/mcp", scope="notes:read"`. A request that
  carried a token this audience refuses (invalid, expired, revoked, wrong audience, a person's token) is `401` with
  `WWW-Authenticate: Bearer error="invalid_token", scope="notes:read", resource_metadata="…"` (A5).
- **Tools.** `list_notes` needs `notes:read`. `create_note` needs `notes:write`. A call without the permission is `403`
  with `WWW-Authenticate: Bearer error="insufficient_scope", scope="notes:write", resource_metadata="…"`.
- **No passthrough.** The tools use the backend's own data layer and the caller's `sub` and `org_id`. They never send
  the agent's token anywhere.

The person API at `/api` keeps `AUTH_AUDIENCE=notes-api` and refuses agent tokens.

### The consent screen and agents screen of the sample frontend (`samples/notes-web`)

- **The route `/connect-agent`** has no `authGuard`. It is the development value of
  `Auth:App:FrontendUrls:AgentConsent`.
  - With `?error=<code>`, it shows a fixed text per code and nothing else, with or without a signed-in person, so
    nobody signs in only to read an error.
  - With `?request=<handle>` and no signed-in person, it sends the browser to the sign-in page with the full address in
    `returnUrl`, as `authGuard` does.
  - With `?request=<handle>` and a signed-in person, it calls `GET /auth/oauth/requests/{handle}` and shows:
    - the client's name, and "unverified" unless `verified_host` is set;
    - the verified host, or the redirect host;
    - for a `local` client, the warning "Approve only if you just started this from a program on this computer";
    - the MCP server's address (`resource`);
    - a company picker (radio buttons, the current company first);
    - the permissions as checkboxes: the held ones checked, the others disabled with "You don't have this permission
      here".
  - **Approve** calls approve. On `403 confirmation_required` it opens `ConfirmDialog` ("Confirm it's you", spec 0012)
    and then sends again. Then it loads `redirect_to`, after checking that it starts with `<issuer>/oauth/authorize?`.
  - **Deny** calls deny and loads `redirect_to`.
  - `404 not_found` and `403 request_not_yours` show "This request has expired or was started elsewhere. Start again
    from the agent."
- **The route `/agents`** ("Connected agents"), guarded.
  - "Your agents" lists `GET /auth/account/agents`, with "Disconnect" behind a `ConfirmDialog`.
  - For a member holding `members:manage`, "Agents in this company" lists `GET /auth/org/agents`, with the member's
    address and "Disconnect".
  - The menu shows the link only when `GET /auth/account/agents` answers `200`. `GET /auth/options` does not change.
- The texts live in `texts.ts`. The Caddy CSP already has `frame-ancestors 'none'`, so the consent screen cannot be
  framed. `samples/notes-api/auth.yaml` gains `mcp: {enabled: true}`.

### End-to-end script

`scripts/e2e-mcp.sh` runs headless with `curl` against the notes stack. Each step checks the status and the decisive
field:

- the `401` challenge, the protected resource metadata, and the server metadata at its three addresses (`issuer`
  equal);
- a dynamic registration;
- authorize, then the consent `GET` with the admin's token;
- approve, which hits `403 confirmation_required` after the window, then confirms with `/auth/account/confirm` and
  approves again;
- follow `redirect_to`, then exchange the code;
- an MCP `server/discover` and a `tools/call` of `list_notes`, with the `Mcp-Method` header;
- a request to `/mcp` with `Origin: http://evil.example`, refused with `403`;
- the agent token refused at `/api/notes` (wrong audience), and the person's token refused at `/mcp`;
- an authorization without PKCE, which ends at the consent URL with `error=invalid_request`;
- an unregistered redirect URI, which ends at the consent URL with `error=invalid_redirect_uri`;
- a refresh, then revoke, then a refresh refused with `invalid_grant`;
- a second consent for the same company and client: the first grant still refreshes until the new code is redeemed,
  and is revoked with `replaced` after.

`samples/notes-web/e2e/16-agents.spec.ts` drives the same flow in a browser: consent, the code at a loopback page that
the test intercepts, the agents screen, disconnect.

### Documents

- `docs/integration/mcp.md`, "Protect an MCP server with Auth-Core" (issue #4). It covers the flow, the resource
  configuration, the protected resource metadata, the challenge, audience validation, the agent caller, the "no token
  passthrough" rule, connecting the MCP Inspector, the proxy routes, and that a dynamic client id can be pruned, so an
  agent must register again when the person reports `invalid_client`.
- `docs/integration/angular.md`, a section "Agent consent screen (spec 0023)". It covers the route, the approval API,
  the cookie, the confirmation window, what the screen must show, and the error texts.
- `docs/integration/python-fastapi.md`, a section "Agent callers": `current_agent`, `allow_agents`, the two helpers.
- `docs/operations/mcp.md`: turning the feature on, the configuration keys and health, the proxy routes, the four CLI
  commands, blocking, and what revocation bounds.
- `docs/security/threat-model.md`: the rows and residual risks below.
- A new `docs/adr/0006-agent-consent-in-the-consumer-app.md` records D56 and Decisions 5 to 7.
- `CHANGELOG.md` (Unreleased): what changes for whom, and the new Python package version.
- At release, the six site summary files carry 0.7.0 (the repository's release condition).
- `scripts/check-docs.py` passes.

## Acceptance criteria (Done when)

The switch and existing contracts

1. With `mcp` absent or `enabled: false`, every new path gets exactly the answer of the unmapped path named under
   General rules, `POST /auth/oauth/token`, `GET /auth/oauth/authorize` and the three metadata paths among them (the
   token path never gets `UnhandledTokenRequestGuard`'s `400`). This holds for `GET`, `POST`, `DELETE` and `OPTIONS`,
   with and without a token. The OpenAPI document equals 0.6.0's. No `auth_ar_` cookie is ever set. Every test of 0.6.0
   stays and passes unchanged. Guard: integration (`McpFeatureOffTests`).
2. With the feature on, the login, refresh, switch, logout, sign-up and provider suites pass unchanged. The pinned
   answers of `POST /auth/login` and `POST /auth/refresh` (body, `auth_rt` cookie attributes) are byte-identical to the
   feature-off answers. A person's access token holds exactly `ContractClaims`. A form body sent to `/auth/login` is
   refused as in 0.6.0. `grant_type=authorization_code` in a JSON body to a JSON path is refused. Guard: integration
   (`McpExistingFlowsTests`, plus the existing suites run once with a manifest that turns the feature on).
3. A manifest with a bad `mcp` block (an unknown key, a non-boolean, dynamic on with self-registration off) is invalid:
   the last valid manifest stays and health is `Degraded`. A valid block round-trips. A manifest without the block
   stores exactly as in 0.6.0. Guard: `ManifestParserTests`, integration (`McpManifestTests`).
4. With the feature on and a missing consent URL, a missing resource, an `http` resource outside `Development`, a
   resource equal to the audience or the issuer, or a consent URL on another origin, the feature does not exist (the
   answers of criterion 1). Health says `Degraded` with the entry `mcp` naming the key, and one start warning names it.
   Guard: integration (`McpConfigTests`).

Metadata and CORS

5. The three metadata paths answer the same document, and it holds exactly the pinned fields: none of
   `id_token_signing_alg_values_supported`, `subject_types_supported`, `claims_supported`, `claims_parameter_supported`
   and `request_parameter_supported`. `issuer` equals `Auth:Tokens:Issuer`. Every endpoint address is built from the
   issuer, also with `Host: evil.example`, `X-Forwarded-Host: evil.example` and `X-Forwarded-Proto: https`.
   `code_challenge_methods_supported` is exactly `["S256"]`. `grant_types_supported` holds no `password`.
   `registration_endpoint` follows `dynamic_registration`. `client_id_metadata_document_supported` follows
   `self_registration`. `scopes_supported` holds no built-in, no `*` and no `keys:manage`. Guard: integration
   (`McpDiscoveryTests`).
6. The three metadata paths, `POST /auth/oauth/register` and `POST /auth/oauth/token` answer
   `Access-Control-Allow-Origin: *` with `Access-Control-Expose-Headers: WWW-Authenticate, Retry-After`, and never
   `Access-Control-Allow-Credentials`. An `OPTIONS` preflight to each of the five paths answers `204` with the headers,
   also `OPTIONS /auth/oauth/token`, which never reaches OpenIddict. A `429` on these paths carries the headers. The
   authorization endpoint, the approval API, `/auth/login` and `/auth/refresh` carry no CORS header for a foreign
   `Origin`. The token endpoint ignores an `auth_rt` cookie and an `Authorization` header. Guard: integration
   (`McpCorsTests`).

Registration

7. Dynamic registration answers `201` with the shape above for a valid body. `token_endpoint_auth_method` is `none`
   whatever was asked. It refuses each broken rule with its code: a `javascript:`, `myapp:` or `http://example.com`
   redirect URI, a fragment, six URIs, a `web` client with a loopback URI, a 101-character or bidi-control name, a
   missing `application_type`, a body over 8 KiB, a blocked host. A loopback redirect URI registered as
   `http://127.0.0.1/callback` matches a request from port 33418 and from port 50123; `http://localhost/callback` does
   not match a request to `127.0.0.1`; an `https` redirect URI with an added port does not match. Guard: integration
   (`ClientRegistrationTests`, `RedirectUriMatchingTests`).
8. A metadata-document client is resolved through a fake `HttpMessageHandler`. A matching document creates the client.
   A document whose `client_id` differs by one character, a redirect, a body over 5 KiB, a non-JSON media type, a
   timeout or a `500` is each refused with `invalid_client`, with no client created. A failed URL is not fetched again
   within 5 minutes. The cache follows `max-age` within its bounds, and an expired copy whose new fetch fails is
   refused, not used. An answer with `Content-Encoding: gzip` is refused. Two parallel requests for one URL cause one
   fetch, and a ninth parallel fetch waits for a slot, but at most for its 5 seconds: then it is refused with no
   client created and is not remembered as a failed URL. Client ids of 100, 101 and 512 characters are stored in
   `OpenIddictApplications` and work end to end; 513 characters is refused. The URL rules refuse a query, a `.` or `..`
   segment (also `%2e%2e`), a port other than 443, user info, an IP literal, an empty path and the path `/`. Guard:
   integration (`ClientMetadataDocumentTests`).
9. The address guard refuses one address of each refused block at connect time: `0.1.2.3`, `10.0.0.1`,
   `100.64.0.1`, `127.0.0.1`, `169.254.169.254`, `172.16.0.1`, `192.0.0.1`, `192.0.2.1`, `192.88.99.1`, `192.168.0.1`,
   `198.18.0.1`, `198.51.100.1`, `203.0.113.1`, `224.0.0.1`, `240.0.0.1`, `255.255.255.255`, `::`, `::1`,
   `::ffff:127.0.0.1`, `::ffff:10.0.0.1`, `64:ff9b::a00:1`, `64:ff9b:1::1`, `2001::1` (Teredo), `2001:db8::1`,
   `2002:a00:1::1`, `3fff::1`, `fc00::1`, `fe80::1`, `fec0::1` and `ff02::1`. It allows `8.8.8.8`, `::ffff:8.8.8.8`
   and `2606:4700::1111`. It checks the address it connects to, so a host whose first resolution returned a public
   address and the second a private one is refused. Guard: unit (`MetadataAddressGuardTests`).
10. With `self_registration: false`, registration and an unknown `https://` client id are refused, and no fetch happens.
    A client added with `add-client` works. Guard: integration (`ClientRegistrationSwitchTests`).
11. The caps: from one address, the twenty-first registration without a redeemed grant is `503` with
    `Retry-After: 3600`, while a registration from another address is `201`; a client frees its slot only when a
    grant of it is first redeemed. With 20 clients from one address that are each approved but whose codes are never
    redeemed, the twenty-first registration from that address is still `503`. With 1,000 clients without a redeemed
    grant, a registration from a new address is `503`. The pruner deletes a dynamic client unused for 1 hour, keeps
    one whose last authorization request is less than 1 hour old, keeps a client whose only grant was revoked 13 days
    ago, deletes a client whose grants ended more than 14 days ago and that is unused for 90 days, and never deletes
    an `operator` or blocked one. Guard: integration (`AgentClientCapTests`, `AgentClientPrunerTests`).

Authorization and consent

12. Each pre-decision failure redirects to the consent URL with only `?error=<code>`, and never to the client's
    redirect URI. The failures are: an unknown client, a blocked client, an unregistered or near-match redirect URI,
    `response_type=token`, a missing `code_challenge`, `plain`, a 42-character `code_challenge`, a missing or unknown
    `resource`, `scope=members:manage`, `scope=unknown`, `prompt=none`, a duplicated parameter, a `state` of 513
    characters and a query over 8,192 bytes. One test per class that OpenIddict raises itself (missing PKCE,
    `response_type=token`) and per class this spec raises (bad `scope`, bad `resource`) asserts that `Location` is the
    consent URL and never starts with the client's redirect URI. `scope=openid notes:read` proceeds and asks for
    `notes:read` only. A `resource` of `HTTP://LOCALHOST:8088/mcp` is accepted, and the token's `aud` is
    `http://localhost:8088/mcp`; `http://localhost:8088/mcp/` is `invalid_target`. Guard: integration
    (`AuthorizeEndpointTests`, `AuthorizeErrorRedirectTests`).
13. A valid request answers `302` to `<consent URL>?request=<handle>` and sets `auth_ar_<label>` with the attributes
    above. The stored row holds hashes only: no column equals the handle or the cookie value. Two requests started in
    one browser each get their own cookie, and each is approved and ends with a code. After seven authorizations in a
    row in one browser, the browser holds at most 5 `auth_ar_*` cookies, the cookies of expired or consumed requests
    are deleted, and `auth_rt` is untouched. A request approved in one tab, whose ticket is not yet used, still ends
    with a code after a new authorization starts in another tab of the same browser. Guard: integration (`AuthorizeEndpointTests`, `BindingCookieCapTests`).
14. The approval API answers the shapes above:
    - `404` for an unknown, expired (11 minutes) or decided handle;
    - `403 request_not_yours` without the cookie, with another request's cookie, or for a second account after the
      first `GET`;
    - `401` for an agent token;
    - `401 session_required` and `403 confirmation_required` per spec 0012;
    - `403 no_membership`, also for a membership removed just before the lock, `400 invalid_permissions` (empty,
      duplicate, not requested) and `400 permission_not_held`.
    Guard: integration (`AgentConsentApiTests`).
15. After approval, `redirect_to` issues a code to the registered redirect URI with `state` and `iss`. A second use of
    the ticket, a use after 2 minutes, a use without the cookie, or a use with any parameter changed is
    `invalid_request` to the consent URL, and no code is issued. A denial ends at the client with
    `error=access_denied`, `state` and `iss`. A membership removed between approval and the ticket's use ends with
    `access_denied`. Guard: integration (`AgentCodeFlowTests`).
16. A demotion between approval and the ticket's use issues a grant with the remaining permissions, or `access_denied`
    when none remain. A demotion committed before the lock is seen. Guard: integration (`AgentConsentRaceTests`).

Tokens

17. Code exchange:
    - with the right verifier, `client_id`, `redirect_uri` and `resource`, it answers the token shape above with no
      `Set-Cookie`;
    - a wrong verifier, a missing verifier, another client's `client_id`, a missing `client_id`, another `redirect_uri`,
      another `resource`, a second redemption (which also revokes the first tokens), an expired code (5 minutes),
      `grant_type=password`, a JSON body, or a duplicated parameter is each refused with its OAuth code;
    - a loopback `redirect_uri` with a port other than the authorization request's is refused;
    - a failure injected after the grant's writes and before the commit leaves nothing changed: the code is still
      redeemable, the older grant still refreshes, no new grant is live, and a retry with the same code succeeds.
    Guard: integration (`AgentTokenEndpointTests`, `AgentTokenAtomicityTests`).
18. The agent access token holds exactly the claims of the table: `aud` is the resource, `roles` is `[]`, `client_id`
    and `grant_id` are present, and there is no `session_*` and no `oi_au_id`. Auth-Core's own API (`GET /auth/me`,
    `/auth/org/members`, the approval API) answers it `401`. Guard: integration (`AgentTokenClaimsTests`).
19. With two configured resources A and B, a token issued for A has `aud` A only. A refresh asking for B is
    `invalid_grant`. The Python package configured for B refuses the token for A. Guard: integration
    (`AgentAudienceTests`), pytest (`test_agent_tokens.py`).
20. Refresh rotates. Reuse of a redeemed token after the leeway revokes the grant and writes `refresh.reuse_detected`
    with the grant's company as `OrgId` (not the person's sign-in space), and `grant_id` and `client_id` in the
    details. A person's refresh token at `/auth/oauth/token` is `invalid_grant`. The agent principal holds `grant_id`
    and the client as presenter, and none of the four `session_*` claims. Three refreshes in a row keep one
    authorization id, the grant's, and create no other authorization. An agent's refresh token as `auth_rt` at
    `/auth/refresh` and at `/auth/switch` gets the unknown-cookie answer. A principal built by hand with `grant_id`
    and all four `session_*` claims is refused by `ReadSessionAsync` too. Guard: integration (`AgentRefreshTests`),
    unit (`RefreshSessionGuardTests`).
21. The grant check at refresh:
    - after a demotion, the next token lacks the permission;
    - after a promotion, the next token does not gain a permission the grant lacks;
    - after member removal, after the person's password change, after a password reset, after refresh-token reuse,
      after a second redemption of the code, or past `ExpiresAt` (90 days, clock moved), a refresh is `invalid_grant`; after the
      client is blocked it is `invalid_client` (`401`), because the blocked check runs first (A2). In every case the grant is no
      longer listed, at once, before the pruner runs;
    - a grant idle for more than 14 days (clock moved) is no longer listed, and the pruner records `idle`.
    Guard: integration (`AgentGrantCheckTests`).

Lists and revocation

22. `GET /auth/account/agents` lists the person's live grants across companies and personal space, newest first, in
    the shape above. `GET /auth/org/agents` lists the company's, needs `members:manage` (`403` without it, `403
    forbidden` in a personal space), and never shows another company's. Guard: integration (`AgentGrantListTests`).
23. Each `DELETE` answers `204`, then the grant's refresh is `invalid_grant` and `agent.grant_revoked` holds the right
    actor and reason. Another person's grant and another company's grant are each `404`. A new consent for the same
    person, company, client and resource leaves the older grant working until its code is redeemed. The redemption
    revokes the older grant with `replaced`. After a password change, the person approves a new consent for the same
    agent before `AgentGrantPruner` runs: the old grant (authorization revoked, `RevokedAt` still null) is revoked
    with `replaced` at the redemption, and the agent gets its tokens with no index violation. The same holds for an
    old grant past `RefreshExpiresAt`. Two first redemptions for one client at once both succeed, and the second
    replaces the first. Guard: integration (`AgentRevocationTests`, `AgentGrantReplacementTests`).

Operator, audit, limits, OpenAPI

24. `add-client`, `list-clients`, `block-client` (`--client` and `--host`) and `unblock-client` work as described. The
    usage text names twelve commands. A host block covers existing and future clients on that host. A loopback host is
    refused. Blocking revokes every grant of the client. Unblocking restores no grant. Guard: integration
    (`AgentClientCliTests`), `AdminArgumentsTests`.
25. The six audit kinds are written with the actors and details of the table. No audit row, log line at any level the
    shipped configuration enables, or database column holds a handle, ticket, code, token or binding value. Guard:
    integration (`AgentAuditTests`, `AgentLogTests`).
26. The `register` policy limits the eleventh registration in a minute from one IP. `McpRateLimitTests` checks the
    policy of each path of this spec: register under `register`, authorize under `login`, token under `refresh`, the
    approval API, the lists and the three metadata paths under `general`. With the feature off, each path is classified
    as before. A `429` on an OAuth endpoint has the OAuth shape. Guard: integration (`McpRateLimitTests`), unit
    (`RatePoliciesTests`).
27. With the feature on, the OpenAPI document lists the operations of the OpenAPI section, with their answers. Guard:
    integration (`McpOpenApiTests`).
28. The migration applies on a 0.6.0 database and leaves every existing row unchanged. It widens
    `OpenIddictApplications.ClientId` to 512 characters, and the model snapshot agrees. Deleting a company, an account
    or an OpenIddict authorization cascades as described. Guard: integration (`AgentStorageTests`).

Samples, package, script, documents

29. The Python package passes its suite. Agent tokens yield `kind="agent"` with `client_id` and `grant_id`;
    `current_user` refuses them; `current_agent` and `allow_agents=True` accept them; the two helpers return the
    documented values. Guard: pytest (`test_agent_tokens.py`, `test_metadata.py`).
30. The notes backend's `/mcp` answers the challenge, the protected resource metadata, `insufficient_scope`,
    `server/discover` and both tools for an agent token, and refuses a person's token (with `error="invalid_token"` when a token was sent, without it when none was). A foreign `Origin` is `403`; an
    allowed one gets CORS with `WWW-Authenticate` exposed; no `Origin` passes. `/api` refuses an agent token. Guard: the
    backend's pytest suite (`test_mcp.py`).
31. `scripts/e2e-mcp.sh` passes against the notes stack. `samples/notes-web/e2e/16-agents.spec.ts` passes. Guard: the
    scripts themselves, run by the plan's final task.
32. By hand, once, before the release: the MCP Inspector (the version is named in the release notes) connects to
    `http://localhost:8088/mcp`, completes consent in the browser and lists the notes. The result is recorded in the
    plan.
33. The documents of the Documents section exist, and `scripts/check-docs.py` passes. Guard: `McpDocsTests` (each
    document exists and names each endpoint and config key of this spec), `check-docs.py`.

### Acceptance map for issue #4

| Issue #4 "Done when" | Criteria |
| --- | --- |
| The MCP Inspector works against the sample | 30, 31, 32 |
| A token for resource A is refused by resource B | 19 |
| No PKCE fails | 12, 17 |
| An unregistered client or redirect URI is refused before consent | 12 |
| Revocation stops refresh, and access at expiry | 21, 23 (the bound is residual risk 90) |
| Existing flows are unchanged | 1, 2 |
| The threat model is updated | 33 and the section below |
| The guide "Protect an MCP server with Auth-Core" exists | 33 |

## Decisions

### Owner decisions this spec applies

- **D54:** steps 1 to 3 of #4 only. No device flow.
- **D56:** the consent screen is the consumer app's. Auth-Core redirects and answers JSON, nothing more.
- **D57:** clients register themselves the standard way. The screen shows name and address. The manifest can turn
  self-registration off. The operator can block a client.
- **D58:** one consent, one company, picked on the screen.
- **D59:** the agent's permissions are product permissions the person holds in that company at consent. This spec adds
  that they are re-checked at every refresh (Decision 10).

### Decisions of this spec

1. **Both registration ways: metadata documents and dynamic registration** (orchestrator ruling, review in the
   morning). MCP 2026-07-28 prefers Client ID Metadata Documents and marks RFC 7591 deprecated but kept for at least 12
   months, and many deployed MCP clients still register only dynamically. D57 says "the standard way", which today
   means both. Rejected: metadata documents only, because many current clients could not connect, and the issue's
   Inspector test might fail. Rejected: dynamic only, because the deprecated way would be the only one, and a client's
   name could never be verified. Cost if wrong: the outbound fetch (residual risk 93) or the unverified names (residual
   risk 89) are carried for clients that do not need them. The `dynamic_registration` switch lets an operator drop the
   deprecated way now.
2. **The OAuth endpoints live under `/auth/oauth/`.** They are inside the proxy route every deployment already has, and
   apart from the JSON endpoints, so path filters stay simple. Rejected: `/auth/authorize` and `/auth/token` beside
   `/auth/login`, which would mix the two contracts under one prefix.
3. **The consent URL is configuration (`Auth:App:FrontendUrls:AgentConsent`), not the manifest** (orchestrator ruling,
   review in the morning). It is a deployment address that differs between development and production, like
   `CompleteSignup` and the other frontend URLs. Rejected: a manifest key, because the manifest describes the product,
   not its hosts. Cost if wrong: one key moves in a later release.
4. **Resources are configuration (`Auth:Mcp:Resources`)** (orchestrator ruling, review in the morning), for the same
   reason, and checked at start. Rejected: accepting any `resource` the client names. Then a token's audience would be
   whatever an agent asks for, which defeats audience binding. Cost if wrong: a product adding an MCP server changes
   configuration and restarts.
5. **The request is bound to the browser that started it (`auth_ar_<label>`) and to the first account that reads it.** A
   handle that leaks (history, a proxy log, a shared link) cannot be approved by another browser or account. Without the
   binding, someone else's approval could hand the legitimate agent a token for the wrong account. Rejected: the handle
   alone, which is a bearer secret in a URL. Rejected: binding to the person's session, because the person may sign in
   only after arriving.
6. **The approval goes back through the authorization endpoint with a one-time ticket, so OpenIddict alone issues
   codes.** The code is bound to the client, redirect URI and PKCE challenge by the same code that validated them. A
   leaked ticket can only deliver a code to the legitimate client, which needs its verifier. Rejected: the approval API
   minting the code itself, which would be a second, hand-written code issuer.
7. **No redirect to a client before a person decides.** Every pre-decision error goes to the consent URL
   (orchestrator ruling, review in the morning). Self-registered clients can register any `https` redirect URI, so an
   automatic error redirect would turn Auth-Core into an open redirector (RFC 9700, 4.11.2). Rejected: the RFC 6749
   error redirect for errors after the redirect URI is checked. The mechanism is the `ApplyAuthorizationResponse`
   handler of the Contract, which diverts OpenIddict's own errors too; `EnableErrorPassthrough` is not used. Costs,
   accepted: an agent with a broken request waits on its loopback listener until its own timeout, because it never
   hears the error; the person sees the error on the consumer app's page instead, and that page shows it without
   sign-in, so reading an error needs no account. A client that always adds `openid` is not hit, because OpenID
   Connect scopes are dropped (Decision 15).
8. **Every authorization asks the person. There is no remembered consent and no `prompt=none`** (orchestrator ruling,
   review in the morning). A silent grant is what a consent-phishing or XSS attacker wants. Agents re-authorize rarely,
   because refresh lasts up to 90 days. Rejected: skipping the screen for a client already granted. Cost if wrong: one
   extra click when an agent re-authorizes.
9. **Approval needs the confirmation window of this device's session** (orchestrator ruling, review in the morning).
   Connecting an agent hands out long-lived access, like creating a key (spec 0021, Decision 16). Most consents follow
   a fresh sign-in, so the window is open. Rejected: any valid token, which would make XSS in the consumer app enough
   to connect an agent at any time. Cost if wrong: a person signed in for days confirms once more.
10. **Permissions are approved ∩ held at code issuance, and granted ∩ held at every refresh.** D59 caps them at consent.
    Re-checking at refresh bounds a demotion's effect by the access token lifetime, and a promotion never widens a
    grant. Rejected: checking at consent only, which would let a demoted person's agent keep the old rights for 90
    days. Rejected: revoking the grant on any role change, which would disconnect agents on harmless changes.
11. **A grant lasts 90 days from consent. Its refresh token slides 14 days** (orchestrator ruling, review in the
    morning). A person's session is capped at 30 days. An agent works unattended for longer, but not without end.
    Rejected: no cap, which leaves forgotten agents connected forever. Rejected: 30 days, which makes coding agents ask
    monthly. Cost if wrong: either more consents or longer exposure; two constants.
12. **Agent access tokens live 10 minutes, as a person's do** (orchestrator ruling, review in the morning). This is the
    revocation bound at backends that validate locally. Rejected: 5 minutes, which doubles refresh traffic for little.
    Rejected: introspection for MCP servers, a new backend dependency the out-of-scope list excludes. Cost if wrong:
    one constant.
13. **An agent token is told apart by `aud` first, then `client_id`. `roles` is `[]`.** Distinct audiences make
    confusion impossible at a backend that validates the audience, which every backend must do. `client_id` is the
    RFC 9068 claim. `roles: []` keeps the shape that the Python package and other validators check. Rejected: a new
    `typ`, which validators that pin `at+jwt` would refuse. Rejected: dropping `roles`, which breaks the shape check of
    `python-v0.2.0`.
14. **Personal spaces can be picked on the consent screen** (orchestrator ruling, review in the morning). A person's
    own notes are what a personal agent most often needs. Rejected: companies only. Cost if wrong: one filter in the
    approval API.
15. **Scopes are the product permissions** (D59). An absent `scope` asks for all of them. `offline_access` is accepted
    and ignored, because refresh is always issued. The OpenID Connect names `openid`, `profile`, `email`, `address`
    and `phone` are dropped: many clients add them by default, and Decision 7 would leave such a client waiting with
    no error. They are not granted, not shown and not echoed, and no ID token is issued. Built-ins, `*` and other
    unknown names are `invalid_scope` (orchestrator ruling, review in the morning). Rejected: ignoring every unknown
    scope, which would hide a client's mistake and let it believe it holds what it named. Rejected: refusing `openid`,
    which strands common clients. Cost if wrong: a client that asks for `openid` and expects an ID token gets none and
    fails at its own check.
16. **Company admins see and revoke the company's agents with `members:manage`** (orchestrator ruling, review in the
    morning). An agent acts as a member. Whoever can remove the member can remove the member's agent, a lesser power.
    Rejected: a new built-in `agents:manage`, which brings the catalog churn of spec 0021, Decisions 4 and 5, for no
    new trust boundary. Cost if wrong: one more built-in in a later release.
17. **A password change or reset ends every agent grant** (orchestrator ruling, review in the morning). The existing
    `RevokeBySubjectAsync` calls already do it. A person who changes their password after a suspected compromise
    expects every access to end. Rejected: excluding agent grants, which needs a new revocation path and keeps a
    possibly planted agent alive. Cost if wrong: agents ask again after every password change.
18. **The operator blocks by client and by host, admits clients with `add-client`, and registration is bounded by a
    rate, two caps and pruning, without audit rows** (orchestrator ruling, review in the morning). A block by client id
    alone is useless against dynamic registration, where a new id costs one request. A host block covers both ways.
    Loopback hosts cannot be blocked: blocking them would block every local agent. Rejected: auditing registrations,
    because anonymous callers would write the audit log. The caps count only clients that never had a redeemed grant
    (an approved grant whose code is never redeemed does not free the slot): 20 per address prefix (/32 or /64), so
    one address cannot fill the global cap of 1,000, and both are freed by the pruner after 1 hour (a day for a client
    whose code was never redeemed). The hour runs from the latest registration, fetch or authorization request naming
    the client, and a client with a live or recently ended grant is never pruned, so an agent in the middle of
    connecting keeps its id.
    Rejected: keeping unused clients 24 hours, which lets 50 prefixes hold the global cap for a day. Rejected: creating
    the client only at approval, because a metadata-document client must exist for OpenIddict's checks before consent.
    Cost if wrong: a caller with more than 50 prefixes (cheap with IPv6) still fills the global cap, and new agents wait
    up to 1 hour each time (residual risk 92).
19. **Public clients only. A dynamic registration that asks for a secret gets `none`** (orchestrator ruling, review in
    the morning). MCP clients are public: they run on the person's machine or in a browser. RFC 7591 lets the server
    replace a requested value and report it. Rejected: refusing such registrations, which breaks clients that ask for
    `client_secret_post` by default. Rejected: issuing secrets, which adds storage and rotation for no gain with PKCE.
    Cost if wrong: a client that insists on sending a secret fails at the token endpoint.
20. **CORS `*` on the metadata, registration and token endpoints only** (orchestrator ruling, review in the morning).
    Browser-based MCP clients, the MCP Inspector among them, need it. These endpoints read no cookie and no ambient
    credential, so `*` without credentials exposes nothing that a server-side caller could not already reach.
    Rejected: an allow-list of origins, because nobody knows the origins of future clients. Cost if wrong: an operator
    who wants no cross-origin calls has no switch; a later release can add one.
21. **The sample's MCP endpoint lives in the notes backend, at `/mcp`** (orchestrator ruling, review in the morning).
    It shows one backend validating two audiences, and it reuses the backend's data layer, so it needs no token
    passthrough. Rejected: a separate `samples/notes-mcp` service, which needs a new container and an internal API.
    Cost if wrong: the guide's example is slightly less general.
22. **One live grant per person, company, client and resource. A new consent replaces the old when its code is first
    redeemed**, in the redemption's transaction. The list then says one thing per agent, and re-authorization after a
    scope change does not leave the wider grant behind. A new authorization that never completes leaves the old grant
    working. Rejected: stacking grants. Rejected: revoking at approval, which loses a working grant when the agent
    never redeems the new code.
23. **Redirect URIs are `https`, or `http` on a loopback host. Private-use schemes are refused** (orchestrator ruling,
    review in the morning). This is what MCP 2026-07-28 requires. A private-use scheme can be claimed by any
    application on the device. A loopback redirect URI matches with any port (RFC 8252 §7.3, OAuth 2.1), because a
    local agent listens on a port the system picks; the host and path must still match. Rejected: exact matching with
    the port, which breaks the most common local agent. Cost if wrong: a client that uses only a private-use scheme
    cannot register.
24. **No mail when an agent connects** (orchestrator ruling, review in the morning). The consent is an act of the
    person on their own screen, recorded and listed. Rejected for this release: a "new agent connected" mail, which
    would catch consent phishing after the fact but needs a template and its translations. Cost if wrong: a phished
    person learns of the agent only from the list (residual risk 89). It is the first follow-up.
25. **The Python package keeps `current_user` for persons and adds `current_agent`** (orchestrator ruling, review in
    the morning). A backend written for persons never meets an agent silently. Rejected: `current_user` returning
    agents too, which changes what existing code receives. Cost if wrong: a backend that wants both uses
    `current_caller(allow_agents=True)`.
26. **The manifest block is `mcp: {enabled, self_registration, dynamic_registration}`** (orchestrator ruling, review in
    the morning). D57 asks for the off switch in the manifest, and a second switch drops only the deprecated way.
    Rejected: one switch, which cannot keep metadata documents while dropping dynamic registration. Cost if wrong: a
    renamed key, before anyone depends on it.
27. **An expired metadata document whose fetch fails is not used.** Its owner may have removed a redirect URI on
    purpose. Rejected: serving the stale copy while the host is down. Existing grants keep refreshing, because the
    token endpoint never fetches.
28. **Metadata-document URLs use port 443 and no query** (orchestrator ruling, review in the morning). The Client ID
    Metadata Document draft allows a port and only advises against a query. Auth-Core is stricter: a fixed port keeps
    the fetch off internal services on other ports of a public host, and a query-free URL has one spelling, so one
    client cannot appear under many ids. Rejected: the draft's rules as they are. Cost if wrong: a client whose
    document sits on another port or behind a query cannot use this way, and registers dynamically instead.
29. **The manifest holds the switches; configuration holds the addresses** (orchestrator ruling). The manifest's `mcp`
    block says whether the product offers the feature and which ways of self-registration it accepts, as `api_keys`
    does for keys (D57). The MCP servers' URIs (`Auth:Mcp:Resources`) and the consent URL
    (`Auth:App:FrontendUrls:AgentConsent`) are facts of one deployment, which differ between development and
    production, so they are configuration (Decisions 3 and 4). The rate limit is configuration as every limit is. The
    feature exists only when both halves are complete. Rejected: everything in the manifest, which would put hosts
    into the product's description. Rejected: everything in configuration, which breaks D57's manifest switch.

## Amendments

Lines the implementation needs the spec to say. The owner approved them on 2026-12-10 (A5 with a change, see there); each is folded into the body above where the body said otherwise, and stays here as the record.

- **A1. A second redemption of a code keeps an audit row.** The table of revocation says a second code redemption ends the
  grant with `ended`, set later by `AgentGrantPruner` "without an audit row". The code revokes at once through
  `AgentGrantRevoker` with reason `ended` and writes `agent.grant_revoked` (rulings T15-replay-audit and T16-replay: a replay is
  worth recording; cost if wrong: one extra audit row per replayed code).
- **A2. Criterion 21 after a block.** A refresh after `block-client` answers `invalid_client` (`401`), not `invalid_grant`, because
  the blocked check runs before the grant check (spec line 623, rulings T11-code and T16). The command has already revoked every
  grant of the client (`client_blocked`, `AgentClientCommands.EndGrantsAsync`), so the grant is no longer listed, at once. The rest
  of criterion 21 is unchanged.
- **A3. The query cap counts the `?`.** The check on the query string of the authorization endpoint reads the raw value with its
  leading `?` and counts characters, so the longest query that passes is 8,191 characters after the `?`, one stricter than "at most
  8,192 bytes" (RFC 3986 does not count the `?`). Kestrel's own 8 KiB request line refuses such a request first in production.
  The cap refuses more than the spec, never less; widening it would accept more, so it is left and recorded here.
- **A4. The name rule also refuses three direction marks.** The name rule lists the bidirectional controls U+202A to U+202E
  and U+2066 to U+2069. The code also refuses U+200E (left-to-right mark), U+200F (right-to-left mark) and U+061C (Arabic
  letter mark), which reorder text the same way and let a name read as another one on the consent screen (batch A, row 20).
  The rule refuses more than the spec, never less.
- **A5. A refused token at the sample's `/mcp` gets `error="invalid_token"` (owner ruling 2026-12-10, option B).** The package answers
  every refused token, an agent's token at `current_user` included, with an empty `401` and `WWW-Authenticate: Bearer`, as spec 0006
  (its criterion 3 and the table "Responses the package produces") fixes for all its routes; the package is unchanged. The MCP
  endpoint of the sample answers a request with no token as the section "The MCP endpoint of the sample backend" says, without
  `error`, as RFC 6750 section 3.1 asks when the request lacked authentication. A request that carried a bearer token which was
  refused (invalid, expired, revoked, wrong audience, a person's token) gets `Bearer error="invalid_token", scope="notes:read",
  resource_metadata="…"`, as RFC 6750 section 3 says the server SHOULD; `bearer_challenge(url, "notes:read", error="invalid_token")`
  builds it. Clients lose nothing: the TypeScript SDK 1.26.0, which the MCP Inspector uses, reads no `error` on a `401`. Rejected:
  option A, to keep the bare challenge for both; option C, to change the whole package, a contract change of spec 0006 for every
  consumer with no benefit to a client. `insufficient_scope` is unchanged.
- **A6. A deleted account at ticket use is `invalid_request`.** The spec makes a person who is gone the `access_denied` of a
  denial. Deleting the account cascades the pending request away, so the second arrival finds no request and answers
  `invalid_request` to the consent URL (ruling T14-deleted). Cost if wrong: one error code.
- **A7. A session end denies the person's unused approved tickets.** The request stores no approving session (no schema
  change), so any logout or session end of the person denies
  all of their unused approved tickets before the grant is made. This fails closed (task 14 fix round 1, within ruling
  T14-pw). Cost if wrong: a person who signs out between approving and the agent's second arrival starts the connection again.
- **A8. The name rule refuses invisible, private-use and unassigned characters and a name with no letter or digit (proposed 2026-12-10 from the pen-test audit, approved by the owner 2026-12-12).** The Name rule (line 304) lists control characters, bidirectional controls and line breaks only, so a name of zero-width spaces or Hangul fillers (1 to 100 characters) passed and showed as blank on the consent screen and in the agent lists (pen test N2). The rule now also refuses every format, surrogate, private-use and unassigned character and the default-ignorable code points (the Hangul fillers, the combining grapheme joiner, the variation selectors), and requires one letter or digit. Owner ruling 2026-12-10 keeps real names: U+200C and U+200D are allowed only between two non-ASCII letters (a non-ASCII mark may stand directly before the joiner, as the Indic virama does), and U+200D alone also between two `OtherSymbol` characters (emoji sequences); U+FE0E and U+FE0F only directly after an `OtherSymbol`; every other variation selector and the tag characters stay refused. Registration and the metadata refresh share it, and stored names are untouched. Cost if wrong: a name made only of emoji, with no letter or digit, is refused.
- **A9. A refresh `scope` narrows the token, and `offline_access` and the OpenID names in it are dropped (proposed 2026-12-10 from the
  pen-test audit, approved by the owner 2026-12-12).** Now (line 651): "`scope` is optional, and if present it can only narrow the grant". It
  changes to: `scope` is optional; `offline_access` and the OpenID Connect names in it are dropped as at the authorization endpoint,
  and one that is empty after the drop is absent; what remains can only narrow the token just issued (RFC 6749 section 6), never the
  grant, so a later refresh may ask for the whole grant again. Why: a client that sends its original scope again (RFC 6749 allows it)
  was refused with `invalid_grant` at every refresh and lost the agent's session; the old wording also said "grant" where the code and
  `After_a_narrowed_refresh_the_full_grant_can_be_asked_for_again` mean the token. A name outside the grant's consented permissions
  is refused with `invalid_scope` (RFC 6749 sections 5.2 and 6), not OpenIddict's `invalid_grant`; a demotion only narrows the token and
  answers 200.
- **A10. A host block covers the host's subdomains (owner decision 2026-12-12, pen-test audit WB-3, question Q1).** Now (operator
  commands, `block-client --host`): a host block covers the clients "on that host", compared exactly, so a block of `example.com`
  leaves a client whose metadata document or redirect URI is on `agents.example.com` connecting, and its people still see it on the
  consent screen. Change:
  - A block of `<host>` covers `<host>` and every name that ends in `.<host>`, for the metadata-document host and the redirect-URI
    hosts alike, for existing and future clients. Blocking revokes the grants of every client it covers, as today.
  - `block-client --host` refuses a host with one label (`com`, `internal`), as it refuses the loopback hosts: it prints
    `error: single_label_host` and a hint, and exits 1. `single_label_host` is a code the CLI alone prints, like `loopback_host`. An IP address is compared exactly and covers nothing else. A multi-label public suffix (`co.uk`) is not recognized:
    a block of it covers every host under it, and the operations guide says so.
  - `unblock-client --host <host>` removes that entry only. When the host is still covered by another entry (`unblock-client --host
    a.example.com` while `example.com` is blocked), the command prints `nothing removed: still covered by example.com` and exits 0.
    When the host has an entry of its own and another entry also covers it, the command removes the entry and prints
    `unblocked; still covered by <entry>`.
  - `list-clients --blocked` and the audit rows are unchanged.

  Guard tests: a block of `example.com` refuses the registration of a metadata client on `a.example.com` and of a client with a
  redirect URI on `b.a.example.com`, revokes the grants of an existing client on `a.example.com`, and leaves `example.org` and
  `notexample.com` alone; `block-client --host com` is refused. The operations guide (`docs/operations/mcp.md`) and the operator
  commands text above change with it. Why: an operator who blocks a site means the whole site.
- **A11. A grant never widens again: what a token drops is dropped from the grant (owner decision 2026-12-12, pen-test audit WB-4,
  question Q2).** Now (grant check, step 6): the token's permissions are the grant's ∩ what the person holds now ∩ the catalog's
  product permissions, computed at every token and never written back, so a permission the product removes and later restores
  comes back to an agent the person approved months before, without a new approval. Change: step 6 also writes the result back to
  the grant's stored permissions, under the grant's lock, in the same transaction that issues the token (sign-in and every refresh).
  A permission the grant loses this way, because the catalog dropped it or because the person no longer holds it, never comes back
  to that grant: neither a manifest that restores it nor a promotion of the person widens it. A new approval by the person widens it
  again, as any approval does. An empty set still issues a token with `permissions: []`. The set the person approved stays
  stored on the grant's OpenIddict authorization (its scopes) and on each rotated refresh token, so a refresh `scope` (A9) that
  names a permission the grant has lost is not refused: the name is dropped and the token lacks it. A name the person never
  approved for the grant is still `invalid_scope`. The token's permissions come from the narrowed grant alone, never from those
  stored scopes. The threat model gains a line for agent
  grants next to the residual risk that accepts the return for API keys (keys are unchanged). Guard tests: with `notes:write`
  removed from the manifest, a refresh stores the narrowed grant; with it restored, the next refresh's token and the stored grant
  still lack it; a demotion and promotion of the person end the same way; a refresh that asks for the whole approved set
  answers 200 with a token that lacks the lost name; a new approval gives it back. Why: an agent acts while
  the person is away, and a new approval costs the person one click.
- **A12. Safety rule 1 also counts the names a role stores while they are out of the manifest (owner decision 2026-12-12, pen-test
  audit N4, question Q3; it narrows spec 0005's rule 1 check and spec 0021's Decision 14 return of `keys:manage`).** Now: the
  rule 1 check expands a role through the catalog, and a name that has left the catalog grants nothing and does not count. A
  manager without permission X can therefore give, while X is out, a role that still stores X, and the receiver holds X when the
  operator restores it. The same holds for `keys:manage` while API keys are off. Change: wherever rule 1 is checked for a member
  (giving a role, inviting with one, resending or cancelling an invitation, creating, editing or deleting a role, removing a member
  or changing a member's role), every stored name outside the catalog must also be stored in the actor's own role, or the actor's
  role must hold `*`; otherwise `403 permission_not_held`, as today. The operator is not bound by rule 1, as today. Stored names
  stay stored (spec 0005 keeps them on purpose). Guard tests: with X out of the manifest, a member whose role does not store X gets
  `403 permission_not_held` when giving, inviting with or editing a role that stores X; a member whose role stores X, and a `*`
  holder, succeed; the same with `keys:manage` and keys off. Why: rule 1, "nobody acts on anything that holds more than they do",
  then holds across a return.
- **A13. The published OpenAPI document lists the agent endpoints (owner decision 2026-12-12, pen-test audit WB-9, question Q4; it
  amends spec 0022 A3 and the OpenAPI section above).** Now: the snapshot `docs/api/openapi.json`, and so the site's copy of each
  release, is built from `deploy/auth.yaml`, which has no `mcp` block, so a developer who builds the consent screen does not find
  the approval and agent-list endpoints in the API reference. Change: `OpenApiSnapshotTests` builds its host from `deploy/auth.yaml`
  with `mcp: enabled: true` added (the test adds it to its own copy; `deploy/auth.yaml` does not change) and the two agent settings
  set, so the snapshot lists the endpoints of the OpenAPI section above. Each of those operations' descriptions says that it
  exists only when the manifest turns AI agents on (`mcp.enabled`). The rule "with the feature off, the document equals 0.6.0's"
  stays, as its own test. The 0.7.0 copy `site/openapi/0.7.0.json` is the new snapshot. Why: the 0.7.0 site documents what 0.7.0
  ships.

## Threat-model additions

A new section, "Agents and MCP servers (spec 0023)", for `docs/security/threat-model.md`:

| | Threat | Mitigation | Residual |
| --- | --- | --- | --- |
| S | Consent phishing: a look-alike client name ("Notes official") tricks the person | The screen shows the name as plain text with "unverified" for dynamic and operator clients, the verified host for metadata-document clients, the redirect host and a warning for local clients; names are normalized and refuse bidi controls; the operator can block a client or a host (`AgentConsentApiTests`, `ClientRegistrationTests`, `AgentClientCliTests`) | A person can still approve a convincing agent; no mail tells them afterwards (residual risk 89) |
| S | Consent phishing by a sent authorization link | The person must be signed in at the consumer app and confirm within the window; the agent lists and audit show the grant | Same as above (89) |
| T | Open redirect through a registered redirect URI | Exact matching, except the port of a loopback URI (Decision 23); `https` or loopback only; no redirect to a client before a person decides, OpenIddict's own errors included (Decision 7, `AuthorizeErrorRedirectTests`); `redirect_to` always points at the issuer's own authorize path; the consent URL comes from configuration (`AuthorizeEndpointTests`, `ClientRegistrationTests`) | |
| T | Request-handle replay | One decision per request, 10 minutes, bound to the first account and to the request's own `auth_ar_<label>` cookie; tickets single use, 2 minutes, bound to every parameter (`AgentConsentApiTests`, `AgentCodeFlowTests`) | The handle is in a URL: proxy logs and history keep it, useless without the cookie and the account (residual risk 94) |
| T | CSRF on the approval API | A bearer token in a header and a JSON body; no CORS; the binding cookie is `SameSite=Lax` and scoped to `/auth/oauth` (`McpCorsTests`, `AgentConsentApiTests`) | |
| E | Script in the consumer app's page (XSS) connects an agent | The confirmation window (Decision 9), the browser binding, the D59 cap, the list and the audit row (`AgentConsentApiTests`) | Within the window, a script can drive a consent to an attacker's client (residual risk 91) |
| T | Code injection or interception | PKCE `S256` required; code bound to client, redirect URI and resource; single use with chain revocation; `iss` in the response (RFC 9207) against mix-up (`AgentTokenEndpointTests`, `AgentCodeFlowTests`) | |
| I | Token audience confusion between products | One configured audience per MCP server, distinct from the person audience and the issuer; `resource` must equal a configured one at authorize and at the token endpoint; Auth-Core's own API refuses agent tokens; the sample and the package validate `aud` exactly (`AgentAudienceTests`, `AgentTokenClaimsTests`) | A backend that skips the audience check accepts any token of this issuer (it already would today) |
| E | Privilege growth after a role change | Permissions re-checked at every refresh as granted ∩ held; a promotion never widens a grant; a demotion before the code is issued is seen under the company lock (`AgentGrantCheckTests`, `AgentConsentRaceTests`) | A demotion reaches an already-issued access token only at its expiry (residual risk 90) |
| E | A blocked or revoked client keeps live tokens | Blocking and revoking revoke authorizations and tokens in one transaction; refresh refused at once (`AgentRevocationTests`, `AgentClientCliTests`) | Access tokens work at locally validating backends until `exp`, 10 minutes at most (90) |
| T | Flow confusion between person and agent tokens | Agent principals carry `grant_id` and a presenter and no `session_*` claim; `ReadSessionAsync` refuses any principal with `grant_id` or a presenter at `/auth/refresh` and `/auth/switch`; person refresh tokens (no `grant_id`) are refused at `/auth/oauth/token`; JSON paths never take a code (`AgentRefreshTests`, `RefreshSessionGuardTests`, `McpExistingFlowsTests`) | |
| D | Registration endpoint as a spam target | `register` limit 10/min/IP; at most 20 unused clients per /32 or /64 and 1,000 in all; pruning after 1 hour; host blocks; no audit rows from anonymous callers (`McpRateLimitTests`, `AgentClientCapTests`, `AgentClientPrunerTests`) | A caller with more than 50 prefixes fills the global cap and delays new agents up to 1 hour at a time (residual risk 92) |
| I | Server-side request forgery through a metadata-document URL | `https` on 443 only, a host name, no query; only global unicast addresses, checked in `ConnectCallback` on the address actually connected, IPv4-mapped unwrapped; default TLS validation; no proxy, no redirects, no decompression; 5 s, 5 KiB; at most 8 fetches at once and one per URL; negative cache; `login` rate limit (`MetadataAddressGuardTests`, `ClientMetadataDocumentTests`) | Auth-Core makes outbound requests to public hosts that anonymous callers name (residual risk 93) |
| S | A malicious program on the person's computer receives a loopback redirect | The local warning on the screen; PKCE binds the code to the program that started the flow | Any local program can register a loopback client again after a block (residual risk 95) |
| I | Cross-origin reading of OAuth answers | CORS `*` only where no cookie or ambient credential is read (`McpCorsTests`) | |
| R | Who connected or disconnected an agent | `agent.consent_granted`, `agent.consent_denied`, `agent.grant_revoked` with actor and reason; operator actions audited | Registrations are not audited (Decision 18) |

New residual risks (the list's introduction gains "89 to 95 and 106 are spec 0023's"):

89. **Consent phishing.** A person can be persuaded to approve an agent that an attacker controls, especially a
    dynamically registered one, whose name nobody verified. The screen marks such names "unverified" and shows the
    redirect host. No mail is sent when an agent connects. The person or a company admin sees the agent in the lists and
    can disconnect it (spec 0023, Decisions 1 and 24).
90. **Access outlives revocation by up to 10 minutes.** Disconnecting an agent, blocking its client, removing the member
    or demoting the person stops refresh at once. An agent access token already issued works at a backend that
    validates it locally until its expiry, 10 minutes at most (spec 0023, Decision 12).
91. **An agent connected by script in the consumer app's page.** Within the confirmation window, script running in the
    page can start an authorization for an attacker's client, read the handle from the followed redirect and approve
    it. The grant is capped at the person's product permissions, listed and audited (spec 0023, Decision 9; compare
    risk 82).
92. **Registration flood.** One address can hold at most 20 unused clients, but a caller with more than 50 address
    prefixes can fill the cap of 1,000. IPv6 makes many /64 prefixes cheap. New agents then wait until the pruner
    frees room, up to 1 hour, and the caller can repeat. Existing grants and `operator` clients are not affected.
    The same pruning deletes a dynamic client that never got a grant within an hour of its last authorization
    request, or that has been unused for 90 days with no recent grant. An agent that saved that client id meets
    `invalid_client` on the consumer app's page and connects only after it registers again (spec 0023, Decision 18).
93. **Outbound fetches named by anonymous callers.** Resolving a metadata-document client makes Auth-Core fetch an
    `https` URL on a public address. The fetch is bounded in size, time and rate, and refused for private addresses.
    It still reveals Auth-Core's outbound address to that host.
94. **The request handle in URLs.** The consent URL carries the handle, so proxy logs and browser history keep it until
    it expires (10 minutes). It cannot be used without the browser cookie of the request and the account it is bound to.
95. **Local agents cannot be blocked for good.** A program on the person's computer that uses a loopback redirect URI
    can register again under a new client id after a block, because loopback hosts cannot be blocked. Each new
    connection still needs the person's consent.
106. **The token pruner holds grants for one transaction.** Each hourly pass locks the agent grants of the authorizations older than 14 days
    with no token left, up to its commit. It deletes at most a million authorizations in that one transaction. A failure rolls the pass back to the
    next hour. A grant with a token is never locked, so an agent's token request never waits for its own grant, except a refresh whose token expires during the request (it is refused anyway). A first redemption that replaces an older grant of the same agent that has no token left and is not yet revoked can wait for one pass.

## To verify during implementation

- **OpenIddict 7.7.1 and the switch.** Check that `context.SkipRequest()` in the authorization, configuration and
  token endpoints passes the request on to the application's own unmapped-path answer, byte for byte (criterion 1).
  For the token endpoint, check that `McpTokenSwitch` runs before `JsonLoginRequestHandler` and
  `UnhandledTokenRequestGuard` (whose order is `JsonLoginRequestHandler.Descriptor.Order + 500`). Check
  that `AllowAuthorizationCodeFlow()` and `RequireProofKeyForCodeExchange()`, registered at builder time before the
  manifest is read, change nothing for the password and custom JSON grants.
- **The metadata addresses.** Check how OpenIddict builds endpoint addresses in the configuration answer when the
  issuer is set: from the issuer, or from the request's base URI. `OpenIddictSetup` keeps discovery off today "because
  it is built from the Host header". Whatever OpenIddict does, the handler of this spec overwrites every address from
  the issuer, and criterion 5 pins the result with a hostile `Host`.
- **Errors at the authorization endpoint.** Check that every error raised while extracting or validating an
  authorization request, by OpenIddict or by this spec's handlers, reaches `ApplyAuthorizationResponseContext`, also
  when the redirect URI was never validated. Check that `AgentAuthorizationErrorRedirect`, ordered before the built-in
  handlers of that event, can write the `302` and end the request with `context.HandleRequest()`, and that nothing
  writes after it. Check the codes OpenIddict raises for a missing `code_challenge`, `plain`, `response_type=token`
  and a duplicated parameter, and pin them (criterion 12).
- **The redirect URI check.** Find the 7.7.1 handler that compares the redirect URI with the registered ones at the
  authorization endpoint (`ValidateClientRedirectUri` or its current name), remove it with `RemoveEventHandler`, and
  register this spec's handler at its order. Check that the token endpoint's comparison with the code's redirect URI
  stays exact.
- **`OpenIddictApplications.ClientId`.** Check that OpenIddict's EF Core entity configuration sets the 100-character
  limit, and that a model configuration applied after it widens the column to 512 in the snapshot.
- **`grant_id` in refresh tokens.** Check that OpenIddict keeps every claim of the principal in its reference refresh
  tokens, so `grant_id` and the presenter are read back at `/auth/oauth/token` and at `/auth/refresh`.
- **`iss` in the authorization response.** Check that 7.7.1 sends `iss` (RFC 9207) on success and on `access_denied`,
  and advertises `authorization_response_iss_parameter_supported`. Add both if it does not.
- **`resource` in OpenIddict.** Check whether 7.7.1 validates or stores `resource` itself, whether it needs
  registered resources or resource permissions, and whether `SetResources` on the principal sets `aud` alone. This
  spec's own handler validates `resource` at both endpoints either way. With scope validation off
  (`DisableScopeValidation`) and scope permissions ignored (`IgnoreScopePermissions`), check that the endpoint, grant
  type and response type permissions of each application are still enforced.
- **Code redemption with anonymous clients on.** `AcceptAnonymousClients()` is set for the JSON flows. Confirm that a
  code redemption without `client_id`, or with a different one, is refused by OpenIddict's presenter check. The form
  handler also requires `client_id`.
- **The handler order and path filters.** Check `SessionResponseHandler` (it throws without
  `RefreshCookie.LifetimeItemKey`), `LoginResponseShaper`, `RefreshTokenIssuanceHandler`, `AccessTokenClaimFilter`,
  `RefreshReuseAuditHandler` and `UnhandledTokenRequestGuard` against `/auth/oauth/token`, and the authorization
  endpoint's sign-in (no refresh token in the code response).
- **`/auth/refresh` with an agent's refresh token.** Check that the guard on `grant_id` and presenters in
  `RefreshEndpoint.ReadSessionAsync` answers exactly as for an unknown cookie, at `/auth/refresh` and `/auth/switch`,
  and that no person flow sets a presenter (criterion 20).
- **The `scope` claim.** Check whether OpenIddict writes `scope` as a space-separated string or as an array in a JWT
  access token. RFC 9068 asks for the string.
- **The OAuth error shape and `429`.** Capture what OpenIddict writes for token errors and what the rate limiter writes
  on the OAuth paths, and pin both.
- **`RatePolicies.Classify`** takes a feature flag for keys today; it gains the MCP flag and the metadata paths outside
  `/auth`. Check every caller of `Classify` passes the flag, and that `RatePolicy.Register = 5` keeps
  `RateLimitSettings`' index by value working.
- **The address guard.** Check that a `SocketsHttpHandler.ConnectCallback` that checks the address before connecting
  covers IPv6, IPv4-mapped IPv6 and every address returned. Check that `UseProxy = false`, `AllowAutoRedirect =
  false` and `AutomaticDecompression = None` are set on a named `HttpClient` used for nothing else, with no
  certificate validation callback.
- **Dynamic registration and Basic authentication.** Some clients send `Authorization: Basic` at the token endpoint even
  when registered as `none`. Basic extraction is removed today. Check that such a request with `client_id` in the form
  works, and that one with `client_id` only in the header is `invalid_client`.
- **The MCP Python SDK** for the notes backend: pin a version that serves revision 2026-07-28 (`server/discover`,
  `Mcp-Method`), and record whether it also serves 2025-11-25. Check that its Streamable HTTP server can mount under
  FastAPI at `/mcp`, take a token verifier backed by `auth_core_fastapi.verify_token`, and emit the challenge and the
  `insufficient_scope` answer of this spec. Otherwise write the two answers by hand with the package's helpers.
- **The MCP Inspector**: record which version connects, and whether it uses metadata documents or dynamic registration
  and CORS. Criterion 32 depends on it.
- **The sign-in redirect of `/connect-agent`**: check that the page's own redirect keeps `?request=` in `returnUrl`
  through a sign-in, including through a provider sign-in's return.
- **Lock order.** Code issuance takes the company lock, then writes the authorization and the grant. Member removal
  and company deletion already hold the company lock when they revoke grants. Blocking takes no company lock and
  revokes grant by grant. The token endpoint, at a first redemption and at a refresh alike, locks the membership,
  then the account (key share; spec 0015 → Lock order), then the client's `AgentClients` row, then the grant rows.
  `block-client` locks the client's row, then its grant rows. The client's `LastUsedAt` is written after the commit,
  under no other lock (see Token endpoint). Check against the plan's code that there is no cycle.
  One order holds for every path that revokes or deletes grants, tokens or authorizations, cascades included: the parent
  rows in spec 0015's order (company, address, membership rows, account row, then the client row where a path has one), then the affected grant rows `FOR UPDATE ORDER BY Id`, then the
  tokens, then the authorizations. It is written at `AgentGrantRevoker`. `TokenPruner` takes the grants of every authorization
  older than the threshold that has no token left (a superset of the library's predicate, with no status term: a password reset can end a
  tokenless authorization between the lock and the library's delete) before the library's authorization pass, so that pass's cascade only
  meets held rows. It never locks the grant of an authorization that still has a token, which every code or refresh needs. Company deletion
  locks its grant set (the company's and the doomed members') before the doomed members' account rows, because `AccountDeletion`'s mail rows
  must precede them. It is safe while every path that holds a doomed member's account row and then waits for a grant reached that account
  through the member's membership in this company (a doomed member has no other), which the deletion has already deleted. The deletion
  locks no other account.
- **`AgentSignInResult`.** Check that OpenIddict 7.7.1 makes the code's redemption and the new token entries through
  the request's `AuthDbContext`, inside the open transaction, as `AtomicSignInResult` relies on for the JSON flows.
- **`TokenPruner`** keeps valid permanent authorizations. Check that a revoked one is pruned after 14 days and that the
  `AgentGrants` cascade follows, and that `AgentGrantPruner` never removes a grant with a live token.
- **The cookie path.** Check that `Path=/auth/oauth` reaches `/auth/oauth/requests/...` and the second authorize hit,
  and that no other path receives it. With at most 5 `auth_ar_<label>` cookies of about 60 bytes each, the request
  header grows by about 300 bytes; check that this stays far under the limits of the proxy and of Kestrel.
