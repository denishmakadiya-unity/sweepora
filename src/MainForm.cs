using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace CDriveCleaner
{
    public class MainForm : Form
    {
        const int HEALTH = 0, SPACE = 1, JUNK = 2, DEV = 3, FILES = 4, DOWN = 5, COPIES = 6, FOLDERS = 7, APPS = 8, START = 9, UPDATES = 10, MEM = 11, HEAT = 12, TOOLS = 13, SETTINGS = 14, HELP = 15, ABOUT = 16, PAGES = 17;
        static bool Has(int p) { return !App.Store || !(p == UPDATES || p == HEAT || p == TOOLS); }
        static bool Ticks(int p) { return p == HEALTH || p == JUNK || p == DEV || p == FILES || p == DOWN || p == COPIES || p == UPDATES || p == MEM || p == START && !App.Store; }
        static bool ByDrive(int p) { return (p <= APPS && p != DOWN && p != SPACE) || p == TOOLS; }
        readonly NavItem[] nav = new NavItem[PAGES];
        readonly RowList[] lists = new RowList[PAGES];
        readonly Panel[] pages = new Panel[PAGES];
        readonly FlowLayoutPanel[] actions = new FlowLayoutPanel[PAGES];
        readonly SpaceHeader head = new SpaceHeader();
        readonly BusyLine line = new BusyLine();
        readonly Label status = new Label();
        readonly Panel footer = new Panel();
        readonly FlatButton cancel; FlatButton clean, cleanDev, seeFiles, seeDev, recycle, copies, removeDown, moveFiles, act, diskClean, pickOld, dropFolder, openFolder, up, fix, look, toggle, turnOn, update, runTool, uninstall, close;
        readonly NumericUpDown minMb = new NumericUpDown(), minDays = new NumericUpDown(), copyMb = new NumericUpDown();
        readonly Label where = new Label(); List<FolderNode> tree = new List<FolderNode>(); FolderNode at;
        readonly TextBox search = new TextBox(); readonly Pick filter = new Pick(), downFilter = new Pick(), devFilter = new Pick(); List<JunkItem> allDev = new List<JunkItem>(); SettingsPage settings; List<BigFile> allDown = new List<BigFile>();
        readonly System.Windows.Forms.Timer ramTimer = new System.Windows.Forms.Timer { Interval = 2000 };
        readonly FlowLayoutPanel driveBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 0 };
        List<DriveEntry> drives = new List<DriveEntry>(); string picked = Native.SystemDrive;   // "" = all drives
        bool drivesChanged;
        List<AppEntry> allApps = new List<AppEntry>();
        readonly ProgressView view = new ProgressView(); Panel main; Action onDone;
        readonly HeatChart chart = new HeatChart(); List<HeatReading> heat = new List<HeatReading>(); bool heatRead, reading;
        volatile bool stop; bool busy; int page;

        // Data sources; the UI preview used in development replaces these.
        protected virtual List<DriveEntry> FindDrives() { return Core.Drives(); }
        protected virtual long[] Ram() { var m = new Native.MemStatus(); return Native.GlobalMemoryStatusEx(m) ? new[] { (long)m.Total, (long)m.Free } : null; }
        // Project and temp folders found by the full search, kept until "Scan again" so later scans stay quick.
        readonly Dictionary<string, List<JunkItem>> deep = new Dictionary<string, List<JunkItem>>();
        protected virtual List<JunkItem> SearchDrive(string root) { return DriveJunk.ForDrive(root, AppFolders(), () => stop); }
        List<JunkItem> WithDeep(List<string> roots, bool search)
        {
            var l = new List<JunkItem>();
            if (search) for (int i = 0; i < roots.Count && !stop; i++) if (!deep.ContainsKey(roots[i])) { Track.Go(i + 1, roots.Count, "Searching " + roots[i] + " for project caches and temp files", true); var f = SearchDrive(roots[i]); if (!stop) deep[roots[i]] = f; else l.AddRange(f); }
            foreach (var r in roots) if (deep.ContainsKey(r)) l.AddRange(deep[r]);
            for (int i = 0; i < l.Count && !stop; i++) { Track.Go(i + 1, l.Count, "Measuring " + l[i].Name); l[i].Size = Core.Measure(l[i], () => stop); }
            return l;
        }
        bool DeepDone() { return Roots().All(deep.ContainsKey); }

        protected virtual List<JunkItem> FindJunk(List<string> roots) { var l = Core.JunkList(roots); for (int i = 0; i < l.Count && !stop; i++) { var j = l[i]; Track.Go(i + 1, l.Count, j.Name); j.Size = Core.Measure(j, () => stop); } return l; }
        protected virtual List<BigFile> FindFiles(List<string> roots, long min, int days) { Track.Go(1, 1, "Searching " + string.Join(", ", roots.ToArray()), true); return Core.FindBig(roots.SelectMany(r => Core.SearchRoots(r)), min, days, () => stop, AppFolders()); }
        List<string> AppFolders() { return allApps.Where(a => a.Folder != null).Select(a => a.Folder).ToList(); }
        protected virtual List<List<BigFile>> FindCopies(List<string> roots, long min) { return Deep.Duplicates(roots.SelectMany(r => Core.SearchRoots(r)), min, AppFolders(), () => stop); }
        protected virtual List<FolderNode> FindFolders(List<string> roots) { return roots.Select((r, i) => { Track.Go(i + 1, roots.Count, "Measuring " + r); return Deep.Measure(r, () => stop); }).ToList(); }
        protected virtual bool StartUninstall(AppEntry a) { Track.Go(1, 1, "Waiting for its uninstaller. Finish the window it opened", true); return Deep.WaitGone(a, Core.Uninstall(a), () => stop); }
        protected virtual List<Leftover> FindLeft(AppEntry a, bool dead) { Track.Go(1, 1, "Searching app folders, shortcuts and the registry", true); return Deep.Find(a, dead, () => stop); }
        protected virtual string WhyNotForce(AppEntry a) { return Deep.WhyNotForce(a, allApps); }
        protected virtual List<Leftover> FindForce(AppEntry a) { Track.Go(1, 2, "Stopping " + a.Name, true); Deep.StopAll(a.Folder); Track.Go(2, 2, "Listing its files, shortcuts, services and registry entries", true); return Deep.Find(a, true, () => stop, true); }
        protected virtual List<Issue> FindHealth(List<DriveEntry> d) { return Pro.Health(d, JUNK, FILES, DOWN, START, HEAT, App.Store ? -1 : TOOLS, () => stop); }
        protected virtual string DownloadsPath { get { return Core.DownloadsFolder(); } }
        protected virtual List<BigFile> FindDownloads() { Track.Go(1, 1, "Reading " + DownloadsPath); return Core.Downloads(DownloadsPath, () => stop); }
        protected virtual List<SpaceItem> FindSpace() { return Space.Find(Native.SystemDrive, 300L << 20, () => stop); }
        protected virtual List<HeatReading> ReadHeat() { return Heat.Read(); }
        protected virtual bool OfferAuto() { return !App.Store && Environment.OSVersion.Platform == PlatformID.Win32NT; }
        protected virtual List<StartItem> FindStart() { return Pro.Startup(); }
        protected virtual List<SelfCheck.Result> FindCheck() { return SelfCheck.Run(() => stop); }
        protected virtual List<UpdateItem> FindUpdates() { return Pro.Updates(() => stop); }
        protected virtual List<Tool> FindTools(string drive) { return Pro.Tools(drive); }
        protected virtual List<AppEntry> FindApps() { return Core.Apps(); }
        protected virtual List<MemEntry> FindMemory() { return Core.Memory(); }

        public MainForm()
        {
            Text = App.Name; AutoScaleMode = AutoScaleMode.None; Font = Theme.Body; BackColor = Theme.Paper;
            ClientSize = new Size(Theme.S(1040), Theme.S(680)); MinimumSize = new Size(Theme.S(940), Theme.S(680)); StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }
            cancel = new FlatButton("Stop", false, (s, e) => { if (onDone != null) { var d = onDone; onDone = null; d(); return; } stop = true; status.Text = "Stopping..."; });

            BuildPages();
            main = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(32), Theme.S(24), Theme.S(32), 0) };
            var body = new Panel { Dock = DockStyle.Fill };
            foreach (var p in pages) body.Controls.Add(p);
            head.Dock = DockStyle.Top; head.Height = Theme.S(114);
            main.Controls.Add(body); main.Controls.Add(head); main.Controls.Add(driveBar);
            driveBar.Resize += (s, e) => FitDrives();
            Controls.Add(main); Controls.Add(view); Controls.Add(BuildFooter()); Controls.Add(BuildSidebar());

            ramTimer.Tick += (s, e) => { if (busy) return; if (page == HEAT) TickHeat(); if (page == MEM) UpdateHead(); else UpdateRam(); }; ramTimer.Start();
            FormClosing += (s, e) => { stop = true; if (busy && onDone == null && e.CloseReason == CloseReason.UserClosing) { stop = true; e.Cancel = true; status.Text = "Stopping the current task. Close the window after it stops."; } };
            if (Environment.OSVersion.Platform == PlatformID.Win32NT) HandleCreated += (s, e) => { if (!listening) { listening = true; App.Listen(this); if (!App.Store) Shortcut.Follow(); } };
            Shown += (s, e) =>
            {
                if (App.Back != null) { App.Back = null; LoadDrives(); ResetFiles(); LoadApps(null, () => UpdateHead()); return; }   // only the colours changed
                if (Welcome()) AskDialog.Tell(this, "Welcome to " + App.Name, "Find junk, large files and duplicates, and see what fills your drives. Nothing is removed until you choose it and confirm.\n\nClean junk deletes files permanently. Large files, downloads and duplicates go to the Recycle Bin.\n\nThe first check starts now and only looks. Help is at the bottom left, or press F1.", "Start");
                LoadAll();
            };
            if (App.Back != null) { StartPosition = FormStartPosition.Manual; Bounds = App.Back.Item1; if (App.Back.Item2) WindowState = FormWindowState.Maximized; nav[HEALTH].Sub = "Check again"; Go(SETTINGS); } else Go(HEALTH);
        }

        bool listening;
        void Recolour()
        {
            bool was = Theme.Dark; Theme.Choose(); if (was == Theme.Dark || busy) return;
            App.Back = Tuple.Create(WindowState == FormWindowState.Normal ? Bounds : RestoreBounds, WindowState == FormWindowState.Maximized); App.Reopen = true; BeginInvoke((Action)Close);
        }

        // Asked once. The icon can be added or removed later in Settings.
        void AskIcon()
        {
            if (busy || Prefs.AskedIcon || Shortcut.Exists) return; Prefs.AskedIcon = true; Prefs.Save();
            if (AskDialog.Ask(this, "Put " + App.Name + " on the desktop?", "Adds an icon to your desktop. " + Shortcut.Keys + " also opens it from anywhere.\n\nYou can remove it later in Settings.", "Add icon", false, "Not now")) { status.Text = Shortcut.Make() ? "The icon is on your desktop" : "The icon could not be added"; settings.IconText(); }
        }

        protected virtual bool Welcome() { return App.FirstRun(); }
        protected override bool ProcessCmdKey(ref Message msg, Keys k) { if (k == Keys.F1 && !busy) { Go(HELP); return true; } return base.ProcessCmdKey(ref msg, k); }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { int c = Theme.Side.R | Theme.Side.G << 8 | Theme.Side.B << 16, w = 0xFFFFFF; Native.DwmSetWindowAttribute(Handle, 35, ref c, 4); Native.DwmSetWindowAttribute(Handle, 36, ref w, 4); }
            catch (Exception) { }   // Windows 11 only: title bar matches the sidebar
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x219 && IsHandleCreated && drives.Count > 0) { drivesChanged = true; if (!busy) BeginInvoke((Action)CheckDrives); }   // USB in or out
        }

        // ---------- Drives ----------

        List<DriveEntry> Picked() { return drives.Where(d => picked == "" || d.Root == picked).ToList(); }
        List<string> Roots() { return Picked().Select(d => d.Root).ToList(); }
        string DriveText { get { return picked == "" ? "all drives" : PickedName; } }
        string PickedName { get { return picked == "" ? "All drives" : picked.TrimEnd('\\'); } }

        void LoadDrives()
        {
            drivesChanged = false; drives = FindDrives();
            if (picked != "" && !drives.Any(d => d.Root == picked) && drives.Count > 0) picked = drives[0].Root;
            driveBar.SuspendLayout();
            foreach (var c in driveBar.Controls.Cast<Control>().ToList()) { driveBar.Controls.Remove(c); c.Dispose(); }
            if (drives.Count > 1)
            {
                foreach (var d in drives) AddChip(d.Root, d.Name + (d.Label != "" ? " " + d.Label : ""), d.Total, d.Free);
                AddChip("", "All drives", drives.Sum(d => d.Total), drives.Sum(d => d.Free));
            }
            driveBar.ResumeLayout(); FitDrives();
        }

        void AddChip(string root, string title, long total, long free)
        {
            driveBar.Controls.Add(new DriveChip(root, title, Core.Human(free) + " free", total > 0 ? (total - free) / (double)total : 0, (s, e) => PickDrive(root)) { Active = root == picked });
        }

        void FitDrives()
        {
            int n = driveBar.Controls.Count, per = Math.Max(1, driveBar.Width / Theme.S(152)), rows = (n + per - 1) / per;
            int h = !ByDrive(page) || n == 0 ? 0 : rows * Theme.S(66) + Theme.S(8);
            if (driveBar.Height != h) driveBar.Height = h;
        }

        protected void SetPick(string root) { if (root != null) picked = root; else if (drives.Count == 0) { var f = FindDrives().FirstOrDefault(d => d.IsSystem); if (f != null) picked = f.Root; } }

        public void PickDrive(string root)
        {
            if (busy || root == picked) return;
            picked = root; foreach (var c in driveBar.Controls.OfType<DriveChip>()) c.Active = c.Key == picked;
            DriveSwitched();
        }

        void DriveSwitched()
        {
            lists[JUNK].EmptyText = "Looking for junk..."; lists[JUNK].SetRows(new Row[0]); allDev.Clear(); lists[DEV].SetRows(new Row[0]); nav[DEV].Sub = "Not searched yet"; ResetFiles(); FillApps(); lists[HEALTH].SetRows(new Row[0]); nav[HEALTH].Sub = "Check again"; if (page == HEALTH) ScanJunk(null, () => ScanHealth(null)); else if (page == TOOLS) ScanJunk(null, () => LoadTools(null)); else ScanJunk(null);
        }

        void ResetFiles()
        {
            bool win = Picked().Any(d => d.IsSystem), other = Picked().Any(d => !d.IsSystem); var sys = drives.FirstOrDefault(d => d.IsSystem);
            lists[FILES].EmptyText = (win ? (other && sys != null ? sys.Name + ": " : "") + "Desktop, Documents, Downloads, Videos, Pictures and Music" : "") + (win && other ? ",\nand the whole of your other drives. Choose \"Find files\" to start." : win ? ".\nChoose \"Find files\" to look for large old files." : "Searches the whole of " + PickedName + ".\nChoose \"Find files\" to look for large old files.");
            if (other) lists[FILES].EmptyText += "\nInstalled apps, games and Unity Library folders are skipped.";
            lists[FILES].SetRows(new Row[0]); nav[FILES].Sub = nav[COPIES].Sub = "Not searched yet"; nav[FOLDERS].Sub = "Not measured yet";
            lists[COPIES].EmptyText = "Choose \"Find duplicates\" to look for identical files.\nOne copy is always kept. Unity and git project folders are skipped."; lists[COPIES].SetRows(new Row[0]);
            tree.Clear(); at = null; up.Enabled = false; where.Text = PickedName; lists[FOLDERS].EmptyText = "See which folders take the most space on " + DriveText + ".\nChoose \"Measure folders\" to start."; lists[FOLDERS].SetRows(new Row[0]);
        }

        void CheckDrives()
        {
            if (busy || !drivesChanged) return;
            string before = string.Join("|", drives.Select(d => d.Root).ToArray()), was = picked; LoadDrives();
            if (before == string.Join("|", drives.Select(d => d.Root).ToArray())) return;
            if (was != picked || picked == "") DriveSwitched(); else UpdateHead();
        }

        // ---------- Layout ----------

        Control BuildSidebar()
        {
            var p = new Panel { Dock = DockStyle.Left, Width = Theme.S(224), BackColor = Theme.Side };
            var mark = new Panel { BackColor = Theme.Side }; mark.SetBounds(Theme.S(22), Theme.S(16), Theme.S(34), Theme.S(34)); mark.Paint += (s, e) => Logo.Draw(e.Graphics, 0, 0, Theme.S(32), Theme.NavActive); p.Controls.Add(mark);
            var t = new Label { Text = App.Name, Font = Theme.Title, ForeColor = Color.White, BackColor = Theme.Side }; t.SetBounds(Theme.S(62), Theme.S(20), Theme.S(150), Theme.S(28)); p.Controls.Add(t);
            var names = new[] { "Health check", "Free up space", "Clean junk", "Projects", "Large files", "Downloads", "Duplicate files", "Folder sizes", "Apps", "Startup", "App updates", "Memory", "Temperature", "Tools", "Settings", "Help", "About" }; int row = 0, step = Theme.S(App.Store ? 47 : 41);
            for (int i = 0; i < PAGES; i++)
            {
                int n = i; nav[i] = new NavItem(names[i], (Glyph)i, (s, e) => Go(n)) { TabIndex = i };
                if (i >= SETTINGS) { nav[i].Compact = true; nav[i].SetBounds(Theme.S(i == SETTINGS ? 6 : i == HELP ? 88 : 150), p.Height - Theme.S(40), Theme.S(i == SETTINGS ? 80 : i == HELP ? 60 : 68), Theme.S(32)); nav[i].Anchor = AnchorStyles.Left | AnchorStyles.Bottom; }
                else if (Has(i)) nav[i].SetBounds(Theme.S(12), Theme.S(60) + row++ * step, Theme.S(200), Theme.S(App.Store ? 44 : 40));
                if (Has(i)) p.Controls.Add(nav[i]);
            }
            nav[HEALTH].Sub = "Checking"; nav[START].Sub = "Not checked yet"; nav[UPDATES].Sub = "Not checked yet"; nav[TOOLS].Sub = "Repair and privacy"; nav[JUNK].Sub = "Not scanned yet"; nav[FILES].Sub = "Not searched yet"; nav[COPIES].Sub = "Not searched yet"; nav[FOLDERS].Sub = "Not measured yet"; nav[APPS].Sub = "Loading"; nav[MEM].Sub = "What is using RAM";
            nav[DOWN].Sub = "Not checked yet"; nav[DEV].Sub = "Unity, Android, web"; nav[HEAT].Sub = "How hot is the PC"; nav[SPACE].Sub = "See what fills the PC"; nav[HEALTH].Active = true; return p;
        }

        Control BuildFooter()
        {
            footer.Dock = DockStyle.Bottom; footer.Height = Theme.S(70); footer.BackColor = Theme.Paper;
            line.Dock = DockStyle.Top; line.Height = Math.Max(2, Theme.S(2));
            status.Dock = DockStyle.Fill; status.ForeColor = Theme.Muted; status.TextAlign = ContentAlignment.MiddleLeft; status.AutoEllipsis = true; status.UseMnemonic = false; status.Padding = new Padding(Theme.S(30), 0, 0, 0);
            cancel.Visible = false; cancel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            footer.Controls.Add(status);
            foreach (var a in actions) footer.Controls.Add(a);
            footer.Controls.Add(line); footer.Controls.Add(cancel); cancel.BringToFront();
            footer.Resize += (s, e) => PlaceCancel();
            return footer;
        }

        static FlowLayoutPanel Actions(params Control[] c)
        {
            var f = new FlowLayoutPanel { Dock = DockStyle.Right, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, AutoSize = true, Padding = new Padding(0, Theme.S(15), Theme.S(32), 0), Visible = false };
            f.Controls.AddRange(c); return f;
        }

        static Label Lbl(string t) { return new Label { Text = t, AutoSize = true, ForeColor = Theme.Muted, Font = Theme.Body, Margin = new Padding(0, Theme.S(9), Theme.S(8), 0) }; }
        static FlowLayoutPanel Filters(params Control[] c)
        {
            var f = new FlowLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(52), WrapContents = false, Padding = new Padding(0, Theme.S(2), 0, 0) };
            f.Controls.AddRange(c); return f;
        }

        void BuildPages()
        {
            for (int i = 0; i < PAGES; i++)
            {
                lists[i] = new RowList { Dock = DockStyle.Fill, Checkable = Ticks(i), ToggleOnClick = i == UPDATES || i == MEM };
                pages[i] = new Panel { Dock = DockStyle.Fill, Visible = i == HEALTH }; pages[i].Controls.Add(lists[i]);
                lists[i].Changed += (s, e) => { if (!busy) SelectionChanged(); };
            }
            lists[JUNK].AccessibleName = "Junk"; lists[FILES].AccessibleName = "Large files"; lists[COPIES].AccessibleName = "Duplicate files"; lists[FOLDERS].AccessibleName = "Folder"; lists[APPS].AccessibleName = "Apps"; lists[MEM].AccessibleName = "Programs";
            lists[JUNK].EmptyText = "Looking for junk...";
            lists[FILES].EmptyText = "Choose \"Find files\" to look for large old files.";
            lists[APPS].EmptyText = "No apps match this drive and filter.";
            lists[MEM].EmptyText = "Loading programs...";
            lists[HEALTH].AccessibleName = "Health check"; lists[START].AccessibleName = "Startup"; lists[UPDATES].AccessibleName = "App updates"; lists[TOOLS].AccessibleName = "Tools";
            lists[HEALTH].EmptyText = "Checking your PC"; lists[START].EmptyText = "Loading startup items"; lists[UPDATES].EmptyText = "Choose \"Check for updates\" to see which apps have a new version.\nUses Microsoft winget and needs internet.";
            lists[JUNK].Activated += (s, e) => ViewFiles(); lists[DEV].Activated += (s, e) => ViewFiles(); lists[HEALTH].Activated += (s, e) => LookIssue(); lists[TOOLS].Activated += (s, e) => RunTool();
            lists[FILES].Activated += (s, e) => ShowFile(); lists[COPIES].Activated += (s, e) => ShowFile(); lists[FOLDERS].Activated += (s, e) => EnterFolder();
            copyMb.Minimum = 1; copyMb.Maximum = 100000; copyMb.Value = 5;

            minMb.Minimum = 1; minMb.Maximum = 100000; minMb.Value = 100; minDays.Maximum = 3650; minDays.Value = 90;
            foreach (var c in new Control[] { minMb, minDays, copyMb, search, filter, downFilter, devFilter }) Theme.Field(c);
            foreach (var n in new[] { minMb, minDays, copyMb }) { n.Width = Theme.S(76); n.Font = Theme.Body; n.Margin = new Padding(0, Theme.S(6), Theme.S(18), 0); }
            minMb.AccessibleName = "Larger than (MB)"; minDays.AccessibleName = "Not used for (days)";
            pages[FILES].Controls.Add(Filters(Lbl("Larger than (MB)"), minMb, Lbl("Not used for (days)"), minDays, new FlatButton("Find files", false, (s, e) => ScanFiles()) { Margin = Padding.Empty }));

            pages[COPIES].Controls.Add(Filters(Lbl("Larger than (MB)"), copyMb, new FlatButton("Find duplicates", false, (s, e) => ScanCopies()) { Margin = Padding.Empty }));
            up = new FlatButton("Up one folder", false, (s, e) => { if (at != null) ShowFolder(at.Parent); }) { Margin = Padding.Empty, Enabled = false };
            where.AutoSize = true; where.ForeColor = Theme.Muted; where.UseMnemonic = false; where.Margin = new Padding(Theme.S(14), Theme.S(9), 0, 0);
            pages[FOLDERS].Controls.Add(Filters(up, where)); copyMb.AccessibleName = "Larger than (MB)";

            lists[DOWN].AccessibleName = "Downloads"; lists[DOWN].EmptyText = "Nothing to show here."; lists[DOWN].Activated += (s, e) => ShowFile();
            downFilter.DropDownStyle = ComboBoxStyle.DropDownList; downFilter.Font = Theme.Body; downFilter.Width = Theme.S(260); downFilter.Margin = new Padding(0, Theme.S(6), Theme.S(18), 0); downFilter.AccessibleName = "Which downloads to show";
            downFilter.Items.AddRange(new object[] { "All downloads", "Setup files (exe, msi, iso)", "Archives (zip, rar)", "Videos", "Unfinished downloads", "Older than 30 days" }); downFilter.SelectedIndex = 0; downFilter.SelectedIndexChanged += (s, e) => FillDownloads();
            pages[DOWN].Controls.Add(Filters(Lbl("Show"), downFilter));

            lists[DEV].AccessibleName = "Projects"; lists[DEV].EmptyText = "Looking for projects...";
            devFilter.DropDownStyle = ComboBoxStyle.DropDownList; devFilter.Font = Theme.Body; devFilter.Width = Theme.S(260); devFilter.Margin = new Padding(0, Theme.S(6), Theme.S(18), 0); devFilter.AccessibleName = "Which projects to show";
            devFilter.Items.AddRange(new object[] { "Everything", "Not used for 30 days", "Not used for 90 days", "Not used for 1 year", "Shared caches" }); devFilter.SelectedIndex = 0; devFilter.SelectedIndexChanged += (s, e) => FillDev();
            pages[DEV].Controls.Add(Filters(Lbl("Show"), devFilter));

            filter.DropDownStyle = ComboBoxStyle.DropDownList; filter.Font = search.Font = Theme.Body; filter.Width = Theme.S(230); filter.Margin = new Padding(0, Theme.S(6), Theme.S(18), 0);
            filter.Items.AddRange(new object[] { "All apps", "Running now", "Start with the PC", "Not opened for 90 days" }); filter.SelectedIndex = 0;
            filter.AccessibleName = "Which apps to show"; search.AccessibleName = "Search by name";
            filter.SelectedIndexChanged += (s, e) => FillApps(); search.TextChanged += (s, e) => FillApps(); search.Width = Theme.S(200); search.Margin = new Padding(0, Theme.S(6), 0, 0);
            pages[APPS].Controls.Add(Filters(Lbl("Show"), filter, Lbl("Name"), search));

            pages[HELP].Controls.Clear(); pages[HELP].Controls.Add(new HelpPage()); pages[ABOUT].Controls.Clear(); pages[ABOUT].Controls.Add(new AboutPage());
            settings = new SettingsPage(); pages[SETTINGS].Controls.Clear(); pages[SETTINGS].Controls.Add(settings);
            settings.LookChanged += (s, e) => Recolour(); settings.Selection += (s, e) => dropFolder.Enabled = settings.CanRemove;
            settings.RulesChanged += (s, e) => { deep.Clear(); allDev.Clear(); foreach (int p in new[] { HEALTH, JUNK, DEV, FILES, DOWN, COPIES }) lists[p].SetRows(new Row[0]); nav[HEALTH].Sub = nav[JUNK].Sub = "Check again"; nav[DEV].Sub = nav[FILES].Sub = nav[COPIES].Sub = "Not searched yet"; status.Text = "Saved. The pages are checked again when you open them"; };
            dropFolder = new FlatButton("Remove from list", false, (s, e) => settings.RemoveSelected()) { Enabled = false }; actions[SETTINGS] = Actions(dropFolder, new FlatButton("Add folder", true, (s, e) => settings.Add(this)));
            actions[HELP] = Actions(new FlatButton("Activity history", false, (s, e) => TextDialog.History(this)));
            actions[ABOUT] = Actions(new FlatButton("Run self-check", false, (s, e) => Check()), new FlatButton("Copy details", false, (s, e) => { try { Clipboard.SetText(AboutPage.Details()); status.Text = "Copied. Paste it in a message to support"; } catch (Exception) { status.Text = "Could not copy, try again"; } }), new FlatButton("Privacy", false, (s, e) => TextDialog.Privacy(this)), new FlatButton("Activity history", false, (s, e) => TextDialog.History(this)));

            clean = new FlatButton("Clean", true, (s, e) => CleanJunk()); cleanDev = new FlatButton("Clean", true, (s, e) => CleanJunk()); seeFiles = new FlatButton("View files", false, (s, e) => ViewFiles()); seeDev = new FlatButton("View files", false, (s, e) => ViewFiles()); recycle = new FlatButton("Move to Recycle Bin", true, (s, e) => RecycleFiles());
            uninstall = new FlatButton(App.Store ? "Uninstall in Settings" : "Uninstall", true, (s, e) => { if (App.Store) Open("ms-settings:appsfeatures", ""); else UninstallApp(); }); close = new FlatButton("Close program", true, (s, e) => CloseProgram());
            fix = new FlatButton("Fix selected", true, (s, e) => FixIssues()); look = new FlatButton("Open details", false, (s, e) => LookIssue());
            toggle = new FlatButton("Turn off selected", true, (s, e) => StopStartup()); turnOn = new FlatButton("Turn back on", false, (s, e) => StartAgain()); update = new FlatButton("Update", true, (s, e) => UpdateApps()); runTool = new FlatButton("Run", true, (s, e) => RunTool());
            actions[HEALTH] = Actions(look, new FlatButton("Check again", false, (s, e) => ScanHealth(null)), fix);
            actions[START] = App.Store ? Actions(new FlatButton("Refresh", false, (s, e) => ScanStart(null)), new FlatButton("Change in Windows Settings", true, (s, e) => Open("ms-settings:startupapps", ""))) : Actions(new FlatButton("Refresh", false, (s, e) => ScanStart(null)), turnOn, new FlatButton("Select suggested", false, (s, e) => { foreach (var r in lists[START].Rows) r.Checked = !r.Locked && ((StartItem)r.Tag).Suggest; lists[START].Touch(); }), toggle);
            actions[UPDATES] = Actions(new FlatButton("Select all", false, (s, e) => lists[UPDATES].TickAll()), new FlatButton("Check for updates", false, (s, e) => ScanUpdates(null)), update);
            actions[TOOLS] = Actions(runTool);
            lists[HEAT].AccessibleName = "Temperature"; lists[HEAT].EmptyText = "Reading temperature..."; chart.Dock = DockStyle.Top; chart.Height = Theme.S(210); pages[HEAT].Controls.Add(chart);
            actions[HEAT] = Actions(new FlatButton("Close heavy programs", true, (s, e) => Go(MEM)));
            actions[JUNK] = Actions(diskClean = new FlatButton(App.Store ? "Windows storage" : "Windows Disk Cleanup", false, (s, e) => { if (App.Store) Open("ms-settings:storagesense", ""); else Open("cleanmgr.exe", "/d " + (picked == "" ? Native.SystemDrive : picked).TrimEnd('\\')); }), seeFiles, new FlatButton("Scan again", false, (s, e) => { foreach (var r in Roots()) deep.Remove(r); ScanJunk(null); }), clean);
            pickOld = new FlatButton("Select old projects", false, (s, e) => { var p = lists[DEV].Rows.Where(IsOld).ToList(); bool on = p.Any(r => !r.Checked); foreach (var r in p) r.Checked = on; lists[DEV].Touch(); });
            actions[DEV] = Actions(seeDev, pickOld, new FlatButton("Scan again", false, (s, e) => { foreach (var r in Roots()) deep.Remove(r); ScanJunk(null); }), cleanDev);
            moveFiles = new FlatButton("Move to another drive", false, (s, e) => MoveFiles());
            actions[FILES] = Actions(new FlatButton("Show in folder", false, (s, e) => ShowFile()), moveFiles, recycle);
            copies = new FlatButton("Remove copies", true, (s, e) => RecycleCopies()); openFolder = new FlatButton("Measure folders", true, (s, e) => ScanFolders());
            removeDown = new FlatButton("Move to Recycle Bin", true, (s, e) => RecycleDownloads());
            actions[DOWN] = Actions(new FlatButton("Show in folder", false, (s, e) => ShowFile()), new FlatButton("Select all shown", false, (s, e) => lists[DOWN].TickAll()), new FlatButton("Refresh", false, (s, e) => ScanDownloads(null)), removeDown);
            lists[SPACE].AccessibleName = "Free up space"; lists[SPACE].EmptyText = "Finds the biggest apps, app data and folders on your Windows drive\nand tells you what to do with each one. Choose \"Find what fills it\".";
            lists[SPACE].Activated += (s, e) => ActSpace(); act = new FlatButton("Find what fills it", true, (s, e) => ActSpace());
            actions[SPACE] = Actions(new FlatButton("Check again", false, (s, e) => ScanSpace()), new FlatButton("Open folder", false, (s, e) => { var r = lists[SPACE].Selected; if (r != null) Open("explorer.exe", "\"" + ((SpaceItem)r.Tag).Path + "\""); else status.Text = "Select an item first"; }), act);
            actions[COPIES] = Actions(new FlatButton("Show in folder", false, (s, e) => ShowFile()), new FlatButton("Select all copies", false, (s, e) => lists[COPIES].TickAll()), copies);
            actions[FOLDERS] = Actions(new FlatButton("Open in Explorer", false, (s, e) => { var n = lists[FOLDERS].Selected == null ? at : (FolderNode)lists[FOLDERS].Selected.Tag; if (n != null) Open("explorer.exe", "\"" + n.Path + "\""); }), openFolder);
            actions[APPS] = Actions(new FlatButton("Store apps", false, (s, e) => Open("ms-settings:appsfeatures", "")) { Visible = !App.Store }, new FlatButton("Refresh", false, (s, e) => LoadApps(null)), uninstall);
            actions[MEM] = Actions(new FlatButton("View startup", false, (s, e) => Go(START)), new FlatButton("Refresh", false, (s, e) => ScanMem(null)), close);
        }

        public void Go(int n)
        {
            if (busy) return;
            page = n;
            for (int i = 0; i < PAGES; i++) { pages[i].Visible = i == n; actions[i].Visible = i == n; if (nav[i] != null) nav[i].Active = i == n; }
            FitDrives(); SelectionChanged();
            if (!IsHandleCreated) return;
            if ((n == JUNK || n == DEV) && drives.Count > 0 && !DeepDone()) ScanJunk(null); else if (n == SPACE && lists[SPACE].Rows.Count == 0) ScanSpace(); else if (n == DOWN) ScanDownloads(null); else if (n == MEM) ScanMem(null); else if (n == START) ScanStart(null); else if (n == HEAT) TickHeat(); else if (n == TOOLS) LoadTools(null); else if (n == HEALTH && lists[HEALTH].Rows.Count == 0 && drives.Count > 0) ScanHealth(null);
        }

        // ---------- Selection -> bar, status, buttons ----------

        long Gain()
        {
            if (page == HEALTH) return lists[HEALTH].Ticked.Sum(r => ((Issue)r.Tag).Size);
            if (page == START || page == UPDATES || page == HEAT || page >= TOOLS) return 0;
            if (page == JUNK || page == DEV) return lists[page].Ticked.Sum(r => ((JunkItem)r.Tag).Size);
            if (page == FILES) return lists[FILES].Ticked.Sum(r => ((BigFile)r.Tag).Size);
            if (page == DOWN) return lists[DOWN].Ticked.Sum(r => ((BigFile)r.Tag).Size);
            if (page == COPIES) return lists[COPIES].Ticked.Sum(r => ((BigFile)r.Tag).Size);
            if (page == MEM) return lists[MEM].Ticked.Sum(r => ((MemEntry)r.Tag).Ram);
            var s = lists[page].Selected; if (s == null) return 0;
            if (page == FOLDERS) return ((FolderNode)s.Tag).Size;
            if (page == SPACE) return ((SpaceItem)s.Tag).Size;
            return ((AppEntry)s.Tag).Size;
        }

        long[] UpdateRam()
        {
            try { var r = Ram(); if (r != null) nav[MEM].Sub = (int)Math.Round(100.0 * (r[0] - r[1]) / r[0]) + "% of RAM in use"; return r; }
            catch (Exception) { return null; }
        }

        void UpdateHead()
        {
            var r = UpdateRam(); int hh = Theme.S(page == START || page == UPDATES || page == HEAT || page >= TOOLS ? 50 : 114); if (head.Height != hh) head.Height = hh;
            if (page == START) { int on = lists[START].Rows.Count(x => ((StartItem)x.Tag).On); head.Set(on + " items run by themselves", "", "", 0, 0, 0); return; }
            if (page == UPDATES) { int u = lists[UPDATES].Rows.Count; head.Set(u > 0 ? u + (u == 1 ? " app update available" : " app updates available") : "App updates", "", "", 0, 0, 0); return; }
            if (page == HEAT) { var top = heat.OrderByDescending(x => x.C / x.Hot).FirstOrDefault(); head.Set(top == null ? (heatRead ? "This PC does not report its temperature" : "Reading temperature...") : top.State == "Normal" ? "Temperature is normal" : top.Name + " is " + top.State.ToLowerInvariant(), "", "", 0, 0, 0); return; }
            if (page >= SETTINGS) { head.Set(page == SETTINGS ? "Settings" : page == HELP ? "Help" : "About", "", "", 0, 0, 0); return; }
            if (page == TOOLS) { head.Set("Repair, protection and privacy", "", "", 0, 0, 0); return; }
            if (page == MEM)
            {
                if (r == null) head.Set("RAM details not available", "", "", 0, 0, 0);
                else head.Set("RAM: " + Core.Human(r[1]) + " free", "Total " + Core.Human(r[0]), "Freed by closing", r[0], r[1], Gain());
                return;
            }
            if (page == DOWN)
            {
                var dd = drives.FirstOrDefault(d => DownloadsPath.StartsWith(d.Root, StringComparison.OrdinalIgnoreCase));
                head.Set(Core.Human(allDown.Sum(f => f.Size)) + " in Downloads", DownloadsPath, "Can be freed", dd == null ? 0 : dd.Total, dd == null ? 0 : dd.Free, Gain()); return;
            }
            var l = page == SPACE ? drives.Where(d => d.IsSystem).ToList() : Picked(); if (l.Count == 0) { head.Set("Loading drives...", "", "", 0, 0, 0); return; }
            long total = l.Sum(d => d.Total), free = l.Sum(d => d.Free);
            head.Set(Core.Human(free) + " free on " + (page == SPACE ? l[0].Name : DriveText), "Total " + Core.Human(total), page == HEALTH || page == JUNK || page == DEV ? "To clean" : page == SPACE ? "Selected" : page == FOLDERS ? "Selected folder" : "Can be freed", total, free, Gain());
        }

        static bool IsOld(Row r) { var j = (JunkItem)r.Tag; return j.Used.HasValue && j.Used.Value < DateTime.Now.AddDays(-90); }
        static string Files(int n) { return n + (n == 1 ? " file" : " files"); }

        void SelectionChanged()
        {
            UpdateHead(); if (page >= SETTINGS) { status.Text = page == HELP ? "Press F1 on any page to open Help" : ""; return; }
            long g = Gain();
            int n = Ticks(page) ? lists[page].Ticked.Count() : 0; var s = lists[page].Selected;
            clean.Enabled = page == JUNK && n > 0; if (page == JUNK) { diskClean.Visible = picked == Native.SystemDrive; seeFiles.Enabled = s != null; } if (page == DEV) { seeDev.Enabled = s != null; pickOld.Visible = lists[DEV].Rows.Any(IsOld); } cleanDev.Enabled = page == DEV && n > 0; cleanDev.Text = page == DEV && n > 0 ? "Clean " + Core.Human(g) : "Clean"; clean.Text = page == JUNK && n > 0 ? "Clean " + Core.Human(g) : "Clean";
            recycle.Enabled = page == FILES && n > 0; copies.Enabled = page == COPIES && n > 0; removeDown.Enabled = page == DOWN && n > 0; uninstall.Enabled = page == APPS && s != null; close.Enabled = page == MEM && n > 0; close.Text = page == MEM && n > 0 ? "Close " + n + ", free about " + Core.Human(g) : "Close selected";
            var other = OtherDrive(); moveFiles.Enabled = page == FILES && n > 0 && other != null; moveFiles.Text = other == null ? "Move to another drive" : "Move to " + other.Name;
            if (page == SPACE) { var x = s == null ? null : (SpaceItem)s.Tag; bool none = lists[SPACE].Rows.Count == 0; act.Enabled = none || x != null; act.Text = none ? "Find what fills it" : x == null || x.Do == SpaceDo.Open ? "Open folder" : x.Do == SpaceDo.Projects ? "Go to Projects" : x.Do == SpaceDo.Clean ? "Go to Clean junk" : x.Do == SpaceDo.Uninstall ? "Find in Apps" : x.Do == SpaceDo.Files ? "Find large files" : "Go to Downloads"; status.Text = none ? "" : x == null ? "Select an item" : x.Name; return; }
            fix.Enabled = page == HEALTH && n > 0; look.Enabled = page == HEALTH && s != null && ((Issue)s.Tag).Page >= 0; update.Enabled = page == UPDATES && n > 0;
            if (page == START)
            {
                var x = s == null ? null : (StartItem)s.Tag; int sug = lists[START].Rows.Count(r => ((StartItem)r.Tag).Suggest && ((StartItem)r.Tag).On);
                toggle.Enabled = n > 0; toggle.Text = n > 0 ? "Turn off " + n : "Turn off"; turnOn.Enabled = x != null && !x.On;
                status.Text = lists[START].Rows.Count == 0 || App.Store ? "" : sug == 0 ? "Nothing more to suggest" : sug + " suggested"; return;
            }
            if (page == TOOLS) { var x = s == null ? null : (Tool)s.Tag; runTool.Enabled = x != null; runTool.Text = x == null || !x.Toggle ? (x != null && x.Open != null ? "Open" : "Run") : x.On ? "Turn off" : "Turn on"; status.Text = x == null ? "Select a tool" : x.Name; return; }
            if (page == HEAT) { status.Text = heat.Any(x => x.State != "Normal") ? "Close heavy programs and keep the air vents open" : heat.Count > 0 ? "Updates every few seconds" : ""; return; }
            if (page == HEALTH) { int bad = lists[HEALTH].Rows.Count(x => ((Issue)x.Tag).Bad); status.Text = lists[HEALTH].Rows.Count == 0 ? "" : bad == 0 ? "Everything looks fine" : bad + (bad == 1 ? " item needs attention" : " items need attention"); return; }
            if (page == UPDATES) { status.Text = n > 0 ? n + " selected" : ""; return; }
            if (page == JUNK || page == DEV) status.Text = lists[page].Rows.Count == 0 ? "" : n == 0 ? "Tick what you want to clean" : n + (n == 1 ? " item selected" : " items selected");
            else if (page == FILES) status.Text = n > 0 ? Files(n) + ", " + Core.Human(g) : lists[FILES].Rows.Count > 0 ? "Tick the files you want to remove" : "";
            else if (page == DOWN) status.Text = n > 0 ? n + (n == 1 ? " item, " : " items, ") + Core.Human(g) : lists[DOWN].Rows.Count > 0 ? "Nothing selected" : "";
            else if (page == COPIES) status.Text = n > 0 ? Files(n) + ", " + Core.Human(g) : lists[COPIES].Rows.Count > 0 ? "Tick the copies you want to remove" : "";
            else if (page == FOLDERS) status.Text = lists[FOLDERS].Rows.Count > 0 ? "Double-click a folder to open it" : "";
            else if (page == APPS) status.Text = s != null ? s.Title : "Select an app";
            else status.Text = n > 0 ? n + (n == 1 ? " program" : " programs") + " selected" : "Tick the programs you do not need now";
        }

        // ---------- Work ----------

        void Run<T>(string msg, Func<T> work, Action<T> done) { Run(msg, work, done, null); }

        // Every task shows its progress. With a result text, the finished view stays open until Done is pressed.
        void Run<T>(string msg, Func<T> work, Action<T> done, Func<T, string> result)
        {
            if (busy) return;
            busy = true; stop = false; status.Text = "Working"; line.Running = true; actions[page].Visible = false; cancel.Text = "Stop"; cancel.Visible = true; PlaceCancel();
            foreach (var p in pages) p.Enabled = false; foreach (var b in nav) b.Enabled = false; foreach (Control c in driveBar.Controls) c.Enabled = false;
            view.Begin(msg); view.Visible = true; main.Visible = false;
            var t = new Thread(() =>
            {
                T r = default(T); Exception err = null; var began = DateTime.Now;
                try { r = work(); } catch (Exception ex) { err = ex; }
                int left = 350 - (int)(DateTime.Now - began).TotalMilliseconds; if (left > 0) Thread.Sleep(left);   // a quick task still shows what it did
                BeginInvoke((Action)(() =>
                {
                    Action close = () =>
                    {
                        busy = false; line.Running = false; cancel.Visible = false; actions[page].Visible = true; view.End();
                        foreach (var p in pages) p.Enabled = true; foreach (var b in nav) b.Enabled = true; foreach (Control c in driveBar.Controls) c.Enabled = true;
                        if (err != null) { SelectionChanged(); status.Text = "The task did not finish: " + err.Message; } else done(r);
                        if (!busy) { main.Visible = true; view.Visible = false; }
                        CheckDrives();
                    };
                    if (err != null) Core.Log("ERROR " + err);
                    if (err == null && result == null) { close(); return; }
                    line.Running = false; view.Finish(err != null ? "The task did not finish: " + err.Message : (stop ? "Stopped. " : "") + result(r), stop || err != null);
                    status.Text = "Finished"; cancel.Text = "Done"; PlaceCancel(); onDone = close; cancel.Focus();
                }));
            });
            t.IsBackground = true; t.SetApartmentState(ApartmentState.STA); t.Start();
        }

        void PlaceCancel() { cancel.Location = new Point(footer.Width - cancel.Width - Theme.S(32), Theme.S(17)); }

        void LoadAll() { ThreadPool.QueueUserWorkItem(o => Heat.RefreshCopy()); LoadDrives(); ResetFiles(); UpdateHead(); ScanJunk(null, () => LoadApps(null, () => ScanHealth(null))); }

        void ScanJunk(string after) { ScanJunk(after, null); }
        void ScanJunk(string after, Action then)
        {
            var roots = Roots(); bool search = page == JUNK || page == DEV;
            Run("Looking for junk on " + DriveText, () => { var a = FindJunk(roots); a.AddRange(WithDeep(roots, search)); return a; }, l =>
            {
                LoadDrives();
                bool part = stop;
                lists[JUNK].EmptyText = "No junk found on " + DriveText + "."; lists[JUNK].SetRows(l.Where(j => j.Size > 0 && !j.Dev).OrderByDescending(j => j.Size).Select(j => new Row { Title = j.Name, Sub = j.Info, Value = Core.Human(j.Size), Checked = j.Default && j.Size > 0, Dim = j.Size == 0, Tag = j }));
                nav[JUNK].Sub = Core.Human(l.Where(j => !j.Dev).Sum(j => j.Size)) + " found"; allDev = l.Where(j => j.Dev && j.Size > 0).OrderByDescending(j => j.Size).ToList(); if (search || allDev.Any(j => j.Root != null)) nav[DEV].Sub = allDev.Count == 0 ? "Nothing found" : Core.Human(allDev.Sum(j => j.Size)) + " found"; FillDev();
                SelectionChanged();
                if (part) status.Text = "Scan stopped, sizes are incomplete"; else if (after != null) status.Text = after;
                if (then != null) then();
            });
        }

        void FillDev()
        {
            int f = devFilter.SelectedIndex; var old = DateTime.Now.AddDays(f == 1 ? -30 : f == 2 ? -90 : -365); lists[DEV].EmptyText = allDev.Count == 0 ? "No project caches found on " + DriveText + ".\nLooks for Unity, Unreal, Godot, Android, Flutter, Node.js, .NET and Rust." : "Nothing matches this filter.";
            lists[DEV].SetRows(allDev.Where(j => f <= 0 || (f == 4 ? !j.Used.HasValue : j.Used.HasValue && j.Used.Value < old)).Select(j => new Row { Title = j.Root != null ? j.Name.Substring(j.Name.IndexOf(": ") + 2) : j.Name, Sub = j.Info, Extra = j.Used.HasValue ? "Used: " + j.Used.Value.ToString("dd MMM yyyy") : "", Value = Core.Human(j.Size), Tag = j }));
        }

        void ViewFiles()
        {
            var r = lists[page].Selected; if (r == null) return; var j = (JunkItem)r.Tag;
            Run("Listing files of " + j.Name, () => { Track.Go(1, 1, "Reading file names", true); return Core.Preview(j, () => stop); }, l =>
            {
                const int most = 1000; var b = new System.Text.StringBuilder(l.Count == 0 ? "No files to delete right now." : Files(l.Count) + ", largest first" + (l.Count > most ? ". The first " + most + " are shown" : "") + ".\n\n");
                foreach (var f in l.Take(most)) try { b.Append(Core.Human(f.Length).PadRight(12) + f.FullName + "\n"); } catch (Exception) { }
                using (var d = new TextDialog(r.Title + ": what Clean deletes", b.ToString(), false, true)) d.ShowDialog(this);
            });
        }

        void Check()
        {
            Run("Checking that " + App.Name + " works on this PC", () => FindCheck(), l => { string text = SelfCheck.Report(l); using (var d = new TextDialog("Self-check", text, false, false, "Copy", () => Clipboard.SetText(text.Replace("\n", "\r\n").Replace("\r\r", "\r")))) d.ShowDialog(this); });
        }

        void CleanJunk()
        {
            var sel = lists[page].Ticked.Select(r => (JunkItem)r.Tag).ToList(); if (sel.Count == 0) return;
            string size = Core.Human(sel.Sum(j => j.Size));
            if (!AskDialog.Ask(this, size + ": clean it?", string.Join("\n", sel.OrderByDescending(j => j.Size).Take(12).Select(j => j.Name + ", " + Core.Human(j.Size)).ToArray()) + (sel.Count > 12 ? "\nand " + (sel.Count - 12) + " more" : "") + "\n\nThese files are deleted permanently." + (sel.Any(j => j.Root != null) ? " Your source files, scenes and assets stay. The caches are made again, so the next opening or build takes longer and may need internet." : ""), "Clean " + size, false)) return;
            var shut = AskClose(sel); long before = FreeNow();
            Run("Cleaning junk", () => { CloseApps(shut); return CleanAll(sel); }, f => ScanJunk(Core.Human(f) + " cleaned"), f => CleanText(f, before));
        }

        string blocked = "";
        long FreeNow() { return FindDrives().Where(d => picked == "" || d.Root == picked).Sum(d => d.Free); }
        string CleanText(long freed, long before)
        {
            string skip = blocked == "" ? "" : ". Skipped, still open: " + blocked; if (freed == 0) { stop = true; return blocked == "" ? "Nothing was cleaned" : "Not cleaned, still open: " + blocked; }
            long now = FreeNow(); Track.Log("Free space before: " + Core.Human(before)); Track.Log("Free space now: " + Core.Human(now)); return Core.Human(freed) + " cleaned, now " + Core.Human(now) + " free" + skip;
        }

        static string AppOf(JunkItem j) { return j.Dev ? string.Join(", ", j.Processes.Where(p => Space.Open(new[] { p }).Count > 0).Select(p => p == "studio64" ? "Android Studio" : p == "devenv" ? "Visual Studio" : p == "java" ? "Java (Gradle)" : p == "node" ? "Node.js" : p).ToArray()) : j.Name.Replace(" history and cookies", "").Replace(" cache", "").Replace(" cookies", ""); }

        // An open browser locks its cache, so offer to close it first. Only apps that are easy to reopen are offered.
        List<JunkItem> AskClose(List<JunkItem> sel)
        {
            var easy = new[] { "chrome", "msedge", "brave", "firefox" }; var open = sel.Where(j => j.Processes.Length > 0 && j.Processes.All(easy.Contains) && Space.Open(j.Processes).Count > 0).ToList(); if (open.Count == 0) return open;
            string names = string.Join(" and ", open.Select(AppOf).Distinct().ToArray());
            return AskDialog.Ask(this, names + (names.Contains(" and ") ? " are open" : " is open"), "Its files can be cleaned only while it is closed. It can also run in the background with no window.\n\nSave anything you are typing in it first. You can reopen your tabs from its History menu.", "Close it and clean", false, "Skip it") ? open : new List<JunkItem>();
        }

        void CloseApps(List<JunkItem> l)
        {
            foreach (var g in l.GroupBy(AppOf)) { Track.Go(1, 1, "Closing " + g.Key, true); Core.Log((Space.Close(g.First().Processes, () => stop) ? "Closed " : "Could not close ") + g.Key); }
        }

        long CleanAll(List<JunkItem> sel)
        {
            long freed = 0; blocked = "";
            for (int i = 0; i < sel.Count && !stop; i++)
            {
                var j = sel[i]; Track.Go(i + 1, sel.Count, j.Name); var r = Core.Clean(j, () => stop); freed += r.Freed;
                if (r.Blocked) { Track.Skipped++; if (!blocked.Contains(AppOf(j))) blocked += (blocked == "" ? "" : ", ") + AppOf(j); }
                Core.Log(j.Name + (r.Note != "" ? ": " + r.Note : ": freed " + Core.Human(r.Freed) + ", deleted " + r.Deleted + ", skipped " + r.Skipped));
            }
            return freed;
        }

        // ---------- Free up space ----------

        void ScanSpace()
        {
            Run("Finding what fills your PC", () => FindSpace(), l =>
            {
                bool part = stop; lists[SPACE].SetRows(l.Select(x => new Row { Title = x.Name, Sub = x.Info, Value = Core.Human(x.Size), Tag = x }));
                nav[SPACE].Sub = l.Count == 0 ? "Nothing large found" : "Largest: " + l[0].Name; SelectionChanged(); if (part) status.Text = "Stopped, the list is incomplete";
            });
        }

        void ActSpace()
        {
            if (lists[SPACE].Rows.Count == 0) { ScanSpace(); return; }
            var r = lists[SPACE].Selected; if (r == null) return; var x = (SpaceItem)r.Tag; if (picked != "" && picked != Native.SystemDrive && x.Do != SpaceDo.Open) PickQuiet(Native.SystemDrive);
            if (x.Do == SpaceDo.Clean) Go(JUNK); else if (x.Do == SpaceDo.Projects) Go(DEV); else if (x.Do == SpaceDo.Files) Go(FILES); else if (x.Do == SpaceDo.Downloads) Go(DOWN);
            else if (x.Do == SpaceDo.Uninstall) { filter.SelectedIndex = 0; string w = x.Name.Split(new[] { ' ', '_' })[0]; search.Text = allApps.Any(a => a.Name.IndexOf(x.Name, StringComparison.OrdinalIgnoreCase) >= 0) ? x.Name : w; Go(APPS); }
            else Open("explorer.exe", "\"" + x.Path + "\"");
        }

        void PickQuiet(string root) { if (!drives.Any(d => d.Root == root)) return; picked = root; foreach (var c in driveBar.Controls.OfType<DriveChip>()) c.Active = c.Key == picked; DriveSwitched(); }

        DriveEntry OtherDrive() { var from = Picked().Select(d => d.Root).ToList(); return from.Count != 1 ? null : drives.Where(d => d.Root != from[0]).OrderByDescending(d => d.Free).FirstOrDefault(); }

        void MoveFiles()
        {
            var to = OtherDrive(); var sel = lists[FILES].Ticked.Select(r => (BigFile)r.Tag).ToList(); if (to == null || sel.Count == 0) return; long all = Math.Max(1, sel.Sum(f => f.Size));
            if (all > to.Free - (1L << 30)) { AskDialog.Tell(this, "Not enough space on " + to.Name, Core.Human(all) + " is selected and " + Core.Human(to.Free) + " is free there."); return; }
            if (!AskDialog.Ask(this, Files(sel.Count) + ": move to " + to.Name + "?", Core.Human(all) + " goes to \"" + to.Root + "Moved by " + App.Name + "\" and is freed here right away.\n\nEach copy is checked before the original is removed. Programs and projects that use these files will not find them at the old place.", "Move to " + to.Name, false)) return;
            long before = FreeNow();
            Run("Moving files to " + to.Name, () =>
            {
                int ok = 0; long done = 0; Track.Go(1, 1, "Moving " + Files(sel.Count));
                foreach (var f in sel) { if (stop) break; long start = done; Track.Current = f.Path; if (Space.Move(f.Path, to.Root, () => stop, n => { done += n; Track.Part = done / (double)all; })) { ok++; Track.Freed += f.Size; } done = start + f.Size; }
                return ok;
            }, ok => { lists[FILES].Remove(r => !File.Exists(((BigFile)r.Tag).Path)); LoadDrives(); SelectionChanged(); nav[FILES].Sub = Files(lists[FILES].Rows.Count) + " found"; },
            ok => { Track.Log("Free space before: " + Core.Human(before)); return ok + " of " + Files(sel.Count) + " moved, now " + Core.Human(FreeNow()) + " free"; });
        }

        void ScanFiles()
        {
            long min = (long)minMb.Value << 20; int days = (int)minDays.Value;
            var roots = Roots();
            Run("Finding large files on " + DriveText, () => FindFiles(roots, min, days), l =>
            {
                bool part = stop;
                lists[FILES].EmptyText = "No files found. Lower the size or the days and search again.";
                lists[FILES].SetRows(l.Select(f => new Row { Title = f.Path.Substring(f.Path.LastIndexOfAny(new[] { '\\', '/' }) + 1), Sub = f.Path.Substring(0, Math.Max(0, f.Path.LastIndexOfAny(new[] { '\\', '/' }))), Extra = "Used: " + f.LastUsed.ToString("dd MMM yyyy"), Value = Core.Human(f.Size), Tag = f }));
                nav[FILES].Sub = Files(l.Count) + " found"; SelectionChanged();
                if (part) status.Text = "Search stopped, the list is incomplete";
            });
        }

        void ShowFile()
        {
            var r = lists[page].Selected; if (r == null) { status.Text = "Select a file first"; return; }
            Open("explorer.exe", "/select,\"" + ((BigFile)r.Tag).Path + "\"");
        }

        void ScanDownloads(string after)
        {
            Run("Checking your Downloads folder", () => FindDownloads(), l => { allDown = l; nav[DOWN].Sub = Core.Human(l.Sum(f => f.Size)) + " in " + l.Count + (l.Count == 1 ? " item" : " items"); FillDownloads(); if (after != null) status.Text = after; });
        }

        void FillDownloads()
        {
            int f = downFilter.SelectedIndex; var kinds = new[] { "", "Setup file", "Archive", "Video", "Unfinished download" }; var old = DateTime.Now.AddDays(-30);
            lists[DOWN].SetRows(allDown.Where(x => f <= 0 || (f == 5 ? x.LastUsed < old : x.Kind == kinds[f])).Select(x => new Row { Title = x.Path.Substring(x.Path.LastIndexOfAny(new[] { '\\', '/' }) + 1), Sub = x.Kind, Extra = x.LastUsed.ToString("dd MMM yyyy"), Value = Core.Human(x.Size), Tag = x }));
        }

        void RecycleDownloads()
        {
            var sel = lists[DOWN].Ticked.Select(r => (BigFile)r.Tag).ToList(); if (sel.Count == 0) return; int folders = sel.Count(x => x.IsFolder), projects = sel.Count(x => x.Kind == "Project folder");
            if (!AskDialog.Ask(this, sel.Count + (sel.Count == 1 ? " item" : " items") + ": move to the Recycle Bin?", Core.Human(sel.Sum(x => x.Size)) + " is freed once you empty the Recycle Bin." + (folders > 0 ? "\n\n" + folders + (folders == 1 ? " folder goes" : " folders go") + " with everything inside." : "") + (projects > 0 ? "\n\nCareful: " + projects + (projects == 1 ? " of them is a project folder." : " of them are project folders.") : ""), "Move to Recycle Bin", projects > 0)) return;
            Run("Moving downloads to the Recycle Bin", () =>
            {
                int ok = 0, k = 0;
                foreach (var x in sel) { if (stop) break; Track.Go(++k, sel.Count, x.Path.Substring(x.Path.LastIndexOf('\\') + 1)); bool gone = Native.Recycle(x.Path); if (gone) ok++; Core.Log((gone ? "Recycled " : "Not recycled ") + x.Path); }
                return ok;
            }, ok => ScanDownloads(ok + " moved to the Recycle Bin"), ok => ok + " of " + sel.Count + " moved to the Recycle Bin");
        }

        class Copy : BigFile { public BigFile Keep; }

        void ScanCopies()
        {
            long min = (long)copyMb.Value << 20; var roots = Roots();
            Run("Finding duplicate files on " + DriveText, () => FindCopies(roots, min), l =>
            {
                bool part = stop; var rows = new List<Row>(); Func<string, string> name = p => p.Substring(p.LastIndexOfAny(new[] { '\\', '/' }) + 1), dir = p => p.Substring(0, Math.Max(0, p.LastIndexOfAny(new[] { '\\', '/' })));
                foreach (var g in l)
                {
                    rows.Add(new Row { Title = name(g[0].Path), Sub = dir(g[0].Path), Extra = "Will be kept", Value = Core.Human(g[0].Size), Locked = true, Dim = true, Tag = g[0] });
                    rows.AddRange(g.Skip(1).Select(f => new Row { Title = name(f.Path), Sub = dir(f.Path), Extra = "Copy", Value = Core.Human(f.Size), Tag = new Copy { Path = f.Path, Size = f.Size, LastUsed = f.LastUsed, Keep = g[0] } }));
                }
                lists[COPIES].EmptyText = "No duplicate files found."; lists[COPIES].SetRows(rows);
                nav[COPIES].Sub = Core.Human(l.Sum(g => g[0].Size * (g.Count - 1))) + " copies"; SelectionChanged();
                if (part) status.Text = "Search stopped, the list is incomplete";
            });
        }

        void RecycleCopies()
        {
            var sel = lists[COPIES].Ticked.Select(r => (Copy)r.Tag).ToList(); if (sel.Count == 0) return;
            if (!AskDialog.Ask(this, Files(sel.Count) + ": move to the Recycle Bin?", "One copy of every file stays where it is. " + Core.Human(sel.Sum(f => f.Size)) + " is freed once you empty the Recycle Bin.\n\nLeave copies you keep on purpose, such as backups.", "Move to Recycle Bin", false)) return;
            Run("Moving copies to the Recycle Bin", () =>
            {
                int ok = 0, k = 0;
                foreach (var f in sel)
                {
                    if (stop) break;
                    Track.Go(++k, sel.Count, f.Path.Substring(f.Path.LastIndexOf('\\') + 1));
                    bool gone = Deep.Intact(f.Keep) && Deep.Intact(f) && Native.Recycle(f.Path); if (gone) ok++;
                    Core.Log((gone ? "Recycled copy " : "Kept copy ") + f.Path);
                }
                return ok;
            }, ok =>
            {
                lists[COPIES].Remove(r => !File.Exists(((BigFile)r.Tag).Path));
                var used = new HashSet<BigFile>(lists[COPIES].Rows.Select(r => r.Tag).OfType<Copy>().Select(x => x.Keep)); lists[COPIES].Remove(r => r.Locked && !used.Contains((BigFile)r.Tag));
                nav[COPIES].Sub = Core.Human(lists[COPIES].Rows.Where(r => !r.Locked).Sum(r => ((BigFile)r.Tag).Size)) + " copies";
                status.Text = Files(ok) + " moved to the Recycle Bin" + (ok < sel.Count ? ", " + (sel.Count - ok) + " not removed" : "");
            }, ok => Files(ok) + " moved to the Recycle Bin");
        }

        void ScanFolders()
        {
            var roots = Roots();
            Run("Measuring folders on " + DriveText, () => FindFolders(roots), l =>
            {
                bool part = stop; tree = l; ShowFolder(null); var top = l.SelectMany(n => n.Kids).OrderByDescending(n => n.Size).FirstOrDefault();
                nav[FOLDERS].Sub = top == null ? "Empty" : "Largest: " + top.Name; if (part) status.Text = "Stopped, sizes are incomplete";
            });
        }

        // null = the drive itself, or the list of drives when all are picked
        void ShowFolder(FolderNode n)
        {
            if (n == null && tree.Count == 1) n = tree[0];
            at = n; up.Enabled = n != null && (n.Parent != null || tree.Count > 1); where.Text = n == null ? "All drives" : n.Path;
            long all = n == null ? tree.Sum(t => t.Size) : n.Size; var kids = (n == null ? tree : n.Kids).OrderByDescending(k => k.Size).ToList();
            var rows = kids.Select(k => new Row { Title = k.Name, Sub = all > 0 ? (100.0 * k.Size / all).ToString("0.#") + "% of this level" : "", Extra = k.Files + " files", Value = Core.Human(k.Size), Tag = k }).ToList();
            if (n != null && n.OwnFiles > 0) rows.Insert(kids.Count(k => k.Size > n.Own), new Row { Title = "Files directly in this folder", Sub = all > 0 ? (100.0 * n.Own / all).ToString("0.#") + "% of this level" : "", Extra = n.OwnFiles + " files", Value = Core.Human(n.Own), Dim = true, Tag = new FolderNode { Path = n.Path, Name = "", Size = n.Own } });
            lists[FOLDERS].EmptyText = "This folder is empty."; lists[FOLDERS].SetRows(rows);
        }

        void EnterFolder() { var r = lists[FOLDERS].Selected; if (r != null && ((FolderNode)r.Tag).Name != "") ShowFolder((FolderNode)r.Tag); }

        void RecycleFiles()
        {
            var sel = lists[FILES].Ticked.Select(r => (BigFile)r.Tag).ToList(); if (sel.Count == 0) return;
            string od = Environment.GetEnvironmentVariable("OneDrive");
            bool cloud = !string.IsNullOrEmpty(od) && sel.Any(f => f.Path.StartsWith(od + "\\", StringComparison.OrdinalIgnoreCase));
            if (!AskDialog.Ask(this, Files(sel.Count) + ": move to the Recycle Bin?", Core.Human(sel.Sum(f => f.Size)) + " is freed once you empty the Recycle Bin." + (cloud ? "\n\nSome files are in OneDrive. They are also removed from the cloud and your other devices." : "") + (sel.Any(f => !f.Path.StartsWith(Native.SystemDrive, StringComparison.OrdinalIgnoreCase)) ? "\n\nMake sure none of them belong to a project, a game or a backup you need." : ""), "Move to Recycle Bin", false)) return;
            Run("Moving files to the Recycle Bin", () =>
            {
                int ok = 0, k = 0;
                foreach (var f in sel)
                {
                    if (stop) break;
                    Track.Go(++k, sel.Count, f.Path.Substring(f.Path.LastIndexOf('\\') + 1));
                    bool gone = Native.Recycle(f.Path); if (gone) ok++;
                    Core.Log((gone ? "Recycled " : "Not recycled ") + f.Path);
                }
                return ok;
            }, ok =>
            {
                lists[FILES].Remove(r => !File.Exists(((BigFile)r.Tag).Path)); nav[FILES].Sub = Files(lists[FILES].Rows.Count) + " found";
                status.Text = Files(ok) + " moved to the Recycle Bin" + (ok < sel.Count ? ", " + (sel.Count - ok) + " not removed" : "");
            }, ok => Files(ok) + " moved to the Recycle Bin");
        }

        void LoadApps(string after) { LoadApps(after, null); }
        void LoadApps(string after, Action then)
        {
            Run("Loading installed apps", () => FindApps(), l => { allApps = l; FillApps(); if (after != null) status.Text = after; if (then != null) then(); });
        }

        // An app with no known folder is counted on the Windows drive.
        bool OnPicked(AppEntry a) { return picked == "" || (a.Folder ?? Native.SystemDrive).StartsWith(picked, StringComparison.OrdinalIgnoreCase); }

        void FillApps()
        {
            nav[APPS].Sub = allApps.Count(OnPicked) + " installed";
            var old = DateTime.Now.AddDays(-90); int f = filter.SelectedIndex; string q = search.Text.Trim();
            var l = allApps.Where(a => OnPicked(a) && a.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 && (f != 1 || a.Running > 0) && (f != 2 || a.Startup) && (f != 3 || (a.Running == 0 && a.LastUsed < old)));
            if (f == 1) l = l.OrderByDescending(a => a.Ram);
            lists[APPS].SetRows(l.Select(a =>
            {
                var facts = new List<string>();
                if (a.Running > 0) facts.Add("Running now, " + Core.Human(a.Ram) + " RAM");
                if (a.Startup) facts.Add("Starts with the PC");
                if (facts.Count == 0 && a.Publisher != "") facts.Add(a.Publisher);
                return new Row { Title = a.Name, Sub = string.Join(". ", facts.ToArray()), Extra = a.LastUsed.HasValue ? "Opened: " + a.LastUsed.Value.ToString("dd MMM yyyy") : "Opened: unknown", Value = a.Size > 0 ? Core.Human(a.Size) : "", Tag = a };
            }));
        }

        void UninstallApp()
        {
            var r = lists[APPS].Selected; if (r == null) return; var a = (AppEntry)r.Tag;
            if (Core.UninstallerMissing(a))
            {
                if (AskDialog.Ask(this, a.Name + ": the uninstaller is missing", "The app will look for files and entries it left behind and show them to you. Nothing is removed until you choose.", "Find leftovers", false)) CleanLeftovers(a, true);
                return;
            }
            if (!AskDialog.Ask(this, a.Name + ": uninstall completely?", (a.Running > 0 ? "It is running now. Save your work and close it first.\n\n" : "") + "Its own uninstaller opens first. Finish it, and then leftover folders, shortcuts and registry entries are searched.\n\nIf you do not know what this is (a driver, Visual C++, .NET and so on), leave it installed.", "Uninstall", true)) return;
            Core.Log("Uninstaller started: " + a.Name);
            Run(a.Name + ": finish its uninstaller window", () => StartUninstall(a), gone => AfterUninstall(a, gone));
        }

        void AfterUninstall(AppEntry a, bool gone)
        {
            if (gone) { Core.Log("Uninstalled: " + a.Name); CleanLeftovers(a, false); return; }
            if (!stop && AskDialog.Ask(this, a.Name + " is still installed", "If the uninstaller window is open, finish it and then check again. If it does nothing, choose It does not work.", "Check again", false, "It does not work"))
            { Run(a.Name + ": waiting for it to be removed", () => Deep.WaitGone(a, null, () => stop), g => AfterUninstall(a, g)); return; }
            Force(a);
        }

        // For an app whose own uninstaller does nothing. Files go to the Recycle Bin, the registry parts are saved first.
        void Force(AppEntry a)
        {
            string keep = a.Name + " was not uninstalled, so nothing was removed", why = WhyNotForce(a);
            if (why != null) { AskDialog.Tell(this, a.Name + " is still installed", why + "\n\nRestart the PC and try its uninstaller once more."); LoadApps(keep); return; }
            if (!AskDialog.Ask(this, "Remove " + a.Name + " by force?", "Use this only when its own uninstaller does not work.\n\nIts programs and services are stopped first. Then you see everything that belongs to it and choose what goes. Files go to the Recycle Bin, and registry entries are backed up.", "Continue", true, "Keep the app")) { LoadApps(keep); return; }
            Run(a.Name + ": preparing to remove it", () => FindForce(a), l =>
            {
                if (stop || l.Count == 0) { LoadApps(keep); return; } List<Leftover> sel;
                using (var d = new LeftoverDialog("Remove " + a.Name, l, true)) { if (d.ShowDialog(this) != DialogResult.Yes) { LoadApps("Nothing was removed. Restart the PC if you want to use " + a.Name + " again"); return; } sel = d.Chosen; }
                Run("Removing " + a.Name, () =>
                {
                    int ok = 0, k = 0; bool held = false;
                    // Its entry in the list of apps goes last, and only if its folder is gone, so it never disappears half removed.
                    foreach (var x in sel.OrderBy(x => x.Path == a.RegKey ? 1 : 0)) { if (stop) break; Track.Go(++k, sel.Count, x.Show); if (x.Path == a.RegKey && held) { Track.Skipped++; continue; } if (Deep.Remove(x)) ok++; else if (x.Path == a.Folder) held = true; }
                    return ok;
                }, ok => { LoadDrives(); LoadApps(ok == sel.Count ? a.Name + " is removed" : a.Name + ": " + (sel.Count - ok) + " items are still in use. Restart the PC and try again"); }, ok => ok == sel.Count ? a.Name + " is removed" : ok + " of " + sel.Count + " items removed. Restart the PC and try again");
            });
        }

        void CleanLeftovers(AppEntry a, bool dead)
        {
            Run(a.Name + ": looking for leftovers", () => FindLeft(a, dead), l =>
            {
                if (stop) { LoadApps("Search stopped, leftovers were not removed"); return; }
                if (l.Count == 0) { LoadApps(a.Name + (dead ? ": no leftovers found" : " is removed, no leftovers found")); return; }
                List<Leftover> sel;
                using (var d = new LeftoverDialog(a.Name, l)) { if (d.ShowDialog(this) != DialogResult.Yes) { LoadApps("Leftovers were kept"); return; } sel = d.Chosen; }
                Run("Removing leftovers", () => { int ok = 0, k = 0; foreach (var x in sel) { if (stop) break; Track.Go(++k, sel.Count, x.Show); if (Deep.Remove(x)) ok++; } return ok; },
                    ok => { LoadDrives(); LoadApps(a.Name + ": " + ok + " leftovers removed" + (ok < sel.Count ? ", " + (sel.Count - ok) + " not removed" : "")); }, ok => a.Name + ": " + ok + " leftovers removed");
            });
        }

        // ---------- Health, startup, updates, tools ----------

        void ScanHealth(string after)
        {
            var d = Picked();
            Run("Checking your PC", () => FindHealth(d), l =>
            {
                bool part = stop; lists[HEALTH].EmptyText = "No problems found.";
                lists[HEALTH].SetRows(l.Select(i => new Row { Title = i.Title, Sub = i.Info, Value = i.Value, Checked = i.Fixable, Locked = !i.Fixable, Dim = !i.Bad, Tag = i }));
                int bad = l.Count(i => i.Bad); nav[HEALTH].Sub = bad == 0 ? "Everything looks fine" : bad + (bad == 1 ? " item to check" : " items to check"); SelectionChanged();
                if (part) status.Text = "Check stopped early"; else if (after != null) status.Text = after;
                if (OfferAuto()) BeginInvoke((Action)(() => { AskIcon(); AskAuto(); }));
            });
        }

        void LookIssue() { var r = lists[HEALTH].Selected; if (r != null && ((Issue)r.Tag).Page >= 0) Go(((Issue)r.Tag).Page); }

        void FixIssues()
        {
            var sel = lists[HEALTH].Ticked.Select(r => (Issue)r.Tag).Where(i => i.Fixable).ToList(); if (sel.Count == 0) return;
            string junk = string.Join("\n", sel.Where(i => i.Junk != null).SelectMany(i => i.Junk).Select(j => j.Name + ", " + Core.Human(j.Size)).ToArray()); int sc = sel.Where(i => i.Shortcuts != null).Sum(i => i.Shortcuts.Count);
            if (!AskDialog.Ask(this, "Fix the selected items?", (junk != "" ? "Deleted permanently:\n" + junk : "") + (junk != "" && sc > 0 ? "\n\n" : "") + (sc > 0 ? sc + " broken shortcuts go to the Recycle Bin." : ""), "Fix", false)) return;
            var shut = AskClose(sel.Where(i => i.Junk != null).SelectMany(i => i.Junk).ToList()); long before = FreeNow();
            Run("Fixing selected items", () =>
            {
                CloseApps(shut); long freed = CleanAll(sel.Where(i => i.Junk != null).SelectMany(i => i.Junk).ToList()); var dead = sel.Where(i => i.Shortcuts != null).SelectMany(i => i.Shortcuts).ToList();
                for (int i = 0; i < dead.Count && !stop; i++) { Track.Go(i + 1, dead.Count, "Broken shortcut"); Core.Log((Native.Recycle(dead[i]) ? "Recycled " : "Not recycled ") + dead[i]); }
                return freed;
            }, f => ScanJunk(null, () => ScanHealth(Core.Human(f) + " cleaned")), f => f == 0 && Track.Moved > 0 ? Track.Moved + " shortcuts removed" : CleanText(f, before));
        }

        void TickHeat()
        {
            if (reading) return; reading = true;
            ThreadPool.QueueUserWorkItem(o =>
            {
                List<HeatReading> l = null; List<KeyValuePair<string, double>> b = null; try { l = ReadHeat(); b = Heat.Busy(); } catch (Exception) { }
                try { BeginInvoke((Action)(() => { reading = false; heatRead = true; ShowHeat(l ?? new List<HeatReading>(), b ?? new List<KeyValuePair<string, double>>()); })); } catch (Exception) { reading = false; }
            });
        }

        void ShowHeat(List<HeatReading> l, List<KeyValuePair<string, double>> busyNow)
        {
            heat = l; chart.Add(l); chart.Height = l.Count == 0 ? 0 : Theme.S(210); if (l.Count > 0) nav[HEAT].Sub = l.Where(x => !x.Name.StartsWith("Disk")).Concat(l).First().C.ToString("0") + " \u00B0C, " + (l.Any(x => x.State == "Hot") ? "hot" : l.Any(x => x.State == "Warm") ? "warm" : "normal");
            lists[HEAT].EmptyText = "Windows gives no temperature on this PC. The maker's own app, such as MyASUS, can show it.";
            var rows = l.Select(x => new Row { Title = x.Name, Sub = x.Info + ". Lowest " + chart.Low(x.Name).ToString("0") + ", highest " + chart.High(x.Name).ToString("0"), Extra = x.State, Value = x.C.ToString("0") + " \u00B0C", Tag = x }).ToList();
            rows.AddRange(busyNow.Select(x => new Row { Title = x.Key, Sub = "Using the processor now", Value = x.Value.ToString("0") + "%", Dim = true, Tag = x.Key }));
            lists[HEAT].Refill(rows); if (page == HEAT && !busy) SelectionChanged();
        }

        // Asked once, on the first start after this feature arrived.
        void AskAuto()
        {
            if (busy || !OfferAuto()) return; const string key = @"Software\CDriveCleaner";
            try { using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(key)) { if (k.GetValue("AskedStartup") != null) return; k.SetValue("AskedStartup", 1); } } catch (Exception) { return; }
            if (!AskDialog.Ask(this, "Clean junk when the PC starts?", "Five minutes after you sign in, temp files older than " + Prefs.TempText + " and crash files are deleted. One notification shows what was cleaned, the free space and the temperature.\n\nYour own files, the Recycle Bin and browser data are never touched. You can turn this off in Tools.", "Turn on", false, "Not now")) return;
            Run("Turning on startup cleaning", () => Heat.Schedule(Heat.AtStart, true), ok => { status.Text = ok ? "Junk is cleaned at every start" : "Startup cleaning could not be set"; }, ok => ok ? "Startup cleaning is on" : "Startup cleaning could not be set");
        }

        void ScanStart(string after)
        {
            Run("Loading startup items", () => FindStart().Where(s => !App.Store || s.Kind != StartKind.Service && s.Kind != StartKind.Task).ToList(), l =>
            {
                lists[START].EmptyText = "Nothing starts by itself.";
                lists[START].SetRows(l.Select(s => new Row { Title = s.Name, Sub = s.On ? s.Advice : App.Store ? "Turned off" : "Turned off. Select it to turn it back on", Extra = s.KindText, Value = s.On ? "On" : "Off", Dim = !s.On, Locked = !s.On || s.Security, Checked = s.On && s.Suggest, Tag = s }));
                nav[START].Sub = l.Count(s => s.On) + " run by themselves"; if (after != null) status.Text = after;
            });
        }

        void StopStartup()
        {
            var sel = lists[START].Ticked.Select(r => (StartItem)r.Tag).Where(s => s.On && !s.Security).ToList(); if (sel.Count == 0) return; bool deep = sel.Any(s => s.Kind == StartKind.Service || s.Kind == StartKind.Task);
            if (!AskDialog.Ask(this, sel.Count + (sel.Count == 1 ? " item" : " items") + ": stop from starting with the PC?", string.Join("\n", sel.Take(14).Select(s => s.Name).ToArray()) + (sel.Count > 14 ? "\nand " + (sel.Count - 14) + " more" : "") + "\n\nNothing is uninstalled. The apps still open when you click them, and you can turn each one back on here." + (deep ? " Some are services or scheduled tasks, so their app may start a little slower." : ""), "Turn off " + sel.Count, false)) return;
            Run("Turning off startup items", () => { int ok = 0, k = 0; foreach (var s in sel) { if (stop) break; Track.Go(++k, sel.Count, s.Name); if (Pro.SetStartup(s, false)) ok++; } return ok; },
                ok => ScanStart(ok + " turned off"), ok => ok + " of " + sel.Count + " turned off. Restart the PC to feel the difference");
        }

        void StartAgain()
        {
            var r = lists[START].Selected; if (r == null) return; var s = (StartItem)r.Tag; if (s.On) return;
            Run("Turning on " + s.Name, () => Pro.SetStartup(s, true), ok => ScanStart(ok ? s.Name + " is on" : s.Name + " did not change. It may be protected"));
        }

        void ScanUpdates(string after)
        {
            Run("Checking for app updates", () => FindUpdates(), l =>
            {
                if (stop) { status.Text = "Update check stopped"; return; }
                lists[UPDATES].EmptyText = l == null ? "winget did not run. Install or update \"App Installer\" from the Microsoft Store, then check again." : "winget found no updates.";
                lists[UPDATES].SetRows((l ?? new List<UpdateItem>()).Select(u => new Row { Title = u.Name, Sub = u.Id, Extra = "Now: " + u.Old, Value = u.New, Tag = u }));
                nav[UPDATES].Sub = l == null ? "winget not found" : l.Count == 0 ? "All up to date" : l.Count + " updates available"; if (after != null) status.Text = after;
            });
        }

        void UpdateApps()
        {
            var sel = lists[UPDATES].Ticked.Select(r => (UpdateItem)r.Tag).ToList(); if (sel.Count == 0) return;
            if (!AskDialog.Ask(this, sel.Count + ": update these apps?", string.Join("\n", sel.Take(12).Select(u => u.Name + ", " + u.New).ToArray()) + (sel.Count > 12 ? "\nand " + (sel.Count - 12) + " more" : "") + "\n\nClose these apps first. Continuing accepts their license terms.", "Update", false)) return;
            Run("Updating apps", () => { int ok = 0, k = 0; foreach (var u in sel) { if (stop) break; Track.Go(++k, sel.Count, u.Name + " " + u.New); if (Pro.Update(u, () => stop)) ok++; } return ok; },
                ok => ScanUpdates(ok + " apps updated" + (ok < sel.Count ? ", " + (sel.Count - ok) + " failed" : "")), ok => ok + " of " + sel.Count + " apps updated");
        }

        void LoadTools(string after)
        {
            string d = (picked == "" ? Native.SystemDrive : picked).TrimEnd('\\');
            Run("Loading tools", () => FindTools(d), l => { lists[TOOLS].SetRows(l.Select(t => new Row { Title = t.Name, Sub = t.Info, Value = t.Toggle ? (t.On ? "On" : "Off") : "", Tag = t })); if (after != null) status.Text = after; });
        }

        protected virtual string FindBoot() { return Boot.Report(); }
        void ShowBoot() { Run("Reading start and shutdown times", () => { Track.Go(1, 1, "Reading what Windows measured", true); return FindBoot(); }, text => { using (var d = new TextDialog("Start and shutdown times", text, false, false, "Copy", () => Clipboard.SetText(text.Replace("\n", "\r\n")))) d.ShowDialog(this); }); }

        void RunTool()
        {
            var r = lists[TOOLS].Selected; if (r == null) return; var t = (Tool)r.Tag;
            if (t.Toggle) { bool on = !t.On; Run("Changing the setting", () => Pro.SetTool(t, on), ok => LoadTools(ok ? t.Name + (on ? ": on" : ": off") : "The setting did not change")); return; }
            if (t.Open == App.LogFile) { TextDialog.History(this); return; }
            if (t.Open == "boot") { ShowBoot(); return; }
            if (t.Open != null) { Open(t.Open, ""); return; }
            if (!AskDialog.Ask(this, t.Name, t.Info + "." + (t.AskText == null ? "" : "\n\n" + t.AskText) + "\n\nProgress is shown here while it runs.", "Run", false)) return;
            Run(t.Name, () => Pro.RunTool(t, () => stop), code => LoadTools(t.Name + (code == 0 ? " finished" : " ended with code " + code)), code => t.Name + (code == 0 ? ": finished" : ": ended with code " + code + ", see the activity below"));
        }

        void ScanMem(string after)
        {
            Run("Loading programs...", () => FindMemory(), l =>
            {
                lists[MEM].SetRows(l.Select(m => { bool keep = m.System || Pro.LooksSecurity(m.Name + " " + m.Path); return new Row { Title = m.Name, Sub = m.System ? "Part of Windows, cannot be closed" : keep ? "Security program, kept on" : "Your program", Extra = m.Pids.Count + " process", Value = Core.Human(m.Ram), Dim = keep, Locked = keep, Tag = m }; }));
                if (after != null) status.Text = after;
            });
        }

        void CloseProgram()
        {
            var sel = lists[MEM].Ticked.Select(r => (MemEntry)r.Tag).ToList(); if (sel.Count == 0) return; var r0 = Ram(); long before = r0 == null ? 0 : r0[1];
            if (!AskDialog.Ask(this, sel.Count + (sel.Count == 1 ? " program" : " programs") + ": close?", string.Join("\n", sel.Take(12).Select(x => x.Name + ", " + Core.Human(x.Ram)).ToArray()) + "\n\nSave your work in them first.", "Close", false)) return;
            Run("Closing programs", () =>
            {
                var left = new List<MemEntry>(); int k = 0;
                foreach (var x in sel) { if (stop) break; Track.Go(++k, sel.Count, "Closing " + x.Name); if (Core.CloseNicely(x)) Core.Log("Closed " + x.Name); else { left.Add(x); Core.Log("Still running: " + x.Name); } }
                return left;
            }, left =>
            {
                if (left.Count == 0) { Run("Checking memory", () => true, x => ScanMem(null), x => RamText(before)); return; }
                if (!AskDialog.Ask(this, left.Count + (left.Count == 1 ? " program is" : " programs are") + " still running", string.Join("\n", left.Take(12).Select(x => x.Name).ToArray()) + "\n\nMost of these run in the background. Force closing loses any unsaved work.", "Force close", true)) { ScanMem(null); return; }
                Run("Closing programs", () => { int k = 0; foreach (var x in left) { if (stop) break; Track.Go(++k, left.Count, "Force closing " + x.Name); Core.Log((Core.ForceClose(x) ? "Force closed " : "Could not close ") + x.Name); } return true; }, x => ScanMem(null), x => RamText(before));
            });
        }

        string RamText(long before)
        {
            var r = Ram(); if (r == null) return "Programs closed"; Track.Log("Free RAM before: " + Core.Human(before)); Track.Log("Free RAM now: " + Core.Human(r[1])); return "Free RAM: " + Core.Human(before) + " before, " + Core.Human(r[1]) + " now";
        }

        void Open(string exe, string args)
        {
            try { Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true }); }
            catch (Exception ex) { status.Text = "Could not open: " + ex.Message; }
        }
    }
}
