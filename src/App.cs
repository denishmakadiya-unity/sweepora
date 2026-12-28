using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Sweepora")]
[assembly: AssemblyProduct("Sweepora")]
[assembly: AssemblyCompany("GetSolveit")]
[assembly: AssemblyCopyright("Copyright © 2026 GetSolveit")]
#if STORE
[assembly: AssemblyVersion("1.1.2.0")]
#else
[assembly: AssemblyVersion("8.3.0.0")]
#endif

namespace CDriveCleaner
{
    // Name, edition and contact details in one place.
    public static class App
    {
        public const string Name = "Sweepora", Maker = "GetSolveit";
        public const string SupportEmail = "support@getsolveit.com";       // shown in About when filled in
        public const string PrivacyUrl = "";         // the web address of your privacy policy, shown in About when filled in
#if STORE
        public const string WindowKey = @"Local\Sweepora-Store";
        public static bool Store = true;             // runs without admin rights and changes no Windows settings
        const string Folder = "Sweepora";
#else
        public const string WindowKey = @"Local\Sweepora-PC";
        public static bool Store = false;
        const string Folder = "CDriveCleaner";       // kept, so your history and backups stay
#endif
        public static string Version { get { return Assembly.GetExecutingAssembly().GetName().Version.ToString(3); } }
        public static string DataFolder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Folder); } }
        public static string LogFile { get { return Path.Combine(DataFolder, "log.txt"); } }

        public static bool FirstRun()
        {
            string f = Path.Combine(DataFolder, "welcome-shown.txt");
            try { if (File.Exists(f)) return false; Directory.CreateDirectory(DataFolder); File.WriteAllText(f, Version); return true; } catch (Exception) { return false; }
        }

        public static bool Reopen; public static Tuple<Rectangle, bool> Back;   // the window is closed and opened again when its colours change

        static bool showing;
        // An unexpected error is written to the history and explained, instead of the raw .NET window.
        public static void Problem(Exception e)
        {
            Core.Log("ERROR " + e); if (showing) return; showing = true;
            try { AskDialog.Tell(Form.ActiveForm, "Something went wrong", Name + " could not finish that action. Your files were not changed by this error.\n\nTry it again. If it keeps happening, open About, choose \"Activity history\" and send the last lines to support."); } catch (Exception) { } finally { showing = false; }
        }

        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int processId);
        static EventWaitHandle Signal(string what) { return new EventWaitHandle(false, EventResetMode.AutoReset, WindowKey + what); }

        // The open window waits here for a second start, comes to the front and answers.
        public static void Listen(Form f)
        {
            var show = Signal("-show"); var here = Signal("-here"); RegisteredWaitHandle w = null;
            f.FormClosed += (s, e) => { if (w != null) w.Unregister(null); };
            w = ThreadPool.RegisterWaitForSingleObject(show, (o, late) =>
            {
                try { f.BeginInvoke((Action)(() => { if (f.WindowState == FormWindowState.Minimized) f.WindowState = FormWindowState.Normal; f.Show(); f.Activate(); here.Set(); })); } catch (Exception) { }
            }, null, -1, false);
        }

        static string PathOf(Process p) { try { return p.MainModule.FileName; } catch (Exception) { return ""; } }

        // Asks the open window to come to the front. A copy that does not answer can be closed here; otherwise
        // the app could never be opened again. True: nothing else runs now, go on.
        public static bool ShowRunning()
        {
            try { AllowSetForegroundWindow(-1); } catch (Exception) { }
            using (var show = Signal("-show")) using (var here = Signal("-here")) { here.Reset(); show.Set(); if (here.WaitOne(6000)) return false; show.Reset(); }
            var me = Process.GetCurrentProcess(); string path = PathOf(me); var stuck = new List<Process>();
            foreach (var p in Process.GetProcessesByName(me.ProcessName)) try { if (p.Id != me.Id && p.SessionId == me.SessionId && PathOf(p).Equals(path, StringComparison.OrdinalIgnoreCase)) stuck.Add(p); } catch (Exception) { }
            if (stuck.Count == 0) return true;
            if (!AskDialog.Ask(null, Name + " is stuck in the background", "It is running, but its window does not answer. Close it and open " + Name + " again?\n\nIf it was still cleaning, that stops. Files that are already cleaned stay cleaned.", "Close it and open again", false)) return false;
            foreach (var p in stuck) try { p.Kill(); p.WaitForExit(5000); } catch (Exception) { }
            Core.Log("Closed a copy that was stuck in the background"); return true;
        }
    }

    // The icon on the desktop. The Store edition does not need it: Windows puts the app in the Start menu.
    public static class Shortcut
    {
        public const string Keys = "Ctrl+Alt+W";
        static string Link { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), App.Name + ".lnk"); } }
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }
        // The order of these methods is fixed by Windows.
        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, IntPtr data, uint flags);
            void GetIDList(out IntPtr list); void SetIDList(IntPtr list);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int size); void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int size); void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int size); void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short keys); void SetHotkey(short keys); void GetShowCmd(out int show); void SetShowCmd(int show);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, out int index); void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string file, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint zero); void Resolve(IntPtr window, uint flags); void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }
        static string Target()
        {
            var s = new ShellLink(); ((System.Runtime.InteropServices.ComTypes.IPersistFile)s).Load(Link, 0); var b = new StringBuilder(1024); ((IShellLinkW)s).GetPath(b, b.Capacity, IntPtr.Zero, 4); return b.ToString();
        }
        public static bool Exists { get { try { return File.Exists(Link); } catch (Exception) { return false; } } }
        public static bool Make()
        {
            try
            {
                string exe = Application.ExecutablePath; var o = new ShellLink(); var s = (IShellLinkW)o;
                s.SetPath(exe); s.SetWorkingDirectory(Path.GetDirectoryName(exe)); s.SetIconLocation(exe, 0); s.SetDescription("Clean junk and free up space"); s.SetHotkey((short)((2 | 4) << 8 | 'W'));   // Ctrl + Alt + W
                ((System.Runtime.InteropServices.ComTypes.IPersistFile)o).Save(Link, true); return Exists;
            }
            catch (Exception e) { Core.Log("ERROR " + e.Message); return false; }
        }
        public static bool Remove() { try { File.Delete(Link); return !Exists; } catch (Exception) { return false; } }
        // The app was moved to another folder: point the icon to the new place.
        public static void Follow()
        {
            if (!Exists) return;
            try { if (!Target().Equals(Application.ExecutablePath, StringComparison.OrdinalIgnoreCase)) Make(); } catch (Exception) { }
        }
    }

    // The logo as code, so it is sharp at any size: a drive ring with one piece swept out.
    public static class Logo
    {
        public static void Draw(Graphics g, float x, float y, float s, Color plate)
        {
            var old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias; float r = s * .255f, w = s * .145f, cx = x + s * .485f, cy = y + s * .515f, o = s * .055f * .7071f;
            using (var p = Theme.Round(new RectangleF(x, y, s, s), s * .22f)) using (var b = new SolidBrush(plate)) g.FillPath(b, p);
            using (var pen = new Pen(Color.White, w)) g.DrawArc(pen, cx - r, cy - r, 2 * r, 2 * r, 3, 264);
            using (var pen = new Pen(Theme.Genda, w)) g.DrawArc(pen, cx + o - r, cy - o - r, 2 * r, 2 * r, -83, 76);
            g.SmoothingMode = old;
        }
    }

    // ---------- Help ----------

    public class HelpTopic { public string Title, Sub, Body; }

    public static class HelpText
    {
        public static List<HelpTopic> Topics()
        {
            var l = new List<HelpTopic>(); Action<string, string, string> t = (a, b, c) => l.Add(new HelpTopic { Title = a, Sub = b, Body = c });
            t("Getting started", "The first five minutes", "1. Open Health check. It lists what needs attention on this PC.\n2. Open Clean junk, look at what is ticked, and choose Clean.\n3. Open Free up space to see the largest things on your Windows drive and what to do with each one.\n\nPick a drive at the top of the page. All drives checks every drive at once.\n\nThe orange part of the bar shows how much space your selection gives back.\n\nNothing is removed until you choose it and confirm.");
            t("What is deleted for good", "And what you can restore", "Deleted permanently:\n•  Everything you clean in Clean junk and with Fix selected in Health check\n\nMoved to the Recycle Bin, where you can restore it:\n•  Large files, Downloads and duplicate copies\n•  Broken shortcuts\n\nSpace from the Recycle Bin is free only after you empty it. If a file is too large for the Recycle Bin, Windows asks you first.");
            t("Clean junk", "Temp files and caches", "Temp files: only files older than " + Prefs.TempText + " are removed, so running installers are not disturbed. You can choose a longer time in Settings.\n\nView files shows what is deleted, before you clean.\n\nBrowser cache: passwords, history and bookmarks stay. The browser must be closed, and " + App.Name + " offers to close it for you.\n\nHistory and cookies: signs you out of every website. This is never ticked for you.");
            t("Projects", "For game and app developers", "Finds the parts of a project that are made again by its own tools, on every drive:\n•  Unity: Library, Temp, Logs and obj\n•  Unreal: Intermediate and DerivedDataCache\n•  Godot: imported files and shader cache\n•  Android and Flutter: build files, but finished APK files stay\n•  Node.js: node_modules. Run npm install to get it back\n•  .NET and Rust: obj and debug builds\n\nScenes, scripts, assets and source files are never touched. The next opening or build takes longer and may need internet.\n\nSelect old projects ticks the ones nobody worked on for 90 days.");
            t("Settings", "Dark look and protected folders", (App.Store ? "" : "Desktop icon: puts " + App.Name + " on the desktop. " + Shortcut.Keys + " also opens it from anywhere.\n\n") + "Never touch these folders: add client work, backups or anything you want to be sure about. It is then left out of every page, and " + App.Name + " refuses to remove it.\n\nThe Windows folder, Program Files and your main personal folders are always refused.\n\nRun self-check in About tries the app on its own test files and shows whether everything works on this PC.");
            t("Free up space", "What fills your drive", "Measures the largest apps, app data and folders on the Windows drive and gives advice for each.\n\nSelect a row, then use the button at the bottom right. It takes you to the right page or opens the folder.\n\nDo not delete folders named Microsoft, Packages or Windows by hand.");
            t("Large files and Downloads", "Find, move or remove", "Large files: set the size and the number of days, then choose Find files. On the Windows drive only your own folders are searched. On other drives everything is searched except installed apps, games and Unity Library folders.\n\nMove to another drive: each copy is checked before the original is removed. Files go to a folder named Moved by " + App.Name + ".\n\nDownloads: filter by setup files, archives, videos or age. Folders move with everything inside them.");
            t("Duplicate files", "Identical copies", "Files are compared byte for byte, not by name. One copy of every file is always kept and cannot be ticked.\n\nUnity and git projects are skipped, because they need their own copies.\n\nLeave copies that you keep on purpose, such as backups.");
            t("Folder sizes", "Look inside a drive", "Choose Measure folders. Double-click a folder to go inside and use Up one folder to go back.\n\nThis page only shows sizes. It never deletes anything.");
            if (App.Store) t("Apps", "What is installed", "Shows installed apps with their size, and which ones are running or start with the PC.\n\nTo remove an app, select it and choose Uninstall in Settings. Windows Settings opens, where you can uninstall it safely.");
            if (App.Store) t("Startup", "What starts with the PC", "Shows the apps that start by themselves and what each one is for.\n\nChoose Change in Windows Settings to turn one off. The app still opens when you click it.\n\nKeep security programs and your browser's updater on.");
            else
            {
                t("Apps", "Complete uninstall", "Select an app and choose Uninstall. Its own uninstaller opens first. After that, leftover folders, shortcuts and registry entries are listed, and you choose what to remove.\n\nFolders go to the Recycle Bin. Registry entries are backed up first.\n\nIf its uninstaller does nothing, choose It does not work. " + App.Name + " can then remove the app by force.\n\nDo not uninstall drivers, Visual C++ or .NET. Other apps need them.");
                t("Startup", "Faster start of the PC", "Suggested items are ticked for you. Nothing is uninstalled, and you can turn every item back on.\n\nKeep updaters for your browser on. They install security fixes.");
                t("Tools", "Repair and schedule", "Start and shutdown times shows what Windows measured on each day, and which programs were slow.\n\nCreate a restore point before you repair or change something.\n\nRepair Windows files can take 45 minutes. Let the running step finish.\n\nClean junk when the PC starts removes temp and crash files five minutes after you sign in.");
            }
            t("Memory", "Close what you do not need", "Tick programs and choose Close. Save your work in them first.\n\nPrograms that belong to Windows and security programs cannot be ticked.\n\nMemory in use is not a problem by itself. Close programs only when the PC feels slow.");
            t("Common questions", "Quick answers", "Why was a browser skipped?\nIt was open, or still running in the background. Choose Close it and clean when " + App.Name + " asks.\n\nWhy were some files skipped?\nAnother program was using them. They are left alone.\n\nWhy does the junk come back?\nApps and browsers make new temp files as you use them. Cleaning once or twice a month is enough.\n\nWill my PC become much faster?\nFree space helps when the drive is nearly full. On a PC with plenty of free space you may notice little difference.\n\nCan I stop a task?\nYes. Choose Stop. What was already deleted stays deleted.");
            return l;
        }

        public const string Privacy = "Sweepora works on this PC only.\n\n•  It reads file names, sizes and dates to find what can be cleaned. It reads file contents only to compare duplicates and to check files it moves.\n•  It does not collect, send or sell any information. There is no account, no advertising and no tracking.\n•  It keeps one activity history on this PC, with the names of files it removed or moved. Uninstalling the Store version removes it.";
    }

    public class HelpPage : Panel
    {
        readonly RowList list = new RowList { Dock = DockStyle.Left }; readonly RichTextBox text = new RichTextBox(); bool shown;
        public HelpPage()
        {
            Dock = DockStyle.Fill; BackColor = Theme.Paper; list.Width = Theme.S(250); list.AccessibleName = "Help topics";
            text.Dock = DockStyle.Fill; text.ReadOnly = true; text.BorderStyle = BorderStyle.None; text.BackColor = Theme.Paper; Theme.Scroll(text); text.DetectUrls = false; text.ScrollBars = RichTextBoxScrollBars.Vertical; text.AccessibleName = "Help text"; text.TabStop = true;
            var frame = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(28), Theme.S(4), 0, Theme.S(8)), BackColor = Theme.Paper }; frame.Controls.Add(text); Controls.Add(frame); Controls.Add(list);
            list.Changed += (s, e) => { if (list.Selected != null) Open((HelpTopic)list.Selected.Tag); };
            list.SetRows(HelpText.Topics().Select(t => new Row { Title = t.Title, Sub = t.Sub, Tag = t })); list.Select(0);
            text.VisibleChanged += (s, e) => { if (!shown && text.Visible && text.IsHandleCreated) { shown = true; text.BeginInvoke(new Action(() => { if (list.Selected != null) Open((HelpTopic)list.Selected.Tag); })); } };   // styles set before the first showing are lost
        }
        void Open(HelpTopic t)
        {
            text.Clear(); Put(t.Title + "\n", Theme.Title, Theme.Ink); Put("\n", Theme.Small, Theme.Ink);
            foreach (var line in t.Body.Split('\n')) { bool q = line.EndsWith("?") || line.EndsWith("permanently:") || line.EndsWith("restore it:"); Put(line + "\n", q ? Theme.Strong : Theme.Body, q ? Theme.Ink : Theme.Muted); }
            text.SelectionStart = 0; text.SelectionLength = 0; text.ScrollToCaret();
        }
        void Put(string s, Font f, Color c) { text.SelectionStart = text.TextLength; text.SelectionLength = 0; text.SelectionFont = f; text.SelectionColor = c; text.AppendText(s); }
    }

    // ---------- About ----------

    public class AboutPage : Panel
    {
        public AboutPage()
        {
            Dock = DockStyle.Fill; BackColor = Theme.Paper; AutoScroll = true;
            var logo = new Canvas { BackColor = Theme.Paper }; logo.SetBounds(0, Theme.S(8), Theme.S(84), Theme.S(84)); logo.Paint += (s, e) => { e.Graphics.Clear(Theme.Paper); Logo.Draw(e.Graphics, 0, 0, Theme.S(82), Theme.Dark ? Theme.NavActive : Theme.NeelDeep); }; Controls.Add(logo);
            int x = Theme.S(106); Put(App.Name, Theme.Big, Theme.Ink, x, Theme.S(8), Theme.S(500)); Put("Version " + App.Version + (App.Store ? "" : ", PC edition with admin tools"), Theme.Body, Theme.Muted, x, Theme.S(44), Theme.S(500)); Put("Made by " + App.Maker, Theme.Body, Theme.Muted, x, Theme.S(66), Theme.S(500));
            int y = Theme.S(116), w = Theme.S(680);
            y = Block("What it does", "Finds junk, large files and duplicates, shows what fills your drives, and removes only what you choose.", y, w);
            y = Block("Privacy", App.Store ? "Works on this PC only. No account, no ads, and nothing is sent anywhere. The activity history stays on this PC." : "No account, no ads, and nothing about you is sent anywhere. Only App updates goes online, through Microsoft winget. The activity history stays on this PC.", y, w);
            if (App.SupportEmail != "") y = Block("Support", App.SupportEmail, y, w);
            if (App.PrivacyUrl != "") y = Block("Privacy policy", App.PrivacyUrl, y, w);
            y = Block("Good to know", "Provided as is, without warranty. Keep a backup of files you cannot lose.\nWindows, Microsoft Edge, Google Chrome, Unity and other names belong to their owners. " + App.Name + " is not connected with them.", y, w);
            Block("Copyright", "© 2026 " + App.Maker, y, w);
        }
        class Canvas : Panel { public Canvas() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); } }
        int Put(string s, Font f, Color c, int x, int y, int w)
        {
            int h = TextRenderer.MeasureText(s, f, new Size(w, 9999), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + Theme.S(4);
            var l = new Label { Text = s, Font = f, ForeColor = c, UseMnemonic = false, BackColor = Theme.Paper }; l.SetBounds(x, y, w, h); Controls.Add(l); return y + h;
        }
        int Block(string head, string body, int y, int w) { y = Put(head, Theme.Strong, Theme.Ink, 0, y, w); return Put(body, Theme.Body, Theme.Muted, 0, y, w) + Theme.S(12); }

        public static string Details() { return App.Name + " " + App.Version + (App.Store ? " (Store)" : " (PC)") + "\r\n" + Environment.OSVersion + (Environment.Is64BitOperatingSystem ? ", 64-bit" : ", 32-bit") + "\r\n.NET " + Environment.Version + "\r\nScale " + (int)(Theme.K * 100) + "%"; }
    }

    // The history inside the app: a Store app keeps its data where other programs cannot open it.
    public class TextDialog : Form
    {
        public TextDialog(string title, string body, bool end) : this(title, body, end, false) { }
        public TextDialog(string title, string body, bool end, bool wide) : this(title, body, end, wide, null, null) { }
        // extra: a second button beside Close
        public TextDialog(string title, string body, bool end, bool wide, string extra, Action click)
        {
            Theme.TitleBar(this); Text = App.Name; ShowIcon = ShowInTaskbar = MinimizeBox = false; StartPosition = FormStartPosition.CenterParent; BackColor = Theme.Paper; AutoScaleMode = AutoScaleMode.None; ClientSize = new Size(Theme.S(780), Theme.S(540)); MinimumSize = new Size(Theme.S(480), Theme.S(320)); Padding = new Padding(Theme.S(24), Theme.S(18), Theme.S(24), 0);
            var h = new Label { Text = title, Font = Theme.Title, ForeColor = Theme.Ink, Dock = DockStyle.Top, Height = Theme.S(38) };
            var t = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = !end && !wide, BorderStyle = BorderStyle.None, BackColor = Theme.Hover, ForeColor = Theme.Ink, Font = Theme.Body, Dock = DockStyle.Fill, MaxLength = 0, Text = body.Replace("\r\n", "\n").Replace("\n", "\r\n") };
            var f = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = Theme.S(66), Padding = new Padding(0, Theme.S(14), 0, 0) }; var ok = new FlatButton("Close", true, null) { DialogResult = DialogResult.OK }; f.Controls.Add(ok); Theme.Scroll(t); if (extra != null) f.Controls.Add(new FlatButton(extra, false, (s, e) => { try { click(); } catch (Exception) { } }));
            Controls.Add(t); Controls.Add(h); Controls.Add(f); CancelButton = ok; Shown += (s, e) => { t.SelectionStart = end ? t.TextLength : 0; t.SelectionLength = 0; t.ScrollToCaret(); ok.Focus(); };
        }
        public static void History(IWin32Window o)
        {
            string s = ""; try { if (File.Exists(App.LogFile)) { var l = File.ReadAllLines(App.LogFile); s = string.Join("\n", l.Skip(Math.Max(0, l.Length - 3000)).ToArray()); } } catch (Exception) { }
            using (var d = new TextDialog("Activity history", s == "" ? "Nothing yet. What you clean, move or change is listed here." : s, true, false, "Open Recycle Bin", () => Process.Start("explorer.exe", "shell:RecycleBinFolder"))) d.ShowDialog(o);
        }
        public static void Privacy(IWin32Window o) { using (var d = new TextDialog("Privacy", HelpText.Privacy + (App.Store ? "" : "\n•  App updates in this PC edition uses Microsoft winget, which contacts its online app list."), false)) d.ShowDialog(o); }
    }
}
