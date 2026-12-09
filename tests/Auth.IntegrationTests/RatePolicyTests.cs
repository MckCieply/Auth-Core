using Auth.Server.ApiKeys;
using Auth.Server.RateLimiting;
using Microsoft.AspNetCore.Http;

namespace Auth.IntegrationTests;

public sealed class RatePolicyTests
{
    [Theory]
    [InlineData("POST", "/auth/login", RatePolicy.Login)]
    [InlineData("POST", "/auth/refresh", RatePolicy.Refresh)]
    [InlineData("POST", "/auth/switch", RatePolicy.Refresh)]   // spec 0015: a switch shares the refresh budget
    [InlineData("POST", "/auth/password/forgot", RatePolicy.Email)]
    [InlineData("POST", "/auth/password/reset", RatePolicy.Email)]
    [InlineData("POST", "/auth/email/verify/request", RatePolicy.Email)]
    [InlineData("POST", "/auth/email/verify", RatePolicy.Email)]
    [InlineData("POST", "/auth/invites/preview", RatePolicy.Invite)]
    [InlineData("POST", "/auth/invites/accept", RatePolicy.Invite)]
    [InlineData("POST", "/auth/logout", RatePolicy.General)]
    [InlineData("GET", "/auth/health", RatePolicy.General)]
    [InlineData("GET", "/auth/.well-known/jwks.json", RatePolicy.General)]
    [InlineData("GET", "/auth/me", RatePolicy.General)]
    [InlineData("GET", "/auth/orgs", RatePolicy.General)]   // spec 0015: a GET, so no policy of its own
    [InlineData("PATCH", "/auth/org", RatePolicy.General)]
    [InlineData("DELETE", "/auth/account", RatePolicy.General)]   // spec 0010 → Limits, as DELETE /auth/org
    [InlineData("GET", "/auth/providers/google/start", RatePolicy.Login)]   // spec 0011 → Limits: each is a step of a sign-in
    [InlineData("GET", "/auth/providers/microsoft/callback", RatePolicy.Login)]
    [InlineData("GET", "/auth/providers/github/start", RatePolicy.Login)]   // by path, before the name is judged
    [InlineData("POST", "/auth/providers/exchange", RatePolicy.Login)]
    [InlineData("POST", "/auth/providers/link", RatePolicy.Login)]
    [InlineData("POST", "/auth/providers/finish", RatePolicy.Login)]
    [InlineData("POST", "/auth/account/confirm", RatePolicy.Login)]   // spec 0012 -> Limits: each judges a password or ends a provider round trip
    [InlineData("POST", "/auth/providers/connect", RatePolicy.Login)]
    [InlineData("POST", "/auth/account/password", RatePolicy.Login)]
    [InlineData("POST", "/AUTH/Account/Password/", RatePolicy.Login)]
    [InlineData("POST", "/auth/account/logins/unlink", RatePolicy.General)]
    [InlineData("POST", "/auth/testing/end-confirmation", RatePolicy.General)]
    [InlineData("GET", "/auth/providers/github/callback", RatePolicy.Login)]
    [InlineData("GET", "/auth/account/confirm", RatePolicy.General)]
    [InlineData("GET", "/auth/providers/google/start/more", RatePolicy.General)]
    [InlineData("GET", "/auth/providers", RatePolicy.General)]
    [InlineData("GET", "/auth/options", RatePolicy.General)]
    [InlineData("POST", "/auth/org/invites", RatePolicy.General)]
    [InlineData("GET", "/auth/nothing/here", RatePolicy.General)]
    [InlineData("GET", "/auth", RatePolicy.General)]
    [InlineData("GET", "/auth/", RatePolicy.General)]
    public void A_request_counts_against_one_policy_by_its_method_and_path(string method, string path, RatePolicy expected) =>
        Assert.Equal(expected, RatePolicies.Classify(method, new PathString(path)));

