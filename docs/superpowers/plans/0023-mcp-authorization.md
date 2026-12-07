# MCP authorization: implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:subagent-driven-development (one implementer per task, in the order of the table
> below). Every task is test-first: write the tests of the task, run them and see them fail for the reason given, then write the code. Steps
> use checkbox (`- [ ]`) syntax for tracking.

- **Plan:** 0023
- **Date:** 2026-12-07
- **Author:** Alex
- **Spec:** [0023 MCP authorization](../specs/0023-mcp-authorization.md). The spec wins over this plan: where they differ, stop and report.
- **Based on:** `a77e842` (`sprint/ai-integration`). The build starts only after plan 0022's build is merged into the sprint branch. Plan
  0022 adds `docs_url` to every JSON error answer through `ErrorCatalog` and `ApiResults`, an OpenIddict response handler that adds
  `docs_url` on the nine JSON token paths, and the committed snapshot `docs/api/openapi.json` guarded by `OpenApiSnapshotTests` (a
  `Production` host with `deploy/auth.yaml`). This plan therefore: gives every new JSON-API error code an `ErrorCatalog` entry and an
  `errors.md` section in the task that first answers it; leaves `/auth/oauth/token` and the other OAuth endpoints without `docs_url`
  (spec 0022, B1); and runs `OpenApiSnapshotTests` in every task that changes the OpenAPI document, regenerating the snapshot with
  `scripts/openapi-snapshot.sh` only when it differs. `deploy/auth.yaml` gains no `mcp` block, so the snapshot is expected to stay as it is.
- **Acceptance map:** [0023-acceptance-map.md](0023-acceptance-map.md)
- **Branch:** `feat/0023-mcp-authorization`, cut from `sprint/ai-integration` after 0022 merged; one PR into `sprint/ai-integration`.
- **Spec/code mismatches found while planning.** Each carries this plan's ruling in brackets. The orchestrator confirmed every ruling on
  07.12, after review 1. No task diverges from the spec silently: where a ruling below applies, the task says so.
  - **M1. Health body.** Criterion 4 says "Health says `Degraded` with the entry `mcp` naming the key". `/auth/health` answers the plain
    text `Degraded` (no entries; `HealthMethodsTests` pins it). [The check is registered as `mcp`, and its description names the key.
    `McpConfigTests` asserts the HTTP body `Degraded` and reads the entry and its description from `HealthCheckService` in the test host.
    The public body does not change.] (confirmed by the orchestrator, 07.12)
  - **M2. The company lock refuses a personal space.** `CompanyLock.AcquireAsync` locks only rows of kind `Organization`
    (`CompanyLock.cs:22-25`) and returns `false` for a personal space. Decision 14 lets a person consent in their personal space, and the
    approval and the code issuance take "the company lock". [A new `CompanyLock.AcquireSpaceAsync(db, companyId, ct)` locks the row of
    either kind. Only the approval API and the code issuance use it. No existing caller changes.] (confirmed by the orchestrator, 07.12)
  - **M3. OpenIddict 7.7.1 validates `resource` itself.** The package has `Authentication.ValidateResources`,
    `Authentication.ValidateResourcePermissions`, `Exchange.ValidateResources` and `Exchange.ValidateResourcePermissions`. They refuse
    a resource that is not registered with `RegisterResources` or not in the application's permissions, and they compare exactly, so
    `HTTP://LOCALHOST:8088/mcp` (criterion 12) would be refused. [The builder calls `DisableResourceValidation()` and
    `IgnoreResourcePermissions()`. This spec's own handlers check and normalize `resource` at both endpoints, as the spec requires
    anyway. Task 4 probes that the password grant is unaffected.] (confirmed by the orchestrator, 07.12)
  - **M4. Test values.** The test host's issuer is `http://localhost:8080/auth` and its catalog is `reports:read`, `reports:approve`,
    `templates:manage`. [Tests use resource `http://localhost:8080/mcp` (and `http://localhost:8080/mcp-b` for criterion 19), consent
    URL `http://localhost:8080/connect-agent`, and `reports:read`/`reports:approve` where the spec says `notes:read`/`notes:write`. The
    test host runs in `Development`, so `http` resources are accepted there.] (confirmed by the orchestrator, 07.12)
  - **M5. The OAuth shape of `429`.** The spec asks for "the shape of the endpoint" on the OAuth paths but names no code.
    [`{"error":"too_many_attempts","error_description":"Too many requests. Retry after the number of seconds in Retry-After."}` with
    `Retry-After`, on `/auth/oauth/authorize`, `/auth/oauth/token`, `/auth/oauth/register` and the three metadata paths. The JSON API
    paths keep `TooManyRequestsResult` (with 0022's `docs_url`).] (confirmed by the orchestrator, 07.12)
  - **M6. Binding before the first `GET`.** The request "binds to the account of the first successful `GET`". A consumer app that calls
    `approve` or `deny` without a `GET` would find no bound account. [`approve` and `deny` bind an unbound request to the caller by the
    same conditional update as the `GET`, then go on; a bound request answers `403 request_not_yours` to another account.] (confirmed by
    the orchestrator, 07.12)
  - **M7. Criterion 2's "existing suites run once with the feature on".** The spec does not say how. [`AuthAppFactory` reads the
    environment variable `AUTH_TESTS_MCP`. With the value `on`, every host it builds appends `mcp: {enabled: true}` to its manifest file
    and sets the resource and consent keys. Task 22 runs the login, refresh, switch, logout, sign-up and provider classes once with it.
    No existing test changes.] (confirmed by the orchestrator, 07.12)
  - **M8. Foreign keys the Storage section leaves out.** `AgentGrants.UserId` and `PendingAgentRequests.UserId` have no stated foreign key,
    while the revocation table says account deletion deletes the grant rows. `AgentGrants.ApplicationId` is `restrict`, while the pruner
    deletes a client whose grants all ended long ago. [`AgentGrants.UserId` and `PendingAgentRequests.UserId` cascade from
    `AspNetUsers`. The pruner deletes a client's ended grant rows (and their authorizations) in the same transaction, before the client,
    so `restrict` never fires for it. Per client, that transaction first locks the `AgentClients` row `FOR UPDATE` (spec 0023 → Lock
    order: the client row, then the grant rows), then decides the deletion rule again under the lock, and deletes only if it still
    holds; Task 17's `AgentClientPrunerRaceTests` pins the race. "Never redeemed" is `RegisteredFrom IS NOT NULL`, the spec's own
    marker, not the absence of grant rows, which `TokenPruner` removes by cascade 14 days after they end.] (confirmed by the
    orchestrator, 07.12)
  - **M9. A consent URL that breaks the frontend-URL rules.** `MailSettingsLoader.OptionalFrontendUrl` throws, which stops the start. The
    spec says a broken consent URL leaves Auth-Core started with the feature off. [`McpSettings.Load` catches that exception for this one
    key and records the key as the problem. The message, which names only the key and the rule, goes to the start warning.] (confirmed by
    the orchestrator, 07.12)
  - **M10. Test class name.** Criterion 26 names the unit guard `RatePoliciesTests`; the existing unit class is `RatePolicyTests`.
    [A new class `RatePoliciesTests` holds the cases of this spec. `RatePolicyTests` keeps its name; Task 8 changes one of its
    assertions, `The_names_and_defaults_are_those_of_the_contract`, from five names and permits to six, because it enumerates the whole
    enum.] (confirmed by the orchestrator, 07.12)
  - **M11. The status of `permission_not_held` at approve.** The approval API section says `400 permission_not_held`. The code's
    `TenancyErrors.StatusOf` maps `permission_not_held` to `403`, and spec 0021 answers it with `403`. A code with two statuses breaks
    0022's `ErrorCatalog`. [The approval API answers `403 permission_not_held`, as every other endpoint does.] (confirmed by the
    orchestrator, 07.12)
  - **M12. OAuth error codes in OpenAPI and 0022's catalog.** The register endpoint's `invalid_redirect_uri`, `invalid_client_metadata`
    and `temporarily_unavailable` answers are OAuth-shaped (`{error, error_description}`), but 0022's `ErrorCatalogTests` requires every
    code declared in the OpenAPI document to be in `ErrorCatalog`. [A new `ProducesOAuthError(status, codes)` documents
    `OAuthErrorBody` and adds `ErrorCodesMetadata`. `ErrorCatalog` gains `invalid_redirect_uri` [400], `invalid_client_metadata` [400],
    `request_not_yours` [403], and `503` for `temporarily_unavailable` if 0022 does not list it. `errors.md` gets one section per new code;
    the OAuth codes' sections say the OAuth endpoints answer without `docs_url`.] (confirmed by the orchestrator, 07.12)
  - **M13. The Disconnect confirmation.** The spec's agents screen puts Disconnect behind `ConfirmDialog`, which is spec 0012's password
    dialog. Taking access away grants nothing, and `DELETE /auth/account/agents/{id}` needs no confirmation window. [An inline
    confirmation in the row, as on the keys screen; no password.] (confirmed by the orchestrator, 07.12)
  - **M14. A hand-written `/mcp`, no MCP SDK.** The spec does not name the library of the sample's `/mcp`. The `mcp` package would add a
    large tree to the hashed `samples/notes-api/requirements-image.txt`, and the tests pin every header. [A hand-written endpoint that
    serves 2026-07-28 and the legacy 2025-11-25 and 2025-06-18 without a session, so the MCP Inspector of either era connects. Task 19
    Step 1 probes `pip index versions mcp` and the 2026-07-28 schema before writing it.] (confirmed by the orchestrator, 07.12)
  - **M15. FastAPI reads a defaulted dependency parameter from the query string.** Adding `allow_agents: bool = False` to
    `current_caller` would let a caller send `?allow_agents=true`. [`current_caller` stays unchanged. A factory
    `caller(allow_keys=False, allow_agents=False)` and `require_permission(..., allow_agents=...)` decide at build time. A test proves
    that `?allow_agents=true` gives `401`.] (confirmed by the orchestrator, 07.12)
  - **M16. Provider-only confirmation on the consent screen.** Approval needs the confirmation window, and a person without a password
    confirms through a provider, which leaves the page. [A `confirm_agent` re-authentication target. The handle is kept in
    `sessionStorage` under `notes-web.agent-request` for 10 minutes; the provider return confirms and goes back to
    `/connect-agent?request=`.] (confirmed by the orchestrator, 07.12)
  - **M17. The provider sign-in drops `returnUrl`.** A person who is signed out on the consent screen and signs in with a provider lands on
    the home page and loses the request. [`rememberReturnUrl` and `takeReturnUrl` keep the address in `sessionStorage` under
    `notes-web.return-url` for 10 minutes, through `safeReturnUrl`. `ProviderButtons` gains a `returnUrl` input; `exchange()` uses it
    when it has no other target.] (confirmed by the orchestrator, 07.12)

## Goal

A product that turns on `mcp.enabled` lets any MCP client that follows MCP authorization 2026-07-28 find Auth-Core's metadata, register
itself, send the person to the consumer app's consent screen, and exchange a PKCE-bound code for an access token whose audience is one MCP
server; the person and company admins list and disconnect agents; with the feature off nothing changes, byte for byte.

## Architecture

The manifest's `mcp` block and the configuration (`Auth:Mcp:Resources`, `Auth:App:FrontendUrls:AgentConsent`) together decide
`McpFeature.Enabled`, read once at start. OpenIddict gains an authorization endpoint (passthrough), the form token path
`/auth/oauth/token` (passthrough, beside the JSON paths) and three configuration paths. Because OpenIddict claims its paths before the
manifest is read, three switch handlers call `SkipRequest()` while the feature is off, and `Program.cs` maps the other endpoints only
while it is on. The new code lives in `src/Auth.Server/Agents/`: registration (`AgentClientStore`, `ClientMetadataResolver` with an
SSRF-safe `HttpClient`), the authorization endpoint (three OpenIddict handlers that keep every pre-decision error on the consent URL, and
`AuthorizeEndpoint` for the hand-off and the second arrival), the approval API, the token endpoint (`AgentTokenEndpoint` with
`AgentSignInResult`, one transaction), lists, revocation and `AgentGrantPruner`. Storage is one migration with four tables.

## Tech Stack

.NET 10 minimal APIs, OpenIddict 7.7.1 (server, validation, EF Core stores), EF Core with Npgsql; xUnit v3 with Testcontainers and
`FakeTimeProvider`; Python 3.12 with FastAPI and PyJWT, a hand-written MCP endpoint (M14); Angular (signals, standalone components) with vitest and
Playwright; bash with `curl` for the end-to-end script.

## Global Constraints

- Implementers never commit, push, merge or tag. The orchestrator commits each task as Alex, real dates, no trailers.
- A test that exists today is changed, never deleted. Every change of an existing test is named in its task.
- Teeth: each new test class names the code change that turns it red ("Teeth"). The implementer makes that change, sees the named test
  fail, and restores the code.
- Line endings: C#, TypeScript and Markdown are CRLF; keep each file's existing endings. Every pattern of `.gitattributes` is LF (read
  the file at the start of each task; today among them `*.sh`, `*.py`, `*.ini`, `*.txt`, `*.toml`, `*.yml`, `*.yaml`, `Caddyfile`,
  `Dockerfile` and `docs/api/*.json`), so a regenerated `docs/api/openapi.json` or an edited `requirements*.txt` stays LF. Never `sed -i`;
  edit with the editor tools or `python`. A C# raw string literal takes the line endings of its source file: a test that compares such a
  literal with text the code makes compares after `ReplaceLineEndings("\n")` on both sides.
- A test class takes `PostgresFixture` and `KeyMaterialFixture` through the assembly fixtures (`[assembly: AssemblyFixture(...)]` in
  `Infrastructure/PostgresFixture.cs` and `KeyMaterialFixture.cs`), as `RefreshTests` does; no `[Collection]` attribute.
- The repository is public: no personal facts about the owner and no other company's name. Secrets, codes, handles, tickets and tokens are
  made at run time by the tests, never written in a file.
- JSON of the Auth-Core API is snake_case and writes nulls; its errors are `{"error":"<code>"}` plus 0022's `docs_url`. The OAuth endpoints
  (`authorize`, `token`, `register`, metadata) answer `{"error":"<code>","error_description":"<text>"}` with no `docs_url`.
- Every new JSON answer carries `Cache-Control: no-store` and `Pragma: no-cache` (`ApiResults` does this).
- Product permissions are `catalog.Permissions` without `PermissionCatalog.IsBuiltIn` names (so never `*`, a built-in or `keys:manage`).
- Stop and report, do not improvise, when: the spec and this plan disagree; a probe step finds OpenIddict behaving otherwise than the step
  expects; a test outside the task's list goes red and the cause is not in the task's diff; a step needs a file the task does not list;
  an existing helper's signature differs from the one this plan uses.
- Commands (Git Bash; every command starts from the worktree root):
  - setup: `export PATH="$PATH:/c/Program Files/dotnet"; export DOCKER_HOST=npipe://./pipe/dockerDesktopLinuxEngine`
  - build: `dotnet build Auth-Core.slnx -warnaserror -v q -nologo -maxcpucount:2`
  - one class: `dotnet test --project tests/Auth.IntegrationTests --no-build --filter-class "*McpDiscoveryTests" --max-threads 2`
    (no `--` before the filter). A summary of `total: 0` means nothing ran, which is a failure (the runner's wording depends on the
    machine's language; read the count, not the word). Every run of a named class must report more than 0 tests.
  - whole suite: `dotnet test --project tests/Auth.IntegrationTests --no-build --max-threads 2 > .superpowers/sprint-ai/0023-suite.log 2>&1`
    in the background (about 30 minutes); quote only the decisive line.
  - migration: `dotnet ef migrations add AddAgentAuthorization --project src/Auth.Infrastructure --startup-project src/Auth.Server --output-dir Persistence/Migrations`
  - Python: `cd clients/python && python -m pytest -q`; `cd samples/notes-api && python -m pytest -q`
  - sample web: `cd samples/notes-web && npm test` and `npx ng lint`
  - `python` (never `python3`, an MS Store alias here).
- Unicode scan of every changed text file before the task is handed back:
  `python -c "import sys,unicodedata as u; bad=[(f,i,hex(ord(c))) for f in sys.argv[1:] for i,c in enumerate(open(f,encoding='utf-8').read()) if (u.category(c)=='Cc' and c not in '\t\r\n') or 0xFDD0<=ord(c)<=0xFDEF or (ord(c)&0xFFFE)==0xFFFE or ord(c)>0xFFFF]; print(bad or 'clean')" <files>`
- A test configures its host (`WithMcp`, `WithSetting`, `WithRemoteAddressHeader`, `WithServices`) before its first use of `Client`,
  `Factory.Services` or `InDbAsync`; Task 2 makes `SessionTestBase.Client` lazy for that. The rate limiter is off in the test host unless
  the test sets `RateLimitSettings.EnabledKey` to `true`.
- Numbering (orchestrator ruling, 2026-12-07): this plan's decisions-log entries are D100 and up; its residual risks are 89 to 95, as the
  spec numbers them. The build order is 0022, 0014, 0023: plan 0022 holds D61 to D82 and risks 86 to 88; plan 0014 holds D83 to D99
  and risks 96 to 102. So this plan inserts its risks between 88 and 96 and appends its decisions after D99 (Task 21).
- Test values (M4): issuer `http://localhost:8080/auth`, audience `auth-core-dev`, resource `http://localhost:8080/mcp`, consent URL
  `http://localhost:8080/connect-agent`, permissions `reports:read` and `reports:approve`.

## Checked on this code before the plan was written

- `OpenIddictSetup.AddAuthOpenIddict` (`src/Auth.Server/Tokens/OpenIddictSetup.cs`) sets `SetConfigurationEndpointUris(Array.Empty<Uri>())`,
  removes `ExtractPostRequest<ExtractTokenRequestContext>` and `ExtractBasicAuthenticationCredentials<ExtractTokenRequestContext>`, and
  adds `JsonLoginRequestHandler` (order = `ExtractPostRequest`'s), `RefreshRequestHandler` (+250), `SwitchRequestHandler`,
  `SignupCompleteRequestHandler`, `ProviderRequestHandler`, `SettingsRequestHandler` and `UnhandledTokenRequestGuard` (+500).
- `SessionResponseHandler` throws "The endpoint did not record the refresh token lifetime." when `RefreshCookie.LifetimeItemKey` is missing,
  and moves every refresh token into `auth_rt`: it must skip `/auth/oauth/token`. `LoginResponseShaper` shapes only the password grant on
  the login, sign-up, provider and settings paths.
- `RefreshEndpoint.ReadSessionAsync(http, users, clock, memberships)` authenticates the server scheme and reads `sub`, the session claims
  and the company; `/auth/refresh` and `/auth/switch` both call it. A guard placed before the user lookup can be unit-tested with `null`
  services.
- `AtomicSignInResult.LockAsync` reads `SessionCompany.Read(principal)` and throws when it is missing, so an agent principal cannot use it:
  `AgentSignInResult` is a separate class built the same way.
- `CompanyLock.AcquireAsync` locks organizations only (M2). `MembershipReader.ReadInCompanyAsync(userId, companyId, ct)` returns
  `TenantContext` with `Permissions`, `Kind`, `JoinedAt`, `CompanyName`; personal spaces included.
- `SettingsCallers.ReadAsync(http, db, tokens, memberships, clock, ct)` finds the device session from `auth_rt` (`Path=/auth`, so it reaches
  `/auth/oauth/requests/...`) and answers `session_required` or `no_membership`; `caller.Session.IsConfirmedAt(StorableTime.Now(clock))`
  is the confirmation window check of spec 0021.
- `RatePolicies.Classify(method, path, apiKeysOn)` returns `null` outside `/auth`; `RateLimitMiddleware` reads `ApiKeyFeature.Enabled`
  once. `ClientAddress.PartitionOf(context)` gives the /32 or /64 partition.
- `AdminArguments.Commands` and `Usage` list eight commands; `AdminCli` dispatches the parsed record.
- `AuditKinds.All` lists 37 kinds. `AuditLog.Stage(entry, actor)` stages a row in the open transaction; `WriteAloneAsync` writes one alone.
- OpenIddict 7.7.1 handler names (from the package's XML documentation): `OpenIddictServerHandlers.Authentication.ValidateClientIdParameter`,
  `OpenIddictServerHandlers.ValidateClientId` (shared), `Authentication.ValidateClientRedirectUri`, `Authentication.ValidatePromptParameter`,
  `Authentication.ValidateProofKeyForCodeExchangeParameters`, `Authentication.AttachIssuer`, `Discovery.AttachAdditionalMetadata`,
  `Exchange.ValidateRedirectUri`, `Exchange.ValidateCodeVerifier`; ASP.NET Core: `ExtractGetOrPostRequest<T>`, `ProcessLocalErrorResponse<T>`,
  `Authentication.ProcessQueryResponse`. Builder: `DisableResourceValidation`, `IgnoreResourcePermissions`, `DisableScopeValidation`,
  `IgnoreScopePermissions`, `RequireProofKeyForCodeExchange`, `SetAuthorizationEndpointUris`, `SetConfigurationEndpointUris`.
- Tests live flat in `tests/Auth.IntegrationTests/*.cs` with helpers in `Infrastructure/`. The test host runs in `Development`
  (`WebApplicationFactory`'s default) unless `WithEnvironment` says otherwise.

## Review Focus

1. A client id or redirect URI with non-ASCII characters, percent-encoded dots or an IPv6 literal with a zone (`http://[fe80::1%25eth0]/cb`):
   refused with `invalid_client` or `invalid_redirect_uri`, never a `500` (Task 7, `ClientRegistrationTests.A_broken_rule_is_refused_with_its_code`, its zone and non-ASCII rows;
   Task 10, `ClientMetadataDocumentTests.Url_rules_refuse_each_bad_form`).
2. An agent that sends `resource` twice at the token endpoint, or `resource` with different case than at authorize: the duplicate is
   `invalid_request`, the case variant equals the configured value after normalization (Task 15,
   `AgentTokenEndpointTests.A_resource_in_other_case_is_the_same_resource`).
3. A person who opens the consent screen, then signs out and in as another account in the same browser before approving: `403
   request_not_yours` (Task 13, `AgentConsentApiTests.A_second_account_after_the_first_get_is_not_yours`).
4. A company deleted between approval and the second arrival: the second arrival ends with `access_denied` at the client, never `500`
   (Task 14, `AgentCodeFlowTests.A_company_deleted_before_the_ticket_ends_in_access_denied`).
5. The pruner running while an agent connects or refreshes: a live grant is never removed and its client never deleted (Task 17,
   `AgentClientPrunerTests.A_client_with_a_live_grant_is_never_deleted`, and the race held open by a pause in
   `AgentClientPrunerRaceTests.A_grant_made_while_the_pruner_waits_keeps_its_client`).

## File Structure

All new server code is in `src/Auth.Server/Agents/` (namespace `Auth.Server.Agents`) unless the row says otherwise.

| File | Responsibility | Task |
| --- | --- | --- |
| `tests/Auth.IntegrationTests/McpExistingFlowsTests.cs`, `Infrastructure/McpHost.cs` | the pinned login and refresh answers; the MCP test host helpers | 1, 4 |
| `src/Auth.Server/Tenancy/McpOption.cs`, `Manifest.cs`, `ManifestParser.cs` | the manifest block | 2 |
| `McpSettings.cs`, `ResourceUris.cs`, `McpFeature.cs`, `McpHealthCheck.cs` | configuration, normalization, the switch, health | 2 |
| `src/Auth.Infrastructure/Persistence/AgentClient.cs`, `AgentClientHostBlock.cs`, `AgentGrant.cs`, `PendingAgentRequest.cs`, `AuthDbContext.cs`, migration `AddAgentAuthorization` | storage | 3 |
| `src/Auth.Server/Audit/AuditKinds.cs` | six kinds | 3 |
| `McpPaths.cs`, `McpSwitchHandlers.cs`, `src/Auth.Server/Tokens/OpenIddictSetup.cs`, `Program.cs`, `Login/LoginResponseShaper.cs`, `Sessions/SessionResponseHandler.cs` | the switch and the OpenIddict wiring | 4 |
| `McpMetadataWriter.cs` | the metadata document | 5 |
| `AgentClaims.cs`, `src/Auth.Server/Sessions/RefreshEndpoint.cs` | the positive guard at refresh and switch | 6 |
| `RedirectUriRule.cs`, `ClientNameRule.cs`, `AgentClientStore.cs`, `RegistrationEndpoint.cs`, `AgentErrors.cs`, `OAuthResults.cs` | rules, client creation, caps, dynamic registration | 7 |
| `McpCorsMiddleware.cs`, `src/Auth.Server/RateLimiting/RatePolicy.cs`, `RateLimitMiddleware.cs` | CORS and limits | 8 |
| `MetadataAddressGuard.cs`, `MetadataHttpClient.cs` | the SSRF guard | 9 |
| `ClientMetadataUrl.cs`, `ClientMetadataFetcher.cs`, `ClientMetadataResolver.cs` | metadata documents | 10 |
| `AuthorizeParameters.cs`, `AgentClientResolver.cs`, `AgentRedirectUriValidator.cs`, `AgentAuthorizationRequestValidator.cs`, `AgentAuthorizationErrorRedirect.cs` | authorization checks and the error diversion | 11 |
| `AgentSecrets.cs`, `BindingCookies.cs`, `AuthorizeEndpoint.cs` | first arrival | 12 |
| `ConsentEndpoints.cs`, `ConsentService.cs`, `ConsentContracts.cs`, `src/Auth.Server/Tenancy/CompanyLock.cs` | the approval API | 13 |
| `AgentPrincipal.cs`, `ConsentIssuer.cs`, `AuthorizeEndpoint.cs` | second arrival and the code | 14 |
| `OAuthFormRequestHandler.cs`, `AgentTokenClientCheck.cs`, `AgentTokenEndpoint.cs`, `AgentSignInResult.cs`, `AgentGrantCheck.cs`, `AgentGrantRevoker.cs`, `AgentClientStore.cs` | code redemption | 15 |
| `AgentTokenEndpoint.cs`, `AgentGrantCheck.cs`, `src/Auth.Server/Sessions/RefreshReuseAuditHandler.cs` | refresh | 16 |
| `AgentGrantEndpoints.cs`, `AgentGrantRevoker.cs`, `AgentGrantPruner.cs`, `AgentGrantPruningService.cs`, `Tenancy/MemberService.cs`, `Tenancy/CompanyDeletionService.cs` | lists, revocation, pruning | 17 |
| `src/Auth.Server/Admin/AdminArguments.cs`, `AdminCli.cs`, `AgentClientCommands.cs`, `src/Auth.Server/Api/OpenApiSetup.cs` | CLI, logs, OpenAPI | 18 |
| `clients/python/...`, `samples/notes-api/...` | the Python package and the sample's `/mcp` | 19 |
| `samples/notes-web/...` | consent and agents screens, Playwright | 20 |
| `scripts/e2e-mcp.sh`, documents, `tests/Auth.IntegrationTests/McpDocsTests.cs` | end to end and documents | 21 |
| `CHANGELOG.md` | Unreleased entries | 22 |

## Tasks

| # | Task | Criteria | Depends on |
| --- | --- | --- | --- |
| 1 | Pin the login and refresh contract (before any OpenIddict change) | 2 | - |
| 2 | The manifest block, the configuration, the switch's inputs and health | 3, 4 (inputs) | 1 |
| 3 | Storage, migration and audit kinds | 28 | 2 |
| 4 | The switch and the OpenIddict wiring | 1, 2, 4 | 3 |
| 5 | The metadata document | 5 | 4 |
| 6 | Agent principals refused at `/auth/refresh` and `/auth/switch` (security) | 20 (guard) | 4 |
| 7 | Redirect and name rules, dynamic registration, caps | 7, 11 (caps) | 4 |
| 8 | CORS only on the five paths, and rate limits | 6, 26 | 7 |
| 9 | The SSRF address guard (security) | 9 | 4 |
| 10 | Client ID Metadata Documents | 8, 10 (fetch) | 9, 7 |
| 11 | Authorization checks and the pre-consent error redirect (security) | 12, 7 (matching), 10 | 10 |
| 12 | First arrival: pending request, handle, binding cookies | 13 | 11 |
| 13 | The approval API, the cap under the company lock (security) | 14 | 12 |
| 14 | Second arrival: the ticket and the code | 15, 16, 13 (tabs) | 13 |
| 15 | The token endpoint: atomic code redemption (security) | 17, 18, 23 (replacement) | 14, 6 |
| 16 | Refresh: the grant check, reuse, audience | 19, 20, 21 | 15 |
| 17 | Lists, revocation and the pruner | 11 (pruner), 22, 23 | 16 |
| 18 | Operator commands, audit and log, OpenAPI | 24, 25, 27, 10 (add-client) | 17 |
| 19 | The Python package and the notes backend's `/mcp` | 19 (pytest), 29, 30 | 16 |
| 20 | The notes frontend: consent and agents screens, Playwright | 31 (Playwright) | 17, 19 |
| 21 | End-to-end script and documents | 31 (script), 33 | 20, 18 |
| 22 | Final verification | 1, 2, 31, 32 | 21 |

---

### Task 1: Pin the login and refresh contract

Criterion 2 (the pinned half). Written and green before any OpenIddict change, so Task 4 compares the feature-on answers with a pin taken
on the sprint code before any 0023 change: 0.6.0 plus plan 0022 (so the two refusals carry 0022's `docs_url` and headers). Spec criterion 2
still holds: Task 4 compares the feature-on answers with this pin.

**Files:**
- Create: `tests/Auth.IntegrationTests/McpExistingFlowsTests.cs`
- Create: `tests/Auth.IntegrationTests/Infrastructure/ContractShape.cs`

**Interfaces:**
- Produces: `ContractShape.OfAsync(HttpResponseMessage response)` returns a `string` with `\n` line breaks: the status, the body with
  every JSON value written as it is except the values of the secret members (`access_token`, `refresh_token`, `id_token`), which are
  replaced by their kind (`<string>`), arrays and objects walked; the `Content-Type`, `Cache-Control` and `Pragma` headers; and each
  `Set-Cookie` with its value replaced by `<value>` and its `expires` replaced by `<date>`. Names and order are kept, so
  `"status":"authenticated"`, the `error` code, the `error_description` text and `docs_url` are pinned literally.
  `ContractShape.Pinned(string constant)` returns the constant with its line breaks made `\n` (a raw string literal takes the CRLF of
  its source file). Task 4 uses both for the feature-on half; `McpExistingFlowsTests.LoginShape` and `RefreshShape` are the pinned strings.

- [ ] **Step 1: Write the helper and the tests**

`tests/Auth.IntegrationTests/Infrastructure/ContractShape.cs`:

```csharp
using System.Text;
using System.Text.Json;
using Microsoft.Net.Http.Headers;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>
/// The shape of an answer without its secrets (plan 0023, Task 1): what a byte-for-byte pin can hold when the tokens change on every call.
/// Every JSON name and its order, every value except the secret ones (written as their kind), the headers a consumer app reads, and the
/// cookie attributes.
/// </summary>
public static class ContractShape
{
    private static readonly HashSet<string> SecretMembers = new(StringComparer.Ordinal) { "access_token", "refresh_token", "id_token" };

    /// <summary>
    /// A pinned constant with <c>\n</c> line breaks. The constants are raw string literals, which take the line endings of the source
    /// file (CRLF in a Windows checkout, LF on Linux); <see cref="OfAsync"/> always writes <c>\n</c>.
    /// </summary>
    public static string Pinned(string constant) => constant.ReplaceLineEndings("\n");

    public static async Task<string> OfAsync(HttpResponseMessage response)
    {
        ArgumentNullException.ThrowIfNull(response);

        var text = new StringBuilder();
        text.Append((int)response.StatusCode).Append('\n');
        text.Append("content-type: ").Append(response.Content.Headers.ContentType?.ToString() ?? "").Append('\n');
        text.Append("cache-control: ").Append(response.Headers.CacheControl?.ToString() ?? "").Append('\n');
        text.Append("pragma: ").Append(string.Join(",", response.Headers.Pragma.Select(p => p.ToString()))).Append('\n');
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            foreach (var cookie in SetCookieHeaderValue.ParseList(cookies.ToList()))
            {
                cookie.Value = "<value>";
                if (cookie.Expires is not null)
                {
                    cookie.Expires = DateTimeOffset.UnixEpoch;
                }

                text.Append("set-cookie: ").Append(cookie.ToString().Replace("Thu, 01 Jan 1970 00:00:00 GMT", "<date>", StringComparison.Ordinal))
                    .Append('\n');
            }
        }

        var raw = await response.Content.ReadAsStringAsync();
        if (raw.Length > 0)
        {
            using var body = JsonDocument.Parse(raw);
            Walk(body.RootElement, text, secret: false);
        }

        return text.ToString();
    }

    private static void Walk(JsonElement element, StringBuilder text, bool secret)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                text.Append('{');
                var first = true;
                foreach (var property in element.EnumerateObject())
                {
                    text.Append(first ? "" : ",").Append('"').Append(property.Name).Append("\":");
                    Walk(property.Value, text, SecretMembers.Contains(property.Name));
                    first = false;
                }

                text.Append('}');
                break;
            case JsonValueKind.Array:
                text.Append('[');
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    text.Append(index++ == 0 ? "" : ",");
                    Walk(item, text, secret);
                }

                text.Append(']');
                break;
            default:
                if (secret)
                {
                    text.Append('<').Append(element.ValueKind.ToString().ToLowerInvariant()).Append('>');
                }
                else
                {
                    text.Append(element.GetRawText());
                }

                break;
        }
    }
}
```

`tests/Auth.IntegrationTests/McpExistingFlowsTests.cs`:

```csharp
using System.Net;
using System.Text;
using Auth.IntegrationTests.Infrastructure;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0023, criterion 2: the answers of POST /auth/login and POST /auth/refresh, pinned on the sprint code before any 0023 change
/// (0.6.0 plus plan 0022; plan 0023, Task 1). Task 4 adds the same assertions on a host with the feature on.
/// </summary>
public sealed class McpExistingFlowsTests(PostgresFixture postgres, KeyMaterialFixture keys) : SessionTestBase(postgres, keys)
{
    // Filled in Step 2 from the first run (the shape holds no token value). Never edited by hand afterwards.
    internal const string LoginShape = "";

    internal const string RefreshShape = "";

    [Fact]
    public async Task The_login_answer_has_the_pinned_shape()
    {
        using var response = await LoginApi.Login(Client, Factory.SeedEmail, Factory.SeedPassword);

        Assert.Equal(ContractShape.Pinned(LoginShape), await ContractShape.OfAsync(response));
    }

    [Fact]
    public async Task The_refresh_answer_has_the_pinned_shape()
    {
        var session = await SessionApi.LoginAsync(Client, Factory);

        using var response = await SessionApi.Refresh(Client, session.RefreshToken);

        Assert.Equal(ContractShape.Pinned(RefreshShape), await ContractShape.OfAsync(response));
    }

    [Fact]
    public async Task A_person_token_holds_exactly_the_contract_claims()
    {
        var session = await SessionApi.LoginAsync(Client, Factory);

        Assert.Equal(AccessTokens.ContractClaims, AccessTokens.Payload(session.AccessToken).Select(p => p.Key).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_form_body_to_login_is_refused_as_in_0_6_0()
    {
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "password", ["username"] = Factory.SeedEmail, ["password"] = Factory.SeedPassword,
        });

        using var response = await Client.PostAsync("/auth/login", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ContractShape.Pinned(FormRefusalShape), await ContractShape.OfAsync(response));
    }

    [Fact]
    public async Task An_authorization_code_grant_in_json_is_refused()
    {
        using var content = new StringContent(
            """{"grant_type":"authorization_code","code":"x","redirect_uri":"http://127.0.0.1/cb","code_verifier":"y"}""",
            Encoding.UTF8, "application/json");

        using var response = await Client.PostAsync("/auth/login", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ContractShape.Pinned(CodeInJsonShape), await ContractShape.OfAsync(response));
    }

    internal const string FormRefusalShape = "";

    internal const string CodeInJsonShape = "";
}
```

`AccessTokens.Payload` and `AccessTokens.ContractClaims` exist in `Infrastructure/AccessTokens.cs`; `LoginApi.Login(client, email, password)` in
`Infrastructure/LoginApi.cs`. If either signature differs: stop and report.

- [ ] **Step 2: Run them, record the four shapes**

Run: build, then `--filter-class "*McpExistingFlowsTests"`.
Expected: the four shape tests fail with `Assert.Equal` showing the actual shape; the claims test passes. Copy each actual shape into its
constant as a C# raw string literal (`"""..."""`), keeping `\n` as real line breaks. The file is CRLF, so the literal holds `\r\n`;
`ContractShape.Pinned` makes it `\n` before the comparison, and the same file passes in a Windows checkout and in `scripts/test-linux.sh`.
Check by eye that no constant holds a token, a cookie value or a date, and that the login shape holds `"status":"authenticated"` and the
two refusal shapes hold their `error`, `error_description` and `docs_url` values. Run again: 5 passed.

- [ ] **Step 3: Teeth**

Each change for one run, then restore it; record each result in the hand-back:
- `RefreshCookie`'s `SameSite` attribute set to `SameSiteMode.Lax` instead of the current value: the two shape tests fail.
- `LoginResponseShaper.AuthenticatedStatus` set to `"signed_in"`: `The_login_answer_has_the_pinned_shape` fails.
- The `Reject` text "The request body must be 'application/json'." in `JsonLoginRequestHandler` changed by one word:
  `A_form_body_to_login_is_refused_as_in_0_6_0` fails.

- [ ] **Step 4: Record the baselines for Task 22**

Before any code of this plan, in the background (about 30 minutes), with the five tests of this task already in:

```bash
dotnet test --project tests/Auth.IntegrationTests --no-build --max-threads 2 > .superpowers/sprint-ai/0023-baseline.log 2>&1
dotnet test --project tests/Auth.IntegrationTests --no-build --max-threads 2 \
  --filter-class "*Login*" --filter-class "*Refresh*" --filter-class "*Switch*" --filter-class "*Logout*" --filter-class "*Signup*" --filter-class "*Provider*" \
  > .superpowers/sprint-ai/0023-baseline-flows.log 2>&1
```

Write in the hand-back: the whole suite's total and failed counts, the second run's total, and the output of
`ls tests/Auth.IntegrationTests | grep -E "Login|Refresh|Switch|Logout|Signup|Provider" | sort` (78 files on 07.12; the class names are
the file names). Task 22 compares against these numbers. A red test here is not this plan's: stop and report it with its name.

- [ ] **Step 5: Hand back** (the orchestrator commits `test(mcp): pin the login and refresh answers before the 0023 changes (0.6.0 plus 0022)`)

---

### Task 2: The manifest block, the configuration, the switch's inputs and health

Criteria 3 and 4 (the inputs; Task 4 proves the answers). Nothing is mapped yet: `McpFeature.Enabled` exists, nothing reads it.

**Files:**
- Create: `src/Auth.Server/Tenancy/McpOption.cs`
- Modify: `src/Auth.Server/Tenancy/Manifest.cs` (constructor, `Mcp`, `ToJson`, `FromJson`, `StoredMcp`)
- Modify: `src/Auth.Server/Tenancy/ManifestParser.cs` (`McpShapeError`, `McpBlockError`, `McpDocument`, `Validate`)
- Create: `src/Auth.Server/Agents/McpSettings.cs`, `src/Auth.Server/Agents/ResourceUris.cs`, `src/Auth.Server/Agents/McpFeature.cs`,
  `src/Auth.Server/Agents/McpHealthCheck.cs`
- Modify: `src/Auth.Server/Program.cs` (register `McpFeature`, the health check `mcp`, `Start()` after `ApiKeyFeature.Start()`)
- Modify: `deploy/.env.prod.example`, `deploy/docker-compose.prod.yml` (two variables, empty)
- Modify: `tests/Auth.IntegrationTests/Infrastructure/AuthAppFactory.cs` (`McpBlock`, `McpManifest`, `WithMcp`, the `AUTH_TESTS_MCP` hook)
- Modify: `tests/Auth.IntegrationTests/Infrastructure/SessionTestBase.cs` (the client is made at first use, see Step 3)
- Modify: `tests/Auth.IntegrationTests/ManifestParserTests.cs` (cases added, none changed)
- Create: `tests/Auth.IntegrationTests/McpManifestTests.cs`, `tests/Auth.IntegrationTests/McpConfigTests.cs`,
  `tests/Auth.IntegrationTests/ResourceUrisTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record McpOption(bool Enabled, bool SelfRegistration, bool DynamicRegistration)` with `static McpOption Off`
    (`false, true, true`); `Manifest.Mcp` (never null); constructor parameter `McpOption? mcp = null` after `apiKeys`.
  - `McpSettings` (record): `Resources` (`IReadOnlyList<string>`, configured form), `ConsentUrl` (`Uri?`), `ProblemKey` (`string?`),
    `ProblemRule` (`string?`), `Complete` (`ProblemKey is null`), consts `ResourcesKey = "Auth:Mcp:Resources"`,
    `ConsentUrlKey = "Auth:App:FrontendUrls:AgentConsent"`, `MaxResources = 10`; `static McpSettings Load(IConfiguration, bool isDevelopment,
    string issuer, string audience)`; `static McpSettings NotRead`.
  - `ResourceUris.IsConfigurable(string value, bool isDevelopment)`, `ResourceUris.Normalize(string requested)` (`string?`; null = refused),
    `ResourceUris.Match(string? requested, IReadOnlyList<string> configured)` (`string?`, the configured form).
  - `McpFeature`: `Start()`, `Enabled` (manifest on and configuration complete), `Requested` (manifest on), `Option` (`McpOption`),
    `Settings` (`McpSettings`), `Issuer` (`string`, `Auth:Tokens:Issuer` as configured), `ConsentUrl` (`Uri`, valid only while `Enabled`).
  - `AuthAppFactory.McpBlock`, `AuthAppFactory.McpManifest`, `AuthAppFactory.McpResource = "http://localhost:8080/mcp"`,
    `AuthAppFactory.McpConsentUrl = "http://localhost:8080/connect-agent"`, `WithMcp(bool selfRegistration = true, bool dynamicRegistration = true)`.

- [ ] **Step 1: Write the failing tests**

Add to `tests/Auth.IntegrationTests/ManifestParserTests.cs` (the existing class; its helper `Parse(yaml)` returns the parse result, and
`AuthAppFactory.DefaultManifest` is the base). If the helper has another name, use that one and say so in the hand-back.

```csharp
    [Theory]
    [InlineData("mcp:\n  enabled: true\n  colour: blue\n", "mcp holds the unknown key 'colour'")]
    [InlineData("mcp:\n  enabled: 'true'\n", "mcp.enabled must be true or false")]
    [InlineData("mcp:\n  enabled: !!bool true\n", "mcp.enabled must be true or false")]
    [InlineData("mcp:\n  enabled: yes\n", "mcp.enabled must be true or false")]
    [InlineData("mcp:\n  enabled: true\n  self_registration: 1\n", "mcp.self_registration must be true or false")]
    [InlineData("mcp:\n  enabled: true\n  dynamic_registration: on\n", "mcp.dynamic_registration must be true or false")]
    [InlineData("mcp:\n  enabled: true\n  self_registration: false\n", "mcp.dynamic_registration: true needs mcp.self_registration: true")]
    [InlineData("mcp:\n  enabled: true\n  self_registration: false\n  dynamic_registration: true\n", "mcp.dynamic_registration: true needs mcp.self_registration: true")]
    [InlineData("mcp: [enabled]\n", "mcp must be a block with the key 'enabled'")]
    [InlineData("mcp:\n  self_registration: true\n", "mcp.enabled is missing")]
    public void A_bad_mcp_block_is_refused(string block, string reason)
    {
        var result = ManifestParser.Parse(AuthAppFactory.DefaultManifest + "\n" + block);

        Assert.Null(result.Manifest);
        Assert.Equal(reason, result.Error);
    }

    [Theory]
    [InlineData("", false, true, true)]
    [InlineData("mcp:\n", false, true, true)]
    [InlineData("mcp: ~\n", false, true, true)]
    [InlineData("mcp:\n  enabled: false\n", false, true, true)]
    [InlineData("mcp:\n  enabled: true\n", true, true, true)]
    [InlineData("mcp:\n  enabled: true\n  dynamic_registration: false\n", true, true, false)]
    [InlineData("mcp:\n  enabled: true\n  self_registration: false\n  dynamic_registration: false\n", true, false, false)]
    public void A_good_mcp_block_is_read(string block, bool enabled, bool self, bool dynamic)
    {
        var result = ManifestParser.Parse(AuthAppFactory.DefaultManifest + "\n" + block);

        Assert.Null(result.Error);
        Assert.Equal(new McpOption(enabled, self, dynamic), result.Manifest!.Mcp);
    }
```

The default of a block with `enabled: true` and no `dynamic_registration` is `true` only when `self_registration` is also on. A block
with `self_registration: false` and no `dynamic_registration` is refused (the default `true` breaks the rule); that is the seventh case.
This follows the spec's rule literally: the default of `dynamic_registration` is `true`.

`tests/Auth.IntegrationTests/McpManifestTests.cs`:

```csharp
using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Infrastructure.Persistence;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 3: the block <c>mcp</c> of the manifest, stored and read back.</summary>
public sealed class McpManifestTests(PostgresFixture postgres, KeyMaterialFixture keys) : MailTestBase(postgres, keys)
{
    [Fact]
    public void A_manifest_without_the_block_stores_as_in_0_6_0()
    {
        var manifest = ManifestParser.Parse(AuthAppFactory.DefaultManifest).Manifest!;

        Assert.DoesNotContain("mcp", manifest.ToJson(), StringComparison.Ordinal);
    }

    [Fact]
    public void An_off_block_stores_as_in_0_6_0()
    {
        var with = ManifestParser.Parse(AuthAppFactory.DefaultManifest + "\nmcp:\n  enabled: false\n").Manifest!;
        var without = ManifestParser.Parse(AuthAppFactory.DefaultManifest).Manifest!;

        Assert.Equal(without.ToJson(), with.ToJson());
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void An_on_block_round_trips(bool self, bool dynamic)
    {
        var yaml = AuthAppFactory.DefaultManifest + AuthAppFactory.McpBlock(self, dynamic);
        var manifest = ManifestParser.Parse(yaml).Manifest!;

        var back = Manifest.FromJson(manifest.ToJson())!;

        Assert.Equal(new McpOption(true, self, dynamic), back.Mcp);
        Assert.Equal(manifest.ToJson(), back.ToJson());
    }

    [Fact]
    public async Task A_bad_block_keeps_the_last_valid_manifest_and_health_is_degraded()
    {
        Factory.WithManifest(AuthAppFactory.DefaultManifest + "\nmcp:\n  enabled: true\n  colour: blue\n");

        using var health = await Client.GetAsync("/auth/health");
        var stored = await InDbAsync(db => db.ActiveManifests.AsNoTracking().CountAsync());

        Assert.Equal("Degraded", await health.Content.ReadAsStringAsync());
        Assert.Equal(0, stored);   // a first start with an invalid file activates nothing, as ManifestActivationTests pins
    }
}
```

`MailTestBase` gives `Factory`, `Client` and `InDbAsync`. If the first start with an invalid manifest behaves otherwise in
`ManifestActivationTests` (read that class first), assert what that class asserts for an invalid file and say so in the hand-back.

`tests/Auth.IntegrationTests/ResourceUrisTests.cs` (unit, no database):

```csharp
using Auth.Server.Agents;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023 → Configuration: the rules of a configured resource and the normalization of a requested one.</summary>
public sealed class ResourceUrisTests
{
    [Theory]
    [InlineData("https://notes.example.com/mcp", false, true)]
    [InlineData("https://notes.example.com", false, true)]
    [InlineData("https://notes.example.com:8443/mcp", false, true)]
    [InlineData("http://localhost:8080/mcp", true, true)]
    [InlineData("http://127.0.0.1:8080/mcp", true, true)]
    [InlineData("http://localhost:8080/mcp", false, false)]
    [InlineData("http://notes.example.com/mcp", true, false)]
    [InlineData("https://Notes.example.com/mcp", false, false)]
    [InlineData("https://notes.example.com:443/mcp", false, false)]
    [InlineData("https://notes.example.com/mcp/", false, false)]
    [InlineData("https://notes.example.com/", false, false)]
    [InlineData("https://notes.example.com/mcp?x=1", false, false)]
    [InlineData("https://notes.example.com/mcp#x", false, false)]
    [InlineData("https://user@notes.example.com/mcp", false, false)]
    [InlineData("mcp", false, false)]
    [InlineData("", false, false)]
    public void A_configured_resource_follows_the_rules(string value, bool development, bool accepted) =>
        Assert.Equal(accepted, ResourceUris.IsConfigurable(value, development));

    [Theory]
    [InlineData("HTTP://LOCALHOST:8080/mcp", "http://localhost:8080/mcp")]
    [InlineData("https://NOTES.example.com:443/mcp", "https://notes.example.com/mcp")]
    [InlineData("http://localhost:80/mcp", "http://localhost/mcp")]
    [InlineData("https://notes.example.com/", "https://notes.example.com")]
    [InlineData("https://notes.example.com/MCP", "https://notes.example.com/MCP")]
    [InlineData("https://notes.example.com/mcp/", "https://notes.example.com/mcp/")]
    [InlineData("https://notes.example.com/a/../mcp", "https://notes.example.com/a/../mcp")]
    [InlineData("https://notes.example.com/%6Dcp", "https://notes.example.com/%6Dcp")]
    public void A_requested_resource_is_normalized_only_in_scheme_host_port_and_root(string requested, string normalized) =>
        Assert.Equal(normalized, ResourceUris.Normalize(requested));

    [Theory]
    [InlineData("https://notes.example.com/mcp?x=1")]
    [InlineData("https://notes.example.com/mcp#x")]
    [InlineData("https://u:p@notes.example.com/mcp")]
    [InlineData("notes.example.com/mcp")]
    [InlineData("")]
    public void A_requested_resource_with_a_query_fragment_or_user_info_is_refused(string requested) =>
        Assert.Null(ResourceUris.Normalize(requested));

    [Fact]
    public void Match_answers_the_configured_form()
    {
        string[] configured = ["http://localhost:8080/mcp", "http://localhost:8080/mcp-b"];

        Assert.Equal("http://localhost:8080/mcp", ResourceUris.Match("HTTP://LOCALHOST:8080/mcp", configured));
        Assert.Null(ResourceUris.Match("http://localhost:8080/mcp/", configured));
        Assert.Null(ResourceUris.Match(null, configured));
    }
}
```

`Normalize` works on the text, never on `Uri.ToString()`, because `System.Uri` removes dot segments and decodes `%6D`. The two cases with
`/a/../mcp` and `%6Dcp` pin that.

`tests/Auth.IntegrationTests/McpConfigTests.cs`:

```csharp
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0023, criterion 4 (the inputs; Task 4 adds that the paths then answer as unmapped). Plan 0023, M1: the public health body is the
/// plain "Degraded"; the entry "mcp" and its description are read from HealthCheckService in the test host.
/// </summary>
public sealed class McpConfigTests(PostgresFixture postgres, KeyMaterialFixture keys) : MailTestBase(postgres, keys)
{
    private const string ProductionIssuer = "https://auth.example.com/auth";
    private const string ProductionConsentUrl = "https://auth.example.com/connect-agent";

    /// <summary>The warning lines the host wrote (<see cref="CapturingLoggerProvider.Entries"/> has no warning filter of its own).</summary>
    private IEnumerable<string> Warnings => Logs.Entries.Where(e => e.Level == LogLevel.Warning).Select(e => e.Message);

    public static TheoryData<string, string?, string> Broken => new()
    {
        { McpSettings.ConsentUrlKey, "", McpSettings.ConsentUrlKey },
        { McpSettings.ConsentUrlKey, "https://other.example.com/connect-agent", McpSettings.ConsentUrlKey },
        { McpSettings.ConsentUrlKey, "http://localhost:8080/connect-agent#x", McpSettings.ConsentUrlKey },
        { McpSettings.ResourcesKey + ":0", "", McpSettings.ResourcesKey },
        { McpSettings.ResourcesKey + ":0", "auth-core-dev", McpSettings.ResourcesKey },
        { McpSettings.ResourcesKey + ":0", "http://localhost:8080/auth", McpSettings.ResourcesKey },
        { McpSettings.ResourcesKey + ":0", "http://localhost:8080", McpSettings.ResourcesKey },
        { McpSettings.ResourcesKey + ":0", "http://localhost:8080/mcp/", McpSettings.ResourcesKey },
    };

    [Theory]
    [MemberData(nameof(Broken))]
    public async Task A_broken_key_turns_the_feature_off_and_health_names_it(string key, string? value, string named)
    {
        Factory.WithMcp().WithSetting(key, value);

        using var health = await Client.GetAsync("/auth/health");
        var feature = Factory.Services.GetRequiredService<McpFeature>();
        var report = await Factory.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync();

        Assert.False(feature.Enabled);
        Assert.True(feature.Requested);
        Assert.Equal("Degraded", await health.Content.ReadAsStringAsync());
        Assert.Equal(HealthStatus.Degraded, report.Entries["mcp"].Status);
        Assert.Contains(named, report.Entries["mcp"].Description, StringComparison.Ordinal);
        Assert.Single(Warnings, line => line.Contains(named, StringComparison.Ordinal));
    }

    // Review 1, P1-4: every key is valid for Production except the http resource, so only the environment rule can turn the feature off;
    // the next test is the same host with an https resource and proves the rest of the configuration is accepted there.
    [Fact]
    public async Task An_http_resource_outside_development_turns_the_feature_off()
    {
        Factory.WithMcp().WithEnvironment("Production")
            .WithSetting("Auth:Tokens:Issuer", ProductionIssuer)
            .WithSetting(McpSettings.ConsentUrlKey, ProductionConsentUrl);

        using var health = await Client.GetAsync("/auth/health");
        var report = await Factory.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync();

        Assert.False(Factory.Services.GetRequiredService<McpFeature>().Enabled);
        Assert.Equal("Degraded", await health.Content.ReadAsStringAsync());
        Assert.Contains(McpSettings.ResourcesKey + " must hold absolute https URIs in normalized form", report.Entries["mcp"].Description,
            StringComparison.Ordinal);
        Assert.Single(Warnings, line => line.Contains(McpSettings.ResourcesKey, StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_https_resource_outside_development_keeps_the_feature_on()
    {
        Factory.WithMcp().WithEnvironment("Production")
            .WithSetting("Auth:Tokens:Issuer", ProductionIssuer)
            .WithSetting(McpSettings.ConsentUrlKey, ProductionConsentUrl)
            .WithSetting(McpSettings.ResourcesKey + ":0", "https://notes.example.com/mcp");

        using var health = await Client.GetAsync("/auth/health");

        Assert.True(Factory.Services.GetRequiredService<McpFeature>().Enabled);
        Assert.Equal("Healthy", await health.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Eleven_resources_are_too_many()
    {
        Factory.WithMcp();
        for (var i = 1; i <= 10; i++)
        {
            Factory.WithSetting($"{McpSettings.ResourcesKey}:{i}", $"http://localhost:8080/mcp-{i}");
        }

        using var health = await Client.GetAsync("/auth/health");

        Assert.False(Factory.Services.GetRequiredService<McpFeature>().Enabled);
    }

    [Fact]
    public async Task Two_equal_resources_are_refused()
    {
        Factory.WithMcp().WithSetting(McpSettings.ResourcesKey + ":1", AuthAppFactory.McpResource);

        using var health = await Client.GetAsync("/auth/health");

        Assert.False(Factory.Services.GetRequiredService<McpFeature>().Enabled);
    }

    [Fact]
    public async Task A_complete_configuration_turns_the_feature_on_and_health_stays_healthy()
    {
        Factory.WithMcp();

        using var health = await Client.GetAsync("/auth/health");
        var report = await Factory.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync();

        Assert.True(Factory.Services.GetRequiredService<McpFeature>().Enabled);
        Assert.Equal("Healthy", await health.Content.ReadAsStringAsync());
        Assert.Equal(HealthStatus.Healthy, report.Entries["mcp"].Status);
        // Review 1, P1-3: the positive control. The same host logged the "on" line, so the capture works and the absence below is real.
        Assert.Contains(Logs.Entries, e => e.Level == LogLevel.Information && e.Message.StartsWith("MCP authorization is on for 1 resource", StringComparison.Ordinal));
        Assert.DoesNotContain(Warnings, line => line.Contains("MCP", StringComparison.Ordinal));
    }

    [Fact]
    public async Task With_the_feature_off_the_keys_are_not_read()
    {
        Factory.WithSetting(McpSettings.ConsentUrlKey, "not a url").WithSetting(McpSettings.ResourcesKey + ":0", "ftp://x");

        using var health = await Client.GetAsync("/auth/health");

        Assert.False(Factory.Services.GetRequiredService<McpFeature>().Requested);
        Assert.Equal("Healthy", await health.Content.ReadAsStringAsync());
        Assert.DoesNotContain(Warnings, line => line.Contains(McpSettings.ConsentUrlKey, StringComparison.Ordinal));
    }
}
```

`MailTestBase.Logs` is a `CapturingLoggerProvider`; its members are `Entries` (`(LogLevel Level, string Category, string Message)`) and
`Text`. The private `Warnings` property above filters `Entries` by `LogLevel.Warning`. If the Production host of the two environment tests
does not start for a reason outside this spec (a setting the test host does not give in Production), stop and report.

- [ ] **Step 2: Run them and see them fail**

Run: build. Expected: compile errors (`McpOption`, `McpSettings`, `ResourceUris`, `McpFeature`, `WithMcp` do not exist).

- [ ] **Step 3: Write the code**

`src/Auth.Server/Tenancy/McpOption.cs`:

```csharp
namespace Auth.Server.Tenancy;

/// <summary>
/// The block <c>mcp</c> of the manifest (spec 0023 → The manifest block): whether agents may connect, and which ways of registering
/// themselves clients may use. Absent, empty or <c>enabled: false</c> is <see cref="Off"/>.
/// </summary>
public sealed record McpOption(bool Enabled, bool SelfRegistration, bool DynamicRegistration)
{
    public static McpOption Off { get; } = new(false, true, true);
}
```

`Manifest.cs`: add the parameter `McpOption? mcp = null` after `apiKeys`; in the constructor `Mcp = mcp is { Enabled: true } ? mcp : McpOption.Off;`;
the property `public McpOption Mcp { get; }`; in `ToJson` the last argument
`// Spec 0023: written only when on, so that the stored form of every older manifest stays the same.`
`Mcp.Enabled ? new StoredMcp(true, Mcp.SelfRegistration, Mcp.DynamicRegistration) : null`; in `FromJson` the last argument
`stored.Mcp is { Enabled: true } mcp ? new McpOption(true, mcp.SelfRegistration, mcp.DynamicRegistration) : null   // before spec 0023: off`;
the records `private sealed record StoredMcp(bool Enabled, bool SelfRegistration, bool DynamicRegistration);` and `StoredMcp? Mcp = null` as
the last member of `StoredManifest`.

`ManifestParser.cs`: in `Parse`, after the `ApiKeysShapeError` check:

```csharp
            if (McpShapeError(yaml) is { } mcp)
            {
                return Fail(mcp);
            }
```

and beside `ApiKeysShapeError`:

```csharp
    /// <summary>
    /// Spec 0023 → The manifest block: <c>mcp</c> is checked on the events like <c>api_keys</c>. Each value is a plain, untagged
    /// <c>true</c> or <c>false</c>; no other key; <c>dynamic_registration</c> (default true) needs <c>self_registration</c> (default true).
    /// </summary>
    private static string? McpShapeError(string yaml)
    {
        var parser = new Parser(new StringReader(yaml));
        if (!parser.TryConsume<StreamStart>(out _) || !parser.TryConsume<DocumentStart>(out _) || !parser.TryConsume<MappingStart>(out _))
        {
            return null;
        }

        while (!parser.Accept<MappingEnd>(out _))
        {
            if (!parser.TryConsume<YamlScalar>(out var key))
            {
                return null;
            }

            if (key.Value == "mcp")
            {
                return McpBlockError(parser);
            }

            parser.SkipThisAndNestedEvents();
        }

        return null;
    }

    private static string? McpBlockError(IParser parser)
    {
        const string NotABlock = "mcp must be a block with the key 'enabled'";
        if (parser.TryConsume<YamlScalar>(out var empty))
        {
            return IsPlain(empty) && empty.Value is "" or "~" or "null" or "Null" or "NULL" ? null : NotABlock;
        }

        if (!parser.TryConsume<MappingStart>(out _))
        {
            return NotABlock;
        }

        string? enabled = null;
        var self = "true";
        var dynamic = "true";
        while (!parser.TryConsume<MappingEnd>(out _))
        {
            if (!parser.TryConsume<YamlScalar>(out var key))
            {
                return NotABlock;
            }

            if (key.Value is not ("enabled" or "self_registration" or "dynamic_registration"))
            {
                return $"mcp holds the unknown key '{key.Value}'";
            }

            if (!parser.TryConsume<YamlScalar>(out var value) || !IsPlain(value) || value.Value is not ("true" or "false"))
            {
                return $"mcp.{key.Value} must be true or false";
            }

            switch (key.Value)
            {
                case "enabled": enabled = value.Value; break;
                case "self_registration": self = value.Value; break;
                default: dynamic = value.Value; break;
            }
        }

        if (enabled is null)
        {
            return "mcp.enabled is missing";
        }

        return dynamic == "true" && self == "false" ? "mcp.dynamic_registration: true needs mcp.self_registration: true" : null;
    }
```

In `ManifestDocument`: `public McpDocument? Mcp { get; set; }` with

```csharp
    // The block `mcp` (spec 0023 → The manifest block); its shape is checked on the events first.
    internal sealed class McpDocument
    {
        public string? Enabled { get; set; }

        public string? SelfRegistration { get; set; }

        public string? DynamicRegistration { get; set; }
    }
```

and in `Validate`, before the `return`:

```csharp
        // Spec 0023: the shape of the block was checked on the events (McpShapeError); only `true` turns it on.
        var mcp = document.Mcp is { Enabled: "true" } block
            ? new McpOption(true, block.SelfRegistration != "false", block.DynamicRegistration != "false")
            : null;
```

and pass `mcp` as the last constructor argument.

`src/Auth.Server/Agents/ResourceUris.cs`:

```csharp
namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Configuration: the rules of a configured resource, and the normalization of a requested one. Works on the text: System.Uri
/// would remove dot segments and decode escapes, which the spec forbids.
/// </summary>
public static class ResourceUris
{
    public static bool IsConfigurable(string? value, bool isDevelopment)
    {
        if (string.IsNullOrEmpty(value) || Normalize(value) is not { } normalized || normalized != value)
        {
            return false;   // not absolute, or not already in the normalized form (upper case, a default port, a root path)
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || value.EndsWith('/'))
        {
            return false;
        }

        if (uri.Scheme == Uri.UriSchemeHttps)
        {
            return true;
        }

        return isDevelopment && uri.Scheme == Uri.UriSchemeHttp && uri.Host is "localhost" or "127.0.0.1";
    }

    /// <summary>
    /// The requested value with its scheme and host lowercased, a default port removed and a path of exactly "/" removed; nothing else.
    /// <see langword="null"/> for a value that is not an absolute http(s) URI or that has a query, a fragment or user info.
    /// </summary>
    public static string? Normalize(string? requested)
    {
        if (string.IsNullOrEmpty(requested) || requested.Length > 2000 || requested.Any(c => c <= ' ' || c > '~'))
        {
            return null;
        }

        var schemeEnd = requested.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd <= 0)
        {
            return null;
        }

        var scheme = requested[..schemeEnd].ToLowerInvariant();
        if (scheme is not ("http" or "https"))
        {
            return null;
        }

        var rest = requested[(schemeEnd + 3)..];
        if (rest.Contains('?', StringComparison.Ordinal) || rest.Contains('#', StringComparison.Ordinal))
        {
            return null;
        }

        var slash = rest.IndexOf('/', StringComparison.Ordinal);
        var authority = slash < 0 ? rest : rest[..slash];
        var path = slash < 0 ? "" : rest[slash..];
        if (authority.Length == 0 || authority.Contains('@', StringComparison.Ordinal))
        {
            return null;
        }

        authority = authority.ToLowerInvariant();
        var defaultPort = scheme == "https" ? ":443" : ":80";
        if (authority.EndsWith(defaultPort, StringComparison.Ordinal) && !authority.EndsWith("]" + defaultPort[1..], StringComparison.Ordinal))
        {
            authority = authority[..^defaultPort.Length];
        }

        if (path == "/")
        {
            path = "";
        }

        var normalized = scheme + "://" + authority + path;
        return Uri.TryCreate(normalized, UriKind.Absolute, out _) ? normalized : null;
    }

    /// <summary>The configured resource the requested value names after normalization, compared character for character; or null.</summary>
    public static string? Match(string? requested, IReadOnlyList<string> configured)
    {
        ArgumentNullException.ThrowIfNull(configured);

        return Normalize(requested) is { } normalized
            ? configured.FirstOrDefault(c => string.Equals(c, normalized, StringComparison.Ordinal))
            : null;
    }
}
```

`src/Auth.Server/Agents/McpSettings.cs`:

```csharp
using Auth.Server.Email;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Configuration: the MCP servers' canonical URIs and the consumer app's consent screen. Read only while the manifest turns the
/// feature on. A missing or broken value leaves the feature off and names the key (<see cref="ProblemKey"/>), never the value.
/// </summary>
public sealed record McpSettings(IReadOnlyList<string> Resources, Uri? ConsentUrl, string? ProblemKey, string? ProblemRule)
{
    public const string ResourcesKey = "Auth:Mcp:Resources";
    public const string ConsentUrlKey = "Auth:App:FrontendUrls:AgentConsent";
    public const int MaxResources = 10;

    public static McpSettings NotRead { get; } = new([], null, null, null);

    public bool Complete => ProblemKey is null;

    public static McpSettings Load(IConfiguration configuration, bool isDevelopment, string issuer, string audience)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(issuer);
        ArgumentNullException.ThrowIfNull(audience);

        Uri? consent;
        try
        {
            // Plan 0023, M9: the frontend-URL rules throw; here a broken value turns the feature off instead of stopping the start.
            consent = MailSettingsLoader.OptionalFrontendUrl(configuration, ConsentUrlKey, isDevelopment);
        }
        catch (InvalidOperationException)
        {
            return Problem(ConsentUrlKey, "must be an absolute URL without credentials or a fragment");
        }

        if (consent is null)
        {
            return Problem(ConsentUrlKey, "is missing");
        }

        if (!Uri.TryCreate(issuer, UriKind.Absolute, out var issuerUri)
            || !string.Equals(consent.GetLeftPart(UriPartial.Authority), issuerUri.GetLeftPart(UriPartial.Authority), StringComparison.Ordinal))
        {
            return Problem(ConsentUrlKey, "must have the origin of Auth:Tokens:Issuer");
        }

        var resources = configuration.GetSection(ResourcesKey).GetChildren()
            .OrderBy(c => int.TryParse(c.Key, out var index) ? index : int.MaxValue)
            .Select(c => c.Value ?? "")
            .ToList();
        if (resources.Count is 0 or > MaxResources)
        {
            return Problem(ResourcesKey, $"must list 1 to {MaxResources} URIs");
        }

        var trimmedIssuer = issuer.TrimEnd('/');
        foreach (var resource in resources)
        {
            if (!ResourceUris.IsConfigurable(resource, isDevelopment))
            {
                return Problem(ResourcesKey, isDevelopment
                    ? "must hold absolute https URIs (http only for localhost or 127.0.0.1) in normalized form, without a query, fragment, user info or trailing slash"
                    : "must hold absolute https URIs in normalized form, without a query, fragment, user info or trailing slash");
            }

            if (resource == audience || resource == trimmedIssuer || trimmedIssuer.StartsWith(resource, StringComparison.Ordinal))
            {
                return Problem(ResourcesKey, "must not equal Auth:Tokens:Audience, the issuer or a prefix of the issuer");
            }
        }

        if (resources.Distinct(StringComparer.Ordinal).Count() != resources.Count)
        {
            return Problem(ResourcesKey, "must not list a URI twice");
        }

        return new McpSettings(resources, consent, null, null);
    }

    private static McpSettings Problem(string key, string rule) => new([], null, key, rule);
}
```

`src/Auth.Server/Agents/McpFeature.cs`:

```csharp
using Auth.Server.Tenancy;
using Auth.Server.Tokens;
using Microsoft.Extensions.Options;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → The switch: the feature exists only while the manifest's <c>mcp.enabled</c> is true and the configuration is complete.
/// Read once, at the first use after the manifest is activated (<c>Program.cs</c> calls <see cref="Start"/>), and never again.
/// </summary>
public sealed partial class McpFeature(
    ManifestHolder holder, IConfiguration configuration, IHostEnvironment environment, IOptions<TokenOptions> tokens, ILogger<McpFeature> logger)
{
    private readonly Lock _gate = new();
    private volatile bool _started;
    private McpOption _option = McpOption.Off;
    private McpSettings _settings = McpSettings.NotRead;

    public bool Requested
    {
        get
        {
            Start();
            return _option.Enabled;
        }
    }

    public bool Enabled => Requested && _settings.Complete;

    public McpOption Option
    {
        get
        {
            Start();
            return _option;
        }
    }

    public McpSettings Settings
    {
        get
        {
            Start();
            return _settings;
        }
    }

    public string Issuer => tokens.Value.Issuer;

    /// <summary>The consent screen; read it only while <see cref="Enabled"/>.</summary>
    public Uri ConsentUrl => Settings.ConsentUrl ?? throw new InvalidOperationException("MCP authorization is off.");

    public void Start()
    {
        if (_started)
        {
            return;
        }

        lock (_gate)
        {
            if (_started)
            {
                return;
            }

            var option = holder.Current.Mcp;
            if (option.Enabled)
            {
                var settings = McpSettings.Load(configuration, environment.IsDevelopment(), tokens.Value.Issuer, tokens.Value.Audience);
                if (!settings.Complete)
                {
                    LogIncomplete(logger, settings.ProblemKey!, settings.ProblemRule!);
                }
                else
                {
                    LogOn(logger, settings.Resources.Count);
                }

                _settings = settings;
            }

            _option = option;
            _started = true;   // last: a reader that sees it set sees the values too
        }
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "MCP authorization is on in the manifest, but {Key} {Rule}: the feature is off until the configuration is fixed and Auth-Core restarts.")]
    private static partial void LogIncomplete(ILogger logger, string key, string rule);

    [LoggerMessage(Level = LogLevel.Information, Message = "MCP authorization is on for {Count} resource(s).")]
    private static partial void LogOn(ILogger logger, int count);
}
```

`src/Auth.Server/Agents/McpHealthCheck.cs`:

```csharp
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Auth.Server.Agents;

/// <summary>Spec 0023 → Configuration and health: Degraded while the manifest asks for the feature and the configuration is not complete.</summary>
public sealed class McpHealthCheck(McpFeature feature) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(feature.Requested && !feature.Enabled
            ? HealthCheckResult.Degraded($"MCP authorization is on and {feature.Settings.ProblemKey} {feature.Settings.ProblemRule}.")
            : HealthCheckResult.Healthy());
}
```

`Program.cs`: `builder.Services.AddSingleton<McpFeature>();` beside `ApiKeyFeature`; `.AddCheck<McpHealthCheck>("mcp")` after `"api_keys"`;
`app.Services.GetRequiredService<McpFeature>().Start();` on the line after `ApiKeyFeature`'s `Start()`. Add `using Auth.Server.Agents;`.

`deploy/.env.prod.example` (LF): after the frontend URL lines,

```
# Spec 0023: MCP authorization, read only while the manifest has mcp.enabled: true.
AUTH_MCP_RESOURCE=
AUTH_FRONTEND_AGENT_CONSENT_URL=
```

`deploy/docker-compose.prod.yml` (LF), in the Auth-Core service's `environment`, beside the other frontend URLs:

```yaml
      Auth__Mcp__Resources__0: ${AUTH_MCP_RESOURCE:-}
      Auth__App__FrontendUrls__AgentConsent: ${AUTH_FRONTEND_AGENT_CONSENT_URL:-}
```

`AuthAppFactory.cs`:

```csharp
    /// <summary>Spec 0023: the test values of plan 0023, M4.</summary>
    public const string McpResource = "http://localhost:8080/mcp";

    public const string McpConsentUrl = "http://localhost:8080/connect-agent";

    public static string McpBlock(bool selfRegistration = true, bool dynamicRegistration = true) =>
        $"\nmcp:\n  enabled: true\n  self_registration: {(selfRegistration ? "true" : "false")}\n  dynamic_registration: {(dynamicRegistration ? "true" : "false")}\n";

    public const string McpManifest = DefaultManifest + "\nmcp:\n  enabled: true\n";

    /// <summary>Turns the feature on: the block appended to this host's manifest, one resource and the consent URL.</summary>
    public AuthAppFactory WithMcp(bool selfRegistration = true, bool dynamicRegistration = true)
    {
        File.AppendAllText(ManifestPath, McpBlock(selfRegistration, dynamicRegistration));
        return WithSetting(McpSettings.ResourcesKey + ":0", McpResource).WithSetting(McpSettings.ConsentUrlKey, McpConsentUrl);
    }
```

The `AUTH_TESTS_MCP` hook (plan 0023, M7), in the method that builds the host (`ConfigureWebHost`), before the settings are handed to the
configuration:

```csharp
        // Plan 0023, M7: AUTH_TESTS_MCP=on runs any suite with the feature on. The block is appended once, at build time, so a test's own
        // WithManifest still decides the rest of the file.
        if (string.Equals(Environment.GetEnvironmentVariable("AUTH_TESTS_MCP"), "on", StringComparison.Ordinal)
            && File.Exists(ManifestPath)
            && !File.ReadAllText(ManifestPath).Contains("\nmcp:", StringComparison.Ordinal))
        {
            File.AppendAllText(ManifestPath, McpBlock());
            _settings[McpSettings.ResourcesKey + ":0"] = McpResource;
            _settings[McpSettings.ConsentUrlKey] = McpConsentUrl;
        }
```

Also pin the two keys to blank in the constructor, beside the provider keys, so no machine variable reaches a test host:
`_settings[McpSettings.ConsentUrlKey] = "";` and `_settings[McpSettings.ResourcesKey + ":0"] = "";`. `McpSettings.Load` reads blank as
missing, which `McpConfigTests.A_broken_key_turns_the_feature_off_and_health_names_it` relies on.

`SessionTestBase.cs`: today `InitializeAsync` calls `SessionApi.CreateClient(Factory)`, which builds the host, so a `Factory.With...` call
in a test body comes too late. The MCP tests configure the host in the test body (each theory row its own manifest), so the client is made
at first use:

```csharp
    private HttpClient? _client;

    /// <summary>Made at first use, so a test may configure <see cref="Factory"/> in its body before its first request.</summary>
    protected HttpClient Client => _client ??= SessionApi.CreateClient(Factory);

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public virtual async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        await Factory.DisposeAsync();
        GC.SuppressFinalize(this);
    }
```

The rule for every test of this plan: configure the host (`WithMcp`, `WithSetting`, `WithRemoteAddressHeader`, `WithServices`) before the
first use of `Client`, `Factory.Services` or `InDbAsync`. An existing test that configures in its constructor is unaffected; one that reads
`Client` in its constructor still builds the host there. Run the whole suite once in Step 4 (in the background, as Global Constraints say)
to show no existing class depended on the early build; name any class that did and stop.

- [ ] **Step 4: Run them and see them pass**

Run: build; `--filter-class "*ManifestParserTests"`, `"*McpManifestTests"`, `"*ResourceUrisTests"`, `"*McpConfigTests"`; then
`"*ManifestActivationTests"`, `"*ManifestApiKeysTests"`, `"*HealthMethodsTests"`, `"*ApiKeyFeatureOffTests"`.
Expected: all green.

Teeth: `A_bad_mcp_block_is_refused` (the `!!bool` case) goes red when `McpBlockError` drops `IsPlain(value)`;
`An_off_block_stores_as_in_0_6_0` goes red when `ToJson` writes `StoredMcp` for an off block;
`A_requested_resource_is_normalized_only...` (the `/a/../mcp` case) goes red when `Normalize` returns `new Uri(normalized).ToString()`;
`A_broken_key_turns_the_feature_off...` (the other-origin case) goes red when the origin comparison is removed;
`An_http_resource_outside_development_turns_the_feature_off` goes red when `Load` passes `true` for `isDevelopment` to
`ResourceUris.IsConfigurable`; `A_complete_configuration_turns_the_feature_on...` goes red when `LogOn` is removed (the positive control
fails, which proves the capture is read).

- [ ] **Step 5: Hand back** (the orchestrator commits `feat(mcp): the manifest block, the configuration and health`)

---

### Task 3: Storage, migration and audit kinds

Criterion 28. Four tables, one widened column, six audit kinds. No code writes the tables yet.

**Files:**
- Create: `src/Auth.Infrastructure/Persistence/AgentClient.cs`, `AgentClientHostBlock.cs`, `AgentGrant.cs`, `PendingAgentRequest.cs`
- Modify: `src/Auth.Infrastructure/Persistence/AuthDbContext.cs` (four `DbSet`s, their configuration, the OpenIddict `ClientId` width)
- Create: migration `AddAgentAuthorization` (generated), and the regenerated `AuthDbContextModelSnapshot.cs`
- Modify: `src/Auth.Server/Audit/AuditKinds.cs` (six constants, `All`)
- Modify: the test that pins `AuditKinds.All`'s count (find it: `grep -rn "AuditKinds.All" tests`), 37 to 43
- Create: `tests/Auth.IntegrationTests/AgentStorageTests.cs`, `tests/Auth.IntegrationTests/UpgradeToAgentAuthorizationTests.cs`

**Interfaces:**
- Produces (namespace `Auth.Infrastructure.Persistence`):
  - `AgentClient`: `ApplicationId` (string, key), `ClientId` (string, 512, unique), `Method` (string), `Name`, `ClientUri?`,
    `RegisteredFrom?`, `RegisteredAt`, `MetadataExpiresAt?`, `LastUsedAt?`, `BlockedAt?`; consts `AgentClient.MetadataDocument =
    "metadata_document"`, `Dynamic = "dynamic"`, `Operator = "operator"`.
  - `AgentClientHostBlock`: `Host` (key), `BlockedAt`.
  - `AgentGrant`: `Id` (Guid), `AuthorizationId` (string, unique), `UserId`, `CompanyId`, `MembershipJoinedAt`, `ApplicationId`, `Resource`,
    `Permissions` (`string[]`), `SecurityStamp`, `CreatedAt`, `ExpiresAt`, `RefreshExpiresAt`, `FirstUsedAt?`, `LastUsedAt?`, `RevokedAt?`,
    `RevokedReason?`; `AgentGrant.Reasons` (the eight reasons) and a const per reason (`ReasonPerson`, `ReasonAdmin`, `ReasonClientBlocked`,
    `ReasonReplaced`, `ReasonMembershipEnded`, `ReasonExpired`, `ReasonIdle`, `ReasonEnded`).
  - `PendingAgentRequest`: `Id` (Guid), `HandleHash` (`byte[]`, unique), `BindingHash` (`byte[]`), `CookieLabel` (string, 8),
    `ApplicationId`, `Parameters` (string, `jsonb`), `Resource`, `RequestedPermissions` (`string[]`), `UserId?`, `Decision?`, `CompanyId?`,
    `ApprovedPermissions` (`string[]?`), `TicketHash` (`byte[]?`, unique), `TicketExpiresAt?`, `ConsumedAt?`, `CreatedAt`, `ExpiresAt`;
    consts `Approved = "approved"`, `Denied = "denied"`.
  - `AuthDbContext.AgentClients`, `AgentClientHostBlocks`, `AgentGrants`, `PendingAgentRequests`.
  - `AuditKinds.AgentClientAdded = "agent_client.added"`, `AgentClientBlocked = "agent_client.blocked"`,
    `AgentClientUnblocked = "agent_client.unblocked"`, `AgentConsentGranted = "agent.consent_granted"`,
    `AgentConsentDenied = "agent.consent_denied"`, `AgentGrantRevoked = "agent.grant_revoked"`.

- [ ] **Step 1: Probe the OpenIddict column (To verify: `OpenIddictApplications.ClientId`)**

Run: `grep -n "ClientId" src/Auth.Infrastructure/Persistence/Migrations/AuthDbContextModelSnapshot.cs | head -5`.
Expected: `.HasMaxLength(100)` on the `OpenIddictEntityFrameworkCoreApplication` entity's `ClientId`. Then, after Step 3's model change,
`dotnet ef migrations add AddAgentAuthorization ...` must produce `AlterColumn<string>(name: "ClientId", table: "OpenIddictApplications",
maxLength: 512, ... oldMaxLength: 100)`. If the generated migration has no such `AlterColumn` (OpenIddict's configuration applied after
`OnModelCreating` wins), stop and report: the width needs a model customizer, which this plan does not write.

- [ ] **Step 2: Write the failing tests**

`tests/Auth.IntegrationTests/AgentStorageTests.cs`:

```csharp
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using OpenIddict.Abstractions;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 28: the four tables, the widened column and the cascades.</summary>
public sealed class AgentStorageTests(PostgresFixture postgres, KeyMaterialFixture keys) : TenancyTestBase(postgres, keys)
{
    [Theory]
    [InlineData("OpenIddictApplications")]
    [InlineData("AgentClients")]
    public async Task The_client_id_column_holds_512_characters(string table)
    {
        var width = await InDbAsync(db => db.Database
            .SqlQuery<int>($"""SELECT character_maximum_length AS "Value" FROM information_schema.columns WHERE table_name = {table} AND column_name = 'ClientId'""")
            .SingleAsync());

        Assert.Equal(512, width);
    }

    [Fact]
    public async Task A_512_character_client_id_round_trips_through_both_tables()
    {
        var clientId = LongClientId(512);

        var applicationId = await StoredClientAsync(clientId);

        using var scope = Factory.Services.CreateScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var application = await applications.FindByIdAsync(applicationId);
        Assert.Equal(clientId, await applications.GetClientIdAsync(application!));
        Assert.Equal(clientId, await InDbAsync(db => db.AgentClients.Where(c => c.ApplicationId == applicationId).Select(c => c.ClientId).SingleAsync()));
    }

    [Fact]
    public async Task A_513_character_client_id_is_refused_by_the_application_table()
    {
        var refused = await Assert.ThrowsAnyAsync<DbUpdateException>(() => StoredClientAsync(LongClientId(513)));

        Assert.Equal(PostgresErrorCodes.StringDataRightTruncation, Assert.IsType<PostgresException>(refused.GetBaseException()).SqlState);
    }

    [Fact]
    public async Task A_513_character_client_id_is_refused_by_the_agent_client_table()
    {
        // The application keeps a short id, so only the AgentClients column is tested.
        var applicationId = await StoredClientAsync();
        await InDbAsync(db => db.AgentClients.Where(c => c.ApplicationId == applicationId).ExecuteDeleteAsync());

        var refused = await Assert.ThrowsAsync<DbUpdateException>(() => InDbAsync(async db =>
        {
            db.AgentClients.Add(new AgentClient
            {
                ApplicationId = applicationId, ClientId = LongClientId(513), Method = AgentClient.MetadataDocument, Name = "Test agent",
                RegisteredAt = DateTimeOffset.UtcNow,
            });
            return await db.SaveChangesAsync();
        }));

        Assert.Equal(PostgresErrorCodes.StringDataRightTruncation, Assert.IsType<PostgresException>(refused.InnerException).SqlState);
    }

    [Fact]
    public async Task A_client_name_holds_its_maximum_and_not_one_more()
    {
        var applicationId = await StoredClientAsync();
        await InDbAsync(db => db.AgentClients.Where(c => c.ApplicationId == applicationId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Name, new string('n', AgentClient.NameMaxLength))));

        var refused = await Assert.ThrowsAsync<PostgresException>(() => InDbAsync(db => db.AgentClients.Where(c => c.ApplicationId == applicationId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Name, new string('n', AgentClient.NameMaxLength + 1)))));

        Assert.Equal(PostgresErrorCodes.StringDataRightTruncation, refused.SqlState);
    }

    [Fact]
    public async Task A_grant_goes_with_its_company_its_account_and_its_authorization()
    {
        var company = await CreateCompanyAsync("Acme");
        var userId = await AddMemberAsync(company, "a@example.com", "user");
        var first = await StoredGrantAsync(userId, company);
        var second = await StoredGrantAsync(userId, company);
        var third = await StoredGrantAsync(userId, company);

        await InDbAsync(async db =>
        {
            var authorizations = Factory.Services.CreateScope().ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>();
            await authorizations.DeleteAsync((await authorizations.FindByIdAsync(first.AuthorizationId))!);
            return 0;
        });
        Assert.False(await InDbAsync(db => db.AgentGrants.AnyAsync(g => g.Id == first.Id)));

        await InDbAsync(db => db.Companies.Where(c => c.Id == company).ExecuteDeleteAsync());
        Assert.False(await InDbAsync(db => db.AgentGrants.AnyAsync(g => g.Id == second.Id || g.Id == third.Id)));
    }

    [Fact]
    public async Task A_grant_goes_with_its_account()
    {
        var company = await CreateCompanyAsync("Acme");
        var userId = await AddMemberAsync(company, "a@example.com", "user");
        var grant = await StoredGrantAsync(userId, company);

        await InDbAsync(db => db.Users.Where(u => u.Id == userId).ExecuteDeleteAsync());

        Assert.False(await InDbAsync(db => db.AgentGrants.AnyAsync(g => g.Id == grant.Id)));
    }

    [Fact]
    public async Task An_application_with_a_grant_cannot_be_deleted_under_it()
    {
        var company = await CreateCompanyAsync("Acme");
        var userId = await AddMemberAsync(company, "a@example.com", "user");
        var grant = await StoredGrantAsync(userId, company);

        // AgentGrants.ApplicationId is restrict: the pruner deletes a client only after its grants are gone.
        var refused = await Assert.ThrowsAsync<PostgresException>(() => InDbAsync(db =>
            db.Database.ExecuteSqlRawAsync("DELETE FROM \"OpenIddictApplications\" WHERE \"Id\" = {0}", grant.ApplicationId)));

        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, refused.SqlState);
    }

    [Fact]
    public async Task The_partial_unique_index_allows_an_unredeemed_grant_beside_a_live_one()
    {
        var company = await CreateCompanyAsync("Acme");
        var userId = await AddMemberAsync(company, "a@example.com", "user");
        var live = await StoredGrantAsync(userId, company, firstUsed: true);

        var fresh = await StoredGrantAsync(userId, company, firstUsed: false, applicationId: live.ApplicationId);
        var duplicate = await Assert.ThrowsAsync<DbUpdateException>(() =>
            StoredGrantAsync(userId, company, firstUsed: true, applicationId: live.ApplicationId));

        Assert.NotEqual(live.Id, fresh.Id);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(duplicate.InnerException).SqlState);
    }

    [Theory]
    [InlineData("Method", "nobody")]
    [InlineData("RevokedReason", "because")]
    public async Task The_check_constraints_refuse_an_unknown_value(string column, string value)
    {
        var company = await CreateCompanyAsync("Acme");
        var userId = await AddMemberAsync(company, "a@example.com", "user");
        var grant = await StoredGrantAsync(userId, company);
        var table = column == "Method" ? "AgentClients" : "AgentGrants";
        var key = column == "Method" ? "ApplicationId" : "Id";
        var id = column == "Method" ? (object)grant.ApplicationId : grant.Id;

        var refused = await Assert.ThrowsAsync<PostgresException>(() => InDbAsync(db =>
            db.Database.ExecuteSqlRawAsync($"UPDATE \"{table}\" SET \"{column}\" = {{0}} WHERE \"{key}\" = {{1}}", value, id)));

        Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
    }

    /// <summary>A metadata-document URL of exactly <paramref name="length"/> characters.</summary>
    private static string LongClientId(int length) => "https://agent.example/" + new string('a', length - "https://agent.example/".Length);

    /// <summary>An application and its AgentClients row, written through the OpenIddict manager and the DbContext; returns the application id.</summary>
    private async Task<string> StoredClientAsync(string? clientId = null)
    {
        using var scope = Factory.Services.CreateScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();

        clientId ??= "c" + Guid.NewGuid().ToString("N")[..23];
        var application = await applications.CreateAsync(new OpenIddictApplicationDescriptor
        {
            ClientId = clientId, ClientType = OpenIddictConstants.ClientTypes.Public, ConsentType = OpenIddictConstants.ConsentTypes.Explicit,
        });
        var applicationId = (await applications.GetIdAsync(application))!;
        db.AgentClients.Add(new AgentClient
        {
            ApplicationId = applicationId, ClientId = clientId, Method = AgentClient.Dynamic, Name = "Test agent",
            RegisteredAt = DateTimeOffset.UtcNow, RegisteredFrom = "203.0.113.7/32",
        });
        await db.SaveChangesAsync();
        return applicationId;
    }

    /// <summary>An application, its AgentClients row, a permanent authorization and a grant, written straight to the tables.</summary>
    private async Task<AgentGrant> StoredGrantAsync(Guid userId, Guid companyId, bool firstUsed = false, string? applicationId = null)
    {
        applicationId ??= await StoredClientAsync();

        using var scope = Factory.Services.CreateScope();
        var authorizations = scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();

        var authorization = await authorizations.CreateAsync(new OpenIddictAuthorizationDescriptor
        {
            ApplicationId = applicationId, Subject = userId.ToString(), Status = OpenIddictConstants.Statuses.Valid,
            Type = OpenIddictConstants.AuthorizationTypes.Permanent, CreationDate = DateTimeOffset.UtcNow,
        });
        var now = DateTimeOffset.UtcNow;
        var grant = new AgentGrant
        {
            Id = Guid.NewGuid(), AuthorizationId = (await authorizations.GetIdAsync(authorization))!, UserId = userId, CompanyId = companyId,
            MembershipJoinedAt = now, ApplicationId = applicationId, Resource = AuthAppFactory.McpResource, Permissions = ["reports:read"],
            SecurityStamp = "stamp", CreatedAt = now, ExpiresAt = now.AddDays(90), RefreshExpiresAt = now.AddDays(14),
            FirstUsedAt = firstUsed ? now : null,
        };
        db.AgentGrants.Add(grant);
        await db.SaveChangesAsync();
        return grant;
    }
}
```

The OpenIddict application's `Id` column is text (`string` keys, see `AuthDbContext`); `{0}` binds the string. Deleting the
`AgentClients` row alone is allowed: nothing references it. The 513-character test on the application table goes through the OpenIddict
manager, which saves through EF Core; `GetBaseException()` reaches the `PostgresException` whether or not the store wraps the
`DbUpdateException`. If the manager refuses the id before the database does (an `ArgumentException` or a validation error), stop and report:
then the width is not the limit, and the plan's 512-character rule needs another place.

Criterion 28's existing-row test runs the real migration on data. It goes in its own class, because it builds a database at the last
migration before this plan (the pattern of `UpgradeToSpaceKindsTests`):

`tests/Auth.IntegrationTests/UpgradeToAgentAuthorizationTests.cs`:

```csharp
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 28: a 0.6.0 database takes the migration and keeps what it holds.</summary>
public sealed class UpgradeToAgentAuthorizationTests(PostgresFixture postgres, KeyMaterialFixture keys)
{
    private const string LastMigrationOf060 = "20261206132311_AddApiKeyCreator";

    [Fact]
    public async Task Rows_made_before_the_migration_are_unchanged_and_the_live_grant_index_is_partial()
    {
        await using var factory = new AuthAppFactory(postgres, keys);   // never built: only its connection string is used
        var options = new DbContextOptionsBuilder<AuthDbContext>().UseNpgsql(factory.ConnectionString).UseOpenIddict().Options;
        var cancellation = TestContext.Current.CancellationToken;
        var company = Guid.NewGuid();
        var clientId = new string('k', 100);   // the old column's full width

        await using (var old = new AuthDbContext(options))
        {
            await old.GetService<IMigrator>().MigrateAsync(LastMigrationOf060, cancellation);
            await old.Database.ExecuteSqlAsync(
                $"""INSERT INTO "Companies" ("Id", "Name", "CreatedAt") VALUES ({company}, 'Acme', now())""", cancellation);
            await old.Database.ExecuteSqlAsync(
                $"""INSERT INTO "OpenIddictApplications" ("Id", "ClientId", "ClientType", "RedirectUris") VALUES ('app-1', {clientId}, 'public', '["https://app.example/cb"]')""",
                cancellation);
        }

        await using (var upgraded = new AuthDbContext(options))
        {
            await upgraded.Database.MigrateAsync(cancellation);

            Assert.Equal("Acme", await upgraded.Companies.Where(c => c.Id == company).Select(c => c.Name).SingleAsync(cancellation));
            var row = await upgraded.Database
                .SqlQuery<string>($"""SELECT "ClientId" || '|' || "ClientType" || '|' || "RedirectUris" AS "Value" FROM "OpenIddictApplications" WHERE "Id" = 'app-1'""")
                .SingleAsync(cancellation);
            Assert.Equal(clientId + "|public|[\"https://app.example/cb\"]", row);

            // The partial unique index of Decision 22 exists with its predicate (a model without HasFilter makes a plain unique index).
            var definition = await upgraded.Database
                .SqlQuery<string>($"""SELECT indexdef AS "Value" FROM pg_indexes WHERE tablename = 'AgentGrants' AND indexdef LIKE 'CREATE UNIQUE INDEX%' AND indexdef LIKE '%"UserId"%'""")
                .SingleAsync(cancellation);
            Assert.Contains("WHERE ((\"RevokedAt\" IS NULL) AND (\"FirstUsedAt\" IS NOT NULL))", definition, StringComparison.Ordinal);
        }
    }
}
```

The `indexdef` text is PostgreSQL's own rendering of the filter: `WHERE (("RevokedAt" IS NULL) AND ("FirstUsedAt" IS NOT NULL))`. If the
first run shows other parentheses, copy the rendering from the failure message once and say so in the hand-back; do not loosen the
assertion to a bare `Contains("WHERE")`. The violation half of the index check is `The_partial_unique_index_allows_an_unredeemed_grant_beside_a_live_one`
above: two live rows of the same person, company, client and resource raise a unique violation. The class has no `[Collection]`
attribute, as `UpgradeToSpaceKindsTests` (Global Constraints, the assembly fixtures).

In Step 5 also run
`dotnet ef migrations script AddApiKeyCreator AddAgentAuthorization --project src/Auth.Infrastructure --startup-project src/Auth.Server`
and read the script: it holds `ALTER TABLE "OpenIddictApplications" ALTER COLUMN "ClientId" TYPE character varying(512)`, four
`CREATE TABLE`, their indexes and constraints, and no `UPDATE`, `DELETE` or `DROP` of an existing object other than the column type.
Quote the line count of the script in the hand-back.

- [ ] **Step 3: Write the code**

`src/Auth.Infrastructure/Persistence/AgentClient.cs`:

```csharp
namespace Auth.Infrastructure.Persistence;

/// <summary>
/// Spec 0023 → Storage: what Auth-Core knows of an agent's client beside its OpenIddict application. Gone with the application.
/// </summary>
public sealed class AgentClient
{
    public const string MetadataDocument = "metadata_document";
    public const string Dynamic = "dynamic";
    public const string Operator = "operator";

    /// <summary>The width of <see cref="Name"/>; the registration's name rule (Task 7) uses the same constant.</summary>
    public const int NameMaxLength = 100;

    public required string ApplicationId { get; init; }

    public required string ClientId { get; init; }

    public required string Method { get; init; }

    public required string Name { get; set; }

    public string? ClientUri { get; set; }

    /// <summary>The /32 or /64 prefix that registered or first named the client; null once a grant of it is redeemed, and for operator clients.</summary>
    public string? RegisteredFrom { get; set; }

    /// <summary>The registration, or for a metadata-document client the last fetch of its document (Task 10); the pruner's hour runs from it.</summary>
    public required DateTimeOffset RegisteredAt { get; set; }

    public DateTimeOffset? MetadataExpiresAt { get; set; }

    public DateTimeOffset? LastUsedAt { get; set; }

    public DateTimeOffset? BlockedAt { get; set; }
}
```

`AgentClientHostBlock.cs`:

```csharp
namespace Auth.Infrastructure.Persistence;

/// <summary>Spec 0023 → Operator commands: a host the operator blocked, lowercase.</summary>
public sealed class AgentClientHostBlock
{
    public required string Host { get; init; }

    public required DateTimeOffset BlockedAt { get; init; }
}
```

`AgentGrant.cs`:

```csharp
namespace Auth.Infrastructure.Persistence;

/// <summary>Spec 0023 → Storage: one person's consent to one client, in one company, for one MCP server.</summary>
public sealed class AgentGrant
{
    public const string ReasonPerson = "person";
    public const string ReasonAdmin = "admin";
    public const string ReasonClientBlocked = "client_blocked";
    public const string ReasonReplaced = "replaced";
    public const string ReasonMembershipEnded = "membership_ended";
    public const string ReasonExpired = "expired";
    public const string ReasonIdle = "idle";
    public const string ReasonEnded = "ended";

    public static readonly string[] Reasons =
        [ReasonPerson, ReasonAdmin, ReasonClientBlocked, ReasonReplaced, ReasonMembershipEnded, ReasonExpired, ReasonIdle, ReasonEnded];

    public required Guid Id { get; init; }

    public required string AuthorizationId { get; init; }

    public required Guid UserId { get; init; }

    public required Guid CompanyId { get; init; }

    public required DateTimeOffset MembershipJoinedAt { get; init; }

    public required string ApplicationId { get; init; }

    public required string Resource { get; init; }

    public required string[] Permissions { get; init; }

    public required string SecurityStamp { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    public required DateTimeOffset RefreshExpiresAt { get; set; }

    public DateTimeOffset? FirstUsedAt { get; set; }

    public DateTimeOffset? LastUsedAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public string? RevokedReason { get; set; }
}
```

`PendingAgentRequest.cs`:

```csharp
namespace Auth.Infrastructure.Persistence;

/// <summary>
/// Spec 0023 → Authorization endpoint, step 2: a checked authorization request waiting for the person's decision. Holds hashes only.
/// </summary>
public sealed class PendingAgentRequest
{
    public const string Approved = "approved";
    public const string Denied = "denied";

    public required Guid Id { get; init; }

    public required byte[] HandleHash { get; init; }

    public required byte[] BindingHash { get; init; }

    public required string CookieLabel { get; init; }

    public required string ApplicationId { get; init; }

    /// <summary>The checked OAuth parameters, as a JSON object of strings (<c>jsonb</c>).</summary>
    public required string Parameters { get; init; }

    public required string Resource { get; init; }

    public required string[] RequestedPermissions { get; init; }

    public Guid? UserId { get; set; }

    public string? Decision { get; set; }

    public Guid? CompanyId { get; set; }

    public string[]? ApprovedPermissions { get; set; }

    public byte[]? TicketHash { get; set; }

    public DateTimeOffset? TicketExpiresAt { get; set; }

    public DateTimeOffset? ConsumedAt { get; set; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }
}
```

`AuthDbContext.cs`: four `DbSet`s beside `ApiKeys` (`AgentClients`, `AgentClientHostBlocks`, `AgentGrants`, `PendingAgentRequests`), and in
`OnModelCreating`, after the `ApiKey` block:

```csharp
        // Spec 0023 → Storage: a metadata-document URL is the client id, up to 512 characters. Applied after OpenIddict's own configuration of
        // the entity (100), so the snapshot and the migration agree; the unique index stays.
        builder.Entity<OpenIddictEntityFrameworkCoreApplication>().Property(a => a.ClientId).HasMaxLength(512);

        builder.Entity<AgentClient>(client =>
        {
            client.HasKey(c => c.ApplicationId);
            client.HasOne<OpenIddictEntityFrameworkCoreApplication>().WithOne().HasForeignKey<AgentClient>(c => c.ApplicationId)
                .OnDelete(DeleteBehavior.Cascade);
            client.Property(c => c.ClientId).HasMaxLength(512);
            client.HasIndex(c => c.ClientId).IsUnique();
            client.Property(c => c.Method).HasMaxLength(20);
            client.ToTable(t => t.HasCheckConstraint("CK_AgentClients_Method", "\"Method\" IN ('metadata_document', 'dynamic', 'operator')"));
            client.Property(c => c.Name).HasMaxLength(AgentClient.NameMaxLength);
            client.Property(c => c.ClientUri).HasMaxLength(2000);
            client.Property(c => c.RegisteredFrom).HasMaxLength(64);
            // The two caps count the clients that still hold a prefix.
            client.HasIndex(c => c.RegisteredFrom).HasFilter("\"RegisteredFrom\" IS NOT NULL");
        });

        builder.Entity<AgentClientHostBlock>(block =>
        {
            block.HasKey(b => b.Host);
            block.Property(b => b.Host).HasMaxLength(253);
        });

        builder.Entity<AgentGrant>(grant =>
        {
            grant.HasKey(g => g.Id);
            grant.Property(g => g.Id).ValueGeneratedNever();
            grant.HasIndex(g => g.AuthorizationId).IsUnique();
            grant.HasOne<OpenIddictEntityFrameworkCoreAuthorization>().WithMany().HasForeignKey(g => g.AuthorizationId).OnDelete(DeleteBehavior.Cascade);
            // Plan 0023, M8: the account's grants go with the account.
            grant.HasOne<ApplicationUser>().WithMany().HasForeignKey(g => g.UserId).OnDelete(DeleteBehavior.Cascade);
            grant.HasOne<Company>().WithMany().HasForeignKey(g => g.CompanyId).OnDelete(DeleteBehavior.Cascade);
            grant.HasOne<OpenIddictEntityFrameworkCoreApplication>().WithMany().HasForeignKey(g => g.ApplicationId).OnDelete(DeleteBehavior.Restrict);
            grant.Property(g => g.Resource).HasMaxLength(2000);
            grant.Property(g => g.RevokedReason).HasMaxLength(20);
            grant.ToTable(t => t.HasCheckConstraint(
                "CK_AgentGrants_RevokedReason",
                "\"RevokedReason\" IS NULL OR \"RevokedReason\" IN ('person', 'admin', 'client_blocked', 'replaced', 'membership_ended', 'expired', 'idle', 'ended')"));
            // One live grant per person, company, client and resource (Decision 22); an unredeemed one may stand beside it.
            grant.HasIndex(g => new { g.UserId, g.CompanyId, g.ApplicationId, g.Resource }).IsUnique()
                .HasFilter("\"RevokedAt\" IS NULL AND \"FirstUsedAt\" IS NOT NULL");
            grant.HasIndex(g => g.CompanyId);
            grant.HasIndex(g => g.ApplicationId);
        });

        builder.Entity<PendingAgentRequest>(request =>
        {
            request.HasKey(r => r.Id);
            request.Property(r => r.Id).ValueGeneratedNever();
            request.HasIndex(r => r.HandleHash).IsUnique();
            request.HasIndex(r => r.TicketHash).IsUnique();
            request.Property(r => r.CookieLabel).HasMaxLength(8);
            request.HasOne<OpenIddictEntityFrameworkCoreApplication>().WithMany().HasForeignKey(r => r.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            // Plan 0023, M8.
            request.HasOne<ApplicationUser>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
            request.Property(r => r.Parameters).HasColumnType("jsonb");
            request.Property(r => r.Resource).HasMaxLength(2000);
            request.Property(r => r.Decision).HasMaxLength(10);
            request.ToTable(t => t.HasCheckConstraint("CK_PendingAgentRequests_Decision", "\"Decision\" IS NULL OR \"Decision\" IN ('approved', 'denied')"));
            // The pruner selects by expiry.
            request.HasIndex(r => r.ExpiresAt);
        });
```

`PendingAgentRequests.CompanyId` has no foreign key: a company deleted after approval is found at the second arrival and answered
`access_denied` (Review Focus 4).

Generate the migration (Global Constraints, the migration command), then read it: the `AlterColumn` of Step 1, four `CreateTable`, the
indexes and the three check constraints. Nothing else. Line endings: CRLF, as the other migrations.

`AuditKinds.cs`: the six constants with one-line comments (spec 0023 → Audit events), appended to `All`.

- [ ] **Step 4: Run them and see them pass**

Run: build; `--filter-class "*AgentStorageTests"`; `--filter-class "*UpgradeToAgentAuthorizationTests"`; then `"*AuditKindsTests"` (or the class found in Files) and `"*MigrationTests"` if it
exists (`ls tests/Auth.IntegrationTests | grep -i migration`).
Expected: all green.

Teeth, each in a scratch run with the migration regenerated, then restored (never commit a scratch migration):
- the `OpenIddictEntityFrameworkCoreApplication` `HasMaxLength(512)` line removed: `The_client_id_column_holds_512_characters("OpenIddictApplications")`,
  `A_512_character_client_id_round_trips_through_both_tables` and `A_513_character_client_id_is_refused_by_the_application_table` go red;
- the `AgentClient` `ClientId` `HasMaxLength(512)` line removed: `The_client_id_column_holds_512_characters("AgentClients")` and
  `A_513_character_client_id_is_refused_by_the_agent_client_table` go red;
- `HasMaxLength(AgentClient.NameMaxLength)` removed: `A_client_name_holds_its_maximum_and_not_one_more` goes red;
- `HasFilter` on the live-grant index removed: `The_partial_unique_index...` and
  `Rows_made_before_the_migration_are_unchanged_and_the_live_grant_index_is_partial` go red;
- the `UserId` foreign key set to `Restrict`: `A_grant_goes_with_its_account` goes red.
Record each in the hand-back.

- [ ] **Step 5: Read the migration script** (Step 2's last paragraph) and quote its line count.

- [ ] **Step 6: Hand back** (the orchestrator commits `feat(mcp): storage for agent clients, grants and pending requests`)

---

### Task 4: The switch and the OpenIddict wiring

Criteria 1, 2 and 4 (the answers). After this task, with the feature on, the three OpenIddict endpoints exist but answer only what
OpenIddict answers by itself; the endpoints of later tasks are not mapped yet. With the feature off, nothing differs from 0.6.0.

**Files:**
- Create: `src/Auth.Server/Agents/McpPaths.cs`, `src/Auth.Server/Agents/McpSwitchHandlers.cs`
- Modify: `src/Auth.Server/Tokens/OpenIddictSetup.cs`
- Modify: `src/Auth.Server/Login/LoginResponseShaper.cs` (skip `/auth/oauth/token`)
- Modify: `src/Auth.Server/Sessions/SessionResponseHandler.cs` (skip `/auth/oauth/token`)
- Create: `tests/Auth.IntegrationTests/McpFeatureOffTests.cs`, `tests/Auth.IntegrationTests/Infrastructure/McpHost.cs`
- Modify: `tests/Auth.IntegrationTests/McpExistingFlowsTests.cs` (the feature-on half)
- Modify: `tests/Auth.IntegrationTests/McpConfigTests.cs` (one test: a broken key answers as unmapped)

**Interfaces:**
- Consumes: `McpFeature.Enabled`, `AuthAppFactory.WithMcp` (Task 2), `ContractShape.OfAsync` (Task 1).
- Produces:
  - `McpPaths`: `Authorize = "/auth/oauth/authorize"`, `Token = "/auth/oauth/token"`, `Register = "/auth/oauth/register"`,
    `Requests = "/auth/oauth/requests"`, `OAuthPrefix = "/auth/oauth"`, `AccountAgents = "/auth/account/agents"`,
    `OrgAgents = "/auth/org/agents"`, `AuthorizationServerMetadata = "/.well-known/oauth-authorization-server/auth"`,
    `OpenIdAppendedMetadata = "/.well-known/openid-configuration/auth"`, `OpenIdMetadata = "/auth/.well-known/openid-configuration"`,
    `static IReadOnlyList<string> Metadata` (the three), `static bool IsMetadata(PathString)`, `static bool IsCors(PathString)` (the five
    CORS paths), `static bool IsToken(PathString)`.
  - `McpAuthorizationSwitch`, `McpConfigurationSwitch`, `McpTokenSwitch` (each with `Descriptor`).
  - `McpHost` (tests): `static AuthAppFactory WithMcp(this AuthAppFactory factory, ...)` is Task 2's; `McpHost.Fingerprint(HttpResponseMessage)`
    moves here from Task 1's pattern (status, content type, body) for the unmapped comparisons.

- [ ] **Step 1: Probes (To verify: the switch, the handler order, the builder calls)**

Before writing the switch, check in the package, without changing code:

1. `OpenIddictServerAspNetCoreHandlers.ExtractGetOrPostRequest<OpenIddictServerEvents.ExtractAuthorizationRequestContext>.Descriptor.Order`
   and `ExtractGetRequest<OpenIddictServerEvents.ExtractConfigurationRequestContext>.Descriptor.Order` exist (they are the orders the two
   switches run before). Probe: add a `[Fact]` named `Probe_orders` to `McpFeatureOffTests` that writes both expressions with
   `TestContext.Current.SendDiagnosticMessage` and asserts nothing; run it once; delete it. Record the two numbers in the hand-back.
2. That `context.SkipRequest()` in an `Extract*RequestContext` handler makes OpenIddict's ASP.NET Core host return without writing, so the
   rest of the pipeline answers: `McpFeatureOffTests` proves it byte for byte. If it answers anything else, stop and report.
3. `JsonLoginRequestHandler.Descriptor.Order` and `UnhandledTokenRequestGuard.Descriptor.Order` (= `+ 500`): `McpTokenSwitch` uses
   `JsonLoginRequestHandler.Descriptor.Order - 100`.

- [ ] **Step 2: Write the failing tests**

`tests/Auth.IntegrationTests/Infrastructure/McpHost.cs`:

```csharp
using System.Net.Http.Headers;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>Helpers of the spec 0023 tests (plan 0023). Later tasks add the flow helpers here.</summary>
public static class McpHost
{
    /// <summary>The paths of spec 0023, each with the unmapped path whose answer it must give while the feature is off.</summary>
    public static readonly (string Path, string Unmapped)[] OffPaths =
    [
        ("/auth/oauth/authorize", "/auth/no-such-path"),
        ("/auth/oauth/token", "/auth/no-such-path"),
        ("/auth/oauth/register", "/auth/no-such-path"),
        ("/auth/oauth/requests/abc", "/auth/no-such-path"),
        ("/auth/oauth/requests/abc/approve", "/auth/no-such-path"),
        ("/auth/oauth/requests/abc/deny", "/auth/no-such-path"),
        ("/auth/account/agents", "/auth/no-such-path"),
        ("/auth/account/agents/abc", "/auth/no-such-path"),
        ("/auth/org/agents", "/auth/org/no-such-path"),
        ("/auth/org/agents/abc", "/auth/org/no-such-path"),
        ("/auth/.well-known/openid-configuration", "/auth/no-such-path"),
        ("/.well-known/oauth-authorization-server/auth", "/.well-known/no-such-path"),
        ("/.well-known/openid-configuration/auth", "/.well-known/no-such-path"),
    ];

    public static readonly HttpMethod[] Methods = [HttpMethod.Get, HttpMethod.Post, HttpMethod.Delete, HttpMethod.Options];

    /// <summary>What an unmapped answer is made of: status, the headers a client reads, the body.</summary>
    public static async Task<string> FingerprintAsync(HttpResponseMessage response)
    {
        ArgumentNullException.ThrowIfNull(response);

        var headers = string.Join(
            "\n",
            response.Headers.Concat(response.Content.Headers)
                .Where(h => h.Key is not ("Date" or "Content-Length"))
                .OrderBy(h => h.Key, StringComparer.Ordinal)
                .Select(h => h.Key + ": " + string.Join(",", h.Value)));
        return $"{(int)response.StatusCode}\n{headers}\n{await response.Content.ReadAsStringAsync()}";
    }

    public const string FormType = "application/x-www-form-urlencoded";
    public const string JsonType = "application/json";

    /// <summary>The body each path is sent in the off matrix: a form to the token path, JSON to every other path.</summary>
    public static (string Body, string ContentType) BodyFor(string path) =>
        string.Equals(path, "/auth/oauth/token", StringComparison.Ordinal)
            ? ("grant_type=authorization_code&code=x&client_id=y&redirect_uri=http%3A%2F%2F127.0.0.1%2Fcb&code_verifier=z", FormType)
            : ("""{"client_name":"x","redirect_uris":["http://127.0.0.1/cb"]}""", JsonType);

    public static HttpRequestMessage Request(HttpMethod method, string path, string? accessToken, string? body, string? contentType = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        if (body is not null)
        {
            ArgumentNullException.ThrowIfNull(contentType);
            request.Content = new StringContent(body, System.Text.Encoding.UTF8, contentType);
        }

        return request;
    }
}
```

`tests/Auth.IntegrationTests/McpFeatureOffTests.cs`:

```csharp
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0023, criterion 1: with the feature off, every path of the spec answers exactly as the unmapped path of its prefix, for GET, POST,
/// DELETE and OPTIONS, with and without a token; the token path never gets UnhandledTokenRequestGuard's 400; no auth_ar_ cookie.
/// </summary>
public sealed class McpFeatureOffTests(PostgresFixture postgres, KeyMaterialFixture keys) : SessionTestBase(postgres, keys)
{
    public static TheoryData<string> Manifests => new()
    {
        AuthAppFactory.DefaultManifest,
        AuthAppFactory.DefaultManifest + "\nmcp:\n  enabled: false\n",
    };

    [Theory]
    [MemberData(nameof(Manifests))]
    public async Task Every_path_answers_as_its_unmapped_path(string manifest)
    {
        Factory.WithManifest(manifest)
            .WithSetting("Auth:Mcp:Resources:0", AuthAppFactory.McpResource)
            .WithSetting("Auth:App:FrontendUrls:AgentConsent", AuthAppFactory.McpConsentUrl);
        var session = await SessionApi.LoginAsync(Client, Factory);

        foreach (var (path, unmapped) in McpHost.OffPaths)
        {
            foreach (var method in McpHost.Methods)
            {
                foreach (var token in new[] { null, session.AccessToken })
                {
                    var (shaped, contentType) = McpHost.BodyFor(path);
                    foreach (var body in new[] { null, shaped })
                    {
                        // The unmapped path gets the same body and type as the path it stands for, so only the path differs.
                        using var expected = await Client.SendAsync(McpHost.Request(method, unmapped, token, body, contentType));
                        using var actual = await Client.SendAsync(McpHost.Request(method, path, token, body, contentType));

                        Assert.True(
                            await McpHost.FingerprintAsync(expected) == await McpHost.FingerprintAsync(actual),
                            $"{method} {path} (token: {token is not null}, body: {body is not null}) differs from {unmapped}");
                        Assert.False(actual.Headers.TryGetValues("Set-Cookie", out var cookies)
                            && cookies.Any(c => c.StartsWith("auth_ar_", StringComparison.Ordinal)));
                    }
                }
            }
        }
    }

    [Fact]
    public async Task The_authorize_path_with_a_full_query_answers_as_unmapped()
    {
        const string query = "?response_type=code&client_id=x&redirect_uri=http%3A%2F%2F127.0.0.1%2Fcb&code_challenge=abc&code_challenge_method=S256";

        using var expected = await Client.GetAsync("/auth/no-such-path" + query);
        using var actual = await Client.GetAsync("/auth/oauth/authorize" + query);

        Assert.Equal(await McpHost.FingerprintAsync(expected), await McpHost.FingerprintAsync(actual));
    }

    [Fact]
    public async Task The_openapi_document_equals_the_feature_off_document()
    {
        // 0022's OpenApiSnapshotTests pins the committed snapshot on a Production host; here: the Development document of a host with the
        // block off equals the one of a host without the block. Each factory has its own manifest file, and each is configured before its
        // first request, so the two hosts are built from two configurations.
        const string offBlock = "\nmcp:\n  enabled: false\n";
        await using var without = new AuthAppFactory(postgres, keys);
        await using var off = new AuthAppFactory(postgres, keys).WithManifest(AuthAppFactory.DefaultManifest + offBlock);
        await using var on = new AuthAppFactory(postgres, keys).WithMcp();
        using var withoutClient = SessionApi.CreateClient(without);
        using var offClient = SessionApi.CreateClient(off);
        using var onClient = SessionApi.CreateClient(on);

        // The hosts read their own manifests: the control host reads the block as on, so the off host's "off" is its block, not a default.
        Assert.DoesNotContain("mcp:", await File.ReadAllTextAsync(without.ManifestPath), StringComparison.Ordinal);
        Assert.EndsWith(offBlock, await File.ReadAllTextAsync(off.ManifestPath), StringComparison.Ordinal);
        Assert.True(on.Services.GetRequiredService<McpFeature>().Requested);
        Assert.False(off.Services.GetRequiredService<McpFeature>().Requested);
        Assert.False(without.Services.GetRequiredService<McpFeature>().Requested);

        Assert.Equal(await withoutClient.GetStringAsync(DocumentUrl), await offClient.GetStringAsync(DocumentUrl));
    }

    private const string DocumentUrl = "/auth/openapi/v1.json";
}
```

`DocumentUrl` is the path `OpenApiTests` and `ApiKeyFeatureOffTests` use (`grep -n "DocumentUrl =" tests/Auth.IntegrationTests/OpenApiTests.cs`
gives `/auth/openapi/v1.json`). The test follows `ApiKeyFeatureOffTests.The_description_is_the_on_description_without_verify`, which
builds its second host with `new AuthAppFactory(Postgres, Keys)` in an `await using`. If `on.Services` is read before the host is built, the factory
builds it then; that is the intent.

Add to `McpConfigTests`:

```csharp
    [Fact]
    public async Task A_broken_key_leaves_every_path_unmapped()
    {
        Factory.WithMcp().WithSetting(McpSettings.ConsentUrlKey, "");

        foreach (var (path, unmapped) in McpHost.OffPaths)
        {
            using var expected = await Client.GetAsync(unmapped);
            using var actual = await Client.GetAsync(path);

            Assert.Equal(await McpHost.FingerprintAsync(expected), await McpHost.FingerprintAsync(actual));
        }
    }
```

Add to `McpExistingFlowsTests` a second class in the same file, so the pinned constants stay in one place:

```csharp
/// <summary>Spec 0023, criterion 2: the same pins with the feature on.</summary>
public sealed class McpExistingFlowsOnTests(PostgresFixture postgres, KeyMaterialFixture keys) : SessionTestBase(postgres, keys)
{
    private void On() => Factory.WithMcp();

    [Fact]
    public async Task The_login_answer_is_the_pinned_one()
    {
        On();
        using var response = await LoginApi.Login(Client, Factory.SeedEmail, Factory.SeedPassword);

        Assert.Equal(ContractShape.Pinned(McpExistingFlowsTests.LoginShape), await ContractShape.OfAsync(response));
    }

    [Fact]
    public async Task The_refresh_answer_is_the_pinned_one()
    {
        On();
        var session = await SessionApi.LoginAsync(Client, Factory);

        using var response = await SessionApi.Refresh(Client, session.RefreshToken);

        Assert.Equal(ContractShape.Pinned(McpExistingFlowsTests.RefreshShape), await ContractShape.OfAsync(response));
    }

    [Fact]
    public async Task A_person_token_holds_exactly_the_contract_claims()
    {
        On();
        var session = await SessionApi.LoginAsync(Client, Factory);

        Assert.Equal(AccessTokens.ContractClaims, AccessTokens.Payload(session.AccessToken).Select(p => p.Key).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_form_body_to_login_is_refused_as_in_0_6_0()
    {
        On();
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "password", ["username"] = Factory.SeedEmail, ["password"] = Factory.SeedPassword,
        });

        using var response = await Client.PostAsync("/auth/login", content);

        Assert.Equal(ContractShape.Pinned(McpExistingFlowsTests.FormRefusalShape), await ContractShape.OfAsync(response));
    }

    [Fact]
    public async Task An_authorization_code_grant_in_json_is_refused()
    {
        On();
        using var content = new StringContent(
            """{"grant_type":"authorization_code","code":"x","redirect_uri":"http://127.0.0.1/cb","code_verifier":"y"}""",
            System.Text.Encoding.UTF8, "application/json");

        using var response = await Client.PostAsync("/auth/login", content);

        Assert.Equal(ContractShape.Pinned(McpExistingFlowsTests.CodeInJsonShape), await ContractShape.OfAsync(response));
    }

    [Fact]
    public async Task A_password_grant_at_the_oauth_token_path_never_reaches_the_json_flows()
    {
        On();
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "password", ["username"] = Factory.SeedEmail, ["password"] = Factory.SeedPassword, ["client_id"] = "x",
        });

        using var response = await Client.PostAsync("/auth/oauth/token", content);

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.DoesNotContain("access_token", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }
}
```

The last test pins only "no token, no cookie" here; Task 15 pins the exact `unsupported_grant_type` body.

- [ ] **Step 3: Run them and see them fail**

Run: build; `--filter-class "*McpFeatureOffTests"`, `"*McpExistingFlowsOnTests"`.
Expected: `McpFeatureOffTests` passes already for most paths (nothing is mapped), and `McpExistingFlowsOnTests` fails to compile until
Step 4 adds `McpPaths` (record the compile error). The teeth of the switches run after Step 4, one line removed at a time, each restored
before the next; the hand-back records each run's red test names and its count of failed tests:

| Removed line | Expected red test |
|---|---|
| `.AddEventHandler(McpTokenSwitch.Descriptor)` | `McpFeatureOffTests.Every_path_answers_as_its_unmapped_path` (both rows; message names `/auth/oauth/token`, `400` from `UnhandledTokenRequestGuard`) |
| `.AddEventHandler(McpConfigurationSwitch.Descriptor)` | `McpFeatureOffTests.Every_path_answers_as_its_unmapped_path` (message names a metadata path) and `McpConfigTests.A_broken_key_leaves_every_path_unmapped` |
| `.AddEventHandler(McpAuthorizationSwitch.Descriptor)` | `McpFeatureOffTests.Every_path_answers_as_its_unmapped_path` (message names `/auth/oauth/authorize`) and `McpFeatureOffTests.The_authorize_path_with_a_full_query_answers_as_unmapped` |

If a removed line turns no test red, stop and report: the switch is then not proven.

- [ ] **Step 4: Write the code**

`src/Auth.Server/Agents/McpPaths.cs`:

```csharp
using Microsoft.AspNetCore.Http;

namespace Auth.Server.Agents;

/// <summary>Spec 0023: every path the feature adds.</summary>
public static class McpPaths
{
    public const string OAuthPrefix = "/auth/oauth";
    public const string Authorize = "/auth/oauth/authorize";
    public const string Token = "/auth/oauth/token";
    public const string Register = "/auth/oauth/register";
    public const string Requests = "/auth/oauth/requests";
    public const string AccountAgents = "/auth/account/agents";
    public const string OrgAgents = "/auth/org/agents";
    public const string AuthorizationServerMetadata = "/.well-known/oauth-authorization-server/auth";
    public const string OpenIdAppendedMetadata = "/.well-known/openid-configuration/auth";
    public const string OpenIdMetadata = "/auth/.well-known/openid-configuration";

    public static IReadOnlyList<string> Metadata { get; } = [AuthorizationServerMetadata, OpenIdAppendedMetadata, OpenIdMetadata];

    public static bool IsMetadata(PathString path) =>
        Metadata.Any(m => path.Equals(m, StringComparison.OrdinalIgnoreCase));

    public static bool IsToken(PathString path) => path.Equals(Token, StringComparison.OrdinalIgnoreCase);

    /// <summary>The five paths that answer CORS (spec 0023 → CORS on the public OAuth endpoints).</summary>
    public static bool IsCors(PathString path) =>
        IsMetadata(path) || IsToken(path) || path.Equals(Register, StringComparison.OrdinalIgnoreCase);
}
```

The comparison is case-insensitive because ASP.NET Core routing and OpenIddict's endpoint matching are; a path in other case reaches the
same endpoint, so it must meet the same switch.

`src/Auth.Server/Agents/McpSwitchHandlers.cs`:

```csharp
using Microsoft.AspNetCore;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → How the switch is built. OpenIddict claims its endpoint paths when the builder runs, before the manifest is read; while the
/// feature is off these handlers skip the request, and the rest of the pipeline gives the answer of an unmapped path.
/// </summary>
public sealed class McpAuthorizationSwitch(McpFeature feature) : IOpenIddictServerHandler<OpenIddictServerEvents.ExtractAuthorizationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ExtractAuthorizationRequestContext>()
            .UseSingletonHandler<McpAuthorizationSwitch>()
            .SetOrder(OpenIddictServerAspNetCoreHandlers.ExtractGetOrPostRequest<OpenIddictServerEvents.ExtractAuthorizationRequestContext>.Descriptor.Order - 1_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(OpenIddictServerEvents.ExtractAuthorizationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!feature.Enabled)
        {
            context.SkipRequest();
        }

        return ValueTask.CompletedTask;
    }
}

public sealed class McpConfigurationSwitch(McpFeature feature) : IOpenIddictServerHandler<OpenIddictServerEvents.ExtractConfigurationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ExtractConfigurationRequestContext>()
            .UseSingletonHandler<McpConfigurationSwitch>()
            .SetOrder(OpenIddictServerAspNetCoreHandlers.ExtractGetRequest<OpenIddictServerEvents.ExtractConfigurationRequestContext>.Descriptor.Order - 1_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(OpenIddictServerEvents.ExtractConfigurationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!feature.Enabled)
        {
            context.SkipRequest();
        }

        return ValueTask.CompletedTask;
    }
}

/// <summary>The token path of spec 0023 only; ordered before JsonLoginRequestHandler, so UnhandledTokenRequestGuard never answers it.</summary>
public sealed class McpTokenSwitch(McpFeature feature) : IOpenIddictServerHandler<OpenIddictServerEvents.ExtractTokenRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ExtractTokenRequestContext>()
            .AddFilter<OpenIddictServerAspNetCoreHandlerFilters.RequireHttpRequest>()
            .UseSingletonHandler<McpTokenSwitch>()
            .SetOrder(Login.JsonLoginRequestHandler.Descriptor.Order - 100)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(OpenIddictServerEvents.ExtractTokenRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var http = context.Transaction.GetHttpRequest()?.HttpContext;
        if (http is not null && McpPaths.IsToken(http.Request.Path) && !feature.Enabled)
        {
            context.SkipRequest();
        }

        return ValueTask.CompletedTask;
    }
}
```

`OpenIddictSetup.cs`, inside `AddServer`:

- `SetTokenEndpointUris`: put `McpPaths.Token.TrimStart('/')` first, then the existing list unchanged.
- Replace `.SetConfigurationEndpointUris(Array.Empty<Uri>())` with
  `.SetConfigurationEndpointUris(McpPaths.Metadata.Select(p => p.TrimStart('/')).ToArray())`. The two paths outside `/auth` are relative
  to the host root, as every other endpoint URI here is. If OpenIddict refuses a configuration URI that does not start with the issuer's
  path (`/auth`), stop and report.
- Add `.SetAuthorizationEndpointUris(McpPaths.Authorize.TrimStart('/'))`, `.AllowAuthorizationCodeFlow()`,
  `.RequireProofKeyForCodeExchange()`.
- Only `S256` (spec 0023 → Authorization endpoint): `options.Configure(o => o.CodeChallengeMethods.Remove(OpenIddictConstants.CodeChallengeMethods.Plain));`
- Plan 0023, M3: `.DisableResourceValidation()`, `.IgnoreResourcePermissions()`; spec: `.DisableScopeValidation()`, `.IgnoreScopePermissions()`.
- `.AddEventHandler(McpAuthorizationSwitch.Descriptor)`, `.AddEventHandler(McpConfigurationSwitch.Descriptor)`,
  `.AddEventHandler(McpTokenSwitch.Descriptor)`.
- In `UseAspNetCore()`: add `.EnableAuthorizationEndpointPassthrough()`. Do not add `EnableErrorPassthrough` or
  `EnableStatusCodePagesIntegration`.
- Replace the comment that says discovery stays off "because it is built from the Host header" with one line: "Spec 0023: the configuration
  endpoint serves the three metadata paths; McpMetadataWriter writes every address from the issuer, never from the request."

`LoginResponseShaper.ShouldShape(request, path)`: return `false` first when `McpPaths.IsToken(path)`. `SessionResponseHandler.HandleAsync`:
return at once when `McpPaths.IsToken(http.Request.Path)`, before the error branch (no cookie, no compact answer, no lifetime item read).

- [ ] **Step 5: Probes after the wiring**

1. With the feature on (`Factory.WithMcp()`), `POST /auth/login` with the password grant still answers `200`: `McpExistingFlowsOnTests`
   proves it. If `RequireProofKeyForCodeExchange()` or `DisableScopeValidation()` changes the password grant, the shape test fails: stop.
2. `grep -rn "SetConfigurationEndpointUris\|EnableErrorPassthrough\|StatusCodePages" src/Auth.Server`: one hit, the new line.

- [ ] **Step 6: Run them and see them pass**

Run: build; `--filter-class "*McpFeatureOffTests"`, `"*McpExistingFlowsTests"`, `"*McpExistingFlowsOnTests"`, `"*McpConfigTests"`; then
the classes that touch OpenIddict's pipeline, each by its exact name (the files in `tests/Auth.IntegrationTests` on 07.12):
`"*.LoginTests"`, `"*.LoginRequestTests"`, `"*.LoginCookieTests"`, `"*.LoginScopeTests"`, `"*.RefreshTests"`, `"*.RefreshReuseTests"`,
`"*.RefreshOutageTests"`, `"*.SwitchTests"`, `"*.SwitchRequestTests"`, `"*.SwitchRaceTests"`, `"*.LogoutTests"`, `"*.SignupCompleteTests"`,
`"*.SignupCompleteSignInTests"`, `"*.ProviderExchangeTests"`, `"*.ProviderFinishTests"`, `"*.ProviderCallbackTests"`,
`"*.SettingsMailTests"`, `"*.OpenApiTests"`, `"*.OpenApiSnapshotTests"`, `"*.ApiKeyFeatureOffTests"`.
Expected: all green, and every run reports more than 0 tests (a filter that matches no class reports `total: 0` and passes; that run counts
as not run).

Teeth: `McpFeatureOffTests.Every_path_answers_as_its_unmapped_path` goes red for `/auth/oauth/token` when `McpTokenSwitch` is not added
(`400` from the guard), and for `/auth/.well-known/openid-configuration` when `McpConfigurationSwitch` is not added (OpenIddict's own
document); `McpExistingFlowsOnTests.The_refresh_answer_is_the_pinned_one` goes red when `SessionResponseHandler` is not taught the path
and `McpPaths.Token` is matched by `SessionPaths.IsSessionPath` (check by temporarily adding it there).

- [ ] **Step 7: Hand back** (the orchestrator commits `feat(mcp): the switch and the OpenIddict endpoints, off by default`)

---

### Task 5: The metadata document

Criterion 5. The three metadata paths answer one document, written from the issuer only.

**Files:**
- Create: `src/Auth.Server/Agents/AgentScopes.cs`, `src/Auth.Server/Agents/McpMetadataWriter.cs`
- Modify: `src/Auth.Server/Tokens/OpenIddictSetup.cs` (two handlers)
- Create: `tests/Auth.IntegrationTests/McpDiscoveryTests.cs`

**Interfaces:**
- Consumes: `McpFeature` (Task 2), `McpPaths` (Task 4).
- Produces:
  - `AgentScopes.ProductPermissions(Manifest manifest)`: `IReadOnlyList<string>`, `manifest.Catalog.Permissions` without `*` and without
    `PermissionCatalog.IsBuiltIn` names, in catalog order. `AgentScopes.OfflineAccess = "offline_access"`. Tasks 11, 13, 15 use it.
  - `McpMetadataWriter` (on `HandleConfigurationRequestContext`) and `McpMetadataTrimmer` (on `ApplyConfigurationResponseContext`), each
    with `Descriptor`. `McpMetadataWriter.Fields`: the 13 field names, in document order.

- [ ] **Step 1: Write the failing tests**

`tests/Auth.IntegrationTests/McpDiscoveryTests.cs`:

```csharp
using System.Text.Json;
using System.Text.Json.Nodes;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Auth.Server.Tenancy;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 5: one document at three addresses, every address from the issuer, exactly the pinned fields.</summary>
public sealed class McpDiscoveryTests(PostgresFixture postgres, KeyMaterialFixture keys) : SessionTestBase(postgres, keys)
{
    private const string Issuer = "http://localhost:8080/auth";

    /// <summary>The test manifest's product permissions in catalog order (= ordinal order, <c>PermissionCatalog.Permissions</c>), then offline_access.</summary>
    private static readonly string[] PinnedScopes = ["reports:approve", "reports:read", "templates:manage", "offline_access"];

    private static string Expected(bool dynamic, bool self, IEnumerable<string> scopes)
    {
        var document = new JsonObject
        {
            ["issuer"] = Issuer,
            ["authorization_endpoint"] = Issuer + "/oauth/authorize",
            ["token_endpoint"] = Issuer + "/oauth/token",
        };
        if (dynamic)
        {
            document["registration_endpoint"] = Issuer + "/oauth/register";
        }

        document["jwks_uri"] = Issuer + "/.well-known/jwks.json";
        document["response_types_supported"] = new JsonArray("code");
        document["response_modes_supported"] = new JsonArray("query");
        document["grant_types_supported"] = new JsonArray("authorization_code", "refresh_token");
        document["code_challenge_methods_supported"] = new JsonArray("S256");
        document["token_endpoint_auth_methods_supported"] = new JsonArray("none");
        document["scopes_supported"] = new JsonArray(scopes.Select(s => (JsonNode)s!).ToArray());
        document["client_id_metadata_document_supported"] = self;
        document["authorization_response_iss_parameter_supported"] = true;
        return document.ToJsonString();
    }

    private async Task<string> ReadAsync(string path, Action<HttpRequestMessage>? change = null) =>
        JsonNode.Parse(await ReadRawAsync(path, change))!.ToJsonString();

    private async Task<string> ReadRawAsync(string path, Action<HttpRequestMessage>? change = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        change?.Invoke(request);
        using var response = await Client.SendAsync(request);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    [Fact]
    public async Task The_three_paths_answer_the_pinned_document()
    {
        Factory.WithMcp();

        foreach (var path in McpPaths.Metadata)
        {
            var raw = await ReadRawAsync(path);
            Assert.Equal(Expected(dynamic: true, self: true, PinnedScopes), JsonNode.Parse(raw)!.ToJsonString());

            // The order on the wire, read from the raw body: the member names, and the scopes without sorting.
            using var parsed = JsonDocument.Parse(raw);
            Assert.Equal(McpMetadataWriter.Fields, parsed.RootElement.EnumerateObject().Select(p => p.Name));
            Assert.Equal(PinnedScopes, parsed.RootElement.GetProperty("scopes_supported").EnumerateArray().Select(e => e.GetString()));
        }
    }

    [Fact]
    public async Task Every_address_comes_from_the_issuer()
    {
        Factory.WithMcp();

        foreach (var path in McpPaths.Metadata)
        {
            var hostile = await ReadAsync(path, request =>
            {
                request.Headers.Host = "evil.example";
                request.Headers.Add("X-Forwarded-Host", "evil.example");
                request.Headers.Add("X-Forwarded-Proto", "https");
            });

            Assert.Equal(Expected(dynamic: true, self: true, PinnedScopes), hostile);
            Assert.DoesNotContain("evil.example", hostile, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task An_issuer_with_a_trailing_slash_is_advertised_as_the_tokens_carry_it()
    {
        Factory.WithSetting("Auth:Tokens:Issuer", Issuer + "/").WithMcp();
        var session = await SessionApi.LoginAsync(Client, Factory);

        using var parsed = JsonDocument.Parse(await ReadAsync(McpPaths.OpenIdMetadata));

        // RFC 8414 section 3.3: the metadata issuer equals the iss of the tokens, character for character.
        Assert.Equal(AccessTokens.Text(session.AccessToken, "iss"), parsed.RootElement.GetProperty("issuer").GetString());
        Assert.Equal(Issuer + "/oauth/authorize", parsed.RootElement.GetProperty("authorization_endpoint").GetString());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task Registration_and_metadata_documents_follow_the_manifest(bool self, bool dynamic)
    {
        Factory.WithMcp(selfRegistration: self, dynamicRegistration: dynamic);

        var document = await ReadAsync(McpPaths.OpenIdMetadata);

        Assert.Equal(Expected(dynamic, self, PinnedScopes), document);
    }

    [Fact]
    public async Task No_built_in_is_a_scope_with_api_keys_on()
    {
        Factory.WithApiKeys().WithMcp();

        using var parsed = JsonDocument.Parse(await ReadAsync(McpPaths.AuthorizationServerMetadata));
        var scopes = parsed.RootElement.GetProperty("scopes_supported").EnumerateArray().Select(e => e.GetString()!).ToList();

        Assert.DoesNotContain("*", scopes);
        Assert.DoesNotContain(PermissionCatalog.KeysManage, scopes);
        Assert.DoesNotContain(scopes, PermissionCatalog.IsBuiltIn);
        Assert.Equal(AgentScopes.OfflineAccess, scopes[^1]);
    }

    [Theory]
    [InlineData("id_token_signing_alg_values_supported")]
    [InlineData("subject_types_supported")]
    [InlineData("claims_supported")]
    [InlineData("claims_parameter_supported")]
    [InlineData("request_parameter_supported")]
    [InlineData("userinfo_endpoint")]
    [InlineData("end_session_endpoint")]
    [InlineData("introspection_endpoint")]
    [InlineData("revocation_endpoint")]
    public async Task An_openid_or_unused_field_is_never_listed(string field)
    {
        Factory.WithMcp();

        Assert.DoesNotContain($"\"{field}\"", await ReadAsync(McpPaths.OpenIdMetadata), StringComparison.Ordinal);
    }
}
```

`PinnedScopes` is a literal, so the scope order is pinned by the test and not by the production function it checks. The raw-body
assertions pin the member order on the wire; a comparison of `JsonObject` text alone would not show a trimmer that reorders.
`AccessTokens.Text(jwt, claim)` exists in `Infrastructure/AccessTokens.cs`. If the host refuses to start or the login fails with the
trailing-slash issuer (OpenIddict resolves the relative endpoint paths against it), stop and report: the test then needs another issuer
form, which is a plan decision. `WithApiKeys()` exists in `AuthAppFactory` (spec 0021); if it overwrites the manifest file, call it before
`WithMcp()`, as above.

- [ ] **Step 2: Run them and see them fail**

Run: build; `--filter-class "*McpDiscoveryTests"` (more than 0 tests must run). Expected red: `The_three_paths_answer_the_pinned_document`,
`Every_address_comes_from_the_issuer`, `An_issuer_with_a_trailing_slash_is_advertised_as_the_tokens_carry_it` (the endpoint address),
both rows of `Registration_and_metadata_documents_follow_the_manifest`, `No_built_in_is_a_scope_with_api_keys_on`, and the
`An_openid_or_unused_field_is_never_listed` rows for the members OpenIddict writes by itself (OpenIddict's own document holds `password`,
`subject_types_supported` and more). The rows `userinfo_endpoint`, `end_session_endpoint`, `introspection_endpoint` and
`revocation_endpoint` may pass already: `OpenIddictSetup` enables none of those endpoints, so they are regression guards, not red-first
tests. Record in the hand-back:
- from the failure text of `Every_address_comes_from_the_issuer`, whether OpenIddict built the addresses from the issuer or from the `Host`
  header (the writer overwrites both ways);
- which rows of `An_openid_or_unused_field_is_never_listed` were red and which green.

- [ ] **Step 3: Write the code**

`src/Auth.Server/Agents/AgentScopes.cs`:

```csharp
using Auth.Server.Tenancy;

namespace Auth.Server.Agents;

/// <summary>Spec 0023 → Server metadata and Authorization endpoint: what an agent may be granted.</summary>
public static class AgentScopes
{
    public const string OfflineAccess = "offline_access";

    /// <summary>The OpenID Connect names an agent may send; dropped, never granted, shown or echoed.</summary>
    public static readonly IReadOnlySet<string> Dropped = new HashSet<string>(StringComparer.Ordinal) { "openid", "profile", "email", "address", "phone" };

    /// <summary>
    /// The catalog's product permissions, in catalog order: no <c>*</c>, no built-in, no <c>keys:manage</c>. Catalog order is ordinal
    /// order (<c>PermissionCatalog.Permissions</c> is sorted with <see cref="StringComparer.Ordinal"/>), not the manifest's order.
    /// </summary>
    public static IReadOnlyList<string> ProductPermissions(Manifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        return manifest.Catalog.Permissions.Where(p => p != PermissionCatalog.All && !PermissionCatalog.IsBuiltIn(p)).ToList();
    }
}
```

`src/Auth.Server/Agents/McpMetadataWriter.cs`:

```csharp
using System.Collections.Immutable;
using Auth.Server.Tenancy;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Server metadata: the document of the three metadata paths, written from <c>Auth:Tokens:Issuer</c> only. Runs after OpenIddict's
/// own handlers of the event (after <c>AttachAdditionalMetadata</c>, the last of them in 7.7.1) and replaces what they attached;
/// <see cref="McpMetadataTrimmer"/> then removes every other field.
/// </summary>
public sealed class McpMetadataWriter(McpFeature feature, ManifestHolder holder)
    : IOpenIddictServerHandler<OpenIddictServerEvents.HandleConfigurationRequestContext>
{
    public static readonly IReadOnlyList<string> Fields =
    [
        "issuer", "authorization_endpoint", "token_endpoint", "registration_endpoint", "jwks_uri", "response_types_supported",
        "response_modes_supported", "grant_types_supported", "code_challenge_methods_supported", "token_endpoint_auth_methods_supported",
        "scopes_supported", "client_id_metadata_document_supported", "authorization_response_iss_parameter_supported",
    ];

    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.HandleConfigurationRequestContext>()
            .UseSingletonHandler<McpMetadataWriter>()
            // A lower order runs first. AttachIssuer has int.MaxValue - 100_000 and every other Attach* handler a higher order, up to
            // AttachAdditionalMetadata; running after that one means no OpenIddict handler writes the context after this writer.
            .SetOrder(OpenIddictServerHandlers.Discovery.AttachAdditionalMetadata.Descriptor.Order + 1_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(OpenIddictServerEvents.HandleConfigurationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // The issuer exactly as OpenIddict has it (SetIssuer with the configured Uri), so the document's issuer equals the tokens' iss
        // (RFC 8414 section 3.3); the addresses are built from it without a doubled slash.
        context.Issuer = new Uri(feature.Issuer, UriKind.Absolute);
        var issuer = context.Issuer.AbsoluteUri.TrimEnd('/');
        context.AuthorizationEndpoint = new Uri(issuer + "/oauth/authorize", UriKind.Absolute);
        context.TokenEndpoint = new Uri(issuer + "/oauth/token", UriKind.Absolute);
        context.JsonWebKeySetEndpoint = new Uri(issuer + "/.well-known/jwks.json", UriKind.Absolute);
        context.DeviceAuthorizationEndpoint = null;
        context.EndSessionEndpoint = null;
        context.IntrospectionEndpoint = null;
        context.PushedAuthorizationEndpoint = null;
        context.RevocationEndpoint = null;
        context.UserInfoEndpoint = null;

        Replace(context.ResponseTypes, OpenIddictConstants.ResponseTypes.Code);
        Replace(context.ResponseModes, OpenIddictConstants.ResponseModes.Query);
        Replace(context.GrantTypes, OpenIddictConstants.GrantTypes.AuthorizationCode, OpenIddictConstants.GrantTypes.RefreshToken);
        Replace(context.CodeChallengeMethods, OpenIddictConstants.CodeChallengeMethods.Sha256);
        Replace(context.TokenEndpointAuthenticationMethods, OpenIddictConstants.ClientAuthenticationMethods.None);
        context.Scopes.Clear();
        context.Claims.Clear();
        context.IdTokenSigningAlgorithms.Clear();
        context.SubjectTypes.Clear();
        context.PromptValues.Clear();

        context.Metadata.Clear();
        if (feature.Option.DynamicRegistration)
        {
            context.Metadata["registration_endpoint"] = issuer + "/oauth/register";
        }

        // The JSON array of scopes is written here, not through context.Scopes, whose set does not keep the catalog order.
        context.Metadata["scopes_supported"] = new OpenIddictParameter(
            ImmutableArray.CreateRange([.. AgentScopes.ProductPermissions(holder.Current), AgentScopes.OfflineAccess]));
        context.Metadata["client_id_metadata_document_supported"] = feature.Option.SelfRegistration;
        context.Metadata["authorization_response_iss_parameter_supported"] = true;
        return ValueTask.CompletedTask;
    }

    private static void Replace(ISet<string> set, params string[] values)
    {
        set.Clear();
        foreach (var value in values)
        {
            set.Add(value);
        }
    }
}

/// <summary>
/// Spec 0023 → Server metadata, last rule: "it removes every other field". Runs just before OpenIddict writes the JSON, and puts the fields in
/// <see cref="McpMetadataWriter.Fields"/> order, so the document is the pinned one whatever OpenIddict attached.
/// </summary>
public sealed class McpMetadataTrimmer : IOpenIddictServerHandler<OpenIddictServerEvents.ApplyConfigurationResponseContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ApplyConfigurationResponseContext>()
            .UseSingletonHandler<McpMetadataTrimmer>()
            .SetOrder(OpenIddictServerAspNetCoreHandlers.ProcessJsonResponse<OpenIddictServerEvents.ApplyConfigurationResponseContext>.Descriptor.Order - 1_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(OpenIddictServerEvents.ApplyConfigurationResponseContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Response.Error is not null)
        {
            return ValueTask.CompletedTask;
        }

        // A new response, not Remove then Set on the old one: OpenIddictMessage keeps a Dictionary, whose freed slots are reused last
        // freed first, so removing and adding back reverses the order (checked on 7.7.1). A fresh dictionary enumerates in insertion order.
        // LoginResponseShaper assigns a new OpenIddictResponse the same way.
        var shaped = new OpenIddictResponse();
        foreach (var field in McpMetadataWriter.Fields)
        {
            if (context.Response.GetParameter(field) is { } value)
            {
                shaped.SetParameter(field, value);
            }
        }

        context.Response = shaped;
        return ValueTask.CompletedTask;
    }
}
```

`OpenIddictSetup.cs`: `.AddEventHandler(McpMetadataWriter.Descriptor)` and `.AddEventHandler(McpMetadataTrimmer.Descriptor)`; register
`McpMetadataWriter` as a singleton is done by `UseSingletonHandler` (it resolves `McpFeature` and `ManifestHolder` from DI, both
singletons). `McpMetadataTrimmer` needs no registration either.

Probe (To verify: `iss` advertised): if OpenIddict 7.7.1 already writes `authorization_response_iss_parameter_supported`, the writer's line
sets the same value; either way the document is pinned.

- [ ] **Step 4: Run them and see them pass**

Run: build; `--filter-class "*McpDiscoveryTests"`, then `"*McpFeatureOffTests"` (the off answers stay unmapped), `"*JwksTests"`
(`tests/Auth.IntegrationTests/JwksTests.cs`; `/auth/.well-known/jwks.json` does not change). Each run reports more than 0 tests.
Expected: all green.

Teeth, each for one run, then restored; record each in the hand-back:
- the writer sets `context.Issuer` from `context.Transaction.GetHttpRequest()`'s base URI: `Every_address_comes_from_the_issuer` goes red;
- the writer's order set back to `int.MaxValue - 100_000`: `The_three_paths_answer_the_pinned_document` goes red (OpenIddict writes the
  issuer, the endpoints and `password` back after the writer);
- the trimmer goes back to removing and re-adding on the old response: the member-order assertion of
  `The_three_paths_answer_the_pinned_document` goes red;
- the writer builds `context.Issuer` from `feature.Issuer.TrimEnd('/')`: `An_issuer_with_a_trailing_slash_is_advertised_as_the_tokens_carry_it` goes red;
- `McpMetadataTrimmer` not registered: run `An_openid_or_unused_field_is_never_listed` and record which of the five OpenID-only members
  (`id_token_signing_alg_values_supported`, `subject_types_supported`, `claims_supported`, `claims_parameter_supported`,
  `request_parameter_supported`) appear. At least one row must go red (`claims_parameter_supported` and `request_parameter_supported` are
  constants OpenIddict writes whatever the writer clears); name in the hand-back the rows that went red. If none goes red, stop and report:
  the trimmer then has no test that proves it is needed.

- [ ] **Step 5: Hand back** (the orchestrator commits `feat(mcp): the authorization server metadata at three addresses`)

---

### Task 6: Agent tokens refused on every path that reads the refresh cookie (security)

Criterion 20 (the positive guard). Written before any agent token exists, so the guard is in place before Task 15 can mint one. Negative
tests first.

Every reader of the `auth_rt` cookie, found with `grep -rn "RefreshCookie.TryRead(" src` (four hits on this code):
- `RefreshRequestHandler` and `SwitchRequestHandler` hand the cookie to OpenIddict; `/auth/refresh` and `/auth/switch` then judge the
  principal in `RefreshEndpoint.ReadSessionAsync` (`RefreshEndpoint.cs:31`, `SwitchEndpoint.cs:31`). Guard 1: the principal.
- `DeviceSessions.FindAsync` reads the session of this device without redeeming the cookie. It serves `GET /auth/me` (`OrgEndpoints`),
  `POST /auth/testing/end-confirmation` (`TestingEndpoints`) and, through `SettingsCallers.ReadAsync`, `POST /auth/account/confirm`,
  `POST /auth/account/password`, `POST /auth/account/logins/unlink`, `POST /auth/providers/connect` and `POST /auth/org/keys`. Guard 2: a
  token that belongs to a client is no session.
- `LogoutEndpoint` revokes the cookie's family. Guard 3: a token that belongs to a client is no session to end; the logout clears the
  cookie and revokes and records nothing, as for an unknown cookie. (Otherwise a logout with an agent's refresh token would revoke the
  agent's authorization while its `AgentGrants` row stays live.)
If the grep finds a fifth reader, stop and report. Task 16 repeats guard 1 end to end with a real agent refresh token; it is the repeat,
not the only proof.

**Files:**
- Create: `src/Auth.Server/Agents/AgentClaims.cs`
- Modify: `src/Auth.Server/Sessions/RefreshEndpoint.cs` (`ReadSessionAsync`: guard 1, first after authentication)
- Modify: `src/Auth.Server/Sessions/DeviceSessions.cs` (`FindAsync`: guard 2), `src/Auth.Server/Sessions/LogoutEndpoint.cs`
  (`RevokeFamilyAsync`: guard 3)
- Create: `tests/Auth.IntegrationTests/RefreshSessionGuardTests.cs`, `tests/Auth.IntegrationTests/AgentCookieGuardTests.cs`

**Interfaces:**
- Produces: `AgentClaims.GrantId = "grant_id"`, `AgentClaims.ClientId = "client_id"`, `AgentClaims.Scope = "scope"`;
  `AgentClaims.IsAgent(ClaimsPrincipal principal)` (true when the principal has a `grant_id` claim or any presenter);
  `AgentClaims.IsAgentTokenAsync(IOpenIddictTokenManager tokens, object token, CancellationToken cancellationToken)` (true when the stored
  token has an application id; the person flows use anonymous clients, so their tokens have none). Tasks 14, 15, 16 use the names.

- [ ] **Step 1: Write the failing tests**

`tests/Auth.IntegrationTests/RefreshSessionGuardTests.cs`:

```csharp
using System.Security.Claims;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Auth.Server.Sessions;
using Auth.Server.Tenancy;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0023, criterion 20 (guard 1): <c>RefreshEndpoint.ReadSessionAsync</c> refuses a principal with <c>grant_id</c> or a presenter before
/// every other check, even one that carries the four session claims of a real, valid session. The principal is built by hand for the seeded
/// person, so without the guard the same call succeeds (the control test).
/// </summary>
public sealed class RefreshSessionGuardTests(PostgresFixture postgres, KeyMaterialFixture keys) : SessionTestBase(postgres, keys)
{
    [Fact]
    public async Task A_valid_session_principal_passes_the_control()
    {
        var principal = await SessionPrincipalAsync();

        var check = await ReadAsync(principal);

        Assert.Null(check.Failure);
    }

    [Fact]
    public async Task A_principal_with_grant_id_and_all_session_claims_is_refused()
    {
        var principal = await SessionPrincipalAsync();
        ((ClaimsIdentity)principal.Identity!).AddClaim(new Claim(AgentClaims.GrantId, Guid.NewGuid().ToString()));

        var check = await ReadAsync(principal);

        Assert.NotNull(check.Failure);
    }

    [Fact]
    public async Task A_principal_with_a_presenter_is_refused()
    {
        var principal = await SessionPrincipalAsync();
        principal.SetPresenters("k3f9x0q2m7c8v1b6n4z5w8e2");

        var check = await ReadAsync(principal);

        Assert.NotNull(check.Failure);
    }

    [Fact]
    public async Task The_refusal_is_the_unknown_cookie_answer()
    {
        // The guard's answer, executed: the same status and body as an unknown cookie's (SessionCheck.Failed()), which is
        // 401 {"error":"invalid_grant",...} as SessionApi.AssertInvalidGrantAsync pins it end to end.
        var principal = await SessionPrincipalAsync();
        principal.SetPresenters("x");

        var check = await ReadAsync(principal);
        var refused = await RunAsync(check.Failure!);

        Assert.Equal(await RunAsync(SessionCheck.Failed().Failure!), refused);
        Assert.Equal((401, ErrorJson.Of("invalid_grant")), refused);
    }

    [Fact]
    public void An_empty_principal_is_not_an_agent() =>
        Assert.False(AgentClaims.IsAgent(new ClaimsPrincipal(new ClaimsIdentity("test"))));

    [Fact]
    public async Task A_person_refresh_token_belongs_to_no_client()
    {
        // The person flows use anonymous clients: the refresh token /auth/login stores has no application, which is what guards 2 and 3
        // read. Task 16 checks the presenter on a real refresh principal (AgentRefreshTests.A_person_refresh_principal_has_no_presenter).
        var session = await SessionApi.LoginAsync(Client, Factory);

        using var scope = Factory.Services.CreateScope();
        var tokens = scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>();
        var stored = await tokens.FindByReferenceIdAsync(session.RefreshToken);

        Assert.NotNull(stored);
        Assert.False(await AgentClaims.IsAgentTokenAsync(tokens, stored, CancellationToken.None));
    }

    /// <summary>Executes an answer against a fresh context and returns its status and body.</summary>
    private async Task<(int Status, string Body)> RunAsync(IResult result)
    {
        using var scope = Factory.Services.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        using var body = new MemoryStream();
        http.Response.Body = body;

        await result.ExecuteAsync(http);

        return (http.Response.StatusCode, System.Text.Encoding.UTF8.GetString(body.ToArray()));
    }

    private async Task<SessionCheck> ReadAsync(ClaimsPrincipal principal)
    {
        using var scope = Factory.Services.CreateScope();
        var http = new DefaultHttpContext
        {
            RequestServices = new FixedAuthentication(scope.ServiceProvider, principal),
        };

        return await RefreshEndpoint.ReadSessionAsync(
            http,
            scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>(),
            scope.ServiceProvider.GetRequiredService<TimeProvider>(),
            scope.ServiceProvider.GetRequiredService<MembershipReader>());
    }

    /// <summary>The claims of a real session of the seeded person: subject, stamp, start and the session's company.</summary>
    private async Task<ClaimsPrincipal> SessionPrincipalAsync()
    {
        using var scope = Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await users.FindByEmailAsync(Factory.SeedEmail))!;
        var space = (await scope.ServiceProvider.GetRequiredService<MembershipReader>().ReadSignInSpaceAsync(user.Id, CancellationToken.None))!;
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();

        var identity = new ClaimsIdentity("test");
        identity.AddClaim(new Claim(OpenIddictConstants.Claims.Subject, user.Id.ToString()));
        identity.AddClaim(new Claim(SessionPolicy.StampClaim, user.SecurityStamp!));
        identity.AddClaim(new Claim(SessionPolicy.StartClaim, now.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture)));
        SessionCompany.Apply(identity, space);
        return new ClaimsPrincipal(identity);
    }

    /// <summary>A service provider whose authentication service answers the given principal for every scheme.</summary>
    private sealed class FixedAuthentication(IServiceProvider inner, ClaimsPrincipal principal) : IServiceProvider, IAuthenticationService
    {
        public object? GetService(Type serviceType) => serviceType == typeof(IAuthenticationService) ? this : inner.GetService(serviceType);

        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) =>
            Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, scheme ?? "test")));

        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();

        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();

        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) =>
            throw new NotSupportedException();

        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
    }
}
```

`SessionCheck`, `SessionPolicy.StampClaim`, `SessionPolicy.StartClaim` and `SessionCompany.Apply(identity, space)` are internal to
`Auth.Server`; the test project already sees internals (`InternalsVisibleTo`, used by `RefreshEndpoint.ReadSessionAsync` callers in tests;
check with `grep -rn InternalsVisibleTo src/Auth.Server`). If it does not, stop and report. `ErrorJson.Of(code)` is in
`Infrastructure/ErrorJson.cs`.

`tests/Auth.IntegrationTests/AgentCookieGuardTests.cs` (guards 2 and 3). An agent's refresh token does not exist before Task 15, so the
test stores one by hand: an OpenIddict application, a permanent authorization of the seeded person, and a refresh token of both, through
the managers (the token manager hashes the reference id as the column holds it). The control token is the same without an application.

```csharp
using System.Security.Cryptography;
using System.Text;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Account;
using Auth.Server.Api;
using Auth.Server.Audit;
using Auth.Server.Email;
using Auth.Server.Sessions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0023, criterion 20 (guards 2 and 3): a refresh token that belongs to a client is no session of this device, and a logout with it
/// ends nothing. The endpoints that read the session of this device answer an agent's cookie as no cookie.
/// </summary>
public sealed class AgentCookieGuardTests(PostgresFixture postgres, KeyMaterialFixture keys) : SessionTestBase(postgres, keys)
{
    private sealed record StoredToken(string Reference, string TokenId, string AuthorizationId);

    [Fact]
    public async Task The_device_session_finder_finds_a_client_less_token_the_control()
    {
        var stored = await StoredRefreshTokenAsync(withClient: false);

        Assert.NotNull(await FindAsync(stored.Reference));
    }

    [Fact]
    public async Task The_device_session_finder_refuses_a_token_of_a_client()
    {
        var stored = await StoredRefreshTokenAsync(withClient: true);

        Assert.Null(await FindAsync(stored.Reference));
    }

    public static TheoryData<string, string, bool> SessionReaders => new()
    {
        { "GET", OrgEndpoints.MePath, false },
        { "POST", AccountConfirmEndpoint.Path, true },
    };

    [Theory]
    [MemberData(nameof(SessionReaders))]
    public async Task An_endpoint_answers_an_agent_cookie_as_no_cookie(string method, string path, bool password)
    {
        var session = await SessionApi.LoginAsync(Client, Factory);
        var agent = await StoredRefreshTokenAsync(withClient: true);

        var without = await SendAsync(method, path, password, session.AccessToken, cookie: null);
        var withAgent = await SendAsync(method, path, password, session.AccessToken, cookie: agent.Reference);

        Assert.Equal(without, withAgent);
    }

    [Fact]
    public async Task A_confirmation_with_an_agent_cookie_opens_no_window()
    {
        var session = await SessionApi.LoginAsync(Client, Factory);
        var agent = await StoredRefreshTokenAsync(withClient: true);

        var (status, _) = await SendAsync("POST", AccountConfirmEndpoint.Path, password: true, session.AccessToken, cookie: agent.Reference);

        Assert.NotEqual(200, status);
        using var scope = Factory.Services.CreateScope();
        var read = await DeviceSessions.ReadAsync(
            scope.ServiceProvider.GetRequiredService<AuthDbContext>(), agent.TokenId, await SeedUserIdAsync(), DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.True(read is null || read.ConfirmedUntil is null);
    }

    [Fact]
    public async Task A_logout_with_an_agent_cookie_ends_nothing_and_records_nothing()
    {
        var agent = await StoredRefreshTokenAsync(withClient: true);
        var rowsBefore = await InDbAsync(db => db.AuditEvents.CountAsync(e => e.Kind == AuditKinds.Logout));

        using var response = await SessionApi.Logout(Client, agent.Reference);

        Assert.Equal(System.Net.HttpStatusCode.NoContent, response.StatusCode);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith(RefreshCookie.Name + "=;", StringComparison.Ordinal));
        using var scope = Factory.Services.CreateScope();
        var authorizations = scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>();
        var authorization = await authorizations.FindByIdAsync(agent.AuthorizationId);
        Assert.True(await authorizations.HasStatusAsync(authorization!, OpenIddictConstants.Statuses.Valid));
        Assert.Equal(rowsBefore, await InDbAsync(db => db.AuditEvents.CountAsync(e => e.Kind == AuditKinds.Logout)));
    }

    private async Task<Guid> SeedUserIdAsync()
    {
        using var scope = Factory.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(Factory.SeedEmail))!.Id;
    }

    /// <summary>A valid refresh token of the seeded person under a permanent authorization; of a client when <paramref name="withClient"/>.</summary>
    private async Task<StoredToken> StoredRefreshTokenAsync(bool withClient)
    {
        var userId = await SeedUserIdAsync();
        using var scope = Factory.Services.CreateScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var authorizations = scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>();
        var tokens = scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>();
        var now = DateTimeOffset.UtcNow;

        string? applicationId = null;
        if (withClient)
        {
            var application = await applications.CreateAsync(new OpenIddictApplicationDescriptor
            {
                ClientId = "c" + Guid.NewGuid().ToString("N")[..23], ClientType = OpenIddictConstants.ClientTypes.Public,
            });
            applicationId = await applications.GetIdAsync(application);
        }

        var authorization = await authorizations.CreateAsync(new OpenIddictAuthorizationDescriptor
        {
            ApplicationId = applicationId, Subject = userId.ToString(), Status = OpenIddictConstants.Statuses.Valid,
            Type = OpenIddictConstants.AuthorizationTypes.Permanent, CreationDate = now,
        });
        var authorizationId = (await authorizations.GetIdAsync(authorization))!;

        var reference = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var token = await tokens.CreateAsync(new OpenIddictTokenDescriptor
        {
            ApplicationId = applicationId, AuthorizationId = authorizationId, Subject = userId.ToString(),
            Type = OpenIddictConstants.TokenTypeIdentifiers.RefreshToken, Status = OpenIddictConstants.Statuses.Valid,
            CreationDate = now, ExpirationDate = now.AddDays(14), ReferenceId = reference,
        });

        return new StoredToken(reference, (await tokens.GetIdAsync(token))!, authorizationId);
    }

    private async Task<DeviceSession?> FindAsync(string reference)
    {
        var userId = await SeedUserIdAsync();
        using var scope = Factory.Services.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.Request.Headers.Cookie = $"{RefreshCookie.Name}={reference}";

        return await DeviceSessions.FindAsync(
            http,
            scope.ServiceProvider.GetRequiredService<AuthDbContext>(),
            scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>(),
            userId,
            StorableTime.Now(scope.ServiceProvider.GetRequiredService<TimeProvider>()),
            CancellationToken.None);
    }

    private async Task<(int Status, string Body)> SendAsync(string method, string path, bool password, string accessToken, string? cookie)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
        if (cookie is not null)
        {
            request.Headers.TryAddWithoutValidation("Cookie", $"{RefreshCookie.Name}={cookie}");
        }

        if (password)
        {
            request.Content = new StringContent($$"""{"password":"{{Factory.SeedPassword}}"}""", Encoding.UTF8, "application/json");
        }

        using var response = await Client.SendAsync(request);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }
}
```

`Base64Url` is `System.Buffers.Text.Base64Url` (.NET 9 and later; add `using System.Buffers.Text;` if the build asks for it). If the control
test `The_device_session_finder_finds_a_client_less_token_the_control` fails (a hand-made token without a payload is not a session to
`FindAsync`), stop and report: the other tests then prove nothing. The other four `SettingsCallers.ReadAsync` endpoints share the confirm
endpoint's path through guard 2; the `/auth/me` row is a regression guard (its answer shows a window only when one is open). If
`OrgEndpoints.MePath` or `AccountConfirmEndpoint.Path` is not visible to the test project, use the literals `/auth/me` and
`/auth/account/confirm`.

- [ ] **Step 2: Run them and see them fail**

Run: build. Expected: compile error (`AgentClaims` does not exist). After Step 3's `AgentClaims` only (no guard yet): both controls pass;
the three refusal tests of `RefreshSessionGuardTests` fail (`check.Failure` is null); `The_device_session_finder_refuses_a_token_of_a_client`,
the confirm row of `An_endpoint_answers_an_agent_cookie_as_no_cookie`, `A_confirmation_with_an_agent_cookie_opens_no_window` and
`A_logout_with_an_agent_cookie_ends_nothing_and_records_nothing` fail. Make that intermediate run: it proves the tokens and the principal
are otherwise valid.

- [ ] **Step 3: Write the code**

`src/Auth.Server/Agents/AgentClaims.cs`:

```csharp
using System.Security.Claims;
using OpenIddict.Abstractions;

namespace Auth.Server.Agents;

/// <summary>Spec 0023 → The agent access token: the claims an agent's principal adds to a person's.</summary>
public static class AgentClaims
{
    public const string GrantId = "grant_id";
    public const string ClientId = "client_id";
    public const string Scope = "scope";

    /// <summary>
    /// An agent's principal: it has a <c>grant_id</c>, or a presenter (a client). A person's principal has neither, because the person flows
    /// use anonymous clients. Never decided by the absence of the session claims.
    /// </summary>
    public static bool IsAgent(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return principal.HasClaim(c => c.Type == GrantId) || !principal.GetPresenters().IsDefaultOrEmpty;
    }

    /// <summary>A stored token of a client (an agent's): it has an application id. The person flows' tokens have none.</summary>
    public static async ValueTask<bool> IsAgentTokenAsync(IOpenIddictTokenManager tokens, object token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(token);

        return !string.IsNullOrEmpty(await tokens.GetApplicationIdAsync(token, cancellationToken));
    }
}
```

`RefreshEndpoint.ReadSessionAsync`, right after `var result = await http.AuthenticateAsync(...)`:

```csharp
        // Spec 0023 → The positive guard: an agent's refresh token is never a session, whatever claims it carries. It gets the answer of an
        // unknown cookie, before the account is even looked up.
        if (result.Principal is { } presented && AgentClaims.IsAgent(presented))
        {
            return SessionCheck.Failed();
        }
```

Add `using Auth.Server.Agents;`.

`DeviceSessions.FindAsync`, right after the token is found (`token is null || ... GetIdAsync ...` check):

```csharp
        // Spec 0023 → The positive guard: a token of a client (an agent's) is never the session of this device.
        if (await AgentClaims.IsAgentTokenAsync(tokens, token, cancellationToken))
        {
            return null;
        }
```

`LogoutEndpoint.RevokeFamilyAsync`, right after the refresh-token type check:

```csharp
        // Spec 0023 → The positive guard: a logout ends the person's session only. An agent's refresh token in the cookie is no session:
        // nothing is revoked or recorded, and the cookie is cleared as for an unknown one.
        if (await AgentClaims.IsAgentTokenAsync(tokens, token, cancellationToken))
        {
            return null;
        }
```

Add `using Auth.Server.Agents;` to both files.

- [ ] **Step 4: Run them and see them pass**

Run: build; `--filter-class` for each of `"*RefreshSessionGuardTests"`, `"*AgentCookieGuardTests"`, `"*RefreshTests"`, `"*SwitchTests"`,
`"*LogoutTests"`, `"*AccountConfirmTests"`, `"*SessionCompanyTests"`. Before the run, check each name once with
`ls tests/Auth.IntegrationTests | grep -E "^(Refresh|Switch|Logout|AccountConfirm|SessionCompany)"` and write the exact names found into
the hand-back; each run reports more than 0 tests. Expected: all green.

Teeth, each for one run, then restored; record each in the hand-back:
- guard 1's `if` removed: the three refusal tests of `RefreshSessionGuardTests` go red and its control stays green;
- `||` replaced by `&&` in `IsAgent`: the two single-signal tests go red;
- guard 2 removed: `The_device_session_finder_refuses_a_token_of_a_client`, the confirm row of `An_endpoint_answers_an_agent_cookie_as_no_cookie`
  and `A_confirmation_with_an_agent_cookie_opens_no_window` go red;
- guard 3 removed: `A_logout_with_an_agent_cookie_ends_nothing_and_records_nothing` goes red.

- [ ] **Step 5: Hand back** (the orchestrator commits `feat(mcp): refuse agent tokens on every path that reads the refresh cookie`)

---

### Task 7: Redirect and name rules, dynamic registration, caps

Criteria 7 and 11 (the caps; the pruner half is Task 17). Negative tests first: every broken rule before the `201`.

**Files:**
- Create: `src/Auth.Server/Agents/RedirectUriRule.cs`, `ClientNameRule.cs`, `AgentClientStore.cs`, `RegistrationEndpoint.cs`,
  `AgentErrors.cs`, `OAuthResults.cs`
- Modify: `src/Auth.Server/Api/EndpointMetadata.cs` (`ProducesOAuthError`, `OAuthErrorBody`), `src/Auth.Server/Api/ErrorCatalog.cs` (M12),
  `docs/integration/errors.md` (three sections), `src/Auth.Server/Program.cs` (map register while on and dynamic), `src/Auth.Server/Tenancy/Outcome.cs`
  (`request_not_yours` in `TenancyErrors` and `StatusOf`)
- Create: `tests/Auth.IntegrationTests/ClientRegistrationTests.cs`, `RedirectUriMatchingTests.cs`, `AgentClientCapTests.cs`,
  `tests/Auth.IntegrationTests/Infrastructure/AgentFlows.cs`

**Interfaces:**
- Produces:
  - `RedirectUriRule.TryParse(string? uri, out Uri? parsed)` (the structural checks; every caller that gets a redirect URI from outside
    calls it first), `RedirectUriRule.IsAllowed(string? uri, bool webClient)` and `IsAllowed(Uri uri, bool webClient)`,
    `RedirectUriRule.IsLoopback(Uri uri)`, `RedirectUriRule.IsLoopbackHost(string host)`,
    `RedirectUriRule.Matches(string requested, IReadOnlyList<string> registered)` (parses both with `Uri.TryCreate`; https exact,
    loopback by scheme, host, path and query with the port ignored), `RedirectUriRule.MaxLength = 2000`, `MaxCount = 5`.
  - `ClientNameRule.Normalize(string? name)`: the NFC name, or null when it breaks the rule.
  - `AgentErrors`: `InvalidClient = "invalid_client"`, `InvalidRedirectUri = "invalid_redirect_uri"`,
    `InvalidClientMetadata = "invalid_client_metadata"`, `TemporarilyUnavailable = "temporarily_unavailable"`, `InvalidTarget =
    "invalid_target"`, `InvalidScope = "invalid_scope"`, `UnsupportedResponseType = "unsupported_response_type"`, `LoginRequired =
    "login_required"`, `AccessDenied = "access_denied"`, `InvalidRequest = "invalid_request"`, `InvalidGrant = "invalid_grant"`,
    `UnsupportedGrantType = "unsupported_grant_type"`, `RequestNotYours = "request_not_yours"`.
  - `OAuthResults.Error(int status, string code, string description)`, `OAuthResults.Unavailable()` (`503`, `Retry-After: 3600`),
    `OAuthResults.TooManyRequests(int seconds)` (M5). Each writes `Cache-Control: no-store`, `Pragma: no-cache`.
  - `AgentClientStore`: `CreateAsync(NewAgentClient client, CancellationToken)` returns `AgentClient`;
    `CapRefusalAsync(string? prefix, CancellationToken)` returns `bool` (true: a cap is full); `IsHostBlockedAsync(string host, ...)`;
    `AnyHostBlockedAsync(IEnumerable<string> uris, ...)`; `FindByClientIdAsync(string clientId, ...)` returns `AgentClient?`; `ClientPermissions`; consts `PerPrefixCap = 20`,
    `TotalCap = 1000`.
  - `record NewAgentClient(string ClientId, string Method, string Name, string? ClientUri, IReadOnlyList<string> RedirectUris,
    string? RegisteredFrom, DateTimeOffset? MetadataExpiresAt)`.
  - `AgentFlows` (tests): `RegisterAsync(HttpClient client, string? body = null)` returns `(HttpResponseMessage, JsonElement)`,
    `const string LoopbackRedirect = "http://127.0.0.1/callback"`, `RegistrationBody(...)`.

- [ ] **Step 1: Write the failing tests**

`tests/Auth.IntegrationTests/RedirectUriMatchingTests.cs` (unit):

```csharp
using Auth.Server.Agents;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 7 (matching) and Decision 23: https exact, loopback without its port, host never interchangeable.</summary>
public sealed class RedirectUriMatchingTests
{
    [Theory]
    [InlineData("http://127.0.0.1:33418/callback", "http://127.0.0.1/callback", true)]
    [InlineData("http://127.0.0.1:50123/callback", "http://127.0.0.1/callback", true)]
    [InlineData("http://127.0.0.1/callback", "http://127.0.0.1:9000/callback", true)]
    [InlineData("http://[::1]:4000/cb", "http://[::1]/cb", true)]
    [InlineData("http://localhost:4000/cb", "http://localhost/cb", true)]
    [InlineData("http://127.0.0.1:33418/callback", "http://localhost/callback", false)]
    [InlineData("http://127.0.0.1:33418/other", "http://127.0.0.1/callback", false)]
    [InlineData("http://127.0.0.1:33418/callback?x=1", "http://127.0.0.1/callback", false)]
    [InlineData("https://agent.example/cb", "https://agent.example/cb", true)]
    [InlineData("https://agent.example:8443/cb", "https://agent.example/cb", false)]
    [InlineData("https://agent.example/cb/", "https://agent.example/cb", false)]
    [InlineData("https://Agent.example/cb", "https://agent.example/cb", false)]
    [InlineData("https://agent.example/%63b", "https://agent.example/cb", false)]
    // Hostile requested values against a loopback registration (review 1, P1-1): each must stay false.
    [InlineData("http://127.0.0.1@evil.example/callback", "http://127.0.0.1/callback", false)]
    [InlineData("http://127.0.0.1.evil.example/callback", "http://127.0.0.1/callback", false)]
    [InlineData("http://127.0.0.1:80%40evil.example/callback", "http://127.0.0.1/callback", false)]
    [InlineData("http://evil.example@127.0.0.1/callback", "http://127.0.0.1/callback", false)]
    [InlineData("http://[::1]/callback", "http://127.0.0.1/callback", false)]
    [InlineData("http://localhost.evil.example/callback", "http://localhost/callback", false)]
    [InlineData("HTTP://127.0.0.1/callback", "http://127.0.0.1/callback", false)]
    [InlineData("http://127.0.0.1:33418/CALLBACK", "http://127.0.0.1/callback", false)]
    [InlineData("http://127.0.0.1:33418/callback/", "http://127.0.0.1/callback", false)]
    [InlineData("http://127.0.0.1/callback#x", "http://127.0.0.1/callback", false)]
    [InlineData("http://127.0.0.1/callback/..", "http://127.0.0.1/callback", false)]
    [InlineData("http://127.0.0.1:33418/x/../callback", "http://127.0.0.1/callback", false)]
    [InlineData("http://127.0.0.1:33418/%2e%2e/callback", "http://127.0.0.1/callback", false)]
    [InlineData("http://127.0.0.1:99999/callback", "http://127.0.0.1/callback", false)]
    [InlineData("not a uri", "http://127.0.0.1/callback", false)]
    public void A_requested_uri_matches_by_the_rule(string requested, string registered, bool matches) =>
        Assert.Equal(matches, RedirectUriRule.Matches(requested, [registered]));

    [Theory]
    [InlineData("https://agent.example/cb", false, true)]
    [InlineData("http://127.0.0.1/cb", false, true)]
    [InlineData("http://[::1]:9/cb", false, true)]
    [InlineData("http://localhost/cb", false, true)]
    [InlineData("http://127.0.0.1/cb", true, false)]
    [InlineData("http://example.com/cb", false, false)]
    [InlineData("javascript:alert(1)", false, false)]
    [InlineData("myapp:/cb", false, false)]
    [InlineData("https://agent.example/cb#x", false, false)]
    [InlineData("https://u@agent.example/cb", false, false)]
    [InlineData("https:///cb", false, false)]
    [InlineData("http://[fe80::1%25eth0]/cb", false, false)]
    [InlineData("https://agent.exämple/cb", false, false)]
    [InlineData("http://127.0.0.2/cb", false, false)]
    [InlineData("HTTP://127.0.0.1/cb", false, false)]
    [InlineData("http://127.0.0.1@evil.example/cb", false, false)]
    [InlineData("http://127.0.0.1:80%40evil.example/cb", false, false)]
    [InlineData("http://127.0.0.1/cb/..", false, false)]
    [InlineData("https://agent.example/a/%2E%2E/cb", false, false)]
    [InlineData("http://LOCALHOST/cb", false, false)]
    public void A_redirect_uri_follows_the_rule(string uri, bool web, bool allowed) =>
        Assert.Equal(allowed, RedirectUriRule.IsAllowed(uri, web));

    [Fact]
    public void A_uri_of_2001_characters_is_refused() =>
        Assert.False(RedirectUriRule.IsAllowed("https://agent.example/" + new string('a', 2001 - 22), false));
}
```

`tests/Auth.IntegrationTests/Infrastructure/AgentFlows.cs` (first part; later tasks add to it):

```csharp
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>The agent's side of spec 0023's flows, for the tests (plan 0023). Later tasks add authorize, consent and token helpers.</summary>
public static class AgentFlows
{
    public const string LoopbackRedirect = "http://127.0.0.1/callback";

    public static string RegistrationBody(
        string name = "Test agent", string[]? redirects = null, string? applicationType = "native", string? clientUri = null) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["client_name"] = name,
            ["redirect_uris"] = redirects ?? [LoopbackRedirect],
            ["application_type"] = applicationType,
            ["client_uri"] = clientUri,
        }.Where(p => p.Value is not null).ToDictionary());

    public static async Task<(HttpResponseMessage Response, JsonElement Body)> RegisterAsync(HttpClient client, string? body = null, string? address = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/auth/oauth/register")
        {
            Content = new StringContent(body ?? RegistrationBody(), Encoding.UTF8, "application/json"),
        };
        if (address is not null)
        {
            request.Headers.Add(AuthAppFactory.RemoteAddressHeader, address);
        }

        var response = await client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (response, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }
}
```

`RemoteAddressHeader` works only on a factory built with `WithRemoteAddressHeader()`; the cap tests call it.

`tests/Auth.IntegrationTests/ClientRegistrationTests.cs`:

```csharp
using System.Net;
using System.Text.RegularExpressions;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 7: dynamic registration, each broken rule with its code, the shape of a 201.</summary>
public sealed partial class ClientRegistrationTests(PostgresFixture postgres, KeyMaterialFixture keys) : AuditTestBase(postgres, keys)
{
    public static TheoryData<string, string> Broken => new()
    {
        { AgentFlows.RegistrationBody(redirects: ["javascript:alert(1)"]), "invalid_redirect_uri" },
        { AgentFlows.RegistrationBody(redirects: ["myapp:/callback"]), "invalid_redirect_uri" },
        { AgentFlows.RegistrationBody(redirects: ["http://example.com/callback"]), "invalid_redirect_uri" },
        { AgentFlows.RegistrationBody(redirects: ["https://agent.example/cb#x"]), "invalid_redirect_uri" },
        { AgentFlows.RegistrationBody(redirects: ["http://[fe80::1%25eth0]/cb"]), "invalid_redirect_uri" },
        { AgentFlows.RegistrationBody(redirects: ["https://agent.exämple/cb"]), "invalid_redirect_uri" },
        { AgentFlows.RegistrationBody(redirects: Enumerable.Range(1, 6).Select(i => $"http://127.0.0.1/cb{i}").ToArray()), "invalid_redirect_uri" },
        { AgentFlows.RegistrationBody(redirects: []), "invalid_redirect_uri" },
        { AgentFlows.RegistrationBody(applicationType: "web"), "invalid_redirect_uri" },
        { AgentFlows.RegistrationBody(name: new string('a', AgentClient.NameMaxLength + 1)), "invalid_client_metadata" },
        // 51 text elements, 102 code points: the column counts code points, so this name would not fit (P1-10).
        { AgentFlows.RegistrationBody(name: string.Concat(Enumerable.Repeat("a\u0332", 51))), "invalid_client_metadata" },
        { AgentFlows.RegistrationBody(name: "Notes\u202eofficial"), "invalid_client_metadata" },
        { AgentFlows.RegistrationBody(name: "Notes\nofficial"), "invalid_client_metadata" },
        { AgentFlows.RegistrationBody(name: ""), "invalid_client_metadata" },
        { AgentFlows.RegistrationBody(applicationType: null), "invalid_client_metadata" },
        { AgentFlows.RegistrationBody(applicationType: "desktop"), "invalid_client_metadata" },
        { AgentFlows.RegistrationBody(clientUri: "http://agent.example"), "invalid_client_metadata" },
        { """{"client_name":"a","redirect_uris":["http://127.0.0.1/cb"],"application_type":"native","grant_types":["password"]}""", "invalid_client_metadata" },
        { """{"client_name":"a","redirect_uris":["http://127.0.0.1/cb"],"application_type":"native","response_types":["token"]}""", "invalid_client_metadata" },
        { """["not an object"]""", "invalid_client_metadata" },
        { """{"client_name":"a","redirect_uris":"http://127.0.0.1/cb","application_type":"native"}""", "invalid_client_metadata" },
    };

    [Theory]
    [MemberData(nameof(Broken))]
    public async Task A_broken_rule_is_refused_with_its_code(string body, string code)
    {
        Factory.WithMcp();

        var (response, json) = await AgentFlows.RegisterAsync(Client, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(code, json.GetProperty("error").GetString());
        Assert.True(json.TryGetProperty("error_description", out _));
        Assert.False(json.TryGetProperty("docs_url", out _));
        Assert.Equal(0, await InDbAsync(db => db.AgentClients.CountAsync()));
    }

    [Fact]
    public async Task A_name_of_the_column_width_is_stored()
    {
        Factory.WithMcp();
        var name = new string('a', AgentClient.NameMaxLength);

        var (response, json) = await AgentFlows.RegisterAsync(Client, AgentFlows.RegistrationBody(name: name));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(name, json.GetProperty("client_name").GetString());
        Assert.Equal(name, await InDbAsync(db => db.AgentClients.Select(c => c.Name).SingleAsync()));
    }

    [Fact]
    public async Task A_body_over_8_KiB_is_refused()
    {
        Factory.WithMcp();

        var (response, _) = await AgentFlows.RegisterAsync(Client, AgentFlows.RegistrationBody(clientUri: "https://agent.example/" + new string('a', 8200)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await InDbAsync(db => db.AgentClients.CountAsync()));
    }

    [Fact]
    public async Task A_blocked_host_is_refused()
    {
        Factory.WithMcp();
        await InDbAsync(db =>
        {
            db.AgentClientHostBlocks.Add(new AgentClientHostBlock { Host = "agent.example", BlockedAt = DateTimeOffset.UtcNow });
            return db.SaveChangesAsync();
        });

        var (response, json) = await AgentFlows.RegisterAsync(Client, AgentFlows.RegistrationBody(redirects: ["https://agent.example/cb"]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_client_metadata", json.GetProperty("error").GetString());
    }

    [Fact]
    public async Task A_valid_body_answers_201_with_the_shape_and_auth_method_none()
    {
        Factory.WithMcp();
        var body = """{"client_name":"Test agent","redirect_uris":["http://127.0.0.1:33418/callback"],"application_type":"native","token_endpoint_auth_method":"client_secret_basic","logo_uri":"https://agent.example/logo.png"}""";

        var (response, json) = await AgentFlows.RegisterAsync(Client, body);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        Assert.Equal(
            ["client_id", "client_id_issued_at", "client_name", "redirect_uris", "application_type", "grant_types", "response_types", "token_endpoint_auth_method"],
            json.EnumerateObject().Select(p => p.Name));
        var clientId = json.GetProperty("client_id").GetString()!;
        Assert.Matches(ClientIdShape(), clientId);
        Assert.Equal("none", json.GetProperty("token_endpoint_auth_method").GetString());
        Assert.Equal(["authorization_code", "refresh_token"], json.GetProperty("grant_types").EnumerateArray().Select(e => e.GetString()));

        var stored = await InDbAsync(db => db.AgentClients.AsNoTracking().SingleAsync());
        Assert.Equal(clientId, stored.ClientId);
        Assert.Equal(AgentClient.Dynamic, stored.Method);
        Assert.NotNull(stored.RegisteredFrom);

        using var scope = Factory.Services.CreateScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var application = (await applications.FindByClientIdAsync(clientId))!;
        Assert.Equal(OpenIddictConstants.ClientTypes.Public, await applications.GetClientTypeAsync(application));
        Assert.Equal(OpenIddictConstants.ConsentTypes.Explicit, await applications.GetConsentTypeAsync(application));
        Assert.Equal(["http://127.0.0.1:33418/callback"], await applications.GetRedirectUrisAsync(application));
        Assert.Equal(
            new[]
            {
                OpenIddictConstants.Permissions.Endpoints.Authorization, OpenIddictConstants.Permissions.Endpoints.Token,
                OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode, OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                OpenIddictConstants.Permissions.ResponseTypes.Code,
            }.Order(StringComparer.Ordinal),
            (await applications.GetPermissionsAsync(application)).Order(StringComparer.Ordinal));
        Assert.Null(await applications.GetClientSecretAsync(application));
    }

    [Fact]
    public async Task Registration_is_unmapped_while_dynamic_registration_is_off()
    {
        Factory.WithMcp(dynamicRegistration: false);

        using var expected = await Client.PostAsync("/auth/no-such-path", new StringContent(AgentFlows.RegistrationBody(), System.Text.Encoding.UTF8, "application/json"));
        var (actual, _) = await AgentFlows.RegisterAsync(Client);

        Assert.Equal(await McpHost.FingerprintAsync(expected), await McpHost.FingerprintAsync(actual));
    }

    [GeneratedRegex("^[a-z0-9]{24}$")]
    private static partial Regex ClientIdShape();
}
```

`tests/Auth.IntegrationTests/AgentClientCapTests.cs` (the registration half of criterion 11; Task 14 adds the "approved but never redeemed"
test and Task 15 the "slot freed at redemption" test):

```csharp
using System.Net;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 11 (caps): 20 unredeemed clients per /32 or /64, 1,000 in all; 503 with Retry-After 3600.</summary>
public sealed class AgentClientCapTests(PostgresFixture postgres, KeyMaterialFixture keys) : AuditTestBase(postgres, keys)
{
    [Fact]
    public async Task The_twenty_first_registration_from_one_address_is_503_and_another_address_still_registers()
    {
        Factory.WithMcp().WithRemoteAddressHeader();

        for (var i = 0; i < 20; i++)
        {
            var (ok, _) = await AgentFlows.RegisterAsync(Client, address: "203.0.113.7");
            Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        }

        var (refused, json) = await AgentFlows.RegisterAsync(Client, address: "203.0.113.7");
        var (other, _) = await AgentFlows.RegisterAsync(Client, address: "198.51.100.9");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.Equal("3600", refused.Headers.RetryAfter!.ToString());
        Assert.Equal("temporarily_unavailable", json.GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.Created, other.StatusCode);
    }

    [Fact]
    public async Task Two_addresses_of_one_ipv6_64_share_a_cap()
    {
        Factory.WithMcp().WithRemoteAddressHeader();

        for (var i = 0; i < 20; i++)
        {
            await AgentFlows.RegisterAsync(Client, address: $"2001:db8:1:2::{i + 1:x}");
        }

        var (refused, _) = await AgentFlows.RegisterAsync(Client, address: "2001:db8:1:2:ffff::1");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
    }

    [Fact]
    public async Task With_1000_unredeemed_clients_a_new_address_is_503()
    {
        Factory.WithMcp().WithRemoteAddressHeader();
        await InDbAsync(db => db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "OpenIddictApplications" ("Id", "ClientId", "ClientType", "ConsentType", "ConcurrencyToken")
            SELECT 'cap-' || g, 'cap' || lpad(g::text, 21, '0'), 'public', 'explicit', 'x' FROM generate_series(1, 1000) g;
            INSERT INTO "AgentClients" ("ApplicationId", "ClientId", "Method", "Name", "RegisteredFrom", "RegisteredAt")
            SELECT 'cap-' || g, 'cap' || lpad(g::text, 21, '0'), 'dynamic', 'Cap', '10.' || (g / 250) || '.' || (g % 250) || '.0/32', now()
            FROM generate_series(1, 1000) g;
            """));

        var (refused, _) = await AgentFlows.RegisterAsync(Client, address: "198.51.100.9");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
    }

    [Fact]
    public async Task Operator_clients_never_count()
    {
        Factory.WithMcp().WithRemoteAddressHeader();
        await InDbAsync(db => db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "OpenIddictApplications" ("Id", "ClientId", "ClientType", "ConsentType", "ConcurrencyToken")
            SELECT 'op-' || g, 'op' || lpad(g::text, 22, '0'), 'public', 'explicit', 'x' FROM generate_series(1, 1000) g;
            INSERT INTO "AgentClients" ("ApplicationId", "ClientId", "Method", "Name", "RegisteredAt")
            SELECT 'op-' || g, 'op' || lpad(g::text, 22, '0'), 'operator', 'Op', now() FROM generate_series(1, 1000) g;
            """));

        var (created, _) = await AgentFlows.RegisterAsync(Client, address: "198.51.100.9");

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    }
}
```

The raw `INSERT` names the OpenIddict columns of the snapshot; read them first
(`grep -n "OpenIddictEntityFrameworkCoreApplication" -A40 src/Auth.Infrastructure/Persistence/Migrations/AuthDbContextModelSnapshot.cs`)
and fill any other `NOT NULL` column the snapshot shows.

- [ ] **Step 2: Run them and see them fail**

Run: build. Expected: compile errors (`RedirectUriRule` and the other names do not exist). After the rules exist but before the endpoint is
mapped: the registration tests fail with `404`.

- [ ] **Step 3: Write the code**

`src/Auth.Server/Agents/AgentErrors.cs`:

```csharp
namespace Auth.Server.Agents;

/// <summary>Spec 0023: the error codes of the OAuth endpoints, and of the approval API's own refusal.</summary>
public static class AgentErrors
{
    public const string InvalidClient = "invalid_client";
    public const string InvalidRedirectUri = "invalid_redirect_uri";
    public const string InvalidClientMetadata = "invalid_client_metadata";
    public const string TemporarilyUnavailable = "temporarily_unavailable";
    public const string InvalidTarget = "invalid_target";
    public const string InvalidScope = "invalid_scope";
    public const string UnsupportedResponseType = "unsupported_response_type";
    public const string LoginRequired = "login_required";
    public const string AccessDenied = "access_denied";
    public const string InvalidRequest = "invalid_request";
    public const string InvalidGrant = "invalid_grant";
    public const string UnsupportedGrantType = "unsupported_grant_type";

    /// <summary>The approval API: the binding cookie is missing or wrong, or the request is bound to another account (403).</summary>
    public const string RequestNotYours = "request_not_yours";
}
```

`TenancyErrors` (in `Tenancy/Outcome.cs`): `public const string RequestNotYours = Agents.AgentErrors.RequestNotYours;` and in `StatusOf`
the arm `RequestNotYours => StatusCodes.Status403Forbidden`.

`src/Auth.Server/Agents/OAuthResults.cs`:

```csharp
using System.Globalization;
using System.Text.Json;
using Microsoft.Net.Http.Headers;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → General rules: the OAuth endpoints answer <c>{"error","error_description"}</c>, the shape MCP clients parse, with no
/// <c>docs_url</c> (spec 0022, B1) and never cached.
/// </summary>
public static class OAuthResults
{
    public static IResult Error(int status, string code, string description) => new OAuthJson(status, new OAuthErrorBody(code, description), null);

    public static IResult Unavailable() => new OAuthJson(
        StatusCodes.Status503ServiceUnavailable,
        new OAuthErrorBody(AgentErrors.TemporarilyUnavailable, "Too many unused clients. Try again later."),
        3600);

    /// <summary>Plan 0023, M5: the rate limiter's answer on the OAuth paths.</summary>
    public static IResult TooManyRequests(int seconds) => new OAuthJson(
        StatusCodes.Status429TooManyRequests,
        new OAuthErrorBody("too_many_attempts", "Too many requests. Retry after the number of seconds in Retry-After."),
        Math.Max(1, seconds));

    public static IResult Json(int status, object body) => new OAuthJson(status, body, null);

    private sealed class OAuthJson(int status, object body, int? retryAfter) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            ArgumentNullException.ThrowIfNull(httpContext);

            httpContext.Response.StatusCode = status;
            httpContext.Response.Headers[HeaderNames.CacheControl] = "no-store";
            httpContext.Response.Headers[HeaderNames.Pragma] = "no-cache";
            if (retryAfter is { } seconds)
            {
                httpContext.Response.Headers[HeaderNames.RetryAfter] = seconds.ToString(CultureInfo.InvariantCulture);
            }

            httpContext.Response.ContentType = "application/json; charset=utf-8";
            await JsonSerializer.SerializeAsync(httpContext.Response.Body, body, body.GetType(), JsonOptions, httpContext.RequestAborted);
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
}

/// <summary>The OAuth error body (RFC 6749 §5.2, RFC 7591 §3.2.2).</summary>
public sealed record OAuthErrorBody(string Error, string ErrorDescription);
```

`EndpointMetadata.cs`, beside `ProducesError`:

```csharp
    /// <summary>Plan 0023, M12: an OAuth-shaped error answer (<see cref="Agents.OAuthErrorBody"/>, no docs_url), declared for the catalog test.</summary>
    public static RouteHandlerBuilder ProducesOAuthError(this RouteHandlerBuilder builder, int status, params string[] codes) =>
        builder.Produces<Agents.OAuthErrorBody>(status).WithMetadata(new ErrorCodesMetadata(status, codes));
```

`ErrorCatalog.Codes` (plan 0022's file): add `["invalid_redirect_uri"] = [400]`, `["invalid_client_metadata"] = [400]`,
`["request_not_yours"] = [403]`; add `503` to `temporarily_unavailable` if 0022's entry lacks it. Read `ErrorCatalog.cs` and
`ErrorCatalogTests` first; if 0022 shaped the dictionary otherwise, follow its shape and say so in the hand-back.

`docs/integration/errors.md`: one section per new code, in 0022's format (read two existing sections first). Each OAuth code's section
says: "Answered by the OAuth endpoints of spec 0023 in the OAuth shape `{"error","error_description"}`, without `docs_url`." and the fix
in one sentence. `request_not_yours`: "The consent request is bound to another browser or account. Start the connection again from the
agent."

`src/Auth.Server/Agents/RedirectUriRule.cs`:

```csharp
using System.Diagnostics.CodeAnalysis;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Redirect URI rule and Matching (Decision 23). Both sides are parsed with <see cref="Uri.TryCreate(string?, UriKind, out Uri?)"/>
/// and refused unless the text is in the plain form the rule allows (lower-case scheme, no user info, no zone, no fragment, no dot segment,
/// printable ASCII). An https URI is then compared character for character; a loopback http URI by scheme, host, path and query, with the
/// port ignored. Nothing is normalized or decoded, so a text a browser would read otherwise never matches.
/// </summary>
public static class RedirectUriRule
{
    public const int MaxLength = 2000;
    public const int MaxCount = 5;

    // Spec 0023's Redirect URI rule allows "localhost" beside the two literals. RFC 8252 section 8.3 recommends the literals, because a
    // name can resolve elsewhere; the spec keeps "localhost" for local agents that use it. The host is never interchangeable: "localhost"
    // matches only "localhost".
    private static readonly string[] LoopbackHosts = ["127.0.0.1", "[::1]", "localhost"];

    /// <summary>The structural checks every redirect URI from outside passes before any other use; <paramref name="parsed"/> is the parsed form.</summary>
    public static bool TryParse(string? uri, [NotNullWhen(true)] out Uri? parsed)
    {
        parsed = null;
        if (string.IsNullOrEmpty(uri) || uri.Length > MaxLength || uri.Any(c => c <= ' ' || c > '~')
            || uri.Contains('#', StringComparison.Ordinal) || uri.Contains('\\', StringComparison.Ordinal))
        {
            return false;
        }

        if (!uri.StartsWith("https://", StringComparison.Ordinal) && !uri.StartsWith("http://", StringComparison.Ordinal))
        {
            return false;
        }

        var authority = Authority(uri);
        if (authority.Length == 0 || authority.Contains('@', StringComparison.Ordinal) || authority.Contains('%', StringComparison.Ordinal)
            || !Uri.TryCreate(uri, UriKind.Absolute, out var candidate) || candidate.UserInfo.Length > 0 || candidate.Host.Length == 0
            || !authority.StartsWith(candidate.Host, StringComparison.Ordinal) || HasDotSegment(Rest(uri)))
        {
            return false;
        }

        parsed = candidate;
        return true;
    }

    public static bool IsAllowed(string? uri, bool webClient) => TryParse(uri, out var parsed) && IsAllowed(parsed, webClient);

    public static bool IsAllowed(Uri uri, bool webClient)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!TryParse(uri.OriginalString, out var parsed))
        {
            return false;
        }

        return parsed.Scheme == Uri.UriSchemeHttps || (!webClient && IsLoopback(parsed));
    }

    public static bool IsLoopback(Uri uri) =>
        uri is not null && uri.Scheme == Uri.UriSchemeHttp && IsLoopbackHost(uri.Host);

    /// <summary>Whether <paramref name="host"/> (as <see cref="Uri.Host"/> writes it, brackets kept for IPv6) is one of the three loopback hosts.</summary>
    public static bool IsLoopbackHost(string host) => LoopbackHosts.Contains(host, StringComparer.Ordinal);

    /// <summary>Whether <paramref name="requested"/> matches one of <paramref name="registered"/> under the rule.</summary>
    public static bool Matches(string requested, IReadOnlyList<string> registered)
    {
        ArgumentNullException.ThrowIfNull(registered);

        if (!TryParse(requested, out var asked))
        {
            return false;
        }

        foreach (var candidate in registered)
        {
            if (!TryParse(candidate, out var known))
            {
                continue;
            }

            if (known.Scheme == Uri.UriSchemeHttps && string.Equals(candidate, requested, StringComparison.Ordinal))
            {
                return true;
            }

            if (IsLoopback(known) && IsLoopback(asked)
                && string.Equals(known.Scheme, asked.Scheme, StringComparison.Ordinal)
                && string.Equals(known.Host, asked.Host, StringComparison.Ordinal)
                && string.Equals(Rest(candidate), Rest(requested), StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The authority as typed: the text between "://" and the first '/' or '?'.</summary>
    private static string Authority(string uri)
    {
        var rest = uri[(uri.IndexOf("://", StringComparison.Ordinal) + 3)..];
        var end = rest.IndexOfAny(['/', '?']);
        return end < 0 ? rest : rest[..end];
    }

    /// <summary>The path and query as typed (everything after the authority).</summary>
    private static string Rest(string uri)
    {
        var start = uri.IndexOf("://", StringComparison.Ordinal) + 3;
        return uri[(start + Authority(uri).Length)..];
    }

    /// <summary>A "." or ".." path segment, also written as %2e in either case.</summary>
    private static bool HasDotSegment(string pathAndQuery)
    {
        var query = pathAndQuery.IndexOf('?', StringComparison.Ordinal);
        var path = query < 0 ? pathAndQuery : pathAndQuery[..query];
        return path.Split('/').Any(segment =>
            segment.Replace("%2e", ".", StringComparison.OrdinalIgnoreCase) is "." or "..");
    }
}
```

The scheme comparison is case-sensitive on purpose: `TryParse` refuses `HTTP://` and `HTTPS://`, so stored URIs have a lower-case scheme, and a
requested URI must match them exactly. `!authority.StartsWith(candidate.Host)` refuses an upper-case host (`http://LOCALHOST/cb`), since
`Uri.Host` writes the host in lower case; the comparison of hosts in `Matches` is therefore ordinal on text that both sides wrote the same
way. `Uri.TryCreate` refuses a port that is not a number up to 65535 (`:80%40evil.example`, `:99999`), and the `@` and `%` checks on the
authority refuse user info and an IPv6 zone before `Uri` reads them.

`src/Auth.Server/Agents/ClientNameRule.cs`:

```csharp
using System.Text;
using Auth.Infrastructure.Persistence;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Name rule: 1 to 100 characters after NFC; no control character, no bidi control, no line break. A character is a Unicode
/// code point, which is what PostgreSQL's <c>character varying</c> counts, so every name this rule accepts fits the column.
/// </summary>
public static class ClientNameRule
{
    public static string? Normalize(string? name)
    {
        if (name is null)
        {
            return null;
        }

        string normalized;
        try
        {
            normalized = name.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            return null;   // a lone surrogate
        }

        var length = normalized.EnumerateRunes().Count();
        if (length < 1 || length > AgentClient.NameMaxLength)
        {
            return null;
        }

        foreach (var c in normalized)
        {
            if (char.IsControl(c) || c is '\u2028' or '\u2029' or (>= '\u202a' and <= '\u202e') or (>= '\u2066' and <= '\u2069'))
            {
                return null;
            }
        }

        return normalized;
    }
}
```

"100 characters" is counted in code points (`Rune`s), the unit of the `character varying(100)` column, through the one constant
`AgentClient.NameMaxLength` (Task 3). A count in text elements would let 51 letters with a combining mark (102 code points) past the rule
and into a `500` at the insert; the `"a\u0332"` row of `Broken` pins that. Write the bidi characters in code as `\u202a`-style escapes only inside C# (a raw bidi character is invisible in a
diff and in review; the tests above use the escape too).

`src/Auth.Server/Agents/AgentClientStore.cs`:

```csharp
using Auth.Infrastructure.Persistence;
using Auth.Server.Email;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;

namespace Auth.Server.Agents;

public sealed record NewAgentClient(
    string ClientId, string Method, string Name, string? ClientUri, IReadOnlyList<string> RedirectUris, string? RegisteredFrom,
    DateTimeOffset? MetadataExpiresAt);

/// <summary>
/// Spec 0023 → Client registration and Storage: makes the OpenIddict application of an agent's client and its <c>AgentClients</c> row, and
/// answers the two caps and the host blocks.
/// </summary>
public sealed class AgentClientStore(AuthDbContext db, IOpenIddictApplicationManager applications, TimeProvider clock)
{
    public const int PerPrefixCap = 20;
    public const int TotalCap = 1000;

    public static readonly IReadOnlyList<string> ClientPermissions =
    [
        OpenIddictConstants.Permissions.Endpoints.Authorization,
        OpenIddictConstants.Permissions.Endpoints.Token,
        OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
        OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
        OpenIddictConstants.Permissions.ResponseTypes.Code,
    ];

    /// <summary>True when a new client from <paramref name="prefix"/> would pass a cap. Operator clients (prefix null) never count.</summary>
    public async Task<bool> CapRefusalAsync(string? prefix, CancellationToken cancellationToken)
    {
        if (prefix is null)
        {
            return false;
        }

        var counting = db.AgentClients.Where(c => c.RegisteredFrom != null);
        return await counting.CountAsync(c => c.RegisteredFrom == prefix, cancellationToken) >= PerPrefixCap
            || await counting.CountAsync(cancellationToken) >= TotalCap;
    }

    public Task<bool> IsHostBlockedAsync(string host, CancellationToken cancellationToken)
    {
        var lowered = host.ToLowerInvariant();
        return db.AgentClientHostBlocks.AnyAsync(b => b.Host == lowered, cancellationToken);
    }

    /// <summary>Whether any redirect URI's host, or the metadata URL's host, is blocked.</summary>
    public async Task<bool> AnyHostBlockedAsync(IEnumerable<string> uris, CancellationToken cancellationToken)
    {
        foreach (var uri in uris)
        {
            if (Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && await IsHostBlockedAsync(parsed.IdnHost, cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    public async Task<AgentClient> CreateAsync(NewAgentClient client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);

        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = client.ClientId,
            ClientType = OpenIddictConstants.ClientTypes.Public,
            ConsentType = OpenIddictConstants.ConsentTypes.Explicit,
            DisplayName = client.Name,
        };
        foreach (var permission in ClientPermissions)
        {
            descriptor.Permissions.Add(permission);
        }

        foreach (var redirect in client.RedirectUris)
        {
            descriptor.RedirectUris.Add(new Uri(redirect, UriKind.Absolute));
        }

        // The application and its row are one change: a failure between them must not leave an application without a row. The OpenIddict
        // stores use this request's AuthDbContext, so they join the transaction. A caller that already holds one keeps it.
        await using var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        var application = await applications.CreateAsync(descriptor, cancellationToken);
        var row = new AgentClient
        {
            ApplicationId = (await applications.GetIdAsync(application, cancellationToken))!,
            ClientId = client.ClientId,
            Method = client.Method,
            Name = client.Name,
            ClientUri = client.ClientUri,
            RegisteredFrom = client.RegisteredFrom,
            RegisteredAt = StorableTime.Now(clock),
            MetadataExpiresAt = client.MetadataExpiresAt,
        };
        db.AgentClients.Add(row);
        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return row;
    }

    public Task<AgentClient?> FindByClientIdAsync(string clientId, CancellationToken cancellationToken) =>
        db.AgentClients.SingleOrDefaultAsync(c => c.ClientId == clientId, cancellationToken);
}
```

Probe (To verify: redirect URIs kept as typed): `descriptor.RedirectUris` takes `Uri`, and OpenIddict stores `Uri.OriginalString`? Read back
with `GetRedirectUrisAsync` in `A_valid_body_answers_201...`: it must equal the registered text exactly. If OpenIddict stores
`AbsoluteUri` (which would add a trailing `/` to `https://host` or decode), stop and report. `StorableTime.Now` is the helper of
`Auth.Server` that truncates to microseconds (`grep -rn "class StorableTime" src`).

`src/Auth.Server/Agents/RegistrationEndpoint.cs`:

```csharp
using System.Security.Cryptography;
using System.Text.Json;
using Auth.Infrastructure.Persistence;
using Auth.Server.Network;

namespace Auth.Server.Agents;

/// <summary>Spec 0023 → Dynamic registration (RFC 7591): anonymous, JSON, 8 KiB. Writes no audit row (Decision 18); one information log line.</summary>
public static partial class RegistrationEndpoint
{
    private const int MaxBody = 8 * 1024;
    private static readonly string[] AllowedGrantTypes = ["authorization_code", "refresh_token"];

    public static async Task<IResult> HandleAsync(
        HttpContext http, AgentClientStore store, TimeProvider clock, ILoggerFactory loggers)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(store);

        if (await ReadBodyAsync(http) is not { } body || body.ValueKind != JsonValueKind.Object)
        {
            return Metadata("The body must be a JSON object of at most 8 KiB.");
        }

        if (!TryStrings(body, "redirect_uris", out var redirects) || redirects.Count is 0 or > RedirectUriRule.MaxCount)
        {
            return redirects is null ? Metadata("redirect_uris must be an array of strings.") : Redirect("A client has 1 to 5 redirect URIs.");
        }

        var type = body.TryGetProperty("application_type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        if (type is not ("native" or "web"))
        {
            return Metadata("application_type must be native or web.");
        }

        if (redirects.Any(r => !RedirectUriRule.IsAllowed(r, type == "web")))
        {
            return Redirect("Each redirect URI is https, or http on 127.0.0.1, [::1] or localhost; no fragment, no user info.");
        }

        var name = body.TryGetProperty("client_name", out var n) && n.ValueKind == JsonValueKind.String ? ClientNameRule.Normalize(n.GetString()) : null;
        if (name is null)
        {
            return Metadata("client_name must be 1 to 100 characters, without control or bidirectional characters.");
        }

        string? clientUri = null;
        if (body.TryGetProperty("client_uri", out var u))
        {
            clientUri = u.ValueKind == JsonValueKind.String ? u.GetString() : null;
            if (clientUri is null || clientUri.Length > RedirectUriRule.MaxLength || !Uri.TryCreate(clientUri, UriKind.Absolute, out var parsed)
                || parsed.Scheme != Uri.UriSchemeHttps || parsed.UserInfo.Length > 0)
            {
                return Metadata("client_uri must be an https URL.");
            }
        }

        if (!SubsetOf(body, "grant_types", AllowedGrantTypes) || !SubsetOf(body, "response_types", ["code"]))
        {
            return Metadata("grant_types and response_types allow authorization_code, refresh_token and code only.");
        }

        if (await store.AnyHostBlockedAsync(clientUri is null ? redirects : [.. redirects, clientUri], http.RequestAborted))
        {
            return Metadata("This client cannot be registered.");
        }

        var prefix = ClientAddress.PartitionOf(http);
        if (await store.CapRefusalAsync(prefix, http.RequestAborted))
        {
            return OAuthResults.Unavailable();
        }

        var clientId = NewClientId();
        await store.CreateAsync(new NewAgentClient(clientId, AgentClient.Dynamic, name, clientUri, redirects, prefix, null), http.RequestAborted);
        LogRegistered(loggers.CreateLogger("Auth.Server.Agents.Registration"), clientId);

        return OAuthResults.Json(StatusCodes.Status201Created, new Dictionary<string, object>
        {
            ["client_id"] = clientId,
            ["client_id_issued_at"] = clock.GetUtcNow().ToUnixTimeSeconds(),
            ["client_name"] = name,
            ["redirect_uris"] = redirects,
            ["application_type"] = type,
            ["grant_types"] = AllowedGrantTypes,
            ["response_types"] = new[] { "code" },
            ["token_endpoint_auth_method"] = "none",
        });
    }

    /// <summary>24 characters of a-z0-9 from a CSPRNG (about 124 bits).</summary>
    internal static string NewClientId() => RandomNumberGenerator.GetString("abcdefghijklmnopqrstuvwxyz0123456789", 24);

    private static IResult Metadata(string description) =>
        OAuthResults.Error(StatusCodes.Status400BadRequest, AgentErrors.InvalidClientMetadata, description);

    private static IResult Redirect(string description) =>
        OAuthResults.Error(StatusCodes.Status400BadRequest, AgentErrors.InvalidRedirectUri, description);

    private static async Task<JsonElement?> ReadBodyAsync(HttpContext http)
    {
        if (http.Request.ContentLength is > MaxBody)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        int read;
        while ((read = await http.Request.Body.ReadAsync(chunk, http.RequestAborted)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxBody)
            {
                return null;
            }
        }

        try
        {
            using var document = JsonDocument.Parse(buffer.ToArray(), new JsonDocumentOptions { MaxDepth = 8 });
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryStrings(JsonElement body, string name, out List<string> values)
    {
        values = null!;
        if (!body.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array
            || array.EnumerateArray().Any(e => e.ValueKind != JsonValueKind.String))
        {
            return false;
        }

        values = array.EnumerateArray().Select(e => e.GetString()!).ToList();
        return true;
    }

    private static bool SubsetOf(JsonElement body, string name, string[] allowed) =>
        !body.TryGetProperty(name, out _) || (TryStrings(body, name, out var values) && values.All(v => allowed.Contains(v, StringComparer.Ordinal)));

    [LoggerMessage(Level = LogLevel.Information, Message = "An agent client registered itself: {ClientId}.")]
    private static partial void LogRegistered(ILogger logger, string clientId);
}
```

`TryStrings` for `redirect_uris` when the member is a string (not an array) leaves `values` null, so the answer is
`invalid_client_metadata`, as the last `Broken` case expects; an empty array gives `invalid_redirect_uri`. The `415` for another charset
and the 8 KiB rule of General rules: read how `ReadsJson<T>` checks the media type (`EndpointMetadata.cs`) and apply the same check first;
a non-JSON content type is `invalid_client_metadata` here (RFC 7591 has no `415`). Say in the hand-back which you did.

`Program.cs`, with the other feature-gated maps:

```csharp
var mcp = app.Services.GetRequiredService<McpFeature>();
if (mcp.Enabled && mcp.Option.DynamicRegistration)
{
    app.MapPost(McpPaths.Register, RegistrationEndpoint.HandleAsync)
        .ExcludeFromDescription()   // Task 18 replaces this with the OpenAPI metadata
        .ProducesOAuthError(StatusCodes.Status400BadRequest, AgentErrors.InvalidRedirectUri, AgentErrors.InvalidClientMetadata)
        .ProducesOAuthError(StatusCodes.Status503ServiceUnavailable, AgentErrors.TemporarilyUnavailable);
}
```

and register `builder.Services.AddScoped<AgentClientStore>();`.

`ExcludeFromDescription()` keeps the OpenAPI document unchanged until Task 18 (so `OpenApiSnapshotTests` and `McpFeatureOffTests` stay
green); Task 18 removes that line and pins the operation.

- [ ] **Step 4: Run them and see them pass**

Run: build; `--filter-class "*RedirectUriMatchingTests"`, `"*ClientRegistrationTests"`, `"*AgentClientCapTests"`, `"*ErrorCatalogTests"`,
`"*ErrorDocsTests"`, `"*McpFeatureOffTests"`.
Expected: all green.

Teeth: `RedirectUriMatchingTests` (`localhost` against `127.0.0.1`) goes red when `Matches` compares hosts without regard to the loopback
host set (`IsLoopback` on both, hosts not compared); the row `http://[::1]/callback` against `http://127.0.0.1/callback` goes red when
the host comparison in `Matches` is removed; the row `http://127.0.0.1@evil.example/callback` of `A_redirect_uri_follows_the_rule` goes red
when the `@` check and the `UserInfo` check in `TryParse` are both removed (remove both, see it red, restore); the row
`http://127.0.0.1/cb/..` goes red when `HasDotSegment` is removed; `A_broken_rule_is_refused...` (the bidi case) goes red when `ClientNameRule` drops the
bidi range; its `"a\u0332"` row goes red when `ClientNameRule` counts text elements again (`StringInfo.LengthInTextElements`), and then
`A_name_of_the_column_width_is_stored` stays green (so the row, not the column, is what catches it); `The_twenty_first_registration...`
goes red when `CapRefusalAsync` uses `>` instead of `>=`.

- [ ] **Step 5: Hand back** (the orchestrator commits `feat(mcp): dynamic client registration with redirect and name rules and caps`)

---

### Task 8: CORS only on the five paths, and rate limits (security)

Criteria 6 (except the token endpoint's cookie and header, which Task 15 adds) and 26. Negative tests first: no CORS anywhere else.

**Files:**
- Create: `src/Auth.Server/Agents/McpCorsMiddleware.cs`
- Modify: `src/Auth.Server/RateLimiting/RatePolicy.cs`, `RateLimitMiddleware.cs`, `src/Auth.Server/Program.cs`
- Create: `tests/Auth.IntegrationTests/McpCorsTests.cs`, `McpRateLimitTests.cs`, `RatePoliciesTests.cs`
- Modify: `tests/Auth.IntegrationTests/RatePolicyTests.cs`: `The_names_and_defaults_are_those_of_the_contract` (lines 86-87 today) pins
  the five names and permits of `Enum.GetValues<RatePolicy>()`; with `Register = 5` they become six:
  `["login", "refresh", "email", "invite", "general", "register"]` and `[30, 60, 10, 20, 300, 10]`. No other assertion of the class changes
  (`grep -rn "GetValues<RatePolicy>" tests` finds only these two lines).
- Modify: `deploy/docker-compose.yml` and `deploy/docker-compose.prod.yml` (after the `General` line:
  `Auth__RateLimit__Register__PermitPerMinute: ${AUTH_RATE_LIMIT_REGISTER:-}`), `.env.example` and `deploy/.env.prod.example`
  (`AUTH_RATE_LIMIT_REGISTER=` after `AUTH_RATE_LIMIT_GENERAL=`; empty means the default, 10), `scripts/check-pins.py`
  (`"Auth__RateLimit__Register__PermitPerMinute"` in `LIMITER_SETTINGS` after the `General` entry, and "the five" becomes "the six" in
  rule 4 of the docstring). All five files are LF or CRLF as they are now; the YAML and Python files are LF (`.gitattributes`).

**Interfaces:**
- Consumes: `McpPaths.IsCors`, `McpPaths.IsMetadata`, `McpPaths.IsToken` (Task 4), `OAuthResults.TooManyRequests` (Task 7).
- Produces: `RatePolicy.Register = 5`; `RatePolicies.Classify(string method, PathString path, bool apiKeysOn = false, bool mcpOn = false)`;
  `RatePolicies.IsOAuthPath(PathString path)`.

- [ ] **Step 1: Write the failing tests**

`tests/Auth.IntegrationTests/McpCorsTests.cs`:

```csharp
using System.Net;
using System.Text.Json;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Auth.Server.RateLimiting;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 6: CORS "*" on five paths only, never with credentials; the preflight answered before OpenIddict.</summary>
public sealed class McpCorsTests(PostgresFixture postgres, KeyMaterialFixture keys) : SessionTestBase(postgres, keys)
{
    public static TheoryData<string, string> CorsPaths => new()
    {
        { McpPaths.AuthorizationServerMetadata, "GET" },
        { McpPaths.OpenIdAppendedMetadata, "GET" },
        { McpPaths.OpenIdMetadata, "GET" },
        { McpPaths.Register, "POST" },
        { McpPaths.Token, "POST" },
    };

    public static TheoryData<string, string> NoCorsPaths => new()
    {
        { McpPaths.Authorize, "GET" },
        { McpPaths.Requests + "/abc", "GET" },
        { McpPaths.Requests + "/abc/approve", "POST" },
        { McpPaths.AccountAgents, "GET" },
        { "/auth/login", "POST" },
        { "/auth/refresh", "POST" },
        { "/auth/.well-known/jwks.json", "GET" },
    };

    [Theory]
    [MemberData(nameof(CorsPaths))]
    public async Task A_cors_path_answers_star_without_credentials(string path, string method)
    {
        Factory.WithMcp();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.Add("Origin", "https://inspector.example");
        if (method == "POST")
        {
            request.Content = new StringContent("", System.Text.Encoding.UTF8, path == McpPaths.Token ? "application/x-www-form-urlencoded" : "application/json");
        }

        using var response = await Client.SendAsync(request);

        Assert.Equal("*", Single(response, "Access-Control-Allow-Origin"));
        Assert.Equal("WWW-Authenticate, Retry-After", Single(response, "Access-Control-Expose-Headers"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
    }

    [Theory]
    [MemberData(nameof(CorsPaths))]
    public async Task A_preflight_answers_204_before_openiddict(string path, string method)
    {
        Factory.WithMcp();
        using var request = new HttpRequestMessage(HttpMethod.Options, path);
        request.Headers.Add("Origin", "https://inspector.example");
        request.Headers.Add("Access-Control-Request-Method", method);
        request.Headers.Add("Access-Control-Request-Headers", "content-type");

        using var response = await Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("*", Single(response, "Access-Control-Allow-Origin"));
        Assert.Equal("GET, POST", Single(response, "Access-Control-Allow-Methods"));
        Assert.Equal("Content-Type", Single(response, "Access-Control-Allow-Headers"));
        Assert.Equal("600", Single(response, "Access-Control-Max-Age"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
        Assert.Equal("", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [MemberData(nameof(NoCorsPaths))]
    public async Task Every_other_path_has_no_cors_header(string path, string method)
    {
        Factory.WithMcp();
        foreach (var verb in new[] { method, "OPTIONS" })
        {
            using var request = new HttpRequestMessage(new HttpMethod(verb), path);
            request.Headers.Add("Origin", "https://evil.example");
            request.Headers.Add("Access-Control-Request-Method", method);

            using var response = await Client.SendAsync(request);

            Assert.DoesNotContain(response.Headers, h => h.Key.StartsWith("Access-Control-", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public async Task A_429_on_a_cors_path_carries_the_headers_and_the_oauth_shape()
    {
        Factory.WithMcp().WithSetting(RateLimitSettings.EnabledKey, "true").WithSetting("Auth:RateLimit:Register:PermitPerMinute", "1");
        await AgentFlows.RegisterAsync(Client);

        using var request = new HttpRequestMessage(HttpMethod.Post, McpPaths.Register)
        {
            Content = new StringContent(AgentFlows.RegistrationBody(), System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Origin", "https://inspector.example");
        using var response = await Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("*", Single(response, "Access-Control-Allow-Origin"));
        Assert.NotNull(response.Headers.RetryAfter);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(["error", "error_description"], body.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal("too_many_attempts", body.RootElement.GetProperty("error").GetString());
        Assert.Equal(
            "Too many requests. Retry after the number of seconds in Retry-After.",
            body.RootElement.GetProperty("error_description").GetString());
    }

    [Fact]
    public async Task With_the_feature_off_no_path_answers_cors()
    {
        foreach (var path in new[] { McpPaths.OpenIdMetadata, McpPaths.Token, McpPaths.Register })
        {
            using var request = new HttpRequestMessage(HttpMethod.Options, path);
            request.Headers.Add("Origin", "https://inspector.example");
            request.Headers.Add("Access-Control-Request-Method", "POST");

            using var response = await Client.SendAsync(request);

            Assert.DoesNotContain(response.Headers, h => h.Key.StartsWith("Access-Control-", StringComparison.OrdinalIgnoreCase));
        }
    }

    private static string Single(HttpResponseMessage response, string header) =>
        Assert.Single(response.Headers.GetValues(header));
}
```

`tests/Auth.IntegrationTests/RatePoliciesTests.cs` (unit; plan 0023, M10):

```csharp
using Auth.Server.RateLimiting;
using Microsoft.AspNetCore.Http;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 26 (unit): each path of the spec under its policy, on and off.</summary>
public sealed class RatePoliciesTests
{
    [Theory]
    [InlineData("POST", "/auth/oauth/register", RatePolicy.Register)]
    [InlineData("GET", "/auth/oauth/authorize", RatePolicy.Login)]
    [InlineData("POST", "/auth/oauth/authorize", RatePolicy.Login)]
    [InlineData("POST", "/auth/oauth/token", RatePolicy.Refresh)]
    [InlineData("GET", "/auth/oauth/requests/abc", RatePolicy.General)]
    [InlineData("POST", "/auth/oauth/requests/abc/approve", RatePolicy.General)]
    [InlineData("POST", "/auth/oauth/requests/abc/deny", RatePolicy.General)]
    [InlineData("GET", "/auth/account/agents", RatePolicy.General)]
    [InlineData("DELETE", "/auth/org/agents/abc", RatePolicy.General)]
    [InlineData("GET", "/auth/.well-known/openid-configuration", RatePolicy.General)]
    [InlineData("GET", "/.well-known/oauth-authorization-server/auth", RatePolicy.General)]
    [InlineData("GET", "/.well-known/openid-configuration/auth", RatePolicy.General)]
    [InlineData("OPTIONS", "/.well-known/openid-configuration/auth", RatePolicy.General)]
    public void With_the_feature_on_each_path_has_its_policy(string method, string path, RatePolicy policy) =>
        Assert.Equal(policy, RatePolicies.Classify(method, new PathString(path), apiKeysOn: false, mcpOn: true));

    [Theory]
    [InlineData("POST", "/auth/oauth/register", RatePolicy.General)]
    [InlineData("GET", "/auth/oauth/authorize", RatePolicy.General)]
    [InlineData("POST", "/auth/oauth/token", RatePolicy.General)]
    [InlineData("GET", "/.well-known/oauth-authorization-server/auth", null)]
    [InlineData("GET", "/.well-known/openid-configuration/auth", null)]
    public void With_the_feature_off_each_path_is_classified_as_unmapped(string method, string path, RatePolicy? policy) =>
        Assert.Equal(policy, RatePolicies.Classify(method, new PathString(path), apiKeysOn: false, mcpOn: false));

    [Fact]
    public void Register_keeps_the_index_by_value()
    {
        Assert.Equal(5, (int)RatePolicy.Register);
        Assert.Equal("register", RatePolicies.NameOf(RatePolicy.Register));
        Assert.Equal(10, RatePolicies.DefaultPermitPerMinute(RatePolicy.Register));
    }
}
```

`tests/Auth.IntegrationTests/McpRateLimitTests.cs`:

```csharp
using System.Net;
using System.Text.Json;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Auth.Server.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 26: the register policy, the OAuth shape of a 429, rate_limit.hit.</summary>
public sealed class McpRateLimitTests(PostgresFixture postgres, KeyMaterialFixture keys) : AuditTestBase(postgres, keys)
{
    [Fact]
    public async Task The_eleventh_registration_in_a_minute_is_429()
    {
        Factory.WithMcp().WithSetting(RateLimitSettings.EnabledKey, "true");

        for (var i = 0; i < 10; i++)
        {
            var (ok, _) = await AgentFlows.RegisterAsync(Client);
            Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        }

        var (limited, json) = await AgentFlows.RegisterAsync(Client);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("too_many_attempts", json.GetProperty("error").GetString());
        Assert.True(json.TryGetProperty("error_description", out _));
        Assert.False(json.TryGetProperty("docs_url", out _));
        Assert.Equal(1, await InDbAsync(db => db.AuditEvents.CountAsync(e => e.Kind == "rate_limit.hit")));
    }

    [Theory]
    [InlineData("/auth/oauth/authorize", "GET", "Auth:RateLimit:Login:PermitPerMinute")]
    [InlineData("/auth/oauth/token", "POST", "Auth:RateLimit:Refresh:PermitPerMinute")]
    [InlineData("/.well-known/oauth-authorization-server/auth", "GET", "Auth:RateLimit:General:PermitPerMinute")]
    public async Task Each_oauth_path_is_limited_by_its_policy_in_the_oauth_shape(string path, string method, string key)
    {
        Factory.WithMcp().WithSetting(RateLimitSettings.EnabledKey, "true").WithSetting(key, "1");

        using var first = await Client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));
        using var second = await Client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        using var body = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal(["error", "error_description"], body.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal("too_many_attempts", body.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task The_approval_api_keeps_the_json_api_shape()
    {
        Factory.WithMcp().WithSetting(RateLimitSettings.EnabledKey, "true").WithSetting("Auth:RateLimit:General:PermitPerMinute", "1");

        await Client.GetAsync(McpPaths.Requests + "/abc");
        using var second = await Client.GetAsync(McpPaths.Requests + "/abc");

        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.Contains("\"retry_after_seconds\"", await second.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }
}
```

The audit table and kind: read `AuditKinds.RateLimitHit` and the `DbSet` name (`grep -n "DbSet<AuditEvent>" src/Auth.Infrastructure`)
and use those names. The approval API is mapped in Task 13; here `/auth/oauth/requests/abc` is still unmapped, which is enough for the
limiter (it runs before routing).

- [ ] **Step 2: Run them and see them fail**

Run: build. Expected: compile errors (`RatePolicy.Register`, the `mcpOn` parameter). Then the CORS tests fail: no header anywhere, and
`OPTIONS /auth/oauth/token` answers `400` from `UnhandledTokenRequestGuard`.

- [ ] **Step 3: Write the code**

`RatePolicy.cs`: `Register = 5,` after `General = 4,`; `RatePolicy.Register => "register"` in `NameOf`; `RatePolicy.Register => 10` in
`DefaultPermitPerMinute`; the summary line "Requests per minute: 30, 60, 10, 20, 300 and 10."; the enum summary "The five limits" becomes
"The six limits of spec 0008 and spec 0023". `RatePolicyTests`, the compose files, the env examples and `check-pins.py` as in Files.
Then `Classify`:

```csharp
    public static RatePolicy? Classify(string method, PathString path, bool apiKeysOn = false, bool mcpOn = false)
    {
        ArgumentNullException.ThrowIfNull(method);

        // Spec 0023 -> Rate limits: while the feature is on, the two metadata paths outside /auth are general; off, they are no Auth-Core path.
        if (mcpOn && Agents.McpPaths.IsMetadata(path))
        {
            return RatePolicy.General;
        }

        if (!path.StartsWithSegments("/auth", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
```

and after the provider round-trip `if`:

```csharp
        // Spec 0023: the authorization endpoint writes a row and may fetch a document, so it counts as a sign-in step. Every method: a POST
        // is refused by AgentAuthorizeMethodGuard (Task 11), but it must not reach that refusal under the larger general limit.
        if (mcpOn && trimmed.Equals(Agents.McpPaths.Authorize, StringComparison.OrdinalIgnoreCase))
        {
            return RatePolicy.Login;
        }
```

and after `if (!HttpMethods.IsPost(method))`:

```csharp
        if (mcpOn && trimmed.Equals(Agents.McpPaths.Register, StringComparison.OrdinalIgnoreCase))
        {
            return RatePolicy.Register;
        }

        if (mcpOn && trimmed.Equals(Agents.McpPaths.Token, StringComparison.OrdinalIgnoreCase))
        {
            return RatePolicy.Refresh;
        }
```

and the helper:

```csharp
    /// <summary>Plan 0023, M5: the paths whose 429 has the OAuth shape.</summary>
    public static bool IsOAuthPath(PathString path) =>
        Agents.McpPaths.IsMetadata(path) || Agents.McpPaths.IsToken(path)
        || path.Equals(Agents.McpPaths.Register, StringComparison.OrdinalIgnoreCase)
        || path.Equals(Agents.McpPaths.Authorize, StringComparison.OrdinalIgnoreCase);
```

Probe (To verify: every caller of `Classify`): `grep -rn "Classify(" src tests`. Each caller passes the flag or keeps the default `false`
deliberately; list them in the hand-back.

`RateLimitMiddleware`: add the constructor parameter `Agents.McpFeature mcp`, the field `private readonly bool _mcpOn = mcp.Enabled;`,
pass `_mcpOn` to `Classify`, and answer:

```csharp
                await (_mcpOn && RatePolicies.IsOAuthPath(context.Request.Path)
                    ? Agents.OAuthResults.TooManyRequests(decision.RetryAfterSeconds)
                    : new TooManyRequestsResult(decision.RetryAfterSeconds)).ExecuteAsync(context);
```

`RateLimitSettings.Load` loops over `Enum.GetValues<RatePolicy>()` (check: `grep -n "GetValues" src/Auth.Server/RateLimiting/*.cs`); if it
lists the policies by hand instead, add `Register` there and say so.

`src/Auth.Server/Agents/McpCorsMiddleware.cs`:

```csharp
namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → CORS on the public OAuth endpoints (Decision 20): <c>*</c> on the five paths, never credentials. A preflight is answered here,
/// before OpenIddict claims the path; for the other methods the headers are added when the answer starts, so a 429 and every OAuth error
/// carry them. Off: does nothing. Placed after UseClientAddress and before RateLimitMiddleware.
/// </summary>
public sealed class McpCorsMiddleware(RequestDelegate next, McpFeature feature)
{
    private readonly bool _on = feature.Enabled;
    private readonly bool _dynamic = feature.Enabled && feature.Option.DynamicRegistration;

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var path = context.Request.Path;
        if (!_on || !McpPaths.IsCors(path) || (!_dynamic && path.Equals(McpPaths.Register, StringComparison.OrdinalIgnoreCase)))
        {
            return next(context);
        }

        if (HttpMethods.IsOptions(context.Request.Method))
        {
            Apply(context.Response.Headers);
            context.Response.Headers.AccessControlAllowMethods = "GET, POST";
            context.Response.Headers.AccessControlAllowHeaders = "Content-Type";
            context.Response.Headers.AccessControlMaxAge = "600";
            context.Response.StatusCode = StatusCodes.Status204NoContent;
            return Task.CompletedTask;
        }

        context.Response.OnStarting(() =>
        {
            Apply(context.Response.Headers);
            return Task.CompletedTask;
        });
        return next(context);
    }

    private static void Apply(IHeaderDictionary headers)
    {
        headers.AccessControlAllowOrigin = "*";
        headers.AccessControlExposeHeaders = "WWW-Authenticate, Retry-After";
    }
}
```

With dynamic registration off, `/auth/oauth/register` is unmapped and must answer as unmapped, so it gets no CORS either.

`Program.cs`: `app.UseMiddleware<McpCorsMiddleware>();` on the line after `UseClientAddress(proxies)` and before
`UseMiddleware<RateLimitMiddleware>()`.

- [ ] **Step 4: Run them and see them pass**

Run: build; `--filter-class` for each of `"*McpCorsTests"`, `"*RatePoliciesTests"`, `"*McpRateLimitTests"`, `"*RatePolicyTests"`,
`"*RatePolicySignupTests"`, `"*RateLimitSettingsTests"`, `"*RateLimitDefaultsTests"`, `"*RateLimitMiddlewareTests"`,
`"*RateLimitProxyTests"`, `"*RateLimitAuditTests"`, `"*ApiKeyRateLimitTests"`, `"*SignupRateLimitTests"`, `"*AuditRateLimitTests"`,
`"*AuditRateLimitOverflowTests"`, `"*McpFeatureOffTests"`; each run reports more than 0 tests. Then `python scripts/check-pins.py` (exit 0).
Expected: all green.

Teeth: `Every_other_path_has_no_cors_header` (authorize) goes red when `IsCors` adds `Authorize`; `A_preflight_answers_204...` (token) goes
red when the middleware is registered after `RateLimitMiddleware` and `UseAuthentication` (`400` from the guard); `RatePoliciesTests`'
register case goes red when `Register` is checked after the `!IsPost` early return, and its `POST /auth/oauth/authorize` row goes red when
the authorize branch keeps an `IsGet` condition; `python scripts/check-pins.py` fails when the
`Register` line is removed from `deploy/docker-compose.yml` (restore it).

- [ ] **Step 5: Hand back** (the orchestrator commits `feat(mcp): CORS on the five public OAuth paths and the register rate limit`)

---

### Task 9: The SSRF address guard (security)

Criterion 9. A pure unit of code and its unit tests; Task 10 wires it into the fetch. Negative tests first: every refused block.

**Files:**
- Create: `src/Auth.Server/Agents/MetadataAddressGuard.cs`, `src/Auth.Server/Agents/MetadataHttpClient.cs`
- Modify: `src/Auth.Server/Program.cs` (the named client)
- Create: `tests/Auth.IntegrationTests/MetadataAddressGuardTests.cs`

**Interfaces:**
- Produces:
  - `MetadataAddressGuard.IsAllowed(IPAddress address)`.
  - `MetadataAddressGuard.ConnectAsync(DnsEndPoint endpoint, Func<string, CancellationToken, Task<IPAddress[]>> resolve,
    Func<IPAddress, int, CancellationToken, Task<Stream>> connect, CancellationToken)`: resolves once, keeps only allowed addresses, connects
    to the first that answers; throws `HttpRequestException` when none is allowed. The `ConnectCallback` is this method with the system's
    DNS and a `Socket`.
  - `MetadataHttpClient.Name = "auth-core-client-metadata"`, `MetadataHttpClient.Add(IServiceCollection services)`,
    `MetadataHttpClient.CreateHandler()` (the `SocketsHttpHandler`, internal, for the probe test).

- [ ] **Step 1: Write the failing tests**

`tests/Auth.IntegrationTests/MetadataAddressGuardTests.cs`:

```csharp
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using Auth.Server.Agents;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0023, criterion 9: only global unicast addresses; IPv4-mapped unwrapped; the address checked is the address connected, so a second
/// resolution that turns private changes nothing.
/// </summary>
public sealed class MetadataAddressGuardTests
{
    [Theory]
    [InlineData("0.1.2.3")]
    [InlineData("10.0.0.1")]
    [InlineData("100.64.0.1")]
    [InlineData("127.0.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("172.16.0.1")]
    [InlineData("192.0.0.1")]
    [InlineData("192.0.2.1")]
    [InlineData("192.88.99.1")]
    [InlineData("192.168.0.1")]
    [InlineData("198.18.0.1")]
    [InlineData("198.51.100.1")]
    [InlineData("203.0.113.1")]
    [InlineData("224.0.0.1")]
    [InlineData("240.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("::")]
    [InlineData("::1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("::ffff:10.0.0.1")]
    [InlineData("64:ff9b::a00:1")]
    [InlineData("64:ff9b:1::1")]
    [InlineData("2001::1")]
    [InlineData("2001:db8::1")]
    [InlineData("2002:a00:1::1")]
    [InlineData("3fff::1")]
    [InlineData("fc00::1")]
    [InlineData("fe80::1")]
    [InlineData("fec0::1")]
    [InlineData("ff02::1")]
    public void A_refused_block_is_refused(string address) =>
        Assert.False(MetadataAddressGuard.IsAllowed(IPAddress.Parse(address)));

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("::ffff:8.8.8.8")]
    [InlineData("2606:4700::1111")]
    [InlineData("172.32.0.1")]
    [InlineData("100.128.0.1")]
    [InlineData("198.20.0.1")]
    [InlineData("2001:200::1")]
    public void A_global_unicast_address_is_allowed(string address) =>
        Assert.True(MetadataAddressGuard.IsAllowed(IPAddress.Parse(address)));

    [Fact]
    public async Task The_checked_address_is_the_connected_address()
    {
        var resolutions = 0;
        var connected = new List<IPAddress>();
        Task<IPAddress[]> Resolve(string host, CancellationToken _) =>
            Task.FromResult(++resolutions == 1 ? new[] { IPAddress.Parse("8.8.8.8") } : [IPAddress.Parse("10.0.0.1")]);
        Task<Stream> Connect(IPAddress address, int port, CancellationToken _)
        {
            connected.Add(address);
            return Task.FromResult<Stream>(new MemoryStream());
        }

        await using var stream = await MetadataAddressGuard.ConnectAsync(new DnsEndPoint("agent.example", 443), Resolve, Connect, CancellationToken.None);

        Assert.Equal(1, resolutions);
        Assert.Equal([IPAddress.Parse("8.8.8.8")], connected);
    }

    [Fact]
    public async Task A_host_with_only_private_addresses_is_never_connected()
    {
        var connected = false;
        Task<IPAddress[]> Resolve(string host, CancellationToken _) => Task.FromResult(new[] { IPAddress.Parse("10.0.0.1"), IPAddress.Parse("::1") });
        Task<Stream> Connect(IPAddress address, int port, CancellationToken _)
        {
            connected = true;
            return Task.FromResult<Stream>(new MemoryStream());
        }

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            MetadataAddressGuard.ConnectAsync(new DnsEndPoint("agent.example", 443), Resolve, Connect, CancellationToken.None).AsTask());

        Assert.False(connected);
    }

    [Fact]
    public async Task A_mixed_answer_connects_only_to_the_allowed_address()
    {
        var connected = new List<IPAddress>();
        Task<IPAddress[]> Resolve(string host, CancellationToken _) =>
            Task.FromResult(new[] { IPAddress.Parse("10.0.0.1"), IPAddress.Parse("2606:4700::1111") });
        Task<Stream> Connect(IPAddress address, int port, CancellationToken _)
        {
            connected.Add(address);
            return Task.FromResult<Stream>(new MemoryStream());
        }

        await using var stream = await MetadataAddressGuard.ConnectAsync(new DnsEndPoint("agent.example", 443), Resolve, Connect, CancellationToken.None);

        Assert.Equal([IPAddress.Parse("2606:4700::1111")], connected);
    }

    [Fact]
    public void The_handler_has_no_proxy_no_redirects_no_decompression_and_no_certificate_callback()
    {
        using var handler = MetadataHttpClient.CreateHandler();

        Assert.False(handler.UseProxy);
        Assert.False(handler.AllowAutoRedirect);
        Assert.Equal(DecompressionMethods.None, handler.AutomaticDecompression);
        Assert.Null(handler.SslOptions.RemoteCertificateValidationCallback);
        Assert.NotNull(handler.ConnectCallback);
    }

    /// <summary>
    /// The real handler, not a fake: a request to a loopback host is refused by the guard before any connection, so a listener on that port
    /// sees nothing. Without the guard the request would connect, and the listener (which never answers) would make it time out instead.
    /// </summary>
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    [InlineData("[::ffff:127.0.0.1]")]
    public async Task The_real_handler_refuses_a_loopback_host(string host)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            using var client = new HttpClient(MetadataHttpClient.CreateHandler()) { Timeout = TimeSpan.FromSeconds(3) };

            var error = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync($"http://{host}:{port}/", TestContext.Current.CancellationToken));

            Assert.True(
                Chain(error).Any(e => e.Message == MetadataAddressGuard.NoAllowedAddress),
                $"The refusal is not the guard's: {error}");
            Assert.False(listener.Pending(), "The handler connected to the loopback listener.");
        }
        finally
        {
            listener.Stop();
        }
    }

    private static IEnumerable<Exception> Chain(Exception error)
    {
        for (Exception? e = error; e is not null; e = e.InnerException)
        {
            yield return e;
        }
    }
}
```

`SocketsHttpHandler` wraps an exception thrown by `ConnectCallback` in its own `HttpRequestException`, so the guard's exception is an inner
exception; `Chain` walks to it. If the request ends in `TaskCanceledException` (a timeout), the
handler connected: that is the bug this test exists for, not a slow machine.

- [ ] **Step 2: Run them and see them fail**

Run: build. Expected: compile errors (`MetadataAddressGuard` does not exist).

- [ ] **Step 3: Write the code**

`src/Auth.Server/Agents/MetadataAddressGuard.cs`:

```csharp
using System.Net;
using System.Net.Sockets;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Client ID Metadata Documents, step 2 (SSRF). Only global unicast addresses are allowed. The connect step resolves once and
/// connects to a checked address itself, so the address checked is the address connected.
/// </summary>
public static class MetadataAddressGuard
{
    private static readonly (uint Network, int Bits)[] RefusedV4 =
    [
        (0x00000000, 8), (0x0A000000, 8), (0x64400000, 10), (0x7F000000, 8), (0xA9FE0000, 16), (0xAC100000, 12), (0xC0000000, 24),
        (0xC0000200, 24), (0xC0586300, 24), (0xC0A80000, 16), (0xC6120000, 15), (0xC6336400, 24), (0xCB007100, 24), (0xE0000000, 4),
        (0xF0000000, 4),
    ];

    // The blocks inside 2000::/3 that are not global unicast. Every other refused IPv6 block (::, ::1, 64:ff9b::/96, 64:ff9b:1::/48,
    // fc00::/7, fe80::/10, fec0::/10, ff00::/8) lies outside 2000::/3, so the GlobalUnicast check refuses it; listing it again here would
    // be a second rule for one block.
    private static readonly (IPAddress Network, int Bits)[] RefusedV6 =
    [
        (IPAddress.Parse("2001::"), 23), (IPAddress.Parse("2001:db8::"), 32), (IPAddress.Parse("2002::"), 16), (IPAddress.Parse("3fff::"), 20),
    ];

    private static readonly IPAddress GlobalUnicast = IPAddress.Parse("2000::");

    public const string NoAllowedAddress = "The metadata document's host has no allowed address.";

    public static bool IsAllowed(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            var value = (uint)(bytes[0] << 24 | bytes[1] << 16 | bytes[2] << 8 | bytes[3]);
            return !RefusedV4.Any(block => (value & Mask(block.Bits)) == block.Network);
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6 || address.ScopeId != 0)
        {
            return false;
        }

        return InPrefix(address, GlobalUnicast, 3) && !RefusedV6.Any(block => InPrefix(address, block.Network, block.Bits));
    }

    public static async ValueTask<Stream> ConnectAsync(
        DnsEndPoint endpoint,
        Func<string, CancellationToken, Task<IPAddress[]>> resolve,
        Func<IPAddress, int, CancellationToken, Task<Stream>> connect,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(resolve);
        ArgumentNullException.ThrowIfNull(connect);

        var allowed = (await resolve(endpoint.Host, cancellationToken)).Where(IsAllowed).ToList();
        if (allowed.Count == 0)
        {
            throw new HttpRequestException(NoAllowedAddress);
        }

        Exception? last = null;
        foreach (var address in allowed)
        {
            try
            {
                return await connect(address, endpoint.Port, cancellationToken);
            }
            catch (SocketException e)
            {
                last = e;
            }
        }

        throw new HttpRequestException("The metadata document's host did not answer.", last);
    }

    /// <summary>The production connect step: a TCP socket to the checked address.</summary>
    public static async Task<Stream> SocketConnectAsync(IPAddress address, int port, CancellationToken cancellationToken)
    {
        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(new IPEndPoint(address, port), cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static uint Mask(int bits) => bits == 0 ? 0 : uint.MaxValue << (32 - bits);

    private static bool InPrefix(IPAddress address, IPAddress network, int bits)
    {
        var a = address.GetAddressBytes();
        var n = network.GetAddressBytes();
        for (var i = 0; i < bits / 8; i++)
        {
            if (a[i] != n[i])
            {
                return false;
            }
        }

        var rest = bits % 8;
        return rest == 0 || (a[bits / 8] & (0xFF << (8 - rest)) & 0xFF) == (n[bits / 8] & (0xFF << (8 - rest)) & 0xFF);
    }
}
```

`src/Auth.Server/Agents/MetadataHttpClient.cs`:

```csharp
using System.Net;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Client ID Metadata Documents: a named HttpClient used for nothing else. No proxy, no redirects, no decompression, the system's
/// certificate rules (no callback), and the address guard as the connect step.
/// </summary>
public static class MetadataHttpClient
{
    public const string Name = "auth-core-client-metadata";

    public static void Add(IServiceCollection services) =>
        services.AddHttpClient(Name, client => client.Timeout = TimeSpan.FromSeconds(5))
            .ConfigurePrimaryHttpMessageHandler(CreateHandler);

    internal static SocketsHttpHandler CreateHandler() => new()
    {
        UseProxy = false,
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.None,
        UseCookies = false,
        MaxResponseHeadersLength = 16,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        ConnectCallback = (context, cancellationToken) => MetadataAddressGuard.ConnectAsync(
            context.DnsEndPoint,
            Dns.GetHostAddressesAsync,
            MetadataAddressGuard.SocketConnectAsync,
            cancellationToken),
    };
}
```

`MaxResponseHeadersLength` is in KiB. `Program.cs`: `MetadataHttpClient.Add(builder.Services);` beside the other HTTP clients.

- [ ] **Step 4: Run them and see them pass**

Run: build; `--filter-class "*MetadataAddressGuardTests"`. Expected: green, more than 0 tests.

Teeth: `The_real_handler_refuses_a_loopback_host` (all three rows) goes red when the `ConnectCallback` line is removed from `CreateHandler`
(the request connects to the listener and times out); `A_refused_block_is_refused("64:ff9b::a00:1")` and `("fc00::1")` go red when the
`InPrefix(address, GlobalUnicast, 3)` check is removed; `A_refused_block_is_refused("::ffff:127.0.0.1")` goes red when the `IsIPv4MappedToIPv6` unwrap is removed;
`A_refused_block_is_refused("192.0.0.1")` goes red when the `192.0.0.0/24` entry is removed;
`The_checked_address_is_the_connected_address` goes red when `ConnectAsync` connects by host name (`connect` gets a second resolution).

- [ ] **Step 5: Hand back** (the orchestrator commits `feat(mcp): an address guard for metadata-document fetches`)

---

### Task 10: Client ID Metadata Documents

Criterion 8, and criterion 10's "no fetch" half. A `client_id` that starts with `https://` is fetched through Task 9's client, checked,
stored and cached. This task works at the resolver level; Task 11 calls the resolver from the authorization endpoint, and Task 15 runs the
100, 101 and 512-character ids end to end.

**Files:**
- Create: `src/Auth.Server/Agents/ClientMetadataUrl.cs`, `ClientMetadataFetcher.cs`, `ClientMetadataResolver.cs`
- Modify: `src/Auth.Server/Agents/AgentClientStore.cs` (add `UpdateFromDocumentAsync`), `src/Auth.Server/Program.cs` (two registrations)
- Create: `tests/Auth.IntegrationTests/Infrastructure/FakeMetadataServer.cs`, `tests/Auth.IntegrationTests/Infrastructure/AgentTestBase.cs`
- Test: `tests/Auth.IntegrationTests/ClientMetadataDocumentTests.cs`, `tests/Auth.IntegrationTests/ClientRegistrationSwitchTests.cs`

**Interfaces:**
- Consumes: `MetadataHttpClient.Name` (Task 9); `AgentClientStore`, `NewAgentClient`, `RedirectUriRule`, `ClientNameRule`, `AgentErrors`
  (Task 7); `McpFeature.Option` (Task 2); `AgentClient` (Task 3).
- Produces:
  - `ClientMetadataUrl.IsMetadataUrl(string clientId)` (starts with `https://`), `ClientMetadataUrl.IsValid(string url)`,
    `ClientMetadataUrl.MaxLength = 512`.
  - `ClientMetadataFetcher` (singleton): `Task<FetchedDocument?> FetchAsync(string url, CancellationToken)`; `record FetchedDocument(JsonElement
    Body, TimeSpan Lifetime)`; consts `MaxBytes = 5 * 1024`, `MaxConcurrent = 8`.
  - `ClientMetadataResolver` (scoped): `Task<string?> ResolveAsync(string clientId, string? prefix, CancellationToken)`: `null` when the
    client exists and its copy is fresh, else `AgentErrors.InvalidClient` or `AgentErrors.TemporarilyUnavailable`. Task 11 calls it.
  - `AgentClientStore.UpdateFromDocumentAsync(AgentClient row, ClientDocument document, DateTimeOffset fetchedAt, DateTimeOffset expiresAt,
    CancellationToken)`;
    `record ClientDocument(string Name, string? ClientUri, IReadOnlyList<string> RedirectUris)`.
  - Tests: `FakeMetadataServer` (a fake `HttpMessageHandler`); `AgentTestBase(PostgresFixture, KeyMaterialFixture, bool selfRegistration =
    true, bool dynamicRegistration = true) : AuditTestBase`, which turns the feature on in its constructor and routes the metadata client to
    `Metadata` (the fake), so no test ever reaches the network. Members: `Metadata`, `ResolveAsync(string url, string? prefix = "203.0.113.7")`,
    `SeedClientsAsync(string? prefix, int count)`, `ClientRowAsync(string clientId)`. Tasks 11 to 18 derive from it.

- [ ] **Step 1: Write the test helpers**

`tests/Auth.IntegrationTests/Infrastructure/FakeMetadataServer.cs`:

```csharp
using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>
/// Stands in for the internet behind the metadata client (plan 0023, Task 10). Each URL answers what the test set; an unknown URL is 404.
/// It counts every request and can hold answers until the test releases them.
/// </summary>
public sealed class FakeMetadataServer : HttpMessageHandler
{
    private readonly ConcurrentDictionary<string, Func<CancellationToken, Task<HttpResponseMessage>>> _answers = new(StringComparer.Ordinal);
    private int _calls;
    private int _entered;

    public int Calls => Volatile.Read(ref _calls);

    /// <summary>Requests that have reached an answer, held ones included.</summary>
    public int Entered => Volatile.Read(ref _entered);

    public static string Url(string path = "client.json") => "https://agent.example/" + path;

    /// <summary>A URL of exactly <paramref name="length"/> characters on agent.example.</summary>
    public static string UrlOfLength(int length)
    {
        const string start = "https://agent.example/";
        return start + new string('a', length - start.Length);
    }

    public static Dictionary<string, object?> DocumentOf(string url, string name = "Test agent", string[]? redirects = null) => new()
    {
        ["client_id"] = url,
        ["client_name"] = name,
        ["redirect_uris"] = redirects ?? [AgentFlows.LoopbackRedirect],
        ["token_endpoint_auth_method"] = "none",
    };

    public void Serve(string url, object? document = null, string? cacheControl = null) =>
        Answer(url, () =>
        {
            var response = Json(JsonSerializer.Serialize(document ?? DocumentOf(url)));
            if (cacheControl is not null)
            {
                response.Headers.TryAddWithoutValidation("Cache-Control", cacheControl);
            }

            return response;
        });

    public void Answer(string url, Func<HttpResponseMessage> answer) => _answers[url] = _ => Task.FromResult(answer());

    /// <summary>Answers <paramref name="url"/> only after <paramref name="gate"/> completes, or never, until the request is cancelled.</summary>
    public void Hold(string url, Task gate, Func<HttpResponseMessage> answer) =>
        _answers[url] = async cancellationToken =>
        {
            await gate.WaitAsync(cancellationToken);
            return answer();
        };

    public static HttpResponseMessage Json(string body, string mediaType = "application/json") =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, mediaType) };

    /// <summary>Waits until <paramref name="count"/> requests have entered, for at most 10 seconds.</summary>
    public async Task WaitForEnteredAsync(int count)
    {
        for (var i = 0; i < 1000 && Entered < count; i++)
        {
            await Task.Delay(10);
        }

        Assert.True(Entered >= count, $"Only {Entered} of {count} fetches started.");
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        if (!_answers.TryGetValue(request.RequestUri!.OriginalString, out var answer))
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        Interlocked.Increment(ref _entered);
        return await answer(cancellationToken);
    }

    /// <summary>The client factory disposes its handlers when it rotates them; this one lives as long as the test.</summary>
    protected override void Dispose(bool disposing)
    {
    }
}
```

`tests/Auth.IntegrationTests/Infrastructure/AgentTestBase.cs` (first part; Tasks 11 to 17 add members):

```csharp
using Auth.Infrastructure.Persistence;
using Auth.Server.Agents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>
/// The base of spec 0023's flow tests (plan 0023): the feature on, one resource, the consent URL, and the metadata client answered by
/// <see cref="Metadata"/>. A test may still configure the host (WithRemoteAddressHeader, WithSetting) before its first request.
/// </summary>
public abstract class AgentTestBase : AuditTestBase
{
    protected AgentTestBase(PostgresFixture postgres, KeyMaterialFixture keys, bool selfRegistration = true, bool dynamicRegistration = true)
        : base(postgres, keys)
    {
        Factory.WithMcp(selfRegistration, dynamicRegistration)
            .WithServices(services => services.AddHttpClient(MetadataHttpClient.Name).ConfigurePrimaryHttpMessageHandler(() => Metadata));
    }

    protected FakeMetadataServer Metadata { get; } = new();

    /// <summary>Resolves a metadata-document client as the authorization endpoint would, from the address prefix given.</summary>
    protected async Task<string?> ResolveAsync(string url, string? prefix = "203.0.113.7")
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ClientMetadataResolver>()
            .ResolveAsync(url, prefix, TestContext.Current.CancellationToken);
    }

    /// <summary>Creates <paramref name="count"/> dynamic clients registered from <paramref name="prefix"/>, as the register endpoint would.</summary>
    protected async Task SeedClientsAsync(string? prefix, int count)
    {
        for (var i = 0; i < count; i++)
        {
            await using var scope = Factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<AgentClientStore>().CreateAsync(
                new NewAgentClient(RegistrationEndpoint.NewClientId(), AgentClient.Dynamic, "Seeded " + i, null, [AgentFlows.LoopbackRedirect],
                    prefix, null),
                TestContext.Current.CancellationToken);
        }
    }

    protected Task<AgentClient?> ClientRowAsync(string clientId) =>
        InDbAsync(db => db.AgentClients.AsNoTracking().SingleOrDefaultAsync(c => c.ClientId == clientId, TestContext.Current.CancellationToken));
}
```

`RegistrationEndpoint.NewClientId` is `internal`; the test project already sees `Auth.Server` internals (`InternalsVisibleTo`, used by
`RefreshSessionGuardTests`). If it does not, stop and report.

- [ ] **Step 2: Write the failing tests**

`tests/Auth.IntegrationTests/ClientMetadataDocumentTests.cs`:

```csharp
using System.Net;
using System.Text;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 8: metadata-document clients through a fake handler. No test reaches the network.</summary>
public sealed class ClientMetadataDocumentTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    private static readonly string Doc = FakeMetadataServer.Url();

    [Fact]
    public async Task A_matching_document_creates_the_client()
    {
        Metadata.Serve(Doc);

        Assert.Null(await ResolveAsync(Doc));

        var row = await ClientRowAsync(Doc);
        Assert.NotNull(row);
        Assert.Equal(AgentClient.MetadataDocument, row.Method);
        Assert.Equal("Test agent", row.Name);
        Assert.Equal("203.0.113.7", row.RegisteredFrom);
        Assert.Equal(Clock.GetUtcNow().AddHours(1), row.MetadataExpiresAt!.Value, TimeSpan.FromSeconds(1));
        await using var scope = Factory.Services.CreateAsyncScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var application = await applications.FindByClientIdAsync(Doc, TestContext.Current.CancellationToken);
        Assert.NotNull(application);
        Assert.Equal([AgentFlows.LoopbackRedirect], await applications.GetRedirectUrisAsync(application, TestContext.Current.CancellationToken));
    }

    public static TheoryData<string> BadAnswers =>
    [
        "client_id_one_character_off", "redirect", "body_over_5_kib", "text_media_type", "server_error", "gzip", "json_array",
        "bidi_name", "javascript_redirect", "secret_auth_method", "password_grant", "http_client_uri", "six_redirects",
    ];

    [Theory]
    [MemberData(nameof(BadAnswers))]
    public async Task Each_bad_answer_is_invalid_client_and_creates_nothing(string answer)
    {
        Metadata.Answer(Doc, () => BadAnswer(answer));

        Assert.Equal(AgentErrors.InvalidClient, await ResolveAsync(Doc));

        Assert.Null(await ClientRowAsync(Doc));
        Assert.Equal(0, await InDbAsync(db => db.Set<OpenIddict.EntityFrameworkCore.Models.OpenIddictEntityFrameworkCoreApplication>()
            .CountAsync(a => a.ClientId == Doc, TestContext.Current.CancellationToken)));
    }

    private static HttpResponseMessage BadAnswer(string answer)
    {
        var document = FakeMetadataServer.DocumentOf(Doc);
        switch (answer)
        {
            case "client_id_one_character_off":
                document["client_id"] = Doc[..^1] + "x";
                break;
            case "redirect":
                var moved = new HttpResponseMessage(HttpStatusCode.Found);
                moved.Headers.Location = new Uri(FakeMetadataServer.Url("other.json"));
                return moved;
            case "body_over_5_kib":
                document["padding"] = new string('a', 5 * 1024);
                break;
            case "text_media_type":
                return FakeMetadataServer.Json(System.Text.Json.JsonSerializer.Serialize(document), "text/plain");
            case "server_error":
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            case "gzip":
                var zipped = FakeMetadataServer.Json(System.Text.Json.JsonSerializer.Serialize(document));
                zipped.Content.Headers.ContentEncoding.Add("gzip");
                return zipped;
            case "json_array":
                return FakeMetadataServer.Json("[]");
            case "bidi_name":
                document["client_name"] = "Agent" + (char)0x202E;
                break;
            case "javascript_redirect":
                document["redirect_uris"] = new[] { "javascript:alert(1)" };
                break;
            case "secret_auth_method":
                document["token_endpoint_auth_method"] = "client_secret_basic";
                break;
            case "password_grant":
                document["grant_types"] = new[] { "authorization_code", "password" };
                break;
            case "http_client_uri":
                document["client_uri"] = "http://agent.example";
                break;
            case "six_redirects":
                document["redirect_uris"] = Enumerable.Range(1, 6).Select(i => $"http://127.0.0.1/cb{i}").ToArray();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(answer), answer, null);
        }

        return FakeMetadataServer.Json(System.Text.Json.JsonSerializer.Serialize(document));
    }

    [Fact]
    public async Task A_fetch_that_takes_longer_than_five_seconds_is_invalid_client()
    {
        Metadata.Hold(Doc, Task.Delay(Timeout.Infinite, TestContext.Current.CancellationToken), () => FakeMetadataServer.Json("{}"));

        var resolving = ResolveAsync(Doc);
        await Metadata.WaitForEnteredAsync(1);
        Clock.Advance(TimeSpan.FromSeconds(6));

        Assert.Equal(AgentErrors.InvalidClient, await resolving.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Null(await ClientRowAsync(Doc));
    }

    [Fact]
    public async Task A_failed_url_is_not_fetched_again_within_five_minutes()
    {
        Metadata.Answer(Doc, () => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        Assert.Equal(AgentErrors.InvalidClient, await ResolveAsync(Doc));
        Metadata.Serve(Doc);
        Clock.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));
        Assert.Equal(AgentErrors.InvalidClient, await ResolveAsync(Doc));
        Assert.Equal(1, Metadata.Calls);

        Clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Null(await ResolveAsync(Doc));
        Assert.Equal(2, Metadata.Calls);
    }

    public static TheoryData<string?, int> Lifetimes => new()
    {
        { null, 60 },
        { "max-age=60", 5 },
        { "max-age=7200", 120 },
        { "public, max-age=172800", 24 * 60 },
    };

    [Theory]
    [MemberData(nameof(Lifetimes))]
    public async Task The_cache_follows_max_age_within_its_bounds(string? cacheControl, int minutes)
    {
        Metadata.Serve(Doc, cacheControl: cacheControl);

        Assert.Null(await ResolveAsync(Doc));

        var row = await ClientRowAsync(Doc);
        Assert.Equal(Clock.GetUtcNow().AddMinutes(minutes), row!.MetadataExpiresAt!.Value, TimeSpan.FromSeconds(1));
        Assert.Null(await ResolveAsync(Doc));
        Assert.Equal(1, Metadata.Calls);
    }

    [Fact]
    public async Task An_expired_copy_whose_fetch_fails_is_refused_not_used()
    {
        Metadata.Serve(Doc);
        Assert.Null(await ResolveAsync(Doc));
        Metadata.Answer(Doc, () => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        Clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));

        Assert.Equal(AgentErrors.InvalidClient, await ResolveAsync(Doc));
        Assert.Equal(2, Metadata.Calls);
    }

    [Fact]
    public async Task An_expired_copy_is_fetched_again_and_its_redirects_replaced()
    {
        Metadata.Serve(Doc);
        Assert.Null(await ResolveAsync(Doc));
        Metadata.Serve(Doc, FakeMetadataServer.DocumentOf(Doc, "Renamed agent", ["http://127.0.0.1/other"]));

        Clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));

        Assert.Null(await ResolveAsync(Doc));
        var row = await ClientRowAsync(Doc);
        Assert.Equal("Renamed agent", row!.Name);
        await using var scope = Factory.Services.CreateAsyncScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var application = await applications.FindByClientIdAsync(Doc, TestContext.Current.CancellationToken);
        Assert.Equal(["http://127.0.0.1/other"], await applications.GetRedirectUrisAsync(application!, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Two_parallel_requests_for_one_url_cause_one_fetch_and_one_client()
    {
        var gate = new TaskCompletionSource();
        Metadata.Hold(Doc, gate.Task, () => FakeMetadataServer.Json(System.Text.Json.JsonSerializer.Serialize(FakeMetadataServer.DocumentOf(Doc))));

        var first = ResolveAsync(Doc);
        var second = ResolveAsync(Doc);
        await Metadata.WaitForEnteredAsync(1);
        gate.SetResult();

        Assert.Null(await first);
        Assert.Null(await second);
        Assert.Equal(1, Metadata.Calls);
        Assert.Equal(1, await InDbAsync(db => db.AgentClients.CountAsync(c => c.ClientId == Doc, TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_ninth_parallel_fetch_waits_for_a_free_slot()
    {
        var gate = new TaskCompletionSource();
        var urls = Enumerable.Range(1, 9).Select(i => FakeMetadataServer.Url($"c{i}.json")).ToArray();
        foreach (var url in urls)
        {
            Metadata.Hold(url, gate.Task, () => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }

        var fetcher = Factory.Services.GetRequiredService<ClientMetadataFetcher>();
        var fetches = urls.Select(u => fetcher.FetchAsync(u, TestContext.Current.CancellationToken)).ToArray();
        await Metadata.WaitForEnteredAsync(8);
        await Task.Delay(300, TestContext.Current.CancellationToken);

        Assert.Equal(8, Metadata.Entered);
        gate.SetResult();
        await Task.WhenAll(fetches);
        Assert.Equal(9, Metadata.Entered);
    }

    public static TheoryData<string> BadUrls =>
    [
        "https://agent.example/client.json?x=1",
        "https://agent.example/./client.json",
        "https://agent.example/a/../client.json",
        "https://agent.example/a/%2e%2e/client.json",
        "https://agent.example/a/%2E/client.json",
        "https://agent.example:8443/client.json",
        "https://user@agent.example/client.json",
        "https://203.0.113.10/client.json",
        "https://[2606:4700::1111]/client.json",
        "https://agent.example",
        "https://agent.example/",
        "https://agent.example/client.json#x",
        "http://agent.example/client.json",
        "https://agenté.example/client.json",
        "https://agent.example/client json",
    ];

    [Theory]
    [MemberData(nameof(BadUrls))]
    public async Task Url_rules_refuse_each_bad_form(string url)
    {
        Assert.False(ClientMetadataUrl.IsValid(url));
        Assert.Equal(AgentErrors.InvalidClient, await ResolveAsync(url));
        Assert.Equal(0, Metadata.Calls);
    }

    [Fact]
    public async Task A_url_of_513_characters_is_refused_without_a_fetch()
    {
        var url = FakeMetadataServer.UrlOfLength(513);
        Metadata.Serve(url);

        Assert.Equal(AgentErrors.InvalidClient, await ResolveAsync(url));
        Assert.Equal(0, Metadata.Calls);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(101)]
    [InlineData(512)]
    public async Task Client_ids_of_100_101_and_512_characters_are_stored(int length)
    {
        var url = FakeMetadataServer.UrlOfLength(length);
        Metadata.Serve(url);

        Assert.Null(await ResolveAsync(url));

        await using var scope = Factory.Services.CreateAsyncScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        Assert.NotNull(await applications.FindByClientIdAsync(url, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Port_443_written_out_is_accepted()
    {
        Assert.True(ClientMetadataUrl.IsValid("https://agent.example:443/client.json"));
        Assert.False(ClientMetadataUrl.IsMetadataUrl("k3f9x0q2m7c8v1b6n4z5w8e2"));
    }

    [Fact]
    public async Task A_blocked_host_is_refused_without_a_fetch()
    {
        Metadata.Serve(Doc);
        await InDbAsync(async db =>
        {
            db.AgentClientHostBlocks.Add(new AgentClientHostBlock { Host = "agent.example", BlockedAt = Clock.GetUtcNow() });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            return 0;
        });

        Assert.Equal(AgentErrors.InvalidClient, await ResolveAsync(Doc));
        Assert.Equal(0, Metadata.Calls);
    }

    [Fact]
    public async Task A_document_with_a_redirect_on_a_blocked_host_is_refused()
    {
        Metadata.Serve(Doc, FakeMetadataServer.DocumentOf(Doc, redirects: ["https://blocked.example/cb"]));
        await InDbAsync(async db =>
        {
            db.AgentClientHostBlocks.Add(new AgentClientHostBlock { Host = "blocked.example", BlockedAt = Clock.GetUtcNow() });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            return 0;
        });

        Assert.Equal(AgentErrors.InvalidClient, await ResolveAsync(Doc));
        Assert.Null(await ClientRowAsync(Doc));
    }

    [Fact]
    public async Task A_full_prefix_refuses_a_new_document_client_without_a_fetch()
    {
        await SeedClientsAsync("203.0.113.7", AgentClientStore.PerPrefixCap);
        Metadata.Serve(Doc);

        Assert.Equal(AgentErrors.TemporarilyUnavailable, await ResolveAsync(Doc, "203.0.113.7"));
        Assert.Equal(0, Metadata.Calls);
        Assert.Null(await ResolveAsync(Doc, "198.51.100.9"));
    }
}
```

`Port_443_written_out_is_accepted` has no `await`; make it a plain `void` test if the analyzer flags CS1998 (it will under
`-warnaserror`). Check the OpenIddict application entity type name with `grep -rn "OpenIddictEntityFrameworkCoreApplication"
src/Auth.Infrastructure` (the context may use a derived type); use the name the context registers.

`tests/Auth.IntegrationTests/ClientRegistrationSwitchTests.cs` (first part; Tasks 11 and 18 add to it):

```csharp
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 10: with self_registration false nobody registers and no metadata document is fetched.</summary>
public sealed class ClientRegistrationSwitchTests(PostgresFixture postgres, KeyMaterialFixture keys)
    : AgentTestBase(postgres, keys, selfRegistration: false, dynamicRegistration: false)
{
    [Fact]
    public async Task Registration_answers_as_an_unmapped_path()
    {
        using var unmapped = await Client.PostAsync("/auth/no-such-path", new StringContent("{}"), TestContext.Current.CancellationToken);
        var (response, _) = await AgentFlows.RegisterAsync(Client);

        Assert.Equal(await McpHost.FingerprintAsync(unmapped), await McpHost.FingerprintAsync(response));
    }

    [Fact]
    public async Task An_unknown_https_client_id_is_invalid_client_without_a_fetch()
    {
        Metadata.Serve(FakeMetadataServer.Url());

        Assert.Equal(AgentErrors.InvalidClient, await ResolveAsync(FakeMetadataServer.Url()));
        Assert.Equal(0, Metadata.Calls);
    }
}
```

- [ ] **Step 3: Run them and see them fail**

Run: build. Expected: the build fails on the missing `ClientMetadataResolver`, `ClientMetadataFetcher` and `ClientMetadataUrl`. That is
the red state of this task.

- [ ] **Step 4: Write the code**

`src/Auth.Server/Agents/ClientMetadataUrl.cs`:

```csharp
namespace Auth.Server.Agents;

/// <summary>Spec 0023 → Client ID Metadata Documents, the URL rules (Decision 28: port 443 and no query).</summary>
public static class ClientMetadataUrl
{
    public const int MaxLength = 512;
    private const string Scheme = "https://";

    public static bool IsMetadataUrl(string clientId) => clientId.StartsWith(Scheme, StringComparison.Ordinal);

    public static bool IsValid(string url)
    {
        ArgumentNullException.ThrowIfNull(url);

        // Printable ASCII only: no space, no control character, no host or path that a browser would show differently.
        if (url.Length > MaxLength || !IsMetadataUrl(url) || url.Any(c => c is < '!' or > '~')
            || url.Contains('?', StringComparison.Ordinal) || url.Contains('#', StringComparison.Ordinal)
            || url.Contains('\\', StringComparison.Ordinal))
        {
            return false;
        }

        var pathStart = url.IndexOf('/', Scheme.Length);
        if (pathStart < 0 || url.Length - pathStart == 1)
        {
            return false;   // an empty path, or the path "/"
        }

        var authority = url[Scheme.Length..pathStart];
        if (authority.Contains('@', StringComparison.Ordinal) || !Uri.TryCreate(url, UriKind.Absolute, out var parsed)
            || parsed.HostNameType != UriHostNameType.Dns || parsed.Port != 443)
        {
            return false;
        }

        // The raw segments, so neither "." nor ".." nor their percent-encoded forms pass. Uri has already removed raw dot segments from
        // parsed.AbsolutePath, which is why the text itself is read.
        return url[(pathStart + 1)..].Split('/').All(segment => Uri.UnescapeDataString(segment) is not ("." or ".."));
    }
}
```

`src/Auth.Server/Agents/ClientMetadataFetcher.cs`:

```csharp
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Auth.Server.Agents;

public sealed record FetchedDocument(JsonElement Body, TimeSpan Lifetime);

/// <summary>
/// Spec 0023 → Client ID Metadata Documents, steps 1 and 5: one GET through the guarded client, 5 seconds, 5 KiB, 200 and application/json,
/// no content encoding; at most 8 at once in the process and one per URL; a failure remembered 5 minutes per URL. A singleton.
/// </summary>
public sealed partial class ClientMetadataFetcher(IHttpClientFactory clients, TimeProvider clock, ILogger<ClientMetadataFetcher> logger)
{
    public const int MaxBytes = 5 * 1024;
    public const int MaxConcurrent = 8;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan FailureMemory = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan DefaultLifetime = TimeSpan.FromHours(1);
    private static readonly TimeSpan MinLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MaxLifetime = TimeSpan.FromHours(24);

    private readonly SemaphoreSlim _slots = new(MaxConcurrent);
    private readonly ConcurrentDictionary<string, Lazy<Task<FetchedDocument?>>> _inFlight = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _failedUntil = new(StringComparer.Ordinal);

    /// <summary>The document, or <see langword="null"/> for any failure. The fetch is shared and is not cancelled by one waiter leaving.</summary>
    public async Task<FetchedDocument?> FetchAsync(string url, CancellationToken cancellationToken)
    {
        if (_failedUntil.TryGetValue(url, out var until) && clock.GetUtcNow() < until)
        {
            return null;
        }

        var shared = _inFlight.GetOrAdd(url, u => new Lazy<Task<FetchedDocument?>>(() => FetchOnceAsync(u)));
        return await shared.Value.WaitAsync(cancellationToken);
    }

    private async Task<FetchedDocument?> FetchOnceAsync(string url)
    {
        try
        {
            var fetched = await FetchGuardedAsync(url);
            if (fetched is null)
            {
                _failedUntil[url] = clock.GetUtcNow() + FailureMemory;
            }
            else
            {
                _failedUntil.TryRemove(url, out _);
            }

            return fetched;
        }
        finally
        {
            _inFlight.TryRemove(url, out _);
        }
    }

    private async Task<FetchedDocument?> FetchGuardedAsync(string url)
    {
        await _slots.WaitAsync();
        try
        {
            // The clock's own timer: the 5 seconds are the host's TimeProvider, so a test moves them with the fake clock.
            using var timeout = new CancellationTokenSource(Timeout, clock);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var response = await clients.CreateClient(MetadataHttpClient.Name)
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);

            var content = response.Content.Headers;
            if (response.StatusCode != HttpStatusCode.OK
                || content.ContentEncoding.Any(e => !string.Equals(e, "identity", StringComparison.OrdinalIgnoreCase))
                || !string.Equals(content.ContentType?.MediaType, "application/json", StringComparison.OrdinalIgnoreCase)
                || content.ContentLength is > MaxBytes)
            {
                LogRefused(logger, (int)response.StatusCode);
                return null;
            }

            var body = await ReadAtMostAsync(await response.Content.ReadAsStreamAsync(timeout.Token), timeout.Token);
            if (body is null)
            {
                LogRefused(logger, (int)response.StatusCode);
                return null;
            }

            using var document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 8 });
            return document.RootElement.ValueKind == JsonValueKind.Object
                ? new FetchedDocument(document.RootElement.Clone(), LifetimeOf(response.Headers.CacheControl))
                : null;
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or JsonException)
        {
            LogFailed(logger, exception.GetType().Name);
            return null;
        }
        finally
        {
            _slots.Release();
        }
    }

    private static async Task<byte[]?> ReadAtMostAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxBytes)
            {
                return null;
            }
        }

        return buffer.ToArray();
    }

    internal static TimeSpan LifetimeOf(CacheControlHeaderValue? cacheControl) =>
        cacheControl?.MaxAge is { } maxAge
            ? TimeSpan.FromTicks(Math.Clamp(maxAge.Ticks, MinLifetime.Ticks, MaxLifetime.Ticks))
            : DefaultLifetime;

    // The URL is not logged: it was named by an anonymous caller.
    [LoggerMessage(Level = LogLevel.Information, Message = "A client metadata document was refused (HTTP {Status}).")]
    private static partial void LogRefused(ILogger logger, int status);

    [LoggerMessage(Level = LogLevel.Information, Message = "A client metadata document could not be fetched ({Reason}).")]
    private static partial void LogFailed(ILogger logger, string reason);
}
```

Probe (To verify: the address guard, the fetch): `new CancellationTokenSource(TimeSpan, TimeProvider)` exists in .NET 8 and later; if the
build cannot find it, stop and report (do not fall back to the system clock, the timeout test needs the host's clock). A redirect answer
(`302`) is not followed because `AllowAutoRedirect = false` (Task 9) and is refused here by the status check; the fake handler in the test
returns the `302` itself, which shows the status check, and Task 9's `MetadataHttpClient` probe shows the handler setting.

`src/Auth.Server/Agents/ClientMetadataResolver.cs`:

```csharp
using System.Text.Json;
using Auth.Infrastructure.Persistence;
using Auth.Server.Email;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;

namespace Auth.Server.Agents;

public sealed record ClientDocument(string Name, string? ClientUri, IReadOnlyList<string> RedirectUris);

/// <summary>
/// Spec 0023 → Client ID Metadata Documents, steps 3 to 5: resolves a metadata-document client id before OpenIddict looks it up. A fresh
/// stored copy is used as it is; an expired or missing one is fetched; a fetch that fails refuses the request (Decision 27).
/// </summary>
public sealed class ClientMetadataResolver(
    AuthDbContext db, AgentClientStore store, ClientMetadataFetcher fetcher, McpFeature feature, TimeProvider clock)
{
    private static readonly string[] AllowedGrantTypes = ["authorization_code", "refresh_token"];

    /// <summary><see langword="null"/> when the client may be used now; otherwise the error code of the authorization endpoint.</summary>
    public async Task<string?> ResolveAsync(string clientId, string? prefix, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(clientId);

        if (!ClientMetadataUrl.IsValid(clientId))
        {
            return AgentErrors.InvalidClient;
        }

        var now = StorableTime.Now(clock);
        var row = await store.FindByClientIdAsync(clientId, cancellationToken);
        if (row?.MetadataExpiresAt > now)
        {
            return null;
        }

        if (!feature.Option.SelfRegistration || await store.IsHostBlockedAsync(new Uri(clientId).IdnHost, cancellationToken))
        {
            return AgentErrors.InvalidClient;
        }

        if (row is null && await store.CapRefusalAsync(prefix, cancellationToken))
        {
            return AgentErrors.TemporarilyUnavailable;
        }

        if (await fetcher.FetchAsync(clientId, cancellationToken) is not { } fetched
            || Check(fetched.Body, clientId) is not { } document
            || await store.AnyHostBlockedAsync(document.ClientUri is null ? document.RedirectUris : [.. document.RedirectUris, document.ClientUri],
                cancellationToken))
        {
            return AgentErrors.InvalidClient;
        }

        var expiresAt = now + fetched.Lifetime;
        try
        {
            if (row is null)
            {
                await store.CreateAsync(
                    new NewAgentClient(clientId, AgentClient.MetadataDocument, document.Name, document.ClientUri, document.RedirectUris, prefix,
                        expiresAt),
                    cancellationToken);
            }
            else
            {
                await store.UpdateFromDocumentAsync(row, document, now, expiresAt, cancellationToken);
            }
        }
        catch (Exception exception) when (exception is DbUpdateException or OpenIddictExceptions.ValidationException
                                              or OpenIddictExceptions.ConcurrencyException)
        {
            // Another request stored the same document a moment ago (one fetch, two writers). Its copy is the one to use.
            db.ChangeTracker.Clear();
            return (await store.FindByClientIdAsync(clientId, cancellationToken))?.MetadataExpiresAt > now ? null : AgentErrors.InvalidClient;
        }

        return null;
    }

    /// <summary>Step 3, the document checks. Members other than these are ignored, logo_uri among them.</summary>
    internal static ClientDocument? Check(JsonElement body, string url)
    {
        if (!Text(body, "client_id", out var id) || !string.Equals(id, url, StringComparison.Ordinal)
            || !Text(body, "client_name", out var rawName) || ClientNameRule.Normalize(rawName) is not { } name)
        {
            return null;
        }

        var type = Text(body, "application_type", out var t) ? t : "native";
        if (type is not ("native" or "web")
            || !body.TryGetProperty("redirect_uris", out var redirects) || redirects.ValueKind != JsonValueKind.Array
            || redirects.GetArrayLength() is 0 or > RedirectUriRule.MaxCount
            || redirects.EnumerateArray().Any(r => r.ValueKind != JsonValueKind.String || !RedirectUriRule.IsAllowed(r.GetString()!, type == "web")))
        {
            return null;
        }

        if ((body.TryGetProperty("token_endpoint_auth_method", out var method) && !(method.ValueKind == JsonValueKind.String && method.GetString() == "none"))
            || !SubsetOf(body, "grant_types", AllowedGrantTypes) || !SubsetOf(body, "response_types", ["code"]))
        {
            return null;
        }

        string? clientUri = null;
        if (body.TryGetProperty("client_uri", out _))
        {
            if (!Text(body, "client_uri", out var u) || u.Length > RedirectUriRule.MaxLength
                || !Uri.TryCreate(u, UriKind.Absolute, out var parsed) || parsed.Scheme != Uri.UriSchemeHttps || parsed.UserInfo.Length > 0)
            {
                return null;
            }

            clientUri = u;
        }

        return new ClientDocument(name, clientUri, redirects.EnumerateArray().Select(r => r.GetString()!).ToList());
    }

    private static bool Text(JsonElement body, string name, out string value)
    {
        value = body.TryGetProperty(name, out var member) && member.ValueKind == JsonValueKind.String ? member.GetString()! : null!;
        return value is not null;
    }

    private static bool SubsetOf(JsonElement body, string name, string[] allowed) =>
        !body.TryGetProperty(name, out var values)
        || (values.ValueKind == JsonValueKind.Array
            && values.EnumerateArray().All(v => v.ValueKind == JsonValueKind.String && allowed.Contains(v.GetString(), StringComparer.Ordinal)));
}
```

`AgentClientStore.UpdateFromDocumentAsync` (add to the class of Task 7):

```csharp
    /// <summary>
    /// A metadata document fetched again: the application's name and redirect URIs, and the row, in one transaction. RegisteredAt becomes
    /// the fetch time: spec 0023 → Storage counts the pruner's hour from the last fetch too (Task 17).
    /// </summary>
    public async Task UpdateFromDocumentAsync(
        AgentClient row, ClientDocument document, DateTimeOffset fetchedAt, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(document);

        await using var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        var application = await applications.FindByIdAsync(row.ApplicationId, cancellationToken)
            ?? throw new InvalidOperationException("An agent client has no OpenIddict application.");
        var descriptor = new OpenIddictApplicationDescriptor();
        await applications.PopulateAsync(descriptor, application, cancellationToken);
        descriptor.DisplayName = document.Name;
        descriptor.RedirectUris.Clear();
        foreach (var redirect in document.RedirectUris)
        {
            descriptor.RedirectUris.Add(new Uri(redirect, UriKind.Absolute));
        }

        await applications.UpdateAsync(application, descriptor, cancellationToken);
        var tracked = await db.AgentClients.SingleAsync(c => c.ApplicationId == row.ApplicationId, cancellationToken);
        tracked.Name = document.Name;
        tracked.ClientUri = document.ClientUri;
        tracked.MetadataExpiresAt = expiresAt;
        tracked.RegisteredAt = fetchedAt;
        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }
```

If `AgentClient`'s setters are `init`, make `Name`, `ClientUri`, `MetadataExpiresAt`, `LastUsedAt`, `BlockedAt` and `RegisteredFrom`
settable (`set`): later tasks change them.

`Program.cs`, beside `MetadataHttpClient.Add(builder.Services)`:

```csharp
builder.Services.AddSingleton<ClientMetadataFetcher>();
builder.Services.AddScoped<ClientMetadataResolver>();
```

- [ ] **Step 5: Run them and see them pass**

Run: build; `--filter-class "*ClientMetadataDocumentTests"`, then `"*ClientRegistrationSwitchTests"`, then `"*ClientRegistrationTests"` and
`"*AgentClientCapTests"` (Task 7, unchanged; `CreateAsync` now runs in a transaction). Expected: all green.

Teeth (make each change, see the named test fail, restore):
- `Url_rules_refuse_each_bad_form("https://agent.example/a/%2e%2e/client.json")` goes red when the check reads `parsed.AbsolutePath`
  instead of the raw text.
- `Each_bad_answer_is_invalid_client_and_creates_nothing("gzip")` goes red when the `ContentEncoding` check is removed.
- `Each_bad_answer_is_invalid_client_and_creates_nothing("body_over_5_kib")` goes red when `ReadAtMostAsync` reads the whole body.
- `An_expired_copy_whose_fetch_fails_is_refused_not_used` goes red when `ResolveAsync` returns `null` for a row that exists after a
  failed fetch.
- `Two_parallel_requests_for_one_url_cause_one_fetch_and_one_client` goes red when `FetchAsync` calls `FetchOnceAsync` directly.
- `A_ninth_parallel_fetch_waits_for_a_free_slot` goes red with `new SemaphoreSlim(9)`.
- `An_unknown_https_client_id_is_invalid_client_without_a_fetch` goes red when the `SelfRegistration` check is removed.

- [ ] **Step 6: Hand back** (the orchestrator commits `feat(mcp): client ID metadata documents, fetched through the guarded client`)

---

### Task 11: Authorization checks and the pre-consent error redirect (security)

Criteria 12 and 7 (matching), and criterion 10 at the authorization endpoint. Negative tests first: every failure before a person decides
ends at the consent URL with only `?error=<code>`, never at the client's redirect URI. The endpoint itself (first arrival) is Task 12; until
then a valid request gets OpenIddict's passthrough to an unmapped route, which the tests of this task never reach.

**Files:**
- Create: `src/Auth.Server/Agents/AuthorizeParameters.cs`, `AgentAuthorizeMethodGuard.cs`, `AgentClientResolver.cs`,
  `AgentRedirectUriValidator.cs`, `AgentAuthorizationRequestValidator.cs`, `AgentAuthorizationErrorRedirect.cs`
- Modify: `src/Auth.Server/Tokens/OpenIddictSetup.cs` (five handlers, one removed), `tests/Auth.IntegrationTests/Infrastructure/AgentFlows.cs`
  (PKCE, query, browser), `tests/Auth.IntegrationTests/Infrastructure/AgentTestBase.cs` (authorize helpers),
  `tests/Auth.IntegrationTests/ClientRegistrationSwitchTests.cs` (one test)
- Test: `tests/Auth.IntegrationTests/AuthorizeErrorRedirectTests.cs`, `tests/Auth.IntegrationTests/AuthorizeEndpointTests.cs` (first part),
  `tests/Auth.IntegrationTests/RedirectUriMatchingTests.cs` (Task 7's class, three tests added)

**Interfaces:**
- Consumes: `ClientMetadataResolver`, `ClientMetadataUrl` (Task 10); `AgentClientStore`, `RedirectUriRule`, `AgentErrors` (Task 7);
  `AgentScopes` (Task 5); `ResourceUris.Match` (Task 2); `McpFeature` (Task 2).
- Produces:
  - `AuthorizeParameters`: `Names` (the eight OAuth names, in the order `redirect_to` writes them: `response_type`, `client_id`,
    `redirect_uri`, `code_challenge`, `code_challenge_method`, `state`, `resource`, `scope`), `Approval = "approval"`, `MaxQueryBytes = 8192`,
    `MaxClientId = 512`, `MaxState = 512`, `MaxScope = 512`, `ChallengeLength = 43`;
    `static IReadOnlyList<string>? RequestedPermissions(string? scope, IReadOnlyList<string> productPermissions)` (`null` = `invalid_scope`;
    OpenID names and `offline_access` dropped; empty after the drop = every product permission);
    `static bool HasDuplicate(IQueryCollection query)`.
  - `AgentAuthorizationErrorRedirect.DecisionProperty = "auth:agent_decision"`; `AgentAuthorizationErrorRedirect.MarkDecision(HttpContext)`
    (Task 14 calls it before signing in or forbidding).
  - `AgentAuthorizeMethodGuard`, `AgentClientResolver`, `AgentRedirectUriValidator`, `AgentAuthorizationRequestValidator`,
    `AgentAuthorizationErrorRedirect`, each with `Descriptor`.
  - Tests: `AgentFlows.NewVerifier()`, `AgentFlows.ChallengeOf(string verifier)`, `record AuthorizeQuery` with `ToString()`,
    `AgentFlows.NoRedirectClient(AuthAppFactory)`, `AgentFlows.ConsentErrorOf(HttpResponseMessage)`, `class AgentBrowser`;
    `AgentTestBase.Agent` (the no-redirect client), `Browser`, `RegisterAsync(string redirect = LoopbackRedirect, string applicationType =
    "native")` (returns the client id), `Query(string clientId)` (a valid `AuthorizeQuery`), `AuthorizeAsync(AuthorizeQuery, AgentBrowser? browser
    = null)`.

- [ ] **Step 1: Probe OpenIddict (To verify: errors at the authorization endpoint; the redirect URI check)**

Before any code, write this probe as the first test of `AuthorizeErrorRedirectTests` (it stays, and pins the handler order):

```csharp
    [Fact]
    public void The_handlers_sit_where_the_plan_puts_them()
    {
        var handlers = Factory.Services.GetRequiredService<IOptions<OpenIddictServerOptions>>().Value.Handlers;
        int Order<T>() => handlers.Single(h => h.ServiceDescriptor.ServiceType == typeof(T)).Order;

        Assert.DoesNotContain(handlers, h => h.ServiceDescriptor.ServiceType == typeof(OpenIddictServerHandlers.Authentication.ValidateClientRedirectUri));
        Assert.True(Order<AgentAuthorizeMethodGuard>() > OpenIddict.Server.AspNetCore.OpenIddictServerAspNetCoreHandlers
            .ExtractGetOrPostRequest<OpenIddictServerEvents.ExtractAuthorizationRequestContext>.Descriptor.Order);
        Assert.True(Order<AgentClientResolver>() < OpenIddictServerHandlers.Authentication.ValidateClientIdParameter.Descriptor.Order);
        Assert.True(Order<AgentClientResolver>() < OpenIddictServerHandlers.Authentication.ValidateAuthentication.Descriptor.Order);
        Assert.Equal(OpenIddictServerHandlers.Authentication.ValidateClientRedirectUri.Descriptor.Order, Order<AgentRedirectUriValidator>());
        Assert.True(handlers.Where(h => h.ContextType == typeof(OpenIddictServerEvents.ValidateAuthorizationRequestContext)
                && h.Type == OpenIddictServerHandlerType.BuiltIn)
            .All(h => h.Order < Order<AgentAuthorizationRequestValidator>()));
        Assert.True(handlers.Where(h => h.ContextType == typeof(OpenIddictServerEvents.ApplyAuthorizationResponseContext)
                && h.Type == OpenIddictServerHandlerType.BuiltIn)
            .All(h => h.Order > Order<AgentAuthorizationErrorRedirect>()));
    }
```

Then run the error cases of Step 2 once against a build where only `AgentAuthorizationErrorRedirect` is registered, and read the `error`
each one produces. The plan expects OpenIddict to raise `invalid_request` for a missing `code_challenge` and for `plain`, and
`unsupported_response_type` for `response_type=token`. If OpenIddict raises another code for one of them, write that code in the test (the
spec: "Where OpenIddict raises the error itself, its code stands") and name the case in the hand-back. If any case reaches the client's
redirect URI or renders OpenIddict's error page while the diversion is registered, stop and report: the spec's mechanism does not hold.
Check with `ValidateAuthentication` in mind: in 7.7.1 the authorization request runs the client checks inside an authentication step; if
the handler that looks the client up has another name, put the resolver before it and name it in the hand-back.

- [ ] **Step 2: Write the failing tests**

`tests/Auth.IntegrationTests/Infrastructure/AgentFlows.cs`, add:

```csharp
    /// <summary>A PKCE verifier: 32 random bytes, base64url, 43 characters (RFC 7636 §4.1).</summary>
    public static string NewVerifier() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static string ChallengeOf(string verifier) => Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    /// <summary>A client that does not follow redirects and keeps no cookies: the test reads every Location and Set-Cookie itself.</summary>
    public static HttpClient NoRedirectClient(AuthAppFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false, AllowAutoRedirect = false });

    /// <summary>Asserts a 302 to the consent URL whose query is only ?error=, and returns the code.</summary>
    public static string ConsentErrorOf(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        var location = response.Headers.Location!.OriginalString;
        Assert.StartsWith(AuthAppFactory.McpConsentUrl + "?error=", location, StringComparison.Ordinal);
        Assert.DoesNotContain("127.0.0.1", location, StringComparison.Ordinal);
        var query = QueryHelpers.ParseQuery(new Uri(location).Query);
        Assert.Equal(["error"], query.Keys);
        return query["error"].ToString();
    }

    /// <summary>Path and query of a URL on the test host (the issuer's host is not the test server's).</summary>
    public static string PathAndQuery(string url) => new Uri(url).PathAndQuery;
```

and, in the same file:

```csharp
/// <summary>The query of an authorization request. Null members are left out; Extra is appended as given (duplicates included).</summary>
public sealed record AuthorizeQuery(
    string ClientId,
    string RedirectUri,
    string? CodeChallenge,
    string? ResponseType = "code",
    string? CodeChallengeMethod = "S256",
    string? Resource = AuthAppFactory.McpResource,
    string? Scope = null,
    string? State = "state-1",
    string? Verifier = null,
    IReadOnlyList<KeyValuePair<string, string>>? Extra = null)
{
    public override string ToString()
    {
        var pairs = new List<KeyValuePair<string, string?>>
        {
            new("response_type", ResponseType), new("client_id", ClientId), new("redirect_uri", RedirectUri),
            new("code_challenge", CodeChallenge), new("code_challenge_method", CodeChallengeMethod), new("state", State),
            new("resource", Resource), new("scope", Scope),
        };
        pairs.AddRange((Extra ?? []).Select(p => new KeyValuePair<string, string?>(p.Key, p.Value)));
        return "?" + string.Join("&", pairs.Where(p => p.Value is not null)
            .Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value!)));
    }
}

/// <summary>A browser's cookie jar for the auth_ar_* and auth_rt cookies (plan 0023). Paths are honoured; expired cookies are dropped.</summary>
public sealed class AgentBrowser
{
    private readonly Dictionary<string, (string Value, string Path)> _cookies = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, string> Cookies => _cookies.ToDictionary(c => c.Key, c => c.Value.Value);

    public IEnumerable<string> BindingCookies => _cookies.Keys.Where(k => k.StartsWith("auth_ar_", StringComparison.Ordinal));

    public void Set(string name, string value, string path = "/auth") => _cookies[name] = (value, path);

    public void Remove(string name) => _cookies.Remove(name);

    public void Apply(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var values))
        {
            return;
        }

        foreach (var cookie in SetCookieHeaderValue.ParseList(values.ToList()))
        {
            var gone = cookie.Value.Length == 0 || cookie.Expires < DateTimeOffset.UtcNow || cookie.MaxAge <= TimeSpan.Zero;
            if (gone)
            {
                _cookies.Remove(cookie.Name.ToString());
            }
            else
            {
                _cookies[cookie.Name.ToString()] = (cookie.Value.ToString(), cookie.Path.HasValue ? cookie.Path.ToString() : "/");
            }
        }
    }

    public void AddTo(HttpRequestMessage request)
    {
        var path = request.RequestUri!.IsAbsoluteUri ? request.RequestUri.AbsolutePath : request.RequestUri.OriginalString.Split('?')[0];
        var sent = _cookies.Where(c => path.StartsWith(c.Value.Path, StringComparison.Ordinal)).Select(c => c.Key + "=" + c.Value.Value).ToList();
        if (sent.Count > 0)
        {
            request.Headers.Add("Cookie", string.Join("; ", sent));
        }
    }
}
```

(Usings to add: `System.Buffers.Text`, `System.Net`, `System.Security.Cryptography`, `Microsoft.AspNetCore.Mvc.Testing`,
`Microsoft.AspNetCore.WebUtilities`, `Microsoft.Net.Http.Headers`.) The `Expires` check reads the wall clock on purpose: the server
writes deletions with a date in 1970, and live cookies with dates the fake clock sets near today.

`AgentTestBase`, add:

```csharp
    private HttpClient? _agent;

    /// <summary>The browser's and the agent's client: never follows a redirect.</summary>
    protected HttpClient Agent => _agent ??= AgentFlows.NoRedirectClient(Factory);

    protected AgentBrowser Browser { get; } = new();

    protected async Task<string> RegisterAsync(string redirect = AgentFlows.LoopbackRedirect, string applicationType = "native")
    {
        var (response, body) = await AgentFlows.RegisterAsync(Client, AgentFlows.RegistrationBody(redirects: [redirect], applicationType: applicationType));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return body.GetProperty("client_id").GetString()!;
    }

    /// <summary>A valid request for <paramref name="clientId"/> from port 33418 of the loopback redirect, with a fresh verifier.</summary>
    protected static AuthorizeQuery Query(string clientId, string redirect = "http://127.0.0.1:33418/callback")
    {
        var verifier = AgentFlows.NewVerifier();
        return new AuthorizeQuery(clientId, redirect, AgentFlows.ChallengeOf(verifier), Verifier: verifier);
    }

    protected async Task<HttpResponseMessage> AuthorizeAsync(AuthorizeQuery query, AgentBrowser? browser = null) =>
        await AuthorizeRawAsync(McpPaths.Authorize + query, browser);

    protected async Task<HttpResponseMessage> AuthorizeRawAsync(string pathAndQuery, AgentBrowser? browser = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, pathAndQuery);
        (browser ?? Browser).AddTo(request);
        var response = await Agent.SendAsync(request, TestContext.Current.CancellationToken);
        (browser ?? Browser).Apply(response);
        return response;
    }

    public override async ValueTask DisposeAsync()
    {
        _agent?.Dispose();
        await base.DisposeAsync();
    }
```

If `AuditTestBase` seals `DisposeAsync` or the chain does not make it virtual, use the override point it has (Task 2 made
`SessionTestBase.DisposeAsync` virtual) and say so.

`tests/Auth.IntegrationTests/AuthorizeErrorRedirectTests.cs`:

```csharp
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenIddict.Server;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0023, criterion 12 and Decision 7: before a person decides, every error goes to the consent URL, never to the client. One test per
/// class OpenIddict raises itself, one per class this spec raises.
/// </summary>
public sealed class AuthorizeErrorRedirectTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    // The probe of Step 1 goes here: The_handlers_sit_where_the_plan_puts_them.

    [Fact]
    public async Task A_missing_challenge_raised_by_openiddict_goes_to_the_consent_url()
    {
        var client = await RegisterAsync();

        using var response = await AuthorizeAsync(Query(client) with { CodeChallenge = null, CodeChallengeMethod = null });

        Assert.Equal("invalid_request", AgentFlows.ConsentErrorOf(response));
    }

    [Fact]
    public async Task Response_type_token_raised_by_openiddict_goes_to_the_consent_url()
    {
        var client = await RegisterAsync();

        using var response = await AuthorizeAsync(Query(client) with { ResponseType = "token" });

        Assert.Equal("unsupported_response_type", AgentFlows.ConsentErrorOf(response));
    }

    [Fact]
    public async Task A_bad_scope_raised_by_this_spec_goes_to_the_consent_url()
    {
        var client = await RegisterAsync();

        using var response = await AuthorizeAsync(Query(client) with { Scope = "members:manage" });

        Assert.Equal("invalid_scope", AgentFlows.ConsentErrorOf(response));
    }

    [Fact]
    public async Task A_bad_resource_raised_by_this_spec_goes_to_the_consent_url()
    {
        var client = await RegisterAsync();

        using var response = await AuthorizeAsync(Query(client) with { Resource = "https://elsewhere.example/mcp" });

        Assert.Equal("invalid_target", AgentFlows.ConsentErrorOf(response));
    }

    [Fact]
    public async Task No_error_answer_sets_a_binding_cookie_or_writes_a_request()
    {
        var client = await RegisterAsync();

        using var response = await AuthorizeAsync(Query(client) with { Scope = "unknown" });

        Assert.Equal("invalid_scope", AgentFlows.ConsentErrorOf(response));
        Assert.Empty(Browser.BindingCookies);
        Assert.Equal(0, await InDbAsync(db => db.PendingAgentRequests.CountAsync(TestContext.Current.CancellationToken)));
    }
}
```

(Usings to add: `Microsoft.EntityFrameworkCore`.)

`tests/Auth.IntegrationTests/AuthorizeEndpointTests.cs` (first part; Tasks 12 and 15 add to it):

```csharp
using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criteria 12 and 13: the checks before any decision, and the first arrival.</summary>
public sealed class AuthorizeEndpointTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    public static TheoryData<string, string> Failures => new()
    {
        { "unknown_client", "invalid_client" },
        { "blocked_client", "invalid_client" },
        { "unregistered_redirect", "invalid_redirect_uri" },
        { "near_match_redirect", "invalid_redirect_uri" },
        { "https_redirect_with_port", "invalid_redirect_uri" },
        { "missing_redirect", "invalid_request" },
        { "response_type_token", "unsupported_response_type" },
        { "missing_challenge", "invalid_request" },
        { "plain", "invalid_request" },
        { "challenge_of_42", "invalid_request" },
        { "challenge_of_44", "invalid_request" },
        { "missing_resource", "invalid_target" },
        { "unknown_resource", "invalid_target" },
        { "resource_with_slash", "invalid_target" },
        { "two_resources", "invalid_target" },
        { "scope_members_manage", "invalid_scope" },
        { "scope_star", "invalid_scope" },
        { "scope_unknown", "invalid_scope" },
        { "prompt_none", "login_required" },
        { "request_parameter", "invalid_request" },
        { "request_uri_parameter", "invalid_request" },
        { "duplicated_state", "invalid_request" },
        { "duplicated_client_id", "invalid_request" },
        { "state_of_513", "invalid_request" },
        { "scope_of_513", "invalid_request" },
        { "query_over_8192", "invalid_request" },
        { "client_id_of_513", "invalid_request" },
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task Each_failure_before_a_decision_goes_to_the_consent_url(string failure, string error)
    {
        var client = await RegisterAsync();
        var https = await RegisterAsync("https://agent.example/cb", "web");
        var query = Query(client);
        var extra = new List<KeyValuePair<string, string>>();
        switch (failure)
        {
            case "unknown_client": query = query with { ClientId = "aaaaaaaaaaaaaaaaaaaaaaaa" }; break;
            case "blocked_client": await BlockAsync(client); break;
            case "unregistered_redirect": query = query with { RedirectUri = "http://127.0.0.1:33418/other" }; break;
            case "near_match_redirect": query = query with { RedirectUri = "http://127.0.0.1:33418/callback/" }; break;
            case "https_redirect_with_port": query = Query(https, "https://agent.example:8443/cb"); break;
            case "missing_redirect": query = query with { RedirectUri = null! }; break;
            case "response_type_token": query = query with { ResponseType = "token" }; break;
            case "missing_challenge": query = query with { CodeChallenge = null, CodeChallengeMethod = null }; break;
            case "plain": query = query with { CodeChallengeMethod = "plain" }; break;
            case "challenge_of_42": query = query with { CodeChallenge = query.CodeChallenge![..42] }; break;
            case "challenge_of_44": query = query with { CodeChallenge = query.CodeChallenge + "A" }; break;
            case "missing_resource": query = query with { Resource = null }; break;
            case "unknown_resource": query = query with { Resource = "http://localhost:8080/other" }; break;
            case "resource_with_slash": query = query with { Resource = AuthAppFactory.McpResource + "/" }; break;
            case "two_resources": extra.Add(new("resource", AuthAppFactory.McpResource)); break;
            case "scope_members_manage": query = query with { Scope = "members:manage" }; break;
            case "scope_star": query = query with { Scope = "*" }; break;
            case "scope_unknown": query = query with { Scope = "reports:read unknown" }; break;
            case "prompt_none": extra.Add(new("prompt", "none")); break;
            case "request_parameter": extra.Add(new("request", "eyJhbGciOiJub25lIn0.e30.")); break;
            case "request_uri_parameter": extra.Add(new("request_uri", "urn:example:1")); break;
            case "duplicated_state": extra.Add(new("state", "other")); break;
            case "duplicated_client_id": extra.Add(new("client_id", client)); break;
            case "state_of_513": query = query with { State = new string('s', 513) }; break;
            case "scope_of_513": query = query with { Scope = "reports:read" + new string(' ', 501) }; break;
            case "query_over_8192": extra.Add(new("x", new string('x', 8200))); break;
            case "client_id_of_513": query = query with { ClientId = new string('c', 513) }; break;
            default: throw new ArgumentOutOfRangeException(nameof(failure), failure, null);
        }

        using var response = await AuthorizeAsync(query with { Extra = extra });

        Assert.Equal(error, AgentFlows.ConsentErrorOf(response));
        Assert.Empty(Browser.BindingCookies);
    }

    [Fact]
    public async Task An_unknown_metadata_document_client_resolves_before_openiddict_looks_it_up()
    {
        var url = FakeMetadataServer.Url();
        Metadata.Serve(url);

        using var response = await AuthorizeAsync(Query(url));

        Assert.Equal(1, Metadata.Calls);
        Assert.NotNull(await ClientRowAsync(url));
        Assert.False(
            (response.Headers.Location?.OriginalString ?? "").StartsWith(AuthAppFactory.McpConsentUrl + "?error=", StringComparison.Ordinal),
            $"The request was diverted: {response.Headers.Location}");
    }

    [Fact]
    public async Task A_post_to_authorize_is_invalid_request_and_never_fetches()
    {
        // Review 1, P2-2: the spec's endpoint is GET only. A POST with a metadata URL in the query and the real parameters in the form is
        // refused before any check reads either source, so no document is fetched and no client row is written.
        var url = FakeMetadataServer.Url();
        Metadata.Serve(url);
        var client = await RegisterAsync();
        var form = QueryHelpers.ParseQuery(Query(client).ToString())
            .Select(p => KeyValuePair.Create(p.Key, p.Value.ToString()));
        using var request = new HttpRequestMessage(HttpMethod.Post, McpPaths.Authorize + "?client_id=" + Uri.EscapeDataString(url))
        {
            Content = new FormUrlEncodedContent(form),
        };

        using var response = await Agent.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal("invalid_request", AgentFlows.ConsentErrorOf(response));
        Assert.Equal(0, Metadata.Calls);
        Assert.Null(await ClientRowAsync(url));
        Assert.Equal(0, await InDbAsync(db => db.PendingAgentRequests.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_full_cap_is_temporarily_unavailable_for_a_new_document_client()
    {
        Factory.WithRemoteAddressHeader();
        await SeedClientsAsync("203.0.113.7", AgentClientStore.PerPrefixCap);
        var url = FakeMetadataServer.Url();
        Metadata.Serve(url);
        using var request = new HttpRequestMessage(HttpMethod.Get, McpPaths.Authorize + Query(url));
        request.Headers.Add(AuthAppFactory.RemoteAddressHeader, "203.0.113.7");

        using var response = await Agent.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal("temporarily_unavailable", AgentFlows.ConsentErrorOf(response));
        Assert.Equal(0, Metadata.Calls);
    }

    private Task BlockAsync(string clientId) => InDbAsync(async db =>
    {
        var row = await db.AgentClients.SingleAsync(c => c.ClientId == clientId, TestContext.Current.CancellationToken);
        row.BlockedAt = Clock.GetUtcNow();
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return 0;
    });
}
```

`An_unknown_metadata_document_client_resolves_before_openiddict_looks_it_up` is written so that it does not depend on Task 12: it asserts
the one fetch, the row, and that the answer is not a consent-URL error, each in its own assertion. Task 12 rewrites its assertion to the `302` to
`?request=<handle>`; write it plainly then. (Usings to add: `Microsoft.AspNetCore.WebUtilities`, `Microsoft.EntityFrameworkCore`.) `RedirectUri = null!` leaves the parameter
out because `ToString` skips nulls; the analyzer may ask for a nullable `RedirectUri` instead: make it `string?` in the record if so.

`RedirectUriMatchingTests` (Task 7's unit class), add the three criterion 7 cases at the endpoint, in a new integration class
`AuthorizeRedirectMatchingTests` in the same file (the unit class stays unit):

```csharp
public sealed class AuthorizeRedirectMatchingTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    // Review 1, P1-1 and P2-5: every refused row names invalid_redirect_uri, so a refusal for another reason goes red; the hostile rows
    // prove the endpoint refuses before Matches (TryParse first) and never sends the browser to the requested value.
    [Theory]
    [InlineData("http://127.0.0.1:33418/callback", null)]
    [InlineData("http://127.0.0.1:50123/callback", null)]
    [InlineData("http://localhost:33418/callback", "invalid_redirect_uri")]
    [InlineData("http://[::1]:33418/callback", "invalid_redirect_uri")]
    [InlineData("http://127.0.0.1:33418/callback?x=1", "invalid_redirect_uri")]
    [InlineData("http://127.0.0.1@evil.example/callback", "invalid_redirect_uri")]
    [InlineData("http://127.0.0.1.evil.example/callback", "invalid_redirect_uri")]
    [InlineData("http://127.0.0.1:80%40evil.example/callback", "invalid_redirect_uri")]
    [InlineData("HTTP://127.0.0.1/callback", "invalid_redirect_uri")]
    [InlineData("http://127.0.0.1:33418/callback/..", "invalid_redirect_uri")]
    public async Task A_loopback_redirect_matches_on_any_port_and_nothing_else(string requested, string? error)
    {
        var client = await RegisterAsync("http://127.0.0.1/callback");

        using var response = await AuthorizeAsync(Query(client, requested));

        if (error is null)
        {
            // Task 11 ends a valid request at the hand-off; Task 12 makes it the 302 to ?request=. Here: no error diversion.
            Assert.False((response.Headers.Location?.OriginalString ?? "").StartsWith(AuthAppFactory.McpConsentUrl + "?error=", StringComparison.Ordinal));
        }
        else
        {
            Assert.Equal(error, AgentFlows.ConsentErrorOf(response));
        }
    }

    [Fact]
    public async Task An_https_redirect_matches_exactly_only()
    {
        var client = await RegisterAsync("https://agent.example/cb", "web");

        using var exact = await AuthorizeAsync(Query(client, "https://agent.example/cb"));
        using var withPort = await AuthorizeAsync(Query(client, "https://agent.example:443/cb"));

        using var withSlash = await AuthorizeAsync(Query(client, "https://agent.example/cb/"));
        using var upperHost = await AuthorizeAsync(Query(client, "https://Agent.example/cb"));

        Assert.False((exact.Headers.Location?.OriginalString ?? "").Contains("?error=", StringComparison.Ordinal));
        Assert.Equal("invalid_redirect_uri", AgentFlows.ConsentErrorOf(withPort));
        Assert.Equal("invalid_redirect_uri", AgentFlows.ConsentErrorOf(withSlash));
        Assert.Equal("invalid_redirect_uri", AgentFlows.ConsentErrorOf(upperHost));
    }
}
```

`ClientRegistrationSwitchTests`, add:

```csharp
    [Fact]
    public async Task An_unknown_https_client_id_at_authorize_is_invalid_client_without_a_fetch()
    {
        var url = FakeMetadataServer.Url();
        Metadata.Serve(url);

        using var response = await AuthorizeAsync(Query(url));

        Assert.Equal("invalid_client", AgentFlows.ConsentErrorOf(response));
        Assert.Equal(0, Metadata.Calls);
    }
```

- [ ] **Step 3: Run them and see them fail**

Run: build; `--filter-class "*AuthorizeErrorRedirectTests"`, `"*AuthorizeEndpointTests"`, `"*AuthorizeRedirectMatchingTests"`.
Expected: red. Without the handlers OpenIddict answers some cases with a redirect to the client's URI (`127.0.0.1:33418` in `Location`,
which `ConsentErrorOf` refuses) and the rest with its error page; the probe fails on the missing handler types.

- [ ] **Step 4: Write the code**

`src/Auth.Server/Agents/AuthorizeParameters.cs`:

```csharp
namespace Auth.Server.Agents;

/// <summary>Spec 0023 → Authorization endpoint: the parameters, their sizes, and the scope rule (Decision 15).</summary>
public static class AuthorizeParameters
{
    public const string Approval = "approval";
    public const int MaxQueryBytes = 8192;
    public const int MaxClientId = 512;
    public const int MaxState = 512;
    public const int MaxScope = 512;
    public const int ChallengeLength = 43;

    /// <summary>The OAuth parameters a request is stored with and sent back with, in this order.</summary>
    public static IReadOnlyList<string> Names { get; } =
        ["response_type", "client_id", "redirect_uri", "code_challenge", "code_challenge_method", "state", "resource", "scope"];

    public static bool HasDuplicate(IQueryCollection query) => query.Any(p => p.Value.Count > 1);

    /// <summary>
    /// The permissions a scope asks for: <see langword="null"/> for <c>invalid_scope</c> (a built-in, <c>*</c> or an unknown name). OpenID
    /// Connect names and <c>offline_access</c> are dropped; an absent scope, or one empty after the drop, asks for every product permission.
    /// </summary>
    public static IReadOnlyList<string>? RequestedPermissions(string? scope, IReadOnlyList<string> productPermissions)
    {
        ArgumentNullException.ThrowIfNull(productPermissions);

        var names = (scope ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(n => !AgentScopes.Dropped.Contains(n) && n != AgentScopes.OfflineAccess)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (names.Any(n => !productPermissions.Contains(n, StringComparer.Ordinal)))
        {
            return null;
        }

        return names.Count == 0 ? productPermissions : productPermissions.Where(names.Contains).ToList();
    }
}
```

`src/Auth.Server/Agents/AgentAuthorizeMethodGuard.cs`:

```csharp
using Microsoft.AspNetCore;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Authorization endpoint: <c>GET /auth/oauth/authorize</c> only. OpenIddict also reads a form POST; this handler refuses every
/// other method right after extraction, so every later check reads the query, the one source OpenIddict read for a GET (review 1, P2-2).
/// </summary>
public sealed class AgentAuthorizeMethodGuard : IOpenIddictServerHandler<OpenIddictServerEvents.ExtractAuthorizationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ExtractAuthorizationRequestContext>()
            .AddFilter<OpenIddictServerAspNetCoreHandlerFilters.RequireHttpRequest>()
            .UseSingletonHandler<AgentAuthorizeMethodGuard>()
            .SetOrder(OpenIddictServerAspNetCoreHandlers.ExtractGetOrPostRequest<OpenIddictServerEvents.ExtractAuthorizationRequestContext>.Descriptor.Order + 1_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(OpenIddictServerEvents.ExtractAuthorizationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!HttpMethods.IsGet(context.Transaction.GetHttpRequest()!.Method))
        {
            context.Reject(AgentErrors.InvalidRequest, "The authorization endpoint accepts GET only.");
        }

        return ValueTask.CompletedTask;
    }
}
```

After this guard, the handlers below read `http.Request.Query`. That is the source OpenIddict extracted for a GET, and it keeps the
repeated values (`client_id`, `state`, `resource` given twice) that the spec's checks count; OpenIddict's parsed request does not keep the
count in a form the checks can read. If the POST test answers anything but `302 <consent URL>?error=invalid_request` (for example
OpenIddict's own page, because a rejection at the extract step does not reach `ApplyAuthorizationResponseContext`), stop and report.

`src/Auth.Server/Agents/AgentClientResolver.cs`:

```csharp
using Auth.Server.Network;
using Microsoft.AspNetCore;
using OpenIddict.Server;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → How errors reach the consent URL: before OpenIddict reads the client, checks the sizes and resolves a metadata-document
/// client, so the client exists when OpenIddict looks it up. Also refuses a blocked client or host.
/// </summary>
public sealed class AgentClientResolver(ClientMetadataResolver resolver, AgentClientStore store)
    : IOpenIddictServerHandler<OpenIddictServerEvents.ValidateAuthorizationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ValidateAuthorizationRequestContext>()
            .UseScopedHandler<AgentClientResolver>()
            .SetOrder(Math.Min(
                OpenIddictServerHandlers.Authentication.ValidateClientIdParameter.Descriptor.Order,
                OpenIddictServerHandlers.Authentication.ValidateAuthentication.Descriptor.Order) - 1_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public async ValueTask HandleAsync(OpenIddictServerEvents.ValidateAuthorizationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var http = context.Transaction.GetHttpRequest()!.HttpContext;
        var query = http.Request.Query;
        if (http.Request.QueryString.Value?.Length > AuthorizeParameters.MaxQueryBytes
            || query["client_id"].Count > 1
            || query["client_id"].ToString().Length > AuthorizeParameters.MaxClientId
            || query["state"].ToString().Length > AuthorizeParameters.MaxState
            || query["scope"].ToString().Length > AuthorizeParameters.MaxScope
            || query["redirect_uri"].ToString().Length > RedirectUriRule.MaxLength)
        {
            context.Reject(AgentErrors.InvalidRequest, "The request is too large.");
            return;
        }

        var clientId = query["client_id"].ToString();
        if (clientId.Length == 0)
        {
            return;   // OpenIddict's own check answers a missing client_id
        }

        if (ClientMetadataUrl.IsMetadataUrl(clientId)
            && await resolver.ResolveAsync(clientId, ClientAddress.PartitionOf(http), http.RequestAborted) is { } error)
        {
            context.Reject(error, "The client cannot be used.");
            return;
        }

        if (await store.FindByClientIdAsync(clientId, http.RequestAborted) is { } client
            && (client.BlockedAt is not null || await store.AnyHostBlockedAsync(BlockableHosts(client.ClientId), http.RequestAborted)))
        {
            context.Reject(AgentErrors.InvalidClient, "The client cannot be used.");
        }
    }

    /// <summary>The metadata URL's host; redirect hosts are checked by <see cref="AgentRedirectUriValidator"/>, which reads them.</summary>
    private static IEnumerable<string> BlockableHosts(string clientId) =>
        ClientMetadataUrl.IsMetadataUrl(clientId) ? [clientId] : [];
}
```

`ClientAddress.PartitionOf(HttpContext)` (`src/Auth.Server/Network/ClientAddress.cs:27`) is Task 7's input of the register endpoint too.

`src/Auth.Server/Agents/AgentRedirectUriValidator.cs`:

```csharp
using Microsoft.AspNetCore;
using OpenIddict.Abstractions;
using OpenIddict.Server;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Matching a redirect URI: replaces OpenIddict's ValidateClientRedirectUri at its order. An agent's client is matched by
/// <see cref="RedirectUriRule.Matches"/> (loopback port ignored) and its hosts against the blocks; any other application keeps OpenIddict's
/// exact check. redirect_uri is required here even with one registered URI.
/// </summary>
public sealed class AgentRedirectUriValidator(IOpenIddictApplicationManager applications, AgentClientStore store)
    : IOpenIddictServerHandler<OpenIddictServerEvents.ValidateAuthorizationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ValidateAuthorizationRequestContext>()
            .AddFilter<OpenIddictServerHandlerFilters.RequireDegradedModeDisabled>()
            .UseScopedHandler<AgentRedirectUriValidator>()
            .SetOrder(OpenIddictServerHandlers.Authentication.ValidateClientRedirectUri.Descriptor.Order)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public async ValueTask HandleAsync(OpenIddictServerEvents.ValidateAuthorizationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var cancellation = context.CancellationToken;
        if (string.IsNullOrEmpty(context.RedirectUri))
        {
            context.Reject(AgentErrors.InvalidRequest, "The redirect_uri parameter is required.");
            return;
        }

        var application = await applications.FindByClientIdAsync(context.ClientId!, cancellation);
        if (application is null)
        {
            context.Reject(AgentErrors.InvalidClient, "The client is unknown.");
            return;
        }

        if (await store.FindByClientIdAsync(context.ClientId!, cancellation) is null)
        {
            if (!await applications.ValidateRedirectUriAsync(application, context.RedirectUri, cancellation))
            {
                context.Reject(AgentErrors.InvalidRequest, "The redirect_uri is not valid for this client.");
            }

            return;
        }

        // Review 1, P1-1: a requested value that fails the structural checks is refused before any comparison.
        if (!RedirectUriRule.TryParse(context.RedirectUri, out _))
        {
            context.Reject(AgentErrors.InvalidRedirectUri, "The redirect_uri is not valid.");
            return;
        }

        var registered = await applications.GetRedirectUrisAsync(application, cancellation);
        if (!RedirectUriRule.Matches(context.RedirectUri, registered)
            || await store.AnyHostBlockedAsync([context.RedirectUri], cancellation))
        {
            context.Reject(AgentErrors.InvalidRedirectUri, "The redirect_uri is not registered for this client.");
        }
    }
}
```

`RequireDegradedModeDisabled` is the filter the built-in handler carries; copy whatever filters
`OpenIddictServerHandlers.Authentication.ValidateClientRedirectUri.Descriptor.FilterTypes` lists (read them in the probe) and no others.
`context.CancellationToken` exists on 7.7.1's base context; if it does not, use the HTTP request's `RequestAborted`.

`src/Auth.Server/Agents/AgentAuthorizationRequestValidator.cs`:

```csharp
using Auth.Server.Tenancy;
using Microsoft.AspNetCore;
using OpenIddict.Server;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Authorization endpoint, step 1, the checks this spec adds after OpenIddict's own: the 43-character challenge, resource,
/// scope, prompt, request, request_uri and duplicates. Each failure is a Reject, which the error redirect sends to the consent URL.
/// </summary>
public sealed class AgentAuthorizationRequestValidator(McpFeature feature, ManifestHolder manifest)
    : IOpenIddictServerHandler<OpenIddictServerEvents.ValidateAuthorizationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ValidateAuthorizationRequestContext>()
            .UseSingletonHandler<AgentAuthorizationRequestValidator>()
            .SetOrder(int.MaxValue - 100_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(OpenIddictServerEvents.ValidateAuthorizationRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var query = context.Transaction.GetHttpRequest()!.Query;
        if (query["resource"].Count > 1)
        {
            // Spec: "resource: exactly one". A repeated resource is a target error, checked before the general duplicate rule.
            context.Reject(AgentErrors.InvalidTarget, "Exactly one resource is allowed.");
        }
        else if (AuthorizeParameters.HasDuplicate(query))
        {
            context.Reject(AgentErrors.InvalidRequest, "A parameter is given twice.");
        }
        else if (query.ContainsKey("request") || query.ContainsKey("request_uri"))
        {
            context.Reject(AgentErrors.InvalidRequest, "Request objects are not supported.");
        }
        else if (string.Equals(query["prompt"], "none", StringComparison.Ordinal))
        {
            context.Reject(AgentErrors.LoginRequired, "Every authorization asks the person.");
        }
        else if (query["code_challenge"].ToString().Length != AuthorizeParameters.ChallengeLength
                 || !query["code_challenge"].ToString().All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            context.Reject(AgentErrors.InvalidRequest, "The code_challenge must be 43 base64url characters.");
        }
        else if (ResourceUris.Match(query["resource"].ToString(), feature.Settings.Resources) is null)
        {
            context.Reject(AgentErrors.InvalidTarget, "The resource is not one this server issues tokens for.");
        }
        else if (AuthorizeParameters.RequestedPermissions(query["scope"], AgentScopes.ProductPermissions(manifest.Current)) is null)
        {
            context.Reject(AgentErrors.InvalidScope, "The scope names a permission agents cannot ask for.");
        }

        return ValueTask.CompletedTask;
    }
}
```

`query["resource"].ToString()` of an absent parameter is `""`, which `ResourceUris.Match` refuses (Task 2). `ManifestHolder.Current`
(`src/Auth.Server/Tenancy/ManifestHolder.cs:20`) is the stored manifest.

`src/Auth.Server/Agents/AgentAuthorizationErrorRedirect.cs`:

```csharp
using Microsoft.AspNetCore;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → How errors reach the consent URL (Decision 7). Before every built-in handler of the authorization response: an error, with
/// no person's decision in the transaction, becomes <c>302 &lt;consent URL&gt;?error=&lt;code&gt;</c>, and the request ends here. So neither
/// OpenIddict's redirect to the client nor its error page runs. EnableErrorPassthrough is not used.
/// </summary>
public sealed class AgentAuthorizationErrorRedirect(McpFeature feature) : IOpenIddictServerHandler<OpenIddictServerEvents.ApplyAuthorizationResponseContext>
{
    public const string DecisionProperty = "auth:agent_decision";

    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ApplyAuthorizationResponseContext>()
            .AddFilter<OpenIddictServerAspNetCoreHandlerFilters.RequireHttpRequest>()
            .UseSingletonHandler<AgentAuthorizationErrorRedirect>()
            .SetOrder(int.MinValue + 1_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    /// <summary>Called by the endpoint just before it signs in or forbids after a person's decision: only then may OpenIddict redirect.</summary>
    public static void MarkDecision(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);

        var transaction = http.Features.Get<OpenIddictServerAspNetCoreFeature>()?.Transaction
            ?? throw new InvalidOperationException("The authorization request has no OpenIddict transaction.");
        transaction.Properties[DecisionProperty] = true;
    }

    public ValueTask HandleAsync(OpenIddictServerEvents.ApplyAuthorizationResponseContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (string.IsNullOrEmpty(context.Error) || context.Transaction.Properties.ContainsKey(DecisionProperty))
        {
            return ValueTask.CompletedTask;
        }

        var response = context.Transaction.GetHttpRequest()!.HttpContext.Response;
        response.StatusCode = StatusCodes.Status302Found;
        response.Headers.Location = feature.ConsentUrl + "?error=" + Uri.EscapeDataString(context.Error);
        response.Headers.CacheControl = "no-store";
        response.Headers.Pragma = "no-cache";
        context.HandleRequest();
        return ValueTask.CompletedTask;
    }
}
```

`feature.ConsentUrl` is a `Uri` (Task 2); `ToString()` of `http://localhost:8080/connect-agent` gives that text with no trailing slash
because it has a path. If the configured URL can end in `/` (`https://app.example/`), `Uri.ToString()` keeps it, and `?error=` follows it:
that is correct. The error description is never written: the consent page shows a fixed text per code (spec).

`OpenIddictSetup.cs`, inside `AddServer`, beside the switch handlers of Task 4:

```csharp
                options.RemoveEventHandler(OpenIddictServerHandlers.Authentication.ValidateClientRedirectUri.Descriptor)
                    .AddEventHandler(AgentAuthorizeMethodGuard.Descriptor)
                    .AddEventHandler(AgentClientResolver.Descriptor)
                    .AddEventHandler(AgentRedirectUriValidator.Descriptor)
                    .AddEventHandler(AgentAuthorizationRequestValidator.Descriptor)
                    .AddEventHandler(AgentAuthorizationErrorRedirect.Descriptor);
```

These handlers run only on the authorization endpoint, which the switch skips while the feature is off.

- [ ] **Step 5: Run them and see them pass**

Run: build; `--filter-class "*AuthorizeErrorRedirectTests"`, `"*AuthorizeEndpointTests"`, `"*AuthorizeRedirectMatchingTests"`,
`"*ClientRegistrationSwitchTests"`, `"*RedirectUriMatchingTests"`, `"*McpFeatureOffTests"`, `"*McpExistingFlowsOnTests"`. Expected: green.
Run `--filter-class "*.LoginTests"` once more: the password grant must not meet any of the five handlers. Every run reports more than 0
tests.

Teeth:
- `A_missing_challenge_raised_by_openiddict_goes_to_the_consent_url` goes red when `AgentAuthorizationErrorRedirect` is not added
  (OpenIddict redirects to `127.0.0.1:33418`).
- `Each_failure_before_a_decision_goes_to_the_consent_url("near_match_redirect", ...)` goes red when `RedirectUriRule.Matches` compares
  without the path.
- `A_loopback_redirect_matches_on_any_port_and_nothing_else("http://127.0.0.1:50123/callback", true)` goes red when the built-in
  `ValidateClientRedirectUri` is kept (exact match).
- `Each_failure_before_a_decision_goes_to_the_consent_url("challenge_of_42", ...)` goes red when the length check is removed.
- `Each_failure_before_a_decision_goes_to_the_consent_url("blocked_client", ...)` goes red when the `BlockedAt` check is removed.
- `A_post_to_authorize_is_invalid_request_and_never_fetches` goes red when `AgentAuthorizeMethodGuard` is not added.
- `Each_failure_before_a_decision_goes_to_the_consent_url("two_resources", ...)` goes red when the `resource` count check is moved after
  `HasDuplicate` (`invalid_request`).

- [ ] **Step 6: Hand back** (the orchestrator commits `feat(mcp): authorization checks; every pre-consent error goes to the consent URL`)

---

### Task 12: First arrival: pending request, handle, binding cookies

Criterion 13 (all but the tabs case, which needs an approval and is in Task 14), and the parts of criterion 12 that pass the checks
(`scope=openid ...`, `HTTP://LOCALHOST...`). A valid request stores a row with hashes only, sets its own `auth_ar_<label>` cookie, cleans up
older cookies to at most 5, and answers `302` to `?request=<handle>`.

**Files:**
- Create: `src/Auth.Server/Agents/AgentSecrets.cs`, `BindingCookies.cs`, `AuthorizeEndpoint.cs`
- Modify: `src/Auth.Server/Agents/AuthorizeParameters.cs` (store and compare), `AgentClientStore.cs` (`TouchAsync`), `src/Auth.Server/Program.cs`
  (map `GET /auth/oauth/authorize` while the feature is on), `tests/Auth.IntegrationTests/Infrastructure/AgentTestBase.cs` (`StartAsync`,
  `PendingRowAsync`)
- Test: `tests/Auth.IntegrationTests/AuthorizeEndpointTests.cs` (more tests; one assertion rewritten),
  `tests/Auth.IntegrationTests/BindingCookieCapTests.cs`, `tests/Auth.IntegrationTests/BindingCookiesTests.cs` (unit)

**Interfaces:**
- Consumes: Task 11's handlers (a request that reaches the endpoint has passed every check), `AuthorizeParameters`, `ResourceUris.Match`,
  `AgentScopes.ProductPermissions`, `PendingAgentRequest` (Task 3), `AgentClientStore.FindByClientIdAsync`.
- Produces:
  - `AgentSecrets.New()` (32 random bytes, base64url), `Hash(string)` (SHA-256), `Matches(string? value, byte[]? hash)` (constant time),
    `NewLabel()`, `IsLabel(string)`.
  - `BindingCookies.Prefix = "auth_ar_"`, `Path = "/auth/oauth"`, `MaxPerBrowser = 5`, `Lifetime` (10 minutes), `NameOf(label)`,
    `Options(bool development)`, `ValueOf(HttpRequest, label)`, `Delete(HttpResponse, label, bool development)`,
    `CleanUpAsync(HttpContext, AuthDbContext, DateTimeOffset now, bool development, CancellationToken)`.
  - `AuthorizeParameters.Serialize(IQueryCollection)` (JSON object of the present OAuth parameters), `SameAs(string stored,
    IQueryCollection query)`, `ToQueryString(string stored)`.
  - `AuthorizeEndpoint.HandleAsync(HttpContext, ...)`, `AuthorizeEndpoint.PendingLifetime` (10 minutes), `AuthorizeEndpoint.Found(HttpContext,
    string location)`, `AuthorizeEndpoint.ConsentError(HttpContext, McpFeature, string code)`. Task 14 fills the second arrival.
  - `AgentClientStore.TouchAsync(string applicationId, DateTimeOffset now, CancellationToken)` (the once-a-minute `LastUsedAt`).
  - Tests: `AgentTestBase.StartAsync(AuthorizeQuery? query = null, AgentBrowser? browser = null)` returns `Started(string ClientId,
    AuthorizeQuery Query, string Handle, string Label)`; `PendingRowAsync(string handle)`; `AgentFlows.HandleOf(HttpResponseMessage)`.

- [ ] **Step 1: Write the failing tests**

`AgentFlows`, add:

```csharp
    /// <summary>Asserts a 302 to the consent URL with only ?request=, and returns the handle.</summary>
    public static string HandleOf(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        var location = response.Headers.Location!.OriginalString;
        Assert.StartsWith(AuthAppFactory.McpConsentUrl + "?request=", location, StringComparison.Ordinal);
        var query = QueryHelpers.ParseQuery(new Uri(location).Query);
        Assert.Equal(["request"], query.Keys);
        return query["request"].ToString();
    }
```

`AgentTestBase`, add:

```csharp
    public sealed record Started(string ClientId, AuthorizeQuery Query, string Handle, string Label);

    /// <summary>A first arrival in <paramref name="browser"/> (the test's own by default); registers a client when no query is given.</summary>
    protected async Task<Started> StartAsync(AuthorizeQuery? query = null, AgentBrowser? browser = null)
    {
        query ??= Query(await RegisterAsync());
        var before = (browser ?? Browser).BindingCookies.ToHashSet(StringComparer.Ordinal);
        using var response = await AuthorizeAsync(query, browser);
        var handle = AgentFlows.HandleOf(response);
        var cookie = Assert.Single((browser ?? Browser).BindingCookies, c => !before.Contains(c));
        return new Started(query.ClientId, query, handle, cookie[BindingCookies.Prefix.Length..]);
    }

    protected Task<PendingAgentRequest> PendingRowAsync(string handle)
    {
        var hash = AgentSecrets.Hash(handle);
        return InDbAsync(db => db.PendingAgentRequests.AsNoTracking().SingleAsync(r => r.HandleHash == hash, TestContext.Current.CancellationToken));
    }
```

`AuthorizeEndpointTests`, rewrite the assertion of `An_unknown_metadata_document_client_resolves_before_openiddict_looks_it_up` to
`AgentFlows.HandleOf(response);` (the first two lines of the assertion go), and add:

```csharp
    [Fact]
    public async Task A_valid_request_answers_302_to_the_consent_url_and_sets_its_own_cookie()
    {
        var client = await RegisterAsync();

        using var response = await AuthorizeAsync(Query(client));

        var handle = AgentFlows.HandleOf(response);
        Assert.Equal(43, handle.Length);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        var cookie = Assert.Single(SetCookieHeaderValue.ParseList(response.Headers.GetValues("Set-Cookie").ToList()));
        Assert.Matches("^auth_ar_[a-z0-9]{8}$", cookie.Name.ToString());
        Assert.Equal("/auth/oauth", cookie.Path.ToString());
        Assert.True(cookie.HttpOnly);
        Assert.Equal(Microsoft.Net.Http.Headers.SameSiteMode.Lax, cookie.SameSite);
        Assert.Equal(TimeSpan.FromMinutes(10), cookie.MaxAge);
        Assert.False(cookie.Secure);   // Development; BindingCookiesTests covers Production
    }

    [Fact]
    public async Task The_stored_row_holds_hashes_only()
    {
        var started = await StartAsync();
        var binding = Browser.Cookies[BindingCookies.NameOf(started.Label)];

        var row = await PendingRowAsync(started.Handle);

        Assert.Equal(AgentSecrets.Hash(started.Handle), row.HandleHash);
        Assert.Equal(AgentSecrets.Hash(binding), row.BindingHash);
        var text = await InDbAsync(db => db.Database.SqlQuery<string>(
                $"""SELECT row_to_json(r)::text AS "Value" FROM "PendingAgentRequests" r""")
            .SingleAsync(TestContext.Current.CancellationToken));
        Assert.DoesNotContain(started.Handle, text, StringComparison.Ordinal);
        Assert.DoesNotContain(binding, text, StringComparison.Ordinal);
        Assert.Equal(Clock.GetUtcNow().AddMinutes(10), row.ExpiresAt, TimeSpan.FromSeconds(1));
        Assert.Null(row.UserId);
        Assert.Null(row.Decision);
    }

    [Fact]
    public async Task Openid_names_are_dropped_and_the_rest_is_requested()
    {
        var client = await RegisterAsync();

        var started = await StartAsync(Query(client) with { Scope = "openid reports:read offline_access" });

        Assert.Equal(["reports:read"], (await PendingRowAsync(started.Handle)).RequestedPermissions);
    }

    [Fact]
    public async Task No_scope_requests_every_product_permission()
    {
        var started = await StartAsync();

        Assert.Equal(["reports:approve", "reports:read"], (await PendingRowAsync(started.Handle)).RequestedPermissions.Order());
    }

    [Fact]
    public async Task A_resource_in_upper_case_is_stored_as_the_configured_one()
    {
        var client = await RegisterAsync();

        var started = await StartAsync(Query(client) with { Resource = "HTTP://LOCALHOST:8080/mcp" });

        Assert.Equal(AuthAppFactory.McpResource, (await PendingRowAsync(started.Handle)).Resource);
    }

    [Fact]
    public async Task Two_requests_in_one_browser_get_two_cookies()
    {
        var first = await StartAsync();
        var second = await StartAsync();

        Assert.NotEqual(first.Label, second.Label);
        Assert.Equal(2, Browser.BindingCookies.Count());
    }

    [Fact]
    public async Task The_client_is_marked_used_at_most_once_a_minute()
    {
        var started = await StartAsync();
        var first = (await ClientRowAsync(started.ClientId))!.LastUsedAt;
        Assert.Equal(Clock.GetUtcNow(), first!.Value, TimeSpan.FromSeconds(1));

        Clock.Advance(TimeSpan.FromSeconds(30));
        await StartAsync(Query(started.ClientId));
        Assert.Equal(first, (await ClientRowAsync(started.ClientId))!.LastUsedAt);

        Clock.Advance(TimeSpan.FromSeconds(31));
        await StartAsync(Query(started.ClientId));
        Assert.Equal(Clock.GetUtcNow(), (await ClientRowAsync(started.ClientId))!.LastUsedAt!.Value, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task An_approval_parameter_never_creates_a_request()
    {
        var client = await RegisterAsync();

        using var response = await AuthorizeAsync(Query(client) with { Extra = [new("approval", AgentSecrets.New())] });

        Assert.Equal("invalid_request", AgentFlows.ConsentErrorOf(response));
        Assert.Equal(0, await InDbAsync(db => db.PendingAgentRequests.CountAsync(TestContext.Current.CancellationToken)));
    }
```

(Usings to add: `Auth.Infrastructure.Persistence`, `Microsoft.Net.Http.Headers`, `Microsoft.EntityFrameworkCore`.) `AuthAppFactory`'s catalog
order decides `ProductPermissions`; the test sorts, so it does not depend on it.

`tests/Auth.IntegrationTests/BindingCookieCapTests.cs`:

```csharp
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 13: at most 5 auth_ar_* cookies per browser; auth_rt is never touched.</summary>
public sealed class BindingCookieCapTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task Seven_authorizations_leave_at_most_five_cookies_and_auth_rt_untouched()
    {
        var client = await RegisterAsync();
        Browser.Set("auth_rt", "person-refresh-token", "/auth");
        var labels = new List<string>();

        for (var i = 0; i < 7; i++)
        {
            labels.Add((await StartAsync(Query(client))).Label);
            Clock.Advance(TimeSpan.FromSeconds(1));   // the test clock is frozen: without this the seven rows share one CreatedAt
        }

        Assert.Equal(5, Browser.BindingCookies.Count());
        Assert.Equal(labels[^5..].Select(BindingCookies.NameOf).Order(), Browser.BindingCookies.Order());
        Assert.Equal("person-refresh-token", Browser.Cookies["auth_rt"]);
    }

    [Fact]
    public async Task No_answer_sets_or_deletes_auth_rt()
    {
        var client = await RegisterAsync();
        Browser.Set("auth_rt", "person-refresh-token", "/auth");

        using var response = await AuthorizeAsync(Query(client));

        Assert.DoesNotContain(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("auth_rt=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_cookie_of_an_expired_request_is_deleted()
    {
        var old = await StartAsync();
        Clock.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));

        var fresh = await StartAsync(Query(old.ClientId));

        Assert.Equal([BindingCookies.NameOf(fresh.Label)], Browser.BindingCookies);
    }

    [Fact]
    public async Task A_cookie_with_a_malformed_label_is_deleted()
    {
        Browser.Set("auth_ar_NOT-A-LABEL", "x", "/auth/oauth");

        var started = await StartAsync();

        Assert.Equal([BindingCookies.NameOf(started.Label)], Browser.BindingCookies);
    }
}
```

The consumed-ticket and the "approved in one tab" cases need an approval; Task 14 adds them to this class.

`tests/Auth.IntegrationTests/BindingCookiesTests.cs` (unit):

```csharp
using Auth.Server.Agents;
using Microsoft.AspNetCore.Http;

namespace Auth.IntegrationTests;

public sealed class BindingCookiesTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void The_cookie_is_secure_outside_development(bool development, bool secure)
    {
        var options = BindingCookies.Options(development);

        Assert.Equal(secure, options.Secure);
        Assert.True(options.HttpOnly);
        Assert.Equal(SameSiteMode.Lax, options.SameSite);
        Assert.Equal("/auth/oauth", options.Path);
        Assert.Equal(TimeSpan.FromMinutes(10), options.MaxAge);
    }

    [Fact]
    public void Labels_are_eight_characters_of_a_to_z_and_0_to_9()
    {
        var labels = Enumerable.Range(0, 200).Select(_ => AgentSecrets.NewLabel()).ToList();

        Assert.All(labels, l => Assert.Matches("^[a-z0-9]{8}$", l));
        Assert.True(labels.Distinct().Count() > 190);
        Assert.False(AgentSecrets.IsLabel("ABCDEFGH"));
        Assert.False(AgentSecrets.IsLabel("abcdefg"));
    }

    [Fact]
    public void A_secret_matches_its_hash_only()
    {
        var secret = AgentSecrets.New();

        Assert.Equal(43, secret.Length);
        Assert.True(AgentSecrets.Matches(secret, AgentSecrets.Hash(secret)));
        Assert.False(AgentSecrets.Matches(secret + "A", AgentSecrets.Hash(secret)));
        Assert.False(AgentSecrets.Matches(null, AgentSecrets.Hash(secret)));
        Assert.False(AgentSecrets.Matches(secret, null));
    }
}
```

- [ ] **Step 2: Run them and see them fail**

Run: build. Expected: compile errors (`AgentSecrets`, `BindingCookies`). After stubs that compile, `A_valid_request_answers_302...` fails
with `404` (the passthrough reaches no mapped route).

- [ ] **Step 3: Write the code**

`src/Auth.Server/Agents/AgentSecrets.cs`:

```csharp
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Storage: handles, bindings and tickets are 32 random bytes, base64url. Only their SHA-256 is stored, as ApiKey.SecretHash is.
/// A row is found by the hash of the value given (a unique index), and a stored hash is compared with a given value in constant time.
/// </summary>
public static class AgentSecrets
{
    public const int LabelLength = 8;
    private const string LabelAlphabet = "abcdefghijklmnopqrstuvwxyz0123456789";

    public static string New() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static byte[] Hash(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return SHA256.HashData(Encoding.UTF8.GetBytes(value));
    }

    public static bool Matches(string? value, byte[]? hash) =>
        value is not null && hash is not null && CryptographicOperations.FixedTimeEquals(Hash(value), hash);

    public static string NewLabel() => RandomNumberGenerator.GetString(LabelAlphabet, LabelLength);

    public static bool IsLabel(string label) =>
        label is { Length: LabelLength } && label.All(c => LabelAlphabet.Contains(c, StringComparison.Ordinal));
}
```

`src/Auth.Server/Agents/BindingCookies.cs`:

```csharp
using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Authorization endpoint, step 2: one auth_ar_&lt;label&gt; cookie per request, at most 5 per browser. The cookie path is
/// /auth/oauth, so it reaches the approval API and the second arrival and nothing else; auth_rt (Path=/auth) is never read or written here.
/// </summary>
public static class BindingCookies
{
    public const string Prefix = "auth_ar_";
    public const string Path = "/auth/oauth";
    public const int MaxPerBrowser = 5;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    public static string NameOf(string label) => Prefix + label;

    public static CookieOptions Options(bool development) => new()
    {
        HttpOnly = true,
        Secure = !development,
        SameSite = SameSiteMode.Lax,
        Path = Path,
        MaxAge = Lifetime,
        IsEssential = true,
    };

    public static string? ValueOf(HttpRequest request, string label)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Cookies.TryGetValue(NameOf(label), out var value) ? value : null;
    }

    /// <summary>Whether this browser carries the binding cookie of <paramref name="pending"/> (the one check Tasks 13 and 14 share).</summary>
    public static bool IsOwnedBy(HttpRequest request, PendingAgentRequest pending)
    {
        ArgumentNullException.ThrowIfNull(pending);
        return AgentSecrets.Matches(ValueOf(request, pending.CookieLabel), pending.BindingHash);
    }

    public static void Delete(HttpResponse response, string label, bool development)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Cookies.Delete(NameOf(label), new CookieOptions { HttpOnly = true, Secure = !development, SameSite = SameSiteMode.Lax, Path = Path });
    }

    /// <summary>
    /// Keeps the cookies whose request is undecided and unexpired, or decided with a ticket that is unconsumed and unexpired; of those, the
    /// 4 newest. Every other auth_ar_* cookie the request carried is deleted. The requests themselves are not changed.
    /// </summary>
    public static async Task CleanUpAsync(HttpContext http, AuthDbContext db, DateTimeOffset now, bool development, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(db);

        var labels = http.Request.Cookies.Keys
            .Where(k => k.StartsWith(Prefix, StringComparison.Ordinal))
            .Select(k => k[Prefix.Length..])
            .ToList();
        if (labels.Count == 0)
        {
            return;
        }

        var wellFormed = labels.Where(AgentSecrets.IsLabel).ToList();
        var keep = await db.PendingAgentRequests.AsNoTracking()
            .Where(r => wellFormed.Contains(r.CookieLabel)
                && ((r.Decision == null && r.ExpiresAt > now)
                    || (r.Decision != null && r.TicketHash != null && r.ConsumedAt == null && r.TicketExpiresAt > now)))
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)   // UUIDv7: time-ordered, so two requests of one instant still keep a stable order
            .Select(r => r.CookieLabel)
            .Take(MaxPerBrowser - 1)
            .ToListAsync(cancellationToken);
        foreach (var label in labels.Except(keep, StringComparer.Ordinal))
        {
            Delete(http.Response, label, development);
        }
    }
}
```

`AuthorizeParameters`, add:

```csharp
    /// <summary>The OAuth parameters present in the query, as a JSON object (the PendingAgentRequests.Parameters column).</summary>
    public static string Serialize(IQueryCollection query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return JsonSerializer.Serialize(Names.Where(query.ContainsKey).ToDictionary(n => n, n => query[n].ToString(), StringComparer.Ordinal));
    }

    /// <summary>Every OAuth parameter equals the stored one, character for character; a parameter present on one side only differs.</summary>
    public static bool SameAs(string stored, IQueryCollection query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var values = JsonSerializer.Deserialize<Dictionary<string, string>>(stored)!;
        return Names.All(n => values.TryGetValue(n, out var value)
            ? query[n].Count == 1 && string.Equals(query[n].ToString(), value, StringComparison.Ordinal)
            : !query.ContainsKey(n));
    }

    /// <summary>The stored parameters as a query string, in the order of <see cref="Names"/>, each value escaped.</summary>
    public static string ToQueryString(string stored)
    {
        var values = JsonSerializer.Deserialize<Dictionary<string, string>>(stored)!;
        return string.Join("&", Names.Where(values.ContainsKey).Select(n => n + "=" + Uri.EscapeDataString(values[n])));
    }
```

(Using to add: `System.Text.Json`.) `jsonb` does not keep key order; the order comes from `Names`, never from the stored text.

`AgentClientStore`, add:

```csharp
    /// <summary>
    /// Spec 0023 → Token endpoint: the client's LastUsedAt, written by one conditional update where it is null or older than one minute, so
    /// one client row is written at most once a minute. Callers run it outside any other transaction and log a failure without changing
    /// their answer.
    /// </summary>
    public Task<int> TouchAsync(string applicationId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var before = now - TimeSpan.FromMinutes(1);
        return db.AgentClients
            .Where(c => c.ApplicationId == applicationId && (c.LastUsedAt == null || c.LastUsedAt < before))
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.LastUsedAt, now), cancellationToken);
    }
```

`src/Auth.Server/Agents/AuthorizeEndpoint.cs`:

```csharp
using Auth.Infrastructure.Persistence;
using Auth.Server.Email;
using Auth.Server.Tenancy;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Authorization endpoint, steps 2 and 3: the passthrough endpoint behind OpenIddict's validation. A request without
/// approval is a first arrival: it is stored, bound to this browser and handed to the consent URL. A request with approval is the second
/// arrival (Task 14).
/// </summary>
public static partial class AuthorizeEndpoint
{
    public static readonly TimeSpan PendingLifetime = TimeSpan.FromMinutes(10);

    public static async Task<IResult> HandleAsync(
        HttpContext http, AuthDbContext db, AgentClientStore clients, McpFeature feature, ManifestHolder manifest, IWebHostEnvironment environment,
        TimeProvider clock, ILoggerFactory loggers)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(feature);
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(loggers);

        var query = http.Request.Query;
        if (query.ContainsKey(AuthorizeParameters.Approval))
        {
            // Task 14 replaces this line with the second arrival.
            return ConsentError(http, feature, AgentErrors.InvalidRequest);
        }

        var cancellationToken = http.RequestAborted;
        if (await clients.FindByClientIdAsync(query["client_id"].ToString(), cancellationToken) is not { } client)
        {
            // An OpenIddict application that is not an agent's client (none exists today) has no consent screen.
            return ConsentError(http, feature, AgentErrors.InvalidClient);
        }

        var now = StorableTime.Now(clock);
        var handle = AgentSecrets.New();
        var binding = AgentSecrets.New();
        var label = AgentSecrets.NewLabel();
        db.PendingAgentRequests.Add(new PendingAgentRequest
        {
            Id = Guid.CreateVersion7(),
            HandleHash = AgentSecrets.Hash(handle),
            BindingHash = AgentSecrets.Hash(binding),
            CookieLabel = label,
            ApplicationId = client.ApplicationId,
            Parameters = AuthorizeParameters.Serialize(query),
            Resource = ResourceUris.Match(query["resource"].ToString(), feature.Settings.Resources)
                ?? throw new InvalidOperationException("A checked request has no configured resource."),
            RequestedPermissions = [.. AuthorizeParameters.RequestedPermissions(query["scope"], AgentScopes.ProductPermissions(manifest.Current))
                ?? throw new InvalidOperationException("A checked request has an invalid scope.")],
            CreatedAt = now,
            ExpiresAt = now + PendingLifetime,
        });
        await db.SaveChangesAsync(cancellationToken);

        var development = environment.IsDevelopment();
        await BindingCookies.CleanUpAsync(http, db, now, development, cancellationToken);
        http.Response.Cookies.Append(BindingCookies.NameOf(label), binding, BindingCookies.Options(development));
        await TouchAsync(clients, client.ApplicationId, now, loggers);
        return Found(http, feature.ConsentUrl + "?request=" + handle);
    }

    /// <summary>A 302 that no cache keeps.</summary>
    public static IResult Found(HttpContext http, string location)
    {
        ArgumentNullException.ThrowIfNull(http);
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers.Pragma = "no-cache";
        return Results.Redirect(location);
    }

    public static IResult ConsentError(HttpContext http, McpFeature feature, string code)
    {
        ArgumentNullException.ThrowIfNull(feature);
        return Found(http, feature.ConsentUrl + "?error=" + Uri.EscapeDataString(code));
    }

    internal static async Task TouchAsync(AgentClientStore clients, string applicationId, DateTimeOffset now, ILoggerFactory loggers)
    {
        try
        {
            await clients.TouchAsync(applicationId, now, CancellationToken.None);
        }
        catch (Exception exception) when (exception is System.Data.Common.DbException or InvalidOperationException)
        {
            LogTouchFailed(loggers.CreateLogger("Auth.Server.Agents.AuthorizeEndpoint"), exception.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The client's last use could not be written ({Reason}).")]
    private static partial void LogTouchFailed(ILogger logger, string reason);
}
```

`Program.cs`, in the block that maps the feature's endpoints while `McpFeature.Enabled` (Task 7 put the register endpoint there):

```csharp
    app.MapGet(McpPaths.Authorize, AuthorizeEndpoint.HandleAsync).ExcludeFromDescription();
```

The handle is never logged: the endpoint writes no log line with it, and the request log of ASP.NET Core does not write query strings at
the shipped levels (Task 18's `AgentLogTests` checks the whole log).

- [ ] **Step 4: Run them and see them pass**

Run: build; `--filter-class "*AuthorizeEndpointTests"`, `"*BindingCookieCapTests"`, `"*BindingCookiesTests"`, `"*AuthorizeErrorRedirectTests"`,
`"*McpFeatureOffTests"`. Expected: green.

Teeth:
- `The_stored_row_holds_hashes_only` goes red when `HandleHash` stores `Encoding.UTF8.GetBytes(handle)`.
- `Seven_authorizations_leave_at_most_five_cookies_and_auth_rt_untouched` goes red with `.Take(MaxPerBrowser)`.
- `The_cookie_of_an_expired_request_is_deleted` goes red when the `ExpiresAt > now` condition is removed.
- `The_client_is_marked_used_at_most_once_a_minute` goes red when the `LastUsedAt < before` condition is removed.
- `The_cookie_is_secure_outside_development` goes red with `Secure = development`.

- [ ] **Step 5: Hand back** (the orchestrator commits `feat(mcp): first arrival, the pending request and its binding cookie`)

---

### Task 13: The approval API, the cap under the company lock (security)

Criterion 14. Negative tests first. The three calls bind a request to one account and one browser, check the confirmation window, and
check every approved permission against the person's holdings under the company's lock (Decision 10, D59). M2, M6 and M11 apply.

**Files:**
- Create: `src/Auth.Server/Agents/ConsentContracts.cs`, `ConsentService.cs`, `ConsentEndpoints.cs`
- Modify: `src/Auth.Server/Tenancy/CompanyLock.cs` (`AcquireSpaceAsync`, M2), `src/Auth.Server/Program.cs` (map the group while on, and
  `AddScoped<ConsentService>()`), `tests/Auth.IntegrationTests/Infrastructure/AgentTestBase.cs` (person and consent helpers)
- Test: `tests/Auth.IntegrationTests/AgentConsentApiTests.cs`, `tests/Auth.IntegrationTests/CompanyLockTests.cs` (one test added; create the
  class if it does not exist)

**Interfaces:**
- Consumes: `SettingsCallers.ReadAsync` and `SettingsCaller.Session.IsConfirmedAt` (spec 0021's window), `MembershipReader`, `CompanyLock`,
  `AgentSecrets`, `BindingCookies`, `AuthorizeParameters.ToQueryString`, `AgentErrors.RequestNotYours` (Task 7 mapped it to `403`),
  `ApiKeyErrors.InvalidPermissions`, `TenancyErrors.PermissionNotHeld`.
- Produces:
  - `CompanyLock.AcquireSpaceAsync(AuthDbContext db, Guid companyId, CancellationToken)`: locks the company row of either kind.
  - `ConsentService`: `FindAsync(string handle, CancellationToken)` (an undecided, unexpired request, or null), `OwnsAsync(HttpContext,
    PendingAgentRequest, Guid userId, CancellationToken)` (the cookie matches and the request is, or is now, bound to this account),
    `TicketLifetime` (2 minutes), `RedirectTo(PendingAgentRequest, string ticket)`.
  - `ConsentEndpoints.MapConsentApi(this IEndpointRouteBuilder)`: `GET /auth/oauth/requests/{handle}`, `POST .../approve`, `POST .../deny`.
  - Records: `ConsentRequestView`, `ConsentClient`, `ConsentCompany`, `ConsentApproval`, `ConsentRedirect`.
  - Tests: `AgentTestBase.PersonAsync(string email = "person@acme.test", params string[] permissions)` returns
    `(Guid Company, Guid UserId, SessionApi.Session Session)` (an organization member holding `permissions`, or `*` when none are given);
    `ConsentAsync(HttpMethod, string path, SessionApi.Session?, Started?, object? body = null, string? label = null)` (sends the bearer
    token, `auth_rt` and the request's binding cookie, as a browser on the consent page would); `GetRequestAsync`, `ApproveAsync`,
    `DenyAsync`; `HoldCompanyLockAsync(Guid company)` returning an open transaction that holds the lock; `WaitForLockWaitAsync(Task<HttpResponseMessage>)`
    (`HeldLock.WaitForWaitersAsync(Factory, 1, pending)`, `tests/Auth.IntegrationTests/Infrastructure/HeldLock.cs:191`).

- [ ] **Step 1: Write the failing tests**

`AgentTestBase`, add:

```csharp
    /// <summary>An organization member signed in now; with no permissions given, an admin (*).</summary>
    protected async Task<(Guid Company, Guid UserId, SessionApi.Session Session)> PersonAsync(
        string email = "person@acme.test", params string[] permissions)
    {
        var company = await CreateCompanyAsync("Acme " + email);
        Guid user;
        if (permissions.Length == 0)
        {
            user = await AddMemberAsync(company, email, "admin");
        }
        else
        {
            var role = await AddRoleAsync(company, "Role " + email, permissions);
            user = await AddMemberAsync(company, email, "user");
            await SetMemberRoleAsync(user, role);
        }

        return (company, user, await SessionApi.LoginAsync(Client, email, UserPassword));
    }

    /// <summary>A call of the approval API as the consent page makes it: bearer token, auth_rt, and the request's binding cookie.</summary>
    protected async Task<HttpResponseMessage> ConsentAsync(
        HttpMethod method, string path, SessionApi.Session? session, Started? started, object? body = null, string? label = null)
    {
        using var request = new HttpRequestMessage(method, path)
        {
            Content = body is null ? null : JsonContent.Create(body),
        };
        if (session is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        }

        var cookies = new List<string>();
        if (session is not null)
        {
            cookies.Add($"{SessionApi.CookieName}={session.RefreshToken}");
        }

        var name = label is null ? started is null ? null : BindingCookies.NameOf(started.Label) : BindingCookies.NameOf(label);
        if (name is not null && Browser.Cookies.TryGetValue(name, out var value))
        {
            cookies.Add($"{name}={value}");
        }

        if (cookies.Count > 0)
        {
            request.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", cookies));
        }

        return await Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    protected static string RequestPath(string handle) => McpPaths.Requests + "/" + handle;

    protected Task<HttpResponseMessage> GetRequestAsync(SessionApi.Session session, Started started) =>
        ConsentAsync(HttpMethod.Get, RequestPath(started.Handle), session, started);

    protected Task<HttpResponseMessage> ApproveAsync(SessionApi.Session session, Started started, Guid company, params string[] permissions) =>
        ConsentAsync(HttpMethod.Post, RequestPath(started.Handle) + "/approve", session, started,
            new { org_id = company.ToString(), permissions = permissions.Length == 0 ? ["reports:read"] : permissions });

    protected Task<HttpResponseMessage> DenyAsync(SessionApi.Session session, Started started) =>
        ConsentAsync(HttpMethod.Post, RequestPath(started.Handle) + "/deny", session, started);

    /// <summary>Opens a transaction on a separate context that holds the company's row lock until it is committed or disposed.</summary>
    protected async Task<(AuthDbContext Db, IDbContextTransaction Transaction)> HoldCompanyLockAsync(Guid company)
    {
        var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        var transaction = await db.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
        Assert.True(await CompanyLock.AcquireSpaceAsync(db, company, TestContext.Current.CancellationToken));
        return (db, transaction);
    }

    /// <summary>
    /// Waits until exactly one backend of this test's database waits on a lock (the existing helper counts only
    /// <c>datname = current_database()</c>, so another test class's work never releases it early); fails at once if
    /// <paramref name="pending"/> finished without queueing.
    /// </summary>
    protected Task WaitForLockWaitAsync(Task<HttpResponseMessage> pending) => HeldLock.WaitForWaitersAsync(Factory, 1, pending);
```

`CreateCompanyAsync`, `AddMemberAsync`, `AddRoleAsync`, `SetMemberRoleAsync` and `UserPassword` are `TenancyTestBase`'s (used the same way
by `OrgKeyTestBase`); if a name differs, use the real one and say so. The scope of `HoldCompanyLockAsync` lives as long as the test host;
the test disposes the transaction.

`tests/Auth.IntegrationTests/AgentConsentApiTests.cs`:

```csharp
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 14: the approval API. The tests that need an agent token are added by Task 15.</summary>
public sealed class AgentConsentApiTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task Get_shows_the_request_and_every_membership()
    {
        var (company, _, session) = await PersonAsync();
        var started = await StartAsync();

        using var response = await GetRequestAsync(session, started);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        var client = body.GetProperty("client");
        Assert.Equal(started.ClientId, client.GetProperty("id").GetString());
        Assert.Equal("dynamic", client.GetProperty("method").GetString());
        Assert.Equal(JsonValueKind.Null, client.GetProperty("verified_host").ValueKind);
        Assert.Equal("127.0.0.1", client.GetProperty("redirect_host").GetString());
        Assert.True(client.GetProperty("local").GetBoolean());
        Assert.Equal(AuthAppFactory.McpResource, body.GetProperty("resource").GetString());
        var companies = body.GetProperty("companies").EnumerateArray().ToList();
        var current = Assert.Single(companies, c => c.GetProperty("current").GetBoolean());
        Assert.Equal(company.ToString(), current.GetProperty("org_id").GetString());
        Assert.Equal("organization", current.GetProperty("kind").GetString());
        Assert.Contains(companies, c => c.GetProperty("kind").GetString() == "personal");
        Assert.Equal(started.Query.Scope is null ? 2 : 1, current.GetProperty("holds").GetArrayLength());
        Assert.Equal(Clock.GetUtcNow().AddMinutes(10), body.GetProperty("expires_at").GetDateTimeOffset(), TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task A_metadata_document_client_shows_its_verified_host()
    {
        var (_, _, session) = await PersonAsync();
        var url = FakeMetadataServer.Url();
        Metadata.Serve(url);
        var started = await StartAsync(Query(url));

        using var response = await GetRequestAsync(session, started);

        var client = (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("client");
        Assert.Equal("metadata_document", client.GetProperty("method").GetString());
        Assert.Equal("agent.example", client.GetProperty("verified_host").GetString());
    }

    [Fact]
    public async Task No_token_is_401()
    {
        var started = await StartAsync();

        using var response = await ConsentAsync(HttpMethod.Get, RequestPath(started.Handle), null, started);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task An_unknown_handle_is_404()
    {
        var (_, _, session) = await PersonAsync();
        var started = await StartAsync();

        using var response = await ConsentAsync(HttpMethod.Get, RequestPath(AgentSecrets.New()), session, started);

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.NotFound, "not_found");
    }

    [Fact]
    public async Task An_expired_request_is_404()
    {
        var (_, _, session) = await PersonAsync();
        var started = await StartAsync();
        Clock.Advance(TimeSpan.FromMinutes(11));

        using var response = await GetRequestAsync(session, started);

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.NotFound, "not_found");
    }

    [Fact]
    public async Task A_decided_request_is_404_to_every_call()
    {
        var (company, _, session) = await PersonAsync();
        var started = await StartAsync();
        using var denied = await DenyAsync(session, started);
        Assert.Equal(HttpStatusCode.OK, denied.StatusCode);

        using var get = await GetRequestAsync(session, started);
        using var approve = await ApproveAsync(session, started, company);
        using var deny = await DenyAsync(session, started);

        await TenancyApi.AssertErrorAsync(get, HttpStatusCode.NotFound, "not_found");
        await TenancyApi.AssertErrorAsync(approve, HttpStatusCode.NotFound, "not_found");
        await TenancyApi.AssertErrorAsync(deny, HttpStatusCode.NotFound, "not_found");
    }

    [Fact]
    public async Task Without_the_cookie_the_request_is_not_yours()
    {
        var (_, _, session) = await PersonAsync();
        var started = await StartAsync();
        Browser.Remove(BindingCookies.NameOf(started.Label));

        using var response = await GetRequestAsync(session, started);

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, "request_not_yours");
    }

    [Fact]
    public async Task With_another_requests_cookie_the_request_is_not_yours()
    {
        var (_, _, session) = await PersonAsync();
        var first = await StartAsync();
        var second = await StartAsync(Query(first.ClientId));

        using var response = await ConsentAsync(HttpMethod.Get, RequestPath(first.Handle), session, first, label: second.Label);

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, "request_not_yours");
    }

    [Fact]
    public async Task A_second_account_after_the_first_get_is_not_yours()
    {
        var (company, _, first) = await PersonAsync("first@acme.test");
        var (_, _, second) = await PersonAsync("second@acme.test");
        var started = await StartAsync();
        using var get = await GetRequestAsync(first, started);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);

        using var otherGet = await GetRequestAsync(second, started);
        using var otherApprove = await ApproveAsync(second, started, company);

        await TenancyApi.AssertErrorAsync(otherGet, HttpStatusCode.Forbidden, "request_not_yours");
        await TenancyApi.AssertErrorAsync(otherApprove, HttpStatusCode.Forbidden, "request_not_yours");
    }

    [Fact]
    public async Task Approve_binds_an_unbound_request_to_the_caller()
    {
        var (company, userId, session) = await PersonAsync("first@acme.test");
        var (_, _, second) = await PersonAsync("second@acme.test");
        var started = await StartAsync();

        using var approved = await ApproveAsync(session, started, company);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        Assert.Equal(userId, (await PendingRowAsync(started.Handle)).UserId);

        using var otherDeny = await DenyAsync(second, started);
        Assert.Equal(HttpStatusCode.NotFound, otherDeny.StatusCode);   // decided: not_found comes first
    }

    [Fact]
    public async Task Approve_without_a_device_session_is_session_required()
    {
        var (company, _, session) = await PersonAsync();
        var started = await StartAsync();

        using var response = await ApproveAsync(session with { RefreshToken = "not-a-session" }, started, company);

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Unauthorized, "session_required");
    }

    [Fact]
    public async Task Approve_after_the_window_is_confirmation_required_and_deny_is_not()
    {
        var (company, _, session) = await PersonAsync();
        var started = await StartAsync();
        Clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));

        using var approve = await ApproveAsync(session, started, company);
        await TenancyApi.AssertErrorAsync(approve, HttpStatusCode.Forbidden, "confirmation_required");

        using var deny = await DenyAsync(session, started);
        Assert.Equal(HttpStatusCode.OK, deny.StatusCode);
    }

    [Fact]
    public async Task Approve_in_a_company_the_person_is_not_in_is_no_membership()
    {
        var (_, _, session) = await PersonAsync("first@acme.test");
        var (other, _, _) = await PersonAsync("second@acme.test");
        var started = await StartAsync();

        using var response = await ApproveAsync(session, started, other);

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, "no_membership");
    }

    [Fact]
    public async Task A_membership_removed_just_before_the_lock_is_no_membership()
    {
        var (company, userId, session) = await PersonAsync();
        var started = await StartAsync();
        var (db, transaction) = await HoldCompanyLockAsync(company);

        var approving = ApproveAsync(session, started, company);
        await WaitForLockWaitAsync(approving);
        await db.Memberships.Where(m => m.CompanyId == company && m.UserId == userId).ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        await transaction.CommitAsync(TestContext.Current.CancellationToken);
        await transaction.DisposeAsync();

        using var response = await approving;
        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, "no_membership");
        Assert.Null((await PendingRowAsync(started.Handle)).Decision);
    }

    public static TheoryData<string[]> BadPermissions => new()
    {
        Array.Empty<string>(),
        new[] { "reports:read", "reports:read" },
        new[] { "templates:manage" },
        new[] { "*" },
    };

    [Theory]
    [MemberData(nameof(BadPermissions))]
    public async Task Permissions_that_are_empty_repeated_or_not_requested_are_invalid(string[] permissions)
    {
        var (company, _, session) = await PersonAsync();
        var started = await StartAsync();

        using var response = await ConsentAsync(HttpMethod.Post, RequestPath(started.Handle) + "/approve", session, started,
            new { org_id = company.ToString(), permissions });

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.BadRequest, "invalid_permissions");
    }

    [Fact]
    public async Task A_chunked_body_past_8_KiB_is_invalid_request_and_a_small_one_is_read()
    {
        // JsonContent has no length, so the client sends it chunked: ContentLength is null on the server and only the counted read limits it.
        var (company, _, session) = await PersonAsync();
        var large = await StartAsync();
        var small = await StartAsync();

        using var refused = await ConsentAsync(HttpMethod.Post, RequestPath(large.Handle) + "/approve", session, large,
            new { org_id = company.ToString(), permissions = new[] { "reports:read" }, padding = new string('x', 9000) });
        using var read = await ConsentAsync(HttpMethod.Post, RequestPath(small.Handle) + "/approve", session, small,
            new { org_id = company.ToString(), permissions = new[] { "reports:read" }, padding = new string('x', 7000) });

        await TenancyApi.AssertErrorAsync(refused, HttpStatusCode.BadRequest, "invalid_request");
        Assert.Null((await PendingRowAsync(large.Handle)).Decision);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
    }

    [Fact]
    public async Task A_permission_the_person_does_not_hold_is_permission_not_held()
    {
        var (company, _, session) = await PersonAsync("member@acme.test", "reports:read");
        var started = await StartAsync();

        using var response = await ApproveAsync(session, started, company, "reports:read", "reports:approve");

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, "permission_not_held");   // M11
        Assert.Null((await PendingRowAsync(started.Handle)).Decision);
    }

    [Fact]
    public async Task Approve_answers_the_issuers_authorize_path_with_every_parameter_and_a_ticket()
    {
        var (company, _, session) = await PersonAsync();
        var started = await StartAsync();

        using var response = await ApproveAsync(session, started, company);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var redirect = (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken))
            .GetProperty("redirect_to").GetString()!;
        Assert.StartsWith("http://localhost:8080/auth/oauth/authorize?", redirect, StringComparison.Ordinal);
        var query = QueryHelpers.ParseQuery(new Uri(redirect).Query);
        Assert.Equal(started.Query.ClientId, query["client_id"].ToString());
        Assert.Equal(started.Query.RedirectUri, query["redirect_uri"].ToString());
        Assert.Equal(started.Query.CodeChallenge, query["code_challenge"].ToString());
        Assert.Equal(started.Query.State, query["state"].ToString());
        var ticket = query["approval"].ToString();
        var row = await PendingRowAsync(started.Handle);
        Assert.Equal("approved", row.Decision);
        Assert.Equal(company, row.CompanyId);
        Assert.Equal(["reports:read"], row.ApprovedPermissions);
        Assert.Equal(AgentSecrets.Hash(ticket), row.TicketHash);
        Assert.Equal(Clock.GetUtcNow().AddMinutes(2), row.TicketExpiresAt!.Value, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Deny_writes_consent_denied_and_answers_a_ticket()
    {
        var (_, userId, session) = await PersonAsync();
        var started = await StartAsync();

        using var response = await DenyAsync(session, started);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("denied", (await PendingRowAsync(started.Handle)).Decision);
        var row = await SingleAsync("agent.consent_denied");
        Assert.Equal(userId, row.ActorUserId);
        Assert.Contains(started.ClientId, row.Details, StringComparison.Ordinal);
    }
}
```

`AuditEvent.Details` is the JSON text in the audit table; if `AuditTestBase.AuditEvent` exposes it otherwise, read it the way
`AuditTestBase` tests do. (Usings to add:
`Microsoft.AspNetCore.WebUtilities`.)

`CompanyLockTests`, add:

```csharp
    [Fact]
    public async Task AcquireSpaceAsync_locks_a_personal_space_and_AcquireAsync_still_does_not()
    {
        var personal = await InDbAsync(db => db.Companies.Where(c => c.Kind == CompanyKind.Personal).Select(c => c.Id)
            .FirstAsync(TestContext.Current.CancellationToken));

        await InDbAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
            Assert.False(await CompanyLock.AcquireAsync(db, personal, TestContext.Current.CancellationToken));
            Assert.True(await CompanyLock.AcquireSpaceAsync(db, personal, TestContext.Current.CancellationToken));
            Assert.False(await CompanyLock.AcquireSpaceAsync(db, Guid.NewGuid(), TestContext.Current.CancellationToken));
            return 0;
        });
    }
```

The test first signs a person up so a personal space exists (`await PersonAsync()` from `AgentTestBase` when the class derives from it;
in an existing `CompanyLockTests`, use its own way to create an account with a personal space). If no `CompanyLockTests` exists, create
it on `AgentTestBase`.

- [ ] **Step 2: Run them and see them fail**

Run: build. Expected: compile errors (`CompanyLock.AcquireSpaceAsync`, `ConsentService`). With stubs, every test answers `404` (no route).

- [ ] **Step 3: Write the code**

`CompanyLock.cs`, add:

```csharp
    /// <summary>
    /// Plan 0023, M2: locks the row of a company of either kind until the transaction ends; <see langword="false"/> when there is none. Only
    /// the approval API and the code issuance of spec 0023 use it, because a person may consent in their personal space (Decision 14).
    /// </summary>
    public static async Task<bool> AcquireSpaceAsync(AuthDbContext db, Guid companyId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        var locked = await db.Database
            .SqlQuery<int>($"""SELECT 1 AS "Value" FROM "Companies" WHERE "Id" = {companyId} FOR UPDATE""")
            .ToListAsync(cancellationToken);
        return locked.Count == 1;
    }
```

`src/Auth.Server/Agents/ConsentContracts.cs`:

```csharp
using System.Text.Json.Serialization;

namespace Auth.Server.Agents;

public sealed record ConsentClient(string Id, string Name, string Method, string? VerifiedHost, string RedirectHost, bool Local);

public sealed record ConsentCompany(string OrgId, string Name, string Kind, bool Current, IReadOnlyList<string> Holds);

public sealed record ConsentRequestView(
    ConsentClient Client, string Resource, IReadOnlyList<string> RequestedPermissions, IReadOnlyList<ConsentCompany> Companies, DateTimeOffset ExpiresAt);

/// <summary>The body of approve. Named explicitly: the body is read here, not by the minimal API binder.</summary>
public sealed record ConsentApproval(
    [property: JsonPropertyName("org_id")] string? OrgId,
    [property: JsonPropertyName("permissions")] IReadOnlyList<string>? Permissions);

public sealed record ConsentRedirect(string RedirectTo);
```

`src/Auth.Server/Agents/ConsentService.cs`:

```csharp
using Auth.Infrastructure.Persistence;
using Auth.Server.Email;
using Microsoft.EntityFrameworkCore;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → The approval API: finding a request by its handle, and the binding to one browser (the cookie) and one account (the first
/// successful call, M6). Each binding is one conditional update, so two accounts racing for one request cannot both win.
/// </summary>
public sealed class ConsentService(AuthDbContext db, McpFeature feature, TimeProvider clock)
{
    public static readonly TimeSpan TicketLifetime = TimeSpan.FromMinutes(2);

    /// <summary>The undecided, unexpired request of this handle, untracked; or null (<c>404 not_found</c>).</summary>
    public Task<PendingAgentRequest?> FindAsync(string handle, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(handle);

        var hash = AgentSecrets.Hash(handle);
        var now = StorableTime.Now(clock);
        return db.PendingAgentRequests.AsNoTracking()
            .SingleOrDefaultAsync(r => r.HandleHash == hash && r.Decision == null && r.ExpiresAt > now, cancellationToken);
    }

    /// <summary>
    /// Whether the request belongs to this browser and this account: its cookie matches, and the request was already bound to the account or
    /// is bound to it now. Otherwise <c>403 request_not_yours</c>.
    /// </summary>
    public async Task<bool> OwnsAsync(HttpContext http, PendingAgentRequest request, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(request);

        if (!BindingCookies.IsOwnedBy(http.Request, request))
        {
            return false;
        }

        if (request.UserId is { } bound)
        {
            return bound == userId;
        }

        await db.PendingAgentRequests
            .Where(r => r.Id == request.Id && r.UserId == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.UserId, userId), cancellationToken);
        var owner = await db.PendingAgentRequests.AsNoTracking().Where(r => r.Id == request.Id).Select(r => r.UserId).SingleAsync(cancellationToken);
        return owner == userId;
    }

    /// <summary>
    /// Records the decision with a new ticket, if the request is still undecided, unexpired and this account's. One conditional update:
    /// <see langword="null"/> when another call decided first (<c>404</c>). The ticket is returned once and only its hash is stored.
    /// </summary>
    public async Task<string?> DecideAsync(
        PendingAgentRequest request, Guid userId, string decision, Guid? companyId, string[]? permissions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var now = StorableTime.Now(clock);
        var ticket = AgentSecrets.New();
        var hash = AgentSecrets.Hash(ticket);
        var changed = await db.PendingAgentRequests
            .Where(r => r.Id == request.Id && r.Decision == null && r.UserId == userId && r.ExpiresAt > now)
            .ExecuteUpdateAsync(
                s => s.SetProperty(r => r.Decision, decision)
                    .SetProperty(r => r.CompanyId, companyId)
                    .SetProperty(r => r.ApprovedPermissions, permissions)
                    .SetProperty(r => r.TicketHash, hash)
                    .SetProperty(r => r.TicketExpiresAt, now + TicketLifetime),
                cancellationToken);
        return changed == 1 ? ticket : null;
    }

    /// <summary>D56: the issuer's own authorize path, the stored parameters, and the ticket. Never a URL the caller gave.</summary>
    public string RedirectTo(PendingAgentRequest request, string ticket)
    {
        ArgumentNullException.ThrowIfNull(request);
        return feature.Issuer + "/oauth/authorize?" + AuthorizeParameters.ToQueryString(request.Parameters) + "&"
            + AuthorizeParameters.Approval + "=" + ticket;
    }
}
```

`src/Auth.Server/Agents/ConsentEndpoints.cs`:

```csharp
using System.Text.Json;
using Auth.Infrastructure.Persistence;
using Auth.Server.Account;
using Auth.Server.Api;
using Auth.Server.ApiKeys;
using Auth.Server.Audit;
using Auth.Server.Email;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → The approval API (D56, D58, D59). The person's bearer token (audience Auth:Tokens:Audience, so an agent token is 401), the
/// request's own binding cookie, and for approve the confirmation window. The handle is never logged.
/// </summary>
public static class ConsentEndpoints
{
    public static IEndpointRouteBuilder MapConsentApi(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var requests = app.MapGroup(McpPaths.Requests).RequireAuthorization().ExcludeFromDescription();
        requests.MapGet("{handle}", GetAsync);
        requests.MapPost("{handle}/approve", ApproveAsync);
        requests.MapPost("{handle}/deny", DenyAsync);
        return app;
    }

    public static async Task<IResult> GetAsync(
        string handle, HttpContext http, ConsentService consent, AuthDbContext db, MembershipReader memberships)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(consent);
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(memberships);

        var (request, userId, refusal) = await EnterAsync(handle, http, consent);
        if (refusal is not null)
        {
            return refusal;
        }

        var cancellationToken = http.RequestAborted;
        var client = await db.AgentClients.AsNoTracking().SingleAsync(c => c.ApplicationId == request!.ApplicationId, cancellationToken);
        var redirect = new Uri(JsonSerializer.Deserialize<Dictionary<string, string>>(request!.Parameters)!["redirect_uri"]);
        _ = Guid.TryParse(http.User.FindFirst(TenantClaims.OrgId)?.Value, out var current);
        var companies = (await memberships.ListAsync(userId, cancellationToken))
            .Select(t => new ConsentCompany(
                t.CompanyId.ToString(), t.CompanyName, t.Kind == CompanyKind.Personal ? "personal" : "organization", t.CompanyId == current,
                [.. request.RequestedPermissions.Where(t.Holds)]))
            .ToList();
        return ApiResults.Ok(new ConsentRequestView(
            new ConsentClient(
                client.ClientId, client.Name, client.Method,
                client.Method == AgentClient.MetadataDocument ? new Uri(client.ClientId).IdnHost : null,
                redirect.IdnHost, RedirectUriRule.IsLoopback(redirect)),
            request.Resource, request.RequestedPermissions, companies, request.ExpiresAt));
    }

    public static async Task<IResult> ApproveAsync(
        string handle, HttpContext http, ConsentService consent, AuthDbContext db, IOpenIddictTokenManager tokens, MembershipReader memberships,
        TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(consent);
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(memberships);
        ArgumentNullException.ThrowIfNull(clock);

        var (request, userId, refusal) = await EnterAsync(handle, http, consent);
        if (refusal is not null)
        {
            return refusal;
        }

        var cancellationToken = http.RequestAborted;

        // 1. The confirmation window of this device's session (spec 0012; Decision 9).
        var read = await SettingsCallers.ReadAsync(http, db, tokens, memberships, clock, cancellationToken);
        if (read.Caller is not { } caller)
        {
            return read.Refusal!;
        }

        if (!caller.Session.IsConfirmedAt(StorableTime.Now(clock)))
        {
            return ApiResults.Error(TenancyErrors.ConfirmationRequired);
        }

        // 2. and 3. The body: a company of the person, and permissions among the requested ones.
        var body = await ReadApprovalAsync(http);
        if (body is null || !Guid.TryParse(body.OrgId, out var companyId))
        {
            return ApiResults.InvalidRequest();
        }

        if (await memberships.ReadInCompanyAsync(userId, companyId, cancellationToken) is null)
        {
            return ApiResults.Error(TenancyErrors.NoMembership);
        }

        var permissions = body.Permissions ?? [];
        if (permissions.Count == 0 || permissions.Distinct(StringComparer.Ordinal).Count() != permissions.Count
            || permissions.Any(p => !request!.RequestedPermissions.Contains(p, StringComparer.Ordinal)))
        {
            return ApiResults.Error(ApiKeyErrors.InvalidPermissions);
        }

        // 4. Under the company lock (M2: either kind), the membership and every permission again (safety rule 1; M11: 403).
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await CompanyLock.AcquireSpaceAsync(db, companyId, cancellationToken)
            || await memberships.ReadInCompanyAsync(userId, companyId, cancellationToken) is not { } tenant)
        {
            return ApiResults.Error(TenancyErrors.NoMembership);
        }

        if (!permissions.All(tenant.Holds))
        {
            return ApiResults.Error(TenancyErrors.PermissionNotHeld);
        }

        var ticket = await consent.DecideAsync(request!, userId, PendingAgentRequest.Approved, companyId, [.. permissions], cancellationToken);
        if (ticket is null)
        {
            return ApiResults.NotFound();
        }

        await transaction.CommitAsync(cancellationToken);
        return ApiResults.Ok(new ConsentRedirect(consent.RedirectTo(request!, ticket)));
    }

    public static async Task<IResult> DenyAsync(string handle, HttpContext http, ConsentService consent, AuthDbContext db, AuditLog audit)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(consent);
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(audit);

        var (request, userId, refusal) = await EnterAsync(handle, http, consent);
        if (refusal is not null)
        {
            return refusal;
        }

        var cancellationToken = http.RequestAborted;
        var client = await db.AgentClients.AsNoTracking().SingleAsync(c => c.ApplicationId == request!.ApplicationId, cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var ticket = await consent.DecideAsync(request!, userId, PendingAgentRequest.Denied, null, null, cancellationToken);
        if (ticket is null)
        {
            return ApiResults.NotFound();
        }

        audit.Stage(new AuditEntry
        {
            Kind = AuditKinds.AgentConsentDenied,
            ActorUserId = userId,
            SubjectUserId = userId,
            Details = new Dictionary<string, object?>
            {
                ["client_id"] = client.ClientId,
                ["client_name"] = client.Name,
                ["resource"] = request!.Resource,
            },
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ApiResults.Ok(new ConsentRedirect(consent.RedirectTo(request, ticket)));
    }

    /// <summary>The checks common to the three calls, in their order: the request (404), the cookie and the account (403).</summary>
    private static async Task<(PendingAgentRequest? Request, Guid UserId, IResult? Refusal)> EnterAsync(
        string handle, HttpContext http, ConsentService consent)
    {
        if (!Guid.TryParse(http.User.FindFirst(Claims.Subject)?.Value, out var userId))
        {
            return (null, default, ApiResults.Error(TenancyErrors.SessionRequired));
        }

        if (await consent.FindAsync(handle, http.RequestAborted) is not { } request)
        {
            return (null, userId, ApiResults.NotFound());
        }

        return await consent.OwnsAsync(http, request, userId, http.RequestAborted)
            ? (request, userId, null)
            : (null, userId, ApiResults.Error(AgentErrors.RequestNotYours));
    }

    private const int MaxApprovalBytes = 8 * 1024;

    private static async Task<ConsentApproval?> ReadApprovalAsync(HttpContext http)
    {
        if (!http.Request.HasJsonContentType() || http.Request.ContentLength is > MaxApprovalBytes)
        {
            return null;
        }

        // Review 1, P2-15: a chunked body has no Content-Length, so the limit is counted while reading too; one byte past it refuses.
        var buffer = new byte[MaxApprovalBytes + 1];
        var read = 0;
        int count;
        while (read < buffer.Length && (count = await http.Request.Body.ReadAsync(buffer.AsMemory(read), http.RequestAborted)) > 0)
        {
            read += count;
        }

        if (read > MaxApprovalBytes)
        {
            return null;
        }

        var options = http.RequestServices.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
        try
        {
            return JsonSerializer.Deserialize<ConsentApproval>(buffer.AsSpan(0, read), options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
```

`JsonOptions` is `Microsoft.AspNetCore.Http.Json.JsonOptions`, the options `ReadFromJsonAsync` used, so the body binds as before (add
`using Microsoft.AspNetCore.Http.Json;`, `using Microsoft.Extensions.Options;`). The approve body is read only after the window check, so a request with a broken body and a closed window answers
`confirmation_required`, which matches key creation. A conflict with the criterion's order (window, membership, permissions, lock) does
not arise: the body is a precondition of steps 2 and 3.

`Program.cs`: `builder.Services.AddScoped<ConsentService>();` and, in the block that maps while the feature is on, `app.MapConsentApi();`.

- [ ] **Step 4: Run them and see them pass**

Run: build; `--filter-class "*AgentConsentApiTests"`, `"*CompanyLockTests"`, `"*OrgKeyCreateTests"` (the window helper is shared, unchanged).
Expected: green. Then `--filter-class "*McpCorsTests"` (Task 8): no CORS on `/auth/oauth/requests/...`.

Teeth:
- `A_second_account_after_the_first_get_is_not_yours` goes red when `OwnsAsync` returns `true` for an already-bound request.
- `A_chunked_body_past_8_KiB_is_invalid_request_and_a_small_one_is_read` goes red when the counted read is replaced by `ReadFromJsonAsync`
  (the 9000-byte chunked body is read and approved).
- `With_another_requests_cookie_the_request_is_not_yours` goes red when the cookie check reads any `auth_ar_*` cookie.
- `A_membership_removed_just_before_the_lock_is_no_membership` goes red when the second `ReadInCompanyAsync` (under the lock) is removed.
- `A_permission_the_person_does_not_hold_is_permission_not_held` goes red when the `tenant.Holds` check is removed.
- `Approve_after_the_window_is_confirmation_required_and_deny_is_not` goes red when the `IsConfirmedAt` check is removed.
- `AcquireSpaceAsync_locks_a_personal_space_and_AcquireAsync_still_does_not` goes red when `AcquireSpaceAsync` calls `AcquireAsync`.

- [ ] **Step 5: Hand back** (the orchestrator commits `feat(mcp): the approval API, bound to one browser and one account, checked under the lock`)

---

### Task 14: Second arrival: the ticket and the code

Criteria 15 and 16, and criterion 13's tabs case. The ticket is consumed by one conditional update. Then, inside one transaction under the
company lock, the membership is read again, the permissions are cut to what the person holds now, and a permanent authorization and its
`AgentGrants` row are created; or the request is denied. Review Focus 4 belongs here.

**Files:**
- Create: `src/Auth.Server/Agents/AgentPrincipal.cs`, `src/Auth.Server/Agents/ConsentIssuer.cs`
- Modify: `src/Auth.Server/Agents/AuthorizeEndpoint.cs` (the second arrival), `src/Auth.Server/Program.cs` (`AddScoped<ConsentIssuer>()`),
  `tests/Auth.IntegrationTests/Infrastructure/AgentTestBase.cs` (`ApprovedAsync`, `FollowAsync`, `CodeAsync`, `DeleteCompanyAsync`)
- Test: `tests/Auth.IntegrationTests/AgentCodeFlowTests.cs`, `tests/Auth.IntegrationTests/AgentConsentRaceTests.cs`,
  `tests/Auth.IntegrationTests/BindingCookieCapTests.cs` (two tests added)

**Interfaces:**
- Consumes: `ConsentService` (Task 13), `AgentAuthorizationErrorRedirect.MarkDecision` (Task 11), `CompanyLock.AcquireSpaceAsync`,
  `MembershipReader.ReadInCompanyAsync`, `AgentClaims` (Task 6), `AuditLog`.
- Produces:
  - `AgentPrincipal.Create(AgentPrincipalValues values)`: the one builder of an agent principal (`sub`, `org_id`, `org_kind`, `roles` `[]`,
    `permissions`, `scope`, `client_id`, `grant_id`; destinations access and refresh token; presenter; resource; authorization id).
    `record AgentPrincipalValues(Guid UserId, Guid CompanyId, CompanyKind Kind, IReadOnlyList<string> Permissions, string ClientId,
    Guid GrantId, string Resource, string AuthorizationId)`. Task 15 and 16 build every token principal with it.
  - `ConsentIssuer.IssueAsync(PendingAgentRequest request, CancellationToken)` returns `ConsentIssue(ClaimsPrincipal? Principal)`: a
    principal to sign in, or null for `access_denied`. `AgentGrantDefaults.Lifetime` (90 days), `AgentGrantDefaults.RefreshSlide` (14 days),
    `AgentGrantDefaults.UnredeemedLifetime` (1 day, used by Task 17).
  - Tests: `AgentTestBase.ApprovedAsync(SessionApi.Session session, Guid company, AuthorizeQuery? query = null, params string[] permissions)`
    returns `Approved(Started Started, string RedirectTo)`; `FollowAsync(string redirectTo, AgentBrowser? browser = null)` (the second
    arrival, sent to the path and query of `redirect_to`); `CodeAsync(...)` returns `Coded(Started Started, string Code, Guid Company)`;
    `AgentFlows.ClientAnswerOf(HttpResponseMessage, string redirectUri)` returns the query of a `302` to the client.

- [ ] **Step 1: Probe OpenIddict (To verify: `iss` in the authorization response; the redirect URI check at the token endpoint)**

Write `A_code_reaches_the_client_with_state_and_iss` first and run it after Step 3's code. It asserts `iss` equals the issuer. If 7.7.1 does
not send `iss`, stop and report (the spec then asks for a handler; that is a scope change for the orchestrator). Read
`OpenIddictServerHandlers.Discovery` for `authorization_response_iss_parameter_supported` and note in the hand-back whether Task 5's
metadata already writes it.

- [ ] **Step 2: Write the failing tests**

`AgentFlows`, add:

```csharp
    /// <summary>Asserts a 302 to the client's redirect URI and returns its query.</summary>
    public static Dictionary<string, StringValues> ClientAnswerOf(HttpResponseMessage response, string redirectUri)
    {
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        var location = response.Headers.Location!.OriginalString;
        Assert.StartsWith(redirectUri + "?", location, StringComparison.Ordinal);
        return QueryHelpers.ParseQuery(new Uri(location).Query);
    }
```

`AgentTestBase`, add:

```csharp
    public sealed record Approved(Started Started, string RedirectTo);

    public sealed record Coded(Started Started, string Code, Guid Company);

    protected async Task<Approved> ApprovedAsync(SessionApi.Session session, Guid company, AuthorizeQuery? query = null, params string[] permissions)
    {
        var started = await StartAsync(query);
        using var response = await ApproveAsync(session, started, company, permissions);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return new Approved(started, body.GetProperty("redirect_to").GetString()!);
    }

    /// <summary>The browser loads redirect_to: the issuer's host is not the test server's, so its path and query are sent.</summary>
    protected Task<HttpResponseMessage> FollowAsync(string redirectTo, AgentBrowser? browser = null) =>
        AuthorizeRawAsync(AgentFlows.PathAndQuery(redirectTo), browser);

    protected async Task<Coded> CodeAsync(SessionApi.Session session, Guid company, AuthorizeQuery? query = null, params string[] permissions)
    {
        var approved = await ApprovedAsync(session, company, query, permissions);
        using var response = await FollowAsync(approved.RedirectTo);
        var answer = AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri);
        return new Coded(approved.Started, answer["code"].ToString(), company);
    }
```

`tests/Auth.IntegrationTests/AgentCodeFlowTests.cs`:

```csharp
using System.Net;
using System.Net.Http.Json;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 15: the second arrival.</summary>
public sealed class AgentCodeFlowTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task A_code_reaches_the_client_with_state_and_iss()
    {
        var (company, userId, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);

        using var response = await FollowAsync(approved.RedirectTo);

        var answer = AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri);
        Assert.False(string.IsNullOrEmpty(answer["code"]));
        Assert.Equal("state-1", answer["state"].ToString());
        Assert.Equal("http://localhost:8080/auth", answer["iss"].ToString().TrimEnd('/'));
        Assert.Empty(Browser.BindingCookies);
        var grant = await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken));
        Assert.Equal(userId, grant.UserId);
        Assert.Equal(company, grant.CompanyId);
        Assert.Equal(["reports:read"], grant.Permissions);
        Assert.Equal(AuthAppFactory.McpResource, grant.Resource);
        Assert.Null(grant.FirstUsedAt);
        Assert.Equal(Clock.GetUtcNow().AddDays(90), grant.ExpiresAt, TimeSpan.FromSeconds(1));
        var granted = await SingleAsync("agent.consent_granted");
        Assert.Equal(userId, granted.ActorUserId);
        Assert.Equal(company, granted.OrgId);
        Assert.Contains(grant.Id.ToString(), granted.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_authorization_is_permanent_and_the_grant_points_at_it()
    {
        var (company, _, session) = await PersonAsync();
        await CodeAsync(session, company);

        var grant = await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken));
        var authorization = await InDbAsync(db => db.Set<OpenIddict.EntityFrameworkCore.Models.OpenIddictEntityFrameworkCoreAuthorization>()
            .AsNoTracking().SingleAsync(a => a.Id == grant.AuthorizationId, TestContext.Current.CancellationToken));
        Assert.Equal("permanent", authorization.Type);
        Assert.Equal("valid", authorization.Status);
    }

    [Fact]
    public async Task A_second_use_of_the_ticket_is_invalid_request_and_issues_nothing()
    {
        var (company, _, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);
        var copy = new AgentBrowser();
        foreach (var (name, value) in Browser.Cookies)
        {
            copy.Set(name, value, "/auth/oauth");
        }

        using var first = await FollowAsync(approved.RedirectTo);
        using var second = await FollowAsync(approved.RedirectTo, copy);

        AgentFlows.ClientAnswerOf(first, approved.Started.Query.RedirectUri);
        Assert.Equal("invalid_request", AgentFlows.ConsentErrorOf(second));
        Assert.Equal(1, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_ticket_used_after_two_minutes_is_invalid_request()
    {
        var (company, _, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);
        Clock.Advance(TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(1));

        using var response = await FollowAsync(approved.RedirectTo);

        Assert.Equal("invalid_request", AgentFlows.ConsentErrorOf(response));
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_ticket_used_without_the_cookie_is_invalid_request()
    {
        var (company, _, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);

        using var response = await FollowAsync(approved.RedirectTo, new AgentBrowser());

        Assert.Equal("invalid_request", AgentFlows.ConsentErrorOf(response));
    }

    public static TheoryData<string> Changes => ["redirect_uri", "state", "scope", "code_challenge", "resource", "extra_state"];

    [Theory]
    [MemberData(nameof(Changes))]
    public async Task A_ticket_used_with_any_parameter_changed_is_invalid_request(string change)
    {
        var (company, _, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);
        var url = approved.RedirectTo;
        var redirect = change switch
        {
            "redirect_uri" => ChangeParameter(url, "redirect_uri", approved.Started.Query.RedirectUri.Replace("33418", "33419", StringComparison.Ordinal)),
            "state" => ChangeParameter(url, "state", "state-2"),
            "scope" => ChangeParameter(url, "scope", "reports:read reports:approve openid"),
            "code_challenge" => ChangeParameter(url, "code_challenge", AgentFlows.ChallengeOf("x")),
            "resource" => ChangeParameter(url, "resource", "HTTP://LOCALHOST:8080/mcp"),
            "extra_state" => QueryHelpers.AddQueryString(url, "state", "state-1"),
            _ => throw new ArgumentOutOfRangeException(nameof(change), change, null),
        };
        Assert.NotEqual(url, redirect);

        using var response = await FollowAsync(redirect);

        Assert.Equal("invalid_request", AgentFlows.ConsentErrorOf(response));
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_ticket_rebuilt_with_nothing_changed_still_ends_with_a_code()
    {
        // The control of the theory above: ChangeParameter itself changes nothing that SameAs compares.
        var (company, _, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);
        var state = QueryHelpers.ParseQuery(new Uri(approved.RedirectTo).Query)["state"].ToString();

        using var response = await FollowAsync(ChangeParameter(approved.RedirectTo, "state", state));

        Assert.False(string.IsNullOrEmpty(AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri)["code"]));
    }

    /// <summary><paramref name="url"/> with one query parameter set to <paramref name="value"/> in its place (added at the end when absent).</summary>
    private static string ChangeParameter(string url, string name, string value)
    {
        var question = url.IndexOf('?', StringComparison.Ordinal);
        var query = QueryHelpers.ParseQuery(question < 0 ? "" : url[question..]);
        var pairs = query
            .SelectMany(p => p.Key == name
                ? [KeyValuePair.Create(p.Key, (string?)value)]
                : p.Value.Select(v => KeyValuePair.Create(p.Key, v)))
            .ToList();
        if (!query.ContainsKey(name))
        {
            pairs.Add(KeyValuePair.Create(name, (string?)value));
        }

        return QueryHelpers.AddQueryString(question < 0 ? url : url[..question], pairs);
    }

    [Fact]
    public async Task A_denial_ends_at_the_client_with_access_denied_state_and_iss()
    {
        var (_, _, session) = await PersonAsync();
        var started = await StartAsync();
        using var denied = await DenyAsync(session, started);
        var redirect = (await denied.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(TestContext.Current.CancellationToken))
            .GetProperty("redirect_to").GetString()!;

        using var response = await FollowAsync(redirect);

        var answer = AgentFlows.ClientAnswerOf(response, started.Query.RedirectUri);
        Assert.Equal("access_denied", answer["error"].ToString());
        Assert.Equal("state-1", answer["state"].ToString());
        Assert.False(string.IsNullOrEmpty(answer["iss"]));
        Assert.False(answer.ContainsKey("code"));
        Assert.Empty(Browser.BindingCookies);
    }

    [Fact]
    public async Task A_membership_removed_after_approval_ends_in_access_denied()
    {
        var (company, userId, session) = await PersonAsync("member@acme.test", "reports:read");
        var approved = await ApprovedAsync(session, company);
        await InDbAsync(db => db.Memberships.Where(m => m.CompanyId == company && m.UserId == userId)
            .ExecuteDeleteAsync(TestContext.Current.CancellationToken));

        using var response = await FollowAsync(approved.RedirectTo);

        Assert.Equal("access_denied", AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri)["error"].ToString());
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_company_deleted_before_the_ticket_ends_in_access_denied()
    {
        var (company, _, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);
        await DeleteCompanyAsync(company);

        using var response = await FollowAsync(approved.RedirectTo);

        Assert.Equal("access_denied", AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri)["error"].ToString());
    }

    [Fact]
    public async Task A_client_blocked_after_approval_is_invalid_client_at_the_consent_url()
    {
        var (company, _, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);
        await InDbAsync(db => db.AgentClients.ExecuteUpdateAsync(s => s.SetProperty(c => c.BlockedAt, Clock.GetUtcNow()),
            TestContext.Current.CancellationToken));

        using var response = await FollowAsync(approved.RedirectTo);

        // The client check of Task 11 runs first, so a blocked client never reaches the client's redirect URI.
        Assert.Equal("invalid_client", AgentFlows.ConsentErrorOf(response));
    }
}
```

`DeleteCompanyAsync(Guid)` is added to `AgentTestBase` here. It deletes the company's rows under the company's row lock with the existing
helper `HeldLock.DeleteCompanyAsync` (`tests/Auth.IntegrationTests/Infrastructure/HeldLock.cs:174`, an instance method of `HeldLock`), the
way `OrgKeyRaceTests` uses it:

```csharp
    /// <summary>Deletes a company's memberships, roles and row in one transaction that holds the company's lock.</summary>
    protected async Task DeleteCompanyAsync(Guid company)
    {
        await using var held = await HeldLock.CompanyAsync(Factory, company);
        await held.DeleteCompanyAsync(company);
        await held.ReleaseAsync();
    }
```

The spec does not say what a blocked client gets at the second arrival; Task 11's resolver refuses it before the endpoint, which is the
consent URL with `invalid_client`. That is safe (no answer reaches the client). Note it in the hand-back.

`tests/Auth.IntegrationTests/AgentConsentRaceTests.cs`:

```csharp
using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 16: a demotion between approval and the ticket's use.</summary>
public sealed class AgentConsentRaceTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task A_demotion_after_approval_issues_the_remaining_permissions()
    {
        var (company, userId, session) = await PersonAsync("member@acme.test", "reports:read", "reports:approve");
        var approved = await ApprovedAsync(session, company, null, "reports:read", "reports:approve");
        await SetMemberRoleAsync(userId, await AddRoleAsync(company, "Readers", "reports:read"));

        using var response = await FollowAsync(approved.RedirectTo);

        AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri);
        Assert.Equal(["reports:read"], (await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken))).Permissions);
    }

    [Fact]
    public async Task A_demotion_to_none_of_them_ends_in_access_denied()
    {
        var (company, userId, session) = await PersonAsync("member@acme.test", "reports:read");
        var approved = await ApprovedAsync(session, company);
        await SetMemberRoleAsync(userId, await AddRoleAsync(company, "Nothing", "templates:manage"));

        using var response = await FollowAsync(approved.RedirectTo);

        Assert.Equal("access_denied", AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri)["error"].ToString());
    }

    [Fact]
    public async Task A_demotion_committed_while_the_issuance_waits_for_the_lock_is_seen()
    {
        var (company, userId, session) = await PersonAsync("member@acme.test", "reports:read", "reports:approve");
        var approved = await ApprovedAsync(session, company, null, "reports:read", "reports:approve");
        var readers = await AddRoleAsync(company, "Readers", "reports:read");
        var (db, transaction) = await HoldCompanyLockAsync(company);

        var following = FollowAsync(approved.RedirectTo);
        await WaitForLockWaitAsync(following);
        await db.Memberships.Where(m => m.CompanyId == company && m.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.RoleId, readers), TestContext.Current.CancellationToken);
        await transaction.CommitAsync(TestContext.Current.CancellationToken);
        await transaction.DisposeAsync();

        using var response = await following;
        AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri);
        Assert.Equal(["reports:read"], (await InDbAsync(db2 => db2.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken))).Permissions);
    }
}
```

(`Membership.RoleId` is the role column; use the real name.) `BindingCookieCapTests`, add:

```csharp
    [Fact]
    public async Task A_request_approved_in_one_tab_still_ends_with_a_code_after_a_new_one_starts()
    {
        var (company, _, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);

        await StartAsync(Query(approved.Started.ClientId));
        using var response = await FollowAsync(approved.RedirectTo);

        Assert.False(string.IsNullOrEmpty(AgentFlows.ClientAnswerOf(response, approved.Started.Query.RedirectUri)["code"]));
    }

    [Fact]
    public async Task The_cookie_of_a_consumed_ticket_is_deleted_by_the_next_request()
    {
        var (company, _, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);
        var stale = BindingCookies.NameOf(approved.Started.Label);
        var value = Browser.Cookies[stale];
        using (await FollowAsync(approved.RedirectTo))
        {
        }

        Browser.Set(stale, value, "/auth/oauth");   // a browser that kept it
        var fresh = await StartAsync(Query(approved.Started.ClientId));

        Assert.Equal([BindingCookies.NameOf(fresh.Label)], Browser.BindingCookies);
    }
```

- [ ] **Step 3: Run them and see them fail**

Run: build; `--filter-class "*AgentCodeFlowTests"`. Expected: red; every follow answers `?error=invalid_request` (Task 12's placeholder).

- [ ] **Step 4: Write the code**

`src/Auth.Server/Agents/AgentPrincipal.cs`:

```csharp
using System.Security.Claims;
using System.Text.Json;
using Auth.Infrastructure.Persistence;
using Auth.Server.Tenancy;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Auth.Server.Agents;

public sealed record AgentPrincipalValues(
    Guid UserId, Guid CompanyId, CompanyKind Kind, IReadOnlyList<string> Permissions, string ClientId, Guid GrantId, string Resource,
    string AuthorizationId);

/// <summary>
/// Spec 0023 → The agent principal: the only builder of the principal of an agent's code and tokens. It never starts from a person's
/// principal, so it carries no session_* claim; it has the client as presenter and the grant's resource as its only resource, and it carries
/// the grant's authorization, so OpenIddict makes no ad-hoc one.
/// </summary>
public static class AgentPrincipal
{
    public static ClaimsPrincipal Create(AgentPrincipalValues values)
    {
        ArgumentNullException.ThrowIfNull(values);

        var identity = new ClaimsIdentity(TokenValidationParameters.DefaultAuthenticationType, Claims.Name, Claims.Role);
        identity.SetClaim(Claims.Subject, values.UserId.ToString())
            .SetClaim(TenantClaims.OrgId, values.CompanyId.ToString())
            .SetClaim(TenantClaims.OrgKind, values.Kind == CompanyKind.Personal ? "personal" : "organization")
            .SetClaim(AgentClaims.ClientId, values.ClientId)
            .SetClaim(AgentClaims.GrantId, values.GrantId.ToString())
            .SetClaim(AgentClaims.Scope, string.Join(' ', values.Permissions));
        identity.AddClaim(new Claim(TenantClaims.Roles, "[]", JsonClaimValueTypes.JsonArray));
        identity.AddClaim(new Claim(TenantClaims.Permissions, JsonSerializer.Serialize(values.Permissions), JsonClaimValueTypes.JsonArray));

        var principal = new ClaimsPrincipal(identity);
        principal.SetPresenters(values.ClientId)
            .SetResources(values.Resource)
            .SetAudiences(values.Resource)
            .SetAuthorizationId(values.AuthorizationId)
            .SetDestinations(_ => [Destinations.AccessToken]);
        return principal;
    }
}
```

Check `TenantClaims` for the exact names of `org_id`, `org_kind`, `roles` and `permissions`, and how `AccessTokens.ContractClaims` writes
`roles` and `permissions` as JSON arrays (copy that way; `JsonClaimValueTypes` is in `Microsoft.IdentityModel.JsonWebTokens`). A refresh
token keeps every claim of the principal; `SetDestinations` decides only what enters the access token. Probe (To verify: the `scope`
claim): Task 15's `AgentTokenClaimsTests` asserts `scope` is one space-separated string in the JWT. If OpenIddict writes its own `scope` as
an array (from `SetScopes`), this principal sets no OpenIddict scopes, so only this claim is written; if a second `scope` appears, stop and
report. `SetAudiences` is set as well as `SetResources` because 7.7.1 takes `aud` from the audiences of the access token principal; Task
15's claims test pins `aud` to one string.

`src/Auth.Server/Agents/ConsentIssuer.cs`:

```csharp
using System.Security.Claims;
using Auth.Infrastructure.Persistence;
using Auth.Server.Audit;
using Auth.Server.Email;
using Auth.Server.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;

namespace Auth.Server.Agents;

public static class AgentGrantDefaults
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(90);
    public static readonly TimeSpan RefreshSlide = TimeSpan.FromDays(14);
    public static readonly TimeSpan UnredeemedLifetime = TimeSpan.FromDays(1);
}

public sealed record ConsentIssue(ClaimsPrincipal? Principal);

/// <summary>
/// Spec 0023 → Authorization endpoint, step 3, Approved: inside the caller's transaction, under the company lock, the person, the client
/// and the membership again; the approved permissions the person still holds; a permanent authorization, its AgentGrants row and the
/// agent.consent_granted row. A principal to sign in, or no principal for the access_denied of a denial.
/// </summary>
public sealed class ConsentIssuer(
    AuthDbContext db, MembershipReader memberships, ManifestHolder manifest, IOpenIddictAuthorizationManager authorizations, AuditLog audit,
    TimeProvider clock)
{
    public async Task<ConsentIssue> IssueAsync(PendingAgentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request is not { UserId: { } userId, CompanyId: { } companyId, ApprovedPermissions: { } approved })
        {
            return new ConsentIssue(null);
        }

        if (!await CompanyLock.AcquireSpaceAsync(db, companyId, cancellationToken))
        {
            return new ConsentIssue(null);   // the company is gone (Review Focus 4)
        }

        var person = await db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new { u.Email, u.SecurityStamp }).SingleOrDefaultAsync(cancellationToken);
        var client = await db.AgentClients.AsNoTracking().SingleOrDefaultAsync(c => c.ApplicationId == request.ApplicationId, cancellationToken);
        var tenant = await memberships.ReadInCompanyAsync(userId, companyId, cancellationToken);
        if (person is null || client is null || client.BlockedAt is not null || tenant is null)
        {
            return new ConsentIssue(null);
        }

        var product = AgentScopes.ProductPermissions(manifest.Current);
        var granted = approved.Where(p => tenant.Holds(p) && product.Contains(p, StringComparer.Ordinal)).ToArray();
        if (granted.Length == 0)
        {
            return new ConsentIssue(null);
        }

        var now = StorableTime.Now(clock);
        var authorization = await authorizations.CreateAsync(
            new OpenIddictAuthorizationDescriptor
            {
                ApplicationId = request.ApplicationId,
                CreationDate = now,
                Status = OpenIddictConstants.Statuses.Valid,
                Subject = userId.ToString(),
                Type = OpenIddictConstants.AuthorizationTypes.Permanent,
            },
            cancellationToken);
        var authorizationId = await authorizations.GetIdAsync(authorization, cancellationToken)
            ?? throw new InvalidOperationException("The authorization of a grant has no id.");

        var grant = new AgentGrant
        {
            Id = Guid.CreateVersion7(),
            AuthorizationId = authorizationId,
            UserId = userId,
            CompanyId = companyId,
            MembershipJoinedAt = tenant.JoinedAt,
            ApplicationId = request.ApplicationId,
            Resource = request.Resource,
            Permissions = granted,
            SecurityStamp = person.SecurityStamp ?? "",
            CreatedAt = now,
            ExpiresAt = now + AgentGrantDefaults.Lifetime,
            RefreshExpiresAt = now + AgentGrantDefaults.RefreshSlide,
        };
        db.AgentGrants.Add(grant);
        audit.Stage(
            new AuditEntry
            {
                Kind = AuditKinds.AgentConsentGranted,
                SubjectUserId = userId,
                SubjectEmail = person.Email,
                OrgId = companyId,
                OrgName = tenant.CompanyName,
                Details = new Dictionary<string, object?>
                {
                    ["grant_id"] = grant.Id,
                    ["client_id"] = client.ClientId,
                    ["client_name"] = client.Name,
                    ["method"] = client.Method,
                    ["resource"] = request.Resource,
                    ["permissions"] = granted,
                },
            },
            Actor.Of(tenant));
        await db.SaveChangesAsync(cancellationToken);

        return new ConsentIssue(AgentPrincipal.Create(new AgentPrincipalValues(
            userId, companyId, tenant.Kind, granted, client.ClientId, grant.Id, request.Resource, authorizationId)));
    }
}
```

The grant is created with `RefreshExpiresAt = now + 14 days` and `FirstUsedAt = null`; the partial unique index ignores it until its
code is redeemed (Task 15). `IOpenIddictAuthorizationManager.CreateAsync` saves through the request's `AuthDbContext`, inside the open
transaction, as `AtomicSignInResult.OpenSessionAsync` relies on. `Actor.Of(tenant)` fills the actor columns; check its signature.

`AuthorizeEndpoint`, replace the Task 12 placeholder line with `return await SecondArrivalAsync(http, db, feature, environment, clock);`
and add:

```csharp
    /// <summary>
    /// Step 3. The ticket is consumed by one conditional update before anything else, so a second use finds nothing. Every failure is
    /// invalid_request to the consent URL. The cookie is deleted in both answers of a decision.
    /// </summary>
    private static async Task<IResult> SecondArrivalAsync(
        HttpContext http, AuthDbContext db, McpFeature feature, IWebHostEnvironment environment, TimeProvider clock)
    {
        var query = http.Request.Query;
        var cancellationToken = http.RequestAborted;
        var now = StorableTime.Now(clock);
        var hash = AgentSecrets.Hash(query[AuthorizeParameters.Approval].ToString());
        var request = await db.PendingAgentRequests.AsNoTracking()
            .SingleOrDefaultAsync(r => r.TicketHash == hash && r.Decision != null && r.ConsumedAt == null && r.TicketExpiresAt > now, cancellationToken);
        if (request is null
            || !BindingCookies.IsOwnedBy(http.Request, request)
            || !AuthorizeParameters.SameAs(request.Parameters, query))
        {
            return ConsentError(http, feature, AgentErrors.InvalidRequest);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var consumed = await db.PendingAgentRequests
            .Where(r => r.Id == request.Id && r.ConsumedAt == null && r.TicketExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.ConsumedAt, now), cancellationToken);
        if (consumed != 1)
        {
            return ConsentError(http, feature, AgentErrors.InvalidRequest);
        }

        BindingCookies.Delete(http.Response, request.CookieLabel, environment.IsDevelopment());
        AgentAuthorizationErrorRedirect.MarkDecision(http);
        var issue = request.Decision == PendingAgentRequest.Approved
            ? await http.RequestServices.GetRequiredService<ConsentIssuer>().IssueAsync(request, cancellationToken)
            : new ConsentIssue(null);
        await transaction.CommitAsync(cancellationToken);

        if (issue.Principal is null)
        {
            return Results.Forbid(
                new AuthenticationProperties(new Dictionary<string, string?>
                {
                    [OpenIddictServerAspNetCoreConstants.Properties.Error] = OpenIddictConstants.Errors.AccessDenied,
                    [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = "The person did not authorize this agent.",
                }),
                [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
        }

        return Results.SignIn(issue.Principal, null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }
```

(Usings to add: `Microsoft.AspNetCore.Authentication`, `Microsoft.EntityFrameworkCore`, `OpenIddict.Abstractions`,
`OpenIddict.Server.AspNetCore`.) The transaction commits before the sign-in: the code is a reference to the authorization, and
OpenIddict's code entry is written by its own save after the commit. If that save fails, the person sees a `500`, the ticket is spent,
and the grant (unredeemed) is removed by the pruner after a day; the agent starts again. This is the spec's rule for an unredeemed grant
(Decision 22) and costs no security. A failure inside the transaction rolls back the consumption too, so the ticket can be used again within
its 2 minutes.

Lock order (To verify: lock order): the issuance takes the company row (`AcquireSpaceAsync`), then reads the membership and the account
without locks, then writes the authorization and the grant. Member removal and company deletion take the company lock first too. No cycle.

`Program.cs`: `builder.Services.AddScoped<ConsentIssuer>();`.

- [ ] **Step 5: Run them and see them pass**

Run: build; `--filter-class "*AgentCodeFlowTests"`, `"*AgentConsentRaceTests"`, `"*BindingCookieCapTests"`, `"*AuthorizeEndpointTests"`,
`"*AuthorizeErrorRedirectTests"`, `"*AgentConsentApiTests"`. Expected: green.

Teeth:
- `A_second_use_of_the_ticket_is_invalid_request_and_issues_nothing` goes red when the `ConsumedAt == null` condition of the update is removed.
- `A_ticket_used_with_any_parameter_changed_is_invalid_request("state")` goes red when `SameAs` is not called.
- `A_ticket_used_without_the_cookie_is_invalid_request` goes red when the cookie check is removed.
- `A_demotion_committed_while_the_issuance_waits_for_the_lock_is_seen` goes red when the membership is read before `AcquireSpaceAsync`.
- `A_company_deleted_before_the_ticket_ends_in_access_denied` goes red (a `500`) when `IssueAsync` uses `CompanyLock.AcquireAsync` and
  throws on `false`.
- `A_denial_ends_at_the_client_with_access_denied_state_and_iss` goes red when `MarkDecision` is not called (the denial then goes to the
  consent URL).

- [ ] **Step 6: Hand back** (the orchestrator commits `feat(mcp): second arrival, the ticket and the code under the company lock`)

---

### Task 15: The token endpoint: atomic code redemption (security)

Criteria 17 and 18, and criterion 23's replacement cases. Negative tests first. The form handler claims `/auth/oauth/token` only. The
endpoint runs the grant check and OpenIddict's own saves in one transaction, in the lock order of the spec, and answers only after the
commit. Review Focus 3 belongs here.

**Files:**
- Create: `src/Auth.Server/Agents/OAuthFormRequestHandler.cs`, `AgentTokenClientCheck.cs`, `AgentTokenScopeHandler.cs`, `AgentTokenEndpoint.cs`,
  `AgentSignInResult.cs`, `AgentGrantCheck.cs`, `AgentGrantRevoker.cs` (moved here from Task 17, which extends it: a final cause found by the
  check revokes the grant)
- Modify: `src/Auth.Server/Agents/AgentClientStore.cs` (`IsBlockedAsync`)
- Modify: `src/Auth.Server/Tokens/OpenIddictSetup.cs` (`AddEventHandler` for `OAuthFormRequestHandler`, `AgentTokenClientCheck` and
  `AgentTokenScopeHandler`), `tests/Auth.IntegrationTests/ErrorCatalogTests.cs` (one doc comment only), `src/Auth.Server/Program.cs`
  (map `POST /auth/oauth/token` while on; `AddScoped<AgentGrantCheck>()`, `AddScoped<AgentGrantRevoker>()`),
  `tests/Auth.IntegrationTests/Infrastructure/AgentTestBase.cs` (token helpers), `AgentConsentApiTests.cs` (the agent-token case)
- Create (tests): `tests/Auth.IntegrationTests/Infrastructure/StatementFault.cs`, `Infrastructure/StatementPause.cs`,
  `AgentTokenEndpointTests.cs`, `AgentTokenAtomicityTests.cs`, `AgentTokenClaimsTests.cs`, `AgentGrantReplacementTests.cs`,
  `AgentCodeRedemptionChecksTests.cs`

**Interfaces:**
- Consumes: `AgentPrincipal.Create` and `AgentGrantDefaults` (Task 14), `SpaceLocks.HoldAsync`, `SessionSpace`, `SessionCompany.MicrosOf`,
  `AtomicSignInResult.AccountExistsAsync` (internal static), `RefreshEndpoint.InvalidGrant()` (internal), `AgentClientStore.TouchAsync`
  (Task 12), `ResourceUris.Normalize` and `Match`, `McpTokenSwitch` (Task 4, order `JsonLoginRequestHandler.Descriptor.Order - 100`).
- Produces:
  - `OAuthFormRequestHandler` (`Descriptor`, order `JsonLoginRequestHandler.Descriptor.Order - 50`), `MaxBodyBytes = 8192`.
  - `AgentTokenScopeHandler` (`Descriptor`, `ProcessSignInContext`, order `OpenIddictServerHandlers.AttachSignInParameters.Descriptor.Order
    + 1_000`): writes the answer's `scope` member from the issued principal's `scope` claim, on `/auth/oauth/token` only.
  - `AgentGrantCheck.RunAsync(Guid grantId, string? authorizationId, bool firstRedemption, CancellationToken)` returns
    `GrantCheck(AgentGrant? Grant, AgentClient? Client, TenantContext? Tenant, string[] Permissions, string? FinalReason)` with `Passed`.
    It runs inside the caller's transaction and takes the locks.
  - `AgentGrantRevoker.RevokeAsync(Guid grantId, string reason, Guid? actorUserId, bool audited, CancellationToken)` returns `bool`
    (false when the grant was already revoked). It sets `RevokedAt` and the reason by one conditional update, revokes the authorization and
    its tokens, and stages `agent.grant_revoked` when `audited`. The caller saves and commits.
  - `AgentGrantRevoker.ReplaceOlderAsync(AgentGrant grant, CancellationToken)`: Decision 22.
  - `AgentTokenEndpoint.HandleAsync`, `AgentTokenEndpoint.InvalidGrant(string description)`.
  - `AgentSignInResult(ClaimsPrincipal tokenPrincipal, Guid grantId, bool firstRedemption, IReadOnlyList<string>? narrowedTo)`.
  - Tests: `AgentTestBase.TokenAsync(IReadOnlyDictionary<string, string> form)`, `CodeForm(Coded coded)` (a mutable copy of the right form),
    `TokensAsync(Coded coded)` returns `AgentTokens(string AccessToken, string RefreshToken, Guid GrantId)`, `RefreshAsync(string refreshToken,
    string clientId, string? resource = null, string? scope = null)`, `AgentFlows.ErrorOf(HttpResponseMessage)` (the OAuth `error`),
    `StatementFault(string fragment)` (`Armed`, `Fired`), `StatementPause(string fragment)` (`Arm()`, `Reached`, `Release()`).

- [ ] **Step 1: Probe OpenIddict (To verify: code redemption with anonymous clients on; the redirect URI check at the token endpoint;
  `grant_id` in refresh tokens; the handler order and path filters; Basic authentication)**

Write `A_code_with_another_clients_id_is_invalid_grant_or_invalid_client`, `A_loopback_redirect_uri_with_another_port_is_invalid_grant`
and `Client_id_only_in_a_basic_header_is_invalid_client` first, and run them after Step 4. They pin the codes 7.7.1 returns. If
OpenIddict accepts a code with another presenter, or a redirect URI that differs in its port, stop and report: those are the two checks
the spec relies on OpenIddict for. Read `OpenIddictServerHandlers.Exchange` for the presenter and redirect URI checks and name the
handlers in the hand-back. Check `RefreshTokenIssuanceHandler` and `AccessTokenClaimFilter` against `/auth/oauth/token`: the first must not
override the lifetime this task sets (if it does, it gets a path filter, say so), the second must strip `oi_au_id` here too.

Pin two more answers in this step:
- The `scope` member. OpenIddict writes `scope` into a token answer only from the principal's OpenIddict scopes
  (`RefreshTokenIssuanceHandler`'s summary), and an agent principal sets none (Task 14). Run
  `The_right_form_answers_the_token_shape_with_no_cookie` once before `AgentTokenScopeHandler` is registered: it must be red on the member
  list (no `scope`). If it is green without the handler, OpenIddict writes the member itself: leave the handler out, keep both scope tests
  and say so in the hand-back.
- The status of `invalid_client`. RFC 6749 section 5.2 allows `401`, and OpenIddict's ASP.NET Core host maps `invalid_client` to `401`
  (`OpenIddictServerAspNetCoreHandlers.AttachHttpResponseCode`). The `Broken` row and the two `invalid_client` facts pin `401`. If 7.7.1
  answers another status, pin the status it answers and list it in the hand-back; never change the code.

- [ ] **Step 2: Write the failing tests**

`tests/Auth.IntegrationTests/Infrastructure/StatementFault.cs`:

```csharp
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>Throws on the first statement that contains <paramref name="fragment"/> while armed, then disarms itself.</summary>
internal sealed class StatementFault(string fragment) : DbCommandInterceptor
{
    public bool Armed { get; set; }

    public bool Fired { get; private set; }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Fail(command);
        return ValueTask.FromResult(result);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Fail(command);
        return ValueTask.FromResult(result);
    }

    private void Fail(DbCommand command)
    {
        if (Armed && command.CommandText.Contains(fragment, StringComparison.Ordinal))
        {
            Armed = false;
            Fired = true;
            throw new InvalidOperationException("injected failure, for the test");
        }
    }
}
```

`tests/Auth.IntegrationTests/Infrastructure/StatementPause.cs` (a hook in the request's own database path, so a race test decides the
order of two requests instead of hoping for it):

```csharp
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>
/// Holds the first statement that contains <paramref name="fragment"/> after <see cref="Arm"/> until <see cref="Release"/>, then disarms
/// itself. The held request keeps its transaction and its locks open while it waits. Both waits give up after ten seconds, so a test that
/// never reaches the statement, or never releases it, fails instead of hanging.
/// </summary>
internal sealed class StatementPause(string fragment) : DbCommandInterceptor
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _armed;

    /// <summary>Completes when a request is held at the statement.</summary>
    public Task Reached => _reached.Task.WaitAsync(Patience, TestContext.Current.CancellationToken);

    public void Arm() => Volatile.Write(ref _armed, 1);

    public void Release() => _released.TrySetResult();

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        await HoldAsync(command, cancellationToken);
        return result;
    }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        await HoldAsync(command, cancellationToken);
        return result;
    }

    private async Task HoldAsync(DbCommand command, CancellationToken cancellationToken)
    {
        if (command.CommandText.Contains(fragment, StringComparison.Ordinal) && Interlocked.CompareExchange(ref _armed, 0, 1) == 1)
        {
            _reached.TrySetResult();
            await _released.Task.WaitAsync(Patience, cancellationToken);
        }
    }
}
```

`AgentFlows`, add:

```csharp
    public static string ErrorOf(HttpResponseMessage response)
    {
        var body = response.Content.ReadFromJsonAsync<JsonElement>().GetAwaiter().GetResult();
        return body.GetProperty("error").GetString()!;
    }
```

`AgentTestBase`, add:

```csharp
    public sealed record AgentTokens(string AccessToken, string RefreshToken, Guid GrantId);

    protected async Task<HttpResponseMessage> TokenAsync(IReadOnlyDictionary<string, string> form)
    {
        using var content = new FormUrlEncodedContent(form);
        return await Agent.PostAsync(McpPaths.Token, content, TestContext.Current.CancellationToken);
    }

    protected static Dictionary<string, string> CodeForm(Coded coded) => new(StringComparer.Ordinal)
    {
        ["grant_type"] = "authorization_code",
        ["code"] = coded.Code,
        ["code_verifier"] = coded.Started.Query.Verifier!,
        ["redirect_uri"] = coded.Started.Query.RedirectUri,
        ["client_id"] = coded.Started.ClientId,
        ["resource"] = coded.Started.Query.Resource,
    };

    protected async Task<AgentTokens> TokensAsync(Coded coded)
    {
        using var response = await TokenAsync(CodeForm(coded));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        var access = body.GetProperty("access_token").GetString()!;
        var grantId = Guid.Parse(new JsonWebTokenHandler().ReadJsonWebToken(access).GetClaim("grant_id").Value);
        return new AgentTokens(access, body.GetProperty("refresh_token").GetString()!, grantId);
    }

    protected Task<HttpResponseMessage> RefreshAsync(string refreshToken, string clientId, string? resource = null, string? scope = null)
    {
        var form = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["client_id"] = clientId,
        };
        if (resource is not null)
        {
            form["resource"] = resource;
        }

        if (scope is not null)
        {
            form["scope"] = scope;
        }

        return TokenAsync(form);
    }
```

`tests/Auth.IntegrationTests/AgentTokenEndpointTests.cs`:

```csharp
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 17: the code exchange.</summary>
public sealed class AgentTokenEndpointTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task The_right_form_answers_the_token_shape_with_no_cookie()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);

        using var response = await TokenAsync(CodeForm(coded));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(["access_token", "expires_in", "refresh_token", "scope", "token_type"],
            body.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal("Bearer", body.GetProperty("token_type").GetString());
        Assert.Equal(600, body.GetProperty("expires_in").GetInt32());
        Assert.Equal("reports:read", body.GetProperty("scope").GetString());
        var grant = await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken));
        Assert.Equal(Clock.GetUtcNow(), grant.FirstUsedAt!.Value, TimeSpan.FromSeconds(1));
        Assert.Null((await ClientRowAsync(coded.Started.ClientId))!.RegisteredFrom);
    }

    public static TheoryData<string, string, string, HttpStatusCode> Broken => new()
    {
        { "code_verifier", "wrong", "invalid_grant", HttpStatusCode.BadRequest },
        { "code_verifier", "", "invalid_request", HttpStatusCode.BadRequest },
        { "client_id", "", "invalid_client", HttpStatusCode.Unauthorized },   // Step 1 pins this status
        { "redirect_uri", "http://127.0.0.1:33418/other", "invalid_grant", HttpStatusCode.BadRequest },
        { "resource", "http://localhost:8080/mcp-b", "invalid_grant", HttpStatusCode.BadRequest },
    };

    [Theory]
    [MemberData(nameof(Broken))]
    public async Task A_broken_form_is_refused_with_its_code(string field, string value, string code, HttpStatusCode status)
    {
        var (company, _, session) = await PersonAsync();
        var form = CodeForm(await CodeAsync(session, company));
        if (value.Length == 0)
        {
            form.Remove(field);
        }
        else
        {
            form[field] = value;
        }

        using var response = await TokenAsync(form);

        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, AgentFlows.ErrorOf(response));
        Assert.Null((await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken))).FirstUsedAt);
    }

    [Fact]
    public async Task A_code_with_another_clients_id_is_invalid_grant_or_invalid_client()
    {
        var (company, _, session) = await PersonAsync();
        var form = CodeForm(await CodeAsync(session, company));
        form["client_id"] = await RegisterAsync();

        using var response = await TokenAsync(form);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(AgentFlows.ErrorOf(response), new[] { "invalid_grant", "invalid_client" });   // Step 1 pins the one 7.7.1 answers
    }

    [Fact]
    public async Task A_loopback_redirect_uri_with_another_port_is_invalid_grant()
    {
        var (company, _, session) = await PersonAsync();
        var form = CodeForm(await CodeAsync(session, company));
        form["redirect_uri"] = "http://127.0.0.1:50123/callback";

        using var response = await TokenAsync(form);

        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(response));
    }

    [Fact]
    public async Task A_resource_in_other_case_is_the_same_resource()
    {
        var (company, _, session) = await PersonAsync();
        var form = CodeForm(await CodeAsync(session, company));
        form["resource"] = "HTTP://LOCALHOST:8080/mcp";

        using var response = await TokenAsync(form);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_second_redemption_is_invalid_grant_and_revokes_the_first_tokens()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        Clock.Advance(TimeSpan.FromSeconds(1));

        using var second = await TokenAsync(CodeForm(coded));
        using var refresh = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);

        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(second));
        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(refresh));
    }

    [Fact]
    public async Task A_code_older_than_five_minutes_is_invalid_grant()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        Clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));

        using var response = await TokenAsync(CodeForm(coded));

        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(response));
    }

    [Fact]
    public async Task The_password_grant_is_unsupported_here()
    {
        using var response = await TokenAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "password", ["username"] = "boss@acme.test", ["password"] = UserPassword, ["client_id"] = "x",
        });

        Assert.Equal("unsupported_grant_type", AgentFlows.ErrorOf(response));
    }

    [Fact]
    public async Task A_json_body_is_invalid_request()
    {
        using var content = new StringContent("""{"grant_type":"authorization_code"}""", Encoding.UTF8, "application/json");
        using var response = await Agent.PostAsync("/auth/oauth/token", content, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_request", AgentFlows.ErrorOf(response));
    }

    [Fact]
    public async Task A_duplicated_parameter_is_invalid_request()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var text = string.Join("&", CodeForm(coded).Select(p => p.Key + "=" + Uri.EscapeDataString(p.Value))) + "&client_id=x";
        using var content = new StringContent(text, Encoding.UTF8, "application/x-www-form-urlencoded");

        using var response = await Agent.PostAsync("/auth/oauth/token", content, TestContext.Current.CancellationToken);

        Assert.Equal("invalid_request", AgentFlows.ErrorOf(response));
    }

    [Fact]
    public async Task A_body_over_8_kib_is_invalid_request()
    {
        using var content = new StringContent("grant_type=refresh_token&refresh_token=" + new string('a', 8 * 1024), Encoding.UTF8,
            "application/x-www-form-urlencoded");

        using var response = await Agent.PostAsync("/auth/oauth/token", content, TestContext.Current.CancellationToken);

        Assert.Equal("invalid_request", AgentFlows.ErrorOf(response));
    }

    [Fact]
    public async Task Client_id_only_in_a_basic_header_is_invalid_client()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var form = CodeForm(coded);
        form.Remove("client_id");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/auth/oauth/token") { Content = new FormUrlEncodedContent(form) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes(Uri.EscapeDataString(coded.Started.ClientId) + ":")));

        using var response = await Agent.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("invalid_client", AgentFlows.ErrorOf(response));
    }

    [Fact]
    public async Task Basic_and_client_id_in_the_form_works()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/auth/oauth/token") { Content = new FormUrlEncodedContent(CodeForm(coded)) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes(Uri.EscapeDataString(coded.Started.ClientId) + ":")));

        using var response = await Agent.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_blocked_client_is_invalid_client()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        await InDbAsync(db => db.AgentClients.ExecuteUpdateAsync(s => s.SetProperty(c => c.BlockedAt, Clock.GetUtcNow()),
            TestContext.Current.CancellationToken));

        using var response = await TokenAsync(CodeForm(coded));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("invalid_client", AgentFlows.ErrorOf(response));
    }

    [Fact]
    public async Task A_person_refresh_token_is_invalid_grant()
    {
        var (_, _, session) = await PersonAsync();
        var client = await RegisterAsync();

        using var response = await RefreshAsync(session.RefreshToken, client);

        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(response));
    }

    [Fact]
    public async Task The_scope_member_names_the_tokens_permissions_and_a_narrowed_refresh_names_the_narrowed_set()
    {
        var (company, _, session) = await PersonAsync("member@acme.test", "reports:read", "reports:approve");
        var coded = await CodeAsync(session, company, null, "reports:read", "reports:approve");

        using var first = await TokenAsync(CodeForm(coded));
        var body = await first.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(["reports:approve", "reports:read"],
            body.GetProperty("scope").GetString()!.Split(' ').Order(StringComparer.Ordinal));

        using var narrowed = await RefreshAsync(body.GetProperty("refresh_token").GetString()!, coded.Started.ClientId, scope: "reports:read");

        Assert.Equal(HttpStatusCode.OK, narrowed.StatusCode);
        var narrowedBody = await narrowed.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("reports:read", narrowedBody.GetProperty("scope").GetString());
    }
}
```

The `Broken` theory's expected codes are the spec's (`invalid_grant` for a wrong verifier, `invalid_request` for a missing one), and each
row names its status (`401` for `invalid_client`, pinned in Step 1; `400` for the others). If 7.7.1 answers a different code or status
for one of them, pin what it answers and list it in the hand-back; never change a refusal into an acceptance.

`tests/Auth.IntegrationTests/AgentTokenAtomicityTests.cs`:

```csharp
using System.Net;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 17: a failure after the grant's writes and before the commit leaves nothing changed.</summary>
public sealed class AgentTokenAtomicityTests : AgentTestBase
{
    private readonly StatementFault _fault = new("INSERT INTO \"OpenIddictTokens\"");

    public AgentTokenAtomicityTests(PostgresFixture postgres, KeyMaterialFixture keys) : base(postgres, keys) =>
        Factory.WithServices(services => services.ConfigureDbContext<AuthDbContext>(options => options.AddInterceptors(_fault)));

    [Fact]
    public async Task A_failed_redemption_changes_nothing_and_a_retry_succeeds()
    {
        var (company, _, session) = await PersonAsync();
        var first = await CodeAsync(session, company);
        var older = await TokensAsync(first);
        Clock.Advance(TimeSpan.FromSeconds(1));
        var coded = await CodeAsync(session, company, Query(first.Started.ClientId));

        _fault.Armed = true;
        using var failed = await TokenAsync(CodeForm(coded));
        Assert.True(_fault.Fired);
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);

        var grants = await InDbAsync(db => db.AgentGrants.AsNoTracking().OrderBy(g => g.CreatedAt).ToListAsync(TestContext.Current.CancellationToken));
        Assert.Null(grants[0].RevokedAt);
        Assert.Null(grants[1].FirstUsedAt);
        using (var refresh = await RefreshAsync(older.RefreshToken, coded.Started.ClientId))
        {
            Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        }

        using var retry = await TokenAsync(CodeForm(coded));
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(AgentGrant.ReasonReplaced,
            (await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(g => g.Id == grants[0].Id, TestContext.Current.CancellationToken))).RevokedReason);
    }
}
```

The fragment `INSERT INTO "OpenIddictTokens"` is the new tokens' insert, after the grant's writes (`StatementFault` disarms
after one throw, so the retry is clean).

`tests/Auth.IntegrationTests/AgentTokenClaimsTests.cs`:

```csharp
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 18: the agent access token.</summary>
public sealed class AgentTokenClaimsTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task The_token_holds_exactly_the_claims_of_the_table()
    {
        var (company, userId, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);

        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(tokens.AccessToken);

        Assert.Equal("at+jwt", jwt.Typ);
        Assert.Equal(
            ["aud", "client_id", "exp", "grant_id", "iat", "iss", "jti", "oi_tkn_id", "org_id", "org_kind", "permissions", "roles", "scope", "sub"],
            jwt.Claims.Select(c => c.Type).Distinct().Order(StringComparer.Ordinal));
        var payload = JsonDocument.Parse(Base64UrlDecode(tokens.AccessToken.Split('.')[1])).RootElement;
        Assert.Equal(JsonValueKind.String, payload.GetProperty("aud").ValueKind);
        Assert.Equal(AuthAppFactory.McpResource, payload.GetProperty("aud").GetString());
        Assert.Equal(JsonValueKind.Array, payload.GetProperty("roles").ValueKind);
        Assert.Equal(0, payload.GetProperty("roles").GetArrayLength());
        Assert.Equal(["reports:read"], payload.GetProperty("permissions").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(JsonValueKind.String, payload.GetProperty("scope").ValueKind);
        Assert.Equal("reports:read", payload.GetProperty("scope").GetString());
        Assert.Equal(coded.Started.ClientId, payload.GetProperty("client_id").GetString());
        Assert.Equal(tokens.GrantId.ToString(), payload.GetProperty("grant_id").GetString());
        Assert.Equal(userId.ToString(), payload.GetProperty("sub").GetString());
        Assert.Equal("http://localhost:8080/auth", payload.GetProperty("iss").GetString()!.TrimEnd('/'));
    }

    [Theory]
    [InlineData("/auth/me")]
    [InlineData("/auth/org/members")]
    [InlineData("/auth/account/agents")]
    public async Task Auth_cores_own_api_answers_an_agent_token_401(string path)
    {
        var (company, _, session) = await PersonAsync();
        var tokens = await TokensAsync(await CodeAsync(session, company));
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static byte[] Base64UrlDecode(string value) => System.Buffers.Text.Base64Url.DecodeFromChars(value);
}
```

`/auth/account/agents` is mapped in Task 17; until then it answers `404`, so leave that `InlineData` out here and add it in Task 17. Add to
`AgentConsentApiTests`:

```csharp
    [Fact]
    public async Task An_agent_token_is_401()
    {
        var (company, _, session) = await PersonAsync();
        var tokens = await TokensAsync(await CodeAsync(session, company));
        var started = await StartAsync();

        using var response = await ConsentAsync(HttpMethod.Get, RequestPath(started.Handle),
            session with { AccessToken = tokens.AccessToken }, started);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
```

`tests/Auth.IntegrationTests/AgentGrantReplacementTests.cs`:

```csharp
using System.Net;
using System.Net.Http.Json;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 23: one live grant per person, company, client and resource (Decision 22).</summary>
public sealed class AgentGrantReplacementTests : AgentTestBase
{
    // The new tokens' insert: the first statement of OpenIddict's saves, after the grant's own writes (FirstUsedAt) went to the database.
    private readonly StatementPause _pause = new("INSERT INTO \"OpenIddictTokens\"");

    public AgentGrantReplacementTests(PostgresFixture postgres, KeyMaterialFixture keys) : base(postgres, keys) =>
        Factory.WithServices(services => services.ConfigureDbContext<AuthDbContext>(options => options.AddInterceptors(_pause)));

    [Fact]
    public async Task The_older_grant_works_until_the_new_code_is_redeemed_and_is_then_replaced()
    {
        var (company, _, session) = await PersonAsync();
        var first = await CodeAsync(session, company);
        var older = await TokensAsync(first);
        var second = await CodeAsync(session, company, Query(first.Started.ClientId));

        using (var refresh = await RefreshAsync(older.RefreshToken, first.Started.ClientId))
        {
            Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
            older = older with { RefreshToken = (await refresh.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(
                TestContext.Current.CancellationToken)).GetProperty("refresh_token").GetString()! };
        }

        await TokensAsync(second);

        using var after = await RefreshAsync(older.RefreshToken, first.Started.ClientId);
        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(after));
        var row = await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(g => g.Id == older.GrantId, TestContext.Current.CancellationToken));
        Assert.Equal(AgentGrant.ReasonReplaced, row.RevokedReason);
    }

    [Fact]
    public async Task An_old_grant_ended_by_a_password_change_is_replaced_without_an_index_violation()
    {
        var (company, _, session) = await PersonAsync();
        var first = await CodeAsync(session, company);
        var older = await TokensAsync(first);
        await RevokeAuthorizationsOfAsync(older.GrantId);   // as RevokeBySubjectAsync leaves it: authorization revoked, RevokedAt null

        var second = await CodeAsync(session, company, Query(first.Started.ClientId));
        using var response = await TokenAsync(CodeForm(second));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(AgentGrant.ReasonReplaced, (await InDbAsync(db => db.AgentGrants.AsNoTracking()
            .SingleAsync(g => g.Id == older.GrantId, TestContext.Current.CancellationToken))).RevokedReason);
    }

    [Fact]
    public async Task An_old_grant_past_its_refresh_slide_is_replaced_too()
    {
        var (company, _, session) = await PersonAsync();
        var first = await CodeAsync(session, company);
        var older = await TokensAsync(first);
        Clock.Advance(TimeSpan.FromDays(15));
        session = await SessionApi.LoginAsync(Client, "person@acme.test", UserPassword);

        var second = await CodeAsync(session, company, Query(first.Started.ClientId));
        using var response = await TokenAsync(CodeForm(second));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(AgentGrant.ReasonReplaced, (await InDbAsync(db => db.AgentGrants.AsNoTracking()
            .SingleAsync(g => g.Id == older.GrantId, TestContext.Current.CancellationToken))).RevokedReason);
    }

    [Fact]
    public async Task Two_first_redemptions_for_one_client_at_once_both_succeed_and_the_second_replaces_the_first()
    {
        var (company, _, session) = await PersonAsync();
        var a = await CodeAsync(session, company);
        Clock.Advance(TimeSpan.FromSeconds(1));
        var b = await CodeAsync(session, company, Query(a.Started.ClientId));

        _pause.Arm();   // after both codes: issuing a code inserts into OpenIddictTokens too
        var first = TokenAsync(CodeForm(a));
        await _pause.Reached;   // a holds the client row and has written its FirstUsedAt, uncommitted
        var second = TokenAsync(CodeForm(b));
        await HeldLock.WaitForWaitersAsync(Factory, 1, second);   // b queues behind a; it never runs beside it
        _pause.Release();
        using var answerA = await first;
        using var answerB = await second;

        Assert.Equal(HttpStatusCode.OK, answerA.StatusCode);
        Assert.Equal(HttpStatusCode.OK, answerB.StatusCode);
        var grants = await InDbAsync(db => db.AgentGrants.AsNoTracking().OrderBy(g => g.CreatedAt).ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal(AgentGrant.ReasonReplaced, grants[0].RevokedReason);
        Assert.Null(grants[1].RevokedAt);
    }

    [Fact]
    public async Task A_concurrent_second_redemption_ends_the_grant()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);

        _pause.Arm();
        var first = TokenAsync(CodeForm(coded));
        await _pause.Reached;   // the first redemption holds the locks; the code's redemption is not committed
        var replay = TokenAsync(CodeForm(coded));
        await HeldLock.WaitForWaitersAsync(Factory, 1, replay);
        _pause.Release();
        using var answer = await first;
        using var replayed = await replay;

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(replayed));
        var grant = await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken));
        Assert.Equal(AgentGrant.ReasonEnded, grant.RevokedReason);
        var tokens = await answer.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(TestContext.Current.CancellationToken);
        using var refresh = await RefreshAsync(tokens.GetProperty("refresh_token").GetString()!, coded.Started.ClientId);
        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(refresh));   // the first redemption's tokens end with the grant
    }

    private Task RevokeAuthorizationsOfAsync(Guid grantId) => InDbAsync(db => db.Database.ExecuteSqlAsync(
        $"""UPDATE "OpenIddictAuthorizations" SET "Status" = 'revoked' WHERE "Id" = (SELECT "AuthorizationId" FROM "AgentGrants" WHERE "Id" = {grantId})""",
        TestContext.Current.CancellationToken));
}
```

The password-change case uses the real change in Task 16's `AgentGrantCheckTests`; here the state it leaves is set directly, so the test
needs no confirmation window. The confirmation window of `session` closes after 5 minutes; `An_old_grant_past_its_refresh_slide...` signs
in again after moving the clock for that reason.

The two race tests decide the order themselves. `StatementPause` holds the first request inside its transaction, at the new tokens'
insert, after its grant's `FirstUsedAt` is written and while it holds the client row. The second request is sent only then, and
`HeldLock.WaitForWaitersAsync` (the existing helper, which counts lock waits in this test's database) returns only when that request
waits for a lock. With the client row locked `FOR UPDATE`, the second request waits at the client row and, after the first commits, sees
the first grant's `FirstUsedAt` (`replaced` for another code, `ended` for the same code). With `FOR SHARE`, it passes the client row and
waits on the partial unique index for the first transaction, which then commits: the second request ends in a unique violation and
`500`. So the red state does not depend on scheduling. No retries.

`tests/Auth.IntegrationTests/AgentCodeRedemptionChecksTests.cs` (the grant check at a first redemption; Task 16 covers the same causes at
a refresh):

```csharp
using System.Net;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criteria 17 and 21: a code redemption runs the whole grant check, and a final cause revokes the grant.</summary>
public sealed class AgentCodeRedemptionChecksTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task A_membership_removed_after_the_code_is_invalid_grant_and_ends_the_grant()
    {
        var (company, userId, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        await using (var held = await HeldLock.MembershipRowAsync(Factory, userId, company))
        {
            await held.DeleteMembershipAsync(userId, company);
            await held.ReleaseAsync();
        }

        using var response = await TokenAsync(CodeForm(coded));

        await AssertEndedAsync(response, AgentGrant.ReasonMembershipEnded);
    }

    [Fact]
    public async Task A_company_deleted_after_the_code_is_invalid_grant_and_leaves_no_grant()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        await DeleteCompanyAsync(company);

        using var response = await TokenAsync(CodeForm(coded));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(response));
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));   // cascade from the company
    }

    [Fact]
    public async Task A_password_change_after_the_code_is_invalid_grant_and_leaves_the_grant_unredeemed()
    {
        var (company, userId, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        await InDbAsync(db => db.Users.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.SecurityStamp, "changed-by-the-test"), TestContext.Current.CancellationToken));

        using var response = await TokenAsync(CodeForm(coded));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(response));
        var grant = await GrantAsync();
        Assert.Null(grant.FirstUsedAt);
        Assert.Null(grant.RevokedAt);   // not a final cause (spec 0023 → Token endpoint); the real change revokes by subject (Task 16)
    }

    [Fact]
    public async Task A_grant_past_its_expiry_is_invalid_grant_and_ends_the_grant()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        await InDbAsync(db => db.AgentGrants.ExecuteUpdateAsync(
            s => s.SetProperty(g => g.ExpiresAt, Clock.GetUtcNow() - TimeSpan.FromSeconds(1)), TestContext.Current.CancellationToken));

        using var response = await TokenAsync(CodeForm(coded));

        await AssertEndedAsync(response, AgentGrant.ReasonExpired);
    }

    [Fact]
    public async Task A_client_blocked_after_the_token_handler_and_before_the_lock_is_invalid_grant_and_ends_the_grant()
    {
        var (company, userId, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        Task<HttpResponseMessage> pending;
        await using (var held = await HeldLock.AccountRowAsync(Factory, userId))
        {
            pending = TokenAsync(CodeForm(coded));
            await HeldLock.WaitForWaitersAsync(Factory, 1, pending);   // past AgentTokenClientCheck, waiting at the account's key share lock
            await InDbAsync(db => db.AgentClients.ExecuteUpdateAsync(s => s.SetProperty(c => c.BlockedAt, Clock.GetUtcNow()),
                TestContext.Current.CancellationToken));
            await held.ReleaseAsync();
        }

        using var response = await pending;

        await AssertEndedAsync(response, AgentGrant.ReasonClientBlocked);
    }

    private async Task AssertEndedAsync(HttpResponseMessage response, string reason)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(response));
        var grant = await GrantAsync();
        Assert.Null(grant.FirstUsedAt);
        Assert.NotNull(grant.RevokedAt);
        Assert.Equal(reason, grant.RevokedReason);
    }

    private Task<AgentGrant> GrantAsync() =>
        InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken));
}
```

The person of `PersonAsync()` keeps the account when the membership goes. `HeldLock.MembershipRowAsync` (`HeldLock.cs:97`),
`HeldLock.AccountRowAsync` (`HeldLock.cs:112`) and the instance method `DeleteMembershipAsync` exist; `DeleteCompanyAsync` is
`AgentTestBase`'s (Task 14). The blocked-client case waits at the account row because the grant check takes the account's
`FOR KEY SHARE` (`AtomicSignInResult.AccountExistsAsync`) after the token handler's block check and before the client row.

- [ ] **Step 3: Run them and see them fail**

Run: build; `--filter-class "*AgentTokenEndpointTests"`. Expected: red; the token path answers `400` from `UnhandledTokenRequestGuard`
(nobody claims it yet).

- [ ] **Step 4: Write the code**

`src/Auth.Server/Agents/OAuthFormRequestHandler.cs`:

```csharp
using System.Text;
using Auth.Server.Login;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Primitives;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Token endpoint: claims /auth/oauth/token only, after McpTokenSwitch (which skips it while the feature is off) and before
/// JsonLoginRequestHandler. A form body of at most 8 KiB, no parameter twice, no cookie and no Authorization header read, two grant types.
/// </summary>
public sealed class OAuthFormRequestHandler : IOpenIddictServerHandler<OpenIddictServerEvents.ExtractTokenRequestContext>
{
    public const int MaxBodyBytes = 8 * 1024;

    private static readonly string[] Allowed =
        ["grant_type", "code", "code_verifier", "redirect_uri", "client_id", "resource", "refresh_token", "scope"];

    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ExtractTokenRequestContext>()
            .AddFilter<OpenIddictServerAspNetCoreHandlerFilters.RequireHttpRequest>()
            .UseSingletonHandler<OAuthFormRequestHandler>()
            .SetOrder(JsonLoginRequestHandler.Descriptor.Order - 50)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public async ValueTask HandleAsync(OpenIddictServerEvents.ExtractTokenRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var request = context.Transaction.GetHttpRequest()
            ?? throw new InvalidOperationException("The token endpoint was reached without an ASP.NET Core request.");
        if (!McpPaths.IsToken(request.Path))
        {
            return;
        }

        if (!HttpMethods.IsPost(request.Method) || !request.HasFormContentType
            || !string.Equals(request.ContentType?.Split(';')[0].Trim(), "application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase)
            || request.ContentLength is null or > MaxBodyBytes)
        {
            context.Reject(Errors.InvalidRequest, "The body must be application/x-www-form-urlencoded, at most 8 KiB.");
            return;
        }

        Dictionary<string, StringValues> form;
        try
        {
            form = await new FormReader(request.Body, Encoding.UTF8)
            {
                ValueCountLimit = 32,
                KeyLengthLimit = 64,
                ValueLengthLimit = MaxBodyBytes,
            }.ReadFormAsync(context.CancellationToken);
        }
        catch (InvalidDataException)
        {
            context.Reject(Errors.InvalidRequest, "The body must be application/x-www-form-urlencoded, at most 8 KiB.");
            return;
        }

        if (form.Any(p => p.Value.Count != 1))
        {
            context.Reject(Errors.InvalidRequest, "A parameter is given twice.");
            return;
        }

        var grantType = form["grant_type"].ToString();
        if (grantType is not (GrantTypes.AuthorizationCode or GrantTypes.RefreshToken))
        {
            context.Reject(Errors.UnsupportedGrantType, "Only authorization_code and refresh_token are accepted here.");
            return;
        }

        if (string.IsNullOrEmpty(form["client_id"]))
        {
            context.Reject(Errors.InvalidClient, "The client_id parameter is required.");
            return;
        }

        var parameters = new Dictionary<string, OpenIddictParameter>(StringComparer.Ordinal);
        foreach (var name in Allowed.Where(form.ContainsKey))
        {
            parameters[name] = form[name].ToString();
        }

        context.Request = new OpenIddictRequest(parameters);
    }
}
```

`HttpRequest.ReadFormAsync` has only a `CancellationToken` overload, so the limits are set on a `FormReader`
(`Microsoft.AspNetCore.WebUtilities`) that reads the body this handler owns: it runs before OpenIddict's `ExtractPostRequest`, so nothing
has read the body yet. A limit that is exceeded throws `InvalidDataException`, answered as `invalid_request`; a repeated key comes back as
one entry with `Count > 1`. `request.ContentLength is null` refuses a chunked body: an agent's client library sends a length for a small form; if Step 1's Basic
probe shows a client library that sends chunked forms, stop and report. Unknown parameters are dropped, not refused (RFC 6749 §3.2). An
unknown client is OpenIddict's own `invalid_client` (`ValidateClientId`). A blocked client, by its id or by a host block over its metadata
host or a redirect host, is refused before OpenIddict reads the code or the refresh token, by the handler below. This is the one place the
token endpoint answers a block; `AgentGrantCheck` step 2 stays as the check under the lock (a block that lands between this handler and the
lock ends in `invalid_grant` and revokes the grant).

`src/Auth.Server/Agents/AgentTokenClientCheck.cs`:

```csharp
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Auth.Server.Agents;

/// <summary>Spec 0023 → Operator commands: a blocked client gets invalid_client at the token endpoint, on /auth/oauth/token only.</summary>
public sealed class AgentTokenClientCheck(AgentClientStore store) : IOpenIddictServerHandler<OpenIddictServerEvents.ValidateTokenRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ValidateTokenRequestContext>()
            .AddFilter<OpenIddictServerAspNetCoreHandlerFilters.RequireHttpRequest>()
            .UseScopedHandler<AgentTokenClientCheck>()
            .SetOrder(OpenIddictServerHandlers.Exchange.ValidateClientIdParameter.Descriptor.Order + 1)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public async ValueTask HandleAsync(OpenIddictServerEvents.ValidateTokenRequestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var http = context.Transaction.GetHttpRequest()!.HttpContext;
        if (!McpPaths.IsToken(http.Request.Path) || context.ClientId is not { Length: > 0 } clientId)
        {
            return;
        }

        if (await store.IsBlockedAsync(clientId, http.RequestAborted))
        {
            context.Reject(Errors.InvalidClient, "The client cannot be used.");
        }
    }
}
```

`AgentClientStore`, add (it reads the redirect URIs through the application manager it already holds):

```csharp
    /// <summary>Spec 0023 → Operator commands: blocked by its id, or a host block over its metadata host or one of its redirect hosts.</summary>
    public async Task<bool> IsBlockedAsync(string clientId, CancellationToken cancellationToken)
    {
        if (await FindByClientIdAsync(clientId, cancellationToken) is not { } client)
        {
            return false;   // OpenIddict answers an unknown client
        }

        if (client.BlockedAt is not null)
        {
            return true;
        }

        var application = await applications.FindByIdAsync(client.ApplicationId, cancellationToken);
        var uris = application is null ? [] : await applications.GetRedirectUrisAsync(application, cancellationToken);
        return await AnyHostBlockedAsync(ClientMetadataUrl.IsMetadataUrl(clientId) ? [.. uris, clientId] : uris, cancellationToken);
    }
```

`src/Auth.Server/Agents/AgentTokenScopeHandler.cs`:

```csharp
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Token endpoint: the answer's scope member names the permissions of the token just issued, from the issued principal's scope
/// claim. OpenIddict writes scope only from principal scopes, and an agent principal sets none (Task 14), so this handler writes it, after
/// OpenIddict's own sign-in parameters, on /auth/oauth/token only. A refresh narrowed by scope reports the narrowed set.
/// </summary>
public sealed class AgentTokenScopeHandler : IOpenIddictServerHandler<OpenIddictServerEvents.ProcessSignInContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ProcessSignInContext>()
            .AddFilter<OpenIddictServerAspNetCoreHandlerFilters.RequireHttpRequest>()
            .UseSingletonHandler<AgentTokenScopeHandler>()
            .SetOrder(OpenIddictServerHandlers.AttachSignInParameters.Descriptor.Order + 1_000)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public ValueTask HandleAsync(OpenIddictServerEvents.ProcessSignInContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.EndpointType is OpenIddictServerEndpointType.Token
            && McpPaths.IsToken(context.Transaction.GetHttpRequest()!.Path)
            && context.Principal?.GetClaim(AgentClaims.GrantId) is { Length: > 0 })
        {
            context.Response.Scope = context.Principal.GetClaim(AgentClaims.Scope) ?? string.Empty;
        }

        return ValueTask.CompletedTask;
    }
}
```

`OpenIddictServerHandlers.AttachSignInParameters` is a 7.7.1 handler (listed in the package's `OpenIddict.Server.xml`); it attaches the
token answer's parameters. If Step 1 shows that a later handler rewrites `scope`, order this one after that handler and name it in the
hand-back.

If the store's application manager field has another name, use it. `OpenIddictServerHandlers.Exchange.ValidateClientIdParameter` is the
7.7.1 name to check in Step 1; the handler must run after the `client_id` presence check and before `ValidateAuthentication` reads the
code. Register it in `OpenIddictSetup.cs` beside `OAuthFormRequestHandler`.

`src/Auth.Server/Agents/AgentGrantRevoker.cs`:

```csharp
using Auth.Infrastructure.Persistence;
using Auth.Server.Audit;
using Auth.Server.Email;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Revocation: RevokedAt and the reason by one conditional update, the authorization and every token of it, and
/// agent.grant_revoked. The caller owns the transaction, saves and commits.
/// </summary>
public sealed class AgentGrantRevoker(
    AuthDbContext db, IOpenIddictAuthorizationManager authorizations, IOpenIddictTokenManager tokens, AuditLog audit, TimeProvider clock)
{
    public async Task<bool> RevokeAsync(Guid grantId, string reason, Guid? actorUserId, bool audited, CancellationToken cancellationToken)
    {
        var now = StorableTime.Now(clock);
        var changed = await db.AgentGrants
            .Where(g => g.Id == grantId && g.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.RevokedAt, now).SetProperty(g => g.RevokedReason, reason), cancellationToken);
        if (changed == 0)
        {
            return false;
        }

        var grant = await db.AgentGrants.AsNoTracking()
            .Where(g => g.Id == grantId)
            .Select(g => new
            {
                g.AuthorizationId, g.UserId, g.CompanyId,
                ClientId = db.AgentClients.Where(c => c.ApplicationId == g.ApplicationId).Select(c => c.ClientId).FirstOrDefault(),
                OrgName = db.Companies.Where(c => c.Id == g.CompanyId).Select(c => c.Name).FirstOrDefault(),
            })
            .SingleAsync(cancellationToken);
        if (await authorizations.FindByIdAsync(grant.AuthorizationId, cancellationToken) is { } authorization)
        {
            await authorizations.TryRevokeAsync(authorization, cancellationToken);
        }

        await tokens.RevokeByAuthorizationIdAsync(grant.AuthorizationId, cancellationToken);
        if (audited)
        {
            audit.Stage(new AuditEntry
            {
                Kind = AuditKinds.AgentGrantRevoked,
                ActorUserId = actorUserId,
                SubjectUserId = grant.UserId,
                OrgId = grant.CompanyId,
                OrgName = grant.OrgName,
                Details = new Dictionary<string, object?> { ["grant_id"] = grantId, ["client_id"] = grant.ClientId, ["reason"] = reason },
            });
        }

        return true;
    }

    /// <summary>
    /// Decision 22: every other row of the same person, company, client and resource that the partial unique index covers (RevokedAt null,
    /// FirstUsedAt set), live or not, is revoked with replaced before <paramref name="grant"/>'s FirstUsedAt is set.
    /// </summary>
    public async Task ReplaceOlderAsync(AgentGrant grant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(grant);

        var older = await db.AgentGrants.AsNoTracking()
            .Where(g => g.Id != grant.Id && g.UserId == grant.UserId && g.CompanyId == grant.CompanyId
                && g.ApplicationId == grant.ApplicationId && g.Resource == grant.Resource && g.RevokedAt == null && g.FirstUsedAt != null)
            .Select(g => g.Id)
            .ToListAsync(cancellationToken);
        foreach (var id in older)
        {
            await RevokeAsync(id, AgentGrant.ReasonReplaced, grant.UserId, audited: true, cancellationToken);
        }
    }
}
```

`IOpenIddictTokenManager.RevokeByAuthorizationIdAsync` exists in 7.x; if 7.7.1 names it otherwise, use the real name. `AuditEntry` field
names are those of `AuditLog` (spec 0016); check them against `ApiKeyService`'s entries.

`src/Auth.Server/Agents/AgentGrantCheck.cs`:

```csharp
using Auth.Infrastructure.Persistence;
using Auth.Server.Email;
using Auth.Server.Login;
using Auth.Server.Sessions;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Auth.Server.Agents;

public sealed record GrantCheck(AgentGrant? Grant, AgentClient? Client, TenantContext? Tenant, string[] Permissions, string? FinalReason)
{
    public bool Passed => Grant is not null && Client is not null && Tenant is not null;

    public static GrantCheck Failed(string? finalReason = null, AgentGrant? grant = null) => new(grant, null, null, [], finalReason);
}

/// <summary>
/// Spec 0023 → Token endpoint, the grant check (Decision 10), inside the caller's transaction. Locks, in the order of spec 0015 → Lock
/// order: the membership and the account (key share), the client row (FOR UPDATE at a first redemption, FOR SHARE at a refresh), the grant
/// row (FOR UPDATE). The grant is read once without a lock to learn whose locks to take, and again under its lock.
/// </summary>
public sealed class AgentGrantCheck(AuthDbContext db, MembershipReader memberships, ManifestHolder manifest, McpFeature feature, TimeProvider clock)
{
    public async Task<GrantCheck> RunAsync(Guid grantId, string? authorizationId, bool firstRedemption, CancellationToken cancellationToken)
    {
        var seen = await db.AgentGrants.AsNoTracking().SingleOrDefaultAsync(g => g.Id == grantId, cancellationToken);
        if (seen is null || !string.Equals(seen.AuthorizationId, authorizationId, StringComparison.Ordinal))
        {
            return GrantCheck.Failed();
        }

        // 5. and 4. The membership of the grant's company, the same JoinedAt to the microsecond, then the account.
        var space = new SessionSpace(seen.CompanyId, SessionCompany.MicrosOf(seen.MembershipJoinedAt));
        if (!await SpaceLocks.HoldAsync(db, seen.UserId, space, cancellationToken)
            || !await AtomicSignInResult.AccountExistsAsync(db, seen.UserId, cancellationToken))
        {
            return GrantCheck.Failed(AgentGrant.ReasonMembershipEnded, seen);
        }

        // 2. The client.
        var client = await LockClientAsync(seen.ApplicationId, firstRedemption, cancellationToken);
        if (client is null)
        {
            return GrantCheck.Failed();
        }

        if (client.BlockedAt is not null)
        {
            return GrantCheck.Failed(AgentGrant.ReasonClientBlocked, seen);
        }

        // 1. The grant under its lock.
        var grant = await db.AgentGrants
            .FromSql($"""SELECT * FROM "AgentGrants" WHERE "Id" = {grantId} FOR UPDATE""")
            .SingleOrDefaultAsync(cancellationToken);
        var now = StorableTime.Now(clock);
        if (grant is null || grant.RevokedAt is not null || !await AuthorizationValidAsync(grant.AuthorizationId, cancellationToken))
        {
            return GrantCheck.Failed();
        }

        if (grant.ExpiresAt <= now)
        {
            return GrantCheck.Failed(AgentGrant.ReasonExpired, grant);
        }

        if (firstRedemption && grant.FirstUsedAt is not null)
        {
            // The same code again, after waiting for the first redemption's locks: a replay. The grant ends with its tokens
            // (spec 0023 → Token endpoint: a second redemption revokes the tokens of its authorization).
            return GrantCheck.Failed(AgentGrant.ReasonEnded, grant);
        }

        if (!firstRedemption && (grant.FirstUsedAt is null || grant.RefreshExpiresAt <= now))
        {
            return GrantCheck.Failed();
        }

        // 3. The resource is still configured.
        if (ResourceUris.Match(grant.Resource, feature.Settings.Resources) is null)
        {
            return GrantCheck.Failed();
        }

        // 4. The security stamp recorded at consent.
        var stamp = await db.Users.AsNoTracking().Where(u => u.Id == grant.UserId).Select(u => u.SecurityStamp).SingleAsync(cancellationToken);
        if (!string.Equals(stamp ?? "", grant.SecurityStamp, StringComparison.Ordinal))
        {
            return GrantCheck.Failed();
        }

        // 6. granted ∩ held now ∩ the catalog's product permissions. An empty set still issues a token.
        var tenant = await memberships.ReadInCompanyAsync(grant.UserId, grant.CompanyId, cancellationToken);
        if (tenant is null)
        {
            return GrantCheck.Failed(AgentGrant.ReasonMembershipEnded, grant);
        }

        var product = AgentScopes.ProductPermissions(manifest.Current);
        var permissions = grant.Permissions.Where(p => tenant.Holds(p) && product.Contains(p, StringComparer.Ordinal)).ToArray();
        return new GrantCheck(grant, client, tenant, permissions, null);
    }

    private async Task<AgentClient?> LockClientAsync(string applicationId, bool forUpdate, CancellationToken cancellationToken) =>
        forUpdate
            ? await db.AgentClients.FromSql($"""SELECT * FROM "AgentClients" WHERE "ApplicationId" = {applicationId} FOR UPDATE""")
                .SingleOrDefaultAsync(cancellationToken)
            : await db.AgentClients.FromSql($"""SELECT * FROM "AgentClients" WHERE "ApplicationId" = {applicationId} FOR SHARE""")
                .SingleOrDefaultAsync(cancellationToken);

    private async Task<bool> AuthorizationValidAsync(string authorizationId, CancellationToken cancellationToken)
    {
        var status = await db.Database
            .SqlQuery<string>($"""SELECT "Status" AS "Value" FROM "OpenIddictAuthorizations" WHERE "Id" = {authorizationId}""")
            .SingleOrDefaultAsync(cancellationToken);
        return status == OpenIddict.Abstractions.OpenIddictConstants.Statuses.Valid;
    }
}
```

`FromSql` with `FOR UPDATE` returns a tracked entity; the endpoint writes through it. The table and column names are those of Task 3's
configuration (check `AuthDbContext`); `SessionSpace`'s constructor is the one `AtomicSignInResult` uses. `AccountExistsAsync` is already
`internal static` (`src/Auth.Server/Login/AtomicSignInResult.cs:213`). A sequential replay of a code never reaches this check (OpenIddict
refuses a redeemed code and revokes its authorization); a concurrent replay waits for the first redemption's locks and is caught here.

`src/Auth.Server/Agents/AgentTokenEndpoint.cs`:

```csharp
using Auth.Server.Sessions;
using Microsoft.AspNetCore.Authentication;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Token endpoint, "Where it runs". OpenIddict has validated the code (PKCE, redirect URI, presenter, single use) or the
/// refresh token before this runs. This endpoint checks what OpenIddict does not know (grant_id, resource, scope) and hands the rest to
/// AgentSignInResult, which checks the grant under its locks.
/// </summary>
public static class AgentTokenEndpoint
{
    public static async Task<IResult> HandleAsync(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);

        var request = http.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("The token request is missing.");
        var result = await http.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        if (result.Principal is not { } principal
            || !Guid.TryParse(principal.GetClaim(AgentClaims.GrantId), out var grantId))
        {
            return InvalidGrant("The token does not belong to an agent's grant.");
        }

        if (!principal.GetPresenters().Contains(request.ClientId, StringComparer.Ordinal))
        {
            return InvalidGrant("The token was issued to another client.");
        }

        var granted = principal.GetResources().SingleOrDefault();
        if (request.Resource is { } asked
            && !string.Equals(ResourceUris.Normalize(asked), ResourceUris.Normalize(granted), StringComparison.Ordinal))
        {
            return InvalidGrant("The resource is not the grant's.");
        }

        IReadOnlyList<string>? narrowedTo = null;
        if (request.IsRefreshTokenGrantType() && request.Scope is { Length: > 0 } scope)
        {
            var wanted = scope.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var held = (principal.GetClaim(AgentClaims.Scope) ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (wanted.Except(held, StringComparer.Ordinal).Any())
            {
                return Refuse(Errors.InvalidScope, "A refresh can only narrow the grant's scope.");
            }

            narrowedTo = wanted;
        }

        return new AgentSignInResult(principal, grantId, request.IsAuthorizationCodeGrantType(), narrowedTo);
    }

    public static IResult InvalidGrant(string description) => Refuse(Errors.InvalidGrant, description);

    private static IResult Refuse(string error, string description) => Results.Forbid(
        new AuthenticationProperties(new Dictionary<string, string?>
        {
            [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
            [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description,
        }),
        [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
}
```

`principal.GetResources()` of a code principal is the grant's resource (Task 14 sets it);
`ResourceUris.Normalize` lower-cases the scheme and host only (Task 2), so a path in another case is another resource.

`src/Auth.Server/Agents/AgentSignInResult.cs`:

```csharp
using System.Security.Claims;
using Auth.Infrastructure.Persistence;
using Auth.Server.Email;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Token endpoint: one transaction for the grant check, the grant's writes and OpenIddict's saves, built like
/// AtomicSignInResult. The answer's body is held until the commit. A final cause revokes the grant and commits that alone.
/// </summary>
public sealed class AgentSignInResult(ClaimsPrincipal tokenPrincipal, Guid grantId, bool firstRedemption, IReadOnlyList<string>? narrowedTo) : IResult
{
    public async Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        var services = httpContext.RequestServices;
        var db = services.GetRequiredService<AuthDbContext>();
        var check = services.GetRequiredService<AgentGrantCheck>();
        var revoker = services.GetRequiredService<AgentGrantRevoker>();
        var clock = services.GetRequiredService<TimeProvider>();
        var cancellationToken = httpContext.RequestAborted;
        var realBody = httpContext.Response.Body;
        await using var held = new MemoryStream();
        GrantCheck verdict;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            verdict = await check.RunAsync(grantId, tokenPrincipal.GetAuthorizationId(), firstRedemption, cancellationToken);
            if (!verdict.Passed)
            {
                if (verdict is { FinalReason: { } reason, Grant: { } ended })
                {
                    await revoker.RevokeAsync(ended.Id, reason, null, audited: true, cancellationToken);
                    await db.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                }

                await AgentTokenEndpoint.InvalidGrant("The grant is no longer valid.").ExecuteAsync(httpContext);
                return;
            }

            var grant = verdict.Grant!;
            var now = StorableTime.Now(clock);
            if (firstRedemption)
            {
                await revoker.ReplaceOlderAsync(grant, cancellationToken);
                grant.FirstUsedAt = now;
                verdict.Client!.RegisteredFrom = null;
            }

            grant.LastUsedAt = now;
            grant.RefreshExpiresAt = now + AgentGrantDefaults.RefreshSlide;
            await db.SaveChangesAsync(cancellationToken);

            var permissions = narrowedTo is null ? verdict.Permissions : [.. verdict.Permissions.Intersect(narrowedTo, StringComparer.Ordinal)];
            var principal = AgentPrincipal.Create(new AgentPrincipalValues(
                grant.UserId, grant.CompanyId, verdict.Tenant!.Kind, permissions, verdict.Client!.ClientId, grant.Id, grant.Resource,
                grant.AuthorizationId));
            var remaining = grant.ExpiresAt - now;
            principal.SetRefreshTokenLifetime(remaining < AgentGrantDefaults.RefreshSlide ? remaining : AgentGrantDefaults.RefreshSlide);

            httpContext.Response.Body = held;
            try
            {
                await Results.SignIn(principal, null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme).ExecuteAsync(httpContext);
                if (httpContext.Response.StatusCode != StatusCodes.Status200OK)
                {
                    throw new InvalidOperationException("OpenIddict refused an agent's sign-in after the grant check; nothing is committed.");
                }

                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch
            {
                httpContext.Response.Body = realBody;
                httpContext.Response.Clear();
                throw;
            }
        }

        httpContext.Response.Body = realBody;
        held.Position = 0;
        await held.CopyToAsync(realBody, cancellationToken);
        await AuthorizeEndpoint.TouchAsync(
            services.GetRequiredService<AgentClientStore>(), verdict.Grant!.ApplicationId, StorableTime.Now(clock),
            services.GetRequiredService<ILoggerFactory>());
    }
}
```

An exception rolls the transaction back (the `await using` disposes it uncommitted) and the request ends in `500`: the code stays
unredeemed, so a retry works as a first try (criterion 17). Lock order (To verify: lock order): membership, account, client, grant rows;
the replaced grants are locked by their conditional update after the new grant's row. Member removal and company deletion (Task 17) lock the
company, then the membership (`FOR NO KEY UPDATE` by their delete), then grant rows; they never lock a client row, so there is no cycle with
this path. `block-client` (Task 18) locks the client, then grant rows.

`Program.cs`, in the block that maps while the feature is on: `app.MapPost(McpPaths.Token, AgentTokenEndpoint.HandleAsync).ExcludeFromDescription();`.
`OpenIddictSetup.cs`: `.AddEventHandler(OAuthFormRequestHandler.Descriptor)`, `.AddEventHandler(AgentTokenClientCheck.Descriptor)` and
`.AddEventHandler(AgentTokenScopeHandler.Descriptor)` beside `McpTokenSwitch`; token endpoint passthrough is on already (the JSON refresh
uses it).

`tests/Auth.IntegrationTests/ErrorCatalogTests.cs`: the doc comment of `OpenIddictCodes` (lines 26 and 27, spec 0022) says no request can
produce `invalid_client` or `unsupported_grant_type`. With MCP on, `/auth/oauth/token` answers both. Replace the sentence that starts
`invalid_client and unsupported_grant_type are not here` and ends `A_client_id_or_a_grant_type_in_the_request_never_reaches_OpenIddict).`
with:

```csharp
    /// invalid_client and unsupported_grant_type are not here: no request to these token endpoints can produce them (see
    /// A_client_id_or_a_grant_type_in_the_request_never_reaches_OpenIddict). The agents' token endpoint /auth/oauth/token (spec 0023, MCP on)
    /// answers both; its answers are OAuth's own and are not in the OpenAPI document.
```

Change nothing else in that file. The catalog test still probes `/auth/login` and stays green.

- [ ] **Step 5: Run them and see them pass**

Run: build; `--filter-class "*AgentTokenEndpointTests"`, `"*AgentTokenAtomicityTests"`, `"*AgentTokenClaimsTests"`,
`"*AgentGrantReplacementTests"`, `"*AgentCodeRedemptionChecksTests"`, `"*ErrorCatalogTests"`, `"*AgentConsentApiTests"`, `"*McpCorsTests"`, `"*McpFeatureOffTests"`, `"*McpExistingFlowsTests"`,
`"*McpExistingFlowsOnTests"`, `"*LoginTests"`, `"*RefreshTests"`. Expected: green.

Teeth:
- `A_failed_redemption_changes_nothing_and_a_retry_succeeds` goes red when `AgentSignInResult` commits before `Results.SignIn`.
- `A_second_redemption_is_invalid_grant_and_revokes_the_first_tokens` goes red when the grant check accepts `FirstUsedAt` set at a code.
- `Two_first_redemptions_for_one_client_at_once_both_succeed...` goes red (a unique index violation, `500`) when the client lock is
  `FOR SHARE` at a first redemption, on every run (the pause decides the order; see the note after `AgentGrantReplacementTests`).
- `A_concurrent_second_redemption_ends_the_grant` goes red when the check answers a first redemption with `FirstUsedAt` set by
  `GrantCheck.Failed()` without a reason (the grant stays live and the first tokens keep working).
- `A_membership_removed_after_the_code...` goes red when the result of `SpaceLocks.HoldAsync` is ignored; `A_password_change_after_the_code...`
  when step 4 (the stamp) is removed; `A_grant_past_its_expiry...` when the `ExpiresAt` check is removed;
  `A_client_blocked_after_the_token_handler...` when the `BlockedAt` check under the client lock is removed (the handler alone misses it);
  `A_company_deleted_after_the_code...` (`500`) when the first `seen is null` check is removed.
- `The_right_form_answers_the_token_shape_with_no_cookie` and `The_scope_member_names_the_tokens_permissions...` go red when
  `AgentTokenScopeHandler` is not registered.
- `A_duplicated_parameter_is_invalid_request` goes red when the `Count != 1` check is removed. `A_body_over_8_kib_is_invalid_request`
  is answered by the `ContentLength` guard; the `FormReader` limits are a second wall behind it.
- `An_old_grant_ended_by_a_password_change_is_replaced_without_an_index_violation` goes red when `ReplaceOlderAsync` filters on a `valid`
  authorization.
- `A_resource_in_other_case_is_the_same_resource` goes red when the endpoint compares `request.Resource` without `Normalize`.
- `The_token_holds_exactly_the_claims_of_the_table` goes red when `AgentPrincipal.Create` adds `SetScopes(...)`.

- [ ] **Step 6: Hand back** (the orchestrator commits `feat(mcp): the token endpoint, code redemption in one transaction`)

---

### Task 16: Refresh: the grant check, reuse, audience

Criteria 19, 20 and 21. A refresh runs the same check as a redemption (Task 15). This task adds the reuse audit for agents, the second
resource, and the cases that end a grant.

**Files:**
- Modify: `src/Auth.Server/Sessions/RefreshReuseAuditHandler.cs` (the grant's company), `tests/Auth.IntegrationTests/Infrastructure/AgentTestBase.cs`
  (constructor parameter `secondResource`; helpers `IsLiveAsync`, `RemoveMemberThroughTheServiceAsync`, `ChangePasswordAsync`,
  `ResetPasswordAsync`), `tests/Auth.IntegrationTests/Infrastructure/AuthAppFactory.cs` (`McpResourceB`)
- Test: `tests/Auth.IntegrationTests/AgentRefreshTests.cs`, `AgentGrantCheckTests.cs`, `AgentAudienceTests.cs`

**Interfaces:**
- Consumes: Task 15's endpoint and helpers; `SettingsApi.ChangePassword(HttpClient, Session, string current, string next)` (spec 0012's
  `POST /auth/account/password`, as `AccountPasswordTests` calls it); `AccountApi.Forgot`, `AccountApi.Reset`, `MailTestBase.DispatchAsync`
  and `MailTestBase.TokenIn` (as `ResetPasswordTests.ResetTokenAsync` uses them); `MemberService.RemoveAsync(Actor, Guid, Guid, bool,
  CancellationToken)` (as `AccountDeletionRecountTests` calls it); `TenancyTestBase.AddLaterMembershipAsync`; `AccessTokens.Array`.
- Produces: `AgentTestBase(..., string? secondResource = null)`; `AuthAppFactory.McpResourceB = "http://localhost:8080/mcp-b"`;
  `AgentTestBase.IsLiveAsync(Guid grantId)`, `RemoveMemberThroughTheServiceAsync(Guid company, Guid userId)`,
  `ChangePasswordAsync(SessionApi.Session)`, `ResetPasswordAsync(string email)`.

- [ ] **Step 1: Write the failing tests**

`AgentTestBase`: add the constructor parameter `string? secondResource = null`; when given, call
`Factory.WithSetting(McpSettings.ResourcesKey + ":1", secondResource)` after `WithMcp`. `AuthAppFactory`: `public const string McpResourceB =
"http://localhost:8080/mcp-b";`.

The test project's implicit usings do not hold `System.Net.Http.Json` (`ApiKeyLogTests` adds it by hand), so every class below that calls
`ReadFromJsonAsync` or `JsonContent.Create` has `using System.Net.Http.Json;` in its header.

`tests/Auth.IntegrationTests/AgentRefreshTests.cs`:

```csharp
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Sessions;
using Microsoft.EntityFrameworkCore;
using OpenIddict.EntityFrameworkCore.Models;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 20: refresh rotation, reuse, and the person flows refusing an agent's refresh token.</summary>
public sealed class AgentRefreshTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task Three_refreshes_rotate_and_keep_the_grants_authorization()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        var refresh = tokens.RefreshToken;
        var before = await InDbAsync(db => db.Set<OpenIddictEntityFrameworkCoreAuthorization>()
            .CountAsync(TestContext.Current.CancellationToken));

        for (var i = 0; i < 3; i++)
        {
            using var response = await RefreshAsync(refresh, coded.Started.ClientId);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var next = (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken))
                .GetProperty("refresh_token").GetString()!;
            Assert.NotEqual(refresh, next);
            refresh = next;
        }

        var grant = await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken));
        var subject = grant.UserId.ToString();
        var clientId = coded.Started.ClientId;
        var tokenRows = await InDbAsync(db => db.Set<OpenIddictEntityFrameworkCoreToken>().AsNoTracking()
            .Where(t => t.Type == "refresh_token" && t.Subject == subject && t.Application!.ClientId == clientId)
            .Select(t => t.Authorization!.Id).ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal(4, tokenRows.Count);   // the first refresh token and the three rotated ones
        Assert.Equal([grant.AuthorizationId], tokenRows.Distinct());
        Assert.Equal(before, await InDbAsync(db => db.Set<OpenIddictEntityFrameworkCoreAuthorization>()
            .CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task Reuse_after_the_leeway_revokes_the_grant_and_records_the_grants_company()
    {
        // The person signs in to their first company and approves the agent in a second one joined later, so the grant's company and
        // the sign-in space differ (ReadSignInSpaceAsync puts a chosen membership first, then the earliest joined).
        var (signedIn, userId, session) = await PersonAsync();
        var company = await CreateCompanyAsync("Second");
        await AddLaterMembershipAsync(userId, company, "admin");
        Assert.Equal(signedIn, (await TenantOfAsync(userId)).CompanyId);
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        using (await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId))
        {
        }

        Clock.Advance(SessionPolicy.ReuseLeeway + TimeSpan.FromSeconds(1));
        using var reuse = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);

        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(reuse));
        var row = await SingleAsync("refresh.reuse_detected");
        Assert.Equal(company, row.OrgId);
        Assert.NotEqual(signedIn, row.OrgId);
        Assert.Equal(userId, row.SubjectUserId);
        Assert.Contains(tokens.GrantId.ToString(), row.Details, StringComparison.Ordinal);
        Assert.Contains(coded.Started.ClientId, row.Details, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/auth/refresh")]
    [InlineData("/auth/switch")]
    public async Task An_agents_refresh_token_as_auth_rt_gets_the_unknown_cookie_answer(string path)
    {
        var (company, _, session) = await PersonAsync();
        var tokens = await TokensAsync(await CodeAsync(session, company));

        using var agent = await SendWithCookieAsync(path, tokens.RefreshToken, company);
        using var unknown = await SendWithCookieAsync(path, "unknown-refresh-token", company);

        Assert.Equal(unknown.StatusCode, agent.StatusCode);
        Assert.Equal(await unknown.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            await agent.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(unknown.Headers.Contains("Set-Cookie"), agent.Headers.Contains("Set-Cookie"));
    }

    private async Task<HttpResponseMessage> SendWithCookieAsync(string path, string refreshToken, Guid company)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = path.EndsWith("switch", StringComparison.Ordinal) ? JsonContent.Create(new { org_id = company.ToString() }) : null,
        };
        request.Headers.TryAddWithoutValidation("Cookie", $"{SessionApi.CookieName}={refreshToken}");
        return await Client.SendAsync(request, TestContext.Current.CancellationToken);
    }
}
```

The unknown cookie answer is compared to an actual unknown cookie, not to a pinned body, so the test does not depend on the text. (The
principal built by hand with `grant_id` and the four `session_*` claims is Task 6's `RefreshSessionGuardTests`.)

`tests/Auth.IntegrationTests/AgentGrantCheckTests.cs`:

```csharp
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 21: the grant check at refresh. "Not listed" is asserted on the row's liveness (Task 17 adds the lists).</summary>
public sealed class AgentGrantCheckTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task After_a_demotion_the_next_token_lacks_the_permission()
    {
        var (company, userId, session) = await PersonAsync("member@acme.test", "reports:read", "reports:approve");
        var coded = await CodeAsync(session, company, null, "reports:read", "reports:approve");
        var tokens = await TokensAsync(coded);
        await SetMemberRoleAsync(userId, await AddRoleAsync(company, "Readers", "reports:read"));

        using var response = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);

        Assert.Equal("reports:read", (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken))
            .GetProperty("scope").GetString());
    }

    [Fact]
    public async Task After_a_promotion_the_next_token_does_not_gain_a_permission_the_grant_lacks()
    {
        var (company, userId, session) = await PersonAsync("member@acme.test", "reports:read");
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        await SetMemberRoleAsync(userId, await AddRoleAsync(company, "Both", "reports:read", "reports:approve"));

        using var response = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);

        Assert.Equal("reports:read", (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken))
            .GetProperty("scope").GetString());
    }

    [Fact]
    public async Task A_demotion_to_none_still_issues_a_token_with_no_permissions()
    {
        var (company, userId, session) = await PersonAsync("member@acme.test", "reports:read");
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        await SetMemberRoleAsync(userId, await AddRoleAsync(company, "None", "templates:manage"));

        using var response = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(string.Empty, body.TryGetProperty("scope", out var scope) ? scope.GetString() : string.Empty);
        var access = body.GetProperty("access_token").GetString()!;
        Assert.Empty(AccessTokens.Array(access, "permissions"));   // still a JSON array, as the contract says
    }

    public static TheoryData<string> Endings =>
        ["member_removed", "password_changed", "password_reset", "refresh_reused", "code_redeemed_twice", "expired", "client_blocked"];

    [Theory]
    [MemberData(nameof(Endings))]
    public async Task A_refresh_after_an_ending_is_invalid_grant_and_the_grant_is_not_live(string ending)
    {
        var (company, userId, session) = await PersonAsync("member@acme.test", "reports:read");
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        var refresh = tokens.RefreshToken;
        switch (ending)
        {
            case "member_removed":
                await RemoveMemberThroughTheServiceAsync(company, userId);
                break;
            case "password_changed":
                await ChangePasswordAsync(session);
                break;
            case "password_reset":
                await ResetPasswordAsync("member@acme.test");
                break;
            case "refresh_reused":
                using (await RefreshAsync(refresh, coded.Started.ClientId)) { }
                Clock.Advance(TimeSpan.FromSeconds(16));
                using (await RefreshAsync(refresh, coded.Started.ClientId)) { }
                break;
            case "code_redeemed_twice":
                using (await TokenAsync(CodeForm(coded))) { }
                break;
            case "expired":
                for (var day = 0; day < 91; day += 13)
                {
                    Clock.Advance(TimeSpan.FromDays(13));
                    using var step = await RefreshAsync(refresh, coded.Started.ClientId);
                    if (step.StatusCode != HttpStatusCode.OK)
                    {
                        break;
                    }

                    refresh = (await step.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken))
                        .GetProperty("refresh_token").GetString()!;
                }

                break;
            default:
                await InDbAsync(db => db.AgentClients.ExecuteUpdateAsync(s => s.SetProperty(c => c.BlockedAt, Clock.GetUtcNow()),
                    TestContext.Current.CancellationToken));
                break;
        }

        using var response = await RefreshAsync(refresh, coded.Started.ClientId);

        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(response));
        Assert.False(await IsLiveAsync(tokens.GrantId));
    }
}
```

`AgentTestBase` gains, for this class and Task 17:

```csharp
    /// <summary>Spec 0023 → Connected agents: the five conditions of a live grant, read from the database.</summary>
    protected Task<bool> IsLiveAsync(Guid grantId)
    {
        var now = Clock.GetUtcNow();
        return InDbAsync(db => db.AgentGrants.AsNoTracking().AnyAsync(g => g.Id == grantId && g.FirstUsedAt != null && g.RevokedAt == null
            && g.ExpiresAt > now && g.RefreshExpiresAt > now
            && db.Set<OpenIddict.EntityFrameworkCore.Models.OpenIddictEntityFrameworkCoreAuthorization>()
                .Any(a => a.Id == g.AuthorizationId && a.Status == "valid"), TestContext.Current.CancellationToken));
    }

    /// <summary>Removes a member the way the operator's remove-member command does (force: the last admin may go too).</summary>
    protected async Task RemoveMemberThroughTheServiceAsync(Guid company, Guid userId)
    {
        using var scope = Factory.Services.CreateScope();
        var outcome = await scope.ServiceProvider.GetRequiredService<MemberService>()
            .RemoveAsync(Actor.Operator, company, userId, force: true, TestContext.Current.CancellationToken);
        Assert.True(outcome.Succeeded, outcome.Error);
    }

    /// <summary>Changes the person's password through spec 0012's endpoint, as <c>AccountPasswordTests</c> does.</summary>
    protected async Task ChangePasswordAsync(SessionApi.Session session)
    {
        using var response = await SettingsApi.ChangePassword(Client, session, UserPassword, UserPassword + "-changed");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>Resets the password through the mail link, as <c>ResetPasswordTests</c> does.</summary>
    protected async Task ResetPasswordAsync(string email)
    {
        using (var forgot = await AccountApi.Forgot(Client, email))
        {
            await AccountApi.AssertEmptyAsync(forgot, HttpStatusCode.Accepted);
        }

        await DispatchAsync();
        using var reset = await AccountApi.Reset(Client, TokenIn(Mail.Sent[^1]), UserPassword + "-reset");
        await AccountApi.AssertEmptyAsync(reset, HttpStatusCode.NoContent);
    }
```

`AgentTestBase` adds `using System.Net;` and `using Auth.Server.Tenancy;` (for `MemberService` and `Actor`, `src/Auth.Server/Tenancy/Actor.cs`)
if it lacks them (it already has `Microsoft.Extensions.DependencyInjection`). The three account helpers copy what the existing tests do
(`AccountPasswordTests` line 108, `ResetPasswordTests.ResetTokenAsync`, `AccountDeletionRecountTests` line 21); no private helper is moved.
The idle test (`A_grant_idle_for_more_than_14_days_is_not_live_and_the_pruner_records_idle`) needs `RunAgentPrunerAsync` and
`AgentGrant.ReasonIdle` from Task 17, so it is written there, in `AgentClientPrunerTests` (Task 17 Step 1). The `expired` case
walks the clock past 90 days in 13-day steps so the refresh slide never lapses first;
the refresh at day 91 is the one refused. `member_removed` passes here through the check alone (the membership lock fails, so the
refresh revokes the grant with `membership_ended`); Task 17 makes the removal itself end the grant, and its own test pins that.

`tests/Auth.IntegrationTests/AgentAudienceTests.cs`:

```csharp
using Auth.IntegrationTests.Infrastructure;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 19: two configured resources; a token for A has aud A only, and a refresh for B is invalid_grant.</summary>
public sealed class AgentAudienceTests(PostgresFixture postgres, KeyMaterialFixture keys)
    : AgentTestBase(postgres, keys, secondResource: AuthAppFactory.McpResourceB)
{
    [Fact]
    public async Task A_token_for_a_has_aud_a_and_a_refresh_for_b_is_invalid_grant()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);

        Assert.Equal([AuthAppFactory.McpResource], new JsonWebTokenHandler().ReadJsonWebToken(tokens.AccessToken).Audiences);
        using var response = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId, resource: AuthAppFactory.McpResourceB);
        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(response));
    }

    [Fact]
    public async Task A_token_for_b_has_aud_b()
    {
        var (company, _, session) = await PersonAsync();
        var client = await RegisterAsync();
        var coded = await CodeAsync(session, company, Query(client) with { Resource = AuthAppFactory.McpResourceB });

        var tokens = await TokensAsync(coded);

        Assert.Equal([AuthAppFactory.McpResourceB], new JsonWebTokenHandler().ReadJsonWebToken(tokens.AccessToken).Audiences);
    }
}
```

- [ ] **Step 2: Run them and see them fail**

Run: build; `--filter-class "*AgentRefreshTests"`. Expected: `Reuse_after_the_leeway_revokes_the_grant_and_records_the_grants_company`
is red: `OrgId` is the person's sign-in space (the handler's `else` branch), and `Details` lacks `grant_id`.

- [ ] **Step 3: Write the code**

`RefreshReuseAuditHandler.HandleAsync` already declares `Guid? companyId;` and `string? companyName;` and then has
`if (context.Principal is { } principal && SessionCompany.Read(principal) is { } session)` with an `else` that reads
`memberships.ReadSignInSpaceAsync`. Replace that one `if` line with the agent branch below plus `else if (...)` on the same condition, so
the two existing bodies stay as they are:

```csharp
            IReadOnlyDictionary<string, object?>? details = null;
            if (context.Principal is { } agent && Guid.TryParse(agent.GetClaim(Agents.AgentClaims.GrantId), out var grantId))
            {
                // Spec 0023: an agent's grant names its company; the person's sign-in space is not the agent's.
                var grant = await db.AgentGrants.AsNoTracking().Where(g => g.Id == grantId)
                    .Select(g => new { g.CompanyId, Name = db.Companies.Where(c => c.Id == g.CompanyId).Select(c => c.Name).FirstOrDefault() })
                    .FirstOrDefaultAsync(context.CancellationToken);
                companyId = grant?.CompanyId;
                companyName = grant?.Name;
                details = new Dictionary<string, object?> { ["grant_id"] = grantId, ["client_id"] = agent.GetClaim(Agents.AgentClaims.ClientId) };
            }
            else if (context.Principal is { } principal && SessionCompany.Read(principal) is { } session)
            {
                // the existing body, unchanged
            }
            else
            {
                // the existing body, unchanged
            }
```

In the `AuditEntry` initializer, add `Details = details,` after the line `OrgName = companyName,`. The two declarations stay where they
are. OpenIddict revokes the
authorization on reuse (as for persons), so the grant stops being live at once; `AgentGrantPruner` later records `ended`.

Nothing else changes: the refresh path is Task 15's code with `firstRedemption: false`.

- [ ] **Step 4: Run them and see them pass**

Run: build; `--filter-class "*AgentRefreshTests"`, `"*AgentGrantCheckTests"`, `"*AgentAudienceTests"`, `"*RefreshSessionGuardTests"`,
`"*RefreshReuse*"` (the existing class: `ls tests/Auth.IntegrationTests | grep -i reuse`). Expected: green.

Teeth:
- `Reuse_after_the_leeway_revokes_the_grant_and_records_the_grants_company` goes red when the agent branch is removed.
- `After_a_promotion_the_next_token_does_not_gain...` goes red when step 6 of the check uses `tenant.Permissions` instead of
  `grant.Permissions`.
- `A_refresh_after_an_ending_is_invalid_grant...("password_changed")` goes red when the security stamp comparison is removed and the
  authorization check is removed together (either one alone keeps it green: that is the defence in depth; record both runs).
- `A_token_for_a_has_aud_a_and_a_refresh_for_b_is_invalid_grant` goes red when the endpoint ignores `request.Resource`.
- `Three_refreshes_rotate_and_keep_the_grants_authorization` goes red when a refresh signs in without the stored authorization id (a new
  authorization per rotation).
- `A_demotion_to_none_still_issues_a_token_with_no_permissions` goes red when step 6 of the check keeps `grant.Permissions` without the
  intersection.

- [ ] **Step 5: Hand back** (the orchestrator commits `feat(mcp): refresh, reuse in the grant's company, two resources`)

---

### Task 17: Lists, revocation and the pruner

Criteria 22 and 23 (the lists and `DELETE`), and criterion 11's pruner cases. A member removed or a company deleted ends the grants in
the same transaction. `AgentGrantPruner` records the end of grants that stopped being live and deletes unused clients. Review Focus 5
belongs here.

**Files:**
- Create: `src/Auth.Server/Agents/AgentGrantEndpoints.cs`, `AgentGrantPruner.cs`, `AgentGrantPruningService.cs`
- Modify: `src/Auth.Server/Agents/AgentGrantRevoker.cs` (`RevokeInCompanyAsync`), `src/Auth.Server/Tenancy/MemberService.cs`,
  `src/Auth.Server/Tenancy/CompanyDeletionService.cs`, `src/Auth.Server/Tenancy/TenancyServices.cs` (the revoker's registration moves
  here), `src/Auth.Server/Program.cs` (map the lists while on; the hosted service always, it does nothing while off),
  `tests/Auth.IntegrationTests/Infrastructure/AgentTestBase.cs` (helpers below, and
  `WithoutHostedService<AgentGrantPruningService>()`), `AgentTokenClaimsTests.cs` (the `/auth/account/agents` case). Task 10's
  `AgentClientStore.UpdateFromDocumentAsync` already writes the fetch time into `RegisteredAt` (Task 10), so no Task 10 file changes here.
- Test: `tests/Auth.IntegrationTests/AgentGrantListTests.cs`, `AgentRevocationTests.cs`, `AgentClientPrunerTests.cs`,
  `AgentClientPrunerRaceTests.cs`

**Interfaces:**
- Consumes: `AgentGrantRevoker` (Task 15), `CompanyAccess.AuthorizeAsync`, `ApiResults`, `TenancyErrors`, `PermissionCatalog.MembersManage`,
  `CompanyDeletionService.DeleteAsync(Actor, Guid, string confirmName, CancellationToken, ...)`, `TokenPruner.PruneOnceAsync`,
  `StatementPause` (Task 15), `HeldLock.WaitForWaitersAsync`, `PersonalSpaces.Add`, `SessionApi.SwitchOk`.
- Produces:
  - `AgentGrantEndpoints.MapAgentGrants(this IEndpointRouteBuilder)`: `GET`/`DELETE /auth/account/agents[/{id}]`, `GET`/`DELETE /auth/org/agents[/{id}]`.
  - `AgentGrantView` (`id`, `client` {`id`, `name`, `method`, `verified_host`}, `org_id`, `org_name`, `resource`, `permissions`, `created_at`,
    `last_used_at`, `expires_at`, and `member` {`user_id`, `email`} on the org list only), `AgentGrantList(IReadOnlyList<AgentGrantView> Agents)`.
  - `AgentGrants.Live(IQueryable<AgentGrant>, AuthDbContext, DateTimeOffset now)`: the one query of a live grant.
  - `AgentGrantRevoker.RevokeInCompanyAsync(Guid companyId, Guid? userId, Guid? actorUserId, CancellationToken)`: `membership_ended`.
  - `AgentGrantPruner.RunAsync(CancellationToken)` returns `AgentPruneCounts(int Requests, int Unredeemed, int Ended, int Clients)`.
  - Tests: `AgentTestBase.RunAgentPrunerAsync()`, `AgentsAsync(SessionApi.Session, string path)`, `SendAsync(HttpMethod, string path,
    string? access, string? refresh)`, `PersonalSpaceAsync(Guid userId)`, `DeleteCompanyThroughTheServiceAsync(Guid company, string name)`.

- [ ] **Step 1: Write the failing tests**

`AgentTestBase`, add:

```csharp
    protected async Task<AgentPruneCounts> RunAgentPrunerAsync()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AgentGrantPruner>().RunAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>A call of Auth Core's own API as a signed-in person makes it: the bearer token and the auth_rt cookie.</summary>
    protected async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? access, string? refresh)
    {
        using var request = SettingsApi.Request(method, path, access, refresh);
        return await Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    protected async Task<List<JsonElement>> AgentsAsync(SessionApi.Session session, string path)
    {
        using var response = await SendAsync(HttpMethod.Get, path, session.AccessToken, session.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return [.. (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken)).GetProperty("agents").EnumerateArray()];
    }

    /// <summary>Gives the person a personal space, straight in the database, and returns its id.</summary>
    protected Task<Guid> PersonalSpaceAsync(Guid userId) =>
        InDbAsync(async db =>
        {
            var space = PersonalSpaces.Add(db, userId, StorableTime.Now(Clock));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            return space;
        });

    /// <summary>Deletes a company the way the operator's delete-org command does: through CompanyDeletionService.</summary>
    protected async Task DeleteCompanyThroughTheServiceAsync(Guid company, string name)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var outcome = await scope.ServiceProvider.GetRequiredService<CompanyDeletionService>()
            .DeleteAsync(Actor.Operator, company, name, TestContext.Current.CancellationToken);
        Assert.True(outcome.Succeeded, outcome.Error);
    }
```

`SettingsApi.Request(HttpMethod, string path, string? accessToken, string? refreshToken, string? binding = null, HttpContent? content =
null)` returns the request (`tests/Auth.IntegrationTests/Infrastructure/SettingsApi.cs:21`); `SendAsync` sends it. `PersonalSpaces.Add`
(`src/Auth.Server/Tenancy/PersonalSpaces.cs:17`) returns the new space's id. `AgentTestBase` adds `using System.Net.Http.Json;`,
`using System.Text.Json;`, `using Auth.Server.Email;` (for `StorableTime`) and `using Auth.Server.Tenancy;` if it lacks them.

`AgentTestBase`'s constructor chains `.WithoutHostedService<AgentGrantPruningService>()` after `WithMcp(...)`, as `AuditTestBase` does
for `AuditPruningService`: the tests move the fake clock by days, and the service's `PeriodicTimer` runs on the same clock, so it would
race with `RunAgentPrunerAsync`. The line belongs to this task because `WithoutHostedService` throws when the service is not registered,
and Step 3 registers it. `AgentClientPrunerTests.The_pruning_service_is_part_of_the_host_and_runs_every_ten_minutes` builds a host
that keeps it.

`tests/Auth.IntegrationTests/AgentGrantListTests.cs`:

```csharp
using System.Net;
using Auth.IntegrationTests.Infrastructure;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 22.</summary>
public sealed class AgentGrantListTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task The_account_list_shows_live_grants_across_companies_newest_first()
    {
        var (company, userId, session) = await PersonAsync();
        var personal = await PersonalSpaceAsync(userId);
        var first = await TokensAsync(await CodeAsync(session, company));
        Clock.Advance(TimeSpan.FromMinutes(1));
        var second = await TokensAsync(await CodeAsync(session, personal));
        await CodeAsync(session, company);   // approved, never redeemed: not listed

        var agents = await AgentsAsync(session, "/auth/account/agents");

        Assert.Equal([second.GrantId.ToString(), first.GrantId.ToString()], agents.Select(a => a.GetProperty("id").GetString()));
        var item = agents[1];
        Assert.Equal(["client", "created_at", "expires_at", "id", "last_used_at", "org_id", "org_name", "permissions", "resource"],
            item.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["id", "method", "name", "verified_host"],
            item.GetProperty("client").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["reports:read"], item.GetProperty("permissions").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task The_org_list_needs_members_manage_and_shows_the_member()
    {
        var (company, _, admin) = await PersonAsync("boss@acme.test");
        var member = await AddMemberAsync(company, "member@acme.test", "user");
        await SetMemberRoleAsync(member, await AddRoleAsync(company, "Readers", "reports:read"));
        var memberSession = await SessionApi.LoginAsync(Client, "member@acme.test", UserPassword);
        await TokensAsync(await CodeAsync(memberSession, company));

        var agents = await AgentsAsync(admin, "/auth/org/agents");
        using var refused = await SendAsync(HttpMethod.Get, "/auth/org/agents", memberSession.AccessToken, memberSession.RefreshToken);

        var item = Assert.Single(agents);
        Assert.Equal("member@acme.test", item.GetProperty("member").GetProperty("email").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }

    [Fact]
    public async Task The_org_list_in_a_personal_space_is_forbidden()
    {
        var (_, userId, session) = await PersonAsync();
        var personal = await SessionApi.SwitchOk(Client, session.RefreshToken, await PersonalSpaceAsync(userId));

        using var response = await SendAsync(HttpMethod.Get, "/auth/org/agents", personal.AccessToken, personal.RefreshToken);

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, "forbidden");
    }

    [Fact]
    public async Task The_org_list_never_shows_another_companys_grant()
    {
        var (_, _, first) = await PersonAsync("first@acme.test");
        var (other, _, second) = await PersonAsync("second@acme.test");
        await TokensAsync(await CodeAsync(second, other));

        Assert.Empty(await AgentsAsync(first, "/auth/org/agents"));
    }
}
```

A person made by `PersonAsync` has no personal space (`AddMemberAsync` makes the account with the one membership), so
`PersonalSpaceAsync` adds one; `SessionApi.SwitchOk` (`Infrastructure/SessionApi.cs:72`) switches to it.

`tests/Auth.IntegrationTests/AgentRevocationTests.cs`:

```csharp
using System.Net;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.EntityFrameworkCore.Models;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 23: DELETE, member removal and company deletion.</summary>
public sealed class AgentRevocationTests : AgentTestBase
{
    private readonly StatementPause _pause = new("SELECT * FROM \"AgentGrants\" WHERE \"Id\"");

    public AgentRevocationTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        Factory.WithServices(services => services.ConfigureDbContext<AuthDbContext>(options => options.AddInterceptors(_pause)));
    }

    [Fact]
    public async Task The_person_disconnects_an_agent()
    {
        var (company, userId, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);

        using var response = await SendAsync(HttpMethod.Delete, $"/auth/account/agents/{tokens.GrantId}", session.AccessToken, session.RefreshToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using var refresh = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);
        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(refresh));
        var row = await SingleAsync("agent.grant_revoked");
        Assert.Equal(userId, row.ActorUserId);
        Assert.Contains("\"person\"", row.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_admin_disconnects_a_members_agent()
    {
        var (company, adminId, admin) = await PersonAsync("boss@acme.test");
        var member = await AddMemberAsync(company, "member@acme.test", "user");
        await SetMemberRoleAsync(member, await AddRoleAsync(company, "Readers", "reports:read"));
        var memberSession = await SessionApi.LoginAsync(Client, "member@acme.test", UserPassword);
        var tokens = await TokensAsync(await CodeAsync(memberSession, company));

        using var response = await SendAsync(HttpMethod.Delete, $"/auth/org/agents/{tokens.GrantId}", admin.AccessToken, admin.RefreshToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var row = await SingleAsync("agent.grant_revoked");
        Assert.Equal(adminId, row.ActorUserId);
        Assert.Contains("\"admin\"", row.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_persons_grant_and_another_companys_grant_are_404()
    {
        var (_, _, first) = await PersonAsync("first@acme.test");
        var (other, _, second) = await PersonAsync("second@acme.test");
        var theirs = await TokensAsync(await CodeAsync(second, other));

        using var mine = await SendAsync(HttpMethod.Delete, $"/auth/account/agents/{theirs.GrantId}", first.AccessToken, first.RefreshToken);
        using var org = await SendAsync(HttpMethod.Delete, $"/auth/org/agents/{theirs.GrantId}", first.AccessToken, first.RefreshToken);

        await TenancyApi.AssertErrorAsync(mine, HttpStatusCode.NotFound, "not_found");
        await TenancyApi.AssertErrorAsync(org, HttpStatusCode.NotFound, "not_found");
    }

    [Fact]
    public async Task Removing_a_member_ends_their_grants_in_the_same_transaction()
    {
        var (company, adminId, admin) = await PersonAsync("boss@acme.test");
        var member = await AddMemberAsync(company, "member@acme.test", "user");
        await SetMemberRoleAsync(member, await AddRoleAsync(company, "Readers", "reports:read"));
        await PersonalSpaceAsync(member);   // the account outlives the removal, so its grant row stays to be read
        var tokens = await TokensAsync(await CodeAsync(await SessionApi.LoginAsync(Client, "member@acme.test", UserPassword), company));

        using var removed = await SendAsync(HttpMethod.Delete, $"/auth/org/members/{member}", admin.AccessToken, admin.RefreshToken);

        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        var grant = await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(g => g.Id == tokens.GrantId, TestContext.Current.CancellationToken));
        Assert.Equal(AgentGrant.ReasonMembershipEnded, grant.RevokedReason);
        Assert.Equal(adminId, (await SingleAsync("agent.grant_revoked")).ActorUserId);
    }

    [Fact]
    public async Task Deleting_a_company_ends_every_grant_in_it()
    {
        var (company, userId, session) = await PersonAsync();
        await PersonalSpaceAsync(userId);   // the account outlives the company, and with it the authorization
        var tokens = await TokensAsync(await CodeAsync(session, company));
        var authorizationId = await InDbAsync(db => db.AgentGrants.Where(g => g.Id == tokens.GrantId).Select(g => g.AuthorizationId)
            .SingleAsync(TestContext.Current.CancellationToken));

        await DeleteCompanyThroughTheServiceAsync(company, "Acme person@acme.test");

        var row = await SingleAsync("agent.grant_revoked");
        Assert.Equal(company, row.OrgId);
        Assert.Equal(userId, row.SubjectUserId);
        Assert.Contains("\"membership_ended\"", row.Details, StringComparison.Ordinal);
        Assert.Contains(tokens.GrantId.ToString(), row.Details, StringComparison.Ordinal);
        // The authorization outlives the cascade of the grant row; it must be revoked, never left valid with no grant.
        Assert.Equal("revoked", await InDbAsync(db => db.Set<OpenIddictEntityFrameworkCoreAuthorization>()
            .Where(a => a.Id == authorizationId).Select(a => a.Status).SingleAsync(TestContext.Current.CancellationToken)));
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));   // cascade from the company
    }

    [Fact]
    public async Task A_refresh_and_a_member_removal_at_once_both_finish_and_the_grant_ends()
    {
        var (company, _, admin) = await PersonAsync("boss@acme.test");
        var member = await AddMemberAsync(company, "member@acme.test", "user");
        await SetMemberRoleAsync(member, await AddRoleAsync(company, "Readers", "reports:read"));
        await PersonalSpaceAsync(member);
        var coded = await CodeAsync(await SessionApi.LoginAsync(Client, "member@acme.test", UserPassword), company);
        var tokens = await TokensAsync(coded);

        // The refresh holds the membership (key share) and the client row (share), and waits before it locks the grant row.
        _pause.Arm();
        var refresh = RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);
        await _pause.Reached;
        // The removal takes the company lock, then waits at the membership delete behind the refresh's key share.
        var removal = SendAsync(HttpMethod.Delete, $"/auth/org/members/{member}", admin.AccessToken, admin.RefreshToken);
        await HeldLock.WaitForWaitersAsync(Factory, 1, removal);
        _pause.Release();

        using var refreshed = await refresh;
        using var removed = await removal;   // no deadlock: PostgreSQL would have ended one of the two with 40P01

        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);   // it ran under the membership before the removal could delete it
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        var grant = await InDbAsync(db => db.AgentGrants.AsNoTracking().SingleAsync(g => g.Id == tokens.GrantId, TestContext.Current.CancellationToken));
        Assert.Equal(AgentGrant.ReasonMembershipEnded, grant.RevokedReason);
    }
}
```

`A_refresh_and_a_member_removal_at_once_both_finish_and_the_grant_ends` is the lock-order test. The refresh locks the membership
(`FOR KEY SHARE`), the account, the client row, then the grant row (Task 15's `AgentGrantCheck`). The removal deletes the membership
first and revokes after (Step 3), so it waits at the membership behind the refresh and never holds a grant row the refresh needs. With the
revocation before the membership delete, the removal would hold the grant row while it waits for the membership, the refresh would wait
for the grant row, and PostgreSQL would end one of them with a deadlock (`40P01`): the test goes red. The pause decides the order, and
`WaitForWaitersAsync` proves the removal is waiting; no retry, no sleep. The fragment matches only the locked read of Task 15's check
(`SELECT * FROM "AgentGrants" WHERE "Id" = ... FOR UPDATE`, wrapped by EF in a sub-query); the unlocked read before it is written by EF
with an alias and does not match. The removal goes through the HTTP endpoint because `HeldLock.WaitForWaitersAsync` takes
`Task<HttpResponseMessage>` (`Infrastructure/HeldLock.cs:191`).

The removal and company-deletion tests give the person a personal space first. Without it the removal deletes the account (spec 0010),
the grant rows cascade from `AspNetUsers` (M8) and `AccountDeletion` deletes the person's authorizations
(`src/Auth.Server/Tenancy/AccountDeletion.cs:157-162`), so nothing would be left to read.

The member-removal path is `DELETE /auth/org/members/{userId}` with a bearer token only, as `AccountDeletionOnRemovalTests` (line 116)
calls it; no confirmation. Company deletion deletes the grant rows by cascade (Task 3, M8); the `agent.grant_revoked` rows and the
revocation of the OpenIddict authorizations are staged inside the deletion's transaction, so the audit keeps the end and no valid
authorization outlives its grant. `Deleting_a_company_ends_every_grant_in_it` runs the real `CompanyDeletionService` (the path of the
operator's `delete-org` and of `DELETE /auth/org`); `PersonAsync` names the company `"Acme " + email`. The raw `DeleteCompanyAsync` of
Task 14 skips the service and stays for Task 14's race only.

`tests/Auth.IntegrationTests/AgentClientPrunerTests.cs`:

```csharp
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Auth.Server.Sessions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 11 (the pruner) and Storage.</summary>
public sealed class AgentClientPrunerTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task A_dynamic_client_unused_for_an_hour_is_deleted()
    {
        var client = await RegisterAsync();
        Clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(1));

        await RunAgentPrunerAsync();

        Assert.Null(await ClientRowAsync(client));
    }

    [Fact]
    public async Task A_client_named_by_an_authorization_request_within_the_hour_is_kept()
    {
        var client = await RegisterAsync();
        Clock.Advance(TimeSpan.FromMinutes(50));
        await StartAsync(Query(client));
        Clock.Advance(TimeSpan.FromMinutes(20));

        await RunAgentPrunerAsync();

        Assert.NotNull(await ClientRowAsync(client));
    }

    [Fact]
    public async Task A_metadata_client_fetched_again_within_the_hour_is_kept()
    {
        var doc = FakeMetadataServer.Url();
        Metadata.Serve(doc);
        Assert.Null(await ResolveAsync(doc));
        Clock.Advance(TimeSpan.FromMinutes(61));   // past the copy's hour: the next naming fetches again
        Assert.Null(await ResolveAsync(doc));
        Clock.Advance(TimeSpan.FromMinutes(30));

        await RunAgentPrunerAsync();

        Assert.NotNull(await ClientRowAsync(doc));   // 91 minutes after registration, 30 after the last fetch
    }

    [Fact]
    public async Task A_client_whose_only_grant_was_revoked_13_days_ago_is_kept_and_at_15_days_is_deleted()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        await RevokeAsync(tokens.GrantId);
        // Unused for far longer than 90 days, so only the 14-day rule can keep it.
        await InDbAsync(db => db.AgentClients.ExecuteUpdateAsync(s => s.SetProperty(c => c.LastUsedAt, Clock.GetUtcNow().AddDays(-200))
            .SetProperty(c => c.RegisteredAt, Clock.GetUtcNow().AddDays(-200)), TestContext.Current.CancellationToken));

        Clock.Advance(TimeSpan.FromDays(13));
        await RunAgentPrunerAsync();
        Assert.NotNull(await ClientRowAsync(coded.Started.ClientId));

        Clock.Advance(TimeSpan.FromDays(2));
        await RunAgentPrunerAsync();
        Assert.Null(await ClientRowAsync(coded.Started.ClientId));
    }

    [Fact]
    public async Task A_redeemed_client_whose_grant_rows_are_gone_is_kept_until_90_days_after_its_last_use()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        await RevokeAsync(tokens.GrantId);
        Clock.Advance(TimeSpan.FromDays(15));
        await Factory.Services.GetRequiredService<TokenPruner>().PruneOnceAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));   // the cascade

        await RunAgentPrunerAsync();
        Assert.NotNull(await ClientRowAsync(coded.Started.ClientId));   // redeemed once: the 90-day rule, not the hour

        Clock.Advance(TimeSpan.FromDays(76));   // 91 days after the last use
        await RunAgentPrunerAsync();
        Assert.Null(await ClientRowAsync(coded.Started.ClientId));
    }

    [Fact]
    public async Task Token_pruning_keeps_a_live_grant_30_days_old()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        var refresh = tokens.RefreshToken;
        for (var step = 0; step < 2; step++)
        {
            Clock.Advance(TimeSpan.FromDays(13));
            using var response = await RefreshAsync(refresh, coded.Started.ClientId);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            refresh = (await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken))
                .GetProperty("refresh_token").GetString()!;
        }

        Clock.Advance(TimeSpan.FromDays(4));   // 30 days after consent
        await Factory.Services.GetRequiredService<TokenPruner>().PruneOnceAsync(TestContext.Current.CancellationToken);

        Assert.True(await IsLiveAsync(tokens.GrantId));
        using var after = await RefreshAsync(refresh, coded.Started.ClientId);
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
    }

    [Fact]
    public async Task A_grant_idle_for_more_than_14_days_is_not_live_and_the_pruner_records_idle()
    {
        var (company, _, session) = await PersonAsync();
        var tokens = await TokensAsync(await CodeAsync(session, company));
        Clock.Advance(TimeSpan.FromDays(14) + TimeSpan.FromMinutes(1));

        Assert.False(await IsLiveAsync(tokens.GrantId));
        await RunAgentPrunerAsync();
        Assert.Equal(AgentGrant.ReasonIdle, (await InDbAsync(db => db.AgentGrants.AsNoTracking()
            .SingleAsync(g => g.Id == tokens.GrantId, TestContext.Current.CancellationToken))).RevokedReason);
    }

    [Fact]
    public async Task The_pruning_service_is_part_of_the_host_and_runs_every_ten_minutes()
    {
        await using var factory = new AuthAppFactory(Postgres, Keys).WithClock(Clock).WithMcp(true, true);
        _ = factory.Services;
        Assert.Single(factory.Services.GetServices<IHostedService>().OfType<AgentGrantPruningService>());
        Assert.Equal(TimeSpan.FromMinutes(10), AgentGrantPruner.Interval);
    }

    [Fact]
    public async Task A_client_whose_grants_ended_over_14_days_ago_and_unused_for_90_days_is_deleted()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        await RevokeAsync(tokens.GrantId);
        Clock.Advance(TimeSpan.FromDays(91));

        await RunAgentPrunerAsync();

        Assert.Null(await ClientRowAsync(coded.Started.ClientId));
    }

    [Fact]
    public async Task A_client_with_a_live_grant_is_never_deleted()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        await InDbAsync(db => db.AgentClients.ExecuteUpdateAsync(s => s.SetProperty(c => c.LastUsedAt, Clock.GetUtcNow().AddDays(-200))
            .SetProperty(c => c.RegisteredAt, Clock.GetUtcNow().AddDays(-200)), TestContext.Current.CancellationToken));

        await RunAgentPrunerAsync();

        Assert.NotNull(await ClientRowAsync(coded.Started.ClientId));
        Assert.True(await IsLiveAsync(tokens.GrantId));
    }

    [Fact]
    public async Task A_client_with_an_unredeemed_grant_is_kept_and_the_grant_goes_after_a_day()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        Clock.Advance(TimeSpan.FromHours(2));

        await RunAgentPrunerAsync();
        Assert.NotNull(await ClientRowAsync(coded.Started.ClientId));

        Clock.Advance(TimeSpan.FromDays(1));
        await RunAgentPrunerAsync();
        Assert.Equal(0, await InDbAsync(db => db.AgentGrants.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task Operator_and_blocked_clients_are_never_deleted()
    {
        var blocked = await RegisterAsync();
        await InDbAsync(db => db.AgentClients.Where(c => c.ClientId == blocked)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.BlockedAt, Clock.GetUtcNow()), TestContext.Current.CancellationToken));
        var added = await AddOperatorClientAsync("Admitted agent");
        Clock.Advance(TimeSpan.FromDays(200));

        await RunAgentPrunerAsync();

        Assert.NotNull(await ClientRowAsync(blocked));
        Assert.NotNull(await ClientRowAsync(added));
    }

    [Fact]
    public async Task Expired_requests_go_an_hour_after_they_expire()
    {
        await StartAsync();
        Clock.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromMinutes(61));

        await RunAgentPrunerAsync();

        Assert.Equal(0, await InDbAsync(db => db.PendingAgentRequests.CountAsync(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task A_grant_past_its_end_is_recorded_expired_with_an_audit_row_and_an_ended_one_without()
    {
        var (company, userId, session) = await PersonAsync();
        var expired = await TokensAsync(await CodeAsync(session, company));
        await InDbAsync(db => db.AgentGrants.Where(g => g.Id == expired.GrantId)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.ExpiresAt, Clock.GetUtcNow()), TestContext.Current.CancellationToken));
        var ended = await TokensAsync(await CodeAsync(session, await PersonalSpaceAsync(userId)));
        await InDbAsync(db => db.Database.ExecuteSqlAsync(
            $"""UPDATE "OpenIddictAuthorizations" SET "Status" = 'revoked' WHERE "Id" = (SELECT "AuthorizationId" FROM "AgentGrants" WHERE "Id" = {ended.GrantId})""",
            TestContext.Current.CancellationToken));
        Clock.Advance(TimeSpan.FromSeconds(1));

        await RunAgentPrunerAsync();

        var rows = await InDbAsync(db => db.AgentGrants.AsNoTracking().ToDictionaryAsync(g => g.Id, TestContext.Current.CancellationToken));
        Assert.Equal(AgentGrant.ReasonExpired, rows[expired.GrantId].RevokedReason);
        Assert.Equal(AgentGrant.ReasonEnded, rows[ended.GrantId].RevokedReason);
        Assert.Single(await AuditAsync("agent.grant_revoked"));
    }

    private async Task RevokeAsync(Guid grantId)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await scope.ServiceProvider.GetRequiredService<AgentGrantRevoker>()
            .RevokeAsync(grantId, AgentGrant.ReasonPerson, null, audited: true, TestContext.Current.CancellationToken);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        await transaction.CommitAsync(TestContext.Current.CancellationToken);
    }
}
```

`AddOperatorClientAsync(name)` creates a client through `AgentClientStore.CreateAsync` with method `operator` and returns its id (Task 18
replaces the body with the CLI). The idle test is Task 16's, moved here because it needs `RunAgentPrunerAsync` and
`AgentGrant.ReasonIdle`. Add `[InlineData("/auth/account/agents")]` to `AgentTokenClaimsTests.Auth_cores_own_api_answers_an_agent_token_401`.

`A_redeemed_client_whose_grant_rows_are_gone_is_kept_until_90_days_after_its_last_use` runs the real `TokenPruner`
(`src/Auth.Server/Sessions/TokenPruner.cs`, `PruneOnceAsync`: tokens, then authorizations, created before now minus
`SessionPolicy.SlidingLifetime` and no longer valid). It pins both facts the spec's review asks for: a revoked grant's authorization is
pruned after 14 days and the `AgentGrants` row goes with it by cascade, and the client still keeps its 90 days. If OpenIddict 7.7.1 does
not prune the revoked authorization at 15 days, the count assertion is red: stop and report what `PruneAsync` kept, never loosen it.
`Token_pruning_keeps_a_live_grant_30_days_old` pins the other half: a valid permanent authorization survives the prune.

`tests/Auth.IntegrationTests/AgentClientPrunerRaceTests.cs` (the race of Review Focus 5, decided by a pause in the pruner's own path):

```csharp
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023 → Storage and Lock order: the pruner decides again under the client's row lock.</summary>
public sealed class AgentClientPrunerRaceTests : AgentTestBase
{
    private readonly StatementPause _pause = new("SELECT \"ApplicationId\" AS \"Value\" FROM \"AgentClients\"");

    public AgentClientPrunerRaceTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        Factory.WithServices(services => services.ConfigureDbContext<AuthDbContext>(options => options.AddInterceptors(_pause)));
    }

    [Fact]
    public async Task A_grant_made_while_the_pruner_waits_keeps_its_client()
    {
        var (company, _, session) = await PersonAsync();
        var client = await RegisterAsync();
        Clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(1));   // unused for an hour: on the pruner's list

        _pause.Arm();
        var pruning = RunAgentPrunerAsync();
        await _pause.Reached;   // the list is made; the client's row is not locked yet
        var coded = await CodeAsync(session, company, Query(client));
        var tokens = await TokensAsync(coded);
        _pause.Release();
        var counts = await pruning;

        Assert.Equal(0, counts.Clients);
        Assert.NotNull(await ClientRowAsync(client));
        Assert.True(await IsLiveAsync(tokens.GrantId));
    }
}
```

The pause holds the pruner after it listed the client and before it locks the row. The agent then connects in full (the first arrival
writes the client's `LastUsedAt`, the approval writes the grant, the redemption makes it live). Without the decision under the lock, the
pruner deletes the client with its live grant: the test goes red.

- [ ] **Step 2: Run them and see them fail**

Run: build; `--filter-class "*AgentGrantListTests"`. Expected: compile errors, then `404` on every list.

- [ ] **Step 3: Write the code**

`src/Auth.Server/Agents/AgentGrantEndpoints.cs`:

```csharp
using System.Text.Json.Serialization;
using Auth.Infrastructure.Persistence;
using Auth.Server.Api;
using Auth.Server.Email;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Auth.Server.Agents;

public sealed record AgentGrantClient(string Id, string Name, string Method, string? VerifiedHost);

public sealed record AgentGrantMember(Guid UserId, string Email);

public sealed record AgentGrantView(
    Guid Id, AgentGrantClient Client, Guid OrgId, string OrgName, string Resource, IReadOnlyList<string> Permissions, DateTimeOffset CreatedAt,
    DateTimeOffset? LastUsedAt, DateTimeOffset ExpiresAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AgentGrantMember? Member);

public sealed record AgentGrantList(IReadOnlyList<AgentGrantView> Agents);

public static class AgentGrants
{
    /// <summary>Spec 0023 → Connected agents: redeemed, not revoked, before ExpiresAt and RefreshExpiresAt, authorization valid.</summary>
    public static IQueryable<AgentGrant> Live(IQueryable<AgentGrant> grants, AuthDbContext db, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(db);
        return grants.Where(g => g.FirstUsedAt != null && g.RevokedAt == null && g.ExpiresAt > now && g.RefreshExpiresAt > now
            && db.Set<OpenIddict.EntityFrameworkCore.Models.OpenIddictEntityFrameworkCoreAuthorization>()
                .Any(a => a.Id == g.AuthorizationId && a.Status == Statuses.Valid));
    }
}

/// <summary>Spec 0023 → Connected agents. Person tokens only (the API's audience); the org pair guarded like the members list.</summary>
public static class AgentGrantEndpoints
{
    public static IEndpointRouteBuilder MapAgentGrants(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var account = app.MapGroup(McpPaths.AccountAgents).RequireAuthorization().WithTags("Agents");
        account.MapGet("", ListMineAsync).Produces<AgentGrantList>().ProducesGuarded();
        account.MapDelete("{id:guid}", RevokeMineAsync).Produces(StatusCodes.Status204NoContent)
            .ProducesError(StatusCodes.Status404NotFound, TenancyErrors.NotFound).ProducesGuarded();

        var org = app.MapGroup(McpPaths.OrgAgents).RequireAuthorization().WithTags("Agents");
        org.MapGet("", ListOrgAsync).Produces<AgentGrantList>()
            .ProducesError(StatusCodes.Status403Forbidden, TenancyErrors.Forbidden).ProducesGuarded();
        org.MapDelete("{id:guid}", RevokeOrgAsync).Produces(StatusCodes.Status204NoContent)
            .ProducesError(StatusCodes.Status403Forbidden, TenancyErrors.Forbidden)
            .ProducesError(StatusCodes.Status404NotFound, TenancyErrors.NotFound).ProducesGuarded();
        return app;
    }

    public static async Task<IResult> ListMineAsync(HttpContext http, AuthDbContext db, ManifestHolder manifest, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(http);
        if (!Guid.TryParse(http.User.FindFirst(Claims.Subject)?.Value, out var userId))
        {
            return ApiResults.Error(TenancyErrors.SessionRequired);
        }

        return ApiResults.Ok(new AgentGrantList(await ViewsAsync(db, manifest, clock, g => g.UserId == userId, withMember: false, http.RequestAborted)));
    }

    public static async Task<IResult> ListOrgAsync(HttpContext http, AuthDbContext db, MembershipReader memberships, ManifestHolder manifest, TimeProvider clock)
    {
        var access = await CompanyAccess.AuthorizeAsync(http, memberships, [PermissionCatalog.MembersManage]);
        if (access.Failure is { } failure)
        {
            return failure;
        }

        var companyId = access.Caller!.CompanyId;
        return ApiResults.Ok(new AgentGrantList(await ViewsAsync(db, manifest, clock, g => g.CompanyId == companyId, withMember: true, http.RequestAborted)));
    }

    public static async Task<IResult> RevokeMineAsync(Guid id, HttpContext http, AuthDbContext db, AgentGrantRevoker revoker, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(http);
        if (!Guid.TryParse(http.User.FindFirst(Claims.Subject)?.Value, out var userId))
        {
            return ApiResults.Error(TenancyErrors.SessionRequired);
        }

        return await RevokeAsync(db, revoker, clock, id, g => g.UserId == userId, AgentGrant.ReasonPerson, userId, http.RequestAborted);
    }

    public static async Task<IResult> RevokeOrgAsync(
        Guid id, HttpContext http, AuthDbContext db, MembershipReader memberships, AgentGrantRevoker revoker, TimeProvider clock)
    {
        var access = await CompanyAccess.AuthorizeAsync(http, memberships, [PermissionCatalog.MembersManage]);
        if (access.Failure is { } failure)
        {
            return failure;
        }

        var companyId = access.Caller!.CompanyId;
        return await RevokeAsync(db, revoker, clock, id, g => g.CompanyId == companyId, AgentGrant.ReasonAdmin, access.Caller.UserId, http.RequestAborted);
    }

    private static async Task<IResult> RevokeAsync(
        AuthDbContext db, AgentGrantRevoker revoker, TimeProvider clock, Guid id, System.Linq.Expressions.Expression<Func<AgentGrant, bool>> scope,
        string reason, Guid actor, CancellationToken cancellationToken)
    {
        var now = StorableTime.Now(clock);
        if (!await AgentGrants.Live(db.AgentGrants.Where(scope), db, now).AnyAsync(g => g.Id == id, cancellationToken))
        {
            return ApiResults.NotFound();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await revoker.RevokeAsync(id, reason, actor, audited: true, cancellationToken))
        {
            return ApiResults.NotFound();
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ApiResults.NoContent();
    }

    private static async Task<IReadOnlyList<AgentGrantView>> ViewsAsync(
        AuthDbContext db, ManifestHolder manifest, TimeProvider clock, System.Linq.Expressions.Expression<Func<AgentGrant, bool>> scope,
        bool withMember, CancellationToken cancellationToken)
    {
        var now = StorableTime.Now(clock);
        var rows = await AgentGrants.Live(db.AgentGrants.AsNoTracking().Where(scope), db, now)
            .OrderByDescending(g => g.CreatedAt)
            .Select(g => new
            {
                Grant = g,
                Client = db.AgentClients.Single(c => c.ApplicationId == g.ApplicationId),
                OrgName = db.Companies.Where(c => c.Id == g.CompanyId).Select(c => c.Name).Single(),
                Email = db.Users.Where(u => u.Id == g.UserId).Select(u => u.Email).Single(),
            })
            .ToListAsync(cancellationToken);
        var catalog = AgentScopes.ProductPermissions(manifest.Current);
        return [.. rows.Select(r => new AgentGrantView(
            r.Grant.Id,
            new AgentGrantClient(r.Client.ClientId, r.Client.Name, r.Client.Method,
                r.Client.Method == AgentClient.MetadataDocument ? new Uri(r.Client.ClientId).IdnHost : null),
            r.Grant.CompanyId, r.OrgName, r.Grant.Resource, [.. r.Grant.Permissions.Where(p => catalog.Contains(p, StringComparer.Ordinal))],
            r.Grant.CreatedAt, r.Grant.LastUsedAt, r.Grant.ExpiresAt,
            withMember ? new AgentGrantMember(r.Grant.UserId, r.Email!) : null))];
    }
}
```

`PermissionCatalog.MembersManage` (`src/Auth.Server/Tenancy/PermissionCatalog.cs:13`, `"members:manage"`) is the constant
`MemberService.RemoveAsync` guards with. The `ProducesError` and
`ProducesGuarded` helpers are spec 0021's (`OrgKeyEndpoints`).

`AgentGrantRevoker`, add:

```csharp
    /// <summary>Spec 0023 → Revocation: the grants of one member (or all, userId null) in a company, inside the removal's transaction.</summary>
    public async Task<int> RevokeInCompanyAsync(Guid companyId, Guid? userId, Guid? actorUserId, CancellationToken cancellationToken)
    {
        var ids = await db.AgentGrants.AsNoTracking()
            .Where(g => g.CompanyId == companyId && (userId == null || g.UserId == userId) && g.RevokedAt == null)
            .Select(g => g.Id)
            .ToListAsync(cancellationToken);
        var revoked = 0;
        foreach (var id in ids)
        {
            revoked += await RevokeAsync(id, AgentGrant.ReasonMembershipEnded, actorUserId, audited: true, cancellationToken) ? 1 : 0;
        }

        return revoked;
    }
```

`MemberService.RemoveAsync`: inject `AgentGrantRevoker`. Right after the line
`await db.Memberships.Where(m => m.CompanyId == companyId && m.UserId == userId).ExecuteDeleteAsync(cancellationToken);` (the method's
comment says that delete's row lock "is the first lock on the member's rows") and before the `if (!await db.Memberships...AnyAsync(...))`
that may delete the account, add `await revoker.RevokeInCompanyAsync(companyId, userId, current.UserId, cancellationToken);` (`current` is
the entered actor; its `UserId` is what the removal's own audit row uses, null for the operator command). `CompanyDeletionService.DeleteAsync`:
the same with `userId: null`, right after `await db.Memberships.Where(m => m.CompanyId == companyId).ExecuteDeleteAsync(cancellationToken);`
and before the accounts are deleted (`deletion.DeleteAsync(doomed, ...)`) and before the roles and the company row, so the audit rows and
the revoked authorizations are staged in the deletion's transaction and saved with it. The grant rows then go with the company or the
account (cascade). The revocation comes after the membership delete for the lock order of spec 0023: the membership first, then the
client and grant rows; `A_refresh_and_a_member_removal_at_once_both_finish_and_the_grant_ends` pins it. `RevokeInCompanyAsync` reads the
grants by company and user, which the membership delete does not touch.

`src/Auth.Server/Agents/AgentGrantPruner.cs`:

```csharp
using System.Linq.Expressions;
using Auth.Infrastructure.Persistence;
using Auth.Server.Email;
using Microsoft.EntityFrameworkCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Auth.Server.Agents;

public sealed record AgentPruneCounts(int Requests, int Unredeemed, int Ended, int Clients);

/// <summary>Spec 0023 → Storage: requests, unredeemed grants, ended grants, unused clients. One transaction per part.</summary>
public sealed class AgentGrantPruner(AuthDbContext db, AgentGrantRevoker revoker, TimeProvider clock)
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);

    public async Task<AgentPruneCounts> RunAsync(CancellationToken cancellationToken)
    {
        var now = StorableTime.Now(clock);
        var requests = await db.PendingAgentRequests.Where(r => r.ExpiresAt < now.AddHours(-1)).ExecuteDeleteAsync(cancellationToken);
        // An unredeemed grant goes with its authorization and the code's token entry; the grant row cascades from the authorization.
        var unredeemedBefore = now - AgentGrantDefaults.UnredeemedLifetime;
        int unredeemed;
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            await db.Database.ExecuteSqlAsync(
                $"""DELETE FROM "OpenIddictTokens" WHERE "AuthorizationId" IN (SELECT "AuthorizationId" FROM "AgentGrants" WHERE "FirstUsedAt" IS NULL AND "CreatedAt" < {unredeemedBefore})""",
                cancellationToken);
            unredeemed = await db.Database.ExecuteSqlAsync(
                $"""DELETE FROM "OpenIddictAuthorizations" WHERE "Id" IN (SELECT "AuthorizationId" FROM "AgentGrants" WHERE "FirstUsedAt" IS NULL AND "CreatedAt" < {unredeemedBefore})""",
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        var ended = 0;
        var candidates = await db.AgentGrants.AsNoTracking()
            .Where(g => g.FirstUsedAt != null && g.RevokedAt == null
                && (g.ExpiresAt <= now || g.RefreshExpiresAt <= now
                    || !db.Set<OpenIddict.EntityFrameworkCore.Models.OpenIddictEntityFrameworkCoreAuthorization>()
                        .Any(a => a.Id == g.AuthorizationId && a.Status == Statuses.Valid)))
            .Select(g => new { g.Id, g.ExpiresAt, g.RefreshExpiresAt })
            .ToListAsync(cancellationToken);
        foreach (var grant in candidates)
        {
            var (reason, audited) = grant.ExpiresAt <= now ? (AgentGrant.ReasonExpired, true)
                : grant.RefreshExpiresAt <= now ? (AgentGrant.ReasonIdle, true)
                : (AgentGrant.ReasonEnded, false);
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (await revoker.RevokeAsync(grant.Id, reason, null, audited, cancellationToken))
            {
                await db.SaveChangesAsync(cancellationToken);
                ended++;
            }

            await transaction.CommitAsync(cancellationToken);
        }

        var prunable = Prunable(now);
        var clients = await db.AgentClients.Where(prunable).Select(c => c.ApplicationId).ToListAsync(cancellationToken);
        var deleted = 0;
        foreach (var applicationId in clients)
        {
            // Spec 0023 → Lock order: the client row first. Every path that uses a client again writes or locks this row (the first
            // arrival's LastUsedAt, the token endpoint's FOR SHARE or FOR UPDATE), so after the lock the rule is decided again on what
            // is committed now; a client named, approved or redeemed since the list above is kept.
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var locked = await db.Database
                .SqlQuery<string>($"""SELECT "ApplicationId" AS "Value" FROM "AgentClients" WHERE "ApplicationId" = {applicationId} FOR UPDATE""")
                .ToListAsync(cancellationToken);
            if (locked.Count == 0
                || !await db.AgentClients.Where(c => c.ApplicationId == applicationId).Where(prunable).AnyAsync(cancellationToken))
            {
                continue;   // disposing the transaction rolls it back and releases the lock
            }

            // M8: the client's ended grants, their authorizations and tokens go first, in the same transaction, so the restrict key on
            // AgentGrants.ApplicationId never fires. OpenIddict's own foreign keys do not cascade in the database (see the model
            // snapshot), so the order is tokens, authorizations (the grant rows cascade from them, Task 3), grants, then the application.
            await db.Database.ExecuteSqlAsync($"""DELETE FROM "OpenIddictTokens" WHERE "ApplicationId" = {applicationId}""", cancellationToken);
            await db.Database.ExecuteSqlAsync(
                $"""DELETE FROM "OpenIddictAuthorizations" WHERE "ApplicationId" = {applicationId}""", cancellationToken);
            await db.AgentGrants.Where(g => g.ApplicationId == applicationId).ExecuteDeleteAsync(cancellationToken);
            await db.Database.ExecuteSqlAsync(
                $"""DELETE FROM "OpenIddictApplications" WHERE "Id" = {applicationId}""", cancellationToken);   // AgentClients and pending requests cascade
            await transaction.CommitAsync(cancellationToken);
            deleted++;
        }

        return new AgentPruneCounts(requests, unredeemed, ended, deleted);
    }

    /// <summary>Spec 0023 → Storage: the clients the pruner deletes. Used for the list and again under each client's row lock.</summary>
    private Expression<Func<AgentClient, bool>> Prunable(DateTimeOffset now)
    {
        var hourAgo = now.AddHours(-1);
        var keepSince = now - TimeSpan.FromDays(14);
        var unusedSince = now - TimeSpan.FromDays(90);
        return c => c.BlockedAt == null && c.Method != AgentClient.Operator
            // never a client with a grant that is live, unredeemed, or revoked less than 14 days ago
            && !db.AgentGrants.Any(g => g.ApplicationId == c.ApplicationId && (g.RevokedAt == null || g.RevokedAt > keepSince))
            && (c.RegisteredFrom != null
                // never redeemed (RegisteredFrom goes null at the first redemption, Task 15): an hour after the latest of registration
                // or last fetch (RegisteredAt) and the last request that named it (LastUsedAt)
                ? c.RegisteredAt < hourAgo && (c.LastUsedAt == null || c.LastUsedAt < hourAgo)
                // redeemed once: every grant ended more than 14 days ago, or its rows are gone (TokenPruner's cascade), and unused for 90 days
                : c.LastUsedAt == null || c.LastUsedAt < unusedSince);
    }
}
```

The spec's three times are registration, the last fetch of the document, and `LastUsedAt`. A metadata-document client's last fetch is
`RegisteredAt`: Task 10's `UpdateFromDocumentAsync` sets it to the fetch time on every fetch, and
`A_metadata_client_fetched_again_within_the_hour_is_kept` pins it. A metadata-document client's id is fetched again under the same id,
so deleting it costs one fetch. The last delete takes the OpenIddict application; its `AgentClients` row goes by cascade (Task 3).

A grant that is live, unredeemed or revoked less than 14 days ago cannot be among the deleted rows: the `!db.AgentGrants.Any(...)`
condition excludes its client, `A_client_with_a_live_grant_is_never_deleted` pins it on a quiet database, and
`AgentClientPrunerRaceTests` pins it while an agent connects during the run. "Never redeemed" is `RegisteredFrom != null`, not "has no
grant rows": `TokenPruner` prunes a revoked authorization 14 days after it ends and the grant row goes with it, so a redeemed client can
have none (`A_redeemed_client_whose_grant_rows_are_gone_is_kept_until_90_days_after_its_last_use`). An `operator` client has a null
`RegisteredFrom` too, and the `Method` condition excludes it. `AgentPruneCounts.Clients` counts the clients actually deleted.

`src/Auth.Server/Agents/AgentGrantPruningService.cs`: a `BackgroundService` built like `TokenPruningService` (read it): every
`AgentGrantPruner.Interval` on the injected `TimeProvider`, a new scope per run, skip the run while `McpFeature.Enabled` is false, log the
counts at Information and a failure at Warning (type name only), never stop on a failure.

```csharp
using Microsoft.Extensions.Hosting;

namespace Auth.Server.Agents;

public sealed partial class AgentGrantPruningService(
    IServiceScopeFactory scopes, McpFeature feature, TimeProvider clock, ILogger<AgentGrantPruningService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(AgentGrantPruner.Interval, clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            if (!feature.Enabled)
            {
                continue;
            }

            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var counts = await scope.ServiceProvider.GetRequiredService<AgentGrantPruner>().RunAsync(stoppingToken);
                LogPruned(logger, counts.Requests, counts.Unredeemed, counts.Ended, counts.Clients);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogFailed(logger, exception.GetType().Name);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Agent pruning: {Requests} requests, {Unredeemed} unredeemed grants, {Ended} ended grants, {Clients} clients.")]
    private static partial void LogPruned(ILogger logger, int requests, int unredeemed, int ended, int clients);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Agent pruning failed ({Reason}); the next run tries again.")]
    private static partial void LogFailed(ILogger logger, string reason);
}
```

`TenancyServices.AddTenancy` (`src/Auth.Server/Tenancy/TenancyServices.cs`): move `AddScoped<AgentGrantRevoker>()` here from
`Program.cs` (Task 15), next to `AddScoped<MemberService>()`. `MemberService` and `CompanyDeletionService` now need the revoker, and
`AddTenancy` is the one list the host and the operator CLI share (`AdminCli.RunAsync` calls it, and its `AddOpenIddict().AddCore(...)`
gives the revoker its managers). Left in `Program.cs`, the CLI's `remove-member` and `delete-org` fail to resolve `OperatorCommands`;
`DeleteOrgCommandTests` and `AdminCliTests` catch it.

`Program.cs`: `AddScoped<AgentGrantPruner>()`, `AddHostedService<AgentGrantPruningService>()` beside the other hosted services
(`Program.cs:105-110`), and `app.MapAgentGrants();` in the block that maps while on. The test host leaves the service out through
`AgentTestBase` (Step 1).

- [ ] **Step 4: Run them and see them pass**

Run: build; `--filter-class "*AgentGrantListTests"`, `"*AgentRevocationTests"`, `"*AgentClientPrunerTests"`,
`"*AgentClientPrunerRaceTests"`, `"*AgentGrantCheckTests"`, `"*AgentTokenClaimsTests"`, `"*AccountDeletionOnRemovalTests"`,
`"*CompanyDeletionTests"`, `"*DeleteOrgCommandTests"`, `"*AdminCliTests"`, `"*PersonalSpaceCliTests"`, `"*TokenPruningTests"`.
Expected: green.

Teeth:
- `A_client_with_a_live_grant_is_never_deleted` goes red when the `!db.AgentGrants.Any(...)` condition is removed.
- `A_grant_made_while_the_pruner_waits_keeps_its_client` goes red when the decision under the lock (the `Where(prunable).AnyAsync`
  after `FOR UPDATE`) is removed.
- `A_client_whose_only_grant_was_revoked_13_days_ago_is_kept_and_at_15_days_is_deleted` goes red when `keepSince` is `now`.
- `A_redeemed_client_whose_grant_rows_are_gone_is_kept_until_90_days_after_its_last_use` goes red when "never redeemed" is decided by
  `!db.AgentGrants.Any(g => g.ApplicationId == c.ApplicationId)` instead of `RegisteredFrom != null`.
- `A_metadata_client_fetched_again_within_the_hour_is_kept` goes red when `UpdateFromDocumentAsync` stops writing `RegisteredAt`.
- `Removing_a_member_ends_their_grants_in_the_same_transaction` goes red when the call in `MemberService` is removed.
- `A_refresh_and_a_member_removal_at_once_both_finish_and_the_grant_ends` goes red (a `40P01` deadlock) when the call in `MemberService`
  moves before the membership delete.
- `Deleting_a_company_ends_every_grant_in_it` goes red when the call in `CompanyDeletionService` is removed (no audit row, and the
  authorization stays `valid`).
- `Another_persons_grant_and_another_companys_grant_are_404` goes red when `RevokeMineAsync` passes `_ => true` as its scope.
- `A_grant_past_its_end_is_recorded_expired_with_an_audit_row_and_an_ended_one_without` goes red when `ended` is audited.

- [ ] **Step 5: Hand back** (the orchestrator commits `feat(mcp): connected agents, revocation and the pruner`)

---

### Task 18: Operator commands, audit and logs, OpenAPI

Criteria 24, 25 and 27, and criterion 10's `add-client` case. The CLI grows from eight commands to twelve. The audit and log tests read
every row and every log line of a full flow for the secrets. The OpenAPI document gains the operations of spec 0023 while the feature is
on; the snapshot is regenerated here.

**Files:**
- Create: `src/Auth.Server/Agents/AgentClientCommands.cs`
- Modify: `src/Auth.Server/Admin/AdminArguments.cs`, `src/Auth.Server/Admin/AdminCli.cs`, `src/Auth.Server/Tenancy/TenancyServices.cs`
  (the CLI's registrations), `tests/Auth.IntegrationTests/Infrastructure/AgentTestBase.cs` (`RunCliAsync`, `AssertNoColumnHoldsAsync`,
  `RunEverySecretPathAsync`), `src/Auth.Server/Api/OpenApiSetup.cs` (if the
  register endpoint needs its own description), `src/Auth.Server/Program.cs` (drop `.ExcludeFromDescription()` from the register endpoint and
  the approval API group), `src/Auth.Server/Agents/AgentClientStore.cs` (`BlockAsync`), `docs/api/openapi.json` only if the feature-off
  document changes (it must not)
- Test: `tests/Auth.IntegrationTests/AgentClientCliTests.cs`, `AdminArgumentsTests.cs` (cases added), `AgentAuditTests.cs`, `AgentLogTests.cs`,
  `AgentTraceLogTests.cs`, `McpOpenApiTests.cs`, `ClientRegistrationSwitchTests.cs` (the `add-client` case)

**Interfaces:**
- Consumes: `AgentClientStore.CreateAsync` and the rules of Task 7, `RedirectUriRule.IsLoopback`, `AgentGrantRevoker.RevokeAsync`.
- Produces: `AddClientCommand(string Name, IReadOnlyList<string> RedirectUris)`, `ListClientsCommand(bool Blocked)`,
  `BlockClientCommand(string? Client, string? Host)`, `UnblockClientCommand(string? Client, string? Host)`; `AgentClientCommands`
  (`AddAsync` returns `Outcome<string>`, `ListAsync` returns the lines, `BlockAsync` and `UnblockAsync` return `Outcome<int>`; the real
  record `Outcome<T>(T? Value, string? Error, TimeSpan RetryAfter)` of `src/Auth.Server/Tenancy/Outcome.cs`, made by `Outcome.Ok(value)`
  and `Outcome.Fail<T>(error)`); `AgentClientStore.ClientsOnHostAsync(string host, CancellationToken)`; `AgentErrors.LoopbackHost`.
  - Tests: `AgentTestBase.RunCliAsync(params string[] args)` returns `(int Code, string Output, string Error)` through
    `OperatorCli.RunAsync(Factory, args)` (`tests/Auth.IntegrationTests/Infrastructure/OperatorCli.cs:14`, `Result(Exit, Out, Error)`).
    Exit codes are `AdminCli`'s constants: `Done = 0`, `Refused = 1`, `UsageError = 2`, `Failed = 3` (`src/Auth.Server/Admin/AdminCli.cs:19-28`).

- [ ] **Step 1: Write the failing tests**

`AdminArgumentsTests`, add:

```csharp
    [Fact]
    public void The_usage_names_twelve_commands()
    {
        var commands = AdminArguments.Usage.Split('\n').Skip(1).Count(l => l.StartsWith("  ", StringComparison.Ordinal));

        Assert.Equal(12, commands);
    }

    [Fact]
    public void Add_client_takes_a_repeated_redirect_uri()
    {
        var parsed = AdminArguments.Parse(["add-client", "--name", "Agent", "--redirect-uri", "https://a.example/cb", "--redirect-uri", "http://127.0.0.1/cb"]);

        var command = Assert.IsType<AddClientCommand>(parsed.Command);
        Assert.Equal(["https://a.example/cb", "http://127.0.0.1/cb"], command.RedirectUris);
    }

    [Theory]
    [InlineData(new[] { "block-client" }, "missing_option")]
    [InlineData(new[] { "block-client", "--client", "a", "--host", "b" }, "unexpected_argument")]
    [InlineData(new[] { "unblock-client" }, "missing_option")]
    [InlineData(new[] { "add-client", "--name", "x" }, "missing_option")]
    [InlineData(new[] { "list-clients", "--blocked", "--blocked" }, "duplicate_option")]
    public void Client_commands_refuse_broken_arguments(string[] args, string error)
    {
        Assert.Equal(error, AdminArguments.Parse(args).Error);
    }

    [Fact]
    public void Block_client_takes_one_of_client_or_host()
    {
        Assert.Equal(new BlockClientCommand("id-1", null), AdminArguments.Parse(["block-client", "--client", "id-1"]).Command);
        Assert.Equal(new BlockClientCommand(null, "agent.example"), AdminArguments.Parse(["block-client", "--host", "agent.example"]).Command);
        Assert.Equal(new ListClientsCommand(true), AdminArguments.Parse(["list-clients", "--blocked"]).Command);
    }
```

`AgentTestBase`, add (the operator's command against the test's host, as `ApiKeyCliTests` runs it):

```csharp
    /// <summary>Runs the operator's command on this test's database and manifest.</summary>
    protected async Task<(int Code, string Output, string Error)> RunCliAsync(params string[] args)
    {
        var run = await OperatorCli.RunAsync(Factory, args);
        return (run.Exit, run.Out, run.Error);
    }
```

`tests/Auth.IntegrationTests/AgentClientCliTests.cs`:

```csharp
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Admin;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 24.</summary>
public sealed class AgentClientCliTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task Add_client_prints_the_id_writes_the_audit_and_the_client_works()
    {
        var (code, output, _) = await RunCliAsync("add-client", "--name", "Admitted agent", "--redirect-uri", "http://127.0.0.1/callback");

        Assert.Equal(AdminCli.Done, code);
        var clientId = output.Trim();
        Assert.Equal("operator", (await ClientRowAsync(clientId))!.Method);
        Assert.Null((await ClientRowAsync(clientId))!.RegisteredFrom);
        Assert.Contains(clientId, (await SingleAsync("agent_client.added")).Details, StringComparison.Ordinal);
        var (company, _, session) = await PersonAsync();
        await TokensAsync(await CodeAsync(session, company, Query(clientId)));
    }

    [Fact]
    public async Task Add_client_refuses_a_broken_redirect_uri()
    {
        var (code, _, error) = await RunCliAsync("add-client", "--name", "Agent", "--redirect-uri", "myapp:/callback");

        Assert.Equal(AdminCli.Refused, code);
        Assert.Contains("invalid_redirect_uri", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_clients_prints_newest_first_and_filters_blocked()
    {
        var first = await RegisterAsync();
        Clock.Advance(TimeSpan.FromSeconds(1));
        var second = await RegisterAsync();
        await RunCliAsync("block-client", "--client", first);

        var (_, all, _) = await RunCliAsync("list-clients");
        var (_, blocked, _) = await RunCliAsync("list-clients", "--blocked");

        Assert.Equal([second, first], all.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t')[0]));
        Assert.Equal([first], blocked.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t')[0]));
        Assert.Equal(9, all.Split('\n')[0].Split('\t').Length);
    }

    [Fact]
    public async Task Blocking_a_client_revokes_every_grant_and_writes_the_audit()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);

        var (code, _, _) = await RunCliAsync("block-client", "--client", coded.Started.ClientId);

        Assert.Equal(AdminCli.Done, code);
        using var refresh = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);
        Assert.Equal("invalid_client", AgentFlows.ErrorOf(refresh));
        Assert.Equal(AgentGrant.ReasonClientBlocked, (await InDbAsync(db => db.AgentGrants.AsNoTracking()
            .SingleAsync(TestContext.Current.CancellationToken))).RevokedReason);
        Assert.Contains("\"grants_revoked\":1", (await SingleAsync("agent_client.blocked")).Details, StringComparison.Ordinal);
        Assert.Single(await AuditAsync("agent.grant_revoked"));
    }

    [Fact]
    public async Task A_host_block_covers_existing_and_future_clients_on_the_host()
    {
        var existing = await RegisterAsync("https://agent.example/callback", "web");

        await RunCliAsync("block-client", "--host", "agent.example");

        using var authorize = await AuthorizeAsync(Query(existing, "https://agent.example/callback"));
        Assert.Equal("invalid_client", AgentFlows.ConsentErrorOf(authorize));
        var (response, _) = await AgentFlows.RegisterAsync(Agent, AgentFlows.RegistrationBody(redirect: "https://agent.example/other"));
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_host_block_revokes_the_grants_on_the_host_and_list_clients_shows_it()
    {
        var (company, _, session) = await PersonAsync();
        var onHost = await RegisterAsync("https://agent.example/callback", "web");
        var elsewhere = await RegisterAsync("https://other.example/callback", "web");
        var hit = await TokensAsync(await CodeAsync(session, company, Query(onHost, "https://agent.example/callback")));
        var kept = await TokensAsync(await CodeAsync(session, company, Query(elsewhere, "https://other.example/callback")));

        var (code, output, _) = await RunCliAsync("block-client", "--host", "agent.example");

        Assert.Equal(AdminCli.Done, code);
        Assert.Contains("blocked, 1 grants revoked", output, StringComparison.Ordinal);
        Assert.False(await IsLiveAsync(hit.GrantId));
        Assert.True(await IsLiveAsync(kept.GrantId));
        Assert.Contains("\"grants_revoked\":1", (await SingleAsync("agent_client.blocked")).Details, StringComparison.Ordinal);
        var (_, blocked, _) = await RunCliAsync("list-clients", "--blocked");
        var fields = Assert.Single(blocked.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)).Split('\t');
        Assert.Equal(onHost, fields[0]);
        Assert.Equal("host agent.example", fields[8]);   // not blocked by id: the host row refuses it
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("127.0.0.1")]
    [InlineData("[::1]")]
    public async Task A_loopback_host_cannot_be_blocked(string host)
    {
        var (code, _, error) = await RunCliAsync("block-client", "--host", host);

        Assert.Equal(AdminCli.Refused, code);
        Assert.Contains("error: loopback_host", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unblocking_restores_no_grant()
    {
        var (company, _, session) = await PersonAsync();
        var coded = await CodeAsync(session, company);
        var tokens = await TokensAsync(coded);
        await RunCliAsync("block-client", "--client", coded.Started.ClientId);

        var (code, _, _) = await RunCliAsync("unblock-client", "--client", coded.Started.ClientId);

        Assert.Equal(AdminCli.Done, code);
        using var refresh = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);
        Assert.Equal("invalid_grant", AgentFlows.ErrorOf(refresh));
        Assert.Single(await AuditAsync("agent_client.unblocked"));
    }
}
```

A refusal of the service (a broken redirect URI, a loopback host, an unknown client) is `AdminCli.Refused` (1); `UsageError` (2) is for
arguments the parser refuses, which `AdminArgumentsTests` covers. The command writes lines with the platform's newline, so a test that
splits the output on `'\n'` normalises it first (`ReplaceLineEndings("\n")`). `RegisterAsync(redirect, applicationType)` is Task 11's helper. `ClientRegistrationSwitchTests`: add
`An_added_client_works_with_self_registration_off` (run `add-client`, then a full code flow; criterion 10) the same way.

`tests/Auth.IntegrationTests/AgentAuditTests.cs`:

```csharp
using System.Net.Http.Json;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 25: the six kinds, their actors and details, and no secret in any audit row or column.</summary>
public sealed class AgentAuditTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task A_full_flow_leaves_no_secret_in_any_row()
    {
        var (company, userId, session) = await PersonAsync();
        var approved = await ApprovedAsync(session, company);
        var binding = Browser.Cookies[BindingCookies.NameOf(approved.Started.Label)];
        var ticket = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(approved.RedirectTo).Query)["approval"].ToString();
        using var follow = await FollowAsync(approved.RedirectTo);
        var code = AgentFlows.ClientAnswerOf(follow, approved.Started.Query.RedirectUri)["code"].ToString();
        var tokens = await TokensAsync(new Coded(approved.Started, code, company));
        using var refreshed = await RefreshAsync(tokens.RefreshToken, approved.Started.ClientId);
        var next = (await refreshed.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(TestContext.Current.CancellationToken))
            .GetProperty("refresh_token").GetString()!;

        await AssertNoSecretsAsync([approved.Started.Handle, binding, ticket, code, tokens.AccessToken, tokens.RefreshToken, next]);
        await AssertNoColumnHoldsAsync([approved.Started.Handle, binding, ticket]);
        var granted = await SingleAsync("agent.consent_granted");
        Assert.Equal(userId, granted.ActorUserId);
        Assert.Equal(company, granted.OrgId);
        foreach (var key in new[] { "grant_id", "client_id", "client_name", "method", "resource", "permissions" })
        {
            Assert.Contains($"\"{key}\"", granted.Details, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_operator_kinds_have_no_actor()
    {
        var client = await RegisterAsync();
        await RunCliAsync("block-client", "--client", client);
        await RunCliAsync("unblock-client", "--client", client);
        await RunCliAsync("add-client", "--name", "Admitted", "--redirect-uri", "http://127.0.0.1/cb");

        foreach (var kind in new[] { "agent_client.added", "agent_client.blocked", "agent_client.unblocked" })
        {
            Assert.Null((await SingleAsync(kind)).ActorUserId);
        }
    }

    [Fact]
    public async Task A_registration_writes_no_audit_row()
    {
        await RegisterAsync();

        Assert.Empty(await AuditAsync("agent_client.added"));
    }
}
```

`AgentTestBase`, add:

```csharp
    /// <summary>
    /// No column of the tables of spec 0023, of OpenIddict's tokens and authorizations, or of the audit log holds one of the values: each
    /// row is read whole as JSON. OpenIddict stores a reference token's hash in ReferenceId, never the value, so the value is not found.
    /// </summary>
    protected async Task AssertNoColumnHoldsAsync(params string[] values)
    {
        foreach (var table in new[]
        {
            "PendingAgentRequests", "AgentGrants", "AgentClients", "OpenIddictTokens", "OpenIddictAuthorizations", "AuditEvents",
        })
        {
            // A fixed table name from the list above, never input: concatenated, as EF1002 refuses an interpolated raw query.
            var rows = await InDbAsync(db => db.Database
                .SqlQueryRaw<string>("SELECT row_to_json(t)::text AS \"Value\" FROM \"" + table + "\" t")
                .ToListAsync(TestContext.Current.CancellationToken));
            Assert.NotEmpty(rows);
            foreach (var value in values)
            {
                Assert.False(rows.Any(r => r.Contains(value, StringComparison.Ordinal)), $"A row of {table} holds a secret.");
            }
        }
    }
```

`AssertNoColumnHoldsAsync` needs `using Microsoft.EntityFrameworkCore;` in `AgentTestBase`. Every listed table has a row after the flow
(the pending request stays until the pruner, the audit has the consent row), so `Assert.NotEmpty` proves each read ran.

`AgentTestBase`, add the flow both log classes run (every path of spec 0023 that handles a secret):

```csharp
    public sealed record LoggedSecrets(string ClientId, IReadOnlyList<string> InUrls, IReadOnlyList<string> Never);

    /// <summary>
    /// A full flow with a refresh, then a denied request, an approval refused to another account, and the code sent again (refused, and
    /// the grant ends). InUrls: the handle and the approval ticket, which travel in a URL (residual risk 94). Never: the rest.
    /// </summary>
    protected async Task<LoggedSecrets> RunEverySecretPathAsync()
    {
        var (company, _, session) = await PersonAsync();
        var (_, _, stranger) = await PersonAsync("stranger@acme.test");
        var approved = await ApprovedAsync(session, company);
        var binding = Browser.Cookies[BindingCookies.NameOf(approved.Started.Label)];
        var ticket = QueryHelpers.ParseQuery(new Uri(approved.RedirectTo).Query)["approval"].ToString();
        using var follow = await FollowAsync(approved.RedirectTo);
        var coded = new Coded(approved.Started, AgentFlows.ClientAnswerOf(follow, approved.Started.Query.RedirectUri)["code"].ToString(), company);
        var tokens = await TokensAsync(coded);
        using var refreshed = await RefreshAsync(tokens.RefreshToken, coded.Started.ClientId);
        var next = (await refreshed.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken))
            .GetProperty("refresh_token").GetString()!;

        var denied = await StartAsync();
        (await DenyAsync(session, denied)).Dispose();
        var refused = await StartAsync();
        (await GetRequestAsync(session, refused)).Dispose();   // binds the request to the person
        using (var notYours = await ApproveAsync(stranger, refused, company))
        {
            Assert.Equal(HttpStatusCode.Forbidden, notYours.StatusCode);
        }

        using (var again = await TokenAsync(CodeForm(coded)))
        {
            Assert.Equal("invalid_grant", AgentFlows.ErrorOf(again));
        }

        return new LoggedSecrets(
            coded.Started.ClientId,
            [approved.Started.Handle, ticket, denied.Handle, refused.Handle],
            [binding, coded.Code, tokens.AccessToken, tokens.RefreshToken, next, denied.Label, refused.Label]);
    }
```

The binding cookie's value is the label's secret half (`Started.Label` is the part after `auth_ar_`, Task 12); listing the labels too costs
nothing. `AgentTestBase` adds `using Microsoft.AspNetCore.WebUtilities;` for `QueryHelpers`.

`tests/Auth.IntegrationTests/AgentLogTests.cs` (criterion 25 as written: the levels the shipped configuration enables):

```csharp
using Auth.IntegrationTests.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 25: no log line at the shipped levels holds a handle, ticket, code, token or binding value.</summary>
public sealed class AgentLogTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    [Fact]
    public async Task No_log_line_at_the_shipped_levels_holds_a_secret()
    {
        var secrets = await RunEverySecretPathAsync();

        // The capture works: the registration's Information line is the record of an anonymous registration (Decision 18).
        Assert.Contains(Logs.Entries, e => e.Level == LogLevel.Information && e.Message.Contains(secrets.ClientId, StringComparison.Ordinal));
        // This host reads appsettings.json as shipped (OrgKeyRevokeTests does the same): no request line below Warning.
        Assert.DoesNotContain(Logs.Entries, e => e.Category.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) && e.Level < LogLevel.Warning);
        foreach (var secret in secrets.InUrls.Concat(secrets.Never))
        {
            Assert.False(Logs.Text.Contains(secret, StringComparison.Ordinal), "A log line at the shipped levels holds a secret.");
        }
    }
}
```

`tests/Auth.IntegrationTests/AgentTraceLogTests.cs` (stronger than the criterion, on the `ApiKeyLogTests` pattern: every category at
Trace, OpenIddict's dispatchers included):

```csharp
using Auth.IntegrationTests.Infrastructure;
using Microsoft.Extensions.Logging;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0023, criterion 25 at every level: a code, a token or a binding value is in no line at all. The handle and the ticket travel in
/// URLs, so only the request lines of ASP.NET Core and OpenIddict's dispatchers below Warning may hold them, the levels appsettings.json
/// turns off (residual risk 94, as Decision 17 of spec 0021 for a key in a path).
/// </summary>
public sealed class AgentTraceLogTests : AgentTestBase
{
    private static readonly string[] UrlLoggers =
        ["Microsoft.AspNetCore", "OpenIddict.Server.OpenIddictServerDispatcher", "OpenIddict.Client.OpenIddictClientDispatcher"];

    public AgentTraceLogTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        foreach (var category in new[]
        {
            "Default", "Microsoft", "Microsoft.AspNetCore", "Microsoft.EntityFrameworkCore", "OpenIddict",
            "OpenIddict.Server.OpenIddictServerDispatcher", "OpenIddict.Client.OpenIddictClientDispatcher",
            "OpenIddict.Validation.OpenIddictValidationDispatcher",
        })
        {
            Factory.WithSetting("Logging:LogLevel:" + category, "Trace");
        }
    }

    [Fact]
    public async Task No_log_line_at_trace_holds_a_code_a_token_or_a_binding_and_urls_stay_in_request_lines()
    {
        var secrets = await RunEverySecretPathAsync();

        Assert.Contains(Logs.Entries, e => e.Level <= LogLevel.Debug);   // the capture reached below Information
        Assert.Contains(Logs.Entries, e => e.Category.StartsWith("OpenIddict.", StringComparison.Ordinal));
        foreach (var secret in secrets.Never)
        {
            Assert.False(Logs.Text.Contains(secret, StringComparison.Ordinal), "A log line holds a code, a token or a binding value.");
        }

        var holding = Logs.Entries.Where(e => secrets.InUrls.Any(s => e.Message.Contains(s, StringComparison.Ordinal))).ToList();
        Assert.All(holding, e =>
        {
            Assert.True(e.Level < LogLevel.Warning, $"{e.Category} logs a handle or a ticket at {e.Level}.");
            Assert.Contains(UrlLoggers, l => e.Category.StartsWith(l, StringComparison.Ordinal));
        });
    }
}
```

If a line outside these rules holds a secret (for example OpenIddict's request line with a token that its own redaction misses), the
test is red: stop and report the line's category and level, never widen `UrlLoggers` or drop a secret from `Never`.

`tests/Auth.IntegrationTests/McpOpenApiTests.cs`:

```csharp
using System.Net.Http.Json;
using System.Text.Json;
using Auth.IntegrationTests.Infrastructure;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 27; the feature-off document is OpenApiSnapshotTests'.</summary>
public sealed class McpOpenApiTests(PostgresFixture postgres, KeyMaterialFixture keys) : AgentTestBase(postgres, keys)
{
    public static TheoryData<string, string, int[]> Operations => new()
    {
        { "/auth/oauth/requests/{handle}", "get", [200, 401, 403, 404] },
        { "/auth/oauth/requests/{handle}/approve", "post", [200, 400, 401, 403, 404] },
        { "/auth/oauth/requests/{handle}/deny", "post", [200, 401, 403, 404] },
        { "/auth/account/agents", "get", [200, 401] },
        { "/auth/account/agents/{id}", "delete", [204, 401, 404] },
        { "/auth/org/agents", "get", [200, 401, 403] },
        { "/auth/org/agents/{id}", "delete", [204, 401, 403, 404] },
        { "/auth/oauth/register", "post", [201, 400, 503] },
    };

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task The_document_lists_each_operation_with_its_answers(string path, string method, int[] statuses)
    {
        var document = await Client.GetFromJsonAsync<JsonElement>("/openapi/v1.json", TestContext.Current.CancellationToken);

        var operation = document.GetProperty("paths").GetProperty(path).GetProperty(method);
        foreach (var status in statuses)
        {
            Assert.True(operation.GetProperty("responses").TryGetProperty(status.ToString(System.Globalization.CultureInfo.InvariantCulture), out _),
                $"{method} {path} lacks {status}");
        }
    }

    [Fact]
    public async Task The_protocol_endpoints_are_not_in_the_document()
    {
        var paths = (await Client.GetFromJsonAsync<JsonElement>("/openapi/v1.json", TestContext.Current.CancellationToken))
            .GetProperty("paths").EnumerateObject().Select(p => p.Name).ToList();

        Assert.DoesNotContain("/auth/oauth/authorize", paths);
        Assert.DoesNotContain("/auth/oauth/token", paths);
        Assert.DoesNotContain(paths, p => p.Contains(".well-known", StringComparison.Ordinal));
    }
}
```

The document's address is the one `OpenApiSnapshotTests` reads (check it); a `401` and `429` come from `ProducesGuarded` and
`WithTooManyRequests`, as for every guarded endpoint.

- [ ] **Step 2: Run them and see them fail**

Run: build; `--filter-class "*AdminArgumentsTests"`, `"*McpOpenApiTests"`. Expected: compile errors, then the usage counts 8 and the
document has none of the paths.

- [ ] **Step 3: Write the code**

`AdminArguments`: the four records; the four `Usage` lines

```
          add-client     --name <name> --redirect-uri <uri> [--redirect-uri <uri> ...]
          list-clients   [--blocked]
          block-client   --client <id> | --host <host>
          unblock-client --client <id> | --host <host>
```

and a spec per command that can say "repeatable" and "exactly one of". Change the `Commands` table to
`(string[] Options, string[] Flags, string[] Repeatable, string[] OneOf)`; the eight existing rows get empty arrays. In the loop, a
repeatable option appends to a `List<string>` instead of `TryAdd`; after the loop, `OneOf` needs exactly one present
(`missing_option` for none, `unexpected_argument` for two, as the theory pins); `Options` keeps meaning "required". The switch gains:

```csharp
                "add-client" => new AddClientCommand(values["name"], repeated["redirect-uri"]),
                "list-clients" => new ListClientsCommand(flags.Contains("blocked")),
                "block-client" => new BlockClientCommand(values.GetValueOrDefault("client"), values.GetValueOrDefault("host")),
                "unblock-client" => new UnblockClientCommand(values.GetValueOrDefault("client"), values.GetValueOrDefault("host")),
```

with rows `["add-client"] = (["name"], [], ["redirect-uri"], [])` (a repeatable option is required at least once),
`["list-clients"] = ([], ["blocked"], [], [])`, `["block-client"] = ([], [], [], ["client", "host"])`, same for `unblock-client`.

`src/Auth.Server/Agents/AgentClientCommands.cs`:

```csharp
using Auth.Infrastructure.Persistence;
using Auth.Server.Audit;
using Auth.Server.Email;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Auth.Server.Agents;

/// <summary>One line of list-clients. BlockedHost: the blocked host that covers the client, when no block by id does.</summary>
public sealed record AgentClientLine(
    string ClientId, string Method, string Name, string? VerifiedHost, string RedirectHosts, DateTimeOffset RegisteredAt, DateTimeOffset? LastUsedAt,
    int ActiveGrants, DateTimeOffset? BlockedAt, string? BlockedHost);

/// <summary>Spec 0023 → Operator commands. Run from the CLI, whatever the manifest says (add-client works with self-registration off).</summary>
public sealed class AgentClientCommands(
    AuthDbContext db, AgentClientStore clients, AgentGrantRevoker revoker, OpenIddict.Abstractions.IOpenIddictApplicationManager applications,
    AuditLog audit, TimeProvider clock)
{
    public async Task<Outcome<string>> AddAsync(string name, IReadOnlyList<string> redirectUris, CancellationToken cancellationToken)
    {
        if (ClientNameRule.Normalize(name) is not { } normalized)
        {
            return Outcome.Fail<string>(AgentErrors.InvalidClientMetadata);
        }

        if (redirectUris.Count is 0 or > RedirectUriRule.MaxCount
            || redirectUris.Any(u => !Uri.TryCreate(u, UriKind.Absolute, out var uri) || !RedirectUriRule.IsAllowed(uri, webClient: false)))
        {
            return Outcome.Fail<string>(AgentErrors.InvalidRedirectUri);
        }

        var clientId = RegistrationEndpoint.NewClientId();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await clients.CreateAsync(new NewAgentClient(clientId, AgentClient.Operator, normalized, null, redirectUris, null, null), cancellationToken);
        audit.Stage(new AuditEntry
        {
            Kind = AuditKinds.AgentClientAdded,
            Details = new Dictionary<string, object?> { ["client_id"] = clientId, ["name"] = normalized },
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Outcome.Ok(clientId);
    }

    public async Task<IReadOnlyList<AgentClientLine>> ListAsync(bool blockedOnly, CancellationToken cancellationToken)
    {
        var now = StorableTime.Now(clock);
        var blockedHosts = (await db.AgentClientHostBlocks.AsNoTracking().Select(b => b.Host).ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.Ordinal);
        var rows = await db.AgentClients.AsNoTracking()
            .OrderByDescending(c => c.RegisteredAt)
            .Select(c => new
            {
                Client = c,
                Active = AgentGrants.Live(db.AgentGrants.Where(g => g.ApplicationId == c.ApplicationId), db, now).Count(),
            })
            .ToListAsync(cancellationToken);
        var lines = new List<AgentClientLine>();
        foreach (var row in rows)
        {
            var application = await applications.FindByIdAsync(row.Client.ApplicationId, cancellationToken);
            var uris = application is null ? [] : await applications.GetRedirectUrisAsync(application, cancellationToken);
            var verified = row.Client.Method == AgentClient.MetadataDocument ? new Uri(row.Client.ClientId).IdnHost : null;
            List<string> hosts = [.. uris.Select(u => new Uri(u).IdnHost).Distinct(StringComparer.Ordinal)];
            var blockedHost = verified is not null && blockedHosts.Contains(verified)
                ? verified
                : hosts.FirstOrDefault(blockedHosts.Contains);
            if (blockedOnly && row.Client.BlockedAt is null && blockedHost is null)
            {
                continue;
            }

            lines.Add(new AgentClientLine(
                row.Client.ClientId, row.Client.Method, row.Client.Name, verified, string.Join(',', hosts),
                row.Client.RegisteredAt, row.Client.LastUsedAt, row.Active, row.Client.BlockedAt, blockedHost));
        }

        return lines;
    }

    /// <summary>
    /// One transaction per command. Locks each covered client's row, then its grants (spec 0023 → Lock order). A host block adds the
    /// host row and ends the grants of the clients it covers; it does not set BlockedAt on them (the host row is what refuses them, at
    /// both endpoints, through AgentClientStore.IsBlockedAsync and AgentClientResolver), so removing the host row is the whole unblock.
    /// </summary>
    public async Task<Outcome<int>> BlockAsync(string? clientId, string? host, CancellationToken cancellationToken)
    {
        var now = StorableTime.Now(clock);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        int revoked;
        if (host is not null)
        {
            var lowered = host.Trim().ToLowerInvariant();
            if (RedirectUriRule.IsLoopbackHost(lowered))
            {
                return Outcome.Fail<int>(AgentErrors.LoopbackHost);
            }

            if (!await db.AgentClientHostBlocks.AnyAsync(b => b.Host == lowered, cancellationToken))
            {
                db.AgentClientHostBlocks.Add(new AgentClientHostBlock { Host = lowered, BlockedAt = now });
            }

            revoked = 0;
            foreach (var applicationId in await clients.ClientsOnHostAsync(lowered, cancellationToken))
            {
                revoked += await EndGrantsAsync(applicationId, setBlockedAt: null, cancellationToken);
            }

            Stage(AuditKinds.AgentClientBlocked, "host", lowered, revoked);
        }
        else
        {
            if (await clients.FindByClientIdAsync(clientId!, cancellationToken) is not { } client)
            {
                return Outcome.Fail<int>(TenancyErrors.NotFound);
            }

            revoked = await EndGrantsAsync(client.ApplicationId, setBlockedAt: now, cancellationToken);
            Stage(AuditKinds.AgentClientBlocked, "client_id", client.ClientId, revoked);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Outcome.Ok(revoked);
    }

    /// <summary>Removes the block only. Revoked grants stay revoked. A client blocked by its id stays blocked after a host unblock.</summary>
    public async Task<Outcome<int>> UnblockAsync(string? clientId, string? host, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (host is not null)
        {
            var lowered = host.Trim().ToLowerInvariant();
            if (await db.AgentClientHostBlocks.Where(b => b.Host == lowered).ExecuteDeleteAsync(cancellationToken) == 0)
            {
                return Outcome.Fail<int>(TenancyErrors.NotFound);
            }

            Stage(AuditKinds.AgentClientUnblocked, "host", lowered, null);
        }
        else
        {
            if (await db.AgentClients.Where(c => c.ClientId == clientId && c.BlockedAt != null)
                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.BlockedAt, (DateTimeOffset?)null), cancellationToken) == 0)
            {
                return Outcome.Fail<int>(TenancyErrors.NotFound);
            }

            Stage(AuditKinds.AgentClientUnblocked, "client_id", clientId!, null);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Outcome.Ok(0);
    }

    private async Task<int> EndGrantsAsync(string applicationId, DateTimeOffset? setBlockedAt, CancellationToken cancellationToken)
    {
        await db.AgentClients.FromSql($"""SELECT * FROM "AgentClients" WHERE "ApplicationId" = {applicationId} FOR UPDATE""")
            .SingleAsync(cancellationToken);
        if (setBlockedAt is { } now)
        {
            await db.AgentClients.Where(c => c.ApplicationId == applicationId && c.BlockedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.BlockedAt, now), cancellationToken);
        }

        var grants = await db.AgentGrants.Where(g => g.ApplicationId == applicationId && g.RevokedAt == null).Select(g => g.Id)
            .ToListAsync(cancellationToken);
        var revoked = 0;
        foreach (var id in grants)
        {
            revoked += await revoker.RevokeAsync(id, AgentGrant.ReasonClientBlocked, null, audited: true, cancellationToken) ? 1 : 0;
        }

        return revoked;
    }

    private void Stage(string kind, string key, string value, int? grantsRevoked)
    {
        var details = new Dictionary<string, object?> { [key] = value };
        if (grantsRevoked is { } count)
        {
            details["grants_revoked"] = count;
        }

        audit.Stage(new AuditEntry { Kind = kind, Details = details });
    }
}
```

`AgentClientStore` gains `ClientsOnHostAsync` (the database narrows the rows by text, so a block reads only the rows that name the host,
however many redeemed clients there are; the exact host is decided after parsing):

```csharp
    /// <summary>
    /// Spec 0023 → Operator commands: the application ids of the clients a host block covers, a metadata-document client whose id is on
    /// the host and a client with a redirect URI on it. <paramref name="host"/> is lower case, as BlockAsync passes it.
    /// </summary>
    public async Task<IReadOnlyList<string>> ClientsOnHostAsync(string host, CancellationToken cancellationToken)
    {
        var marker = "//" + host;   // strpos, not LIKE: no character of a host is a pattern
        var rows = await db.Set<OpenIddictEntityFrameworkCoreApplication>().AsNoTracking()
            .Where(a => db.AgentClients.Any(c => c.ApplicationId == a.Id)
                && ((a.ClientId != null && a.ClientId.ToLower().Contains(marker))
                    || (a.RedirectUris != null && a.RedirectUris.ToLower().Contains(marker))))
            .Select(a => new { a.Id, a.ClientId, a.RedirectUris })
            .ToListAsync(cancellationToken);
        return [.. rows
            .Where(r => OnHost(r.ClientId, host)
                || (r.RedirectUris is not null && JsonSerializer.Deserialize<string[]>(r.RedirectUris)!.Any(u => OnHost(u, host))))
            .Select(r => r.Id!)];
    }

    private static bool OnHost(string? uri, string host) =>
        Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && string.Equals(parsed.IdnHost, host, StringComparison.Ordinal);
```

It needs `using System.Text.Json;` and `using OpenIddict.EntityFrameworkCore.Models;`. OpenIddict keeps `RedirectUris` as a JSON array
in one text column (`OpenIddictEntityFrameworkCoreApplication.RedirectUris`). `RedirectUriRule` gains `IsLoopbackHost(string host)` (`localhost`, `127.0.0.1`,
`[::1]` and `::1`). A grant that is already unredeemed is revoked too (`RevokedAt` null); the pruner deletes it a day after consent.
`AgentErrors.LoopbackHost = "loopback_host"` joins the catalog (`ErrorCatalog`, `docs/integration/errors.md`).

`TenancyServices.AddTenancy`, after the two `ApiKeys` lines (the list the host and the CLI share; `AdminCli.RunAsync` adds the
OpenIddict core managers the store needs):

```csharp
        // Spec 0023: the client commands, run from the CLI whatever the manifest says. The store moves here from Program.cs (Task 7).
        services.AddScoped<Auth.Server.Agents.AgentClientStore>();
        services.AddScoped<Auth.Server.Agents.AgentClientCommands>();
```

and remove `builder.Services.AddScoped<AgentClientStore>();` from `Program.cs` (Task 7), so it is registered once.

`AdminCli.RunAsync`: the dispatch at the end of the `try` becomes

```csharp
            using var scope = app.Services.CreateScope();
            var operatorCommands = scope.ServiceProvider.GetRequiredService<OperatorCommands>();
            var keyCommands = scope.ServiceProvider.GetRequiredService<ApiKeyCommands>();
            var clientCommands = scope.ServiceProvider.GetRequiredService<AgentClientCommands>();
            return command switch
            {
                CreateKeyCommand or RevokeKeyCommand or ListKeysCommand => await ExecuteKeyAsync(command, keyCommands, output, error, cancellationToken),
                AddClientCommand or ListClientsCommand or BlockClientCommand or UnblockClientCommand =>
                    await ExecuteClientAsync(command, clientCommands, output, error, cancellationToken),
                _ => await ExecuteAsync(command, operatorCommands, output, error, cancellationToken),
            };
```

and the new method, after `ExecuteKeyAsync`:

```csharp
    /// <summary>Spec 0023 → Operator commands.</summary>
    private static async Task<int> ExecuteClientAsync(
        AdminCommand command, AgentClientCommands clientCommands, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        switch (command)
        {
            case AddClientCommand add:
                var added = await clientCommands.AddAsync(add.Name, add.RedirectUris, cancellationToken);
                if (!added.Succeeded)
                {
                    return await RefusedAsync(added.Without, error);
                }

                await output.WriteLineAsync(added.Value);
                return Done;

            case ListClientsCommand list:
                foreach (var line in await clientCommands.ListAsync(list.Blocked, cancellationToken))
                {
                    await output.WriteLineAsync(string.Join('\t',
                        line.ClientId, line.Method, line.Name, line.VerifiedHost ?? "-", line.RedirectHosts, ApiKeyFormat.Timestamp(line.RegisteredAt),
                        line.LastUsedAt is { } used ? ApiKeyFormat.Timestamp(used) : "-",
                        line.ActiveGrants.ToString(CultureInfo.InvariantCulture),
                        line.BlockedAt is { } at ? ApiKeyFormat.Timestamp(at) : line.BlockedHost is { } host ? "host " + host : "-"));
                }

                return Done;

            case BlockClientCommand block:
                var blocked = await clientCommands.BlockAsync(block.Client, block.Host, cancellationToken);
                if (blocked.Error == AgentErrors.LoopbackHost)
                {
                    await error.WriteLineAsync($"error: {AgentErrors.LoopbackHost}");
                    await error.WriteLineAsync("hint: loopback hosts cannot be blocked; block the client id instead");
                    return Refused;
                }

                if (!blocked.Succeeded)
                {
                    return await RefusedAsync(blocked.Without, error);
                }

                await output.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"blocked, {blocked.Value} grants revoked"));
                return Done;

            case UnblockClientCommand unblock:
                var unblocked = await clientCommands.UnblockAsync(unblock.Client, unblock.Host, cancellationToken);
                if (!unblocked.Succeeded)
                {
                    return await RefusedAsync(unblocked.Without, error);
                }

                await output.WriteLineAsync("unblocked");
                return Done;

            default:
                throw new InvalidOperationException("A command that the parser makes is not handled.");
        }
    }
```

`AdminCli.cs` adds `using Auth.Server.Agents;`. The ninth field is the time of a block by id, or `host <host>` for a client covered only
by a host block, or `-`; `list-clients --blocked` lists both kinds (`A_host_block_revokes_the_grants_on_the_host_and_list_clients_shows_it`).

`Program.cs`: remove `.ExcludeFromDescription()` from the register endpoint and the approval API group, and add their `Produces`
metadata: register `.Produces<RegistrationResponse>(201).ProducesOAuthError(400, codes).ProducesOAuthError(503, "temporarily_unavailable")`;
the approval API `.Produces<ConsentRequestView>()`, `.Produces<ConsentRedirect>()`, `.ProducesError(...)` with the codes of Task 13 and
`.ProducesGuarded()`. Endpoints mapped only while on are absent from the document while off, so the snapshot does not change.

- [ ] **Step 4: Run them and see them pass, then the snapshot**

Run: build; `--filter-class "*AdminArgumentsTests"`, `"*AgentClientCliTests"`, `"*AgentAuditTests"`, `"*AgentLogTests"`,
`"*AgentTraceLogTests"`, `"*McpOpenApiTests"`, `"*ClientRegistrationSwitchTests"`, `"*ApiKeyCliTests"`, `"*ApiKeyCliRefusalTests"`,
`"*AdminCliTests"`, `"*PersonalSpaceCliTests"`, `"*DeleteOrgCommandTests"` (the existing CLI classes),
`"*OpenApiSnapshotTests"`, `"*ErrorCatalogTests"`. Expected: green. `OpenApiSnapshotTests` must pass without regeneration: the snapshot is
the feature-off document. If it fails, run `bash scripts/openapi-snapshot.sh`, read the diff, and stop if it shows any path of this spec
(the switch leaks); a diff in an unrelated description is a separate finding to report.

Teeth:
- `The_usage_names_twelve_commands` goes red with one `Usage` line removed.
- `Blocking_a_client_revokes_every_grant_and_writes_the_audit` goes red when `EndGrantsAsync` skips the revoker.
- `A_full_flow_leaves_no_secret_in_any_row` goes red when `ConsentEndpoints.DenyAsync`/`ConsentIssuer` put the handle in `Details`
  (try `["handle"] = handle` once).
- `No_log_line_at_the_shipped_levels_holds_a_secret` goes red when `AuthorizeEndpoint` logs the location at Information (try it once).
- `No_log_line_at_trace_holds_a_code_a_token_or_a_binding_and_urls_stay_in_request_lines` goes red when `AgentGrantCheck` logs the
  presented refresh token at Debug (try it once).
- `A_host_block_revokes_the_grants_on_the_host_and_list_clients_shows_it` goes red when `BlockAsync` skips the loop over
  `ClientsOnHostAsync`, and when `ListAsync` ignores the host blocks.
- `The_document_lists_each_operation_with_its_answers` goes red when the approval API keeps `.ExcludeFromDescription()`.

- [ ] **Step 5: Hand back** (the orchestrator commits `feat(mcp): operator commands, audit and log checks, OpenAPI`)

---

### Task 19: The Python package and the notes backend's `/mcp`

Criteria 19 (the package side: a token for resource A is refused by resource B), 29 and 30. The package `auth-core-fastapi` becomes
0.3.0: a token with a `client_id` claim is an agent's, `current_user` and `current_caller` refuse it, `current_agent` takes only it,
`require_permission` takes it only with `allow_agents=True`, and two helpers write the protected resource metadata and the challenge.
The notes backend gets a hand-written MCP endpoint at `/mcp` (M14) with two tools, its metadata document, the Origin check and CORS for
allowed origins only. The agent's token is read in `/mcp` and nowhere else; `/api` keeps refusing it.

**Files:**
- Create: `clients/python/src/auth_core_fastapi/_mcp.py`, `samples/notes-api/src/notes_api/mcp.py`
- Modify: `clients/python/src/auth_core_fastapi/_principal.py`, `_verify.py` (`_principal` only), `_core.py`, `__init__.py`;
  `clients/python/README.md` (install line, one paragraph); `docs/integration/python-fastapi.md` (install line only; the section comes in
  Task 21); `skills/auth-core-integrate/references/fastapi.md` (the tag only; the file comes from plan 0014);
  `samples/notes-api/requirements.txt` and `requirements-image.txt` (the comment's tag only);
  `samples/notes-api/src/notes_api/settings.py`, `app.py`; `samples/notes-api/Caddyfile`, `samples/notes-api/compose.yml`,
  `samples/notes-api/auth.yaml`
- Test: `clients/python/tests/test_agent_tokens.py` (new), `clients/python/tests/test_metadata.py` (four tests and the module docstring
  change, named in Step 1), `samples/notes-api/tests/test_mcp.py` (new)

**Interfaces:**
- Consumes: the agent token claims of Task 15 (`iss`, `aud` = the resource, `sub`, `org_id`, `org_kind`, `roles` `[]`, `permissions`,
  `scope`, `client_id`, `grant_id`, `exp`, `iat`, `jti`, `oi_tkn_id`); the resource and consent keys of Task 2
  (`Auth:Mcp:Resources:<n>`, `Auth:App:FrontendUrls:AgentConsent`); the manifest block `mcp: {enabled: true}` of Task 2.
- Produces (Python, package 0.3.0):
  - `Principal(..., client_id: str | None = None, grant_id: str | None = None)` (keyword-only, before `org_kind`, which stays last);
    `Principal.is_agent -> bool`; `kind == "agent"` for an agent.
  - `AuthCore.current_agent(request) -> Principal`; `AuthCore.caller(allow_keys: bool = False, allow_agents: bool = False) ->
    Callable[[Request], Principal]`; `AuthCore.require_permission(permission, allow_keys=False, allow_agents=False)`.
  - `protected_resource_metadata(resource: str, issuer: str, scopes: Iterable[str]) -> dict`;
    `bearer_challenge(resource_metadata_url: str, scope: str, error: str | None = None) -> str`.
- Produces (notes backend): `create_app(settings, *, engine=None, auth=None, mcp_auth=None, migrate=True)`; `Settings.auth_mcp_resource`
  (`AUTH_MCP_RESOURCE`), `Settings.mcp_allowed_origins` (`MCP_ALLOWED_ORIGINS`, comma list); `notes_api.mcp.install_mcp(app, *, auth,
  resource, issuer, origins, notes)`, `McpNotes(list_notes, add_note, valid_text)`, `metadata_url(resource)`, `CURRENT = "2026-07-28"`,
  `LEGACY = "2025-11-25"`. Task 21's script and Task 20's Playwright test call `POST /mcp` through the proxy.

- [ ] **Step 1: Probes, recorded in the hand-back**

1. `python -m pip index versions mcp` (the MCP Python SDK). Record the newest version and whether its release notes name the revision
   2026-07-28. The ruling of M14 stands either way: the endpoint is hand-written, and no package is added to `requirements-image.txt`.
2. Read `schema/2026-07-28/schema.ts` of the repository `modelcontextprotocol/modelcontextprotocol` (the published schema of the
   revision). Record the allowed values of `cacheScope`, the name of the `_meta` key of the protocol version, the error codes for a header
   mismatch and an unsupported version, and the shape of `server/discover`'s result. This plan uses `cacheScope: "public"`,
   `io.modelcontextprotocol/protocolVersion`, `-32020`, `-32022` and the result of Step 3. Where the schema differs, stop and report
   with the schema's text; do not guess a value.
3. Read the version the MCP Inspector sends (`npx @modelcontextprotocol/inspector --version`, and its `MCP-Protocol-Version` header in
   the browser's network panel in Task 22). This plan accepts `2025-11-25` and `2025-06-18` in the older era (M14).

- [ ] **Step 2: Write the failing package tests**

`clients/python/tests/test_metadata.py`, changed (named; nothing else in the file changes):

- the module docstring: `version 0.2.0` becomes `version 0.3.0`;
- `test_the_version_is_0_1_1_and_has_one_source`: `"0.2.0"` becomes `"0.3.0"` (the name stays, as every earlier release kept it);
- `test_the_readme_is_in_the_metadata_and_names_the_install_line`: `@python-v0.2.0#` becomes `@python-v0.3.0#` in the asserted line;
- `test_the_guide_and_the_sample_name_the_new_tag`: `"@python-v0.2.0#subdirectory=clients/python"` and `"python-v0.2.0"` become
  `...0.3.0...`;
- `test_a_wheel_carries_the_licence_the_readme_and_the_version`: `"Version: 0.2.0"` becomes `"Version: 0.3.0"`.

`clients/python/tests/test_agent_tokens.py` (new):

```python
"""Agent tokens (Auth-Core spec 0023): who takes them, who refuses them, and the two helpers of an MCP server."""

from dataclasses import fields

import pytest
from fastapi import Depends, FastAPI
from fastapi.testclient import TestClient

from auth_core_fastapi import AuthCore, JwksCache, Principal, bearer_challenge, protected_resource_metadata
from helpers import ISSUER, JWKS_URL, MISSING, assert_unauthorized, bearer

RESOURCE_A = "http://localhost:8088/mcp"
RESOURCE_B = "http://localhost:8088/mcp-b"
METADATA_A = "http://localhost:8088/.well-known/oauth-protected-resource/mcp"


def agent(signer, **overrides) -> str:
    """An agent's token for RESOURCE_A, as Auth-Core issues it: no roles, a client and a grant."""
    claims = {"aud": RESOURCE_A, "roles": [], "client_id": "client-1", "grant_id": "grant-1", "scope": "notes:read notes:write"}
    claims.update(overrides)
    return signer.token(**claims)


def person(signer, **overrides) -> str:
    """A person's token whose audience is the MCP server: only `current_agent` must tell it apart."""
    return signer.token(aud=RESOURCE_A, **overrides)


def view(principal: Principal) -> dict:
    return {
        "kind": principal.kind,
        "sub": principal.sub,
        "client_id": principal.client_id,
        "grant_id": principal.grant_id,
        "permissions": sorted(principal.permissions),
    }


def resource_app(auth: AuthCore) -> FastAPI:
    app = FastAPI()
    auth.install(app)

    @app.get("/user")
    def user(principal: Principal = Depends(auth.current_user)):
        return view(principal)

    @app.get("/caller")
    def caller(principal: Principal = Depends(auth.current_caller)):
        return view(principal)

    @app.get("/agent")
    def only_agents(principal: Principal = Depends(auth.current_agent)):
        return view(principal)

    @app.get("/both")
    def both(principal: Principal = Depends(auth.caller(allow_agents=True))):
        return view(principal)

    @app.get("/read")
    def read(principal: Principal = Depends(auth.require_permission("notes:read", allow_agents=True))):
        return view(principal)

    @app.get("/write-agents")
    def write_agents(principal: Principal = Depends(auth.require_permission("notes:write", allow_agents=True))):
        return view(principal)

    @app.get("/write-people")
    def write_people(principal: Principal = Depends(auth.require_permission("notes:write"))):
        return view(principal)

    return app


def resource_auth(jwks, clock, audience: str = RESOURCE_A) -> AuthCore:
    return AuthCore(ISSUER, audience, JWKS_URL, jwks_cache=JwksCache(JWKS_URL, clock=clock, fetch=jwks))


@pytest.fixture
def mcp(jwks, clock) -> TestClient:
    return TestClient(resource_app(resource_auth(jwks, clock)))


def test_an_agent_token_is_an_agent_principal(mcp, key1):
    response = mcp.get("/agent", headers=bearer(agent(key1)))

    assert response.status_code == 200
    assert response.json() == {
        "kind": "agent", "sub": "user-1", "client_id": "client-1", "grant_id": "grant-1",
        "permissions": ["notes:read", "notes:write"],
    }


def test_current_user_refuses_an_agent(mcp, key1):
    assert_unauthorized(mcp.get("/user", headers=bearer(agent(key1))))


def test_current_caller_refuses_an_agent(mcp, key1):
    assert_unauthorized(mcp.get("/caller", headers=bearer(agent(key1))))


@pytest.mark.parametrize("path", ["/user?allow_agents=true", "/caller?allow_agents=true", "/write-people?allow_agents=true"])
def test_allow_agents_in_the_query_string_does_not_let_an_agent_in(mcp, key1, path):
    """M15: a parameter of a dependency is read from the query string; the switch is a factory argument, never a parameter."""
    assert_unauthorized(mcp.get(path, headers=bearer(agent(key1))))


def test_current_agent_refuses_a_person(mcp, key1):
    assert_unauthorized(mcp.get("/agent", headers=bearer(person(key1))))


def test_caller_with_allow_agents_takes_a_person_and_an_agent(mcp, key1):
    assert mcp.get("/both", headers=bearer(person(key1))).json()["kind"] == "person"
    assert mcp.get("/both", headers=bearer(agent(key1))).json()["kind"] == "agent"


def test_require_permission_takes_an_agent_only_when_allowed(mcp, key1):
    assert mcp.get("/read", headers=bearer(agent(key1))).status_code == 200
    assert_unauthorized(mcp.get("/write-people", headers=bearer(agent(key1))))


def test_an_agent_without_the_permission_is_forbidden(mcp, key1):
    response = mcp.get("/write-agents", headers=bearer(agent(key1, permissions=["notes:read"])))

    assert response.status_code == 403
    assert response.json() == {"error": "forbidden"}


def test_a_token_for_resource_a_is_refused_by_resource_b(jwks, clock, key1):
    """Criterion 19, the package side: the audience is compared exactly."""
    server_b = TestClient(resource_app(resource_auth(jwks, clock, RESOURCE_B)))

    assert_unauthorized(server_b.get("/agent", headers=bearer(agent(key1))))
    assert server_b.get("/agent", headers=bearer(agent(key1, aud=RESOURCE_B))).status_code == 200


@pytest.mark.parametrize(
    "overrides",
    [
        {"client_id": ""},
        {"client_id": None},
        {"client_id": 5},
        {"client_id": ["client-1"]},
        {"grant_id": MISSING},
        {"grant_id": ""},
        {"grant_id": None},
        {"client_id": MISSING},  # a grant without a client is no token Auth-Core issues
    ],
)
def test_a_broken_agent_claim_is_a_401(mcp, key1, overrides):
    assert_unauthorized(mcp.get("/both", headers=bearer(agent(key1, **overrides))))


def test_the_principal_keeps_org_kind_last_and_the_positional_order():
    names = [field.name for field in fields(Principal)]

    assert names[:4] == ["sub", "org_id", "roles", "permissions"]
    assert names[-1] == "org_kind"
    built = Principal("user-1", "org-1", (), frozenset())
    assert built.is_agent is False
    assert built.client_id is None and built.grant_id is None


def test_protected_resource_metadata_is_the_document_of_the_spec():
    assert protected_resource_metadata(RESOURCE_A, ISSUER, ["notes:read", "notes:write"]) == {
        "resource": "http://localhost:8088/mcp",
        "authorization_servers": ["http://localhost:8088/auth"],
        "scopes_supported": ["notes:read", "notes:write"],
        "bearer_methods_supported": ["header"],
    }


def test_bearer_challenge_without_and_with_an_error():
    assert bearer_challenge(METADATA_A, "notes:read") == (
        'Bearer resource_metadata="http://localhost:8088/.well-known/oauth-protected-resource/mcp", scope="notes:read"'
    )
    assert bearer_challenge(METADATA_A, "notes:write", error="insufficient_scope") == (
        'Bearer error="insufficient_scope", scope="notes:write", '
        'resource_metadata="http://localhost:8088/.well-known/oauth-protected-resource/mcp"'
    )


@pytest.mark.parametrize("bad", [chr(34), chr(92), chr(10), chr(13), chr(0), chr(127), chr(233)])
def test_bearer_challenge_refuses_a_value_that_would_break_the_header(bad):
    with pytest.raises(ValueError):
        bearer_challenge(METADATA_A + bad, "notes:read")
    with pytest.raises(ValueError):
        bearer_challenge(METADATA_A, "notes:read" + bad)
    with pytest.raises(ValueError):
        bearer_challenge(METADATA_A, "notes:read", error="insufficient_scope" + bad)


@pytest.mark.parametrize("call", [lambda: protected_resource_metadata("", ISSUER, []), lambda: protected_resource_metadata(RESOURCE_A, "", [])])
def test_protected_resource_metadata_refuses_an_empty_resource_or_issuer(call):
    with pytest.raises(ValueError):
        call()
```

`key1`, `jwks`, `clock`, `bearer`, `MISSING` and `assert_unauthorized` are the existing fixtures and helpers (`tests/conftest.py`,
`tests/helpers.py`); `Signer.token(**overrides)` sets or drops claims. If `helpers.py` is imported under another name in the existing tests,
use that import line instead.

- [ ] **Step 3: Run the package tests and see them fail**

Run: `cd clients/python && python -m pytest -q tests/test_agent_tokens.py tests/test_metadata.py`
Expected: `ImportError` for `bearer_challenge`; after a stub module, failures in every agent test (an agent's token is a person's today)
and the four metadata tests (`0.2.0`).

- [ ] **Step 4: Write the package code**

`clients/python/src/auth_core_fastapi/_principal.py`: two fields before `org_kind`, the property, one paragraph of the docstring:

```python
    sub: str
    org_id: str
    roles: tuple[str, ...]
    permissions: frozenset[str]
    kind: str = field(default="person", kw_only=True)
    key_id: str | None = field(default=None, kw_only=True)
    expires_at: datetime | None = field(default=None, kw_only=True)
    client_id: str | None = field(default=None, kw_only=True)
    grant_id: str | None = field(default=None, kw_only=True)
    org_kind: str = "organization"

    @property
    def is_key(self) -> bool:
        return self.kind == "key"

    @property
    def is_agent(self) -> bool:
        return self.kind == "agent"
```

Docstring paragraph, after the one about keys: "`kind` is "agent" for the access token of an agent that a person connected (spec 0023): `sub` is that
person, `org_id` the company they chose, `roles` empty, `permissions` those granted to the agent, `client_id` the agent's client and
`grant_id` the grant a person or an admin can disconnect. Both are keyword-only, like `kind`."

`_verify.py`, the end of `_principal(claims)` (the checks above it do not change):

```python
    org_kind = claims["org_kind"] if "org_kind" in claims else "organization"
    if not (isinstance(org_kind, str) and org_kind in _ORG_KINDS):
        raise TokenRejected("claims")
    common = {"sub": sub, "org_id": org_id, "roles": tuple(roles), "permissions": frozenset(permissions), "org_kind": org_kind}
    # Spec 0023: an agent's token, and only an agent's, has client_id. A person's never does; a grant without a client is no token of
    # Auth-Core. Present, both must be non-empty text.
    if "client_id" not in claims:
        if "grant_id" in claims:
            raise TokenRejected("claims")
        return Principal(**common)
    client_id, grant_id = claims["client_id"], claims.get("grant_id")
    if not (isinstance(client_id, str) and client_id and isinstance(grant_id, str) and grant_id):
        raise TokenRejected("claims")
    return Principal(**common, kind="agent", client_id=client_id, grant_id=grant_id)
```

`_core.py`. `current_user` and `current_caller` keep their signatures (one parameter, `request`): their bodies call `_person`, which now
refuses agents. `_person`'s try block moves into `_verified`. New methods, in this order after `current_caller`:

```python
    def current_agent(self, request: Request) -> Principal:
        """FastAPI dependency: the agent calling (spec 0023), or 401, or 503 when the key cannot be had.

        Agents only: a person's token is a 401 here, and so is an API key. An MCP server builds its `AuthCore` with its resource
        as the audience and uses this. A plain `def`, as `current_user`.
        """
        return self._agent(self._bearer(request))

    def caller(self, allow_keys: bool = False, allow_agents: bool = False) -> Callable[[Request], Principal]:
        """A FastAPI dependency for the callers asked for: a person always; an API key with `allow_keys=True` (when keys are
        configured); an agent with `allow_agents=True`.

        The choice is made here, when the route is declared, and never by the request: a dependency's own parameters are filled from
        the query string, so `current_caller` takes no switch (plan 0023, M15).
        """

        def dependency(request: Request) -> Principal:
            token = self._bearer(request)
            if allow_keys and self._key_verifier is not None and token.startswith(KEY_PREFIX):
                return self._program(token, request)
            principal = self._verified(token)
            if principal.is_agent and not allow_agents:
                log.debug("token rejected: an agent's token on a route that does not take agents")
                raise AuthError(401)
            return principal

        return dependency
```

`require_permission` gains the third argument and uses `caller`:

```python
    def require_permission(
        self, permission: str, allow_keys: bool = False, allow_agents: bool = False
    ) -> Callable[..., Principal]:
        """FastAPI dependency: the caller, if it holds `permission`; else 401 or 403 (or 429 or 503 for a key).

        A person's token is read only; Auth-Core is never called for it. With `allow_keys=True` the caller may also be an
        API key, when keys are configured: Auth-Core checks it, and its answer is kept for up to 30 seconds. With
        `allow_agents=True` it may also be an agent (spec 0023); its permissions are those granted to it.
        """
        if not permission:
            raise ValueError("permission must not be empty")
        caller = self.caller(allow_keys, allow_agents)

        async def dependency(user: Principal = Depends(caller)) -> Principal:
            if permission not in user.permissions:
                log.debug("permission refused")
                raise AuthError(403, "forbidden")
            return user

        return dependency
```

`_person`, `_agent` and `_verified` (the old body of `_person` is `_verified`'s, unchanged):

```python
    def _person(self, token: str) -> Principal:
        principal = self._verified(token)
        if principal.is_agent:
            log.debug("token rejected: an agent's token where a person is wanted")
            raise AuthError(401)
        return principal

    def _agent(self, token: str) -> Principal:
        principal = self._verified(token)
        if not principal.is_agent:
            log.debug("token rejected: a person's token where an agent is wanted")
            raise AuthError(401)
        return principal

    def _verified(self, token: str) -> Principal:
        try:
            if token.startswith(KEY_PREFIX):
                raise TokenRejected("api_key")  # not where keys are taken: refused, and Auth-Core is not called
            return verify_token(token, self._keys, self._issuer, self._audience)
        except TokenRejected as rejected:
            log.debug("token rejected: %s", rejected.reason)
            raise AuthError(401) from None
        except KeyUnknown:
            log.debug("token rejected: the key is not in the key set")
            raise AuthError(401) from None
        except KeysUnavailable:
            log.debug("token not checked: the key is not held and the key set cannot be fetched")
            raise AuthError(503, "auth_unavailable") from None
```

`clients/python/src/auth_core_fastapi/_mcp.py` (new):

```python
"""Two helpers for a backend that is an MCP server (Auth-Core spec 0023): its protected resource metadata (RFC 9728) and the
`WWW-Authenticate` value of its 401 and 403 (MCP authorization 2026-07-28)."""

import re
from collections.abc import Iterable

# A value inside a quoted string of the header: printable ASCII without the quote and the backslash, so it needs no escaping.
_UNSAFE = re.compile(r'[^ -~]|["\\]')


def protected_resource_metadata(resource: str, issuer: str, scopes: Iterable[str]) -> dict:
    """The document an MCP server serves at /.well-known/oauth-protected-resource<path of the resource>.

    `resource` is the server's canonical URI, the audience of its agent tokens; `issuer` is Auth-Core's `iss`; `scopes` are the
    permissions an agent may ask for. The token goes in the Authorization header only.
    """
    if not resource or not issuer:
        raise ValueError("resource and issuer must not be empty")
    return {
        "resource": resource,
        "authorization_servers": [issuer],
        "scopes_supported": list(scopes),
        "bearer_methods_supported": ["header"],
    }


def bearer_challenge(resource_metadata_url: str, scope: str, error: str | None = None) -> str:
    """The `WWW-Authenticate` value: without `error` for a 401 (no token, or a token refused), with `error="insufficient_scope"` and
    the permission that is missing for a 403."""
    for value in (resource_metadata_url, scope, "" if error is None else error):
        if _UNSAFE.search(value):
            raise ValueError("a challenge value must be printable ASCII without a quote or a backslash")
    if error is None:
        return f'Bearer resource_metadata="{resource_metadata_url}", scope="{scope}"'
    return f'Bearer error="{error}", scope="{scope}", resource_metadata="{resource_metadata_url}"'
```

`__init__.py`: import the two helpers, add them to `__all__` (sorted: `"AuthCore", "AuthError", "JwksCache", "KeyCache", "Principal",
"__version__", "bearer_challenge", "protected_resource_metadata"`), `__version__ = "0.3.0"`, and two lines at the end of the module
docstring:

```python
    # An MCP server (spec 0023): AuthCore(issuer=..., audience=<the server's resource>) and Depends(auth.current_agent), or
    # Depends(auth.require_permission("notes:read", allow_agents=True)); protected_resource_metadata() and bearer_challenge().
```

`clients/python/README.md`: the install line's tag becomes `python-v0.3.0`; after the paragraph about `org_kind` one paragraph: "An agent
that a person connected to an MCP server (Auth-Core spec 0023) calls with a token whose audience is that server. `current_user` and
`current_caller` refuse it; `current_agent` takes only it, and `require_permission(..., allow_agents=True)` takes it beside a person.
`protected_resource_metadata()` and `bearer_challenge()` write the metadata document and the `WWW-Authenticate` value. In the package
released with `python-v0.3.0`." `docs/integration/python-fastapi.md` line 20 and the two `requirements*.txt` comment lines: `python-v0.2.0`
becomes `python-v0.3.0` (the two lines about `org_kind`'s history, 134 and 135, stay).

`skills/auth-core-integrate/references/fastapi.md` (plan 0014's kit; 0014 is built and merged before 0023, confirmed by the orchestrator,
07.12): every `python-v0.2.0` becomes `python-v0.3.0`. Its rule 13 (`scripts/check-skills.py`) asks that this file names only the tag of
the install line in `docs/integration/python-fastapi.md`, so the two files change in the same step. **Stop condition:** if the file is
absent, 0014 is not on this branch; stop and report, do not create the file. Then check every tracked file for the old tag:

```bash
git grep -n "python-v0.2.0" -- . ':!docs/superpowers'
python scripts/check-skills.py
```

Expected: `git grep` lists only lines that stay: in `CHANGELOG.md`, line 4 (the latest released tags; it changes when 0.3.0 is
released, not in this plan), the 0.2.0 entry's sentence and its `## python-v0.2.0` heading; and `docs/integration/python-fastapi.md:135`
(history). The root `README.md` names no
python tag. `site/dist/` and `site/src/content/docs/developers/` are generated and git-ignored (`site/.gitignore` lines 2 and 5), so the
site build carries the new tag. `check-skills.py` exits 0. Any other line: change it to `python-v0.3.0` if it is an install line, or stop
and report if it is not.

- [ ] **Step 5: Run the package suite and see it pass**

Run: `cd clients/python && python -m pytest -q`
Expected: every test passes; the count grows by the new file's cases (32 with the parametrized ones) and nothing else changes.

- [ ] **Step 6: Write the failing tests of the notes backend**

`samples/notes-api/tests/test_mcp.py` (new):

```python
"""The notes service's MCP endpoint (Auth-Core spec 0023, criterion 30): the challenge, the metadata, both revisions, both tools, the
Origin check, CORS, and the agent's token kept out of /api."""

import base64
import json
import time

import jwt
import pytest
from auth_core_fastapi import AuthCore, JwksCache
from fastapi.testclient import TestClient

from conftest import AUDIENCE, COMPANY_A, COMPANY_B, ISSUER, JWKS_URL, headers
from notes_api.app import create_app
from notes_api.mcp import CURRENT, LEGACY
from notes_api.settings import Settings

RESOURCE = "http://localhost:8088/mcp"
METADATA = "http://localhost:8088/.well-known/oauth-protected-resource/mcp"
ALLOWED = "http://localhost:8088"
VERSION_KEY = "io.modelcontextprotocol/protocolVersion"
CHALLENGE = f'Bearer resource_metadata="{METADATA}", scope="notes:read"'


def agent_token(signer, org_id=COMPANY_A, permissions=("notes:read", "notes:write"), audience=RESOURCE, drop=(), **extra) -> str:
    """Signed with the conftest `Signer`'s key and kid `k1`. Not `Signer.token`: that one fixes `aud` to `AUDIENCE` and has no `client_id`."""
    now = int(time.time())
    claims = {
        "iss": ISSUER, "aud": audience, "sub": "user-1", "org_id": org_id, "org_kind": "organization", "roles": [],
        "permissions": list(permissions), "scope": " ".join(permissions), "client_id": "client-1", "grant_id": "grant-1",
        "iat": now, "exp": now + 600,
    }
    claims.update(extra)
    for name in drop:
        claims.pop(name)
    return jwt.encode(claims, signer.key, algorithm="RS256", headers={"kid": "k1", "typ": "at+jwt"})


@pytest.fixture
def mcp_settings() -> Settings:
    return Settings(
        auth_issuer=ISSUER, auth_audience=AUDIENCE, auth_jwks_url=None, database_url="sqlite://",
        auth_mcp_resource=RESOURCE, mcp_allowed_origins=(ALLOWED,),
    )


@pytest.fixture
def mcp(mcp_settings, engine, auth, signer) -> TestClient:
    cache = JwksCache(JWKS_URL, fetch=lambda url, timeout: {"keys": [signer.jwk]})
    mcp_auth = AuthCore(ISSUER, RESOURCE, JWKS_URL, jwks_cache=cache)
    return TestClient(create_app(mcp_settings, engine=engine, auth=auth, mcp_auth=mcp_auth, migrate=False))


def call(client, method, params=None, *, token=None, version=CURRENT, request_id=1, extra=None, drop=()):
    """A request of the 2026-07-28 revision: the version in `_meta` and in the header, the method (and the tool) in headers too."""
    params = dict(params or {})
    params["_meta"] = {VERSION_KEY: version}
    body = {"jsonrpc": "2.0", "method": method, "params": params}
    if request_id is not None:
        body["id"] = request_id
    sent = {"Content-Type": "application/json", "MCP-Protocol-Version": version, "Mcp-Method": method}
    if method == "tools/call":
        sent["Mcp-Name"] = params.get("name", "")
    if token is not None:
        sent["Authorization"] = "Bearer " + token
    sent.update(extra or {})
    for name in drop:
        sent.pop(name, None)
    return client.post("/mcp", content=json.dumps(body), headers=sent)


def legacy(client, method, params=None, *, token, request_id=1, version=LEGACY):
    body = {"jsonrpc": "2.0", "method": method, "params": params or {}}
    if request_id is not None:
        body["id"] = request_id
    sent = {"Content-Type": "application/json", "Authorization": "Bearer " + token}
    if method != "initialize":
        sent["MCP-Protocol-Version"] = version
    return client.post("/mcp", content=json.dumps(body), headers=sent)


def structured(response) -> dict:
    result = response.json()["result"]
    assert result["isError"] is False
    assert json.loads(result["content"][0]["text"]) == result["structuredContent"]
    return result["structuredContent"]


def test_no_token_is_a_401_with_the_challenge(mcp):
    response = call(mcp, "tools/list")

    assert response.status_code == 401
    assert response.headers["www-authenticate"] == CHALLENGE
    assert response.content == b""
    assert response.headers["cache-control"] == "no-store"


def test_a_persons_token_is_refused_with_the_challenge(mcp, signer):
    response = call(mcp, "tools/list", extra=headers(signer))

    assert response.status_code == 401
    assert response.headers["www-authenticate"] == CHALLENGE


def test_a_persons_token_for_the_mcp_audience_is_refused_with_the_challenge(mcp, signer):
    # The audience is right; only the missing client_id makes it a person's token, so this test fails if the agent check is gone.
    response = call(mcp, "tools/list", token=agent_token(signer, drop=("client_id", "grant_id")))

    assert response.status_code == 401
    assert response.headers["www-authenticate"] == CHALLENGE


def test_a_token_for_another_resource_is_refused(mcp, signer):
    response = call(mcp, "tools/list", token=agent_token(signer, audience="http://localhost:8088/mcp-b"))

    assert response.status_code == 401
    assert response.headers["www-authenticate"] == CHALLENGE


def test_the_metadata_is_the_document_of_the_spec(mcp):
    response = mcp.get("/.well-known/oauth-protected-resource/mcp")

    assert response.status_code == 200
    assert response.json() == {
        "resource": "http://localhost:8088/mcp",
        "authorization_servers": ["http://localhost:8088/auth"],
        "scopes_supported": ["notes:read", "notes:write"],
        "bearer_methods_supported": ["header"],
    }


def test_discover_names_both_revisions_and_the_tools_capability(mcp, signer):
    response = call(mcp, "server/discover", token=agent_token(signer))

    assert response.status_code == 200
    result = response.json()["result"]
    assert result["resultType"] == "complete"
    assert result["supportedVersions"] == [CURRENT, LEGACY, "2025-06-18"]
    assert result["capabilities"] == {"tools": {}}
    assert result["_meta"]["io.modelcontextprotocol/serverInfo"] == {"name": "notes", "version": "1.0.0"}
    assert isinstance(result["ttlMs"], int) and isinstance(result["cacheScope"], str)


def test_tools_list_names_both_tools(mcp, signer):
    response = call(mcp, "tools/list", token=agent_token(signer))

    result = response.json()["result"]
    assert [tool["name"] for tool in result["tools"]] == ["list_notes", "create_note"]
    assert result["resultType"] == "complete"


def test_list_notes_returns_the_notes_of_the_agents_company_only(mcp, signer):
    assert mcp.post("/api/notes", json={"text": "of A"}, headers=headers(signer, COMPANY_A)).status_code == 201
    assert mcp.post("/api/notes", json={"text": "of B"}, headers=headers(signer, COMPANY_B)).status_code == 201

    response = call(mcp, "tools/call", {"name": "list_notes", "arguments": {}}, token=agent_token(signer, COMPANY_A))

    assert response.status_code == 200
    assert [note["text"] for note in structured(response)["notes"]] == ["of A"]


def test_create_note_adds_a_note_under_the_person(mcp, signer):
    response = call(mcp, "tools/call", {"name": "create_note", "arguments": {"text": "from the agent"}}, token=agent_token(signer))

    note = structured(response)["note"]
    assert note["text"] == "from the agent" and note["author_sub"] == "user-1"
    listed = mcp.get("/api/notes", headers=headers(signer, COMPANY_A)).json()
    assert [n["text"] for n in listed] == ["from the agent"]


def test_create_note_with_a_bad_text_is_a_tool_error(mcp, signer):
    for arguments in ({"text": ""}, {"text": "x" * 1001}, {"text": 5}, {}, {"text": "ok", "more": 1}):
        response = call(mcp, "tools/call", {"name": "create_note", "arguments": arguments}, token=agent_token(signer))
        assert response.status_code == 200
        assert response.json()["result"]["isError"] is True
    assert mcp.get("/api/notes", headers=headers(signer, COMPANY_A)).json() == []


def test_a_missing_permission_is_403_insufficient_scope(mcp, signer):
    token = agent_token(signer, permissions=("notes:read",))

    response = call(mcp, "tools/call", {"name": "create_note", "arguments": {"text": "no"}}, token=token)

    assert response.status_code == 403
    assert response.headers["www-authenticate"] == f'Bearer error="insufficient_scope", scope="notes:write", resource_metadata="{METADATA}"'
    assert response.json() == {"error": "insufficient_scope"}


def test_an_unknown_tool_is_32602(mcp, signer):
    response = call(mcp, "tools/call", {"name": "drop_notes", "arguments": {}}, token=agent_token(signer))

    assert response.status_code == 200
    assert response.json()["error"]["code"] == -32602


def test_a_foreign_origin_is_refused_before_the_token(mcp):
    response = call(mcp, "tools/list", extra={"Origin": "http://evil.example"})

    assert response.status_code == 403
    assert response.json() == {"error": "forbidden_origin"}
    assert "access-control-allow-origin" not in response.headers


@pytest.mark.parametrize("origin", ["null", "http://localhost:8088.evil.example", "HTTP://LOCALHOST:8088"])
def test_an_origin_that_only_looks_allowed_is_refused(mcp, signer, origin):
    assert call(mcp, "tools/list", token=agent_token(signer), extra={"Origin": origin}).status_code == 403


def test_an_allowed_origin_gets_cors_and_never_credentials(mcp, signer):
    preflight = mcp.options("/mcp", headers={"Origin": ALLOWED, "Access-Control-Request-Method": "POST"})
    response = call(mcp, "tools/list", extra={"Origin": ALLOWED})

    assert preflight.status_code == 204
    assert preflight.headers["access-control-allow-origin"] == ALLOWED
    assert preflight.headers["access-control-allow-methods"] == "POST, OPTIONS"
    assert "mcp-method" in preflight.headers["access-control-allow-headers"].lower()
    assert response.status_code == 401
    assert response.headers["access-control-allow-origin"] == ALLOWED
    assert response.headers["access-control-expose-headers"] == "WWW-Authenticate"
    assert "Origin" in response.headers["vary"]
    for answer in (preflight, response):
        assert "access-control-allow-credentials" not in answer.headers


def test_no_origin_passes(mcp, signer):
    response = call(mcp, "tools/list", token=agent_token(signer))

    assert response.status_code == 200
    assert "access-control-allow-origin" not in response.headers


@pytest.mark.parametrize(
    "extra, drop",
    [
        ({}, ("Mcp-Method",)),
        ({"Mcp-Method": "tools/list"}, ()),
        ({"MCP-Protocol-Version": LEGACY}, ()),
        ({}, ("MCP-Protocol-Version",)),
        ({}, ("Mcp-Name",)),
        ({"Mcp-Name": "create_note"}, ()),
        ({"Mcp-Name": "=?base64?bm90IGJhc2U2NA?="}, ()),
    ],
)
def test_a_header_that_does_not_match_the_body_is_32020(mcp, signer, extra, drop):
    response = call(mcp, "tools/call", {"name": "list_notes", "arguments": {}}, token=agent_token(signer), extra=extra, drop=drop)

    assert response.status_code == 400
    assert response.json()["error"]["code"] == -32020


def test_a_base64_tool_name_is_decoded(mcp, signer):
    encoded = "=?base64?" + base64.b64encode(b"list_notes").decode() + "?="

    response = call(mcp, "tools/call", {"name": "list_notes", "arguments": {}}, token=agent_token(signer), extra={"Mcp-Name": encoded})

    assert response.status_code == 200


def test_an_unsupported_version_is_32022(mcp, signer):
    response = call(mcp, "tools/list", token=agent_token(signer), version="2099-01-01")

    assert response.status_code == 400
    error = response.json()["error"]
    assert error["code"] == -32022
    assert error["data"] == {"supported": [CURRENT, LEGACY, "2025-06-18"], "requested": "2099-01-01"}


def test_an_unknown_method_is_404_32601(mcp, signer):
    response = call(mcp, "resources/list", token=agent_token(signer))

    assert response.status_code == 404
    assert response.json()["error"]["code"] == -32601


def test_a_notification_is_202(mcp, signer):
    response = call(mcp, "notifications/cancelled", token=agent_token(signer), request_id=None)

    assert response.status_code == 202
    assert response.content == b""


@pytest.mark.parametrize("raw, code", [(b"{", -32700), (b"[]", -32600), (b'{"jsonrpc":"2.0","id":1}', -32600), (b"x" * 17000, -32700)])
def test_a_broken_body_is_a_json_rpc_error(mcp, signer, raw, code):
    sent = {"Content-Type": "application/json", "Authorization": "Bearer " + agent_token(signer)}

    response = mcp.post("/mcp", content=raw, headers=sent)

    assert response.status_code == 400
    assert response.json()["error"]["code"] == code


def test_the_older_revision_initializes_and_calls_without_a_session(mcp, signer):
    token = agent_token(signer)

    started = legacy(mcp, "initialize", {"protocolVersion": LEGACY, "capabilities": {}, "clientInfo": {"name": "t", "version": "1"}}, token=token)
    initialized = legacy(mcp, "notifications/initialized", token=token, request_id=None)
    listed = legacy(mcp, "tools/list", token=token)
    called = legacy(mcp, "tools/call", {"name": "list_notes", "arguments": {}}, token=token)

    assert started.json()["result"] == {"protocolVersion": LEGACY, "capabilities": {"tools": {}}, "serverInfo": {"name": "notes", "version": "1.0.0"}}
    assert "mcp-session-id" not in started.headers
    assert initialized.status_code == 202
    assert [tool["name"] for tool in listed.json()["result"]["tools"]] == ["list_notes", "create_note"]
    assert structured(called) == {"notes": []}


def test_the_older_revision_refuses_a_version_header_it_does_not_serve(mcp, signer):
    response = legacy(mcp, "tools/list", token=agent_token(signer), version="2024-11-05")

    assert response.status_code == 400
    assert response.json()["error"]["code"] == -32022


@pytest.mark.parametrize("method", ["GET", "DELETE"])
def test_get_and_delete_are_405(mcp, signer, method):
    response = mcp.request(method, "/mcp", headers={"Authorization": "Bearer " + agent_token(signer)})

    assert response.status_code == 405
    assert response.headers["allow"] == "POST"


def test_the_notes_api_refuses_an_agents_token(mcp, signer):
    """The agent's token is for /mcp only: with the MCP audience it fails the audience check of /api, and with the notes audience it is
    still an agent's, which /api does not take."""
    for audience in (RESOURCE, AUDIENCE):
        token = agent_token(signer, audience=audience)
        response = mcp.get("/api/notes", headers={"Authorization": "Bearer " + token})
        assert response.status_code == 401
        assert response.headers["www-authenticate"] == "Bearer"


def test_without_a_resource_there_is_no_mcp(client, signer):
    assert client.post("/mcp", json={}, headers={"Authorization": "Bearer " + agent_token(signer)}).status_code == 404
    assert client.get("/.well-known/oauth-protected-resource/mcp").status_code == 404


def test_the_settings_read_the_mcp_variables():
    env = {"AUTH_ISSUER": ISSUER, "AUTH_AUDIENCE": AUDIENCE, "DATABASE_URL": "sqlite://"}

    assert Settings.from_env(env).auth_mcp_resource is None
    assert Settings.from_env(env).mcp_allowed_origins == ()
    full = Settings.from_env({**env, "AUTH_MCP_RESOURCE": RESOURCE, "MCP_ALLOWED_ORIGINS": " http://a.test ,http://b.test,, "})
    assert full.auth_mcp_resource == RESOURCE
    assert full.mcp_allowed_origins == ("http://a.test", "http://b.test")
```

`=?base64?bm90IGJhc2U2NA?=` is valid base64 of another text (`not base64`), so it decodes and does not match. If the existing tests import
`conftest` by another line, use theirs.

- [ ] **Step 7: Run them and see them fail**

Run: `cd samples/notes-api && python -m pytest -q tests/test_mcp.py`
Expected: `ImportError` for `notes_api.mcp`; with an empty module, every test fails (no `/mcp`, no settings fields).

- [ ] **Step 8: Write the notes backend's code**

`settings.py`: two fields after `auth_key_verify_url`, and their reading:

```python
    # MCP (Auth-Core spec 0023). Unset: the service has no /mcp and no metadata document.
    auth_mcp_resource: str | None = None  # the MCP server's canonical URI: the `aud` of agent tokens, as Auth:Mcp:Resources lists it
    mcp_allowed_origins: tuple[str, ...] = ()  # the browser origins that may call /mcp; any other Origin is a 403
```

```python
        def listed(name: str) -> tuple[str, ...]:
            return tuple(part.strip() for part in env.get(name, "").split(",") if part.strip())
```

and in `cls(...)`: `auth_mcp_resource=optional("AUTH_MCP_RESOURCE"), mcp_allowed_origins=listed("MCP_ALLOWED_ORIGINS"),`.

`app.py`:

1. Import `from .mcp import McpNotes, install_mcp`.
2. `create_app(settings, *, engine=None, auth=None, mcp_auth=None, migrate=True)`.
3. The body of `list_notes` becomes `return _notes_of(engine, _org_id(user))`, with:

```python
def _notes_of(engine: Engine, org_id: uuid.UUID) -> list[dict]:
    """The notes of one company, newest first: the only query for a list, from /api/notes and from the MCP tool."""
    with Session(engine) as session:
        statement = (
            select(Note)
            .where(Note.org_id == org_id)  # every query is filtered by the token's company
            .order_by(Note.created_at.desc(), Note.id.desc())
        )
        return [_view(note) for note in session.scalars(statement)]
```

4. `_insert` splits:

```python
def _insert(engine: Engine, org_id: uuid.UUID, author_sub: str, note_text: str) -> JSONResponse:
    return JSONResponse(_insert_view(engine, org_id, author_sub, note_text), status_code=201)


def _insert_view(engine: Engine, org_id: uuid.UUID, author_sub: str, note_text: str) -> dict:
    note = Note(org_id=org_id, author_sub=author_sub, text=note_text)
    with Session(engine) as session:
        session.add(note)
        session.flush()  # the id and the time are set now, so that the answer needs no second query
        view = _view(note)
        session.commit()
    return view
```

5. `_read_text`'s checks of the value move into `_valid_text`, which the MCP tool uses too:

```python
    value = document.get("text") if isinstance(document, dict) else None
    if not _valid_text(value):
        raise InvalidRequest()
    return value


def _valid_text(value: object) -> bool:
    """A text of 1 to 1000 characters that Postgres can store."""
    if not isinstance(value, str) or not 1 <= len(value) <= MAX_TEXT_CHARACTERS or chr(0) in value:
        return False
    try:
        value.encode("utf-8")  # a lone surrogate (JSON allows one) cannot be stored
    except UnicodeEncodeError:
        return False
    return True
```

6. Before `return app` in `create_app`:

```python
    if settings.auth_mcp_resource is not None:
        # Spec 0023: a second AuthCore whose audience is the MCP server. The agent's token is read in /mcp only, and never sent on.
        install_mcp(
            app,
            auth=mcp_auth or AuthCore(settings.auth_issuer, settings.auth_mcp_resource, settings.auth_jwks_url),
            resource=settings.auth_mcp_resource,
            issuer=settings.auth_issuer,
            origins=settings.mcp_allowed_origins,
            notes=McpNotes(
                list_notes=lambda org_id: _notes_of(engine, org_id),
                add_note=lambda org_id, sub, note_text: _insert_view(engine, org_id, sub, note_text),
                valid_text=_valid_text,
            ),
        )
```

`samples/notes-api/src/notes_api/mcp.py` (new):

```python
"""The notes service's MCP endpoint (Auth-Core spec 0023): two tools over the notes of the agent's company.

Written by hand, not with an MCP SDK (plan 0023, M14): the endpoint is small, and the tests pin every header. It serves the revision
2026-07-28, where every request is on its own and names its version and method in headers, and, for older clients such as the MCP
Inspector, the revisions 2025-11-25 and 2025-06-18 without a session: `initialize`, then `tools/list` and `tools/call`, and no
`Mcp-Session-Id`.

The agent's token is read here and nowhere else, and it is never sent on to another service ("no token passthrough").
"""

import base64
import binascii
import json
import logging
import uuid
from collections.abc import Callable
from dataclasses import dataclass
from urllib.parse import urlsplit, urlunsplit

from auth_core_fastapi import AuthCore, AuthError, Principal, bearer_challenge, protected_resource_metadata
from fastapi import FastAPI, Request
from fastapi.concurrency import run_in_threadpool
from fastapi.responses import JSONResponse, Response
from starlette.requests import ClientDisconnect
from starlette.types import ASGIApp, Receive, Scope, Send

log = logging.getLogger(__name__)

CURRENT = "2026-07-28"
LEGACY = "2025-11-25"
OLDER = (LEGACY, "2025-06-18")  # the revisions without a session that this endpoint still serves
SCOPES = ("notes:read", "notes:write")
MAX_BODY_BYTES = 16 * 1024
VERSION_KEY = "io.modelcontextprotocol/protocolVersion"
SERVER_INFO_KEY = "io.modelcontextprotocol/serverInfo"
SERVER_INFO = {"name": "notes", "version": "1.0.0"}
TTL_MS = 60_000
CACHE_SCOPE = "public"  # the tool list is the same for every caller (Step 1 checks the name against the schema)
ALLOWED_HEADERS = "Authorization, Content-Type, Accept, MCP-Protocol-Version, Mcp-Method, Mcp-Name"
PERMISSION_OF = {"list_notes": "notes:read", "create_note": "notes:write"}
TOOLS = [
    {
        "name": "list_notes",
        "title": "List notes",
        "description": "The notes of the company this agent is connected to, newest first.",
        "inputSchema": {"type": "object", "properties": {}, "additionalProperties": False},
    },
    {
        "name": "create_note",
        "title": "Create a note",
        "description": "Adds a note of 1 to 1000 characters to the company this agent is connected to.",
        "inputSchema": {
            "type": "object",
            "properties": {"text": {"type": "string", "minLength": 1, "maxLength": 1000}},
            "required": ["text"],
            "additionalProperties": False,
        },
    },
]


@dataclass(frozen=True)
class McpNotes:
    """What the tools do with the notes: given by the app, so that this module holds no query of its own."""

    list_notes: Callable[[uuid.UUID], list[dict]]
    add_note: Callable[[uuid.UUID, str, str], dict]
    valid_text: Callable[[object], bool]


def metadata_url(resource: str) -> str:
    """RFC 9728: the metadata's address puts /.well-known/oauth-protected-resource before the path of the resource."""
    parts = urlsplit(resource)
    return urlunsplit((parts.scheme, parts.netloc, "/.well-known/oauth-protected-resource" + parts.path, "", ""))


def install_mcp(
    app: FastAPI, *, auth: AuthCore, resource: str, issuer: str, origins: tuple[str, ...], notes: McpNotes
) -> None:
    mcp_path = urlsplit(resource).path
    metadata_path = urlsplit(metadata_url(resource)).path
    challenge_url = metadata_url(resource)
    document = protected_resource_metadata(resource, issuer, SCOPES)

    def refused() -> Response:
        return Response(
            status_code=401,
            headers={"WWW-Authenticate": bearer_challenge(challenge_url, "notes:read"), "Cache-Control": "no-store"},
        )

    def not_permitted(permission: str) -> Response:
        return JSONResponse(
            {"error": "insufficient_scope"},
            status_code=403,
            headers={
                "WWW-Authenticate": bearer_challenge(challenge_url, permission, error="insufficient_scope"),
                "Cache-Control": "no-store",
            },
        )

    @app.get(metadata_path)
    def resource_metadata():
        return JSONResponse(document, headers={"Cache-Control": "no-store"})

    @app.post(mcp_path)
    async def mcp(request: Request) -> Response:
        try:
            agent = await run_in_threadpool(auth.current_agent, request)
        except AuthError as error:
            if error.status_code == 401:
                return refused()
            raise  # 503 auth_unavailable: the app's handler answers it
        try:
            org_id = uuid.UUID(agent.org_id)
        except ValueError:
            return refused()
        message = await _message(request)
        if isinstance(message, Response):
            return message
        return await _dispatch(request, message, agent, org_id, notes, not_permitted)

    # Added last, so it is the outermost middleware: the Origin is checked before the token is read.
    app.add_middleware(_McpOrigins, mcp_path=mcp_path, metadata_path=metadata_path, origins=origins)


async def _message(request: Request) -> dict | Response:
    body = bytearray()
    try:
        async for chunk in request.stream():
            body += chunk
            if len(body) > MAX_BODY_BYTES:
                return _rpc_error(400, None, -32700, "The request is too large.", headers={"Connection": "close"})
    except ClientDisconnect:
        return _rpc_error(400, None, -32700, "The request ended early.")
    try:
        message = json.loads(bytes(body))
    except (ValueError, RecursionError):
        return _rpc_error(400, None, -32700, "Parse error.")
    if not isinstance(message, dict) or message.get("jsonrpc") != "2.0" or not isinstance(message.get("method"), str):
        return _rpc_error(400, _id_of(message), -32600, "Invalid request.")
    params = message.get("params", {})
    if not isinstance(params, dict):
        return _rpc_error(400, _id_of(message), -32600, "Invalid request.")
    return message


async def _dispatch(request, message, agent: Principal, org_id, notes: McpNotes, not_permitted) -> Response:
    method, params, request_id = message["method"], message.get("params", {}), _id_of(message)
    meta = params.get("_meta") if isinstance(params.get("_meta"), dict) else {}
    sent_version = request.headers.get("mcp-protocol-version")
    if method == "initialize" or VERSION_KEY not in meta:
        # The older revisions: the version header, when sent, must name one of them.
        if sent_version is not None and sent_version not in OLDER:
            return _version_error(request_id, sent_version)
        return await _older(method, params, request_id, agent, org_id, notes, not_permitted)
    version = meta[VERSION_KEY]
    if not isinstance(version, str) or sent_version != version:
        return _rpc_error(400, request_id, -32020, "MCP-Protocol-Version must equal the version of the request.")
    if version != CURRENT:
        return _version_error(request_id, version)
    if request.headers.get("mcp-method") != method:
        return _rpc_error(400, request_id, -32020, "Mcp-Method must equal the method of the request.")
    if method == "tools/call" and _decoded(request.headers.get("mcp-name")) != params.get("name"):
        return _rpc_error(400, request_id, -32020, "Mcp-Name must equal the name of the tool.")
    if "id" not in message:
        return Response(status_code=202)  # a notification: nothing to answer
    if method == "server/discover":
        return _result(request_id, {
            "resultType": "complete",
            "supportedVersions": [CURRENT, *OLDER],
            "capabilities": {"tools": {}},
            "_meta": {SERVER_INFO_KEY: SERVER_INFO},
            "ttlMs": TTL_MS,
            "cacheScope": CACHE_SCOPE,
        })
    if method == "tools/list":
        return _result(request_id, {"resultType": "complete", "tools": TOOLS, "ttlMs": TTL_MS, "cacheScope": CACHE_SCOPE})
    if method == "tools/call":
        return await _call(params, request_id, agent, org_id, notes, not_permitted, complete=True)
    return _rpc_error(404, request_id, -32601, "Method not found.")


async def _older(method, params, request_id, agent, org_id, notes, not_permitted) -> Response:
    if request_id is None and method.startswith("notifications/"):
        return Response(status_code=202)
    if method == "initialize":
        asked = params.get("protocolVersion")
        return _result(request_id, {
            "protocolVersion": asked if asked in OLDER else LEGACY,
            "capabilities": {"tools": {}},
            "serverInfo": SERVER_INFO,
        })
    if method == "ping":
        return _result(request_id, {})
    if method == "tools/list":
        return _result(request_id, {"tools": TOOLS})
    if method == "tools/call":
        return await _call(params, request_id, agent, org_id, notes, not_permitted, complete=False)
    return _rpc_error(200, request_id, -32601, "Method not found.")


async def _call(params, request_id, agent: Principal, org_id, notes: McpNotes, not_permitted, *, complete: bool) -> Response:
    name, arguments = params.get("name"), params.get("arguments", {})
    if name not in PERMISSION_OF or not isinstance(arguments, dict):
        return _rpc_error(200, request_id, -32602, "Unknown tool, or arguments that are not an object.")
    permission = PERMISSION_OF[name]
    if permission not in agent.permissions:
        return not_permitted(permission)
    if name == "list_notes":
        if arguments:
            return _tool_error(request_id, "list_notes takes no arguments.", complete)
        found = {"notes": await run_in_threadpool(notes.list_notes, org_id)}
    else:
        text = arguments.get("text")
        if set(arguments) != {"text"} or not notes.valid_text(text):
            return _tool_error(request_id, "Give a text of 1 to 1000 characters.", complete)
        found = {"note": await run_in_threadpool(notes.add_note, org_id, agent.sub, text)}
    result = {"content": [{"type": "text", "text": json.dumps(found)}], "structuredContent": found, "isError": False}
    return _result(request_id, {"resultType": "complete", **result} if complete else result)


def _tool_error(request_id, text: str, complete: bool) -> Response:
    result = {"content": [{"type": "text", "text": text}], "isError": True}
    return _result(request_id, {"resultType": "complete", **result} if complete else result)


def _decoded(value: str | None) -> str | None:
    """Mcp-Name as sent, or decoded from the `=?base64?...?=` form a name outside ASCII travels in; None when it cannot be."""
    if value is None or not (value.startswith("=?base64?") and value.endswith("?=")):
        return value
    try:
        return base64.b64decode(value[len("=?base64?"):-2], validate=True).decode("utf-8")
    except (binascii.Error, UnicodeDecodeError):
        return None


def _id_of(message: object):
    value = message.get("id") if isinstance(message, dict) else None
    return value if isinstance(value, (str, int)) and not isinstance(value, bool) else None


def _result(request_id, result: dict) -> JSONResponse:
    return JSONResponse({"jsonrpc": "2.0", "id": request_id, "result": result}, headers={"Cache-Control": "no-store"})


def _rpc_error(status: int, request_id, code: int, text: str, data: dict | None = None, headers: dict | None = None) -> JSONResponse:
    error = {"code": code, "message": text}
    if data is not None:
        error["data"] = data
    return JSONResponse(
        {"jsonrpc": "2.0", "id": request_id, "error": error}, status_code=status, headers={"Cache-Control": "no-store", **(headers or {})}
    )


def _version_error(request_id, requested: str) -> JSONResponse:
    return _rpc_error(
        400, request_id, -32022, "Unsupported protocol version.", data={"supported": [CURRENT, *OLDER], "requested": requested}
    )


class _McpOrigins:
    """The Origin rule of MCP (against DNS rebinding) and CORS, on the two MCP paths only.

    On /mcp, a request with an Origin that is not exactly one of the allowed ones is a 403 before anything else, the token included. A
    request without Origin is a program's, not a browser's, and passes. An allowed origin gets its own value back, the exposed
    WWW-Authenticate and `Vary: Origin`, and never `Access-Control-Allow-Credentials`: the token is a header, never a cookie. On the
    metadata path a foreign origin is not refused (the document is public) and gets no CORS header.
    """

    def __init__(self, app: ASGIApp, *, mcp_path: str, metadata_path: str, origins: tuple[str, ...]) -> None:
        self.app = app
        self.methods = {mcp_path: "POST, OPTIONS", metadata_path: "GET, OPTIONS"}
        self.mcp_path = mcp_path
        self.origins = frozenset(origins)

    async def __call__(self, scope: Scope, receive: Receive, send: Send) -> None:
        if scope["type"] != "http" or scope["path"] not in self.methods:
            await self.app(scope, receive, send)
            return
        sent = [value.decode("latin-1") for name, value in scope["headers"] if name == b"origin"]
        if not sent:
            await self.app(scope, receive, send)
            return
        origin = sent[0]
        if len(sent) != 1 or origin not in self.origins:
            if scope["path"] == self.mcp_path:
                log.debug("an MCP request from an origin that is not allowed")
                answer = JSONResponse({"error": "forbidden_origin"}, status_code=403, headers={"Cache-Control": "no-store"})
                await answer(scope, receive, send)
            else:
                await self.app(scope, receive, send)
            return
        if scope["method"] == "OPTIONS":
            preflight = Response(
                status_code=204,
                headers={
                    "Access-Control-Allow-Origin": origin,
                    "Access-Control-Allow-Methods": self.methods[scope["path"]],
                    "Access-Control-Allow-Headers": ALLOWED_HEADERS,
                    "Access-Control-Max-Age": "600",
                    "Vary": "Origin",
                    "Cache-Control": "no-store",
                },
            )
            await preflight(scope, receive, send)
            return
        cors = [
            (b"access-control-allow-origin", origin.encode("latin-1")),
            (b"access-control-expose-headers", b"WWW-Authenticate"),
            (b"vary", b"Origin"),
        ]

        async def with_cors(message):
            if message["type"] == "http.response.start":
                message = {**message, "headers": [*message.get("headers", []), *cors]}
            await send(message)

        await self.app(scope, receive, with_cors)
```

`samples/notes-api/Caddyfile`, inside `http://:8088 { ... }` before the final `handle { respond "not found" 404 }`:

```
	# Spec 0023: the MCP server and its metadata are the notes service's; the two metadata addresses of Auth-Core outside /auth are
	# Auth-Core's (docs/operations/mcp.md lists the same four routes for any proxy).
	handle /mcp {
		header {
			X-Content-Type-Options nosniff
			X-Frame-Options DENY
		}
		reverse_proxy notes-api:8000
	}
	handle /.well-known/oauth-protected-resource/mcp {
		reverse_proxy notes-api:8000
	}
	handle /.well-known/oauth-authorization-server/auth {
		reverse_proxy auth:8080
	}
	handle /.well-known/openid-configuration/auth {
		reverse_proxy auth:8080
	}
```

`samples/notes-api/compose.yml`: the `notes-api` service's environment gains, after `AUTH_API_KEYS_VERIFIER_SECRET`:

```yaml
      # Spec 0023: /mcp takes agent tokens for this resource; a browser may call it from these origins (the app and the MCP Inspector).
      AUTH_MCP_RESOURCE: http://localhost:8088/mcp
      MCP_ALLOWED_ORIGINS: http://localhost:8088,http://localhost:6274
```

and the `auth` service's environment gains, after `Auth__Proxy__KnownNetworks__0`:

```yaml
      # Spec 0023: the MCP server of this sample, and the consent screen of the web sample (same origin as the issuer).
      Auth__Mcp__Resources__0: http://localhost:8088/mcp
      Auth__App__FrontendUrls__AgentConsent: http://localhost:8088/connect-agent
```

`samples/notes-api/auth.yaml`: after `api_keys:`/`enabled: true`:

```yaml
mcp:
  enabled: true
```

and one header comment line after the `api_keys` lines: `# mcp            agents connected by a person (spec 0023): the notes service's /mcp takes their tokens; the consent screen is the web sample's /connect-agent.`

- [ ] **Step 9: Run both Python suites and the scans**

Run: `cd clients/python && python -m pytest -q`; `cd samples/notes-api && python -m pytest -q`
Expected: both pass; the notes suite grows by `test_mcp.py`'s cases (about 45 with the parametrized ones), the other notes tests unchanged.
Then: `docker compose -f deploy/docker-compose.yml -f samples/notes-api/compose.yml --env-file .env config --quiet` (exit 0), the Unicode
scan of every changed file, and the line-ending check (`.py`, `Caddyfile`, `.yml`, `.yaml` LF; `.md` CRLF).

**Teeth:**
- `test_allow_agents_in_the_query_string_does_not_let_an_agent_in` goes red when `current_caller` gains a parameter
  `allow_agents: bool = False` that lets an agent through.
- `test_a_token_for_resource_a_is_refused_by_resource_b` goes red when `verify_token` passes `options={"verify_aud": False, ...}`.
- `test_current_user_refuses_an_agent` and `test_the_notes_api_refuses_an_agents_token` go red when `_person` stops checking `is_agent`.
- `test_a_foreign_origin_is_refused_before_the_token` goes red (401 instead of 403) when the `app.add_middleware(_McpOrigins, ...)` line
  is removed.
- `test_a_missing_permission_is_403_insufficient_scope` goes red when `_call` skips the `permission not in agent.permissions` check.
- `test_a_header_that_does_not_match_the_body_is_32020` goes red when the `Mcp-Name` comparison is removed.
- `test_a_persons_token_for_the_mcp_audience_is_refused_with_the_challenge` goes red when `current_agent` stops refusing a token without
  `client_id` (the audience alone does not refuse it).
- `check-skills.py` rule 13 goes red when `references/fastapi.md` keeps `python-v0.2.0` after the guide's install line moves to 0.3.0.

- [ ] **Step 10: Hand back** (the orchestrator commits `feat(mcp): agent callers in the Python package 0.3.0, and the notes backend's /mcp`)

---

### Task 20: The notes frontend: consent and agents screens, Playwright

Criterion 31 (the Playwright half). The sample frontend gets the consent screen `/connect-agent` (the development value of
`Auth:App:FrontendUrls:AgentConsent`) and the guarded screen `/agents` ("Connected agents"), as the spec's section "The consent screen and
agents screen of the sample frontend" says. Two rulings apply: the provider confirmation comes back to the consent screen (M16), and a
provider sign-in keeps the page asked for (M17). "Disconnect" uses an inline confirmation, as "Revoke" on the keys screen (M13).

**Files:**
- Create: `samples/notes-web/src/app/pages/connect-agent.ts`, `samples/notes-web/src/app/pages/agents.ts`,
  `samples/notes-web/e2e/16-agents.spec.ts`
- Modify: `samples/notes-web/src/app/app.routes.ts`, `src/app/texts.ts` (sections `connectAgent`, `agents`; `notes.agents`),
  `src/app/auth/auth.interceptor.ts` (token paths), `src/app/pages/provider-buttons.ts` (`confirm_agent`, the return URL),
  `src/app/pages/provider-return.ts` (`confirmAgent`, the return URL after a sign-in), `src/app/pages/login.ts` (one binding),
  `src/app/pages/notes.ts` (the link), `src/testing/helpers.ts` (`answerAgents`), `samples/notes-web/Caddyfile`, `samples/notes-web/proxy.conf.json`
- Test: `src/app/pages/connect-agent.spec.ts`, `src/app/pages/agents.spec.ts` (new); `src/app/pages/provider-buttons.spec.ts`,
  `provider-return.spec.ts`, `notes.spec.ts`, `login.spec.ts`, `src/app/auth/auth.interceptor.spec.ts`, `src/app/app.routes.spec.ts` (cases added);
  `src/app/pages/notes.orgs.spec.ts` (its two `afterEach` lines, 67 and 225, quoted in Step 1)

**Interfaces:**
- Consumes: the approval API of Task 13 (`GET /auth/oauth/requests/{handle}`, `POST .../approve` with `{"org_id", "permissions"}`,
  `POST .../deny`; `200 {"redirect_to"}`; errors `404 not_found`, `403 request_not_yours`, `403 confirmation_required`, `403 no_membership`,
  `400 invalid_permissions`, `403 permission_not_held` (M11)); the view of spec line 552 (`client` {`id`, `name`, `method`, `verified_host`,
  `redirect_host`, `local`}, `resource`, `requested_permissions`, `companies` [{`org_id`, `name`, `kind`, `current`, `holds`}], `expires_at`);
  the lists of Task 17 (`GET`/`DELETE /auth/account/agents[/{id}]`, `GET`/`DELETE /auth/org/agents[/{id}]`, items as `AgentGrantView`);
  the consent error codes of Task 11; Task 19's `/mcp` and the compose values (`Auth:App:FrontendUrls:AgentConsent` =
  `http://localhost:8088/connect-agent`).
- Produces: `ConnectAgentPage`, `AgentsPage`; `AUTH_ISSUER` (InjectionToken, default `http://localhost:8088/auth`);
  `rememberAgentRequest(handle)`, `takeAgentRequest()`; `rememberReturnUrl(url)`, `takeReturnUrl()`; `ReauthTarget` gains `'confirm_agent'`;
  `ProviderButtons.returnUrl` input; `answerAgents(ctrl, status)` (test helper). Task 21's documents describe these screens.

- [ ] **Step 1: Write the failing unit tests**

`src/testing/helpers.ts`, beside `answerOrgs`:

```ts
/**
 * Spec 0023: the notes screen asks GET /auth/account/agents to decide whether it shows the link to the agents screen. A spec about
 * something else answers that call (404 is the answer while the feature is off) before it checks that nothing else is open.
 */
export function answerAgents(ctrl: HttpTestingController, status = 404): void {
  for (const request of ctrl.match('/auth/account/agents')) {
    if (status === 200) {
      request.flush({ agents: [] });
    } else {
      request.flush({ error: 'not_found' }, { status, statusText: String(status) });
    }
  }
}
```

`src/app/pages/notes.orgs.spec.ts`, named change. Lines 67 and 225 read, today:

```ts
  afterEach(() => TestBed.inject(HttpTestingController).verify());
```

Each becomes:

```ts
  afterEach(() => {
    const ctrl = TestBed.inject(HttpTestingController);
    answerAgents(ctrl);
    ctrl.verify();
  });
```

and `answerAgents` joins the import from `'../../testing/helpers'` (line 8). Nothing else in the file changes. If the two lines are not
there (another branch changed the file), stop and report.

`src/app/pages/connect-agent.spec.ts` (new):

```ts
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { AuthService, Me } from '../auth/auth.service';
import { authInterceptor } from '../auth/auth.interceptor';
import { adminMe, clickOn, has, pageText, settle, signedInAs, withWindow } from '../../testing/helpers';
import { texts } from '../texts';
import { ASSIGN_LOCATION, takeReauth } from './provider-buttons';
import { AUTH_ISSUER, ConnectAgentPage, takeAgentRequest } from './connect-agent';

const HANDLE = 'a'.repeat(43);
const ISSUER = 'http://localhost:8088/auth';
const REDIRECT = `${ISSUER}/oauth/authorize?client_id=c1&approval=t1`;
const status = (code: number) => ({ status: code, statusText: String(code) });
const open5: Me = withWindow(adminMe, new Date(Date.now() + 5 * 60 * 1000));
const PERSONAL = '44444444-4444-4444-4444-444444444444';

const view = (over: Record<string, unknown> = {}) => ({
  client: { id: 'c1', name: 'Test agent', method: 'dynamic', verified_host: null, redirect_host: '127.0.0.1', local: true },
  resource: 'http://localhost:8088/mcp',
  requested_permissions: ['notes:read', 'notes:write'],
  companies: [
    { org_id: PERSONAL, name: 'Personal', kind: 'personal', current: false, holds: ['notes:read'] },
    { org_id: adminMe.org_id, name: 'Acme', kind: 'organization', current: true, holds: ['notes:read', 'notes:write'] },
  ],
  expires_at: '2026-12-06T10:10:00Z',
  ...over,
});

async function open(query: Record<string, string>, me: Me | null = open5, answer: object | null = view()) {
  const assign = vi.fn();
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      provideHttpClient(withInterceptors([authInterceptor])),
      provideHttpClientTesting(),
      { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap(query) } } },
      { provide: ASSIGN_LOCATION, useValue: assign },
      { provide: AUTH_ISSUER, useValue: ISSUER },
    ],
  });
  const ctrl = TestBed.inject(HttpTestingController);
  if (me !== null) {
    await signedInAs(TestBed.inject(AuthService), ctrl, me);
  }
  const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
  const fixture = TestBed.createComponent(ConnectAgentPage);
  fixture.detectChanges();
  if (answer !== null && me !== null && 'request' in query) {
    ctrl.expectOne(`/auth/oauth/requests/${HANDLE}`).flush(answer);
  }
  await settle(fixture);
  fixture.detectChanges();
  return { fixture, ctrl, assign, navigate, root: fixture.nativeElement as HTMLElement };
}

type Opened = Awaited<ReturnType<typeof open>>;

function checked(opened: Opened): string[] {
  return Array.from(opened.root.querySelectorAll<HTMLInputElement>('[data-testid="agent-permission"]'))
    .filter((box) => box.checked)
    .map((box) => box.value);
}

async function approveAnswer(opened: Opened, body: object, code = 200): Promise<{ body: unknown }> {
  const request = opened.ctrl.expectOne((r) => r.url === `/auth/oauth/requests/${HANDLE}/approve` && r.method === 'POST');
  const sent = { body: request.request.body };
  request.flush(body, status(code));
  await settle(opened.fixture);
  opened.fixture.detectChanges();
  return sent;
}

describe('ConnectAgentPage (spec 0023)', () => {
  afterEach(() => {
    sessionStorage.clear();
    TestBed.resetTestingModule();
  });

  it('shows the fixed text of an error code and calls nothing, without a person', async () => {
    const opened = await open({ error: 'invalid_redirect_uri' }, null);

    expect(pageText(opened.fixture)).toContain(texts.connectAgent.errors['invalid_redirect_uri']);
    opened.ctrl.verify();
  });

  it.each(['constructor', '__proto__', 'nonsense'])('shows the general text for the unknown code %s', async (code) => {
    const opened = await open({ error: code }, null);

    expect(pageText(opened.fixture)).toContain(texts.connectAgent.errors['unknown']);
  });

  it('sends a person who is not signed in to the sign-in page with the whole address', async () => {
    const opened = await open({ request: HANDLE }, null, null);

    expect(opened.navigate).toHaveBeenCalledWith(['/login'], { queryParams: { returnUrl: `/connect-agent?request=${HANDLE}` } });
    opened.ctrl.verify();
  });

  it('shows the client, the unverified mark, the redirect host, the local warning and the server', async () => {
    const opened = await open({ request: HANDLE });
    const text = pageText(opened.fixture);

    expect(text).toContain('Test agent');
    expect(text).toContain(texts.connectAgent.unverified);
    expect(text).toContain(texts.connectAgent.answersTo('127.0.0.1'));
    expect(text).toContain(texts.connectAgent.local);
    expect(text).toContain(texts.connectAgent.server('http://localhost:8088/mcp'));
  });

  it('shows a verified host instead of the unverified mark', async () => {
    const client = { id: 'https://agent.example/c.json', name: 'Doc agent', method: 'metadata_document', verified_host: 'agent.example', redirect_host: 'agent.example', local: false };
    const opened = await open({ request: HANDLE }, open5, view({ client }));

    expect(pageText(opened.fixture)).toContain(texts.connectAgent.verifiedAt('agent.example'));
    expect(pageText(opened.fixture)).not.toContain(texts.connectAgent.unverified);
    expect(pageText(opened.fixture)).not.toContain(texts.connectAgent.local);
  });

  it('puts the current company first and checks the held permissions, disabling the others', async () => {
    const opened = await open({ request: HANDLE });
    const companies = Array.from(opened.root.querySelectorAll<HTMLInputElement>('[data-testid="agent-company"]'));

    expect(companies.map((radio) => radio.value)).toEqual([adminMe.org_id, PERSONAL]);
    expect(companies[0].checked).toBe(true);
    expect(checked(opened)).toEqual(['notes:read', 'notes:write']);
    clickOn(opened.fixture, `[data-testid="agent-company"][value="${PERSONAL}"]`);
    opened.fixture.detectChanges();
    const write = opened.root.querySelector<HTMLInputElement>('[data-testid="agent-permission"][value="notes:write"]')!;
    expect(write.disabled).toBe(true);
    expect(checked(opened)).toEqual(['notes:read']);
    expect(pageText(opened.fixture)).toContain(texts.connectAgent.notHeld);
  });

  it('approves the chosen company and permissions and loads redirect_to', async () => {
    const opened = await open({ request: HANDLE });
    clickOn(opened.fixture, '[data-testid="agent-permission"][value="notes:write"]');
    opened.fixture.detectChanges();

    clickOn(opened.fixture, '[data-testid="agent-approve"]');
    const sent = await approveAnswer(opened, { redirect_to: REDIRECT });

    expect(sent.body).toEqual({ org_id: adminMe.org_id, permissions: ['notes:read'] });
    expect(opened.assign).toHaveBeenCalledWith(REDIRECT);
  });

  it.each([
    'https://evil.example/auth/oauth/authorize?x=1',
    'http://localhost:8088/auth/oauth/authorizex?x=1',
    'http://localhost:8088/auth/oauth/authorize',
    '//evil.example/auth/oauth/authorize?x=1',
  ])('never loads a redirect_to outside the issuer: %s', async (target) => {
    const opened = await open({ request: HANDLE });

    clickOn(opened.fixture, '[data-testid="agent-approve"]');
    await approveAnswer(opened, { redirect_to: target });

    expect(opened.assign).not.toHaveBeenCalled();
    expect(pageText(opened.fixture)).toContain(texts.common.somethingWrong);
  });

  it('opens the dialog on confirmation_required, keeps the handle, and approves again after the password', async () => {
    const opened = await open({ request: HANDLE }, adminMe);

    clickOn(opened.fixture, '[data-testid="agent-approve"]');
    await approveAnswer(opened, { error: 'confirmation_required' }, 403);
    opened.ctrl.match('/auth/options').forEach((r) => r.flush({ providers: [], orgCreation: false }));
    await settle(opened.fixture);

    expect(has(opened.fixture, '[data-testid="confirm-dialog"]')).toBe(true);
    expect(sessionStorage.getItem('notes-web.agent-request')).toMatch(new RegExp(`^${HANDLE}:\\d+$`));
    const page = opened.fixture.componentInstance as unknown as { confirmed(): Promise<void> };
    const again = page.confirmed();
    await settle(opened.fixture);
    await approveAnswer(opened, { redirect_to: REDIRECT });
    await again;
    expect(opened.assign).toHaveBeenCalledWith(REDIRECT);
    expect(takeAgentRequest()).toBeNull();
  });

  it('sends nothing when no permission is chosen', async () => {
    const opened = await open({ request: HANDLE });
    for (const box of Array.from(opened.root.querySelectorAll<HTMLInputElement>('[data-testid="agent-permission"]:checked'))) {
      box.click();
    }
    opened.fixture.detectChanges();

    clickOn(opened.fixture, '[data-testid="agent-approve"]');
    await settle(opened.fixture);

    expect(pageText(opened.fixture)).toContain(texts.connectAgent.chooseOne);
    opened.ctrl.expectNone(`/auth/oauth/requests/${HANDLE}/approve`);
  });

  it.each([
    [403, 'no_membership', texts.connectAgent.noMembership],
    [403, 'permission_not_held', texts.connectAgent.permissionNotHeld],
    [400, 'invalid_permissions', texts.connectAgent.chooseOne],
  ])('answers %i %s with its sentence and reads the request again', async (code, error, sentence) => {
    const opened = await open({ request: HANDLE });

    clickOn(opened.fixture, '[data-testid="agent-approve"]');
    await approveAnswer(opened, { error }, code);
    opened.ctrl.match(`/auth/oauth/requests/${HANDLE}`).forEach((r) => r.flush(view()));
    await settle(opened.fixture);
    opened.fixture.detectChanges();

    expect(pageText(opened.fixture)).toContain(sentence);
    expect(opened.assign).not.toHaveBeenCalled();
  });

  it.each([
    [404, 'not_found'],
    [403, 'request_not_yours'],
  ])('shows the expired text for %i %s on the first read', async (code, error) => {
    const opened = await open({ request: HANDLE }, open5, null);
    opened.ctrl.expectOne(`/auth/oauth/requests/${HANDLE}`).flush({ error }, status(code));
    await settle(opened.fixture);
    opened.fixture.detectChanges();

    expect(pageText(opened.fixture)).toContain(texts.connectAgent.expired);
    expect(has(opened.fixture, '[data-testid="agent-approve"]')).toBe(false);
  });

  it('shows the expired text for a handle of the wrong shape and calls nothing', async () => {
    const opened = await open({ request: 'short' }, open5, null);

    expect(pageText(opened.fixture)).toContain(texts.connectAgent.expired);
    opened.ctrl.verify();
  });

  it('denies without a window and loads redirect_to', async () => {
    const opened = await open({ request: HANDLE }, adminMe);

    clickOn(opened.fixture, '[data-testid="agent-deny"]');
    const request = opened.ctrl.expectOne((r) => r.url === `/auth/oauth/requests/${HANDLE}/deny` && r.method === 'POST');
    request.flush({ redirect_to: REDIRECT });
    await settle(opened.fixture);

    expect(opened.assign).toHaveBeenCalledWith(REDIRECT);
  });

  it('arms the provider confirmation for this screen', async () => {
    const opened = await open({ request: HANDLE }, { ...adminMe, has_password: false, linked_providers: ['google'] });

    clickOn(opened.fixture, '[data-testid="agent-approve"]');
    await approveAnswer(opened, { error: 'confirmation_required' }, 403);
    opened.ctrl.match('/auth/options').forEach((r) => r.flush({ providers: ['google'], orgCreation: false }));
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    clickOn(opened.fixture, '[data-testid="provider-google"]');

    expect(takeReauth()).toBe('confirm_agent');
  });
});
```

`src/app/pages/agents.spec.ts` (new):

```ts
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService, Me } from '../auth/auth.service';
import { adminMe, clickOn, has, pageText, privateMe, settle, signedInAs } from '../../testing/helpers';
import { texts } from '../texts';
import { AgentsPage } from './agents';

const manager: Me = { ...adminMe, permissions: [...adminMe.permissions, 'members:manage'] };
const status = (code: number) => ({ status: code, statusText: String(code) });

const agent = (over: Record<string, unknown> = {}) => ({
  id: 'g1',
  client: { id: 'c1', name: 'Test agent', method: 'dynamic', verified_host: null },
  org_id: adminMe.org_id,
  org_name: 'Acme',
  resource: 'http://localhost:8088/mcp',
  permissions: ['notes:read'],
  created_at: '2026-12-06T10:00:00Z',
  last_used_at: null,
  expires_at: '2027-03-06T10:00:00Z',
  ...over,
});

async function open(me: Me = manager, mine: object[] = [agent()], company: object[] | null = []) {
  TestBed.configureTestingModule({
    providers: [provideRouter([{ path: 'agents', component: AgentsPage }]), provideHttpClient(), provideHttpClientTesting()],
  });
  const ctrl = TestBed.inject(HttpTestingController);
  await signedInAs(TestBed.inject(AuthService), ctrl, me);
  const fixture = TestBed.createComponent(AgentsPage);
  fixture.detectChanges();
  ctrl.expectOne('/auth/account/agents').flush({ agents: mine });
  if (company !== null) {
    ctrl.expectOne('/auth/org/agents').flush({ agents: company });
  }
  await settle(fixture);
  fixture.detectChanges();
  return { fixture, ctrl, root: fixture.nativeElement as HTMLElement };
}

describe('AgentsPage (spec 0023)', () => {
  afterEach(() => TestBed.resetTestingModule());

  it('lists the person\'s agents with the client, the company and the permissions', async () => {
    const opened = await open();
    const text = pageText(opened.fixture);

    expect(text).toContain('Test agent');
    expect(text).toContain(texts.agents.unverified);
    expect(text).toContain('Acme');
    expect(text).toContain('notes:read');
  });

  it('shows the company list with each member\'s address to a member who manages members', async () => {
    const opened = await open(manager, [], [agent({ id: 'g2', member: { user_id: 'u2', email: 'ola@example.test' } })]);

    expect(pageText(opened.fixture)).toContain(texts.agents.company);
    expect(pageText(opened.fixture)).toContain(texts.agents.member('ola@example.test'));
  });

  it('asks for no company list without members:manage, nor in a personal space', async () => {
    await open(adminMe, [], null);
    TestBed.resetTestingModule();
    const personal = await open({ ...privateMe, permissions: [...privateMe.permissions, 'members:manage'] }, [], null);

    personal.ctrl.verify();
  });

  it('disconnects after the inline confirmation and reads the list again', async () => {
    const opened = await open(adminMe, [agent()], null);

    clickOn(opened.fixture, '[data-testid="disconnect"]');
    opened.fixture.detectChanges();
    expect(pageText(opened.fixture)).toContain(texts.agents.disconnectConfirm);
    opened.ctrl.expectNone((r) => r.method === 'DELETE');
    clickOn(opened.fixture, '[data-testid="disconnect-confirm"]');
    opened.ctrl.expectOne((r) => r.url === '/auth/account/agents/g1' && r.method === 'DELETE').flush(null, status(204));
    await settle(opened.fixture);
    opened.ctrl.expectOne('/auth/account/agents').flush({ agents: [] });
    await settle(opened.fixture);
    opened.fixture.detectChanges();

    expect(pageText(opened.fixture)).toContain(texts.agents.none);
  });

  it('cancels the confirmation without a call', async () => {
    const opened = await open(adminMe, [agent()], null);

    clickOn(opened.fixture, '[data-testid="disconnect"]');
    opened.fixture.detectChanges();
    clickOn(opened.fixture, '[data-testid="disconnect-cancel"]');
    opened.fixture.detectChanges();

    expect(has(opened.fixture, '[data-testid="disconnect-confirmation"]')).toBe(false);
    opened.ctrl.verify();
  });

  it('reads the list again when the agent was already gone (404)', async () => {
    const opened = await open(manager, [], [agent({ id: 'g2', member: { user_id: 'u2', email: 'ola@example.test' } })]);

    clickOn(opened.fixture, '[data-testid="disconnect"]');
    opened.fixture.detectChanges();
    clickOn(opened.fixture, '[data-testid="disconnect-confirm"]');
    opened.ctrl.expectOne((r) => r.url === '/auth/org/agents/g2' && r.method === 'DELETE').flush({ error: 'not_found' }, status(404));
    await settle(opened.fixture);
    opened.ctrl.expectOne('/auth/account/agents').flush({ agents: [] });
    opened.ctrl.expectOne('/auth/org/agents').flush({ agents: [] });
    await settle(opened.fixture);
    opened.fixture.detectChanges();

    expect(pageText(opened.fixture)).not.toContain('ola@example.test');
  });
});
```

Cases added to existing specs (each named):

- `provider-buttons.spec.ts`:
  - `'takes back the confirm_agent flag as itself, not as confirm'`: `armReauth('confirm_agent')`, then `takeReauth()` is `'confirm_agent'`.
  - `'keeps the return URL for a provider sign-in, 10 minutes, and only a path of this app'`: with `returnUrl` set to
    `/connect-agent?request=<43 a>`, a click on the button stores it, and `takeReturnUrl()` gives it back once. A second call gives `null`.
    A stored `//evil.example` gives the default. A value older than 10 minutes (`vi.setSystemTime`) gives `null`.
- `provider-return.spec.ts`:
  - `'confirm_agent: confirms with the ticket, then goes back to the consent screen of the kept request'`: armed `confirm_agent`,
    `#ticket=t&purpose=reauth`, and `rememberAgentRequest(HANDLE)`. `confirmWithTicket` is answered 200, and `navigateByUrl` is called with
    `/connect-agent?request=<HANDLE>`.
  - `'confirm_agent without a kept request goes to the notes'`.
  - `'an error of a confirm_agent round trip goes back to the consent screen with its sentence'`.
  - `'a sign-in through a provider goes to the kept return URL'`: `rememberReturnUrl('/connect-agent?request=<HANDLE>')`, then
    `purpose=sign_in`. The exchange answers `next: null`, and `navigateByUrl` is called with that URL.
  - `'a sign-in without a kept return URL goes to the notes, as before'`.
- `login.spec.ts`: `'passes returnUrl to the provider buttons'`. The buttons component's `returnUrl()` equals the query's value.
- `notes.spec.ts`:
  - `'shows the agents link when GET /auth/account/agents answers 200'`;
  - `'hides it on 404'`;
  - `'hides it on 401 without a second call'`.
  - `open` gains `answerAgents(ctrl)` after the notes answer (the default: no link). The existing assertions do not change.
- `auth.interceptor.spec.ts`: `'sends the token to /auth/account/agents, its items and /auth/oauth/requests/'`, and
  `'does not send it to /auth/oauth/authorize or /auth/oauth/token'`.
- `app.routes.spec.ts`:
  - `'connect-agent has no guard'`;
  - `'agents is guarded'`.

- [ ] **Step 2: Run them and see them fail**

Run: `cd samples/notes-web && npm test`
Expected: the new spec files fail to compile (no `connect-agent`, no `agents`). Comment them out for this run only. Then the added cases
fail: no `confirm_agent` target, no return URL, no link, and the interceptor does not send the token there.

- [ ] **Step 3: Write the code**

`src/app/pages/provider-buttons.ts`:

```ts
const RETURN_URL_KEY = 'notes-web.return-url';
const RETURN_URL = /^(\d{1,15}):(\/.*)$/s;

export type ReauthTarget = 'delete_account' | 'delete_company' | 'confirm' | 'confirm_keys' | 'confirm_agent' | 'connect';

// The pattern is anchored at both ends, so a failed `confirm` backtracks to the next name: the order of the names does not matter.
const FLAG = /^(delete_account|delete_company|confirm_keys|confirm_agent|confirm|connect):(\d{1,15})$/;

/**
 * Spec 0023 (plan 0023, M17): the page a provider sign-in comes back to. The provider's round trip drops the query of /login, so the
 * button keeps it here: `<the time it was set, in milliseconds>:<the path>`, a path of this app only, for 10 minutes, once.
 */
export function rememberReturnUrl(url: string): void {
  const path = safeReturnUrl(url);
  if (path === DEFAULT_RETURN_URL) {
    return;
  }
  try {
    sessionStorage.setItem(RETURN_URL_KEY, `${Date.now()}:${path}`);
  } catch {
    // the sign-in then ends at the notes, as before
  }
}

/** Reads and clears the kept page: a safe path of this app, or null (none, of another shape, or older than 10 minutes). */
export function takeReturnUrl(): string | null {
  try {
    const value = sessionStorage.getItem(RETURN_URL_KEY);
    sessionStorage.removeItem(RETURN_URL_KEY);
    const match = value === null ? null : RETURN_URL.exec(value);
    if (match === null) {
      return null;
    }
    const age = Date.now() - Number(match[1]);
    const path = safeReturnUrl(match[2]);
    return age >= 0 && age <= REAUTH_LIFETIME_MS && path !== DEFAULT_RETURN_URL ? path : null;
  } catch {
    return null;
  }
}
```

(import `DEFAULT_RETURN_URL, safeReturnUrl` from `../auth/auth.guard`). `ProviderButtons` gains
`readonly returnUrl = input<string | null>(null);` and `chose()` gains, before the reauth branch:
`const back = this.returnUrl(); if (back !== null && !this.reauth()) { rememberReturnUrl(back); }`.

`src/app/pages/login.ts` line 38: `<app-provider-buttons [providers]="providers()" [returnUrl]="returnUrl" />`, with
`protected readonly returnUrl = this.route.snapshot.queryParamMap.get('returnUrl');`.

`src/app/pages/provider-return.ts`:

- `action` becomes `'exchange' | 'confirm' | 'confirm_keys' | 'confirm_agent' | 'connect'`.
- In the error branch, the condition reads `(armed === 'confirm' || armed === 'confirm_keys' || armed === 'confirm_agent') &&
  purpose === 'reauth'`. The target is `armed === 'confirm_agent' ? this.agentScreen() : armed === 'confirm_keys' ? '/keys' : '/settings'`.
- In the `reauth` branch: `} else if (armed === 'confirm_agent') { await this.confirmAgent(); }`.
- `retry()` gains `if (this.action === 'confirm_agent') { await this.confirmAgent(); return; }` at the top.
- `exchange()`: `await this.go(DEFAULT_RETURN_URL)` becomes `await this.go(takeReturnUrl() ?? DEFAULT_RETURN_URL)`.

```ts
  /**
   * Spec 0023 (plan 0023, M16): the confirmation of the consent screen. Then that screen again, for the request this tab kept, where the
   * person clicks "Approve" again: no ticket and no choice is handed on.
   */
  private async confirmAgent(): Promise<void> {
    if (this.asking) {
      return;
    }
    this.asking = true;
    this.limited.set(false);
    try {
      const result = await this.auth.confirmWithTicket(this.ticket);
      if (!result.ok && result.failure.kind === 'too_many_requests') {
        this.action = 'confirm_agent';
        this.limited.set(true);
      } else if (result.ok) {
        await this.go(this.agentScreen());
      } else if (result.failure.kind !== 'session_required') {
        await this.go(this.agentScreen(), { notice: await this.sentenceOf(result.failure) });
      }
    } finally {
      this.asking = false;
    }
  }

  /** The consent screen of the kept request, or the notes when none is kept (or it is older than 10 minutes). */
  private agentScreen(): string {
    const handle = takeAgentRequest();
    return handle === null ? DEFAULT_RETURN_URL : `/connect-agent?request=${handle}`;
  }
```

`src/app/pages/connect-agent.ts` (new):

```ts
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, InjectionToken, OnInit, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { Observable, firstValueFrom } from 'rxjs';
import { AccountApi, ProviderName } from '../account-api';
import { AuthService, errorCode, isRecord } from '../auth/auth.service';
import { texts } from '../texts';
import { ConfirmDialog } from './confirm-dialog';
import { ASSIGN_LOCATION } from './provider-buttons';

/** Auth-Core's issuer: `redirect_to` is loaded only when it starts with `<issuer>/oauth/authorize?` (spec 0023). */
export const AUTH_ISSUER = new InjectionToken<string>('AUTH_ISSUER', { providedIn: 'root', factory: () => 'http://localhost:8088/auth' });

const HANDLE = /^[A-Za-z0-9_-]{43}$/;
const AGENT_REQUEST_KEY = 'notes-web.agent-request';
const AGENT_REQUEST = /^([A-Za-z0-9_-]{43}):(\d{1,15})$/;
const AGENT_REQUEST_LIFETIME_MS = 10 * 60 * 1000;

/** Plan 0023, M16: the request a provider confirmation comes back to. The handle and the time only, for 10 minutes, once. */
export function rememberAgentRequest(handle: string): void {
  try {
    sessionStorage.setItem(AGENT_REQUEST_KEY, `${handle}:${Date.now()}`);
  } catch {
    // the confirmation then ends at the notes; the agent starts again
  }
}

export function takeAgentRequest(): string | null {
  try {
    const value = sessionStorage.getItem(AGENT_REQUEST_KEY);
    sessionStorage.removeItem(AGENT_REQUEST_KEY);
    const match = value === null ? null : AGENT_REQUEST.exec(value);
    if (match === null) {
      return null;
    }
    const age = Date.now() - Number(match[2]);
    return age >= 0 && age <= AGENT_REQUEST_LIFETIME_MS ? match[1] : null;
  } catch {
    return null;
  }
}

interface ConsentCompany {
  org_id: string;
  name: string;
  kind: 'organization' | 'personal';
  current: boolean;
  holds: string[];
}

interface ConsentView {
  client: { id: string; name: string; method: string; verified_host: string | null; redirect_host: string; local: boolean };
  resource: string;
  requested_permissions: string[];
  companies: ConsentCompany[];
}

const strings = (value: unknown): value is string[] => Array.isArray(value) && value.every((item) => typeof item === 'string');

function viewOf(body: unknown): ConsentView | null {
  if (!isRecord(body) || !isRecord(body['client']) || typeof body['resource'] !== 'string' || !strings(body['requested_permissions'])) {
    return null;
  }
  const client = body['client'];
  if (
    typeof client['id'] !== 'string' || typeof client['name'] !== 'string' || typeof client['method'] !== 'string' ||
    !(client['verified_host'] === null || typeof client['verified_host'] === 'string') ||
    typeof client['redirect_host'] !== 'string' || typeof client['local'] !== 'boolean' || !Array.isArray(body['companies'])
  ) {
    return null;
  }
  const companies = body['companies'].filter(
    (c): c is ConsentCompany =>
      isRecord(c) && typeof c['org_id'] === 'string' && typeof c['name'] === 'string' &&
      (c['kind'] === 'organization' || c['kind'] === 'personal') && typeof c['current'] === 'boolean' && strings(c['holds']),
  );
  // The current company first; the server's order for the rest.
  const ordered = [...companies.filter((c) => c.current), ...companies.filter((c) => !c.current)];
  return {
    client: {
      id: client['id'], name: client['name'], method: client['method'], verified_host: client['verified_host'] as string | null,
      redirect_host: client['redirect_host'], local: client['local'],
    },
    resource: body['resource'],
    requested_permissions: body['requested_permissions'],
    companies: ordered,
  };
}

/**
 * Spec 0023: the consent screen of an agent. With `?error=` a fixed sentence and nothing else; with `?request=` the request, a company, its
 * permissions, "Approve" behind the confirmation window of spec 0012, and "Deny". The handle is never logged, stored only for a provider
 * confirmation (M16), and sent only to Auth-Core's approval API.
 */
@Component({
  selector: 'app-connect-agent',
  imports: [ConfirmDialog],
  template: `
    <main>
      <h1 tabindex="-1" data-testid="connect-agent-title">{{ t.title }}</h1>
      @if (notice(); as text) {
        <p class="status" role="status" data-testid="agent-notice">{{ text }}</p>
      }
      @if (fixedError(); as text) {
        <p class="error" role="alert" data-testid="agent-error-code">{{ text }}</p>
      } @else if (expired()) {
        <p class="error" role="alert" data-testid="agent-expired">{{ t.expired }}</p>
      } @else if (request(); as found) {
        <p data-testid="agent-client">{{ t.asks(found.client.name) }}</p>
        @if (found.client.verified_host; as host) {
          <p data-testid="agent-verified">{{ t.verifiedAt(host) }}</p>
        } @else {
          <p data-testid="agent-unverified"><strong>{{ t.unverified }}</strong> {{ t.answersTo(found.client.redirect_host) }}</p>
        }
        @if (found.client.local) {
          <p class="error" role="alert" data-testid="agent-local">{{ t.local }}</p>
        }
        <p data-testid="agent-resource">{{ t.server(found.resource) }}</p>
        <fieldset>
          <legend>{{ t.company }}</legend>
          @for (company of found.companies; track company.org_id) {
            <label>
              <input type="radio" name="agent-company" data-testid="agent-company" [value]="company.org_id"
                [checked]="company.org_id === companyId()" (change)="choose(company)" />
              {{ company.kind === 'personal' ? t.personal : company.name }}
            </label>
          }
        </fieldset>
        <fieldset>
          <legend>{{ t.permissions }}</legend>
          @for (permission of found.requested_permissions; track permission) {
            <label>
              <input type="checkbox" data-testid="agent-permission" [value]="permission" [disabled]="!held().includes(permission)"
                [checked]="chosen().includes(permission)" (change)="toggle(permission)" />
              {{ permission }}
              @if (!held().includes(permission)) {
                <span>{{ t.notHeld }}</span>
              }
            </label>
          }
        </fieldset>
        @if (error(); as text) {
          <p class="error" role="alert" data-testid="agent-error">{{ text }}</p>
        }
        <button type="button" data-testid="agent-approve" [disabled]="busy()" (click)="approve()">{{ t.approve }}</button>
        <button type="button" data-testid="agent-deny" [disabled]="busy()" (click)="deny()">{{ t.deny }}</button>
      } @else if (failed()) {
        <p class="error" role="alert">{{ common.somethingWrong }}</p>
      } @else {
        <p class="status" role="status">{{ t.loading }}</p>
      }
      @if (dialog()) {
        <app-confirm-dialog [providers]="providers()" target="confirm_agent" (confirmed)="confirmed()" (cancelled)="dialog.set(false)" (sendLink)="sendLink()" />
      }
    </main>
  `,
})
export class ConnectAgentPage implements OnInit {
  protected readonly t = texts.connectAgent;
  protected readonly common = texts.common;
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly account = inject(AccountApi);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly assign = inject(ASSIGN_LOCATION);
  private readonly issuer = inject(AUTH_ISSUER);
  private handle = '';

  protected readonly fixedError = signal<string | null>(null);
  protected readonly expired = signal(false);
  protected readonly failed = signal(false);
  protected readonly request = signal<ConsentView | null>(null);
  protected readonly companyId = signal<string | null>(null);
  protected readonly chosen = signal<string[]>([]);
  protected readonly held = computed(() => this.request()?.companies.find((c) => c.org_id === this.companyId())?.holds ?? []);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly dialog = signal(false);
  protected readonly providers = signal<ProviderName[]>([]);

  ngOnInit(): Promise<void> {
    const notice: unknown = this.router.currentNavigation()?.extras.state?.['notice'];
    this.notice.set(typeof notice === 'string' ? notice : null);
    const query = this.route.snapshot.queryParamMap;
    const code = query.get('error');
    if (code !== null) {
      // An own member only: the query is the visitor's text.
      this.fixedError.set(Object.hasOwn(this.t.errors, code) ? this.t.errors[code] : this.t.errors['unknown']);
      return Promise.resolve();
    }
    const handle = query.get('request') ?? '';
    if (!HANDLE.test(handle)) {
      this.expired.set(true);
      return Promise.resolve();
    }
    this.handle = handle;
    if (this.auth.token() === null) {
      // As authGuard does: the sign-in comes back to this whole address.
      void this.router.navigate(['/login'], { queryParams: { returnUrl: `/connect-agent?request=${handle}` } });
      return Promise.resolve();
    }
    return this.load();
  }

  protected choose(company: ConsentCompany): void {
    this.companyId.set(company.org_id);
    this.chosen.set(this.request()?.requested_permissions.filter((p) => company.holds.includes(p)) ?? []);
  }

  protected toggle(permission: string): void {
    this.chosen.update((list) => (list.includes(permission) ? list.filter((p) => p !== permission) : [...list, permission]));
  }

  protected async approve(): Promise<void> {
    if (this.busy()) {
      return;
    }
    this.error.set(null);
    if (this.chosen().length === 0) {
      this.error.set(this.t.chooseOne);
      return;
    }
    this.busy.set(true);
    try {
      const body = { org_id: this.companyId(), permissions: this.chosen() };
      await this.follow(this.http.post<unknown>(`/auth/oauth/requests/${this.handle}/approve`, body));
    } finally {
      this.busy.set(false);
    }
  }

  protected async deny(): Promise<void> {
    if (this.busy()) {
      return;
    }
    this.busy.set(true);
    try {
      await this.follow(this.http.post<unknown>(`/auth/oauth/requests/${this.handle}/deny`, null));
    } finally {
      this.busy.set(false);
    }
  }

  /** The dialog's password confirmation worked: approve is sent again at once, with the same choice. */
  protected async confirmed(): Promise<void> {
    this.dialog.set(false);
    takeAgentRequest(); // the password path does not leave the page: the kept handle is not needed
    await this.approve();
  }

  protected async sendLink(): Promise<void> {
    const person = this.auth.me();
    if (person !== null) {
      await this.account.forgotPassword(person.email);
    }
  }

  private async follow(call: Observable<unknown>): Promise<void> {
    try {
      const answer: unknown = await firstValueFrom(call);
      const target = isRecord(answer) ? answer['redirect_to'] : undefined;
      if (typeof target !== 'string' || !target.startsWith(`${this.issuer}/oauth/authorize?`)) {
        this.error.set(this.common.somethingWrong);
        return;
      }
      this.assign(target);
    } catch (error) {
      await this.refused(error instanceof HttpErrorResponse ? errorCode(error) : undefined);
    }
  }

  private async refused(code: string | undefined): Promise<void> {
    switch (code) {
      case 'confirmation_required':
        rememberAgentRequest(this.handle);
        this.dialog.set(true);
        void this.account.options().then((options) => this.providers.set(options.providers));
        return;
      case 'not_found':
      case 'request_not_yours':
        this.expired.set(true);
        return;
      case 'no_membership':
        this.error.set(this.t.noMembership);
        await this.load(false);
        return;
      case 'permission_not_held':
        this.error.set(this.t.permissionNotHeld);
        await this.load(false);
        return;
      case 'invalid_permissions':
        this.error.set(this.t.chooseOne);
        await this.load(false);
        return;
      case 'session_required':
      case 'too_many_requests':
        return; // the interceptor signs the person out, or shows the bar
      default:
        this.error.set(this.common.somethingWrong);
    }
  }

  private async load(fresh = true): Promise<void> {
    try {
      const found = viewOf(await firstValueFrom(this.http.get<unknown>(`/auth/oauth/requests/${this.handle}`)));
      if (found === null) {
        this.failed.set(true);
        return;
      }
      this.request.set(found);
      const keep = fresh ? null : found.companies.find((c) => c.org_id === this.companyId());
      const company = keep ?? found.companies[0];
      if (company !== undefined) {
        this.choose(company);
      }
    } catch (error) {
      const code = error instanceof HttpErrorResponse ? errorCode(error) : undefined;
      if (code === 'not_found' || code === 'request_not_yours') {
        this.expired.set(true);
      } else if (code !== 'session_required') {
        this.failed.set(true);
      }
    }
  }
}
```

`src/app/pages/agents.ts` (new):

```ts
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { AuthService, errorCode, isRecord } from '../auth/auth.service';
import { texts } from '../texts';

interface AgentItem {
  id: string;
  client: { name: string; verified_host: string | null };
  org_name: string;
  permissions: string[];
  created_at: string;
  last_used_at: string | null;
  expires_at: string;
  member: { email: string } | null;
}

function agentsOf(body: unknown): AgentItem[] | null {
  if (!isRecord(body) || !Array.isArray(body['agents'])) {
    return null;
  }
  return body['agents'].flatMap((item: unknown): AgentItem[] => {
    if (
      !isRecord(item) || typeof item['id'] !== 'string' || !isRecord(item['client']) || typeof item['client']['name'] !== 'string' ||
      typeof item['org_name'] !== 'string' || !Array.isArray(item['permissions']) || typeof item['created_at'] !== 'string' ||
      typeof item['expires_at'] !== 'string'
    ) {
      return [];
    }
    const verified = item['client']['verified_host'];
    const member = isRecord(item['member']) && typeof item['member']['email'] === 'string' ? { email: item['member']['email'] } : null;
    return [{
      id: item['id'],
      client: { name: item['client']['name'], verified_host: typeof verified === 'string' ? verified : null },
      org_name: item['org_name'],
      permissions: item['permissions'].filter((p: unknown): p is string => typeof p === 'string'),
      created_at: item['created_at'],
      last_used_at: typeof item['last_used_at'] === 'string' ? item['last_used_at'] : null,
      expires_at: item['expires_at'],
      member,
    }];
  });
}

/**
 * Spec 0023: "Connected agents". The person's own agents in every company; for a member who manages members, the agents of the company.
 * "Disconnect" is behind an inline confirmation, as "Revoke" on the keys screen (plan 0023, M13): taking access away needs no window.
 */
@Component({
  selector: 'app-agents',
  imports: [RouterLink],
  template: `
    <main class="wide">
      <h1 tabindex="-1" data-testid="agents-title">{{ t.title }}</h1>
      @if (error(); as text) {
        <p class="error" role="alert" data-testid="agents-error">{{ text }}</p>
      }
      <h2>{{ t.yours }}</h2>
      <ng-container *ngTemplateOutlet="list; context: { items: mine(), scope: 'account' }" />
      @if (canManage()) {
        <h2>{{ t.company }}</h2>
        <ng-container *ngTemplateOutlet="list; context: { items: company(), scope: 'org' }" />
      }
      <ng-template #list let-items="items" let-scope="scope">
        @if (items === null) {
          <p class="status" role="status">{{ t.loading }}</p>
        } @else if (items.length === 0) {
          <p data-testid="agents-none">{{ t.none }}</p>
        } @else {
          <ul class="plain">
            @for (agent of items; track agent.id) {
              <li data-testid="agent" [attr.data-id]="agent.id">
                <strong>{{ agent.client.name }}</strong>
                @if (agent.client.verified_host; as host) {
                  <span>{{ host }}</span>
                } @else {
                  <span>{{ t.unverified }}</span>
                }
                <span>{{ agent.org_name }}</span>
                <span>{{ agent.permissions.join(', ') }}</span>
                @if (agent.member; as member) {
                  <span>{{ t.member(member.email) }}</span>
                }
                <span>{{ t.since(agent.created_at.slice(0, 10)) }}</span>
                <span>{{ agent.last_used_at === null ? t.neverUsed : t.lastUsed(agent.last_used_at.slice(0, 10)) }}</span>
                <span>{{ t.ends(agent.expires_at.slice(0, 10)) }}</span>
                @if (confirming() === scope + ':' + agent.id) {
                  <span class="error" role="alert" data-testid="disconnect-confirmation">{{ t.disconnectConfirm }}</span>
                  <button type="button" data-testid="disconnect-confirm" [disabled]="busy()" (click)="disconnect(scope, agent.id)">{{ t.disconnect }}</button>
                  <button type="button" data-testid="disconnect-cancel" [disabled]="busy()" (click)="confirming.set(null)">{{ common.cancel }}</button>
                } @else {
                  <button type="button" data-testid="disconnect" [attr.aria-label]="t.disconnect + ' ' + agent.client.name" (click)="confirming.set(scope + ':' + agent.id)">{{ t.disconnect }}</button>
                }
              </li>
            }
          </ul>
        }
      </ng-template>
      <p><a routerLink="/notes">{{ t.back }}</a></p>
    </main>
  `,
})
export class AgentsPage implements OnInit {
  protected readonly t = texts.agents;
  protected readonly common = texts.common;
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  protected readonly canManage = computed(
    () => this.auth.me()?.org_kind === 'organization' && (this.auth.me()?.permissions.includes('members:manage') ?? false),
  );
  protected readonly mine = signal<AgentItem[] | null>(null);
  protected readonly company = signal<AgentItem[] | null>(null);
  protected readonly confirming = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  async ngOnInit(): Promise<void> {
    if (this.auth.me() === null) {
      await this.auth.loadMe();
    }
    await this.load();
  }

  protected async disconnect(scope: 'account' | 'org', id: string): Promise<void> {
    if (this.busy()) {
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    try {
      await firstValueFrom(this.http.delete(`/auth/${scope}/agents/${encodeURIComponent(id)}`));
    } catch (error) {
      const code = error instanceof HttpErrorResponse ? errorCode(error) : undefined;
      if (code !== 'not_found' && code !== 'session_required' && code !== 'too_many_requests') {
        this.error.set(this.common.somethingWrong); // not_found: gone meanwhile; the list shows how it is now
      }
    } finally {
      this.confirming.set(null);
      this.busy.set(false);
    }
    await this.load();
  }

  private async load(): Promise<void> {
    this.mine.set(await this.read('/auth/account/agents'));
    if (this.canManage()) {
      this.company.set(await this.read('/auth/org/agents'));
    }
  }

  private async read(path: string): Promise<AgentItem[] | null> {
    try {
      const items = agentsOf(await firstValueFrom(this.http.get<unknown>(path)));
      if (items === null) {
        throw new Error('not an agent list');
      }
      return items;
    } catch {
      this.error.set(this.common.somethingWrong);
      return [];
    }
  }
}
```

`AgentsPage` also imports `NgTemplateOutlet` from `@angular/common` (add it to `imports`).

`src/app/app.routes.ts`, after `keys`:

```ts
  // Spec 0023: no guard on the consent screen. An error is shown without a sign-in, and a request sends to /login itself.
  { path: 'connect-agent', component: ConnectAgentPage, title: texts.connectAgent.title },
  { path: 'agents', component: AgentsPage, canActivate: [authGuard], title: texts.agents.title },
```

`src/app/auth/auth.interceptor.ts`: `TOKEN_PATH_PREFIXES` gains `'/auth/account/agents/'` and `'/auth/oauth/requests/'`. `TOKEN_PATHS`
gains `'/auth/account/agents'`. The comment names spec 0023. `/auth/org` already covers `/auth/org/agents`.

`src/app/pages/notes.ts`: inside `<p class="who">`, after the `@if (person.org_kind === 'personal') { ... } @else { ... }` block:

```html
            @if (agentsLink()) {
              <a routerLink="/agents" data-testid="agents-link">{{ t.agents }}</a>
            }
```

and in the class:

```ts
  /** Spec 0023: the link to the agents screen, only when GET /auth/account/agents answers 200 (the feature is on). */
  protected readonly agentsLink = signal(false);
```

`ngOnInit` gains:

```ts
    void firstValueFrom(this.http.get<unknown>('/auth/account/agents')).then(
      () => this.agentsLink.set(true),
      () => this.agentsLink.set(false),
    );
```

`src/app/texts.ts`: `notes` gains `agents: 'Agents',`. Two sections at the end:

```ts
  // Spec 0023: the consent screen of an agent.
  connectAgent: {
    title: 'Connect an agent',
    loading: 'Loading the request...',
    asks: (name: string): string => `${name} asks for access to your notes.`,
    unverified: 'Unverified.',
    verifiedAt: (host: string): string => `Verified site: ${host}`,
    answersTo: (host: string): string => `The answer goes to ${host}.`,
    local: 'Approve only if you just started this from a program on this computer.',
    server: (resource: string): string => `MCP server: ${resource}`,
    company: 'Company',
    personal: 'Your private space',
    permissions: 'Permissions',
    notHeld: "You don't have this permission here",
    approve: 'Approve',
    deny: 'Deny',
    chooseOne: 'Choose at least one permission.',
    noMembership: 'You are no longer a member of this company. Choose another one.',
    permissionNotHeld: 'You no longer have one of these permissions here. Check the list again.',
    expired: 'This request has expired or was started elsewhere. Start again from the agent.',
    errors: {
      invalid_client: 'This agent is not registered here, or it was removed. Register it again in the agent.',
      invalid_redirect_uri: 'The agent asked to send the answer to an address it did not register. Nothing was approved.',
      unsupported_response_type: 'The agent asked in a way this service does not support. Nothing was approved.',
      invalid_request: "The agent's request was incomplete. Nothing was approved. Start again from the agent.",
      invalid_target: 'The agent asked for a server this service does not protect. Nothing was approved.',
      invalid_scope: 'The agent asked for permissions this service does not have. Nothing was approved.',
      temporarily_unavailable: 'Agents cannot be connected right now. Try again later.',
      login_required: 'The agent tried to connect without asking you. Start again from the agent.',
      unknown: "The agent's request could not be handled. Nothing was approved. Start again from the agent.",
    } as Record<string, string>,
  },
  // Spec 0023: the agents a person connected, and those of the company.
  agents: {
    title: 'Connected agents',
    loading: 'Loading the agents...',
    yours: 'Your agents',
    company: 'Agents in this company',
    none: 'No agents are connected.',
    unverified: 'Unverified',
    member: (email: string): string => `Connected by ${email}`,
    since: (date: string): string => `Connected on ${date}`,
    lastUsed: (date: string): string => `Last used on ${date}`,
    neverUsed: 'Not used yet',
    ends: (date: string): string => `Ends on ${date}`,
    disconnect: 'Disconnect',
    disconnectConfirm: 'The agent can no longer renew its access. A token it already holds stops within 10 minutes.',
    back: 'Back to the notes',
  },
```

`samples/notes-web/Caddyfile`, in `(routes)` after the `@api` handle and before the app's `handle`:

```
	# Spec 0023: the notes service's MCP endpoint and its metadata, and Auth-Core's two metadata addresses outside /auth.
	@mcp path /mcp /.well-known/oauth-protected-resource/mcp
	handle @mcp {
		header {
			X-Content-Type-Options nosniff
			X-Frame-Options DENY
		}
		reverse_proxy notes-api:8000
	}
	@authMetadata path /.well-known/oauth-authorization-server/auth /.well-known/openid-configuration/auth
	handle @authMetadata {
		reverse_proxy auth:8080
	}
```

`samples/notes-web/proxy.conf.json` gains `"/.well-known": {"target": "http://localhost:8088", "secure": false}` and `"/mcp"` with the same
value.

- [ ] **Step 4: Run the unit tests, lint and build, and see them pass**

Run: `cd samples/notes-web && npm test && npx ng lint && npm run build && npm run check:docs`
Expected: all pass. The count grows by the two new files and the named cases. No existing assertion changed; `notes.orgs.spec.ts`
changes only in its two `afterEach` lines.

- [ ] **Step 5: Write the Playwright test**

`samples/notes-web/e2e/16-agents.spec.ts`:

```ts
import { createHash, randomBytes } from 'node:crypto';
import { expect, test } from '@playwright/test';
import { apiUrl, setting } from './support/env';
import { signIn } from './support/session';
import { endConfirmationWindow } from './support/settings';

// Spec 0023, criterion 31: consent, the code at a loopback page that the test intercepts, the agents screen, disconnect. Every page of
// this file is on the issuer's origin (the consent screen must be: ADR 0004), so the file sets its own baseURL.
test.use({ baseURL: apiUrl(), screenshot: 'off', video: 'off', trace: 'off' });

const CALLBACK = 'http://127.0.0.1:33418/callback';
const RESOURCE = `${apiUrl()}/mcp`;
const base64url = (bytes: Buffer): string => bytes.toString('base64url');

async function register(): Promise<string> {
  const answer = await fetch(`${apiUrl()}/auth/oauth/register`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({
      client_name: `e2e agent ${Date.now()}`,
      redirect_uris: [CALLBACK],
      grant_types: ['authorization_code', 'refresh_token'],
      response_types: ['code'],
      token_endpoint_auth_method: 'none',
      application_type: 'native',
    }),
  });
  expect(answer.status).toBe(201);
  const body = (await answer.json()) as { client_id: string };
  return body.client_id;
}

test('a person connects an agent, the agent calls /mcp, and the person disconnects it', async ({ page }) => {
  const clientId = await register();
  const verifier = base64url(randomBytes(32));
  const challenge = base64url(createHash('sha256').update(verifier).digest());
  const state = base64url(randomBytes(16));
  let code: string | null = null;
  await page.route(`${CALLBACK}**`, async (route) => {
    const back = new URL(route.request().url());
    expect(back.searchParams.get('state')).toBe(state);
    code = back.searchParams.get('code');
    await route.fulfill({ status: 200, contentType: 'text/html', body: '<p>The agent got its answer.</p>' });
  });

  await signIn(page, setting('E2E_SEED_EMAIL'), setting('E2E_SEED_PASSWORD'));
  await endConfirmationWindow(page);
  const authorize = new URL(`${apiUrl()}/auth/oauth/authorize`);
  for (const [name, value] of Object.entries({
    response_type: 'code', client_id: clientId, redirect_uri: CALLBACK, code_challenge: challenge, code_challenge_method: 'S256',
    resource: RESOURCE, scope: 'notes:read', state,
  })) {
    authorize.searchParams.set(name, value);
  }
  await page.goto(authorize.toString());

  await expect(page).toHaveURL(/\/connect-agent\?request=[A-Za-z0-9_-]{43}$/);
  await expect(page.getByTestId('agent-local')).toBeVisible();
  await expect(page.getByTestId('agent-resource')).toContainText(RESOURCE);
  await page.getByTestId('agent-approve').click();
  await expect(page.getByTestId('confirm-dialog')).toBeVisible();
  await page.locator('#confirm-password').fill(setting('E2E_SEED_PASSWORD'));
  await page.getByTestId('confirm-submit').click();
  await expect(page.getByText('The agent got its answer.')).toBeVisible();
  expect(code).not.toBeNull();

  const token = await fetch(`${apiUrl()}/auth/oauth/token`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
    body: new URLSearchParams({ grant_type: 'authorization_code', code: code ?? '', redirect_uri: CALLBACK, client_id: clientId, code_verifier: verifier, resource: RESOURCE }),
  });
  expect(token.status).toBe(200);
  const { access_token: accessToken } = (await token.json()) as { access_token: string };
  const listed = await fetch(RESOURCE, {
    method: 'POST',
    headers: {
      Authorization: `Bearer ${accessToken}`, 'Content-Type': 'application/json', 'MCP-Protocol-Version': '2026-07-28',
      'Mcp-Method': 'tools/call', 'Mcp-Name': 'list_notes',
    },
    body: JSON.stringify({ jsonrpc: '2.0', id: 1, method: 'tools/call', params: { name: 'list_notes', arguments: {}, _meta: { 'io.modelcontextprotocol/protocolVersion': '2026-07-28' } } }),
  });
  expect(listed.status).toBe(200);
  const answer = (await listed.json()) as { result: { isError: boolean; structuredContent: { notes: unknown } } };
  expect(answer.result.isError).toBe(false);
  expect(Array.isArray(answer.result.structuredContent.notes)).toBe(true);

  await page.goto('/agents');
  const row = page.getByTestId('agent').filter({ hasText: 'e2e agent' }).first();
  await expect(row).toBeVisible();
  await row.getByTestId('disconnect').click();
  await row.getByTestId('disconnect-confirm').click();
  await expect(page.getByTestId('agent').filter({ hasText: 'e2e agent' })).toHaveCount(0);
});

test('a person denies an agent, and the agent gets access_denied and no code', async ({ page }) => {
  const clientId = await register();
  const state = base64url(randomBytes(16));
  let back: URL | null = null;
  await page.route(`${CALLBACK}**`, async (route) => {
    back = new URL(route.request().url());
    await route.fulfill({ status: 200, contentType: 'text/html', body: '<p>The agent got its answer.</p>' });
  });

  await signIn(page, setting('E2E_SEED_EMAIL'), setting('E2E_SEED_PASSWORD'));
  const authorize = new URL(`${apiUrl()}/auth/oauth/authorize`);
  for (const [name, value] of Object.entries({
    response_type: 'code', client_id: clientId, redirect_uri: CALLBACK,
    code_challenge: base64url(createHash('sha256').update(base64url(randomBytes(32))).digest()), code_challenge_method: 'S256',
    resource: RESOURCE, scope: 'notes:read', state,
  })) {
    authorize.searchParams.set(name, value);
  }
  await page.goto(authorize.toString());

  await expect(page).toHaveURL(/\/connect-agent\?request=[A-Za-z0-9_-]{43}$/);
  await page.getByTestId('agent-deny').click();
  await expect(page.getByText('The agent got its answer.')).toBeVisible();
  const answered = back as URL | null;
  expect(answered?.searchParams.get('error')).toBe('access_denied');
  expect(answered?.searchParams.get('state')).toBe(state);
  expect(answered?.searchParams.has('code')).toBe(false);
});
```

The registration body follows Task 7's accepted fields. If Task 7 answers `200` instead of `201` for a registration, use its status.
**Probe (stop condition):** the first run shows whether `signIn` works on `http://localhost:8088` in both projects (chromium and
webkit). The other files sign in at `https://localhost:8443`. The binding cookie is not `Secure` in Development, but `auth_rt` is always
`Secure` (`RefreshCookie.cs`, "Secure is unconditional"). Chromium keeps a `Secure` cookie on `http://localhost`; WebKit may not. If WebKit
drops `auth_rt` or the binding cookie on plain http, stop and report with the failing step. Do not switch this file to `https://localhost:8443`:
there the consent screen's origin differs from the issuer's, and the approval API cannot see the binding cookie.

- [ ] **Step 6: Run the Playwright test against the stack**

Run (Git Bash, from the worktree root, the stack of `scripts/e2e-web.sh`):
`bash scripts/e2e-web.sh --grep "connects an agent"`. If the script takes no arguments, run it whole. The final task runs it whole
in any case.
Expected: `16-agents.spec.ts` passes in chromium and webkit, and the earlier files still pass.

**Teeth:**
- `never loads a redirect_to outside the issuer` goes red when the `startsWith` check in `follow()` is removed.
- `shows the fixed text of an error code and calls nothing` goes red when the error branch falls through to `load()`.
- `takes back the confirm_agent flag as itself, not as confirm` and `confirm_agent: confirms with the ticket, then goes back to the
  consent screen` go red when `confirm_agent` is removed from `FLAG` (the flag is then not read back, and the screen does nothing).
- `keeps the return URL for a provider sign-in ... only a path of this app` goes red when `takeReturnUrl` drops `safeReturnUrl`.
- `16-agents.spec.ts` goes red (the dialog never opens) when `refused()` treats `confirmation_required` as `default`.
- `a person connects an agent ...` goes red when `list_notes` answers `isError: true` (for example when the notes backend's `_call`
  refuses every agent), although the HTTP status stays 200.
- `a person denies an agent ...` goes red when `deny()` posts to `approve` instead.

- [ ] **Step 7: Hand back** (the orchestrator commits `feat(notes-web): the agent consent screen and the connected agents screen`)

---

### Task 21: End-to-end script and documents

Criterion 31 (the script half) and criterion 33. The script drives the flow of the spec's "End-to-end script" section with `curl`
against the notes stack. The documents are the spec's "Documents" section, without the CHANGELOG (Task 22) and the site summaries
(release time). `McpDocsTests` is written first and pins what each document must name.

**Files:**
- Create: `scripts/e2e-mcp.sh` (LF, git mode `100755`), `docs/integration/mcp.md`, `docs/operations/mcp.md`,
  `docs/adr/0006-agent-consent-in-the-consumer-app.md`, `tests/Auth.IntegrationTests/McpDocsTests.cs`
- Modify: `docs/integration/angular.md`, `docs/integration/python-fastapi.md`, `docs/security/threat-model.md`, `docs/decisions-log.md`
  (its sprint section is LF), `docs/adr/0002-headless-rest-api.md`, `scripts/check-docs.py` (LF),
  `tests/Auth.IntegrationTests/ApiKeyDocsTests.cs` (one number, and its three file helpers move to `DocsFiles`)
- Create (test helper): `tests/Auth.IntegrationTests/Infrastructure/DocsFiles.cs`
- Test: `tests/Auth.IntegrationTests/McpDocsTests.cs`, `scripts/e2e-mcp.sh`
- Must not touch: any file under `src/`, `samples/`, `clients/`; `docs/superpowers/plans/0022-*`; `CHANGELOG.md` (Task 22).

**Interfaces:**
- Consumes: every endpoint, setting, command and audit kind of Tasks 1 to 20, by the names the spec gives them; the notes stack of Task
  19 (`Auth__Mcp__Resources__0`, `Auth__App__FrontendUrls__AgentConsent`, `AUTH_MCP_RESOURCE`, `MCP_ALLOWED_ORIGINS`, the four Caddy
  routes, `mcp: enabled: true` in `samples/notes-api/auth.yaml`); the Python helpers `current_agent`, `caller(...)`,
  `protected_resource_metadata` and `bearer_challenge` of Task 19; the notes-web route `/connect-agent` and the session key
  `notes-web.agent-request` of Task 20.
- Produces: `scripts/e2e-mcp.sh`, which Task 22 runs; the documents, which Task 22's `check-docs.py` run reads.

- [ ] **Step 1: Write `McpDocsTests`**

First the helper. `ApiKeyDocsTests` (lines 22-45 today) has three private helpers, `RepositoryFile`, `Read` and `Section`. They move,
unchanged, into one internal class, and both docs test classes use it. **Stop condition:** if `Infrastructure/DocsFiles.cs` already
exists (another plan made it), use it as it is and report any difference in the three methods.

`tests/Auth.IntegrationTests/Infrastructure/DocsFiles.cs` (CRLF):

```csharp
namespace Auth.IntegrationTests.Infrastructure;

/// <summary>The repository's own files, read as they are, for the tests that pin what a document says.</summary>
internal static class DocsFiles
{
    public static string RepositoryFile(string relative)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Auth-Core.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, relative);
    }

    public static string Read(string relative) =>
        File.ReadAllText(RepositoryFile(relative)).Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>From the heading line to the next heading of the same level (or the end of the text).</summary>
    public static string Section(string text, string heading)
    {
        var start = text.IndexOf("\n" + heading + "\n", StringComparison.Ordinal);
        Assert.True(start >= 0, $"no heading: {heading}");
        var marker = "\n" + heading[..(heading.IndexOf(' ', StringComparison.Ordinal) + 1)];
        var end = text.IndexOf(marker, start + heading.Length + 1, StringComparison.Ordinal);
        return end < 0 ? text[start..] : text[start..end];
    }
}
```

`ApiKeyDocsTests.cs`: delete the three private methods (lines 22-45) and add `using static Auth.IntegrationTests.Infrastructure.DocsFiles;`
after `using Auth.Server.ApiKeys;`. The calls `Read(...)`, `Section(...)` and `RepositoryFile(...)` stay as they are; nothing else in
the file changes in this step.

`tests/Auth.IntegrationTests/McpDocsTests.cs` (CRLF):

```csharp
using static Auth.IntegrationTests.Infrastructure.DocsFiles;

namespace Auth.IntegrationTests;

/// <summary>Spec 0023, criterion 33: the documents that ship with MCP authorization, read as they are.</summary>
public sealed class McpDocsTests
{
    private static readonly string[] Endpoints =
    [
        "GET /.well-known/oauth-authorization-server/auth", "GET /.well-known/openid-configuration/auth",
        "GET /auth/.well-known/openid-configuration", "GET /.well-known/oauth-protected-resource/mcp",
        "POST /auth/oauth/register", "GET /auth/oauth/authorize", "POST /auth/oauth/token",
        "GET /auth/oauth/requests/{handle}", "POST /auth/oauth/requests/{handle}/approve", "POST /auth/oauth/requests/{handle}/deny",
        "GET /auth/account/agents", "DELETE /auth/account/agents/{id}", "GET /auth/org/agents", "DELETE /auth/org/agents/{id}",
    ];

    private static readonly string[] Settings =
    [
        "`Auth:Mcp:Resources`", "`AUTH_MCP_RESOURCE`", "`Auth:App:FrontendUrls:AgentConsent`", "`AUTH_FRONTEND_AGENT_CONSENT_URL`",
        "`Auth:RateLimit:Register:PermitPerMinute`",
    ];

    private static readonly string[] ManifestKeys = ["`enabled`", "`self_registration`", "`dynamic_registration`"];

    private static readonly string[] Routes =
    [
        "`/mcp`", "`/.well-known/oauth-protected-resource/mcp`", "`/.well-known/oauth-authorization-server/auth`",
        "`/.well-known/openid-configuration/auth`",
    ];

    private static readonly string[] Commands = ["`add-client`", "`list-clients`", "`block-client`", "`unblock-client`"];

    private static readonly string[] Kinds =
    [
        "agent_client.added", "agent_client.blocked", "agent_client.unblocked", "agent.consent_granted", "agent.consent_denied",
        "agent.grant_revoked",
    ];

    private static readonly string[] Threats =
    [
        "Consent phishing: a look-alike client name (\"Notes official\") tricks the person",
        "Consent phishing by a sent authorization link",
        "Open redirect through a registered redirect URI",
        "Request-handle replay",
        "CSRF on the approval API",
        "Script in the consumer app's page (XSS) connects an agent",
        "Code injection or interception",
        "Token audience confusion between products",
        "Privilege growth after a role change",
        "A blocked or revoked client keeps live tokens",
        "Flow confusion between person and agent tokens",
        "Registration endpoint as a spam target",
        "Server-side request forgery through a metadata-document URL",
        "A malicious program on the person's computer receives a loopback redirect",
        "Cross-origin reading of OAuth answers",
        "Who connected or disconnected an agent",
    ];

    private static readonly string[] NewDocuments =
    [
        "docs/integration/mcp.md", "docs/operations/mcp.md", "docs/adr/0006-agent-consent-in-the-consumer-app.md",
    ];

    [Fact]
    public void Adr_0006_is_accepted_and_adr_0002_points_to_it()   // spec 0023 → Documents
    {
        var adr = Read("docs/adr/0006-agent-consent-in-the-consumer-app.md");

        Assert.StartsWith("# ADR 0006 — ", adr, StringComparison.Ordinal);
        Assert.Contains("- **Status:** Accepted", adr, StringComparison.Ordinal);
        foreach (var name in new[] { "D56", "auth_ar_", "approval=", "consent URL" })
        {
            Assert.Contains(name, adr, StringComparison.Ordinal);
        }

        Assert.Contains("[ADR 0006](0006-agent-consent-in-the-consumer-app.md)", Read("docs/adr/0002-headless-rest-api.md"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_integration_guide_names_every_endpoint_and_the_rules_of_an_mcp_server()   // criterion 33
    {
        var guide = Read("docs/integration/mcp.md");

        Assert.StartsWith("# Protect an MCP server with Auth-Core\n", guide, StringComparison.Ordinal);
        Assert.All(Endpoints, endpoint => Assert.Contains(endpoint, guide, StringComparison.Ordinal));
        Assert.All(Routes, route => Assert.Contains(route, guide, StringComparison.Ordinal));
        foreach (var name in new[]
        {
            "`Auth:Mcp:Resources`", "WWW-Authenticate", "resource_metadata", "insufficient_scope", "invalid_client", "MCP Inspector",
            "passthrough", "PKCE", "S256", "`aud`", "grant_id", "Mcp-Method",
        })
        {
            Assert.Contains(name, guide, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_operations_page_names_the_settings_routes_commands_and_kinds()   // criterion 33
    {
        var page = Read("docs/operations/mcp.md");

        Assert.All(Settings, setting => Assert.Contains(setting, page, StringComparison.Ordinal));
        Assert.All(ManifestKeys, key => Assert.Contains(key, page, StringComparison.Ordinal));
        Assert.All(Routes, route => Assert.Contains(route, page, StringComparison.Ordinal));
        Assert.All(Commands, command => Assert.Contains(command, page, StringComparison.Ordinal));
        Assert.All(Kinds, kind => Assert.Contains(kind, page, StringComparison.Ordinal));
        Assert.Contains("10 minutes", page, StringComparison.Ordinal);
        Assert.Contains("residual risk 90", page, StringComparison.Ordinal);
        Assert.Contains("Degraded", page, StringComparison.Ordinal);
    }

    [Fact]
    public void The_angular_guide_has_the_agent_consent_section()   // criterion 33
    {
        var section = Section(Read("docs/integration/angular.md"), "## Agent consent screen (spec 0023)");

        foreach (var name in new[]
        {
            "/connect-agent", "GET /auth/oauth/requests/{handle}", "POST /auth/oauth/requests/{handle}/approve",
            "POST /auth/oauth/requests/{handle}/deny", "GET /auth/account/agents", "DELETE /auth/account/agents/{id}", "auth_ar_",
            "confirmation_required", "request_not_yours", "redirect_to", "notes-web.agent-request", "unverified",
        })
        {
            Assert.Contains(name, section, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_fastapi_guide_has_the_agent_callers_section_before_the_check()   // criterion 33
    {
        var guide = Read("docs/integration/python-fastapi.md");
        var section = Section(guide, "## Agent callers (spec 0023)");

        foreach (var name in new[] { "current_agent", "allow_agents=True", "protected_resource_metadata", "bearer_challenge", "python-v0.3.0", "grant_id" })
        {
            Assert.Contains(name, section, StringComparison.Ordinal);
        }

        Assert.True(
            guide.IndexOf("\n## Agent callers (spec 0023)\n", StringComparison.Ordinal) < guide.IndexOf("\n## Check that it works\n", StringComparison.Ordinal),
            "the agent section comes before the check");
    }

    [Fact]
    public void The_threat_model_has_the_agents_section_and_the_residual_risks()   // spec 0023 → Threat-model additions
    {
        var model = Read("docs/security/threat-model.md");
        var section = Section(model, "## Agents and MCP servers (spec 0023)");

        Assert.All(Threats, threat => Assert.Contains($"| {threat} |", section, StringComparison.Ordinal));
        Assert.Contains("The audit log: 43 kinds", model, StringComparison.Ordinal);
        Assert.DoesNotContain("37 kinds", model, StringComparison.Ordinal);
        Assert.Contains("/auth/oauth/token", Section(model, "## The elements and their boundaries"), StringComparison.Ordinal);
        var cli = Section(model, "## Operator CLI");
        Assert.All(Commands, command => Assert.Contains(command, cli, StringComparison.Ordinal));
        var residual = Section(model, "## Residual risks");
        Assert.Contains("89 to 95 are spec 0023's", residual, StringComparison.Ordinal);
        Assert.Contains("\n95. **Local agents cannot be blocked for good.**", residual, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_docs_reads_the_three_new_documents()   // criterion 33
    {
        var script = Read("scripts/check-docs.py");

        Assert.All(NewDocuments, path => Assert.Contains($"    \"{path}\",\n", script, StringComparison.Ordinal));
    }
}
```

- [ ] **Step 2: Run it and see it fail**

Run (Git Bash, worktree root, after the setup line of Global Constraints): the build line, then
`dotnet test --project tests/Auth.IntegrationTests --no-build --filter-class "*McpDocsTests" --max-threads 2`.
Expected: 7 tests, 7 red: the three new files do not exist (`FileNotFoundException`), the sections are missing, `check-docs.py` does not
list the files. A `total: 0` summary (the runner's wording depends on the machine's language) means the filter matched nothing: fix the filter, not the test.

- [ ] **Step 3: The audit count in `ApiKeyDocsTests` and the `check-docs.py` list**

`tests/Auth.IntegrationTests/ApiKeyDocsTests.cs`, in `The_threat_model_has_the_api_keys_section_with_every_row_the_spec_names`:
`Assert.Contains("The audit log: 37 kinds", model, ...)` becomes `"The audit log: 43 kinds"` (37 plus the six kinds of spec 0023).
**Stop condition:** if that line no longer says 37 when this task starts (plan 0022 or plan 0014 changed the count), do not guess: stop
and report the number you found. The `DoesNotContain("33 kinds", ...)` line stays.

`scripts/check-docs.py`, `DOCUMENTS`, after `"docs/operations/api-keys.md",`:

```python
    "docs/operations/mcp.md",
    "docs/integration/mcp.md",
    "docs/adr/0006-agent-consent-in-the-consumer-app.md",
```

- [ ] **Step 4: ADR 0006 and the pointer in ADR 0002**

`docs/adr/0006-agent-consent-in-the-consumer-app.md` (CRLF):

```markdown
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
```

`docs/adr/0002-headless-rest-api.md`: after the `- **Deciders:** ...` line, add one line:
`- **Extended by:** [ADR 0006](0006-agent-consent-in-the-consumer-app.md) (agent consent screens are the consumer app's too)`.
Do not change the `Deciders` line.

- [ ] **Step 5: The threat model**

`docs/security/threat-model.md` (CRLF). Five edits:

1. "## The elements and their boundaries": inside the code block, after the GitHub line, add

   ```
    Agent (MCP client) ──https /auth/oauth/register, /auth/oauth/authorize, /auth/oauth/token, metadata──> Reverse proxy ──> Auth-Core (spec 0023)
    Agent ──https POST /mcp with an agent token──> Reverse proxy ──> Product backend's MCP server (spec 0023)
    Auth-Core ──https GET a client's metadata document (port 443, public addresses only)──> the client's host (spec 0023)
   ```

   and end the paragraph after the block with: `, and, with MCP on, an agent to Auth-Core's OAuth endpoints and to the product's MCP
   server (a token for one resource), and Auth-Core to a client's host for its metadata document (outbound HTTPS to a public address;
   spec 0023)` before its final full stop.
2. The `R` row of "## Auth-Core": `The audit log: 37 kinds` becomes `The audit log: 43 kinds`. Same stop condition as Step 3.
3. "## Operator CLI", the `T` row's Mitigation: before the closing ` |` of the Mitigation cell, append this text:

   ```
   ; `add-client` checks each redirect URI by the registration rules, `block-client` and `unblock-client` take one `--client` or one `--host`, and `list-clients` shows each client's state (spec 0023)
   ```

4. A new section `## Agents and MCP servers (spec 0023)`, placed before `## Residual risks`: one sentence ("An agent is a program a person
   connects to a product through MCP authorization; it holds a token for one MCP server and one company.") and then the spec's table of
   "Threat-model additions" (spec lines from `| | Threat | Mitigation | Residual |` to the `R` row), copied verbatim.
5. "## Residual risks": plans 0022 (items 86 to 88) and 0014 (items 96 to 102) are built before this one, so the list already holds
   both blocks. In the introduction, insert `; 89 to 95 are spec 0023's` right after plan 0022's `86 to 88 ...` part, before plan 0014's
   part. In the list, insert the spec's items 89 to 95 verbatim between item 88 and item 96. Check first:
   `grep -n -E "^(8[6-9]|9[0-9]|10[0-2])\. " docs/security/threat-model.md` lists 86, 87, 88 and 96 to 102 and no item 89 to 95.
   **Stop condition:** stop and report the grep output if any of 89 to 95 is already taken, or if item 88 or item 96 is missing. Any
   other last number (for example 102, or a later plan's items after it) is not a reason to stop.

- [ ] **Step 6: The decisions log**

`docs/decisions-log.md`, at the end, LF like the rest of the sprint section: a heading and one entry per mismatch of this plan's
header. Plans 0022 (D61 to D82) and 0014 (D83 to D99) are built before this one, so their entries come first. Check first:
`grep -n -E "^### D(82|99|1[0-9][0-9])\." docs/decisions-log.md` lists D82 and D99 and no D100 or higher. **Stop condition:** stop and
report the grep output if D82 or D99 is missing, or if D100 or higher is already taken. Any other last entry is not a reason to stop.
Write each entry as the ruling stands when this task starts: if the orchestrator changed a ruling, its brief for this task says
so; write the changed ruling and say "changed by the orchestrator" in **Chosen**.

```markdown

## MCP authorization (issue #4, spec 0023), 2026-12-07

### D100. The `mcp` health entry is read from the health service; the public body stays plain (orchestrator ruling, 2026-12-07)

- **Chosen:** the health check is registered as `mcp` and its description names the broken key; `/auth/health` still answers the plain
  text `Degraded`. The tests read the entry from the health service.
- **Rejected:** a JSON health body with entries, which changes a public answer pinned since 0.1.0.
- **Undo:** easy; a later spec can add a detailed health answer.

### D101. A personal space is locked by `CompanyLock.AcquireSpaceAsync` (orchestrator ruling, 2026-12-07)

- **Chosen:** a new method locks the row of either kind; only the approval API and the code issuance use it.
- **Rejected:** changing `AcquireAsync` for every caller.
- **Undo:** easy.

### D102. Auth-Core checks `resource` itself; OpenIddict's resource checks are off (orchestrator ruling, 2026-12-07)

- **Chosen:** `DisableResourceValidation()` and `IgnoreResourcePermissions()`; this spec's handlers normalize and check `resource` at the
  authorization and token endpoints.
- **Rejected:** registering the resources with OpenIddict, which compares exactly and refuses an upper-case host the spec accepts.
- **Undo:** medium; every resource would then be registered at start.

### D103. Tests use the test host's issuer and catalog (orchestrator ruling, 2026-12-07)

- **Chosen:** resource `http://localhost:8080/mcp`, consent URL `http://localhost:8080/connect-agent`, `reports:read` and
  `reports:approve` where the spec says `notes:read` and `notes:write`.
- **Rejected:** a second test catalog for this spec.
- **Undo:** not applicable.

### D104. A `429` on the OAuth paths has the OAuth shape (orchestrator ruling, 2026-12-07)

- **Chosen:** `{"error":"too_many_attempts","error_description":...}` with `Retry-After` on authorize, token, register and the three
  metadata paths; the JSON API keeps its own shape.
- **Rejected:** the JSON API shape, which an OAuth client cannot read.
- **Undo:** hard once released: clients may read the code.

### D105. `approve` and `deny` bind an unbound request (orchestrator ruling, 2026-12-07)

- **Chosen:** a call without an earlier `GET` binds the request to the caller by the same conditional update; another account then gets
  `403 request_not_yours`.
- **Rejected:** refusing a decision without a `GET`, which breaks a consent screen that skips it.
- **Undo:** easy.

### D106. `AUTH_TESTS_MCP=on` runs the existing flows with the feature on (orchestrator ruling, 2026-12-07)

- **Chosen:** the test factory reads the variable; the final task runs the login, refresh, switch, logout, sign-up and provider classes
  once with it.
- **Rejected:** copies of those classes.
- **Undo:** easy.

### D107. Grant and request rows cascade from the person; the pruner removes ended grants first (orchestrator ruling, 2026-12-07)

- **Chosen:** `AgentGrants.UserId` and `PendingAgentRequests.UserId` cascade from `AspNetUsers`; the pruner deletes a client's ended
  grant rows before the client, so `restrict` on `ApplicationId` never fires for it.
- **Rejected:** no foreign key, which leaves rows of deleted people.
- **Undo:** a migration.

### D108. A broken consent URL turns the feature off and does not stop the start (orchestrator ruling, 2026-12-07)

- **Chosen:** `McpSettings.Load` catches the frontend-URL loader's exception for this one key and names the key in the start warning.
- **Rejected:** letting the shared loader stop Auth-Core.
- **Undo:** easy.

### D109. The new rate-policy cases live in `RatePoliciesTests` (orchestrator ruling, 2026-12-07)

- **Chosen:** a new class with the name criterion 26 gives; `RatePolicyTests` keeps its name, and Task 8 updates its one enum-wide
  assertion (five names and permits to six).
- **Rejected:** renaming the existing class.
- **Undo:** trivial.

### D110. `permission_not_held` is `403` at approve too (orchestrator ruling, 2026-12-07)

- **Chosen:** the approval API answers `403 permission_not_held`, as every other endpoint does.
- **Rejected:** `400`, as the spec's text says, which gives one code two statuses and breaks the error catalog.
- **Undo:** hard once released.

### D111. The OAuth-shaped codes of registration are in the catalog and in OpenAPI (orchestrator ruling, 2026-12-07)

- **Chosen:** `ProducesOAuthError(status, codes)`; the catalog gains `invalid_redirect_uri`, `invalid_client_metadata`,
  `request_not_yours` and, if missing, `temporarily_unavailable`; their sections in `errors.md` say the OAuth endpoints answer without
  `docs_url`.
- **Rejected:** leaving them out, which fails the catalog test of spec 0022.
- **Undo:** easy.

### D112. Disconnecting an agent is confirmed in its row, without a password (orchestrator ruling, 2026-12-07)

- **Chosen:** an inline confirmation, as on the keys screen; taking access away needs no confirmation window.
- **Rejected:** the password dialog of spec 0012 that the spec names.
- **Undo:** easy.

### D113. The sample's `/mcp` is written by hand, without an MCP SDK (orchestrator ruling, 2026-12-07)

- **Chosen:** a small endpoint that serves 2026-07-28 and the legacy 2025-11-25 and 2025-06-18 without a session; the tests pin every
  header.
- **Rejected:** the `mcp` package, a large tree in the hashed `requirements-image.txt`.
- **Undo:** easy; the endpoint is sample code.

### D114. Agents are let in by a `caller(...)` factory; `current_caller` is unchanged (orchestrator ruling, 2026-12-07)

- **Chosen:** `caller(allow_keys=False, allow_agents=False)` and `require_permission(..., allow_agents=...)` decide at build time.
- **Rejected:** a defaulted parameter on `current_caller`, which FastAPI reads from the query string, so `?allow_agents=true` would let
  an agent in.
- **Undo:** hard once released: the package's interface.

### D115. A person without a password confirms an agent through a provider (orchestrator ruling, 2026-12-07)

- **Chosen:** a `confirm_agent` re-authentication target; the request handle waits in `sessionStorage` for 10 minutes and the provider
  return goes back to the consent screen.
- **Rejected:** a password-only confirmation, which locks out provider-only accounts.
- **Undo:** easy.

### D116. The provider sign-in keeps the return address (orchestrator ruling, 2026-12-07)

- **Chosen:** `rememberReturnUrl` and `takeReturnUrl` keep a path of the app for 10 minutes; the provider return uses it when it has no
  other target.
- **Rejected:** losing the consent request when the person signs in with a provider.
- **Undo:** easy.
```

- [ ] **Step 7: `docs/integration/mcp.md`**

CRLF. Title `# Protect an MCP server with Auth-Core`, then the sections below, in this order. Write from the spec's Contract; every
fact named here is pinned by `McpDocsTests` or `check-docs.py`. Plain English, short sentences, no marketing words. Every `Auth:`
setting, `AUTH_` variable, repository path and test class in backticks must exist (that is what `check-docs.py` checks).

1. **What you get.** An MCP client (the agent) finds Auth-Core from your MCP server's `401`, registers, sends the person to your app's
   consent screen, and gets a token for your MCP server and one company. The person's own token never reaches the agent.
2. **The flow.** A numbered list of the spec's Goal sequence: the `401` with `WWW-Authenticate` and `resource_metadata`; the protected
   resource metadata; the server metadata; registration (metadata document or `POST /auth/oauth/register`); `GET /auth/oauth/authorize`
   with PKCE `S256` and `resource`; the consent screen; `redirect_to`; the code at the loopback or `https` redirect URI;
   `POST /auth/oauth/token`; calls to `/mcp`; refresh.
3. **Configure the resource.** `Auth:Mcp:Resources` (`AUTH_MCP_RESOURCE` in `deploy/.env.prod.example`): the exact URL of your MCP
   server, `https` outside Development. The token's `aud` is that URL, never the person audience.
4. **Serve the protected resource metadata and the challenge.** `GET /.well-known/oauth-protected-resource/mcp` answers `resource`,
   `authorization_servers` and `scopes_supported`. A missing or refused token gets `401` with
   `WWW-Authenticate: Bearer resource_metadata="...", scope="..."`; a missing permission gets `403` with `error="insufficient_scope"`.
   With the Python package: `protected_resource_metadata` and `bearer_challenge` (see the FastAPI guide, "Agent callers").
5. **Validate the token.** Signature by the key set, `iss`, `aud` equal to your resource, `exp`; the `grant_id` and `client_id` claims
   name the grant and the client; the permissions are the product permissions granted. A token for another resource is refused.
6. **No token passthrough.** The MCP server never forwards the agent's token to another service, and never accepts a token whose
   audience is not itself. It calls other services with its own credentials.
7. **The headers of an MCP request.** `MCP-Protocol-Version`, `Mcp-Method`, `Mcp-Name`; the sample checks that they match the body.
   An `Origin` that is not allowed gets `403` before the token is read.
8. **The proxy routes.** The four routes `/mcp`, `/.well-known/oauth-protected-resource/mcp`,
   `/.well-known/oauth-authorization-server/auth` and `/.well-known/openid-configuration/auth`, with the sample's
   `samples/notes-api/Caddyfile` as the example.
9. **Connect the MCP Inspector.** Start the notes stack, run the Inspector, point it at `http://localhost:8088/mcp`, sign in on the
   consent screen at `http://localhost:8088/connect-agent`, approve, call `list_notes`. Write the steps without an Inspector version:
   the version is recorded only in this plan's "Results of the final task" and in the release notes (Task 22 Step 8).
10. **When the agent sees `invalid_client`.** A dynamically registered client that is never used is pruned (residual risk 92). The person
    sees `invalid_client` on the consent screen; the agent must register again.
11. **Endpoints.** A table of all 14 endpoints of `McpDocsTests.Endpoints`, written exactly as `METHOD /path` in backticks, with one line
    each on who calls it.

- [ ] **Step 8: `docs/operations/mcp.md`**

CRLF, modeled on `docs/operations/api-keys.md`. Title `# Agents and MCP servers`. Sections:

1. **Turn it on.** The manifest block `mcp` with `enabled`, `self_registration`, `dynamic_registration` (defaults as the spec says), and
   the two configuration keys `Auth:Mcp:Resources` (`AUTH_MCP_RESOURCE`) and `Auth:App:FrontendUrls:AgentConsent`
   (`AUTH_FRONTEND_AGENT_CONSENT_URL`). The feature exists only when both halves are complete; a broken key turns it off and
   `/auth/health` says `Degraded` (the health entry `mcp` names the key in the log).
2. **The proxy routes.** The same four routes as the integration guide, with a Caddy example.
3. **The rate limits.** `Auth:RateLimit:Register:PermitPerMinute` (10 per minute per address by default) and the policies the other OAuth
   paths share.
4. **The clients.** `add-client --name <name> --redirect-uri <uri>` (repeatable; prints the client id), `list-clients [--blocked]`,
   `block-client --client <id>` or `--host <host>`, `unblock-client` with the same options. Each as a `docker compose run --rm -T
   --no-deps auth admin ...` line.
5. **What blocking and revoking bound.** Blocking a client or revoking a grant stops refresh at once; an access token already issued works
   at a backend that checks it locally for up to 10 minutes (residual risk 90). Loopback hosts cannot be blocked (residual risk 95).
6. **The audit trail.** The six kinds `agent_client.added`, `agent_client.blocked`, `agent_client.unblocked`, `agent.consent_granted`,
   `agent.consent_denied`, `agent.grant_revoked`, with what each records (actor, client, grant, reason).

- [ ] **Step 9: The angular and FastAPI sections**

`docs/integration/angular.md` (CRLF): a section `## Agent consent screen (spec 0023)`, after `## API keys (spec 0021)` and before
`## The limits and an outage (spec 0008)`. It covers: the route `/connect-agent` and the consent URL setting; the calls
`GET /auth/oauth/requests/{handle}`, `POST /auth/oauth/requests/{handle}/approve` (`{"org_id","permissions"}`, answers `redirect_to`,
which the page loads only when it starts with the issuer's authorize address) and `POST /auth/oauth/requests/{handle}/deny`; the
binding cookie `auth_ar_<label>` (the page must be served on the issuer's origin, so the browser sends it); the confirmation window and
`confirmation_required`; `request_not_yours`; the provider-only confirmation that keeps the handle in `sessionStorage` under
`notes-web.agent-request`; what the screen must show (the client name as plain text with "unverified" when it is not verified, the
redirect host, the local warning, the resource, the company picker, the permissions); the error texts for `?error=<code>`; and the
agents screen with `GET /auth/account/agents` and `DELETE /auth/account/agents/{id}`.

`docs/integration/python-fastapi.md` (CRLF): a section `## Agent callers (spec 0023)`, before `## Check that it works`. It covers:
`python-v0.3.0` in the install line; `current_agent` (agents only); `require_permission(..., allow_agents=True)` and
`caller(allow_keys=..., allow_agents=...)`; why `current_caller` takes no such parameter (FastAPI would read it from the query string);
`kind="agent"`, `client_id` and `grant_id` on the principal; `protected_resource_metadata` and `bearer_challenge` with one example each,
as the notes sample's `/mcp` uses them; and the pointer to `docs/integration/mcp.md`.

- [ ] **Step 10: Run the document checks**

Run: the build line; `dotnet test --project tests/Auth.IntegrationTests --no-build --filter-class "*McpDocsTests" --max-threads 2`;
the same with `"*ApiKeyDocsTests"`; `python scripts/check-docs.py`.
Expected: 7 of 7 and every `ApiKeyDocsTests` case green; `check-docs.py` exits 0. A `check-docs.py` refusal names the span and the file:
fix the document, not the checker.

- [ ] **Step 11: Write `scripts/e2e-mcp.sh`**

LF; after writing, `git update-index --chmod=+x scripts/e2e-mcp.sh` is the orchestrator's (it changes the index): note it in the hand-back.
The helpers from `fail` to `sql` are those of `scripts/e2e-api-keys.sh`, with `python3` replaced by `"$PY"`. The script never prints a
token, a code, a verifier, a handle, a ticket, a cookie value or a password.

```bash
#!/usr/bin/env bash
# Real-network end-to-end check of spec 0023 (MCP authorization) on the stack of scripts/e2e-notes.sh: Auth-Core, PostgreSQL,
# Mailpit, the notes service with its /mcp, Caddy and the fake OpenID provider. Everything goes through the proxy at
# http://localhost:8088, as an MCP client and a browser would. The stack's configuration names that address (the issuer
# http://localhost:8088/auth, the resource http://localhost:8088/mcp, the consent URL http://localhost:8088/connect-agent), so it is
# fixed here.
#
# This script STARTS the stack itself (docker compose up -d --build) and leaves it running. What it checks, in order
# (SEED = the development seed user, the admin of the development company; the agent is this script):
#   1. The stack is up.
#   2. Discovery: /mcp without a token is 401 with the exact challenge; the protected resource metadata names the resource and the
#      issuer; the server metadata answers at its three addresses with the same issuer, the registration endpoint and S256.
#   3. SEED signs in (the confirmation window of spec 0012 opens) and adds a note.
#   4. A dynamic registration of a native client with a loopback redirect URI: 201, a 24-character id, auth method none.
#   5. Consent: authorize answers 302 to the consent URL with a handle and sets the request's binding cookie; the consent GET shows
#      the client and the resource; with the window ended, approve is 403 confirmation_required; after /auth/account/confirm it is
#      200 with redirect_to; loading redirect_to answers 302 to the redirect URI with code, state and iss.
#   6. The code is exchanged: 200, Bearer, 600 seconds, the scope, no-store, no cookie; the token's aud is the resource, it names the
#      client and the grant and carries no session claim.
#   7. MCP: server/discover names 2026-07-28 first and the tools capability; tools/call list_notes returns SEED's note.
#   8. A request to /mcp with Origin: http://evil.example is 403 forbidden_origin.
#   9. The agent token is the package's 401 at /api/notes; SEED's own token is 401 with the challenge at /mcp.
#  10. Without PKCE, and with an unregistered redirect URI, authorize ends at the consent URL with error=invalid_request and
#      error=invalid_redirect_uri, and never at the client.
#  11. The grant refreshes; SEED disconnects it (DELETE /auth/account/agents/<id>, 204); the next refresh is invalid_grant; the audit
#      row agent.grant_revoked names the grant with reason person.
#  12. A second consent for the same company and client: the first grant still refreshes until the new code is redeemed, then is
#      invalid_grant, and its agent.grant_revoked row says replaced.
#  13. `docker compose logs` of auth and notes-api hold no access token, refresh token, code or verifier of the run.
#
# Full sequence, from the repo root (a clean stack, as for scripts/e2e-notes.sh):
#   cp .env.example .env                  # then set real local values (git-ignored)
#   scripts/dev-keys.sh                   # dev signing/encryption keys into .secrets/ (git-ignored)
#   export COMPOSE_PROJECT_NAME=auth-core-notes
#   docker compose -f deploy/docker-compose.yml -f samples/notes-api/compose.yml -f tests/Auth.FakeOidc/compose.yml --env-file .env down -v
#   scripts/e2e-mcp.sh
#   docker compose -f deploy/docker-compose.yml -f samples/notes-api/compose.yml -f tests/Auth.FakeOidc/compose.yml --env-file .env down -v
#
# Reads AUTH_DEV_SEED_EMAIL, AUTH_DEV_SEED_PASSWORD, NOTES_DB_PASSWORD and AUTH_API_KEYS_VERIFIER_SECRET from the repo-root .env
# (parsed, never sourced). Needs: curl, Python 3 (standard library only; E2E_PYTHON names the interpreter, default python3), docker
# compose, and host ports 8088, 8080, 8025 and 8099 free. Takes about two minutes after the images are built. Exits non-zero on the
# first failure; prints "PASS <step>" per step.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
BASE_URL="http://localhost:8088"
ISSUER="$BASE_URL/auth"
RESOURCE="$BASE_URL/mcp"
CONSENT_URL="$BASE_URL/connect-agent"
METADATA_URL="$BASE_URL/.well-known/oauth-protected-resource/mcp"
REDIRECT="http://127.0.0.1:33418/callback"
VERSION="2026-07-28"
CHALLENGE="Bearer resource_metadata=\"$METADATA_URL\", scope=\"notes:read\""
PY="${E2E_PYTHON:-python3}"
export E2E_ISSUER="$ISSUER" E2E_RESOURCE="$RESOURCE" E2E_REDIRECT="$REDIRECT"
# deploy/docker-compose.yml names the project "auth-core", which every other stack of the clone uses; run apart from them
export COMPOSE_PROJECT_NAME="${COMPOSE_PROJECT_NAME:-auth-core-notes}"
[[ "$COMPOSE_PROJECT_NAME" != "auth-core" ]] || { echo "FAIL COMPOSE_PROJECT_NAME=auth-core is the development stack; use another name" >&2; exit 1; }
compose=(docker compose -f "$root/deploy/docker-compose.yml" -f "$root/samples/notes-api/compose.yml" -f "$root/tests/Auth.FakeOidc/compose.yml"
  --env-file "$root/.env")

tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
: > "$tmp/secrets.txt"   # every token, code, verifier, request handle and approval ticket of the run, one per line (grep -F -f reads it)

fail() { echo "FAIL $*" >&2; exit 1; }
pass() { echo "PASS $*"; }

env_get() { # read KEY from .env without executing it; strips one pair of surrounding quotes
  local line
  line="$(grep -E "^$1=" "$root/.env" | tail -n1 || true)"
  line="${line#*=}"
  line="${line%$'\r'}"
  if [[ "$line" =~ ^\"(.*)\"$ || "$line" =~ ^\'(.*)\'$ ]]; then line="${BASH_REMATCH[1]}"; fi
  printf '%s' "$line"
}

[[ -f "$root/.env" ]] || fail "missing $root/.env (copy .env.example and set local values)"
SEED_EMAIL="$(env_get AUTH_DEV_SEED_EMAIL)"
SEED_PASSWORD="$(env_get AUTH_DEV_SEED_PASSWORD)"
[[ -n "$SEED_EMAIL" && -n "$SEED_PASSWORD" ]] || fail "AUTH_DEV_SEED_EMAIL / AUTH_DEV_SEED_PASSWORD not set in .env"
[[ -n "$(env_get NOTES_DB_PASSWORD)" ]] || fail "NOTES_DB_PASSWORD not set in .env (see .env.example)"
[[ -n "$(env_get AUTH_API_KEYS_VERIFIER_SECRET)" ]] || fail "AUTH_API_KEYS_VERIFIER_SECRET not set in .env (copy the line from .env.example)"

run="$RANDOM$RANDOM"
export E2E_SEED_EMAIL="$SEED_EMAIL" E2E_SEED_PASSWORD="$SEED_PASSWORD" E2E_NOTE_TEXT="note for the agent, run $run"

wait_ok() { # wait_ok <url> <seconds>: waits until the URL answers 200, for <seconds> by the clock (plus one last try)
  local deadline=$((SECONDS + $2))
  while (( SECONDS < deadline )); do
    if [[ "$(curl -s -o /dev/null --max-time 3 -w '%{http_code}' "$1" || true)" == "200" ]]; then
      return 0
    fi
    sleep 1
  done
  [[ "$(curl -s -o /dev/null --max-time 3 -w '%{http_code}' "$1" || true)" == "200" ]]
}

# call_url <method> <url> [body-file] [header-file...] -> sets HTTP_CODE and BODY; response headers in $tmp/hdr
call_url() {
  local args=(-sS --max-time 20 -o "$tmp/body" -D "$tmp/hdr" -w '%{http_code}' -X "$1" "$2") file
  if [[ -n "${3:-}" ]]; then args+=(-H 'Content-Type: application/json' --data-binary "@$3"); fi
  for file in "${@:4}"; do args+=(-H "@$file"); done
  HTTP_CODE="$(curl "${args[@]}")"
  BODY="$(cat "$tmp/body")"
}

call() { call_url "$1" "$BASE_URL$2" "${@:3}"; }  # call <method> <path> [body-file] [header-file...], through the proxy

# form_call <path> <body-file>: POST of a form-encoded body through the proxy, as an OAuth client sends it; sets HTTP_CODE and BODY
form_call() {
  HTTP_CODE="$(curl -sS --max-time 20 -o "$tmp/body" -D "$tmp/hdr" -w '%{http_code}' -X POST \
    -H 'Content-Type: application/x-www-form-urlencoded' --data-binary "@$2" "$BASE_URL$1")"
  BODY="$(cat "$tmp/body")"
}

header() { # value of a response header of the last response, CR stripped (empty when absent)
  { grep -i "^$1:" "$tmp/hdr" || true; } | head -n1 | cut -d: -f2- | tr -d '\r' | sed 's/^ *//'
}

# A Windows python ends its lines with CR LF: the helpers below that print a value strip the CR.
# val <python-expression-of-d>: evaluates it against the JSON of $BODY. The expression is the script's own text: a value that came
# from the service under test is never put into it, it is read from os.environ.
val() { "$PY" -c 'import json,os,sys; d=json.load(sys.stdin); print(eval(sys.argv[1]))' "$1" <<< "$BODY" | tr -d '\r'; }

json_body() { # json_body <file> <python-expression>: writes the JSON of the expression, which may read os.environ
  "$PY" -c 'import json,os,sys; print(json.dumps(eval(sys.argv[1])))' "$2" > "$1"
}

form_body() { # form_body <file> <python-expression of a dict>: writes it form-encoded; the values may read os.environ
  "$PY" -c 'import os,sys,urllib.parse; sys.stdout.write(urllib.parse.urlencode(eval(sys.argv[1])))' "$2" > "$1"
}

UUID_PATTERN='^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'
uuid_or_fail() { # uuid_or_fail <what> <value>: a value of the service is used further on only when it is a UUID
  [[ "$2" =~ $UUID_PATTERN ]] || fail "$1 is not a UUID"
}

# jwt_payload <auth-header-file>: the payload of the bearer token in the file, as JSON (the token is never printed)
jwt_payload() {
  "$PY" -c '
import base64, json, sys
token = sys.stdin.read().split("Bearer ", 1)[1].strip().split(".")[1]
print(json.dumps(json.loads(base64.urlsafe_b64decode(token + "=" * (-len(token) % 4)))))
' < "$1" | tr -d '\r'
}

expect_status() { # expect_status <what> <code> [exact-body]
  [[ "$HTTP_CODE" == "$2" ]] || fail "$1: HTTP $HTTP_CODE, expected $2"
  if [[ $# -ge 3 ]]; then [[ "$BODY" == "$3" ]] || fail "$1: unexpected body"; fi
}

expect_eq() { [[ "$2" == "$3" ]] || fail "$1: got '$2', expected '$3'"; }

expect_unauthorized() { # a 401 of the package: an empty body and WWW-Authenticate: Bearer
  [[ "$HTTP_CODE" == "401" ]] || fail "$1: HTTP $HTTP_CODE, expected 401"
  [[ -z "$BODY" ]] || fail "$1: the body of a 401 must be empty"
  [[ "$(header www-authenticate)" == "Bearer" ]] || fail "$1: WWW-Authenticate must be Bearer"
}

expect_oauth_error() { # expect_oauth_error <what> <code> <error>: an OAuth error answer (the body may also hold error_description)
  [[ "$HTTP_CODE" == "$2" ]] || fail "$1: HTTP $HTTP_CODE, expected $2"
  expect_eq "$1" "$(val 'd["error"]')" "$3"
}

# login <name> <email-env> <password-env>: logs in, keeps the bearer header in $tmp/<name>.auth and the session cookie (auth_rt, of
# Path=/auth) as a header file in $tmp/<name>.cookie
login() {
  json_body "$tmp/$1.login" "{'email': os.environ['$2'], 'password': os.environ['$3']}"
  call POST /auth/login "$tmp/$1.login"
  expect_status "login of $1" 200
  local access pair
  access="$(val 'd["access_token"]')" || fail "the response for $1 holds no access_token"
  [[ -n "$access" ]] || fail "the access_token for $1 is empty"
  printf 'Authorization: Bearer %s\n' "$access" > "$tmp/$1.auth"
  pair="$({ grep -i '^set-cookie:[[:space:]]*auth_rt=[^;]' "$tmp/hdr" || true; } | head -n1 | tr -d '\r' | cut -d: -f2- | sed 's/^ *//' | cut -d';' -f1)"
  [[ -n "$pair" ]] || fail "the login of $1 set no auth_rt cookie"
  printf 'Cookie: %s\n' "$pair" > "$tmp/$1.cookie"
}

# sql <statement>: runs it in Auth-Core's database; prints the rows only (unaligned, space-separated), CR stripped
sql() { "${compose[@]}" exec -T postgres psql -q -U auth -d auth -tA -F ' ' -c "$1" | tr -d '\r'; }

# --- the agent's side ------------------------------------------------------------------------------------------------

pkce() { # pkce: sets VERIFIER and CHALLENGE_S256 to a fresh pair; the verifier is kept for the log scan
  read -r VERIFIER CHALLENGE_S256 < <("$PY" -c '
import base64, hashlib, secrets
verifier = secrets.token_urlsafe(48)
print(verifier, base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).rstrip(b"=").decode())
' | tr -d '\r')
  printf '%s\n' "$VERIFIER" >> "$tmp/secrets.txt"
}

# authorize_url <python-expression of a dict>: prints $ISSUER/oauth/authorize?<the dict, form-encoded>
authorize_url() {
  "$PY" -c 'import os,sys,urllib.parse; print(os.environ["E2E_ISSUER"] + "/oauth/authorize?" + urllib.parse.urlencode(eval(sys.argv[1])))' "$1" | tr -d '\r'
}

# authorize <url> [header-file...]: loads the URL as the person's browser does; sets LOCATION, and BINDING to the
# "auth_ar_<label>=<value>" pair of the binding cookie the answer sets (empty when it sets none)
authorize() {
  call_url GET "$1" "" "${@:2}"
  LOCATION="$(header location)"
  BINDING="$({ grep -iE '^set-cookie:[[:space:]]*auth_ar_[a-z0-9]{8}=[^;]' "$tmp/hdr" || true; } | head -n1 | tr -d '\r' | cut -d: -f2- | sed 's/^ *//' | cut -d';' -f1)"
}

location_param() { # location_param <name>: the value of a query parameter of LOCATION (empty when absent)
  E2E_LOCATION="$LOCATION" "$PY" -c '
import os, sys, urllib.parse
print(urllib.parse.parse_qs(urllib.parse.urlsplit(os.environ["E2E_LOCATION"]).query).get(sys.argv[1], [""])[0])
' "$1" | tr -d '\r'
}

consent_headers() { # consent_headers: $tmp/consent.hdr, the Cookie line of the consent page's calls: SEED's auth_rt and the binding cookie
  printf 'Cookie: %s; %s\n' "$(sed 's/^Cookie: //' "$tmp/seed.cookie" | tr -d '\r')" "$BINDING" > "$tmp/consent.hdr"
}

confirm_seed() { # confirm_seed: opens SEED's confirmation window with the password (spec 0012)
  json_body "$tmp/confirm.json" "{'password': os.environ['E2E_SEED_PASSWORD']}"
  call POST /auth/account/confirm "$tmp/confirm.json" "$tmp/seed.auth" "$tmp/seed.cookie"
  expect_status "confirm of SEED" 204
}

# start_consent <what>: a fresh PKCE pair and state, authorize, the consent GET; sets HANDLE, BINDING, ORG, STATE and the exported
# E2E_VERIFIER
start_consent() {
  pkce
  export E2E_VERIFIER="$VERIFIER" E2E_CHALLENGE="$CHALLENGE_S256"
  STATE="state-$1-$run"
  export E2E_STATE="$STATE"
  authorize "$(authorize_url "{'response_type': 'code', 'client_id': os.environ['E2E_CLIENT'], 'redirect_uri': os.environ['E2E_REDIRECT'],
    'code_challenge': os.environ['E2E_CHALLENGE'], 'code_challenge_method': 'S256', 'state': os.environ['E2E_STATE'],
    'resource': os.environ['E2E_RESOURCE'], 'scope': 'notes:read'}")"
  expect_status "$1: authorize" 302
  [[ "$LOCATION" =~ ^http://localhost:8088/connect-agent\?request=[A-Za-z0-9_-]{43}$ ]] || fail "$1: authorize did not answer the consent URL with a handle"
  HANDLE="${LOCATION##*request=}"
  printf '%s\n' "$HANDLE" >> "$tmp/secrets.txt"   # the spec: the handle is never logged
  [[ -n "$BINDING" ]] || fail "$1: authorize set no auth_ar_ binding cookie"
  consent_headers
  call GET "/auth/oauth/requests/$HANDLE" "" "$tmp/seed.auth" "$tmp/consent.hdr"
  expect_status "$1: consent GET" 200
  expect_eq "$1: the request's client" "$(val 'd["client"]["id"]')" "$E2E_CLIENT"
  expect_eq "$1: the request's resource" "$(val 'd["resource"]')" "$RESOURCE"
  expect_eq "$1: the client is local" "$(val 'd["client"]["local"]')" "True"
  ORG="$(val '[c["org_id"] for c in d["companies"] if c["current"]][0]')"
  uuid_or_fail "$1: the current company" "$ORG"
  export E2E_ORG="$ORG"
}

approve() { # approve <what> <expected-status>: POST approve for HANDLE with notes:read in ORG; sets REDIRECT_TO on 200
  json_body "$tmp/approve.json" "{'org_id': os.environ['E2E_ORG'], 'permissions': ['notes:read']}"
  call POST "/auth/oauth/requests/$HANDLE/approve" "$tmp/approve.json" "$tmp/seed.auth" "$tmp/consent.hdr"
  [[ "$HTTP_CODE" == "$2" ]] || fail "$1: approve answered HTTP $HTTP_CODE, expected $2"
  if [[ "$2" == "200" ]]; then
    REDIRECT_TO="$(val 'd["redirect_to"]')"
    [[ "$REDIRECT_TO" == "$ISSUER/oauth/authorize?"* ]] || fail "$1: redirect_to is not the issuer's authorize address"
    local ticket
    ticket="$(E2E_URL="$REDIRECT_TO" "$PY" -c 'import os,urllib.parse; print(urllib.parse.parse_qs(urllib.parse.urlsplit(os.environ["E2E_URL"]).query)["approval"][0])' | tr -d '\r')"
    [[ -n "$ticket" ]] || fail "$1: redirect_to has no approval ticket"
    printf '%s\n' "$ticket" >> "$tmp/secrets.txt"
  fi
}

finish_consent() { # finish_consent <what>: loads redirect_to with the binding cookie; checks the answer at the redirect URI; sets CODE
  printf 'Cookie: %s\n' "$BINDING" > "$tmp/binding.hdr"
  authorize "$REDIRECT_TO" "$tmp/binding.hdr"
  expect_status "$1: redirect_to" 302
  [[ "$LOCATION" == "$REDIRECT?"* ]] || fail "$1: redirect_to did not answer the client's redirect URI"
  expect_eq "$1: state" "$(location_param state)" "$STATE"
  expect_eq "$1: iss" "$(location_param iss)" "$ISSUER"
  CODE="$(location_param code)"
  [[ -n "$CODE" ]] || fail "$1: no code at the redirect URI"
  printf '%s\n' "$CODE" >> "$tmp/secrets.txt"
}

keep_tokens() { # keep_tokens <name>: from a 200 of the token endpoint, $tmp/<name>.agent (the bearer header) and E2E_REFRESH_<name>
  local access refresh
  access="$(val 'd["access_token"]')"
  refresh="$(val 'd["refresh_token"]')"
  [[ -n "$access" && -n "$refresh" ]] || fail "$1: the token answer lacks a token"
  printf 'Authorization: Bearer %s\n' "$access" > "$tmp/$1.agent"
  printf '%s\n%s\n' "$access" "$refresh" >> "$tmp/secrets.txt"
  export "E2E_REFRESH_$1=$refresh"
}

redeem() { # redeem <name>: exchanges CODE with E2E_VERIFIER; checks the answer's shape; keeps the tokens as <name>
  export E2E_CODE="$CODE"
  form_body "$tmp/redeem.form" "{'grant_type': 'authorization_code', 'code': os.environ['E2E_CODE'],
    'code_verifier': os.environ['E2E_VERIFIER'], 'redirect_uri': os.environ['E2E_REDIRECT'], 'client_id': os.environ['E2E_CLIENT'],
    'resource': os.environ['E2E_RESOURCE']}"
  form_call /auth/oauth/token "$tmp/redeem.form"
  expect_status "$1: code exchange" 200
  expect_eq "$1: token_type" "$(val 'd["token_type"]')" "Bearer"
  expect_eq "$1: expires_in" "$(val 'd["expires_in"]')" "600"
  expect_eq "$1: scope" "$(val 'd["scope"]')" "notes:read"
  expect_eq "$1: the answer's fields" "$(val 'sorted(d)')" "['access_token', 'expires_in', 'refresh_token', 'scope', 'token_type']"
  [[ "$(header cache-control)" == *no-store* ]] || fail "$1: the token answer is not no-store"
  [[ -z "$(header set-cookie)" ]] || fail "$1: the token answer sets a cookie"
  keep_tokens "$1"
}

refresh() { # refresh <name>: POST refresh_token with E2E_REFRESH_<name>; leaves the answer in HTTP_CODE and BODY
  form_body "$tmp/refresh.form" "{'grant_type': 'refresh_token', 'refresh_token': os.environ['E2E_REFRESH_$1'],
    'client_id': os.environ['E2E_CLIENT']}"
  form_call /auth/oauth/token "$tmp/refresh.form"
}

# mcp <method> <tool-name|""> <params-python-expression> [header-file...]: POST /mcp as an MCP client of revision 2026-07-28
mcp() {
  json_body "$tmp/mcp.json" "{'jsonrpc': '2.0', 'id': 1, 'method': '$1',
    'params': {**($3), '_meta': {'io.modelcontextprotocol/protocolVersion': '$VERSION'}}}"
  {
    printf 'MCP-Protocol-Version: %s\n' "$VERSION"
    printf 'Mcp-Method: %s\n' "$1"
    if [[ -n "$2" ]]; then printf 'Mcp-Name: %s\n' "$2"; fi
  } > "$tmp/mcp.hdr"
  call POST /mcp "$tmp/mcp.json" "$tmp/mcp.hdr" "${@:4}"
}

grant_of() { # grant_of <name>: the grant_id claim of <name>'s access token, checked to be a UUID
  local grant
  grant="$(jwt_payload "$tmp/$1.agent" | "$PY" -c 'import json,sys; print(json.load(sys.stdin)["grant_id"])' | tr -d '\r')"
  uuid_or_fail "$1: grant_id" "$grant"
  printf '%s' "$grant"
}

revoked_reason() { # revoked_reason <grant-id>: the reason of the grant's agent.grant_revoked rows (one line each)
  sql "select details->>'reason' from audit_events where kind = 'agent.grant_revoked' and details->>'grant_id' = '$1'"
}

# --- 1 ---------------------------------------------------------------------------------------------------------------
"${compose[@]}" up -d --build
wait_ok "$BASE_URL/auth/health" 120 || fail "Auth-Core is not healthy through the proxy"
wait_ok "$BASE_URL/api/health" 60 || fail "the notes service is not healthy through the proxy"
call GET /auth/health
expect_status "health" 200 "Healthy"
pass "1 the stack is up"

# --- 2 ---------------------------------------------------------------------------------------------------------------
mcp tools/list "" "{}"
expect_status "/mcp without a token" 401 ""
expect_eq "the challenge" "$(header www-authenticate)" "$CHALLENGE"
call_url GET "$METADATA_URL"
expect_status "protected resource metadata" 200
expect_eq "its resource" "$(val 'd["resource"]')" "$RESOURCE"
expect_eq "its authorization servers" "$(val 'd["authorization_servers"]')" "['$ISSUER']"
for address in /.well-known/oauth-authorization-server/auth /.well-known/openid-configuration/auth /auth/.well-known/openid-configuration; do
  call GET "$address"
  expect_status "server metadata at $address" 200
  expect_eq "issuer at $address" "$(val 'd["issuer"]')" "$ISSUER"
  expect_eq "registration_endpoint at $address" "$(val 'd["registration_endpoint"]')" "$ISSUER/oauth/register"
  expect_eq "authorization_endpoint at $address" "$(val 'd["authorization_endpoint"]')" "$ISSUER/oauth/authorize"
  expect_eq "token_endpoint at $address" "$(val 'd["token_endpoint"]')" "$ISSUER/oauth/token"
  expect_eq "PKCE methods at $address" "$(val 'd["code_challenge_methods_supported"]')" "['S256']"
done
pass "2 discovery: the challenge, the resource metadata, the server metadata at three addresses"

# --- 3 ---------------------------------------------------------------------------------------------------------------
login seed E2E_SEED_EMAIL E2E_SEED_PASSWORD
json_body "$tmp/note.json" "{'text': os.environ['E2E_NOTE_TEXT']}"
call POST /api/notes "$tmp/note.json" "$tmp/seed.auth"
expect_status "SEED adds a note" 201
pass "3 SEED signed in and added a note"

# --- 4 ---------------------------------------------------------------------------------------------------------------
json_body "$tmp/register.json" "{'client_name': 'e2e agent $run', 'redirect_uris': [os.environ['E2E_REDIRECT']], 'application_type': 'native'}"
call POST /auth/oauth/register "$tmp/register.json"
expect_status "registration" 201
E2E_CLIENT="$(val 'd["client_id"]')"
[[ "$E2E_CLIENT" =~ ^[a-z0-9]{24}$ ]] || fail "the client id is not 24 characters of a-z0-9"
export E2E_CLIENT
expect_eq "token_endpoint_auth_method" "$(val 'd["token_endpoint_auth_method"]')" "none"
pass "4 a dynamic registration"

# --- 5 ---------------------------------------------------------------------------------------------------------------
start_consent first
call POST /auth/testing/end-confirmation "" "$tmp/seed.auth" "$tmp/seed.cookie"
expect_status "end of the confirmation window" 204
approve "first, outside the window" 403
expect_eq "approve outside the window" "$(val 'd["error"]')" "confirmation_required"
confirm_seed
approve "first" 200
finish_consent first
pass "5 consent: authorize, the consent GET, confirmation_required, confirm, approve, the code at the redirect URI"

# --- 6 ---------------------------------------------------------------------------------------------------------------
redeem g1
claims="$(jwt_payload "$tmp/g1.agent")"
expect_eq "the token's audience" "$(BODY="$claims" val 'd["aud"] if isinstance(d["aud"], str) else d["aud"][0]')" "$RESOURCE"
expect_eq "the token's audiences" "$(BODY="$claims" val '[d["aud"]] if isinstance(d["aud"], str) else d["aud"]')" "['$RESOURCE']"
expect_eq "the token's client" "$(BODY="$claims" val 'd["client_id"]')" "$E2E_CLIENT"
expect_eq "no session claim" "$(BODY="$claims" val '[k for k in d if k.startswith("session_")]')" "[]"
GRANT1="$(grant_of g1)"
pass "6 the code exchange: the answer's shape and the token's claims"

# --- 7 ---------------------------------------------------------------------------------------------------------------
mcp server/discover "" "{}" "$tmp/g1.agent"
expect_status "server/discover" 200
expect_eq "the first supported version" "$(val 'd["result"]["supportedVersions"][0]')" "$VERSION"
expect_eq "the tools capability" "$(val '"tools" in d["result"]["capabilities"]')" "True"
mcp tools/call list_notes "{'name': 'list_notes', 'arguments': {}}" "$tmp/g1.agent"
expect_status "tools/call list_notes" 200
expect_eq "SEED's note through the agent" "$(val 'os.environ["E2E_NOTE_TEXT"] in [n["text"] for n in d["result"]["structuredContent"]["notes"]]')" "True"
pass "7 MCP: server/discover and list_notes with the agent's token"

# --- 8 ---------------------------------------------------------------------------------------------------------------
printf 'Origin: http://evil.example\n' > "$tmp/evil.hdr"
mcp tools/list "" "{}" "$tmp/g1.agent" "$tmp/evil.hdr"
expect_status "a foreign Origin" 403 '{"error":"forbidden_origin"}'
[[ -z "$(header access-control-allow-origin)" ]] || fail "a foreign Origin got CORS headers"
pass "8 a foreign Origin is refused"

# --- 9 ---------------------------------------------------------------------------------------------------------------
call GET /api/notes "" "$tmp/g1.agent"
expect_unauthorized "the agent's token at /api/notes"
mcp tools/list "" "{}" "$tmp/seed.auth"
expect_status "SEED's token at /mcp" 401
expect_eq "the challenge for SEED's token" "$(header www-authenticate)" "$CHALLENGE"
pass "9 audiences: the agent's token is refused at /api, the person's at /mcp"

# --- 10 --------------------------------------------------------------------------------------------------------------
pkce
export E2E_CHALLENGE="$CHALLENGE_S256"
authorize "$(authorize_url "{'response_type': 'code', 'client_id': os.environ['E2E_CLIENT'], 'redirect_uri': os.environ['E2E_REDIRECT'],
  'state': 'no-pkce', 'resource': os.environ['E2E_RESOURCE']}")"
expect_status "authorize without PKCE" 302
[[ "$LOCATION" == "$CONSENT_URL?"* ]] || fail "authorize without PKCE did not end at the consent URL"
expect_eq "the error without PKCE" "$(location_param error)" "invalid_request"
authorize "$(authorize_url "{'response_type': 'code', 'client_id': os.environ['E2E_CLIENT'], 'redirect_uri': 'http://127.0.0.1:33418/other',
  'code_challenge': os.environ['E2E_CHALLENGE'], 'code_challenge_method': 'S256', 'state': 'wrong-redirect',
  'resource': os.environ['E2E_RESOURCE']}")"
expect_status "authorize with an unregistered redirect URI" 302
[[ "$LOCATION" == "$CONSENT_URL?"* ]] || fail "an unregistered redirect URI did not end at the consent URL"
expect_eq "the error for an unregistered redirect URI" "$(location_param error)" "invalid_redirect_uri"
pass "10 broken requests end at the consent URL, never at the client"

# --- 11 --------------------------------------------------------------------------------------------------------------
refresh g1
expect_status "refresh of g1" 200
keep_tokens g1
call GET /auth/account/agents "" "$tmp/seed.auth"
expect_status "SEED's agent list" 200
expect_eq "g1 in SEED's list" "$(val '[a["id"] for a in d["agents"] if a["client"]["id"] == os.environ["E2E_CLIENT"]]')" "['$GRANT1']"
call DELETE "/auth/account/agents/$GRANT1" "" "$tmp/seed.auth"
expect_status "SEED disconnects g1" 204
refresh g1
expect_oauth_error "refresh of g1 after the disconnect" 400 invalid_grant
expect_eq "the audit row of g1" "$(revoked_reason "$GRANT1")" "person"
pass "11 refresh, disconnect, refresh refused; agent.grant_revoked with reason person"

# --- 12 --------------------------------------------------------------------------------------------------------------
confirm_seed
start_consent second
approve "second" 200
finish_consent second
redeem g2
GRANT2="$(grant_of g2)"
start_consent third
approve "third" 200
finish_consent third
refresh g2
expect_status "refresh of g2 before the new code is redeemed" 200
keep_tokens g2
redeem g3
refresh g2
expect_oauth_error "refresh of g2 after the new code is redeemed" 400 invalid_grant
expect_eq "the audit row of g2" "$(revoked_reason "$GRANT2")" "replaced"
pass "12 a new consent replaces the grant only when its code is redeemed"

# --- 13 --------------------------------------------------------------------------------------------------------------
"${compose[@]}" logs --no-color auth notes-api > "$tmp/logs.txt" || fail "docker compose logs failed"
# The scan proves something only if the logs are there and cover this run: the host's start line, uvicorn's start line, and the
# Information line of this run's registration (Decision 18), which names the client id.
[[ -s "$tmp/logs.txt" ]] || fail "the service logs are empty"
grep -F -q "Application started" "$tmp/logs.txt" || fail "the auth log has no start line"
grep -F -q "Application startup complete" "$tmp/logs.txt" || fail "the notes-api log has no start line"
grep -F -q "$E2E_CLIENT" "$tmp/logs.txt" || fail "the auth log does not name this run's client: the logs do not cover the run"
[[ "$(grep -c . "$tmp/secrets.txt")" -ge 5 ]] || fail "the secrets list is too short to mean anything"
# An empty pattern in grep -F -f matches every line: an empty value means a step lost its secret, so say that instead.
! grep -q -x "" "$tmp/secrets.txt" || fail "a value in the secrets list is empty: a step did not capture its token, code or handle"
if grep -F -q -f "$tmp/secrets.txt" "$tmp/logs.txt"; then fail "a token, code, verifier, handle or approval ticket of the run is in the service logs"; fi
pass "13 the logs of auth and notes-api hold no token, code, verifier, handle or approval ticket of the run"

echo "e2e-mcp: all steps passed"
```

Notes for the implementer:
- `BODY="$claims" val ...` works because `val` reads `$BODY` at call time from the environment of that command.
- `revoked_reason` builds SQL from `GRANT1`/`GRANT2` only after `uuid_or_fail` checked them.
- If Task 7's registration answers `200`, or another status, use the status Task 7's tests pin, and say so in the hand-back.
- If the error at the consent URL of step 10 arrives as another parameter than `error`, the spec's "How errors reach the consent URL"
  is the reference; stop and report if the code differs from the spec.

- [ ] **Step 12: Run the script on a clean stack**

Run (Git Bash, worktree root; `.env` and `.secrets/` as for `scripts/e2e-notes.sh`):

```bash
export DOCKER_HOST=npipe://./pipe/dockerDesktopLinuxEngine COMPOSE_PROJECT_NAME=auth-core-notes
c=(docker compose -f deploy/docker-compose.yml -f samples/notes-api/compose.yml -f tests/Auth.FakeOidc/compose.yml --env-file .env)
"${c[@]}" down -v
E2E_PYTHON=python bash scripts/e2e-mcp.sh 2>&1 | tee .superpowers/sprint-ai/0023-e2e-mcp.log
"${c[@]}" down -v
```

Expected: `PASS 1` to `PASS 13` and `e2e-mcp: all steps passed`; exit 0. A `FAIL` line names the step: find the cause in the code under
test or in the script; never re-run to make a failure go away. A failure that passes on a second run is reported with its step name and
the line it printed, not called a flake.

**Teeth:**
- `McpDocsTests.The_threat_model_has_the_agents_section_and_the_residual_risks` goes red when one row of the new section is deleted.
- `McpDocsTests.Check_docs_reads_the_three_new_documents` goes red when `docs/operations/mcp.md` is taken out of `DOCUMENTS`.
- `McpDocsTests.The_fastapi_guide_has_the_agent_callers_section_before_the_check` goes red when the section is moved after
  `## Check that it works`.
- `scripts/e2e-mcp.sh` step 8 fails when `MCP_ALLOWED_ORIGINS` in `samples/notes-api/compose.yml` gains `http://evil.example` (try it,
  then restore the file and rebuild).
- `scripts/e2e-mcp.sh` step 11 fails (`refresh of g1 after the disconnect: HTTP 200`) when the `DELETE` line is commented out (try it,
  then restore).
- `scripts/e2e-mcp.sh` step 13 fails when a secret is in the log: add `printf '%s\n' "$HANDLE" >> "$tmp/logs.txt"` after the
  `logs` line, run, see `FAIL a token, code, verifier, handle or approval ticket of the run is in the service logs`, then remove it. It
  also fails (`the service logs are empty`) when the `logs` line writes to another file.

- [ ] **Step 13: Hand back** (the orchestrator runs `git update-index --chmod=+x scripts/e2e-mcp.sh` and commits
  `feat(mcp): end-to-end script and documents`)

---

### Task 22: Final verification

Criteria 1 and 2 (the whole suite, and the existing flows with the feature on), criterion 31 (both scripts), criterion 32 (the
Inspector, by hand) and the CHANGELOG. This task writes no code: if a check fails, it stops and reports. The only file it changes is
`CHANGELOG.md`, and the plan's results section is filled by the orchestrator.

**Files:**
- Modify: `CHANGELOG.md` (CRLF)
- Test: the whole integration suite, the notes-web checks, both pytest suites, `scripts/check-docs.py`, `scripts/e2e-mcp.sh`,
  `scripts/e2e-web.sh`, the Unicode scan, `scripts/secret-scan.sh`, the line-ending check
- Must not touch: anything else. A fix found here goes back to the task that owns the file, through the orchestrator.

**Interfaces:**
- Consumes: everything of Tasks 1 to 21.
- Produces: a green record for the PR body: suite counts, the log paths, the script outputs.

- [ ] **Step 1: The whole integration suite, in the background, with a kept log**

Run (Git Bash, worktree root, after the setup line):

```bash
dotnet build Auth-Core.slnx -warnaserror -v q -nologo -maxcpucount:2
dotnet test --project tests/Auth.IntegrationTests --no-build --max-threads 2 > .superpowers/sprint-ai/0023-suite.log 2>&1
```

The second command runs about 30 minutes: start it with `run_in_background`, do Steps 3 to 5 meanwhile, and read the log's last 30
lines when it ends. Expected: 0 failed, and the total equal to Task 1's recorded whole-suite total plus the tests Tasks 2 to 21 added
(each hand-back names its count; write the sum in the PR body). A failure in
`test-linux` Npgsql timeouts is a known re-run class only when the log line names that timeout; any other red is reported with its
test name and first assertion line.

- [ ] **Step 2: The existing flows with the feature on (M7)**

After Step 1 ends (the two runs share the database container):

```bash
AUTH_TESTS_MCP=on dotnet test --project tests/Auth.IntegrationTests --no-build --max-threads 2 \
  --filter-class "*Login*" --filter-class "*Refresh*" --filter-class "*Switch*" --filter-class "*Logout*" --filter-class "*Signup*" --filter-class "*Provider*" \
  > .superpowers/sprint-ai/0023-suite-mcp-on.log 2>&1
```

The filters are the same as in Task 1 Step 4, in the `"*X*"` form, so they also take classes such as `UnverifiedLoginTests` and
`SessionCompanyRefreshTests` (`ls tests/Auth.IntegrationTests | grep -E "Login|Refresh|Switch|Logout|Signup|Provider"`: 78 files on
07.12; compare the list with the one in Task 1's hand-back). Expected: 0 failed, and the total equal to Task 1's second total plus the
tests that Tasks 2 to 21 added to classes these filters match (a class whose name has `Login`, `Refresh`, `Switch`, `Logout`, `Signup` or
`Provider`; their hand-backs name them); a `total: 0` summary (the runner's wording depends on the machine's language) is
a failure (a filter matched nothing: fix the filter, not the run).

- [ ] **Step 3: The Python suites and the documents**

```bash
(cd clients/python && python -m pytest -q)
(cd samples/notes-api && python -m pytest -q)
python scripts/check-docs.py
```

Expected: both suites pass (the notes suite with `test_mcp.py`), `check-docs.py` exits 0.

- [ ] **Step 4: The notes-web checks**

```bash
cd samples/notes-web
npm test
npx ng lint
npm run build
npm run check:docs
npx tsc -p e2e/tsconfig.json --noEmit
cd ../..
```

Expected: every command exits 0; `npm test` includes the `connect-agent` and `agents` specs.

- [ ] **Step 5: The scans**

The Unicode scan of Global Constraints over every file the branch changed (`git diff --name-only sprint/ai-integration...HEAD` plus the
working tree); `bash scripts/secret-scan.sh`; the line-ending check of Global Constraints over the same files.
Expected: the Unicode scan prints nothing; the secret scan passes; no `.cs`, `.ts`, `.md` file with a bare LF line, no `.sh`, `.py`,
`.yml`, `.yaml` or `Caddyfile` with a CR.

- [ ] **Step 6: Both end-to-end scripts on a clean stack**

```bash
export DOCKER_HOST=npipe://./pipe/dockerDesktopLinuxEngine COMPOSE_PROJECT_NAME=auth-core-notes
c=(docker compose -f deploy/docker-compose.yml -f samples/notes-api/compose.yml -f tests/Auth.FakeOidc/compose.yml --env-file .env)
"${c[@]}" down -v
E2E_PYTHON=python bash scripts/e2e-mcp.sh > .superpowers/sprint-ai/0023-e2e-mcp.log 2>&1
"${c[@]}" down -v
bash scripts/e2e-web.sh > .superpowers/sprint-ai/0023-e2e-web.log 2>&1
```

Run them one after the other, not in parallel with Step 1 or 2 (they share host ports and Docker). Expected: `e2e-mcp: all steps passed`;
`e2e-web.sh` passes every file in chromium and webkit, `16-agents.spec.ts` included. If `e2e-web.sh` leaves its stack up, take it down the
way the script's header says.

- [ ] **Step 7: The CHANGELOG**

`CHANGELOG.md`: if there is no `## Unreleased` heading, add one above the first `## <version>` heading; if there is one (plan 0022 or
0014 may have added it), add to it. Entries only, no version and no date:

```markdown
### Added

- MCP authorization ([spec 0023](docs/superpowers/specs/0023-mcp-authorization.md), issue #4): with `mcp.enabled` in the manifest and
  `Auth:Mcp:Resources` and `Auth:App:FrontendUrls:AgentConsent` set, an MCP client registers (a metadata document or
  `POST /auth/oauth/register`), the person approves it on the consumer app's consent screen, and the agent gets a token for one MCP server
  and one company. [`docs/integration/mcp.md`](docs/integration/mcp.md), [`docs/operations/mcp.md`](docs/operations/mcp.md),
  [ADR 0006](docs/adr/0006-agent-consent-in-the-consumer-app.md).
- The approval API (`/auth/oauth/requests/{handle}`, `approve`, `deny`) and the agent lists (`/auth/account/agents`, `/auth/org/agents`)
  with disconnect.
- The operator commands `add-client`, `list-clients`, `block-client` and `unblock-client`; six audit kinds (`agent_client.*`,
  `agent.consent_granted`, `agent.consent_denied`, `agent.grant_revoked`).
- Python package 0.3.0 (`python-v0.3.0`): `current_agent`, `caller(allow_keys=..., allow_agents=...)`,
  `require_permission(..., allow_agents=True)`, `protected_resource_metadata` and `bearer_challenge`.
- The notes sample: `/mcp` with `list_notes` and `create_note`, the consent screen `/connect-agent` and the agents screen;
  `scripts/e2e-mcp.sh` and `16-agents.spec.ts`.

### Changed

- With `mcp.enabled` off (the default) the service answers as before, byte for byte; the OpenAPI document does not change.
```

Write the last line only if Step 1's `McpFeatureOffTests` and the OpenAPI snapshot passed. Run `python scripts/check-docs.py` again after
the edit.

- [ ] **Step 8: The MCP Inspector, by hand (criterion 32)**

Not the implementer's step: the orchestrator or the owner runs it once before the release, on the stack of Step 6 left up. Start the
Inspector (`npx @modelcontextprotocol/inspector`; note the version it prints), connect to `http://localhost:8088/mcp` with the transport
"Streamable HTTP", complete the sign-in and consent in the browser, and call `list_notes`. Record the date, the Inspector version and the
result in this plan's section "Results of the final task" (below), and the version in the release notes. The implementer hands back
with this step open.

- [ ] **Step 9: Hand back** (no commit by the implementer; the orchestrator commits `docs(changelog): MCP authorization in Unreleased`)

The hand-back gives: the suite counts of Step 1 and Step 2 with the log paths, the pytest counts, the e2e outputs' last lines, and any
check that did not pass, with its name and first failing line.

**Teeth:** this task adds no test. Its checks have teeth through the tasks that own them; Step 2 differs from Step 1 only by
`AUTH_TESTS_MCP=on`, so a host that ignores the variable shows up as `McpExistingFlowsOnTests` (Task 4) red, not here.

---

## Results of the final task

Filled by the orchestrator after Task 22.

- Integration suite: _not run yet_ (log `.superpowers/sprint-ai/0023-suite.log`)
- Existing flows with `AUTH_TESTS_MCP=on`: _not run yet_
- `scripts/e2e-mcp.sh`: _not run yet_
- `scripts/e2e-web.sh`: _not run yet_
- MCP Inspector (criterion 32): _not run yet_ (date, version, result)
