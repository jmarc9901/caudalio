using Xunit;

namespace Caudalio.Core.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "caudalio-settings-" + Guid.NewGuid().ToString("N"));

    public SettingsTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* limpieza best-effort */ }
    }

    private string FilePath => Path.Combine(_dir, "settings.json");

    [Fact]
    public void Defaults_AreSensible()
    {
        var settings = new AppSettings();

        Assert.Equal(7, settings.RetentionDays);
        Assert.False(settings.StartWithWindows);
        Assert.True(settings.MinimizeToTray);
        Assert.True(settings.CloseToTray);
        Assert.Equal(8, settings.DownloadSeconds);
        Assert.Equal(6, settings.UploadSeconds);
        Assert.Contains("speed.cloudflare.com", settings.LatencyUrl);
        Assert.Contains("speed.cloudflare.com", settings.DownloadUrl);
        Assert.Contains("speed.cloudflare.com", settings.UploadUrl);
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefaults()
    {
        AppSettings loaded = AppSettings.Load(FilePath);

        Assert.Equal(7, loaded.RetentionDays);
        Assert.True(loaded.MinimizeToTray);
        Assert.True(loaded.CloseToTray);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsAllValues()
    {
        var settings = new AppSettings
        {
            RetentionDays = 90,
            StartWithWindows = true,
            MinimizeToTray = false,
            CloseToTray = false,
            LatencyUrl = "https://example.test/ping",
            DownloadUrl = "https://example.test/down",
            UploadUrl = "https://example.test/up",
            DownloadSeconds = 12,
            UploadSeconds = 9
        };

        settings.Save(FilePath);
        AppSettings loaded = AppSettings.Load(FilePath);

        Assert.Equal(90, loaded.RetentionDays);
        Assert.True(loaded.StartWithWindows);
        Assert.False(loaded.MinimizeToTray);
        Assert.False(loaded.CloseToTray);
        Assert.Equal("https://example.test/ping", loaded.LatencyUrl);
        Assert.Equal("https://example.test/down", loaded.DownloadUrl);
        Assert.Equal("https://example.test/up", loaded.UploadUrl);
        Assert.Equal(12, loaded.DownloadSeconds);
        Assert.Equal(9, loaded.UploadSeconds);
    }

    [Fact]
    public void Load_CorruptJson_ReturnsDefaults()
    {
        File.WriteAllText(FilePath, "{ esto no es JSON valido ");

        AppSettings loaded = AppSettings.Load(FilePath);

        Assert.Equal(7, loaded.RetentionDays);
        Assert.True(loaded.MinimizeToTray);
    }

    [Fact]
    public void Load_ClampsOutOfRangeValuesAndFillsEmptyUrls()
    {
        File.WriteAllText(FilePath, """
            {
              "RetentionDays": 0,
              "DownloadSeconds": 999,
              "UploadSeconds": 1,
              "LatencyUrl": "   ",
              "DownloadUrl": "",
              "UploadUrl": null
            }
            """);

        AppSettings loaded = AppSettings.Load(FilePath);

        Assert.Equal(1, loaded.RetentionDays);
        Assert.Equal(30, loaded.DownloadSeconds);
        Assert.Equal(3, loaded.UploadSeconds);
        Assert.Contains("speed.cloudflare.com", loaded.LatencyUrl);
        Assert.Contains("speed.cloudflare.com", loaded.DownloadUrl);
        Assert.Contains("speed.cloudflare.com", loaded.UploadUrl);
    }

    [Fact]
    public void Save_NormalizesBeforeWriting()
    {
        var settings = new AppSettings { RetentionDays = 9999, DownloadSeconds = 1, UploadSeconds = 120 };

        settings.Save(FilePath);
        AppSettings loaded = AppSettings.Load(FilePath);

        Assert.Equal(365, loaded.RetentionDays);
        Assert.Equal(3, loaded.DownloadSeconds);
        Assert.Equal(30, loaded.UploadSeconds);
    }
}
