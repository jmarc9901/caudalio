using Xunit;

namespace Caudalio.Core.Tests;

public sealed class ModelsTests
{
    [Theory]
    [InlineData(SignatureState.Embedded, "Authenticode", true)]
    [InlineData(SignatureState.Catalog, "Catalogo", true)]
    [InlineData(SignatureState.Unsigned, "Sin firma", false)]
    [InlineData(SignatureState.Invalid, "No valida", false)]
    public void SignatureInfo_LabelAndValidity(SignatureState state, string label, bool verified)
    {
        var info = new SignatureInfo(state, null);

        Assert.Equal(label, info.Label);
        Assert.Equal(verified, info.IsVerified);
    }

    [Fact]
    public void ProcessInfo_EditorPrefersSignerOverCompany()
    {
        var signed = new ProcessInfo(1, "app.exe", @"C:\app.exe", "Company Name", "Product", "1.0",
            new SignatureInfo(SignatureState.Embedded, "Real Signer"));
        Assert.Equal("Real Signer", signed.Editor);

        var unsignedWithCompany = new ProcessInfo(2, "app.exe", @"C:\app.exe", "Company Name", "Product", "1.0",
            SignatureInfo.None);
        Assert.Equal("Company Name", unsignedWithCompany.Editor);

        var unknown = new ProcessInfo(3, "app.exe", null, null, null, null, SignatureInfo.None);
        Assert.Equal("-", unknown.Editor);
    }

    [Fact]
    public void SignatureInfo_None_IsUnsigned()
    {
        Assert.Equal(SignatureState.Unsigned, SignatureInfo.None.State);
        Assert.Null(SignatureInfo.None.Signer);
    }

    [Fact]
    public void ProcessAggregate_TotalBytesIsDownPlusUp()
    {
        var aggregate = new ProcessAggregate("chrome.exe", "Google", SignatureState.Embedded, 1000, 250, 3);

        Assert.Equal(1250, aggregate.TotalBytes);
    }

    [Fact]
    public void SpeedTestResult_ConvertsToMbps()
    {
        var result = new SpeedTestResult(DateTime.Now, 20, 3, 50_000_000, 12_500_000, "server");

        Assert.Equal(50, result.DownMbps, 6);
        Assert.Equal(12.5, result.UpMbps, 6);
    }
}
