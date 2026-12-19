using System.Windows;
using System.Windows.Controls;

namespace Caudalio.App.Views;

public partial class SettingsView : UserControl
{
    private bool _loadedOnce;

    public SettingsView()
    {
        InitializeComponent();
        IsVisibleChanged += OnVisibleChanged;
    }

    private async void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible || _loadedOnce || DataContext is not SettingsViewModel vm)
            return;

        _loadedOnce = true;
        _ = vm.CheckUpdatesAsync(silent: true);
        await vm.RefreshAutostartAsync();
    }

    public void ScrollToEnd() => RootScroll.ScrollToEnd();

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsViewModel vm)
            await vm.SaveAsync();
    }

    private async void OnCheckUpdatesClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsViewModel vm)
            await vm.CheckUpdatesAsync(silent: false);
    }

    private void OnDownloadUpdateClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsViewModel vm)
            vm.OpenUpdateDownload();
    }

    private void OnOpenRepositoryClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsViewModel vm)
            vm.OpenRepository();
    }

    private void OnOpenFolderClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsViewModel vm)
            vm.OpenDataFolder();
    }

    private async void OnEraseClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SettingsViewModel vm)
            return;

        MessageBoxResult confirm = MessageBox.Show(
            "Se borrarán el histórico de tráfico, los tests de velocidad y los dispositivos guardados.\n\n¿Continuar?",
            "Caudalio", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);

        if (confirm == MessageBoxResult.Yes)
            await vm.EraseHistoryAsync();
    }
}
