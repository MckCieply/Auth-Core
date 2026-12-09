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
    [InlineData("168.63.129.16")]
    [InlineData("100.127.255.254")]
    [InlineData("169.254.255.254")]
    [InlineData("172.31.255.254")]
    [InlineData("198.19.255.254")]
    [InlineData("192.168.255.254")]
    [InlineData("2001:1ff:ffff::1")]
    [InlineData("2001:db8:ffff::1")]
    [InlineData("2002:ffff::1")]
    [InlineData("3fff:fff:ffff::1")]
    [InlineData("2606:4700::1111%1")]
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
    [InlineData("168.63.129.15")]
    [InlineData("168.63.129.17")]
    [InlineData("169.255.0.1")]
    [InlineData("192.169.0.1")]
    [InlineData("11.0.0.1")]
    [InlineData("223.255.255.254")]
    [InlineData("2001:db9::1")]
    [InlineData("2003::1")]
    [InlineData("3fff:1000::1")]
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
