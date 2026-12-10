using System.IO;
using System.Windows.Threading;
using LibreHardwareMonitor.Hardware;

namespace UsagePeek.Core;

// One usage sensor under a KSysGuard-style id (cpu/all/usage, memory/physical/used, disk/C/usedPercent …).
// Value is a percentage, or a byte amount for the ids Tags.IsBytes accepts.
// Selectable = false for the totals: they only tell how full a byte sensor is.
public sealed record SensorInfo(string Id, string Section, string Name, double Value, bool Selectable = true);

// Polls LibreHardwareMonitor (CPU, GPU, memory) and the fixed drives on a worker thread and publishes
// snapshots on the UI thread. Keeps a short history (in %) of every sensor for the graph.
// None of this needs administrator rights.
public sealed class UsageService : IDisposable
{
    const double MB = 1024.0 * 1024, GB = MB * 1024;

    // Video memory as LibreHardwareMonitor names it, best first: NVIDIA / AMD, then what Direct3D sees
    // (integrated GPUs only have shared system memory)
    static readonly (string Used, string Total, string Label)[] VramSensors =
    [
        ("GPU Memory Used", "GPU Memory Total", "Video Memory Used"),
        ("D3D Dedicated Memory Used", "D3D Dedicated Memory Total", "Video Memory Used"),
        ("D3D Shared Memory Used", "D3D Shared Memory Total", "Shared Video Memory Used"),
    ];

    readonly Computer computer = new()
    {
        IsCpuEnabled = true,
        IsGpuEnabled = true,
        IsMemoryEnabled = true,
    };
    readonly Dispatcher ui;
    readonly Lock gate = new();
    readonly Dictionary<string, List<double>> history = [];
    Timer? timer;
    bool opened, disposed;
    int maxPoints = 150;

    public IReadOnlyDictionary<string, SensorInfo> Current { get; private set; } = new Dictionary<string, SensorInfo>();
    public bool Ready { get; private set; }

    // Raised on the UI thread after every poll
    public event Action? Updated;

    public UsageService(Dispatcher ui) => this.ui = ui;

    // Starts polling, or changes the rate / history length later
    public void Configure(int rateSeconds, int graphMinutes)
    {
        rateSeconds = Math.Max(1, rateSeconds);
        maxPoints = Math.Max(10, (int)Math.Round(graphMinutes * 60.0 / rateSeconds));
        timer ??= new Timer(_ => Poll());
        timer.Change(TimeSpan.Zero, TimeSpan.FromSeconds(rateSeconds));
    }

    public double Value(string id) => Current.TryGetValue(id, out var s) ? s.Value : double.NaN;

    public double Percent(string id) => Percent(Current, id);

    // 0..100 for a percent sensor; a byte sensor divided by its total. NaN when missing or the total is unknown.
    public static double Percent(IReadOnlyDictionary<string, SensorInfo> current, string id)
    {
        if (!current.TryGetValue(id, out var s)) return double.NaN;
        if (!Tags.IsBytes(id)) return s.Value;
        return current.TryGetValue(Tags.TotalId(id), out var t) && t.Value > 0 ? s.Value / t.Value * 100 : double.NaN;
    }

    // Copy of the history of one sensor in %, oldest first (NaN = no value at that time)
    public double[] History(string id)
    {
        lock (gate) return history.TryGetValue(id, out var h) ? [.. h] : [];
    }

    public int MaxPoints => maxPoints;

    void Poll()
    {
        // Timer callbacks may overlap when the hardware is slow; skip instead of queueing
        if (!gate.TryEnter()) return;
        try
        {
            if (disposed) return;
            if (!opened) { computer.Open(); opened = true; }
            foreach (var hw in computer.Hardware) Update(hw);

            var found = new Dictionary<string, SensorInfo>();
            ReadCpus(found);
            ReadGpus(found);
            ReadMemory(found);
            ReadDisks(found);

            foreach (var id in history.Keys.Union(found.Values.Where(s => s.Selectable).Select(s => s.Id)).ToList())
            {
                if (!history.TryGetValue(id, out var h)) history[id] = h = [];
                // like UsageChart.qml: a byte sensor without a total is drawn at 0
                var p = double.NaN;
                if (found.ContainsKey(id)) { p = Percent(found, id); if (double.IsNaN(p)) p = 0; }
                h.Add(p);
                if (h.Count > maxPoints) h.RemoveRange(0, h.Count - maxPoints);
            }

            ui.BeginInvoke(() =>
            {
                Current = found;
                Ready = true;
                Updated?.Invoke();
            });
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("UsagePeek poll failed: " + ex);
        }
        finally
        {
            gate.Exit();
        }
    }

    static void Update(IHardware hw)
    {
        hw.Update();
        foreach (var sub in hw.SubHardware) Update(sub);
    }

    static double Read(IHardware hw, SensorType type, params string[] names)
    {
        foreach (var name in names)
            if (hw.Sensors.FirstOrDefault(s => s.SensorType == type && s.Name == name)?.Value is { } v && !float.IsNaN(v))
                return v;
        return double.NaN;
    }

