<#
.SYNOPSIS
  Builds the shareable release files in .\release:
    ProCast-clock-Setup.exe     installer (per-user, %LOCALAPPDATA%\Programs\ProCast clock, no admin)
    ProCast-clock-portable.exe  the app itself; runs from anywhere, nothing installed
    ProCast-clock-win-x64.zip   the portable exe + README.txt + LICENSE.txt
  File names carry no version, so ".../releases/latest/download/<name>" links never break.

.DESCRIPTION
  Runs the tests, publishes a self-contained single-file exe (target PCs need no .NET install) and,
  if Inno Setup 6 is installed, compiles installer\ProCastClock.iss into the Setup.exe.

.PARAMETER SkipTests
  Do not run the unit tests first.

.PARAMETER RequireSetup
  Fail if Inno Setup is not installed instead of skipping the Setup.exe (used by CI).
#>
[CmdletBinding()]
param([switch]$SkipTests, [switch]$RequireSetup)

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

# Inno Setup compiler (optional locally, required in CI).
$iscc = (Get-Command iscc -ErrorAction SilentlyContinue).Source
foreach ($p in @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe")) {
    if (-not $iscc -and (Test-Path $p)) { $iscc = $p }
}
if (-not $iscc -and $RequireSetup) { throw 'Inno Setup 6 (ISCC.exe) not found.' }

$appProj = 'src\ProCast clock.App\ProCast clock.App.csproj'
$version = ([xml](Get-Content $appProj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw "No <Version> in $appProj" }
Write-Host "Building ProCast clock $version" -ForegroundColor Cyan

if (-not $SkipTests) {
    & $dotnet test 'tests\ProCast clock.Core.Tests' -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
}

$out = Join-Path $PSScriptRoot 'release'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
$publish = Join-Path $out 'publish'

& $dotnet publish $appProj -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -p:DebugSymbols=false `
    -o $publish
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
$exe = Join-Path $publish 'ProCast clock.exe'

# 1) Portable exe
$portable = Join-Path $out 'ProCast-clock-portable.exe'
Copy-Item $exe $portable

# 2) Zip: portable exe + readme + license
$zipDir = Join-Path $out 'zip'
New-Item -ItemType Directory -Force $zipDir | Out-Null
Copy-Item $exe (Join-Path $zipDir 'ProCast clock.exe')
Copy-Item 'LICENSE' (Join-Path $zipDir 'LICENSE.txt')
@"
ProCast clock $version - Focus vs Procrastination chess clock for Windows 10/11 (64-bit)

RUN
  Double-click "ProCast clock.exe". Nothing to install; it runs from this folder.
  If Windows shows "Windows protected your PC", click "More info" > "Run anyway"
  (the app is not code-signed).

WANT IT INSTALLED (Start menu, desktop shortcut, Settings > Apps)?
  Download ProCast-clock-Setup.exe instead:
  https://github.com/AhnafRashik/procast-clock/releases/latest

Your clocks and settings live in %APPDATA%\ProCast clock.
No .NET installation is required.
"@ | Set-Content (Join-Path $zipDir 'README.txt') -Encoding utf8
$zip = Join-Path $out 'ProCast-clock-win-x64.zip'
Compress-Archive -Path (Join-Path $zipDir '*') -DestinationPath $zip -CompressionLevel Optimal

# 3) Setup.exe
$setup = Join-Path $out 'ProCast-clock-Setup.exe'
if ($iscc) {
    & $iscc /Q "/DAppVersion=$version" "/DSourceExe=$exe" "/O$out" 'installer\ProCastClock.iss'
    if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed.' }
} else {
    Write-Warning 'Inno Setup 6 not found: skipped ProCast-clock-Setup.exe (install it from https://jrsoftware.org/isdl.php).'
}

# Release notes (used by the GitHub release workflow)
$base = 'https://github.com/AhnafRashik/procast-clock/releases/latest/download'
@"
## Download

| | File | What it is |
| --- | --- | --- |
| ⭐ **Recommended** | [**ProCast-clock-Setup.exe**]($base/ProCast-clock-Setup.exe) | Installer. Installs for you only (no admin), adds Start menu and desktop shortcuts, and uninstalls from Settings > Apps. |
| Portable | [ProCast-clock-portable.exe]($base/ProCast-clock-portable.exe) | The app itself. Just run it, nothing is installed. |
| Zip | [ProCast-clock-win-x64.zip]($base/ProCast-clock-win-x64.zip) | The portable app in a zip. |

Windows 10/11, 64-bit. No .NET needed. If Windows shows "Windows protected your PC", click **More info > Run anyway** (the app is not code-signed).
Ignore the "Source code" files below; they are for developers.
"@ | Set-Content (Join-Path $out 'notes.md') -Encoding utf8

Remove-Item $publish, $zipDir -Recurse -Force

Write-Host ""
Write-Host "Release $version ready in $out" -ForegroundColor Green
Get-ChildItem $out -File | ForEach-Object { Write-Host ("  {0,-28} {1,6:N1} MB" -f $_.Name, ($_.Length / 1MB)) }

if ($env:GITHUB_OUTPUT) {
    "version=$version" | Out-File $env:GITHUB_OUTPUT -Append -Encoding utf8
    "dir=$out" | Out-File $env:GITHUB_OUTPUT -Append -Encoding utf8
}
