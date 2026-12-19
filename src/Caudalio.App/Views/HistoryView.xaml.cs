using System.Windows;
using System.Windows.Controls;

namespace Caudalio.App.Views;

public partial class HistoryView : UserControl
{
    private bool _loadedOnce;

    public HistoryView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        IsVisibleChanged += OnVisibleChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is HistoryViewModel old)
            old.TimelineUpdated -= OnTimelineUpdated;

        if (e.NewValue is HistoryViewModel current)
            current.TimelineUpdated += OnTimelineUpdated;
    }

    private void OnTimelineUpdated(IReadOnlyList<Caudalio.Core.TimelinePoint> points) =>
        Chart.SetData(points);

    private async void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible || DataContext is not HistoryViewModel vm)
            return;

        if (!_loadedOnce)
        {
            _loadedOnce = true;
            Chart.SetData(Array.Empty<Caudalio.Core.TimelinePoint>());
        }

        await vm.RefreshAsync();
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is HistoryViewModel vm)
            await vm.RefreshAsync();
    }

    private async void OnExportClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is HistoryViewModel vm)
            await vm.ExportAsync();
    }
}
