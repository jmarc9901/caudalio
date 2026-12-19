using Xunit;

namespace Caudalio.Core.Tests;

public sealed class EtwTests
{
    [Fact]
    public void IsLoopbackAddress_DetectsIpv4AndIpv6Loopback()
    {
        Assert.True(EtwNetworkMonitor.IsLoopbackAddress(new byte[] { 127, 0, 0, 1 }));
        Assert.True(EtwNetworkMonitor.IsLoopbackAddress(new byte[] { 127, 9, 8, 7 }));
        Assert.False(EtwNetworkMonitor.IsLoopbackAddress(new byte[] { 10, 0, 0, 1 }));
        Assert.False(EtwNetworkMonitor.IsLoopbackAddress(new byte[] { 192, 168, 1, 1 }));

        var ipv6Loopback = new byte[16];
        ipv6Loopback[15] = 1;
        Assert.True(EtwNetworkMonitor.IsLoopbackAddress(ipv6Loopback));

        var ipv6Other = new byte[16];
        ipv6Other[0] = 0xFE;
        ipv6Other[1] = 0x80;
        ipv6Other[15] = 1;
        Assert.False(EtwNetworkMonitor.IsLoopbackAddress(ipv6Other));

        Assert.False(EtwNetworkMonitor.IsLoopbackAddress(null));
        Assert.False(EtwNetworkMonitor.IsLoopbackAddress("127.0.0.1"));
    }

    [Fact]
    public void IsLoopbackAddress_DetectsUintRepresentation()
    {
        // En el payload ETW la direccion IPv4 viaja como entero; 0x0100007F es 127.0.0.1.
        Assert.True(EtwNetworkMonitor.IsLoopbackAddress(0x0100007Fu));
        Assert.False(EtwNetworkMonitor.IsLoopbackAddress(0x0100000Au));
    }
}
