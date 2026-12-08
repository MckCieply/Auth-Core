using System.Net;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Client ID Metadata Documents: a named HttpClient used for nothing else. No proxy, no redirects, no decompression, the system's
/// certificate rules (no callback), and the address guard as the connect step.
/// </summary>
public static class MetadataHttpClient
{
    public const string Name = "auth-core-client-metadata";

    public static void Add(IServiceCollection services) =>
        services.AddHttpClient(Name, client =>
            {
                client.Timeout = TimeSpan.FromSeconds(5);
                // HTTP/1.1 or HTTP/2 only: an HTTP/3 connection would skip ConnectCallback and so the address guard.
                client.DefaultRequestVersion = HttpVersion.Version20;
                client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
            })
            .ConfigurePrimaryHttpMessageHandler(CreateHandler)
            // The factory's own handlers log "GET {Uri}" at Information: the URL was named by an anonymous caller and is not logged.
            .RemoveAllLoggers();

    internal static SocketsHttpHandler CreateHandler() => new()
    {
        UseProxy = false,
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.None,
        UseCookies = false,
        MaxResponseHeadersLength = 16,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        ConnectCallback = (context, cancellationToken) => MetadataAddressGuard.ConnectAsync(
            context.DnsEndPoint,
            Dns.GetHostAddressesAsync,
            MetadataAddressGuard.SocketConnectAsync,
            cancellationToken),
    };
}