    [Theory]
    [InlineData("GET", "/auth/login")]       // the policy is for the POST; any other method is an ordinary request
    [InlineData("HEAD", "/auth/refresh")]
    [InlineData("PUT", "/auth/password/forgot")]
    [InlineData("DELETE", "/auth/invites/accept")]
    [InlineData("POST", "/auth/providers/google/start")]   // spec 0011: the round trip's policy is for the GET
    [InlineData("HEAD", "/auth/providers/google/callback")]
    [InlineData("GET", "/auth/providers/exchange")]
    public void The_method_matters(string method, string path) =>
        Assert.Equal(RatePolicy.General, RatePolicies.Classify(method, new PathString(path)));

    [Theory]
    [InlineData("/AUTH/Login")]
    [InlineData("/auth/login/")]
    [InlineData("/Auth/LOGIN/")]
    public void The_path_is_compared_without_regard_to_case_or_a_trailing_slash(string path) =>
        Assert.Equal(RatePolicy.Login, RatePolicies.Classify("POST", new PathString(path)));

    [Theory]
    [InlineData("GET", "/AUTH/Providers/Google/START")]
    [InlineData("GET", "/auth/providers/google/callback/")]
    [InlineData("POST", "/auth/providers/Exchange/")]
    public void The_provider_paths_are_compared_without_regard_to_case_or_a_trailing_slash(string method, string path) =>   // spec 0011 → Limits
        Assert.Equal(RatePolicy.Login, RatePolicies.Classify(method, new PathString(path)));

    [Theory]
    [InlineData("GET", "/")]
    [InlineData("GET", "/nope")]
    [InlineData("POST", "/authx/login")]   // not under /auth/
    [InlineData("POST", "/api/auth/login")]
    public void A_request_outside_auth_is_not_limited(string method, string path) =>
        Assert.Null(RatePolicies.Classify(method, new PathString(path)));

    [Fact]
    public void The_names_and_defaults_are_those_of_the_contract()
    {
        Assert.Equal(["login", "refresh", "email", "invite", "general", "register"], Enum.GetValues<RatePolicy>().Select(RatePolicies.NameOf));
        Assert.Equal([30, 60, 10, 20, 300, 10], Enum.GetValues<RatePolicy>().Select(RatePolicies.DefaultPermitPerMinute));
    }

    // Spec 0016: creating another company is a POST to /auth/orgs, counted with the other per-IP "invite" paths.
    [Theory]
    [InlineData("/auth/orgs")]
    [InlineData("/auth/orgs/")]
    [InlineData("/AUTH/Orgs")]
    public void POST_auth_orgs_is_invite(string path) =>
        Assert.Equal(RatePolicy.Invite, RatePolicies.Classify("POST", new PathString(path)));

    [Fact]
    public void GET_auth_orgs_stays_general() =>   // spec 0016: the list of companies has no policy of its own
        Assert.Equal(RatePolicy.General, RatePolicies.Classify("GET", new PathString("/auth/orgs")));

    [Theory]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public void PUT_and_DELETE_auth_orgs_are_general(string method) =>   // spec 0016: only the POST is limited
        Assert.Equal(RatePolicy.General, RatePolicies.Classify(method, new PathString("/auth/orgs")));

    [Theory]
    [InlineData("POST")]
    [InlineData("GET")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public void With_the_feature_on_the_verify_path_has_no_policy(string method)   // spec 0020 -> Limits; criterion 14
    {
        Assert.Null(RatePolicies.Classify(method, new PathString(ApiKeyPaths.Verify), apiKeysOn: true));
        Assert.Null(RatePolicies.Classify(method, new PathString("/AUTH/KEYS/VERIFY/"), apiKeysOn: true));
        Assert.Equal(RatePolicy.General, RatePolicies.Classify(method, new PathString(ApiKeyPaths.Verify)));   // off: as any unmapped path
        Assert.Equal(RatePolicy.Login, RatePolicies.Classify("POST", new PathString("/auth/login"), apiKeysOn: true));
        Assert.Equal(RatePolicy.General, RatePolicies.Classify(method, new PathString("/auth/keys/verify/x"), apiKeysOn: true));
    }
}
