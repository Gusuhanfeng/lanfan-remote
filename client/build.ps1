$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$distPath = Join-Path $projectRoot 'dist/RemoteLink'
New-Item -ItemType Directory -Force $distPath,(Join-Path $distPath 'engine') | Out-Null
$frameworkPath = 'C:/Windows/Microsoft.NET/Framework64/v4.0.30319'
$wpfPath = Join-Path $frameworkPath 'WPF'
& (Join-Path $frameworkPath 'csc.exe') /nologo /target:winexe /platform:x64 /optimize+ /out:"$distPath/RemoteLink.exe" /r:"$wpfPath/PresentationFramework.dll" /r:"$wpfPath/PresentationCore.dll" /r:"$wpfPath/WindowsBase.dll" /r:"$frameworkPath/System.Net.Http.dll" /r:"$frameworkPath/System.Web.Extensions.dll" /r:"$frameworkPath/System.Security.dll" /r:"$frameworkPath/System.Xaml.dll" /r:"$frameworkPath/System.ServiceProcess.dll" (Join-Path $PSScriptRoot 'RemoteLink.cs') (Join-Path $PSScriptRoot 'MainWindow.cs') (Join-Path $PSScriptRoot 'Integration.cs') (Join-Path $PSScriptRoot 'Updater.cs') "/resource:$PSScriptRoot/update-public-key.xml,RemoteLink.UpdatePublicKey"
if ($LASTEXITCODE -ne 0) { throw 'Windows compilation failed' }
& (Join-Path $frameworkPath 'csc.exe') /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /out:"$distPath/UpdateLauncher.exe" /r:"$frameworkPath/System.Windows.Forms.dll" (Join-Path $PSScriptRoot 'UpdateLauncher.cs')
if ($LASTEXITCODE -ne 0) { throw 'Update launcher compilation failed' }
$engineSource = Join-Path $projectRoot 'artifacts/rustdesk-1.5.4-x86_64.exe'
if ((Get-FileHash $engineSource -Algorithm SHA256).Hash.ToLowerInvariant() -ne '9661a978cf138453dfffd6db3140fd5a8775a66c98bc676d247db576388673e0') { throw 'Engine hash mismatch' }
Copy-Item -LiteralPath $engineSource -Destination (Join-Path $distPath 'engine/rustdesk.exe')
Copy-Item -LiteralPath (Join-Path $projectRoot 'LICENSE.txt') -Destination (Join-Path $distPath 'RUSTDESK-LICENSE.txt')
$selfTest = Start-Process -FilePath (Join-Path $distPath 'RemoteLink.exe') -ArgumentList '--self-test' -Wait -PassThru -WindowStyle Hidden
if ($selfTest.ExitCode -ne 0) { throw 'Native self-test failed' }
Write-Output $distPath



$updateTest = Start-Process -FilePath (Join-Path $distPath 'RemoteLink.exe') -ArgumentList '--update-self-test' -Wait -PassThru -WindowStyle Hidden
if ($updateTest.ExitCode -ne 0) { throw 'Update verification tests failed' }
Write-Output 'Native DPAPI/quoting and updater signature/version/hash rejection tests passed.'
$uiReport = Join-Path $projectRoot 'artifacts/ui-test.json'
$uiTest = Start-Process -FilePath (Join-Path $distPath 'RemoteLink.exe') -ArgumentList '--ui-self-test', ('"{0}"' -f $uiReport) -Wait -PassThru -WindowStyle Hidden
if ($uiTest.ExitCode -ne 0) { throw 'Native UI navigation/permission/layout tests failed' }
Write-Output 'Native UI navigation, registration, search, permission and narrow-layout tests passed.'
