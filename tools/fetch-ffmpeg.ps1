param(
    [string]$Dest = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($Dest)) {
    $Dest = Join-Path $root "runtime\ffmpeg"
}

$url = "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-n8.1-latest-win64-gpl-shared-8.1.zip"
$temp = Join-Path $env:TEMP "glasslink-ffmpeg.zip"
$extract = Join-Path $env:TEMP "glasslink-ffmpeg"

Write-Host "downloading FFmpeg 8.1 shared build..."
Invoke-WebRequest -Uri $url -OutFile $temp
if (Test-Path $extract) { Remove-Item $extract -Recurse -Force }
Expand-Archive -Path $temp -DestinationPath $extract -Force

$bin = Get-ChildItem $extract -Directory | Select-Object -First 1
$src = Join-Path $bin.FullName "bin"
New-Item -ItemType Directory -Force -Path $Dest | Out-Null
Get-ChildItem $src -Filter *.dll | Copy-Item -Destination $Dest -Force
Copy-Item (Join-Path $src "ffmpeg.exe") -Destination $Dest -Force
Copy-Item (Join-Path $src "ffprobe.exe") -Destination $Dest -Force

Remove-Item $temp -Force
Remove-Item $extract -Recurse -Force
Write-Host "FFmpeg ready at $Dest"
