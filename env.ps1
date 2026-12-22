# Dot-source this file (". .\env.ps1") to use the project-local .NET SDK and NuGet cache.
# On a fresh clone the .NET 8 SDK is downloaded once into .\.dotnet (nothing is installed system-wide).
$root = $PSScriptRoot
$local = Join-Path $root ".dotnet"
if (-not (Test-Path (Join-Path $local "dotnet.exe"))) {
    Write-Host "First run: installing the .NET 8 SDK into $local (one time, about 200 MB)..." -ForegroundColor Cyan
    & (Join-Path $root ".tools\dotnet-install.ps1") -InstallDir $local -Channel 8.0 -NoPath
}
$env:DOTNET_ROOT = $local
$env:DOTNET_CLI_HOME = Join-Path $root ".dotnet-home"
$env:NUGET_PACKAGES = Join-Path $root ".nuget\packages"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$env:DOTNET_NOLOGO = "1"
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = "1"
$env:DOTNET_MULTILEVEL_LOOKUP = "0"
$env:PATH = "$env:DOTNET_ROOT;$env:PATH"
