using System;
using System.Drawing;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

internal static class DesktopPanelTest
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Main()
    {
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
        var panel = new Size(420, 230);
        Require(StudyDesktop.PanelLocation(new Rectangle(100, 80, 1100, 700), usable, panel) == new Point(762, 144),
            "position near top-right of the Study window");
        Require(StudyDesktop.PanelLocation(new Rectangle(850, 700, 1100, 500), usable, panel) == new Point(1180, 710),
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
