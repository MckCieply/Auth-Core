# Spec 0022 — Docs an agent can read, errors that link the fix, one-command dev stack

- **Status:** Draft until the implementation plan. Written during the AI-integration sprint; the entries marked
  "(orchestrator ruling, review in the morning)" wait for the owner's review.
- **Date:** 2026-12-06
- **Author:** Alex
- **Issue:** none. Scope is the owner's decision D54 (phase 1 of the sprint) in [`docs/decisions-log.md`](../../decisions-log.md).
  The refresh of spec 0014, also in D54, is a separate document.
- **Release:** 0.7.0. 0.6.0 ships unchanged first.
- **Context:** specs [0018](0018-project-site.md) and [0019](0019-site-languages-and-translation-kit.md) (the site, its six languages, the i18n kit in
  `tools/i18n`), spec [0020](0020-api-keys-for-programs.md) (keys, the `create-key` CLI), spec
  [0021](0021-api-keys-self-service.md) (the OpenAPI document with keys on), the development seeder
  (`src/Auth.Server/Seeding/DevUserSeeder.cs`) and the `Auth:Testing:WindowEndpoint` guard
  (`src/Auth.Server/Testing/TestingSettings.cs`). Spec 0023 (MCP authorization) is written in parallel. The two overlap in
  `src/Auth.Server/Tokens/OpenIddictSetup.cs`, the OpenAPI snapshot `docs/api/openapi.json` (A3), the error catalog and
  the error page (B2, B4), the notes sample's compose file, `docs/decisions-log.md`, `docs/security/threat-model.md` and
  `CHANGELOG.md`. Whichever spec merges second regenerates the snapshot with `scripts/openapi-snapshot.sh` and adds its
  JSON-API error codes to `ErrorCatalog` and `errors.md` (`ErrorCatalogTests` and `ErrorDocsTests` fail until it does).
  The OAuth endpoints of spec 0023 get no `docs_url` (B1, the token-endpoint handler).

## Goal

A developer asks a coding agent to add Auth-Core sign-in to a second consumer app. Today the agent finds a site of
product pages with no developer docs, guides that live only as repository Markdown, an OpenAPI document served only by a
running server, error answers that say `{"error":"no_membership"}` and nothing more, and a dev stack that needs four
compose files, a `.env` and a manual CLI call before anything works.

In 0.7.0:

1. The site publishes `llms.txt`, `llms-full.txt`, a Markdown copy of every English page and the developer guides, and
   the OpenAPI document of each release at a stable address. A build check fails when a page is missing from them.
2. Every JSON error answer Auth-Core writes gains one field, `docs_url`, that points at the section of the error page
   explaining the cause and the fix. No existing field changes.
3. One command brings up Postgres, Auth-Core, the notes sample backend and frontend, seeds an admin, a member with a
   narrower role, a second company and an API key, and prints all of them. The seed refuses to run anywhere but
   Development with an explicit opt-in.

```sh
scripts/dev-stack.sh up
#   ... at the end:
#   App          http://localhost:8088/
#   Auth-Core    http://localhost:8088/auth   (OpenAPI http://localhost:8088/auth/openapi/v1.json)
#   Mail         http://localhost:8025/
#   admin        user@example.com / change-me-Dev-1   admin of "Development", member of "Beta"
#   member       member@example.com / Dev-Member-Passw0rd   role "user" in "Development"
#   unverified   new@example.com / Dev-Unverified-Passw0rd   cannot sign in until the address is confirmed
#   API key      authcore_<kid>_<secret>   notes:read,notes:write in "Development", expires 2027-03-06

curl -s https://mckcieply.github.io/Auth-Core/llms.txt | head -5
#   # Auth-Core
#   > Authentication server for consumer apps: ... Current version 0.7.0.
curl -s https://mckcieply.github.io/Auth-Core/developers/angular.md | head -1
#   # Connecting an Angular app to Auth-Core
curl -s https://mckcieply.github.io/Auth-Core/openapi/latest.json | python -c "import json,sys; print(json.load(sys.stdin)['info']['title'])"

curl -s -X POST http://localhost:8088/auth/login -H 'Content-Type: application/json' \
     -d '{"email":"new@example.com","password":"Dev-Unverified-Passw0rd"}'
#   -> 403 {"error":"email_not_verified","docs_url":"https://mckcieply.github.io/Auth-Core/developers/errors/#email_not_verified"}

docker run --rm -e ASPNETCORE_ENVIRONMENT=Production -e Auth__DevSeed__Enabled=true ghcr.io/mckcieply/auth-core:0.7.0
#   -> exits 1: "Configuration value 'Auth:DevSeed:Enabled' is for the Development environment only: remove it."
#      (the seed check runs first in Program.cs, before the key files, the database and the issuer are read)
```

The login answer above shows the shape only; the plan copies the real login request from `scripts/e2e-login.sh`.

## In scope

- A. A "Developers" part of the site built from repository Markdown; `llms.txt`, `llms-full.txt` and `.md` copies of
  every English page; the OpenAPI document committed per release and published at `/openapi/<version>.json` and
  `/openapi/latest.json`; build checks for all of it; a release step.
- B. The field `docs_url` on every JSON error body Auth-Core writes, an error catalog in code, the error page
  `docs/integration/errors.md`, and tests that tie the three together.
- C. `scripts/dev-stack.sh`; a seeded member; the seed opt-in `Auth:DevSeed:Enabled` and its refusals; the guide
  `docs/integration/dev-stack.md`; an end-to-end script.

## Out of scope

- Translating the developer pages or the AI files into the five other languages (Decision 3).
- Versioned docs on the site. The site shows the latest docs only, as today.
- A `docs_url` in the Python package's own error answers (`clients/python/src/auth_core_fastapi/_errors.py`) and in the
  notes sample backend. They keep their bodies; the package reads Auth-Core's bodies by `error` only and ignores the
  new field.
- A `docs_url` in `WWW-Authenticate` headers, in empty `401` bodies and in the provider callback's redirect fragment.
- OpenAPI files for releases before 0.7.0.
- Changing what the existing development seed creates (the first user, the unverified user, the company "Beta").
- Everything else D54 rejects for this sprint: an eval benchmark, a TypeScript client or Next.js sample, a development
  MCP server, the device flow.

## Contract

### A1. Developer pages on the site

A new module `site/src/lib/developer-pages.mjs` lists the repository documents the site publishes. Each entry has a
source path, a slug, a section of `llms.txt` and a one-line description:

| Source | Slug | Section |
| --- | --- | --- |
| `docs/integration/dev-stack.md` (new) | `developers/dev-stack` | Start here |
| `docs/integration/angular.md` | `developers/angular` | Start here |
| `docs/integration/python-fastapi.md` | `developers/python-fastapi` | Start here |
| `docs/integration/errors.md` (new) | `developers/errors` | Start here |
| `docs/operations/api-keys.md` | `developers/api-keys` | Optional |
| `docs/deployment/vps.md` | `developers/deploy-vps` | Optional |
| `docs/deployment/provider-keys.md` | `developers/provider-keys` | Optional |

