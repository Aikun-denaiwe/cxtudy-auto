using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

internal static class LabQuizCli
{
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);

    private static string Key(LabCourse p)
    {
        var json = new JavaScriptSerializer().Serialize(new { p.Id, p.Title, p.Question.Type, p.Question.Text, p.Question.Options });
        using (var hash = SHA256.Create())
            return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(json))).Replace("-", "");
    }

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        try {
            var windows = StudyMsaa.VisibleLabWindows();
            IntPtr window = windows.Count == 1 ? windows[0] : windows.FirstOrDefault(StudyMsaa.IsForeground);
            if (window == IntPtr.Zero) throw new InvalidOperationException("请在 Edge 前台打开实验室课程详情页。");
            var page = LabCourse.Read(window);
            if (page == null) throw new InvalidOperationException("请切换到实验室课程详情标签页。");
            if (args.Length == 1 && args[0] == "read") {
                var q = page.Question;
                Console.WriteLine(new JavaScriptSerializer().Serialize(new { chapter = page.Title, quiz = page.Quiz,
                    key = q == null ? null : Key(page), type = q == null ? null : q.Type,
                    text = q == null ? null : q.Text, options = q == null ? null : q.Options }));
                return 0;
            }
            if (args.Length != 3 || (args[0] != "choose" && args[0] != "submit"))
                throw new InvalidOperationException("用法：read 或 choose/submit 题目标识 A,C");
            if (page.Question == null || Key(page) != args[1]) throw new InvalidOperationException("题目已变化，请重新读取。");
            var letters = args[2].ToUpperInvariant().Split(',').Select(s => s.Trim()).ToArray();
            if (letters.Any(s => s.Length != 1)) throw new InvalidOperationException("选项格式示例：A,C");
            var selected = letters.Select(s => s[0] - 'A').ToArray();
            SetForegroundWindow(window);
            for (int i = 0; i < page.Question.Options.Length + 3; i++) {
                var result = LabCourse.Read(window, page, args[0] == "choose" ? LabCourse.Action.Mark : LabCourse.Action.Submit, null, selected);
                if (result == null) throw new InvalidOperationException("已离开课程页。");
                if (result.AnswerMatched || result.Submitted) {
                    Console.WriteLine(result.Submitted ? "已点击提交，请核对网页反馈。" : "已核对网页勾选。");
                    return 0;
                }
                Thread.Sleep(350);
            }
            throw new InvalidOperationException("网页未确认选项。");
        } catch (Exception error) { Console.Error.WriteLine(error.Message); return 2; }
    }
}
