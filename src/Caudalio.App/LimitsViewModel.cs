using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Caudalio.Core;

namespace Caudalio.App;

/// <summary>Opcion del desplegable de aplicaciones.</summary>
public sealed class ProcessChoice
{
    public ProcessChoice(string name, string path, string editor)
    {
        Name = name;
        Path = path;
        Editor = string.IsNullOrWhiteSpace(editor) ? "-" : editor;
    }

    public string Name { get; }
    public string Path { get; }
    public string Editor { get; }
    public string Display => $"{Name}  ·  {Editor}";

    public override string ToString() => Display;
}

/// <summary>Fila de la tabla de limites activos.</summary>
public sealed class LimitRow
{
    public LimitRow(LimitRule rule)
    {
        Rule = rule;
        App = rule.AppName;
        Path = rule.AppPath;
        Limit = Fmt.RateBits(rule.BitsPerSecond);
        StateText = rule.Active ? "Activo" : "Inactivo";
    }

    public LimitRule Rule { get; }
    public string App { get; }
    public string Path { get; }
    public string Limit { get; }
    public string StateText { get; }
}

/// <summary>
/// Vista "Limites": aplica y quita topes de subida por aplicacion mediante las
/// directivas QoS de Windows.
/// </summary>
public sealed class LimitsViewModel : INotifyPropertyChanged
{
    private static readonly int[] SpeedValues = { 1, 2, 5, 10, 25, 50, 100 };

    private readonly DataStore _store;
    private readonly QosLimiter _limiter;
    private readonly LiveViewModel _live;

    private ProcessChoice? _selectedProcess;
    private string _selectedSpeed = "5 Mbps";
    private string _message = "";
    private bool _busy;

    public LimitsViewModel(DataStore store, QosLimiter limiter, LiveViewModel live)
    {
        _store = store;
        _limiter = limiter;
        _live = live;
        LoadRules();
    }

    public ObservableCollection<ProcessChoice> Processes { get; } = new();
    public ObservableCollection<LimitRow> Rules { get; } = new();
    public string[] SpeedChoices { get; } = SpeedValues.Select(value => $"{value} Mbps").ToArray();

    public ProcessChoice? SelectedProcess
    {
        get => _selectedProcess;
        set { _selectedProcess = value; Raise(); }
    }

    public string SelectedSpeed
    {
        get => _selectedSpeed;
        set { if (value is not null) { _selectedSpeed = value; Raise(); } }
    }

    public string Message
    {
        get => _message;
        private set { _message = value; Raise(); }
    }

    public bool IsBusy => _busy;

    public void LoadRules()
    {
        try
        {
            IReadOnlyList<LimitRule> rules = _store.GetLimits();
            Rules.Clear();
            foreach (LimitRule rule in rules)
                Rules.Add(new LimitRow(rule));
        }
        catch
        {
            // sin reglas guardadas
        }
    }

    /// <summary>Rellena el desplegable con los procesos vivos y los vistos esta semana.</summary>
    public void RefreshProcesses()
    {
        string? keep = SelectedProcess?.Path;
        var map = new Dictionary<string, ProcessChoice>(StringComparer.OrdinalIgnoreCase);

        foreach (ProcessRow row in _live.Processes)
        {
            if (row.Pid <= 4 || string.IsNullOrWhiteSpace(row.ImagePath))
                continue;

            if (!map.ContainsKey(row.ImagePath))
                map[row.ImagePath] = new ProcessChoice(row.Name, row.ImagePath, row.Editor);
        }

        try
        {
            IReadOnlyList<ProcessAggregate> recent = _store.GetTopProcesses(DateTime.Now.AddDays(-7), DateTime.Now, 30);
            foreach (ProcessAggregate item in recent)
            {
                if (string.IsNullOrWhiteSpace(item.Name))
                    continue;

                bool known = map.Values.Any(choice =>
                    string.Equals(choice.Name, item.Name, StringComparison.OrdinalIgnoreCase));
                if (!known)
                    map[item.Name] = new ProcessChoice(item.Name, item.Name, item.Editor ?? "-");
            }
        }
        catch
        {
            // solo se ofreceran los procesos vivos
        }

        Processes.Clear();
        foreach (ProcessChoice choice in map.Values.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
            Processes.Add(choice);

        if (keep is not null)
        {
            SelectedProcess = Processes.FirstOrDefault(choice =>
                string.Equals(choice.Path, keep, StringComparison.OrdinalIgnoreCase));
        }

        if (SelectedProcess is null && Processes.Count > 0)
            SelectedProcess = Processes[0];
    }

    public async Task ApplyAsync()
    {
        if (_busy)
            return;

        ProcessChoice? process = SelectedProcess;
        if (process is null)
        {
            Message = "Elige una aplicación de la lista.";
            return;
        }

        long bits = ParseSpeed(SelectedSpeed);
        _busy = true;
        Raise(nameof(IsBusy));
        Message = $"Aplicando límite de {SelectedSpeed} a {process.Name}...";

        try
        {
            string? error = await _limiter.ApplyAsync(process.Path, bits, CancellationToken.None);
            if (error is not null)
            {
                Message = "Windows rechazó la regla: " + error;
                return;
            }

            string name = QosLimiter.NameFor(process.Path);
            _store.SaveLimit(new LimitRule(name, process.Path, process.Name, bits, DateTime.Now, true));
            LoadRules();
            Message = $"Límite de subida de {SelectedSpeed} aplicado a {process.Name}.";
        }
        catch (Exception ex)
        {
            Message = "Error al aplicar el límite: " + ex.Message;
        }
        finally
        {
            _busy = false;
            Raise(nameof(IsBusy));
        }
    }

    public async Task RemoveAsync(LimitRow row)
    {
        if (_busy)
            return;

        _busy = true;
        Raise(nameof(IsBusy));
        Message = $"Quitando límite de {row.App}...";

        try
        {
            if (await _limiter.ExistsAsync(row.Rule.Name, CancellationToken.None))
            {
                string? error = await _limiter.RemoveAsync(row.Rule.Name, CancellationToken.None);
                if (error is not null)
                {
                    Message = "No se pudo quitar: " + error;
                    return;
                }
            }

            _store.DeleteLimit(row.Rule.Name);
            LoadRules();
            Message = $"Límite quitado de {row.App}.";
        }
        catch (Exception ex)
        {
            Message = "Error al quitar el límite: " + ex.Message;
        }
        finally
        {
            _busy = false;
            Raise(nameof(IsBusy));
        }
    }

    private static long ParseSpeed(string label)
    {
        string digits = new(label.Where(char.IsDigit).ToArray());
        return long.TryParse(digits, out long mbps) ? mbps * 1_000_000 : 5_000_000;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise([CallerMemberName] string? property = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
