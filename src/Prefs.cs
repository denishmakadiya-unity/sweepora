using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace CDriveCleaner
{
    // The user's choices, kept in one small text file.
    public static class Prefs
    {
        public static bool AskedIcon; public static int Look, TempDays = 1;   // Look: 0 as Windows, 1 light, 2 dark
        public static List<string> Keep = new List<string>();   // folders that are never touched
        static string FilePath { get { return Path.Combine(App.DataFolder, "settings.txt"); } }

        public static string Write() { return "look=" + Look + "\r\ntempdays=" + TempDays + "\r\n" + (AskedIcon ? "askedicon=1\r\n" : "") + string.Join("", Keep.Select(k => "keep=" + k + "\r\n").ToArray()); }
        public static void Read(string text)
        {
            int n; var keep = new List<string>();
            foreach (var line in text.Replace("\r", "").Split(new[] { '\n' }))
            {
                int i = line.IndexOf('='); if (i < 1) continue; string k = line.Substring(0, i), v = line.Substring(i + 1);
                if (k == "look" && int.TryParse(v, out n) && n >= 0 && n <= 2) Look = n;
                else if (k == "tempdays" && int.TryParse(v, out n) && n >= 1 && n <= 365) TempDays = n;
                else if (k == "askedicon") AskedIcon = v == "1";
                else if (k == "keep" && v.Trim() != "") keep.Add(v);
            }
            Keep = keep;
        }
        public static void Load() { try { if (File.Exists(FilePath)) Read(File.ReadAllText(FilePath)); } catch (Exception) { } }
        // Written to a second file first, so a power cut never leaves half a list of protected folders.
        public static bool Save()
        {
            try
            {
                Directory.CreateDirectory(App.DataFolder); string t = FilePath + ".new"; File.WriteAllText(t, Write(), new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Replace(t, FilePath, null); else File.Move(t, FilePath); return true;
            }
            catch (Exception e) { Core.Log("ERROR " + e.Message); return false; }
        }
        public static string TempText { get { return TempDays == 1 ? "1 day" : TempDays + " days"; } }

        public static bool WindowsIsDark()
        {
            try { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")) return k != null && k.GetValue("AppsUseLightTheme") is int && (int)k.GetValue("AppsUseLightTheme") == 0; }
            catch (Exception) { return false; }
        }
    }

    // Asked before anything is deleted, moved or sent to the Recycle Bin.
    public static class Guard
    {
        static string Norm(string p)
        {
            try { p = Path.GetFullPath(p); } catch (Exception) { }
            if (p.IndexOf('~') >= 0)   // only an existing path can be written out, so go up until one is found
                for (string up = p, rest = ""; !string.IsNullOrEmpty(up); rest = Path.Combine(Path.GetFileName(up), rest), up = Path.GetDirectoryName(up))
                    if (Directory.Exists(up) || File.Exists(up)) { p = rest == "" ? Native.LongPath(up) : Path.Combine(Native.LongPath(up), rest); break; }
            return Flat(p);
        }
        static string Flat(string p)
        {
            p = p.Replace('/', '\\'); if (p.StartsWith(@"\\?\")) p = p.Substring(4);
            return p.TrimEnd('\\') + "\\";
        }
        static bool Under(string p, string folder) { return p.StartsWith(folder, StringComparison.OrdinalIgnoreCase); }

        // Inside a folder the user protected. Used while walking, so it takes the path as it is.
        public static bool Kept(string path) { if (Prefs.Keep.Count == 0) return false; string p = Flat(path); return Prefs.Keep.Any(k => Under(p, Flat(k))); }

        // A place Windows or the user cannot do without. Also true for any folder that contains one.
        public static bool Vital(string path)
        {
            if (path.Trim().TrimEnd('\\', '/').Length <= 2) return true;   // C:\
            string p = Norm(path); if (p.Length <= 3) return true;
            var l = new List<string>();
            foreach (var f in new[] { Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.System }) l.Add(Environment.GetFolderPath(f));
            l.Add(Environment.GetEnvironmentVariable("SystemRoot") ?? ""); try { l.Add(Core.DownloadsFolder() ?? ""); } catch (Exception) { }
            return l.Where(x => x != "").Any(x => Under(Norm(x), p));
        }

        public static bool MayRemove(string path)
        {
            string p = Norm(path);
            return !Prefs.Keep.Any(k => Under(p, Norm(k)) || Under(Norm(k), p)) && !Vital(path);
        }
    }

    public class SettingsPage : Panel
    {
        readonly RowList keep = new RowList { Dock = DockStyle.Fill }; public event EventHandler LookChanged, RulesChanged;
        FlatButton icon; public void IconText() { if (icon != null) icon.Text = Shortcut.Exists ? "Remove icon" : "Add icon"; }
        public bool CanRemove { get { return keep.Selected != null; } }
        public event EventHandler Selection;

        public SettingsPage()
        {
            Dock = DockStyle.Fill; BackColor = Theme.Paper;
            var look = Box("Appearance", new object[] { "Same as Windows", "Light", "Dark" }, Prefs.Look); var days = new[] { 1, 3, 7, 30 };
            var age = Box("Age of temp files", days.Select(d => (object)(d == 1 ? "1 day" : d + " days")).ToArray(), Math.Max(0, Array.IndexOf(days, Prefs.TempDays)));
            int more = App.Store ? 0 : 60; var top = new Panel { Dock = DockStyle.Top, Height = Theme.S(206 + more), BackColor = Theme.Paper };
            Line(top, "Appearance", "Colours of the app", look, 0); Line(top, "Clean temp files older than", "A longer time is safer while installers and big programs run", age, 60);
            if (!App.Store)
            {
                icon = new FlatButton("Remove icon", false, (o, e) => { bool on = Shortcut.Exists; if (!(on ? Shortcut.Remove() : Shortcut.Make())) AskDialog.Tell(FindForm(), "The desktop icon did not change", "Windows did not allow it. You can also right-click Sweepora.exe and choose Show more options, Send to, Desktop."); IconText(); }) { Margin = Padding.Empty };
                Line(top, "Desktop icon", "Opens " + App.Name + " from the desktop, or with " + Shortcut.Keys, icon, 120); icon.Top -= Theme.S(4); IconText();
            }
            var h = Lbl("Never touch these folders", Theme.Title, Theme.Ink, Theme.S(136 + more), Theme.S(28)); var s = Lbl("Everything inside stays: it is not listed, cleaned, moved or removed on any page.", Theme.Body, Theme.Muted, Theme.S(166 + more), Theme.S(24)); top.Controls.Add(h); top.Controls.Add(s);
            keep.AccessibleName = "Folders that are never touched"; keep.EmptyText = "No folders yet. Choose \"Add folder\" to protect one,\nsuch as client work or a backup."; keep.Changed += (o, e) => { if (Selection != null) Selection(this, e); };
            Controls.Add(keep); Controls.Add(top); Fill();
            look.SelectedIndexChanged += (o, e) => { Prefs.Look = look.SelectedIndex; Prefs.Save(); if (LookChanged != null) LookChanged(this, e); };
            age.SelectedIndexChanged += (o, e) => { Prefs.TempDays = days[age.SelectedIndex]; Prefs.Save(); if (RulesChanged != null) RulesChanged(this, e); };
        }
        static ComboBox Box(string name, object[] items, int at) { var c = new Pick { Width = Theme.S(190), AccessibleName = name }; c.Items.AddRange(items); c.SelectedIndex = at; Theme.Field(c); return c; }
        static Label Lbl(string s, Font f, Color c, int y, int h) { var l = new Label { Text = s, Font = f, ForeColor = c, UseMnemonic = false, AutoEllipsis = true }; l.SetBounds(0, y, Theme.S(760), h); return l; }
        static void Line(Panel p, string title, string sub, Control box, int y)
        {
            y = Theme.S(y); var a = Lbl(title, Theme.Strong, Theme.Ink, y, Theme.S(22)); var b = Lbl(sub, Theme.Small, Theme.Muted, y + Theme.S(23), Theme.S(20)); a.Width = b.Width = Theme.S(440);
            box.Location = new Point(Theme.S(460), y + Theme.S(7)); p.Controls.Add(a); p.Controls.Add(b); p.Controls.Add(box);
        }
        void Fill() { keep.SetRows(Prefs.Keep.Select(k => new Row { Title = k.TrimEnd('\\', '/').Substring(k.TrimEnd('\\', '/').LastIndexOfAny(new[] { '\\', '/' }) + 1), Sub = k, Value = "Protected", Tag = k })); }
        public void Add(IWin32Window owner)
        {
            using (var d = new FolderBrowserDialog { Description = "Choose a folder that must never be touched", ShowNewFolderButton = false })
            {
                if (d.ShowDialog(owner) != DialogResult.OK || d.SelectedPath == "" || Prefs.Keep.Contains(d.SelectedPath, StringComparer.OrdinalIgnoreCase)) return;
                Prefs.Keep.Add(d.SelectedPath);
                if (!Prefs.Save()) { Prefs.Keep.Remove(d.SelectedPath); AskDialog.Tell(owner, "The folder was not added", "The settings file could not be saved. Free some space on the Windows drive and try again."); return; }
                Core.Log("Protected folder added: " + d.SelectedPath); Fill(); if (RulesChanged != null) RulesChanged(this, EventArgs.Empty);
            }
        }
        public void RemoveSelected()
        {
            if (keep.Selected == null) return; string k = (string)keep.Selected.Tag; Prefs.Keep.Remove(k); Prefs.Save(); Core.Log("Protected folder removed: " + k); Fill(); if (RulesChanged != null) RulesChanged(this, EventArgs.Empty);
        }
    }

    // Tries the app's own cleaning on throwaway files, so a problem on this PC shows before real files are involved.
    public static class SelfCheck
    {
        public class Result { public string Name, Note = ""; public bool Ok; }

        static void Make(string p, int size, int hoursOld)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllBytes(p, Enumerable.Range(0, size).Select(i => (byte)(i * 7 + size)).ToArray());
            var t = DateTime.Now.AddHours(-hoursOld); File.SetCreationTime(p, t); File.SetLastWriteTime(p, t);
        }

        public static List<Result> Run(Func<bool> cancelled)
        {
            var l = new List<Result>(); string root = Path.Combine(Path.GetTempPath(), "Sweepora check " + Guid.NewGuid().ToString("N").Substring(0, 8)); var saved = Prefs.Keep; bool win = Environment.OSVersion.Platform == PlatformID.Win32NT; int step = 0;
            Action<string, Func<string>> t = (name, f) =>
            {
                if (cancelled()) return; Track.Go(++step, win ? 14 : 10, name); var r = new Result { Name = name };
                try { r.Note = f() ?? ""; r.Ok = r.Note == ""; } catch (Exception e) { r.Note = e.GetType().Name + ": " + e.Message; }
                l.Add(r); Core.Log("Self-check, " + name + ": " + (r.Ok ? "passed" : "FAILED " + r.Note));
            };
            Func<string, string> at = n => Path.Combine(root, n.Replace('/', Path.DirectorySeparatorChar)); Func<string, JunkItem> item = n => new JunkItem { Name = "check", Folders = { at(n) }, MinAgeHours = 24 };
            try
            {
                t("Cleans old files and keeps new ones", () => { Make(at("a/old.tmp"), 900, 48); Make(at("a/sub/old2.tmp"), 100, 48); Make(at("a/new.tmp"), 500, 0); var r = Core.Clean(item("a"), null); return r.Freed == 1000 && File.Exists(at("a/new.tmp")) && !File.Exists(at("a/old.tmp")) ? null : "freed " + r.Freed; });
                t("Protected folders stay", () => { Make(at("b/keep/x.tmp"), 100, 48); Make(at("b/other/y.tmp"), 100, 48); Prefs.Keep = new List<string> { at("b/keep") }; var j = item("b"); j.Whole = true; Core.Clean(j, null); bool ok = File.Exists(at("b/keep/x.tmp")) && !File.Exists(at("b/other/y.tmp")) && !Guard.MayRemove(at("b")) && !Guard.MayRemove(at("b/keep/x.tmp")); Prefs.Keep = saved; return ok ? null : "a protected file was at risk"; });
                t("Windows and personal folders are refused", () => { var bad = new[] { Native.SystemDrive, Environment.GetEnvironmentVariable("SystemRoot"), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) }.Where(x => !string.IsNullOrEmpty(x) && Guard.MayRemove(x)).ToArray(); return bad.Length == 0 ? null : "not refused: " + string.Join(", ", bad); });
                t("Hindi names and long paths", () => { string deep = "c/" + new string('d', 60) + "/फ़ाइल नाम.tmp"; Make(at(deep), 300, 48); Core.Clean(item("c"), null); return File.Exists(at(deep)) ? "the file was not deleted" : null; });
                t("Read-only files", () => { Make(at("e/r.tmp"), 100, 48); File.SetAttributes(at("e/r.tmp"), FileAttributes.ReadOnly); Core.Clean(item("e"), null); return File.Exists(at("e/r.tmp")) ? "the file was not deleted" : null; });
                t("Finds duplicates and keeps one", () => { Make(at("f/one.bin"), 4000, 48); Make(at("f/two.bin"), 4000, 48); Make(at("f/three.bin"), 4001, 48); var g = Deep.Duplicates(new[] { at("f") }, 1, new string[0], () => false); return g.Count == 1 && g[0].Count == 2 ? null : g.Count + " groups"; });
                t("Moves a file and checks the copy", () => { Make(at("g/m.bin"), 70000, 48); Directory.CreateDirectory(at("h")); var b = File.ReadAllBytes(at("g/m.bin")); string to = Space.Target(at("g/m.bin"), at("h")); bool ok = Space.Move(at("g/m.bin"), at("h"), () => false, n => { }); return ok && !File.Exists(at("g/m.bin")) && File.ReadAllBytes(to).SequenceEqual(b) ? null : "the copy did not arrive"; });
                t("Finds project caches", () => { foreach (var n in new[] { "p/Game/Assets/a.txt", "p/Game/ProjectSettings/p.txt", "p/Game/Library/c.bin", "p/web/package.json", "p/web/node_modules/m/i.js" }) Make(at(n), 200, 48); var j = DriveJunk.Find(new[] { at("p") }, at("p"), false, new string[0], () => false).Where(x => x.Dev).ToList(); return j.Count == 2 ? null : j.Count + " found"; });
                t("Settings are saved", () => { string w = Prefs.Write(); int look = Prefs.Look, days = Prefs.TempDays; Prefs.Read(w); return Prefs.Write() == w && Prefs.Look == look && Prefs.TempDays == days && Prefs.Save() ? null : "the settings file could not be written"; });
                t("Reads the drives", () => Core.Drives().Count > 0 || !win ? null : "no drives found");
                if (win)
                {
                    t("Files in use are skipped", () => { Make(at("i/open.tmp"), 100, 48); using (File.Open(at("i/open.tmp"), FileMode.Open, FileAccess.Read, FileShare.None)) { var r = Core.Clean(item("i"), null); return r.Skipped == 1 && File.Exists(at("i/open.tmp")) ? null : "skipped " + r.Skipped; } });
                    t("Links to other folders are not followed", () => { Make(at("k/real/file.tmp"), 100, 48); Directory.CreateDirectory(at("k/junk")); int code; Pro.Capture("cmd.exe", "/d /c mklink /J \"" + at("k/junk/link") + "\" \"" + at("k/real") + "\"", 30, null, out code); if (code != 0) return "a test link could not be made"; var j = item("k/junk"); j.Whole = true; Core.Clean(j, null); bool ok = File.Exists(at("k/real/file.tmp")); return ok ? null : "a linked file was deleted"; });
                    t("Recycle Bin works", () => { Make(at("Sweepora self-check.txt"), 20, 48); return Native.Recycle(at("Sweepora self-check.txt")) ? null : "Windows did not take the file"; });
                    t("Reads apps and memory", () => { int a = Core.Apps().Count, m = Core.Memory().Count; return m > 0 ? null : a + " apps, " + m + " programs"; });
                }
            }
            finally { Prefs.Keep = saved; try { foreach (var f in Directory.GetFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); Directory.Delete(root, true); } catch (Exception) { } }
            return l;
        }

        public static string Report(List<Result> l)
        {
            int bad = l.Count(r => !r.Ok);
            return (bad == 0 ? "All " + l.Count + " checks passed." : bad + " of " + l.Count + " checks failed. Send this text to " + App.SupportEmail + ".") + "\n\n" + string.Join("\n", l.Select(r => (r.Ok ? "Passed   " : "FAILED   ") + r.Name + (r.Ok ? "" : "  (" + r.Note + ")")).ToArray()) + "\n\n" + AboutPage.Details();
        }
    }
}
