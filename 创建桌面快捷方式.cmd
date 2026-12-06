@echo off
setlocal
chcp 65001 >nul
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -File "%~dp0course_desktop.ps1" -CreateShortcut
set "result=%errorlevel%"
if not "%result%"=="0" pause
exit /b %result%
