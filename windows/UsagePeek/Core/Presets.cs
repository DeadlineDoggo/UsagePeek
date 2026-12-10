using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace UsagePeek.Core;

// A saved look: the appearance settings and, optionally, the sensor list. Same shape as the
// "presets" JSON of the Plasma widget; the values keep the Plasma types (thresholds and level
// colours as comma-separated strings), so preset files move freely between Linux and Windows.
public sealed class Preset
{
    public string Name { get; set; } = "";
    public Dictionary<string, object> Settings { get; set; } = [];
    public List<SensorEntry>? Sensors { get; set; }
}

// Port of contents/ui/Presets.js: the stored keys, validation, and the small YAML subset used for
// preset files (maps, lists, scalars)
public static partial class Presets
{
    // Settings a preset stores, in file order: name -> type (s = string, b = bool, i = int, c = colour)
    public static readonly (string Key, char Type)[] Keys =
    [
        ("displayMode", 's'), ("showTag", 'b'), ("tagPosition", 's'), ("itemSpacing", 'i'), ("outerPadding", 'i'), ("tagSpacing", 'i'),
        ("iconColor", 'c'), ("fillColorMode", 's'), ("fillColor", 'c'), ("fillDirection", 's'),
        ("showValue", 'b'), ("valuePosition", 's'), ("valueSpacing", 'i'), ("valueFontSize", 'i'), ("valueCorner", 's'),
        ("showName", 'b'), ("updateRate", 'i'), ("thresholds", 's'), ("levelColors", 's'),
        ("useCustomTextColor", 'b'), ("textColor", 'c'), ("fontSize", 'i'), ("gaugeSize", 'i'),
    ];

    static PropertyInfo Prop(string key) => typeof(Settings).GetProperty(char.ToUpperInvariant(key[0]) + key[1..])!;

    // ---- presets <-> settings ----

    // Snapshot of the current settings
    public static Preset Snapshot(Settings s, string name, bool withSensors)
    {
        var p = new Preset { Name = name };
        foreach (var (k, _) in Keys)
            p.Settings[k] = k switch
            {
                "thresholds" => string.Join(",", s.Thresholds),
                "levelColors" => string.Join(",", s.LevelColors),
                _ => Prop(k).GetValue(s)!,
            };
        if (withSensors) p.Sensors = [.. s.Sensors.Select(Copy)];
        return p;
    }

