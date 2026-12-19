using System.Collections.Concurrent;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace Caudalio.Core;

/// <summary>Bytes de un proceso durante un intervalo.</summary>
public readonly record struct TrafficDelta(int Pid, long Down, long Up);

/// <summary>Foto del intervalo: procesos con actividad y trafico de loopback.</summary>
public sealed record EtwSnapshot(
    IReadOnlyList<TrafficDelta> Processes,
    long LoopbackDown,
    long LoopbackUp);

/// <summary>
/// Consumo de red por proceso leyendo Microsoft-Windows-Kernel-Network.
/// Solo los eventos TcpIp/UdpIp Send-Recv transportan bytes de usuario:
/// IDs 10/11 y 26/27 (TCP IPv4/IPv6), 42/43 y 58/59 (UDP IPv4/IPv6).
/// Requiere privilegios de administrador para abrir la sesion.
/// </summary>
public sealed class EtwNetworkMonitor : IDisposable
{
    public static readonly Guid ProviderGuid = new("7dd42a49-5329-4832-8dfd-43d979153a88");

    /// <summary>KERNEL_NETWORK_KEYWORD_IPV4 (0x10) | KERNEL_NETWORK_KEYWORD_IPV6 (0x20).</summary>
    private const ulong Keywords = 0x30;

    private static readonly HashSet<int> SendEvents = new() { 10, 26, 42, 58 };
    private static readonly HashSet<int> RecvEvents = new() { 11, 27, 43, 59 };

    private readonly TraceEventSession _session;
    private readonly Thread _thread;
    private readonly ConcurrentDictionary<int, Counter> _interval = new();

    private long _loopbackDown;
    private long _loopbackUp;
    private long _eventsSeen;

    public EtwNetworkMonitor()
    {
        _session = new TraceEventSession($"Caudalio-{Guid.NewGuid():N}");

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

    private void ProcessLoop()
    {
        try { _session.Source.Process(); }
        catch { /* se cierra de forma normal al liberar la sesion */ }
    }

    private void OnEvent(TraceEvent traceEvent)
    {
        if (traceEvent.ProviderGuid != ProviderGuid)
            return;

        Interlocked.Increment(ref _eventsSeen);

        bool? inbound = ClassifyDirection(traceEvent);
        if (inbound is null)
            return;

        if (!TryGetUInt32(traceEvent, "size", 1, out uint size))
            return;
        if (!TryGetUInt32(traceEvent, "PID", 0, out uint pid))
            return;

        // El loopback no sale a la tarjeta fisica: se contabiliza aparte para que
        // el total del PC cuadre con los contadores de la tarjeta.
        if (IsLoopback(traceEvent))
        {
            if (inbound.Value)
                Interlocked.Add(ref _loopbackDown, size);
            else
                Interlocked.Add(ref _loopbackUp, size);
            return;
        }

        Counter counter = _interval.GetOrAdd((int)pid, static _ => new Counter());
        if (inbound.Value)
            Interlocked.Add(ref counter.Down, size);
        else
            Interlocked.Add(ref counter.Up, size);
    }

    private static bool? ClassifyDirection(TraceEvent traceEvent)
    {
        int eventId = (int)traceEvent.ID;
        if (RecvEvents.Contains(eventId))
            return true;
        if (SendEvents.Contains(eventId))
            return false;

        string name = traceEvent.EventName ?? "";
        if (name.Contains("received", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("recv", StringComparison.OrdinalIgnoreCase))
            return true;
        if (name.Contains("sent", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("send", StringComparison.OrdinalIgnoreCase))
            return false;

        return null; // Connect, Disconnect, Retransmit, Accept, Fail, TcpCopy...
    }

    private static bool IsLoopback(TraceEvent traceEvent) =>
        IsLoopbackAddress(GetPayload(traceEvent, "saddr")) ||
        IsLoopbackAddress(GetPayload(traceEvent, "daddr"));

    internal static bool IsLoopbackAddress(object? raw) => raw switch
    {
        uint u => (u & 0xFF) == 127,
        int i => ((uint)i & 0xFF) == 127,
        byte[] { Length: 4 } b => b[0] == 127,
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

    /// <summary>Devuelve el consumo del ultimo intervalo y reinicia los contadores.</summary>
    public EtwSnapshot SnapshotAndReset()
    {
        var processes = new List<TrafficDelta>(_interval.Count);

        foreach (int pid in _interval.Keys)
        {
            if (!_interval.TryRemove(pid, out Counter? counter))
                continue;

            long down = Interlocked.Read(ref counter.Down);
            long up = Interlocked.Read(ref counter.Up);
            if (down != 0 || up != 0)
                processes.Add(new TrafficDelta(pid, down, up));
        }

        long loopbackDown = Interlocked.Exchange(ref _loopbackDown, 0);
        long loopbackUp = Interlocked.Exchange(ref _loopbackUp, 0);

        processes.Sort(static (a, b) => (b.Down + b.Up).CompareTo(a.Down + a.Up));
        return new EtwSnapshot(processes, loopbackDown, loopbackUp);
    }

    /// <summary>Descarta lo acumulado (por ejemplo, tras una pausa).</summary>
    public void ResetInterval()
    {
        foreach (int pid in _interval.Keys)
            _interval.TryRemove(pid, out _);

        Interlocked.Exchange(ref _loopbackDown, 0);
        Interlocked.Exchange(ref _loopbackUp, 0);
    }

    public void Dispose()
    {
        try { _session.Source.StopProcessing(); } catch { }
        try { _thread.Join(TimeSpan.FromSeconds(2)); } catch { }
        try { _session.Dispose(); } catch { }
    }

    private sealed class Counter
    {
        public long Up;
        public long Down;
    }
}
