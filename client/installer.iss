[Setup]
AppId={{8F526072-89EA-4B54-8013-F46BC6968D40}
AppName=澜翻远程
AppVersion=0.1.5
AppPublisher=澜翻工作室
DefaultDirName={localappdata}\Programs\RemoteLink
DefaultGroupName=RemoteLink
DisableProgramGroupPage=yes
DisableWelcomePage=no
ShowLanguageDialog=no
CloseApplications=yes
AppMutex=Local\WaveWaveStudio.LanfanRemote
RestartApplications=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.18362
OutputDir=..\dist
OutputBaseFilename=RemoteLink-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
LicenseFile=..\LICENSE.txt
UninstallDisplayIcon={app}\RemoteLink.exe
[Languages]
Name: "chinesesimp"; MessagesFile: "languages\ChineseSimplified.isl"
[Messages]
WelcomeLabel2=这将在您的电脑上安装 [name/ver]。%n%n使用同一个账号，连接自己的 Windows 设备。%n%n安装后可自行配置远控引擎与虚拟显示驱动；该步骤会单独请求管理员权限。
[Files]
Source: "..\dist\RemoteLink\*"; DestDir: "{app}"; Excludes: "service.config"; Flags: recursesubdirs createallsubdirs ignoreversion
Source: "..\dist\RemoteLink\service.config"; DestDir: "{app}"; Flags: onlyifdoesntexist
[Icons]
Name: "{autoprograms}\澜翻远程"; Filename: "{app}\RemoteLink.exe"
Name: "{autodesktop}\澜翻远程"; Filename: "{app}\RemoteLink.exe"; Tasks: desktopicon
[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; Flags: unchecked
[Run]
Filename: "{app}\RemoteLink.exe"; Description: "启动澜翻远程"; Flags: nowait postinstall skipifsilent
#include "installer-checks.iss"
