# Installation

## Requirements

- Windows 10 version 1809 (build 17763) or newer, or Windows 11.
- 64-bit (x64) processor.
- About 150 MB of disk space for the installed application.
- NVIDIA GPU telemetry (optional) needs a current NVIDIA driver with
  `nvidia-smi` available.
- Administrator approval is required to install into Program Files. Running
  the app itself does not need administrator rights; elevation is optional and
  only used to measure per-application TCP traffic.

You do **not** need Visual Studio or a separate .NET runtime. The installer
contains a self-contained .NET 8 build.

## Install

1. Download `PcMonitor-Setup.exe` from the
   [latest release](https://github.com/abdulrahimsaid223-create/PcMonitor/releases/latest).
2. Optionally verify the download with the published SHA-256 file:

   ```powershell
   Get-FileHash .\PcMonitor-Setup.exe -Algorithm SHA256
   Get-Content .\PcMonitor-Setup.exe.sha256
   ```

3. Run `PcMonitor-Setup.exe`.
4. Choose the installation folder or accept the default.
5. Select whether to create a desktop shortcut (off by default).
6. Finish the wizard. Leave **Launch PcMonitor** checked to start the app.

Setup installs for all users into `C:\Program Files\PcMonitor` and asks for
administrator approval. The application itself runs without administrator
rights; elevation is optional and only needed for per-application traffic.

Windows SmartScreen may warn that the publisher is unknown because the
installer is not code-signed. Choose **More info → Run anyway** only if you
downloaded the file from the official releases page.

## Silent install

```powershell
.\PcMonitor-Setup.exe /VERYSILENT /NORESTART /SUPPRESSMSGBOXES
```

Use `/DIR="D:\Apps\PcMonitor"` to choose a folder. The post-install launch is
skipped in silent mode.

## First launch

The first launch creates the data folder and starts with the dashboard
visible. Later launches remember the last window and start-minimised settings.

To start straight to the tray from a shortcut:

```powershell
PcMonitor.exe --minimized
```

## Upgrade

Run a newer `PcMonitor-Setup.exe` over the existing installation. If PcMonitor
is running, Setup asks it to exit cleanly and waits for it to save settings and
close its database before replacing files. The installer reuses the same
application identity and install folder, so:

- the Start Menu and desktop shortcuts are reused,
- the autostart entry keeps working,
- settings, history and logs under `%LOCALAPPDATA%\PcMonitor` are preserved.

Uninstalling is not required before upgrading.

## Uninstall

Open **Settings → Apps → Installed apps → PcMonitor → Uninstall**, or use the
Start Menu uninstall shortcut.

The uninstaller removes the program files, shortcuts, the per-user autostart
value and the Windows uninstall entry. Your settings, history and logs are kept
by default so a reinstall keeps your data.

The interactive uninstaller asks whether to delete the data folder as well.
Silent uninstall always keeps it. To remove it manually:

```powershell
Remove-Item "$env:LOCALAPPDATA\PcMonitor" -Recurse -Force
```

## Data locations

| Path | Contents |
| --- | --- |
| `%LOCALAPPDATA%\PcMonitor\settings.json` | Settings, alert thresholds, widget position |
| `%LOCALAPPDATA%\PcMonitor\monitor.db` | Traffic, per-app traffic and hardware history |
| `%LOCALAPPDATA%\PcMonitor\app.log` | Rolling diagnostics log |

Nothing is uploaded. The app makes no outbound connections of its own.
