using System.Windows;
using System.Windows.Controls;

namespace Caudalio.App.Views;

public partial class SpeedView : UserControl
{
    private bool _loadedOnce;

    public SpeedView()
    {
        InitializeComponent();
        IsVisibleChanged += OnVisibleChanged;
    }

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible || _loadedOnce || DataContext is not SpeedViewModel vm)
            return;

        _loadedOnce = true;
        vm.LoadHistory();
    }

    private async void OnStartClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is SpeedViewModel vm)
            await vm.RunOrCancelAsync();
    }
}
