<p align="center">
  <img src="docs/banner.svg" alt="Usage Peek: live usage meters for your KDE Plasma panel">
</p>

# Usage Peek

[![CI](https://github.com/DeadlineDoggo/UsagePeek/actions/workflows/ci.yml/badge.svg)](https://github.com/DeadlineDoggo/UsagePeek/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/DeadlineDoggo/UsagePeek?color=4c8&cacheSeconds=600)](https://github.com/DeadlineDoggo/UsagePeek/releases)

A KDE Plasma 6 widget that shows CPU, memory, swap and disk usage in your panel (or on the desktop)
as a circle gauge, top bar, progress line, hardware icon or plain text. Sister project of
[Thermal Peek](../ThermalPeek) with the same look and settings.

**Windows 10/11** gets a port with the same gauges, tags, levels, presets and settings: tray icons,
a floating bar and a desktop widget, with sensors from LibreHardwareMonitor and no administrator
rights needed. See [Windows](#windows) and [`windows/README.md`](windows/README.md).

## Features
- **5 display modes:** circle gauge, top bar, progress line, hardware icon, text only
- **Usage sensors from KSysGuard:** total and per-core CPU usage, physical memory and swap, every
  disk and partition, as a percentage (`12%`) or as an amount (`15.9 GB`)
- **Hardware icons:** CPU, RAM, swap, HDD, SSD, NVMe, disk, bolt, unknown and point glyphs, picked
  automatically per sensor (or manually). Set the icon colour, the fill colour (fixed or by level)
  and whether the icon fills bottom-to-top or left-to-right like a progress bar
- **Tags** (CPU, RAM, SWAP, ROOT…) with automatic suggestions, editable per sensor, shown above,
  below, left or right
- **Reorderable** sensors on a dedicated *Order* page
- **Level colours:** 4 thresholds split usage into 5 levels, each with its own colour
- **Adjustable spacing** between sensors and between tag and gauge
- Optional value text, custom text colour, font size, gauge size and update rate
- Sensors that disappear (an unplugged or unmounted disk) are hidden but stay saved
- **Opt-in journal logging:** sensors at or above a limit (default 95 %) are written to the system
  journal immediately, then repeatedly while high, and once when back to normal
  (`journalctl -t usagepeek`)
- In a panel the gauge scales to the panel thickness

## Requirements
- KDE Plasma 6 (developed and tested on 6.7.5)
- KSysGuard sensors (`ksystemstats`, `libksysguard`)

## Install
Download from [Releases](https://github.com/DeadlineDoggo/UsagePeek/releases):

| System | Install |
| --- | --- |
| any Plasma 6 desktop | `kpackagetool6 -t Plasma/Applet -i usagepeek-*.plasmoid` (`-u` to update), or *Add Widgets → Get New Widgets → Install Widget From Local File* |
| Debian, Ubuntu | `sudo apt install ./usagepeek_*.deb` |
| Fedora, openSUSE | `sudo dnf install ./usagepeek-*.rpm` |
| Arch Linux | `sudo pacman -U usagepeek-*.pkg.tar.zst` |
| Windows 10/11 | unzip `usagepeek-*-windows-x64.zip` (or `-arm64`) and run `UsagePeek.exe` |

The packages install the widget for all users together with its icon. Releases `vX.Y.0` are full
releases, the others are nightly pre-releases.

### From source
From the project directory:

```bash
kpackagetool6 -t Plasma/Applet -i .      # first install
kpackagetool6 -t Plasma/Applet -u .      # update
kpackagetool6 -t Plasma/Applet -r org.kde.usagepeek   # remove
```

Install the widget icon once (shown in *Add Widgets*):

```bash
install -Dm644 docs/logo.svg \
  ~/.local/share/icons/hicolor/scalable/apps/org.kde.usagepeek.svg
```

Reload the shell:

```bash
systemctl --user restart plasma-plasmashell.service
# or: kquitapp6 plasmashell && kstart plasmashell
```

## Usage
1. Right-click the panel → **Add Widgets…** → search **Usage Peek** → drag it into the panel.
2. Right-click the widget → **Configure Usage Peek…**
3. Pages: **Sensors** (tick sensors, edit tags and icons), **Order** (move sensors up or down),
   **Appearance** (display mode, colours, spacing, thresholds), **Logging** (opt-in journal entries
   for high usage).
4. Right-click the widget → **Quit** (red, *Ukončiť* in Slovak) removes it from the panel. Plasma
   offers **Undo** in the notification that follows.

Changes made on the *Sensors* page need **Apply** before they appear on the *Order* page.

### Picking sensors
| Want | Choose |
| --- | --- |
| Total CPU load | `cpu/all/usage` |
| Memory as percent | `memory/physical/usedPercent` |
| Memory as amount | `memory/physical/used` (the fill uses `memory/physical/total`) |
| Swap | `memory/swap/usedPercent` or `used` |
| A disk or partition | `disk/<id>/usedPercent` or `used` |

Amounts are shown in binary units (1 GB = 1024 MB). Percent and amount sensors both fill the gauge
by how full the resource is.

## Journal logging
Opt in on the *Logging* page. While a sensor is at or above the limit (default 95 %) it logs a
warning at once, then again every repeat interval, and a notice when it drops 2 points below the limit:

```bash
journalctl -t usagepeek                   # all entries
journalctl -t usagepeek -p warning -f     # follow only alerts
```

It runs `logger` (util-linux) and only works while the widget is loaded.

## Windows
The Windows port (WPF, .NET 10) replaces the Plasma panel with **tray icons**, a **floating bar**
and a **desktop widget** (usage graph or gauge grid). It has the same display modes, value options,
tags, level colours and presets; preset YAML files work on both systems. The zips are
self-contained: no .NET install and no administrator rights needed.

Sensors keep the KSysGuard ids (`cpu/all/usage`, `memory/physical/used`, `disk/C/usedPercent` …).
Where Windows can't give the same values:

- **Swap** (`memory/swap/*`) is the Windows commit charge (RAM + page file), not a separate swap
- **Application and cache memory** are not available
- **GPU load** is measured per vendor ("GPU Core" on NVIDIA and AMD, the 3D engine on Intel);
  integrated GPUs only have shared memory as VRAM
- **Disks** are drive letters (C:, D: …) instead of mount points

High-usage logging goes to the Windows event log (Application, source `UsagePeek`), or to
`%APPDATA%\UsagePeek\usage.log` until the source is registered once with administrator rights.
Details, building and limitations: [`windows/README.md`](windows/README.md).

## Development
Test without installing (needs `plasma-sdk`):

```bash
plasmoidviewer -a . -l topedge     # or: -f horizontal
```

```
metadata.json                  plugin id: org.kde.usagepeek
contents/config/main.xml       settings schema
contents/config/config.qml     config page list (Sensors, Order, Appearance, Logging)
contents/ui/main.qml           layout of all sensors, panel handling
contents/ui/SensorItem.qml     one sensor: value, level logic, tag and chosen gauge
contents/ui/ValueLabel.qml     value text
contents/ui/UsageLogger.qml    journal logging of one sensor above the limit
contents/ui/Tags.js            tags, icon guessing, byte formatting
contents/ui/gauges/            CircleGauge, BarGauge
contents/ui/config/            Sensors, Order, Appearance, Presets and Logging pages
contents/icons/glyphs/         hardware glyphs for the icon mode (single-colour masks)
docs/logo.svg                  project logo, also the widget icon
docs/banner.svg                README banner (banner.png is generated, git-ignored)
packaging/                     .plasmoid and .deb/.rpm/Arch packages (nfpm), Windows zips
windows/                       Windows port (WPF / .NET 10), see windows/README.md
.github/                       CI, release workflow, release notes script
```

### Releasing
The version is `KPlugin.Version` in `metadata.json`; the release tag must match it. The Windows
app reads its version from there too.

```bash
# edit metadata.json -> "Version": "1.1.0"
git commit -am "chore: release v1.1.0"
git push origin main                       # wait for green CI
git tag v1.1.0 && git push origin v1.1.0   # vX.Y.0: draft release, vX.Y.Z: nightly pre-release
```

Preview the notes: `sh .github/scripts/release-notes.sh v1.1.0 "" HEAD`.

## Roadmap
- Disk read/write rates and network throughput
- Per-sensor display mode and name

## License
MIT (see `metadata.json`). Add a `LICENSE` file before publishing.
