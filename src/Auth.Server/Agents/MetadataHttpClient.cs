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
        services.AddHttpClient(Name, client => client.Timeout = TimeSpan.FromSeconds(5))
            .ConfigurePrimaryHttpMessageHandler(CreateHandler);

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
