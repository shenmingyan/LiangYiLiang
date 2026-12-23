param(
    [string]$Version = '0.4.2',
    [string]$Runtime = 'win-x64'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$runner = Join-Path $PSScriptRoot 'dotnet.ps1'
$localFeed = Join-Path $root '.tools\localfeed'
$publishScript = Join-Path $PSScriptRoot 'publish.ps1'
$installerProject = Join-Path $root 'src\LiangYiLiang.Installer\LiangYiLiang.Installer.csproj'
$appOut = Join-Path $root "artifacts\publish\$Runtime"
$payloadDir = Join-Path $root 'artifacts\installer'
$payload = Join-Path $payloadDir 'payload.zip'
$setupOut = Join-Path $payloadDir "publish\$Runtime"
$setupExe = Join-Path $setupOut 'LiangYiLiang-Setup.exe'
$artifactExe = Join-Path $root "artifacts\LiangYiLiang-Setup-$Version.exe"

function Invoke-Dotnet {
    param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Arguments)
    & $runner @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet $($Arguments -join ' ') failed with exit code $LASTEXITCODE"
    }
}

Write-Output '1/4  Building and packaging the app payload...'
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $publishScript -Runtime $Runtime -Version $Version
if ($LASTEXITCODE -ne 0) {
    throw "App publish failed with exit code $LASTEXITCODE"
}
if (-not (Test-Path -LiteralPath (Join-Path $appOut 'LiangYiLiang.exe'))) {
    throw "App publish output is incomplete: $appOut"
}

Write-Output '2/4  Packing the app payload for the installer...'
New-Item -ItemType Directory -Path $payloadDir -Force | Out-Null
if (Test-Path -LiteralPath $payload) {
    Remove-Item -LiteralPath $payload -Force
}
Compress-Archive -Path (Join-Path $appOut '*') -DestinationPath $payload -CompressionLevel Optimal

Write-Output '3/4  Building the setup wizard (single self-contained EXE)...'
if (Test-Path -LiteralPath $localFeed) {
    Invoke-Dotnet restore $installerProject --source $localFeed --ignore-failed-sources
}
else {
    Invoke-Dotnet restore $installerProject
}
if (Test-Path -LiteralPath $setupOut) {
    Remove-Item -LiteralPath $setupOut -Recurse -Force
}
Invoke-Dotnet publish $installerProject -c Release -r $Runtime --self-contained true --no-restore --output $setupOut
if (-not (Test-Path -LiteralPath $setupExe)) {
    throw "Setup publish did not produce LiangYiLiang-Setup.exe"
}

Write-Output '4/4  Publishing the ready-to-run setup file...'
Copy-Item -LiteralPath $setupExe -Destination $artifactExe -Force
$hash = (Get-FileHash -LiteralPath $artifactExe -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $(Split-Path $artifactExe -Leaf)" | Set-Content -LiteralPath (Join-Path (Join-Path $root 'artifacts') "LiangYiLiang-Setup-$Version.sha256.txt") -Encoding ASCII
Write-Output "Setup program: $artifactExe"
Write-Output "SHA-256:       $hash"
