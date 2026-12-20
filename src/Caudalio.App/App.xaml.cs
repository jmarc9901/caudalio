using System.IO;
using System.Security.Principal;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Caudalio.Core;

namespace Caudalio.App;

public partial class App : Application
{
    private Mutex? _instanceMutex;
    private AppServices? _services;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        AppLog.Start();
        AppLog.Info($"Inicio: {Environment.CommandLine}");

        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.Error("Excepción no controlada en la UI", args.Exception);
            MessageBox.Show(args.Exception.Message, "Caudalio", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AppLog.Error("Excepción no controlada", args.ExceptionObject as Exception);

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLog.Error("Excepción de tarea no observada", args.Exception);
            args.SetObserved();
        };

        _instanceMutex = new Mutex(true, @"Global\Caudalio.Instance", out bool isFirstInstance);
        if (!isFirstInstance)
        {
            MessageBox.Show("Ya hay una instancia de Caudalio abierta.", "Caudalio",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(0);
            return;
        }

        // Modos de diagnostico sin ventana interactiva.
        if (TryGetIntArg(e.Args, "--smoke", out int smokeSeconds))
        {
            RunEngineSmoke(smokeSeconds);
            return;
        }

        if (TryGetArg(e.Args, "--smoke-ui", out string? screenshotPath) && !string.IsNullOrWhiteSpace(screenshotPath))
        {
            RunUiSmoke(screenshotPath, 10);
            return;
        }

        if (TryGetArg(e.Args, "--smoke-lan", out _))
        {
            RunLanSmoke();
            return;
        }

        if (TryGetArg(e.Args, "--smoke-speed", out _))
        {
            RunSpeedSmoke();
            return;
        }

        if (TryGetArg(e.Args, "--smoke-qos", out string? qosTarget) && !string.IsNullOrWhiteSpace(qosTarget))
        {
            RunQosSmoke(qosTarget);
            return;
        }

        if (TryGetArg(e.Args, "--smoke-history", out _))
        {
            RunHistorySmoke();
            return;
        }

        if (TryGetArg(e.Args, "--smoke-startup", out _))
        {
            RunStartupSmoke();
            return;
        }

        if (TryGetArg(e.Args, "--smoke-update", out _))
        {
            RunUpdateSmoke();
            return;
        }

        if (!IsElevated())
        {
            MessageBox.Show(
                "Caudalio necesita permisos de administrador para leer el tráfico por proceso (ETW).",
                "Caudalio", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(2);
            return;
        }

        AppServices services = CreateServices();
        _services = services;

        var shell = new ShellViewModel(services);
        var window = new MainWindow(services, shell);
        MainWindow = window;

        // Cierre de sesion o apagado: cerrar de verdad aunque CloseToTray este activo.
        SessionEnding += (_, _) => window.AllowClose();

        window.Show();
        SetupTray(window, services);
        ReapplyLimits(services);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _services?.Tray?.Dispose(); } catch { }
        AppLog.Info($"Fin (código {e.ApplicationExitCode})");
        _instanceMutex?.Dispose();
        base.OnExit(e);
    }

    // ---------------------------------------------------------------- arranque

    private static AppServices CreateServices()
    {
        AppSettings settings = AppSettings.Load(DataPaths.SettingsFile);
        var store = new DataStore(DataPaths.DatabaseFile);

        try
        {
            store.Purge(TimeSpan.FromDays(settings.RetentionDays));
        }
        catch (Exception ex)
        {
            AppLog.Error("Purga inicial del histórico", ex);
        }

        return new AppServices
        {
            Settings = settings,
            Store = store,
            Oui = new OuiDatabase(DataPaths.OuiFile),
            Limiter = new QosLimiter(),
            Engine = new MonitorEngine(DataPaths.DatabaseFile, settings.RetentionDays),
            ExecutablePath = Environment.ProcessPath ?? ""
        };
    }

