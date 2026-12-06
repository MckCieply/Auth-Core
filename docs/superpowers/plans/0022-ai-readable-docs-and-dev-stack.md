# AI-readable docs, error answers that link the fix, one-command dev stack: implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:subagent-driven-development (one implementer per task, in the order of the table
> below). Every task is test-first: write the tests of the task, run them and see them fail for the reason given, then write the code. Steps
> use checkbox (`- [ ]`) syntax for tracking.

- **Plan:** 0022
- **Date:** 2026-12-06
- **Author:** Alex
- **Spec:** [0022 AI-readable docs, error answers that link the fix, one-command dev stack](../specs/0022-ai-readable-docs-and-dev-stack.md).
  The spec wins over this plan: where they differ, stop and report.
- **Based on:** `46ef00c` (`sprint/ai-integration`)
- **Acceptance map:** [0022-acceptance-map.md](0022-acceptance-map.md)
- **Branch:** `feat/0022-ai-docs-dev-stack`, one PR into `sprint/ai-integration`
- **Overlap with spec 0023 (MCP authorization, built after this plan):** the OpenAPI snapshot `docs/api/openapi.json` and the
  token-path `docs_url` handler are made here; 0023 regenerates the snapshot with `scripts/openapi-snapshot.sh` and adds its OAuth
  token endpoint outside the nine paths of `DocsUrlResponseHandler`. This plan does not wait for 0023 and names nothing of it.
- **Spec/code mismatches found while planning (each ruling confirmed by the orchestrator 07.12):**
  - **M1.** `UnverifiedLoginTests.Production_host_does_not_seed_the_second_user` sets `Auth:DevSeed:UnverifiedEmail` and
    `UnverifiedPassword` on a Production host. Under G2 that host refuses to start, so the test fails. Spec C3 and criterion 13a name only
    `DevSeedTests` and `BearerValidationTests`. [Ruling: the test is changed, not deleted: it asserts the host refuses to start naming
    `Auth:DevSeed:UnverifiedEmail` and that no user with that address exists. It is a refusal test, which C3 allows. Task 1.]
    (confirmed by the orchestrator 07.12)
  - **M2.** `site/src/content/docs/pricing.mdx` holds raw HTML (`<div class="ac-buy">...</div>`) around a `LinkButton`. A2 lists
    renderers for components only and says an unknown component fails the build. [Ruling: a lowercase tag is HTML, not a component:
    its opening and closing tags are dropped and its children kept. Only a capitalised tag without a renderer fails. Task 11.]
    (confirmed by the orchestrator 07.12)
  - **M3.** Until the first release copy exists, `site/openapi/` is empty: no `0.7.0.json` can be committed in this PR, because the
    prebuild refuses a file whose version is not in `versions.json` (A3) and `0.7.0` enters `versions.json` only with the release heading.
    Criterion 1 (`dist/openapi/0.7.0.json` plus `latest.json`) and criterion 23 hold at the tag, not in this PR. [Ruling: with no file,
    `llms.mjs` writes no `dist/openapi/` and the `## API` section of `llms.txt` is left out; check-llms rule 5 passes with nothing to
    compare. `llms.test.mjs` covers both the empty and the filled case; the morning release proves the filled case on the real build.
    Task 11.] (confirmed by the orchestrator 07.12)
  - **M4.** The spec's Documents section puts the `### Upgrading` sentence under `CHANGELOG.md` 0.7.0; the orchestrator's brief says
    `## Unreleased` with no version header, because 0.7.0 is released once for the sprint in the morning. [Ruling: every entry,
    `### Upgrading` included, goes under `## Unreleased`; the release turns the heading into `## 0.7.0 - <date>`. `OpenApiReleaseCheck`
    passes on `## Unreleased` by design. Task 14.] (confirmed by the orchestrator 07.12)
  - **M5.** `scripts/e2e-notes.sh` uses one `expect_error` helper for answers of Auth-Core (under `/auth/`) and of the notes sample's
    package (under `/api/`). Only Auth-Core's bodies gain `docs_url` (B1); criterion 12 says the notes sample passes unchanged.
    [Ruling: the script gets two helpers, `expect_error` (Auth-Core, with `docs_url`) and `expect_api_error` (the package, unchanged), and
    each call is sorted by its path. Task 8.] (confirmed by the orchestrator 07.12)
  - **M6.** The spec's "To verify" counts about 3 exact-body string pins; the code has 68 lines in 46 files (two greps, see "Checked on this code"; two files are shared by Task 4 and Task 5).
    [Ruling: one test helper, `tests/Auth.IntegrationTests/Infrastructure/ErrorJson.cs`, builds the new body from the code
    (`ErrorJson.Of`, `ErrorJson.WithRetry`, `ErrorJson.WeakPassword`); every pin keeps its assertion and its code and only its expected
    string goes through the helper. Task 4 adds the helper and updates the 62 pins in 44 files written by the HTTP writers; Task 5
    updates the 6 pins in 4 files written by `SessionResponseHandler.WriteCompactAsync`. Both lists are written out by file and line in
    Task 4 ("The pin list") and Task 5 (Files).] (confirmed by the orchestrator 07.12)
  - **M7.** The spec's "To verify" says the admin's `GET /auth/me` lists both companies. `GET /auth/me` describes only the token's
    current company; the list of every company is `GET /auth/orgs` (`OrgListEndpoint.Path`). [Ruling: `scripts/e2e-dev-stack.sh` checks
    that `GET /auth/orgs` with the admin's token lists `Development` and the second company. Task 9.] (confirmed by the orchestrator 07.12)
  - **M8.** The spec's Documents section puts one line in `README.md` "under the quick start". The README has no section of that name;
    the local run is under `## Develop it`. [Ruling: the line goes under `## Develop it`, after the "Needs ..." sentence and before the
    code block. Task 13.] (confirmed by the orchestrator 07.12)

## Goal

0.7.0 makes Auth-Core easy for a coding agent to integrate: the site publishes `llms.txt`, `llms-full.txt`, a Markdown copy of every
English page and of seven developer guides, and the OpenAPI document of each release; every JSON error answer gains `docs_url`, the
address of the error page section that explains the code; and `scripts/dev-stack.sh up` starts Postgres, Auth-Core and the notes sample,
seeds an admin, a member, an unverified user, a second company and an API key, and prints them. The seed refuses to run anywhere but
Development with the explicit opt-in `Auth:DevSeed:Enabled=true` and a local issuer.

## Architecture

Three independent strands share one branch. **Seed:** `DevSeedSettings.Load(configuration, environment)` is the first call after
`WebApplication.CreateBuilder` in `Program.cs`; it applies G1 to G4 and is registered as a singleton that `DevUserSeeder.SeedAsync` reads
(G1 opt-in, warning, member). The test factory decides the seed keys when the host is built. **Errors:** `ErrorCatalog` (codes, statuses,
`DocsUrl`) is the one list; each writer of a JSON error body appends `docs_url = ErrorCatalog.DocsUrl(code)` as its last member; the token
endpoints get it from a new OpenIddict handler `DocsUrlResponseHandler` and from `SessionResponseHandler.WriteCompactAsync`. Four test
classes hold the catalog to the code (`ErrorCatalogTests`), to the bodies (`ErrorBodyTests`), to the page (`ErrorDocsTests`) and to the
OpenAPI document (`OpenApiTests`). **Docs:** the prebuild copies seven repository guides into `site/src/content/docs/developers/`
(git-ignored), a postbuild script writes the Markdown copies, `llms.txt`, `llms-full.txt` and `dist/openapi/`, and a second postbuild
script checks them reading only `dist/`. The OpenAPI document is a committed snapshot (`docs/api/openapi.json`) guarded by an integration
test; the release copies it to `site/openapi/<version>.json`.

## Tech Stack

ASP.NET Core 10 minimal APIs, OpenIddict 7.7.1 server events, EF Core 10 with Npgsql, xUnit v3 with Testcontainers and
`WebApplicationFactory`, `System.Text.Json` (`JsonNode.DeepEquals`), Astro 7 with Starlight 0.43, Node's built-in `node:test`, Bash
(Git Bash on Windows), Docker Compose.

## Global Constraints

- **Implementers never commit, push, merge or tag.** Each task ends with "Hand back"; the orchestrator commits as Alex with the message
  given, no trailers.
- **Existing tests are changed, never deleted.** A changed test keeps proving what it proved; the task names each one it changes.
- **Teeth.** After a task's tests pass, break the production line the test guards (the "Teeth" paragraph names it), see the named test
  fail, restore the line, see it pass. Report "teeth checked" with the test name.
- **Line endings.** `*.sh`, `*.py`, `*.txt`, `*.yml`, `*.yaml` stay LF (`.gitattributes`); this plan adds `docs/api/*.json` and
  `site/openapi/*.json` as LF. C#, Markdown, `.mjs` and `.json` files keep the line ending the file already has; new C# files use CRLF
  like their neighbours, new `.mjs` files LF like `site/scripts/*.mjs`. Write files with the editor tools or `python`, never `sed -i`.
- **Machine.** Git Bash. `export PATH="$PATH:/c/Program Files/dotnet"`; `export DOCKER_HOST=npipe://./pipe/dockerDesktopLinuxEngine`. Use
  `python`, never `python3` (the Microsoft Store alias). Test output is Polish: "suma: 0" means no test ran, which is a failure.
- **Commands.**
  - Build: `dotnet build Auth-Core.slnx -warnaserror -v q -nologo -maxcpucount:2`
  - One class: `dotnet test --project tests/Auth.IntegrationTests --no-build --filter-class "*DevSeedGuardTests" --max-threads 2`
    (no `--` before the filter; build first)
  - Several classes: repeat `--filter-class "*A" --filter-class "*B"`
  - Site: `cd site && npm ci && npm run build` (runs the prebuild tests, the prebuild, Astro, then the postbuild checks)
  - Site unit tests only: `cd site && node --test scripts/*.test.mjs`
  - Docs check: `python scripts/check-docs.py` and `python scripts/check-docs.py --self-test`
- **Logs.** Keep the full output of every test run in a file under `.superpowers/sprint-ai/logs/0022-task<N>-<what>.log` (git-ignored
  through `.superpowers/`); quote only the decisive line in the report. Never call a failure a flake without naming it.
- **Public repository.** No personal facts about the owner, no other company's name. "A second consumer app" is the only reason given
  for a feature.
- **Stop and report, do not improvise,** when: the spec and this plan disagree; a test outside the task's files fails and the failure
  cannot be traced to the task's diff; a step needs a file the task does not list; a probe in "To verify" shows behaviour the plan did not
  expect (the task says which probes may adjust a value and how).
- **Unicode scan** of every new or changed text file before hand-back:
  `python -c "import sys,unicodedata as u; bad=[(f,i,hex(ord(c))) for f in sys.argv[1:] for i,c in enumerate(open(f,encoding='utf-8').read()) if (u.category(c)=='Cc' and c not in '\t\r\n') or 0xFDD0<=ord(c)<=0xFDEF or (ord(c)&0xFFFE)==0xFFFE or ord(c)>0xFFFF]; print(bad or 'clean')" <files>`

## Checked on this code before the plan was written

- `Program.cs`: line 29 health probe, line 35 `AdminCli.RunAsync` (builds its own host, never seeds), line 40 `CreateBuilder`, line 42
  `ConfigureKestrel` (sets a flag only), line 45 `KeyMaterialLoader.LoadAll`, line 53 `TestingSettings.Load`, line 134
  `DevUserSeeder.SeedAsync` before the pipeline. Nothing between 40 and 45 can throw on configuration.
- `AuthAppFactory` pins the issuer to `http://localhost:8080/auth` (local, so G4 passes for every Development host), sets
  `Auth:DevSeed:Email`/`Password` for every host and blanks `UnverifiedEmail`, `UnverifiedPassword`, `SecondOrgName`. Only
  `BearerValidationTests.A_token_from_another_issuer_is_a_401` sets a non-local issuer on a Development host. Hosts started as Production:
  `ApiKeyFeatureTests`, `DevCompanySeedTests`, `DevSeedTests`, `ErrorHandlingTests`, `MailSettingsTests`, `OpenApiTests`,
  `ProviderSettingsTests`, `SecurityHeadersProductionTests`, `ShippedConfigurationTests`, `TestingEndpointTests`, `UnverifiedLoginTests`;
  of these only `DevSeedTests.Production_host_never_seeds` and `UnverifiedLoginTests.Production_host_does_not_seed_the_second_user` set a
  seed key explicitly (M1).
- The guard throws before `Build()`, so a logger registered with `WithServices` captures nothing; criterion 18's log assertion is kept
  but the message check is on `exception.ToString()`, which includes the inner exceptions.
- Error writers: `ApiResults.Error` (`new { error = code }`), `AccountResults.WeakPassword` (`{ error, rules }`), `NoStoreResult`,
  `ErrorHandlingMiddleware` (three `Results.Json(new { error = X })` at lines 69, 74, 78), `TooManyAttemptsResult` and
  `TooManyRequestsResult` (`{ error, retry_after_seconds }`), `LoginEndpoint.InvalidCredentialsResult`, `JsonCharsetGuard` (through
  `ApiResults.Error`), `ApiKeyEndpoints.Error` (line 202), `SessionResponseHandler.WriteCompactAsync` (lines 51 and 59). Global JSON
  naming is snake_case (`Program.cs:70`), so a member `docs_url` serialises as `docs_url` with no attribute.
- OpenIddict: `LoginResponseShaper` runs at `ProcessJsonResponse.Order - 1000` and leaves errors alone; `SessionResponseHandler` runs 100
  earlier and, on refresh and switch errors other than `invalid_request`, writes its own body and calls `HandleRequest()`, so later
  handlers do not run for those. `AcceptAnonymousClients()`, password and refresh flows only. Our `context.Reject` codes:
  `invalid_request`, `invalid_grant`, `server_error` (GitHub reader on the provider paths).
- `OpenApiSetup.AddOpenApi` has a document and an operation transformer and no schema transformer; the 429 schema of JWKS and health is
  hand-built in `WithTooManyRequests`. `OpenApiTests` pins `["error"]`, `["error", "rules"]`, `["error", "retry_after_seconds"]`
  (line 419 to 421).
- Exact body pins in tests: 68 lines in 46 files pin a whole error body. Two of the 46 files (`SwitchRequestTests`, `RefreshOutageTests`) hold pins in both Task 4's list and Task 5's list,
  with different lines, so Task 4's 44 files and Task 5's 4 files overlap by two. Two greps, run on `46ef00c`:
  `grep -rn '"""{"error"' tests/` prints 65 lines in 44 files (raw string literals), and `grep -rn '{\\"error\\"' tests/` prints the
  other 3 (escaped strings: `ApiKeyVerifierHeaderTests` lines 28 and 81, `ApiKeyVerifyTests` line 119). No other form exists: a grep
  for `error\":` and `"error":` outside these two finds only a doc comment (`TenancyApi.cs` line 99). The split by writer is in
  Task 4. Eight of them sit in six shared helpers: `AccountApi` (lines 15, 16), `LockoutApi` (35), `RateLimitApi` (51), `SessionApi` (86), `SignupApi` (14, 15), `TenancyApi` (103).
  Two are unit-level: `ErrorHandlingMiddlewareTests` line 83 and `SessionResponseHandlerTests` lines 42 and 57 (M6). Member-set pins
  are only the three schema pins above; other tests compare `["error"]` values, which do not change. E2e: `expect_error` helpers or
  literal `{"error":...}` comparisons in `e2e-api-keys`, `e2e-email`, `e2e-hardening`, `e2e-lockout`, `e2e-login`, `e2e-notes`,
  `e2e-orgs-create`, `e2e-orgs`, `e2e-private`, `e2e-providers`, `e2e-refresh`, `e2e-settings`, `e2e-signup`, `e2e-tenancy`.
- `AdminCli` prints `list-orgs` as `id<TAB>name<TAB>members` and `list-keys` as `id<TAB>label<TAB>permissions<TAB>expiry<TAB>state`;
  both are pinned by `AdminCliTests.List_orgs_shows_the_companies_with_their_members_sorted_by_name` and `ApiKeyCliTests`, so no new pin
  is needed.
- Site: `sidebarItems()` returns five flat items; `prebuild.test.mjs` line 438 pins their shape; `site/i18n/config.json` set `pages`
  excludes only `404.mdx`; MDX components in use: `CardGrid`, `Card`, `Picks`, `LinkButton`, `CurrentVersion`, `VersionList`,
  `StartBento`, and `NotFound` (404 only, not copied).
- `scripts/check-docs.py` rule 5 is the `VARIABLE` branch of `check_text`; the self-test is the `cases` list.
- `scripts/dev-keys.sh` refuses to overwrite existing key files, so `dev-stack.sh` calls it only when `.secrets/signing.crt` is missing.

## Review Focus

1. **A seed key set to whitespace outside Development** (`Auth__DevSeed__Password=" "`) is blank, not a value: the host starts.
   `DevSeedGuardTests.Whitespace_counts_as_blank_outside_development` (Task 1).
2. **A seed key nested one level deeper or written in another case** (`Auth__DevSeed__password`) is still a seed key: configuration keys
   are case-insensitive, so G2 refuses naming the key as configured. `DevSeedGuardTests.A_lower_case_key_is_still_refused` (Task 1).
3. **An error code reached through `TenancyErrors.StatusOf` that has no catalog entry** would make `DocsUrl` link a missing section.
   `ErrorCatalogTests.Every_status_of_the_catalog_matches_StatusOf` (Task 3).
4. **A `.env` with CRLF line ends** (Windows editors) must still give the member lines to `dev-stack.sh`; the parser strips `\r`.
   `scripts/e2e-dev-stack.sh` step "CRLF .env" (Task 9).
5. **A guide link with a fragment to a heading of another guide** (`errors.md#no_membership` from `angular.md`) keeps the fragment.
   `developer-pages.test.mjs` case "fragment kept" (Task 10).

---

## File Structure

| File | Responsibility | Task |
| --- | --- | --- |
| `src/Auth.Server/Seeding/DevSeedSettings.cs` (new) | G1 to G4: read and refuse the seed configuration | 1 |
| `src/Auth.Server/Program.cs` | call `DevSeedSettings.Load` first, register it | 1 |
| `src/Auth.Server/Seeding/DevUserSeeder.cs` | opt-in, warning, member | 1, 2 |
| `tests/Auth.IntegrationTests/Infrastructure/AuthAppFactory.cs` | C3: seed keys decided at build | 1 |
| `tests/Auth.IntegrationTests/DevSeedGuardTests.cs` (new) | criteria 16 (warning), 17 to 20 | 1, 2 |
| `tests/Auth.IntegrationTests/DevSeedTests.cs`, `UnverifiedLoginTests.cs`, `BearerValidationTests.cs` | 13a, M1 | 1 |
| `deploy/docker-compose.yml`, `.env.example` | opt-in and member keys | 2 |
| `tests/Auth.IntegrationTests/DevSeedShippedFilesTests.cs` (new) | criterion 21 (G5) | 2 |
| `tests/Auth.IntegrationTests/DevCompanySeedTests.cs` | criterion 16 (member) | 2 |
| `scripts/check-docs.py` | rule 5 exemption, new check, self-test | 2 |
| `src/Auth.Server/Api/ErrorCatalog.cs` (new) | the catalog | 3 |
| `tests/Auth.IntegrationTests/ErrorCatalogTests.cs` (new) | criterion 9 | 3, 7 |
| `src/Auth.Server/Api/ApiResults.cs`, `Account/AccountResults.cs`, `Api/ErrorHandling.cs`, `Lockout/TooManyAttemptsResult.cs`, `RateLimiting/TooManyRequestsResult.cs`, `Login/LoginEndpoint.cs`, `ApiKeys/ApiKeyEndpoints.cs` | `docs_url` in the bodies | 4 |
| `tests/Auth.IntegrationTests/ErrorBodyTests.cs` (new) | criterion 8 | 4, 5 |
| `tests/Auth.IntegrationTests/Infrastructure/ErrorJson.cs` (new) and the 46 files that pin an error body | criterion 13, M6 | 4, 5 |
| `src/Auth.Server/Tokens/DocsUrlResponseHandler.cs` (new), `Tokens/OpenIddictSetup.cs`, `Sessions/SessionResponseHandler.cs` | `docs_url` on the token endpoints | 5 |
| `src/Auth.Server/Api/EndpointMetadata.cs`, `Api/AccountContracts.cs`, `Api/OpenApiSetup.cs` | B3 | 6 |
| `docs/api/openapi.json` (new), `scripts/openapi-snapshot.sh` (new), `.gitattributes` | A3 snapshot | 6 |
| `tests/Auth.IntegrationTests/OpenApiSnapshotTests.cs`, `OpenApiReleaseCheck.cs`, `OpenApiReleaseCheckTests.cs` (new) | criteria 6, 7 | 6 |
| `docs/integration/errors.md` (new), `docs/integration/angular.md` | B4 | 7 |
| `tests/Auth.IntegrationTests/ErrorDocsTests.cs` (new) | criterion 10 | 7 |
| `scripts/e2e-*.sh` (14 scripts) | new bodies | 8 |
| `scripts/dev-stack.sh`, `scripts/e2e-dev-stack.sh`, `docs/integration/dev-stack.md` (new) | C1, criteria 14, 15, 22 | 9 |
| `site/src/lib/developer-pages.mjs`, `site/scripts/developer-pages.test.mjs` (new), `site/scripts/prebuild.mjs`, `site/scripts/checks.mjs`, `site/src/lib/site-nav.mjs`, `site/src/lib/versions.mjs`, `site/scripts/prebuild.test.mjs`, `site/i18n/config.json`, `site/.gitignore`, `site/src/copy/*.json` | A1, A3 prebuild check | 10 |
| `site/src/lib/llms.mjs`, `site/scripts/llms.mjs`, `site/scripts/llms.test.mjs`, `site/src/data/llms-summary.txt` (new), `site/package.json` (`postbuild`) | A2, A3 site copy | 11 |
| `site/scripts/check-llms.mjs`, `site/scripts/check-llms.test.mjs` (new), `site/package.json` (`postbuild`) | A4 | 12 |
| `README.md`, `docs/operations/releases.md`, `CLAUDE.md`, `docs/deployment/vps.md`, `docs/security/threat-model.md`, `docs/decisions-log.md`, `.github/workflows/site.yml`, `docs/integration/python-fastapi.md`, `scripts/check-docs.py` (`DOCUMENTS`) | Documents | 13 |
| `CHANGELOG.md` | `## Unreleased` entries | 14 |

## Tasks

| # | Task | Criteria | Depends on |
| --- | --- | --- | --- |
| 1 | Seed guards G1 to G4, the factory, the refusal tests | 13a, 16 (warning), 17, 18, 19, 20 | none |
| 2 | Member seed, opt-in in the dev compose, shipped-file guard G5, `check-docs.py` rule 5 | 16, 21 | 1 |
| 3 | The error catalog | 9 | none |
| 4 | `docs_url` in the HTTP writers | 8, 13 | 3 |
| 5 | `docs_url` on the token endpoints | 8 | 3, 4 |
| 6 | OpenAPI: schemas, snapshot, release check | 6, 7 (C#), 23 (C#) | 4, 5 |
| 7 | The error page | 9 (page), 10 | 3, 5 |
| 8 | E2e scripts compare the new bodies | 12, 13 | 4, 5 |
| 9 | `scripts/dev-stack.sh`, its e2e and its guide | 14, 15, 22 | 2, 8 |
| 10 | Developer pages on the site, sidebar, OpenAPI prebuild check | 4, 5, 7 (prebuild), 23 (summaries) | 7, 9 |
| 11 | `llms.txt`, `llms-full.txt`, Markdown copies, OpenAPI copies | 1, 3 | 10 |
| 12 | `check-llms.mjs` | 1 (check), 2, 11 | 11 |
| 13 | Documents | 23 (releases.md), 21 (`check-docs.py` documents) | 2, 7, 9, 12 |
| 14 | Final verification and `## Unreleased` | all | 1 to 13 |

Tasks 1 and 3 can start in parallel; the orchestrator runs them one after the other unless it says otherwise.

---

### Task 1: Seed guards G1 to G4, the factory, the refusal tests

Criteria 13a, 16 (the warning half), 17, 18, 19, 20. This is the security task: the reviewer checks that every refusal test bites.

**Files:**
- Create: `src/Auth.Server/Seeding/DevSeedSettings.cs`, `tests/Auth.IntegrationTests/DevSeedGuardTests.cs`
- Modify: `src/Auth.Server/Program.cs` (after line 40), `src/Auth.Server/Seeding/DevUserSeeder.cs` (top of `SeedAsync`, one
  `LoggerMessage`), `tests/Auth.IntegrationTests/Infrastructure/AuthAppFactory.cs` (constructor, `WithSetting`, `WithoutSetting`,
  `ConfigureWebHost`)
- Modify tests: `tests/Auth.IntegrationTests/DevSeedTests.cs` (`Production_host_never_seeds` is replaced, as criterion 13a says),
  `tests/Auth.IntegrationTests/UnverifiedLoginTests.cs` (M1), `tests/Auth.IntegrationTests/BearerValidationTests.cs` (13a)
- Must not touch: `deploy/`, `.env.example` (Task 2)

**Interfaces:**
- Produces: `public sealed class DevSeedSettings` in `Auth.Server.Seeding` with `const string SectionName = "Auth:DevSeed"`,
  `EnabledKey = "Auth:DevSeed:Enabled"`, `MemberEmailKey = "Auth:DevSeed:MemberEmail"`, `MemberPasswordKey = "Auth:DevSeed:MemberPassword"`,
  `static IReadOnlyList<string> Keys` (the nine names in table order), `bool Enabled`, `bool WarnMissingOptIn`,
  `static DevSeedSettings Load(IConfiguration, IHostEnvironment)`, `internal static bool IssuerIsLocal(string? configuredIssuer)`.
  Registered as a singleton in `Program.cs`. Tasks 2 and 9 rely on these names.

- [ ] **Step 1: Write the failing tests**

`tests/Auth.IntegrationTests/DevSeedGuardTests.cs` (CRLF, like its neighbours; match the class attributes and constructor of
`DevSeedTests`, which takes the Postgres and key fixtures):

```csharp
using System.Net;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Seeding;
using Auth.Server.Tokens;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Auth.IntegrationTests;

/// <summary>The development seed's guards G1 to G4 (spec 0022, C2; criteria 16 to 20): a seed value outside Development stops the start.</summary>
public sealed class DevSeedGuardTests(PostgresFixture postgres, KeyMaterialFixture keys)
{
    private const string OnlyInDevelopment = "is for the Development environment only: remove it.";
    private const string IssuerRefusal =
        "The development seed runs only with a local issuer: 'Auth:DevSeed:Enabled' is true and 'Auth:Tokens:Issuer' is not local.";

    private static string UniqueDatabase() => "auth_" + Guid.NewGuid().ToString("N");

    // ToString() holds the inner exceptions too: the host wraps what Program.cs throws.
    private static string StartFails(AuthAppFactory host) => Assert.ThrowsAny<Exception>(() => host.CreateClient()).ToString();

    private static async Task<(int Users, int Companies, int Audit)> CountsAsync(AuthAppFactory host)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        var ct = TestContext.Current.CancellationToken;
        return (await db.Users.CountAsync(ct), await db.Companies.CountAsync(ct), await db.AuditEvents.CountAsync(ct));
    }

    private async Task AssertRefusesTheOptInAsync(string environment)
    {
        var database = UniqueDatabase();
        await using var dev = new AuthAppFactory(postgres, keys, database);   // migrates and seeds the database first
        _ = dev.CreateClient();
        var before = await CountsAsync(dev);

        await using var host = new AuthAppFactory(postgres, keys, database)
            .WithEnvironment(environment)
            .WithSetting(DevSeedSettings.EnabledKey, "true")
            .WithSetting(DevUserSeeder.EmailKey, "seed-" + environment.ToLowerInvariant() + "@example.com")
            .WithSetting(DevUserSeeder.PasswordKey, "Correct-Horse-Battery-1");

        Assert.Contains("'Auth:DevSeed:Enabled' " + OnlyInDevelopment, StartFails(host), StringComparison.Ordinal);
        Assert.Equal(before, await CountsAsync(dev));   // no user, company or audit row written
    }

    [Fact]
    public Task Production_host_refuses_the_seed_opt_in() => AssertRefusesTheOptInAsync("Production");

    [Fact]
    public Task Staging_host_refuses_the_seed_opt_in() => AssertRefusesTheOptInAsync("Staging");

    [Fact]
    public async Task Production_host_refuses_the_seed_opt_in_before_key_material_is_read()
    {
        await using var host = new AuthAppFactory(postgres, keys)
            .WithEnvironment("Production")
            .WithoutSetting("Auth:Keys:SigningCertificatePath")
            .WithoutSetting("Auth:Keys:SigningKeyPath")
            .WithoutSetting("Auth:Keys:EncryptionCertificatePath")
            .WithoutSetting("Auth:Keys:EncryptionKeyPath")
            .WithoutSetting("ConnectionStrings:Auth")
            .WithoutSetting(TokenOptions.IssuerKey)
            .WithSetting(DevSeedSettings.EnabledKey, "true");

        var text = StartFails(host);
        Assert.Contains("'Auth:DevSeed:Enabled' " + OnlyInDevelopment, text, StringComparison.Ordinal);
        Assert.DoesNotContain("Auth:Keys:", text, StringComparison.Ordinal);
        Assert.DoesNotContain("'Auth:Tokens:Issuer'", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Auth:DevSeed:Password", "Prod-Secret-Passw0rd-1")]
    [InlineData("Auth:DevSeed:MemberPassword", "Prod-Secret-Passw0rd-2")]
    [InlineData("Auth:DevSeed:SecondOrgName", "Prod-Secret-Company-3")]
    public async Task Production_host_refuses_a_seed_value_and_never_shows_it(string key, string value)
    {
        var logs = new CapturingLoggerProvider();
        await using var host = new AuthAppFactory(postgres, keys)
            .WithEnvironment("Production")
            .WithSetting(key, value)
            .WithServices(services => services.AddSingleton<ILoggerProvider>(logs));

        var text = StartFails(host);
        Assert.Contains($"'{key}' {OnlyInDevelopment}", text, StringComparison.Ordinal);
        Assert.DoesNotContain(value, text, StringComparison.Ordinal);
        Assert.DoesNotContain(value, logs.Text, StringComparison.Ordinal);   // kept although the guard throws before Build()
    }

    [Fact]
    public async Task A_lower_case_key_is_still_refused()   // Review Focus 2: configuration keys ignore case
    {
        await using var host = new AuthAppFactory(postgres, keys)
            .WithEnvironment("Production")
            .WithSetting("Auth:DevSeed:secondorgname", "Prod-Secret-Company-4");

        var text = StartFails(host);
        Assert.Contains("'Auth:DevSeed:SecondOrgName' " + OnlyInDevelopment, text, StringComparison.Ordinal);
        Assert.DoesNotContain("Prod-Secret-Company-4", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Whitespace_counts_as_blank_outside_development()   // Review Focus 1
    {
        await using var host = new AuthAppFactory(postgres, keys)
            .WithEnvironment("Production")
            .WithSetting(DevUserSeeder.PasswordKey, "   ");

        using var client = host.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/auth/health", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task Enabled_yes_refuses_the_start_in_development()
    {
        await using var host = new AuthAppFactory(postgres, keys).WithSetting(DevSeedSettings.EnabledKey, "yes");

        var text = StartFails(host);
        Assert.Contains("'Auth:DevSeed:Enabled' must be 'true' or 'false'", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("TRUE")]
    [InlineData("False")]
    public async Task Enabled_takes_true_and_false_in_any_case(string value)
    {
        await using var host = new AuthAppFactory(postgres, keys).WithSetting(DevSeedSettings.EnabledKey, value);

        using var client = host.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/auth/health", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Theory]
    [InlineData("https://auth.example.com/auth", false)]
    [InlineData("http://10.0.0.5/auth", false)]
    [InlineData("http://localhost:8088/auth", true)]
    [InlineData("http://127.0.0.1:8080/auth", true)]
    [InlineData("http://[::1]:8080/auth", true)]
    [InlineData("http://auth.localhost/auth", true)]
    [InlineData(null, true)]   // unset: TokenOptions' default, http://localhost:8080/auth
    public async Task The_seed_needs_a_local_issuer(string? issuer, bool starts)
    {
        var host = new AuthAppFactory(postgres, keys);
        host = issuer is null ? host.WithoutSetting(TokenOptions.IssuerKey) : host.WithSetting(TokenOptions.IssuerKey, issuer);
        await using var _ = host;

        if (starts)
        {
            using var client = host.CreateClient();
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/auth/health", TestContext.Current.CancellationToken)).StatusCode);
        }
        else
        {
            Assert.Contains(IssuerRefusal, StartFails(host), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Development_host_without_the_opt_in_seeds_nothing_and_warns_once()   // criterion 16, second half
    {
        var logs = new CapturingLoggerProvider();
        await using var host = new AuthAppFactory(postgres, keys, UniqueDatabase())
            .WithoutSetting(DevSeedSettings.EnabledKey)   // Email and Password stay set by the factory
            .WithServices(services => services.AddSingleton<ILoggerProvider>(logs));
        _ = host.CreateClient();

        var (users, companies, _) = await CountsAsync(host);
        Assert.Equal(0, users);
        Assert.Equal(0, companies);
        Assert.Single(logs.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("'Auth:DevSeed:Enabled'", StringComparison.Ordinal));
    }

    [Fact]
    public void Issuer_check_reads_the_host_not_the_text()
    {
        Assert.True(DevSeedSettings.IssuerIsLocal("http://LOCALHOST:8080/auth"));
        Assert.True(DevSeedSettings.IssuerIsLocal("http://127.1.2.3/auth"));            // all of 127.0.0.0/8
        Assert.False(DevSeedSettings.IssuerIsLocal("http://localhost.example.com/auth"));
        Assert.False(DevSeedSettings.IssuerIsLocal("http://example.com/localhost"));
        Assert.True(DevSeedSettings.IssuerIsLocal("not a uri"));                      // left to AddAuthOpenIddict, which refuses it
    }
}
```

`CapturingLoggerProvider` exposes `Entries` with `Level` and `Message` and a `Text` property; if a member name differs, use the existing
one, do not add members. `IssuerIsLocal` is `internal`: the test project already sees internals of `Auth.Server` if `ApiKeyFormatTests`
or another test calls an internal member; if it does not, make the method `public` and say so in the report.

`DevSeedTests.cs`: delete the method `Production_host_never_seeds` (lines 52 to 64) and leave in its place the comment
`// Production_host_never_seeds is replaced by DevSeedGuardTests.Production_host_refuses_the_seed_opt_in, the Staging case and the
// before-key-material case (spec 0022, criterion 13a).` No other method of the class changes.

`UnverifiedLoginTests.cs`, `Production_host_does_not_seed_the_second_user` (M1) becomes:

```csharp
    [Fact]
    public async Task Production_host_does_not_seed_the_second_user()   // spec 0022, G2: it refuses to start instead
    {
        await using var factory = new AuthAppFactory(Postgres, Keys)
            .WithEnvironment("Production")
            .WithSetting(DevUserSeeder.UnverifiedEmailKey, Email)
            .WithSetting(DevUserSeeder.UnverifiedPasswordKey, UserPassword);

        var text = Assert.ThrowsAny<Exception>(() => factory.CreateClient()).ToString();
        Assert.Contains("'Auth:DevSeed:UnverifiedEmail' is for the Development environment only", text, StringComparison.Ordinal);
        Assert.DoesNotContain(UserPassword, text, StringComparison.Ordinal);
    }
```

(Keep the method's existing fixture names; if the class uses other names for the Postgres and key fixtures, use those.)

`BearerValidationTests.cs`, in `A_token_from_another_issuer_is_a_401`, the statement that builds the second host becomes (the rest of the
method stays):

```csharp
        _ = Factory.CreateClient();   // the class host has started and seeded its database before the second host shares it
        await using var other = new AuthAppFactory(Postgres, Keys, database: Factory.DatabaseName)
            .WithSetting("Auth:Tokens:Issuer", "http://evil.example/auth")
            .WithSetting(DevSeedSettings.EnabledKey, "false");   // G4 would refuse the seed with a foreign issuer
```

(If the method already builds the second host this way except for the last line, add only the last line and the first.)

- [ ] **Step 2: Run the tests and see them fail**

Build. Expected: the build fails on `DevSeedSettings` (does not exist). Add an empty `DevSeedSettings` with the constants and a `Load`
that returns `Enabled = environment.IsDevelopment()`, build, and run
`--filter-class "*DevSeedGuardTests" --filter-class "*UnverifiedLoginTests" --filter-class "*BearerValidationTests"`. Expected: every
refusal test fails because the host starts; `Development_host_without_the_opt_in_...` fails (it seeds); the issuer theory fails for the
two foreign issuers.

- [ ] **Step 3: Write the code**

Make the edits in this order and run `dotnet build Auth-Core.slnx -warnaserror -v q -nologo -maxcpucount:2` after each one; the
build must be green before the next edit. A consumer is never edited before the thing it consumes exists:
1. `src/Auth.Server/Seeding/DevSeedSettings.cs`: the full class below replaces the empty one of Step 2. Nothing else calls it yet
   except the tests. Build.
2. `src/Auth.Server/Program.cs`: the `Load` call and `AddSingleton(devSeed)` directly after `CreateBuilder` (line 40).
   `using Auth.Server.Seeding;` is already there (line 17). Build.
3. `src/Auth.Server/Seeding/DevUserSeeder.cs`: the `SeedAsync` block and the `LogOptInMissing` `LoggerMessage` (the class is already
   `static partial`, line 25). It resolves the `DevSeedSettings` that edit 2 registered. Build.
4. `tests/Auth.IntegrationTests/Infrastructure/AuthAppFactory.cs`: the field, the constructor lines, `WithSetting`/`WithoutSetting` and
   `EffectiveSettings`. Build.
5. The three changed test files (`DevSeedTests`, `UnverifiedLoginTests`, `BearerValidationTests`), if Step 1 left any of them
   unfinished. Build.

`src/Auth.Server/Seeding/DevSeedSettings.cs`:

```csharp
using System.Net;
using Auth.Server.Tokens;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Auth.Server.Seeding;

/// <summary>
/// The development seed's switch and its guards (spec 0022, C2). Read first in Program.cs, before the key files, the database and the
/// issuer, so a host with a seed value outside Development stops with the seed's message and nothing else. Messages name keys, never values.
/// </summary>
public sealed class DevSeedSettings
{
    public const string SectionName = "Auth:DevSeed";
    public const string EnabledKey = SectionName + ":Enabled";
    public const string MemberEmailKey = SectionName + ":MemberEmail";
    public const string MemberPasswordKey = SectionName + ":MemberPassword";

    /// <summary>The seed's keys in the order of the spec's table: G2 names the first one that is set.</summary>
    public static IReadOnlyList<string> Keys { get; } =
        ["Enabled", "Email", "Password", "MemberEmail", "MemberPassword", "UnverifiedEmail", "UnverifiedPassword", "OrgName", "SecondOrgName"];

    private DevSeedSettings(bool enabled, bool warnMissingOptIn)
    {
        Enabled = enabled;
        WarnMissingOptIn = warnMissingOptIn;
    }

    /// <summary>G1: the seed runs only in Development with <c>Auth:DevSeed:Enabled=true</c>.</summary>
    public bool Enabled { get; }

    /// <summary>Development, <c>Email</c> set and <c>Enabled</c> absent: the seeder logs one warning naming the opt-in.</summary>
    public bool WarnMissingOptIn { get; }

    public static DevSeedSettings Load(IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        var section = configuration.GetSection(SectionName);

        if (!environment.IsDevelopment())
        {
            // G2: any non-blank seed value outside Development stops the start.
            var key = FirstSetKey(section);
            if (key is not null)
            {
                throw new InvalidOperationException($"Configuration value '{SectionName}:{key}' is for the Development environment only: remove it.");
            }

            return new DevSeedSettings(enabled: false, warnMissingOptIn: false);
        }

        // G3: true or false, in any case; anything else stops the start. The value is never part of the message.
        var raw = section["Enabled"];
        bool enabled;
        if (string.IsNullOrWhiteSpace(raw) || string.Equals(raw.Trim(), "false", StringComparison.OrdinalIgnoreCase))
        {
            enabled = false;
        }
        else if (string.Equals(raw.Trim(), "true", StringComparison.OrdinalIgnoreCase))
        {
            enabled = true;
        }
        else
        {
            throw new InvalidOperationException($"Configuration value '{EnabledKey}' must be 'true' or 'false'.");
        }

        // G4: with the seed on, the effective issuer must be local.
        if (enabled && !IssuerIsLocal(configuration[TokenOptions.IssuerKey]))
        {
            throw new InvalidOperationException(
                "The development seed runs only with a local issuer: 'Auth:DevSeed:Enabled' is true and 'Auth:Tokens:Issuer' is not local.");
        }

        var warn = string.IsNullOrWhiteSpace(raw) && !string.IsNullOrWhiteSpace(section["Email"]);
        return new DevSeedSettings(enabled, warn);
    }

    /// <summary>
    /// The effective issuer (the configured one, else <see cref="TokenOptions"/>' default) has the host <c>localhost</c>, a
    /// <c>*.localhost</c> name or a loopback address. A value that is not an absolute URI counts as local here: AddAuthOpenIddict
    /// refuses it with its own message.
    /// </summary>
    internal static bool IssuerIsLocal(string? configuredIssuer)
    {
        var value = string.IsNullOrWhiteSpace(configuredIssuer) ? new TokenOptions().Issuer : configuredIssuer;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            return true;
        }

        if (string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IPAddress.TryParse(uri.DnsSafeHost, out var address) && IPAddress.IsLoopback(address);
    }

    /// <summary>The first key of <see cref="Keys"/> with a non-blank value at any depth below it; else any other key, by ordinal name.</summary>
    private static string? FirstSetKey(IConfigurationSection section)
    {
        var set = section.AsEnumerable(makePathsRelative: true)
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Value))
            .Select(pair => pair.Key.Split(ConfigurationPath.KeyDelimiter)[0])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (set.Count == 0)
        {
            return null;
        }

        return Keys.FirstOrDefault(key => set.Contains(key, StringComparer.OrdinalIgnoreCase))
            ?? set.Order(StringComparer.Ordinal).First();
    }
}
```

`Program.cs`, directly after `var builder = WebApplication.CreateBuilder(args);` (line 40), before `ConfigureKestrel`:

```csharp
// Spec 0022, C2: the seed's guards come first, so a host with a seed value outside Development stops with the seed's message even
// without key files, a database or an issuer.
var devSeed = DevSeedSettings.Load(builder.Configuration, builder.Environment);
builder.Services.AddSingleton(devSeed);
```

`DevUserSeeder.SeedAsync`: replace the `IsDevelopment` early return (lines 40 to 43) with the block below. Use the logger the method
already creates if it creates one before line 45; otherwise create it as shown.

```csharp
        var settings = services.GetRequiredService<DevSeedSettings>();
        if (settings.WarnMissingOptIn)
        {
            LogOptInMissing(services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DevUserSeeder)), DevSeedSettings.EnabledKey);
        }

        if (!settings.Enabled)   // G1: Development and the opt-in; DevSeedSettings is never enabled outside Development
        {
            return;
        }
```

and next to the other `LoggerMessage`s:

```csharp
    [LoggerMessage(Level = LogLevel.Warning, Message = "The development seed is off: '{Key}' is not true. Set it to true to seed the development accounts.")]
    private static partial void LogOptInMissing(ILogger logger, string key);
```

`AuthAppFactory.cs`, a new field:

```csharp
    // Spec 0022, C3: seed keys a test set or removed itself; every other seed key is decided when the host is built.
    private readonly HashSet<string> _explicitSeedKeys = new(StringComparer.OrdinalIgnoreCase);
```

In the constructor, next to the blank `UnverifiedEmailKey` and `UnverifiedPasswordKey` lines:

```csharp
        _settings[DevSeedSettings.MemberEmailKey] = "";
        _settings[DevSeedSettings.MemberPasswordKey] = "";
```

In `WithSetting` and in `WithoutSetting`, before the existing line:

```csharp
        if (key.StartsWith(DevSeedSettings.SectionName + ":", StringComparison.OrdinalIgnoreCase))
        {
            _explicitSeedKeys.Add(key);
        }

        // Configuration keys ignore case, _settings does not: drop an older spelling of the same key, so the test's own call is the
        // one that stays (A_lower_case_key_is_still_refused sets "secondorgname" next to the constructor's "SecondOrgName").
        foreach (var older in _settings.Keys.Where(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            _settings.Remove(older);
        }
```

In `ConfigureWebHost`, `foreach (var (key, value) in _settings)` becomes `foreach (var (key, value) in EffectiveSettings())`, with:

```csharp
    /// <summary>
    /// The settings the host gets (spec 0022, C3): a Development host gets <c>Enabled=true</c> unless the test set it; any other host gets
    /// every seed key blank unless the test set it, so only a refusal test sets a seed value outside Development. <see cref="SeedEmail"/>
    /// and <see cref="SeedPassword"/> keep reading the constructor's values.
    /// </summary>
    private Dictionary<string, string?> EffectiveSettings()
    {
        // A loop with the indexer, not the copy constructor: the ordinal _settings may hold two spellings of one key, and the
        // constructor of an ignore-case dictionary throws ArgumentException on them. The indexer keeps one entry (the last one).
        var effective = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in _settings)
        {
            effective[key] = value;
        }

        var development = string.Equals(_environment ?? Environments.Development, Environments.Development, StringComparison.OrdinalIgnoreCase);
        if (development)
        {
            if (!_explicitSeedKeys.Contains(DevSeedSettings.EnabledKey))
            {
                effective[DevSeedSettings.EnabledKey] = "true";
            }

            return effective;
        }

        foreach (var name in DevSeedSettings.Keys)
        {
            var key = DevSeedSettings.SectionName + ":" + name;
            if (!_explicitSeedKeys.Contains(key))
            {
                effective[key] = "";
            }
        }

        return effective;
    }
```

A removed key (`WithoutSetting`) is explicit and absent, so `Enabled` stays unset for the warning test. `Environments` is
`Microsoft.Extensions.Hosting.Environments`. Why both guards: the copy must not throw on two spellings (the copy constructor would),
and "last" must mean the test's own call. A `Dictionary` enumerates in insertion order only while nothing was removed (a removal frees
a slot that the next insertion reuses), so the loop alone would not say which spelling wins; `WithSetting` removing the older spelling
first makes the answer certain. `A_lower_case_key_is_still_refused` is the test that needs both.

- [ ] **Step 4: Run the tests and see them pass**

Build, then run `--filter-class "*DevSeedGuardTests" --filter-class "*DevSeedTests" --filter-class "*UnverifiedLoginTests"
--filter-class "*BearerValidationTests" --filter-class "*DevCompanySeedTests" --filter-class "*TestingEndpointTests"
--filter-class "*ShippedConfigurationTests" --filter-class "*MailSettingsTests"`. Expected: all pass. Then run the whole suite in the
background with its log in `.superpowers/sprint-ai/logs/0022-task1-suite.log`: every Production host of the list in "Checked on this
code" must still start. A Production test that fails with the G2 message sets a seed key explicitly: stop and report it (M1 was the
only one found).

**Teeth:** (1) Remove the `throw` of G2: the opt-in refusals (Production, Staging, before key material) and the three value cases fail.
(2) Move the `DevSeedSettings.Load` line below `KeyMaterialLoader.LoadAll`: `..._before_key_material_is_read` fails with a key-file
message. (3) Make `IssuerIsLocal` accept any IP address: the `10.0.0.5` case fails. (4) Accept `yes` as `true`:
`Enabled_yes_refuses_the_start_in_development` fails. (5) In the factory, stop blanking seed keys outside Development:
`ShippedConfigurationTests` or another Production host fails with the G2 message.

- [ ] **Step 5: Hand back.** Commit message for the orchestrator: `feat(seed): the development seed needs Development, the opt-in and a local issuer`

---

### Task 2: Member seed, opt-in in the dev compose, shipped-file guard G5, `check-docs.py` rule 5

Criteria 16, 21.

**Files:**
- Create: `tests/Auth.IntegrationTests/DevSeedShippedFilesTests.cs`
- Modify: `src/Auth.Server/Seeding/DevUserSeeder.cs` (member block), `deploy/docker-compose.yml` (the `auth` service environment),
  `.env.example`, `scripts/check-docs.py`, `tests/Auth.IntegrationTests/DevCompanySeedTests.cs`
- Must not touch: `src/Auth.Server/appsettings*.json` (they already pass G5), `deploy/docker-compose.prod.yml`, `deploy/.env.prod.example`

**Interfaces:**
- Consumes: `DevSeedSettings.MemberEmailKey`, `MemberPasswordKey`, `EnabledKey` (Task 1).
- Produces: `.env.example` lines `AUTH_DEV_SEED_MEMBER_EMAIL=member@example.com` and `AUTH_DEV_SEED_MEMBER_PASSWORD=Dev-Member-Passw0rd`
  (Task 9 reads them); `check_config(texts)` in `check-docs.py` (Task 13 relies on it).

- [ ] **Step 1: Write the failing tests**

`DevCompanySeedTests.cs` gains (every existing test stays):

```csharp
    private const string MemberEmail = "member@example.com";
    private const string MemberPassword = "Dev-Member-Passw0rd";

    private static AuthAppFactory WithEverySeedUser(AuthAppFactory factory) => WithSecondUser(factory)
        .WithSetting(DevSeedSettings.MemberEmailKey, MemberEmail)
        .WithSetting(DevSeedSettings.MemberPasswordKey, MemberPassword)
        .WithSetting(DevUserSeeder.SecondOrgNameKey, "Beta");

    [Fact]
    public async Task The_opt_in_seeds_the_admin_the_member_the_unverified_user_and_the_second_company_once()   // spec 0022, criterion 16
    {
        var database = UniqueDatabase();
        await using var first = WithEverySeedUser(Factory(database));
        _ = first.CreateClient();
        await using var again = WithEverySeedUser(Factory(database));   // a restart changes nothing
        _ = again.CreateClient();

        Assert.Equal(("Development", "user"), await MembershipOfAsync(again, MemberEmail));   // the plain role of the company
        Assert.Equal(3, await InDbAsync(again, db => db.Users.CountAsync(TestContext.Current.CancellationToken)));
        Assert.Equal(2, await InDbAsync(again, db => db.Companies.CountAsync(TestContext.Current.CancellationToken)));
        Assert.Equal(4, await InDbAsync(again, db => db.Memberships.CountAsync(TestContext.Current.CancellationToken)));   // admin twice, unverified, member

        using var scope = again.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var member = await users.FindByEmailAsync(MemberEmail);
        Assert.NotNull(member);
        Assert.True(member.EmailConfirmed);
        Assert.True(await users.CheckPasswordAsync(member, MemberPassword));
    }

    [Fact]
    public async Task A_member_alone_still_gets_the_development_company()
    {
        await using var host = Factory(UniqueDatabase())
            .WithSetting(DevUserSeeder.EmailKey, "")
            .WithSetting(DevUserSeeder.PasswordKey, "")
            .WithSetting(DevSeedSettings.MemberEmailKey, MemberEmail)
            .WithSetting(DevSeedSettings.MemberPasswordKey, MemberPassword);
        _ = host.CreateClient();

        Assert.Equal(("Development", "user"), await MembershipOfAsync(host, MemberEmail));
    }
```

Use the class's own helpers as they are (`Factory`, `WithSecondUser`, `InDbAsync`, `MembershipOfAsync`, `UniqueDatabase` or its local
equivalent). If `MembershipOfAsync` returns another shape than `(string, string)`, compare the way the class's existing second-company
test does. If the second user's role in the class's existing tests is not `user`, the member's role is the same plain role: assert that
one and report it.

