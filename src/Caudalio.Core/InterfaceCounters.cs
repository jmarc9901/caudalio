using System.Net.NetworkInformation;

namespace Caudalio.Core;

/// <summary>Contadores acumulados de las tarjetas fisicas activas.</summary>
public sealed record NicSnapshot(long Rx, long Tx, IReadOnlyList<string> Adapters)
{
    public (long Rx, long Tx) Totals => (Rx, Tx);

    public string Description => Adapters.Count == 0
        ? "Sin tarjeta activa"
        : string.Join(" + ", Adapters);
}

public static class InterfaceCounters
{
    /// <summary>
    /// Suma los contadores de las tarjetas fisicas activas. Se excluyen loopback,
    /// tuneles y adaptadores virtuales para no inflar el total.
    /// </summary>
    public static NicSnapshot Capture()
    {
        var counted = new List<string>();
        long rx = 0;
        long tx = 0;

        foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up)
                continue;
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                continue;
            if (nic.Speed <= 0)
                continue;

            string description = nic.Description ?? "";
            if (description.Contains("virtual", StringComparison.OrdinalIgnoreCase) ||
                description.Contains("pseudo", StringComparison.OrdinalIgnoreCase) ||
                description.Contains("loopback", StringComparison.OrdinalIgnoreCase) ||
                description.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase) ||
                description.Contains("TAP-", StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                IPInterfaceStatistics statistics = nic.GetIPStatistics();
                rx += statistics.BytesReceived;
                tx += statistics.BytesSent;
                counted.Add($"{nic.Name} ({nic.Speed / 1_000_000} Mbps)");
            }
            catch { /* adaptador sin estadisticas */ }
        }

        return new NicSnapshot(rx, tx, counted);
    }
}
