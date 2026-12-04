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
