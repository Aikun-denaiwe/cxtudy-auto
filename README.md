# 学习通客户端视频续播与 AI 测验流程

在已登录的 Windows 学习通客户端中，先按课程目录处理视频，再核对剩余的章节测验和课程总进度。已在《劳动理论教育》验证从第 4.3 节自动切到第 4.4 节并开始播放。AI 答案校验和费用记录已有独立入口，实际测验回填、提交与平台回执仍待联合验证。

## Windows 快速开始

1. 用有仓库访问权限的 GitHub 账号[下载项目 ZIP](https://github.com/Aikun-denaiwe/cxtudy-auto/archive/refs/heads/main.zip)。在文件资源管理器中选择「全部解压」。
2. 登录学习通桌面客户端，打开《劳动理论教育》中的一个视频页，记下页面上的章节号。
3. 双击解压目录里的 **开始续播.cmd**。窗口会列出支持的章节，输入当前章节号（例如 `4.4`）并按回车。看到核对成功的章节标题后，再按一次回车并切回学习通。

启动器使用 64 位 Windows 的 .NET Framework 4.x 编译器。视频续播无需安装 Python、Node.js 或配置 AI 密钥。支持的章节见[内置清单](labor_video_playlist.json)，按清单顺序续播。运行记录保存在解压目录的 `logs` 文件夹。AI 测验和费用记录的配置见下文。

## 命令行运行视频续播

使用 64 位 Windows 和系统 .NET Framework C# 编译器。在仓库根目录打开 PowerShell，将程序编译到当前用户的本地应用目录。

```powershell
$courseRoot = (Get-Location).Path
$build = Join-Path $env:LOCALAPPDATA 'cxtudy-auto\build'
$null = New-Item -ItemType Directory -Path $build -Force
$runner = Join-Path $build 'course_msaa.exe'
$compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $compiler /nologo /target:exe /utf8output /codepage:65001 /reference:Accessibility.dll /reference:System.Web.Extensions.dll "/out:$runner" course_msaa.cs course_msaa_runner.cs
if ($LASTEXITCODE -ne 0) { throw '编译失败' }
```

在客户端打开目标课程、章节及视频页。核对清单中的章节号和完整标题，然后在同一 PowerShell 窗口运行。以下以 4.4 为起点。[章节清单](labor_video_playlist.json)

```powershell
& $runner $courseRoot 4.4 --check
# 确认返回的是当前章节后启动，并将学习通切回前台
& $runner $courseRoot 4.4
```

程序通过 MSAA 调用播放按钮，等客户端显示「任务点已完成」才选择清单里的下一章，并重新读取标题。失焦期间程序等待，窗口回到前台后重新检查播放器。默认每节超时 45 分钟，可用 `--timeout-minutes N` 调整。单节试运行可加 `--max-sections 1`，停止可在运行窗口按 Ctrl+C。

每次续跑先检查是否已有进程，并读取当天日志。若程序已退出，从客户端与日志共同确认的章节重新启动。

```powershell
Get-Process course_msaa -ErrorAction SilentlyContinue
Get-Content ".\logs\labor-video-msaa-$(Get-Date -Format yyyyMMdd).log" -Tail 12
```

## 从视频进入测验

1. 当前计划依次处理《劳动理论教育》《形势与政策（1）》《军事理论（同济大学版）》。仓库自带的是劳动教育的部分视频清单。迁移课程时先核对该课程的标题、顺序和控件。
2. 配置的视频处理完后，回目录核查尚余的视频和测验。若平台明确要求先做测验才能继续看视频，记录前置条件和三次正常打开视频的结果，再提前处理相应测验。
3. 将课程名、章节名、题型、题面和完整选项交给 Harness。桥接程序按原文匹配选项，对缺题、重复答案和无效选择报错。返回的选择索引从 0 开始。提交前核对回填结果，提交后以平台回执验收。当前视频程序只执行视频阶段。
4. 每门课结束前，在课程列表重新核对总进度。完成视频清单后仍可能有测验任务点。

## DeepSeek Harness 与费用

使用 Node.js 22 或更高版本。桥接按现有安装布局读取 `%USERPROFILE%\dsh-core\node_modules\@deepseek-ai\dsh\lib\bin.js`，并使用已配置的 `%USERPROFILE%\.dsh-community`。费用解析需要 PATH 中的 `zstd`。可复制以下示例为 UTF-8 编码的 `questions.json`。

```json
{"course":"练习课程","chapter":"示例章节","questions":[{"id":"q1","type":"single","text":"一小时有多少分钟？","options":["30分钟","60分钟"]}]}
```

在仓库目录执行以下命令会实际调用模型并产生费用。

```powershell
cmd /d /c "node course_harness.js < questions.json"
```

用量取自 Harness 会话日志。每次调用按模型、输入缓存命中情况和输出 Token 记账，结果写入本地 `logs/model-cost-*.json`。金额依据代码中的费率表估算，价格变动时需更新费率，缺失数据需另行核对。一次连通测试的估算为 ¥0.014548。视频续播不调用模型。[费用计算源码](harness_meter.js)

## 验证与旧版脚本

2026-11-19 实机日志显示，19:25:04 第 4.3 节视频任务点完成，19:25:11 程序核实已切到第 4.4 节，19:25:21 确认播放。此前 Python 坐标方案能识别画面，但在该桌面环境中无法可靠移动光标。MSAA 版本直接使用客户端提供的控件操作。

以下测试可离线运行。Python 测试需要 Pillow。旧版界面识别入口是 `course_video.py`，其 Windows OCR 路径还需 `winocr`。旧版坐标流程的参数可用 `python run.py --help` 查看。

```powershell
python -m pip install -r requirements.txt
python -m unittest test_course_video
node --test test_harness_meter.js test_course_harness.js
```
