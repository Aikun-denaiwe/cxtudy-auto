using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class PanelWake : IDisposable
{
    private readonly EventWaitHandle wake;
    private readonly Mutex instance;
    internal readonly bool IsPrimary;

    internal PanelWake(string name)
    {
        // Publish the signal before claiming the mutex, even during simultaneous launches.
        wake = new EventWaitHandle(false, EventResetMode.AutoReset, name + "Wake");
        instance = new Mutex(false, name, out IsPrimary);
        if (!IsPrimary) wake.Set();
    }
    internal bool Consume() { return wake.WaitOne(0); }
    public void Dispose() { instance.Dispose(); wake.Dispose(); }
}

internal sealed class PanelHotkey : NativeWindow, IDisposable
{
    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr window, int id);
    private readonly Action toggle;
    internal readonly bool Registered;

    internal PanelHotkey(Action toggle)
    {
        this.toggle = toggle;
        CreateHandle(new CreateParams { Parent = new IntPtr(-3) }); // HWND_MESSAGE
        Registered = RegisterHotKey(Handle, 1, 0x4001, (uint)Keys.N); // MOD_NOREPEAT | MOD_ALT
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312 && m.WParam == new IntPtr(1)) toggle();
        else base.WndProc(ref m);
    }
    public void Dispose()
    {
        if (Registered) UnregisterHotKey(Handle, 1);
        DestroyHandle();
    }
}

