; PcMonitor installer (Inno Setup 6.3+)
;
; Build with:
;   ISCC.exe /DMyAppVersion=1.0.0 installer\PcMonitor.iss
; or:
;   powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1
;
; The AppId must never change, otherwise upgrades install side by side and
; user shortcuts are duplicated. Settings and history live in
; %LOCALAPPDATA%\PcMonitor and are intentionally outside the install folder,
; so upgrades never touch them.

#define MyAppName "PcMonitor"
#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif
#define MyAppPublisher "PcMonitor contributors"
#define MyAppURL "https://github.com/abdulrahimsaid223-create/PcMonitor"
#define MyAppExeName "PcMonitor.exe"

[Setup]
AppId={{4F7E3C52-9B1D-4A86-8E2C-6D5A1B9F0C73}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
VersionInfoVersion={#MyAppVersion}
VersionInfoProductVersion={#MyAppVersion}
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} Setup
VersionInfoCopyright=Copyright (C) 2026 {#MyAppPublisher}

DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
UsePreviousAppDir=yes
AllowNoIcons=yes

; Install for all users into Program Files. Windows shows a UAC prompt and the
; app itself still stores per-user settings in %LOCALAPPDATA%\PcMonitor.
PrivilegesRequired=admin

ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763

OutputDir=..\artifacts\installer
OutputBaseFilename=PcMonitor-Setup
SetupIconFile=..\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
LicenseFile=..\LICENSE
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern

; The installer asks a running PcMonitor to exit through a named event rather
; than Inno's AppMutex prompt, so silent upgrades also work. The app releases
; the single-instance mutex after saving settings and closing the database.
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\publish\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent runasoriginaluser

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  InstanceMutex = 'Global\PcMonitor.SingleInstance';
  ExitEventName = 'Global\PcMonitor.ExitRequested';
  EventModifyState = $0002;

function OpenEventW(DesiredAccess: DWORD; InheritHandle: BOOL;
  Name: String): THandle;
  external 'OpenEventW@kernel32.dll stdcall';
function SetEvent(Event: THandle): BOOL;
  external 'SetEvent@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): BOOL;
  external 'CloseHandle@kernel32.dll stdcall';
procedure SleepMs(Milliseconds: DWORD);
  external 'Sleep@kernel32.dll stdcall';

function RequestAppExit(): Boolean;
var
  ExitEvent: THandle;
  Attempt: Integer;
begin
  Result := not CheckForMutexes(InstanceMutex);
  if Result then
    Exit;

  // Ask PcMonitor to shut down cleanly before files are replaced or removed.
  ExitEvent := OpenEventW(EventModifyState, False, ExitEventName);
  if ExitEvent <> 0 then
  begin
    SetEvent(ExitEvent);
    CloseHandle(ExitEvent);
    for Attempt := 1 to 40 do
    begin
      if not CheckForMutexes(InstanceMutex) then
        Break;
      SleepMs(250);
    end;
  end;

  Result := not CheckForMutexes(InstanceMutex);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  NeedsRestart := False;

  if not RequestAppExit() then
    Result := 'PcMonitor is still running. Exit it from the tray icon ' +
              'and run Setup again.';
end;

function InitializeUninstall(): Boolean;
begin
  Result := RequestAppExit();
  if not Result then
    MsgBox('PcMonitor is still running. Exit it from the tray icon and ' +
           'run the uninstaller again.', mbError, MB_OK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    // Remove the per-user autostart entry created by the app, so uninstalling
    // does not leave a dead startup command behind.
    RegDeleteValue(HKCU, RunKey, 'PcMonitor');

    // Never delete settings or history silently. Interactive uninstall asks;
    // silent uninstall keeps user data for a later reinstall.
    DataDir := ExpandConstant('{localappdata}\PcMonitor');
    if (not UninstallSilent) and DirExists(DataDir) then
    begin
      if MsgBox('Also delete your PcMonitor settings, history and logs?' + #13#10 +
                DataDir, mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(DataDir, True, True, True);
    end;
  end;
end;
