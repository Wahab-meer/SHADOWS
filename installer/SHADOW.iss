#ifndef PUBLISH_DIR
  #define PUBLISH_DIR "publish\\win-x64"
#endif

#ifndef APP_VERSION
  #define APP_VERSION "0.1.0"
#endif

#ifndef OUTPUT_NAME
  #define OUTPUT_NAME "SHADOW-Setup"
#endif

#ifndef APP_ARCH
  #define APP_ARCH "x64"
#endif

[Setup]
AppId={{8E2B2D8A-42D1-4E8A-8D8C-3A5B2D49E101}
AppName=SHADOW Personal AI Assistant
AppVersion={#APP_VERSION}
AppPublisher=Wahab Meer
DefaultDirName={autopf}\\SHADOW
DefaultGroupName=SHADOW
DisableProgramGroupPage=yes
OutputDir=output
OutputBaseFilename={#OUTPUT_NAME}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed={#APP_ARCH}
ArchitecturesInstallIn64BitMode={#APP_ARCH}
PrivilegesRequired=admin
UninstallDisplayIcon={app}\\SHADOW.exe
SetupLogging=yes
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked

[Files]
Source: "{#PUBLISH_DIR}\\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\\SHADOW"; Filename: "{app}\\SHADOW.exe"
Name: "{autodesktop}\\SHADOW"; Filename: "{app}\\SHADOW.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\\SHADOW.exe"; Description: "Launch SHADOW"; Flags: postinstall nowait skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\\SHADOW\\Logs"
