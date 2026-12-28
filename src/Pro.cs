using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace CDriveCleaner
{
    public enum StartKind { Run, Folder, Service, Task }

    public class StartItem
    {
        public StartKind Kind; public string Name, Key, Command = "", Restore = "auto"; public bool On, Machine, Wow, Security; public string Advice = ""; public bool Suggest;
        public string KindText { get { return Kind == StartKind.Service ? "Service" : Kind == StartKind.Task ? "Scheduled task" : "Startup app"; } }
    }
    public class UpdateItem { public string Name, Id, Old, New; }
    public class Issue { public string Title, Info, Value = ""; public int Page = -1; public bool Bad; public List<JunkItem> Junk; public List<string> Shortcuts; public long Size; public bool Fixable { get { return Junk != null || Shortcuts != null; } } }
    public class Tool { public string Name, Info, Open, AskText; public string[] Commands;   // each: program|arguments|text shown
         public bool Toggle, On; public string Task; public string RegPath, RegName; public string[] More = new string[0]; public int OnValue; }

    public static class Pro
    {
        static string Env(string n) { return Environment.GetEnvironmentVariable(n) ?? ""; }
        const string Mine = @"Software\CDriveCleaner\Services";

        // Runs a console program hidden and returns its output, or null if it could not run.
        public static string Capture(string exe, string args, int seconds, Func<bool> cancelled, out int code, bool live = false, Encoding enc = null)
        {
            code = -1;
            try
            {
                var sb = new StringBuilder();
                using (var p = new Process { StartInfo = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = enc ?? Encoding.UTF8 } })
                {
                    p.OutputDataReceived += (s, e) => { if (e.Data == null) return; lock (sb) sb.AppendLine(e.Data); if (live) Live(e.Data); };
                    p.Start(); p.BeginOutputReadLine();
                    for (int i = 0; i < seconds * 4 && !p.WaitForExit(250); i++) if (cancelled != null && cancelled()) break;
                    if (!p.HasExited) { try { p.Kill(); } catch (Exception) { } return null; }
                    p.WaitForExit(); code = p.ExitCode;
                }
                lock (sb) return sb.ToString();
            }
            catch (Exception e) { Core.Log("ERROR " + exe + ": " + e.Message); return null; }
        }
        // Percent lines move the bar, other lines go to the activity log.
        public static double Percent(string s) { var m = Regex.Match(s, @"(\d{1,3}(?:[.,]\d+)?)\s*%"); double v; return m.Success && double.TryParse(m.Groups[1].Value.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) && v <= 100 ? v / 100 : -1; }
        static void Live(string s)
        {
            s = s.Replace("\0", "").Trim(); if (s.Length < 3 || s.Any(c => c >= '\u2580' && c <= '\u259F')) return;
            double p = Percent(s); if (p >= 0) { Track.Vague = false; Track.Part = p; Track.Current = s; } else { Track.Current = s; Track.Log(s); }
        }

        // Runs one tool step by step inside the app. Returns the first exit code that is not 0.
        public static int RunTool(Tool t, Func<bool> cancelled)
        {
#if STORE
            return -1;
#else
            int bad = 0;
            for (int i = 0; i < t.Commands.Length && !cancelled(); i++)
            {
                var c = t.Commands[i].Split(new[] { '|' }, 3); int code; bool system = c[0] == "dism.exe" || c[0] == "sfc.exe";   // never cut these off half way
                Track.Go(i + 1, t.Commands.Length, c[2], true); Core.Log("Running " + c[0] + " " + c[1]);
                string o = Capture(c[0], c[1], 6 * 3600, system ? null : cancelled, out code, true, Encoding.Default); if (o == null) code = -1;
                Core.Log(c[0] + (code == 0 ? " finished" : " ended with code " + code)); if (code != 0 && code != 3010 && bad == 0) bad = code;
            }
            return bad;
#endif
        }

        public static bool Ok(string exe, string args) { int c; return Capture(exe, args, 60, null, out c) != null && c == 0; }

        // ---------- What starts with Windows ----------

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

        public static byte[] ApprovedValue(bool on)   // same format Task Manager writes
        {
            var b = new byte[12]; b[0] = (byte)(on ? 2 : 3); if (!on) BitConverter.GetBytes(DateTime.Now.ToFileTime()).CopyTo(b, 4); return b;
        }
        public static bool IsOn(byte[] v) { return v == null || v.Length == 0 || (v[0] & 1) == 0; }
        public static bool LooksSecurity(string s) { return Regex.IsMatch(s ?? "", @"antivirus|anti-virus|defender|firewall|endpoint|security|avast|avg|kaspersky|bitdefender|norton|mcafee|eset|malwarebytes|quick ?heal|sophos|glasswire|malware", RegexOptions.IgnoreCase); }

        class Rule { public string Match, Why; public bool Off; }
        // First match wins, so the things to keep come first. Unknown items are left to the user.
        static readonly Rule[] Rules =
        {
            new Rule { Match = @"realtek|rtkaud|nahimic|dolby|\bwaves|synaptics|elantech|touchpad|precision ?touch|igfx|\bintel\b|nvidia|nvcontainer|\bamd|radeon|asus|armoury|hotkey|lenovo|dell|hp ?hotkey|bluetooth|wacom|logitech|logioptions", Why = "Keep on: sound, touchpad, graphics or laptop keys" },
            new Rule { Match = @"google ?update|gupdate|edge ?update|mozilla ?maintenance|brave ?update|updater ?service|opera.*auto ?update|adobe ?(acrobat|arm) ?update|armsvc|claude", Why = "Keep on: installs updates or is in use" },
            new Rule { Match = @"google ?drive|dropbox|onedrive|backup", Why = "Keep on if you use it: syncs or backs up your files" },
            new Rule { Match = @"microsoftedgeautolaunch|chromeautolaunch|\bopera|browser ?assistant", Why = "Suggested off: the browser opens fine without it", Off = true },
            new Rule { Match = @"discord|skype|\b(ms-?)?teams|zoom|slack|telegram|whatsapp|viber|messenger", Why = "Suggested off: you can open it when you want to chat", Off = true },
            new Rule { Match = @"steam|epic ?games|epicgames|\borigin\b|ubisoft|uplay|battle\.?net|\briot|gog ?galaxy|gameloft|play ?games|jiogames|battleye|easyanticheat", Why = "Suggested off: starts by itself when you open the game", Off = true },
            new Rule { Match = @"bluestacks|bstk|\bnox|noxvm|ldplayer|memu", Why = "Suggested off: starts when you open the emulator", Off = true },
            new Rule { Match = @"anydesk|teamviewer", Why = "Suggested off: open it when you need remote help", Off = true },
            new Rule { Match = @"itop|iobit|wondershare|tenorshare|mobimover|easeus|disk ?drill|driver ?booster|ccleaner|pc ?manager|powerarchiver|poweriso|utorrent|bittorrent|freemake", Why = "Suggested off: a tool you open only when needed", Off = true },
            new Rule { Match = @"spotify|itunes|quicktime|vlc|ituneshelper", Why = "Suggested off: opens when you play something", Off = true },
            new Rule { Match = @"acrobat|adobe|creative ?cloud|ccxprocess|agsservice|agmservice|corel|send to onenote|onenote|jusched|\bjava|cyberlink", Why = "Suggested off: the app works without its background helper", Off = true },
            new Rule { Match = @"unity ?hub|unityhub|github ?desktop|docker|figma|notion|canva|antigravity|copilot|cortana", Why = "Suggested off: open it when you start work", Off = true },
        };

        public static void Judge(StartItem s)
        {
            if (s.Security) { s.Advice = "Keep on: security program"; return; }
            string about = s.Name + " " + Regex.Replace(s.Command ?? "", @"[A-Za-z]:\\Users\\[^\\]+", "");   // a user name must not decide
            var r = Rules.FirstOrDefault(x => Regex.IsMatch(about, x.Match, RegexOptions.IgnoreCase));
            if (r == null) { s.Advice = "Your choice"; return; }
            s.Advice = r.Why; s.Suggest = r.Off;
        }

        static string ApprovedKey(StartItem s) { return Approved + (s.Kind == StartKind.Folder ? "StartupFolder" : s.Wow ? "Run32" : "Run"); }
        static RegistryKey Hive(bool machine) { return RegistryKey.OpenBaseKey(machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64); }

        public static List<StartItem> Startup()
        {
            var l = new List<StartItem>();
            foreach (var x in new[] { new { M = false, V = RegistryView.Registry64 }, new { M = true, V = RegistryView.Registry64 }, new { M = true, V = RegistryView.Registry32 } })
                try
                {
                    using (var b = RegistryKey.OpenBaseKey(x.M ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, x.V)) using (var k = b.OpenSubKey(RunKey))
                        if (k != null) foreach (var n in k.GetValueNames().Where(n => n != "")) Add(l, new StartItem { Kind = StartKind.Run, Name = n, Key = n, Command = k.GetValue(n) as string ?? "", Machine = x.M, Wow = x.V == RegistryView.Registry32 });
                }
                catch (Exception) { }
            foreach (var m in new[] { false, true })
                try
                {
                    string d = Environment.GetFolderPath(m ? Environment.SpecialFolder.CommonStartup : Environment.SpecialFolder.Startup);
                    if (d != "") foreach (var f in Directory.GetFiles(d).Where(f => !f.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase))) Add(l, new StartItem { Kind = StartKind.Folder, Name = Path.GetFileNameWithoutExtension(f), Key = Path.GetFileName(f), Command = f, Machine = m });
                }
                catch (Exception) { }
            Services(l); try { Tasks(l); } catch (Exception e) { Core.Log("Tasks: " + e.Message); }
            foreach (var s in l) { s.Security = LooksSecurity(s.Name + " " + s.Command); Judge(s); }
            return l.OrderByDescending(s => s.On && s.Suggest).ThenByDescending(s => s.On).ThenBy(s => s.Kind).ThenBy(s => s.Name).ToList();
        }

        static void Add(List<StartItem> l, StartItem s)
        {
            s.On = true;
            try { using (var b = Hive(s.Machine)) using (var k = b.OpenSubKey(ApprovedKey(s))) if (k != null) s.On = IsOn(k.GetValue(s.Key) as byte[]); } catch (Exception) { }
            l.Add(s);
        }

        // Services outside the Windows folder that start by themselves, plus the ones this app switched off.
        static void Services(List<StartItem> l)
        {
            try
            {
                var off = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                using (var k = Registry.CurrentUser.OpenSubKey(Mine)) if (k != null) foreach (var n in k.GetValueNames()) off[n] = k.GetValue(n) as string ?? "auto";
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
                    if (k != null) foreach (var n in k.GetSubKeyNames())
                        try
                        {
                            using (var s = k.OpenSubKey(n))
                            {
                                int start = Convert.ToInt32(s.GetValue("Start", 3)), type = Convert.ToInt32(s.GetValue("Type", 0)); string p = s.GetValue("ImagePath") as string;
                                if ((type & 0x30) == 0 || string.IsNullOrEmpty(p) || (start != 2 && !off.ContainsKey(n))) continue;
                                string exe = Core.SplitCommand(p)[0]; if (!Regex.IsMatch(exe, @"^[A-Za-z]:\\") || Core.IsSystemPath(exe, Env("SystemRoot"))) continue;
                                string name = s.GetValue("DisplayName") as string; if (string.IsNullOrEmpty(name) || name.StartsWith("@")) name = n;
                                l.Add(new StartItem { Kind = StartKind.Service, Name = name, Key = n, Command = exe, Machine = true, On = start == 2, Restore = start == 2 ? (Convert.ToInt32(s.GetValue("DelayedAutostart", 0)) == 1 ? "delayed-auto" : "auto") : off[n] });
                            }
                        }
                        catch (Exception) { }
            }
            catch (Exception) { }
        }

        static dynamic TaskRoot()
        {
            var t = Type.GetTypeFromProgID("Schedule.Service"); if (t == null) return null;
            dynamic s = Activator.CreateInstance(t); s.Connect(); return s.GetFolder("\\");
        }

        static void Tasks(List<StartItem> l)
        {
            dynamic root = TaskRoot(); if (root == null) return;
            var st = new Stack<dynamic>(); st.Push(root);
            while (st.Count > 0)
            {
                dynamic f = st.Pop();
                foreach (dynamic t in f.GetTasks(1))
                    try
                    {
                        string cmd = ""; try { foreach (dynamic a in t.Definition.Actions) { cmd = a.Path; break; } } catch (Exception) { }
                        if (!((string)t.Name).StartsWith("Drive Cleaner ")) l.Add(new StartItem { Kind = StartKind.Task, Name = t.Name, Key = t.Path, Command = cmd ?? "", On = t.Enabled, Machine = true });
                    }
                    catch (Exception) { }
                foreach (dynamic d in f.GetFolders(0)) if ((string)d.Path != "\\Microsoft") st.Push(d);
            }
        }

        // Every switch here can be turned back on from the same list.
        public static bool SetStartup(StartItem s, bool on)
        {
#if STORE
            return false;
#else
            bool ok = false;
            try
            {
                if (s.Kind == StartKind.Service)
                {
                    if (!Regex.IsMatch(s.Key, @"^[^""\r\n]+$")) return false;
                    ok = Ok("sc.exe", "config \"" + s.Key + "\" start= " + (on ? (s.Restore == "delayed-auto" ? "delayed-auto" : "auto") : "demand"));
                    if (ok) using (var k = Registry.CurrentUser.CreateSubKey(Mine)) { if (on) k.DeleteValue(s.Key, false); else k.SetValue(s.Key, s.Restore); }
                }
                else if (s.Kind == StartKind.Task) { dynamic t = TaskRoot().GetTask(s.Key); t.Enabled = on; ok = (bool)t.Enabled == on; }
                else using (var b = Hive(s.Machine)) using (var k = b.CreateSubKey(ApprovedKey(s))) { k.SetValue(s.Key, ApprovedValue(on), RegistryValueKind.Binary); ok = true; }
            }
            catch (Exception e) { Core.Log("ERROR " + e.Message); }
            if (ok) s.On = on; Core.Log("Startup " + (on ? "on " : "off ") + (ok ? "" : "FAILED ") + s.Name);
            return ok;
#endif
        }

        // Ticks only the given Disk Cleanup categories in a private profile and runs it.
        public static void DiskCleanup(string[] handlers, Func<bool> cancelled, out int code)
        {
#if STORE
            code = -1;
#else
            code = -1; const string caches = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches"; const string flag = "StateFlags0077";
            try
            {
                using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) using (var k = b.OpenSubKey(caches))
                    foreach (var n in k.GetSubKeyNames()) using (var h = b.OpenSubKey(caches + "\\" + n, true)) { if (handlers.Contains(n, StringComparer.OrdinalIgnoreCase)) h.SetValue(flag, 2, RegistryValueKind.DWord); else h.DeleteValue(flag, false); }
            }
            catch (Exception e) { Core.Log("ERROR " + e.Message); return; }
            Track.Vague = true; Track.Log("Windows Disk Cleanup is running. It may show its own small window"); Capture("cleanmgr.exe", "/sagerun:77", 3600, null, out code, true);
