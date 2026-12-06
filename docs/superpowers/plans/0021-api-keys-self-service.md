# API keys self-service: implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:subagent-driven-development (one implementer per task, in the order of the table
> below). Every task is test-first: write the tests of the task, run them and see them fail for the reason given, then write the code. Steps
> use checkbox (`- [ ]`) syntax for tracking.

- **Plan:** 0021
- **Date:** 2026-12-06
- **Author:** Alex
- **Spec:** [0021 API keys self-service](../specs/0021-api-keys-self-service.md). The spec wins over this plan: where they differ, stop and
  report.
- **Based on:** `f4dbfeb` (main, 0.5.0 plus the OpenAPI bearer fix under Unreleased)
- **Acceptance map:** [0021-acceptance-map.md](0021-acceptance-map.md)
- **Branch:** `feat/0021-api-keys-self-service`, one PR to `main`
- **Spec/code mismatches found while planning (owner questions, both accepted by the owner; the spec was aligned in the same PR):**
  - **Q1.** Criterion 1 said "every test of 0.5.0 stays green unchanged". Five 0.5.0 tests must change because the spec changes what they
    pin: `ApiKeyOpenApiTests` (44 operations become 47, 31 operations with `415` become 33), `ApiKeyFeatureOffTests` (the on description
    gains three operations, five schemas and one sentence, which the off comparison must remove), `ApiKeyTableTests` (two columns, one
    foreign key, one index), `ApiKeyCliTests` and `ApiKeyTestBase` (a row now needs `CreatedVia`). [Each is changed, not deleted, and the
    change is named in Task 2, 3 or 7. Criterion 1's own pin, the keys-off answers and document, is unchanged.] Criterion 1 now names
    the five and says none is deleted.
  - **Q2.** Criterion 4 named `OpenApiHardeningTests` for "the on case's counts". The on case's counts live in `ApiKeyOpenApiTests`
    (`OpenApiHardeningTests` builds the default keys-off factory). [The counts are pinned in `ApiKeyOpenApiTests`.] Criterion 4 now
    names `ApiKeyOpenApiTests`.

## Goal

A company admin holding the new built-in permission `keys:manage` lists, creates and revokes the company's API keys at
`/auth/org/keys`, inside the 5-minute confirmation window of spec 0012, never granting more than they hold; the notes sample gets a
"API keys" screen; the whole ships as 0.6.0 together with the OpenAPI bearer fix already under Unreleased.

## Architecture

The switch is the manifest's `api_keys.enabled`, read once at start (spec 0020). `PermissionCatalog` gains a `keysOn` flag: on, it holds
`keys:manage` as a fifth built-in; off, it drops the name even when a stored manifest lists it, so roles, `*`, `GET /auth/me` and tokens
follow without further code. Three handlers (`OrgKeyEndpoints`) map under `/auth/org` only while keys are on; `OrgKeyService` does the
work: the list in one read, the creation and the revocation under the company lock of `CompanyGuard`, with the session and the window
read again there (Decision 16). The CLI and the API share one permission rule (`ApiKeyPermissions`) and one lifetime rule
(`ApiKeyLifetime`). The table gains `CreatedBy` (nullable, `ON DELETE SET NULL`) and `CreatedVia` (`cli` or `api`). The sample gets a
`KeysPage` beside `TeamPage`, reusing `ConfirmDialog` with a new reauth target `confirm_keys`.

## Tech Stack

.NET 10 minimal APIs, EF Core with Npgsql, OpenIddict; xUnit v3 with Testcontainers and a `FakeTimeProvider` that stands still; Angular
(signals, standalone components) with vitest and `HttpTestingController`; Playwright; bash for the end-to-end script.

## Global Constraints

- Implementers never commit. The orchestrator commits each task as `git -c user.name=Alex -c user.email=<the owner's commit address> commit`, real
  dates, no trailers.
- A test that exists today is changed, never deleted. Every change of an existing test is named in its task.
- Teeth: each new test names the code change that turns it red ("Teeth"). The implementer makes that change, sees the test fail, and
  restores the code.
- Line endings: C#, TypeScript and Markdown files are CRLF; keep each file's existing endings. `samples/notes-api/auth.yaml`,
  `deploy/auth.yaml` and `scripts/e2e-api-keys.sh` are LF (`.gitattributes`). In Git Bash use `python.exe`; never `sed -i`.
- The repository is public: no whole key in any file. Keys are made at run time by the tests.
- JSON is snake_case and writes nulls (the service's global options). Errors are `{"error":"<code>"}`.
- Stop and report, do not improvise, when: the spec and this plan disagree; a test outside the task's list goes red and the cause is not
  in the task's diff; a step needs a file the task does not list; an existing helper's signature differs from the one this plan uses.
- Commands (PowerShell):
  - setup: `$env:Path += ';C:\Program Files\dotnet'; $env:DOCKER_HOST='npipe://./pipe/dockerDesktopLinuxEngine'`
  - build: `dotnet build Auth-Core.slnx -warnaserror -v q -nologo -maxcpucount:2`
  - one class: `dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*OrgKeyListTests" -maxThreads 2`
  - whole suite: `dotnet test tests/Auth.IntegrationTests --no-build -- -maxThreads 2` (run in the background; it takes about 25 minutes)
  - sample: `cd samples/notes-web; npm test` and `npx ng lint`
- Unicode scan of every changed text file before the task is handed back:
  `python -c "import sys,unicodedata as u; bad=[(f,i,hex(ord(c))) for f in sys.argv[1:] for i,c in enumerate(open(f,encoding='utf-8').read()) if (u.category(c)=='Cc' and c not in '\t\r\n') or 0xFDD0<=ord(c)<=0xFDEF or (ord(c)&0xFFFE)==0xFFFE or ord(c)>0xFFFF]; print(bad or 'clean')" <files>`
- The test manifest of the integration tests declares `reports:read`, `reports:approve` and `templates:manage`; `admin` is `*`, `user` is
  `reports:read` and `reports:approve`. Where the spec says `notes:read` and `notes:write`, the tests use `reports:read` and
  `reports:approve`.

## Checked on this code before the plan was written

- `PermissionCatalog.BuiltIn` (four names) is pinned by `OrgDeletePermissionTests:12`, `ManifestActivationTests:182` and
  `ManifestParserTests:70`: it stays as it is; the five-name list is a new member.
- `Manifest`'s constructor builds the catalog at `Manifest.cs:90` after `ApiKeys` is set; `ManifestParser.Validate` builds its own at
  `ManifestParser.cs:186`, before it parses `api_keys` (lines 274-279), so the parse moves up.
- `CompanyGuard.EnterAsync(actor, companyId, permission, ct)` locks the company and reads the member again; the caller opens the
  transaction. It returns `not_found` when the company is gone.
- `SettingsCallers.ReadAsync` answers `401 session_required` or `403 no_membership`; `SettingsRead` carries only the `IResult`, so it
  gains the code. `DeviceSessions.ReadAsync(db, tokenId, userId, now, ct, company)` reads the session again by its token id.
- The `415` of `JsonCharsetGuard` is declared on every POST, PUT, PATCH and DELETE under `/auth/` but refresh and logout
  (`OpenApiSetup.cs:214`): the POST and the DELETE of this spec add two.
- `AuditLog.Build` adds `via: cli` only for the operator: a member's row keeps the `via` the entry gives.
- The refresh cookie `auth_rt` is sent to every `/auth/` path, so the browser sends it to `/auth/org/keys`.
- The access token lives 10 minutes (`TokenOptions.AccessTokenLifetime`): a test that moves the clock past the 5-minute window keeps a
  valid token. The sign-in itself opens the window.
- `new AuthAppFactory(Postgres, Keys, Factory.DatabaseName)` starts a second host on the same database (used to turn keys on and off in
  one test).

## Review Focus

1. A label or permission name with characters outside the Basic Multilingual Plane or an unpaired surrogate: `400 invalid_request` or
   `invalid_label`, never a `500` (Task 4, `OrgKeyCreateTests.An_unpaired_surrogate_is_invalid_request`).
2. A JSON body whose `days` is `30` with a duplicate member `"days": 31` (the last wins in `JsonElement`): the stored lifetime equals what
   the answer's `expires_at` says (Task 4, `OrgKeyCreateTests.A_duplicate_member_takes_the_last_value`).
3. Two revocations of one key at once: one row of `api_key.revoked`, both `204` (Task 5,
   `OrgKeyRevokeTests.Two_revocations_at_once_write_one_row`).
4. A key manager who is also the only admin of two companies: a key made in company A is never listed or revocable from company B
   (Task 5, `OrgKeyRevokeTests.A_key_of_another_company_is_not_found`; Task 3, `OrgKeyListTests.Keys_of_another_company_are_never_listed`).
5. The sample: a reload or a navigation away while the new key is shown drops the key, and it is in no storage (Task 8, the
   `keys.spec.ts` case 'with the window open, "Create" sends the label, the permissions and the days, and shows the key once', whose
   `everywhereButThePage()` reads the storages, the cookies, the URL and the history state; Task 9, the reload in `15-keys.spec.ts`).

## File Structure

| File | Responsibility | Task |
| --- | --- | --- |
| `src/Auth.Server/Tenancy/PermissionCatalog.cs` | `KeysManage`, `BuiltInWithKeys`, `IsBuiltIn`, the `keysOn` switch | 1 |
| `src/Auth.Server/Tenancy/Manifest.cs`, `ManifestParser.cs`, `MembershipReader.cs` | the catalog follows `api_keys.enabled`; the reserved name | 1 |
| `src/Auth.Server/Api/OpenApiSetup.cs` | the document description names `keys:manage` while keys are on | 3 |
| `src/Auth.Infrastructure/Persistence/ApiKey.cs`, `AuthDbContext.cs` | `CreatedBy`, `CreatedVia` | 2 |
| `src/Auth.Infrastructure/Persistence/Migrations/<stamp>_AddApiKeyCreator.cs` | the migration | 2 |
| `src/Auth.Server/ApiKeys/ApiKeyPermissions.cs`, `ApiKeyLifetime.cs` | the rules the CLI and the API share | 2 |
| `src/Auth.Server/ApiKeys/ApiKeyCommands.cs` | uses the shared rules, writes `CreatedVia = cli` | 2 |
| `src/Auth.Server/ApiKeys/ApiKeyErrors.cs`, `src/Auth.Server/Tenancy/Outcome.cs` | `key_limit_reached`; the statuses of the key codes | 3, 4 |
| `src/Auth.Server/ApiKeys/OrgKeyContracts.cs` | the five records of the description | 3 |
| `src/Auth.Server/ApiKeys/OrgKeyService.cs` | list, create, revoke | 3, 4, 5 |
| `src/Auth.Server/ApiKeys/OrgKeyEndpoints.cs` | the three handlers and their mapping | 3, 4, 5 |
| `src/Auth.Server/Requests/OrgKeyBody.cs` | the body reader of the creation | 4 |
| `src/Auth.Server/Account/SettingsCallers.cs` | `SettingsRead.Code` | 4 |
| `src/Auth.Server/Program.cs`, `src/Auth.Server/DependencyInjection` registration | maps and registers | 3 |
| `tests/Auth.IntegrationTests/Infrastructure/OrgKeyTestBase.cs`, `HeldLock.cs` | the helpers | 3, 6 |
| `tests/Auth.IntegrationTests/OrgKey*Tests.cs`, `KeysPermissionTests.cs` | the guards | 1-7 |
| `samples/notes-web/src/app/pages/keys.ts`, `keys.spec.ts`, and five changed files | the sample screen | 8 |
| `samples/notes-web/e2e/15-keys.spec.ts`, `scripts/e2e-api-keys.sh` | end to end | 9 |
| documents | Task 10's list | 10 |

## Tasks

| # | Task | Criteria | Depends on |
| --- | --- | --- | --- |
| 1 | The permission and the switch | 2 | - |
| 2 | Storage, migration and the shared rules | 3, 4 (migration) | 1 |
| 3 | The list, the endpoints' frame and the description | 4 (description), 5 | 2 |
| 4 | Creating | 3, 7, 8, 9, 11 | 3 |
| 5 | Revoking | 13 | 3 |
| 6 | Races, the bound and the creator | 10, 12, 15 | 4, 5 |
| 7 | The surface: off, access, contract, audit and logs | 1, 4, 6, 14, 16 | 6 |
| 8 | The sample screen | 17 | 7 |
| 9 | Playwright and the end-to-end script | 18 | 8 |
| 10 | Documents | 19 (documents) | 7 |
| 11 | Final verification on a clean stack | 18, 19 | 9, 10 |
| 12 | Release 0.6.0 (owner-gated) | release condition | 11 |

---

### Task 1: The permission and the switch

Criterion 2. `keys:manage` is a fifth built-in while keys are on, and does not exist while they are off.

**Files:**
- Modify: `src/Auth.Server/Tenancy/PermissionCatalog.cs`
- Modify: `src/Auth.Server/Tenancy/Manifest.cs:90`
- Modify: `src/Auth.Server/Tenancy/ManifestParser.cs:185-186, 252`
- Modify: `src/Auth.Server/Tenancy/MembershipReader.cs:104`
- Modify: `src/Auth.Server/ApiKeys/ApiKeyCommands.cs:179` (one name)
- Create: `tests/Auth.IntegrationTests/KeysPermissionTests.cs`
- Modify: `tests/Auth.IntegrationTests/ManifestApiKeysTests.cs` (three tests added)

**Interfaces:**
- Produces: `PermissionCatalog.KeysManage` (`"keys:manage"`), `PermissionCatalog.BuiltInWithKeys` (the five names, sorted),
  `PermissionCatalog.IsBuiltIn(string)` (true for any of the five, whether keys are on or off), the constructor
  `PermissionCatalog(IEnumerable<string> declared, bool keysOn = false)`. `PermissionCatalog.BuiltIn` (four names) stays as it is.

- [ ] **Step 1: Write the failing tests**

`tests/Auth.IntegrationTests/KeysPermissionTests.cs`:

```csharp
using System.Net;
using System.Text.Json;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Tenancy;

namespace Auth.IntegrationTests;

/// <summary>Spec 0021 → The permission (criterion 2): <c>keys:manage</c> exists while keys are on, and only then.</summary>
public sealed class KeysPermissionTests(PostgresFixture postgres, KeyMaterialFixture keys) : ApiKeyTestBase(postgres, keys)
{
    private static string[] Strings(JsonElement array) => [.. array.EnumerateArray().Select(e => e.GetString()!)];

    private static async Task<string[]> CatalogAsync(HttpClient client, string token) =>
        Strings((await TenancyApi.ReadOkAsync(await TenancyApi.Get(client, "/auth/org/roles", token))).GetProperty("catalog"));

    private static async Task<string[]> MePermissionsAsync(HttpClient client, string token) =>
        Strings((await TenancyApi.ReadOkAsync(await TenancyApi.Get(client, "/auth/me", token))).GetProperty("permissions"));

    [Fact]
    public async Task With_keys_on_the_catalog_lists_it_and_a_star_role_grants_it()
    {
        var (company, _, token) = await CompanyWithAdminAsync();
        _ = company;

        Assert.Contains(PermissionCatalog.KeysManage, await CatalogAsync(Client, token));
        Assert.Contains(PermissionCatalog.KeysManage, await MePermissionsAsync(Client, token));
        var session = await SessionApi.LoginAsync(Client, "boss@acme.test", UserPassword);
        Assert.Contains(PermissionCatalog.KeysManage, AccessTokens.Array(session.AccessToken, "permissions"));
    }

    [Fact]
    public async Task A_role_manager_without_it_cannot_give_it()
    {
        var company = await CreateCompanyAsync();
        var managerRole = await AddRoleAsync(company, "Role manager", PermissionCatalog.RolesManage);
        var manager = await AddMemberAsync(company, "roles@acme.test", "user");
        await SetMemberRoleAsync(manager, managerRole);
        var session = await SessionApi.LoginAsync(Client, "roles@acme.test", UserPassword);

        using var response = await TenancyApi.Send(
            Client, HttpMethod.Post, "/auth/org/roles", session.AccessToken, new { name = "Keys", permissions = new[] { PermissionCatalog.KeysManage } });

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, TenancyErrors.PermissionNotHeld);
    }

    [Fact]
    public async Task A_personal_space_never_holds_it()
    {
        await CreatePrivateAccountAsync("solo@private.test");
        var session = await SessionApi.LoginAsync(Client, "solo@private.test", UserPassword);

        Assert.DoesNotContain(PermissionCatalog.KeysManage, await MePermissionsAsync(Client, session.AccessToken));
        Assert.DoesNotContain(PermissionCatalog.KeysManage, AccessTokens.Array(session.AccessToken, "permissions"));
    }

    [Fact]
    public async Task With_keys_off_a_stored_role_grants_nothing_and_saving_it_is_refused_then_on_again_it_grants()
    {
        var company = await CreateCompanyAsync();
        var keysRole = await AddRoleAsync(company, "Keys", PermissionCatalog.KeysManage, "reports:read");
        var member = await AddMemberAsync(company, "keys@acme.test", "user");
        await SetMemberRoleAsync(member, keysRole);
        await AddMemberAsync(company, "boss@acme.test", "admin");

        await using (var off = new AuthAppFactory(Postgres, Keys, Factory.DatabaseName).WithClock(Clock))
        {
            using var client = SessionApi.CreateClient(off);
            var keeper = await SessionApi.LoginAsync(client, "keys@acme.test", UserPassword);
            Assert.Equal(["reports:read"], await MePermissionsAsync(client, keeper.AccessToken));
            Assert.Equal(["reports:read"], AccessTokens.Array(keeper.AccessToken, "permissions"));

            var admin = await SessionApi.LoginAsync(client, "boss@acme.test", UserPassword);
            Assert.DoesNotContain(PermissionCatalog.KeysManage, await CatalogAsync(client, admin.AccessToken));
            Assert.DoesNotContain(PermissionCatalog.KeysManage, await MePermissionsAsync(client, admin.AccessToken));
            var roles = await TenancyApi.ReadOkAsync(await TenancyApi.Get(client, "/auth/org/roles", admin.AccessToken));
            var shown = roles.GetProperty("roles").EnumerateArray().Single(r => r.GetProperty("name").GetString() == "Keys");
            Assert.Equal(["reports:read"], Strings(shown.GetProperty("permissions")));

            using var saved = await TenancyApi.Send(
                client, HttpMethod.Put, "/auth/org/roles/" + keysRole.ToString("D"), admin.AccessToken,
                new { name = "Keys", permissions = new[] { PermissionCatalog.KeysManage } });
            await TenancyApi.AssertErrorAsync(saved, HttpStatusCode.BadRequest, TenancyErrors.UnknownPermission);
        }

        var again = await SessionApi.LoginAsync(Client, "keys@acme.test", UserPassword);   // this class's host: keys on
        Assert.Equal([PermissionCatalog.KeysManage, "reports:read"], await MePermissionsAsync(Client, again.AccessToken));
    }
}
```

Add to `tests/Auth.IntegrationTests/ManifestApiKeysTests.cs`, after `Enabled_true_turns_it_on_with_ninety_days`:

```csharp
    [Fact]
    public void Keys_manage_under_permissions_is_refused_with_keys_off()   // spec 0021, criterion 2
    {
        var yaml = Roles.Replace("permissions: [reports:read]", "permissions: [reports:read, keys:manage]", StringComparison.Ordinal);

        Assert.Contains("keys:manage", Refused(yaml), StringComparison.Ordinal);
        Assert.Contains("keys:manage", Refused(yaml + "\napi_keys:\n  enabled: false\n"), StringComparison.Ordinal);
    }

    [Fact]
    public void Keys_manage_under_permissions_is_accepted_with_keys_on()   // spec 0021, criterion 2
    {
        var yaml = Roles.Replace("permissions: [reports:read]", "permissions: [reports:read, keys:manage]", StringComparison.Ordinal);

        var manifest = Parsed(yaml + "\napi_keys:\n  enabled: true\n");

        Assert.Equal(1, manifest.Catalog.Permissions.Count(p => p == PermissionCatalog.KeysManage));
    }

    [Fact]
    public void The_catalog_holds_keys_manage_only_with_keys_on()   // spec 0021, criterion 2
    {
        Assert.DoesNotContain(PermissionCatalog.KeysManage, Parsed(Roles).Catalog.Permissions);
        Assert.Contains(PermissionCatalog.KeysManage, Parsed(Roles + "\napi_keys:\n  enabled: true\n").Catalog.Permissions);
        Assert.Contains("keys:manage", Refused(Roles + "\nprivate:\n  permissions: [keys:manage]\n"), StringComparison.Ordinal);
    }
```

If `Refused(Roles + "\nprivate:...")` needs more keys than `permissions` to reach the private check (read `ManifestPrivateTests` for the
smallest valid private block), use that block with `keys:manage` added; do not drop the assertion.

- [ ] **Step 2: Run them and see them fail**

Run: build, then `--filter-class "*KeysPermissionTests"` and `--filter-class "*ManifestApiKeysTests"`.
Expected: compile error, `PermissionCatalog.KeysManage` does not exist.

- [ ] **Step 3: Write the code**

`src/Auth.Server/Tenancy/PermissionCatalog.cs`: add the members and change the constructor (the rest of the class stays):

```csharp
    /// <summary>Spec 0021: who manages the company's API keys. A built-in only while API keys are on; otherwise it does not exist.</summary>
    public const string KeysManage = "keys:manage";

    /// <summary>The built-ins while API keys are on (spec 0021), sorted ordinally. <see cref="BuiltIn"/> is the list while they are off.</summary>
    public static readonly IReadOnlyList<string> BuiltInWithKeys = [KeysManage, MembersManage, OrgDelete, OrgManage, RolesManage];

    /// <summary>
    /// Whether <paramref name="permission"/> is one of the five names that guard Auth-Core's own company API, keys on or off: no key and no
    /// personal space may hold one (spec 0020, spec 0021).
    /// </summary>
    public static bool IsBuiltIn(string permission) => BuiltInWithKeys.Contains(permission, StringComparer.Ordinal);

    /// <param name="keysOn">The manifest's <c>api_keys.enabled</c>: on, <c>keys:manage</c> is a built-in; off, the name is dropped even
    /// when <paramref name="declared"/> lists it, so a stored role holding it grants nothing and does not show it (spec 0021).</param>
    public PermissionCatalog(IEnumerable<string> declared, bool keysOn = false)
    {
        ArgumentNullException.ThrowIfNull(declared);

        var builtIn = keysOn ? BuiltInWithKeys : BuiltIn;
        _members = new HashSet<string>(declared.Where(p => keysOn || p != KeysManage).Concat(builtIn), StringComparer.Ordinal);
        Permissions = [.. _members.Order(StringComparer.Ordinal)];
        Listed = [All, .. Permissions];
    }
```

`src/Auth.Server/Tenancy/Manifest.cs:90`:

```csharp
        Catalog = new PermissionCatalog(permissions, ApiKeys.Enabled);
```

`src/Auth.Server/Tenancy/ManifestParser.cs`, lines 185-186 become (the `api_keys` block itself is still parsed at lines 274-279, after its
own checks; here only its switch is read):

```csharp
        permissions = [.. permissions.Distinct(StringComparer.Ordinal)];

        // Spec 0021: keys:manage is a built-in of API keys; listed while they are off, it would be a permission nobody can use.
        var keysOn = document.ApiKeys is { Enabled: "true" };
        if (!keysOn && permissions.Contains(PermissionCatalog.KeysManage, StringComparer.Ordinal))
        {
            return Fail("permission 'keys:manage' is reserved for API keys: list it only with api_keys.enabled: true");
        }

        var catalog = new PermissionCatalog(permissions, keysOn);
```

`ManifestParser.cs:252`, `MembershipReader.cs:104` and `ApiKeyCommands.cs:179`: replace
`PermissionCatalog.BuiltIn.Contains(<x>, StringComparer.Ordinal)` by `PermissionCatalog.IsBuiltIn(<x>)`, keeping each line's own variable
(`p`, `p`, `item`). The `p == PermissionCatalog.All` part of each line stays.

Then search for every other `new PermissionCatalog(`: `grep -rn "new PermissionCatalog(" src tests`. Expected: `Manifest.cs`,
`ManifestParser.cs` and `OrgDeletePermissionTests.cs`; the test keeps the default `keysOn: false`. Any other hit in `src`: stop and report.

- [ ] **Step 4: Run them and see them pass**

Run: build; the two classes; then `--filter-class "*ManifestParserTests"`, `"*ManifestPrivateTests"`, `"*OrgDeletePermissionTests"`,
`"*ManifestActivationTests"`, `"*ApiKeyCliRefusalTests"`, `"*RoleApiTests"`.
Expected: all green.

Teeth: `KeysPermissionTests.With_keys_on_the_catalog_lists_it_and_a_star_role_grants_it` goes red when `Manifest.cs:90` passes `false`;
`With_keys_off_a_stored_role_grants_nothing...` goes red when the constructor's `Where` is removed;
`The_catalog_holds_keys_manage_only_with_keys_on` goes red when `ManifestParser.cs:252` uses `PermissionCatalog.BuiltIn.Contains` again;
`Keys_manage_under_permissions_is_refused_with_keys_off` goes red when the new `if` is removed. `A_personal_space_never_holds_it` is a
regression guard with no teeth of its own: the parser already refuses a manifest that gives a personal space `keys:manage`.

- [ ] **Step 5: Hand back** (the orchestrator commits `feat(keys): keys:manage, a built-in while API keys are on`)

---

### Task 2: Storage, migration and the shared rules

Criterion 3 (the CLI half) and criterion 4 (the migration). The table learns who made a key and how; the CLI and the API share one
permission rule and one lifetime rule.

**Files:**
- Modify: `src/Auth.Infrastructure/Persistence/ApiKey.cs`
- Modify: `src/Auth.Infrastructure/Persistence/AuthDbContext.cs:174-184`
- Create: `src/Auth.Infrastructure/Persistence/Migrations/<stamp>_AddApiKeyCreator.cs` (generated, then edited) and its designer file;
  the model snapshot changes with it
- Create: `src/Auth.Server/ApiKeys/ApiKeyPermissions.cs`
- Create: `src/Auth.Server/ApiKeys/ApiKeyLifetime.cs`
- Modify: `src/Auth.Server/ApiKeys/ApiKeyCommands.cs`
- Modify: `tests/Auth.IntegrationTests/ApiKeyTableTests.cs` (the pins, `ApiKeyRows.Make`, two tests added)
- Modify: `tests/Auth.IntegrationTests/ApiKeyCliTests.cs:157,162` (`CreatedVia` in two initializers, one assertion added)
- Modify: `tests/Auth.IntegrationTests/Infrastructure/ApiKeyTestBase.cs:82` (`CreatedVia` in the initializer)
- Modify: `tests/Auth.IntegrationTests/ApiKeyCliRefusalTests.cs` (one `InlineData`)

**Interfaces:**
- Consumes: `PermissionCatalog.IsBuiltIn` (Task 1).
- Produces: `ApiKey.ViaCli` (`"cli"`), `ApiKey.ViaApi` (`"api"`), `ApiKey.CreatedBy` (`Guid?`), `ApiKey.CreatedVia` (`required string`);
  `ApiKeyPermissions.Accepts(IReadOnlyList<string> items, PermissionCatalog catalog)`;
  `ApiKeyLifetime.TryParse(string text, int max, out int days)`.

- [ ] **Step 1: Write the failing tests**

`ApiKeyTableTests.cs`: change the three pins (the test methods stay, only the expected values change):

- the columns list gains `"CreatedBy:uuid:-:YES"` after `"CreatedAt:timestamptz:-:NO"` and `"CreatedVia:varchar:8:NO"` after it;
- the foreign keys become `["c:\"Companies\"", "n:\"AspNetUsers\""]` (the letter is `confdeltype`: `c` cascade, `n` set null; keep the
  query as it is);
- the indexes become `["IX_ApiKeys_CompanyId", "IX_ApiKeys_CreatedBy", "IX_ApiKeys_ExpiresAt", "PK_ApiKeys"]`.

`ApiKeyRows.Make` gains `CreatedVia = ApiKey.ViaCli,` in its initializer. Add two tests to `ApiKeyTableTests`:

```csharp
    [Fact]
    public async Task CreatedVia_has_no_default_and_refuses_another_value()   // spec 0021, criterion 4
    {
        var defaults = await StringsAsync($"""
            SELECT coalesce(column_default, '-') AS "Value" FROM information_schema.columns
            WHERE table_name = 'ApiKeys' AND column_name = 'CreatedVia'
            """);
        Assert.Equal(["-"], defaults);

        var company = await CreateCompanyAsync();
        var row = ApiKeyRows.Make(company);
        var refused = await Assert.ThrowsAnyAsync<Exception>(() => InDbAsync(async db =>
        {
            db.ApiKeys.Add(new ApiKey
            {
                Id = row.Id, CompanyId = row.CompanyId, Label = row.Label, Permissions = row.Permissions, SecretHash = row.SecretHash,
                CreatedAt = row.CreatedAt, ExpiresAt = row.ExpiresAt, CreatedVia = "web",
            });
            return await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }));
        Assert.Contains("CK_ApiKeys_CreatedVia", refused.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_migration_gives_rows_of_0_5_0_cli_and_no_creator()   // spec 0021, criterion 4
    {
        var script = InDbAsync(db => Task.FromResult(db.GetService<IMigrator>().GenerateScript(
            fromMigration: "20261204022302_AddApiKeys", toMigration: "AddApiKeyCreator")));
        var sql = await script;

        // The column is added with the default 'cli', so that rows of 0.5.0 get it, and the default is dropped in the same migration.
        Assert.Contains("DEFAULT 'cli'", sql, StringComparison.Ordinal);
        Assert.Contains("DROP DEFAULT", sql, StringComparison.Ordinal);
        Assert.True(
            sql.IndexOf("DEFAULT 'cli'", StringComparison.Ordinal) < sql.IndexOf("DROP DEFAULT", StringComparison.Ordinal),
            sql);
        Assert.Contains("\"CreatedBy\" uuid", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("\"CreatedBy\" uuid NOT NULL", sql, StringComparison.Ordinal);
    }
```

Add the usings `Microsoft.EntityFrameworkCore.Infrastructure` and `Microsoft.EntityFrameworkCore.Migrations` to `ApiKeyTableTests.cs` if
they are missing. `GenerateScript(fromMigration, toMigration)` takes migration ids or names; if the name `"AddApiKeyCreator"` is refused,
use the generated id.

`ApiKeyTestBase.cs:82` and `ApiKeyCliTests.cs:157,162`: add `CreatedVia = ApiKey.ViaCli,` to each `new ApiKey { ... }`. In
`ApiKeyCliTests`, in the test that creates a key with the command and reads it back (the one that asserts the stored hash), add:

```csharp
        var stored = await InDbAsync(db => db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == created.Id, TestContext.Current.CancellationToken));
        Assert.Equal(ApiKey.ViaCli, stored.CreatedVia);   // spec 0021
        Assert.Null(stored.CreatedBy);
```

(`created` is that test's own variable for the command's result; use its name.)

`ApiKeyCliRefusalTests.cs`: in the theory of refused permissions add `[InlineData("keys:manage")]` (criterion 3).

- [ ] **Step 2: Run them and see them fail**

Run: build. Expected: compile errors, `CreatedVia` does not exist.

- [ ] **Step 3: Write the code**

`src/Auth.Infrastructure/Persistence/ApiKey.cs`, add:

```csharp
    /// <summary>A key made by the operator's <c>create-key</c> (spec 0020).</summary>
    public const string ViaCli = "cli";

    /// <summary>A key made by a company's key manager through <c>POST /auth/org/keys</c> (spec 0021).</summary>
    public const string ViaApi = "api";

    /// <summary>The member who made the key through the API (spec 0021); <see langword="null"/> for the operator, and after the account's
    /// deletion. Display only: a key's rights never depend on its maker (Decision 15).</summary>
    public Guid? CreatedBy { get; init; }

    /// <summary><see cref="ViaCli"/> or <see cref="ViaApi"/>.</summary>
    public required string CreatedVia { get; init; }
```

`AuthDbContext.cs`, inside the `ApiKey` configuration (after `HasIndex(k => k.CompanyId)`):

```csharp
            key.Property(k => k.CreatedVia).HasMaxLength(8);
            key.ToTable(t => t.HasCheckConstraint("CK_ApiKeys_CreatedVia", "\"CreatedVia\" IN ('cli', 'api')"));
            key.HasOne<ApplicationUser>().WithMany().HasForeignKey(k => k.CreatedBy).OnDelete(DeleteBehavior.SetNull);
            key.HasIndex(k => k.CreatedBy);
```

If `ApiKey` is mapped with `builder.Entity<ApiKey>().ToTable(...)` elsewhere, put the check constraint in that call instead (one
`ToTable` per entity).

Generate the migration (PowerShell, repository root):

```powershell
dotnet tool run dotnet-ef migrations add AddApiKeyCreator --project src/Auth.Infrastructure --startup-project src/Auth.Server --output-dir Persistence/Migrations
```

Edit the generated `Up` so that the column gets its default for the old rows and loses it at once, and the check comes last:

```csharp
            migrationBuilder.AddColumn<Guid>(
                name: "CreatedBy",
                table: "ApiKeys",
                type: "uuid",
                nullable: true);

            // Rows of 0.5.0 were all made by the operator: they get 'cli'. The default goes again at once, so that every new row names its own.
            migrationBuilder.AddColumn<string>(
                name: "CreatedVia",
                table: "ApiKeys",
                type: "character varying(8)",
                maxLength: 8,
                nullable: false,
                defaultValue: "cli");
            migrationBuilder.Sql("ALTER TABLE \"ApiKeys\" ALTER COLUMN \"CreatedVia\" DROP DEFAULT;");

            migrationBuilder.CreateIndex(
                name: "IX_ApiKeys_CreatedBy",
                table: "ApiKeys",
                column: "CreatedBy");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ApiKeys_CreatedVia",
                table: "ApiKeys",
                sql: "\"CreatedVia\" IN ('cli', 'api')");

            migrationBuilder.AddForeignKey(
                name: "FK_ApiKeys_AspNetUsers_CreatedBy",
                table: "ApiKeys",
                column: "CreatedBy",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
```

`Down` drops, in this order, the foreign key, the check constraint, the index and the two columns (what the tool generated, minus nothing).
Keep the generated statements in the order above; the tool may name the default `""`: replace it by `"cli"`.

`src/Auth.Server/ApiKeys/ApiKeyPermissions.cs`:

```csharp
using Auth.Server.Tenancy;

namespace Auth.Server.ApiKeys;

/// <summary>
/// What a key may hold, for the operator's command and for <c>POST /auth/org/keys</c> alike (spec 0020, spec 0021): at least one name; no
/// empty name and no duplicate; each a permission the product declares, compared exactly. <c>*</c> and the five built-ins are refused: they
/// guard Auth-Core's own company API, which never accepts a key.
/// </summary>
internal static class ApiKeyPermissions
{
    public static bool Accepts(IReadOnlyList<string> items, PermissionCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(catalog);

        if (items.Count == 0)
        {
            return false;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (item.Length == 0 || !seen.Add(item) || item == PermissionCatalog.All || PermissionCatalog.IsBuiltIn(item) || !catalog.Accepts(item))
            {
                return false;
            }
        }

        return true;
    }
}
```

`src/Auth.Server/ApiKeys/ApiKeyLifetime.cs`:

```csharp
using System.Globalization;

namespace Auth.Server.ApiKeys;

/// <summary>
/// A key's lifetime in days, as typed (spec 0020) or as the digits of a JSON number (spec 0021): digits only, no sign, from 1 to the
/// manifest's <c>max_lifetime_days</c>. A number too large for any integer is refused, not an error.
/// </summary>
internal static class ApiKeyLifetime
{
    public static bool TryParse(string text, int max, out int days)
    {
        ArgumentNullException.ThrowIfNull(text);

        days = 0;
        if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value < 1 || value > max)
        {
            return false;
        }

        days = (int)value;
        return true;
    }
}
```

`ApiKeyCommands.cs`:

- line 56 becomes
  `if (!ApiKeyLifetime.TryParse(days, manifest.ApiKeys.MaxLifetimeDays, out var lifetime))`;
- the `new ApiKey { ... }` gains `CreatedVia = ApiKey.ViaCli,`;
- `ParsePermissions` becomes (its summary stays):

```csharp
    private static string[]? ParsePermissions(string text, PermissionCatalog catalog)
    {
        if (text.Length == 0)
        {
            return null;
        }

        var items = text.Split(',');
        return ApiKeyPermissions.Accepts(items, catalog) ? items : null;
    }
```

- the `using System.Globalization;` goes if nothing else in the file uses it.

`int.TryParse` with `NumberStyles.None` refused a number above `int.MaxValue` the same way; `long` keeps that and refuses
`99999999999999999999` too. The CLI's answers do not change.

- [ ] **Step 4: Run them and see them pass**

Run: build; `--filter-class "*ApiKeyTableTests"`, `"*ApiKeyCliTests"`, `"*ApiKeyCliRefusalTests"`, `"*ApiKeyExpiryTests"`,
`"*ApiKeyVerifyTests"`.
Expected: all green.

Teeth: `CreatedVia_has_no_default...` goes red without the `DROP DEFAULT` line; `The_migration_gives_rows_of_0_5_0_cli...` goes red with
`defaultValue: ""`; the `keys:manage` row of `ApiKeyCliRefusalTests` goes red when `ApiKeyPermissions` uses `PermissionCatalog.BuiltIn`
instead of `IsBuiltIn`.

- [ ] **Step 5: Hand back** (the orchestrator commits `feat(keys): who made a key, and how`)

---

### Task 3: The list, the endpoints' frame and the description

Criterion 5, and the description half of criterion 4. `GET /auth/org/keys` answers; the class that will hold all three handlers exists and
is mapped only while keys are on; the document's description names `keys:manage` while keys are on.

**Files:**
- Create: `src/Auth.Server/ApiKeys/OrgKeyContracts.cs`
- Create: `src/Auth.Server/ApiKeys/OrgKeyService.cs`
- Create: `src/Auth.Server/ApiKeys/OrgKeyEndpoints.cs`
- Modify: `src/Auth.Server/Tenancy/TenancyServices.cs:32` (one registration)
- Modify: `src/Auth.Server/Program.cs:157-158` (one line in the `if`)
- Modify: `src/Auth.Server/Api/OpenApiSetup.cs:59-68` (the description)
- Create: `tests/Auth.IntegrationTests/Infrastructure/OrgKeyTestBase.cs`
- Create: `tests/Auth.IntegrationTests/OrgKeyListTests.cs`
- Modify: `tests/Auth.IntegrationTests/ApiKeyOpenApiTests.cs:17` (44 becomes 45)
- Modify: `tests/Auth.IntegrationTests/ApiKeyFeatureOffTests.cs:72-99` (`The_description_is_the_on_description_without_verify`)

**Interfaces:**
- Consumes: `ApiKey.CreatedBy`, `ApiKey.CreatedVia`, `ApiKey.ViaApi` (Task 2); `PermissionCatalog.KeysManage` (Task 1).
- Produces:
  - records `OrgKeyMaker(Guid UserId, string Email)`, `OrgKeyItem(...)`, `OrgKeyList(IReadOnlyList<OrgKeyItem> Keys, int MaxLifetimeDays,
    int ActiveLimit)`, `OrgKeyRequest(string Label, IReadOnlyList<string> Permissions, int Days)`, `OrgKeyCreated(...)` (OpenAPI
    shapes; `OrgKeyRequest` is never read, the body reader of Task 4 reads the body);
  - `internal sealed class OrgKeyService` with `ActiveLimit = 100`, `NonActiveShown = 100`, `ListAsync(Guid companyId, CancellationToken)`;
  - `internal static class OrgKeyEndpoints` with `KeysPath = "/auth/org/keys"`, `MapOrgKeyApi(this IEndpointRouteBuilder)`,
    `ListAsync(HttpContext, MembershipReader, OrgKeyService)`;
  - test base `OrgKeyTestBase` (below) for Tasks 4 to 7.

- [ ] **Step 1: Write the test base and the failing tests**

`tests/Auth.IntegrationTests/Infrastructure/OrgKeyTestBase.cs`:

```csharp
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Auth.Infrastructure.Persistence;
using Auth.Server.ApiKeys;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>
/// Spec 0021: a company, its key manager signed in (a sign-in opens the 5-minute window of spec 0012), and the calls of
/// <c>/auth/org/keys</c> with the access token and the refresh cookie, as the browser sends them.
/// </summary>
public abstract class OrgKeyTestBase(PostgresFixture postgres, KeyMaterialFixture keys, int? maxLifetimeDays = null, string? verifierSecret = null)
    : ApiKeyTestBase(postgres, keys, maxLifetimeDays, verifierSecret)
{
    protected const string KeysPath = "/auth/org/keys";
    protected const string AdminEmail = "boss@acme.test";

    /// <summary>A company with a <c>*</c> admin, signed in now.</summary>
    protected async Task<(Guid Company, Guid AdminId, SessionApi.Session Session)> AdminAsync(string name = "Acme", string email = AdminEmail)
    {
        var company = await CreateCompanyAsync(name);
        var admin = await AddMemberAsync(company, email, "admin");
        return (company, admin, await SessionApi.LoginAsync(Client, email, UserPassword));
    }

    /// <summary>A member of <paramref name="company"/> whose own role holds exactly <paramref name="permissions"/>, signed in now.</summary>
    protected async Task<(Guid UserId, Guid RoleId, SessionApi.Session Session)> MemberAsync(Guid company, string email, params string[] permissions)
    {
        var role = await AddRoleAsync(company, "Role " + email, permissions);
        var user = await AddMemberAsync(company, email, "user");
        await SetMemberRoleAsync(user, role);
        return (user, role, await SessionApi.LoginAsync(Client, email, UserPassword));
    }

    protected Task<HttpResponseMessage> KeysAsync(HttpMethod method, string path, SessionApi.Session session, object? body = null) =>
        Client.SendAsync(
            SettingsApi.Request(method, path, session.AccessToken, session.RefreshToken, content: body is null ? null : JsonContent.Create(body)),
            TestContext.Current.CancellationToken);

    /// <summary>A body sent as it is, with the content type given.</summary>
    protected Task<HttpResponseMessage> KeysRawAsync(
        HttpMethod method, string path, SessionApi.Session session, string body, string contentType = "application/json")
    {
        var content = new StringContent(body, Encoding.UTF8);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        return Client.SendAsync(
            SettingsApi.Request(method, path, session.AccessToken, session.RefreshToken, content: content), TestContext.Current.CancellationToken);
    }

    protected static object Body(string label = "build server", string[]? permissions = null, int days = 30) =>
        new { label, permissions = permissions ?? ["reports:read"], days };

    /// <summary>Creates a key through the API and returns the <c>201</c> body.</summary>
    protected async Task<JsonElement> CreatedAsync(SessionApi.Session session, object? body = null)
    {
        using var response = await KeysAsync(HttpMethod.Post, KeysPath, session, body ?? Body());
        return await TenancyApi.ReadCreatedAsync(response);
    }

    protected async Task<JsonElement> ListAsync(SessionApi.Session session)
    {
        using var response = await KeysAsync(HttpMethod.Get, KeysPath, session);
        return await TenancyApi.ReadOkAsync(response);
    }

    /// <summary>The rows of the key and audit tables, as one string, to show that a refusal wrote nothing.</summary>
    protected Task<string> WrittenAsync() =>
        InDbAsync(async db => (await db.ApiKeys.CountAsync(TestContext.Current.CancellationToken)) + " keys, "
            + (await db.AuditEvents.CountAsync(TestContext.Current.CancellationToken)) + " audit rows");

    protected Task<ApiKey> RowAsync(string id) =>
        InDbAsync(db => db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == id, TestContext.Current.CancellationToken));

    /// <summary>
    /// <paramref name="count"/> keys written straight to the table, each one second older than the one before, starting
    /// <paramref name="newestAgo"/> before now: <c>active</c>, <c>expired</c> or <c>revoked</c>. Returns their ids, newest first.
    /// </summary>
    protected async Task<List<string>> InsertKeysAsync(
        Guid company, int count, string state, string via = ApiKey.ViaCli, Guid? createdBy = null, TimeSpan? newestAgo = null,
        string[]? permissions = null)
    {
        var now = Clock.GetUtcNow();
        var newest = now - (newestAgo ?? TimeSpan.FromHours(1));
        newest = new DateTimeOffset(newest.Ticks - (newest.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero);
        var ids = new List<string>();
        await InDbAsync(async db =>
        {
            for (var i = 0; i < count; i++)
            {
                var issued = ApiKeyFormat.NewKey();
                var createdAt = newest.AddSeconds(-i);
                db.ApiKeys.Add(new ApiKey
                {
                    Id = issued.Id,
                    CompanyId = company,
                    Label = state + " " + i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Permissions = permissions ?? ["reports:read"],
                    SecretHash = ApiKeyFormat.Hash(issued.Key),
                    CreatedAt = createdAt,
                    ExpiresAt = state == ApiKeyCommands.Expired ? now.AddMinutes(-1) : now.AddDays(30),
                    RevokedAt = state == ApiKeyCommands.Revoked ? now.AddMinutes(-1) : null,
                    CreatedVia = via,
                    CreatedBy = createdBy,
                });
                ids.Add(issued.Id);
            }

            return await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        });
        return ids;
    }

    /// <summary>What must never appear in an answer or a log: the key, its secret part, and its hash in hex and base64.</summary>
    protected static string[] SecretsOf(string key)
    {
        var hash = ApiKeyFormat.Hash(key);
        return [key, key[(ApiKeyFormat.Prefix.Length + ApiKeyFormat.IdLength + 1)..], Convert.ToHexString(hash), Convert.ToHexStringLower(hash), Convert.ToBase64String(hash)];
    }

    protected static string[] Strings(JsonElement array) => [.. array.EnumerateArray().Select(e => e.GetString()!)];
}
```

If `SettingsApi.Request` has another parameter order or is not public, stop and report. If `ApiKeyFormat.Hash` returns something other
than `byte[]`, adapt `SecretsOf` to the same three spellings of it. The secret part starts after `authcore_`, the 16-character id and one
separator: check that `ApiKeyFormat.TryParse` agrees (the 0020 tests use `key[26..]`).

`tests/Auth.IntegrationTests/OrgKeyListTests.cs`:

```csharp
using System.Net;
using System.Text.Json;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0021 → Listing (criterion 5).</summary>
public sealed class OrgKeyListTests(PostgresFixture postgres, KeyMaterialFixture keys) : OrgKeyTestBase(postgres, keys)
{
    private static readonly string[] ItemMembers =
        ["created_at", "created_by", "created_via", "expires_at", "id", "label", "permissions", "revoked_at", "state"];

    private static JsonElement Item(JsonElement list, string id) =>
        list.GetProperty("keys").EnumerateArray().Single(k => k.GetProperty("id").GetString() == id);

    [Fact]
    public async Task The_list_has_its_shape_newest_first()
    {
        var (company, adminId, session) = await AdminAsync();
        var cli = await CreateKeyAsync(company);   // the operator's, now
        var made = (await InsertKeysAsync(company, 1, ApiKeyCommands.Active, ApiKey.ViaApi, adminId))[0];   // an hour ago
        var revoked = (await InsertKeysAsync(company, 1, ApiKeyCommands.Revoked, newestAgo: TimeSpan.FromHours(2)))[0];
        var expired = (await InsertKeysAsync(company, 1, ApiKeyCommands.Expired, newestAgo: TimeSpan.FromHours(3)))[0];

        var list = await ListAsync(session);

        Assert.Equal(["active_limit", "keys", "max_lifetime_days"], list.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal(100, list.GetProperty("active_limit").GetInt32());
        Assert.Equal(90, list.GetProperty("max_lifetime_days").GetInt32());
        Assert.Equal([cli.Id, made, revoked, expired], list.GetProperty("keys").EnumerateArray().Select(k => k.GetProperty("id").GetString()!));
        foreach (var item in list.GetProperty("keys").EnumerateArray())
        {
            Assert.Equal(ItemMembers, item.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        }

        var row = await RowAsync(made);
        var mine = Item(list, made);
        Assert.Equal("active 0", mine.GetProperty("label").GetString());
        Assert.Equal(["reports:read"], Strings(mine.GetProperty("permissions")));
        Assert.Equal(ApiKeyCommands.Active, mine.GetProperty("state").GetString());
        Assert.Equal(ApiKeyFormat.Timestamp(row.CreatedAt), mine.GetProperty("created_at").GetString());
        Assert.Equal(ApiKeyFormat.Timestamp(row.ExpiresAt), mine.GetProperty("expires_at").GetString());
        Assert.Equal(JsonValueKind.Null, mine.GetProperty("revoked_at").ValueKind);
        Assert.Equal("api", mine.GetProperty("created_via").GetString());
        Assert.Equal(adminId, mine.GetProperty("created_by").GetProperty("user_id").GetGuid());
        Assert.Equal(AdminEmail, mine.GetProperty("created_by").GetProperty("email").GetString());

        Assert.Equal("cli", Item(list, cli.Id).GetProperty("created_via").GetString());
        Assert.Equal(JsonValueKind.Null, Item(list, cli.Id).GetProperty("created_by").ValueKind);
        Assert.Equal(ApiKeyCommands.Revoked, Item(list, revoked).GetProperty("state").GetString());
        Assert.Equal(ApiKeyFormat.Timestamp((await RowAsync(revoked)).RevokedAt!.Value), Item(list, revoked).GetProperty("revoked_at").GetString());
        Assert.Equal(ApiKeyCommands.Expired, Item(list, expired).GetProperty("state").GetString());
    }

    [Fact]
    public async Task A_maker_who_is_gone_is_shown_as_nobody()
    {
        var (company, _, session) = await AdminAsync();
        var (removed, _, _) = await MemberAsync(company, "left@acme.test", "reports:read");
        var (deleted, _, _) = await MemberAsync(company, "deleted@acme.test", "reports:read");
        var ofRemoved = (await InsertKeysAsync(company, 1, ApiKeyCommands.Active, ApiKey.ViaApi, removed))[0];
        var ofDeleted = (await InsertKeysAsync(company, 1, ApiKeyCommands.Active, ApiKey.ViaApi, deleted))[0];
        await RemoveMembershipAsync(removed, company);
        await InDbAsync(db => db.Users.Where(u => u.Id == deleted).ExecuteDeleteAsync(TestContext.Current.CancellationToken));

        var list = await ListAsync(session);

        Assert.Equal(JsonValueKind.Null, Item(list, ofRemoved).GetProperty("created_by").ValueKind);
        Assert.Equal("api", Item(list, ofRemoved).GetProperty("created_via").GetString());
        Assert.Equal(JsonValueKind.Null, Item(list, ofDeleted).GetProperty("created_by").ValueKind);
        Assert.Null((await RowAsync(ofDeleted)).CreatedBy);
    }

    [Fact]
    public async Task Permissions_the_catalog_no_longer_has_are_not_shown()
    {
        var (company, _, session) = await AdminAsync();
        var id = (await InsertKeysAsync(company, 1, ApiKeyCommands.Active, permissions: ["reports:read", "gone:away"]))[0];

        Assert.Equal(["reports:read"], Strings(Item(await ListAsync(session), id).GetProperty("permissions")));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(120)]
    public async Task Every_active_key_and_the_newest_hundred_others_are_listed(int active)
    {
        var (company, _, session) = await AdminAsync();
        var actives = await InsertKeysAsync(company, active, ApiKeyCommands.Active, newestAgo: TimeSpan.FromDays(2));   // older than every revoked key
        var revoked = await InsertKeysAsync(company, 150, ApiKeyCommands.Revoked);

        var ids = (await ListAsync(session)).GetProperty("keys").EnumerateArray().Select(k => k.GetProperty("id").GetString()!).ToList();

        Assert.Equal(active + 100, ids.Count);
        Assert.Equal([.. revoked.Take(100), .. actives], ids);
    }

    [Fact]
    public async Task Keys_of_another_company_are_never_listed()
    {
        var (company, _, session) = await AdminAsync();
        var other = await CreateCompanyAsync("Other");
        await InsertKeysAsync(other, 2, ApiKeyCommands.Active);
        await InsertKeysAsync(other, 1, ApiKeyCommands.Revoked);
        var own = await InsertKeysAsync(company, 1, ApiKeyCommands.Active);

        Assert.Equal(own, (await ListAsync(session)).GetProperty("keys").EnumerateArray().Select(k => k.GetProperty("id").GetString()!));
    }

    [Fact]
    public async Task No_answer_holds_the_key_its_secret_or_its_hash()
    {
        var (company, _, session) = await AdminAsync();
        var key = await CreateKeyAsync(company);

        using var response = await KeysAsync(HttpMethod.Get, KeysPath, session);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Contains(key.Id, text, StringComparison.Ordinal);
        foreach (var secret in SecretsOf(key.Key))
        {
            Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
        }
    }
}
```

`ApiKeyOpenApiTests.cs:17` becomes `Assert.Equal(45, operations.Count);   // 43 of 0.4.0 + verify + GET /auth/org/keys (spec 0021)`.

`ApiKeyFeatureOffTests.The_description_is_the_on_description_without_verify`: after the two schema removals add

```csharp
        // Spec 0021: the key manager's three operations, their shapes and the sentence that names keys:manage exist only while keys are on.
        reduced["paths"]!.AsObject().Remove(OrgKeyEndpoints.KeysPath);
        reduced["paths"]!.AsObject().Remove(OrgKeyEndpoints.KeysPath + "/{id}");
        foreach (var name in schemas.Select(s => s.Key).Where(k => k.StartsWith("OrgKey", StringComparison.Ordinal)).ToList())
        {
            schemas.Remove(name);
        }

        var info = reduced["info"]!.AsObject();
        info["description"] = info["description"]!.GetValue<string>()
            .Replace(OpenApiSetup.GuardSentenceWithKeys, OpenApiSetup.GuardSentence, StringComparison.Ordinal);
```

and add `"keys:manage"`, `"OrgKey"` and `"org/keys"` to the list of parts the off text must not contain. `OrgKeyEndpoints` is internal:
the test project already sees internals if `InternalsVisibleTo` names it (`grep -rn InternalsVisibleTo src/Auth.Server`); if not, use the
literal `"/auth/org/keys"` in the test instead.

- [ ] **Step 2: Run them and see them fail**

Run: build. Expected: compile errors (`OrgKeyEndpoints`, `OpenApiSetup.GuardSentence`).

- [ ] **Step 3: Write the code**

`src/Auth.Server/ApiKeys/OrgKeyContracts.cs`:

```csharp
namespace Auth.Server.ApiKeys;

/// <summary>Who made a key through the API, while they are a member of the company (spec 0021).</summary>
public sealed record OrgKeyMaker(Guid UserId, string Email);

/// <summary>
/// One key of <c>GET /auth/org/keys</c>: never the key, its secret part or its hash. <paramref name="Permissions"/> holds only names the
/// catalog still has; <paramref name="State"/> is <c>active</c>, <c>expired</c> or <c>revoked</c>, as <c>list-keys</c> says it.
/// </summary>
public sealed record OrgKeyItem(
    string Id, string Label, IReadOnlyList<string> Permissions, string State, string CreatedAt, string ExpiresAt, string? RevokedAt,
    string CreatedVia, OrgKeyMaker? CreatedBy);

/// <summary>The keys of the company: every active key and the newest 100 others, newest first; the longest lifetime and the bound.</summary>
public sealed record OrgKeyList(IReadOnlyList<OrgKeyItem> Keys, int MaxLifetimeDays, int ActiveLimit);

/// <summary>The body of <c>POST /auth/org/keys</c>, for the document; the endpoint reads the body member by member.</summary>
public sealed record OrgKeyRequest(string Label, IReadOnlyList<string> Permissions, int Days);

/// <summary>The answer of <c>POST /auth/org/keys</c>: the whole key, this once.</summary>
public sealed record OrgKeyCreated(string Id, string Key, string Label, IReadOnlyList<string> Permissions, string CreatedAt, string ExpiresAt);
```

`src/Auth.Server/ApiKeys/OrgKeyService.cs` (Task 4 and Task 5 add their methods to this class):

```csharp
using Auth.Infrastructure.Persistence;
using Auth.Server.Audit;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Auth.Server.ApiKeys;

/// <summary>
/// The company's keys as its key manager sees and changes them (spec 0021 → Company API). A key's rights never depend on who made it
/// (Decision 15); the maker is shown while they are a member.
/// </summary>
internal sealed class OrgKeyService(AuthDbContext db, ManifestHolder holder, CompanyGuard guard, AuditLog audit, TimeProvider clock)
{
    /// <summary>The most active keys a company may hold, whoever made them.</summary>
    public const int ActiveLimit = 100;

    /// <summary>How many revoked and expired keys the list shows, the newest.</summary>
    public const int NonActiveShown = 100;

    public async Task<OrgKeyList> ListAsync(Guid companyId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var manifest = holder.Current;
        var active = await db.ApiKeys.AsNoTracking()
            .Where(k => k.CompanyId == companyId && k.RevokedAt == null && k.ExpiresAt > now)
            .ToListAsync(cancellationToken);
        var others = await db.ApiKeys.AsNoTracking()
            .Where(k => k.CompanyId == companyId && (k.RevokedAt != null || k.ExpiresAt <= now))
            .OrderByDescending(k => k.CreatedAt).ThenBy(k => k.Id)
            .Take(NonActiveShown)
            .ToListAsync(cancellationToken);
        var keys = active.Concat(others)
            .OrderByDescending(k => k.CreatedAt).ThenBy(k => k.Id, StringComparer.Ordinal)
            .ToList();

        var makerIds = keys.Where(k => k.CreatedBy is not null).Select(k => k.CreatedBy!.Value).Distinct().ToList();
        var makers = await db.Memberships.AsNoTracking()
            .Where(m => m.CompanyId == companyId && makerIds.Contains(m.UserId))
            .Join(db.Users, m => m.UserId, u => u.Id, (m, u) => new { u.Id, u.Email })
            .ToDictionaryAsync(x => x.Id, x => x.Email!, cancellationToken);

        return new OrgKeyList(
            [.. keys.Select(k => new OrgKeyItem(
                k.Id,
                k.Label,
                [.. k.Permissions.Where(manifest.Catalog.Accepts)],
                k.RevokedAt is not null ? ApiKeyCommands.Revoked : k.ExpiresAt <= now ? ApiKeyCommands.Expired : ApiKeyCommands.Active,
                ApiKeyFormat.Timestamp(k.CreatedAt),
                ApiKeyFormat.Timestamp(k.ExpiresAt),
                k.RevokedAt is { } revokedAt ? ApiKeyFormat.Timestamp(revokedAt) : null,
                k.CreatedVia,
                k.CreatedBy is { } maker && makers.TryGetValue(maker, out var email) ? new OrgKeyMaker(maker, email) : null))],
            manifest.ApiKeys.MaxLifetimeDays,
            ActiveLimit);
    }
}
```

The constructor takes `guard` and `audit` now although `ListAsync` does not use them, so that Tasks 4 and 5 add methods without touching
the registration. If the build warns about an unused parameter (`-warnaserror`), add the two parameters in Task 4 instead and say so in
the report.

`src/Auth.Server/ApiKeys/OrgKeyEndpoints.cs`:

```csharp
using Auth.Server.Api;
using Auth.Server.Tenancy;

namespace Auth.Server.ApiKeys;

/// <summary>
/// <c>/auth/org/keys</c> (spec 0021 → Company API): the company's key manager lists, creates and revokes its keys. Mapped only while API
/// keys are on; off, the paths answer as any unknown path. Every call is checked against the database (<c>keys:manage</c>), never the token.
/// </summary>
internal static class OrgKeyEndpoints
{
    public const string KeysPath = "/auth/org/keys";

    private const string ActsOnTokenCompany =
        "Acts on the company of the token (its `org_id`). Needs `keys:manage`, read from the database.";

    public static IEndpointRouteBuilder MapOrgKeyApi(this IEndpointRouteBuilder app)
    {
        var keys = app.MapGroup(OrgEndpoints.OrgPath).RequireAuthorization().WithTags("API keys");

        keys.MapGet("keys", ListAsync)
            .WithDescription("The company's API keys: every active key and the newest 100 others, newest first, never the key itself. "
                + ActsOnTokenCompany)
            .Produces<OrgKeyList>()
            .ProducesGuarded();

        return app;
    }

    public static async Task<IResult> ListAsync(HttpContext http, MembershipReader memberships, OrgKeyService keys)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(memberships);
        ArgumentNullException.ThrowIfNull(keys);

        var access = await CompanyAccess.AuthorizeAsync(http, memberships, PermissionCatalog.KeysManage);
        return access.Caller is { } caller
            ? ApiResults.Ok(await keys.ListAsync(caller.CompanyId, http.RequestAborted))
            : access.Failure!;
    }
}
```

`TenancyServices.cs`, after line 32: `services.AddScoped<Auth.Server.ApiKeys.OrgKeyService>();`

`Program.cs`, inside the `if` of line 157: `app.MapOrgKeyApi();` after `app.MapApiKeyApi();`, and change the comment above the `if` to name
spec 0021 too ("Spec 0020 and spec 0021: mapped only while the feature is on, ...", the rest of the comment unchanged).

`OpenApiSetup.cs`: add the two sentences as constants and pick one:

```csharp
    /// <summary>The last sentence of the description while API keys are off (0.5.0's), and while they are on (spec 0021).</summary>
    internal const string GuardSentence =
        "The company API is guarded by the built-in permissions `members:manage`, `roles:manage`, `org:manage` and `org:delete`.";

    internal const string GuardSentenceWithKeys =
        "The company API is guarded by the built-in permissions `members:manage`, `roles:manage`, `org:manage`, `org:delete` and "
        + "`keys:manage`.";
```

and in `DescribeDocumentAsync` read the feature first and end the description with the sentence:

```csharp
        var keysOn = context.ApplicationServices.GetRequiredService<ApiKeys.ApiKeyFeature>().Enabled;
        document.Info = new OpenApiInfo
        {
            Title = "Auth-Core",
            Version = DocumentName,
            Description = "Accounts, sessions, companies, members, roles and invitations. Errors are `{\"error\":\"<code>\"}`; "
                + "every response of the account and company endpoints is marked `Cache-Control: no-store`, and every response carries the "
                + "security headers. A request over the per-address limit is answered `429 too_many_requests` with `Retry-After`, on every "
                + "endpoint. " + (keysOn ? GuardSentenceWithKeys : GuardSentence),
        };
```

The off text must stay byte for byte 0.5.0's: `OpenApiHardeningTests` pins it. The later `if (...Enabled)` at line 88 may use `keysOn`.

- [ ] **Step 4: Run them and see them pass**

Run: build; `--filter-class "*OrgKeyListTests"`, `"*ApiKeyOpenApiTests"`, `"*ApiKeyFeatureOffTests"`, `"*OpenApiHardeningTests"`,
`"*ApiKeyReachTests"`.
Expected: all green. `ApiKeyReachTests` now also calls `GET /auth/org/keys` with a key and must still pass unchanged (criterion 14).

Teeth: `Every_active_key_and_the_newest_hundred_others_are_listed` goes red with `Take(NonActiveShown)` removed;
`A_maker_who_is_gone_is_shown_as_nobody` goes red when the maker is read from `db.Users` alone (no membership join);
`Permissions_the_catalog_no_longer_has_are_not_shown` goes red without the `Where(manifest.Catalog.Accepts)`;
`Keys_of_another_company_are_never_listed` goes red without `k.CompanyId == companyId` in the first query.

- [ ] **Step 5: Hand back** (the orchestrator commits `feat(keys): a company's key manager lists its keys`)

---

### Task 4: Creating

Criteria 3 (the API half), 7, 8, 9 and 11; Review Focus 1 and 2. `POST /auth/org/keys` checks, in this order: the access token (`401`),
`keys:manage` (`403`), the body's shape (`400 invalid_request`), the label, the permissions and the lifetime (`400` each), the session of
this device and its window (`401 session_required`, `403 confirmation_required`), then, under the company lock, the caller, the session and
the window again, the grant rule (`403 permission_not_held`) and the bound (`409 key_limit_reached`, Task 6 guards it), and writes the row
and `api_key.created` in one transaction.

**Files:**
- Modify: `src/Auth.Server/ApiKeys/ApiKeyErrors.cs` (one constant)
- Modify: `src/Auth.Server/Tenancy/Outcome.cs:52-67` (`StatusOf`)
- Modify: `src/Auth.Server/Account/SettingsCallers.cs:20, 157` (`SettingsRead.Code`)
- Create: `src/Auth.Server/Requests/OrgKeyBody.cs`
- Modify: `src/Auth.Server/ApiKeys/OrgKeyService.cs` (`CreateAsync`)
- Modify: `src/Auth.Server/ApiKeys/OrgKeyEndpoints.cs` (`CreateAsync` and its mapping)
- Create: `tests/Auth.IntegrationTests/OrgKeyCreateTests.cs`
- Create: `tests/Auth.IntegrationTests/OrgKeyGrantRuleTests.cs`
- Create: `tests/Auth.IntegrationTests/OrgKeyConfirmationTests.cs`
- Modify: `tests/Auth.IntegrationTests/ApiKeyOpenApiTests.cs:17-18` (45 becomes 46, 31 becomes 32) and one test added

**Interfaces:**
- Consumes: `ApiKeyPermissions.Accepts`, `ApiKeyLifetime.TryParse`, `ApiKey.ViaApi` (Task 2); `OrgKeyService`, `OrgKeyEndpoints`,
  `OrgKeyCreated`, `OrgKeyRequest`, `OrgKeyTestBase` (Task 3).
- Produces: `ApiKeyErrors.KeyLimitReached` (`"key_limit_reached"`); `SettingsRead.Code` (`string?`);
  `OrgKeyService.CreateAsync(SettingsCaller caller, string label, IReadOnlyList<string> permissions, int lifetime, CancellationToken)`
  returning `Outcome<OrgKeyCreated>`; `OrgKeyEndpoints.CreateAsync`.

- [ ] **Step 1: Write the failing tests**

`tests/Auth.IntegrationTests/OrgKeyCreateTests.cs`:

```csharp
using System.Net;
using System.Text.Json;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Auth.Server.Audit;
using Auth.Server.Tenancy;

namespace Auth.IntegrationTests;

/// <summary>Spec 0021 → Creating a key (criteria 3, 7 and 8).</summary>
public sealed class OrgKeyCreateTests(PostgresFixture postgres, KeyMaterialFixture keys) : OrgKeyTestBase(postgres, keys)
{
    // A backslash, written as a number so that no escape of this file is read as one.
    private static readonly string LoneSurrogate = (char)92 + "ud800";

    private static string Json(string label, string permissions, string days) =>
        "{\"label\":" + label + ",\"permissions\":" + permissions + ",\"days\":" + days + "}";

    /// <summary>Every refusal of criterion 8 with its code (<c>ApiKeyAuditTests</c> and <c>ApiKeyLogTests</c> send them too).</summary>
    internal static readonly (string Body, string Code)[] RefusedBodies =
    [
        // invalid_request: the shape
        ("[]", TenancyErrors.InvalidRequest),
        ("\"key\"", TenancyErrors.InvalidRequest),
        ("{}", TenancyErrors.InvalidRequest),
        ("{\"permissions\":[\"reports:read\"],\"days\":7}", TenancyErrors.InvalidRequest),
        ("{\"label\":\"a\",\"days\":7}", TenancyErrors.InvalidRequest),
        ("{\"label\":\"a\",\"permissions\":[\"reports:read\"]}", TenancyErrors.InvalidRequest),
        (Json("5", "[\"reports:read\"]", "7"), TenancyErrors.InvalidRequest),
        (Json("null", "[\"reports:read\"]", "7"), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "[\"reports:read\"]", "\"7\""), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "[\"reports:read\"]", "7.5"), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "[\"reports:read\"]", "7.0"), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "[\"reports:read\"]", "7e0"), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "[\"reports:read\"]", "7E0"), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "[\"reports:read\"]", "null"), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "null", "7"), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "\"reports:read\"", "7"), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "[1]", "7"), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "[null]", "7"), TenancyErrors.InvalidRequest),
        (Json("\"" + LoneSurrogate + "\"", "[\"reports:read\"]", "7"), TenancyErrors.InvalidRequest),
        (Json("\"a\"", "[\"" + LoneSurrogate + "\"]", "7"), TenancyErrors.InvalidRequest),
        // invalid_label
        (Json("\"\"", "[\"reports:read\"]", "7"), ApiKeyErrors.InvalidLabel),
        (Json("\"" + new string('x', 101) + "\"", "[\"reports:read\"]", "7"), ApiKeyErrors.InvalidLabel),
        (Json("\"build \"", "[\"reports:read\"]", "7"), ApiKeyErrors.InvalidLabel),
        // invalid_permissions
        (Json("\"a\"", "[]", "7"), ApiKeyErrors.InvalidPermissions),
        (Json("\"a\"", "[\"\"]", "7"), ApiKeyErrors.InvalidPermissions),
        (Json("\"a\"", "[\"reports:read\",\"reports:read\"]", "7"), ApiKeyErrors.InvalidPermissions),
        (Json("\"a\"", "[\"reports:unknown\"]", "7"), ApiKeyErrors.InvalidPermissions),
        (Json("\"a\"", "[\"Reports:Read\"]", "7"), ApiKeyErrors.InvalidPermissions),
        (Json("\"a\"", "[\"*\"]", "7"), ApiKeyErrors.InvalidPermissions),
        (Json("\"a\"", "[\"members:manage\"]", "7"), ApiKeyErrors.InvalidPermissions),
        (Json("\"a\"", "[\"roles:manage\"]", "7"), ApiKeyErrors.InvalidPermissions),
        (Json("\"a\"", "[\"org:manage\"]", "7"), ApiKeyErrors.InvalidPermissions),
        (Json("\"a\"", "[\"org:delete\"]", "7"), ApiKeyErrors.InvalidPermissions),
        (Json("\"a\"", "[\"keys:manage\"]", "7"), ApiKeyErrors.InvalidPermissions),   // criterion 3
        // invalid_lifetime
        (Json("\"a\"", "[\"reports:read\"]", "0"), ApiKeyErrors.InvalidLifetime),
        (Json("\"a\"", "[\"reports:read\"]", "-0"), ApiKeyErrors.InvalidLifetime),
        (Json("\"a\"", "[\"reports:read\"]", "-1"), ApiKeyErrors.InvalidLifetime),
        (Json("\"a\"", "[\"reports:read\"]", "91"), ApiKeyErrors.InvalidLifetime),
        (Json("\"a\"", "[\"reports:read\"]", "99999999999999999999"), ApiKeyErrors.InvalidLifetime),
    ];

    public static TheoryData<string, string> Refused()
    {
        var data = new TheoryData<string, string>();
        foreach (var (body, code) in RefusedBodies)
        {
            data.Add(body, code);
        }

        return data;
    }

    [Fact]
    public async Task A_created_key_is_shown_once_stored_as_its_hash_and_audited()
    {
        var (company, adminId, session) = await AdminAsync();

        using var response = await KeysAsync(HttpMethod.Post, KeysPath, session, Body("build server", ["reports:read", "reports:approve"], 7));
        var created = await TenancyApi.ReadCreatedAsync(response);

        Assert.Equal(["created_at", "expires_at", "id", "key", "label", "permissions"], created.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        var id = created.GetProperty("id").GetString()!;
        var key = created.GetProperty("key").GetString()!;
        Assert.Matches("^authcore_[a-z0-9]{16}_[A-Za-z0-9]{43}$", key);
        Assert.StartsWith(ApiKeyFormat.Prefix + id + "_", key, StringComparison.Ordinal);
        Assert.Equal("build server", created.GetProperty("label").GetString());
        Assert.Equal(["reports:read", "reports:approve"], Strings(created.GetProperty("permissions")));

        var row = await RowAsync(id);
        Assert.Equal(company, row.CompanyId);
        Assert.Equal(ApiKeyFormat.Hash(key), row.SecretHash);
        Assert.Equal(adminId, row.CreatedBy);
        Assert.Equal("api", row.CreatedVia);
        Assert.Equal(["reports:read", "reports:approve"], row.Permissions);
        Assert.Equal(0, row.CreatedAt.Ticks % TimeSpan.TicksPerSecond);
        Assert.Equal(row.CreatedAt.AddDays(7), row.ExpiresAt);
        Assert.Equal(ApiKeyFormat.Timestamp(row.CreatedAt), created.GetProperty("created_at").GetString());
        Assert.Equal(ApiKeyFormat.Timestamp(row.ExpiresAt), created.GetProperty("expires_at").GetString());

        var audit = await SingleAsync(AuditKinds.ApiKeyCreated);
        Assert.Equal(adminId, audit.ActorUserId);
        Assert.Equal(company, audit.OrgId);
        Assert.Equal(["expires_at", "key_id", "label", "permissions", "via"], AuditApi.DetailNames(audit));
        Assert.Equal(id, AuditApi.Text(audit, "key_id"));
        Assert.Equal("api", AuditApi.Text(audit, "via"));
        Assert.Equal(ApiKeyFormat.Timestamp(row.ExpiresAt), AuditApi.Text(audit, "expires_at"));

        using var verified = await VerifyKeyAsync(key);
        var verification = await JsonAsync(verified);
        Assert.True(verification["active"]!.GetValue<bool>());
        Assert.Equal(["reports:read", "reports:approve"], verification["permissions"]!.AsArray().Select(p => p!.GetValue<string>()));
        Assert.Equal(ApiKeyFormat.Timestamp(row.ExpiresAt), verification["expires_at"]!.GetValue<string>());
        await AssertNoSecretsAsync(SecretsOf(key));
    }

    [Fact]
    public async Task The_row_and_its_audit_row_commit_together()
    {
        var (_, _, session) = await AdminAsync();

        await using var held = await HeldLock.AuditTableAsync(Factory);
        var pending = KeysAsync(HttpMethod.Post, KeysPath, session, Body());
        await HeldLock.WaitForWaitersAsync(Factory, 1, pending);
        Assert.Equal("0 keys, 0 audit rows", await WrittenAsync());   // the key's row waits with its audit row, not committed
        await held.ReleaseAsync();

        using var response = await pending;
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("1 keys, 1 audit rows", await WrittenAsync());
    }

    [Theory]
    [MemberData(nameof(Refused))]
    public async Task A_refused_body_writes_nothing(string body, string code)
    {
        var (_, _, session) = await AdminAsync();
        var before = await WrittenAsync();

        using var response = await KeysRawAsync(HttpMethod.Post, KeysPath, session, body);

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.BadRequest, code);
        Assert.Equal(before, await WrittenAsync());
    }

    [Fact]
    public async Task Unknown_members_are_ignored()
    {
        var (_, _, session) = await AdminAsync();

        using var response = await KeysRawAsync(
            HttpMethod.Post, KeysPath, session, "{\"label\":\"a\",\"permissions\":[\"reports:read\"],\"days\":7,\"admin\":true}");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task A_duplicate_member_takes_the_last_value()   // Review Focus 2
    {
        var (_, _, session) = await AdminAsync();

        using var response = await KeysRawAsync(
            HttpMethod.Post, KeysPath, session, "{\"label\":\"a\",\"permissions\":[\"reports:read\"],\"days\":30,\"days\":31}");
        var created = await TenancyApi.ReadCreatedAsync(response);

        var row = await RowAsync(created.GetProperty("id").GetString()!);
        Assert.Equal(row.CreatedAt.AddDays(31), row.ExpiresAt);
        Assert.Equal(ApiKeyFormat.Timestamp(row.ExpiresAt), created.GetProperty("expires_at").GetString());
    }

    [Fact]
    public async Task A_label_outside_the_basic_plane_is_never_an_error_of_the_server()   // Review Focus 1
    {
        var (_, _, session) = await AdminAsync();
        var face = char.ConvertFromUtf32(0x1F600);

        using var response = await KeysAsync(HttpMethod.Post, KeysPath, session, Body("build " + face));

        Assert.True(response.StatusCode is HttpStatusCode.Created or HttpStatusCode.BadRequest, ((int)response.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (response.StatusCode == HttpStatusCode.Created)
        {
            Assert.Equal("build " + face, (await TenancyApi.ReadCreatedAsync(response)).GetProperty("label").GetString());
        }
        else
        {
            await TenancyApi.AssertErrorAsync(response, HttpStatusCode.BadRequest, ApiKeyErrors.InvalidLabel);
        }
    }

    [Fact]
    public async Task The_longest_lifetime_is_the_manifests()
    {
        var (_, _, session) = await AdminAsync();

        using var response = await KeysAsync(HttpMethod.Post, KeysPath, session, Body(days: 90));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }
}
```

`TenancyApi.ReadCreatedAsync` asserts `201`; if it disposes the response, read the body once into a local and use that. `AuditApi` is the
static class of `AuditTestBase.cs` (`Text`, `DetailNames`); `JsonAsync` and `VerifyKeyAsync` are `ApiKeyTestBase`'s.

`tests/Auth.IntegrationTests/OrgKeyGrantRuleTests.cs`:

```csharp
using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Tenancy;

namespace Auth.IntegrationTests;

/// <summary>Spec 0021 → The grant rule (criterion 9): a key can do only what its maker can do now.</summary>
public sealed class OrgKeyGrantRuleTests(PostgresFixture postgres, KeyMaterialFixture keys) : OrgKeyTestBase(postgres, keys)
{
    [Fact]
    public async Task A_manager_gives_only_what_they_hold()
    {
        var company = await CreateCompanyAsync();
        var (_, _, session) = await MemberAsync(company, "keys@acme.test", PermissionCatalog.KeysManage, "reports:read");
        var before = await WrittenAsync();

        using var refused = await KeysAsync(HttpMethod.Post, KeysPath, session, Body(permissions: ["reports:approve"]));
        await TenancyApi.AssertErrorAsync(refused, HttpStatusCode.Forbidden, TenancyErrors.PermissionNotHeld);
        using var mixed = await KeysAsync(HttpMethod.Post, KeysPath, session, Body(permissions: ["reports:read", "reports:approve"]));
        await TenancyApi.AssertErrorAsync(mixed, HttpStatusCode.Forbidden, TenancyErrors.PermissionNotHeld);
        Assert.Equal(before, await WrittenAsync());

        using var allowed = await KeysAsync(HttpMethod.Post, KeysPath, session, Body(permissions: ["reports:read"]));
        Assert.Equal(HttpStatusCode.Created, allowed.StatusCode);
    }

    [Fact]
    public async Task A_star_admin_gives_every_product_permission()
    {
        var (_, _, session) = await AdminAsync();

        using var response = await KeysAsync(
            HttpMethod.Post, KeysPath, session, Body(permissions: ["reports:read", "reports:approve", "templates:manage"]));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task A_token_that_claims_a_permission_the_role_no_longer_holds_is_refused()
    {
        var company = await CreateCompanyAsync();
        var (_, role, session) = await MemberAsync(company, "keys@acme.test", PermissionCatalog.KeysManage, "reports:read", "reports:approve");
        Assert.Contains("reports:approve", AccessTokens.Array(session.AccessToken, "permissions"));
        await SetRolePermissionsAsync(role, PermissionCatalog.KeysManage, "reports:read");
        var before = await WrittenAsync();

        using var response = await KeysAsync(HttpMethod.Post, KeysPath, session, Body(permissions: ["reports:approve"]));

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, TenancyErrors.PermissionNotHeld);
        Assert.Equal(before, await WrittenAsync());
    }
}
```

`tests/Auth.IntegrationTests/OrgKeyConfirmationTests.cs`:

```csharp
using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0021 → Creating a key needs the window of spec 0012 (criterion 11, Decision 16).</summary>
public sealed class OrgKeyConfirmationTests(PostgresFixture postgres, KeyMaterialFixture keys) : OrgKeyTestBase(postgres, keys)
{
    [Fact]
    public async Task Without_the_refresh_cookie_it_is_session_required()
    {
        var (_, _, session) = await AdminAsync();
        var before = await WrittenAsync();

        using var response = await KeysAsync(HttpMethod.Post, KeysPath, session with { RefreshToken = null! }, Body());

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Unauthorized, TenancyErrors.SessionRequired);
        Assert.Equal(before, await WrittenAsync());
    }

    [Fact]
    public async Task The_cookie_of_a_session_in_another_company_is_session_required()
    {
        var (company, adminId, session) = await AdminAsync();
        var other = await CreateCompanyAsync("Other");
        await AddMembershipAsync(adminId, other, "admin");
        var elsewhere = await SessionApi.SwitchOk(Client, session.RefreshToken, other);
        var before = await WrittenAsync();
        _ = company;

        using var response = await KeysAsync(HttpMethod.Post, KeysPath, session with { RefreshToken = elsewhere.RefreshToken }, Body());

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Unauthorized, TenancyErrors.SessionRequired);
        Assert.Equal(before, await WrittenAsync());
    }

    [Fact]
    public async Task The_cookie_of_a_session_in_the_personal_space_is_session_required()
    {
        var (company, adminId, session) = await AdminAsync();
        await AddPersonalSpaceAsync(adminId);
        var space = await InDbAsync(db => db.Memberships.Where(m => m.UserId == adminId && m.CompanyId != company)
            .Select(m => m.CompanyId).SingleAsync(TestContext.Current.CancellationToken));
        var personal = await SessionApi.SwitchOk(Client, session.RefreshToken, space);
        var before = await WrittenAsync();

        using var response = await KeysAsync(HttpMethod.Post, KeysPath, session with { RefreshToken = personal.RefreshToken }, Body());

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Unauthorized, TenancyErrors.SessionRequired);
        Assert.Equal(before, await WrittenAsync());
    }

    [Fact]
    public async Task The_window_of_the_sign_in_ends_after_five_minutes_and_a_confirmation_opens_it_again()
    {
        var (_, _, session) = await AdminAsync();

        Clock.Advance(TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59));
        using (var inside = await KeysAsync(HttpMethod.Post, KeysPath, session, Body("inside")))
        {
            Assert.Equal(HttpStatusCode.Created, inside.StatusCode);
        }

        Clock.Advance(TimeSpan.FromSeconds(2));
        var before = await WrittenAsync();
        using (var after = await KeysAsync(HttpMethod.Post, KeysPath, session, Body("after")))
        {
            await TenancyApi.AssertErrorAsync(after, HttpStatusCode.Forbidden, TenancyErrors.ConfirmationRequired);
        }

        Assert.Equal(before, await WrittenAsync());

        using (var confirmed = await SettingsApi.Confirm(Client, session, new { password = UserPassword }))
        {
            Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
        }

        using var again = await KeysAsync(HttpMethod.Post, KeysPath, session, Body("again"));
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
    }
}
```

`SessionApi.Session` is a positional record (`AccessToken`, `RefreshToken`, `Cookie`): `with { RefreshToken = ... }` works; if
`SettingsApi.Request` sends the cookie from `Cookie` instead of `RefreshToken`, build the request without the cookie the way the 0012
tests do for "no cookie" (`grep -n "session_required" tests/Auth.IntegrationTests/AccountConfirm*Tests.cs`) and follow that pattern. A
successful confirmation answers `204` in spec 0012; if `SettingsApi.Confirm` answers otherwise for a correct password, stop and report.

`ApiKeyOpenApiTests.cs:17-18` become

```csharp
        Assert.Equal(46, operations.Count);   // 43 of 0.4.0 + verify + GET and POST /auth/org/keys (spec 0021)
        Assert.Equal(32, operations.Count(o => o.Operation["responses"]!["415"] is not null));   // 30 of 0.4.0 + verify + POST /auth/org/keys
```

and add to `ApiKeyOpenApiTests`:

```csharp
    [Fact]
    public async Task The_creation_of_a_key_names_its_answers()   // spec 0021, criterion 4
    {
        var document = JsonNode.Parse(await Client.GetStringAsync("/auth/openapi/v1.json", TestContext.Current.CancellationToken))!.AsObject();
        var create = document["paths"]![OrgKeyEndpoints.KeysPath]!["post"]!.AsObject();
        string Codes(string status) => create["responses"]![status]!["description"]!.GetValue<string>();

        Assert.Equal("API keys", create["tags"]![0]!.GetValue<string>());
        Assert.NotNull(create["requestBody"]);
        Assert.NotNull(create["responses"]!["201"]);
        foreach (var code in new[] { "invalid_request", "invalid_label", "invalid_permissions", "invalid_lifetime" })
        {
            Assert.Contains(code, Codes("400"), StringComparison.Ordinal);
        }

        Assert.Contains("session_required", Codes("401"), StringComparison.Ordinal);
        foreach (var code in new[] { "confirmation_required", "permission_not_held", "permissions_changed", "forbidden" })
        {
            Assert.Contains(code, Codes("403"), StringComparison.Ordinal);
        }

        Assert.Contains("not_found", Codes("404"), StringComparison.Ordinal);
        Assert.Contains("key_limit_reached", Codes("409"), StringComparison.Ordinal);
        Assert.NotNull(create["responses"]!["415"]);
        Assert.Contains("keys:manage", document["info"]!["description"]!.GetValue<string>(), StringComparison.Ordinal);
    }
```

If the `401` of `ProducesGuarded` (empty body) and the `401` of `ProducesError(401, session_required)` do not merge into one description
that names `session_required`, stop and report with the document's `401` of this operation.

- [ ] **Step 2: Run them and see them fail**

Run: build, then the three new classes and `"*ApiKeyOpenApiTests"`.
Expected: `POST /auth/org/keys` answers `405` (the path exists for `GET`), so every test fails on its status.

- [ ] **Step 3: Write the code**

`ApiKeyErrors.cs`, add:

```csharp
    /// <summary>Spec 0021: the company holds <see cref="OrgKeyService.ActiveLimit"/> active keys.</summary>
    public const string KeyLimitReached = "key_limit_reached";
```

`Outcome.cs`, `StatusOf`: add `using Auth.Server.ApiKeys;` and two arms before the default (leave any code that is already mapped):

```csharp
        ApiKeyErrors.InvalidLabel or ApiKeyErrors.InvalidPermissions or ApiKeyErrors.InvalidLifetime => StatusCodes.Status400BadRequest,
        ApiKeyErrors.KeyLimitReached => StatusCodes.Status409Conflict,
```

`SettingsCallers.cs:20` and `:157`:

```csharp
/// <summary>The caller, or the answer that refuses them and its code.</summary>
internal readonly record struct SettingsRead(SettingsCaller? Caller, IResult? Refusal, string? Code = null);
```

```csharp
    private static SettingsRead Refused(string code) => new(null, ApiResults.Error(code), code);
```

`src/Auth.Server/Requests/OrgKeyBody.cs`:

```csharp
using System.Text.Json;

namespace Auth.Server.Requests;

/// <summary>The body of <c>POST /auth/org/keys</c> by its shape; the rules of each member are judged after (spec 0021).</summary>
/// <param name="Days">The digits of the JSON number as sent, judged by <c>ApiKeyLifetime</c>.</param>
internal sealed record OrgKeyBody(string Label, IReadOnlyList<string> Permissions, string Days);

internal static class OrgKeyBodyReader
{
    /// <summary>
    /// The body, or <see langword="null"/> for <c>invalid_request</c>: not a JSON object of at most 8 KiB (<see cref="JsonObjectBody"/>);
    /// <c>label</c> not a string (a blank one is a label, judged later); <c>permissions</c> not an array of strings; <c>days</c> not a JSON
    /// number written as an integer (<c>7.0</c> and <c>7e0</c> are refused, <c>-0</c> is judged as a lifetime). A string holding an unpaired
    /// surrogate escape is refused here. Members the contract does not name are ignored; of a member sent twice, the last counts.
    /// </summary>
    public static async Task<OrgKeyBody?> ReadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (await JsonObjectBody.ReadObjectAsync(request, cancellationToken) is not { } fields || !fields.TryAnyString("label", out var label))
        {
            return null;
        }

        if (!fields.Root.TryGetProperty("permissions", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var permissions = new List<string>();
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            try
            {
                permissions.Add(item.GetString()!);
            }
            catch (InvalidOperationException)
            {
                return null;   // an unpaired surrogate escape
            }
        }

        if (!fields.Root.TryGetProperty("days", out var days) || days.ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        var digits = days.GetRawText();
        return digits.AsSpan().IndexOfAny('.', 'e', 'E') >= 0 ? null : new OrgKeyBody(label, permissions, digits);
    }
}
```

`OrgKeyService.cs`: add the usings `Auth.Server.Account`, `Auth.Server.Email` and `Auth.Server.Sessions`, and the method:

```csharp
    /// <summary>
    /// Under the company lock (spec 0021 → Creating a key): the caller still holds <c>keys:manage</c> (<c>permissions_changed</c>), the
    /// company still exists (<c>not_found</c>), the session of this device still exists and its window is still open (<c>session_required</c>,
    /// <c>confirmation_required</c>), the caller holds every permission asked for (<c>permission_not_held</c>), and the company has fewer than
    /// <see cref="ActiveLimit"/> active keys (<c>key_limit_reached</c>); then the row and <c>api_key.created</c> in one transaction. A refusal
    /// writes nothing.
    /// </summary>
    public async Task<Outcome<OrgKeyCreated>> CreateAsync(
        SettingsCaller caller, string label, IReadOnlyList<string> permissions, int lifetime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(permissions);

        var companyId = caller.Tenant.CompanyId;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var entered = await guard.EnterAsync(Actor.Of(caller.Tenant), companyId, PermissionCatalog.KeysManage, cancellationToken);
        if (!entered.Succeeded)
        {
            return Outcome.Fail<OrgKeyCreated>(entered.Error!);
        }

        var member = entered.Value!.Member!;
        var now = StorableTime.Now(clock);
        var session = await DeviceSessions.ReadAsync(db, caller.Session.TokenId, caller.UserId, now, cancellationToken, caller.Session.Company);
        if (session is null)
        {
            return Outcome.Fail<OrgKeyCreated>(TenancyErrors.SessionRequired);
        }

        if (!session.IsConfirmedAt(now))
        {
            return Outcome.Fail<OrgKeyCreated>(TenancyErrors.ConfirmationRequired);
        }

        if (!permissions.All(member.Holds))
        {
            return Outcome.Fail<OrgKeyCreated>(TenancyErrors.PermissionNotHeld);
        }

        var clockNow = clock.GetUtcNow();
        if (await db.ApiKeys.CountAsync(k => k.CompanyId == companyId && k.RevokedAt == null && k.ExpiresAt > clockNow, cancellationToken) >= ActiveLimit)
        {
            return Outcome.Fail<OrgKeyCreated>(ApiKeyErrors.KeyLimitReached);
        }

        // To the second, so that the answered expiry is the stored one (as create-key).
        var createdAt = new DateTimeOffset(clockNow.Ticks - (clockNow.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero);
        var expiresAt = createdAt.AddDays(lifetime);
        string[] granted = [.. permissions];
        var issued = ApiKeyFormat.NewKey();
        db.ApiKeys.Add(new ApiKey
        {
            Id = issued.Id,
            CompanyId = companyId,
            Label = label,
            Permissions = granted,
            SecretHash = ApiKeyFormat.Hash(issued.Key),
            CreatedAt = createdAt,
            ExpiresAt = expiresAt,
            CreatedBy = member.UserId,
            CreatedVia = ApiKey.ViaApi,
        });
        audit.Stage(
            new AuditEntry
            {
                Kind = AuditKinds.ApiKeyCreated,
                OrgId = companyId,
                OrgName = member.CompanyName,
                Details = new Dictionary<string, object?>
                {
                    ["key_id"] = issued.Id,
                    ["label"] = label,
                    ["permissions"] = granted,
                    ["expires_at"] = ApiKeyFormat.Timestamp(expiresAt),
                    ["via"] = ApiKey.ViaApi,
                },
            },
            Actor.Of(member));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Outcome.Ok(new OrgKeyCreated(issued.Id, issued.Key, label, granted, ApiKeyFormat.Timestamp(createdAt), ApiKeyFormat.Timestamp(expiresAt)));
    }
```

`Outcome<T>.Error` is the record's `Error` member; if it is named otherwise, use `entered.Without.Error`. `CompanyGuard.EnterAsync`
returns `not_found` for a company deleted while the request waited, and `permissions_changed` for a caller removed or without
`keys:manage`: both pass through unchanged (criterion 10).

`OrgKeyEndpoints.cs`: add the usings `Auth.Infrastructure.Persistence`, `Auth.Server.Account`, `Auth.Server.Email`,
`Auth.Server.Requests` and `OpenIddict.Abstractions`; map the creation in `MapOrgKeyApi` after the list:

```csharp
        keys.MapPost("keys", CreateAsync)
            .WithDescription("Creates an API key of the company and answers it whole, this once. Needs the confirmation window of this "
                + "device's session (`POST /auth/account/confirm`). A key holds only product permissions, each one the caller holds. "
                + ActsOnTokenCompany)
            .ReadsJson<OrgKeyRequest>()
            .ReadsRefreshCookie(SettingsRoutes.RefreshCookieRead)
            .Produces<OrgKeyCreated>(StatusCodes.Status201Created)
            .ProducesError(
                StatusCodes.Status400BadRequest,
                TenancyErrors.InvalidRequest, ApiKeyErrors.InvalidLabel, ApiKeyErrors.InvalidPermissions, ApiKeyErrors.InvalidLifetime)
            .ProducesError(StatusCodes.Status401Unauthorized, TenancyErrors.SessionRequired)
            .ProducesError(StatusCodes.Status403Forbidden, TenancyErrors.ConfirmationRequired, TenancyErrors.PermissionNotHeld)
            .ProducesError(StatusCodes.Status404NotFound, TenancyErrors.NotFound)
            .ProducesError(StatusCodes.Status409Conflict, ApiKeyErrors.KeyLimitReached)
            .ProducesGuarded();
```

and the handler:

```csharp
    public static async Task<IResult> CreateAsync(
        HttpContext http, MembershipReader memberships, AuthDbContext db, IOpenIddictTokenManager tokens, ManifestHolder holder,
        OrgKeyService keys, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(memberships);
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(holder);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(clock);

        var access = await CompanyAccess.AuthorizeAsync(http, memberships, PermissionCatalog.KeysManage);
        if (access.Caller is null)
        {
            return access.Failure!;
        }

        if (await OrgKeyBodyReader.ReadAsync(http.Request, http.RequestAborted) is not { } body)
        {
            return ApiResults.InvalidRequest();
        }

        var manifest = holder.Current;
        if (!NameInput.IsValid(body.Label))
        {
            return ApiResults.Error(ApiKeyErrors.InvalidLabel);
        }

        if (!ApiKeyPermissions.Accepts(body.Permissions, manifest.Catalog))
        {
            return ApiResults.Error(ApiKeyErrors.InvalidPermissions);
        }

        if (!ApiKeyLifetime.TryParse(body.Days, manifest.ApiKeys.MaxLifetimeDays, out var lifetime))
        {
            return ApiResults.Error(ApiKeyErrors.InvalidLifetime);
        }

        // Spec 0012's window, of the session of this device (its refresh cookie). A membership gone since the check above is the token no
        // longer matching the database.
        var read = await SettingsCallers.ReadAsync(http, db, tokens, memberships, clock, http.RequestAborted);
        if (read.Caller is not { } caller)
        {
            return read.Code == TenancyErrors.NoMembership ? ApiResults.Error(TenancyErrors.PermissionsChanged) : read.Refusal!;
        }

        if (!caller.Session.IsConfirmedAt(StorableTime.Now(clock)))
        {
            return ApiResults.Error(TenancyErrors.ConfirmationRequired);
        }

        var created = await keys.CreateAsync(caller, body.Label, body.Permissions, lifetime, http.RequestAborted);
        return created.Succeeded ? ApiResults.Created(created.Value!) : ApiResults.Refused(created.Without);
    }
```

`SettingsRoutes` lives in `Auth.Server.Api` (`EndpointMetadata.cs`); if it is `private` to another class, stop and report.

- [ ] **Step 4: Run them and see them pass**

Run: build; the three new classes; `"*ApiKeyOpenApiTests"`, `"*ApiKeyFeatureOffTests"`, `"*ApiKeyCliTests"`, `"*AccountConfirmTests"`
(every class whose name starts with `AccountConfirm` or `Settings`: `SettingsRead` changed).
Expected: all green.

Teeth: `A_refused_body_writes_nothing` rows `7.0` and `7e0` go red without the `IndexOfAny` check; the row `-0` goes red when
`ApiKeyLifetime` uses `NumberStyles.AllowLeadingSign`; `A_manager_gives_only_what_they_hold` goes red without the `permissions.All`
check; `A_token_that_claims...` goes red when the check uses the token's claims (`access.Caller.Permissions`) instead of `member`;
`The_window_of_the_sign_in_ends...` goes red without the handler's `IsConfirmedAt` and the service's (remove both);
`The_cookie_of_a_session_in_another_company...` goes red when the handler skips `SettingsCallers.ReadAsync`;
`The_row_and_its_audit_row_commit_together` goes red when `SaveChangesAsync` is called once before `audit.Stage` too.

- [ ] **Step 5: Hand back** (the orchestrator commits `feat(keys): a company's key manager creates a key`)

---

### Task 5: Revoking

Criterion 13; Review Focus 3 and 4. `DELETE /auth/org/keys/{id}` checks the access token and `keys:manage`, then the shape of the id
(`404`), then, under the company lock, the caller again, and the key by its id and the token's company, locked for update. A revoked key
answers `204` and writes nothing; otherwise `RevokedAt` and `api_key.revoked` commit together. No window, no grant rule (Decision 6).

**Files:**
- Modify: `src/Auth.Server/ApiKeys/OrgKeyService.cs` (`RevokeAsync`)
- Modify: `src/Auth.Server/ApiKeys/OrgKeyEndpoints.cs` (`RevokeAsync`, `IsKeyId` and the mapping)
- Create: `tests/Auth.IntegrationTests/OrgKeyRevokeTests.cs`
- Modify: `tests/Auth.IntegrationTests/ApiKeyLogTests.cs` (base class `OrgKeyTestBase`; one test added)
- Modify: `tests/Auth.IntegrationTests/ApiKeyOpenApiTests.cs:17` (46 becomes 47) and one test added

**Interfaces:**
- Consumes: `OrgKeyService`, `OrgKeyEndpoints`, `OrgKeyTestBase` (Task 3); `OrgKeyCreateTests`' way of creating a key (`CreatedAsync`).
- Produces: `OrgKeyService.RevokeAsync(TenantContext caller, string keyId, CancellationToken)` returning `Outcome`;
  `OrgKeyEndpoints.RevokeAsync(string id, HttpContext, MembershipReader, OrgKeyService)`; `OrgKeyEndpoints.IsKeyId(string)`.

- [ ] **Step 1: Write the failing tests**

`tests/Auth.IntegrationTests/OrgKeyRevokeTests.cs`:

```csharp
using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Auth.Server.Audit;
using Auth.Server.Tenancy;
using Microsoft.Extensions.Logging;

namespace Auth.IntegrationTests;

/// <summary>Spec 0021 → <c>DELETE /auth/org/keys/{id}</c> (criterion 13).</summary>
public sealed class OrgKeyRevokeTests(PostgresFixture postgres, KeyMaterialFixture keys) : OrgKeyTestBase(postgres, keys)
{
    private static string KeyPath(string id) => KeysPath + "/" + id;

    private async Task<HttpResponseMessage> RevokeAsync(SessionApi.Session session, string id) =>
        await KeysAsync(HttpMethod.Delete, KeyPath(id), session);

    [Fact]
    public async Task A_revocation_sets_the_time_writes_the_audit_row_and_the_key_stops_verifying()
    {
        var (company, adminId, session) = await AdminAsync();
        var created = await CreatedAsync(session);
        var id = created.GetProperty("id").GetString()!;
        var key = created.GetProperty("key").GetString()!;
        Clock.Advance(TimeSpan.FromMinutes(1));

        using (var response = await RevokeAsync(session, id))
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        var revokedAt = (await RowAsync(id)).RevokedAt!.Value;
        Assert.InRange((revokedAt - Clock.GetUtcNow()).Duration(), TimeSpan.Zero, TimeSpan.FromMilliseconds(1));   // the database keeps microseconds
        var audit = await SingleAsync(AuditKinds.ApiKeyRevoked);
        Assert.Equal(adminId, audit.ActorUserId);
        Assert.Equal(company, audit.OrgId);
        Assert.Equal("Acme", audit.OrgName);
        Assert.Equal(["key_id", "via"], AuditApi.DetailNames(audit));
        Assert.Equal(id, AuditApi.Text(audit, "key_id"));
        Assert.Equal("api", AuditApi.Text(audit, "via"));

        using var verified = await VerifyKeyAsync(key);
        Assert.False((await JsonAsync(verified))["active"]!.GetValue<bool>());
        await AssertNoSecretsAsync(SecretsOf(key));
    }

    [Fact]
    public async Task A_second_revocation_answers_204_and_writes_nothing()
    {
        var (_, _, session) = await AdminAsync();
        var id = (await CreatedAsync(session)).GetProperty("id").GetString()!;
        (await RevokeAsync(session, id)).Dispose();
        var revokedAt = (await RowAsync(id)).RevokedAt;
        var before = await WrittenAsync();
        Clock.Advance(TimeSpan.FromMinutes(1));

        using var again = await RevokeAsync(session, id);

        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        Assert.Equal(before, await WrittenAsync());
        Assert.Equal(revokedAt, (await RowAsync(id)).RevokedAt);
    }

    [Fact]
    public async Task An_expired_key_is_revoked_and_written()
    {
        var (company, _, session) = await AdminAsync();
        var id = (await InsertKeysAsync(company, 1, ApiKeyCommands.Expired))[0];

        using var response = await RevokeAsync(session, id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.NotNull((await RowAsync(id)).RevokedAt);
        Assert.Single(await AuditAsync(AuditKinds.ApiKeyRevoked));
    }

    [Fact]
    public async Task A_key_of_another_company_is_not_found()   // Review Focus 4
    {
        var (_, _, session) = await AdminAsync();
        var other = await CreateCompanyAsync("Other");
        var theirs = await CreateKeyAsync(other);
        var before = await WrittenAsync();

        using var response = await RevokeAsync(session, theirs.Id);

        await AssertNotFoundAsync(response);
        Assert.Equal(before, await WrittenAsync());
        Assert.Null((await RowAsync(theirs.Id)).RevokedAt);
        using var verified = await VerifyKeyAsync(theirs.Key);
        Assert.True((await JsonAsync(verified))["active"]!.GetValue<bool>());
    }

    public static TheoryData<string> NotKeyIds => new()
    {
        "short",
        "abcdefghijklmnopq",            // 17
        "ABCDEFGHIJKLMNOP",             // 16, upper case
        "abcdefghijklmno_",             // 16, not the alphabet
        "abcdefghijklmn%C3%A9",         // 15 characters and an encoded one
    };

    [Theory]
    [MemberData(nameof(NotKeyIds))]
    public async Task A_malformed_id_is_not_found(string id)
    {
        var (_, _, session) = await AdminAsync();
        var before = await WrittenAsync();

        using var response = await RevokeAsync(session, id);

        await AssertNotFoundAsync(response);
        Assert.Equal(before, await WrittenAsync());
    }

    [Fact]
    public async Task An_unknown_id_is_not_found()
    {
        var (_, _, session) = await AdminAsync();
        var before = await WrittenAsync();

        using var response = await RevokeAsync(session, ApiKeyFormat.NewKey().Id);

        await AssertNotFoundAsync(response);
        Assert.Equal(before, await WrittenAsync());
    }

    [Fact]
    public async Task A_whole_key_in_the_path_is_not_found_and_is_in_no_log_line_under_the_shipped_configuration()
    {
        var (_, _, session) = await AdminAsync();
        var created = await CreatedAsync(session);
        var key = created.GetProperty("key").GetString()!;
        var before = await WrittenAsync();

        using var response = await RevokeAsync(session, key);

        await AssertNotFoundAsync(response);
        Assert.Equal(before, await WrittenAsync());
        Assert.Null((await RowAsync(created.GetProperty("id").GetString()!)).RevokedAt);

        // The host of this class reads appsettings.json as shipped: Microsoft.AspNetCore at Warning (Decision 17).
        Assert.DoesNotContain(Logs.Entries, e => e.Category.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) && e.Level < LogLevel.Warning);
        foreach (var secret in SecretsOf(key))
        {
            Assert.DoesNotContain(secret, Logs.Text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Two_revocations_at_once_write_one_row()   // Review Focus 3
    {
        var (company, _, session) = await AdminAsync();
        var id = (await CreatedAsync(session)).GetProperty("id").GetString()!;

        await using var held = await HeldLock.CompanyAsync(Factory, company);
        var first = RevokeAsync(session, id);
        var second = RevokeAsync(session, id);
        await HeldLock.WaitForWaitersAsync(Factory, 2, first, second);
        await held.ReleaseAsync();

        using var a = await first;
        using var b = await second;
        Assert.Equal(HttpStatusCode.NoContent, a.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, b.StatusCode);
        Assert.Single(await AuditAsync(AuditKinds.ApiKeyRevoked));
    }

    [Fact]
    public async Task A_manager_revokes_a_key_of_the_operator_and_one_with_a_permission_they_lack()
    {
        var (company, _, admin) = await AdminAsync();
        var cli = await CreateKeyAsync(company, "templates:manage");
        var wider = (await CreatedAsync(admin, Body(permissions: ["reports:approve"]))).GetProperty("id").GetString()!;
        var (_, _, manager) = await MemberAsync(company, "keys@acme.test", PermissionCatalog.KeysManage, "reports:read");

        using (var first = await RevokeAsync(manager, cli.Id))
        {
            Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        }

        using (var second = await RevokeAsync(manager, wider))
        {
            Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
        }

        Assert.NotNull((await RowAsync(cli.Id)).RevokedAt);
        Assert.NotNull((await RowAsync(wider)).RevokedAt);
    }

    private static async Task AssertNotFoundAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("""{"error":"not_found"}""", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }
}
```

`AuditAsync(kind)` is `AuditTestBase`'s and returns the rows of one kind. `CreateKeyAsync(company, permissions)` is `ApiKeyTestBase`'s (the
operator's `create-key`). If the test host reads an `appsettings.*.json` that lowers `Microsoft.AspNetCore` below `Warning`, the first
assertion of the log block fails: stop and report which file the host reads, do not change the assertion.

`tests/Auth.IntegrationTests/ApiKeyLogTests.cs`: change the base class from `ApiKeyTestBase` to `OrgKeyTestBase` (same constructor
arguments; every member the existing test uses is inherited) and add:

```csharp
    [Fact]
    public async Task A_key_pasted_into_the_revocation_path_is_logged_only_by_asp_net_core()   // spec 0021, criterion 13, Decision 17
    {
        var (_, _, session) = await AdminAsync();
        var key = (await CreatedAsync(session)).GetProperty("key").GetString()!;

        using (var response = await KeysAsync(HttpMethod.Delete, KeysPath + "/" + key, session))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        var holding = Logs.Entries.Where(e => e.Message.Contains(key[26..], StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(holding);   // at Trace, ASP.NET Core's request lines carry the path: the residual risk of Decision 17
        Assert.All(holding, e => Assert.StartsWith("Microsoft.AspNetCore", e.Category, StringComparison.Ordinal));
    }
```

`ApiKeyOpenApiTests.cs:17-18` become

```csharp
        Assert.Equal(47, operations.Count);   // 43 of 0.4.0 + verify + the three of /auth/org/keys (spec 0021)
        Assert.Equal(33, operations.Count(o => o.Operation["responses"]!["415"] is not null));   // 30 of 0.4.0 + verify + POST and DELETE /auth/org/keys
```

(`JsonCharsetGuard.Applies` covers every `POST`, `PUT`, `PATCH` and `DELETE` under `/auth/`, and the document declares `415` on exactly
those, a revocation included). Add:

```csharp
    [Fact]
    public async Task The_revocation_of_a_key_names_its_answers()   // spec 0021, criterion 4
    {
        var document = JsonNode.Parse(await Client.GetStringAsync("/auth/openapi/v1.json", TestContext.Current.CancellationToken))!.AsObject();
        var revoke = document["paths"]![OrgKeyEndpoints.KeysPath + "/{id}"]!["delete"]!.AsObject();

        Assert.Equal("API keys", revoke["tags"]![0]!.GetValue<string>());
        Assert.Null(revoke["requestBody"]);
        Assert.NotNull(revoke["responses"]!["204"]);
        Assert.Contains("not_found", revoke["responses"]!["404"]!["description"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains("permissions_changed", revoke["responses"]!["403"]!["description"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.NotNull(revoke["responses"]!["415"]);   // the charset guard covers DELETE
        var list = document["paths"]![OrgKeyEndpoints.KeysPath]!["get"]!.AsObject();
        Assert.Equal("API keys", list["tags"]![0]!.GetValue<string>());
        Assert.NotNull(list["responses"]!["200"]);
    }
```

- [ ] **Step 2: Run them and see them fail**

Run: build, then `--filter-class "*OrgKeyRevokeTests"`, `"*ApiKeyLogTests"`, `"*ApiKeyOpenApiTests"`.
Expected: `DELETE` answers `405` on `/auth/org/keys/{id}` (no route yet: `404` with an empty body), so every test fails on its status or body.

- [ ] **Step 3: Write the code**

`OrgKeyService.cs`, add:

```csharp
    /// <summary>
    /// Under the company lock (spec 0021 → <c>DELETE /auth/org/keys/{id}</c>): the caller still holds <c>keys:manage</c>
    /// (<c>permissions_changed</c>) and the company still exists (<c>not_found</c>); the key by its id and this company, locked for update
    /// (none: <c>not_found</c>). A revoked key writes nothing; otherwise <c>RevokedAt</c> and <c>api_key.revoked</c> commit together. Any
    /// key of the company, whoever made it and whatever it holds (Decision 6).
    /// </summary>
    public async Task<Outcome> RevokeAsync(TenantContext caller, string keyId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(keyId);

        var companyId = caller.CompanyId;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var entered = await guard.EnterAsync(Actor.Of(caller), companyId, PermissionCatalog.KeysManage, cancellationToken);
        if (!entered.Succeeded)
        {
            return entered.Without;
        }

        var member = entered.Value!.Member!;
        var key = await db.ApiKeys
            .FromSql($"""SELECT * FROM "ApiKeys" WHERE "Id" = {keyId} AND "CompanyId" = {companyId} FOR UPDATE""")
            .SingleOrDefaultAsync(cancellationToken);
        if (key is null)
        {
            return Outcome.Fail(TenancyErrors.NotFound);
        }

        if (key.RevokedAt is not null)
        {
            return Outcome.Done;   // as revoke-key: nothing written for a revoked key
        }

        key.RevokedAt = clock.GetUtcNow();
        audit.Stage(
            new AuditEntry
            {
                Kind = AuditKinds.ApiKeyRevoked,
                OrgId = companyId,
                OrgName = member.CompanyName,
                Details = new Dictionary<string, object?> { ["key_id"] = key.Id, ["via"] = ApiKey.ViaApi },
            },
            Actor.Of(member));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Outcome.Done;
    }
```

`OrgKeyEndpoints.cs`: map the revocation in `MapOrgKeyApi` after the creation:

```csharp
        keys.MapDelete("keys/{id}", RevokeAsync)
            .WithDescription("Revokes an API key of the company, whoever made it; a revoked key answers `204` again and nothing is written. "
                + "A backend refuses the key within 30 seconds. " + ActsOnTokenCompany)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesError(StatusCodes.Status404NotFound, TenancyErrors.NotFound)
            .ProducesGuarded();
```

and add:

```csharp
    /// <summary>
    /// The revocation. An id that is not 16 characters of <see cref="ApiKeyFormat.IdAlphabet"/> (a whole key pasted in included) is
    /// <c>404</c> before any read, and is never echoed or logged by this code.
    /// </summary>
    public static async Task<IResult> RevokeAsync(string id, HttpContext http, MembershipReader memberships, OrgKeyService keys)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(memberships);
        ArgumentNullException.ThrowIfNull(keys);

        var access = await CompanyAccess.AuthorizeAsync(http, memberships, PermissionCatalog.KeysManage);
        if (access.Caller is not { } caller)
        {
            return access.Failure!;
        }

        if (!IsKeyId(id))
        {
            return ApiResults.NotFound();
        }

        var revoked = await keys.RevokeAsync(caller, id, http.RequestAborted);
        return revoked.Succeeded ? ApiResults.NoContent() : ApiResults.Refused(revoked);
    }

    internal static bool IsKeyId(string id) =>
        id.Length == ApiKeyFormat.IdLength && id.AsSpan().IndexOfAnyExcept(ApiKeyFormat.IdAlphabet) < 0;
```

`access.Caller` is the `TenantContext` that `CompanyAccess.AuthorizeAsync` returns (the list handler of Task 3 reads its `CompanyId`); if
it is another type, pass the `TenantContext` it carries and say so in the report.

- [ ] **Step 4: Run them and see them pass**

Run: build; `"*OrgKeyRevokeTests"`, `"*ApiKeyLogTests"`, `"*ApiKeyOpenApiTests"`, `"*ApiKeyFeatureOffTests"`, `"*ApiKeyReachTests"`,
`"*ApiKeyCliTests"`.
Expected: all green.

Teeth: `A_key_of_another_company_is_not_found` goes red with `AND "CompanyId" = {companyId}` removed from the query;
`Two_revocations_at_once_write_one_row` goes red when `FromSql` is replaced by `db.ApiKeys.SingleOrDefaultAsync(k => k.Id == keyId ...)`
and `EnterAsync` is skipped (both together: either one alone serializes the two); `A_second_revocation...` goes red without the
`RevokedAt is not null` branch; `A_malformed_id_is_not_found` row `ABCDEFGHIJKLMNOP` goes red when `IsKeyId` checks only the length;
`A_whole_key_in_the_path_is_not_found_and_is_in_no_log_line_under_the_shipped_configuration` goes red when the DELETE handler logs its
path value (`logger.LogWarning("revoke {Id}", id)` in `OrgKeyEndpoints`), and when `appsettings.json` puts `Microsoft.AspNetCore` at
`Information`.

- [ ] **Step 5: Hand back** (the orchestrator commits `feat(keys): a company's key manager revokes a key`)

---

### Task 6: Races, the bound and the creator who leaves

Criteria 10, 12 and 15. Tests only, plus two helpers on `HeldLock`: the checks under the lock are Task 4's and Task 5's code. A test that
goes red here is a bug in that code; fix it there, in this task, and name the fix in the report.

**Files:**
- Modify: `tests/Auth.IntegrationTests/Infrastructure/HeldLock.cs` (two instance methods)
- Create: `tests/Auth.IntegrationTests/OrgKeyRaceTests.cs`
- Create: `tests/Auth.IntegrationTests/OrgKeyLimitTests.cs`
- Create: `tests/Auth.IntegrationTests/OrgKeyCreatorTests.cs`
- May modify, only to fix a red test of this task: `src/Auth.Server/ApiKeys/OrgKeyService.cs`, `src/Auth.Server/ApiKeys/OrgKeyEndpoints.cs`

**Interfaces:**
- Consumes: `OrgKeyTestBase` (Task 3); `POST` and `DELETE /auth/org/keys` (Tasks 4 and 5); `HeldLock.CompanyAsync`,
  `HeldLock.WaitForWaitersAsync`, `HeldLock.DeleteMembershipAsync` (existing).
- Produces: `HeldLock.DeleteCompanyAsync(Guid companyId)`, `HeldLock.SetRolePermissionsAsync(Guid roleId, params string[] permissions)`.

- [ ] **Step 1: Add the two helpers**

`HeldLock.cs`, after `DeleteAccountAsync`:

```csharp
    /// <summary>
    /// Deletes a company in the transaction that holds the lock: its memberships first (a membership's key to its role restricts), then
    /// its roles, then the company; its keys go by cascade. A test company has no invitation.
    /// </summary>
    public async Task DeleteCompanyAsync(Guid companyId)
    {
        await _db.Memberships.Where(m => m.CompanyId == companyId).ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        await _db.CompanyRoles.Where(r => r.CompanyId == companyId).ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        await _db.Companies.Where(c => c.Id == companyId).ExecuteDeleteAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Gives a role these permissions in the transaction that holds the lock.</summary>
    public Task<int> SetRolePermissionsAsync(Guid roleId, params string[] permissions) =>
        _db.CompanyRoles.Where(r => r.Id == roleId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Permissions, permissions), TestContext.Current.CancellationToken);
```

If a foreign key refuses the company's deletion, stop and report the constraint's name.

- [ ] **Step 2: Write the tests**

`tests/Auth.IntegrationTests/OrgKeyRaceTests.cs`:

```csharp
using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Audit;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0021, criterion 10: a change that commits while a creation (or a revocation) waits for the company lock is judged after the lock.
/// The test holds the lock, sends the request, waits until it queues, commits the change with the release, and reads the answer.
/// </summary>
public sealed class OrgKeyRaceTests(PostgresFixture postgres, KeyMaterialFixture keys) : OrgKeyTestBase(postgres, keys)
{
    /// <summary>A company with a <c>*</c> admin, and a member holding <c>keys:manage</c> and <c>reports:read</c>, signed in now.</summary>
    private async Task<(Guid Company, Guid UserId, Guid RoleId, SessionApi.Session Session)> ManagerAsync()
    {
        var (company, _, _) = await AdminAsync();
        var (user, role, session) = await MemberAsync(company, "keys@acme.test", PermissionCatalog.KeysManage, "reports:read");
        return (company, user, role, session);
    }

    private async Task<HttpResponseMessage> SendWhileAsync(Guid company, Func<Task<HttpResponseMessage>> send, Func<HeldLock, Task> change)
    {
        await using var held = await HeldLock.CompanyAsync(Factory, company);
        var pending = send();
        await HeldLock.WaitForWaitersAsync(Factory, 1, pending);
        await change(held);
        await held.ReleaseAsync();
        return await pending;
    }

    private Task<HttpResponseMessage> CreateWhileAsync(Guid company, SessionApi.Session session, Func<HeldLock, Task> change) =>
        SendWhileAsync(company, () => KeysAsync(HttpMethod.Post, KeysPath, session, Body(permissions: ["reports:read"])), change);

    private async Task AssertNothingCreatedAsync()
    {
        Assert.Equal(0, await InDbAsync(db => db.ApiKeys.CountAsync(TestContext.Current.CancellationToken)));
        Assert.Empty(await AuditAsync(AuditKinds.ApiKeyCreated));
    }

    [Fact]
    public async Task The_callers_removal_is_permissions_changed()
    {
        var (company, user, _, session) = await ManagerAsync();

        using var response = await CreateWhileAsync(company, session, held => held.DeleteMembershipAsync(user, company));

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, TenancyErrors.PermissionsChanged);
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task A_role_that_loses_keys_manage_is_permissions_changed()
    {
        var (company, _, role, session) = await ManagerAsync();

        using var response = await CreateWhileAsync(company, session, held => held.SetRolePermissionsAsync(role, "reports:read"));

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, TenancyErrors.PermissionsChanged);
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task A_role_that_loses_a_requested_permission_is_permission_not_held()
    {
        var (company, _, role, session) = await ManagerAsync();

        using var response = await CreateWhileAsync(company, session, held => held.SetRolePermissionsAsync(role, PermissionCatalog.KeysManage));

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, TenancyErrors.PermissionNotHeld);
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task The_companys_deletion_is_not_found()
    {
        var (company, _, _, session) = await ManagerAsync();

        using var response = await CreateWhileAsync(company, session, held => held.DeleteCompanyAsync(company));

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.NotFound, TenancyErrors.NotFound);
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task A_sign_out_of_the_session_is_session_required()
    {
        var (company, _, _, session) = await ManagerAsync();

        using var response = await CreateWhileAsync(company, session, async _ =>
        {
            var logout = SessionApi.Logout(Client, session.RefreshToken);
            Assert.True(await Task.WhenAny(logout, Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken)) == logout,
                "The sign-out waits for the company lock: stop and report.");
            using var done = await logout;
            Assert.True(done.IsSuccessStatusCode, ((int)done.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture));
        });

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Unauthorized, TenancyErrors.SessionRequired);
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task The_end_of_the_window_is_confirmation_required()
    {
        var (company, _, _, session) = await ManagerAsync();

        using var response = await CreateWhileAsync(company, session, _ =>
        {
            Clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));   // the access token lives 10 minutes: still valid
            return Task.CompletedTask;
        });

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Forbidden, TenancyErrors.ConfirmationRequired);
        await AssertNothingCreatedAsync();
    }

    [Fact]
    public async Task The_companys_deletion_while_a_revocation_waits_is_not_found()
    {
        var (company, _, _, session) = await ManagerAsync();
        var id = (await InsertKeysAsync(company, 1, Auth.Server.ApiKeys.ApiKeyCommands.Active))[0];

        using var response = await SendWhileAsync(
            company, () => KeysAsync(HttpMethod.Delete, KeysPath + "/" + id, session), held => held.DeleteCompanyAsync(company));

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.NotFound, TenancyErrors.NotFound);
        Assert.Empty(await AuditAsync(AuditKinds.ApiKeyRevoked));
    }
}
```

`tests/Auth.IntegrationTests/OrgKeyLimitTests.cs`:

```csharp
using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0021, criterion 12: at most 100 active keys per company, counted under the company lock, whoever made them.</summary>
public sealed class OrgKeyLimitTests(PostgresFixture postgres, KeyMaterialFixture keys) : OrgKeyTestBase(postgres, keys)
{
    private Task<int> ActiveAsync(Guid company)
    {
        var now = Clock.GetUtcNow();
        return InDbAsync(db => db.ApiKeys.CountAsync(
            k => k.CompanyId == company && k.RevokedAt == null && k.ExpiresAt > now, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task The_hundred_and_first_active_key_is_refused()
    {
        var (company, adminId, session) = await AdminAsync();
        await InsertKeysAsync(company, 60, ApiKeyCommands.Active);
        await InsertKeysAsync(company, 40, ApiKeyCommands.Active, ApiKey.ViaApi, adminId);
        var before = await WrittenAsync();

        using var response = await KeysAsync(HttpMethod.Post, KeysPath, session, Body());

        await TenancyApi.AssertErrorAsync(response, HttpStatusCode.Conflict, ApiKeyErrors.KeyLimitReached);
        Assert.Equal(before, await WrittenAsync());
    }

    [Fact]
    public async Task Revoked_and_expired_keys_do_not_count()
    {
        var (company, _, session) = await AdminAsync();
        await InsertKeysAsync(company, 99, ApiKeyCommands.Active);
        await InsertKeysAsync(company, 5, ApiKeyCommands.Revoked);
        await InsertKeysAsync(company, 5, ApiKeyCommands.Expired);

        using (var hundredth = await KeysAsync(HttpMethod.Post, KeysPath, session, Body()))
        {
            Assert.Equal(HttpStatusCode.Created, hundredth.StatusCode);
        }

        using var next = await KeysAsync(HttpMethod.Post, KeysPath, session, Body());
        await TenancyApi.AssertErrorAsync(next, HttpStatusCode.Conflict, ApiKeyErrors.KeyLimitReached);
    }

    [Fact]
    public async Task Another_companys_keys_do_not_count()
    {
        var (company, _, session) = await AdminAsync();
        var other = await CreateCompanyAsync("Other");
        await InsertKeysAsync(other, 100, ApiKeyCommands.Active);

        using var response = await KeysAsync(HttpMethod.Post, KeysPath, session, Body());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Two_creations_at_99_give_one_key()
    {
        var (company, _, session) = await AdminAsync();
        await InsertKeysAsync(company, 99, ApiKeyCommands.Active);

        await using var held = await HeldLock.CompanyAsync(Factory, company);
        var first = KeysAsync(HttpMethod.Post, KeysPath, session, Body("first"));
        var second = KeysAsync(HttpMethod.Post, KeysPath, session, Body("second"));
        await HeldLock.WaitForWaitersAsync(Factory, 2, first, second);
        await held.ReleaseAsync();

        using var a = await first;
        using var b = await second;
        Assert.Equal(
            [HttpStatusCode.Created, HttpStatusCode.Conflict],
            new[] { a.StatusCode, b.StatusCode }.Order());
        Assert.Equal(100, await ActiveAsync(company));
    }
}
```

`HttpStatusCode.Created` is 201 and `Conflict` 409, so `Order()` puts them in that order.

`tests/Auth.IntegrationTests/OrgKeyCreatorTests.cs`:

```csharp
using System.Net;
using System.Text.Json;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0021, criterion 15 (Decision 15): a key belongs to the company; its maker leaving or losing a permission changes nothing.</summary>
public sealed class OrgKeyCreatorTests(PostgresFixture postgres, KeyMaterialFixture keys) : OrgKeyTestBase(postgres, keys)
{
    private async Task<(Guid Company, SessionApi.Session Admin, Guid Maker, Guid MakerRole, string Id, string Key)> KeyOfAMemberAsync()
    {
        var (company, _, admin) = await AdminAsync();
        var (maker, role, session) = await MemberAsync(company, "maker@acme.test", PermissionCatalog.KeysManage, "reports:read");
        var created = await CreatedAsync(session, Body(permissions: ["reports:read"]));
        return (company, admin, maker, role, created.GetProperty("id").GetString()!, created.GetProperty("key").GetString()!);
    }

    private async Task AssertStillActiveAsync(string key)
    {
        using var verified = await VerifyKeyAsync(key);
        var body = await JsonAsync(verified);
        Assert.True(body["active"]!.GetValue<bool>());
        Assert.Equal(["reports:read"], body["permissions"]!.AsArray().Select(p => p!.GetValue<string>()));
    }

    private async Task<JsonElement> ItemAsync(SessionApi.Session admin, string id) =>
        (await ListAsync(admin)).GetProperty("keys").EnumerateArray().Single(k => k.GetProperty("id").GetString() == id);

    private async Task AssertRevokedByAnotherManagerAsync(SessionApi.Session admin, string id)
    {
        using var response = await KeysAsync(HttpMethod.Delete, KeysPath + "/" + id, admin);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task The_makers_removal_keeps_the_key()
    {
        var (company, admin, maker, _, id, key) = await KeyOfAMemberAsync();

        await RemoveMembershipAsync(maker, company);

        await AssertStillActiveAsync(key);
        var item = await ItemAsync(admin, id);
        Assert.Equal(JsonValueKind.Null, item.GetProperty("created_by").ValueKind);
        Assert.Equal("api", item.GetProperty("created_via").GetString());
        Assert.Equal(maker, (await RowAsync(id)).CreatedBy);   // the row keeps the id; only a current member is shown
        await AssertRevokedByAnotherManagerAsync(admin, id);
    }

    [Fact]
    public async Task The_makers_role_losing_the_permission_keeps_the_key()
    {
        var (_, admin, maker, role, id, key) = await KeyOfAMemberAsync();

        await SetRolePermissionsAsync(role, PermissionCatalog.KeysManage);

        await AssertStillActiveAsync(key);
        Assert.Equal(maker, (await ItemAsync(admin, id)).GetProperty("created_by").GetProperty("user_id").GetGuid());   // still a member
        await AssertRevokedByAnotherManagerAsync(admin, id);
    }

    [Fact]
    public async Task The_makers_account_deletion_keeps_the_key()
    {
        var (_, admin, maker, _, id, key) = await KeyOfAMemberAsync();

        await InDbAsync(db => db.Users.Where(u => u.Id == maker).ExecuteDeleteAsync(TestContext.Current.CancellationToken));

        await AssertStillActiveAsync(key);
        Assert.Null((await RowAsync(id)).CreatedBy);
        var item = await ItemAsync(admin, id);
        Assert.Equal(JsonValueKind.Null, item.GetProperty("created_by").ValueKind);
        Assert.Equal("api", item.GetProperty("created_via").GetString());
        await AssertRevokedByAnotherManagerAsync(admin, id);
    }
}
```

- [ ] **Step 3: Run them**

Run: build; `--filter-class "*OrgKeyRaceTests"`, `"*OrgKeyLimitTests"`, `"*OrgKeyCreatorTests"`.
Expected: all green on the code of Tasks 4 and 5. If one is red, the cause is in that code: fix it there, keep the test as written, and
name the fix in the report. If `A_sign_out_of_the_session_is_session_required` fails with its "waits for the company lock" message, stop
and report: the spec's criterion 10 then needs the owner.

Teeth: in `OrgKeyService.CreateAsync`, remove the `DeviceSessions.ReadAsync` block: `A_sign_out...` and `The_end_of_the_window...` go
red; replace `member.Holds` with the claims of `caller.Tenant`: `A_role_that_loses_a_requested_permission...` goes red; move the count
before `guard.EnterAsync` (out of the lock): `Two_creations_at_99_give_one_key` goes red (run it five times, it races); drop the
`k.ExpiresAt > clockNow` term: `Revoked_and_expired_keys_do_not_count` goes red. Undo each.

- [ ] **Step 4: Hand back** (the orchestrator commits `test(keys): races, the bound and the maker who leaves`)

---

### Task 7: The surface — off, access, contract, audit and logs

Criteria 1, 4, 6, 14 and 16. Tests only: every behavior here is code of Tasks 1 to 5 or of 0.5.0. A red test is a bug in that code; fix it
there, in this task, and name the fix in the report. `ApiKeyReachTests` (criterion 14) is run, not changed.

**Files:**
- Create: `tests/Auth.IntegrationTests/OrgKeysFeatureOffTests.cs`
- Create: `tests/Auth.IntegrationTests/OrgKeyAccessTests.cs`
- Create: `tests/Auth.IntegrationTests/OrgKeyContractTests.cs`
- Modify: `tests/Auth.IntegrationTests/ApiKeyAuditTests.cs` (base class `OrgKeyTestBase`; one test added)
- Modify: `tests/Auth.IntegrationTests/ApiKeyLogTests.cs` (one test added; the base class is `OrgKeyTestBase` since Task 5)
- May modify, only to fix a red test of this task: the files of Tasks 1 to 5

**Interfaces:**
- Consumes: `OrgKeyTestBase` (Task 3); `OrgKeyCreateTests.RefusedBodies` (Task 4); `ResponseFingerprint.OfAsync` and `Fingerprint`
  (0.5.0); `RateLimitSettings`, `RatePolicy` (spec 0008).
- Produces: nothing new for later tasks.

- [ ] **Step 1: Write the tests**

`tests/Auth.IntegrationTests/OrgKeysFeatureOffTests.cs`:

```csharp
using System.Net.Http.Headers;
using System.Text;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Tenancy;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0021, criterion 1: with keys off (the default manifest), the paths of the key manager answer as any unknown path of the company
/// API, with and without a valid token, and nothing names <c>keys:manage</c>.
/// </summary>
public sealed class OrgKeysFeatureOffTests(PostgresFixture postgres, KeyMaterialFixture keys) : TenancyTestBase(postgres, keys)
{
    private const string Unmapped = "/auth/org/no-such-path";

    private static readonly string[] Methods = ["GET", "HEAD", "POST", "PUT", "PATCH", "DELETE", "OPTIONS"];

    private async Task<HttpResponseMessage> SendAsync(string method, string path, string? token)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (method is "POST" or "PUT" or "PATCH")
        {
            request.Content = new StringContent("""{"label":"a","permissions":["reports:read"],"days":7}""", Encoding.UTF8, "application/json");
        }

        return await Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Every_method_on_both_paths_answers_as_an_unknown_path()
    {
        var (_, _, token) = await CompanyWithAdminAsync();

        foreach (var path in new[] { "/auth/org/keys", "/auth/org/keys/abcdefghijklmnop" })
        {
            foreach (var method in Methods)
            {
                foreach (var bearer in new[] { null, token })
                {
                    using var keysAnswer = await SendAsync(method, path, bearer);
                    using var unknown = await SendAsync(method, Unmapped, bearer);

                    Assert.Equal(await ResponseFingerprint.OfAsync(unknown), await ResponseFingerprint.OfAsync(keysAnswer));
                }
            }
        }
    }

    [Fact]
    public async Task Nothing_names_keys_manage()
    {
        var (_, _, token) = await CompanyWithAdminAsync();

        using var roles = await TenancyApi.Get(Client, "/auth/org/roles", token);
        var catalog = (await TenancyApi.ReadOkAsync(roles)).GetProperty("catalog");
        using var me = await TenancyApi.Get(Client, "/auth/me", token);
        var permissions = (await TenancyApi.ReadOkAsync(me)).GetProperty("permissions");
        var document = await Client.GetStringAsync("/auth/openapi/v1.json", TestContext.Current.CancellationToken);

        Assert.DoesNotContain(PermissionCatalog.KeysManage, catalog.EnumerateArray().Select(c => c.ValueKind == System.Text.Json.JsonValueKind.String
            ? c.GetString() : c.GetProperty("name").GetString()));
        Assert.DoesNotContain(PermissionCatalog.KeysManage, permissions.EnumerateArray().Select(p => p.GetString()));
        Assert.DoesNotContain(PermissionCatalog.KeysManage, document, StringComparison.Ordinal);
        Assert.DoesNotContain("org/keys", document, StringComparison.Ordinal);
    }
}
```

`catalog` items: Task 1's `KeysPermissionTests` reads them; use the same read (a string, or an object with `name`) and drop the other branch.
`TenancyApi.Get(client, path, token)` sends `GET` with the bearer; if its parameter order differs, follow it.

`tests/Auth.IntegrationTests/OrgKeyAccessTests.cs`:

```csharp
using System.Net;
using System.Net.Http.Headers;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.RateLimiting;
using Auth.Server.Tenancy;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0021, criterion 6: the permission check of the company API on the three endpoints, before anything else (a malformed id
/// included), and the per-address <c>general</c> policy. The host's General permit is 30, more than any other test here sends.
/// </summary>
public sealed class OrgKeyAccessTests : OrgKeyTestBase
{
    private const int GeneralLimit = 30;

    public OrgKeyAccessTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        Factory.WithSetting(RateLimitSettings.EnabledKey, "true")
            .WithSetting(RateLimitSettings.PermitKey(RatePolicy.General), GeneralLimit.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>The three endpoints, the revocation with a well-formed id and with a malformed one.</summary>
    private static readonly (HttpMethod Method, string Path)[] Endpoints =
    [
        (HttpMethod.Get, KeysPath),
        (HttpMethod.Post, KeysPath),
        (HttpMethod.Delete, KeysPath + "/abcdefghijklmnop"),
        (HttpMethod.Delete, KeysPath + "/not-an-id"),
    ];

    private async Task AssertEveryEndpointAsync(SessionApi.Session session, HttpStatusCode status, string code)
    {
        foreach (var (method, path) in Endpoints)
        {
            using var response = await KeysAsync(method, path, session, method == HttpMethod.Post ? Body() : null);
            await TenancyApi.AssertErrorAsync(response, status, code);
        }
    }

    [Fact]
    public async Task Without_a_token_and_with_a_key_it_is_401()
    {
        var (company, _, _) = await AdminAsync();
        var key = await CreateKeyAsync(company);

        foreach (var (method, path) in Endpoints)
        {
            foreach (var bearer in new[] { null, key.Key })
            {
                using var request = new HttpRequestMessage(method, path);
                if (bearer is not null)
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
                }

                using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);
                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            }
        }
    }

    [Fact]
    public async Task A_personal_space_is_forbidden()
    {
        await CreatePrivateAccountAsync("solo@private.test");
        var session = await SessionApi.LoginAsync(Client, "solo@private.test", UserPassword);

        await AssertEveryEndpointAsync(session, HttpStatusCode.Forbidden, TenancyErrors.Forbidden);
    }

    [Fact]
    public async Task A_member_without_keys_manage_is_forbidden_even_for_a_malformed_id()
    {
        var company = await CreateCompanyAsync();
        var (_, _, session) = await MemberAsync(company, "reader@acme.test", "reports:read", "roles:manage");

        await AssertEveryEndpointAsync(session, HttpStatusCode.Forbidden, TenancyErrors.Forbidden);
    }

    [Fact]
    public async Task A_token_that_claims_keys_manage_the_role_lost_is_permissions_changed()
    {
        var company = await CreateCompanyAsync();
        var (_, role, session) = await MemberAsync(company, "keys@acme.test", PermissionCatalog.KeysManage, "reports:read");
        await SetRolePermissionsAsync(role, "reports:read");

        await AssertEveryEndpointAsync(session, HttpStatusCode.Forbidden, TenancyErrors.PermissionsChanged);
    }

    [Fact]
    public async Task Over_the_general_limit_it_is_429_with_retry_after()
    {
        var (_, _, session) = await AdminAsync();

        HttpResponseMessage? limited = null;
        for (var i = 0; i <= GeneralLimit && limited is null; i++)
        {
            var response = await KeysAsync(HttpMethod.Get, KeysPath, session);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                limited = response;
            }
            else
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                response.Dispose();
            }
        }

        Assert.NotNull(limited);
        using (limited)
        {
            await TenancyApi.AssertErrorAsync(limited, HttpStatusCode.TooManyRequests, TenancyErrors.TooManyRequests);
            Assert.NotNull(limited.Headers.RetryAfter);
        }
    }
}
```

`CreatePrivateAccountAsync(email)` gives the account the password `UserPassword`; if it gives none, sign the account in the way
`AccountDeletionEndpointTests.PrivateAsync` does and follow it. If `AssertErrorAsync` disposes or reads the body twice, read it once.

`tests/Auth.IntegrationTests/OrgKeyContractTests.cs`:

```csharp
using System.Net;
using System.Text;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Auth.Server.Tenancy;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0021, criterion 4: the endpoints work while the verifier secret is unusable (<c>/auth/health</c> says <c>Degraded</c>); every answer
/// is marked <c>no-store</c>; the body limits of spec 0008. The whole class runs with a verifier secret that is too short.
/// </summary>
public sealed class OrgKeyContractTests(PostgresFixture postgres, KeyMaterialFixture keys)
    : OrgKeyTestBase(postgres, keys, verifierSecret: "too-short")
{
    private static void AssertNoStore(HttpResponseMessage response)
    {
        Assert.True(response.Headers.CacheControl?.NoStore, $"{(int)response.StatusCode} without Cache-Control: no-store");
        Assert.Contains("no-cache", response.Headers.Pragma.Select(p => p.Name));
    }

    [Fact]
    public async Task The_three_endpoints_work_while_health_is_degraded()
    {
        Assert.Equal("Degraded", await Client.GetStringAsync("/auth/health", TestContext.Current.CancellationToken));
        var (_, _, session) = await AdminAsync();

        using (var created = await KeysAsync(HttpMethod.Post, KeysPath, session, Body()))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            AssertNoStore(created);
        }

        using (var listed = await KeysAsync(HttpMethod.Get, KeysPath, session))
        {
            Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
            AssertNoStore(listed);
        }

        var id = (await ListAsync(session)).GetProperty("keys")[0].GetProperty("id").GetString()!;
        using var revoked = await KeysAsync(HttpMethod.Delete, KeysPath + "/" + id, session);
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);
        AssertNoStore(revoked);
    }

    [Fact]
    public async Task Every_error_is_marked_no_store()
    {
        var (company, _, session) = await AdminAsync();
        var (_, _, reader) = await MemberAsync(company, "reader@acme.test", "reports:read");
        List<HttpResponseMessage> answers =
        [
            await Client.GetAsync(KeysPath, TestContext.Current.CancellationToken),                                  // 401, no token
            await KeysRawAsync(HttpMethod.Post, KeysPath, session, "[]"),                                             // 400 invalid_request
            await KeysAsync(HttpMethod.Post, KeysPath, session, Body("")),                                            // 400 invalid_label
            await KeysAsync(HttpMethod.Post, KeysPath, session with { RefreshToken = null! }, Body()),                // 401 session_required
            await KeysAsync(HttpMethod.Get, KeysPath, reader),                                                        // 403 forbidden
            await KeysAsync(HttpMethod.Delete, KeysPath + "/abcdefghijklmnop", session),                              // 404 not_found
            await KeysRawAsync(HttpMethod.Post, KeysPath, session, "{}", "application/json; charset=utf-16"),         // 415
        ];
        await InsertKeysAsync(company, OrgKeyService.ActiveLimit, ApiKeyCommands.Active);
        answers.Add(await KeysAsync(HttpMethod.Post, KeysPath, session, Body()));                                     // 409 key_limit_reached
        Clock.Advance(TimeSpan.FromMinutes(6));
        answers.Add(await KeysAsync(HttpMethod.Post, KeysPath, session, Body()));                                     // 403 confirmation_required

        Assert.Equal(
            [401, 400, 400, 401, 403, 404, 415, 409, 403],
            answers.Select(a => (int)a.StatusCode));
        foreach (var answer in answers)
        {
            AssertNoStore(answer);
            answer.Dispose();
        }
    }

    [Fact]
    public async Task A_body_over_8_KiB_is_invalid_request_and_another_charset_is_415()
    {
        var (_, _, session) = await AdminAsync();
        var before = await WrittenAsync();

        using var large = await KeysAsync(HttpMethod.Post, KeysPath, session, Body(new string('x', 9000)));
        await TenancyApi.AssertErrorAsync(large, HttpStatusCode.BadRequest, TenancyErrors.InvalidRequest);   // not invalid_label: the size is judged first
        using var utf16 = await KeysRawAsync(
            HttpMethod.Post, KeysPath, session, """{"label":"a","permissions":["reports:read"],"days":7}""", "application/json; charset=utf-16");
        await TenancyApi.AssertErrorAsync(utf16, HttpStatusCode.UnsupportedMediaType, TenancyErrors.UnsupportedMediaType);

        Assert.Equal(before, await WrittenAsync());
    }
}
```

If the `401` of OpenIddict (no token) carries no `no-store`, stop and report: `SecurityHeaders` marks every response that is not
cacheable, and the spec relies on it.

`tests/Auth.IntegrationTests/ApiKeyAuditTests.cs`: change the base class from `ApiKeyTestBase` to `OrgKeyTestBase` (same constructor
arguments) and add:

```csharp
    [Fact]
    public async Task The_flows_of_the_key_manager_leave_no_secret_in_any_row()   // spec 0021, criterion 16
    {
        var (_, _, session) = await AdminAsync();
        var created = await CreatedAsync(session);
        var id = created.GetProperty("id").GetString()!;
        var key = created.GetProperty("key").GetString()!;
        (await KeysAsync(HttpMethod.Get, KeysPath, session)).Dispose();
        foreach (var (body, _) in OrgKeyCreateTests.RefusedBodies)
        {
            (await KeysRawAsync(HttpMethod.Post, KeysPath, session, body)).Dispose();
        }

        (await KeysAsync(HttpMethod.Delete, KeysPath + "/" + key, session)).Dispose();   // the whole key in the path: 404
        (await KeysAsync(HttpMethod.Delete, KeysPath + "/" + id, session)).Dispose();
        (await KeysAsync(HttpMethod.Delete, KeysPath + "/" + id, session)).Dispose();

        Assert.Single(await AuditAsync(AuditKinds.ApiKeyCreated));
        Assert.Single(await AuditAsync(AuditKinds.ApiKeyRevoked));
        await AssertNoSecretsAsync(SecretsOf(key));
    }
```

`tests/Auth.IntegrationTests/ApiKeyLogTests.cs`, add (every category is at Trace in this class):

```csharp
    [Fact]
    public async Task No_log_line_of_the_key_managers_flows_holds_a_key()   // spec 0021, criterion 16
    {
        var (_, _, session) = await AdminAsync();
        var created = await CreatedAsync(session);
        var id = created.GetProperty("id").GetString()!;
        var key = created.GetProperty("key").GetString()!;
        (await KeysAsync(HttpMethod.Get, KeysPath, session)).Dispose();
        foreach (var (body, _) in OrgKeyCreateTests.RefusedBodies)
        {
            (await KeysRawAsync(HttpMethod.Post, KeysPath, session, body)).Dispose();
        }

        (await KeysAsync(HttpMethod.Delete, KeysPath + "/" + id, session)).Dispose();

        Assert.Contains(Logs.Entries, e => e.Level <= LogLevel.Debug);   // the capture reached below Information
        Assert.DoesNotContain(key[26..], Logs.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(key, Logs.Text, StringComparison.Ordinal);
    }
```

The whole key pasted into the path is the other test of this class (Task 5): ASP.NET Core logs it at Trace, by design (Decision 17).

- [ ] **Step 2: Run them**

Run: build; `--filter-class "*OrgKeysFeatureOffTests"`, `"*OrgKeyAccessTests"`, `"*OrgKeyContractTests"`, `"*ApiKeyAuditTests"`,
`"*ApiKeyLogTests"`, `"*ApiKeyReachTests"`, `"*ApiKeyFeatureOffTests"`, `"*OpenApiHardeningTests"`.
Expected: all green. `ApiKeyReachTests` runs unchanged and covers the three new routes (criterion 14).

Teeth: in `OrgKeyEndpoints.RevokeAsync`, move `IsKeyId` before `CompanyAccess.AuthorizeAsync`:
`A_member_without_keys_manage_is_forbidden_even_for_a_malformed_id` goes red; in `Program.cs`, map `MapOrgKeyApi` outside the `if`:
`Every_method_on_both_paths_answers_as_an_unknown_path` goes red. Undo each.

- [ ] **Step 3: Hand back** (the orchestrator commits `test(keys): the surface of the key manager's endpoints`)

---

### Task 8: The sample's "API keys" screen

Criterion 17. The sample frontend `samples/notes-web` (Angular 21, signals, vitest through `ng test`). Every file of the sample is CRLF;
keep it so. Texts are plain printable ASCII (`texts.spec.ts` checks it).

**Files:**
- Create: `samples/notes-web/src/app/pages/keys.ts`
- Create: `samples/notes-web/src/app/pages/keys.spec.ts`
- Modify: `samples/notes-web/src/app/texts.ts` (`notes.keys`; a new `keys` section after `team`)
- Modify: `samples/notes-web/src/app/pages/provider-buttons.ts:12,14` (the target `confirm_keys`)
- Modify: `samples/notes-web/src/app/pages/provider-buttons.spec.ts:169` (the loop over the targets)
- Modify: `samples/notes-web/src/app/pages/confirm-dialog.ts` (an input `target`)
- Modify: `samples/notes-web/src/app/pages/provider-return.ts` (the `confirm_keys` branch)
- Modify: `samples/notes-web/src/app/pages/provider-return.settings.spec.ts` (a `keys` route; four tests)
- Modify: `samples/notes-web/src/app/pages/notes.ts` (the link)
- Modify: `samples/notes-web/src/app/pages/notes.account.spec.ts` (three tests)
- Modify: `samples/notes-web/src/app/app.routes.ts`, `samples/notes-web/src/app/app.routes.spec.ts`

**Interfaces:**
- Consumes: the three endpoints of Tasks 3 to 5 (`GET /auth/org/keys` answers `{"keys":[...],"max_lifetime_days":n,"active_limit":n}`,
  each key `{"id","label","permissions","state","created_at","expires_at","revoked_at","created_via","created_by":{"user_id","email"}|null}`;
  `POST` answers `201 {"id","key","label","permissions","created_at","expires_at"}`; `DELETE` answers `204`). The `/auth/org` prefix
  already gets the access token (`TOKEN_PATH_PREFIXES`), and the refresh cookie goes with every `/auth/` call by itself.
- Produces: `KeysPage` at `/keys`; the `data-testid`s Task 9's Playwright spec uses: `keys-link`, `keys-title`, `keys-forbidden`, `key`,
  `key-label`, `key-state`, `key-maker`, `revoke`, `revoke-confirm`, `revoke-cancel`, `key-form`, `key-label-input`, `key-permission`,
  `key-days`, `key-create`, `key-error`, `key-limit`, `key-panel`, `new-key`, `key-copy`, `key-done`, `confirm-dialog` (spec 0012's).

- [ ] **Step 1: Write the failing specs**

`samples/notes-web/src/app/pages/keys.spec.ts`:

```ts
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { AuthService, Me } from '../auth/auth.service';
import { adminMe, clickOn, has, pageText, privateMe, settle, signedInAs, typeInto, withWindow } from '../../testing/helpers';
import { KeysPage } from './keys';

const status = (code: number) => ({ status: code, statusText: String(code) });
// A made-up key of the right shape, joined at run time: no file holds a whole key (the secret scan's rule, spec 0020).
const SECRET = '0123456789abcdefghijklmnopqrstuvwxyzABCDEFG';
const KEY = ['authcore', 'abcdefghijklmnop', SECRET].join('_');
const keeper: Me = { ...adminMe, permissions: [...adminMe.permissions, 'keys:manage', 'members:manage'] };
const open5: Me = withWindow(keeper, new Date(Date.now() + 5 * 60 * 1000));
const former = '66666666-6666-6666-6666-666666666666';

const key = (over: Record<string, unknown>) => ({
  id: 'aaaaaaaaaaaaaaaa',
  label: 'eval bot',
  permissions: ['notes:read'],
  state: 'active',
  created_at: '2026-12-01T10:00:00Z',
  expires_at: '2026-12-31T10:00:00Z',
  revoked_at: null,
  created_via: 'api',
  created_by: { user_id: adminMe.sub, email: adminMe.email },
  ...over,
});

const list = (keys: object[] = [], max = 90, limit = 100) => ({ keys, max_lifetime_days: max, active_limit: limit });

const listOfFour = list([
  key({ id: 'rrrrrrrrrrrrrrrr', label: 'old bot', state: 'revoked', revoked_at: '2026-12-02T10:00:00Z', created_at: '2026-12-03T10:00:00Z' }),
  key({ id: 'aaaaaaaaaaaaaaaa', label: 'mine' }),
  key({ id: 'bbbbbbbbbbbbbbbb', label: 'theirs', created_by: { user_id: former, email: 'ola@example.test' } }),
  key({ id: 'cccccccccccccccc', label: 'gone', created_by: null }),
  key({ id: 'dddddddddddddddd', label: 'cli', created_via: 'cli', created_by: null, state: 'expired' }),
]);

async function open(me: Me = keeper, keys: object = list()) {
  TestBed.configureTestingModule({
    providers: [provideRouter([{ path: 'keys', component: KeysPage }]), provideHttpClient(), provideHttpClientTesting()],
  });
  const ctrl = TestBed.inject(HttpTestingController);
  await signedInAs(TestBed.inject(AuthService), ctrl, me);
  const fixture = TestBed.createComponent(KeysPage);
  fixture.detectChanges();
  if (me.permissions.includes('keys:manage') && me.org_kind === 'organization') {
    ctrl.expectOne('/auth/org/keys').flush(keys);
  }
  await settle(fixture);
  fixture.detectChanges();
  return { fixture, ctrl, root: fixture.nativeElement as HTMLElement };
}

type Opened = Awaited<ReturnType<typeof open>>;

function rows(opened: Opened): string[] {
  return Array.from(opened.root.querySelectorAll<HTMLElement>('[data-testid="key"]')).map((row) => row.dataset['id'] ?? '');
}

function fill(opened: Opened, label = 'eval bot', days = '7'): void {
  typeInto(opened.fixture, '[data-testid="key-label-input"]', label);
  typeInto(opened.fixture, '[data-testid="key-days"]', days);
  const box = opened.root.querySelector<HTMLInputElement>('[data-testid="key-permission"][value="notes:read"]')!;
  box.click();
  opened.fixture.detectChanges();
}

/** "Create": the screen reads GET /auth/me first (Decision 16). */
async function create(opened: Opened, me: Me = open5): Promise<void> {
  clickOn(opened.fixture, '[data-testid="key-create"]');
  await settle(opened.fixture);
  opened.ctrl.expectOne('/auth/me').flush(me);
  await settle(opened.fixture);
  opened.fixture.detectChanges();
}

async function answer(opened: Opened, body: unknown, code: number): Promise<void> {
  const request = opened.ctrl.expectOne((r) => r.url === '/auth/org/keys' && r.method === 'POST');
  request.flush(body, status(code));
  await settle(opened.fixture);
  opened.fixture.detectChanges();
}

function everywhereButThePage(): string {
  return [
    JSON.stringify({ ...sessionStorage }),
    JSON.stringify({ ...localStorage }),
    document.cookie,
    window.location.href,
    JSON.stringify(history.state ?? null),
    JSON.stringify(TestBed.inject(Router).currentNavigation()?.extras.state ?? null),
    TestBed.inject(Router).url,
  ].join(' ');
}

describe('KeysPage (spec 0021)', () => {
  afterEach(() => {
    sessionStorage.clear();
    localStorage.clear();
  });

  it('a member without keys:manage sees one sentence and nothing else, and nothing is read', async () => {
    const { fixture, ctrl } = await open({ ...adminMe });
    expect(pageText(fixture)).toContain("You cannot manage this company's API keys.");
    expect(has(fixture, '[data-testid="key-form"]')).toBe(false);
    expect(has(fixture, '[data-testid="keys"]')).toBe(false);
    ctrl.expectNone('/auth/org/keys');
  });

  it('a personal space is not a company: the same sentence, even with the permission listed', async () => {
    const { fixture, ctrl } = await open({ ...privateMe, permissions: [...privateMe.permissions, 'keys:manage'] });
    expect(has(fixture, '[data-testid="keys-forbidden"]')).toBe(true);
    ctrl.expectNone('/auth/org/keys');
  });

  it('lists active keys first, each with its label, id, permissions, state, dates and who made it', async () => {
    const opened = await open(keeper, listOfFour);
    expect(rows(opened)).toEqual(['aaaaaaaaaaaaaaaa', 'bbbbbbbbbbbbbbbb', 'cccccccccccccccc', 'rrrrrrrrrrrrrrrr', 'dddddddddddddddd']);
    const text = (id: string) => opened.root.querySelector<HTMLElement>(`[data-testid="key"][data-id="${id}"]`)!.textContent ?? '';
    expect(text('aaaaaaaaaaaaaaaa')).toContain('mine');
    expect(text('aaaaaaaaaaaaaaaa')).toContain('notes:read');
    expect(text('aaaaaaaaaaaaaaaa')).toContain('Active');
    expect(text('aaaaaaaaaaaaaaaa')).toContain('Expires 2026-12-31');
    expect(text('aaaaaaaaaaaaaaaa')).toContain('Created 2026-12-01');
    expect(text('aaaaaaaaaaaaaaaa')).toContain('Made by You');
    expect(text('bbbbbbbbbbbbbbbb')).toContain('Made by ola@example.test');
    expect(text('cccccccccccccccc')).toContain('Made by A former member');
    expect(text('dddddddddddddddd')).toContain('Made by The operator');
    expect(text('dddddddddddddddd')).toContain('Expired');
    expect(text('rrrrrrrrrrrrrrrr')).toContain('Revoked');
  });

  it('only an active key has "Revoke"', async () => {
    const opened = await open(keeper, listOfFour);
    const revocable = Array.from(opened.root.querySelectorAll<HTMLElement>('[data-testid="revoke"]')).map((b) => b.dataset['id']);
    expect(revocable).toEqual(['aaaaaaaaaaaaaaaa', 'bbbbbbbbbbbbbbbb', 'cccccccccccccccc']);
  });

  it('"Revoke" asks inline first; "Cancel" sends nothing', async () => {
    const opened = await open(keeper, list([key({})]));
    clickOn(opened.fixture, '[data-testid="revoke"]');
    opened.fixture.detectChanges();
    expect(pageText(opened.fixture)).toContain('Programs that use this key stop working within 30 seconds.');
    clickOn(opened.fixture, '[data-testid="revoke-cancel"]');
    opened.fixture.detectChanges();
    expect(pageText(opened.fixture)).not.toContain('stop working within 30 seconds');
    opened.ctrl.expectNone((r) => r.method === 'DELETE');
  });

  it.each([204, 404])('a revocation answered %s reads the list again', async (code) => {
    const opened = await open(keeper, list([key({})]));
    clickOn(opened.fixture, '[data-testid="revoke"]');
    opened.fixture.detectChanges();
    clickOn(opened.fixture, '[data-testid="revoke-confirm"]');
    opened.fixture.detectChanges();
    expect(has(opened.fixture, '[data-testid="revoke-confirm"][disabled]')).toBe(true);
    const request = opened.ctrl.expectOne('/auth/org/keys/aaaaaaaaaaaaaaaa');
    expect(request.request.method).toBe('DELETE');
    request.flush(code === 204 ? null : { error: 'not_found' }, status(code));
    await settle(opened.fixture);
    opened.ctrl.expectOne('/auth/org/keys').flush(list([key({ state: 'revoked', revoked_at: '2026-12-06T10:00:00Z' })]));
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    expect(pageText(opened.fixture)).toContain('Revoked');
    expect(has(opened.fixture, '[data-testid="key-error"]')).toBe(false);
  });

  it('the form offers the product permissions the member holds, and 30 days, or the maximum when it is lower', async () => {
    const opened = await open({ ...keeper, permissions: [...keeper.permissions, 'roles:manage', 'org:delete', 'org:manage'] }, list([], 14));
    const boxes = Array.from(opened.root.querySelectorAll<HTMLInputElement>('[data-testid="key-permission"]')).map((b) => b.value);
    expect(boxes).toEqual(['notes:read', 'notes:write']);
    expect(opened.root.querySelector<HTMLInputElement>('[data-testid="key-days"]')!.value).toBe('14');
    expect(pageText(opened.fixture)).toContain('A key can do only what you can do.');
  });

  it('a company at its bound sees the sentence instead of the form', async () => {
    const opened = await open(keeper, list([key({}), key({ id: 'bbbbbbbbbbbbbbbb' })], 90, 2));
    expect(has(opened.fixture, '[data-testid="key-form"]')).toBe(false);
    expect(pageText(opened.fixture)).toContain('This company has the most active keys it may have. Revoke one first.');
  });

  it('with the window open, "Create" sends the label, the permissions and the days, and shows the key once', async () => {
    const opened = await open();
    fill(opened);
    await create(opened);
    const request = opened.ctrl.expectOne((r) => r.url === '/auth/org/keys' && r.method === 'POST');
    expect(request.request.body).toEqual({ label: 'eval bot', permissions: ['notes:read'], days: 7 });
    expect(has(opened.fixture, '[data-testid="key-create"][disabled]')).toBe(true);
    request.flush({ id: 'aaaaaaaaaaaaaaaa', key: KEY, label: 'eval bot', permissions: ['notes:read'] }, status(201));
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    expect(pageText(opened.fixture)).toContain('Copy this key now. You will not see it again.');
    const field = opened.root.querySelector<HTMLInputElement>('[data-testid="new-key"]')!;
    expect(field.value).toBe(KEY);
    expect(field.readOnly).toBe(true);
    expect(everywhereButThePage()).not.toContain(KEY);
    expect(everywhereButThePage()).not.toContain(SECRET);
  });

  it('"Done" drops the key and reads the list again', async () => {
    const opened = await open();
    fill(opened);
    await create(opened);
    await answer(opened, { id: 'aaaaaaaaaaaaaaaa', key: KEY, label: 'eval bot', permissions: ['notes:read'] }, 201);
    clickOn(opened.fixture, '[data-testid="key-done"]');
    await settle(opened.fixture);
    opened.ctrl.expectOne('/auth/org/keys').flush(list([key({})]));
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    expect(has(opened.fixture, '[data-testid="key-panel"]')).toBe(false);
    expect(opened.fixture.nativeElement.innerHTML).not.toContain(KEY);
  });

  it('"Copy" writes the key to the clipboard only', async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true });
    const opened = await open();
    fill(opened);
    await create(opened);
    await answer(opened, { id: 'aaaaaaaaaaaaaaaa', key: KEY, label: 'eval bot', permissions: ['notes:read'] }, 201);
    clickOn(opened.fixture, '[data-testid="key-copy"]');
    await settle(opened.fixture);
    expect(writeText).toHaveBeenCalledWith(KEY);
    expect(everywhereButThePage()).not.toContain(KEY);
  });

  it.each([
    ['confirmed_until is null', withWindow(keeper, null)],
    ['confirmed_until is past', withWindow(keeper, new Date(Date.now() - 1000))],
  ])('%s: the dialog opens and nothing is sent; a password confirmation sends the creation at once', async (_, me) => {
    const opened = await open();
    fill(opened);
    await create(opened, me);
    expect(has(opened.fixture, '[data-testid="confirm-dialog"]')).toBe(true);
    opened.ctrl.expectNone((r) => r.url === '/auth/org/keys' && r.method === 'POST');
    opened.ctrl.match('/auth/options').forEach((r) => r.flush({ signup: 'invite-only', private_signup: 'off', providers: [], org_creation: 'off' }));
    typeInto(opened.fixture, '#confirm-password', 'Correct-horse-1');
    clickOn(opened.fixture, '[data-testid="confirm-submit"]');
    await settle(opened.fixture);
    opened.ctrl.expectOne('/auth/account/confirm').flush(null, status(204));
    await settle(opened.fixture);
    opened.ctrl.match('/auth/me').forEach((r) => r.flush(open5));
    await settle(opened.fixture);
    const request = opened.ctrl.expectOne((r) => r.url === '/auth/org/keys' && r.method === 'POST');
    expect(request.request.body).toEqual({ label: 'eval bot', permissions: ['notes:read'], days: 7 });
  });

  it('403 confirmation_required opens the dialog too', async () => {
    const opened = await open();
    fill(opened);
    await create(opened);
    await answer(opened, { error: 'confirmation_required' }, 403);
    opened.ctrl.match('/auth/options').forEach((r) => r.flush({ signup: 'invite-only', private_signup: 'off', providers: [], org_creation: 'off' }));
    opened.fixture.detectChanges();
    expect(has(opened.fixture, '[data-testid="confirm-dialog"]')).toBe(true);
  });

  it('the dialog of this screen arms the target confirm_keys for a provider confirmation', async () => {
    const providerKeeper: Me = { ...keeper, has_password: false, linked_providers: ['github'] };
    const opened = await open(providerKeeper);
    fill(opened);
    await create(opened, withWindow(providerKeeper, null));
    opened.ctrl.expectOne('/auth/options').flush({ signup: 'invite-only', private_signup: 'off', providers: ['github'], org_creation: 'off' });
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    const link = opened.root.querySelector<HTMLAnchorElement>('[data-testid="provider-github"]')!;
    link.addEventListener('click', (event) => event.preventDefault());
    link.click();
    expect(sessionStorage.getItem('notes-web.reauth')).toMatch(/^confirm_keys:\d+$/);
    expect(everywhereButThePage()).not.toContain('eval bot');
  });

  it.each([
    ['invalid_label', 400, 'Give the key a name of 1 to 100 characters, with no space at the start or the end.'],
    ['invalid_permissions', 400, 'Choose at least one permission.'],
    ['invalid_lifetime', 400, 'Choose a lifetime from 1 to 90 days.'],
    ['key_limit_reached', 409, 'This company has the most active keys it may have. Revoke one first.'],
  ] as const)('%s: its sentence', async (code, httpStatus, sentence) => {
    const opened = await open();
    fill(opened);
    await create(opened);
    await answer(opened, { error: code }, httpStatus);
    opened.ctrl.match('/auth/org/keys').forEach((r) => r.flush(list()));
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    expect(pageText(opened.fixture)).toContain(sentence);
    expect(has(opened.fixture, '[data-testid="key-create"][disabled]')).toBe(false);
  });

  it('permission_not_held: its sentence, and the person is read again', async () => {
    const opened = await open();
    fill(opened);
    await create(opened);
    await answer(opened, { error: 'permission_not_held' }, 403);
    opened.ctrl.expectOne('/auth/me').flush(open5);
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    expect(pageText(opened.fixture)).toContain('You can only give a key permissions you have yourself.');
  });

  it.each(['permissions_changed', 'forbidden', 'not_found'])('%s: the person is read again; without keys:manage the screen says so', async (code) => {
    const opened = await open();
    fill(opened);
    await create(opened);
    await answer(opened, { error: code }, code === 'not_found' ? 404 : 403);
    opened.ctrl.expectOne('/auth/me').flush({ ...adminMe });
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    expect(has(opened.fixture, '[data-testid="keys-forbidden"]')).toBe(true);
  });

  it('401 session_required and 429 add no sentence of the screen (the interceptor handles both)', async () => {
    for (const [code, httpStatus] of [['session_required', 401], ['too_many_requests', 429]] as const) {
      TestBed.resetTestingModule();
      const opened = await open();
      fill(opened);
      await create(opened);
      await answer(opened, { error: code }, httpStatus);
      expect(has(opened.fixture, '[data-testid="key-error"]')).toBe(false);
      expect(has(opened.fixture, '[data-testid="key-create"][disabled]')).toBe(false);
    }
  });

  it('a lifetime that is not a whole number is refused here, and nothing is sent', async () => {
    const opened = await open();
    fill(opened, 'eval bot', '');
    clickOn(opened.fixture, '[data-testid="key-create"]');
    await settle(opened.fixture);
    opened.fixture.detectChanges();
    expect(pageText(opened.fixture)).toContain('Choose a lifetime from 1 to 90 days.');
    opened.ctrl.expectNone('/auth/me');
    opened.ctrl.expectNone((r) => r.method === 'POST');
  });
});
```

`withWindow(me, until)` (in `src/testing/helpers.ts`) sets `confirmed_until`; read it first and follow its parameter types. If the
`Router.currentNavigation()` of the version in use is a signal or named differently, follow `settings.ts:30`, which reads it.

`provider-buttons.spec.ts:169`: the loop's list becomes `['delete_account', 'delete_company', 'confirm', 'confirm_keys', 'connect']`.

`provider-return.settings.spec.ts`: add `{ path: 'keys', component: Landing },` to the routes of `open`, and these tests at the end of the
`describe`:

```ts
  it('reauth with the confirm_keys flag: POST /auth/account/confirm with the ticket, then /keys with nothing handed on (spec 0021)', async () => {
    armReauth('confirm_keys');
    const opened = await open(`ticket=${TICKET}&purpose=reauth`);
    const request = opened.ctrl.expectOne('/auth/account/confirm');
    expect(request.request.body).toEqual({ provider_ticket: TICKET });
    request.flush(null, status(204));
    await settled(opened);
    opened.ctrl.match('/auth/me').forEach((r) => r.flush(providerMe));
    await settled(opened);
    expect(opened.router.url).toBe('/keys');
    expect(Landing.state).toBeUndefined();
    opened.ctrl.expectNone((r) => r.url.startsWith('/auth/org/keys'));
    expectNoTicketAnywhere(opened);
    expect(history.length).toBe(opened.entries);
  });

  it('a refused confirmation of the keys screen: /keys with its sentence only', async () => {
    armReauth('confirm_keys');
    const opened = await open(`ticket=${TICKET}&purpose=reauth`);
    opened.ctrl.expectOne('/auth/account/confirm').flush({ error: 'reauth_failed' }, status(400));
    await settled(opened);
    expect(opened.router.url).toBe('/keys');
    expect(Object.keys(Landing.state ?? {})).toEqual(['notice']);
    expectNoTicketAnywhere(opened);
  });

  it('an error fragment of a confirmation of the keys screen: /keys with its sentence', async () => {
    armReauth('confirm_keys');
    const opened = await open('purpose=reauth&error=cancelled');
    expect(opened.router.url).toBe('/keys');
    expect(Landing.state).toEqual({ notice: 'Sign-in was cancelled.' });
  });

  it.each(['connect', 'sign_in', 'invite'])('the confirm_keys flag with purpose=%s sends nothing', async (purpose) => {
    armReauth('confirm_keys');
    const opened = await open(`ticket=${TICKET}&purpose=${purpose}`);
    opened.ctrl.expectNone('/auth/account/confirm');
    opened.ctrl.expectNone('/auth/providers/connect');
    expect(opened.router.url).not.toBe('/keys');
  });
```

The last test: `purpose=sign_in` and `invite` go to the exchange as before (spec 0011), whatever the flag; they must not go to `/keys`
and must not confirm. If the exchange's request is outstanding, `expectNone` for the two paths above still holds; add
`opened.ctrl.match(() => true)` before `verify` only if the file's `afterEach` verifies.

`notes.account.spec.ts`, add to its `describe`:

```ts
  it('a company member who holds keys:manage sees "API keys" (spec 0021)', async () => {
    const { fixture } = await open({ ...adminMe, permissions: [...adminMe.permissions, 'keys:manage'] });
    expect(has(fixture, 'a[href="/keys"][data-testid="keys-link"]')).toBe(true);
    expect(pageText(fixture)).toContain('API keys');
  });

  it('a company member without keys:manage sees no "API keys"', async () => {
    const { fixture } = await open({ ...adminMe, permissions: [...adminMe.permissions, 'members:manage'] });
    expect(has(fixture, '[data-testid="keys-link"]')).toBe(false);
  });

  it('a personal space sees no "API keys", even with the permission listed', async () => {
    const { fixture } = await open({ ...privateMe, permissions: [...privateMe.permissions, 'keys:manage'] });
    expect(has(fixture, '[data-testid="keys-link"]')).toBe(false);
  });
```

`app.routes.spec.ts`, add:

```ts
  it('an anonymous person who asks for /keys lands on /login?returnUrl=%2Fkeys', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/keys');
    expect(TestBed.inject(Router).url).toBe('/login?returnUrl=%2Fkeys');
  });
```

- [ ] **Step 2: Run them, expect red**

Run (PowerShell, in `samples/notes-web`): `npm test`
Expected: the build of the specs fails: `./keys` does not exist, `'confirm_keys'` is not a `ReauthTarget`.

- [ ] **Step 3: The texts**

`texts.ts`, in `notes`, after `settings: 'Settings',`:

```ts
    keys: 'API keys',
```

and a section after `team` (inside `texts`):

```ts
  // Spec 0021: the company's API keys, for a member who holds keys:manage.
  keys: {
    title: 'API keys',
    loading: 'Loading...',
    back: 'Back to the notes',
    notAllowed: "You cannot manage this company's API keys.",
    active: 'Active',
    expired: 'Expired',
    revoked: 'Revoked',
    expires: (date: string): string => `Expires ${date}`,
    created: (date: string): string => `Created ${date}`,
    madeBy: (who: string): string => `Made by ${who}`,
    you: 'You',
    formerMember: 'A former member',
    operator: 'The operator',
    revoke: 'Revoke',
    revokeConfirm: 'Programs that use this key stop working within 30 seconds.',
    createTitle: 'Create a key',
    label: 'Name',
    permissions: 'Permissions',
    days: 'Lifetime in days',
    onlyYours: 'A key can do only what you can do.',
    create: 'Create',
    limitReached: 'This company has the most active keys it may have. Revoke one first.',
    copyNow: 'Copy this key now. You will not see it again.',
    newKey: 'The new key',
    copy: 'Copy',
    copied: 'Copied.',
    done: 'Done',
    invalidLabel: 'Give the key a name of 1 to 100 characters, with no space at the start or the end.',
    invalidPermissions: 'Choose at least one permission.',
    invalidLifetime: (max: number): string => `Choose a lifetime from 1 to ${max} days.`,
    permissionNotHeld: 'You can only give a key permissions you have yourself.',
  },
```

- [ ] **Step 4: The target `confirm_keys`**

`provider-buttons.ts:11-14` becomes:

```ts
/** What a confirmation round trip is for (spec 0012, spec 0021): the screen it comes back to, and what that screen does with the ticket. */
export type ReauthTarget = 'delete_account' | 'delete_company' | 'confirm' | 'confirm_keys' | 'connect';

const FLAG = /^(delete_account|delete_company|confirm_keys|confirm|connect):(\d{1,15})$/;
```

`confirm-dialog.ts`: import `ReauthTarget` from `./provider-buttons` (beside `ProviderButtons`), add under `providers`:

```ts
  /** The screen a provider confirmation comes back to (spec 0021: the keys screen passes `confirm_keys`). */
  readonly target = input<ReauthTarget>('confirm');
```

and in the template replace `target="confirm"` with `[target]="target()"`.

`provider-return.ts`, in `handle()`:

1. The error branch's condition becomes
   `(armed === 'connect' && purpose === 'connect') || ((armed === 'confirm' || armed === 'confirm_keys') && purpose === 'reauth')`, and its
   body becomes:

   ```ts
        takePendingConnect();
        await this.go(armed === 'confirm_keys' ? '/keys' : '/settings', { notice: message });
   ```

2. In the `purpose === 'reauth'` branch, before the final `else`:

   ```ts
      } else if (armed === 'confirm_keys') {
        await this.confirmKeys();
   ```

3. `action` gains the value: `private action: 'exchange' | 'confirm' | 'confirm_keys' | 'connect' = 'exchange';`, and `retry()` gains, first:

   ```ts
    if (this.action === 'confirm_keys') {
      await this.confirmKeys();
      return;
    }
   ```

4. A method after `confirmOnce`:

   ```ts
  /**
   * Spec 0021: the confirmation of the keys screen. Then /keys with the window open, where the person clicks "Create" again: nothing of the
   * form and no ticket is handed on, and nothing else is sent.
   */
  private async confirmKeys(): Promise<void> {
    if (this.asking) {
      return;
    }
    this.asking = true;
    this.limited.set(false);
    try {
      const result = await this.auth.confirmWithTicket(this.ticket);
      if (!result.ok && result.failure.kind === 'too_many_requests') {
        this.action = 'confirm_keys';
        this.limited.set(true);
      } else if (result.ok) {
        await this.go('/keys');
      } else if (result.failure.kind !== 'session_required') {
        await this.go('/keys', { notice: await this.sentenceOf(result.failure) });
      }
    } finally {
      this.asking = false;
    }
  }
   ```

- [ ] **Step 5: The page**

`samples/notes-web/src/app/pages/keys.ts`:

```ts
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { AccountApi, ProviderName } from '../account-api';
import { AuthService, errorCode, isRecord } from '../auth/auth.service';
import { texts } from '../texts';
import { ConfirmDialog } from './confirm-dialog';

/** The five built-in permissions (spec 0005, spec 0021): a key never carries one, so the form does not offer them. */
const BUILT_IN: readonly string[] = ['keys:manage', 'members:manage', 'org:delete', 'org:manage', 'roles:manage'];

interface KeyItem {
  id: string;
  label: string;
  permissions: string[];
  state: 'active' | 'expired' | 'revoked';
  created_at: string;
  expires_at: string;
  created_via: 'cli' | 'api';
  created_by: { user_id: string; email: string } | null;
}

interface KeyList {
  keys: KeyItem[];
  max_lifetime_days: number;
  active_limit: number;
}

function isKeyItem(value: unknown): value is KeyItem {
  return (
    isRecord(value) &&
    typeof value['id'] === 'string' &&
    typeof value['label'] === 'string' &&
    Array.isArray(value['permissions']) &&
    (value['state'] === 'active' || value['state'] === 'expired' || value['state'] === 'revoked') &&
    typeof value['created_at'] === 'string' &&
    typeof value['expires_at'] === 'string' &&
    (value['created_via'] === 'cli' || value['created_via'] === 'api') &&
    (value['created_by'] === null || (isRecord(value['created_by']) && typeof value['created_by']['email'] === 'string'))
  );
}

function keyListOf(body: unknown): KeyList | null {
  if (!isRecord(body) || !Array.isArray(body['keys']) || typeof body['max_lifetime_days'] !== 'number' || typeof body['active_limit'] !== 'number') {
    return null;
  }
  const keys = body['keys'].filter(isKeyItem);
  // Active keys first; within each group the server's order (newest first) is kept.
  const ordered = [...keys.filter((k) => k.state === 'active'), ...keys.filter((k) => k.state !== 'active')];
  return { keys: ordered, max_lifetime_days: body['max_lifetime_days'], active_limit: body['active_limit'] };
}

/** What the navigation state from /provider-return carries for this screen (spec 0021): a sentence, nothing else. */
function noticeOf(router: Router): string | null {
  const notice: unknown = router.currentNavigation()?.extras.state?.['notice'];
  return typeof notice === 'string' ? notice : null;
}

/**
 * Spec 0021: the company's API keys, for a company member who holds keys:manage. The list with "Revoke" behind an inline confirmation;
 * "Create a key" behind the confirmation window of spec 0012 (Decision 16). The new key lives in this component's memory only: never in
 * storage, a cookie, the URL, the navigation state or the history entry. "Done", leaving the screen or a reload drops it.
 */
@Component({
  selector: 'app-keys',
  imports: [ReactiveFormsModule, RouterLink, ConfirmDialog],
  template: `
    <main class="wide">
      <h1 tabindex="-1" data-testid="keys-title">{{ t.title }}</h1>
      @if (notice(); as text) {
        <p class="status" role="status" data-testid="keys-notice">{{ text }}</p>
      }
      @if (!ready()) {
        <p class="status" role="status" data-testid="keys-loading">{{ t.loading }}</p>
      } @else if (me() === null) {
        <p class="error" role="alert" data-testid="keys-error">{{ somethingWrong }}</p>
        <button type="button" data-testid="try-again" (click)="start()">{{ common.tryAgain }}</button>
      } @else if (!canManage()) {
        <p class="error" role="alert" data-testid="keys-forbidden">{{ t.notAllowed }}</p>
      } @else {
        @if (created(); as fresh) {
          <section data-testid="key-panel">
            <p class="status" role="status">{{ t.copyNow }}</p>
            <label for="new-key">{{ t.newKey }}</label>
            <input id="new-key" type="text" readonly data-testid="new-key" [value]="fresh.key" autocomplete="off" spellcheck="false" />
            <button type="button" data-testid="key-copy" (click)="copy(fresh.key)">{{ t.copy }}</button>
            @if (copied()) {
              <span class="status" role="status">{{ t.copied }}</span>
            }
            <button type="button" data-testid="key-done" (click)="done()">{{ t.done }}</button>
          </section>
        }
        @if (loadFailed()) {
          <p class="error" role="alert">{{ somethingWrong }}</p>
        }
        <ul class="plain" data-testid="keys">
          @for (key of keys(); track key.id) {
            <li data-testid="key" [attr.data-id]="key.id">
              <strong data-testid="key-label">{{ key.label }}</strong>
              <code data-testid="key-id">{{ key.id }}</code>
              <span data-testid="key-permissions">{{ key.permissions.join(', ') }}</span>
              <span data-testid="key-state">{{ stateOf(key) }}</span>
              <span>{{ t.expires(key.expires_at.slice(0, 10)) }}</span>
              <span>{{ t.created(key.created_at.slice(0, 10)) }}</span>
              <span data-testid="key-maker">{{ t.madeBy(makerOf(key)) }}</span>
              @if (key.state === 'active') {
                @if (confirming() === key.id) {
                  <span class="error" role="alert" data-testid="revoke-confirmation">{{ t.revokeConfirm }}</span>
                  <button type="button" data-testid="revoke-confirm" [attr.aria-label]="t.revoke + ' ' + key.label" [disabled]="revoking()" (click)="revoke(key)">
                    {{ t.revoke }}
                  </button>
                  <button type="button" data-testid="revoke-cancel" [disabled]="revoking()" (click)="confirming.set(null)">{{ common.cancel }}</button>
                } @else {
                  <button type="button" data-testid="revoke" [attr.data-id]="key.id" [attr.aria-label]="t.revoke + ' ' + key.label" (click)="ask(key)">
                    {{ t.revoke }}
                  </button>
                }
              }
            </li>
          }
        </ul>
        <h2>{{ t.createTitle }}</h2>
        @if (full()) {
          <p class="error" role="alert" data-testid="key-limit">{{ t.limitReached }}</p>
        } @else {
          <form [formGroup]="form" (ngSubmit)="create()" novalidate data-testid="key-form">
            <p>{{ t.onlyYours }}</p>
            <label for="key-label">{{ t.label }}</label>
            <input id="key-label" type="text" formControlName="label" maxlength="100" data-testid="key-label-input" autocomplete="off" />
            <fieldset>
              <legend>{{ t.permissions }}</legend>
              @for (permission of offered(); track permission) {
                <label>
                  <input type="checkbox" data-testid="key-permission" [value]="permission" [checked]="chosen().includes(permission)" (change)="toggle(permission)" />
                  {{ permission }}
                </label>
              }
            </fieldset>
            <label for="key-days">{{ t.days }}</label>
            <input id="key-days" type="number" min="1" [attr.max]="maxDays()" step="1" formControlName="days" data-testid="key-days" />
            <button type="submit" data-testid="key-create" [disabled]="creating()">{{ t.create }}</button>
            @if (error(); as text) {
              <p class="error" role="alert" data-testid="key-error">{{ text }}</p>
            }
          </form>
        }
      }
      @if (dialog()) {
        <app-confirm-dialog [providers]="providers()" target="confirm_keys" (confirmed)="confirmed()" (cancelled)="dialog.set(false)" (sendLink)="sendLink()" />
        @if (linkSent()) {
          <p class="status" role="status" data-testid="link-sent">{{ texts.settings.linkSent }}</p>
        }
      }
      <p><a routerLink="/notes">{{ t.back }}</a></p>
    </main>
  `,
})
export class KeysPage implements OnInit {
  protected readonly texts = texts;
  protected readonly t = texts.keys;
  protected readonly common = texts.common;
  protected readonly somethingWrong = texts.common.somethingWrong;
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly account = inject(AccountApi);
  private readonly router = inject(Router);

  protected readonly me = this.auth.me;
  protected readonly canManage = computed(
    () => this.me()?.org_kind === 'organization' && (this.me()?.permissions.includes('keys:manage') ?? false),
  );
  /** The product permissions the member holds: what a key of theirs may carry. */
  protected readonly offered = computed(() => (this.me()?.permissions ?? []).filter((p) => !BUILT_IN.includes(p)).sort());
  protected readonly list = signal<KeyList | null>(null);
  protected readonly keys = computed(() => this.list()?.keys ?? []);
  protected readonly maxDays = computed(() => this.list()?.max_lifetime_days ?? 1);
  protected readonly full = computed(() => {
    const list = this.list();
    return list !== null && list.keys.filter((k) => k.state === 'active').length >= list.active_limit;
  });
  protected readonly ready = signal(false);
  protected readonly loadFailed = signal(false);
  protected readonly notice = signal<string | null>(noticeOf(this.router));
  protected readonly confirming = signal<string | null>(null);
  protected readonly revoking = signal(false);
  protected readonly creating = signal(false);
  protected readonly chosen = signal<string[]>([]);
  protected readonly error = signal<string | null>(null);
  /** The answer of the creation: the whole key, this once, in memory only. */
  protected readonly created = signal<{ id: string; key: string } | null>(null);
  protected readonly copied = signal(false);
  protected readonly dialog = signal(false);
  protected readonly providers = signal<ProviderName[]>([]);
  protected readonly linkSent = signal(false);
  protected readonly form = inject(NonNullableFormBuilder).group({ label: [''], days: [30 as number | null] });

  ngOnInit(): Promise<void> {
    return this.start();
  }

  protected async start(): Promise<void> {
    this.ready.set(false);
    if (this.me() === null) {
      await this.auth.loadMe();
    }
    if (this.canManage()) {
      await this.load();
    }
    this.ready.set(true);
  }

  protected stateOf(key: KeyItem): string {
    return key.state === 'active' ? this.t.active : key.state === 'expired' ? this.t.expired : this.t.revoked;
  }

  protected makerOf(key: KeyItem): string {
    if (key.created_via === 'cli') {
      return this.t.operator;
    }
    if (key.created_by === null) {
      return this.t.formerMember;
    }
    return key.created_by.user_id === this.me()?.sub ? this.t.you : key.created_by.email;
  }

  protected toggle(permission: string): void {
    this.chosen.update((list) => (list.includes(permission) ? list.filter((p) => p !== permission) : [...list, permission]));
  }

  protected ask(key: KeyItem): void {
    this.error.set(null);
    this.confirming.set(key.id);
  }

  protected async revoke(key: KeyItem): Promise<void> {
    if (this.revoking()) {
      return;
    }
    this.revoking.set(true);
    this.error.set(null);
    try {
      await firstValueFrom(this.http.delete(`/auth/org/keys/${encodeURIComponent(key.id)}`));
      await this.load();
    } catch (error) {
      const code = error instanceof HttpErrorResponse ? errorCode(error) : undefined;
      if (code === 'not_found') {
        await this.load(); // revoked meanwhile, or no longer listed: the list shows how it is now
      } else {
        await this.refused(code);
      }
    } finally {
      this.confirming.set(null);
      this.revoking.set(false);
    }
  }

  /** "Create": the window of this device's session is read first (Decision 16); a closed one opens the dialog. */
  protected async create(): Promise<void> {
    if (this.creating()) {
      return;
    }
    this.error.set(null);
    this.notice.set(null);
    const days = this.form.controls.days.value;
    if (typeof days !== 'number' || !Number.isInteger(days)) {
      this.error.set(this.t.invalidLifetime(this.maxDays()));
      return;
    }
    this.creating.set(true);
    try {
      await this.auth.loadMe();
      if (!this.canManage()) {
        return;
      }
      if (!this.windowOpen()) {
        this.openDialog();
        return;
      }
      await this.send(days);
    } finally {
      this.creating.set(false);
    }
  }

  /** The dialog's password confirmation worked: the creation goes on at once. */
  protected async confirmed(): Promise<void> {
    this.dialog.set(false);
    const days = this.form.controls.days.value;
    if (typeof days !== 'number' || this.creating()) {
      return;
    }
    this.creating.set(true);
    try {
      await this.send(days);
    } finally {
      this.creating.set(false);
    }
  }

  protected async sendLink(): Promise<void> {
    const person = this.me();
    if (person === null) {
      return;
    }
    const outcome = await this.account.forgotPassword(person.email);
    this.linkSent.set(outcome.ok);
  }

  protected async copy(key: string): Promise<void> {
    try {
      await navigator.clipboard.writeText(key);
      this.copied.set(true);
    } catch {
      // the field is selectable: the person copies it by hand
    }
  }

  protected async done(): Promise<void> {
    this.created.set(null);
    this.copied.set(false);
    await this.load();
  }

  private windowOpen(): boolean {
    const until = this.me()?.confirmed_until;
    return typeof until === 'string' && Date.parse(until) > Date.now();
  }

  private openDialog(): void {
    this.linkSent.set(false);
    this.dialog.set(true);
    void this.account.options().then((options) => this.providers.set(options.providers));
  }

  private async send(days: number): Promise<void> {
    const body = { label: this.form.controls.label.value, permissions: this.chosen(), days };
    try {
      const answer = await firstValueFrom(this.http.post<unknown>('/auth/org/keys', body));
      if (!isRecord(answer) || typeof answer['key'] !== 'string' || typeof answer['id'] !== 'string') {
        throw new Error('not a created key');
      }
      this.created.set({ id: answer['id'], key: answer['key'] });
      this.form.controls.label.setValue('');
      this.chosen.set([]);
    } catch (error) {
      const code = error instanceof HttpErrorResponse ? errorCode(error) : undefined;
      switch (code) {
        case 'invalid_label':
          this.error.set(this.t.invalidLabel);
          break;
        case 'invalid_permissions':
          this.error.set(this.t.invalidPermissions);
          break;
        case 'invalid_lifetime':
          this.error.set(this.t.invalidLifetime(this.maxDays()));
          break;
        case 'key_limit_reached':
          this.error.set(this.t.limitReached);
          await this.load();
          break;
        case 'permission_not_held':
          this.error.set(this.t.permissionNotHeld);
          await this.auth.loadMe();
          break;
        case 'confirmation_required':
          this.openDialog();
          break;
        default:
          await this.refused(code);
      }
    }
  }

  /**
   * What is left after the interceptor: 401 session_required has signed the person out, 429 is in the bar; for permissions_changed,
   * forbidden and not_found (the company is gone) the person is read again, as on the team screen.
   */
  private async refused(code: string | undefined): Promise<void> {
    if (code === 'session_required' || code === 'too_many_requests') {
      return;
    }
    if (code === 'permissions_changed' || code === 'forbidden' || code === 'not_found') {
      await this.auth.loadMe();
      if (this.canManage()) {
        this.error.set(texts.team.notAllowed);
        await this.load();
      }
      return;
    }
    this.error.set(this.somethingWrong);
  }

  private async load(): Promise<void> {
    try {
      const list = keyListOf(await firstValueFrom(this.http.get<unknown>('/auth/org/keys')));
      if (list === null) {
        throw new Error('not a key list');
      }
      this.list.set(list);
      this.loadFailed.set(false);
      if (!this.form.controls.days.dirty) {
        this.form.controls.days.setValue(Math.min(30, list.max_lifetime_days));
      }
    } catch {
      this.list.set(null);
      this.loadFailed.set(true);
    }
  }
}
```

`isRecord`, `errorCode` are exported by `auth.service.ts` (`team.ts` imports them). `texts.common.tryAgain` and `texts.common.cancel`
exist. If `AccountApi.forgotPassword` returns another shape than `{ ok: boolean }`, follow `settings.ts:380`. A creation's `404` goes
to `refused` (the company is gone); a revocation's `404` reloads the list (the key was revoked or is gone).

`app.routes.ts`: import `KeysPage` from `./pages/keys` and add, after the `team` route:

```ts
  { path: 'keys', component: KeysPage, canActivate: [authGuard], title: texts.keys.title },
```

`notes.ts`: after the `@if (canOpenTeam()) { ... }` block inside the company branch of the header, add:

```ts
              @if (canManageKeys()) {
                <a routerLink="/keys" data-testid="keys-link">{{ t.keys }}</a>
              }
```

and after `canOpenTeam`:

```ts
  /** Spec 0021: a company member who holds keys:manage gets the way to the keys screen. With keys off the permission does not exist. */
  protected readonly canManageKeys = computed(() => this.me()?.permissions.includes('keys:manage') ?? false);
```

The link sits in the `@else` (company) branch, so a personal space never sees it.

- [ ] **Step 6: Run them, expect green**

Run: `npm test` in `samples/notes-web`. Expected: every spec passes, the new ones included; `texts.spec.ts` still passes (ASCII).
Then `npm run build`: no error.

Teeth: in `keys.ts` replace `this.created.set({ id: answer['id'], key: answer['key'] });` with the same plus
`sessionStorage.setItem('k', answer['key']);`: the "shows the key once" test goes red. In `provider-return.ts` send `confirm_keys` to
`/settings`: the first return test goes red. Undo each.

- [ ] **Step 7: Hand back** (the orchestrator commits `feat(notes-web): the API keys screen`)

---

### Task 9: End to end: `15-keys.spec.ts` and the extended `scripts/e2e-api-keys.sh`

Criterion 18 (with Task 11, which runs both on a clean stack with `scripts/e2e-notes.sh` as the regression). The Playwright spec drives
the screen of Task 8 against the real stack of `scripts/e2e-web.sh` (its manifest, `samples/notes-api/auth.yaml`, has `api_keys:
enabled: true` and `admin: ["*"]`, so the development admin holds `keys:manage`). The script gains one step, 3b, between steps 3 and 4;
steps 1 to 10 of spec 0020 stay as they are, and steps 9 and 10 cover the new key's secret because `key_files` appends it to
`$tmp/secrets.txt`.

**Files:**
- Create: `samples/notes-web/e2e/15-keys.spec.ts` (CRLF, as the other specs)
- Modify: `scripts/e2e-api-keys.sh` (LF, `.gitattributes` forces it): the header comment, the `login` helper, a new step 3b
- Must not touch: `scripts/e2e-web.sh`, `scripts/e2e-notes.sh`, the other e2e specs, `samples/notes-web/e2e/support/*`

**Interfaces:**
- Consumes: Task 8's `data-testid`s (`keys-link`, `keys-title`, `keys-forbidden`, `key`, `key-label`, `key-id`, `key-permissions`,
  `key-state`, `key-maker`, `revoke`, `revoke-confirm`, `revoke-confirmation`, `key-label-input`, `key-permission` (with the permission
  as its `value`), `key-days`, `key-create`, `key-panel`, `new-key`, `key-done`) and its texts ("API keys", "Copy this key now. You will
  not see it again.", "Active", "Revoked", "Made by You", "Programs that use this key stop working within 30 seconds.", "You cannot
  manage this company's API keys."); spec 0012's `confirm-dialog`; Tasks 3 to 5's endpoints and audit details (`via` = `api`); the
  support helpers `signIn`, `signOut`, `endConfirmationWindow`, `inviteByApi`, `acceptInviteByApi`, `waitForLink`,
  `signUpPrivatelyByApi`, `apiUrl`, `setting`.
- Produces: nothing other tasks use.

The Playwright projects are `chromium` and `webkit` with `workers: 1` (`samples/notes-web/playwright.config.ts`): each test runs once per
browser, on the same stack. Every label and address is therefore unique per run, and every key a test makes is revoked by the same test.

- [ ] **Step 1: Write the Playwright spec**

Create `samples/notes-web/e2e/15-keys.spec.ts`:

```ts
import { Page, expect, test } from '@playwright/test';
import { inviteByApi, signUpPrivatelyByApi } from './support/accounts';
import { acceptInviteByApi } from './support/api';
import { apiUrl, setting } from './support/env';
import { waitForLink } from './support/mail';
import { signIn, signOut } from './support/session';
import { endConfirmationWindow } from './support/settings';

// Spec 0021, criterion 18: the company's API keys on the stack of scripts/e2e-web.sh (keys on; the development admin holds keys:manage
// through admin: ["*"]). A key is never printed: a failing check names what it looked at, not the key.
const MAIL_WAIT_MS = 100_000;
const KEY_PATTERN = /^authcore_([a-z0-9]{16})_[A-Za-z0-9]{43}$/;

function unique(prefix: string): string {
  return `${prefix}-${Date.now()}-${Math.floor(Math.random() * 1_000_000)}`;
}

/** Opens the keys screen by the header's link, as a person does. */
async function openKeys(page: Page): Promise<void> {
  await page.getByTestId('keys-link').click();
  await expect(page).toHaveURL(/\/keys$/);
  await expect(page.getByRole('heading', { name: 'API keys', level: 1 })).toBeVisible();
}

/** Fills the form: the label, notes:read only, and the days. */
async function fillForm(page: Page, label: string, days: string): Promise<void> {
  await page.getByTestId('key-label-input').fill(label);
  await page.locator('[data-testid="key-permission"][value="notes:read"]').check();
  await page.getByTestId('key-days').fill(days);
}

/** The row of the key with this label. */
function rowOf(page: Page, label: string) {
  return page.getByTestId('key').filter({ has: page.getByTestId('key-label').getByText(label, { exact: true }) });
}

/** The status the notes service answers to GET /api/notes with the key, as a program would call it. */
async function notesStatus(key: string): Promise<number> {
  const response = await fetch(`${apiUrl()}/api/notes`, { headers: { Authorization: `Bearer ${key}` } });
  return response.status;
}

/** Reads the key of the panel and checks that it is in no storage, cookie, address or history entry of the page. */
async function readKeyOnce(page: Page): Promise<string> {
  await expect(page.getByTestId('key-panel')).toContainText('Copy this key now. You will not see it again.');
  const key = await page.getByTestId('new-key').inputValue();
  expect(KEY_PATTERN.test(key), 'the panel shows a key of the documented pattern').toBe(true);
  const kept = await page.evaluate(() =>
    JSON.stringify([Object.entries(sessionStorage), Object.entries(localStorage), history.state, document.cookie, location.href]),
  );
  expect(kept.includes(key), 'the key is in sessionStorage, localStorage, the history entry, a cookie or the address').toBe(false);
  const cookies = await page.context().cookies();
  expect(cookies.some((cookie) => cookie.value.includes(key)), 'a cookie of the browser holds the key').toBe(false);
  return key;
}

/** Revokes the key of the row through the inline confirmation and waits for "Revoked". */
async function revokeRow(page: Page, label: string): Promise<void> {
  const row = rowOf(page, label);
  await row.getByTestId('revoke').click();
  await expect(row.getByTestId('revoke-confirmation')).toHaveText('Programs that use this key stop working within 30 seconds.');
  await row.getByTestId('revoke-confirm').click();
  await expect(row.getByTestId('key-state')).toHaveText('Revoked');
}

test('a company admin creates a key, sees it once, the key reads the notes, and after "Revoke" the notes service refuses it within 40 seconds', async ({ page }) => {
  test.setTimeout(150_000);
  const label = unique('e2e bot');
  await signIn(page, setting('E2E_SEED_EMAIL'), setting('E2E_SEED_PASSWORD'));
  await openKeys(page);

  // The sign-in opened the window: "Create" makes the key at once, without "Confirm it's you".
  await fillForm(page, label, '7');
  await page.getByTestId('key-create').click();
  const key = await readKeyOnce(page);
  await expect(page.getByTestId('confirm-dialog')).toHaveCount(0);
  expect(await notesStatus(key), 'the new key at GET /api/notes').toBe(200);

  // "Done" drops the key; the list shows the row, active, made by the person; a reload shows no key.
  await page.getByTestId('key-done').click();
  await expect(page.getByTestId('key-panel')).toHaveCount(0);
  const row = rowOf(page, label);
  await expect(row.getByTestId('key-state')).toHaveText('Active');
  await expect(row.getByTestId('key-maker')).toHaveText('Made by You');
  await expect(row.getByTestId('key-permissions')).toHaveText('notes:read');
  await expect(row.getByTestId('key-id')).toHaveText(KEY_PATTERN.exec(key)![1]);
  await page.reload();
  await expect(rowOf(page, label).getByTestId('key-state')).toHaveText('Active');
  await expect(page.getByTestId('key-panel')).toHaveCount(0);
  expect((await page.content()).includes(key), 'the page holds the key after a reload').toBe(false);

  // "Revoke": the row says "Revoked" at once; the notes service may reuse its answer for 30 seconds, then refuses the key.
  await revokeRow(page, label);
  await expect
    .poll(() => notesStatus(key), { message: 'the revoked key at GET /api/notes', timeout: 40_000, intervals: [1_000] })
    .toBe(401);
});

test('with the confirmation window ended, "Create" asks "Confirm it\'s you", and after the password the key is made at once', async ({ page }) => {
  test.setTimeout(120_000);
  const label = unique('e2e confirmed');
  await signIn(page, setting('E2E_SEED_EMAIL'), setting('E2E_SEED_PASSWORD'));
  await openKeys(page);
  await endConfirmationWindow(page);

  await fillForm(page, label, '1');
  await page.getByTestId('key-create').click();
  const dialog = page.getByTestId('confirm-dialog');
  await expect(dialog.getByRole('heading', { name: "Confirm it's you" })).toBeVisible();
  await expect(page.getByTestId('key-panel')).toHaveCount(0);
  await expect(rowOf(page, label)).toHaveCount(0);

  await dialog.getByLabel('Password').fill(setting('E2E_SEED_PASSWORD'));
  await dialog.getByRole('button', { name: 'Confirm' }).click();
  const key = await readKeyOnce(page);
  await expect(page.getByTestId('confirm-dialog')).toHaveCount(0);
  expect(await notesStatus(key), 'the key made after the confirmation at GET /api/notes').toBe(200);

  await page.getByTestId('key-done').click();
  await revokeRow(page, label);
});

test('a member without keys:manage and a private person see no "API keys", and /keys says they cannot manage keys', async ({ page }) => {
  test.setTimeout(300_000);
  const password = setting('E2E_USER_PASSWORD');

  // A viewer of the development company (viewer: [notes:read]).
  const viewer = `${unique('keys-viewer')}@e2e.test`;
  await inviteByApi(viewer, 'viewer');
  await acceptInviteByApi(await waitForLink(viewer, 'invite', MAIL_WAIT_MS), password);
  await signIn(page, viewer, password);
  await expect(page.getByTestId('keys-link')).toHaveCount(0);
  await page.goto('/keys');
  await expect(page.getByTestId('keys-forbidden')).toHaveText("You cannot manage this company's API keys.");
  await expect(page.getByTestId('key-form')).toHaveCount(0);
  await page.goto('/notes');
  await signOut(page);

  // A private person: a personal space is not a company.
  const person = `${unique('keys-private')}@e2e.test`;
  await signUpPrivatelyByApi(person, password, MAIL_WAIT_MS);
  await signIn(page, person, password);
  await expect(page.getByTestId('keys-link')).toHaveCount(0);
  await page.goto('/keys');
  await expect(page.getByTestId('keys-forbidden')).toHaveText("You cannot manage this company's API keys.");
  await expect(page.getByTestId('key-form')).toHaveCount(0);
});
```

Notes for the implementer:
- The file is CRLF. Write it, then convert: `python.exe -c "import pathlib,sys; p=pathlib.Path(sys.argv[1]); t=p.read_bytes().replace(b'\r\n',b'\n'); p.write_bytes(t.replace(b'\n',b'\r\n'))" samples/notes-web/e2e/15-keys.spec.ts`.
- `inviteByApi` signs the development admin in by the API: that sign-in is a session of its own and does not touch the browser's.
- If `E2E_USER_PASSWORD` does not meet the password policy for a new account, stop and report: 04-invite and 10-private use it the same way.
- If the dialog's password field is not labelled "Password" or its button is not "Confirm", read `14-settings.spec.ts` (it drives the same
  dialog) and use its locators; do not change the dialog.
- `page.evaluate` returns the JSON to the test process; it is compared, never printed. A failing `expect` prints the message, not the key.

- [ ] **Step 2: Type-check the spec**

Run (from `samples/notes-web`): `npx tsc -p e2e/tsconfig.json --noEmit`
Expected: no output, exit 0. (The spec runs in Task 11 on a clean stack; it cannot pass before Tasks 1 to 8 are in the image.)

- [ ] **Step 3: Extend `scripts/e2e-api-keys.sh`: keep the session cookie at sign-in**

The creation needs the refresh cookie of the session (spec 0012's window is a session's, Task 4 step 5). Replace the `login` helper
(the block from `# login <name> <email-env> <password-env>: logs in, keeps the bearer header in $tmp/<name>.auth` to its closing `}`)
with:

```bash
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
```

(The cookie extraction is `keep_session` of `scripts/e2e-notes.sh`, copied: the two scripts share no library.)

- [ ] **Step 4: Add step 3b**

Insert, between the line `pass "step 3: the Goal sequence: ..."` and the line `# --- Step 4: refusals that look the same ---...`:

```bash
# --- Step 3b: spec 0021, the company admin manages A's keys over HTTP ----------------------------------------------------
# A fresh sign-in: its session's confirmation window (spec 0012, five minutes) is open for the creation, whatever steps 1 to 3 took.
login seed E2E_SEED_EMAIL E2E_SEED_PASSWORD
BODY="$(jwt_payload "$tmp/seed.auth")"
SEED_SUB="$(val 'd["sub"]')"
uuid_or_fail "step 3b: SEED's user id" "$SEED_SUB"
expect_eq "step 3b: SEED's company" "$(val 'd["org_id"]')" "$A"
call GET /auth/org/keys "" "$tmp/seed.auth"
expect_status "step 3b: SEED lists A's keys" 200
[[ "$(val 'isinstance(d["keys"], list) and isinstance(d["max_lifetime_days"], int) and isinstance(d["active_limit"], int)')" == "True" ]] \
  || fail "step 3b: the list is not {keys, max_lifetime_days, active_limit}"
export E2E_HTTP_LABEL="e2e http $run"
json_body "$tmp/org-key.json" "{'label': os.environ['E2E_HTTP_LABEL'], 'permissions': ['notes:read'], 'days': 7}"
call POST /auth/org/keys "$tmp/org-key.json" "$tmp/seed.auth" "$tmp/seed.cookie"
expect_status "step 3b: SEED creates a key" 201
[[ "$(header cache-control)" == *no-store* ]] || fail "step 3b: the 201 of the creation is not Cache-Control: no-store"
H_KID="$(val 'd["id"]')"
[[ "$H_KID" =~ ^[a-z0-9]{16}$ ]] || fail "step 3b: the created key's id is not 16 characters of a-z and 0-9"
export E2E_H_KID="$H_KID"
[[ "$(val 'd["key"].startswith("authcore_" + os.environ["E2E_H_KID"] + "_") and len(d["key"]) == 69')" == "True" ]] \
  || fail "step 3b: the created key does not name its id or is not of the documented length"
python3 -c 'import json,sys; sys.stdout.write(json.load(sys.stdin)["key"])' <<< "$BODY" | tr -d '\r' > "$tmp/h.raw"
BODY=""
key_files h "$tmp/secrets.txt"
call GET /api/notes "" "$tmp/h.key"
expect_status "step 3b: the key made over HTTP lists A's notes" 200
[[ "$(val 'any(n["id"] == os.environ["E2E_A_NOTE"] for n in d)')" == "True" ]] || fail "step 3b: the key's list does not hold A's note"
call GET /auth/org/keys "" "$tmp/h.key"
expect_status "step 3b: the key itself lists keys" 401
call POST /auth/org/keys "$tmp/org-key.json" "$tmp/h.key"
expect_status "step 3b: the key itself creates a key" 401
call DELETE "/auth/org/keys/$H_KID" "" "$tmp/h.key"
expect_status "step 3b: the key itself revokes itself" 401
cli list-keys --org "$A"
expect_eq "step 3b: list-keys exit code" "$CLI_EXIT" "0"
printf '%s\n' "$CLI_OUT" > "$tmp/list.txt"
expect_eq "step 3b: the state list-keys shows for the key made over HTTP" \
  "$(awk -F'\t' -v id="$H_KID" '$1 == id { print $5 }' "$tmp/list.txt")" "active"
! grep -F -q -f "$tmp/secrets.txt" "$tmp/list.txt" || fail "step 3b: list-keys printed a secret part"
call DELETE "/auth/org/keys/$H_KID" "" "$tmp/seed.auth"
expect_status "step 3b: SEED revokes the key" 204
[[ -z "$BODY" ]] || fail "step 3b: the 204 of the revocation has a body"
H_REVOKED_AT=$SECONDS  # the sample may reuse its old answer for 30 seconds from here
while :; do
  call GET /api/notes "" "$tmp/h.key"
  [[ "$HTTP_CODE" == "401" ]] && break
  [[ "$HTTP_CODE" == "200" ]] || fail "step 3b: the revoked key got HTTP $HTTP_CODE, expected 200 (still cached) or 401"
  (( SECONDS - H_REVOKED_AT <= 35 )) || fail "step 3b: the revoked key is still accepted $((SECONDS - H_REVOKED_AT)) seconds after the revocation (documented: 30, allowed: 35)"
  sleep 1
done
H_REVOKE_SECONDS=$((SECONDS - H_REVOKED_AT))
expect_unauthorized "step 3b: the key revoked over HTTP at the sample"
# The spec's own wording: 31 seconds after the revocation the sample answers 401 (and stays at it).
(( SECONDS - H_REVOKED_AT >= 31 )) || sleep $((31 - (SECONDS - H_REVOKED_AT)))
call GET /api/notes "" "$tmp/h.key"
expect_unauthorized "step 3b: the key revoked over HTTP, 31 seconds after the revocation"
echo "key revoked over HTTP refused at the notes service $H_REVOKE_SECONDS seconds after the revocation (bound 30, allowed 35)"
for kind in api_key.created api_key.revoked; do
  expect_eq "step 3b: $kind rows of the key made over HTTP, with via api and SEED as actor" \
    "$(sql "SELECT count(*) FROM audit_events WHERE kind = '$kind' AND details->>'key_id' = '$H_KID' AND details->>'via' = 'api' AND actor_user_id = '$SEED_SUB'")" "1"
done
pass "step 3b: SEED listed A's keys, created a key (201, no-store) that reads A's notes; the key itself is 401 on GET, POST and DELETE /auth/org/keys; list-keys shows it active; SEED revoked it (204) and the sample refused it $H_REVOKE_SECONDS seconds later (bound 30) and at 31 seconds; the audit rows say via api with SEED as actor"
```

Notes for the implementer:
- The audit table's actor column is `actor_user_id` (`AuthDbContext.cs:194`); the key table is `"ApiKeys"` (PascalCase), but this step
  reads only the audit table and the CLI's output.
- The key is read from `$BODY` by a fixed expression into `$tmp/h.raw` and `$BODY` is cleared at once: the script never prints it.
  `key_files` appends its secret part to `$tmp/secrets.txt`, so steps 9 and 10 scan the audit table and every service's log for it.
- Step 9 asserts that `api_key.revoked` of `$A_KID` occurs once; the new key is another id, so that check is unchanged.

- [ ] **Step 5: Update the header comment**

In the header comment, replace the first line

```bash
# Real-network end-to-end check of spec 0020 (API keys for programs) on the stack of scripts/e2e-notes.sh: Auth-Core,
```

with

```bash
# Real-network end-to-end check of spec 0020 (API keys for programs) and spec 0021 (company admins manage their own keys) on
# the stack of scripts/e2e-notes.sh: Auth-Core,
```

and insert after the item `#   3. The Goal sequence ...` (after its last line, `#      the seconds are measured and printed).`):

```bash
#  3b. Spec 0021: SEED signs in again (so the confirmation window of spec 0012 is open) and keeps the session cookie;
#      through the proxy SEED lists A's keys (200) and creates a key with notes:read for 7 days (201, no-store), which
#      reads A's notes (200); the key itself is 401 on GET, POST and DELETE /auth/org/keys; list-keys shows it active;
#      SEED revokes it with DELETE /auth/org/keys/<id> (204) and the sample refuses it within 35 seconds (the seconds are
#      measured and printed) and 31 seconds after the revocation; api_key.created and api_key.revoked of the key say
#      via api with SEED as actor. Steps 9 and 10 cover its secret part.
```

In the sentence `Takes about six minutes after the images are built (up to 35 seconds for the revocation delay, ...`, replace `up to 35 seconds
for the revocation delay` with `up to 35 seconds for each of the two revocation delays`.

- [ ] **Step 6: Check the script's syntax and line endings**

Run: `bash -n scripts/e2e-api-keys.sh && python.exe -c "import sys; d=open(sys.argv[1],'rb').read(); print(d.count(b'\r'))" scripts/e2e-api-keys.sh`
Expected: no syntax error, then `0`.

Run: `python.exe -c "import sys; d=open(sys.argv[1],'rb').read(); print(d.count(b'\r\n') == d.count(b'\n'))" samples/notes-web/e2e/15-keys.spec.ts`
Expected: `True`.

Teeth (run in Task 11, on the stack): put `sessionStorage.setItem('k', fresh.key)` into `KeysPage`'s creation; the first Playwright test goes
red at "the key is in sessionStorage, ...". Map `DELETE /auth/org/keys/{id}` to answer 204 without revoking; step 3b goes red at "the
revoked key is still accepted". Undo both.

- [ ] **Step 7: Hand back** (the orchestrator commits `test(e2e): company API keys in the browser and over HTTP`)

---

### Task 10: Documents

Criterion 19 (documents; the suites run in Task 11). The spec's "Documents" list, item by item. The site's summary files and the
version are Task 12's; the CHANGELOG entries are written here under `## Unreleased`, and Task 12 only renames the heading.

**Files:**
- Modify (CRLF): `docs/security/threat-model.md`, `docs/operations/api-keys.md`, `docs/integration/angular.md`, `README.md`,
  `docs/decisions-log.md`, `CHANGELOG.md`
- Modify (LF, no `\r`): `samples/notes-api/auth.yaml`, `deploy/auth.yaml` (comments only)
- Modify (CRLF): `tests/Auth.IntegrationTests/ApiKeyDocsTests.cs` (four `InlineData` rows, Step 8)
- Must not touch: `docs/superpowers/specs/0012-github-and-managing-logins.md` (the spec says so), any other spec, any file under `src/` or `samples/notes-web/`

**Interfaces:**
- Consumes: the test class names of Tasks 1 to 8, as the threat-model rows name them: `OrgKeyConfirmationTests`, `OrgKeyCreateTests`,
  `OrgKeyGrantRuleTests`, `ApiKeyReachTests`, `ApiKeyLogTests`, `ApiKeyAuditTests`, `OrgKeyRevokeTests`, `OrgKeyLimitTests`,
  `OrgKeyRaceTests`; the sample file `samples/notes-web/src/app/pages/keys.ts` (Task 8).
- Produces: nothing code uses.

How to edit: change the text with an editor that keeps each file's line endings. After the task, every Markdown file of the list still
has only CRLF line ends and both yaml files have none:

```bash
python.exe -c "import sys; [print(f, open(f,'rb').read().count(b'\r\n') == open(f,'rb').read().count(b'\n')) for f in sys.argv[1:]]" docs/security/threat-model.md docs/operations/api-keys.md docs/integration/angular.md README.md docs/decisions-log.md CHANGELOG.md
python.exe -c "import sys; [print(f, open(f,'rb').read().count(b'\r')) for f in sys.argv[1:]]" samples/notes-api/auth.yaml deploy/auth.yaml
```

Expected: six lines ending `True`, then two lines ending ` 0`.

- [ ] **Step 1: The threat model**

In `docs/security/threat-model.md`:

1. In the introduction, replace

   `It also covers the API keys that a company's programs use at a product backend ([spec 0020](../superpowers/specs/0020-api-keys-for-programs.md)).`

   with

   `It also covers the API keys that a company's programs use at a product backend ([spec 0020](../superpowers/specs/0020-api-keys-for-programs.md)), and the company admins who issue, list and revoke their own company's keys over HTTP ([spec 0021](../superpowers/specs/0021-api-keys-self-service.md)).`

2. In the section `## API keys`, replace the text below. In the file it is wrapped after `The operator issues a`: match it across that
   line break (the two lines end in CRLF), and wrap the new text the same way, at about 150 characters.

   `The operator issues a key for one company with `create-key`; the company's program sends it`

   with

   `The operator issues a key for one company with `create-key`, and a member of the company who holds the built-in permission `keys:manage` issues, lists and revokes the company's keys at `/auth/org/keys` (spec 0021, while keys are on); the company's program sends it`

3. After the table row that starts `| R | An operator mistake |` (the last row of the section's table), add these rows, copied from the
   spec's "Threat-model additions":

```markdown
| S | Script in a key manager's page (XSS) mints a key and sends it away | Creation needs the confirmation window of this device's session (spec 0021, Decision 16), the grant rule caps the key at the member's own product permissions, the key is listed with its maker and recorded in `api_key.created` with the member as actor (`OrgKeyConfirmationTests`, `OrgKeyCreateTests`) | Within five minutes of a sign-in or a confirmation, or through a silent provider round trip, such a script can mint a key that works until it is revoked or expires; no mail tells the admins (residual risk 82) |
| E | A member grants a key more than they hold | The grant rule against the database's permissions, read again under the company lock; built-ins and `*` refused (`OrgKeyGrantRuleTests`) | |
| E | A key manages keys | A key is not a JWT, so all three endpoints answer it `401` (`ApiKeyReachTests`, enumerated); `keys:manage` can never be on a key | |
| S | A former member keeps a copy of a key | The key stays by design (spec 0021, Decision 15); the list marks it "A former member", any key manager can revoke it, and it expires | Until someone revokes it or it expires, the copy works (residual risk 83) |
| I | The key in the creation answer | `no-store`, never logged or written in a row (`ApiKeyLogTests`, `ApiKeyAuditTests`); the sample keeps it in the component's memory only and drops it at "Done" | Anything that reads the page at that moment (an XSS, a browser extension) reads the key |
| I | A key pasted into the revocation path | `404 not_found`, never echoed; not logged by Auth-Core's code, nor by ASP.NET Core under the shipped log configuration (`OrgKeyRevokeTests`; spec 0021, Decision 17) | The proxy's access log keeps the URL, and so does ASP.NET Core's request log when an operator lowers `Microsoft.AspNetCore` below `Warning` (residual risk 84) |
| D | A key manager floods the table | Members make at most 100 active keys per company; the list shows at most 100 non-active keys; the per-IP `general` policy (`OrgKeyLimitTests`) | Creating and revoking in turn still adds rows, which are kept (residual risk 85) |
| R | Who issued or revoked a key | `api_key.created` and `api_key.revoked` carry the member as actor and `via` `api`; the list shows the maker of each key | |
| T | A demotion races a creation | `CompanyGuard.EnterAsync` reads the caller again after the company lock; the grant rule uses that read (`OrgKeyRaceTests`) | |
```

4. In the introduction of `## Residual risks`, replace `74 to 81 are spec 0020's).` with `74 to 81 are spec 0020's; 82 to 85 are spec
   0021's).`

5. After item 81 (`81. **A key sent in a URL** ...`), before the heading `### Accepted earlier and closed by spec 0008`, add:

```markdown
82. **A key minted by script in the product's page.** For five minutes after a sign-in or a confirmation, or after a silent round trip at a provider that asks for no fresh sign-in (risk 71), script running in a key manager's page can create a key with the member's product permissions and read it from the answer. It works until it is revoked or expires. The list and the audit row show it; no mail is sent (spec 0021, Decisions 12 and 16).
83. **A key outlives its maker's membership.** A member who made a key and kept a copy can use it after leaving the company, until a key manager revokes it or it expires (spec 0021, Decision 15).
84. **A whole key pasted into the revocation path** is refused and never echoed, but the proxy's access log keeps the URL with the key, and so does ASP.NET Core's own request log when an operator lowers `Microsoft.AspNetCore` below `Warning` (the shipped configuration keeps it off). Revoke such a key by its id (spec 0021, `DELETE /auth/org/keys/{id}`, Decision 17).
85. **Key rows accumulate.** Rows stay after expiry or revocation (spec 0020, Decision 11); a key manager who creates and revokes keys in turn adds rows within the per-IP `general` limit, bounded only by the table's growth. The list shows every active key and at most 100 others: at most 200 rows unless the operator issues more than 100 active keys with the CLI (spec 0021, Decision 7).
```

Check: `grep -c "^8[2-5]\. " docs/security/threat-model.md` prints `4`; every test class the new rows name exists:
`for c in OrgKeyConfirmationTests OrgKeyCreateTests OrgKeyGrantRuleTests ApiKeyReachTests ApiKeyLogTests ApiKeyAuditTests OrgKeyRevokeTests OrgKeyLimitTests OrgKeyRaceTests; do grep -rlq "class $c\b" tests || echo "missing $c"; done`
prints nothing.

- [ ] **Step 2: The operator's page**

In `docs/operations/api-keys.md`:

1. In the introduction, after the sentence that ends `Auth-Core's own endpoints refuse it.`, add a new paragraph:

```markdown
Since 0.6.0 a company's own admins can also issue, list and revoke the company's keys over HTTP, from a screen of your product
([below](#company-admins-manage-their-own-keys)).
```

2. In `## Issue a key`, replace the item

```markdown
- The permissions are names of your manifest's catalog, comma-separated. The four built-in ones (`members:manage`,
  `roles:manage`, `org:manage`, `org:delete`) and `"*"` cannot be given: they guard Auth-Core's own API, which never
  accepts a key.
```

with

```markdown
- The permissions are names of your manifest's catalog, comma-separated. The built-in ones (`members:manage`,
  `roles:manage`, `org:manage`, `org:delete`, and `keys:manage` while keys are on) and `"*"` cannot be given: they guard
  Auth-Core's own API, which never accepts a key.
```

3. Before `## The audit trail`, add the section:

```markdown
## Company admins manage their own keys

Spec 0021. While keys are on, a member of a company who holds the built-in permission `keys:manage` lists, issues and
revokes the company's keys at `/auth/org/keys`, from a screen of your product (the notes sample's is `/keys`). You no
longer need to issue every key from the CLI.

- **Who holds it.** `keys:manage` is in the catalog only while keys are on. A role that holds `"*"` (the admin role of
  the shipped manifests) holds it at once. If your admin role lists its permissions one by one, add `keys:manage` to that
  default role for new companies; in an existing company, a member whose role holds `"*"` adds it to a role. A company
  with no member holding `"*"` cannot give it to anyone: you issue and revoke its keys with the CLI. With keys off the
  permission does not exist: tokens, `GET /auth/me` and the roles API do not name it, and a role that stores it grants
  nothing until keys are on again (check the roles before you turn keys off and on again).
- **The reserved name.** While keys are off, a manifest that lists `keys:manage` under `permissions` is invalid, and the
  last valid one stays active (`/auth/health` says `Degraded`). While keys are on, listing it there changes nothing.
- **What a member may give.** Only product permissions that the member holds at that moment, read again from the
  database; never a built-in one or `"*"`. The lifetime is 1 to `max_lifetime_days` days, as for `create-key`.
- **Confirming it's them.** Creating a key needs the 5-minute confirmation window of spec 0012: a sign-in or a
  confirmation ("Confirm it's you") in the last five minutes. Listing and revoking do not.
- **The bound.** Members make at most 100 active keys per company; the 101st is refused with `409 key_limit_reached`
  until one is revoked or expires. Your CLI is not bound: a company to which you issue more than 100 active keys gets
  them all, and its members can make none until it has fewer than 100. The list shows every active key and the newest
  100 others.
- **Who made it.** The list shows `created_via` (`cli` or `api`) and, for a key a current member made, that member. A
  key stays when its maker leaves the company or loses the permission: it belongs to the company, and the list says
  "A former member" made it. Revoke it if the company wants it gone.
- **`list-keys`** shows the keys the members made too, with the same columns as before; it has no creator column.
  `revoke-key` stops any key of any company, whoever made it.
- **The key's user** sees nothing different: a key made over HTTP is the same key, verified the same way.
```

4. In `## The audit trail`, replace

```markdown
`api_key.created`, `api_key.revoked` and `api_key.expired` carry `details.key_id`.
```

with

```markdown
`api_key.created`, `api_key.revoked` and `api_key.expired` carry `details.key_id`. `api_key.created` and
`api_key.revoked` also carry `details.via`: `cli` for your commands, `api` for a member's, whose account id is then in
`actor_user_id`.
```

Check: `grep -n "^## Company admins manage their own keys" docs/operations/api-keys.md` prints one line, and the anchor
`#company-admins-manage-their-own-keys` is the heading's GitHub anchor (lower case, spaces to `-`).

- [ ] **Step 3: The Angular guide**

In `docs/integration/angular.md`, before `## The limits and an outage (spec 0008)`, add:

```markdown
## API keys (spec 0021)

With keys on (the manifest's `api_keys` block), a member who holds `keys:manage` can manage the company's API keys from your app. The
sample's `/keys` ([`pages/keys.ts`](../../samples/notes-web/src/app/pages/keys.ts)) lists the keys with "Revoke", and has a form "Create a
key".

- **When to show the way in.** `GET /auth/me` says `org_kind` `organization` and its `permissions` hold `keys:manage`. With keys off the
  permission does not exist, so no other call is needed.
- **The three endpoints**, under the company API's prefix `/auth/org`, which the interceptor already gives the token (step 3):
  `GET /auth/org/keys` (`{"keys":[...],"max_lifetime_days":n,"active_limit":n}`, each key with its `id`, `label`, `permissions`, `state`,
  `created_at`, `expires_at`, `revoked_at`, `created_via` and `created_by`: `{"user_id","email"}` of a current member, or `null`),
  `POST /auth/org/keys` (`{"label","permissions","days"}`, answering `201` with the `key`) and `DELETE /auth/org/keys/{id}` (`204`, also
  for a key that is already revoked).
- **The window.** The creation needs the refresh cookie too (it goes along by itself, `Path=/auth`) and the confirmation window of the
  settings screen: read `GET /auth/me` first, and when `confirmed_until` is `null` or past, open "Confirm it's you"
  ([`pages/confirm-dialog.ts`](../../samples/notes-web/src/app/pages/confirm-dialog.ts)). After a password the creation goes on at once;
  after "Confirm with {Provider}" the browser comes back to `/keys` with the window open, and the person clicks "Create" again. A `403
  confirmation_required` opens the dialog too. Listing and revoking need no window.
- **The key, once.** Show the `key` of the `201` with "Copy this key now. You will not see it again." Keep it in the component's memory
  only: never in storage, a cookie, the URL, the router's navigation state or the history entry. "Done", leaving the screen or a reload
  drops it.
- **The form.** Offer as checkboxes the product permissions the member holds (their `permissions` without the five built-in ones), and a
  lifetime from 1 to `max_lifetime_days`. When the list holds `active_limit` active keys, show "This company has the most active keys it
  may have. Revoke one first." instead of the form.
- **The answers**, one sentence each: `400 invalid_label`, `400 invalid_permissions`, `400 invalid_lifetime`, `403 permission_not_held`
  (read `GET /auth/me` again), `409 key_limit_reached`; `401 session_required` signs the person out as on the settings screen; `403
  permissions_changed`, `403 forbidden` and `404 not_found` as on the team screen; `429` with the wait.
- **The return screen** gains the target `confirm_keys`: a `reauth` return with its flag sends the confirmation and opens `/keys`, and
  nothing else.
```

Check (from `samples/notes-web`): `npm run check:docs`
Expected: exit 0 (the guide still has its seven step headings; the two links and the code spans exist after Task 8).

- [ ] **Step 4: The manifests' comments**

In `samples/notes-api/auth.yaml` (LF), replace the comment

```yaml
# api_keys       API keys of programs (spec 0020): the operator issues a key for one company with the CLI (create-key), and
#                GET/POST /api/notes and GET /api/notes/{id} take it; DELETE /api/me and DELETE /api/org stay people only.
#                Needs the verifier secret on both sides (AUTH_API_KEYS_VERIFIER_SECRET in .env). Keys live 90 days at most.
```

with

```yaml
# api_keys       API keys of programs (spec 0020): the operator issues a key for one company with the CLI (create-key), and
#                GET/POST /api/notes and GET /api/notes/{id} take it; DELETE /api/me and DELETE /api/org stay people only.
#                Needs the verifier secret on both sides (AUTH_API_KEYS_VERIFIER_SECRET in .env). Keys live 90 days at most.
#                A company's admin issues, lists and revokes its keys too, on the web sample's /keys (spec 0021): "*" holds
#                the built-in keys:manage while keys are on.
```

In `deploy/auth.yaml` (LF), replace

```yaml
# permissions    the permissions the product's code checks. Four more are built in and always in the catalog:
#                members:manage, roles:manage, org:manage and org:delete (they guard the company API itself).
```

with

```yaml
# permissions    the permissions the product's code checks. Four more are built in and always in the catalog:
#                members:manage, roles:manage, org:manage and org:delete (they guard the company API itself); a fifth,
#                keys:manage, is in it while api_keys is on (spec 0021). With api_keys off, listing keys:manage here is invalid.
```

and replace

```yaml
# api_keys       API keys of programs (spec 0020): "enabled: true" lets the operator issue keys (create-key) that a product's backend
#                checks at POST /auth/keys/verify. It needs the verifier secret (Auth:ApiKeys:VerifierSecret;
#                AUTH_API_KEYS_VERIFIER_SECRET): without it /auth/health says "Degraded" and no key works. max_lifetime_days
#                bounds create-key's --days (1 to 365, 90 when absent). Without the block keys are off.
```

with

```yaml
# api_keys       API keys of programs (spec 0020): "enabled: true" lets the operator issue keys (create-key) that a product's backend
#                checks at POST /auth/keys/verify, and lets the company's members who hold keys:manage issue, list and revoke them
#                at /auth/org/keys (spec 0021). It needs the verifier secret (Auth:ApiKeys:VerifierSecret;
#                AUTH_API_KEYS_VERIFIER_SECRET): without it /auth/health says "Degraded" and no key works. max_lifetime_days
#                bounds a key's lifetime in days, from the CLI or the API (1 to 365, 90 when absent). Without the block keys are off.
```

Check: the manifests still parse. Run the two classes that read the shipped manifests: build, then
`dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*ShippedConfigurationTests" --filter-class "*ApiKeyShippedFilesTests" -maxThreads 2`.
Expected: green.

- [ ] **Step 5: The README**

In `README.md`:

1. In `## Why use it`, replace

   `A company's script, job or MCP client calls your backend with a long-lived key that the operator issues from the CLI, for one company, with chosen permissions and an expiry.`

   with

   `A company's script, job or MCP client calls your backend with a long-lived key that the operator issues from the CLI, or the company's own admins issue from a screen of your product, for one company, with chosen permissions and an expiry.`

2. In `## What it adds to run`, replace

   `API keys for programs: turning them on, issuing, handing over, listing and revoking a key, and finding a leaked one.`

   with

   `API keys for programs: turning them on, issuing, handing over, listing and revoking a key, finding a leaked one, and what company admins manage themselves.`

- [ ] **Step 6: The decisions log**

In `docs/decisions-log.md`:

1. In `### D9. CLI-only issuing in 0.5.0`, after the line `- **Undo:** add it in a later spec.`, add:

```markdown
- **Reversed by spec 0021 (0.6.0):** company admins issue keys over HTTP at `/auth/org/keys`; see D37.
```

2. At the end of the file, add:

```markdown
## Company admins manage their own keys (issue #11, spec 0021), 2026-12-04

Decisions D50 to D53 are the owner's (2026-12-04); D37 to D49 were taken in the spec and reviewed with it.

### D37. The endpoints live in the company API, under `/auth/org/keys`

- **Chosen:** the same access check, company lock and answers as invitations, members and roles. Reverses D9.
- **Rejected:** a separate `/auth/keys` tree (access rules of its own, beside the verification path whose caller is a backend).
- **Undo:** move the three handlers; the service does not depend on the prefix.

### D38. The grant rule reads the database under the company lock and answers `permission_not_held`

- **Chosen:** the permissions `CompanyGuard.EnterAsync` reads after the lock, so a demotion committed before the lock is seen.
- **Rejected:** the token's `permissions` claim (up to 10 minutes stale); a new code with the same meaning.
- **Undo:** none needed; a stricter read only refuses more.

### D39. The field refusals reuse the codes of `create-key`

- **Chosen:** `invalid_label`, `invalid_permissions`, `invalid_lifetime`, so a refusal means the same from the CLI and the API.
- **Rejected:** `invalid_request` for all three (the screen could not name the field).
- **Undo:** none; the codes are part of the contract from 0.6.0.

### D40. `keys:manage` is in the catalog only while keys are on

- **Chosen:** off, every answer stays as in 0.5.0 (the catalog, tokens, `GET /auth/me`), and a frontend learns that keys are on from the
  caller's permissions.
- **Rejected:** always in the catalog (every `*` admin of a product without keys would gain a permission for unmapped screens).
- **Undo:** make `PermissionCatalog` ignore the switch.

### D41. The name `keys:manage` is reserved while keys are off

- **Chosen:** while keys are off, a manifest that lists that name under `permissions` is invalid, so a later switch-on cannot turn a
  product's own permission into key management. While keys are on, listing it changes nothing.
- **Risk:** a 0.5.0 manifest that declares that exact name becomes invalid on upgrade; the changelog says so.
- **Undo:** drop the check in `ManifestParser`; then a product's own `keys:manage` would gain key management at switch-on.

### D42. Revoking needs only `keys:manage`

- **Chosen:** no confirmation window and no grant rule: taking access away grants nothing, and a leaked key must be stoppable at once.
- **Residual:** script in a key manager's page can revoke the company's keys (noisy, audited, undone by issuing new keys).
- **Undo:** add the window check to the revocation.

### D43. At most 100 active keys made by members per company; the list shows the active keys and the newest 100 others

- **Chosen:** constants, not settings. The CLI is not bound.
- **Rejected:** no bound; a setting.
- **Undo:** raise the constants in `OrgKeyService`.

### D44. The list shows the permissions verification grants now

- **Chosen:** the stored names the catalog still holds, so the screen never promises a permission the key no longer has; `list-keys`
  keeps the stored names.
- **Undo:** list the stored names.

### D45. `created_by` names only a current member; `created_via` tells the operator's keys from members'

- **Chosen:** the address is read from the current membership; the audit row keeps the actor's id.
- **Rejected:** copying the creator's address into the key row (a personal address kept after the account's deletion).
- **Undo:** none needed.

### D46. Verification, the key and the package do not change

- **Chosen:** a key made over HTTP is the same key; ADR 0005 holds as is.
- **Undo:** not applicable.

### D47. The window is checked again after the company lock

- **Chosen:** with the clock read there, as the connect and the unlink of spec 0012 do, so a window that closes while the request waits
  does not let it through.
- **Undo:** none needed.

### D48. No mail when a key is created or revoked

- **Chosen:** the audit row names the member, and the list shows every key with who made it. Residual risk 82.
- **Rejected for now:** a mail to every key manager (a new mail kind with its own limits and texts).
- **Undo:** a later spec can add the mail.

### D49. The per-IP `general` policy is enough

- **Chosen:** creation is bounded by the window, the grant rule and the active-key bound; the list by D43. `RatePolicies.Classify` stays.
- **Undo:** add a policy for the three paths.

### D50. `keys:manage`, a new built-in permission, guards the three endpoints (owner decision, 2026-12-04)

- **Chosen:** the product's `*` admins manage keys at once, and an admin can give it to a narrower role without letting it rename the
  company. Tokens of `*` roles gain a permission while keys are on.
- **Rejected:** `org:manage` (whoever may rename the company could issue keys, and nobody else could).
- **Undo:** hard once released: roles that were given `keys:manage` would lose it.

### D51. A key stays when its maker leaves the company or loses the permission (owner decision, 2026-12-04)

- **Chosen:** a key is the company's program; the list says "A former member" made it, and the admin decides. Residual risk 83.
- **Rejected:** automatic revocation (removing a member or changing a role would stop their keys within 30 seconds, with no warning).
- **Undo:** a later spec can add a "revoke this member's keys" action at removal.

### D52. Creating a key needs the confirmation window of spec 0012 (owner decision, 2026-12-04)

- **Chosen:** a key outlives the session that made it, so the window limits a script in the page to five minutes after a sign-in or a
  confirmation. Listing and revoking need no window.
- **Rejected:** the permission only; a confirmation at every key.
- **Undo:** remove the window check from the creation.

### D53. The no-log promise for a key pasted into the revocation path holds under the shipped log configuration (owner decision, 2026-12-04)

- **Chosen:** Auth-Core's code never logs it; `appsettings.json` keeps `Microsoft.AspNetCore` at `Warning`, which turns ASP.NET Core's
  request lines off. Residual risk 84.
- **Rejected:** a log floor or a redaction of the framework's request line in code.
- **Undo:** not applicable; an operator who lowers the level accepts the request lines.
```

Check: `grep -c "^### D[0-9]*\." docs/decisions-log.md` prints `53`.

- [ ] **Step 7: The changelog**

In `CHANGELOG.md`, replace

```markdown
## Unreleased

### Fixed
```

with

```markdown
## Unreleased

Company admins manage their own company's API keys ([spec 0021](docs/superpowers/specs/0021-api-keys-self-service.md)): a member who
holds the new built-in permission `keys:manage` lists, issues and revokes the company's keys over HTTP, and the notes sample has a
screen for it. With API keys off the service answers as 0.5.0, but for the OpenAPI fix below.

### Added

- `GET /auth/org/keys`, `POST /auth/org/keys` (`{"label","permissions","days"}`; `201` with the key, once, `Cache-Control: no-store`)
  and `DELETE /auth/org/keys/{id}` (`204`), mapped only while keys are on. The creation needs the confirmation window of spec 0012 and
  the refresh cookie; a member gives a key only product permissions they hold; members make at most 100 active keys per company
  (`409 key_limit_reached`). [`docs/operations/api-keys.md`](docs/operations/api-keys.md), "Company admins manage their own keys".
- The built-in permission `keys:manage`, in the catalog only while keys are on.
- The list names who made each key: `created_via` (`cli` or `api`) and `created_by` (a current member, else `null`). `api_key.created`
  and `api_key.revoked` of a member carry `"via": "api"` and the member as actor.
- The notes sample's "API keys" screen (`/keys`), which shows a new key once and keeps it in memory only; `15-keys.spec.ts`; step 3b
  of `scripts/e2e-api-keys.sh`.

### Changed

- While keys are on, the tokens and `GET /auth/me` of a role that holds `"*"` carry `keys:manage`. A role that lists its permissions one
  by one needs it added to manage keys.
- The name `keys:manage` is reserved: while keys are off, a manifest that lists it under `permissions` is invalid (the last valid
  manifest stays active and `/auth/health` says `Degraded`). A 0.5.0 manifest that declares a product permission of that name stops
  loading on upgrade: rename it before you upgrade.
- A migration adds `CreatedVia` (`cli` for the existing keys) and `CreatedBy` (set to null when the account is deleted) to the key table.

### Fixed
```

Check: `grep -n "^## \|^### " CHANGELOG.md | head -8` shows `## Unreleased`, `### Added`, `### Changed`, `### Fixed`, then `## 0.5.0 -
2026-12-04`.

- [ ] **Step 8: Check the documents**

In `tests/Auth.IntegrationTests/ApiKeyDocsTests.cs`, the theory `No_document_of_the_feature_holds_a_whole_key` guards the documents of
spec 0020 only. After its row `[InlineData("docs/superpowers/plans/0020-acceptance-map.md")]` add:

```csharp
    [InlineData("docs/superpowers/specs/0021-api-keys-self-service.md")]
    [InlineData("docs/superpowers/plans/0021-api-keys-self-service.md")]
    [InlineData("docs/superpowers/plans/0021-acceptance-map.md")]
    [InlineData("docs/integration/angular.md")]
```

Run: build, then `dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*ApiKeyDocsTests" -maxThreads 2`.
Expected: all green. Teeth: paste a string of the key pattern (`authcore_` + 16 lowercase letters or digits + `_` + 43 letters or
digits, made up during the run, never committed) into `docs/integration/angular.md`; the new row goes red; remove it.

Run: `python.exe scripts/check-docs.py`
Expected: exit 0. If it names a link or a heading of this task, fix the text; if it names a file of another task, stop and report.

Run the line-ending checks at the top of this task and the unicode scan of the Global Constraints on the nine files.

- [ ] **Step 9: Hand back** (the orchestrator commits `docs: company admins manage their own API keys (spec 0021)`)

---

### Task 11: Final verification on a clean stack

Criteria 18 and 19. Nothing is written here unless a check fails; a failure goes back to the task that owns the code (stop and report
which check, which line, and the first failing assertion).

**Files:**
- No file changes. If a check fails, stop and report; the orchestrator sends the finding to the owning task's implementer.

**Interfaces:**
- Consumes: everything of Tasks 1 to 10.
- Produces: the evidence of criteria 18 and 19 for the PR body (suite counts on Windows and Linux, the three end-to-end passes, the teeth of
  Task 9).

- [ ] **Step 1: Build and the whole suite on Windows**

Run (PowerShell, after the setup line of the Global Constraints):

```powershell
dotnet build Auth-Core.slnx -warnaserror -v q -nologo -maxcpucount:2
dotnet test tests/Auth.IntegrationTests --no-build -- -maxThreads 2
```

The suite runs about 25 minutes: start it in the background. Expected: 0 warnings, 0 failed, 0 skipped. Write down the counts of passed
tests before (on `f4dbfeb`, from the PR of spec 0020 or by one run on `main`) and after.

- [ ] **Step 2: The whole suite on Linux**

Run (Git Bash, in the background):

```bash
scripts/test-linux.sh
```

Expected: exit code 0, the same counts as step 1. A test that fails only on Linux and names Npgsql timeouts is the known re-run class: run
that class alone once (`scripts/test-linux.sh --filter-class "*<Class>"`); if it fails again, stop and report.

- [ ] **Step 3: The sample**

Run (PowerShell):

```powershell
cd samples/notes-web; npm test; npx ng lint; npm run build; npm run check:docs; cd ../..
cd samples/notes-web; npx tsc -p e2e/tsconfig.json --noEmit; cd ../..
```

Expected: every spec passes (the new `keys.spec.ts` included), lint clean, the build succeeds, `check:docs` exits 0, `tsc` prints nothing.

- [ ] **Step 4: The documents**

Run (Git Bash): `python.exe scripts/check-docs.py`. Expected: exit code 0.

- [ ] **Step 5: The browser end to end on clean stacks (criterion 18)**

Run (Git Bash, from the repo root, `.env` and `.secrets/` as in the script's header; in the background, it takes about 20 minutes):

```bash
scripts/e2e-web.sh
```

The script removes its stack and volumes before each browser project and stops it at the end. Expected: `PASS chromium` and
`PASS webkit`; `15-keys.spec.ts` runs in both. A failure keeps nothing: rerun with `E2E_KEEP_RESULTS=1` to look at the screenshot, and
remove `samples/notes-web/test-results/` afterwards (it can show emails).

- [ ] **Step 6: The HTTP end to end and the regression on a clean stack (criterion 18)**

Run (Git Bash, from the repo root):

```bash
export COMPOSE_PROJECT_NAME=auth-core-notes
C="docker compose -f deploy/docker-compose.yml -f samples/notes-api/compose.yml -f tests/Auth.FakeOidc/compose.yml --env-file .env"
$C down -v
scripts/e2e-api-keys.sh
$C down -v
scripts/e2e-notes.sh
$C down -v
```

Expected: each script ends with its pass line and exit code 0; `e2e-api-keys.sh` prints the pass line of step 3b and the measured seconds
of both revocation delays (each at most 35).

- [ ] **Step 7: The teeth of Task 9**

Each change below is made by hand, the named check is run and seen to fail, and the change is undone (`git diff` empty afterwards):

1. In `src/Auth.Server/ApiKeys/OrgKeyService.cs`, comment out `key.RevokedAt = clock.GetUtcNow();` (the endpoint still answers `204`):
   step 3b of `scripts/e2e-api-keys.sh` fails at "the revoked key is still accepted" (run the script on a clean stack as in step 6).
2. In `samples/notes-web/src/app/pages/keys.ts`, add `sessionStorage.setItem('k', fresh.key)` where the creation stores the new key:
   the first test of `15-keys.spec.ts` fails at the storage check (`E2E_PROJECTS=chromium scripts/e2e-web.sh`).
3. In `samples/notes-web/src/app/pages/notes.ts`, make `canManageKeys` `computed(() => true)`: the viewer test of `15-keys.spec.ts` fails
   at the absent `keys-link` (`E2E_PROJECTS=chromium scripts/e2e-web.sh`).

After the three, run step 5 and step 6 again on clean stacks only if a file outside the three above changed.

- [ ] **Step 8: The scans**

Run (Git Bash): the unicode scan of the Global Constraints over every file the branch changed
(`git diff --name-only main...HEAD -- '*.cs' '*.ts' '*.md' '*.yaml' '*.sh' '*.json' '*.html' '*.scss'`), and
`bash scripts/secret-scan.sh`. Expected: `clean`, and the secret scan exits 0.

Then the line endings: for every changed file, CRLF files have only CRLF and LF files have no `\r`:

```bash
for f in $(git diff --name-only main...HEAD); do python.exe -c "import sys; b=open(sys.argv[1],'rb').read(); n=b.count(b'\n'); r=b.count(b'\r\n'); print(sys.argv[1], 'CRLF' if r==n and n else ('LF' if r==0 else 'MIXED'))" "$f"; done | grep MIXED
```

Expected: nothing printed. Compare each `LF`/`CRLF` with the file on `main` (`git show main:<file>`); a new file follows `.gitattributes`
and its neighbours.

- [ ] **Step 9: Report** (no commit): the counts of steps 1 and 2, the pass lines of steps 5 and 6, the three teeth seen red, and the scans.
The orchestrator copies them into the PR body.

---

### Task 12: Release 0.6.0 (owner-gated)

The release condition of `CLAUDE.md` and the order of `docs/operations/releases.md`. Steps 1 to 6 are done on the feature branch, as for
0.5.0 (`868922e`), and go into the same PR. Steps 7 to 11 publish: each one waits for the owner's explicit yes in chat, and the owner may
do them by hand. There is no 0.5.1: the OpenAPI bearer fix already under `## Unreleased` ships in 0.6.0. The Python package does not change
(`python-v0.2.0` stays; no `python-v*` tag).

**Files:**
- Modify: `CHANGELOG.md` (the heading and the intro line)
- Modify: `README.md:7, 38`
- Modify: `deploy/.env.prod.example:9`
- Modify: `deploy/docker-compose.prod.yml:50`
- Modify: `docs/deployment/vps.md:35-38, 42, 72`
- Modify: `site/src/data/version-summaries.en.json` (by hand), `version-summaries.{pl,de,fr,es,uk}.json`, `site/i18n/i18n.lock.json`,
  and the lesson files the skill writes (`tools/i18n/kb/lessons.md`, `site/i18n/lessons.md`, `site/i18n/memory/pl.jsonl`): by `/translate`

**Interfaces:**
- Consumes: the `## Unreleased` section that Task 10 wrote (spec 0021 plus the OpenAPI fix).
- Produces: tag `v0.6.0`, image `ghcr.io/mckcieply/auth-core:0.6.0` and `:latest`, the GitHub release `v0.6.0`.

- [ ] **Step 1: The changelog**

In `CHANGELOG.md`, the date is the day of the release commit (`YYYY-MM-DD`, real date). Replace

```markdown
(`v0.5.0` for the service and its image; `python-v0.2.0` for the Python package in `clients/python/`).

## Unreleased
```

with

```markdown
(`v0.6.0` for the service and its image; `python-v0.2.0` for the Python package in `clients/python/`).

## 0.6.0 - YYYY-MM-DD
```

Nothing else in the section changes. No test pins `## Unreleased` (`git grep -n "Unreleased" tests` prints nothing); `ApiKeyDocsTests`
pins `## 0.5.0 - 2026-12-04`, which stays.

Check: `python.exe scripts/release-notes.py v0.6.0 | head -5` prints the first lines of the section (the script reads the heading
`## 0.6.0 - `; it exits 1 when there is none).

- [ ] **Step 2: The version in the README, the deployment files and the guide**

Replace `0.5.0` by `0.6.0` on exactly these lines, nowhere else:

- `README.md:7`: `> **Version 0.6.0.** Image \`ghcr.io/mckcieply/auth-core:0.6.0\` ...` (both numbers on the line)
- `README.md:38`: `- Version 0.6.0. ...`
- `deploy/.env.prod.example:9`: `AUTH_CORE_VERSION=0.6.0`
- `deploy/docker-compose.prod.yml:50`: `(for example 0.6.0)`
- `docs/deployment/vps.md:35, 36, 38`: the three `.../v0.6.0/deploy/...` URLs; `:42`: `auth-core:0.6.0`; `:72`: `` `0.6.0` ``

Use `python.exe` with `bytes.replace` on each file, keeping its line endings (the deploy files are LF, the others CRLF). Check:
`git grep -n "0\.5\.0" -- README.md deploy/ docs/deployment/vps.md` prints nothing, and `git diff --stat -- README.md deploy/ docs/deployment/vps.md` shows 4 files, 9 insertions and 9 deletions
(the changelog of step 1 is not in that count).

- [ ] **Step 3: The English summary**

In `site/src/data/version-summaries.en.json`, add as the first entry (newest first), keeping the file's line endings:

```json
  "0.6.0": "Company admins can issue, list and revoke their company's API keys themselves, from a screen in the app, without the operator. A key never carries more than the admin who makes it holds, and making one needs a sign-in or a confirmation from the last five minutes.",
```

Check: `python.exe -c "import json,sys; d=json.load(open(sys.argv[1],encoding='utf-8')); print(list(d)[:2])" site/src/data/version-summaries.en.json`
prints `['0.6.0', '0.5.0']`.

- [ ] **Step 4: The five translations**

Run `/translate` in a Claude Code session (the procedure is `tools/i18n/skill.md`). It writes the `"0.6.0"` entry of
`version-summaries.{pl,de,fr,es,uk}.json`, checks them with a reader of each language, locks them in `site/i18n/i18n.lock.json`, and adds
the lessons it learned. Do not write the five by hand.

- [ ] **Step 5: The owner approves the Polish**

The skill shows the Polish diff and waits. The owner's yes, or their own wording, is the only approval; a changed wording is locked and
remembered by the skill, as in `2a215dc`.

- [ ] **Step 6: The site checks, then hand back**

Run (in `site/`): `npm run i18n -- check` (exit code 0; warnings may be listed) and `npm run build` (exit code 0). Then
`python.exe scripts/check-docs.py` from the root, the build and `--filter-class "*ApiKeyDocsTests"` and `"*ShippedConfigurationTests"`.

Hand back (the orchestrator commits `chore: release 0.6.0, company admins manage their own API keys`, with a body that names the files of
steps 1 to 4, and pushes the branch after the owner's OK; the PR body gets the counts of Task 11).

- [ ] **Step 7: The merge (owner)**

The owner merges the PR to `main`. Nothing below starts before the merge commit is on `origin/main`.

- [ ] **Step 8: The tag (owner's yes)**

```bash
git fetch origin && git checkout main && git pull --ff-only
git -c user.name=Alex -c user.email=<the owner's commit address> tag -a v0.6.0 -m "Auth-Core 0.6.0" <merge-commit>
```

- [ ] **Step 9: The image (owner pushes)**

Build from the tag in a scratch worktree, so that nothing of the working tree gets in:

```bash
git worktree add /c/rel v0.6.0 && cd /c/rel
docker build -f src/Auth.Server/Dockerfile --build-arg VERSION=0.6.0 --build-arg REVISION=$(git rev-parse HEAD) \
  -t ghcr.io/mckcieply/auth-core:0.6.0 -t ghcr.io/mckcieply/auth-core:latest .
docker image inspect ghcr.io/mckcieply/auth-core:0.6.0 --format '{{json .Config.Labels}}'
docker run --rm ghcr.io/mckcieply/auth-core:0.6.0 admin; echo "exit $?"
cd - && git worktree remove /c/rel
```

Expected: the labels name the licence `BUSL-1.1`, the version `0.6.0` and the revision of the merge commit; the `admin` call without a
command exits `2`. The owner pushes both tags (Git Bash, after `docker login ghcr.io` with a classic token that has `write:packages`):
`docker push ghcr.io/mckcieply/auth-core:0.6.0` and `docker push ghcr.io/mckcieply/auth-core:latest`. Then an anonymous
`docker buildx imagetools inspect ghcr.io/mckcieply/auth-core:0.6.0` and `...:latest` show the same digest.

- [ ] **Step 10: Push and the GitHub release (owner's yes)**

```bash
git push origin main v0.6.0
python scripts/release-notes.py v0.6.0 > /tmp/notes.md
gh release create v0.6.0 --verify-tag --title "$(python scripts/release-notes.py --title v0.6.0)" --notes-file /tmp/notes.md --latest
```

The site rebuilds on the push; its Versions page shows 0.6.0 in the six languages.

- [ ] **Step 11: After the release**

Check: `gh release view v0.6.0 --json tagName,isLatest --jq '.tagName + " " + (.isLatest|tostring)'` prints `v0.6.0 true`; the README
badge shows `v0.6.0`. An operator who upgrades reads the changelog's "Changed" first: a manifest that lists `keys:manage` with keys off is
refused (the last valid manifest stays active, `/auth/health` says `Degraded`), and the migration adds two columns (back up first, `docs/deployment/vps.md`, "Upgrading to a new version").
