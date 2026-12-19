#if Role == "Admin"
  #define Product "Maqtoop Admin"
  #define ProductId "{{11F8742F-36E1-442D-AC6A-CC6D3BE22397}"
#elif Role == "Merchant"
  #define Product "Maqtoop Merchant"
  #define ProductId "{{77DD7CAD-E178-42D0-B026-ACDBAAE1A826}"
#else
  #error Unsupported role
#endif
#define Exe "Maqtoop." + Role + ".exe"
[Setup]
AppId={#ProductId}
AppName={#Product}
AppVersion={#AppVersion}
AppPublisher=Maqtoop
DefaultDirName={localappdata}\Maqtoop Connected\{#Role}
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
UninstallDisplayIcon={app}\{#Exe}
SetupIconFile=..\..\packages\maqtoop_ui\assets\media\brand.ico
WizardStyle=modern
Compression=lzma2/fast
SolidCompression=yes
RestartApplications=no
[Languages]
Name: "ar"; MessagesFile: "compiler:Languages\Arabic.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"
[Files]
Source: "{#AppPayload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#DesktopRuntime}\*"; DestDir: "{app}\dotnet"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{autoprograms}\{#Product}"; Filename: "{app}\{#Exe}"; Parameters: "--connected"; WorkingDir: "{app}"
[UninstallDelete]
Type: files; Name: "{app}\connected-url.txt"
[Code]
var Endpoint: TInputQueryWizardPage;
procedure InitializeWizard;
begin
  Endpoint := CreateInputQueryPage(wpWelcome,'خادم مقطوب','الاتصال بخادم الشبكة','أدخل عنوان HTTPS المعتمد نفسه على أجهزة الإدارة والتاجر. لا تضع كلمة مرور أو مفتاحًا في العنوان.');
  Endpoint.Add('HTTPS',False);
  Endpoint.Values[0] := ExpandConstant('{param:Server|}');
end;
function ValidServer: Boolean;
var s: String;
begin
  s := Lowercase(Trim(Endpoint.Values[0]));
  Result := (Pos('https://',s)=1) and (Length(s)>8) and (Pos('@',s)=0) and (Pos('?',s)=0)
    and (Pos('#',s)=0) and (Pos(' ',s)=0) and (Pos('https://localhost',s)<>1)
    and (Pos('https://127.',s)<>1) and (Pos('https://[::1]',s)<>1);
end;
function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID = Endpoint.ID then begin
    Result := ValidServer;
    if not Result then MsgBox('أدخل عنوان HTTPS لخادم الشبكة.',mbError,MB_OK);
  end;
end;
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not ValidServer then Result := 'يلزم عنوان HTTPS صالح.';
end;
procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep=ssPostInstall then
    if not SaveStringToFile(ExpandConstant('{app}\connected-url.txt'),UTF8Encode(Trim(Endpoint.Values[0])),False) then
      RaiseException('تعذّر حفظ عنوان الخادم.');
end;