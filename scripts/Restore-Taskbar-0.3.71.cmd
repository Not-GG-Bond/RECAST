@echo off
chcp 65001 >nul
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Restore-Previous.ps1" -Target "%~dp0" -Version 0.3.71
pause
