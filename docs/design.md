# Auth Service — MVP Brief

_Design document for Auth-Core. As of 2026-01-03. Author: Aleksander Torka._

## Goal and context

Build one reusable, self-hosted auth service in .NET that every future project
drops in instead of rebuilding login, tenancy, RBAC and token refresh.
`speech-to-mail` is the first consumer; the MVP ships at the end of a six-week
build.

- **Internal tool, not a product for sale.** The repo may be public as a
  portfolio piece, but there is no support, docs site or marketing.
- **Consumers are unrelated projects.** No SSO and no shared users between them.
- **Why it is worth it.** For `speech-to-mail` alone this would be overkill;
  reuse across projects pays for it.
- **Portfolio value comes from judgement,** not from "I wrote my own auth":
  standard tokens, a threat model, real tests and a real consumer in another
  language.

## Key decisions

Each consumer runs its own instance of a headless REST auth API, with standard
JWTs underneath, served from `/auth` on the consumer's own domain.

| Decision       | Choice                                                                                | Why                                                                        |
| -------------- | ------------------------------------------------------------------------------------ | -------------------------------------------------------------------------- |
| Deployment     | One instance per consumer project: own database, users and signing keys              | Physical isolation, independent upgrades, no realm dimension in code       |
| SSO            | None                                                                                  | Consumers are unrelated                                                     |
| Interface      | Headless REST API; each app owns its login screens                                    | Native UX with no redirects; acceptable because every client is first-party |
| Token engine   | OpenIddict issuing JWTs, JWKS for verification                                        | Rotation, revocation and key handling are not hand-rolled; any language can verify a JWT |
| Not `MapIdentityApi` | Rejected                                                                        | Its bearer tokens are an opaque .NET format that Python consumers cannot verify |
| Placement      | Reverse proxy at `/auth` on the consumer's domain                                     | Same origin: no CORS, no redirects, passkeys bind to the app's domain      |
| Token storage  | Refresh token in an `HttpOnly; Secure; SameSite=Strict; Path=/auth` cookie; access token in memory, 5–10 min | No tokens in localStorage and no separate BFF                              |
| Tenancy        | Organizations inside an instance; global users with memberships; an account can belong to several companies, a session is in one at a time (spec 0015, `POST /auth/switch`) | Schema is many-to-many from day one, so org switching was additive (spec 0015) |
| Authorization  | RBAC: a per-app permission catalog, roles map to permissions, permissions travel in the access token | Resource-level checks ("is this my draft?") stay in the consumer           |
| Configuration  | `auth.yaml` manifest in the consumer's repo, applied idempotently                    | Config as code, reviewable in PRs                                          |
| Stack          | .NET 10 LTS, ASP.NET Core Identity, OpenIddict, EF Core, PostgreSQL                   | OpenIddict is Apache 2.0; Identity handles passwords and lockout           |

## Tech stack and dependencies

The service runs on .NET 10 LTS with OpenIddict 7 and PostgreSQL, and needs about
five third-party runtime packages; everything else ships with the framework.
Every dependency must have a permissive license (MIT, Apache 2.0, BSD) and active
maintenance. Versions are pinned in `Directory.Packages.props` at bootstrap.

**Auth service**

