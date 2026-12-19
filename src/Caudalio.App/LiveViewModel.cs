using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Threading;
using Caudalio.Core;

namespace Caudalio.App;

/// <summary>
/// Vista "En vivo": filas de procesos, totales de la sesion y texto de estado.
/// Todo el trabajo pesado ocurre en el motor; aqui solo se refleja cada tick.
/// </summary>
public sealed class LiveViewModel : INotifyPropertyChanged
{
    private const int IdleRowRetentionTicks = 60;

    private readonly MonitorEngine _engine;
    private readonly ObservableCollection<ProcessRow> _processes = new();
    private readonly Dictionary<int, ProcessRow> _byPid = new();

    private int _tickIndex;
    private bool _paused;
    private string _fault = "";

    private double _displayRx;
    private double _displayTx;
    private long _sessionDown;
    private long _sessionUp;
    private long _sessionEtwDown;
    private long _sessionEtwUp;
    private long _sessionLoopback;
    private long _storedRows;

    private DateTime _startedAt = DateTime.Now;
    private string _linkText = "";

    public LiveViewModel(MonitorEngine engine)
    {
        _engine = engine;
        _engine.Tick += OnTick;
        _engine.Faulted += OnFaulted;
        _linkText = InterfaceCounters.Capture().Description;
        _startedAt = DateTime.Now;

        try { _storedRows = engine.CountStoredRows(); }
        catch { _storedRows = 0; }
    }

    /// <summary>Se dispara con cada muestra para alimentar la grafica.</summary>
    public event Action<double, double>? SampleAdded;

    /// <summary>Se dispara al limpiar la sesion para vaciar la grafica.</summary>
    public event Action? Cleared;

    public ObservableCollection<ProcessRow> Processes => _processes;

    public string DownText => Fmt.Rate(_displayRx);
    public string UpText => Fmt.Rate(_displayTx);
    public string DownSessionText => $"Sesión {Fmt.Size(_sessionDown)}";
    public string UpSessionText => $"Sesión {Fmt.Size(_sessionUp)}";
    public string LinkText => _linkText;
    public string UptimeText => $"Sesión {Fmt.Duration(DateTime.Now - _startedAt)}";
    public string PauseLabel => _paused ? "Reanudar" : "Pausar";
    public bool HasFault => _fault.Length > 0;
    public string FaultText => _fault;

    public string StatusText
    {
        get
        {
            string coverage = _sessionDown > 0
                ? $"{_sessionEtwDown * 100.0 / _sessionDown:F1}%"
                : "-";
            string rows = _storedRows > 0 ? $"{_storedRows:N0} filas" : "-";
            return $"{_linkText}   ·   ETW {coverage}   ·   Loopback {Fmt.Size(_sessionLoopback)}   ·   {_processes.Count} procesos   ·   Histórico {rows}";
        }
    }

    public void TogglePause()
    {
        if (!_engine.IsRunning)
            return;

        if (_paused)
        {
            _engine.Resume();
            _paused = false;
        }
        else
        {
            _engine.Pause();
            _paused = true;
        }

        Raise(nameof(PauseLabel));
    }

    public void Clear()
    {
        _byPid.Clear();
        _processes.Clear();

        _tickIndex = 0;
        _displayRx = 0;
        _displayTx = 0;
        _sessionDown = 0;
        _sessionUp = 0;
        _sessionEtwDown = 0;
        _sessionEtwUp = 0;
        _sessionLoopback = 0;
        _startedAt = DateTime.Now;

        RaiseTotals();
        Cleared?.Invoke();
    }

    private void OnTick(object? sender, MonitorTick tick)
    {
        Dispatcher? dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
            return;

        if (dispatcher.CheckAccess())
            Apply(tick);
        else
            dispatcher.BeginInvoke(new Action(() => Apply(tick)));
    }

    private void OnFaulted(object? sender, Exception exception)
    {
        Dispatcher? dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
            return;

        void Handle()
        {
            _fault = $"Aviso: {exception.Message}";
            Raise(nameof(FaultText));
            Raise(nameof(HasFault));
        }

        if (dispatcher.CheckAccess())
            Handle();
        else
            dispatcher.BeginInvoke(new Action(Handle));
    }

    private void Apply(MonitorTick tick)
    {
        _tickIndex++;

        foreach (ProcessRow row in _processes)
            row.MarkStale(_tickIndex);

        foreach (ProcessTraffic traffic in tick.Processes)
        {
            if (!_byPid.TryGetValue(traffic.Pid, out ProcessRow? row))
            {
                row = new ProcessRow(traffic);
                _byPid[traffic.Pid] = row;
                _processes.Add(row);
            }

            row.Apply(traffic, tick.IntervalSeconds, _tickIndex);
        }

        if (_tickIndex % 10 == 0)
        {
            foreach (ProcessRow stale in _processes.Where(r => _tickIndex - r.LastSeen > IdleRowRetentionTicks).ToList())
            {
                _byPid.Remove(stale.Pid);
                _processes.Remove(stale);
            }

            _storedRows = _engine.CountStoredRows();
        }

        SortRows();

        // Suavizado exponencial para los numeros grandes: menos parpadeo.
        _displayRx = _displayRx <= 0 ? tick.NicRx : _displayRx * 0.6 + tick.NicRx * 0.4;
        _displayTx = _displayTx <= 0 ? tick.NicTx : _displayTx * 0.6 + tick.NicTx * 0.4;

        _sessionDown += (long)(tick.NicRx * tick.IntervalSeconds);
        _sessionUp += (long)(tick.NicTx * tick.IntervalSeconds);
        _sessionEtwDown += (long)(tick.EtwRx * tick.IntervalSeconds);
        _sessionEtwUp += (long)(tick.EtwTx * tick.IntervalSeconds);
        _sessionLoopback += (long)((tick.LoopbackRx + tick.LoopbackTx) * tick.IntervalSeconds);

        RaiseTotals();
        SampleAdded?.Invoke(tick.NicRx, tick.NicTx);
    }

    /// <summary>Ordena por velocidad actual; usa Move para conservar seleccion y scroll.</summary>
    private void SortRows()
    {
        List<ProcessRow> ordered = _processes
            .OrderByDescending(r => r.SortKey)
            .ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        for (int i = 0; i < ordered.Count; i++)
        {
            int current = _processes.IndexOf(ordered[i]);
            if (current != i)
                _processes.Move(current, i);
        }
    }

    private void RaiseTotals()
    {
        Raise(nameof(DownText));
        Raise(nameof(UpText));
        Raise(nameof(DownSessionText));
        Raise(nameof(UpSessionText));
        Raise(nameof(UptimeText));
        Raise(nameof(StatusText));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise([CallerMemberName] string? property = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
