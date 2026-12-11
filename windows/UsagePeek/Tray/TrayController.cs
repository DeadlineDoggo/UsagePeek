using System.Windows.Forms;
using UsagePeek.Core;
using UsagePeek.Rendering;

namespace UsagePeek.Tray;

// Notification-area icons: one per selected sensor, or the app icon when none is visible
public sealed class TrayController : IDisposable
{
    readonly App app;
    readonly ContextMenuStrip menu = new();
    readonly ToolStripMenuItem barItem, desktopItem;
    readonly NotifyIcon appIcon;
    readonly List<(string Id, NotifyIcon Value, NotifyIcon? Tag)> sensorIcons = [];
    string signature = "";

    public TrayController(App app)
    {
        this.app = app;
        menu.Items.Add("Settings…", null, (_, _) => app.ShowSettings()).Font = new System.Drawing.Font(menu.Font, System.Drawing.FontStyle.Bold);
        menu.Items.Add(new ToolStripSeparator());
        barItem = new ToolStripMenuItem("Floating bar", null, (_, _) => app.Toggle(s => s.ShowBar = !s.ShowBar));
        desktopItem = new ToolStripMenuItem("Desktop widget", null, (_, _) => app.Toggle(s => s.ShowDesktop = !s.ShowDesktop));
        menu.Items.Add(barItem);
        menu.Items.Add(desktopItem);
        menu.Items.Add(new ToolStripSeparator());
        var quit = menu.Items.Add(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "sk" ? "Ukončiť" : "Quit", null, (_, _) => app.Quit());
        quit.ForeColor = System.Drawing.Color.FromArgb(0xda, 0x44, 0x53);
        menu.Opening += (_, _) =>
        {
            barItem.Checked = app.Settings.ShowBar;
            desktopItem.Checked = app.Settings.ShowDesktop;
        };

        appIcon = Create("Usage Peek");
        appIcon.Icon = TrayIconRenderer.AppIcon();
    }

    NotifyIcon Create(string text)
    {
        var n = new NotifyIcon { Text = Trim(text), ContextMenuStrip = menu };
        n.MouseDoubleClick += (_, e) => { if (e.Button == MouseButtons.Left) app.ShowSettings(); };
        return n;
    }

    public void Refresh(Settings cfg, UsageService svc)
    {
        var wanted = cfg.TrayIcons ? cfg.Sensors : [];

        // Re-create only when the list or order changes: Windows remembers which icons the user
        // pinned to the taskbar, and new icons may land in the overflow again
        var tagFirst = cfg.TrayTagPosition != "right";
        var sig = $"{cfg.TrayShowTag}/{tagFirst}/" + string.Join("|", wanted.Select(e => e.SensorId));
        if (sig != signature)
        {
            foreach (var (_, value, tagIcon) in sensorIcons) { Dispose(value); if (tagIcon != null) Dispose(tagIcon); }
            sensorIcons.Clear();
            foreach (var e in wanted)
            {
                NotifyIcon? t = null, v;
                if (cfg.TrayShowTag && tagFirst) t = Create(e.Name);
                v = Create(e.Name);
                if (cfg.TrayShowTag && !tagFirst) t = Create(e.Name);
                sensorIcons.Add((e.SensorId, v, t));
            }
            signature = sig;
        }

        var anyVisible = false;
        for (int i = 0; i < wanted.Count; i++)
        {
            var e = wanted[i];
            var (_, icon, tagIcon) = sensorIcons[i];
            var r = Reading.Of(svc.Current, e.SensorId, cfg);
            if (!r.Valid)
            {
                icon.Visible = false;
                if (tagIcon != null) tagIcon.Visible = false;
                continue;
            }
            var name = e.Name.Length > 0 ? e.Name : svc.Current[e.SensorId].Name;
            var glyph = e.Icon is "auto" or "" ? Tags.AutoIcon(e.SensorId, name) : e.Icon;
            var tag = e.Tag.Length > 0 ? e.Tag : Tags.AutoTag(e.SensorId, name);
            var tip = Trim($"{tag}  {r.Text}\n{name}");
            var old = icon.Icon;
            icon.Icon = TrayIconRenderer.Render(cfg, r, glyph);
            old?.Dispose();
            icon.Text = tip;
            icon.Visible = true;
            if (tagIcon != null)
            {
                var oldTag = tagIcon.Icon;
                tagIcon.Icon = TrayIconRenderer.RenderTag(cfg, tag);
                oldTag?.Dispose();
                tagIcon.Text = tip;
                tagIcon.Visible = true;
            }
            anyVisible = true;
        }

        // Always keep a way to reach the menu
        appIcon.Visible = !anyVisible;
        if (!anyVisible)
            appIcon.Text = Trim(cfg.Sensors.Count == 0 ? "Usage Peek – no sensors selected" : svc.Ready ? "Usage Peek – selected sensors not available" : "Usage Peek – reading sensors…");
    }

    // NotifyIcon.Text is limited to 127 characters
    static string Trim(string s) => s.Length <= 127 ? s : s[..126] + "…";

    static void Dispose(NotifyIcon n)
    {
        n.Visible = false;
        n.Icon?.Dispose();
        n.Dispose();
    }

    public void Dispose()
    {
        foreach (var (_, value, tagIcon) in sensorIcons) { Dispose(value); if (tagIcon != null) Dispose(tagIcon); }
        Dispose(appIcon);
        menu.Dispose();
    }
}
