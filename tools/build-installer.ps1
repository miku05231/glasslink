param(
    [string]$Version = "0.1.4"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$cache = Join-Path $PSScriptRoot ".cache"
$nsisDir = Join-Path $cache "nsis-3.11"
$nsis = Join-Path $nsisDir "makensis.exe"

$appExe = Join-Path $root "dist\win-x64\GlassLink.App.exe"
if (!(Test-Path $appExe)) {
    throw "dist\win-x64 不存在，请先运行 tools\publish-win.ps1"
}

New-Item -ItemType Directory -Force -Path $cache | Out-Null
if (!(Test-Path $nsis)) {
    $zip = Join-Path $cache "nsis.zip"
    if (!(Test-Path $zip)) {
        Write-Host "downloading NSIS..."
        Invoke-WebRequest -Uri "https://prdownloads.sourceforge.net/nsis/nsis-3.11.zip" -OutFile $zip
    }
    if (Test-Path $nsisDir) { Remove-Item $nsisDir -Recurse -Force }
    Expand-Archive -Path $zip -DestinationPath $cache -Force
}

$out = Join-Path $root "dist\GlassLinkSetup-$Version.exe"
if (Test-Path $out) { Remove-Item $out -Force }

& (Join-Path $PSScriptRoot "make-installer-art.ps1") -OutDir (Join-Path $root "installer") -Version $Version | Out-Null

& $nsis "/DROOT=$root" "/DAPP_VERSION=$Version" (Join-Path $root "installer\GlassLink.nsi")
if ($LASTEXITCODE -ne 0) {
    throw "makensis failed with exit code $LASTEXITCODE"
}

Get-Item $out | Format-List FullName, Length
