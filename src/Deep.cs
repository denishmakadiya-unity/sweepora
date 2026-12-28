using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace CDriveCleaner
{
    // ---------- What an uninstaller leaves behind ----------

    public enum LeftKind { Folder, Shortcut, RegistryKey, StartupEntry, Service }

    public class Leftover
    {
        public LeftKind Kind; public string Path, ValueName; public long Size; public bool Default = true;
        public RegistryHive Hive; public RegistryView View;   // for registry kinds, Path is the key below the hive
        public string Show { get { return Kind == LeftKind.Folder || Kind == LeftKind.Shortcut ? Path : (Hive == RegistryHive.LocalMachine ? "HKLM\\" : "HKCU\\") + Path + (ValueName == null ? "" : ", " + ValueName); } }
    }

    public static class Deep
    {
        static readonly HashSet<string> Generic = new HashSet<string> { "app", "apps", "application", "applications", "bin", "client", "program", "programs", "programfiles", "game", "games", "launcher", "update", "updater", "data", "tools", "desktop", "common", "commonfiles", "microsoft", "windows", "google", "adobe", "intel", "nvidia", "amd", "temp", "packages", "classes", "policies", "clients", "software", "wow6432node", "registeredapplications", "packagecache", "default", "system", "setup", "install", "installer", "uninstall", "driver", "drivers", "user", "users", "public" };

        // "Demo Editor 2.1 (x64)" -> "demoeditor"
        public static string NameKey(string s)
        {
            s = (s ?? "").ToLowerInvariant();
            s = Regex.Replace(s, @"\([^)]*\)", " ");
            s = Regex.Replace(s, @"\b(x64|x86|64[- ]?bit|32[- ]?bit)\b", " ");
            s = Regex.Replace(s, @"\b(version\s+)?v?\d+(\.\d+)+\w*\b", " ");
            return new string(s.Where(char.IsLetterOrDigit).ToArray());
        }

        static string PublisherKey(string p) { return NameKey(Regex.Replace(p ?? "", @"\b(inc|llc|ltd|corp|corporation|gmbh|co|limited|company|software|the|pvt)\b\.?", " ", RegexOptions.IgnoreCase)); }

        static string Leaf(string folder) { if (folder == null) return null; string f = folder.TrimEnd('\\', '/'); return f.Substring(f.LastIndexOfAny(new[] { '\\', '/' }) + 1); }

        // Exact names that belong to this app alone. Anything another installed app could share is dropped.
        public static HashSet<string> Keys(AppEntry a, IEnumerable<AppEntry> others)
        {
            var k = new HashSet<string>(); string n = NameKey(a.Name), leaf = NameKey(Leaf(a.Folder)), pub = PublisherKey(a.Publisher);
            if (n.Length >= 4) k.Add(n);
            if (leaf.Length >= 3 && leaf != pub && (n.Contains(leaf) || leaf.Contains(n))) k.Add(leaf);
            k.RemoveWhere(Generic.Contains);
            foreach (var o in others)
                foreach (var ok in new[] { NameKey(o.Name), NameKey(Leaf(o.Folder)) })
                    if (ok.Length >= 3) k.RemoveWhere(x => ok.StartsWith(x) || (ok.Length >= 4 && x.StartsWith(ok)));
            return k;
        }

        // Matches children named exactly like the app, and Publisher\App one level down. Never a whole publisher folder.
        public static IEnumerable<string[]> Match(IEnumerable<string> level1, Func<string, IEnumerable<string>> childrenOf, HashSet<string> keys, string publisher, string appName)
        {
            string pub = PublisherKey(publisher), first = NameKey((publisher ?? "").Split(' ')[0]), n = NameKey(appName);
            foreach (var d in level1)
            {
                string dk = NameKey(d);
                if (keys.Contains(dk)) { yield return new[] { d }; continue; }
                if (dk.Length < 3 || (dk != pub && dk != first)) continue;
                foreach (var c in childrenOf(d))
                {
                    string ck = NameKey(c);
                    if (keys.Contains(ck) || (ck.Length >= 3 && keys.Contains(n) && n == dk + ck)) yield return new[] { d, c };   // Google\Chrome for "Google Chrome"
                }
            }
        }

        static IEnumerable<string> DirNames(string p)
        {
            try { return new DirectoryInfo(p).GetDirectories().Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0).Select(d => d.Name).ToList(); }
            catch (Exception) { return new string[0]; }
        }

        static string Norm(string p) { return p.Replace('/', '\\').TrimEnd('\\'); }
        static bool Within(string p, string folder) { return (Norm(p) + "\\").StartsWith(Norm(folder) + "\\", StringComparison.OrdinalIgnoreCase); }

        // A folder is off limits if another app lives in it, or something in it is running.
        public static bool Shared(string folder, IEnumerable<AppEntry> others, IEnumerable<string> running)
        {
            return others.Any(o => o.Folder != null && (Within(o.Folder, folder) || Within(folder, o.Folder))) || running.Any(r => Within(r, folder));
        }

        // ---------- Removing an app whose own uninstaller does not work ----------

        // Null when the app may be removed by force, else the reason why not.
        public static string WhyNotForce(AppEntry a, IEnumerable<AppEntry> all)
        {
            if (a.Folder == null || !Directory.Exists(a.Folder)) return "Its folder is not known.";
            if (a.IsMsi) return "Windows Installer manages it. Use Settings, Apps to remove it.";
            string leaf = NameKey(Leaf(a.Folder)), n = NameKey(a.Name);
            if (Regex.IsMatch(a.Name + " " + a.Publisher, @"\bdrivers?\b|chipset|firmware|visual c\+\+|redistributable|runtime|\.net\b|directx|microsoft|windows|realtek|nvidia|\bintel\b|\bamd\b", RegexOptions.IgnoreCase)) return "It looks like a driver or a part of Windows that other apps need.";
            if (!Guard.MayRemove(a.Folder)) return "Its folder is protected.";
            if (leaf.Length < 3 || Generic.Contains(leaf) || !(n.Contains(leaf) || leaf.Contains(n))) return "Its folder may also hold other things.";
            if (all.Any(o => !(o.Hive == a.Hive && o.RegKey == a.RegKey) && o.Folder != null && (Within(o.Folder, a.Folder) || Within(a.Folder, o.Folder)))) return "Another app is installed in the same folder.";
            if (ServicesIn(a.Folder, true).Count > 0) return "It has installed a Windows driver. Use the maker's own removal tool.";
            return null;
        }

        static string ExeOf(string image)
        {
            image = Environment.ExpandEnvironmentVariables(image ?? "").Trim(); if (image.StartsWith(@"\??\")) image = image.Substring(4); if (image.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase)) return "";
            if (image.StartsWith("\"")) return image.Substring(1).Split('"')[0]; int e = image.IndexOf(".exe", StringComparison.OrdinalIgnoreCase); return e > 0 ? image.Substring(0, e + 4) : image;
        }

        // Names of the services (or kernel drivers) that start from this folder.
        public static List<string> ServicesIn(string folder, bool drivers)
        {
            var l = new List<string>();
            try
            {
                using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) using (var s = b.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
                    foreach (var n in s.GetSubKeyNames()) try { using (var k = s.OpenSubKey(n)) { var img = k.GetValue("ImagePath") as string; int type = Convert.ToInt32(k.GetValue("Type") ?? 0); if (img == null || (type & 0xF) != 0 != drivers) continue; string exe = ExeOf(img); if (exe.Length > 3 && Within(exe, folder)) l.Add(n); } } catch (Exception) { }
            }
            catch (Exception) { }
            return l;
        }

        // Everything the app runs from its folder is stopped, so the files can go.
        public static void StopAll(string folder)
        {
#if !STORE
            foreach (var n in ServicesIn(folder, false)) { Track.Current = n; Pro.Ok("sc.exe", "config \"" + n + "\" start= disabled"); Pro.Ok("sc.exe", "stop \"" + n + "\""); Core.Log("Service stopped: " + n); }
            for (int round = 0; round < 3; round++)
            {
                int left = 0;
                foreach (var p in Process.GetProcesses())
                    using (p) try { string f = p.MainModule.FileName; if (!Within(f, folder)) continue; left++; p.Kill(); p.WaitForExit(4000); Core.Log("Stopped " + f); } catch (Exception) { }
                if (left == 0) break; Thread.Sleep(500);
            }
            foreach (var s in Pro.Startup().Where(x => x.On && x.Kind == StartKind.Task && !string.IsNullOrEmpty(x.Command) && Within(ExeOf(x.Command), folder))) Pro.SetStartup(s, false);
#endif
        }

        public static List<Leftover> Find(AppEntry a, bool dead, Func<bool> cancelled) { return Find(a, dead, cancelled, false); }

        // force: the app is still complete, so its files, shortcuts and services are listed although they exist.
        public static List<Leftover> Find(AppEntry a, bool dead, Func<bool> cancelled, bool force)
        {
            var others = Core.Apps().Where(o => !(o.Hive == a.Hive && o.RegKey == a.RegKey) && !(o.Name == a.Name && o.Uninstall == a.Uninstall)).ToList();
            var running = Core.RunningPrograms().Select(r => r.Key).ToList();
            var keys = Keys(a, others); var res = new List<Leftover>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string, bool> add = (p, tick) =>
            {
                if (!Directory.Exists(p) || (new DirectoryInfo(p).Attributes & FileAttributes.ReparsePoint) != 0 || Shared(p, others, running) || !seen.Add(Norm(p))) return;
                res.Add(new Leftover { Kind = LeftKind.Folder, Path = p, Default = tick, Size = Core.Walk(p, null, cancelled).Sum(f => { try { return f.Length; } catch (Exception) { return 0L; } }) });
            };
            // The install folder is ticked only when its name clearly belongs to the app (some apps are installed straight into D:\Games).
            if (a.Folder != null) { string lk = NameKey(Leaf(a.Folder)), nk = NameKey(a.Name); add(a.Folder, lk.Length >= 3 && !Generic.Contains(lk) && (nk.Contains(lk) || lk.Contains(nk))); }

            string local = Sp(Environment.SpecialFolder.LocalApplicationData), prof = Sp(Environment.SpecialFolder.UserProfile);
            var roots = new[] { local, Path.Combine(local, "Programs"), Sp(Environment.SpecialFolder.ApplicationData), Path.Combine(prof, "AppData", "LocalLow"), Sp(Environment.SpecialFolder.CommonApplicationData), Sp(Environment.SpecialFolder.ProgramFiles), Sp(Environment.SpecialFolder.ProgramFilesX86) };
            foreach (var r in roots.Where(x => x != "").Distinct(StringComparer.OrdinalIgnoreCase))
                foreach (var m in Match(DirNames(r), d => DirNames(Path.Combine(r, d)), keys, a.Publisher, a.Name))
                {
                    if (cancelled()) return res;
                    string p = r; foreach (var x in m) p = Path.Combine(p, x);
                    add(p, true);
                }
            if (a.Folder != null) Shortcuts(a.Folder, res, force);
            if (force) res.InsertRange(0, ServicesIn(a.Folder, false).Select(n => new Leftover { Kind = LeftKind.Service, Hive = RegistryHive.LocalMachine, View = RegistryView.Registry64, Path = @"SYSTEM\CurrentControlSet\Services\" + n, ValueName = null }));
            RegistryLeft(a, keys, dead, res, force);
            return res;
        }

        static string Sp(Environment.SpecialFolder f) { return Environment.GetFolderPath(f); }

        static void Shortcuts(string folder, List<Leftover> res, bool force)
        {
            object sh = null;
            try { var t = Type.GetTypeFromProgID("WScript.Shell"); if (t != null) sh = Activator.CreateInstance(t); } catch (Exception) { }
            if (sh == null) return;
            foreach (var r in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory })
            {
                string root = Sp(r); if (root == "") continue;
                foreach (var f in Core.Walk(root, null, null))
                    try
                    {
                        if (!f.Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase)) continue;
                        var l = sh.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { f.FullName });
                        var target = l.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, l, null) as string;
                        if (!string.IsNullOrEmpty(target) && Within(target, folder) && (force || !File.Exists(target))) res.Add(new Leftover { Kind = LeftKind.Shortcut, Path = f.FullName, Size = f.Length });
                    }
                    catch (Exception) { }
            }
        }

        static void RegistryLeft(AppEntry a, HashSet<string> keys, bool dead, List<Leftover> res, bool force)
        {
            foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
                foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                    try
                    {
                        if (hive == RegistryHive.CurrentUser && view == RegistryView.Registry32) continue;   // HKCU\Software is not split
                        using (var b = RegistryKey.OpenBaseKey(hive, view))
                        {
                            using (var s = b.OpenSubKey("Software"))
                                if (s != null) foreach (var m in Match(s.GetSubKeyNames(), d => SubKeys(s, d), keys, a.Publisher, a.Name))
                                        res.Add(new Leftover { Kind = LeftKind.RegistryKey, Hive = hive, View = view, Path = "Software\\" + string.Join("\\", m) });
                            const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
                            if (a.Folder != null) using (var k = b.OpenSubKey(run))
                                    if (k != null) foreach (var n in k.GetValueNames())
                                        {
                                            var v = k.GetValue(n) as string; if (string.IsNullOrWhiteSpace(v)) continue;
                                            string exe = Core.SplitCommand(v)[0];
                                            if (Within(exe, a.Folder) && (force || !File.Exists(exe))) res.Add(new Leftover { Kind = LeftKind.StartupEntry, Hive = hive, View = view, Path = run, ValueName = n });
                                        }
                        }
                    }
                    catch (Exception) { }
            if (dead && Core.StillInstalled(a)) res.Add(new Leftover { Kind = LeftKind.RegistryKey, Hive = a.Hive, View = a.View, Path = a.RegKey });
        }

        static IEnumerable<string> SubKeys(RegistryKey k, string name) { try { using (var s = k.OpenSubKey(name)) return s == null ? new string[0] : s.GetSubKeyNames(); } catch (Exception) { return new string[0]; } }

        // Files go to the Recycle Bin. Registry keys are saved to a .reg file first and kept if that fails.
        public static bool Remove(Leftover l)
        {
#if STORE
            return false;
#else
            bool ok = false;
            try
            {
                if (l.Kind == LeftKind.Folder || l.Kind == LeftKind.Shortcut) ok = Native.Recycle(l.Path);
                else if (Backup(l) && l.Kind == LeftKind.Service) ok = Pro.Ok("sc.exe", "delete \"" + l.Path.Substring(l.Path.LastIndexOf('\\') + 1) + "\"");
                else if (l.Kind != LeftKind.Service && Backup(l))
                    using (var b = RegistryKey.OpenBaseKey(l.Hive, l.View))
                    {
                        if (l.Kind == LeftKind.StartupEntry) { using (var k = b.OpenSubKey(l.Path, true)) { k.DeleteValue(l.ValueName, false); ok = true; } }
                        else if (l.Path.Count(c => c == '\\') >= 1) { b.DeleteSubKeyTree(l.Path, false); ok = true; }
                    }
            }
            catch (Exception e) { Core.Log("ERROR " + e.Message); }
            Core.Log((ok ? "Leftover removed " : "Leftover kept ") + l.Show);
            return ok;
#endif
        }

        static bool Backup(Leftover l)
        {
            string dir = Path.Combine(App.DataFolder, "registry-backup"); Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".reg");
            var i = new ProcessStartInfo("reg.exe", "export \"" + (l.Hive == RegistryHive.LocalMachine ? "HKLM\\" : "HKCU\\") + l.Path + "\" \"" + file + "\" /y /reg:" + (l.View == RegistryView.Registry32 ? "32" : "64")) { UseShellExecute = false, CreateNoWindow = true };
            using (var p = Process.Start(i)) return p.WaitForExit(30000) && p.ExitCode == 0 && File.Exists(file);
        }

        // True once the app is gone from Windows' list. False if its uninstaller closed and the app is still there.
        public static bool WaitGone(AppEntry a, Process p, Func<bool> cancelled)
        {
            int idle = 0;
            while (!cancelled())
            {
                if (!Core.StillInstalled(a)) { Thread.Sleep(3000); return true; }
                bool active = false;
                try { active = p != null && !p.HasExited; } catch (Exception) { }
                if (!active) active = Process.GetProcesses().Any(x => { using (x) return Regex.IsMatch(x.ProcessName, @"^(au_|un_\w|_iu\w*|_?unins\w*)", RegexOptions.IgnoreCase); });
                idle = active ? 0 : idle + 1;
                if (idle > 16) return false;
                Thread.Sleep(500);
            }
            return false;
        }

        // ---------- Duplicate files ----------

        public static bool IsProject(DirectoryInfo d)
        {
            return Directory.Exists(Path.Combine(d.FullName, ".git")) || (Directory.Exists(Path.Combine(d.FullName, "Assets")) && Directory.Exists(Path.Combine(d.FullName, "ProjectSettings")));
        }

        // Groups of byte-for-byte equal files; the first of each group is the one to keep. Project folders are left out.
        public static List<List<BigFile>> Duplicates(IEnumerable<string> roots, long min, IEnumerable<string> appFolders, Func<bool> cancelled)
        {
            var skip = new HashSet<string>(appFolders, StringComparer.OrdinalIgnoreCase); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var bySize = new Dictionary<long, List<FileInfo>>();
            Track.Go(1, 2, "Listing files", true);
            foreach (var r in roots)
                foreach (var f in Core.Walk(r, null, cancelled, d => Core.SkipFolder(d, r, skip) || IsProject(d)))
                    try
                    {
                        if (f.Length < min || (f.Attributes & (FileAttributes.System | FileAttributes.Offline)) != 0 || (((int)f.Attributes) & 0x440000) != 0 || !seen.Add(f.FullName)) continue;
                        List<FileInfo> l; if (!bySize.TryGetValue(f.Length, out l)) bySize[f.Length] = l = new List<FileInfo>();
                        l.Add(f);
                    }
                    catch (Exception) { }
            var res = new List<List<BigFile>>(); long all = Math.Max(1, bySize.Where(x => x.Value.Count > 1).Sum(x => x.Key * x.Value.Count)), done = 0; Track.Go(2, 2, "Comparing files with the same size");
            foreach (var s in bySize.Where(x => x.Value.Count > 1).OrderByDescending(x => x.Key))
            {
                foreach (var q in s.Value.GroupBy(f => Hash(f, true, cancelled)).Where(g => g.Key != null && g.Count() > 1))
                {
                    if (cancelled()) return res;
                    foreach (var g in q.GroupBy(f => Hash(f, false, cancelled)).Where(g => g.Key != null && g.Count() > 1))
                    {
                        foreach (var f in g.Skip(1)) { Track.Found++; Track.Log("Identical   " + f.FullName); }
                        res.Add(g.OrderBy(f => f.FullName.IndexOf("Downloads", StringComparison.OrdinalIgnoreCase) >= 0).ThenBy(f => f.LastWriteTimeUtc).ThenBy(f => f.FullName.Length)
                            .Select(f => new BigFile { Path = f.FullName, Size = f.Length, LastUsed = f.LastWriteTime }).ToList());
                    }
                }
                done += s.Key * s.Value.Count; Track.Part = done / (double)all;
            }
            return res.OrderByDescending(g => g[0].Size * (g.Count - 1)).ToList();
        }

        static string Hash(FileInfo f, bool quick, Func<bool> cancelled)
        {
            Track.Current = f.FullName;
            try
            {
                using (var h = new SHA256CryptoServiceProvider()) using (var s = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
                {
                    var b = new byte[quick ? 1 << 16 : 1 << 20]; int n;
                    while ((n = s.Read(b, 0, b.Length)) > 0) { if (cancelled()) return null; h.TransformBlock(b, 0, n, null, 0); if (quick) break; }
                    h.TransformFinalBlock(b, 0, 0); return Convert.ToBase64String(h.Hash);
                }
            }
            catch (Exception) { return null; }
        }

        // The kept file must still be there, unchanged, before its copy may go.
        public static bool Intact(BigFile f) { try { var i = new FileInfo(f.Path); return i.Exists && i.Length == f.Size && i.LastWriteTime == f.LastUsed; } catch (Exception) { return false; } }

        // ---------- Folder sizes ----------

        public static FolderNode Measure(string root, Func<bool> cancelled)
        {
            var top = new FolderNode { Path = root, Name = root.TrimEnd('\\') }; var all = new List<FolderNode> { top }; var st = new Stack<FolderNode>(); st.Push(top); long used = 0, sum = 0; try { var di = new DriveInfo(root); used = di.TotalSize - di.TotalFreeSpace; } catch (Exception) { }
            while (st.Count > 0 && !cancelled())
            {
                var n = st.Pop(); FileSystemInfo[] items; Track.Current = n.Path; if (used > 0) Track.Part = Math.Min(0.99, sum / (double)used);
                try { items = new DirectoryInfo(n.Path).GetFileSystemInfos(); } catch (Exception) { continue; }
                foreach (var i in items)
                    try
                    {
                        if (i is DirectoryInfo) { if ((i.Attributes & FileAttributes.ReparsePoint) != 0) continue; var c = new FolderNode { Path = i.FullName, Name = i.Name, Parent = n }; n.Kids.Add(c); all.Add(c); st.Push(c); }
                        else if ((((int)i.Attributes) & 0x441000) == 0) { long len = ((FileInfo)i).Length; n.Own += len; sum += len; Track.Files++; n.OwnFiles++; }
                    }
                    catch (Exception) { }
            }
            for (int i = all.Count - 1; i >= 0; i--) { var n = all[i]; n.Size += n.Own; n.Files += n.OwnFiles; if (n.Parent != null) { n.Parent.Size += n.Size; n.Parent.Files += n.Files; } }
            return top;
        }
    }

    public class FolderNode { public string Path, Name; public long Size, Own; public int Files, OwnFiles; public FolderNode Parent; public List<FolderNode> Kids = new List<FolderNode>(); }
}
