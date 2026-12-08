# ADR 0006 — Agent consent happens in the consumer app

- **Status:** Accepted
- **Date:** 2026-12-07
- **Deciders:** Alex (orchestrator, under the owner's mandate; the owner reviews afterwards)
- **Extends:** [ADR 0002](0002-headless-rest-api.md)

## Context

ADR 0002 keeps every screen in the consumer app: Auth-Core answers JSON and serves no page. [Spec 0023](../superpowers/specs/0023-mcp-authorization.md)
lets a person connect an AI agent (an MCP client) to a product. MCP authorization is OAuth 2.1: the agent opens a browser at an
authorization endpoint, a person approves, and the agent receives a code at its redirect URI. Someone must show the consent screen, and
the code must reach only the agent that started the flow.

## Decision

1. **The consent screen is the consumer app's (D56).** `GET /auth/oauth/authorize` checks the request, stores it for 10 minutes and
   answers `302` to the consent URL of configuration (`Auth:App:FrontendUrls:AgentConsent`) with an opaque request handle. The consumer
   app shows the request (`GET /auth/oauth/requests/{handle}`) and sends the person's decision (`approve` or `deny`). Auth-Core serves no
   page.
2. **The request is bound to the browser that started it and to the first account that reads it** (spec 0023, Decision 5). The
   authorization endpoint sets a cookie of its own for each request, `auth_ar_<label>`, scoped to `/auth/oauth`. The approval API refuses
   a call without that cookie, and a call from a second account (`request_not_yours`). A handle that leaks through a log, the history or
   a shared link cannot be approved elsewhere.
3. **The approval goes back through the authorization endpoint** (spec 0023, Decision 6). `approve` answers `redirect_to`: the issuer's
   own authorize address with the original parameters and a one-time ticket, `approval=`. The browser loads it, and OpenIddict issues
   the code, bound to the client, the redirect URI and the PKCE challenge it validated itself. No second, hand-written code issuer
   exists.
4. **No redirect to a client before a person decides** (spec 0023, Decision 7). Every error found before the decision, OpenIddict's own
   included, goes to the consent URL as `?error=<code>`. A self-registered client can register any `https` redirect URI, so an automatic
   error redirect would make Auth-Core an open redirector.

## Consequences

- A consumer app that wants agents builds one more screen; the notes sample's `/connect-agent` is the reference.
- An agent whose request is broken never hears the error: it waits on its listener until its own timeout, and the person reads the
  error on the consumer app's page.
- The approval needs the person's confirmation window (spec 0012), so script in the page cannot connect an agent silently outside it
  (residual risk 91 covers the window itself).
- The handle sits in a URL for up to 10 minutes (residual risk 94); without the browser cookie and the account it is useless.
