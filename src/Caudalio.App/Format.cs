using System.Globalization;
using Caudalio.Core;

namespace Caudalio.App;

internal static class Fmt
{
    private const double Kb = 1024d;
    private const double Mb = 1024d * 1024;
    private const double Gb = 1024d * 1024 * 1024;

    public static string Rate(double bytesPerSecond)
    {
        if (bytesPerSecond < 0) bytesPerSecond = 0;

        if (bytesPerSecond < Kb) return string.Format(CultureInfo.CurrentCulture, "{0:F0} B/s", bytesPerSecond);
        if (bytesPerSecond < Mb) return string.Format(CultureInfo.CurrentCulture, "{0:F1} KB/s", bytesPerSecond / Kb);
        if (bytesPerSecond < Gb) return string.Format(CultureInfo.CurrentCulture, "{0:F2} MB/s", bytesPerSecond / Mb);
        return string.Format(CultureInfo.CurrentCulture, "{0:F2} GB/s", bytesPerSecond / Gb);
    }

    public static string Size(double bytes)
    {
        if (bytes < 0) bytes = 0;

        if (bytes < Kb) return string.Format(CultureInfo.CurrentCulture, "{0:F0} B", bytes);
        if (bytes < Mb) return string.Format(CultureInfo.CurrentCulture, "{0:F1} KB", bytes / Kb);
        if (bytes < Gb) return string.Format(CultureInfo.CurrentCulture, "{0:F2} MB", bytes / Mb);
        return string.Format(CultureInfo.CurrentCulture, "{0:F2} GB", bytes / Gb);
    }

    public static string RateShort(double bytesPerSecond)
    {
        if (bytesPerSecond < 0) bytesPerSecond = 0;

        if (bytesPerSecond < Kb) return string.Format(CultureInfo.CurrentCulture, "{0:F0} B/s", bytesPerSecond);
        if (bytesPerSecond < Mb) return string.Format(CultureInfo.CurrentCulture, "{0:F0} KB/s", bytesPerSecond / Kb);
        if (bytesPerSecond < Gb) return string.Format(CultureInfo.CurrentCulture, "{0:F1} MB/s", bytesPerSecond / Mb);
        return string.Format(CultureInfo.CurrentCulture, "{0:F1} GB/s", bytesPerSecond / Gb);
    }

    public static string Duration(TimeSpan value)
    {
        if (value.TotalHours >= 1)
            return $"{(int)value.TotalHours:00}:{value.Minutes:00}:{value.Seconds:00}";
        return $"{value.Minutes:00}:{value.Seconds:00}";
    }

    public static string SignatureText(SignatureState state) => state switch
    {
        SignatureState.Embedded => "Authenticode",
        SignatureState.Catalog => "Catálogo",
        SignatureState.Unsigned => "Sin firma",
        _ => "No válida"
    };

    public static string When(DateTime moment)
    {
        TimeSpan delta = DateTime.Now - moment;
        if (delta.TotalSeconds < 60) return "hace un momento";
        if (delta.TotalMinutes < 60) return $"hace {(int)delta.TotalMinutes} min";
        if (delta.TotalHours < 24) return $"hace {(int)delta.TotalHours} h";
        if (delta.TotalDays < 30) return $"hace {(int)delta.TotalDays} d";
        return moment.ToString("dd/MM/yyyy");
    }

    public static string RateBits(long bitsPerSecond)
    {
        double mbps = bitsPerSecond / 1_000_000d;
        if (mbps < 1)
            return string.Format(CultureInfo.CurrentCulture, "{0:F0} kbps", bitsPerSecond / 1000d);

        return Math.Abs(mbps - Math.Round(mbps)) < 0.05
            ? string.Format(CultureInfo.CurrentCulture, "{0:F0} Mbps", mbps)
            : string.Format(CultureInfo.CurrentCulture, "{0:F1} Mbps", mbps);
    }
}
