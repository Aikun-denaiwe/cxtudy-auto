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
        Require(page.Players.Count == 2 && page.PendingPlayer == 1, "separate sibling task markers");
        Require(!page.RequiresForeground, "unrestricted card");
        tree.Insert(15, Node(3, 41, "观看时不可离开或将页面最小化"));
        Require(CourseCatalog.Parse(tree).RequiresForeground, "foreground viewing required");
        tree.RemoveAt(15);
        var clock = new List<StudyMsaa.Control> { Node(3, 41, "当前时间"), Node(3, 41, "0:14") };
        Require(CourseCatalog.Position(clock) == "0:14", "player clock");
        Require(CourseCatalog.Position(page.Players[0]) == null, "missing clock");
        tree[12] = Node(3, 34, "任务点已完成");
        Require(CourseCatalog.Parse(tree).PendingPlayer == -1, "all videos completed");
        tree[12] = Node(3, 20, "");
        tree[14] = Node(4, 43, "重播");
        Require(CourseCatalog.Parse(tree).PendingPlayer == -1, "optional video ended");
        tree[14] = Node(4, 43, "播放");
        Require(CourseCatalog.Parse(tree).PendingPlayer == 1, "optional player has not ended");
        tree[6] = Node(1, 15, "", "", "https://example.invalid/knowledge/cards?knowledgeid=89&num=0");
        var stale = CourseCatalog.Parse(tree);
        Require(stale.LoadedTab == -1 && stale.Players.Count == 0, "previous chapter iframe ignored");
        Console.WriteLine("Course catalog regression checks passed.");
    }
}
