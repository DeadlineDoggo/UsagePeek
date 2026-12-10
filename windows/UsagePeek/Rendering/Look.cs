using System.Globalization;
using System.Windows.Media;
using UsagePeek.Core;

namespace UsagePeek.Rendering;

// Level logic of SensorItem.qml: usage % -> level 1..5 -> colour, gauge fraction, value text
public readonly struct Reading
{
    readonly Settings cfg;

    public Reading(string id, double value, double percent, Settings cfg)
    {
        this.cfg = cfg;
        Value = value;
        IsBytes = Tags.IsBytes(id);
        HasPercent = !double.IsNaN(percent);
        // like SensorItem.qml: a byte sensor without a known total counts as 0 %
        Percent = double.IsNaN(value) || !HasPercent ? 0 : percent;
    }

    public static Reading Of(IReadOnlyDictionary<string, SensorInfo> current, string id, Settings cfg) =>
        new(id, current.TryGetValue(id, out var s) ? s.Value : double.NaN, UsageService.Percent(current, id), cfg);

    public double Value { get; }       // % or bytes
    public double Percent { get; }     // 0..100 (0 when unknown)
    public bool IsBytes { get; }
    public bool HasPercent { get; }
    public bool Valid => !double.IsNaN(Value);

    // one level for each threshold passed
    public int Level
    {
        get
        {
            if (!Valid) return 1;
            var l = 1;
            foreach (var t in cfg.Thresholds) if (Percent >= t) l++;
            return Math.Min(5, l);
        }
    }

    public double Fraction => Math.Clamp(Percent / 100, 0, 1);

    public Color LevelColor => Look.Parse(cfg.LevelColors.ElementAtOrDefault(Level - 1), Colors.Red);

    public Color FillColor => cfg.FillColorMode == "custom" ? Look.Parse(cfg.FillColor, Colors.OrangeRed) : LevelColor;

    // "42%" or "12.3 GB"
    public string Text => !Valid ? "–" : IsBytes ? Tags.FormatBytes(Value) : Look.Round(Value) + "%";

    // As short as possible for a tray icon: the percentage without "%", or "903M" when no total is known
    public string Number => !Valid ? "–" : !IsBytes || HasPercent ? Look.Round(Percent).ToString(CultureInfo.InvariantCulture)
        : Tags.FormatBytes(Value).Replace(" ", "").TrimEnd('B') is { Length: > 0 } s ? s : "0";
}

public static class Look
{
    public static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI");
    public static readonly Typeface Regular = new(Font, System.Windows.FontStyles.Normal, System.Windows.FontWeights.Normal, System.Windows.FontStretches.Normal);
    public static readonly Typeface Bold = new(Font, System.Windows.FontStyles.Normal, System.Windows.FontWeights.SemiBold, System.Windows.FontStretches.Normal);

    // Same palette as UsageChart.qml
    public static readonly Color[] Series = [.. new[] { "#3daee9", "#4cd964", "#ffa43a", "#c678dd", "#ff5a5f", "#f5e050", "#1abc9c", "#e91e63" }.Select(c => Parse(c, Colors.Gray))];

    // JavaScript's Math.round (halves go up), not banker's rounding
    public static long Round(double v) => (long)Math.Floor(v + 0.5);

    public static Color Parse(string? hex, Color fallback)
    {
        try { return hex is { Length: > 0 } ? (Color)ColorConverter.ConvertFromString(hex) : fallback; }
        catch (FormatException) { return fallback; }
    }

    public static SolidColorBrush Brush(Color c, double opacity = 1)
    {
        var b = new SolidColorBrush(Color.FromArgb((byte)Math.Round(c.A * opacity), c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    public static double FontPx(Settings cfg) => cfg.FontSize > 0 ? cfg.FontSize : 12;

    // Text colour: custom or the Windows app theme
    public static Color Foreground(Settings cfg) =>
        cfg.UseCustomTextColor ? Parse(cfg.TextColor, Colors.White) : SystemIntegration.AppsLight ? Color.FromRgb(0x1b, 0x1b, 0x1b) : Colors.White;

    // Card behind the floating bar / desktop widget, and the pill behind the icon mode's value
    public static Color Card => SystemIntegration.AppsLight ? Color.FromRgb(0xf3, 0xf3, 0xf3) : Color.FromRgb(0x20, 0x20, 0x20);

    public static FormattedText Text(string s, double size, Color color, bool bold, double pixelsPerDip, double opacity = 1) =>
        new(s, CultureInfo.CurrentUICulture, System.Windows.FlowDirection.LeftToRight,
            bold ? Bold : Regular, Math.Max(1, size), Brush(color, opacity), pixelsPerDip);
}
