<!-- Repository owner: abdulrahimsaid223-create. See docs/PUBLISHING.md. -->
# PcMonitor

A local Windows PC hardware and internet usage monitor with a Windows 11-style
dashboard. It samples real Windows performance counters, persists history in
SQLite, attributes TCP traffic to the owning process, and keeps a tray icon,
an optional taskbar readout and an optional floating widget on screen.

Nothing is uploaded anywhere. The app has no network client of its own; the
database, settings and log all stay under `%LOCALAPPDATA%\PcMonitor`.

![PcMonitor overview](docs/images/overview.png)

## Download and install

**[Download the latest PcMonitor-Setup.exe](https://github.com/abdulrahimsaid223-create/PcMonitor/releases/latest)**

1. Run `PcMonitor-Setup.exe` and approve the Windows administrator prompt.
2. Choose the installation folder (the default is `C:\Program Files\PcMonitor`).
3. Optionally tick **Create a desktop shortcut**.
4. Finish the wizard and launch PcMonitor.

No .NET runtime or Visual Studio is required, and the app itself runs without
administrator rights. Windows asks for administrator approval only to install
into Program Files; elevation inside the app is optional and only needed for
measured per-application traffic.

The installer is currently unsigned, so Windows SmartScreen may show an unknown
publisher. Verify the SHA-256 checksum published with the release, then choose
**More info → Run anyway** only for a file downloaded from the official releases
page.

See [docs/INSTALL.md](docs/INSTALL.md) for silent install, upgrades, uninstall
and data locations.

## Features

| Page | What it shows |
| --- | --- |
| **Overview** | CPU, RAM, GPU and disk at a glance, live network rates, today/week/month totals, top applications, recent charts. |
| **Hardware Monitor** | CPU usage/clock/cores/threads and temperature when the firmware exposes it; RAM total/used/available; GPU utilisation, VRAM, model and temperature; disk capacity, usage, read/write rates and activity history. |
| **Internet Monitor** | Live download/upload, session and period totals, interactive daily graphs, per-adapter (Ethernet/Wi-Fi) counters. |
| **Application Usage** | Measured per-process download/upload, period totals, share of measured traffic, search, sort, Today/7d/30d/all-time filters, per-app daily history chart, CSV export and reset. |
| **Usage History** | Daily/weekly/monthly traffic charts, hardware history and top applications. |
| **Settings** | Theme, refresh rate, startup, minimise behaviour, tray indicators, speed display mode, alert thresholds, data limits, history reset and diagnostics. |

Extras:

- **Tray icon** with selectable indicators (CPU/RAM/GPU/down/up) drawn as a ring
  gauge; the tooltip lists every enabled indicator.
- **Taskbar readout** that sits inside the Windows taskbar next to the clock and
  shows CPU, RAM, GPU, download and upload, individually toggleable and fully
  customisable.
- **Floating widget** with the same indicators, always on top, draggable and
  position-persisted.
- **Alerts** for high CPU/RAM/GPU/temperature, daily data volume and per-app
  daily limits, with a configurable cooldown.
- **Minimise to tray** and optional **start with Windows** (per-user Run key).
- **Dark and light themes**, rounded cards, animated charts and a responsive
  layout.
- **Independent sampling**: 1 s values, 5 s GPU, 2 s graphs and 2 s per-process
  traffic, all configurable.

## Screenshots

| Overview | Taskbar readout |
| --- | --- |
| ![Overview page](docs/images/overview.png) | ![Taskbar readout](docs/images/taskbar.png) |

## System requirements

- Windows 10 version 1809 (build 17763) or newer, or Windows 11, x64.
- About 150 MB of disk space.
- The downloaded installer is self-contained: no separate .NET runtime is
  needed.
- **GPU sensors:** detailed GPU telemetry requires an NVIDIA driver with
  `nvidia-smi`. The app runs normally on AMD and Intel systems and shows `n/a`
  for unsupported GPU sensors.
- **Per-app traffic:** administrator rights are optional and only needed to read
  Windows per-connection TCP counters.

## Data and privacy

| File | Purpose |
| --- | --- |
| `%LOCALAPPDATA%\PcMonitor\monitor.db` | SQLite history (traffic, per-app traffic, hardware minutes, daily totals, app metadata). |
| `%LOCALAPPDATA%\PcMonitor\settings.json` | User settings, alert thresholds and widget position. |
| `%LOCALAPPDATA%\PcMonitor\app.log` | Rolling diagnostics log. |

Retention: raw traffic rows are kept for 90 days and hardware minutes for
120 days. Daily rollups and per-app history are kept so Today/7d/30d/all-time
totals remain available.

The application never transmits telemetry. CSV exports are written only to the
path you choose.

Uninstalling keeps the data folder by default so a reinstall preserves history;
the interactive uninstaller offers to delete it.

## Per-application traffic (measured, not estimated)

Windows exposes cumulative TCP byte counters per connection through the IP
Helper API. PcMonitor:

1. enumerates established IPv4 and IPv6 TCP connections with
   `GetExtendedTcpTable` to map each connection to its owning PID,
2. enables data collection with `SetPerTcpConnectionEStats`,
3. reads `DataBytesIn`/`DataBytesOut` with `GetPerTcpConnectionEStats`,
4. aggregates deltas by process name and writes them to SQLite.

Counters are cumulative, so the app stores deltas and never divides adapter
totals evenly between processes. Windows only lets elevated processes read these
counters, so without administrator rights the Applications page shows an
explicit banner and no invented numbers. The page offers **Restart as
administrator**; the restart keeps the current settings and data.

Known limits, surfaced in the UI:

- TCP only. UDP traffic (DNS, QUIC media, some games) is counted in adapter
  totals but cannot be attributed per process.
- Loopback traffic is excluded so local IPC is not counted as internet usage.
- Connections that close between samples can be missed.
- VPN and encrypted tunnels appear as the VPN client process.
- Shared service hosts (`svchost.exe`, etc.) aggregate several Windows services
  into one row.
- Adapter totals include all traffic; measured TCP is shown as a percentage of
  adapter traffic so the gap is visible.

## Taskbar readout

The readout is a small native Win32 window owned by the shell taskbar, painted
with GDI and updated from the same samples as the dashboard. It is not a
transparent overlay and it never floats over other applications.

- **Placement** follows the notification area (or the Start button on a centred
  Windows 11 taskbar), so it stays clear of running-app icons.
- **Recovery** is automatic: if Explorer restarts, the display changes, the
  taskbar is resized or auto-hidden, or a full-screen app takes over, the
  readout re-attaches or hides itself and reports what happened in Settings.
- **Appearance** defaults to the current taskbar colour (light, dark or accent)
  and can be overridden with `#RRGGBB` colours, any installed font, size,
  padding and spacing.
- **Windows 11 constraint:** the Windows 11 taskbar is composited on a
  DirectComposition surface, so a true child window is painted over and stays
  invisible. PcMonitor therefore uses a taskbar-owned, non-activating popup
  (`WS_POPUP` + owner) on Windows 11 and a real `WS_CHILD` embedding on
  Windows 10.
- **Vertical taskbars are not supported**; the panel hides and explains why.

The Windows 10 `WS_CHILD` path is implemented but was not exercised during
development because only Windows 11 hardware was available.

This feature was implemented independently after studying how
[TrafficMonitor](https://github.com/zhongyang219/TrafficMonitor) solves taskbar
embedding. TrafficMonitor is GPLv3; no TrafficMonitor source code is included in
PcMonitor.

## Settings worth knowing

- **Refresh interval** controls the UI sampling loop (default 1 s).
- **GPU sampling** controls how often `nvidia-smi` is polled (default 5 s).
- **Graph sampling** controls chart history updates (default 2 s); values and
  the taskbar still refresh on the main loop.
- **Process sample interval** controls per-process TCP sampling (default 2 s).
- **Start with Windows** writes
  `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\PcMonitor`.
- **Minimise to tray / Start minimised** keep the app out of the taskbar.
- **Speed display mode** defaults to **Automatic (KB/s ↔ MB/s)**. Below
  1,000 KB/s each direction shows KB/s; at or above 1,000 KB/s it switches to
  MB/s. Download and upload choose independently, so the readout can show
  `↓ 5.25 MB/s | ↑ 450 KB/s`. A 50 KB/s hysteresis band prevents flicker when a
  rate hovers around the threshold. **Always KB/s**, **Always MB/s** and
  **Always Mbps** modes are also available. The choice is saved and applies to
  the dashboard, live graphs, tray icon/tooltip and taskbar readout. Decimal units
  are used for bytes: `1 KB/s = 1,000 bytes/s` and `1 MB/s = 1,000 KB/s`; Mbps is
  `bytes/s × 8 / 1,000,000`. Disk read/write rates are unaffected.
- **Taskbar readout** is optional. Enable it in Settings, then choose which
  indicators appear, their order, labels or values only, update rate, colours,
  font, size, padding and item spacing. It never falls back to a floating
  window: if the taskbar cannot host it, Settings shows the reason and a
  **Retry embedding** button.
- **Reset history** clears traffic, per-app and hardware history; settings are
  preserved.
- **Data and diagnostics** in Settings opens the data folder or log, exports a
  CSV usage report, and resets all monitoring history.

## Troubleshooting

See [docs/TROUBLESHOOTING.md](docs/TROUBLESHOOTING.md) for the full guide.

- **Applications page says measurement is blocked** — restart the app as
  administrator from the banner or Settings.
- **GPU metrics show `n/a`** — `nvidia-smi` is missing, the GPU is not NVIDIA,
  or the driver is out of date; the rest of the app is unaffected.
- **Taskbar readout does not appear** — read the status line in Settings and
  press **Retry embedding**.
- **Tray icon missing** — check the overflow area; Windows tray settings hide
  new icons by default.
- **A second launch exits immediately** — single-instance mutex; the existing
  instance is reused.
- **Installer blocked by SmartScreen** — the build is unsigned; verify the
  checksum and use **More info → Run anyway** for official downloads.

The diagnostics log is at `%LOCALAPPDATA%\PcMonitor\app.log`.

## Build from source

Requires the .NET 8 SDK. Visual Studio is not required.

```powershell
dotnet build .\PcMonitor.csproj -c Release
dotnet test .\tests\PcMonitor.Tests\PcMonitor.Tests.csproj -c Release
```

Run the framework-dependent build:

```powershell
dotnet run --project .\PcMonitor.csproj -c Release
```

Create the self-contained application and the installer:

```powershell
.\scripts\publish.ps1 -Version 1.0.0
.\scripts\build-installer.ps1 -Version 1.0.0
```

or both at once:

```powershell
.\scripts\build-release.ps1 -Version 1.0.0
```

Outputs:

- `publish\win-x64\` — portable, self-contained application folder.
- `artifacts\installer\PcMonitor-Setup.exe` — Windows installer.

The installer requires [Inno Setup 6.3+](https://jrsoftware.org/isdl.php).
See [docs/PUBLISHING.md](docs/PUBLISHING.md) for the full release process.

## Release process

Releases are built by GitHub Actions from semantic version tags:

```powershell
git tag -a v1.0.0 -m "PcMonitor 1.0.0"
git push origin v1.0.0
```

The workflow builds and tests the app, publishes the self-contained win-x64
build, compiles the installer with Inno Setup, creates a GitHub Release and
uploads `PcMonitor-Setup.exe` plus its SHA-256 checksum. The tag version is used
for the executable metadata, installer version and release title, so they stay
consistent. A failed build or installer compilation stops the release.

## Project layout

```
App.xaml / App.xaml.cs        startup, single instance, tray, widget, exit
ViewModels/                   one view model per page + MainViewModel loop
Views/                        XAML pages, MainWindow, FloatingWidget
Services/                     hardware, network, per-process, database, alerts,
                              settings, startup, tray, theme, icons, elevation
Infrastructure/               MVVM helpers, formatting, paths, logging
Models/                       settings, samples, rows, snapshots
Controls/MiniChart.cs         dependency-free chart control
Themes/                       dark/light palettes and control styles
installer/                    Inno Setup script
scripts/                      local publish and installer build scripts
docs/                         install, troubleshooting and publishing guides
```

See [ARCHITECTURE.md](ARCHITECTURE.md) for the data flow and module
responsibilities.

## Verified on

Windows 11 build 26300 at 106 DPI (12th Gen Intel Core i5-12400, NVIDIA GTX
1660 Ti, Wi-Fi). Live CPU, RAM, GPU, disk, adapter rates, all six pages, tray,
widget and the native taskbar readout were exercised; adapter rates were
cross-checked against `netstat -e`. Elevated per-app measurement was verified
with a rate-limited download: `curl.exe` was recorded at 16.9 MB down while
other running apps showed their own independent counters.

The taskbar readout rendered visibly, survived an Explorer restart, re-attached
with the new taskbar handle, and hid correctly while the taskbar was
unavailable.

The installer was exercised on the same machine: Program Files install, custom
install folder, optional desktop shortcut, launch from the installed folder,
upgrade over a running copy with settings and history preserved, and silent
uninstall with user data kept.

AMD and Intel systems run the same build; only NVIDIA-specific GPU telemetry is
unavailable there.

## License

[MIT](LICENSE) © 2026 PcMonitor contributors.
