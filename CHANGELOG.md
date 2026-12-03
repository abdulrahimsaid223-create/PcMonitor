# Changelog

All notable changes to PcMonitor are documented in this file. The format is
based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the
project follows [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.0.0] - 2026-12-03

Windows PC Hardware and Network Monitoring Application.

First public release.

### Added

- Windows 10/11 dashboard with Overview, Hardware Monitor, Internet Monitor,
  Application Usage, Usage History and Settings pages.
- CPU, RAM, GPU, disk and network monitoring with live charts and SQLite-backed
  history (90 days of traffic, 120 days of hardware samples).
- Measured per-application TCP traffic via the Windows IP Helper API, with an
  optional elevated restart for per-connection counters.
- Tray icon with ring-gauge indicators and a full indicator tooltip.
- Native taskbar readout on Windows 10 and Windows 11, with per-item toggles,
  ordering, labels or values, colours, fonts, padding and spacing.
- Optional always-on-top floating widget with a persisted position.
- Alerts for high CPU/RAM/GPU/temperature, daily data volume and per-app daily
  limits.
- Start with Windows, minimise to tray and start-minimised options.
- Dark and light themes with automatic taskbar colour matching.
- Automatic KB/s ↔ MB/s speed display plus Always KB/s, Always MB/s and
  Always Mbps modes.
- Independent sampling intervals: 1 s UI, 5 s GPU, 2 s graphs and 2 s
  per-process traffic.
- CSV usage export, configurable retention and in-app history reset.
- Self-contained x64 build and an all-users Inno Setup installer with upgrade
  support and optional desktop shortcut. Setup asks a running copy to exit
  cleanly, so upgrades preserve settings even while the app is open.

### Performance

- Single cached GPU poller replaces per-tick `nvidia-smi` process spawning and
  backs off after repeated failures.
- Dashboard rendering pauses while minimised or hidden; taskbar, tray, history
  and alert sampling continue.
- Taskbar repaints only when displayed values, colours or layout change.
- Redirected GPU process pipes are disposed, eliminating handle churn.
- Network adapter enumeration is cached; chart snapshots only rebuild when new
  samples arrive.

### Known limitations

- Detailed GPU telemetry requires an NVIDIA driver with `nvidia-smi`. The app
  runs normally on AMD and Intel systems and shows `n/a` for unsupported GPU
  sensors.
- Per-application measurement covers TCP only and requires administrator
  rights. UDP and some VPN traffic appear only in adapter totals.
- The Windows 10 taskbar embedding path is implemented but was verified only on
  Windows 11 during development.

[1.0.0]: https://github.com/abdulrahimsaid223-create/PcMonitor/releases/tag/v1.0.0
