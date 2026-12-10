using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace UsagePeek.Core;

// Opt-in logging of high usage (port of UsageLogger.qml). While a sensor is at or above the limit:
// an entry at once, then every LogInterval seconds, and one more when it has dropped back.
// Windows has no journal: entries go to the Application event log (source UsagePeek), or to a
// file next to the settings when the source can't be registered (needs administrator rights once).
public sealed class UsageLogger
{
    public const string Source = "UsagePeek";
    const double Hysteresis = 2;   // percentage points below the limit before the alert resets

    sealed class State
    {
        public bool Alerting;
        public DateTime LastLog;
        public double Peak;
    }

    readonly Dictionary<string, State> states = [];
    readonly Action<bool, string> write;

    // write(warning, message); defaults to the event log with the file fallback
    public UsageLogger(Action<bool, string>? write = null) => this.write = write ?? Write;

    public static string FilePath => Path.Combine(Settings.Store.Dir, "usage.log");

    // Called after every sensor poll
    public void Check(Settings cfg, IReadOnlyDictionary<string, SensorInfo> current, DateTime now)
    {
        if (!cfg.LogEnabled)
        {
            states.Clear();
            return;
        }
        var limit = cfg.LogThreshold;
        foreach (var id in states.Keys.Except(cfg.Sensors.Select(s => s.SensorId)).ToList()) states.Remove(id);

        foreach (var e in cfg.Sensors)
        {
            // Percent sensors give 0..100 directly; byte sensors are divided by their total.
            // Missing sensor or unknown total: keep the state until it comes back.
            var t = UsageService.Percent(current, e.SensorId);
            if (double.IsNaN(t)) continue;
            if (!states.TryGetValue(e.SensorId, out var st)) states[e.SensorId] = st = new State();
            var label = e.Name.Length > 0 ? e.Name : e.SensorId;

            if (t >= limit)
            {
                st.Peak = Math.Max(st.Peak, t);
                if (!st.Alerting || now - st.LastLog >= TimeSpan.FromSeconds(cfg.LogInterval))
                {
                    write(true, Inv($"{label} ({e.SensorId}) at {t:0.0}%, over the {limit}% limit"));
                    st.Alerting = true;
                    st.LastLog = now;
                }
            }
            else if (st.Alerting && t < limit - Hysteresis)
            {
                write(false, Inv($"{label} ({e.SensorId}) back to {t:0.0}% (peak {st.Peak:0.0}%)"));
                st.Alerting = false;
                st.Peak = 0;
            }
        }
    }

    static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    // Rare (at most once per interval and sensor), so the source is looked up every time: it may get
    // registered while we run (settings applied as administrator)
    static void Write(bool warning, string message)
    {
        if (RegisterSource())
        {
            try
            {
                EventLog.WriteEntry(Source, message, warning ? EventLogEntryType.Warning : EventLogEntryType.Information, warning ? 1 : 2);
                return;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("UsagePeek event log failed: " + ex.Message);
            }
        }
        try
        {
            Directory.CreateDirectory(Settings.Store.Dir);
            File.AppendAllText(FilePath, Inv($"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {(warning ? "warning" : "notice ")}  {message}{Environment.NewLine}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine("UsagePeek log failed: " + ex.Message);
        }
    }

    // Registering an event source needs administrator rights, once; afterwards anyone may write to it.
    // Without them SourceExists may throw too (it searches the Security log).
    public static bool RegisterSource()
    {
        try
        {
            if (EventLog.SourceExists(Source)) return true;
            if (!SystemIntegration.IsAdmin) return false;
            EventLog.CreateEventSource(Source, "Application");
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