| Area                | Choice                                                          | Why                                                              |
| ------------------- | -------------------------------------------------------------- | --------------------------------------------------------------- |
| Runtime             | .NET 10 LTS, C# 14, ASP.NET Core Minimal APIs                  | LTS support until Nov 2028; minimal APIs fit a small REST surface |
| Users and passwords | `Microsoft.AspNetCore.Identity.EntityFrameworkCore`           | Password hashing, lockout, email and reset tokens; passkeys later |
| Token engine        | `OpenIddict.AspNetCore` + `OpenIddict.EntityFrameworkCore` 7.x | Password and refresh flows, rotation, revocation, JWKS; Apache 2.0 |
| Database            | PostgreSQL 16, `Npgsql.EntityFrameworkCore.PostgreSQL` 10.x, EF Core 10 | Same Postgres as speech-to-mail, separate `auth` database        |
| Key storage         | `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore`     | Identity's email and reset tokens survive restarts and replicas (not used: spec 0004, Decision 4 stores link tokens instead) |
| Validation          | Built-in minimal API validation (.NET 10)                     | No FluentValidation needed for a handful of DTOs                 |
| Rate limiting       | Built-in `Microsoft.AspNetCore.RateLimiting`                  | Per-IP and per-account limits on login, forgot and reset        |
| Email               | `MailKit`; Mailpit in dev and tests                          | Microsoft's recommended SMTP client; templates as `.resx` for PL/EN |
| Manifest            | `YamlDotNet`                                                   | Parses `auth.yaml`                                              |
| Admin CLI           | Eight hand-parsed subcommands of the same binary (no library; spec 0005) | One image: `auth-server admin create-org ...`        |
| API docs            | Built-in `Microsoft.AspNetCore.OpenApi` + `Scalar.AspNetCore` (dev only) | OpenAPI document for typed clients later                        |
| Logging and health  | Built-in `ILogger` (JSON console), built-in health checks     | OpenTelemetry comes after the MVP                              |
| Container           | `mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled@sha256:48e51f2f6798897be7ac4e775c049ed8fe60d3190f637e1f9c9dc7513efa659c` chiseled image, non-root (pinned by digest in the Dockerfile) | Small image, no shell, smaller attack surface                  |

**Tests and tooling**

