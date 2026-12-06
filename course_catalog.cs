using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

// One accessibility snapshot, scoped to the active chapter document.
internal sealed class CourseCatalog
{
    internal sealed class Lesson
    {
        public string Number, Title;
        public StudyMsaa.Control Link;
    }

    internal readonly List<Lesson> Lessons = new List<Lesson>();
    internal readonly List<StudyMsaa.Control> Tabs = new List<StudyMsaa.Control>();
    internal readonly List<List<StudyMsaa.Control>> Players = new List<List<StudyMsaa.Control>>();
    internal string Course, Chapter, Title;
    internal int LoadedTab = -1;
    internal int PendingPlayer = -1;
    internal bool RequiresForeground;
    internal bool HasVideoQuestion;
    internal int VideoFrames;
    internal string PageIdentity { get { return Course + "/" + Chapter; } }
    private const int Document = 0xf, List = 0x21, Text = 0x29;

    private static int End(IList<StudyMsaa.Control> nodes, int at)
    {
        int i = at + 1;
        while (i < nodes.Count && nodes[i].Depth > nodes[at].Depth) i++;
        return i;
    }

    private static Dictionary<string,string> Query(StudyMsaa.Control c, string page)
    {
        Uri uri;
        if (c.Role != Document || !Uri.TryCreate(c.DocumentUrl, UriKind.Absolute, out uri) ||
            !uri.AbsolutePath.EndsWith(page, StringComparison.OrdinalIgnoreCase)) return null;
        var values = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (string part in uri.Query.TrimStart('?').Split('&'))
        {
            var pair = part.Split(new[] { '=' }, 2);
            if (pair.Length == 2) values[pair[0]] = pair[1];
        }
        return values;
    }

    internal static CourseCatalog Parse(List<StudyMsaa.Control> tree)
    {
        int doc = tree.FindIndex(c => Query(c, "/studentstudy") != null);
        if (doc < 0) throw new InvalidOperationException("请在客户端打开当前课程的章节详情页。");
        var nodes = tree.GetRange(doc, End(tree, doc) - doc);
        var ids = Query(nodes[0], "/studentstudy");
        if (!new[] { "courseid", "clazzid", "chapterid" }.All(k => ids.ContainsKey(k) && ids[k].Length > 0))
            throw new InvalidOperationException("无法核对当前课程和章节。");
        var page = new CourseCatalog { Course = ids["courseid"] + "/" + ids["clazzid"], Chapter = ids["chapterid"] };
        int detail = nodes.FindIndex(c => c.Name == "章节详情");
        int heading = detail < 0 ? -1 : nodes.FindIndex(detail, c => c.Role == StudyMsaa.ListItem && c.Name.Length > 0);
        int tabList = heading < 0 ? -1 : nodes.FindIndex(End(nodes, heading), c => c.Role == List);
        int directory = nodes.FindIndex(c => c.Name == "目录" && c.Role == Text);
        int search = directory < 0 ? -1 : nodes.FindIndex(directory, c => c.Name == "搜索" && c.Role == 0x2a);
        int catalog = search < 0 ? -1 : nodes.FindIndex(search, c => c.Role == List);
        if (tabList < 0 || catalog < 0 || tabList >= directory)
            throw new InvalidOperationException("未识别章节标签或右侧目录，请展开目录并清空目录搜索。");
        page.Title = nodes[heading].Name;
        page.Tabs.AddRange(nodes.GetRange(tabList + 1, End(nodes, tabList) - tabList - 1)
            .Where(c => c.Role == StudyMsaa.ListItem && c.Depth == nodes[tabList].Depth + 1));
        if (page.Tabs.Count == 0) throw new InvalidOperationException("章节标签尚未加载。");
        for (int i = catalog + 1, end = End(nodes, catalog); i < end; i++)
        {
            var link = nodes[i];
            if (link.Role != StudyMsaa.Group || link.Name.Length == 0 ||
                !(link.Action == "点击" || link.Action.Equals("Click", StringComparison.OrdinalIgnoreCase))) continue;
            var labels = nodes.GetRange(i + 1, End(nodes, i) - i - 1).Where(c => c.Role == Text).Select(c => c.Name).ToList();
            if (labels.Count < 2 || !labels.Contains(link.Name) || !Regex.IsMatch(labels[0], @"^\d+(\.\d+)*$")) continue;
            page.Lessons.Add(new Lesson { Number = labels[0], Title = link.Name, Link = link });
        }
        if (page.Lessons.Count == 0 || page.Lessons.GroupBy(x => x.Number).Any(g => g.Count() > 1))
            throw new InvalidOperationException("目录为空或章节编号重复，请核对课程目录。");

        for (int i = End(nodes, tabList); i < directory; i++)
        {
            var card = Query(nodes[i], "/knowledge/cards");
            if (card == null || !card.ContainsKey("knowledgeid") || card["knowledgeid"] != page.Chapter ||
                !card.ContainsKey("num")) continue;
            int index;
            if (!Int32.TryParse(card["num"], out index) || index < 0 || index >= page.Tabs.Count) continue;
            if (page.LoadedTab >= 0) throw new InvalidOperationException("存在多个活动内容页。");
            page.LoadedTab = index;
            page.ReadPlayers(nodes.GetRange(i, End(nodes, i) - i));
        }
        return page;
    }

