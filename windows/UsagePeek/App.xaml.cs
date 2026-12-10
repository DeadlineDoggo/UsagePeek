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
    const string ShowEventName = @"Local\UsagePeek.ShowSettings";

    Mutex? mutex;
    EventWaitHandle? showEvent;
    UsageService? sensors;
    TrayController? tray;
    BarWindow? bar;
    DesktopWindow? desktop;
    SettingsWindow? settingsWindow;
    readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly UsageLogger logger = new();
    bool firstRun;

    public Settings Settings { get; private set; } = new();
    public UsageService Sensors => sensors!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Already running: ask that instance to open its settings and quit
        mutex = new Mutex(true, MutexName, out var isNew);
        if (!isNew && !Acquire(mutex, TimeSpan.Zero))
        {
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch (WaitHandleCannotBeOpenedException) { }
            mutex.Dispose();
            mutex = null;
            Shutdown();
            return;
        }

        showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        ThreadPool.RegisterWaitForSingleObject(showEvent, (_, _) => Dispatcher.BeginInvoke(ShowSettings), null, -1, false);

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
        logger.Check(Settings, Sensors.Current, DateTime.UtcNow);
        if (firstRun)
        {
            firstRun = false;
            Settings.Sensors = DefaultSelection(Sensors.Current);
            Save();
            ApplyAll();
            ShowSettings();
            return;
        }
        Refresh();
    }

    void Refresh()
    {
        tray?.Refresh(Settings, Sensors);
        bar?.Refresh(Settings, Sensors);
        desktop?.Refresh(Settings, Sensors);
        settingsWindow?.RefreshValues();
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

    // From the settings window
    public void Apply(Settings s)
    {
        Settings = s;
        Save();
        ApplyAll();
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

    public void ShowSettings()
    {
        if (settingsWindow == null)
        {
            settingsWindow = new SettingsWindow(this);
            settingsWindow.Closed += (_, _) => settingsWindow = null;
            settingsWindow.Show();
        }
        if (settingsWindow.WindowState == WindowState.Minimized) settingsWindow.WindowState = WindowState.Normal;
        // Windows refuses to activate a window of a background app: briefly topmost brings it up anyway
        settingsWindow.Topmost = true;
        settingsWindow.Activate();
        settingsWindow.Topmost = false;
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
        showEvent?.Dispose();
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
