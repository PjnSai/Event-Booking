using System.Net;
using System.Net.Sockets;

namespace EventBooking.Web.Security;

public static class ClientAddress
{
    // Who the rate limits count. One IPv6 customer usually has a whole /64, so it counts as one visitor.
    public static string Key(IPAddress? address) =>
        address is null ? "unknown" : KeepStart(address, ipv4Bytes: 4, ipv6Bytes: 8).ToString();

    // What goes in the log: enough to spot a pattern, without pointing at one person.
    internal static string Shortened(IPAddress? address)
    {
        if (address is null)
        {
            return "unknown";
        }

        var start = KeepStart(address, ipv4Bytes: 3, ipv6Bytes: 6);
        return start.AddressFamily == AddressFamily.InterNetwork ? $"{start}/24" : $"{start}/48";
    }

    // Keeps the first bytes of an address and zeroes the rest.
    private static IPAddress KeepStart(IPAddress address, int ipv4Bytes, int ipv6Bytes)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        var bytes = address.GetAddressBytes();
        var keep = address.AddressFamily == AddressFamily.InterNetwork ? ipv4Bytes : ipv6Bytes;
        Array.Clear(bytes, keep, bytes.Length - keep);
        return new IPAddress(bytes);
    }
}
