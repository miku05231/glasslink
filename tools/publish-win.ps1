param(
    [string]$Out = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($Out)) {
    $Out = Join-Path $root "dist\win-x64"
}

Write-Host "publishing to $Out"
dotnet publish (Join-Path $root "src\windows\GlassLink.App\GlassLink.App.csproj") `
    -c Release -r win-x64 --self-contained true `
    -p:Platform=x64 -p:WindowsAppSDKSelfContained=true `
    -o $Out

$zip = Join-Path $root "dist\GlassLink-win-x64.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $Out "*") -DestinationPath $zip -Force
Write-Host "done: $zip"
