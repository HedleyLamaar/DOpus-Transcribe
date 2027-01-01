; Inno Setup script for DOpusWhisper (optional single-EXE Windows installer)
; Compile with: iscc installer\DOpusWhisper.iss after running Package-Release.ps1

#define AppName "DOpusWhisper"
#define AppVersion "1.0.0"
#define AppExe "DOpusWhisper.App.exe"

[Setup]
AppId={{8F54E3C2-9A14-4C9B-AE32-3E487B9D91F0}
AppName={#AppName}
AppVersion={#AppVersion}
DefaultDirName={localappdata}\DOpusWhisper
DefaultGroupName={#AppName}
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=DOpusWhisper-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Files]
Source: "..\dist\DOpusWhisper-win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\dopus\DOpusWhisper.osp"; DestDir: "{userappdata}\GPSoftware\Directory Opus\Script AddIns"; Flags: ignoreversion

[Icons]
Name: "{group}\DOpusWhisper (Pop-Out)"; Filename: "{app}\{#AppExe}"; Parameters: "--popout"
Name: "{group}\Uninstall DOpusWhisper"; Filename: "{uninstallexe}"

[Code]
function IsDotNet8DesktopInstalled(): Boolean;
var
  Names: TArrayOfString;
  I: Integer;
begin
  Result := False;
  if RegGetSubkeyNames(HKLM64, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App', Names) then
  begin
    for I := 0 to GetArrayLength(Names) - 1 do
    begin
      if Pos('8.', Names[I]) = 1 then
      begin
        Result := True;
        Exit;
      end;
    end;
  end;
end;

function InitializeSetup(): Boolean;
begin
  Result := True;
  if not IsDotNet8DesktopInstalled() then
  begin
    if MsgBox('.NET 8 Desktop Runtime (x64) was not detected on this machine.' + #13#10 +
              'Install it via: winget install Microsoft.DotNet.DesktopRuntime.8' + #13#10#13#10 +
              'Continue installation anyway?', mbConfirmation, MB_YESNO) = IDNO then
      Result := False;
  end;
end;
