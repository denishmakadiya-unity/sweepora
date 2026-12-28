using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CDriveCleaner;
static class Tests
{
    static int bad;
    static void Ok(bool c, string n) { Console.WriteLine((c ? "PASS " : "FAIL ") + n); if (!c) bad++; }
    static void Make(string p, int size, int hoursOld)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllBytes(p, new byte[size]);
        var t = DateTime.Now.AddHours(-hoursOld); File.SetLastWriteTime(p, t); File.SetLastAccessTime(p, t);
    }
    static int Main()
    {
        string r = "/tmp/cdc_test"; if (Directory.Exists(r)) Directory.Delete(r, true);
        Make(r + "/temp/old.tmp", 1000, 48); Make(r + "/temp/new.tmp", 500, 1); Make(r + "/temp/a/b/deep.tmp", 2000, 72);
        Make(r + "/precious/photo.jpg", 9000, 900);
        System.Diagnostics.Process.Start("ln", "-s " + r + "/precious " + r + "/temp/link").WaitForExit();
        System.Diagnostics.Process.Start("ln", "-s " + r + "/precious " + r + "/rootlink").WaitForExit();
        var j = new JunkItem { Name = "t", MinAgeHours = 24, Folders = { r + "/temp", r + "/missing", r + "/rootlink" } };
        Ok(Core.Measure(j, null) == 3000, "measure counts only old files, not links");
        var c = Core.Clean(j, null);
        Ok(c.Freed == 3000 && c.Deleted == 2, "clean frees what was measured");
        Ok(File.Exists(r + "/temp/new.tmp"), "recent temp file kept");
        Ok(File.Exists(r + "/precious/photo.jpg"), "never deletes through a link");
        Ok(Directory.Exists(r + "/temp"), "root folder kept");
        var j0 = new JunkItem { Folders = { r + "/cache" } }; Make(r + "/cache/x/y.bin", 10, 0);
        Core.Clean(j0, null); Ok(!Directory.Exists(r + "/cache/x") && Directory.Exists(r + "/cache"), "empty subfolders removed");
        Make(r + "/cache/z.bin", 10, 0); j0.Processes = new[] { "mono" };
        var run = Core.Clean(j0, null); Ok(File.Exists(r + "/cache/z.bin") == (run.Note != ""), "running browser guard consistent (" + (run.Note != "" ? "blocked" : "not matched") + ")");
        Make(r + "/u/big.iso", 5000, 24 * 200); Make(r + "/u/small.txt", 10, 24 * 200); Make(r + "/u/recent.iso", 6000, 24);
        var f = Core.FindBig(new[] { r + "/u", r + "/u" }, 1000, 0, null);
        Ok(f.Count == 2 && f[0].Size == 6000, "big files: size filter, sort, no duplicates");
        Func<string, string> s = x => string.Join("|", Core.SplitCommand(x));
        Ok(s("\"C:\\Program Files\\A B\\un.exe\" /S") == "C:\\Program Files\\A B\\un.exe|/S", "quoted uninstall");
        Ok(s("C:\\Program Files\\A B\\un.exe /x y") == "C:\\Program Files\\A B\\un.exe|/x y", "unquoted path with spaces");
        Ok(s("C:\\Program Files\\A B\\un.exe") == "C:\\Program Files\\A B\\un.exe|", "no args");
        Ok(s("MsiExec.exe /I{AB-1}") == "MsiExec.exe|/X{AB-1}", "msi /I becomes /X");
        Ok(s("rundll32 a.dll,Un") == "rundll32|a.dll,Un", "no extension");
        Ok(Core.PickFolder("C:\\Program Files\\", "\"C:\\Program Files\\VLC\\vlc.exe\",0", null) == "C:\\Program Files\\VLC", "shared folder skipped, icon folder used");
        Ok(Core.PickFolder("C:\\Windows\\System32", null, "C:\\ProgramData\\Package Cache\\{1}\\x.exe /u") == null, "system folders never matched");
        Ok(Core.PickFolder("C:\\Users\\a\\AppData\\Local\\Programs\\Foo", null, null) != null && Core.PickFolder("C:\\Users\\a\\AppData\\Local", null, null) == null, "per-user app folder");
        var ap = new System.Collections.Generic.List<AppEntry> { new AppEntry { Name = "VLC", Folder = "C:\\Program Files\\VLC" }, new AppEntry { Name = "VLC2", Folder = "C:\\Program Files\\VLC2" }, new AppEntry { Name = "none" } };
        Core.AddUsage(ap, new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, long>> { new System.Collections.Generic.KeyValuePair<string, long>("c:\\program files\\vlc\\vlc.exe", 7) }, new System.Collections.Generic.List<string> { "C:\\Program Files\\VLC2\\u.exe" }, new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, DateTime>>());
        Ok(ap[0].Running == 1 && ap[0].Ram == 7 && !ap[0].Startup && ap[1].Running == 0 && ap[1].Startup, "running/startup matched to right app");
        Ok(Core.DecodeRun("{6Q809377-6NS0-444O-8957-N3773S02200R}\\IYP\\iyp.rkr").EndsWith("\\Program Files\\VLC\\vlc.exe"), "last-run record decoded");
        Ok(Core.IsSystemPath(null, "C:\\Windows") && Core.IsSystemPath("c:\\windows\\explorer.exe", "C:\\Windows") && !Core.IsSystemPath("C:\\WindowsApps2\\a.exe", "C:\\Windows"), "Windows processes are protected");
        Ok(!Core.CloseNicely(new MemEntry { System = true }) && !Core.ForceClose(new MemEntry { System = true }), "cannot close a Windows process");
        Ok(System.Runtime.InteropServices.Marshal.SizeOf(typeof(CDriveCleaner.MainForm).Assembly.GetType("CDriveCleaner.Native+MemStatus")) == 64, "memory struct is 64 bytes");
        string dr = r + "/drv/"; int old = 24 * 200;
        foreach (var p in new[] { "Movies/a.mkv", "Windows/x.bin", "Builds/Windows/game.bin", "Proj/Library/art.bin", "Proj/Assets/level.bin", "Repo/.git/pack.bin", "steamapps/common/g.bin", "$Recycle.Bin/z.bin", "Tools/App/app.bin", "Books/Library/scan.bin" }) Make(dr + p, 5000, old);
        Directory.CreateDirectory(dr + "Proj/ProjectSettings");
        var got = Core.FindBig(Core.SearchRoots(dr), 1000, 0, null, new[] { r + "/drv/Tools/App" }).Select(x => x.Path.Substring(x.Path.IndexOf("/drv/") + 5)).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        Ok(string.Join(",", got) == "Books/Library/scan.bin,Builds/Windows/game.bin,Movies/a.mkv,Proj/Assets/level.bin", "other drive: system, app, game, git and Unity Library skipped");
        Directory.CreateDirectory(dr + "MyTemp"); var o1 = Core.OtherDriveJunk(dr, dr + "MyTemp");
        Ok(o1.Count == 2 && o1[0].Default && o1[1].IsRecycleBin && !o1[1].Default && o1[1].Drive == dr, "other drive: moved temp folder and its own Recycle Bin");
        Ok(Core.OtherDriveJunk(dr, dr + "Movies").Count == 1 && Core.OtherDriveJunk(dr, dr).Count == 1, "odd TEMP setting is ignored");
        Ok(Core.JunkList(new[] { dr, r + "/drv2/" }).Count(x => x.Name.StartsWith("Recycle Bin (")) == 2, "each drive has its own Recycle Bin");
        Func<string, string, string, AppEntry> ap2 = (n1, p1, f1) => new AppEntry { Name = n1, Publisher = p1, Folder = f1 };
        Func<AppEntry, AppEntry[], string> ks = (a1, os) => string.Join(",", Deep.Keys(a1, os).OrderBy(x => x).ToArray());
        Ok(Deep.NameKey("Demo Editor 2.1.0 (x64)") == "demoeditor" && Deep.NameKey("7-Zip 23.01 (x64)") == "7zip", "app name cleaned of version");
        Ok(ks(ap2("VLC media player", "VideoLAN", "C:\\Program Files\\VideoLAN\\VLC"), new AppEntry[0]) == "vlc,vlcmediaplayer", "install folder name also used");
        Ok(ks(ap2("Unity 2021.3.1f1", "Unity Technologies", "D:\\Editors\\2021.3.1f1"), new[] { ap2("Unity Hub", "Unity Technologies", "C:\\Program Files\\Unity Hub") }) == "", "name shared with another installed app is never used");
        Ok(ks(ap2("Games", "x", "D:\\Games"), new AppEntry[0]) == "", "generic names never used");
        Func<string, IEnumerable<string>> kids = x => x == "Google" ? new[] { "Chrome", "Drive" } : x == "Demo" ? new[] { "Other" } : new string[0];
        var ch = ap2("Google Chrome", "Google LLC", "C:\\Program Files\\Google\\Chrome\\Application");
        Ok(string.Join(",", Deep.Match(new[] { "Google", "Microsoft", "Googly" }, kids, Deep.Keys(ch, new AppEntry[0]), ch.Publisher, ch.Name).Select(x => string.Join("/", x)).ToArray()) == "Google/Chrome", "publisher folder itself is never matched");
        Ok(Deep.Shared("D:\\Games", new[] { ap2("B", "", "D:\\Games\\B") }, new string[0]) && !Deep.Shared("D:\\Games\\A", new[] { ap2("B", "", "D:\\Games\\AB") }, new string[0]) && Deep.Shared("C:\\X", new AppEntry[0], new[] { "c:\\x\\run.exe" }), "folder with another app or a running program is protected");
        Ok(!Core.UninstallerMissing(new AppEntry { IsMsi = true, Uninstall = "{x}" }) && Core.UninstallerMissing(new AppEntry { Uninstall = "\"C:\\nope\\unins.exe\"" }), "missing uninstaller detected");
        string du = r + "/dup/"; foreach (var dp in new[] { "Keep/a.bin", "Downloads/a.bin", "z/b.bin", "Game/Assets/a.bin", "Repo/a.bin" }) Make(du + dp, 200000, 100);
        Directory.CreateDirectory(du + "Game/ProjectSettings"); Directory.CreateDirectory(du + "Repo/.git"); var odd = new byte[200000]; odd[199999] = 1; File.WriteAllBytes(du + "z/almost.bin", odd); File.Delete(du + "z/b.bin");
        var dg = Deep.Duplicates(new[] { du, du }, 1000, new string[0], () => false);
        Ok(dg.Count == 1 && dg[0].Count == 2 && dg[0][0].Path.Contains("Keep") && dg[0][1].Path.Contains("Downloads"), "duplicates: exact match only, projects skipped, Downloads copy goes");
        Ok(Deep.Intact(dg[0][0]), "kept file verified"); File.AppendAllText(dg[0][0].Path, "x"); Ok(!Deep.Intact(dg[0][0]), "changed file blocks removing its copy");
        var fn = Deep.Measure(r + "/dup", () => false); Ok(fn.Size == Core.Walk(r + "/dup", null, null).Sum(x => x.Length) && fn.Kids.Sum(x => x.Size) + fn.Own == fn.Size, "folder sizes add up");
        string wg = "\r   - \r\nName              Id                Version Available Source\r\n-----------------------------------------------------------\r\n7-Zip 22.01 (x64) 7zip.7zip         22.01   24.08     winget\r\nDemo App          Demo.App          < 1.0   2.0       winget\r\nBad               not an id & calc  1       2         winget\r\n3 upgrades available.\r\n";
        var ul = Pro.ParseUpdates(wg); Ok(ul.Count == 2 && ul[0].Id == "7zip.7zip" && ul[0].New == "24.08" && ul[0].Name == "7-Zip 22.01 (x64)" && ul[1].Old == "< 1.0", "winget table read, odd ids dropped");
        Ok(Pro.ParseUpdates("No installed package found matching input criteria.").Count == 0, "no updates handled");
        Ok(!Pro.ValidId("a.b&calc") && !Pro.ValidId("a.b\"") && Pro.ValidId("Notepad++.Notepad++"), "update id is safe to pass on");
        Ok(Pro.IsOn(null) && Pro.IsOn(Pro.ApprovedValue(true)) && !Pro.IsOn(Pro.ApprovedValue(false)) && Pro.ApprovedValue(false).Length == 12, "startup on/off bytes");
        Ok(Pro.LooksSecurity("Avast Antivirus") && Pro.LooksSecurity("Quick Heal") && !Pro.LooksSecurity("Demo Chat"), "security programs recognised");
        Ok(Pro.IsBroken("C:\\nope\\a.exe", new[] { "C:\\" }) && !Pro.IsBroken("E:\\nope\\a.exe", new[] { "C:\\" }) && !Pro.IsBroken("\\\\srv\\a.exe", new[] { "C:\\" }), "shortcut to an unplugged drive is not called broken");
        Ok(Pro.AvOn(397568) && Pro.AvOn(266240) && !Pro.AvOn(393472), "antivirus state read");
        Ok(Pro.Tools("D:").Any(x => x.Commands != null && x.Commands[0].StartsWith("chkdsk.exe|D: /scan")) && Pro.Tools("D:").Count(x => x.Toggle) == 5, "tools use the chosen drive");
        var ev = Pro.CountEvents("<Event xmlns='x'><EventData><Data>a.exe</Data><Data>1.0</Data></EventData></Event><Event xmlns='x'><EventData><Data Name='AppName'>A.exe</Data></EventData></Event>\n<Event xmlns='x'><EventData><Data>b &amp; c.exe</Data></EventData></Event>");
        Ok(ev.Count == 2 && ev["a.exe"] == 2 && ev["b & c.exe"] == 1, "crashes counted per program");
        Ok(Pro.Percent("[=====  62.3%  ====]") == 0.623 && Pro.Percent("Verification 45% complete.") == 0.45 && Pro.Percent("Done") < 0, "percent read from Windows tools");
        Track.Reset(); Ok(Track.Overall < 0, "unknown length shows no percent"); Track.Go(3, 4, "x"); Track.Part = 0.5; Ok(Math.Abs(Track.Overall - 0.625) < 1e-9, "percent covers all steps");
        Track.Reset(); Make(r + "/pg/a.tmp", 100, 50); Make(r + "/pg/b.tmp", 300, 50); var pj = new JunkItem { Folders = { r + "/pg" }, Size = 400 }; Track.Go(1, 1, "x"); Core.Clean(pj, null);
        Ok(Track.Deleted == 2 && Track.Freed == 400 && Track.Overall == 1 && Track.Take(99).Count(x => x.Contains("Deleted   ")) == 2, "cleaning reports every file");
        Ok(Pro.Tools("D:").All(x => x.Toggle || x.Open != null || x.Commands.All(c9 => c9.Split('|').Length == 3)), "every tool can run inside the app");
        string dw = r + "/dls/"; Make(dw + "setup.EXE", 900, 50); Make(dw + "a.zip", 100, 50); Make(dw + "x.crdownload", 10, 1); Make(dw + "Folder/in/b.bin", 5000, 50); Make(dw + "Proj/.git/c", 50, 5); Make(dw + "desktop.ini", 5, 5);
        var dl = Core.Downloads(dw, () => false); Func<string, BigFile> one = x9 => dl.Single(y => y.Path.EndsWith(x9));
        Ok(dl.Count == 5 && dl[0].Path.EndsWith("Folder") && dl[0].Size == 5000 && dl[0].IsFolder && one("setup.EXE").Kind == "Setup file" && one("a.zip").Kind == "Archive" && one("x.crdownload").Kind == "Unfinished download" && one("Proj").Kind == "Project folder", "downloads listed with kind and folder size");
        Ok(Core.OldWindows(r + "/dls") == null, "no old Windows files, no entry"); Make(r + "/ow/Windows.old/w.dll", 70, 5); var ow = Core.OldWindows(r + "/ow");
        Ok(ow != null && !ow.Default && ow.Handlers.Contains("Previous Installations") && Core.Measure(ow, null) == 70, "old Windows files found and never ticked by themselves");
        Func<string, string, SpaceDo> ds = (a8, b8) => Space.Describe(a8, b8).Do;
        Ok(ds("C:\\Users\\a\\.gradle", "home") == SpaceDo.Projects && ds("C:\\ProgramData\\BlueStacks_nxt", "data") == SpaceDo.Uninstall && ds("C:\\Program Files\\Unity", "program") == SpaceDo.Uninstall && ds("C:\\Users\\a\\Downloads", "home") == SpaceDo.Downloads && ds("C:\\Users\\a\\.android", "home") == SpaceDo.Open && Space.Describe("C:\\Users\\a\\AppData\\Local\\Packages", "data").Info.Contains("Do not delete"), "advice for large folders");
        string mv = r + "/mv/"; Make(mv + "from/Videos/a.mp4", 3000000, 900); var stamp = File.GetLastWriteTime(mv + "from/Videos/a.mp4"); long seenBytes = 0;
        Ok(Space.Move(mv + "from/Videos/a.mp4", mv + "to", () => false, n9 => seenBytes += n9) && !File.Exists(mv + "from/Videos/a.mp4") && seenBytes == 3000000, "file moved with progress");
        string mvd = Directory.GetFiles(mv + "to", "*", SearchOption.AllDirectories).Single(); Ok(mvd.EndsWith("a.mp4") && new FileInfo(mvd).Length == 3000000 && Math.Abs((File.GetLastWriteTime(mvd) - stamp).TotalSeconds) < 2, "moved copy complete and dated");
        Make(mv + "from/Videos/a.mp4", 500, 1); Space.Move(mv + "from/Videos/a.mp4", mv + "to", () => false, n9 => { }); Ok(Directory.GetFiles(mv + "to", "*", SearchOption.AllDirectories).Length == 2, "same name never overwrites");
        Make(mv + "from/b.bin", 5000, 1); Ok(!Space.Move(mv + "from/b.bin", mv + "to", () => true, n9 => { }) && File.Exists(mv + "from/b.bin") && Directory.GetFiles(mv + "to", "*.moving", SearchOption.AllDirectories).Length == 0, "stopping keeps the original and leaves no half copy");
        Ok(Core.Single(mv + "from/b.bin").Length == 5000 && Core.Single(mv + "nope/x") == null, "single file lookup");
        Func<string, string, bool> sg = (n8, c8) => { var s8 = new StartItem { Name = n8, Command = c8, Security = Pro.LooksSecurity(n8 + " " + c8) }; Pro.Judge(s8); return s8.Suggest && s8.Advice != ""; };
        Ok(sg("Discord", "") && sg("Opera Browser Assistant", "") && sg("BlueStacks Service", "") && sg("MicrosoftEdgeAutoLaunch_12", "") && sg("Send to OneNote", "") && sg("TeamViewer", ""), "startup: optional apps are suggested off");
        Ok(!sg("Realtek HD Audio", "") && !sg("Quick Heal", "") && !sg("GlassWire", "") && !sg("Google Update Service", "") && !sg("ASUS Hotkey", "") && !sg("Some Unknown Tool", "") && !sg("OneDrive", "") && !sg("Opera scheduled Autoupdate 1643181094", ""), "startup: drivers, security, updaters and unknown items are not");
        Ok(sg("Discord", "\"C:\\Users\\Asus\\AppData\\Local\\Discord\\Update.exe\"") && sg("Steam", "C:\\Users\\Asus\\x\\steam.exe") && !sg("ASUS Splendid", "C:\\Program Files\\ASUS\\a.exe") && !sg("Cooperation Tool", "") && !sg("Original Notes", ""), "startup: the Windows user name does not change the advice");
        var nv = Heat.ParseNvidia("NVIDIA GeForce MX330, 54\r\nBad, [N/A]\r\n"); Ok(nv.Count == 1 && nv[0].C == 54 && nv[0].Name.EndsWith("MX330") && nv[0].State == "Normal", "graphics temperature read");
        Ok(Heat.FromTenthKelvin(3352) == 62 || Math.Abs(Heat.FromTenthKelvin(3352) - 62.05) < 0.06, "sensor units converted"); Ok(!Heat.Sane(0) && !Heat.Sane(-273) && Heat.Sane(62), "broken sensors ignored");
        Ok(new HeatReading { C = 91, Warm = 75, Hot = 90 }.State == "Hot" && new HeatReading { C = 80, Warm = 75, Hot = 90 }.State == "Warm", "hot and warm levels");
        var tx = new System.Xml.XmlDocument(); tx.LoadXml(Heat.TaskXml("C:\\Program Files\\Drive & C\\x.exe", "/start", "PC\\A<b", true).Substring(41)); Ok(tx.GetElementsByTagName("Command")[0].InnerText == "C:\\Program Files\\Drive & C\\x.exe" && tx.GetElementsByTagName("LogonTrigger").Count == 1 && tx.GetElementsByTagName("DisallowStartIfOnBatteries")[0].InnerText == "false", "startup task file is valid and runs on battery");
        var qk = Core.JunkList(new[] { "/" }).Where(x => x.Quick).ToList(); Ok(qk.Count >= 2 && qk.All(x => x.Processes.Length == 0 && !x.IsRecycleBin && x.Script == null && !x.Name.Contains("cache")), "startup cleaning leaves browsers, caches and the Recycle Bin alone");
        Ok(new[] { "adobeTemp", "4DefaultTemp", "4DefaultTempSaveScan", "msdownld.tmp", "temp", "TMP", "FOUND.000" }.All(DriveJunk.TempName) && !new[] { "Templates", "Attempt", "Template_v2", "Contemporary", "Trips", "WorkTemplates" }.Any(DriveJunk.TempName), "temp folder names");
        string dj = r + "/dj"; int o9 = 24 * 40;
        foreach (var f7 in new[] { "Work/GameA/Library/a.bin", "Work/GameA/Assets/scene.unity", "Work/GameA/Assets/x.tmp", "Work/GameA/Temp/t", "Work/GameA/Builds/Win_BackUpThisFolder_ButDontShipItWithYourGame/s.pdb", "Work/GameA/Builds/game.exe", "Work/App/build/intermediates/i", "Work/App/build/outputs/app.apk", "Work/App/build.gradle", "Work/App/src/m.kt", "Web/package.json", "Web/node_modules/p/i.js", "adobeTemp/z", "Docs/old.tmp", "Docs/Thumbs.db", "Docs/thesis.docx", "Books/Library/novel.pdf", "Docs/Temp/keep.txt", "Disk Drill/r.tmp", "Repo/.git/x.tmp" }) Make(dj + "/" + f7, 1000, o9);
        Directory.CreateDirectory(dj + "/Work/GameA/ProjectSettings"); var df = DriveJunk.Find(new[] { dj }, dj, true, new string[0], () => false); foreach (var j7 in df) j7.Size = Core.Measure(j7, null);
        Ok(df.Count == 6 && df.Single(x => x.Name == "Unity project: GameA").Size == 2000 && !df.Any(x => x.Default) && df.Single(x => x.Name.StartsWith("Old temp files")).SingleFiles.Count == 2 && df.Count(x => x.Dev) == 4, "whole drive search finds each kind and ticks nothing by itself");
        foreach (var j7 in df) { j7.Processes = new string[0]; j7.MinAgeHours = 0; Core.Clean(j7, () => false); } Func<string, bool> ex = p7 => File.Exists(dj + "/" + p7);
        Ok(ex("Work/GameA/Assets/scene.unity") && ex("Work/GameA/Assets/x.tmp") && ex("Work/GameA/Builds/game.exe") && ex("Work/App/build/outputs/app.apk") && ex("Work/App/src/m.kt") && ex("Web/package.json") && ex("Docs/thesis.docx") && ex("Books/Library/novel.pdf") && ex("Docs/Temp/keep.txt") && ex("Disk Drill/r.tmp") && ex("Repo/.git/x.tmp"), "cleaning everything keeps scenes, code, APKs, documents, backups and git");
        Ok(!ex("Work/GameA/Library/a.bin") && !ex("Work/GameA/Temp/t") && !ex("Work/App/build/intermediates/i") && !ex("Web/node_modules/p/i.js") && !ex("adobeTemp/z") && !ex("Docs/old.tmp"), "and removes the junk");
        bool wasStore = App.Store; App.Store = true; var sj = Core.JunkList(new[] { "/" }); App.Store = wasStore;
        Ok(!sj.Any(x => x.Service != null || x.Script != null || x.Handlers != null || x.Name.StartsWith("Windows")), "Store version lists nothing that needs admin rights");
        Ok(HelpText.Topics().Count >= 9 && HelpText.Topics().All(x => x.Body.Length > 60 && !x.Body.Contains("Drive Cleaner")) && AboutPage.Details().Contains("Sweepora"), "help and about texts");
        New(r); return bad;
    }
    static void New(string r)
    {
        // protected folders, on every way a file can go
        string gk = r + "/gk"; foreach (var f in new[] { "Client/a.tmp", "Client/deep/b.tmp", "ClientOld/c.tmp", "d.tmp" }) Make(gk + "/" + f, 1000, 24 * 40); Prefs.Keep = new List<string> { gk + "/client/" };
        var kj = new JunkItem { Name = "k", Folders = { gk }, SingleFiles = { gk + "/Client/a.tmp" }, Whole = true }; Ok(Core.Measure(kj, null) == 2000, "protected folders are not counted, and ClientOld is not mixed up with Client");
        Ok(Core.Preview(kj, null).Count == 2, "View files lists exactly what is deleted"); Core.Clean(kj, null); Ok(File.Exists(gk + "/Client/a.tmp") && File.Exists(gk + "/Client/deep/b.tmp") && !File.Exists(gk + "/ClientOld/c.tmp") && !File.Exists(gk + "/d.tmp"), "cleaning leaves protected folders");
        Ok(!Guard.MayRemove(gk) && !Guard.MayRemove(gk + "/Client") && !Guard.MayRemove(gk + "/Client/deep/../a.tmp") && !Guard.MayRemove(gk + "/ClientOld/../Client/a.tmp") && Guard.MayRemove(gk + "/ClientOld"), "a parent, the folder itself and disguised paths are refused");
        Ok(!Space.Move(gk + "/Client/a.tmp", r + "/gkto", () => false, n => { }) && File.Exists(gk + "/Client/a.tmp") && Core.FindBig(new[] { gk }, 1, 0, () => false).Count == 0 && !DriveJunk.Find(new[] { gk }, gk, false, new string[0], () => false).Any(x => x.SingleFiles.Count > 0), "not moved, not listed");
        Prefs.Keep = new List<string>(); string hm = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); Ok(!Guard.MayRemove("/") && !Guard.MayRemove("C:\\") && !Guard.MayRemove(hm) && !Guard.MayRemove(Path.GetDirectoryName(hm)) && Guard.MayRemove(hm + "/.cache/x"), "drive, home and its parent are always refused");
        Prefs.Read("look=2\ntempdays=7\nkeep=D:\\Work=A\r\nkeep=\nkeep=D:\\B\ntempdays=0\nlook=9\nrubbish"); Ok(Prefs.Look == 2 && Prefs.TempDays == 7 && Prefs.Keep.SequenceEqual(new[] { "D:\\Work=A", "D:\\B" }), "settings are read, wrong values ignored"); string pw = Prefs.Write(); Prefs.Read(pw); Ok(Prefs.Write() == pw && Core.JunkList(new[] { "/" }).First().MinAgeHours == 168, "and written the same, temp age is used"); Prefs.Read("look=0\ntempdays=1"); 
        string ff = r + "/ff/Demo Scan"; Make(ff + "/x.exe", 10, 1); Func<string, string, string, bool, string> wf = (n, p, f, msi) => Deep.WhyNotForce(new AppEntry { Name = n, Publisher = p, Folder = f, IsMsi = msi, RegKey = "k" }, new[] { new AppEntry { Name = "Other", Folder = r + "/ff/Other", RegKey = "o" } });
        Ok(wf("Demo Scan Plus", "Demo", ff, false) == null, "a broken app may be removed by force"); Directory.CreateDirectory(r + "/ff/Other/Inner Tool"); Directory.CreateDirectory(r + "/ff/Games");
        Ok(wf("Demo Scan", "Demo", ff, true) != null && wf("Demo Scan Driver", "Demo", ff, false) != null && wf("Demo Scan", "Microsoft Corporation", ff, false) != null && wf("Demo Scan", "x", r + "/ff/Games", false) != null && wf("Inner Tool", "x", r + "/ff/Other/Inner Tool", false) != null && wf("Demo", "x", null, false) != null && wf("Gone", "x", r + "/ff/Gone", false) != null, "drivers, Microsoft, shared and unknown folders may not");
        Func<int, string, string, string> bv = (id, tm, dt) => "<Event xmlns='x'><System><EventID>" + id + "</EventID><TimeCreated SystemTime='" + tm + "'/></System><EventData>" + dt + "</EventData></Event>"; string now = DateTime.UtcNow.AddHours(-1).ToString("o"), old = DateTime.UtcNow.AddDays(-2).ToString("o");
        var be = Boot.Parse(bv(100, old, "<Data Name='BootTime'>71000</Data><Data Name='MainPathBootTime'>31000</Data>") + "\n" + bv(100, now, "<Data Name=\"BootTime\">152000</Data><Data Name=\"MainPathBootTime\">62000</Data>") + bv(200, now, "<Data Name='ShutdownTime'>18500</Data>") + bv(101, now, "<Data Name='FriendlyName'>Demo &amp; Co</Data><Data Name='TotalTime'>9000</Data>") + bv(101, old, "<Data Name='FriendlyName'>Demo &amp; Co</Data><Data Name='TotalTime'>7000</Data>") + bv(203, now, "<Data Name='FriendlyName'></Data><Data Name='Name'>slow.exe</Data><Data Name='TotalTime'>5000</Data>")); string br = Boot.Report(be, false, true);
        Ok(be.Count == 6 && be[be.Count - 1].Time < be[0].Time && br.Contains("62 s,  2 min 32 s") && br.IndexOf("62 s,") < br.IndexOf("31 s,  71 s") && br.Contains("18 s") | br.Contains("19 s") && br.Contains("Demo & Co:  8 s, 2 times") && br.Contains("slow.exe:  5 s") && br.Contains("Fast startup: off") && br.Contains("Windows Update waits"), "start and shutdown times are read"); Ok(Boot.Report(new List<Boot.Ev>(), null, false).StartsWith("Windows has not"), "and an empty record is explained");
        // projects of every kind
        string pj = r + "/pj"; foreach (var f in new[] { "U/G.uproject", "U/Intermediate/x", "U/Content/m.uasset", "U/Saved/SaveGames/s.sav", "Go/project.godot", "Go/.godot/imported/i", "Go/.godot/export_credentials.cfg", "Go/main.gd", "F/pubspec.yaml", "F/.dart_tool/x", "F/build/app/outputs/app.apk", "F/build/app/intermediates/x", "F/android/build.gradle", "F/android/app/build.gradle", "F/android/app/build/intermediates/x", "N/L.csproj", "N/obj/x", "N/bin/L.dll", "N/Program.cs", "R/Cargo.toml", "R/target/debug/x", "R/target/release/app", "W/package.json", "W/node_modules/a/package.json", "W/node_modules/a/i.js", "W/packages/one/package.json", "W/packages/one/node_modules/b/i.js", "W/packages/one/src/index.js", "L/node_modules/z/i.js" }) Make(pj + "/" + f, 1000, 24 * 40);
        var pf = DriveJunk.Find(new[] { pj }, pj, true, new string[0], () => false); foreach (var x in pf) x.Size = Core.Measure(x, null);
        Ok(string.Join("|", pf.Where(x => x.Dev).OrderBy(x => x.Name).Select(x => x.Name + "=" + x.Size).ToArray()) == ".NET project: N=1000|Flutter project: F=3000|Godot project: Go=1000|Node.js project: W=3000|Rust project: R=1000|Unreal project: U=1000", "each project is one row, its parts are counted with it: " + string.Join("|", pf.Where(x => x.Dev).OrderBy(x => x.Name).Select(x => x.Name + "=" + x.Size).ToArray()));
        foreach (var x in pf) { x.Processes = new string[0]; x.MinAgeHours = 0; Core.Clean(x, () => false); } var left = Directory.GetFiles(pj, "*", SearchOption.AllDirectories).Select(x => x.Substring(pj.Length + 1)).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        Ok(left.Contains("Go/.godot/export_credentials.cfg") && left.Contains("U/Saved/SaveGames/s.sav") && left.Contains("F/build/app/outputs/app.apk") && left.Contains("N/bin/L.dll") && left.Contains("R/target/release/app") && left.Contains("W/packages/one/src/index.js") && left.Contains("L/node_modules/z/i.js") && !left.Any(x => x.Contains("ntermediate") || x.Contains("/obj/") || x.Contains("W/node_modules")), "passwords, saves, finished builds and code stay");
        var sc = SelfCheck.Run(() => false); Ok(sc.Count == 10 && sc.All(x => x.Ok), "self-check passes: " + string.Join("; ", sc.Where(x => !x.Ok).Select(x => x.Name + " " + x.Note).ToArray())); Ok(!Directory.GetDirectories(Path.GetTempPath(), "Sweepora check*").Any() && Prefs.Keep.Count == 0, "and leaves nothing behind");
        // contrast of every text colour, both looks (WCAG AA)
        Func<System.Drawing.Color, double> lum = c => { Func<int, double> q = v => { double z = v / 255.0; return z <= 0.03928 ? z / 12.92 : Math.Pow((z + 0.055) / 1.055, 2.4); }; return 0.2126 * q(c.R) + 0.7152 * q(c.G) + 0.0722 * q(c.B); }; Func<System.Drawing.Color, System.Drawing.Color, double> con = (a, b) => { double x = lum(a), y = lum(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); };
        foreach (bool dk in new[] { false, true }) { Theme.Colours(dk); var W = System.Drawing.Color.White; var low = new[] { con(Theme.Ink, Theme.Paper), con(Theme.Muted, Theme.Paper), con(Theme.Muted, Theme.Hover), con(Theme.Muted, Theme.NeelTint), con(Theme.Ink, Theme.NeelTint), con(W, Theme.Neel), con(W, Theme.NeelHover), con(W, Theme.Danger), con(W, Theme.Side), con(Theme.OnDark, Theme.NavActive), con(Theme.OnDark, Theme.Side), con(Theme.Muted, Theme.Free) }.Min(); Ok(low >= 4.5, (dk ? "dark" : "light") + " colours are readable, lowest contrast " + low.ToString("0.0")); } Theme.Colours(false);

    }
}
