using System.Net;
using System.Net.Sockets;
using Auth.IntegrationTests.Infrastructure;
using Auth.Server.Agents;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;

namespace Auth.IntegrationTests;

/// <summary>
/// Spec 0023, criterion 9, production wiring: the named client the real host registers carries the guarded handler. Without this, dropping
/// the registration or the primary-handler call leaves a default client (proxy, redirects, no guard) and every other test stays green.
/// </summary>
public sealed class MetadataHttpClientWiringTests(PostgresFixture postgres, KeyMaterialFixture keys)
{
    [Fact]
    public async Task The_named_client_of_the_real_host_has_the_guarded_handler_and_pinned_versions()
    {
        await using var factory = new AuthAppFactory(postgres, keys);
        var services = factory.Services;

        var options = services.GetRequiredService<IOptionsMonitor<HttpClientFactoryOptions>>().Get(MetadataHttpClient.Name);
        var builder = services.GetRequiredService<HttpMessageHandlerBuilder>();
        builder.Name = MetadataHttpClient.Name;
        foreach (var action in options.HttpMessageHandlerBuilderActions)
        {
            action(builder);
        }

        var handler = Assert.IsType<SocketsHttpHandler>(builder.PrimaryHandler);
        Assert.NotNull(handler.ConnectCallback);
        Assert.False(handler.UseProxy);
        Assert.False(handler.AllowAutoRedirect);
        Assert.Equal(DecompressionMethods.None, handler.AutomaticDecompression);
        Assert.False(handler.UseCookies);
        Assert.Equal(16, handler.MaxResponseHeadersLength);
        Assert.Equal(TimeSpan.FromSeconds(5), handler.ConnectTimeout);
        Assert.Null(handler.SslOptions.RemoteCertificateValidationCallback);

        using var client = services.GetRequiredService<IHttpClientFactory>().CreateClient(MetadataHttpClient.Name);
        Assert.Equal(TimeSpan.FromSeconds(5), client.Timeout);
        Assert.Equal(HttpVersion.Version20, client.DefaultRequestVersion);
        Assert.Equal(HttpVersionPolicy.RequestVersionOrLower, client.DefaultVersionPolicy);
    }

    [Fact]
    public async Task The_named_client_of_the_real_host_refuses_a_loopback_host()
    {
        await using var factory = new AuthAppFactory(postgres, keys);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            using var client = factory.Services.GetRequiredService<IHttpClientFactory>().CreateClient(MetadataHttpClient.Name);

            var error = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync($"http://127.0.0.1:{port}/", TestContext.Current.CancellationToken));

            for (Exception? e = error; ; e = e.InnerException)
            {
                Assert.NotNull(e);
                if (e.Message == MetadataAddressGuard.NoAllowedAddress)
                {
                    break;
                }
            }

            Assert.False(listener.Pending(), "The named client connected to the loopback listener.");
        }
        finally
        {
            listener.Stop();
        }
    }
}
