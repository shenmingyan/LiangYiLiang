param(
    [switch]$SkipSelfTest
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$runner = Join-Path $PSScriptRoot 'dotnet.ps1'
$localFeed = Join-Path $root '.tools\localfeed'
$coreTests = Join-Path $root 'tests\LiangYiLiang.Tests\LiangYiLiang.Tests.csproj'
$appProject = Join-Path $root 'src\LiangYiLiang.App\LiangYiLiang.App.csproj'

function Invoke-Dotnet {
    param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Arguments)
    & $runner @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet $($Arguments -join ' ') failed with exit code $LASTEXITCODE"
    }
}

if (Test-Path -LiteralPath $localFeed) {
    Invoke-Dotnet restore $coreTests --source $localFeed --ignore-failed-sources
    Invoke-Dotnet restore $appProject --source $localFeed --ignore-failed-sources
}
else {
    Invoke-Dotnet restore $coreTests
    Invoke-Dotnet restore $appProject
}

Invoke-Dotnet build $coreTests -c Release --no-restore
if (Test-Path -LiteralPath (Join-Path $root '.dotnet\dotnet.exe')) {
    $env:DOTNET_ROOT = Join-Path $root '.dotnet'
}
& (Join-Path $root 'tests\LiangYiLiang.Tests\bin\Release\net10.0\LiangYiLiang.Tests.exe')
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

if (-not $SkipSelfTest) {
    Invoke-Dotnet build $appProject -c Release --no-restore
    $appDll = Join-Path $root 'src\LiangYiLiang.App\bin\Release\net10.0-windows10.0.19041.0\LiangYiLiang.dll'
    $report = Join-Path $root 'docs\verification\self-test.md'
    & $runner $appDll --self-test $report
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
    Write-Output "Self-test report: $report"
}

Write-Output 'All requested tests passed.'
