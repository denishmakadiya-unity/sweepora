using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace CDriveCleaner
{
    // Colours, fonts and DPI scale. Change the look of the app here.
    public static class Theme
    {
        public static Color NeelDeep, NavActive, NavHover, Neel, NeelHover, NeelTint, Paper, Side, Used, Edge, Tick, Free, Line, Hover, Ink, Muted, Danger;
        public static readonly Color OnDark = C(0xC5CBF2), Genda = C(0xF5A614);        // Genda always means: space your selection would free
        public static bool Dark;
        public static void Colours(bool dark)
        {
            Dark = dark; NeelDeep = C(0x232B73);
            if (dark)
            {
                Side = C(0x1A2054); NavActive = C(0x333D96); NavHover = C(0x262E70); Neel = C(0x4F60E0); NeelHover = C(0x4152CC); NeelTint = C(0x262D59); Paper = C(0x13162A); Used = C(0x7E8BF2);
                Edge = C(0x4B5382); Tick = C(0x8088B0); Free = C(0x2D3354); Line = C(0x262B47); Hover = C(0x1B1F39); Ink = C(0xECEEF9); Muted = C(0xA8AFCD); Danger = C(0xC84338);
            }
            else
            {
                Side = NeelDeep; NavActive = C(0x36409A); NavHover = C(0x2D3686); Neel = C(0x3646C4); NeelHover = C(0x2B39A8); NeelTint = C(0xE9ECFB); Paper = Color.White; Used = NeelDeep;
                Edge = C(0xB2BBDA); Tick = C(0x7D85A8); Free = C(0xDCE2F2); Line = C(0xE4E8F3); Hover = C(0xF5F7FD); Ink = C(0x1A1F3D); Muted = C(0x5B6282); Danger = C(0xB3362B);
            }
        }
        static Theme() { Colours(false); }
        public static void Choose() { Colours(Prefs.Look == 2 || Prefs.Look == 0 && Prefs.WindowsIsDark()); }

        // Windows draws these controls, so they are told the colours.
        public static void Field(Control c)
        {
            c.BackColor = Paper; c.ForeColor = Ink;
            var n = c as NumericUpDown; if (n != null) n.BorderStyle = BorderStyle.FixedSingle; Scroll(c);
        }
        public static void Scroll(Control c) { if (Dark && Environment.OSVersion.Platform == PlatformID.Win32NT) c.HandleCreated += (s, e) => { try { Native.SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch (Exception) { } }; }
        public static void TitleBar(Form f) { if (Environment.OSVersion.Platform == PlatformID.Win32NT) f.HandleCreated += (s, e) => { try { int on = Dark ? 1 : 0; Native.DwmSetWindowAttribute(f.Handle, 20, ref on, 4); } catch (Exception) { } }; }
        public static float K = 1f;
        public static Font Big, Title, Strong, Value, Body, Small;

        static Color C(int rgb) { return Color.FromArgb(rgb >> 16, (rgb >> 8) & 255, rgb & 255); }
        public static int S(float px) { return (int)Math.Round(px * K); }

        public static void Init()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Init(g.DpiX / 96f);
        }
        public static void Init(float k)
        {
            K = k;
            Big = F("Segoe UI Semibold", 25); Title = F("Segoe UI Semibold", 16); Strong = F("Segoe UI Semibold", 14);
            Value = F("Segoe UI Semibold", 15); Body = F("Segoe UI", 13.5f); Small = F("Segoe UI", 12.5f);
        }
        static Font F(string n, float px) { return new Font(n, px * K, GraphicsUnit.Pixel); }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath(); float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }

        public static void Text(Graphics g, string s, Font f, Color c, Rectangle r, TextFormatFlags extra)
        {
            TextRenderer.DrawText(g, s, f, r, c, TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | extra);
        }
        public static int Width(string s, Font f) { return TextRenderer.MeasureText(s, f, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width; }
    }

    public class FlatButton : Button
    {
        public bool Primary, Destructive; bool hot, down;
        public FlatButton(string text, bool primary, EventHandler click)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Theme.Strong; Primary = primary; Margin = new Padding(Theme.S(10), 0, 0, 0); Text = text; Fit();
            if (click != null) Click += click;
        }
        void Fit() { Size = new Size(Theme.Width(Text, Theme.Strong) + Theme.S(32), Theme.S(38)); }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Fit(); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Parent == null ? Theme.Paper : Parent.BackColor); g.SmoothingMode = SmoothingMode.AntiAlias;
            Color fill = Primary ? (Destructive ? Theme.Danger : hot || down ? Theme.NeelHover : Theme.Neel) : hot ? Theme.NeelTint : Theme.Paper;
            if (!Enabled) fill = Primary ? Theme.Free : Theme.Paper;
            var r = new RectangleF(1.5f, 1.5f, Width - 4, Height - 4);
            using (var p = Theme.Round(r, Theme.S(6)))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                if (!Primary) using (var pen = new Pen(Theme.Edge)) g.DrawPath(pen, p);
            }
            if (Focused && ShowFocusCues)
                using (var p = Theme.Round(new RectangleF(4.5f, 4.5f, Width - 10, Height - 10), Theme.S(4)))
                using (var pen = new Pen(Primary ? Color.White : Theme.Neel, 1.5f)) g.DrawPath(pen, p);
            Theme.Text(g, Text, Theme.Strong, !Enabled ? Theme.Muted : Primary ? Color.White : Theme.Ink, ClientRectangle, TextFormatFlags.HorizontalCenter);
        }
    }

    public enum Glyph { Health, Space, Junk, Projects, Files, Downloads, Copies, Folders, Apps, Startup, Updates, Memory, Heat, Tools, Settings, Help, About }

    public class NavItem : Button
    {
        readonly Glyph glyph; bool active, hot; string sub = ""; public bool Compact;   // Compact: one line, for Help and About
        public NavItem(string text, Glyph g, EventHandler click)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Text = text; glyph = g; Click += click;
        }
        public string Sub { get { return sub; } set { sub = value; AccessibleDescription = value; Invalidate(); } }
        public bool Active { get { return active; } set { active = value; Invalidate(); } }
        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.Side); g.SmoothingMode = SmoothingMode.AntiAlias;
            if (active || hot)
                using (var p = Theme.Round(new RectangleF(0, 0, Width - 1, Height - 1), Theme.S(6)))
                using (var b = new SolidBrush(active ? Theme.NavActive : Theme.NavHover)) g.FillPath(b, p);
            if (Focused && ShowFocusCues)
                using (var p = Theme.Round(new RectangleF(2, 2, Width - 5, Height - 5), Theme.S(5)))
                using (var pen = new Pen(Color.White, 1.5f)) g.DrawPath(pen, p);
            if (Compact) { DrawGlyph(g, Theme.S(7), (Height - Theme.S(16)) / 2f, Theme.S(16) / 24f); Theme.Text(g, Text, Theme.Small, Color.White, new Rectangle(Theme.S(26), 0, Width - Theme.S(26), Height), TextFormatFlags.Left | TextFormatFlags.NoPadding); return; }
            DrawGlyph(g, Theme.S(14), (Height - Theme.S(22)) / 2f, Theme.S(22) / 24f); int off = (Height - Theme.S(40)) / 2;
            int x = Theme.S(50), w = Width - x - Theme.S(6);
            Theme.Text(g, Text, Theme.Strong, Color.White, new Rectangle(x, off + Theme.S(1), w, Theme.S(21)), TextFormatFlags.Left);
            Theme.Text(g, sub, Theme.Small, Theme.OnDark, new Rectangle(x, off + Theme.S(19), w, Theme.S(20)), TextFormatFlags.Left);
        }
        void DrawGlyph(Graphics g, float x, float y, float k)
        {
            var st = g.Save(); g.TranslateTransform(x, y); g.ScaleTransform(k, k);
            using (var pen = new Pen(Color.White, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                Action<float[]> L = a => { var pts = new PointF[a.Length / 2]; for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(a[2 * i], a[2 * i + 1]); g.DrawLines(pen, pts); };
                switch (glyph)
                {
                    case Glyph.Junk: L(new[] { 15.5f, 3, 11, 12 }); L(new[] { 6.5f, 12, 15.5f, 12, 18.5f, 20.5f, 3.5f, 20.5f, 6.5f, 12 }); L(new[] { 9, 17, 8.5f, 20.5f }); L(new[] { 13, 17, 13.5f, 20.5f }); break;
                    case Glyph.Files: L(new[] { 14, 3, 6, 3, 6, 21, 19, 21, 19, 8, 14, 3, 14, 8, 19, 8f }); break;
                    case Glyph.Projects: L(new[] { 8, 6, 2.5f, 12, 8, 18f }); L(new[] { 16, 6, 21.5f, 12, 16, 18f }); L(new[] { 13.5f, 4.5f, 10.5f, 19.5f }); break;
                    case Glyph.Settings: g.DrawEllipse(pen, 8.5f, 8.5f, 7, 7); g.DrawEllipse(pen, 5, 5, 14, 14); for (int i = 0; i < 8; i++) { double a = i * Math.PI / 4; float cx = (float)Math.Cos(a), cy = (float)Math.Sin(a); L(new[] { 12 + 7 * cx, 12 + 7 * cy, 12 + 9.8f * cx, 12 + 9.8f * cy }); } break;
                    case Glyph.Help: g.DrawEllipse(pen, 3, 3, 18, 18); g.DrawArc(pen, 9, 7, 6, 6, 180, 230); L(new[] { 12, 13.4f, 12, 14.2f }); L(new[] { 12, 17.2f, 12, 17.3f }); break;
                    case Glyph.About: g.DrawEllipse(pen, 3, 3, 18, 18); L(new[] { 12, 11, 12, 17f }); L(new[] { 12, 7.2f, 12, 7.3f }); break;
                    case Glyph.Health: L(new[] { 2, 13, 7, 13, 10, 5, 14, 19, 17, 11, 18, 13, 22, 13f }); break;
                    case Glyph.Startup: g.DrawArc(pen, 4, 5, 16, 16, -55, 290); L(new[] { 12, 2.5f, 12, 11 }); break;
                    case Glyph.Downloads: L(new[] { 3, 19.5f, 3, 5, 9.5f, 5, 12, 8, 21, 8, 21, 19.5f, 3, 19.5f }); L(new[] { 12, 10.5f, 12, 16.5f }); L(new[] { 9.5f, 14, 12, 16.5f, 14.5f, 14 }); break;
                    case Glyph.Space: g.DrawEllipse(pen, 3.5f, 3.5f, 17, 17); L(new[] { 12, 3.5f, 12, 12, 19, 16.5f }); break;
                    case Glyph.Heat: L(new[] { 9.5f, 14, 9.5f, 5.5f }); L(new[] { 14.5f, 14, 14.5f, 5.5f }); g.DrawArc(pen, 9.5f, 3, 5, 5, 180, 180); g.DrawArc(pen, 7.5f, 13, 9, 9, -56, 292); L(new[] { 12, 10, 12, 17.5f }); break;
                    case Glyph.Updates: L(new[] { 12, 3, 12, 15f }); L(new[] { 7, 10, 12, 15, 17, 10f }); L(new[] { 4, 17, 4, 21, 20, 21, 20, 17f }); break;
                    case Glyph.Tools: foreach (var i in new[] { new[] { 6f, 15 }, new[] { 12f, 8 }, new[] { 18f, 16 } }) { L(new[] { 3, i[0], 21, i[0] }); using (var b = new SolidBrush(Theme.Side)) g.FillEllipse(b, i[1] - 2.6f, i[0] - 2.6f, 5.2f, 5.2f); g.DrawEllipse(pen, i[1] - 2.6f, i[0] - 2.6f, 5.2f, 5.2f); } break;
                    case Glyph.Copies: L(new[] { 8, 7, 8, 3, 20, 3, 20, 16, 16, 16f }); g.DrawRectangle(pen, 4, 7.5f, 12, 13.5f); break;
                    case Glyph.Folders: L(new[] { 3, 19.5f, 3, 5, 9.5f, 5, 12, 8, 21, 8, 21, 19.5f, 3, 19.5f }); break;
                    case Glyph.Apps: foreach (var a in new[] { new[] { 4f, 4 }, new[] { 13.5f, 4 }, new[] { 4, 13.5f }, new[] { 13.5f, 13.5f } }) g.DrawRectangle(pen, a[0], a[1], 6.5f, 6.5f); break;
                    default: g.DrawRectangle(pen, 3, 7, 18, 10); foreach (var i in new[] { 7.5f, 12, 16.5f }) L(new[] { i, 10.5f, i, 13.5f }); foreach (var i in new[] { 6f, 10, 14, 18 }) L(new[] { i, 17, i, 20 }); break;
                }
            }
            g.Restore(st);
        }
    }

    // One drive to pick. The small bar shows how full it is.
    public class DriveChip : Button
    {
        public readonly string Key; readonly string name, sub; readonly double used; bool active, hot;
        public DriveChip(string key, string title, string subText, double usedPart, EventHandler click)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Key = key; name = title; sub = subText; used = usedPart; Text = AccessibleName = title + ", " + subText;
            Size = new Size(Theme.S(142), Theme.S(58)); Margin = new Padding(0, 0, Theme.S(10), Theme.S(8)); Click += click;
        }
        public bool Active { get { return active; } set { active = value; Invalidate(); } }
        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.Paper); g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Theme.Round(new RectangleF(1, 1, Width - 3, Height - 3), Theme.S(6)))
            {
                using (var b = new SolidBrush(active ? Theme.NeelTint : hot ? Theme.Hover : Theme.Paper)) g.FillPath(b, p);
                using (var pen = new Pen(active ? Theme.Neel : Theme.Edge, active ? 1.8f * Theme.K : 1)) g.DrawPath(pen, p);
            }
            int x = Theme.S(10), w = Width - 2 * x;
            Theme.Text(g, name, Theme.Strong, Theme.Ink, new Rectangle(x - Theme.S(3), Theme.S(5), w + Theme.S(4), Theme.S(20)), TextFormatFlags.Left);
            Theme.Text(g, sub, Theme.Small, Theme.Muted, new Rectangle(x - Theme.S(3), Theme.S(24), w + Theme.S(4), Theme.S(18)), TextFormatFlags.Left);
            var bar = new RectangleF(x, Theme.S(46), w, Theme.S(4));
            using (var b = new SolidBrush(Theme.Free)) g.FillRectangle(b, bar);
            using (var b = new SolidBrush(used > 0.9 ? Theme.Danger : Theme.Used)) g.FillRectangle(b, bar.X, bar.Y, (float)(bar.Width * used), bar.Height);
            if (Focused && ShowFocusCues) using (var p = Theme.Round(new RectangleF(4, 4, Width - 9, Height - 9), Theme.S(4))) using (var pen = new Pen(Theme.Neel) { DashStyle = DashStyle.Dot }) g.DrawPath(pen, p);
        }
    }

    // Headline + the space bar. The marigold part is what the current selection would give back.
    public class SpaceHeader : Control
    {
        string head = "", total = "", gainWord = ""; long all, free, gain; double shown;
        readonly Timer t = new Timer { Interval = 15 };
        public SpaceHeader()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Paper; TabStop = false;
            t.Tick += (s, e) => { shown += (gain - shown) * 0.28; if (Math.Abs(gain - shown) < Math.Max(1, all) / 2000.0) { shown = gain; t.Stop(); } Invalidate(); };
        }
        public void Set(string headline, string totalText, string gainText, long totalBytes, long freeBytes, long gainBytes)
        {
            head = headline; total = totalText; gainWord = gainText; all = totalBytes; free = freeBytes; gain = Math.Max(0, Math.Min(gainBytes, totalBytes - freeBytes));
            AccessibleName = head + ". " + gainWord + " " + Core.Human(gain);
            if (SystemInformation.UIEffectsEnabled && Math.Abs(shown - gain) > 0) t.Start(); else { shown = gain; Invalidate(); }
        }
        protected override void Dispose(bool d) { if (d) t.Dispose(); base.Dispose(d); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); int S36 = Theme.S(36);
            int tw = Theme.Width(total, Theme.Body) + Theme.S(4);
            Theme.Text(g, head, Theme.Big, Theme.Ink, new Rectangle(-Theme.S(3), 0, Width - tw, S36), TextFormatFlags.Left);
            Theme.Text(g, total, Theme.Body, Theme.Muted, new Rectangle(Width - tw, Theme.S(4), tw, Theme.S(30)), TextFormatFlags.Right);
            if (all <= 0) return;
            var bar = new Rectangle(0, Theme.S(46), Width - 1, Theme.S(24));
            float used = (float)((all - free) / (double)all) * bar.Width, gw = (float)(shown / all) * bar.Width;
            if (gain > 0 && gw < Theme.S(4)) gw = Theme.S(4);   // keep a small gain visible
            gw = Math.Min(gw, used);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Theme.Round(bar, Theme.S(6)))
            {
                using (var b = new SolidBrush(Theme.Free)) g.FillPath(b, p);
                g.SetClip(p);
                using (var b = new SolidBrush(Theme.Used)) g.FillRectangle(b, bar.X, bar.Y, used - gw, bar.Height);
                using (var b = new SolidBrush(Theme.Genda)) g.FillRectangle(b, bar.X + used - gw, bar.Y, gw, bar.Height);
                g.ResetClip();
            }
            int x = 0, y = Theme.S(80);
            Key(g, ref x, y, Theme.Used, "Used " + Core.Human(all - free));
            Key(g, ref x, y, Theme.Genda, gainWord + " " + Core.Human(gain));
            Key(g, ref x, y, Theme.Free, "Free " + Core.Human(free));
        }
        static void Key(Graphics g, ref int x, int y, Color c, string s)
        {
            using (var p = Theme.Round(new RectangleF(x, y + Theme.S(5), Theme.S(11), Theme.S(11)), Theme.S(2)))
            using (var b = new SolidBrush(c)) g.FillPath(b, p);
            int w = Theme.Width(s, Theme.Small);
            Theme.Text(g, s, Theme.Small, Theme.Muted, new Rectangle(x + Theme.S(16), y, w + Theme.S(4), Theme.S(21)), TextFormatFlags.Left);
            x += w + Theme.S(42);
        }
    }

    public class Row { public string Title = "", Sub = "", Extra = "", Value = ""; public bool Checked, Dim, Locked;   // Locked: shown without a check box
         public object Tag; }

    // Drop-down list drawn like the buttons.
    public class Pick : ComboBox
    {
        bool hot;
        public Pick() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); DropDownStyle = ComboBoxStyle.DropDownList; DrawMode = DrawMode.OwnerDrawFixed; FlatStyle = FlatStyle.Flat; Font = Theme.Body; ItemHeight = Theme.S(22); }
        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnSelectedIndexChanged(EventArgs e) { Invalidate(); base.OnSelectedIndexChanged(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.Paper); g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Theme.Round(new RectangleF(1, 1, Width - 3, Height - 3), Theme.S(5))) { if (hot) using (var b = new SolidBrush(Theme.NeelTint)) g.FillPath(b, p); using (var pen = new Pen(Focused ? Theme.Neel : Theme.Edge, Focused ? 1.6f : 1)) g.DrawPath(pen, p); }
            Theme.Text(g, SelectedItem == null ? "" : SelectedItem.ToString(), Theme.Body, Theme.Ink, new Rectangle(Theme.S(8), 0, Width - Theme.S(34), Height), TextFormatFlags.Left);
            float x = Width - Theme.S(18), y = Height / 2f - Theme.K, k = Theme.K * 4; using (var pen = new Pen(Theme.Muted, 1.6f * Theme.K) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLines(pen, new[] { new PointF(x - k, y - k / 2), new PointF(x, y + k / 2), new PointF(x + k, y - k / 2) });
        }
        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0) return; bool on = (e.State & DrawItemState.Selected) != 0; using (var b = new SolidBrush(on ? Theme.NeelTint : Theme.Paper)) e.Graphics.FillRectangle(b, e.Bounds);
            Theme.Text(e.Graphics, Items[e.Index].ToString(), Theme.Body, Theme.Ink, new Rectangle(e.Bounds.X + Theme.S(6), e.Bounds.Y, e.Bounds.Width - Theme.S(8), e.Bounds.Height), TextFormatFlags.Left);
        }
    }

    // Scroll bar in the app's own colours, so it also fits the dark look.
    public class SlimScroll : Control
    {
        public int Minimum, Maximum = 100, LargeChange = 10, SmallChange = 1; int val, grab = -1; bool hot; public event EventHandler ValueChanged;
        public SlimScroll() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); SetStyle(ControlStyles.Selectable, false); Width = Theme.S(12); AccessibleRole = AccessibleRole.ScrollBar; }
        int Top2 { get { return Math.Max(0, Maximum - LargeChange + 1); } }
        public int Value { get { return val; } set { int v = Math.Max(0, Math.Min(Top2, value)); if (v == val) { Invalidate(); return; } val = v; Invalidate(); if (ValueChanged != null) ValueChanged(this, EventArgs.Empty); } }
        int Thumb { get { return Math.Max(Theme.S(36), (int)(Height * (double)LargeChange / Math.Max(1, Maximum + 1))); } }
        int ThumbY { get { return Top2 == 0 ? 0 : (int)((Height - Thumb) * (double)val / Top2); } }
        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Y >= ThumbY && e.Y < ThumbY + Thumb) grab = e.Y - ThumbY; else Value += e.Y < ThumbY ? -LargeChange : LargeChange; base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { if (grab >= 0 && Height > Thumb) Value = (int)((double)(e.Y - grab) * Top2 / (Height - Thumb)); base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e) { grab = -1; Invalidate(); base.OnMouseUp(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.Paper); g.SmoothingMode = SmoothingMode.AntiAlias; float w = Theme.S(hot || grab >= 0 ? 8 : 6);
            using (var p = Theme.Round(new RectangleF((Width - w) / 2f, ThumbY + 1, w, Thumb - 3), w / 2)) using (var b = new SolidBrush(hot || grab >= 0 ? Theme.Tick : Theme.Edge)) g.FillPath(b, p);
        }
    }

    // Tall-row list with optional check boxes. Arrow keys move, Space ticks.
    public class RowList : Control
    {
        public readonly List<Row> Rows = new List<Row>();
        public bool Checkable, ToggleOnClick; public string EmptyText = "";
        public event EventHandler Changed, Activated;
        readonly SlimScroll sb = new SlimScroll(); int sel = -1, hot = -1;

        public RowList()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Theme.Paper; TabStop = true; AccessibleRole = AccessibleRole.List;
            sb.Dock = DockStyle.Right; sb.Visible = false; sb.TabStop = false; sb.ValueChanged += (s, e) => Invalidate(); Controls.Add(sb);
        }
        static int H { get { return Theme.S(56); } }
        int Offset { get { return sb.Visible ? sb.Value : 0; } }
        int RowsWidth { get { return Width - (sb.Visible ? sb.Width + Theme.S(4) : 0); } }
        public Row Selected { get { return sel >= 0 && sel < Rows.Count ? Rows[sel] : null; } }
        public IEnumerable<Row> Ticked { get { return Rows.Where(r => r.Checked); } }

        public void SetRows(IEnumerable<Row> rows)
        {
            Rows.Clear(); Rows.AddRange(rows); sel = hot = -1; sb.Value = 0; Layout2(); Raise();
        }
        public void Touch() { Raise(); }
        // New values for a live list: keeps scroll position and selection.
        public void Refill(List<Row> rows) { Rows.Clear(); Rows.AddRange(rows); if (sel >= Rows.Count) sel = -1; if (hot >= Rows.Count) hot = -1; Layout2(); }
        public void TickAll() { bool on = Rows.Any(r => !r.Locked && !r.Checked); foreach (var r in Rows) if (!r.Locked) r.Checked = on; Raise(); }
        public void Remove(Predicate<Row> p) { Rows.RemoveAll(p); sel = hot = -1; Layout2(); Raise(); }
        public void Select(int i) { if (Rows.Count == 0) return; sel = Math.Max(0, Math.Min(Rows.Count - 1, i)); Reveal(); Raise(); }
        void Raise() { var r = Selected; AccessibleDescription = r == null ? "" : r.Title + ", " + r.Value + (Checkable ? (r.Checked ? ", ticked" : ", not ticked") : ""); Invalidate(); if (Changed != null) Changed(this, EventArgs.Empty); }
        void Layout2()
        {
            int total = Rows.Count * H, view = Math.Max(1, Height); bool need = total > view;
            if (need) { sb.Minimum = 0; sb.LargeChange = view; sb.SmallChange = H; sb.Maximum = total - 1; if (sb.Value > total - view) sb.Value = Math.Max(0, total - view); }
            else sb.Value = 0;
            sb.Visible = need; Invalidate();
        }
        void ScrollTo(int v) { if (sb.Visible) sb.Value = Math.Max(0, Math.Min(Math.Max(0, Rows.Count * H - Height), v)); }
        void Reveal() { if (sel * H < Offset) ScrollTo(sel * H); else if ((sel + 1) * H > Offset + Height) ScrollTo((sel + 1) * H - Height); }
        int HitTest(int y) { int i = (y + Offset) / H; return y >= 0 && i < Rows.Count ? i : -1; }
        void Toggle(int i) { if (!Rows[i].Locked) Rows[i].Checked = !Rows[i].Checked; }

        protected override void OnResize(EventArgs e) { base.OnResize(e); if (sb != null) Layout2(); }
        protected override void OnMouseWheel(MouseEventArgs e) { ScrollTo(Offset - Math.Sign(e.Delta) * H); base.OnMouseWheel(e); }
        protected override void OnMouseMove(MouseEventArgs e) { int h = HitTest(e.Y); if (h != hot) { hot = h; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus(); int i = HitTest(e.Y);
            if (i >= 0 && e.Button == MouseButtons.Left) { sel = i; if (Checkable && (ToggleOnClick || e.X < Theme.S(40))) Toggle(i); Raise(); }
            base.OnMouseDown(e);
        }
        protected override void OnMouseDoubleClick(MouseEventArgs e) { if (HitTest(e.Y) >= 0 && !(Checkable && e.X < Theme.S(40)) && Activated != null) Activated(this, EventArgs.Empty); base.OnMouseDoubleClick(e); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || k == Keys.PageUp || k == Keys.PageDown || k == Keys.Home || k == Keys.End || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            int page = Math.Max(1, Height / H - 1);
            switch (e.KeyCode)
            {
                case Keys.Down: Select(sel + 1); break;
                case Keys.Up: Select(sel - 1); break;
                case Keys.PageDown: Select(sel + page); break;
                case Keys.PageUp: Select(sel - page); break;
                case Keys.Home: Select(0); break;
                case Keys.End: Select(Rows.Count - 1); break;
                case Keys.Space: if (Checkable && Selected != null) { Toggle(sel); Raise(); } break;
                case Keys.Enter: if (Selected != null && Activated != null) Activated(this, EventArgs.Empty); break;
                default: base.OnKeyDown(e); return;
            }
            e.Handled = true;
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.Paper);
            if (Rows.Count == 0)
            {
                TextRenderer.DrawText(g, EmptyText, Theme.Body, new Rectangle(0, 0, Width, Math.Min(Height, Theme.S(180))), Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                return;
            }
            int w = RowsWidth;
            for (int i = Offset / H; i < Rows.Count && i * H - Offset < Height; i++)
            {
                var r = Rows[i]; int y = i * H - Offset; var box = new Rectangle(0, y, w, H - 1);
                bool on = i == sel && !ToggleOnClick;
                if (on || i == hot) using (var b = new SolidBrush(on ? Theme.NeelTint : Theme.Hover)) g.FillRectangle(b, box);
                using (var pen = new Pen(Theme.Line)) g.DrawLine(pen, 0, y + H - 1, w, y + H - 1);
                int x = Theme.S(12);
                if (Checkable) { if (!r.Locked) DrawCheck(g, Theme.S(8), y + (H - Theme.S(18)) / 2, r.Checked); x = Theme.S(42); }
                int vw = r.Value == "" && r.Extra == "" ? 0 : Theme.S(104), ew = r.Extra == "" ? 0 : Theme.S(150);
                int tw = w - x - vw - ew - Theme.S(20);
                Theme.Text(g, r.Title, Theme.Strong, r.Dim ? Theme.Muted : Theme.Ink, new Rectangle(x, y + Theme.S(7), tw, Theme.S(22)), TextFormatFlags.Left);
                Theme.Text(g, r.Sub, Theme.Small, Theme.Muted, new Rectangle(x, y + Theme.S(28), tw, Theme.S(20)), TextFormatFlags.Left);
                if (ew > 0) Theme.Text(g, r.Extra, Theme.Small, Theme.Muted, new Rectangle(w - vw - ew - Theme.S(8), y, ew, H - 1), TextFormatFlags.Right);
                Theme.Text(g, r.Value, Theme.Value, r.Dim ? Theme.Muted : Theme.Ink, new Rectangle(w - vw - Theme.S(8), y, vw, H - 1), TextFormatFlags.Right);
                if (i == sel && Focused) using (var pen = new Pen(Theme.Neel) { DashStyle = DashStyle.Dot }) g.DrawRectangle(pen, 1, y + 1, w - 3, H - 4);
            }
        }
        static void DrawCheck(Graphics g, int x, int y, bool on)
        {
            float k = Theme.S(18) / 18f; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Theme.Round(new RectangleF(x + .5f, y + .5f, 17 * k, 17 * k), 4 * k))
            {
                using (var b = new SolidBrush(on ? Theme.Neel : Theme.Paper)) g.FillPath(b, p);
                using (var pen = new Pen(on ? Theme.Neel : Theme.Tick, 1.4f * k)) g.DrawPath(pen, p);
            }
            if (on) using (var pen = new Pen(Color.White, 2 * k) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(pen, new[] { new PointF(x + 4.6f * k, y + 9.3f * k), new PointF(x + 7.8f * k, y + 12.5f * k), new PointF(x + 13.6f * k, y + 6 * k) });
            g.SmoothingMode = SmoothingMode.Default;
        }
    }

    // Thin moving line shown only while work is running.
    public class BusyLine : Control
    {
        readonly Timer t = new Timer { Interval = 30 }; int pos;
        public BusyLine()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); TabStop = false;
            t.Tick += (s, e) => { pos = (pos + Theme.S(9)) % Math.Max(1, Width + Width / 4); Invalidate(); };
        }
        public bool Running { get { return t.Enabled; } set { t.Enabled = value; pos = 0; Invalidate(); } }
        protected override void Dispose(bool d) { if (d) t.Dispose(); base.Dispose(d); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Running ? Theme.Free : Theme.Line);
            if (Running) using (var b = new SolidBrush(Theme.Neel)) e.Graphics.FillRectangle(b, pos - Width / 4, 0, Width / 4, Height);
        }
    }

    public class AskDialog : Form
    {
        AskDialog(string title, string body, string yes, string no, bool danger)
        {
            Theme.TitleBar(this); Text = App.Name; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = false; ShowIcon = false;
            StartPosition = FormStartPosition.CenterParent; BackColor = Theme.Paper; AutoScaleMode = AutoScaleMode.None;
            int w = Theme.S(480), pad = Theme.S(28), tw = w - 2 * pad; const TextFormatFlags wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
            int th = TextRenderer.MeasureText(title, Theme.Title, new Size(tw, 9999), wrap).Height + Theme.S(4), bh = TextRenderer.MeasureText(body, Theme.Body, new Size(tw, 9999), wrap).Height + Theme.S(8);
            var a = new Label { Text = title, Font = Theme.Title, ForeColor = Theme.Ink, UseMnemonic = false }; a.SetBounds(pad, Theme.S(24), tw, th);
            var b = new Label { Text = body, Font = Theme.Body, ForeColor = Theme.Muted, UseMnemonic = false }; b.SetBounds(pad, a.Bottom + Theme.S(8), tw, bh);
            var ok = new FlatButton(yes, true, null) { DialogResult = DialogResult.Yes, Destructive = danger };
            int by = b.Bottom + Theme.S(18);
            ok.Location = new Point(w - pad - ok.Width, by);
            Controls.Add(a); Controls.Add(b);
            if (no != null)
            {
                var c = new FlatButton(no, false, null) { DialogResult = DialogResult.No }; c.Location = new Point(ok.Left - Theme.S(10) - c.Width, by);
                Controls.Add(c); CancelButton = c; ActiveControl = c;
            }
            else CancelButton = ok;
            Controls.Add(ok); ClientSize = new Size(w, by + ok.Height + Theme.S(24));
        }
        public static bool Ask(IWin32Window o, string title, string body, string yes, bool danger) { return Ask(o, title, body, yes, danger, "Cancel"); }
        public static bool Ask(IWin32Window o, string title, string body, string yes, bool danger, string no) { using (var d = new AskDialog(title, body, yes, no, danger)) return d.ShowDialog(o) == DialogResult.Yes; }
        public static void Tell(IWin32Window o, string title, string body) { Tell(o, title, body, "OK"); }
        public static void Tell(IWin32Window o, string title, string body, string yes) { using (var d = new AskDialog(title, body, yes, null, false)) d.ShowDialog(o); }
    }

    // After an uninstall: what was left behind, ready to tick.
    public class LeftoverDialog : Form
    {
        readonly RowList list = new RowList { Checkable = true, ToggleOnClick = true };
        public LeftoverDialog(string app, List<Leftover> items) : this(app + " left these items behind", items, true) { }
        public LeftoverDialog(string title, List<Leftover> items, bool full)
        {
            Theme.TitleBar(this); Text = App.Name; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = ShowInTaskbar = ShowIcon = false;
            StartPosition = FormStartPosition.CenterParent; BackColor = Theme.Paper; AutoScaleMode = AutoScaleMode.None; ClientSize = new Size(Theme.S(720), Theme.S(520));
            int pad = Theme.S(28), w = ClientSize.Width - 2 * pad;
            var a = new Label { Text = title, Font = Theme.Title, ForeColor = Theme.Ink, UseMnemonic = false, AutoEllipsis = true }; a.SetBounds(pad, Theme.S(22), w, Theme.S(28));
            var b = new Label { Text = "A folder may hold the app's settings or saved data. Files go to the Recycle Bin, and registry entries are backed up first.", Font = Theme.Body, ForeColor = Theme.Muted }; b.SetBounds(pad, Theme.S(52), w, Theme.S(44));
            list.SetBounds(pad, Theme.S(104), w, Theme.S(332));
            var ok = new FlatButton("Remove selected", true, null) { DialogResult = DialogResult.Yes }; var no = new FlatButton("Cancel", false, null) { DialogResult = DialogResult.No };
            int y = Theme.S(456); ok.Location = new Point(ClientSize.Width - pad - ok.Width, y); no.Location = new Point(ok.Left - Theme.S(10) - no.Width, y);
            Controls.Add(a); Controls.Add(b); Controls.Add(list); Controls.Add(no); Controls.Add(ok); CancelButton = no; ActiveControl = list;
            list.Changed += (s, e) => ok.Enabled = list.Ticked.Any();
            var names = new[] { "Folder", "Shortcut", "Registry entry", "Startup entry", "Service" };
            list.SetRows(items.Select(i => new Row { Title = names[(int)i.Kind], Sub = i.Show, Value = i.Kind == LeftKind.Folder ? Core.Human(i.Size) : "", Checked = i.Default, Tag = i }));
        }
        public List<Leftover> Chosen { get { return list.Ticked.Select(r => (Leftover)r.Tag).ToList(); } }
    }
}
