using System.Windows;
using System.Windows.Media;
using UsagePeek.Core;
using UsagePeek.Rendering;

namespace UsagePeek.Controls;

// One sensor: tag, chosen gauge and value (port of SensorItem.qml and ValueLabel.qml). Drawn directly, no templates.
public sealed class SensorItem : FrameworkElement
{
    sealed record Part(Size Size, Action<DrawingContext, Rect> Draw);

    Settings cfg = new();
    SensorEntry entry = new();
    SensorInfo? info;
    Reading reading;

    public double SizeOverride { get; set; }     // desktop grid: gauge size from the cell, 0 = configured size
    public double LabelMaxWidth { get; set; }    // desktop grid: widest the name may be
    public bool ShowNameLine { get; set; }       // the full sensor name under the gauge (desktop only)

    public string SensorId => entry.SensorId;

    public void Update(Settings cfg, SensorEntry entry, IReadOnlyDictionary<string, SensorInfo> current)
    {
        this.cfg = cfg;
        this.entry = entry;
        info = current.GetValueOrDefault(entry.SensorId);
        reading = Reading.Of(current, entry.SensorId, cfg);
        // Missing sensor (e.g. dGPU powered off, drive unplugged): hidden, but it stays in the settings
        Visibility = reading.Valid ? Visibility.Visible : Visibility.Collapsed;
        ToolTip = $"{TagText} – {SensorName}: {reading.Text}";
        InvalidateMeasure();
        InvalidateVisual();
    }

    string SensorName => entry.Name.Length > 0 ? entry.Name : info?.Name ?? entry.SensorId;

    string Glyph => entry.Icon is "auto" or "" ? Tags.AutoIcon(entry.SensorId, SensorName) : entry.Icon;

    string TagText => entry.Tag.Length > 0 ? entry.Tag : Tags.AutoTag(entry.SensorId, SensorName);

    double Ppd => VisualTreeHelper.GetDpi(this).PixelsPerDip;

    // ---- layout ----

    sealed class Layout
    {
        public Size Size;
        public readonly List<(Rect Box, Part Part)> Items = [];
    }

    Layout? layout;

    protected override Size MeasureOverride(Size available)
    {
        layout = Build();
        return layout.Size;
    }

    Layout Build()
    {
        var ppd = Ppd;
        var fg = Look.Foreground(cfg);
        var fontPx = Look.FontPx(cfg);
        var px = Math.Round(SizeOverride > 0 ? SizeOverride : cfg.GaugeSize);
        var gauge = Gauge(px, fg, fontPx, ppd);

        Part? tag = null;
        if (cfg.ShowTag && TagText.Length > 0)
            tag = TextPart(Look.Text(TagText, Math.Max(9, fontPx * 0.85), fg, true, ppd, 0.75));

        // Tag placement relative to the gauge: top / bottom / left / right
        var pos = cfg.TagPosition;
        var vert = pos is "top" or "bottom";
        var ts = cfg.TagSpacing;
        var (gw, gh) = (gauge.Size.Width, gauge.Size.Height);
        double w, h;
        Rect gaugeBox, tagBox = default;
        if (tag == null)
        {
            (w, h) = (gw, gh);
            gaugeBox = new Rect(0, 0, gw, gh);
        }
        else if (vert)
        {
            w = Math.Max(gw, tag.Size.Width);
            h = gh + ts + tag.Size.Height;
            gaugeBox = new Rect((w - gw) / 2, pos == "top" ? tag.Size.Height + ts : 0, gw, gh);
            tagBox = new Rect((w - tag.Size.Width) / 2, pos == "top" ? 0 : gh + ts, tag.Size.Width, tag.Size.Height);
        }
        else
        {
            w = gw + ts + tag.Size.Width;
            h = Math.Max(gh, tag.Size.Height);
            gaugeBox = new Rect(pos == "left" ? tag.Size.Width + ts : 0, (h - gh) / 2, gw, gh);
            tagBox = new Rect(pos == "left" ? 0 : gw + ts, (h - tag.Size.Height) / 2, tag.Size.Width, tag.Size.Height);
        }

        var l = new Layout();
        if (tag != null) l.Items.Add((tagBox, tag));
        l.Items.Add((gaugeBox, gauge));

        // full sensor name under everything (desktop grid)
        if (ShowNameLine && cfg.ShowName && SensorName.Length > 0)
        {
            var t = Look.Text(SensorName, Math.Max(9, fontPx * 0.85), fg, false, ppd, 0.7);
            t.MaxTextWidth = LabelMaxWidth > 0 ? LabelMaxWidth : Math.Max(px * 1.6, 60);
            t.MaxLineCount = 1;
            t.Trimming = TextTrimming.CharacterEllipsis;
            var np = TextPart(t);
            var nw = Math.Max(w, np.Size.Width);
            // re-centre what is already placed when the name is the widest thing
            if (nw > w)
                for (int i = 0; i < l.Items.Count; i++)
                    l.Items[i] = (Rect.Offset(l.Items[i].Box, (nw - w) / 2, 0), l.Items[i].Part);
            l.Items.Add((new Rect((nw - np.Size.Width) / 2, h + ts, np.Size.Width, np.Size.Height), np));
            w = nw;
            h += ts + np.Size.Height;
        }

        l.Size = new Size(Math.Ceiling(w), Math.Ceiling(h));
        return l;
    }