    /// <summary>Vuelve a aplicar las directivas QoS activas que falten tras reiniciar.</summary>
    private static async void ReapplyLimits(AppServices services)
    {
        try
        {
            foreach (LimitRule rule in services.Store.GetLimits())
            {
                if (!rule.Active)
                    continue;

                if (await services.Limiter.ExistsAsync(rule.Name, CancellationToken.None))
                    continue;

                string? error = await services.Limiter.ApplyAsync(rule.AppPath, rule.BitsPerSecond, CancellationToken.None);
                if (error is null)
                    AppLog.Info($"Límite reaplicado: {rule.AppName} ({rule.BitsPerSecond / 1_000_000d:F0} Mbps)");
                else
                    AppLog.Info($"No se pudo reaplicar el límite de {rule.AppName}: {error}");
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("No se pudieron reaplicar los límites", ex);
        }
    }

    private void SetupTray(MainWindow window, AppServices services)
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            System.Drawing.Icon icon = exePath is not null
                ? System.Drawing.Icon.ExtractAssociatedIcon(exePath) ?? System.Drawing.SystemIcons.Application
                : System.Drawing.SystemIcons.Application;

            var tray = new System.Windows.Forms.NotifyIcon
            {
                Icon = icon,
                Text = "Caudalio",
                Visible = true
            };

            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("Abrir Caudalio", null, (_, _) => Dispatcher.Invoke(() => window.RestoreFromTray()));
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add("Salir", null, (_, _) => Dispatcher.Invoke(() =>
            {
                window.AllowClose();
                window.Close();
                Shutdown(0);
            }));

            tray.ContextMenuStrip = menu;
            tray.DoubleClick += (_, _) => Dispatcher.Invoke(() => window.RestoreFromTray());

            services.Tray = tray;
        }
        catch (Exception ex)
        {
            AppLog.Error("No se pudo crear el icono de la bandeja del sistema", ex);
        }
    }

    // ---------------------------------------------------------------- diagnostico

    private void RunEngineSmoke(int seconds)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        AppLog.Info($"Modo smoke del motor: {seconds}s");

        MonitorEngine engine;
        try
        {
            engine = new MonitorEngine(DataPaths.DatabaseFile);
            engine.Start();
        }
        catch (Exception ex)
        {
            AppLog.Error("Smoke: no se pudo iniciar el motor", ex);
            Shutdown(3);
            return;
        }

        int ticks = 0;
        long rx = 0;
        long tx = 0;

        engine.Tick += (_, tick) =>
        {
            Interlocked.Increment(ref ticks);
            Interlocked.Add(ref rx, tick.NicRx);
            Interlocked.Add(ref tx, tick.NicTx);
        };
        engine.Faulted += (_, ex) => AppLog.Error("Smoke: fallo del motor", ex);

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();

            long rows = 0;
            try
            {
                engine.Stop();
                Thread.Sleep(200);
                rows = engine.CountStoredRows();
            }
            catch (Exception ex)
            {
                AppLog.Error("Smoke: no se pudo contar el histórico", ex);
            }

            engine.Dispose();
            AppLog.Info($"Smoke OK: ticks={ticks} nicRx={rx} nicTx={tx} usageRows={rows}");
            Shutdown(ticks > 0 ? 0 : 4);
        };
        timer.Start();
    }

    /// <summary>
    /// Renderiza la interfaz a PNG sin intervencion humana. Si el destino es una
    /// carpeta, captura todas las secciones; si termina en .png, solo la actual.
    /// </summary>
    private async void RunUiSmoke(string targetPath, int seconds)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        AppLog.Info($"Modo smoke de UI: {seconds}s -> {targetPath}");

        MonitorEngine? engine = null;
        DataStore? store = null;

        try
        {
            AppSettings settings = AppSettings.Load(DataPaths.SettingsFile);
            store = new DataStore(DataPaths.DatabaseFile);

            var services = new AppServices
            {
                Settings = settings,
                Store = store,
                Oui = new OuiDatabase(DataPaths.OuiFile),
                Limiter = new QosLimiter(),
                Engine = new MonitorEngine(DataPaths.DatabaseFile, settings.RetentionDays),
                ExecutablePath = Environment.ProcessPath ?? ""
            };
            engine = services.Engine;

            var shell = new ShellViewModel(services);
            var window = new MainWindow(services, shell);
            MainWindow = window;
            window.Show();

            if (!engine.IsRunning)
                engine.Start();

            await Task.Delay(seconds * 1000);

            bool allPages = !targetPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
            if (!allPages)
            {
                window.UpdateLayout();
                Capture(window, targetPath);
            }
            else
            {
                Directory.CreateDirectory(targetPath);
                string[] names = { "en-vivo", "historico", "red-local", "velocidad", "limites", "ajustes" };

                for (int i = 0; i < names.Length; i++)
                {
                    shell.SelectedIndex = i;
                    await Task.Delay(1100);
                    window.UpdateLayout();
                    Capture(window, Path.Combine(targetPath, $"ui-{i + 1:00}-{names[i]}.png"));
                }

                // Captura extra: Ajustes desplazado hasta la tarjeta «Acerca de».
                // Se espera (hasta 25 s) a que termine la comprobacion de actualizaciones
                // iniciada al abrir Ajustes, para no capturar el texto "Buscando...".
                shell.SelectedIndex = names.Length - 1;
                for (int wait = 0; wait < 100 && !shell.Settings.CanCheckUpdates; wait++)
                    await Task.Delay(250);
                await Task.Delay(300);
                window.PrepareAboutCapture();
                await Task.Delay(400);
                window.UpdateLayout();
                Capture(window, Path.Combine(targetPath, $"ui-{names.Length + 1:00}-acerca.png"));
            }

            AppLog.Info("UI smoke OK");
            engine.Stop();
            Shutdown(0);
        }
        catch (Exception ex)
        {
            AppLog.Error("UI smoke falló", ex);
            try { engine?.Stop(); } catch { }
            Shutdown(4);
        }
    }

    private static void Capture(Window window, string pngPath)
    {
        double width = window.ActualWidth;
        double height = window.ActualHeight;
        if (width < 100 || height < 100)
            throw new InvalidOperationException($"La ventana no tiene tamaño útil ({width}x{height}).");

        DpiScale dpi = VisualTreeHelper.GetDpi(window);
        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling(width * dpi.DpiScaleX),
            (int)Math.Ceiling(height * dpi.DpiScaleY),
            96 * dpi.DpiScaleX,
            96 * dpi.DpiScaleY,
            PixelFormats.Pbgra32);

        bitmap.Render(window);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        string? directory = Path.GetDirectoryName(pngPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        using FileStream stream = File.Create(pngPath);
        encoder.Save(stream);

        AppLog.Info($"UI captura: {pngPath} ({width:F0}x{height:F0})");
    }

    private async void RunLanSmoke()
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try
        {
            var oui = new OuiDatabase(DataPaths.OuiFile);
            var progress = new Progress<string>(message => AppLog.Info("LAN: " + message));

            bool loaded = await oui.EnsureLoadedAsync(progress, CancellationToken.None);
            AppLog.Info($"LAN: lista OUI cargada={loaded} prefijos={oui.Count}");

            var scanner = new LanScanner(oui);
            foreach (LanSubnet subnet in scanner.GetSubnets())
                AppLog.Info($"LAN: subred de {subnet.Local} con {subnet.Hosts} hosts");

            IReadOnlyList<LanDevice> devices = await scanner.ScanAsync(progress, CancellationToken.None);

            using var store = new DataStore(DataPaths.DatabaseFile);
            store.UpsertDevices(devices);

            foreach (LanDevice device in devices)
                AppLog.Info($"LAN: {device.Ip} {device.Mac} {device.Vendor ?? "-"} | {device.Hostname ?? "-"} [{device.Kind}]");

            AppLog.Info($"LAN OK: {devices.Count} dispositivos, guardados={store.GetDevices().Count}");
            Shutdown(0);
        }
        catch (Exception ex)
        {
            AppLog.Error("Smoke LAN fallo", ex);
            Shutdown(4);
        }
    }

    private async void RunSpeedSmoke()
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try
        {
            AppSettings settings = AppSettings.Load(DataPaths.SettingsFile);
            var tester = new SpeedTester();
            SpeedTestResult result = await tester.RunAsync(settings, null, CancellationToken.None);

            using var store = new DataStore(DataPaths.DatabaseFile);
            store.SaveSpeedTest(result);

            AppLog.Info(
                $"SPEED OK: latencia={result.LatencyMs:F0}ms jitter={result.JitterMs:F0}ms " +
                $"bajada={result.DownMbps:F2}Mbps subida={result.UpMbps:F2}Mbps servidor={result.Server}");
            Shutdown(0);
        }
        catch (Exception ex)
        {
            AppLog.Error("Smoke velocidad fallo", ex);
            Shutdown(4);
        }
    }

    private async void RunQosSmoke(string appPath)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try
        {
            var limiter = new QosLimiter();
            bool available = await limiter.IsAvailableAsync(CancellationToken.None);
            AppLog.Info($"QOS: cmdlets disponibles={available}");
            if (!available)
            {
                Shutdown(5);
                return;
            }

            string? applyError = await limiter.ApplyAsync(appPath, 2_000_000, CancellationToken.None);
            AppLog.Info($"QOS: aplicar 2 Mbps a {appPath} -> {(applyError ?? "OK")}");

            string name = QosLimiter.NameFor(appPath);
            bool exists = await limiter.ExistsAsync(name, CancellationToken.None);
            AppLog.Info($"QOS: directiva {name} existe={exists}");

            string? removeError = await limiter.RemoveAsync(name, CancellationToken.None);
            AppLog.Info($"QOS: quitar -> {(removeError ?? "OK")}");

            bool stillThere = await limiter.ExistsAsync(name, CancellationToken.None);
            AppLog.Info($"QOS: tras quitar existe={stillThere}");

            Shutdown(applyError is null && !stillThere ? 0 : 4);
        }
        catch (Exception ex)
        {
            AppLog.Error("Smoke QoS fallo", ex);
            Shutdown(4);
        }
    }

    /// <summary>Crea y elimina la tarea de arranque para comprobar que schtasks acepta la ruta.</summary>
    private async void RunStartupSmoke()
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try
        {
            string exePath = Environment.ProcessPath ?? "";

            bool before = await StartupRegistration.IsEnabledAsync();
            var (ok, error) = await StartupRegistration.EnableAsync(exePath);
            bool afterEnable = await StartupRegistration.IsEnabledAsync();

            await StartupRegistration.DisableAsync();
            bool afterDisable = await StartupRegistration.IsEnabledAsync();

            AppLog.Info(
                $"STARTUP: antes={before} crear={(ok ? "OK" : error)} activo={afterEnable} tras borrar={afterDisable}");

            Shutdown(ok && afterEnable && !afterDisable ? 0 : 4);
        }
        catch (Exception ex)
        {
            AppLog.Error("Smoke de arranque fallo", ex);
            Shutdown(4);
        }
    }

    /// <summary>Comprueba la consulta de actualizaciones contra GitHub Releases.</summary>
    private async void RunUpdateSmoke()
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try
        {
            Version current = Version.TryParse(SettingsViewModel.AppVersion, out Version? parsed)
                ? parsed
                : new Version(1, 0, 0);
            var checker = new UpdateChecker();
            UpdateInfo? info = await checker.CheckAsync(current);

            AppLog.Info(info is null
                ? $"UPDATE: actual={current} ultima={current} disponible=False"
                : $"UPDATE: actual={current} ultima={info.Version} disponible=True url={info.TargetUrl}");
            Shutdown(0);
        }
        catch (Exception ex)
        {
            AppLog.Error("Smoke de actualizaciones fallo", ex);
            Shutdown(4);
        }
    }

    private void RunHistorySmoke()
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try
        {
            using var store = new DataStore(DataPaths.DatabaseFile);
            DateTime to = DateTime.Now;
            DateTime from = to.AddDays(-7);

            var totals = store.GetTotals(from, to);
            AppLog.Info($"HIST: totales down={totals.Down} up={totals.Up} ticks={totals.Ticks}");

            foreach (ProcessAggregate process in store.GetTopProcesses(from, to, 10))
                AppLog.Info($"HIST: {process.Name} [{process.Editor ?? "-"}] down={process.DownBytes} up={process.UpBytes} muestras={process.Samples}");

            IReadOnlyList<TimelinePoint> timeline = store.GetTimeline(from, to, 24);
            AppLog.Info($"HIST: puntos serie={timeline.Count}");

            string csv = Path.Combine(Path.GetTempPath(), "caudalio-export.csv");
            int rows = store.ExportCsv(from, to, csv);
            AppLog.Info($"HIST: csv filas={rows} en {csv}");

            Shutdown(0);
        }
        catch (Exception ex)
        {
            AppLog.Error("Smoke historico fallo", ex);
            Shutdown(4);
        }
    }

    // -------------------------------------------------------------------- apoyo

    private static bool IsElevated()
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static bool TryGetArg(string[] args, string name, out string? value)
    {
        value = null;

        for (int i = 0; i < args.Length; i++)
        {
            if (!string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                continue;

            value = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal)
                ? args[i + 1]
                : "";

            return true;
        }

        return false;
    }

    private static bool TryGetIntArg(string[] args, string name, out int value)
    {
        value = 0;
        return TryGetArg(args, name, out string? raw) && int.TryParse(raw, out value);
    }
}
