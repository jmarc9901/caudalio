using System.Net;
using Xunit;

namespace Caudalio.Core.Tests;

public sealed class LanScannerTests
{
    private static readonly LanSubnet Subnet = new(
        IPAddress.Parse("192.168.1.103"),
        Network: 0xC0A80100,
        Mask: 0xFFFFFF00,
        Broadcast: 0xC0A801FF,
        Hosts: 254);

    [Theory]
    [InlineData("c4-71-54-ae-a2-3c", "C4:71:54:AE:A2:3C")]
    [InlineData("66:d2:27:93:b2:cb", "66:D2:27:93:B2:CB")]
    [InlineData("C4:71:54:AE:A2:3C", "C4:71:54:AE:A2:3C")]
    public void NormalizeMac_ConvertsToUpperColonFormat(string input, string expected)
    {
        Assert.Equal(expected, LanScanner.NormalizeMac(input));
    }

    [Theory]
    [InlineData("C4:71:54:AE:A2:3C", true)]
    [InlineData("02:00:00:00:00:01", true)]
    [InlineData("00:00:00:00:00:00", false)]
    [InlineData("FF:FF:FF:FF:FF:FF", false)]
    [InlineData("01:00:5E:00:00:01", false)]
    [InlineData("C4:71:54:AE:A2", false)]
    [InlineData("ZZ:71:54:AE:A2:3C", false)]
    public void IsUsableMac_FiltersInvalidBroadcastAndMulticast(string mac, bool expected)
    {
        Assert.Equal(expected, LanScanner.IsUsableMac(mac));
    }

    [Fact]
    public void ParseArpText_ExtractsOnlyValidUnicastHostsInsideSubnets()
    {
        const string output = """
            Interfaz: 192.168.1.103 --- 0x9
              Dirección de Internet          Dirección física      Tipo
              192.168.1.1           c4-71-54-ae-a2-3c     dinámico
              192.168.1.102         66-d2-27-93-b2-cb     dinámico
              192.168.1.255         ff-ff-ff-ff-ff-ff     estático
              224.0.0.22            01-00-5e-00-00-16     estático
              10.0.0.5              00-11-22-33-44-55     dinámico
              192.168.1.200         00-00-00-00-00-00     inválido
              192.168.1.201         0a-1b-2c-3d-4e-5f     dinámico
            """;

        Dictionary<string, string> result = LanScanner.ParseArpText(output, new[] { Subnet });

        Assert.Equal(3, result.Count);
        Assert.Equal("C4:71:54:AE:A2:3C", result["192.168.1.1"]);
        Assert.Equal("66:D2:27:93:B2:CB", result["192.168.1.102"]);
        Assert.Equal("0A:1B:2C:3D:4E:5F", result["192.168.1.201"]);
        Assert.False(result.ContainsKey("192.168.1.255"));
        Assert.False(result.ContainsKey("224.0.0.22"));
        Assert.False(result.ContainsKey("10.0.0.5"));
        Assert.False(result.ContainsKey("192.168.1.200"));
    }

    [Fact]
    public void ParseArpText_EmptyOutput_ReturnsEmpty()
    {
        Assert.Empty(LanScanner.ParseArpText("", new[] { Subnet }));
        Assert.Empty(LanScanner.ParseArpText("sin entradas", new[] { Subnet }));
    }

    [Theory]
    [InlineData("TP-Link", null, "192.168.1.1", "Router")]
    [InlineData(null, null, "10.0.0.1", "Router")]
    [InlineData("MikroTik", null, "192.168.1.27", "Router")]
    [InlineData("Apple, Inc.", null, "192.168.1.20", "Apple")]
    [InlineData("Espressif Inc.", null, "192.168.1.22", "IoT")]
    [InlineData("Brother Industries, Ltd.", null, "192.168.1.23", "Impresora")]
    [InlineData("Raspberry Pi Foundation", null, "192.168.1.24", "Raspberry Pi")]
    [InlineData(null, "SalonTV", "192.168.1.25", "TV")]
    [InlineData("Intel Corporate", null, "192.168.1.26", "PC")]
    [InlineData("Dell Inc.", null, "192.168.1.30", "PC")]
    [InlineData(null, null, "192.168.1.28", "Dispositivo")]
    [InlineData("Apple", null, "10.0.0.1", "Router")]
    public void GuessKind_ClassifiesDevices(string? vendor, string? hostname, string ip, string expected)
    {
        Assert.Equal(expected, LanScanner.GuessKind(vendor, hostname, ip));
    }
}
