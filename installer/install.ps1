<#
.SYNOPSIS
  Installs ProCast clock for the current user. No administrator rights needed.

.DESCRIPTION
  Copies "ProCast clock.exe" (from the same folder as this script) to
  %LOCALAPPDATA%\Programs\ProCast clock, adds Start menu and desktop shortcuts, and registers
  the app in Settings > Apps so it can be uninstalled like any other program.
  Re-running it upgrades an existing install. Your clocks and settings (in %APPDATA%\ProCast clock)
  are never touched.

.PARAMETER NoDesktopShortcut
  Skip the desktop shortcut.

.PARAMETER NoLaunch
  Do not start ProCast clock when installation finishes.
#>
[CmdletBinding()]
param(
    [switch]$NoDesktopShortcut,
    [switch]$NoLaunch
)

$ErrorActionPreference = 'Stop'
$AppName    = 'ProCast clock'
$ExeName    = 'ProCast clock.exe'
$ProcName   = 'ProCast clock'
$InstallDir = Join-Path $env:LOCALAPPDATA "Programs\$AppName"
$UninstKey  = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\ProCastClock'

$source = Join-Path $PSScriptRoot $ExeName
if (-not (Test-Path $source)) {
    Write-Host "Could not find '$ExeName' next to this installer." -ForegroundColor Red
    Write-Host "Extract the whole zip to a folder first, then run Install.cmd from there."
    exit 1
}

# The exe cannot be replaced while it runs, and killing it could lose a few seconds of clock time.
while (Get-Process -Name $ProcName -ErrorAction SilentlyContinue) {
    Write-Host "ProCast clock is running. Right-click its tray icon and choose 'Quit ProCast clock'," -ForegroundColor Yellow
    Read-Host "then press Enter to continue"
}

Write-Host "Installing $AppName to $InstallDir ..."
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
$target = Join-Path $InstallDir $ExeName
Copy-Item $source $target -Force
Copy-Item (Join-Path $PSScriptRoot 'uninstall.ps1') (Join-Path $InstallDir 'uninstall.ps1') -Force
# Files extracted from a downloaded zip carry the "downloaded from the internet" mark; clear it on our own copies.
Get-ChildItem $InstallDir -File | Unblock-File

$version = (Get-Item $target).VersionInfo.ProductVersion
if ($version) { $version = ($version -split '\+')[0] }   # drop the git hash suffix, if any

# Shortcuts
$shell = New-Object -ComObject WScript.Shell
function New-AppShortcut([string]$path) {
    $lnk = $shell.CreateShortcut($path)
    $lnk.TargetPath       = $target
    $lnk.WorkingDirectory = $InstallDir
    $lnk.IconLocation     = "$target,0"
    $lnk.Description      = 'ProCast clock - Focus vs Procrastination chess clock'
    $lnk.Save()
}
$startMenu = Join-Path ([Environment]::GetFolderPath('Programs')) "$AppName.lnk"
New-AppShortcut $startMenu
if (-not $NoDesktopShortcut) {
    New-AppShortcut (Join-Path ([Environment]::GetFolderPath('Desktop')) "$AppName.lnk")
}

# Settings > Apps entry (per-user)
$sizeKb = [int]((Get-ChildItem $InstallDir -File | Measure-Object Length -Sum).Sum / 1KB)
New-Item -Path $UninstKey -Force | Out-Null
$uninstallCmd = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$InstallDir\uninstall.ps1`""
$values = @{
    DisplayName     = $AppName
    DisplayVersion  = "$version"
    Publisher       = $AppName
    DisplayIcon     = "$target,0"
    InstallLocation = $InstallDir
    UninstallString = $uninstallCmd
    QuietUninstallString = "$uninstallCmd -Quiet"
}
foreach ($k in $values.Keys) { New-ItemProperty -Path $UninstKey -Name $k -Value $values[$k] -PropertyType String -Force | Out-Null }
New-ItemProperty -Path $UninstKey -Name NoModify -Value 1 -PropertyType DWord -Force | Out-Null
New-ItemProperty -Path $UninstKey -Name NoRepair -Value 1 -PropertyType DWord -Force | Out-Null
New-ItemProperty -Path $UninstKey -Name EstimatedSize -Value $sizeKb -PropertyType DWord -Force | Out-Null

Write-Host ""
Write-Host "$AppName $version installed." -ForegroundColor Green
Write-Host "Start it from the Start menu$(if (-not $NoDesktopShortcut) { ' or the desktop shortcut' })."
Write-Host "Uninstall any time from Settings > Apps > Installed apps."

if (-not $NoLaunch) { Start-Process $target }
