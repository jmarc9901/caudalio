using System.Text.Json;

namespace Caudalio.Core;

/// <summary>Información de la última versión publicada en GitHub Releases.</summary>
public sealed record UpdateInfo(
    Version Version,
    string Tag,
    string ReleaseUrl,
    string? DownloadUrl,
    DateTime? PublishedAt,
    string Notes)
{
    /// <summary>URL que se abre para descargar la nueva versión (ejecutable o página del release).</summary>
    public string TargetUrl => DownloadUrl ?? ReleaseUrl;
}

/// <summary>
/// Comprueba si hay una versión más reciente publicada en GitHub Releases.
/// No descarga ni instala nada por sí solo: solo informa y devuelve la URL.
/// </summary>
public sealed class UpdateChecker
{
    public const string RepositoryUrl = "https://github.com/jmarc9901/caudalio";
    public const string ReleasesUrl = RepositoryUrl + "/releases";
    public const string LatestReleaseApi = "https://api.github.com/repos/jmarc9901/caudalio/releases/latest";

    private const string AssetName = "Caudalio.exe";

    private static readonly HttpClient Http = CreateClient();

    /// <summary>
    /// Devuelve la información del último release si su versión es mayor que
    /// <paramref name="current"/>; si ya se está al día devuelve null.
    /// Lanza una excepción si no hay conexión o GitHub responde con error.
    /// </summary>
    public async Task<UpdateInfo?> CheckAsync(Version current, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApi);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");

        using HttpResponseMessage response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);

        // Un 404 en /releases/latest significa que aun no hay ningun release publicado.
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return null;
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"GitHub respondió {(int)response.StatusCode}.");

        string json = await response.Content.ReadAsStringAsync(ct);
        return Parse(json, current, RepositoryUrl);
    }

    internal static UpdateInfo? Parse(string json, Version current, string fallbackReleaseUrl = ReleasesUrl)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            string? tag = GetString(root, "tag_name");
            Version? version = ParseTag(tag);
            if (version is null || !IsNewer(version, current))
                return null;

            string releaseUrl = GetString(root, "html_url") ?? fallbackReleaseUrl;
            DateTime? publishedAt = DateTime.TryParse(
                GetString(root, "published_at"), null,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal,
                out DateTime parsedDate)
                ? parsedDate
                : null;

            string? downloadUrl = null;
            if (root.TryGetProperty("assets", out JsonElement assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement asset in assets.EnumerateArray())
                {
                    string? name = GetString(asset, "name");
                    string? url = GetString(asset, "browser_download_url");
                    if (url is null || name is null)
                        continue;

                    if (string.Equals(name, AssetName, StringComparison.OrdinalIgnoreCase))
                    {
                        downloadUrl = url;
                        break;
                    }

                    if (downloadUrl is null && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                        !name.Contains("setup", StringComparison.OrdinalIgnoreCase))
                    {
                        downloadUrl = url;
                    }
                }
            }

            string notes = (GetString(root, "body") ?? "").Trim();
            if (notes.Length > 4000)
                notes = notes[..4000];

            return new UpdateInfo(version, tag!.Trim(), releaseUrl, downloadUrl, publishedAt, notes);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Acepta etiquetas como "v1.2.0", "1.2.0" o "caudalio-v1.2.0".</summary>
    internal static Version? ParseTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
            return null;

        string text = tag.Trim();
        int start = 0;
        while (start < text.Length && !char.IsDigit(text[start]))
            start++;
        if (start >= text.Length)
            return null;

        string tail = text[start..];
        int end = 0;
        while (end < tail.Length && (char.IsDigit(tail[end]) || tail[end] == '.'))
            end++;
        tail = tail[..end].TrimEnd('.');

        if (!Version.TryParse(tail, out Version? version))
            return null;

        return new Version(version.Major, version.Minor, Math.Max(0, version.Build));
    }

    /// <summary>Compara solo Mayor.Menor.Compilación; la revisión se ignora.</summary>
    internal static bool IsNewer(Version candidate, Version current)
    {
        if (candidate.Major != current.Major)
            return candidate.Major > current.Major;
        if (candidate.Minor != current.Minor)
            return candidate.Minor > current.Minor;
        return Math.Max(0, candidate.Build) > Math.Max(0, current.Build);
    }

    private static string? GetString(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Caudalio/1.0 (+https://github.com/jmarc9901/caudalio)");
        return client;
    }
}
