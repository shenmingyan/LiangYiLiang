param([Parameter(Mandatory = $true)][string]$Path)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
$image = [System.Drawing.Image]::FromFile($Path)
try {
    [System.Windows.Forms.Clipboard]::SetImage($image)
    Write-Output 'clipboard-image-set'
}
finally {
    $image.Dispose()
}
