using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Caudalio.Core;

namespace Caudalio.App;

/// <summary>Fila del historial de tests de velocidad.</summary>
public sealed class SpeedRow
{
    public SpeedRow(SpeedTestResult result)
    {
        When = result.Timestamp.ToString("dd/MM/yy HH:mm");
        Latency = $"{result.LatencyMs:F0} ms";
        Jitter = $"{result.JitterMs:F0} ms";
        Down = result.DownBps > 0 ? $"{result.DownMbps:F2} Mbps" : "—";
        Up = result.UpBps > 0 ? $"{result.UpMbps:F2} Mbps" : "—";
        Server = result.Server;
    }

    public string When { get; }
    public string Latency { get; }
    public string Jitter { get; }
    public string Down { get; }
    public string Up { get; }
    public string Server { get; }
}

/// <summary>Vista "Velocidad": test de linea con progreso y resultados.</summary>
public sealed class SpeedViewModel : INotifyPropertyChanged
{
    private readonly DataStore _store;
    private readonly AppSettings _settings;

    private CancellationTokenSource? _cancellation;
    private int _runId;
    private bool _running;
    private double _progress;
    private string _phase = "Listo para medir la línea contra el servidor.";
    private string _liveSpeed = "";
    private string _latency = "—";
    private string _jitter = "—";
    private string _down = "—";
    private string _up = "—";

    public SpeedViewModel(DataStore store, AppSettings settings)
    {
        _store = store;
        _settings = settings;
    }

    public ObservableCollection<SpeedRow> History { get; } = new();

    public string StartLabel => _running ? "Cancelar" : "Iniciar test";

    public double Progress
    {
        get => _progress;
        private set { _progress = value; Raise(); }
    }

    public string Phase
    {
        get => _phase;
        private set { _phase = value; Raise(); }
    }

    public string LiveSpeed
    {
        get => _liveSpeed;
        private set { _liveSpeed = value; Raise(); }
    }

    public string Latency
    {
        get => _latency;
        private set { _latency = value; Raise(); }
    }

    public string Jitter
    {
        get => _jitter;
        private set { _jitter = value; Raise(); }
    }

    public string Down
    {
        get => _down;
        private set { _down = value; Raise(); }
    }

    public string Up
    {
        get => _up;
        private set { _up = value; Raise(); }
    }

    public void LoadHistory()
    {
        try
        {
            IReadOnlyList<SpeedTestResult> results = _store.GetSpeedTests(25);
            History.Clear();
            foreach (SpeedTestResult result in results)
                History.Add(new SpeedRow(result));
        }
        catch
        {
            // sin historial de tests
        }
    }

    public async Task RunOrCancelAsync()
    {
        if (_running)
        {
            _cancellation?.Cancel();
            return;
        }

        _running = true;
        Raise(nameof(StartLabel));

        int runId = ++_runId;
        _cancellation = new CancellationTokenSource();
        CancellationToken token = _cancellation.Token;
        Latency = "…";
        Jitter = "…";
        Down = "…";
        Up = "…";
        Progress = 0;
        LiveSpeed = "";
        Phase = "Midiendo latencia...";

        var progress = new Progress<SpeedProgress>(update =>
        {
            // Un informe rezagado del hilo de red no debe pisar el estado de
            // "Test cancelado" ni el de una ejecucion posterior.
            if (runId != _runId || token.IsCancellationRequested)
                return;

            double baseFraction;
            double span;

            switch (update.Phase)
            {
                case "Latencia":
                    baseFraction = 0;
                    span = 0.10;
                    Phase = "Midiendo latencia...";
                    LiveSpeed = "";
                    break;
                case "Descarga":
                    baseFraction = 0.10;
                    span = 0.55;
                    Phase = "Midiendo descarga...";
                    LiveSpeed = $"{update.BitsPerSecond / 1_000_000d:F2} Mbps";
                    break;
                default:
                    baseFraction = 0.65;
                    span = 0.35;
                    Phase = "Midiendo subida...";
                    LiveSpeed = $"{update.BitsPerSecond / 1_000_000d:F2} Mbps";
                    break;
            }

            Progress = Math.Clamp((baseFraction + span * Math.Clamp(update.Fraction, 0, 1)) * 100, 0, 100);
        });

        try
        {
            var tester = new SpeedTester();
            SpeedTestResult result = await tester.RunAsync(_settings, progress, token);

            _store.SaveSpeedTest(result);

            Latency = $"{result.LatencyMs:F0} ms";
            Jitter = $"{result.JitterMs:F0} ms";
            Down = $"{result.DownMbps:F2} Mbps";
            Up = $"{result.UpMbps:F2} Mbps";
            Phase = $"Completado · {result.Server} · {result.Timestamp:HH:mm}";
            LiveSpeed = "";
            Progress = 100;
            LoadHistory();
        }
        catch (OperationCanceledException)
        {
            Phase = "Test cancelado.";
            LiveSpeed = "";
        }
        catch (Exception ex)
        {
            Phase = "Error: " + ex.Message;
            LiveSpeed = "";
        }
        finally
        {
            _running = false;
            Raise(nameof(StartLabel));
            _cancellation.Dispose();
            _cancellation = null;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise([CallerMemberName] string? property = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
