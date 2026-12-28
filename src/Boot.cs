using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace CDriveCleaner
{
    // How long the PC takes to start and shut down, and what held it up. Windows measures this itself; it is only read here.
    public static class Boot
    {
        public class Ev
        {
            public int Id; public DateTime Time; public Dictionary<string, string> Data = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public double Sec(string n) { string v; double d; return Data.TryGetValue(n, out v) && double.TryParse(v, NumberStyles.Any, CultureInfo.InvariantCulture, out d) ? d / 1000 : 0; }
            public string Text(string n) { string v; return Data.TryGetValue(n, out v) ? v.Trim().Trim('\0') : ""; }
        }

        public static List<Ev> Parse(string xml)
        {
            var l = new List<Ev>();
            foreach (Match m in Regex.Matches(xml ?? "", @"<Event[ >].*?</Event>", RegexOptions.Singleline))
            {
                var e = new Ev(); int id; DateTime t;
                if (!int.TryParse(Regex.Match(m.Value, @"<EventID[^>]*>(\d+)</EventID>").Groups[1].Value, out id) || !DateTime.TryParse(Regex.Match(m.Value, @"SystemTime=['""]([^'""]+)['""]").Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t)) continue;
                e.Id = id; e.Time = t.ToLocalTime();
                foreach (Match d in Regex.Matches(m.Value, @"<Data Name=['""]([^'""]+)['""]>([^<]*)</Data>")) e.Data[d.Groups[1].Value] = System.Net.WebUtility.HtmlDecode(d.Groups[2].Value);
                l.Add(e);
            }
            return l.OrderByDescending(x => x.Time).ToList();
        }

        public static List<Ev> Read()
        {
            int c; return Parse(Pro.Capture("wevtutil.exe", "qe Microsoft-Windows-Diagnostics-Performance/Operational \"/q:*[System[(EventID &gt;= 100 and EventID &lt;= 110) or (EventID &gt;= 200 and EventID &lt;= 210)]]\" /f:xml /rd:true /c:400".Replace("&gt;", ">").Replace("&lt;", "<"), 60, null, out c));
        }

        static string S(double sec) { return sec >= 90 ? (int)(sec / 60) + " min " + (int)(sec % 60) + " s" : sec.ToString("0") + " s"; }

        // Slowest programs, drivers and services, by the time they took on average.
        public static List<string> Slow(IEnumerable<Ev> l, int from, int to)
        {
            return l.Where(e => e.Id > from && e.Id <= to).Select(e => new { Name = e.Text("FriendlyName") != "" ? e.Text("FriendlyName") : e.Text("Name"), T = e.Sec("TotalTime") }).Where(x => x.Name != "" && x.T >= 1)
                .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Select(g => new { g.Key, T = g.Average(x => x.T), N = g.Count() }).OrderByDescending(x => x.T).Take(8).Select(x => x.Key + ":  " + S(x.T) + (x.N > 1 ? ", " + x.N + " times" : "")).ToList();
        }

        public static string Report(List<Ev> l, bool? fast, bool waiting)
        {
            var b = new StringBuilder(); var on = l.Where(e => e.Id == 100).ToList(); var off = l.Where(e => e.Id == 200).ToList(); var since = DateTime.Now.AddDays(-30);
            if (on.Count == 0 && off.Count == 0) b.Append("Windows has not recorded any start or shutdown times on this PC.\n\n");
            if (on.Count > 0) { b.Append("PC start, newest first (until the desktop, and until everything is loaded)\n"); foreach (var e in on.Take(12)) b.Append(e.Time.ToString("dd MMM yyyy HH:mm") + "    " + S(e.Sec("MainPathBootTime")) + ",  " + S(e.Sec("BootTime")) + "\n"); b.Append("\n"); }
            if (off.Count > 0) { b.Append("Shutdown, newest first\n"); foreach (var e in off.Take(12)) b.Append(e.Time.ToString("dd MMM yyyy HH:mm") + "    " + S(e.Sec("ShutdownTime")) + "\n"); b.Append("\n"); }
            var s1 = Slow(l.Where(e => e.Time > since), 100, 110); if (s1.Count > 0) b.Append("Slowest at start, last 30 days\n" + string.Join("\n", s1.ToArray()) + "\n\n");
            var s2 = Slow(l.Where(e => e.Time > since), 200, 210); if (s2.Count > 0) b.Append("Slowest at shutdown, last 30 days\n" + string.Join("\n", s2.ToArray()) + "\n\n");
            if (fast.HasValue) b.Append("Fast startup: " + (fast.Value ? "on" : "off. Turning it on makes the PC start faster (Control Panel, Power Options, Choose what the power buttons do)") + "\n");
            if (waiting) b.Append("Windows Update waits for a restart. The next shutdown and start take longer, and that is normal.\n");
            return b.ToString().TrimEnd('\n');
        }

        public static string Report()
        {
            bool? fast = null; bool waiting = false;
            try
            {
                using (var h = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                {
                    using (var k = h.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power")) if (k != null && k.GetValue("HiberbootEnabled") != null) fast = Convert.ToInt32(k.GetValue("HiberbootEnabled")) == 1;
                    using (var k = h.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired")) waiting = k != null;
                }
            }
            catch (Exception) { }
            return Report(Read(), fast, waiting);
        }
    }
}