    // The gauge with its value, as one block
    Part Gauge(double px, Color fg, double fontPx, double ppd)
    {
        var r = reading;
        var track = Look.Brush(fg, 0.15);
        var level = Look.Brush(r.LevelColor);
        var side = cfg.ValuePosition == "side";
        var vs = cfg.ValueSpacing;
        var value = cfg.ShowValue ? ValueLabel(fontPx, fg, ppd) : null;
        // in "below" mode the bar spans the value's width too (Layout.fillWidth in QML)
        var barW = side || value == null ? px * 1.6 : Math.Max(px * 1.6, value.Size.Width);

        switch (cfg.DisplayMode)
        {
            case "circle":
                return new(new Size(px, px), (dc, b) =>
                {
                    var lw = Math.Max(3, px * 0.1);
                    var c = new Point(b.X + b.Width / 2, b.Y + b.Height / 2);
                    Shapes.DrawArc(dc, c, px / 2 - lw / 2, lw, r.Fraction, track, level);
                    if (!cfg.ShowValue) return;
                    var t = Look.Text(r.Text, Math.Max(8, px * 0.28), fg, true, ppd);
                    dc.DrawText(t, new Point(c.X - t.Width / 2, c.Y - t.Height / 2));
                });
            case "topbar":
                return Stack(!side, vs, Bar(barW, Math.Max(6, px * 0.18)), value);
            case "line":
                return side ? Stack(false, vs, Bar(barW, 2), value) : Stack(true, vs, value, Bar(barW, 2));
            case "icon":
                return Icon(px, fg, ppd);
            default: // text: always shows the value, in the level colour
                return ValueLabel(Math.Max(10, px * 0.45), r.LevelColor, ppd);
        }

        Part Bar(double w, double h) => new(new Size(w, h), (dc, b) => Shapes.DrawBar(dc, b, r.Fraction, track, level));
    }

    // Value text; reserves the width of "100%" so the layout doesn't jump between 5%, 42% and 100%
    Part ValueLabel(double size, Color color, double ppd)
    {
        var t = Look.Text(reading.Text, size, color, true, ppd);
        var w = reading.IsBytes ? t.WidthIncludingTrailingWhitespace
            : Math.Max(t.WidthIncludingTrailingWhitespace, Look.Text("100%", size, color, true, ppd).WidthIncludingTrailingWhitespace);
        return new(new Size(w, t.Height), (dc, b) => dc.DrawText(t, new Point(b.X + (b.Width - t.WidthIncludingTrailingWhitespace) / 2, b.Y)));
    }

    // Hardware glyph tinted with the base colour, filled up (or sideways) with the fill colour,
    // the value in a small pill hugging one corner
    Part Icon(double px, Color fg, double ppd)
    {
        var r = reading;
        var glyph = Glyph;
        var size = new Size(px * Shapes.Aspect(glyph), px);
        var baseBrush = Look.Brush(Look.Parse(cfg.IconColor, Colors.Gray));
        var fillBrush = Look.Brush(r.FillColor);
        var badge = cfg.ShowValue
            ? Look.Text(r.Text, cfg.ValueFontSize > 0 ? cfg.ValueFontSize : Math.Max(7, Math.Round(px * 0.24)), fg, true, ppd) : null;
        var corner = cfg.ValueCorner is { Length: 2 } c ? c : "br";
        return new(size, (dc, b) =>
        {
            Shapes.DrawGlyph(dc, glyph, b, baseBrush, fillBrush, r.Fraction, cfg.FillDirection != "side");
            if (badge == null) return;
            var bw = badge.WidthIncludingTrailingWhitespace + 2;
            var bh = badge.Height;
            var pill = new Rect(corner[1] == 'l' ? b.X : b.Right - bw, corner[0] == 't' ? b.Y : b.Bottom - bh, bw, bh);
            dc.DrawRoundedRectangle(Look.Brush(Look.Card, 0.75), null, pill, bh / 3, bh / 3);
            dc.DrawText(badge, new Point(pill.X + 1, pill.Y));
        });
    }

    // Parts one after another, centred across: a column (vertical) or a row
    static Part Stack(bool vertical, double spacing, params Part?[] items)
    {
        var parts = items.OfType<Part>().ToList();
        var gaps = spacing * Math.Max(0, parts.Count - 1);
        var size = vertical
            ? new Size(parts.Max(p => p.Size.Width), parts.Sum(p => p.Size.Height) + gaps)
            : new Size(parts.Sum(p => p.Size.Width) + gaps, parts.Max(p => p.Size.Height));
        return new(size, (dc, b) =>
        {
            double at = 0;
            foreach (var p in parts)
            {
                var box = vertical
                    ? new Rect(b.X + (b.Width - p.Size.Width) / 2, b.Y + at, p.Size.Width, p.Size.Height)
                    : new Rect(b.X + at, b.Y + (b.Height - p.Size.Height) / 2, p.Size.Width, p.Size.Height);
                p.Draw(dc, box);
                at += (vertical ? p.Size.Height : p.Size.Width) + spacing;
            }
        });
    }

    static Part TextPart(FormattedText t) =>
        new(new Size(t.WidthIncludingTrailingWhitespace, t.Height), (dc, b) => dc.DrawText(t, b.TopLeft));

    protected override void OnRender(DrawingContext dc)
    {
        if (layout == null || !reading.Valid) return;
        // centre inside whatever room the parent gave us
        var ox = Math.Round((RenderSize.Width - layout.Size.Width) / 2);
        var oy = Math.Round((RenderSize.Height - layout.Size.Height) / 2);
        dc.PushTransform(new TranslateTransform(ox, oy));
        foreach (var (box, part) in layout.Items) part.Draw(dc, box);
        dc.Pop();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        InvalidateMeasure();
        InvalidateVisual();
    }
}
