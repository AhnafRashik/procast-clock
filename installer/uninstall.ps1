<#
.SYNOPSIS
  Removes ProCast clock for the current user.

.DESCRIPTION
  Deletes the program folder, the Start menu and desktop shortcuts and the Settings > Apps entry.
  Your clocks, settings and logs in %APPDATA%\ProCast clock are kept unless you choose to remove them
  (or pass -RemoveData).

.PARAMETER RemoveData
  Also delete %APPDATA%\ProCast clock without asking.

.PARAMETER Quiet
  Do not ask anything; keeps your data unless -RemoveData is given.
#>
[CmdletBinding()]
param(
    [switch]$RemoveData,
    [switch]$Quiet
)

$ErrorActionPreference = 'Stop'
$AppName    = 'ProCast clock'
$ProcName   = 'ProCast clock'
$InstallDir = Join-Path $env:LOCALAPPDATA "Programs\$AppName"
$DataDir    = Join-Path $env:APPDATA $AppName
$UninstKey  = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\ProCastClock'

if (Get-Process -Name $ProcName -ErrorAction SilentlyContinue) {
    if ($Quiet) {
        Write-Host "ProCast clock is running; quit it from the tray icon and uninstall again."
        exit 1
    }
    while (Get-Process -Name $ProcName -ErrorAction SilentlyContinue) {
        Write-Host "ProCast clock is running. Right-click its tray icon and choose 'Quit ProCast clock'," -ForegroundColor Yellow
        Read-Host "then press Enter to continue"
    }
}

# Remove only shortcuts that point into this install (a same-named shortcut to another copy is left alone).
$shell = New-Object -ComObject WScript.Shell
foreach ($lnk in @(
    (Join-Path ([Environment]::GetFolderPath('Programs')) "$AppName.lnk"),
    (Join-Path ([Environment]::GetFolderPath('Desktop')) "$AppName.lnk"))) {
    if (-not (Test-Path $lnk)) { continue }
    $target = $shell.CreateShortcut($lnk).TargetPath
    if ($target -and $target.StartsWith($InstallDir, [StringComparison]::OrdinalIgnoreCase)) { Remove-Item $lnk -Force }
}
if (Test-Path $UninstKey) { Remove-Item $UninstKey -Recurse -Force }
if (Test-Path $InstallDir) { Remove-Item $InstallDir -Recurse -Force }

if (Test-Path $DataDir) {
    $remove = $RemoveData
    if (-not $remove -and -not $Quiet) {
        $answer = Read-Host "Also delete your clock history and settings in '$DataDir'? (y/N)"
        $remove = $answer -match '^(y|yes)$'
    }
    if ($remove) {
        Remove-Item $DataDir -Recurse -Force
        Write-Host "Data removed."
    } else {
        Write-Host "Your data was kept in $DataDir."
    }
}

Write-Host "$AppName has been uninstalled." -ForegroundColor Green
if (-not $Quiet) { Start-Sleep -Seconds 2 }
