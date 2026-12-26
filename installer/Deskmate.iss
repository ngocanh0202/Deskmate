; Built by GitHub Actions: iscc /DAppVersion=1.2.3 installer\Deskmate.iss
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif

[Setup]
AppId={{6E0B7C0B-3D53-4E0E-9C1C-6E2F1B0D7A41}
AppName=Deskmate
AppVersion={#AppVersion}
AppPublisher=ngocanh0202
DefaultDirName={autopf}\Deskmate
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
OutputDir=..\publish
OutputBaseFilename=Deskmate-Setup
SetupIconFile=..\src\Connector.App\Assets\Deskmate.ico
UninstallDisplayIcon={app}\Deskmate.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
; The running copy is closed with --quit below, because it hides instead of closing.
CloseApplications=no

#if FileExists(CompilerPath + "Languages\Vietnamese.isl")
[Languages]
Name: "vi"; MessagesFile: "compiler:Languages\Vietnamese.isl"
#endif

[InstallDelete]
; Files a newer version no longer has must not linger.
Type: filesandordirs; Name: "{app}\*"

[Files]
Source: "..\publish\Deskmate\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\Deskmate"; Filename: "{app}\Deskmate.exe"

[Run]
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Deskmate"""; Flags: runhidden
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""Deskmate"" dir=in action=allow program=""{app}\Deskmate.exe"" protocol=TCP localport=47800,47804 remoteip=localsubnet profile=any"; Flags: runhidden
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""Deskmate"" dir=in action=allow program=""{app}\Deskmate.exe"" protocol=UDP localport=47801,47802,47803 remoteip=localsubnet profile=any"; Flags: runhidden
Filename: "{app}\Deskmate.exe"; Description: "Mở Deskmate"; Flags: nowait postinstall skipifsilent runasoriginaluser
; An update started from inside the app opens it again.
Filename: "{app}\Deskmate.exe"; Flags: nowait runasoriginaluser; Check: Relaunch

[UninstallRun]
Filename: "{app}\Deskmate.exe"; Parameters: "--uninstall-cleanup"; Flags: runhidden; RunOnceId: "Cleanup"
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Deskmate"""; Flags: runhidden; RunOnceId: "Firewall"

[Code]
function Relaunch: Boolean;
begin
  Result := WizardSilent and (ExpandConstant('{param:relaunch|0}') = '1');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
  Exe: String;
begin
  Result := '';
  Exe := ExpandConstant('{app}\Deskmate.exe');
  if FileExists(Exe) then
    if not Exec(Exe, '--quit', '', SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then
      Result := 'Deskmate đang chạy. Hãy bấm chuột phải vào biểu tượng Deskmate ở khay hệ thống, chọn Thoát, rồi thử lại.';
end;
