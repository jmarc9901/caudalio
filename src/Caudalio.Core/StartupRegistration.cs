using System.Diagnostics;

namespace Caudalio.Core;

/// <summary>
/// Arranque con Windows mediante una tarea programada con privilegios maximos.
/// Una entrada normal en el registro mostraria UAC en cada inicio de sesion;
/// la tarea con /RL HIGHEST arranca elevada sin preguntar.
/// </summary>
public static class StartupRegistration
{
    private const string TaskName = "Caudalio";

    public static async Task<bool> IsEnabledAsync()
    {
        (int code, _) = await RunAsync("schtasks.exe", "/Query", "/TN", TaskName);
        return code == 0;
    }

    public static async Task<(bool Ok, string? Error)> EnableAsync(string exePath)
    {
        (int code, string output) = await RunAsync(
            "schtasks.exe", "/Create", "/TN", TaskName,
            "/TR", $"\"{exePath}\"", "/SC", "ONLOGON", "/RL", "HIGHEST", "/F");

        return code == 0 ? (true, null) : (false, output);
    }

    public static async Task DisableAsync()
    {
        await RunAsync("schtasks.exe", "/Delete", "/TN", TaskName, "/F");
    }

    private static async Task<(int Code, string Output)> RunAsync(string file, params string[] args)
    {
        var info = new ProcessStartInfo(file)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        foreach (string arg in args)
            info.ArgumentList.Add(arg);

        using Process? process = Process.Start(info);
        if (process is null)
            return (1, "No se pudo ejecutar schtasks.");

        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();

        return (process.ExitCode, (await stdout + " " + await stderr).Trim());
    }
}
