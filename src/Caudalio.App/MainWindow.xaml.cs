using System.ComponentModel;
using System.Windows;
using Caudalio.Core;

namespace Caudalio.App;

public partial class MainWindow : Window
{
    private readonly AppServices _services;
    private readonly ShellViewModel _shell;
    private bool _exiting;

    public MainWindow(AppServices services, ShellViewModel shell)
    {
        _services = services;
        _shell = shell;

        InitializeComponent();
        DataContext = shell;

        Loaded += OnLoaded;
        Closing += OnClosing;
        StateChanged += OnStateChanged;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_services.Engine.IsRunning)
            return;

        try
        {
            _services.Engine.Start();
        }
        catch (Exception ex)
        {
            AppLog.Error("No se pudo iniciar la captura", ex);
            MessageBox.Show(
                $"No se pudo abrir la sesión de captura ETW.\n\n{ex.Message}\n\n" +
                "Comprueba que la aplicación se está ejecutando como administrador.",
                "Caudalio", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnPauseClick(object sender, RoutedEventArgs e) => _shell.Live.TogglePause();

    private void OnClearClick(object sender, RoutedEventArgs e) => _shell.Live.Clear();

    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized && _services.Settings.MinimizeToTray)
        {
            Hide();
            AppLog.Info("Ventana minimizada a la bandeja del sistema.");
        }
    }

    public void RestoreFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>Permite cerrar de verdad la ventana (menú Salir, cierre de sesión o apagado).</summary>
    public void AllowClose() => _exiting = true;

    /// <summary>Desplaza Ajustes al final para capturar la tarjeta «Acerca de» en modo smoke.</summary>
    public void PrepareAboutCapture()
    {
        SettingsPage.ScrollToEnd();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        // Cerrar con la X no detiene la captura: la app sigue en la bandeja.
        if (!_exiting && _services.Settings.CloseToTray && _services.Tray is not null)
        {
            e.Cancel = true;
            Hide();
            AppLog.Info("Ventana cerrada a la bandeja; la captura continúa.");
            return;
        }

        try { _services.Engine.Dispose(); } catch (Exception ex) { AppLog.Error("Error al detener el motor", ex); }
    }
}
