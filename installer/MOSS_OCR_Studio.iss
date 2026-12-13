; MDocr v1.0 — Inno Setup Installer Script
; Note: Per AGENTS.md, model weights and optional heavyweight runtimes are
; excluded from the base installer and downloaded via Model Manager.

#define MyAppName "MDocr"
#define MyAppVersion "1.0"
#define MyAppPublisher "MDocr"
#define MyAppExeName "Moss.Native.exe"

[Setup]
AppId={{8E4A2C1D-7F3B-4B9E-9A12-5C6D8E9F0A1B}
AppName={#MyAppName} v{#MyAppVersion}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
LicenseFile=..\LICENSES.md
OutputDir=..\dist
OutputBaseFilename=MDocr-v{#MyAppVersion}-Setup
SetupIconFile=..\native-wpf\Moss.Native\Assets\MDocr.ico
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\distribution\win-x64-current\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "data\models\*,data\tools\*"

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
