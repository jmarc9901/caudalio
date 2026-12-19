using System.Collections.Concurrent;
using System.Text;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace EtwProbe;

/// <summary>Bytes acumulados por un PID en un intervalo de tiempo.</summary>
internal readonly record struct IntervalSample(int Pid, long Up, long Down);

internal sealed class Counter
{
    public long Up;
    public long Down;
}

/// <summary>
/// Consumo de red por proceso leyendo el proveedor ETW Microsoft-Windows-Kernel-Network.
/// Los eventos de interes son TcpIp/Send-Recv (IDs 10/11 IPv4, 26/27 IPv6) y
/// UdpIp/Send-Recv (IDs 42/43 IPv4, 58/59 IPv6); todos llevan los campos PID y size.
/// </summary>
internal sealed class EtwNetworkMonitor : IDisposable
{
    public static readonly Guid ProviderGuid = new("7dd42a49-5329-4832-8dfd-43d979153a88");

    /// <summary>KERNEL_NETWORK_KEYWORD_IPV4 (0x10) | KERNEL_NETWORK_KEYWORD_IPV6 (0x20).</summary>
    private const ulong Keywords = 0x30;

    // IDs de evento que representan bytes reales (ver manifiesto del proveedor).
    private static readonly HashSet<int> SendEvents = new() { 10, 26, 42, 58 };
    private static readonly HashSet<int> RecvEvents = new() { 11, 27, 43, 59 };

    private readonly TraceEventSession _session;
    private readonly Thread _thread;
    private readonly ConcurrentDictionary<int, Counter> _interval = new();
    private readonly ConcurrentDictionary<int, Counter> _lifetime = new();
    private readonly Action<string>? _rawLog;

    private int _rawRemaining;
    private long _eventsSeen;
    private long _loopbackDown;
    private long _loopbackUp;

    public EtwNetworkMonitor(int dumpEvents, Action<string>? rawLog)
    {
        _rawLog = rawLog;
        _rawRemaining = dumpEvents;

        var sessionName = $"BandwidthMonitorProbe-{Guid.NewGuid():N}";
        _session = new TraceEventSession(sessionName);

        try
        {
            _session.EnableProvider(ProviderGuid, TraceEventLevel.Verbose, Keywords);
        }
        catch
        {
            _session.Dispose();
            throw;
        }

        _session.Source.Dynamic.All += OnEvent;

        _thread = new Thread(ProcessLoop)
        {
            IsBackground = true,
            Name = "ETW-KernelNetwork"
        };
        _thread.Start();
    }

    public long EventsSeen => Interlocked.Read(ref _eventsSeen);

    /// <summary>Trafico de loopback (127.0.0.0/8, ::1) que la tarjeta fisica no contabiliza.</summary>
    public (long Down, long Up) LoopbackTotals =>
        (Interlocked.Read(ref _loopbackDown), Interlocked.Read(ref _loopbackUp));

    private void ProcessLoop()
    {
        try
        {
            _session.Source.Process();
        }
        catch
        {
            // Se cierra de forma normal al liberar la sesion; no hay nada que propagar aqui.
        }
    }

    private void OnEvent(TraceEvent traceEvent)
    {
        if (traceEvent.ProviderGuid != ProviderGuid)
            return;

        Interlocked.Increment(ref _eventsSeen);

        if (_rawRemaining > 0 && Interlocked.Decrement(ref _rawRemaining) >= 0)
            DumpRaw(traceEvent);

        bool? inbound = IsInbound(traceEvent);
        if (inbound is null)
            return;

        if (!TryGetUInt32(traceEvent, "PID", 0, out uint pid))
            return;
        if (!TryGetUInt32(traceEvent, "size", 1, out uint size))
            return;

        // El loopback no sale a la tarjeta fisica: se contabiliza aparte para no
        // inflar el total y para que la comparacion con los contadores NIC cuadre.
        if (IsLoopback(traceEvent))
        {
            if (inbound.Value)
                Interlocked.Add(ref _loopbackDown, size);
            else
                Interlocked.Add(ref _loopbackUp, size);
            return;
        }

        var interval = _interval.GetOrAdd((int)pid, static _ => new Counter());
        var lifetime = _lifetime.GetOrAdd((int)pid, static _ => new Counter());

        if (inbound.Value)
        {
            Interlocked.Add(ref interval.Down, size);
            Interlocked.Add(ref lifetime.Down, size);
        }
        else
        {
            Interlocked.Add(ref interval.Up, size);
            Interlocked.Add(ref lifetime.Up, size);
        }
    }

