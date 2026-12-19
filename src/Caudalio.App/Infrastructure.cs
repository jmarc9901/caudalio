using System.IO;
using Caudalio.Core;

namespace Caudalio.App;

/// <summary>Rutas de datos de la aplicacion (%LOCALAPPDATA%\Caudalio).</summary>
internal static class DataPaths
{
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Caudalio");

    public static string DatabaseFile => Path.Combine(Root, "history.db");

    public static string LogFile => Path.Combine(Root, "app.log");

    public static string SettingsFile => Path.Combine(Root, "settings.json");

    public static string OuiFile => Path.Combine(Root, "oui-prefixes.txt");

    static DataPaths()
    {
        try { Directory.CreateDirectory(Root); } catch { /* sin permisos de escritura */ }
    }
}

/// <summary>Log minimo a fichero: la app no tiene consola, asi que esto es lo que se puede diagnosticar.</summary>
internal static class AppLog
{
    private static readonly object Gate = new();
    private static bool _started;

    public static void Start()
    {
        if (_started)
            return;
        _started = true;

        try
        {
            var file = new FileInfo(DataPaths.LogFile);
            if (file.Exists && file.Length > 2_000_000)
                file.Delete();
        }
        catch { /* si no se puede rotar, se sigue escribiendo */ }
    }

    public static void Info(string message) => Write("INFO", message);

    public static void Error(string message, Exception? exception = null) =>
        Write("ERROR", exception is null
            ? message
            : $"{message} :: {exception.GetType().Name}: {exception.Message} :: {exception.StackTrace}");

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                File.AppendAllText(
                    DataPaths.LogFile,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}");
            }
        }
        catch { /* nunca romper la app por un fallo de log */ }
    }
}

/// <summary>Servicios compartidos por la ventana y sus vistas.</summary>
public sealed class AppServices
{
    public required AppSettings Settings { get; init; }
    public required DataStore Store { get; init; }
    public required OuiDatabase Oui { get; init; }
    public required QosLimiter Limiter { get; init; }
    public required MonitorEngine Engine { get; init; }
    public required string ExecutablePath { get; init; }
    public System.Windows.Forms.NotifyIcon? Tray { get; set; }
}
