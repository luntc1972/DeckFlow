using System.Net;
using System.Net.Sockets;

namespace DeckFlow.Web.Security;

/// <summary>Normalizes trusted client identities for IP-based partitions.</summary>
internal static class ClientIpPartition
{
    /// <summary>Groups native IPv6 by /64 and maps IPv4-mapped addresses to IPv4.</summary>
    internal static string Normalize(string clientIp)
    {
        if (!IPAddress.TryParse(clientIp, out var address) || address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return clientIp;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            return address.MapToIPv4().ToString();
        }

        // Why: group native IPv6 addresses by their network prefix, not interface identifier.
        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes) + "/64";
    }
}