    static void Add(Dictionary<string, SensorInfo> into, string id, string section, string name, double value, bool selectable = true)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return;
        into[id] = new SensorInfo(id, section, name, value, selectable);
    }

    // cpu/all/usage = "CPU Total"; cpu/cpuN/usage = the N-th logical processor ("CPU Core #1 Thread #2" …),
    // numbered across all CPU packages like KSysGuard does
    void ReadCpus(Dictionary<string, SensorInfo> into)
    {
        var totals = new List<double>();
        var n = 0;
        foreach (var hw in computer.Hardware.Where(h => h.HardwareType == HardwareType.Cpu))
        {
            var total = Read(hw, SensorType.Load, "CPU Total");
            if (!double.IsNaN(total)) totals.Add(total);
            foreach (var s in hw.Sensors.Where(s => s.SensorType == SensorType.Load && s.Name.StartsWith("CPU Core #")).OrderBy(s => s.Index))
            {
                if (s.Value is { } v) Add(into, $"cpu/cpu{n}/usage", "CPU", $"{s.Name[4..]} Usage", v);
                n++;
            }
        }
        if (totals.Count > 0) Add(into, "cpu/all/usage", "CPU", "Total Usage", totals.Average());
    }

    // gpu/gpuN in LibreHardwareMonitor's order. Usage = "GPU Core" (NVIDIA, AMD) or the Direct3D 3D engine (Intel).
    // gpu/all: average usage, summed video memory.
    void ReadGpus(Dictionary<string, SensorInfo> into)
    {
        var n = 0;
        var usages = new List<double>();
        double usedSum = 0, totalSum = 0;
        bool anyVram = false, allTotals = true;
        foreach (var hw in computer.Hardware.Where(h => h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel))
        {
            var id = $"gpu/gpu{n++}";
            var usage = Read(hw, SensorType.Load, "GPU Core", "D3D 3D");
            if (!double.IsNaN(usage))
            {
                Add(into, $"{id}/usage", "GPU", $"{hw.Name}: Usage", usage);
                usages.Add(usage);
            }

            // the first pair with both values, else the first with a used value (no fill then)
            var vram = VramSensors
                .Select(p => (p.Label, Used: Read(hw, SensorType.SmallData, p.Used), Total: Read(hw, SensorType.SmallData, p.Total)))
                .Where(p => !double.IsNaN(p.Used))
                .OrderBy(p => double.IsNaN(p.Total) ? 1 : 0)
                .FirstOrDefault();
            if (vram.Label == null) continue;
            Add(into, $"{id}/usedVram", "GPU", $"{hw.Name}: {vram.Label}", vram.Used * MB);
            Add(into, $"{id}/totalVram", "GPU", $"{hw.Name}: Video Memory Total", vram.Total * MB, selectable: false);
            anyVram = true;
            usedSum += vram.Used * MB;
            if (double.IsNaN(vram.Total)) allTotals = false; else totalSum += vram.Total * MB;
        }
        if (usages.Count > 0) Add(into, "gpu/all/usage", "GPU", "All GPUs: Usage", usages.Average());
        if (anyVram)
        {
            Add(into, "gpu/all/usedVram", "GPU", "All GPUs: Video Memory Used", usedSum);
            if (allTotals) Add(into, "gpu/all/totalVram", "GPU", "All GPUs: Video Memory Total", totalSum, selectable: false);
        }
    }

    // memory/physical = RAM. memory/swap = Windows "virtual memory", i.e. the commit charge (RAM + page file):
    // Windows has no separate swap figure like Linux.
    void ReadMemory(Dictionary<string, SensorInfo> into)
    {
        foreach (var hw in computer.Hardware.Where(h => h.HardwareType == HardwareType.Memory))
        {
            var swap = hw.Identifier.ToString() == "/vram" || hw.Name.Contains("Virtual", StringComparison.OrdinalIgnoreCase);
            var key = swap ? "memory/swap" : "memory/physical";
            var what = swap ? "Virtual Memory" : "Physical Memory";
            var used = Read(hw, SensorType.Data, "Memory Used", "Virtual Memory Used") * GB;
            var free = Read(hw, SensorType.Data, "Memory Available", "Virtual Memory Available") * GB;
            var total = used + free;
            var load = Read(hw, SensorType.Load, "Memory", "Virtual Memory");
            if (double.IsNaN(load) && total > 0) load = used / total * 100;

            Add(into, $"{key}/used", "Memory", $"Used {what}", used);
            Add(into, $"{key}/free", "Memory", $"Free {what}", free);
            Add(into, $"{key}/total", "Memory", $"Total {what}", total, selectable: false);
            Add(into, $"{key}/usedPercent", "Memory", $"Used {what} Percentage", load);
            Add(into, $"{key}/freePercent", "Memory", $"Free {what} Percentage", 100 - load);
        }
    }

    // disk/<letter>/… for every fixed drive (the Windows counterpart of a mount point), disk/all for all of them
    static void ReadDisks(Dictionary<string, SensorInfo> into)
    {
        double allTotal = 0, allFree = 0;
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                // check the type first: IsReady on a dead network drive can block for a long time
                if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                double total = d.TotalSize, free = d.AvailableFreeSpace;
                if (total <= 0) continue;
                var letter = d.Name.TrimEnd('\\', ':');
                var section = d.VolumeLabel is { Length: > 0 } label ? $"Disk {letter}: {label}" : $"Disk {letter}:";
                AddDisk(into, $"disk/{letter}", section, $"{letter}:", total, free);
                allTotal += total;
                allFree += free;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // drive went away between listing and reading
            }
        }
        if (allTotal > 0) AddDisk(into, "disk/all", "Disks", "All Disks:", allTotal, allFree);
    }

    static void AddDisk(Dictionary<string, SensorInfo> into, string id, string section, string prefix, double total, double free)
    {
        var used = total - free;
        Add(into, $"{id}/used", section, $"{prefix} Used Space", used);
        Add(into, $"{id}/usedPercent", section, $"{prefix} Percentage Used", used / total * 100);
        Add(into, $"{id}/free", section, $"{prefix} Free Space", free);
        Add(into, $"{id}/freePercent", section, $"{prefix} Percentage Free", free / total * 100);
        Add(into, $"{id}/total", section, $"{prefix} Total Space", total, selectable: false);
    }

    public void Dispose()
    {
        timer?.Dispose();
        lock (gate)
        {
            disposed = true;
            if (opened) computer.Close();
        }
    }
}