internal sealed class StudyDesktop : ApplicationContext
{
    internal const string InstanceMutexName = @"Local\CxstudyDesktopPanel";
    private const string StudyHome = "https://i.chaoxing.com/base";

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect bounds);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")]
    private static extern bool SetProcessDPIAware();

    private sealed class CourseView
    {
        internal string Identity;
        internal string Chapter;
        internal string Notice;
        internal string Clock, State;
        internal string[] Lessons = new string[0];
    }

    private readonly string project;
    private readonly string runnerPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "course_msaa.exe");
    private readonly NaiwaWindow window = new NaiwaWindow(350);
    private readonly LabDesktop lab;
    private readonly Label status = new Label { Dock = DockStyle.Fill, AutoEllipsis = true };
    private readonly Button start = new SoftButton { Text = "从当前章续播", BackColor = NaiwaWindow.Yellow, Enabled = false };
    private readonly Button stop = new SoftButton { Text = "停止续播", BackColor = NaiwaWindow.Green, ForeColor = Color.White, Enabled = false };
    private readonly Button directory = new SoftButton { Text = "课程目录", Enabled = false };
    private readonly ListBox lessons = new ListBox { Dock = DockStyle.Fill, Visible = false, HorizontalScrollbar = true };
    private readonly NotifyIcon tray;
    private readonly PanelHotkey hotkey;
    private readonly Icon trayIcon;
    internal NaiwaWindow Panel { get { return window; } }
    private bool waiting, hidden;
    private IntPtr lastLab;
    private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 350 };
    private readonly Stopwatch clock = Stopwatch.StartNew();

    private IntPtr target;
    private TimeSpan nextDiscovery;
    private TimeSpan nextSnapshot;
    private Task<CourseView> reading;
    private CourseView course;
    private Process runner;
    private volatile string runnerMessage;
    private string message;
    private bool dismissed;
    private bool showDirectory;

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--preview") {
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var sample = new LabDesktop(".", true)) Application.Run(sample);
            return;
        }
        bool show = args.Length == 2 && args[1] == "--show";
        if ((!show && args.Length != 1) || !Directory.Exists(args[0]))
        {
            MessageBox.Show("找不到 cxtudy-auto 项目目录，请从项目文件夹安装桌面面板。", "奶娃助手");
            return;
        }

        using (var instance = new PanelWake(InstanceMutexName))
        {
            if (!instance.IsPrimary) return;
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var desktop = new StudyDesktop(Path.GetFullPath(args[0]), true)) {
                desktop.timer.Tick += delegate {
                    if (instance.Consume()) desktop.RestorePanel();
                    else desktop.TrackWindow();
                };
                if (show) desktop.RestorePanel();
                desktop.timer.Start();
                Application.Run(desktop);
            }
        }
    }

    internal StudyDesktop(string project, bool integrateShell)
    {
        this.project = project;
        lab = new LabDesktop(project);
        window.Text = "奶娃助手 · 学习通";
        window.FormClosing += DismissWindow;
        // User closes are cancelled. An OS close actually destroys a form, so stop polling both.
        window.FormClosed += delegate { ExitThread(); };
        lab.FormClosed += delegate { ExitThread(); };
        var web = new SoftButton { Text = "打开学习通网页" };
        window.Add(status, 17, 204, 345, 44);
        window.Add(directory, 14, 253, 171, 34);
        window.Add(web, 194, 253, 172, 34);
        window.Add(start, 14, 297, 219, 39);
        window.Add(stop, 242, 297, 124, 39);
        window.Add(lessons, 17, 347, 346, 152);
        window.ConnectQuick(delegate { if (runner != null) StopPlayback(); else if (start.Enabled) StartPlayback(); });

        start.Click += delegate { StartPlayback(); };
        stop.Click += delegate { StopPlayback(); };
        web.Click += delegate { OpenMilkFrog(); };
        directory.Click += delegate
        {
            showDirectory = !showDirectory;
            lessons.Visible = showDirectory;
            window.SetHeight(showDirectory ? 510 : 350);
            directory.Text = showDirectory ? "收起目录" : "课程目录";
        };

        if (!integrateShell) return;
        hotkey = new PanelHotkey(TogglePanel);
        trayIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        tray = new NotifyIcon
        {
            Text = hotkey.Registered ? "奶娃助手 · 单击打开 · Alt+N 显示或隐藏" : "奶娃助手 · 单击打开 · Alt+N 不可用",
            Icon = trayIcon ?? SystemIcons.Application,
            ContextMenuStrip = new ContextMenuStrip(),
            Visible = true
        };
        tray.MouseClick += (sender, e) => { if (e.Button == MouseButtons.Left) RestorePanel(); };
        tray.ContextMenuStrip.Items.Add("显示桌面面板", null, delegate { RestorePanel(); });
        tray.ContextMenuStrip.Items.Add("在 Edge 打开实验室课程", null, delegate {
            try { using (Process.Start(new ProcessStartInfo("msedge.exe", "https://sakt.nuist.edu.cn/students/myCourse") { UseShellExecute = true })) { } }
            catch (Win32Exception error) { MessageBox.Show(error.Message, "无法打开 Microsoft Edge"); }
        });
        tray.ContextMenuStrip.Items.Add("退出桌面面板", null, delegate { ExitThread(); });
    }

    internal void TogglePanel()
    {
        if (!window.Visible && !lab.Visible) { RestorePanel(); return; }
        hidden = true;
        waiting = false;
        window.Hide();
        lab.DismissPanel();
    }

    internal void RestorePanel()
    {
        hidden = dismissed = false;
        window.SetView(NaiwaWindow.View.Full);
        lab.RestorePanel();
        waiting = true;
        if (window.Visible && !StudyMsaa.IsForeground(target)) window.Hide();
        if (tray != null) {
            IntPtr front = StudyMsaa.GetForegroundWindow();
            if (!StudyMsaa.IsLabEdge(front) && !StudyMsaa.IsForeground(target) && !lab.Visible) {
                if (lastLab != IntPtr.Zero && StudyMsaa.IsLabEdge(lastLab) && !IsIconic(lastLab))
                    SetForegroundWindow(lastLab);
                else if (target != IntPtr.Zero && StudyMsaa.WindowExists(target) && !IsIconic(target))
                    SetForegroundWindow(target);
            }
            TrackWindow();
        } else ShowWaitingPanel();
    }

    private void ShowWaitingPanel()
    {
        if (showDirectory) {
            showDirectory = false;
            window.SetHeight(350);
        }
        reading = null;
        nextSnapshot = TimeSpan.Zero;
        ShowCourse(new CourseView());
        start.Enabled = false;
        message = null;
        UpdateWaitingPanel();
        window.Follow(Screen.FromPoint(Cursor.Position).WorkingArea);
        if (!window.Visible) window.Show();
    }

    private void UpdateWaitingPanel()
    {
        stop.Enabled = runner != null;
        window.SetQuick(runner == null ? "续播" : "停止", runner != null);
        status.Text = runner != null ? runnerMessage ?? "正在续播…" :
            message ?? "切到学习通客户端或 Edge 实验室课程详情页，助手会自动跟随。";
        window.Summary("奶娃助手", "打开课程后即可使用", "等待课程", null, status.Text);
    }

    internal static bool ShouldShow(bool studyVisible, bool studyForeground, bool panelForeground)
    {
        return studyVisible && (studyForeground || panelForeground);
    }

    internal static Point PanelLocation(Rectangle study, Rectangle workArea, Size panel)
    {
        int x = Math.Max(study.Left, study.Right - panel.Width - 18);
        int y = study.Top + 64;
        return new Point(Math.Max(workArea.Left, Math.Min(x, workArea.Right - panel.Width)),
            Math.Max(workArea.Top, Math.Min(y, workArea.Bottom - panel.Height)));
    }

    internal static string RunnerArguments(string project, string identity)
    {
        if (identity == null || !Regex.IsMatch(identity, @"\A[0-9]+/[0-9]+/[0-9]+\z"))
            throw new InvalidOperationException("当前课程或章节标识无效。");
        project = Path.GetFullPath(project);
        string finalBackslashes = new string('\\', project.Length - project.TrimEnd('\\').Length);
        return "\"" + project + finalBackslashes + "\" --all --from-current --expected-page " + identity;
    }

    private void DismissWindow(object sender, FormClosingEventArgs args)
    {
        if (args.CloseReason != CloseReason.UserClosing) return;
        args.Cancel = true;
        dismissed = true;
        if (!waiting && target != IntPtr.Zero) SetForegroundWindow(target);
        waiting = false;
        window.Hide();
    }

    private void TrackWindow()
    {
        RefreshRunner();
        if (hidden) return;
        lab.Track();
        if (lab.Visible) {
            lastLab = lab.CourseWindow;
            waiting = false;
            window.Hide();
            dismissed = false;
            return;
        }
        if (target != IntPtr.Zero && !StudyMsaa.WindowExists(target))
        {
            target = IntPtr.Zero;
            reading = null;
            dismissed = false;
            nextSnapshot = TimeSpan.Zero;
            ShowCourse(new CourseView { Notice = "正在读取当前课程…" });
        }
        if (target == IntPtr.Zero && clock.Elapsed >= nextDiscovery)
        {
            target = StudyMsaa.TryFindStudyWindow();
            nextDiscovery = clock.Elapsed + TimeSpan.FromSeconds(1);
        }

        NativeRect bounds = new NativeRect();
        bool available = target != IntPtr.Zero && !IsIconic(target) && GetWindowRect(target, out bounds);
        bool studyForeground = StudyMsaa.IsForeground(target);
        bool panelForeground = !waiting && window.Visible && StudyMsaa.IsForeground(window.Handle);
        if (!ShouldShow(available, studyForeground, panelForeground))
        {
            if (waiting) {
                if (!window.Visible) ShowWaitingPanel();
                else UpdateWaitingPanel();
                return;
            }
            window.Hide();
            dismissed = false;
            return;
        }
        if (dismissed) return;
        waiting = false;
        lastLab = IntPtr.Zero;

        var area = Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
        window.Follow(area);
        if (!window.Visible) window.Show();
        bool otherRunner = runner == null && IsPlaybackRunning();
        if (reading != null && reading.IsCompleted)
        {
            ShowCourse(reading.Result);
            reading = null;
            nextSnapshot = clock.Elapsed + TimeSpan.FromSeconds(runner != null || otherRunner ? 5 : 3);
        }
        if (reading == null && clock.Elapsed >= nextSnapshot) reading = ReadCourse(target);

        start.Enabled = course != null && course.Identity != null && runner == null && !otherRunner;
        stop.Enabled = runner != null;
        window.SetQuick(runner != null ? "停止" : "续播", runner != null || start.Enabled);
        status.Text = runner != null ? runnerMessage ?? "正在启动桌面续播…" :
            otherRunner ? "已有续播任务在运行。" : message ?? (course == null ? "正在读取当前课程…" : course.Notice);
        window.Summary("学习通客户端", course == null ? null : course.Chapter,
            course == null ? "正在读取" : course.State ?? "等待课程", course == null ? null : course.Clock, status.Text);
    }

    private static Task<CourseView> ReadCourse(IntPtr window)
    {
        var result = new TaskCompletionSource<CourseView>();
        var thread = new Thread(() =>
        {
            var view = new CourseView();
            try
            {
                var page = CourseCatalog.Parse(StudyMsaa.ReadVideo(window, null));
                view.Chapter = page.Title;
                view.Lessons = page.Lessons.Select(lesson => lesson.Number + "  " + lesson.Title).ToArray();
                var current = page.Lessons[page.GetStartIndex(true)];
                view.Chapter = current.Number + "  " + current.Title;
                view.Identity = page.PageIdentity;
                view.State = page.HasVideoQuestion ? "等待作答" : "章节已就绪";
                if (page.Players.Count > 0) {
                    var player = page.Players[Math.Max(0, page.PendingPlayer)];
                    var elapsed = CourseCatalog.Position(player);
                    var total = CourseCatalog.Duration(player);
                    if (elapsed != null && total != null) view.Clock = elapsed + " / " + total;
                    if (!page.HasVideoQuestion) view.State = page.PendingPlayer < 0 ? "本页视频已结束" :
                        player.Any(c => c.Role == StudyMsaa.Button && c.Name == "暂停") ? "播放中" : "等待播放";
                }
                view.Notice = "共 " + view.Lessons.Length + " 节 · 当前页 " + page.Players.Count + " 个播放器";
                if (page.RequiresForeground) view.Notice += " · 需前台观看";
            }
            catch (Exception error) { view.Notice = error.Message; }
            result.SetResult(view);
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task;
    }

    private void ShowCourse(CourseView current)
    {
        if (course == null || !course.Lessons.SequenceEqual(current.Lessons))
        {
            lessons.Items.Clear();
            lessons.Items.AddRange(current.Lessons);
        }
        if (course == null || course.Identity != current.Identity) message = null;
        course = current;
        if (!showDirectory) directory.Text = current.Lessons.Length == 0 ? "课程目录" : "课程目录  ·  " + current.Lessons.Length + " 节";
        directory.Enabled = current.Lessons.Length != 0;
    }

    private static bool IsPlaybackRunning()
    {
        Mutex guard;
        if (!Mutex.TryOpenExisting(StudyMsaa.PlaybackMutexName, out guard)) return false;
        guard.Dispose();
        return true;
    }

    private void StartPlayback()
    {
        if (runner != null || IsPlaybackRunning() || course == null || course.Identity == null) return;
        try
        {
            var process = new Process();
            process.StartInfo = new ProcessStartInfo(runnerPath, RunnerArguments(project, course.Identity))
            {
                WorkingDirectory = project,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            runnerMessage = null;
            process.OutputDataReceived += delegate(object sender, DataReceivedEventArgs args)
            {
                if (ReferenceEquals(runner, sender) && args.Data != null && args.Data.Length > 20 &&
                    Regex.IsMatch(args.Data, @"^\d{4}-\d\d-\d\d "))
                    runnerMessage = args.Data.Substring(20);
            };
            process.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs args)
            {
                if (ReferenceEquals(runner, sender) && args.Data != null) runnerMessage = args.Data;
            };
            runner = process;
            if (!process.Start()) throw new InvalidOperationException("续播器未启动。");
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            SetForegroundWindow(target);
        }
        catch (Exception error)
        {
            if (runner != null) runner.Dispose();
            runner = null;
            message = "续播启动失败。" + error.Message;
        }
    }

    private void RefreshRunner()
    {
        if (runner == null || !runner.HasExited) return;
        runner.WaitForExit();
        message = runnerMessage ?? (runner.ExitCode == 0 ? "续播结束。" : "续播已退出，请查看项目 logs 目录。");
        runner.Dispose();
        runner = null;
    }

    private void StopPlayback()
    {
        if (runner == null) return;
        if (runner.HasExited) { RefreshRunner(); return; }
        try
        {
            runner.Kill();
            runner.WaitForExit();
            runner.Dispose();
            runner = null;
            message = "已停止面板启动的续播。";
        }
        catch (InvalidOperationException) { RefreshRunner(); }
        catch (Win32Exception error) { runnerMessage = "无法停止续播。" + error.Message; }
    }

    private void OpenMilkFrog()
    {
        try { using (Process.Start(new ProcessStartInfo("msedge.exe", StudyHome) { UseShellExecute = true })) { } }
        catch (Win32Exception error) { message = "无法打开 Microsoft Edge。" + error.Message; }
    }

    protected override void ExitThreadCore()
    {
        timer.Dispose();
        if (runner != null) StopPlayback();
        if (tray != null) {
            hotkey.Dispose();
            tray.Visible = false;
            tray.ContextMenuStrip.Dispose();
            tray.Dispose();
            if (trayIcon != null) trayIcon.Dispose();
        }
        window.Dispose();
        lab.Dispose();
        base.ExitThreadCore();
    }
}
