using System.Runtime.InteropServices;
using System.Text;

namespace Caudalio.Core;

/// <summary>Acceso nativo para leer la ruta de procesos protegidos.</summary>
internal static class NativeProcess
{
    private const uint ProcessQueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(
        IntPtr process, uint flags, StringBuilder buffer, ref uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    public static string? TryGetImagePath(int pid)
    {
        IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero)
            return null;

        try
        {
            var buffer = new StringBuilder(1024);
            uint size = (uint)buffer.Capacity;
            return QueryFullProcessImageNameW(handle, 0, buffer, ref size)
                ? buffer.ToString(0, (int)size)
                : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }
}

/// <summary>
/// Resuelve la identidad de un proceso con cache. La verificacion de firma es
/// cara (milisegundos), asi que se hace una vez por ruta de ejecutable.
/// Limitacion conocida: si Windows reutiliza un PID, se conserva la identidad
/// anterior mientras dure la sesion de captura.
/// </summary>
public static class ProcessCatalog
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, ProcessInfo> ByPid = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SignatureInfo> ByPath =
        new(StringComparer.OrdinalIgnoreCase);

    public static ProcessInfo Get(int pid) => ByPid.GetOrAdd(pid, Resolve);

    private static ProcessInfo Resolve(int pid)
    {
        string? name = null;
        string? path = null;

        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            name = process.ProcessName;
            try { path = process.MainModule?.FileName; } catch { /* proceso protegido o del sistema */ }
        }
        catch { /* proceso ya terminado */ }

        path ??= NativeProcess.TryGetImagePath(pid);

        if (pid == 0) name ??= "Idle";
        if (pid == 4) name ??= "System";
        name ??= $"PID {pid}";

        if (string.IsNullOrEmpty(path))
            return new ProcessInfo(pid, name, null, null, null, null, SignatureInfo.None);

        string? company = null, product = null, version = null;
        try
        {
            var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
            company = NullIfEmpty(info.CompanyName);
            product = NullIfEmpty(info.ProductName);
            version = NullIfEmpty(info.FileVersion);
        }
        catch { /* recursos de version ilegibles */ }

        SignatureInfo signature = ByPath.GetOrAdd(path, Authenticode.Inspect);

        return new ProcessInfo(pid, name, path, company, product, version, signature);
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
