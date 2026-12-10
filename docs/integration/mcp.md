# Protect an MCP server with Auth-Core

Spec 0023. Your product has an MCP server, and AI agents (MCP clients) should use it on behalf of the people who work in your
product. Auth-Core issues the agent a token for your MCP server and one company, after the person says yes on a screen of your
app. Off unless your manifest turns it on (`mcp: enabled: true`); see [the operations page](../operations/mcp.md).

## What you get

An agent finds Auth-Core from your MCP server's `401`, registers itself, sends the person to your app's consent screen and gets a
token for your MCP server and one company. The person's own token never reaches the agent, and the agent's token is refused by
your product API and by Auth-Core's own API. The person can disconnect the agent from a screen of your app, and a company admin
can disconnect any agent of the company.

## The flow

1. The agent calls your MCP server without a token. It gets `401` with a `WWW-Authenticate` header that carries
   `resource_metadata`, the address of your protected resource metadata.
2. It reads `GET /.well-known/oauth-protected-resource/mcp` (served by your backend): the resource and the authorization server.
3. It reads the server metadata of Auth-Core at `GET /.well-known/oauth-authorization-server/auth`, or at
   `GET /.well-known/openid-configuration/auth`, or at `GET /auth/.well-known/openid-configuration`. All three answer the same
   document.
4. It registers: with a client ID metadata document (its `client_id` is an `https` URL), or with `POST /auth/oauth/register`
   (RFC 7591). An operator can also add a client by hand.
5. It opens the browser at `GET /auth/oauth/authorize` with `response_type=code`, PKCE `S256` and `resource`.
6. Auth-Core answers `302` to your consent screen with a request handle. The person signs in to your app if needed, reads
   `GET /auth/oauth/requests/{handle}`, and approves or denies (`POST /auth/oauth/requests/{handle}/approve` or
   `POST /auth/oauth/requests/{handle}/deny`).
7. The approval answers `redirect_to`, an address of Auth-Core's own authorize endpoint. Your page loads it.
8. Auth-Core answers `302` to the agent's redirect URI (a loopback address or an `https` address) with `code`, `state` and `iss`.
9. The agent exchanges the code at `POST /auth/oauth/token` (form-encoded, with the PKCE verifier) and gets an access token
   (10 minutes) and a refresh token.
10. It calls your MCP server at `/mcp` with `Authorization: Bearer <access token>`.
11. When the access token ends, it refreshes at `POST /auth/oauth/token` with `grant_type=refresh_token`.

## Configure the resource

`Auth:Mcp:Resources` (in the production compose file, `AUTH_MCP_RESOURCE`) lists the exact URL of your MCP server, for example
`https://notes.example.com/mcp`. It must be `https` outside Development, with no trailing slash, query or fragment. The token's `aud`
is that URL. It is never the person audience (`Auth:Tokens:Audience`), so a person's token cannot be used at your MCP server and an
agent's token cannot be used at your API.

Also set `Auth:App:FrontendUrls:AgentConsent` (`AUTH_FRONTEND_AGENT_CONSENT_URL`), the address of your consent screen. Its origin
must be the issuer's origin. See [the Angular guide](angular.md), "Agent consent screen".

## Serve the protected resource metadata and the challenge

`GET /.well-known/oauth-protected-resource/mcp` answers `resource`, `authorization_servers` and `scopes_supported`. Your backend
serves it, not Auth-Core.

A request with no token gets `401` with
`WWW-Authenticate: Bearer resource_metadata="<address of the metadata>", scope="<the permissions a tool needs>"`. A request that
carried a token that is not valid for your resource gets `401` with `WWW-Authenticate: Bearer error="invalid_token", scope="...",
resource_metadata="..."` (RFC 6750 section 3; the notes sample does this). A valid token
without the permission of the tool gets `403` with `WWW-Authenticate: Bearer error="insufficient_scope", scope="...",
resource_metadata="..."`.

With the Python package, `protected_resource_metadata` builds the document and `bearer_challenge` builds the header value; see
[the FastAPI guide](python-fastapi.md), "Agent callers (spec 0023)".

## Validate the token

Check, in this order: the signature against Auth-Core's key set, `iss` (the issuer), `aud` equal to your resource, and `exp`. Then
read the claims:

