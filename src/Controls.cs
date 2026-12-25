// Hand-drawn dark controls: buttons, check boxes, links, progress line, status dot, port menu and message box.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class Theme
{
    public static readonly Color Back = Color.FromArgb(25, 25, 27), Raised = Color.FromArgb(38, 38, 41), Edge = Color.FromArgb(62, 62, 67), Line = Color.FromArgb(46, 46, 50),
        Text = Color.FromArgb(236, 236, 238), Soft = Color.FromArgb(160, 160, 167), Off = Color.FromArgb(98, 98, 104),
        Accent = Color.FromArgb(205, 32, 54), Red = Color.FromArgb(255, 116, 122), Green = Color.FromArgb(88, 196, 126), Amber = Color.FromArgb(232, 172, 72);
    public static float Scale = 1;
    public static int S(float v) { return (int)Math.Round(v * Scale); }
    static readonly string family = Pick("Segoe UI", "Open Sans"), semi = Pick("Segoe UI Semibold", null);
    static string Pick(string a, string b)
    {
        foreach (string n in new string[] { a, b })
            if (n != null) try { using (FontFamily f = new FontFamily(n)) return n; } catch (ArgumentException) { }
        return b == null ? null : FontFamily.GenericSansSerif.Name;
    }
    public static Font Regular(float px) { return new Font(family, px * Scale, FontStyle.Regular, GraphicsUnit.Pixel); }
    public static Font Bold(float px) { return semi != null ? new Font(semi, px * Scale, FontStyle.Regular, GraphicsUnit.Pixel) : new Font(family, px * Scale, FontStyle.Bold, GraphicsUnit.Pixel); }
    public static GraphicsPath Round(RectangleF r, float d)
    {
        GraphicsPath p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
    public static Color Mix(Color a, Color b, float t) { return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string id);
    public static void DarkTitle(Form f)
    {
        int on = 1;
        try { if (DwmSetWindowAttribute(f.Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(f.Handle, 19, ref on, 4); } catch (Exception) { }
    }
    public static void DarkScroll(Control c) { try { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch (Exception) { } }
}

// Button with an optional second line saying what it does.
class FlatButton : Button
{
    bool hover, down;
    public bool Primary;
    public string Hint;
    public Font HintFont;
    public FlatButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand; BackColor = Theme.Back;
    }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { hover = down = false; Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Theme.Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Color fill = Primary ? Theme.Accent : Theme.Raised, edge = Primary ? Theme.Accent : Theme.Edge, text = Primary ? Color.White : Theme.Text, hint = Primary ? Color.FromArgb(255, 214, 218) : Theme.Soft;
        if (hover) fill = Theme.Mix(fill, Color.White, Primary ? 0.10f : 0.06f);
        if (down) fill = Theme.Mix(Primary ? Theme.Accent : Theme.Raised, Color.Black, 0.18f);
        if (hover && Primary) edge = fill;
        if (!Enabled) { fill = Color.FromArgb(31, 31, 34); edge = Theme.Line; text = hint = Theme.Off; }
        RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (GraphicsPath p = Theme.Round(r, Theme.S(8)))
        using (SolidBrush b = new SolidBrush(fill))
        using (Pen pen = new Pen(Focused && Enabled && ShowFocusCues ? Theme.Text : edge)) { g.FillPath(b, p); g.DrawPath(pen, p); }
        if (Hint == null)
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        else
        {
            const TextFormatFlags f = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
            int x = Theme.S(12);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(x, Theme.S(8), Width - x - Theme.S(6), Theme.S(20)), text, f);
            TextRenderer.DrawText(g, Hint, HintFont, new Rectangle(x, Theme.S(28), Width - x - Theme.S(6), Theme.S(18)), hint, f);
        }
    }
}

// Check box with a title and a line saying what the option does.
class OptionBox : CheckBox
{
    bool hover;
    public string Hint;
    public Font HintFont;
    public OptionBox()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Cursor = Cursors.Hand; BackColor = Theme.Back; AutoSize = false;
    }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Theme.Back); g.SmoothingMode = SmoothingMode.AntiAlias;
        int d = Theme.S(18);
        Color fill = Checked ? Enabled ? Theme.Accent : Theme.Off : Theme.Raised, edge = Checked ? fill : Enabled ? Theme.Off : Theme.Line;
        if (hover && Enabled) { if (Checked) fill = edge = Theme.Mix(fill, Color.White, 0.10f); else edge = Theme.Soft; }
        if (Focused && ShowFocusCues) edge = Theme.Text;
        using (GraphicsPath p = Theme.Round(new RectangleF(0.5f, Theme.S(3) + 0.5f, d - 1, d - 1), Theme.S(6)))
        using (SolidBrush b = new SolidBrush(fill))
        using (Pen pen = new Pen(edge)) { g.FillPath(b, p); g.DrawPath(pen, p); }
        if (Checked)
            using (Pen pen = new Pen(Enabled ? Color.White : Theme.Back, 2f * Theme.Scale))
                g.DrawLines(pen, new PointF[] { new PointF(d * 0.25f, Theme.S(3) + d * 0.52f), new PointF(d * 0.43f, Theme.S(3) + d * 0.70f), new PointF(d * 0.76f, Theme.S(3) + d * 0.31f) });
        const TextFormatFlags f = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
        int x = d + Theme.S(12);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, Width - x, Theme.S(22)), Theme.Text, f);
        TextRenderer.DrawText(g, Hint, HintFont, new Rectangle(x, Theme.S(21), Width - x, Theme.S(20)), Theme.Soft, f);
    }
}

