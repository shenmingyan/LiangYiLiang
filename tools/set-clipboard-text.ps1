param([Parameter(Mandatory = $true)][string]$Value)
$ErrorActionPreference = 'Stop'
Set-Clipboard -Value $Value
Write-Output 'clipboard-text-set'
