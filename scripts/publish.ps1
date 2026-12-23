param(
    [string]$Runtime = 'win-x64',
    [string]$Version = '0.4.2'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$runner = Join-Path $PSScriptRoot 'dotnet.ps1'
$localFeed = Join-Path $root '.tools\localfeed'
$project = Join-Path $root 'src\LiangYiLiang.App\LiangYiLiang.App.csproj'
$out = Join-Path $root "artifacts\publish\$Runtime"
$dist = Join-Path $root 'artifacts'

function Invoke-Dotnet {
    param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Arguments)
    & $runner @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet $($Arguments -join ' ') failed with exit code $LASTEXITCODE"
    }
}

if (Test-Path -LiteralPath $out) {
    Remove-Item -LiteralPath $out -Recurse -Force
}

if (Test-Path -LiteralPath $localFeed) {
    Invoke-Dotnet restore $project -r $Runtime --source $localFeed --ignore-failed-sources
}
else {
    Invoke-Dotnet restore $project -r $Runtime
}

Invoke-Dotnet publish $project -c Release -r $Runtime --self-contained true --no-restore --output $out

# End users do not need debug symbols; dropping them keeps the portable archive lean.
Get-ChildItem -LiteralPath $out -Filter '*.pdb' -File -ErrorAction SilentlyContinue | Remove-Item -Force
if (-not (Test-Path -LiteralPath (Join-Path $out 'LiangYiLiang.exe'))) {
    throw 'Publish did not produce LiangYiLiang.exe.'
}

New-Item -ItemType Directory -Path $dist -Force | Out-Null
$zip = Join-Path $dist "LiangYiLiang-$Version-$Runtime.zip"
if (Test-Path -LiteralPath $zip) {
    Remove-Item -LiteralPath $zip -Force
}
Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zip -CompressionLevel Optimal
$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $(Split-Path $zip -Leaf)" | Set-Content -LiteralPath (Join-Path $dist "LiangYiLiang-$Version-$Runtime.sha256.txt") -Encoding ASCII
Write-Output "Published directory: $out"
Write-Output "Portable archive:    $zip"
Write-Output "SHA-256:             $hash"
