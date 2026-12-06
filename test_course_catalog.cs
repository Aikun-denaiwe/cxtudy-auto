using System;
using System.Collections.Generic;
using System.Linq;

internal static class CourseCatalogTest
{
    static StudyMsaa.Control Node(int depth, int role, string name, string action = "", string url = null)
    {
        return new StudyMsaa.Control(name, role, action, null, null, depth, url);
    }

    static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    static void Main()
    {
        var tree = new List<StudyMsaa.Control> {
            Node(0, 15, "", "", "https://example.invalid/mycourse/studentstudy?courseId=5&clazzid=8&chapterId=90"),
            Node(1, 20, "章节详情"), Node(1, 34, "课程自定义标题"),
            Node(1, 33, ""), Node(2, 34, "讲解"), Node(2, 34, "章节测验"),
            Node(1, 15, "", "", "https://example.invalid/knowledge/cards?knowledgeid=90&num=0"),
            Node(2, 20, ""), Node(3, 34, "任务点已完成"), Node(3, 16, "视频播放器"), Node(4, 43, "播放"),
            Node(2, 20, ""), Node(3, 34, "任务点未完成"), Node(3, 16, "视频播放器"), Node(4, 43, "播放"),
            Node(1, 41, "目录"), Node(1, 42, "搜索"), Node(1, 33, ""),
            Node(2, 34, ""), Node(3, 20, "课程自定义标题", "点击"), Node(4, 41, "7.2.1"), Node(4, 41, "课程自定义标题"),
            Node(2, 34, ""), Node(3, 20, "另一个章节", "Click"), Node(4, 41, "8.1"), Node(4, 41, "另一个章节")
        };
        var page = CourseCatalog.Parse(tree);
        Require(page.Lessons.Select(x => x.Number).SequenceEqual(new[] { "7.2.1", "8.1" }), "directory order");
        Require(page.Course == "5/8" && page.Chapter == "90" && page.LoadedTab == 0 && page.Tabs.Count == 2, "page identity");
        Require(page.PageIdentity == "5/8/90", "desktop launch identity includes course, class and chapter");
        Require(page.Players.Count == 2 && page.PendingPlayer == 1, "separate sibling task markers");
        Require(!page.RequiresForeground, "unrestricted card");
        tree.Insert(15, Node(3, 41, "观看时不可离开或将页面最小化"));
        Require(CourseCatalog.Parse(tree).RequiresForeground, "foreground viewing required");
        tree.RemoveAt(15);
        tree.Insert(15, Node(3, 43, "提交答案"));
        Require(CourseCatalog.Parse(tree).HasVideoQuestion, "video question needs manual action");
        tree.RemoveAt(15);
        Require(!CourseCatalog.Parse(tree).HasVideoQuestion, "ordinary video has no question prompt");
        var clock = new List<StudyMsaa.Control> { Node(3, 41, "当前时间"), Node(3, 41, "0:14") };
        Require(CourseCatalog.Position(clock) == "0:14", "player clock");
        Require(CourseCatalog.Position(page.Players[0]) == null, "missing clock");
        CheckResumeAndPlayback(page, clock);
        tree[12] = Node(3, 34, "任务点已完成");
        Require(CourseCatalog.Parse(tree).PendingPlayer == -1, "all videos completed");
        tree[12] = Node(3, 20, "");
        tree[14] = Node(4, 43, "重播");
        Require(CourseCatalog.Parse(tree).PendingPlayer == -1, "optional video ended");
        tree[12] = Node(3, 34, "任务点未完成");
        tree.Insert(13, Node(3, 34, "任务点已完成"));
        try { CourseCatalog.Parse(tree); throw new Exception("conflicting task markers allowed a replay to count as complete"); }
        catch (InvalidOperationException ex) { Require(ex.Message.Contains("任务点"), "explain the conflict"); }
        tree.RemoveAt(13);
        Require(CourseCatalog.Parse(tree).PendingPlayer == 1, "unfinished marker overrides replay");
        tree[12] = Node(3, 20, "");
        tree[14] = Node(4, 43, "播放");
        Require(CourseCatalog.Parse(tree).PendingPlayer == 1, "optional player has not ended");
        tree[6] = Node(1, 15, "", "", "https://example.invalid/knowledge/cards?knowledgeid=89&num=0");
        var stale = CourseCatalog.Parse(tree);
        Require(stale.LoadedTab == -1 && stale.Players.Count == 0, "previous chapter iframe ignored");
        Console.WriteLine("Course catalog regression checks passed.");
    }

    private static void CheckResumeAndPlayback(CourseCatalog page, List<StudyMsaa.Control> clock)
    {
        page.Title = "另一个章节";
        Require(page.GetStartIndex(false) == 0, "whole-course mode starts at first chapter");
        Require(page.GetStartIndex(true) == 1, "resume starts at current chapter");
        page.Lessons.Add(new CourseCatalog.Lesson { Number = "9.1", Title = page.Title });
        try
        {
            page.GetStartIndex(true);
            throw new Exception("resume accepted an ambiguous chapter");
        }
        catch (InvalidOperationException) { }
        page.Lessons.RemoveAt(2);

        Require(CourseCatalog.Duration(clock) == null, "missing duration is not inferred");
        clock.AddRange(new[] { Node(3, 41, "时长"), Node(3, 41, "7:07") });
        Require(CourseCatalog.Duration(clock) == "7:07", "player duration");

        var watch = new ForegroundPlaybackWatch();
        Require(watch.Observe("0:14", true, TimeSpan.Zero) == ForegroundPlaybackWatch.Action.None, "first time is a baseline");
        Require(watch.Observe("0:14", true, TimeSpan.FromSeconds(29)) == ForegroundPlaybackWatch.Action.None, "buffering gets time to recover");
        Require(watch.Observe("0:14", true, TimeSpan.FromSeconds(30)) == ForegroundPlaybackWatch.Action.PauseToResume, "confirmed stall requests one recovery");
        watch.Observe("0:14", false, TimeSpan.FromSeconds(40));
        Require(watch.Observe("0:14", true, TimeSpan.FromSeconds(41)) == ForegroundPlaybackWatch.Action.None, "restarted playback gets a fresh observation window");
        Require(watch.Observe("0:14", true, TimeSpan.FromSeconds(71)) == ForegroundPlaybackWatch.Action.Stop, "persistent stall stops without another click");
        Require(watch.Observe("0:15", true, TimeSpan.FromSeconds(72)) == ForegroundPlaybackWatch.Action.None, "real progress resets recovery");
        Require(watch.Observe(null, true, TimeSpan.FromSeconds(140)) == ForegroundPlaybackWatch.Action.None, "missing progress cannot prove a stall");
        Require(watch.Observe("0:15", true, TimeSpan.FromSeconds(141)) == ForegroundPlaybackWatch.Action.None, "no immediate recovery after unavailable progress");
        Require(watch.Observe("0:15", true, TimeSpan.FromSeconds(171)) == ForegroundPlaybackWatch.Action.PauseToResume, "advancing playback allows a later recovery");
    }
}
