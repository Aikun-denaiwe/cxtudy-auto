using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// Shared desktop chrome. Form coordinates below are logical pixels at 96 dpi.
internal class NaiwaWindow : Form
{
    internal enum View { Full, Mini, Pet }
    internal static readonly Color Ink = Color.FromArgb(38, 39, 35);
    internal static readonly Color Green = Color.FromArgb(58, 100, 36);
    internal static readonly Color Yellow = Color.FromArgb(255, 217, 111);
    internal static readonly Color Paper = Color.FromArgb(253, 252, 248);
    private readonly float scale;
    private readonly Bitmap mascot;
    private readonly ToolTip tips = new ToolTip();
    private readonly Panel full = new Panel(), mini = new Panel();
    private readonly Button quick;
    private int height;
    private View view;
    private string chapter = "正在读取课程…", context = "", state = "", clock = "", hint = "";
    private Point? drag, offset;
    private Point anchor;
    private bool moved;
    protected override bool ShowWithoutActivation { get { return true; } }

    internal NaiwaWindow(int fullHeight)
    {
        using (var g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
        using (var stream = typeof(NaiwaWindow).Assembly.GetManifestResourceStream("naiwa.png"))
        using (var image = Image.FromStream(stream)) mascot = new Bitmap(image);
        AutoScaleMode = AutoScaleMode.None;
        Font = new Font("Microsoft YaHei UI", 9.5f);
        Text = "奶娃助手";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Paper;
        ForeColor = Ink;
        DoubleBuffered = TopMost = true;
        height = fullHeight;
        Controls.AddRange(new Control[] { full, mini });
        foreach (var pane in new[] { full, mini }) {
            pane.Dock = DockStyle.Fill;
            pane.Paint += PaintSurface;
            BindDrag(pane);
        }
        BindDrag(this);
        Chrome(full, "compact", "迷你", "迷你播放条", 235, 8, () => SetView(View.Mini));
        Chrome(full, "pet", "桌宠", "切换到桌宠", 284, 8, () => SetView(View.Pet));
        Chrome(full, "dismiss", "×", "关闭面板", 332, 8, Close);
        Chrome(mini, "expand", "展开", "展开面板", 284, 14, () => SetView(View.Full));
        quick = new SoftButton { BackColor = Green, ForeColor = Color.White, Enabled = false };
        Place(mini, quick, 217, 12, 64, 34);
        SetView(View.Full);
    }

    private int Px(int n) { return (int)Math.Round(n * scale); }
    private void Place(Control parent, Control child, int x, int y, int w, int h)
    {
        child.Dock = DockStyle.None;
        child.SetBounds(Px(x), Px(y), Px(w), Px(h));
        parent.Controls.Add(child);
    }
    private void Chrome(Control parent, string name, string label, string help, int x, int y, Action click)
    {
        var b = new SoftButton { Name = name, Text = label, AccessibleName = help, BackColor = Paper,
            ForeColor = Color.FromArgb(77, 87, 75), Font = new Font("Microsoft YaHei UI", name == "dismiss" ? 14f : 9f) };
        b.Click += delegate { click(); };
        tips.SetToolTip(b, help);
        Place(parent, b, x, y, 43, 30);
    }
    internal void Add(Control c, int x, int y, int w, int h)
    {
        c.AutoSize = false;
        if (c is ComboBox) ((ComboBox)c).FlatStyle = FlatStyle.Flat;
        if (c is Label) {
            ((Label)c).TextAlign = ContentAlignment.MiddleLeft;
            c.TextChanged += delegate { tips.SetToolTip(c, c.Text); };
        }
        Place(full, c, x, y, w, h);
    }
    internal void ConnectQuick(Action click) { quick.Click += delegate { click(); }; }
    internal void SetQuick(string label, bool enabled)
    {
        quick.Text = label;
        quick.Enabled = enabled;
    }
    internal void SetHeight(int value) { height = value; if (view == View.Full) SetView(view); }
    internal void SetView(View value)
    {
        view = value;
        SuspendLayout();
        full.Visible = value == View.Full;
        mini.Visible = value == View.Mini;
        ClientSize = value == View.Full ? new Size(Px(380), Px(height)) :
            value == View.Mini ? new Size(Px(330), Px(58)) : new Size(Px(166), Px(160));
        BackColor = value == View.Pet ? Color.FromArgb(242, 234, 218) : Paper;
        TransparencyKey = value == View.Pet ? BackColor : Color.Empty;
        using (var path = Rounded(new Rectangle(0, 0, Width, Height), Px(17))) Region = new Region(path);
        Cursor = value == View.Pet ? Cursors.Hand : Cursors.Default;
        ResumeLayout(true);
        Invalidate(true);
    }
    internal void Follow(Rectangle bounds)
    {
        if (drag.HasValue) return;
        var work = Screen.FromRectangle(bounds).WorkingArea;
        anchor = StudyDesktop.PanelLocation(bounds, work, Size);
        Point delta = offset ?? Point.Empty;
        Location = new Point(Math.Max(work.Left, Math.Min(work.Right - Width, anchor.X + delta.X)),
            Math.Max(work.Top, Math.Min(work.Bottom - Height, anchor.Y + delta.Y)));
    }
    private void BindDrag(Control c)
    {
        c.MouseDown += (s, e) => {
            if (e.Button != MouseButtons.Left) return;
            drag = Cursor.Position - new Size(Location);
            moved = false;
            c.Capture = true;
        };
        c.MouseMove += (s, e) => {
            if (!drag.HasValue || e.Button != MouseButtons.Left) return;
            var next = Cursor.Position - new Size(drag.Value);
            if (!moved && Math.Abs(next.X - Left) + Math.Abs(next.Y - Top) < 4) return;
            moved = true;
            Location = next;
            offset = next - new Size(anchor);
        };
        c.MouseUp += (s, e) => {
            bool expand = drag.HasValue && !moved && view == View.Pet;
            drag = null;
            c.Capture = false;
            if (expand) SetView(View.Full);
        };
        c.MouseCaptureChanged += delegate { if (!c.Capture) drag = null; };
    }

    internal void Summary(string source, string title, string status, string time, string detail)
    {
        title = String.IsNullOrWhiteSpace(title) ? "等待章节加载" : title;
        if (context == source && chapter == title && state == status && clock == time && hint == detail) return;
        context = source; chapter = title; state = status; clock = time; hint = detail;
        foreach (Control pane in new Control[] { this, full, mini })
            tips.SetToolTip(pane, chapter + Environment.NewLine + detail);
        Invalidate(true);
    }
    private static int Seconds(string s)
    {
        var parts = s.Trim().Split(':');
        if (parts.Length < 2 || parts.Length > 3) return -1;
        int total = 0;
        for (int i = 0; i < parts.Length; i++) {
            int n;
            if (!Int32.TryParse(parts[i], out n) || n < 0 || n > (i == 0 ? 9999 : 59)) return -1;
            total = total * 60 + n;
        }
        return total;
    }
    internal static double Fraction(string time)
    {
        var pair = (time ?? "").Split('/');
        if (pair.Length != 2) return -1;
        int a = Seconds(pair[0]), b = Seconds(pair[1]);
        return a >= 0 && b > 0 && a <= b ? (double)a / b : -1;
    }
    internal static GraphicsPath Rounded(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        int d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
    private void Line(Graphics g, string text, int x, int y, int width, int size, Color color, bool bold = false)
    {
        using (var f = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
        using (var b = new SolidBrush(color))
        using (var sf = new StringFormat { FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter })
            g.DrawString(text ?? "", f, b, new RectangleF(x, y, width, size + 10), sf);
    }
    private void Bar(Graphics g, int x, int y, int w)
    {
        double ratio = Fraction(clock);
        using (var track = new Pen(Color.FromArgb(224, 227, 217), 5) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        using (var fill = new Pen(Green, 5) { StartCap = LineCap.Round, EndCap = LineCap.Round }) {
            g.DrawLine(track, x, y, x + w, y);
            if (ratio > 0) g.DrawLine(fill, x, y, x + (int)(ratio * w), y);
        }
    }
    private void Portrait(Graphics g, int x, int y, int size)
    {
        g.DrawImage(mascot, new Rectangle(x, y, size, size), new Rectangle(405, 73, 490, 490), GraphicsUnit.Pixel);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (view == View.Pet) PaintSurface(this, e);
    }
    private void PaintSurface(object sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        var saved = g.Save();
        g.ScaleTransform(scale, scale);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        if (view == View.Pet) {
            g.DrawImage(mascot, 0, 19, 94, 141);
            using (var path = Rounded(new Rectangle(70, 2, 94, 30), 14)) g.FillPath(Brushes.White, path);
            Line(g, state, 79, 8, 80, 12, Ink, true);
        } else if (view == View.Mini) {
            Portrait(g, 8, 6, 44);
            Line(g, chapter, 58, 7, 154, 14, Ink, true);
            if (Fraction(clock) >= 0) Bar(g, 61, 40, 147);
            else Line(g, state, 58, 30, 158, 12, Green);
        } else {
            Portrait(g, 15, 5, 36);
            Line(g, "奶娃助手", 56, 10, 192, 17, Ink, true);
            var card = new Rectangle(14, 46, 352, 125);
            using (var path = Rounded(card, 16))
            using (var brush = new LinearGradientBrush(card, Color.FromArgb(255, 247, 219), Color.FromArgb(255, 232, 173), 30f)) {
                g.FillPath(brush, path);
                var clip = g.Save();
                g.SetClip(path);
                g.DrawImage(mascot, 208, 34, 157, 236);
                g.Restore(clip);
            }
            using (var dot = new SolidBrush(Green)) g.FillEllipse(dot, 29, 65, 8, 8);
            Line(g, state, 42, 58, 182, 14, Green, true);
            Line(g, context, 26, 88, 195, 13, Ink);
            Line(g, chapter, 25, 112, 197, 19, Ink, true);
            if (Fraction(clock) >= 0) {
                var times = clock.Split('/');
                Line(g, times[0].Trim(), 15, 181, 69, 13, Ink);
                Bar(g, 88, 191, 200);
                Line(g, times[1].Trim(), 300, 181, 68, 13, Ink);
            } else Line(g, String.IsNullOrEmpty(clock) ? "暂无视频时间" : clock, 16, 181, 346, 13, Color.DimGray);
        }
        g.Restore(saved);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { tips.Dispose(); mascot.Dispose(); }
        base.Dispose(disposing);
    }
}

internal sealed class SoftButton : Button
{
    internal SoftButton()
    {
        UseVisualStyleBackColor = false;
        BackColor = Color.FromArgb(239, 241, 233);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent.BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var color = !Enabled ? Color.FromArgb(240, 240, 237) :
            ClientRectangle.Contains(PointToClient(Cursor.Position)) ? ControlPaint.Light(BackColor, .22f) : BackColor;
        using (var path = NaiwaWindow.Rounded(ClientRectangle, Height / 3))
        using (var fill = new SolidBrush(color)) g.FillPath(fill, path);
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, Enabled ? ForeColor : Color.Gray,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -5, -5));
    }
}
