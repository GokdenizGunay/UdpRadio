using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace UdpRadio;

/// <summary>Bant göstergesi: istasyonlar, taranan parça ve kanal ibresi. Tıklanan yerin kanalına geçilir.</summary>
sealed class Dial : FrameworkElement
{
    const double Side = 14, SnapDistance = 6;

    static readonly Brush Amber = Frozen("#FFB347"), Live = Frozen("#FF5A52"), Scan = Frozen("#335BD68A"),
        ScanEdge = Frozen("#5BD68A"), Tick = Frozen("#50FFFFFF"), Label = Frozen("#A0FFFFFF"), Back = Frozen("#1AFFB347");
    static readonly Typeface Font = new("Segoe UI");

    RadioState? _state;
    double? _hover;

    public event Action<int>? PortChosen;

    public Dial() => Cursor = Cursors.Hand;

    static Brush Frozen(string color)
    {
        var brush = (Brush)new BrushConverter().ConvertFromInvariantString(color)!;
        brush.Freeze();
        return brush;
    }

    public void Show(RadioState state)
    {
        _state = state;
        InvalidateVisual();
    }

    // Kanal taranan aralığın dışındaysa tüm bant gösterilir.
    (int From, int To) Range => _state is not { } s ? (Radio.MinPort, Radio.MaxPort)
        : s.Mode == RadioMode.Tuned && (s.Channel < s.From || s.Channel > s.To) ? (Radio.MinPort, Radio.MaxPort) : (s.From, s.To);

    double X(int port)
    {
        var (from, to) = Range;
        return Side + (double)(port - from) / Math.Max(1, to - from) * Math.Max(1, ActualWidth - 2 * Side);
    }

    int PortAt(double x)
    {
        // Geniş bantta tek piksel onlarca porttur; yakındaki istasyona oturmak gerekir.
        if (_state is { Stations.Count: > 0 } s)
        {
            int nearest = s.Stations.MinBy(p => Math.Abs(X(p) - x));
            if (Math.Abs(X(nearest) - x) <= SnapDistance) return nearest;
        }
        var (from, to) = Range;
        double ratio = (x - Side) / Math.Max(1, ActualWidth - 2 * Side);
        return Math.Clamp(from + (int)Math.Round(ratio * (to - from)), from, to);
    }

    protected override void OnMouseMove(MouseEventArgs e) { _hover = e.GetPosition(this).X; InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { _hover = null; InvalidateVisual(); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => PortChosen?.Invoke(PortAt(e.GetPosition(this).X));

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, bottom = h - 20;
        dc.DrawRoundedRectangle(Back, null, new Rect(0, 0, w, h), 6, 6);
        if (_state is not { } s || w < 100) return;
        var (from, to) = Range;

        if (s.Mode is RadioMode.Scan or RadioMode.Seek)
        {
            double a = X(s.BlockFrom), b = Math.Max(a + 3, X(s.BlockTo));
            dc.DrawRectangle(Scan, null, new Rect(a, 0, b - a, bottom));
            dc.DrawRectangle(ScanEdge, null, new Rect(b - 2, 0, 2, bottom));
        }

        const int major = 8, minor = 5;
        for (int i = 0; i <= major * minor; i++)
        {
            double x = Side + (w - 2 * Side) * i / (major * minor);
            bool big = i % minor == 0;
            dc.DrawRectangle(Tick, null, new Rect(x, bottom - (big ? 12 : 6), 1, big ? 12 : 6));
            if (!big) continue;
            var text = Write((from + (long)(to - from) * i / (major * minor)).ToString(), Label, 11);
            dc.DrawText(text, new Point(Math.Clamp(x - text.Width / 2, 2, w - text.Width - 2), bottom + 2));
        }

        foreach (int port in s.Stations)
            if (port >= from && port <= to) dc.DrawRoundedRectangle(Amber, null, new Rect(X(port) - 1.5, 10, 3, bottom - 26), 1.5, 1.5);

        if (s.Mode == RadioMode.Tuned) dc.DrawRectangle(Live, null, new Rect(X(s.Channel) - 1.5, 0, 3, bottom));

        if (_hover is { } hover)
        {
            int port = PortAt(hover);
            var text = Write(port.ToString(), Brushes.Black, 12);
            double x = Math.Clamp(X(port) - text.Width / 2 - 5, 0, w - text.Width - 10);
            dc.DrawRoundedRectangle(Amber, null, new Rect(x, 2, text.Width + 10, text.Height + 2), 3, 3);
            dc.DrawText(text, new Point(x + 5, 3));
        }
    }

    FormattedText Write(string text, Brush brush, double size) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Font, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
}