    /// <summary>Direccion del trafico, o null si el evento no transporta bytes de usuario.</summary>
    private static bool? IsInbound(TraceEvent traceEvent)
    {
        // Los IDs del manifiesto son estables y solo cuatro por familia llevan bytes.
        int eventId = (int)traceEvent.ID;
        if (RecvEvents.Contains(eventId))
            return true;
        if (SendEvents.Contains(eventId))
            return false;

        // Respaldo por nombre (los nombres reales son "Datareceived." / "Datasent.").
        string name = traceEvent.EventName ?? "";
        if (name.Contains("received", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("recv", StringComparison.OrdinalIgnoreCase))
            return true;
        if (name.Contains("sent", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("send", StringComparison.OrdinalIgnoreCase))
            return false;

        return null; // Connect, Disconnect, Retransmit, Accept, Fail, TcpCopy...
    }

    /// <summary>Indica si alguno de los extremos del paquete es una direccion de loopback.</summary>
    private static bool IsLoopback(TraceEvent traceEvent) =>
        IsLoopbackAddress(GetPayload(traceEvent, "saddr")) ||
        IsLoopbackAddress(GetPayload(traceEvent, "daddr"));

    private static bool IsLoopbackAddress(object? raw) => raw switch
    {
        // IPv4 se publica como entero en orden de bytes de red: 127.0.0.1 = 0x0100007F.
        uint u => (u & 0xFF) == 127,
        int i => ((uint)i & 0xFF) == 127,
        byte[] { Length: 4 } b => b[0] == 127,
        // ::1
        byte[] { Length: 16 } b => IsIPv6Loopback(b),
        _ => false
    };

    private static bool IsIPv6Loopback(byte[] address)
    {
        for (int i = 0; i < 15; i++)
            if (address[i] != 0)
                return false;
        return address[15] == 1;
    }

    private static object? GetPayload(TraceEvent traceEvent, string fieldName)
    {
        string[]? names = traceEvent.PayloadNames;
        if (names is null)
            return null;

        for (int i = 0; i < names.Length; i++)
            if (string.Equals(names[i], fieldName, StringComparison.OrdinalIgnoreCase))
                return traceEvent.PayloadValue(i);

        return null;
    }

    /// <summary>
    /// Lee un campo del payload por nombre; si el manifiesto no expone nombres,
    /// usa la posicion conocida del campo como respaldo.
    /// </summary>
    private static bool TryGetUInt32(TraceEvent traceEvent, string fieldName, int fallbackIndex, out uint value)
    {
        value = 0;

        string[]? names = traceEvent.PayloadNames;
        if (names is { Length: > 0 })
        {
            for (int i = 0; i < names.Length; i++)
            {
                if (!string.Equals(names[i], fieldName, StringComparison.OrdinalIgnoreCase))
                    continue;
                return TryConvert(traceEvent.PayloadValue(i), out value);
            }
            return false;
        }

        try
        {
            return TryConvert(traceEvent.PayloadValue(fallbackIndex), out value);
        }
        catch
        {
            return false;
        }
    }

    private static bool TryConvert(object? raw, out uint value)
    {
        value = 0;
        switch (raw)
        {
            case uint u: value = u; return true;
            case int i: value = unchecked((uint)i); return true;
            case ushort us: value = us; return true;
            case byte b: value = b; return true;
            case ulong ul: value = unchecked((uint)ul); return true;
            case long l: value = unchecked((uint)l); return true;
            default: return false;
        }
    }

    private void DumpRaw(TraceEvent traceEvent)
    {
        var sb = new StringBuilder();
        sb.Append("RAW  id=").Append((int)traceEvent.ID)
          .Append("  name='").Append(traceEvent.EventName).Append('\'')
          .Append("  task='").Append(traceEvent.TaskName).Append('\'')
          .Append("  opcode='").Append(traceEvent.OpcodeName).Append('\'')
          .Append("  level=").Append(traceEvent.Level)
          .Append("  fields=");

        string[]? names = traceEvent.PayloadNames;
        if (names is not { Length: > 0 })
        {
            sb.Append("(el manifiesto no expone nombres de campo)");
        }
        else
        {
            sb.Append('{');
            for (int i = 0; i < names.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(names[i]).Append('=').Append(Describe(() => traceEvent.PayloadValue(i)));
            }
            sb.Append('}');
        }

        _rawLog?.Invoke(sb.ToString());
    }

    private static string Describe(Func<object?> read)
    {
        try
        {
            object? value = read();
            return value switch
            {
                null => "null",
                byte[] bytes => Convert.ToHexString(bytes.AsSpan(0, Math.Min(bytes.Length, 8))) +
                                (bytes.Length > 8 ? ".." : ""),
                _ => value.ToString() ?? "?"
            };
        }
        catch
        {
            return "?";
        }
    }

    /// <summary>Devuelve el consumo del ultimo intervalo y reinicia sus contadores.</summary>
    public IReadOnlyList<IntervalSample> SnapshotAndReset()
    {
        var samples = new List<IntervalSample>(_interval.Count);

        foreach (int pid in _interval.Keys)
        {
            if (!_interval.TryRemove(pid, out Counter? counter))
                continue;

            long up = Interlocked.Read(ref counter.Up);
            long down = Interlocked.Read(ref counter.Down);
            if (up != 0 || down != 0)
                samples.Add(new IntervalSample(pid, up, down));
        }

        samples.Sort(static (a, b) => (b.Down + b.Up).CompareTo(a.Down + a.Up));
        return samples;
    }

    /// <summary>Acumulado de toda la captura por PID.</summary>
    public IReadOnlyList<IntervalSample> LifetimeTotals()
    {
        var samples = new List<IntervalSample>(_lifetime.Count);

        foreach (var pair in _lifetime)
            samples.Add(new IntervalSample(pair.Key,
                Interlocked.Read(ref pair.Value.Up),
                Interlocked.Read(ref pair.Value.Down)));

        samples.Sort(static (a, b) => (b.Down + b.Up).CompareTo(a.Down + a.Up));
        return samples;
    }

    public void Dispose()
    {
        try { _session.Source.StopProcessing(); } catch { }
        try { _thread.Join(TimeSpan.FromSeconds(3)); } catch { }
        try { _session.Dispose(); } catch { }
    }
}
