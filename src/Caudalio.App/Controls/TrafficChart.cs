using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Caudalio.App.Controls;

/// <summary>
/// Grafica de area para descarga y linea para subida, sin dependencias externas.
/// Mantiene 180 muestras (3 minutos a un tick por segundo) y se dibuja de derecha
/// a izquierda, de forma que lo nuevo aparece pegado al borde derecho.
/// </summary>
public sealed class TrafficChart : FrameworkElement
{
    private const int Capacity = 180;

    private const double PadLeft = 64;
    private const double PadTop = 8;
    private const double PadRight = 10;
    private const double PadBottom = 6;

    private static readonly Pen GridPen = CreatePen(Color.FromRgb(0x1F, 0x25, 0x30), 1);
    private static readonly Pen RxPen = CreatePen(Color.FromRgb(0x4C, 0xC2, 0xFF), 2);
    private static readonly Pen TxPen = CreatePen(Color.FromRgb(0xFF, 0xB4, 0x54), 2);
    private static readonly Brush RxFill = CreateBrush(Color.FromArgb(0x33, 0x4C, 0xC2, 0xFF));
    private static readonly Brush LabelBrush = CreateBrush(Color.FromRgb(0x6E, 0x78, 0x8A));
    private static readonly Typeface LabelFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private readonly List<double> _rx = new(Capacity);
    private readonly List<double> _tx = new(Capacity);

    public void Add(double rx, double tx)
    {
        _rx.Add(double.IsFinite(rx) ? Math.Max(0, rx) : 0);
        _tx.Add(double.IsFinite(tx) ? Math.Max(0, tx) : 0);

        while (_rx.Count > Capacity)
        {
            _rx.RemoveAt(0);
            _tx.RemoveAt(0);
        }

        InvalidateVisual();
    }

    public void Reset()
    {
        _rx.Clear();
        _tx.Clear();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= 0 || height <= 0)
            return;

        double plotWidth = width - PadLeft - PadRight;
        double plotHeight = height - PadTop - PadBottom;
        if (plotWidth < 20 || plotHeight < 20)
            return;

        double max = NiceCeiling(Math.Max(MaxOf(_rx), MaxOf(_tx)));
        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // Rejilla horizontal con etiquetas de velocidad.
        for (int i = 0; i <= 4; i++)
        {
            double y = PadTop + plotHeight * i / 4.0;
            dc.DrawLine(GridPen, new Point(PadLeft, y), new Point(width - PadRight, y));

            double value = max * (4 - i) / 4.0;
            var label = new FormattedText(
                Fmt.Rate(value), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                LabelFace, 10, LabelBrush, pixelsPerDip);

            dc.DrawText(label, new Point(PadLeft - label.Width - 8, y - label.Height / 2));
        }

        if (_rx.Count < 2)
            return;

        // Area de descarga.
        int count = _rx.Count;
        var area = new StreamGeometry();
        using (StreamGeometryContext context = area.Open())
        {
            double baseline = PadTop + plotHeight;
            context.BeginFigure(new Point(X(0, count), baseline), true, true);

            for (int i = 0; i < count; i++)
                context.LineTo(Point(i, _rx[i], max, plotHeight, count), true, false);

            context.LineTo(new Point(X(count - 1, count), baseline), false, false);
        }
        area.Freeze();
        dc.DrawGeometry(RxFill, null, area);

        dc.DrawGeometry(null, RxPen, BuildLine(_rx, max, plotHeight));
        dc.DrawGeometry(null, TxPen, BuildLine(_tx, max, plotHeight));
    }

    /// <summary>
    /// Posicion horizontal. Mientras no se llena el buffer, las muestras ocupan
    /// todo el ancho (la grafica se va comprimiendo hasta estabilizarse).
    /// </summary>
    private double X(int index, int count)
    {
        double plotWidth = ActualWidth - PadLeft - PadRight;
        double span = Math.Max(1, count - 1);
        return PadLeft + plotWidth * index / span;
    }

    private Point Point(int index, double value, double max, double plotHeight, int count)
    {
        double ratio = max <= 0 ? 0 : Math.Min(1, value / max);
        return new Point(X(index, count), PadTop + plotHeight * (1 - ratio));
    }

    private Geometry BuildLine(List<double> values, double max, double plotHeight)
    {
        int count = values.Count;
        var geometry = new StreamGeometry();
        using (StreamGeometryContext context = geometry.Open())
        {
            context.BeginFigure(Point(0, values[0], max, plotHeight, count), false, false);
            for (int i = 1; i < count; i++)
                context.LineTo(Point(i, values[i], max, plotHeight, count), true, false);
        }
        geometry.Freeze();
        return geometry;
    }

    private static double MaxOf(List<double> values)
    {
        double max = 0;
        foreach (double value in values)
            if (value > max) max = value;
        return max;
    }

    /// <summary>Techo redondeado a 1, 2 o 5 por potencia de diez, con minimo de 1 KB/s.</summary>
    private static double NiceCeiling(double value)
    {
        if (value <= 0)
            return 1024;

        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(value)));
        double normalized = value / magnitude;
        double step = normalized <= 1 ? 1 : normalized <= 2 ? 2 : normalized <= 5 ? 5 : 10;
        return Math.Max(1024, step * magnitude);
    }

    private static Pen CreatePen(Color color, double thickness)
    {
        var pen = new Pen(CreateBrush(color), thickness);
        pen.Freeze();
        return pen;
    }

    private static Brush CreateBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
