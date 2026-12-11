#if AppArchitecture == "x86"
  #define InstallFolder "Maqtoop Demo x86"
  #define AppNameSuffix " x86"
#elif AppArchitecture == "x64"
  #define InstallFolder "Maqtoop Demo"
  #define AppNameSuffix ""
#else
  #error Unsupported Maqtoop architecture.
#endif
#if Role == "Admin"
  #if AppArchitecture == "x86"
    #define AppId "{{CEF9F640-5875-463B-9FA7-898D211FF9A5}"
  #else
    #define AppId "{{5C946E22-04E4-458D-894E-1C2DEE0F9272}"
  #endif
  #define AppName "مقطوب - الإدارة (عرض محلي)"
  #define AppNameEn "Maqtoop Admin (Local Demo)"
#elif Role == "Merchant"
  #if AppArchitecture == "x86"
    #define AppId "{{660DBE5E-C2B4-43C3-B412-A894BF0FFE0E}"
  #else
    #define AppId "{{C4AE97CD-8D03-4719-B80C-45F094BCE73D}"
  #endif
  #define AppName "مقطوب - التاجر (عرض محلي)"
  #define AppNameEn "Maqtoop Merchant (Local Demo)"
#else
  #error Unsupported Maqtoop application role.
#endif
#define AppExe "Maqtoop." + Role + ".exe"

[Setup]
AppId={#AppId}
AppName={#AppName}{#AppNameSuffix}
AppVersion={#AppVersion}
AppPublisher=Maqtoop
DefaultDirName={localappdata}\{#InstallFolder}\{#Role}
DisableDirPage=yes
DisableProgramGroupPage=yes
AllowNoIcons=yes
PrivilegesRequired=lowest
#if AppArchitecture == "x64"
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#else
ArchitecturesAllowed=x86os or x64os
#endif
MinVersion=10.0.{#MinimumWindowsBuild}
UsePreviousLanguage=no
LanguageDetectionMethod=none
ShowLanguageDialog=yes
UninstallDisplayIcon={app}\{#AppExe}
SetupIconFile=..\..\packages\maqtoop_ui\assets\media\brand.ico
VersionInfoVersion={#AppVersion}
VersionInfoDescription={#AppNameEn}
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
Source: "{#AppPayload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#DesktopRuntime}\*"; DestDir: "{app}\dotnet"; Flags: ignoreversion recursesubdirs createallsubdirs
#if Role == "Admin"
Source: "{#DemoRuntime}\*"; DestDir: "{app}\runtime"; Flags: ignoreversion recursesubdirs createallsubdirs
#endif

[Icons]
Name: "{autoprograms}\{cm:AppShortcut}"; Filename: "{app}\{#AppExe}"; Parameters: "--local-demo"; WorkingDir: "{app}"; Check: not WizardNoIcons
Name: "{autodesktop}\{cm:AppShortcut}"; Filename: "{app}\{#AppExe}"; Parameters: "--local-demo"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
#if Role == "Admin"
Filename: "{app}\{#AppExe}"; Parameters: "--local-demo"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,{cm:AppShortcut}}"; Flags: nowait postinstall skipifsilent
#else
Filename: "{app}\{#AppExe}"; Parameters: "--local-demo"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,{cm:AppShortcut}}"; Flags: nowait postinstall skipifsilent unchecked
#endif

[CustomMessages]
ar.AppShortcut={#AppName}{#AppNameSuffix}
en.AppShortcut={#AppNameEn}{#AppNameSuffix}

#if Role == "Admin"
ar.StopFailed=تعذر إيقاف خدمة العرض المحلي. أغلق تطبيقَي مقطوب ثم أعد المحاولة.
en.StopFailed=The local demo service could not be stopped. Close both Maqtoop apps and try again.

[Code]
function StopLocalDemo: Boolean;
var
  RuntimeDir, NodePath, ScriptPath: String;
  ExitCode: Integer;
begin
  Result := True;
  RuntimeDir := ExpandConstant('{app}\runtime');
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
#endif
