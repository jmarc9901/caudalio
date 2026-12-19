using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace EtwProbe;

/// <summary>Identidad completa de un proceso: nombre, ruta, editor y firma.</summary>
internal sealed record ProcessInfo(
    int Pid,
    string Name,
    string? ImagePath,
    string? Company,
    string? Product,
    string? Description,
    string? FileVersion,
    SignatureInfo Signature)
{
    /// <summary>Editor: preferimos el firmante real sobre la cadena CompanyName del EXE.</summary>
    public string Editor => Signature.Signer ?? Company ?? "-";

    public string Trust => Signature.Label;
}

/// <summary>Resuelve identidades de proceso con cache (las firmas son caras de verificar).</summary>
internal static class ProcessCatalog
{
    private static readonly ConcurrentDictionary<int, ProcessInfo> ByPid = new();
    private static readonly ConcurrentDictionary<string, SignatureInfo> ByPath = new(StringComparer.OrdinalIgnoreCase);

    public static ProcessInfo Get(int pid) => ByPid.GetOrAdd(pid, Resolve);

    private static ProcessInfo Resolve(int pid)
    {
        string? name = null;
        string? path = null;

        try
        {
            using var process = Process.GetProcessById(pid);
            name = process.ProcessName;
            try { path = process.MainModule?.FileName; } catch { /* proceso protegido o del sistema */ }
        }
        catch { /* proceso ya terminado */ }

        // MainModule falla en procesos protegidos; QueryFullProcessImageName suele funcionar.
        path ??= NativeProcess.TryGetImagePath(pid);

        if (pid == 0) name ??= "Idle";
        if (pid == 4) name ??= "System";
        name ??= $"PID {pid}";

        if (string.IsNullOrEmpty(path))
            return new ProcessInfo(pid, name, null, null, null, null, null,
                new SignatureInfo(SignatureState.Unsigned, null));

        string? company = null, product = null, description = null, version = null;
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            company = NullIfEmpty(info.CompanyName);
            product = NullIfEmpty(info.ProductName);
            description = NullIfEmpty(info.FileDescription);
            version = NullIfEmpty(info.FileVersion);
        }
        catch { /* recursos de version ilegibles */ }

        SignatureInfo signature = ByPath.GetOrAdd(path, Authenticode.Inspect);

        return new ProcessInfo(pid, name, path, company, product, description, version, signature);
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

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