#endif
        }

        // ---------- Software updates (winget) ----------

        static string Winget() { string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe"); return File.Exists(p) ? p : "winget.exe"; }

        public static List<UpdateItem> Updates(Func<bool> cancelled)
        {
#if STORE
            return null;
#else
            int c; string o = Capture(Winget(), "upgrade --source winget --disable-interactivity", 180, cancelled, out c);
            return o == null ? null : ParseUpdates(o);
#endif
        }

        // winget prints a fixed-width table: Name, Id, Version, Available (and sometimes Source).
        public static List<UpdateItem> ParseUpdates(string text)
        {
            var l = new List<UpdateItem>(); var lines = text.Split('\n').Select(x => x.TrimEnd('\r').Split('\r').Last()).ToList();
            for (int i = 1; i < lines.Count; i++)
            {
                if (!Regex.IsMatch(lines[i], @"^-{20,}\s*$")) continue;
                var h = Regex.Matches(lines[i - 1], @"\S+").Cast<Match>().Select(m => m.Index).ToArray(); if (h.Length < 4) continue;
                for (int j = i + 1; j < lines.Count; j++)
                {
                    string s = lines[j]; if (s.Trim() == "" || s.Length <= h[3]) break;
                    var u = new UpdateItem { Name = s.Substring(0, h[1]).Trim(), Id = s.Substring(h[1], h[2] - h[1]).Trim(), Old = s.Substring(h[2], h[3] - h[2]).Trim(), New = (h.Length > 4 && s.Length > h[4] ? s.Substring(h[3], h[4] - h[3]) : s.Substring(h[3])).Trim() };
                    if (ValidId(u.Id) && u.New != "" && !l.Any(x => x.Id == u.Id)) l.Add(u);
                }
            }
            return l;
        }
        public static bool ValidId(string id) { return Regex.IsMatch(id, @"^[A-Za-z0-9][\w.+\-]*\.[\w.+\-]+$"); }

        public static bool Update(UpdateItem u, Func<bool> cancelled)
        {
#if STORE
            return false;
#else
            int c = -1; bool ok = ValidId(u.Id) && Capture(Winget(), "upgrade --id " + u.Id + " -e --source winget --silent --accept-package-agreements --disable-interactivity", 1800, null, out c, true) != null && c == 0;
            Core.Log((ok ? "Updated " : "Update failed (" + c + ") ") + u.Id); return ok;
#endif
        }

        // ---------- Health check ----------

        public static IEnumerable<string[]> ShortcutTargets()
        {
            object sh = null; try { var t = Type.GetTypeFromProgID("WScript.Shell"); if (t != null) sh = Activator.CreateInstance(t); } catch (Exception) { }
            if (sh == null) yield break;
            foreach (var r in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory })
            {
                string root = Environment.GetFolderPath(r); if (root == "") continue;
                foreach (var f in Core.Walk(root, null, null))
                {
                    if (!f.Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase)) continue;
                    string target = null; try { dynamic d = sh; target = d.CreateShortcut(f.FullName).TargetPath; } catch (Exception) { }
                    if (!string.IsNullOrEmpty(target)) yield return new[] { f.FullName, target };
                }
            }
        }

        // Only a target on a drive that is plugged in right now can be called missing.
        public static bool IsBroken(string target, IEnumerable<string> readyDrives)
        {
            return Regex.IsMatch(target, @"^[A-Za-z]:\\") && readyDrives.Any(d => target.StartsWith(d, StringComparison.OrdinalIgnoreCase)) && target.IndexOf("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase) < 0 && !File.Exists(target) && !Directory.Exists(target);
        }

        static List<ManagementBaseObject> Wmi(string scope, string q)
        {
            try { using (var s = new ManagementObjectSearcher(scope, q)) return s.Get().Cast<ManagementBaseObject>().ToList(); } catch (Exception e) { Core.Log("WMI " + q + ": " + e.Message); return null; }
        }

        // Last 30 days of one kind of event, counted by its first data field.
        static Dictionary<string, int> Events(string log, string query)
        {
            int c; return CountEvents(Capture("wevtutil.exe", "qe " + log + " \"/q:*[System[" + query + " and TimeCreated[timediff(@SystemTime) <= 2592000000]]]\" /f:xml /rd:true /c:1000", 60, null, out c));
        }
        public static Dictionary<string, int> CountEvents(string xml)
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (Match e in Regex.Matches(xml ?? "", @"<Event[ >].*?</Event>", RegexOptions.Singleline))
            {
                string n = System.Net.WebUtility.HtmlDecode(Regex.Match(e.Value, @"<Data[^>]*>([^<]*)</Data>").Groups[1].Value); int c; d.TryGetValue(n, out c); d[n] = c + 1;
            }
            return d;
        }

        public static List<Issue> Health(List<DriveEntry> drives, int pJunk, int pFiles, int pDown, int pStart, int pHeat, int pTools, Func<bool> cancelled)
        {
            var l = new List<Issue>();
            Track.Go(1, 5, "Checking junk files");
            var junk = Core.JunkList(drives.Select(d => d.Root).ToList()).Where(j => j.Default).ToList(); for (int q = 0; q < junk.Count; q++) { Track.Part = q / (double)junk.Count; junk[q].Size = Core.Measure(junk[q], cancelled); } junk = junk.Where(j => j.Size > 0).ToList();
            if (junk.Count > 0) l.Add(new Issue { Title = "Junk files", Info = string.Join(", ", junk.Select(j => j.Name).ToArray()), Junk = junk, Size = junk.Sum(j => j.Size), Value = Core.Human(junk.Sum(j => j.Size)), Page = pJunk, Bad = true });
            if (cancelled()) return l;
            Track.Go(2, 5, "Checking shortcuts");
            var ready = drives.Select(d => d.Root).ToList(); var dead = ShortcutTargets().Where(x => IsBroken(x[1], ready)).Select(x => x[0]).ToList();
            if (dead.Count > 0) l.Add(new Issue { Title = "Broken shortcuts", Info = "The app they open is gone: " + string.Join(", ", dead.Select(Path.GetFileNameWithoutExtension).Take(6).ToArray()), Shortcuts = dead, Value = dead.Count + "", Bad = true });
            var dls = Core.Downloads(Core.DownloadsFolder(), cancelled); long ds = dls.Sum(f => f.Size);
            if (ds >= 1L << 30) l.Add(new Issue { Title = "Downloads folder is large", Info = dls.Count + " items. Old setup files and archives are usually safe to remove", Value = Core.Human(ds), Page = pDown, Bad = true });
            Track.Go(3, 5, "Checking drive health");
            foreach (var d in drives.Where(d => d.Total > 0 && d.Free < d.Total / 10)) l.Add(new Issue { Title = d.Name + " is almost full", Info = "See Large files for what you can remove", Value = Core.Human(d.Free) + " free", Page = pFiles, Bad = true });
            var disks = Wmi(@"\\.\root\Microsoft\Windows\Storage", "SELECT FriendlyName, HealthStatus FROM MSFT_PhysicalDisk");
            if (disks != null) foreach (var d in disks) { int h = Convert.ToInt32(d["HealthStatus"] ?? 5); l.Add(new Issue { Title = "Disk: " + d["FriendlyName"], Info = h == 0 ? "Windows reports this disk is healthy" : h == 5 ? "This disk does not report its health" : "This disk may be failing. Back up your important files now", Value = h == 0 ? "Healthy" : h == 5 ? "Unknown" : "At risk", Bad = h == 1 || h == 2 }); }
            if (!App.Store) foreach (var h in Heat.Read()) l.Add(new Issue { Title = h.Name + " temperature", Info = h.State == "Normal" ? "This is a normal temperature" : "Close heavy programs, and keep the air vents clean and open", Value = h.C.ToString("0") + " \u00B0C", Page = pHeat, Bad = h.State == "Hot" });
            Track.Go(4, 5, "Checking antivirus");
            var av = Wmi(@"\\.\root\SecurityCenter2", "SELECT displayName, productState FROM AntiVirusProduct");
            if (av != null) { var on = av.Where(a => AvOn(Convert.ToInt32(a["productState"]))).Select(a => a["displayName"] + "").ToList(); l.Add(new Issue { Title = "Antivirus", Info = on.Count > 0 ? string.Join(", ", on.ToArray()) : "No active antivirus found. Open Windows Security and turn it on", Value = on.Count > 0 ? "On" : "Off", Bad = on.Count == 0, Page = pTools }); }
            Track.Go(5, 5, "Checking startup and crash reports");
            int st = Startup().Count(s => s.On && s.Kind != StartKind.Task && (!App.Store || s.Kind != StartKind.Service)); if (st > 0) l.Add(new Issue { Title = "Programs that start with the PC", Info = "Turning off the ones you do not need makes the PC start faster", Value = st + "", Page = pStart, Bad = st > 8 });
            foreach (var c in Events("Application", "Provider[@Name='Application Error'] and EventID=1000").OrderByDescending(x => x.Value).Take(4))
                l.Add(new Issue { Title = c.Key + " crashed", Info = "In the last 30 days. Updating or reinstalling it often helps", Value = c.Value + (c.Value == 1 ? " time" : " times"), Bad = c.Value >= 3 });
            int bs = Events("System", "Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001").Values.Sum(), pw = Events("System", "Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41").Values.Sum();
            if (bs > 0) l.Add(new Issue { Title = "Blue screen", Info = "In the last 30 days. Install Windows and driver updates" + (App.Store ? "" : ", or try Repair Windows files in Tools") + "", Value = bs + (bs == 1 ? " time" : " times"), Page = pTools, Bad = true });
            if (pw > 0) l.Add(new Issue { Title = "PC shut down unexpectedly", Info = "In the last 30 days. Power cuts, freezes or overheating can cause this", Value = pw + (pw == 1 ? " time" : " times"), Page = pTools, Bad = true });
            var up = TimeSpan.FromMilliseconds(Native.Uptime()); if (up.TotalDays >= 7) l.Add(new Issue { Title = "PC has not been restarted for days", Info = "A restart clears memory and finishes updates", Value = (int)up.TotalDays + " days", Bad = true });
            foreach (var i in l) Track.Log((i.Bad ? "Needs attention   " : "OK   ") + i.Title + (i.Value == "" ? "" : ",  " + i.Value)); Track.Found = l.Count(i => i.Bad);
            return l.OrderByDescending(i => i.Fixable).ThenByDescending(i => i.Bad).ToList();
        }
        public static bool AvOn(int state) { return ((state >> 12) & 0xF) == 1; }

        // ---------- Tools ----------

        public static List<Tool> Tools(string drive)
        {
#if STORE
            return new List<Tool>();
#else
            const string cv = @"Software\Microsoft\Windows\CurrentVersion\"; string mp = Path.Combine(Env("ProgramFiles"), "Windows Defender", "MpCmdRun.exe");
            var l = new List<Tool>
            {
                new Tool { Name = "Clean junk when the PC starts", Info = "Five minutes after you sign in: temp and crash files only, then one notification", Toggle = true, Task = Heat.AtStart },
                new Tool { Name = "Start and shutdown times", Info = "How long this PC takes, day by day, and which programs slow it down", Open = "boot" },
                new Tool { Name = "Create a restore point", Info = "Lets you take Windows settings back to today if something goes wrong", Commands = new[] { "powershell.exe|-NoProfile -Command \"Checkpoint-Computer -Description 'Drive Cleaner' -RestorePointType MODIFY_SETTINGS -ErrorAction Stop\"|Creating a restore point" } },
                new Tool { Name = "Repair Windows files", Info = "Finds and fixes damaged system files (DISM and SFC). Takes 15 to 45 minutes, needs internet", Commands = new[] { "dism.exe|/Online /Cleanup-Image /RestoreHealth|Repairing the Windows image", "sfc.exe|/scannow|Checking and repairing system files" } },
                new Tool { Name = drive + " error check", Info = "Looks for drive errors while the PC keeps running (chkdsk)", Commands = new[] { "chkdsk.exe|" + drive + " /scan|Checking " + drive } },
                new Tool { Name = drive + " optimize", Info = "TRIM for an SSD, defrag for a hard disk. Windows picks the right one", Commands = new[] { "defrag.exe|" + drive + " /O /U /V|Optimizing " + drive } },
                new Tool { Name = "Virus scan", Info = "Quick scan with Windows Defender", Commands = new[] { mp + "|-Scan -ScanType 1|Scanning for viruses" } },
                new Tool { Name = "Clean up old Windows updates", Info = "Removes replaced update parts. Old updates cannot be uninstalled afterwards", AskText = "Replaced update parts are removed for good. If an update causes trouble, uninstalling it will be harder.", Commands = new[] { "dism.exe|/Online /Cleanup-Image /StartComponentCleanup|Removing old update parts" } },
                new Tool { Name = "Clear the DNS cache", Info = "Helps when a website does not open", Commands = new[] { "ipconfig.exe|/flushdns|Clearing the DNS cache" } },
                new Tool { Name = "Driver updates", Info = "Opens the optional drivers in Windows Update", Open = "ms-settings:windowsupdate-optionalupdates" },
                new Tool { Name = "Activity history", Info = "Everything this app has done, with dates", Open = App.LogFile },
                new Tool { Name = "Clean junk every week", Info = "Sundays at 1 PM. Temp, cache and crash files only, never the Recycle Bin or your files", Toggle = true, Task = Heat.Weekly },
                new Tool { Name = "Privacy: turn off advertising ID", Info = "Apps cannot use your advertising ID", Toggle = true, RegPath = cv + "AdvertisingInfo", RegName = "Enabled" },
                new Tool { Name = "Privacy: turn off tailored suggestions", Info = "Microsoft does not use your diagnostic data for tips and ads", Toggle = true, RegPath = cv + "Privacy", RegName = "TailoredExperiencesWithDiagnosticDataEnabled" },
                new Tool { Name = "Turn off suggested apps in Start", Info = "Windows does not install or suggest apps by itself", Toggle = true, RegPath = cv + "ContentDeliveryManager", RegName = "SilentInstalledAppsEnabled", More = new[] { "SystemPaneSuggestionsEnabled", "SubscribedContent-338388Enabled" } },
            };
            foreach (var t in l.Where(t => t.Toggle)) t.On = t.Task != null ? TaskOn(t.Task) : RegOn(t);
            return l;
#endif
        }

        static bool RegOn(Tool t) { try { using (var k = Registry.CurrentUser.OpenSubKey(t.RegPath)) return k != null && Convert.ToInt32(k.GetValue(t.RegName, 1)) == 0; } catch (Exception) { return false; } }
        public static bool TaskOn(string name) { return Env("SystemRoot") != "" && Environment.OSVersion.Platform == PlatformID.Win32NT && Ok("schtasks.exe", "/Query /TN \"" + name + "\""); }

        public static bool SetTool(Tool t, bool on)
        {
#if STORE
            return false;
#else
            bool ok = false;
            try
            {
                if (t.Task != null) ok = Heat.Schedule(t.Task, on);
                else using (var k = Registry.CurrentUser.CreateSubKey(t.RegPath)) { foreach (var n in new[] { t.RegName }.Concat(t.More)) k.SetValue(n, on ? 0 : 1, RegistryValueKind.DWord); ok = true; }
            }
            catch (Exception e) { Core.Log("ERROR " + e.Message); }
            Core.Log("Setting " + (on ? "on " : "off ") + (ok ? "" : "FAILED ") + t.Name); return ok;
#endif
        }

        public static long AutoClean()
        {
            long freed = 0;
            foreach (var j in Core.JunkList(new List<string> { Native.SystemDrive }).Where(j => j.Default)) { var r = Core.Clean(j, null); freed += r.Freed; Core.Log("Auto, " + j.Name + ": freed " + Core.Human(r.Freed) + " " + r.Note); }
            return freed;
        }
    }
}
