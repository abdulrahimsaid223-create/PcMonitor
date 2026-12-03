[CmdletBinding()]
param(
    [string]$Version
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    if ([string]::IsNullOrWhiteSpace($Version)) {
        [xml]$project = Get-Content (Join-Path $root "PcMonitor.csproj")
        $Version = [string]($project.Project.PropertyGroup.Version | Select-Object -First 1)
    }

    if ($Version -notmatch '^\d+\.\d+\.\d+$') {
        throw "Version must have three numeric parts (for example 1.0.0). Got '$Version'."
    }

    $publishDir = Join-Path $root "publish\win-x64"
    if (-not (Test-Path (Join-Path $publishDir "PcMonitor.exe"))) {
        throw "The published application was not found at $publishDir. Run scripts\publish.ps1 first."
    }

    $iscc = $null
    $command = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($command) {
        $iscc = $command.Source
    }
    else {
        $candidates = @(
            (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
            (Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe"),
            (Join-Path $env:ProgramFiles "Inno Setup 6\ISCC.exe")
        )
        $iscc = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
    }
    if (-not $iscc) {
        throw "Inno Setup 6 was not found. Install it from https://jrsoftware.org/isdl.php"
    }

    $script = Join-Path $root "installer\PcMonitor.iss"
    Write-Host "Building installer with $iscc (version $Version)"
    & $iscc "/DMyAppVersion=$Version" $script
    if ($LASTEXITCODE -ne 0) {
        throw "Inno Setup compilation failed with exit code $LASTEXITCODE."
    }

    $setup = Join-Path $root "artifacts\installer\PcMonitor-Setup.exe"
    if (-not (Test-Path $setup)) {
        throw "Inno Setup completed without producing $setup."
    }

    $sizeMb = [math]::Round((Get-Item $setup).Length / 1MB, 1)
    Write-Host "Installer ready: $setup ($sizeMb MB)"
}
finally {
    Pop-Location
}
