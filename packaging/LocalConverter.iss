#define AppName "LocalConverter"
#define AppVersion "0.2.0"

[Setup]
AppId={{4B745D8A-8F24-4FC2-BF6D-5E93256D1B10}
AppName={#AppName}
AppVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\LocalConverter
DefaultGroupName={#AppName}
OutputDir=..\artifacts\installer
OutputBaseFilename=LocalConverter-Setup-0.2.0-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\LocalConverter.App.exe
DisableProgramGroupPage=yes
CloseApplications=yes

[Languages]
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"

[Files]
Source: "..\artifacts\stage\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion; Excludes: "engine\libreoffice\help\*"

[Icons]
Name: "{autoprograms}\LocalConverter"; Filename: "{app}\LocalConverter.App.exe"

[Run]
Filename: "{sys}\regsvr32.exe"; Parameters: "/s ""{app}\shell\LocalConverter.Shell.dll"""; Flags: runhidden waituntilterminated; Check: IsWindows10; StatusMsg: "Integrando LocalConverter con el Explorador..."
Filename: "{app}\LocalConverter.App.exe"; Description: "Abrir LocalConverter"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\regsvr32.exe"; Parameters: "/u /s ""{app}\shell\LocalConverter.Shell.dll"""; Flags: runhidden waituntilterminated; Check: IsWindows10; RunOnceId: "UnregisterWin10"

[Code]
function IsWindows10: Boolean;
var Version: TWindowsVersion;
begin
  GetWindowsVersionEx(Version);
  Result := (Version.Major = 10) and (Version.Build < 22000);
end;
