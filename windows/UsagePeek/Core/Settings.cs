using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UsagePeek.Core;

// One selected sensor (same fields as the "sensors" JSON of the Plasma widget)
public sealed class SensorEntry
{
    public string SensorId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Tag { get; set; } = "";
    public string Icon { get; set; } = "auto";
}

// Mirrors contents/config/main.xml of the Plasma widget, plus Windows-only options at the end
public sealed class Settings
{
    public List<Preset> Presets { get; set; } = [];
    public List<SensorEntry> Sensors { get; set; } = [];
    public string DisplayMode { get; set; } = "circle";   // circle, topbar, line, icon, text
    public bool ShowTag { get; set; } = true;
    public string TagPosition { get; set; } = "top";      // top, bottom, left, right
    public int OuterPadding { get; set; } = 0;             // px before and after the row of sensors
    public int ItemSpacing { get; set; } = 8;
    public int TagSpacing { get; set; } = 4;
    public string IconColor { get; set; } = "#8a93a8";
    public string FillColorMode { get; set; } = "level";  // level, custom
    public string FillColor { get; set; } = "#ff7043";
    public string FillDirection { get; set; } = "up";     // up, side
    public bool ShowValue { get; set; } = true;
    public string ValuePosition { get; set; } = "below";  // below, side (bar modes)
    public int ValueSpacing { get; set; } = 4;
    public int ValueFontSize { get; set; } = 0;            // corner value of the icon mode, 0 = automatic
    public string ValueCorner { get; set; } = "br";       // br, bl, tr, tl (icon mode)
    public string DesktopMode { get; set; } = "graph";    // graph, grid
    public bool ShowTitle { get; set; } = true;
    public int GraphMinutes { get; set; } = 5;
    public bool GraphFill { get; set; } = true;
    public int GridColumns { get; set; } = 0;              // 0 = automatic
    public bool ScaleGauges { get; set; } = true;
    public bool ShowName { get; set; } = true;
    public int UpdateRate { get; set; } = 2;
    public List<int> Thresholds { get; set; } = [50, 70, 85, 95];
    public List<string> LevelColors { get; set; } = ["#4caf50", "#cddc39", "#ffc107", "#ff7043", "#e53935"];
    public bool UseCustomTextColor { get; set; } = false;
    public string TextColor { get; set; } = "#ffffff";
    public int FontSize { get; set; } = 0;                 // 0 = system default
    public int GaugeSize { get; set; } = 48;
    public bool LogEnabled { get; set; } = false;          // log high usage (event log)
    public int LogThreshold { get; set; } = 95;            // % of capacity
    public int LogInterval { get; set; } = 60;             // s between entries while still high

    // ---- Windows only ----
    public bool TrayIcons { get; set; } = true;            // one notification-area icon per sensor
    public string TrayMode { get; set; } = "text";         // text, circle, bar, icon
    public bool TrayShowTag { get; set; } = true;          // show the sensor tag (CPU, RAM …) as its own tray icon
    public string TrayTagPosition { get; set; } = "left";  // left = tag icon before the value icon, right = after
    public string TrayFillDirection { get; set; } = "up";  // up, side (hardware icon mode)
    public bool TrayBackground { get; set; } = false;      // dark rounded plate behind the tray icon
    public bool ShowBar { get; set; } = true;              // floating bar (the "panel")
    public bool BarVertical { get; set; } = false;
    public bool BarTopmost { get; set; } = true;
    public bool BarLocked { get; set; } = false;
    public int BarOpacity { get; set; } = 70;              // background opacity, %
    public double BarLeft { get; set; } = double.NaN;
    public double BarTop { get; set; } = double.NaN;
    public bool ShowDesktop { get; set; } = false;         // desktop widget (graph / grid)
    public bool DesktopLocked { get; set; } = false;
    public int DesktopOpacity { get; set; } = 70;
    public double DesktopLeft { get; set; } = double.NaN;
    public double DesktopTop { get; set; } = double.NaN;
    public double DesktopWidth { get; set; } = 360;
    public double DesktopHeight { get; set; } = 280;

    public Settings Clone()
    {
        var c = JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(this, Store.Json), Store.Json)!;
        // preset values come back as JsonElement
        c.Presets = [.. c.Presets.Select(Core.Presets.Clean)];
        return c;
    }

    public static class Store
    {
        internal static readonly JsonSerializerOptions Json = new()
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        };

        public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UsagePeek");
        public static string FilePath => Path.Combine(Dir, "settings.json");

        public static Settings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    return Normalize(JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new());
            }
            catch (Exception)
            {
                // Broken file: keep a copy and start from the defaults
                try { File.Copy(FilePath, FilePath + ".bak", true); } catch (IOException) { }
            }
            return new Settings();
        }

        public static void Save(Settings s)
        {
            Directory.CreateDirectory(Dir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(s, Json));
            File.Move(tmp, FilePath, true);
        }

        // Old or hand-edited files may miss list entries or hold out-of-range numbers
        static Settings Normalize(Settings s)
        {
            var d = new Settings();
            if (s.Thresholds is not { Count: 4 }) s.Thresholds = d.Thresholds;
            if (s.LevelColors is not { Count: 5 }) s.LevelColors = d.LevelColors;
            s.Sensors ??= [];
            s.Presets = [.. (s.Presets ?? []).Where(p => p != null).Select(Core.Presets.Clean)];
            s.UpdateRate = Math.Clamp(s.UpdateRate, 1, 60);
            s.LogThreshold = Math.Clamp(s.LogThreshold, 50, 100);
            s.LogInterval = Math.Clamp(s.LogInterval, 5, 3600);
            return s;
        }
    }
}
