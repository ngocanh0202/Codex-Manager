; Built by build.ps1, which passes AppVersion, FileVersion, Source and Output.
#define AppName "Codex Manager"

[Setup]
AppId={{6B0E5C0B-4C0F-4B7E-9B63-2D8B0B8F5E11}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=Codex Manager
VersionInfoVersion={#FileVersion}
DefaultDirName={localappdata}\Programs\{#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
AppMutex=CodexManager-Running
CloseApplications=yes
RestartApplications=no
ChangesEnvironment=yes
UninstallDisplayIcon={app}\CodexManager.exe
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
LZMANumBlockThreads=4
SetupIconFile={#Source}\desktop\appicon.ico
OutputDir={#Output}
OutputBaseFilename=CodexManager-Setup-{#AppVersion}-x64

[Languages]
Name: "vi"; MessagesFile: "Vietnamese.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
vi.AddPath=Dùng được lệnh cxm trong terminal
en.AddPath=Make the cxm command available in terminals
vi.Desktop=Tạo lối tắt trên màn hình
en.Desktop=Create a desktop shortcut
vi.NoWebView=Máy này chưa có Microsoft Edge WebView2 Runtime nên Codex Manager chưa mở được. Hãy cài từ https://developer.microsoft.com/microsoft-edge/webview2/ rồi mở lại app.
en.NoWebView=This computer does not have the Microsoft Edge WebView2 Runtime, which Codex Manager needs. Install it from https://developer.microsoft.com/microsoft-edge/webview2/ and then open the app.
vi.RemoveData=Xóa luôn các tài khoản đã lưu trong Codex Manager?%n%nThư mục: %1%n%nChọn Không để giữ lại cho lần cài sau. Đăng nhập hiện tại của Codex không bị ảnh hưởng.
en.RemoveData=Also delete the accounts saved in Codex Manager?%n%nFolder: %1%n%nChoose No to keep them for a later install. Codex's current login is not affected.

[Tasks]
Name: "desktopicon"; Description: "{cm:Desktop}"; Flags: unchecked
Name: "addpath"; Description: "{cm:AddPath}"; Flags: unchecked

[InstallDelete]
Type: filesandordirs; Name: "{app}\cli"
Type: filesandordirs; Name: "{app}\wwwroot"

[Files]
Source: "{#Source}\desktop\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#Source}\cli\*"; DestDir: "{app}\cli"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\CodexManager.exe"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\CodexManager.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\CodexManager.exe"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\CodexManager.exe"; Flags: nowait; Check: IsUpdate

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\CodexManager\WebView2"
Type: filesandordirs; Name: "{localappdata}\CodexManager\Updates"
Type: dirifempty; Name: "{localappdata}\CodexManager"

[Code]
const
  WebViewKey = 'Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';

function IsUpdate: Boolean;
begin
  Result := ExpandConstant('{param:UPDATE|0}') = '1';
end;

{ The app starts this installer and then closes; wait for it instead of asking the user to close it. }
function InitializeSetup: Boolean;
var
  Waited: Integer;
begin
  Waited := 0;
  while IsUpdate and CheckForMutexes('CodexManager-Running') and (Waited < 30000) do
  begin
    Sleep(200);
    Waited := Waited + 200;
  end;
  Result := True;
end;

function HasWebView: Boolean;
var
  Version: String;
begin
  Result := RegQueryStringValue(HKLM, 'SOFTWARE\WOW6432Node\' + WebViewKey, 'pv', Version)
    or RegQueryStringValue(HKCU, 'Software\' + WebViewKey, 'pv', Version);
  Result := Result and (Version <> '') and (Version <> '0.0.0.0');
end;

{ The user's PATH without our folder. Every other entry keeps its text and order. }
function PathWithoutUs(Path: String): String;
var
  Entry: String;
  Split: Integer;
begin
  Result := '';
  while Path <> '' do
  begin
    Split := Pos(';', Path);
    if Split = 0 then Split := Length(Path) + 1;
    Entry := Copy(Path, 1, Split - 1);
    Delete(Path, 1, Split);
    if (Entry <> '') and (CompareText(Entry, ExpandConstant('{app}\cli')) <> 0) then
    begin
      if Result <> '' then Result := Result + ';';
      Result := Result + Entry;
    end;
  end;
end;

procedure UpdatePath(Add: Boolean);
var
  Before, After: String;
begin
  { An unreadable value must never be replaced. }
  if RegValueExists(HKCU, 'Environment', 'Path') and not RegQueryStringValue(HKCU, 'Environment', 'Path', Before) then Exit;
  if not Add and (Pos(Uppercase(ExpandConstant('{app}\cli')), Uppercase(Before)) = 0) then Exit;
  After := PathWithoutUs(Before);
  if Add then
  begin
    if After <> '' then After := After + ';';
    After := After + ExpandConstant('{app}\cli');
  end;
  if After <> Before then RegWriteExpandStringValue(HKCU, 'Environment', 'Path', After);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep <> ssPostInstall then Exit;
  if WizardIsTaskSelected('addpath') then UpdatePath(True);
  if not HasWebView then SuppressibleMsgBox(CustomMessage('NoWebView'), mbInformation, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Data: String;
begin
  if CurUninstallStep = usUninstall then UpdatePath(False);
  if CurUninstallStep <> usPostUninstall then Exit;
  Data := ExpandConstant('{%USERPROFILE}\.cxm');
  if not UninstallSilent and DirExists(Data)
    and (MsgBox(FmtMessage(CustomMessage('RemoveData'), [Data]), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES) then
    DelTree(Data, True, True, True);
end;
