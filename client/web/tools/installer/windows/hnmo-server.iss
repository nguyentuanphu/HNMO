#ifndef SourceDir
  #define SourceDir "..\..\..\..\dist\HNMO-win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\..\..\..\dist"
#endif
#ifndef AppVersion
  #define AppVersion "1.1.0"
#endif

[Setup]
AppId={{8D7E4A65-2A7E-4B1B-9F7F-9A41D9F0B501}
AppName=HNMO Server
AppVersion={#AppVersion}
DefaultDirName={sd}\HNMO-Server
DefaultGroupName=HNMO Server
PrivilegesRequired=lowest
OutputDir={#OutputDir}
OutputBaseFilename=HNMO-Server-Setup
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
DisableProgramGroupPage=yes
DirExistsWarning=no

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut / Tạo biểu tượng trên màn hình nền"; GroupDescription: "Additional shortcuts / Lối tắt bổ sung:"
Name: "firewall"; Description: "Allow LAN / direct connections (local ports; not needed for Cloudflare Tunnel) / Cho phép kết nối LAN / trực tiếp (cổng nội bộ; không cần cho Cloudflare Tunnel)"; GroupDescription: "Optional network rules / Quy tắc mạng tùy chọn:"; Flags: unchecked

[Files]
; Overwrite HNMO Server.exe + sidecars + app/ (including app/Data/packs) ONLY; strictly preserve save/ on upgrades.
Source: "{#SourceDir}\HNMO Server.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\HNMO Server.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\HNMO Server.runtimeconfig.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\HNMO Server.deps.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\app\*"; DestDir: "{app}\app"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\HNMO Server"; Filename: "{app}\HNMO Server.exe"; WorkingDir: "{app}"
Name: "{group}\Uninstall HNMO Server"; Filename: "{uninstallexe}"
Name: "{autodesktop}\HNMO Server"; Filename: "{app}\HNMO Server.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "netsh"; Parameters: "advfirewall firewall add rule name=""HNMO Server (Web/Game)"" dir=in action=allow program=""{app}\app\web\HNMO.exe"" enable=yes profile=private"; Flags: runhidden waituntilterminated; Tasks: firewall
Filename: "{app}\HNMO Server.exe"; WorkingDir: "{app}"; Description: "Start HNMO Server now / Khởi động HNMO Server ngay"; Flags: nowait postinstall skipifsilent

[Code]
function NextButtonClick(CurPageID: Integer): Boolean;
var
  TargetDir: String;
begin
  Result := True;
  if CurPageID = wpSelectDir then
  begin
    TargetDir := ExpandConstant('{app}');
    if FileExists(TargetDir + '\HNMO Client.exe') or DirExists(TargetDir + '\client') then
    begin
      MsgBox('Do not install HNMO Server inside the HNMO Desktop Client folder. Choose a dedicated folder such as HNMO-Server on your system drive.' + #13#10 + 'Không cài đặt HNMO Server bên trong thư mục HNMO Desktop Client. Hãy chọn một thư mục riêng như HNMO-Server trên ổ hệ thống.', mbError, MB_OK);
      Result := False;
    end;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
  LegacySaveDir: String;
  SavedPaths: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    if not UninstallSilent then
    begin
      DataDir := ExpandConstant('{app}\data');
      LegacySaveDir := ExpandConstant('{app}\save');
      SavedPaths := '';
      if DirExists(LegacySaveDir) then
        SavedPaths := SavedPaths + #13#10 + '  ' + LegacySaveDir;
      if DirExists(DataDir) then
        SavedPaths := SavedPaths + #13#10 + '  ' + DataDir;
      if SavedPaths <> '' then
      begin
        MsgBox('Your server saves and database were kept and were not deleted:' + SavedPaths + #13#10#13#10 + 'Dữ liệu lưu và cơ sở dữ liệu server của bạn đã được giữ lại và không bị xóa:' + SavedPaths, mbInformation, MB_OK);
      end;
    end;
  end;
end;
