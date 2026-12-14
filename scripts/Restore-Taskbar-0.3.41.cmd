@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Restore-Previous.ps1" -Target "%~dp0" -Version 0.3.41
pause