    // Write the preset's values into the settings; keys it doesn't have stay as they are
    public static void Apply(Preset p, Settings target)
    {
        foreach (var (k, type) in Keys)
        {
            if (!p.Settings.TryGetValue(k, out var raw) || Coerce(type, raw) is not { } v) continue;
            switch (k)
            {
                case "thresholds":
                    var t = ((string)v).Split(',').Select(x => double.TryParse(x.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN).ToList();
                    if (t.Count == 4 && !t.Any(double.IsNaN)) target.Thresholds = [.. t.Select(d => (int)Math.Floor(d + 0.5))];
                    break;
                case "levelColors":
                    var c = ((string)v).Split(',').Select(x => x.Trim()).ToList();
                    if (c.Count == 5) target.LevelColors = c;
                    break;
                default:
                    Prop(k).SetValue(target, v);
                    break;
            }
        }
        if (p.Sensors != null) target.Sensors = [.. p.Sensors.Select(Copy)];
    }

    static SensorEntry Copy(SensorEntry e) => new() { SensorId = e.SensorId, Name = e.Name, Tag = e.Tag, Icon = e.Icon };

    // ---- validation (Presets.js coerce / sanitize) ----

    // A value of the given type, or null when it can't be one (the key is then skipped)
    public static object? Coerce(char type, object? raw)
    {
        var v = Plain(raw);
        switch (type)
        {
            case 'b':
                return v is true || v is "true";
            case 'i':
                var n = Number(v);
                return double.IsNaN(n) ? null : (int)Math.Clamp(Math.Floor(n + 0.5), int.MinValue, int.MaxValue);
            case 'c':
                var s = Str(v);
                return ColorRe().IsMatch(s) ? s : null;
            default:
                return v == null ? null : Str(v);
        }
    }

    // Keep only known settings with the right type, and well-formed sensors
    public static Preset Sanitize(object? obj)
    {
        if (Plain(obj) is not Dictionary<string, object?> map) throw new FormatException("expected a mapping at the top level");
        var name = map.GetValueOrDefault("name");
        var p = new Preset { Name = Truthy(name) ? Str(Plain(name)) : "Imported preset" };
        var src = Plain(map.GetValueOrDefault("settings")) as Dictionary<string, object?> ?? [];
        foreach (var (k, type) in Keys)
            if (src.TryGetValue(k, out var raw) && Coerce(type, raw) is { } v)
                p.Settings[k] = v;
        if (Plain(map.GetValueOrDefault("sensors")) is List<object?> list)
        {
            p.Sensors = [];
            foreach (var item in list)
            {
                if (Plain(item) is not Dictionary<string, object?> s || !Truthy(s.GetValueOrDefault("sensorId"))) continue;
                var id = Str(Plain(s["sensorId"]));
                var e = new SensorEntry { SensorId = id, Name = Plain(s.GetValueOrDefault("name")) is { } nm ? Str(nm) : id };
                if (Plain(s.GetValueOrDefault("tag")) is { } tag) e.Tag = Str(tag);
                if (Truthy(s.GetValueOrDefault("icon"))) e.Icon = Str(Plain(s["icon"]));
                p.Sensors.Add(e);
            }
        }
        if (p.Settings.Count == 0 && p.Sensors == null) throw new FormatException("no known settings or sensors found");
        return p;
    }

    // Presets loaded from settings.json hold JsonElements: turn them into plain values again
    public static Preset Clean(Preset p)
    {
        var settings = new Dictionary<string, object>();
        foreach (var (k, type) in Keys)
            if (p.Settings?.TryGetValue(k, out var raw) == true && Coerce(type, raw) is { } v)
                settings[k] = v;
        p.Settings = settings;
        p.Name ??= "";
        return p;
    }

    // ---- JavaScript-like value handling ----

    // JsonElement -> string / double / bool / null / list / map
    static object? Plain(object? v) => v is JsonElement j ? j.ValueKind switch
    {
        JsonValueKind.String => j.GetString(),
        JsonValueKind.Number => j.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Array => j.EnumerateArray().Select(x => Plain(x)).ToList(),
        JsonValueKind.Object => j.EnumerateObject().ToDictionary(x => x.Name, x => Plain(x.Value)),
        _ => null,
    } : v is int i ? (double)i : v;

    // String(v)
    static string Str(object? v) => v switch
    {
        null => "null",
        string s => s,
        bool b => b ? "true" : "false",
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        int i => i.ToString(CultureInfo.InvariantCulture),
        _ => v.ToString() ?? "",
    };

    // Number(v)
    static double Number(object? v) => v switch
    {
        null => 0,
        bool b => b ? 1 : 0,
        double d => d,
        int i => i,
        string s when s.Trim().Length == 0 => 0,
        string s => double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN,
        _ => double.NaN,
    };

    static bool Truthy(object? v) => Plain(v) switch
    {
        null => false,
        bool b => b,
        double d => d != 0 && !double.IsNaN(d),
        string s => s.Length > 0,
        _ => true,
    };

    // ---- YAML (the small subset used for presets: maps, lists, scalars) ----

    static string ScalarOut(object? v) => Plain(v) switch
    {
        bool b => b ? "true" : "false",
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        var x => Quote(Str(x)),   // JSON strings are valid YAML double-quoted scalars
    };

    // JSON.stringify of a string
    static string Quote(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (var ch in s)
        {
            switch (ch)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4"));
                    else sb.Append(ch);
                    break;
            }
        }
        return sb.Append('"').ToString();
    }

    public static string ToYaml(Preset p)
    {
        var y = new StringBuilder("# Usage Peek preset\nname: " + ScalarOut(p.Name) + "\nsettings:\n");
        foreach (var (k, _) in Keys)
            if (p.Settings.TryGetValue(k, out var v)) y.Append("  ").Append(k).Append(": ").Append(ScalarOut(v)).Append('\n');
        if (p.Sensors != null)
        {
            if (p.Sensors.Count == 0) return y.Append("sensors: []\n").ToString();
            y.Append("sensors:\n");
            foreach (var s in p.Sensors)
            {
                y.Append("  - sensorId: ").Append(ScalarOut(s.SensorId)).Append("\n    name: ").Append(ScalarOut(s.Name)).Append('\n');
                y.Append("    tag: ").Append(ScalarOut(s.Tag)).Append('\n');
                if (s.Icon.Length > 0) y.Append("    icon: ").Append(ScalarOut(s.Icon)).Append('\n');
            }
        }
        return y.ToString();
    }

    public static Preset FromYaml(string text) => Sanitize(ParseYaml(text));

