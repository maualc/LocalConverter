#define AppName "LocalConverter"
#define AppVersion "0.9.1"

[Setup]
AppId={{4B745D8A-8F24-4FC2-BF6D-5E93256D1B10}
AppName={#AppName}
AppVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\LocalConverter
DefaultGroupName={#AppName}
OutputDir=..\artifacts\installer
OutputBaseFilename=LocalConverter-Setup-0.9.1-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\LocalConverter.App.exe
DisableProgramGroupPage=yes
CloseApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"

[CustomMessages]
english.IntegratingExplorer=Integrating LocalConverter with File Explorer...
spanish.IntegratingExplorer=Integrando LocalConverter con el Explorador...
english.IntegratingWindows11=Integrating LocalConverter with Windows 11...
spanish.IntegratingWindows11=Integrando LocalConverter con Windows 11...
english.OpenApp=Open LocalConverter
spanish.OpenApp=Abrir LocalConverter

[Files]
Source: "..\artifacts\stage\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion; Excludes: "*.pdb,engine\libreoffice\help\*,engine\libreoffice\share\extensions\dict-*\*,engine\libreoffice\share\readme\*,shell\LocalConverter.Shell.dll,shell\LocalConverter.Shell.1.2.0.dll,shell\LocalConverter.Shell.1.3.0.dll,shell\LocalConverter.Shell.1.3.1.dll,shell\LocalConverter.Shell.1.3.2.dll,shell\LocalConverter.Shell.1.3.3.dll,shell\LocalConverter.Shell.1.3.4.dll,shell\LocalConverter.Shell.1.4.0.dll,x86\*"
Source: "windows11\unregister.ps1"; DestDir: "{app}\packaging"; Flags: ignoreversion
Source: "windows11\remove-development-certificate.ps1"; DestDir: "{app}\packaging"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\LocalConverter"; Filename: "{app}\LocalConverter.App.exe"

[Run]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\packaging\unregister.ps1"" -InstallPath ""{app}"""; Flags: runhidden waituntilterminated; Check: IsWindows11; StatusMsg: "{cm:IntegratingWindows11}"
Filename: "{sys}\regsvr32.exe"; Parameters: "/s ""{app}\shell\LocalConverter.Shell.0.9.1.dll"""; Flags: runhidden waituntilterminated; Check: IsWindows10Or11; StatusMsg: "{cm:IntegratingExplorer}"
Filename: "{app}\LocalConverter.App.exe"; Description: "{cm:OpenApp}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\regsvr32.exe"; Parameters: "/u /s ""{app}\shell\LocalConverter.Shell.0.9.1.dll"""; Flags: runhidden waituntilterminated; Check: IsWindows10Or11; RunOnceId: "UnregisterExplorer"
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\packaging\unregister.ps1"" -InstallPath ""{app}"""; Flags: runhidden waituntilterminated; Check: IsWindows11; RunOnceId: "UnregisterLegacyWin11"

[Code]
function IsWindows11: Boolean;
var Version: TWindowsVersion;
begin
  GetWindowsVersionEx(Version);
  Result := Version.Build >= 22000;
end;

function IsWindows10: Boolean;
var Version: TWindowsVersion;
begin
  GetWindowsVersionEx(Version);
  Result := (Version.Major = 10) and (Version.Build < 22000);
end;

function IsWindows10Or11: Boolean;
var Version: TWindowsVersion;
begin
  GetWindowsVersionEx(Version);
  Result := Version.Major = 10;
end;
