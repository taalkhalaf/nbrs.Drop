#ifndef MyAppVersion
  #define MyAppVersion "1.0.4"
#endif

#ifndef SourceDir
  #define SourceDir "..\release\nbrs.Drop-v1.0.4-win-x64"
#endif

#ifndef OutputDir
  #define OutputDir "..\release"
#endif

[Setup]
AppId={{8E5F2C9A-7B1D-4E2A-9D38-4A1E6F7B9C02}
AppName=nbrs.Drop
AppVersion={#MyAppVersion}
AppVerName=nbrs.Drop v{#MyAppVersion}
AppPublisher=NBRS VibeCoding
AppPublisherURL=https://github.com/taalkhalaf/nbrs.Drop
AppSupportURL=https://github.com/taalkhalaf/nbrs.Drop/releases
AppUpdatesURL=https://github.com/taalkhalaf/nbrs.Drop/releases/latest
DefaultDirName={localappdata}\Programs\nbrs.Drop
DefaultGroupName=nbrs.Drop
AllowNoIcons=yes
LicenseFile=..\LICENSE
OutputDir={#OutputDir}
OutputBaseFilename=nbrs.Drop-v{#MyAppVersion}-win-x64-setup
Compression=lzma2/normal
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\nbrs.Drop.App.exe
UninstallDisplayName=nbrs.Drop
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "arabic"; MessagesFile: "compiler:Languages\Arabic.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
arabic.LaunchOnStartup=التشغيل التلقائي مع بدء تشغيل ويندوز
english.LaunchOnStartup=Launch automatically at Windows startup
arabic.LaunchAfterInstall=تشغيل nbrs.Drop الآن
english.LaunchAfterInstall=Launch nbrs.Drop now

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "startup"; Description: "{cm:LaunchOnStartup}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\nbrs.Drop"; Filename: "{app}\nbrs.Drop.App.exe"
Name: "{group}\{cm:UninstallProgram,nbrs.Drop}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\nbrs.Drop"; Filename: "{app}\nbrs.Drop.App.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "nbrs.Drop"; ValueData: """{app}\nbrs.Drop.App.exe"""; Flags: uninsdeletevalue; Tasks: startup

[Run]
Filename: "{app}\nbrs.Drop.App.exe"; Description: "{cm:LaunchAfterInstall}"; Flags: nowait postinstall skipifsilent

[Code]
procedure StopRunningAppProcesses();
var
  ResultCode: Integer;
begin
  Exec('taskkill.exe', '/F /IM nbrs.Drop.App.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Exec('taskkill.exe', '/F /IM nbrs.Drop.Worker.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(300);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopRunningAppProcesses();
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  StopRunningAppProcesses();
  Result := True;
end;
