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
    internal const string LoginShape =
        """
        200
        content-type: application/json; charset=UTF-8
        cache-control: no-store
        pragma: no-cache
        set-cookie: auth_rt=<value>; max-age=1209600; path=/auth; secure; samesite=strict; httponly
        {"status":"authenticated","access_token":<string>}
        """;

    internal const string RefreshShape =
        """
        200
        content-type: application/json; charset=UTF-8
        cache-control: no-store
        pragma: no-cache
        set-cookie: auth_rt=<value>; max-age=1209600; path=/auth; secure; samesite=strict; httponly
        {"access_token":<string>}
        """;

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

    // The body has no email or password, so what refuses it is the shape check of the JSON login (JsonLoginRequestHandler.TryParseCredentials),
    // not a look at grant_type. The test pins the whole answer, so a handler that starts to accept the grant or changes the text goes red.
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

    internal const string FormRefusalShape =
        """
        400
        content-type: application/json; charset=UTF-8
        cache-control: no-store
        pragma: no-cache
        {"error":"invalid_request","error_description":"The request body must be 'application/json'.","docs_url":"https://mckcieply.github.io/Auth-Core/developers/errors/#invalid_request"}
        """;

    internal const string CodeInJsonShape =
        """
        400
        content-type: application/json; charset=UTF-8
        cache-control: no-store
        pragma: no-cache
        {"error":"invalid_request","error_description":"The request body must be a JSON object with non-empty string properties 'email' and 'password'.","docs_url":"https://mckcieply.github.io/Auth-Core/developers/errors/#invalid_request"}
        """;
}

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
