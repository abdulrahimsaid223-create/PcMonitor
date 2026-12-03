# PcMonitor — Architecture

## Stack

- .NET 8 / WPF (Windows 10 + 11)
- SQLite via `Microsoft.Data.Sqlite`
- `System.Diagnostics.PerformanceCounter`, `System.Management` for hardware data
- Win32 IP Helper (`GetExtendedTcpTable` + `GetPerTcpConnectionEStats`) for measured
  per-process TCP traffic
- WinForms `NotifyIcon` for the system tray

## Modules

```
App
 ├─ MainViewModel (orchestrator, 1s sampling loop)
 │   ├─ OverviewViewModel
 │   ├─ HardwareViewModel
 │   ├─ InternetViewModel
 │   ├─ ApplicationsViewModel
 │   ├─ HistoryViewModel
 │   └─ SettingsViewModel
 ├─ HardwareService       CPU / RAM / disk sampling
 ├─ GpuMonitoringService  single cached nvidia-smi poller
 ├─ NetworkService        adapter totals, rates, per-adapter data
 ├─ ProcessNetworkService measured per-process TCP accounting
 ├─ DatabaseService       SQLite history + reports
 ├─ SettingsService       JSON settings
 ├─ TrayService           NotifyIcon + floating widget
 ├─ TaskbarPanelService   native taskbar readout (Win32/GDI)
 ├─ AlertService          threshold alerts with cooldowns
 └─ StartupService        per-user Run key
```

## Data flow

1. `MainViewModel` ticks every `RefreshIntervalMs` (default 1s).
2. `HardwareService` samples CPU/RAM/disk synchronously and reads the latest
   cached GPU snapshot; `GpuMonitoringService` owns the only background loop
   that polls `nvidia-smi` (default 5s) and backs off exponentially after
   repeated failures. WMI CPU/temperature samples on its own background timer.
3. `NetworkService` samples adapter counters and computes rates.
4. `ProcessNetworkService` samples TCP extended statistics every 2s on a
   background thread and publishes per-process deltas.
5. Visible pages update observable properties; chart ring buffers snapshot on a
   separate `GraphIntervalMs` cadence (default 2s). Hidden or minimised
   dashboards skip all page/chart formatting while hardware, network, alerts,
   history, tray and taskbar sampling continue. A visible floating widget still
   receives live values without updating hidden pages. Returning to a page
   forces a fresh update.
6. Every 10s traffic deltas are committed to SQLite; per-minute hardware and
   per-minute process traffic are upserted.
7. Totals for today / 7 days / 30 days / all time are queried from SQLite and
   combined with not-yet-flushed deltas.
8. `TrayService` updates tray icons and the optional floating widget;
   `TaskbarPanelService` repaints the optional taskbar readout.
9. `AlertService` evaluates thresholds and emits cooldown-limited notifications.

## Display units

Network samples, totals and chart series are always stored in **bytes per
second**; conversion happens only at the presentation layer. `Format` converts
to the selected internet speed unit using decimal networking units:

- `1 KB/s = 1,000 bytes/s`, `1 MB/s = 1,000 KB/s`.
- `Format.BytesToKBps` / `BytesToMBps` convert from the stored bytes/s samples.
- `Format.KBpsToMBps` / `MBpsToKBps` implement the explicit 1,000x relationship.
- `Format.Speed` / `CompactSpeed` format dashboard, tray, taskbar and tooltip
  text; `Format.DataRate` handles disk throughput and is not affected by the mode.

**Automatic** mode enters MB/s at `1,000,000` bytes/s (1,000 KB/s) and, once in
MB/s, stays there until the rate drops below `950,000` bytes/s. That 50 KB/s band
is deliberate hysteresis against noise around the threshold. The hysteresis
state is kept separately per `SpeedChannel` (`Download` / `Upload`), so the two
directions switch independently. A mode change resets both states. Stateless
overloads are used for per-application rows and graph peaks, where there is no
single live channel to track.

**Always KB/s**, **Always MB/s** and **Always Mbps** pin every readout to one
unit. Mbps is the conventional network-link unit (`bytes/s × 8 / 1,000,000`),
while KB/s and MB/s remain decimal byte units.

