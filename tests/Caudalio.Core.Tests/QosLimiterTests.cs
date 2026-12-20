using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace Caudalio.Core.Tests;

public sealed class QosLimiterTests
{
    [Fact]
    public void NameFor_HasStableFormat()
    {
        string name = QosLimiter.NameFor(@"C:\Windows\System32\curl.exe");

        Assert.StartsWith("CAUD_", name);
        Assert.Equal(17, name.Length);
        Assert.Matches("^CAUD_[0-9A-F]{12}$", name);
    }

    [Fact]
    public void NameFor_MatchesSha1OfLowercasePath()
    {
        const string path = @"C:\Program Files\App\player.exe";
        string expected = "CAUD_" + Convert.ToHexString(
            SHA1.HashData(Encoding.UTF8.GetBytes(path.ToLowerInvariant())))[..12];

        Assert.Equal(expected, QosLimiter.NameFor(path));
    }

    [Fact]
    public void NameFor_IsCaseInsensitive()
    {
        Assert.Equal(
            QosLimiter.NameFor(@"C:\Apps\Juego.exe"),
            QosLimiter.NameFor(@"c:\apps\juego.exe"));
    }

    [Fact]
    public void NameFor_DifferentPathsGiveDifferentNames()
    {
        Assert.NotEqual(
            QosLimiter.NameFor(@"C:\Apps\uno.exe"),
            QosLimiter.NameFor(@"C:\Apps\dos.exe"));
    }

    [Fact]
    public void BuildCreatePolicyStartInfo_PassesUntrustedValuesViaEnvironment()
    {
        const string nasty = "C:\\Apps\\x\u2019 ; Set-Content -Path pwned.txt -Value 1 ; \u2019.exe";

        ProcessStartInfo info = QosLimiter.BuildCreatePolicyStartInfo("CAUD_ABC123", nasty, 2_500_000);
        string script = info.ArgumentList[info.ArgumentList.Count - 1];

        Assert.Equal("CAUD_ABC123", info.Environment[QosLimiter.NameEnv]);
        Assert.Equal(nasty, info.Environment[QosLimiter.MatchEnv]);
        Assert.Equal("2500000", info.Environment[QosLimiter.RateEnv]);
        Assert.DoesNotContain("CAUD_ABC123", script, StringComparison.Ordinal);
        Assert.DoesNotContain(nasty, script, StringComparison.Ordinal);
        Assert.Contains("$env:" + QosLimiter.NameEnv, script, StringComparison.Ordinal);
        Assert.Contains("$env:" + QosLimiter.MatchEnv, script, StringComparison.Ordinal);
        Assert.Contains("$env:" + QosLimiter.RateEnv, script, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildRemoveAndExistsStartInfo_UseNameFromEnvironment()
    {
        const string nasty = "CAUD_X'; Remove-Item C:\\ -Recurse; '";

        foreach (ProcessStartInfo info in new[]
                 {
                     QosLimiter.BuildRemoveStartInfo(nasty),
                     QosLimiter.BuildExistsStartInfo(nasty)
                 })
        {
            string script = info.ArgumentList[info.ArgumentList.Count - 1];

            Assert.Equal(nasty, info.Environment[QosLimiter.NameEnv]);
            Assert.DoesNotContain(nasty, script, StringComparison.Ordinal);
            Assert.Contains("$env:" + QosLimiter.NameEnv, script, StringComparison.Ordinal);
        }
    }
}
