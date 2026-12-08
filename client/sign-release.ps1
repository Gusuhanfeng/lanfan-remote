param([switch]$Initialize)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$keyFolder = Join-Path $env:LOCALAPPDATA 'WaveWaveStudio/ReleaseSigning'
$keyFile = Join-Path $keyFolder 'key.bin'
$publicFile = Join-Path $PSScriptRoot 'update-public-key.xml'
$rsa = New-Object System.Security.Cryptography.RSACryptoServiceProvider(3072)
$rsa.PersistKeyInCsp = $false
try {
    if (Test-Path -LiteralPath $keyFile) {
        $encryptedKey = [IO.File]::ReadAllBytes($keyFile)
        $keyBytes = [Security.Cryptography.ProtectedData]::Unprotect($encryptedKey, $null, [Security.Cryptography.DataProtectionScope]::CurrentUser)
        $rsa.FromXmlString([Text.Encoding]::UTF8.GetString($keyBytes))
    } elseif ($Initialize -and !(Test-Path -LiteralPath $publicFile)) {
        New-Item -ItemType Directory -Force $keyFolder | Out-Null
        $keyBytes = [Text.Encoding]::UTF8.GetBytes($rsa.ToXmlString($true))
        [IO.File]::WriteAllBytes($keyFile, [Security.Cryptography.ProtectedData]::Protect($keyBytes, $null, [Security.Cryptography.DataProtectionScope]::CurrentUser))
    } else { throw 'Signing key unavailable; restore the original key. Do not rotate an existing client trust key.' }
    $publicXml = $rsa.ToXmlString($false)
    if (Test-Path -LiteralPath $publicFile) {
        if ([IO.File]::ReadAllText($publicFile).Trim() -ne $publicXml) { throw 'Signing public key mismatch' }
    } else { [IO.File]::WriteAllText($publicFile, $publicXml) }
    if ($Initialize) { Write-Output 'Release public key initialized; private key remains DPAPI-protected outside project.'; return }
    $version = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'version.txt')).Trim()
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid version' }
    $installerPath = Join-Path $projectRoot 'dist/RemoteLink-setup.exe'
    if ([Diagnostics.FileVersionInfo]::GetVersionInfo($installerPath).ProductVersion.Trim() -ne $version) { throw 'Installer version mismatch' }
    if ([Reflection.AssemblyName]::GetAssemblyName((Join-Path $projectRoot 'dist/RemoteLink/RemoteLink.exe')).Version.ToString() -ne "$version.0") { throw 'Manager version mismatch' }
    $versionedName = "RemoteLink-$version-setup.exe"
    Copy-Item -LiteralPath $installerPath -Destination (Join-Path $projectRoot "dist/$versionedName")
    $manifest = [ordered]@{
        version = $version
        path = "/downloads/$versionedName"
        size = (Get-Item -LiteralPath $installerPath).Length
        sha256 = (Get-FileHash -LiteralPath $installerPath -Algorithm SHA256).Hash.ToLowerInvariant()
        notes = '重新设计设备、设置与账号界面；采用楷体和 Times New Roman，简化设备连接操作。'
    }
    $payload = [Text.Encoding]::UTF8.GetBytes(($manifest | ConvertTo-Json -Compress))
    $signature = $rsa.SignData($payload, [Security.Cryptography.CryptoConfig]::MapNameToOID('SHA256'))
    $envelope = @{ payload = [Convert]::ToBase64String($payload); signature = [Convert]::ToBase64String($signature) } | ConvertTo-Json -Compress
    [IO.File]::WriteAllText((Join-Path $projectRoot 'dist/latest.json'), $envelope)
    Write-Output "Signed release $version; private key not exported."
} finally { $rsa.Dispose() }
