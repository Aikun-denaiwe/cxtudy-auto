using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

internal sealed class LabQuestion
{
    internal readonly string Type, Text;
    internal readonly string[] Options;

    internal LabQuestion(string type, string text, string[] options)
    {
        Type = type; Text = text; Options = options;
    }

    internal bool Same(LabQuestion other)
    {
        return other != null && Text == other.Text && Type == other.Type && Options.SequenceEqual(other.Options);
    }

    internal int NextChange(bool[] current, int[] selected)
    {
        if (selected == null || selected.Length == 0 || current.Length != Options.Length ||
            selected.Any(i => i < 0 || i >= Options.Length) || selected.Distinct().Count() != selected.Length ||
            (Type != "multiple" && selected.Length != 1)) throw new InvalidOperationException("答案与页面选项不匹配。");
        if (Type != "multiple" && !current[selected[0]]) return selected[0];
        for (int i = 0; i < current.Length; i++)
            if (current[i] != selected.Contains(i)) {
                if (Type != "multiple") throw new InvalidOperationException("单选题显示多个选中项。");
                return i;
            }
        return -1;
    }
}

internal sealed class LabDialog
{
    internal LabQuestion Question;
    internal StudyMsaa.Control[] Choices;
    internal StudyMsaa.Control Submit;

    internal static LabDialog Parse(List<StudyMsaa.Control> nodes)
    {
        var dialogs = nodes.Where(c => c.Role == 18 && c.Name == "视频习题").ToArray();
        if (dialogs.Length != 1) return null;
        var box = nodes.Skip(nodes.IndexOf(dialogs[0]) + 1).TakeWhile(c => c.Depth > dialogs[0].Depth).ToList();
        int kind = box.FindIndex(c => c.Role == 41 && Regex.IsMatch(c.Name, @"^[（(](判断题|多选题|单选题|多项选择题|单项选择题)[)）]$"));
        if (kind < 0) return null;
        var body = box.Skip(kind + 1).ToList();
        // Image questions have no reliable textual equivalent in this adapter.
        if (body.Any(c => c.Role == 40)) return null;
        var labels = body.Where(c => c.Role == 41 && Regex.IsMatch(c.Name, @"^[A-H]\s*[:：]$")).ToArray();
        if (labels.Length < 2) return null;
        string text = String.Join(" ", body.TakeWhile(c => c != labels[0]).Where(c => c.Role == 41).Select(c => c.Name)).Trim();
        if (text.Length == 0) return null;
        string type = box[kind].Name.Contains("判断") ? "boolean" : box[kind].Name.Contains("多") ? "multiple" : "single";
        var controls = body.Where(c => c.Role == 44 || c.Role == 45).ToArray();
        if (controls.Length != labels.Length || controls.Any(c => c.Role != (type == "multiple" ? 44 : 45))) return null;
        for (int i = 0; i < labels.Length; i++) {
            int pos = body.IndexOf(controls[i]);
            if (labels[i].Name[0] != 'A' + i || pos <= body.IndexOf(labels[i]) ||
                (i + 1 < labels.Length && pos >= body.IndexOf(labels[i + 1]))) return null;
        }
        var options = controls.Select(c => c.Name.Trim()).ToArray();
        if (options.Any(String.IsNullOrEmpty) || options.Distinct().Count() != options.Length) return null;
        var submits = body.Where(c => c.Role == StudyMsaa.Button && Regex.Replace(c.Name, @"\s+", "") == "提交").ToArray();
        if (submits.Length > 1) return null;
        return new LabDialog { Question = new LabQuestion(type, text, options), Choices = controls, Submit = submits.FirstOrDefault() };
    }
}

internal enum QuizMode { Manual, Suggest, Direct }

internal sealed class LabQuizMonitor
{
    internal volatile string Status;
    internal volatile bool Finished;
    private readonly CancellationTokenSource stop = new CancellationTokenSource();
    private readonly QuizMode mode;
    private readonly List<LabQuestion> clicked = new List<LabQuestion>();
    private LabCourse pending;
    private int[] selected;
    private bool waitingForUser, submitted;
    private int attempts;
    private string letters;

    internal LabQuizMonitor(QuizMode mode)
    {
        this.mode = mode;
    }

    internal void Stop() { stop.Cancel(); }

