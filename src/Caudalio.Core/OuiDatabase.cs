using System.Text.RegularExpressions;

namespace Caudalio.Core;

/// <summary>
/// Lista de prefijos MAC (OUI) para identificar al fabricante de un dispositivo.
/// Se descarga una sola vez y se guarda en disco; si no hay red, se devuelve null.
/// </summary>
public sealed class OuiDatabase
{
    private static readonly string[] Sources =
    {
        "https://linuxnet.ca/ieee/oui/nmap-mac-prefixes",
        "https://www.wireshark.org/download/automated/data/manuf"
    };

    private static readonly Regex TagPattern = new("<[^>]*>", RegexOptions.Compiled);
    private static readonly HttpClient Http = CreateClient();

    private readonly Dictionary<string, string> _vendors = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private readonly string _cachePath;

    public OuiDatabase(string cachePath) => _cachePath = cachePath;

    public int Count
    {
        get { lock (_gate) return _vendors.Count; }
    }

    public bool IsLoaded => Count > 0;

    public string? Lookup(string mac)
    {
        string key = NormalizePrefix(mac);
        if (key.Length < 6)
            return null;

        lock (_gate)
            return _vendors.TryGetValue(key, out string? vendor) ? vendor : null;
    }

    public async Task<bool> EnsureLoadedAsync(IProgress<string>? progress, CancellationToken ct)
    {
        if (IsLoaded)
            return true;

        Dictionary<string, string>? cached = TryLoadCache();
        if (cached is { Count: > 1000 })
        {
            Replace(cached);
            return true;
        }

        foreach (string url in Sources)
        {
            try
            {
                progress?.Report("Descargando lista de fabricantes...");

                using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                if (!response.IsSuccessStatusCode)
                    continue;

                await using Stream stream = await response.Content.ReadAsStreamAsync(ct);
                using var reader = new StreamReader(stream);
                Dictionary<string, string> parsed = await Task.Run(() => Parse(reader), ct);

                if (parsed.Count < 1000)
                    continue;

                SaveCache(parsed);
                Replace(parsed);
                return true;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // se prueba la siguiente fuente
            }
        }

        return IsLoaded;
    }

    /// <summary>Carga prefijos desde texto ya descargado (pruebas o futuras fuentes locales).</summary>
    internal bool LoadFromText(string text)
    {
        Dictionary<string, string> parsed = Parse(new StringReader(text));
        if (parsed.Count == 0)
            return false;

        Replace(parsed);
        return true;
    }

    internal static Dictionary<string, string> Parse(TextReader reader)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.Length == 0 || line[0] == '#')
                continue;

            line = TagPattern.Replace(line, "");

            string[] parts = line.Split('\t');
            if (parts.Length < 2)
                continue;

            string prefix = parts[0].Replace(":", "").Replace("-", "").Trim();
            if (prefix.Length < 6)
                continue;

            prefix = prefix[..6].ToUpperInvariant();
            if (!prefix.All(Uri.IsHexDigit))
                continue;

            string vendor = parts[^1].Trim();
            if (vendor.Length is 0 or > 80)
                continue;

            result[prefix] = vendor;
        }

        return result;
    }

    private Dictionary<string, string>? TryLoadCache()
    {
        try
        {
            if (!File.Exists(_cachePath))
                return null;

            using var reader = new StreamReader(_cachePath);
            Dictionary<string, string> parsed = Parse(reader);
            return parsed.Count > 0 ? parsed : null;
        }
        catch
        {
            return null;
        }
    }

    private void SaveCache(Dictionary<string, string> vendors)
    {
        try
        {
            string? directory = Path.GetDirectoryName(_cachePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            using var writer = new StreamWriter(_cachePath, false, new System.Text.UTF8Encoding(false));
            foreach ((string prefix, string vendor) in vendors)
                writer.WriteLine($"{prefix}\t{vendor}");
        }
        catch
        {
            // sin cache se vuelve a descargar la proxima vez
        }
    }

    private void Replace(Dictionary<string, string> vendors)
    {
        lock (_gate)
        {
            _vendors.Clear();
            foreach ((string key, string value) in vendors)
                _vendors[key] = value;
        }
    }

    private static string NormalizePrefix(string mac)
    {
        var builder = new System.Text.StringBuilder(6);
        foreach (char c in mac)
        {
            if (!Uri.IsHexDigit(c))
                continue;

            builder.Append(char.ToUpperInvariant(c));
            if (builder.Length == 6)
                break;
        }

        return builder.ToString();
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Caudalio/1.0");
        return client;
    }
}
