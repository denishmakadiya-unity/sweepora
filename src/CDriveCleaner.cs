using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;


namespace CDriveCleaner
{
    // ---------- Cleaning logic (no UI) ----------

    public class JunkItem
    {
        public string Name, Info;
        public List<string> Folders = new List<string>();
        public List<string> SingleFiles = new List<string>();
        public int MinAgeHours;          // files newer than this are never touched
        public string[] Processes = new string[0];   // skip if any of these is running
        public string Service;           // Windows service to pause while cleaning
        public bool IsRecycleBin; public string Drive;   // Drive: root whose Recycle Bin this is
        public bool Default = true;
        public long Size;
        public bool Whole;               // the folders themselves go too
        public bool Dev; public string Kind = ""; public DateTime? Used; public string Root;   // a project or a developer cache, shown on the Projects page
        public bool Quick;               // safe to clean at every start of the PC
        public string Script;            // PowerShell command that Windows provides for this item
        public string[] Handlers;        // Disk Cleanup categories, for files only Windows may remove
    }

    public class CleanResult { public bool Blocked; public long Freed; public int Deleted, Skipped; public string Note = ""; }

    public class DriveEntry
    {
        public string Root, Label = ""; public long Total, Free; public bool IsSystem;
        public string Name { get { return Root.TrimEnd('\\'); } }
    }

    public class BigFile { public bool IsFolder; public string Path, Kind = ""; public long Size; public DateTime LastUsed; }

    public class AppEntry
    {
        public string Name, Publisher, Uninstall; public long Size; public DateTime? Installed; public bool IsMsi;
        public string Folder; public bool Startup; public int Running; public RegistryHive Hive; public RegistryView View; public string RegKey; public long Ram; public DateTime? LastUsed;
    }

    public class MemEntry { public string Name, Path; public long Ram; public List<int> Pids = new List<int>(); public bool System; }

    public static class Core
    {
        public static string Human(long b)
        {
            if (b >= 1L << 40) return (b / (double)(1L << 40)).ToString("0.00") + " TB";
            if (b >= 1L << 30) return (b / (double)(1L << 30)).ToString("0.00") + " GB";
            if (b >= 1L << 20) return (b / (double)(1L << 20)).ToString("0.0") + " MB";
            if (b >= 1L << 10) return (b / 1024.0).ToString("0") + " KB";
            return b + " B";
        }

        static bool IsLink(FileSystemInfo f) { return (f.Attributes & FileAttributes.ReparsePoint) != 0; }

        // Walks a folder without ever following junctions/symlinks, ignoring folders it cannot open.
        public static IEnumerable<FileInfo> Walk(string root, List<string> dirsSeen, Func<bool> cancelled) { return Walk(root, dirsSeen, cancelled, null); }

        public static IEnumerable<FileInfo> Walk(string root, List<string> dirsSeen, Func<bool> cancelled, Func<DirectoryInfo, bool> skip)
        {
            var stack = new Stack<DirectoryInfo>();
            var r = new DirectoryInfo(root);
            if (!r.Exists || IsLink(r) || Guard.Kept(r.FullName)) yield break;
            stack.Push(r);
            while (stack.Count > 0)
            {
                if (cancelled != null && cancelled()) yield break;
                var d = stack.Pop(); Track.Current = d.FullName;
                FileSystemInfo[] items;
                try { items = d.GetFileSystemInfos(); }
                catch (Exception) { continue; }
                foreach (var i in items)
                {
                    var sub = i as DirectoryInfo;
                    bool link;
                    try { link = IsLink(i); } catch (Exception) { continue; }
                    if (link) continue;
                    if (sub != null) { if (Guard.Kept(sub.FullName) || skip != null && skip(sub)) continue; stack.Push(sub); if (dirsSeen != null) dirsSeen.Add(sub.FullName); }
                    else { Track.Files++; yield return (FileInfo)i; }
                }
            }
        }

        static bool OldEnough(FileInfo f, int hours)
        {
            if (hours <= 0) return true;
            var newest = f.LastWriteTimeUtc > f.CreationTimeUtc ? f.LastWriteTimeUtc : f.CreationTimeUtc;
            return newest < DateTime.UtcNow.AddHours(-hours);
        }

        // What Clean would delete, largest first.
        public static List<FileInfo> Preview(JunkItem j, Func<bool> cancelled) { return FilesOf(j, null, cancelled).Where(f => { try { return OldEnough(f, j.MinAgeHours); } catch (Exception) { return false; } }).OrderByDescending(f => { try { return f.Length; } catch (Exception) { return 0L; } }).ToList(); }

        static IEnumerable<FileInfo> FilesOf(JunkItem j, List<string> dirs, Func<bool> cancelled)
        {
            foreach (var folder in j.Folders)
                foreach (var f in Walk(folder, dirs, cancelled))
                    yield return f;
            foreach (var s in j.SingleFiles)
            {
                var f = Guard.Kept(s) ? null : Single(s); if (f != null) yield return f;
            }
        }

