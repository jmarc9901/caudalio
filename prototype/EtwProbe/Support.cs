using System.Text;

namespace EtwProbe;

/// <summary>Opciones de linea de comandos.</summary>
internal sealed class ProbeOptions
{
    public int DurationSeconds { get; private set; } = 15;
    public int Top { get; private set; } = 15;
    public int DumpEvents { get; private set; }
    public string? OutputPath { get; private set; }
    public bool ShowHelp { get; private set; }

    public static ProbeOptions Parse(string[] args)
    {
        var options = new ProbeOptions();

        for (int i = 0; i < args.Length; i++)
        {
            string Current() => args[i];
            string Next(string name) => i + 1 < args.Length
                ? args[++i]
                : throw new ArgumentException($"Falta el valor de {name}");

            switch (Current().ToLowerInvariant())
            {
                case "--seconds" or "-s":
                    options.DurationSeconds = Math.Max(1, int.Parse(Next("--seconds")));
                    break;
                case "--top" or "-t":
                    options.Top = Math.Max(1, int.Parse(Next("--top")));
                    break;
                case "--dump" or "-d":
                    options.DumpEvents = Math.Max(0, int.Parse(Next("--dump")));
                    break;
                case "--out" or "-o":
                    options.OutputPath = Next("--out");
                    break;
                case "--help" or "-h" or "/?":
                    options.ShowHelp = true;
                    break;
                default:
                    throw new ArgumentException($"Argumento desconocido: {Current()}");
            }
        }

        options.OutputPath ??= Path.Combine(
            Path.GetTempPath(),
            $"etwprobe-{DateTime.Now:yyyyMMdd-HHmmss}.log");

        return options;
    }

    public const string Usage = """
        EtwProbe - mide el consumo de red por proceso con ETW (Microsoft-Windows-Kernel-Network).

        Uso:
          EtwProbe [opciones]

        Opciones:
          -s, --seconds <n>   Duracion de la captura en segundos (por defecto 15).
          -t, --top <n>       Numero de procesos a mostrar por segundo (por defecto 15).
          -d, --dump <n>      Vuelca los primeros n eventos ETW en crudo (para diagnostico).
          -o, --out <ruta>    Fichero de log (por defecto en %TEMP%).
          -h, --help          Muestra esta ayuda.

        Requiere ejecutarse como administrador.
        """;
}

/// <summary>Salida duplicada a consola y fichero (autoflush para poder seguirlo en vivo).</summary>
internal sealed class Output : IDisposable
{
    private readonly StreamWriter? _file;
    private readonly object _gate = new();

    public string? Path { get; }

    private Output(StreamWriter? file, string? path)
    {
        _file = file;
        Path = path;
    }

    public static Output Create(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return new Output(null, null);

        string full = System.IO.Path.GetFullPath(path);
        string? dir = System.IO.Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var stream = new FileStream(full, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
        return new Output(writer, full);
    }

    public void Line(string text)
    {
        lock (_gate)
        {
            try { Console.WriteLine(text); } catch { /* sin consola */ }
            _file?.WriteLine(text);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            try { _file?.Flush(); _file?.Dispose(); } catch { }
        }
    }
}

/// <summary>Formato legible de magnitudes de bytes.</summary>
internal static class Fmt
{
    public static string Bytes(double bytes, bool perSecond = false)
    {
        string unit;
        double value;

        if (bytes < 1024) { value = bytes; unit = "B"; }
        else if (bytes < 1024.0 * 1024) { value = bytes / 1024.0; unit = "KB"; }
        else if (bytes < 1024.0 * 1024 * 1024) { value = bytes / (1024.0 * 1024); unit = "MB"; }
        else { value = bytes / (1024.0 * 1024 * 1024); unit = "GB"; }

        string suffix = perSecond ? "/s" : "";
        return value >= 100 || unit == "B"
            ? $"{value:F0} {unit}{suffix}"
            : $"{value:F2} {unit}{suffix}";
    }
}
