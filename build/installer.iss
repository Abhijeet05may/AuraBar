; Inno Setup 6 script for AuraBar. Built by build\package.ps1, which passes:
;   /DAppVersion=…  /DSourceDir=<published app folder>  /DRid=win-x64|win-arm64  /DArch=x64compatible|arm64
;
; A per-user install: no administrator rights, files under %LOCALAPPDATA%\Programs\AuraBar.
; The user's data (%LOCALAPPDATA%\AuraBar: settings, to-dos, clipboard history…) is left alone on
; uninstall unless the user ticks the box to delete it.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\artifacts\publish\win-x64"
#endif
#ifndef Rid
  #define Rid "win-x64"
#endif
#ifndef Arch
  #define Arch "x64compatible"
#endif

[Setup]
AppId={{8B1F4C2E-6C0D-4E0B-9E57-3A7C51D0B2F4}
AppName=AuraBar
AppVersion={#AppVersion}
AppPublisher=AuraBar
DefaultDirName={localappdata}\Programs\AuraBar
DefaultGroupName=AuraBar
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
ArchitecturesAllowed={#Arch}
ArchitecturesInstallIn64BitMode={#Arch}
MinVersion=10.0.19044
OutputBaseFilename=AuraBar-{#AppVersion}-{#Rid}-setup
SetupIconFile=..\src\AuraBar.App\Assets\AuraBar.ico
UninstallDisplayIcon={app}\AuraBar.exe
UninstallDisplayName=AuraBar
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; AuraBar runs in the tray: close it before replacing its files, and do not restart it behind the user's back.
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "startup"; Description: "Start AuraBar when I sign in to Windows"; Flags: checkedonce

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\AuraBar"; Filename: "{app}\AuraBar.exe"

[Registry]
; The same Run entry the app's own "Start with Windows" setting writes (see StartupService).
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "AuraBar"; \
  ValueData: """{app}\AuraBar.exe"" --background"; Tasks: startup; Flags: uninsdeletevalue

[Run]
Filename: "{app}\AuraBar.exe"; Description: "Start AuraBar now"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Stop the running copy so its files can be removed.
Filename: "{cmd}"; Parameters: "/C taskkill /IM AuraBar.exe /F"; Flags: runhidden; RunOnceId: "StopAuraBar"

[Code]
// Offer to delete the user's data on uninstall; keep it by default.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{localappdata}\AuraBar');
    if DirExists(DataDir) and
       (MsgBox('Also delete your AuraBar data (settings, to-dos, events, clipboard history)?' + #13#10 + DataDir,
               mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES) then
      DelTree(DataDir, True, True, True);
  end;
end;
