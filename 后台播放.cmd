@echo off
setlocal
chcp 65001 >nul
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -File "%~dp0course_media.ps1" %*
set "result=%errorlevel%"
pause
exit /b %result%
