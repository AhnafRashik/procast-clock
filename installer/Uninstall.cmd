@echo off
rem Double-click to remove ProCast clock (you can also use Settings ^> Apps).
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%LOCALAPPDATA%\Programs\ProCast clock\uninstall.ps1" %*
echo.
pause
