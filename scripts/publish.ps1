[CmdletBinding()]
param(
    [string]$Version,
    [string]$Output = "publish\win-x64"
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

    $dotnet = $null
    $candidates = @()
    $command = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($command) {
        $candidates += $command.Source
    }
    $candidates += (Join-Path $env:USERPROFILE ".dotnet\dotnet.exe")
    $candidates += (Join-Path $env:ProgramFiles "dotnet\dotnet.exe")

    foreach ($candidate in ($candidates | Select-Object -Unique)) {
        if (-not $candidate -or -not (Test-Path $candidate)) {
            continue
        }
        $sdks = & $candidate --list-sdks 2>$null
        if ($LASTEXITCODE -eq 0 -and ($sdks | Where-Object { $_ -match '^8\.' })) {
            $dotnet = $candidate
            break
        }
    }
    if (-not $dotnet) {
        throw "The .NET 8 SDK was not found. Install it from https://dotnet.microsoft.com/download/dotnet/8.0"
    }

    $outputPath = Join-Path $root $Output
    if (Test-Path $outputPath) {
        Remove-Item $outputPath -Recurse -Force
    }

    Write-Host "Publishing PcMonitor $Version to $outputPath"
    & $dotnet publish (Join-Path $root "PcMonitor.csproj") `
        -c Release `
        -r win-x64 `
        --self-contained true `
        -p:PublishProfile=win-x64 `
        -p:Version=$Version `
        -o $outputPath
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE."
    }

    $exe = Join-Path $outputPath "PcMonitor.exe"
    if (-not (Test-Path $exe)) {
        throw "Publish completed without producing $exe."
    }

    $fileVersion = (Get-Item $exe).VersionInfo.FileVersion
    Write-Host "Published executable version: $fileVersion"
    Write-Host "Published files: $((Get-ChildItem $outputPath -Recurse -File | Measure-Object).Count)"
}
finally {
    Pop-Location
}
