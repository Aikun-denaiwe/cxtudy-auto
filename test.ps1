param([string]$Python = 'python', [switch]$Screenshots)
$ErrorActionPreference = 'Stop'
$oldEncoding = $env:PYTHONUTF8
$env:PYTHONUTF8 = '1'
Push-Location -LiteralPath $PSScriptRoot
$oldPreview = $env:CXTUDY_PREVIEW_DIR
try {
    $dir = Join-Path $PSScriptRoot 'build'
    $null = New-Item -ItemType Directory -Path $dir -Force
    if ($Screenshots) { $env:CXTUDY_PREVIEW_DIR = $dir }
    $compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $base = '/nologo', '/utf8output', '/codepage:65001', '/reference:Accessibility.dll', '/reference:System.Web.Extensions.dll'
    & powershell.exe -NoProfile -File .\course_desktop.ps1 -BuildOnly
    if ($LASTEXITCODE -ne 0) { throw 'Desktop build failed.' }
    & $compiler @base /out:build\catalogtest.exe /main:CourseCatalogTest course_msaa.cs course_catalog.cs course_msaa_runner.cs test_course_catalog.cs
    if ($LASTEXITCODE -ne 0) { throw 'Catalog test build failed.' }
    & .\build\catalogtest.exe
    if ($LASTEXITCODE -ne 0) { throw 'Catalog tests failed.' }
    & $compiler @base /out:build\desktoptest.exe /main:DesktopPanelTest /reference:System.Drawing.dll /reference:System.Windows.Forms.dll '/resource:assets\naiwa.png,naiwa.png' course_msaa.cs course_catalog.cs course_desktop.cs naiwa_window.cs lab_course.cs lab_desktop.cs lab_quiz.cs test_course_desktop.cs
    if ($LASTEXITCODE -ne 0) { throw 'Desktop test build failed.' }
    & .\build\desktoptest.exe
    if ($LASTEXITCODE -ne 0) { throw 'Desktop tests failed.' }
    & node --test test_course_harness.js test_harness_meter.js
    if ($LASTEXITCODE -ne 0) { throw 'Node tests failed.' }
    & $Python -B -m unittest test_course_video test_legacy
    if ($LASTEXITCODE -ne 0) { throw 'Python tests failed.' }
} finally {
    $env:PYTHONUTF8 = $oldEncoding
    $env:CXTUDY_PREVIEW_DIR = $oldPreview
    Pop-Location
}
