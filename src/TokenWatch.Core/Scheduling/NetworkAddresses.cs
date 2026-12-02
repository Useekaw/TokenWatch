using System.Net;
using System.Net.Sockets;

namespace TokenWatch.Core.Scheduling;

public static class NetworkAddresses
{
    // IPv4 169.254.x.x and IPv6 link-local are self-assigned without a real link: they do not count as online.
    public static bool IsRoutable(IPAddress address)
    {
        const byte linkLocalFirst = 169;
        const byte linkLocalSecond = 254;

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return !address.IsIPv6LinkLocal;
        }

        var bytes = address.GetAddressBytes();
        return bytes is not [linkLocalFirst, linkLocalSecond, ..];
    }
}
