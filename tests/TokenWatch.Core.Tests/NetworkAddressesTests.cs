using System.Net;
using TokenWatch.Core.Scheduling;

namespace TokenWatch.Core.Tests;

public class NetworkAddressesTests
{
    [Theory]
    [InlineData("192.168.1.20")]
    [InlineData("10.0.0.5")]
    [InlineData("8.8.8.8")]
    [InlineData("169.253.1.1")]
    [InlineData("169.255.1.1")]
    [InlineData("168.254.1.1")]
    [InlineData("2001:db8::1")]
    [InlineData("fd00::1")]
    public void Real_connection_addresses_are_routable(string address) =>
        Assert.True(NetworkAddresses.IsRoutable(IPAddress.Parse(address)));

    [Theory]
    [InlineData("169.254.0.1")]
    [InlineData("169.254.12.34")]
    [InlineData("169.254.255.255")]
    [InlineData("fe80::1")]
    [InlineData("fe80::1234:5678:9abc:def0")]
    public void Link_local_addresses_are_not_routable(string address) =>
        Assert.False(NetworkAddresses.IsRoutable(IPAddress.Parse(address)));

    // Loopback is filtered per adapter in PauseWatcher, not here.
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public void Loopback_addresses_count_as_routable_here(string address) =>
        Assert.True(NetworkAddresses.IsRoutable(IPAddress.Parse(address)));
}
