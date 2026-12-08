param([string]$InnoCompiler)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
if (!$InnoCompiler) {
    $candidates = @((Join-Path $env:LOCALAPPDATA 'Programs/Inno Setup 6/ISCC.exe'), (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6/ISCC.exe'))
    $InnoCompiler = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}
if (!$InnoCompiler) { throw 'Inno Setup compiler is required for the installation fixture test.' }
$testRoot = Join-Path $projectRoot ('artifacts/install-test-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testRoot -Force | Out-Null
$payload = Join-Path $projectRoot 'artifacts/installer-test-payload.txt'
[IO.File]::WriteAllText($payload, 'new-fixture-installation-payload')
& $InnoCompiler (Join-Path $PSScriptRoot 'installer-fixture.iss') | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Fixture installer compilation failed' }
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$stub = Join-Path $testRoot 'InstallStub.exe'
& $compiler /nologo /target:exe /platform:x64 "/out:$stub" (Join-Path $PSScriptRoot 'InstallStub.cs')
if ($LASTEXITCODE -ne 0) { throw 'Fixture stub compilation failed' }
$fixtureInstaller = Join-Path $projectRoot 'artifacts/installer-fixture.exe'

function Assert-True($Value, [string]$Message) { if (!$Value) { throw $Message } }
function Invoke-Fixture([string]$Directory, [string]$Name) {
    $log = Join-Path $testRoot ($Name + '.log')
    $run = Start-Process -FilePath $fixtureInstaller -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/SP-','/NORESTART', ('/DIR="{0}"' -f $Directory), ('/LOG="{0}"' -f $log) -Wait -PassThru -WindowStyle Hidden
    return $run.ExitCode
}
function Wait-File([string]$File) {
    $deadline = [DateTime]::UtcNow.AddSeconds(10)
    while (!(Test-Path -LiteralPath $File)) {
        if ([DateTime]::UtcNow -gt $deadline) { throw 'Fixture process did not produce its result' }
        Start-Sleep -Milliseconds 40
    }
}
function Start-Holder([string]$Directory, [int]$Milliseconds, [string]$Name) {
    New-Item -ItemType Directory -Force $Directory | Out-Null
    $exe = Join-Path $Directory 'RemoteLink.exe'
    Copy-Item -LiteralPath $stub -Destination $exe -Force
    $ready = Join-Path $testRoot ($Name + '-ready.txt')
    $exitFile = Join-Path $testRoot ($Name + '-exit.txt')
    $process = Start-Process -FilePath $exe -ArgumentList '--hold', ('"{0}"' -f $ready), $Milliseconds, ('"{0}"' -f $exitFile) -PassThru -WindowStyle Hidden
    Wait-File $ready
    return @{ Process = $process; Exe = $exe; Exit = $exitFile }
}

$source = [IO.File]::ReadAllText((Join-Path $projectRoot 'client/RemoteLink.cs'))
$managedMutex = [Regex]::Match($source, 'new Mutex\(false,"([^"]+)"').Groups[1].Value.Replace('\\', '\')
$setupText = [IO.File]::ReadAllText((Join-Path $projectRoot 'client/installer.iss'))
$installerMutex = [Regex]::Match($setupText, '(?m)^AppMutex=(.+)\r?$').Groups[1].Value.Trim()
Assert-True ($managedMutex -eq $installerMutex -and $managedMutex.Length -gt 0) 'Installer/manager mutex contract mismatch'

# Real Inno installation work is confined to isolated test directories: no registry, shortcuts or product data.
$fresh = Join-Path $testRoot 'fresh install'
Assert-True ((Invoke-Fixture $fresh 'fresh') -eq 0) 'Fresh fixture installation failed'
Assert-True ([IO.File]::ReadAllText((Join-Path $fresh 'RemoteLink.exe')) -eq [IO.File]::ReadAllText($payload)) 'Fresh payload mismatch'
$config = Join-Path $fresh 'service.config'
[IO.File]::WriteAllText($config, 'https://fixture.invalid')
Assert-True ((Invoke-Fixture $fresh 'upgrade') -eq 0) 'Fixture overwrite installation failed'
Assert-True ([IO.File]::ReadAllText($config) -eq 'https://fixture.invalid') 'Existing service configuration overwritten'

$locked = Join-Path $testRoot 'locked install'
$holder = Start-Holder $locked 4000 'locked'
$originalHash = (Get-FileHash -LiteralPath $holder.Exe).Hash
try {
    Assert-True ((Invoke-Fixture $locked 'locked') -ne 0) 'Running executable was not rejected'
    Assert-True ((Get-FileHash -LiteralPath $holder.Exe).Hash -eq $originalHash) 'Locked file was modified'
    Assert-True ([IO.File]::ReadAllText((Join-Path $testRoot 'locked.log')).Contains('Pre-install executable access check failed')) 'Expected file-access preflight was not reached'
} finally { $holder.Process.WaitForExit(); $holder.Process.Dispose() }
Assert-True ((Invoke-Fixture $locked 'after-exit') -eq 0) 'Overwrite after process exit failed'

$readOnly = Join-Path $testRoot 'readonly install'
New-Item -ItemType Directory -Force $readOnly | Out-Null
$readOnlyFile = Join-Path $readOnly 'RemoteLink.exe'
Copy-Item -LiteralPath $stub -Destination $readOnlyFile
[IO.File]::SetAttributes($readOnlyFile, [IO.FileAttributes]::ReadOnly)
try {
    Assert-True ((Invoke-Fixture $readOnly 'readonly') -ne 0) 'Readonly executable was not rejected'
    Assert-True ((Get-FileHash -LiteralPath $readOnlyFile).Hash -eq $originalHash) 'Readonly executable was modified'
} finally { [IO.File]::SetAttributes($readOnlyFile, [IO.FileAttributes]::Normal) }

$restricted = Join-Path $testRoot 'restricted install'
New-Item -ItemType Directory -Force $restricted | Out-Null
$originalAcl = Get-Acl -LiteralPath $restricted
$restrictedAcl = Get-Acl -LiteralPath $restricted
$sid = [Security.Principal.WindowsIdentity]::GetCurrent().User
$denial = New-Object Security.AccessControl.FileSystemAccessRule($sid, [Security.AccessControl.FileSystemRights]::CreateFiles, [Security.AccessControl.AccessControlType]::Deny)
$restrictedAcl.AddAccessRule($denial)
try {
    Set-Acl -LiteralPath $restricted -AclObject $restrictedAcl
    Assert-True ((Invoke-Fixture $restricted 'restricted') -ne 0) 'Unwritable target directory was not rejected'
    Assert-True (!(Test-Path -LiteralPath (Join-Path $restricted 'RemoteLink.exe'))) 'Installation began in unwritable directory'
} finally { Set-Acl -LiteralPath $restricted -AclObject $originalAcl }

# Exercise the exact production handoff assembly without its UI error handler.
$handoffCopy = Join-Path $testRoot 'UpdateLauncher.exe'
Copy-Item -LiteralPath (Join-Path $projectRoot 'dist/RemoteLink/UpdateLauncher.exe') -Destination $handoffCopy
$assembly = [Reflection.Assembly]::LoadFile($handoffCopy)
$setup = Join-Path $testRoot 'setup.exe'
Copy-Item -LiteralPath $stub -Destination $setup
$setupHash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant()
$handoffDir = Join-Path $testRoot 'handoff with spaces'
$holder = Start-Holder $handoffDir 1500 'handoff'
$stubLog = Join-Path $testRoot 'setup-arguments.txt'
$previousStubLog = $env:LANFAN_STUB_LOG
try {
    $env:LANFAN_STUB_LOG = $stubLog
    $launcherArgs = @($holder.Process.Id, $holder.Process.StartTime.ToUniversalTime().Ticks, ('"{0}"' -f $setup), ('"{0}"' -f $handoffDir), $setupHash)
    $launcher = Start-Process -FilePath $handoffCopy -ArgumentList $launcherArgs -Wait -PassThru -WindowStyle Hidden
    Assert-True ($launcher.ExitCode -eq 0) 'Actual production handoff executable failed'
    Assert-True $holder.Process.HasExited 'Installer launched before the parent exited'
    Wait-File $stubLog
    $received = [IO.File]::ReadAllLines($stubLog)
    Assert-True ([Int64]$received[0] -ge [Int64][IO.File]::ReadAllText($holder.Exit)) 'Setup timing precedes parent exit'
    Assert-True ($received -contains "/DIR=$handoffDir") 'Directory argument with spaces was not preserved'
    $holder.Process.Dispose()

    $badLog = Join-Path $testRoot 'unexpected-setup.txt'
    $env:LANFAN_STUB_LOG = $badLog
    $rejected = $false
    try { [RemoteLink.UpdateHandoff]::Launch(2147483647, 0, $setup, $handoffDir, ('0' * 64), 100) | Out-Null } catch { $rejected = $true }
    Assert-True $rejected 'Wrong installer hash was accepted'
    Assert-True (!(Test-Path -LiteralPath $badLog)) 'Invalid installer was executed'

    $holder = Start-Holder (Join-Path $testRoot 'timeout-parent') 2500 'timeout'
    try {
        $rejected = $false
        try { [RemoteLink.UpdateHandoff]::Launch($holder.Process.Id, $holder.Process.StartTime.ToUniversalTime().Ticks, $setup, (Split-Path $holder.Exe), $setupHash, 100) | Out-Null } catch { $rejected = $true }
        Assert-True $rejected 'Live parent timeout was ignored'
        Assert-True (!$holder.Process.HasExited) 'Parent was forcibly terminated'
        Assert-True (!(Test-Path -LiteralPath $badLog)) 'Setup launched while parent still active'
        $rejected = $false
        try { [RemoteLink.UpdateHandoff]::Launch($holder.Process.Id, ($holder.Process.StartTime.ToUniversalTime().Ticks + 1), $setup, (Split-Path $holder.Exe), $setupHash, 100) | Out-Null } catch { $rejected = $true }
        Assert-True $rejected 'Parent identity mismatch was accepted'
    } finally { $holder.Process.WaitForExit(); $holder.Process.Dispose() }

    $tamperedSetup = Join-Path $testRoot 'tampered-setup.exe'
    Copy-Item -LiteralPath $stub -Destination $tamperedSetup
    $holder = Start-Holder (Join-Path $testRoot 'tamper-parent') 2000 'tamper'
    $tamperReady = Join-Path $testRoot 'tamper-completed.txt'
    $worker = Start-Process -FilePath $stub -ArgumentList '--tamper', ('"{0}"' -f $tamperedSetup), '300', ('"{0}"' -f $tamperReady) -PassThru -WindowStyle Hidden
    try {
        $rejected = $false
        try { [RemoteLink.UpdateHandoff]::Launch($holder.Process.Id, $holder.Process.StartTime.ToUniversalTime().Ticks, $tamperedSetup, (Split-Path $holder.Exe), $setupHash, 10000) | Out-Null } catch { $rejected = $true }
        Assert-True $rejected 'Installer altered during handoff was accepted'
        Wait-File $tamperReady
        Assert-True (!(Test-Path -LiteralPath $badLog)) 'Altered installer executed'
    } finally { $holder.Process.WaitForExit(); $holder.Process.Dispose(); $worker.WaitForExit(); $worker.Dispose() }
} finally { $env:LANFAN_STUB_LOG = $previousStubLog }

$report = [ordered]@{ ok=$true; kind='ISOLATED_WINDOWS_INSTALL_FIXTURE'; freshInstall=$true; overwriteAfterExit=$true; configPreserved=$true; runningExeRejected=$true; readonlyExeRejected=$true; unwritableDirectoryRejected=$true; handoffWaitsForExit=$true; quotedDirectory=$true; wrongHashRejected=$true; parentMismatchRejected=$true; changedDuringWaitRejected=$true; timeoutWithoutForceKill=$true; userInstallationModified=$false }
$report | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $projectRoot 'artifacts/installer-test-report.json') -Encoding utf8
$report | ConvertTo-Json
