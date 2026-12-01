; Installer for OHM Bench (Inno Setup 6).
;
; Built by .github/workflows/build.yml after the win-x64 publish:
;   iscc /DAppVersion=1.1.2 /DSourceDir=..\..\artifacts\publish\win-x64 packaging\installer\OHMBench.iss
; The result is dist\OHM-Bench-Setup.exe.
;
; It installs the same self-contained OpenHardwareMonitor.exe as the release,
; for the current user by default (no administrator rights needed to install;
; %LOCALAPPDATA%\Programs\OHM Bench) or for all users if chosen in the first
; dialog. Updates keep working the usual way: the application replaces its own
; executable from Settings > Updates. Settings and history in
; %LOCALAPPDATA%\OpenHardwareMonitor are never touched, not even on uninstall.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\..\artifacts\publish\win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\..\dist"
#endif

#define AppName "OHM Bench"
#define AppExe "OpenHardwareMonitor.exe"
#define AppUrl "https://github.com/babuskaruska/openhardwaremonitor-2026"

[Setup]
; The AppId is the identity Windows uses for uninstall and upgrades: never change it.
AppId={{6B1F3C2A-7E4D-4B8A-9C61-0D2E5F7A1B34}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=OHM Bench contributors
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} setup
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
SetupIconFile=..\..\Resources\icon.ico
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
OutputDir={#OutputDir}
OutputBaseFilename=OHM-Bench-Setup
; A running copy holds this mutex (Program.cs): setup and uninstall ask to close it.
AppMutex=Local\OpenHardwareMonitor.SingleInstance
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"
Name: "polish"; MessagesFile: "compiler:Languages\Polish.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\License.html"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist
Source: "..\..\Licenses\HidSharp.txt"; DestDir: "{app}\Licenses"; Flags: ignoreversion
Source: "..\..\NOTICE.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
; shellexec: the application asks for administrator rights when it starts
; (full sensor access), which a plain CreateProcess from setup cannot do.
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent shellexec

[UninstallDelete]
; Left behind by self-updates (UpdateInstaller.cs): the previous version and a
; download in progress.
Type: files; Name: "{app}\{#AppExe}.old"
Type: files; Name: "{app}\{#AppExe}.failed"
Type: files; Name: "{app}\{#AppExe}.download"

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  RunValue = 'OpenHardwareMonitor';

{ Start with Windows (GUI/StartupManager.cs) uses the per-user Run key when the
  application runs without administrator rights. Remove it on uninstall, but
  only when it starts this copy: a portable copy elsewhere keeps its entry.
  The scheduled task used when elevated needs administrator rights to delete,
  so the application's own setting is the place to turn that off; a task that
  points to a missing file does nothing. }
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command: String;
begin
  if CurUninstallStep = usUninstall then begin
    if RegQueryStringValue(HKCU, RunKey, RunValue, Command) then
      if Pos(Lowercase(ExpandConstant('{app}')), Lowercase(Command)) > 0 then
        RegDeleteValue(HKCU, RunKey, RunValue);
  end;
end;