        // Also sees files Windows keeps locked, such as hiberfil.sys.
        public static FileInfo Single(string path)
        {
            try { return new DirectoryInfo(Path.GetDirectoryName(path)).GetFiles(Path.GetFileName(path)).FirstOrDefault(); } catch (Exception) { return null; }
        }

        public static long Measure(JunkItem j, Func<bool> cancelled)
        {
            long t = 0;
            foreach (var f in FilesOf(j, null, cancelled))
                try { if (OldEnough(f, j.MinAgeHours)) t += f.Length; } catch (Exception) { }
            return t;
        }

        public static CleanResult Clean(JunkItem j, Func<bool> cancelled)
        {
            var res = new CleanResult();
            foreach (var p in j.Processes)
                if (Process.GetProcessesByName(p).Length > 0)
                { res.Note = "skipped, because " + p + " is open"; res.Blocked = true; return res; }

            if (j.IsRecycleBin)
            {
                long before = Measure(j, null);
                int hr = Native.SHEmptyRecycleBin(IntPtr.Zero, j.Drive, 7);
                res.Freed = Math.Max(0, before - Measure(j, null)); Track.Freed += res.Freed;
                if (hr != 0 && before > 0 && res.Freed == 0) res.Note = "could not be emptied";
                return res;
            }

            if (j.Script != null || j.Handlers != null)
            {
                long before = Measure(j, null); int code;
                if (j.Script != null) Pro.Capture("powershell.exe", "-NoProfile -Command \"" + j.Script + "\"", 600, cancelled, out code, true);
                else Pro.DiskCleanup(j.Handlers, cancelled, out code);
                res.Freed = Math.Max(0, before - Measure(j, null)); Track.Freed += res.Freed;
                if (res.Freed == 0 && before > 0) res.Note = "Windows did not remove these files. Restart the PC and try again";
                return res;
            }

            bool restart = false;
            if (j.Service != null)
            {
                try
                {
                    using (var s = new ServiceController(j.Service))
                        if (s.Status != ServiceControllerStatus.Stopped)
                        {
                            s.Stop(); restart = true;
                            s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
                        }
                }
                catch (Exception)
                {
                    res.Note = "Windows Update is running now, try again later";
                    if (restart) StartService(j.Service);
                    return res;
                }
            }
            try
            {
                var dirs = new List<string>();
                foreach (var f in FilesOf(j, dirs, cancelled))
                {
                    try
                    {
                        if (!OldEnough(f, j.MinAgeHours)) continue;
                        long len = f.Length;
                        if (f.IsReadOnly) f.IsReadOnly = false;
                        f.Delete();
                        res.Freed += len; res.Deleted++; Track.Freed += len; Track.Deleted++; Track.Log("Deleted   " + f.FullName);
                        if (j.Size > 0) Track.Part = res.Freed / (double)j.Size;
                    }
                    catch (Exception) { res.Skipped++; Track.Skipped++; Track.Log("Skipped, in use   " + f.FullName); }
                }
                // Deepest first; non-recursive delete only succeeds on empty folders.
                foreach (var d in dirs.OrderByDescending(x => x.Length))
                    try
                    {
                        if (j.MinAgeHours > 0 && Directory.GetCreationTimeUtc(d) > DateTime.UtcNow.AddHours(-j.MinAgeHours)) continue;
                        Directory.Delete(d, false);
                    }
                    catch (Exception) { }
            }
            finally { if (restart) StartService(j.Service); }
            if (j.Whole && (cancelled == null || !cancelled())) foreach (var f in j.Folders) DriveJunk.RemoveRest(f);
            return res;
        }

        static void StartService(string name)
        {
            try { using (var s = new ServiceController(name)) if (s.Status == ServiceControllerStatus.Stopped) s.Start(); }
            catch (Exception) { }   // Windows starts it on demand anyway
        }

        static string Env(string n) { return Environment.GetEnvironmentVariable(n) ?? ""; }

        // Hard disks, SSDs and USB drives that are ready; the Windows drive comes first.
        public static List<DriveEntry> Drives()
        {
            var l = new List<DriveEntry>();
            foreach (var d in DriveInfo.GetDrives())
                try
                {
                    if ((d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) || !d.IsReady) continue;
                    l.Add(new DriveEntry { Root = d.Name, Label = d.VolumeLabel ?? "", Total = d.TotalSize, Free = d.AvailableFreeSpace, IsSystem = d.Name.Equals(Native.SystemDrive, StringComparison.OrdinalIgnoreCase) });
                }
                catch (Exception) { }
            return l.OrderByDescending(d => d.IsSystem).ThenBy(d => d.Root).ToList();
        }

