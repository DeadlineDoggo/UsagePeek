using System.IO;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;

namespace UsagePeek.Core;

public static class SystemIntegration
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunValue = "UsagePeek";

    // Only matters for registering the event log source (see UsageLogger)
    public static bool IsAdmin { get; } = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    public static string ExePath => Environment.ProcessPath ?? "";

    // Windows dark / light (apps and the taskbar have separate switches)
    public static bool AppsLight => ReadPersonalize("AppsUseLightTheme");
    public static bool TaskbarLight => ReadPersonalize("SystemUsesLightTheme");

    static bool ReadPersonalize(string name)
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return k?.GetValue(name) is int v && v != 0;
    }

    // ---- Autostart ----
    // Usage Peek runs without administrator rights, so a per-user Run-key entry is enough (no UAC prompt).

    public static bool AutostartEnabled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(RunValue) is string { Length: > 0 };
        }
    }

    public static bool SetAutostart(bool on)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (on) k.SetValue(RunValue, $"\"{ExePath}\"");
            else k.DeleteValue(RunValue, false);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            return false;
        }
    }
}