The preference is persisted as `SpeedDisplayMode` (`Automatic`, `Kilobytes`,
`Megabytes`, `Megabits`). Older `Units` files migrate across: `"KB/s"` →
`Kilobytes`, `"MB/s"` → `Megabytes`, `"Mbps"` → `Megabits`; everything else
starts in `Automatic`. `MainViewModel.ApplySettings` assigns `Format.Mode`, so
every view, graph label and the taskbar readout switch together without changing
stored data. Conversion and threshold tests live in
`tests/PcMonitor.Tests/FormatTests.cs`.

## Per-process accounting

The app uses Windows' documented TCP extended statistics:

- `GetExtendedTcpTable(TCP_TABLE_OWNER_PID_ALL)` maps TCP connections to owning PIDs.
- `SetPerTcpConnectionEStats(..., TcpConnectionEstatsData, ...)` enables data collection.
- `GetPerTcpConnectionEStats(..., TcpConnectionEstatsData, ROD ...)` reads cumulative
  `DataBytesIn` / `DataBytesOut` counters.

Deltas are aggregated per process name. This is **measured**, not estimated.
The measurement path was verified on Windows 11 with a rate-limited download
(`curl.exe` recorded 16.9 MB down, independent from other apps' counters).

Limitations surfaced in the UI:

- TCP only; UDP is not attributed.
- IPv4 and IPv6 TCP are covered; ICMP and raw sockets are not.
- Loopback traffic is excluded.
- Some protected/system processes may not expose process metadata.
- Enabling stats can require elevation. If Windows denies access, the UI reports
  "measurement unavailable" instead of inventing numbers.

## Database

`%LOCALAPPDATA%\PcMonitor\monitor.db`

- `traffic(ts, down, up)` — 10-second network deltas
- `process_traffic(minute_ts, process_name, display_name, down, up)` — per-minute app usage
- `hardware_minute(minute_ts, cpu, ram, gpu, disk, down, up)` — history
- WAL mode; one shared connection serialized behind a lock.

## UI

- Custom dark/light resource dictionaries with runtime theme switching.
- Sidebar navigation, rounded cards, live sparklines, DataGrid for apps.
- Tray icon for selected indicators and an optional draggable floating widget.
- All data stays local; nothing is transmitted.

## Taskbar readout

`TaskbarPanelService` creates a registered native window class
(`PcMonitorTaskbarWindow`) with `CreateWindowExW` and paints it with double-buffered
GDI. `MainViewModel.ApplySettings` calls `Apply`, and the sampling loop calls
`Update` with the latest `HardwareSample` and `NetworkSample`; the service builds
label/value segments, measures them with the selected font and lays the window
out next to the notification area.

The embedding strategy differs by platform:

- **Windows 10:** the window is a real `WS_CHILD` of `Shell_TrayWnd`'s task-list
  host (`ReBarWindow32` → `MSTaskSwWClass`). The service records the task-list
  width, narrows it to reserve space and positions the panel in the freed gap,
  restoring the original width when the readout is disabled or the window is
  destroyed. It is moved with parent-relative coordinates via
  `MapWindowPoints`.
- **Windows 11:** the taskbar is drawn on a DirectComposition surface
  (`Windows.UI.Composition.DesktopWindowContentBridge`) that paints over true
  child windows, so a child is visible to `PrintWindow` but not on screen. The
  service instead creates a `WS_POPUP` window with `Shell_TrayWnd` as its owner
  (`WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`), keeps it topmost and positions it in
  screen coordinates. It is not a desktop overlay: the owner relationship ties
  its lifetime and z-order to the taskbar. This is the same model TrafficMonitor
  uses (its taskbar dialog is `WS_POPUP`).

Recovery and visibility:

- Every tick the service checks that the window and `Shell_TrayWnd` still exist;
  after an Explorer restart it finds the new shell handle and recreates the
  panel.
- The panel hides when the taskbar is not visible, when it is auto-hidden off
  screen, when the taskbar is vertical, and when
  `SHQueryUserNotificationState` reports a full-screen or presentation app.
- `GetDpiForWindow` drives font and spacing scaling; the panel is re-rendered
  when the taskbar size, alignment, DPI or monitor changes.
- Failures are never replaced with a floating window. The status text and a
  retry command are surfaced in Settings.

Implementation note: the technique was studied from
[TrafficMonitor](https://github.com/zhongyang219/TrafficMonitor) (GPLv3). This
is an independent C# implementation; no TrafficMonitor source is included.
