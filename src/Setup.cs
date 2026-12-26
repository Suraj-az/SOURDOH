using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace SOURDOH
{
    // null = leave as it is (used when updating)
    public class InstallOptions { public bool? Desktop = true, Startup = true, Explorer = true; }

    // How this copy runs: installed (per-user, %LOCALAPPDATA%\Programs\SOURDOH, no admin) or standalone (portable.txt + a data folder beside the exe).
    // SOURDOH_SETUP_SANDBOX=<dir> redirects every path and registry key into a sandbox, for tests.
    public static class Setup
    {
        public static string Sandbox { get { string s = Environment.GetEnvironmentVariable("SOURDOH_SETUP_SANDBOX"); return string.IsNullOrEmpty(s) ? null : s; } }
        static string SandboxKeys { get { return @"Software\SOURDOH-Sandbox\" + Path.GetFileName(Sandbox.TrimEnd('\\')); } }     // one each, so tests can run side by side
        public static string InstallDir { get { return Sandbox != null ? Path.Combine(Sandbox, "Programs", "SOURDOH") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "SOURDOH"); } }
        public static string InstallExe { get { return Path.Combine(InstallDir, "SOURDOH.exe"); } }
        public static string DefaultData { get { return Sandbox != null ? Path.Combine(Sandbox, "AppData", "SOURDOH") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SOURDOH"); } }
        static string StartMenuDir { get { return Sandbox != null ? Path.Combine(Sandbox, "StartMenu") : Environment.GetFolderPath(Environment.SpecialFolder.Programs); } }
        static string DesktopDir { get { return Sandbox != null ? Path.Combine(Sandbox, "Desktop") : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory); } }
        public static string StartMenuLink { get { return Path.Combine(StartMenuDir, "SOURDOH.lnk"); } }
        public static string DesktopLink { get { return Path.Combine(DesktopDir, "SOURDOH.lnk"); } }
        public static string RunKey { get { return Sandbox != null ? SandboxKeys + @"\Run" : @"Software\Microsoft\Windows\CurrentVersion\Run"; } }
        public static string ClassesBase { get { return Sandbox != null ? SandboxKeys + @"\Classes" : @"Software\Classes"; } }
        public static string ProtocolKey { get { return ClassesBase + @"\sourdoh"; } }
        public static string UninstallKey { get { return Sandbox != null ? SandboxKeys + @"\Uninstall\SOURDOH" : @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SOURDOH"; } }

        public static string ThisExe { get { return Assembly.GetEntryAssembly().Location; } }
        public static bool IsInstalled { get { return File.Exists(InstallExe); } }
        public static bool IsInstalledCopy(string exe) { return SamePath(Path.GetDirectoryName(exe), InstallDir); }
        public static bool IsPortableCopy(string exe) { return File.Exists(Path.Combine(Path.GetDirectoryName(exe), "portable.txt")); }

        static bool SamePath(string a, string b)
        {
            try { return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        // ---------------------------------------------------------------- start-up decision
        // Runs before anything else. Returns -1 to carry on starting this copy, otherwise the process exit code.
        public static int Startup(string[] args)
        {
            string a0 = args.Length > 0 ? args[0] : "";
            if (AppPaths.Logs == null && Environment.GetEnvironmentVariable("SOURDOH_DATA") == null)
            {
                // install / update / uninstall happen before the app sets up its folders; log them to the installed copy's log
                try { AppPaths.Logs = Path.Combine(DefaultData, "logs"); } catch { }
            }
            if (a0 == "--install") return InstallCli(args);
            if (a0 == "--apply-update") return Updates.Apply(args);
            if (a0 == "--uninstall") return Uninstall(args.Contains("--quiet"), args.Contains("--remove-data"));
            if (a0 == "--portable") { string err = MakePortable(ThisExe); return err == null ? -1 : 2; }
            if (a0 == "--setup") return Welcome(ThisExe, args.Skip(1).ToArray(), true, (IsInstalled && !IsInstalledCopy(ThisExe)) || (!IsInstalled && Legacy.Installed));
            if (a0 == "--selftest" || a0 == "--screenshot" || a0 == "--exit") return -1;
            if (Environment.GetEnvironmentVariable("SOURDOH_DATA") != null && Sandbox == null) return -1;
            string exe = ThisExe;
            if (IsInstalledCopy(exe) || IsPortableCopy(exe)) return -1;
            if (IsInstalled) return HandOff(exe, args);
            if (args.Contains("--exit")) return 0;
            if (Legacy.Installed) return args.Contains("--tray") ? -1 : Welcome(exe, args, false, true);   // SOURDOH's old name, SARDO, is installed
            // a start-up entry from before this choice existed: start quietly as before and ask when SOURDOH is opened by hand
            if (args.Contains("--tray") && Directory.Exists(DefaultData)) return -1;
            return Welcome(exe, args, false, false);
        }

        // ---------------------------------------------------------------- the welcome window
        // update: another build is installed; the Install choice becomes Update (or Reinstall for an older copy)
        static int Welcome(string exe, string[] args, bool installOnly, bool update)
        {
            EnsureUi();
            Window w = UiRes.Parse<Window>("Setup.xaml");
            w.Icon = Themes.LogoBitmap(64, (ImageSource)Application.Current.Resources["Logo"]);
            Func<string, object> F = n => w.FindName(n);
            RadioButton optInstall = (RadioButton)F("optInstall"), optPortable = (RadioButton)F("optPortable");
            FrameworkElement pnlInstall = (FrameworkElement)F("pnlInstall"), pnlPortable = (FrameworkElement)F("pnlPortable"), choices = (FrameworkElement)F("choices"), body = (FrameworkElement)F("body");
            CheckBox chkDesktop = (CheckBox)F("chkDesktop"), chkStartup = (CheckBox)F("chkStartup"), chkExplorer = (CheckBox)F("chkExplorer");
            TextBlock txtError = (TextBlock)F("txtError"), txtNote = (TextBlock)F("txtNote");
            Button btnGo = (Button)F("btnGo"), btnCancel = (Button)F("btnCancel"), btnClose = (Button)F("btnClose");
            string dir = Path.GetDirectoryName(exe);
            ((TextBlock)F("txtInstallPath")).Text = "Installs to  " + InstallDir;
            ((TextBlock)F("txtPortablePath")).Text = dir;
            ((TextBlock)F("txtPortableNote")).Text = "Settings, history and downloaded tools go in a \"data\" folder next to SOURDOH.exe." +
                (BusyFolder(dir) ? " This folder holds other files too, so you may want to give SOURDOH a folder of its own first." : "");
            if (installOnly)
            {
                choices.Visibility = Visibility.Collapsed;
                ((TextBlock)F("txtTitle")).Text = "Install SOURDOH";
                ((TextBlock)F("txtSub")).Text = IsPortableCopy(exe) ? (File.Exists(Path.Combine(DefaultData, "settings.json")) ? "Uses the settings and history of your earlier installation." : "Your settings, queue and history come along.") : "Adds SOURDOH to the Start menu and to Apps.";
            }
            if (OtherInstanceRunning()) txtNote.Text = "SOURDOH is running. It will close and reopen.";
            bool older = false;
            bool legacy = update && !IsInstalled && Legacy.Installed;
            if (legacy)
            {
                string vo = Short(FileVer(Legacy.Exe)), vn = Short(FileVer(exe));
                ((TextBlock)F("txtTitle")).Text = "Update SARDO to SOURDOH";
                ((TextBlock)F("txtSub")).Text = "SARDO " + vo + " is installed   \u2192   this is SOURDOH " + vn;
                ((TextBlock)F("txtInstallTitle")).Text = "Update";
                ((TextBlock)F("icoInstall")).Text = "\uE895";
                ((TextBlock)F("txtInstallDesc")).Text = "SARDO is now called SOURDOH. This replaces it and brings your settings, queue, history and downloaded tools along.";
                ((TextBlock)F("txtInstallSmall")).Text = "The old SARDO folder in AppData stays as a backup";
                ((TextBlock)F("txtBadge")).Text = "New name";
                ((TextBlock)F("txtPortableDesc")).Text = "Runs this copy from its folder instead, and leaves SARDO installed.";
                chkDesktop.IsChecked = File.Exists(Legacy.DesktopLink);
                chkStartup.IsChecked = Legacy.StartupOn;
                chkExplorer.IsChecked = true;
                btnCancel.Content = "Open SARDO";
                txtNote.Text = Legacy.Running ? "SARDO will close for the update." : "";
            }
            else if (update)
            {
                Version vi = FileVer(InstallExe), vt = FileVer(exe);
                DateTime di = File.GetLastWriteTime(InstallExe), dt = File.GetLastWriteTime(exe);
                older = vi > vt || (vi == vt && di > dt);
                string vis = Short(vi), vts = Short(vt);
                if (vis == vts) { vis += " (" + di.ToString("d MMM, HH:mm") + ")"; vts += " (" + dt.ToString("d MMM, HH:mm") + ")"; }
                ((TextBlock)F("txtTitle")).Text = older ? "SOURDOH is already installed" : "Update SOURDOH";
                ((TextBlock)F("txtSub")).Text = "Installed: " + vis + "   →   this copy: " + vts;
                ((TextBlock)F("txtInstallTitle")).Text = older ? "Reinstall this version" : "Update";
                ((TextBlock)F("icoInstall")).Text = older ? "\uE777" : "\uE895";
                ((TextBlock)F("txtInstallDesc")).Text = older ? "This copy is older than the installed SOURDOH. Replacing it goes back to version " + vts + "."
                    : "Replaces the installed SOURDOH with this version. Your settings, queue and history stay.";
                ((TextBlock)F("txtInstallSmall")).Text = "Unfinished downloads continue afterwards";
                ((TextBlock)F("txtBadge")).Text = older ? "Older" : "New version";
                if (older) ((Border)F("badgeRec")).Background = (Brush)Application.Current.Resources["Warn"];
                ((TextBlock)F("txtPortableDesc")).Text = "Runs this copy from its folder instead, next to the installed one. Good for trying a version out.";
                chkDesktop.IsChecked = File.Exists(DesktopLink);
                chkStartup.IsChecked = StartupOn();
                chkExplorer.IsChecked = MenuOn();
                btnCancel.Content = "Open installed";
                txtNote.Text = OtherInstanceRunning() ? "SOURDOH will close for the update and reopen." : "";
            }
            else if (!installOnly && File.Exists(Path.Combine(DefaultData, "settings.json")))
                ((TextBlock)F("txtInstallSmall")).Text = "Keeps your settings from the earlier SOURDOH";
            else if (!installOnly && Legacy.HasData)
                ((TextBlock)F("txtInstallSmall")).Text = "Brings your settings over from SARDO";
            string goLabel = update ? (older ? "Reinstall" : "Update") : "Install";
            btnGo.Content = goLabel;
            Action sync = () =>
            {
                bool inst = optInstall.IsChecked == true;
                pnlInstall.Visibility = inst ? Visibility.Visible : Visibility.Collapsed;
                pnlPortable.Visibility = inst ? Visibility.Collapsed : Visibility.Visible;
                btnGo.Content = inst ? goLabel : "Start";
                txtError.Visibility = Visibility.Collapsed;
                Anim.Enter(inst ? pnlInstall : pnlPortable);
            };
            optInstall.Checked += (s, e) => sync();
            optPortable.Checked += (s, e) => sync();
            int result = 0;
            bool busy = false;
            btnGo.Click += (s, e) =>
            {
                if (busy) return;
                txtError.Visibility = Visibility.Collapsed;
                if (optInstall.IsChecked != true)
                {
                    string err = MakePortable(exe);
                    if (err == null && !StopRunning()) err = StillRunning;
                    if (err != null) { txtError.Text = err; txtError.Visibility = Visibility.Visible; return; }
                    result = -1; w.Close(); return;
                }
                busy = true;
                btnGo.IsEnabled = btnCancel.IsEnabled = optInstall.IsEnabled = optPortable.IsEnabled = chkDesktop.IsEnabled = chkStartup.IsEnabled = chkExplorer.IsEnabled = false;
                btnGo.Content = update ? "Updating…" : "Installing…";
                InstallOptions o = new InstallOptions { Desktop = chkDesktop.IsChecked == true, Startup = chkStartup.IsChecked == true, Explorer = chkExplorer.IsChecked == true };
                Thread t = new Thread(() =>
                {
                    string err = Install(exe, o);
                    w.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        busy = false;
                        if (err == null) try { Launch(InstallExe, args.Concat(new[] { update ? "--updated" : "--installed" }).ToArray()); result = 0; w.Close(); return; }
                            catch (Exception ex) { err = "SOURDOH is installed, but Windows couldn't start it: " + ex.Message; }
                        btnGo.IsEnabled = btnCancel.IsEnabled = optInstall.IsEnabled = optPortable.IsEnabled = chkDesktop.IsEnabled = chkStartup.IsEnabled = chkExplorer.IsEnabled = true;
                        btnGo.Content = goLabel;
                        txtError.Text = err; txtError.Visibility = Visibility.Visible;
                    }));
                }) { IsBackground = true };
                t.SetApartmentState(ApartmentState.STA);
                t.Start();
            };
            btnCancel.Click += (s, e) =>
            {
                if (busy) return;
                try { if (legacy) Launch(Legacy.Exe, args); else if (update) Launch(InstallExe, args); }
                catch (Exception ex) { txtError.Text = "Windows couldn't start it: " + ex.Message; txtError.Visibility = Visibility.Visible; return; }
                w.Close();
            };
            btnClose.Click += (s, e) => { if (!busy) w.Close(); };
            w.Closing += (s, e) => { if (busy) e.Cancel = true; };
            w.MouseLeftButtonDown += (s, e) => { try { w.DragMove(); } catch { } };
            w.Loaded += (s, e) =>
            {
                Anim.Enter(body); w.Activate();
                string auto = Environment.GetEnvironmentVariable("SOURDOH_SETUP_AUTO");   // test hook: press a choice
                if (auto == "install" || auto == "portable")
                {
                    (auto == "install" ? optInstall : optPortable).IsChecked = true;
                    btnGo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
            };
            if (Environment.GetEnvironmentVariable("SOURDOH_SETUP_SHOT_PORTABLE") != null) optPortable.IsChecked = true;
            if (Environment.GetEnvironmentVariable("SOURDOH_SETUP_SHOT") != null) { Tests.ShotWindow(w, Environment.GetEnvironmentVariable("SOURDOH_SETUP_SHOT")); return 0; }
            w.ShowDialog();
            return result;
        }

        static bool BusyFolder(string dir)
        {
            try
            {
                string d = Path.GetFullPath(dir).TrimEnd('\\');
                foreach (Environment.SpecialFolder f in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.UserProfile })
                    if (string.Equals(d, Environment.GetFolderPath(f).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return true;
                if (string.Equals(d, AppPaths.SystemDownloads().TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return true;
                return Directory.EnumerateFileSystemEntries(dir).Count(p => !Path.GetFileName(p).StartsWith("SOURDOH", StringComparison.OrdinalIgnoreCase)
                    && !new[] { "data", "extension", "portable.txt", "bin", "README.md", "assets", "src", "build.ps1" }.Contains(Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)) > 6;
            }
            catch { return false; }
        }

        // another build of SOURDOH is already installed: open it, or update it with this copy
        static int HandOff(string exe, string[] args)
        {
            bool quiet = args.Contains("--tray") || args.Any(a => a.StartsWith("sourdoh:", StringComparison.OrdinalIgnoreCase)) || args.Contains("--quick");
            if (!quiet && !FilesEqual(exe, InstallExe)) return Welcome(exe, args, false, true);
            try { Launch(InstallExe, args); return 0; }
            catch (Exception ex)
            {
                // the installed program is damaged: offer to put this copy in its place
                Log.Write("Starting " + InstallExe + ": " + ex.Message, "error");
                return args.Contains("--tray") ? 1 : Welcome(exe, args, false, true);
            }
        }

        static Version FileVer(string path)
        {
            try { return new Version(FileVersionInfo.GetVersionInfo(path).FileVersion); } catch { return new Version(0, 0); }
        }
        static string Short(Version v) { return v.Major + "." + v.Minor + "." + Math.Max(0, v.Build); }

        static bool FilesEqual(string a, string b)
        {
            try
            {
                if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
                using (SHA1 h = SHA1.Create())
                {
                    byte[] x, y;
                    using (FileStream f = File.OpenRead(a)) x = h.ComputeHash(f);
                    using (FileStream f = File.OpenRead(b)) y = h.ComputeHash(f);
                    return x.SequenceEqual(y);
                }
            }
            catch { return false; }
        }

        // ---------------------------------------------------------------- standalone
        public static string MakePortable(string exe)
        {
            string dir = Path.GetDirectoryName(exe);
            try
            {
                File.WriteAllText(Path.Combine(dir, "portable.txt"), "SOURDOH runs standalone from this folder and keeps everything in the \"data\" folder.\r\nDelete this file to use the normal data folder (%APPDATA%\\SOURDOH) instead.\r\n");
            }
            catch (Exception ex) { return "SOURDOH can't save its settings in " + dir + " (" + ex.Message.TrimEnd('.') + "). Move SOURDOH.exe to a folder of your own, or install it."; }
            string data = Path.Combine(dir, "data");
            if (!Directory.Exists(data) && File.Exists(Path.Combine(DefaultData, "settings.json"))) CopyData(DefaultData, data);
            else if (!Directory.Exists(data) && Legacy.HasData) CopyData(Legacy.Data, data);
            return null;
        }

        // settings, queue, history, the download archive and downloaded tools; paths inside them that pointed at the old data folder are
        // moved along. Files that exist already are never replaced. settings.json comes last: it marks the data as complete.
        public static void CopyData(string from, string to)
        {
            Directory.CreateDirectory(to);
            string a = from.TrimEnd('\\'), b = to.TrimEnd('\\');
            foreach (string f in Directory.GetFiles(from, "*.json").Concat(Directory.GetFiles(from, "*.txt")).Where(f => !f.EndsWith(".bad.json", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => Path.GetFileName(f).Equals("settings.json", StringComparison.OrdinalIgnoreCase)))
            {
                string dest = Path.Combine(to, Path.GetFileName(f));
                if (File.Exists(dest)) continue;
                try
                {
                    string s = File.ReadAllText(f, Encoding.UTF8);
                    if (f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) s = ReplaceIgnoreCase(s, a.Replace("\\", "\\\\"), b.Replace("\\", "\\\\"));
                    Conf.WriteAtomic(dest, s);
                }
                catch (Exception ex) { Log.Write("Copying " + f + ": " + ex.Message, "warn"); }
            }
            string bin = Path.Combine(from, "bin");
            if (!Directory.Exists(bin)) return;
            foreach (string f in Directory.GetFiles(bin, "*", SearchOption.AllDirectories))
            {
                string dest = Path.Combine(to, "bin", f.Substring(bin.Length + 1));
                try
                {
                    if (File.Exists(dest)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    File.Copy(f, dest + ".new", true); File.Move(dest + ".new", dest);
                }
                catch (Exception ex) { U.TryDelete(dest + ".new"); Log.Write("Copying " + f + ": " + ex.Message, "warn"); }
            }
        }

        static string ReplaceIgnoreCase(string s, string find, string with)
        {
            int i = s.IndexOf(find, StringComparison.OrdinalIgnoreCase);
            StringBuilder sb = new StringBuilder();
            int last = 0;
            while (i >= 0) { sb.Append(s, last, i - last).Append(with); last = i + find.Length; i = s.IndexOf(find, last, StringComparison.OrdinalIgnoreCase); }
            return sb.Append(s, last, s.Length - last).ToString();
        }

        // ---------------------------------------------------------------- install
        static int InstallCli(string[] args)
        {
            bool quiet = args.Contains("--quiet");
            // --desktop / --no-desktop, --startup / --no-startup; left out: off on a new install, unchanged on an update
            bool update = IsInstalled;
            Func<string, bool?> flag = n => args.Contains("--" + n) ? true : args.Contains("--no-" + n) ? false : update ? (bool?)null : false;
            string err = Install(ThisExe, new InstallOptions { Desktop = flag("desktop"), Startup = flag("startup"), Explorer = flag("explorer") });
            if (err != null) { if (!quiet) { EnsureUi(); Message("SOURDOH couldn't be installed", err); } return 1; }
            if (!args.Contains("--no-launch")) Launch(InstallExe, new[] { "--installed" });
            return 0;
        }

        const string StillRunning = "SOURDOH is still running and didn't close. Exit it from the tray icon, then try again.";
        static bool MenuOn() { try { return InstallExe.Equals(ShellMenu.Owner, StringComparison.OrdinalIgnoreCase); } catch { return false; } }

        // copies this exe to the install folder and registers it with Windows (all per-user). Returns an error, or null.
        public static string Install(string src, InstallOptions o)
        {
            if (!StopRunning()) return StillRunning;
            if (!Legacy.Stop()) return "SARDO is still running and didn't close. Exit it from the tray icon, then try again.";
            try { if (AppPaths.Logs != null && Environment.GetEnvironmentVariable("SOURDOH_DATA") == null) Directory.CreateDirectory(AppPaths.Logs); } catch { }
            Log.Write("Installing SOURDOH " + Short(FileVer(src)) + " from " + src + " to " + InstallDir + (Legacy.Installed ? " (replacing SARDO " + Short(FileVer(Legacy.Exe)) + ")" : ""));
            bool oldDesktop = File.Exists(Legacy.DesktopLink), oldStartup = Legacy.StartupOn;
            try
            {
                Legacy.MigrateData();
                Directory.CreateDirectory(InstallDir);
                if (!SamePath(src, InstallExe)) ReplaceExe(src, InstallExe);
                ExtractExtension(Path.Combine(InstallDir, "extension"));
                string pdata = Path.Combine(Path.GetDirectoryName(src), "data");
                if (IsPortableCopy(src) && !SamePath(pdata, DefaultData) && File.Exists(Path.Combine(pdata, "settings.json")) && !File.Exists(Path.Combine(DefaultData, "settings.json")))
                    CopyData(pdata, DefaultData);
                Shortcut(StartMenuLink, InstallExe);
                if (o.Desktop == false) U.TryDelete(DesktopLink);
                else if (o.Desktop == true || oldDesktop || File.Exists(DesktopLink)) Shortcut(DesktopLink, InstallExe);
                if (o.Startup.HasValue) SetStartup(o.Startup.Value);
                else if (oldStartup) SetStartup(true);
                else RepointStartup();
                bool menu = o.Explorer.HasValue ? o.Explorer.Value : SettingOn("ExplorerMenu");
                if (o.Explorer.HasValue) EditSettings(h => h.H("General")["ExplorerMenu"] = menu);
                ShellMenu.Apply(menu, InstallExe);
                WriteUninstallEntry();
                if (Legacy.Installed) Legacy.Remove();
                Log.Write("Installed: Start menu" + (File.Exists(DesktopLink) ? ", desktop shortcut" : "") + (StartupOn() ? ", start-up entry" : "") + (MenuOn() ? ", right-click menu" : "") + ", Apps entry");
            }
            catch (Exception ex) { Log.Write("Install: " + ex, "error"); return "Installing failed: " + ex.Message; }
            return null;
        }

        // The new exe is written beside the old one, checked, and then swapped in: a full drive or an interrupted copy never damages the
        // installed program. (Written as a new file, like any installer does, so it doesn't carry the download's "from the internet" mark.)
        internal static void ReplaceExe(string src, string dest)
        {
            string tmp = dest + ".new", old = dest + ".old";
            U.TryDelete(tmp); U.TryDelete(old);
            long need = new FileInfo(src).Length + 4 * 1048576, free = Native.FreeSpace(Path.GetDirectoryName(dest));
            if (free >= 0 && free < need) throw new IOException("there isn't enough space on drive " + Path.GetPathRoot(dest).TrimEnd('\\') + " (" + U.FormatBytes(free) + " free, " + U.FormatBytes(need) + " needed).");
            try
            {
                Retry(() => { using (FileStream i = File.OpenRead(src)) using (FileStream o = File.Create(tmp)) { i.CopyTo(o); o.Flush(true); } });
                if (!FilesEqual(src, tmp)) throw new IOException("the copy didn't match the original. Please try again.");
                Retry(() =>
                {
                    if (File.Exists(dest)) { File.SetAttributes(dest, FileAttributes.Normal); U.TryDelete(old); File.Move(dest, old); }
                    try { File.Move(tmp, dest); }
                    catch { if (!File.Exists(dest) && File.Exists(old)) File.Move(old, dest); throw; }
                });
            }
            catch { U.TryDelete(tmp); throw; }
            U.TryDelete(old);   // if it's still in use, the next start removes it
        }

        // files can be locked for a moment by the program that just closed or by antivirus
        static void Retry(Action a)
        {
            for (int i = 0; ; i++)
            {
                try { a(); return; }
                catch (IOException ex) { int hr = ex.HResult & 0xFFFF; if (i >= 40 || hr == 112 || hr == 39) throw; }   // disk full: waiting won't help
                catch (UnauthorizedAccessException) { if (i >= 12) throw; }
                Thread.Sleep(250);
            }
        }

        static bool StartupOn()
        {
            try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && U.Str(k.GetValue("SOURDOH")).IndexOf(InstallExe, StringComparison.OrdinalIgnoreCase) >= 0; }
            catch { return false; }
        }

        static void SetStartup(bool on)
        {
            EditSettings(h => { Hash g = h.H("General"); g["StartWithWindows"] = on; if (on) g["StartHidden"] = true; });
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue("SOURDOH", "\"" + InstallExe + "\" --tray");
                else if (k.GetValue("SOURDOH") != null) k.DeleteValue("SOURDOH", false);
            }
        }

        // an update from a copy that ran elsewhere: the start-up entry and sourdoh:// links follow the installed exe
        static void RepointStartup()
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                string v = U.Str(k.GetValue("SOURDOH"));
                if (v.Length > 0 && v.IndexOf(InstallExe, StringComparison.OrdinalIgnoreCase) < 0) k.SetValue("SOURDOH", "\"" + InstallExe + "\"" + (v.Contains("--tray") ? " --tray" : ""));
            }
        }

        static bool SettingOn(string name)
        {
            try { string why; Hash h = Conf.ReadJson(Path.Combine(DefaultData, "settings.json"), out why) as Hash; return h != null && h.H("General").B(name); }
            catch { return false; }
        }

        // edits settings.json of the installed copy (only while it isn't running)
        static void EditSettings(Action<Hash> edit)
        {
            string f = Path.Combine(DefaultData, "settings.json");
            try
            {
                string why;
                Hash h = Conf.ReadJson(f, out why) as Hash ?? new Hash();   // damaged: its last good copy
                edit(h);
                Conf.WriteAtomic(f, Json.Write(h));
            }
            catch (Exception ex) { Log.Write("Settings left as they are (" + ex.Message + ")", "warn"); }   // never replace a file that couldn't be read
        }

        static void WriteUninstallEntry()
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", "SOURDOH");
                k.SetValue("DisplayVersion", Short(FileVer(InstallExe)));
                k.SetValue("Publisher", "Suraj.az");
                k.SetValue("Comments", "Video downloader and media converter");
                k.SetValue("DisplayIcon", "\"" + InstallExe + "\",0");
                k.SetValue("InstallLocation", InstallDir);
                k.SetValue("UninstallString", "\"" + InstallExe + "\" --uninstall");
                k.SetValue("QuietUninstallString", "\"" + InstallExe + "\" --uninstall --quiet");
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                k.SetValue("EstimatedSize", (int)(new FileInfo(InstallExe).Length / 1024) + 80, RegistryValueKind.DWord);
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        // a missing shortcut is no reason to fail the installation
        static void Shortcut(string lnk, string target)
        {
            object link = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(lnk));
                link = new ShellLinkRCW();
                IShellLinkW l = (IShellLinkW)link;
                l.SetPath(target);
                l.SetWorkingDirectory(Path.GetDirectoryName(target));
                l.SetDescription("Download video and audio, convert media");
                l.SetIconLocation(target, 0);
                ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(lnk, true);
            }
            catch (Exception ex) { Log.Write("Shortcut " + lnk + ": " + ex.Message, "warn"); }
            finally { if (link != null) Marshal.FinalReleaseComObject(link); }
        }

        // ---------------------------------------------------------------- the browser extension, embedded in the exe
        // Writes it to dir (refreshing it when this build carries a different version). Returns dir, or null if this build has none.
        public static string ExtractExtension(string dir)
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                string[] names = asm.GetManifestResourceNames().Where(n => n.StartsWith("ext/", StringComparison.Ordinal)).OrderBy(n => n, StringComparer.Ordinal).ToArray();
                if (names.Length == 0) return null;
                Dictionary<string, byte[]> files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
                StringBuilder all = new StringBuilder();
                foreach (string n in names)
                {
                    using (Stream s = asm.GetManifestResourceStream(n))
                    using (MemoryStream m = new MemoryStream()) { s.CopyTo(m); files[n.Substring(4).Replace('/', '\\')] = m.ToArray(); }
                }
                string stamp;
                using (SHA1 h = SHA1.Create())
                {
                    foreach (var kv in files) { byte[] k = Encoding.UTF8.GetBytes(kv.Key); h.TransformBlock(k, 0, k.Length, null, 0); h.TransformBlock(kv.Value, 0, kv.Value.Length, null, 0); }
                    h.TransformFinalBlock(new byte[0], 0, 0);
                    stamp = BitConverter.ToString(h.Hash).Replace("-", "");
                }
                string stampFile = Path.Combine(dir, ".sourdoh-build");
                if (File.Exists(Path.Combine(dir, "manifest.json")) && File.Exists(stampFile) && File.ReadAllText(stampFile).Trim() == stamp) return dir;
                Directory.CreateDirectory(dir);
                foreach (var kv in files)
                {
                    string p = Path.Combine(dir, kv.Key);
                    Directory.CreateDirectory(Path.GetDirectoryName(p));
                    File.WriteAllBytes(p, kv.Value);
                }
                // drop files an older version had; the folder itself stays, the browser loads the extension from it
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    string rel = f.Substring(dir.TrimEnd('\\').Length + 1);
                    if (!files.ContainsKey(rel) && !rel.Equals(".sourdoh-build", StringComparison.OrdinalIgnoreCase)) U.TryDelete(f);
                }
                File.WriteAllText(stampFile, stamp);
                return dir;
            }
            catch (Exception ex) { Log.Write("Extension files: " + ex.Message, "warn"); return File.Exists(Path.Combine(dir, "manifest.json")) ? dir : null; }
        }

        // ---------------------------------------------------------------- uninstall
        public static int Uninstall(bool quiet, bool removeData)
        {
            if (!quiet)
            {
                EnsureUi();
                bool rm;
                string ans = Ask("Uninstall SOURDOH?", "Removes SOURDOH, its shortcuts and its entries in Windows. Files you downloaded stay where they are.",
                    new[] { "Uninstall", "Cancel" }, "Also delete settings, history and downloaded tools", false, out rm);
                if (ans != "Uninstall") return 1;
                removeData = rm;
            }
            if (!StopRunning()) { if (!quiet) Message("SOURDOH is still running", "Exit it from the tray icon, then uninstall again."); return 2; }
            try { Directory.SetCurrentDirectory(Path.GetTempPath()); } catch { }   // the shortcut starts us in the folder that has to go
            Log.Write("Uninstalling SOURDOH from " + InstallDir + (removeData ? ", with its data" : ""));
            RemoveIntegration();
            if (removeData)
            {
                AppPaths.Logs = null;   // the log lives in the folder that goes
                // the app that just closed can still hold a file for a moment
                for (int i = 0; i < 20 && Directory.Exists(DefaultData); i++) { try { Directory.Delete(DefaultData, true); } catch { Thread.Sleep(250); } }
            }
            U.TryDeleteDir(Path.Combine(Path.GetTempPath(), AppPaths.AppName + (Sandbox != null ? "-" + U.Sha1Hex(Sandbox, 6) : "")));
            bool left = !RemoveProgram();
            if (!quiet) Message("SOURDOH is uninstalled", (left ? "Some files in " + InstallDir + " were in use. You can delete that folder.\n\n" : "") +
                "If you added the browser extension, remove it on the extensions page too (chrome://extensions)." +
                (removeData ? "" : "\n\nYour settings stay in " + DefaultData + ", in case you install SOURDOH again."));
            return left ? 3 : 0;
        }

        // Deletes the install folder, even though this process may be running from it: Windows lets a running exe be moved, so it goes to the
        // temp folder first and a hidden cmd deletes it there once this process has ended. A new installation right after isn't disturbed.
        static bool RemoveProgram()
        {
            if (!Directory.Exists(InstallDir)) return true;
            if (IsInstalledCopy(ThisExe) && File.Exists(ThisExe))
            {
                string gone = Path.Combine(Path.GetTempPath(), "SOURDOH-removed-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp");
                try
                {
                    File.Move(ThisExe, gone);
                    if (File.Exists(InstallExe)) { U.TryDelete(gone); throw new IOException("the temp folder is on another drive"); }
                    DeleteAfterExit(gone, false);
                }
                catch (Exception ex) { Log.Write("Moving the program out of the way: " + ex.Message, "warn"); DeleteAfterExit(InstallDir, true); return true; }
            }
            for (int i = 0; i < 12 && Directory.Exists(InstallDir); i++) { try { Directory.Delete(InstallDir, true); } catch { Thread.Sleep(250); } }
            return !Directory.Exists(InstallDir);
        }

        static void RemoveIntegration()
        {
            U.TryDelete(StartMenuLink);
            U.TryDelete(DesktopLink);
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                    if (k != null && U.Str(k.GetValue("SOURDOH")).IndexOf(InstallExe, StringComparison.OrdinalIgnoreCase) >= 0) k.DeleteValue("SOURDOH", false);
            }
            catch { }
            try
            {
                string cmd = "";
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(ProtocolKey + @"\shell\open\command")) if (k != null) cmd = U.Str(k.GetValue(""));
                if (cmd.IndexOf(InstallExe, StringComparison.OrdinalIgnoreCase) >= 0) Registry.CurrentUser.DeleteSubKeyTree(ProtocolKey, false);
            }
            catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
            if (MenuOn()) ShellMenu.Remove();
            try { Registry.CurrentUser.DeleteSubKeyTree(ClassesBase + @"\AppUserModelId\" + Toasts.AumidFor(false), false); } catch { }
        }

        // tries once a second, for up to two minutes, until the file or folder is gone
        internal static void DeleteAfterExit(string path, bool dir)
        {
            string del = dir ? "rd /s /q \"%SOURDOH_GONE%\"" : "del /f /q \"%SOURDOH_GONE%\"";
            ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/d /c for /l %i in (1,1,120) do @(ping -n 2 127.0.0.1 >nul & " + del + " 2>nul & if not exist \"%SOURDOH_GONE%\" exit)")
            { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Path.GetTempPath() };
            psi.EnvironmentVariables["SOURDOH_GONE"] = path.TrimEnd('\\');
            using (Process.Start(psi)) { }
        }

        // ---------------------------------------------------------------- other running copies
        public static bool OtherInstanceRunning()
        {
            Mutex m;
            if (Mutex.TryOpenExisting(Ipc.MutexName, out m)) { m.Dispose(); return true; }
            return false;
        }

        // asks a running SOURDOH to exit (downloads pause and continue next time) and waits until it has. An installed copy that hangs is
        // ended: its downloads are resumable and its settings are saved as they change.
        public static bool StopRunning()
        {
            for (int round = 0; round < 2; round++)
            {
                if (!OtherInstanceRunning()) return true;
                if (round == 0) Ipc.Send(new[] { "--exit" }); else if (!EndInstalled()) return false;
                for (int i = 0; i < 75; i++)
                {
                    if (!OtherInstanceRunning()) { Thread.Sleep(400); return true; }
                    Thread.Sleep(200);
                }
            }
            return false;
        }

        // ends processes that run the installed exe (in this session), never anything else
        static bool EndInstalled()
        {
            bool any = false;
            int me = Process.GetCurrentProcess().Id, session = Process.GetCurrentProcess().SessionId;
            foreach (Process p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(InstallExe)))
            {
                using (p)
                {
                    try
                    {
                        if (p.Id == me || p.SessionId != session || !SamePath(p.MainModule.FileName, InstallExe)) continue;
                        Log.Write("SOURDOH doesn't answer; ending process " + p.Id, "warn");
                        p.Kill(); any = true;
                    }
                    catch (Exception ex) { Log.Write("Ending SOURDOH: " + ex.Message, "warn"); }
                }
            }
            return any;
        }

        public static void Launch(string exe, string[] args)
        {
            ProcessStartInfo psi = new ProcessStartInfo(exe, U.ArgString(args)) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) };
            using (Process.Start(psi)) { }
        }

        // ---------------------------------------------------------------- small themed dialogs (before the main window exists)
        static void EnsureUi()
        {
            if (AppCore.App != null && Application.Current != null && Application.Current.Resources.Contains("Logo")) return;
            AppCore.EnsureApp();
            if (File.Exists(Path.Combine(DefaultData, "settings.json")) && AppPaths.SettingsFile == null)
            {
                // borrow the look from existing settings, if any
                try { Hash f = Json.Parse(File.ReadAllText(Path.Combine(DefaultData, "settings.json"), Encoding.UTF8)) as Hash; if (f != null && f.ContainsKey("UI")) Conf.S["UI"] = MergeUi(Conf.S.H("UI"), f.H("UI")); } catch { }
            }
            UiRes.Load(AppCore.App);
            Themes.Apply();
        }

        static Hash MergeUi(Hash d, Hash f)
        {
            foreach (var kv in f) if (d.ContainsKey(kv.Key)) d[kv.Key] = kv.Value;
            return d;
        }

        // careful: Enter doesn't press the first button (questions that pop up while somebody is typing)
        public static string Ask(string title, string text, string[] buttons, string check, bool checkDefault, out bool isChecked, Window owner = null, bool careful = false)
        {
            Window d = UiRes.Parse<Window>("Dialog.xaml");
            if (owner != null && owner.IsVisible) { d.Owner = owner; d.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
            else { d.ShowInTaskbar = true; d.WindowStartupLocation = WindowStartupLocation.CenterScreen; }
            d.Icon = Themes.LogoBitmap(64, (ImageSource)Application.Current.Resources["Logo"]);
            ((TextBlock)d.FindName("dlgTitle")).Text = title;
            ((TextBlock)d.FindName("dlgText")).Text = text;
            StackPanel bp = (StackPanel)d.FindName("dlgButtons");
            CheckBox cb = null;
            if (check != null)
            {
                cb = new CheckBox { Content = check, IsChecked = checkDefault, Margin = new Thickness(0, 16, 0, 0) };
                StackPanel parent = (StackPanel)bp.Parent;
                parent.Children.Insert(parent.Children.IndexOf(bp), cb);
            }
            string result = null;
            for (int i = 0; i < buttons.Length; i++)
            {
                string label = buttons[i];
                Button b = new Button { Content = label, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(16, 7, 16, 7), MinWidth = 84 };
                if (i == 0) { b.Style = (Style)Application.Current.Resources["Primary"]; b.IsDefault = !careful; }
                if (i == buttons.Length - 1 && buttons.Length > 1) b.IsCancel = true;
                b.Click += (s, e) => { result = label; d.Close(); };
                bp.Children.Add(b);
            }
            d.MouseLeftButtonDown += (s, e) => { try { d.DragMove(); } catch { } };
            d.KeyDown += (s, e) => { if (e.Key == Key.Escape) d.Close(); };
            d.Loaded += (s, e) => d.Activate();
            d.ShowDialog();
            isChecked = cb != null && cb.IsChecked == true;
            return result;
        }

        static void Message(string title, string text) { bool x; Ask(title, text, new[] { "OK" }, null, false, out x); }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLinkRCW { }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW
    {
        void GetPath(IntPtr file, int max, IntPtr findData, uint flags);
        void GetIDList(out IntPtr pidl);
        void SetIDList(IntPtr pidl);
        void GetDescription(IntPtr name, int max);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory(IntPtr dir, int max);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments(IntPtr args, int max);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int cmd);
        void SetShowCmd(int cmd);
        void GetIconLocation(IntPtr path, int max, out int icon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int icon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
