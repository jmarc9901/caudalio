using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Caudalio.Core;

namespace Caudalio.App;

/// <summary>Fila de la tabla de dispositivos.</summary>
public sealed class LanDeviceRow
{
    public LanDeviceRow(LanDevice device)
    {
        Ip = device.Ip;
        Hostname = string.IsNullOrWhiteSpace(device.Hostname) ? "—" : device.Hostname!;
        Vendor = string.IsNullOrWhiteSpace(device.Vendor) ? "Desconocido" : device.Vendor!;
        Kind = device.Kind;
        Mac = device.Mac;
        Online = device.Online;
        StateText = device.Online ? "En línea" : "Ausente";
        LastSeenText = device.Online ? "ahora" : Fmt.When(device.LastSeen);
    }

    public string Ip { get; }
    public string Hostname { get; }
    public string Vendor { get; }
    public string Kind { get; }
    public string Mac { get; }
    public bool Online { get; }
    public string StateText { get; }
    public string LastSeenText { get; }
}

/// <summary>Vista "Red local": escaneo ARP/NDP con fabricante y nombre.</summary>
public sealed class LanViewModel : INotifyPropertyChanged
{
    private readonly DataStore _store;
    private readonly OuiDatabase _oui;
    private bool _scanning;
    private string _status = "";

    public LanViewModel(DataStore store, OuiDatabase oui)
    {
        _store = store;
        _oui = oui;
    }

    public ObservableCollection<LanDeviceRow> Devices { get; } = new();

    public bool IsScanning
    {
        get => _scanning;
        private set
        {
            _scanning = value;
            Raise();
            Raise(nameof(ScanLabel));
        }
    }

    public string ScanLabel => _scanning ? "Escaneando..." : "Escanear red";

    public string Status
    {
        get => _status;
        private set { _status = value; Raise(); }
    }

    public void LoadCached()
    {
        try
        {
            IReadOnlyList<LanDevice> devices = _store.GetDevices();
            Devices.Clear();
            foreach (LanDevice device in devices)
                Devices.Add(new LanDeviceRow(device));

            if (Status.Length == 0)
            {
                Status = devices.Count == 0
                    ? "Pulsa «Escanear red» para descubrir los equipos conectados."
                    : $"{devices.Count} dispositivos guardados de escaneos anteriores.";
            }
        }
        catch (Exception ex)
        {
            Status = "No se pudieron leer los dispositivos: " + ex.Message;
        }
    }

    public async Task ScanAsync()
    {
        if (_scanning)
            return;

        IsScanning = true;
        Status = "Preparando escaneo...";

        try
        {
            var progress = new Progress<string>(message => Status = message);
            await _oui.EnsureLoadedAsync(progress, CancellationToken.None);

            var scanner = new LanScanner(_oui);
            IReadOnlyList<LanDevice> devices = await scanner.ScanAsync(progress, CancellationToken.None);

            _store.UpsertDevices(devices);
            LoadCached();

            if (devices.Count == 0)
                Status = "No se encontraron dispositivos. Comprueba que estás conectado a la red local.";
            else if (!_oui.IsLoaded)
                Status = $"{devices.Count} dispositivos en línea (sin lista de fabricantes: revisa la conexión).";
            else
                Status = $"{devices.Count} dispositivos en línea · fabricantes identificados con {_oui.Count:N0} prefijos.";
        }
        catch (Exception ex)
        {
            Status = "Error durante el escaneo: " + ex.Message;
        }
        finally
        {
            IsScanning = false;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise([CallerMemberName] string? property = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