        public static List<JunkItem> JunkList(IEnumerable<string> roots)
        {
            var l = new List<JunkItem>();
            foreach (var r in roots) l.AddRange(r.Equals(Native.SystemDrive, StringComparison.OrdinalIgnoreCase) ? SystemJunk() : OtherDriveJunk(r, Env("TEMP")));
            if (roots.Count() > 1) foreach (var j in l.Where(x => x.IsRecycleBin)) j.Name += " (" + j.Drive.TrimEnd('\\') + ")";
            return l;
        }

        // A drive without Windows only has its Recycle Bin and temp folders as junk.
        public static List<JunkItem> OtherDriveJunk(string root, string userTemp)
        {
            var l = new List<JunkItem>();
            userTemp = (userTemp ?? "").TrimEnd('\\');
            if (userTemp.StartsWith(root, StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(userTemp, @"(te?mp)$", RegexOptions.IgnoreCase) && Directory.Exists(userTemp))
            {
                l.Add(new JunkItem { Name = "Temp files (your apps)", Info = "Temporary files older than " + Prefs.TempText + ", " + userTemp, MinAgeHours = 24 * Prefs.TempDays, Folders = { userTemp } });
            }
            l.Add(Bin(root)); return l;
        }

        static JunkItem Bin(string root)
        {
            var bin = new JunkItem { Name = "Recycle Bin", Info = "Careful: files cannot be restored after it is emptied", IsRecycleBin = true, Drive = root, Default = false };
            try { using (var id = WindowsIdentity.GetCurrent()) if (id.User != null) bin.Folders.Add(Path.Combine(root, "$Recycle.Bin", id.User.Value)); }
            catch (Exception) { }
            return bin;
        }

        // Left by a Windows upgrade. Removed through Disk Cleanup because the files belong to Windows.
        public static JunkItem OldWindows(string root)
        {
            var f = new[] { "Windows.old", "$WINDOWS.~BT", "$Windows.~WS", "$GetCurrent" }.Select(n => Path.Combine(root, n)).Where(Directory.Exists).ToList(); if (f.Count == 0) return null;
            return new JunkItem { Name = "Old Windows and setup files", Info = "Careful: after this you cannot go back to the previous Windows version", Default = false, Folders = f, Handlers = new[] { "Previous Installations", "Temporary Setup Files", "Windows ESD installation files", "Windows Upgrade Log Files", "Upgrade Discarded Files" } };
        }

        static List<JunkItem> SystemJunk()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string win = Env("SystemRoot"), pd = Env("ProgramData");
            var list = new List<JunkItem>();

            var t = new JunkItem { Name = "Temp files (your apps)", Info = "Temporary files older than " + Prefs.TempText, MinAgeHours = 24 * Prefs.TempDays, Quick = true };
            if (local != "") t.Folders.Add(Path.Combine(local, "Temp"));
            list.Add(t);

            if (win != "" && !App.Store)   // these need admin rights
            {
                list.Add(new JunkItem { Name = "Windows temp files", Info = "Windows temporary files older than " + Prefs.TempText, MinAgeHours = 24 * Prefs.TempDays, Quick = true, Folders = { Path.Combine(win, "Temp") } });
                list.Add(new JunkItem { Name = "Windows Update downloads", Info = "Old update files. Windows downloads them again if needed", Service = "wuauserv", Folders = { Path.Combine(win, "SoftwareDistribution", "Download") } });
                var share = new JunkItem { Name = "Windows update sharing cache", Info = "Update files Windows keeps to share with other PCs (Delivery Optimization)", Script = "Delete-DeliveryOptimizationCache -Force", Folders = { Path.Combine(win, "ServiceProfiles", "NetworkService", "AppData", "Local", "Microsoft", "Windows", "DeliveryOptimization", "Cache") } };
                list.Add(share);
                var setup = OldWindows(Native.SystemDrive); if (setup != null) list.Add(setup);
            }

            var e = new JunkItem { Name = "Error reports and crash files", Info = "Files made when an app or Windows crashed", Quick = true };
            if (local != "") { e.Folders.Add(Path.Combine(local, "CrashDumps")); e.Folders.Add(Path.Combine(local, "Microsoft", "Windows", "WER", "ReportArchive")); e.Folders.Add(Path.Combine(local, "Microsoft", "Windows", "WER", "ReportQueue")); }
            if (pd != "" && !App.Store) { e.Folders.Add(Path.Combine(pd, "Microsoft", "Windows", "WER", "ReportArchive")); e.Folders.Add(Path.Combine(pd, "Microsoft", "Windows", "WER", "ReportQueue")); }
            if (win != "" && !App.Store) { e.Folders.Add(Path.Combine(win, "Minidump")); e.SingleFiles.Add(Path.Combine(win, "MEMORY.DMP")); }
            list.Add(e);

            if (local != "")
            {
                AddChromium(list, "Google Chrome cache", Path.Combine(local, "Google", "Chrome", "User Data"), "chrome");
                AddChromium(list, "Microsoft Edge cache", Path.Combine(local, "Microsoft", "Edge", "User Data"), "msedge");
                AddChromium(list, "Brave cache", Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data"), "brave");
                string ff = Path.Combine(local, "Mozilla", "Firefox", "Profiles");
                if (Directory.Exists(ff))
                {
                    var f = new JunkItem { Name = "Firefox cache", Info = BrowserInfo, Processes = new[] { "firefox" } };
                    foreach (var p in SafeDirs(ff)) f.Folders.Add(Path.Combine(p, "cache2"));
                    list.Add(f);
                    var fc = new JunkItem { Name = "Firefox cookies", Info = PrivacyInfo, Processes = new[] { "firefox" }, Default = false };
                    foreach (var p in SafeDirs(Path.Combine(roaming, "Mozilla", "Firefox", "Profiles"))) fc.SingleFiles.Add(Path.Combine(p, "cookies.sqlite"));
                    list.Add(fc);
                }
            }

            list.AddRange(Space.AppCaches());
            list.Add(Bin(Native.SystemDrive));
            return list;
        }

        const string PrivacyInfo = "Signs you out of every website. Passwords and bookmarks stay. Keep the browser closed";
        const string BrowserInfo = "Passwords, history and bookmarks stay. Keep the browser closed";

        static string[] SafeDirs(string p) { try { return Directory.GetDirectories(p); } catch (Exception) { return new string[0]; } }

        static void AddChromium(List<JunkItem> list, string name, string userData, string proc)
        {
            if (!Directory.Exists(userData)) return;
            var j = new JunkItem { Name = name, Info = BrowserInfo, Processes = new[] { proc } };
            foreach (var p in SafeDirs(userData))
                foreach (var c in new[] { "Cache", "Code Cache", "GPUCache" })
                    if (Directory.Exists(Path.Combine(p, c))) j.Folders.Add(Path.Combine(p, c));
            list.Add(j);
            var h = new JunkItem { Name = name.Replace(" cache", "") + " history and cookies", Info = PrivacyInfo, Processes = new[] { proc }, Default = false };
            foreach (var p in SafeDirs(userData).Where(p => File.Exists(Path.Combine(p, "Preferences"))))
                foreach (var f in new[] { "History", "Visited Links", "Cookies", Path.Combine("Network", "Cookies") }) h.SingleFiles.Add(Path.Combine(p, f));
            list.Add(h);
        }

        public static string DownloadsFolder()
        {
            string dl = null;
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders"))
                    if (k != null) dl = k.GetValue("{374DE290-123F-4565-9164-39C4925E467B}") as string;
            }
            catch (Exception) { }
            return string.IsNullOrEmpty(dl) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads") : Environment.ExpandEnvironmentVariables(dl);
        }

