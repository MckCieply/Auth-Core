using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;

namespace Auth.Server.ApiKeys;

/// <summary>
/// The end-client address of a verification (spec 0020 → verify step 5). <c>client_ip</c> is at most 45 characters and is either an IPv4
/// address in the dotted form <see cref="IPAddress"/> itself writes (no leading zeros, no short forms) or an IPv6 address of hex digits,
/// colons and dots with an optional zone. An IPv4-mapped IPv6 address becomes its IPv4 address and the zone is dropped; the partition is
/// then <see cref="Network.ClientAddress.PartitionOf(IPAddress?)"/>.
/// </summary>
public static class ApiKeyAddress
{
    public const int MaxLength = 45;

    public static bool TryParse(string text, [NotNullWhen(true)] out IPAddress? address)
    {
        ArgumentNullException.ThrowIfNull(text);

        address = null;
        if (text.Length is 0 or > MaxLength)
        {
            return false;
        }

        var zone = text.IndexOf('%', StringComparison.Ordinal);
        var bare = zone < 0 ? text : text[..zone];
        if (bare.Contains(':', StringComparison.Ordinal))
        {
            if (zone >= 0 && !IsZone(text.AsSpan(zone + 1)))
            {
                return false;
            }

            foreach (var c in bare)
            {
                if (!char.IsAsciiHexDigit(c) && c is not (':' or '.'))
                {
                    return false;
                }
            }

            if (!IPAddress.TryParse(bare, out var v6) || v6.AddressFamily != AddressFamily.InterNetworkV6)
            {
                return false;
            }

            address = Normalize(v6)!;
            return true;
        }

        if (zone >= 0 || !IPAddress.TryParse(bare, out var v4) || v4.AddressFamily != AddressFamily.InterNetwork
            || !string.Equals(v4.ToString(), bare, StringComparison.Ordinal))
        {
            return false;
        }

        address = v4;
        return true;
    }

    /// <summary>An IPv4-mapped address as its IPv4 address, an IPv6 address without its zone; anything else as it is.</summary>
    public static IPAddress? Normalize(IPAddress? address) => address switch
    {
        null => null,
        { IsIPv4MappedToIPv6: true } => address.MapToIPv4(),
        { AddressFamily: AddressFamily.InterNetworkV6, ScopeId: not 0 } => new IPAddress(address.GetAddressBytes()),
        _ => address,
    };

    private static bool IsZone(ReadOnlySpan<char> zone)
    {
        if (zone.IsEmpty)
        {
            return false;
        }

        foreach (var c in zone)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-' or '.'))
            {
                return false;
            }
        }

        return true;
    }
}
