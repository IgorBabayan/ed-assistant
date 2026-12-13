; Inno Setup script for ED Assistant
; Values below are overridden from the GitHub workflow via /D switches.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\publish\win-x64"
#endif
#ifndef OutputDir
  #define OutputDir ".."
#endif

#define AppName "ED Assistant"
#define AppExe  "ED.Assistant.exe"

[Setup]
; Keep this GUID the same forever - it's how Windows recognises upgrades.
AppId={{7C3E5A1B-9F24-4D8E-B6A2-3F1D0C8E5B47}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
; Install per-user by default (no admin prompt); user can choose all-users in a dialog
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=ED.Assistant-win-x64-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\{#AppExe}
CloseApplications=yes
RestartApplications=no

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
; Relaunch after a silent auto-update (not when App Launcher passes /RELAUNCH=0)
Filename: "{app}\{#AppExe}"; Flags: nowait; Check: ShouldRelaunch

[Code]
const
  SYNCHRONIZE = $00100000;
  // The app shuts itself down 2 s after starting us; 60 s also covers a slow database close
  WaitForAppMs = 60000;

function OpenProcess(DesiredAccess: DWORD; InheritHandle: BOOL; ProcessId: DWORD): THandle;
  external 'OpenProcess@kernel32.dll stdcall';
function WaitForSingleObject(Handle: THandle; Milliseconds: DWORD): DWORD;
  external 'WaitForSingleObject@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): BOOL;
  external 'CloseHandle@kernel32.dll stdcall';

// The app's updater passes /WAITPID=<its process id>: wait here until that copy has fully exited, so nothing is
// replaced while it still runs and the relaunch below never meets the old copy (it would yield to it and quit).
// Without the switch (manual install, App Launcher) nothing waits and /CLOSEAPPLICATIONS works as before.
function InitializeSetup: Boolean;
var
  Pid: Integer;
  Handle: THandle;
begin
  Result := True;
  Pid := StrToIntDef(ExpandConstant('{param:WAITPID|0}'), 0);
  if Pid <= 0 then
    Exit;

  Handle := OpenProcess(SYNCHRONIZE, False, Pid);
  if Handle = 0 then
    Exit; // already gone

  Log(Format('Waiting for ED Assistant (PID %d) to exit', [Pid]));
  WaitForSingleObject(Handle, WaitForAppMs);
  CloseHandle(Handle);
end;

// Relaunch after a silent install unless the caller passes /RELAUNCH=0. The app's own updater passes nothing (so it
// still restarts into the new version); App Launcher passes /RELAUNCH=0 and starts the app itself only when its
// "Start app after update" setting is on.
function ShouldRelaunch: Boolean;
begin
  Result := WizardSilent and (ExpandConstant('{param:RELAUNCH|1}') <> '0');
end;
