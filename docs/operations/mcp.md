# Agents and MCP servers

Spec 0023. People connect AI agents (MCP clients) to your product, and each agent holds a token for one MCP server and one company.
This page is for the operator: turn it on, route it, limit it, and block a client. Developers read
[the integration guide](../integration/mcp.md).

Off unless your manifest turns it on. Off, Auth-Core answers exactly as 0.6.0 did, and the OAuth paths are unmapped.

`$C` below is the compose command of the [deployment guide](../deployment/vps.md):
`docker compose -p auth-core-prod -f deploy/docker-compose.prod.yml --env-file .env`.

## Turn it on

1. In your manifest:

   ```yaml
   mcp:
     enabled: true               # default false; the block may be absent
     self_registration: true     # default true; false turns off both ways a client registers itself
     dynamic_registration: true  # default true; false turns off POST /auth/oauth/register only
   ```

   `enabled` turns the feature on, `self_registration` lets clients register themselves (by metadata document or by registration),
   and `dynamic_registration` is the second way alone. Each value is `true` or `false`. To allow only clients you add with
   `add-client`, turn both off:

   ```yaml
   mcp:
     enabled: true
     self_registration: false
     dynamic_registration: false
   ```

   `self_registration: false` alone is refused, because `dynamic_registration` defaults to `true`. `validate-manifest` answers
   `mcp.dynamic_registration: true needs mcp.self_registration: true`, and the last valid manifest stays active.
2. In `.env`: `AUTH_MCP_RESOURCE`, the exact URL of your MCP server (`Auth:Mcp:Resources`), and
   `AUTH_FRONTEND_AGENT_CONSENT_URL`, the address of your app's consent screen (`Auth:App:FrontendUrls:AgentConsent`). The
   resource is `https` with no trailing slash; the consent address has the issuer's origin.
3. Run `$C up -d` (a restart does not read `.env` again). `/auth/health` answers `Healthy`.

The feature exists only when both halves are complete. With `enabled: true` and a missing or broken key, Auth-Core starts, the
feature does not exist, `/auth/health` answers `Degraded`, the health entry `mcp` names the key, and the start log holds one warning
that names it. People's sign-in is not affected. With the feature off, the two keys are not read.

## The proxy routes

Besides `/auth`, your proxy sends four routes: `/mcp` and `/.well-known/oauth-protected-resource/mcp` to your product's backend, and
`/.well-known/oauth-authorization-server/auth` and `/.well-known/openid-configuration/auth` to Auth-Core.

```
handle /mcp {
    reverse_proxy backend:8000
}
handle /.well-known/oauth-protected-resource/mcp {
    reverse_proxy backend:8000
}
handle /.well-known/oauth-authorization-server/auth {
    reverse_proxy auth:8080
}
handle /.well-known/openid-configuration/auth {
    reverse_proxy auth:8080
}
```

The sample's `samples/notes-api/Caddyfile` has the same four. A proxy that sends only `/auth` still works for clients that try
`/auth/.well-known/openid-configuration`, the third metadata address.

## The rate limits

`Auth:RateLimit:Register:PermitPerMinute` is how many registrations one address may make a minute (10 by default). The authorize
endpoint shares the limit of sign-in (30 a minute), the token endpoint the limit of refresh (60), and the approval API, the agent
lists and the metadata paths the general limit (300). A limited call on authorize, token, register or a metadata path answers `429` in the OAuth shape (the code `too_many_attempts` in an `error` field) with `Retry-After`. The approval API and the agent lists answer with the usual API `429`. At most 20 unused registered clients exist per address (per `/64` for
IPv6) and 1,000 in all; an unused one is pruned after 1 hour.

## The clients

A client is an agent's registration. Dynamically registered and metadata-document clients appear on their own; you add a client by
hand when you turn self-registration off, or for an agent you trust.

