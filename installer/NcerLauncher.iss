#define MyAppName "NcerLauncher"
#ifndef MyAppVersion
  #error "Supply MyAppVersion or use scripts/Build.ps1 -Installer."
#endif
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish"
#endif
[Setup]
AppId={{1A79B0D1-77D8-4EC0-A603-2B99F173041A}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher=NcerLauncher
DefaultDirName={localappdata}\Programs\NcerLauncher
DefaultGroupName=NcerLauncher
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
OutputDir=..\artifacts\installer
OutputBaseFilename=NcerLauncher-{#MyAppVersion}-win-x64-setup
SetupIconFile=..\NcerLauncher\Assets\AppIcon.ico
UninstallDisplayIcon={app}\NcerLauncher.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
DisableProgramGroupPage=yes
[Languages]
Name: en; MessagesFile: "compiler:Default.isl"
Name: zhcn; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
[CustomMessages]
en.CreateAppShortcut=Create a desktop shortcut
zhcn.CreateAppShortcut=创建桌面快捷方式
en.OpenLauncher=Open NcerLauncher
zhcn.OpenLauncher=打开 NcerLauncher
[Tasks]
Name: desktopicon; Description: "{cm:CreateAppShortcut}"; Flags: unchecked
[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{autoprograms}\NcerLauncher"; Filename: "{app}\NcerLauncher.exe"
Name: "{autodesktop}\NcerLauncher"; Filename: "{app}\NcerLauncher.exe"; Tasks: desktopicon
[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "NcerLauncher"; Flags: uninsdeletevalue
[Run]
Filename: "{app}\NcerLauncher.exe"; Description: "{cm:OpenLauncher}"; Flags: nowait postinstall skipifsilent








