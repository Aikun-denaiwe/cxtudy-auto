@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
pushd "%~dp0" || exit /b 1
set "compiler=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%compiler%" (
    echo 未找到系统 C# 编译器。请在 64 位 Windows 上启用或安装 .NET Framework 4.x 后重试。
    goto failed
)
set "buildDir=%TEMP%\cxtudy-auto-%RANDOM%-%RANDOM%"
mkdir "%buildDir%" || goto failed
"%compiler%" /nologo /target:exe /utf8output /codepage:65001 /reference:Accessibility.dll /reference:System.Web.Extensions.dll "/out:%buildDir%\course_msaa.exe" course_msaa.cs course_catalog.cs course_msaa_runner.cs
if errorlevel 1 (
    echo 编译失败。请确认已完整解压 ZIP，然后重试。
    set "result=1"
    goto cleanup
)
"%buildDir%\course_msaa.exe" .
set "result=%errorlevel%"
:cleanup
if exist "%buildDir%\course_msaa.exe" del /q "%buildDir%\course_msaa.exe"
rmdir "%buildDir%"
goto finish
:failed
set "result=1"
:finish
popd
pause
exit /b %result%
