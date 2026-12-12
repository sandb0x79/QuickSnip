; QuickSnip per-user installer (Inno Setup 6).
; Build: ISCC.exe /DAppVersion=2.4.0 /DPublishDir=<folder holding QuickSnip.exe> installer\QuickSnip.iss
; No admin rights: installs to %LOCALAPPDATA%\Programs\QuickSnip, the same folder the
; manual install steps used, so running Setup over a manual install upgrades it in place.

#ifndef AppVersion
  #error Pass the version: /DAppVersion=MAJOR.MINOR.PATCH
#endif
#ifndef PublishDir
  #define PublishDir "..\publish"
#endif

[Setup]
; AppId must never change: it is how Setup finds an earlier install to upgrade.
AppId={{29985CE3-5D13-4F66-9C85-D34C0B2ABB20}
AppName=QuickSnip
AppVersion={#AppVersion}
AppVerName=QuickSnip {#AppVersion}
AppPublisher=sandb0x79
AppPublisherURL=https://github.com/sandb0x79/QuickSnip
AppSupportURL=https://github.com/sandb0x79/QuickSnip/issues
AppUpdatesURL=https://github.com/sandb0x79/QuickSnip/releases
VersionInfoVersion={#AppVersion}
PrivilegesRequired=lowest
DefaultDirName={userpf}\QuickSnip
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
SetupIconFile=..\src\QuickSnip\Assets\QuickSnip.ico
UninstallDisplayIcon={app}\QuickSnip.exe
UninstallDisplayName=QuickSnip
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
OutputDir=..\publish
OutputBaseFilename=QuickSnip-Setup
; A running QuickSnip holds its exe open; Restart Manager closes it before files are replaced.
CloseApplications=yes
RestartApplications=no

[Tasks]
; Shown only on a fresh install. On an upgrade the task is hidden, so the Run value is left
; exactly as the user last set it in QuickSnip's Settings (the Run key is the source of truth).
Name: "startup"; Description: "Start QuickSnip when I sign in to Windows"; Check: not IsUpgrade
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Files]
Source: "{#PublishDir}\QuickSnip.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\QuickSnip"; Filename: "{app}\QuickSnip.exe"
Name: "{userdesktop}\QuickSnip"; Filename: "{app}\QuickSnip.exe"; Tasks: desktopicon

[Registry]
; Same value name and quoting as StartupRegistrar, so the Settings checkbox sees and manages it.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "QuickSnip"; ValueData: """{app}\QuickSnip.exe"""; Tasks: startup; Flags: uninsdeletevalue

[Run]
Filename: "{app}\QuickSnip.exe"; Description: "Start QuickSnip now"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Stop any QuickSnip.exe this user is running (a hard kill) so the installed exe can be deleted.
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM QuickSnip.exe"; Flags: runhidden; RunOnceId: "StopQuickSnip"

[UninstallDelete]
; Settings and the log in %APPDATA%\QuickSnip are kept, so a reinstall picks them up.
Type: dirifempty; Name: "{app}"

[Code]
// Also deletes the Run value on uninstall when it was set from QuickSnip's Settings
// rather than by this installer (uninsdeletevalue only covers installs that wrote it).
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'QuickSnip');
end;

function IsUpgrade: Boolean;
begin
  Result := RegKeyExists(HKEY_CURRENT_USER,
    'Software\Microsoft\Windows\CurrentVersion\Uninstall\{29985CE3-5D13-4F66-9C85-D34C0B2ABB20}_is1');
end;
