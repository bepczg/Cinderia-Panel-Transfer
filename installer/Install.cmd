@echo off
setlocal
chcp 65001 >nul
echo [1/2] TeammatePanel 0.7.1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0TeammatePanel\files\Setup.ps1" -Action Install
if errorlevel 1 goto failed
echo [2/2] WalletTransfer 0.3.1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0WalletTransfer\files\Setup.ps1" -Action Install
if errorlevel 1 goto failed
echo Installation complete.
pause
exit /b 0
:failed
echo Installation stopped. See the last message above.
pause
exit /b 1
