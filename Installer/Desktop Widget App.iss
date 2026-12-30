; Inno Setup script for Desktop Widget App.
; Build the installer (from the project folder):
;   dotnet publish "Source Code\DesktopWidgetApp.csproj" -c Release -r win-x64 --self-contained true -o "Installer\Build"
;   ISCC "Installer\Desktop Widget App.iss"
; Output: Installer\Output\Desktop-Widget-App-Setup.exe
; The app is published self-contained, so the person installing does not need .NET. It installs per user (no admin prompt).

#define AppName "Desktop Widget App"
#define AppVersion "1.0.0"
#define AppExe "DesktopWidgetApp.exe"

[Setup]
AppId={{6C1E2B5A-3F0D-4D7B-9B8E-5A2D7E41C9F3}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=albazzaztariq
AppPublisherURL=https://github.com/albazzaztariq/desktop-widget-app
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
SetupIconFile=..\Source Code\App Icon.ico
UninstallDisplayIcon={app}\{#AppExe}
OutputDir=Output
OutputBaseFilename=Desktop-Widget-App-Setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; asks the person to close the running app (it holds this mutex) instead of failing on locked files
AppMutex=DesktopWidgetApp.SingleInstance
CloseApplications=yes
RestartApplications=no

[Files]
Source: "Build\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autoprograms}\{#AppName} Settings"; Filename: "{app}\{#AppExe}"; Parameters: "--settings"

[Registry]
; the app adds its own "start with Windows" entry; this only removes it again when the app is uninstalled
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "{#AppName}"; Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#AppExe}"; Description: "Start {#AppName}"; Flags: nowait postinstall skipifsilent
