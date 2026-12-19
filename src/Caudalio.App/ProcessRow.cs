using System.ComponentModel;
using System.Runtime.CompilerServices;
using Caudalio.Core;

namespace Caudalio.App;

/// <summary>Fila de la tabla de procesos: identidad + velocidad actual + total de la sesion.</summary>
public sealed class ProcessRow : INotifyPropertyChanged
{
    public ProcessRow(ProcessTraffic traffic)
    {
        Pid = traffic.Pid;
        Name = traffic.Name;
        ImagePath = traffic.ImagePath ?? traffic.Name;
        Editor = traffic.Editor;
        Signature = traffic.Signature;
        LastSeen = 0;
    }

    public int Pid { get; }
    public string Name { get; private set; }
    public string ImagePath { get; private set; }
    public string Editor { get; private set; }
    public SignatureState Signature { get; private set; }

    public string SignatureText => Signature switch
    {
        SignatureState.Embedded => "Authenticode",
        SignatureState.Catalog => "Catálogo",
        SignatureState.Unsigned => "Sin firma",
        _ => "No válida"
    };

    public double RateDown { get; private set; }
    public double RateUp { get; private set; }
    public long SessionDown { get; private set; }
    public long SessionUp { get; private set; }
    public int LastSeen { get; private set; }

    public double SortKey => RateDown + RateUp;

    public string DownText => Fmt.Rate(RateDown);
    public string UpText => Fmt.Rate(RateUp);
    public string TotalText => Fmt.Size(SessionDown + SessionUp);

    /// <summary>Pone a cero la velocidad si el proceso no ha tenido actividad este tick.</summary>
    public void MarkStale(int tick)
    {
        if (LastSeen == tick) return;
        if (RateDown == 0 && RateUp == 0) return;

        RateDown = 0;
        RateUp = 0;
        Raise(nameof(DownText));
        Raise(nameof(UpText));
        Raise(nameof(SortKey));
    }

    public void Apply(ProcessTraffic traffic, double seconds, int tick)
    {
        if (Name != traffic.Name)
        {
            Name = traffic.Name;
            Raise(nameof(Name));
        }

        if (Editor != traffic.Editor)
        {
            Editor = traffic.Editor;
            Raise(nameof(Editor));
        }

        if (Signature != traffic.Signature)
        {
            Signature = traffic.Signature;
            Raise(nameof(Signature));
            Raise(nameof(SignatureText));
        }

        if (traffic.ImagePath is { Length: > 0 })
        {
            ImagePath = traffic.ImagePath;
            Raise(nameof(ImagePath));
        }

        RateDown = traffic.Down;
        RateUp = traffic.Up;
        SessionDown += (long)(traffic.Down * seconds);
        SessionUp += (long)(traffic.Up * seconds);
        LastSeen = tick;

        Raise(nameof(DownText));
        Raise(nameof(UpText));
        Raise(nameof(TotalText));
        Raise(nameof(SortKey));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise([CallerMemberName] string? property = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
