param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$runner = Join-Path $PSScriptRoot 'dotnet.ps1'
$localFeed = Join-Path $root '.tools\localfeed'
$appProject = Join-Path $root 'src\LiangYiLiang.App\LiangYiLiang.App.csproj'
$testProject = Join-Path $root 'tests\LiangYiLiang.Tests\LiangYiLiang.Tests.csproj'

function Invoke-Dotnet {
    param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Arguments)
    & $runner @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet $($Arguments -join ' ') failed with exit code $LASTEXITCODE"
    }
}

foreach ($project in @($appProject, $testProject)) {
    if (Test-Path -LiteralPath $localFeed) {
        Invoke-Dotnet restore $project --source $localFeed --ignore-failed-sources
    }
    else {
        Invoke-Dotnet restore $project
    }
}

Invoke-Dotnet build $appProject -c $Configuration --no-restore
Invoke-Dotnet build $testProject -c $Configuration --no-restore
Write-Output "Build complete ($Configuration)."
