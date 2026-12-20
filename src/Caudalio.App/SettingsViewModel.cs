using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Caudalio.Core;

namespace Caudalio.App;

/// <summary>Vista "Ajustes": retencion, arranque, bandeja, URLs de test y datos.</summary>
public sealed class SettingsViewModel : INotifyPropertyChanged
{
    private static readonly int[] RetentionValues = { 3, 7, 30, 90, 365 };

    private readonly AppServices _services;

    /// <summary>Version leida del ensamblado (unica fuente: Directory.Build.props).</summary>
    public static string AppVersion { get; } = ReadAppVersion();

    private readonly UpdateChecker _updates = new();

    private int _retentionIndex = 1;
    private bool _startWithWindows;
    private bool _minimizeToTray;
    private bool _closeToTray;
    private string _latencyUrl;
    private string _downloadUrl;
    private string _uploadUrl;
    private string _message = "";
    private string _updateStatus = "Pulsa «Buscar actualizaciones» para comprobar si hay una versión nueva.";
    private string _updateActionText = "";
    private string? _updateTargetUrl;
    private bool _updateAvailable;
    private bool _checkingUpdates;

    public SettingsViewModel(AppServices services)
    {
        _services = services;

        AppSettings settings = services.Settings;
        int index = Array.IndexOf(RetentionValues, settings.RetentionDays);
        _retentionIndex = index < 0 ? 1 : index;

        _startWithWindows = settings.StartWithWindows;
        _minimizeToTray = settings.MinimizeToTray;
        _closeToTray = settings.CloseToTray;
        _latencyUrl = settings.LatencyUrl;
        _downloadUrl = settings.DownloadUrl;
        _uploadUrl = settings.UploadUrl;
    }

    public string[] RetentionChoices { get; } = RetentionValues.Select(Label).ToArray();

    public string VersionText => $"Caudalio {AppVersion}";

    public string DeveloperText => "Juan Marcos Bravo Medina - JMarc";

    public string LocationText => "Santiago de Cuba, Cuba";

    public string RepositoryLabel => "github.com/jmarc9901/caudalio";

    public string DataFolder => DataPaths.Root;

    public bool CloseToTray
    {
        get => _closeToTray;
        set { _closeToTray = value; Raise(); }
    }

    public string UpdateStatus
    {
        get => _updateStatus;
        private set { _updateStatus = value; Raise(); }
    }

    public string UpdateActionText
    {
        get => _updateActionText;
        private set { _updateActionText = value; Raise(); }
    }

    public bool UpdateAvailable
    {
        get => _updateAvailable;
        private set { _updateAvailable = value; Raise(); }
    }

    public bool CanCheckUpdates
    {
        get => !_checkingUpdates;
        private set { _checkingUpdates = !value; Raise(); }
    }

