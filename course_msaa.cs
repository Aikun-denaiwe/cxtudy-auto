using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Accessibility;

public static class StudyMsaa
{
    public const int ListItem = 0x22;
    public const int Group = 0x14;
    public const int Button = 0x2b;
    internal const string PlaybackMutexName = @"Local\CxstudyVideoMsaa";

    private const uint ClientObject = 0xfffffffc;
    private const int Unavailable = 0x1;
    private const int Invisible = 0x8000;
    private const int NodeLimit = 40000;

    [DllImport("user32.dll")]
    internal static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll", EntryPoint = "IsWindow")]
    internal static extern bool WindowExists(IntPtr window);

    private delegate bool WindowCallback(IntPtr window, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(WindowCallback callback, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr parent, WindowCallback callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder text, int size);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, StringBuilder text, int size);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);

    [DllImport("kernel32.dll")]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref int length);

    [DllImport("oleacc.dll")]
    private static extern int AccessibleObjectFromWindow(
        IntPtr window, uint objectId, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IAccessible root);

    [DllImport("oleacc.dll")]
    private static extern int AccessibleChildren(IAccessible element, int start, int count,
        [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] object[] children, out int taken);

    public sealed class Control
    {
        public readonly string Name;
        public readonly int Role;
        public readonly int Depth;
        public readonly string DocumentUrl;
        public readonly string Action;
        private readonly IAccessible element;
        private readonly object child;

        internal Control(string name, int role, string action, IAccessible element, object child, int depth, string documentUrl)
        {
            Name = name;
            Role = role;
            Depth = depth;
            DocumentUrl = documentUrl;
            Action = action;
            this.element = element;
            this.child = child;
        }

        public bool Invoke(IntPtr window, bool allowBackground = false)
        {
            if (!allowBackground && !IsForeground(window)) return false;
            element.accDoDefaultAction(child);
            return true;
        }

        internal string Value { get { return element.get_accValue(child); } }
        internal bool Checked { get { return (Convert.ToInt32(element.get_accState(child)) & 16) != 0; } }
        internal string Description { get { return element.get_accDescription(child); } }
    }

    public static bool IsForeground(IntPtr window)
    {
        return window != IntPtr.Zero && GetForegroundWindow() == window;
    }

    public static IntPtr FindStudyWindow()
    {
        var windows = FindStudyWindows();
        if (windows.Count != 1)
            throw new InvalidOperationException(String.Format("找到 {0} 个学习通客户端窗口，需要恰好一个。", windows.Count));
        return windows[0];
    }

    internal static IntPtr TryFindStudyWindow()
    {
        var windows = FindStudyWindows();
        return windows.Count == 1 ? windows[0] : IntPtr.Zero;
    }

    private static List<IntPtr> FindStudyWindows()
    {
        var windows = new List<IntPtr>();
        var text = new StringBuilder(32);
        EnumWindows((window, data) => {
            if (GetWindowText(window, text, text.Capacity) == 0 || text.ToString() != "学习通") return true;
            int pid;
            GetWindowThreadProcessId(window, out pid);
            var process = OpenProcess(0x1000, false, pid);
            if (process != IntPtr.Zero)
            {
                try
                {
                    var path = new StringBuilder(1024);
                    int length = path.Capacity;
                    if (QueryFullProcessImageName(process, 0, path, ref length) &&
                        Path.GetFileName(path.ToString()).Equals("cxstudy.exe", StringComparison.OrdinalIgnoreCase))
                        windows.Add(window);
                }
                finally { CloseHandle(process); }
            }
            return true;
        }, IntPtr.Zero);
        return windows;
    }

    public static List<Control> ReadVideo(IntPtr window, string[] names)
    {
        // A navigation can disconnect a Chromium accessibility object mid-read.
        // Retry the whole snapshot so a partial tree never describes the new page.
        for (int attempt = 1; ; attempt++)
        {
            try { return ReadVideoOnce(window, names); }
            catch (InvalidCastException) { if (attempt >= 3) throw; }
            catch (COMException) { if (attempt >= 3) throw; }
            System.Threading.Thread.Sleep(400);
        }
    }

    private static List<Control> ReadVideoOnce(IntPtr window, string[] names)
    {
        var controls = Read(window, names);
        if (controls.Any(c => c.Name == "章节详情")) return controls;

        foreach (var renderer in Renderers(window, false))
        {
            var candidate = Read(renderer, names);
            if (candidate.Any(c => c.Name == "章节详情")) return candidate;
        }
        return controls;
    }

    internal static List<IntPtr> Renderers(IntPtr window, bool visibleOnly)
    {
        var renderers = new List<IntPtr>();
        var className = new StringBuilder(64);
        EnumChildWindows(window, (child, data) => {
            if (GetClassName(child, className, className.Capacity) > 0 &&
                className.ToString() == "Chrome_RenderWidgetHostHWND" &&
                (!visibleOnly || IsWindowVisible(child))) renderers.Add(child);
            return true;
        }, IntPtr.Zero);
        return renderers;
    }

    internal static bool IsLabEdge(IntPtr window)
    {
        var text = new StringBuilder(256);
        if (GetWindowText(window, text, text.Capacity) == 0 ||
            !text.ToString().StartsWith("南京信息工程大学实验室安全准入与教育平台", StringComparison.Ordinal)) return false;
        int pid;
        GetWindowThreadProcessId(window, out pid);
        var process = OpenProcess(0x1000, false, pid);
        if (process == IntPtr.Zero) return false;
        try
        {
            int length = 1024;
            var path = new StringBuilder(length);
            return QueryFullProcessImageName(process, 0, path, ref length) &&
                String.Equals(Path.GetFileName(path.ToString()), "msedge.exe", StringComparison.OrdinalIgnoreCase);
        }
        finally { CloseHandle(process); }
    }

    internal static List<IntPtr> VisibleLabWindows()
    {
        var windows = new List<IntPtr>();
        EnumWindows((window, unused) => {
            if (IsWindowVisible(window) && IsLabEdge(window)) windows.Add(window);
            return true;
        }, IntPtr.Zero);
        return windows;
    }

    public static List<Control> Read(IntPtr window, string[] names)
    {
        var interfaceId = new Guid("618736e0-3c3d-11cf-810c-00aa00389b71");
        IAccessible root;
        Marshal.ThrowExceptionForHR(AccessibleObjectFromWindow(window, ClientObject, ref interfaceId, out root));
        if (root == null) throw new InvalidOperationException("Course accessibility tree is unavailable.");

        var targets = names == null ? null : new HashSet<string>(names, StringComparer.Ordinal);
        var result = new List<Control>();
        int visited = 0;
        ReadNode(root, 0, targets, result, ref visited, 0);
        return result;
    }

    private static void ReadNode(IAccessible element, int child, HashSet<string> names,
        List<Control> result, ref int visited, int depth)
    {
        if (++visited > NodeLimit) throw new InvalidOperationException("Course accessibility tree exceeded its size limit.");
        try
        {
            string name = (element.get_accName(child) ?? "").Trim();
            if (names == null || names.Contains(name))
            {
                object state = element.get_accState(child);
                object role = element.get_accRole(child);
                if (state is int && role is int && ((int)state & (Unavailable | Invisible)) == 0)
                {
                    string action;
                    try { action = element.get_accDefaultAction(child) ?? ""; }
                    catch (COMException) { action = ""; }
                    string documentUrl = null;
                    if (names == null && (int)role == 0xf)
                    {
                        try { documentUrl = element.get_accValue(child); }
                        catch (COMException) { }
                    }
                    result.Add(new Control(name, (int)role, action, element, child, depth, documentUrl));
                }
            }
        }
        catch (COMException) { /* Some nodes expose children but no accessible properties. */ }
        catch (InvalidCastException) { /* An updating renderer can return an incomplete property. */ }

        if (child != 0) return;
        int count;
        try { count = element.accChildCount; }
        catch (COMException) { return; }
        if (count == 0) return;
        if (count < 0 || count > NodeLimit) throw new InvalidOperationException("Invalid course accessibility child count.");

        var children = new object[count];
        int taken;
        if (AccessibleChildren(element, 0, count, children, out taken) < 0) return;
        for (int i = 0; i < taken; i++)
        {
            var nested = children[i] as IAccessible;
            if (nested != null) ReadNode(nested, 0, names, result, ref visited, depth + 1);
            else if (children[i] is int && (int)children[i] > 0)
                ReadNode(element, (int)children[i], names, result, ref visited, depth + 1);
        }
    }

    public sealed class VideoPage
    {
        public readonly bool Located;
        public readonly bool Done;
        public readonly bool Playing;
        public readonly Control[] Play;
        public readonly Control[] Next;

        internal VideoPage(bool located, bool done, bool playing, Control[] play, Control[] next)
        {
            Located = located;
            Done = done;
            Playing = playing;
            Play = play;
            Next = next;
        }
    }

    public static VideoPage ReadPage(IntPtr window, string title, string next)
    {
        var controls = ReadVideo(window, new[] { title, next, "章节详情", "视频", "任务点已完成", "任务点未完成", "播放", "播放视频", "暂停" });
        bool located = controls.Any(c => c.Name == "章节详情") &&
            controls.Count(c => c.Role == ListItem && c.Name == "视频") == 1 &&
            controls.Count(c => c.Role == ListItem && c.Name == title) == 1;
        var buttons = controls.Where(c => c.Role == Button && (c.Action == "按" || c.Action == "Press")).ToArray();
        var markers = controls.Where(c => c.Name == "任务点已完成" || c.Name == "任务点未完成").ToArray();
        if (located && markers.Length > 1) throw new InvalidOperationException("检测到多个任务点，请用整课模式核对。");
        return new VideoPage(located,
            located && markers.Length == 1 && markers[0].Name == "任务点已完成",
            located && buttons.Count(c => c.Name == "暂停") == 1,
            buttons.Where(c => c.Name == "播放" || c.Name == "播放视频").ToArray(),
            controls.Where(c => c.Role == Group && next.Length != 0 && c.Name == next &&
                (c.Action == "点击" || c.Action == "Click")).ToArray());
    }
}
