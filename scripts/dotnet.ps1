param(
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$DotnetArgs
)

# Prefer the workspace-local SDK when present; otherwise use the normal dotnet SDK on PATH.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$localDotnet = Join-Path $root '.dotnet\dotnet.exe'
$useLocal = Test-Path -LiteralPath $localDotnet
$dotnet = if ($useLocal) { $localDotnet } else { (Get-Command dotnet.exe -ErrorAction Stop).Source }

if ($useLocal) {
    $env:DOTNET_ROOT = Join-Path $root '.dotnet'
    $env:DOTNET_CLI_HOME = Join-Path $root '.tools\dotnet-home'
    $env:NUGET_PACKAGES = Join-Path $root '.tools\nuget'
    $env:APPDATA = Join-Path $root '.tools\appdata\Roaming'
}
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'

if ($useLocal) {
    foreach ($dir in @($env:DOTNET_CLI_HOME, $env:NUGET_PACKAGES, $env:APPDATA, (Join-Path $env:APPDATA 'NuGet'))) {
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
    }
}

$ErrorActionPreference = 'Continue'
& $dotnet @DotnetArgs 2>&1 | ForEach-Object { "$_" }
exit $LASTEXITCODE
