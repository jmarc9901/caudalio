using System.Windows;
using System.Windows.Controls;

namespace Caudalio.App.Views;

public partial class LimitsView : UserControl
{
    private bool _loadedOnce;

    public LimitsView()
    {
        InitializeComponent();
        IsVisibleChanged += OnVisibleChanged;
    }

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible || DataContext is not LimitsViewModel vm)
            return;

        vm.LoadRules();
        vm.RefreshProcesses();

        if (!_loadedOnce)
        {
            _loadedOnce = true;
            if (vm.SelectedSpeed is null && vm.SpeedChoices.Length > 0)
                vm.SelectedSpeed = vm.SpeedChoices[2];
        }
    }

    private async void OnApplyClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is LimitsViewModel vm)
            await vm.ApplyAsync();
    }

    private async void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is LimitsViewModel vm && sender is FrameworkElement { DataContext: LimitRow row })
            await vm.RemoveAsync(row);
    }
}
