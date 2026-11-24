# 学习通客户端视频续播与 AI 测验流程

在已登录的 Windows 学习通客户端中，先按课程目录处理视频，再核对剩余的章节测验和课程总进度。已在《劳动理论教育》验证从第 4.3 节自动切到第 4.4 节并开始播放。AI 答案校验和费用记录已有独立入口，实际测验回填、提交与平台回执仍待联合验证。

## 奶蛙桌面面板

首次双击 **桌面面板.cmd**。它会为当前 Windows 用户启动面板，并在以后登录时启动窗口监听。打开官方学习通桌面客户端，面板会出现在窗口右上方。进入章节详情后，可以查看课程目录或点击「从当前章续播」。面板里的「停止续播」控制由面板发起的任务。

「打开奶蛙网页」会在 Microsoft Edge 中打开学习通个人空间。网页版能力由该 Edge 配置里的篡改猴和奶蛙 1.7.7 提供，沿用该配置的学习通登录状态。学习通桌面播放使用客户端自己的视频控件。

在 Edge 中进入南信大实验室平台的课程详情页，切到该标签页后，桌面助手会显示当前章节、播放状态和网页最近报告的时间。Edge 在播放期间可能延迟更新时间，暂停后可核对进度。点击「播放」或「暂停」控制网页播放器。要切章，请先展开网页左侧的目录，再在面板下拉框选一节，点「打开章节」。出现「视频习题」时，面板会提示在网页作答。系统托盘菜单「在 Edge 打开实验室课程」可打开学校的课程列表。这个适配使用 Edge 提供给 Windows 的辅助功能接口，无需安装扩展。

在 Windows 托盘选择「退出桌面面板」可结束本次运行。要关闭以后登录时的自动启动，可以在项目目录执行 `.\桌面面板.cmd -DisableStartup`。

### 实验室视频习题

打开 Edge 中的课程详情页，在面板点「开始 AI 答题」即可监视当前章节。文字判断题、单选题和多选题弹出时，面板会将题干和选项交给已配置的 DeepSeek Harness，按返回的选项原文匹配网页控件。面板逐项核对勾选状态后点击提交，并显示所选字母。最终得分以学校页面为准。图片题、无法识别的题目或模型调用失败时，面板会停止并显示原因。

使用 AI 模式需要 Node.js 和下文的 DeepSeek Harness 配置，模型按用量计费。切换到其他应用时，网页操作暂停；返回同一课程页后会重新核对题目。点击「停止 AI 答题」或关闭面板可停止后续网页操作，已经发出的模型请求仍可能计费。

也可以由你或桌面助手指定答案，无需配置模型。在项目目录打开 PowerShell，运行以下命令。先读取题目，再把示例中的 `A` 换成实际答案；多选可写 `'A,C'`。如果章节、题干或选项发生变化，工具会要求重新读取。

```powershell
$q = .\course_desktop.ps1 -Quiz read | ConvertFrom-Json
$q | Format-List chapter, text, options
if ($q.key) {
    .\course_desktop.ps1 -Quiz choose -Question $q.key -Choices A
    if ($LASTEXITCODE -eq 0) {
        .\course_desktop.ps1 -Quiz submit -Question $q.key -Choices A
    }
}
```

## Windows 快速开始

适用于 64 位 Windows 上已登录的学习通桌面客户端。双击入口使用系统的 .NET Framework 4.x 编译器，无需手动编译、安装 Python 或配置 AI 密钥。

