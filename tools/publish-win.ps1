param(
    [string]$Out = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($Out)) {
    $Out = Join-Path $root "dist\win-x64"
}

$dotnet = Join-Path (Split-Path -Parent $root) ".tools\dotnet\dotnet.exe"
if (!(Test-Path $dotnet)) {
    $dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
}
if (-not $dotnet) {
    throw "dotnet not found; expected .tools\dotnet\dotnet.exe"
}
$env:DOTNET_ROOT = Split-Path -Parent $dotnet

Write-Host "publishing to $Out with $dotnet"
& $dotnet publish (Join-Path $root "src\windows\GlassLink.App\GlassLink.App.csproj") `
    -c Release -r win-x64 --self-contained true `
    -p:Platform=x64 -p:WindowsAppSDKSelfContained=true `
    -o $Out
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

Get-ChildItem -Path $Out -Recurse -Filter *.pdb -ErrorAction SilentlyContinue | Remove-Item -Force
$zip = Join-Path $root "dist\GlassLink-win-x64.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $Out "*") -DestinationPath $zip -Force
Write-Host "done: $zip"
