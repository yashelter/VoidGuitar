#ifndef AppVersion
  #define AppVersion "1.1.0"
#endif
#ifndef TagName
  #define TagName "v" + AppVersion
#endif
#ifndef PublishDir
  #define PublishDir "..\publish\win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts"
#endif

[Setup]
AppId={{987EB8EF-A006-4BCB-9165-C8243B67D64A}
AppName=VoidGuitar
AppVersion={#AppVersion}
AppVerName=VoidGuitar {#TagName}
AppPublisher=VoidGuitar
DefaultDirName={localappdata}\Programs\VoidGuitar
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir={#OutputDir}
OutputBaseFilename=VoidGuitarSetup-{#TagName}-win-x64
UninstallDisplayIcon={app}\VoidGuitar.Mobile.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\VoidGuitar"; Filename: "{app}\VoidGuitar.Mobile.exe"
Name: "{autodesktop}\VoidGuitar"; Filename: "{app}\VoidGuitar.Mobile.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\VoidGuitar.Mobile.exe"; Description: "{cm:LaunchProgram,VoidGuitar}"; Flags: nowait postinstall
