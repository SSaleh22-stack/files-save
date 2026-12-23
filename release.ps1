# Builds the release: an all-users MSI installer and a portable zip, both self-contained (nothing else to install).
# Usage:  .\release.ps1                 -> artifacts\SpaceShift-<version>-win-x64.msi and .zip
#
# Signing switches on by itself once a certificate is configured, through environment variables:
#   SPACESHIFT_SIGN_THUMBPRINT   SHA-1 thumbprint of a code-signing certificate in your certificate store, or
#   SPACESHIFT_SIGN_DLIB + SPACESHIFT_SIGN_METADATA   Azure Trusted Signing (signtool /dlib /dmdf)
#   SPACESHIFT_SIGN_TIMESTAMP    timestamp server (default http://timestamp.digicert.com)
#
# The app's updater needs the MSI signed with the project's key (the rules key), which this script does when
#   SPACESHIFT_RELEASE_KEY      is the path to that private key (.pem). Upload the .msi.sig with the release.
param([string]$Rid = "win-x64")

$ErrorActionPreference = "Stop"
$dotnet = if (Test-Path "D:\Tools\dotnet\dotnet.exe") { "D:\Tools\dotnet\dotnet.exe" } else { "dotnet" }
$env:DOTNET_ROOT = Split-Path $dotnet -Parent
if (-not $env:NUGET_PACKAGES -and (Test-Path "D:\Tools\nuget")) { $env:NUGET_PACKAGES = "D:\Tools\nuget\packages" }

$props = [xml](Get-Content "$PSScriptRoot\Directory.Build.props")
$group = $props.Project.PropertyGroup
$numeric = "$($group.VersionPrefix)".Trim()
$version = $numeric + $(if ("$($group.VersionSuffix)".Trim()) { "-$("$($group.VersionSuffix)".Trim())" } else { "" })
$platform = if ($Rid -eq "win-arm64") { "ARM64" } else { "x64" }

$artifacts = Join-Path $PSScriptRoot "artifacts"
$stage = Join-Path $artifacts "stage-$Rid"
$portable = Join-Path $artifacts "SpaceShift-$version-$Rid"
foreach ($dir in $stage, $portable) { if (Test-Path $dir) { Remove-Item $dir -Recurse -Force } }
New-Item -ItemType Directory -Force $stage | Out-Null

& $dotnet test "$PSScriptRoot\tests\SpaceShift.Core.Tests" -nologo -c Release
if ($LASTEXITCODE -ne 0) { throw "Tests failed; no release built." }

# The command line and the helper first, then the app: all share the same .NET runtime files in one folder.
& $dotnet publish "$PSScriptRoot\src\SpaceShift.Cli" -nologo -c Release -r $Rid --self-contained true -o $stage
if ($LASTEXITCODE -ne 0) { throw "Publishing sshift failed." }
& $dotnet publish "$PSScriptRoot\src\SpaceShift.Helper" -nologo -c Release -r $Rid --self-contained true -o $stage
if ($LASTEXITCODE -ne 0) { throw "Publishing the helper failed." }
& $dotnet publish "$PSScriptRoot\src\SpaceShift.App" -nologo -c Release -r $Rid -p:Platform=$platform --self-contained true -o $stage
if ($LASTEXITCODE -ne 0) { throw "Publishing the app failed." }

Get-ChildItem $stage -Filter *.pdb -Recurse | Remove-Item -Force
foreach ($doc in "README.md", "LICENSE", "CHANGELOG.md") {
    if (Test-Path "$PSScriptRoot\$doc") { Copy-Item "$PSScriptRoot\$doc" $stage }
}