        public static string KindOf(string file)
        {
            string e = Path.GetExtension(file).ToLowerInvariant();
            if (new[] { ".exe", ".msi", ".msix", ".msixbundle", ".appx", ".iso", ".img" }.Contains(e)) return "Setup file";
            if (new[] { ".zip", ".rar", ".7z", ".gz", ".tar", ".unitypackage" }.Contains(e)) return "Archive";
            if (new[] { ".mp4", ".mkv", ".avi", ".mov", ".webm" }.Contains(e)) return "Video";
            if (new[] { ".crdownload", ".part", ".partial", ".opdownload" }.Contains(e)) return "Unfinished download";
            return "File";
        }

        // Everything directly inside Downloads; a folder counts as one item.
        public static List<BigFile> Downloads(string root, Func<bool> cancelled)
        {
            var l = new List<BigFile>(); FileSystemInfo[] items;
            try { items = new DirectoryInfo(root).GetFileSystemInfos(); } catch (Exception) { return l; }
            for (int i = 0; i < items.Length && !cancelled(); i++)
                try
                {
                    var x = items[i]; Track.Part = i / (double)items.Length; if (!Guard.MayRemove(x.FullName) || IsLink(x) || (((int)x.Attributes) & 0x441000) != 0 || x.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    var d = x as DirectoryInfo; long size = d == null ? ((FileInfo)x).Length : Walk(d.FullName, null, cancelled).Sum(f => { try { return f.Length; } catch (Exception) { return 0L; } });
                    l.Add(new BigFile { Path = x.FullName, Size = size, IsFolder = d != null, Kind = d == null ? KindOf(x.Name) : Deep.IsProject(d) ? "Project folder" : "Folder", LastUsed = x.LastWriteTime > x.CreationTime ? x.LastWriteTime : x.CreationTime });
                }
                catch (Exception) { }
            Track.Found = l.Count; return l.OrderByDescending(f => f.Size).ToList();
        }

        public static List<string> UserFolders()
        {
            var l = new List<string>();
            foreach (var s in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic })
                l.Add(Environment.GetFolderPath(s));
            l.Add(DownloadsFolder());
            return l.Where(p => !string.IsNullOrEmpty(p) && p.StartsWith(Native.SystemDrive, StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        // Windows drive: the user's own folders. Any other drive: everything except what SkipFolder leaves out.
        public static List<string> SearchRoots(string driveRoot)
        {
            return driveRoot.Equals(Native.SystemDrive, StringComparison.OrdinalIgnoreCase) ? UserFolders() : new List<string> { driveRoot };
        }

        static readonly HashSet<string> TopLevelSkip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "$Recycle.Bin", "System Volume Information", "Windows", "Windows.old", "Program Files", "Program Files (x86)", "ProgramData", "WindowsApps", "WpSystem", "WUDownloadCache", "Recovery", "Config.Msi", "MSOCache" };
        static readonly HashSet<string> AnywhereSkip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".git", ".svn", "node_modules", "steamapps", "Epic Games", "XboxGames", "Riot Games", "GOG Games" };

        // Folders whose files break Windows, a program, a game or a project when removed one by one.
        public static bool SkipFolder(DirectoryInfo d, string root, ICollection<string> appFolders)
        {
            if (AnywhereSkip.Contains(d.Name) || appFolders.Contains(d.FullName)) return true;
            if (d.Parent == null) return false;
            char[] sep = { '\\', '/' };
            if (TopLevelSkip.Contains(d.Name) && d.Parent.FullName.TrimEnd(sep).Equals(root.TrimEnd(sep), StringComparison.OrdinalIgnoreCase)) return true;
            return d.Name.Equals("Library", StringComparison.OrdinalIgnoreCase)   // Unity project
                && Directory.Exists(Path.Combine(d.Parent.FullName, "Assets")) && Directory.Exists(Path.Combine(d.Parent.FullName, "ProjectSettings"));
        }

        public static List<BigFile> FindBig(IEnumerable<string> roots, long minBytes, int days, Func<bool> cancelled) { return FindBig(roots, minBytes, days, cancelled, new string[0]); }

        public static List<BigFile> FindBig(IEnumerable<string> roots, long minBytes, int days, Func<bool> cancelled, IEnumerable<string> appFolders)
        {
            var skip = new HashSet<string>(appFolders, StringComparer.OrdinalIgnoreCase);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var res = new List<BigFile>();
            var limit = DateTime.Now.AddDays(-days);
            foreach (var r in roots)
                foreach (var f in Walk(r, null, cancelled, d => SkipFolder(d, r, skip)))
                    try
                    {
                        if ((f.Attributes & FileAttributes.System) != 0) continue;   // pagefile and friends
                        // Online-only cloud files take no space here; deleting them would remove the cloud copy.
                        if ((f.Attributes & FileAttributes.Offline) != 0 || (((int)f.Attributes) & 0x440000) != 0) continue;
                        if (f.Length < minBytes) continue;
                        var last = new[] { f.LastWriteTime, f.CreationTime, f.LastAccessTime }.Max();
                        if (last > limit || !seen.Add(f.FullName)) continue;
                        Track.Found++; Track.Log("Found   " + f.FullName + ",  " + Human(f.Length));
                        res.Add(new BigFile { Path = f.FullName, Size = f.Length, LastUsed = last });
                    }
                    catch (Exception) { }
            return res.OrderByDescending(x => x.Size).ToList();
        }

        public static List<AppEntry> Apps()
        {
            var res = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
            const string sub = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
            foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
                foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                    try
                    {
                        using (var b = RegistryKey.OpenBaseKey(hive, view))
                        using (var k = b.OpenSubKey(sub))
                        {
                            if (k == null) continue;
                            foreach (var n in k.GetSubKeyNames())
                                try { using (var a = k.OpenSubKey(n)) AddApp(res, a, n, hive, view, sub + "\\" + n); } catch (Exception) { }
                        }
                    }
                    catch (Exception) { }
            var l = res.Values.OrderByDescending(x => x.Size).ThenBy(x => x.Name).ToList();
            AddUsage(l, RunningPrograms(), StartupCommands(), LastRuns());
            return l;
        }

        // The app's own folder, or null when only a shared folder (Windows, Program Files...) is known.
        public static string PickFolder(string location, string icon, string uninstall)
        {
            var c = new List<string>();
            if (!string.IsNullOrWhiteSpace(location)) c.Add(location.Trim().Trim('"'));
            if (!string.IsNullOrWhiteSpace(icon)) c.Add(ParentOf(Regex.Replace(icon.Trim(), @",\s*-?\d+$", "").Trim('"')));
            if (!string.IsNullOrWhiteSpace(uninstall)) c.Add(ParentOf(SplitCommand(uninstall)[0]));
            foreach (var x in c)
            {
                if (string.IsNullOrEmpty(x)) continue;
                string f = Environment.ExpandEnvironmentVariables(x).Replace('/', '\\').TrimEnd('\\');
                if (!Regex.IsMatch(f, @"^[A-Za-z]:\\.+")) continue;
                if (Regex.IsMatch(f, @"^[A-Z]:\\(Windows(\\.*)?|Program Files( \(x86\))?(\\Common Files.*|\\InstallShield Installation Information.*)?|ProgramData(\\Package Cache.*)?|Users(\\[^\\]+(\\(Desktop|Downloads|Documents|AppData(\\(Local|Roaming)(\\(Programs|Temp|Package Cache.*))?)?))?)?)$", RegexOptions.IgnoreCase)) continue;
                return f;
            }
            return null;
        }

        static string ParentOf(string p) { int i = p.LastIndexOf('\\'); return i > 0 ? p.Substring(0, i) : null; }

        static bool Inside(string path, string folder) { return path.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase); }

