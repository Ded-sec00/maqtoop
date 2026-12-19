[Setup]
AppId={{71E61C90-6AE5-4BCF-9D99-70C04E9B7F97}
AppName=Maqtoop Local Suite
AppVersion={#AppVersion}
AppPublisher=Maqtoop
DefaultDirName={localappdata}\Maqtoop Local Suite
DisableDirPage=no
AllowNoIcons=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
UninstallDisplayIcon={app}\Host\Maqtoop.LocalHost.exe
SetupIconFile=..\..\packages\maqtoop_ui\assets\media\brand.ico
WizardStyle=modern
Compression=lzma2/fast
SolidCompression=yes
RestartApplications=no
[Languages]
Name: "ar"; MessagesFile: "compiler:Languages\Arabic.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"
[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
[Files]
Source: "{#Payload}\host\*"; DestDir: "{app}\Host"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#Payload}\admin\*"; DestDir: "{app}\Admin"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#Payload}\merchant\*"; DestDir: "{app}\Merchant"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#Payload}\dotnet\*"; DestDir: "{app}\Host\dotnet"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#Payload}\dotnet\*"; DestDir: "{app}\Admin\dotnet"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#Payload}\dotnet\*"; DestDir: "{app}\Merchant\dotnet"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#Runtime}\*"; DestDir: "{app}\Admin\runtime"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{autoprograms}\مركز اتصال مقطوب"; Filename: "{app}\Host\Maqtoop.LocalHost.exe"; WorkingDir: "{app}\Host"
Name: "{autoprograms}\إدارة مقطوب"; Filename: "{app}\Admin\Maqtoop.Admin.exe"; Parameters: "--local-demo"; WorkingDir: "{app}\Admin"
Name: "{autoprograms}\تاجر مقطوب"; Filename: "{app}\Merchant\Maqtoop.Merchant.exe"; Parameters: "--local-demo"; WorkingDir: "{app}\Merchant"
Name: "{autodesktop}\مركز اتصال مقطوب"; Filename: "{app}\Host\Maqtoop.LocalHost.exe"; WorkingDir: "{app}\Host"; Tasks: desktopicon
Name: "{autodesktop}\إدارة مقطوب"; Filename: "{app}\Admin\Maqtoop.Admin.exe"; Parameters: "--local-demo"; WorkingDir: "{app}\Admin"; Tasks: desktopicon
Name: "{autodesktop}\تاجر مقطوب"; Filename: "{app}\Merchant\Maqtoop.Merchant.exe"; Parameters: "--local-demo"; WorkingDir: "{app}\Merchant"; Tasks: desktopicon
[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "MaqtoopLocalHost"; Flags: dontcreatekey uninsdeletevalue
[Run]
Filename: "{app}\Host\Maqtoop.LocalHost.exe"; WorkingDir: "{app}\Host"; Description: "تشغيل مركز اتصال مقطوب"; Flags: nowait postinstall skipifsilent

[CustomMessages]
ar.StopFailed=تعذر إيقاف خدمة العرض المحلي. أغلق تطبيقَي مقطوب ثم أعد المحاولة.
en.StopFailed=The local demo service could not be stopped. Close both Maqtoop apps and try again.
ar.DataPreserved=تم حفظ بيانات مقطوب المحلية في مجلد المستخدم ولم يتم حذفها.
en.DataPreserved=Maqtoop local data was preserved in your user profile and was not deleted.

[Code]
function StopLocalDemo: Boolean;
var
  RuntimeDir, NodePath, ScriptPath: String;
  ExitCode: Integer;
begin
  Result := True;
  RuntimeDir := ExpandConstant('{app}\Admin\runtime');
  NodePath := RuntimeDir + '\node.exe';
  ScriptPath := RuntimeDir + '\backend\local-demo.mjs';
  if FileExists(NodePath) and FileExists(ScriptPath) then
  begin
    ExitCode := 1;
    Result := Exec(NodePath, '"' + ScriptPath + '" stop', RuntimeDir, SW_HIDE,
      ewWaitUntilTerminated, ExitCode) and (ExitCode = 0);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not StopLocalDemo then
    Result := CustomMessage('StopFailed');
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep <> usUninstall then
    Exit;
  if StopLocalDemo then
    Exit;
  SuppressibleMsgBox(CustomMessage('StopFailed'), mbError, MB_OK, IDOK);
  Abort;
end;
