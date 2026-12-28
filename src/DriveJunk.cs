using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace CDriveCleaner
{
    // Looks through a whole drive for what can be rebuilt or was left behind: project caches, temp folders, temp files.
    public static class DriveJunk
    {
        static readonly HashSet<string> Never = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Disk Drill", "PSAutoRecover", "WUDownloadCache", "$RECYCLE.BIN" };
        static readonly HashSet<string> UnityParts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Assets", "Library", "Packages", "ProjectSettings", "UserSettings", "Temp", "Logs", "obj", ".git", ".vs" };

        // adobeTemp, 4DefaultTemp, msdownld.tmp, FOUND.000 - but not Templates or Attempt.
        public static bool TempName(string n) { return Regex.IsMatch(n, @"(^|[^A-Za-z])te?mp($|[^A-Za-z])", RegexOptions.IgnoreCase) || Regex.IsMatch(n, @"[a-z]Te?mp($|[A-Z_])") || Regex.IsMatch(n, @"^found\.\d{3}$", RegexOptions.IgnoreCase); }
        public static bool TempFile(string n) { return n.StartsWith("~$") || n.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(n, @"\.(tmp|temp|crdownload|chk|dmp)$", RegexOptions.IgnoreCase); }

        static readonly HashSet<string> Built = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".gradle", ".godot", ".import", ".dart_tool", ".next", ".parcel-cache" };
        static readonly HashSet<string> Made = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Library", "Temp", "Logs", "obj", "bin", "build", "node_modules", "Intermediate", "DerivedDataCache", "Saved", "target" };

        // The newest change outside the caches: when somebody last worked on it.
        static DateTime LastWork(List<DirectoryInfo> dirs, DirectoryInfo d) { var own = dirs.Where(x => !Made.Contains(x.Name) && !Built.Contains(x.Name)).Select(x => x.LastWriteTime).ToList(); return own.Count > 0 ? own.Max() : d.LastWriteTime; }

        static bool Link(FileSystemInfo i) { return (i.Attributes & FileAttributes.ReparsePoint) != 0; }
        static List<string> Have(string dir, params string[] names) { return names.Select(n => Path.Combine(dir, n)).Where(Directory.Exists).ToList(); }

        public static List<JunkItem> Find(IEnumerable<string> starts, string drive, bool wholeDrive, ICollection<string> appFolders, Func<bool> cancelled)
        {
            var l = new List<JunkItem>(); var apps = new HashSet<string>(appFolders, StringComparer.OrdinalIgnoreCase); char[] sep = { '\\', '/' }; string top = drive.TrimEnd(sep); string on = " (" + (top == "" ? "/" : top) + ")";
            var debug = new JunkItem { Name = "Unity debug folders of old builds" + on, Info = "Not part of the game. Needed only to read crash reports of that build", Default = false, Whole = true, Dev = true, Kind = "Unity build" };
            var loose = new JunkItem { Name = "Old temp files" + on, Info = "Files like .tmp, Thumbs.db and unfinished Chrome downloads, older than 7 days", MinAgeHours = 24 * 7, Default = false };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var st = new Stack<DirectoryInfo>(); foreach (var s in starts) if (Directory.Exists(s)) st.Push(new DirectoryInfo(s));
            while (st.Count > 0 && !cancelled())
            {
                var d = st.Pop(); FileSystemInfo[] items; if (!seen.Add(d.FullName)) continue; Track.Current = d.FullName;
                try { items = d.GetFileSystemInfos(); } catch (Exception) { continue; }
                var dirs = new List<DirectoryInfo>(); var files = new List<string>();
                foreach (var i in items) try { if (Link(i)) continue; var sub = i as DirectoryInfo; if (sub != null) dirs.Add(sub); else { files.Add(i.Name); Track.Files++; } } catch (Exception) { }
                Func<string, bool> has = n => dirs.Any(x => x.Name.Equals(n, StringComparison.OrdinalIgnoreCase)), file = n => files.Contains(n, StringComparer.OrdinalIgnoreCase);
                bool atTop = wholeDrive && d.FullName.TrimEnd(sep).Equals(top, StringComparison.OrdinalIgnoreCase);

                bool unity = has("Assets") && has("ProjectSettings"), flutter = file("pubspec.yaml"), gradle = file("build.gradle") || file("build.gradle.kts"), node = file("package.json"), dotnet = files.Any(f => Regex.IsMatch(f, @"\.(cs|vb|fs|vcx)proj$", RegexOptions.IgnoreCase));
                Action<string, string[], List<string>> found = (kind, procs, parts) =>
                {
                    if (parts.Count == 0) return;
                    // A part of a bigger project (an Android module, a package of a web project) is counted with it.
                    string here = d.FullName.TrimEnd(sep) + Path.DirectorySeparatorChar; var p = l.FirstOrDefault(x => x.Root != null && here.StartsWith(x.Root, StringComparison.OrdinalIgnoreCase));
                    if (p == null)
                    {
                        p = new JunkItem { Name = kind + " project: " + d.Name, Kind = kind, Dev = true, Root = here, Default = false, Whole = true, Used = LastWork(dirs, d) }; l.Add(p); Track.Found++; Track.Log(kind + " project   " + d.FullName);
                    }
                    p.Folders.AddRange(parts.Where(x => !p.Folders.Contains(x, StringComparer.OrdinalIgnoreCase))); p.Processes = p.Processes.Union(procs).ToArray(); if (!p.Kind.Split(new[] { ", " }, StringSplitOptions.None).Contains(kind)) p.Kind += ", " + kind;
                    p.Info = p.Kind + ". " + p.Root.TrimEnd(sep);
                };
                if (unity) found("Unity", new[] { "Unity" }, Have(d.FullName, "Library", "Temp", "Logs", "obj"));
                if (files.Any(f => f.EndsWith(".uproject", StringComparison.OrdinalIgnoreCase))) found("Unreal", new[] { "UnrealEditor", "UE4Editor" }, Have(d.FullName, "Intermediate", "DerivedDataCache"));
                if (file("project.godot")) found("Godot", new[] { "godot" }, Have(d.FullName, Path.Combine(".godot", "imported"), Path.Combine(".godot", "shader_cache"), ".import"));   // the rest of .godot can hold export passwords
                if (flutter) found("Flutter", new[] { "dart", "studio64" }, Have(d.FullName, ".dart_tool", Path.Combine("build", "app", "intermediates"), Path.Combine("build", "app", "tmp"), Path.Combine("build", "app", "kotlin")));
                if (!unity && (gradle || file("settings.gradle") || file("settings.gradle.kts"))) found("Android", new[] { "studio64", "java" }, Have(d.FullName, ".gradle", Path.Combine("build", "intermediates"), Path.Combine("build", "tmp"), Path.Combine("build", "generated"), Path.Combine("build", "kotlin")));
                if (node) found("Node.js", new[] { "node" }, Have(d.FullName, "node_modules", Path.Combine(".next", "cache"), ".parcel-cache"));
                if (dotnet && !unity) found(".NET", new[] { "devenv" }, Have(d.FullName, "obj"));
                if (file("Cargo.toml")) found("Rust", new[] { "cargo", "rust-analyzer" }, Have(d.FullName, Path.Combine("target", "debug")));
                if (!unity) foreach (var f in files.Where(TempFile)) loose.SingleFiles.Add(Path.Combine(d.FullName, f));
                foreach (var s in dirs)
                {
                    if (Guard.Kept(s.FullName) || Never.Contains(s.Name) || (unity && UnityParts.Contains(s.Name)) || Core.SkipFolder(s, drive, apps)) continue;   // node_modules is one of the skipped names
                    if ((gradle || flutter) && s.Name.Equals("build", StringComparison.OrdinalIgnoreCase) || Built.Contains(s.Name)) continue;
                    if (s.Name.EndsWith("_BackUpThisFolder_ButDontShipItWithYourGame", StringComparison.OrdinalIgnoreCase) || s.Name.EndsWith("_BurstDebugInformation_DoNotShip", StringComparison.OrdinalIgnoreCase)) { debug.Folders.Add(s.FullName); continue; }
                    if (atTop && TempName(s.Name)) { l.Add(new JunkItem { Name = "Temp folder: " + s.Name, Info = "Files older than " + Prefs.TempText + ". Look inside the folder before you tick this. " + s.FullName, Default = false, MinAgeHours = 24 * Prefs.TempDays, Folders = { s.FullName } }); continue; }
                    st.Push(s);
                }
            }
            if (debug.Folders.Count > 0) l.Add(debug);
            if (loose.SingleFiles.Count > 0) l.Add(loose);
            return l;
        }

        // On the Windows drive only the user's own folders are searched.
        public static List<JunkItem> ForDrive(string root, ICollection<string> appFolders, Func<bool> cancelled)
        {
            bool win = root.Equals(Native.SystemDrive, StringComparison.OrdinalIgnoreCase); string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var starts = win ? Core.UserFolders().Concat(new[] { "AndroidStudioProjects", "source", "OneDrive" }.Select(n => Path.Combine(home, n))) : new[] { root };
            return Find(starts, root, !win, appFolders, cancelled);
        }

        // Finishes a folder whose paths are too long for the normal way. rd never follows links.
        public static void RemoveRest(string folder)
        {
            if (!Guard.MayRemove(folder)) return;
            if (Environment.OSVersion.Platform != PlatformID.Win32NT || !Directory.Exists(folder) || folder.Contains("%") || folder.TrimEnd('\\').Length < 8) return;
            int code; Pro.Capture("cmd.exe", "/d /c rd /s /q \"\\\\?\\" + folder.TrimEnd('\\') + "\"", 1800, null, out code);
        }
    }
}
