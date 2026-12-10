using System.Windows;
using System.Windows.Media;
using UsagePeek.Core;
using UsagePeek.Rendering;

namespace UsagePeek.Controls;

// History graph (0-100 %) of every selected sensor with a legend underneath: swatch, name, current value
// (port of UsageChart.qml). Byte sensors are plotted as a share of their total.
public sealed class UsageChart : FrameworkElement
{
    Settings cfg = new();
    IReadOnlyList<SensorEntry> entries = [];
    UsageService? service;

    public void Update(Settings cfg, IReadOnlyList<SensorEntry> entries, UsageService service)
    {
        this.cfg = cfg;
        this.entries = entries;
        this.service = service;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (service == null) return;
        var ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var fg = Look.Foreground(cfg);
        var fontPx = Look.FontPx(cfg);
        var w = RenderSize.Width;
        var h = RenderSize.Height;

        // series keep their colour by position in the list, even when some are hidden
        var series = entries
            .Select((e, i) => (Entry: e, Color: Look.Series[i % Look.Series.Length],
                               Now: Reading.Of(service.Current, e.SensorId, cfg), Hist: service.History(e.SensorId)))
            .ToList();
        var shown = series.Where(s => s.Now.Valid).ToList();

        // ---- legend: swatch, tag + name, current value ----
        var rowH = Math.Ceiling(Look.Text("Ag", fontPx, fg, false, ppd).Height) + 2;
        var legendH = shown.Count * rowH;
        var y0 = h - legendH;
        foreach (var s in shown)
        {
            var value = Look.Text(s.Now.Text, fontPx, fg, true, ppd);
            var tag = s.Entry.Tag.Length > 0 ? s.Entry.Tag + "  " : "";
            var name = Look.Text(tag + s.Entry.Name, fontPx, fg, false, ppd);
            name.MaxTextWidth = Math.Max(10, w - value.Width - 18);
            name.MaxLineCount = 1;
            name.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawRoundedRectangle(Look.Brush(s.Color), null, new Rect(2, y0 + 1, 4, rowH - 2), 2, 2);
            dc.DrawText(name, new Point(12, y0));
            dc.DrawText(value, new Point(w - value.Width - 2, y0));
            y0 += rowH;
        }

        // ---- plot, fixed 0..100 % ----
        var maxPoints = service.MaxPoints;
        double lm = fontPx * 3.2, tm = fontPx * 0.6, bm = 6;
        var pw = w - lm - 4;
        var ph = h - legendH - tm - bm;
        if (pw <= 0 || ph <= 10 || maxPoints < 2) return;

        double X(int k) => lm + pw - (maxPoints - 1 - k) * pw / (maxPoints - 1);
        double Y(double v) => tm + ph - Math.Clamp(v, 0, 100) / 100 * ph;

        var gridPen = new Pen(Look.Brush(fg, 0.15), 1);
        for (int v = 0; v <= 100; v += 25)
        {
            var yy = Math.Round(Y(v)) + 0.5;
            dc.DrawLine(gridPen, new Point(lm, yy), new Point(lm + pw, yy));
            var label = Look.Text(v + "%", fontPx * 0.8, fg, false, ppd, 0.7);
            dc.DrawText(label, new Point(lm - 6 - label.Width, yy - label.Height / 2));
        }

        foreach (var s in shown)
        {
            if (s.Hist.Length < 2) continue;
            var off = maxPoints - s.Hist.Length;
            var line = new StreamGeometry();
            var area = new StreamGeometry();
            using (var lc = line.Open())
            using (var ac = area.Open())
            {
                bool pen = false, started = false;
                double firstX = 0, lastX = 0;
                for (int k = 0; k < s.Hist.Length; k++)
                {
                    var v = s.Hist[k];
                    if (double.IsNaN(v)) { pen = false; continue; }
                    var p = new Point(X(off + k), Y(v));
                    if (!pen) { lc.BeginFigure(p, false, false); pen = true; } else lc.LineTo(p, true, true);
                    if (!started) { ac.BeginFigure(p, true, true); firstX = p.X; started = true; } else ac.LineTo(p, false, false);
                    lastX = p.X;
                }
                if (started)
                {
                    ac.LineTo(new Point(lastX, tm + ph), false, false);
                    ac.LineTo(new Point(firstX, tm + ph), false, false);
                }
            }
            if (cfg.GraphFill) dc.DrawGeometry(Look.Brush(s.Color, 0.14), null, area);
            dc.DrawGeometry(null, new Pen(Look.Brush(s.Color), 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, line);
        }
    }
}
