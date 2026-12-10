using System.Globalization;
using System.Text.RegularExpressions;

namespace UsagePeek.Core;

// Port of contents/ui/Tags.js. UsageService gives Windows sensors the same KSysGuard-style ids
// (cpu/all/usage, memory/physical/used, disk/C/usedPercent, gpu/gpu0/usedVram …), so the rules are unchanged.
public static partial class Tags
{
    // Glyph names (Rendering/Shapes.cs), in the order shown in the pickers
    public static readonly string[] Glyphs = ["cpu", "gpu", "ram", "swap", "hdd", "ssd", "nvme", "disk", "bolt", "unknown", "point"];

    // Suggest a short tag: CPU, C1.., GPU0, VRAM0, RAM, SWAP, disk name…
    public static string AutoTag(string id, string name)
    {
        Match m;
        if (id.StartsWith("cpu/all")) return "CPU";
        if ((m = CpuCore().Match(id)).Success) return "C" + (int.Parse(m.Groups[1].Value) + 1);
        if ((m = GpuOne().Match(id)).Success) return (m.Groups[2].Value == "usedVram" ? "VRAM" : "GPU") + m.Groups[1].Value;
        if (id.StartsWith("gpu/all")) return id.EndsWith("usedVram") ? "VRAM" : "GPU";
        if (id.StartsWith("memory/physical")) return "RAM";
        if (id.StartsWith("memory/swap")) return "SWAP";
        if (id.StartsWith("disk/all")) return "DISKS";
        if (id.StartsWith("disk/")) return Short(DiskName(name).ToUpperInvariant());
        return Short((name.Split([' ', ':']).FirstOrDefault() ?? "").ToUpperInvariant());
    }

    static string Short(string s) => s[..Math.Min(6, s.Length)];

    // "C: Percentage Used" -> "C"
    public static string DiskName(string name)
    {
        var i = name.IndexOf(':');
        return (i > 0 ? name[..i] : name).Trim();
    }

    // Guess the glyph for a sensor
    public static string AutoIcon(string id, string name)
    {
        if (id.StartsWith("cpu/")) return "cpu";
        if (id.StartsWith("gpu/")) return id.EndsWith("usedVram") ? "ram" : "gpu";
        if (id.StartsWith("memory/swap")) return "swap";
        if (id.StartsWith("memory/")) return "ram";
        if (id.StartsWith("disk/"))
        {
            if (Regex.IsMatch(id + name, "nvme", RegexOptions.IgnoreCase)) return "nvme";
            if (Regex.IsMatch(name, "ssd", RegexOptions.IgnoreCase)) return "ssd";
            return "disk";
        }
        return "unknown";
    }

    // Sensors reporting a byte amount (everything else under memory/ and disk/ is a percentage)
    public static bool IsBytes(string id) => BytesId().IsMatch(id);

    // For a byte sensor, the sensor holding the total (to draw the fill level)
    public static string TotalId(string id) =>
        id.StartsWith("gpu/") ? Regex.Replace(id, "usedVram$", "totalVram") : Regex.Replace(id, "/[^/]+$", "/total");

    public static string FormatBytes(double b)
    {
        string[] u = ["B", "KB", "MB", "GB", "TB"];
        var i = 0;
        while (b >= 1024 && i < u.Length - 1) { b /= 1024; i++; }
        return (b >= 100 || i == 0 ? Math.Round(b).ToString(CultureInfo.InvariantCulture) : b.ToString("0.0", CultureInfo.InvariantCulture)) + " " + u[i];
    }

    [GeneratedRegex(@"^cpu/cpu(\d+)/")]
    private static partial Regex CpuCore();

    [GeneratedRegex(@"^gpu/gpu(\d+)/(usage|usedVram)$")]
    private static partial Regex GpuOne();

    [GeneratedRegex(@"^(memory/(physical|swap)|disk/[^/]+)/(used|free|application|buffer|cache|total)$|^gpu/(all|gpu\d+)/usedVram$")]
    private static partial Regex BytesId();
}
