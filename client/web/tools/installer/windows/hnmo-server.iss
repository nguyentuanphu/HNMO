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
; Overwrite HNMO Server.exe + app/ ONLY; strictly preserve data/ on upgrades.
Source: "{#SourceDir}\HNMO Server.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\app\*"; DestDir: "{app}\app"; Flags: ignoreversion recursesubdirs createallsubdirs
; Copy data/packs only if not already present so host saves and pgdata are never overwritten.
Source: "{#SourceDir}\data\packs\*"; DestDir: "{app}\data\packs"; Flags: onlyifdoesntexist recursesubdirs createallsubdirs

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
begin
  if CurUninstallStep = usPostUninstall then
  begin
    if not UninstallSilent then
    begin
      DataDir := ExpandConstant('{app}\data');
      LegacySaveDir := ExpandConstant('{app}\save');
      if DirExists(DataDir) or DirExists(LegacySaveDir) then
      begin
        if MsgBox('Keep my server saves and database (Recommended)?' + #13#10 + 'Click Yes to keep your saves and database, or No to delete all server data.' + #13#10#13#10 + 'Giữ lại dữ liệu lưu và cơ sở dữ liệu server (Khuyên dùng)?' + #13#10 + 'Chọn Yes (Có) để giữ lại dữ liệu lưu và cơ sở dữ liệu, hoặc No (Không) để xóa toàn bộ dữ liệu server.', mbConfirmation, MB_YESNO or MB_DEFBUTTON1) = IDNO then
        begin
          if DirExists(DataDir) then DelTree(DataDir, True, True, True);
          if DirExists(LegacySaveDir) then DelTree(LegacySaveDir, True, True, True);
        end;
      end;
    end;
  end;
end;
