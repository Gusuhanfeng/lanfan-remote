$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$artifactFolder = Join-Path $projectRoot 'artifacts'
$engineFile = Join-Path $artifactFolder 'rustdesk-1.5.4-x86_64.exe'
$expected = '9661a978cf138453dfffd6db3140fd5a8775a66c98bc676d247db576388673e0'
New-Item -ItemType Directory -Force $artifactFolder | Out-Null
if (!(Test-Path -LiteralPath $engineFile)) {
    $partialFile = "$engineFile.part"
    try {
        Invoke-WebRequest -Uri 'https://github.com/rustdesk/rustdesk/releases/download/1.5.4/rustdesk-1.5.4-x86_64.exe' -OutFile $partialFile
        if ((Get-FileHash -LiteralPath $partialFile -Algorithm SHA256).Hash.ToLowerInvariant() -ne $expected) { throw 'Official engine hash mismatch' }
        Move-Item -LiteralPath $partialFile -Destination $engineFile
    } finally { if (Test-Path -LiteralPath $partialFile) { Remove-Item -LiteralPath $partialFile } }
}
if ((Get-FileHash -LiteralPath $engineFile -Algorithm SHA256).Hash.ToLowerInvariant() -ne $expected) { throw 'Official engine hash mismatch' }
Write-Output 'Pinned official engine is ready. This script does not install or run it.'
