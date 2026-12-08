using System.Net;
using System.Net.Sockets;

namespace Auth.Server.Agents;

/// <summary>
/// Spec 0023 → Client ID Metadata Documents, step 2 (SSRF). Only global unicast addresses are allowed. The connect step resolves once and
/// connects to a checked address itself, so the address checked is the address connected.
/// </summary>
public static class MetadataAddressGuard
{
    // 168.63.129.16/32 is Azure's platform address (WireServer, DNS, health): global unicast but reachable only from its VMs, so it
    // holds no metadata host (owner ruling T9-azure).
    private static readonly (uint Network, int Bits)[] RefusedV4 =
    [
        (0x00000000, 8), (0x0A000000, 8), (0x64400000, 10), (0x7F000000, 8), (0xA9FE0000, 16), (0xAC100000, 12), (0xC0000000, 24),
        (0xC0000200, 24), (0xC0586300, 24), (0xC0A80000, 16), (0xC6120000, 15), (0xC6336400, 24), (0xCB007100, 24), (0xE0000000, 4),
        (0xF0000000, 4), (0xA83F8110, 32),
    ];

    // The blocks inside 2000::/3 that are not global unicast. Every other refused IPv6 block (::, ::1, 64:ff9b::/96, 64:ff9b:1::/48,
    // fc00::/7, fe80::/10, fec0::/10, ff00::/8) lies outside 2000::/3, so the GlobalUnicast check refuses it; listing it again here would
    // be a second rule for one block.
    private static readonly (IPAddress Network, int Bits)[] RefusedV6 =
    [
        (IPAddress.Parse("2001::"), 23), (IPAddress.Parse("2001:db8::"), 32), (IPAddress.Parse("2002::"), 16), (IPAddress.Parse("3fff::"), 20),
    ];

    private static readonly IPAddress GlobalUnicast = IPAddress.Parse("2000::");

    public const string NoAllowedAddress = "The metadata document's host has no allowed address.";

    public static bool IsAllowed(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            var value = (uint)(bytes[0] << 24 | bytes[1] << 16 | bytes[2] << 8 | bytes[3]);
            return !RefusedV4.Any(block => (value & Mask(block.Bits)) == block.Network);
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6 || address.ScopeId != 0)
        {
            return false;
        }

        return InPrefix(address, GlobalUnicast, 3) && !RefusedV6.Any(block => InPrefix(address, block.Network, block.Bits));
    }

    public static async ValueTask<Stream> ConnectAsync(
        DnsEndPoint endpoint,
        Func<string, CancellationToken, Task<IPAddress[]>> resolve,
        Func<IPAddress, int, CancellationToken, Task<Stream>> connect,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(resolve);
        ArgumentNullException.ThrowIfNull(connect);

        var allowed = (await resolve(endpoint.Host, cancellationToken)).Where(IsAllowed).ToList();
        if (allowed.Count == 0)
        {
            throw new HttpRequestException(NoAllowedAddress);
        }

        Exception? last = null;
        foreach (var address in allowed)
        {
            try
            {
                return await connect(address, endpoint.Port, cancellationToken);
            }
            catch (SocketException e)
            {
                last = e;
            }
        }

        throw new HttpRequestException("The metadata document's host did not answer.", last);
    }

    /// <summary>The production connect step: a TCP socket to the checked address.</summary>
    public static async Task<Stream> SocketConnectAsync(IPAddress address, int port, CancellationToken cancellationToken)
    {
        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(new IPEndPoint(address, port), cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static uint Mask(int bits) => bits == 0 ? 0 : uint.MaxValue << (32 - bits);

    private static bool InPrefix(IPAddress address, IPAddress network, int bits)
    {
        var a = address.GetAddressBytes();
        var n = network.GetAddressBytes();
        for (var i = 0; i < bits / 8; i++)
        {
            if (a[i] != n[i])
            {
                return false;
            }
        }

        var rest = bits % 8;
        return rest == 0 || (a[bits / 8] & (0xFF << (8 - rest)) & 0xFF) == (n[bits / 8] & (0xFF << (8 - rest)) & 0xFF);
    }
}
