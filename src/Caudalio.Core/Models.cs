namespace Caudalio.Core;

/// <summary>Como esta firmado un ejecutable.</summary>
public enum SignatureState
{
    /// <summary>Firma Authenticode incrustada y valida.</summary>
    Embedded,

    /// <summary>Valido a traves del catalogo de Windows (habitual en binarios del sistema).</summary>
    Catalog,

    /// <summary>Sin firma incrustada ni entrada en catalogo.</summary>
    Unsigned,

    /// <summary>Firma presente pero la cadena de confianza no valida.</summary>
    Invalid
}

public readonly record struct SignatureInfo(SignatureState State, string? Signer)
{
    public static readonly SignatureInfo None = new(SignatureState.Unsigned, null);

    public string Label => State switch
    {
        SignatureState.Embedded => "Authenticode",
        SignatureState.Catalog => "Catalogo",
        SignatureState.Unsigned => "Sin firma",
        _ => "No valida"
    };

    public bool IsVerified => State is SignatureState.Embedded or SignatureState.Catalog;
}

/// <summary>Identidad completa de un proceso.</summary>
public sealed record ProcessInfo(
    int Pid,
    string Name,
    string? ImagePath,
    string? Company,
    string? Product,
    string? FileVersion,
    SignatureInfo Signature)
{
    /// <summary>Editor: se prefiere el firmante real sobre la cadena CompanyName del EXE.</summary>
    public string Editor => Signature.Signer ?? Company ?? "-";
}

/// <summary>Trafico de un proceso durante un intervalo, en bytes por segundo.</summary>
public readonly record struct ProcessTraffic(
    int Pid,
    string Name,
    string? ImagePath,
    string Editor,
    SignatureState Signature,
    long Down,
    long Up);

/// <summary>Una muestra del motor: un segundo de actividad de toda la maquina.</summary>
public sealed class MonitorTick
{
    public DateTime Timestamp { get; init; }
    public double IntervalSeconds { get; init; }

    /// <summary>Procesos con actividad en este intervalo, ordenados de mayor a menor.</summary>
    public IReadOnlyList<ProcessTraffic> Processes { get; init; } = Array.Empty<ProcessTraffic>();

    /// <summary>Velocidad de la tarjeta fisica (bytes por segundo).</summary>
    public long NicRx { get; init; }
    public long NicTx { get; init; }

    /// <summary>Suma atribuida a procesos por ETW (bytes por segundo).</summary>
    public long EtwRx { get; init; }
    public long EtwTx { get; init; }

    /// <summary>Trafico de loopback, que no pasa por la tarjeta.</summary>
    public long LoopbackRx { get; init; }
    public long LoopbackTx { get; init; }
}

/// <summary>Dispositivo detectado en la red local.</summary>
public sealed record LanDevice(
    string Mac,
    string Ip,
    string? Vendor,
    string? Hostname,
    string Kind,
    bool Online,
    DateTime FirstSeen,
    DateTime LastSeen);

/// <summary>Consumo agregado de una aplicacion en un rango de tiempo.</summary>
public sealed record ProcessAggregate(
    string Name,
    string? Editor,
    SignatureState Signature,
    long DownBytes,
    long UpBytes,
    long Samples)
{
    public long TotalBytes => DownBytes + UpBytes;
}

/// <summary>Punto de la grafica historica: velocidad media del intervalo.</summary>
public readonly record struct TimelinePoint(DateTime Bucket, double DownBps, double UpBps);

/// <summary>Resultado de un test de velocidad de la linea.</summary>
public sealed record SpeedTestResult(
    DateTime Timestamp,
    double LatencyMs,
    double JitterMs,
    double DownBps,
    double UpBps,
    string Server)
{
    public double DownMbps => DownBps / 1_000_000d;
    public double UpMbps => UpBps / 1_000_000d;
}

/// <summary>Progreso de un test de velocidad en curso.</summary>
public readonly record struct SpeedProgress(string Phase, double Fraction, double BitsPerSecond);

/// <summary>Regla de limite de subida por aplicacion (QoS de Windows).</summary>
public sealed record LimitRule(
    string Name,
    string AppPath,
    string AppName,
    long BitsPerSecond,
    DateTime Created,
    bool Active);