`tests/Auth.IntegrationTests/DevSeedShippedFilesTests.cs`:

```csharp
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Auth.IntegrationTests;

/// <summary>G5 (spec 0022, criterion 21): the opt-in lives in the dev compose only; no shipped production file names the seed.</summary>
public sealed class DevSeedShippedFilesTests
{
    private static string RepositoryFile(string relative)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Auth-Core.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, relative);
    }

    /// <summary>Every property named DevSeed, at any depth, with its path.</summary>
    private static IEnumerable<(string Path, JsonObject Seed)> SeedSections(JsonNode? node, string path)
    {
        if (node is not JsonObject obj)
        {
            yield break;
        }

        foreach (var (name, child) in obj)
        {
            if (string.Equals(name, "DevSeed", StringComparison.OrdinalIgnoreCase) && child is JsonObject seed)
            {
                yield return (path + name, seed);
            }

            foreach (var found in SeedSections(child, path + name + ":"))
            {
                yield return found;
            }
        }
    }

    [Fact]
    public void No_appsettings_file_holds_a_seed_key_but_SecondOrgName()
    {
        // Only src/Auth.Server itself, never the copies in bin/ or obj/.
        var files = Directory.GetFiles(RepositoryFile("src/Auth.Server"), "appsettings*.json", SearchOption.TopDirectoryOnly);
        Assert.Contains(files, f => Path.GetFileName(f) == "appsettings.Development.json");
        var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("DevSeed:", text, StringComparison.OrdinalIgnoreCase);   // no flat "Auth:DevSeed:X" key either
            foreach (var (path, seed) in SeedSections(JsonNode.Parse(text, documentOptions: options), ""))
            {
                Assert.Equal("Auth:DevSeed", path, ignoreCase: true);
                Assert.All(seed, pair => Assert.Equal("SecondOrgName", pair.Key, ignoreCase: true));
            }
        }
    }

    [Fact]
    public void The_image_sets_no_environment_and_no_seed_key()
    {
        var dockerfile = File.ReadAllText(RepositoryFile("src/Auth.Server/Dockerfile"));
        Assert.DoesNotContain("DevSeed", dockerfile, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ASPNETCORE_ENVIRONMENT", dockerfile, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("deploy/docker-compose.prod.yml")]
    [InlineData("deploy/.env.prod.example")]
    [InlineData("scripts/prod-test.compose.yml")]
    public void A_production_file_names_no_seed_key(string relative)
    {
        var text = File.ReadAllText(RepositoryFile(relative));
        Assert.DoesNotContain("DevSeed", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DEV_SEED", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_dev_compose_sets_the_opt_in_next_to_Development()
    {
        var lines = File.ReadAllLines(RepositoryFile("deploy/docker-compose.yml"));
        var start = Array.FindIndex(lines, l => l == "  auth:");
        Assert.True(start >= 0, "deploy/docker-compose.yml has no service auth");
        // The service ends at the next line indented by exactly two spaces (the next service) or at the end of the file.
        var end = Array.FindIndex(lines, start + 1, l => l.Length > 2 && l.StartsWith("  ", StringComparison.Ordinal) && l[2] != ' ' && l[2] != '#');
        var block = lines[start..(end < 0 ? lines.Length : end)].Select(l => l.Trim()).ToList();

        Assert.Contains("ASPNETCORE_ENVIRONMENT: Development", block);
        Assert.Contains("Auth__DevSeed__Enabled: \"true\"", block);
        Assert.Single(lines, l => l.Contains("Auth__DevSeed__Enabled", StringComparison.Ordinal));
    }

    [Fact]
    public void The_example_env_has_the_member_lines()
    {
        var example = File.ReadAllLines(RepositoryFile(".env.example"));
        Assert.Contains("AUTH_DEV_SEED_MEMBER_EMAIL=member@example.com", example);
        Assert.Contains("AUTH_DEV_SEED_MEMBER_PASSWORD=Dev-Member-Passw0rd", example);
    }
}
```

If `scripts/prod-test.compose.yml` does not exist, stop and report: criterion 21 names it.

`scripts/check-docs.py`, in `self_test()`, after the `cases` loop:

```python
    # spec 0022: AUTH_DEV_SEED_* names are development only: exempt from rule 5, refused in the production files
    if check_text(repo, "docs/x.md", "`AUTH_DEV_SEED_MEMBER_EMAIL`"):
        failures.append("self-test dev seed exemption: an AUTH_DEV_SEED_* name in a document must not need the production files")
    if len(check_config({"deploy/.env.prod.example": "AUTH_DEV_SEED_EMAIL=x\n"})) != 1:
        failures.append("self-test dev seed in production: AUTH_DEV_SEED_EMAIL in deploy/.env.prod.example must be one problem")
    if check_config({"deploy/.env.prod.example": "AUTH_PORT=8080\n", "deploy/docker-compose.prod.yml": "image: x\n"}):
        failures.append("self-test dev seed in production: clean production files must give no problem")
```

