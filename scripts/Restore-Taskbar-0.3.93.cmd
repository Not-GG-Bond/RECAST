@echo off
chcp 65001 >nul
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Restore-Previous.ps1" -Version "0.3.93"
if errorlevel 1 pause

