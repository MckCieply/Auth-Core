# AI agents (MCP)

Only when the manifest says `mcp: enabled: true`. From the guides:
https://github.com/MckCieply/Auth-Core/blob/v0.7.0/docs/integration/mcp.md, the FastAPI guide, "Agent callers (spec 0023)", and
the Angular guide, "Agent consent screen (spec 0023)".
The sample's working code: https://github.com/MckCieply/Auth-Core/blob/v0.7.0/samples/notes-api/src/notes_api/mcp.py

An agent (an MCP client) calls the product's MCP server, and a person says yes on a screen of the product's own app. The agent
then holds a token for that MCP server and one company. Auth-Core serves no page of its own for this. In this file `<issuer>` is
`AUTH_ISSUER`, the address that ends
in `/auth`.

## Settings

Ask for the MCP server's exact address (`https`, no trailing slash, for example `https://app.example.com/mcp`). It is
`AUTH_MCP_RESOURCE` in Auth-Core and the audience of the MCP server's token check. It is never the product's person audience.
`AUTH_FRONTEND_AGENT_CONSENT_URL` is the consent screen's address, on the issuer's origin. Write both into the environment
templates of `auth-core-setup`, with no secret value. Default when no one answers: `https://app.example.com/mcp` as the MCP
server's address in the environment template.

## Backend (FastAPI)

Build a second `AuthCore` for the MCP server, with the MCP address as its audience (the package at `python-v0.3.0` or later).
Keep the first object for `/api`.

```python
mcp_auth = AuthCore(issuer=os.environ["AUTH_ISSUER"], audience=os.environ["AUTH_MCP_RESOURCE"],
                    jwks_url=os.environ.get("AUTH_JWKS_URL") or None)
```

- Mount the MCP endpoint at `/mcp`. Each tool takes `current_agent`, or `require_permission("<p>", allow_agents=True)` when a
  person may use it too. A route takes an agent only on the developer's say; `current_user` and the other `/api` routes stay
  people only and refuse an agent's token.
- Filter by `caller.org_id` exactly as for a person. The agent's permissions are the ones the person approved, never more than
  the person holds in that company.
- Serve `GET /.well-known/oauth-protected-resource/mcp` with `protected_resource_metadata(resource, issuer, scopes)`.
- Answer a request with no token with `401` and `WWW-Authenticate` from `bearer_challenge(url, scope)`, and a request whose token is
  refused (invalid, expired, wrong audience, a person's token) with `bearer_challenge(url, scope, error="invalid_token")`; a valid
  token without the tool's permission is `403` with the `insufficient_scope` form. A person's token is refused at `/mcp`.
- Check the `Origin` header: a request with an `Origin` that the product does not list is `403`, before the token is read.
  A request with no `Origin` (a desktop or command-line agent) goes on to the token check.
- Never send the agent's token to another service (no token passthrough). Log `caller.grant_id` with the product's own audit rows.
- The proxy sends `/mcp` and `/.well-known/oauth-protected-resource/mcp` to the backend, and
  `/.well-known/oauth-authorization-server/auth` and `/.well-known/openid-configuration/auth` to Auth-Core.

## Frontend (Angular): the consent screen and the agents screen

- **The consent screen**, at the path of `AUTH_FRONTEND_AGENT_CONSENT_URL` (the sample's `/connect-agent`). It is served on the
  issuer's origin, behind the same proxy as `/auth`, because the approval API needs the cookie that the authorize endpoint sets.
  It has no sign-in guard: with `?error=<code>` it shows one fixed sentence and nothing else; with `?request=<handle>` and nobody
  signed in it sends the browser to sign in with its own address in `returnUrl`.
  With a signed-in person it reads `GET <issuer>/oauth/requests/{handle}` and shows the client's name as plain text, "unverified"
  unless `verified_host` is set, the host, the warning for a `local` client, the MCP address, a company picker and the permissions
  as checkboxes (held ones checked, the others disabled). Approve is `POST <issuer>/oauth/requests/{handle}/approve` with
  `{"org_id","permissions"}` (the confirmation window on `confirmation_required`); deny is `.../deny`. Both answer `redirect_to`:
  load it only when it starts with the issuer's `/oauth/authorize?`.
- **The agents screen** (the sample's `/agents`): "Your agents" from `GET <issuer>/account/agents` with "Disconnect"
  (`DELETE <issuer>/account/agents/{id}`), and for a member who holds `members:manage`, "Agents in this company" from
  `GET <issuer>/org/agents`.
- In `auth.interceptor.ts` keep the two prefixes for the agent screens in `TOKEN_PATH_PREFIXES` (the skill's copy has
  them). Never add the authorize or token endpoint.
- Model the screens on https://github.com/MckCieply/Auth-Core/blob/v0.7.0/samples/notes-web/src/app/pages/connect-agent.ts and
  https://github.com/MckCieply/Auth-Core/blob/v0.7.0/samples/notes-web/src/app/pages/agents.ts, and write the product's own.

## Test

Add a test that an agent's token (audience = the MCP address, with `client_id` and `grant_id`) is refused at an `/api` route and
accepted at the tool it has the permission for, and that a person's token is refused at `/mcp`.
