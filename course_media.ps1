param([switch]$Check)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)

function Read-MediaResult($Operation, [type]$ResultType) {
    $task = $asTask.MakeGenericMethod($ResultType).Invoke($null, @($Operation))
    if (-not $task.Wait(5000)) { throw '等待 Windows 媒体服务超时。' }
    $task.GetAwaiter().GetResult()
}

try {
    Add-Type -AssemblyName System.Runtime.WindowsRuntime
    $managerType = [Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager, Windows.Media.Control, ContentType=WindowsRuntime]
    $asTask = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
        $_.Name -eq 'AsTask' -and $_.IsGenericMethod -and $_.GetGenericArguments().Count -eq 1 -and
        $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
    } | Select-Object -First 1
    $manager = Read-MediaResult ($managerType::RequestAsync()) $managerType
    $sessions = @($manager.GetSessions() | Where-Object {
        $_.SourceAppUserModelId -in @('electron.app.学习通', 'cxstudy.exe')
    })
    if ($sessions.Count -eq 0) { throw '未找到学习通媒体会话。请在桌面客户端打开目标视频，手动播放一次后再试。' }
    if ($sessions.Count -gt 1) { throw '检测到多个学习通媒体会话。请关闭其他播放页，再打开目标视频。' }
    $session = $sessions[0]
    $info = $session.GetPlaybackInfo()
    Write-Host "已连接学习通媒体会话。Windows 当前状态：$($info.PlaybackStatus)"
    if ($Check) { exit 0 }
    if ($info.PlaybackStatus -ne 'Playing') {
        if (-not $info.Controls.IsPlayEnabled) { throw '播放器当前未开放系统播放键，请回到学习通查看提示。' }
        if (-not (Read-MediaResult ($session.TryPlayAsync()) ([bool]))) {
            throw '学习通未接受 Windows 播放请求，请回到视频页查看提示。'
        }
    }
    $start = $session.GetTimelineProperties().Position
    Start-Sleep -Seconds 5
    $status = $session.GetPlaybackInfo().PlaybackStatus
    if ($status -ne 'Playing') {
        throw "Windows 返回状态 $status。若课程要求前台观看，请切回学习通继续。"
    }
    $end = $session.GetTimelineProperties().Position
    if ($end -gt $start) {
        Write-Host "Windows 显示播放中，媒体进度已从 $start 前进到 $end。"
    } else {
        Write-Host 'Windows 显示播放中，尚无可核对的进度变化。请通过声音或播放器时间确认。'
    }
    Write-Host '可关闭此窗口。学习时长和任务点以客户端回执为准。'
    exit 0
} catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
