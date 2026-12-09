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
