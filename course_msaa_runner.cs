using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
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
                throw new ArgumentException("用法: course_msaa.exe <课程项目目录> <--background、--all 或旧清单章节号> [--from-current] [--check] [--max-sections N] [--timeout-minutes N]");
            bool check = false;
            bool fromCurrent = false;
            string expectedPage = null;
            int maxSections = 0;
            int timeoutMinutes = 45;
            for (int i = 2; i < args.Length; i++)
            {
                if (args[i] == "--check") check = true;
                else if (args[i] == "--from-current") fromCurrent = true;
                else if (args[i] == "--expected-page" && i + 1 < args.Length) expectedPage = args[++i];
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
            bool interactive = args.Length == 1;
            bool background = !interactive && args[1] == "--background";
            bool whole = background || (!interactive && args[1] == "--all");
            string legacyChapter = null;
            if (interactive)
            {
                Console.WriteLine("C 从当前章前台续播；A 从第一节前台播放；B 从第一节后台播放；L 查看劳动教育旧清单。也可直接输入旧清单章节号。");
                string mode = (Console.ReadLine() ?? "").Trim();
                if (mode.Length == 0) return 0;
                background = mode.Equals("B", StringComparison.OrdinalIgnoreCase);
                fromCurrent = mode.Equals("C", StringComparison.OrdinalIgnoreCase);
                whole = background || fromCurrent || mode.Equals("A", StringComparison.OrdinalIgnoreCase);
                if (!whole && !mode.Equals("L", StringComparison.OrdinalIgnoreCase)) legacyChapter = mode;
            }
            if (fromCurrent && !whole) throw new ArgumentException("--from-current 需与 --all 或 --background 一起使用。");
            if (expectedPage != null && !fromCurrent) throw new ArgumentException("--expected-page 需要从当前章续播。");
            if (whole)
            {
                var target = StudyMsaa.FindStudyWindow();
                var initial = CourseCatalog.Parse(StudyMsaa.ReadVideo(target, null));
                if (expectedPage != null && expectedPage != initial.PageIdentity)
                    throw new InvalidOperationException("学习通页面已变化。请等桌面面板刷新章节后再开始。");
                foreach (var entry in initial.Lessons) Console.WriteLine("{0}  {1}", entry.Number, entry.Title);
                Console.WriteLine("已读取 {0} 节，当前章节《{1}》。", initial.Lessons.Count, initial.Title);
                int startIndex = initial.GetStartIndex(fromCurrent);
                var lessons = initial.Lessons.Skip(startIndex).Take(maxSections == 0 ? initial.Lessons.Count : maxSections).ToList();
                if (fromCurrent) Console.WriteLine("续播起点：{0} {1}，本次计划检查 {2} 节。", lessons[0].Number, lessons[0].Title, lessons.Count);
                if (check)
                {
                    if (background) Console.WriteLine(initial.RequiresForeground ? "当前页显示前台观看要求。" : "当前页未读到前台观看提示。");
                    Console.WriteLine("当前内容标签：{0}；已识别播放器：{1}。", initial.LoadedTab < 0 ? "尚未加载" :
                        initial.Tabs[initial.LoadedTab].Name, initial.Players.Count);
                    return 0;
                }
                if (interactive)
                {
                    Console.WriteLine(fromCurrent ? "请核对续播起点。按回车后切回学习通，从当前章节继续。输入其他内容退出。" :
                        background ? "请核对目录。按回车从第一节开始后台续播，遇到前台观看要求时会等待。输入其他内容退出。" :
                        "请核对目录是否完整。按回车从第一节开始并切回学习通，输入其他内容退出。");
                    if (Console.ReadLine() != "") return 0;
                }
                bool first;
                using (var guard = new Mutex(false, StudyMsaa.PlaybackMutexName, out first))
                {
                    if (!first) throw new InvalidOperationException("已存在一个无障碍续播进程。");
                    logDirectory = Path.Combine(root, "logs");
                    Directory.CreateDirectory(logDirectory);
                    RunCourse(target, initial, lessons, fromCurrent, TimeSpan.FromMinutes(timeoutMinutes), logDirectory, background);
                }
                return 0;
            }
            var playlist = json.Deserialize<string[][]>(File.ReadAllText(Path.Combine(root, "labor_video_playlist.json"), Encoding.UTF8));
            string chapter;
            if (interactive && legacyChapter == null)
            {
                Console.WriteLine("《劳动理论教育》视频续播。请先在学习通打开以下任一章节的视频页。");
                foreach (var lesson in playlist) Console.WriteLine("  {0}  {1}", lesson[0], lesson[1]);
                Console.Write("输入当前章节号（例如 4.4），或按回车退出：");
                chapter = (Console.ReadLine() ?? "").Trim();
                if (chapter.Length == 0) return 0;
            }
            else chapter = legacyChapter ?? args[1];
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
            using (var lockHandle = new Mutex(false, StudyMsaa.PlaybackMutexName, out created))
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

    private static CourseCatalog Snapshot(IntPtr window, string course)
    {
        var page = CourseCatalog.Parse(StudyMsaa.ReadVideo(window, null));
        if (page.Course != course) throw new OperationCanceledException("当前课程已切换，本次续播结束。");
        return page;
    }

    private static CourseCatalog AwaitPage(IntPtr window, string course, Func<CourseCatalog, bool> ready)
    {
        return AwaitPage(() => CourseCatalog.Parse(StudyMsaa.ReadVideo(window, null)),
            course, ready, TimeSpan.FromSeconds(ChapterLoadSeconds));
    }

    internal static CourseCatalog AwaitPage(Func<CourseCatalog> read, string course, Func<CourseCatalog, bool> ready, TimeSpan timeout)
    {
        var timer = Stopwatch.StartNew();
        Exception lastReadError = null;
        do
        {
            CourseCatalog page = null;
            try { page = read(); }
            catch (InvalidOperationException error) { lastReadError = error; }
            // Chromium can temporarily disconnect its accessibility tree while changing pages.
            catch (COMException error) { lastReadError = error; }
            if (page != null)
            {
                if (page.Course != course) throw new InvalidOperationException("当前课程已切换，本次续播结束。");
                if (ready(page)) return page;
            }
            TimeSpan remaining = timeout - timer.Elapsed;
            if (remaining > TimeSpan.Zero) Thread.Sleep(Math.Min(700, (int)remaining.TotalMilliseconds));
        } while (timer.Elapsed < timeout);
        string message = "等待目标章节或内容标签加载超时，请检查客户端。";
        if (lastReadError != null) message += " 最近一次读取错误：" + lastReadError.Message;
        throw new TimeoutException(message, lastReadError);
    }

    private static void ReturnToCourse(IntPtr window, Stopwatch clock, string log)
    {
        if (StudyMsaa.IsForeground(window)) return;
        Log(log, "请切回学习通，程序会从当前步骤继续。");
        clock.Stop();
        try
        {
            while (!StudyMsaa.IsForeground(window))
            {
                if (!StudyMsaa.WindowExists(window)) throw new InvalidOperationException("学习通窗口已关闭，请重新启动续播。");
                Thread.Sleep(1000);
            }
        }
        finally { clock.Start(); }
    }

    private static CourseCatalog ReadCourse(IntPtr window, string course, bool background, Stopwatch clock, string log)
    {
        try { return Snapshot(window, course); }
        catch (Exception ex)
        {
            if (!background || StudyMsaa.IsForeground(window) ||
                !(ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException)) throw;
            ReturnToCourse(window, clock, log);
            return Snapshot(window, course);
        }
    }

    private static CourseCatalog Navigate(IntPtr window, CourseCatalog source, bool background, Stopwatch clock, string log,
        Func<CourseCatalog, StudyMsaa.Control> target, Func<CourseCatalog, bool> arrived)
    {
        bool inBackground = background && !StudyMsaa.IsForeground(window);
        var control = target(source);
        try
        {
            if (control.Invoke(window, inBackground)) return AwaitPage(window, source.Course, arrived);
        }
        catch (COMException error)
        {
            Log(log, "操作《" + control.Name + "》时控件调用失败，重新核对页面。错误码：0x" + error.ErrorCode.ToString("X8"));
        }
        catch (TimeoutException error)
        {
            Log(log, "切换到《" + control.Name + "》后尚未核实目标页面。" + error.Message);
        }
        if (background) ReturnToCourse(window, clock, log);
        else if (!StudyMsaa.IsForeground(window)) throw new InvalidOperationException("切换页面时学习通失焦，请重新启动。");

        var page = AwaitPage(window, source.Course, p => arrived(p) ||
            p.Chapter == source.Chapter && p.Title == source.Title && p.LoadedTab == source.LoadedTab &&
            source.Tabs.Select(x => x.Name).SequenceEqual(p.Tabs.Select(x => x.Name)));
        if (arrived(page)) return page;
        try
        {
            var refreshed = target(page);
            if (!refreshed.Invoke(window)) throw new InvalidOperationException("请在前台核对学习通目录。");
            return AwaitPage(window, source.Course, arrived);
        }
        catch (COMException error)
        {
            throw new InvalidOperationException("重新操作《" + control.Name + "》失败，错误码：0x" + error.ErrorCode.ToString("X8"), error);
        }
    }

    private static void RunCourse(IntPtr window, CourseCatalog initial, List<CourseCatalog.Lesson> lessons,
        bool fromCurrent, TimeSpan timeout, string log, bool background)
    {
        var clock = Stopwatch.StartNew();
        if (fromCurrent) Log(log, "从 " + lessons[0].Number + " " + lessons[0].Title + " 继续播放。");
        int videos = 0;
        foreach (var lesson in lessons)
        {
            var deadline = clock.Elapsed + timeout;
            if (!background) WaitForForeground(window, clock, deadline, log);
            var page = ReadCourse(window, initial.Course, background, clock, log);
            if (fromCurrent && lesson == lessons[0] && page.Chapter != initial.Chapter)
                throw new InvalidOperationException("当前章节在启动后已变化，请重新核对续播起点。");
            var row = page.Lessons.SingleOrDefault(x => x.Number == lesson.Number && x.Title == lesson.Title);
            if (row == null) throw new InvalidOperationException("目录已变化，未找到 " + lesson.Number + " " + lesson.Title);
            if (page.Title == lesson.Title && page.Lessons.Count(x => x.Title == lesson.Title) > 1)
            {
                // Leave a same-named page first so a new chapter ID confirms the exact row was opened.
                var anchor = page.Lessons.FirstOrDefault(x => x.Title != lesson.Title);
                if (anchor == null) throw new InvalidOperationException("目录中所有章节同名，无法核对切章。");
                string previous = page.Chapter;
                page = Navigate(window, page, background, clock, log,
                    p => p.Lessons.Single(x => x.Number == anchor.Number && x.Title == anchor.Title).Link,
                    p => p.Title == anchor.Title && p.Chapter != previous);
            }
            if (page.Title != lesson.Title)
            {
                string previous = page.Chapter;
                page = Navigate(window, page, background, clock, log,
                    p => p.Lessons.Single(x => x.Number == lesson.Number && x.Title == lesson.Title).Link,
                    p => p.Title == lesson.Title && p.Chapter != previous);
            }
            string chapter = page.Chapter;
            var tabs = page.Tabs.Select(c => c.Name).ToArray();
            for (int tab = 0; tab < tabs.Length; tab++)
            {
                string name = tabs[tab];
                if (!name.Contains("视频") && System.Text.RegularExpressions.Regex.IsMatch(name, "^(章节|单元|课后|随堂|课程)?(测验|测评|作业|考试|测试)$")) continue;
                string label = lesson.Number + " " + lesson.Title + " / " + name;
                if (!background) WaitForForeground(window, clock, deadline, log);
                page = ReadCourse(window, initial.Course, background, clock, log);
                if (page.Chapter != chapter || !tabs.SequenceEqual(page.Tabs.Select(c => c.Name)))
                    throw new InvalidOperationException("客户端章节或标签已变化：" + label);
                if (page.LoadedTab != tab)
                    page = Navigate(window, page, background, clock, log, p => p.Tabs[tab],
                        p => p.Chapter == chapter && p.LoadedTab == tab);
                // Allow an embedded video iframe to populate after its card has loaded.
                if (page.Players.Count == 0 && page.VideoFrames == 0 && !name.Contains("视频"))
                {
                    Thread.Sleep(2000);
                    page = AwaitPage(window, initial.Course, p => p.Chapter == chapter && p.LoadedTab == tab);
                }
                if (page.VideoFrames > page.Players.Count || (name.Contains("视频") && page.Players.Count == 0))
                    page = AwaitPage(window, initial.Course, p => p.Chapter == chapter && p.LoadedTab == tab &&
                        p.Players.Count > 0 && p.Players.Count >= p.VideoFrames);
                if (page.Players.Count == 0) { Log(log, label + " 未检测到视频。"); continue; }
                int playerCount = page.Players.Count;
                int last = -1, attempts = 0;
                bool triedBackground = false;
                string lastTime = null;
                TimeSpan lastAdvance = clock.Elapsed;
                ForegroundPlaybackWatch watch = null;
                Log(log, label + " 检测到 " + playerCount + " 个播放器。");
                while (page.PendingPlayer >= 0)
                {
                    if (clock.Elapsed >= deadline) throw new TimeoutException(label + " 等待视频完成超时。");
                    if (!background) WaitForForeground(window, clock, deadline, log);
                    page = ReadCourse(window, initial.Course, background, clock, log);
                    if (page.Chapter != chapter || page.LoadedTab != tab || page.Players.Count != playerCount)
                        throw new InvalidOperationException(label + " 页面或播放器数量已变化。");
                    if (page.PendingPlayer < 0) break;
                    if (page.HasVideoQuestion) throw new InvalidOperationException(label + " 检测到视频弹题，请在学习通处理后从当前章续播。");
                    var player = page.Players[page.PendingPlayer];
                    var buttons = player.Where(c => c.Role == StudyMsaa.Button).ToList();
                    bool foreground = StudyMsaa.IsForeground(window);
                    bool away = background && !foreground;
                    if (last != page.PendingPlayer || !away)
                    {
                        triedBackground = false;
                        lastTime = null;
                        lastAdvance = clock.Elapsed;
                    }
                    if (last != page.PendingPlayer)
                    {
                        attempts = 0;
                        last = page.PendingPlayer;
                        watch = new ForegroundPlaybackWatch();
                    }
                    var pause = buttons.Where(c => c.Name == "暂停").ToList();
                    bool playing = pause.Count != 0;
                    var position = CourseCatalog.Position(player);
                    if (away)
                    {
                        if (position != lastTime) { lastTime = position; lastAdvance = clock.Elapsed; }
                        if (page.RequiresForeground || (!playing && triedBackground) ||
                            clock.Elapsed - lastAdvance > ForegroundPlaybackWatch.NoProgressTimeout)
                        {
                            Log(log, label + " 需要前台观看或后台播放未能继续。");
                            watch.Observe(null, false, clock.Elapsed);
                            ReturnToCourse(window, clock, log);
                            continue;
                        }
                    }
                    var duration = CourseCatalog.Duration(player);
                    var action = watch.Observe(duration == null || duration == position ? null : position,
                        foreground && playing, clock.Elapsed);
                    if (action == ForegroundPlaybackWatch.Action.Stop)
                        throw new TimeoutException(label + " 在 " + position + " 恢复后仍无进度，请在客户端检查后从当前章续播。");
                    if (playing)
                    {
                        attempts = 0;
                        if (action == ForegroundPlaybackWatch.Action.PauseToResume)
                        {
                            if (pause.Count != 1) throw new InvalidOperationException(label + " 无法唯一识别暂停按钮，请在客户端检查播放器。");
                            try
                            {
                                if (pause[0].Invoke(window)) Log(log, label + " 停在 " + position + "，已暂停，下一次检查将尝试恢复播放。");
                                else watch = new ForegroundPlaybackWatch();
                            }
                            catch (COMException error)
                            {
                                Log(log, label + " 暂停控件暂不可用，重新检查播放状态。错误码：0x" + error.ErrorCode.ToString("X8"));
                            }
                        }
                    }
                    else
                    {
                        if (!away && ++attempts > 3) throw new InvalidOperationException(label + " 三次检查后仍未确认播放或完成。");
                        var play = buttons.Where(c => c.Name == "播放" || c.Name == "播放视频").ToList();
                        if (away) triedBackground = true;
                        try { if (play.Count == 1) play[0].Invoke(window, away); }
                        catch (System.Runtime.InteropServices.COMException) { if (!away) throw; }
                    }
                    Thread.Sleep(TimeSpan.FromSeconds(PollSeconds));
                }
                videos += playerCount;
                Log(log, label + " 已核对视频完成。");
            }
        }
        Log(log, String.Format("本次检查 {0} 节，核对完成 {1} 个视频。", lessons.Count, videos));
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