        public static void AddUsage(List<AppEntry> apps, List<KeyValuePair<string, long>> running, List<string> startup, List<KeyValuePair<string, DateTime>> runs)
        {
            foreach (var a in apps.Where(x => x.Folder != null))
            {
                var mine = running.Where(p => Inside(p.Key, a.Folder)).ToList();
                a.Running = mine.Count; a.Ram = mine.Sum(p => p.Value);
                a.Startup = startup.Any(p => Inside(p, a.Folder));
                foreach (var r in runs)
                    if (Inside(r.Key, a.Folder) && (a.LastUsed == null || r.Value > a.LastUsed)) a.LastUsed = r.Value;
            }
        }

        public static List<KeyValuePair<string, long>> RunningPrograms()
        {
            var l = new List<KeyValuePair<string, long>>();
            foreach (var p in Process.GetProcesses())
                using (p)
                    try
                    {
                        var sb = new StringBuilder(2048); int n = sb.Capacity;
                        IntPtr h = Native.OpenProcess(0x1000, false, p.Id);
                        if (h == IntPtr.Zero) continue;
                        try { if (Native.QueryFullProcessImageName(h, 0, sb, ref n)) l.Add(new KeyValuePair<string, long>(sb.ToString(), p.WorkingSet64)); }
                        finally { Native.CloseHandle(h); }
                    }
                    catch (Exception) { }
            return l;
        }

