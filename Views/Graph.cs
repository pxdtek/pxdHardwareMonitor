using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using pxdHardwareMonitor.Core;

namespace pxdHardwareMonitor.Views;

/// <summary>
/// The history graph of one sensor: the last 10 minutes (one point a second) ending at the newest read, with the
/// warn / bad lines and a soft fill under the curve. Drawn in-app, no chart library.
/// </summary>
public sealed class Graph : Control
{
    private static readonly IBrush Back = new SolidColorBrush(Color.Parse("#0B0F14"));
    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.Parse("#1B2230")), 1);
    private static readonly IBrush LabelBrush = new SolidColorBrush(Color.Parse("#6B7385"));
    private static readonly Typeface Face = new("Segoe UI");

    public IReadOnlyList<(DateTime Time, double Value)> Points { get; set; } = [];
    public string Unit { get; set; } = "";
    public Threshold Threshold { get; set; } = Threshold.Empty;
    public TimeSpan Span { get; set; } = TimeSpan.FromMinutes(10);
    public Color LineColor { get; set; } = Color.Parse("#19F58C");

    public void Set(IReadOnlyList<(DateTime, double)> points, string unit, Threshold t, Color line)
    {
        Points = points;
        Unit = unit;
        Threshold = t;
        LineColor = line;
        InvalidateVisual();
    }

    public override void Render(DrawingContext ctx)
    {
        var b = new Rect(Bounds.Size);
        ctx.DrawRectangle(Back, null, b, 8, 8);
        const double left = 52, right = 12, top = 12, bottom = 24;
        var plot = new Rect(left, top, Math.Max(10, b.Width - left - right), Math.Max(10, b.Height - top - bottom));

        if (Points.Count == 0)
        {
            Text(ctx, "No readings yet", new Point(plot.X + plot.Width / 2 - 45, plot.Y + plot.Height / 2 - 8), 12, LabelBrush);
            return;
        }

        var end = Points[^1].Time;
        var start = end - Span;
        var visible = Points.Where(p => p.Time >= start).ToList();
        var lo = visible.Min(p => p.Value);
        var hi = visible.Max(p => p.Value);
        foreach (var t in new[] { Threshold.Warn, Threshold.Bad })
            if (t is { } x && x >= lo - (hi - lo + 1) * 0.6 && x <= hi + (hi - lo + 1) * 0.6)
            {
                lo = Math.Min(lo, x);
                hi = Math.Max(hi, x);
            }

        if (Unit == "%")
        {
            lo = 0;
            hi = Math.Max(hi, 100);
        }
        else
        {
            // A flat line shouldn't fill the graph with noise: keep a sensible minimum span per unit.
            var minSpan = Unit switch { "°C" => 10, "RPM" => 500, "W" => 20, "MHz" => 500, "V" => 0.1, _ => Math.Max(1, Math.Abs(hi) * 0.1) };
            var pad = Math.Max((hi - lo) * 0.1, (minSpan - (hi - lo)) / 2);
            hi += pad;
            lo -= pad;
            if (Unit is "°C" or "RPM" or "W" or "MHz" or "B/s" or "MB" or "GB") lo = Math.Max(0, lo);
        }

        // Round to a nice step so the labels read 60°, 70°, 80°…
        var step = Nice((hi - lo) / 4);
        lo = Math.Floor(lo / step) * step;
        hi = Math.Ceiling(hi / step) * step;
        if (hi <= lo) hi = lo + step;

        double X(DateTime t) => plot.X + plot.Width * ((t - start).TotalSeconds / Span.TotalSeconds);
        double Y(double v) => plot.Bottom - plot.Height * ((v - lo) / (hi - lo));

        // Grid and labels.
        for (var v = lo; v <= hi + step / 2; v += step)
        {
            var y = Y(v);
            ctx.DrawLine(GridPen, new Point(plot.X, y), new Point(plot.Right, y));
            Text(ctx, Short(v), new Point(4, y - 8), 11, LabelBrush);
        }

        for (var m = 0; m <= 10; m += 5)
        {
            var x = X(end - TimeSpan.FromMinutes(10 - m) * (Span.TotalMinutes / 10));
            ctx.DrawLine(GridPen, new Point(x, plot.Y), new Point(x, plot.Bottom));
            var label = m == 10 ? "now" : $"-{(10 - m) * Span.TotalMinutes / 10:0} min";
            Text(ctx, label, new Point(Math.Min(x - 12, plot.Right - 30), plot.Bottom + 5), 11, LabelBrush);
        }

        // Threshold lines.
        void Limit(double? v, string color)
        {
            if (v is not { } x || x < lo || x > hi) return;
            var pen = new Pen(new SolidColorBrush(Color.Parse(color)), 1.2, new DashStyle([4, 4], 0));
            var y = Math.Round(Y(x)) + 0.5;   // on a pixel row: crisp, not smeared over two
            ctx.DrawLine(pen, new Point(plot.X, y), new Point(plot.Right, y));
        }

        Limit(Threshold.Warn, "#F5B14C");
        Limit(Threshold.Bad, "#F2666A");

        // The curve, with a soft fill under it.
        if (visible.Count >= 2)
        {
            var line = new StreamGeometry();
            using (var g = line.Open())
            {
                g.BeginFigure(new Point(X(visible[0].Time), Y(visible[0].Value)), false);
                foreach (var p in visible.Skip(1)) g.LineTo(new Point(X(p.Time), Y(p.Value)));
                g.EndFigure(false);
            }

            var area = new StreamGeometry();
            using (var g = area.Open())
            {
                g.BeginFigure(new Point(X(visible[0].Time), plot.Bottom), true);
                foreach (var p in visible) g.LineTo(new Point(X(p.Time), Y(p.Value)));
                g.LineTo(new Point(X(visible[^1].Time), plot.Bottom));
                g.EndFigure(true);
            }

            var c = LineColor;
            ctx.DrawGeometry(new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.FromArgb(90, c.R, c.G, c.B), 0), new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1) },
            }, null, area);
            ctx.DrawGeometry(null, new Pen(new SolidColorBrush(c), 2, lineJoin: PenLineJoin.Round), line);
        }

        var last = visible[^1];
        ctx.DrawEllipse(new SolidColorBrush(LineColor), null, new Point(X(last.Time), Y(last.Value)), 3.5, 3.5);
    }

    private static double Nice(double raw)
    {
        if (raw <= 0 || double.IsNaN(raw)) return 1;
        var mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var f = raw / mag;
        return (f <= 1 ? 1 : f <= 2 ? 2 : f <= 5 ? 5 : 10) * mag;
    }

    private string Short(double v) => Unit switch
    {
        "MHz" when v >= 1000 => $"{v / 1000:0.0} G",
        "RPM" => $"{v:0}",
        "B/s" => $"{v / 1_000_000:0.#} M",
        "V" => $"{v:0.00}",
        _ => Math.Abs(v) >= 100 ? $"{v:0}" : $"{v:0.#}",
    } + (Unit is "°C" ? "°" : Unit is "%" ? "%" : Unit is "W" ? " W" : "");

    private static void Text(DrawingContext ctx, string s, Point at, double size, IBrush brush) =>
        ctx.DrawText(new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, brush), at);
}
