@echo off
setlocal EnableExtensions
cd /d "%~dp0"

rem Find a .NET SDK (8 or newer): PATH first, then the per-user install location.
set "DOTNET="
for /f "delims=" %%S in ('dotnet --list-sdks 2^>nul ^| findstr /r "^[89]\. ^1[0-9]\."') do set "DOTNET=dotnet"
if not defined DOTNET if exist "%USERPROFILE%\.dotnet\dotnet.exe" set "DOTNET=%USERPROFILE%\.dotnet\dotnet.exe"
if not defined DOTNET (
  echo [publish] No .NET 8 SDK found.
  echo [publish] Install it from https://dotnet.microsoft.com/download/dotnet/8.0  ^(SDK, x64^)
  exit /b 1
)

rem Build into a staging folder first, so a running copy of the app (which locks dist\ProCast clock.exe)
rem cannot make the build fail.
set "STAGE=%TEMP%\procast-publish"
if exist "%STAGE%" rmdir /s /q "%STAGE%"

echo [publish] Using "%DOTNET%"
"%DOTNET%" publish "src\ProCast clock.App\ProCast clock.App.csproj" ^
  -c Release -r win-x64 --self-contained false ^
  -p:PublishSingleFile=true -p:DebugType=none -p:DebugSymbols=false ^
  -o "%STAGE%"
if errorlevel 1 (
  echo [publish] FAILED.
  exit /b 1
)

if not exist dist mkdir dist
rem Leftovers from earlier swaps: delete the ones nothing is running any more (locked ones are skipped).
for %%F in ("dist\ProCast clock.old-*.exe") do del /q "%%~fF" >nul 2>nul

set "SWAPPED="
copy /y "%STAGE%\ProCast clock.exe" "dist\ProCast clock.exe" >nul 2>nul
if errorlevel 1 (
  rem The app is running from dist. Windows lets a running exe be renamed (not overwritten),
  rem so move it aside and put the new build in its place.
  ren "dist\ProCast clock.exe" "ProCast clock.old-%RANDOM%%RANDOM%.exe"
  if errorlevel 1 (
    echo [publish] FAILED: could not replace dist\ProCast clock.exe. Quit ProCast clock and try again.
    exit /b 1
  )
  copy /y "%STAGE%\ProCast clock.exe" "dist\ProCast clock.exe" >nul
  set "SWAPPED=1"
)
rmdir /s /q "%STAGE%" >nul 2>nul

echo.
echo [publish] Built "%~dp0dist\ProCast clock.exe"
if defined SWAPPED (
  echo [publish] ProCast clock was running, so that copy is still the OLD version.
  echo [publish] Quit it from the tray icon and start it again to use the new build.
  echo [publish] The old copy dist\ProCast clock.old-*.exe is deleted automatically on a later publish.
)

rem The exe is framework-dependent: it needs the machine-wide .NET 8 Desktop Runtime (x64).
set "HAS_RUNTIME="
dir /b /ad "%ProgramFiles%\dotnet\shared\Microsoft.WindowsDesktop.App\8.*" >nul 2>nul && set "HAS_RUNTIME=1"
if not defined HAS_RUNTIME (
  echo.
  echo [publish] NOTE: the .NET 8 Desktop Runtime ^(x64^) was not found on this PC.
  echo [publish] ProCast clock needs it to run. Download "Windows Desktop Runtime 8.0.x x64" from:
  echo [publish]   https://dotnet.microsoft.com/download/dotnet/8.0
)
endlocal
