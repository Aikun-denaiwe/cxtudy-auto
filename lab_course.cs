using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

// Only the visible Edge renderer is used. Accessible controls stay on their creating STA.
internal sealed class LabCourse
{
    internal string Id, Title, Time, Playback;
    internal bool Quiz;
    internal LabQuestion Question;
    internal bool Submitted, AnswerMatched;
    internal string[] Chapters = new string[0];
    internal enum Action { Read, Play, Pause, Select, Answer, Mark, Submit }

    internal string Adjacent(int delta)
    {
        if (String.IsNullOrWhiteSpace(Title) || (delta != -1 && delta != 1)) return null;
        var matches = Chapters.Select((name, i) => new { name, i })
            .Where(c => Regex.Replace(c.name, @"^[（(][^()（）]+[)）]\s*", "") == Title).ToArray();
        if (matches.Length != 1) return null;
        int target = matches[0].i + delta;
        return target < 0 || target >= Chapters.Length ? null : Chapters[target];
    }

    internal bool CanSelect(LabCourse expected, string selection)
    {
        return BlockReason(expected) == null && Chapters.SequenceEqual(expected.Chapters) &&
            Chapters.Count(name => name == selection) == 1;
    }

    internal static string Identity(string url)
    {
        Uri uri;
        if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || uri.Scheme != "https" ||
            uri.Host != "sakt.nuist.edu.cn" || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
            uri.AbsolutePath != "/students/courseDetail") return null;
        var args = uri.Query.TrimStart('?').Split('&');
        var graph = args.Where(p => p.StartsWith("graphId=", StringComparison.Ordinal)).ToArray();
        var chapter = args.Where(p => p.StartsWith("id=", StringComparison.Ordinal)).ToArray();
        if (graph.Length != 1 || chapter.Length != 1 ||
            !Regex.IsMatch(graph[0], @"\AgraphId=[0-9]+\z") || !Regex.IsMatch(chapter[0], @"\Aid=[0-9]+\z")) return null;
        return graph[0].Substring(8) + "/" + chapter[0].Substring(3);
    }

    internal static string MediaClock(string elapsed, string duration)
    {
        const string pattern = @"(?<![0-9:])(?:\d+:)?\d+:\d{2}(?![0-9:])";
        return String.Join(" / ", new[] { elapsed, duration }.Select(s => Regex.Match(s ?? "", pattern).Value)
            .Where(s => s.Length > 0));
    }

    private static bool IsPlay(StudyMsaa.Control c)
    {
        return c.Role == StudyMsaa.Button && (c.Name == "播放" || c.Name == "Play");
    }

    private static bool IsPause(StudyMsaa.Control c)
    {
        return c.Role == StudyMsaa.Button && (c.Name == "暂停" || c.Name == "Pause");
    }

    internal string BlockReason(LabCourse expected)
    {
        if (Quiz) return "请先在网页完成视频习题。";
        if (expected == null || expected.Id != Id || expected.Title != Title || Title == null)
            return "章节已切换，请确认当前章节后重试。";
        return null;
    }

    internal static LabCourse Read(IntPtr window, LabCourse expected = null, Action action = Action.Read, string selection = null,
        int[] answer = null, CancellationToken cancellation = default(CancellationToken))
    {
        if (!StudyMsaa.IsLabEdge(window)) return null;
        foreach (var renderer in StudyMsaa.Renderers(window, true))
        {
            var nodes = StudyMsaa.Read(renderer, null);
            int index = nodes.FindIndex(c => c.Role == 15);
            if (index < 0) continue;
            var document = nodes[index];
            string id = Identity(document.DocumentUrl);
            if (id == null) continue;
            var content = new List<StudyMsaa.Control>();
            int nested = Int32.MaxValue;
            foreach (var node in nodes.Skip(index + 1).TakeWhile(c => c.Depth > document.Depth))
            {
                if (node.Depth <= nested) nested = Int32.MaxValue;
                if (node.Role == 15) nested = Math.Min(nested, node.Depth);
                if (node.Depth < nested) content.Add(node);
            }
            var page = new LabCourse { Id = id };
            var buttons = content.Where(c => IsPlay(c) || IsPause(c)).ToArray();
            var timeline = content.Where(c => c.Role == 51 && (c.Name == "视频时间进度条" ||
                c.Name.IndexOf("timeline", StringComparison.OrdinalIgnoreCase) >= 0)).ToArray();
            if (timeline.Length == 1) page.Time = MediaClock(timeline[0].Value, timeline[0].Description);
            var media = buttons.FirstOrDefault() ?? timeline.FirstOrDefault();
            var title = content.TakeWhile(c => c != media).LastOrDefault(c => c.Role == 41 && c.Name.Length != 0);
            page.Title = media != null && title != null ? title.Name : null;
            page.Quiz = content.Any(c => c.Name == "视频习题");
            var dialog = page.Quiz ? LabDialog.Parse(content) : null;
            if (dialog != null) page.Question = dialog.Question;
            page.Playback = buttons.Length == 1 ? (IsPlay(buttons[0]) ? "已暂停" : "播放中") : null;
            var chapters = content.Where(c => c.Role == 41 && Regex.IsMatch(c.Name, @"^[（(][^()（）]{1,16}[)）]\s*\S")).ToArray();
            page.Chapters = chapters.Select(c => c.Name).Distinct().ToArray();
            if (action == Action.Read) return page;
            if (action == Action.Answer || action == Action.Mark || action == Action.Submit) {
                if (expected == null || expected.Id != id || expected.Title != page.Title || dialog == null ||
                    !dialog.Question.Same(expected.Question)) throw new InvalidOperationException("题目已变化。");
                int indexToChange = dialog.Question.NextChange(dialog.Choices.Select(c => c.Checked).ToArray(), answer);
                if (action == Action.Mark && indexToChange < 0) { page.AnswerMatched = true; return page; }
                if (action == Action.Submit && indexToChange >= 0) throw new InvalidOperationException("网页勾选与指定答案不一致。");
                var control = indexToChange < 0 ? dialog.Submit : dialog.Choices[indexToChange];
                cancellation.ThrowIfCancellationRequested();
                if (control == null || Identity(document.Value) != id || !control.Invoke(window))
                    throw new InvalidOperationException("网页控件不可用，请核对课程页。");
                page.Submitted = indexToChange < 0;
                return page;
            }
            string blocked = page.BlockReason(expected);
            if (blocked != null) throw new InvalidOperationException(blocked);
            if (action == Action.Select && !page.CanSelect(expected, selection))
                throw new InvalidOperationException("目录已更新，请重新选择章节。");
            var matches = action == Action.Select ? chapters.Where(c => c.Name == selection).ToArray()
                : buttons.Where(c => action == Action.Play ? IsPlay(c) : IsPause(c)).ToArray();
            if (matches.Length != 1 || !StudyMsaa.IsLabEdge(window) || Identity(document.Value) != id ||
                !matches[0].Invoke(window))
                throw new InvalidOperationException("页面状态已变化，请在课程页确认后重试。");
            return page;
        }
        return null;
    }
}
