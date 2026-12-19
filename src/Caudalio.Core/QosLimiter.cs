using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Caudalio.Core;

/// <summary>
/// Limita la velocidad de SUBIDA de una aplicacion usando las directivas QoS de
/// Windows (New-NetQosPolicy + ThrottleRate). Windows solo limita el trafico
/// saliente: limitar la descarga requiere un driver de kernel (fase avanzada).
/// </summary>
public sealed class QosLimiter
{
    /// <summary>Nombre estable de la directiva para una ruta concreta.</summary>
    public static string NameFor(string appPath)
    {
        byte[] hash = SHA1.HashData(Encoding.UTF8.GetBytes(appPath.ToLowerInvariant()));
        return "CAUD_" + Convert.ToHexString(hash)[..12];
    }

    public async Task<bool> IsAvailableAsync(CancellationToken ct)
    {
        const string script =
            "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; " +
            "if (Get-Command New-NetQosPolicy -ErrorAction SilentlyContinue) { 'YES' } else { 'NO' }";

        (int code, string output) = await RunAsync(script, ct);
        return code == 0 && output.Contains("YES", StringComparison.Ordinal);
    }

    /// <summary>Aplica el limite. Devuelve null si se aplico o el error de Windows.</summary>
    public async Task<string?> ApplyAsync(string appPath, long bitsPerSecond, CancellationToken ct)
    {
        string name = NameFor(appPath);

        string? error = await CreatePolicyAsync(name, appPath, bitsPerSecond, ct);
        if (error is null)
            return null;

        string fileName = Path.GetFileName(appPath);
        if (!string.Equals(fileName, appPath, StringComparison.OrdinalIgnoreCase))
        {
            string? retry = await CreatePolicyAsync(name, fileName, bitsPerSecond, ct);
            if (retry is null)
                return null;
            return retry;
        }

        return error;
    }

    public async Task<string?> RemoveAsync(string name, CancellationToken ct)
    {
        string script = $@"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Remove-NetQosPolicy -Name '{Escape(name)}' -Confirm:$false -ErrorAction Stop
Write-Output 'OK'";

        (int code, string output) = await RunAsync(script, ct);
        return code == 0 ? null : FirstLines(output);
    }

    /// <summary>Comprueba que la directiva existe realmente en el sistema.</summary>
    public async Task<bool> ExistsAsync(string name, CancellationToken ct)
    {
        string script = $@"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$policy = Get-NetQosPolicy -Name '{Escape(name)}' -ErrorAction SilentlyContinue
if ($policy) {{ 'YES' }} else {{ 'NO' }}";

        (int code, string output) = await RunAsync(script, ct);
        return code == 0 && output.Contains("YES", StringComparison.Ordinal);
    }

    private static async Task<string?> CreatePolicyAsync(
        string name, string match, long bitsPerSecond, CancellationToken ct)
    {
        string script = $@"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'
Remove-NetQosPolicy -Name '{Escape(name)}' -Confirm:$false -ErrorAction SilentlyContinue
New-NetQosPolicy -Name '{Escape(name)}' -AppPathNameMatchCondition '{Escape(match)}' -ThrottleRateActionBitsPerSecond {bitsPerSecond} -ErrorAction Stop | Out-Null
Write-Output 'OK'";

        (int code, string output) = await RunAsync(script, ct);
        return code == 0 ? null : FirstLines(output);
    }

    private static async Task<(int Code, string Output)> RunAsync(string script, CancellationToken ct)
    {
        var info = new ProcessStartInfo("powershell.exe")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        info.ArgumentList.Add("-NoProfile");
        info.ArgumentList.Add("-NonInteractive");
        info.ArgumentList.Add("-ExecutionPolicy");
        info.ArgumentList.Add("Bypass");
        info.ArgumentList.Add("-Command");
        info.ArgumentList.Add(script);

        using Process? process = Process.Start(info);
        if (process is null)
            return (1, "No se pudo iniciar PowerShell.");

        Task<string> stdout = process.StandardOutput.ReadToEndAsync(ct);
        Task<string> stderr = process.StandardError.ReadToEndAsync(ct);

        await process.WaitForExitAsync(ct);

        string output = (await stdout + " " + await stderr).Trim();
        return (process.ExitCode, output);
    }

    private static string Escape(string value) => value.Replace("'", "''");

    private static string FirstLines(string text)
    {
        string[] lines = text
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => !line.StartsWith("+", StringComparison.Ordinal))
            .Take(3)
            .ToArray();

        return lines.Length == 0 ? "Windows rechazo la directiva QoS." : string.Join(" | ", lines);
    }
}
