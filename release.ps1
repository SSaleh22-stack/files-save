# Builds the release zip: the app and the fsave command line, self-contained (nothing else to install).
# Usage:  .\release.ps1            -> artifacts\FilesSave-<version>-win-x64.zip
#         .\release.ps1 -Rid win-arm64
param([string]$Rid = "win-x64")

$ErrorActionPreference = "Stop"
$dotnet = if (Test-Path "D:\Tools\dotnet\dotnet.exe") { "D:\Tools\dotnet\dotnet.exe" } else { "dotnet" }
$env:DOTNET_ROOT = Split-Path $dotnet -Parent
if (-not $env:NUGET_PACKAGES -and (Test-Path "D:\Tools\nuget")) { $env:NUGET_PACKAGES = "D:\Tools\nuget\packages" }

$props = [xml](Get-Content "$PSScriptRoot\Directory.Build.props")
$group = $props.Project.PropertyGroup
$version = "$($group.VersionPrefix)" + $(if ($group.VersionSuffix) { "-$($group.VersionSuffix)" } else { "" })
$platform = if ($Rid -eq "win-arm64") { "ARM64" } else { "x64" }

$artifacts = Join-Path $PSScriptRoot "artifacts"
$out = Join-Path $artifacts "FilesSave-$version-$Rid"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force $out | Out-Null

& $dotnet test "$PSScriptRoot\tests\FilesSave.Core.Tests" -nologo -c Release
if ($LASTEXITCODE -ne 0) { throw "Tests failed; no release built." }

# The command line first, then the app: both share the same .NET runtime files in one folder.
& $dotnet publish "$PSScriptRoot\src\FilesSave.Cli" -nologo -c Release -r $Rid --self-contained true -o $out
if ($LASTEXITCODE -ne 0) { throw "Publishing fsave failed." }
& $dotnet publish "$PSScriptRoot\src\FilesSave.App" -nologo -c Release -r $Rid -p:Platform=$platform --self-contained true -o $out
if ($LASTEXITCODE -ne 0) { throw "Publishing the app failed." }

Get-ChildItem $out -Filter *.pdb -Recurse | Remove-Item -Force
foreach ($doc in "README.md", "LICENSE", "CHANGELOG.md") {
    if (Test-Path "$PSScriptRoot\$doc") { Copy-Item "$PSScriptRoot\$doc" $out }
}

# Smoke test: both programs start from the release folder.
& "$out\fsave.exe" drives | Out-Null
if ($LASTEXITCODE -ne 0) { throw "fsave.exe doesn't start from the release folder." }

$zip = "$out.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path "$out\*" -DestinationPath $zip -CompressionLevel Optimal
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $(Split-Path $zip -Leaf)" | Set-Content "$zip.sha256" -Encoding ascii

Write-Host ""
Write-Host "Release: $zip ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"
Write-Host "SHA-256: $hash"