    internal int GetStartIndex(bool fromCurrent)
    {
        if (!fromCurrent) return 0;

        int index = Lessons.FindIndex(lesson => lesson.Title == Title);
        if (index < 0 || Lessons.FindIndex(index + 1, lesson => lesson.Title == Title) >= 0)
            throw new InvalidOperationException("无法唯一核对当前章节。请核对课程目录，或使用从第一节开始的模式。");
        return index;
    }

    private void ReadPlayers(List<StudyMsaa.Control> card)
    {
        VideoFrames = card.Count(c => Query(c, "/video/index.html") != null);
        RequiresForeground = card.Any(c => c.Role == Text && (c.Name.Contains("不可离开") ||
            c.Name.Contains("不可切屏") || c.Name.Contains("禁止切屏") || c.Name.Contains("不能离开") ||
            c.Name.Contains("保持前台")));
        HasVideoQuestion = card.Any(c => c.Role == StudyMsaa.Button && c.Name == "提交答案") ||
            card.Any(c => c.Role == Text && (c.Name == "视频弹题" || c.Name == "随堂测验"));
        var roots = Enumerable.Range(0, card.Count).Where(i => card[i].Name == "视频播放器" && card[i].Role != Text).ToList();
        for (int p = 0; p < roots.Count; p++)
        {
            int root = roots[p], end = End(card, root);
            var player = card.GetRange(root, end - root);
            Players.Add(player);
            // Use only a task marker belonging to this player, never a sibling video.
            int parent = root;
            string marker = null;
            while (parent > 0)
            {
                int child = parent--;
                while (parent >= 0 && card[parent].Depth >= card[child].Depth) parent--;
                if (parent < 0) break;
                int scopeEnd = End(card, parent);
                if (roots.Any(i => i != root && i >= parent && i < scopeEnd)) break;
                var markers = card.GetRange(parent, scopeEnd - parent)
                    .Where(c => c.Role == StudyMsaa.ListItem && (c.Name == "任务点已完成" || c.Name == "任务点未完成")).ToList();
                if (markers.Count > 1)
                    throw new InvalidOperationException("同一播放器存在多个任务点标记，请刷新页面后核对。");
                if (markers.Count == 1) { marker = markers[0].Name; break; }
            }
            bool ended = marker == "任务点已完成" || (marker == null && Ended(player));
            if (!ended && PendingPlayer < 0) PendingPlayer = p;
        }
    }

    internal static string Position(List<StudyMsaa.Control> player)
    {
        return ReadPlayerTime(player, "当前时间");
    }

    internal static string Duration(List<StudyMsaa.Control> player)
    {
        return ReadPlayerTime(player, "时长");
    }

    private static string ReadPlayerTime(List<StudyMsaa.Control> player, string label)
    {
        var text = player.Where(c => c.Role == Text).Select(c => c.Name);
        string value = text.SkipWhile(s => s != label).Skip(1).FirstOrDefault();
        return value != null && Regex.IsMatch(value, @"^\d+(:\d{2}){1,2}$") ? value : null;
    }

    private static bool Ended(List<StudyMsaa.Control> player)
    {
        if (player.Any(c => c.Role == StudyMsaa.Button && (c.Name == "重播" || c.Name == "重新播放"))) return true;
        var text = player.Where(c => c.Role == Text).Select(c => c.Name).ToList();
        int now = text.IndexOf("当前时间"), duration = text.IndexOf("时长");
        return now >= 0 && duration > now && duration + 1 < text.Count &&
            Regex.IsMatch(text[now + 1], @"^\d+(:\d{2}){1,2}$") &&
            text[now + 1].Any(c => c >= '1' && c <= '9') && text[now + 1] == text[duration + 1];
    }
}

internal sealed class ForegroundPlaybackWatch
{
    internal static readonly TimeSpan NoProgressTimeout = TimeSpan.FromSeconds(30);
    internal enum Action { None, PauseToResume, Stop }

    private string lastPosition;
    private TimeSpan unchangedSince;
    private bool sampling;
    private bool attemptedRecovery;

    internal Action Observe(string position, bool playing, TimeSpan elapsed)
    {
        if (!playing || position == null)
        {
            sampling = false;
            return Action.None;
        }
        if (position != lastPosition)
        {
            lastPosition = position;
            attemptedRecovery = false;
            sampling = false;
        }
        if (!sampling)
        {
            unchangedSince = elapsed;
            sampling = true;
        }
        if (elapsed - unchangedSince < NoProgressTimeout) return Action.None;
        if (attemptedRecovery) return Action.Stop;

        attemptedRecovery = true;
        unchangedSince = elapsed;
        return Action.PauseToResume;
    }
}