        static string PathOf(int pid)
        {
            IntPtr h = Native.OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return null;
            try { var sb = new StringBuilder(2048); int n = sb.Capacity; return Native.QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString() : null; }
            finally { Native.CloseHandle(h); }
        }

        // Anything without a readable path or living in the Windows folder is treated as part of Windows.
        public static bool IsSystemPath(string path, string winDir)
        {
            return string.IsNullOrEmpty(path) || string.IsNullOrEmpty(winDir) || Inside(path, winDir.TrimEnd('\\'));
        }

        public static List<MemEntry> Memory()
        {
            var d = new Dictionary<string, MemEntry>(StringComparer.OrdinalIgnoreCase);
            int self = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcesses())
                using (p)
                    try
                    {
                        if (p.Id == self || p.Id == 0) continue;
                        string path = null; try { path = PathOf(p.Id); } catch (Exception) { }
                        MemEntry m; string key = path ?? p.ProcessName;
                        if (!d.TryGetValue(key, out m))
                        {
                            string name = null;
                            try { if (path != null) name = FileVersionInfo.GetVersionInfo(path).FileDescription; } catch (Exception) { }
                            d[key] = m = new MemEntry { Name = string.IsNullOrWhiteSpace(name) ? p.ProcessName : name.Trim(), Path = path, System = IsSystemPath(path, Env("SystemRoot")) };
                        }
                        m.Ram += p.WorkingSet64; m.Pids.Add(p.Id);
                    }
                    catch (Exception) { }
            return d.Values.OrderByDescending(x => x.Ram).ToList();
        }

        static List<Process> Live(MemEntry m)
        {
            var l = new List<Process>();
            foreach (var id in m.Pids)
                try { var p = Process.GetProcessById(id); if (!p.HasExited && string.Equals(PathOf(id), m.Path, StringComparison.OrdinalIgnoreCase)) l.Add(p); else p.Dispose(); }
                catch (Exception) { }
            return l;
        }

        // Asks the program to close normally, so it can offer to save. True if it is gone.
        public static bool CloseNicely(MemEntry m)
        {
            if (m.System) return false;
            foreach (var p in Live(m)) try { p.CloseMainWindow(); } catch (Exception) { }
            for (int i = 0; i < 16; i++) { if (Live(m).Count == 0) return true; Thread.Sleep(250); }
            return false;
        }

        public static bool ForceClose(MemEntry m)
        {
            if (m.System) return false;
            foreach (var p in Live(m)) try { p.Kill(); } catch (Exception) { }
            for (int i = 0; i < 8; i++) { if (Live(m).Count == 0) return true; Thread.Sleep(250); }
            return false;
        }

