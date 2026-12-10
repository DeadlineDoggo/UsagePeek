using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using UsagePeek.Core;
using UsagePeek.Rendering;

namespace UsagePeek.Views;

public partial class SettingsWindow : Window
{
    static KeyValuePair<string, string> KV(string k, string v) => new(k, v);

    public static IReadOnlyList<KeyValuePair<string, string>> IconChoices { get; } =
        [KV("auto", "Automatic"), .. Tags.Glyphs.Select(g => KV(g, g == "nvme" ? "NVMe" : g.Length <= 3 ? g.ToUpperInvariant() : char.ToUpper(g[0]) + g[1..]))];

    readonly App app;
    readonly Settings work;
    readonly ObservableCollection<SensorRow> rows = [];
    readonly ObservableCollection<SensorRow> ordered = [];
    readonly ObservableCollection<LevelRow> levels = [];

    public SettingsWindow(App app)
    {
        this.app = app;
        InitializeComponent();
        work = app.Settings.Clone();
        DataContext = work;

        DisplayModeBox.ItemsSource = new[] { KV("circle", "Circle gauge"), KV("topbar", "Top bar"), KV("line", "Progress line"), KV("icon", "Icon (CPU, RAM, drive…)"), KV("text", "Text only") };
        TagPositionBox.ItemsSource = new[] { KV("top", "Above"), KV("bottom", "Below"), KV("left", "Left of gauge"), KV("right", "Right of gauge") };
        ValuePositionBox.ItemsSource = new[] { KV("below", "Below"), KV("side", "Beside") };
        ValueCornerBox.ItemsSource = new[] { KV("br", "Bottom right"), KV("bl", "Bottom left"), KV("tr", "Top right"), KV("tl", "Top left") };
        FillModeBox.ItemsSource = new[] { KV("level", "By usage level"), KV("custom", "Custom") };
        FillDirectionBox.ItemsSource = new[] { KV("up", "Bottom to top"), KV("side", "Left to right") };
        DesktopModeBox.ItemsSource = new[] { KV("graph", "Usage graph"), KV("grid", "Gauge grid (zoomed in)") };
        TrayModeBox.ItemsSource = new[] { KV("text", "Number in level colour"), KV("circle", "Circle gauge"), KV("bar", "Number with bar"), KV("icon", "Hardware icon") };
        TrayTagPositionBox.ItemsSource = new[] { KV("left", "Before value"), KV("right", "After value") };
        TrayFillDirectionBox.ItemsSource = new[] { KV("up", "Bottom to top"), KV("side", "Left to right") };

        string[] names = ["Level 1 (below 1st)", "Level 2", "Level 3", "Level 4", "Level 5 (above 4th)"];
        for (int i = 0; i < 5; i++) levels.Add(new LevelRow { Label = names[i], Color = work.LevelColors[i] });
        LevelRows.ItemsSource = levels;

        BuildSensorRows();
        SensorGrid.ItemsSource = rows;
        OrderList.ItemsSource = ordered;

        AutostartBox.IsChecked = SystemIntegration.AutostartEnabled;
        SettingsPath.Text = "Settings file: " + Settings.Store.FilePath;
    }

    // Every usage sensor that exists now, plus saved ones that are missing at the moment
    void BuildSensorRows()
    {
        var current = app.Sensors.Current;
        var saved = work.Sensors.ToDictionary(s => s.SensorId);
        foreach (var info in current.Values.Where(s => s.Selectable).OrderBy(s => SortKey(s.Id), StringComparer.Ordinal))
            rows.Add(Row(info.Id, info.Section, info.Name, saved.GetValueOrDefault(info.Id)));
        foreach (var e in work.Sensors.Where(s => !current.ContainsKey(s.SensorId)))
            rows.Add(Row(e.SensorId, "(not available now)", e.Name, e));

        // the order page starts in the saved order
        foreach (var e in work.Sensors)
            if (rows.FirstOrDefault(r => r.Id == e.SensorId) is { } r) ordered.Add(r);
        RefreshValues();
    }

    // CPU, GPU, memory, disks; "all" first, then numerically (cpu2 before cpu10)
    static string SortKey(string id)
    {
        var group = id.StartsWith("cpu/") ? 0 : id.StartsWith("gpu/") ? 1 : id.StartsWith("memory/") ? 2 : id.StartsWith("disk/") ? 3 : 4;
        var parts = id.Split('/');
        var item = parts.Length > 1 ? (parts[1] == "all" ? "" : Regex.Replace(parts[1], @"\d+", m => m.Value.PadLeft(4, '0'))) : "";
        var metric = Array.IndexOf<string>(["usage", "used", "usedPercent", "usedVram", "free", "freePercent"], parts[^1]);
        return $"{group}/{item}/{(metric < 0 ? 9 : metric)}";
    }

    SensorRow Row(string id, string hardware, string name, SensorEntry? saved)
    {
        var r = new SensorRow
        {
            Id = id,
            Hardware = hardware,
            Name = name,
            FullName = saved?.Name is { Length: > 0 } n ? n : name,
            AutoTag = Tags.AutoTag(id, name),
            Tag = saved?.Tag ?? "",
            Icon = saved?.Icon is { Length: > 0 } ic ? ic : "auto",
        };
        r.SetShow(saved != null);
        r.ShowChanged += () =>
        {
            if (r.Show && !ordered.Contains(r)) ordered.Add(r);
            if (!r.Show) ordered.Remove(r);
        };
        return r;
    }