| Area           | Choice                                                                                   |
| -------------- | ---------------------------------------------------------------------------------------- |
| Test framework | xUnit v3, `Microsoft.AspNetCore.Mvc.Testing` (WebApplicationFactory)                      |
| Integration    | `Testcontainers.PostgreSql`, Mailpit through a generic Testcontainers container           |
| Assertions     | Plain xUnit asserts, no extra dependency                                                  |
| Code quality   | `Nullable` enabled, `TreatWarningsAsErrors`, `AnalysisLevel` latest-recommended, `dotnet format` in CI |
| CI             | GitHub Actions: build and test, CodeQL (C#, Python), gitleaks, Dependabot, image to GHCR on tag |

**Consumers (speech-to-mail)**

| Area             | Choice                                                                          | Why                                              |
| ---------------- | ------------------------------------------------------------------------------ | ------------------------------------------------ |
| Python backend   | `PyJWT[crypto]` 2.x with `PyJWKClient`, on Python 3.12 and FastAPI 0.115        | Verifies RS256 JWTs with a cached JWKS; one new dependency |
| Angular frontend | No new dependency: `HttpClient` interceptor, route guard, signals, reactive forms on Angular 19 | Headless API means no OIDC client library         |
| E2E              | Playwright                                                                      | Already available in the environment             |
| Reverse proxy    | Caddy 2                                                                         | Short config for `/api` and `/auth`; `tls internal` for local HTTPS in dev |

**Deliberately not used:** Duende IdentityServer (commercial license),
`MapIdentityApi` (opaque tokens), MediatR, AutoMapper and FluentAssertions 8+
(moved to commercial licenses in 2025), Serilog and Newtonsoft.Json (the
framework covers both).

**Configuration gotchas to settle in week 1:**

- Call `DisableAccessTokenEncryption()`: OpenIddict encrypts access tokens by
  default, which Python cannot read.
- OpenIddict 7 rejects unregistered audiences, so call
  `RegisterAudiences("speech-to-mail-api")` from the manifest.
- Load signing keys from a mounted secret; development certificates are for local
  runs only.
- Persist Data Protection keys to the database, or email and reset links break on
  restart. (Superseded by spec 0004, Decision 4: link tokens are stored, not Data
  Protection tokens.)

## MVP scope

The MVP is done when a second company can use `speech-to-mail` with its own users
and roles. Estimated effort is about 32 focused days before AI-assisted speed-up.

| Area             | In the MVP                                                                                 | Later                                              |
| ---------------- | ----------------------------------------------------------------------------------------- | ------------------------------------------------- |
| Accounts         | Email and password, email verification, password reset, lockout                           | TOTP, passkeys, recovery codes, breached-password check |
| Login providers  | Password only                                                                              | Google, Microsoft, GitHub with account linking    |
| Tokens           | JWT access token, refresh rotation with reuse detection, logout with revocation, JWKS, persisted signing keys | Automated key rotation                            |
| Tenancy          | Organizations, memberships, email invites, `org_id` claim, one org per user (several per account since spec 0015) | Self-service org signup                           |
| RBAC             | Permissions and roles from the manifest, role per membership, `permissions` in the token   | Admin UI for roles                               |
| Admin            | CLI: create org, invite owner, assign role                                                 | Admin panel, session and device management        |
| Consumers        | Python FastAPI package; Angular screens, interceptor and guard inside speech-to-mail       | NuGet SDK, npm package, generated clients          |
| Security and ops | Rate limiting, security headers, basic audit log, threat model, Docker image, health checks | OpenTelemetry, full audit log, OpenID conformance suite |

**Never in scope:** SAML, SCIM, LDAP, multi-realm mode, fine-grained resource
permissions (ReBAC), custom crypto or custom token formats.

**Deferred within the MVP (tracked, must be built later):** trusted
reverse-proxy real-client-IP resolution (`ForwardedHeaders` + `KnownNetworks`)
and the **per-IP rate limiting** that depends on it. Until these land, abuse
resistance is **per-identifier lockout only** (spec 0003), which does not
throttle distributed / multi-IP attacks and leaves a targeted account-lockout
DoS open. See
[`docs/superpowers/specs/0003-lockout-and-abuse-resistance.md`](superpowers/specs/0003-lockout-and-abuse-resistance.md)
→ "Deferred / follow-ups".

*As built (spec 0008):* the per-IP rate limiting and the trusted-proxy rule were built in week 6 with Auth-Core's own
sliding-window limiter, not the framework's; the security headers, the basic audit log and the threat model of the
"Security and ops" row are in too.

## Architecture and contracts

The browser sees one origin; the reverse proxy splits `/api` to the consumer
backend and `/auth` to the auth service, and the backend verifies tokens offline
via a cached JWKS. The browser only ever talks to `app.example.com`; the backend
contacts the auth service only to refresh its JWKS cache, never per request.
The one exception is an API key of [spec 0020](superpowers/specs/0020-api-keys-for-programs.md): the backend
asks Auth-Core about a key at most once per 30 seconds ([ADR 0005](adr/0005-api-keys-verified-by-introspection.md)).

```
Browser ──> app.example.com (Caddy)
                 ├── /api  ──> consumer backend (verifies JWT via cached JWKS)
                 └── /auth ──> Auth-Core (issues JWTs, serves JWKS)
```

**Access token claims** (the stable contract every consumer relies on; changes
follow semver):

```json
{
  "iss": "https://app.example.com/auth",
  "aud": "speech-to-mail-api",
  "sub": "user id",
  "org_id": "organization id",
  "roles": ["worker"],
  "permissions": ["drafts:read", "drafts:accept"],
  "exp": 1700000600
}
```

**Endpoint sketch:**

```
POST /auth/login             {email, password} -> {status: "authenticated", access_token}
                                                | {status: "mfa_required", challenge}   (later)
POST /auth/refresh           (cookie) -> {access_token}
POST /auth/logout
POST /auth/password/forgot   -> always 202 (no user enumeration)
POST /auth/password/reset    {token, new_password}
POST /auth/invites/accept    {token, password}
POST /auth/email/verify      {token}
GET  /auth/me                -> {sub, org_id, roles, permissions}
POST /auth/orgs/{id}/invites (requires members:manage)
GET  /auth/.well-known/jwks.json
```

Links in emails point to the consumer's frontend (from the manifest), for example
`app.example.com/reset?token=...`; the frontend then calls the API. The API is
described in OpenAPI, so typed clients can be generated.

**Manifest example** (lives in the consumer's repo):

```yaml
app:
  name: speech-to-mail
  locale: pl
  frontend_urls:
    reset_password: https://app.example.com/reset
    accept_invite: https://app.example.com/invite
    verify_email: https://app.example.com/verify
clients:
  - id: speech-to-mail-web
    audience: speech-to-mail-api
tenancy:
  signup: invite-only
permissions: [drafts:read, drafts:accept, formats:manage, members:manage]
roles:
  owner:  ["*"]
  worker: [drafts:read, drafts:accept]
providers: [password]
```

## First consumer: speech-to-mail

`speech-to-mail` adopts the service behind an `AUTH_MODE=none|oidc` switch, so the
current single-company demo keeps working unchanged.

- **Backend (FastAPI):** a dependency that verifies the JWT against the cached
  JWKS, plus `require_permission("drafts:accept")` on endpoints; `org_id` added to
  tenant-owned tables such as `recordings`.
- **Frontend (Angular PWA):** login, password reset, invite acceptance and email
  verification screens in Polish; an HTTP interceptor; a route guard; a silent
  `/auth/refresh` on PWA start.
- **Compose:** an `auth` service with its own database on the existing Postgres,
  and the reverse proxy routing `/auth`.
- **Outside the auth service:** moving per-company config (format, IMAP
  credentials, signature) from env vars to the database. About 5–8 days, tracked
  as stretch.
- **Process:** multi-tenancy is listed under "Out of scope" in speech-to-mail's
  `docs/mvp/spec-v0.md`, so adopting it needs a recorded decision in `docs/mvp/`
  first.

## Timeline: six weeks

Six weeks at 15–20 hours a week, about 100 hours in total, with agents doing most
of the implementation. It fits only at about 20 h/week or with the stretch items
cut. The consumer work starts in week 4, so a real-phone test lands two weeks
before release.

- **Week 1: foundation.** Milestone: `curl` logs in and gets a JWT that verifies
  via JWKS.
  - Design doc and ADRs: headless REST, instance per project, OpenIddict, token contract
  - Repo skeleton: .NET 10, EF Core with Postgres, Docker, CI, Testcontainers
  - OpenIddict with a custom `POST /auth/login` issuing JWTs, JWKS, persisted signing keys
- **Week 2: account lifecycle.** Milestone: the full account lifecycle is covered
  by integration tests.
  - `/auth/refresh` with rotation and reuse detection in an HttpOnly cookie; `/auth/logout` with revocation
  - Lockout, rate limiting, uniform responses with no user enumeration
  - SMTP and templates: email verification, password forgot and reset
  - OpenAPI description
- **Week 3: tenancy and RBAC.** Milestone: invite, accept, then a token carrying
  `org_id` and permissions.
  - Organizations, memberships, invites linking to the consumer's frontend, `org_id` claim
  - Manifest loader for clients, permissions and roles; `permissions` in the access token
  - Admin CLI: create org, invite owner, assign role
- **Week 4: first consumer, backend.** Milestone: the speech-to-mail API accepts
  only valid tokens with the right permission.
  - Python package: FastAPI dependency, JWKS cache, `require_permission`
  - speech-to-mail: `AUTH_MODE` switch, `org_id` on tables, `/auth` proxy in compose
  - First test on a real phone (cookies, proxy, iOS PWA)
  - *As built (spec 0006):* slice 6 built the Python package and a sample product inside Auth-Core instead of changing
    speech-to-mail (Decision 2); the real-phone test moved to the frontend slice (Decision 4).
- **Week 5: first consumer, frontend.** Milestone: login on a phone works end to
  end.
  - Angular screens in Polish: login, reset, invite acceptance, verification
  - Interceptor, guard, silent refresh on PWA start
  - Playwright end-to-end tests
  - *As built (spec 0007):* the frontend is a sample in this repository (`samples/notes-web`), in English, on Angular 21 and a plain
    web page, not a PWA (Decisions 1, 2, 5 and 6); the real-phone test moved to the first deployment (Decision 3).
- **Week 6: hardening and release.** Milestone: `v0.1.0` tagged.
  - Threat model (STRIDE), security headers, basic audit log
  - Key rotation plan, backup runbook, README
  - Tag `v0.1.0`, image published to GHCR
  - *As built (spec 0008):* released without CI (Decision 1); the audit log, company deletion, a production compose
    file with a database role of its own for Auth-Core (Decision 14) and the limiter's cap (Decision 16) were added; the
    threat model, the runbooks and the deployment guide are under `docs/`.
  - Buffer for slips

**Stretch, cut first:** per-company config in the speech-to-mail database; full
audit log; extracting the Angular screens into a shared package.

## Risks

The biggest risk is the time budget; every other risk has a cheap early test.

| Risk                                                          | Mitigation                                                                    |
| ------------------------------------------------------------ | ----------------------------------------------------------------------------- |
| 100 hours does not fit into 15 h/week                        | Cut the stretch items first; keep the weekly milestone, not the task list      |
| OpenIddict learning curve, especially the custom login endpoint | Spike on the first weekend of week 1; fall back to the standard password grant if it stalls |
| Cookies, reverse proxy and iOS PWA behave differently on a phone | Test on a real phone in week 4, not week 5                                    |
| Email lands in spam                                          | Local SMTP catcher (for example Mailpit) until week 6, real SMTP only then      |
| Scope creep toward the full product                          | Anything not in the MVP table goes to "Beyond MVP" and waits for a consumer that needs it |

## Beyond MVP

The full internal product adds about 70 focused days (55 plus a 30% buffer),
roughly 100 days including the MVP; each item is built only when a consumer needs
it.

| Item                                                                  | Effort (days) |
| --------------------------------------------------------------------- | ------------- |
| Admin panel: orgs, users, roles, sessions, audit viewer               | 10            |
| Connected accounts, e.g. Gmail OAuth for speech-to-mail               | 9             |
| Hosted OIDC login module (optional; third-party tools + conformance)  | 5–6           |
| Passkeys, TOTP, recovery codes                                        | 5             |
| SDKs: NuGet, npm, extracted Python package                            | 5             |
| OpenTelemetry, automated key rotation, upgrade and migration tests    | 5             |
| Social login (Google, Microsoft, GitHub) with account linking         | 4             |
| Session and device management, full audit log                         | 4             |
| OpenID conformance suite in CI                                        | 3             |
| ADRs, full threat model, runbook                                      | 3             |
| Self-service org signup mode                                          | 2             |
| Breached-password check, stronger rate limiting                       | 2             |

## Phase 2: sign-up and social login

_Planned 2026-03-28, after `v0.1.0`._ Two items of the table above move in, because the next products are sold to
companies that should be able to start on their own: **self-service org signup** and **social login (Google,
Microsoft, GitHub) with account linking**. Milestone of the phase: `v0.2.0` tagged — a visitor creates a company
with an email address or with a Google, Microsoft or GitHub account, and a person who already has an account links
a provider to it.

**What the end user sees.**

- **Sign-up.** The product's sign-up screen asks for an email address and a company name and always answers "check
  your inbox". A new address gets a link; the link opens the product's screen where the person chooses a password
  (twice) and confirms the company's name; the company is then created, the person is its first admin and is
  signed in. An address that already has an account gets a mail that says so instead. An unused link expires and
  leaves nothing behind.
- **Sign-up as a private person.** When the product allows it, the sign-up screen asks "organization or private
  person". A private person gives only an email address, chooses a password (twice) at the link and is signed in. They
  use the product alone, with the features of a company member unless the product decides otherwise; nobody can join
  them.
- **Deleting one's own account.** A private person deletes their account with their password, after the product has
  deleted their data; the address is then free for a new sign-up. A company account is deleted by the company's admins.
- **An invitation to an address that has an account.** The inviter sees nothing different. The mail tells the invited
  person that their account joins the company and keeps everything it has; accepting adds the company and nothing
  else changes: the password, the private space, the other companies and the open sessions stay. A person who wants the
  private space gone can still ask for the move (`leave_private_account: true`), which the sample no longer offers. A
  member of another company accepts the same way.
- **No account without a space.** A person who is removed from a company, or whose company is deleted, loses their
  account when that was their last space (spec 0015: a person who belongs to another company keeps the account); the
  address is then free to be invited again or to sign up.
- **"Continue with Google / Microsoft / GitHub".** The person signs in at the provider and comes back to the
  product. A provider already linked signs them in. A provider account whose email matches an existing account
  asks for that account's password once, then links. A new person names their company (when sign-up is on) and is
  signed in. An invitation can be accepted with a provider too.
- **Linked logins.** A settings screen lists the linked providers; a provider can be linked or unlinked, but never
  the last way to sign in. A person who signed up with a provider can set a password through "forgot password".

**Rules that hold across the phase.**

- Sign-up is off unless the product's manifest turns it on; a product that does not turn it on sees no change.
- Auth-Core stays headless (ADR 0002): it has no login pages of its own. The only redirects are the round trip to
  the provider and back, and they land on the product's own screens.
- The provider's answer comes back to Auth-Core, not to the browser's code: provider secrets never reach the
  browser, and the return addresses come from configuration only.
- No user enumeration: a sign-up answers the same for every address.
- Access tokens gain only `org_kind` (spec 0010): a backend that verifies tokens today needs no change.

**Slices.** Each slice ships its backend, the screens of `samples/notes-web` and its end-to-end tests.

| Slice | Content                                                                                                  | Milestone                                                        |
| ----- | -------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------- |
| 0009 (done) | Self-service sign-up: request, mail, completion, expiry, manifest switch; sample screens           | A visitor creates a company by mail and signs in                 |
| 0010 (done) | Private accounts: sign-up as a private person, the `org_kind` claim, deleting one's own account, accounts never left without a space; sample screens | A private person signs up, works alone and deletes their account |
| 0011  | Google and Microsoft: the provider round trip, sign-in, linking with the password, sign-up and invitations through a provider, accounts without a password ("forgot password" sets one), deletion confirmed with the provider; sample buttons and screens | "Continue with Google" works end to end against a test provider |
| 0012  | GitHub; listing, linking and unlinking providers; the full settings of an account without a password; sample settings screen | A person manages their linked logins                             |
| 0013  | Threat model, guides and runbooks for the new flows; release                                             | `v0.2.0` tagged                                                  |

*As built (spec 0009):* built as described above. Sign-up needs the manifest key and `AUTH_FRONTEND_SIGNUP_URL`; without the
address it stays off and health says `Degraded`. `GET /auth/options` tells a product's screens whether to offer it. An address
typed in a look-alike spelling never takes over an account or an earlier link; what remains is in the threat model (risk 47).

*Spec 0010:* a private person signs up with an email address only and works in a hidden one-person space; the access token says
`org_kind`. A private person deletes their own account (`DELETE /auth/account`) after the product has deleted its data; an invitation moved a
private person's account only on purpose (spec 0017: an invitation now only adds the company, and the move stays a request of its own); an account that loses its only space is deleted (a removal, a company deletion, once
at upgrade; since spec 0015 only when it has no other space). The comeback of spec 0009, Amendment 3, was removed before any release.

*As built (spec 0010):* built as described above. Private sign-up needs `private.signup: self-service` in the manifest and the
same completion address as company sign-up; `GET /auth/options` tells a product's screens which of the two to offer. One
routine deletes an account, whoever causes it, and a sign-in cannot write a session for an account that is being deleted. The
product deletes its own data before it calls `DELETE /auth/account`; what remains (a wrong password after that, the data of a
space that moved to a company, the audit rows and the backups) is in the threat model (risks 48 to 51).

*As built (spec 0011):* "Continue with Google" and "Continue with Microsoft" through OpenIddict's client at the version of the server. The manifest
lists the providers and the environment holds their keys; the round trip comes back to Auth-Core, which hands the product's return screen a
single-use ticket in the fragment, bound to the browser by the cookie `auth_pt`. An identity that is linked signs in; an existing account
links with its password once; a new person finishes an account without a password, and "forgot password" sets one; an invitation can be
accepted with a provider; a private person without a password confirms a deletion with the provider. The tests run the real web-provider
registrations against a fake provider (`tests/Auth.FakeOidc`); what remains is in the threat model (risks 52 to 61).

*Spec 0012:* GitHub is the third provider (an OAuth App: the code flow with PKCE, `GET /user` and `/user/emails` read and the token revoked
at once, the decimal `id` as the identity, the primary verified address only). A settings screen manages one's own logins: a five-minute
confirmation window bound to the session of the device (the refresh cookie names it), connect and disconnect (never the last way in; a
disconnect signs the other devices out and renews this one; since spec 0021 the window also covers creating an API key), the password changed against the current one, and three notice mails without a
link. `DELETE /auth/org` takes a provider confirmation. With it the phase's milestone is complete for the three providers.

*As built (spec 0015, the first of three slices, 0015 to 0017, for "multiple orgs per user with org switching"; 0015 to 0017 are built):* one account belongs to several companies (and at most one personal space) and moves between them without signing in again.
`GET /auth/orgs` lists the person's spaces and `POST /auth/switch` moves the device to another one with the refresh cookie alone; every
session works in one company, the access token still names exactly one, and a sign-in lands in the company used last. A removal or a company
deletion deletes an account only when it loses its last space. The sample has a company picker. A second membership comes from `POST /auth/orgs`
(spec 0016: a signed-in person creates another company), from an invitation to an account that exists (spec 0017) and from the development
seed (`Auth:DevSeed:SecondOrgName`). What remains is in the threat model (risks 62 to 65).

*As built (spec 0016, the second slice):* a signed-in person creates another company with `POST /auth/orgs` (off until the manifest says
`org_creation: self-service`; `GET /auth/options` tells the product's screens). The creator is its first admin; the session does not move, so
the frontend calls `POST /auth/switch`. One account holds at most `Auth:Tenancy:MaxCompaniesPerAccount` companies (20 by default), judged under
the address lock. An account that is still in a company cannot delete itself (`403 company_member`). The sample has "New company...". What
remains is in the threat model (risks 66 and 67).

*As built (spec 0017, the third slice):* an invitation to an address that has an account of any kind adds the company to that account, with no
password and nothing lost: the other memberships, the personal space, the password, the linked providers and the sessions stay, and the company
is in `GET /auth/orgs` at once. The preview says `has_account` and `org_id`; `409 already_member` means a member of the invited company only;
`409 private_account_exists` is no longer answered, and `leave_private_account: true` stays as the request for the move. Through a provider an
account joins when the identity is one of its logins, and `409 already_registered` otherwise. The mail names the application and the company and
says the account joins. The sample has one button and moves a signed-in invited person into the company. What remains is in the threat model
(risks 68 to 70).

**Still out:** connected accounts (a product acting on a person's mailbox), a hosted login page, and any provider beyond the three.

## Repo bootstrap

Start the repo private and flip it to public when ready; history, PRs and CI runs
are all kept with their real dates.

```
auth-service/
  src/Auth.Server/              ASP.NET Core host, endpoints, OpenIddict
  src/Auth.Core/                users, orgs, memberships, roles, permissions
  src/Auth.Infrastructure/      EF Core, migrations, SMTP, manifest loader
  src/Auth.Cli/                 admin CLI
  tests/Auth.IntegrationTests/  WebApplicationFactory + Testcontainers
  clients/python/               FastAPI package
  docs/adr/  docs/threat-model.md
  deploy/docker-compose.example.yml
  auth.example.yaml
```

- Create a private repo and connect it to a session
- Commit this brief as `docs/design.md`, plus ADRs 0001–0004 (instance per
  project, headless REST, OpenIddict with JWT, same-origin cookie refresh)
- CI: build, tests, container image pushed to GHCR on tag
- Ruleset on `main` with required checks
- Secrets only in `.env` (git-ignored) and GitHub Secrets; `gitleaks` in CI
- Milestones for weeks 1–6 with one issue per task above
- Record the multi-tenancy decision in speech-to-mail's `docs/mvp/`