        static List<string> StartupCommands()
        {
            var l = new List<string>();
            foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
                foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                    try
                    {
                        using (var b = RegistryKey.OpenBaseKey(hive, view))
                        {
                            using (var k = b.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                                if (k != null) foreach (var n in k.GetValueNames())
                                {
                                    if (DisabledAtStartup(b, n)) continue;
                                    var v = k.GetValue(n) as string;
                                    if (!string.IsNullOrWhiteSpace(v)) l.Add(SplitCommand(v)[0]);
                                }
                        }
                    }
                    catch (Exception) { }
            try   // services set to start with Windows
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
                    if (k != null) foreach (var n in k.GetSubKeyNames())
                        try
                        {
                            using (var s = k.OpenSubKey(n))
                            {
                                var v = s.GetValue("ImagePath") as string;
                                if (!string.IsNullOrWhiteSpace(v) && Convert.ToInt32(s.GetValue("Start", 3)) == 2) l.Add(SplitCommand(v)[0]);
                            }
                        }
                        catch (Exception) { }
            }
            catch (Exception) { }
            return l;
        }

        static bool DisabledAtStartup(RegistryKey b, string name)
        {
            foreach (var r in new[] { "Run", "Run32" })
                using (var k = b.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\" + r))
                {
                    var v = k == null ? null : k.GetValue(name) as byte[];
                    if (v != null && v.Length > 0 && (v[0] & 1) == 1) return true;
                }
            return false;
        }

        // Windows' own record of programs the user opened (UserAssist): ROT13 names, FILETIME at byte 60.
        static List<KeyValuePair<string, DateTime>> LastRuns()
        {
            var l = new List<KeyValuePair<string, DateTime>>();
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist\{CEBFF5CD-ACE2-4F4F-9178-9926F41749EA}\Count"))
                    if (k != null) foreach (var n in k.GetValueNames())
                    {
                        var d = k.GetValue(n) as byte[];
                        if (d == null || d.Length < 68) continue;
                        long t = BitConverter.ToInt64(d, 60);
                        if (t <= 0) continue;
                        try { l.Add(new KeyValuePair<string, DateTime>(DecodeRun(n), DateTime.FromFileTime(t))); } catch (Exception) { }
                    }
            }
            catch (Exception) { }
            return l;
        }

        public static string DecodeRun(string n)
        {
            var s = new string(n.Select(c => c >= 'a' && c <= 'z' ? (char)('a' + (c - 'a' + 13) % 26) : c >= 'A' && c <= 'Z' ? (char)('A' + (c - 'A' + 13) % 26) : c).ToArray());
            string d = Native.SystemDrive.TrimEnd('\\');
            return s.Replace("{6D809377-6AF0-444B-8957-A3773F02200E}", d + "\\Program Files").Replace("{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}", d + "\\Program Files (x86)");
        }

