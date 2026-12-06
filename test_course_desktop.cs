using System;
using System.Drawing;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

internal static class DesktopPanelTest
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    [STAThread]
    private static void Main()
    {
        string name = @"Local\NaiwaTest-" + Guid.NewGuid().ToString("N");
        using (var primary = new PanelWake(name))
        using (var duplicate = new PanelWake(name)) {
            Require(primary.IsPrimary && !duplicate.IsPrimary, "one panel per session");
            Require(primary.Consume() && !primary.Consume(), "duplicate wakes exactly once");
        }
        using (var restarted = new PanelWake(name))
            Require(restarted.IsPrimary && !restarted.Consume(), "fresh launch after exit");
        bool toggled = false;
        using (var shortcut = new PanelHotkey(delegate { toggled = true; }))
        using (var conflict = new PanelHotkey(delegate { })) {
            Require(!conflict.Registered, "an occupied shortcut must not replace the owner");
            if (shortcut.Registered) {
                SendMessage(shortcut.Handle, 0x0312, new IntPtr(1), IntPtr.Zero);
                Require(toggled, "registered hotkey dispatches toggle");
            }
        }
        using (var test = new StudyDesktop(".", false)) {
            var panel = test.Panel;
            panel.Opacity = 0;
            panel.SetView(NaiwaWindow.View.Pet);
            test.RestorePanel();
            Require(panel.Visible && panel.Width > panel.Height, "restore full panel without a course");
            Require(!panel.Controls.OfType<System.Windows.Forms.Panel>().SelectMany(p => p.Controls.OfType<System.Windows.Forms.Button>())
                .Single(b => b.Text == "从当前章续播").Enabled, "idle panel cannot start playback");
            ((System.Windows.Forms.Button)panel.Controls.Find("dismiss", true).Single()).PerformClick();
            Require(!panel.Visible && !panel.IsDisposed, "close hides panel");
            test.TogglePanel();
            Require(panel.Visible, "hotkey restores after close");
            test.TogglePanel();
            Require(!panel.Visible, "hotkey hides visible panel");
            test.ExitThread();
        }
        using (var test = new StudyDesktop(".", false)) {
            test.Panel.Opacity = 0;
            test.RestorePanel();
            bool exited = false;
            test.ThreadExit += delegate { exited = true; };
            SendMessage(test.Panel.Handle, 0x0010, IntPtr.Zero, IntPtr.Zero);
            Require(exited, "system close must stop polling a disposed form");
        }
        using (var demo = new LabDesktop(".", true)) {
            demo.Location = new Point(-20000, -20000);
            demo.Opacity = 0;
            demo.Show();
            var buttons = demo.Controls.OfType<System.Windows.Forms.Panel>().SelectMany(p => p.Controls.OfType<System.Windows.Forms.Button>()).ToList();
            Require(!buttons.Single(b => b.Text == "开始 AI 答题").Enabled, "preview never starts a model");
            var toggle = buttons.Single(b => b.Visible && b.Text == "暂停");
            toggle.PerformClick();
            Require(toggle.Text == "播放", "preview pauses without a browser");
            buttons.Single(b => b.Text == "下一节").PerformClick();
            Require(!buttons.Single(b => b.Text == "下一节").Enabled, "preview reaches end of catalog");
            demo.Close();
            Require(demo.IsDisposed, "preview exits on close");
        }
        using (var lab = new LabDesktop(".")) {
            Require(lab.Controls.Find("compact", true).Length == 1, "mini player must be reachable");
            Require(NaiwaWindow.Fraction("12:30 / 18:24") > .67 && NaiwaWindow.Fraction("12:30 / 18:24") < .69, "media fraction");
            Require(NaiwaWindow.Fraction("1:00:00 / 2:00:00") == .5, "hour clock");
            foreach (var bad in new[] { null, "0:00 / 0:00", "9:00", "1:66 / 3:40", "9:00 / 1:00" })
                Require(NaiwaWindow.Fraction(bad) < 0, "invalid progress must be absent");
            var expanded = lab.Size;
            lab.SetView(NaiwaWindow.View.Mini);
            Require(lab.Height < expanded.Height / 2, "mini is compact");
            lab.SetView(NaiwaWindow.View.Pet);
            Require(lab.Width < expanded.Width, "pet fits beside course");
            lab.SetView(NaiwaWindow.View.Full);
            Require(lab.Size == expanded, "restore full window");
            var sample = new LabCourse { Id = "12/34", Title = "劳动的价值", Time = "12:30 / 18:24",
                Playback = "播放中", Chapters = new[] { "(4.3) 劳动的意义", "(4.4) 劳动的价值", "(4.5) 劳动精神" } };
            Require(sample.Adjacent(-1) == sample.Chapters[0] && sample.Adjacent(1) == sample.Chapters[2], "navigate relative to current chapter");
            var reordered = new LabCourse { Id = sample.Id, Title = sample.Title, Chapters = sample.Chapters.Reverse().ToArray() };
            Require(!reordered.CanSelect(sample, sample.Chapters[0]), "do not follow an outdated directory");
            Require(sample.CanSelect(sample, sample.Chapters[2]), "allow a unique target in an unchanged directory");
            lab.ShowPage(sample);
            lab.StartPosition = System.Windows.Forms.FormStartPosition.Manual;
            lab.Location = new Point(-20000, -20000);
            lab.Opacity = 0;
            lab.Show();
            foreach (NaiwaWindow.View mode in Enum.GetValues(typeof(NaiwaWindow.View))) {
                lab.SetView(mode);
                lab.PerformLayout();
                using (var image = new Bitmap(lab.Width, lab.Height)) {
                    lab.DrawToBitmap(image, lab.ClientRectangle);
                    var output = Environment.GetEnvironmentVariable("CXTUDY_PREVIEW_DIR");
                    if (!String.IsNullOrEmpty(output)) {
                        if (mode == NaiwaWindow.View.Pet) image.MakeTransparent(lab.TransparencyKey);
                        image.Save(Path.Combine(output, mode + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                    }
                    Require(image.GetPixel(0, 0) != image.GetPixel(image.Width / 3, image.Height / 2) ||
                        mode != NaiwaWindow.View.Pet, "mascot visible");
                }
            }
            lab.SetView(NaiwaWindow.View.Full);
            lab.Hide();
            sample.Chapters[2] = "(4.5) 劳动的价值";
            Require(sample.Adjacent(1) == null, "ambiguous chapter blocks navigation");
            var modes = lab.Controls.Find("quizMode", true).SingleOrDefault() as System.Windows.Forms.ComboBox;
            Require(modes != null && modes.Items.Count == 3 && modes.Text == "自动勾选，手动提交",
                "offer three quiz modes and default to manual submission");
            var picker = (QuizModePicker)modes;
            Require(picker.BeginSession() == QuizMode.Manual && !picker.Enabled, "lock manual mode while running");
            picker.EndSession();
            picker.SelectedItem = "核对后直接提交（仅本次）";
            Require(picker.BeginSession() == QuizMode.Direct && !picker.Enabled, "explicit direct submission");
            picker.EndSession();
            Require(picker.Enabled && picker.Text == "自动勾选，手动提交", "direct submission expires when monitoring ends");
            picker.SelectedItem = "只看建议";
            Require(picker.BeginSession() == QuizMode.Suggest, "honor suggestions only");
            picker.EndSession();
            Require(picker.Enabled && picker.Text == "只看建议", "keep the read-only preference");
        }
        TestSubmissionModes();
        TestVideoQuestion();
        string url = "https://sakt.nuist.edu.cn/students/courseDetail?graphId=12&id=34";
        Require(LabCourse.Identity(url) == "12/34", "identify a lab course");
        Require(LabCourse.Identity(url.Replace(".edu.cn/", ".edu.cn.example/")) == null, "reject unrelated origin");
        Require(LabCourse.Identity(url.Replace("courseDetail", "myCourse")) == null, "ignore course list");
        Require(LabCourse.Identity(url + "&id=56") == null, "reject ambiguous chapter");
        Require(LabCourse.MediaClock("已播放时间：0:30", "总时间：3:30") == "0:30 / 3:30", "read actual Edge timeline");
        Require(LabCourse.MediaClock("", "") == "", "avoid invented times");
        var first = new LabCourse { Id = "12/34", Title = "第一节" };
        var quiz = new LabCourse { Id = first.Id, Title = first.Title, Quiz = true };
        var changed = new LabCourse { Id = first.Id, Title = "第二节" };
        Require(first.BlockReason(first) == null, "allow the chapter shown in the panel");
        Require(quiz.BlockReason(first) != null, "leave a video question open for the student");
        Require(changed.BlockReason(first) != null, "detect a chapter switch even if the URL stays the same");
        var checkbox = new LabQuestion("multiple", "选择两项", new[] { "甲", "乙", "丙" });
        Require(checkbox.NextChange(new[] { false, true, false }, new[] { 0, 2 }) == 0, "select missing choice");
        Require(checkbox.NextChange(new[] { true, true, true }, new[] { 0, 2 }) == 1, "clear extra choice");
        Require(checkbox.NextChange(new[] { true, false, true }, new[] { 0, 2 }) == -1, "submit only verified choices");
        Require(!checkbox.Same(new LabQuestion("multiple", "选择两项", new[] { "乙", "甲", "丙" })), "detect reordered choices");
        var radio = new LabQuestion("boolean", "判断题干", new[] { "正确", "错误" });
        Require(radio.NextChange(new[] { true, false }, new[] { 1 }) == 1, "switch radios by selecting the desired option");
        try { radio.NextChange(new[] { false, false }, new[] { 0, 1 }); throw new Exception("invalid radio answer accepted"); }
        catch (InvalidOperationException) { }
        Require(StudyDesktop.ShouldShow(true, true, false), "show beside foreground Study window");
        Require(StudyDesktop.ShouldShow(true, false, true), "keep panel open while user clicks it");
        Require(!StudyDesktop.ShouldShow(true, false, false), "hide over unrelated windows");
        Require(!StudyDesktop.ShouldShow(false, true, false), "hide when Study is minimized or closed");

        var usable = new Rectangle(0, 0, 1600, 940);
        var size = new Size(420, 230);
        Require(StudyDesktop.PanelLocation(new Rectangle(100, 80, 1100, 700), usable, size) == new Point(762, 144),
            "position near top-right of the Study window");
        Require(StudyDesktop.PanelLocation(new Rectangle(850, 700, 1100, 500), usable, size) == new Point(1180, 710),
            "keep panel in the monitor working area");
        Require(StudyDesktop.RunnerArguments(@"E:\study ai\cxtudy-auto", "1/2/3") ==
            "\"E:\\study ai\\cxtudy-auto\" --all --from-current --expected-page 1/2/3", "launch only the page shown in the panel");
        try
        {
            StudyDesktop.RunnerArguments(@"E:\study ai\cxtudy-auto", "1/2/3 --background");
            throw new Exception("a page identity must not add command line options");
        }
        catch (InvalidOperationException) { }
        Console.WriteLine("Desktop panel regression checks passed.");
    }

    private static void TestSubmissionModes()
    {
        var first = new LabCourse { Quiz = true, Question = new LabQuestion("single", "第一题", new[] { "甲", "乙" }) };
        var next = new LabCourse { Quiz = true, Question = new LabQuestion("single", "第二题", new[] { "甲", "乙" }) };
        foreach (var mode in new[] { QuizMode.Suggest, QuizMode.Manual, QuizMode.Direct }) {
            int calls = 0;
            var actions = new List<LabCourse.Action>();
            var monitor = new LabQuizMonitor(mode);
            Func<LabCourse, int[]> solve = p => { calls++; return new[] { 1 }; };
            Func<LabCourse, LabCourse.Action, int[], LabCourse> apply = (p, action, answer) => {
                Require(p == first && answer.SequenceEqual(new[] { 1 }), "apply the current answer only");
                actions.Add(action);
                return new LabCourse {
                    AnswerMatched = actions.Count == 2 && action == LabCourse.Action.Mark,
                    Submitted = actions.Count == 2 && action == LabCourse.Action.Answer
                };
            };
            for (int i = 0; i < 8; i++) monitor.Tick(first, solve, apply);
            Require(calls == 1 && monitor.Status.Contains("B"), "show one suggestion per question");
            if (mode == QuizMode.Suggest) Require(actions.Count == 0, "suggestions must never touch controls");
            if (mode == QuizMode.Manual) Require(actions.SequenceEqual(new[] { LabCourse.Action.Mark, LabCourse.Action.Mark }),
                "stop marking after confirmation so user edits survive");
            if (mode == QuizMode.Direct) Require(actions.SequenceEqual(new[] { LabCourse.Action.Answer, LabCourse.Action.Answer }),
                "do not repeat submission while the dialog stays open");
            if (mode == QuizMode.Direct) {
                monitor.Tick(new LabCourse(), solve, apply);
                monitor.Tick(first, solve, apply);
                Require(calls == 1 && actions.Count == 2, "a disappearing dialog must not resubmit or incur another charge");
                Require(monitor.Status.Contains("未确认"), "a click is not a receipt");
            }
            monitor.Tick(next, solve, apply);
            Require(calls == 2, "process the next question in the same mode");
            monitor.Stop();
            try { monitor.Tick(next, solve, apply); throw new Exception("cancelled monitor continued"); }
            catch (OperationCanceledException) { }
        }
    }

    private static StudyMsaa.Control Node(int role, string name, int depth)
    {
        return new StudyMsaa.Control(name, role, "", null, null, depth, null);
    }

    private static void TestVideoQuestion()
    {
        var nodes = new List<StudyMsaa.Control> {
            Node(18, "视频习题", 2), Node(41, "(判断题)", 7), Node(41, "应遵守操作规程。", 7),
            Node(41, "A:", 7), Node(45, "正确", 8), Node(41, "正确", 8),
            Node(41, "B:", 7), Node(45, "错误", 8), Node(43, "提 交", 7),
            Node(43, "提交", 2)
        };
        var parsed = LabDialog.Parse(nodes);
        Require(parsed != null && parsed.Submit == nodes[8] && parsed.Question.Type == "boolean" &&
            parsed.Question.Text == "应遵守操作规程。" && parsed.Question.Options.SequenceEqual(new[] { "正确", "错误" }),
            "parse the observed video question within its own modal");
        nodes.Insert(3, Node(40, "图片", 8));
        Require(LabDialog.Parse(nodes) == null, "image questions require manual review");

        string dir = Path.Combine(Path.GetTempPath(), "cx-quiz-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string bridge = Path.Combine(dir, "course_harness.js");
        try {
            File.WriteAllText(bridge, "const q=JSON.parse(require('fs').readFileSync(0,'utf8')).questions[0];" +
                "console.log(JSON.stringify({ok:q.text==='应遵守操作规程。',answers:[{id:q.id,selected:[0]}]}));");
            var page = new LabCourse { Title = "测试", Question = parsed.Question };
            Require(LabQuizMonitor.Solve(dir, page, CancellationToken.None).SequenceEqual(new[] { 0 }), "bridge round trip");
        } finally { File.Delete(bridge); Directory.Delete(dir); }
    }
}
