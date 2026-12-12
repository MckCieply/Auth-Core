using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Account;
using Auth.Server.Api;
using Auth.Server.Agents;
using Auth.Server.ApiKeys;
using Auth.Server.Lockout;
using Auth.Server.Login;
using Auth.Server.Providers;
using Auth.Server.Tenancy;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Auth.IntegrationTests;

/// <summary>Spec 0022, B2 and criterion 9: the catalog is the one list of the codes Auth-Core writes.</summary>
public sealed class ErrorCatalogTests(PostgresFixture postgres, KeyMaterialFixture keys)
{
    /// <summary>
    /// The OpenIddict codes our token endpoints can answer, each with the reason. Our handlers' own context.Reject codes are
    /// invalid_request (JsonLoginRequestHandler, UnhandledTokenRequestGuard, RefreshRequestHandler, SwitchRequestHandler) and invalid_grant
    /// (RefreshRequestHandler, SwitchRequestHandler, and SessionResponseHandler's uniform 401).
    /// invalid_client and unsupported_grant_type are not here: no request to these token endpoints can produce them (see
    /// A_client_id_or_a_grant_type_in_the_request_never_reaches_OpenIddict). The agents' token endpoint /auth/oauth/token (spec 0023, MCP on)
    /// answers both; its answers are OAuth's own and are not in the OpenAPI document.
    /// server_error is not here either: GitHubReader's Reject is
    /// answered with the fragment code provider_error, and SessionResponseHandler turns a server_error on the session paths into 503.
    /// </summary>
    private static readonly Dictionary<string, string> OpenIddictCodes = new(StringComparer.Ordinal)
    {
        ["invalid_request"] = "a malformed token request; also our handlers' Reject",
        ["invalid_grant"] = "a refused grant: wrong refresh token, a switch to a company that is not the caller's",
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
        await using var factory = new AuthAppFactory(postgres, keys).WithApiKeys().WithMcp();   // spec 0023: the register endpoint declares its codes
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

    /// <summary>
    /// Holds the catalog to the spec's sources: the ErrorCodesMetadata of the endpoints, the OpenAPI "Error:" descriptions, the public string
    /// constants of the seven types above, and the OpenIddict codes. It is not "every code in src": a code written as a bare literal in a type
    /// outside that list, with no ProducesError, is invisible here. ErrorBodyTests (one case per writer) and TryGetDocsUrl returning false
    /// (no docs_url) are the backstop for that.
    /// </summary>
    [Fact]
    public async Task The_catalog_and_CliOnly_equal_the_union_of_every_source()
    {
        var (metadata, described) = await SourcesAsync();
        var union = metadata.SelectMany(m => m.Codes)
            .Concat(described)
            .Concat(ReflectedCodes())
            .Concat(OpenIddictCodes.Keys)
            .Append(AgentErrors.LoopbackHost)   // printed by the operator CLI only (block-client --host), so no endpoint declares it
            .Append(AgentErrors.SingleLabelHost)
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
        Assert.Equal(["api_keys_disabled", "loopback_host", "single_label_host"], ErrorCatalog.CliOnly.Order(StringComparer.Ordinal));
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
                Assert.True(ErrorCatalog.Codes.ContainsKey(code), $"{code} is declared on an endpoint and is not in the catalog");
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

    [Fact]
    public void No_CliOnly_code_has_a_section_of_the_error_page()
    {
        Assert.Empty(ErrorDocsTests.Sections().Select(s => s.Code).Intersect(ErrorCatalog.CliOnly));
    }
}
