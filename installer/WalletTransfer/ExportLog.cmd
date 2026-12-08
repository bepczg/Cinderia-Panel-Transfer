@echo off
rem Export transfer plugin log lines to a TXT on the desktop
rem Runs the plain-text PowerShell script next to this file. Read it before running if you like.
setlocal
chcp 65001 >nul
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0files\Collect-Transfer-Log.ps1" 
set "RESULT=%ERRORLEVEL%"
pause
exit /b %RESULT%
