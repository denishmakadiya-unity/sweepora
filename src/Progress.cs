using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace CDriveCleaner
{
    // What the current task is doing. The worker thread writes, the progress screen reads.
    public static class Track
    {
        static readonly object gate = new object(); static readonly Queue<string> lines = new Queue<string>();
        public static volatile string Step = "", Current = ""; public static volatile bool Vague = true;
        public static volatile int StepNo, Steps, Deleted, Skipped, Found, Moved; public static long Files, Freed; static double part;

        public static void Reset() { lock (gate) { lines.Clear(); part = 0; } Step = Current = ""; Vague = true; StepNo = Steps = Deleted = Skipped = Found = Moved = 0; Files = Freed = 0; }
        public static void Go(int no, int of, string text, bool vague = false) { StepNo = no; Steps = of; Step = text; Current = ""; Vague = vague; Part = 0; Log(text); }
        public static double Part { get { lock (gate) return part; } set { lock (gate) part = Math.Max(0, Math.Min(1, value)); } }
        // 0..1 for the whole task, or -1 when the end cannot be known.
        public static double Overall { get { return Vague || Steps == 0 ? -1 : Math.Min(1, (StepNo - 1 + Part) / Steps); } }
        public static void Log(string s) { lock (gate) { if (lines.Count >= 5000) lines.Dequeue(); lines.Enqueue(DateTime.Now.ToString("HH:mm:ss") + "   " + s); } }
        public static List<string> Take(int max) { lock (gate) { var l = new List<string>(); while (lines.Count > 0 && l.Count < max) l.Add(lines.Dequeue()); return l; } }
    }

    // Full-size view of a running task: percent, step, current item, counters and a live log.
    public class ProgressView : Panel
    {
        readonly Panel top; readonly TextBox log = new TextBox(); readonly Timer t = new Timer { Interval = 120 };
        string title = ""; DateTime start; TimeSpan took; bool finished, stopped; int phase, shownLines;

        class Canvas : Panel { public Canvas() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); } }

        public ProgressView()
        {
            BackColor = Theme.Paper; Dock = DockStyle.Fill; Visible = false; Padding = new Padding(Theme.S(32), Theme.S(24), Theme.S(32), Theme.S(16));
            top = new Canvas { Dock = DockStyle.Top, Height = Theme.S(196), BackColor = Theme.Paper }; top.Paint += (s, e) => Draw(e.Graphics);
            log.Multiline = true; log.ReadOnly = true; log.ScrollBars = ScrollBars.Vertical; log.WordWrap = false; log.Dock = DockStyle.Fill; log.BorderStyle = BorderStyle.None;
            Theme.Scroll(log); log.BackColor = Theme.Hover; log.ForeColor = Theme.Ink; log.Font = Theme.Small; log.AccessibleName = "Activity log"; log.MaxLength = 0;
            var frame = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Hover, Padding = new Padding(Theme.S(12), Theme.S(10), Theme.S(4), Theme.S(10)) }; frame.Controls.Add(log);
            Controls.Add(frame); Controls.Add(top); t.Tick += (s, e) => { phase++; Pump(400); top.Invalidate(); };
        }

        public void Begin(string text) { title = text; start = DateTime.Now; finished = stopped = false; log.Clear(); shownLines = 0; Track.Reset(); t.Start(); }
        public void Finish(string text, bool wasStopped)
        {
            t.Stop(); took = DateTime.Now - start; finished = true; stopped = wasStopped; title = text; Track.Log(text); Pump(6000); AccessibleName = text; top.Invalidate();
        }
        public void End() { t.Stop(); }

        void Pump(int max)
        {
            var l = Track.Take(max); if (l.Count == 0) return;
            if (shownLines + l.Count > 6000) { log.Lines = log.Lines.Skip(Math.Max(0, log.Lines.Length - 1500)).ToArray(); shownLines = 1500; }
            shownLines += l.Count; log.AppendText(string.Join(Environment.NewLine, l.ToArray()) + Environment.NewLine);
        }

        public static string Counters(TimeSpan time)
        {
            var p = new List<string>();
            if (Track.Files > 0) p.Add(Track.Files.ToString("N0") + " files checked");
            if (Track.Found > 0) p.Add(Track.Found.ToString("N0") + " found");
            if (Track.Deleted > 0) p.Add(Track.Deleted.ToString("N0") + " deleted");
            if (Track.Moved > 0) p.Add(Track.Moved.ToString("N0") + " moved to Recycle Bin");
            if (Track.Freed > 0) p.Add(Core.Human(Track.Freed) + " freed");
            if (Track.Skipped > 0) p.Add(Track.Skipped.ToString("N0") + " skipped");
            p.Add("Time " + (time.TotalHours >= 1 ? (int)time.TotalHours + ":" : "") + time.Minutes.ToString("00") + ":" + time.Seconds.ToString("00"));
            return string.Join("      ", p.ToArray());
        }

        void Draw(Graphics g)
        {
            g.Clear(Theme.Paper); int w = top.Width; double o = finished ? (stopped ? (Track.Freed + Track.Moved > 0 ? Math.Max(0, Track.Overall) : 0) : 1) : Track.Overall; string pc = o < 0 ? "" : (int)Math.Floor(o * 100) + "%"; int pw = Theme.S(100);
            Theme.Text(g, title, Theme.Big, Theme.Ink, new Rectangle(-Theme.S(3), 0, w - pw, Theme.S(38)), TextFormatFlags.Left);
            Theme.Text(g, pc, Theme.Big, Theme.Ink, new Rectangle(w - pw, 0, pw, Theme.S(38)), TextFormatFlags.Right);
            var bar = new Rectangle(0, Theme.S(50), w - 1, Theme.S(24)); g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Theme.Round(bar, Theme.S(6)))
            {
                using (var b = new SolidBrush(Theme.Free)) g.FillPath(b, p);
                g.SetClip(p);
                using (var b = new SolidBrush(stopped ? Theme.Muted : Theme.Neel))
                    if (o >= 0) g.FillRectangle(b, 0, bar.Y, (float)(bar.Width * o), bar.Height);
                    else { int len = w / 4; g.FillRectangle(b, phase * Theme.S(22) % (w + len) - len, bar.Y, len, bar.Height); }
                g.ResetClip();
            }
            string step = finished ? "" : (Track.Steps > 1 ? "Step " + Track.StepNo + " of " + Track.Steps + ": " : "") + Track.Step;
            Theme.Text(g, step, Theme.Strong, Theme.Ink, new Rectangle(-Theme.S(3), Theme.S(86), w, Theme.S(24)), TextFormatFlags.Left);
            Theme.Text(g, finished ? "" : Track.Current, Theme.Small, Theme.Muted, new Rectangle(-Theme.S(3), Theme.S(110), w, Theme.S(22)), TextFormatFlags.Left | TextFormatFlags.PathEllipsis);
            Theme.Text(g, Counters(finished ? took : DateTime.Now - start), Theme.Body, Theme.Ink, new Rectangle(-Theme.S(3), finished ? Theme.S(86) : Theme.S(138), w, Theme.S(24)), TextFormatFlags.Left);
            Theme.Text(g, "Activity", Theme.Strong, Theme.Ink, new Rectangle(-Theme.S(3), Theme.S(168), w, Theme.S(22)), TextFormatFlags.Left);
        }
        protected override void Dispose(bool d) { if (d) t.Dispose(); base.Dispose(d); }
    }
}
