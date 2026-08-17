; BUKA 安装包脚本（Inno Setup 6）
; 编译：ISCC.exe /DAppArch=x64 /DPublishDir=<repo-root>\publish\win-x64 scripts\setup.iss
;       ISCC.exe /DAppArch=arm64 /DPublishDir=<repo-root>\publish\win-arm64 scripts\setup.iss

#ifndef AppArch
  #define AppArch "x64"
#endif
#ifndef PublishDir
  #define PublishDir "..\publish\win-x64"
#endif

#define MyAppName "BUKA"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "BUKA"
#define MyAppExeName "BUKA.exe"

[Setup]
AppId={{8B9E5A1D-4C2F-4B7A-9E3D-1A2B3C4D5E6F}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
OutputDir=..\publish
OutputBaseFilename=BUKA-Setup-{#AppArch}-v{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
#if AppArch == "arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
SetupIconFile=..\src\dsh-gui\icon.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
VersionInfoVersion={#MyAppVersion}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式(&D)"; GroupDescription: "附加图标:"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "立即运行 {#MyAppName}"; Flags: nowait postinstall skipifsilent

[Code]
const
  // WebView2 Runtime 的注册表客户端键（Evergreen）
  WEBVIEW2_KEY = 'SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';
  WEBVIEW2_KEY_64 = 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';
#if AppArch == "arm64"
  WEBVIEW2_URL = 'https://go.microsoft.com/fwlink/p/?LinkId=2099617';
#else
  WEBVIEW2_URL = 'https://go.microsoft.com/fwlink/p/?LinkId=2124703';
#endif

function IsWebView2Installed(): Boolean;
begin
  Result := RegKeyExists(HKLM, WEBVIEW2_KEY)
         or RegKeyExists(HKLM, WEBVIEW2_KEY_64)
         or RegKeyExists(HKCU, WEBVIEW2_KEY);
end;

function InitializeSetup(): Boolean;
var
  ResultCode: Integer;
  InstallerPath: String;
begin
  Result := True;
  if not IsWebView2Installed() then
  begin
    if MsgBox('本程序需要 Microsoft Edge WebView2 运行时。' + #13#10 + #13#10 +
              '是否现在自动下载并安装？（约 150MB，需联网）', mbConfirmation, MB_YESNO) = IDYES then
    begin
      InstallerPath := ExpandConstant('{tmp}\WebView2Setup.exe');
      if DownloadTemporaryFile(WEBVIEW2_URL, InstallerPath, '', nil) = 0 then
      begin
        if not Exec(InstallerPath, '/silent /install', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
        begin
          MsgBox('WebView2 安装失败，请手动安装后重试。', mbError, MB_OK);
          Result := False;
        end;
      end
      else
      begin
        MsgBox('WebView2 下载失败，请检查网络后手动安装。', mbError, MB_OK);
        Result := False;
      end;
    end;
  end;
end;
