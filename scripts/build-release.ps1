[CmdletBinding()]
param(
    [string]$Version
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$project = Get-Content (Join-Path $root "PcMonitor.csproj")
    $Version = [string]($project.Project.PropertyGroup.Version | Select-Object -First 1)
}

& (Join-Path $PSScriptRoot "publish.ps1") -Version $Version
if ($LASTEXITCODE -ne 0) {
    throw "Publishing failed."
}

& (Join-Path $PSScriptRoot "build-installer.ps1") -Version $Version
if ($LASTEXITCODE -ne 0) {
    throw "Installer compilation failed."
}

Write-Host ""
Write-Host "Release $Version is ready:"
Write-Host "  artifacts\installer\PcMonitor-Setup.exe"