```bash
$C run --rm -T --no-deps auth admin add-client --name "Our agent" --redirect-uri http://127.0.0.1:33418/callback
$C run --rm -T --no-deps auth admin list-clients
$C run --rm -T --no-deps auth admin list-clients --blocked
$C run --rm -T --no-deps auth admin block-client --client <client id>
$C run --rm -T --no-deps auth admin block-client --host agents.example.com
$C run --rm -T --no-deps auth admin unblock-client --client <client id>
$C run --rm -T --no-deps auth admin unblock-client --host agents.example.com
```

- `add-client` takes `--name` and one or more `--redirect-uri` (repeat the option; each address follows the registration rules) and
  prints the client id.
- `list-clients` prints one line per client, tab-separated: the client id, the method, the name, the verified host (or `-`), the
  redirect hosts, the registration time, the last use (or `-`), the number of active grants, and the block (the time, `host <name>`,
  or `-`). `--blocked` lists only the blocked ones.
- `block-client` and `unblock-client` take exactly one of `--client` or `--host`. A host is normalized (case, a trailing dot, the
  brackets of an IPv6 address); a value that is not a host name prints `error: invalid_request` and exits with status 1.
- A loopback host (`localhost`, `127.0.0.1`, `[::1]`) cannot be blocked: `block-client --host localhost` prints
  `error: loopback_host` and the hint "loopback hosts cannot be blocked; block the client id instead". Block that client with
  `--client`.
- A host block covers the host and every name that ends in `.<host>`: blocking `example.com` also blocks `agents.example.com` and
  `b.a.example.com`, for the metadata-document host and the redirect-URI hosts alike, for existing and future clients, and ends
  the grants of every client it covers. `notexample.com` and `example.org` are not covered. An IP address is compared exactly and
  covers nothing else. You cannot block `example.com` and keep `trusted.example.com`; block the other subdomains one by one.
- A host with one label (`com`, `internal`) cannot be blocked: `block-client --host com` prints `error: single_label_host` and a
  hint, and exits with status 1. A public suffix with several labels (`co.uk`) is not recognized: blocking it covers every host
  under it, so do not.
- `unblock-client --host a.example.com` while `example.com` is blocked removes nothing, prints `nothing removed: still covered by
  example.com` and exits with status 0. Unblock the entry that covers it. When the host has its own entry and a parent entry also covers
  it, the command removes its own entry and prints `unblocked; still covered by example.com`: the host stays blocked. `list-clients --blocked` names that entry in its last column.
- An unknown client, or an unblock of a client or host that is not blocked, prints `error: not_found`.

## What blocking and revoking bound

Blocking a client, or disconnecting a grant, stops refresh at once and ends the grant's authorization in one transaction. An access
token already issued works at a backend that checks it locally until it expires, 10 minutes at most (residual risk 90). Loopback
hosts (`localhost`, `127.0.0.1`, `[::1]`) cannot be blocked, so a local program can register again under a new client id after a
block (residual risk 95); each new connection still needs a person's consent.

## The audit trail

Six kinds, none holding a handle, ticket, code, token or cookie:

| Kind | Actor | What it records |
| --- | --- | --- |
| `agent_client.added` | none (operator) | the client id and the name |
| `agent_client.blocked` | none (operator) | the client id or the host, and the number of grants revoked |
| `agent_client.unblocked` | none (operator) | the client id or the host |
| `agent.consent_granted` | the person | the grant, client, method, resource and permissions, and the company |
| `agent.consent_denied` | the person | the client and the resource |
| `agent.grant_revoked` | the person, a company admin, or none | the grant, the client and the reason (`person`, `admin`, `client_blocked`, `replaced`, `membership_ended`, `expired`, `idle`, and `ended`, recorded when an authorization code is redeemed a second time), and the company. A password change or reset and refresh-token reuse also end a grant, with no audit row: OpenIddict ends the authorization, and `AgentGrantPruner` then marks the grant `ended` without writing one |

A registration writes no row: anyone can make one, and the rows would fill the log. The client's own table row and the start log's
information line are the record.