`site/scripts/prebuild.mjs` gains a step after the versions file: it writes each source to
`site/src/content/docs/developers/<name>.md`. That folder is git-ignored (`site/.gitignore` gains
`src/content/docs/developers/`). The copy:

1. Takes the first `# ` heading as the page title and removes it from the body. A source without one fails the prebuild.
2. Writes front matter `title`, `description` (the entry's line) and `editUrl: false`.
3. Rewrites relative links. A link to another listed source becomes that page's site path (`/Auth-Core/developers/...`),
   keeping its `#fragment`. Any other relative link becomes `https://github.com/MckCieply/Auth-Core/blob/main/<path>`
   (`tree/main` for a folder). A link whose target does not exist in the repository fails the prebuild with the source
   file and line.
4. Leaves absolute links and the rest of the body unchanged.

The functions are pure and live in `site/src/lib/developer-pages.mjs`; `site/scripts/developer-pages.test.mjs` tests
them (the prebuild's `node --test scripts/*.test.mjs` runs it).

The pages are English only. `site/i18n/config.json`, set `pages`, adds `"developers/**"` to `exclude`, so the i18n
check asks for no translation, and Starlight serves its English fallback under each locale. The sidebar
(`site/src/lib/site-nav.mjs`) gains a group "Developers" after the existing items, with the seven pages in table order.
Its label is `nav.developers` in `site/src/copy/en.json`, translated into the five catalogs with `/translate`; the
owner approves the Polish label with the 0.7.0 summary.

### A2. `llms.txt`, `llms-full.txt` and the Markdown copies

A new postbuild script `site/scripts/llms.mjs` runs after `check-links.mjs` and writes into `site/dist/`. Its pure
functions live in `site/src/lib/llms.mjs` and are tested by `site/scripts/llms.test.mjs`.

**Markdown copy of each page.** For every English page of the content collection (the root pages except `404.mdx`,
plus `developers/*`), `dist/<slug>.md`; the start page is `dist/index.md`. Example addresses:
`https://mckcieply.github.io/Auth-Core/pricing.md`, `https://mckcieply.github.io/Auth-Core/developers/errors.md`.
Each copy is:

```markdown
# <title>

> <description>

<body>
```

- A `.md` source's body is used as it is.
- In an `.mdx` source, `import` lines are removed and each component is replaced by its Markdown renderer, registered
  in `site/src/lib/llms.mjs`: `CardGrid` (its children), `Card` (`## <title>` then its children), `Picks` (its children,
  a Markdown table), `LinkButton` (`[<label>](<href>)`), `CurrentVersion` (the current version as text),
  `VersionList` (one `## <version> - <date>` with the English summary per release, from `src/data/versions.json` and
  `src/data/version-summaries.en.json`) and `StartBento` (its texts from `src/copy/en.json`, as headings and
  paragraphs). A component with no renderer fails the build with the page and the component name.
- Links in the copies are absolute (`https://mckcieply.github.io/Auth-Core/...`), and a link to a site page points to
  that page's `.md` copy.

**`dist/llms.txt`**, in the llmstxt.org format:

```markdown
# Auth-Core

> <the paragraph of site/src/data/llms-summary.txt>. Current version <version>. Start a local stack with
> `scripts/dev-stack.sh up` in a clone of https://github.com/MckCieply/Auth-Core.

## Start here
- [<title of dev-stack.md>](https://mckcieply.github.io/Auth-Core/developers/dev-stack.md): <description>
- ... the other three "Start here" pages, in table order. A link's text is always the page title: for the guides, the
  first `# ` heading of the source (for example "Connecting an Angular app to Auth-Core")

## API
- [OpenAPI, latest](https://mckcieply.github.io/Auth-Core/openapi/latest.json): the HTTP API of the current release
- [OpenAPI <version>](https://mckcieply.github.io/Auth-Core/openapi/<version>.json): ... one line per published file,
  newest first

## About the project
- [<title>](https://mckcieply.github.io/Auth-Core/<slug>.md): <description>
- ... every English root page except 404, start page first, then in NAV_SLUGS order, then any other page by slug

## Optional
- ... the three "Optional" developer pages
```

The summary paragraph is a new English-only plain file, `site/src/data/llms-summary.txt` (one paragraph, at most 400
characters, no Markdown). Only `llms.mjs` reads it. It is not in `src/copy/en.json`, because the i18n kit cannot
exclude a catalog key (`tools/i18n/lib/config.mjs`, `CATALOG_KEYS` has no `exclude`), and a key there would have to be
translated into all five catalogs. A missing or empty file, or one over 400 characters, fails the build.

**`dist/llms-full.txt`**: every `.md` copy, in `llms.txt` order, each preceded by a line `Source: <address of the
copy>` and separated by a line `---`.

Every output is deterministic: the same commit gives the same bytes.

### A3. The OpenAPI document of each release

- **The snapshot.** `docs/api/openapi.json` (new, committed) is the document the server serves at
  `/auth/openapi/v1.json` in Production with the manifest `deploy/auth.yaml` (keys on), serialized with two-space
  indentation, `\n` line ends (`JsonWriterOptions.NewLine = "\n"`, so the bytes do not depend on the author's operating
system) and a final newline. `.gitattributes` gains `docs/api/*.json text eol=lf` and `site/openapi/*.json text
eol=lf`, so a checkout does not change them either. A new integration test class `OpenApiSnapshotTests` fetches the document from an
  `AuthAppFactory` host in that configuration and compares it with the file with `JsonNode.DeepEquals`. When the
  environment variable `AUTH_CORE_OPENAPI_WRITE=1` is set, the test writes the file instead and then fails with "the
  snapshot was rewritten: review and commit it", so it never passes silently in write mode.
- **The write script.** `scripts/openapi-snapshot.sh` builds and runs that one test class with the variable set.
- **The release copy.** At release, `docs/api/openapi.json` is copied to `site/openapi/<version>.json` (new folder,
  committed), in the same commit that writes the changelog heading `## <version>`. The release procedure and the
  release condition in `CLAUDE.md` gain this step (see Documents).
- **The release check.** A pure function in the test project, `OpenApiReleaseCheck.Evaluate(changelogText,
  readSiteFile, snapshot)`, takes the first `## ` heading of the changelog. When it is a server version 0.7.0 or later,
  `site/openapi/<version>.json` must exist and deep-equal the snapshot; a missing file fails with the copy command, a
  different file fails naming it. A heading `## Unreleased`, a server version before 0.7.0 or a `## python-v...`
  heading passes with nothing compared. `OpenApiReleaseCheckTests` tests the function with fixture changelogs (each of
  those five cases, plus an equal file); `OpenApiSnapshotTests` runs it once on the real `CHANGELOG.md` and
  `site/openapi/`, which is the release-day check.
- **The site.** `site/scripts/llms.mjs` copies each `site/openapi/<version>.json` to `dist/openapi/<version>.json` and
  the highest version, compared numerically by major, minor and patch (`0.10.0` is higher than `0.9.0`), to
  `dist/openapi/latest.json`, byte for byte. The prebuild fails when a server version 0.7.0 or
  later in `src/data/versions.json` has no file, or a file names a version that is not in it. Earlier versions have no
  file.
- `Info.Version` stays `v1` and the served path stays `/auth/openapi/v1.json`. The only change to the document is the
  `docs_url` property (B3).
- `.github/workflows/site.yml` adds `docs/integration/**`, `docs/operations/api-keys.md`, `docs/deployment/**` and
  `docs/api/**` to its `paths` filter, so a change to a published guide rebuilds the site.

### A4. The checks

`site/scripts/check-llms.mjs` (new, postbuild, after `llms.mjs`) reads only `dist/` and does not share code with the
generator. It fails the build when:

1. an English HTML page in `dist/` (outside the five locale folders, not `404.html`) has no `.md` copy;
2. a `.md` copy has no line in `llms.txt`;
3. a link in `llms.txt` does not resolve to a file in `dist/`;
4. `llms-full.txt` lacks the text of a `.md` copy, or holds a `Source:` line for an address `llms.txt` does not list;
5. `dist/openapi/latest.json` differs from the file of the highest version (compared numerically, as in A3).

`site/package.json` `postbuild` becomes `node scripts/check-links.mjs && node scripts/llms.mjs && node
scripts/check-llms.mjs`.

### B1. The field `docs_url`

Every JSON error body that Auth-Core's code writes gains one string field:

```json
{"error":"no_membership","docs_url":"https://mckcieply.github.io/Auth-Core/developers/errors/#no_membership"}
{"error":"too_many_attempts","retry_after_seconds":42,"docs_url":"https://mckcieply.github.io/Auth-Core/developers/errors/#too_many_attempts"}
{"error":"weak_password","rules":["min_length"],"docs_url":"https://mckcieply.github.io/Auth-Core/developers/errors/#weak_password"}
```

- The field comes last. No existing field changes name, type, value or presence; status codes and headers do not
  change.
- The value is `https://mckcieply.github.io/Auth-Core/developers/errors/#` + the code, fixed, not configurable and not
  versioned (Decision 6).
- The writers that gain it:
  - `ApiResults.Error` and `ApiResults.Refused` (`src/Auth.Server/Api/ApiResults.cs`);
  - `AccountResults` and its `NoStoreResult` bodies (`src/Auth.Server/Account/AccountResults.cs`);
  - `ErrorHandlingMiddleware` (`internal_error`, `invalid_request`, `temporarily_unavailable`;
    `src/Auth.Server/Api/ErrorHandling.cs`);
  - `TooManyAttemptsResult` and `TooManyRequestsResult`;
  - `LoginEndpoint.InvalidCredentialsResult`;
  - `JsonCharsetGuard` (`unsupported_media_type`);
  - `ApiKeyEndpoints.Error` (`src/Auth.Server/ApiKeys/ApiKeyEndpoints.cs`);
  - `SessionResponseHandler.WriteCompactAsync` (refresh answers);
  - the token endpoints' error answers written by OpenIddict (login, refresh, switch, signup completion, provider
    exchange, link and finish, unlink, password; `OpenIddictSetup.SetTokenEndpointUris`). A new handler on
    `OpenIddictServerEvents.ApplyTokenResponseContext` adds `docs_url` when `Response.Error` is set, the code is in
    the catalog and the request path is one of these nine. It tests the path with the existing helpers
    (`JsonLoginRequestHandler.IsLoginPath`, `RefreshRequestHandler.IsRefreshPath`, `SessionPaths.IsSwitchPath`,
    `SignupCompleteRequestHandler.IsCompletePath`, `ProviderRequestHandler.IsProviderTokenPath`,
    `SettingsRequestHandler.IsSettingsTokenPath`). Any other token endpoint, such as the OAuth token endpoint of spec
    0023, keeps its answer as OpenIddict writes it. OpenIddict's own `error_description` and `error_uri`, where present,
    stay as they are.
- No field on: empty `401` bodies, `WWW-Authenticate` headers, success bodies, and the provider callback's fragment
  `error=<code>&purpose=...` (`ProviderCallbackEndpoint.Refuse`). The fragment codes still get a section on the page.
- A code that is not in the catalog gets no field. The catalog test (B2) makes that unreachable in Auth-Core's own
  writers.

### B2. The error catalog

`src/Auth.Server/Api/ErrorCatalog.cs` (new) holds:

- `public const string DocsBase = "https://mckcieply.github.io/Auth-Core/developers/errors/";`
- `DocsUrl(string code)`: `DocsBase + "#" + code`.
- `Codes`: every code Auth-Core writes in a JSON body or in the provider callback fragment, with the HTTP statuses at
  which it is written (the fragment codes have none).
- `CliOnly`: the codes only the operator CLI prints, which no HTTP answer carries. Today that is `api_keys_disabled`
  (`ApiKeyErrors.ApiKeysDisabled`, printed by `create-key` in `src/Auth.Server/ApiKeys/ApiKeyCommands.cs`; with keys
  off the HTTP key endpoints are not mapped). They are not in `Codes` and have no section on the error page. The other
  six `ApiKeyErrors` codes are HTTP answers (the verification endpoint and `POST /auth/org/keys`) and are in `Codes`.

The writers in B1 call `ErrorCatalog.DocsUrl`. `TenancyErrors.StatusOf` keeps its job and its exception for an unknown
code.

### B3. OpenAPI

The schema records gain the property: `ErrorBody` becomes `ErrorBody(string Error, string DocsUrl)`, and
`WeakPasswordBody` (both in `src/Auth.Server/Api/EndpointMetadata.cs`) and `TooManyAttemptsBody`
(`src/Auth.Server/Api/AccountContracts.cs`) gain `DocsUrl`. These records only describe the answers in the document; the
bodies themselves are written by the writers of B1. The hand-built 429 schema of the JWKS and health paths
(`OpenApiSetup.WithTooManyRequests`, properties `error` and `retry_after_seconds`) gains `docs_url` too. Every error
schema in the document gets `docs_url` as a required string property; a case in `OpenApiTests` walks every `4xx` and
`5xx` response with a JSON body and fails on one without it. The info description's sentence about errors becomes "Errors are `{"error":"<code>","docs_url":
"<address of the code's section>"}`; some add fields named in the response." The descriptions `"Error: " + codes` stay.

### B4. The error page

`docs/integration/errors.md` (new) has an introduction (the body shape, what `docs_url` is, that codes are never
renamed), then one `### <code>` heading per catalog code, in alphabetical order, each followed by exactly these lines:

```markdown
### no_membership

Status: 403
Cause: The account is verified but belongs to no company, and the product does not allow a personal space.
Fix: Invite the user to a company (`admin invite`, or `POST /auth/org/invitations` as a company admin) or turn on
personal spaces in the manifest.
Since: 0.1.0
```

- `Status:` lists the statuses, comma-separated and ascending; a fragment code says `Status: none (provider callback
  fragment)`.
- `Since:` names the release that added the code, and a code whose meaning changed adds `Changed: <version>: <one
  line>`.
- The heading's anchor equals the code (Starlight keeps `_` in heading ids; To verify).
- `docs/integration/angular.md`, section "5. Handle the answers in the interceptor's table", gains one paragraph: show `error`; log or link
  `docs_url`; never parse it.

### C1. The command

`scripts/dev-stack.sh <command>`, Bash, runs in Git Bash on Windows and in Bash on Linux and macOS. Commands:

| Command | Effect |
| --- | --- |
| `up` (default) | Prepares, starts and seeds the stack, then prints what it made |
| `accounts` | Prints the URLs, accounts and key again, without starting anything |
| `down` | `docker compose ... down`; volumes stay |
| `reset` | `docker compose ... down -v` and deletes `.secrets/dev-api-key` |

It uses Compose project `auth-core-dev` and the existing files, in this order: `deploy/docker-compose.yml`,
`samples/notes-api/compose.yml`, `samples/notes-web/compose.yml`, `tests/Auth.FakeOidc/compose.yml`, with
`--env-file .env`. The project name is `COMPOSE_PROJECT_NAME` when that variable is set, else `auth-core-dev`; the
script refuses the name `auth-core`, which the plain development stack of `deploy/docker-compose.yml` uses, as
`scripts/e2e-notes.sh` does. Amendment 07.12 (orchestrator ruling, review in the morning): the name must be `auth-core-dev` or
`auth-core-dev-<suffix>` (`^auth-core-dev(-[a-z0-9][a-z0-9_-]*)?$`); any other name is refused before any Docker call, for every
command. It protects the containers and volumes of other projects on the same machine from `down` and `reset`. All stacks of a clone (`auth-core`, `auth-core-notes`, the e2e projects) bind the same
ports, 8080, 8088, 8443, 8025 and 8099. Before `up`, the script checks each port; a port held by anything but a
container of its own project stops it with "another stack or program holds port <n>: stop it first".

`up`, step by step:

1. `.env` missing: copy `.env.example` to `.env` and say so. `.env` present but without `AUTH_DEV_SEED_MEMBER_EMAIL`
   or `AUTH_DEV_SEED_MEMBER_PASSWORD`: stop and print the lines to add from `.env.example`.
2. `.secrets/` missing the dev key material: run `scripts/dev-keys.sh`.
3. `docker compose ... up -d --build`, then poll `http://localhost:8088/auth/health` (120 seconds) and
   `http://localhost:8088/api/health` (60 seconds) until each answers `200`, as `scripts/e2e-notes.sh` step 1 does.
   `auth` has no healthcheck (the chiseled image has no shell), so `docker compose up --wait` cannot tell when
   migration and the seed are done. The seed runs before Kestrel listens (`Program.cs`, `DevUserSeeder.SeedAsync` before
   the pipeline), so a `200` from `/auth/health` means the seeded accounts exist. A time limit that passes stops the
   script naming the address that did not answer and the command to read its log.
4. Read the Development company's id with `docker compose ... run --rm -T --no-deps auth admin list-orgs`.
5. API key: when `.secrets/dev-api-key` holds a key whose id `admin list-keys --org <id>` shows as active, reuse it.
   Otherwise run `docker compose ... run --rm -T --no-deps auth admin create-key --org <id> --label dev-stack
   --permissions notes:read,notes:write --days 90`, write
   the value of its `key` line to `.secrets/dev-api-key` (mode 600 where the file system has modes). The file holds the
   key only. The key's id is its `<kid>` part; its expiry and state come from `admin list-keys` (tab-separated: id,
   label, permissions, expiry, state; `src/Auth.Server/Admin/AdminCli.cs`). Every CLI call of the script (`list-orgs`,
   `list-keys`, `create-key`) uses the same form as step 4, `run --rm -T --no-deps`: `--rm` so no stopped container
   keeps the new key in its log (residual risk 79), `-T` so no terminal control characters enter the parsed lines.
6. Print the block shown in the Goal: URLs, the three accounts with their passwords and roles, the second company, the
   key with its permissions and expiry. Values come from `.env` (parsed line by line, never sourced, as
   `scripts/e2e-notes.sh` `env_get` does) and from step 5.

The script prints passwords and the key because they are development values the developer needs at once; it says so
in one line above the block ("Development values from .env; never use them elsewhere.").

### C2. The seed

Configuration keys, all under `Auth:DevSeed` (`DevUserSeeder`):

| Key | Status | Meaning |
| --- | --- | --- |
| `Enabled` | new | `true` turns the seed on. Absent or `false`: no seed. Any other value refuses the start |
| `Email`, `Password` | unchanged | The first user: admin of the Development company |
| `MemberEmail`, `MemberPassword` | new | A verified user with the plain role of the Development company |
| `UnverifiedEmail`, `UnverifiedPassword` | unchanged | An unverified user with a role without `*` or `members:manage` (rule below) |
| `OrgName` | unchanged | Name of the Development company (default `Development`) |
| `SecondOrgName` | unchanged | A second company; the first user is a plain member of it |

The member gets the plain role by the rule `EnsurePlainRoleAsync` already uses: the first default role in manifest
order without `*` and without `members:manage`, else an empty `member` role. With the notes manifest that is `user`
(`notes:read`, `notes:write`), narrower than `admin` (`*`). The unverified user keeps today's rule, which differs: the
first role of the company by ordinal name without `*` and `members:manage`. With the notes manifest and
`deploy/auth.yaml` both rules give `user`; with a manifest whose role order is not alphabetical they can give
different roles. This spec does not change the unverified user's rule. The seed stays idempotent and logs addresses
only.

**Guards** (new `src/Auth.Server/Seeding/DevSeedSettings.cs`, modeled on `TestingSettings`).
`DevSeedSettings.Load(configuration, environment)` is the first call in `Program.cs` after `WebApplication.CreateBuilder`,
before `KeyMaterialLoader.LoadAll`. G1 to G3 need only the configuration and the environment name, so a host with the
seed key outside Development stops with the seed's message even when it has no key files, no connection string and no
issuer. G4 runs in the same call; it reads the issuer from configuration as described below, not from the bound
options:

- **G1.** The seed runs only when the environment is Development **and** `Auth:DevSeed:Enabled` is `true`.
  `Email` set without `Enabled` seeds nothing and logs one warning naming `Auth:DevSeed:Enabled`.
- **G2.** Outside Development, any non-blank value under `Auth:DevSeed` stops the start with
  `InvalidOperationException("Configuration value 'Auth:DevSeed:<Key>' is for the Development environment only:
  remove it.")`, naming the first such key in the table's order and never its value. This includes `Enabled`,
  `Password` and `SecondOrgName`.
- **G3.** `Enabled` with a value other than `true` or `false` (case-insensitive) stops the start, naming the key.
- **G4.** With the seed enabled, the effective issuer's host must be local. The effective issuer is
  `Auth:Tokens:Issuer` when it is set and not blank, else the default of `TokenOptions.Issuer`
  (`http://localhost:8080/auth`), because that is the issuer the host then uses in Development. A value that is not an
  absolute URI is left to `AddAuthOpenIddict`, which already refuses it. The host is local when `Uri.Host` is
  `localhost` or ends in `.localhost` (case-insensitive), or when `IPAddress.TryParse(uri.DnsSafeHost)` succeeds and
  `IPAddress.IsLoopback` is true (`127.0.0.0/8`, and `::1`, whose `Uri.Host` is `[::1]` with brackets and whose
  `DnsSafeHost` is `::1`). Otherwise the start stops with "The development seed runs only with a local issuer:
  'Auth:DevSeed:Enabled' is true and 'Auth:Tokens:Issuer' is not local." This refuses a production host that was
  started with `ASPNETCORE_ENVIRONMENT=Development` by mistake and has its real issuer set. It does not refuse such a
  host whose issuer is unset (residual risk 86).
- **G5.** No seed key except `SecondOrgName` appears in any `appsettings*.json` of `src/Auth.Server`, and `Enabled`
  appears in no appsettings file at all. `Enabled` is set in one place: `deploy/docker-compose.yml`,
  `Auth__DevSeed__Enabled: "true"`, next to `ASPNETCORE_ENVIRONMENT: Development`. The Dockerfile sets neither.

`appsettings.Development.json` keeps `DevSeed:SecondOrgName: "Beta"`; it loads only in Development, so G2 never sees
it. The production compose, `deploy/.env.prod.example` and `scripts/prod-test.compose.yml` hold no `DevSeed` or
`DEV_SEED` name.

**Shipped files.** `.env.example` gains `AUTH_DEV_SEED_MEMBER_EMAIL=member@example.com` and
`AUTH_DEV_SEED_MEMBER_PASSWORD=Dev-Member-Passw0rd`. `deploy/docker-compose.yml` passes
`Auth__DevSeed__MemberEmail: ${AUTH_DEV_SEED_MEMBER_EMAIL:-}` and `Auth__DevSeed__MemberPassword:
${AUTH_DEV_SEED_MEMBER_PASSWORD:-}`, so the existing stacks start with an older `.env`.

### C3. Test infrastructure

`tests/Auth.IntegrationTests/Infrastructure/AuthAppFactory.cs` today sets `Auth:DevSeed:Email` and `Password` for
every host, Production included. It changes, decided when the host is built (after `WithEnvironment` and
`WithSetting`): a Development host gets `Enabled=true` with the two keys; any other host gets every `Auth:DevSeed` key
blank. `DevSeedTests.Production_host_never_seeds` becomes a refusal test (criterion 17). No other test may set a seed
key outside Development, except the refusal tests.

G4 stays strict for tests too: the factory never turns the seed off by itself because of the issuer. A test that
starts a Development host with a non-local issuer sets `Auth:DevSeed:Enabled=false` explicitly with `WithSetting`, and
takes its user from somewhere other than that host's seed. Today one test does this:
`BearerValidationTests.A_token_from_another_issuer_is_a_401` (`tests/Auth.IntegrationTests/BearerValidationTests.cs`)
starts a second host with `Auth:Tokens:Issuer = http://evil.example/auth` and signs in there as the seeded user. It
changes: the second host is built with `new AuthAppFactory(Postgres, Keys, database: Factory.DatabaseName)`, so it
shares the database the class's own Development host has already seeded (the constructor's `database` argument exists
for several hosts on one database), and with `.WithSetting("Auth:DevSeed:Enabled", "false")`. The sign-in and the
`401` assertion stay as they are. The other tests that set `Auth:Tokens:Issuer`
(`DevSeedTests.Production_host_refuses_to_start_on_default_token_identifiers` removes it in Production, and
`Development_host_starts_on_the_default_token_identifiers` removes it in Development, where the default is local)
need no change for G4.

### Documents

- `docs/integration/dev-stack.md` (new): the command, what it starts, the accounts, `reset`, what to do when a port is
  taken, and the rule "never reuse a development volume or `.env` for anything else".
- `docs/integration/errors.md` (new, B4).
- `README.md`: one line under the quick start pointing at `scripts/dev-stack.sh up` and the guide.
- `docs/operations/releases.md`, "Before the tag": a new step before the summaries: "Run
  `scripts/openapi-snapshot.sh`; if it rewrote `docs/api/openapi.json`, commit it. Copy it to
  `site/openapi/<version>.json`."
- `CLAUDE.md`, "Release condition": a tag also needs `site/openapi/<version>.json`, made in the same commit as the
  changelog heading `## <version>`; without it the site build fails on the next push to `main`, as with a missing
  summary.
- `scripts/check-docs.py`: `DOCUMENTS` gains `docs/integration/python-fastapi.md`, `docs/integration/dev-stack.md` and
  `docs/integration/errors.md`, so all seven published guides get rules 1 to 5. Rule 5: `AUTH_DEV_SEED_*` names are
  exempt from the "must be in the production files" rule, and a new check fails when one of them appears in
  `deploy/.env.prod.example` or `deploy/docker-compose.prod.yml`.
- `CHANGELOG.md` 0.7.0, with a section `### Upgrading` (as 0.2.0 to 0.4.0 have): "A host outside Development now
  refuses to start when any `Auth__DevSeed__*` value is set, `Auth__DevSeed__Enabled=false` included. The message
  names the key; remove it from the environment." `docs/deployment/vps.md`, "Upgrading to a new version", gets the
  same sentence for 0.7.0.
- The six version summaries; `docs/decisions-log.md` entries for this spec's decisions (numbered
  after the last entry at merge, shared with spec 0023); threat model (below).

## Acceptance criteria (Done when)

AI-readable docs

1. `npm run build` in `site/` writes `dist/llms.txt`, `dist/llms-full.txt`, one `.md` copy per English page (six root
   pages, which are every root page but 404, and seven developer pages: 13 copies) and `dist/openapi/0.7.0.json` plus `latest.json`; two builds of one commit
   give identical bytes. Guard: site build check (`check-llms.mjs`) and unit test (`llms.test.mjs`, determinism case).
2. Removing a page's line from `llms.txt` in a test fixture, or deleting an English page's `.md` copy,
   fails `check-llms.mjs` with the page's name. Guard: unit test of the checker on fixture `dist` folders
   (`check-llms.test.mjs`, one case per rule 1 to 5).
3. An `.mdx` page using a component with no renderer fails the build naming the page and the component. Guard: unit
   test (`llms.test.mjs`).
4. Each developer page copy rewrites a link to another listed source into a site path with its fragment, every other
   relative link into a `blob/main` or `tree/main` address, and fails on a link to a missing file. Guard: unit test
   (`developer-pages.test.mjs`) and the site build over the real sources.
5. `npm run i18n -- check` passes with no translation of `developers/**` and with `nav.developers` in all six catalogs;
   `llms-summary.txt` is in no i18n set;
   `sidebarItems()` returns the group "Developers" last, with the seven slugs in the order of the A1 table and the
   label `nav.developers` of each locale's catalog. Guard: site build check (prebuild i18n step) and unit test
   (`prebuild.test.mjs`: the existing `sidebarItems` tests change, since the function now returns a group; a new case
   checks the group's slugs, order and the six labels).
6. The served document with `deploy/auth.yaml` in Production deep-equals `docs/api/openapi.json`; changing an endpoint's
   metadata makes the test fail; write mode rewrites the file and fails. Guard: integration (`OpenApiSnapshotTests`).
7. `OpenApiReleaseCheck.Evaluate` fails for a fixture changelog whose first heading is `## 0.7.0` with a missing or a
   different `0.7.0.json`, passes with an equal file, and passes with nothing compared for `## Unreleased`, `## 0.6.0`
   and `## python-v0.3.0`. The prebuild fails for a server version ≥ 0.7.0 with no file and for a file with an unknown
   version. Guard: integration (`OpenApiReleaseCheckTests`, fixtures; `OpenApiSnapshotTests` runs it on the real
   files) and unit test (`prebuild.test.mjs`).

Error answers

8. For each writer in B1, a request that triggers it gets a body whose `docs_url` equals
   `ErrorCatalog.DocsUrl(error)`, whose other members are exactly 0.6.0's (names and values) and whose status and
   headers are unchanged. Guard: integration (`ErrorBodyTests`, one case per writer, the OpenIddict token endpoints
   included).
9. `ErrorCatalog.Codes` together with `ErrorCatalog.CliOnly` equals the union of: the codes of every `ErrorCodesMetadata` in the endpoint data source with keys on;
   the codes named in the OpenAPI document's error descriptions; the constant codes of `TenancyErrors`, `ApiKeyErrors`,
   `ProviderCallbackErrors`, `ErrorHandlingMiddleware`, `AccountResults`, `LoginEndpoint` and `TooManyAttemptsResult`;
   the OpenIddict codes our token endpoints can answer (listed in the test with the reason for each). A new code in
   any source without a catalog entry fails. No `CliOnly` code appears in an `ErrorCodesMetadata`, in the OpenAPI
   document or in `errors.md`. Guard: integration (`ErrorCatalogTests`).
10. `docs/integration/errors.md` has exactly one `### <code>` section per catalog code and no other code section; each
    has `Status:`, `Cause:`, `Fix:` and `Since:` lines; `Status:` names exactly the catalog's statuses. Guard:
    integration (`ErrorDocsTests`; it finds the file with a private `RepositoryFile` helper, as
    `ApiKeyShippedFilesTests` does).
11. The built site has an element with `id="<code>"` in `dist/developers/errors/index.html` for every catalog code.
    Guard: site build check (`check-llms.mjs` reads the code list from `errors.md` headings and checks the ids).
12. The Python package's tests and the notes sample's tests pass unchanged; `samples/notes-web` builds and its tests
    pass unchanged. Guard: `pytest` in `clients/python`, `npm test` in `samples/notes-web`, `scripts/e2e-notes.sh`.
13. Every existing test that pins an error body exactly is updated to the new body and none is deleted; the e2e scripts
    `scripts/e2e-*.sh` that compare bodies compare the new ones and pass. Guard: the full integration suite and each
    e2e script.
13a. The tests changed by C3 still prove what they proved: `BearerValidationTests.A_token_from_another_issuer_is_a_401`
    signs in on a Development host with issuer `http://evil.example/auth` and `Auth:DevSeed:Enabled=false`, sharing
    the class host's database, and the token gets `401`; `DevSeedTests.Production_host_never_seeds` is replaced by
    the criterion 17 refusal tests; no test is deleted otherwise. Guard: integration (`BearerValidationTests`,
    `DevSeedTests`, `DevSeedGuardTests`).

Dev stack and seed

14. On a clean clone with Docker, `scripts/dev-stack.sh up` ends with exit 0 and the printed block; the admin and the
    member sign in through `http://localhost:8088/auth`; the member's access token holds `notes:read` and `notes:write`
    and no `members:manage`, the admin's holds the admin role's permissions; the unverified user gets
    `403 email_not_verified`; the admin's `GET /auth/me` lists both companies; the printed key returns `200` from
    `GET http://localhost:8088/api/notes`. A second `up` reuses the key and prints the same block. `reset` then `up`
    makes a new key. Guard: e2e (`scripts/e2e-dev-stack.sh`; it runs `dev-stack.sh` with
    `COMPOSE_PROJECT_NAME=auth-core-dev-e2e`, refuses to start while any of the five ports is taken, and removes its
    project with `down -v` at the end).
15. `up` with a `.env` lacking the member lines stops before starting anything and prints the lines to add; with port
    8088 held by a listener the e2e script starts itself (outside any Compose project), it stops naming the port; with
    `COMPOSE_PROJECT_NAME=auth-core` or an unrelated name such as `other-project` it refuses before any Docker call. Guard: e2e (`scripts/e2e-dev-stack.sh`).
16. A Development host with `Enabled=true` seeds the admin, the member with the plain role, the unverified user and
    the second company, idempotently over two starts; a Development host with `Email` and `Password` but no `Enabled`
    seeds nothing and logs the warning. Guard: integration (`DevSeedGuardTests`, `DevCompanySeedTests` extended).

Refusals (owner's security requirement)

17. A Production host with `Auth:DevSeed:Enabled=true` does not start: the exception names
    `Auth:DevSeed:Enabled`, and no user, company or audit row is written. Same for a `Staging` host. A Production host
    with no key material, no connection string and no issuer, but with `Enabled=true`, stops with the same message, not
    a key-file or issuer message (the check runs first). Guard: integration
    (`DevSeedGuardTests.Production_host_refuses_the_seed_opt_in`, `..._Staging_...`,
    `..._before_key_material_is_read`; replaces `DevSeedTests.Production_host_never_seeds`).
18. A Production host with only `Auth:DevSeed:Password` (or only `MemberPassword`, or only `SecondOrgName`) set does not
    start; the message names the key and does not contain the value. Guard: integration (`DevSeedGuardTests`, one case
    per key, asserting the value is absent from the message and from the captured log).
19. `Enabled` set to `yes` refuses the start in Development. Guard: integration (`DevSeedGuardTests`).
20. A Development host with `Enabled=true` and issuer `https://auth.example.com/auth` or `http://10.0.0.5/auth` does
    not start; with `http://localhost:8088/auth`, `http://127.0.0.1:8080/auth`, `http://[::1]:8080/auth`,
    `http://auth.localhost/auth` and with no issuer set (the default) it starts. Guard: integration
    (`DevSeedGuardTests`, theory over the seven cases).
21. The shipped files: no `appsettings*.json` of `src/Auth.Server` holds a `DevSeed` key other than `SecondOrgName`;
    none holds `Enabled`; `src/Auth.Server/Dockerfile` contains neither `DevSeed` nor `ASPNETCORE_ENVIRONMENT`;
    `deploy/docker-compose.prod.yml`, `deploy/.env.prod.example` and `scripts/prod-test.compose.yml` contain neither
    `DevSeed` nor `DEV_SEED`; `deploy/docker-compose.yml` sets `Auth__DevSeed__Enabled: "true"` in the same service as
    `ASPNETCORE_ENVIRONMENT: Development`. Only `src/Auth.Server/appsettings*.json` is read, never the copies in `bin/`
    or `obj/`. Guard: integration (`DevSeedShippedFilesTests`). Separately, `check-docs.py` fails when an
    `AUTH_DEV_SEED_*` name appears in `deploy/.env.prod.example` or `deploy/docker-compose.prod.yml` (its own test
    fixture).
22. The built image, run with only `ASPNETCORE_ENVIRONMENT=Production` and `Auth__DevSeed__Enabled=true` (no key
    files, no database, no issuer), exits non-zero within 30 seconds and its output contains
    `'Auth:DevSeed:Enabled' is for the Development environment only`. Guard: e2e (`scripts/e2e-dev-stack.sh`, last
    step).

Release

23. `docs/operations/releases.md` has the OpenAPI step; `site/openapi/0.7.0.json` exists at the tag; the six summaries
    carry 0.7.0. Guard: `OpenApiSnapshotTests` and `OpenApiReleaseCheckTests` (criteria 6 and 7), and the prebuild's
    summary check (`checkSummaries` in `site/scripts/checks.mjs`, run by `site/scripts/prebuild.mjs`).

## Decisions

Owner decisions this spec carries out: **D54** (phase 1 scope: AI-readable docs with `llms.txt`, `llms-full.txt`, a
Markdown copy of each page and a versioned OpenAPI document at a stable address; error answers that link the fix; the
one-command dev stack with seeded accounts; the items D54 rejects stay out). D55 to D60 do not touch this spec.

1. **The developer guides are published from the repository Markdown, copied at prebuild.** One source of truth; the
   repository guides keep working on GitHub; nothing is written twice. Rejected: moving the guides into
   `site/src/content/docs` (the many relative links to samples, ADRs and specs would break on GitHub, and every guide
   would enter the translation set). Cost if wrong: the prebuild grows a link rewriter that must be kept correct;
   criterion 4 guards it.
2. **The AI files are written by a postbuild script from the content sources, not by Astro routes or a plugin.**
   Rejected: Astro endpoints for `[...slug].md` (they compete with Starlight's catch-all route); the
   `starlight-llms-txt` plugin (a new dependency, no `.md` copy per page at the page's address, MDX output we cannot
   control); converting `dist/*.html` back to Markdown (Expressive Code and Starlight markup make it fragile). Cost if
   wrong: each new MDX component needs a renderer, but the build says so (criterion 3).
3. **The AI files and the `.md` copies are English only (orchestrator ruling, review in the morning).** English is the
   source; the five translations say the same, and coding agents read English. The developer pages are excluded from
   translation and fall back to English under each locale. Rejected: `.md` copies and an `llms.txt` per locale (five
   times the files for no new content, and the guides would need five translations that the owner reviews). Cost if
   wrong: a reader of the Polish site who asks an agent gets English docs; adding locales later is additive.
4. **The OpenAPI document is committed per release, not generated in CI (orchestrator ruling, review in the
   morning).** The repository has no PR CI, the site workflow has no .NET, and the server refuses to start without key
   material, so build-time generation would need a second, fake start path. A committed snapshot is guarded by an
   integration test against the real server, and the release step copies it. Rejected: running the server in the site
   workflow (a database and keys in a docs build); `Microsoft.Extensions.ApiDescription.Server` at build time (runs
   `Program` and hits the same start checks). Cost if wrong: a release that skips the step publishes no file for its
   version; criterion 7 and the prebuild catch it before the tag.
5. **The published document is the one with keys on, Production, `deploy/auth.yaml`.** It shows every endpoint a
   product can turn on. Rejected: the keys-off document (hides the key endpoints); one file per configuration (an
   agent cannot know which to read). The document says which endpoints need keys on, as it does today.
6. **The field is `docs_url`, fixed to the public site, unversioned, not configurable (orchestrator ruling, review in
   the morning).** Codes are never renamed or removed, the site serves only the latest docs, and the server does not
   know its own release version (the image's `VERSION` is a label only). Rejected: `error_uri` (OpenIddict already
   writes it with its own documentation address, so reusing the name would change an existing field or give it two
   meanings); RFC 9457 `type` with `application/problem+json` (changes the content type and the body shape of every
   answer); a configurable base (an operator could point it anywhere, and nobody asked); a versioned address (needs
   versioned docs, out of scope). Cost if wrong: an older server links to the newest text of a code; the page's
   `Since:` and `Changed:` lines tell the reader.
7. **One catalog in code, enforced by tests from four directions.** The codes are scattered over seven classes and
   OpenIddict; only a test that collects them all can say that none lacks a page. Rejected: a hand-kept list in the
   docs only (drifts with the next code); generating the page from code (the cause and fix need prose).
8. **The token endpoints get `docs_url` through an OpenIddict response handler.** Their bodies are written by
   OpenIddict, so `ApiResults` never sees them. Rejected: leaving token errors without the field (login errors are the
   ones an integrating developer meets first).
9. **The command is `scripts/dev-stack.sh up` with its own Compose project.** It reuses the four compose files the e2e
   scripts already use, so the stack is the one the tests prove. Rejected: a new all-in-one compose file (a second copy
   of the service definitions); a `make` target (no Make on the owner's Windows setup); `dotnet run` with a local
   Postgres (does not start the notes sample).
10. **The API key is made with the existing CLI, not by the seeder.** The key's secret is shown once by design (spec
    0020); a seeder would have to store or log it. The script keeps it in git-ignored `.secrets/dev-api-key`.
    Rejected: a fixed, published development key (anyone who reads the repository could use it against a careless
    deployment that has the seed's database).
11. **The seed needs an explicit opt-in on top of Development, and any seed key outside Development refuses the start
    (owner's security requirement).** Development alone is one environment variable away from production; the opt-in
    is a second, separate mistake. A silent no-op outside Development (today's behaviour) hides a dev setting left in a
    production file. Rejected: keeping the silent no-op (an operator would not learn that a seed password sits in a
    production configuration); refusing only `Enabled` (a password left in production config is the leak itself).
    This changes `DevUserSeeder`'s contract: outside Development a seed key was ignored and now stops the start.
12. **The issuer must be local while the seed is on.** It catches a case the first two guards miss: a production
    host started as Development with the opt-in and its real issuer set. It reads the effective issuer, the default
    included, so an unset issuer counts as `localhost` (residual risk 86). Rejected: checking the bind address (the container binds to all
    interfaces behind the proxy in every setup); checking the database host (a dev database can be remote). Cost if
    wrong: a developer who runs the dev stack under a custom local name has to use a `.localhost` name.
13. **`Enabled` lives in the dev compose file only, never in an appsettings file.** `appsettings.Development.json` ships
    inside the production image; if the opt-in were there, the only thing between a production host and the seed would
    be the environment name. Rejected: `appsettings.Development.json` (shipped in the image).
14. **The member gets the plain role by the existing rule, and the member's password is a new `.env` value.** Same
    rule as the second company, so every manifest gets a sensible member. Rejected: a new key naming the role (another
    setting to get wrong; the plan can add it).

### Settled in this spec

- The OpenAPI path on the server stays `/auth/openapi/v1.json` and `Info.Version` stays `v1`.
- Scalar stays Development only.
- The provider callback fragment codes are in the catalog and on the page but carry no `docs_url`.
- `docs_url` is added only for catalog codes; a code from a library outside the catalog is passed through unchanged.
- The dev stack shares ports with the other stacks; it refuses when one is taken instead of picking other ports.

## Threat-model additions

Rows for `docs/security/threat-model.md`: the first five go to a new section "Development seed and dev stack" after
"Operator CLI" (which already names the development seeder); the last three go to the section "Auth-Core":

| | Threat | Mitigation | Residual |
| --- | --- | --- | --- |
| E | The seed opt-in left on in a production configuration | Outside Development any `Auth:DevSeed` value stops the start, naming the key (G2; `DevSeedGuardTests`); the image sets no environment and no seed key (G5; `DevSeedShippedFilesTests`); the e2e script proves the image refuses | |
| E | A production host started as Development with the opt-in | The issuer must be local while the seed is on (G4; `DevSeedGuardTests`) | A production host run as Development whose issuer is unset (the default is `localhost`), a `.localhost` name or a loopback address passes G4 (residual risk 86) |
| I | Seed passwords in a production image or configuration | No seed password in any appsettings file, the Dockerfile, the production compose or its `.env` example (`DevSeedShippedFilesTests`, `check-docs.py`); a password key outside Development refuses the start and the message omits the value | |
| S | A development database reused in production | The seeded accounts have the public `.env.example` passwords. The guide says never to reuse a dev volume | Seeded accounts in such a database stay; Auth-Core cannot tell (residual risk 87) |
| I | The printed accounts and key | Development values only; the script says so; the key lives in git-ignored `.secrets/` | Terminal scrollback and CI logs keep them (residual risk 88) |
| I | `docs_url` tells an attacker more | The value depends only on the code already in the body; same for every caller | |
| I | The public OpenAPI file shows the whole API | The same document is already served in every environment at `/auth/openapi/v1.json` (`OpenApiSetup.DocumentPath`) | |
| T | A published guide's link sends readers elsewhere | Links are rewritten only to the site or to this repository's `blob/main`; a missing target fails the build (criterion 4) | |

New residual risks (the list's introduction gains "86 to 88 are spec 0022's"; the numbers move after spec 0023's if
that one merges first):

86. **A production host with a local or unset issuer passes the seed's issuer check.** If an operator runs a
    production host as Development, sets `Auth:DevSeed:Enabled=true` and seed addresses and passwords, and leaves the
    issuer unset (Development's default is `http://localhost:8080/auth`) or sets it on `localhost`, a `.localhost`
    name or a loopback address, the seed runs. With the issuer unset that is two mistakes (the environment name and the
    opt-in) plus seed accounts the operator adds on purpose. Such a host issues tokens with a local issuer, which a
    product backend configured with the real issuer refuses (spec 0022, Decision 12).
87. **A development database reused elsewhere** keeps the seeded accounts with the passwords of `.env.example`, which
    are public. Never reuse a development volume (spec 0022, `docs/integration/dev-stack.md`).
88. **The dev stack prints passwords and a key.** They are development values, but a terminal's scrollback or a CI log
    keeps them. Do not run `scripts/dev-stack.sh` against a `.env` that holds real secrets (spec 0022, C1).

## To verify during implementation

- **OpenIddict token errors.** Whether OpenIddict 7.7.1 writes `error_description` and `error_uri` in token-endpoint
  bodies today, and which codes our token endpoints can answer (`invalid_request`, `invalid_grant`,
  `unsupported_grant_type`, `invalid_client` and the codes our handlers pass to `context.Reject`). Pin both in
  `ErrorBodyTests` before adding the handler, so criterion 8 compares with the real 0.6.0 body.
- **Handler order.** The `docs_url` handler must run after `LoginResponseShaper` and before the response is
  serialized; and `SessionResponseHandler.WriteCompactAsync` writes its own body, so it needs the field directly.
- **`ProviderCallbackErrors`** (`src/Auth.Server/Providers/ProviderCallbackEndpoint.cs`): the full list of fragment
  codes, including those built by `CodeOf`.
- **Body pins.** Count the exact-body pins in `tests/` (about 3 string pins and about 16 member-set pins in about 7
  files) and the exact comparisons in `scripts/e2e-*.sh` (about 18); the plan lists each file it changes.
- **OpenAPI.** That the Scalar route is not in the document; that `OpenApiHardeningTests` and `OpenApiTests` pin
  schemas that gain `docs_url`; whether the document differs between `deploy/auth.yaml` and the notes manifest (it
  should not beyond permissions in descriptions; if it does, the snapshot names its manifest, as decided).
- **Starlight.** Heading ids for `[a-z_]+` headings keep the underscore; Starlight serves English fallbacks for
  `developers/**` under each locale and `check-links.mjs` and `starlight-links-validator` accept them; the validator
  accepts the rewritten links and their fragments.
- **GitHub Pages.** The content type served for `.md` and `.txt` files, and that `dist/openapi/*.json` is served with
  `application/json`.
- **i18n kit.** That the `exclude` glob `developers/**` of the `pages` set matches the generated folder.
- **Git Bash.** `.env` parsing with CRLF line ends; `docker compose run -T` output; the text format of `admin list-orgs`
  and `admin list-keys` that the script parses (the plan pins it with a test in `AdminCliTests` if none does).
- **`check-docs.py` rule 5** and its current exception list, so the `AUTH_DEV_SEED_*` exemption stays narrow; and that
  `python-fastapi.md` passes rules 1 to 4 once it is in `DOCUMENTS` (fix the guide, not the rule).
- **`docker compose up --wait`** with the one-shot `notes-db-init` (`restart: "no"`, awaited by
  `service_completed_successfully`): `up` does not use `--wait` (C1 step 3); if the plan wants it, check whether the
  installed Compose version reports the exited one-shot as a failure.
- **`DevSeedSettings.Load` first.** That nothing before it in `Program.cs` reads configuration in a way that can throw
  (`ConfigureKestrel` only sets a flag).
- **Numbering.** Residual risks and decisions-log entries against spec 0023 at merge.
