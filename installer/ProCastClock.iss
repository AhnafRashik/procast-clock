; Inno Setup script for ProCast clock: per-user install, no admin rights.
; Built by release.ps1:  ISCC.exe /DAppVersion=1.2.3 /DSourceExe=<path to exe> /O<output dir> ProCastClock.iss

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceExe
  #define SourceExe "..\release\ProCast clock.exe"
#endif

#define AppName "ProCast clock"
#define AppExe  "ProCast clock.exe"
#define AppUrl  "https://github.com/AhnafRashik/procast-clock"

[Setup]
AppId={{6C1F3E2A-8B5D-4F7A-9C41-2D7E5B9A0F13}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=AhnafRashik
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
VersionInfoVersion={#AppVersion}

; Always %LOCALAPPDATA%\Programs\ProCast clock, for the current user only.
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\{#AppName}
DisableDirPage=yes
DisableProgramGroupPage=yes
UsePreviousAppDir=no

ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0

OutputBaseFilename=ProCast-clock-Setup
SetupIconFile=..\src\ProCast clock.App\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2/ultra64
SolidCompression=yes
LicenseFile=..\LICENSE

; The app holds this mutex while running; Setup asks the user to quit it first.
AppMutex=Local\ProCastClock.SingleInstance
CloseApplications=yes

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Shortcuts:"

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; DestName: "{#AppExe}"; Flags: ignoreversion

[InstallDelete]
; Leftover from the old script installer (install.ps1).
Type: files; Name: "{app}\uninstall.ps1"

[Icons]
Name: "{userprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; Comment: "Focus vs Procrastination chess clock"
Name: "{userdesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Comment: "Focus vs Procrastination chess clock"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "Start {#AppName} now"; Flags: nowait postinstall skipifsilent

[Code]
procedure CurStepChanged(CurStep: TSetupStep);
begin
  { Remove the Settings > Apps entry of the old script installer so the app is listed once. }
  if CurStep = ssPostInstall then
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\ProCastClock');
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{userappdata}\ProCast clock');
    if DirExists(DataDir) and not UninstallSilent then
      if MsgBox('Also delete your ProCast clock data (today''s clocks, settings and logs)?' + #13#10 + DataDir,
                mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(DataDir, True, True, True);
  end;
end;