class TextLink : Button
{
    bool hover;
    public TextLink()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Cursor = Cursors.Hand; BackColor = Theme.Back;
    }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Theme.Back);
        Color c = !Enabled ? Theme.Off : hover || Focused && ShowFocusCues ? Theme.Text : Theme.Soft;
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, c, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
    }
}

// Shows the current COM port; a click lists the ports that exist right now.
class PortButton : Button
{
    class Colors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Theme.Raised; } }
        public override Color ImageMarginGradientBegin { get { return Theme.Raised; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.Raised; } }
        public override Color ImageMarginGradientEnd { get { return Theme.Raised; } }
        public override Color MenuBorder { get { return Theme.Edge; } }
        public override Color MenuItemBorder { get { return Theme.Edge; } }
        public override Color MenuItemSelected { get { return Theme.Edge; } }
    }
    readonly ContextMenuStrip menu = new ContextMenuStrip();
    public string Port = "";
    public Func<string[]> List;
    public PortButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Cursor = Cursors.Hand; BackColor = Theme.Back;
        menu.Renderer = new ToolStripProfessionalRenderer(new Colors()); menu.ShowImageMargin = false; menu.BackColor = Theme.Raised;
    }
    public void Pick(string p) { Port = p; Invalidate(); }
    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        menu.Items.Clear(); menu.Font = Font;
        string[] all = List();
        foreach (string s in all)
        {
            string p = s;
            ToolStripItem i = menu.Items.Add(p, null, delegate { Pick(p); });
            i.ForeColor = p == Port ? Theme.Red : Theme.Text;
        }
        if (all.Length == 0) { ToolStripItem i = menu.Items.Add("No COM port found"); i.ForeColor = Theme.Soft; }
        menu.Show(this, new Point(0, Height + Theme.S(2)));
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Theme.Back); g.SmoothingMode = SmoothingMode.AntiAlias;
        using (GraphicsPath p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Theme.S(8)))
        using (SolidBrush b = new SolidBrush(Enabled ? Theme.Raised : Color.FromArgb(31, 31, 34)))
        using (Pen pen = new Pen(Focused && ShowFocusCues ? Theme.Text : Theme.Edge)) { g.FillPath(b, p); g.DrawPath(pen, p); }
        TextRenderer.DrawText(g, Port == "" ? "Port" : Port, Font, new Rectangle(Theme.S(10), 0, Width - Theme.S(30), Height), Enabled ? Theme.Text : Theme.Off,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        float x = Width - Theme.S(16), y = Height / 2f, d = Theme.S(4);
        using (Pen pen = new Pen(Enabled ? Theme.Soft : Theme.Off, 1.5f * Theme.Scale)) g.DrawLines(pen, new PointF[] { new PointF(x - d, y - d / 2), new PointF(x, y + d / 2), new PointF(x + d, y - d / 2) });
    }
}

class ThinBar : Control
{
    int val; bool run; float pos;
    readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer();
    public ThinBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        tick.Interval = 30; tick.Tick += delegate { pos = (pos + 0.012f) % 1.3f; Invalidate(); };
    }
    public void Set(int percent) { val = Math.Max(0, Math.Min(100, percent)); run = false; tick.Stop(); Invalidate(); }
    public void Busy() { if (run) return; run = true; pos = 0; tick.Start(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Theme.Line);
        using (SolidBrush b = new SolidBrush(Theme.Accent))
            if (run) e.Graphics.FillRectangle(b, (pos - 0.3f) * Width, 0, 0.3f * Width, Height);
            else e.Graphics.FillRectangle(b, 0, 0, Width * val / 100f, Height);
    }
}

