using System;
using System.Drawing;

internal static class DesktopPanelTest
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Main()
    {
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
}
