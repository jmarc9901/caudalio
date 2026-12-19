using Xunit;

namespace Caudalio.Core.Tests;

public sealed class UpdateCheckerTests
{
    [Theory]
    [InlineData("v1.2.0", 1, 2, 0)]
    [InlineData("1.2.0", 1, 2, 0)]
    [InlineData("caudalio-v1.3.4", 1, 3, 4)]
    [InlineData("v2.0", 2, 0, 0)]
    [InlineData("v1.2.0-beta.1", 1, 2, 0)]
    [InlineData("  release 10.20.30  ", 10, 20, 30)]
    public void ParseTag_ExtractsVersion(string tag, int major, int minor, int build)
    {
        Version? version = UpdateChecker.ParseTag(tag);

        Assert.NotNull(version);
        Assert.Equal(new Version(major, minor, build), version);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("sin-version")]
    [InlineData("v1")]
    public void ParseTag_InvalidInput_ReturnsNull(string? tag)
    {
        Assert.Null(UpdateChecker.ParseTag(tag));
    }

    [Theory]
    [InlineData("1.0.1", "1.0.0", true)]
    [InlineData("1.1.0", "1.0.9", true)]
    [InlineData("2.0.0", "1.9.9", true)]
    [InlineData("1.0.0", "1.0.0", false)]
    [InlineData("0.9.0", "1.0.0", false)]
    [InlineData("1.0.0", "1.0.0.5", false)]
    [InlineData("1.0.0.9", "1.0.0", false)]
    public void IsNewer_ComparesMajorMinorBuild(string candidate, string current, bool expected)
    {
        Assert.Equal(expected, UpdateChecker.IsNewer(Version.Parse(candidate), Version.Parse(current)));
    }

    private const string NewerReleaseJson = """
        {
          "tag_name": "v1.1.0",
          "html_url": "https://github.com/jmarc9901/caudalio/releases/tag/v1.1.0",
          "published_at": "2026-12-20T10:00:00Z",
          "body": "## Novedades\n- Mejora A",
          "assets": [
            { "name": "Caudalio-Setup-1.1.0.exe", "browser_download_url": "https://github.com/jmarc9901/caudalio/releases/download/v1.1.0/Caudalio-Setup-1.1.0.exe" },
            { "name": "Caudalio.exe", "browser_download_url": "https://github.com/jmarc9901/caudalio/releases/download/v1.1.0/Caudalio.exe" }
          ]
        }
        """;

    [Fact]
    public void Parse_NewerRelease_ReturnsInfoAndPrefersPortableExe()
    {
        UpdateInfo? info = UpdateChecker.Parse(NewerReleaseJson, new Version(1, 0, 0));

        Assert.NotNull(info);
        Assert.Equal(new Version(1, 1, 0), info!.Version);
        Assert.Equal("v1.1.0", info.Tag);
        Assert.Equal("https://github.com/jmarc9901/caudalio/releases/tag/v1.1.0", info.ReleaseUrl);
        Assert.Equal("https://github.com/jmarc9901/caudalio/releases/download/v1.1.0/Caudalio.exe", info.DownloadUrl);
        Assert.Equal(info.DownloadUrl, info.TargetUrl);
        Assert.Contains("Novedades", info.Notes);
        Assert.Equal(new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc), info.PublishedAt);
    }

    [Fact]
    public void Parse_SameOrOlderVersion_ReturnsNull()
    {
        Assert.Null(UpdateChecker.Parse(NewerReleaseJson, new Version(1, 1, 0)));
        Assert.Null(UpdateChecker.Parse(NewerReleaseJson, new Version(2, 0, 0)));
    }

    [Fact]
    public void Parse_OnlySetupAsset_FallsBackToReleasePageAndUsesFallbackUrl()
    {
        const string json = """
            {
              "tag_name": "v1.1.0",
              "body": "",
              "assets": [
                { "name": "Caudalio-Setup-1.1.0.exe", "browser_download_url": "https://example.test/setup.exe" }
              ]
            }
            """;

        UpdateInfo? info = UpdateChecker.Parse(json, new Version(1, 0, 0), "https://fallback.test/release");

        Assert.NotNull(info);
        Assert.Null(info!.DownloadUrl);
        Assert.Equal("https://fallback.test/release", info.ReleaseUrl);
        Assert.Equal(info.ReleaseUrl, info.TargetUrl);
        Assert.Equal("", info.Notes);
        Assert.Null(info.PublishedAt);
    }

    [Fact]
    public void Parse_PortableZipNamedExe_IsUsedWhenNoPlainExe()
    {
        const string json = """
            {
              "tag_name": "v1.2.0",
              "html_url": "https://example.test/r",
              "assets": [
                { "name": "Caudalio-Setup-1.2.0.exe", "browser_download_url": "https://example.test/setup.exe" },
                { "name": "Caudalio-1.2.0-win-x64.exe", "browser_download_url": "https://example.test/portable.exe" }
              ]
            }
            """;

        UpdateInfo? info = UpdateChecker.Parse(json, new Version(1, 0, 0));

        Assert.NotNull(info);
        Assert.Equal("https://example.test/portable.exe", info!.DownloadUrl);
    }

    [Theory]
    [InlineData("esto no es json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"tag_name\": 123}")]
    [InlineData("{\"tag_name\": \"sin-version\"}")]
    public void Parse_InvalidOrIncompleteJson_ReturnsNull(string json)
    {
        Assert.Null(UpdateChecker.Parse(json, new Version(1, 0, 0)));
    }
}