- `sub` is the person, `org_id` is the company the person chose, `permissions` are the product permissions the person granted
  (never more than the person holds in that company);
- `client_id` names the agent's client, and `grant_id` names the grant. A person's token never has `client_id`.

A token for another resource is refused. A token for your product API is refused at your MCP server for the same reason.

## No token passthrough

Your MCP server never sends the agent's token on to another service, and it never accepts a token whose audience is not itself.
This is the "passthrough" rule of the MCP specification. When a tool needs another service, the server calls it with its own
credentials, for the company in `org_id`.

## The headers of an MCP request

A request of revision 2026-07-28 carries `MCP-Protocol-Version`, `Mcp-Method` and, for a tool call, `Mcp-Name`. The notes sample
checks that they match the body, and answers `400` when they do not. A request with an `Origin` header that is not in
`MCP_ALLOWED_ORIGINS` gets `403` before the token is read. A request without `Origin` (a desktop or command-line agent) goes on to
the token check.

## The proxy routes

Your proxy must send four routes besides `/auth`: `/mcp` and `/.well-known/oauth-protected-resource/mcp` to your backend, and
`/.well-known/oauth-authorization-server/auth` and `/.well-known/openid-configuration/auth` to Auth-Core. The notes sample's
`samples/notes-api/Caddyfile` is the example, and [the operations page](../operations/mcp.md) has the same routes for a production
proxy. A proxy that sends `/auth` only still works: the third metadata address, `/auth/.well-known/openid-configuration`, goes
through it.

## Connect the MCP Inspector

1. Start the notes stack with its frontend, which serves the consent screen on the same address as Auth-Core:
   `scripts/dev-stack.sh up` (it needs the `.env` of the README's "Develop it"). The same compose files by hand, with `COMPOSE_PROJECT_NAME=auth-core-dev`:
   `docker compose -f deploy/docker-compose.yml -f samples/notes-api/compose.yml -f samples/notes-web/compose.yml -f tests/Auth.FakeOidc/compose.yml --env-file .env up -d --build`.
   `dev-stack.sh up` also seeds accounts for step 4; after the by-hand command, sign up in the app first.
   The compose files of `scripts/e2e-mcp.sh` have no `samples/notes-web/compose.yml`, so there `/connect-agent` is a `404`; use
   them only for that script.
2. Run the MCP Inspector and point it at `http://localhost:8088/mcp`.
3. Choose to connect with OAuth. The Inspector follows the `401`, registers and opens the browser.
4. Sign in on the consent screen at `http://localhost:8088/connect-agent` and approve.
5. Back in the Inspector, call the tool `list_notes`.

The Inspector asks for the older revisions without a session as well as the new one; the notes sample serves both.

## When the agent sees `invalid_client`

A dynamically registered client that is never used is pruned (residual risk 92 in [the threat model](../security/threat-model.md)).
The person then sees `invalid_client` on the consent screen. The agent must register again and start the flow again.

## Endpoints

| Endpoint | Who calls it |
| --- | --- |
| `GET /.well-known/oauth-authorization-server/auth` | The agent: server metadata (RFC 8414) |
| `GET /.well-known/openid-configuration/auth` | The agent: the same document, OpenID form with the path appended |
| `GET /auth/.well-known/openid-configuration` | The agent: the same document, OpenID Connect Discovery form |
| `GET /.well-known/oauth-protected-resource/mcp` | The agent: your backend's protected resource metadata (RFC 9728) |
| `POST /auth/oauth/register` | The agent: dynamic client registration (RFC 7591), when it is on |
| `GET /auth/oauth/authorize` | The person's browser, sent by the agent |
| `POST /auth/oauth/token` | The agent: code exchange and refresh |
| `GET /auth/oauth/requests/{handle}` | Your consent screen: shows the request |
| `POST /auth/oauth/requests/{handle}/approve` | Your consent screen: the person approves |
| `POST /auth/oauth/requests/{handle}/deny` | Your consent screen: the person denies |
| `GET /auth/account/agents` | Your app: the person's connected agents |
| `DELETE /auth/account/agents/{id}` | Your app: the person disconnects one |
| `GET /auth/org/agents` | Your app: a company admin lists the company's agents |
| `DELETE /auth/org/agents/{id}` | Your app: a company admin disconnects one |
