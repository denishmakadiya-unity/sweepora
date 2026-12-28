using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Management;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;

namespace CDriveCleaner
{
    public class HeatReading { public string Name, Info; public double C; public int Warm, Hot; public string State { get { return C >= Hot ? "Hot" : C >= Warm ? "Warm" : "Normal"; } } }

    // Temperatures that Windows, the disks and the NVIDIA driver report by themselves. No extra driver is installed.
    public static class Heat
    {
        static List<ManagementObject> Ask(string scope, string q)
        {
            try { using (var s = new ManagementObjectSearcher(scope, q)) return s.Get().Cast<ManagementObject>().ToList(); } catch (Exception) { return new List<ManagementObject>(); }
        }
        static double Num(ManagementBaseObject o, string p) { try { return Convert.ToDouble(o[p] ?? 0); } catch (Exception) { return 0; } }
        public static bool Sane(double c) { return c >= 5 && c <= 125; }
        public static double FromTenthKelvin(double v) { return Math.Round(v / 10 - 273.15, 1); }

        public static List<HeatReading> Read()
        {
            var l = new List<HeatReading>();
            var zones = Ask(@"\\.\root\cimv2", "SELECT * FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation").Select(o => { double h = Num(o, "HighPrecisionTemperature"); return h > 0 ? FromTenthKelvin(h) : Num(o, "Temperature") - 273; }).Where(Sane).ToList();
            if (zones.Count == 0) zones = Ask(@"\\.\root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature").Select(o => FromTenthKelvin(Num(o, "CurrentTemperature"))).Where(Sane).ToList();
            if (zones.Count > 0) l.Add(new HeatReading { Name = "Processor area", Info = "Motherboard sensor near the processor", C = zones.Max(), Warm = 75, Hot = 90 });
            string smi = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe"); int code;
            if (File.Exists(smi)) l.AddRange(ParseNvidia(Pro.Capture(smi, "--query-gpu=name,temperature.gpu --format=csv,noheader,nounits", 10, null, out code)));
            foreach (var d in Ask(@"\\.\root\Microsoft\Windows\Storage", "SELECT * FROM MSFT_PhysicalDisk"))
                try { foreach (ManagementObject r in d.GetRelated("MSFT_StorageReliabilityCounter")) { double c = Num(r, "Temperature"); if (Sane(c)) l.Add(new HeatReading { Name = "Disk: " + d["FriendlyName"], Info = "Storage drive", C = c, Warm = 55, Hot = 70 }); } } catch (Exception) { }
            return l;
        }

        public static List<HeatReading> ParseNvidia(string text)
        {
            var l = new List<HeatReading>();
            foreach (var line in (text ?? "").Split('\n')) { int i = line.LastIndexOf(','); double c; if (i > 0 && double.TryParse(line.Substring(i + 1).Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out c) && Sane(c)) l.Add(new HeatReading { Name = "Graphics: " + line.Substring(0, i).Trim(), Info = "NVIDIA graphics card", C = c, Warm = 75, Hot = 87 }); }
            return l;
        }

        // Share of the whole processor each program used since the last call.
        static Dictionary<int, double> last = new Dictionary<int, double>(); static DateTime when = DateTime.MinValue;
        public static List<KeyValuePair<string, double>> Busy()
        {
            var now = new Dictionary<int, double>(); var use = new Dictionary<string, double>(); double span = (DateTime.UtcNow - when).TotalMilliseconds * Environment.ProcessorCount;
            foreach (var p in Process.GetProcesses())
                using (p) try { if (p.Id == 0) continue; double t = p.TotalProcessorTime.TotalMilliseconds, old; now[p.Id] = t; if (last.TryGetValue(p.Id, out old) && t > old) { double v; use.TryGetValue(p.ProcessName, out v); use[p.ProcessName] = v + (t - old) * 100 / span; } } catch (Exception) { }
            bool first = last.Count == 0; last = now; when = DateTime.UtcNow; return first ? new List<KeyValuePair<string, double>>() : use.Where(x => x.Value >= 1).OrderByDescending(x => x.Value).Take(4).ToList();
        }

        // ---------- Scheduled cleaning ----------

        public const string AtStart = "Drive Cleaner Startup", Weekly = "Drive Cleaner Auto";

