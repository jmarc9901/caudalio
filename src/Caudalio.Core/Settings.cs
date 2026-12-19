using System.Text.Json;

namespace Caudalio.Core;

/// <summary>Preferencias de la aplicacion, guardadas como JSON.</summary>
public sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public int RetentionDays { get; set; } = 7;
    public bool StartWithWindows { get; set; }
    public bool MinimizeToTray { get; set; } = true;

    /// <summary>Al cerrar la ventana se queda en la bandeja y la captura sigue activa.</summary>
    public bool CloseToTray { get; set; } = true;

    public string LatencyUrl { get; set; } = "https://speed.cloudflare.com/__down?bytes=1";
    public string DownloadUrl { get; set; } = "https://speed.cloudflare.com/__down?bytes=25000000";
    public string UploadUrl { get; set; } = "https://speed.cloudflare.com/__up";
    public int DownloadSeconds { get; set; } = 8;
    public int UploadSeconds { get; set; } = 6;

    public static AppSettings Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                AppSettings? settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path));
                if (settings is not null)
                {
                    settings.Normalize();
                    return settings;
                }
            }
        }
        catch { /* settings corruptos: se usan los valores por defecto */ }

        return new AppSettings();
    }

    public void Save(string path)
    {
        try
        {
            Normalize();
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch { /* si no se puede guardar, la app sigue funcionando */ }
    }

    private void Normalize()
    {
        RetentionDays = Math.Clamp(RetentionDays, 1, 365);
        DownloadSeconds = Math.Clamp(DownloadSeconds, 3, 30);
        UploadSeconds = Math.Clamp(UploadSeconds, 3, 30);

        if (string.IsNullOrWhiteSpace(LatencyUrl))
            LatencyUrl = "https://speed.cloudflare.com/__down?bytes=1";
        if (string.IsNullOrWhiteSpace(DownloadUrl))
            DownloadUrl = "https://speed.cloudflare.com/__down?bytes=25000000";
        if (string.IsNullOrWhiteSpace(UploadUrl))
            UploadUrl = "https://speed.cloudflare.com/__up";
    }
}
