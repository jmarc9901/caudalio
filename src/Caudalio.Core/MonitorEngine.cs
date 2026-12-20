using System.Diagnostics;

namespace Caudalio.Core;

/// <summary>
/// Orquesta la captura: abre la sesion ETW, compara con los contadores de la
/// tarjeta cada segundo, resuelve identidades, guarda el historico y publica
/// un <see cref="MonitorTick"/> por intervalo.
/// </summary>
public sealed class MonitorEngine : IDisposable
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(1);

    private readonly object _gate = new();
    private readonly Stopwatch _clock = new();
    private readonly TrafficDatabase? _database;

    private System.Threading.Timer? _timer;
    private EtwNetworkMonitor? _etw;
    private (long Rx, long Tx) _lastNic;
    private int _busy;
    private volatile bool _paused;

    public event EventHandler<MonitorTick>? Tick;
    public event EventHandler<Exception>? Faulted;

    public MonitorEngine(string? databasePath = null, int retentionDays = 7)
    {
        if (!string.IsNullOrWhiteSpace(databasePath))
            _database = new TrafficDatabase(
                databasePath, TimeSpan.FromDays(Math.Clamp(retentionDays, 1, 365)));
    }

    public bool IsRunning { get; private set; }
    public bool IsPaused => _paused;
    public string? DatabasePath => _database?.FilePath;

    /// <summary>Abre la sesion ETW y arranca el bucle de medida. Requiere administrador.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (IsRunning)
                return;

            _etw = new EtwNetworkMonitor();
            _lastNic = InterfaceCounters.Capture().Totals;
            _paused = false;
            _clock.Restart();
            _timer = new System.Threading.Timer(OnTimer, null, TickInterval, TickInterval);
            IsRunning = true;
        }
    }

    /// <summary>Deja de publicar muestras sin cerrar la sesion ETW.</summary>
    public void Pause()
    {
        if (!IsRunning)
            return;
        _paused = true;
    }

    public void Resume()
    {
        lock (_gate)
        {
            if (!IsRunning)
                return;

            _etw?.ResetInterval();
            _lastNic = InterfaceCounters.Capture().Totals;
            _clock.Restart();
            _paused = false;
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            _etw?.Dispose();
            _etw = null;
            IsRunning = false;
            _paused = false;
        }
    }

    public long CountStoredRows() => _database?.CountUsageRows() ?? 0;

    private void OnTimer(object? state)
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1)
            return; // el tick anterior sigue trabajando

        try
        {
            if (_paused)
            {
                _etw?.ResetInterval();
                _lastNic = InterfaceCounters.Capture().Totals;
                _clock.Restart();
                return;
            }

            EtwNetworkMonitor? etw = _etw;
            if (etw is null)
                return;

            double seconds = Math.Max(0.2, _clock.Elapsed.TotalSeconds);
            _clock.Restart();

            EtwSnapshot snapshot = etw.SnapshotAndReset();
            NicSnapshot nic = InterfaceCounters.Capture();

            long nicDown = Math.Max(0, nic.Rx - _lastNic.Rx);
            long nicUp = Math.Max(0, nic.Tx - _lastNic.Tx);
            _lastNic = nic.Totals;

            var processes = new List<ProcessTraffic>(snapshot.Processes.Count);
            long etwRx = 0;
            long etwTx = 0;

            foreach (TrafficDelta delta in snapshot.Processes)
            {
                ProcessInfo info = ProcessCatalog.Get(delta.Pid);
                long down = (long)(delta.Down / seconds);
                long up = (long)(delta.Up / seconds);

                etwRx += down;
                etwTx += up;

                processes.Add(new ProcessTraffic(
                    delta.Pid, info.Name, info.ImagePath, info.Editor, info.Signature.State, down, up));
            }

            processes.Sort(static (a, b) => (b.Down + b.Up).CompareTo(a.Down + a.Up));

            var tick = new MonitorTick
            {
                Timestamp = DateTime.Now,
                IntervalSeconds = seconds,
                Processes = processes,
                NicRx = (long)(nicDown / seconds),
                NicTx = (long)(nicUp / seconds),
                EtwRx = etwRx,
                EtwTx = etwTx,
                LoopbackRx = (long)(snapshot.LoopbackDown / seconds),
                LoopbackTx = (long)(snapshot.LoopbackUp / seconds)
            };

            // Un fallo del disco no debe congelar la vista en vivo: se avisa y se
            // sigue publicando la muestra en memoria.
            try
            {
                _database?.Record(tick);
            }
            catch (Exception ex)
            {
                Faulted?.Invoke(this, ex);
            }

            Tick?.Invoke(this, tick);
        }
        catch (Exception ex)
        {
            Faulted?.Invoke(this, ex);
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    public void Dispose()
    {
        Stop();
        _database?.Dispose();
    }
}
