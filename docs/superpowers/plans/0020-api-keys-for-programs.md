# API keys for programs: implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:subagent-driven-development (one implementer per task, in the
> order of the table below). Each task is test-first: write the tests, watch them fail, write the code, watch them pass.

- **Plan:** 0020
- **Date:** 2026-12-04
- **Author:** Alex
- **Spec:** [0020-api-keys-for-programs.md](../specs/0020-api-keys-for-programs.md). The spec wins: where this plan and the
  spec disagree, follow the spec and report the disagreement.
- **Based on:** `7b36ef4` (merge of the spec, #12)
- **Acceptance map:** [0020-acceptance-map.md](0020-acceptance-map.md)
- **Branch:** `feat/0020-api-keys`
- **Spec/code mismatches found while planning** (none changes behaviour or security):
  1. The spec's Documents section asks for `CHANGELOG.md` "0.5.0"; this run releases later and does not bump the server
     version. The plan writes the entry under `## Unreleased` and names the four audit kinds there (D27); the release
     renames the heading.
  2. ADR 0005, the "Amended by ADR 0005" line of ADR 0003, the `docs/design.md` exception and `docs/decisions-log.md`
     already exist on this commit (they came with the spec). Task 13 checks them and adds only the plan's decisions to
     the log.
  3. The spec says the timing test works "as `LoginTimingTests`". `LoginTimingTests` counts hasher calls; it has no
     medians. The timing test of this plan measures medians itself (criterion 11 asks for medians) and pins
     `FixedTimeEquals` by a source scan (D21).

## Goal

A company's program (a script, a job, an MCP client) calls a product backend with a long-lived API key that the operator
issues from the CLI. The backend asks Auth-Core whether the key is active (introspection) and gets the company, the
permissions and how long it may cache the answer. Feature off is exactly 0.4.0.

## Architecture

- **Server (`src/Auth.Server/ApiKeys/`, namespace `Auth.Server.ApiKeys`).** `Auth.Server.Keys` is the signing-key
  namespace, so the new code gets its own. The manifest block `api_keys` switches the feature; `ApiKeyFeature` reads the
  verifier secret only while it is on. The CLI gains `create-key`, `revoke-key`, `list-keys` through a scoped
  `ApiKeyCommands`. `POST /auth/keys/verify` is mapped only when the manifest turns the feature on at start (D17), so
  while it is off the path is an unmapped path in every respect. A refusal limit (`ReservingLimiter`) reserves a slot before the lookup and refunds it on success. A hosted service
  records expiries once a minute.
- **Store.** Table `ApiKeys` (EF, PascalCase like the other tables), migration `AddApiKeys`. Only the SHA-256 of the whole
  key is stored.
- **Audit.** Four kinds (33 to 37); `AuditEntry` gains `ClientIp` so a verification row records the end client.
- **Python package.** `_keys.py` holds the key pattern, the cache, the refusal counters and the call; `_core.py` gains
  `allow_keys`, `current_caller` and the constructor arguments.
- **Sample and deploy.** The notes sample takes keys on its three notes routes; the compose files pass the secret; a new
  e2e script drives the Goal sequence.

## Tech Stack

.NET 10 minimal APIs, ASP.NET Identity, OpenIddict, EF Core with Npgsql (PostgreSQL 16), YamlDotNet, xUnit v3 with
Testcontainers and `FakeTimeProvider`; Python 3 with FastAPI, PyJWT and pytest; bash with Docker Compose.

## Global Constraints

- **Implementers never commit.** Each task hands its work back uncommitted; the orchestrator reviews and commits as
  `Alex` with no trailers, using the subject the task proposes.
- **A changed test is changed, not deleted.** The only existing tests this plan changes are the count pins named in the
  task table ("Contract counts that change") and `AssertNoSecretsAsync`, which criterion 20 extends. Any other existing
  test that turns red is a stop condition: report it, do not edit it.
- **Teeth.** For every new test, the task names the change to the code that turns it red. Make that change once, see
  the test fail, undo it.
- **Line endings.** Keep each file's endings. `.gitattributes` forces LF for `*.sh`, `*.py`, `*.yml`, `*.yaml`, `*.toml`,
  `*.txt`, `Dockerfile` and `Caddyfile`; C# and Markdown are CRLF in the working tree. `deploy/auth.yaml` and
  `samples/notes-api/auth.yaml` must hold no `\r` (`ManifestOrgCreationTests` checks it). Never use `sed -i` (it strips
  CR); edit with the Edit tool or with Python on bytes.
- **Public repository.** No personal facts, no company names other than the test fixtures already in the code, nothing
  about why a consumer app exists ("a second consumer app" is the only description allowed). A full API key is never
  written in a file: tests build keys at run time with `ApiKeyFormat.NewKey()` or `"authcore_" + id + "_" + secret`.
- **Feature off = 0.4.0.** No existing test changes because of the feature, except the counts the on case adds.
- **Stop and report** instead of improvising when: a test outside the task's list turns red and the cause is not in
  the task's diff; the spec and this plan disagree on behaviour or security; the task grows past its files.
- **Commands** (PowerShell, from the worktree root):
  ```
  $env:Path += ';C:\Program Files\dotnet'; $env:DOCKER_HOST='npipe://./pipe/dockerDesktopLinuxEngine'
  dotnet build Auth-Core.slnx -warnaserror -v q -nologo -maxcpucount:2
  dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*ApiKeyCliTests" -maxThreads 2
  ```
  Run one class (or a short list) at a time; the whole suite only in Task 14.
- **Unicode scan** of every file a task writes (it must print `clean`):
  ```
  python -c "import sys,unicodedata as u; bad=[(f,i,hex(ord(c))) for f in sys.argv[1:] for i,c in enumerate(open(f,encoding='utf-8').read()) if (u.category(c)=='Cc' and c not in '\t\r\n') or 0xFDD0<=ord(c)<=0xFDEF or (ord(c)&0xFFFE)==0xFFFE or ord(c)>0xFFFF]; print(bad or 'clean')" <files>
  ```

## Checked on this code before the plan was written

Every anchor below was read on `7b36ef4`.

- `ManifestParser` deserializes into `ManifestDocument` with `UnderscoredNamingConvention` and duplicate-key checking;
  an unknown key is a `YamlException`, so an unknown key inside a new `ApiKeysDocument` is already an error. A typed
  `bool` would accept YAML spellings the spec refuses, so `enabled` is read as text and its style (plain, untagged) is
  checked on the event stream by a walker before deserializing, as `StructureError` already does for anchors.
- `Manifest.ToJson` writes each newer block only when it is on (`OrgCreation ? ... : null`), and `FromJson` reads a
  missing member as off. The new `ApiKeys` member follows the same rule, so a 0.4.0 row reads as off.
- `ManifestHolder` is set once by `ManifestActivator.ActivateAsync` before the host serves; the CLI activates too.
- `AdminCli` builds `WebApplication.CreateBuilder([])`, registers `AddAuthPersistence`, `TimeProvider.System`,
  OpenIddict core and `AddTenancy`, activates the manifest and resolves `OperatorCommands` from a scope.
  `TenancyServices.AddTenancy` registers `AuditLog` and `OperatorCommands` as scoped: `ApiKeyCommands` goes there.
- `AuditLog.Stage(entry, actor)` adds to the context without saving; `WriteAloneAsync` writes in its own scope.
  `Actor.Operator` adds `via: cli`. The row's `ClientIp` comes from `ClientAddress.Text(http.HttpContext)`.
- `Outcome` / `Outcome<T>` (`Tenancy/Outcome.cs`): `Outcome.Ok(value)`, `Outcome.Fail<T>(code)`, `.Succeeded`,
  `.Value`, `.Without`. `TenancyErrors.StatusOf` throws for an unknown code, so the new codes live in `ApiKeyErrors` and
  never pass through it.
- `RateLimitMiddleware` classifies with `RatePolicies.Classify(method, path)`; `RatePolicyTests` and
  `RatePolicySignupTests` call it with two arguments, so the new argument is optional.
- `JsonCharsetGuard.Applies(HttpRequest)` and `Applies(method, path)` decide the 415; `OpenApiSetup` uses the second.
- `OpenApiHardeningTests` pins 43 operations and 30 operations with a documented error body (lines 138 and 172); the 503
  set is refresh and switch. The on case is 44 / 31 and adds verify to the 503 set; the off case is unchanged.
- `AuditKinds.All` holds 33 kinds; `AuditProviderFlowsTests:40`, `AuditSettingsFlowsTests:60` and `OrgCreateTests:134`
  pin 33.
- `AuthAppFactory` is mutable (`WithSetting` returns `this`); it pins blank values for settings a machine variable could
  set. `OperatorCli.RunAsync` runs `AdminCli.RunAsync` with the factory's connection string and manifest path.
- `AuditTestBase.AssertNoSecretsAsync` looks at five columns; criterion 20 extends it to every column.
- Latest migration: `20261124083738_AddSessionStatesAndNotificationMails`.
- Python: `auth_core_fastapi/_core.py` (`AuthCore`, `current_user`, `require_permission`), `_principal.py` (frozen
  slotted dataclass), `_errors.py` (`AuthError`), `_jwks.py` (`_open`, `_download`, `TIMEOUT_SECONDS`, `MAX_BYTES`).
  `__version__ = "0.1.1"` is pinned by `test_metadata.py`.
- Sample: `app.py` routes, `settings.py` (`Settings.from_env`), `compose.yml`, `Dockerfile` CMD, `Caddyfile`
  (`reverse_proxy notes-api:8000`, no `trusted_proxies`, so Caddy sets `X-Forwarded-For` to the address it saw).

## Review Focus

1. The verify order: method, charset, availability, verifier header, body, refusal reservation, lookup. A slip here is
   an oracle or a bypass of the limit.
2. Byte-identical refusals: one `ActiveFalse` result, no header that differs by reason.
3. The refusal limit is reserved before the lookup and refunded only on success; the overflow partition is shared.
4. Feature off: verify is the unmapped-path answer for every method, and the verifier secret is never read.
5. No key, secret or verifier secret in a log, an audit row, CLI stderr or a test file.

## File Structure

New (server): `src/Auth.Server/ApiKeys/` `ApiKeyErrors.cs`, `ApiKeyFormat.cs`, `ApiKeySettings.cs`, `ApiKeyFeature.cs`,
`ApiKeyHealthCheck.cs`, `ApiKeyCommands.cs`, `ApiKeyPaths.cs`, `ApiKeyStore.cs`, `ApiKeyAddress.cs`, `ReservingLimiter.cs`,
`KeyedAuditDedup.cs`, `ApiKeyLimits.cs`, `ApiKeyVerifier.cs`, `ApiKeyEndpoints.cs`, `ApiKeyExpiryRecorder.cs` (the recorder and its hosted service);
`src/Auth.Server/Tenancy/ApiKeysOption.cs`; `src/Auth.Infrastructure/Persistence/ApiKey.cs`; migration `AddApiKeys`.

New (tests, `tests/Auth.IntegrationTests/`): `ManifestApiKeysTests.cs`, `ApiKeySettingsTests.cs`,
`ApiKeyFeatureTests.cs`, `ApiKeyFormatTests.cs`, `ApiKeyTableTests.cs`, `ApiKeyCliTests.cs`, `ApiKeyCliRefusalTests.cs`,
`ReservingLimiterTests.cs`, `ApiKeyAddressTests.cs`, `ApiKeyVerifyTests.cs`, `ApiKeyVerifyRefusalTests.cs`,
`ApiKeyVerifierHeaderTests.cs`, `ApiKeyOpenApiTests.cs`, `ApiKeyExpiryTests.cs`, `ApiKeyRefusalLimitTests.cs`,
`ApiKeyTimingTests.cs`, `ApiKeyRateLimitTests.cs`, `ApiKeyReachTests.cs`, `ApiKeyFeatureOffTests.cs`,
`ApiKeyAuditTests.cs`, `ApiKeyLogTests.cs`, `ApiKeyShippedFilesTests.cs`, `ApiKeyDocsTests.cs`; `Infrastructure/ApiKeyTestBase.cs`.

New (Python): `clients/python/src/auth_core_fastapi/_keys.py`; `clients/python/tests/test_api_keys.py`,
`test_api_keys_core.py`, `test_api_keys_logging.py` (`tests/test_keys.py` already exists: the JWKS key rotation, left
alone); `samples/notes-api/tests/test_api_keys.py`.

New (scripts and docs): `scripts/e2e-api-keys.sh`, `.gitleaks.toml`, `docs/operations/api-keys.md`.

Changed: `ManifestParser.cs`, `Manifest.cs`, `AdminArguments.cs`, `AdminCli.cs`, `TenancyServices.cs`,
`AuditEntry.cs`, `AuditKinds.cs`, `AuditLog.cs`, `RatePolicy.cs`, `RateLimitMiddleware.cs`, `JsonCharsetGuard.cs`,
`OpenApiSetup.cs`, `AuthDbContext.cs`, `Program.cs`; tests `AuthAppFactory.cs`, `AuditTestBase.cs`, `OperatorCli.cs` (an overload), `AdminArgumentsTests.cs` and `RatePolicyTests.cs` (new methods only), three count pins;
Python `_core.py`, `_principal.py`, `_errors.py`, `_jwks.py`, `__init__.py`, `tests/helpers.py`, `tests/conftest.py`; sample `app.py`, `settings.py`,
`compose.yml`, `Dockerfile`, `auth.yaml`, `README.md`, `tests/conftest.py`; `deploy/auth.yaml`, `deploy/docker-compose.yml`,
`deploy/docker-compose.prod.yml`, `deploy/.env.prod.example`, `.env.example`, `scripts/secret-scan.sh`,
`scripts/e2e-prod.sh`, `scripts/check-docs.py`, `.gitleaksignore` (only if Task 11's secret scan flags the development
value of `.env.example`), and the docs listed in Task 13.

## The tasks

| # | Task | Depends on | Criteria | Contract counts that change |
| --- | --- | --- | --- | --- |
| 1 | Manifest block, settings, feature switch, health | none | 1, 2 | none |
| 2 | Key format, table, migration | 1 | 3, 5 | none |
| 3 | CLI `create-key`, `revoke-key`, `list-keys`; four audit kinds | 2 | 3, 4, 5, 6, 7 | audit kinds 33 to 37 (three pins) |
| 4 | Refusal limiter, address normalising, dedup | 1 | 13 (unit part) | none |
| 5 | Verify endpoint, rate-limit exemption, OpenAPI on case | 3, 4 | 9, 10, 12, 15, 16 | OpenAPI on case 44 / 31 (new test; off case unchanged) |
| 6 | Expiry recorder | 3 | 8, 16 | none |
| 7 | Security tests: refusal limit, per-IP exemption, timing | 5 | 11, 13, 14 | none |
| 8 | Security tests: reach, feature off, audit columns, logs | 5, 6 | 17, 19, 20, 21 | `AssertNoSecretsAsync` covers every column |
| 9 | Python `_keys.py`: pattern, cache, refusal counters, call | none | 22, 23 (unit part) | none |
| 10 | Python `AuthCore` integration | 9 | 15, 18, 22, 23 | none |
| 11 | Sample backend and deploy files | 10, 5 | 18, 24 (sample part) | none |
| 12 | `scripts/e2e-api-keys.sh` | 11 | 24 | none |
| 13 | Docs, gitleaks rule, CHANGELOG, check-docs | 5, 10, 12 | 25 | none |
| 14 | Orchestrator: full suite on Windows and Linux, Python, check-docs, e2e | all | 26 | none |

Tasks 1 to 8 are C# and run in order (7 and 8 may run beside each other once 6 is in). Tasks 9 and 10 are Python and
touch disjoint files, so they may run beside 2 to 8. Tasks 11 to 13 need both the server and the package.

### Task 1: Manifest block, settings, feature switch, health

**Files**
- Create: `src/Auth.Server/Tenancy/ApiKeysOption.cs`, `src/Auth.Server/ApiKeys/ApiKeySettings.cs`,
  `src/Auth.Server/ApiKeys/ApiKeyFeature.cs`, `src/Auth.Server/ApiKeys/ApiKeyHealthCheck.cs`
- Modify: `src/Auth.Server/Tenancy/ManifestParser.cs`, `src/Auth.Server/Tenancy/Manifest.cs`,
  `src/Auth.Server/Program.cs`, `tests/Auth.IntegrationTests/Infrastructure/AuthAppFactory.cs`
- Test: `tests/Auth.IntegrationTests/ManifestApiKeysTests.cs`, `ApiKeySettingsTests.cs`, `ApiKeyFeatureTests.cs`

**Interfaces this task fixes for later tasks**
- `Manifest.ApiKeys` (never null; `ApiKeysOption.Off` when off), `ApiKeysOption(bool Enabled, int MaxLifetimeDays)`.
- `ApiKeySettings.VerifierSecretKey`, `RefusalsPerMinuteKey`, `RefusalsPerMinute`, `WrongVerifierPerMinute`.
- `ApiKeyFeature.Enabled`, `.Available`, `.VerifierMatches(StringValues)`, `.Start()`, static `IsValidSecret`.
- `AuthAppFactory.WithApiKeys(int? maxLifetimeDays = null)`, `.VerifierSecret`, static `ApiKeysBlock(...)`,
  const `ApiKeysManifest`.

**Flow.** The parser walks the event stream once more before deserializing: it finds the top-level key `api_keys` and
checks its shape and the style of its scalars (plain, untagged), because a typed deserializer would accept spellings the
spec refuses. The deserializer then reads the two values as text, and `Validate` builds the option. `ApiKeyFeature` is a
singleton that reads the secret the first time it is asked, and only if the manifest turns keys on; `Program` asks once
right after the manifest is activated, so the warning is logged at start.

- [ ] **Step 1: Write the failing tests**

`tests/Auth.IntegrationTests/ManifestApiKeysTests.cs`:

```csharp
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Tenancy;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → Manifest: the block <c>api_keys</c> (criterion 1).</summary>
public sealed class ManifestApiKeysTests(PostgresFixture postgres, KeyMaterialFixture keys)
{
    private const string Roles = """
        permissions: [reports:read]
        default_roles:
          admin: ["*"]
          user: [reports:read]
        """;

    private static Manifest Parsed(string yaml)
    {
        var result = ManifestParser.Parse(yaml);
        Assert.Null(result.Error);
        return Assert.IsType<Manifest>(result.Manifest);
    }

    private static string Refused(string yaml)
    {
        var result = ManifestParser.Parse(yaml);
        Assert.Null(result.Manifest);
        return Assert.IsType<string>(result.Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\napi_keys:\n")]
    [InlineData("\napi_keys: ~\n")]
    [InlineData("\napi_keys:\n  enabled: false\n")]
    [InlineData("\napi_keys:\n  enabled: false\n  max_lifetime_days: 30\n")]
    [InlineData("\napi_keys: {enabled: false}\n")]
    public void Absent_empty_or_false_is_off(string tail)
    {
        Assert.False(Parsed(Roles + tail).ApiKeys.Enabled);
    }

    [Fact]
    public void Enabled_true_turns_it_on_with_ninety_days()
    {
        var option = Parsed(Roles + "\napi_keys:\n  enabled: true\n").ApiKeys;

        Assert.True(option.Enabled);
        Assert.Equal(90, option.MaxLifetimeDays);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("30", 30)]
    [InlineData("365", 365)]
    public void The_maximum_lifetime_is_read(string text, int days)
    {
        var option = Parsed(Roles + "\napi_keys:\n  enabled: true\n  max_lifetime_days: " + text + "\n").ApiKeys;

        Assert.Equal(days, option.MaxLifetimeDays);
    }

    [Fact]
    public void A_flow_mapping_is_read()
    {
        Assert.True(Parsed(Roles + "\napi_keys: {enabled: true, max_lifetime_days: 7}\n").ApiKeys.Enabled);
    }

    [Theory]
    [InlineData("True")]
    [InlineData("TRUE")]
    [InlineData("yes")]
    [InlineData("on")]
    [InlineData("1")]
    [InlineData("\"true\"")]
    [InlineData("'true'")]
    [InlineData("''")]
    [InlineData("")]
    [InlineData("~")]
    [InlineData("!!bool true")]
    [InlineData("[true]")]
    [InlineData("{value: true}")]
    public void Any_other_spelling_of_enabled_is_invalid(string value)
    {
        Assert.Contains("api_keys.enabled", Refused(Roles + "\napi_keys:\n  enabled: " + value + "\n"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_enabled_in_a_present_block_is_invalid()
    {
        Assert.Contains("api_keys.enabled is missing", Refused(Roles + "\napi_keys:\n  max_lifetime_days: 30\n"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("366")]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("030")]
    [InlineData("+30")]
    [InlineData("1e2")]
    [InlineData("'30'")]
    [InlineData("thirty")]
    [InlineData("")]
    [InlineData("1000")]
    public void A_lifetime_outside_one_to_365_or_not_whole_is_invalid(string value)
    {
        var error = Refused(Roles + "\napi_keys:\n  enabled: true\n  max_lifetime_days: " + value + "\n");

        Assert.Contains("api_keys.max_lifetime_days", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\napi_keys:\n  enabled: true\n  max_days: 30\n")]
    [InlineData("\napi_keys:\n  enabled: true\n  Enabled: true\n")]
    [InlineData("\napi_keys: {enabled: true, verifier: x}\n")]
    public void An_unknown_key_in_the_block_is_invalid(string tail)
    {
        Assert.Contains("api_keys holds the unknown key", Refused(Roles + tail), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\napi_keys: true\n")]
    [InlineData("\napi_keys: enabled\n")]
    [InlineData("\napi_keys: [enabled]\n")]
    public void A_block_that_is_not_a_mapping_is_invalid(string tail)
    {
        Assert.Contains("api_keys must be a block", Refused(Roles + tail), StringComparison.Ordinal);
    }

    [Fact]
    public void A_second_enabled_is_invalid()
    {
        Assert.NotNull(ManifestParser.Parse(Roles + "\napi_keys:\n  enabled: true\n  enabled: false\n").Error);
    }

    [Fact]
    public void The_stored_form_writes_the_block_only_when_on()
    {
        var off = Parsed(Roles).ToJson();
        var on = Parsed(Roles + "\napi_keys:\n  enabled: true\n  max_lifetime_days: 30\n").ToJson();

        Assert.DoesNotContain("api_keys", off, StringComparison.Ordinal);
        Assert.DoesNotContain("api_keys", Parsed(Roles + "\napi_keys:\n  enabled: false\n").ToJson(), StringComparison.Ordinal);
        Assert.Contains("\"api_keys\":{\"enabled\":true,\"max_lifetime_days\":30}", on, StringComparison.Ordinal);
        var read = Assert.IsType<Manifest>(Manifest.FromJson(on));
        Assert.Equal(new ApiKeysOption(true, 30), read.ApiKeys);
    }

    [Fact]
    public void A_stored_manifest_of_0_4_0_reads_as_off()
    {
        const string stored = """{"permissions":["reports:read"],"default_roles":[{"name":"admin","permissions":["*"]}],"signup":"invite-only"}""";

        var manifest = Assert.IsType<Manifest>(Manifest.FromJson(stored));

        Assert.False(manifest.ApiKeys.Enabled);
    }

    [Fact]
    public async Task An_invalid_block_keeps_the_last_valid_manifest_and_degrades_health()
    {
        var database = "auth_" + Guid.NewGuid().ToString("N");
        await using var first = new AuthAppFactory(postgres, keys, database).WithApiKeys();
        Assert.True(first.Services.GetRequiredService<ManifestHolder>().Current.ApiKeys.Enabled);

        await using var second = new AuthAppFactory(postgres, keys, database)
            .WithManifest(AuthAppFactory.DefaultManifest + "\napi_keys:\n  enabled: yes\n");
        var state = second.Services.GetRequiredService<ManifestHolder>().State;

        Assert.True(state.IsDegraded);
        Assert.True(state.Manifest.ApiKeys.Enabled);   // the last valid one stays
        using var client = second.CreateClient();
        Assert.Equal("Degraded", await client.GetStringAsync("/auth/health", TestContext.Current.CancellationToken));
    }
}
```

Teeth: make the walker accept any scalar for `enabled` (drop the `IsPlain` check) and the `'true'`, `"true"` and
`!!bool true` rows turn red; write the stored block always and `The_stored_form_writes_the_block_only_when_on` turns red.

`tests/Auth.IntegrationTests/ApiKeySettingsTests.cs`:

```csharp
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Microsoft.Extensions.Configuration;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → Configuration: <c>Auth:ApiKeys:RefusalsPerMinute</c> (criterion 2).</summary>
public sealed class ApiKeySettingsTests(PostgresFixture postgres, KeyMaterialFixture keys)
{
    private static ApiKeySettings Load(string? value) =>
        ApiKeySettings.Load(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [ApiKeySettings.RefusalsPerMinuteKey] = value })
            .Build());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Absent_or_blank_is_ten(string? value)
    {
        Assert.Equal(10, Load(value).RefusalsPerMinute);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("25", 25)]
    [InlineData(" 25 ", 25)]
    [InlineData("10000", 10000)]
    public void A_whole_number_from_one_to_ten_thousand_is_read(string value, int expected)
    {
        Assert.Equal(expected, Load(value).RefusalsPerMinute);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("10001")]
    [InlineData("-1")]
    [InlineData("+5")]
    [InlineData("1.5")]
    [InlineData("ten")]
    [InlineData("1e3")]
    public void Any_other_value_is_refused_naming_the_key(string value)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Load(value));

        Assert.Contains(ApiKeySettings.RefusalsPerMinuteKey, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_service_stops_at_start_for_a_bad_value()
    {
        await using var factory = new AuthAppFactory(postgres, keys).WithSetting(ApiKeySettings.RefusalsPerMinuteKey, "0");

        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains(ApiKeySettings.RefusalsPerMinuteKey, ex.ToString(), StringComparison.Ordinal);
    }
}
```

Teeth: accept `0` (range `>= 0`) and `Any_other_value_is_refused_naming_the_key("0")` turns red.

`tests/Auth.IntegrationTests/ApiKeyFeatureTests.cs`:

```csharp
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → Configuration: the verifier secret and the health check <c>api_keys</c> (criterion 2).</summary>
public sealed class ApiKeyFeatureTests(PostgresFixture postgres, KeyMaterialFixture keys)
{
    private static string Distinct(int length) =>
        new([.. Enumerable.Range(0, length).Select(i => "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/="[i % 65])]);

    public static TheoryData<string?> WeakSecrets() => new()
    {
        null,
        "",
        "   ",
        Distinct(31),
        new string('a', 16) + new string('b', 16),                       // 32 characters, 2 distinct
        string.Concat(Enumerable.Repeat("ABCDEFGHIJKLMNO", 3)),          // 45 characters, 15 distinct
        Distinct(20) + " " + Distinct(20),                               // a space
        Distinct(20) + (char)0x09 + Distinct(20),                        // a tab
        Distinct(20) + (char)0xE9 + Distinct(20),                        // not ASCII
    };

    [Theory]
    [MemberData(nameof(WeakSecrets))]
    public void A_short_repetitive_or_unprintable_secret_is_not_valid(string? secret)
    {
        Assert.False(ApiKeyFeature.IsValidSecret(secret));
    }

    [Fact]
    public void Thirty_two_printable_characters_with_sixteen_distinct_are_valid()
    {
        Assert.True(ApiKeyFeature.IsValidSecret(Distinct(32)));
        Assert.True(ApiKeyFeature.IsValidSecret(string.Concat(Enumerable.Repeat("ABCDEFGHIJKLMNOP", 2))));
    }

    [Theory]
    [MemberData(nameof(WeakSecrets))]
    public async Task Keys_on_without_a_valid_secret_degrade_health_and_login_still_works(string? secret)
    {
        var logs = new CapturingLoggerProvider();
        await using var factory = new AuthAppFactory(postgres, keys)
            .WithManifest(AuthAppFactory.ApiKeysManifest)
            .WithSetting(ApiKeySettings.VerifierSecretKey, secret)
            .WithServices(services => services.AddSingleton<ILoggerProvider>(logs));
        using var client = factory.CreateClient();

        Assert.Equal("Degraded", await client.GetStringAsync("/auth/health", TestContext.Current.CancellationToken));
        Assert.False(factory.Services.GetRequiredService<ApiKeyFeature>().Available);
        Assert.NotEmpty(await LoginApi.LoginToken(client, factory));
        var warning = Assert.Single(logs.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains(ApiKeySettings.VerifierSecretKey, StringComparison.Ordinal));
        if (!string.IsNullOrWhiteSpace(secret))
        {
            Assert.DoesNotContain(secret.Trim(), warning.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Keys_on_with_a_valid_secret_are_healthy()
    {
        await using var factory = new AuthAppFactory(postgres, keys).WithApiKeys();
        using var client = factory.CreateClient();

        Assert.Equal("Healthy", await client.GetStringAsync("/auth/health", TestContext.Current.CancellationToken));
        var feature = factory.Services.GetRequiredService<ApiKeyFeature>();
        Assert.True(feature.Enabled);
        Assert.True(feature.Available);
        Assert.True(feature.VerifierMatches(factory.VerifierSecret));
        Assert.False(feature.VerifierMatches(factory.VerifierSecret + "x"));
        Assert.False(feature.VerifierMatches(new Microsoft.Extensions.Primitives.StringValues([factory.VerifierSecret, factory.VerifierSecret])));
        Assert.False(feature.VerifierMatches(Microsoft.Extensions.Primitives.StringValues.Empty));
    }

    [Fact]
    public async Task Keys_off_ignore_the_secret_and_stay_healthy()
    {
        var logs = new CapturingLoggerProvider();
        await using var factory = new AuthAppFactory(postgres, keys)
            .WithSetting(ApiKeySettings.VerifierSecretKey, "short")
            .WithServices(services => services.AddSingleton<ILoggerProvider>(logs));
        using var client = factory.CreateClient();

        Assert.Equal("Healthy", await client.GetStringAsync("/auth/health", TestContext.Current.CancellationToken));
        var feature = factory.Services.GetRequiredService<ApiKeyFeature>();
        Assert.False(feature.Enabled);
        Assert.False(feature.Available);
        Assert.DoesNotContain(logs.Entries, e => e.Message.Contains(ApiKeySettings.VerifierSecretKey, StringComparison.Ordinal));
    }
}
```

Teeth: drop the `Distinct().Count() >= 16` rule and the 2-distinct and 15-distinct rows turn red; make the health check
return `Healthy` always and the weak-secret theory turns red.

- [ ] **Step 2: Watch them fail** (they do not compile: `ApiKeysOption`, `ApiKeySettings`, `ApiKeyFeature`,
  `WithApiKeys` do not exist).

- [ ] **Step 3: Implement**

`src/Auth.Server/Tenancy/ApiKeysOption.cs`:

```csharp
namespace Auth.Server.Tenancy;

/// <summary>
/// The block <c>api_keys</c> of the manifest (spec 0020 → Manifest): whether companies' programs may use API keys, and the longest
/// lifetime the operator may give one. Absent, empty or <c>enabled: false</c> is <see cref="Off"/>.
/// </summary>
public sealed record ApiKeysOption(bool Enabled, int MaxLifetimeDays)
{
    public const int DefaultMaxLifetimeDays = 90;

    /// <summary>The largest <c>max_lifetime_days</c> a manifest may set.</summary>
    public const int LifetimeCeilingDays = 365;

    public static ApiKeysOption Off { get; } = new(false, DefaultMaxLifetimeDays);
}
```

`src/Auth.Server/Tenancy/Manifest.cs`, four edits.

The constructor's parameter list and body:

```csharp
// old
        bool privateSignup = false, IReadOnlyList<string>? privatePermissions = null, IReadOnlyList<string>? providers = null,
        bool orgCreation = false)
// new
        bool privateSignup = false, IReadOnlyList<string>? privatePermissions = null, IReadOnlyList<string>? providers = null,
        bool orgCreation = false, ApiKeysOption? apiKeys = null)
```

```csharp
// old
        OrgCreation = orgCreation;
        Catalog = new PermissionCatalog(permissions);
// new
        OrgCreation = orgCreation;
        ApiKeys = apiKeys is { Enabled: true } ? apiKeys : ApiKeysOption.Off;
        Catalog = new PermissionCatalog(permissions);
```

The property, after `OrgCreation`:

```csharp
// old
    public bool OrgCreation { get; }

    public PermissionCatalog Catalog { get; }
// new
    public bool OrgCreation { get; }

    /// <summary>Whether companies' programs may use API keys, and their longest lifetime (spec 0020 → Manifest). Never null.</summary>
    public ApiKeysOption ApiKeys { get; }

    public PermissionCatalog Catalog { get; }
```

`ToJson`, `FromJson` and the stored records:

```csharp
// old
            // Written only when on, so that the stored form of a manifest without it is the one of slice 0011.
            OrgCreation ? OrgCreationModes.SelfServiceName : null),
        StoredJson);
// new
            // Written only when on, so that the stored form of a manifest without it is the one of slice 0011.
            OrgCreation ? OrgCreationModes.SelfServiceName : null,
            // Spec 0020: written only when on, so that the stored form of a manifest without keys is the one of 0.4.0.
            ApiKeys.Enabled ? new StoredApiKeys(true, ApiKeys.MaxLifetimeDays) : null),
        StoredJson);
```

```csharp
// old
                string.Equals(stored.OrgCreation, OrgCreationModes.SelfServiceName, StringComparison.Ordinal));   // before spec 0016: off
// new
                string.Equals(stored.OrgCreation, OrgCreationModes.SelfServiceName, StringComparison.Ordinal),   // before spec 0016: off
                stored.ApiKeys is { Enabled: true } apiKeys ? new ApiKeysOption(true, apiKeys.MaxLifetimeDays) : null);   // before spec 0020: off
```

```csharp
// old
    private sealed record StoredManifest(
        string[] Permissions, StoredRole[] DefaultRoles, string? Signup = null, StoredPrivate? Private = null, string[]? Providers = null,
        string? OrgCreation = null);
// new
    private sealed record StoredApiKeys(bool Enabled, int MaxLifetimeDays);

    private sealed record StoredManifest(
        string[] Permissions, StoredRole[] DefaultRoles, string? Signup = null, StoredPrivate? Private = null, string[]? Providers = null,
        string? OrgCreation = null, StoredApiKeys? ApiKeys = null);
```

`src/Auth.Server/Tenancy/ManifestParser.cs`, four edits.

In `Parse`, after the structure check:

```csharp
// old
            if (StructureError(yaml) is { } structure)
            {
                return Fail(structure);
            }
// new
            if (StructureError(yaml) is { } structure)
            {
                return Fail(structure);
            }

            if (ApiKeysShapeError(yaml) is { } apiKeys)
            {
                return Fail(apiKeys);
            }
```

After `StructureError`, the walker (it uses `ParserExtensions` from `YamlDotNet.Core`, already imported):

```csharp
    /// <summary>
    /// Spec 0020 → Manifest: the block <c>api_keys</c> is checked on the events, because the deserializer would turn <c>'true'</c>
    /// or <c>!!bool true</c> into the same text as a plain <c>true</c>. <c>enabled</c> is a plain, untagged <c>true</c> or
    /// <c>false</c>; <c>max_lifetime_days</c> a plain whole number from 1 to 365 without a sign or a leading zero; no other key.
    /// Any other shape of the whole file is left to the deserializer.
    /// </summary>
    private static string? ApiKeysShapeError(string yaml)
    {
        var parser = new Parser(new StringReader(yaml));
        if (!parser.TryConsume<StreamStart>(out _) || !parser.TryConsume<DocumentStart>(out _) || !parser.TryConsume<MappingStart>(out _))
        {
            return null;
        }

        while (!parser.Accept<MappingEnd>(out _))
        {
            if (!parser.TryConsume<Scalar>(out var key))
            {
                return null;   // a key that is not text: the deserializer refuses the file
            }

            if (key.Value == "api_keys")
            {
                return ApiKeysBlockError(parser);
            }

            parser.SkipThisAndNestedEvents();
        }

        return null;
    }

    private static string? ApiKeysBlockError(IParser parser)
    {
        const string NotABlock = "api_keys must be a block with the key 'enabled'";
        if (parser.TryConsume<Scalar>(out var empty))
        {
            // `api_keys:` and `api_keys: ~` hold no block, which is off.
            return IsPlain(empty) && empty.Value is "" or "~" or "null" or "Null" or "NULL" ? null : NotABlock;
        }

        if (!parser.TryConsume<MappingStart>(out _))
        {
            return NotABlock;
        }

        var hasEnabled = false;
        while (!parser.TryConsume<MappingEnd>(out _))
        {
            if (!parser.TryConsume<Scalar>(out var key))
            {
                return NotABlock;
            }

            switch (key.Value)
            {
                case "enabled":
                    if (!parser.TryConsume<Scalar>(out var enabled) || !IsPlain(enabled) || enabled.Value is not ("true" or "false"))
                    {
                        return "api_keys.enabled must be true or false";
                    }

                    hasEnabled = true;
                    break;
                case "max_lifetime_days":
                    if (!parser.TryConsume<Scalar>(out var days) || !IsPlain(days) || !IsLifetime(days.Value))
                    {
                        return $"api_keys.max_lifetime_days must be a whole number from 1 to {ApiKeysOption.LifetimeCeilingDays}";
                    }

                    break;
                default:
                    return $"api_keys holds the unknown key '{key.Value}'";
            }
        }

        return hasEnabled ? null : "api_keys.enabled is missing";
    }

    private static bool IsPlain(Scalar scalar) => scalar.Style == ScalarStyle.Plain && scalar.Tag.IsEmpty;

    private static bool IsLifetime(string text) =>
        text.Length is >= 1 and <= 3
        && text[0] is >= '1' and <= '9'
        && text.All(char.IsAsciiDigit)
        && int.Parse(text, CultureInfo.InvariantCulture) <= ApiKeysOption.LifetimeCeilingDays;
```

The end of `Validate`:

```csharp
// old
        List<string> providers = [.. providersListed.Distinct(StringComparer.Ordinal)];
        return new ManifestParseResult(new Manifest(permissions, defaults, signup, privateSignup, privatePermissions, providers, orgCreation), null);
// new
        List<string> providers = [.. providersListed.Distinct(StringComparer.Ordinal)];

        // Spec 0020: the shape of the block was checked on the events (ApiKeysShapeError); only `true` turns keys on.
        var apiKeys = document.ApiKeys is { Enabled: "true" } block
            ? new ApiKeysOption(
                true,
                block.MaxLifetimeDays is { } days ? int.Parse(days, CultureInfo.InvariantCulture) : ApiKeysOption.DefaultMaxLifetimeDays)
            : null;
        return new ManifestParseResult(
            new Manifest(permissions, defaults, signup, privateSignup, privatePermissions, providers, orgCreation, apiKeys), null);
```

`ManifestDocument` gains the block, and the block's class follows `PrivateDocument`:

```csharp
// old
        // Ordered: the roles keep the order of the file, which the development seeder reads.
        public OrderedDictionary<string, List<string?>?>? DefaultRoles { get; set; }
    }
// new
        // Ordered: the roles keep the order of the file, which the development seeder reads.
        public OrderedDictionary<string, List<string?>?>? DefaultRoles { get; set; }

        // Spec 0020: the block `api_keys`, as texts; its shape is checked on the events first.
        public ApiKeysDocument? ApiKeys { get; set; }
    }
```

```csharp
// old
    internal sealed class PrivateDocument
    {
        public string? Signup { get; set; }

        public List<string?>? Permissions { get; set; }
    }
// new
    internal sealed class PrivateDocument
    {
        public string? Signup { get; set; }

        public List<string?>? Permissions { get; set; }
    }

    // The block `api_keys` (spec 0020 → Manifest).
    internal sealed class ApiKeysDocument
    {
        public string? Enabled { get; set; }

        public string? MaxLifetimeDays { get; set; }
    }
```

`src/Auth.Server/ApiKeys/ApiKeySettings.cs`:

```csharp
using System.Globalization;

namespace Auth.Server.ApiKeys;

/// <summary>
/// The settings of API keys that are read at start (spec 0020 → Configuration). The verifier secret is not here: it is read only while the
/// manifest turns keys on (<see cref="ApiKeyFeature"/>).
/// </summary>
public sealed record ApiKeySettings(int RefusalsPerMinute)
{
    public const string VerifierSecretKey = "Auth:ApiKeys:VerifierSecret";
    public const string RefusalsPerMinuteKey = "Auth:ApiKeys:RefusalsPerMinute";

    public const int DefaultRefusalsPerMinute = 10;
    public const int MaxRefusalsPerMinute = 10_000;

    /// <summary>Wrong or missing verifier secrets one caller may send in a sliding minute (spec 0020 → Verification, step 4). Fixed.</summary>
    public const int WrongVerifierPerMinute = 10;

    /// <summary>Blank is the default; any other value that is not a whole number from 1 to 10000 stops the start, naming the key.</summary>
    public static ApiKeySettings Load(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var text = configuration[RefusalsPerMinuteKey];
        if (string.IsNullOrWhiteSpace(text))
        {
            return new ApiKeySettings(DefaultRefusalsPerMinute);
        }

        if (!int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value is < 1 or > MaxRefusalsPerMinute)
        {
            throw new InvalidOperationException(
                $"Configuration value '{RefusalsPerMinuteKey}' must be a whole number from 1 to {MaxRefusalsPerMinute.ToString(CultureInfo.InvariantCulture)}, or blank for {DefaultRefusalsPerMinute.ToString(CultureInfo.InvariantCulture)}.");
        }

        return new ApiKeySettings(value);
    }
}
```

`src/Auth.Server/ApiKeys/ApiKeyFeature.cs`:

```csharp
using System.Security.Cryptography;
using System.Text;
using Auth.Server.Tenancy;
using Microsoft.Extensions.Primitives;

namespace Auth.Server.ApiKeys;

/// <summary>
/// Whether API keys are on (the manifest's block, spec 0020 → Manifest) and whether the verification endpoint can work (the verifier
/// secret, spec 0020 → Configuration). The secret is read the first time it is needed and only while keys are on; the manifest is set
/// before the host serves and never changes in a running process, so the answer never changes either.
/// </summary>
public sealed partial class ApiKeyFeature(ManifestHolder holder, IConfiguration configuration, ILogger<ApiKeyFeature> logger)
{
    private readonly Lock _gate = new();
    private bool _started;
    private byte[]? _secretHash;

    /// <summary>The manifest turns API keys on.</summary>
    public bool Enabled => holder.Current.ApiKeys.Enabled;

    /// <summary>Keys are on and the verifier secret is valid: the verification endpoint answers.</summary>
    public bool Available
    {
        get
        {
            Start();
            return _secretHash is not null;
        }
    }

    /// <summary>Reads the secret once, when keys are on, and logs a warning naming the setting (never its value) when it is not valid.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_started)
            {
                return;
            }

            _started = true;
            if (!Enabled)
            {
                return;
            }

            var secret = configuration[ApiKeySettings.VerifierSecretKey];
            if (IsValidSecret(secret))
            {
                _secretHash = SHA256.HashData(Encoding.ASCII.GetBytes(secret!));
            }
            else
            {
                LogSecretNotSet(logger, ApiKeySettings.VerifierSecretKey);
            }
        }
    }

    /// <summary>
    /// Whether the request carries <c>Auth-Core-Verifier</c> exactly once with the secret. Both sides are hashed first, so the comparison
    /// takes the same time whatever the length of what was sent.
    /// </summary>
    public bool VerifierMatches(StringValues header)
    {
        if (!Available || header.Count != 1 || header[0] is not { } presented)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(presented)), _secretHash);
    }

    /// <summary>At least 32 characters, at least 16 distinct, printable ASCII without spaces.</summary>
    public static bool IsValidSecret(string? secret) =>
        secret is { Length: >= 32 }
        && secret.All(c => c is >= '!' and <= '~')
        && secret.Distinct().Count() >= 16;

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "API keys are on in the manifest, but {Key} is not set to a valid secret (at least 32 printable characters, 16 distinct): the verification endpoint answers 503 until it is.")]
    private static partial void LogSecretNotSet(ILogger logger, string key);
}
```

`src/Auth.Server/ApiKeys/ApiKeyHealthCheck.cs`:

```csharp
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Auth.Server.ApiKeys;

/// <summary><c>Degraded</c> while the manifest turns API keys on and the verifier secret is not valid (spec 0020 → Configuration).</summary>
public sealed class ApiKeyHealthCheck(ApiKeyFeature feature) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(feature.Enabled && !feature.Available
            ? HealthCheckResult.Degraded("API keys are on and the verifier secret is not set.")
            : HealthCheckResult.Healthy());
}
```

`src/Auth.Server/Program.cs`, four edits. The using, in alphabetical place:

```csharp
// old
using Auth.Server.Account;
// new
using Auth.Server.Account;
using Auth.Server.ApiKeys;
```

The settings block:

```csharp
// old
builder.Services.AddSingleton(AuditSettings.Load(builder.Configuration));
builder.Services.AddSingleton<SlidingWindowLimiter>();
// new
builder.Services.AddSingleton(AuditSettings.Load(builder.Configuration));
// Spec 0020: the refusal limit of API keys is read at start, like the limits above; the verifier secret only while keys are on.
builder.Services.AddSingleton(ApiKeySettings.Load(builder.Configuration));
builder.Services.AddSingleton<ApiKeyFeature>();
builder.Services.AddSingleton<SlidingWindowLimiter>();
```

The health checks:

```csharp
// old
    .AddCheck<ProviderHealthCheck>("providers");
// new
    .AddCheck<ProviderHealthCheck>("providers")
    .AddCheck<ApiKeyHealthCheck>("api_keys");
```

After the manifest is activated:

```csharp
// old
await app.Services.GetRequiredService<ManifestActivator>().ActivateAsync(app.Lifetime.ApplicationStopping);
// new
await app.Services.GetRequiredService<ManifestActivator>().ActivateAsync(app.Lifetime.ApplicationStopping);
// Spec 0020: with keys on, a missing verifier secret is a warning at start, not at the first request.
app.Services.GetRequiredService<ApiKeyFeature>().Start();
```

`tests/Auth.IntegrationTests/Infrastructure/AuthAppFactory.cs`, three edits. Add `using System.Globalization;`,
`using System.Security.Cryptography;` and `using Auth.Server.ApiKeys;` to the usings (keep them sorted). Pin the two
settings:

```csharp
// old
        _settings[AuditSettings.RetentionDaysKey] = "";
// new
        _settings[AuditSettings.RetentionDaysKey] = "";
        // Spec 0020: every test host gets a fresh valid verifier secret, the way the development compose always passes one,
        // so a host whose manifest turns keys on (the shipped manifests do) stays healthy. A test of a missing or weak
        // secret sets it with WithSetting. No machine variable gives a test host another refusal limit.
        _settings[ApiKeySettings.VerifierSecretKey] = VerifierSecret;
        _settings[ApiKeySettings.RefusalsPerMinuteKey] = "";
```

After `WithOrgCreation`:

```csharp
// old
    public AuthAppFactory WithOrgCreation() => WithManifest(OrgCreationManifest);
// new
    public AuthAppFactory WithOrgCreation() => WithManifest(OrgCreationManifest);

    /// <summary>The block that turns API keys on (spec 0020 → Manifest), with the default lifetime unless one is given.</summary>
    public static string ApiKeysBlock(int? maxLifetimeDays = null) =>
        "\napi_keys:\n  enabled: true\n"
        + (maxLifetimeDays is { } days ? "  max_lifetime_days: " + days.ToString(CultureInfo.InvariantCulture) + "\n" : "");

    /// <summary>The default manifest with API keys on.</summary>
    public const string ApiKeysManifest = DefaultManifest + "\napi_keys:\n  enabled: true\n";

    /// <summary>The verifier secret this host gets unless a test sets another: made at run time, so that no secret is written in a file.</summary>
    public string VerifierSecret { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

    /// <summary>Turns API keys on (spec 0020): the manifest's block, with <see cref="VerifierSecret"/> as the secret. Call it before the host is built.</summary>
    public AuthAppFactory WithApiKeys(int? maxLifetimeDays = null)
    {
        WithManifest(DefaultManifest + ApiKeysBlock(maxLifetimeDays));
        return WithSetting(ApiKeySettings.VerifierSecretKey, VerifierSecret);
    }
```

- [ ] **Step 4: Run**

```
dotnet build Auth-Core.slnx -warnaserror -v q -nologo -maxcpucount:2
dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*ManifestApiKeysTests" --filter-class "*ApiKeySettingsTests" --filter-class "*ApiKeyFeatureTests" -maxThreads 2
dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*Manifest*" --filter-class "*ShippedConfigurationTests" --filter-class "*HealthProbeTests" -maxThreads 2
```

All green; the second line proves the existing manifest tests are unchanged.

- [ ] **Step 5: Hand back** uncommitted, with the unicode scan of every file touched. Proposed subject:
  `feat(api-keys): manifest block, settings and health check`

### Task 2: Key format, table, migration

**Files**
- Create: `src/Auth.Server/ApiKeys/ApiKeyFormat.cs`, `src/Auth.Infrastructure/Persistence/ApiKey.cs`, the migration
  `src/Auth.Infrastructure/Persistence/Migrations/<timestamp>_AddApiKeys.cs` (generated, with its designer file and the
  updated `AuthDbContextModelSnapshot.cs`)
- Modify: `src/Auth.Infrastructure/Persistence/AuthDbContext.cs`
- Test: `tests/Auth.IntegrationTests/ApiKeyFormatTests.cs`, `tests/Auth.IntegrationTests/ApiKeyTableTests.cs`

**Interfaces this task fixes for later tasks**
- `ApiKeyFormat.Prefix`, `IdLength`, `SecretLength`, `Length`, `IdAlphabet`, `SecretAlphabet`, `ImpossibleId`,
  `NewKey()` returning `IssuedKey(string Id, string Key)`, `TryParse(string?, out string? id)`, `Hash(string)`,
  `DummyHash` (`ReadOnlySpan<byte>`), `Timestamp(DateTimeOffset)`.
- `ApiKey` entity and `AuthDbContext.ApiKeys`.

**Flow.** The key is `authcore_` + 16 characters of `a-z0-9` + `_` + 43 characters of `A-Za-z0-9`, both parts drawn by
`RandomNumberGenerator.GetString`. `TryParse` checks the exact shape without a regular expression and returns the id.
The table keeps the SHA-256 of the whole key (UTF-8) and nothing else derived from the secret. `Permissions` is a
`text[]`, as `CompanyRoles.Permissions` already is (D7). Two indexes: `CompanyId` (the list and the cascade) and a
filtered one on `ExpiresAt` for the recorder's pass.

- [ ] **Step 1: Write the failing tests**

`tests/Auth.IntegrationTests/ApiKeyFormatTests.cs`:

```csharp
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Auth.Server.ApiKeys;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → The key (criteria 3 and 5).</summary>
public sealed partial class ApiKeyFormatTests
{
    [GeneratedRegex("^authcore_[a-z0-9]{16}_[A-Za-z0-9]{43}$")]
    private static partial Regex Pattern();

    [Fact]
    public void A_new_key_matches_the_pattern_and_names_its_id()
    {
        var issued = ApiKeyFormat.NewKey();

        Assert.Matches(Pattern(), issued.Key);
        Assert.Equal(69, issued.Key.Length);
        Assert.Equal("authcore_" + issued.Id + "_", issued.Key[..26]);
        Assert.True(ApiKeyFormat.TryParse(issued.Key, out var id));
        Assert.Equal(issued.Id, id);
    }

    [Fact]
    public void Ten_thousand_keys_share_no_id_and_no_secret_and_draw_from_the_whole_alphabets()
    {
        const int count = 10_000;
        var issued = Enumerable.Range(0, count).Select(_ => ApiKeyFormat.NewKey()).ToList();
        var secrets = issued.Select(k => k.Key[26..]).ToList();

        Assert.Equal(count, issued.Select(k => k.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(count, secrets.Distinct(StringComparer.Ordinal).Count());
        Assert.All(secrets, s => Assert.Equal(43, s.Length));

        // 430,000 draws from 62 characters: about 6,935 each. Every character appears, none far from its share.
        var counts = secrets.SelectMany(s => s).GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(ApiKeyFormat.SecretAlphabet.Order().ToArray(), counts.Keys.Order().ToArray());
        Assert.Equal(62, counts.Count);
        var expected = count * 43 / 62.0;
        Assert.All(counts.Values, n => Assert.InRange(n, expected * 0.9, expected * 1.1));

        var idCharacters = issued.SelectMany(k => k.Id).Distinct().Order().ToArray();
        Assert.Equal(ApiKeyFormat.IdAlphabet.Order().ToArray(), idCharacters);
    }

    public static TheoryData<string?> NotKeys()
    {
        var good = ApiKeyFormat.NewKey().Key;
        return new TheoryData<string?>
        {
            null,
            "",
            good[..68],
            good + "a",
            " " + good[1..],
            good[..68] + " ",
            "authkore_" + good[9..],
            "AUTHCORE_" + good[9..],
            good[..9] + "A" + good[10..],          // an upper-case letter in the id
            good[..25] + "-" + good[26..],         // the separator
            good[..30] + "-" + good[31..],         // a character outside the secret's alphabet
            good[..30] + "_" + good[31..],
            "Bearer " + good,
        };
    }

    [Theory]
    [MemberData(nameof(NotKeys))]
    public void Anything_else_is_malformed(string? text)
    {
        Assert.False(ApiKeyFormat.TryParse(text, out var id));
        Assert.Null(id);
    }

    [Fact]
    public void The_hash_is_the_sha256_of_the_whole_key()
    {
        var key = ApiKeyFormat.NewKey().Key;

        Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes(key)), ApiKeyFormat.Hash(key));
        Assert.Equal(32, ApiKeyFormat.DummyHash.Length);
        Assert.False(ApiKeyFormat.TryParse("authcore_" + ApiKeyFormat.ImpossibleId + "_" + key[26..], out _));
    }

    [Fact]
    public void The_timestamp_is_utc_to_the_second()
    {
        var time = new DateTimeOffset(2026, 12, 10, 19, 0, 5, 678, TimeSpan.FromHours(1));

        Assert.Equal("2026-12-10T18:00:05Z", ApiKeyFormat.Timestamp(time));
    }
}
```

Teeth: drop `'9'` from `SecretAlphabet` and the alphabet test turns red; accept an upper-case id character in
`TryParse` and the `NotKeys` row with `"A"` turns red.

`tests/Auth.IntegrationTests/ApiKeyTableTests.cs`:

```csharp
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → Storage: the table <c>ApiKeys</c> as the migration makes it.</summary>
public sealed class ApiKeyTableTests(PostgresFixture postgres, KeyMaterialFixture keys) : TenancyTestBase(postgres, keys)
{
    private Task<List<string>> StringsAsync(FormattableString sql) =>
        InDbAsync(db => db.Database.SqlQuery<string>(sql).ToListAsync(TestContext.Current.CancellationToken));

    [Fact]
    public async Task The_migration_makes_the_table()
    {
        var columns = await StringsAsync(
            $"""
            SELECT column_name || ':' || udt_name || ':' || coalesce(character_maximum_length::text, '-') || ':' || is_nullable AS "Value"
            FROM information_schema.columns WHERE table_name = 'ApiKeys' ORDER BY column_name
            """);

        Assert.Equal(
            [
                "CompanyId:uuid:-:NO",
                "CreatedAt:timestamptz:-:NO",
                "ExpiresAt:timestamptz:-:NO",
                "ExpiryRecordedAt:timestamptz:-:YES",
                "Id:varchar:16:NO",
                "Label:varchar:100:NO",
                "Permissions:_text:-:NO",
                "RevokedAt:timestamptz:-:YES",
                "SecretHash:bytea:-:NO",
            ],
            columns);
    }

    [Fact]
    public async Task The_keys_go_with_their_company()
    {
        var foreign = await StringsAsync(
            $"""
            SELECT confdeltype::text || ':' || confrelid::regclass::text AS "Value"
            FROM pg_constraint WHERE conrelid = '"ApiKeys"'::regclass AND contype = 'f'
            """);
        var indexes = await StringsAsync($"""SELECT indexname AS "Value" FROM pg_indexes WHERE tablename = 'ApiKeys' ORDER BY indexname""");

        Assert.Equal(["c:\"Companies\""], foreign);   // ON DELETE CASCADE
        Assert.Equal(["IX_ApiKeys_CompanyId", "IX_ApiKeys_ExpiresAt", "PK_ApiKeys"], indexes);

        var companyId = await CreateCompanyAsync();
        var key = ApiKeyRows.Make(companyId);
        await InDbAsync(async db =>
        {
            db.ApiKeys.Add(key);
            return await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        });
        await InDbAsync(db => db.Companies.Where(c => c.Id == companyId).ExecuteDeleteAsync(TestContext.Current.CancellationToken));

        Assert.Equal(0, await InDbAsync(db => db.ApiKeys.CountAsync(k => k.Id == key.Id, TestContext.Current.CancellationToken)));
    }
}

/// <summary>A row of <c>ApiKeys</c> made directly, for the tests that need one without the CLI.</summary>
public static class ApiKeyRows
{
    public static ApiKey Make(Guid companyId, string[]? permissions = null, DateTimeOffset? expiresAt = null) =>
        new()
        {
            Id = Auth.Server.ApiKeys.ApiKeyFormat.NewKey().Id,
            CompanyId = companyId,
            Label = "nightly import",
            Permissions = permissions ?? ["reports:read"],
            SecretHash = new byte[32],
            CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = expiresAt ?? DateTimeOffset.UtcNow.AddDays(30),
        };
}
```

Teeth: leave the `HasIndex(k => k.CompanyId)` out of the model (and regenerate) and the index list turns red; change the
delete behaviour to `Restrict` and the cascade test turns red.

- [ ] **Step 2: Watch them fail** (they do not compile: `ApiKeyFormat` and `ApiKey` do not exist).

- [ ] **Step 3: Implement**

`src/Auth.Server/ApiKeys/ApiKeyFormat.cs`:

```csharp
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Auth.Server.ApiKeys;

/// <summary>A key as the CLI prints it once: its id (not secret) and the whole key.</summary>
public sealed record IssuedKey(string Id, string Key);

/// <summary>
/// The shape of an API key (spec 0020 → The key): <c>authcore_&lt;id&gt;_&lt;secret&gt;</c>, 69 characters. The id is 16 characters of
/// <c>a-z0-9</c> (about 82 bits), the secret 43 of <c>A-Za-z0-9</c> (256 bits), both from the system's cryptographic source.
/// </summary>
public static class ApiKeyFormat
{
    public const string Prefix = "authcore_";
    public const int IdLength = 16;
    public const int SecretLength = 43;
    public const int Length = 69;   // 9 + 16 + 1 + 43

    public const string IdAlphabet = "abcdefghijklmnopqrstuvwxyz0123456789";
    public const string SecretAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    /// <summary>An id no key can have (16 underscores): a malformed key is looked up by it, so it costs what an unknown id costs.</summary>
    public const string ImpossibleId = "________________";

    private const int SeparatorIndex = 25;   // Prefix.Length + IdLength

    private static readonly byte[] Dummy = SHA256.HashData("auth-core api key: no key has this hash"u8);

    /// <summary>The hash compared when no row matched, so that an unknown id does the work of a wrong secret.</summary>
    public static ReadOnlySpan<byte> DummyHash => Dummy;

    public static IssuedKey NewKey()
    {
        var id = RandomNumberGenerator.GetString(IdAlphabet, IdLength);
        var secret = RandomNumberGenerator.GetString(SecretAlphabet, SecretLength);
        return new IssuedKey(id, Prefix + id + "_" + secret);
    }

    /// <summary>Whether <paramref name="text"/> is exactly a key; its id when it is. Nothing is trimmed.</summary>
    public static bool TryParse(string? text, [NotNullWhen(true)] out string? id)
    {
        id = null;
        if (text is not { Length: Length } || !text.StartsWith(Prefix, StringComparison.Ordinal) || text[SeparatorIndex] != '_')
        {
            return false;
        }

        for (var i = Prefix.Length; i < SeparatorIndex; i++)
        {
            if (!char.IsAsciiLetterLower(text[i]) && !char.IsAsciiDigit(text[i]))
            {
                return false;
            }
        }

        for (var i = SeparatorIndex + 1; i < Length; i++)
        {
            if (!char.IsAsciiLetterOrDigit(text[i]))
            {
                return false;
            }
        }

        id = text.Substring(Prefix.Length, IdLength);
        return true;
    }

    /// <summary>The SHA-256 of the whole key as UTF-8: what the table keeps.</summary>
    public static byte[] Hash(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        return SHA256.HashData(Encoding.UTF8.GetBytes(key));
    }

    /// <summary>ISO 8601 UTC with <c>Z</c>, to the second: the CLI's <c>expires</c>, the answer's <c>expires_at</c>, the audit's.</summary>
    public static string Timestamp(DateTimeOffset time) =>
        time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
```

`src/Auth.Infrastructure/Persistence/ApiKey.cs`:

```csharp
namespace Auth.Infrastructure.Persistence;

/// <summary>
/// An API key of a company (spec 0020 → Storage). The key itself is never stored: <see cref="SecretHash"/> is the SHA-256 of the whole
/// key, which a 256-bit random secret needs no slower hash for. Rows stay after expiry or revocation and go with their company.
/// </summary>
public sealed class ApiKey
{
    /// <summary>The key id: 16 characters of <c>a-z0-9</c>, not secret.</summary>
    public required string Id { get; init; }

    public required Guid CompanyId { get; init; }

    /// <summary>The operator's label, under the company-name rule of spec 0005.</summary>
    public required string Label { get; init; }

    /// <summary>The granted permissions in the operator's order; what they grant today is filtered by the manifest's catalog.</summary>
    public required string[] Permissions { get; init; }

    public required byte[] SecretHash { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    public DateTimeOffset? RevokedAt { get; set; }

    /// <summary>When the expiry recorder wrote <c>api_key.expired</c>; null until then.</summary>
    public DateTimeOffset? ExpiryRecordedAt { get; set; }
}
```

`src/Auth.Infrastructure/Persistence/AuthDbContext.cs`, two edits:

```csharp
// old
    public DbSet<SessionState> SessionStates => Set<SessionState>();
// new
    public DbSet<SessionState> SessionStates => Set<SessionState>();

    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
```

```csharp
// old
            session.HasOne<OpenIddictEntityFrameworkCoreAuthorization>().WithMany().HasForeignKey(s => s.AuthorizationId).OnDelete(DeleteBehavior.Cascade);
        });
// new
            session.HasOne<OpenIddictEntityFrameworkCoreAuthorization>().WithMany().HasForeignKey(s => s.AuthorizationId).OnDelete(DeleteBehavior.Cascade);
        });

        // Spec 0020 → Storage: a company's API keys, gone with the company.
        builder.Entity<ApiKey>(key =>
        {
            key.HasKey(k => k.Id);
            key.Property(k => k.Id).HasMaxLength(16).ValueGeneratedNever();
            key.Property(k => k.Label).HasMaxLength(100);
            key.HasOne<Company>().WithMany().HasForeignKey(k => k.CompanyId).OnDelete(DeleteBehavior.Cascade);
            // list-keys selects by company.
            key.HasIndex(k => k.CompanyId);
            // The expiry recorder selects the keys whose expiry is not recorded yet.
            key.HasIndex(k => k.ExpiresAt).HasFilter("\"RevokedAt\" IS NULL AND \"ExpiryRecordedAt\" IS NULL");
        });
```

Generate the migration (do not write it by hand), then check that the model has nothing pending:

```
dotnet tool run dotnet-ef migrations add AddApiKeys --project src/Auth.Infrastructure --startup-project src/Auth.Server --output-dir Persistence/Migrations
dotnet tool run dotnet-ef migrations has-pending-model-changes --project src/Auth.Infrastructure --startup-project src/Auth.Server
```

The generated `Up` must create `ApiKeys` with the nine columns of the table test (`Permissions` as `text[]`,
`SecretHash` as `bytea`), the foreign key `FK_ApiKeys_Companies_CompanyId` with `ReferentialAction.Cascade`, and the two
indexes; `Down` drops the table. If it holds anything else (a change to another table), stop and report: the model
has drifted.

- [ ] **Step 4: Run**

```
dotnet build Auth-Core.slnx -warnaserror -v q -nologo -maxcpucount:2
dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*ApiKeyFormatTests" --filter-class "*ApiKeyTableTests" --filter-class "*PersistenceTests" --filter-class "*UpgradeFromV010Tests" -maxThreads 2
```

- [ ] **Step 5: Hand back** uncommitted, with the unicode scan. Proposed subject:
  `feat(api-keys): key format and the ApiKeys table`

### Task 3: CLI `create-key`, `revoke-key`, `list-keys`; four audit kinds

**Files**
- Create: `src/Auth.Server/ApiKeys/ApiKeyErrors.cs`, `src/Auth.Server/ApiKeys/ApiKeyCommands.cs`
- Modify: `src/Auth.Server/Admin/AdminArguments.cs`, `src/Auth.Server/Admin/AdminCli.cs`,
  `src/Auth.Server/Tenancy/TenancyServices.cs`, `src/Auth.Server/Audit/AuditKinds.cs`,
  `src/Auth.Server/Audit/AuditEntry.cs`, `src/Auth.Server/Audit/AuditLog.cs`; the count pins in
  `tests/Auth.IntegrationTests/AuditProviderFlowsTests.cs` (line 40), `AuditSettingsFlowsTests.cs` (line 60),
  `OrgCreateTests.cs` (line 134); the ordered kind list in `AuditTableTests.cs` (line 91); `AdminCliTests.cs` only if its usage assertion names the command list (it asserts
  `usage: auth-server admin`, which stays)
- Test: `tests/Auth.IntegrationTests/ApiKeyCliTests.cs`, `ApiKeyCliRefusalTests.cs`, additions to
  `AdminArgumentsTests.cs` (new methods only)

**Interfaces this task fixes for later tasks**
- `ApiKeyErrors.ApiKeysDisabled`, `InvalidLabel`, `InvalidPermissions`, `InvalidLifetime`, `ApiKeysUnavailable`,
  `InvalidVerifier`.
- `AuditKinds.ApiKeyCreated`, `ApiKeyRevoked`, `ApiKeyExpired`, `ApiKeyVerificationRefused`.
- `AuditEntry.ClientIp` (replaces the request's address when set).
- `ApiKeyCommands.CreateAsync(org, label, permissions, days, ct)` returning `Outcome<CreatedKey>`,
  `RevokeAsync(keyId, ct)` returning `Outcome<Revocation>`, `ListAsync(org, ct)` returning
  `Outcome<IReadOnlyList<KeyListing>>`.

**Flow.** `create-key` checks in the spec's order: feature off (`api_keys_disabled`), company (`not_found` for a
malformed id too, D12, and for a personal space), label, permissions, lifetime. Then it makes the key, adds the row and
stages `api_key.created` with `Actor.Operator`, and saves once, so the row and the audit row are one transaction.
`CreatedAt` is truncated to the second so that the printed `expires` equals the stored `ExpiresAt`. `revoke-key` takes
a row lock (`SELECT ... FOR UPDATE`) in a transaction, so two revocations of one key write one row. `list-keys` reads
newest first (`CreatedAt` desc, then `Id`). The CLI writes nothing about the key to its log: `OperatorLogProvider`
writes only `Auth.*` categories at warning and above, and `ApiKeyCommands` logs nothing.

- [ ] **Step 1: Write the failing tests**

`tests/Auth.IntegrationTests/ApiKeyCliTests.cs`:

```csharp
using System.Globalization;
using System.Text.RegularExpressions;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Admin;
using Auth.Server.ApiKeys;
using Auth.Server.Audit;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → Operator CLI: the three commands that succeed (criteria 3, 5, 6, 7).</summary>
public sealed partial class ApiKeyCliTests : AuditTestBase
{
    public ApiKeyCliTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        Factory.WithApiKeys(maxLifetimeDays: 120);
    }

    [GeneratedRegex("^id ([a-z0-9]{16})\\nkey (authcore_[a-z0-9]{16}_[A-Za-z0-9]{43})\\nexpires (\\d{4}-\\d{2}-\\d{2}T\\d{2}:\\d{2}:\\d{2}Z)\\n$")]
    private static partial Regex CreatedOutput();

    private async Task<(string Id, string Key, string Expires)> CreateKeyAsync(Guid org, string permissions = "reports:read,reports:approve", string days = "30")
    {
        var run = await OperatorCli.RunAsync(
            Factory, "create-key", "--org", org.ToString("D"), "--label", "nightly import", "--permissions", permissions, "--days", days);
        Assert.Equal(AdminCli.Done, run.Exit);
        Assert.Equal("", run.Error);
        var match = CreatedOutput().Match(run.Out.Replace("\r\n", "\n", StringComparison.Ordinal));
        Assert.True(match.Success, "unexpected output shape");
        return (match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value);
    }

    private Task<ApiKey> RowAsync(string id) =>
        InDbAsync(db => db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == id, TestContext.Current.CancellationToken));

    [Fact]
    public async Task Create_key_prints_three_lines_and_stores_only_the_hash()   // criterion 3
    {
        var org = await CreateCompanyAsync("Acme");
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);

        var (id, key, expires) = await CreateKeyAsync(org);

        Assert.True(ApiKeyFormat.TryParse(key, out var parsed));
        Assert.Equal(id, parsed);
        var row = await RowAsync(id);
        Assert.Equal(org, row.CompanyId);
        Assert.Equal("nightly import", row.Label);
        Assert.Equal(["reports:read", "reports:approve"], row.Permissions);
        Assert.Equal(ApiKeyFormat.Hash(key), row.SecretHash);
        Assert.Null(row.RevokedAt);
        Assert.Null(row.ExpiryRecordedAt);
        Assert.InRange(row.CreatedAt, before, DateTimeOffset.UtcNow);
        Assert.Equal(row.CreatedAt.AddDays(30), row.ExpiresAt);
        Assert.Equal(ApiKeyFormat.Timestamp(row.ExpiresAt), expires);
        Assert.Equal(0, row.CreatedAt.Millisecond);

        var created = await SingleAsync(AuditKinds.ApiKeyCreated);
        Assert.Equal(org, created.OrgId);
        Assert.Equal("Acme", created.OrgName);
        Assert.Null(created.TargetId);
        Assert.Equal(id, AuditApi.Text(created, "key_id"));
        Assert.Equal("nightly import", AuditApi.Text(created, "label"));
        Assert.Equal("[\"reports:read\",\"reports:approve\"]", AuditApi.Raw(created, "permissions"));
        Assert.Equal(expires, AuditApi.Text(created, "expires_at"));
        Assert.Equal("cli", AuditApi.Text(created, "via"));
        Assert.Equal(["expires_at", "key_id", "label", "permissions", "via"], AuditApi.DetailNames(created));
        await AssertNoSecretsAsync(key, key[26..], Convert.ToHexString(row.SecretHash), Convert.ToHexString(row.SecretHash).ToLowerInvariant(), Convert.ToBase64String(row.SecretHash));
    }

    [Fact]
    public async Task The_row_and_its_audit_row_are_one_transaction()   // criterion 3
    {
        var org = await CreateCompanyAsync();
        // The audit table refuses the row: the key row must not stay either.
        await InDbAsync(db => db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE audit_events ADD CONSTRAINT no_api_key_rows CHECK (kind <> 'api_key.created')", TestContext.Current.CancellationToken));
        try
        {
            var run = await OperatorCli.RunAsync(
                Factory, "create-key", "--org", org.ToString("D"), "--label", "x", "--permissions", "reports:read", "--days", "1");

            Assert.Equal(AdminCli.Failed, run.Exit);
            Assert.Equal("", run.Out);
            Assert.Equal(0, await InDbAsync(db => db.ApiKeys.CountAsync(TestContext.Current.CancellationToken)));
        }
        finally
        {
            await InDbAsync(db => db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE audit_events DROP CONSTRAINT no_api_key_rows", TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task Fifty_keys_share_no_id_and_no_secret()   // criterion 5
    {
        var org = await CreateCompanyAsync();
        var made = new List<(string Id, string Key, string Expires)>();
        for (var i = 0; i < 50; i++)
        {
            made.Add(await CreateKeyAsync(org, "reports:read", "1"));
        }

        Assert.Equal(50, made.Select(k => k.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(50, made.Select(k => k.Key[26..]).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task Revoke_key_revokes_once_and_prints_already_revoked_after()   // criterion 6
    {
        var org = await CreateCompanyAsync("Acme");
        var (id, _, _) = await CreateKeyAsync(org);

        var first = await OperatorCli.RunAsync(Factory, "revoke-key", "--key", id);
        var second = await OperatorCli.RunAsync(Factory, "revoke-key", "--key", id);

        Assert.Equal((AdminCli.Done, "revoked " + id), (first.Exit, first.Out.TrimEnd()));
        Assert.Equal((AdminCli.Done, "already revoked " + id), (second.Exit, second.Out.TrimEnd()));
        Assert.NotNull((await RowAsync(id)).RevokedAt);
        var revoked = await SingleAsync(AuditKinds.ApiKeyRevoked);
        Assert.Equal(org, revoked.OrgId);
        Assert.Equal("Acme", revoked.OrgName);
        Assert.Equal(id, AuditApi.Text(revoked, "key_id"));
        Assert.Equal("cli", AuditApi.Text(revoked, "via"));
        Assert.Equal(["key_id", "via"], AuditApi.DetailNames(revoked));
    }

    [Fact]
    public async Task An_expired_key_can_be_revoked()   // spec 0020 → revoke-key
    {
        var org = await CreateCompanyAsync();
        var row = ApiKeyRows.Make(org, expiresAt: DateTimeOffset.UtcNow.AddDays(-1));
        await InDbAsync(async db =>
        {
            db.ApiKeys.Add(row);
            return await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        });

        var run = await OperatorCli.RunAsync(Factory, "revoke-key", "--key", row.Id);

        Assert.Equal("revoked " + row.Id, run.Out.TrimEnd());
        Assert.Single(await AuditAsync(AuditKinds.ApiKeyRevoked));
    }

    [Fact]
    public async Task List_keys_lists_newest_first_with_their_state_and_never_the_key()   // criterion 7
    {
        var org = await CreateCompanyAsync();
        var other = await CreateCompanyAsync("Globex");
        var old = ApiKeyRows.Make(org, ["reports:read"], DateTimeOffset.UtcNow.AddDays(-2));   // expired
        old.RevokedAt = DateTimeOffset.UtcNow.AddDays(-3);                                       // and revoked: revoked wins
        var expired = ApiKeyRows.Make(org, ["reports:approve"], DateTimeOffset.UtcNow.AddDays(-1));
        await InDbAsync(async db =>
        {
            db.ApiKeys.Add(new ApiKey
            {
                Id = old.Id, CompanyId = org, Label = "old", Permissions = old.Permissions, SecretHash = old.SecretHash,
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-10), ExpiresAt = old.ExpiresAt, RevokedAt = old.RevokedAt,
            });
            db.ApiKeys.Add(new ApiKey
            {
                Id = expired.Id, CompanyId = org, Label = "expired", Permissions = expired.Permissions, SecretHash = expired.SecretHash,
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-5), ExpiresAt = expired.ExpiresAt,
            });
            db.ApiKeys.Add(ApiKeyRows.Make(other));
            return await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        });
        var (id, key, expires) = await CreateKeyAsync(org);

        var run = await OperatorCli.RunAsync(Factory, "list-keys", "--org", org.ToString("D"));

        Assert.Equal(AdminCli.Done, run.Exit);
        Assert.Equal(
            [
                $"{id}\tnightly import\treports:read,reports:approve\t{expires}\tactive",
                $"{expired.Id}\texpired\treports:approve\t{ApiKeyFormat.Timestamp(expired.ExpiresAt)}\texpired",
                $"{old.Id}\told\treports:read\t{ApiKeyFormat.Timestamp(old.ExpiresAt)}\trevoked",
            ],
            run.Out.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n').Split('\n'));
        Assert.DoesNotContain(key[26..], run.Out, StringComparison.Ordinal);
        var hash = (await RowAsync(id)).SecretHash;
        Assert.DoesNotContain(Convert.ToHexString(hash), run.Out, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Convert.ToBase64String(hash), run.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Revoke_and_list_work_with_the_feature_off()   // criteria 6 and 7
    {
        var org = await CreateCompanyAsync();
        var (id, _, _) = await CreateKeyAsync(org);
        Factory.WithManifest(AuthAppFactory.DefaultManifest);   // the CLI reads the file at each run

        var list = await OperatorCli.RunAsync(Factory, "list-keys", "--org", org.ToString("D"));
        var revoke = await OperatorCli.RunAsync(Factory, "revoke-key", "--key", id);

        Assert.Equal(AdminCli.Done, list.Exit);
        Assert.StartsWith(id + "\t", list.Out, StringComparison.Ordinal);
        Assert.Equal((AdminCli.Done, "revoked " + id), (revoke.Exit, revoke.Out.TrimEnd()));
    }

    [Fact]
    public async Task An_unknown_id_or_a_whole_key_is_not_found_and_not_echoed()   // criterion 6
    {
        var org = await CreateCompanyAsync();
        var (_, key, _) = await CreateKeyAsync(org);

        var unknown = await OperatorCli.RunAsync(Factory, "revoke-key", "--key", ApiKeyFormat.NewKey().Id);
        var whole = await OperatorCli.RunAsync(Factory, "revoke-key", "--key", key);

        Assert.Equal((AdminCli.Refused, "error: not_found"), (unknown.Exit, unknown.Error.TrimEnd()));
        Assert.Equal((AdminCli.Refused, "error: not_found"), (whole.Exit, whole.Error.TrimEnd()));
        Assert.DoesNotContain(key[26..], whole.Out + whole.Error, StringComparison.Ordinal);
        Assert.Empty(await AuditAsync(AuditKinds.ApiKeyRevoked));
    }

    [Fact]
    public async Task List_keys_of_an_unknown_company_or_a_personal_space_is_not_found()   // criterion 7
    {
        var (_, personal) = await CreatePrivateAccountAsync("private@example.com");   // its personal space

        foreach (var org in new[] { Guid.NewGuid().ToString("D"), personal.ToString("D"), "not-a-guid" })
        {
            var run = await OperatorCli.RunAsync(Factory, "list-keys", "--org", org);
            Assert.Equal((AdminCli.Refused, "error: not_found"), (run.Exit, run.Error.TrimEnd()));
        }
    }
}
```

`tests/Auth.IntegrationTests/ApiKeyCliRefusalTests.cs`:

```csharp
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Admin;
using Auth.Server.Audit;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → Operator CLI: every refusal of <c>create-key</c>, in its order, writes nothing (criterion 4).</summary>
public sealed class ApiKeyCliRefusalTests : AuditTestBase
{
    public ApiKeyCliRefusalTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        Factory.WithApiKeys(maxLifetimeDays: 60);
    }

    private async Task AssertRefusedAsync(string code, string org, string label, string permissions, string days)
    {
        var auditBefore = (await AuditAsync()).Count;

        var run = await OperatorCli.RunAsync(Factory, "create-key", "--org", org, "--label", label, "--permissions", permissions, "--days", days);

        Assert.Equal(AdminCli.Refused, run.Exit);
        Assert.Equal("error: " + code, run.Error.TrimEnd());
        Assert.Equal("", run.Out);
        Assert.Equal(0, await InDbAsync(db => db.ApiKeys.CountAsync(TestContext.Current.CancellationToken)));
        Assert.Equal(auditBefore, (await AuditAsync()).Count);
    }

    [Fact]
    public async Task Off_is_api_keys_disabled_before_anything_else()
    {
        Factory.WithManifest(AuthAppFactory.DefaultManifest);

        await AssertRefusedAsync("api_keys_disabled", Guid.NewGuid().ToString("D"), "", "", "0");
    }

    [Fact]
    public async Task An_unknown_company_a_personal_space_or_a_malformed_id_is_not_found()
    {
        var (_, personal) = await CreatePrivateAccountAsync("private@example.com");   // its personal space

        await AssertRefusedAsync("not_found", Guid.NewGuid().ToString("D"), "", "", "0");
        await AssertRefusedAsync("not_found", personal.ToString("D"), "ok", "reports:read", "1");
        await AssertRefusedAsync("not_found", "not-a-guid", "ok", "reports:read", "1");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" leading")]
    [InlineData("trailing ")]
    [InlineData("tab\there")]
    public async Task A_label_that_breaks_the_name_rule_is_invalid_label(string label)
    {
        var org = (await CreateCompanyAsync()).ToString("D");

        await AssertRefusedAsync("invalid_label", org, label, "", "0");
    }

    [Fact]
    public async Task A_label_too_long_or_with_a_format_character_is_invalid_label()
    {
        var org = (await CreateCompanyAsync()).ToString("D");

        await AssertRefusedAsync("invalid_label", org, new string('a', 101), "reports:read", "1");
        await AssertRefusedAsync("invalid_label", org, "admin" + (char)0x200B, "reports:read", "1");
    }

    [Theory]
    [InlineData("")]
    [InlineData(",")]
    [InlineData("reports:read,")]
    [InlineData("reports:read,,reports:approve")]
    [InlineData("reports:read,reports:read")]
    [InlineData("reports:write")]
    [InlineData("*")]
    [InlineData("reports:read,*")]
    [InlineData("members:manage")]
    [InlineData("roles:manage")]
    [InlineData("org:manage")]
    [InlineData("org:delete")]
    [InlineData(" reports:read")]
    public async Task A_bad_permission_list_is_invalid_permissions(string permissions)
    {
        var org = (await CreateCompanyAsync()).ToString("D");

        await AssertRefusedAsync("invalid_permissions", org, "ok", permissions, "0");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("61")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData("1.5")]
    [InlineData("ten")]
    [InlineData("")]
    [InlineData(" 5")]
    public async Task A_lifetime_outside_one_to_the_maximum_is_invalid_lifetime(string days)
    {
        var org = (await CreateCompanyAsync()).ToString("D");

        await AssertRefusedAsync("invalid_lifetime", org, "ok", "reports:read", days);
    }

    [Fact]
    public async Task The_maximum_itself_is_accepted()
    {
        var org = (await CreateCompanyAsync()).ToString("D");

        var run = await OperatorCli.RunAsync(Factory, "create-key", "--org", org, "--label", "ok", "--permissions", "reports:read", "--days", "60");

        Assert.Equal(AdminCli.Done, run.Exit);
        Assert.Single(await AuditAsync(AuditKinds.ApiKeyCreated));
    }
}
```

The order is checked by the arguments: each refusal test passes values that would be refused later in the order too
(an empty label with `api_keys_disabled`, `--days 0` with `invalid_permissions`).

Additions to `tests/Auth.IntegrationTests/AdminArgumentsTests.cs` (new methods; use its `Command(...)` and `Error(...)`
helpers):

```csharp
    [Fact]
    public void The_three_key_commands_are_read()   // spec 0020 → Operator CLI
    {
        Assert.Equal(
            new CreateKeyCommand("0b0c", "nightly import", "a:b,c:d", "30"),
            Command("create-key", "--org", "0b0c", "--label", "nightly import", "--permissions", "a:b,c:d", "--days", "30"));
        Assert.Equal(new RevokeKeyCommand("k1"), Command("revoke-key", "--key", "k1"));
        Assert.Equal(new ListKeysCommand("0b0c"), Command("list-keys", "--org", "0b0c"));
    }

    [Theory]
    [InlineData("create-key", "--org", "x", "--label", "y", "--permissions", "z")]
    [InlineData("revoke-key")]
    [InlineData("list-keys")]
    public void A_key_command_needs_every_option(params string[] args)
    {
        Assert.Equal("missing_option", Error(args));
    }

    [Fact]
    public void The_usage_lists_the_three_key_commands()
    {
        Assert.Contains("create-key", AdminArguments.Usage, StringComparison.Ordinal);
        Assert.Contains("revoke-key    --key <id>", AdminArguments.Usage, StringComparison.Ordinal);
        Assert.Contains("list-keys     --org <id>", AdminArguments.Usage, StringComparison.Ordinal);
    }
```

`Command(...)` returns `AdminCommand`; records compare by value, so `Assert.Equal` with the record holds. The parser
already accepts an empty value (`A_value_may_hold_an_equals_sign_and_be_empty`), so `--label ""` reaches the command and
is refused there with exit `1`.

Teeth: swap the label and permissions checks in `ApiKeyCommands.CreateAsync` and
`A_label_that_breaks_the_name_rule_is_invalid_label` turns red (it passes an empty permission list); save the row
before staging the audit row (two `SaveChangesAsync`) and `The_row_and_its_audit_row_are_one_transaction` turns red.

- [ ] **Step 2: Watch them fail** (they do not compile).

- [ ] **Step 3: Implement**

`src/Auth.Server/ApiKeys/ApiKeyErrors.cs`:

```csharp
namespace Auth.Server.ApiKeys;

/// <summary>
/// The error codes of spec 0020. The CLI prints the first four; the verification endpoint answers the last two. <c>not_found</c>,
/// <c>invalid_request</c> and <c>too_many_requests</c> are the existing codes of <see cref="Tenancy.TenancyErrors"/>.
/// </summary>
public static class ApiKeyErrors
{
    public const string ApiKeysDisabled = "api_keys_disabled";
    public const string InvalidLabel = "invalid_label";
    public const string InvalidPermissions = "invalid_permissions";
    public const string InvalidLifetime = "invalid_lifetime";
    public const string ApiKeysUnavailable = "api_keys_unavailable";
    public const string InvalidVerifier = "invalid_verifier";
}
```

`src/Auth.Server/ApiKeys/ApiKeyCommands.cs`:

```csharp
using System.Globalization;
using Auth.Infrastructure.Persistence;
using Auth.Server.Audit;
using Auth.Server.Requests;
using Auth.Server.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Auth.Server.ApiKeys;

/// <summary>What <c>create-key</c> prints: the id, the whole key (this once) and the expiry.</summary>
public sealed record CreatedKey(string Id, string Key, DateTimeOffset ExpiresAt);

/// <summary>What <c>revoke-key</c> did: revoked now, or found already revoked.</summary>
public sealed record Revocation(string Id, bool AlreadyRevoked);

/// <summary>One line of <c>list-keys</c>.</summary>
public sealed record KeyListing(string Id, string Label, IReadOnlyList<string> Permissions, DateTimeOffset ExpiresAt, string State);

/// <summary>
/// The operator's key commands (spec 0020 → Operator CLI). The key is returned once by <see cref="CreateAsync"/> and is never logged or
/// written anywhere but the caller's output.
/// </summary>
public sealed class ApiKeyCommands(AuthDbContext db, ManifestHolder holder, AuditLog audit, TimeProvider clock)
{
    public const string Active = "active";
    public const string Expired = "expired";
    public const string Revoked = "revoked";

    public async Task<Outcome<CreatedKey>> CreateAsync(string org, string label, string permissions, string days, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(days);

        var manifest = holder.Current;
        if (!manifest.ApiKeys.Enabled)
        {
            return Outcome.Fail<CreatedKey>(ApiKeyErrors.ApiKeysDisabled);
        }

        if (await CompanyAsync(org, cancellationToken) is not { } company)
        {
            return Outcome.Fail<CreatedKey>(TenancyErrors.NotFound);
        }

        if (!NameInput.IsValid(label))
        {
            return Outcome.Fail<CreatedKey>(ApiKeyErrors.InvalidLabel);
        }

        if (ParsePermissions(permissions, manifest.Catalog) is not { } granted)
        {
            return Outcome.Fail<CreatedKey>(ApiKeyErrors.InvalidPermissions);
        }

        if (!int.TryParse(days, NumberStyles.None, CultureInfo.InvariantCulture, out var lifetime) || lifetime < 1 || lifetime > manifest.ApiKeys.MaxLifetimeDays)
        {
            return Outcome.Fail<CreatedKey>(ApiKeyErrors.InvalidLifetime);
        }

        // To the second, so that the printed expiry is the stored one.
        var now = clock.GetUtcNow();
        var createdAt = new DateTimeOffset(now.Ticks - (now.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero);
        var expiresAt = createdAt.AddDays(lifetime);
        var issued = ApiKeyFormat.NewKey();
        db.ApiKeys.Add(new ApiKey
        {
            Id = issued.Id,
            CompanyId = company.Id,
            Label = label,
            Permissions = granted,
            SecretHash = ApiKeyFormat.Hash(issued.Key),
            CreatedAt = createdAt,
            ExpiresAt = expiresAt,
        });
        audit.Stage(
            new AuditEntry
            {
                Kind = AuditKinds.ApiKeyCreated,
                OrgId = company.Id,
                OrgName = company.Name,
                Details = new Dictionary<string, object?>
                {
                    ["key_id"] = issued.Id,
                    ["label"] = label,
                    ["permissions"] = granted,
                    ["expires_at"] = ApiKeyFormat.Timestamp(expiresAt),
                },
            },
            Actor.Operator);
        await db.SaveChangesAsync(cancellationToken);   // the row and its audit row in one transaction
        return Outcome.Ok(new CreatedKey(issued.Id, issued.Key, expiresAt));
    }

    public async Task<Outcome<Revocation>> RevokeAsync(string keyId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keyId);

        // A whole key is not an id: it is refused like any unknown id and never echoed.
        if (keyId.Length != ApiKeyFormat.IdLength)
        {
            return Outcome.Fail<Revocation>(TenancyErrors.NotFound);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var key = await db.ApiKeys
            .FromSql($"""SELECT * FROM "ApiKeys" WHERE "Id" = {keyId} FOR UPDATE""")
            .SingleOrDefaultAsync(cancellationToken);
        if (key is null)
        {
            return Outcome.Fail<Revocation>(TenancyErrors.NotFound);
        }

        if (key.RevokedAt is not null)
        {
            return Outcome.Ok(new Revocation(key.Id, AlreadyRevoked: true));
        }

        key.RevokedAt = clock.GetUtcNow();
        var companyName = await db.Companies.AsNoTracking().Where(c => c.Id == key.CompanyId).Select(c => c.Name).SingleAsync(cancellationToken);
        audit.Stage(
            new AuditEntry
            {
                Kind = AuditKinds.ApiKeyRevoked,
                OrgId = key.CompanyId,
                OrgName = companyName,
                Details = new Dictionary<string, object?> { ["key_id"] = key.Id },
            },
            Actor.Operator);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Outcome.Ok(new Revocation(key.Id, AlreadyRevoked: false));
    }

    public async Task<Outcome<IReadOnlyList<KeyListing>>> ListAsync(string org, CancellationToken cancellationToken)
    {
        if (await CompanyAsync(org, cancellationToken) is not { } company)
        {
            return Outcome.Fail<IReadOnlyList<KeyListing>>(TenancyErrors.NotFound);
        }

        var now = clock.GetUtcNow();
        var rows = await db.ApiKeys.AsNoTracking()
            .Where(k => k.CompanyId == company.Id)
            .OrderByDescending(k => k.CreatedAt).ThenBy(k => k.Id)
            .Select(k => new { k.Id, k.Label, k.Permissions, k.ExpiresAt, k.RevokedAt })
            .ToListAsync(cancellationToken);
        return Outcome.Ok<IReadOnlyList<KeyListing>>(
        [
            .. rows.Select(k => new KeyListing(
                k.Id, k.Label, k.Permissions, k.ExpiresAt, k.RevokedAt is not null ? Revoked : k.ExpiresAt <= now ? Expired : Active)),
        ]);
    }

    /// <summary>An organization by its id as typed; a malformed id, an unknown one and a personal space are all not found.</summary>
    private async Task<Company?> CompanyAsync(string org, CancellationToken cancellationToken) =>
        IdInput.TryParse(org, out var id)
            ? await db.Companies.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id && c.Kind == CompanyKind.Organization, cancellationToken)
            : null;

    /// <summary>
    /// The list as typed, comma-separated: not empty, no empty item, no duplicate, each a permission the product declares. <c>*</c> and the
    /// built-ins are refused: they guard Auth-Core's own company API, which never accepts a key.
    /// </summary>
    private static string[]? ParsePermissions(string text, PermissionCatalog catalog)
    {
        if (text.Length == 0)
        {
            return null;
        }

        var items = text.Split(',');
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (item.Length == 0
                || !seen.Add(item)
                || item == PermissionCatalog.All
                || PermissionCatalog.BuiltIn.Contains(item, StringComparer.Ordinal)
                || !catalog.Accepts(item))
            {
                return null;
            }
        }

        return items;
    }
}
```

`src/Auth.Server/Tenancy/TenancyServices.cs`:

```csharp
// old
        services.AddScoped<OperatorCommands>();
// new
        services.AddScoped<OperatorCommands>();
        // Spec 0020: the key commands, shared by the CLI and the server's tests.
        services.AddScoped<Auth.Server.ApiKeys.ApiKeyCommands>();
```

`src/Auth.Server/Admin/AdminArguments.cs`, four edits. The records, after `DeleteOrgCommand`:

```csharp
// old
public sealed record DeleteOrgCommand(string Org, string Confirm) : AdminCommand;
// new
public sealed record DeleteOrgCommand(string Org, string Confirm) : AdminCommand;

public sealed record CreateKeyCommand(string Org, string Label, string Permissions, string Days) : AdminCommand;

public sealed record RevokeKeyCommand(string Key) : AdminCommand;

public sealed record ListKeysCommand(string Org) : AdminCommand;
```

In the class summary, "five operator commands" becomes "eight operator commands" and "Five commands do not need a
command-line library" becomes "Eight commands do not need a command-line library". The usage:

```csharp
// old
          delete-org    --org <id> --confirm <name>
          """;
// new
          delete-org    --org <id> --confirm <name>
          create-key    --org <id> --label <text> --permissions <a,b,...> --days <n>
          revoke-key    --key <id>
          list-keys     --org <id>
          """;
```

The commands dictionary:

```csharp
// old
["delete-org"] = (["org", "confirm"], []),
// new
["delete-org"] = (["org", "confirm"], []),
["create-key"] = (["org", "label", "permissions", "days"], []),
["revoke-key"] = (["key"], []),
["list-keys"] = (["org"], []),
```

The switch:

```csharp
// old
                "delete-org" => new DeleteOrgCommand(values["org"], values["confirm"]),
// new
                "delete-org" => new DeleteOrgCommand(values["org"], values["confirm"]),
                "create-key" => new CreateKeyCommand(values["org"], values["label"], values["permissions"], values["days"]),
                "revoke-key" => new RevokeKeyCommand(values["key"]),
                "list-keys" => new ListKeysCommand(values["org"]),
```

`src/Auth.Server/Admin/AdminCli.cs`, two edits. Resolve the key commands next to the operator commands:

```csharp
// old
            using var scope = app.Services.CreateScope();
            var operatorCommands = scope.ServiceProvider.GetRequiredService<OperatorCommands>();
            return await ExecuteAsync(command, operatorCommands, output, error, cancellationToken);
// new
            using var scope = app.Services.CreateScope();
            var operatorCommands = scope.ServiceProvider.GetRequiredService<OperatorCommands>();
            var keyCommands = scope.ServiceProvider.GetRequiredService<ApiKeyCommands>();
            return command is CreateKeyCommand or RevokeKeyCommand or ListKeysCommand
                ? await ExecuteKeyAsync(command, keyCommands, output, error, cancellationToken)
                : await ExecuteAsync(command, operatorCommands, output, error, cancellationToken);
```

After `ExecuteAsync`, the new method (add `using Auth.Server.ApiKeys;`):

```csharp
    /// <summary>Spec 0020 → Operator CLI. The key is written to the output once, by <c>create-key</c>; nothing else prints or logs it.</summary>
    private static async Task<int> ExecuteKeyAsync(
        AdminCommand command, ApiKeyCommands keyCommands, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        switch (command)
        {
            case CreateKeyCommand create:
                var created = await keyCommands.CreateAsync(create.Org, create.Label, create.Permissions, create.Days, cancellationToken);
                if (!created.Succeeded)
                {
                    return await RefusedAsync(created.Without, error);
                }

                await output.WriteLineAsync("id " + created.Value!.Id);
                await output.WriteLineAsync("key " + created.Value.Key);
                await output.WriteLineAsync("expires " + ApiKeyFormat.Timestamp(created.Value.ExpiresAt));
                return Done;

            case RevokeKeyCommand revoke:
                var revoked = await keyCommands.RevokeAsync(revoke.Key, cancellationToken);
                if (!revoked.Succeeded)
                {
                    return await RefusedAsync(revoked.Without, error);
                }

                await output.WriteLineAsync((revoked.Value!.AlreadyRevoked ? "already revoked " : "revoked ") + revoked.Value.Id);
                return Done;

            case ListKeysCommand list:
                var listed = await keyCommands.ListAsync(list.Org, cancellationToken);
                if (!listed.Succeeded)
                {
                    return await RefusedAsync(listed.Without, error);
                }

                foreach (var key in listed.Value!)
                {
                    await output.WriteLineAsync(
                        $"{key.Id}\t{key.Label}\t{string.Join(',', key.Permissions)}\t{ApiKeyFormat.Timestamp(key.ExpiresAt)}\t{key.State}");
                }

                return Done;

            default:
                throw new InvalidOperationException("A command that the parser makes is not handled.");
        }
    }
```

`WriteLineAsync` writes the platform's new line; the tests above normalise `\r\n`. The CLI's output stream in the
container is Linux, so the e2e script sees `\n`.

`src/Auth.Server/Audit/AuditKinds.cs`, two edits:

```csharp
// old
    public const string PasswordChanged = "password.changed";
// new
    public const string PasswordChanged = "password.changed";

    // Spec 0020 → Audit events.
    public const string ApiKeyCreated = "api_key.created";
    public const string ApiKeyRevoked = "api_key.revoked";
    public const string ApiKeyExpired = "api_key.expired";
    public const string ApiKeyVerificationRefused = "api_key.verification_refused";
```

```csharp
// old
        AccountConfirmed, AccountConfirmRefused, ProviderUnlinked, PasswordChanged,
        OrgSwitched,
    ];
// new
        AccountConfirmed, AccountConfirmRefused, ProviderUnlinked, PasswordChanged,
        OrgSwitched,
        ApiKeyCreated, ApiKeyRevoked, ApiKeyExpired, ApiKeyVerificationRefused,
    ];
```

`src/Auth.Server/Audit/AuditEntry.cs`, after `Details`:

```csharp
    /// <summary>
    /// The client address the row records, when it is not the request's (spec 0020: a verification records the end client the backend
    /// names, not the backend). Null: the request's address, as before.
    /// </summary>
    public string? ClientIp { get; init; }
```

`src/Auth.Server/Audit/AuditLog.cs`, the build line:

```csharp
// old
            ClientIp = http.HttpContext is { } context ? ClientAddress.Text(context) : null,
// new
            ClientIp = entry.ClientIp ?? (http.HttpContext is { } context ? ClientAddress.Text(context) : null),
```

The three count pins (each test asserts the size of `AuditKinds.All`): change `33` to `37` in
`AuditProviderFlowsTests.cs:40`, `AuditSettingsFlowsTests.cs:60` and `OrgCreateTests.cs:134`, and add the comment
`// 37 since spec 0020 (four api_key kinds)` on the line. Read each line first: if it asserts something other than the
count of kinds, stop and report.

`tests/Auth.IntegrationTests/AuditTableTests.cs:91` pins the ordered list of every kind. Rename the method and append
the four kinds, in the order of `AuditKinds.All`:

```csharp
// old
    public void The_kinds_are_the_thirty_three_of_the_contract()   // spec 0011, criterion 28; spec 0012, criterion 25; spec 0015: org.switched
// new
    public void The_kinds_are_the_thirty_seven_of_the_contract()   // spec 0011, criterion 28; spec 0012, criterion 25; spec 0015: org.switched; spec 0020: api_key.*
```

```csharp
// old
                "org.switched",
            ],
            AuditKinds.All);
// new
                "org.switched",
                "api_key.created", "api_key.revoked", "api_key.expired", "api_key.verification_refused",
            ],
            AuditKinds.All);
```

If a count pin's test name says "thirty_three", rename it to "thirty_seven" in the same edit.

- [ ] **Step 4: Run**

```
dotnet build Auth-Core.slnx -warnaserror -v q -nologo -maxcpucount:2
dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*ApiKeyCliTests" --filter-class "*ApiKeyCliRefusalTests" --filter-class "*AdminArgumentsTests" --filter-class "*AdminCliTests" -maxThreads 2
dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*AuditProviderFlowsTests" --filter-class "*AuditSettingsFlowsTests" --filter-class "*OrgCreateTests" --filter-class "*AuditTableTests" --filter-class "*AuditLogTests" --filter-class "*AuditClientAddressTests" -maxThreads 2
```

- [ ] **Step 5: Hand back** uncommitted, with the unicode scan. Proposed subject:
  `feat(api-keys): create-key, revoke-key and list-keys with their audit rows`

### Task 4: Reserving limiter, end-client address, audit dedup

**Files**
- Create: `src/Auth.Server/ApiKeys/ReservingLimiter.cs`, `src/Auth.Server/ApiKeys/KeyedAuditDedup.cs`,
  `src/Auth.Server/ApiKeys/ApiKeyAddress.cs`, `src/Auth.Server/ApiKeys/ApiKeyLimits.cs`
- Test: `tests/Auth.IntegrationTests/ReservingLimiterTests.cs`, `tests/Auth.IntegrationTests/ApiKeyAddressTests.cs`

**Interfaces this task fixes for later tasks**
- `Reservation(bool Allowed, int RetryAfterSeconds, bool Overflow, string Partition, long Segment)`;
  `ReservingLimiter.TryReserve(partition, limit)`, `Refund(reservation)`, `OverflowPartition`, `PartitionCount`.
- `KeyedAuditDedup.ShouldRecord(string key)`.
- `ApiKeyAddress.MaxLength` (45), `TryParse(string, out IPAddress?)`, `Normalize(IPAddress?)`.
- `ApiKeyLimits.Refusals`, `WrongVerifier`, `RefusalLimitAudit`, `VerifierAudit`.

**Flow.** The limiter of spec 0008 (`SlidingWindowLimiter`) counts a request and never gives it back, and is keyed by
`RatePolicy`. The verification needs a slot that is reserved before the lookup and refunded when the key is active
(spec step 6), so this task adds a limiter of the same shape (six segments of ten seconds, the monotonic clock, the
200,000-partition cap with a shared `overflow` partition, a sweep once a minute) with a `Refund`. A refund gives back
the segment it took, and only while that segment is still in the window, so a refund can never make room that was not
taken. The reservation is made under the window's lock, so 200 parallel requests cannot pass a limit of 10 together.
`SlidingWindowLimiter` is not changed (D15). `KeyedAuditDedup` is `RateLimitAudit` keyed by a string, so the two new
rows have dedup keys of their own. `ApiKeyAddress` reads `client_ip`: a dotted-quad IPv4 address exactly as
`IPAddress` writes it, or an IPv6 address of hex digits, colons and dots with an optional zone, which is dropped (D16).

- [ ] **Step 1: Write the failing tests**

`tests/Auth.IntegrationTests/ReservingLimiterTests.cs`:

```csharp
using Auth.Server.ApiKeys;
using Microsoft.Extensions.Time.Testing;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → Limits: the reserving limiter of the refusal limit and of the verifier limit (criterion 13, unit part).</summary>
public sealed class ReservingLimiterTests
{
    // 2026-01-01T00:00:00Z: a multiple of ten seconds, so a segment starts exactly here.
    private static readonly DateTimeOffset Start = DateTimeOffset.FromUnixTimeSeconds(1_767_225_600);

    private readonly FakeTimeProvider _clock = new(Start);

    [Fact]
    public void Exactly_the_limit_is_reserved_and_the_next_is_refused_with_the_time_to_wait()
    {
        var limiter = new ReservingLimiter(_clock);
        for (var i = 0; i < 10; i++)
        {
            Assert.True(limiter.TryReserve("203.0.113.9", 10).Allowed, $"reservation {i + 1}");
        }

        var refused = limiter.TryReserve("203.0.113.9", 10);

        Assert.False(refused.Allowed);
        Assert.Equal(60, refused.RetryAfterSeconds);
        Assert.False(refused.Overflow);
    }

    [Fact]
    public void A_refund_gives_the_slot_back()
    {
        var limiter = new ReservingLimiter(_clock);
        for (var i = 0; i < 100; i++)
        {
            var reservation = limiter.TryReserve("203.0.113.9", 10);
            Assert.True(reservation.Allowed, $"reservation {i + 1}");
            limiter.Refund(reservation);
        }

        Assert.True(limiter.TryReserve("203.0.113.9", 10).Allowed);
    }

    [Fact]
    public void A_refund_after_its_segment_left_the_window_gives_nothing_back()
    {
        var limiter = new ReservingLimiter(_clock);
        var early = limiter.TryReserve("a", 10);
        _clock.Advance(TimeSpan.FromSeconds(61));
        for (var i = 0; i < 10; i++)
        {
            Assert.True(limiter.TryReserve("a", 10).Allowed);
        }

        limiter.Refund(early);   // its segment is gone: no room is made
        limiter.Refund(limiter.TryReserve("a", 10));   // a refused reservation is not refunded either

        Assert.False(limiter.TryReserve("a", 10).Allowed);
    }

    [Fact]
    public void The_window_slides_and_partitions_are_independent()
    {
        var limiter = new ReservingLimiter(_clock);
        for (var i = 0; i < 10; i++)
        {
            limiter.TryReserve("a", 10);
        }

        Assert.True(limiter.TryReserve("b", 10).Allowed);
        _clock.Advance(TimeSpan.FromSeconds(59));
        Assert.False(limiter.TryReserve("a", 10).Allowed);
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(limiter.TryReserve("a", 10).Allowed);
    }

    [Fact]
    public void Past_the_cap_new_partitions_share_the_overflow_partition()
    {
        var limiter = new ReservingLimiter(_clock, maxPartitions: 2);
        limiter.TryReserve("a", 10);
        limiter.TryReserve("b", 10);

        var third = limiter.TryReserve("c", 3);
        limiter.TryReserve("d", 3);
        limiter.TryReserve("e", 3);
        var sixth = limiter.TryReserve("f", 3);

        Assert.True(third.Overflow);
        Assert.Equal(ReservingLimiter.OverflowPartition, third.Partition);
        Assert.False(sixth.Allowed);
        Assert.Equal(3, limiter.PartitionCount);
    }

    [Fact]
    public void Idle_partitions_are_swept()
    {
        var limiter = new ReservingLimiter(_clock);
        limiter.TryReserve("a", 10);
        _clock.Advance(TimeSpan.FromMinutes(2));

        limiter.TryReserve("b", 10);

        Assert.Equal(1, limiter.PartitionCount);
    }

    [Fact]
    public async Task Two_hundred_parallel_reservations_pass_the_limit_ten_times()
    {
        var limiter = new ReservingLimiter(_clock);
        using var start = new ManualResetEventSlim();
        var tasks = Enumerable.Range(0, 200)
            .Select(_ => Task.Run(() =>
            {
                start.Wait(TestContext.Current.CancellationToken);
                return limiter.TryReserve("203.0.113.9", 10).Allowed;
            }))
            .ToList();
        start.Set();

        var results = await Task.WhenAll(tasks);

        Assert.Equal(10, results.Count(allowed => allowed));
    }

    [Fact]
    public void The_dedup_records_a_key_once_a_minute_and_keys_apart()
    {
        var dedup = new KeyedAuditDedup(_clock);

        Assert.True(dedup.ShouldRecord("203.0.113.9"));
        Assert.False(dedup.ShouldRecord("203.0.113.9"));
        Assert.True(dedup.ShouldRecord("203.0.113.10"));
        _clock.Advance(TimeSpan.FromSeconds(60));
        Assert.True(dedup.ShouldRecord("203.0.113.9"));
    }

    [Fact]
    public void The_limits_hold_four_separate_instances()
    {
        var limits = new ApiKeyLimits(_clock);

        for (var i = 0; i < 10; i++)
        {
            limits.Refusals.TryReserve("a", 10);
        }

        Assert.True(limits.WrongVerifier.TryReserve("a", 10).Allowed);
        Assert.True(limits.RefusalLimitAudit.ShouldRecord("a"));
        Assert.True(limits.VerifierAudit.ShouldRecord("a"));
    }
}
```

Teeth: make `Refund` decrement without checking the segment id and
`A_refund_after_its_segment_left_the_window_gives_nothing_back` turns red; take the window's lock out of `TryReserve`
and the parallel test turns red (run it a few times).

`tests/Auth.IntegrationTests/ApiKeyAddressTests.cs`:

```csharp
using Auth.Server.ApiKeys;
using Auth.Server.Network;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → verify step 5: the end-client address and its partition (criterion 13, unit part).</summary>
public sealed class ApiKeyAddressTests
{
    [Theory]
    [InlineData("203.0.113.9", "203.0.113.9", "203.0.113.9")]
    [InlineData("::ffff:203.0.113.9", "203.0.113.9", "203.0.113.9")]
    [InlineData("::FFFF:203.0.113.9", "203.0.113.9", "203.0.113.9")]
    [InlineData("2001:db8::1", "2001:db8::1", "2001:db8::/64")]
    [InlineData("2001:db8::1%eth0", "2001:db8::1", "2001:db8::/64")]
    [InlineData("fe80::1%3", "fe80::1", "fe80::/64")]
    [InlineData("2001:0db8:0000:0000:0000:ff00:0042:8329", "2001:db8::ff00:42:8329", "2001:db8::/64")]
    public void A_valid_address_is_normalised_and_partitioned(string text, string address, string partition)
    {
        Assert.True(ApiKeyAddress.TryParse(text, out var parsed));
        Assert.Equal(address, parsed.ToString());
        Assert.Equal(partition, ClientAddress.PartitionOf(parsed));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("1")]
    [InlineData("1.2.3")]
    [InlineData("010.0.0.1")]
    [InlineData("0x7f.0.0.1")]
    [InlineData(" 203.0.113.9")]
    [InlineData("203.0.113.9 ")]
    [InlineData("203.0.113.9%eth0")]
    [InlineData("[2001:db8::1]")]
    [InlineData("[2001:db8::1]:443")]
    [InlineData("2001:db8::1%")]
    [InlineData("2001:db8::1%eth 0")]
    [InlineData("example.org")]
    [InlineData("203.0.113.9:443")]
    public void Anything_else_is_not_an_address(string text)
    {
        Assert.False(ApiKeyAddress.TryParse(text, out var parsed));
        Assert.Null(parsed);
    }

    [Fact]
    public void An_address_over_45_characters_is_refused_even_when_it_parses()
    {
        var fortyFive = "2001:db8::1%" + new string('a', 33);
        var fortySix = fortyFive + "a";

        Assert.Equal(45, fortyFive.Length);
        Assert.True(ApiKeyAddress.TryParse(fortyFive, out var kept));
        Assert.Equal("2001:db8::1", kept.ToString());
        Assert.Equal(46, fortySix.Length);
        Assert.False(ApiKeyAddress.TryParse(fortySix, out _));
        Assert.True(ApiKeyAddress.TryParse("0000:0000:0000:0000:0000:ffff:203.0.113.9", out var mapped));
        Assert.Equal("203.0.113.9", mapped.ToString());
    }

    [Fact]
    public void A_caller_address_is_normalised_the_same_way()
    {
        Assert.Null(ApiKeyAddress.Normalize(null));
        Assert.Equal("203.0.113.9", ApiKeyAddress.Normalize(System.Net.IPAddress.Parse("::ffff:203.0.113.9"))!.ToString());
        Assert.Equal("fe80::1", ApiKeyAddress.Normalize(System.Net.IPAddress.Parse("fe80::1%3"))!.ToString());
        Assert.Equal("198.51.100.7", ApiKeyAddress.Normalize(System.Net.IPAddress.Parse("198.51.100.7"))!.ToString());
    }
}
```

Teeth: drop the `ToString() != bare` check and the `"1"` and `"010.0.0.1"` rows turn red; keep the zone and the
`%eth0` row's address turns red.

- [ ] **Step 2: Watch them fail** (they do not compile).

- [ ] **Step 3: Implement**

`src/Auth.Server/ApiKeys/ReservingLimiter.cs`:

```csharp
using System.Collections.Concurrent;

namespace Auth.Server.ApiKeys;

/// <summary>
/// The outcome of a reservation: whether a slot was taken, the seconds to wait when not, whether the partition was the shared overflow one,
/// and where the slot was taken (the partition and the segment), so that <see cref="ReservingLimiter.Refund"/> gives back exactly that slot.
/// </summary>
public readonly record struct Reservation(bool Allowed, int RetryAfterSeconds, bool Overflow, string Partition, long Segment);

/// <summary>
/// A sliding window of six ten-second segments per partition, like <see cref="RateLimiting.SlidingWindowLimiter"/>, whose slots are
/// reserved before the work they guard and can be given back (spec 0020 → Limits). A slot is reserved under the window's lock, so parallel
/// requests cannot pass the limit together. A refund gives back the slot of its own segment, and only while that segment is still in the
/// window. Time is the clock's monotonic timestamp. Past <see cref="DefaultMaxPartitions"/> partitions, a new one shares
/// <see cref="OverflowPartition"/>; idle partitions are swept once a minute.
/// </summary>
public sealed class ReservingLimiter
{
    public const int DefaultMaxPartitions = 200_000;
    public const string OverflowPartition = "overflow";

    private const int Segments = 6;
    private const long SegmentMilliseconds = 10_000;
    private const long SweepIntervalMilliseconds = 60_000;

    private readonly TimeProvider _clock;
    private readonly int _maxPartitions;
    private readonly ConcurrentDictionary<string, Window> _windows = new(StringComparer.Ordinal);
    private readonly long _started;
    private long _lastSweep;
    private int _count;

    public ReservingLimiter(TimeProvider clock)
        : this(clock, DefaultMaxPartitions)
    {
    }

    internal ReservingLimiter(TimeProvider clock, int maxPartitions)
    {
        ArgumentNullException.ThrowIfNull(clock);

        _clock = clock;
        _maxPartitions = maxPartitions;
        _started = clock.GetTimestamp();
    }

    public int PartitionCount => _windows.Count;

    public Reservation TryReserve(string partition, int limit)
    {
        ArgumentNullException.ThrowIfNull(partition);

        var now = ElapsedMilliseconds();
        SweepIfDue(now);
        while (true)
        {
            var key = partition;
            var overflow = false;
            if (!_windows.TryGetValue(key, out var window))
            {
                overflow = Volatile.Read(ref _count) >= _maxPartitions;
                key = overflow ? OverflowPartition : partition;
                window = _windows.TryGetValue(key, out var existing) ? existing : Add(key);
                if (window is null)
                {
                    continue;   // another request added it, and it was swept at once: look again
                }
            }

            lock (window)
            {
                if (window.Removed)
                {
                    continue;   // swept between the lookup and the lock: take a new one
                }

                var (allowed, retryAfterSeconds, segment) = window.TryReserve(now, limit);
                return new Reservation(allowed, retryAfterSeconds, overflow, key, segment);
            }
        }
    }

    /// <summary>Gives back the slot of an allowed reservation; nothing when it was refused or its segment has left the window.</summary>
    public void Refund(Reservation reservation)
    {
        if (!reservation.Allowed || reservation.Partition is null || !_windows.TryGetValue(reservation.Partition, out var window))
        {
            return;
        }

        lock (window)
        {
            if (!window.Removed)
            {
                window.Refund(reservation.Segment);
            }
        }
    }

    private Window? Add(string key)
    {
        var created = new Window();
        if (_windows.TryAdd(key, created))
        {
            Interlocked.Increment(ref _count);
            return created;
        }

        return _windows.TryGetValue(key, out var existing) ? existing : null;
    }

    private long ElapsedMilliseconds() => (long)_clock.GetElapsedTime(_started).TotalMilliseconds;

    private void SweepIfDue(long now)
    {
        var last = Interlocked.Read(ref _lastSweep);
        if (now - last < SweepIntervalMilliseconds || Interlocked.CompareExchange(ref _lastSweep, now, last) != last)
        {
            return;
        }

        foreach (var (key, window) in _windows)
        {
            lock (window)
            {
                if (window.IsIdle(now))
                {
                    window.Removed = true;
                    if (_windows.TryRemove(new KeyValuePair<string, Window>(key, window)))
                    {
                        Interlocked.Decrement(ref _count);
                    }
                }
            }
        }
    }

    private sealed class Window
    {
        private readonly long[] _ids = new long[Segments];
        private readonly int[] _counts = new int[Segments];
        private long _newest = long.MinValue;

        public Window() => Array.Fill(_ids, long.MinValue);

        public bool Removed { get; set; }

        public bool IsIdle(long now) => _newest <= (now / SegmentMilliseconds) - Segments;

        public (bool Allowed, int RetryAfterSeconds, long Segment) TryReserve(long now, int limit)
        {
            var current = now / SegmentMilliseconds;
            var total = 0;
            for (var i = 0; i < Segments; i++)
            {
                if (_ids[i] > current - Segments)
                {
                    total += _counts[i];
                }
            }

            if (total < limit)
            {
                var slot = (int)(current % Segments);
                if (_ids[slot] != current)
                {
                    _ids[slot] = current;
                    _counts[slot] = 0;
                }

                _counts[slot]++;
                _newest = current;
                return (true, 0, current);
            }

            // Refused. Segments leave the window oldest first; the answer is when enough of them have left.
            var remaining = total;
            for (var id = current - Segments + 1; id <= current; id++)
            {
                var slot = (int)(((id % Segments) + Segments) % Segments);
                if (_ids[slot] != id)
                {
                    continue;
                }

                remaining -= _counts[slot];
                if (remaining < limit)
                {
                    var leavesAt = (id + Segments) * SegmentMilliseconds;
                    return (false, (int)Math.Max(1, (leavesAt - now + 999) / 1000), current);
                }
            }

            return (false, 60, current);
        }

        public void Refund(long segment)
        {
            var slot = (int)(((segment % Segments) + Segments) % Segments);
            if (_ids[slot] == segment && _counts[slot] > 0)
            {
                _counts[slot]--;
            }
        }
    }
}
```

`src/Auth.Server/ApiKeys/KeyedAuditDedup.cs`:

```csharp
using System.Collections.Concurrent;

namespace Auth.Server.ApiKeys;

/// <summary>
/// At most one audit row per key per minute (spec 0020 → Limits): the <c>rate_limit.hit</c> of the refusal limit and the
/// <c>invalid_verifier</c> row each use an instance of their own, so one never suppresses the other or a row of spec 0008. The same rules
/// as <see cref="RateLimiting.RateLimitAudit"/>: the monotonic clock, entries older than a minute forgotten once a minute.
/// </summary>
public sealed class KeyedAuditDedup(TimeProvider clock)
{
    private const long WindowMilliseconds = 60_000;

    private readonly ConcurrentDictionary<string, long> _recorded = new(StringComparer.Ordinal);
    private readonly long _started = clock.GetTimestamp();
    private long _lastSweep;

    public bool ShouldRecord(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        var now = (long)clock.GetElapsedTime(_started).TotalMilliseconds;
        SweepIfDue(now);
        while (true)
        {
            if (_recorded.TryGetValue(key, out var seen))
            {
                if (now - seen < WindowMilliseconds)
                {
                    return false;
                }

                if (_recorded.TryUpdate(key, now, seen))
                {
                    return true;
                }
            }
            else if (_recorded.TryAdd(key, now))
            {
                return true;
            }
        }
    }

    private void SweepIfDue(long now)
    {
        var last = Interlocked.Read(ref _lastSweep);
        if (now - last < WindowMilliseconds || Interlocked.CompareExchange(ref _lastSweep, now, last) != last)
        {
            return;
        }

        foreach (var (key, seen) in _recorded)
        {
            if (now - seen >= WindowMilliseconds)
            {
                _recorded.TryRemove(new KeyValuePair<string, long>(key, seen));
            }
        }
    }
}
```

`src/Auth.Server/ApiKeys/ApiKeyAddress.cs`:

```csharp
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;

namespace Auth.Server.ApiKeys;

/// <summary>
/// The end-client address of a verification (spec 0020 → verify step 5). <c>client_ip</c> is at most 45 characters and is either an IPv4
/// address in the dotted form <see cref="IPAddress"/> itself writes (no leading zeros, no short forms) or an IPv6 address of hex digits,
/// colons and dots with an optional zone. An IPv4-mapped IPv6 address becomes its IPv4 address and the zone is dropped; the partition is
/// then <see cref="Network.ClientAddress.PartitionOf(IPAddress?)"/>.
/// </summary>
public static class ApiKeyAddress
{
    public const int MaxLength = 45;

    public static bool TryParse(string text, [NotNullWhen(true)] out IPAddress? address)
    {
        ArgumentNullException.ThrowIfNull(text);

        address = null;
        if (text.Length is 0 or > MaxLength)
        {
            return false;
        }

        var zone = text.IndexOf('%', StringComparison.Ordinal);
        var bare = zone < 0 ? text : text[..zone];
        if (bare.Contains(':', StringComparison.Ordinal))
        {
            if (zone >= 0 && !IsZone(text.AsSpan(zone + 1)))
            {
                return false;
            }

            foreach (var c in bare)
            {
                if (!char.IsAsciiHexDigit(c) && c is not (':' or '.'))
                {
                    return false;
                }
            }

            if (!IPAddress.TryParse(bare, out var v6) || v6.AddressFamily != AddressFamily.InterNetworkV6)
            {
                return false;
            }

            address = Normalize(v6);
            return true;
        }

        if (zone >= 0 || !IPAddress.TryParse(bare, out var v4) || v4.AddressFamily != AddressFamily.InterNetwork
            || !string.Equals(v4.ToString(), bare, StringComparison.Ordinal))
        {
            return false;
        }

        address = v4;
        return true;
    }

    /// <summary>An IPv4-mapped address as its IPv4 address, an IPv6 address without its zone; anything else as it is.</summary>
    public static IPAddress? Normalize(IPAddress? address) => address switch
    {
        null => null,
        { IsIPv4MappedToIPv6: true } => address.MapToIPv4(),
        { AddressFamily: AddressFamily.InterNetworkV6, ScopeId: not 0 } => new IPAddress(address.GetAddressBytes()),
        _ => address,
    };

    private static bool IsZone(ReadOnlySpan<char> zone)
    {
        if (zone.IsEmpty)
        {
            return false;
        }

        foreach (var c in zone)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-' or '.'))
            {
                return false;
            }
        }

        return true;
    }
}
```

`src/Auth.Server/ApiKeys/ApiKeyLimits.cs`:

```csharp
namespace Auth.Server.ApiKeys;

/// <summary>
/// The in-memory limits of spec 0020, one set per instance (ADR 0001): the refusal limit per end-client partition (step 6), the limit of
/// wrong or missing verifier secrets per caller partition (step 4), and the two dedups of their audit rows. A singleton.
/// </summary>
public sealed class ApiKeyLimits(TimeProvider clock)
{
    public ReservingLimiter Refusals { get; } = new(clock);

    public ReservingLimiter WrongVerifier { get; } = new(clock);

    /// <summary>The <c>rate_limit.hit</c> rows with <c>policy</c> <c>api_key_refusals</c>.</summary>
    public KeyedAuditDedup RefusalLimitAudit { get; } = new(clock);

    /// <summary>The <c>api_key.verification_refused</c> rows with <c>reason</c> <c>invalid_verifier</c>.</summary>
    public KeyedAuditDedup VerifierAudit { get; } = new(clock);
}
```

In `src/Auth.Server/Program.cs`, register it after `ApiKeyFeature` (Task 1's line):

```csharp
// old
builder.Services.AddSingleton<ApiKeyFeature>();
// new
builder.Services.AddSingleton<ApiKeyFeature>();
builder.Services.AddSingleton<ApiKeyLimits>();
```

- [ ] **Step 4: Run**

```
dotnet build Auth-Core.slnx -warnaserror -v q -nologo -maxcpucount:2
dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*ReservingLimiterTests" --filter-class "*ApiKeyAddressTests" --filter-class "*SlidingWindowLimiterTests" --filter-class "*RateLimitAuditTests" -maxThreads 2
```

- [ ] **Step 5: Hand back** uncommitted, with the unicode scan. Proposed subject:
  `feat(api-keys): reserving limiter, end-client address and audit dedup`

### Task 5: `POST /auth/keys/verify`, the per-IP exemption, OpenAPI on

**Files**
- Create: `src/Auth.Server/ApiKeys/ApiKeyPaths.cs`, `src/Auth.Server/ApiKeys/ApiKeyStore.cs`,
  `src/Auth.Server/ApiKeys/ApiKeyVerifier.cs`, `src/Auth.Server/ApiKeys/ApiKeyEndpoints.cs`,
  `tests/Auth.IntegrationTests/Infrastructure/ApiKeyTestBase.cs`
- Modify: `src/Auth.Server/RateLimiting/RatePolicy.cs`, `src/Auth.Server/RateLimiting/RateLimitMiddleware.cs`,
  `src/Auth.Server/Api/JsonCharsetGuard.cs`, `src/Auth.Server/Api/OpenApiSetup.cs`, `src/Auth.Server/Program.cs`
- Test: `tests/Auth.IntegrationTests/ApiKeyVerifyTests.cs`, `ApiKeyVerifyRefusalTests.cs`,
  `ApiKeyVerifierHeaderTests.cs`, `ApiKeyOpenApiTests.cs`; new methods in `RatePolicyTests.cs`

**Interfaces this task fixes for later tasks**
- `ApiKeyPaths.Verify`, `VerifierHeader`, `IsVerify(PathString)`.
- `IApiKeyStore.FindAsync(id, ct)` and `StoredKey`; the test probe `LookupProbe` and `CountingApiKeyStore` in
  `ApiKeyTestBase`.
- `ApiKeyVerifier.VerifyAsync(key, ct)` returning `KeyVerdict(StoredKey? Key, string? Reason)`; `RefusalReasons`.
- `ApiKeyTestBase`: `BackendAddress`, `EndClient`, `Lookups`, `CreateKeyAsync`, `InsertKeyAsync`, `VerifyAsync`,
  `VerifyKeyAsync`, `Fingerprint`; the static `ResponseFingerprint.OfAsync` for tests on another base.

**Flow.** The endpoint is mapped only when the feature is on at start (D17): the manifest is activated before the
routes are mapped and is not reloaded while the host runs, so with the feature off the path is an unmapped path in
every respect (status, headers, body, per-IP policy, OpenAPI document), which criterion 19 asks for. When on, the
route is `MapPost`, so another method gets the routing's `405` with `Allow: POST`; `RatePolicies.Classify` gives the
path no policy (any method) and the charset guard lets a non-POST through to that `405` (step 1 before step 2). The
handler runs steps 3 to 7 in order. The lookup goes through `IApiKeyStore`, so the tests can count lookups with a
probe (criterion 13) instead of counting SQL statements. Every refusal does one lookup by id (a malformed key looks up
`ApiKeyFormat.ImpossibleId`) and one `FixedTimeEquals` against the row's hash or the dummy hash.

- [ ] **Step 1: Write the failing tests**

`tests/Auth.IntegrationTests/Infrastructure/ApiKeyTestBase.cs`:

```csharp
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Auth.Infrastructure.Persistence;
using Auth.Server.Admin;
using Auth.Server.ApiKeys;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>Counts the lookups of the key store: the probe of criteria 13 and 17.</summary>
public sealed class LookupProbe
{
    private int _count;

    public int Count => Volatile.Read(ref _count);

    public void Add() => Interlocked.Increment(ref _count);
}

/// <summary>The real store, counted.</summary>
public sealed class CountingApiKeyStore(IApiKeyStore inner, LookupProbe probe) : IApiKeyStore
{
    public Task<StoredKey?> FindAsync(string id, CancellationToken cancellationToken)
    {
        probe.Add();
        return inner.FindAsync(id, cancellationToken);
    }
}

/// <summary>A key the tests made, whole.</summary>
public sealed record TestKey(string Id, string Key, string Expires);

/// <summary>
/// A host with the feature on (spec 0020), the remote-address header of <see cref="AuditTestBase"/>, and a counted key store. Requests to the
/// verification endpoint come from <see cref="BackendAddress"/> and name <see cref="EndClient"/> unless told otherwise.
/// </summary>
public abstract partial class ApiKeyTestBase : AuditTestBase
{
    protected const string BackendAddress = "198.51.100.7";
    protected const string EndClient = "203.0.113.20";

    /// <param name="verifierSecret">Replaces the valid secret <see cref="AuthAppFactory.WithApiKeys"/> sets (the host starts in
    /// <c>InitializeAsync</c>, so a setting must be made here, not in a test).</param>
    protected ApiKeyTestBase(PostgresFixture postgres, KeyMaterialFixture keys, int? maxLifetimeDays = null, string? verifierSecret = null)
        : base(postgres, keys)
    {
        Factory.WithApiKeys(maxLifetimeDays).WithServices(services => services.AddScoped<IApiKeyStore>(
            provider => new CountingApiKeyStore(new ApiKeyStore(provider.GetRequiredService<AuthDbContext>()), Lookups)));
        if (verifierSecret is not null)
        {
            Factory.WithSetting(ApiKeySettings.VerifierSecretKey, verifierSecret);
        }
    }

    protected LookupProbe Lookups { get; } = new();

    [GeneratedRegex("^id (\\S+)\\nkey (\\S+)\\nexpires (\\S+)\\n$")]
    private static partial Regex Created();

    /// <summary>A key made by the operator's command.</summary>
    protected async Task<TestKey> CreateKeyAsync(Guid org, string permissions = "reports:read", string days = "30")
    {
        var run = await OperatorCli.RunAsync(
            Factory, "create-key", "--org", org.ToString("D"), "--label", "test key", "--permissions", permissions, "--days", days);
        Assert.Equal(AdminCli.Done, run.Exit);
        var match = Created().Match(run.Out.Replace("\r\n", "\n", StringComparison.Ordinal));
        Assert.True(match.Success);
        return new TestKey(match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value);
    }

    /// <summary>
    /// A key written straight to the table, for an expiry the command cannot give. The host's clock is <c>Clock</c> of
    /// <see cref="SessionTestBase"/>, which stands still unless a test moves it: give expiries relative to <c>Clock.GetUtcNow()</c>.
    /// </summary>
    protected async Task<TestKey> InsertKeyAsync(
        Guid org, DateTimeOffset expiresAt, DateTimeOffset? revokedAt = null, string[]? permissions = null)
    {
        var issued = ApiKeyFormat.NewKey();
        await InDbAsync(async db =>
        {
            db.ApiKeys.Add(new ApiKey
            {
                Id = issued.Id,
                CompanyId = org,
                Label = "inserted",
                Permissions = permissions ?? ["reports:read"],
                SecretHash = ApiKeyFormat.Hash(issued.Key),
                CreatedAt = Clock.GetUtcNow().AddDays(-1),
                ExpiresAt = expiresAt,
                RevokedAt = revokedAt,
            });
            return await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        });
        return new TestKey(issued.Id, issued.Key, ApiKeyFormat.Timestamp(expiresAt));
    }

    /// <summary>
    /// A raw call of the endpoint. <paramref name="verifiers"/>: the values of the verifier header, the right secret once when null.
    /// <paramref name="body"/> is sent as JSON unless it is a string, which is sent as it is.
    /// </summary>
    protected async Task<HttpResponseMessage> VerifyAsync(
        object? body, IReadOnlyList<string>? verifiers = null, string from = BackendAddress, HttpMethod? method = null, string path = ApiKeyPaths.Verify)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Post, path);
        request.Headers.Add(AuthAppFactory.RemoteAddressHeader, from);
        foreach (var value in verifiers ?? [Factory.VerifierSecret])
        {
            request.Headers.TryAddWithoutValidation(ApiKeyPaths.VerifierHeader, value);
        }

        request.Content = body switch
        {
            null => null,
            string text => new StringContent(text, System.Text.Encoding.UTF8, "application/json"),
            _ => JsonContent.Create(body),
        };
        return await Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    /// <summary>A verification of <paramref name="key"/> for <paramref name="clientIp"/> (none when null).</summary>
    protected Task<HttpResponseMessage> VerifyKeyAsync(string key, string? clientIp = EndClient, string from = BackendAddress) =>
        VerifyAsync(clientIp is null ? new { key } : new { key, client_ip = clientIp }, from: from);

    protected static async Task<JsonObject> JsonAsync(HttpResponseMessage response) =>
        JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!.AsObject();

    /// <summary>Status, every header but <c>Date</c> with its values, and the body: what criterion 10 compares.</summary>
    protected static Task<string> Fingerprint(HttpResponseMessage response) => ResponseFingerprint.OfAsync(response);
}

/// <summary>Status, every header but <c>Date</c> with its values, and the body (criteria 10, 17 and 19 compare answers by it).</summary>
public static class ResponseFingerprint
{
    public static async Task<string> OfAsync(HttpResponseMessage response)
    {
        ArgumentNullException.ThrowIfNull(response);

        var headers = response.Headers.Concat(response.Content.Headers)
            .Where(h => !h.Key.Equals("Date", StringComparison.OrdinalIgnoreCase))
            .Select(h => h.Key.ToLowerInvariant() + ": " + string.Join(", ", h.Value))
            .Order(StringComparer.Ordinal);
        return (int)response.StatusCode + "\n" + string.Join("\n", headers) + "\n\n"
            + await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }
}
```

`tests/Auth.IntegrationTests/ApiKeyVerifyTests.cs`:

```csharp
using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Auth.Server.Tenancy;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → verify: the active answer, the request's shape, revocation and expiry (criteria 9, 15, 16).</summary>
public sealed class ApiKeyVerifyTests(PostgresFixture postgres, KeyMaterialFixture keys) : ApiKeyTestBase(postgres, keys)
{
    [Fact]
    public async Task An_active_key_gets_its_company_permissions_expiry_and_cache_time()   // criterion 9
    {
        var org = await CreateCompanyAsync();
        var key = await CreateKeyAsync(org, "reports:approve,reports:read");

        using var response = await VerifyKeyAsync(key.Key);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        var body = await JsonAsync(response);
        Assert.True(body["active"]!.GetValue<bool>());
        Assert.Equal(key.Id, body["key_id"]!.GetValue<string>());
        Assert.Equal(org.ToString("D"), body["org_id"]!.GetValue<string>());
        Assert.Equal(["reports:approve", "reports:read"], body["permissions"]!.AsArray().Select(p => p!.GetValue<string>()));
        Assert.Equal(key.Expires, body["expires_at"]!.GetValue<string>());
        Assert.Equal(30, body["cache_for"]!.GetValue<int>());
        Assert.Equal(["active", "cache_for", "expires_at", "key_id", "org_id", "permissions"], body.Select(p => p.Key).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(key.Key[26..], await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Near_its_expiry_the_cache_time_is_the_seconds_left_and_at_least_one()   // criterion 9
    {
        var org = await CreateCompanyAsync();
        // Half seconds, so that the database's microsecond precision cannot move the floor.
        var soon = await InsertKeyAsync(org, Clock.GetUtcNow().AddSeconds(12.5));
        var verySoon = await InsertKeyAsync(org, Clock.GetUtcNow().AddSeconds(1.5));

        using var first = await VerifyKeyAsync(soon.Key);
        using var second = await VerifyKeyAsync(verySoon.Key);

        Assert.Equal(12, (await JsonAsync(first))["cache_for"]!.GetValue<int>());
        Assert.Equal(1, (await JsonAsync(second))["cache_for"]!.GetValue<int>());
    }

    [Fact]
    public async Task A_permission_removed_from_the_manifest_is_dropped_at_once()   // criterion 9
    {
        var org = await CreateCompanyAsync();
        var key = await CreateKeyAsync(org, "reports:approve,reports:read");
        Holder.Set(
            ManifestParser.Parse("permissions: [reports:read]\ndefault_roles:\n  admin: [\"*\"]\napi_keys:\n  enabled: true\n").Manifest!, null);

        using var response = await VerifyKeyAsync(key.Key);

        var body = await JsonAsync(response);
        Assert.True(body["active"]!.GetValue<bool>());
        Assert.Equal(["reports:read"], body["permissions"]!.AsArray().Select(p => p!.GetValue<string>()));

        Holder.Set(ManifestParser.Parse("permissions: [templates:manage]\ndefault_roles:\n  admin: [\"*\"]\napi_keys:\n  enabled: true\n").Manifest!, null);
        using var emptied = await VerifyKeyAsync(key.Key);
        var left = await JsonAsync(emptied);
        Assert.True(left["active"]!.GetValue<bool>());
        Assert.Empty(left["permissions"]!.AsArray());
    }

    [Fact]
    public async Task Revoked_is_refused_at_the_next_verification_and_expired_at_once()   // criterion 16
    {
        var org = await CreateCompanyAsync();
        var key = await CreateKeyAsync(org);
        using (var before = await VerifyKeyAsync(key.Key))
        {
            Assert.True((await JsonAsync(before))["active"]!.GetValue<bool>());
        }

        await OperatorCli.RunAsync(Factory, "revoke-key", "--key", key.Id);
        var expired = await InsertKeyAsync(org, Clock.GetUtcNow().AddSeconds(-1));
        var withinTheMargin = await InsertKeyAsync(org, Clock.GetUtcNow().AddMilliseconds(500));

        foreach (var refused in new[] { key.Key, expired.Key, withinTheMargin.Key })
        {
            using var response = await VerifyKeyAsync(refused);
            Assert.Equal("{\"active\":false}", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task The_key_is_read_from_the_body_only()   // criterion 15
    {
        var org = await CreateCompanyAsync();
        var key = await CreateKeyAsync(org);

        using var inQuery = await VerifyAsync(new { key = "not-a-key" }, path: ApiKeyPaths.Verify + "?key=" + key.Key);
        using var queryOnly = await VerifyAsync(null, path: ApiKeyPaths.Verify + "?key=" + key.Key);

        Assert.Equal("{\"active\":false}", await inQuery.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(HttpStatusCode.BadRequest, queryOnly.StatusCode);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("{\"key\":1}")]
    [InlineData("{\"key\":null}")]
    [InlineData("{\"key\":\"x\",\"client_ip\":1}")]
    [InlineData("{\"key\":\"x\",\"client_ip\":\"\"}")]
    [InlineData("{\"key\":\"x\",\"client_ip\":\"not an address\"}")]
    [InlineData("{\"key\":\"x\",\"client_ip\":\"2001:db8::1%aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\"}")]   // 46 characters
    [InlineData("not json")]
    public async Task A_body_that_is_not_the_contract_is_400_invalid_request(string body)   // spec step 5; criterion 13 (over 45 characters)
    {
        var before = Lookups.Count;

        using var response = await VerifyAsync(body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("{\"error\":\"invalid_request\"}", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(before, Lookups.Count);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    [InlineData("PATCH")]
    public async Task Another_method_is_405_with_allow_post_even_with_a_bad_charset(string method)   // spec step 1
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), ApiKeyPaths.Verify);
        request.Content = new StringContent("{}", System.Text.Encoding.Unicode, "application/json");

        using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal(["POST"], response.Content.Headers.Allow);
    }

    [Fact]
    public async Task A_body_in_another_charset_is_415()   // spec step 2
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ApiKeyPaths.Verify);
        request.Content = new StringContent("{\"key\":\"x\"}", System.Text.Encoding.Unicode, "application/json");

        using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task An_authorization_header_is_ignored()   // spec: no access token
    {
        var org = await CreateCompanyAsync();
        var key = await CreateKeyAsync(org);
        using var request = new HttpRequestMessage(HttpMethod.Post, ApiKeyPaths.Verify);
        request.Headers.Add(ApiKeyPaths.VerifierHeader, Factory.VerifierSecret);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "not-a-token");
        request.Content = System.Net.Http.Json.JsonContent.Create(new { key = key.Key });

        using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.True((await JsonAsync(response))["active"]!.GetValue<bool>());
    }
}
```

`tests/Auth.IntegrationTests/ApiKeyVerifyRefusalTests.cs`:

```csharp
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Auth.Server.Audit;
using Microsoft.EntityFrameworkCore;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → verify step 7 and Audit: one answer for every reason, a row with its reason (criterion 10).</summary>
public sealed class ApiKeyVerifyRefusalTests(PostgresFixture postgres, KeyMaterialFixture keys) : ApiKeyTestBase(postgres, keys)
{
    [Fact]
    public async Task Every_reason_gets_the_same_bytes_and_a_row_with_its_reason()
    {
        var org = await CreateCompanyAsync("Acme");
        var doomed = await CreateCompanyAsync("Gone");
        var good = await CreateKeyAsync(org);
        var revoked = await CreateKeyAsync(org);
        await OperatorCli.RunAsync(Factory, "revoke-key", "--key", revoked.Id);
        var expired = await InsertKeyAsync(org, Clock.GetUtcNow().AddDays(-1));
        var ofDeleted = await CreateKeyAsync(doomed);
        await InDbAsync(db => db.Companies.Where(c => c.Id == doomed).ExecuteDeleteAsync(TestContext.Current.CancellationToken));
        var unknown = ApiKeyFormat.NewKey().Key;
        var wrongSecret = good.Key[..26] + ApiKeyFormat.NewKey().Key[26..];
        var cases = new (string Key, string Reason, string? KeyId)[]
        {
            ("authcore_not_a_key", RefusalReasons.Malformed, null),
            (unknown, RefusalReasons.Unknown, null),
            (wrongSecret, RefusalReasons.WrongSecret, good.Id),
            (revoked.Key, RefusalReasons.Revoked, revoked.Id),
            (expired.Key, RefusalReasons.Expired, expired.Id),
            (ofDeleted.Key, RefusalReasons.Unknown, null),
        };

        var fingerprints = new List<string>();
        foreach (var (key, _, _) in cases)
        {
            using var response = await VerifyKeyAsync(key);
            fingerprints.Add(await Fingerprint(response));
        }

        Assert.Single(fingerprints.Distinct(StringComparer.Ordinal));
        Assert.EndsWith("\n\n{\"active\":false}", fingerprints[0], StringComparison.Ordinal);
        var rows = await AuditAsync(AuditKinds.ApiKeyVerificationRefused);
        Assert.Equal(cases.Length, rows.Count);

        // The rows share one instant (the host's clock stands still), so they are compared as a sorted list, not by position.
        var expected = cases.Select(c => (c.Reason, c.KeyId, c.KeyId is null ? (Guid?)null : org)).Order().ToList();
        var actual = rows.Select(r => (AuditApi.Text(r, "reason")!, AuditApi.Text(r, "key_id"), r.OrgId)).Order().ToList();
        Assert.Equal(expected, actual);
        Assert.All(rows, row =>
        {
            Assert.Equal(EndClient, row.ClientIp);
            Assert.Equal(BackendAddress, AuditApi.Text(row, "caller_ip"));
            Assert.Null(row.TargetId);
            Assert.Equal(
                AuditApi.Text(row, "key_id") is null ? ["caller_ip", "reason"] : ["caller_ip", "key_id", "reason"],
                AuditApi.DetailNames(row));
        });

        Assert.Equal(cases.Length, Lookups.Count);   // one lookup each, the malformed key included
    }

    [Fact]
    public async Task Without_client_ip_the_end_client_is_the_caller()
    {
        using var response = await VerifyKeyAsync(ApiKeyFormat.NewKey().Key, clientIp: null);

        var row = await SingleAsync(AuditKinds.ApiKeyVerificationRefused);
        Assert.Equal(BackendAddress, row.ClientIp);
        Assert.Equal(BackendAddress, AuditApi.Text(row, "caller_ip"));
    }

    [Fact]
    public async Task An_active_key_writes_no_row()
    {
        var key = await CreateKeyAsync(await CreateCompanyAsync());

        using var response = await VerifyKeyAsync(key.Key);

        Assert.Empty(await AuditAsync(AuditKinds.ApiKeyVerificationRefused));
    }
}
```

`tests/Auth.IntegrationTests/ApiKeyVerifierHeaderTests.cs`:

```csharp
using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Auth.Server.Audit;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → verify steps 3 and 4 (criteria 2 and 12).</summary>
public sealed class ApiKeyVerifierHeaderTests(PostgresFixture postgres, KeyMaterialFixture keys) : ApiKeyTestBase(postgres, keys)
{
    public static TheoryData<string[]> WrongHeaders() => new()
    {
        Array.Empty<string>(),
        new[] { "wrong" },
        new[] { "" },
    };

    [Theory]
    [MemberData(nameof(WrongHeaders))]
    public async Task A_missing_or_wrong_secret_is_401_before_the_body_is_read(string[] headers)
    {
        using var response = await VerifyAsync("not json at all", headers);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("{\"error\":\"invalid_verifier\"}", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, Lookups.Count);
    }

    [Fact]
    public async Task The_secret_twice_is_401_too()
    {
        using var response = await VerifyAsync(new { key = "x" }, [Factory.VerifierSecret, Factory.VerifierSecret]);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task The_eleventh_wrong_secret_is_429_while_the_right_one_still_works()   // criterion 12
    {
        var key = await CreateKeyAsync(await CreateCompanyAsync());
        for (var i = 0; i < 10; i++)
        {
            using var wrong = await VerifyAsync(new { key = key.Key }, ["wrong"]);
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        }

        using var limited = await VerifyAsync(new { key = key.Key }, ["wrong"]);
        using var missing = await VerifyAsync(new { key = key.Key }, []);
        using var right = await VerifyKeyAsync(key.Key);
        using var otherCaller = await VerifyAsync(new { key = key.Key }, ["wrong"], from: "198.51.100.8");

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.NotNull(limited.Headers.RetryAfter);
        Assert.Equal("too_many_requests", (await JsonAsync(limited))["error"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.TooManyRequests, missing.StatusCode);
        Assert.True((await JsonAsync(right))["active"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.Unauthorized, otherCaller.StatusCode);

        // One row per caller partition per minute.
        var rows = await AuditAsync(AuditKinds.ApiKeyVerificationRefused);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.Equal(RefusalReasons.InvalidVerifier, AuditApi.Text(row, "reason")));
        Assert.Equal([BackendAddress, "198.51.100.8"], rows.Select(r => r.ClientIp).Order(StringComparer.Ordinal));
        Assert.Empty(await AuditAsync(AuditKinds.RateLimitHit));
    }
}

/// <summary>Spec 0020 → verify step 3: the feature on without a usable secret (criterion 2).</summary>
public sealed class ApiKeyUnavailableTests(PostgresFixture postgres, KeyMaterialFixture keys)
    : ApiKeyTestBase(postgres, keys, verifierSecret: "too-short")
{
    [Fact]
    public async Task Without_a_valid_secret_verify_is_503_and_login_works()
    {
        using var response = await VerifyAsync(new { key = "x" }, ["too-short"]);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("{\"error\":\"api_keys_unavailable\"}", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.False(string.IsNullOrEmpty(await LoginApi.LoginToken(Client, Factory)));
    }
}
```

`tests/Auth.IntegrationTests/ApiKeyOpenApiTests.cs`:

```csharp
using System.Text.Json.Nodes;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → OpenAPI, the on case. The off case is <see cref="OpenApiHardeningTests"/>, unchanged.</summary>
public sealed class ApiKeyOpenApiTests(PostgresFixture postgres, KeyMaterialFixture keys) : ApiKeyTestBase(postgres, keys)
{
    [Fact]
    public async Task With_the_feature_on_the_document_describes_verify_and_its_scheme()
    {
        var document = JsonNode.Parse(await Client.GetStringAsync("/auth/openapi/v1.json", TestContext.Current.CancellationToken))!.AsObject();
        var operations = document["paths"]!.AsObject().SelectMany(p => p.Value!.AsObject().Select(o => (Key: o.Key.ToUpperInvariant() + " " + p.Key, Operation: o.Value!.AsObject()))).ToList();
        var verify = Assert.Single(operations, o => o.Key == "POST " + ApiKeyPaths.Verify).Operation;

        Assert.Equal(44, operations.Count);   // 43 of 0.4.0 + POST /auth/keys/verify
        Assert.Equal(31, operations.Count(o => o.Operation["responses"]!["415"] is not null));   // 30 of 0.4.0 + verify
        Assert.NotNull(verify["requestBody"]);
        foreach (var status in new[] { "200", "400", "401", "415", "429", "503" })
        {
            Assert.NotNull(verify["responses"]![status]);
        }

        Assert.Contains("invalid_verifier", verify["responses"]!["401"]!["description"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains("api_keys_unavailable", verify["responses"]!["503"]!["description"]!.GetValue<string>(), StringComparison.Ordinal);
        var scheme = document["components"]!["securitySchemes"]!["AuthCoreVerifier"]!;
        Assert.Equal("apiKey", scheme["type"]!.GetValue<string>());
        Assert.Equal("header", scheme["in"]!.GetValue<string>());
        Assert.Equal(ApiKeyPaths.VerifierHeader, scheme["name"]!.GetValue<string>());
        Assert.Equal("AuthCoreVerifier", verify["security"]![0]!.AsObject().Single().Key);
    }
}
```

New methods in `tests/Auth.IntegrationTests/RatePolicyTests.cs` (add `using Auth.Server.ApiKeys;`):

```csharp
    [Theory]
    [InlineData("POST")]
    [InlineData("GET")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public void With_the_feature_on_the_verify_path_has_no_policy(string method)   // spec 0020 → Limits; criterion 14
    {
        Assert.Null(RatePolicies.Classify(method, new PathString(ApiKeyPaths.Verify), apiKeysOn: true));
        Assert.Null(RatePolicies.Classify(method, new PathString("/AUTH/KEYS/VERIFY/"), apiKeysOn: true));
        Assert.Equal(RatePolicy.General, RatePolicies.Classify(method, new PathString(ApiKeyPaths.Verify)));   // off: as any unmapped path
        Assert.Equal(RatePolicy.Login, RatePolicies.Classify("POST", new PathString("/auth/login"), apiKeysOn: true));
        Assert.Equal(RatePolicy.General, RatePolicies.Classify(method, new PathString("/auth/keys/verify/x"), apiKeysOn: true));
    }
```

Teeth: compare the hash with `SequenceEqual` only when the row exists (no dummy) and
`Every_reason_gets_the_same_bytes_and_a_row_with_its_reason` still passes but `ApiKeyTimingTests` (Task 7) turns red;
return before the lookup for a malformed key and the `Lookups.Count` assertion of the refusal test turns red; read
the body before the verifier check and `A_missing_or_wrong_secret_is_401_before_the_body_is_read` turns red (it sends
a body that is not JSON).

- [ ] **Step 2: Watch them fail** (they do not compile).

- [ ] **Step 3: Implement**

`src/Auth.Server/ApiKeys/ApiKeyPaths.cs`:

```csharp
namespace Auth.Server.ApiKeys;

public static class ApiKeyPaths
{
    public const string Verify = "/auth/keys/verify";

    /// <summary>The header that carries the verifier secret (spec 0020 → verify step 4).</summary>
    public const string VerifierHeader = "Auth-Core-Verifier";

    /// <summary>The verification path, without regard to case or one trailing slash, as the routing matches it.</summary>
    public static bool IsVerify(PathString path) =>
        path.Equals(Verify, StringComparison.OrdinalIgnoreCase) || path.Equals(Verify + "/", StringComparison.OrdinalIgnoreCase);
}
```

`src/Auth.Server/ApiKeys/ApiKeyStore.cs`:

```csharp
using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Auth.Server.ApiKeys;

/// <summary>What a verification reads of a key: never the label, never anything to write back.</summary>
public sealed record StoredKey(string Id, Guid CompanyId, string[] Permissions, byte[] SecretHash, DateTimeOffset ExpiresAt, DateTimeOffset? RevokedAt);

/// <summary>The one read of a verification: a key by its id. An interface so that the tests can count the reads (criteria 13 and 17).</summary>
public interface IApiKeyStore
{
    Task<StoredKey?> FindAsync(string id, CancellationToken cancellationToken);
}

public sealed class ApiKeyStore(AuthDbContext db) : IApiKeyStore
{
    public Task<StoredKey?> FindAsync(string id, CancellationToken cancellationToken) =>
        db.ApiKeys.AsNoTracking()
            .Where(k => k.Id == id)
            .Select(k => new StoredKey(k.Id, k.CompanyId, k.Permissions, k.SecretHash, k.ExpiresAt, k.RevokedAt))
            .SingleOrDefaultAsync(cancellationToken);
}
```

`src/Auth.Server/ApiKeys/ApiKeyVerifier.cs`:

```csharp
using System.Security.Cryptography;

namespace Auth.Server.ApiKeys;

/// <summary>The values of <c>details.reason</c> of <c>api_key.verification_refused</c>. The caller never sees them.</summary>
public static class RefusalReasons
{
    public const string Malformed = "malformed";
    public const string Unknown = "unknown";
    public const string WrongSecret = "wrong_secret";
    public const string Revoked = "revoked";
    public const string Expired = "expired";
    public const string InvalidVerifier = "invalid_verifier";
}

/// <summary>A verification's result: the key when its id matched a row, and the reason of a refusal (none: active).</summary>
public sealed record KeyVerdict(StoredKey? Key, string? Reason)
{
    public bool Active => Reason is null;
}

/// <summary>
/// Spec 0020 → verify step 7. Every key, a malformed one included, costs one lookup by id and one fixed-time comparison of SHA-256 hashes:
/// against the row's hash, or against <see cref="ApiKeyFormat.DummyHash"/> when there is no row, so that the reasons take about the same time.
/// </summary>
public sealed class ApiKeyVerifier(IApiKeyStore store, TimeProvider clock)
{
    /// <summary>A key whose expiry is this close or past is expired: an answer can never be reused past the expiry.</summary>
    public static readonly TimeSpan ExpiryMargin = TimeSpan.FromSeconds(1);

    public async Task<KeyVerdict> VerifyAsync(string key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);

        var wellFormed = ApiKeyFormat.TryParse(key, out var id);
        var stored = await store.FindAsync(wellFormed ? id! : ApiKeyFormat.ImpossibleId, cancellationToken);
        var presented = ApiKeyFormat.Hash(key);
        bool matches;
        if (stored is null)
        {
            // The same work as a real comparison; the result does not matter.
            _ = CryptographicOperations.FixedTimeEquals(presented, ApiKeyFormat.DummyHash);
            matches = false;
        }
        else
        {
            matches = CryptographicOperations.FixedTimeEquals(presented, stored.SecretHash);
        }

        if (!wellFormed)
        {
            return new KeyVerdict(null, RefusalReasons.Malformed);
        }

        if (stored is null)
        {
            return new KeyVerdict(null, RefusalReasons.Unknown);
        }

        if (!matches)
        {
            return new KeyVerdict(stored, RefusalReasons.WrongSecret);
        }

        if (stored.RevokedAt is not null)
        {
            return new KeyVerdict(stored, RefusalReasons.Revoked);
        }

        return stored.ExpiresAt - clock.GetUtcNow() <= ExpiryMargin
            ? new KeyVerdict(stored, RefusalReasons.Expired)
            : new KeyVerdict(stored, null);
    }
}
```

`src/Auth.Server/ApiKeys/ApiKeyEndpoints.cs`:

```csharp
using System.Net;
using System.Text.Json.Serialization;
using Auth.Server.Account;
using Auth.Server.Api;
using Auth.Server.Audit;
using Auth.Server.Network;
using Auth.Server.RateLimiting;
using Auth.Server.Requests;
using Auth.Server.Tenancy;

namespace Auth.Server.ApiKeys;

/// <summary>The request of <c>POST /auth/keys/verify</c>, for the description: the handler reads the members itself.</summary>
public sealed record KeyVerificationRequest(string Key, [property: JsonPropertyName("client_ip")] string? ClientIp);

/// <summary>
/// The answer of a verification: every member when <see cref="Active"/>, only <c>{"active":false}</c> otherwise (spec 0020 → step 7).
/// </summary>
public sealed record KeyVerificationResponse(
    bool Active,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? KeyId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? OrgId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Permissions = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ExpiresAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? CacheFor = null);

/// <summary>Marks an operation that takes the verifier header, for the OpenAPI description.</summary>
public sealed class VerifierHeaderMetadata;

/// <summary>
/// <c>POST /auth/keys/verify</c> (spec 0020). Mapped only while the feature is on; called by a product backend with the verifier secret.
/// Steps 3 to 7 of the spec, in order: the secret is configured, the header matches (or the caller's wrong-secret limit), the body, the
/// end client's refusal slot, the verification. The key is never echoed, logged or written.
/// </summary>
public static class ApiKeyEndpoints
{
    /// <summary>The longest time a backend may reuse an answer (Decision 4 of the spec).</summary>
    public const int MaxCacheSeconds = 30;

    public const string RefusalLimitPolicy = "api_key_refusals";

    private static readonly IResult Inactive = new AccountResults.NoStoreResult(StatusCodes.Status200OK, new KeyVerificationResponse(false));

    public static IEndpointRouteBuilder MapApiKeyApi(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapPost(ApiKeyPaths.Verify, VerifyAsync)
            .WithTags("API keys")
            .WithDescription(
                "Verifies an API key for a product backend (spec 0020). The backend forwards the key it received and the end client's address "
                + "(`client_ip`), and sends the verifier secret in `Auth-Core-Verifier`. An active key is answered with its id, company, "
                + "permissions (those the manifest still declares), expiry and `cache_for`, the seconds the backend may reuse the answer (at most "
                + "30, never past the expiry). Any other key, whatever the reason, is `{\"active\":false}`. Too many refused keys from one end "
                + "client, or wrong secrets from one caller, are `429`.")
            .ReadsJson<KeyVerificationRequest>()
            .Produces<KeyVerificationResponse>()
            .ProducesError(StatusCodes.Status400BadRequest, TenancyErrors.InvalidRequest)
            .ProducesError(StatusCodes.Status401Unauthorized, ApiKeyErrors.InvalidVerifier)
            .ProducesError(StatusCodes.Status503ServiceUnavailable, ApiKeyErrors.ApiKeysUnavailable)
            .WithMetadata(new VerifierHeaderMetadata());
        return app;
    }

    public static async Task<IResult> VerifyAsync(
        HttpContext context,
        ApiKeyFeature feature,
        ApiKeyLimits limits,
        ApiKeySettings settings,
        ApiKeyVerifier verifier,
        ManifestHolder holder,
        AuditLog audit,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        // Step 3.
        if (!feature.Available)
        {
            return Error(StatusCodes.Status503ServiceUnavailable, ApiKeyErrors.ApiKeysUnavailable);
        }

        var caller = ApiKeyAddress.Normalize(ClientAddress.Of(context));
        var callerText = caller?.ToString() ?? ClientAddress.Unknown;

        // Step 4: before the body is read. Only wrong or missing secrets count against the caller.
        if (!feature.VerifierMatches(context.Request.Headers[ApiKeyPaths.VerifierHeader]))
        {
            var callerPartition = ClientAddress.PartitionOf(caller);
            var slot = limits.WrongVerifier.TryReserve(callerPartition, ApiKeySettings.WrongVerifierPerMinute);
            if (!slot.Allowed)
            {
                return new TooManyRequestsResult(slot.RetryAfterSeconds);
            }

            if (limits.VerifierAudit.ShouldRecord(slot.Overflow ? ReservingLimiter.OverflowPartition : callerPartition))
            {
                await audit.WriteAloneAsync(
                    new AuditEntry
                    {
                        Kind = AuditKinds.ApiKeyVerificationRefused,
                        ClientIp = callerText,
                        Details = new Dictionary<string, object?> { ["reason"] = RefusalReasons.InvalidVerifier, ["caller_ip"] = callerText },
                    },
                    cancellationToken: CancellationToken.None);
            }

            return Error(StatusCodes.Status401Unauthorized, ApiKeyErrors.InvalidVerifier);
        }

        // Step 5.
        if (await JsonObjectBody.ReadObjectAsync(context.Request, cancellationToken) is not { } fields
            || !fields.TryAnyString("key", out var key))
        {
            return ApiResults.InvalidRequest();
        }

        IPAddress? endClient = caller;
        if (fields.Has("client_ip"))
        {
            if (!fields.TryAnyString("client_ip", out var clientIp) || !ApiKeyAddress.TryParse(clientIp, out var parsed))
            {
                return ApiResults.InvalidRequest();
            }

            endClient = parsed;
        }

        var endClientText = endClient?.ToString() ?? ClientAddress.Unknown;

        // Step 6: a refusal slot of the end client, before any lookup or hash; given back when the key is active.
        var partition = ClientAddress.PartitionOf(endClient);
        var reservation = limits.Refusals.TryReserve(partition, settings.RefusalsPerMinute);
        if (!reservation.Allowed)
        {
            if (limits.RefusalLimitAudit.ShouldRecord(reservation.Overflow ? ReservingLimiter.OverflowPartition : partition))
            {
                await audit.WriteAloneAsync(
                    new AuditEntry
                    {
                        Kind = AuditKinds.RateLimitHit,
                        ClientIp = endClientText,
                        Details = new Dictionary<string, object?> { ["policy"] = RefusalLimitPolicy, ["limit"] = settings.RefusalsPerMinute },
                    },
                    cancellationToken: CancellationToken.None);
            }

            return new TooManyRequestsResult(reservation.RetryAfterSeconds);
        }

        // Step 7.
        var verdict = await verifier.VerifyAsync(key, cancellationToken);
        if (verdict is { Active: true, Key: { } active })
        {
            limits.Refusals.Refund(reservation);
            var secondsLeft = (long)Math.Floor((active.ExpiresAt - clock.GetUtcNow()).TotalSeconds);
            var catalog = holder.Current.Catalog;
            return new AccountResults.NoStoreResult(
                StatusCodes.Status200OK,
                new KeyVerificationResponse(
                    true,
                    active.Id,
                    active.CompanyId,
                    [.. active.Permissions.Where(catalog.Accepts)],
                    ApiKeyFormat.Timestamp(active.ExpiresAt),
                    (int)Math.Max(1, Math.Min(MaxCacheSeconds, secondsLeft))));
        }

        var details = new Dictionary<string, object?> { ["reason"] = verdict.Reason, ["caller_ip"] = callerText };
        if (verdict.Key is { } matched)
        {
            details["key_id"] = matched.Id;
        }

        await audit.WriteAloneAsync(
            new AuditEntry
            {
                Kind = AuditKinds.ApiKeyVerificationRefused,
                OrgId = verdict.Key?.CompanyId,
                ClientIp = endClientText,
                Details = details,
            },
            cancellationToken: CancellationToken.None);
        return Inactive;
    }

    private static IResult Error(int status, string code) => new AccountResults.NoStoreResult(status, new { error = code });
}
```

The `429` of the operation and its `Retry-After` header come from `OpenApiSetup.DescribeOperationAsync`, which adds
them to every operation (`AddRetryAfter`), so the mapping adds no 429 metadata. `KeyVerificationResponse` serialises
with the host's snake_case policy (`Program.cs` line 63: `key_id`, `org_id`, `expires_at`, `cache_for`);
`{"active":false}` is the whole inactive body. `ApiResults.InvalidRequest()` (`src/Auth.Server/Api/ApiResults.cs`
line 40) is `400 {"error":"invalid_request"}`.

`src/Auth.Server/RateLimiting/RatePolicy.cs`, the signature and the first check:

```csharp
// old
    public static RatePolicy? Classify(string method, PathString path)
    {
        ArgumentNullException.ThrowIfNull(method);

        if (!path.StartsWithSegments("/auth", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
// new
    public static RatePolicy? Classify(string method, PathString path, bool apiKeysOn = false)
    {
        ArgumentNullException.ThrowIfNull(method);

        if (!path.StartsWithSegments("/auth", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        // Spec 0020 → Limits: while the feature is on, the verification path has no per-IP policy, for every method (its caller is the
        // product backend; its own two limits bound its work). While it is off, the path is classified as any unmapped path.
        if (apiKeysOn && ApiKeys.ApiKeyPaths.IsVerify(path))
        {
            return null;
        }
```

Add to the summary of `Classify`: "With <paramref name="apiKeysOn"/>, the verification path of spec 0020 is
<see langword="null"/> too."

`src/Auth.Server/RateLimiting/RateLimitMiddleware.cs`:

```csharp
// old
public sealed class RateLimitMiddleware(RequestDelegate next, SlidingWindowLimiter limiter, RateLimitSettings settings, RateLimitAudit audit)
{
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (settings.Enabled && RatePolicies.Classify(context.Request.Method, context.Request.Path) is { } policy)
// new
public sealed class RateLimitMiddleware(
    RequestDelegate next, SlidingWindowLimiter limiter, RateLimitSettings settings, RateLimitAudit audit, ApiKeys.ApiKeyFeature apiKeys)
{
    // Spec 0020 → Limits: the switch is read once. The pipeline builds the middleware after the manifest is activated.
    private readonly bool _apiKeysOn = apiKeys.Enabled;

    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (settings.Enabled && RatePolicies.Classify(context.Request.Method, context.Request.Path, _apiKeysOn) is { } policy)
```

`src/Auth.Server/Api/JsonCharsetGuard.cs`, in `UseJsonCharsetGuard`:

```csharp
// old
            if (Applies(context.Request) && IsRefused(context.Request.ContentType))
            {
// new
            if (Applies(context.Request) && IsRefused(context.Request.ContentType) && !IsOtherMethodOnVerify(context))
            {
```

and the helper after `IsRefused`:

```csharp
    /// <summary>
    /// Spec 0020 → verify step 1: while the feature is on, a method other than <c>POST</c> on the verification path is the routing's <c>405</c>,
    /// whatever its body declares.
    /// </summary>
    private static bool IsOtherMethodOnVerify(HttpContext context) =>
        !HttpMethods.IsPost(context.Request.Method)
        && ApiKeys.ApiKeyPaths.IsVerify(context.Request.Path)
        && context.RequestServices.GetRequiredService<ApiKeys.ApiKeyFeature>().Enabled;
```

`src/Auth.Server/Api/OpenApiSetup.cs`, three edits. The constant, after `BearerScheme`:

```csharp
// old
    public const string BearerScheme = "Bearer";
// new
    public const string BearerScheme = "Bearer";

    /// <summary>Spec 0020: the verifier secret of <c>POST /auth/keys/verify</c>, described only while the feature is on.</summary>
    public const string VerifierScheme = "AuthCoreVerifier";
```

In `DescribeDocumentAsync`, after the bearer scheme's assignment (the statement that ends with the scheme's
`Description = ...` and `};`), before the comment "Two endpoints that are not routes of ours":

```csharp
        if (context.ApplicationServices.GetRequiredService<ApiKeys.ApiKeyFeature>().Enabled)
        {
            document.Components.SecuritySchemes[VerifierScheme] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.ApiKey,
                In = ParameterLocation.Header,
                Name = ApiKeys.ApiKeyPaths.VerifierHeader,
                Description = "The verifier secret of the product backend (`Auth:ApiKeys:VerifierSecret`). Only `POST /auth/keys/verify` takes it.",
            };
        }
```

At the end of `DescribeOperationAsync`, after the `IAuthorizeData` block:

```csharp
        if (metadata.OfType<ApiKeys.VerifierHeaderMetadata>().Any())
        {
            operation.Security =
            [
                new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(VerifierScheme, null)] = [] },
            ];
        }
```

The 429 and 415 of the verify operation come from the existing code (every operation says 429; `JsonCharsetGuard.Applies`
covers `POST /auth/keys/verify`).

`src/Auth.Server/Program.cs`, three edits. The services, after `ApiKeyLimits` (Task 4):

```csharp
// old
builder.Services.AddSingleton<ApiKeyLimits>();
// new
builder.Services.AddSingleton<ApiKeyLimits>();
builder.Services.AddScoped<IApiKeyStore, ApiKeyStore>();
builder.Services.AddScoped<ApiKeyVerifier>();
```

The route, after `app.MapSettingsApi();`:

```csharp
// old
app.MapSettingsApi();
// new
app.MapSettingsApi();
// Spec 0020: mapped only while the feature is on, so that off it is an unmapped path in every respect (the manifest is read once, above).
if (app.Services.GetRequiredService<ApiKeyFeature>().Enabled)
{
    app.MapApiKeyApi();
}
```

- [ ] **Step 4: Run**

```
dotnet build Auth-Core.slnx -warnaserror -v q -nologo -maxcpucount:2
dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*ApiKeyVerifyTests" --filter-class "*ApiKeyVerifyRefusalTests" --filter-class "*ApiKeyVerifierHeaderTests" --filter-class "*ApiKeyUnavailableTests" --filter-class "*ApiKeyOpenApiTests" -maxThreads 2
dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*RatePolicy*" --filter-class "*RateLimit*" --filter-class "*OpenApi*" --filter-class "*JsonCharset*" -maxThreads 2
```

- [ ] **Step 5: Hand back** uncommitted, with the unicode scan. Proposed subject:
  `feat(api-keys): POST /auth/keys/verify`

### Task 6: Expiry recorder

**Files**
- Create: `src/Auth.Server/ApiKeys/ApiKeyExpiryRecorder.cs` (the recorder and its hosted service)
- Modify: `src/Auth.Server/Program.cs`, `tests/Auth.IntegrationTests/Infrastructure/ApiKeyTestBase.cs`
- Test: `tests/Auth.IntegrationTests/ApiKeyExpiryTests.cs`

**Interfaces this task fixes for later tasks**
- `ApiKeyExpiryRecorder.RecordOnceAsync(ct)` returning the number of keys recorded; `ApiKeyExpiryService.Interval`.

**Flow.** One pass: in a transaction, lock the due rows (`ExpiresAt` at or before now, `RevokedAt` null,
`ExpiryRecordedAt` null) with `FOR UPDATE SKIP LOCKED`, set `ExpiryRecordedAt`, stage one `api_key.expired` row per
key through `AuditLog.Stage` (same context, same transaction), save, commit. `revoke-key` locks its row with
`FOR UPDATE` too (Task 3), so a key revoked while a pass runs is either skipped by the pass (locked) and found revoked
at the next one, or recorded before the revocation commits; never both a revocation after the recorder's row and a
second row. The service runs a pass at start and then once a minute on the host's clock; a failed pass logs one
`Warning` and the next tick tries again. The recorder runs whatever the switch says (D23): keys exist and can be
listed and revoked while the feature is off, and the operator's trail of expiries stays complete. The CLI never
registers the service (it does not use `Program.cs`).

- [ ] **Step 1: Write the failing tests**

In `tests/Auth.IntegrationTests/Infrastructure/ApiKeyTestBase.cs`, the constructor leaves the service out, so a test
that moves the clock does not get rows it did not ask for (the base of `AuditTestBase` does the same for pruning):

```csharp
// old
        Factory.WithApiKeys(maxLifetimeDays).WithServices(services => services.AddScoped<IApiKeyStore>(
            provider => new CountingApiKeyStore(new ApiKeyStore(provider.GetRequiredService<AuthDbContext>()), Lookups)));
// new
        Factory.WithApiKeys(maxLifetimeDays).WithoutHostedService<ApiKeyExpiryService>().WithServices(services => services.AddScoped<IApiKeyStore>(
            provider => new CountingApiKeyStore(new ApiKeyStore(provider.GetRequiredService<AuthDbContext>()), Lookups)));
```

`tests/Auth.IntegrationTests/ApiKeyExpiryTests.cs`:

```csharp
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Admin;
using Auth.Server.ApiKeys;
using Auth.Server.Audit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → Expiry recorder (criteria 8 and 16).</summary>
public sealed class ApiKeyExpiryTests(PostgresFixture postgres, KeyMaterialFixture keys) : ApiKeyTestBase(postgres, keys)
{
    private ApiKeyExpiryRecorder Recorder => Factory.Services.GetRequiredService<ApiKeyExpiryRecorder>();

    [Fact]
    public async Task An_expired_unrevoked_key_gets_one_row_once()
    {
        var org = await CreateCompanyAsync();
        var expiresAt = Clock.GetUtcNow().AddMinutes(-2);
        var expired = await InsertKeyAsync(org, expiresAt);
        var revokedFirst = await InsertKeyAsync(org, Clock.GetUtcNow().AddMinutes(-3), revokedAt: Clock.GetUtcNow().AddMinutes(-4));
        var revokedAfter = await InsertKeyAsync(org, Clock.GetUtcNow().AddMinutes(-3), revokedAt: Clock.GetUtcNow().AddMinutes(-1));
        var live = await InsertKeyAsync(org, Clock.GetUtcNow().AddMinutes(5));

        Assert.Equal(1, await Recorder.RecordOnceAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, await Recorder.RecordOnceAsync(TestContext.Current.CancellationToken));

        var row = await SingleAsync(AuditKinds.ApiKeyExpired);
        Assert.Equal(org, row.OrgId);
        Assert.Null(row.OrgName);
        Assert.Null(row.ActorUserId);
        Assert.Null(row.ClientIp);
        Assert.Null(row.TargetId);
        Assert.Equal(["expires_at", "key_id"], AuditApi.DetailNames(row));
        Assert.Equal(expired.Id, AuditApi.Text(row, "key_id"));
        Assert.Equal(ApiKeyFormat.Timestamp(expiresAt), AuditApi.Text(row, "expires_at"));
        var recorded = await InDbAsync(db => db.ApiKeys.AsNoTracking()
            .Where(k => k.ExpiryRecordedAt != null).Select(k => k.Id).ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal([expired.Id], recorded);
        Assert.DoesNotContain(revokedFirst.Id, recorded);
        Assert.DoesNotContain(revokedAfter.Id, recorded);
        Assert.DoesNotContain(live.Id, recorded);
    }

    [Fact]
    public async Task A_key_expires_when_the_clock_reaches_it_and_is_recorded_by_the_next_pass()
    {
        var org = await CreateCompanyAsync();
        var key = await InsertKeyAsync(org, Clock.GetUtcNow().AddSeconds(30));

        Assert.Equal(0, await Recorder.RecordOnceAsync(TestContext.Current.CancellationToken));
        Clock.Advance(TimeSpan.FromSeconds(30));
        using var refused = await VerifyKeyAsync(key.Key);   // refused at once, before the recorder ran (criterion 16)
        Assert.Equal("{\"active\":false}", await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Empty(await AuditAsync(AuditKinds.ApiKeyExpired));

        Assert.Equal(1, await Recorder.RecordOnceAsync(TestContext.Current.CancellationToken));
        Assert.Equal(key.Id, AuditApi.Text(await SingleAsync(AuditKinds.ApiKeyExpired), "key_id"));
    }

    [Fact]
    public async Task A_key_revoked_by_the_command_after_it_expired_but_before_a_pass_gets_no_row()
    {
        var org = await CreateCompanyAsync();
        var key = await InsertKeyAsync(org, Clock.GetUtcNow().AddMinutes(-1));

        Assert.Equal(AdminCli.Done, (await OperatorCli.RunAsync(Factory, "revoke-key", "--key", key.Id)).Exit);
        Assert.Equal(0, await Recorder.RecordOnceAsync(TestContext.Current.CancellationToken));

        Assert.Empty(await AuditAsync(AuditKinds.ApiKeyExpired));
    }

    [Fact]
    public async Task The_service_runs_a_pass_each_minute_and_a_failed_pass_logs_one_warning_and_retries()
    {
        var org = await CreateCompanyAsync();
        var logs = new CapturingLoggerProvider();
        using var loggers = new LoggerFactory([logs]);
        var failing = new FailingScopes(Factory.Services.GetRequiredService<IServiceScopeFactory>());
        var recorder = new ApiKeyExpiryRecorder(failing, Clock, loggers.CreateLogger<ApiKeyExpiryRecorder>());
        using var service = new ApiKeyExpiryService(recorder, Clock, loggers.CreateLogger<ApiKeyExpiryService>());
        await InsertKeyAsync(org, Clock.GetUtcNow().AddMinutes(-1));

        failing.Fail = true;
        await service.StartAsync(TestContext.Current.CancellationToken);   // the pass at start fails
        await WaitForAsync(() => logs.Entries.Count(e => e.Level == LogLevel.Warning) == 1);
        Assert.Empty(await AuditAsync(AuditKinds.ApiKeyExpired));

        failing.Fail = false;
        Clock.Advance(ApiKeyExpiryService.Interval);   // the next tick succeeds
        await WaitForAsync(async () => (await AuditAsync(AuditKinds.ApiKeyExpired)).Count == 1);
        await service.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, logs.Entries.Count(e => e.Level == LogLevel.Warning));
        Assert.Equal(TimeSpan.FromMinutes(1), ApiKeyExpiryService.Interval);
    }

    private static Task WaitForAsync(Func<bool> condition) => WaitForAsync(() => Task.FromResult(condition()));

    private static async Task WaitForAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition was not met within 10 seconds.");
            await Task.Delay(25, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>Scopes of the host, or a failure when <see cref="Fail"/> is set: a pass that cannot reach the database.</summary>
    private sealed class FailingScopes(IServiceScopeFactory inner) : IServiceScopeFactory
    {
        private int _fail;

        public bool Fail
        {
            get => Volatile.Read(ref _fail) == 1;
            set => Volatile.Write(ref _fail, value ? 1 : 0);
        }

        public IServiceScope CreateScope() => Fail ? throw new InvalidOperationException("no database") : inner.CreateScope();
    }
}
```

Teeth: drop `"RevokedAt" IS NULL` from the query and `An_expired_unrevoked_key_gets_one_row_once` counts 3; drop
`"ExpiryRecordedAt" IS NULL` and the second pass returns 1; let the service's catch rethrow and the warning test ends
the host's loop (no second pass, red).

- [ ] **Step 2: Watch them fail** (they do not compile).

- [ ] **Step 3: Implement**

`src/Auth.Server/ApiKeys/ApiKeyExpiryRecorder.cs`:

```csharp
using Auth.Infrastructure.Persistence;
using Auth.Server.Audit;
using Auth.Server.Email;
using Microsoft.EntityFrameworkCore;

namespace Auth.Server.ApiKeys;

/// <summary>
/// One pass of the expiry recorder (spec 0020 → Expiry recorder): every key whose expiry has passed, that is not revoked and not yet
/// recorded, gets <c>ExpiryRecordedAt</c> and one <c>api_key.expired</c> row, all in one transaction. Refusal never waits for it: the
/// verification compares <c>ExpiresAt</c> itself.
/// </summary>
public sealed partial class ApiKeyExpiryRecorder(IServiceScopeFactory scopes, TimeProvider clock, ILogger<ApiKeyExpiryRecorder> logger)
{
    public async Task<int> RecordOnceAsync(CancellationToken cancellationToken)
    {
        var now = StorableTime.Now(clock);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        var audit = scope.ServiceProvider.GetRequiredService<AuditLog>();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // SKIP LOCKED: a key that `revoke-key` holds is left for the next pass, which finds it revoked.
        var due = await db.ApiKeys
            .FromSql($"""
                SELECT * FROM "ApiKeys"
                WHERE "ExpiresAt" <= {now} AND "RevokedAt" IS NULL AND "ExpiryRecordedAt" IS NULL
                ORDER BY "ExpiresAt", "Id"
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);
        foreach (var key in due)
        {
            key.ExpiryRecordedAt = now;
            audit.Stage(new AuditEntry
            {
                Kind = AuditKinds.ApiKeyExpired,
                OrgId = key.CompanyId,
                Details = new Dictionary<string, object?>
                {
                    ["key_id"] = key.Id,
                    ["expires_at"] = ApiKeyFormat.Timestamp(key.ExpiresAt),
                },
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (due.Count > 0)
        {
            LogRecorded(logger, due.Count);
        }

        return due.Count;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Recorded the expiry of {Keys} API keys.")]
    private static partial void LogRecorded(ILogger logger, int keys);
}

/// <summary>Runs <see cref="ApiKeyExpiryRecorder"/> at host start and then every <see cref="Interval"/>. The server's only; the CLI has none.</summary>
public sealed partial class ApiKeyExpiryService(ApiKeyExpiryRecorder recorder, TimeProvider clock, ILogger<ApiKeyExpiryService> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, clock);
        try
        {
            do
            {
                await RecordAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping: end the loop normally rather than as a cancelled task, which the host would count as a failure.
        }
    }

    private async Task RecordAsync(CancellationToken stoppingToken)
    {
        try
        {
            await recorder.RecordOnceAsync(stoppingToken);
        }
        catch (Exception) when (stoppingToken.IsCancellationRequested)
        {
            // The host stopped in the middle of a pass: not a failure.
        }
        catch (Exception exception)
        {
            // A failed pass must not take the service down; the next tick tries again, and refusal never depended on it.
            LogFailed(logger, exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Recording API key expiries failed; it will run again at the next minute.")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
```

`ApiKey.ExpiresAt` comes back from PostgreSQL at microsecond precision; `{now}` is `StorableTime.Now`, so the two
compare exactly. `AuditLog` resolved from the same scope uses the same `AuthDbContext`, so the staged rows are saved
by the `SaveChangesAsync` above, inside the transaction.

`src/Auth.Server/Program.cs`, two edits. The recorder, after `AddSingleton<AuditPruner>()` (line 78):

```csharp
// old
builder.Services.AddSingleton<AuditPruner>();
// new
builder.Services.AddSingleton<AuditPruner>();
builder.Services.AddSingleton<ApiKeyExpiryRecorder>();
```

The service, after the last hosted service:

```csharp
// old
builder.Services.AddHostedService<EmailPruningService>();
// new
builder.Services.AddHostedService<EmailPruningService>();
builder.Services.AddHostedService<ApiKeyExpiryService>();
```

- [ ] **Step 4: Run**

```
dotnet build Auth-Core.slnx -warnaserror -v q -nologo -maxcpucount:2
dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*ApiKeyExpiryTests" --filter-class "*ApiKeyVerifyTests" --filter-class "*ApiKeyCliTests" --filter-class "*AuditPruningTests" -maxThreads 2
```

- [ ] **Step 5: Hand back** uncommitted, with the unicode scan. Proposed subject:
  `feat(api-keys): expiry recorder`

### Task 7: Security tests: refusal limit, per-IP exemption, timing

**Files**
- Test: `tests/Auth.IntegrationTests/ApiKeyRefusalLimitTests.cs`, `ApiKeyRateLimitTests.cs`, `ApiKeyTimingTests.cs`
- Modify: none in `src/` unless a test finds a defect; a defect is a stop condition (report it with the red test).

**Flow.** These tests prove criteria 11, 13 and 14 through HTTP against PostgreSQL. Lookups are counted by the probe
of `ApiKeyTestBase` (`Lookups`), which wraps the real store. The host's clock stands still, so a minute's window
never slides by itself; the tests that need a fresh window move `Clock`. Timing runs many refusals, so each request
names its own end client (the refusal limit would otherwise answer `429` after ten).

- [ ] **Step 1: Write the tests**

`tests/Auth.IntegrationTests/ApiKeyRefusalLimitTests.cs`:

```csharp
using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Auth.Server.Audit;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → verify step 6 and Limits: the refusal limit per end-client partition (criterion 13).</summary>
public sealed class ApiKeyRefusalLimitTests(PostgresFixture postgres, KeyMaterialFixture keys) : ApiKeyTestBase(postgres, keys)
{
    private static string WrongKey() => ApiKeyFormat.NewKey().Key;

    private async Task<HttpStatusCode> StatusAsync(string key, string? clientIp = EndClient)
    {
        using var response = await VerifyKeyAsync(key, clientIp);
        return response.StatusCode;
    }

    [Fact]
    public async Task The_eleventh_refusal_and_everything_after_it_is_429_without_a_lookup()
    {
        var valid = await CreateKeyAsync(await CreateCompanyAsync());
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(WrongKey()));
        }

        using var limited = await VerifyKeyAsync(WrongKey());
        using var validLimited = await VerifyKeyAsync(valid.Key);
        using var otherClient = await VerifyKeyAsync(valid.Key, "203.0.113.21");

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal(60, (int)limited.Headers.RetryAfter!.Delta!.Value.TotalSeconds);
        Assert.Equal("too_many_requests", (await JsonAsync(limited))["error"]!.GetValue<string>());
        Assert.Equal(60, (await JsonAsync(limited))["retry_after_seconds"]!.GetValue<int>());
        Assert.Equal(HttpStatusCode.TooManyRequests, validLimited.StatusCode);
        Assert.True((await JsonAsync(otherClient))["active"]!.GetValue<bool>());
        Assert.Equal(11, Lookups.Count);   // ten refusals and the other client's success

        var hit = await SingleAsync(AuditKinds.RateLimitHit);
        Assert.Equal(ApiKeyEndpoints.RefusalLimitPolicy, AuditApi.Text(hit, "policy"));
        Assert.Equal("10", AuditApi.Text(hit, "limit"));
        Assert.Equal(EndClient, hit.ClientIp);
        Assert.Equal(10, (await AuditAsync(AuditKinds.ApiKeyVerificationRefused)).Count);
    }

    [Fact]
    public async Task The_window_frees_the_end_client_after_a_minute()
    {
        for (var i = 0; i < 10; i++)
        {
            await StatusAsync(WrongKey());
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await StatusAsync(WrongKey()));
        Clock.Advance(TimeSpan.FromSeconds(60));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(WrongKey()));
    }

    [Fact]
    public async Task Successes_do_not_count()
    {
        var valid = await CreateKeyAsync(await CreateCompanyAsync());
        for (var i = 0; i < 50; i++)
        {
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(valid.Key));
        }

        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(WrongKey()));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await StatusAsync(WrongKey()));
    }

    [Fact]
    public async Task A_thousand_wrong_keys_from_one_address_give_ten_lookups()
    {
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 1000; i++)
        {
            statuses.Add(await StatusAsync(WrongKey()));
        }

        Assert.Equal(10, statuses.Count(s => s == HttpStatusCode.OK));
        Assert.Equal(990, statuses.Count(s => s == HttpStatusCode.TooManyRequests));
        Assert.Equal(10, Lookups.Count);
        Assert.Single(await AuditAsync(AuditKinds.RateLimitHit));   // deduped: one a minute
    }

    [Fact]
    public async Task Two_hundred_concurrent_wrong_keys_from_one_address_give_at_most_ten_lookups()
    {
        var statuses = await Task.WhenAll(Enumerable.Range(0, 200).Select(_ => StatusAsync(WrongKey())));

        Assert.Equal(10, statuses.Count(s => s == HttpStatusCode.OK));
        Assert.Equal(190, statuses.Count(s => s == HttpStatusCode.TooManyRequests));
        Assert.InRange(Lookups.Count, 0, 10);
    }

    [Fact]
    public async Task A_mapped_address_counts_as_its_IPv4_address()
    {
        for (var i = 0; i < 5; i++)
        {
            await StatusAsync(WrongKey(), "::ffff:203.0.113.30");
            await StatusAsync(WrongKey(), "203.0.113.30");
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await StatusAsync(WrongKey(), "203.0.113.30"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await StatusAsync(WrongKey(), "::ffff:203.0.113.30"));
        Assert.All(await AuditAsync(AuditKinds.ApiKeyVerificationRefused), row => Assert.Equal("203.0.113.30", row.ClientIp));
    }

    [Fact]
    public async Task A_zone_is_dropped_and_an_IPv6_address_counts_as_its_64()
    {
        for (var i = 0; i < 5; i++)
        {
            await StatusAsync(WrongKey(), "2001:db8:0:1::1%eth0");
            await StatusAsync(WrongKey(), "2001:db8:0:1::2");
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await StatusAsync(WrongKey(), "2001:db8:0:1:ffff::3"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(WrongKey(), "2001:db8:0:2::1"));
        Assert.Contains(await AuditAsync(AuditKinds.ApiKeyVerificationRefused), row => row.ClientIp == "2001:db8:0:1::1");
    }

    [Fact]
    public async Task Without_client_ip_the_caller_is_the_end_client()
    {
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(WrongKey(), clientIp: null));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await StatusAsync(WrongKey(), clientIp: null));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(WrongKey(), EndClient));
    }
}
```

`tests/Auth.IntegrationTests/ApiKeyRateLimitTests.cs`:

```csharp
using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Auth.Server.Audit;
using Auth.Server.RateLimiting;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → Limits: while the feature is on, no per-IP policy of spec 0008 counts the verify path (criterion 14).</summary>
public sealed class ApiKeyRateLimitTests : ApiKeyTestBase
{
    private const int GeneralLimit = 20;

    public ApiKeyRateLimitTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        Factory.WithSetting(RateLimitSettings.EnabledKey, "true")
            .WithSetting(RateLimitSettings.PermitKey(RatePolicy.General), GeneralLimit.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task A_thousand_wrong_keys_from_one_end_client_leave_another_end_client_at_200()
    {
        var valid = await CreateKeyAsync(await CreateCompanyAsync());
        for (var i = 0; i < 1000; i++)
        {
            using var wrong = await VerifyKeyAsync(ApiKeyFormat.NewKey().Key);
        }

        using var other = await VerifyKeyAsync(valid.Key, "203.0.113.21");

        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        Assert.True((await JsonAsync(other))["active"]!.GetValue<bool>());
        Assert.DoesNotContain(await AuditAsync(AuditKinds.RateLimitHit), row => AuditApi.Text(row, "policy") == RatePolicies.NameOf(RatePolicy.General));
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task Other_methods_on_the_verify_path_are_not_counted_either(string method)
    {
        for (var i = 0; i < GeneralLimit + 5; i++)
        {
            using var response = await VerifyAsync(null, method: new HttpMethod(method));
            Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        }
    }

    [Fact]
    public async Task The_other_paths_keep_their_policy()
    {
        for (var i = 0; i < GeneralLimit; i++)
        {
            using var counted = await VerifyAsync(null, method: HttpMethod.Get, path: "/auth/no-such-path");
            Assert.Equal(HttpStatusCode.NotFound, counted.StatusCode);
        }

        using var limited = await VerifyAsync(null, method: HttpMethod.Get, path: "/auth/no-such-path");

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }
}
```

`tests/Auth.IntegrationTests/ApiKeyTimingTests.cs`:

```csharp
using System.Diagnostics;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020 → verify step 7 and Decision 5: the refusal reasons take about the same time (criterion 11).</summary>
public sealed class ApiKeyTimingTests(PostgresFixture postgres, KeyMaterialFixture keys) : ApiKeyTestBase(postgres, keys)
{
    private const int Rounds = 60;
    private const int Warmup = 10;

    private int _client;

    /// <summary>A fresh end client for every request (an IPv6 /64 of its own), so the refusal limit never answers.</summary>
    private string NextClient() => $"2001:db8:{Interlocked.Increment(ref _client):x}::1";

    private async Task<double> TimeAsync(string key)
    {
        var started = Stopwatch.GetTimestamp();
        using var response = await VerifyKeyAsync(key, NextClient());
        var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        Assert.Equal("{\"active\":false}", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return elapsed;
    }

    [Fact]
    public async Task Unknown_wrong_secret_and_revoked_take_about_the_same_time()
    {
        var org = await CreateCompanyAsync();
        var good = await CreateKeyAsync(org);
        var revoked = await CreateKeyAsync(org);
        await OperatorCli.RunAsync(Factory, "revoke-key", "--key", revoked.Id);
        var wrongSecret = good.Key[..26] + ApiKeyFormat.NewKey().Key[26..];

        var times = new Dictionary<string, List<double>> { ["unknown"] = [], ["wrong_secret"] = [], ["revoked"] = [] };
        for (var round = 0; round < Warmup + Rounds; round++)
        {
            // Interleaved, so that a slow moment of the machine falls on every reason alike.
            var unknown = await TimeAsync(ApiKeyFormat.NewKey().Key);
            var wrong = await TimeAsync(wrongSecret);
            var gone = await TimeAsync(revoked.Key);
            if (round >= Warmup)
            {
                times["unknown"].Add(unknown);
                times["wrong_secret"].Add(wrong);
                times["revoked"].Add(gone);
            }
        }

        var medians = times.ToDictionary(t => t.Key, t => Median(t.Value));
        var ratio = medians.Values.Max() / medians.Values.Min();
        Assert.True(ratio <= 2.0, $"Medians differ by {ratio:F2}x: {string.Join(", ", medians.Select(m => $"{m.Key} {m.Value:F2} ms"))}");
    }

    [Fact]
    public void The_key_hash_and_the_verifier_secret_are_compared_in_fixed_time()
    {
        var verifier = File.ReadAllText(SourceFile("src/Auth.Server/ApiKeys/ApiKeyVerifier.cs"));
        var feature = File.ReadAllText(SourceFile("src/Auth.Server/ApiKeys/ApiKeyFeature.cs"));

        Assert.Equal(2, CountOf(verifier, "CryptographicOperations.FixedTimeEquals("));   // the row's hash, and the dummy hash
        Assert.Equal(1, CountOf(feature, "CryptographicOperations.FixedTimeEquals("));
        foreach (var source in new[] { verifier, feature })
        {
            Assert.DoesNotContain("SequenceEqual", source, StringComparison.Ordinal);
            Assert.DoesNotContain("SecretHash ==", source, StringComparison.Ordinal);
        }
    }

    private static double Median(List<double> values)
    {
        var sorted = values.Order().ToList();
        return sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[(sorted.Count / 2) - 1] + sorted[sorted.Count / 2]) / 2;
    }

    private static int CountOf(string text, string part)
    {
        var count = 0;
        for (var at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private static string SourceFile(string relative)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Auth-Core.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, relative);
    }
}
```

Teeth (make each change once, see red, undo):
- Reserve the refusal slot after the lookup instead of before it: `A_thousand_wrong_keys_from_one_address_give_ten_lookups`
  sees 1000 lookups.
- Refund on every answer: `Successes_do_not_count` passes but `The_eleventh_refusal...` gets `200` at the 11th.
- Leave `ApiKeyAddress.Normalize` out of the mapped path: `A_mapped_address_counts_as_its_IPv4_address` gets `200`.
- Take the `apiKeysOn` check out of `RatePolicies.Classify`: `A_thousand_wrong_keys_from_one_end_client_leave_another_end_client_at_200`
  gets `429` (the General policy of the backend's address).
- In `ApiKeyVerifier`, return before hashing when there is no row: the medians of `unknown` drop; the timing test is
  red on most machines (and the source test is red on every machine).

- [ ] **Step 2: Run them**

```
dotnet build Auth-Core.slnx -warnaserror -v q -nologo -maxcpucount:2
dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*ApiKeyRefusalLimitTests" --filter-class "*ApiKeyRateLimitTests" --filter-class "*ApiKeyTimingTests" -maxThreads 2
```

All green against the code of Tasks 4 and 5. A red one is a defect in that code: stop and report it with the test's
output; do not loosen the test.

- [ ] **Step 3: Hand back** uncommitted, with the unicode scan. Proposed subject:
  `test(api-keys): refusal limit, per-IP exemption and timing`

### Task 8: Security tests: reach, feature off, audit columns, logs

**Files**
- Modify: `tests/Auth.IntegrationTests/Infrastructure/AuditTestBase.cs` (`AssertNoSecretsAsync`),
  `tests/Auth.IntegrationTests/Infrastructure/OperatorCli.cs` (an overload), and, only if Step 2 shows it is needed,
  `src/Auth.Server/Program.cs` (one logging rule)
- Test: `tests/Auth.IntegrationTests/ApiKeyReachTests.cs`, `ApiKeyFeatureOffTests.cs`, `ApiKeyAuditTests.cs`,
  `ApiKeyLogTests.cs`

**Interfaces this task fixes for later tasks**
- `OperatorCli.RunWithAsync(factory, extra, args)`: the command with one more step on its builder (a log provider).
- `AssertNoSecretsAsync` searches every column of every row.

**Flow.** These are guards, not features: the code of Tasks 1 to 6 should pass them unchanged, with one possible
exception. OpenIddict's validation may log the bearer value it cannot read at `Debug` or `Trace` (the spec's "To verify
during implementation" names this). Step 2 finds out on the real stack; only if a key shows up in a line of
`OpenIddict.Validation.OpenIddictValidationDispatcher` does Step 3 add a floor for that one category in `Program.cs`, and
the log test pins it. A key found in any other line is a defect of earlier code: stop and report.

`AssertNoSecretsAsync` today joins five text columns. Criterion 20 asks for every column. The six other columns hold a
Guid or an instant, and a short text that existing tests pass (`"abc"` in `AuditAccountFlowsTests` and
`AuditInvitationFlowsTests`) would be found in a random Guid's hex by chance (about one row in 140), so those six
columns are searched for texts of 32 characters or more. Every value criterion 20 names is at least that long (key 69,
secret part 43, hash 64 hex or 44 base64, verifier secret 32 or more), and no existing caller's check gets weaker (D30).

- [ ] **Step 1: Write the tests**

`tests/Auth.IntegrationTests/Infrastructure/AuditTestBase.cs`, the usings:

```csharp
// old
using System.Text.Json;
// new
using System.Globalization;
using System.Text.Json;
```

and the method (the whole method, with its summary):

```csharp
// old
    /// <summary>No password, token, link or other secret in any column of any row: the rows are searched for each of the texts.</summary>
    protected async Task AssertNoSecretsAsync(params string[] secrets)
    {
        var rows = await AuditAsync();
        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            var text = string.Join(
                '\n',
                new[] { row.Kind, row.SubjectEmail, row.OrgName, row.ClientIp, row.Details }.Where(v => v is not null));
            foreach (var secret in secrets)
            {
                Assert.False(string.IsNullOrEmpty(secret));
                Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
            }
        }
    }
// new
    /// <summary>
    /// No password, token, link, key or other secret in any column of any row: the rows are searched for each of the texts. The six
    /// columns that hold a Guid or an instant are searched for texts of 32 characters or more (a key, its secret part, its hash, the
    /// verifier secret of spec 0020): a short text such as "abc" would be found in a random Guid's hex by chance.
    /// </summary>
    protected async Task AssertNoSecretsAsync(params string[] secrets)
    {
        var rows = await AuditAsync();
        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            var text = string.Join(
                '\n',
                new[] { row.Kind, row.SubjectEmail, row.OrgName, row.ClientIp, row.Details }.Where(v => v is not null));
            var values = string.Join(
                '\n',
                new Guid?[] { row.Id, row.ActorUserId, row.SubjectUserId, row.OrgId, row.TargetId }
                    .Where(v => v is not null)
                    .Select(v => v!.Value.ToString("D"))
                    .Append(row.OccurredAt.ToString("O", CultureInfo.InvariantCulture)));
            foreach (var secret in secrets)
            {
                Assert.False(string.IsNullOrEmpty(secret));
                Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
                if (secret.Length >= 32)
                {
                    Assert.DoesNotContain(secret, values, StringComparison.Ordinal);
                }
            }
        }
    }
```

`tests/Auth.IntegrationTests/Infrastructure/OperatorCli.cs`, the whole file:

```csharp
using System.Globalization;
using Auth.Server.Admin;
using Auth.Server.Tenancy;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;

namespace Auth.IntegrationTests.Infrastructure;

/// <summary>Runs the operator's command the way the container does: the same code, the database and manifest of a test host.</summary>
public static class OperatorCli
{
    public sealed record Result(int Exit, string Out, string Error);

    public static Task<Result> RunAsync(AuthAppFactory factory, params string[] args) => RunWithAsync(factory, _ => { }, args);

    /// <summary>
    /// As <see cref="RunAsync"/>, with <paramref name="extra"/> run on the command's builder after the host's settings: a test adds a log
    /// provider or a level there (spec 0020, criterion 21).
    /// </summary>
    public static async Task<Result> RunWithAsync(AuthAppFactory factory, Action<WebApplicationBuilder> extra, params string[] args)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(extra);

        _ = factory.Services;   // starts the host, which migrates and seeds the database
        var output = new StringWriter(CultureInfo.InvariantCulture);
        var error = new StringWriter(CultureInfo.InvariantCulture);
        var exit = await AdminCli.RunAsync(
            args,
            output,
            error,
            builder =>
            {
                builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Auth"] = factory.ConnectionString,
                    [ManifestSettings.PathKey] = factory.ManifestPath,
                });
                extra(builder);
            },
            TestContext.Current.CancellationToken);
        return new Result(exit, output.ToString(), error.ToString());
    }
}
```

`tests/Auth.IntegrationTests/ApiKeyReachTests.cs`:

```csharp
using System.Data.Common;
using System.Net;
using System.Text.RegularExpressions;
using Auth.Infrastructure.Persistence;
using Auth.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0020 → What a key reaches (criterion 17): every endpoint of Auth-Core that requires authorization, taken from the endpoint data
/// source so that a future endpoint is covered too, answers a valid key with the <c>401</c> of a malformed token and reads no key.
/// </summary>
public sealed partial class ApiKeyReachTests : ApiKeyTestBase
{
    private const string Placeholder = "0193a6f0-0000-7000-8000-000000000017";

    private readonly ApiKeysTableWatch _watch = new();

    public ApiKeyReachTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        Factory.WithServices(services => services.ConfigureDbContext<AuthDbContext>(options => options.AddInterceptors(_watch)));
    }

    [GeneratedRegex("\\{[^}]+\\}")]
    private static partial Regex RouteParameter();

    [Fact]
    public async Task Every_endpoint_that_requires_authorization_refuses_a_key_as_a_malformed_token_and_reads_no_key()
    {
        var key = await CreateKeyAsync(await CreateCompanyAsync());
        _watch.Reset();

        var calls = Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => (e.Metadata.GetMetadata<IAuthorizeData>() is not null || e.Metadata.GetMetadata<AuthorizationPolicy>() is not null)
                && e.Metadata.GetMetadata<IAllowAnonymous>() is null)
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"])
                .Where(m => m != "HEAD")
                .Select(m => (Method: m, Path: RouteParameter().Replace(e.RoutePattern.RawText!, Placeholder))))
            .ToList();

        Assert.True(calls.Count >= 20, $"Only {calls.Count} endpoints require authorization: the enumeration is broken.");
        foreach (var (method, path) in calls)
        {
            using var withKey = await CallWithBearerAsync(method, path, key.Key);
            using var malformed = await CallWithBearerAsync(method, path, "not-a-token");

            Assert.True(withKey.StatusCode == HttpStatusCode.Unauthorized, $"{method} {path} answered {(int)withKey.StatusCode} to a key.");
            Assert.Equal(await Fingerprint(malformed), await Fingerprint(withKey));
        }

        Assert.Equal(0, Lookups.Count);
        Assert.Equal(0, _watch.Count);
    }

    private async Task<HttpResponseMessage> CallWithBearerAsync(string method, string path, string bearer)
    {
        using var request = RateLimitApi.Request(new HttpMethod(method), path, EndClient);
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + bearer);
        return await Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    /// <summary>Counts the statements of the host's contexts that name the <c>ApiKeys</c> table.</summary>
    private sealed class ApiKeysTableWatch : DbCommandInterceptor
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public void Reset() => Interlocked.Exchange(ref _count, 0);

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Observe(command);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Observe(command);
            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        {
            Observe(command);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Observe(command);
            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
        {
            Observe(command);
            return result;
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            Observe(command);
            return ValueTask.FromResult(result);
        }

        private void Observe(DbCommand command)
        {
            if (command.CommandText.Contains("\"ApiKeys\"", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref _count);
            }
        }
    }
}
```

`tests/Auth.IntegrationTests/ApiKeyFeatureOffTests.cs`:

```csharp
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Api;
using Auth.Server.ApiKeys;
using Auth.Server.RateLimiting;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0020 → feature off (criterion 19): the verify path is an unmapped <c>/auth</c> path in every respect (status, headers, body,
/// per-IP policy), and the description and the options are those of 0.4.0. The host has the default manifest (keys off), the per-IP
/// limiter on with a small General permit, and a verifier secret that nothing may read.
/// </summary>
public sealed class ApiKeyFeatureOffTests : AuditTestBase
{
    private const string Unmapped = "/auth/no-such-path";
    private const string DocumentUrl = "/auth/openapi/v1.json";

    private static readonly string[] Methods = ["GET", "HEAD", "POST", "PUT", "PATCH", "DELETE", "OPTIONS"];

    private readonly string _verifierSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

    public ApiKeyFeatureOffTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        Factory.WithSetting(RateLimitSettings.EnabledKey, "true")
            .WithSetting(RateLimitSettings.PermitKey(RatePolicy.General), "3")
            .WithSetting(ApiKeySettings.VerifierSecretKey, _verifierSecret);
    }

    [Fact]
    public async Task Every_method_on_verify_answers_as_an_unmapped_path()
    {
        for (var i = 0; i < Methods.Length; i++)
        {
            var remote = "198.51.100." + (20 + i);   // two requests per address, under the General permit of 3
            using var verify = await SendAsync(Methods[i], ApiKeyPaths.Verify, remote);
            using var unmapped = await SendAsync(Methods[i], Unmapped, remote);

            Assert.Equal(await Fingerprint(unmapped), await Fingerprint(verify));
        }
    }

    [Fact]
    public async Task Verify_shares_the_per_ip_policy_of_an_unmapped_path()
    {
        // Three requests of one address to verify use up its General permit, so the unmapped path is refused next; and the other way round.
        for (var i = 0; i < 3; i++)
        {
            using var answered = await SendAsync("POST", ApiKeyPaths.Verify, "198.51.100.40");
            Assert.NotEqual(HttpStatusCode.TooManyRequests, answered.StatusCode);
        }

        using var unmappedRefused = await SendAsync("POST", Unmapped, "198.51.100.40");

        for (var i = 0; i < 3; i++)
        {
            using var answered = await SendAsync("GET", Unmapped, "198.51.100.41");
            Assert.NotEqual(HttpStatusCode.TooManyRequests, answered.StatusCode);
        }

        using var verifyRefused = await SendAsync("GET", ApiKeyPaths.Verify, "198.51.100.41");

        Assert.Equal(HttpStatusCode.TooManyRequests, unmappedRefused.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, verifyRefused.StatusCode);
        Assert.Equal(await Fingerprint(unmappedRefused), await Fingerprint(verifyRefused));   // the clock stands still: the same Retry-After
    }

    [Fact]
    public async Task The_description_is_the_on_description_without_verify()
    {
        await using var on = new AuthAppFactory(Postgres, Keys).WithApiKeys();
        using var onClient = on.CreateClient();
        var offText = await Client.GetStringAsync(DocumentUrl, TestContext.Current.CancellationToken);
        var off = JsonNode.Parse(offText)!;
        var reduced = JsonNode.Parse(await onClient.GetStringAsync(DocumentUrl, TestContext.Current.CancellationToken))!;

        Assert.True(reduced["paths"]!.AsObject().Remove(ApiKeyPaths.Verify));
        Assert.True(reduced["components"]!["securitySchemes"]!.AsObject().Remove(OpenApiSetup.VerifierScheme));
        var schemas = reduced["components"]!["schemas"]!.AsObject();
        schemas.Remove("KeyVerificationRequest");
        schemas.Remove("KeyVerificationResponse");
        if (reduced["tags"] is JsonArray tags)
        {
            foreach (var tag in tags.Where(t => t!["name"]!.GetValue<string>() == "API keys").ToList())
            {
                tags.Remove(tag);
            }
        }

        Assert.True(JsonNode.DeepEquals(off, reduced), "off:\n" + offText + "\n\non, without verify:\n" + reduced.ToJsonString());
        foreach (var part in new[] { "keys/verify", OpenApiSetup.VerifierScheme, ApiKeyPaths.VerifierHeader, "KeyVerification", "api_keys" })
        {
            Assert.DoesNotContain(part, offText, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_options_are_the_same_with_the_feature_on()
    {
        await using var on = new AuthAppFactory(Postgres, Keys).WithApiKeys();
        using var onClient = on.CreateClient();
        using var offAnswer = await Client.GetAsync("/auth/options", TestContext.Current.CancellationToken);
        using var onAnswer = await onClient.GetAsync("/auth/options", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, offAnswer.StatusCode);
        Assert.Equal(HttpStatusCode.OK, onAnswer.StatusCode);
        Assert.Equal(offAnswer.Content.Headers.ContentType?.ToString(), onAnswer.Content.Headers.ContentType?.ToString());
        Assert.Equal(
            await offAnswer.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            await onAnswer.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>A request as a backend would send it: the verifier header, and for a method with a body, a well-formed key.</summary>
    private async Task<HttpResponseMessage> SendAsync(string method, string path, string remote)
    {
        var body = method is "GET" or "HEAD"
            ? null
            : JsonSerializer.Serialize(new { key = ApiKeyFormat.NewKey().Key, client_ip = "203.0.113.20" });
        using var request = RateLimitApi.Request(new HttpMethod(method), path, remote, null, body);
        request.Headers.TryAddWithoutValidation(ApiKeyPaths.VerifierHeader, _verifierSecret);
        return await Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static Task<string> Fingerprint(HttpResponseMessage response) => ResponseFingerprint.OfAsync(response);
}
```

If `The_description_is_the_on_description_without_verify` fails only because verify uses one more schema of its own
(a name other than the two removed), remove that one too and name it in the hand-back. Any other difference is a stop
condition: the off description is not 0.4.0's.

`tests/Auth.IntegrationTests/ApiKeyAuditTests.cs`:

```csharp
using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Admin;
using Auth.Server.ApiKeys;
using Auth.Server.Audit;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0020 → Audit events (criterion 20): the four kinds, each written with the fields of the spec, and no key, secret part, hash or
/// verifier secret in any column of any row.
/// </summary>
public sealed class ApiKeyAuditTests(PostgresFixture postgres, KeyMaterialFixture keys) : ApiKeyTestBase(postgres, keys)
{
    [Fact]
    public void The_four_kinds_are_in_the_catalog()
    {
        Assert.Equal("api_key.created", AuditKinds.ApiKeyCreated);
        Assert.Equal("api_key.revoked", AuditKinds.ApiKeyRevoked);
        Assert.Equal("api_key.expired", AuditKinds.ApiKeyExpired);
        Assert.Equal("api_key.verification_refused", AuditKinds.ApiKeyVerificationRefused);
        foreach (var kind in new[] { AuditKinds.ApiKeyCreated, AuditKinds.ApiKeyRevoked, AuditKinds.ApiKeyExpired, AuditKinds.ApiKeyVerificationRefused })
        {
            Assert.Contains(kind, AuditKinds.All);
        }
    }

    [Fact]
    public async Task Every_kind_is_written_as_specified_and_no_row_holds_a_secret()
    {
        var org = await CreateCompanyAsync();
        var key = await CreateKeyAsync(org);
        var expiresAt = Clock.GetUtcNow().AddMinutes(-2);
        var old = await InsertKeyAsync(org, expiresAt);
        var wrongSecret = key.Key[..26] + ApiKeyFormat.NewKey().Key[26..];
        var unknown = ApiKeyFormat.NewKey().Key;
        var wrongVerifier = "wrong-verifier-" + Guid.NewGuid().ToString("N");

        using (var active = await VerifyKeyAsync(key.Key))
        {
            Assert.True((await JsonAsync(active))["active"]!.GetValue<bool>());
        }

        (await VerifyKeyAsync(wrongSecret)).Dispose();
        (await VerifyKeyAsync(unknown)).Dispose();
        (await VerifyKeyAsync(old.Key)).Dispose();
        using (var refused = await VerifyAsync(new { key = key.Key, client_ip = EndClient }, [wrongVerifier]))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        }

        Assert.Equal(AdminCli.Done, (await OperatorCli.RunAsync(Factory, "revoke-key", "--key", key.Id)).Exit);
        (await VerifyKeyAsync(key.Key)).Dispose();
        Assert.Equal(1, await Factory.Services.GetRequiredService<ApiKeyExpiryRecorder>().RecordOnceAsync(TestContext.Current.CancellationToken));

        var created = await SingleAsync(AuditKinds.ApiKeyCreated);
        Assert.Equal((org, "Acme", key.Id, key.Expires, "cli"), (created.OrgId, created.OrgName, AuditApi.Text(created, "key_id"), AuditApi.Text(created, "expires_at"), AuditApi.Text(created, "via")));
        Assert.Equal(["expires_at", "key_id", "label", "permissions", "via"], AuditApi.DetailNames(created));

        var revoked = await SingleAsync(AuditKinds.ApiKeyRevoked);
        Assert.Equal((org, "Acme", key.Id, "cli"), (revoked.OrgId, revoked.OrgName, AuditApi.Text(revoked, "key_id"), AuditApi.Text(revoked, "via")));
        Assert.Equal(["key_id", "via"], AuditApi.DetailNames(revoked));

        var expired = await SingleAsync(AuditKinds.ApiKeyExpired);
        Assert.Equal((org, old.Id, ApiKeyFormat.Timestamp(expiresAt)), (expired.OrgId, AuditApi.Text(expired, "key_id"), AuditApi.Text(expired, "expires_at")));
        Assert.Equal(["expires_at", "key_id"], AuditApi.DetailNames(expired));

        // The refusals share one instant (the clock stands still): compared as a sorted list, never by position.
        var refusals = (await AuditAsync(AuditKinds.ApiKeyVerificationRefused))
            .Select(r => (Reason: AuditApi.Text(r, "reason")!, KeyId: AuditApi.Text(r, "key_id"), r.OrgId, r.ClientIp, Caller: AuditApi.Text(r, "caller_ip")))
            .Order()
            .ToList();
        var expected = new List<(string Reason, string? KeyId, Guid? OrgId, string? ClientIp, string? Caller)>
        {
            (RefusalReasons.WrongSecret, key.Id, org, EndClient, BackendAddress),
            (RefusalReasons.Unknown, null, null, EndClient, BackendAddress),
            (RefusalReasons.Expired, old.Id, org, EndClient, BackendAddress),
            (RefusalReasons.InvalidVerifier, null, null, BackendAddress, BackendAddress),
            (RefusalReasons.Revoked, key.Id, org, EndClient, BackendAddress),
        }.Order().ToList();
        Assert.Equal(expected, refusals);
        Assert.All(await AuditAsync(), row => Assert.Null(row.TargetId));

        var secrets = new List<string> { Factory.VerifierSecret, wrongVerifier };
        foreach (var whole in new[] { key.Key, old.Key, wrongSecret, unknown })
        {
            var hash = ApiKeyFormat.Hash(whole);
            secrets.AddRange([whole, whole[26..], Convert.ToHexString(hash), Convert.ToHexStringLower(hash), Convert.ToBase64String(hash)]);
        }

        await AssertNoSecretsAsync([.. secrets]);
    }
}
```

`tests/Auth.IntegrationTests/ApiKeyLogTests.cs`:

```csharp
using System.Net;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Admin;
using Auth.Server.Api;
using Auth.Server.ApiKeys;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0020 → Audit and logs (criterion 21): every log line of the server and of the command, at every level down to Trace (OpenIddict's
/// included), across create, verify (active, refused, rate-limited, invalid verifier), revoke, the recorder and a key sent as a bearer,
/// holds neither a key, nor its secret part, nor the verifier secret; the command's stderr holds no key.
/// </summary>
public sealed class ApiKeyLogTests : ApiKeyTestBase
{
    private const string ValidationDispatcher = "OpenIddict.Validation.OpenIddictValidationDispatcher";

    public ApiKeyLogTests(PostgresFixture postgres, KeyMaterialFixture keys)
        : base(postgres, keys)
    {
        // Every category at Trace through the configuration, as an operator would turn it on: this replaces the levels appsettings.json
        // sets for Microsoft.AspNetCore and the two OpenIddict dispatchers, and names the validation dispatcher as well. The host's lines
        // go to Logs (MailTestBase).
        foreach (var category in new[]
        {
            "Default", "Microsoft", "Microsoft.AspNetCore", "Microsoft.EntityFrameworkCore", "OpenIddict",
            "OpenIddict.Server.OpenIddictServerDispatcher", "OpenIddict.Client.OpenIddictClientDispatcher", ValidationDispatcher,
        })
        {
            Factory.WithSetting("Logging:LogLevel:" + category, "Trace");
        }
    }

    [Fact]
    public async Task No_log_line_and_no_stderr_holds_a_key_or_the_verifier_secret()
    {
        var cliLogs = new CapturingLoggerProvider();
        var errors = new List<string>();
        var org = await CreateCompanyAsync();

        // create-key, with every line of the command captured at Trace.
        var created = await OperatorCli.RunWithAsync(
            Factory, TraceInto(cliLogs), "create-key", "--org", org.ToString("D"), "--label", "log test", "--permissions", "reports:read", "--days", "30");
        Assert.Equal(AdminCli.Done, created.Exit);
        errors.Add(created.Error);
        var lines = created.Out.ReplaceLineEndings().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        var id = lines[0]["id ".Length..];
        var key = lines[1]["key ".Length..];
        Assert.StartsWith("authcore_" + id + "_", key, StringComparison.Ordinal);

        var old = await InsertKeyAsync(org, Clock.GetUtcNow().AddMinutes(-1));
        var wrongSecret = key[..26] + ApiKeyFormat.NewKey().Key[26..];
        var wrongVerifier = "wrong-verifier-" + Guid.NewGuid().ToString("N");
        var limited = Enumerable.Range(0, 11).Select(_ => ApiKeyFormat.NewKey().Key).ToList();

        // Verify: active, refused (wrong secret, malformed, expired), rate-limited, invalid verifier (wrong and missing).
        using (var active = await VerifyKeyAsync(key))
        {
            Assert.Equal(HttpStatusCode.OK, active.StatusCode);
        }

        (await VerifyKeyAsync(wrongSecret)).Dispose();
        (await VerifyKeyAsync("authcore_" + id)).Dispose();
        (await VerifyKeyAsync(old.Key)).Dispose();
        foreach (var wrong in limited)
        {
            (await VerifyKeyAsync(wrong, clientIp: "203.0.113.77")).Dispose();
        }

        using (var refused = await VerifyKeyAsync(key, clientIp: "203.0.113.77"))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);   // the refusal limit, a valid key included
        }

        using (var wrongHeader = await VerifyAsync(new { key, client_ip = EndClient }, [wrongVerifier]))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, wrongHeader.StatusCode);
        }

        using (var noHeader = await VerifyAsync(new { key, client_ip = EndClient }, []))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, noHeader.StatusCode);
        }

        // The key as a bearer on two endpoints for people.
        foreach (var path in new[] { OrgEndpoints.MePath, OrgEndpoints.OrgPath })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
            using var response = await Client.SendAsync(request, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        // revoke-key: by id, and with the whole key pasted in place of the id.
        var revoked = await OperatorCli.RunWithAsync(Factory, TraceInto(cliLogs), "revoke-key", "--key", id);
        Assert.Equal(AdminCli.Done, revoked.Exit);
        errors.Add(revoked.Error);
        var pasted = await OperatorCli.RunWithAsync(Factory, TraceInto(cliLogs), "revoke-key", "--key", key);
        Assert.NotEqual(AdminCli.Done, pasted.Exit);
        errors.Add(pasted.Error);
        Assert.DoesNotContain(key, pasted.Out, StringComparison.Ordinal);

        // The recorder.
        Assert.Equal(1, await Factory.Services.GetRequiredService<ApiKeyExpiryRecorder>().RecordOnceAsync(TestContext.Current.CancellationToken));

        // The capture reached below Information, on both sides, and OpenIddict's lines are in it.
        Assert.Contains(Logs.Entries, e => e.Level <= LogLevel.Debug);
        Assert.Contains(Logs.Entries, e => e.Category.StartsWith("OpenIddict.", StringComparison.Ordinal));
        Assert.Contains(cliLogs.Entries, e => e.Level <= LogLevel.Debug);

        var secrets = new List<string> { Factory.VerifierSecret, wrongVerifier };
        foreach (var whole in limited.Append(key).Append(old.Key).Append(wrongSecret))
        {
            secrets.Add(whole);
            secrets.Add(whole[26..]);
        }

        foreach (var (where, text) in new[] { ("server log", Logs.Text), ("command log", cliLogs.Text), ("command stderr", string.Join('\n', errors)) })
        {
            foreach (var secret in secrets)
            {
                Assert.False(text.Contains(secret, StringComparison.Ordinal), $"The {where} holds a key, a secret part or the verifier secret.");
            }
        }

        // The floor of Step 3: OpenIddict's validation writes nothing below Information, whatever the configuration says.
        Assert.DoesNotContain(Logs.Entries, e => e.Category == ValidationDispatcher && e.Level < LogLevel.Information);
    }

    /// <summary>The command's lines at every level into <paramref name="logs"/> (a rule of its own provider wins over the command's rules).</summary>
    private static Action<WebApplicationBuilder> TraceInto(CapturingLoggerProvider logs) => builder =>
    {
        builder.Logging.AddProvider(logs);
        builder.Logging.AddFilter<CapturingLoggerProvider>((string?)null, LogLevel.Trace);
    };
}
```

Teeth (make each change once, see red, undo):
- `ApiKeyReachTests`: in `Program.cs`, map
  `app.MapGet("/auth/teeth", () => Results.Ok()).RequireAuthorization(policy => policy.RequireAssertion(_ => true));`
  (a policy any caller passes): the test sees `200` for `GET /auth/teeth`. Separately, add
  `app.Use(async (context, next) => { _ = await context.RequestServices.GetRequiredService<IApiKeyStore>().FindAsync("x", context.RequestAborted); await next(); });`
  before `app.UseAuthentication()`: `Lookups` and the statement count are not 0.
- `ApiKeyFeatureOffTests`: map the verify endpoint whatever the switch says (drop the `if` around `app.MapApiKeyApi()`):
  `POST` gets `401 invalid_verifier` or a `200` instead of the unmapped answer, and the description has an extra path.
- `ApiKeyAuditTests`: add `["key_hash"] = Convert.ToHexString(ApiKeyFormat.Hash(key))` to the details of
  `api_key.verification_refused`: red at `AssertNoSecretsAsync` (and at the detail names of Task 5's tests).
- `ApiKeyLogTests`: in `ApiKeyEndpoints.VerifyAsync`, log the request's key at `Debug`: the server log holds a key. In
  `ApiKeyCommands`, write the id argument to the error writer of `not_found`: the command stderr holds the pasted key.

- [ ] **Step 2: Run them, and read the log test's result**

```
dotnet build Auth-Core.slnx -warnaserror -v q -nologo -maxcpucount:2
dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*ApiKeyReachTests" --filter-class "*ApiKeyFeatureOffTests" --filter-class "*ApiKeyAuditTests" --filter-class "*ApiKeyLogTests" -maxThreads 2
```

`ApiKeyReachTests`, `ApiKeyFeatureOffTests` and `ApiKeyAuditTests` must be green against the code of Tasks 1 to 6; a
red one is a defect in that code: stop and report it with the test's output, do not loosen the test.

`ApiKeyLogTests` decides Step 3:
- **Red at the secrets loop, and the line that holds the key has the category `OpenIddict.Validation.*`**: OpenIddict
  logs the bearer value. Do Step 3.
- **Red only at the last assertion** (no secret anywhere; the validation dispatcher wrote lines below Information that
  hold no key): OpenIddict 7.7.1 does not log the value. Skip Step 3, delete the last assertion and its comment, and
  write "OpenIddict does not log the bearer value; no logging rule added" under Deviations.
- **Green**: the same as the previous case, without deleting anything.
- **Red at the secrets loop in any other category, or in the command's log or stderr**: a defect of Tasks 3 to 6.
  Stop and report the category and the level of the line (never the line itself: it holds a key).

To find the category without printing a key, run the test once with this assertion message in place of the loop's
(and put the loop's message back afterwards):
`$"The {where} holds a secret in: {string.Join(", ", Logs.Entries.Where(e => e.Message.Contains(secret, StringComparison.Ordinal)).Select(e => e.Level + " " + e.Category).Distinct())}"`.

- [ ] **Step 3 (only if Step 2 says so): The floor for OpenIddict's validation**

`src/Auth.Server/Program.cs`:

```csharp
// old
var builder = WebApplication.CreateBuilder(args);
// No Server header (spec 0008). Only a live stack shows it: the test server never sends one.
// new
var builder = WebApplication.CreateBuilder(args);
// Spec 0020 (criterion 21): below Information, OpenIddict's validation logs the bearer value it cannot read, and an API key sent as a
// bearer is a live credential. This rule is registered after the configuration's, so it wins over a level set for the same category.
builder.Logging.AddFilter("OpenIddict.Validation.OpenIddictValidationDispatcher", LogLevel.Information);
// No Server header (spec 0008). Only a live stack shows it: the test server never sends one.
```

Run Step 2's commands again: all green.

- [ ] **Step 4: The existing tests that call `AssertNoSecretsAsync`, and the CLI tests**

```
dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*AccountConfirmTests" --filter-class "*AccountDeletionEndpointTests" --filter-class "*AccountDeletionProviderTests" --filter-class "*AccountPasswordTests" --filter-class "*AuditAccountFlowsTests" --filter-class "*AuditInvitationFlowsTests" --filter-class "*AuditProviderFlowsTests" -maxThreads 2
dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*AuditRefreshReuseTests" --filter-class "*AuditSettingsFlowsTests" --filter-class "*OrgDeleteEndpointTests" --filter-class "*OrgDeletionProviderTests" --filter-class "*PrivateInvitationTests" --filter-class "*ProviderConnectTests" -maxThreads 2
dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*ProviderFinishTests" --filter-class "*ProviderInvitationTests" --filter-class "*ProviderLinkTests" --filter-class "*ProviderUnlinkTests" --filter-class "*SignupCompleteSignInTests" --filter-class "*SignupCompleteTests" -maxThreads 2
dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*AdminCliTests" --filter-class "*ApiKeyCli*" --filter-class "*ApiKeyVerify*" --filter-class "*OpenApi*" -maxThreads 2
```

All green. A red one after the `AssertNoSecretsAsync` change means a secret of 32 characters or more is the text of a
Guid or an instant of some row: stop and report the test, do not change it.

- [ ] **Step 5: Hand back** uncommitted, with the unicode scan of every file touched. Proposed subject:
  `test(api-keys): reach, feature off, audit columns and logs`

### Task 9: Python `_keys.py`: pattern, cache, refusal counters, call

**Files**
- Create: `clients/python/src/auth_core_fastapi/_keys.py`
- Modify: `clients/python/src/auth_core_fastapi/_jwks.py` (one deadline helper for both calls, and `post_json`)
- Modify: `clients/python/tests/helpers.py`, `clients/python/tests/conftest.py` (additions only)
- Test: `clients/python/tests/test_api_keys.py` (`test_keys.py` already exists: it is the JWKS key-rotation file, leave it)

**Interfaces this task fixes for later tasks**
- `_keys.KEY_PREFIX`, `KEY_PATTERN`, `CACHE_SECONDS` (30), `MAX_ENTRIES` (10,000), `REFUSALS_PER_MINUTE` (10),
  `TIMEOUT_SECONDS` (5), `MAX_ANSWER_BYTES` (65,536), `VERIFIER_HEADER`.
- `KeyAnswer(key_id, org_id, permissions, expires_at, cache_for)`; `KeyRefused(reason)` (401), `KeyLimited(retry_after)`
  (429), `KeyCheckUnavailable(reason)` (503).
- `KeyCache(max_entries=MAX_ENTRIES, clock=time.monotonic)` with `.clock`, `get`, `put`, `digests`, `len`.
- `KeyVerifier(url, secret, cache, refusals_per_minute=10, call=post_json).verify(key, host) -> KeyAnswer`.
- `_jwks.post_json(url, document, headers, timeout, max_bytes) -> (status, headers with lower-case names, body)`.
- Test helpers: `new_key()`, `key_id_of()`, `VERIFIER`, `ORG_A`, `ORG_B`, `EXPIRES_AT`, `FakeVerify`, `KeyServer`;
  fixture `key_server`.

**Flow of `KeyVerifier.verify(key, host)`** (spec 0020, Python package):
1. The key must match `authcore_[a-z0-9]{16}_[A-Za-z0-9]{43}` exactly: else `KeyRefused("malformed")`, no call.
2. `host` must parse as an IP address (zone dropped, IPv4-mapped IPv6 as IPv4): else
   `KeyCheckUnavailable("no_client_address")`, no call. Starlette's test client says `"testclient"`, which is no
   address, so it is the same case (D31). The address sent as `client_ip` is the canonical text of the parsed address
   (D32).
3. The client's partition (IPv4 address, IPv6 `/64`) is checked against the package's own limit before the cache:
   a client over its refusals, or one that Auth-Core answered `429` until its `Retry-After`, gets `KeyLimited` (D33).
4. The cache, keyed by the SHA-256 of the key: an answer is used while `clock() < sent + min(cache_for, 30)`.
5. A miss: one flight per key hash. The leader takes a refusal slot of its partition, calls, and gives the slot back
   unless the answer is `active: false`. Followers take the leader's outcome, except a `KeyLimited` (that is the
   leader's client, not theirs): they try again, at most three times (D34).
6. Auth-Core's answer: `active: true` with every field of the contract and `key_id` equal to the key's id (D36) is
   cached; `active: false` is `KeyRefused("inactive")`, not cached; `429` with a `Retry-After` of digits is
   `KeyLimited(min(max(n, 1), 60))` and blocks that partition until then (D35); `401 invalid_verifier` and `503` log an
   error naming the setting and are `KeyCheckUnavailable`; anything else is `KeyCheckUnavailable("contract")` with a
   warning that names the status only.

- [ ] **Step 1: Test helpers**

Append to `clients/python/tests/helpers.py` (and add `import secrets` and `import string` to its imports, keeping
them sorted):

```python
# --- API keys (spec 0020) ----------------------------------------------------------------------------------------------

ORG_A = "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"
ORG_B = "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb"
EXPIRES_AT = "2099-01-01T00:00:00Z"
VERIFY_URL = "http://auth.test/auth/keys/verify"
VERIFIER = secrets.token_urlsafe(32)  # made at run time: no verifier secret is written in a file

_KEY_ID_ALPHABET = string.ascii_lowercase + string.digits
_SECRET_ALPHABET = string.ascii_letters + string.digits


def new_key(key_id: str | None = None) -> str:
    """A key of Auth-Core's pattern, made at run time: a whole key is never written in a file."""
    key_id = key_id or "".join(secrets.choice(_KEY_ID_ALPHABET) for _ in range(16))
    return "authcore_" + key_id + "_" + "".join(secrets.choice(_SECRET_ALPHABET) for _ in range(43))


def key_id_of(key: str) -> str:
    return key[9:25]


class VerifyAnswers:
    """What a stand-in for POST /auth/keys/verify answers: the active answer for the key it is sent, unless told otherwise."""

    def __init__(self) -> None:
        self.active = True
        self.org_id = ORG_A
        self.permissions = ["notes:read"]
        self.expires_at = EXPIRES_AT
        self.cache_for = 30
        self.status = 200
        self.headers: dict[str, str] = {}
        self.body: bytes | None = None  # set: this status, these headers and this body, whatever was sent
        self.script: list[tuple[int, dict[str, str], bytes]] = []  # used first, one answer per call

    def answer_for(self, document: dict) -> tuple[int, dict[str, str], bytes]:
        if self.script:
            return self.script.pop(0)
        if self.body is not None:
            return self.status, dict(self.headers), self.body
        if not self.active:
            return 200, {}, b'{"active":false}'
        answer = {
            "active": True, "key_id": key_id_of(document["key"]), "org_id": self.org_id,
            "permissions": list(self.permissions), "expires_at": self.expires_at, "cache_for": self.cache_for,
        }
        return 200, {}, json.dumps(answer).encode()


class FakeVerify(VerifyAnswers):
    """The call to Auth-Core in-process (the `call` of `KeyVerifier`): counts the calls and keeps what was sent.

    Header names of its answers are in lower case, as `post_json` gives them."""

    def __init__(self) -> None:
        super().__init__()
        self.calls: list[tuple[str, dict, dict]] = []
        self.fails: Exception | None = None
        self.during = None  # runs inside the call: moves a clock, or waits for an event

    def __call__(self, url: str, document: dict, headers: dict, timeout: float, max_bytes: int):
        self.calls.append((url, dict(document), dict(headers)))
        if self.during is not None:
            self.during()
        if self.fails is not None:
            raise self.fails
        return self.answer_for(document)


class KeyServer(VerifyAnswers):
    """POST /auth/keys/verify over real HTTP on 127.0.0.1. Keeps every request's headers (names in lower case) and JSON body,
    waits `delay` seconds, then answers as `VerifyAnswers` says; with `redirect_to` set it answers 307 to that URL instead."""

    def __init__(self) -> None:
        super().__init__()
        self.requests: list[tuple[dict[str, str], dict]] = []
        self.delay = 0.0
        self.redirect_to: str | None = None
        server = self

        class Handler(BaseHTTPRequestHandler):
            def log_message(self, *args):
                pass

            def do_POST(self):
                raw = self.rfile.read(int(self.headers.get("Content-Length", "0")))
                document = json.loads(raw) if raw else {}
                server.requests.append(({name.lower(): value for name, value in self.headers.items()}, document))
                time.sleep(server.delay)
                if server.redirect_to:
                    self.send_response(307)
                    self.send_header("Location", server.redirect_to)
                    self.send_header("Content-Length", "0")
                    self.end_headers()
                    return
                status, headers, body = server.answer_for(document)
                self.send_response(status)
                self.send_header("Content-Type", "application/json")
                for name, value in headers.items():
                    self.send_header(name, value)
                self.send_header("Content-Length", str(len(body)))
                self.end_headers()
                try:
                    self.wfile.write(body)
                except OSError:
                    pass  # the client gave up

        self.httpd = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        self.url = f"http://127.0.0.1:{self.httpd.server_port}/auth/keys/verify"
        threading.Thread(target=self.httpd.serve_forever, args=(0.05,), daemon=True).start()

    def close(self) -> None:
        self.httpd.shutdown()
        self.httpd.server_close()

    def __enter__(self) -> "KeyServer":
        return self

    def __exit__(self, *exc_info) -> None:
        self.close()
```

In `clients/python/tests/conftest.py`, extend the helpers import and add a fixture at the end:

```python
# old
from helpers import AUDIENCE, ISSUER, JWKS_URL, Clock, FakeJwks, Signer
# new
from helpers import AUDIENCE, ISSUER, JWKS_URL, Clock, FakeJwks, KeyServer, Signer
```

```python
@pytest.fixture
def key_server() -> KeyServer:
    server = KeyServer()
    yield server
    server.close()
```

- [ ] **Step 2: Write the failing tests**

`clients/python/tests/test_api_keys.py`:

```python
"""API keys by themselves (spec 0020, criteria 22 and 23): the pattern, the cache, the refusal limit, the answer, the call."""

import hashlib
import json
import threading
import time
import urllib.error
from datetime import datetime, timezone

import pytest

from auth_core_fastapi import _keys
from auth_core_fastapi._jwks import post_json
from auth_core_fastapi._keys import (
    ClientLimits,
    KeyAnswer,
    KeyCache,
    KeyCheckUnavailable,
    KeyLimited,
    KeyRefused,
    KeyVerifier,
    read_answer,
)
from helpers import EXPIRES_AT, MISSING, ORG_A, ORG_B, VERIFIER, VERIFY_URL, FakeVerify, KeyServer, key_id_of, new_key

CLIENT = "203.0.113.5"
OTHER_CLIENT = "198.51.100.7"
KEY_ID = "0123456789abcdef"
EXPIRY = datetime(2099, 1, 1, tzinfo=timezone.utc)


def verifier(fake: FakeVerify, clock, per_minute: int = 10) -> KeyVerifier:
    return KeyVerifier(VERIFY_URL, VERIFIER, KeyCache(clock=clock), per_minute, call=fake)


def active(**changes) -> bytes:
    answer = {"active": True, "key_id": KEY_ID, "org_id": ORG_A, "permissions": ["notes:read"], "expires_at": EXPIRES_AT, "cache_for": 30}
    answer.update(changes)
    return json.dumps({name: value for name, value in answer.items() if value is not MISSING}).encode()


# --- the key pattern --------------------------------------------------------------------------------------------------------


def test_the_defaults_are_the_rules_of_the_spec():
    assert _keys.CACHE_SECONDS == 30
    assert _keys.MAX_ENTRIES == 10_000
    assert _keys.REFUSALS_PER_MINUTE == 10
    assert _keys.TIMEOUT_SECONDS == 5.0
    assert _keys.MAX_ANSWER_BYTES == 65_536
    assert _keys.VERIFIER_HEADER == "Auth-Core-Verifier"


def test_a_key_matches_the_pattern_and_nothing_near_it_does():
    key = new_key()
    assert len(key) == 69
    assert _keys.KEY_PATTERN.fullmatch(key)

    near = [
        key[:-1], key + "a", " " + key, key + "\n", key.replace("authcore_", "authcorf_"),
        key[:9] + key[9:25].upper() + key[25:] if key[9:25] != key[9:25].upper() else key[:9] + "A" + key[10:],
        key[:30] + "-" + key[31:], key[:25] + "-" + key[26:], key[:30] + chr(0x661) + key[31:],
    ]
    for text in near:
        assert not _keys.KEY_PATTERN.fullmatch(text), text[:12]


def test_a_malformed_key_is_refused_without_a_call(clock):
    fake = FakeVerify()
    v = verifier(fake, clock)

    for text in (new_key()[:-1], new_key() + "x", "authcore_", "authcore_x_y"):
        with pytest.raises(KeyRefused) as refused:
            v.verify(text, CLIENT)
        assert refused.value.reason == "malformed"
    with pytest.raises(KeyRefused):
        v.verify(new_key()[:-1], None)  # the pattern comes first, the client address after

    assert fake.calls == []


# --- the client address -----------------------------------------------------------------------------------------------------


@pytest.mark.parametrize("host", [None, "", "testclient", "unix:/run/notes.sock", "203.0.113"])
def test_a_request_without_a_client_address_is_unavailable_without_a_call(clock, host):  # criterion 23
    fake = FakeVerify()

    with pytest.raises(KeyCheckUnavailable) as unavailable:
        verifier(fake, clock).verify(new_key(), host)

    assert unavailable.value.reason == "no_client_address"
    assert fake.calls == []


@pytest.mark.parametrize("host, sent", [
    ("203.0.113.5", "203.0.113.5"),
    ("::ffff:203.0.113.5", "203.0.113.5"),
    ("2001:db8::1", "2001:db8::1"),
    ("2001:0db8:0000::0001", "2001:db8::1"),
    ("fe80::1%eth0", "fe80::1"),
])
def test_the_client_ip_sent_is_the_request_s_client_address(clock, host, sent):  # criterion 23
    fake = FakeVerify()
    key = new_key()

    verifier(fake, clock).verify(key, host)

    assert fake.calls == [(VERIFY_URL, {"key": key, "client_ip": sent}, {"Auth-Core-Verifier": VERIFIER})]


# --- the cache --------------------------------------------------------------------------------------------------------------


def test_an_active_key_is_one_call_and_then_the_cache_for_cache_for_seconds(clock):  # criterion 23
    fake = FakeVerify()
    v = verifier(fake, clock)
    key = new_key()

    answer = v.verify(key, CLIENT)
    assert answer == KeyAnswer(key_id_of(key), ORG_A, ("notes:read",), EXPIRY, 30)
    clock.advance(29.5)
    assert v.verify(key, CLIENT) == answer
    assert len(fake.calls) == 1

    clock.advance(0.5)
    v.verify(key, CLIENT)
    assert len(fake.calls) == 2


def test_the_time_counts_from_when_the_request_was_sent(clock):  # criterion 23
    fake = FakeVerify()
    fake.during = lambda: clock.advance(10)  # the answer takes 10 seconds to come
    v = verifier(fake, clock)
    key = new_key()

    v.verify(key, CLIENT)  # sent at 1000, answered at 1010: kept until 1030
    fake.during = None
    clock.advance(19.5)
    v.verify(key, CLIENT)
    assert len(fake.calls) == 1

    clock.advance(0.5)
    v.verify(key, CLIENT)
    assert len(fake.calls) == 2


@pytest.mark.parametrize("cache_for, kept", [(3600, 30), (31, 30), (5, 5), (1, 1)])
def test_an_answer_is_kept_for_its_cache_for_and_never_longer_than_30_seconds(clock, cache_for, kept):  # criterion 23
    fake = FakeVerify()
    fake.cache_for = cache_for
    v = verifier(fake, clock)
    key = new_key()

    v.verify(key, CLIENT)
    clock.advance(kept - 0.5)
    v.verify(key, CLIENT)
    assert len(fake.calls) == 1

    clock.advance(0.5)
    v.verify(key, CLIENT)
    assert len(fake.calls) == 2


def test_an_answer_past_its_time_is_not_used_when_auth_core_is_down(clock):  # criterion 23
    fake = FakeVerify()
    v = verifier(fake, clock)
    key = new_key()
    v.verify(key, CLIENT)

    fake.fails = OSError("down")
    clock.advance(30)

    with pytest.raises(KeyCheckUnavailable):
        v.verify(key, CLIENT)


def test_the_cache_is_keyed_by_the_hash_of_the_key_and_holds_no_key(clock):  # criterion 23
    fake = FakeVerify()
    cache = KeyCache(clock=clock)
    key = new_key()

    KeyVerifier(VERIFY_URL, VERIFIER, cache, call=fake).verify(key, CLIENT)

    assert cache.digests() == [hashlib.sha256(key.encode()).digest()]
    held = repr(list(cache._entries.items()))
    assert key not in held
    assert key[26:] not in held


def test_the_cache_holds_at_most_ten_thousand_answers_and_the_oldest_goes_first(clock):  # criterion 23
    cache = KeyCache(clock=clock)
    answer = KeyAnswer(KEY_ID, ORG_A, (), EXPIRY, 30)

    for number in range(10_001):
        cache.put(number.to_bytes(32, "big"), answer, clock() + 30)

    assert len(cache) == 10_000
    assert cache.get((0).to_bytes(32, "big")) is None
    assert cache.get((1).to_bytes(32, "big")) is answer
    assert cache.get((10_000).to_bytes(32, "big")) is answer


def test_an_inactive_answer_is_a_refusal_and_is_not_cached(clock):  # criterion 22
    fake = FakeVerify()
    fake.active = False
    v = verifier(fake, clock)
    key = new_key()

    for _ in range(2):
        with pytest.raises(KeyRefused) as refused:
            v.verify(key, CLIENT)
        assert refused.value.reason == "inactive"

    assert len(fake.calls) == 2


def test_concurrent_misses_for_one_key_make_one_call(clock):  # criterion 23
    fake = FakeVerify()
    entered, release = threading.Event(), threading.Event()

    def during():
        entered.set()
        assert release.wait(10)

    fake.during = during
    v = verifier(fake, clock)
    key = new_key()
    answers = []
    threads = [threading.Thread(target=lambda: answers.append(v.verify(key, CLIENT))) for _ in range(20)]
    for thread in threads:
        thread.start()
    assert entered.wait(10)
    time.sleep(0.2)  # the other requests reach the call that is running, and wait for it
    release.set()
    for thread in threads:
        thread.join(10)

    assert len(answers) == 20
    assert len(fake.calls) == 1


def test_a_request_waiting_on_a_call_that_was_limited_makes_its_own(clock):
    fake = FakeVerify()
    fake.script = [(429, {"retry-after": "30"}, b'{"error":"too_many_requests","retry_after_seconds":30}')]
    entered, release = threading.Event(), threading.Event()

    def during():
        if not entered.is_set():
            entered.set()
            assert release.wait(10)

    fake.during = during
    v = verifier(fake, clock)
    key = new_key()
    outcomes = {}

    def ask(host):
        try:
            outcomes[host] = v.verify(key, host)
        except Exception as exc:
            outcomes[host] = exc

    first = threading.Thread(target=ask, args=(CLIENT,))
    first.start()
    assert entered.wait(10)
    second = threading.Thread(target=ask, args=(OTHER_CLIENT,))
    second.start()
    time.sleep(0.2)  # the second request waits on the first one's call
    release.set()
    first.join(10)
    second.join(10)

    assert isinstance(outcomes[CLIENT], KeyLimited)
    assert isinstance(outcomes[OTHER_CLIENT], KeyAnswer)  # the 429 was the first client's, not this one's
    assert len(fake.calls) == 2


# --- the package's refusal limit ----------------------------------------------------------------------------------------------


def test_the_eleventh_refusal_from_one_client_is_a_429_without_a_call(clock):  # criterion 23
    fake = FakeVerify()
    fake.active = False
    v = verifier(fake, clock)
    for _ in range(10):
        with pytest.raises(KeyRefused):
            v.verify(new_key(), CLIENT)

    with pytest.raises(KeyLimited) as limited:
        v.verify(new_key(), CLIENT)
    assert limited.value.retry_after == 60
    assert len(fake.calls) == 10

    fake.active = True
    with pytest.raises(KeyLimited):
        v.verify(new_key(), CLIENT)  # a valid key too: the client is over its limit
    assert len(fake.calls) == 10
    assert v.verify(new_key(), OTHER_CLIENT).org_id == ORG_A  # another client is not affected

    clock.advance(60)
    assert v.verify(new_key(), CLIENT).org_id == ORG_A


def test_successes_do_not_count(clock):  # criterion 23
    fake = FakeVerify()
    v = verifier(fake, clock)
    for _ in range(9):
        fake.active = False
        with pytest.raises(KeyRefused):
            v.verify(new_key(), CLIENT)
        fake.active = True
        v.verify(new_key(), CLIENT)

    fake.active = False
    with pytest.raises(KeyRefused):
        v.verify(new_key(), CLIENT)  # the tenth refusal is still checked
    with pytest.raises(KeyLimited):
        v.verify(new_key(), CLIENT)
    assert len(fake.calls) == 19


def test_an_ipv6_client_counts_by_its_64_network(clock):  # criterion 23
    fake = FakeVerify()
    fake.active = False
    v = verifier(fake, clock)
    for number in range(1, 11):
        with pytest.raises(KeyRefused):
            v.verify(new_key(), f"2001:db8::{number:x}")

    with pytest.raises(KeyLimited):
        v.verify(new_key(), "2001:db8::ffff")
    with pytest.raises(KeyRefused):
        v.verify(new_key(), "2001:db8:0:1::1")  # the next /64 is another client


def test_a_mapped_address_counts_as_its_ipv4_address(clock):  # criterion 23
    fake = FakeVerify()
    fake.active = False
    v = verifier(fake, clock)
    for _ in range(10):
        with pytest.raises(KeyRefused):
            v.verify(new_key(), CLIENT)

    with pytest.raises(KeyLimited):
        v.verify(new_key(), "::ffff:" + CLIENT)


def test_a_429_of_auth_core_is_passed_on_and_remembered_for_that_client_until_its_retry_after(clock):  # criterion 23
    fake = FakeVerify()
    fake.script = [(429, {"retry-after": "7"}, b'{"error":"too_many_requests","retry_after_seconds":7}')]
    v = verifier(fake, clock)
    key = new_key()

    with pytest.raises(KeyLimited) as limited:
        v.verify(key, CLIENT)
    assert limited.value.retry_after == 7
    assert v.verify(key, OTHER_CLIENT).org_id == ORG_A  # another client calls, and its answer is cached
    assert len(fake.calls) == 2

    clock.advance(6.5)
    with pytest.raises(KeyLimited) as limited:
        v.verify(key, CLIENT)  # not even from the cache: this client waits
    assert limited.value.retry_after == 1
    assert len(fake.calls) == 2

    clock.advance(0.5)
    assert v.verify(new_key(), CLIENT).org_id == ORG_A
    assert len(fake.calls) == 3


def test_the_refusal_counters_are_bounded(clock):  # criterion 23
    limits = ClientLimits(1, clock, max_entries=3)
    for number in range(4):
        limits.take(f"198.51.100.{number}")
    assert len(limits._slots) == 3

    limits.take("198.51.100.0")  # its counter was the oldest and was dropped: it has a slot again
    for number in range(4):
        limits.block(f"198.51.100.{number}", 30)
    assert len(limits._blocked) == 3


# --- the answer ---------------------------------------------------------------------------------------------------------------


def test_the_active_answer_is_read():
    assert read_answer(KEY_ID, 200, {}, active()) == KeyAnswer(KEY_ID, ORG_A, ("notes:read",), EXPIRY, 30)
    assert read_answer(KEY_ID, 200, {}, active(permissions=[])).permissions == ()
    assert read_answer(KEY_ID, 200, {}, active(org_id=ORG_B)).org_id == ORG_B


@pytest.mark.parametrize("body", [b'{"active":false}', b'{"active":false,"key_id":"0123456789abcdef"}'])
def test_an_inactive_answer_is_a_refusal(body):
    with pytest.raises(KeyRefused):
        read_answer(KEY_ID, 200, {}, body)


@pytest.mark.parametrize("value, seconds", [("7", 7), ("0", 1), ("60", 60), ("3600", 60)])
def test_a_429_gives_its_retry_after_between_one_second_and_a_minute(value, seconds):
    with pytest.raises(KeyLimited) as limited:
        read_answer(KEY_ID, 429, {"retry-after": value}, b'{"error":"too_many_requests"}')

    assert limited.value.retry_after == seconds


@pytest.mark.parametrize("status, body, reason", [
    (401, b'{"error":"invalid_verifier"}', "invalid_verifier"),
    (503, b'{"error":"api_keys_unavailable"}', "unavailable"),
    (503, b"", "unavailable"),
])
def test_a_wrong_verifier_and_a_503_are_unavailable(status, body, reason):  # criterion 22
    with pytest.raises(KeyCheckUnavailable) as unavailable:
        read_answer(KEY_ID, status, {}, body)

    assert unavailable.value.reason == reason


@pytest.mark.parametrize("status, headers, body", [
    (200, {}, b"not json"),
    (200, {}, b"[]"),
    (200, {}, b"{}"),
    (200, {}, active(active="true")),
    (200, {}, active(active=1)),
    (200, {}, active(key_id="fedcba9876543210")),
    (200, {}, active(key_id=MISSING)),
    (200, {}, active(org_id="")),
    (200, {}, active(org_id=7)),
    (200, {}, active(permissions="notes:read")),
    (200, {}, active(permissions=[1])),
    (200, {}, active(permissions=MISSING)),
    (200, {}, active(expires_at="2099-01-01T00:00:00+00:00")),
    (200, {}, active(expires_at="2099-01-01T00:00:00.5Z")),
    (200, {}, active(expires_at="2099-02-30T00:00:00Z")),
    (200, {}, active(cache_for=0)),
    (200, {}, active(cache_for="30")),
    (200, {}, active(cache_for=True)),
    (200, {}, active(cache_for=1.5)),
    (400, {}, b'{"error":"invalid_request"}'),
    (401, {}, b'{"error":"unauthorized"}'),
    (404, {}, b'{"error":"not_found"}'),
    (500, {}, b""),
    (429, {}, b'{"error":"too_many_requests"}'),
    (429, {"retry-after": "soon"}, b""),
])
def test_an_answer_outside_the_contract_is_unavailable(status, headers, body):  # criterion 22
    with pytest.raises(KeyCheckUnavailable) as unavailable:
        read_answer(KEY_ID, status, headers, body)

    assert unavailable.value.reason == "contract"


def test_a_call_that_fails_is_unavailable(clock):  # criterion 22
    for failure in (OSError("refused"), TimeoutError("late"), ValueError("too large"), urllib.error.URLError("x")):
        fake = FakeVerify()
        fake.fails = failure
        with pytest.raises(KeyCheckUnavailable):
            verifier(fake, clock).verify(new_key(), CLIENT)


# --- the call over HTTP ---------------------------------------------------------------------------------------------------------


def test_the_call_posts_json_with_the_verifier_header_and_reads_any_status(key_server):
    key = new_key()

    status, headers, body = post_json(key_server.url, {"key": key, "client_ip": CLIENT}, {"Auth-Core-Verifier": VERIFIER}, 5, 65_536)

    assert status == 200
    assert json.loads(body)["key_id"] == key_id_of(key)
    sent_headers, document = key_server.requests[0]
    assert sent_headers["auth-core-verifier"] == VERIFIER
    assert sent_headers["content-type"] == "application/json"
    assert document == {"key": key, "client_ip": CLIENT}

    key_server.status, key_server.headers, key_server.body = 429, {"Retry-After": "9"}, b'{"error":"too_many_requests"}'
    status, headers, body = post_json(key_server.url, {"key": key}, {"Auth-Core-Verifier": VERIFIER}, 5, 65_536)
    assert (status, headers["retry-after"], body) == (429, "9", b'{"error":"too_many_requests"}')


def test_a_redirect_is_not_followed(key_server):
    with KeyServer() as elsewhere:
        key_server.redirect_to = elsewhere.url

        with pytest.raises(urllib.error.HTTPError):
            post_json(key_server.url, {"key": new_key()}, {"Auth-Core-Verifier": VERIFIER}, 5, 65_536)

        assert elsewhere.requests == []


def test_the_deadline_is_for_the_whole_exchange(key_server):
    key_server.delay = 3.0
    started = time.perf_counter()

    with pytest.raises(TimeoutError):
        post_json(key_server.url, {"key": new_key()}, {"Auth-Core-Verifier": VERIFIER}, 1.0, 65_536)

    assert time.perf_counter() - started < 2.5


def test_an_answer_over_64_kib_is_refused(key_server):
    key_server.body = b'"' + b"a" * 65_536 + b'"'

    with pytest.raises(ValueError, match="too large"):
        post_json(key_server.url, {"key": new_key()}, {"Auth-Core-Verifier": VERIFIER}, 5, 65_536)


@pytest.mark.parametrize("variable", ["HTTP_PROXY", "http_proxy", "ALL_PROXY"])
def test_the_call_ignores_proxy_environment_variables(key_server, monkeypatch, variable):
    for name in ("NO_PROXY", "no_proxy"):
        monkeypatch.delenv(name, raising=False)
    monkeypatch.setenv(variable, "http://127.0.0.1:9")  # a proxy nobody listens at

    status, _, _ = post_json(key_server.url, {"key": new_key()}, {"Auth-Core-Verifier": VERIFIER}, 5, 65_536)

    assert status == 200
```

- [ ] **Step 3: Watch them fail**

```
cd clients/python
python -m pytest -q tests/test_api_keys.py
```

Expected: collection error (`auth_core_fastapi._keys` does not exist).

- [ ] **Step 4: `_jwks.py`: one deadline helper, and `post_json`**

In `clients/python/src/auth_core_fastapi/_jwks.py`:

```python
# old
import threading
import time
import urllib.request
# new
import threading
import time
import urllib.error
import urllib.request
```

```python
# old
def _open(url: str, timeout: float) -> Any:
    """The key set is fetched from the address that was configured, and from nowhere else: no proxy named by the
    environment (HTTP_PROXY and the like, nor the registry on Windows), and no redirect.

    The opener is built for each fetch (a fetch is every few minutes at most), so that the rule is made where the fetch is
    made and not once at import, when the environment may be another one.
    """
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), _NoRedirect)
    return opener.open(url, timeout=timeout)
# new
def _open(target: str | urllib.request.Request, timeout: float) -> Any:
    """The key set is fetched (and an API key checked) at the address that was configured, and nowhere else: no proxy named
    by the environment (HTTP_PROXY and the like, nor the registry on Windows), and no redirect.

    The opener is built for each call, so that the rule is made where the call is made and not once at import, when the
    environment may be another one.
    """
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), _NoRedirect)
    return opener.open(target, timeout=timeout)
```

Replace the body of `fetch_jwks` (keep its docstring as it is) by one call, and put the worker logic it held into
`_within`, right below it:

```python
# old
    outcome: dict[str, Any] = {}
    finished = threading.Event()
    cancelled = threading.Event()

    def work() -> None:
        try:
            outcome["document"] = _download(url, timeout, cancelled)
        except Exception as exc:  # handed to the caller below
            outcome["error"] = exc
        finally:
            finished.set()

    threading.Thread(target=work, name="auth-core-jwks-fetch", daemon=True).start()
    if not finished.wait(timeout):
        cancelled.set()
        raise TimeoutError("the key set was not fetched in time")
    if "error" in outcome:
        raise outcome["error"]
    if "document" not in outcome:  # the worker ended on something that is not an Exception
        raise RuntimeError("the key set fetch ended without an answer")
    return outcome["document"]
# new
    # `_download` is looked up when the worker runs, so that a test can stand in for it.
    return _within(timeout, lambda cancelled: _download(url, timeout, cancelled), "auth-core-jwks-fetch", "the key set fetch")


def _within(timeout: float, work: Callable[[threading.Event], Any], name: str, what: str) -> Any:
    """What `work` returns, run in a worker thread that the caller stops waiting for after `timeout` seconds in all.

    `work` gets an event that is set at the deadline, and looks at it between chunks. `what` names the call in the errors.
    """
    outcome: dict[str, Any] = {}
    finished = threading.Event()
    cancelled = threading.Event()

    def run() -> None:
        try:
            outcome["answer"] = work(cancelled)
        except Exception as exc:  # handed to the caller below
            outcome["error"] = exc
        finally:
            finished.set()

    threading.Thread(target=run, name=name, daemon=True).start()
    if not finished.wait(timeout):
        cancelled.set()
        raise TimeoutError(f"{what} did not end in time")
    if "error" in outcome:
        raise outcome["error"]
    if "answer" not in outcome:  # the worker ended on something that is not an Exception
        raise RuntimeError(f"{what} ended without an answer")
    return outcome["answer"]
```

Append after `_download`:

```python
def post_json(
    url: str, document: dict[str, Any], headers: dict[str, str], timeout: float, max_bytes: int
) -> tuple[int, dict[str, str], bytes]:
    """POST `document` as JSON: the status, the headers (names in lower case) and the body of the answer, whatever its status.

    The rules of the key set fetch: no proxy, no redirect (a 3xx is raised as an `HTTPError`), `timeout` for the whole
    exchange however slowly the server sends, and at most `max_bytes` of body. Used for `POST /auth/keys/verify` (spec 0020),
    whose 401, 429 and 503 are answers of the contract.
    """
    request = urllib.request.Request(
        url,
        data=json.dumps(document).encode(),
        headers={**headers, "Content-Type": "application/json", "Accept": "application/json"},
        method="POST",
    )
    return _within(timeout, lambda cancelled: _exchange(request, timeout, cancelled, max_bytes), "auth-core-key-check", "the key check")


def _exchange(
    request: urllib.request.Request, timeout: float, cancelled: threading.Event, max_bytes: int
) -> tuple[int, dict[str, str], bytes]:
    try:
        response = _open(request, timeout)
        status = response.status
    except urllib.error.HTTPError as error:
        if 300 <= error.code < 400:
            raise  # a redirect is not followed, and is no answer
        response, status = error, error.code  # 4xx and 5xx carry a status, headers and a body like any answer
    with response:
        headers = {name.lower(): value for name, value in response.headers.items()}
        body = bytearray()
        while chunk := response.read1(8192):
            if cancelled.is_set():
                raise TimeoutError("the key check did not end in time")
            body += chunk
            if len(body) > max_bytes:
                raise ValueError("the answer is too large")
    return status, headers, bytes(body)
```

- [ ] **Step 5: `_keys.py`**

`clients/python/src/auth_core_fastapi/_keys.py`:

```python
"""API keys for programs (Auth-Core spec 0020): the key pattern, the answer cache, the refusal limit, and the call to Auth-Core.

Auth-Core checks a key (`POST /auth/keys/verify`). Its answer for an active key is kept for `min(cache_for, 30)` seconds on a
monotonic clock started when the request was sent, under the SHA-256 of the key: the key itself is never a cache key and is
never logged.
"""

import hashlib
import ipaddress
import json
import logging
import math
import re
import threading
import time
from collections import OrderedDict, deque
from collections.abc import Callable, Mapping
from dataclasses import dataclass
from datetime import datetime, timezone
from typing import Any

from ._jwks import post_json

log = logging.getLogger(__name__)

KEY_PREFIX = "authcore_"
KEY_PATTERN = re.compile(r"authcore_([a-z0-9]{16})_[A-Za-z0-9]{43}")
CACHE_SECONDS = 30  # an answer is used no longer than this, whatever its `cache_for` says
MAX_ENTRIES = 10_000  # answers held, and clients counted
REFUSALS_PER_MINUTE = 10  # Auth-Core's default for Auth:ApiKeys:RefusalsPerMinute
WINDOW_SECONDS = 60.0
TIMEOUT_SECONDS = 5.0  # for the whole exchange with Auth-Core
MAX_ANSWER_BYTES = 65_536
MAX_RETRY_AFTER_SECONDS = 60  # Auth-Core's windows are a minute long: a longer Retry-After is not believed
VERIFIER_HEADER = "Auth-Core-Verifier"
_ATTEMPTS = 3  # a request that waited on another client's limited call tries again, this many times in all

_EXPIRES_AT = re.compile(r"[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z")
_RETRY_AFTER = re.compile(r"[0-9]{1,9}")

Address = ipaddress.IPv4Address | ipaddress.IPv6Address


class KeyRefused(Exception):
    """Not an active key: the 401 of an invalid token. `reason` is a fixed word, never a value."""

    def __init__(self, reason: str) -> None:
        super().__init__(reason)
        self.reason = reason


class KeyLimited(Exception):
    """This client may not have a key checked now: a 429 with `Retry-After: retry_after`."""

    def __init__(self, retry_after: int) -> None:
        super().__init__(retry_after)
        self.retry_after = retry_after


class KeyCheckUnavailable(Exception):
    """The key could not be checked: a 503. `reason` is a fixed word, never a value."""

    def __init__(self, reason: str) -> None:
        super().__init__(reason)
        self.reason = reason


@dataclass(frozen=True, slots=True)
class KeyAnswer:
    """Auth-Core's answer for an active key."""

    key_id: str
    org_id: str
    permissions: tuple[str, ...]
    expires_at: datetime  # aware, UTC
    cache_for: int


def read_answer(key_id: str, status: int, headers: Mapping[str, str], body: bytes) -> KeyAnswer:
    """Auth-Core's answer, as the contract has it. `headers` has its names in lower case.

    Raises `KeyRefused` for `active: false`, `KeyLimited` for a 429 and `KeyCheckUnavailable` for anything else that is not
    the answer for an active key: a wrong verifier secret, a 503, any other status, or a body outside the contract.
    """
    if status == 429:
        retry_after = headers.get("retry-after", "")
        if not _RETRY_AFTER.fullmatch(retry_after):
            raise _contract(status)
        raise KeyLimited(min(max(int(retry_after), 1), MAX_RETRY_AFTER_SECONDS))
    if status == 401 and _error_of(body) == "invalid_verifier":
        log.error("Auth-Core refused the verifier secret: key_verifier_secret must equal Auth:ApiKeys:VerifierSecret of Auth-Core")
        raise KeyCheckUnavailable("invalid_verifier")
    if status == 503:
        log.error("Auth-Core cannot check API keys (503): set Auth:ApiKeys:VerifierSecret on Auth-Core")
        raise KeyCheckUnavailable("unavailable")
    if status != 200:
        raise _contract(status)

    document = _json(body)
    active = document.get("active") if isinstance(document, dict) else None
    if active is False:
        raise KeyRefused("inactive")
    if active is not True:
        raise _contract(status)
    answer_id = document.get("key_id")
    org_id = document.get("org_id")
    permissions = document.get("permissions")
    expires_at = document.get("expires_at")
    cache_for = document.get("cache_for")
    if answer_id != key_id or not (isinstance(org_id, str) and org_id):
        raise _contract(status)
    if not (isinstance(permissions, list) and all(isinstance(name, str) for name in permissions)):
        raise _contract(status)
    if isinstance(cache_for, bool) or not isinstance(cache_for, int) or cache_for < 1:
        raise _contract(status)
    if not (isinstance(expires_at, str) and _EXPIRES_AT.fullmatch(expires_at)):
        raise _contract(status)
    try:
        expires = datetime.strptime(expires_at, "%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=timezone.utc)
    except ValueError:  # a date that does not exist
        raise _contract(status) from None
    return KeyAnswer(key_id, org_id, tuple(permissions), expires, cache_for)


def _contract(status: int) -> KeyCheckUnavailable:
    log.warning("the key check got an answer outside the contract (status %d)", status)
    return KeyCheckUnavailable("contract")


def _json(body: bytes) -> Any:
    try:
        return json.loads(body)
    except (ValueError, RecursionError):
        return None


def _error_of(body: bytes) -> Any:
    document = _json(body)
    return document.get("error") if isinstance(document, dict) else None


def client_address(host: str | None) -> Address | None:
    """The request's client address as Auth-Core normalises it: the zone dropped, an IPv4-mapped IPv6 address as its IPv4
    address. None when the server gave no address, or a text that is not one (Starlette's test client says "testclient")."""
    if not host:
        return None
    try:
        address = ipaddress.ip_address(host.split("%", 1)[0])
    except ValueError:
        return None
    if isinstance(address, ipaddress.IPv6Address) and address.ipv4_mapped is not None:
        return address.ipv4_mapped
    return address


def partition_of(address: Address) -> str:
    """An IPv4 address as it is; an IPv6 address by its /64 network, as Auth-Core counts it."""
    if isinstance(address, ipaddress.IPv6Address):
        return str(ipaddress.IPv6Network((address, 64), strict=False))
    return str(address)


def _whole_seconds(remaining: float) -> int:
    return max(1, math.ceil(remaining))


class KeyCache:
    """Answers for active keys by the SHA-256 of the key, each until its own time on `clock` (a monotonic clock).

    At most `max_entries`; the oldest goes first. An answer past its time is never given, whatever else happens.
    """

    def __init__(self, max_entries: int = MAX_ENTRIES, clock: Callable[[], float] = time.monotonic) -> None:
        if isinstance(max_entries, bool) or not isinstance(max_entries, int) or max_entries < 1:
            raise ValueError("max_entries must be a whole number of at least 1")
        self.clock = clock
        self._max_entries = max_entries
        self._entries: OrderedDict[bytes, tuple[KeyAnswer, float]] = OrderedDict()
        self._lock = threading.Lock()

    def __len__(self) -> int:
        with self._lock:
            return len(self._entries)

    def get(self, digest: bytes) -> KeyAnswer | None:
        now = self.clock()
        with self._lock:
            entry = self._entries.get(digest)
            if entry is None:
                return None
            answer, until = entry
            if now >= until:
                del self._entries[digest]
                return None
            return answer

    def put(self, digest: bytes, answer: KeyAnswer, until: float) -> None:
        with self._lock:
            self._entries[digest] = (answer, until)
            self._entries.move_to_end(digest)
            while len(self._entries) > self._max_entries:
                self._entries.popitem(last=False)

    def digests(self) -> list[bytes]:
        """What the cache is keyed by, oldest first: hashes, never keys."""
        with self._lock:
            return list(self._entries)


class ClientLimits:
    """The package's own refusal limit, per client partition: at most `per_minute` refusals in any 60 seconds, and a client
    that Auth-Core answered 429 waits for its Retry-After. A slot is taken for each call and given back unless the answer was
    a refusal. At most `max_entries` clients are counted in each table; the one used longest ago goes first."""

    def __init__(self, per_minute: int, clock: Callable[[], float], max_entries: int = MAX_ENTRIES) -> None:
        self._per_minute = per_minute
        self._clock = clock
        self._max_entries = max_entries
        self._slots: OrderedDict[str, deque[float]] = OrderedDict()
        self._blocked: OrderedDict[str, float] = OrderedDict()
        self._lock = threading.Lock()

    def check(self, partition: str) -> None:
        """Raises `KeyLimited` when this client may not have a key checked now."""
        now = self._clock()
        with self._lock:
            self._refuse_if_limited(partition, now)

    def take(self, partition: str) -> float:
        """A slot for one call, or `KeyLimited`. The slot's time is returned, for `give_back`."""
        now = self._clock()
        with self._lock:
            slots = self._refuse_if_limited(partition, now)
            if slots is None:
                slots = self._slots[partition] = deque()
            self._slots.move_to_end(partition)
            self._trim(self._slots)
            slots.append(now)
            return now

    def give_back(self, partition: str, taken_at: float) -> None:
        with self._lock:
            slots = self._slots.get(partition)
            if slots is not None and taken_at in slots:
                slots.remove(taken_at)

    def block(self, partition: str, seconds: int) -> None:
        with self._lock:
            self._blocked[partition] = self._clock() + seconds
            self._blocked.move_to_end(partition)
            self._trim(self._blocked)

    def _refuse_if_limited(self, partition: str, now: float) -> deque[float] | None:  # called with `_lock` held
        until = self._blocked.get(partition)
        if until is not None:
            if now < until:
                raise KeyLimited(_whole_seconds(until - now))
            del self._blocked[partition]
        slots = self._slots.get(partition)
        if slots is not None:
            while slots and now - slots[0] >= WINDOW_SECONDS:
                slots.popleft()
            if len(slots) >= self._per_minute:
                raise KeyLimited(_whole_seconds(slots[0] + WINDOW_SECONDS - now))
        return slots

    def _trim(self, table: OrderedDict) -> None:  # called with `_lock` held
        while len(table) > self._max_entries:
            table.popitem(last=False)


class _Flight:
    """One call to Auth-Core for one key hash; requests that miss the same key meanwhile wait for its outcome."""

    __slots__ = ("done", "outcome")

    def __init__(self) -> None:
        self.done = threading.Event()
        self.outcome: KeyAnswer | Exception | None = None


class KeyVerifier:
    """Checks keys with Auth-Core through the cache and the refusal limit, one call per key hash at a time."""

    def __init__(
        self,
        url: str,
        secret: str,
        cache: KeyCache,
        refusals_per_minute: int = REFUSALS_PER_MINUTE,
        call: Callable[..., tuple[int, Mapping[str, str], bytes]] = post_json,
    ) -> None:
        self._url = url
        self._headers = {VERIFIER_HEADER: secret}
        self._cache = cache
        self._clock = cache.clock
        self._limits = ClientLimits(refusals_per_minute, cache.clock)
        self._call = call
        self._lock = threading.Lock()
        self._flights: dict[bytes, _Flight] = {}

    def __repr__(self) -> str:
        return f"KeyVerifier({self._url!r})"  # never the secret

    def verify(self, key: str, host: str | None) -> KeyAnswer:
        """The answer for an active key. Raises `KeyRefused` (401), `KeyLimited` (429) or `KeyCheckUnavailable` (503)."""
        match = KEY_PATTERN.fullmatch(key)
        if match is None:
            raise KeyRefused("malformed")
        address = client_address(host)
        if address is None:
            # The refusal limit could not tell such clients apart: the key is not checked at all.
            raise KeyCheckUnavailable("no_client_address")
        partition = partition_of(address)
        self._limits.check(partition)
        digest = hashlib.sha256(key.encode("ascii")).digest()
        for _ in range(_ATTEMPTS):
            cached = self._cache.get(digest)
            if cached is not None:
                return cached
            with self._lock:
                flight = self._flights.get(digest)
                leads = flight is None
                if flight is None:
                    flight = self._flights[digest] = _Flight()
            if leads:
                return self._lead(flight, digest, key, match.group(1), str(address), partition)
            if not flight.done.wait(TIMEOUT_SECONDS + 1):
                raise KeyCheckUnavailable("timeout")
            outcome = flight.outcome
            if isinstance(outcome, KeyAnswer):
                return outcome
            if isinstance(outcome, KeyRefused):
                raise KeyRefused(outcome.reason)
            if not isinstance(outcome, KeyLimited):
                raise KeyCheckUnavailable("unavailable")
            # That call's client was over its limit, not this one: try again, with a call of this request's own if need be.
        raise KeyCheckUnavailable("busy")

    def _lead(self, flight: _Flight, digest: bytes, key: str, key_id: str, client_ip: str, partition: str) -> KeyAnswer:
        try:
            answer = self._check(digest, key, key_id, client_ip, partition)
        except Exception as exc:
            flight.outcome = exc
            raise
        else:
            flight.outcome = answer
            return answer
        finally:
            with self._lock:
                del self._flights[digest]
            flight.done.set()

    def _check(self, digest: bytes, key: str, key_id: str, client_ip: str, partition: str) -> KeyAnswer:
        taken_at = self._limits.take(partition)  # KeyLimited: no call
        refused = False
        try:
            sent_at = self._clock()  # the answer's time counts from here, not from when it comes
            try:
                status, headers, body = self._call(
                    self._url, {"key": key, "client_ip": client_ip}, self._headers, TIMEOUT_SECONDS, MAX_ANSWER_BYTES
                )
            except Exception as exc:  # a timeout, a refused connection, a redirect, an answer too large
                log.warning("the key check failed (%s)", type(exc).__name__)
                raise KeyCheckUnavailable("call") from None
            try:
                answer = read_answer(key_id, status, headers, body)
            except KeyRefused:
                refused = True
                raise
            except KeyLimited as limited:
                self._limits.block(partition, limited.retry_after)
                raise
            self._cache.put(digest, answer, sent_at + min(answer.cache_for, CACHE_SECONDS))
            return answer
        finally:
            if not refused:
                self._limits.give_back(partition, taken_at)
```

- [ ] **Step 6: Run**

```
cd clients/python
python -m pytest -q tests/test_api_keys.py
python -m pytest -q
```

Expected: the new file green; the whole package green (223 passed and 1 skipped before this task, plus the new
tests). `test_jwks_cache.py` must stay green unchanged: its worker test patches `_download`, which the lambda in
`fetch_jwks` looks up at run time, and matches `"without an answer"`, which `_within` keeps.

Teeth (make each change once, see red, undo):
- Count from the answer instead of the request (`sent_at` read after `self._call`):
  `test_the_time_counts_from_when_the_request_was_sent` makes one call where it wants two.
- Drop `min(..., CACHE_SECONDS)`: `test_an_answer_is_kept_for_its_cache_for_and_never_longer_than_30_seconds[3600-30]`.
- Remove the flight table (every miss calls): `test_concurrent_misses_for_one_key_make_one_call` sees 20 calls.
- Give the leader's `KeyLimited` to the followers: `test_a_request_waiting_on_a_call_that_was_limited_makes_its_own`.
- Give the slot back on a refusal too: `test_the_eleventh_refusal_from_one_client_is_a_429_without_a_call` calls an 11th
  time.
- Move `self._limits.check(partition)` after the cache lookup:
  `test_a_429_of_auth_core_is_passed_on_and_remembered_for_that_client_until_its_retry_after` gets the cached answer.
- Use the key as the cache key: `test_the_cache_is_keyed_by_the_hash_of_the_key_and_holds_no_key`.
- Drop the `answer_id != key_id` check: `test_an_answer_outside_the_contract_is_unavailable[...fedcba9876543210...]`.

- [ ] **Step 7: Hand back** uncommitted, with the unicode scan of the five files. Proposed subject:
  `feat(python): API key check with cache, single flight and refusal limit`

### Task 10: Python `AuthCore` integration

**Files**
- Modify: `clients/python/src/auth_core_fastapi/_core.py`, `_principal.py`, `_errors.py`, `__init__.py`
- Test: `clients/python/tests/test_api_keys_core.py`, `clients/python/tests/test_api_keys_logging.py`

**Interfaces this task fixes for later tasks**
- `AuthCore(issuer, audience, jwks_url=None, *, jwks_cache=None, key_verify_url=None, key_verifier_secret=None,
  key_cache=None, key_refusals_per_minute=10)`.
- `auth.require_permission(name, allow_keys=False)`, `auth.current_caller`; `auth.current_user` stays people only.
- `Principal.kind` (`"person"` or `"key"`), `.key_id`, `.expires_at`, `.is_key`; `AuthError(status, error, headers)`.
- `auth_core_fastapi.KeyCache` is exported (a test injects one with its own clock).

**Rules** (spec 0020, Python package):
- Keys are accepted only when `key_verifier_secret` is given. An empty one means "not given"; a `key_verify_url` or a
  `key_cache` without it is a `ValueError`; a secret that is not printable ASCII without spaces is a `ValueError` that
  names the setting, never the value (D38). `key_verify_url` defaults to `issuer.rstrip("/") + "/keys/verify"`.
- The three new `Principal` fields are keyword-only and come before `org_kind` in the class body, so the positional order
  stays `sub, org_id, roles, permissions, org_kind` and `test_org_kind_is_the_last_field_and_defaults_to_organization`
  stays green unchanged (D37).
- `current_user` refuses a bearer value that starts with `authcore_` (reason `api_key`, a 401, no call). Before this
  task such a value was already a 401 (`not_a_jws`); the explicit check makes the reason clear and keeps Auth-Core out.
- `current_caller`: a bearer value that starts with `authcore_` goes to the key check when keys are configured, and is a
  401 otherwise; anything else is a person's token, checked as today.
- `__version__` stays `0.1.1` (D39): `test_metadata.py` pins it with the guide's and the sample's install lines; the
  release bumps all of them with the tag.

- [ ] **Step 1: Write the failing tests**

`clients/python/tests/test_api_keys_core.py`:

```python
"""API keys through the dependencies (spec 0020, criteria 15, 18, 22 and 23), against a verification endpoint on 127.0.0.1."""

import pytest
from fastapi import Depends, FastAPI
from fastapi.testclient import TestClient

from auth_core_fastapi import AuthCore, AuthError, JwksCache, KeyCache, Principal
from helpers import (
    AUDIENCE,
    ISSUER,
    JWKS_URL,
    ORG_B,
    VERIFIER,
    assert_unauthorized,
    assert_unavailable,
    bearer,
    closed_port_url,
    key_id_of,
    new_key,
    with_changed_signature,
)

CLIENT = ("203.0.113.5", 50000)
OTHER_CLIENT = ("203.0.113.6", 50000)


def build_key_app(auth: AuthCore) -> FastAPI:
    app = FastAPI()
    auth.install(app)

    def view(user: Principal) -> dict:
        return {
            "sub": user.sub, "org_id": user.org_id, "roles": list(user.roles), "permissions": sorted(user.permissions),
            "org_kind": user.org_kind, "kind": user.kind, "is_key": user.is_key, "key_id": user.key_id,
            "expires_at": user.expires_at.isoformat() if user.expires_at else None,
        }

    @app.get("/me")
    def me(user: Principal = Depends(auth.current_user)):
        return view(user)

    @app.get("/caller")
    def caller(user: Principal = Depends(auth.current_caller)):
        return view(user)

    @app.get("/read")
    def read(user: Principal = Depends(auth.require_permission("notes:read", allow_keys=True))):
        return view(user)

    @app.post("/write")
    def write(user: Principal = Depends(auth.require_permission("notes:write"))):
        return view(user)

    return app


def keyed_auth(jwks, clock, url: str, **options) -> AuthCore:
    return AuthCore(
        ISSUER, AUDIENCE, JWKS_URL, jwks_cache=JwksCache(JWKS_URL, clock=clock, fetch=jwks),
        key_verify_url=url, key_verifier_secret=VERIFIER, key_cache=KeyCache(clock=clock), **options,
    )


@pytest.fixture
def key_auth(jwks, clock, key_server) -> AuthCore:
    return keyed_auth(jwks, clock, key_server.url)


@pytest.fixture
def key_client(key_auth) -> TestClient:
    return TestClient(build_key_app(key_auth), client=CLIENT)


# --- an active key ------------------------------------------------------------------------------------------------------------


def test_a_key_on_an_allow_keys_route_gives_the_key_s_principal(key_client, key_server):  # criterion 22
    key = new_key()

    for path in ("/read", "/caller"):
        response = key_client.get(path, headers=bearer(key))
        assert response.status_code == 200
        assert response.json() == {
            "sub": key_id_of(key), "org_id": "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa", "roles": [], "permissions": ["notes:read"],
            "org_kind": "organization", "kind": "key", "is_key": True, "key_id": key_id_of(key),
            "expires_at": "2099-01-01T00:00:00+00:00",
        }

    headers, document = key_server.requests[0]
    assert headers["auth-core-verifier"] == VERIFIER
    assert document == {"key": key, "client_ip": "203.0.113.5"}
    assert len(key_server.requests) == 1  # the second route was answered from the cache


def test_the_principal_carries_the_company_of_the_answer_only(key_client, key_server):  # criterion 18
    key_server.org_id = ORG_B

    response = key_client.get("/read", headers=bearer(new_key()))

    assert response.json()["org_id"] == ORG_B


def test_a_missing_permission_is_403(key_client, key_server):  # criterion 22
    key_server.permissions = ["notes:write"]

    response = key_client.get("/read", headers=bearer(new_key()))

    assert response.status_code == 403
    assert response.json() == {"error": "forbidden"}


def test_one_call_per_key_per_cache_for(key_client, key_server, clock):  # criterion 23
    key = new_key()
    for _ in range(3):
        assert key_client.get("/read", headers=bearer(key)).status_code == 200
    assert len(key_server.requests) == 1

    clock.advance(30)
    assert key_client.get("/read", headers=bearer(key)).status_code == 200
    assert len(key_server.requests) == 2


# --- where a key is not accepted ------------------------------------------------------------------------------------------------


def test_a_key_on_current_user_or_a_route_without_allow_keys_is_401_without_a_call(key_client, key_server):  # criterion 22
    key = new_key()

    assert_unauthorized(key_client.get("/me", headers=bearer(key)))
    assert_unauthorized(key_client.post("/write", headers=bearer(key)))

    assert key_server.requests == []


def test_a_key_is_401_without_a_call_when_keys_are_not_configured(jwks, clock, key_server):  # criterion 22
    auth = AuthCore(ISSUER, AUDIENCE, JWKS_URL, jwks_cache=JwksCache(JWKS_URL, clock=clock, fetch=jwks))
    client = TestClient(build_key_app(auth), client=CLIENT)

    for path in ("/read", "/caller", "/me"):
        assert_unauthorized(client.get(path, headers=bearer(new_key())))

    assert key_server.requests == []


@pytest.mark.parametrize("name", ["access_token", "key"])
def test_a_key_in_the_query_string_is_401(key_client, key_server, name):  # criterion 15
    assert_unauthorized(key_client.get("/read", params={name: new_key()}))
    assert key_server.requests == []


def test_a_malformed_key_is_401_without_a_call(key_client, key_server):  # criterion 22
    key = new_key()
    for text in (key[:-1], key + "x", "authcore_x", key[:9] + key[9:25].upper() + key[25:] + "Z"):
        assert_unauthorized(key_client.get("/read", headers=bearer(text)))

    assert key_server.requests == []


def test_a_key_on_a_request_without_a_client_address_is_503_without_a_call(key_auth, key_server, key1):  # criterion 23
    client = TestClient(build_key_app(key_auth))  # Starlette's test client gives "testclient" as the address: no address

    assert_unavailable(client.get("/read", headers=bearer(new_key())))
    assert key_server.requests == []
    assert client.get("/read", headers=bearer(key1.token())).status_code == 200  # a person's token is not affected


# --- what Auth-Core answers -----------------------------------------------------------------------------------------------------


def test_an_inactive_key_is_the_401_of_an_invalid_token(key_client, key_server, key1):  # criterion 22
    key_server.active = False

    refused = key_client.get("/read", headers=bearer(new_key()))
    invalid = key_client.get("/read", headers=bearer(with_changed_signature(key1.token())))

    assert_unauthorized(refused)
    assert (refused.status_code, refused.content, dict(refused.headers)) == (invalid.status_code, invalid.content, dict(invalid.headers))


def test_a_429_of_auth_core_is_passed_on_with_its_retry_after(key_client, key_server):  # criterion 22
    key_server.status, key_server.headers = 429, {"Retry-After": "17"}
    key_server.body = b'{"error":"too_many_requests","retry_after_seconds":17}'

    response = key_client.get("/read", headers=bearer(new_key()))

    assert response.status_code == 429
    assert response.json() == {"error": "too_many_requests"}
    assert response.headers["retry-after"] == "17"
    assert response.headers["cache-control"] == "no-store"


def test_the_package_s_own_limit_answers_429_without_a_call(key_auth, key_client, key_server):  # criterion 23
    key_server.active = False
    for _ in range(10):
        assert_unauthorized(key_client.get("/read", headers=bearer(new_key())))

    response = key_client.get("/read", headers=bearer(new_key()))

    assert response.status_code == 429
    assert response.json() == {"error": "too_many_requests"}
    assert response.headers["retry-after"].isdigit()
    assert len(key_server.requests) == 10
    other = TestClient(build_key_app(key_auth), client=OTHER_CLIENT)
    assert_unauthorized(other.get("/read", headers=bearer(new_key())))  # another client is still checked
    assert len(key_server.requests) == 11


@pytest.mark.parametrize("status, body", [
    (401, b'{"error":"invalid_verifier"}'),
    (503, b'{"error":"api_keys_unavailable"}'),
    (200, b'{"active":"yes"}'),
    (404, b'{"error":"not_found"}'),
    (500, b""),
])
def test_a_wrong_verifier_a_503_or_an_answer_outside_the_contract_is_503(key_client, key_server, status, body):  # criterion 22
    key_server.status, key_server.body = status, body

    assert_unavailable(key_client.get("/read", headers=bearer(new_key())))


def test_auth_core_down_is_503(jwks, clock):  # criterion 22
    client = TestClient(build_key_app(keyed_auth(jwks, clock, closed_port_url())), client=CLIENT)

    assert_unavailable(client.get("/read", headers=bearer(new_key())))


def test_a_jwt_still_works_on_every_route(key_client, key_server, key1):  # criterion 22
    token = key1.token()

    for method, path in (("GET", "/me"), ("GET", "/caller"), ("GET", "/read"), ("POST", "/write")):
        response = key_client.request(method, path, headers=bearer(token))
        assert response.status_code == 200
        assert response.json()["kind"] == "person"
        assert response.json()["is_key"] is False
        assert response.json()["key_id"] is None
        assert response.json()["expires_at"] is None

    assert key_server.requests == []


# --- construction -----------------------------------------------------------------------------------------------------------------


def test_the_default_verify_url_is_the_issuer_plus_keys_verify():
    assert AuthCore("https://app.example.com/auth", "x", key_verifier_secret=VERIFIER)._key_verifier._url == "https://app.example.com/auth/keys/verify"
    assert AuthCore("https://app.example.com/auth/", "x", key_verifier_secret=VERIFIER)._key_verifier._url == "https://app.example.com/auth/keys/verify"
    assert AuthCore("https://app.example.com/auth", "x", key_verify_url="http://auth:8080/auth/keys/verify", key_verifier_secret=VERIFIER)._key_verifier._url == "http://auth:8080/auth/keys/verify"


def test_without_a_secret_keys_are_off():
    assert AuthCore(ISSUER, AUDIENCE)._key_verifier is None
    assert AuthCore(ISSUER, AUDIENCE, key_verifier_secret="")._key_verifier is None


@pytest.mark.parametrize("options", [
    {"key_verify_url": "http://auth:8080/auth/keys/verify"},
    {"key_verify_url": "http://auth:8080/auth/keys/verify", "key_verifier_secret": ""},
    {"key_cache": KeyCache()},
])
def test_key_settings_without_the_secret_are_refused(options):
    with pytest.raises(ValueError):
        AuthCore(ISSUER, AUDIENCE, **options)


@pytest.mark.parametrize("secret", ["with a space in it and long enough", "line" + chr(10) + "break", chr(0xE9) * 40, 12345])
def test_a_secret_that_cannot_be_a_header_is_refused_and_not_echoed(secret):
    with pytest.raises(ValueError) as error:
        AuthCore(ISSUER, AUDIENCE, key_verifier_secret=secret)

    assert str(secret) not in str(error.value)


@pytest.mark.parametrize("url", ["file:///etc/passwd", "ftp://example.com/verify", "keys/verify"])
def test_a_verify_url_that_is_not_http_is_refused(url):
    with pytest.raises(ValueError):
        AuthCore(ISSUER, AUDIENCE, key_verify_url=url, key_verifier_secret=VERIFIER)


@pytest.mark.parametrize("value", [0, -1, 1.5, True, "10"])
def test_the_refusals_per_minute_must_be_a_whole_number_of_at_least_one(value):
    with pytest.raises(ValueError):
        AuthCore(ISSUER, AUDIENCE, key_verifier_secret=VERIFIER, key_refusals_per_minute=value)


def test_creating_the_object_with_keys_makes_no_network_call(monkeypatch):
    def no_network(*args, **kwargs):
        raise AssertionError("the network was used")

    monkeypatch.setattr("urllib.request.urlopen", no_network)
    monkeypatch.setattr("socket.socket.connect", no_network)
    monkeypatch.setattr("socket.getaddrinfo", no_network)

    AuthCore(ISSUER, AUDIENCE, key_verify_url="http://auth:8080/auth/keys/verify", key_verifier_secret=VERIFIER)


def test_an_auth_error_carries_extra_headers():
    limited = AuthError(429, "too_many_requests", headers={"Retry-After": "5"})
    refused = AuthError(401)

    assert limited.headers == {"Cache-Control": "no-store", "Retry-After": "5"}
    assert refused.headers == {"Cache-Control": "no-store", "WWW-Authenticate": "Bearer"}
```

`clients/python/tests/test_api_keys_logging.py`:

```python
"""Criterion 21, the package's part: no key, no secret part, no key hash and no verifier secret in the logs, at any level."""

import hashlib
import logging

from fastapi.testclient import TestClient

from auth_core_fastapi import AuthCore, JwksCache, KeyCache
from helpers import AUDIENCE, ISSUER, JWKS_URL, VERIFIER, bearer, closed_port_url, new_key
from test_api_keys_core import CLIENT, build_key_app


def _everything_logged(caplog) -> str:
    return "\n".join(
        " ".join([record.name, record.getMessage(), str(record.args), str(record.exc_info), str(record.exc_text)])
        for record in caplog.records
    )


def _client(jwks, clock, url: str) -> TestClient:
    auth = AuthCore(
        ISSUER, AUDIENCE, JWKS_URL, jwks_cache=JwksCache(JWKS_URL, clock=clock, fetch=jwks),
        key_verify_url=url, key_verifier_secret=VERIFIER, key_cache=KeyCache(clock=clock),
    )
    return TestClient(build_key_app(auth), client=CLIENT)


def test_no_key_and_no_verifier_secret_is_logged_at_any_level(jwks, clock, key_server, caplog):  # criterion 21
    caplog.set_level(logging.DEBUG)
    client = _client(jwks, clock, key_server.url)
    keys = []

    def send(path: str = "/read", method: str = "GET") -> None:
        key = new_key()
        keys.append(key)
        client.request(method, path, headers=bearer(key))

    send()                                        # active
    send("/me")                                   # a key where people only are taken
    send("/write", "POST")                        # a route without allow_keys
    key_server.permissions = ["other"]
    send()                                        # 403
    key_server.active = False
    for _ in range(11):
        send()                                    # refused, then the package's own 429
    clock.advance(60)
    key_server.active = True
    key_server.status, key_server.headers, key_server.body = 429, {"Retry-After": "5"}, b'{"error":"too_many_requests"}'
    send()                                        # Auth-Core's 429
    clock.advance(5)
    key_server.status, key_server.headers, key_server.body = 401, {}, b'{"error":"invalid_verifier"}'
    send()                                        # wrong verifier secret
    key_server.status, key_server.body = 503, b'{"error":"api_keys_unavailable"}'
    send()                                        # not configured on Auth-Core
    key_server.status, key_server.body = 200, b'{"active":"yes"}'
    send()                                        # outside the contract
    client.get("/read", headers=bearer(keys[0][:-1]))  # malformed
    _client(jwks, clock, closed_port_url()).get("/read", headers=bearer(keys[0]))  # Auth-Core down

    logged = _everything_logged(caplog)

    assert logged  # the flows above did log: the search below looks at something
    for key in keys:
        assert key not in logged
        assert key[26:] not in logged  # the secret part on its own
        assert hashlib.sha256(key.encode()).hexdigest() not in logged
    assert VERIFIER not in logged
    assert "authcore_" not in logged


def test_a_wrong_verifier_and_a_503_log_an_error_naming_the_setting(jwks, clock, key_server, caplog):  # criterion 22
    caplog.set_level(logging.INFO, logger="auth_core_fastapi")
    client = _client(jwks, clock, key_server.url)

    key_server.status, key_server.body = 401, b'{"error":"invalid_verifier"}'
    client.get("/read", headers=bearer(new_key()))
    key_server.status, key_server.body = 503, b'{"error":"api_keys_unavailable"}'
    client.get("/read", headers=bearer(new_key()))

    errors = [record.getMessage() for record in caplog.records if record.levelno == logging.ERROR]
    assert len(errors) == 2
    assert "key_verifier_secret" in errors[0]
    assert "Auth:ApiKeys:VerifierSecret" in errors[1]


def test_a_refused_key_is_logged_at_debug_by_reason_only(jwks, clock, key_server, caplog):  # criterion 21
    caplog.set_level(logging.DEBUG, logger="auth_core_fastapi")
    client = _client(jwks, clock, key_server.url)
    key_server.active = False

    client.get("/read", headers=bearer(new_key()))
    client.get("/read", headers=bearer(new_key()[:-1]))
    client.get("/me", headers=bearer(new_key()))

    messages = [(record.levelno, record.getMessage()) for record in caplog.records if record.name.startswith("auth_core")]
    assert (logging.DEBUG, "api key refused: inactive") in messages
    assert (logging.DEBUG, "api key refused: malformed") in messages
    assert (logging.DEBUG, "token rejected: api_key") in messages
    assert all(level == logging.DEBUG for level, _ in messages)
```

- [ ] **Step 2: Watch them fail**

```
cd clients/python
python -m pytest -q tests/test_api_keys_core.py tests/test_api_keys_logging.py
```

Expected: import errors (`KeyCache` is not exported; `AuthCore` takes no key arguments).

- [ ] **Step 3: Implement**

`clients/python/src/auth_core_fastapi/_principal.py`, whole file:

```python
from dataclasses import dataclass, field
from datetime import datetime


@dataclass(frozen=True, slots=True)
class Principal:
    """The caller of a request: who, in which space, with what rights.

    `org_kind` is "organization" for a member of a company and "personal" for a private account, whose space nobody else can join
    (Auth-Core spec 0010). A token of an Auth-Core before that has no such claim, and is a company member's.

    `kind` is "person" for an access token and "key" for an API key of a program (spec 0020). For a key, `sub` and `key_id` are
    the key id, `org_id` is its company, `roles` is empty, `permissions` are those Auth-Core granted it, and `expires_at` is
    when it stops working (aware, UTC). The three are keyword-only, so that code that builds a `Principal` by position keeps
    working: the positional order stays sub, org_id, roles, permissions, org_kind.
    """

    sub: str
    org_id: str
    roles: tuple[str, ...]
    permissions: frozenset[str]
    kind: str = field(default="person", kw_only=True)
    key_id: str | None = field(default=None, kw_only=True)
    expires_at: datetime | None = field(default=None, kw_only=True)
    org_kind: str = "organization"

    @property
    def is_key(self) -> bool:
        return self.kind == "key"
```

`clients/python/src/auth_core_fastapi/_errors.py`:

```python
# old
class AuthError(HTTPException):
    """What the dependencies raise: 401, 403 or 503.

    `AuthCore.install(app)` turns it into the responses of the contract (an empty 401, or `{"error": ...}`).
    Without `install` the status code and the headers are still right, and FastAPI's own body is sent.
    """

    def __init__(self, status_code: int, error: str | None = None) -> None:
        headers = {"Cache-Control": "no-store"}
        if status_code == 401:
            headers["WWW-Authenticate"] = "Bearer"
        super().__init__(status_code=status_code, detail=error, headers=headers)
        self.error = error
# new
class AuthError(HTTPException):
    """What the dependencies raise: 401, 403, 429 (an API key, spec 0020) or 503.

    `AuthCore.install(app)` turns it into the responses of the contract (an empty 401, or `{"error": ...}`).
    Without `install` the status code and the headers are still right, and FastAPI's own body is sent.
    `headers` adds to the fixed ones (a 429 carries `Retry-After`).
    """

    def __init__(self, status_code: int, error: str | None = None, headers: dict[str, str] | None = None) -> None:
        merged = {"Cache-Control": "no-store"}
        if status_code == 401:
            merged["WWW-Authenticate"] = "Bearer"
        merged.update(headers or {})
        super().__init__(status_code=status_code, detail=error, headers=merged)
        self.error = error
```

`clients/python/src/auth_core_fastapi/__init__.py`, whole file:

```python
"""Auth-Core access tokens in a FastAPI backend, and API keys of programs (spec 0020).

    auth = AuthCore(issuer=..., audience=..., jwks_url=...)
    auth.install(app)

    @app.post("/api/notes")
    def add(user: Principal = Depends(auth.require_permission("notes:write"))): ...

    # API keys too: AuthCore(..., key_verify_url=..., key_verifier_secret=...) and
    # Depends(auth.require_permission("notes:read", allow_keys=True))
"""

from ._core import AuthCore
from ._errors import AuthError
from ._jwks import JwksCache
from ._keys import KeyCache
from ._principal import Principal

__version__ = "0.1.1"

__all__ = ["AuthCore", "AuthError", "JwksCache", "KeyCache", "Principal", "__version__"]
```

`clients/python/src/auth_core_fastapi/_core.py`, whole file:

```python
import logging
import re
from collections.abc import Callable
from urllib.parse import urlsplit

from fastapi import Depends, FastAPI, Request

from ._errors import AuthError, handle_auth_error
from ._jwks import JwksCache, KeysUnavailable, KeyUnknown
from ._keys import KEY_PREFIX, REFUSALS_PER_MINUTE, KeyCache, KeyCheckUnavailable, KeyLimited, KeyRefused, KeyVerifier
from ._principal import Principal
from ._verify import TokenRejected, bearer_token, verify_token

log = logging.getLogger(__name__)

_HEADER_VALUE = re.compile(r"[!-~]+")  # printable ASCII without spaces: what Auth-Core takes as a verifier secret


class AuthCore:
    """One per product, created at startup. Creating it makes no network call.

    `issuer` must equal the `iss` of the tokens, `audience` their `aud`. `jwks_url` defaults to
    `issuer + "/.well-known/jwks.json"`; a backend that reaches Auth-Core over an internal network sets it.
    Use HTTPS or an address on a network you trust: whoever controls that address controls who is let in.

    `jwks_cache` replaces the key cache: a test hands in `JwksCache(url, fetch=...)` that serves keys made in the test.

    API keys of programs (spec 0020) are taken only when `key_verifier_secret` is given: the value of
    `Auth:ApiKeys:VerifierSecret` of Auth-Core. `key_verify_url` defaults to `issuer + "/keys/verify"`; set it to Auth-Core's
    internal address. `key_cache` replaces the answer cache (a test hands in `KeyCache(clock=...)`), and
    `key_refusals_per_minute` is the package's own limit of refused keys per client (10, as Auth-Core's).
    """

    def __init__(
        self,
        issuer: str,
        audience: str,
        jwks_url: str | None = None,
        *,
        jwks_cache: JwksCache | None = None,
        key_verify_url: str | None = None,
        key_verifier_secret: str | None = None,
        key_cache: KeyCache | None = None,
        key_refusals_per_minute: int = REFUSALS_PER_MINUTE,
    ) -> None:
        if not issuer or not audience:
            raise ValueError("issuer and audience must not be empty")
        url = jwks_url or issuer.rstrip("/") + "/.well-known/jwks.json"
        if urlsplit(url).scheme not in ("http", "https"):
            raise ValueError("jwks_url must be an http or https URL")
        self._issuer = issuer
        self._audience = audience
        self._keys = jwks_cache if jwks_cache is not None else JwksCache(url)
        self._key_verifier = _key_verifier(issuer, key_verify_url, key_verifier_secret, key_cache, key_refusals_per_minute)

    def install(self, app: FastAPI) -> None:
        """Make the 401, 403, 429 and 503 of the dependencies the responses of the contract."""
        app.add_exception_handler(AuthError, handle_auth_error)

    def current_user(self, request: Request) -> Principal:
        """FastAPI dependency: the person calling, or 401, or 503 when the key cannot be had.

        People only: an API key is a 401 here, and Auth-Core is not called. A route that takes keys uses `current_caller` or
        `require_permission(..., allow_keys=True)`. A plain `def`, so FastAPI runs it in its thread pool: fetching the keys
        never blocks the event loop.
        """
        return self._person(self._bearer(request))

    def current_caller(self, request: Request) -> Principal:
        """FastAPI dependency: the person or, when keys are configured, the program calling; or 401, 429 or 503.

        A plain `def` too: checking a key with Auth-Core blocks a thread of the pool, never the event loop.
        """
        token = self._bearer(request)
        if self._key_verifier is None or not token.startswith(KEY_PREFIX):
            return self._person(token)
        return self._program(token, request)

    def require_permission(self, permission: str, allow_keys: bool = False) -> Callable[..., Principal]:
        """FastAPI dependency: the caller, if it holds `permission`; else 401 or 403 (or 429 or 503 for a key).

        A person's token is read only; Auth-Core is never called for it. With `allow_keys=True` the caller may also be an
        API key, when keys are configured: Auth-Core checks it, and its answer is kept for up to 30 seconds.
        """
        if not permission:
            raise ValueError("permission must not be empty")
        caller = self.current_caller if allow_keys else self.current_user

        async def dependency(user: Principal = Depends(caller)) -> Principal:
            if permission not in user.permissions:
                log.debug("permission refused")
                raise AuthError(403, "forbidden")
            return user

        return dependency

    def _bearer(self, request: Request) -> str:
        try:
            return bearer_token(request.headers.getlist("authorization"))
        except TokenRejected as rejected:
            log.debug("token rejected: %s", rejected.reason)
            raise AuthError(401) from None

    def _person(self, token: str) -> Principal:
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

    def _program(self, key: str, request: Request) -> Principal:
        assert self._key_verifier is not None
        client = request.client
        try:
            answer = self._key_verifier.verify(key, client.host if client is not None else None)
        except KeyRefused as refused:
            log.debug("api key refused: %s", refused.reason)
            raise AuthError(401) from None
        except KeyLimited as limited:
            log.debug("api key not checked: the client is over the refusal limit")
            raise AuthError(429, "too_many_requests", headers={"Retry-After": str(limited.retry_after)}) from None
        except KeyCheckUnavailable as unavailable:
            log.debug("api key not checked: %s", unavailable.reason)
            raise AuthError(503, "auth_unavailable") from None
        return Principal(
            sub=answer.key_id,
            org_id=answer.org_id,
            roles=(),
            permissions=frozenset(answer.permissions),
            org_kind="organization",
            kind="key",
            key_id=answer.key_id,
            expires_at=answer.expires_at,
        )


def _key_verifier(
    issuer: str, url: str | None, secret: str | None, cache: KeyCache | None, refusals_per_minute: int
) -> KeyVerifier | None:
    if isinstance(refusals_per_minute, bool) or not isinstance(refusals_per_minute, int) or refusals_per_minute < 1:
        raise ValueError("key_refusals_per_minute must be a whole number of at least 1")
    if secret is None or secret == "":
        if url is not None or cache is not None:
            raise ValueError("key_verify_url and key_cache need key_verifier_secret")
        return None
    if not isinstance(secret, str) or not _HEADER_VALUE.fullmatch(secret):
        raise ValueError("key_verifier_secret must be printable ASCII without spaces")  # the value is never repeated
    url = url or issuer.rstrip("/") + "/keys/verify"
    if urlsplit(url).scheme not in ("http", "https"):
        raise ValueError("key_verify_url must be an http or https URL")
    return KeyVerifier(url, secret, cache if cache is not None else KeyCache(), refusals_per_minute)
```

- [ ] **Step 4: Run**

```
cd clients/python
python -m pytest -q tests/test_api_keys_core.py tests/test_api_keys_logging.py
python -m pytest -q
```

Expected: all green, the existing 223 included (`test_org_kind.py`, `test_logging.py`, `test_metadata.py` unchanged).
The sample's tests use the package too; run them against this tree (the copy installed in site-packages may be older,
and then 10 of them fail for that reason alone):

```
cd samples/notes-api
$env:PYTHONPATH = '..\..\clients\python\src'; python -m pytest -q; Remove-Item Env:PYTHONPATH
```

Expected: 109 passed, as before.

Teeth (make each change once, see red, undo):
- Let `current_user` take keys (drop the `api_key` check and route `current_user` to `current_caller`):
  `test_a_key_on_current_user_or_a_route_without_allow_keys_is_401_without_a_call` sees a call.
- Ignore `allow_keys` (always `current_caller`): the same test, for `/write`.
- Put `kind`, `key_id`, `expires_at` after `org_kind`: `test_org_kind.py::test_org_kind_is_the_last_field_and_defaults_to_organization`.
- Drop the `headers` argument of `AuthError` in `_program`: `test_a_429_of_auth_core_is_passed_on_with_its_retry_after`
  has no `retry-after`.
- Log the key in `_program` (`log.debug("api key refused: %s %s", refused.reason, key)`):
  `test_no_key_and_no_verifier_secret_is_logged_at_any_level`.

- [ ] **Step 5: Hand back** uncommitted, with the unicode scan of the six files. Proposed subject:
  `feat(python): accept API keys on allow_keys routes and current_caller`

### Task 11: Sample backend and deploy files

**Files**
- Modify: `samples/notes-api/src/notes_api/settings.py`, `samples/notes-api/src/notes_api/app.py`,
  `samples/notes-api/compose.yml`, `samples/notes-api/Dockerfile`, `samples/notes-api/auth.yaml`,
  `samples/notes-api/README.md`, `samples/notes-api/tests/conftest.py` (additions only)
- Modify: `deploy/auth.yaml`, `deploy/docker-compose.yml`, `deploy/docker-compose.prod.yml`, `deploy/.env.prod.example`,
  `.env.example`, `scripts/e2e-prod.sh`; `.gitleaksignore` only if Step 6 says so
- Test: `samples/notes-api/tests/test_api_keys.py`, `tests/Auth.IntegrationTests/ApiKeyShippedFilesTests.cs`

**Decisions of this task**
- **D40.** `.env.example` carries a development value for the verifier secret that meets the rule
  (`change-me-dev-verifier-secret-0123456789`: 40 characters, 25 distinct), as it carries `change-me` placeholders for
  the passwords. A copied `.env` gives a healthy stack, and the scripts that assert `Healthy` on the base stack
  (`e2e-hardening.sh`, `e2e-orgs.sh`, `e2e-orgs-create.sh`) and `e2e-notes.sh` stay green with no change. No script
  writes `.env`, so there is no generation to change (spec, Configuration: "if any script writes it").
- **D41.** The development compose files require the variable (`:?`, with a message that names `.env.example`), so an
  old `.env` fails at `docker compose up` with that message instead of giving a `Degraded` stack. The production compose
  file passes it as optional (`:-`), as it passes every provider secret: a product whose manifest has keys off needs
  none.
- **D44.** `AuthAppFactory` gives every test host a fresh valid verifier secret by default (Task 1 is written that way):
  the shipped manifests now turn keys on, and `ShippedConfigurationTests` (every method there that asserts `Healthy`, e.g. `A_development_host_with_the_notes_manifest_and_the_overlay_offers_the_three_providers_and_is_healthy` and `A_host_with_the_shipped_manifest_and_the_development_address_has_sign_up_on_and_is_healthy`) assert `Healthy` for hosts
  built on them. Those tests stay unchanged and green, as criterion 19 asks. The tests of a missing or weak secret set
  it explicitly (`ApiKeyFeatureTests`, Task 1).
- The sample passes the two settings to `AuthCore` as they are: a verify URL without a secret is a `ValueError` at start
  (Task 10), which is the loud failure an operator needs.
- `FORWARDED_ALLOW_IPS` is the proxy's one address (`${NOTES_PROXY_IP:-10.250.2.10}`, the address Auth-Core trusts in the
  same overlay), never the subnet: any other container of the network could otherwise choose its client address.
  uvicorn reads that variable itself (it is the environment variable of its `--forwarded-allow-ips` option).

- [ ] **Step 1: Write the failing tests**

Append to `samples/notes-api/tests/conftest.py`. Add `import json`, `import secrets`, `import string`, `import threading`
and `from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer` to its imports (keep them sorted), then at the
end:

```python
# --- API keys (spec 0020) ----------------------------------------------------------------------------------------------

VERIFIER = secrets.token_urlsafe(32)  # made at run time: no verifier secret is written in a file
END_CLIENT = ("203.0.113.5", 50000)  # the address of the end client, as uvicorn gives it behind the proxy


class VerifyStandIn:
    """Auth-Core's POST /auth/keys/verify over real HTTP on 127.0.0.1: active for the keys it issued, `active: false` for any other.

    It keeps every request's headers (names in lower case) and JSON body. A wrong or missing verifier header is the
    `401 invalid_verifier` of the contract."""

    def __init__(self) -> None:
        self.answers: dict[str, dict] = {}
        self.requests: list[tuple[dict[str, str], dict]] = []
        stand_in = self

        class Handler(BaseHTTPRequestHandler):
            def log_message(self, *args):
                pass

            def do_POST(self):
                raw = self.rfile.read(int(self.headers.get("Content-Length", "0")))
                document = json.loads(raw) if raw else {}
                stand_in.requests.append(({name.lower(): value for name, value in self.headers.items()}, document))
                if self.headers.get("Auth-Core-Verifier") != VERIFIER:
                    status, body = 401, b'{"error":"invalid_verifier"}'
                else:
                    status, body = 200, json.dumps(stand_in.answers.get(document.get("key"), {"active": False})).encode()
                self.send_response(status)
                self.send_header("Content-Type", "application/json")
                self.send_header("Content-Length", str(len(body)))
                self.end_headers()
                self.wfile.write(body)

        self._server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        self.url = f"http://127.0.0.1:{self._server.server_address[1]}/auth/keys/verify"
        self._thread = threading.Thread(target=self._server.serve_forever, daemon=True)
        self._thread.start()

    def issue(self, org_id: str, permissions: tuple[str, ...]) -> tuple[str, str]:
        """A key of Auth-Core's pattern, made at run time, that this stand-in answers as active: (key, key id)."""
        key_id = "".join(secrets.choice(string.ascii_lowercase + string.digits) for _ in range(16))
        key = "authcore_" + key_id + "_" + "".join(secrets.choice(string.ascii_letters + string.digits) for _ in range(43))
        self.answers[key] = {
            "active": True, "key_id": key_id, "org_id": org_id, "permissions": list(permissions),
            "expires_at": "2099-01-01T00:00:00Z", "cache_for": 30,
        }
        return key, key_id

    def close(self) -> None:
        self._server.shutdown()
        self._server.server_close()


@pytest.fixture
def verify():
    stand_in = VerifyStandIn()
    yield stand_in
    stand_in.close()


@pytest.fixture
def key_auth(signer, verify) -> AuthCore:
    cache = JwksCache(JWKS_URL, fetch=lambda url, timeout: {"keys": [signer.jwk]})
    return AuthCore(ISSUER, AUDIENCE, JWKS_URL, jwks_cache=cache, key_verify_url=verify.url, key_verifier_secret=VERIFIER)


@pytest.fixture
def key_client(settings, engine, key_auth) -> TestClient:
    """The service with keys configured, called from END_CLIENT."""
    return TestClient(create_app(settings, engine=engine, auth=key_auth, migrate=False), client=END_CLIENT)


def key_headers(key: str) -> dict:
    return {"Authorization": "Bearer " + key}
```

`samples/notes-api/tests/test_api_keys.py`:

```python
"""Spec 0020, Sample backend: a program's API key on the notes routes, against a stand-in for POST /auth/keys/verify.

GET /api/notes, GET /api/notes/{id} and POST /api/notes take keys; DELETE /api/me and DELETE /api/org stay people only
(criteria 18 and 24)."""

import re
from pathlib import Path

from fastapi.testclient import TestClient
from sqlalchemy import func, select
from sqlalchemy.orm import Session

from conftest import AUDIENCE, COMPANY_A, COMPANY_B, END_CLIENT, ISSUER, VERIFIER, headers, key_headers
from notes_api.app import create_app
from notes_api.db import Note
from notes_api.settings import Settings

SAMPLE = Path(__file__).resolve().parent.parent
READER = ("notes:read",)
WRITER = ("notes:read", "notes:write")


def add_as_person(client, signer, org_id, text):
    response = client.post("/api/notes", json={"text": text}, headers=headers(signer, org_id=org_id))
    assert response.status_code == 201
    return response.json()


def count_notes(engine) -> int:
    with Session(engine) as session:
        return session.scalar(select(func.count()).select_from(Note))


# --- what a key reaches ---------------------------------------------------------------------------------------------------


def test_a_key_lists_the_notes_of_its_company_only(key_client, signer, verify):
    mine = add_as_person(key_client, signer, COMPANY_A, "of A")
    add_as_person(key_client, signer, COMPANY_B, "of B")
    key, _ = verify.issue(COMPANY_A, READER)

    response = key_client.get("/api/notes", headers=key_headers(key))

    assert response.status_code == 200
    assert [note["id"] for note in response.json()] == [mine["id"]]


def test_a_key_reads_a_note_of_its_company_and_another_company_s_note_is_a_404(key_client, signer, verify):
    mine = add_as_person(key_client, signer, COMPANY_A, "of A")
    theirs = add_as_person(key_client, signer, COMPANY_B, "of B")
    key, _ = verify.issue(COMPANY_A, READER)

    assert key_client.get(f"/api/notes/{mine['id']}", headers=key_headers(key)).json()["text"] == "of A"
    refused = key_client.get(f"/api/notes/{theirs['id']}", headers=key_headers(key))
    assert (refused.status_code, refused.json()) == (404, {"error": "not_found"})


def test_a_key_with_notes_write_adds_a_note_under_its_company_and_its_key_id(key_client, verify):
    key, key_id = verify.issue(COMPANY_B, WRITER)

    response = key_client.post("/api/notes", json={"text": "from a program", "org_id": COMPANY_A}, headers=key_headers(key))

    assert response.status_code == 201
    assert response.json()["author_sub"] == key_id  # the key id goes where a person's sub would go
    listed = key_client.get("/api/notes", headers=key_headers(key)).json()
    assert [note["text"] for note in listed] == ["from a program"]  # stored under the key's company, whatever the body says


def test_a_key_without_notes_write_cannot_add_a_note(key_client, engine, verify):
    key, _ = verify.issue(COMPANY_A, READER)

    response = key_client.post("/api/notes", json={"text": "x"}, headers=key_headers(key))

    assert (response.status_code, response.json()) == (403, {"error": "forbidden"})
    assert count_notes(engine) == 0


def test_a_key_on_the_people_only_endpoints_is_a_401_and_auth_core_is_not_asked(key_client, signer, engine, verify):
    add_as_person(key_client, signer, COMPANY_A, "of A")
    key, _ = verify.issue(COMPANY_A, WRITER)

    for path in ("/api/me", "/api/org"):
        response = key_client.delete(path, headers=key_headers(key))
        assert response.status_code == 401, path
        assert response.content == b""
        assert response.headers["www-authenticate"] == "Bearer"

    assert verify.requests == []
    assert count_notes(engine) == 1


def test_a_key_auth_core_does_not_know_is_the_401_of_an_invalid_token(key_client, verify):
    key, _ = verify.issue(COMPANY_A, READER)
    del verify.answers[key]  # revoked, expired or never issued: Auth-Core answers active: false alike

    response = key_client.get("/api/notes", headers=key_headers(key))

    assert response.status_code == 401
    assert response.content == b""
    assert response.headers["www-authenticate"] == "Bearer"


def test_the_service_sends_the_verifier_and_the_end_client_s_address(key_client, verify):
    key, _ = verify.issue(COMPANY_A, READER)

    key_client.get("/api/notes", headers=key_headers(key))

    sent_headers, sent_body = verify.requests[0]
    assert sent_headers["auth-core-verifier"] == VERIFIER
    assert sent_body == {"key": key, "client_ip": END_CLIENT[0]}


def test_a_person_s_token_works_on_every_route_as_before_and_auth_core_is_not_asked(key_client, signer, verify):
    note = add_as_person(key_client, signer, COMPANY_A, "of A")

    assert key_client.get("/api/notes", headers=headers(signer)).status_code == 200
    assert key_client.get(f"/api/notes/{note['id']}", headers=headers(signer)).status_code == 200
    assert verify.requests == []


# --- the settings and the wiring ------------------------------------------------------------------------------------------


def test_the_settings_read_the_two_key_variables_and_never_print_the_secret():
    settings = Settings.from_env({
        "AUTH_ISSUER": "i", "AUTH_AUDIENCE": "a", "DATABASE_URL": "d",
        "AUTH_KEY_VERIFY_URL": " http://auth:8080/auth/keys/verify ", "AUTH_API_KEYS_VERIFIER_SECRET": VERIFIER,
    })

    assert settings.auth_key_verify_url == "http://auth:8080/auth/keys/verify"
    assert settings.auth_api_keys_verifier_secret == VERIFIER
    assert VERIFIER not in repr(settings)


def test_blank_key_variables_are_not_set():
    settings = Settings.from_env(
        {"AUTH_ISSUER": "i", "AUTH_AUDIENCE": "a", "DATABASE_URL": "d", "AUTH_KEY_VERIFY_URL": " ", "AUTH_API_KEYS_VERIFIER_SECRET": ""}
    )

    assert settings.auth_key_verify_url is None
    assert settings.auth_api_keys_verifier_secret is None


def test_the_service_built_from_its_settings_takes_keys(engine, verify):
    settings = Settings(
        auth_issuer=ISSUER, auth_audience=AUDIENCE, auth_jwks_url=None, database_url="sqlite://",
        auth_api_keys_verifier_secret=VERIFIER, auth_key_verify_url=verify.url,
    )
    client = TestClient(create_app(settings, engine=engine, migrate=False), client=END_CLIENT)
    key, _ = verify.issue(COMPANY_A, READER)

    response = client.get("/api/notes", headers=key_headers(key))

    assert response.status_code == 200
    assert len(verify.requests) == 1


def test_the_service_without_the_secret_refuses_keys_and_asks_nobody(settings, engine, verify):
    client = TestClient(create_app(settings, engine=engine, migrate=False), client=END_CLIENT)
    key, _ = verify.issue(COMPANY_A, READER)

    assert client.get("/api/notes", headers=key_headers(key)).status_code == 401
    assert verify.requests == []


# --- the files of the image and of the overlay ----------------------------------------------------------------------------


def test_uvicorn_takes_the_client_address_from_the_proxy_only():
    dockerfile = (SAMPLE / "Dockerfile").read_text(encoding="utf-8")
    compose = (SAMPLE / "compose.yml").read_text(encoding="utf-8")

    command = re.search(r"^CMD (\[.*\])$", dockerfile, re.MULTILINE)
    assert command and '"--proxy-headers"' in command.group(1)
    assert "FORWARDED_ALLOW_IPS: ${NOTES_PROXY_IP:-10.250.2.10}" in compose  # the proxy's one address, as Auth-Core trusts it


def test_the_overlay_gives_the_sample_the_verify_address_and_the_secret():
    compose = (SAMPLE / "compose.yml").read_text(encoding="utf-8")

    assert "AUTH_KEY_VERIFY_URL: http://auth:8080/auth/keys/verify" in compose
    assert "AUTH_API_KEYS_VERIFIER_SECRET: ${AUTH_API_KEYS_VERIFIER_SECRET:?" in compose


def test_the_manifest_turns_keys_on():
    manifest = (SAMPLE / "auth.yaml").read_text(encoding="utf-8")

    assert "\napi_keys:\n  enabled: true\n" in manifest
    assert "\n# api_keys " in manifest
```

`tests/Auth.IntegrationTests/ApiKeyShippedFilesTests.cs`:

```csharp
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.ApiKeys;
using Auth.Server.Tenancy;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020: the files that ship turn API keys on and pass the verifier secret (Manifest, Configuration, Sample backend).</summary>
public sealed class ApiKeyShippedFilesTests(PostgresFixture postgres, KeyMaterialFixture keys)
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

    [Theory]
    [InlineData("deploy/auth.yaml")]
    [InlineData("samples/notes-api/auth.yaml")]
    public void The_shipped_manifests_turn_api_keys_on_with_the_default_lifetime(string relative)   // spec 0020 → Manifest
    {
        var text = File.ReadAllText(RepositoryFile(relative));
        var result = ManifestParser.Parse(text);

        Assert.Null(result.Error);
        Assert.True(result.Manifest!.ApiKeys.Enabled);
        Assert.Equal(90, result.Manifest.ApiKeys.MaxLifetimeDays);
        Assert.Contains("\n# api_keys ", text, StringComparison.Ordinal);   // a comment line in the style of the other keys
    }

    [Fact]
    public void The_development_compose_requires_the_verifier_secret_and_the_example_gives_a_valid_one()   // spec 0020 → Configuration
    {
        var compose = File.ReadAllText(RepositoryFile("deploy/docker-compose.yml"));
        var overlay = File.ReadAllText(RepositoryFile("samples/notes-api/compose.yml"));
        var example = File.ReadAllLines(RepositoryFile(".env.example"));

        Assert.Contains("Auth__ApiKeys__VerifierSecret: ${AUTH_API_KEYS_VERIFIER_SECRET:?", compose, StringComparison.Ordinal);
        Assert.Contains("Auth__ApiKeys__RefusalsPerMinute: ${AUTH_API_KEYS_REFUSALS_PER_MINUTE:-}", compose, StringComparison.Ordinal);
        Assert.Contains("AUTH_API_KEYS_VERIFIER_SECRET: ${AUTH_API_KEYS_VERIFIER_SECRET:?", overlay, StringComparison.Ordinal);
        Assert.Contains("AUTH_KEY_VERIFY_URL: http://auth:8080/auth/keys/verify", overlay, StringComparison.Ordinal);
        const string name = "AUTH_API_KEYS_VERIFIER_SECRET=";
        var line = Assert.Single(example, l => l.StartsWith(name, StringComparison.Ordinal));
        Assert.True(ApiKeyFeature.IsValidSecret(line[name.Length..]));   // a copied .env gives a healthy stack
        Assert.Contains("AUTH_API_KEYS_REFUSALS_PER_MINUTE=", example);
    }

    [Fact]
    public void The_production_compose_passes_both_variables_as_optional_and_the_example_and_the_production_test_list_them()   // spec 0020 → Configuration
    {
        var compose = File.ReadAllText(RepositoryFile("deploy/docker-compose.prod.yml"));
        var example = File.ReadAllLines(RepositoryFile("deploy/.env.prod.example"));

        Assert.Contains("Auth__ApiKeys__VerifierSecret: ${AUTH_API_KEYS_VERIFIER_SECRET:-}", compose, StringComparison.Ordinal);
        Assert.Contains("Auth__ApiKeys__RefusalsPerMinute: ${AUTH_API_KEYS_REFUSALS_PER_MINUTE:-}", compose, StringComparison.Ordinal);
        Assert.Contains("AUTH_API_KEYS_VERIFIER_SECRET=", example);   // a line of its own, blank
        Assert.Contains("AUTH_API_KEYS_REFUSALS_PER_MINUTE=", example);
        Assert.Contains(
            "AUTH_API_KEYS_VERIFIER_SECRET=$API_KEYS_VERIFIER_SECRET",
            File.ReadAllText(RepositoryFile("scripts/e2e-prod.sh")),
            StringComparison.Ordinal);   // the production test runs deploy/auth.yaml, which turns keys on, and must stay healthy
    }

    [Fact]
    public async Task A_host_with_the_notes_manifest_and_a_secret_answers_the_verification()   // spec 0020 → Sample backend
    {
        await using var factory = new AuthAppFactory(postgres, keys)
            .WithSetting(ManifestSettings.PathKey, "../../samples/notes-api/auth.yaml");
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, ApiKeyPaths.Verify);
        request.Headers.Add(ApiKeyPaths.VerifierHeader, factory.VerifierSecret);
        request.Content = System.Net.Http.Json.JsonContent.Create(new { key = ApiKeyFormat.NewKey().Key });

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.True(factory.Services.GetRequiredService<ApiKeyFeature>().Available);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"active":false}""", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }
}
```

Teeth (make each change once, see the named test fail, undo it):
- Drop `allow_keys=True` from `list_notes`: `test_a_key_lists_the_notes_of_its_company_only` turns red (401).
- Drop `key_verifier_secret=` from the `AuthCore(...)` of `create_app`: `test_the_service_built_from_its_settings_takes_keys`
  turns red.
- Put `repr=True` on the new secret field: `test_the_settings_read_the_two_key_variables_and_never_print_the_secret`
  turns red.
- Remove `"--proxy-headers"` from the `CMD`: `test_uvicorn_takes_the_client_address_from_the_proxy_only` turns red.
- Remove the `api_keys` block from `deploy/auth.yaml`: the first case of
  `The_shipped_manifests_turn_api_keys_on_with_the_default_lifetime` turns red.

- [ ] **Step 2: Watch them fail**

```
cd samples/notes-api
$env:PYTHONPATH = '../../clients/python/src'; python -m pytest -q tests/test_api_keys.py
cd ../..
dotnet build Auth-Core.slnx -warnaserror -v q -nologo -maxcpucount:2
dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*ApiKeyShippedFilesTests" -maxThreads 2
```

Expected: the sample's new tests fail (`Settings` has no `auth_api_keys_verifier_secret`, the routes refuse keys, the
files lack the lines); every C# test of the new class fails (the manifests and compose files lack the lines, and the
notes manifest does not turn keys on, so `Available` is false and verify is a 404).

- [ ] **Step 3: The sample**

`samples/notes-api/src/notes_api/settings.py`, the whole file:

```python
import os
from collections.abc import Mapping
from dataclasses import dataclass, field


@dataclass(frozen=True)
class Settings:
    """What the service is told by its environment."""

    auth_issuer: str  # the `iss` of the tokens, e.g. http://localhost:8088/auth
    auth_audience: str  # their `aud`
    auth_jwks_url: str | None  # where the keys are; unset means issuer + /.well-known/jwks.json
    database_url: str = field(repr=False)  # it holds the password: whatever prints the settings must not print it
    # API keys of programs (Auth-Core spec 0020). Both unset: the service takes people's tokens only.
    auth_api_keys_verifier_secret: str | None = field(default=None, repr=False)  # a secret: never printed
    auth_key_verify_url: str | None = None  # Auth-Core's POST /auth/keys/verify; unset means issuer + /keys/verify

    @classmethod
    def from_env(cls, env: Mapping[str, str] = os.environ) -> "Settings":
        def required(name: str) -> str:
            value = env.get(name, "").strip()
            if not value:
                raise RuntimeError(f"the environment variable {name} must be set")
            return value

        def optional(name: str) -> str | None:
            return env.get(name, "").strip() or None

        return cls(
            auth_issuer=required("AUTH_ISSUER"),
            auth_audience=required("AUTH_AUDIENCE"),
            auth_jwks_url=optional("AUTH_JWKS_URL"),
            database_url=required("DATABASE_URL"),
            auth_api_keys_verifier_secret=optional("AUTH_API_KEYS_VERIFIER_SECRET"),
            auth_key_verify_url=optional("AUTH_KEY_VERIFY_URL"),
        )
```

`samples/notes-api/src/notes_api/app.py`, four edits:

```python
# old
    auth = auth or AuthCore(settings.auth_issuer, settings.auth_audience, settings.auth_jwks_url)
# new
    auth = auth or AuthCore(
        settings.auth_issuer,
        settings.auth_audience,
        settings.auth_jwks_url,
        key_verify_url=settings.auth_key_verify_url,
        key_verifier_secret=settings.auth_api_keys_verifier_secret,
    )
```

```python
# old
    @app.get("/api/notes")
    def list_notes(user: Principal = Depends(auth.require_permission("notes:read"))):
# new
    # The three notes routes take a program's API key too (spec 0020): a key's principal names its company as a token does.
    @app.get("/api/notes")
    def list_notes(user: Principal = Depends(auth.require_permission("notes:read", allow_keys=True))):
```

```python
# old
    def get_note(note_id: str, user: Principal = Depends(auth.require_permission("notes:read"))):
# new
    def get_note(note_id: str, user: Principal = Depends(auth.require_permission("notes:read", allow_keys=True))):
```

```python
# old
    async def add_note(request: Request, user: Principal = Depends(auth.require_permission("notes:write"))):
# new
    async def add_note(request: Request, user: Principal = Depends(auth.require_permission("notes:write", allow_keys=True))):
```

`_insert(engine, org_id, user.sub, note_text)` stays: for a key, `user.sub` is the key id (Task 10), which is what the
spec asks a note added with a key to record. `delete_my_data` and `delete_company_data` keep `auth.current_user`: people
only.

`samples/notes-api/Dockerfile`, the last two lines:

```dockerfile
# old
# The service applies its migrations at startup (src/notes_api/db.py).
CMD ["uvicorn", "notes_api.main:app", "--host", "0.0.0.0", "--port", "8000"]
# new
# The service applies its migrations at startup (src/notes_api/db.py). --proxy-headers: the client address of a request is the one
# the proxy saw (X-Forwarded-For), believed only from the addresses in FORWARDED_ALLOW_IPS (the compose overlay sets the proxy's;
# uvicorn's default is 127.0.0.1). The API key check sends that address to Auth-Core, whose refusal limit counts per end client.
CMD ["uvicorn", "notes_api.main:app", "--host", "0.0.0.0", "--port", "8000", "--proxy-headers"]
```

`samples/notes-api/compose.yml`, the environment of `notes-api`:

```yaml
# old
      DATABASE_URL: postgresql+psycopg://notes:${NOTES_DB_PASSWORD:?set NOTES_DB_PASSWORD in .env}@postgres:5432/notes
# new
      DATABASE_URL: postgresql+psycopg://notes:${NOTES_DB_PASSWORD:?set NOTES_DB_PASSWORD in .env}@postgres:5432/notes
      # API keys of programs (spec 0020): the sample asks Auth-Core over the internal network, with the same secret the base file
      # gives Auth-Core.
      AUTH_KEY_VERIFY_URL: http://auth:8080/auth/keys/verify
      AUTH_API_KEYS_VERIFIER_SECRET: ${AUTH_API_KEYS_VERIFIER_SECRET:?set AUTH_API_KEYS_VERIFIER_SECRET in .env (copy the line from .env.example)}
      # uvicorn believes X-Forwarded-For from the proxy below and from nothing else (the Dockerfile runs it with --proxy-headers).
      FORWARDED_ALLOW_IPS: ${NOTES_PROXY_IP:-10.250.2.10}
```

`samples/notes-api/auth.yaml` (LF, no `\r`): after the last `# providers` comment line (the one that ends
`and /auth/health says "Degraded".`) add

```yaml
# api_keys       API keys of programs (spec 0020): the operator issues a key for one company with the CLI (create-key), and
#                GET/POST /api/notes and GET /api/notes/{id} take it; DELETE /api/me and DELETE /api/org stay people only.
#                Needs the verifier secret on both sides (AUTH_API_KEYS_VERIFIER_SECRET in .env). Keys live 90 days at most.
```

and after the `default_roles` block (the end of the file):

```yaml
api_keys:
  enabled: true
```

`samples/notes-api/README.md` (CRLF): in "What is here", replace the `settings.py` line with

```
src/notes_api/settings.py   AUTH_ISSUER, AUTH_AUDIENCE, AUTH_JWKS_URL (optional), DATABASE_URL, and the API key settings
                            AUTH_API_KEYS_VERIFIER_SECRET and AUTH_KEY_VERIFY_URL (optional), read from the environment
```

and add before "## Multi-tenancy, step by step":

```markdown
## API keys of programs

The manifest turns API keys on (Auth-Core spec 0020). The operator issues a key for one company with
`docker compose run --rm -T --no-deps auth admin create-key --org <company id> --label <text> --permissions notes:read --days 7`,
and a program sends it as `Authorization: Bearer <key>`. `GET /api/notes`, `GET /api/notes/{id}` and `POST /api/notes`
take it (`allow_keys=True`); a note added with a key records the key id as its `author_sub`. `DELETE /api/me` and
`DELETE /api/org` are for people only and answer a key with `401`. The service reuses Auth-Core's answer about a key for
at most 30 seconds, so a revoked key stops working within 30 seconds. `tests/test_api_keys.py` shows each case;
`scripts/e2e-api-keys.sh` runs them on the stack.
```

- [ ] **Step 4: The deploy files**

`deploy/auth.yaml` (LF, no `\r`): after the `# providers: [google, microsoft, github]` line add

```yaml
# api_keys       API keys of programs (spec 0020): "enabled: true" lets the operator issue keys (create-key) that a product's backend
#                checks at POST /auth/keys/verify. It needs the verifier secret (Auth:ApiKeys:VerifierSecret;
#                AUTH_API_KEYS_VERIFIER_SECRET): without it /auth/health says "Degraded" and no key works. max_lifetime_days
#                bounds create-key's --days (1 to 365, 90 when absent). Without the block keys are off.
```

and at the end of the file:

```yaml
api_keys:
  enabled: true
```

`deploy/docker-compose.yml`, the environment of `auth`:

```yaml
# old
      Auth__Tenancy__MaxCompaniesPerAccount: ${AUTH_MAX_COMPANIES_PER_ACCOUNT:-}
    volumes:
      - ../.secrets:/run/secrets/auth:ro
# new
      Auth__Tenancy__MaxCompaniesPerAccount: ${AUTH_MAX_COMPANIES_PER_ACCOUNT:-}
      # API keys of programs (spec 0020): auth.yaml turns them on, so the stack needs the verifier secret (.env.example has a
      # development value); the notes overlay gives the same value to the sample. Refusals per end-client address a minute: blank is 10.
      Auth__ApiKeys__VerifierSecret: ${AUTH_API_KEYS_VERIFIER_SECRET:?set AUTH_API_KEYS_VERIFIER_SECRET in .env (copy the line from .env.example)}
      Auth__ApiKeys__RefusalsPerMinute: ${AUTH_API_KEYS_REFUSALS_PER_MINUTE:-}
    volumes:
      - ../.secrets:/run/secrets/auth:ro
```

`deploy/docker-compose.prod.yml`, the environment of `auth`:

```yaml
# old
      Auth__Tenancy__MaxCompaniesPerAccount: ${AUTH_MAX_COMPANIES_PER_ACCOUNT:-}
    volumes:
      # The key files,
# new
      Auth__Tenancy__MaxCompaniesPerAccount: ${AUTH_MAX_COMPANIES_PER_ACCOUNT:-}
      # API keys of programs (spec 0020), read only when the manifest turns them on: the secret of the product's backend, and the
      # refused key checks allowed per end-client address a minute (blank is 10).
      Auth__ApiKeys__VerifierSecret: ${AUTH_API_KEYS_VERIFIER_SECRET:-}
      Auth__ApiKeys__RefusalsPerMinute: ${AUTH_API_KEYS_REFUSALS_PER_MINUTE:-}
    volumes:
      # The key files,
```

(The `old` text of this edit is the three lines as they stand; the third continues past `files,` on the same line.)

`.env.example` (CRLF; edit with the Edit tool or Python on bytes), at the end of the file:

```
# API keys of programs (spec 0020): the secret a product backend sends to POST /auth/keys/verify. The development manifests turn keys
# on, so the stack needs it; the notes overlay gives the same value to the sample. A development value: anywhere else generate one with
# openssl rand -base64 48 (at least 32 characters, 16 of them different, printable ASCII without spaces).
AUTH_API_KEYS_VERIFIER_SECRET=change-me-dev-verifier-secret-0123456789
# Refused key checks allowed per end-client address per minute (1 to 10000); blank means 10. scripts/e2e-api-keys.sh wants the default.
AUTH_API_KEYS_REFUSALS_PER_MINUTE=
```

`deploy/.env.prod.example` (CRLF), after the `AUTH_MAX_COMPANIES_PER_ACCOUNT=` line:

```
# API keys of programs (spec 0020), when the product's manifest turns them on (api_keys: enabled: true). The secret the product's backend
# sends to POST /auth/keys/verify: at least 32 characters, 16 of them different, printable ASCII without spaces. Generate it with
# openssl rand -base64 48 and give the same value to the backend. Blank while keys are on: /auth/health says "Degraded" and no key works.
AUTH_API_KEYS_VERIFIER_SECRET=
# Refused key checks allowed per end-client address per minute (1 to 10000); blank means 10.
AUTH_API_KEYS_REFUSALS_PER_MINUTE=
```

`scripts/e2e-prod.sh` (LF). `deploy/auth.yaml` now turns keys on, and the script asserts `Healthy` (line 324):

```bash
# old
APP_DB_PASSWORD="$(openssl rand -hex 16)"
# new
APP_DB_PASSWORD="$(openssl rand -hex 16)"
# deploy/auth.yaml turns API keys on (spec 0020): without the verifier secret /auth/health would say "Degraded".
API_KEYS_VERIFIER_SECRET="$(openssl rand -base64 48)"
```

```bash
# old
AUTH_PROXY_KNOWN_NETWORKS=
E2E_PROD_PROXY_IP=$PROXY_IP
# new
AUTH_PROXY_KNOWN_NETWORKS=
AUTH_API_KEYS_VERIFIER_SECRET=$API_KEYS_VERIFIER_SECRET
AUTH_API_KEYS_REFUSALS_PER_MINUTE=
E2E_PROD_PROXY_IP=$PROXY_IP
```

- [ ] **Step 5: Run**

```
cd samples/notes-api
$env:PYTHONPATH = '../../clients/python/src'; python -m pytest -q
cd ../..
dotnet build Auth-Core.slnx -warnaserror -v q -nologo -maxcpucount:2
dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*ApiKeyShippedFilesTests" --filter-class "*ShippedConfigurationTests" --filter-class "*ManifestOrgCreationTests" --filter-class "*CompanyLimitSettingsTests" --filter-class "*ApiKeyFeatureTests" -maxThreads 2
python -c "import sys; [sys.exit(f + ' has CR') for f in sys.argv[1:] if b'\r' in open(f,'rb').read()]" deploy/auth.yaml samples/notes-api/auth.yaml deploy/docker-compose.yml deploy/docker-compose.prod.yml samples/notes-api/compose.yml samples/notes-api/Dockerfile scripts/e2e-prod.sh
python -c "import sys; [sys.exit(f + ' has a bare LF') for f in sys.argv[1:] if open(f,'rb').read().replace(b'\r\n',b'').count(b'\n')]" .env.example deploy/.env.prod.example samples/notes-api/README.md
bash -n scripts/e2e-prod.sh
```

Expected: the sample's suite green (109 before, plus the new tests); every listed C# class green, with the two
`ShippedConfigurationTests` hosts (every method that asserts `Healthy`) `Healthy` and unchanged; no CR in the LF files and no bare LF in
the CRLF ones.

- [ ] **Step 6: Secret scan.** Run `bash scripts/secret-scan.sh`. If it reports
  `.env.example:generic-api-key:<n>` for the development value, add these two lines to `.gitleaksignore` (with `<n>` the
  reported line number) and run it again until it passes. The same holds for a `generic-api-key` finding on that same
  development value in another file of this branch (this plan, `docs/superpowers/plans/0020-api-keys-for-programs.md`,
  quotes it): add one `<file>:generic-api-key:<n>` line per finding under the same comment. Any other finding is a stop
  condition.

```
# Spec 0020: the development value of the API keys' verifier secret in .env.example (a placeholder, like the change-me passwords). Not a secret of any system.
.env.example:generic-api-key:<n>
```

- [ ] **Step 7: Hand back** uncommitted, with the unicode scan of every file touched. Proposed subject:
  `feat(notes-api): API keys on the notes routes; compose files pass the verifier secret`

### Task 12: `scripts/e2e-api-keys.sh`

**Files**
- Create: `scripts/e2e-api-keys.sh` (LF, as `.gitattributes` sets for `*.sh`; mode `100755` like the other e2e scripts:
  `git update-index --add --chmod=+x scripts/e2e-api-keys.sh` after `git add`)
- Modify: `tests/Auth.IntegrationTests/ApiKeyShippedFilesTests.cs` (one method added)

**Decisions of this task**
- The script runs on the stack of `scripts/e2e-notes.sh` (the same three compose files, the same project name
  `auth-core-notes`) and copies that script's helpers rather than sourcing it: `e2e-notes.sh` runs its steps at load
  time, and every e2e script of the repository stands alone. Copied helpers keep their text, so a reader who knows one
  script knows the other.
- No key reaches a command line of Python, a log line of the script or `set -x`. Each key lives in two files of the
  `mktemp -d` directory (`<name>.raw`, the key; `<name>.key`, the header `curl -H @file` reads); Python reads a key only
  from stdin. The one exception is the query-string step, where the key must be in the URL: it goes to curl's
  arguments on the local machine only, never to the output.
- **D42.** The query-string key (`Q`) has a secret part of its own, kept apart in `query-secret.txt`. uvicorn's
  access log records the URL of every request, query string included, so the notes service's own log holds that secret
  by design of the step; the log scan leaves it out for the notes service only. Every other service's log, and the
  audit table, are scanned for it as for the others. The guide says the same to products (Task 13): a key never
  belongs in a URL, because access logs keep URLs.
- **D43.** The expiry step does not wait a day: it creates a key that has never been used (so no backend holds an
  answer for it), then moves its `ExpiresAt` one minute into the past with `psql` on the stack's database. Auth-Core's
  check and the expiry recorder read the column as they would after a real expiry. The integration tests (Tasks 3, 5,
  6) cover expiry by the clock.
- The refusal limit step runs last and waits until 61 seconds have passed since the last refused key from the host,
  so the host's window is empty and the count is exact: answers 1 to 10 are `401`, 11 and 12 are `429` (the package
  counts first, with the same default of 10, so Auth-Core sees at most 10). A valid key from another end-client
  address is then sent from inside the notes container through the proxy (`http://caddy:8088`), whose address the
  proxy forwards: `200`.
- The direct calls of `POST /auth/keys/verify` go to `http://localhost:8080` (the base file publishes Auth-Core on
  `127.0.0.1:8080`), which reaches the container without the proxy: the internal address of the spec's step. They
  pass `client_ip` `192.0.2.10` (a documentation address), so their refusals count in a partition of their own and
  never touch the host's.
- Answers are compared as the integration tests compare them (`ResponseFingerprint`, Task 5): status, every header
  but `Date` with lower-case names, sorted, and the body.

- [ ] **Step 1: Write the failing test**

Add to `tests/Auth.IntegrationTests/ApiKeyShippedFilesTests.cs`:

```csharp
    [Fact]
    public void The_api_key_script_runs_on_the_stack_of_the_notes_script()   // spec 0020 → End-to-end script
    {
        var script = File.ReadAllText(RepositoryFile("scripts/e2e-api-keys.sh"));

        Assert.DoesNotContain("\r", script, StringComparison.Ordinal);
        Assert.Contains(
            "compose=(docker compose -f \"$root/deploy/docker-compose.yml\" -f \"$root/samples/notes-api/compose.yml\" -f \"$root/tests/Auth.FakeOidc/compose.yml\"",
            script,
            StringComparison.Ordinal);
        Assert.Contains("export COMPOSE_PROJECT_NAME=\"${COMPOSE_PROJECT_NAME:-auth-core-notes}\"", script, StringComparison.Ordinal);
        Assert.Contains("echo \"ALL PASS\"", script, StringComparison.Ordinal);
    }
```

- [ ] **Step 2: Watch it fail**

```
dotnet build Auth-Core.slnx -warnaserror -v q -nologo -maxcpucount:2
dotnet test tests/Auth.IntegrationTests --no-build -- --filter-method "*The_api_key_script_runs_on_the_stack_of_the_notes_script" -maxThreads 2
```

Expected: fails with `FileNotFoundException` (the script does not exist yet).

- [ ] **Step 3: Write the script**

`scripts/e2e-api-keys.sh`:

```bash
#!/usr/bin/env bash
# Real-network end-to-end check of spec 0020 (API keys for programs) on the stack of scripts/e2e-notes.sh: Auth-Core,
# PostgreSQL, Mailpit, the notes service, Caddy and the fake OpenID provider. The notes routes are called through the proxy
# (http://localhost:8088/api), as a program would; POST /auth/keys/verify is also called directly on Auth-Core's own port
# (http://localhost:8080), as a product backend would on the internal network.
#
# This script STARTS the stack itself (docker compose up -d --build) and leaves it running. What it checks, in order
# (SEED = the development seed user, the admin of the development company A; B = a second company made by the CLI):
#   1. The stack is up; the sample is configured with the verify address and the verifier secret of .env; SEED adds a note.
#   2. A key of B with notes:read and notes:write adds a note (201) recorded under the key id; B's list holds only that note.
#   3. The Goal sequence with a key of A with notes:read: its list holds A's note and not B's; B's note is a 404; adding a
#      note is 403 forbidden; DELETE /api/me and /api/org and Auth-Core's /auth/me are 401; revoke-key prints
#      "revoked <id>", a second time "already revoked <id>"; list-keys shows it revoked; 31 seconds later it is a 401.
#   4. A second key of A works; the same key with a changed secret, an unknown key and a malformed string are each the
#      sample's 401; at POST /auth/keys/verify they and the revoked key get the same answer (status, headers but Date,
#      body {"active":false}); without the verifier header the answer is 401 invalid_verifier.
#   5. A key in the query string (?access_token= and ?key=) is a 401, while the same key in the header is a 200.
#   6. The client_ip the sample sends for the end client is the address the proxy saw: not the proxy's, not the sample's,
#      not one the client wrote into X-Forwarded-For.
#   7. Expiry: a key never used, whose expiry is moved into the past in the database, is refused at once, list-keys shows
#      it expired, and the expiry recorder writes api_key.expired for it within two minutes.
#   8. The refusal limit: twelve wrong keys from the host get 401 ten times, then 429 with Retry-After; a valid key from
#      another end-client address (the notes container, through the proxy) still gets 200.
#   9. The audit table holds api_key.created, api_key.revoked, api_key.expired and api_key.verification_refused for this
#      run's keys, and no row holds a secret part of any key of the run or the verifier secret.
#  10. `docker compose logs` of every service holds no secret part and no verifier secret. The notes service's own log is
#      not scanned for the query-string key of step 5: uvicorn's access log records URLs with their query strings.
#
# Full sequence, from the repo root (a clean stack, as for scripts/e2e-notes.sh):
#   cp .env.example .env                  # then set real local values (git-ignored); the verifier secret line is there
#   scripts/dev-keys.sh                   # dev signing/encryption keys into .secrets/ (git-ignored)
#   export COMPOSE_PROJECT_NAME=auth-core-notes
#   docker compose -f deploy/docker-compose.yml -f samples/notes-api/compose.yml -f tests/Auth.FakeOidc/compose.yml --env-file .env down -v
#   scripts/e2e-api-keys.sh
#   docker compose -f deploy/docker-compose.yml -f samples/notes-api/compose.yml -f tests/Auth.FakeOidc/compose.yml --env-file .env down -v
# It also runs on a stack that scripts/e2e-notes.sh left running: every company and key is made for the run.
#
# Reads AUTH_DEV_SEED_EMAIL, AUTH_DEV_SEED_PASSWORD, NOTES_DB_PASSWORD, AUTH_API_KEYS_VERIFIER_SECRET and
# AUTH_API_KEYS_REFUSALS_PER_MINUTE (must be blank: the limit step counts on the default of 10) from the repo-root .env
# (parsed, never sourced). The operator commands run as `docker compose run --rm -T --no-deps auth admin ...`: with --rm
# no stopped container keeps the printed key in its log. Needs: curl, python3 (standard library only), docker compose,
# and host ports 8088, 8080, 8025 and 8099 free. Env: BASE_URL (default http://localhost:8088), AUTH_URL (default
# http://localhost:8080). Takes about five minutes after the images are built (31 seconds for the revocation delay, up to
# two minutes for the expiry recorder, up to a minute before the limit step). Exits non-zero on the first failure; prints
# "PASS <step>" per step; never prints a key, a secret part, the verifier secret, a password or a token.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
BASE_URL="${BASE_URL:-http://localhost:8088}"
AUTH_URL="${AUTH_URL:-http://localhost:8080}"
# deploy/docker-compose.yml names the project "auth-core", which every other stack of the clone uses; run apart from them
export COMPOSE_PROJECT_NAME="${COMPOSE_PROJECT_NAME:-auth-core-notes}"
[[ "$COMPOSE_PROJECT_NAME" != "auth-core" ]] || { echo "FAIL COMPOSE_PROJECT_NAME=auth-core is the development stack; use another name" >&2; exit 1; }
compose=(docker compose -f "$root/deploy/docker-compose.yml" -f "$root/samples/notes-api/compose.yml" -f "$root/tests/Auth.FakeOidc/compose.yml"
  --env-file "$root/.env")

tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
: > "$tmp/secrets.txt"       # the secret part of every key of the run, one per line (grep -F -f reads it)
: > "$tmp/query-secret.txt"  # the secret part of the query-string key of step 5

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
[[ -z "$(env_get AUTH_API_KEYS_REFUSALS_PER_MINUTE)" ]] || fail "AUTH_API_KEYS_REFUSALS_PER_MINUTE is set in .env: step 8 counts on the default of 10; leave it blank"

run="$RANDOM$RANDOM"
export E2E_SEED_EMAIL="$SEED_EMAIL" E2E_SEED_PASSWORD="$SEED_PASSWORD"
export E2E_NOTE_TEXT="note of A, run $run" E2E_B_TEXT="note of B, run $run"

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

header() { # value of a response header of the last response, CR stripped (empty when absent)
  { grep -i "^$1:" "$tmp/hdr" || true; } | head -n1 | cut -d: -f2- | tr -d '\r' | sed 's/^ *//'
}

# fingerprint: the status, every header of the last response but Date (lower-case names, sorted) and the body, as the
# integration tests compare answers (ResponseFingerprint)
fingerprint() {
  printf '%s\n' "$HTTP_CODE"
  tail -n +2 "$tmp/hdr" | tr -d '\r' | { grep -v -i -e '^date:' -e '^$' || true; } \
    | awk '{ i = index($0, ":"); print tolower(substr($0, 1, i - 1)) substr($0, i) }' | LC_ALL=C sort
  printf '\n%s' "$BODY"
}

# The python3 of some machines is a Windows interpreter, which ends its lines with CR LF: the helpers below that print a
# value strip the CR, so that the value compares equal in bash.

# val <python-expression-of-d>: evaluates it against the JSON of $BODY and prints the result. The expression is the
# script's own text: a value that came from the service under test is never put into it, it is read from os.environ.
val() { python3 -c 'import json,os,sys; d=json.load(sys.stdin); print(eval(sys.argv[1]))' "$1" <<< "$BODY" | tr -d '\r'; }

UUID_PATTERN='^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'
uuid_or_fail() { # uuid_or_fail <what> <value>: a value of the service is used further on only when it is a UUID
  [[ "$2" =~ $UUID_PATTERN ]] || fail "$1 is not a UUID"
}

# jwt_payload <auth-header-file>: the payload of the bearer token in the file, as JSON (the token is never printed)
jwt_payload() {
  python3 -c '
import base64, json, sys
token = sys.stdin.read().split("Bearer ", 1)[1].strip().split(".")[1]
print(json.dumps(json.loads(base64.urlsafe_b64decode(token + "=" * (-len(token) % 4)))))
' < "$1" | tr -d '\r'
}

json_body() { # json_body <file> <python-expression>: writes the JSON of the expression, which may read os.environ
  python3 -c 'import json,os,sys; print(json.dumps(eval(sys.argv[1])))' "$2" > "$1"
}

expect_status() { # expect_status <what> <code> [exact-body]
  [[ "$HTTP_CODE" == "$2" ]] || fail "$1: HTTP $HTTP_CODE, expected $2"
  if [[ $# -ge 3 ]]; then [[ "$BODY" == "$3" ]] || fail "$1: unexpected body"; fi
}

expect_error() { expect_status "$1" "$2" "{\"error\":\"$3\"}"; }

expect_unauthorized() { # a 401 of the package: an empty body and WWW-Authenticate: Bearer
  [[ "$HTTP_CODE" == "401" ]] || fail "$1: HTTP $HTTP_CODE, expected 401"
  [[ -z "$BODY" ]] || fail "$1: the body of a 401 must be empty"
  [[ "$(header www-authenticate)" == "Bearer" ]] || fail "$1: WWW-Authenticate must be Bearer"
}

expect_eq() { [[ "$2" == "$3" ]] || fail "$1: got '$2', expected '$3'"; }

# login <name> <email-env> <password-env>: logs in, keeps the bearer header in $tmp/<name>.auth
login() {
  json_body "$tmp/$1.login" "{'email': os.environ['$2'], 'password': os.environ['$3']}"
  call POST /auth/login "$tmp/$1.login"
  expect_status "login of $1" 200
  local access
  access="$(val 'd["access_token"]')" || fail "the response for $1 holds no access_token"
  [[ -n "$access" ]] || fail "the access_token for $1 is empty"
  printf 'Authorization: Bearer %s\n' "$access" > "$tmp/$1.auth"
}

# sql <statement>: runs it in Auth-Core's database; prints the rows only (unaligned, space-separated), CR stripped
sql() { "${compose[@]}" exec -T postgres psql -q -U auth -d auth -tA -F ' ' -c "$1" | tr -d '\r'; }

# --- the operator CLI and the keys --------------------------------------------------------------------------------

# cli <args...>: runs `auth-server admin <args>` in a one-off container; sets CLI_OUT (stdout), CLI_EXIT, and keeps stderr in $tmp/cli.err
cli() {
  CLI_EXIT=0
  CLI_OUT="$("${compose[@]}" run --rm -T --no-deps auth admin "$@" 2> "$tmp/cli.err")" || CLI_EXIT=$?
  if [[ "$CLI_EXIT" != "0" ]]; then cat "$tmp/cli.err" >&2; fi
  CLI_OUT="${CLI_OUT//$'\r'/}"
}

# key_files <name> <secrets-file>: from $tmp/<name>.raw (the key, no newline) writes the header file $tmp/<name>.key and
# appends the key's secret part (what follows the last "_") to <secrets-file>
key_files() {
  local key
  key="$(cat "$tmp/$1.raw")"
  printf 'Authorization: Bearer %s\n' "$key" > "$tmp/$1.key"
  printf '%s\n' "${key##*_}" >> "$2"
}

# create_key <name> <org> <label> <permissions> <days> [secrets-file]: runs create-key and checks its three lines; keeps
# the key in $tmp/<name>.raw and $tmp/<name>.key; sets NEW_KID. Never prints the key.
create_key() {
  cli create-key --org "$2" --label "$3" --permissions "$4" --days "$5"
  expect_eq "create-key $1: exit code" "$CLI_EXIT" "0"
  local pattern
  pattern='^id ([a-z0-9]{16})'$'\n''key (authcore_([a-z0-9]{16})_([A-Za-z0-9]{43}))'$'\n''expires ([0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z)$'
  [[ "$CLI_OUT" =~ $pattern ]] || fail "create-key $1: the output is not exactly the lines id, key and expires"
  [[ "${BASH_REMATCH[1]}" == "${BASH_REMATCH[3]}" ]] || fail "create-key $1: the id line and the key name different ids"
  NEW_KID="${BASH_REMATCH[1]}"
  printf '%s' "${BASH_REMATCH[2]}" > "$tmp/$1.raw"
  CLI_OUT=""
  key_files "$1" "${6:-$tmp/secrets.txt}"
}

# random_key <name>: a key of the pattern that Auth-Core never issued, in $tmp/<name>.raw and $tmp/<name>.key
random_key() {
  python3 -c '
import secrets, string
low, mixed = string.ascii_lowercase + string.digits, string.ascii_letters + string.digits
print("authcore_" + "".join(secrets.choice(low) for _ in range(16)) + "_" + "".join(secrets.choice(mixed) for _ in range(43)), end="")
' | tr -d '\r' > "$tmp/$1.raw"
  key_files "$1" "$tmp/secrets.txt"
}

# changed_secret <from> <to>: the key of <from> with the last character of its secret part changed
changed_secret() {
  python3 -c 'import sys; k = sys.stdin.read().strip(); print(k[:-1] + ("B" if k[-1] == "A" else "A"), end="")' \
    < "$tmp/$1.raw" | tr -d '\r' > "$tmp/$2.raw"
  key_files "$2" "$tmp/secrets.txt"
}

# verify_direct <name> [header-file]: POST /auth/keys/verify on Auth-Core's own port with the key of <name> and
# client_ip 192.0.2.10 (a partition of its own), with the verifier header unless another header file is given
verify_direct() {
  python3 -c 'import json,sys; print(json.dumps({"key": sys.stdin.read().strip(), "client_ip": "192.0.2.10"}))' \
    < "$tmp/$1.raw" > "$tmp/verify.json"
  call_url POST "$AUTH_URL/auth/keys/verify" "$tmp/verify.json" "${2:-$tmp/verifier.hdr}"
}

# --- Step 1: the stack, the sample's settings, SEED and A's note -------------------------------------------------------
echo "bringing the stack up (the first build takes a few minutes)..."
"${compose[@]}" up -d --build > "$tmp/up.log" 2>&1 || { cat "$tmp/up.log" >&2; fail "step 1: docker compose up failed"; }
wait_ok "$BASE_URL/auth/health" 120 || fail "step 1: $BASE_URL/auth/health (Auth-Core through Caddy) did not return 200 within 120s"
wait_ok "$BASE_URL/api/health" 60 || fail "step 1: $BASE_URL/api/health (the sample through Caddy) did not return 200 within 60s"
wait_ok "$AUTH_URL/auth/health" 30 || fail "step 1: $AUTH_URL/auth/health (Auth-Core's own port) did not return 200"
call GET /auth/health
expect_status "step 1: GET /auth/health (Healthy: keys on and the verifier secret set)" 200 "Healthy"
SAMPLE_CONTAINER="$("${compose[@]}" ps -q notes-api)"
[[ -n "$SAMPLE_CONTAINER" ]] || fail "step 1: the notes-api service is not running"
# Only the named variables are read: the container's environment also holds the database URL.
sample_env() { docker inspect -f '{{range .Config.Env}}{{println .}}{{end}}' "$SAMPLE_CONTAINER" | tr -d '\r' | { grep -E "^$1=" || true; } | head -n1 | cut -d= -f2-; }
expect_eq "step 1: the sample's AUTH_KEY_VERIFY_URL" "$(sample_env AUTH_KEY_VERIFY_URL)" "http://auth:8080/auth/keys/verify"
[[ -n "$(sample_env FORWARDED_ALLOW_IPS)" ]] || fail "step 1: the sample's FORWARDED_ALLOW_IPS is not set"
VERIFIER="$(sample_env AUTH_API_KEYS_VERIFIER_SECRET)"
[[ -n "$VERIFIER" ]] || fail "step 1: the sample's AUTH_API_KEYS_VERIFIER_SECRET is not set"
[[ "$VERIFIER" == "$(env_get AUTH_API_KEYS_VERIFIER_SECRET)" ]] || fail "step 1: the sample's verifier secret is not the one of .env"
printf '%s\n' "$VERIFIER" > "$tmp/verifier.txt"
printf 'Auth-Core-Verifier: %s\n' "$VERIFIER" > "$tmp/verifier.hdr"
unset VERIFIER

login seed E2E_SEED_EMAIL E2E_SEED_PASSWORD
BODY="$(jwt_payload "$tmp/seed.auth")"
A="$(val 'd["org_id"]')"
uuid_or_fail "step 1: the id of company A" "$A"
json_body "$tmp/note-a.json" "{'text': os.environ['E2E_NOTE_TEXT']}"
call POST /api/notes "$tmp/note-a.json" "$tmp/seed.auth"
expect_status "step 1: SEED adds a note" 201
A_NOTE="$(val 'd["id"]')"
uuid_or_fail "step 1: the id of A's note" "$A_NOTE"
pass "step 1: the stack is Healthy; the sample has the verify address, the proxy's address and the verifier secret of .env; SEED added a note of A"

# --- Step 2: company B and a key that writes ---------------------------------------------------------------------------
cli create-org --name "E2E Keys $run"
expect_eq "step 2: create-org exit code" "$CLI_EXIT" "0"
[[ "$CLI_OUT" =~ $UUID_PATTERN ]] || fail "step 2: create-org printed more than the company id"
B="$CLI_OUT"
[[ "$B" != "$A" ]] || fail "step 2: companies A and B are the same"
create_key b "$B" "e2e writer $run" "notes:read,notes:write" 7
B_KID="$NEW_KID"
export E2E_B_KID="$B_KID"
json_body "$tmp/note-b.json" "{'text': os.environ['E2E_B_TEXT']}"
call POST /api/notes "$tmp/note-b.json" "$tmp/b.key"
expect_status "step 2: B's key adds a note" 201
B_NOTE="$(val 'd["id"]')"
uuid_or_fail "step 2: the id of B's note" "$B_NOTE"
export E2E_B_NOTE="$B_NOTE"
expect_eq "step 2: the author of B's note" "$(val 'd["author_sub"]')" "$B_KID"
call GET /api/notes "" "$tmp/b.key"
expect_status "step 2: B's key lists" 200
[[ "$(val '[n["id"] for n in d] == [os.environ["E2E_B_NOTE"]]')" == "True" ]] || fail "step 2: B's list is not exactly B's note"
pass "step 2: the CLI made company B and a key of B with notes:write; the key added a note recorded under its key id, and B's list holds only it"

# --- Step 3: the Goal sequence -------------------------------------------------------------------------------------------
create_key a "$A" "e2e reader $run" "notes:read" 7
A_KID="$NEW_KID"
export E2E_A_NOTE="$A_NOTE"
call GET /api/notes "" "$tmp/a.key"
expect_status "step 3: A's key lists" 200
[[ "$(val 'any(n["id"] == os.environ["E2E_A_NOTE"] for n in d) and not any(n["id"] == os.environ["E2E_B_NOTE"] for n in d)')" == "True" ]] \
  || fail "step 3: A's list does not hold A's note, or holds B's"
call GET "/api/notes/$B_NOTE" "" "$tmp/a.key"
expect_error "step 3: B's note with A's key" 404 not_found
call POST /api/notes "$tmp/note-a.json" "$tmp/a.key"
expect_error "step 3: A's key adds a note without notes:write" 403 forbidden
call DELETE /api/me "" "$tmp/a.key"
expect_unauthorized "step 3: DELETE /api/me with a key"
call DELETE /api/org "" "$tmp/a.key"
expect_unauthorized "step 3: DELETE /api/org with a key"
call GET /auth/me "" "$tmp/a.key"
expect_status "step 3: Auth-Core's /auth/me with a key" 401
cli revoke-key --key "$A_KID"
expect_eq "step 3: revoke-key exit code" "$CLI_EXIT" "0"
expect_eq "step 3: revoke-key output" "$CLI_OUT" "revoked $A_KID"
cli revoke-key --key "$A_KID"
expect_eq "step 3: second revoke-key exit code" "$CLI_EXIT" "0"
expect_eq "step 3: second revoke-key output" "$CLI_OUT" "already revoked $A_KID"
cli list-keys --org "$A"
expect_eq "step 3: list-keys exit code" "$CLI_EXIT" "0"
printf '%s\n' "$CLI_OUT" > "$tmp/list.txt"
expect_eq "step 3: the state list-keys shows for A's key" "$(awk -F'\t' -v id="$A_KID" '$1 == id { print $5 }' "$tmp/list.txt")" "revoked"
! grep -F -q -f "$tmp/secrets.txt" "$tmp/list.txt" || fail "step 3: list-keys printed a secret part"
echo "waiting 31 seconds: the sample may reuse Auth-Core's answer for 30..."
sleep 31
call GET /api/notes "" "$tmp/a.key"
expect_unauthorized "step 3: the revoked key 31 seconds later"
pass "step 3: the Goal sequence: A's key reads A's notes only, B's note is a 404, writing is 403, the people-only routes and Auth-Core's API are 401; revoked (and again: already revoked), listed as revoked, and refused 31 seconds later"

# --- Step 4: refusals that look the same ---------------------------------------------------------------------------------
create_key a2 "$A" "e2e second reader $run" "notes:read" 7
A2_KID="$NEW_KID"
export E2E_A2_KID="$A2_KID" E2E_A="$A"
call GET /api/notes "" "$tmp/a2.key"
expect_status "step 4: a second key of A" 200
changed_secret a2 a2x
call GET /api/notes "" "$tmp/a2x.key"
expect_unauthorized "step 4: the second key with a changed secret"
random_key unknown
call GET /api/notes "" "$tmp/unknown.key"
expect_unauthorized "step 4: a key Auth-Core never issued"
printf '%s' "authcore_short" > "$tmp/malformed.raw"
printf 'Authorization: Bearer authcore_short\n' > "$tmp/malformed.key"
call GET /api/notes "" "$tmp/malformed.key"
expect_unauthorized "step 4: a malformed key"
verify_direct a2
expect_status "step 4: verify of the active key" 200
[[ "$(val 'd["active"] is True and d["key_id"] == os.environ["E2E_A2_KID"] and d["org_id"] == os.environ["E2E_A"] and d["permissions"] == ["notes:read"] and 1 <= d["cache_for"] <= 30')" == "True" ]] \
  || fail "step 4: the answer for the active key is not the contract's"
verify_direct a2x
expect_status "step 4: verify of the changed secret" 200 '{"active":false}'
FIRST="$(fingerprint)"
for name in unknown malformed a; do
  verify_direct "$name"
  expect_status "step 4: verify of $name" 200 '{"active":false}'
  [[ "$(fingerprint)" == "$FIRST" ]] || fail "step 4: the answer for $name differs from the one for a changed secret (status, headers or body)"
done
printf 'X-Nothing: 1\n' > "$tmp/no-verifier.hdr"
verify_direct a2x "$tmp/no-verifier.hdr"
expect_error "step 4: verify without the verifier header" 401 invalid_verifier
printf 'X-Forwarded-For: 203.0.113.99\n' > "$tmp/forged-xff.hdr"
call GET /api/notes "" "$tmp/a2x.key" "$tmp/forged-xff.hdr"
expect_unauthorized "step 4: the changed secret with a forged X-Forwarded-For (step 6 reads its audit row)"
pass "step 4: a changed secret, an unknown key and a malformed string are each the sample's 401; at verify they and the revoked key get one identical active:false answer; no verifier header is 401 invalid_verifier"

# --- Step 5: never in the URL ----------------------------------------------------------------------------------------------
create_key q "$A" "e2e query $run" "notes:read" 1 "$tmp/query-secret.txt"
call GET /api/notes "" "$tmp/q.key"
expect_status "step 5: the key in the header" 200
Q_KEY="$(cat "$tmp/q.raw")"
call GET "/api/notes?access_token=$Q_KEY"
expect_unauthorized "step 5: the key as ?access_token="
call GET "/api/notes?key=$Q_KEY"
expect_unauthorized "step 5: the key as ?key="
unset Q_KEY
Q_KID="$NEW_KID"
cli revoke-key --key "$Q_KID"
expect_eq "step 5: revoke the query-string key" "$CLI_OUT" "revoked $Q_KID"
pass "step 5: a key in the query string (?access_token= and ?key=) is a 401; the same key in the header is a 200"

# --- Step 6: the end client's address reaches Auth-Core ------------------------------------------------------------------
addresses_of() { docker inspect -f '{{range .NetworkSettings.Networks}}{{println .IPAddress}}{{end}}' "$1" | tr -d '\r' | { grep -E '^[0-9a-f.:]+$' || true; }; }
PROXY_CONTAINER="$("${compose[@]}" ps -q caddy)"
[[ -n "$PROXY_CONTAINER" ]] || fail "step 6: the proxy (caddy) is not running"
addresses_of "$PROXY_CONTAINER" > "$tmp/proxy-addresses.txt"
addresses_of "$SAMPLE_CONTAINER" > "$tmp/notes-addresses.txt"
[[ -s "$tmp/proxy-addresses.txt" && -s "$tmp/notes-addresses.txt" ]] || fail "step 6: could not read the addresses of the proxy and the sample"
sql "SELECT client_ip, details->>'caller_ip' FROM audit_events WHERE kind = 'api_key.verification_refused' AND details->>'key_id' = '$A2_KID' AND details->>'reason' = 'wrong_secret'" \
  > "$tmp/refused-rows.txt"
from_sample=0
while read -r client caller; do
  [[ -n "$client" ]] || continue
  grep -F -x -q "$caller" "$tmp/notes-addresses.txt" || continue  # the direct calls of step 4 came from the host
  from_sample=$((from_sample + 1))
  [[ "$client" =~ ^[0-9a-f.:]+$ ]] || fail "step 6: the recorded end-client address is not one address"
  [[ "$client" != "203.0.113.99" ]] || fail "step 6: the recorded address is the one the client wrote into X-Forwarded-For"
  ! grep -F -x -q "$client" "$tmp/proxy-addresses.txt" || fail "step 6: the recorded address is the proxy's: uvicorn does not take the forwarded address"
  ! grep -F -x -q "$client" "$tmp/notes-addresses.txt" || fail "step 6: the recorded address is the sample's: it sends no client_ip"
done < "$tmp/refused-rows.txt"
(( from_sample >= 2 )) || fail "step 6: fewer than two wrong_secret rows of the changed key came from the sample (found $from_sample)"
pass "step 6: the address the sample sends for the end client is the one the proxy saw: not the proxy's, not the sample's, not a forged one"

# --- Step 7: expiry --------------------------------------------------------------------------------------------------------
create_key e "$A" "e2e expiring $run" "notes:read" 7
E_KID="$NEW_KID"
# Never used: no backend holds an answer for it. Its expiry moves one minute into the past, as if a week had gone by.
expect_eq "step 7: move the expiry into the past" \
  "$(sql "UPDATE \"ApiKeys\" SET \"ExpiresAt\" = now() - interval '1 minute' WHERE \"Id\" = '$E_KID' RETURNING \"Id\"")" "$E_KID"
call GET /api/notes "" "$tmp/e.key"
expect_unauthorized "step 7: the expired key at the sample"
LAST_HOST_REFUSAL=$SECONDS  # the last refused key from the host before step 8
verify_direct e
expect_status "step 7: verify of the expired key" 200 '{"active":false}'
[[ "$(fingerprint)" == "$FIRST" ]] || fail "step 7: the answer for an expired key differs from the other refusals"
cli list-keys --org "$A"
printf '%s\n' "$CLI_OUT" > "$tmp/list.txt"
expect_eq "step 7: the state list-keys shows for the expired key" "$(awk -F'\t' -v id="$E_KID" '$1 == id { print $5 }' "$tmp/list.txt")" "expired"
echo "waiting for the expiry recorder (it runs once a minute)..."
recorded=0
deadline=$((SECONDS + 120))
while (( SECONDS < deadline )); do
  if [[ "$(sql "SELECT count(*) FROM audit_events WHERE kind = 'api_key.expired' AND details->>'key_id' = '$E_KID'")" == "1" ]]; then
    recorded=1
    break
  fi
  sleep 5
done
[[ "$recorded" == "1" ]] || fail "step 7: no api_key.expired row for the expired key within 120s"
pass "step 7: a key past its expiry is refused at once (the same answer as every refusal), listed as expired, and the recorder wrote api_key.expired for it"

# --- Step 8: the refusal limit (last: the host stays limited for a minute) --------------------------------------------------
while (( SECONDS - LAST_HOST_REFUSAL < 61 )); do sleep 1; done  # the host's window holds no refusal of the earlier steps
for i in $(seq 1 12); do
  random_key "flood-$i"
  call GET /api/notes "" "$tmp/flood-$i.key"
  # The package counts refusals before it calls Auth-Core, so its own 429 answers here; Auth-Core's 429 for the same
  # end client is covered by the integration tests of Task 7 (criterion 13).
  if (( i <= 10 )); then
    expect_unauthorized "step 8: wrong key $i of 12"
  else
    expect_error "step 8: wrong key $i of 12" 429 too_many_requests
    [[ "$(header retry-after)" =~ ^[1-9][0-9]*$ ]] || fail "step 8: the 429 has no Retry-After in seconds"
  fi
done
INSIDE="$("${compose[@]}" exec -T notes-api python -c '
import sys, urllib.error, urllib.request
request = urllib.request.Request("http://caddy:8088/api/notes", headers={"Authorization": "Bearer " + sys.stdin.read().strip()})
try:
    print(urllib.request.urlopen(request, timeout=20).status)
except urllib.error.HTTPError as error:
    print(error.code)
' < "$tmp/b.raw" | tr -d '\r')" || fail "step 8: the call from inside the notes container failed"
expect_eq "step 8: B's key from another end-client address (the notes container, through the proxy)" "$INSIDE" "200"
pass "step 8: ten wrong keys from one address are 401, the 11th and 12th are 429 with Retry-After; a valid key from another address is 200"

# --- Step 9: the audit table -----------------------------------------------------------------------------------------------
for check in \
  "api_key.created:$A_KID" "api_key.created:$B_KID" "api_key.revoked:$A_KID" "api_key.revoked:$Q_KID" \
  "api_key.expired:$E_KID" "api_key.verification_refused:$A2_KID"; do
  kind="${check%%:*}"
  kid="${check#*:}"
  count="$(sql "SELECT count(*) FROM audit_events WHERE kind = '$kind' AND details->>'key_id' = '$kid'")"
  [[ "$count" =~ ^[1-9][0-9]*$ ]] || fail "step 9: no $kind row for the key $kid"
done
expect_eq "step 9: api_key.revoked rows of A's key (the second revoke writes nothing)" \
  "$(sql "SELECT count(*) FROM audit_events WHERE kind = 'api_key.revoked' AND details->>'key_id' = '$A_KID'")" "1"
sql "SELECT a::text FROM audit_events a" > "$tmp/audit.txt"
[[ -s "$tmp/audit.txt" ]] || fail "step 9: could not read the audit table"
! grep -F -q -f "$tmp/secrets.txt" "$tmp/audit.txt" || fail "step 9: an audit row holds a secret part of a key"
! grep -F -q -f "$tmp/query-secret.txt" "$tmp/audit.txt" || fail "step 9: an audit row holds the secret part of the query-string key"
! grep -F -q -f "$tmp/verifier.txt" "$tmp/audit.txt" || fail "step 9: an audit row holds the verifier secret"
pass "step 9: the audit table holds the four kinds for this run's keys, and no row holds a secret part or the verifier secret"

# --- Step 10: the logs -----------------------------------------------------------------------------------------------------
"${compose[@]}" config --services | tr -d '\r' > "$tmp/services.txt"
[[ -s "$tmp/services.txt" ]] || fail "step 10: compose lists no service"
while read -r service; do
  [[ -n "$service" ]] || continue
  "${compose[@]}" logs --no-color "$service" > "$tmp/service.log" 2>&1 || fail "step 10: could not read the log of $service"
  ! grep -F -q -f "$tmp/secrets.txt" "$tmp/service.log" || fail "step 10: the log of $service holds a secret part of a key"
  ! grep -F -q -f "$tmp/verifier.txt" "$tmp/service.log" || fail "step 10: the log of $service holds the verifier secret"
  if [[ "$service" != "notes-api" ]]; then  # uvicorn's access log records the URL of step 5, query string included (D42)
    ! grep -F -q -f "$tmp/query-secret.txt" "$tmp/service.log" || fail "step 10: the log of $service holds the query-string key"
  fi
done < "$tmp/services.txt"
pass "step 10: no service's log holds a secret part of a key or the verifier secret"

echo "ALL PASS"
```

Teeth (each once, on the running stack, then undo):
- Remove `allow_keys=True` from `list_notes` and rebuild the sample (`docker compose ... up -d --build notes-api`): step 2
  fails (B's list is a 401), proving the script reaches the sample's key path.
- Set `FORWARDED_ALLOW_IPS` to `127.0.0.1` in the overlay and recreate the sample: step 6 fails ("the recorded address is
  the proxy's").
- Put `AUTH_API_KEYS_REFUSALS_PER_MINUTE=20` in `.env`: the script stops before step 1 with its message.

- [ ] **Step 4: Run**

```
dotnet build Auth-Core.slnx -warnaserror -v q -nologo -maxcpucount:2
dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*ApiKeyShippedFilesTests" -maxThreads 2
bash -n scripts/e2e-api-keys.sh
python -c "import sys; d = open('scripts/e2e-api-keys.sh','rb').read(); sys.exit('CR in the script' if b'\r' in d else 0)"
```

Then on a clean stack, from Git Bash at the repo root (copy the two new lines of `.env.example` into the local `.env`
first if it predates Task 11):

```
export COMPOSE_PROJECT_NAME=auth-core-notes
docker compose -f deploy/docker-compose.yml -f samples/notes-api/compose.yml -f tests/Auth.FakeOidc/compose.yml --env-file .env down -v
scripts/e2e-notes.sh
scripts/e2e-api-keys.sh
docker compose -f deploy/docker-compose.yml -f samples/notes-api/compose.yml -f tests/Auth.FakeOidc/compose.yml --env-file .env down -v
```

Expected: `ApiKeyShippedFilesTests` green (six cases); `e2e-notes.sh` and `e2e-api-keys.sh` each print `ALL PASS`; the
second runs on the stack the first left, so both scripts hold together. A failing step that the implementer cannot
attribute to the diff (for example a header that differs between two `active:false` answers, or a secret in a log) is
a stop condition: report the step's message, do not loosen the check.

- [ ] **Step 5: Hand back** uncommitted, with the unicode scan of both files. Proposed subject:
  `test(e2e): scripts/e2e-api-keys.sh runs the API keys sequence on the notes stack`

### Task 13: Docs, gitleaks rule, CHANGELOG, check-docs

**Files**
- Create: `.gitleaks.toml` (LF), `docs/operations/api-keys.md` (CRLF),
  `tests/Auth.IntegrationTests/ApiKeyDocsTests.cs` (CRLF)
- Modify: `scripts/secret-scan.sh` (LF), `scripts/check-docs.py` (LF, the `DOCUMENTS` list only),
  `docs/security/threat-model.md`, `docs/integration/python-fastapi.md`, `docs/deployment/vps.md`, `CHANGELOG.md`,
  `README.md`, `docs/decisions-log.md` (all CRLF); `.gitleaksignore` only if Step 11 says so
- Must not touch: the ADRs and `docs/design.md` (they came with the spec; the test of Step 1 only reads them), the spec,
  any code under `src/`, `clients/` or `samples/`.

**Why this task depends on Task 12:** `check-docs.py` checks that every backticked path exists, and the documents
below name `scripts/e2e-api-keys.sh`.

**Decisions of this task**
- The changelog entry goes under `## Unreleased` (D27): the release renames the heading and bumps the version.
- `AUTH_KEY_VERIFY_URL` is a setting of the sample, not of Auth-Core: it is in neither production file, so the
  documents that `check-docs.py` reads (`vps.md`, the new operator page, the README, the changelog, the threat model)
  never put it in backticks. The FastAPI guide is not in that list and may.
- The secret scan runs every gitleaks call with one set of flags (`FLAGS`, which holds `--config`), and the self-test
  uses the same set. So the self-test fails if the configuration is ever dropped from the flags.
- The self-test builds its key and its private key at run time from `/dev/urandom`; neither is ever written in a file of
  the repository, and the script's own text matches neither rule (`%s` stands where the words of a PEM header would be).

- [ ] **Step 1: Write the failing test**

`tests/Auth.IntegrationTests/ApiKeyDocsTests.cs` (CRLF):

```csharp
using System.Text.RegularExpressions;
using Auth.Server.ApiKeys;

namespace Auth.IntegrationTests;

/// <summary>Spec 0020, criterion 25: the documents, the gitleaks rule and the secret scan that ship with API keys, read as they are.</summary>
public sealed class ApiKeyDocsTests
{
    private const string KeyPattern = "authcore_[a-z0-9]{16}_[A-Za-z0-9]{43}";

    private static readonly string[] Threats =
    [
        "A leaked key", "Guessing a key", "Replay after revocation", "A key used against another company",
        "A key used on people-only endpoints", "Log exposure", "The verification endpoint as an oracle",
        "A leaked verifier secret", "A flood of refusals", "An operator mistake",
    ];

    private static readonly string[] Kinds = ["api_key.created", "api_key.revoked", "api_key.expired", "api_key.verification_refused"];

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

    private static string Read(string relative) =>
        File.ReadAllText(RepositoryFile(relative)).Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>From the heading line to the next heading of the same level (or the end of the text).</summary>
    private static string Section(string text, string heading)
    {
        var start = text.IndexOf("\n" + heading + "\n", StringComparison.Ordinal);
        Assert.True(start >= 0, $"no heading: {heading}");
        var marker = "\n" + heading[..(heading.IndexOf(' ', StringComparison.Ordinal) + 1)];
        var end = text.IndexOf(marker, start + heading.Length + 1, StringComparison.Ordinal);
        return end < 0 ? text[start..] : text[start..end];
    }

    [Fact]
    public void Adr_0005_is_accepted_and_adr_0003_and_the_design_point_to_it()   // spec 0020 → Documents
    {
        Assert.Contains("- **Status:** Accepted", Read("docs/adr/0005-api-keys-verified-by-introspection.md"), StringComparison.Ordinal);
        Assert.Contains("[ADR 0005](0005-api-keys-verified-by-introspection.md)", Read("docs/adr/0003-openiddict-jwt-tokens.md"), StringComparison.Ordinal);
        Assert.Contains("ADR 0005", Read("docs/design.md"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_threat_model_has_the_api_keys_section_with_every_row_the_spec_names()   // spec 0020 → Documents
    {
        var model = Read("docs/security/threat-model.md");
        var section = Section(model, "## API keys");

        Assert.All(Threats, threat => Assert.Contains($"| {threat} |", section, StringComparison.Ordinal));
        Assert.Contains("The audit log: 37 kinds", model, StringComparison.Ordinal);
        Assert.DoesNotContain("33 kinds", model, StringComparison.Ordinal);
        Assert.Contains("POST /auth/keys/verify", Section(model, "## The elements and their boundaries"), StringComparison.Ordinal);
        var cli = Section(model, "## Operator CLI");
        Assert.All(new[] { "`create-key`", "`revoke-key`", "`list-keys`" }, command => Assert.Contains(command, cli, StringComparison.Ordinal));
        var residual = Section(model, "## Residual risks");
        Assert.Contains("74 to 81 are spec 0020's", residual, StringComparison.Ordinal);
        Assert.Contains("\n81. **", residual, StringComparison.Ordinal);
    }

    [Fact]
    public void The_fastapi_guide_has_the_api_keys_section_before_the_check()   // spec 0020 → Documents
    {
        var guide = Read("docs/integration/python-fastapi.md");
        var section = Section(guide, "## API keys for programs (spec 0020)");

        foreach (var name in new[] { "allow_keys=True", "current_caller", "is_key", "cache_for", "client_ip", "--proxy-headers", "FORWARDED_ALLOW_IPS", "Auth-Core-Verifier", "key_cache", "MCP" })
        {
            Assert.Contains(name, section, StringComparison.Ordinal);
        }

        Assert.True(guide.IndexOf("\n## API keys for programs (spec 0020)\n", StringComparison.Ordinal)
            < guide.IndexOf("\n## Check that it works\n", StringComparison.Ordinal));
    }

    [Fact]
    public void The_operator_page_gives_the_regex_and_every_create_key_runs_with_rm()   // spec 0020 → Operator CLI, The key
    {
        var page = Read("docs/operations/api-keys.md");
        Assert.Contains(KeyPattern, page, StringComparison.Ordinal);

        var runs = new[] { page, Read("docs/deployment/vps.md") }
            .SelectMany(text => text.Split('\n'))
            .Where(line => line.Contains("admin create-key --org", StringComparison.Ordinal))
            .ToList();
        Assert.True(runs.Count >= 2);   // one on the operator page, one in the deployment guide
        Assert.All(runs, line => Assert.Contains("run --rm -T ", line, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("docs/operations/api-keys.md")]
    [InlineData("docs/integration/python-fastapi.md")]
    [InlineData("docs/security/threat-model.md")]
    [InlineData("docs/deployment/vps.md")]
    [InlineData("CHANGELOG.md")]
    [InlineData("README.md")]
    [InlineData("docs/superpowers/specs/0020-api-keys-for-programs.md")]
    [InlineData("docs/superpowers/plans/0020-api-keys-for-programs.md")]
    [InlineData("docs/superpowers/plans/0020-acceptance-map.md")]
    public void No_document_of_the_feature_holds_a_whole_key(string relative)   // spec 0020 → The key
    {
        var text = Read(relative).Replace(KeyPattern, "", StringComparison.Ordinal);   // the regex itself may be quoted

        Assert.DoesNotMatch(new Regex(KeyPattern), text);
    }

    [Fact]
    public void The_gitleaks_rule_keeps_the_default_rules_and_finds_a_new_key()   // spec 0020 → The key; criterion 25
    {
        var config = Read(".gitleaks.toml");

        Assert.Matches(new Regex(@"^\[extend\]\nuseDefault = true$", RegexOptions.Multiline), config);
        Assert.Contains("id = \"authcore-api-key\"", config, StringComparison.Ordinal);
        var pattern = Regex.Match(config, "^regex = '''(.+)'''$", RegexOptions.Multiline).Groups[1].Value;
        Assert.Equal(KeyPattern, pattern);
        Assert.Matches(new Regex("^" + pattern + "$"), ApiKeyFormat.NewKey().Key);
        Assert.DoesNotContain("\r", File.ReadAllText(RepositoryFile(".gitleaks.toml")), StringComparison.Ordinal);
    }

    [Fact]
    public void The_secret_scan_runs_every_call_with_the_configuration_and_tests_it_first()   // criterion 25
    {
        var raw = File.ReadAllText(RepositoryFile("scripts/secret-scan.sh"));
        Assert.DoesNotContain("\r", raw, StringComparison.Ordinal);
        var script = raw;

        Assert.Contains("cp \"$root/.gitleaks.toml\" \"$scratch/ignore/gitleaks.toml\"", script, StringComparison.Ordinal);
        Assert.Contains("FLAGS=(--config /ignore/gitleaks.toml ", script, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Matches(script, Regex.Escape("\"${FLAGS[@]}\"")).Count);   // the self-test and scan()
        Assert.Contains("'\"RuleID\": \"authcore-api-key\"'", script, StringComparison.Ordinal);
        Assert.Contains("'\"RuleID\": \"private-key\"'", script, StringComparison.Ordinal);
        var selfTest = script.IndexOf("\nself_test\n", StringComparison.Ordinal);
        Assert.True(selfTest >= 0 && selfTest < script.IndexOf("\nscan \"the history\"", StringComparison.Ordinal));
    }

    [Fact]
    public void The_changelog_names_the_four_audit_kinds_under_unreleased()   // spec 0020 → Documents (D27)
    {
        var changelog = Read("CHANGELOG.md");
        var unreleased = Section(changelog, "## Unreleased");

        Assert.All(Kinds, kind => Assert.Contains($"`{kind}`", unreleased, StringComparison.Ordinal));
        Assert.True(changelog.IndexOf("\n## Unreleased\n", StringComparison.Ordinal) < changelog.IndexOf("\n## 0.4.0 - ", StringComparison.Ordinal));
    }

    [Fact]
    public void The_deployment_guide_lists_the_two_settings_and_the_three_commands()   // spec 0020 → Configuration, Documents
    {
        var guide = Read("docs/deployment/vps.md");

        foreach (var text in new[]
                 {
                     "`AUTH_API_KEYS_VERIFIER_SECRET`", "`AUTH_API_KEYS_REFUSALS_PER_MINUTE`", "admin create-key --org", "admin list-keys --org",
                     "admin revoke-key --key", "../operations/api-keys.md", "### API keys for programs (optional)",
                 })
        {
            Assert.Contains(text, guide, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_readme_lists_api_keys_and_qualifies_the_per_call_sentence()   // spec 0020 → Documents
    {
        var readme = Read("README.md");

        Assert.Contains("- **API keys for programs.**", readme, StringComparison.Ordinal);
        Assert.Contains("](docs/operations/api-keys.md)", readme, StringComparison.Ordinal);
        Assert.DoesNotContain("Auth-Core is not in the path of every API call.", readme, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_docs_reads_the_operator_page_and_the_log_holds_the_plans_decisions()   // spec 0020 → Documents
    {
        Assert.Contains("\"docs/operations/api-keys.md\",", Read("scripts/check-docs.py"), StringComparison.Ordinal);
        var log = Read("docs/decisions-log.md");
        Assert.Contains("\n### D14. ", log, StringComparison.Ordinal);
        Assert.Contains("(plan 0020, D", log, StringComparison.Ordinal);
    }
}
```

Run (red: the files and sections do not exist yet; the ADR test is green already):

```
dotnet build Auth-Core.slnx -warnaserror -v q -nologo -maxcpucount:2
dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*ApiKeyDocsTests" -maxThreads 2
```

Expected: 19 cases, 8 green on this commit (the ADR test and seven of the nine theory rows; the operator page and the
acceptance map do not exist yet), 10 red. If the ADR test is red, stop and report: the spec's files are not as this plan
read them.

- [ ] **Step 2: `.gitleaks.toml`** (new, LF, at the repository root):

```toml
# The configuration of the secret scan (scripts/secret-scan.sh passes it to gitleaks with --config).
# The default rules of gitleaks stay on; spec 0020 adds one for Auth-Core's API keys, whose shape is fixed:
# the prefix authcore_, a 16-character id, an underscore, a 43-character secret. A product's own scanner can use the same regex.
title = "Auth-Core"

[extend]
useDefault = true

[[rules]]
id = "authcore-api-key"
description = "An Auth-Core API key (spec 0020)"
regex = '''authcore_[a-z0-9]{16}_[A-Za-z0-9]{43}'''
keywords = ["authcore_"]
```

- [ ] **Step 3: `scripts/secret-scan.sh`** (LF; edit with the Edit tool, never `sed -i`). Five edits:

(a) The header. Replace

```
# The secret scan of spec 0008 (criterion 17): gitleaks v8.30.1, pinned by digest, in a container. It reads the repository and writes
# nothing but its two reports, in a scratch directory that is removed on exit. The text of a finding is redacted, and never printed.
#
#   1. the committed history of every branch and tag (what is published), and not the local refs that are never pushed (backup refs, the stash);
```

with

```
# The secret scan of spec 0008 (criterion 17): gitleaks v8.30.1, pinned by digest, in a container. It reads the repository and writes
# nothing but its reports, in a scratch directory that is removed on exit. The text of a finding is redacted, and never printed.
# Every run reads .gitleaks.toml: the default rules of gitleaks and the rule of spec 0020 for Auth-Core's API keys.
#
#   0. a self-test (spec 0020, criterion 25): an API key and a private key, made at run time in the scratch directory, must both be
#      found, so the rule of .gitleaks.toml and the default rules both run;
#   1. the committed history of every branch and tag (what is published), and not the local refs that are never pushed (backup refs, the stash);
```

(b) The scratch directories and the configuration. Replace

```
mkdir -p "$scratch/out" "$scratch/tree" "$scratch/ignore"
```

with

```
mkdir -p "$scratch/out" "$scratch/tree" "$scratch/ignore" "$scratch/planted"
cp "$root/.gitleaks.toml" "$scratch/ignore/gitleaks.toml"
: > "$scratch/ignore/none"
```

(c) The flags and the self-test. Replace

```
status=0
scan() { # scan <label> <report> <ignore list> <docker args and gitleaks command...>: findings make gitleaks exit 2, any other non-zero is an error
```

with

```
# The flags of every gitleaks run: the repository's rules, the text of a finding redacted, findings as exit code 2.
FLAGS=(--config /ignore/gitleaks.toml --redact --no-banner --exit-code 2)

# Random text from a set of characters, made at run time: no key is ever written in a file of the repository.
random_text() { LC_ALL=C tr -dc "$1" < /dev/urandom | head -c "$2" || true; }

self_test() { # an API key and a private key planted in a scratch directory must both be found, with the flags of every scan
  local body code=0
  printf 'AUTH_CORE_KEY=authcore_%s_%s\n' "$(random_text 'a-z0-9' 16)" "$(random_text 'A-Za-z0-9' 43)" > "$scratch/planted/program.txt"
  body="$(random_text 'A-Za-z0-9' 192)"
  printf -- '-----BEGIN %s PRIVATE KEY-----\n%s\n%s\n%s\n-----END %s PRIVATE KEY-----\n' \
    RSA "${body:0:64}" "${body:64:64}" "${body:128:64}" RSA > "$scratch/planted/server.txt"
  MSYS_NO_PATHCONV=1 docker run --rm \
    -v "$(host_path "$scratch/ignore"):/ignore:ro" -v "$(host_path "$scratch/out"):/out" -v "$(host_path "$scratch/planted"):/work:ro" \
    "$IMAGE" dir /work "${FLAGS[@]}" --gitleaks-ignore-path /ignore/none --report-format json --report-path /out/planted.json \
    > "$scratch/planted.log" 2>&1 || code=$?
  if [ "$code" -eq 2 ] && grep -q '"RuleID": "authcore-api-key"' "$scratch/out/planted.json" \
    && grep -q '"RuleID": "private-key"' "$scratch/out/planted.json"; then
    echo "PASS the self-test: a planted API key and a planted private key are both found"
  else
    cat "$scratch/planted.log" >&2
    echo "FAIL the self-test: the planted API key and private key were not both found (exit $code)" >&2
    exit 1
  fi
}

status=0
scan() { # scan <label> <report> <ignore list> <docker args and gitleaks command...>: findings make gitleaks exit 2, any other non-zero is an error
```

(d) The flags in `scan()`. Replace

```
    --redact --no-banner --exit-code 2 --gitleaks-ignore-path "/ignore/$ignore" --report-format json --report-path "/out/$report" \
```

with

```
    "${FLAGS[@]}" --gitleaks-ignore-path "/ignore/$ignore" --report-format json --report-path "/out/$report" \
```

(e) Run the self-test first. Replace

```
scan "the history" history.json history \
```

with

```
self_test
scan "the history" history.json history \
```

- [ ] **Step 4: `docs/operations/api-keys.md`** (new, CRLF). The whole file:

````markdown
# API keys for programs

Spec 0020. A company's program (a script, a scheduled job, an MCP client) calls your product's backend with a long-lived
API key instead of a person's sign-in. You issue the key from the CLI, for one company, with the permissions it needs and
an expiry, and hand it to the company. Your backend asks Auth-Core whether the key is active and learns the company, the
permissions and the expiry ([ADR 0005](../adr/0005-api-keys-verified-by-introspection.md)). A key reaches only the
endpoints of your product whose code accepts keys; Auth-Core's own endpoints refuse it.

Off unless your manifest turns it on. Off, Auth-Core answers exactly as 0.4.0 did.

`$C` below is the compose command of the [deployment guide](../deployment/vps.md):
`docker compose -p auth-core-prod -f deploy/docker-compose.prod.yml --env-file .env`.

## Turn it on

1. In your manifest:

   ```yaml
   api_keys:
     enabled: true
     max_lifetime_days: 90    # optional: the longest --days a key may get, 1 to 365; 90 when absent
   ```

2. In `.env`, the **verifier secret**: what your backend presents when it asks Auth-Core about a key.

   ```bash
   openssl rand -base64 48    # put the output after AUTH_API_KEYS_VERIFIER_SECRET=
   ```

   Give your backend the same value (the Python package's `key_verifier_secret`). It must be at least 32 characters
   with at least 16 different ones, printable, with no spaces. Keep it like a database password: it is in Auth-Core's
   `.env` and your backend's environment, nowhere else.
3. Run `$C up -d` (a restart does not read `.env` again). `/auth/health` answers `Healthy`. With keys on and no valid
   verifier secret it answers `Degraded`, the log names the setting, and every verification answers
   `503 {"error":"api_keys_unavailable"}`. People's sign-in is not affected either way.
4. Configure your backend: [the FastAPI guide](../integration/python-fastapi.md), "API keys for programs (spec 0020)".
   It calls Auth-Core on its internal address (in compose, `http://auth:8080/auth/keys/verify`), not through the proxy.

`AUTH_API_KEYS_REFUSALS_PER_MINUTE` is how many refused keys one end-client address may present a minute before it gets
`429` (blank means 10; a whole number from 1 to 10000; any other value stops the start).

## Issue a key

```bash
$C run --rm -T --no-deps auth admin create-key --org <company id> --label "nightly import" --permissions notes:read,notes:write --days 90
```

It prints three lines, and the key only this once:

```
id k3v9q2m8x1c7d4f0
key authcore_k3v9q2m8x1c7d4f0_...
expires 2027-03-04T10:00:00Z
```

- **Always `--rm`.** Without it the stopped container keeps its output, the key included, in its log until the
  container is removed. If you forgot it, remove the container (`docker ps -a` lists it, then `docker rm`), or revoke
  the key and issue another.
- The permissions are names of your manifest's catalog, comma-separated. The four built-in ones (`members:manage`,
  `roles:manage`, `org:manage`, `org:delete`) and `"*"` cannot be given: they guard Auth-Core's own API, which never
  accepts a key.
- A key belongs to one company. A personal space cannot have one.
- Refusals (on stderr, exit code `1`): `api_keys_disabled` (the manifest has keys off), `not_found` (no such company,
  or a personal space), `invalid_label`, `invalid_permissions`, `invalid_lifetime` (`--days` from 1 to
  `max_lifetime_days`). A refused command writes nothing.

## Hand it over

Give the key to the company the way you would give a password: a password manager's share, or a channel that does not
keep it. Not in a ticket, a chat history or a mail you keep. The company's program sends it in one header,
`Authorization: Bearer <key>`, and never in a URL: a URL lands in access logs (the product refuses a key there, but the
log line stays). A lost key is not recoverable: Auth-Core keeps only its SHA-256. Issue a new one and revoke the old.

## List the keys of a company

```bash
$C run --rm -T --no-deps auth admin list-keys --org <company id>
```

One line per key, newest first, separated by tabs: the key id, the label, the permissions, the expiry and the state
(`active`, `expired` or `revoked`). Never the key or its hash. It works with the feature off too.

## Revoke a key

```bash
$C run --rm -T --no-deps auth admin revoke-key --key <key id>
```

It prints `revoked <key id>`; a second time it prints `already revoked <key id>` and writes nothing. It works with the
feature off too, so you can always stop a key. Give the key id, never the whole key: a whole key is `not_found` (and is
not printed), but it is now in your shell's history.

## What your backend sees, and when a change reaches it

For an active key the answer holds the key id, the company id, the permissions, the expiry and `cache_for`: how many
seconds the backend may reuse the answer (30 at most, fewer near the expiry).

- **Revoked:** refused at Auth-Core at once, and at your backend **within 30 seconds**.
- **Expired:** refused at its expiry; the backend never reuses an answer past it. The audit row `api_key.expired` is
  written within about a minute.
- **A permission removed from the manifest** stops being granted to every key at the next verification after
  `$C restart auth`; the keys stay active with the permissions that are left.
- **Feature turned off** (`enabled: false` and `$C restart auth`): every key stops at once; they stay listed. Turning it
  on again makes the keys that have not expired or been revoked work again, so revoke the ones you no longer want first.

## Find a leaked key

Every key matches this regular expression, so a secret scanner can find one:

```
authcore_[a-z0-9]{16}_[A-Za-z0-9]{43}
```

This repository's scanner has it as a rule (`.gitleaks.toml`); add it to your own. A key found where it should not be:
revoke it at once (its id is the 16 characters after `authcore_`), issue a new one, and read the audit rows of the old
one.

## The audit trail

With `auth_psql` from the [backup runbook](backup.md):

```sql
SELECT occurred_at, kind, org_id, client_ip, details
FROM audit_events
WHERE kind LIKE 'api_key.%'
ORDER BY occurred_at DESC LIMIT 200;
```

`api_key.created`, `api_key.revoked` and `api_key.expired` carry `details.key_id`. `api_key.verification_refused` has the
end client's address in `client_ip`, your backend's in `details.caller_ip`, and the reason in `details.reason`
(`malformed`, `unknown`, `wrong_secret`, `revoked`, `expired` or `invalid_verifier`); your backend never sees the reason.
Many `wrong_secret` rows for one key id mean someone holds the id and is guessing; many `revoked` rows mean a program
still uses a revoked key.

## Change the verifier secret

Generate a new one, put it in Auth-Core's `.env` and in your backend's environment, then run `$C up -d` and restart the
backend. Between the two, Auth-Core answers your backend `401 invalid_verifier` and the backend answers programs `503`:
keep the gap short. People are not affected.
````

- [ ] **Step 5: `docs/security/threat-model.md`** (CRLF; the Edit tool). Seven edits.

(a) The introduction. Replace

```
and one account in several companies with switching between them ([spec 0015](../superpowers/specs/0015-multiple-companies.md)).
```

with

```
and one account in several companies with switching between them ([spec 0015](../superpowers/specs/0015-multiple-companies.md)). It also covers the API keys that a company's programs use at a product backend ([spec 0020](../superpowers/specs/0020-api-keys-for-programs.md)).
```

(b) The assets. After the row `| The audit log | The only record of who did what |` add

```
| The API keys and the verifier secret | A key is its company's program, with the permissions it was given, at every product endpoint that accepts keys, until it expires or is revoked; the verifier secret lets its holder ask whether a key is live |
```

(c) The diagram. After the line ` Product backend ──https GET /auth/.well-known/jwks.json──┘` add

```
 Product backend ──http POST /auth/keys/verify, internal address, Auth-Core-Verifier──> Auth-Core (spec 0020)
```

and in the paragraph under the diagram replace

```
and the browser's round trip through them (spec 0011).
```

with

```
and the browser's round trip through them (spec 0011), and, with API keys on, the product backend to Auth-Core's verification endpoint (the verifier secret; spec 0020).
```

(d) The R row of "Auth-Core": replace `The audit log: 33 kinds` with `The audit log: 37 kinds`.

(e) The "Operator CLI" table. Replace

```
the development seeder's company is recorded with `"via": "seed"` (`AuditCompanyFlowsTests`) | The operator is not bound by rule 1 |
```

with

```
the development seeder's company is recorded with `"via": "seed"` (`AuditCompanyFlowsTests`); `create-key` refuses a personal space, an unknown or built-in permission, `"*"` and a lifetime over the manifest's maximum, `revoke-key` and `list-keys` work with keys off, and all three are recorded with `"via": "cli"` (`ApiKeyCliRefusalTests`, `ApiKeyCliTests`; spec 0020) | The operator is not bound by rule 1. A key issued to the wrong company works there until it is revoked |
```

and replace

```
| I | Secrets in its output | It prints no connection string or exception text, only `error: <code>` or `error: failed (<exception type>)` and the service's own warnings | |
```

with

```
| I | Secrets in its output | It prints no connection string or exception text, only `error: <code>` or `error: failed (<exception type>)` and the service's own warnings. `create-key` prints the new key once; no other command, log line or audit field holds it, and `list-keys` prints neither the key nor its hash (spec 0020) | Without `--rm`, the stopped container of `create-key` keeps the key in its log (residual risk 79) |
```

(f) The new section. Before the line `## Sign-in with Google, Microsoft and GitHub` insert (followed by one blank line):

```
## API keys

Spec 0020, on only when the manifest's `api_keys` block turns it on ([ADR 0005](../adr/0005-api-keys-verified-by-introspection.md)). The operator issues a
key for one company with `create-key`; the company's program sends it as a bearer value to a product backend; the backend asks Auth-Core at
`POST /auth/keys/verify`, on the internal address, with the verifier secret and the end client's address, and reuses the answer for at most 30
seconds. A key is `authcore_`, a 16-character id, an underscore and a 43-character secret (256 bits); Auth-Core stores the id and the SHA-256
of the whole key. The operator's page is [`api-keys.md`](../operations/api-keys.md).

| | Threat | Mitigation | Residual |
| --- | --- | --- | --- |
| S | A leaked key | Printed once by the CLI and stored only as its SHA-256; it expires (at most `max_lifetime_days`, 90 by default, 365 at most) and `revoke-key` stops it; the `authcore_` prefix and the repository's gitleaks rule let scanners find it (`.gitleaks.toml`, the self-test of `scripts/secret-scan.sh`), and the operator page gives the regex for a product's own scanner | Until it is revoked or expires, a leaked key is its company's program at every product endpoint that accepts keys (residual risk 75) |
| S | Guessing a key | 256 bits of secret from the system's random source; the id in the key is looked up and the hash compared with `FixedTimeEquals`, with a dummy hash for an unknown id and for a malformed key, so every refusal does the same work and takes about as long (`ApiKeyTimingTests`); 10 refusals a minute per end-client address at Auth-Core and in the package (`ApiKeyRefusalLimitTests`) | |
| S | Replay after revocation | Revocation and expiry act at once at Auth-Core (`ApiKeyVerifyTests`); the package reuses an answer for at most 30 seconds from the moment it asked, never past the key's expiry, and never while Auth-Core is down | A revoked key still works at a backend for up to 30 seconds (residual risk 74) |
| S | A leaked verifier secret | It lives only in Auth-Core's and the backend's environment and is never logged or written in a row (`ApiKeyLogTests`, `ApiKeyAuditTests`); compared by SHA-256 in fixed time before the body is read; 10 wrong secrets a minute per caller address, while the right one is never limited (`ApiKeyVerifierHeaderTests`) | Its holder can ask whether a key it already has is live and choose the client address of the refusal rows; it gets no key and no access (residual risk 78) |
| T | An answer changed on the way | The backend calls Auth-Core on the private network of the compose project; the package accepts only an answer that is the contract, with `key_id` equal to the key's own id, else `503 auth_unavailable` | A backend that calls Auth-Core over plain HTTP across a network it does not control can be fed a forged answer: call it on the internal address, or over HTTPS |
| E | A key used against another company | The answer names the key's company; the package's principal carries only that `org_id`; the product filters by it as it does for a person (guide step 5); the notes sample answers `404` for another company's note (`test_api_keys.py` of the sample) | A product that forgets the filter leaks across companies, as it would for a person |
| E | A key used on people-only endpoints | A key is not a JWT: every endpoint of Auth-Core that requires authorization refuses it as a malformed token and never reads the key table (`ApiKeyReachTests`, enumerated from the endpoint data source); Auth-Core never issues a token for a key; the built-in permissions and `"*"` cannot be given to a key; the package refuses a key on every route that does not accept keys, without calling Auth-Core | |
| I | Log exposure | No answer, log line or audit field holds a key, its secret part, its hash or the verifier secret, at any level, OpenIddict's included (`ApiKeyLogTests`, `ApiKeyAuditTests`, the package's log test); the package keys its cache by the key's SHA-256 and logs a refused key by reason only; a key is read from the `Authorization` header only, never from a URL | A program that puts its key in a URL leaves it in the access logs of the proxy and the product (uvicorn's access log included), although it is refused there (residual risk 81) |
| I | The verification endpoint as an oracle | It needs the verifier secret before it reads the body; `active: false` has the same status, headers and body for every reason (`ApiKeyVerifyRefusalTests`) and takes about the same time; the reason is in the audit row only; with the feature off the path answers as any unmapped path (`ApiKeyFeatureOffTests`) | |
| D | A flood of refusals | The refusal limit reserves a slot of the end client's partition before any lookup or hash, so parallel requests cannot pass it together (`ApiKeyRefusalLimitTests`); the package applies the same limit before it calls, and holds back a client that Auth-Core answered `429` until its `Retry-After`; the path has no per-caller policy, so one end client's flood does not lock out the others (`ApiKeyRateLimitTests`) | Many attacker addresses each get the limit (residual risk 76); a backend that reports the wrong end-client address breaks the partitions (residual risk 77) |
| D | Auth-Core unreachable for keys | The package answers a key `503 auth_unavailable`, never uses an answer past its time, and keeps checking people's tokens offline | Programs stop within 30 seconds of Auth-Core going down; people do not |
| R | An operator mistake | `create-key` refuses a personal space, built-in permissions, `"*"`, unknown permissions and a lifetime over the maximum (`ApiKeyCliRefusalTests`); every command is recorded with `"via": "cli"`; `revoke-key` works even with the feature off; `list-keys` shows each key's state; the four kinds `api_key.created`, `api_key.revoked`, `api_key.expired` and `api_key.verification_refused` record the life of every key | A key with too many permissions or for the wrong company works until it is revoked; `create-key` without `--rm` (residual risk 79) |
```

(g) The residual risks. In the paragraph under `## Residual risks`, replace

```
68 to 70 are spec 0017's).
```

with

```
68 to 70 are spec 0017's; 74 to 81 are spec 0020's).
```

and after the item that starts `73. **Notification mails as noise.**` add (no blank line between items, as the list has
none):

```
74. **The revocation delay.** A revoked key still works at a product backend for up to 30 seconds, the time the package may reuse an answer; a backend in another language that ignores `cache_for` keeps it longer (spec 0020, Decision 4).
75. **A leaked key works until it is revoked or expires**, up to the manifest's `max_lifetime_days` (at most 365). Auth-Core cannot tell the company's program from whoever holds its key (spec 0020, Decisions 1 and 5).
76. **Many attacker addresses** each get `AUTH_API_KEYS_REFUSALS_PER_MINUTE` refusals a minute (10 by default), each costing one indexed read and one audit row (spec 0020, Decision 3).
77. **A backend that reports the wrong end-client address**, because it reads no proxy headers or trusts every sender of them, puts all its clients in one partition (ten wrong keys from one lock out all for a minute) or lets an attacker choose its partition. The guide and `scripts/e2e-api-keys.sh` check the address; another backend is on its own (spec 0020, Limits).
78. **A leaked verifier secret** lets its holder ask whether a key it already has is live, and choose the client address the refusal rows record. It gives no key and no access. Change it in Auth-Core and every backend at once (spec 0020, Decision 2).
79. **`create-key` without `--rm`** leaves a stopped container whose log holds the key until the container is removed. The operator page runs it only with `--rm` (spec 0020, Operator CLI).
80. **A permission taken out of the manifest and later put back under the same name** is granted again to the keys that had it: the key rows keep the names (spec 0020, What the answer holds).
81. **A key sent in a URL** is refused, but the access logs of the proxy and of the product keep the URL with the key. Revoke such a key (spec 0020, What a key reaches).
```

- [ ] **Step 6: `docs/integration/python-fastapi.md`** (CRLF). Before the line `## Check that it works` insert (followed by
one blank line):

````markdown
## API keys for programs (spec 0020)

A company's program (a script, a job, an MCP client) can call your API with an API key instead of a person's token, on
the routes you choose. The key comes from the operator ([`api-keys.md`](../operations/api-keys.md)); Auth-Core must have
keys turned on in its manifest. Your backend asks Auth-Core about each key it has not seen in the last 30 seconds
([ADR 0005](../adr/0005-api-keys-verified-by-introspection.md)); people's tokens are still checked offline.

**Configure.** Give the package the verifier secret (the value of Auth-Core's `AUTH_API_KEYS_VERIFIER_SECRET`) and
Auth-Core's internal address:

```python
auth = AuthCore(
    issuer=os.environ["AUTH_ISSUER"],
    audience=os.environ["AUTH_AUDIENCE"],
    key_verify_url=os.environ.get("AUTH_KEY_VERIFY_URL") or None,    # http://auth:8080/auth/keys/verify in compose
    key_verifier_secret=os.environ.get("AUTH_API_KEYS_VERIFIER_SECRET") or None,
)
```

Without `key_verifier_secret` no key is accepted anywhere. `key_verify_url` defaults to the issuer plus `/keys/verify`
(through the proxy); prefer the internal address. A `key_verify_url` without the secret is a `ValueError` when the
object is made, so a half configuration fails at start. `key_refusals_per_minute` (10) is the package's own refusal
limit per client address.

**Accept keys on a route** with `allow_keys=True`; every other route refuses a key with the `401` of a malformed token
and does not ask Auth-Core:

```python
@app.get("/api/notes")
def list_notes(caller: Principal = Depends(auth.require_permission("notes:read", allow_keys=True))):
    with Session(engine) as session:
        return session.scalars(select(Note).where(Note.org_id == uuid.UUID(caller.org_id))).all()
```

`auth.current_caller` is the dependency without a permission (a person or a key); `auth.current_user` stays people
only. For a key, `caller.is_key` is true, `caller.sub` and `caller.key_id` are the key id, `caller.org_id` is its
company, `caller.permissions` what the operator gave it (those still in the manifest), `caller.roles` is empty and
`caller.expires_at` is the key's expiry. Filter by `org_id` exactly as for a person (step 5). Keep the routes that act
for a person (deleting one's own data, deleting the company) on `current_user` or without `allow_keys`.

What the client gets:

| Case | Answer |
| --- | --- |
| A key that is malformed, unknown, revoked or expired | `401`, empty body, `WWW-Authenticate: Bearer`: the answer of an invalid token |
| A key without the route's permission | `403 {"error":"forbidden"}` |
| Too many refused keys from one client address | `429 {"error":"too_many_requests"}` with `Retry-After` |
| Auth-Core down, a wrong verifier secret, an answer that is not the contract, or a request with no client address | `503 {"error":"auth_unavailable"}` |

**The delay.** An answer is reused for at most `cache_for` seconds (30 at most), counted from the moment the package
asked, and never past the key's expiry or while Auth-Core is down. So a revoked key is refused within 30 seconds, and
an expired one at its expiry. The cache holds at most 10,000 answers, keyed by the key's SHA-256; no key is logged.

**The client address behind the proxy.** The package sends Auth-Core the request's client address as `client_ip`, and
Auth-Core counts refused keys per end client by it. Behind the proxy that address must be the end client's: run uvicorn
with `--proxy-headers` and set `FORWARDED_ALLOW_IPS` to **the proxy's address only** (the sample's `compose.yml` does).
Without the headers every client shares the proxy's address, and one client's ten wrong keys lock out all the others for
a minute; with `*` or a whole subnet any container could choose its own address. A request with no client address at
all is refused for keys with `503`.

**An MCP client** or any other program sends the key in one fixed header, `Authorization: Bearer <key>`, on every
request. Never in a URL: the package reads the header only (`?access_token=` is ignored and the request is a `401`),
and a URL lands in access logs.

**Testing.** Inject a cache with your own clock (`key_cache=KeyCache(clock=...)`) and point `key_verify_url` at a fake
endpoint on `127.0.0.1` that answers the contract below (the sample's `tests/conftest.py` has one, `VerifyStandIn`).
Starlette's `TestClient` reports no client address unless you give one: `TestClient(app, client=("203.0.113.5", 50000))`.

**Another language.** Your backend does what the package does:

1. Take the key from `Authorization: Bearer` only; it must match `^authcore_[a-z0-9]{16}_[A-Za-z0-9]{43}$`, else `401`
   without a call.
2. Look in your cache, keyed by a hash of the key, never the key.
3. Count refusals per client address (IPv4 address, IPv6 `/64`) and answer `429` past 10 a minute without a call.
4. `POST` to the verify address with the header `Auth-Core-Verifier: <secret>` and the JSON body
   `{"key": "<key>", "client_ip": "<the end client's address>"}`, no redirects, a short deadline.
5. `200 {"active": true, "key_id", "org_id", "permissions", "expires_at", "cache_for"}`: use it, and reuse it for at
   most `cache_for` seconds counted from when you sent the request. `200 {"active": false}`: `401`, not cached. `429`:
   pass it on with its `Retry-After`. `401 invalid_verifier`, `503` or anything else: `503`, and log the setting, never
   the secret.
````

- [ ] **Step 7: `docs/deployment/vps.md`** (CRLF). Three edits.

(a) Step 4, after the paragraph that ends `(spec 0012 adds the two GitHub variables.)`, insert a blank line and:

```
**API keys (optional, spec 0020).** `AUTH_API_KEYS_VERIFIER_SECRET` is the secret your product backend presents when it asks Auth-Core about an
API key: generate it with `openssl rand -base64 48` and give your backend the same value. Leave it blank while your manifest has no
`api_keys` block. With keys on and no valid value (at least 32 characters, 16 different ones, printable, no spaces) `/auth/health` says
`Degraded` and every verification answers `503`. `AUTH_API_KEYS_REFUSALS_PER_MINUTE` is how many refused keys one end-client address may
present a minute (blank means 10; a whole number from 1 to 10000; any other value stops the start and the log names the setting). See
"API keys for programs" in step 7.
```

(b) Step 7, before the line `## 8. Check it`, insert:

````
### API keys for programs (optional)

Off unless your manifest has `api_keys:` with `enabled: true` (spec 0020); it needs `AUTH_API_KEYS_VERIFIER_SECRET` (step 4). A key lets a
company's program call your backend; you issue it for one company, with the permissions it needs and an expiry:

```bash
$C run --rm -T --no-deps auth admin create-key --org <id> --label "nightly import" --permissions notes:read --days 90   # prints the key once
$C run --rm -T --no-deps auth admin list-keys --org <id>
$C run --rm -T --no-deps auth admin revoke-key --key <key id>
```

Always with `--rm`: a stopped container keeps the printed key in its log. Handing the key over, what your backend sees, the 30-second
revocation delay and the regex for a secret scanner are in [`api-keys.md`](../operations/api-keys.md).

````

(c) "Running it", after the bullet that starts `- **Companies per account.**`, add:

```
- **API keys** (when on): issue, list and revoke them as in [`api-keys.md`](../operations/api-keys.md). A revoked key stops at your backend within 30 seconds; the audit rows `api_key.*` show every key's life.
```

- [ ] **Step 8: `CHANGELOG.md` and `README.md`** (CRLF).

`CHANGELOG.md`: before the line `## 0.4.0 - 2026-11-24` insert:

```
## Unreleased

API keys for programs ([spec 0020](docs/superpowers/specs/0020-api-keys-for-programs.md)): a company's script, job or MCP client calls a product
backend with a long-lived key that the operator issues from the CLI, and the backend asks Auth-Core whether the key is active
([ADR 0005](docs/adr/0005-api-keys-verified-by-introspection.md)). Off unless the manifest turns it on; off, the service answers as 0.4.0.

### Added

- The manifest block `api_keys` (`enabled`, and `max_lifetime_days`: 90 when absent, at most 365).
- The CLI commands `create-key`, `revoke-key` and `list-keys`. `create-key` prints the key once; Auth-Core stores only its SHA-256.
  [`docs/operations/api-keys.md`](docs/operations/api-keys.md) is the operator's page.
- `POST /auth/keys/verify` for product backends, with the header `Auth-Core-Verifier`, mapped only while the feature is on. A refusal limit
  per end-client address, reserved before any lookup.
- The settings `Auth:ApiKeys:VerifierSecret` (`AUTH_API_KEYS_VERIFIER_SECRET`) and `Auth:ApiKeys:RefusalsPerMinute`
  (`AUTH_API_KEYS_REFUSALS_PER_MINUTE`, 10 when blank). With keys on and no valid verifier secret, `/auth/health` says `Degraded`.
- Four audit kinds, 37 in all: `api_key.created`, `api_key.revoked`, `api_key.expired` and `api_key.verification_refused`.
- A gitleaks rule for the keys in `.gitleaks.toml`, on top of the default rules; `scripts/secret-scan.sh` uses it and first checks that it
  finds a planted key.
- The Python package: `require_permission(..., allow_keys=True)`, `current_caller`, the `Principal` fields `kind`, `key_id` and `expires_at`
  with `is_key`, and the `AuthCore` arguments `key_verify_url`, `key_verifier_secret`, `key_cache` and `key_refusals_per_minute`. It ships
  with the next `python-v` tag.
- The notes sample takes keys on its three note routes; `scripts/e2e-api-keys.sh` runs the whole sequence on its stack.

### Changed

- The development compose files require `AUTH_API_KEYS_VERIFIER_SECRET`: copy the new lines of `.env.example` into your `.env`. The
  production compose file passes both settings as optional.

```

`README.md`, three edits:

(a) In the bullet `- **Works with any backend.**`, replace

```
Auth-Core is not in the path of every API call.
```

with

```
Auth-Core is not in the path of a person's API calls; only an API key (below) is checked with Auth-Core, at most once every 30 seconds per key.
```

(b) After the bullet that starts `- **Companies built in.**` add:

```
- **API keys for programs.** A company's script, job or MCP client calls your backend with a long-lived key that the operator issues from the CLI, for one company, with chosen permissions and an expiry. Your backend asks Auth-Core about a key and reuses the answer for at most 30 seconds, so a revoked key stops within 30 seconds. Off unless your manifest turns it on ([operator page](docs/operations/api-keys.md)).
```

(c) Under `## Operations`, after the line of `docs/operations/key-rotation.md`, add:

```
- [`docs/operations/api-keys.md`](docs/operations/api-keys.md): API keys for programs: turning them on, issuing, handing over, listing and revoking a key, and finding a leaked one.
```

- [ ] **Step 9: `docs/decisions-log.md`** (CRLF). Append after D13, in the same form (a blank line before each heading).
  The log keeps its own numbers (D14 on); the "(plan 0020, D<n>)" in each heading names the plan's decision it records,
  whose number is a different series:

```
### D14. Key permissions are stored as text[] (plan 0020, D7)

- **Chosen:** `ApiKeys.Permissions` is a `text[]` column, as `CompanyRoles.Permissions` already is.
- **Rejected:** `jsonb` (a second way of storing the same kind of list).
- **Why:** one storage form for permission lists; the verification filters the names by the manifest's catalog in code.
- **Undo:** a migration that converts the column; nothing outside the key store reads it.

### D15. A malformed company id is not_found (plan 0020, D12)

- **Chosen:** `create-key` and `list-keys` answer `not_found` for an `--org` that is not a Guid, as for an unknown one.
- **Rejected:** a usage error (exit `2`).
- **Why:** the spec lists `not_found` as the answer for every company that cannot have keys; the operator learns the same thing.
- **Undo:** a new refusal code; scripts that read `not_found` would need to know it.

### D16. The refusal limit is a new limiter that reserves and refunds (plan 0020, D15)

- **Chosen:** `ReservingLimiter`, the shape of `SlidingWindowLimiter` (six ten-second segments, the 200,000-partition cap) with a refund of
  the slot when the key is active; `SlidingWindowLimiter` is not changed.
- **Rejected:** adding a refund to `SlidingWindowLimiter` (every per-IP policy of spec 0008 would run new code).
- **Why:** the spec's step 6 reserves before the lookup and gives back on success; spec 0008's limits must stay as they are.
- **Undo:** merge the two later; both are in-memory.

### D17. How client_ip is read and sent (plan 0020, D16 and D32)

- **Chosen:** Auth-Core accepts a dotted-quad IPv4 address or an IPv6 address with an optional zone, which it drops; an IPv4-mapped address
  counts as its IPv4 address. The package sends the canonical text of the parsed address.
- **Rejected:** taking any text `IPAddress.TryParse` accepts (it reads `1` or `0x7f.1` as addresses).
- **Why:** one address must fall in one partition whatever its spelling.
- **Undo:** widen the parser; the partitions would change for the new spellings only.

### D18. The verification endpoint is mapped only when keys are on at start (plan 0020, D17)

- **Chosen:** the route exists only when the manifest active at start turns keys on.
- **Rejected:** a mapped endpoint that answers like an unmapped path when off.
- **Why:** off is then an unmapped path in every respect (status, headers, body, policy, OpenAPI), which criterion 19 asks for.
- **Undo:** map it always and imitate the unmapped answer; the test of criterion 19 would guard it.

### D19. The expiry recorder runs whatever the switch says (plan 0020, D23)

- **Chosen:** the recorder writes `api_key.expired` with the feature off too.
- **Rejected:** stopping it while keys are off.
- **Why:** keys can be listed and revoked while off, and the operator's trail of expiries stays complete.
- **Undo:** check the switch in the pass.

### D20. The changelog says Unreleased, and the package version waits for its tag (plan 0020, D27 and D39)

- **Chosen:** the entry is under `## Unreleased`; `__version__` stays `0.1.1` in this branch.
- **Rejected:** writing `0.5.0` and bumping the versions before the release.
- **Why:** the release renames the heading and bumps the versions with the tags, as earlier releases did.
- **Undo:** none needed; the release does it.

### D21. How the package treats a few edge cases (plan 0020, D31, D33, D34, D35 and D36)

- **Chosen:** Starlette's test client (`"testclient"`) counts as no address (`503`); the package's refusal limit is checked before its cache;
  a request waiting on another request's call that was limited tries again, at most three times; a `Retry-After` is held between 1 and 60
  seconds; an answer whose `key_id` is not the key's own id is not the contract (`503`).
- **Rejected:** a fixed test address; the cache before the limit; passing on another client's `429`.
- **Why:** each keeps one client's limit from reaching another client, and a wrong answer from being used.
- **Undo:** each is local to `_keys.py`.

### D22. The package's new fields and its secret check (plan 0020, D37 and D38)

- **Chosen:** the three new `Principal` fields are keyword-only and keep the positional order of 0.2.0; a verifier secret that cannot be
  an HTTP header value is a `ValueError` that names the setting, never the value.
- **Rejected:** appending positional fields; a check at the first call.
- **Why:** code that builds a `Principal` by position keeps working; a bad secret fails at start.
- **Undo:** none needed.

### D23. The development verifier secret and the compose files (plan 0020, D40, D41 and D44)

- **Chosen:** `.env.example` carries a development value that meets the rule; the development compose files require the variable, the
  production one passes it as optional; every test host gets a valid secret by default.
- **Rejected:** a script that writes `.env` (none exists); an optional variable in development (an old `.env` would give a `Degraded` stack
  silently).
- **Why:** a copied `.env` gives a healthy stack; a product with keys off needs no secret in production.
- **Undo:** change `:?` to `:-` in the two development compose files.

### D24. The notes sample trusts the proxy's one address for client addresses (plan 0020, Task 11)

- **Chosen:** uvicorn runs with `--proxy-headers` and `FORWARDED_ALLOW_IPS` set to the proxy's address only.
- **Rejected:** the proxy's whole network (the spec's wording): any other container on it could choose its client address.
- **Why:** the refusal limit is per end-client address; only the proxy may say what it is.
- **Undo:** widen `FORWARDED_ALLOW_IPS`.

### D25. How the tests prove timing, secrets, the query string and expiry (plan 0020, D21, D30, D42 and D43)

- **Chosen:** the timing test measures medians itself and pins `FixedTimeEquals` by reading the source; `AssertNoSecretsAsync` searches the
  Guid and time columns for texts of 32 characters or more; the e2e script does not scan the notes service's own log for the query-string
  key (uvicorn's access log records URLs); its expiry step moves a fresh key's expiry into the past in the database.
- **Rejected:** a hasher-count test like `LoginTimingTests` (no medians); searching short texts in Guid columns (they match by chance);
  waiting a day for a key to expire.
- **Why:** each proves the criterion it serves without flaky or day-long runs.
- **Undo:** none needed; they are tests.

### D26. The refusal limit stands apart from the per-IP limits (plan 0020, Task 4 and Task 5)

- **Chosen:** the refusal limit applies even when `Auth:RateLimit` is off, because it belongs to the endpoint; its `rate_limit.hit` row
  records the end client's address; a bad `Auth:ApiKeys:RefusalsPerMinute` stops the start.
- **Rejected:** switching it off with the per-IP limits.
- **Why:** the endpoint has no per-IP policy (spec, Decision 3), so this limit is its only bound.
- **Undo:** read the switch in the handler.
```

If Task 8 added a log floor for `OpenIddict.Validation.OpenIddictValidationDispatcher` in `Program.cs`, also add:

```
### D27. OpenIddict's validation dispatcher logs at Information and above (plan 0020, Task 8)

- **Chosen:** a minimum level of Information for that one category, set in `Program.cs`.
- **Rejected:** a lower floor for all of OpenIddict (it would hide useful lines).
- **Why:** at Debug or Trace it wrote the bearer value it could not read, which would put a key in the log.
- **Undo:** remove the line once OpenIddict stops logging the value; `ApiKeyLogTests` tells.
```

- [ ] **Step 10: `scripts/check-docs.py`** (LF). In `DOCUMENTS`, after `"docs/operations/microsoft-secret.md",` add
  `    "docs/operations/api-keys.md",`.

- [ ] **Step 11: Verify**

```
dotnet build Auth-Core.slnx -warnaserror -v q -nologo -maxcpucount:2
dotnet test tests/Auth.IntegrationTests --no-build -- --filter-class "*ApiKeyDocsTests" -maxThreads 2
python scripts/check-docs.py
python scripts/check-docs.py --self-test
bash -n scripts/secret-scan.sh
shellcheck scripts/secret-scan.sh            # if installed; as clean as before the edit
bash scripts/secret-scan.sh
```

Expected: 19 of 19 green; check-docs prints no problem (the operator page is in its list now); the self-test passes;
the secret scan prints `PASS the self-test`, then `PASS` for both scans. The rows of the theory for the plan and the
acceptance map need those two files in the tree: they are (the plan's commit came first).

The scan now runs the rule of spec 0020 over the whole history, and the default rules over this branch's new files. A
`generic-api-key` finding on a throw-away test value of this branch (a test's verifier secret, the development value of
`.env.example`) is listed in `.gitleaksignore` under one comment, in the file's form:

```
# Spec 0020 (API keys): throw-away test values of the verifier secret in tests, the development value in .env.example and the plan that
# quotes them. Not a secret of any system. Same fingerprint form: file:rule:line.
<file>:generic-api-key:<line>
```

An `authcore-api-key` finding is never listed: a whole key in a file is a defect of the task that wrote it (tests build
keys at run time); stop and report. Any finding that may be a real secret stops the work.

- [ ] **Step 12: Teeth.** Each change below must turn the named check red; undo it after.
  - `37 kinds` back to `33 kinds` in the threat model: `The_threat_model_has_the_api_keys_section_with_every_row_the_spec_names`.
  - Remove `--rm ` from the `create-key` line of `vps.md`: `The_operator_page_gives_the_regex_and_every_create_key_runs_with_rm`.
  - `useDefault = false` in `.gitleaks.toml`: `The_gitleaks_rule_keeps_the_default_rules_and_finds_a_new_key`, and
    `bash scripts/secret-scan.sh` fails its self-test (no `private-key` finding).
  - Replace `"${FLAGS[@]}"` in `scan()` by the old flags without `--config`: `The_secret_scan_runs_every_call_with_the_configuration_and_tests_it_first`.
  - Change the rule's `[A-Za-z0-9]{43}` to `{44}` in `.gitleaks.toml`: the self-test of `scripts/secret-scan.sh` fails.
  - Paste a whole key made by `create-key` into the operator page: `No_document_of_the_feature_holds_a_whole_key`.
  - Put `AUTH_KEY_VERIFY_URL` in backticks in `vps.md`: `python scripts/check-docs.py` names it.

- [ ] **Step 13: Line endings and characters**

```
python -c "import sys; [sys.exit(f + ' has a bare LF') for f in sys.argv[1:] if open(f,'rb').read().replace(b'\r\n',b'').count(b'\n')]" docs/operations/api-keys.md docs/security/threat-model.md docs/integration/python-fastapi.md docs/deployment/vps.md CHANGELOG.md README.md docs/decisions-log.md tests/Auth.IntegrationTests/ApiKeyDocsTests.cs
python -c "import sys; [sys.exit(f + ' has a CR') for f in sys.argv[1:] if b'\r' in open(f,'rb').read()]" .gitleaks.toml scripts/secret-scan.sh scripts/check-docs.py
```

and the unicode scan of every file of this task (the threat model's diagram uses box-drawing characters, which pass).

- [ ] **Step 14: Hand back** uncommitted. Proposed subject:
  `docs: API keys for programs (operator page, guide, threat model, gitleaks rule, changelog)`

---

### Task 14: Final verification (the orchestrator)

No new code. The orchestrator runs every check on the merged branch, records the counts in the PR body, and ticks the
acceptance map. A red check that no task's diff explains is a stop condition.

- [ ] **Step 1: The local `.env`.** Copy the two new lines of `.env.example` (`AUTH_API_KEYS_VERIFIER_SECRET=...` and
  `AUTH_API_KEYS_REFUSALS_PER_MINUTE=`) into the local `.env`, which is git-ignored; without them the development compose
  files refuse to start (D41).
- [ ] **Step 2: The whole suite on Windows.**

```
$env:Path += ';C:\Program Files\dotnet'; $env:DOCKER_HOST='npipe://./pipe/dockerDesktopLinuxEngine'
dotnet build Auth-Core.slnx -warnaserror -v q -nologo -maxcpucount:2
dotnet test tests/Auth.IntegrationTests --no-build -- -maxThreads 2
```

Expected: every test green; the count is the count on `7b36ef4` plus the new cases of Tasks 1 to 13. No test of 0.4.0
changed except the three pins of the audit count (Task 3) and the factory default of D44.

- [ ] **Step 3: The whole suite on Linux.** `bash scripts/test-linux.sh`. Npgsql timeouts in that run are a known re-run
  class: re-run the named class once before treating it as red.
- [ ] **Step 4: Python.**

```
cd clients/python; python -m pytest -q; cd ../..
cd samples/notes-api; $env:PYTHONPATH='../../clients/python/src'; python -m pytest -q; cd ../..
```

Expected: the package 223 passed and 1 skipped on `7b36ef4`, plus the cases of Tasks 9 and 10; the sample 109 on
`7b36ef4`, plus the 15 of Task 11.

- [ ] **Step 5: Documents.** `python scripts/check-docs.py` and `python scripts/check-docs.py --self-test`: no problem.
- [ ] **Step 6: End to end, each on a clean stack** (`down -v` first, as each script's header says):

```
bash scripts/e2e-notes.sh          # regression: the notes stack with keys on in its manifest
bash scripts/e2e-api-keys.sh       # criterion 24
bash scripts/e2e-hardening.sh      # regression: the base stack stays Healthy with the development secret (D40)
bash scripts/e2e-prod.sh           # the production compose with deploy/auth.yaml (keys on) and the secret of the test
```

Expected: each ends with `ALL PASS`.

- [ ] **Step 7: Secret scan.** `bash scripts/secret-scan.sh`: `PASS the self-test` and `PASS` for both scans.
- [ ] **Step 8: Record.** The counts of Steps 2 to 4 (before and after), the e2e results and the scan in the PR body;
  each criterion of `0020-acceptance-map.md` ticked with its guard.

---

## Decisions taken in this plan

The spec's decisions are D1 to D12 of the spec and D1 to D13 of `docs/decisions-log.md`. The plan's own decisions are
numbered below as they are cited in the tasks; Task 13 copies them into the log as D14 onwards, each naming its plan
number.

- **D7.** `Permissions` is `text[]`, as `CompanyRoles.Permissions` is (Task 2).
- **D12.** A malformed `--org` is `not_found`, like an unknown company (Task 3).
- **D15.** A new `ReservingLimiter` (reserve, refund); `SlidingWindowLimiter` is not changed (Task 4).
- **D16.** `client_ip`: dotted-quad IPv4 or IPv6 with an optional zone, which is dropped; mapped addresses count as IPv4
  (Task 4).
- **D17.** The verify endpoint is mapped only when the feature is on at start (Task 5).
- **D21.** The timing test measures medians itself and pins `FixedTimeEquals` by a source scan (Task 7; mismatch 3).
- **D23.** The expiry recorder runs whatever the switch says (Task 6).
- **D27.** The changelog entry goes under `## Unreleased` (Task 13; mismatch 1).
- **D30.** `AssertNoSecretsAsync` searches the Guid and time columns for texts of 32 characters or more (Task 8).
- **D31.** Starlette's `"testclient"` is no address: the `503` case (Task 9).
- **D32.** The package sends the canonical text of the parsed address as `client_ip` (Task 9).
- **D33.** The package's refusal limit is checked before its cache (Task 9).
- **D34.** A follower whose leader was limited tries again, at most three times (Task 9).
- **D35.** A `Retry-After` from Auth-Core is held between 1 and 60 seconds (Task 9).
- **D36.** An answer whose `key_id` is not the key's own id is outside the contract (Task 9).
- **D37.** The new `Principal` fields are keyword-only and keep the positional order (Task 10).
- **D38.** A verifier secret that cannot be a header value is a `ValueError` naming the setting (Task 10).
- **D39.** `__version__` stays `0.1.1`; the release bumps it with the tag (Task 10).
- **D40.** `.env.example` carries a development verifier secret that meets the rule (Task 11).
- **D41.** The development compose files require the variable; the production one passes it as optional (Task 11).
- **D42.** The e2e script keeps the query-string key's secret apart and does not scan the notes service's own log for it
  (Task 12).
- **D43.** The e2e expiry step moves a fresh key's expiry into the past with `psql` (Task 12).
- **D44.** Every test host gets a fresh valid verifier secret by default (Task 1).
- **Also, without a number:** `FORWARDED_ALLOW_IPS` is the proxy's one address, not its network (Task 11); the refusal
  limit applies when `Auth:RateLimit` is off, and its `rate_limit.hit` row records the end client (Tasks 4 and 5); a bad
  `Auth:ApiKeys:RefusalsPerMinute` stops the start (Task 1); integration tests compare answers with one shared
  `ResponseFingerprint` (Task 5); a log floor for OpenIddict's validation dispatcher only if Task 8 finds it needed.