(Use the self-test's own names for `repo` and `failures`; the fixture `repo` of the existing cases is the one to pass.)

- [ ] **Step 2: Run the tests and see them fail**

Build; run `--filter-class "*DevCompanySeedTests" --filter-class "*DevSeedShippedFilesTests"`; run `python scripts/check-docs.py --self-test`.
Expected: the two member tests fail (no member row); `The_dev_compose_sets_the_opt_in_next_to_Development` and
`The_example_env_has_the_member_lines` fail; the self-test fails on the exemption case or with `NameError: name 'check_config' is not
defined`.

- [ ] **Step 3: Write the code**

`DevUserSeeder.SeedAsync`, after `var second = ...`:

```csharp
        var member = await SeedOneAsync(users, logger, configuration[DevSeedSettings.MemberEmailKey], configuration[DevSeedSettings.MemberPasswordKey], emailConfirmed: true, ct);
```

`if (first is null && second is null)` becomes `if (first is null && second is null && member is null)`. After the `if (second is not
null) { ... }` block:

```csharp
        // The member (spec 0022, C2): a verified user with the plain role of the Development company, by the second company's rule.
        if (member is not null)
        {
            var memberRole = await EnsurePlainRoleAsync(db, manifest, companyId, ct);
            await EnsureMemberAsync(db, clock, member, companyId, memberRole, ct);
        }
```

Pass `SeedOneAsync` its arguments in the order the method declares; the line above copies the second user's call with the member's keys.

`deploy/docker-compose.yml`, `auth` service, directly under `ASPNETCORE_ENVIRONMENT: Development`:

```yaml
      # The seed's opt-in (spec 0022, G1): only here, never in an appsettings file, which ships inside the production image.
      Auth__DevSeed__Enabled: "true"
```

and after the `Auth__DevSeed__Password` line:

```yaml
      # A verified member with the plain role of the Development company (spec 0022); blank in an older .env: no member.
      Auth__DevSeed__MemberEmail: ${AUTH_DEV_SEED_MEMBER_EMAIL:-}
      Auth__DevSeed__MemberPassword: ${AUTH_DEV_SEED_MEMBER_PASSWORD:-}
```

`.env.example`, after the `AUTH_DEV_SEED_PASSWORD` line (keep the file's line ending):

```
AUTH_DEV_SEED_MEMBER_EMAIL=member@example.com
AUTH_DEV_SEED_MEMBER_PASSWORD=Dev-Member-Passw0rd
```

`scripts/check-docs.py`:
- The docstring's rule 5 gains: "`AUTH_DEV_SEED_...` names are development only: exempt here, and the production files must not hold them
  (spec 0022)."
- Next to `VARIABLE`: `DEV_SEED_VARIABLE = re.compile(r"^AUTH_DEV_SEED_[A-Z0-9_]+$")`.
- In `check_text`, the `VARIABLE` branch starts with `if DEV_SEED_VARIABLE.match(span): continue` (use the branch's own loop variable).
- `Repo.__init__` gains a last parameter `config_texts=None`, stored as `self.config_texts = config_texts or {}`; `load_repo` passes
  `{name: read(name) for name in CONFIG_FILES if name in files}` using the reader `load_repo` already uses.
- New function:

```python
PRODUCTION_FILES = ("deploy/.env.prod.example", "deploy/docker-compose.prod.yml")


def check_config(texts):
    """The production files must not name an AUTH_DEV_SEED_* variable (spec 0022, G5). `texts` maps a file name to its text."""
    return [
        f"{name}: names {variable}, a development-only variable"
        for name, text in sorted(texts.items())
        if name in PRODUCTION_FILES
        for variable in sorted(set(re.findall(r"AUTH_DEV_SEED_[A-Z0-9_]+", text)))
    ]
```

- `main`: after the document loop, `problems.extend(check_config(repo.config_texts))` (use `main`'s own list name).

- [ ] **Step 4: Run the tests and see them pass**

Build; run `--filter-class "*DevCompanySeedTests" --filter-class "*DevSeedShippedFilesTests" --filter-class "*DevSeedGuardTests"
--filter-class "*DevSeedTests" --filter-class "*UnverifiedLoginTests" --filter-class "*ApiKeyShippedFilesTests"`;
`python scripts/check-docs.py --self-test`; `python scripts/check-docs.py`. Expected: all pass, and check-docs prints its success line.

**Teeth:** (1) Drop the member block: `The_opt_in_seeds_...` fails. (2) Put `"Enabled": true` under `DevSeed` in
`appsettings.Development.json`: `No_appsettings_file_holds_a_seed_key_but_SecondOrgName` fails. (3) Add `AUTH_DEV_SEED_EMAIL=x` to
`deploy/.env.prod.example`: `A_production_file_names_no_seed_key` and `python scripts/check-docs.py` fail. Restore each.

- [ ] **Step 5: Hand back.** Commit message: `feat(seed): a member with the plain role, the opt-in in the dev compose, the shipped files guarded`

---

### Task 3: `ErrorCatalog`

Criterion 9 (the code half; Task 7 adds the page half).

**Files:**
- Create: `src/Auth.Server/Api/ErrorCatalog.cs`, `tests/Auth.IntegrationTests/ErrorCatalogTests.cs`
- Must not touch: any writer (Task 4), `TenancyErrors` (its `StatusOf` and its exception for an unknown code stay as they are)

**Interfaces:**
- Produces: `public static class ErrorCatalog` in `Auth.Server.Api` with `public const string DocsBase =
  "https://mckcieply.github.io/Auth-Core/developers/errors/"`, `public static string DocsUrl(string code)`,
  `public static IReadOnlyDictionary<string, IReadOnlyList<int>> Codes` (statuses ascending; empty for the fragment codes),
  `public static IReadOnlySet<string> CliOnly`, `public static bool TryGetDocsUrl(string? code, out string url)` (false for a code not
  in `Codes`). Tasks 4 to 7 use these names.

- [ ] **Step 0: The `invalid_client` / `unsupported_grant_type` probe (spec "To verify")**

Read on `46ef00c` before this plan was written: every token-endpoint handler (`JsonLoginRequestHandler` line 113,
`RefreshRequestHandler` 62, `SwitchRequestHandler` 71, `SignupCompleteRequestHandler` 51, `ProviderRequestHandler` 43,
`SettingsRequestHandler` 47) builds a new `OpenIddictRequest` with grant type `password` or `refresh_token` and no `ClientId`;
`OpenIddictSetup` removes `ExtractPostRequest` (no form extraction) and `ExtractBasicAuthenticationCredentials` (no client credentials
from a header). So OpenIddict never sees a client id or another grant type: **neither `invalid_client` nor `unsupported_grant_type` can
be written, and the catalog leaves both out.** A form body is `400 invalid_request` (`JsonObjectBody.IsJson` fails).

Confirm it before anything else: write only the test `A_client_id_or_a_grant_type_in_the_request_never_reaches_OpenIddict` (below,
with its `using` lines) in a new `ErrorCatalogTests.cs`, build, run `--filter-class "*ErrorCatalogTests"`. Expected: 1 pass on the
unchanged code. If it fails because a request answers `invalid_client` or `unsupported_grant_type`, stop and report the body: the
catalog then needs that code, and the orchestrator decides.

- [ ] **Step 1: Write the failing tests**

`tests/Auth.IntegrationTests/ErrorCatalogTests.cs`:

```csharp
using System.Reflection;
using System.Text.Json.Nodes;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Account;
using Auth.Server.Api;
using Auth.Server.ApiKeys;
using Auth.Server.Lockout;
using Auth.Server.Login;
using Auth.Server.Providers;
using Auth.Server.Tenancy;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests;

/// <summary>Spec 0022, B2 and criterion 9: the catalog is the one list of the codes Auth-Core writes.</summary>
public sealed class ErrorCatalogTests(PostgresFixture postgres, KeyMaterialFixture keys)
{
    /// <summary>
    /// The OpenIddict codes our token endpoints can answer, each with the reason. Our handlers' own context.Reject codes are
    /// invalid_request (JsonLoginRequestHandler, UnhandledTokenRequestGuard, RefreshRequestHandler, SwitchRequestHandler), invalid_grant
    /// (RefreshRequestHandler, SwitchRequestHandler, and SessionResponseHandler's uniform 401) and server_error (GitHubReader).
    /// invalid_client and unsupported_grant_type are not here: no request can produce them (see
    /// A_client_id_or_a_grant_type_in_the_request_never_reaches_OpenIddict).
    /// </summary>
    private static readonly Dictionary<string, string> OpenIddictCodes = new(StringComparer.Ordinal)
    {
        ["invalid_request"] = "a malformed token request; also our handlers' Reject",
        ["invalid_grant"] = "a refused grant: wrong refresh token, a switch to a company that is not the caller's",
        ["server_error"] = "the GitHub reader's Reject on the provider paths",
    };

    private static IEnumerable<string> ConstantCodes(Type type) => type
        .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
        .Where(f => f.IsLiteral && f.FieldType == typeof(string))
        .Select(f => (string)f.GetRawConstantValue()!);

    private static IEnumerable<string> ReflectedCodes() =>
        new[]
        {
            typeof(TenancyErrors), typeof(ApiKeyErrors), typeof(ProviderCallbackErrors), typeof(ErrorHandlingMiddleware),
            typeof(AccountResults), typeof(LoginEndpoint), typeof(TooManyAttemptsResult),
        }.SelectMany(ConstantCodes);

    private async Task<(List<ErrorCodesMetadata> Metadata, List<string> Described)> SourcesAsync()
    {
        await using var factory = new AuthAppFactory(postgres, keys).WithApiKeys();
        using var client = factory.CreateClient();
        var metadata = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .SelectMany(e => e.Metadata.GetOrderedMetadata<ErrorCodesMetadata>())
            .ToList();

        var document = JsonNode.Parse(await client.GetStringAsync("/auth/openapi/v1.json", TestContext.Current.CancellationToken))!;
        var described = new List<string>();
        foreach (var (_, item) in document["paths"]!.AsObject())
        {
            foreach (var (_, operation) in item!.AsObject())
            {
                foreach (var (_, response) in operation!["responses"]!.AsObject())
                {
                    var description = (string?)response!["description"];
                    if (description is not null && description.StartsWith("Error: ", StringComparison.Ordinal))
                    {
                        described.AddRange(description["Error: ".Length..].Split(", "));
                    }
                }
            }
        }

        return (metadata, described);
    }

    [Fact]
    public async Task The_catalog_and_CliOnly_equal_the_union_of_every_source()
    {
        var (metadata, described) = await SourcesAsync();
        var union = metadata.SelectMany(m => m.Codes)
            .Concat(described)
            .Concat(ReflectedCodes())
            .Concat(OpenIddictCodes.Keys)
            .ToHashSet(StringComparer.Ordinal);

        var catalog = ErrorCatalog.Codes.Keys.Concat(ErrorCatalog.CliOnly).ToHashSet(StringComparer.Ordinal);
        Assert.Empty(union.Except(catalog).Order(StringComparer.Ordinal));   // a new code without an entry fails here, by name
        Assert.Empty(catalog.Except(union).Order(StringComparer.Ordinal));   // an entry nobody writes fails here
        Assert.Empty(ErrorCatalog.Codes.Keys.Intersect(ErrorCatalog.CliOnly));
    }

    [Fact]
    public async Task No_CliOnly_code_is_declared_or_described()
    {
        var (metadata, described) = await SourcesAsync();
        Assert.Equal(["api_keys_disabled"], ErrorCatalog.CliOnly.Order(StringComparer.Ordinal));
        Assert.Empty(metadata.SelectMany(m => m.Codes).Intersect(ErrorCatalog.CliOnly));
        Assert.Empty(described.Intersect(ErrorCatalog.CliOnly));
    }

    [Fact]
    public async Task Every_declared_status_is_a_catalog_status()
    {
        var (metadata, _) = await SourcesAsync();
        foreach (var entry in metadata)
        {
            foreach (var code in entry.Codes)
            {
                Assert.True(ErrorCatalog.Codes[code].Contains(entry.Status), $"{code} is declared at {entry.Status}, not in the catalog's statuses");
            }
        }
    }

    [Fact]
    public void Every_status_of_the_catalog_matches_StatusOf()   // Review Focus 3
    {
        foreach (var code in ConstantCodes(typeof(TenancyErrors)).Concat(ConstantCodes(typeof(ApiKeyErrors))).Distinct())
        {
            if (ErrorCatalog.CliOnly.Contains(code))
            {
                continue;
            }

            int status;
            try
            {
                status = TenancyErrors.StatusOf(code);
            }
            catch (ArgumentOutOfRangeException)
            {
                continue;   // a code StatusOf does not answer (api_keys_unavailable, invalid_verifier) is written with its own status
            }

            Assert.Contains(status, ErrorCatalog.Codes[code]);
        }
    }

    [Fact]
    public void Statuses_are_ascending_and_the_fragment_codes_have_none()
    {
        foreach (var (code, statuses) in ErrorCatalog.Codes)
        {
            Assert.Equal(statuses.Order(), statuses);
            Assert.Equal(statuses.Count, statuses.Distinct().Count());
            Assert.Equal(ConstantCodes(typeof(ProviderCallbackErrors)).Contains(code), statuses.Count == 0);
        }
    }

    /// <summary>
    /// The probe of spec 0022's "To verify" for invalid_client and unsupported_grant_type. Every token-endpoint handler builds the
    /// OpenIddict request itself with grant type password or refresh_token and no client_id; the form extraction and the Basic
    /// credentials extraction are removed (OpenIddictSetup). So a client_id, a grant type or a Basic header in the request is ignored, and
    /// neither code can be written. The catalog leaves both out; this test fails if a change ever lets them through.
    /// </summary>
    [Fact]
    public async Task A_client_id_or_a_grant_type_in_the_request_never_reaches_OpenIddict()
    {
        await using var factory = new AuthAppFactory(postgres, keys);
        using var client = factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        using var json = new HttpRequestMessage(HttpMethod.Post, "/auth/login")
        {
            Content = new StringContent(
                """{"email":"nobody@example.com","password":"x","client_id":"nobody","grant_type":"client_credentials"}""",
                Encoding.UTF8, "application/json"),
        };
        json.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("nobody:secret")));
        using var signIn = await client.SendAsync(json, ct);
        var signInBody = await signIn.Content.ReadAsStringAsync(ct);
        Assert.True(signIn.StatusCode == HttpStatusCode.Unauthorized, $"Expected 401, got {(int)signIn.StatusCode}: {signInBody}");
        Assert.Equal("invalid_credentials", JsonNode.Parse(signInBody)!["error"]!.GetValue<string>());

        using var form = await client.PostAsync("/auth/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = "nobody",
        }), ct);
        var formBody = await form.Content.ReadAsStringAsync(ct);
        Assert.True(form.StatusCode == HttpStatusCode.BadRequest, $"Expected 400, got {(int)form.StatusCode}: {formBody}");
        Assert.Equal("invalid_request", JsonNode.Parse(formBody)!["error"]!.GetValue<string>());
    }

    [Fact]
    public void DocsUrl_is_the_base_and_the_code()
    {
        Assert.Equal("https://mckcieply.github.io/Auth-Core/developers/errors/#no_membership", ErrorCatalog.DocsUrl("no_membership"));
        Assert.True(ErrorCatalog.TryGetDocsUrl("invalid_grant", out var url));
        Assert.Equal(ErrorCatalog.DocsBase + "#invalid_grant", url);
        Assert.False(ErrorCatalog.TryGetDocsUrl("api_keys_disabled", out _));
        Assert.False(ErrorCatalog.TryGetDocsUrl("not_a_code", out _));
        Assert.False(ErrorCatalog.TryGetDocsUrl(null, out _));
    }
}
```

If `ErrorHandlingMiddleware`, `LoginEndpoint` or `TooManyAttemptsResult` hold a `const string` that is not an error code (check each type's constants first), filter it by name in `ReflectedCodes` with a comment saying why. The probe before this plan found only codes.

- [ ] **Step 2: Run the tests and see them fail**

Build. Expected: the build fails on `ErrorCatalog`.

- [ ] **Step 3: Write the code**

`src/Auth.Server/Api/ErrorCatalog.cs`:

```csharp
using System.Collections.Frozen;
using Auth.Server.ApiKeys;
using Auth.Server.Providers;
using Auth.Server.Tenancy;

namespace Auth.Server.Api;

/// <summary>
/// Every code Auth-Core writes in a JSON error body or in the provider callback's fragment, with the statuses it is written at (spec 0022,
/// B2). <c>docs_url</c> links the code's section of the error page. ErrorCatalogTests holds this list to the code, ErrorDocsTests to the page.
/// </summary>
public static class ErrorCatalog
{
    public const string DocsBase = "https://mckcieply.github.io/Auth-Core/developers/errors/";

    private static readonly int[] None = [];

    public static IReadOnlyDictionary<string, IReadOnlyList<int>> Codes { get; } = new Dictionary<string, IReadOnlyList<int>>(StringComparer.Ordinal)
    {
        // 400
        [TenancyErrors.InvalidRequest] = [400, 413],   // 413: a body over Kestrel's limit (ErrorHandlingMiddleware)
        [TenancyErrors.InvalidToken] = [400],
        [TenancyErrors.WeakPassword] = [400],
        [TenancyErrors.UnknownPermission] = [400],
        [TenancyErrors.InvalidTicket] = [400],
        [ApiKeyErrors.InvalidLabel] = [400],
        [ApiKeyErrors.InvalidPermissions] = [400],
        [ApiKeyErrors.InvalidLifetime] = [400],
        ["invalid_grant"] = [400, 401],   // 400 from OpenIddict on the login paths, 401 the uniform refresh and switch answer
        // 401
        [TenancyErrors.SessionRequired] = [401],
        [LoginEndpoint.InvalidCredentialsError] = [401],
        [ApiKeyErrors.InvalidVerifier] = [401],
        // 403
        [TenancyErrors.Forbidden] = [403],
        [TenancyErrors.PermissionsChanged] = [403],
        [TenancyErrors.PermissionNotHeld] = [403],
        [TenancyErrors.WrongPassword] = [403],
        [TenancyErrors.SignupDisabled] = [403],
        [TenancyErrors.NoEmail] = [403],
        [TenancyErrors.NoAccount] = [403],
        [TenancyErrors.AddressMismatch] = [403],
        [TenancyErrors.PasswordRequired] = [403],
        [TenancyErrors.ReauthRequired] = [403],
        [TenancyErrors.ReauthFailed] = [403],
        [TenancyErrors.EmailNotVerified] = [403],
        [TenancyErrors.NoMembership] = [403],
        [TenancyErrors.ConfirmationRequired] = [403],
        [TenancyErrors.PasswordNotSet] = [403],
        [TenancyErrors.OrgCreationDisabled] = [403],
        [TenancyErrors.CompanyMember] = [403],
        // 404, 409, 415, 429
        [TenancyErrors.NotFound] = [404],
        [TenancyErrors.AlreadyInOrg] = [409],
        [TenancyErrors.AlreadyMember] = [409],
        [TenancyErrors.InvitePending] = [409],
        [TenancyErrors.LastManager] = [409],
        [TenancyErrors.CannotChangeSelf] = [409],
        [TenancyErrors.RoleInUse] = [409],
        [TenancyErrors.RoleNameTaken] = [409],
        [TenancyErrors.AlreadyRegistered] = [409],
        [TenancyErrors.ProviderAlreadyLinked] = [409],
        [TenancyErrors.ProviderInUse] = [409],
        [TenancyErrors.LastLogin] = [409],
        [TenancyErrors.CompanyLimitReached] = [409],
        [ApiKeyErrors.KeyLimitReached] = [409],
        [TenancyErrors.UnsupportedMediaType] = [415],
        [TenancyErrors.TooManyAttempts] = [429],
        [TenancyErrors.TooManyRequests] = [429],
        // 5xx
        [ErrorHandlingMiddleware.InternalError] = [500],
        ["server_error"] = [500],
        [ErrorHandlingMiddleware.TemporarilyUnavailable] = [503],
        [ApiKeyErrors.ApiKeysUnavailable] = [503],
        // The provider callback's fragment: no status, no body.
        [ProviderCallbackErrors.Cancelled] = None,
        [ProviderCallbackErrors.InvalidState] = None,
        [ProviderCallbackErrors.ProviderUnavailable] = None,
        [ProviderCallbackErrors.ProviderError] = None,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Codes only the operator CLI prints; no HTTP answer carries them and the page has no section for them.</summary>
    public static IReadOnlySet<string> CliOnly { get; } = new[] { ApiKeyErrors.ApiKeysDisabled }.ToFrozenSet(StringComparer.Ordinal);

    public static string DocsUrl(string code) => DocsBase + "#" + code;

    /// <summary>The address for a catalog code; false for any other code, which then gets no <c>docs_url</c> (B1).</summary>
    public static bool TryGetDocsUrl(string? code, out string url)
    {
        if (code is not null && Codes.ContainsKey(code))
        {
            url = DocsUrl(code);
            return true;
        }

        url = "";
        return false;
    }
}
```

If the collection-expression to `IReadOnlyList<int>` does not compile inside the initializer, write `new[] { 400, 413 }` for each entry.
`invalid_client` and `unsupported_grant_type` are not in the list (Step 0). The catalog never changes in Task 5.

- [ ] **Step 4: Run the tests and see them pass**

Build; run `--filter-class "*ErrorCatalogTests"`. Expected: 7 pass. If the union test names a code the plan did not list, add it with the
status its writer uses and report it.

**Teeth:** (1) Remove `[TenancyErrors.LastLogin] = [409],`: `The_catalog_and_CliOnly_equal_the_union_of_every_source` fails naming
`last_login`. (2) Change `[TenancyErrors.NoMembership]` to `[409]`: `Every_status_of_the_catalog_matches_StatusOf` fails. (3) Move
`api_keys_disabled` into `Codes`: the union test's intersection check fails. (4) Delete the
`RemoveEventHandler(...ExtractBasicAuthenticationCredentials...)` line of `OpenIddictSetup`: expected,
`A_client_id_or_a_grant_type_in_the_request_never_reaches_OpenIddict` fails with `401 invalid_client` (if it fails another way or not
at all, report what it shows).

- [ ] **Step 5: Hand back.** Commit message: `feat(errors): one catalog of the error codes and their statuses`

---

### Task 4: `docs_url` in the HTTP writers

Criteria 8 (HTTP writers), 13 (integration pins).

**Files:**
- Modify: `src/Auth.Server/Api/ApiResults.cs` (`Error`; `Refused` reaches `Error` or `TooManyAttemptsResult`),
  `src/Auth.Server/Account/AccountResults.cs` (five bodies), `src/Auth.Server/Api/ErrorHandling.cs` (lines 69, 74, 78),
  `src/Auth.Server/Lockout/TooManyAttemptsResult.cs` (line 25), `src/Auth.Server/RateLimiting/TooManyRequestsResult.cs` (line 22),
  `src/Auth.Server/Login/LoginEndpoint.cs` (line 146), `src/Auth.Server/ApiKeys/ApiKeyEndpoints.cs` (line 202). `JsonCharsetGuard` writes
  through `ApiResults.Error`, so it changes with it.
- Create: `tests/Auth.IntegrationTests/ErrorBodyTests.cs`, `tests/Auth.IntegrationTests/Infrastructure/ErrorJson.cs`
- Modify tests (M6): the 62 pins in 44 files listed in Step 1 under "The pin list", and no other test file.
- Must not touch: the token endpoints (Task 5), `SessionApi.cs`, `SessionResponseHandlerTests.cs`, `RefreshOutageTests.cs` line 27,
  `SwitchRequestTests.cs` lines 288 and 362 (Task 5's six pins), the OpenAPI records (Task 6)

**Interfaces:**
- Consumes: `ErrorCatalog.DocsUrl` (Task 3).
- Produces: `ErrorJson.Of(string code)`, `ErrorJson.WithRetry(string code, int seconds)`, `ErrorJson.WeakPassword(string rulesJson)`, all
  returning the exact compact JSON string; `ErrorBodyTests.AssertBodyAsync(HttpResponseMessage, int status, string code, params (string
  Name, JsonNode? Value)[] others)`. Task 5 adds cases with these.

- [ ] **Step 1: Write the failing tests**

`tests/Auth.IntegrationTests/Infrastructure/ErrorJson.cs`:

```csharp
using Auth.Server.Api;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>The exact error bodies of spec 0022 (B1): the 0.6.0 members, then <c>docs_url</c>. Every exact-body pin goes through here (M6).</summary>
public static class ErrorJson
{
    public static string Of(string code) => $$"""{"error":"{{code}}","docs_url":"{{ErrorCatalog.DocsUrl(code)}}"}""";

    public static string WithRetry(string code, int seconds) =>
        $$"""{"error":"{{code}}","retry_after_seconds":{{seconds}},"docs_url":"{{ErrorCatalog.DocsUrl(code)}}"}""";

    /// <summary><paramref name="rulesJson"/> is the JSON array as the 0.6.0 pin wrote it, for example <c>["too_short","requires_upper"]</c>.</summary>
    public static string WeakPassword(string rulesJson) =>
        $$"""{"error":"weak_password","rules":{{rulesJson}},"docs_url":"{{ErrorCatalog.DocsUrl("weak_password")}}"}""";
}
```

`tests/Auth.IntegrationTests/ErrorBodyTests.cs`: one class with the helper below and one `[Fact]` per writer. Each case copies its
request from the named existing test (the setup lines, not the assertions) and ends with `AssertBodyAsync`:

```csharp
    /// <summary>
    /// Criterion 8: the status, the 0.6.0 members with their values in their order, then docs_url last; Cache-Control no-store where 0.6.0
    /// set it.
    /// </summary>
    internal static async Task AssertBodyAsync(HttpResponseMessage response, int status, string code, params (string Name, JsonNode? Value)[] others)
    {
        var raw = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True((int)response.StatusCode == status, $"Expected {status}, got {(int)response.StatusCode}: {raw}");
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = JsonNode.Parse(raw)!.AsObject();

        var expected = new[] { "error" }.Concat(others.Select(o => o.Name)).Append("docs_url").ToList();
        Assert.Equal(expected, body.Select(p => p.Key).ToList());
        Assert.Equal(code, (string?)body["error"]);
        foreach (var (name, value) in others)
        {
            Assert.True(JsonNode.DeepEquals(value, body[name]), $"{name}: expected {value?.ToJsonString()}, got {body[name]?.ToJsonString()}");
        }

        Assert.Equal(ErrorCatalog.DocsUrl(code), (string?)body["docs_url"]);
    }
```

Cases (name: request source; expected status and members; extra header checks):

| Case | Copy the request from | Expect |
| --- | --- | --- |
| `ApiResults_Error_writes_docs_url` | `SwitchRaceTests` line 53 (switch to a deleted company) or any `TenancyApi` 404 | 404, `not_found`; `Cache-Control: no-store` |
| `ApiResults_Refused_with_a_limit_writes_retry_after_and_docs_url` | `LockoutApi`'s callers on a mail endpoint (`TooManyAttemptsResult` via `Refused`) | 429, `too_many_attempts`, `retry_after_seconds` = the `Retry-After` header's value |
| `AccountResults_weak_password_keeps_its_rules` | `ResetPasswordTests` line 278 | 400, `weak_password`, `rules` = the 0.6.0 array |
| `AccountResults_invalid_token` | `AccountPasswordTests` line 354 | 400, `invalid_token` |
| `AccountResults_no_membership` | `TenantClaimsTests`, the case behind its `NoMembership` const | 403, `no_membership` |
| `Middleware_internal_error` | `ErrorHandlingTests` line 35 | 500, `internal_error`; no-store |
| `Middleware_temporarily_unavailable` | `RefreshOutageTests` line 27 | 503, `temporarily_unavailable`; `Retry-After: 5` |
| `Middleware_invalid_request_for_a_body_over_the_limit` | `ErrorHandlingMiddlewareTests` line 111 | the status that test expects (413), `invalid_request` |
| `TooManyRequests_keeps_retry_after` | `RateLimitApi` line 51's callers | 429, `too_many_requests`, `retry_after_seconds` |
| `Login_invalid_credentials` | `LoginTests` line 118 | 401, `invalid_credentials` |
| `JsonCharsetGuard_unsupported_media_type` | `JsonCharsetTests` line 26 | 415, `unsupported_media_type` |
| `ApiKeyEndpoints_invalid_verifier` | `ApiKeyVerifierHeaderTests` line 28 | 401, `invalid_verifier` |
| `ApiKeyEndpoints_api_keys_unavailable` | `ApiKeyVerifierHeaderTests` line 81 | 503, `api_keys_unavailable` |

The class's base type and constructor follow the source tests: if one case needs a fixture another class uses (for example a seeded
company), take the same base class; split the cases into two classes (`ErrorBodyTests` and `ErrorBodyKeyTests`) only if one base cannot
serve both, and report it. Every header the source test checks, check here too.

Then change the existing pins of these writers, keeping each assertion and its code.

**The pin list (Task 4: 62 lines in 44 files under `tests/Auth.IntegrationTests/`, file and line on `46ef00c`).** Every one is written
by an HTTP writer of this task: `ApiResults.Error` (with `JsonCharsetGuard`, `SwitchEndpoint`'s `not_found`, the settings callers'
`session_required`), `AccountResults` (sign-in's `email_not_verified` and `no_membership` come from `LoginEndpoint` lines 88 and 95
through `AccountResults`, not from OpenIddict), `ErrorHandlingMiddleware`, `TooManyAttemptsResult`, `TooManyRequestsResult`,
`LoginEndpoint.InvalidCredentialsResult` and `ApiKeyEndpoints.Error`:

`AccountDeletionEndpointTests` 112; `AccountDeletionOnRemovalTests` 21; `AccountDeletionProviderTests` 582; `AccountPasswordTests` 354;
`AdminCliTests` 209; `ApiKeyVerifierHeaderTests` 28, 81; `ApiKeyVerifyTests` 119; `AuditAccountFlowsTests` 118;
`ErrorHandlingMiddlewareTests` 83, 111; `ErrorHandlingTests` 35; `Infrastructure/AccountApi` 15, 16; `Infrastructure/LockoutApi` 35;
`Infrastructure/RateLimitApi` 51; `Infrastructure/SignupApi` 14, 15; `Infrastructure/TenancyApi` 103; `InviteAcceptTests` 19, 658;
`JsonCharsetTests` 26; `LoginRequestTests` 154; `LoginTests` 118, 162; `LoginTimingTests` 63; `MeProvidersTests` 76; `OrgKeyRevokeTests`
244; `OrgListTests` 217; `OrgMemberTests` 212; `PrivateSignupCompleteTests` 14; `ProviderFinishTests` 380; `ProviderInvitationTests`
615; `ProviderLinkRaceTests` 78, 98; `ProviderLinkTests` 112, 113, 137, 138, 202; `RefreshOutageTests` 38; `ResetPasswordTests` 278;
`SignInLockOrderTests` 50, 77; `SignInRaceTests` 47; `SignupCompleteDisabledTests` 46; `SignupCompleteSignInTests` 26, 76;
`SignupCompleteTests` 16; `SignupDisabledRequestTests` 44; `SignupPreviewDisabledTests` 38; `SwitchRaceTests` 53; `SwitchRequestTests`
85; `SwitchTests` 177, 223; `TenantClaimsTests` 15, 182; `TestingEndpointTests` 46, 103, 105, 116; `UnverifiedLoginTests` 14

Before editing, run `grep -rnE "\[(InlineData|MemberData|Theory)" tests/Auth.IntegrationTests | grep -E "AccountApi\.|SignupApi\.|WeakRules|NotVerified|NoMembership|InvalidToken"`:
on `46ef00c` it finds only `ProviderErrorCodesTests` line 19, which uses the server's `TenancyErrors.NoMembership`, not a test constant.
So turning a test `const` into `static readonly` breaks no attribute; if the grep finds another line, stop and report it.

How each kind of line changes:
- `AccountApi.cs` lines 15 and 16: `public static readonly string InvalidRequest = ErrorJson.Of("invalid_request");` and the same for
  `InvalidToken` (a `const` cannot call a method; change every `const` that becomes a call into `static readonly`, and in a test class a
  `private const` into `private static readonly`). The same for `SignupApi.cs` 14 and 15, `InviteAcceptTests` 19, `TenantClaimsTests` 15,
  `UnverifiedLoginTests` 14 and the three `WeakRules` constants.
- `LockoutApi.cs` line 35: `Assert.Equal(ErrorJson.WithRetry("too_many_attempts", seconds), raw);`
- `RateLimitApi.cs` line 51: `Assert.Equal(ErrorJson.WithRetry("too_many_requests", seconds), raw);`
- `TenancyApi.cs` line 103: `Assert.Equal(ErrorJson.Of(code), raw);`
- `ResetPasswordTests` 278: `ErrorJson.WeakPassword(rules)`; the other weak-password lines:
  `ErrorJson.WeakPassword("""["too_short","requires_upper","requires_digit"]""")`.
- `SwitchTests` 177 keeps `Assert.EndsWith` with `ErrorJson.Of("not_found")`.
- `ErrorHandlingMiddlewareTests` line 83 (`run.Body`, a unit run of the middleware): `ErrorJson.Of("invalid_request")`.
- Every other line: the literal becomes `ErrorJson.Of("<the code in the literal>")`.

After the edit, `grep -rn '"""{"error"' tests/` prints exactly Task 5's 6 lines (`Infrastructure/SessionApi.cs` 86,
`SessionResponseHandlerTests` 42 and 57, `SwitchRequestTests` 288 and 362, `RefreshOutageTests` 27) and
`grep -rn '{\\"error\\"' tests/` prints nothing. Any other line left is a missed pin: change it.

- [ ] **Step 2: Run the tests and see them fail**

Build; run `--filter-class "*ErrorBodyTests"`. Expected: every case fails on the member list (`docs_url` missing). Run the classes whose
pins you changed: they fail the same way.

- [ ] **Step 3: Write the code**

Each writer appends `docs_url` as the last member of its anonymous object; the global snake_case policy keeps the name:

```csharp
// ApiResults.Error
new AccountResults.NoStoreResult(TenancyErrors.StatusOf(code), new { error = code, docs_url = ErrorCatalog.DocsUrl(code) });

// AccountResults (add `using Auth.Server.Api;`)
new { error = InvalidRequestError, docs_url = ErrorCatalog.DocsUrl(InvalidRequestError) }
new { error = InvalidTokenError, docs_url = ErrorCatalog.DocsUrl(InvalidTokenError) }
new { error = WeakPasswordError, rules, docs_url = ErrorCatalog.DocsUrl(WeakPasswordError) }
new { error = EmailNotVerifiedError, docs_url = ErrorCatalog.DocsUrl(EmailNotVerifiedError) }
new { error = NoMembershipError, docs_url = ErrorCatalog.DocsUrl(NoMembershipError) }

// ErrorHandlingMiddleware, lines 69, 74, 78
new { error = InvalidRequest, docs_url = ErrorCatalog.DocsUrl(InvalidRequest) }
new { error = TemporarilyUnavailable, docs_url = ErrorCatalog.DocsUrl(TemporarilyUnavailable) }
new { error = InternalError, docs_url = ErrorCatalog.DocsUrl(InternalError) }

// TooManyAttemptsResult line 25, TooManyRequestsResult line 22
new { error = Error, retry_after_seconds = seconds, docs_url = ErrorCatalog.DocsUrl(Error) }
new { error = TenancyErrors.TooManyRequests, retry_after_seconds = seconds, docs_url = ErrorCatalog.DocsUrl(TenancyErrors.TooManyRequests) }

// LoginEndpoint line 146
new { error = InvalidCredentialsError, docs_url = ErrorCatalog.DocsUrl(InvalidCredentialsError) }

// ApiKeyEndpoints line 202
private static AccountResults.NoStoreResult Error(int status, string code) =>
    new AccountResults.NoStoreResult(status, new { error = code, docs_url = ErrorCatalog.DocsUrl(code) });
```

Update the doc comments of these writers that quote the body (`{"error":"<code>"}`) to the new body.

- [ ] **Step 4: Run the tests and see them pass**

Build. Iterate on classes, not on the suite (the suite takes 20 to 40 minutes):
1. `--filter-class "*ErrorBodyTests"` plus one `--filter-class "*<Class>"` for each test class of the pin list (log
   `.superpowers/sprint-ai/logs/0022-task4-classes.log`).
2. The classes that call the changed helpers: list them with
   `grep -rlE "AccountApi\.|LockoutApi\.|RateLimitApi\.|SignupApi\.|TenancyApi\." tests/Auth.IntegrationTests --include=*Tests.cs` and
   run them the same way (log `0022-task4-helpers.log`). These include `RefreshOutageTests` and `SwitchRequestTests`, whose Task 5 lines
   must still pass unchanged here.
3. One full run at the end, in the background (log `.superpowers/sprint-ai/logs/0022-task4-suite.log`). Expected: every test passes.

A failure on a line of the pin list: fix the edit. A failure on a pin that is not in the list, or on one of Task 5's six lines: stop
and report it with the class, line and body; do not change it.

**Teeth:** (1) Drop `docs_url` from `ApiResults.Error`: `ApiResults_Error_writes_docs_url` and `JsonCharsetGuard_unsupported_media_type`
fail. (2) Put `docs_url` before `rules` in `WeakPassword`: `AccountResults_weak_password_keeps_its_rules` fails on the member order.
(3) Drop `retry_after_seconds` from `TooManyRequestsResult`: `TooManyRequests_keeps_retry_after` fails.

- [ ] **Step 5: Hand back.** Commit message: `feat(errors): every JSON error answer links the code's section of the error page`

---

### Task 5: `docs_url` on the token endpoints

Criterion 8 (the token endpoints), 13.

**Files:**
- Create: `src/Auth.Server/Tokens/DocsUrlResponseHandler.cs`
- Modify: `src/Auth.Server/Tokens/OpenIddictSetup.cs` (register after `LoginResponseShaper`, line 108),
  `src/Auth.Server/Sessions/SessionResponseHandler.cs` (`WriteCompactAsync`, line 95), `tests/Auth.IntegrationTests/ErrorBodyTests.cs`
  (new cases)
- Modify tests (M6): exactly the 6 pins in 4 files written by `SessionResponseHandler.WriteCompactAsync`, file and line on `46ef00c`:
  `Infrastructure/SessionApi.cs` 86 (`invalid_grant`), `SessionResponseHandlerTests.cs` 42 (`temporarily_unavailable`) and 57
  (`invalid_grant`), `SwitchRequestTests.cs` 288 (`invalid_grant`) and 362 (`temporarily_unavailable`), `RefreshOutageTests.cs` 27
  (`temporarily_unavailable`, the refresh outage of `AssertUnavailableAsync`). Sign-in's `email_not_verified` and `no_membership` are
  `AccountResults` bodies and were changed in Task 4. No exact-body pin of an OpenIddict body (with `error_description`) exists.
- Must not touch: `LoginResponseShaper` (it leaves errors alone and stays so), the HTTP writers of Task 4

**Interfaces:**
- Consumes: `ErrorCatalog.TryGetDocsUrl` (Task 3), `ErrorJson`, `ErrorBodyTests.AssertBodyAsync` (Task 4).
- Produces: `DocsUrlResponseHandler.Descriptor`, `internal static bool IsDocumentedTokenPath(PathString path)`.

- [ ] **Step 1: Pin the 0.6.0 token bodies (the spec's "To verify")**

Before any production change, add to `ErrorBodyTests` one probe case per path that writes what OpenIddict answers today, then turn each
into the case of Step 2. Requests (copy the client setup from `LoginRequestTests` and `SwitchRequestTests`):

| Case | Request | 0.6.0 answer to confirm |
| --- | --- | --- |
| `Login_without_a_password_is_invalid_request` | `POST /auth/login`, JSON `{"email":"a@example.com"}` | 400 `invalid_request` with `error_description` |
| `Login_with_a_form_body_is_invalid_request` | `POST /auth/login`, form `grant_type=client_credentials` | 400 `invalid_request` with `error_description` (Task 3, Step 0) |
| `Login_with_an_unknown_client_id` | `POST /auth/login`, JSON `{"email":"a@example.com","password":"x","client_id":"nobody"}` | 401 `invalid_credentials`: the client id is ignored (Task 3, Step 0) |
| `Refresh_without_a_cookie_is_invalid_grant` | `POST /auth/refresh`, no cookie | 401, exactly `{"error":"invalid_grant"}` (`SessionApi`) |
| `Refresh_with_a_get_is_invalid_request` | `GET /auth/refresh` | 400 `invalid_request` through OpenIddict's writer |
| `Switch_without_a_cookie_is_invalid_grant` | `POST /auth/session/switch` with a JSON body, no cookie | 401 `invalid_grant` |
| `Signup_complete_without_a_ticket` | `POST` to `SignupCompleteEndpoint.Path`, JSON `{}` | record status and code |
| `Provider_exchange_without_a_ticket` | `POST` to `ProviderPaths.Exchange`, JSON `{}` | record |
| `Provider_link_without_a_ticket` / `Provider_finish_without_a_ticket` | `ProviderPaths.Link`, `ProviderPaths.Finish`, JSON `{}` | record |
| `Unlink_without_a_session` / `Password_change_without_a_session` | `SettingsRequestHandler.UnlinkPath`, `PasswordPath`, JSON `{}` | record |

Write each probe as `Assert.Equal(<the body you observe>, raw)` with the status, run it against the unchanged code, and keep the observed
body as the 0.6.0 reference in a comment above the case. Observed values win over the table; list in the report each row whose answer
differed from the table. An answer of `invalid_client` or `unsupported_grant_type` contradicts Task 3's Step 0: stop and report it. Run the probes once more after a
rebuild to see they are stable.

- [ ] **Step 2: Turn the probes into failing cases**

Each case now calls `AssertBodyAsync(response, <observed status>, <observed code>, <observed other members, in their order, with their
values>)`. For OpenIddict's own bodies the other members are `error_description` and, where present, `error_uri`, copied as observed.
Change the pins: `SessionApi.cs` line 86 to `Assert.Equal(ErrorJson.Of("invalid_grant"), raw);`, `SessionResponseHandlerTests` lines 42
and 57, `SwitchRequestTests` lines 288 and 362 and `RefreshOutageTests` line 27 to `ErrorJson.Of(...)`. Build, run
`--filter-class "*ErrorBodyTests" --filter-class "*SessionResponseHandlerTests" --filter-class "*SwitchRequestTests"
--filter-class "*RefreshTests" --filter-class "*RefreshOutageTests"`. Expected: the token
cases fail on the member list.

- [ ] **Step 3: Write the code**

`src/Auth.Server/Tokens/DocsUrlResponseHandler.cs`:

```csharp
using Auth.Server.Account;
using Auth.Server.Api;
using Auth.Server.Login;
using Auth.Server.Providers;
using Auth.Server.Sessions;
using Auth.Server.Signup;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Http;
using OpenIddict.Server;

namespace Auth.Server.Tokens;

/// <summary>
/// Adds <c>docs_url</c> to the error answers OpenIddict writes on our nine token paths (spec 0022, B1). It runs after
/// <see cref="LoginResponseShaper"/> and before OpenIddict serializes the response. Another token endpoint (a future OAuth token endpoint)
/// keeps OpenIddict's answer; a code outside the catalog gets no field. The refresh and switch answers that
/// <c>SessionResponseHandler</c> writes itself get the field there, since this handler does not run for them.
/// </summary>
public sealed class DocsUrlResponseHandler : IOpenIddictServerHandler<OpenIddictServerEvents.ApplyTokenResponseContext>
{
    public const string Parameter = "docs_url";

    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<OpenIddictServerEvents.ApplyTokenResponseContext>()
            .UseSingletonHandler<DocsUrlResponseHandler>()
            .SetOrder(LoginResponseShaper.Descriptor.Order + 100)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    internal static bool IsDocumentedTokenPath(PathString path) =>
        JsonLoginRequestHandler.IsLoginPath(path) || RefreshRequestHandler.IsRefreshPath(path) || SessionPaths.IsSwitchPath(path)
        || SignupCompleteRequestHandler.IsCompletePath(path) || ProviderRequestHandler.IsProviderTokenPath(path)
        || SettingsRequestHandler.IsSettingsTokenPath(path);

    public ValueTask HandleAsync(OpenIddictServerEvents.ApplyTokenResponseContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var path = context.Transaction.GetHttpRequest()?.Path ?? default;
        if (IsDocumentedTokenPath(path) && ErrorCatalog.TryGetDocsUrl(context.Response.Error, out var url))
        {
            context.Response[Parameter] = url;
        }

        return ValueTask.CompletedTask;
    }
}
```

Check that the order lands before `ProcessJsonResponse` (`LoginResponseShaper` sits 1000 below it, this handler 900 below). If
`IsProviderTokenPath` does not cover all three provider paths (exchange, link, finish), add the missing helper call; the probe cases of
link and finish prove it.

`OpenIddictSetup.cs`, after `options.AddEventHandler(LoginResponseShaper.Descriptor);`:

```csharp
                // ...and add docs_url to the error answers of these nine paths (spec 0022, B1).
                options.AddEventHandler(DocsUrlResponseHandler.Descriptor);
```

`SessionResponseHandler.WriteCompactAsync`, before `JsonSerializer.SerializeAsync`:

```csharp
        if (ErrorCatalog.TryGetDocsUrl(body.Error, out var url))
        {
            body[DocsUrlResponseHandler.Parameter] = url;   // this writer ends the request, so the docs_url handler never sees it
        }
```

- [ ] **Step 4: Run the tests and see them pass**

Build; run the classes of Step 2, then the classes that call `SessionApi` (list them with
`grep -rl "SessionApi\." tests/Auth.IntegrationTests --include=*Tests.cs`; log `0022-task5-classes.log`). Then one full run in the
background (log `.superpowers/sprint-ai/logs/0022-task5-suite.log`). `grep -rn '"""{"error"' tests/` now prints nothing. A failure on a
pin outside the six: stop and report it with the class, line and body. Expected at the end: the whole suite passes; quote its total
line.

**Teeth:** (1) Unregister `DocsUrlResponseHandler`: the login and switch-`GET` cases fail, the refresh `invalid_grant` case passes (it is
`WriteCompactAsync`'s). (2) Remove the block in `WriteCompactAsync`: `Refresh_without_a_cookie_is_invalid_grant` and
`SessionResponseHandlerTests` fail. (3) Drop `SettingsRequestHandler.IsSettingsTokenPath` from `IsDocumentedTokenPath`: the unlink and
password cases fail.

- [ ] **Step 5: Hand back.** Commit message: `feat(errors): the token endpoints' error answers link the error page too`

---

### Task 6: OpenAPI schemas, the snapshot, the release check

Criteria 6, 7 (the C# half), 23 (the C# half).

**Files:**
- Modify: `src/Auth.Server/Api/EndpointMetadata.cs` (lines 8 and 11), `src/Auth.Server/Api/AccountContracts.cs` (line 28),
  `src/Auth.Server/Api/OpenApiSetup.cs` (a schema transformer in `AddOpenApi`, line 34; the info description, line 73;
  `WithTooManyRequests`, line 119), `tests/Auth.IntegrationTests/OpenApiTests.cs` (lines 419 to 421, one new case), `.gitattributes`
- Create: `docs/api/openapi.json`, `scripts/openapi-snapshot.sh`, `tests/Auth.IntegrationTests/OpenApiSnapshotTests.cs`,
  `tests/Auth.IntegrationTests/OpenApiReleaseCheck.cs`, `tests/Auth.IntegrationTests/OpenApiReleaseCheckTests.cs`
- Must not touch: `Info.Version` (`v1`), the served path, the `"Error: " + codes` descriptions

**Interfaces:**
- Produces: `OpenApiReleaseCheck.Evaluate(string changelogText, Func<string, string?> readSiteFile, JsonNode snapshot)` returning
  `string?` (null when it passes, else the message); `readSiteFile` takes a path relative to `site/` such as `openapi/0.7.0.json` and
  returns null for a missing file. The snapshot file `docs/api/openapi.json` (Task 13 names it in `releases.md`).

- [ ] **Step 1: Write the failing tests**

`OpenApiTests.cs` lines 419 to 421 become (the helper sorts names):

```csharp
        Assert.Equal(["docs_url", "error", "retry_after_seconds"], Properties("TooManyAttemptsBody"));
        Assert.Equal(["docs_url", "error", "rules"], Properties("WeakPasswordBody"));
        Assert.Equal(["docs_url", "error"], Properties("ErrorBody"));
```

and a new case:

```csharp
    [Fact]
    public async Task Every_error_answer_with_a_JSON_body_requires_docs_url()   // spec 0022, B3
    {
        await using var factory = new AuthAppFactory(postgres, keys).WithApiKeys();
        var document = await DescriptionAsync(factory);
        var schemas = document["components"]!["schemas"]!.AsObject();
        var checkedCount = 0;

        foreach (var (key, operation) in Operations(document))
        {
            foreach (var (status, response) in operation["responses"]!.AsObject())
            {
                if (status[0] is not ('4' or '5') || response!["content"]?["application/json"]?["schema"] is not JsonObject schema)
                {
                    continue;
                }

                if (schema["$ref"] is JsonValue reference)
                {
                    schema = schemas[((string)reference!).Split('/')[^1]]!.AsObject();
                }

                Assert.True(schema["properties"]?["docs_url"] is not null, $"{key} {status}: no docs_url property");
                Assert.Contains("docs_url", schema["required"]!.AsArray().Select(n => (string?)n));
                checkedCount++;
            }
        }

        Assert.True(checkedCount > 50, $"only {checkedCount} error answers were checked");
    }
```

and the info-description pin, wherever `OpenApiTests` reads `info.description` (if no case does, add this one):

```csharp
    [Fact]
    public async Task The_description_names_the_new_error_shape()
    {
        await using var factory = new AuthAppFactory(postgres, keys);
        var description = (string)(await DescriptionAsync(factory))["info"]!["description"]!;
        Assert.Contains("""Errors are `{"error":"<code>","docs_url":"<address of the code's section>"}`; some add fields named in the response.""", description);
    }
```

`tests/Auth.IntegrationTests/OpenApiReleaseCheckTests.cs`:

```csharp
using System.Text.Json.Nodes;

namespace Auth.IntegrationTests;

/// <summary>Spec 0022, A3 and criterion 7: the release copy of the OpenAPI document, on fixture changelogs.</summary>
public sealed class OpenApiReleaseCheckTests
{
    private static readonly JsonNode Snapshot = JsonNode.Parse("""{"openapi":"3.1.1","info":{"version":"v1"}}""")!;
    private const string Equal = """{ "info": { "version": "v1" }, "openapi": "3.1.1" }""";   // same document, other layout
    private const string Different = """{"openapi":"3.1.1","info":{"version":"v2"}}""";

    private static Func<string, string?> Site(Dictionary<string, string> files) => path => files.GetValueOrDefault(path);

    [Fact]
    public void A_release_heading_without_its_copy_fails_with_the_copy_command()
    {
        var message = OpenApiReleaseCheck.Evaluate("# Changelog\n\n## 0.7.0 - 2026-12-07\n", Site([]), Snapshot);
        Assert.NotNull(message);
        Assert.Contains("site/openapi/0.7.0.json", message);
        Assert.Contains("cp docs/api/openapi.json site/openapi/0.7.0.json", message);
    }

    [Fact]
    public void A_release_heading_with_a_different_copy_fails_naming_it()
    {
        var message = OpenApiReleaseCheck.Evaluate("## 0.7.0 - 2026-12-07\n", Site(new() { ["openapi/0.7.0.json"] = Different }), Snapshot);
        Assert.NotNull(message);
        Assert.Contains("site/openapi/0.7.0.json differs from docs/api/openapi.json", message);
    }

    [Fact]
    public void A_release_heading_with_an_equal_copy_passes() =>
        Assert.Null(OpenApiReleaseCheck.Evaluate("## 0.7.0 - 2026-12-07\n", Site(new() { ["openapi/0.7.0.json"] = Equal }), Snapshot));

    [Fact]
    public void A_later_release_is_checked_too() =>
        Assert.NotNull(OpenApiReleaseCheck.Evaluate("## 0.10.0 - 2027-03-01\n", Site([]), Snapshot));

    [Theory]
    [InlineData("## Unreleased\n\n## 0.6.0 - 2026-12-06\n")]
    [InlineData("## 0.6.0 - 2026-12-06\n")]
    [InlineData("## python-v0.3.0 - 2026-12-07\n\n## 0.7.0 - 2026-12-07\n")]
    public void Other_first_headings_pass_with_nothing_compared(string changelog) =>
        Assert.Null(OpenApiReleaseCheck.Evaluate(changelog, _ => throw new InvalidOperationException("nothing may be read"), Snapshot));
}
```

`tests/Auth.IntegrationTests/OpenApiSnapshotTests.cs`:

```csharp
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Auth.IntegrationTests.Infrastructure;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0022, A3 and criterion 6: docs/api/openapi.json is the document a Production host serves with deploy/auth.yaml. With
/// AUTH_CORE_OPENAPI_WRITE=1 the test rewrites the file and fails, so write mode never passes silently.
/// </summary>
public sealed class OpenApiSnapshotTests(PostgresFixture postgres, KeyMaterialFixture keys)
{
    private const string WriteVariable = "AUTH_CORE_OPENAPI_WRITE";

    private static string RepositoryFile(string relative)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Auth-Core.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, relative);
    }

    /// <summary>Two-space indentation, \n line ends whatever the operating system, a final newline.</summary>
    internal static string Serialize(JsonNode document)
    {
        var options = new JsonWriterOptions { Indented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, options))
        {
            document.WriteTo(writer);
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    [Fact]
    public async Task The_served_document_equals_the_snapshot()
    {
        await using var factory = new AuthAppFactory(postgres, keys)
            .WithEnvironment("Production")
            .WithManifest(File.ReadAllText(RepositoryFile("deploy/auth.yaml")));
        using var client = factory.CreateClient();
        var served = JsonNode.Parse(await client.GetStringAsync("/auth/openapi/v1.json", TestContext.Current.CancellationToken))!;
        var path = RepositoryFile("docs/api/openapi.json");

        if (Environment.GetEnvironmentVariable(WriteVariable) == "1")
        {
            await File.WriteAllTextAsync(path, Serialize(served), new UTF8Encoding(false), TestContext.Current.CancellationToken);
            Assert.Fail("the snapshot was rewritten: review and commit it");
        }

        Assert.True(File.Exists(path), "docs/api/openapi.json is missing: run scripts/openapi-snapshot.sh");
        var snapshot = JsonNode.Parse(await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken))!;
        Assert.True(JsonNode.DeepEquals(served, snapshot), "the served document differs from docs/api/openapi.json: run scripts/openapi-snapshot.sh, review and commit");
    }

    [Fact]
    public void The_real_changelog_passes_the_release_check()   // the release-day check of criterion 7
    {
        var snapshot = JsonNode.Parse(File.ReadAllText(RepositoryFile("docs/api/openapi.json")))!;
        var changelog = File.ReadAllText(RepositoryFile("CHANGELOG.md"));
        string? ReadSite(string relative)
        {
            var file = RepositoryFile(Path.Combine("site", relative));
            return File.Exists(file) ? File.ReadAllText(file) : null;
        }

        Assert.Null(OpenApiReleaseCheck.Evaluate(changelog, ReadSite, snapshot));
    }
}
```

- [ ] **Step 2: Run the tests and see them fail**

Build. Expected: the build fails on `OpenApiReleaseCheck`. After Step 3's `OpenApiReleaseCheck.cs` only: the three schema pins, the new
`OpenApiTests` cases and `The_served_document_equals_the_snapshot` (no file) fail.

- [ ] **Step 3: Write the code**

`tests/Auth.IntegrationTests/OpenApiReleaseCheck.cs`:

```csharp
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Auth.IntegrationTests;

/// <summary>Spec 0022, A3: at a server release 0.7.0 or later, site/openapi/&lt;version&gt;.json must equal docs/api/openapi.json.</summary>
public static partial class OpenApiReleaseCheck
{
    private static readonly Version First = new(0, 7, 0);

    [GeneratedRegex(@"^## (?<heading>\S+)", RegexOptions.Multiline)]
    private static partial Regex Heading();

    public static string? Evaluate(string changelogText, Func<string, string?> readSiteFile, JsonNode snapshot)
    {
        ArgumentNullException.ThrowIfNull(changelogText);
        ArgumentNullException.ThrowIfNull(readSiteFile);
        var match = Heading().Match(changelogText);
        if (!match.Success || !Version.TryParse(match.Groups["heading"].Value, out var version) || version.Build < 0 || version < First)
        {
            return null;   // ## Unreleased, ## python-v..., an older server version: nothing to compare
        }

        var name = $"{version.Major}.{version.Minor}.{version.Build}";
        var text = readSiteFile($"openapi/{name}.json");
        if (text is null)
        {
            return $"site/openapi/{name}.json is missing for the release heading ## {name}: run `cp docs/api/openapi.json site/openapi/{name}.json` and commit it with the heading.";
        }

        return JsonNode.DeepEquals(JsonNode.Parse(text), snapshot)
            ? null
            : $"site/openapi/{name}.json differs from docs/api/openapi.json: copy the snapshot again.";
    }
}
```

`EndpointMetadata.cs` line 8: `public sealed record ErrorBody(string Error, string DocsUrl);`; line 11:
`public sealed record WeakPasswordBody(string Error, IReadOnlyList<string> Rules, string DocsUrl);`. `AccountContracts.cs` line 28:
`public sealed record TooManyAttemptsBody(string Error, int RetryAfterSeconds, string DocsUrl);`. Nothing constructs these records (they
describe the answers); if the build shows a constructor call, add the `DocsUrl` argument with `ErrorCatalog.DocsUrl(...)`.

`OpenApiSetup.AddOpenApi`, next to the two transformers (line 34):

```csharp
            // Spec 0022, B3: docs_url is in every error body, so the schemas require it.
            options.AddSchemaTransformer((schema, context, _) =>
            {
                var type = context.JsonTypeInfo.Type;
                if ((type == typeof(ErrorBody) || type == typeof(WeakPasswordBody) || type == typeof(TooManyAttemptsBody))
                    && schema.Properties?.ContainsKey("docs_url") == true)
                {
                    schema.Required ??= new HashSet<string>();
                    schema.Required.Add("docs_url");
                }

                return Task.CompletedTask;
            });
```

(Microsoft.OpenApi v2: `Required` is an `ISet<string>`; if the build says otherwise, use the type the compiler names.)

`WithTooManyRequests` (line 119): the hand-built schema gains a third property `["docs_url"] = new OpenApiSchema { Type =
JsonSchemaType.String }` written like its two neighbours, and `Required` holds `docs_url` (and the two it holds today, if it lists them).
The info description (line 73): the sentence `Errors are \`{"error":"<code>"}\`; ...` becomes
`Errors are \`{"error":"<code>","docs_url":"<address of the code's section>"}\`; some add fields named in the response.` with the rest
of the description unchanged.

`scripts/openapi-snapshot.sh` (LF, executable bit set with `git update-index --chmod=+x` by the orchestrator; say so in the report).
The test fails on purpose after it writes the file, so its exit code says nothing. The script therefore keeps the whole output in
`artifacts/openapi-snapshot.log` (git-ignored through `artifacts/`) and fails loudly unless three things hold: the run's summary line
counts at least one test, the log holds the test's own message `the snapshot was rewritten`, and the file exists afterwards. It says
"rewritten" only when the file's bytes changed. The summary line is matched in English (`total: N`) and Polish (`suma: N`), because the
test platform prints it in the machine's language; a run with no summary line counts as 0 tests.

```bash
#!/usr/bin/env bash
# Rewrites docs/api/openapi.json from a Production host with deploy/auth.yaml (spec 0022, A3). Run it before a release and whenever
# OpenApiSnapshotTests fails; then review the diff and commit it. It needs Docker for the test database.
# The test fails on purpose after writing the file, so this script checks the log instead of the exit code.
set -euo pipefail
cd "$(dirname "$0")/.."
target=docs/api/openapi.json
mkdir -p artifacts
log=artifacts/openapi-snapshot.log

fail() {
  echo "openapi-snapshot: $1" >&2
  echo "--- last 40 lines of $log ---" >&2
  tail -n 40 "$log" >&2 || true
  exit 1
}

before=""
if [ -f "$target" ]; then before=$(sha256sum "$target" | cut -d' ' -f1); fi

dotnet build Auth-Core.slnx -v q -nologo > "$log" 2>&1 || fail "the build failed"

set +e
AUTH_CORE_OPENAPI_WRITE=1 dotnet test --project tests/Auth.IntegrationTests --no-build \
  --filter-class "*OpenApiSnapshotTests" --max-threads 2 2>&1 | tee -a "$log"
set -e

count=$(grep -Eo '(total|suma): [0-9]+' "$log" | tail -n 1 | grep -Eo '[0-9]+' || true)
if [ -z "$count" ] || [ "$count" -eq 0 ]; then fail "no test ran (summary count ${count:-missing})"; fi
grep -q "the snapshot was rewritten" "$log" || fail "the test did not write the snapshot (a different failure, see the log)"
[ -f "$target" ] || fail "$target does not exist after the run"

after=$(sha256sum "$target" | cut -d' ' -f1)
if [ "$before" = "$after" ]; then
  echo "$target unchanged: nothing to commit. Log: $log"
else
  git --no-pager diff --stat -- "$target"
  echo "$target rewritten: review the diff above and commit it. Log: $log"
fi
```

The run uses `--filter-class "*OpenApiSnapshotTests"`: the class's second test (`The_real_changelog_passes_the_release_check`) only
reads files, so it cannot change the result, and the summary then counts 2. Teeth for the script (run once, report the three outputs):
(1) rename the filter to `*NoSuchTests`: the script exits 1 with "no test ran"; (2) stop Docker Desktop: it exits 1 with "the test did
not write the snapshot"; (3) run it twice with no code change: the second run prints "unchanged". Restore everything after each.

`.gitattributes` gains:

```
docs/api/*.json text eol=lf
site/openapi/*.json text eol=lf
```

Write the snapshot: `bash scripts/openapi-snapshot.sh`, then open `docs/api/openapi.json` and check by eye: `"version": "v1"`, every
error schema has `docs_url`, no absolute host name other than what the test host serves (if a `servers` entry holds a test address,
stop and report: the snapshot must not depend on the test host).

- [ ] **Step 4: Run the tests and see them pass**

Build; run `--filter-class "*OpenApiTests" --filter-class "*OpenApiHardeningTests" --filter-class "*ApiKeyOpenApiTests"
--filter-class "*OpenApiSnapshotTests" --filter-class "*OpenApiReleaseCheckTests"` twice (the second run proves the snapshot is stable).
Run `git diff --stat docs/api/openapi.json` after the second run: no change.

**Teeth:** (1) Change one `ProducesError` code list in `src/Auth.Server/Api/` (add `TenancyErrors.Forbidden` to one endpoint):
`The_served_document_equals_the_snapshot` fails (restore it; the catalog test may fail too). (2) Remove the schema transformer:
`Every_error_answer_with_a_JSON_body_requires_docs_url` fails. (3) Return `null` early in `Evaluate`:
`A_release_heading_without_its_copy_fails_with_the_copy_command` fails. (4) Run `AUTH_CORE_OPENAPI_WRITE=1` on the test: it fails with
"the snapshot was rewritten".

- [ ] **Step 5: Hand back.** Commit message: `feat(openapi): docs_url in the error schemas, a committed snapshot and the release check`


---

### Task 7: The error page

Criteria 9 (the page half) and 10.

**Files:**
- Create: `docs/integration/errors.md`, `tests/Auth.IntegrationTests/ErrorDocsTests.cs`
- Modify: `tests/Auth.IntegrationTests/ErrorCatalogTests.cs` (one new test), `docs/integration/angular.md` (one paragraph in section 5)
- Must not touch: `ErrorCatalog.cs` (if the page needs a code the catalog lacks, stop and report)

**Interfaces:**
- Consumes: `ErrorCatalog.Codes`, `ErrorCatalog.CliOnly` (Task 3).
- Produces: `internal static IReadOnlyList<(string Code, string[] Lines)> ErrorDocsTests.Sections()`, used by `ErrorCatalogTests`; the page
  `docs/integration/errors.md`, whose `### <code>` headings Task 10 publishes and Task 12 reads.

- [ ] **Step 1: Write the failing tests**

`tests/Auth.IntegrationTests/ErrorDocsTests.cs`:

```csharp
using System.Text.RegularExpressions;
using Auth.Server.Api;

namespace Auth.IntegrationTests;

/// <summary>Spec 0022, B4 and criterion 10: the error page has one section per catalog code, each with its four lines.</summary>
public sealed class ErrorDocsTests
{
    private static string RepositoryFile(string relative)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Auth-Core.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, relative);
    }

    /// <summary>The <c>### </c> sections of the page in file order: the heading text and the non-empty lines up to the next heading.</summary>
    internal static IReadOnlyList<(string Code, string[] Lines)> Sections()
    {
        var text = File.ReadAllText(RepositoryFile("docs/integration/errors.md")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var sections = new List<(string, string[])>();
        foreach (var part in Regex.Split(text, "^### ", RegexOptions.Multiline).Skip(1))
        {
            var end = part.IndexOf('\n', StringComparison.Ordinal);
            var heading = (end < 0 ? part : part[..end]).Trim();
            var body = end < 0 ? "" : part[(end + 1)..];
            var next = Regex.Match(body, "^#{1,6} ", RegexOptions.Multiline);   // a later ## heading ends the section too
            if (next.Success)
            {
                body = body[..next.Index];
            }

            sections.Add((heading, body.Split('\n').Where(l => l.Length > 0).ToArray()));
        }

        return sections;
    }

    [Fact]
    public void Every_catalog_code_has_exactly_one_section_in_alphabetical_order_and_no_other_section_exists()
    {
        var headings = Sections().Select(s => s.Code).ToList();
        Assert.Equal(ErrorCatalog.Codes.Keys.Order(StringComparer.Ordinal), headings);   // names a missing, extra, doubled or misplaced code
    }

    [Fact]
    public void Every_section_has_its_Status_Cause_Fix_and_Since_lines()
    {
        foreach (var (code, lines) in Sections())
        {
            foreach (var prefix in new[] { "Status: ", "Cause: ", "Fix: ", "Since: " })
            {
                Assert.True(lines.Count(l => l.StartsWith(prefix, StringComparison.Ordinal)) == 1, $"{code}: one line starting '{prefix}'");
            }

            Assert.Matches(@"^Since: \d+\.\d+\.\d+$", lines.Single(l => l.StartsWith("Since: ", StringComparison.Ordinal)));
            foreach (var changed in lines.Where(l => l.StartsWith("Changed: ", StringComparison.Ordinal)))
            {
                Assert.Matches(@"^Changed: \d+\.\d+\.\d+: \S", changed);
            }
        }
    }

    [Fact]
    public void Status_names_exactly_the_catalog_statuses()
    {
        foreach (var (code, lines) in Sections())
        {
            var statuses = ErrorCatalog.Codes[code];
            var expected = statuses.Count == 0
                ? "Status: none (provider callback fragment)"
                : "Status: " + string.Join(", ", statuses);
            Assert.Equal(expected, lines.Single(l => l.StartsWith("Status: ", StringComparison.Ordinal)));
        }
    }
}
```

Add to `ErrorCatalogTests`:

```csharp
    [Fact]
    public void No_CliOnly_code_has_a_section_of_the_error_page()
    {
        Assert.Empty(ErrorDocsTests.Sections().Select(s => s.Code).Intersect(ErrorCatalog.CliOnly));
    }
```

- [ ] **Step 2: Run the tests and see them fail**

Build; run `--filter-class "*ErrorDocsTests" --filter-class "*ErrorCatalogTests"`. Expected: the three `ErrorDocsTests` fail with
`FileNotFoundException` for `docs/integration/errors.md`; `No_CliOnly_code_has_a_section_of_the_error_page` fails the same way.

- [ ] **Step 3: Write the page**

The page's structure. Only the code sections use `### `; everything else uses `## `, so the test sees no other section:

````markdown
# Error codes

Every JSON error answer of Auth-Core has the same shape:

```json
{"error":"no_membership","docs_url":"https://mckcieply.github.io/Auth-Core/developers/errors/#no_membership"}
```

- `error` is the code. Your code branches on it and on the HTTP status, nothing else.
- `docs_url` is the address of the code's section on this page. Log it or show it as a link; never parse it. It was added in 0.7.0.
- Some answers add fields, named in the code's section: `retry_after_seconds` on `429`, `rules` on `weak_password`.

Codes are never renamed or removed. A code whose meaning changed says so in a `Changed:` line. An empty `401` with a
`WWW-Authenticate` header (a missing or refused access token) has no body and no code.

The provider callback (sign-in with Google, Microsoft or GitHub) sends its four codes in the fragment of the redirect to your
frontend, `#error=<code>&purpose=...`, with no JSON body and no `docs_url`; they have sections here so that the frontend can link them.

## Codes

### address_mismatch

Status: 403
Cause: ...
Fix: ...
Since: 0.4.0
````

Rules for every section:

1. Order: the codes sorted by ordinal comparison (`string.CompareOrdinal`; `_` sorts before every lower-case letter). The first test's
   failure message prints the expected list in that order; copy it.
2. `Status:` exactly as the test builds it from `ErrorCatalog.Codes`.
3. `Cause:` one sentence: when Auth-Core answers this code, in terms of the request the caller made. Read the writer first:
   `grep -rn "<Constant>" src/Auth.Server --include=*.cs` for the constant of the code (for example `TenancyErrors.NoMembership`), and the
   spec that added it (`docs/superpowers/specs/`). For the OpenIddict codes, name the token request that gets it.
4. `Fix:` one or two sentences: what the integrating developer or the person does. Name the endpoint, the CLI command or the manifest key
   in code spans when there is one. A `Fix:` line may continue on the next line (the test reads the first line only).
5. `Since:` the release that added the code. Find it with:

   ```bash
   code=no_membership
   sha="$(git log -S"\"$code\"" --reverse --format=%h -- src/ | head -1)"
   git tag --contains "$sha" --sort=v:refname | grep -v '^python' | head -1
   ```

   Cross-check against the spec that introduced it (0001 to 0008 = 0.1.0; 0009 to 0011 = 0.2.0; 0015 to 0017 = 0.3.0; 0012 = 0.4.0;
   0020 = 0.5.0; 0021 = 0.6.0). The OpenIddict codes are `0.1.0`. Write the version without `v`. If the two disagree, take the tag and
   say so in the report.
6. `Changed:` only where a spec changed what the code means (for example a status added later). Do not invent one; none is required.
7. No code span with an `AUTH_...` name that is not in `deploy/.env.prod.example` or `deploy/docker-compose.prod.yml` (check-docs rule 5);
   no relative link to a file that does not exist (rule 1). Use the manifest key and the CLI command instead of an environment variable.

Three sections in full, as models for the others:

```markdown
### invalid_credentials

Status: 401
Cause: A login named an address with no account, an account without a password, or a wrong password; the answer is the same for all
three, so it does not tell whether the address has an account.
Fix: Show "Wrong email or password." Do not say which part was wrong. After repeated failures the answer becomes `429 too_many_attempts`.
Since: 0.1.0

### no_membership

Status: 403
Cause: The account is verified but belongs to no company, and the product does not allow a personal space.
Fix: Invite the user to a company (`admin invite`, or `POST /auth/org/invitations` as a company admin) or turn on
personal spaces in the manifest.
Since: 0.1.0

### too_many_attempts

Status: 429
Cause: Too many failed attempts on one account or address in a short time: logins, confirmations or password changes.
Fix: Wait the number of seconds in `retry_after_seconds` (also in the `Retry-After` header) before the next attempt, and tell the person
how long. Do not retry in a loop.
Since: 0.1.0
```

Check each model against the code before keeping it: if `no_membership` was added later than 0.1.0, the `Since:` command wins.

`docs/integration/angular.md`, section "5. Handle the answers in the interceptor's table", after the paragraph that starts "Every other answer
reaches the screen that asked", add:

```markdown
Every error body of Auth-Core also carries `docs_url`, the address of the code's section of the [error page](errors.md), for example
`{"error":"no_membership","docs_url":"https://mckcieply.github.io/Auth-Core/developers/errors/#no_membership"}`. Show `error`, or the
message your table maps it to; log `docs_url` or put it behind a "details" link; never parse it or branch on it. Only `error` and the status
are the contract.
```

- [ ] **Step 4: Run the tests and see them pass**

Build; run `--filter-class "*ErrorDocsTests" --filter-class "*ErrorCatalogTests"`. Expected: 3 + 7 pass. Run
`python scripts/check-docs.py docs/integration/errors.md docs/integration/angular.md`: exit 0.

**Teeth:** (1) Delete the `### last_login` section: `Every_catalog_code_has_exactly_one_section_in_alphabetical_order_and_no_other_section_exists`
fails naming `last_login`. (2) Change `no_membership`'s `Status: 403` to `Status: 409`: `Status_names_exactly_the_catalog_statuses` fails.
(3) Delete one `Since:` line: `Every_section_has_its_Status_Cause_Fix_and_Since_lines` fails naming the code. (4) Add a `### api_keys_disabled`
section in its alphabetical place: both the order test and `No_CliOnly_code_has_a_section_of_the_error_page` fail.

- [ ] **Step 5: Hand back.** Commit message: `docs(errors): the error page, one section per catalog code`

---

### Task 8: E2e scripts compare the new bodies

Criteria 12 and 13 (the e2e half).

**Files:**
- Modify: `scripts/e2e-api-keys.sh`, `scripts/e2e-email.sh`, `scripts/e2e-hardening.sh`, `scripts/e2e-lockout.sh`, `scripts/e2e-login.sh`,
  `scripts/e2e-notes.sh`, `scripts/e2e-orgs-create.sh`, `scripts/e2e-orgs.sh`, `scripts/e2e-private.sh`, `scripts/e2e-providers.sh`,
  `scripts/e2e-refresh.sh`, `scripts/e2e-settings.sh`, `scripts/e2e-signup.sh`, `scripts/e2e-tenancy.sh`
- Must not touch: `scripts/e2e-prod.sh`, `scripts/e2e-web.sh` (no body comparison), `clients/python/**`, `samples/**`

**Interfaces:**
- Consumes: the bodies of Tasks 4 and 5 (`docs_url` last).
- Produces: in each script, `DOCS_BASE`, `err_body` and `expect_error` as below; in `e2e-notes.sh` also `expect_api_error`. Task 9's
  e2e script copies `err_body`.

- [ ] **Step 1: Change the helpers**

In each script that has `expect_error() { expect_status "$1" "$2" "{\"error\":\"$3\"}"; }`, replace that line with:

```bash
DOCS_BASE="https://mckcieply.github.io/Auth-Core/developers/errors/#"   # spec 0022, B1: every Auth-Core error body ends with docs_url
err_body() { printf '{"error":"%s","docs_url":"%s%s"}' "$1" "$DOCS_BASE" "$1"; }
expect_error() { expect_status "$1" "$2" "$(err_body "$3")"; }
```

In a script without `expect_error` that compares a literal body (`e2e-login.sh`, `e2e-lockout.sh`, `e2e-refresh.sh`, `e2e-email.sh`), add the
first two lines after its `fail`/`pass` helpers.

`scripts/e2e-notes.sh` only (M5): also add, after `expect_error`,

```bash
# The notes service's own answers (the Python package, under /api/) keep their 0.6.0 bodies: no docs_url (spec 0022, Out of scope).
expect_api_error() { expect_status "$1" "$2" "{\"error\":\"$3\"}"; }
```

and change every `expect_error` call whose last `call` before it went to a path under `/api/` into `expect_api_error`. Calls after a
request to `/auth/` stay `expect_error`. Expected from the probe: the calls at lines 341, 343, 365, 379, 394 and 406 are `/api/` answers
(`not_found`, `forbidden`, `auth_unavailable`); check each by reading the `call` line above it.

- [ ] **Step 2: Change the literal comparisons**

Find them: `grep -n "'{\"error\"\|\^\\\\{\\\\\"error\\\\\"" scripts/e2e-*.sh`. Rewrite each by its kind:

| Kind | 0.6.0 | 0.7.0 |
| --- | --- | --- |
| Plain body | `'{"error":"invalid_credentials"}'` | `"$(err_body invalid_credentials)"` |
| A variable | `INVALID_GRANT='{"error":"invalid_grant"}'` | `INVALID_GRANT="$(err_body invalid_grant)"` |
| Weak password | `'{"error":"weak_password","rules":["too_short","requires_upper","requires_digit"]}'` | `'{"error":"weak_password","rules":["too_short","requires_upper","requires_digit"],"docs_url":"https://mckcieply.github.io/Auth-Core/developers/errors/#weak_password"}'` |
| Retry, regex | `^\{\"error\":\"too_many_attempts\",\"retry_after_seconds\":([0-9]+)\}$` | `^\{\"error\":\"too_many_attempts\",\"retry_after_seconds\":([0-9]+),\"docs_url\":\"https://mckcieply\.github\.io/Auth-Core/developers/errors/#too_many_attempts\"\}$` |

The `too_many_requests` regex of `e2e-hardening.sh` line 256 changes the same way with `#too_many_requests`. `BASH_REMATCH[1]` stays the
seconds. Comparisons by value (`val 'd["error"]'`, `grep -Eq '"error"...'`) do not change. A `pass` message that quotes the old body
(`e2e-login.sh` line 110) changes its text to name the code only: `-> 401 invalid_credentials (identical)`.

After the edit, `grep -n "{\"error\":\"[a-z_]*\"}'" scripts/e2e-*.sh` and `grep -n "\\\\\"error\\\\\":\\\\\"\$3\\\\\"}" scripts/e2e-*.sh`
must find only `expect_api_error` in `e2e-notes.sh`.

- [ ] **Step 3: Run every changed script**

**The e2e stacks.** Every stack binds host ports on 127.0.0.1, and the stacks share 8080, 8025 and 8088, so only one stack runs at a
time: tear one down before the next comes up. `.env` is the repository root's, made from `.env.example` with local values (Task 2 added
the member lines); `scripts/dev-keys.sh` has written `.secrets/` once (on Windows `MSYS2_ARG_CONV_EXCL='/CN=' scripts/dev-keys.sh`).
`B` below is `-f deploy/docker-compose.yml`, `N` is `-f samples/notes-api/compose.yml`, `W` is `-f samples/notes-web/compose.yml`,
`F` is `-f tests/Auth.FakeOidc/compose.yml`. Each row's commands run from the repository root with `export COMPOSE_PROJECT_NAME=<project>`.

| Script(s), in this order | Compose files | Project | Env file | Host ports | Up | Teardown |
| --- | --- | --- | --- | --- | --- | --- |
| `login`, `refresh`, `lockout`, `email`, `tenancy`, `signup`, `private`, `orgs`, `orgs-create` | `B` | `auth-core-hardening` | `.env` | 8080, 8025 | `docker compose B --env-file .env down -v`, then `AUTH_RATE_LIMIT_ENABLED=false docker compose B --env-file .env up -d --build` | none between them; the stack stays for `hardening` |
| `hardening` (after the row above, same stack) | `B` | `auth-core-hardening` | `.env` | 8080, 8025 | `docker compose B --env-file .env up -d` (recreates `auth` with the default limits) | `docker compose B --env-file .env down -v` |
| `notes`, then `api-keys` | `B N F` | `auth-core-notes` | `.env` (with `NOTES_DB_PASSWORD`, `AUTH_API_KEYS_VERIFIER_SECRET`, `AUTH_API_KEYS_REFUSALS_PER_MINUTE` blank) | 8080, 8025, 8088, 8099 | `docker compose B N F --env-file .env down -v`; `e2e-notes.sh` brings the stack up itself; `api-keys` reuses it | `docker compose B N F --env-file .env down -v` |
| `providers` | `B N W F` | `auth-core-providers` | `.env` (with `NOTES_DB_PASSWORD`) | 8080, 8025, 8088, 8443, 8099 | `docker compose B N W F --env-file .env down -v`, then `AUTH_RATE_LIMIT_ENABLED=false docker compose B N W F --env-file .env up -d --build` | `docker compose B N W F --env-file .env down -v` |
| `settings` | `B N W F` | `auth-core-settings` | `.env` (with `NOTES_DB_PASSWORD`) | 8080, 8025, 8088, 8443, 8099 | as `providers`, with its own project | `docker compose B N W F --env-file .env down -v` |
| `web` (Task 14 only; no body comparison) | `B N W F` | `auth-core-web` (the script refuses another stack of that name) | `.env` (with `NOTES_DB_PASSWORD` and the unverified user) | 8080, 8025, 8088, 8443, 8099 | the script removes, starts and seeds its stack per browser project | the script stops it at the end |
| `prod` (Task 14 only; no body comparison) | `deploy/docker-compose.prod.yml` and `scripts/prod-test.compose.yml` | `auth-core-prodtest` (the script refuses another) | a temporary `prod.env` the script writes | 8080, 8443, 8025 | the script builds the image and starts the stack from an empty volume | the script runs `down -v` on its project |
| `dev-stack` (Task 9; Task 14 on clean Docker state) | the files `scripts/dev-stack.sh` uses | `auth-core-dev-e2e` | a temporary `.env` (`DEV_STACK_ENV_FILE`) | 8080, 8025, 8088, 8443, 8099 | the script itself | the script's trap runs `down -v` |

Run the rows of this task (the first five) in order, each script in the background with its own log, and wait for each:

```bash
mkdir -p .superpowers/sprint-ai/logs
run() { echo "== e2e-$1"; bash "scripts/e2e-$1.sh" > ".superpowers/sprint-ai/logs/0022-task8-e2e-$1.log" 2>&1; echo "exit $?"; }
B="-f deploy/docker-compose.yml"; N="-f samples/notes-api/compose.yml"; W="-f samples/notes-web/compose.yml"; F="-f tests/Auth.FakeOidc/compose.yml"

export COMPOSE_PROJECT_NAME=auth-core-hardening
docker compose $B --env-file .env down -v
AUTH_RATE_LIMIT_ENABLED=false docker compose $B --env-file .env up -d --build
for s in login refresh lockout email tenancy signup private orgs orgs-create; do run "$s"; done
docker compose $B --env-file .env up -d
run hardening
docker compose $B --env-file .env down -v

export COMPOSE_PROJECT_NAME=auth-core-notes
docker compose $B $N $F --env-file .env down -v
run notes; run api-keys
docker compose $B $N $F --env-file .env down -v

for p in providers settings; do
  export COMPOSE_PROJECT_NAME="auth-core-$p"
  docker compose $B $N $W $F --env-file .env down -v
  AUTH_RATE_LIMIT_ENABLED=false docker compose $B $N $W $F --env-file .env up -d --build
  run "$p"
  docker compose $B $N $W $F --env-file .env down -v
done
```

Expected: every script ends with exit 0 and its last `PASS` line. A script that fails: read its log, fix the comparison if it is a
body this task owns, rerun that row from its "Up" command; a failure that is not a body comparison: stop and report it with the log's
decisive line. Then run the
package and sample tests (criterion 12), each with its log:

```bash
(cd clients/python && python -m pytest -q) > .superpowers/sprint-ai/logs/0022-task8-pytest.log 2>&1; echo "pytest exit $?"
(cd samples/notes-web && npm ci && npm test && npm run build) > .superpowers/sprint-ai/logs/0022-task8-notes-web.log 2>&1; echo "notes-web exit $?"
```

Expected: both exit 0 with no change to their files.

**Teeth:** In `ApiResults.Error` (Task 4), drop the `docs_url` member, rebuild the image, run `scripts/e2e-login.sh`: it fails at step 3
"unexpected 401 body". Restore and rebuild. In `e2e-notes.sh`, change one `expect_api_error` back to `expect_error`: the script fails at
that step, which proves the package's body has no `docs_url`.

- [ ] **Step 4: Hand back.** Commit message: `test(e2e): the scripts compare the error bodies with docs_url`

---

### Task 9: `scripts/dev-stack.sh`, its e2e script and its guide

Criteria 14, 15 and 22; Review Focus 4.

**Files:**
- Create: `scripts/dev-stack.sh`, `scripts/e2e-dev-stack.sh`, `docs/integration/dev-stack.md`
- Must not touch: the four compose files, `scripts/dev-keys.sh`, `.env.example` (Task 2 made its lines)

**Interfaces:**
- Consumes: the member seed and `Auth__DevSeed__Enabled` in the dev compose (Task 2); the bodies with `docs_url` (Tasks 4 and 5); the CLI
  output formats `list-orgs` = `id<TAB>name<TAB>members`, `list-keys` = `id<TAB>label<TAB>permissions<TAB>expiry<TAB>state` (`state` is
  `active`, `expired` or `revoked`; expiry `yyyy-MM-ddTHH:mm:ssZ`), `create-key` = three lines `id <kid>`, `key authcore_<kid>_<secret>`,
  `expires <timestamp>` (kid `[a-z0-9]{16}`, secret `[A-Za-z0-9]{43}`).
- Produces: `scripts/dev-stack.sh up|accounts|down|reset`; two test hooks read from the environment, `DEV_STACK_ENV_FILE` (default
  `<repo>/.env`) and `DEV_STACK_KEY_FILE` (default `<repo>/.secrets/dev-api-key`), so the e2e script never touches the developer's own
  `.env` or key. Task 10 publishes `docs/integration/dev-stack.md`.

Decisions of this task (not in the spec; report them): the two test hooks above; `up` also requires `AUTH_DEV_SEED_EMAIL` and
`AUTH_DEV_SEED_PASSWORD` (without them no Development company exists for the key); the e2e script checks "the admin's `GET /auth/me` lists
both companies" with `GET /auth/orgs` (M7).

- [ ] **Step 1: Write the e2e script first**

`scripts/e2e-dev-stack.sh` (LF, executable: `git update-index --chmod=+x` is the orchestrator's; set `chmod +x` locally):

```bash
#!/usr/bin/env bash
# End-to-end check of spec 0022, part C: scripts/dev-stack.sh (criteria 14, 15, 22). It runs dev-stack.sh as the Compose project
# auth-core-dev-e2e with its own key file, so the developer's own stack and .secrets/dev-api-key are not touched. Steps:
#   1. Refusals before any Docker call: COMPOSE_PROJECT_NAME=auth-core; a .env without the member lines. A .env with CRLF line ends
#      passes the .env step. (A docker stand-in on PATH records any call.)
#   2. Port 8088 held by a listener of this script (outside Compose): up stops naming the port and starts no container.
#   3. up: exit 0 and the block; the admin and the member sign in; the member's token holds notes:read and notes:write and not
#      members:manage; the admin's holds members:manage too; the unverified user gets 403 email_not_verified with docs_url; the
#      admin's GET /auth/orgs lists both companies; the printed key reads the notes (200).
#   4. A second up prints the same block (the key is reused). reset, then up: a new key that works.
#   5. The built image with only ASPNETCORE_ENVIRONMENT=Production and Auth__DevSeed__Enabled=true exits non-zero within 30 seconds
#      naming the key.
# Needs: Docker with Compose, curl, Python 3, a repo-root .env with the lines of .env.example (AUTH_DEV_SEED_MEMBER_* included), the
# dev keys in .secrets/ (scripts/dev-keys.sh), and the ports 8080, 8088, 8443, 8025 and 8099 free. Removes its project with down -v at
# the end. Prints "PASS <step>" per step; never prints a password, a token or the key.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
export COMPOSE_PROJECT_NAME=auth-core-dev-e2e
BASE_URL=http://localhost:8088
PORTS=(8080 8088 8443 8025 8099)
DOCS_BASE="https://mckcieply.github.io/Auth-Core/developers/errors/#"
err_body() { printf '{"error":"%s","docs_url":"%s%s"}' "$1" "$DOCS_BASE" "$1"; }

tmp="$(mktemp -d)"
export DEV_STACK_KEY_FILE="$tmp/dev-api-key"
LISTENER=""
compose=(docker compose -f "$root/deploy/docker-compose.yml" -f "$root/samples/notes-api/compose.yml" -f "$root/samples/notes-web/compose.yml"
  -f "$root/tests/Auth.FakeOidc/compose.yml" --env-file "$root/.env")
cleanup() {
  if [[ -n "$LISTENER" ]]; then kill "$LISTENER" 2> /dev/null || true; fi
  docker rm -f auth-core-dev-e2e-refusal > /dev/null 2>&1 || true
  "${compose[@]}" down -v > /dev/null 2>&1 || echo "WARNING: down -v of $COMPOSE_PROJECT_NAME failed; run it by hand" >&2
  rm -rf "$tmp"
}
trap cleanup EXIT

fail() { echo "FAIL $*" >&2; exit 1; }
pass() { echo "PASS $*"; }
py=python3; "$py" -c '' 2> /dev/null || py=python

held() { # held <port>: 0 when something accepts a connection on 127.0.0.1:<port>
  local rc=0
  curl -s -o /dev/null --max-time 2 "http://127.0.0.1:$1/" || rc=$?
  [[ "$rc" != "7" ]]
}

[[ -f "$root/.env" ]] || fail "missing $root/.env (copy .env.example)"
for port in "${PORTS[@]}"; do held "$port" && fail "port $port is held: stop the other stack first"; done
"${compose[@]}" down -v > /dev/null 2>&1 || true

# --- Step 1: refusals before any Docker call ----------------------------------------------------------------------------
mkdir -p "$tmp/bin"
cat > "$tmp/bin/docker" << 'EOF'
#!/usr/bin/env bash
echo "$*" >> "$DOCKER_CALLS"
exit 1
EOF
chmod +x "$tmp/bin/docker"
export DOCKER_CALLS="$tmp/docker-calls"

rc=0; COMPOSE_PROJECT_NAME=auth-core PATH="$tmp/bin:$PATH" bash "$root/scripts/dev-stack.sh" up > "$tmp/out" 2>&1 || rc=$?
[[ "$rc" != "0" ]] || fail "step 1: COMPOSE_PROJECT_NAME=auth-core was not refused"
grep -q "COMPOSE_PROJECT_NAME=auth-core" "$tmp/out" || fail "step 1: the refusal does not name the project"
[[ ! -e "$DOCKER_CALLS" ]] || fail "step 1: docker was called before the project name was refused"

grep -v -E '^AUTH_DEV_SEED_MEMBER_(EMAIL|PASSWORD)=' "$root/.env" > "$tmp/no-member.env"
rc=0; DEV_STACK_ENV_FILE="$tmp/no-member.env" PATH="$tmp/bin:$PATH" bash "$root/scripts/dev-stack.sh" up > "$tmp/out" 2>&1 || rc=$?
[[ "$rc" != "0" ]] || fail "step 1: a .env without the member lines was not refused"
grep -qx "AUTH_DEV_SEED_MEMBER_EMAIL=member@example.com" "$tmp/out" || fail "step 1: the refusal does not print the member lines to add"
[[ ! -e "$DOCKER_CALLS" ]] || fail "step 1: docker was called before the .env was checked"

"$py" -c 'import sys; d=open(sys.argv[1],"rb").read().replace(b"\r\n",b"\n"); open(sys.argv[2],"wb").write(d.replace(b"\n",b"\r\n"))' \
  "$root/.env" "$tmp/crlf.env"
rc=0; DEV_STACK_ENV_FILE="$tmp/crlf.env" PATH="$tmp/bin:$PATH" bash "$root/scripts/dev-stack.sh" up > "$tmp/out" 2>&1 || rc=$?
grep -q "lacks" "$tmp/out" && fail "step 1: a .env with CRLF line ends lost its member lines"
[[ -e "$DOCKER_CALLS" ]] || fail "step 1: a .env with CRLF line ends did not reach the port check"
rm -f "$DOCKER_CALLS"
pass "step 1: auth-core refused and a .env without the member lines refused, both before any docker call; a CRLF .env passes the .env step"

# --- Step 2: a held port ------------------------------------------------------------------------------------------------
"$py" -m http.server 8088 --bind 127.0.0.1 > /dev/null 2>&1 &
LISTENER=$!
for _ in $(seq 1 20); do held 8088 && break; sleep 0.5; done
held 8088 || fail "step 2: the listener on 8088 did not start"
rc=0; bash "$root/scripts/dev-stack.sh" up > "$tmp/out" 2>&1 || rc=$?
[[ "$rc" != "0" ]] || fail "step 2: up started while port 8088 was held"
grep -q "another stack or program holds port 8088: stop it first" "$tmp/out" || fail "step 2: the refusal does not name port 8088"
[[ -z "$(docker ps -aq --filter "label=com.docker.compose.project=$COMPOSE_PROJECT_NAME")" ]] || fail "step 2: a container was started"
kill "$LISTENER"; wait "$LISTENER" 2> /dev/null || true; LISTENER=""
pass "step 2: port 8088 held by another program: up stops naming it and starts nothing"

# --- Step 3: up, the accounts and the key -------------------------------------------------------------------------------
env_get() { local line; line="$(grep -E "^$1=" "$root/.env" | tail -n1 || true)"; line="${line#*=}"; line="${line%$'\r'}"
  if [[ "$line" =~ ^\"(.*)\"$ || "$line" =~ ^\'(.*)\'$ ]]; then line="${BASH_REMATCH[1]}"; fi; printf '%s' "$line"; }
bash "$root/scripts/dev-stack.sh" up > "$tmp/up1" 2> "$tmp/up1.err" || { tail -n 20 "$tmp/up1.err" >&2; fail "step 3: up failed"; }
grep -qx "Development values from .env; never use them elsewhere." "$tmp/up1" || fail "step 3: no warning line above the block"
KEY="$(cat "$DEV_STACK_KEY_FILE")"
[[ "$KEY" =~ ^authcore_[a-z0-9]{16}_[A-Za-z0-9]{43}$ ]] || fail "step 3: the key file does not hold one key"
grep -q "API key      $KEY   notes:read,notes:write in \"Development\", expires " "$tmp/up1" || fail "step 3: the block does not show the key"

login() { # login <name> <email-var> <password-var>: POST /auth/login; HTTP_CODE, BODY
  E2E_EMAIL="$(env_get "$2")" E2E_PASSWORD="$(env_get "$3")" "$py" -c \
    'import json,os; print(json.dumps({"email": os.environ["E2E_EMAIL"], "password": os.environ["E2E_PASSWORD"]}))' > "$tmp/$1.json"
  HTTP_CODE="$(curl -sS --max-time 20 -o "$tmp/$1.body" -w '%{http_code}' -X POST "$BASE_URL/auth/login" \
    -H 'Content-Type: application/json' --data-binary "@$tmp/$1.json")"
  BODY="$(tr -d '\r' < "$tmp/$1.body")"
}
permissions() { # permissions <body-file>: the access token's permissions claim, one per line
  "$py" -c 'import base64,json,sys; t=json.load(open(sys.argv[1]))["access_token"].split(".")[1]; print("\n".join(json.loads(base64.urlsafe_b64decode(t + "=" * (-len(t) % 4)))["permissions"]))' "$1" | tr -d '\r'
}
login admin AUTH_DEV_SEED_EMAIL AUTH_DEV_SEED_PASSWORD
[[ "$HTTP_CODE" == "200" ]] || fail "step 3: the admin's login: HTTP $HTTP_CODE"
ADMIN_TOKEN="$("$py" -c 'import json,sys; print(json.load(open(sys.argv[1]))["access_token"])' "$tmp/admin.body" | tr -d '\r')"
permissions "$tmp/admin.body" > "$tmp/admin.perms"
for p in members:manage notes:read notes:write; do grep -qx "$p" "$tmp/admin.perms" || fail "step 3: the admin's token lacks $p"; done
login member AUTH_DEV_SEED_MEMBER_EMAIL AUTH_DEV_SEED_MEMBER_PASSWORD
[[ "$HTTP_CODE" == "200" ]] || fail "step 3: the member's login: HTTP $HTTP_CODE"
permissions "$tmp/member.body" > "$tmp/member.perms"
grep -qx notes:read "$tmp/member.perms" && grep -qx notes:write "$tmp/member.perms" || fail "step 3: the member's token lacks a notes permission"
grep -qx members:manage "$tmp/member.perms" && fail "step 3: the member's token holds members:manage"
login unverified AUTH_DEV_SEED_UNVERIFIED_EMAIL AUTH_DEV_SEED_UNVERIFIED_PASSWORD
[[ "$HTTP_CODE" == "403" && "$BODY" == "$(err_body email_not_verified)" ]] || fail "step 3: the unverified user: HTTP $HTTP_CODE, unexpected body"
printf 'Authorization: Bearer %s\n' "$ADMIN_TOKEN" > "$tmp/admin.auth"
curl -sS --max-time 20 -o "$tmp/orgs" -H "@$tmp/admin.auth" "$BASE_URL/auth/orgs"
SECOND="$(env_get AUTH_DEV_SEED_SECOND_ORG_NAME)"; SECOND="${SECOND:-Beta}"
[[ "$("$py" -c 'import json,sys; print(sorted(o["name"] for o in json.load(open(sys.argv[1]))["orgs"]))' "$tmp/orgs" | tr -d '\r')" \
  == "$("$py" -c 'import sys; print(sorted(["Development", sys.argv[1]]))' "$SECOND" | tr -d '\r')" ]] || fail "step 3: GET /auth/orgs does not list both companies"
printf 'Authorization: Bearer %s\n' "$KEY" > "$tmp/key.auth"
[[ "$(curl -sS --max-time 20 -o /dev/null -w '%{http_code}' -H "@$tmp/key.auth" "$BASE_URL/api/notes")" == "200" ]] || fail "step 3: the key does not read the notes"
pass "step 3: up prints the block; admin and member sign in with their permissions; the unverified user gets 403 email_not_verified with docs_url; both companies listed; the key reads the notes"

# --- Step 4: a second up reuses the key; reset makes a new one ----------------------------------------------------------
bash "$root/scripts/dev-stack.sh" up > "$tmp/up2" 2> "$tmp/up2.err" || fail "step 4: the second up failed"
diff -q <(sed -n '/^Development values/,$p' "$tmp/up1") <(sed -n '/^Development values/,$p' "$tmp/up2") > /dev/null \
  || fail "step 4: the second up printed another block"
bash "$root/scripts/dev-stack.sh" reset > /dev/null 2>&1 || fail "step 4: reset failed"
[[ ! -e "$DEV_STACK_KEY_FILE" ]] || fail "step 4: reset left the key file"
bash "$root/scripts/dev-stack.sh" up > "$tmp/up3" 2> "$tmp/up3.err" || fail "step 4: up after reset failed"
NEW_KEY="$(cat "$DEV_STACK_KEY_FILE")"
[[ "$NEW_KEY" != "$KEY" ]] || fail "step 4: reset then up kept the old key"
printf 'Authorization: Bearer %s\n' "$NEW_KEY" > "$tmp/key.auth"
[[ "$(curl -sS --max-time 20 -o /dev/null -w '%{http_code}' -H "@$tmp/key.auth" "$BASE_URL/api/notes")" == "200" ]] || fail "step 4: the new key does not read the notes"
pass "step 4: a second up prints the same block; reset then up makes a new key that works"

# --- Step 5: the image refuses the seed opt-in outside Development ------------------------------------------------------
image="$("${compose[@]}" images -q auth | head -n1 | tr -d '\r')"
[[ -n "$image" ]] || fail "step 5: no image of the auth service"
rc=0
timeout 30 docker run --name auth-core-dev-e2e-refusal --rm -e ASPNETCORE_ENVIRONMENT=Production -e Auth__DevSeed__Enabled=true "$image" \
  > "$tmp/refusal" 2>&1 || rc=$?
[[ "$rc" != "0" && "$rc" != "124" ]] || fail "step 5: the image exited $rc (124 = still running after 30 seconds)"
grep -q "'Auth:DevSeed:Enabled' is for the Development environment only" "$tmp/refusal" || fail "step 5: the output does not name the key"
pass "step 5: the image with Production and the seed opt-in exits $rc within 30 seconds naming 'Auth:DevSeed:Enabled'"
```

`timeout` exists in Git Bash and on Linux. If `docker compose images -q` prints nothing on the installed Compose, use
`docker image inspect "${COMPOSE_PROJECT_NAME}-auth" --format '{{.Id}}'` and report it.

- [ ] **Step 2: Run it and see it fail**

`bash scripts/e2e-dev-stack.sh > .superpowers/sprint-ai/logs/0022-task9-e2e-dev-stack.log 2>&1; echo $?`. Expected: exit 1 with
"FAIL step 1: the refusal does not name the project" (`bash` of the missing script exits 127 and prints "No such file or directory",
which does not name the project).

- [ ] **Step 3: Write `scripts/dev-stack.sh`**

```bash
#!/usr/bin/env bash
# One command for a development stack (spec 0022, C1): PostgreSQL, Auth-Core, the mail catcher, the notes sample's backend and
# frontend behind Caddy, and the fake OpenID provider, with seeded accounts and an API key.
#
#   scripts/dev-stack.sh [up]     prepares, starts and seeds the stack, then prints the URLs, the accounts and the key
#   scripts/dev-stack.sh accounts prints them again; starts nothing
#   scripts/dev-stack.sh down     stops the stack; the volumes stay
#   scripts/dev-stack.sh reset    removes the stack with its volumes, and the key file
#
# Compose project: COMPOSE_PROJECT_NAME, else auth-core-dev. "auth-core" is refused: it is the plain development stack of
# deploy/docker-compose.yml. Every stack of a clone binds the ports 8080, 8088, 8443, 8025 and 8099, so up stops when another one
# holds them. .env is read line by line and never sourced. The script prints development passwords and a key: never run it against
# a .env that holds real secrets, and never reuse a development volume or .env for anything else (docs/integration/dev-stack.md).
# Test hooks: DEV_STACK_ENV_FILE (default .env) and DEV_STACK_KEY_FILE (default .secrets/dev-api-key); scripts/e2e-dev-stack.sh sets them.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
command="${1:-up}"
export COMPOSE_PROJECT_NAME="${COMPOSE_PROJECT_NAME:-auth-core-dev}"
env_file="${DEV_STACK_ENV_FILE:-$root/.env}"
key_file="${DEV_STACK_KEY_FILE:-$root/.secrets/dev-api-key}"
PORTS=(8080 8088 8443 8025 8099)
ORG=Development   # the seed's default company name (Auth:DevSeed:OrgName); deploy/docker-compose.yml does not change it

die() { echo "dev-stack: $*" >&2; exit 1; }

[[ "$COMPOSE_PROJECT_NAME" != "auth-core" ]] \
  || die "COMPOSE_PROJECT_NAME=auth-core is the plain development stack of deploy/docker-compose.yml; use another name"

compose() {
  docker compose -f "$root/deploy/docker-compose.yml" -f "$root/samples/notes-api/compose.yml" -f "$root/samples/notes-web/compose.yml" \
    -f "$root/tests/Auth.FakeOidc/compose.yml" --env-file "$env_file" "$@"
}

env_get() { # env_get KEY: the value of KEY in the env file without executing it; strips a CR and one pair of quotes
  local line
  line="$(grep -E "^$1=" "$env_file" | tail -n1 || true)"
  line="${line#*=}"
  line="${line%$'\r'}"
  if [[ "$line" =~ ^\"(.*)\"$ || "$line" =~ ^\'(.*)\'$ ]]; then line="${BASH_REMATCH[1]}"; fi
  printf '%s' "$line"
}

cli() { # cli <args>: the operator CLI in a one-off container (--rm: no stopped container keeps its output; -T: no terminal codes)
  local out
  out="$(compose run --rm -T --no-deps auth admin "$@")" || die "admin $1 failed (its message is above)"
  printf '%s\n' "${out//$'\r'/}"
}

held_by_other() { # held_by_other <port>: 0 when a program or a container of another project holds 127.0.0.1:<port>
  local projects rc=0
  projects="$(docker ps --filter "publish=$1" --format '{{.Label "com.docker.compose.project"}}' | tr -d '\r' | sort -u)"
  if [[ -n "$projects" ]]; then
    [[ "$projects" != "$COMPOSE_PROJECT_NAME" ]]
    return
  fi
  curl -s -o /dev/null --max-time 2 "http://127.0.0.1:$1/" || rc=$?
  [[ "$rc" != "7" ]]   # 7: connection refused, nobody listens
}

wait_ok() { # wait_ok <url> <seconds>: until the URL answers 200
  local deadline=$((SECONDS + $2))
  while (( SECONDS < deadline )); do
    [[ "$(curl -s -o /dev/null --max-time 3 -w '%{http_code}' "$1" || true)" == "200" ]] && return 0
    sleep 1
  done
  [[ "$(curl -s -o /dev/null --max-time 3 -w '%{http_code}' "$1" || true)" == "200" ]]
}

check_env() { # step 1
  if [[ ! -f "$env_file" ]]; then
    cp "$root/.env.example" "$env_file"
    echo "dev-stack: $env_file was missing: copied .env.example to it"
  fi
  local missing=() name
  for name in AUTH_DEV_SEED_EMAIL AUTH_DEV_SEED_PASSWORD AUTH_DEV_SEED_MEMBER_EMAIL AUTH_DEV_SEED_MEMBER_PASSWORD; do
    [[ -n "$(env_get "$name")" ]] || missing+=("$name")
  done
  if (( ${#missing[@]} )); then
    echo "dev-stack: $env_file lacks lines the seed needs. Add these lines from .env.example, then run again:" >&2
    for name in "${missing[@]}"; do grep -E "^$name=" "$root/.env.example" | tr -d '\r' >&2; done
    exit 1
  fi
}

key_line() { # key_line <org-id> <kid>: the list-keys line of the key, or nothing
  cli list-keys --org "$1" | awk -F'\t' -v id="$2" '$1 == id'
}

ensure_key() { # step 5: reuse an active key of the key file, or make one; prints its list-keys line
  local org="$1" key="" kid="" line="" out
  if [[ -f "$key_file" ]]; then
    key="$(tr -d '\r\n' < "$key_file")"
    if [[ "$key" =~ ^authcore_([a-z0-9]{16})_[A-Za-z0-9]{43}$ ]]; then
      kid="${BASH_REMATCH[1]}"
      line="$(key_line "$org" "$kid")"
      [[ "$(cut -f5 <<< "$line")" == "active" ]] && { printf '%s\n' "$line"; return; }
    fi
  fi
  out="$(cli create-key --org "$org" --label dev-stack --permissions notes:read,notes:write --days 90)"
  key="$(sed -n 's/^key //p' <<< "$out")"
  [[ "$key" =~ ^authcore_([a-z0-9]{16})_[A-Za-z0-9]{43}$ ]] || die "admin create-key printed no key line"
  kid="${BASH_REMATCH[1]}"
  mkdir -p "$(dirname "$key_file")"
  (umask 077 && printf '%s' "$key" > "$key_file")
  chmod 600 "$key_file" 2> /dev/null || true
  key_line "$org" "$kid"
}

print_block() { # print_block [<list-keys line>]
  local line="${1:-}" second unverified key expiry
  second="$(env_get AUTH_DEV_SEED_SECOND_ORG_NAME)"
  unverified="$(env_get AUTH_DEV_SEED_UNVERIFIED_EMAIL)"
  key="$(tr -d '\r\n' < "$key_file" 2> /dev/null || true)"
  echo
  echo "Development values from .env; never use them elsewhere."
  echo "  App          http://localhost:8088/"
  echo "  Auth-Core    http://localhost:8088/auth   (OpenAPI http://localhost:8088/auth/openapi/v1.json)"
  echo "  Mail         http://localhost:8025/"
  echo "  admin        $(env_get AUTH_DEV_SEED_EMAIL) / $(env_get AUTH_DEV_SEED_PASSWORD)   admin of \"$ORG\"${second:+, member of \"$second\"}"
  # the notes manifest's plain role (spec 0022, C2): the first default role without "*" and members:manage
  echo "  member       $(env_get AUTH_DEV_SEED_MEMBER_EMAIL) / $(env_get AUTH_DEV_SEED_MEMBER_PASSWORD)   role \"user\" in \"$ORG\""
  if [[ -n "$unverified" ]]; then
    echo "  unverified   $unverified / $(env_get AUTH_DEV_SEED_UNVERIFIED_PASSWORD)   cannot sign in until the address is confirmed"
  fi
  if [[ -n "$key" && -n "$line" ]]; then
    expiry="$(cut -f4 <<< "$line")"
    echo "  API key      $key   $(cut -f3 <<< "$line") in \"$ORG\", expires ${expiry%%T*}"
  elif [[ -n "$key" ]]; then
    echo "  API key      $key   (the stack is not running: its permissions and expiry are unknown)"
  else
    echo "  API key      none yet: run scripts/dev-stack.sh up"
  fi
}

org_id() { # step 4
  local id
  id="$(cli list-orgs | awk -F'\t' -v name="$ORG" '$2 == name { print $1 }')"
  [[ -n "$id" ]] || die "admin list-orgs shows no company named $ORG (a volume of an earlier stack? run scripts/dev-stack.sh reset)"
  printf '%s' "$id"
}

case "$command" in
  up)
    check_env
    for port in "${PORTS[@]}"; do
      if held_by_other "$port"; then die "another stack or program holds port $port: stop it first"; fi
    done
    if [[ ! -f "$root/.secrets/signing.crt" ]]; then
      MSYS2_ARG_CONV_EXCL='/CN=' bash "$root/scripts/dev-keys.sh"   # the variable keeps Git Bash from rewriting openssl's /CN=
    fi
    compose up -d --build
    wait_ok http://localhost:8088/auth/health 120 \
      || die "http://localhost:8088/auth/health did not answer 200 within 120 seconds; read the log: docker compose -p $COMPOSE_PROJECT_NAME logs auth"
    wait_ok http://localhost:8088/api/health 60 \
      || die "http://localhost:8088/api/health did not answer 200 within 60 seconds; read the log: docker compose -p $COMPOSE_PROJECT_NAME logs notes-api"
    id="$(org_id)"
    line="$(ensure_key "$id")"
    print_block "$line"
    ;;
  accounts)
    [[ -f "$env_file" ]] || die "$env_file is missing: run scripts/dev-stack.sh up"
    line=""
    if [[ -n "$(compose ps --status running -q auth 2> /dev/null)" && -f "$key_file" ]]; then
      key="$(tr -d '\r\n' < "$key_file")"
      if [[ "$key" =~ ^authcore_([a-z0-9]{16})_ ]]; then line="$(key_line "$(org_id)" "${BASH_REMATCH[1]}")"; fi
    fi
    print_block "$line"
    ;;
  down)
    compose down
    ;;
  reset)
    compose down -v
    rm -f "$key_file"
    ;;
  *)
    echo "usage: scripts/dev-stack.sh [up|accounts|down|reset]" >&2
    exit 2
    ;;
esac
```

Check the notes service's name in `samples/notes-api/compose.yml` before keeping `logs notes-api` in the message (use the service
that answers `/api/health`). The check of `.env` runs before the port check because the port check is the first Docker call (criterion
15: "stops before starting anything"; the e2e step 1 proves no Docker call happens). `accounts` calls `list-keys` only while `auth` runs:
`compose run` of a stopped stack would start the database.

- [ ] **Step 4: Write the guide**

`docs/integration/dev-stack.md`, with these sections, short sentences, no `AUTH_...` name other than the `AUTH_DEV_SEED_*` ones
(check-docs rule 5):

````markdown
# A development stack in one command

`scripts/dev-stack.sh up` starts everything a second consumer app needs to try Auth-Core on one machine, seeds test accounts and an API
key, and prints them. It needs Docker with Compose, `curl`, `openssl` and Bash (Git Bash on Windows).

## Start it

```bash
git clone https://github.com/MckCieply/Auth-Core.git
cd Auth-Core
scripts/dev-stack.sh up
```

The first run copies `.env.example` to `.env`, makes development keys in `.secrets/` with `scripts/dev-keys.sh`, builds the images
and waits until Auth-Core and the notes sample answer. It ends with a block like this:

```text
Development values from .env; never use them elsewhere.
  App          http://localhost:8088/
  Auth-Core    http://localhost:8088/auth   (OpenAPI http://localhost:8088/auth/openapi/v1.json)
  Mail         http://localhost:8025/
  admin        user@example.com / change-me-Dev-1   admin of "Development", member of "Beta"
  member       member@example.com / Dev-Member-Passw0rd   role "user" in "Development"
  unverified   new@example.com / Dev-Unverified-Passw0rd   cannot sign in until the address is confirmed
  API key      authcore_<kid>_<secret>   notes:read,notes:write in "Development", expires <the day 90 days after the key was made>
```

## What it starts

The script runs one Compose project, `auth-core-dev`, from four files: `deploy/docker-compose.yml`,
`samples/notes-api/compose.yml`, `samples/notes-web/compose.yml` and `tests/Auth.FakeOidc/compose.yml`.

| Address | What answers |
| --- | --- |
| http://localhost:8088/ | Caddy: the notes app. `/auth` goes to Auth-Core, `/api` to the notes service. |
| https://localhost:8443/ | The same app over HTTPS, with a certificate a browser does not trust. |
| http://localhost:8080/ | Auth-Core directly, without Caddy. |
| http://localhost:8025/ | Mailpit: every mail Auth-Core sends lands here. |
| http://localhost:8099/ | The fake OpenID provider, for sign-in with a provider. |

PostgreSQL runs inside the project and has no port on the host.

## The accounts

| Account | `.env` lines | What it can do |
| --- | --- | --- |
| admin | `AUTH_DEV_SEED_EMAIL`, `AUTH_DEV_SEED_PASSWORD` | Admin of the company "Development". Plain member of the company in `AUTH_DEV_SEED_SECOND_ORG_NAME` ("Beta"); leave that line blank for no second company. |
| member | `AUTH_DEV_SEED_MEMBER_EMAIL`, `AUTH_DEV_SEED_MEMBER_PASSWORD` | Role "user" in "Development". |
| unverified | `AUTH_DEV_SEED_UNVERIFIED_EMAIL`, `AUTH_DEV_SEED_UNVERIFIED_PASSWORD` | Cannot sign in until the address is confirmed. Leave the lines blank for no such account. |

The member gets the first default role of the notes manifest that has neither `*` nor `members:manage`. That role is "user".

The seed runs only when the environment is Development and `Auth__DevSeed__Enabled` is `"true"`. `deploy/docker-compose.yml` sets
both. The same setting in any other environment stops the server at startup.

## The API key

`.secrets/dev-api-key` holds the key and nothing else. The key has the permissions `notes:read,notes:write` in "Development" and
expires after 90 days. `up` reuses the key while `admin list-keys` shows it active, and makes a new one otherwise.

Call the notes service with it:

```bash
curl -H "Authorization: Bearer $(cat .secrets/dev-api-key)" http://localhost:8088/api/notes
```

## Other commands

- `scripts/dev-stack.sh accounts` prints the block again. It starts nothing.
- `scripts/dev-stack.sh down` stops the stack. The database and its accounts stay.
- `scripts/dev-stack.sh reset` removes the stack with its database and deletes `.secrets/dev-api-key`. The next `up` seeds again.

## When a port is taken

`up` stops with "another stack or program holds port <n>: stop it first" and starts nothing. The other stacks of the clone use the
same ports: the plain development stack (`auth-core`), the notes stack (`auth-core-notes`) and the stacks of the e2e scripts. Find
the container that holds the port:

```bash
docker ps --filter publish=<n>
```

Stop that stack with the `down` of the script or the compose files that started it. Then run `up` again.

## Rules

- Never reuse a development volume or `.env` for anything else: the seeded accounts have the public passwords of `.env.example`.
- The script prints passwords and the key. A terminal's scrollback or a CI log keeps them; never run it against a `.env` that holds
  real secrets.
````

Copy the page as written. The block is the output of `scripts/dev-stack.sh up` with the `.env.example` values; the key and its
expiry stay as placeholders. If the run prints something else (a service name, a port), fix the page to match the script, not the
other way round.

- [ ] **Step 5: Run the e2e script and see it pass**

Stop every other stack of the clone first (`docker ps`). Then:

```bash
bash scripts/e2e-dev-stack.sh > .superpowers/sprint-ai/logs/0022-task9-e2e-dev-stack.log 2>&1; echo "exit $?"
python scripts/check-docs.py docs/integration/dev-stack.md
```

Expected: five `PASS` lines and exit 0; check-docs exit 0. The run takes several minutes (an image build); run it in the background.

**Teeth:** (1) In `dev-stack.sh`, move `check_env` below the port loop: step 1 fails "docker was called before the .env was checked".
(2) Remove the `line="${line%$'\r'}"` line of `env_get`: step 1 fails "a .env with CRLF line ends lost its member lines". (3) Make
`ensure_key` always create a key: step 4 fails "the second up printed another block". Restore each.

- [ ] **Step 6: Hand back.** Commit message: `feat(dev): scripts/dev-stack.sh, its end-to-end check and its guide`

---

### Task 10: Developer pages on the site, the sidebar group, the OpenAPI prebuild check

Criteria 4, 5, 7 (the prebuild half) and Review Focus 5.

**Files:**
- Create: `site/src/lib/developer-pages.mjs`, `site/scripts/developer-pages.test.mjs`
- Modify: `site/scripts/prebuild.mjs`, `site/scripts/checks.mjs`, `site/src/lib/versions.mjs` (one function), `site/src/lib/site-nav.mjs`,
  `site/scripts/prebuild.test.mjs`, `site/i18n/config.json`, `site/.gitignore`, `site/src/copy/en.json` and the five other catalogs
  (`nav.developers`), the i18n kit's lock and memory files that `/translate` writes
- Must not touch: the seven source guides (a broken link found by the prebuild is fixed in the guide only if the guide is wrong on
  GitHub too; otherwise stop and report)

**Interfaces:**
- Produces, in `site/src/lib/developer-pages.mjs`: `DEVELOPER_PAGES` (array of `{ source, slug, section, description }` in A1 order),
  `SITE_BASE = '/Auth-Core/'`, `BLOB`, `TREE`, `splitTitle(source, text) -> { title, body }`, `rewriteLinks(source, body, files) ->
  { body, problems }`, `developerPage(entry, text, files) -> { name, title, content, problems }`. In `site/src/lib/versions.mjs`:
  `compareVersions(a, b) -> number`. In `site/scripts/checks.mjs`: `OPENAPI_FROM = '0.7.0'`, `checkOpenApiFiles(versions, names) ->
  string[]`. In `site-nav.mjs`: `sidebarItems()` returns the five items and then `{ label, translations, items: [{ slug }] }`. Task 11
  uses `DEVELOPER_PAGES`, `compareVersions` and the generated `src/content/docs/developers/*.md`.

- [ ] **Step 1: Write the failing tests**

`site/scripts/developer-pages.test.mjs` (LF):

```js
// Tests of the developer pages (spec 0022, A1). Run: node --test scripts/developer-pages.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { BLOB, DEVELOPER_PAGES, TREE, developerPage, rewriteLinks, splitTitle } from '../src/lib/developer-pages.mjs';

const FILES = new Set([
  'docs/integration/angular.md', 'docs/integration/errors.md', 'docs/integration/dev-stack.md', 'docs/integration/python-fastapi.md',
  'docs/operations/api-keys.md', 'docs/deployment/vps.md', 'docs/deployment/provider-keys.md',
  'samples/notes-web/src/app/app.ts', 'deploy/auth.yaml', 'CHANGELOG.md',
]);

test('table: the seven pages of A1, in order, with their sections', () => {
  assert.deepEqual(DEVELOPER_PAGES.map((p) => [p.source, p.slug, p.section]), [
    ['docs/integration/dev-stack.md', 'developers/dev-stack', 'Start here'],
    ['docs/integration/angular.md', 'developers/angular', 'Start here'],
    ['docs/integration/python-fastapi.md', 'developers/python-fastapi', 'Start here'],
    ['docs/integration/errors.md', 'developers/errors', 'Start here'],
    ['docs/operations/api-keys.md', 'developers/api-keys', 'Optional'],
    ['docs/deployment/vps.md', 'developers/deploy-vps', 'Optional'],
    ['docs/deployment/provider-keys.md', 'developers/provider-keys', 'Optional'],
  ]);
  for (const page of DEVELOPER_PAGES) assert.match(page.description, /^[A-Z][^\n]{10,160}\.$/, page.slug);
});

test('title: the first "# " heading outside code fences, removed from the body', () => {
  const text = '```bash\n# not a title\n```\n\n# Connecting an app\n\nBody.\n';
  const { title, body } = splitTitle('docs/x.md', text.replace(/\n/g, '\r\n'));
  assert.equal(title, 'Connecting an app');
  assert.equal(body, '```bash\n# not a title\n```\n\nBody.\n');
});

test('title: a source without one fails naming it', () => {
  assert.throws(() => splitTitle('docs/integration/errors.md', '## Only a section\n'), /docs\/integration\/errors\.md: no "# " heading/);
});

test('links: a listed source becomes its site path, fragment kept (Review Focus 5)', () => {
  const { body, problems } = rewriteLinks('docs/integration/angular.md', 'See [the page](errors.md#no_membership) and [setup](dev-stack.md).', FILES);
  assert.deepEqual(problems, []);
  assert.equal(body, 'See [the page](/Auth-Core/developers/errors/#no_membership) and [setup](/Auth-Core/developers/dev-stack/).');
});

test('links: any other file is blob/main, a folder tree/main, fragments and titles kept', () => {
  const text = '[app](../../samples/notes-web/src/app/app.ts#L10) [samples](../../samples/notes-web) [log](../../CHANGELOG.md "Changes")';
  const { body, problems } = rewriteLinks('docs/integration/angular.md', text, FILES);
  assert.deepEqual(problems, []);
  assert.equal(body, '[app](' + BLOB + 'samples/notes-web/src/app/app.ts#L10) [samples](' + TREE + 'samples/notes-web) [log](' + BLOB + 'CHANGELOG.md "Changes")');
});

test('links: absolute, mailto, in-page and fenced links stay as they are', () => {
  const text = '[a](https://example.com/x) [b](mailto:someone@example.com) [c](#section) [d](/Auth-Core/pricing/)\n```md\n[e](missing.md)\n```';
  const { body, problems } = rewriteLinks('docs/integration/angular.md', text, FILES);
  assert.deepEqual(problems, []);
  assert.equal(body, text);
});

test('links: a missing target or one outside the repository fails with the source file and line', () => {
  const { problems } = rewriteLinks('docs/integration/angular.md', 'line one\n[x](nothere.md)\n[y](../../../outside.md)', FILES);
  assert.deepEqual(problems, [
    'docs/integration/angular.md:2: the link nothere.md does not resolve',
    'docs/integration/angular.md:3: the link ../../../outside.md does not resolve',
  ]);
});

test('page: front matter title, description and editUrl false; the name is the slug\'s last part', () => {
  const entry = DEVELOPER_PAGES[1];
  const page = developerPage(entry, '# Connecting an "Angular" app\n\nText.\n', FILES);
  assert.equal(page.name, 'angular.md');
  assert.equal(page.title, 'Connecting an "Angular" app');
  assert.equal(page.content,
    '---\ntitle: "Connecting an \\"Angular\\" app"\ndescription: ' + JSON.stringify(entry.description) + '\neditUrl: false\n---\n\nText.\n');
  assert.deepEqual(page.problems, []);
});
```

Add to `site/scripts/prebuild.test.mjs` (imports: `compareVersions` from `../src/lib/versions.mjs`, `checkOpenApiFiles, OPENAPI_FROM`
from `./checks.mjs`, `DEVELOPER_PAGES` from `../src/lib/developer-pages.mjs`):

```js
test('versions: compared by major, minor and patch as numbers', () => {
  assert.ok(compareVersions('0.10.0', '0.9.0') > 0);
  assert.ok(compareVersions('0.7.0', '0.7.1') < 0);
  assert.equal(compareVersions('1.2.3', '1.2.3'), 0);
});

test('openapi: a file per server version from 0.7.0, and no other file', () => {
  const v = (version, kind = 'server') => ({ version, kind });
  assert.equal(OPENAPI_FROM, '0.7.0');
  assert.deepEqual(checkOpenApiFiles([v('0.6.0'), v('0.2.0', 'python')], []), []);
  assert.deepEqual(checkOpenApiFiles([v('0.7.0'), v('0.6.0')], ['0.7.0.json']), []);
  assert.deepEqual(checkOpenApiFiles([v('0.7.0'), v('0.6.0')], []),
    ['site/openapi/0.7.0.json is missing: copy docs/api/openapi.json to it in the commit of the changelog heading ## 0.7.0']);
  assert.deepEqual(checkOpenApiFiles([v('0.7.0')], ['0.7.0.json', '0.8.0.json', '0.6.0.json']), [
    'site/openapi/0.6.0.json names no server version 0.7.0 or later in the changelog',
    'site/openapi/0.8.0.json names no server version 0.7.0 or later in the changelog',
  ]);
  assert.deepEqual(checkOpenApiFiles([v('0.10.0'), v('0.9.0')], ['0.9.0.json', '0.10.0.json']), []);
});

test('sidebar: the group "Developers" last, the seven slugs in A1 order, the label of each catalog', () => {
  const targets = Object.keys(CATALOGS).filter((code) => code !== SOURCE);
  const langOfCode = (code) => LOCALES.find((locale) => locale.code === code).lang;
  const group = sidebarItems(targets).at(-1);
  assert.deepEqual(Object.keys(group), ['label', 'translations', 'items']);
  assert.equal(group.label, 'Developers');
  assert.equal(group.label, copyFor(SOURCE).nav.developers);
  assert.deepEqual(group.items, DEVELOPER_PAGES.map((page) => ({ slug: page.slug })));
  assert.deepEqual(Object.keys(group.translations), targets.map(langOfCode));
  for (const code of targets) {
    assert.equal(group.translations[langOfCode(code)], copyFor(code).nav.developers, code);
    assert.ok(copyFor(code).nav.developers, code + ' has nav.developers');
  }
});
```

Change the existing test 'sidebar: the five labels are the catalog\'s for each locale' to read the five items as
`const items = sidebarItems(targets).slice(0, 5);` and add `assert.equal(sidebarItems(targets).length, 6);` after it; nothing else in it
changes. Change the test 'copy: a catalog and a summary file for every locale of the list' to
`for (const item of sidebarItems()) assert.deepEqual(Object.keys(item.translations), TARGETS, item.slug ?? item.label);`.

- [ ] **Step 2: Run them and see them fail**

`cd site && node --test scripts/developer-pages.test.mjs scripts/prebuild.test.mjs > ../.superpowers/sprint-ai/logs/0022-task10-red.log 2>&1`.
Expected: `developer-pages.test.mjs` fails to import the module; `prebuild.test.mjs` fails on the missing exports.

- [ ] **Step 3: Write the code**

`site/src/lib/developer-pages.mjs` (LF):

```js
// The developer pages (spec 0022, A1): the repository guides the site publishes under /developers/, and the pure functions that
// turn one guide into a Starlight page. The prebuild writes the pages; tested in scripts/developer-pages.test.mjs.
import { posix } from 'node:path';

export const SITE_BASE = '/Auth-Core/';
export const BLOB = 'https://github.com/MckCieply/Auth-Core/blob/main/';
export const TREE = 'https://github.com/MckCieply/Auth-Core/tree/main/';

export const DEVELOPER_PAGES = [
  { source: 'docs/integration/dev-stack.md', slug: 'developers/dev-stack', section: 'Start here',
    description: 'Start PostgreSQL, Auth-Core and the notes sample with seeded accounts and an API key in one command.' },
  { source: 'docs/integration/angular.md', slug: 'developers/angular', section: 'Start here',
    description: 'Sign-in, the session across reloads and the interceptor for an Angular app, step by step.' },
  { source: 'docs/integration/python-fastapi.md', slug: 'developers/python-fastapi', section: 'Start here',
    description: 'Check Auth-Core tokens and API keys in a FastAPI backend with the auth-core-fastapi package.' },
  { source: 'docs/integration/errors.md', slug: 'developers/errors', section: 'Start here',
    description: 'Every error code Auth-Core answers with: the status, the cause, the fix and the release that added it.' },
  { source: 'docs/operations/api-keys.md', slug: 'developers/api-keys', section: 'Optional',
    description: 'API keys for programs: issue, list and revoke them, and verify them in a product backend.' },
  { source: 'docs/deployment/vps.md', slug: 'developers/deploy-vps', section: 'Optional',
    description: 'Run Auth-Core in production on one server from the published image.' },
  { source: 'docs/deployment/provider-keys.md', slug: 'developers/provider-keys', section: 'Optional',
    description: 'Get the keys for sign-in with Google, Microsoft and GitHub.' },
];

const FENCE = /^\s*(```|~~~)/;
const LINK = /\]\(([^)\s]+)((?:\s+"[^"]*")?)\)/g;
const SCHEME = /^[a-z][a-z0-9+.-]*:/i;

function lines(text) {
  return text.replace(/\r\n/g, '\n').split('\n');
}

// The page title is the first "# " heading outside code fences; it leaves the body, with the blank lines after it.
export function splitTitle(source, text) {
  const all = lines(text);
  let fenced = false;
  for (let index = 0; index < all.length; index++) {
    if (FENCE.test(all[index])) fenced = !fenced;
    else if (!fenced && all[index].startsWith('# ')) {
      const rest = [...all.slice(0, index), ...all.slice(index + 1)];
      while (index < rest.length && rest[index].trim() === '') rest.splice(index, 1);   // the blank lines after the heading
      return { title: all[index].slice(2).trim(), body: rest.join('\n').replace(/^\n+/, '') };
    }
  }
  throw new Error(source + ': no "# " heading for the page title');
}

// Relative links: a listed source becomes its site path, any other file of the repository blob/main, a folder tree/main; the
// fragment and the title stay. A target outside the repository or not in `files` is a problem "<source>:<line>: ...".
export function rewriteLinks(source, body, files) {
  const problems = [];
  let fenced = false;
  const out = lines(body).map((line, index) => {
    if (FENCE.test(line)) {
      fenced = !fenced;
      return line;
    }
    if (fenced) return line;
    return line.replace(LINK, (match, target, title) => {
      if (SCHEME.test(target) || target.startsWith('#') || target.startsWith('/')) return match;
      const hash = target.indexOf('#');
      const path = hash < 0 ? target : target.slice(0, hash);
      const fragment = hash < 0 ? '' : target.slice(hash);
      const resolved = posix.normalize(posix.join(posix.dirname(source), path)).replace(/\/$/, '');
      const listed = DEVELOPER_PAGES.find((page) => page.source === resolved);
      let address = null;
      if (resolved.startsWith('..')) address = null;
      else if (listed) address = SITE_BASE + listed.slug + '/' + fragment;
      else if (files.has(resolved)) address = BLOB + resolved + fragment;
      else if ([...files].some((file) => file.startsWith(resolved + '/'))) address = TREE + resolved + fragment;
      if (address === null) {
        problems.push(source + ':' + (index + 1) + ': the link ' + target + ' does not resolve');
        return match;
      }
      return '](' + address + title + ')';
    });
  });
  return { body: out.join('\n'), problems };
}

export function developerPage(entry, text, files) {
  const { title, body } = splitTitle(entry.source, text);
  const rewritten = rewriteLinks(entry.source, body, files);
  const content = '---\ntitle: ' + JSON.stringify(title) + '\ndescription: ' + JSON.stringify(entry.description)
    + '\neditUrl: false\n---\n\n' + rewritten.body;
  return { name: entry.slug.slice('developers/'.length) + '.md', title, content, problems: rewritten.problems };
}
```

A body keeps its own final newline; the test's CRLF input proves the output is LF.

Check every description against its guide's own introduction before keeping it; a description says what the guide covers, nothing more.

`site/src/lib/versions.mjs` gains:

```js
// a and b are "major.minor.patch"; negative when a is lower (0.10.0 is higher than 0.9.0).
export function compareVersions(a, b) {
  const left = a.split('.').map(Number);
  const right = b.split('.').map(Number);
  for (let index = 0; index < 3; index++) if (left[index] !== right[index]) return left[index] - right[index];
  return 0;
}
```

`site/scripts/checks.mjs` gains (import `compareVersions` from `../src/lib/versions.mjs`):

```js
// The OpenAPI copies (spec 0022, A3): site/openapi/<version>.json for every server version from 0.7.0, and no other file.
export const OPENAPI_FROM = '0.7.0';
export function checkOpenApiFiles(versions, names) {
  const needed = versions
    .filter((entry) => entry.kind === 'server' && compareVersions(entry.version, OPENAPI_FROM) >= 0)
    .map((entry) => entry.version);
  const problems = [];
  for (const version of needed) {
    if (!names.includes(version + '.json')) {
      problems.push('site/openapi/' + version + '.json is missing: copy docs/api/openapi.json to it in the commit of the changelog heading ## ' + version);
    }
  }
  for (const name of names) {
    if (!needed.includes(name.replace(/\.json$/, '')) || !name.endsWith('.json')) {
      problems.push('site/openapi/' + name + ' names no server version 0.7.0 or later in the changelog');
    }
  }
  return problems.sort();
}
```

`site/scripts/prebuild.mjs`: add `readdirSync`, `rmSync` to the `node:fs` import, import `DEVELOPER_PAGES, developerPage` from
`../src/lib/developer-pages.mjs` and `checkOpenApiFiles` from `./checks.mjs`; update the header comment to name spec 0022; after the
`writeFileSync(... 'versions.json' ...)` line insert:

```js
// 2b. the OpenAPI copies (spec 0022, A3)
const openapi = join(site, 'openapi');
const openapiNames = existsSync(openapi) ? readdirSync(openapi).filter((name) => !name.startsWith('.')).sort() : [];
const openapiProblems = checkOpenApiFiles(versions, openapiNames);
if (openapiProblems.length) fail('the OpenAPI copies', openapiProblems);

// 2c. the developer pages (spec 0022, A1), into the git-ignored src/content/docs/developers/. Links are checked against the files git
// knows (tracked and untracked, not ignored), so the check is case-exact on Windows too.
const listing = run('git', ['ls-files', '-co', '--exclude-standard']);
if (listing.error || listing.status !== 0) fail('git ls-files', [String(listing.stderr || (listing.error && listing.error.message)).trim()]);
const repoFiles = new Set(listing.stdout.split('\n').map((line) => line.trim()).filter(Boolean));
const developers = join(site, 'src', 'content', 'docs', 'developers');
rmSync(developers, { recursive: true, force: true });
mkdirSync(developers, { recursive: true });
const pageProblems = [];
for (const entry of DEVELOPER_PAGES) {
  if (!repoFiles.has(entry.source)) {
    pageProblems.push(entry.source + ': the file is missing');
    continue;
  }
  try {
    const page = developerPage(entry, readFileSync(join(root, entry.source), 'utf8'), repoFiles);
    pageProblems.push(...page.problems);
    writeFileSync(join(developers, page.name), page.content);
  } catch (error) {
    pageProblems.push(error.message);
  }
}
if (pageProblems.length) fail('the developer pages', pageProblems);
```

and add `+ ', ' + DEVELOPER_PAGES.length + ' developer pages'` to the final log line.

`site/src/lib/site-nav.mjs`:

```js
import { DEVELOPER_PAGES } from './developer-pages.mjs';
...
// The five sidebar items, then the group "Developers" (spec 0022, A1) with the seven developer pages: the English label, and one
// translation per target locale, keyed by its lang (Starlight's rule). The pages are English only; Starlight serves them under each
// locale as its fallback.
export function sidebarItems(targets = TARGETS, locales = LOCALES) {
  const langOfCode = (code) => locales.find((locale) => locale.code === code).lang;
  const labelled = (key) => ({
    label: copyFor(SOURCE).nav[key],
    translations: Object.fromEntries(targets.map((code) => [langOfCode(code), copyFor(code).nav[key]])),
  });
  return [
    ...NAV_SLUGS.map((slug) => ({ slug, ...labelled(slug) })),
    { ...labelled('developers'), items: DEVELOPER_PAGES.map((page) => ({ slug: page.slug })) },
  ];
}
```

(`{ slug, ...labelled(slug) }` keeps the key order `slug, label, translations` that the existing test pins.)

`site/i18n/config.json`, set `pages`: `"exclude": ["404.mdx", "developers/**"]`. `site/.gitignore` gains `src/content/docs/developers/`.
`site/src/copy/en.json`, `nav`: add `"developers": "Developers"` after `"versions"`. The five other catalogs: run the `/translate`
procedure (`tools/i18n/skill.md`) for this one key; it writes the five catalogs and their locks. The Polish label waits for the owner's
approval with the 0.7.0 summary: write the proposal, and list it under "Problems / questions" in the report as "Polish `nav.developers`
= <label>, needs the owner's yes".

- [ ] **Step 4: Run the tests and the build**

```bash
cd site
node --test scripts/*.test.mjs > ../.superpowers/sprint-ai/logs/0022-task10-unit.log 2>&1; echo "unit exit $?"
npm run i18n -- check > ../.superpowers/sprint-ai/logs/0022-task10-i18n.log 2>&1; echo "i18n exit $?"
npm run build > ../.superpowers/sprint-ai/logs/0022-task10-build.log 2>&1; echo "build exit $?"
```

Expected: all three exit 0. Then check by hand: `ls dist/developers/` lists the seven folders; `grep -o 'id="no_membership"'
dist/developers/errors/index.html` finds one (the "To verify" item on heading ids: if Starlight drops the underscore, stop and report);
`dist/pl/developers/angular/index.html` exists (Starlight's fallback; if not, stop and report); `git status --short site/` shows no file
under `src/content/docs/developers/`. `check-links.mjs` and `starlight-links-validator` must pass on the rewritten links; a validator error
on a `/Auth-Core/developers/...#fragment` link is a stop-and-report.

**Teeth:** (1) In `rewriteLinks`, drop `+ fragment` from the listed-source branch: 'links: a listed source becomes its site path, fragment
kept' fails. (2) Return `match` for every link: the blob/tree test fails. (3) Remove the `developers` group from `sidebarItems`: the group
test fails. (4) Create `site/openapi/0.6.0.json` (an empty `{}`) and run `node scripts/prebuild.mjs`: it fails at "the OpenAPI copies"
naming the file; delete it.

- [ ] **Step 5: Hand back.** Commit message: `feat(site): the developer pages, the sidebar group and the OpenAPI copy check`

---

### Task 11: `llms.txt`, `llms-full.txt`, the Markdown copies and the OpenAPI copies

Criteria 1 (the generator half) and 3; Review Focus none. M2 and M3 rulings.

**Files:**
- Create: `site/src/lib/llms.mjs`, `site/scripts/llms.mjs`, `site/scripts/llms.test.mjs`, `site/src/data/llms-summary.txt`
- Modify: `site/package.json` (`postbuild` only)
- Must not touch: the content pages under `site/src/content/docs/` (a page that does not convert is a stop-and-report, not an edit),
  `site/i18n/config.json`, the copy catalogs, `site/scripts/check-links.mjs`

**Interfaces:**
- Consumes (Task 10): `DEVELOPER_PAGES` (`{ source, slug, section, description }`, sections `'Start here'` and `'Optional'`) from
  `site/src/lib/developer-pages.mjs`; `compareVersions(a, b)` from `site/src/lib/versions.mjs`; the generated
  `site/src/content/docs/developers/<name>.md` pages (front matter `title`, `description` as JSON strings, `editUrl: false`). Existing:
  `NAV_SLUGS` (`site-nav.mjs`), `serverVersions` (`versions.mjs`), `STEP_YAML` (`start-copy.mjs`), `copyFor` (`copy.mjs`),
  `summariesFor` (`summaries.mjs`).
- Produces, in `site/src/lib/llms.mjs`: `ORIGIN`, `SITE`, `REPOSITORY`, `SUMMARY_LIMIT = 400`, `RENDERERS`,
  `parseFrontMatter(page, text) -> { data, body }`, `mdxToMarkdown(page, body, context) -> string`,
  `absoluteLinks(page, markdown, slugs) -> string`, `checkSummary(text) -> string`, `copyOf(title, description, body) -> string`,
  `pageOrder(pages) -> { start, about, optional }`, `llmsTxt(order, summary, version, openapi) -> string`,
  `llmsFull(entries) -> string`, `buildOutputs({ pages, versions, summaries, copy, summary, openapiNames }) -> { files, openapi }`.
  `files` maps a path under `dist/` (`'pricing.md'`, `'developers/errors.md'`, `'llms.txt'`, `'llms-full.txt'`) to its text; `openapi`
  is the list of `site/openapi/` file names, highest version first. Task 12 reads only `dist/`, never these functions.

- [ ] **Step 1: Write the failing test**

`site/scripts/llms.test.mjs` (LF):

```js
// Tests of the files for coding agents (spec 0022, A2 and A3). Run: node --test scripts/llms.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { copyFor } from '../src/lib/copy.mjs';
import {
  SITE, SUMMARY_LIMIT, absoluteLinks, buildOutputs, checkSummary, copyOf, llmsFull, mdxToMarkdown, parseFrontMatter,
} from '../src/lib/llms.mjs';

const VERSIONS = [
  { tag: 'v0.10.0', kind: 'server', version: '0.10.0', date: '2027-02-01', title: 'Auth-Core 0.10.0', body: '' },
  { tag: 'python-v0.3.0', kind: 'python', version: '0.3.0', date: '2027-01-20', title: 'auth-core 0.3.0', body: '' },
  { tag: 'v0.9.0', kind: 'server', version: '0.9.0', date: '2027-01-10', title: 'Auth-Core 0.9.0', body: '' },
];
const SUMMARIES = { '0.10.0': 'The tenth. More text.', '0.9.0': 'The ninth.' };
const CONTEXT = { versions: VERSIONS, summaries: SUMMARIES, copy: copyFor('en') };
const SUMMARY = 'Auth-Core is an authentication server that runs on your own server.';

const DEVELOPER_SLUGS = ['dev-stack', 'angular', 'python-fastapi', 'errors', 'api-keys', 'deploy-vps', 'provider-keys'];
function page(file, title, body) {
  return { file, text: '---\ntitle: ' + JSON.stringify(title) + '\ndescription: ' + JSON.stringify('About ' + title + '.') + '\n---\n\n' + body };
}
function pages() {
  return [
    page('index.mdx', 'Start', "import StartBento from '../../components/StartBento.astro';\n\n<StartBento />\n"),
    page('pricing.mdx', 'Pricing', "import { LinkButton } from '@astrojs/starlight/components';\n\nOne price.\n\nSee the [License](/Auth-Core/license/ \"License\").\n"),
    page('license.md', 'License', 'The terms.\n\n## In plain words\n\nFree for testing. [Pricing](/Auth-Core/pricing/#buy "Pricing")\n'),
    page('versions.mdx', 'Versions', "import VersionList from '../../components/VersionList.astro';\n\n<VersionList />\n"),
    page('fit.mdx', 'Is it for me?', 'Fit.\n'),
    page('compare.mdx', 'Comparison', 'Compare.\n'),
    page('zeta.md', 'Zeta', 'A page outside the navigation.\n'),
    ...DEVELOPER_SLUGS.map((slug) => page('developers/' + slug + '.md', 'Guide ' + slug, 'Read [errors](/Auth-Core/developers/errors/#no_membership).\n')),
  ];
}
function inputs(overrides = {}) {
  return { pages: pages(), versions: VERSIONS, summaries: SUMMARIES, copy: copyFor('en'), summary: SUMMARY, openapiNames: [], ...overrides };
}

test('front matter: plain and quoted values, nested keys skipped, CRLF read', () => {
  const text = '---\r\ntitle: Don\'t wait.\r\ndescription: "A \\"quoted\\" text: with a colon."\r\nhero:\r\n  title: Nested\r\n---\r\n\r\nBody.\r\n';
  const { data, body } = parseFrontMatter('index.mdx', text);
  assert.deepEqual(data, { title: "Don't wait.", description: 'A "quoted" text: with a colon.' });
  assert.equal(body, '\nBody.\n');
  assert.throws(() => parseFrontMatter('x.md', '---\ntitle: Only\n---\n'), /x\.md: the front matter needs a title and a description/);
  assert.throws(() => parseFrontMatter('y.md', 'No front matter.\n'), /y\.md: no front matter/);
});

test('mdx: imports go, CardGrid and Card become headings, an HTML tag keeps its children (M2)', () => {
  const body = [
    "import { CardGrid, Card, LinkButton } from '@astrojs/starlight/components';",
    '',
    '<CardGrid>',
    '  <Card title="Free">',
    '    - Testing.',
    '    - Evaluation.',
    '  </Card>',
    '  <Card title="Commercial">',
    '    **EUR 1** a year.',
    '',
    '    <div class="ac-buy"><LinkButton href="mailto:sales@example.com">Write to us</LinkButton></div>',
    '  </Card>',
    '</CardGrid>',
    '',
    'After.',
    '',
  ].join('\n');
  assert.equal(mdxToMarkdown('pricing.mdx', body, CONTEXT), [
    '## Free', '', '- Testing.', '- Evaluation.', '', '## Commercial', '', '**EUR 1** a year.', '',
    '[Write to us](mailto:sales@example.com)', '', 'After.', '',
  ].join('\n'));
});

test('mdx: Picks keeps its table, CurrentVersion is the newest server version inline', () => {
  const body = '<Picks>\n\n| | A | B |\n|---|---|---|\n| **X** | one | two |\n\n</Picks>\n\n- Version <CurrentVersion />. More.\n';
  assert.equal(mdxToMarkdown('compare.mdx', body, CONTEXT), '| | A | B |\n|---|---|---|\n| **X** | one | two |\n\n- Version 0.10.0. More.\n');
});

test('mdx: VersionList is one heading per server version with the English summary', () => {
  assert.equal(mdxToMarkdown('versions.mdx', '<VersionList />\n', CONTEXT),
    '## 0.10.0 - 2027-02-01\n\nThe tenth. More text.\n\n## 0.9.0 - 2027-01-10\n\nThe ninth.\n');
  assert.throws(() => mdxToMarkdown('versions.mdx', '<VersionList />\n', { ...CONTEXT, summaries: {} }),
    /versions\.mdx: VersionList: no English summary for 0\.10\.0/);
});

test('mdx: StartBento writes the start texts as headings and paragraphs, with the .md links', () => {
  const start = copyFor('en').start;
  const out = mdxToMarkdown('index.mdx', '<StartBento />\n', CONTEXT);
  for (const text of [start.benefitsHeading, start.diagramHeading, start.licenceHeading, start.fitHeading, start.versionsHeading, start.stepsHeading]) {
    assert.ok(out.includes('## ' + text + '\n'), 'heading ' + text);
  }
  assert.ok(out.includes('### ' + start.benefits[0].title + '\n\n' + start.benefits[0].text));
  assert.ok(out.includes('[' + start.licenceLink + '](' + SITE + 'pricing.md)'));
  assert.ok(out.includes('- 0.10.0 (2027-02-01): The tenth.\n'));
  assert.ok(out.includes('   ```yaml\n   permissions: ['));
});

test('mdx: a component with no renderer fails naming the page and the component (criterion 3)', () => {
  assert.throws(() => mdxToMarkdown('pricing.mdx', 'Text.\n\n<Mystery foo="1">x</Mystery>\n', CONTEXT),
    /pricing\.mdx: the component <Mystery> has no Markdown renderer/);
  assert.throws(() => mdxToMarkdown('fit.mdx', 'Inline <Badge text="x" /> here.\n', CONTEXT), /fit\.mdx: the component <Badge>/);
});

test('mdx: a tag inside a code fence or a code span is text', () => {
  const body = 'Use `<Mystery />` here.\n\n```html\n<Mystery>\n```\n';
  assert.equal(mdxToMarkdown('fit.mdx', body, CONTEXT), body);
});

test('mdx: an unclosed or crossed tag fails naming the page', () => {
  assert.throws(() => mdxToMarkdown('compare.mdx', '<CardGrid>\nx\n', CONTEXT), /compare\.mdx: <CardGrid> is not closed/);
  assert.throws(() => mdxToMarkdown('compare.mdx', '<CardGrid>\n</Card>\n', CONTEXT), /compare\.mdx: <\/Card> closes <CardGrid>/);
});

test('links: a site page becomes its absolute .md address, fragment and title kept; others absolute; outside the site fails', () => {
  const slugs = new Set(['index', 'license', 'developers/errors']);
  assert.equal(absoluteLinks('p.md', '[a](/Auth-Core/license/ "License") [b](/Auth-Core/) [c](/Auth-Core/developers/errors/#no_membership) [d](/Auth-Core/openapi/latest.json)', slugs),
    '[a](' + SITE + 'license.md "License") [b](' + SITE + 'index.md) [c](' + SITE + 'developers/errors.md#no_membership) [d](' + SITE + 'openapi/latest.json)');
  assert.equal(absoluteLinks('p.md', '```\n[x](/auth/login)\n```', slugs), '```\n[x](/auth/login)\n```');
  assert.throws(() => absoluteLinks('p.md', '[x](/auth/login)', slugs), /p\.md: the link \/auth\/login is outside the site/);
});

test('summary: one line, 1 to 400 characters, ends with a full stop, no Markdown', () => {
  assert.equal(checkSummary('  ' + SUMMARY + '\r\n'), SUMMARY);
  assert.throws(() => checkSummary(''), /llms-summary\.txt is missing or empty/);
  assert.throws(() => checkSummary(undefined), /llms-summary\.txt is missing or empty/);
  assert.throws(() => checkSummary('a'.repeat(SUMMARY_LIMIT) + '.'), /has 401 characters; at most 400/);
  assert.throws(() => checkSummary('One.\nTwo.'), /one paragraph on one line/);
  assert.throws(() => checkSummary('No stop'), /end with a full stop/);
  assert.throws(() => checkSummary('Some `code`.'), /holds Markdown/);
});

test('copy and llms-full shapes', () => {
  assert.equal(copyOf('T', 'D.', '\r\n\nBody.\r\n\n\n'), '# T\n\n> D.\n\nBody.\n');
  assert.equal(llmsFull([{ url: 'u1', text: 'A\n' }, { url: 'u2', text: 'B\n' }]), 'Source: u1\n\nA\n\n---\n\nSource: u2\n\nB\n');
});

test('llms.txt: sections in order; Start here and Optional in table order; About: start, NAV_SLUGS, the rest by slug; no API without files (M3)', () => {
  const { files } = buildOutputs(inputs());
  const text = files['llms.txt'];
  assert.ok(text.startsWith('# Auth-Core\n\n> ' + SUMMARY + ' Current version 0.10.0. Start a local stack with `scripts/dev-stack.sh up` in a clone of https://github.com/MckCieply/Auth-Core.\n\n## Start here\n\n'));
  assert.deepEqual([...text.matchAll(/^## (.+)$/gm)].map((m) => m[1]), ['Start here', 'About the project', 'Optional']);
  const links = [...text.matchAll(/^- \[[^\]]+\]\(([^)]+)\): /gm)].map((m) => m[1].slice(SITE.length));
  assert.deepEqual(links, [
    'developers/dev-stack.md', 'developers/angular.md', 'developers/python-fastapi.md', 'developers/errors.md',
    'index.md', 'fit.md', 'compare.md', 'pricing.md', 'license.md', 'versions.md', 'zeta.md',
    'developers/api-keys.md', 'developers/deploy-vps.md', 'developers/provider-keys.md',
  ]);
  assert.ok(text.includes('- [Guide angular](' + SITE + 'developers/angular.md): About Guide angular.\n'));
  assert.equal(Object.keys(files).filter((name) => name.endsWith('.md')).length, 14);
  assert.ok(files['license.md'].includes('[Pricing](' + SITE + 'pricing.md#buy "Pricing")'));
  assert.ok(files['developers/angular.md'].includes('(' + SITE + 'developers/errors.md#no_membership)'));
});

test('llms.txt: the API section lists latest, then every file newest first by number (0.10.0 above 0.9.0)', () => {
  const { files, openapi } = buildOutputs(inputs({ openapiNames: ['0.9.0.json', '0.10.0.json', '.gitkeep'] }));
  assert.deepEqual(openapi, ['0.10.0.json', '0.9.0.json']);
  const api = files['llms.txt'].split('## API\n\n')[1].split('\n\n')[0];
  assert.equal(api, [
    '- [OpenAPI, latest](' + SITE + 'openapi/latest.json): the HTTP API of the current release',
    '- [OpenAPI 0.10.0](' + SITE + 'openapi/0.10.0.json): the HTTP API of release 0.10.0',
    '- [OpenAPI 0.9.0](' + SITE + 'openapi/0.9.0.json): the HTTP API of release 0.9.0',
  ].join('\n'));
});

test('llms-full.txt: every copy in llms.txt order with its Source line', () => {
  const { files } = buildOutputs(inputs());
  const sources = [...files['llms-full.txt'].matchAll(/^Source: (.+)$/gm)].map((m) => m[1]);
  assert.deepEqual(sources, [...files['llms.txt'].matchAll(/^- \[[^\]]+\]\(([^)]+)\): /gm)].map((m) => m[1]));
  for (const [name, text] of Object.entries(files)) if (name.endsWith('.md')) assert.ok(files['llms-full.txt'].includes(text), name);
});

test('determinism: the same inputs in another order give the same bytes (criterion 1)', () => {
  const first = buildOutputs(inputs({ openapiNames: ['0.9.0.json', '0.10.0.json'] }));
  const second = buildOutputs(inputs({ pages: pages().reverse(), openapiNames: ['0.10.0.json', '0.9.0.json'] }));
  assert.deepEqual(Object.entries(second.files), Object.entries(first.files));
  assert.deepEqual(second.openapi, first.openapi);
});

test('a developer page missing from the sources, or one not in DEVELOPER_PAGES, fails', () => {
  assert.throws(() => buildOutputs(inputs({ pages: pages().filter((p) => p.file !== 'developers/errors.md') })),
    /the developer page developers\/errors is missing/);
  assert.throws(() => buildOutputs(inputs({ pages: [...pages(), page('developers/extra.md', 'Extra', 'x\n')] })),
    /developers\/extra\.md is not in DEVELOPER_PAGES/);
});
```

- [ ] **Step 2: Run it to see it fail**

```bash
cd site && node --test scripts/llms.test.mjs > ../.superpowers/sprint-ai/logs/0022-task11-red.log 2>&1; echo "exit $?"
```

Expected: exit 1, `Cannot find module` for `../src/lib/llms.mjs`.

- [ ] **Step 3: Write the code**

`site/src/lib/llms.mjs` (LF):

```js
// The files for coding agents (spec 0022, A2 and A3): a Markdown copy of every English page, llms.txt, llms-full.txt and the list
// of OpenAPI copies. Pure functions; site/scripts/llms.mjs reads the sources and writes dist/. Tested in scripts/llms.test.mjs.
// Every output depends only on the inputs, never on the order of a directory listing, a clock or the platform.
import { DEVELOPER_PAGES } from './developer-pages.mjs';
import { NAV_SLUGS } from './site-nav.mjs';
import { STEP_YAML } from './start-copy.mjs';
import { compareVersions, firstSentence, serverVersions } from './versions.mjs';

export const ORIGIN = 'https://mckcieply.github.io';
export const SITE = ORIGIN + '/Auth-Core/';
export const REPOSITORY = 'https://github.com/MckCieply/Auth-Core';
export const SUMMARY_LIMIT = 400;

const BASE_PATH = '/Auth-Core/';
const FENCE = /^\s*(```|~~~)/;
const TAG = /<(\/?)([A-Za-z][A-Za-z0-9]*)((?:\s+[A-Za-z][\w-]*(?:="[^"]*")?)*)\s*(\/?)>/g;
const ATTRIBUTE = /([A-Za-z][\w-]*)(?:="([^"]*)")?/g;
const CODE_SPAN = /`[^`\n]*`/g;
const IMPORT = /^import\s.+\sfrom\s+['"][^'"]+['"];?\s*$/;
const SITE_LINK = /\]\((\/[^)\s]*)/g;
const VERSION_FILE = /^(\d+\.\d+\.\d+)\.json$/;

const lf = (text) => String(text).replace(/\r\n/g, '\n');

// The front matter's top-level "key: value" lines; a quoted value is read as a JSON string, an indented or empty one is skipped.
export function parseFrontMatter(page, text) {
  const source = lf(text);
  const found = /^---\n([\s\S]*?)\n---\n/.exec(source);
  if (!found) throw new Error(page + ': no front matter');
  const data = {};
  for (const line of found[1].split('\n')) {
    const pair = /^([A-Za-z][A-Za-z0-9_]*):[ \t]*(.*)$/.exec(line);
    if (!pair || pair[2].trim() === '') continue;
    const value = pair[2].trim();
    if (value.startsWith('"')) data[pair[1]] = JSON.parse(value);
    else if (value.startsWith("'")) data[pair[1]] = value.slice(1, -1).replaceAll("''", "'");
    else data[pair[1]] = value;
  }
  if (!data.title || !data.description) throw new Error(page + ': the front matter needs a title and a description');
  return { data, body: source.slice(found[0].length) };
}

function attributesOf(text) {
  const attributes = {};
  for (const match of text.matchAll(ATTRIBUTE)) attributes[match[1]] = match[2] ?? true;
  return attributes;
}

// Strings and tags, in order. Import lines go; lines in a code fence and tags in a code span are text.
function tokens(body) {
  const out = [];
  let fenced = false;
  for (const line of lf(body).split('\n')) {
    if (FENCE.test(line)) {
      fenced = !fenced;
      out.push(line + '\n');
      continue;
    }
    if (fenced) {
      out.push(line + '\n');
      continue;
    }
    if (IMPORT.test(line)) continue;
    const spans = [...line.matchAll(CODE_SPAN)].map((m) => [m.index, m.index + m[0].length]);
    let last = 0;
    for (const match of line.matchAll(TAG)) {
      if (spans.some(([start, end]) => match.index >= start && match.index < end)) continue;
      out.push(line.slice(last, match.index));
      out.push({ close: match[1] === '/', name: match[2], attributes: attributesOf(match[3]), selfClosing: match[4] === '/' });
      last = match.index + match[0].length;
    }
    out.push(line.slice(last) + '\n');
  }
  return out;
}

function tree(page, list) {
  const root = { name: '', attributes: {}, children: [] };
  const stack = [root];
  for (const token of list) {
    const top = stack[stack.length - 1];
    if (typeof token === 'string') top.children.push(token);
    else if (token.close) {
      if (top.name !== token.name) throw new Error(page + ': </' + token.name + '> closes <' + (top.name || 'nothing') + '>');
      stack.pop();
    } else {
      const node = { name: token.name, attributes: token.attributes, children: [] };
      top.children.push(node);
      if (!token.selfClosing) stack.push(node);
    }
  }
  if (stack.length > 1) throw new Error(page + ': <' + stack[stack.length - 1].name + '> is not closed');
  return root;
}

// Removes the blank lines around the text and the indent that all its lines share.
function dedent(text) {
  const lines = text.split('\n');
  while (lines.length && !lines[0].trim()) lines.shift();
  while (lines.length && !lines[lines.length - 1].trim()) lines.pop();
  const indents = lines.filter((line) => line.trim()).map((line) => /^ */.exec(line)[0].length);
  const cut = indents.length ? Math.min(...indents) : 0;
  return lines.map((line) => line.slice(Math.min(cut, /^ */.exec(line)[0].length))).join('\n');
}

const block = (text) => '\n\n' + text + '\n\n';

function required(page, name, attributes, key) {
  if (typeof attributes[key] !== 'string' || !attributes[key]) throw new Error(page + ': <' + name + '> needs the attribute ' + key);
  return attributes[key];
}

function versionList(page, context) {
  return serverVersions(context.versions).map((entry) => {
    const summary = context.summaries[entry.version];
    if (!summary) throw new Error(page + ': VersionList: no English summary for ' + entry.version);
    return '## ' + entry.version + ' - ' + entry.date + '\n\n' + summary;
  }).join('\n\n');
}

function startBento(page, context) {
  const c = context.copy.start;
  const d = c.diagram;
  const address = (slug) => SITE + slug + '.md';
  const latest = serverVersions(context.versions).slice(0, 3)
    .map((entry) => '- ' + entry.version + ' (' + entry.date + '): ' + firstSentence(context.summaries[entry.version] ?? ''));
  const yaml = '   ```yaml\n' + STEP_YAML.split('\n').map((line) => '   ' + line).join('\n') + '\n   ```';
  return [
    '## ' + c.benefitsHeading,
    ...c.benefits.map((benefit) => '### ' + benefit.title + '\n\n' + benefit.text),
    '## ' + c.diagramHeading,
    [
      '1. **' + d.frontend.name + '**: ' + d.frontend.text,
      '2. **' + d.proxy.name + '**: ' + d.proxy.text,
      '   - `' + d.auth.path + '` **' + d.auth.name + '**: ' + d.auth.text,
      '   - `' + d.api.path + '` **' + d.api.name + '**: ' + d.api.text,
    ].join('\n'),
    '## ' + c.licenceHeading,
    c.licenceText + '\n\n[' + c.licenceLink + '](' + address('pricing') + ')',
    '## ' + c.fitHeading,
    '### [' + c.goodFitHeading + '](' + address('fit') + ')\n\n' + c.goodFit.map((item) => '- ' + item).join('\n'),
    '### [' + c.elsewhereHeading + '](' + address('fit') + ')\n\n' + c.elsewhere.map((item) => '- ' + item).join('\n'),
    '## ' + c.versionsHeading,
    latest.join('\n') + '\n\n[' + c.versionsLink + '](' + address('versions') + ')',
    '## ' + c.stepsHeading,
    c.steps.map((step, index) => (index + 1) + '. **' + step.title + '** ' + step.text + (index === 0 ? '\n\n' + yaml : '')).join('\n'),
  ].join('\n\n');
}

// One Markdown renderer per component the content pages use (A2). A component without one fails the build (criterion 3).
export const RENDERERS = {
  CardGrid: (page, attributes, inner) => block(dedent(inner)),
  Card: (page, attributes, inner) => block('## ' + required(page, 'Card', attributes, 'title') + '\n\n' + dedent(inner)),
  Picks: (page, attributes, inner) => block(dedent(inner)),
  LinkButton: (page, attributes, inner) => '[' + inner.trim() + '](' + required(page, 'LinkButton', attributes, 'href') + ')',
  CurrentVersion: (page, attributes, inner, context) => serverVersions(context.versions)[0].version,
  VersionList: (page, attributes, inner, context) => block(versionList(page, context)),
  StartBento: (page, attributes, inner, context) => block(startBento(page, context)),
};

function render(page, node, context) {
  const component = node.name !== '' && /^[A-Z]/.test(node.name);
  if (component && !Object.hasOwn(RENDERERS, node.name)) {
    throw new Error(page + ': the component <' + node.name + '> has no Markdown renderer in site/src/lib/llms.mjs');
  }
  const inner = node.children.map((child) => (typeof child === 'string' ? child : render(page, child, context))).join('');
  // The page itself, or a lowercase tag (HTML such as <div class="ac-buy">): its children only (M2).
  return component ? RENDERERS[node.name](page, node.attributes, inner, context) : inner;
}

// Trailing spaces go, three or more line ends become two, the text starts with its first line and ends with one line end.
function tidy(text) {
  return text.split('\n').map((line) => line.replace(/\s+$/, '')).join('\n')
    .replace(/\n{3,}/g, '\n\n').replace(/^\n+/, '').replace(/\n*$/, '\n');
}

export function mdxToMarkdown(page, body, context) {
  return tidy(render(page, tree(page, tokens(body)), context));
}

// A link to a site path: a page with a copy becomes the copy's absolute address, any other path an absolute address; the fragment
// and the title stay. A link to a root path outside the site fails. Code fences are left alone.
export function absoluteLinks(page, markdown, slugs) {
  let fenced = false;
  return markdown.split('\n').map((line) => {
    if (FENCE.test(line)) {
      fenced = !fenced;
      return line;
    }
    if (fenced) return line;
    return line.replace(SITE_LINK, (match, target) => {
      if (!target.startsWith(BASE_PATH)) throw new Error(page + ': the link ' + target + ' is outside the site');
      const hash = target.indexOf('#');
      const path = (hash < 0 ? target : target.slice(0, hash)).slice(BASE_PATH.length).replace(/\/$/, '');
      const fragment = hash < 0 ? '' : target.slice(hash);
      const slug = path === '' ? 'index' : path;
      return '](' + (slugs.has(slug) ? SITE + slug + '.md' + fragment : ORIGIN + target);
    });
  }).join('\n');
}

export function checkSummary(text) {
  const summary = lf(text ?? '').trim();
  const name = 'site/src/data/llms-summary.txt';
  if (!summary) throw new Error(name + ' is missing or empty');
  if (summary.length > SUMMARY_LIMIT) throw new Error(name + ' has ' + summary.length + ' characters; at most ' + SUMMARY_LIMIT);
  if (summary.includes('\n')) throw new Error(name + ' must be one paragraph on one line');
  if (!summary.endsWith('.')) throw new Error(name + ' must end with a full stop');
  if (/[`*_#[\]<>]/.test(summary)) throw new Error(name + ' holds Markdown; write plain text');
  return summary;
}

export function copyOf(title, description, body) {
  return '# ' + title + '\n\n> ' + description + '\n\n' + lf(body).replace(/^\n+/, '').replace(/\n*$/, '\n');
}

const bySlug = (a, b) => (a.slug < b.slug ? -1 : a.slug > b.slug ? 1 : 0);

// Start here and Optional: the developer pages in table order. About the project: the start page, NAV_SLUGS, then the rest by slug.
export function pageOrder(pages) {
  const find = (slug) => {
    const found = pages.find((entry) => entry.slug === slug);
    if (!found) throw new Error('the developer page ' + slug + ' is missing from src/content/docs/developers/ (run the prebuild)');
    return found;
  };
  for (const entry of pages) {
    if (entry.slug.startsWith('developers/') && !DEVELOPER_PAGES.some((listed) => listed.slug === entry.slug)) {
      throw new Error(entry.slug + '.md is not in DEVELOPER_PAGES (site/src/lib/developer-pages.mjs)');
    }
  }
  const root = pages.filter((entry) => !entry.slug.includes('/'));
  const navigation = ['index', ...NAV_SLUGS];
  return {
    start: DEVELOPER_PAGES.filter((entry) => entry.section === 'Start here').map((entry) => find(entry.slug)),
    about: [
      ...navigation.map((slug) => root.find((entry) => entry.slug === slug)).filter(Boolean),
      ...root.filter((entry) => !navigation.includes(entry.slug)).sort(bySlug),
    ],
    optional: DEVELOPER_PAGES.filter((entry) => entry.section === 'Optional').map((entry) => find(entry.slug)),
  };
}

export function llmsTxt(order, summary, version, openapi) {
  const line = (entry) => '- [' + entry.title + '](' + SITE + entry.slug + '.md): ' + entry.description;
  const parts = [
    '# Auth-Core\n\n> ' + summary + ' Current version ' + version + '. Start a local stack with `scripts/dev-stack.sh up` in a clone of '
      + REPOSITORY + '.',
    '## Start here\n\n' + order.start.map(line).join('\n'),
  ];
  if (openapi.length) {
    parts.push('## API\n\n' + [
      '- [OpenAPI, latest](' + SITE + 'openapi/latest.json): the HTTP API of the current release',
      ...openapi.map((name) => {
        const number = VERSION_FILE.exec(name)[1];
        return '- [OpenAPI ' + number + '](' + SITE + 'openapi/' + name + '): the HTTP API of release ' + number;
      }),
    ].join('\n'));
  }
  parts.push('## About the project\n\n' + order.about.map(line).join('\n'));
  parts.push('## Optional\n\n' + order.optional.map(line).join('\n'));
  return parts.join('\n\n') + '\n';
}

export function llmsFull(entries) {
  return entries.map((entry) => 'Source: ' + entry.url + '\n\n' + entry.text).join('\n---\n\n');
}

// pages: [{ file: 'pricing.mdx' | 'developers/errors.md', text }]; openapiNames: the names in site/openapi/.
export function buildOutputs({ pages, versions, summaries, copy, summary, openapiNames }) {
  const paragraph = checkSummary(summary);
  const context = { versions, summaries, copy };
  const parsed = pages.map((entry) => {
    const { data, body } = parseFrontMatter(entry.file, entry.text);
    const markdown = entry.file.endsWith('.mdx') ? mdxToMarkdown(entry.file, body, context) : body;
    return { file: entry.file, slug: entry.file.replace(/\.mdx?$/, ''), title: data.title, description: data.description, markdown };
  });
  const slugs = new Set(parsed.map((entry) => entry.slug));
  const order = pageOrder(parsed);
  const listed = [...order.start, ...order.about, ...order.optional];
  const files = {};
  for (const entry of listed) {
    files[entry.slug + '.md'] = copyOf(entry.title, entry.description, absoluteLinks(entry.file, entry.markdown, slugs));
  }
  const openapi = openapiNames.filter((name) => VERSION_FILE.test(name))
    .sort((a, b) => compareVersions(VERSION_FILE.exec(b)[1], VERSION_FILE.exec(a)[1]));
  files['llms.txt'] = llmsTxt(order, paragraph, serverVersions(versions)[0].version, openapi);
  files['llms-full.txt'] = llmsFull(listed.map((entry) => ({ url: SITE + entry.slug + '.md', text: files[entry.slug + '.md'] })));
  return { files, openapi };
}
```

Notes for the implementer:
- `pages` with `developers/x.md` holds the generated developer pages; their links already point at `/Auth-Core/developers/<slug>/#...`
  (Task 10), so `absoluteLinks` turns them into `.md` addresses.
- A `.md` source's body is used as it is (A2): only `copyOf` touches it (line ends, outer blank lines).
- `RENDERERS` takes `page` first so a missing attribute names the page. Do not add a renderer for a component no page uses.
- The real `pricing.mdx` has a `mailto:` button: its copy keeps that address, as the HTML page does. Do not write the address into a
  test, a comment or the plan's report; the tests use `example.com`.

`site/scripts/llms.mjs` (LF):

```js
// postbuild (spec 0022, A2 and A3), after check-links.mjs: writes the Markdown copy of every English page, llms.txt, llms-full.txt
// and the OpenAPI copies into dist/. The content is decided by src/lib/llms.mjs; this script only reads and writes files.
import { copyFileSync, existsSync, mkdirSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { copyFor } from '../src/lib/copy.mjs';
import { buildOutputs } from '../src/lib/llms.mjs';
import { summariesFor } from '../src/lib/summaries.mjs';

const site = join(dirname(fileURLToPath(import.meta.url)), '..');
const dist = join(site, 'dist');
const docs = join(site, 'src', 'content', 'docs');
const developers = join(docs, 'developers');
const openapiDir = join(site, 'openapi');
const summaryFile = join(site, 'src', 'data', 'llms-summary.txt');

function fail(message) {
  console.error('llms failed: ' + message);
  process.exit(1);
}

if (!existsSync(dist)) fail('dist/ is missing: run astro build first');
if (!existsSync(developers)) fail('src/content/docs/developers/ is missing: run the prebuild first');
const pages = [];
for (const name of readdirSync(docs).sort()) {
  if (/\.mdx?$/.test(name) && name !== '404.mdx') pages.push({ file: name, text: readFileSync(join(docs, name), 'utf8') });
}
for (const name of readdirSync(developers).sort()) {
  if (name.endsWith('.md')) pages.push({ file: 'developers/' + name, text: readFileSync(join(developers, name), 'utf8') });
}
const openapiNames = existsSync(openapiDir) ? readdirSync(openapiDir).sort() : [];

let outputs;
try {
  outputs = buildOutputs({
    pages,
    versions: JSON.parse(readFileSync(join(site, 'src', 'data', 'versions.json'), 'utf8')),
    summaries: summariesFor('en'),
    copy: copyFor('en'),
    summary: existsSync(summaryFile) ? readFileSync(summaryFile, 'utf8') : '',
    openapiNames,
  });
} catch (error) {
  fail(error.message);
}

for (const [name, text] of Object.entries(outputs.files)) {
  mkdirSync(dirname(join(dist, name)), { recursive: true });
  writeFileSync(join(dist, name), text);
}
if (outputs.openapi.length) {
  mkdirSync(join(dist, 'openapi'), { recursive: true });
  for (const name of outputs.openapi) copyFileSync(join(openapiDir, name), join(dist, 'openapi', name));
  copyFileSync(join(openapiDir, outputs.openapi[0]), join(dist, 'openapi', 'latest.json'));
}
const copies = Object.keys(outputs.files).filter((name) => name.endsWith('.md')).length;
console.log('llms ok: ' + copies + ' Markdown copies, llms.txt, llms-full.txt, ' + outputs.openapi.length + ' OpenAPI files');
```

`site/src/data/llms-summary.txt` (LF, one line, no Markdown, ends with a full stop; check it is at most 400 characters with
`python -c "import sys; t=open(sys.argv[1],encoding='utf-8').read().strip(); print(len(t))" site/src/data/llms-summary.txt`):

```text
Auth-Core is an authentication server for B2B apps that runs on your own server, in its own container with its own PostgreSQL database. It provides accounts, sign-in with a password or with Google, Microsoft and GitHub, companies with roles and permissions, and API keys for programs. A backend in any programming language checks its access tokens (JWT, RS256) against a JWKS.
```

`site/package.json`, `postbuild`: `"node scripts/check-links.mjs && node scripts/llms.mjs"` (Task 12 appends the checker).

- [ ] **Step 4: Run the tests and the build**

```bash
cd site
node --test scripts/llms.test.mjs > ../.superpowers/sprint-ai/logs/0022-task11-unit.log 2>&1; echo "unit exit $?"
npm run build > ../.superpowers/sprint-ai/logs/0022-task11-build.log 2>&1; echo "build exit $?"
ls dist/*.md dist/developers/*.md | wc -l
head -c 1500 dist/llms.txt
```

Expected: both exit 0; 13 copies (six root pages, seven developer pages); `llms.txt` has `## Start here`, `## About the project`,
`## Optional` and no `## API` (M3: `site/openapi/` is empty in this PR). Read `dist/pricing.md`, `dist/index.md`, `dist/compare.md` and
`dist/versions.md` once by eye: no `<`-tag of a component left, no `import` line, the Picks table intact, every site link ends in `.md`
or is absolute. A conversion that reads wrong is a stop-and-report with the file and the line.

**Teeth:** (1) Delete the `Picks` renderer: the build fails with "compare.mdx: the component <Picks> has no Markdown renderer". (2) Sort
`openapi` with `localeCompare` instead of `compareVersions`: the API-section test fails (0.9.0 above 0.10.0). (3) In `pageOrder`, use
`root` in file order instead of the navigation order: the determinism test fails. (4) Make the lowercase branch of `render` throw like a
component: the M2 test fails. Restore each.

- [ ] **Step 5: Hand back.** Commit message: `feat(site): llms.txt, llms-full.txt and a Markdown copy of every English page`

---

### Task 12: `check-llms.mjs`

Criteria 1 (the check half), 2 and 11.

**Files:**
- Create: `site/scripts/check-llms.mjs`, `site/scripts/check-llms.test.mjs`
- Modify: `site/package.json` (`postbuild` only)
- Must not touch: `site/src/lib/llms.mjs`, `site/scripts/llms.mjs` (the checker shares no code with the generator, A4)

**Interfaces:**
- Consumes: `dist/` as written by Tasks 10 and 11; `TARGETS` from `site/src/lib/locales.mjs` (the five locale folders). Nothing else.
- Produces: `checkDist(dist, locales = TARGETS) -> string[]` (sorted problems, `[]` when the folder passes), exported from
  `site/scripts/check-llms.mjs`. Run as a script (`import.meta.main`, Node 24) it checks `site/dist/` and exits 1 on any problem.

- [ ] **Step 1: Write the failing test**

`site/scripts/check-llms.test.mjs` (LF):

```js
// Tests of the dist/ checker (spec 0022, A4 and criterion 11): one case per rule on a fixture folder. Run:
// node --test scripts/check-llms.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { checkDist } from './check-llms.mjs';

const SITE = 'https://mckcieply.github.io/Auth-Core/';
const COPIES = ['index.md', 'pricing.md', 'developers/errors.md'];

function base() {
  const files = {
    'index.html': '<h1>Start</h1>',
    'pricing/index.html': '<h1>Pricing</h1>',
    'developers/errors/index.html': '<h3 id="no_membership">no_membership</h3><h3 id="invalid_grant">invalid_grant</h3>',
    '404.html': '<h1>Not found</h1>',
    'pl/index.html': '<h1>Start</h1>',
    'pl/pricing/index.html': '<h1>Cennik</h1>',
    'pl/developers/errors/index.html': '<h1>fallback</h1>',
    'index.md': '# Start\n\n> The start page.\n\nBody.\n',
    'pricing.md': '# Pricing\n\n> The price.\n\nOne price.\n',
    'developers/errors.md': '# Errors\n\n> The codes.\n\n### invalid_grant\n\nStatus: 400\n\n### no_membership\n\nStatus: 403\n',
    'openapi/0.9.0.json': '{"version":"0.9.0"}\n',
    'openapi/0.10.0.json': '{"version":"0.10.0"}\n',
    'openapi/latest.json': '{"version":"0.10.0"}\n',
  };
  files['llms.txt'] = '# Auth-Core\n\n> Summary.\n\n## Start here\n\n- [Errors](' + SITE + 'developers/errors.md): The codes.\n\n## API\n\n'
    + '- [OpenAPI, latest](' + SITE + 'openapi/latest.json): latest\n- [OpenAPI 0.10.0](' + SITE + 'openapi/0.10.0.json): x\n'
    + '- [OpenAPI 0.9.0](' + SITE + 'openapi/0.9.0.json): x\n\n## About the project\n\n'
    + '- [Start](' + SITE + 'index.md): The start page.\n- [Pricing](' + SITE + 'pricing.md): The price.\n';
  files['llms-full.txt'] = COPIES.map((name) => 'Source: ' + SITE + name + '\n\n' + files[name]).join('\n---\n\n');
  return files;
}

function check(change = () => {}) {
  const files = base();
  change(files);
  const dir = mkdtempSync(join(tmpdir(), 'check-llms-'));
  try {
    for (const [name, text] of Object.entries(files)) {
      mkdirSync(dirname(join(dir, name)), { recursive: true });
      writeFileSync(join(dir, name), text);
    }
    return checkDist(dir, ['pl']);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
}
const has = (problems, pattern) => assert.ok(problems.some((p) => pattern.test(p)), JSON.stringify(problems));

test('a complete folder passes; locale pages and 404 need no copy', () => {
  assert.deepEqual(check(), []);
});

test('rule 1: an English HTML page without its .md copy fails naming the page', () => {
  has(check((f) => delete f['pricing.md']), /^pricing\/index\.html has no Markdown copy pricing\.md$/);
});

test('rule 2: a copy without a line in llms.txt fails naming the copy (criterion 2)', () => {
  has(check((f) => { f['llms.txt'] = f['llms.txt'].replace(/^- \[Pricing\].*\n/m, ''); }), /^pricing\.md has no line in llms\.txt$/);
});

test('rule 3: a link in llms.txt to a missing file, or off the site, fails', () => {
  has(check((f) => { f['llms.txt'] += '- [Gone](' + SITE + 'gone.md): x\n'; }), /llms\.txt links to .*gone\.md, which is not a file of dist\//);
  has(check((f) => { f['llms.txt'] += '- [Elsewhere](https://example.com/x.md): x\n'; }), /llms\.txt links outside the site: https:\/\/example\.com\/x\.md/);
});

test('rule 4: llms-full.txt without a copy text, or with a Source that llms.txt does not list, fails', () => {
  has(check((f) => { f['llms-full.txt'] = f['llms-full.txt'].replace('One price.', 'Another price.'); }),
    /^llms-full\.txt lacks the text of pricing\.md$/);
  has(check((f) => { f['llms-full.txt'] += '\n---\n\nSource: ' + SITE + 'other.md\n\nX\n'; }),
    /llms-full\.txt has Source: .*other\.md, which llms\.txt does not list/);
});

test('rule 5: latest.json must equal the highest version by number', () => {
  has(check((f) => { f['openapi/latest.json'] = f['openapi/0.9.0.json']; }), /openapi\/latest\.json differs from openapi\/0\.10\.0\.json/);
  has(check((f) => delete f['openapi/latest.json']), /openapi\/latest\.json is missing/);
  assert.deepEqual(check((f) => {
    for (const name of Object.keys(f)) if (name.startsWith('openapi/')) delete f[name];
    f['llms.txt'] = f['llms.txt'].replace(/## API\n\n(- .*\n)+\n/, '');
  }), []);
});

test('criterion 11: every code heading of errors.md has its id in the HTML page', () => {
  has(check((f) => { f['developers/errors/index.html'] = '<h3 id="invalid_grant">invalid_grant</h3>'; }),
    /developers\/errors\/index\.html has no id="no_membership"/);
  has(check((f) => {
    f['developers/errors.md'] = '# Errors\n\n> The codes.\n\nNo codes.\n';
    f['llms-full.txt'] = COPIES.map((name) => 'Source: ' + SITE + name + '\n\n' + f[name]).join('\n---\n\n');
  }), /developers\/errors\.md has no "### <code>" heading/);
  has(check((f) => delete f['developers/errors.md']), /developers\/errors\.md is missing/);
});

test('missing llms.txt or llms-full.txt fails', () => {
  has(check((f) => delete f['llms.txt']), /^llms\.txt is missing$/);
  has(check((f) => delete f['llms-full.txt']), /^llms-full\.txt is missing$/);
});
```

- [ ] **Step 2: Run it to see it fail**

```bash
cd site && node --test scripts/check-llms.test.mjs > ../.superpowers/sprint-ai/logs/0022-task12-red.log 2>&1; echo "exit $?"
```

Expected: exit 1, `Cannot find module` for `./check-llms.mjs`.

- [ ] **Step 3: Write the code**

`site/scripts/check-llms.mjs` (LF):

```js
// postbuild (spec 0022, A4), after llms.mjs: checks dist/ only, with no code shared with the generator. It fails when
//   1. an English HTML page (outside the locale folders, not 404.html) has no .md copy;
//   2. a .md copy has no line in llms.txt;
//   3. a link in llms.txt does not resolve to a file of dist/;
//   4. llms-full.txt lacks the text of a .md copy, or has a Source line for an address llms.txt does not list;
//   5. openapi/latest.json differs from the file of the highest version (compared by number: 0.10.0 is above 0.9.0);
// and (criterion 11) when a "### <code>" heading of developers/errors.md has no id="<code>" in developers/errors/index.html.
import { existsSync, readFileSync, readdirSync, statSync } from 'node:fs';
import { dirname, join, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
import { TARGETS } from '../src/lib/locales.mjs';

const SITE = 'https://mckcieply.github.io/Auth-Core/';
const VERSION_FILE = /^openapi\/(\d+)\.(\d+)\.(\d+)\.json$/;

function higher(a, b) {
  for (let index = 1; index <= 3; index++) if (Number(a[index]) !== Number(b[index])) return Number(a[index]) > Number(b[index]);
  return false;
}

export function checkDist(dist, locales = TARGETS) {
  const names = readdirSync(dist, { recursive: true })
    .map((name) => String(name).split(sep).join('/'))
    .filter((name) => statSync(join(dist, name)).isFile())
    .sort();
  const files = new Set(names);
  const read = (name) => readFileSync(join(dist, name));
  const text = (name) => read(name).toString('utf8');
  const english = (name) => !locales.some((code) => name.startsWith(code + '/'));
  const problems = [];

  for (const required of ['llms.txt', 'llms-full.txt', 'developers/errors.md']) {
    if (!files.has(required)) problems.push(required + ' is missing');
  }
  const llms = files.has('llms.txt') ? text('llms.txt') : '';
  const full = files.has('llms-full.txt') ? text('llms-full.txt') : '';
  const links = [...llms.matchAll(/\]\(([^)\s]+)\)/g)].map((match) => match[1]);
  const listed = new Set(links);
  const copies = names.filter((name) => name.endsWith('.md') && english(name));

  // 1
  for (const name of names.filter((item) => item.endsWith('.html') && english(item) && item !== '404.html')) {
    const copy = name === 'index.html' ? 'index.md' : name.replace(/\/index\.html$/, '.md').replace(/\.html$/, '.md');
    if (!files.has(copy)) problems.push(name + ' has no Markdown copy ' + copy);
  }
  // 2
  if (files.has('llms.txt')) {
    for (const copy of copies) if (!listed.has(SITE + copy)) problems.push(copy + ' has no line in llms.txt');
  }
  // 3
  for (const link of links) {
    if (!link.startsWith(SITE)) problems.push('llms.txt links outside the site: ' + link);
    else if (!files.has(link.slice(SITE.length).split('#')[0])) problems.push('llms.txt links to ' + link + ', which is not a file of dist/');
  }
  // 4
  if (files.has('llms-full.txt')) {
    for (const copy of copies) if (!full.includes(text(copy))) problems.push('llms-full.txt lacks the text of ' + copy);
    for (const match of full.matchAll(/^Source: (\S+)$/gm)) {
      if (!listed.has(match[1])) problems.push('llms-full.txt has Source: ' + match[1] + ', which llms.txt does not list');
    }
  }
  // 5
  const versions = names.map((name) => VERSION_FILE.exec(name)).filter(Boolean);
  if (versions.length) {
    const top = versions.reduce((best, item) => (higher(item, best) ? item : best));
    if (!files.has('openapi/latest.json')) problems.push('openapi/latest.json is missing; it must equal ' + top[0]);
    else if (!read('openapi/latest.json').equals(read(top[0]))) problems.push('openapi/latest.json differs from ' + top[0]);
  }
  // criterion 11
  if (files.has('developers/errors.md')) {
    const codes = [...text('developers/errors.md').matchAll(/^### ([a-z_]+)$/gm)].map((match) => match[1]);
    if (!codes.length) problems.push('developers/errors.md has no "### <code>" heading');
    const html = files.has('developers/errors/index.html') ? text('developers/errors/index.html') : '';
    for (const code of codes) {
      if (!html.includes('id="' + code + '"')) problems.push('developers/errors/index.html has no id="' + code + '"');
    }
  }
  return problems.sort();
}

if (import.meta.main) {
  const dist = join(dirname(fileURLToPath(import.meta.url)), '..', 'dist');
  if (!existsSync(dist)) {
    console.error('check-llms failed: dist/ is missing');
    process.exit(1);
  }
  const problems = checkDist(dist);
  if (problems.length) {
    console.error('check-llms failed:\n  ' + problems.join('\n  '));
    process.exit(1);
  }
  console.log('check-llms ok');
}
```

`site/package.json`, `postbuild`: `"node scripts/check-links.mjs && node scripts/llms.mjs && node scripts/check-llms.mjs"` (A4).

The `import.meta.main` guard keeps the prebuild's `node --test scripts/*.test.mjs` from running the check on a missing `dist/`. It needs
Node 24.2 or later; the site workflow uses `node-version: 24` and this machine has 24.19. If `node --version` prints a lower 24.x
anywhere the build runs, stop and report.

- [ ] **Step 4: Run the tests and the build**

```bash
cd site
node --test scripts/check-llms.test.mjs > ../.superpowers/sprint-ai/logs/0022-task12-unit.log 2>&1; echo "unit exit $?"
npm run build > ../.superpowers/sprint-ai/logs/0022-task12-build.log 2>&1; echo "build exit $?"
tail -n 3 ../.superpowers/sprint-ai/logs/0022-task12-build.log
```

Expected: both exit 0; the log ends with `llms ok: 13 Markdown copies, ...` and `check-llms ok`.

**Teeth:** (1) After a build, delete `dist/pricing.md` and run `node scripts/check-llms.mjs`: exit 1, "pricing/index.html has no Markdown
copy pricing.md". (2) Remove the line of `pricing.md` from `dist/llms.txt` and run it again: "pricing.md has no line in llms.txt".
(3) Change `higher` to compare the strings: the rule 5 test fails. (4) Delete one `id="..."` from `dist/developers/errors/index.html`:
the check names the code. Rebuild after each.

- [ ] **Step 5: Hand back.** Commit message: `feat(site): check-llms.mjs checks the files for coding agents in dist`

---

### Task 13: Documents

Criteria 21 (`check-docs.py` reads the three new guides) and 23 (the release step in `releases.md`); the Documents section of the spec;
M8.

**Files:**
- Modify: `README.md`, `docs/operations/releases.md`, `CLAUDE.md`, `docs/deployment/vps.md`, `docs/security/threat-model.md`,
  `docs/decisions-log.md`, `.github/workflows/site.yml`, `scripts/check-docs.py` (the `DOCUMENTS` list only),
  `docs/integration/python-fastapi.md` (only what `check-docs.py` names)
- Must not touch: `CHANGELOG.md` (Task 14), any code or test, the six summary files

**Interfaces:**
- Consumes: the files of Tasks 2, 6, 7 and 9 (`docs/integration/dev-stack.md`, `docs/integration/errors.md`,
  `scripts/openapi-snapshot.sh`, `scripts/dev-stack.sh`).
- Produces: nothing code reads.

- [ ] **Step 1: See the check fail on the new list**

In `scripts/check-docs.py`, add to `DOCUMENTS` after `"docs/integration/angular.md"`:

```python
    "docs/integration/python-fastapi.md",
    "docs/integration/dev-stack.md",
    "docs/integration/errors.md",
```

Run `python scripts/check-docs.py > .superpowers/sprint-ai/logs/0022-task13-red.log 2>&1; echo "exit $?"`. Expected: exit 1. On the
code this plan checked, `python-fastapi.md` line 385 names `tests/conftest.py`, which is not a path of the repository (rule 2). Any other
finding in `dev-stack.md` or `errors.md` is fixed in that guide.

- [ ] **Step 2: Fix the guides, not the rules**

`docs/integration/python-fastapi.md` line 385: the stand-in `VerifyStandIn` lives in `samples/notes-api/tests/conftest.py`. Write
"(the notes sample's `samples/notes-api/tests/conftest.py` has one, `VerifyStandIn`)". Fix every other finding the same way: make the
guide name the real path, test or setting. A finding that only a rule change would clear is a stop-and-report.

- [ ] **Step 3: Write the document edits**

1. `README.md`, under `## Develop it`, after the sentence "Needs the .NET 10 SDK, ..." and before the code block (M8):

   ```markdown
   To start PostgreSQL, Auth-Core and the notes sample with seeded accounts and an API key in one command, run `scripts/dev-stack.sh up`
   ([`docs/integration/dev-stack.md`](docs/integration/dev-stack.md)). The steps below are the end-to-end checks.
   ```

2. `docs/operations/releases.md`, `## Before the tag`: change the lead-in to "Every version needs its OpenAPI copy and its summary in the
   six languages of the site, or the site's build fails:" and insert a new step 1, renumbering the four that follow to 2 to 5:

   ```markdown
   1. Run `scripts/openapi-snapshot.sh`; if it rewrote `docs/api/openapi.json`, commit it. Copy it to `site/openapi/<version>.json`
      (for example `cp docs/api/openapi.json site/openapi/0.7.0.json`) in the same commit that writes the changelog heading
      `## <version>`. `OpenApiSnapshotTests` fails until the copy equals the snapshot, and the site's prebuild fails for a server
      version from 0.7.0 on that has no copy.
   ```

3. `CLAUDE.md`, `## Release condition`: after the list of six files and before "The English is one to two sentences ...", add:

   ```markdown
   A server version from 0.7.0 on also needs `site/openapi/<version>.json`, a copy of `docs/api/openapi.json` made in the same commit as
   the changelog heading `## <version>`. Without it the site's build fails on the next push to `main`, as with a missing summary.
   ```

   If the executor's tooling refuses to edit `CLAUDE.md`, leave it and say so in the report; the orchestrator makes this one edit.

4. `docs/deployment/vps.md`, `## Upgrading to a new version`: after step 1 add the paragraph (indented as part of step 1):

   ```markdown
      0.7.0: a host outside Development now refuses to start when any `Auth__DevSeed__*` value is set, `Auth__DevSeed__Enabled=false`
      included. The message names the key; remove it from the environment.
   ```

5. `.github/workflows/site.yml`, `on.push.paths`: add, after `'tools/i18n/**'`,

   ```yaml
         - 'docs/integration/**'
         - docs/operations/api-keys.md
         - 'docs/deployment/**'
         - 'docs/api/**'
   ```

6. `docs/security/threat-model.md`:
   - A new section `## Development seed and dev stack` after the `## Operator CLI` section (before `## API keys`), with one sentence of
     introduction ("Spec 0022: the development seeder and `scripts/dev-stack.sh`. The seeder runs only on a Development host with the
     opt-in `Auth:DevSeed:Enabled=true`.") and the table of the spec's first five rows, copied word for word from the spec's
     "Threat-model additions" (rows E, E, I, S, I), then the line "Not applicable: R, D (the stack runs on one developer's machine)."
   - In `## Auth-Core`, append the spec's last three rows (I `docs_url`, I the public OpenAPI file, T a published guide's link) at the end
     of the table, word for word.
   - In `## Residual risks`, the introduction's parenthesis ends "...; 82 to 85 are spec 0021's; 86 to 88 are spec 0022's)." and items
     86, 87 and 88 follow item 85, word for word from the spec. These numbers are fixed: plan 0022 merges into
     `sprint/ai-integration` before spec 0023's work, and 0023 takes residual risks 89 to 95. Do not renumber.

7. `docs/decisions-log.md`: after D60, a new section

   ```markdown
   ## Docs an agent can read, errors that link the fix, one-command dev stack (spec 0022), 2026-12-06
   ```

   with one entry per spec decision 1 to 14, numbered D61 to D74 in the spec's order, then one entry per ruling M1 to M8 of this plan
   as the orchestrator confirmed it, D75 to D82. Each entry follows the existing format: `### Dnn. <the decision's bold sentence
   without its full stop>`, then the bullets **Chosen:** (the decision in one or two sentences), **Rejected:** (its "Rejected:"
   text), **Why:** (the reason sentences), **Undo:** (from "Cost if wrong", or "not applicable before the release" when the decision
   has none). The entries of spec decisions 3, 4 and 6 end their heading with " — review in the morning". Three written out:

   ```markdown
   ### D63. The AI files and the Markdown copies are English only — review in the morning

   - **Chosen:** `llms.txt`, `llms-full.txt` and the `.md` copies are English; the developer pages are left out of translation and
     fall back to English under each locale.
   - **Rejected:** a copy and an `llms.txt` per locale.
   - **Why:** English is the source and coding agents read it; five more sets of files would add no content and five guide
     translations for the owner to review.
   - **Undo:** add locales later; the change is additive.

   ### D64. The OpenAPI document is committed per release, not generated in CI — review in the morning

   - **Chosen:** `docs/api/openapi.json`, guarded by `OpenApiSnapshotTests` against the real server, copied to
     `site/openapi/<version>.json` at release.
   - **Rejected:** running the server in the site workflow; generating the document at build time.
   - **Why:** the repository has no PR CI, the site workflow has no .NET, and the server refuses to start without key material.
   - **Undo:** a release that skips the step publishes no file for its version; `OpenApiReleaseCheck` and the prebuild catch it
     before the tag.

   ### D66. The field is `docs_url`, fixed to the public site, unversioned, not configurable — review in the morning

   - **Chosen:** `docs_url` = `https://mckcieply.github.io/Auth-Core/developers/errors/#<code>` on every catalog code.
   - **Rejected:** `error_uri` (OpenIddict already writes it); RFC 9457 `type` with `application/problem+json`; a configurable base; a
     versioned address.
   - **Why:** codes are never renamed or removed, the site serves only the latest docs, and the server does not know its release.
   - **Undo:** hard once clients read the field; an older server links to the newest text of a code, and `Since:` tells the reader.
   ```

   A ruling the orchestrator changed is logged as changed. The numbers D61 to D82 are fixed: plan 0022 merges first, and spec 0023
   starts its entries at D100. If the log already holds an entry numbered D61 to D82 when you start, stop and report.

- [ ] **Step 4: Run the checks**

```bash
python scripts/check-docs.py > .superpowers/sprint-ai/logs/0022-task13-docs.log 2>&1; echo "check-docs exit $?"
python scripts/check-docs.py --self-test > .superpowers/sprint-ai/logs/0022-task13-selftest.log 2>&1; echo "self-test exit $?"
cd site && npm run build > ../.superpowers/sprint-ai/logs/0022-task13-build.log 2>&1; echo "build exit $?"
```

Expected: all three exit 0. The build proves the guide edits still convert (Task 10's link rewriter and Task 12's checks).

Then check the numbers, so a half-written or shifted numbering fails here and not in a reader's hands:

```bash
grep -cE '^### D(6[1-9]|7[0-9]|8[0-2])\. ' docs/decisions-log.md
grep -cE '^### D(8[3-9]|9[0-9])\. ' docs/decisions-log.md
grep -cE '^8[6-8]\. \*\*' docs/security/threat-model.md
grep -noE 'residual risks? 8[6-9]|residual risks? 9[0-9]' docs/security/threat-model.md docs/integration/dev-stack.md
```

Expected: 22, then 0, then 3. The last command prints only `residual risk 86`, `87` or `88`, on three of the new threat-model rows of
item 6 of Step 3 (86 on the E row, 87 and 88 on the S and I rows); a number of 89 or more, or a match in `dev-stack.md`, is a mistake.

**Teeth:** (1) Put `tests/conftest.py` back in `python-fastapi.md`: `check-docs.py` exits 1 naming line 385. (2) Add a line
`AUTH_DEV_SEED_EMAIL=x` to `deploy/.env.prod.example`: `check-docs.py` exits 1 with Task 2's message (an `AUTH_DEV_SEED_*` name in a
guide's code span stays allowed). Restore both.

- [ ] **Step 5: Hand back.** Commit message: `docs: the dev stack, the OpenAPI release step, the threat model and the decisions of spec 0022`

---

### Task 14: Final verification and `## Unreleased`

All criteria; M4.

**Files:**
- Modify: `CHANGELOG.md`
- Must not touch: anything else. A failure found here goes back to the task that owns the file (the orchestrator resumes that task's
  worker); this task only reports it.

**Interfaces:**
- Consumes: everything. Produces: the `## Unreleased` section that the morning release turns into `## 0.7.0 - <date>`.

- [ ] **Step 1: Write the changelog entries**

`CHANGELOG.md`: insert above `## 0.6.0 - 2026-12-06` (M4: no version heading):

```markdown
## Unreleased

Docs an agent can read, errors that link the fix, and a development stack in one command
([spec 0022](docs/superpowers/specs/0022-ai-readable-docs-and-dev-stack.md)).

### Added

- The site publishes `llms.txt`, `llms-full.txt` and a Markdown copy of every English page (`<page>.md`), and from 0.7.0 on the OpenAPI
  document of each release at `openapi/<version>.json` and `openapi/latest.json`.
- Seven developer pages on the site under "Developers", published from the repository guides: the dev stack, Angular, Python (FastAPI),
  the error codes, API keys, deploying on a server and the provider keys.
- Every error answer of Auth-Core carries `docs_url`, the address of the error code's section on the new error page
  [`docs/integration/errors.md`](docs/integration/errors.md). The other members of each body stay as they were. The token endpoints
  carry it too. The provider callback's fragment codes do not.
- `scripts/dev-stack.sh up` starts PostgreSQL, Auth-Core and the notes sample with an admin, a member, an unverified user, a second
  company and an API key, and prints them ([`docs/integration/dev-stack.md`](docs/integration/dev-stack.md)).
- `docs/api/openapi.json`, the committed OpenAPI document, and `scripts/openapi-snapshot.sh`, which rewrites it.

### Changed

- The development seeder runs only on a Development host with `Auth__DevSeed__Enabled=true`; `deploy/docker-compose.yml` sets it. It now
  also seeds a member with the plain role and an unverified user. With seed values but no opt-in it seeds nothing and logs a warning.
- The OpenAPI document's error schemas have the `docs_url` property.

### Upgrading

A host outside Development now refuses to start when any `Auth__DevSeed__*` value is set, `Auth__DevSeed__Enabled=false` included. The
message names the key; remove it from the environment.
```

Check each bullet against what the branch delivers (`git diff sprint/ai-integration --stat`); change a bullet that says more than the
code does. Then run `python scripts/check-docs.py CHANGELOG.md; echo "exit $?"` (expected 0) and
`python scripts/release-notes.py --all-json > /dev/null; echo "exit $?"` (expected 0: the script reads `## Unreleased` as it did for
0.6.0's sprint; if it refuses the heading, stop and report).

- [ ] **Step 2: The full integration suite, in the background, with a log**

```bash
export PATH="$PATH:/c/Program Files/dotnet"
export DOCKER_HOST=npipe://./pipe/dockerDesktopLinuxEngine
dotnet build Auth-Core.slnx -warnaserror -v q -nologo -maxcpucount:2 > .superpowers/sprint-ai/logs/0022-task14-build.log 2>&1; echo "build exit $?"
dotnet test --project tests/Auth.IntegrationTests --no-build --max-threads 2 > .superpowers/sprint-ai/logs/0022-task14-suite.log 2>&1; echo "suite exit $?"
```

Run the test line with `run_in_background: true` (it takes 20 to 40 minutes). Expected: exit 0. Read the summary line at the end of
the log (Polish output: "suma" is the total, "niepowodzenie" the failures, "powodzenie" the passed); write the counts before and after
this branch into the report. The count before is the total of the latest full-suite log of the sprint branch under
`.superpowers/sprint-ai/logs/`; if there is none, report "before: unknown" (do not run the suite on another branch). "suma: 0"
means nothing ran and is a failure. A failing test is named with its class and method; it is never called a flake without its name and a
second run that passes, both in the log.

Then the Linux run: `bash scripts/test-linux.sh > .superpowers/sprint-ai/logs/0022-task14-linux.log 2>&1; echo "exit $?"` (also in the
background). An Npgsql timeout there is the known re-run class: re-run once and log both runs.

- [ ] **Step 3: The other test suites and the docs checks**

```bash
( cd clients/python && python -m pytest -q ) > .superpowers/sprint-ai/logs/0022-task14-pytest.log 2>&1; echo "pytest exit $?"
( cd samples/notes-web && npm ci && npm test && npm run build ) > .superpowers/sprint-ai/logs/0022-task14-notes-web.log 2>&1; echo "notes-web exit $?"
python scripts/check-docs.py > .superpowers/sprint-ai/logs/0022-task14-docs.log 2>&1; echo "check-docs exit $?"
python scripts/check-docs.py --self-test >> .superpowers/sprint-ai/logs/0022-task14-docs.log 2>&1; echo "self-test exit $?"
python scripts/check-pins.py > .superpowers/sprint-ai/logs/0022-task14-pins.log 2>&1; echo "check-pins exit $?"
bash scripts/secret-scan.sh > .superpowers/sprint-ai/logs/0022-task14-secrets.log 2>&1; echo "secret-scan exit $?"
```

Expected: every line exit 0 (criterion 12 for the first two).

- [ ] **Step 4: The site, built twice**

```bash
cd site
npm ci > ../.superpowers/sprint-ai/logs/0022-task14-site-ci.log 2>&1; echo "ci exit $?"
npm run i18n -- check > ../.superpowers/sprint-ai/logs/0022-task14-i18n.log 2>&1; echo "i18n exit $?"
npm run build > ../.superpowers/sprint-ai/logs/0022-task14-site1.log 2>&1; echo "build 1 exit $?"
python -c "import hashlib,pathlib,sys; d=pathlib.Path('dist'); print(hashlib.sha256(b''.join(p.relative_to(d).as_posix().encode()+b'\0'+p.read_bytes() for p in sorted(d.rglob('*')) if p.is_file() and (p.suffix in ('.md','.txt') or 'openapi' in p.parts))).hexdigest())" > ../.superpowers/sprint-ai/logs/0022-task14-hash1.txt
npm run build > ../.superpowers/sprint-ai/logs/0022-task14-site2.log 2>&1; echo "build 2 exit $?"
python -c "import hashlib,pathlib,sys; d=pathlib.Path('dist'); print(hashlib.sha256(b''.join(p.relative_to(d).as_posix().encode()+b'\0'+p.read_bytes() for p in sorted(d.rglob('*')) if p.is_file() and (p.suffix in ('.md','.txt') or 'openapi' in p.parts))).hexdigest())" > ../.superpowers/sprint-ai/logs/0022-task14-hash2.txt
diff ../.superpowers/sprint-ai/logs/0022-task14-hash1.txt ../.superpowers/sprint-ai/logs/0022-task14-hash2.txt && echo "same bytes"
ls dist/*.md dist/developers/*.md | wc -l
cd ..
```

Expected: every exit 0, "same bytes" (criterion 1, the files this spec writes), 13 copies. `git status --short` shows no change under
`site/` from the build (the developer pages are git-ignored, `versions.json` is regenerated identically).

- [ ] **Step 5: The dev stack on clean Docker state, and every e2e script**

Clean state for the dev stack means no container, network or volume of the project `auth-core-dev-e2e` and none of the five ports held:

```bash
docker ps -a --filter label=com.docker.compose.project=auth-core-dev-e2e -q
docker volume ls --filter label=com.docker.compose.project=auth-core-dev-e2e -q
```

Both must print nothing; if not, `COMPOSE_PROJECT_NAME=auth-core-dev-e2e docker compose -f deploy/docker-compose.yml down -v` first (it
removes only that project). Then:

```bash
bash scripts/e2e-dev-stack.sh > .superpowers/sprint-ai/logs/0022-task14-e2e-dev-stack.log 2>&1; echo "exit $?"
```

Expected: exit 0 and the `PASS` lines of steps 1 to 5 (criteria 14, 15, 22). Then every row of the table "The e2e stacks" in Task 8
Step 3, in its order, with its compose files, project, env file, "Up" and "Teardown" commands: the Task 8 block with the log prefix
`0022-task14-e2e-`, then the `web` row (`bash scripts/e2e-web.sh`) and the `prod` row (`bash scripts/e2e-prod.sh`), each in the
background with its log, one stack at a time. `web` and `prod` compare no body; they run to prove nothing else moved. Expected: each
exit 0 (criteria 12, 13).

- [ ] **Step 6: Teeth re-checked and the text scans**

1. Re-run, one at a time, the first tooth of Tasks 1, 3, 7, 11 and 12 (each named in its task); each must fail as written there, then
   pass again after the restore. Log each in `0022-task14-teeth.log`.
2. The unicode scan of the Global Constraints over every changed file (`git diff --name-only sprint/ai-integration`): no character
   outside the allowed set.
3. Read the added lines of `git diff sprint/ai-integration -- '*.md' '*.txt' '*.json' '*.sh' '*.mjs'` for names: the diff adds no
   other company's name, no mail address other than `example.com` ones, and no personal fact about the owner (brief rule; the `.md`
   copies under `dist/` are not committed, so the site's existing pages are not part of the diff).
4. Every new or changed text file has LF line ends: `git diff --name-only sprint/ai-integration | xargs file | grep CRLF` prints
   nothing (`.gitattributes` decides the checkout; the bytes in the index must be LF).

- [ ] **Step 7: Hand back.** Commit message: `docs(changelog): the Unreleased entries of spec 0022`. The report lists the suite counts
before and after, the log of each step, and the morning items: the owner's yes on the Polish `nav.developers` (Task 10), the 0.7.0
summaries in six languages, `site/openapi/0.7.0.json` at the release (M3), and the GitHub Pages content types of `.md`, `.txt` and
`openapi/*.json` after the first deploy (spec "To verify"), and the `CLAUDE.md` release-condition edit of Task 13 Step 3 item 3, if
the implementer could not make it.