    internal void Start(string project, IntPtr window, LabCourse chapter)
    {
        Status = "正在监视本节视频习题";
        var thread = new Thread(() => {
            try { Watch(project, window, chapter); }
            catch (OperationCanceledException) { Status = "已停止答题监视"; }
            catch (Exception error) { Status = "监视已停止：" + error.Message; }
            finally { Finished = true; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private void Watch(string project, IntPtr window, LabCourse chapter)
    {
        while (true) {
            stop.Token.ThrowIfCancellationRequested();
            if (!StudyMsaa.WindowExists(window)) { Status = "课程窗口已关闭"; return; }
            if (StudyMsaa.IsForeground(window)) {
                var page = LabCourse.Read(window);
                if (page == null || page.Id != chapter.Id || page.Title != chapter.Title) {
                    Status = "已离开本节，监视结束"; return;
                }
                Tick(page, p => Solve(project, p, stop.Token),
                    (p, action, answer) => LabCourse.Read(window, p, action, null, answer, stop.Token));
            }
            stop.Token.WaitHandle.WaitOne(700);
        }
    }

    internal void Tick(LabCourse page, Func<LabCourse, int[]> solve,
        Func<LabCourse, LabCourse.Action, int[], LabCourse> apply)
    {
        stop.Token.ThrowIfCancellationRequested();
        if (pending != null && (!page.Quiz || !pending.Question.Same(page.Question))) {
            Status = submitted ? "已点击提交，结果未确认，请看网页" : "正在监视本节视频习题";
            pending = null;
            selected = null;
            waitingForUser = submitted = false;
            attempts = 0;
        }
        if (!page.Quiz) return;
        if (page.Question == null) throw new InvalidOperationException("无法完整读取题干或选项，请查看网页。");
        if (pending == null) {
            if (clicked.Any(q => q.Same(page.Question))) {
                Status = "本题已点击提交，结果未确认，请核对网页";
                return;
            }
            pending = page;
            Status = "DeepSeek 正在回答：" + page.Question.Text;
            selected = solve(page);
            stop.Token.ThrowIfCancellationRequested();
            page.Question.NextChange(new bool[page.Question.Options.Length], selected);
            letters = String.Join("、", selected.Select(i => ((char)('A' + i)).ToString()));
            // Re-read the page on the next tick before showing or applying the answer.
            return;
        }
        if (waitingForUser) return;
        if (mode == QuizMode.Suggest) {
            Status = "建议选 " + letters + "，请在网页选择并提交";
            waitingForUser = true;
            return;
        }
        if (submitted) {
            if (++attempts > 20) throw new InvalidOperationException("已点击提交，弹窗仍在，请核对网页反馈。");
            return;
        }
        if (++attempts > page.Question.Options.Length + 3)
            throw new InvalidOperationException("选项状态未得到网页确认。");
        var action = mode == QuizMode.Direct ? LabCourse.Action.Answer : LabCourse.Action.Mark;
        var result = apply(pending, action, selected);
        if (result == null) throw new InvalidOperationException("课程页已关闭。");
        submitted = result.Submitted;
        waitingForUser = result.AnswerMatched;
        if (submitted) {
            clicked.Add(pending.Question);
            attempts = 0;
        }
        Status = submitted ? "已点击提交 " + letters + "，等待网页反馈" :
            waitingForUser ? "已勾选 " + letters + "，可修改后在网页提交" : "正在核对选项 " + letters;
    }

    private sealed class Answer { public string id { get; set; } public int[] selected { get; set; } }
    private sealed class Reply { public bool ok { get; set; } public string message { get; set; } public Answer[] answers { get; set; } }

    internal static int[] Solve(string project, LabCourse page, CancellationToken token)
    {
        var json = new JavaScriptSerializer();
        var input = json.Serialize(new { course = "实验室安全", chapter = page.Title, questions = new[] {
            new { id = "q1", type = page.Question.Type, text = page.Question.Text, options = page.Question.Options }
        }});
        var start = new ProcessStartInfo("node.exe", "course_harness.js") {
            WorkingDirectory = project, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8
        };
        token.ThrowIfCancellationRequested();
        using (var process = Process.Start(start)) {
            var output = process.StandardOutput.ReadToEndAsync();
            byte[] data = Encoding.UTF8.GetBytes(input);
            process.StandardInput.BaseStream.Write(data, 0, data.Length);
            process.StandardInput.BaseStream.Close();
            // The harness finishes its own bounded call and records any charges, even after Stop.
            if (!process.WaitForExit(170000)) {
                process.Kill();
                throw new InvalidOperationException("模型请求超时。");
            }
            token.ThrowIfCancellationRequested();
            var response = json.Deserialize<Reply>(output.GetAwaiter().GetResult());
            if (response == null || !response.ok || process.ExitCode != 0 || response.answers == null ||
                response.answers.Length != 1 || response.answers[0] == null || response.answers[0].id != "q1")
                throw new InvalidOperationException(response == null ? "未收到答案。" : response.message ?? "答案格式无效。");
            return response.answers[0].selected;
        }
    }
}