1. **拿到启动器。** 已有本地项目的用户，打开包含 `README.md` 和 `开始续播.cmd` 的文件夹，直接做第 2 步。首次下载的用户，先登录有访问权限的 GitHub 账号，再[下载项目 ZIP](https://github.com/Aikun-denaiwe/cxtudy-auto/archive/refs/heads/main.zip)。右键 ZIP →「全部解压」→「提取」，进入解压后的 `cxtudy-auto-main` 文件夹。如果 Windows 隐藏扩展名，文件显示为「开始续播」，类型为「Windows 命令脚本」。
2. **打开一门课。** 在学习通桌面客户端进入目标课程，打开任意章节的详情页，显示右侧「目录」，清空目录搜索并展开各章。整门课模式从目录第一节开始，可以从任意章节打开启动器。
3. **扫描目录。** 双击 **开始续播.cmd**，输入字母 `A` 并按回车。启动器会按当前课程的目录列出章节号和标题。核对数量、第一节和最后一节；如果有遗漏，输入任意文字并回车退出，展开缺少的章节后重新扫描。
4. **开始播放。** 目录核对无误后，在确认提示处直接按回车，单击任务栏的学习通图标并保持在前台。程序依次打开各节，检查内容标签里的播放器，跳过独立的测验标签和已完成的视频任务点。同一内容页有多个可识别播放器时会逐个核对。
5. **查看结果。** 看到「本次检查 … 节，核对完成 … 个视频」后，可回课程目录查看平台进度。程序只处理当前这一门课的视频。换课时打开另一门课的任意章节，再从第 3 步开始。只有客户端公开相同目录和播放器结构的课程可用，遇到布局差异请查看启动器提示。
6. **停止与重开。** 切到启动器按 `Ctrl+C` 可停止。再次选择 `A` 会重新核对整门课，按客户端显示的完成状态跳过已结算的视频。运行记录保存在 `logs/labor-video-msaa-YYYYMMDD.log`，两种模式沿用同一个日志文件名。

原有劳动教育入口仍可用。在第 3 步输入 `L` 查看[旧清单](labor_video_playlist.json)，也可直接输入清单内的章节号（如 `4.4`）并按回车。核对当前视频标题后再按回车，从该节继续旧清单。

### 从当前章节继续

在学习通打开要接着看的章节，双击 **开始续播.cmd**，输入 **C** 并按回车。核对显示的章节号后再按回车，切回学习通。适合处理完页面提示之后继续，或从上次停住的章节开始。

前台播放器显示正在播放、时间却停住约 30 秒时，程序会尝试用暂停和播放按钮恢复一次。仍无进度或检测到视频弹题时，程序会在日志里指出所在章节，留在当前页等你处理。

### 后台连续播放整门课

在学习通打开课程的章节详情页，双击 **开始续播.cmd**，输入 **B** 并按回车。确认目录后再按一次回车，即可切到其他应用。程序从目录第一节开始，读取当前播放器的进度和任务点状态；视频完成后，它会在学习通窗口里打开下一节并核对章节标题。命令行入口是 `course_msaa.exe <项目目录> --background`，加 `--check` 可只读查看当前页是否显示前台要求。

如果视频明确要求前台观看、后台播放请求未生效，或约 30 秒内无法确认播放时间前进，启动器会提示切回学习通。等待前台的时间不计入每节超时，切回来后会重新核对当前章节。结束程序仍可按 `Ctrl+C`。

### 遇到提示时怎么处理

**只想切到别的窗口听当前视频？** 在学习通里先打开并播放目标视频，再双击同目录的 **后台播放.cmd**。这个入口使用 Windows 媒体面板里的学习通会话，已在播放时只检查状态，暂停时发送一次播放请求。五秒后显示状态及可用的进度反馈。关闭命令窗口后，由学习通继续管理播放。

单视频入口只控制当前视频；要自动切章，请在「开始续播.cmd」中选择 **B**。只读检查 Windows 媒体会话可运行 `powershell.exe -NoProfile -File .\course_media.ps1 -Check`。

| 看到的提示 | 下一步 |
| --- | --- |
| 「找到 0 个学习通客户端窗口」或找到多个窗口 | 打开并登录桌面客户端，保留一个学习通主窗口，进入视频页后重新启动。 |
| 「未配置起始章节」或「未核实章节标题」 | 对照启动器清单核对课程、章节号和完整标题，确认播放器已加载后重试。 |
| 「学习通失焦，等待窗口回到前台」 | 单击学习通窗口并保持在视频页，运行中的启动器会继续检查。若窗口已经报超时，请重新启动。 |
| 「已存在一个无障碍续播进程」 | 返回先前打开的启动器查看状态。要重新开始，先在原窗口按 `Ctrl+C`。 |
| 「未找到系统 C# 编译器」或「编译失败」 | 前者请检查 64 位 Windows 的 .NET Framework 4.x 安装；后者先完整解压 ZIP，确认启动器和随包提供的 C# 源文件位于同一目录。 |

## 命令行运行视频续播

使用 64 位 Windows 和系统 .NET Framework C# 编译器。在仓库根目录打开 PowerShell，将程序编译到当前用户的本地应用目录。

```powershell
$courseRoot = (Get-Location).Path
$build = Join-Path $env:LOCALAPPDATA 'cxtudy-auto\build'
$null = New-Item -ItemType Directory -Path $build -Force
$runner = Join-Path $build 'course_msaa.exe'
$compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $compiler /nologo /target:exe /utf8output /codepage:65001 /reference:Accessibility.dll /reference:System.Web.Extensions.dll "/out:$runner" course_msaa.cs course_catalog.cs course_msaa_runner.cs
if ($LASTEXITCODE -ne 0) { throw '编译失败' }
```

在客户端打开目标课程、章节及视频页。核对清单中的章节号和完整标题，然后在同一 PowerShell 窗口运行。以下以 4.4 为起点。[章节清单](labor_video_playlist.json)

```powershell
# 只读预览当前课程的目录和当前页播放器
& $runner $courseRoot --all --check
# 扫描并处理当前课程，也可加 --max-sections 1 只处理第一节
& $runner $courseRoot --all
# 从当前页所在章节继续。加 --check 可只预览续播起点
& $runner $courseRoot --all --from-current
# 旧清单模式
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

1. 当前计划依次处理《劳动理论教育》《形势与政策（1）》《军事理论（同济大学版）》。每门课打开后，使用 `A` 重新读取它自己的目录。
2. 配置的视频处理完后，回目录核查尚余的视频和测验。若平台明确要求先做测验才能继续看视频，记录前置条件和三次正常打开视频的结果，再提前处理相应测验。
3. 将课程名、章节名、题型、题面和完整选项交给 Harness。桥接程序按原文匹配选项，对缺题、重复答案和无效选择报错。返回的选择索引从 0 开始。提交前核对回填结果，提交后以平台回执验收。当前视频程序只执行视频阶段。
4. 每门课结束前，在课程列表重新核对总进度。完成视频清单后仍可能有测验任务点。

## DeepSeek Harness 与费用

视频清单完成后，打开学习通的「章节测验」。如果要使用 AI 建议，需要已配置的 DeepSeek Harness、Node.js 22 或更高版本，以及 PATH 中供费用解析使用的 `zstd`。桥接从 `%USERPROFILE%\dsh-core\node_modules\@deepseek-ai\dsh\lib\bin.js` 启动，使用 `%USERPROFILE%\.dsh-community` 中的配置。

在项目文件夹打开记事本，将下面的示例替换为实际课程、章节、题目和页面上的完整选项。选择「另存为」，文件名填 `questions.json`，文件类型选「所有文件」，编码选 UTF-8，保存到与 `course_harness.js` 相同的文件夹。每道题使用唯一的 `id`。单选、多选、判断的 `type` 分别填 `single`、`multiple`、`boolean`。

```json
{"course":"练习课程","chapter":"示例章节","questions":[{"id":"q1","type":"single","text":"一小时有多少分钟？","options":["30分钟","60分钟"]}]}
```

单击该文件夹的地址栏，输入 `powershell` 并按回车。在打开的窗口执行下面一行。这一步会将题目和选项发送给已配置的模型，并产生调用费用。

```powershell
cmd /d /c "node course_harness.js < questions.json"
```

输出中 `ok` 为 `true` 时，按题号查看 `answers`。例如 `{"id":"q1","selected":[1]}` 表示该题的第二个选项。回到客户端逐题核对并手动选择，点「提交」后查看平台回执。若 `ok` 为 `false`，先查看 `message`。费用看 `billing.estimatedCny`，显示 `null` 表示金额待核对。

用量取自 Harness 会话日志。每次调用按模型、输入缓存命中情况和输出 Token 记账，结果写入本地 `logs/model-cost-*.json`。金额依据代码中的费率表估算，价格变动时需更新费率，缺失数据需另行核对。一次连通测试的估算为 ¥0.014548。视频续播不调用模型。[费用计算源码](harness_meter.js)

## 验证与旧版脚本

2026-11-19 实机日志显示，19:25:04 第 4.3 节视频任务点完成，19:25:11 程序核实已切到第 4.4 节，19:25:21 确认播放。此前 Python 坐标方案能识别画面，但在该桌面环境中无法可靠移动光标。MSAA 版本直接使用客户端提供的控件操作。

以下测试可离线运行。Python 测试需要 Pillow。旧版界面识别入口是 `course_video.py`，其 Windows OCR 路径还需 `winocr`。旧版坐标流程的参数可用 `python run.py --help` 查看。

```powershell
python -m pip install -r requirements.txt
python -m unittest test_course_video
node --test test_harness_meter.js test_course_harness.js
```
