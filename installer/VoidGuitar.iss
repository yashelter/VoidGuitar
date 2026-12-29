#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\publish\windows"
#endif
#ifndef SoundfontsDir
  #define SoundfontsDir "..\publish\soundfonts"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts"
#endif
#ifndef OutputBaseFilename
  #define OutputBaseFilename "VoidGuitar-setup"
#endif

[Setup]
AppId={{8E92C236-7B5D-4B53-8B4A-3B3C7B8E1C42}
AppName=VoidGuitar
AppVersion={#AppVersion}
AppVerName=VoidGuitar {#AppVersion}
AppPublisher=VoidGuitar
AppPublisherURL=https://github.com/yashelter/VoidGuitar
AppSupportURL=https://github.com/yashelter/VoidGuitar/issues
DefaultDirName={autopf}\VoidGuitar
DefaultGroupName=VoidGuitar
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir={#OutputDir}
OutputBaseFilename={#OutputBaseFilename}
SetupIconFile=..\src\VoidGuitar.Web\Resources\voidguitar.ico
UninstallDisplayIcon={app}\VoidGuitar.Web.exe
Compression=lzma2/fast
SolidCompression=no
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
AppMutex=Local\VoidGuitar.Desktop.SingleInstance
CloseApplications=force
RestartApplications=no

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "autostart"; Description: "Запускать VoidGuitar в трее вместе с Windows"; GroupDescription: "Автозапуск:"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#SoundfontsDir}\*.sf2"; DestDir: "{app}\soundfonts"; Flags: ignoreversion skipifsourcedoesntexist

[Icons]
Name: "{autoprograms}\VoidGuitar"; Filename: "{app}\VoidGuitar.Web.exe"; Comment: "VoidGuitar — гитарный плеер табулатур"
Name: "{autodesktop}\VoidGuitar"; Filename: "{app}\VoidGuitar.Web.exe"; Tasks: desktopicon; Comment: "VoidGuitar — гитарный плеер табулатур"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "VoidGuitar"; ValueData: """{app}\VoidGuitar.Web.exe"" --autostart"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\VoidGuitar.Web.exe"; Description: "{cm:LaunchProgram,VoidGuitar}"; Flags: nowait postinstall skipifsilent
