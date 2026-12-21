# Builds SpaceShift and runs the tests, using the .NET SDK on D: when it's there.
# Usage:  .\build.ps1            build + test
#         .\build.ps1 -NoTests   build only
param([switch]$NoTests)

$dotnet = if (Test-Path "D:\Tools\dotnet\dotnet.exe") { "D:\Tools\dotnet\dotnet.exe" } else { "dotnet" }
$env:DOTNET_ROOT = Split-Path $dotnet -Parent
if (-not $env:NUGET_PACKAGES -and (Test-Path "D:\Tools\nuget")) { $env:NUGET_PACKAGES = "D:\Tools\nuget\packages" }

& $dotnet build "$PSScriptRoot\SpaceShift.slnx" -nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if (-not $NoTests) {
    & $dotnet test "$PSScriptRoot\SpaceShift.slnx" -nologo --no-build
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

Write-Host ""
Write-Host "App:   $PSScriptRoot\src\SpaceShift.App\bin\Debug\net10.0-windows10.0.19041.0\win-x64\SpaceShift.exe"
Write-Host "sshift: $PSScriptRoot\src\SpaceShift.Cli\bin\Debug\net10.0-windows10.0.19041.0\sshift.exe"
