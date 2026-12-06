param([switch]$DisableStartup, [switch]$EnableStartup, [switch]$Preview, [switch]$BuildOnly,
    [ValidateSet('read','choose','submit')][string]$Quiz, [string]$Question, [string]$Choices,
    [switch]$CreateShortcut)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)

$project = (Resolve-Path -LiteralPath $PSScriptRoot).ProviderPath
$installRoot = Join-Path $env:LOCALAPPDATA 'cxtudy-auto\desktop'
if ($args.Count) { throw '无法识别启动参数。' }
$options = @($EnableStartup, $DisableStartup, $Preview, $BuildOnly, $Quiz, $CreateShortcut) | Where-Object { $_ }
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

function Write-MascotIcon($imagePath, $iconPath) {
    Add-Type -AssemblyName System.Drawing
    $image = [Drawing.Image]::FromFile($imagePath)
    $writer = [IO.BinaryWriter]::new([IO.File]::Create($iconPath))
    try {
        # Store the same portrait crop as the panel at native taskbar and desktop sizes.
        $sizes = 16, 24, 32, 48, 64, 128, 256
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]$sizes.Count)
        $offset = 6 + 16 * $sizes.Count
        foreach ($size in $sizes) {
            $bitmap = [Drawing.Bitmap]::new($size, $size)
            $g = [Drawing.Graphics]::FromImage($bitmap)
            $png = [IO.MemoryStream]::new()
            try {
                $g.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                $g.DrawImage($image, [Drawing.Rectangle]::new(0,0,$size,$size), [Drawing.Rectangle]::new(405,73,490,490), [Drawing.GraphicsUnit]::Pixel)
                $bitmap.Save($png, [Drawing.Imaging.ImageFormat]::Png)
                $writer.Write([byte]($size % 256))
                $writer.Write([byte]($size % 256))
                $writer.Write([uint16]0)
                $writer.Write([uint16]1)
                $writer.Write([uint16]32)
                $writer.Write([int]$png.Length)
                $writer.Write([int]$offset)
                $pos = $writer.BaseStream.Position
                $writer.BaseStream.Position = $offset
                $writer.Write($png.ToArray())
                $offset += $png.Length
                $writer.BaseStream.Position = $pos
            } finally { $png.Dispose(); $g.Dispose(); $bitmap.Dispose() }
        }
    } finally { $writer.Dispose(); $image.Dispose() }
}

# Include icon generation and the embedded mascot in the build cache key.
$sources = @('course_msaa.cs', 'course_catalog.cs', 'course_msaa_runner.cs', 'course_desktop.cs', 'lab_course.cs', 'lab_desktop.cs', 'lab_quiz.cs', 'lab_quiz_cli.cs', 'naiwa_window.cs', 'assets\naiwa.png') |
    ForEach-Object { Join-Path $project $_ }
$hash = [Security.Cryptography.SHA256]::Create()
try {
    $fingerprints = ($sources + $PSCommandPath) | ForEach-Object { [Convert]::ToBase64String($hash.ComputeHash([IO.File]::ReadAllBytes($_))) }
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
    try { $locked = $setupLock.WaitOne(15000) }
    catch [Threading.AbandonedMutexException] { $locked = $true }
    if (-not $locked) { throw '桌面面板安装已在运行。' }

    if (-not (Test-Path -LiteralPath $panel) -or -not (Test-Path -LiteralPath $runner) -or -not (Test-Path -LiteralPath $quizTool)) {
        $null = New-Item -Path $build -ItemType Directory -Force
        & $compiler /nologo /target:exe /utf8output /codepage:65001 /reference:Accessibility.dll /reference:System.Web.Extensions.dll "/out:$runner" $sources[0] $sources[1] $sources[2]
        if ($LASTEXITCODE -ne 0) { throw '视频续播器编译失败。' }
        $icon = Join-Path $build 'naiwa.ico'
        Write-MascotIcon $sources[9] $icon
        & $compiler /nologo /target:winexe /utf8output /codepage:65001 /reference:Accessibility.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll "/win32icon:$icon" "/resource:$($sources[9]),naiwa.png" "/out:$panel" $sources[0] $sources[1] $sources[3] $sources[4] $sources[5] $sources[6] $sources[8]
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
    if ($CreateShortcut) {
        $desktop = [Environment]::GetFolderPath('DesktopDirectory')
        if (-not $desktop) { throw '找不到桌面文件夹。' }
        $link = Join-Path $desktop '奶娃助手.lnk'
        $shell = New-Object -ComObject WScript.Shell
        $shortcut = $shell.CreateShortcut($link)
        if ((Test-Path -LiteralPath $link) -and
            (-not $shortcut.TargetPath.StartsWith($installRoot + '\', [StringComparison]::OrdinalIgnoreCase) -or
             [IO.Path]::GetFileName($shortcut.TargetPath) -ne 'cxtudy-desktop.exe')) {
            throw '桌面已有其他同名快捷方式，已保留原文件。'
        }
        $shortcut.TargetPath = $panel
        $shortcut.Arguments = $projectArg + ' --show'
        $shortcut.WorkingDirectory = $project
        $shortcut.IconLocation = "$panel,0"
        $shortcut.Description = '打开奶娃助手，运行中按 Alt+N 显示或隐藏'
        $shortcut.Save()
        Write-Host "已创建 $link"
        exit 0
    }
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
        [Threading.EventWaitHandle]$wake = $null
        if ([Threading.EventWaitHandle]::TryOpenExisting('Local\CxstudyDesktopPanelWake', [ref]$wake)) {
            try { $null = $wake.Set() } finally { $wake.Dispose() }
            Write-Host '已唤醒奶娃助手。'
        } else { throw '旧版面板正在运行，请先从系统托盘退出旧版。' }
    } else {
        Start-Process -FilePath $panel -ArgumentList ($projectArg + ' --show') -WorkingDirectory $project -WindowStyle Hidden
        Write-Host '已启动奶娃助手。切到学习通客户端或 Edge 实验室课程详情页即可看到面板。'
    }
} finally {
    if ($locked) { $setupLock.ReleaseMutex() }
    $setupLock.Dispose()
}
