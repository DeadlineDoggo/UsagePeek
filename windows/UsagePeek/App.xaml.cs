using System.IO;
using System.Windows;
using System.Windows.Threading;
using UsagePeek.Core;
using UsagePeek.Tray;
using UsagePeek.Views;

namespace UsagePeek;

public partial class App : Application
{
    const string MutexName = @"Local\UsagePeek.SingleInstance";

    Mutex? mutex;
    UsageService? sensors;
    TrayController? tray;
    BarWindow? bar;
    DesktopWindow? desktop;
    readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    bool firstRun;

    public Settings Settings { get; private set; } = new();
    public UsageService Sensors => sensors!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Already running: one instance is enough
        mutex = new Mutex(true, MutexName, out var isNew);
        if (!isNew && !Acquire(mutex, TimeSpan.Zero))
        {
            mutex.Dispose();
            mutex = null;
            Shutdown();
            return;
        }

        firstRun = !File.Exists(Settings.Store.FilePath);
        Settings = Settings.Store.Load();
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); Save(); };

        sensors = new UsageService(Dispatcher);
        sensors.Updated += OnSensorsUpdated;
        tray = new TrayController(this);
        ApplyAll();
    }

    // A crashed instance leaves the mutex abandoned; we own it then anyway
    static bool Acquire(Mutex m, TimeSpan timeout)
    {
        try { return m.WaitOne(timeout); }
        catch (AbandonedMutexException) { return true; }
    }

    void OnSensorsUpdated()
    {
        if (firstRun)
        {
            firstRun = false;
            Settings.Sensors = DefaultSelection(Sensors.Current);
            Save();
            ApplyAll();
            return;
        }
        Refresh();
    }

    void Refresh()
    {
        tray?.Refresh(Settings, Sensors);
        bar?.Refresh(Settings, Sensors);
        desktop?.Refresh(Settings, Sensors);
    }

    // Re-read every setting: rate, windows, icons
    void ApplyAll()
    {
        Sensors.Configure(Settings.UpdateRate, Settings.GraphMinutes);

        if (Settings.ShowBar) { bar ??= new BarWindow(this); bar.Refresh(Settings, Sensors); bar.Show(); }
        else { bar?.Close(); bar = null; }

        if (Settings.ShowDesktop) { desktop ??= new DesktopWindow(this); desktop.Refresh(Settings, Sensors); desktop.Show(); }
        else { desktop?.Close(); desktop = null; }

        Refresh();
    }

    // Small change from a menu or window move. apply = also redraw windows / icons.
    public void Edit(Action<Settings> change, bool apply)
    {
        change(Settings);
        saveTimer.Stop();
        saveTimer.Start();
        if (apply) ApplyAll();
    }

    public void Toggle(Action<Settings> change) => Edit(change, apply: true);

    void Save()
    {
        try { Settings.Store.Save(Settings); }
        catch (IOException ex) { System.Diagnostics.Debug.WriteLine("UsagePeek save failed: " + ex.Message); }
    }

    public void Quit()
    {
        saveTimer.Stop();
        Save();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        tray?.Dispose();
        sensors?.Dispose();
        try { mutex?.ReleaseMutex(); } catch (ApplicationException) { }
        mutex?.Dispose();
        base.OnExit(e);
    }

    // First start: total CPU, every GPU, RAM and the Windows drive
    static List<SensorEntry> DefaultSelection(IReadOnlyDictionary<string, SensorInfo> current)
    {
        var systemDrive = (Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\").TrimEnd('\\', ':');
        var ids = new List<string> { "cpu/all/usage" };
        ids.AddRange(current.Keys.Where(id => id.StartsWith("gpu/gpu") && id.EndsWith("/usage")).Order());
        ids.Add("memory/physical/usedPercent");
        ids.Add($"disk/{systemDrive}/usedPercent");
        return [.. ids.Where(current.ContainsKey).Select(id => new SensorEntry { SensorId = id, Name = current[id].Name })];
    }
}
