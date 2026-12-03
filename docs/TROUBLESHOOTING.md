# Troubleshooting

Start with `%LOCALAPPDATA%\PcMonitor\app.log`. **Settings → Data and
diagnostics → Open log** opens the same file.

## The installer will not run or Windows warns about the publisher

- The installer is currently unsigned, so SmartScreen may show an unknown
  publisher. Use **More info → Run anyway** only for a file downloaded from the
  official releases page.
- Compare the SHA-256 hash with the `.sha256` asset from the same release.
- If Windows blocks the file, right-click the downloaded file → **Properties**
  → **Unblock**.

## "This app requires .NET" or a missing DLL

The official installer is self-contained and bundles .NET 8. If you copied
files out of `publish\win-x64` manually, copy the **entire folder**, including
`hostfxr.dll`, `hostpolicy.dll`, `coreclr.dll` and the `runtimes` folder.
`e_sqlite3.dll` is the native SQLite library and must stay next to the app.

## A second launch exits immediately

PcMonitor allows one instance per user session. Starting it again simply
activates the existing instance. Exit it from the tray icon before replacing
files or running the installer.

## The tray icon is missing

Windows hides new tray icons in the overflow flyout. Open the overflow area or
enable the icon in **Settings → Personalisation → Taskbar → Other system tray
icons**. The floating widget can be enabled from the tray menu.

## The taskbar readout does not appear

Open **Settings** and read the taskbar status line, then press **Retry
embedding**.

The readout intentionally hides when:

- the taskbar is vertical,
- the taskbar is auto-hidden and not revealed,
- a full-screen application is active,
- Explorer is restarting.

It re-attaches automatically after Explorer restarts. Windows 11 uses a
taskbar-owned popup because the composited taskbar paints over child windows;
this is expected behaviour, not a floating overlay.

## GPU metrics show n/a

Detailed GPU telemetry uses `nvidia-smi`:

- NVIDIA: install or update the NVIDIA driver and confirm `nvidia-smi` runs in
  a terminal.
- AMD and Intel: the app still monitors CPU, RAM, disk and network normally,
  but detailed GPU utilisation, VRAM and temperature are not available.
- A missing GPU sensor never prevents the rest of the app from working.

## The Applications page says measurement is blocked

Windows only exposes per-connection TCP counters to elevated processes. Use
**Restart as administrator** on the banner or in Settings. Your settings and
history are preserved across the restart.

If the page is still empty for some apps:

- UDP traffic (DNS, QUIC, some games) cannot be attributed per process.
- Connections that open and close between samples can be missed.
- VPN traffic appears under the VPN client process.
- Loopback traffic is excluded.

## High CPU or disk usage

- Lower the UI refresh interval in Settings.
- Increase GPU sampling (default 5 s) and graph sampling (default 2 s).
- Keep the dashboard minimised when not in use; taskbar, tray, alerts and
  history keep updating.
- Disable taskbar items you do not need.
- Per-app traffic sampling is the most expensive optional feature; raise its
  interval or leave the app non-elevated if you do not need it.

## Settings look wrong or the app keeps starting minimised

Exit PcMonitor, rename `%LOCALAPPDATA%\PcMonitor\settings.json` to
`settings.json.bak`, then start the app to regenerate defaults. History in
`monitor.db` is not affected.

## Reset history without losing settings

Use **Settings → Data and diagnostics → Reset history**. This clears traffic,
per-app and hardware history but keeps preferences.

## Uninstall left data behind

This is intentional so reinstalling keeps your history. Delete
`%LOCALAPPDATA%\PcMonitor` manually if you want a clean removal.
