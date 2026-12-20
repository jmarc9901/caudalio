using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Caudalio.Core;

namespace Caudalio.App;

/// <summary>Fila del ranking historico de aplicaciones.</summary>
public sealed class ProcessAggregateRow
{
    public ProcessAggregateRow(ProcessAggregate aggregate)
    {
        Name = aggregate.Name;
        Editor = string.IsNullOrWhiteSpace(aggregate.Editor) ? "-" : aggregate.Editor!;
        Signature = aggregate.Signature;
        DownText = Fmt.Size(aggregate.DownBytes);
        UpText = Fmt.Size(aggregate.UpBytes);
        TotalText = Fmt.Size(aggregate.TotalBytes);
    }

    public string Name { get; }
    public string Editor { get; }
    public SignatureState Signature { get; }
    public string SignatureText => Fmt.SignatureText(Signature);
    public string DownText { get; }
    public string UpText { get; }
    public string TotalText { get; }
}

/// <summary>Vista "Historico": totales, serie temporal y ranking por aplicacion.</summary>
public sealed class HistoryViewModel : INotifyPropertyChanged
{
    private static readonly (string Label, TimeSpan Span, int Buckets)[] Options =
    {
        ("Últimas 6 horas", TimeSpan.FromHours(6), 24),
        ("Últimas 24 horas", TimeSpan.FromHours(24), 48),
        ("Últimos 7 días", TimeSpan.FromDays(7), 84),
        ("Últimos 30 días", TimeSpan.FromDays(30), 90)
    };

    private readonly DataStore _store;
    private int _selectedRangeIndex = 1;
    private bool _loading;
    private bool _refreshPending;

    private string _totalDownText = "—";
    private string _totalUpText = "—";
    private string _averageText = "—";
    private string _message = "";

    public HistoryViewModel(DataStore store) => _store = store;

    public event Action<IReadOnlyList<TimelinePoint>>? TimelineUpdated;

    public string[] Ranges { get; } = Options.Select(option => option.Label).ToArray();

    public ObservableCollection<ProcessAggregateRow> TopProcesses { get; } = new();

    public int SelectedRangeIndex
    {
        get => _selectedRangeIndex;
        set
        {
            if (_selectedRangeIndex == value)
                return;

            _selectedRangeIndex = value;
            Raise();
            _ = RefreshAsync();
        }
    }

    public string TotalDownText
    {
        get => _totalDownText;
        private set { _totalDownText = value; Raise(); }
    }

    public string TotalUpText
    {
        get => _totalUpText;
        private set { _totalUpText = value; Raise(); }
    }

    public string AverageText
    {
        get => _averageText;
        private set { _averageText = value; Raise(); }
    }

    public string Message
    {
        get => _message;
        private set { _message = value; Raise(); }
    }

    public async Task RefreshAsync()
    {
        if (_loading)
        {
            // Si el rango cambia mientras se lee, se repite al terminar para no
            // dejar en pantalla datos del rango anterior.
            _refreshPending = true;
            return;
        }

        _loading = true;

        try
        {
            do
            {
                _refreshPending = false;
                Message = "Leyendo histórico...";

                var option = Options[Math.Clamp(_selectedRangeIndex, 0, Options.Length - 1)];
                DateTime to = DateTime.Now;
                DateTime from = to - option.Span;

                var result = await Task.Run(() =>
                {
                    var totals = _store.GetTotals(from, to);
                    List<ProcessAggregate> top = _store.GetTopProcesses(from, to, 40).ToList();
                    List<TimelinePoint> timeline = _store.GetTimeline(from, to, option.Buckets).ToList();
                    double average = totals.Ticks > 0 ? (double)totals.Down / totals.Ticks : 0;
                    return (Totals: totals, Top: top, Timeline: timeline, Average: average);
                });

                if (_refreshPending)
                    continue;

                TotalDownText = Fmt.Size(result.Totals.Down);
                TotalUpText = Fmt.Size(result.Totals.Up);
                AverageText = Fmt.Rate(result.Average);

                TopProcesses.Clear();
                foreach (ProcessAggregate aggregate in result.Top)
                    TopProcesses.Add(new ProcessAggregateRow(aggregate));

                TimelineUpdated?.Invoke(result.Timeline);
                Message = result.Totals.Ticks == 0
                    ? "Todavía no hay datos en este rango."
                    : $"{result.Top.Count} aplicaciones · {result.Timeline.Count} {(result.Timeline.Count == 1 ? "intervalo" : "intervalos")}";
            }
            while (_refreshPending);
        }
        catch (Exception ex)
        {
            Message = "No se pudo leer el histórico: " + ex.Message;
        }
        finally
        {
            _loading = false;
        }
    }

    public async Task ExportAsync()
    {
        var option = Options[Math.Clamp(_selectedRangeIndex, 0, Options.Length - 1)];
        DateTime to = DateTime.Now;
        DateTime from = to - option.Span;

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Exportar histórico",
            Filter = "CSV (*.csv)|*.csv",
            FileName = $"bandwidth-{DateTime.Now:yyyyMMdd-HHmm}.csv"
        };

        if (dialog.ShowDialog() != true)
            return;

        try
        {
            int rows = await Task.Run(() => _store.ExportCsv(from, to, dialog.FileName));
            Message = $"Exportadas {rows:N0} filas a {System.IO.Path.GetFileName(dialog.FileName)}";
        }
        catch (Exception ex)
        {
            Message = "Error al exportar: " + ex.Message;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise([CallerMemberName] string? property = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
