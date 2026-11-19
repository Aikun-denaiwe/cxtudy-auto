using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

internal static class CourseVideoRunner
{
    private const int PollSeconds = 5;
    private const int ChapterLoadSeconds = 30;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        string logDirectory = null;
        try
        {
            if (args.Length == 0)
                throw new ArgumentException("用法: course_msaa.exe <课程项目目录> <起始章节> [--check] [--max-sections N] [--timeout-minutes N]");
            bool check = false;
            int maxSections = 0;
            int timeoutMinutes = 45;
            for (int i = 2; i < args.Length; i++)
            {
                if (args[i] == "--check") check = true;
                else if (args[i] == "--max-sections" && i + 1 < args.Length)
                {
                    if (!Int32.TryParse(args[++i], out maxSections) || maxSections < 0)
                        throw new ArgumentException("最大节数必须是非负整数。");
                }
                else if (args[i] == "--timeout-minutes" && i + 1 < args.Length)
                {
                    if (!Int32.TryParse(args[++i], out timeoutMinutes) || timeoutMinutes < 1 || timeoutMinutes > 180)
                        throw new ArgumentException("每节超时必须在 1 到 180 分钟之间。");
                }
                else throw new ArgumentException("无法识别参数 " + args[i]);
            }

            string root = Path.GetFullPath(args[0]);
            var json = new JavaScriptSerializer();
            var playlist = json.Deserialize<string[][]>(File.ReadAllText(Path.Combine(root, "labor_video_playlist.json"), Encoding.UTF8));
            bool interactive = args.Length == 1;
            string chapter;
            if (interactive)
            {
                Console.WriteLine("《劳动理论教育》视频续播。请先在学习通打开以下任一章节的视频页。");
                foreach (var lesson in playlist) Console.WriteLine("  {0}  {1}", lesson[0], lesson[1]);
                Console.Write("输入当前章节号（例如 4.4），或按回车退出：");
                chapter = (Console.ReadLine() ?? "").Trim();
                if (chapter.Length == 0) return 0;
            }
            else chapter = args[1];
            int start = Array.FindIndex(playlist, lesson => lesson[0] == chapter);
            if (start < 0) throw new ArgumentException("未配置起始章节 " + chapter);
            IntPtr window = StudyMsaa.FindStudyWindow();
            var clock = Stopwatch.StartNew();

            if (check || interactive)
            {
                string title = playlist[start][1];
                string next = start + 1 < playlist.Length ? playlist[start + 1][1] : "";
                var page = WaitForTitle(window, title, next, clock);
                if (check)
                {
                    Console.WriteLine(json.Serialize(new {
                        chapter, title, foreground = StudyMsaa.IsForeground(window),
                        done = page.Done, playing = page.Playing, playControls = page.Play.Length, nextControls = page.Next.Length
                    }));
                    return 0;
                }
                Console.WriteLine("已核对当前章节 {0}《{1}》。按回车开始，然后切回学习通。", chapter, title);
                Console.WriteLine("输入其他内容退出。续播期间可在本窗口按 Ctrl+C 停止。");
                if (Console.ReadLine() != "") return 0;
            }

            bool created;
            using (var lockHandle = new Mutex(false, @"Local\CxstudyVideoMsaa", out created))
            {
                if (!created) throw new InvalidOperationException("已存在一个无障碍续播进程。");
                logDirectory = Path.Combine(root, "logs");
                Directory.CreateDirectory(logDirectory);
                var remaining = playlist.Skip(start).Take(maxSections == 0 ? playlist.Length : maxSections).ToArray();
                Run(window, remaining, clock, TimeSpan.FromMinutes(timeoutMinutes), logDirectory);
            }
            return 0;
        }
        catch (Exception error)
        {
            if (logDirectory != null) Log(logDirectory, error.Message);
            else Console.Error.WriteLine(error.Message);
            return 2;
        }
    }

    private static void Run(IntPtr window, string[][] playlist, Stopwatch clock, TimeSpan timeout, string logDirectory)
    {
        Log(logDirectory, "开始无障碍续播，从 " + playlist[0][0] + " 到 " + playlist[playlist.Length - 1][0] + "。");
        for (int index = 0; index < playlist.Length; index++)
        {
            var lesson = playlist[index];
            var next = index + 1 < playlist.Length ? playlist[index + 1] : null;
            string nextTitle = next == null ? "" : next[1];
            var deadline = clock.Elapsed + timeout;
            WaitForVideo(window, lesson, nextTitle, clock, deadline, logDirectory);
            if (next == null) break;

            WaitForForeground(window, clock, deadline, logDirectory);
            while (true)
            {
                var page = StudyMsaa.ReadPage(window, lesson[1], nextTitle);
                if (!page.Done || page.Next.Length != 1)
                    throw new InvalidOperationException("切章前未核实当前视频完成或唯一的目标控件《" + nextTitle + "》。");
                if (page.Next[0].Invoke(window)) break;
                WaitForForeground(window, clock, deadline, logDirectory);
            }

            WaitForTitle(window, nextTitle, "", clock);
            Log(logDirectory, "已核实切到 " + next[0] + " " + nextTitle + "。");
        }
        Log(logDirectory, "本次配置的视频任务已处理完毕。");
    }

    private static void WaitForVideo(IntPtr window, string[] lesson, string nextTitle, Stopwatch clock,
        TimeSpan deadline, string logDirectory)
    {
        int misses = 0;
        int playAttempts = 0;
        var nextLog = TimeSpan.Zero;
        string label = lesson[0] + " " + lesson[1];
        while (clock.Elapsed < deadline)
        {
            WaitForForeground(window, clock, deadline, logDirectory);
            var page = StudyMsaa.ReadPage(window, lesson[1], nextTitle);
            if (page.Done)
            {
                Log(logDirectory, label + " 客户端显示任务点已完成。");
                return;
            }
            if (page.Playing)
            {
                misses = playAttempts = 0;
                if (clock.Elapsed >= nextLog)
                {
                    Log(logDirectory, label + " 正在播放，等待平台结算。");
                    nextLog = clock.Elapsed + TimeSpan.FromMinutes(1);
                }
            }
            else if (page.Located && page.Play.Length == 1)
            {
                if (playAttempts == 3) throw new InvalidOperationException(label + " 三次尝试后仍未确认播放。");
                if (page.Play[0].Invoke(window))
                {
                    Log(logDirectory, label + " 已调用播放控件。");
                    misses = 0;
                    playAttempts++;
                }
            }
            else if (++misses == 3)
                throw new InvalidOperationException("连续三次未核实 " + label + " 的视频控件。");
            Thread.Sleep(TimeSpan.FromSeconds(PollSeconds));
        }
        throw new TimeoutException(label + " 等待平台结算超时。");
    }

    private static void WaitForForeground(IntPtr window, Stopwatch clock, TimeSpan deadline, string logDirectory)
    {
        if (StudyMsaa.IsForeground(window)) return;
        Log(logDirectory, "学习通失焦，等待窗口回到前台。");
        do
        {
            if (clock.Elapsed >= deadline) throw new TimeoutException("等待学习通回到前台超时。");
            Thread.Sleep(TimeSpan.FromSeconds(PollSeconds));
        } while (!StudyMsaa.IsForeground(window));
        Log(logDirectory, "学习通已回到前台。");
    }

    private static StudyMsaa.VideoPage WaitForTitle(IntPtr window, string title, string next, Stopwatch clock)
    {
        var deadline = clock.Elapsed + TimeSpan.FromSeconds(ChapterLoadSeconds);
        do
        {
            var page = StudyMsaa.ReadPage(window, title, next);
            if (page.Located) return page;
            Thread.Sleep(TimeSpan.FromSeconds(2));
        } while (clock.Elapsed < deadline);
        throw new TimeoutException("未核实章节标题《" + title + "》。");
    }

    private static void Log(string directory, string message)
    {
        var now = DateTime.Now;
        string line = now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message;
        string path = Path.Combine(directory, "labor-video-msaa-" + now.ToString("yyyyMMdd") + ".log");
        File.AppendAllText(path, line + Environment.NewLine, new UTF8Encoding(false));
        Console.WriteLine(line);
    }
}
