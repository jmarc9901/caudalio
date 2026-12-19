using System.Text;
using Xunit;

namespace Caudalio.Core.Tests;

public sealed class NetBiosTests
{
    private static byte[] Response(params (string Name, byte Suffix)[] entries)
    {
        var buffer = new byte[63 + entries.Length * 18];
        buffer[6] = 0;
        buffer[7] = 1; // una respuesta

        int rdLength = 1 + entries.Length * 18;
        buffer[60] = (byte)(rdLength >> 8);
        buffer[61] = (byte)(rdLength & 0xFF);
        buffer[62] = (byte)entries.Length;

        for (int i = 0; i < entries.Length; i++)
        {
            int entry = 63 + i * 18;
            byte[] name = Encoding.ASCII.GetBytes(entries[i].Name);
            Array.Copy(name, 0, buffer, entry, Math.Min(15, name.Length));
            buffer[entry + 15] = entries[i].Suffix;
        }

        return buffer;
    }

    [Fact]
    public void Parse_ReturnsSpacePaddedNameWithSuffixZero()
    {
        byte[] packet = Response(("PC-SALON       ", 0x00));

        Assert.Equal("PC-SALON", NetBios.Parse(packet));
    }

    [Fact]
    public void Parse_TrimsNullPadding()
    {
        byte[] packet = Response(("LAPTOP-JM", 0x00));

        Assert.Equal("LAPTOP-JM", NetBios.Parse(packet));
    }

    [Fact]
    public void Parse_AcceptsSuffix20AndSkipsOtherSuffixes()
    {
        byte[] packet = Response(
            ("GRUPO-TRABAJO  ", 0x1C),
            ("SERVIDOR       ", 0x20));

        Assert.Equal("SERVIDOR", NetBios.Parse(packet));
    }

    [Fact]
    public void Parse_ReturnsFirstValidEntry()
    {
        byte[] packet = Response(
            ("UNICA          ", 0x00),
            ("SEGUNDA        ", 0x20));

        Assert.Equal("UNICA", NetBios.Parse(packet));
    }

    [Fact]
    public void Parse_InvalidPackets_ReturnNull()
    {
        Assert.Null(NetBios.Parse(Array.Empty<byte>()));
        Assert.Null(NetBios.Parse(new byte[62]));

        byte[] noAnswers = Response(("PC             ", 0x00));
        noAnswers[7] = 0;
        Assert.Null(NetBios.Parse(noAnswers));

        byte[] noNames = Response(("PC             ", 0x00));
        noNames[62] = 0;
        Assert.Null(NetBios.Parse(noNames));

        byte[] badLength = Response(("PC             ", 0x00));
        badLength[60] = 0;
        badLength[61] = 0;
        Assert.Null(NetBios.Parse(badLength));

        byte[] wrongSuffix = Response(("SOLO-GRUPO     ", 0x1C));
        Assert.Null(NetBios.Parse(wrongSuffix));
    }
}
