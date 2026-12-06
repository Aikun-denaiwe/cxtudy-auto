using System;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class QuizModePicker : ComboBox
{
    private const string Manual = "自动勾选，手动提交";
    private const string Suggest = "只看建议";
    private const string Direct = "核对后直接提交（仅本次）";

    internal QuizModePicker()
    {
        Name = "quizMode";
        AccessibleName = "AI 答题方式";
        Dock = DockStyle.Fill;
        DropDownStyle = ComboBoxStyle.DropDownList;
        Items.AddRange(new object[] { Manual, Suggest, Direct });
        SelectedItem = Manual;
    }

    internal QuizMode BeginSession()
    {
        Enabled = false;
        if (SelectedItem as string == Direct) return QuizMode.Direct;
        if (SelectedItem as string == Manual) return QuizMode.Manual;
        return QuizMode.Suggest;
    }

    internal void EndSession()
    {
        if (SelectedItem as string == Direct) SelectedItem = Manual;
        Enabled = true;
    }
}

internal sealed class LabDesktop : NaiwaWindow
{
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out RectangleBounds rect);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);
    [StructLayout(LayoutKind.Sequential)]
    private struct RectangleBounds { public int Left, Top, Right, Bottom; }

    private readonly Label status = new Label { AutoEllipsis = true, Dock = DockStyle.Fill };
    private readonly Button play = new SoftButton { BackColor = Green, ForeColor = Color.White };
    private readonly Button previous = new SoftButton { Text = "上一节" };
    private readonly Button next = new SoftButton { Text = "下一节" };
    private readonly Button select = new SoftButton { Text = "打开章节" };
    private readonly ComboBox catalog = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    private IntPtr target, jobWindow;
    private LabCourse page;
    private Task<LabCourse> job;
    private bool jobIsAction, dismissed;
    private DateTime nextRead, noticeUntil;
    private string notice;
    private readonly string project;
    private readonly Button watch = new SoftButton { Text = "开始 AI 答题", BackColor = Yellow, Enabled = false };
    private readonly QuizModePicker quizMode = new QuizModePicker();
    private readonly Label watchStatus = new Label { AutoEllipsis = true, Dock = DockStyle.Fill };
    private LabQuizMonitor monitor;

    private readonly bool preview;

    internal LabDesktop(string project, bool preview = false) : base(426)
    {
        this.preview = preview;
        this.project = project;
        Text = "奶娃助手 · 实验室课程";
        Add(previous, 14, 211, 105, 35);
        Add(play, 129, 211, 122, 35);
        Add(next, 261, 211, 105, 35);
        Add(status, 16, 248, 348, 25);
        Add(catalog, 16, 279, 241, 28);
        Add(select, 264, 275, 102, 32);
        Add(new Label { Text = "答题方式" }, 15, 313, 85, 27);
        Add(quizMode, 108, 314, 255, 29);
        Add(watchStatus, 16, 342, 349, 30);
        Add(watch, 14, 375, 352, 38);
        watchStatus.Text = "AI 答题使用 DeepSeek，按用量计费";
        ConnectQuick(() => { if (page != null && play.Enabled) Request(page.Playback == "播放中" ? LabCourse.Action.Pause : LabCourse.Action.Play); });
        play.Click += delegate { if (page != null) Request(page.Playback == "播放中" ? LabCourse.Action.Pause : LabCourse.Action.Play); };
        previous.Click += delegate { Request(LabCourse.Action.Select, -1); };
        next.Click += delegate { Request(LabCourse.Action.Select, 1); };
        select.Click += delegate { Request(LabCourse.Action.Select); };
        watch.Click += delegate {
            if (preview) return;
            if (monitor != null) {
                if (monitor.Finished) return;
                monitor.Stop();
                watch.Enabled = false;
                watchStatus.Text = "已停止网页操作，正在结束监视";
                return;
            }
            if (page == null || page.Title == null || jobIsAction) return;
            if (!SetForegroundWindow(target) && !StudyMsaa.IsForeground(target)) {
                SetNotice("请切回实验室课程页后重试。"); return;
            }
            monitor = new LabQuizMonitor(quizMode.BeginSession());
            monitor.Start(this.project, target, page);
            watch.Text = "停止 AI 答题";
            Display();
        };
        if (preview) {
            StartPosition = FormStartPosition.CenterScreen;
            watchStatus.Text = "离线预览 · 播放与切章仅作演示，AI 已停用";
            ShowPage(new LabCourse { Title = "劳动的价值", Time = "12:30 / 18:24", Playback = "播放中",
                Chapters = new[] { "(4.3) 劳动的意义", "(4.4) 劳动的价值", "(4.5) 劳动精神" } });
            return;
        }
        FormClosing += delegate(object sender, FormClosingEventArgs e) {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; DismissPanel(); }
        };
    }

    private static Task<LabCourse> Run(Func<LabCourse> operation)
    {
        var result = new TaskCompletionSource<LabCourse>();
        var worker = new Thread(() => {
            try { result.SetResult(operation()); }
            catch (Exception error) { result.SetException(error); }
        }) { IsBackground = true };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        return result.Task;
    }

    private void Request(LabCourse.Action action, int direction = 0)
    {
        if (page == null || page.Quiz || jobIsAction) return;
        IntPtr window = target;
        var expected = page;
        string selection = direction == 0 ? catalog.SelectedItem as string : page.Adjacent(direction);
        if (action == LabCourse.Action.Select && (selection == null || monitor != null)) return;
        if (preview) {
            if (action == LabCourse.Action.Select) {
                page.Title = Regex.Replace(selection, @"^[（(][^()（）]+[)）]\s*", "");
                page.Time = "0:00 / 18:24";
                catalog.SelectedItem = selection;
            } else page.Playback = action == LabCourse.Action.Play ? "播放中" : "已暂停";
            Display();
            return;
        }
        if (!SetForegroundWindow(window) && !StudyMsaa.IsForeground(window)) {
            SetNotice("请切回 Edge 的课程页后重试。"); return;
        }
        // A pending poll is read-only. Its result must not replace the post-action state.
        if (job != null) job.ContinueWith(t => { var ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
        jobWindow = window;
        jobIsAction = true;
        play.Enabled = select.Enabled = previous.Enabled = next.Enabled = false;
        SetQuick(play.Text, false);
        job = Run(() => { LabCourse.Read(window, expected, action, selection); return LabCourse.Read(window); });
    }

    private void SetNotice(string text)
    {
        notice = text;
        noticeUntil = DateTime.UtcNow.AddSeconds(5);
        status.Text = text;
    }

    internal void Track()
    {
        if (monitor != null) {
            if (watch.Enabled || monitor.Finished) watchStatus.Text = monitor.Status;
            if (monitor.Finished) {
                monitor = null;
                quizMode.EndSession();
                watch.Text = "开始 AI 答题";
                watch.Enabled = true;
            }
        }
        IntPtr front = StudyMsaa.GetForegroundWindow();
        IntPtr browser = IsHandleCreated && front == Handle ? target : front;
        bool onSite = StudyMsaa.IsLabEdge(browser);
        if (!onSite || browser != target) {
            Hide();
            dismissed = false;
            page = null;
            notice = null;
            target = onSite ? browser : IntPtr.Zero;
            nextRead = DateTime.MinValue;
        }
        if (job != null && job.IsCompleted) {
            bool current = target != IntPtr.Zero && target == jobWindow;
            if (job.IsFaulted) {
                var error = job.Exception.GetBaseException();
                if (current) SetNotice(error.Message);
                if (!jobIsAction && current) { page = null; Hide(); }
            } else if (current) {
                ShowPage(job.Result);
            }
            job = null;
            jobIsAction = false;
            nextRead = DateTime.UtcNow.AddMilliseconds(current ? 650 : 0);
        }
        if (!onSite || dismissed) return;
        if (job == null && DateTime.UtcNow >= nextRead) {
            jobWindow = browser;
            job = Run(() => LabCourse.Read(browser));
        }
        RectangleBounds r;
        if (page == null || !GetWindowRect(browser, out r)) return;
        var bounds = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        Follow(bounds);
        if (!Visible) Show();
    }

    internal IntPtr CourseWindow { get { return target; } }

    internal void DismissPanel()
    {
        if (monitor != null) monitor.Stop();
        dismissed = true;
        Hide();
    }

    internal void RestorePanel()
    {
        dismissed = false;
        SetView(View.Full);
    }

    private void Display()
    {
        string activity = page.Quiz ? "视频习题" : page.Playback ?? "等待播放器";
        Summary(preview ? "劳动理论教育 · 预览" : "实验室课程", page.Title,
            monitor == null ? activity : "AI 监视中", page.Time, watchStatus.Text);
        status.Text = page.Quiz ? "视频习题已出现" :
            notice != null && DateTime.UtcNow < noticeUntil ? notice :
            page.Chapters.Length == 0 ? "展开网页目录后可切换章节" : "课程目录  ·  " + page.Chapters.Length + " 节";
        play.Text = page.Playback == "播放中" ? "暂停" : "播放";
        play.Enabled = !page.Quiz && page.Playback != null && page.Title != null;
        if (!catalog.Items.Cast<string>().SequenceEqual(page.Chapters)) {
            var priorChoice = catalog.SelectedItem as string;
            catalog.Items.Clear();
            catalog.Items.AddRange(page.Chapters);
            catalog.SelectedItem = priorChoice == null ? null : page.Chapters.FirstOrDefault(s => s == priorChoice);
        }
        if (catalog.SelectedIndex == -1 && page.Title != null)
            catalog.SelectedItem = page.Chapters.FirstOrDefault(s =>
                Regex.Replace(s, @"^[（(][^()（）]+[)）]\s*", "") == page.Title);
        bool canNavigate = !page.Quiz && monitor == null && page.Title != null;
        select.Enabled = canNavigate && page.Chapters.Length != 0;
        previous.Enabled = canNavigate && page.Adjacent(-1) != null;
        next.Enabled = canNavigate && page.Adjacent(1) != null;
        if (monitor == null) watch.Enabled = !preview && page.Title != null;
        SetQuick(play.Text, play.Enabled);
    }

    internal void ShowPage(LabCourse snapshot)
    {
        if (page != null && snapshot != null && (page.Id != snapshot.Id || page.Title != snapshot.Title)) {
            catalog.SelectedIndex = -1;
            if (monitor == null && quizMode.SelectedIndex == 2) quizMode.EndSession();
        }
        page = snapshot;
        if (page == null) { dismissed = false; Hide(); }
        else Display();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && monitor != null) monitor.Stop();
        base.Dispose(disposing);
    }
}
