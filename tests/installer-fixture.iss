[Setup]
AppId={{80AA5CD3-C989-4470-99F7-F4949A7DF13D}
AppName=Lanfan isolated installation test
AppVersion=1.0
DefaultDirName={tmp}\Lanfan-installation-fixture
PrivilegesRequired=lowest
Uninstallable=no
CreateUninstallRegKey=no
DisableProgramGroupPage=yes
DisableWelcomePage=yes
CloseApplications=no
OutputDir=..\artifacts
OutputBaseFilename=installer-fixture
Compression=lzma2
[Files]
Source: "..\artifacts\installer-test-payload.txt"; DestDir: "{app}"; DestName: "RemoteLink.exe"; Flags: ignoreversion
Source: "..\client\service.config.example"; DestDir: "{app}"; DestName: "service.config"; Flags: onlyifdoesntexist
#include "..\client\installer-checks.iss"
