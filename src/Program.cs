using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

[assembly: AssemblyTitle("SOURDOH")]
[assembly: AssemblyProduct("SOURDOH")]
[assembly: AssemblyCompany("Suraj.az")]
[assembly: AssemblyCopyright("SOURDOH by Suraj.az")]
[assembly: AssemblyDescription("SOURDOH - video downloader and media converter (yt-dlp + FFmpeg front-end)")]
[assembly: AssemblyVersion("1.0.2.0")]
[assembly: AssemblyFileVersion("1.0.2.0")]
// csc doesn't write this by itself, and without it .NET treats the program like one from 2010: TLS 1.0, no long paths, no per-monitor scaling
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace SOURDOH
{
    public static class Program
    {
        static Mutex _mutex;

        [STAThread]
        public static int Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Crash.Fatal(e.ExceptionObject as Exception);
            try { return Start(args); }
            catch (Exception ex) { Crash.Fatal(ex); return 1; }
        }

        static int Start(string[] args)
        {
            if (args.Length > 0 && args[0] == "--make-icon") return Tests.MakeIcons(args);   // build step: touches nothing in AppData
            args = args.Select(FullPath).ToArray();
            int setup = Setup.Startup(args);   // installing, updating and uninstalling end here
            if (setup >= 0) return setup;
            args = args.Where(a => a != "--setup").ToArray();
            AppPaths.Init();
            if (args.Length > 0 && args[0] == "--selftest") return Tests.SelfTest(args);
            if (args.Length > 0 && args[0] == "--screenshot") return Tests.Screenshots(args);
            bool createdNew;
            _mutex = new Mutex(true, Ipc.MutexName, out createdNew);
            if (!createdNew)
            {
                // hand over to the running copy; several files opened from Explorer at once start several of us, so keep trying
                // while the first one is still starting, and take over if it goes away
                DateTime until = DateTime.UtcNow.AddSeconds(25);
                while (true)
                {
                    if (Ipc.Send(args.Length == 0 ? new[] { "--show" } : args)) return 0;
                    bool mine;
                    try { mine = _mutex.WaitOne(300); } catch (AbandonedMutexException) { mine = true; }
                    if (mine) break;
                    if (DateTime.UtcNow < until) continue;
                    // it runs but doesn't answer. Never start a second copy beside it: both would write the same settings and queue
                    if (args.Contains("--tray") || args.Contains("--exit")) return 1;
                    if (!Native.Say("SOURDOH", "SOURDOH is already running but doesn't respond.\n\nClose it and start again? Downloads continue where they stopped.", true, false)) return 1;
                    EndOthers();
                    until = DateTime.UtcNow.AddSeconds(10);
                }
            }
            if (args.Contains("--exit")) return 0;   // nothing was running
            AppCore.Run(args);
            GC.KeepAlive(_mutex);
            return 0;
        }

        // files are handed to a copy that runs in another folder
        static string FullPath(string a)
        {
            try { return a.Length > 0 && a[0] != '-' && a.IndexOf("://", StringComparison.Ordinal) < 0 && (File.Exists(a) || Directory.Exists(a)) ? Path.GetFullPath(a) : a; }
            catch { return a; }
        }

        // other processes of this very exe, after the user said so
        static void EndOthers()
        {
            Process me = Process.GetCurrentProcess();
            foreach (Process p in Process.GetProcessesByName(me.ProcessName))
                using (p) { try { if (p.Id != me.Id && p.SessionId == me.SessionId && string.Equals(p.MainModule.FileName, AppPaths.Exe, StringComparison.OrdinalIgnoreCase)) p.Kill(); } catch { } }
        }
    }

    // An error nobody caught: write it down, say so, offer to start again. SOURDOH never just disappears.
    public static class Crash
    {
        static int _busy;

        public static string Save(Exception ex)
        {
            string text = "SOURDOH " + AppPaths.Version + "  ·  " + DateTime.Now.ToString("s") + "  ·  " + Environment.OSVersion.VersionString + (Environment.Is64BitProcess ? "  ·  64-bit" : "") + "\r\n\r\n" + ex;
            foreach (string dir in new[] { AppPaths.Logs, Path.GetTempPath() })
            {
                if (dir == null) continue;
                try
                {
                    Directory.CreateDirectory(dir);
                    string f = Path.Combine(dir, "crash-" + DateTime.Now.ToString("yyyy-MM-dd-HHmmss") + ".txt");
                    File.WriteAllText(f, text);
                    return f;
                }
                catch { }
            }
            return null;
        }

        public static void Fatal(Exception ex)
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) { Thread.Sleep(Timeout.Infinite); return; }   // a second one while the first is on screen
            if (ex == null) ex = new Exception("Unknown error");
            Log.Write("Crash: " + ex, "error");
            string file = Save(ex);
            string msg = "SOURDOH ran into a problem and has to close.\n\n" + ex.Message + (file != null ? "\n\nDetails: " + file : "") + "\n\nStart SOURDOH again? Unfinished downloads can continue.";
            bool again = false;
            try { again = Native.Say("SOURDOH", msg, true, true); } catch { }
            if (again) { try { using (Process.Start(Setup.ThisExe)) { } } catch { } }
            Environment.Exit(1);   // its downloads and conversions end with it (job objects)
        }
    }

    public static class AppCore
    {
        public static Application App;
        public static MainUi Main;
        static HwndSource _helper;
        static TrayIcon _tray;
        static bool _exiting;
        static uint _taskbarCreated;
        static string _balloonAction, _balloonArg;
        static string _lastClip; static DateTime _selfCopyUntil = DateTime.MinValue;
        static bool _started, _onBattery;
        static readonly List<DateTime> _uiErrors = new List<DateTime>();
        static readonly NoticeGroup _dlGroup = new NoticeGroup("download"), _cvGroup = new NoticeGroup("conversion");
        static DispatcherTimer _groupTimer;
        static readonly Dictionary<int, string> _globalIds = new Dictionary<int, string>();
        public static readonly List<string> GlobalHotkeyErrors = new List<string>();

        public static bool Exiting { get { return _exiting; } }
        public static IntPtr HelperHwnd { get { return _helper == null ? IntPtr.Zero : _helper.Handle; } }

        public static Application EnsureApp()
        {
            if (App == null)
            {
                App = Application.Current ?? new Application();
                App.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                UiThread.D = App.Dispatcher;
            }
            return App;
        }

        public static void Run(string[] args)
        {
            EnsureApp();
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(App.Dispatcher));
            App.DispatcherUnhandledException += (s, e) => { e.Handled = true; OnUiError(e.Exception); };
            App.SessionEnding += (s, e) => { Log.Write("Windows is " + (e.ReasonSessionEnding == ReasonSessionEnding.Logoff ? "signing out" : "shutting down")); Exit(true); };

            Conf.Load();
            Conf.Trouble += m => UiThread.Post(() => Tell(m));
            Log.Write("SOURDOH " + AppPaths.Version + " starting (data: " + AppPaths.Data + ")");
            int keep = Conf.S.H("Advanced").I("KeepLogs", 30);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Log.Cleanup(keep);
                ThumbCache.Cleanup();
                if (AppPaths.Installed) U.TryDelete(Setup.InstallExe + ".old");   // left by an update while it was still in use
            });
            BrowserLogin.Cleanup();
            UiRes.Load(App);
            Themes.Apply();
            Tools.Locate();
            Tools.LoadVersionsAsync();
            History.Load();
            Downloads.Init();
            Converter.Init();
            Converter.Load(Conf.S.H("General").B("ResumeOnStart"));
            CreateHelper();
            Bridge.AskTrust = AskTrustExtension;
            Bridge.HoldReason = () => Downloads.HoldReason;
            Bridge.FindKnown = History.FindUrl;
            Bridge.Start();
            Ipc.StartServer(OnHandedOver);
            ApplyIntegration();
            RegisterGlobalHotkeys();
            ApplyClipboardWatch();
            Updates.Changed += () => { if (Main != null) Main.UpdateAboutPage(); };
            Downloads.Finished += OnDownloadFinished;
            Downloads.Changed += UpdateTray;
            Downloads.Changed += UpdateAwake;
            Converter.Changed += UpdateAwake;
            Converter.Finished += OnConvertFinished;
            _onBattery = Native.OnBattery();
            SystemEvents.PowerModeChanged += (s, e) => UiThread.Post(() => OnPower(e.Mode));
            bool hidden = args.Contains("--tray");
            App.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!hidden) ShowMain(null);
                if (Main != null && args.Contains("--installed")) Main.Toast("SOURDOH is installed. Find it in the Start menu, or uninstall it in Settings › About.", 6000);
                if (Main != null && args.Contains("--updated")) Main.Toast("SOURDOH is updated to version " + AppPaths.Version, 5000);
                _started = true;
                HandleArgs(args.Where(a => a != "--tray").ToArray());
                if (Conf.Problem != null) Tell(Conf.Problem);
                Downloads.Pump();
                Updates.Started();
                AutoUpdateCheck();
                // SOURDOH can stay in the tray for weeks, and an old yt-dlp is the main reason downloads fail: look every hour whether today's check is done
                DispatcherTimer daily = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
                daily.Tick += (s, e) => { if (!_exiting) AutoUpdateCheck(); };
                daily.Start();
                if (hidden) Native.TrimMemory();
            }), DispatcherPriority.Background);
            App.Run();
        }

        // an error in the window or in a task on the UI thread: SOURDOH carries on, unless it can't even start or errors keep coming
        static void OnUiError(Exception ex)
        {
            Log.Write("UI error: " + ex, "error");
            if (_exiting) return;
            DateTime now = DateTime.UtcNow;
            _uiErrors.RemoveAll(t => (now - t).TotalSeconds > 10);
            _uiErrors.Add(now);
            if (!_started || _uiErrors.Count > 25) { Crash.Fatal(ex); return; }
            if (_uiErrors.Count > 1) return;
            string file = Crash.Save(ex);
            if (Main != null && Main.W.IsVisible) Main.Toast("Something went wrong: " + ex.Message, 6000);
            else Native.Say("SOURDOH", "Something went wrong:\n\n" + ex.Message + (file != null ? "\n\nDetails: " + file : ""), false, true);
        }

        // a message about SOURDOH itself: in the window, or as a notification while it's hidden
        static void Tell(string msg)
        {
            if (_exiting) return;
            if (Main != null && Main.W.IsVisible) Main.Toast(msg, 9000); else Notify("SOURDOH", msg, true, null, null, false);
        }

        // Windows counts only mouse and keyboard as use: without this, a long night of downloads or a big conversion stops when the PC goes to sleep
        static bool _awake;
        internal static bool WantAwake { get { return !_exiting && Conf.S.H("General").B("KeepAwake") && (Downloads.Count("running") > 0 || Converter.Items.Any(i => i.Status == "running" && !i.Suspended)); } }
        internal static void UpdateAwake()
        {
            bool want = WantAwake;
            if (want == _awake) return;
            _awake = want;
            Native.KeepAwake(want);   // counts for the thread it's called on: always this one
        }

        static void OnPower(PowerModes mode)
        {
            if (_exiting) return;
            if (mode == PowerModes.Resume) { Downloads.Pump(); UpdateTray(); }
            bool bat = Native.OnBattery();
            if (bat == _onBattery) return;   // Windows also reports every change of the charge
            _onBattery = bat;
            Downloads.Recheck(); UpdateTray();   // with "Pause downloads on battery" they wait, and only those go on that ran before
        }

        // ---------------------------------------------------------------- window
        public static void ShowMain(string page)
        {
            if (Main == null) Main = new MainUi();
            Main.ShowAndActivate();
            Native.BringOnScreen(new WindowInteropHelper(Main.W).Handle);
            if (!string.IsNullOrEmpty(page)) Main.GoTo(page);
        }

        // rebuilds the window (after a change that needs fresh styles, e.g. animation level)
        public static void ReloadMain(string page)
        {
            MainUi old = Main;
            bool wasVisible = old != null && old.W.IsVisible;
            if (old != null) { old.SaveWindowState(); Main = null; old.ForceClose(); }
            UiRes.Load(App);
            Themes.Apply();
            if (wasVisible || old == null) ShowMain(page);
        }

        public static void ToggleMain()
        {
            if (Main != null && Main.IsVisibleAndActive) Main.HideToTray();
            else ShowMain(null);
        }

        // called by MainUi when its window has closed (memory-release mode)
        public static void MainClosed()
        {
            Main = null;
            Application a = Application.Current;
            if (a == null || _exiting) return;
            a.Dispatcher.BeginInvoke(new Action(() => { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); Native.TrimMemory(); }), DispatcherPriority.ApplicationIdle);
        }

        public static void OpenUrl(string url)
        {
            ShowMain("download");
            if (!string.IsNullOrWhiteSpace(url)) Main.OpenUrl(url);
        }

        public static DlJob QuickDownload(string url, string presetId, bool announce, string titleHint = null)
        {
            Preset p = Presets.Get(string.IsNullOrEmpty(presetId) ? Conf.S.H("Download").S("DefaultPreset") : presetId) ?? Presets.Get("mp4");
            DlJob j = Downloads.Add(url, p.Options, p.Name, null, null, null, true);
            if (j == null) return null;
            if (!string.IsNullOrEmpty(titleHint) && j.Title.Length == 0) j.Title = titleHint;
            if (announce) Notify("Added to SOURDOH", (j.Title.Length > 0 ? j.Title : url) + "\n" + p.Name, false, "queue", null, true);
            return j;
        }

        // ---------------------------------------------------------------- arguments (command line, second instance, sourdoh:// links)
        static readonly List<string[]> _handed = new List<string[]>();

        // opening 50 files in Explorer starts 50 copies that all hand over at once: take them together
        static void OnHandedOver(string[] args)
        {
            _handed.Add(args);
            if (_handed.Count == 1) App.Dispatcher.BeginInvoke(new Action(() =>
            {
                List<string[]> all = _handed.ToList(); _handed.Clear();
                List<string> files = new List<string>();
                foreach (string[] a in all) HandleArgs(a, files);
                OpenFiles(files);
            }), DispatcherPriority.ApplicationIdle);
        }

        public static void HandleArgs(string[] args)
        {
            List<string> files = new List<string>();
            HandleArgs(args, files);
            OpenFiles(files);
        }

        static void HandleArgs(string[] args, List<string> files)
        {
            bool quick = args.Contains("--quick");
            foreach (string a0 in args)
            {
                if (_exiting) return;
                string a = (a0 ?? "").Trim();
                if (a.Length == 0 || a == "--quick") continue;
                if (a == "--show") { ShowMain(null); continue; }
                if (a == "--exit") { Exit(true); return; }
                if (a.StartsWith("sourdoh:", StringComparison.OrdinalIgnoreCase)) { HandleProtocol(a); continue; }
                if (a.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || a.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    if (quick) QuickDownload(a, null, true); else OpenUrl(a);
                    continue;
                }
                if (File.Exists(a)) files.Add(Path.GetFullPath(a));
                else if (Directory.Exists(a)) files.Add(Path.GetFullPath(a));   // searched in the background, see AddConvertPaths
            }
        }

        static void OpenFiles(List<string> files)
        {
            if (files.Count == 0 || _exiting) return;
            ShowMain("convert");
            Main.AddConvertPaths(files);
        }

        static void HandleProtocol(string uri)
        {
            try
            {
                Uri u = new Uri(uri);
                string action = (u.Host.Length > 0 ? u.Host : u.AbsolutePath.Trim('/')).ToLowerInvariant();
                Dictionary<string, string> q = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string kv in u.Query.TrimStart('?').Split('&'))
                {
                    int i = kv.IndexOf('='); if (i <= 0) continue;
                    q[Uri.UnescapeDataString(kv.Substring(0, i))] = Uri.UnescapeDataString(kv.Substring(i + 1).Replace('+', ' '));
                }
                string url; q.TryGetValue("url", out url);
                bool okUrl = url != null && (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
                string preset; q.TryGetValue("preset", out preset);
                if (action == "toast") { string t, a; q.TryGetValue("t", out t); q.TryGetValue("a", out a); Toasts.Handle(t, a); return; }
                if (action == "download" && okUrl) QuickDownload(url, preset, true);
                else if (action == "open" && okUrl) OpenUrl(url);
                else ShowMain(null);
            }
            catch (Exception ex) { Log.Write("Bad sourdoh link '" + uri + "': " + ex.Message, "warn"); ShowMain(null); }
        }

        // ---------------------------------------------------------------- helper window: tray, hotkeys, clipboard
        static void CreateHelper()
        {
            HwndSourceParameters p = new HwndSourceParameters("SOURDOHHelper") { Width = 0, Height = 0, WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x80 };
            _helper = new HwndSource(p);
            _helper.AddHook(HelperProc);
            _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
            try { N.ChangeWindowMessageFilterEx(_helper.Handle, _taskbarCreated, 1, IntPtr.Zero); } catch { }   // also when SOURDOH runs as administrator
            _tray = new TrayIcon(_helper.Handle, Native.SmallAppIcon());
            _tray.LeftClick += () => { if (Conf.S.H("General").B("SingleClickTray")) ShowMain(null); };
            _tray.DoubleClick += () => ShowMain(null);
            _tray.RightClick += TrayMenu;
            _tray.BalloonClick += OnBalloonClick;
            _tray.Show();
            if (_tray.Added) return;
            // right after signing in, Explorer may not be ready for icons yet
            int tries = 0;
            DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            t.Tick += (s, e) => { if (!_tray.Added && !_exiting) _tray.Show(); if (_tray.Added || _exiting || ++tries >= 20) t.Stop(); };
            t.Start();
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern uint RegisterWindowMessage(string s);

        static IntPtr HelperProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (_tray != null && _tray.Handle(msg, l)) { handled = true; return IntPtr.Zero; }
            if (msg == 0x0312) { string act; if (_globalIds.TryGetValue(w.ToInt32(), out act)) RunGlobal(act); handled = true; return IntPtr.Zero; }
            if (msg == 0x031D) { OnClipboard(); return IntPtr.Zero; }
            if (_taskbarCreated != 0 && msg == (int)_taskbarCreated && _tray != null) { _tray.Readd(); return IntPtr.Zero; }
            if (msg == 0x001A && Conf.S.H("UI").S("Mode") == "system")
            {
                string area = l == IntPtr.Zero ? "" : System.Runtime.InteropServices.Marshal.PtrToStringUni(l);
                if (area == "ImmersiveColorSet") App.Dispatcher.BeginInvoke(new Action(ApplyTheme));
            }
            return IntPtr.Zero;
        }

        public static void ApplyTheme()
        {
            Themes.Apply();
            if (Main != null) Main.OnThemeChanged();
        }

        static void TrayMenu()
        {
            bool paused = Downloads.QueuePaused;
            List<string> items = new List<string> { "Show SOURDOH", "Download link from clipboard", "Open link from clipboard…", "-",
                paused ? "Resume downloads" : "Pause all downloads", "Open download folder", "-", "Settings", "Exit SOURDOH" };
            int pick = TrayIcon.PopupMenu(_helper.Handle, items);
            switch (pick)
            {
                case 1: ShowMain(null); break;
                case 2: RunGlobal("clip.download"); break;
                case 3: RunGlobal("clip.open"); break;
                case 5: MainUi.TogglePauseAll(); break;
                case 6: Shell.Open(Conf.S.H("Download").S("Folder")); break;
                case 8: ShowMain("settings"); break;
                case 9: Exit(false); break;
            }
        }

        static void UpdateTray()
        {
            if (_tray == null) return;
            double p; string s = Downloads.Summary(out p);
            int conv = Converter.Running;
            string tip = "SOURDOH";
            if (s.Length > 0) tip += " — " + s + (p >= 0 ? " (" + U.F(p, "0") + "%)" : "");
            if (conv > 0) tip += (s.Length > 0 ? ", " : " — ") + "converting " + conv;
            _tray.SetTip(tip);
        }

        public static void Notify(string title, string text, bool warn, string action, string arg, bool onlyWhenHidden)
        {
            Notify(title, text, warn, action, arg, onlyWhenHidden, null, null);
        }

        // a Windows notification with buttons (tray balloon where those aren't available)
        public static void Notify(string title, string text, bool warn, string action, string arg, bool onlyWhenHidden, string image, ToastButton[] buttons, string tag = null)
        {
            string mode = Conf.S.H("General").S("Notify");
            bool hidden = Main == null || !Main.IsVisibleAndActive;
            if (mode == "never" && !warn) return;
            if ((mode == "hidden" || onlyWhenHidden) && !hidden) { if (Main != null) Main.Toast(title + ": " + text.Split('\n')[0]); return; }
            string a0 = action, g0 = arg;
            if (Toasts.Show(title, text, image, () => RunNotifyAction(a0, g0), buttons ?? DefaultButtons(action, arg), tag)) return;
            _balloonAction = action; _balloonArg = arg;
            if (_tray != null) _tray.Balloon(title, text, warn);
        }

        static ToastButton[] DefaultButtons(string action, string arg)
        {
            if (action == "reveal" && !string.IsNullOrEmpty(arg) && File.Exists(arg))
                return new[] { new ToastButton("Open", () => Shell.Open(arg)), new ToastButton("Show in folder", () => Shell.Reveal(arg)) };
            if (action == "clip" && !string.IsNullOrEmpty(arg))
                return new[] { new ToastButton("Download", () => QuickDownload(arg, null, false)), new ToastButton("Open in SOURDOH", () => OpenUrl(arg)) };
            return null;
        }

        static void RunNotifyAction(string action, string arg)
        {
            if (action == "reveal" && !string.IsNullOrEmpty(arg)) Shell.Reveal(arg);
            else if (action == "clip" && !string.IsNullOrEmpty(arg)) QuickDownload(arg, null, false);
            else if (action == "queue") ShowMain("queue");
            else if (action == "convert") ShowMain("convert");
            else if (action == "about" || action == "changelog") { ShowMain("settings"); Main.OpenSettingsPage(action); }
            else ShowMain(null);
        }

        static void OnBalloonClick() { RunNotifyAction(_balloonAction, _balloonArg); }

        // when the last task ends and no window is open, hand the memory back to Windows
        static void TrimIfIdle()
        {
            if (Main != null || Downloads.Count("running") > 0 || Downloads.Count("queued") > 0 || Converter.Running > 0) return;
            Application a = Application.Current;
            if (a == null) return;
            a.Dispatcher.BeginInvoke(new Action(() => { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); Native.TrimMemory(); }), DispatcherPriority.ApplicationIdle);
        }

        // a few results are announced one by one; when a batch is under way they are held and summed up at its end (or every 10 minutes)
        static bool Hold(NoticeGroup g, bool ok, string title, string folder, int busy)
        {
            if (ok && Conf.S.H("General").S("Notify") == "never") return true;   // nothing to say at all
            if (!g.Hold(ok, title, folder, busy)) return false;
            if (_groupTimer == null) { _groupTimer = new DispatcherTimer(); _groupTimer.Tick += (s, e) => { _groupTimer.Stop(); FlushGroup(_dlGroup, "queue"); FlushGroup(_cvGroup, "convert"); }; }
            if (busy == 0) { _groupTimer.Stop(); _groupTimer.Interval = TimeSpan.FromSeconds(1); _groupTimer.Start(); }
            else if (!_groupTimer.IsEnabled) { _groupTimer.Interval = TimeSpan.FromMinutes(10); _groupTimer.Start(); }
            return true;
        }

        static void FlushGroup(NoticeGroup g, string page)
        {
            string text, folder; int failed;
            string title = g.Take(out text, out failed, out folder);
            if (title == null) return;
            List<ToastButton> b = new List<ToastButton>();
            if (folder != null) b.Add(new ToastButton("Open folder", () => Shell.Open(folder)));
            b.Add(new ToastButton(page == "queue" ? "Open the queue" : "Open the converter", () => ShowMain(page)));
            Notify(title, text, failed > 0, page, null, false, null, b.ToArray(), "summary-" + page);
        }

        static void OnDownloadFinished(DlJob j)
        {
            TrimIfIdle();
            UpdateTray();
            bool failed = j.Status == "failed";
            if (failed && !Conf.S.H("General").B("NotifyFailures")) return;
            if (!failed && j.Status != "done") return;
            if (Hold(_dlGroup, !failed, j.DisplayTitle, FolderOf(j.OutputFile, j.Folder), Downloads.Count("running") + Downloads.Count("queued"))) return;
            if (failed)
            {
                DlJob jj = j;
                Notify("Download failed", j.DisplayTitle + "\n" + j.Error.Split('\n')[0], true, "queue", null, false, null,
                    new[] { new ToastButton("Try again", () => { if (Downloads.Jobs.Contains(jj)) Downloads.Retry(jj); }), new ToastButton("Open the queue", () => ShowMain("queue")) });
            }
            else Notify("Download complete", j.DisplayTitle, false, "reveal", j.OutputFile.Length > 0 ? j.OutputFile : j.Folder, false, Toasts.ThumbFile(ThumbCache.BestUrl(j.VideoId, j.ThumbUrl, false)), null);
        }

        static string FolderOf(string file, string otherwise) { try { return string.IsNullOrEmpty(file) ? otherwise : Directory.Exists(file) ? file : Path.GetDirectoryName(file); } catch { return otherwise; } }

        static void OnConvertFinished(ConvItem it)
        {
            TrimIfIdle();
            UpdateTray();
            bool failed = it.Status == "failed";
            if (failed && !Conf.S.H("General").B("NotifyFailures")) return;
            if (!failed && it.Status != "done") return;
            if (Hold(_cvGroup, !failed, failed ? it.Name : Path.GetFileName(it.Output), FolderOf(it.Output, null), Converter.Items.Count(i => i.Status == "running" || i.Status == "queued"))) return;
            if (failed) Notify("Conversion failed", it.Name + "\n" + it.Info, true, "convert", null, false, null, new[] { new ToastButton("Open the converter", () => ShowMain("convert")) });
            else Notify("Conversion complete", Path.GetFileName(it.Output), false, "reveal", it.Output, false);
        }

        // ---------------------------------------------------------------- global hotkeys
        public static readonly string[][] GlobalActions = {
            new[] { "clip.download", "Download the link on the clipboard (default preset)" },
            new[] { "clip.open", "Open the clipboard link in SOURDOH to choose a format" },
            new[] { "app.toggle", "Show / hide SOURDOH" },
            new[] { "queue.pause", "Pause / resume all downloads" } };

        public static void RegisterGlobalHotkeys()
        {
            if (_helper == null) return;
            foreach (int id in _globalIds.Keys.ToList()) Native.UnregisterHotKey(_helper.Handle, id);
            _globalIds.Clear(); GlobalHotkeyErrors.Clear();
            Hash g = Conf.S.H("Global");
            if (!g.B("Enabled")) return;
            int next = 100;
            foreach (string[] a in GlobalActions)
            {
                string combo = g.S(a[0]);
                uint mods, vk;
                if (combo.Length == 0 || !Hotkeys.ToWin32(combo, out mods, out vk)) continue;
                int id = next++;
                if (Native.RegisterHotKey(_helper.Handle, id, mods, vk)) _globalIds[id] = a[0];
                else GlobalHotkeyErrors.Add(Hotkeys.Display(combo) + " is already used by another program (" + a[1] + ").");
            }
            if (GlobalHotkeyErrors.Count > 0) Log.Write("Global shortcuts not registered: " + string.Join("; ", GlobalHotkeyErrors), "warn");
        }

        public static void RunGlobal(string act)
        {
            switch (act)
            {
                case "app.toggle": ToggleMain(); break;
                case "queue.pause": MainUi.TogglePauseAll(); Notify(Downloads.QueuePaused ? "Downloads paused" : "Downloads resumed", Downloads.QueuePaused ? "Resume from the tray menu or with the same shortcut." : "The queue is running again.", false, "queue", null, true); break;
                case "clip.download":
                case "clip.open":
                    {
                        string url = ClipboardUrl();
                        if (url == null) { Notify("No link on the clipboard", "Copy a video link first, then press the shortcut again.", true, null, null, false); return; }
                        if (act == "clip.download") QuickDownload(url, null, true); else OpenUrl(url);
                        break;
                    }
            }
        }

        public static string ClipboardUrl()
        {
            string text = null;
            for (int i = 0; i < 5 && text == null; i++) { try { text = Clipboard.ContainsText() ? Clipboard.GetText() : ""; } catch { Thread.Sleep(30); } }
            if (text != null && text.Length > 20000) text = text.Substring(0, 20000);   // a copied document, not a link
            List<string> urls = YtInfo.ExtractUrls(text ?? "");
            return urls.Count > 0 ? urls[0] : null;
        }

        public static void SetClipboard(string text)
        {
            _selfCopyUntil = DateTime.Now.AddSeconds(1);
            for (int i = 0; i < 5; i++) { try { Clipboard.SetText(text); return; } catch { Thread.Sleep(30); } }
        }

        // ---------------------------------------------------------------- clipboard watcher
        public static void ApplyClipboardWatch()
        {
            if (_helper == null) return;
            Native.ListenClipboard(_helper.Handle, false);
            if (Conf.S.H("General").B("ClipboardWatch")) { _lastClip = ClipboardUrl(); Native.ListenClipboard(_helper.Handle, true); }
        }

        static void OnClipboard()
        {
            if (DateTime.Now < _selfCopyUntil) return;
            Hash g = Conf.S.H("General");
            if (!g.B("ClipboardWatch")) return;
            string url = ClipboardUrl();
            if (url == null || url == _lastClip) return;
            _lastClip = url;
            if (!g.B("ClipboardAnySite") && !Sites.IsMajor(url)) return;
            string act = g.S("ClipboardAction");
            if (act == "queue") QuickDownload(url, null, true);
            else if (act == "fill") { if (Main != null) Main.FillUrl(url); else Notify("Link copied", "Click to download it with SOURDOH.", false, "clip", url, false); }
            else if (Conf.S.H("General").S("Notify") != "never") Notify("Video link copied", "Click here to download it (" + (Presets.Get(Conf.S.H("Download").S("DefaultPreset")) ?? Presets.Get("mp4")).Name + ").", false, "clip", url, false);
        }

        // ---------------------------------------------------------------- Windows integration (start-up entry, sourdoh:// links)
        // Entries that start another SOURDOH (the installed one, while a test copy runs) are never removed from here.
        public static void ApplyIntegration()
        {
            Hash g = Conf.S.H("General");
            bool test = Environment.GetEnvironmentVariable("SOURDOH_DATA") != null;   // test runs leave Windows alone
            string me = "\"" + AppPaths.Exe + "\"";
            if (!test)
            {
                try
                {
                    using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Setup.RunKey))
                    {
                        string now = U.Str(k.GetValue("SOURDOH")), want = me + (g.B("StartHidden") ? " --tray" : "");
                        if (g.B("StartWithWindows")) { if (now != want) k.SetValue("SOURDOH", want); }
                        else if (now.Length > 0 && !OtherCopy(now)) k.DeleteValue("SOURDOH", false);
                    }
                }
                catch (Exception ex) { Log.Write("Start-up entry: " + ex.Message, "warn"); }
                try
                {
                    string now = "", want = me + " \"%1\"";
                    using (RegistryKey c = Registry.CurrentUser.OpenSubKey(Setup.ProtocolKey + @"\shell\open\command")) if (c != null) now = U.Str(c.GetValue(""));
                    if (Conf.S.H("Bridge").B("Protocol"))
                    {
                        if (now != want && (AppPaths.Installed || !OtherCopy(now)))
                            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Setup.ProtocolKey))
                            {
                                k.SetValue("", "URL:SOURDOH link"); k.SetValue("URL Protocol", "");
                                using (RegistryKey ic = k.CreateSubKey("DefaultIcon")) ic.SetValue("", me + ",0");
                                using (RegistryKey c = k.CreateSubKey(@"shell\open\command")) c.SetValue("", want);
                            }
                    }
                    else if (now.Length > 0 && !OtherCopy(now)) Registry.CurrentUser.DeleteSubKeyTree(Setup.ProtocolKey, false);
                }
                catch (Exception ex) { Log.Write("sourdoh:// registration: " + ex.Message, "warn"); }
                ShellMenu.Apply(g.B("ExplorerMenu"), AppPaths.Exe);
            }
            Toasts.Register();
        }

        // does this command line start a SOURDOH that exists and isn't this one?
        internal static bool OtherCopy(string command)
        {
            string[] p = (command ?? "").Split('"');
            return p.Length > 1 && p[1].Length > 0 && !p[1].Equals(AppPaths.Exe, StringComparison.OrdinalIgnoreCase) && File.Exists(p[1]);
        }

        static void AutoUpdateCheck()
        {
            Hash t = Conf.S.H("Tools");
            if (!Conf.S.H("General").B("AutoUpdateYtdlp") || !Tools.HasYtDlp) return;
            if (t.S("LastUpdate") == DateTime.Now.ToString("yyyy-MM-dd")) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Thread.Sleep(8000);
                bool busy = true;
                try { UiThread.Run(() => busy = _exiting || Downloads.Count("running") > 0); } catch { }
                if (busy) return;
                string before = Tools.YtDlpVersion;
                RunResult r = Tools.UpdateYtdlp(l => Log.Write("yt-dlp update: " + l));
                UiThread.Post(() =>
                {
                    Conf.SaveSoon();
                    if (r.ExitCode == 0 && before.Length > 0 && Tools.YtDlpVersion != before && Main != null) Main.Toast("yt-dlp updated to " + Tools.YtDlpVersion);
                });
            });
        }

        // ---------------------------------------------------------------- trust prompt for a new browser extension
        static bool AskTrustExtension(string origin)
        {
            ShowMain(null);
            string id = origin.Replace("chrome-extension://", "").Replace("moz-extension://", "").TrimEnd('/');
            bool x;
            return Setup.Ask("Allow a browser extension?",
                "A browser extension wants to send downloads to SOURDOH:\n\n" + id + "\n\nAllow it if you just installed or used the SOURDOH extension. You can revoke it later in Settings › Browser extension.",
                new[] { "Allow", "Block" }, null, false, out x, Main.W, true) == "Allow";
        }

        // ---------------------------------------------------------------- exit
        public static void Exit(bool force)
        {
            if (_exiting) return;
            int busy = Downloads.Count("running") + Converter.Running;
            if (!force && busy > 0 && Conf.S.H("General").B("ConfirmExit"))
            {
                ShowMain(null);
                string ans = Main.Ask("Exit SOURDOH?", busy + " task" + U.S(busy) + " still running. Downloads pause and continue next time; running conversions stop, and their files stay in the list.", new[] { "Exit", "Keep running" });
                if (ans != "Exit") return;
            }
            _exiting = true;
            Ipc.Closing = true;
            // whatever hangs from here on (a system dialog that is still open, a program that won't end), the process goes away
            new Thread(() => { Thread.Sleep(8000); Environment.Exit(0); }) { IsBackground = true, Name = "exit" }.Start();
            // each step on its own, so one that fails can't cost the queue or the settings
            Step("stopping downloads", Downloads.StopAllForExit);
            Step("stopping conversions", Converter.StopAllForExit);
            Step("window", () => { if (Main != null) Main.SaveWindowState(); });
            Step("settings", Conf.Save);
            Step("history", History.Save);
            Step("queue", Downloads.Save);
            Step("bridge", Bridge.Stop);
            Step("tray icon", () => { if (_tray != null) _tray.Dispose(); });
            Step("shortcuts", () => { foreach (int id in _globalIds.Keys) Native.UnregisterHotKey(_helper.Handle, id); Native.ListenClipboard(_helper.Handle, false); });
            Step("notifications", () => { if (Environment.GetEnvironmentVariable("SOURDOH_DATA") != null) Toasts.Unregister(); });   // a test copy leaves nothing behind
            Step("closing the window", () => { if (Main != null) Main.ForceClose(); });
            App.Shutdown();
        }

        static void Step(string what, Action a) { try { a(); } catch (Exception ex) { Log.Write("Exit, " + what + ": " + ex.Message, "warn"); } }
    }
}
