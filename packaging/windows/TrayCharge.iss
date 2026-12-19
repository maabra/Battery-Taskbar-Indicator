; TrayCharge Windows installer - Inno Setup 6
; Build: "C:\Users\<user>\AppData\Local\Programs\Inno Setup 6\ISCC.exe" packaging\windows\TrayCharge.iss
#define MyAppName "TrayCharge"
#ifndef MyAppVersion
  #define MyAppVersion "0.1.5"
#endif
#define MyAppExeName "TrayCharge.App.exe"
#define MyAppPublisher "TrayCharge"
#define MyAppURL "https://github.com/"

[Setup]
; NOTE: AppId never changes - it identifies this app for upgrades/uninstall.
AppId={{2a168b82-8b60-4bef-adfc-d4dce1d17719}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
; Per-user install by default (no admin rights needed; HID battery reads work per-user)
DefaultDirName={localappdata}\Programs\{#MyAppName}
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
DisableProgramGroupPage=yes
; Windows 10 2004+ x64 only (matches net10.0-windows10.0.19041.0 target)
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\..\artifacts\installer
OutputBaseFilename=TrayCharge-Setup-{#MyAppVersion}-win-x64
SetupIconFile=..\..\src\TrayCharge.App\Assets\app.ico
UninstallDisplayName={#MyAppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=yes
Uninstallable=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Everything from the framework-dependent win-x64 publish (requires .NET 10 Desktop Runtime)
Source: "..\..\artifacts\publish\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: postinstall skipifsilent

[UninstallDelete]
; Remove the install folder itself when it ends up empty
; (user settings in %APPDATA%\TrayCharge are intentionally left behind;
;  delete that folder manually for a full cleanup)
Type: dirifempty; Name: "{app}"