        static void AddApp(Dictionary<string, AppEntry> res, RegistryKey a, string key, RegistryHive hive, RegistryView view, string full)
        {
            if (a == null) return;
            string name = a.GetValue("DisplayName") as string, un = a.GetValue("UninstallString") as string;
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(un)) return;
            if (Convert.ToInt64(a.GetValue("SystemComponent", 0)) == 1 || a.GetValue("ParentKeyName") != null) return;
            var e = new AppEntry { Name = name.Trim(), Publisher = (a.GetValue("Publisher") as string ?? "").Trim(), Uninstall = un.Trim(), Hive = hive, View = view, RegKey = full };
            Guid g;
            if (Convert.ToInt64(a.GetValue("WindowsInstaller", 0)) == 1 && Guid.TryParse(key, out g)) { e.IsMsi = true; e.Uninstall = key; }
            try { e.Size = Convert.ToInt64(a.GetValue("EstimatedSize", 0)) * 1024; } catch (Exception) { }
            DateTime d;
            if (DateTime.TryParseExact(a.GetValue("InstallDate") as string, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d)) e.Installed = d;
            e.Folder = PickFolder(a.GetValue("InstallLocation") as string, a.GetValue("DisplayIcon") as string, e.IsMsi ? null : e.Uninstall);
            string id = e.Name + "|" + e.Uninstall;
            if (!res.ContainsKey(id)) res[id] = e;
        }

        // Splits an uninstall command into program + arguments (handles unquoted paths with spaces).
        public static string[] SplitCommand(string cmd)
        {
            cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
            var m = Regex.Match(cmd, "^\"([^\"]+)\"\\s*(.*)$");
            if (!m.Success) m = Regex.Match(cmd, @"^(.+?\.(?:exe|cmd|bat))(?:\s+(.*))?$", RegexOptions.IgnoreCase);
            if (!m.Success) m = Regex.Match(cmd, @"^(\S+)\s*(.*)$");
            string exe = m.Groups[1].Value, args = m.Groups[2].Value;
            if (Path.GetFileNameWithoutExtension(exe.Replace('\\', '/')).Equals("msiexec", StringComparison.OrdinalIgnoreCase))
                args = Regex.Replace(args, @"^/I", "/X", RegexOptions.IgnoreCase);
            return new[] { exe, args };
        }

        public static bool StillInstalled(AppEntry a)
        {
            try { using (var b = RegistryKey.OpenBaseKey(a.Hive, a.View)) using (var k = b.OpenSubKey(a.RegKey)) return k != null && k.GetValue("DisplayName") != null; }
            catch (Exception) { return true; }
        }

        // The app is still listed but its own uninstaller file no longer exists.
        public static bool UninstallerMissing(AppEntry a)
        {
            if (a.IsMsi) return false;
            string exe = SplitCommand(a.Uninstall)[0];
            return Regex.IsMatch(exe, @"^[A-Za-z]:\\") && !File.Exists(exe);
        }

        public static Process Uninstall(AppEntry a)
        {
#if STORE
            return null;
#else
            var c = a.IsMsi ? new[] { "msiexec.exe", "/X" + a.Uninstall } : SplitCommand(a.Uninstall);
            return Process.Start(new ProcessStartInfo(c[0], c[1]) { UseShellExecute = true });
#endif
        }

        public static void Log(string line)
        {
            if (!line.StartsWith("ERROR") && !line.StartsWith("WMI")) Track.Log(line);
            try
            {
                Directory.CreateDirectory(App.DataFolder);
                File.AppendAllText(App.LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + line + Environment.NewLine);
            }
            catch (Exception) { }
        }
    }

    static class Native
    {
        public static string SystemDrive
        {
            get { var s = Environment.GetEnvironmentVariable("SystemDrive"); return string.IsNullOrEmpty(s) ? "/" : s + "\\"; }
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SHEmptyRecycleBin(IntPtr hwnd, string root, uint flags);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [StructLayout(LayoutKind.Sequential)]
        public class MemStatus { public uint Length = 64, Load; public ulong Total, Free, PageTotal, PageFree, VirtTotal, VirtFree, Ext; }
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GlobalMemoryStatusEx([In, Out] MemStatus m);
        [DllImport("kernel32.dll")]
        public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd; public uint wFunc; public string pFrom; public string pTo; public ushort fFlags;
            public int fAnyOperationsAborted; public IntPtr hNameMappings; public string lpszProgressTitle;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHFileOperation(ref SHFILEOPSTRUCT op);
        // To the Recycle Bin; FOF_WANTNUKEWARNING makes Windows ask if a file is too big for it.
        public static bool Recycle(string path)
        {
            var op = new SHFILEOPSTRUCT { wFunc = 3, pFrom = path + "\0\0", fFlags = 0x40 | 0x10 | 0x4000 };
            Track.Current = path; if (!Guard.MayRemove(path)) { Track.Skipped++; Core.Log("Protected, not removed " + path); return false; } bool ok = SHFileOperation(ref op) == 0 && !File.Exists(path) && !Directory.Exists(path); if (ok) Track.Moved++; else Track.Skipped++; return ok;
        }
        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();
        [DllImport("kernel32.dll")]
        static extern ulong GetTickCount64();
        public static ulong Uptime() { try { return GetTickCount64(); } catch (Exception) { return 0; } }
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        public static extern int SetWindowTheme(IntPtr hwnd, string app, string ids);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern int GetLongPathName(string shortPath, StringBuilder result, int size);
        // C:\Users\ASUS~1 is written out in full, so it can be compared with other paths.
        public static string LongPath(string p) { try { var b = new StringBuilder(1024); int n = GetLongPathName(p, b, b.Capacity); return n > 0 && n < b.Capacity ? b.ToString() : p; } catch (Exception) { return p; } }
        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
#if !STORE
            if (args.Length > 0) Prefs.Load();
            if (args.Length > 0 && args[0] == "/auto") { Pro.AutoClean(); return; }
            if (args.Length > 0 && args[0] == "/start") { Heat.StartClean(); return; }
#endif
            if (Environment.OSVersion.Platform == PlatformID.Win32NT) Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException); Application.ThreadException += (s, e) => App.Problem(e.Exception); AppDomain.CurrentDomain.UnhandledException += (s, e) => Core.Log("ERROR " + e.ExceptionObject);
            try
            {
                Prefs.Load(); Theme.Choose(); Theme.Init();
                Mutex one = null; bool first = false;
                for (int i = 0; i < 2 && !first; i++) { one = new Mutex(true, App.WindowKey, out first); if (!first) { one.Close(); if (!App.ShowRunning()) return; } }
                do { App.Reopen = false; Application.Run(new MainForm()); if (App.Reopen) Theme.Choose(); } while (App.Reopen);   // opened again after the colours change
                GC.KeepAlive(one);
            }
            catch (Exception e)   // the window could not even open: say so instead of doing nothing
            {
                Core.Log("ERROR " + e); MessageBox.Show(App.Name + " could not start.\n\n" + e.Message + "\n\nSend a picture of this message to " + App.SupportEmail + ".", App.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            Environment.Exit(0);   // a task that hangs must not keep the app alive without a window
        }
    }
}
