using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Caudalio.Core;

namespace Caudalio.App.Controls;

/// <summary>
/// Grafica del historico: una pareja de barras (descarga / subida) por intervalo,
/// con escala automatica y etiquetas de tiempo.
/// </summary>
public sealed class HistoryChart : FrameworkElement
{
    private IReadOnlyList<TimelinePoint> _points = Array.Empty<TimelinePoint>();

    private static readonly Brush DownBrush;
    private static readonly Brush UpBrush;
    private static readonly Brush GridBrush;
    private static readonly Brush TextBrush;
    private static readonly Pen GridPen;
    private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    static HistoryChart()
    {
        DownBrush = Freeze(new SolidColorBrush(Color.FromRgb(76, 194, 255)));
        UpBrush = Freeze(new SolidColorBrush(Color.FromRgb(255, 180, 84)));
        GridBrush = Freeze(new SolidColorBrush(Color.FromRgb(41, 51, 68)));
        TextBrush = Freeze(new SolidColorBrush(Color.FromRgb(139, 152, 171)));
        GridPen = new Pen(GridBrush, 1);
        GridPen.Freeze();
    }

    public void SetData(IReadOnlyList<TimelinePoint> points)
    {
        _points = points ?? Array.Empty<TimelinePoint>();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (width < 40 || height < 40)
            return;

        const double left = 62;
        const double right = 10;
        const double top = 10;
        const double bottom = 22;

        double plotWidth = width - left - right;
        double plotHeight = height - top - bottom;
        double originY = top + plotHeight;

        double max = 0;
        foreach (TimelinePoint point in _points)
            max = Math.Max(max, Math.Max(point.DownBps, point.UpBps));

        if (max <= 0)
            max = 1000;

        double niceMax = NiceCeiling(max);

        // Rejilla horizontal y etiquetas del eje Y.
        for (int i = 0; i <= 4; i++)
        {
            double fraction = i / 4d;
            double y = originY - plotHeight * fraction;
            dc.DrawLine(GridPen, new Point(left, y), new Point(left + plotWidth, y));

            string label = i == 0 ? "0" : Fmt.RateShort(niceMax * fraction);
            var text = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 10, TextBrush, 1.0);
            dc.DrawText(text, new Point(left - text.Width - 8, y - text.Height / 2));
        }

        if (_points.Count == 0)
        {
            var empty = new FormattedText(
                "Sin datos en este rango todavía.",
                CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 12, TextBrush, 1.0);
            dc.DrawText(empty, new Point(left + (plotWidth - empty.Width) / 2, top + (plotHeight - empty.Height) / 2));
            return;
        }

        // Barras: descarga a la izquierda de cada hueco, subida a la derecha.
        double slot = plotWidth / _points.Count;
        double barWidth = Math.Clamp(slot * 0.34, 1.5, 26);

        for (int i = 0; i < _points.Count; i++)
        {
            TimelinePoint point = _points[i];
            double x = left + i * slot + slot / 2;

            double downHeight = plotHeight * Math.Clamp(point.DownBps / niceMax, 0, 1);
            double upHeight = plotHeight * Math.Clamp(point.UpBps / niceMax, 0, 1);

            if (downHeight > 0.5)
                dc.DrawRectangle(DownBrush, null, new Rect(x - barWidth - 0.5, originY - downHeight, barWidth, downHeight));

            if (upHeight > 0.5)
                dc.DrawRectangle(UpBrush, null, new Rect(x + 0.5, originY - upHeight, barWidth, upHeight));
        }

        // Etiquetas de tiempo: primera, central y ultima.
        DrawTimeLabel(dc, _points[0].Bucket, left, originY + 6);
        if (_points.Count > 2)
        {
            TimelinePoint middle = _points[_points.Count / 2];
            var text = FormatTime(middle.Bucket);
            var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 10, TextBrush, 1.0);
            DrawTimeLabel(dc, middle.Bucket, left + (plotWidth - formatted.Width) / 2, originY + 6);
        }
        if (_points.Count > 1)
        {
            var last = new FormattedText(FormatTime(_points[^1].Bucket), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 10, TextBrush, 1.0);
            DrawTimeLabel(dc, _points[^1].Bucket, left + plotWidth - last.Width, originY + 6);
        }
    }

    private static void DrawTimeLabel(DrawingContext dc, DateTime bucket, double x, double y)
    {
        var text = new FormattedText(FormatTime(bucket), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 10, TextBrush, 1.0);
        dc.DrawText(text, new Point(x, y));
    }

    private static string FormatTime(DateTime value) => value.ToString("dd/MM HH:mm", CultureInfo.CurrentCulture);

    private static double NiceCeiling(double value)
    {
        if (value <= 0)
            return 1;

        double exponent = Math.Pow(10, Math.Floor(Math.Log10(value)));
        double normalized = value / exponent;
        double nice = normalized <= 1 ? 1 : normalized <= 2 ? 2 : normalized <= 2.5 ? 2.5 : normalized <= 5 ? 5 : 10;
        return nice * exponent;
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
