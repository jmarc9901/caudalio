using System.ComponentModel;

namespace Caudalio.App;

/// <summary>Raiz de la ventana: una vista por seccion y la seccion seleccionada.</summary>
public sealed class ShellViewModel : INotifyPropertyChanged
{
    private int _selectedIndex;

    public ShellViewModel(AppServices services)
    {
        Live = new LiveViewModel(services.Engine);
        History = new HistoryViewModel(services.Store);
        Lan = new LanViewModel(services.Store, services.Oui);
        Speed = new SpeedViewModel(services.Store, services.Settings);
        Limits = new LimitsViewModel(services.Store, services.Limiter, Live);
        Settings = new SettingsViewModel(services);
    }

    public string VersionFooter => $"v{SettingsViewModel.AppVersion} · Administrador";

    public LiveViewModel Live { get; }
    public HistoryViewModel History { get; }
    public LanViewModel Lan { get; }
    public SpeedViewModel Speed { get; }
    public LimitsViewModel Limits { get; }
    public SettingsViewModel Settings { get; }

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (_selectedIndex == value)
                return;

            _selectedIndex = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedIndex)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