        // Task file for Windows. Also runs on battery, which the plain schtasks command would not.
        public static string TaskXml(string exe, string args, string user, bool atStart)
        {
            Func<string, string> x = System.Security.SecurityElement.Escape;
            return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><RegistrationInfo><Description>Cleans temporary files with Sweepora</Description></RegistrationInfo><Triggers>"
                + (atStart ? "<LogonTrigger><Enabled>true</Enabled><UserId>" + x(user) + "</UserId><Delay>PT5M</Delay></LogonTrigger>" : "<CalendarTrigger><StartBoundary>2026-01-04T13:00:00</StartBoundary><Enabled>true</Enabled><ScheduleByWeek><DaysOfWeek><Sunday /></DaysOfWeek><WeeksInterval>1</WeeksInterval></ScheduleByWeek></CalendarTrigger>")
                + "</Triggers><Principals><Principal id=\"Author\"><UserId>" + x(user) + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals><Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><StartWhenAvailable>true</StartWhenAvailable><ExecutionTimeLimit>PT" + (atStart ? "10M" : "1H") + "</ExecutionTimeLimit><Priority>7</Priority></Settings><Actions Context=\"Author\"><Exec><Command>"
                + x(exe) + "</Command><Arguments>" + x(args) + "</Arguments></Exec></Actions></Task>";
        }