class Rule : Control
{
    public Rule() { SetStyle(ControlStyles.Selectable, false); BackColor = Theme.Line; }
}

class StatusDot : Control
{
    public StatusDot() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Theme.Back);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (SolidBrush b = new SolidBrush(ForeColor)) e.Graphics.FillEllipse(b, 0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
    }
}

class PictureLogo : Control
{
    readonly Image img;
    public PictureLogo(Image i) { img = i; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Theme.Back);
        e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        e.Graphics.DrawImage(img, new Rectangle(0, 0, Width, Height));
    }
}

// Message box in the same style as the main window. Cancel has the focus when there is a choice.
// A warning has a box to tick before its button works.
class Box : Form
{
    Box(string title, string body, string ok, bool cancel, bool warning)
    {
        Text = "VAG M73 Cluster Tool"; AutoScaleMode = AutoScaleMode.None; BackColor = Theme.Back; ForeColor = Theme.Text;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false; ShowIcon = false; StartPosition = FormStartPosition.CenterParent;
        int pad = Theme.S(24), w = Theme.S(440), y = pad;
        if (warning)
        {
            Label a = new Label(); a.Text = "WARNING"; a.Font = Theme.Bold(12); a.ForeColor = Theme.Amber; a.SetBounds(pad, y, w - 2 * pad, Theme.S(20));
            Controls.Add(a); y += Theme.S(24);
        }
        foreach (string t in new string[] { title, body })
        {
            if (string.IsNullOrEmpty(t)) continue;
            Label l = new Label();
            l.UseMnemonic = false; l.Text = t; l.Font = t == title ? Theme.Bold(16) : Theme.Regular(13.5f); l.ForeColor = t == title ? Theme.Text : Theme.Soft;
            int h = TextRenderer.MeasureText(t, l.Font, new Size(w - 2 * pad - Theme.S(8), 10000), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height + Theme.S(4);
            l.SetBounds(pad, y, w - 2 * pad, h);
            Controls.Add(l);
            y += h + Theme.S(8);
        }
        OptionBox agree = null;
        if (warning)
        {
            agree = new OptionBox(); agree.Text = "I have read this and accept the risk"; agree.Hint = ""; agree.Font = agree.HintFont = Theme.Regular(13.5f);
            agree.SetBounds(pad, y + Theme.S(4), w - 2 * pad, Theme.S(26)); Controls.Add(agree); y += Theme.S(34);
        }
        y += Theme.S(12);
        FlatButton b = Add(ok, DialogResult.OK, w - pad, y, true);
        AcceptButton = b; ActiveControl = b;
        if (cancel) { FlatButton c = Add("Cancel", DialogResult.Cancel, b.Left - Theme.S(10), y, false); CancelButton = c; AcceptButton = null; ActiveControl = c; }
        else CancelButton = b;
        if (warning) { b.Enabled = false; agree.CheckedChanged += delegate { b.Enabled = agree.Checked; }; }
        ClientSize = new Size(w, y + Theme.S(32) + pad);
    }
    FlatButton Add(string t, DialogResult r, int right, int y, bool primary)
    {
        FlatButton b = new FlatButton();
        b.Text = t; b.Font = Theme.Regular(13.5f); b.Primary = primary; b.DialogResult = r;
        int w = Math.Max(Theme.S(88), TextRenderer.MeasureText(t, b.Font).Width + Theme.S(28));
        b.SetBounds(right - w, y, w, Theme.S(32));
        Controls.Add(b);
        return b;
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.DarkTitle(this); }

    public static void Info(IWin32Window owner, string title, string body) { using (Box b = new Box(title, body, "OK", false, false)) b.ShowDialog(owner); }
    public static bool Ask(IWin32Window owner, string title, string body, string ok) { using (Box b = new Box(title, body, ok, true, false)) return b.ShowDialog(owner) == DialogResult.OK; }
    public static bool Warn(IWin32Window owner, string title, string body, string ok) { using (Box b = new Box(title, body, ok, true, true)) return b.ShowDialog(owner) == DialogResult.OK; }
}
