; PrintGo Windows installer (Inno Setup 6).
; Built by .github/workflows/build.yml after `dotnet publish -o publish`.
; Local build:  ISCC.exe /DAppVersion=1.0.0 installer\printgo.iss

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

[Setup]
AppId={{6B1E9F5A-3C2D-4F7B-9A61-2C8E5D4B7F10}
AppName=PrintGo
AppVersion={#AppVersion}
AppPublisher=PrintGo
AppPublisherURL=https://printgo.in
DefaultDirName={localappdata}\Programs\PrintGo
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=Output
OutputBaseFilename=PrintGoSetup
SetupIconFile=..\src\PrintGoAgent\Assets\printgo.ico
UninstallDisplayIcon={app}\PrintGo.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=force
RestartApplications=no

[Tasks]
Name: "startup"; Description: "Start PrintGo when Windows starts (recommended)"; GroupDescription: "Options:"
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Options:"; Flags: unchecked

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\PrintGo"; Filename: "{app}\PrintGo.exe"
Name: "{autodesktop}\PrintGo"; Filename: "{app}\PrintGo.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "PrintGo"; \
  ValueData: """{app}\PrintGo.exe"" --minimized"; Tasks: startup; Flags: uninsdeletevalue

[Run]
Filename: "{app}\PrintGo.exe"; Description: "Open PrintGo and connect to your shop"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM PrintGo.exe"; Flags: runhidden; RunOnceId: "StopPrintGo"

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\PrintGo\jobs"
