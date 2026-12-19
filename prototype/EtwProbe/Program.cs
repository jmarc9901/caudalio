using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Security.Principal;
using System.Text;

namespace EtwProbe;

internal static class Program
{
    private const int NameWidth = 34;
    private const int EditorWidth = 34;
    private const int RateWidth = 11;

    private static int Main(string[] args)
    {
        ProbeOptions options;
        try
        {
            options = ProbeOptions.Parse(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Argumentos no validos: {ex.Message}");
            Console.Error.WriteLine(ProbeOptions.Usage);
            return 1;
        }

        if (options.ShowHelp)
        {
            Console.WriteLine(ProbeOptions.Usage);
            return 0;
        }

        try { Console.OutputEncoding = Encoding.UTF8; } catch { }

        if (!IsElevated())
        {
            Console.Error.WriteLine("EtwProbe necesita privilegios de administrador para abrir la sesion ETW del kernel.");
            Console.Error.WriteLine("Ejecuta el .exe y acepta el aviso de UAC, o lanza una consola elevada.");
            return 2;
        }

        using Output output = Output.Create(options.OutputPath);

        output.Line("EtwProbe - consumo de red por proceso (ETW: Microsoft-Windows-Kernel-Network)");
        output.Line($"Inicio : {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        output.Line($"Equipo : {Environment.MachineName}   SO: {Environment.OSVersion.VersionString}");
        output.Line($"Duracion: {options.DurationSeconds}s   Top: {options.Top} procesos");
        output.Line($"Log    : {output.Path ?? "(solo consola)"}");

        List<string> adapters = ActiveAdapters(out long nicRxStart, out long nicTxStart);
        output.Line($"Tarjetas contadas: {(adapters.Count == 0 ? "(ninguna)" : string.Join(", ", adapters))}");
        output.Line(new string('=', 118));

        EtwNetworkMonitor monitor;
        try
        {
            monitor = new EtwNetworkMonitor(options.DumpEvents, output.Line);
        }
        catch (Exception ex)
        {
            output.Line($"ERROR al abrir la sesion ETW: {ex.GetType().Name}: {ex.Message}");
            return 3;
        }

        using (monitor)
        {
            output.Line("Sesion ETW iniciada. Midiendo...");
            output.Line("");

            long nicRx = nicRxStart;
            long nicTx = nicTxStart;
            long windowRx = 0;
            long windowTx = 0;

            var clock = Stopwatch.StartNew();
            int tick = 0;

            while (clock.Elapsed.TotalSeconds < options.DurationSeconds)
            {
                Thread.Sleep(1000);
                tick++;

                IReadOnlyList<IntervalSample> samples = monitor.SnapshotAndReset();

                ActiveAdapters(out long rxNow, out long txNow);
                long deltaRx = Math.Max(0, rxNow - nicRx);
                long deltaTx = Math.Max(0, txNow - nicTx);
                nicRx = rxNow;
                nicTx = txNow;
                windowRx += deltaRx;
                windowTx += deltaTx;

                WriteTick(output, tick, samples, deltaRx, deltaTx, options.Top);
            }

            clock.Stop();

            WriteSummary(output, monitor, windowRx, windowTx, clock.Elapsed);
        }

        return 0;
    }

    private static void WriteTick(
        Output output,
        int tick,
        IReadOnlyList<IntervalSample> samples,
        long nicRx,
        long nicTx,
        int top)
    {
        long etwRx = samples.Sum(s => s.Down);
        long etwTx = samples.Sum(s => s.Up);

        output.Line(
            $"[{tick,3}s]  TARJETA  Rx {Fmt.Bytes(nicRx, true),10}  Tx {Fmt.Bytes(nicTx, true),10}" +
            $"   |   ETW  Rx {Fmt.Bytes(etwRx, true),10}  Tx {Fmt.Bytes(etwTx, true),10}");

        WriteHeader(output);

        foreach (IntervalSample sample in samples.Take(top))
            WriteRow(output, sample, perSecond: true);

        if (samples.Count > top)
            output.Line($"{"",8}... y {samples.Count - top} procesos mas");

        output.Line("");
    }

    private static void WriteHeader(Output output)
    {
        output.Line(
            $"{"PID",6}  {"Proceso",-NameWidth}  {"Editor",-EditorWidth}  {"Recepcion",RateWidth}  {"Envio",RateWidth}");
        output.Line(new string('-', 118));
    }

    private static void WriteRow(Output output, IntervalSample sample, bool perSecond)
    {
        ProcessInfo info = ProcessCatalog.Get(sample.Pid);
        output.Line(
            $"{sample.Pid,6}  {Trunc(info.Name, NameWidth),-NameWidth}  {Trunc(info.Editor, EditorWidth),-EditorWidth}" +
            $"  {Fmt.Bytes(sample.Down, perSecond),RateWidth}  {Fmt.Bytes(sample.Up, perSecond),RateWidth}");
    }

    private static void WriteSummary(
        Output output,
        EtwNetworkMonitor monitor,
        long windowRx,
        long windowTx,
        TimeSpan elapsed)
    {
        IReadOnlyList<IntervalSample> lifetime = monitor.LifetimeTotals();
        long etwRx = lifetime.Sum(s => s.Down);
        long etwTx = lifetime.Sum(s => s.Up);
        (long loopbackDown, long loopbackUp) = monitor.LoopbackTotals;

        output.Line(new string('=', 118));
        output.Line($"RESUMEN ({elapsed.TotalSeconds:F1}s de captura, {monitor.EventsSeen:N0} eventos ETW)");
        output.Line(new string('-', 118));
        output.Line($"Tarjeta de red      : Rx {Fmt.Bytes(windowRx),12}   Tx {Fmt.Bytes(windowTx),12}");
        output.Line($"Atribuido a procesos: Rx {Fmt.Bytes(etwRx),12}   Tx {Fmt.Bytes(etwTx),12}");
        output.Line($"Cobertura ETW       : Rx {Percent(etwRx, windowRx),12}   Tx {Percent(etwTx, windowTx),12}");
        output.Line($"Loopback (excluido): Rx {Fmt.Bytes(loopbackDown),12}   Tx {Fmt.Bytes(loopbackUp),12}");
        output.Line("  (ETW mide bytes IP sin loopback; la tarjeta suma cabeceras de enlace, por eso ETW queda algo por debajo)");
        output.Line("");

        output.Line("TOP PROCESOS POR TRAFICO ACUMULADO");
        WriteHeader(output);
        foreach (IntervalSample sample in lifetime.Take(15))
            WriteRow(output, sample, perSecond: false);

        output.Line("");
        output.Line("DETALLE POR EJECUTABLE (nombre, ruta y firma)");
        output.Line(new string('-', 118));

        var byImage = lifetime
            .Select(sample => (Sample: sample, Info: ProcessCatalog.Get(sample.Pid)))
            .GroupBy(x => x.Info.ImagePath ?? $"pid:{x.Info.Pid}")
            .Select(group => new
            {
                Path = group.Key,
                Info = group.First().Info,
                Rx = group.Sum(x => x.Sample.Down),
                Tx = group.Sum(x => x.Sample.Up)
            })
            .OrderByDescending(x => x.Rx + x.Tx)
            .Take(15);

        foreach (var image in byImage)
        {
            output.Line($"{image.Path}");
            output.Line(
                $"    editor : {image.Info.Editor}   |   producto: {image.Info.Product ?? "-"}   |   version: {image.Info.FileVersion ?? "-"}");
            output.Line(
                $"    firma  : {image.Info.Trust}   |   Rx {Fmt.Bytes(image.Rx)}   Tx {Fmt.Bytes(image.Tx)}");
        }
    }

    private static string Percent(long part, long total) =>
        total <= 0 ? "-" : $"{part * 100.0 / total:F1}%";

    /// <summary>Suma los contadores de las tarjetas fisicas activas (excluye loopback y virtuales).</summary>
    private static List<string> ActiveAdapters(out long rx, out long tx)
    {
        var counted = new List<string>();
        rx = 0;
        tx = 0;

        foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up)
                continue;
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                continue;
            if (nic.Speed <= 0)
                continue;

            string description = nic.Description ?? "";
            if (description.Contains("virtual", StringComparison.OrdinalIgnoreCase) ||
                description.Contains("pseudo", StringComparison.OrdinalIgnoreCase) ||
                description.Contains("loopback", StringComparison.OrdinalIgnoreCase) ||
                description.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase) ||
                description.Contains("TAP-", StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                IPInterfaceStatistics statistics = nic.GetIPStatistics();
                rx += statistics.BytesReceived;
                tx += statistics.BytesSent;
                counted.Add($"{nic.Name} ({nic.Speed / 1_000_000} Mbps)");
            }
            catch { /* adaptador sin estadisticas */ }
        }

        return counted;
    }

    private static bool IsElevated()
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static string Trunc(string? value, int width)
    {
        if (string.IsNullOrEmpty(value))
            return "";
        return value.Length <= width ? value : value[..Math.Max(0, width - 1)] + "~";
    }
}