        public static string Copy { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Drive Cleaner", "CDriveCleaner.exe"); } }

        // The tasks run with admin rights, so they use a copy in Program Files that other programs cannot swap.
        static void PutCopy()
        {
#if STORE
            return;
#else
            string me = Application.ExecutablePath; if (Copy.Equals(me, StringComparison.OrdinalIgnoreCase)) return; Directory.CreateDirectory(Path.GetDirectoryName(Copy)); File.Copy(me, Copy, true);
#endif
        }
        public static void RefreshCopy()
        {
#if STORE
            return;
#else
            try
            {
                if (!File.Exists(Copy)) return; string old = FileVersionInfo.GetVersionInfo(Copy).FileVersion; Version v;
                if (!Version.TryParse(old ?? "", out v) || v < System.Reflection.Assembly.GetExecutingAssembly().GetName().Version) { PutCopy(); if (Pro.TaskOn(AtStart)) Schedule(AtStart, true); }   // early builds carried no version
            }
            catch (Exception) { }
#endif
        }

        public static bool Schedule(string name, bool on)
        {
#if STORE
            return false;
#else
            if (!on) return Pro.Ok("schtasks.exe", "/Delete /F /TN \"" + name + "\"");
            PutCopy(); string user; using (var id = WindowsIdentity.GetCurrent()) user = id.Name; string f = Path.Combine(Path.GetDirectoryName(Copy), "task.xml");
            try { File.WriteAllText(f, TaskXml(Copy, name == AtStart ? "/start" : "/auto", user, name == AtStart), Encoding.Unicode); return Pro.Ok("schtasks.exe", "/Create /F /TN \"" + name + "\" /XML \"" + f + "\""); }
            finally { try { File.Delete(f); } catch (Exception) { } }
#endif
        }

        // Runs five minutes after sign-in, when the PC has finished starting: cleans only what never slows the PC down, then shows one notification.
        public static void StartClean()
        {
#if STORE
            return;
#else
            // Never in the way of a shutdown, and never left running.
            Microsoft.Win32.SystemEvents.SessionEnding += (s, e) => Environment.Exit(0); var limit = new System.Threading.Timer(o => Environment.Exit(0), null, 5 * 60 * 1000, -1);
            long freed = 0; foreach (var j in Core.JunkList(new List<string> { Native.SystemDrive }).Where(j => j.Quick)) { var r = Core.Clean(j, null); freed += r.Freed; Core.Log("At startup, " + j.Name + ": freed " + Core.Human(r.Freed) + " " + r.Note); }
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            var d = Core.Drives().FirstOrDefault(x => x.IsSystem); var t = Read().OrderByDescending(x => x.C).FirstOrDefault(x => !x.Name.StartsWith("Disk"));
            using (var n = new NotifyIcon()) using (var end = new Timer { Interval = 12000 })
            {
                try { n.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { n.Icon = SystemIcons.Information; }
                n.Text = App.Name; n.Visible = true; n.ShowBalloonTip(10000, Core.Human(freed) + " of junk cleaned", Note(d, t), d != null && d.Free < d.Total / 20 ? ToolTipIcon.Warning : ToolTipIcon.Info);
                end.Tick += (s, e) => Application.ExitThread(); end.Start(); Application.Run(); n.Visible = false;
            }
            GC.KeepAlive(limit); Environment.Exit(0);
#endif
        }
        public static string Note(DriveEntry d, HeatReading t)
        {
            return (d == null ? "" : Core.Human(d.Free) + " free on " + d.Name + (d.Free < d.Total / 20 ? ", almost full" : "") + ". ") + (t == null ? "" : t.Name + " " + t.C.ToString("0") + " \u00B0C, " + t.State.ToLowerInvariant() + ".");
        }
    }

    // Last five minutes of every sensor.
    public class HeatChart : Control
    {
        static Color[] Ink { get { return Theme.Dark ? new[] { Color.FromArgb(126, 139, 242), Color.FromArgb(240, 165, 60), Color.FromArgb(70, 200, 175), Color.FromArgb(220, 130, 210) } : new[] { Theme.Neel, Color.FromArgb(201, 118, 0), Color.FromArgb(20, 128, 110), Color.FromArgb(150, 60, 140) }; } } const int Keep = 150;
        readonly List<string> names = new List<string>(); readonly List<List<double>> data = new List<List<double>>();
        public HeatChart() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); BackColor = Theme.Paper; TabStop = false; AccessibleName = "Temperature over the last five minutes"; }
        public void Add(List<HeatReading> l)
        {
            foreach (var r in l) { int i = names.IndexOf(r.Name); if (i < 0) { if (names.Count == Ink.Length) continue; names.Add(r.Name); data.Add(new List<double>()); i = names.Count - 1; } data[i].Add(r.C); if (data[i].Count > Keep) data[i].RemoveAt(0); }
            Invalidate();
        }
        public double Low(string n) { int i = names.IndexOf(n); return i < 0 ? 0 : data[i].Min(); }
        public double High(string n) { int i = names.IndexOf(n); return i < 0 ? 0 : data[i].Max(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Theme.Paper); if (names.Count == 0) return; int left = Theme.S(46), top = Theme.S(28), w = Width - left - Theme.S(6), h = Height - top - Theme.S(16); const double lo = 20, hi = 100;
            foreach (int v in new[] { 20, 40, 60, 80, 100 }) { int y = top + (int)(h * (hi - v) / (hi - lo)); using (var p = new Pen(Theme.Line)) g.DrawLine(p, left, y, left + w, y); Theme.Text(g, v + " \u00B0C", Theme.Small, Theme.Muted, new Rectangle(0, y - Theme.S(10), left, Theme.S(20)), TextFormatFlags.Left); }
            g.SmoothingMode = SmoothingMode.AntiAlias; int x = left;
            for (int i = 0; i < names.Count; i++)
            {
                using (var b = new SolidBrush(Ink[i])) g.FillRectangle(b, x, Theme.S(9), Theme.S(14), Theme.S(4)); int tw = Math.Min(Theme.Width(names[i], Theme.Small), Theme.S(230)); Theme.Text(g, names[i], Theme.Small, Theme.Muted, new Rectangle(x + Theme.S(18), 0, tw + Theme.S(4), Theme.S(21)), TextFormatFlags.Left); x += tw + Theme.S(40);
                var pts = data[i].Select((c, k) => new PointF(left + w - (data[i].Count - 1 - k) * w / (float)(Keep - 1), top + (float)(h * (hi - Math.Max(lo, Math.Min(hi, c))) / (hi - lo)))).ToArray();
                if (pts.Length > 1) using (var p = new Pen(Ink[i], 2f * Theme.K) { LineJoin = LineJoin.Round }) g.DrawLines(p, pts);
                using (var b = new SolidBrush(Ink[i])) g.FillEllipse(b, pts[pts.Length - 1].X - Theme.S(4), pts[pts.Length - 1].Y - Theme.S(4), Theme.S(8), Theme.S(8));
            }
        }
    }
}
