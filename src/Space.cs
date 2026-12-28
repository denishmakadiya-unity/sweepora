using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace CDriveCleaner
{
    public enum SpaceDo { Open, Clean, Uninstall, Files, Downloads, Projects }
    public class SpaceItem { public string Name, Info, Path; public SpaceDo Do; public long Size; }

    public static class Space
    {
        // ---------- What fills the Windows drive ----------

        class Advice { public string Pattern, Info; public SpaceDo Do; }
        static readonly Advice[] Known =
        {
            new Advice { Pattern = @"^\.gradle$", Info = "Android build cache. Clean it in Projects, it downloads again when you build", Do = SpaceDo.Projects },
            new Advice { Pattern = @"^(\.nuget|nuget|npm-cache|pub)$", Info = "Downloaded code packages. Clean them in Projects, they download again when needed", Do = SpaceDo.Projects },
            new Advice { Pattern = @"^(unity|unrealengine)$", Info = "Mostly cache. Clean it in Projects", Do = SpaceDo.Projects },
            new Advice { Pattern = @"^(nvidia|d3dscache|crashdumps|temp)$", Info = "Mostly cache. Clean it in Clean junk", Do = SpaceDo.Clean },
            new Advice { Pattern = @"^google$", Info = "Chrome and Android Studio data. Clean the cache in Clean junk", Do = SpaceDo.Clean },
            new Advice { Pattern = @"^\.android$", Info = "Android emulators. Delete the ones you do not use in Android Studio, Device Manager" },
            new Advice { Pattern = @"^android$", Info = "Android SDK. Remove old versions in Android Studio, SDK Manager" },
            new Advice { Pattern = @"bluestacks|^nox|bignox|ldplayer|memu", Info = "Android emulator with its games. Uninstall it if you do not use it", Do = SpaceDo.Uninstall },
            new Advice { Pattern = @"^flutter$", Info = "Flutter SDK. Needed only if you build Flutter apps" },
            new Advice { Pattern = @"^(microsoft|packages|package cache|windows.*)$", Info = "Used by Windows and Store apps. Do not delete it by hand" },
            new Advice { Pattern = @"^downloads$", Info = "Old setup files and archives are usually safe to remove", Do = SpaceDo.Downloads },
            new Advice { Pattern = @"^(desktop|documents|videos|pictures|music|onedrive.*)$", Info = "Your own files. Find the large ones and move them to another drive", Do = SpaceDo.Files },
        };

        public static SpaceItem Describe(string path, string place)
        {
            string n = path.TrimEnd('\\', '/'); n = n.Substring(n.LastIndexOfAny(new[] { '\\', '/' }) + 1); var a = Known.FirstOrDefault(k => Regex.IsMatch(n, k.Pattern, RegexOptions.IgnoreCase));
            if (a != null && !(place == "program" && (a.Do == SpaceDo.Clean || a.Do == SpaceDo.Projects))) return new SpaceItem { Name = n, Path = path, Info = a.Info, Do = a.Do };
            if (place == "program") return new SpaceItem { Name = n, Path = path, Info = "Installed program. Uninstall it if you do not use it", Do = SpaceDo.Uninstall };
            if (place == "data") return new SpaceItem { Name = n, Path = path, Info = "Data kept by an app. If you no longer use the app, uninstall it", Do = SpaceDo.Uninstall };
            return new SpaceItem { Name = n, Path = path, Info = "Open it to see what is inside" };
        }

        static IEnumerable<string> Kids(string p, params string[] skip)
        {
            try { return new DirectoryInfo(p).GetDirectories().Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0 && !skip.Contains(d.Name, StringComparer.OrdinalIgnoreCase)).Select(d => d.FullName).ToList(); }
            catch (Exception) { return new string[0]; }
        }

        static string Sp(Environment.SpecialFolder f) { return Environment.GetFolderPath(f); }

        public static List<SpaceItem> Find(string drive, long min, Func<bool> cancelled)
        {
            string home = Sp(Environment.SpecialFolder.UserProfile), local = Sp(Environment.SpecialFolder.LocalApplicationData);
            var l = new List<SpaceItem>(); Action<IEnumerable<string>, string> add = (ps, place) => l.AddRange(ps.Select(p => Describe(p, place)));
            add(Kids(home, "AppData"), "home"); add(Kids(local, "Programs"), "data"); add(Kids(Path.Combine(local, "Programs")), "program");
            add(Kids(Sp(Environment.SpecialFolder.ApplicationData)), "data"); add(Kids(Path.Combine(home, "AppData", "LocalLow")), "data"); add(Kids(Sp(Environment.SpecialFolder.CommonApplicationData)), "data");
            foreach (var pf in new[] { Sp(Environment.SpecialFolder.ProgramFiles), Sp(Environment.SpecialFolder.ProgramFilesX86) }.Where(x => x != "").Distinct()) add(Kids(pf, "WindowsApps", "Common Files", "Windows Defender"), "program");
            add(Kids(drive, "Windows", "Users", "Program Files", "Program Files (x86)", "ProgramData", "System Volume Information", "$Recycle.Bin", "Recovery", "PerfLogs"), "root");
            l = l.Where(x => x.Path.StartsWith(drive, StringComparison.OrdinalIgnoreCase)).GroupBy(x => x.Path.ToLowerInvariant()).Select(g => g.First()).ToList();
            Track.Go(1, 1, "Measuring folders on " + drive);
            for (int i = 0; i < l.Count && !cancelled(); i++)
            {
                Track.Part = i / (double)l.Count; long s = 0; foreach (var f in Core.Walk(l[i].Path, null, cancelled)) try { if ((((int)f.Attributes) & 0x441000) == 0) s += f.Length; } catch (Exception) { }
                l[i].Size = s; if (s >= min) { Track.Found++; Track.Log(Core.Human(s) + "   " + l[i].Path); }
            }
            return l.Where(x => x.Size >= min).OrderByDescending(x => x.Size).ToList();
        }

        // ---------- Closing an app so its files can be cleaned ----------

        public static List<Process> Open(IEnumerable<string> names)
        {
            int me = Process.GetCurrentProcess().SessionId; var l = new List<Process>();
            foreach (var n in names) foreach (var p in Process.GetProcessesByName(n)) { bool mine = false; try { mine = p.SessionId == me; } catch (Exception) { } if (mine) l.Add(p); else p.Dispose(); }
            return l;
        }

        // Closes every window the normal way. Background parts are ended only once no window is left.
        public static bool Close(string[] names, Func<bool> cancelled)
        {
            for (int i = 0; i < 30 && !cancelled(); i++)
            {
                var l = Open(names); if (l.Count == 0) return true; bool window = false;
                foreach (var p in l) try { if (p.MainWindowHandle != IntPtr.Zero) { window = true; p.CloseMainWindow(); } } catch (Exception) { }
                if (!window && i > 2) foreach (var p in l) try { p.Kill(); } catch (Exception) { }
                foreach (var p in l) p.Dispose(); Thread.Sleep(500);
            }
            return Open(names).Count == 0;
        }

        // ---------- Moving files to another drive ----------

        public static string Target(string file, string toRoot)
        {
            string rel = Regex.Replace(file, @"^[A-Za-z]:\\", "").TrimStart('\\', '/'), t = Path.Combine(toRoot, "Moved by " + App.Name, rel), dir = Path.GetDirectoryName(t), name = Path.GetFileNameWithoutExtension(t), ext = Path.GetExtension(t);
            for (int i = 2; File.Exists(t); i++) t = Path.Combine(dir, name + " (" + i + ")" + ext); return t;
        }

        // Copies, checks the copy, and only then deletes the original.
        public static bool Move(string file, string toRoot, Func<bool> cancelled, Action<long> copied)
        {
            string t = Target(file, toRoot), part = t + ".moving"; bool made = false;
            try
            {
                if (Guard.Kept(file)) throw new IOException("it is in a protected folder"); var src = new FileInfo(file); long len = src.Length; Directory.CreateDirectory(Path.GetDirectoryName(t));
                using (var a = new System.Security.Cryptography.SHA256CryptoServiceProvider())
                {
                    using (var i = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)) using (var o = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        made = true; var b = new byte[1 << 20]; int n;
                        while ((n = i.Read(b, 0, b.Length)) > 0) { if (cancelled()) throw new OperationCanceledException("stopped"); o.Write(b, 0, n); a.TransformBlock(b, 0, n, null, 0); copied(n); }
                        a.TransformFinalBlock(b, 0, 0); o.Flush(true);
                    }
                    using (var c = new System.Security.Cryptography.SHA256CryptoServiceProvider()) using (var i = new FileStream(part, FileMode.Open, FileAccess.Read)) if (new FileInfo(part).Length != len || !c.ComputeHash(i).SequenceEqual(a.Hash)) throw new IOException("the copy did not match");
                }
                File.SetLastWriteTime(part, src.LastWriteTime); File.Move(part, t); made = false; if (src.IsReadOnly) src.IsReadOnly = false; File.Delete(file);
                Core.Log("Moved " + file + " to " + t); return true;
            }
            catch (Exception e) { if (made) try { File.Delete(part); } catch (Exception) { } Core.Log("Not moved " + file + ": " + e.Message); return false; }
        }

        // ---------- Caches of apps and developer tools ----------

        public static List<JunkItem> AppCaches()
        {
            string home = Sp(Environment.SpecialFolder.UserProfile), local = Sp(Environment.SpecialFolder.LocalApplicationData), roam = Sp(Environment.SpecialFolder.ApplicationData), low = Path.Combine(home, "AppData", "LocalLow"); var l = new List<JunkItem>();
            Action<string, string, bool, string[], string[]> add = (name, info, on, procs, dirs) => { var e = dirs.Where(Directory.Exists).ToList(); if (e.Count > 0) l.Add(new JunkItem { Name = name, Info = info, Default = on, Processes = procs, Folders = e }); };
            Action<string, string, bool, string[], string[]> dev = (name, info, on, procs, dirs) => { int n = l.Count; add(name, info, on, procs, dirs); if (l.Count > n) { l[n].Dev = true; l[n].Kind = "Shared cache"; } };
            const string again = ". Downloads again when needed, so the next build is slower";
            add("Graphics shader cache", "Clean it only if a game shows graphics errors. Games run slower until it is rebuilt", false, new string[0], new[] { Path.Combine(local, "D3DSCache"), Path.Combine(local, "NVIDIA", "DXCache"), Path.Combine(local, "NVIDIA", "GLCache") });
            foreach (var c in new[] { new[] { "Code", "VS Code cache", "Code" }, new[] { "Antigravity", "Antigravity cache", "Antigravity" } })
                add(c[1], "Settings and extensions stay. Keep the app closed", true, new[] { c[2] }, new[] { "Cache", "CachedData", "CachedExtensionVSIXs", "Code Cache", "GPUCache" }.Select(d => Path.Combine(roam, c[0], d)).ToArray());
            dev("Gradle and Android build cache", "Close Android Studio and Unity first" + again, false, new[] { "studio64", "Unity", "java" }, new[] { Path.Combine(home, ".gradle", "caches"), Path.Combine(home, ".gradle", "daemon"), Path.Combine(home, ".gradle", ".tmp") });
            dev("Unity package and lighting cache", "Your projects stay. Close Unity first" + again, false, new[] { "Unity" }, new[] { Path.Combine(local, "Unity", "cache"), Path.Combine(local, "Unity", "Caches"), Path.Combine(low, "Unity", "Caches") }.Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
            dev("Unity Asset Store downloads", "Asset packages you downloaded. Projects that already use them are not affected", false, new[] { "Unity" }, new[] { Path.Combine(roam, "Unity", "Asset Store-5.x") });
            dev("NuGet packages", "Close Visual Studio first" + again, false, new[] { "devenv", "dotnet" }, new[] { Path.Combine(home, ".nuget", "packages"), Path.Combine(local, "NuGet", "v3-cache") });
            dev("npm cache", "Close code editors first" + again, false, new[] { "node" }, new[] { Path.Combine(local, "npm-cache") });
            dev("Flutter package cache", "Close Android Studio first" + again, false, new[] { "dart" }, new[] { Path.Combine(local, "Pub", "Cache") });
            dev("Unreal Engine cache", "Rebuilt when you open a project", false, new[] { "UE4Editor", "UnrealEditor" }, new[] { Path.Combine(local, "UnrealEngine", "Common", "DerivedDataCache") }.Concat(Kids(Path.Combine(local, "UnrealEngine")).Select(d => Path.Combine(d, "DerivedDataCache"))).Distinct().ToArray());
            string hib = Path.Combine(Native.SystemDrive, "hiberfil.sys");
            if (!App.Store && Core.Single(hib) != null) l.Add(new JunkItem { Name = "Hibernation file", Info = "Turns off Hibernate and fast startup. Sleep still works. To undo, run: powercfg /h on", Default = false, Script = "powercfg.exe /h off", SingleFiles = { hib } });
            return l;
        }
    }
}
