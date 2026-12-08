@echo off
rem Cinderia WalletTransfer 0.3.0 - remove this plugin only
rem Runs the plain-text PowerShell script next to this file. Read it before running if you like.
setlocal
chcp 65001 >nul
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0files\Setup.ps1" -Action RemovePanel
set "RESULT=%ERRORLEVEL%"
pause
exit /b %RESULT%