    public int RetentionIndex
    {
        get => _retentionIndex;
        set { _retentionIndex = value; Raise(); }
    }

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set { _startWithWindows = value; Raise(); }
    }

    public bool MinimizeToTray
    {
        get => _minimizeToTray;
        set { _minimizeToTray = value; Raise(); }
    }

    public string LatencyUrl
    {
        get => _latencyUrl;
        set { _latencyUrl = value ?? ""; Raise(); }
    }

    public string DownloadUrl
    {
        get => _downloadUrl;
        set { _downloadUrl = value ?? ""; Raise(); }
    }

    public string UploadUrl
    {
        get => _uploadUrl;
        set { _uploadUrl = value ?? ""; Raise(); }
    }

    public string Message
    {
        get => _message;
        private set { _message = value; Raise(); }
    }

    public async Task RefreshAutostartAsync()
    {
        try
        {
            bool enabled = await StartupRegistration.IsEnabledAsync();
            _startWithWindows = enabled;
            Raise(nameof(StartWithWindows));
        }
        catch
        {
            // se mantiene el valor guardado
        }
    }

    public async Task SaveAsync()
    {
        AppSettings settings = _services.Settings;

        settings.RetentionDays = RetentionValues[Math.Clamp(_retentionIndex, 0, RetentionValues.Length - 1)];
        settings.MinimizeToTray = MinimizeToTray;
        settings.CloseToTray = CloseToTray;
        settings.LatencyUrl = LatencyUrl.Trim();
        settings.DownloadUrl = DownloadUrl.Trim();
        settings.UploadUrl = UploadUrl.Trim();

        if (StartWithWindows != settings.StartWithWindows)
        {
            try
            {
                if (StartWithWindows)
                {
                    var (ok, error) = await StartupRegistration.EnableAsync(_services.ExecutablePath);
                    if (!ok)
                    {
                        Message = "No se pudo activar el inicio con Windows: " + error;
                        return;
                    }
                }
                else
                {
                    await StartupRegistration.DisableAsync();
                }

                settings.StartWithWindows = StartWithWindows;
            }
            catch (Exception ex)
            {
                Message = "Error al configurar el inicio con Windows: " + ex.Message;
                return;
            }
        }

        settings.Save(DataPaths.SettingsFile);

        try
        {
            await Task.Run(() => _services.Store.Purge(TimeSpan.FromDays(settings.RetentionDays)));
        }
        catch
        {
            // la purga se repetira en el siguiente arranque
        }

        Message = "Ajustes guardados.";
    }

    public void OpenDataFolder()
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", DataPaths.Root) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Message = "No se pudo abrir la carpeta: " + ex.Message;
        }
    }

    public async Task EraseHistoryAsync()
    {
        try
        {
            await Task.Run(() => _services.Store.EraseHistory());
            Message = "Histórico borrado.";
        }
        catch (Exception ex)
        {
            Message = "Error al borrar el histórico: " + ex.Message;
        }
    }

    /// <summary>Consulta GitHub Releases y actualiza el estado del bloque de actualizaciones.</summary>
    public async Task CheckUpdatesAsync(bool silent)
    {
        if (_checkingUpdates)
            return;

        CanCheckUpdates = false;
        UpdateStatus = "Buscando actualizaciones...";

        try
        {
            UpdateInfo? info = await _updates.CheckAsync(ParseVersion(AppVersion));

            if (info is null)
            {
                UpdateAvailable = false;
                UpdateActionText = "";
                _updateTargetUrl = null;
                UpdateStatus = $"Tienes la última versión ({AppVersion}).";
            }
            else
            {
                _updateTargetUrl = info.TargetUrl;
                UpdateActionText = $"Descargar {info.Version.Major}.{info.Version.Minor}.{info.Version.Build}";
                UpdateAvailable = true;
                string when = info.PublishedAt is DateTime date
                    ? $" · publicada el {date.ToLocalTime():dd/MM/yyyy}"
                    : "";
                UpdateStatus = $"Nueva versión disponible: {info.Version.Major}.{info.Version.Minor}.{info.Version.Build}{when}. " +
                               "La descarga se abre en tu navegador.";
                Message = "";
            }
        }
        catch (Exception ex)
        {
            UpdateAvailable = false;
            UpdateActionText = "";
            _updateTargetUrl = null;
            UpdateStatus = silent
                ? "No se pudo comprobar si hay actualizaciones (revisa tu conexión)."
                : "No se pudo comprobar si hay actualizaciones: " + ex.Message;
        }
        finally
        {
            CanCheckUpdates = true;
        }
    }

    public void OpenUpdateDownload()
    {
        if (!string.IsNullOrWhiteSpace(_updateTargetUrl))
            OpenExternal(_updateTargetUrl);
    }

    public void OpenRepository() => OpenExternal(UpdateChecker.RepositoryUrl);

    private void OpenExternal(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Message = "No se pudo abrir el navegador: " + ex.Message;
        }
    }

    private static string ReadAppVersion()
    {
        Version? version = typeof(SettingsViewModel).Assembly.GetName().Version;
        return version is null
            ? "0.0.0"
            : $"{version.Major}.{version.Minor}.{Math.Max(0, version.Build)}";
    }

    private static Version ParseVersion(string text) =>
        Version.TryParse(text, out Version? version)
            ? new Version(version.Major, version.Minor, Math.Max(0, version.Build))
            : new Version(1, 0, 0);

    private static string Label(int days) => days >= 365 ? "365 días" : $"{days} días";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise([CallerMemberName] string? property = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
