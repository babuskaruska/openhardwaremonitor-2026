; Installer for OHM Bench (Inno Setup 6).
;
; Built by .github/workflows/build.yml after the win-x64 publish:
;   iscc /DAppVersion=1.1.2 /DSourceDir=..\..\artifacts\publish\win-x64 packaging\installer\OHMBench.iss
; The result is dist\OHM-Bench-Setup.exe.
;
; It installs the same self-contained OHMBench.exe as the release,
; for the current user by default (no administrator rights needed to install;
; %LOCALAPPDATA%\Programs\OHM Bench) or for all users if chosen in the first
; dialog. Updates keep working the usual way: the application replaces its own
; executable from Settings > Updates. Settings and history in
; %LOCALAPPDATA%\OHMBench are never touched, not even on uninstall.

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
#define AppExe "OHMBench.exe"
; The program file up to 1.1.2, removed when installing over such a version.
#define LegacyExe "OpenHardwareMonitor.exe"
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

[CustomMessages]
english.RemoveStartup=OHM Bench still starts with Windows from a copy in Program Files. Turn that off and remove the copy? Windows asks for administrator rights.
german.RemoveStartup=OHM Bench startet noch mit Windows aus einer Kopie unter Programme. Das ausschalten und die Kopie entfernen? Windows fragt nach Administratorrechten.
polish.RemoveStartup=OHM Bench nadal uruchamia się z systemem Windows z kopii w Program Files. Wyłączyć to i usunąć kopię? Windows poprosi o uprawnienia administratora.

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

[InstallDelete]
; Installing over 1.1.2 or earlier: the program file had the old name, and the
; shortcuts now point at the new one.
Type: files; Name: "{app}\{#LegacyExe}"
Type: files; Name: "{app}\{#LegacyExe}.old"
Type: files; Name: "{app}\{#LegacyExe}.failed"
Type: files; Name: "{app}\{#LegacyExe}.download"

[UninstallDelete]
; Left behind by self-updates (UpdateInstaller.cs): the previous version and a
; download in progress.
Type: files; Name: "{app}\{#AppExe}.old"
Type: files; Name: "{app}\{#AppExe}.failed"
Type: files; Name: "{app}\{#AppExe}.download"
Type: files; Name: "{app}\{#LegacyExe}.old"
Type: files; Name: "{app}\{#LegacyExe}.failed"
Type: files; Name: "{app}\{#LegacyExe}.download"

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  RunValue = 'OHM Bench';
  { The value's name up to 1.1.2. }
  LegacyRunValue = 'OpenHardwareMonitor';
  { Hardware/Maintenance/ElevatedStartup.cs and ProtectedCopy.cs }
  RemoveStartupFlag = '--remove-start-with-windows';

{ Start with Windows (GUI/StartupManager.cs) uses the per-user Run key when the
  application runs without administrator rights. Remove it on uninstall, but
  only when it starts this copy: a portable copy elsewhere keeps its entry. }
procedure RemoveRunValue(Name: String);
var
  Command: String;
begin
  if RegQueryStringValue(HKCU, RunKey, Name, Command) then
    if Pos(Lowercase(ExpandConstant('{app}')), Lowercase(Command)) > 0 then
      RegDeleteValue(HKCU, RunKey, Name);
end;

procedure RemoveRunKey;
begin
  RemoveRunValue(RunValue);
  RemoveRunValue(LegacyRunValue);
end;

{ As administrator, Start with Windows is a logon task that starts the copy in
  Program Files\OHM Bench (made by the option, marked by start-with-windows.txt,
  or setup's own installation for all users). Deleting the task needs
  administrator rights, so the protected copy itself is started elevated with
  RemoveStartupFlag: never the copy in this per-user folder, which any program
  could have changed. An uninstall for all users already runs elevated. }
procedure RemoveElevatedStartup;
var
  ProtectedExe, Marker: String;
  ResultCode: Integer;
begin
  ProtectedExe := ExpandConstant('{commonpf64}\OHM Bench\{#AppExe}');
  Marker := ExpandConstant('{commonpf64}\OHM Bench\start-with-windows.txt');
  if IsAdminInstallMode then begin
    if FileExists(ProtectedExe) then
      Exec(ProtectedExe, RemoveStartupFlag, '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end else if FileExists(Marker) and FileExists(ProtectedExe) and not UninstallSilent then begin
    if MsgBox(CustomMessage('RemoveStartup'), mbConfirmation, MB_YESNO) = IDYES then
      ShellExec('runas', ProtectedExe, RemoveStartupFlag, '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then begin
    RemoveRunKey;
    RemoveElevatedStartup;
  end;
end;
