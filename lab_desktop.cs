using System;
using System.Drawing;
using System.Linq;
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

internal sealed class LabDesktop : Form
{
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out RectangleBounds rect);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);
    [StructLayout(LayoutKind.Sequential)]
    private struct RectangleBounds { public int Left, Top, Right, Bottom; }
    protected override bool ShowWithoutActivation { get { return true; } }

    private readonly Label title = new Label { AutoEllipsis = true, Dock = DockStyle.Fill };
    private readonly Label status = new Label { AutoEllipsis = true, Dock = DockStyle.Fill };
    private readonly Button play = new Button { AutoSize = true };
    private readonly Button select = new Button { AutoSize = true, Text = "打开章节" };
    private readonly ComboBox catalog = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    private IntPtr target, jobWindow;
    private LabCourse page;
    private Task<LabCourse> job;
    private bool jobIsAction, dismissed;
    private DateTime nextRead, noticeUntil;
    private string notice;
    private readonly string project;
    private readonly Button watch = new Button { AutoSize = true, Text = "开始 AI 答题" };
    private readonly QuizModePicker quizMode = new QuizModePicker();
    private readonly Label watchStatus = new Label { AutoEllipsis = true, Dock = DockStyle.Fill };
    private LabQuizMonitor monitor;

    internal LabDesktop(string project)
    {
        this.project = project;
        Text = "奶蛙桌面助手 · 实验室课程";
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Font = new Font("Microsoft YaHei UI", 10F);
        ClientSize = new Size(420, 230);
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(10),
            ColumnCount = 2, RowCount = 6 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.Controls.Add(title, 0, 0); grid.SetColumnSpan(title, 2);
        grid.Controls.Add(status, 0, 1); grid.SetColumnSpan(status, 2);
        grid.Controls.Add(catalog, 0, 2); grid.Controls.Add(select, 1, 2);
        grid.Controls.Add(play, 0, 3);
        grid.Controls.Add(quizMode, 0, 4);
        grid.Controls.Add(watch, 1, 4);
        grid.Controls.Add(watchStatus, 0, 5); grid.SetColumnSpan(watchStatus, 2);
        watchStatus.Text = "AI 答题使用已配置的 DeepSeek，按用量计费";
        Controls.Add(grid);
        play.Click += delegate { if (page != null) Request(page.Playback == "播放中" ? LabCourse.Action.Pause : LabCourse.Action.Play); };
        select.Click += delegate { Request(LabCourse.Action.Select); };
        watch.Click += delegate {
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
        };
        FormClosing += delegate(object sender, FormClosingEventArgs e) {
            if (e.CloseReason == CloseReason.UserClosing) { if (monitor != null) monitor.Stop(); e.Cancel = true; dismissed = true; Hide(); }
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

    private void Request(LabCourse.Action action)
    {
        if (page == null || page.Quiz || jobIsAction) return;
        IntPtr window = target;
        var expected = page;
        string selection = catalog.SelectedItem as string;
        if (!SetForegroundWindow(window) && !StudyMsaa.IsForeground(window)) {
            SetNotice("请切回 Edge 的课程页后重试。"); return;
        }
        // A pending poll is read-only. Its result must not replace the post-action state.
        if (job != null) job.ContinueWith(t => { var ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
        jobWindow = window;
        jobIsAction = true;
        play.Enabled = select.Enabled = false;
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
                page = job.Result;
                if (page == null) { dismissed = false; Hide(); }
                else Display();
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
        Location = StudyDesktop.PanelLocation(bounds, Screen.FromRectangle(bounds).WorkingArea, Size);
        if (!Visible) Show();
    }

    private void Display()
    {
        title.Text = page.Title ?? "实验室课程";
        status.Text = page.Quiz ? "视频习题已出现" :
            notice != null && DateTime.UtcNow < noticeUntil ? notice :
            String.Join("  ", new[] { page.Playback ?? "等待播放器",
                String.IsNullOrEmpty(page.Time) ? "" : "网页进度 " + page.Time }.Where(s => s.Length != 0));
        play.Text = page.Playback == "播放中" ? "暂停" : "播放";
        play.Enabled = !page.Quiz && page.Playback != null && page.Title != null;
        if (!catalog.Items.Cast<string>().SequenceEqual(page.Chapters)) {
            var previous = catalog.SelectedItem as string;
            catalog.Items.Clear();
            catalog.Items.AddRange(page.Chapters);
            catalog.SelectedItem = previous == null ? null : page.Chapters.FirstOrDefault(s => s == previous);
            if (catalog.SelectedIndex == -1 && page.Title != null)
                catalog.SelectedItem = page.Chapters.FirstOrDefault(s => s.EndsWith(page.Title, StringComparison.Ordinal));
        }
        select.Enabled = !page.Quiz && page.Chapters.Length != 0 && page.Title != null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && monitor != null) monitor.Stop();
        base.Dispose(disposing);
    }
}
