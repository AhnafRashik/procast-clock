<#
.SYNOPSIS
  Builds the shareable release zip: release\ProCast-clock-<version>-win-x64.zip

.DESCRIPTION
  Runs the tests, publishes a self-contained single-file "ProCast clock.exe" (the target PC does NOT need
  .NET installed), and zips it together with the installer scripts. Used locally and by the GitHub
  release workflow.

.PARAMETER SkipTests
  Do not run the unit tests first.
#>
[CmdletBinding()]
param([switch]$SkipTests)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

# Find a .NET 8+ SDK: PATH first, then the per-user install location.
#    A dotnet.exe that only has runtimes (no SDK) is skipped.
function Test-Sdk([string]$exe) {
    if (-not $exe -or -not (Test-Path $exe)) { return $false }
    $sdks = & $exe --list-sdks 2>$null
    return [bool]($sdks | Where-Object { $_ -match '^(8|9|[1-9]\d)\.' })
}
$dotnet = $null
foreach ($candidate in @((Get-Command dotnet -ErrorAction SilentlyContinue).Source, "$env:USERPROFILE\.dotnet\dotnet.exe")) {
    if (Test-Sdk $candidate) { $dotnet = $candidate; break }
}
if (-not $dotnet) { throw 'No .NET SDK found. Install the .NET 8 SDK (x64) from https://dotnet.microsoft.com/download/dotnet/8.0' }

$appProj = 'src\ProCast clock.App\ProCast clock.App.csproj'
$version = ([xml](Get-Content $appProj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw "No <Version> in $appProj" }
Write-Host "Building ProCast clock $version" -ForegroundColor Cyan

if (-not $SkipTests) {
    & $dotnet test 'tests\ProCast clock.Core.Tests' -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
}

$name  = "ProCast-clock-$version-win-x64"
$stage = Join-Path 'release' $name
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }

& $dotnet publish $appProj -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -p:DebugSymbols=false `
    -o $stage
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }

Copy-Item 'installer\Install.cmd', 'installer\Uninstall.cmd', 'installer\install.ps1', 'installer\uninstall.ps1' $stage
Copy-Item 'LICENSE' (Join-Path $stage 'LICENSE.txt')
@"
ProCast clock $version - Focus vs Procrastination chess clock for Windows 10/11 (64-bit)

INSTALL
  1. Extract this whole zip to a folder.
  2. Double-click Install.cmd.
     If Windows shows "Windows protected your PC", click "More info" > "Run anyway"
     (the app is not code-signed).
  It installs for your user only (no admin needed), adds Start menu + desktop shortcuts
  and an entry in Settings > Apps.

NO-INSTALL (portable)
  Just double-click "ProCast clock.exe". It runs from anywhere.

UNINSTALL
  Settings > Apps > Installed apps > ProCast clock > Uninstall  (or Uninstall.cmd).

Your clocks and settings live in %APPDATA%\ProCast clock.
No .NET installation is required.
"@ | Set-Content (Join-Path $stage 'README.txt') -Encoding utf8

$zip = Join-Path 'release' "$name.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -CompressionLevel Optimal

$exeMb = [math]::Round((Get-Item (Join-Path $stage 'ProCast clock.exe')).Length / 1MB, 1)
$zipMb = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host ""
Write-Host "Release ready: $zip  ($zipMb MB; exe $exeMb MB)" -ForegroundColor Green
# For CI: expose the zip path.
if ($env:GITHUB_OUTPUT) { "zip=$zip" | Out-File $env:GITHUB_OUTPUT -Append -Encoding utf8; "version=$version" | Out-File $env:GITHUB_OUTPUT -Append -Encoding utf8 }