    public void RefreshValues()
    {
        foreach (var r in rows)
            r.Value = Reading.Of(app.Sensors.Current, r.Id, work).Text;
    }

    void Move(int delta)
    {
        if (OrderList.SelectedItem is not SensorRow r) return;
        var i = ordered.IndexOf(r);
        var j = i + delta;
        if (j < 0 || j >= ordered.Count) return;
        ordered.Move(i, j);
        OrderList.SelectedItem = r;
    }

    void Up_Click(object sender, RoutedEventArgs e) => Move(-1);
    void Down_Click(object sender, RoutedEventArgs e) => Move(1);

    bool Apply()
    {
        // Enter on a text box doesn't move the focus, so push its value first
        if (Keyboard.FocusedElement is TextBox tb) tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();

        work.Sensors = [.. ordered.Select(r => new SensorEntry { SensorId = r.Id, Name = r.FullName, Tag = r.Tag.Trim(), Icon = r.Icon })];
        work.LevelColors = [.. levels.Select(l => l.Color.Trim())];
        work.Thresholds = [.. work.Thresholds.Select(t => Math.Clamp(t, 0, 100)).Order()];
        // same ranges as the Plasma widget's config pages
        work.UpdateRate = Math.Clamp(work.UpdateRate, 1, 60);
        work.GraphMinutes = Math.Clamp(work.GraphMinutes, 1, 120);
        work.GaugeSize = Math.Clamp(work.GaugeSize, 16, 256);
        work.FontSize = Math.Clamp(work.FontSize, 0, 96);
        work.ValueFontSize = Math.Clamp(work.ValueFontSize, 0, 96);
        work.OuterPadding = Math.Clamp(work.OuterPadding, 0, 128);
        work.ItemSpacing = Math.Clamp(work.ItemSpacing, 0, 64);
        work.TagSpacing = Math.Clamp(work.TagSpacing, 0, 32);
        work.ValueSpacing = Math.Clamp(work.ValueSpacing, 0, 64);
        work.GridColumns = Math.Clamp(work.GridColumns, 0, 12);

        // Window positions may have changed while this dialog was open
        var live = app.Settings;
        (work.BarLeft, work.BarTop) = (live.BarLeft, live.BarTop);
        (work.DesktopLeft, work.DesktopTop, work.DesktopWidth, work.DesktopHeight) = (live.DesktopLeft, live.DesktopTop, live.DesktopWidth, live.DesktopHeight);

        var auto = AutostartBox.IsChecked == true;
        if (auto != SystemIntegration.AutostartEnabled && !SystemIntegration.SetAutostart(auto))
        {
            MessageBox.Show(this, "Could not change the autostart entry.", "Usage Peek", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        app.Apply(work.Clone());
        return true;
    }

    void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (Apply()) Close();
    }

    void Apply_Click(object sender, RoutedEventArgs e) => Apply();

    // Swatch button next to a hex text box (the button's Tag is the text box)
    void PickColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: TextBox box } && PickColor(box.Text) is { } hex)
        {
            box.Text = hex;
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        }
    }

    void PickLevelColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: LevelRow row } && PickColor(row.Color) is { } hex) row.Color = hex;
    }

    static string? PickColor(string current)
    {
        var c = Look.Parse(current, Colors.White);
        using var dlg = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(c.R, c.G, c.B) };
        return dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK ? $"#{dlg.Color.R:x2}{dlg.Color.G:x2}{dlg.Color.B:x2}" : null;
    }
}

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null, params string[] also)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        foreach (var a in also) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(a));
    }
}

public sealed class SensorRow : Observable
{
    bool show;
    string tag = "", icon = "auto", value = "";

    public string Id { get; init; } = "";
    public string Hardware { get; init; } = "";
    public string Name { get; init; } = "";
    public string FullName { get; init; } = "";
    public string AutoTag { get; init; } = "";

    public event Action? ShowChanged;

    public bool Show
    {
        get => show;
        set { Set(ref show, value); ShowChanged?.Invoke(); }
    }

    public void SetShow(bool v) => show = v;

    public string Tag { get => tag; set => Set(ref tag, value ?? "", nameof(Tag), nameof(TagEmpty), nameof(OrderLabel)); }
    public bool TagEmpty => tag.Length == 0;
    public string Icon { get => icon; set => Set(ref icon, value ?? "auto"); }
    public string Value { get => value; set => Set(ref this.value, value); }
    public string OrderLabel => $"{(tag.Length > 0 ? tag : AutoTag)}  –  {FullName}";
}

public sealed class LevelRow : Observable
{
    string color = "";
    public string Label { get; init; } = "";
    public string Color { get => color; set => Set(ref color, value); }
}

public sealed class HexBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string s && s.Length > 0 ? Look.Brush(Look.Parse(s, Colors.Transparent)) : Brushes.Transparent;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
