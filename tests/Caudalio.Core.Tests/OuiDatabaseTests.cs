using Xunit;

namespace Caudalio.Core.Tests;

public sealed class OuiDatabaseTests
{
    [Fact]
    public void LoadFromText_ParsesNmapAndWiresharkFormats()
    {
        var oui = new OuiDatabase(Path.Combine(Path.GetTempPath(), "caudalio-oui-" + Guid.NewGuid().ToString("N")));

        bool loaded = oui.LoadFromText("""
            # Comentario
            001A2B	Example Corp
            00:1C:42	Parallels, Inc.
            00-50-56	VMware, Inc.
            000C29	Sin Fabricante SL
            """);

        Assert.True(loaded);
        Assert.Equal(4, oui.Count);
        Assert.True(oui.IsLoaded);
        Assert.Equal("Example Corp", oui.Lookup("00:1a:2b:11:22:33"));
        Assert.Equal("Parallels, Inc.", oui.Lookup("00-1C-42-AA-BB-CC"));
        Assert.Equal("VMware, Inc.", oui.Lookup("005056112233"));
        Assert.Equal("Sin Fabricante SL", oui.Lookup("00:0c:29:00:00:01"));
    }

    [Fact]
    public void LoadFromText_RemovesTagsAndSkipsInvalidLines()
    {
        var oui = new OuiDatabase(Path.Combine(Path.GetTempPath(), "caudalio-oui-" + Guid.NewGuid().ToString("N")));
        string longVendor = new('x', 81);

        bool loaded = oui.LoadFromText(string.Join('\n', new[]
        {
            "001122\tVendor <b>Name</b>",
            "0011\tShort",
            "00:1G:22\tNonHex",
            "002233\t   ",
            "003344\t" + longVendor,
            "004455",
            "   # comentario con espacios (no empieza por #, se ignora)"
        }));

        Assert.True(loaded);
        Assert.Equal(1, oui.Count);
        Assert.Equal("Vendor Name", oui.Lookup("00:11:22:00:00:00"));
        Assert.Null(oui.Lookup("00:22:33:00:00:00"));
        Assert.Null(oui.Lookup("00:33:44:00:00:00"));
    }

    [Fact]
    public void LoadFromText_EmptyOrInvalid_ReturnsFalse()
    {
        var oui = new OuiDatabase(Path.Combine(Path.GetTempPath(), "caudalio-oui-" + Guid.NewGuid().ToString("N")));

        Assert.False(oui.LoadFromText(""));
        Assert.False(oui.LoadFromText("# solo comentarios\n0011\tmal"));
        Assert.False(oui.IsLoaded);
        Assert.Equal(0, oui.Count);
    }

    [Fact]
    public void Lookup_UnknownOrTooShort_ReturnsNull()
    {
        var oui = new OuiDatabase(Path.Combine(Path.GetTempPath(), "caudalio-oui-" + Guid.NewGuid().ToString("N")));
        oui.LoadFromText("001A2B\tExample Corp");

        Assert.Null(oui.Lookup("00:1A:2C:00:00:00"));
        Assert.Null(oui.Lookup("00:1A"));
        Assert.Null(oui.Lookup(""));
        Assert.Null(oui.Lookup("ZZ:ZZ:ZZ:ZZ:ZZ:ZZ"));
    }
}