# ---------------------------------------------------------------- signing (only when configured)
function Find-SignTool {
    $kits = "${env:ProgramFiles(x86)}\Windows Kits\10\bin"
    if (-not (Test-Path $kits)) { return $null }
    Get-ChildItem $kits -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
        Where-Object { $_.Directory.Name -eq "x64" } | Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
}
$signArgs = $null
if ($env:SPACESHIFT_SIGN_THUMBPRINT) { $signArgs = @("/sha1", $env:SPACESHIFT_SIGN_THUMBPRINT) }
elseif ($env:SPACESHIFT_SIGN_DLIB -and $env:SPACESHIFT_SIGN_METADATA) { $signArgs = @("/dlib", $env:SPACESHIFT_SIGN_DLIB, "/dmdf", $env:SPACESHIFT_SIGN_METADATA) }
$signTool = if ($signArgs) { Find-SignTool } else { $null }
if ($signArgs -and -not $signTool) { throw "Signing is configured but signtool.exe wasn't found (install the Windows SDK)." }
$timestamp = if ($env:SPACESHIFT_SIGN_TIMESTAMP) { $env:SPACESHIFT_SIGN_TIMESTAMP } else { "http://timestamp.digicert.com" }
function Sign-Files([string[]]$files) {
    if (-not $signTool) { return }
    & $signTool sign /fd SHA256 /tr $timestamp /td SHA256 @signArgs @files
    if ($LASTEXITCODE -ne 0) { throw "Signing failed." }
}
if ($signTool) {
    Write-Host "Signing with $signTool"
    Sign-Files (Get-ChildItem $stage -File | Where-Object { $_.Name -in "SpaceShift.exe", "SpaceShift.Helper.exe", "sshift.exe" -or $_.Name -like "SpaceShift*.dll" } | ForEach-Object FullName)
} else {
    Write-Host "Not signing: no certificate configured (see the top of release.ps1)."
}

# Smoke test: the command line starts from the release folder.
& "$stage\sshift.exe" drives | Out-Null
if ($LASTEXITCODE -ne 0) { throw "sshift.exe doesn't start from the release folder." }

# ---------------------------------------------------------------- portable zip (no admin helper: it only runs from Program Files)
Copy-Item $stage $portable -Recurse
Get-ChildItem $portable -Filter "SpaceShift.Helper.*" | Remove-Item -Force
$zip = "$portable.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path "$portable\*" -DestinationPath $zip -CompressionLevel Optimal

# ---------------------------------------------------------------- MSI
$rtf = Join-Path $artifacts "License.rtf"
$escaped = (Get-Content "$PSScriptRoot\LICENSE" -Raw).Replace('\', '\\').Replace('{', '\{').Replace('}', '\}') -replace "`r?`n", "\par`r`n"
Set-Content $rtf -Encoding ascii -Value ("{\rtf1\ansi\deff0{\fonttbl{\f0\fswiss Segoe UI;}}\fs18`r`n" + $escaped + "}")
$msiOut = Join-Path $artifacts "msi-$Rid"
& $dotnet build "$PSScriptRoot\installer\SpaceShift.Installer.wixproj" -nologo -c Release -o $msiOut `
    "-p:PublishDir=$stage" "-p:ProductVersion=$numeric" "-p:LicenseRtf=$rtf"
if ($LASTEXITCODE -ne 0) { throw "Building the MSI failed." }
$msi = Join-Path $artifacts "SpaceShift-$version-$Rid.msi"
# A real copy: the build hard-links its output to installer\obj, so a moved file would be overwritten by the next build.
# Removing the old file first keeps any other name it still has from being written through.
if (Test-Path $msi) { Remove-Item $msi -Force }
Copy-Item (Join-Path $msiOut "SpaceShift.msi") $msi
Sign-Files @($msi)

# Signature for the app's updater (Settings > Updates), which only installs an MSI signed with the project's key.
# Made after Authenticode signing, which changes the file.
if (Test-Path "$msi.sig") { Remove-Item "$msi.sig" -Force }
if ($env:SPACESHIFT_RELEASE_KEY) {
    & "$stage\sshift.exe" sign-release $msi --key $env:SPACESHIFT_RELEASE_KEY
    if ($LASTEXITCODE -ne 0) { throw "Signing the MSI for the updater failed." }
} else {
    Write-Warning "SPACESHIFT_RELEASE_KEY isn't set, so there is no $(Split-Path $msi -Leaf).sig: the app's updater won't install this release and sends users to the release page instead."
}

foreach ($file in $zip, $msi) {
    $hash = (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $(Split-Path $file -Leaf)" | Set-Content "$file.sha256" -Encoding ascii
    Write-Host ("{0} ({1} MB)  SHA-256 {2}" -f $file, [math]::Round((Get-Item $file).Length / 1MB, 1), $hash)
}
