[Code]
function ProbeOpenFile(Name: String; Access, Share, Security, Disposition, Flags, Template: LongWord): THandle;
  external 'CreateFileW@kernel32.dll stdcall';
function ProbeCloseFile(Handle: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';
function ProbeTickCount: LongWord;
  external 'GetTickCount@kernel32.dll stdcall';

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Directory, Probe, Existing: String;
  Handle: THandle;
  ErrorCode: LongInt;
  Files: array[0..2] of String;
  Index: Integer;
begin
  Result := '';
  Directory := ExpandConstant('{app}');
  if not ForceDirectories(Directory) then begin
    Result := '无法写入所选安装目录。请返回选择可写目录，或手动以管理员身份启动安装器。';
    Exit;
  end;
  Probe := AddBackslash(Directory) + '.lanfan-install-' + IntToStr(ProbeTickCount) + '.tmp';
  if FileExists(Probe) then begin
    Result := '安装目录检查暂未完成，请稍后重试。';
    Exit;
  end;
  if not SaveStringToFile(Probe, 'install-check', False) then begin
    Result := '当前账号没有安装目录的写入权限。请返回选择可写目录，或手动以管理员身份启动安装器。';
    Exit;
  end;
  if not DeleteFile(Probe) then begin
    Result := '当前账号没有安装目录的删除权限，无法安全升级。请更换目录或手动以管理员身份启动安装器。';
    Exit;
  end;
  Files[0] := 'RemoteLink.exe';
  Files[1] := 'UpdateLauncher.exe';
  Files[2] := 'engine\rustdesk.exe';
  for Index := 0 to 2 do begin
    Existing := AddBackslash(Directory) + Files[Index];
    if FileExists(Existing) then begin
    { Open for exclusive write/delete access; do not modify the existing file. }
    Handle := ProbeOpenFile(Existing, $40010000, 0, 0, 3, $80, 0);
    if Handle = THandle(-1) then begin
      ErrorCode := DLLGetLastError;
      Log('Pre-install executable access check failed: ' + IntToStr(ErrorCode));
      Result := '安装尚未开始：无法替换现有程序。请先退出所有澜翻远程窗口，再重试。' + #13#10 +
        '若已退出，请检查程序文件是否只读、安装目录权限是否足够；不要跳过该文件。';
      Exit;
    end;
      ProbeCloseFile(Handle);
    end;
  end;
end;
