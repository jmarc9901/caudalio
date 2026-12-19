using System.Windows;
using System.Windows.Controls;

namespace Caudalio.App.Views;

public partial class LanView : UserControl
{
    private bool _loadedOnce;

    public LanView()
    {
        InitializeComponent();
        IsVisibleChanged += OnVisibleChanged;
    }

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible || _loadedOnce || DataContext is not LanViewModel vm)
            return;

        _loadedOnce = true;
        vm.LoadCached();
    }

    private async void OnScanClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is LanViewModel vm)
            await vm.ScanAsync();
    }
}