    static object? ScalarIn(string s)
    {
        s = s.Trim();
        Match m;
        if ((m = DoubleQuoted().Match(s)).Success)
        {
            try { return JsonSerializer.Deserialize<string>("\"" + m.Groups[1].Value + "\""); }
            catch (JsonException) { throw new FormatException("bad escape in " + s); }
        }
        if ((m = SingleQuoted().Match(s)).Success) return m.Groups[1].Value.Replace("''", "'");
        s = TrailingComment().Replace(s, "");
        if (s == "[]") return new List<object?>();
        if (s == "true") return true;
        if (s == "false") return false;
        if (s is "null" or "~" or "") return null;
        if (Integer().IsMatch(s)) return double.Parse(s, CultureInfo.InvariantCulture);
        return s;
    }

    sealed class Line(int indent, string text)
    {
        public int Indent = indent;
        public string Text = text;
    }

    public static object? ParseYaml(string text)
    {
        var lines = new List<Line>();
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            if (BlankOrComment().IsMatch(raw)) continue;
            if (raw.Contains('\t') && LeadingTab().IsMatch(raw)) throw new FormatException("tabs are not allowed for indentation");
            lines.Add(new Line(raw.Length - raw.TrimStart(' ').Length, raw.Trim()));
        }
        var pos = 0;
        bool IsSeq(Line l) => l.Text == "-" || l.Text.StartsWith("- ");
        object? Block(int indent) => IsSeq(lines[pos]) ? Seq(indent) : Map(indent);

        Dictionary<string, object?> Map(int indent)
        {
            var obj = new Dictionary<string, object?>();
            while (pos < lines.Count && lines[pos].Indent == indent && !IsSeq(lines[pos]))
            {
                var m = MapLine().Match(lines[pos].Text);
                if (!m.Success) throw new FormatException("cannot read line: " + lines[pos].Text);
                var key = m.Groups[1].Value.StartsWith('"') ? (string)ScalarIn(m.Groups[1].Value)! : m.Groups[1].Value.Trim();
                pos++;
                if (!m.Groups[2].Success || m.Groups[2].Value.Trim() == "")
                    obj[key] = pos < lines.Count && lines[pos].Indent > indent ? Block(lines[pos].Indent) : null;
                else obj[key] = ScalarIn(m.Groups[2].Value);
            }
            return obj;
        }

        List<object?> Seq(int indent)
        {
            var arr = new List<object?>();
            while (pos < lines.Count && lines[pos].Indent == indent && IsSeq(lines[pos]))
            {
                var rest = lines[pos].Text[1..].TrimStart();
                var col = indent + (lines[pos].Text.Length - rest.Length);
                if (rest == "")
                {
                    pos++;
                    arr.Add(pos < lines.Count && lines[pos].Indent > indent ? Block(lines[pos].Indent) : null);
                }
                else if (SeqMapStart().IsMatch(rest))
                {
                    lines[pos] = new Line(col, rest);   // "- key: v" opens a mapping at the column after the dash
                    arr.Add(Map(col));
                }
                else { arr.Add(ScalarIn(rest)); pos++; }
            }
            return arr;
        }

        if (lines.Count == 0) throw new FormatException("the file is empty");
        var result = Block(lines[0].Indent);
        if (pos < lines.Count) throw new FormatException("unexpected content: " + lines[pos].Text);
        return result;
    }

    [GeneratedRegex("^#([0-9a-fA-F]{6}|[0-9a-fA-F]{8})$")]
    private static partial Regex ColorRe();

    [GeneratedRegex(@"^""((?:[^""\\]|\\.)*)""\s*(?:#.*)?$")]
    private static partial Regex DoubleQuoted();

    [GeneratedRegex(@"^'((?:[^']|'')*)'\s*(?:#.*)?$")]
    private static partial Regex SingleQuoted();

    [GeneratedRegex(@"\s+#.*$")]
    private static partial Regex TrailingComment();

    [GeneratedRegex(@"^-?\d+$")]
    private static partial Regex Integer();

    [GeneratedRegex(@"^\s*(#.*)?$")]
    private static partial Regex BlankOrComment();

    [GeneratedRegex(@"^\s*\t")]
    private static partial Regex LeadingTab();

    [GeneratedRegex(@"^(""(?:[^""\\]|\\.)*""|[^:]+?):(?:\s+(.*))?$")]
    private static partial Regex MapLine();

    [GeneratedRegex(@"^(""(?:[^""\\]|\\.)*""|[^""'\s\[][^:]*?):(\s|$)")]
    private static partial Regex SeqMapStart();
}
