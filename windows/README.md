# Usage Peek for Windows

A Windows 10/11 port of the Usage Peek Plasma widget. It shows CPU, GPU, memory and disk usage as a
circle gauge, top bar, progress line, hardware icon or plain text, using the same look, level logic,
tags, presets and settings as the KDE version.

Windows has no API for custom widgets inside the taskbar, so the Plasma panel is replaced by three
surfaces. Use any of them, or all three:

| Plasma | Windows |
| --- | --- |
| Panel widget | **Tray icons**, one per sensor, drawn live (number, circle, bar or hardware icon) |
| Panel widget | **Floating bar**, a row or column of gauges you can drag anywhere, for example just above the taskbar |
| Desktop widget | **Desktop widget**, a resizable card under all windows with a **usage graph** or a **gauge grid** |

CPU, GPU and memory values come from [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor),
disk space from Windows itself. None of it needs administrator rights.

## Features
- All 5 display modes of the Plasma widget, with the same glyphs
- Value below or beside the bar, value corner and font size in icon mode, outer padding, spacing
- **Tags** (CPU, C1…, GPU0, VRAM0, RAM, SWAP, C, D…) suggested automatically, editable per sensor
- **Reorderable** sensors (Order page)
- **Level colours**: 4 thresholds (% of capacity) give 5 levels, each with its own colour
- **Custom presets**, saved in the settings and exported / imported as YAML files that also work in
  the Plasma widget
- **Missing sensors are handled gracefully**: a sensor that disappears (dGPU switched off, drive
  removed) is hidden and comes back when it reappears, and it stays saved
- Light / dark theme follows Windows
- Autostart at sign-in (no UAC prompt)
- Single instance: starting it again opens the settings
- **Opt-in logging of high usage** to the Windows event log, like the journal logging of the Plasma
  widget

## Sensors and how they differ from Linux
Sensors use the same ids as KSysGuard on Linux (`cpu/all/usage`, `memory/physical/used`,
`gpu/gpu0/usedVram`, `disk/C/usedPercent` …), so tags, icons and presets behave the same.

| Sensor | Windows source | Difference from Linux |
| --- | --- | --- |
| `cpu/all/usage`, `cpu/cpuN/usage` | LibreHardwareMonitor "CPU Total", "CPU Core #x Thread #y" | one per logical processor, numbered in LibreHardwareMonitor's order |
| `gpu/gpuN/usage` | "GPU Core" (NVIDIA, AMD), "D3D 3D" (Intel) | each vendor measures load its own way; `gpu/all/usage` is the average |
| `gpu/gpuN/usedVram` | "GPU Memory Used / Total" | integrated GPUs only have shared system memory |
| `memory/physical/*` | "Total Memory" | the same |
| `memory/swap/*` | "Virtual Memory" | **not swap**: the commit charge (RAM + page file); Windows has no separate swap figure |
| `memory/physical/application`, `cache` | – | not available |
| `disk/<letter>/*`, `disk/all/*` | fixed drives (C:, D: …) | drive letters instead of mount points |

## Install
Download `usagepeek-*-windows-x64.zip` (or `-arm64`) from
[Releases](https://github.com/DeadlineDoggo/UsagePeek/releases), unzip it anywhere and run
`UsagePeek.exe`. It is self-contained: no .NET runtime needed.

## Build and run
Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). From this folder (`windows/`):

```powershell
dotnet build -c Release UsagePeek
.\UsagePeek\bin\Release\net10.0-windows\UsagePeek.exe
```

The release zips (self-contained single exe, x64 and ARM64), from the repository root in Git Bash
(needs `zip` or 7-Zip):

```bash
sh packaging/build-windows.sh "$(jq -r .KPlugin.Version metadata.json)" dist
```

The version comes from `KPlugin.Version` in `metadata.json`, shared with the Plasma widget.

## Usage
On the first start Usage Peek picks total CPU, every GPU, RAM and the Windows drive and opens its
settings. Afterwards:

- **Tray icon:** double-click opens the settings, right-click shows the menu (settings, floating
  bar, desktop widget, exit).
- **Floating bar / desktop widget:** drag with the left mouse button, right-click for options.
  Resize the desktop widget with the grip in its corner.

New notification-area icons start hidden behind the `^` arrow. Turn them on in **Settings →
Personalization → Taskbar → Other system tray icons → UsagePeek**, or drag them onto the taskbar.

## Logging high usage
Enable it on the *Logging* page. While a sensor is at or above the limit (default 95 %) Usage Peek
writes a **Warning** at once, then again every repeat interval, and an **Information** entry when it
drops 2 points below the limit. Entries are in **Event Viewer → Windows Logs → Application**, source
`UsagePeek`, or in PowerShell:

```powershell
Get-WinEvent -FilterHashtable @{ LogName='Application'; ProviderName='UsagePeek' }
```

Registering the `UsagePeek` event source needs administrator rights once: run `UsagePeek.exe` as
administrator one time with logging enabled. Until then the entries go to
`%APPDATA%\UsagePeek\usage.log`.

## Settings file
`%APPDATA%\UsagePeek\settings.json`. The keys are the same as in the Plasma widget's
`contents/config/main.xml` (camelCase), plus Windows-only options at the end. Delete the file to
start over.

## Known limitations
- No widget inside the taskbar itself (Windows 11 has no API for it); tray icons and the floating
  bar are the closest equivalent.
- The desktop widget stays under all windows. On some Windows 11 builds **Win+D** may still hide it
  until you click the desktop.
