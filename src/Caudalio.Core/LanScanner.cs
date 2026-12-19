using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace Caudalio.Core;

/// <summary>Subred IPv4 local lista para sondear.</summary>
public sealed record LanSubnet(IPAddress Local, uint Network, uint Mask, uint Broadcast, int Hosts);

/// <summary>
/// Descubre los equipos de la red local: barrido de ping para poblar la tabla ARP,
/// lectura de ARP, fabricante por OUI y nombre por DNS inverso / NetBIOS.
/// </summary>
public sealed class LanScanner
{
    private const int MaxHosts = 512;

    private static readonly Regex ArpLine = new(
        @"(\d{1,3}(?:\.\d{1,3}){3})\s+([0-9a-fA-F]{2}(?:[-:][0-9a-fA-F]{2}){5})",
        RegexOptions.Compiled);

    private readonly OuiDatabase _oui;

    public LanScanner(OuiDatabase oui) => _oui = oui;

    public IReadOnlyList<LanSubnet> GetSubnets()
    {
        var subnets = new List<LanSubnet>();

        foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up)
                continue;
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                continue;

            foreach (UnicastIPAddressInformation info in nic.GetIPProperties().UnicastAddresses)
            {
                if (info.Address.AddressFamily != AddressFamily.InterNetwork)
                    continue;
                if (info.IPv4Mask is null)
                    continue;

                uint ip = ToUInt(info.Address);
                uint mask = ToUInt(info.IPv4Mask);
                if (mask == 0)
                    continue;

                if ((ip >> 24) == 169 && ((ip >> 16) & 0xFF) == 254)
                    continue; // APIPA

                uint network = ip & mask;
                uint broadcast = network | ~mask;
                long hosts = (long)broadcast - network - 1;
                if (hosts <= 0)
                    continue;

                // Redes grandes: se limita al /24 del propio equipo.
                if (hosts > MaxHosts)
                {
                    mask = 0xFFFFFF00;
                    network = ip & mask;
                    broadcast = network | ~mask;
                    hosts = 254;
                }

                if (subnets.Any(s => s.Network == network && s.Mask == mask))
                    continue;

                subnets.Add(new LanSubnet(
                    info.Address, network, mask, broadcast, (int)hosts));
            }
        }

        return subnets;
    }

    public async Task<IReadOnlyList<LanDevice>> ScanAsync(
        IProgress<string>? progress, CancellationToken ct)
    {
        IReadOnlyList<LanSubnet> subnets = GetSubnets();
        if (subnets.Count == 0)
            return Array.Empty<LanDevice>();

        var targets = new List<IPAddress>();
        foreach (LanSubnet subnet in subnets)
            targets.AddRange(EnumerateHosts(subnet));

        progress?.Report($"Sondeando {targets.Count} direcciones...");
        await PingSweepAsync(targets, progress, ct);

        ct.ThrowIfCancellationRequested();
        progress?.Report("Leyendo tabla ARP...");
        Dictionary<string, string> arp = ReadArpTable(subnets);
        if (arp.Count == 0)
            return Array.Empty<LanDevice>();

        var names = new ConcurrentDictionary<string, string?>();
        using var throttle = new SemaphoreSlim(8);

        await Task.WhenAll(arp.Keys.Select(async ip =>
        {
            await throttle.WaitAsync(ct);
            try
            {
                names[ip] = await ResolveNameAsync(IPAddress.Parse(ip), ct);
            }
            finally
            {
                throttle.Release();
            }
        }));

        var devices = new List<LanDevice>(arp.Count);
        foreach ((string ip, string mac) in arp)
        {
            string? hostname = names.TryGetValue(ip, out string? resolved) ? resolved : null;
            string? vendor = _oui.Lookup(mac);

            devices.Add(new LanDevice(
                mac, ip, vendor, hostname, GuessKind(vendor, hostname, ip),
                true, DateTime.Now, DateTime.Now));
        }

        progress?.Report($"{devices.Count} dispositivos encontrados.");
        return devices;
    }

    private static IEnumerable<IPAddress> EnumerateHosts(LanSubnet subnet)
    {
        for (uint value = subnet.Network + 1; value < subnet.Broadcast; value++)
            yield return FromUInt(value);
    }

    private static async Task PingSweepAsync(
        IReadOnlyList<IPAddress> targets, IProgress<string>? progress, CancellationToken ct)
    {
        using var throttle = new SemaphoreSlim(64);
        int done = 0;

        await Task.WhenAll(targets.Select(async ip =>
        {
            await throttle.WaitAsync(ct);
            try
            {
                using var ping = new Ping();
                await ping.SendPingAsync(ip, 700);
            }
            catch
            {
                // equipo apagado o sin respuesta
            }
            finally
            {
                throttle.Release();
            }

            int current = Interlocked.Increment(ref done);
            if (current % 48 == 0)
                progress?.Report($"Sondeando red... {current}/{targets.Count}");
        }));
    }

    private static Dictionary<string, string> ReadArpTable(IReadOnlyList<LanSubnet> subnets)
    {
        var result = new Dictionary<string, string>();

        try
        {
            string arpPath = Path.Combine(Environment.SystemDirectory, "arp.exe");
            var info = new ProcessStartInfo(arpPath, "-a")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8
            };

            using Process? process = Process.Start(info);
            if (process is null)
                return result;

            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(4000);

            return ParseArpText(output, subnets);
        }
        catch
        {
            // sin tabla ARP no hay dispositivos que listar
            return result;
        }
    }

    /// <summary>Extrae IP y MAC utiles de la salida de <c>arp -a</c>, limitandose a las subredes locales.</summary>
    internal static Dictionary<string, string> ParseArpText(string output, IReadOnlyList<LanSubnet> subnets)
    {
        var result = new Dictionary<string, string>();

        foreach (Match match in ArpLine.Matches(output))
        {
            string ip = match.Groups[1].Value;
            string mac = NormalizeMac(match.Groups[2].Value);

            if (!IsUsableMac(mac))
                continue;

            if (!IPAddress.TryParse(ip, out IPAddress? address))
                continue;

            if (!InSubnets(address, subnets))
                continue;

            result[ip] = mac;
        }

        return result;
    }

    private static bool InSubnets(IPAddress address, IReadOnlyList<LanSubnet> subnets)
    {
        uint value = ToUInt(address);
        foreach (LanSubnet subnet in subnets)
        {
            if ((value & subnet.Mask) == subnet.Network)
                return true;
        }
        return false;
    }

    internal static bool IsUsableMac(string mac)
    {
        string compact = mac.Replace(":", "");
        if (compact.Length != 12)
            return false;
        if (compact.All(c => c == '0'))
            return false;
        if (compact.Equals("FFFFFFFFFFFF", StringComparison.OrdinalIgnoreCase))
            return false;

        if (!compact.All(Uri.IsHexDigit))
            return false;

        // Bit de multicast (primer octeto impar).
        if ((byte.Parse(compact[..2], System.Globalization.NumberStyles.HexNumber) & 0x01) != 0)
            return false;

        return true;
    }

    internal static string NormalizeMac(string mac) =>
        mac.Replace('-', ':').ToUpperInvariant();

    private static async Task<string?> ResolveNameAsync(IPAddress address, CancellationToken ct)
    {
        Task<string?> dns = Task.Run(() =>
        {
            try
            {
                IPHostEntry entry = Dns.GetHostEntry(address);
                string name = entry.HostName;
                if (string.IsNullOrWhiteSpace(name))
                    return null;
                int dot = name.IndexOf('.');
                return dot > 0 ? name[..dot] : name;
            }
            catch
            {
                return null;
            }
        }, ct);

        if (await Task.WhenAny(dns, Task.Delay(1200, ct)) == dns)
        {
            string? name = await dns;
            if (!string.IsNullOrWhiteSpace(name))
                return name;
        }

        return await NetBios.QueryAsync(address, ct);
    }

    internal static string GuessKind(string? vendor, string? hostname, string ip)
    {
        string v = vendor ?? "";
        string h = hostname ?? "";

        if (ip.EndsWith(".1", StringComparison.Ordinal))
            return "Router";

        if (Contains(v, "Apple"))
            return "Apple";

        if (Contains(v, "Samsung") || Contains(v, "Xiaomi") || Contains(v, "Motorola") ||
            Contains(v, "OnePlus") || Contains(v, "Oppo") || Contains(v, "Vivo") ||
            Contains(v, "Huawei Device") || Contains(v, "Honor"))
            return "Móvil";

        if (Contains(v, "Espressif") || Contains(v, "Tuya") || Contains(v, "Sonoff") ||
            Contains(v, "Shelly") || Contains(v, "LIFX"))
            return "IoT";

        if (Contains(v, "Brother") || Contains(v, "Canon") || Contains(v, "Epson") ||
            Contains(v, "Kyocera") || Contains(v, "Xerox") || Contains(v, "Lexmark"))
            return "Impresora";

        if (Contains(v, "Raspberry"))
            return "Raspberry Pi";

        if (Contains(v, "Roku") || Contains(v, "Vizio") || Contains(v, "Sony") ||
            Contains(v, "LG Electronics") || Contains(v, "TCL") ||
            h.Contains("tv", StringComparison.OrdinalIgnoreCase))
            return "TV";

        if (Contains(v, "Routerboard") || Contains(v, "MikroTik") || Contains(v, "TP-Link") ||
            Contains(v, "D-Link") || Contains(v, "Netgear") || Contains(v, "Technicolor") ||
            Contains(v, "Sagemcom") || Contains(v, "Arcadyan") || Contains(v, "ZTE") ||
            Contains(v, "Ubiquiti") || Contains(v, "Cisco") || Contains(v, "Nokia") ||
            Contains(v, "AVM"))
            return "Router";

        if (Contains(v, "Intel") || Contains(v, "Realtek") || Contains(v, "ASUSTek") ||
            Contains(v, "Micro-Star") || Contains(v, "Gigabyte") || Contains(v, "Dell") ||
            Contains(v, "Hewlett") || Contains(v, "Lenovo") || Contains(v, "Acer") ||
            Contains(v, "Toshiba") || Contains(v, "Samsung Electronics") ||
            Contains(v, "Microsoft"))
            return "PC";

        return "Dispositivo";
    }

    private static bool Contains(string text, string value) =>
        text.Contains(value, StringComparison.OrdinalIgnoreCase);

    private static uint ToUInt(IPAddress address)
    {
        byte[] bytes = address.GetAddressBytes();
        return ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
    }

    private static IPAddress FromUInt(uint value)
    {
        byte[] bytes =
        {
            (byte)(value >> 24),
            (byte)(value >> 16),
            (byte)(value >> 8),
            (byte)value
        };
        return new IPAddress(bytes);
    }
}
