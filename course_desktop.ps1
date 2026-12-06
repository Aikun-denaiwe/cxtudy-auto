param([switch]$DisableStartup, [switch]$EnableStartup, [switch]$Preview, [switch]$BuildOnly,
    [ValidateSet('read','choose','submit')][string]$Quiz, [string]$Question, [string]$Choices)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)

$project = (Resolve-Path -LiteralPath $PSScriptRoot).ProviderPath
$installRoot = Join-Path $env:LOCALAPPDATA 'cxtudy-auto\desktop'
$options = @($EnableStartup, $DisableStartup, $Preview, $BuildOnly, $Quiz) | Where-Object { $_ }
if (@($options).Count -gt 1) { throw '启动参数不能组合使用。' }
if ($BuildOnly) { $installRoot = Join-Path $project 'build' }
if ($EnableStartup -or $DisableStartup) {
    $startupFolder = [Environment]::GetFolderPath('Startup')
    if (-not $startupFolder) { throw '找不到当前用户的 Windows 启动文件夹。' }
    $shortcutPath = Join-Path $startupFolder 'cxtudy-auto 桌面面板.lnk'
    $shell = New-Object -ComObject WScript.Shell
}

if (($EnableStartup -or $DisableStartup) -and (Test-Path -LiteralPath $shortcutPath)) {
    $installedTarget = $shell.CreateShortcut($shortcutPath).TargetPath
    if (-not $installedTarget -or -not $installedTarget.StartsWith($installRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw '启动文件夹里已有同名快捷方式，且目标不属于本项目。'
    }
}
if ($DisableStartup) {
    if (Test-Path -LiteralPath $shortcutPath) { Remove-Item -LiteralPath $shortcutPath }
    Write-Host '已关闭登录时自动启动。可在系统托盘退出当前桌面面板。'
    exit 0
}

$compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw '需要 64 位 Windows 的 .NET Framework 4.x 编译器。' }

# Include the embedded mascot in the build cache key.
$sources = @('course_msaa.cs', 'course_catalog.cs', 'course_msaa_runner.cs', 'course_desktop.cs', 'lab_course.cs', 'lab_desktop.cs', 'lab_quiz.cs', 'lab_quiz_cli.cs', 'naiwa_window.cs', 'assets\naiwa.png') |
    ForEach-Object { Join-Path $project $_ }
$hash = [Security.Cryptography.SHA256]::Create()
try {
    $fingerprints = $sources | ForEach-Object { [Convert]::ToBase64String($hash.ComputeHash([IO.File]::ReadAllBytes($_))) }
    $version = [BitConverter]::ToString($hash.ComputeHash([Text.Encoding]::ASCII.GetBytes(($fingerprints -join '')))).Replace('-', '')
}
finally { $hash.Dispose() }
$build = Join-Path $installRoot $version.Substring(0, 16)
$panel = Join-Path $build 'cxtudy-desktop.exe'
$runner = Join-Path $build 'course_msaa.exe'
$quizTool = Join-Path $build 'lab_quiz.exe'

$setupLock = New-Object System.Threading.Mutex($false, 'Local\CxstudyDesktopSetup')
$locked = $false
try {
    try { $locked = $setupLock.WaitOne(0) }
    catch [Threading.AbandonedMutexException] { $locked = $true }
    if (-not $locked) { throw '桌面面板安装已在运行。' }

    if (-not (Test-Path -LiteralPath $panel) -or -not (Test-Path -LiteralPath $runner) -or -not (Test-Path -LiteralPath $quizTool)) {
        $null = New-Item -Path $build -ItemType Directory -Force
        & $compiler /nologo /target:exe /utf8output /codepage:65001 /reference:Accessibility.dll /reference:System.Web.Extensions.dll "/out:$runner" $sources[0] $sources[1] $sources[2]
        if ($LASTEXITCODE -ne 0) { throw '视频续播器编译失败。' }
        & $compiler /nologo /target:winexe /utf8output /codepage:65001 /reference:Accessibility.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll "/resource:$($sources[9]),naiwa.png" "/out:$panel" $sources[0] $sources[1] $sources[3] $sources[4] $sources[5] $sources[6] $sources[8]
        if ($LASTEXITCODE -ne 0) { throw '桌面面板编译失败。' }
        & $compiler /nologo /target:exe /utf8output /codepage:65001 /reference:Accessibility.dll /reference:System.Web.Extensions.dll "/out:$quizTool" $sources[0] $sources[4] $sources[6] $sources[7]
        if ($LASTEXITCODE -ne 0) { throw '视频习题工具编译失败。' }
    }

    if ($BuildOnly) { Write-Output $build; exit 0 }
    if ($Preview) {
        Start-Process -FilePath $panel -ArgumentList '--preview' -WorkingDirectory $project -WindowStyle Normal
        exit 0
    }
    if ($Quiz) {
        if ($Quiz -eq 'read') { & $quizTool read } else { & $quizTool $Quiz $Question $Choices }
        exit $LASTEXITCODE
    }

    $projectArg = '"' + $project + '"'
    if ($EnableStartup) {
        $shortcut = $shell.CreateShortcut($shortcutPath)
        $shortcut.TargetPath = $panel
        $shortcut.Arguments = $projectArg
        $shortcut.WorkingDirectory = $project
        $shortcut.Description = '在学习通客户端或 Edge 实验室课程页显示奶娃助手'
        $shortcut.Save()
        Write-Host '已开启登录时启动。'
    }

    [Threading.Mutex]$instance = $null
    $running = [Threading.Mutex]::TryOpenExisting('Local\CxstudyDesktopPanel', [ref]$instance)
    if ($instance) { $instance.Dispose() }
    if ($running) {
        Write-Host '面板已在运行。更新版本可从托盘退出面板后重新运行此脚本。'
    } else {
        Start-Process -FilePath $panel -ArgumentList $projectArg -WorkingDirectory $project -WindowStyle Hidden
        Write-Host '已启动奶娃助手。切到学习通客户端或 Edge 实验室课程详情页即可看到面板。'
    }
} finally {
    if ($locked) { $setupLock.ReleaseMutex() }
    $setupLock.Dispose()
}
