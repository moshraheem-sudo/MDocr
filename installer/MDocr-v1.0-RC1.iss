; MDocr v1.0 final. Compile only after the Safe Mode release build and verification.
; Stage = SAFE_BUILD output (single-file publish: Moss.Native.exe + native sidecars).
#define AppName "MDocr"
#define AppVersion "1.0.0"
#define Stage "..\distribution\win-x64-next"
#define Exe "Moss.Native.exe"

#if !FileExists(Stage + "\Moss.Native.exe") || !FileExists(Stage + "\moss-ocr-studio.exe") || !FileExists(Stage + "\easyocr_worker.py") || !FileExists(Stage + "\winocr.ps1") || !FileExists(Stage + "\pdfium.dll") || !FileExists(Stage + "\Assets\pdfium.dll") || !FileExists(Stage + "\onnxruntime.dll")
  #error Release stage is incomplete. Build and verify distribution\win-x64-next first (SAFE_BUILD.ps1).
#endif

[Setup]
AppId={{8E4A2C1D-7F3B-4B9E-9A12-5C6D8E9F0A1B}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=MDocr
DefaultDirName={autopf}\MDocr
DefaultGroupName=MDocr
OutputDir=..\dist\rc1
OutputBaseFilename=MDocr-v1.0-Setup
SetupIconFile=..\native-wpf\Moss.Native\Assets\MDocr.ico
LicenseFile=..\LICENSES.md
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
; Do not restore task/group selections from a previous (possibly legacy) install:
; silent upgrades must honor this installer's defaults (desktop icon unchecked).
UsePreviousTasks=no
UsePreviousGroup=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#Stage}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "data\models\*,data\runtimes\*,data\runtime\*,data\tools\*,work\*,corpus\*,*.zip,*.pdb,*.pyc,__pycache__\*"
Source: "..\LICENSES.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\MDocr"; Filename: "{app}\{#Exe}"
Name: "{autodesktop}\MDocr"; Filename: "{app}\{#Exe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#Exe}"; Description: "Launch MDocr"; Flags: nowait postinstall skipifsilent
