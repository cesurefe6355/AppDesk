[Setup]
AppId={{6834AB92-F092-4AB8-A18D-6F0845C922E4}
AppName=AppDesk
AppVersion=1.8.6
DefaultDirName={localappdata}\Programs\AppDesk
DefaultGroupName=AppDesk
DisableProgramGroupPage=yes
OutputDir=release
OutputBaseFilename=AppDesk-Kurulum-x64
SetupIconFile=Assets\AppDesk.ico
UninstallDisplayIcon={app}\AppDesk.exe
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
MinVersion=10.0.19041
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"

[Files]
Source: "obj\publish\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\AppDesk"; Filename: "{app}\AppDesk.exe"

[InstallDelete]
Type: files; Name: "{autoprograms}\Uygulama Yöneticisi.lnk"; Check: PreviousInstallWas('Uygulama Yöneticisi')
Type: files; Name: "{autoprograms}\Lunora.lnk"; Check: PreviousInstallWas('Lunora')

[Run]
Filename: "{app}\AppDesk.exe"; Description: "AppDesk'i aç"; Flags: nowait postinstall skipifsilent

[Code]
function PreviousInstallWas(ExpectedName: String): Boolean;
var
  PreviousName: String;
begin
  Result := RegQueryStringValue(HKCU,
    'Software\Microsoft\Windows\CurrentVersion\Uninstall\{6834AB92-F092-4AB8-A18D-6F0845C922E4}_is1',
    'DisplayName', PreviousName) and (PreviousName = ExpectedName);
end;
