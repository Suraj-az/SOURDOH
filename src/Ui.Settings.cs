using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace SOURDOH
{
    // Settings: a side navigation and one column of cards. Every plain setting is a line in the schema and becomes a row
    // (icon, title, one line of text, control); a few pages add rows of their own.
    public partial class MainUi
    {
        [X] StackPanel setNav, setPanel;
        [X] TextBox txtSetSearch;
        [X] Button btnSetClear;
        [X] ScrollViewer setScroll;
        [X] Grid setNavArea;
        NavMark _setMark;

        static string _setPage = "general";
        string _builtPage;
        static double _setOffset = -1;          // scroll position to return to after the window was rebuilt

        // id, name, icon, line under the title, extra search words
        static readonly string[][] SetPages = {
            new[] { "general", "General", "\uE7F8", "Start-up, the tray, notifications and the clipboard.", "" },
            new[] { "downloads", "Downloads", "\uE896", "Where files go, what they are called and when downloads run.", "" },
            new[] { "converter", "Converter", "\uE8AB", "The choices for a conversion are on the Convert page. These apply to all of them.", "" },
            new[] { "network", "Network", "\uE774", "Speed, sign-in and the connection.", "" },
            new[] { "performance", "Performance", "\uE9D9", "How much of this PC downloads and conversions may use.", "" },
            new[] { "appearance", "Appearance", "\uE790", "Changes apply right away.", "" },
            new[] { "shortcuts", "Shortcuts", "\uE765", "Click a shortcut and press the new keys. Esc cancels, Backspace leaves it empty.", "" },
            new[] { "browser", "Browser extension", "\uEA86", "Send videos to SOURDOH from Chrome, Edge, Brave, Vivaldi or Opera.", "" },
            new[] { "tools", "Updates & tools", "\uE90F", "These programs come with SOURDOH. Most download errors go away with a new yt-dlp.", "" },
            new[] { "advanced", "Advanced", "\uE9E9", "Good defaults for almost everyone.", "" },
            new[] { "guide", "Guide", "\uE82D", "", "" },
            new[] { "changelog", "Changelog", "\uE81C", "", "" },
            new[] { "about", "About", "\uE946", "", "" } };

        // things search should find that aren't plain settings: page, title, words
        static readonly string[][] SetLinks = {
            new[] { "appearance", "Theme", "theme dark light mode black color colour follow windows" },
            new[] { "appearance", "Accent color", "accent color colour hex" },
            new[] { "appearance", "Animations", "animations animation motion max subtle off" },
            new[] { "browser", "Install the browser extension", "extension chrome edge brave opera vivaldi install load unpacked" },
            new[] { "browser", "Allowed extensions", "extension trust allow revoke" },
            new[] { "tools", "yt-dlp", "yt-dlp ytdlp update install version winget" },
            new[] { "tools", "FFmpeg and FFprobe", "ffmpeg ffprobe update install version winget" },
            new[] { "tools", "JavaScript runtime", "javascript runtime deno node bun install" },
            new[] { "performance", "Memory", "memory ram" },
            new[] { "advanced", "Export, import or reset settings", "export import reset backup defaults settings file" },
            new[] { "about", "Version and installation", "version about install uninstall update installed copy" },
            new[] { "about", "Updates", "update updates new version automatic automatically check install download release daily weekly monthly schedule off" },
            new[] { "about", "Buy me a coffee", "support donate coffee thank free" },
            new[] { "about", "Source code and problem reports", "source code open source github report problem bug issue idea" },
            new[] { "about", "Data folder and logs", "data folder logs log settings queue history" },
            new[] { "about", "Licenses", "license licence yt-dlp ffmpeg deno credits third party" },
            new[] { "changelog", "Changelog", "changelog changes what's new version" } };

        class SDef
        {
            public string Page, Section, Path, Icon, Label, Hint, Kind, Unit, Needs, Zero, Empty;
            public string[] Choices; public double Min, Max = 100, Step = 1; public Action After;
        }

        // one row on the page
        class SRow
        {
            public SDef D; public Border Box, Line; public Grid G; public StackPanel Text; public TextBlock Icon, Title, Sub, Err; public FrameworkElement Ctl; public double Wide;
            public void Error(string msg) { Err.Text = msg ?? ""; Err.Visibility = string.IsNullOrEmpty(msg) ? Visibility.Collapsed : Visibility.Visible; }
            public void Hint(string text) { Sub.Text = text ?? ""; Sub.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible; }
            public void Show(bool on) { Box.Visibility = on ? Visibility.Visible : Visibility.Collapsed; if (Line != null) Line.Visibility = Box.Visibility; }
        }

        List<SDef> _schema;
        readonly List<SRow> _rows = new List<SRow>();
        Action _pendingEdit;                    // the text box being typed in: saved before the page goes away
        TextBlock _memText, _contactText, _bridgeText, _bridgeIcon;
        StackPanel _trustPanel; string _trustShown;

        // ---------------------------------------------------------------- the settings
        void S(string page, string section, string path, string kind, string icon, string label, string hint, Action after = null, string[] choices = null,
               double min = 0, double max = 100, double step = 1, string zero = null, string unit = null, string needs = null, string empty = null)
        {
            _schema.Add(new SDef { Page = page, Section = section, Path = path, Kind = kind, Icon = icon, Label = label, Hint = hint, After = after, Choices = choices,
                                   Min = min, Max = max, Step = step, Zero = zero, Unit = unit, Needs = needs, Empty = empty });
        }

        string[] PresetChoices() { List<string> l = new List<string>(); foreach (Preset p in Presets.All()) { l.Add(p.Id); l.Add(p.Name); } return l.ToArray(); }
        static string[] PriorityChoices { get { return new[] { "Idle", "Lowest", "BelowNormal", "Below normal", "Normal", "Normal", "AboveNormal", "Above normal" }; } }

        void BuildSchema()
        {
            _schema = new List<SDef>();
            Action integ = AppCore.ApplyIntegration;
            Action dl = () => { if (_optCombos.Count > 0) RefreshDownloadOptions(); };
            Action theme = AppCore.ApplyTheme;
            int cpus = Environment.ProcessorCount;

            // ---- General
            S("general", "Start-up", "General.StartWithWindows", "bool", "\uE7E8", "Start with Windows", "Keeps the browser extension, the clipboard watcher and global shortcuts ready.", integ);
            S("general", "Start-up", "General.StartHidden", "bool", "\uE73F", "Start in the tray", "No window opens when Windows starts.", integ, needs: "General.StartWithWindows");
            S("general", "Window and tray", "General.CloseToTray", "bool", "\uE8BB", "Keep running when the window is closed", "SOURDOH stays in the tray, next to the clock. Off: closing the window exits it.");
            S("general", "Window and tray", "General.MinimizeToTray", "bool", "\uE921", "Minimize to the tray", "Instead of the taskbar.");
            S("general", "Window and tray", "General.SingleClickTray", "bool", "\uE962", "Open with one click on the tray icon", "Another click hides the window. Off: double-click to open.");
            S("general", "Window and tray", "General.ConfirmExit", "bool", "\uE7BA", "Ask before exiting while something runs", "Downloads continue next time, a running conversion is cancelled.");
            S("general", "Notifications", "General.Notify", "choice", "\uEA8F", "Notify when something finishes", "Downloads and conversions.", null, new[] { "always", "Always", "hidden", "When SOURDOH isn't in front", "never", "Never" });
            S("general", "Notifications", "General.NotifyFailures", "bool", "\uE783", "Notify when something fails", "Also when the setting above is Never.");
            S("general", "Clipboard", "General.ClipboardWatch", "bool", "\uE77F", "Watch the clipboard for video links", "Reacts when you copy a link from YouTube, Instagram, X and the other major sites.", AppCore.ApplyClipboardWatch);
            S("general", "Clipboard", "General.ClipboardAction", "choice", "\uE945", "When you copy a link", null, null, new[] { "notify", "Show a notification", "queue", "Download it right away", "fill", "Put it in the link box" }, needs: "General.ClipboardWatch");
            S("general", "Clipboard", "General.ClipboardAnySite", "bool", "\uE774", "React to every web link", "Not only the major sites.", needs: "General.ClipboardWatch");

            // ---- Downloads
            S("downloads", "Saving", "Download.Folder", "folder", "\uE8B7", "Download folder", null, () => { if (txtFolder != null) txtFolder.Text = Conf.S.H("Download").S("Folder"); dl(); });
            S("downloads", "Saving", "Download.Template", "code", "\uE8AC", "File name", "Empty uses the video's title. yt-dlp fields such as %(uploader)s work, and / makes a folder.", dl, empty: "Video title");
            S("downloads", "Saving", "Download.SiteFolders", "bool", "\uE8F4", "A folder for each site", "YouTube, Instagram and so on, inside the download folder.", dl);
            S("downloads", "Saving", "Download.MinFreeGB", "int", "\uEDA2", "Pause when the drive runs low", "Downloads wait while less than this is free. 0 turns it off.", Downloads.Pump, null, 0, 10000, unit: "GB");
            S("downloads", "Starting", "Download.DefaultPreset", "choice", "\uE734", "Default preset", "Used by the browser extension, the clipboard shortcuts and sourdoh:// links.", () => { FillPresets(); SelectPresetItem(_presetId); }, new string[0]);
            S("downloads", "Starting", "Download.Concurrent", "count", "\uE8FD", "Downloads at the same time", "The others wait in the queue.", () => { if (cmbParallel != null) Cb.Sel(cmbParallel, Conf.S.H("Download").I("Concurrent", 2).ToString()); Downloads.Pump(); }, null, 1, 8);
            S("downloads", "Starting", "Download.SkipDuplicates", "bool", "\uE8C8", "Skip links that are already in the queue", "The same link with the same options is not added twice while it waits or runs.");
            S("downloads", "Starting", "Download.JumpToQueue", "bool", "\uE8A7", "Open the Queue after starting a download", null);
            S("downloads", "Starting", "General.ResumeOnStart", "bool", "\uE768", "Continue unfinished downloads and conversions at start-up", "Off: they wait in their lists.");
            S("downloads", "Quiet hours", "Download.QuietOn", "bool", "\uE708", "Quiet hours", "Downloads run at full speed between two times and wait the rest of the day.", Downloads.Pump);
            S("downloads", "Quiet hours", "Download.QuietFrom", "time", "\uE823", "Full speed from", null, Downloads.Pump, needs: "Download.QuietOn");
            S("downloads", "Quiet hours", "Download.QuietTo", "time", "\uE823", "Full speed until", "An earlier time than the start means the next morning.", Downloads.Pump, needs: "Download.QuietOn");
            S("downloads", "Quiet hours", "Download.QuietLimit", "rate", "\uEC4A", "Speed the rest of the day", "Empty: downloads wait. A limit such as 500K or 2M lets them run slowly instead.", Downloads.Pump, needs: "Download.QuietOn", empty: "Wait");
            S("downloads", "Playlists", "Download.PlaylistFolder", "bool", "\uE8F4", "A folder for each playlist", null, dl);
            S("downloads", "Playlists", "Download.PlaylistNumbers", "bool", "\uE8CB", "Number files in playlist order", null, dl);
            S("downloads", "Playlists", "Download.Archive", "bool", "\uE73E", "Skip videos you already downloaded", "Keeps a list of them, so running a playlist or channel again gets only the new ones.");
            S("downloads", "Playlists", "Download.ArchiveFile", "file", "\uE8A5", "List of downloaded videos", null, needs: "Download.Archive");
            S("downloads", "Picture", "Download.PreferSdr", "bool", "\uE706", "Prefer SDR over HDR", "HDR looks washed out in most editors and players.", dl);
            S("downloads", "SponsorBlock", "Download.SponsorBlockUi", "bool", "\uE8C6", "Use SponsorBlock", "Adds a choice under More options to mark or cut sponsor segments, mostly on YouTube.", dl);
            S("downloads", "SponsorBlock", "Download.SponsorCats", "cats", "\uE8FD", "Segments to mark or cut", "sponsor, selfpromo, interaction, intro, outro, preview, music_offtopic, filler, or all.", needs: "Download.SponsorBlockUi", empty: "sponsor");

            // ---- Converter
            S("converter", "Conversions", "Convert.AutoMeasure", "bool", "\uE9D9", "Measure before converting", "Runs a test encode of a few seconds when the choices change, so the time and size shown are close.");
            S("converter", "Conversions", "General.ExplorerMenu", "bool", "\uEC50", "Add to the right-click menu", "Convert with SOURDOH on media files. On Windows 11 it's under Show more options.", integ);
            S("converter", "Conversions", "Advanced.ExtraFfmpeg", "code", "\uE756", "Extra FFmpeg arguments", "Added to every conversion, before the output file.", empty: "None");

            // ---- Network
            S("network", "Speed", "Network.RateLimit", "rate", "\uEC4A", "Speed limit", "For each download. For example 5M or 800K.", empty: "No limit");
            S("network", "Speed", "Network.Fragments", "int", "\uE8AB", "Parts at the same time", "Speeds up videos that arrive in parts. 4 to 8 works well.", null, null, 1, 32);
            S("network", "Speed", "Network.Retries", "int", "\uE72C", "Retries", "How often a failed request is tried again.", null, null, 0, 100);
            S("network", "Speed", "Network.SleepRequests", "num", "\uE916", "Wait between requests", "Helps when a site blocks you on long playlists.", null, null, 0, 60, unit: "seconds");
            S("network", "Sign-in", "Network.ExtLogin", "choice", "\uE77B", "Login from the browser extension", "Only for the site you download from. Kept in memory; yt-dlp gets it in a temporary file that is deleted right after.", null,
              new[] { "needed", "When the site asks", "always", "Always", "never", "Never" });
            S("network", "Sign-in", "Network.CookiesBrowser", "choice", "\uE774", "Login from a browser", "For links you paste here. Firefox works while it's open; Chrome and Edge often can't be read.", null,
              new[] { "", "Off", "firefox", "Firefox", "chrome", "Chrome", "edge", "Edge", "brave", "Brave", "opera", "Opera", "vivaldi", "Vivaldi", "chromium", "Chromium" });
            S("network", "Sign-in", "Network.CookiesFile", "file", "\uE8A5", "Login from a cookies.txt file", "Used instead of the browser above.");
            S("network", "Connection", "Network.Proxy", "text", "\uE968", "Proxy", "Also the way around regional blocks. For example socks5://127.0.0.1:1080.", empty: "None");
            S("network", "Connection", "Network.Impersonate", "choice", "\uE8D7", "Act like a browser", "For sites that refuse everything else.", null, new[] { "", "Off", "chrome", "Chrome", "edge", "Edge", "safari", "Safari", "firefox", "Firefox" });
            S("network", "Connection", "Network.GeoBypass", "country", "\uE909", "Appear to be in a country", "Two-letter code such as US. Works on some sites only.", empty: "Off");
            S("network", "Connection", "Network.ForceIpv4", "bool", "\uE839", "Use IPv4 only", "Try this when downloads are slow or don't start.");

            // ---- Performance
            S("performance", "Downloads", "Performance.DlPriority", "choice", "\uE9E9", "Priority", "Below normal keeps games and editors smooth.", null, PriorityChoices);
            S("performance", "Downloads", "Performance.DlCpuCap", "slider", "\uE950", "CPU limit", "A hard limit for yt-dlp and the FFmpeg it starts.", null, null, 0, 100, 5, "No limit");
            S("performance", "Downloads", "Performance.DlCores", "slider", "\uE964", "Cores", null, null, null, 0, cpus, 1, "All");
            S("performance", "Conversions", "Performance.CvParallel", "count", "\uE8FD", "Conversions at the same time", "A graphics card handles 2 or 3. On the CPU, one already uses every core. Photos always run several at once.", Converter.Pump, null, 1, 8);
            S("performance", "Conversions", "Performance.CvPriority", "choice", "\uE9E9", "Priority", null, null, PriorityChoices);
            S("performance", "Conversions", "Performance.CvCpuCap", "slider", "\uE950", "CPU limit", "Cooler and quieter, but slower. Estimates include it.", null, null, 0, 100, 5, "No limit");
            S("performance", "Conversions", "Performance.CvCores", "slider", "\uE964", "Cores", null, null, null, 0, cpus, 1, "All");
            S("performance", "Conversions", "Performance.FfThreads", "slider", "\uE8FD", "FFmpeg threads", "Also used when a download is joined or converted.", null, null, 0, Math.Max(2, cpus), 1, "Automatic");
            S("performance", "In the background", "Performance.PauseOnBattery", "bool", "\uE83F", "Pause downloads on battery", null, Downloads.Pump);
            S("performance", "In the background", "General.KeepAwake", "bool", "\uE708", "Keep the PC awake while something is running", "The screen can still turn off. When everything is done or paused, Windows sleeps as usual.", AppCore.UpdateAwake);
            S("performance", "In the background", "General.ReleaseMemory", "bool", "\uE7B8", "Free memory while in the tray", "SOURDOH then needs only a few MB. Opening the window takes a moment longer.");
            S("performance", "In the background", "Performance.UiFps", "slider", "\uE916", "Progress updates per second", null, Downloads.UpdateTickerInterval, null, 1, 10, 1);

            // ---- Appearance (theme, accent and animations have rows of their own)
            S("appearance", "Layout", "UI.Scale", "scale", "\uE8A3", "Interface size", "Also Ctrl and + or - anywhere.");
            S("appearance", "Layout", "UI.Font", "font", "\uE8D2", "Font", null, theme);
            S("appearance", "Layout", "UI.Compact", "bool", "\uE8FD", "Compact rows", "Smaller rows in the queue and history.", theme);
            S("appearance", "Layout", "UI.Thumbs", "bool", "\uE8B9", "Show thumbnails", "In the queue and history.", ThumbsChanged);

            // ---- Browser extension, Tools
            S("browser", "Connection", "Bridge.Enabled", "bool", "\uE71B", "Accept downloads from the extension", "Only this PC can connect, web pages can't.", Bridge.Start);
            S("browser", "Connection", "Bridge.AskNew", "bool", "\uE72E", "Ask before a new extension may connect", null, needs: "Bridge.Enabled");
            S("browser", "Connection", "Bridge.Port", "int", "\uE968", "Port", "Change it only when another program uses 41717, and set the same port in the extension's options.", Bridge.Start, null, 1024, 65535, needs: "Bridge.Enabled");
            S("browser", "Connection", "Bridge.Protocol", "bool", "\uE8A7", "Open sourdoh:// links", "Lets the extension start SOURDOH when it isn't running.", integ);
            S("tools", "yt-dlp updates", "General.AutoUpdateYtdlp", "bool", "\uE787", "Update yt-dlp automatically", "Looks for a new version once a day, when SOURDOH starts. Sites change often.");
            S("tools", "yt-dlp updates", "Tools.Channel", "choice", "\uE8AB", "Update channel", "Nightly gets fixes days earlier, Stable is tested longer.", null, new[] { "stable", "Stable", "nightly", "Nightly", "master", "Master (newest code)" });
            S("tools", "Use other copies", "Tools.YtDlp", "file", "\uE8A5", "yt-dlp.exe", "Empty: the one that came with SOURDOH.", RelocateTools);
            S("tools", "Use other copies", "Tools.Ffmpeg", "file", "\uE8A5", "ffmpeg.exe", "Empty: the one that came with SOURDOH. ffprobe.exe belongs in the same folder.", RelocateTools);
            S("tools", "Use other copies", "Tools.JsRuntime", "choice", "\uE943", "JavaScript runtime", "YouTube downloads need one. Automatic uses the Deno that came with SOURDOH.", UpdateToolRows, new[] { "auto", "Automatic", "deno", "Deno", "node", "Node.js", "bun", "Bun", "none", "None" });

            // ---- Advanced
            S("advanced", "Files", "Download.NoMtime", "bool", "\uE787", "Date files by download time", "Off: files carry the date the video was uploaded.");
            S("advanced", "Files", "Download.Restrict", "bool", "\uE8D2", "Plain file names", "No accents, symbols or spaces.");
            S("advanced", "Files", "Download.Overwrite", "bool", "\uE8FB", "Overwrite existing files", "Off: a file that is already there is kept.");
            S("advanced", "Files", "Download.DeletePartial", "bool", "\uE74D", "Delete partial files when cancelling", null);
            S("advanced", "yt-dlp", "Advanced.ExtraYtdlp", "code", "\uE756", "Extra yt-dlp arguments", "Added to every download.", empty: "None");
            S("advanced", "yt-dlp", "Download.HonorConfig", "bool", "\uE8A5", "Use my yt-dlp config file", "Where both set something, SOURDOH's choice wins.");
            S("advanced", "yt-dlp", "Download.VerboseLog", "bool", "\uE9F9", "Detailed logs", "For reporting a problem to yt-dlp.");
            S("advanced", "Housekeeping", "Advanced.KeepLogs", "int", "\uE823", "Keep logs for", "0 keeps them all.", null, null, 0, 3650, unit: "days");
            S("advanced", "Housekeeping", "Advanced.HistoryMax", "int", "\uE81C", "Keep in the history", "The oldest entries go first. Files are never touched.", null, null, 50, 100000, unit: "entries");
        }

        SDef Def(string path) { return _schema.FirstOrDefault(d => d.Path == path); }
        static string PageName(string id) { string[] p = SetPages.FirstOrDefault(x => x[0] == id); return p == null ? null : p[1]; }

        // ---------------------------------------------------------------- navigation and search
        void InitSettings()
        {
            BuildSchema();
            setNav.Children.Clear();
            _setMark = new NavMark(setNavArea, true);
            foreach (string[] p in SetPages)
            {
                string id = p[0];
                RadioButton rb = new RadioButton { Style = (Style)Br("SubNav"), GroupName = "setnav", Tag = id, Margin = T(0, 0, 0, 1) };   // all pages fit the smallest window
                AutomationProperties.SetName(rb, p[1]);
                StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(new TextBlock { Text = p[2], Style = (Style)Br("Ico"), Width = 26, FontSize = 13 });
                sp.Children.Add(new TextBlock { Text = p[1] });
                if (id == "about")
                {
                    // a dot while a new version waits
                    DockPanel dp = new DockPanel();
                    _aboutNav = rb;
                    _aboutDot = Res(new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center, Margin = T(0, 0, 2, 0), Visibility = Visibility.Collapsed }, System.Windows.Shapes.Shape.FillProperty, "Accent");
                    DockPanel.SetDock(_aboutDot, Dock.Right);
                    dp.Children.Add(_aboutDot); dp.Children.Add(sp);
                    rb.Content = dp;
                }
                else rb.Content = sp;
                rb.Click += (s, e) => ShowSettingsPage(id);
                setNav.Children.Add(rb);
                _setMark.Follow(rb);
            }
            txtSetSearch.TextChanged += (s, e) =>
            {
                btnSetClear.Visibility = txtSetSearch.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                if (_page == "settings") { RebuildSettingsPage(); setScroll.ScrollToTop(); }
            };
            txtSetSearch.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape && txtSetSearch.Text.Length > 0) { txtSetSearch.Clear(); e.Handled = true; } };
            btnSetClear.Click += (s, e) => { txtSetSearch.Clear(); txtSetSearch.Focus(); };
            UpdateAboutPage();
            setPanel.SizeChanged += (s, e) => { if (e.WidthChanged) ArrangeRows(); };
            W.Closing += (s, e) => { SaveEdit(); CancelCapture(); };
            Encoders.Ready += UpdateGpuRow;
            W.Closed += (s, e) => { Encoders.Ready -= UpdateGpuRow; };
        }

        void OnSettingsShown()
        {
            RebuildSettingsPage();
            if (_setOffset >= 0) { setScroll.UpdateLayout(); setScroll.ScrollToVerticalOffset(_setOffset); _setOffset = -1; }
        }

        public void ShowSettingsPage(string id)
        {
            if (PageName(id) == null) id = "general";
            _setPage = id;
            if (txtSetSearch.Text.Length > 0) { string p = _page; _page = ""; txtSetSearch.Clear(); _page = p; }   // clearing alone must not build the page twice
            _setMoves = _page == "settings";
            try { RebuildSettingsPage(); } finally { _setMoves = false; }
            setScroll.ScrollToTop();
            // the visible part of the page moves, not the page itself, which can be many screens long
            UIElement view = setScroll.Template == null ? null : setScroll.Template.FindName("PART_ScrollContentPresenter", setScroll) as UIElement;
            Anim.Enter(view ?? setPanel, 8, MarkSettingsPage);
        }

        bool _setMoves;         // the mark waits until the new page is there
        void MarkSettingsPage()
        {
            RadioButton on = setNav.Children.Cast<RadioButton>().FirstOrDefault(r => r.IsChecked == true);
            if (on == null) return;
            if (on.IsVisible) on.BringIntoView();
            _setMark.Go(on);
        }

        // opens a page and points at one setting (links in the guide)
        public void ShowSetting(string path)
        {
            SDef d = Def(path); if (d == null) return;
            ShowSettingsPage(d.Page);
            SRow r = _rows.FirstOrDefault(x => x.D == d);
            if (r != null && r.Box.Visibility != Visibility.Visible) r = _rows.FirstOrDefault(x => x.D != null && x.D.Path == d.Needs) ?? r;
            if (r == null) return;
            setPanel.UpdateLayout();
            r.Box.BringIntoView();
            Color c = ((SolidColorBrush)Br("AccentSoft")).Color;
            SolidColorBrush b = new SolidColorBrush(c);
            r.Box.Background = b;
            b.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(Color.FromArgb(0, c.R, c.G, c.B), new Duration(TimeSpan.FromSeconds(Anim.Level == "off" ? 0 : 0.5))) { BeginTime = TimeSpan.FromSeconds(1.2) });
        }

        void RebuildSettingsPage()
        {
            if (setPanel == null) return;
            SaveEdit();
            CancelCapture();
            double off = _builtPage == _setPage ? setScroll.VerticalOffset : 0;
            _builtPage = _setPage;
            setPanel.Children.Clear();
            _rows.Clear();
            _memText = _contactText = _bridgeText = _bridgeIcon = null; _trustPanel = null; _toolRows.Clear(); _modeSeg = null; _gpuText = null; _upRow = null;
            string q = (txtSetSearch.Text ?? "").Trim();
            foreach (RadioButton rb in setNav.Children) rb.IsChecked = q.Length == 0 && (string)rb.Tag == _setPage;   // results belong to no page
            if (q.Length > 0) _setMark.Go(null);
            else if (!_setMoves) MarkSettingsPage();
            if (q.Length > 0) { BuildSearchResults(q); ArrangeRows(); return; }

            string[] page = SetPages.First(p => p[0] == _setPage);
            setPanel.Children.Add(new TextBlock { Text = page[1], Style = (Style)Br("PageTitle"), Margin = T(0, 0, 0, page[3].Length > 0 ? 0 : 16) });
            if (page[3].Length > 0) setPanel.Children.Add(new TextBlock { Text = page[3], Style = (Style)Br("PageSub") });
            switch (_setPage)
            {
                case "appearance": BuildAppearancePage(); break;
                case "shortcuts": BuildShortcutsPage(setPanel); break;
                case "browser": BuildBrowserPage(); break;
                case "tools": BuildToolsPage(); break;
                case "performance": BuildSchemaPage("performance"); BuildMemoryRow(); break;
                case "advanced": BuildSchemaPage("advanced"); BuildSettingsFileRows(); break;
                case "guide": BuildGuidePage(); break;
                case "changelog": BuildChangelogPage(); break;
                case "about": BuildAboutPage(); break;
                default: BuildSchemaPage(_setPage); break;
            }
            ArrangeRows();
            setScroll.UpdateLayout();
            setScroll.ScrollToVerticalOffset(off);
        }

        static string[] Terms(string q) { return q.Split((char[])null, StringSplitOptions.RemoveEmptyEntries); }
        static bool Matches(string text, string[] terms) { return terms.All(t => text.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0); }

        // settings, shortcuts, pages and guide topics that contain every word
        int BuildSearchResults(string q)
        {
            string[] terms = Terms(q);
            TextBlock sub = new TextBlock { Style = (Style)Br("PageSub") };
            setPanel.Children.Add(new TextBlock { Text = "Search results", Style = (Style)Br("PageTitle") });
            setPanel.Children.Add(sub);
            int n = 0;
            string section = null; StackPanel card = null;
            List<SDef> hits = _schema.Where(d => Matches(PageName(d.Page) + " " + d.Section + " " + d.Label + " " + d.Hint, terms)).ToList();
            n += hits.Count;
            // a setting that depends on a switch comes with its switch
            foreach (SDef d in _schema.Where(x => hits.Contains(x) || hits.Any(h => h.Needs == x.Path)))
            {
                string s = PageName(d.Page) + " › " + d.Section;
                if (s != section) { section = s; card = Sec(s); }
                AddRow(card, SettingRow(d));
            }
            List<string[]> links = SetLinks.Where(l => Matches(l[1] + " " + l[2], terms)).ToList();
            foreach (string[] p in SetPages) if (Matches(p[1], terms) && !links.Any(l => l[0] == p[0]) && !hits.Any(h => h.Page == p[0])) links.Add(new[] { p[0], p[1], "" });
            if (links.Count > 0)
            {
                card = Sec("Pages");
                foreach (string[] l in links)
                {
                    string id = l[0];
                    AddRow(card, MakeRow(SetPages.First(p => p[0] == id)[2], l[1], l[1] == PageName(id) ? null : PageName(id), RowBtn("Open", () => ShowSettingsPage(id), "Open " + l[1])));
                    n++;
                }
            }
            n += AddShortcutResults(terms);
            n += AddGuideResults(terms);
            sub.Text = n == 0 ? "Nothing matches “" + q + "”. Try fewer words." : n == 1 ? "1 match for “" + q + "”" : n + " matches for “" + q + "”";
            return n;
        }

        // ---------------------------------------------------------------- cards and rows
        static TEl Res<TEl>(TEl el, DependencyProperty p, string key) where TEl : FrameworkElement { el.SetResourceReference(p, key); return el; }

        TextBlock SecTitle(string title)
        {
            // the first heading sits right under the page title
            bool first = setPanel.Children.Count > 0 && setPanel.Children[setPanel.Children.Count - 1] is TextBlock;
            return new TextBlock { Text = title, Style = (Style)Br("SectionTitle"), Margin = T(0, first ? 2 : 24, 0, 8) };
        }

        StackPanel Sec(string title)
        {
            if (!string.IsNullOrEmpty(title)) setPanel.Children.Add(SecTitle(title));
            StackPanel sp = new StackPanel();
            setPanel.Children.Add(new Border { Style = (Style)Br("RowCard"), Child = sp });
            return sp;
        }

        void AddRow(StackPanel card, SRow r)
        {
            if (card.Children.Count > 0) { r.Line = new Border { Style = (Style)Br("RowLine") }; card.Children.Add(r.Line); }
            card.Children.Add(r.Box);
            if (r.D != null && r.D.Needs != null) r.Show(U.ToBool(Get(r.D.Needs)));
            _rows.Add(r);
        }

        SRow MakeRow(string icon, string title, string sub, FrameworkElement ctl)
        {
            SRow r = new SRow { Ctl = ctl };
            r.G = new Grid { MinHeight = 38 };
            r.G.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            r.G.ColumnDefinitions.Add(new ColumnDefinition());
            r.G.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            r.G.RowDefinitions.Add(new RowDefinition()); r.G.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            if (icon != null) { r.Icon = new TextBlock { Text = icon, Style = (Style)Br("RowIcon") }; r.G.Children.Add(r.Icon); }
            r.Text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            r.Title = new TextBlock { Text = title, Style = (Style)Br("RowTitle"), Margin = T(0, 0, 12, 0) };
            r.Sub = new TextBlock { Style = (Style)Br("RowSub") };
            r.Err = Res(new TextBlock { Style = (Style)Br("RowSub") }, TextBlock.ForegroundProperty, "Err");
            r.Hint(sub); r.Error(null);
            r.Text.Children.Add(r.Title); r.Text.Children.Add(r.Sub); r.Text.Children.Add(r.Err);
            Grid.SetColumn(r.Text, 1);
            r.G.Children.Add(r.Text);
            if (ctl != null)
            {
                ctl.VerticalAlignment = VerticalAlignment.Center;
                if (AutomationProperties.GetName(ctl).Length == 0) AutomationProperties.SetName(ctl, title);
                if (!string.IsNullOrEmpty(sub)) AutomationProperties.SetHelpText(ctl, sub);
                Grid.SetColumn(ctl, 2);
                r.G.Children.Add(ctl);
                ctl.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                r.Wide = ctl.DesiredSize.Width;
            }
            r.Box = new Border { Padding = T(16, 8, 16, 8), CornerRadius = new CornerRadius(7), Child = r.G };
            return r;
        }

        // in a narrow window (or a large interface size) a wide control moves under its text
        void ArrangeRows()
        {
            double w = setPanel.ActualWidth;
            if (w < 1) return;
            foreach (SRow r in _rows)
            {
                if (r.Ctl == null) continue;
                bool under = r.Wide > 60 && w - 70 - r.Wide < 230;
                if (Grid.GetRow(r.Ctl) == (under ? 1 : 0)) continue;
                Grid.SetRow(r.Ctl, under ? 1 : 0); Grid.SetColumn(r.Ctl, under ? 1 : 2); Grid.SetColumnSpan(r.Ctl, under ? 2 : 1);
                r.Ctl.HorizontalAlignment = under ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
                r.G.RowDefinitions[1].MinHeight = under ? r.Ctl.DesiredSize.Height + 8 : 0;
                r.Ctl.VerticalAlignment = under ? VerticalAlignment.Bottom : VerticalAlignment.Center;
            }
        }

        Button RowBtn(string label, Action click, string tip = null, bool primary = false)
        {
            Button b = new Button { Style = (Style)Br(primary ? "RowPrimary" : "RowButton"), Content = label };
            AutomationProperties.SetName(b, tip ?? label);
            b.Click += (s, e) => click();
            return b;
        }

        Button IconButton(string icon, string tip, Action click)
        {
            Button b = new Button { Style = (Style)Br("GhostIcon"), Content = icon, ToolTip = tip };
            AutomationProperties.SetName(b, tip);
            b.Click += (s, e) => click();
            return b;
        }

        static StackPanel Side(params UIElement[] items)
        {
            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < items.Length; i++) { FrameworkElement f = (FrameworkElement)items[i]; if (i > 0) f.Margin = T(8, 0, 0, 0); sp.Children.Add(f); }
            return sp;
        }

        void BuildSchemaPage(string page)
        {
            string section = null; StackPanel card = null;
            foreach (SDef d in _schema.Where(x => x.Page == page))
            {
                if (d.Section != section) { section = d.Section; card = Sec(section); }
                AddRow(card, SettingRow(d));
            }
        }

        void BuildSchemaSection(string page, string section)
        {
            StackPanel card = Sec(section);
            foreach (SDef d in _schema.Where(x => x.Page == page && x.Section == section)) AddRow(card, SettingRow(d));
        }

        object Get(string path) { return U.GetNested(Conf.S, path); }

        void Put(SDef d, object v)
        {
            U.SetNested(Conf.S, d.Path, v);
            Conf.SaveSoon();
            if (d.Kind == "bool")
                foreach (SRow r in _rows) if (r.D != null && r.D.Needs == d.Path) { r.Show(U.ToBool(v)); if (U.ToBool(v)) Anim.Enter(r.Box, 0); }
            if (d.After != null) { try { d.After(); } catch (Exception ex) { Toast(ex.Message); } }
        }

        void SaveEdit() { Action a = _pendingEdit; _pendingEdit = null; if (a != null) a(); }

        // the wheel scrolls the page; it must not change a drop-down it happens to pass over
        ComboBox Calm(ComboBox cb)
        {
            cb.PreviewMouseWheel += (s, e) =>
            {
                if (cb.IsDropDownOpen) return;
                e.Handled = true;
                setScroll.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
            };
            return cb;
        }

        // a text box that saves when you leave it or press Enter. check turns the text into the stored value, or gives a message.
        TextBox Field(SDef d, double width, Func<string> show, Func<string, string[]> check, Func<SRow> row)
        {
            TextBox t = new TextBox { Text = show(), Width = width, Tag = d.Empty, HorizontalAlignment = HorizontalAlignment.Left };
            string last = t.Text;
            Action commit = () =>
            {
                if (_pendingEdit != null) _pendingEdit = null;
                if (t.Text == last) return;
                string[] r = check(t.Text.Trim());     // { value } or { null, message }
                if (r[0] == null) { row().Error(r[1]); return; }
                row().Error(null);
                Put(d, d.Kind == "int" ? (object)(int)U.ToNum(r[0]) : d.Kind == "num" ? (object)U.ToNum(r[0]) : r[0]);
                t.Text = last = show();
            };
            t.TextChanged += (s, e) => { if (t.Text != last) _pendingEdit = commit; };
            t.LostKeyboardFocus += (s, e) => commit();
            t.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { commit(); t.SelectAll(); e.Handled = true; }
                else if (e.Key == Key.Escape && t.Text != last) { t.Text = last; row().Error(null); e.Handled = true; }
            };
            return t;
        }

        // what a text field accepts: { value } or { null, why not }
        internal static string[] CheckValue(string kind, string text, double min, double max)
        {
            text = (text ?? "").Trim();
            switch (kind)
            {
                case "int":
                case "num":
                    {
                        double x = U.ToNum(text.Replace(',', '.'), double.NaN);
                        if (double.IsNaN(x)) return new[] { null, "Not saved: type a number." };
                        if (kind == "int") x = Math.Round(x);
                        if (x < min || x > max) return new[] { null, "Not saved: use a number from " + U.F(min) + " to " + U.F(max) + "." };
                        return new[] { U.F(x) };
                    }
                case "rate":
                    {
                        if (text.Length == 0) return new[] { "" };
                        Match m = Regex.Match(text, @"^(\d+(?:[.,]\d+)?)\s*([kmg])?i?b?(?:/s|ps)?$", RegexOptions.IgnoreCase);
                        double x = m.Success ? U.ToNum(m.Groups[1].Value.Replace(',', '.')) : -1;
                        string unit = m.Success ? m.Groups[2].Value.ToUpperInvariant() : "";
                        if (x == 0) return new[] { "" };
                        if (x < 0 || (unit.Length == 0 && x < 10000)) return new[] { null, "Not saved: type a speed such as 800K or 5M." };
                        return new[] { U.F(x) + unit };
                    }
                case "time":
                    {
                        Match m = Regex.Match(text, @"^(\d{1,2})(?:\s*[:.h]?\s*(\d{2}))?\s*(am|pm)?$", RegexOptions.IgnoreCase);
                        int h = m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 99, min2 = m.Success && m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
                        string ap = m.Success ? m.Groups[3].Value.ToLowerInvariant() : "";
                        if (ap.Length > 0) h = h < 1 || h > 12 ? 99 : h % 12 + (ap == "pm" ? 12 : 0);
                        if (h == 24 && min2 == 0) h = 0;
                        if (h > 23 || min2 > 59) return new[] { null, "Not saved: type a time such as 01:00 or 23:30." };
                        return new[] { h.ToString("00", CultureInfo.InvariantCulture) + ":" + min2.ToString("00", CultureInfo.InvariantCulture) };
                    }
                case "country":
                    if (text.Length == 0 || Regex.IsMatch(text, @"^[a-z]{2}$", RegexOptions.IgnoreCase)) return new[] { text.ToUpperInvariant() };
                    if (text == "default" || text == "never" || Regex.IsMatch(text, @"^[0-9a-f.:]+/\d+$", RegexOptions.IgnoreCase)) return new[] { text };   // yt-dlp's other forms
                    return new[] { null, "Not saved: use a two-letter code such as US or DE." };
                case "cats":
                    {
                        string[] known = { "sponsor", "selfpromo", "interaction", "intro", "outro", "preview", "music_offtopic", "filler", "hook", "poi_highlight", "chapter", "all", "default" };
                        string[] parts = text.ToLowerInvariant().Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);
                        string bad = parts.FirstOrDefault(p => !known.Contains(p.TrimStart('-')));
                        if (bad != null) return new[] { null, "Not saved: “" + bad + "” isn't a kind of segment." };
                        return new[] { string.Join(",", parts) };
                    }
            }
            return new[] { text };
        }

        SRow SettingRow(SDef d)
        {
            SRow r = null;
            object v = Get(d.Path);
            string hint = d.Hint;
            FrameworkElement ctl;
            switch (d.Kind)
            {
                case "bool":
                    {
                        CheckBox c = new CheckBox { Style = (Style)Br("RowSwitch"), IsChecked = U.ToBool(v) };
                        c.Click += (s, e) => Put(d, c.IsChecked == true);
                        ctl = c; break;
                    }
                case "choice":
                case "font":
                    {
                        ComboBox cb = Calm(new ComboBox { Width = 230 });
                        Cb.Fill(cb, d.Kind == "font" ? FontChoices() : d.Path == "Download.DefaultPreset" ? PresetChoices() : d.Choices);
                        Cb.Sel(cb, U.Str(v));
                        cb.SelectionChanged += (s, e) => Put(d, Cb.Val(cb));
                        ctl = cb; break;
                    }
                case "count":
                case "scale":
                    {
                        // whole numbers as a short list
                        bool scale = d.Kind == "scale";
                        ComboBox cb = Calm(new ComboBox { Width = 110 });
                        List<int> list = scale ? new List<int> { 80, 90, 100, 110, 125, 140, 160 } : Enumerable.Range((int)d.Min, (int)(d.Max - d.Min) + 1).ToList();
                        int now = scale ? (int)Math.Round(U.ToNum(v, 1) * 100) : (int)U.ToNum(v, d.Min);
                        if (!list.Contains(now)) { list.Add(now); list.Sort(); }
                        foreach (int i in list) Cb.Add(cb, i.ToString(U.Inv), i.ToString(U.Inv) + (scale ? " %" : ""));
                        Cb.Sel(cb, now.ToString(U.Inv));
                        cb.SelectionChanged += (s, e) =>
                        {
                            int x = (int)U.ToNum(Cb.Val(cb), now);
                            if (scale) { if (Math.Abs(U.ToNum(Get(d.Path), 1) * 100 - x) > 0.5) { Put(d, x / 100.0); ApplyScale(); } }
                            else Put(d, x);
                        };
                        ctl = cb; break;
                    }
                case "slider":
                    {
                        Slider sl = new Slider { Minimum = d.Min, Maximum = d.Max, TickFrequency = d.Step, SmallChange = d.Step, LargeChange = Math.Max(d.Step, Math.Round((d.Max - d.Min) / 10)), IsSnapToTickEnabled = true, Width = 160,
                                                 Value = U.ToNum(v, d.Min), VerticalAlignment = VerticalAlignment.Center };
                        AutomationProperties.SetName(sl, d.Label);
                        TextBlock val = new TextBlock { Width = 78, FontSize = 14, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                        Func<double, string> fmt = x => x == 0 && d.Zero != null ? d.Zero : U.F(x, "0") + (d.Path.EndsWith("CpuCap") ? " %" : d.Path.EndsWith("Cores") ? " of " + Environment.ProcessorCount : "");
                        val.Text = fmt(sl.Value);
                        sl.ValueChanged += (s, e) => { val.Text = fmt(sl.Value); Put(d, (int)Math.Round(sl.Value)); };
                        ctl = Side(sl, val); break;
                    }
                case "folder":
                case "file":
                    {
                        string path = U.Str(v);
                        if (path.Length > 0) hint = path;
                        Button clear = null;
                        Action refresh = () =>
                        {
                            string p = U.Str(Get(d.Path));
                            r.Hint(p.Length > 0 ? p : d.Hint);
                            r.Error(d.Kind == "file" && d.Path != "Download.ArchiveFile" && p.Length > 0 && !File.Exists(p) && !Directory.Exists(p) ? "This file doesn't exist any more." : null);
                            clear.Visibility = p.Length == 0 || string.Equals(p, DefaultPath(d.Path), StringComparison.OrdinalIgnoreCase) ? Visibility.Collapsed : Visibility.Visible;
                        };
                        clear = IconButton("\uE7A7", d.Path == "Network.CookiesFile" ? "Stop using this file" : "Back to the default", () => { Put(d, DefaultPath(d.Path)); refresh(); });
                        Button pick = RowBtn(d.Kind == "folder" || path.Length > 0 ? "Change…" : "Choose…", () => { string p = PickPath(d, U.Str(Get(d.Path))); if (p != null) { Put(d, p); refresh(); } }, d.Label);
                        StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal };
                        sp.Children.Add(clear);
                        if (d.Kind == "folder") sp.Children.Add(IconButton("\uE838", "Open folder", () => Shell.Open(U.Str(Get(d.Path)))));
                        pick.Margin = T(8, 0, 0, 0);
                        sp.Children.Add(pick);
                        r = MakeRow(d.Icon, d.Label, hint, sp);
                        r.D = d;
                        refresh();
                        return r;
                    }
                default:
                    {
                        bool num = d.Kind == "int" || d.Kind == "num", code = d.Kind == "code";
                        TextBox t = Field(d, num ? 84 : d.Kind == "time" ? 84 : d.Kind == "rate" || d.Kind == "country" ? 120 : code ? 280 : 260,
                            () => num ? U.F(U.ToNum(Get(d.Path), d.Min)) : U.Str(Get(d.Path)),
                            x =>
                            {
                                string[] c = CheckValue(d.Kind, x, d.Min, d.Max);
                                if (c[0] != null && d.Kind == "time" && c[0] == U.Str(Get(d.Path == "Download.QuietFrom" ? "Download.QuietTo" : "Download.QuietFrom"))) return new[] { null, "Not saved: start and end can't be the same time." };
                                return c;
                            },
                            () => r);
                        if (num) t.HorizontalContentAlignment = HorizontalAlignment.Right;
                        if (code) { t.FontFamily = (FontFamily)Br("Mono"); t.FontSize = 12; }
                        AutomationProperties.SetName(t, d.Label);
                        ctl = d.Unit == null ? (FrameworkElement)t : Side(t, Res(new TextBlock { Text = d.Unit, VerticalAlignment = VerticalAlignment.Center }, TextBlock.ForegroundProperty, "Muted"));
                        break;
                    }
            }
            r = MakeRow(d.Icon, d.Label, hint, ctl);
            r.D = d;
            return r;
        }

        static string DefaultPath(string path)
        {
            if (path == "Download.Folder") return AppPaths.DefaultDownloads();
            if (path == "Download.ArchiveFile") return Path.Combine(AppPaths.Data, "archive.txt");
            return "";
        }

        string PickPath(SDef d, string now)
        {
            if (d.Kind == "folder") return Dialogs.PickFolder(new System.Windows.Interop.WindowInteropHelper(W).Handle, d.Label, now);
            Microsoft.Win32.OpenFileDialog f = new Microsoft.Win32.OpenFileDialog { Title = d.Label, CheckFileExists = d.Path != "Download.ArchiveFile" };
            f.Filter = d.Path.StartsWith("Tools.") ? "Programs|*.exe" : "Text files|*.txt|All files|*.*";
            try { if (now.Length > 0 && Directory.Exists(Path.GetDirectoryName(now))) { f.InitialDirectory = Path.GetDirectoryName(now); f.FileName = Path.GetFileName(now); } } catch { }
            return f.ShowDialog(W) == true ? f.FileName : null;
        }

        static HashSet<string> _fonts;
        static string[] FontChoices()
        {
            if (_fonts == null) _fonts = new HashSet<string>(Fonts.SystemFontFamilies.Select(f => f.Source), StringComparer.OrdinalIgnoreCase);
            List<string> l = new List<string>();
            foreach (string f in new[] { "Segoe UI Variable Text", "Segoe UI", "Bahnschrift", "Calibri", "Inter", "Cascadia Sans", "Arial", "Verdana", "Tahoma" })
                if (_fonts.Contains(f) || f == "Segoe UI") { l.Add(f); l.Add(f == "Segoe UI Variable Text" ? "Segoe UI Variable (default)" : f); }
            string now = Conf.S.H("UI").S("Font");
            if (now.Length > 0 && !l.Contains(now)) { l.Add(now); l.Add(now); }
            return l.ToArray();
        }

        static void ThumbsChanged()
        {
            bool on = Conf.S.H("UI").B("Thumbs");
            foreach (DlJob j in Downloads.Jobs) { if (on) j.LoadThumb(); else j.Thumb = null; }
            if (!on) foreach (HistoryItem h in History.Items) h.Thumb = null;
        }

        // ---------------------------------------------------------------- Appearance
        StackPanel _modeSeg;

        Border Segments(string[] valueLabel, string now, Action<string> pick, out StackPanel items)
        {
            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i + 1 < valueLabel.Length; i += 2)
            {
                string v = valueLabel[i];
                ToggleButton tb = new ToggleButton { Style = (Style)Br("Seg"), Content = valueLabel[i + 1], Tag = v, IsChecked = v == now };
                tb.Click += (s, e) => { foreach (ToggleButton x in sp.Children) x.IsChecked = (string)x.Tag == v; pick(v); };
                sp.Children.Add(tb);
            }
            items = sp;
            return new Border { Style = (Style)Br("SegGroup"), Child = sp };
        }

        StackPanel Block(StackPanel card)
        {
            if (card.Children.Count > 0) card.Children.Add(new Border { Style = (Style)Br("RowLine") });
            StackPanel sp = new StackPanel { Margin = T(16, 14, 16, 8) };
            card.Children.Add(sp);
            return sp;
        }

        void BuildAppearancePage()
        {
            Hash ui = Conf.S.H("UI");
            Action apply = () => { Conf.SaveSoon(); AppCore.ApplyTheme(); };
            StackPanel card = Sec("Theme"), seg;
            AddRow(card, MakeRow("\uE793", "Mode", "Dark, light or the same as Windows.", Segments(new[] { "system", "Match Windows", "dark", "Dark", "light", "Light" }, ui.S("Mode"), m => { ui["Mode"] = m; apply(); }, out _modeSeg)));
            StackPanel body = Block(card);
            foreach (bool dark in new[] { true, false })
            {
                body.Children.Add(new TextBlock { Text = dark ? "Dark theme" : "Light theme", Style = (Style)Br("Label"), Margin = T(0, 0, 0, 8) });
                WrapPanel wp = new WrapPanel { Margin = T(-8, 0, 0, 2) };
                foreach (string key in Themes.Order.Where(k => Themes.Bases[k].Dark == dark))
                {
                    ThemeBase tb = Themes.Bases[key];
                    string k2 = key; bool dk = dark;
                    RadioButton rb = new RadioButton { Style = (Style)Br("ThemeCard"), GroupName = dark ? "tdark" : "tlight", IsChecked = ui.S(dark ? "DarkTheme" : "LightTheme") == key, Content = ThemePreview(tb), Margin = T(0, 0, 6, 8) };
                    AutomationProperties.SetName(rb, tb.Label);
                    // picking a theme also switches to its mode, unless Windows decides
                    rb.Click += (s, e) => { ui[dk ? "DarkTheme" : "LightTheme"] = k2; if (ui.S("Mode") != "system") ui["Mode"] = dk ? "dark" : "light"; apply(); };
                    wp.Children.Add(rb);
                }
                body.Children.Add(wp);
            }

            card = Sec("Accent color");
            body = Block(card);
            WrapPanel sw = new WrapPanel { Margin = T(-5, 0, 0, 0) };
            string cur = Themes.AccentHex(ui.S("Accent"));
            TextBox hex = null;
            foreach (var t in Themes.Accents)
            {
                string id = t.Item1;
                RadioButton rb = new RadioButton { Style = (Style)Br("Swatch"), GroupName = "accent", Background = Themes.Solid(t.Item3), ToolTip = t.Item2, IsChecked = cur == t.Item3, Margin = T(0, 0, 8, 6) };
                AutomationProperties.SetName(rb, t.Item2);
                rb.Click += (s, e) => { ui["Accent"] = id; hex.Text = ""; apply(); };
                sw.Children.Add(rb);
            }
            body.Children.Add(sw);
            hex = new TextBox { Width = 110, Tag = "#3B82F6", Text = Themes.Accents.Any(t => t.Item3 == cur) ? "" : cur, FontFamily = (FontFamily)Br("Mono"), FontSize = 12 };
            SRow hexRow = null;
            Action useHex = () =>
            {
                string h = hex.Text.Trim().TrimStart('#').ToUpperInvariant();
                if (!Regex.IsMatch(h, "^[0-9A-F]{6}$")) { hexRow.Error("Type six hex digits, for example #FF6A00."); return; }
                hexRow.Error(null);
                ui["Accent"] = "#" + h; hex.Text = "#" + h;
                foreach (RadioButton rb in sw.Children) rb.IsChecked = Themes.Accents[sw.Children.IndexOf(rb)].Item3 == "#" + h;
                apply();
            };
            hex.KeyDown += (s, e) => { if (e.Key == Key.Enter) { useHex(); e.Handled = true; } };
            AutomationProperties.SetName(hex, "Custom color");
            Button use = new Button { Content = "Use", MinWidth = 64 };
            use.Click += (s, e) => useHex();
            hexRow = MakeRow("\uE790", "Custom color", "Buttons, progress and the logo use it. The browser extension can follow.", Side(hex, use));
            AddRow(card, hexRow);

            card = Sec("Motion");
            AddRow(card, MakeRow("\uE805", "Animations", "Max moves and fades, Subtle only fades, Off is instant. Windows' own animation switch comes first.",
                Segments(new[] { "full", "Max", "subtle", "Subtle", "off", "Off" }, ui.S("Animations") == "subtle" || ui.S("Animations") == "off" ? ui.S("Animations") : "full", a =>
                {
                    if (ui.S("Animations") == a) return;
                    ui["Animations"] = a; Conf.Save();
                    _setOffset = setScroll.VerticalOffset;      // the styles are parsed again, so the window is rebuilt in place
                    Disp().BeginInvoke(new Action(() => AppCore.ReloadMain("settings")));
                }, out seg)));
            BuildSchemaSection("appearance", "Layout");
        }

        // the palette changed: colors follow by themselves, only the mode buttons need a look
        void OnSettingsTheme()
        {
            if (_modeSeg == null) return;
            string m = Conf.S.H("UI").S("Mode");
            foreach (ToggleButton x in _modeSeg.Children) x.IsChecked = (string)x.Tag == m;
        }

        FrameworkElement ThemePreview(ThemeBase t)
        {
            StackPanel sp = new StackPanel();
            Func<Brush, double, double, Thickness, double, Border> box = (fill, w, h, m, r) =>
            {
                Border b = new Border { CornerRadius = new CornerRadius(r), Margin = m, HorizontalAlignment = HorizontalAlignment.Left, Background = fill };
                if (w > 0) b.Width = w; if (h > 0) b.Height = h;
                return b;
            };
            Border pv = box(Themes.Solid(t.Bg), 150, 90, T(0, 0, 0, 0), 8);
            pv.BorderThickness = T(1, 1, 1, 1); pv.BorderBrush = Themes.Solid(t.Line);
            Grid g = new Grid();
            Border head = box(Themes.Solid(t.Panel), 0, 16, T(0, 0, 0, 0), 0);
            head.HorizontalAlignment = HorizontalAlignment.Stretch; head.VerticalAlignment = VerticalAlignment.Top; head.CornerRadius = new CornerRadius(7, 7, 0, 0);
            head.Child = Res(box(null, 20, 5, T(9, 5, 0, 0), 2), Border.BackgroundProperty, "Accent");
            Border card = box(Themes.Solid(t.Card), 0, 0, T(10, 24, 10, 10), 5); card.HorizontalAlignment = HorizontalAlignment.Stretch;
            StackPanel lines = new StackPanel();
            lines.Children.Add(box(Themes.Solid(t.Text), 66, 5, T(9, 9, 0, 0), 2));
            lines.Children.Add(box(Themes.Solid(t.Muted), 48, 4, T(9, 6, 0, 0), 2));
            lines.Children.Add(Res(box(null, 40, 9, T(9, 8, 0, 0), 3), Border.BackgroundProperty, "Accent"));
            card.Child = lines;
            g.Children.Add(head); g.Children.Add(card);
            pv.Child = g;
            sp.Children.Add(pv);
            sp.Children.Add(new TextBlock { Text = t.Label, FontSize = 12.5, Margin = T(3, 7, 0, 1) });
            return sp;
        }

        // ---------------------------------------------------------------- Browser extension
        void BuildBrowserPage()
        {
            StackPanel card = Sec("Status");
            SRow st = MakeRow("\uE71B", "", "", null);
            _bridgeText = st.Title; _contactText = st.Sub; _bridgeIcon = st.Icon;
            st.Sub.Visibility = Visibility.Visible;
            AddRow(card, st);

            string dir = ExtensionDir();
            card = Sec("Install the extension");
            AddRow(card, StepRow("1", "Open the extensions page", "Paste chrome://extensions into the address bar (Edge: edge://extensions) and turn on Developer mode.",
                RowBtn("Copy address", () => { AppCore.SetClipboard("chrome://extensions"); Toast("Copied. Paste it into the address bar."); })));
            Button copy = RowBtn("Copy path", () => { AppCore.SetClipboard(dir); Toast("Copied. Paste it into the folder window."); }), open = RowBtn("Open folder", () => Shell.Open(dir));
            copy.Width = open.Width = 106; copy.IsEnabled = open.IsEnabled = dir != null;
            AddRow(card, StepRow("2", "Choose Load unpacked and pick this folder", dir ?? "The extension's files couldn't be written. Check that the data folder isn't read-only.", Side(copy, open)));
            AddRow(card, StepRow("3", "Pin SOURDOH from the puzzle menu", "Then click it on any video page. After an update of SOURDOH, press the reload arrow on the extensions page.", null));

            BuildSchemaSection("browser", "Connection");
            setPanel.Children.Add(SecTitle("Allowed extensions"));
            _trustPanel = new StackPanel();
            setPanel.Children.Add(new Border { Style = (Style)Br("RowCard"), Child = _trustPanel });
            _trustShown = null;
            UpdateContactLine();
        }

        SRow StepRow(string n, string title, string sub, FrameworkElement ctl)
        {
            SRow r = MakeRow(null, title, sub, ctl);
            TextBlock num = Res(new TextBlock { Text = n, FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, TextBlock.ForegroundProperty, "NavSelText");
            r.G.Children.Add(Res(new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Margin = T(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, Child = num }, Border.BackgroundProperty, "AccentSoft"));
            return r;
        }

        // Called once a second while the page is open: texts change in place, nothing is rebuilt
        void UpdateContactLine()
        {
            if (_contactText == null) return;
            string t, col;
            if (!Conf.S.H("Bridge").B("Enabled")) { t = "Off: the extension can't reach SOURDOH"; col = "Warn"; }
            else if (Bridge.Error != null) { t = Bridge.Error; col = "Err"; }
            else if (!Bridge.Running) { t = "Not running"; col = "Warn"; }
            else { t = "Ready on port " + Bridge.Port; col = "Ok"; }
            if (_bridgeText.Text != t) { _bridgeText.Text = t; Res(_bridgeIcon, TextBlock.ForegroundProperty, col); }
            string c = ContactLine();
            if (_contactText.Text != c) _contactText.Text = c;

            List<object> trusted = (Conf.S.H("Bridge")["Trusted"] as List<object>) ?? new List<object>();
            string sig = string.Join("|", trusted.Select(U.Str));
            if (_trustPanel == null || sig == _trustShown) return;
            _trustShown = sig;
            _rows.RemoveAll(r => _trustPanel.Children.Contains(r.Box));
            _trustPanel.Children.Clear();
            if (trusted.Count == 0) AddRow(_trustPanel, MakeRow("\uE72E", "None yet", "SOURDOH asks you when an extension connects for the first time.", null));
            foreach (string origin in trusted.Select(U.Str).ToList())
            {
                string o = origin;
                AddRow(_trustPanel, MakeRow("\uEA86", o == Bridge.LastOrigin ? "Extension in use" : "Extension", o.TrimEnd('/'), RowBtn("Remove", () => { Bridge.SetTrusted(o, false); UpdateContactLine(); }, "Remove " + o)));
            }
            ArrangeRows();
        }

        static string ContactLine()
        {
            return Bridge.LastContact == DateTime.MinValue ? "No extension has connected since SOURDOH started." : "Last contact " + Ago(Bridge.LastContact) + ".";
        }

        static string Ago(DateTime t)
        {
            TimeSpan a = DateTime.Now - t;
            if (a.TotalSeconds < 60) return "just now";
            if (a.TotalMinutes < 60) return (int)a.TotalMinutes + " min ago";
            return "at " + t.ToString("HH:mm");
        }

        static string _extDir;
        // installed: the extension folder SOURDOH keeps beside itself; a source checkout: its own folder; otherwise written out of the exe into the data folder
        static string ExtensionDir()
        {
            if (_extDir != null && File.Exists(Path.Combine(_extDir, "manifest.json"))) return _extDir;
            if (AppPaths.Installed) { string i = Setup.ExtractExtension(Path.Combine(AppPaths.ExeDir, "extension")); if (i != null) return _extDir = i; }
            foreach (string d in new[] { Path.Combine(AppPaths.ExeDir, "extension"), Path.Combine(AppPaths.ExeDir, "..", "extension") })
                if (File.Exists(Path.Combine(d, "manifest.json"))) return _extDir = Path.GetFullPath(d);
            return _extDir = Setup.ExtractExtension(Path.Combine(AppPaths.Data, "extension"));
        }

        // ---------------------------------------------------------------- Tools
        class ToolRow { public SRow R; public Button B; public ProgressBar Bar; public Action Run; }
        readonly Dictionary<string, ToolRow> _toolRows = new Dictionary<string, ToolRow>();
        // one install or update at a time; it carries on when the page or the window is closed
        static string _toolBusy, _toolText; static double _toolPct; static volatile bool _toolCancel;
        static readonly Dictionary<string, string> _toolError = new Dictionary<string, string>();
        static bool? _winget;
        static bool HasWinget { get { if (!_winget.HasValue) _winget = Tools.HasWinget(); return _winget.Value; } }

        void BuildToolsPage()
        {
            StackPanel card = Sec("Programs");
            foreach (string id in new[] { "ytdlp", "ffmpeg", "ffprobe", "js" })
            {
                string i = id;
                ToolRow t = new ToolRow { Bar = new ProgressBar { Height = 3, Margin = T(0, 8, 16, 2), Visibility = Visibility.Collapsed } };
                t.B = RowBtn("Install", () => { if (_toolBusy == i) _toolCancel = true; else if (_toolBusy == null && t.Run != null) t.Run(); });
                t.R = MakeRow("\uE73E", id == "ytdlp" ? "yt-dlp" : id == "ffmpeg" ? "FFmpeg" : id == "ffprobe" ? "FFprobe" : "JavaScript runtime", "", t.B);
                t.R.Text.Children.Insert(2, t.Bar);
                _toolRows[i] = t;
                AddRow(card, t.R);
            }
            SRow gpu = MakeRow("\uE7F4", "Graphics card", GpuLine(), null);
            _gpuText = gpu.Sub;
            AddRow(card, gpu);
            if (Tools.HasFfmpeg) Encoders.DetectAsync();
            AddRow(card, MakeRow("\uE721", "Look for them again", "After you moved or replaced one of these yourself.", RowBtn("Check again", () => { _winget = null; _toolError.Clear(); RelocateTools(); Toast("Looking for the programs again"); })));
            BuildSchemaSection("tools", "yt-dlp updates");
            BuildSchemaSection("tools", "Use other copies");
            UpdateToolRows();
        }

        TextBlock _gpuText;
        void UpdateGpuRow() { if (_gpuText != null) _gpuText.Text = GpuLine(); }

        static string GpuLine()
        {
            if (!Encoders.Detected) return Tools.HasFfmpeg ? "Checking what it can encode…" : "Checked once FFmpeg is installed.";
            string v = string.Join(", ", Encoders.GpuVendors.Select(Encoders.VendorLabel));
            return v.Length > 0 ? v + " encoding is available for conversions." : "No hardware encoding found. Conversions use the CPU.";
        }

        static bool FromWinget(string path) { return path != null && path.IndexOf("\\WinGet\\", StringComparison.OrdinalIgnoreCase) >= 0; }

        void UpdateToolRows()
        {
            if (_toolRows.Count == 0) return;
            UpdateGpuRow();
            if (Tools.HasFfmpeg) Encoders.DetectAsync();
            string js = Tools.JsRuntimeName(), jsPath = js == "Deno" ? Tools.Deno : js == "Node.js" ? Tools.Node : js == "Bun" ? Tools.Bun : null;
            SetToolRow("ytdlp", Tools.YtDlp, Tools.YtDlpVersion, "Missing. SOURDOH can't download without it.", true,
                () => { if (Tools.HasYtDlp) RunTool("ytdlp", "Looking for a new version…", UpdateYtDlp); else RunTool("ytdlp", "Downloading from GitHub…", InstallYtDlp); });
            SetToolRow("ffmpeg", Tools.Ffmpeg, Regex.Replace(Tools.FfmpegVersion, @"^(\d+(?:\.\d+)*)-.*$", "$1"), "Missing. It joins picture and sound, makes MP3s and runs the converter.", FromWinget(Tools.Ffmpeg), () => Winget("ffmpeg", "Gyan.FFmpeg"));
            SetToolRow("ffprobe", Tools.Ffprobe, "", "Missing. The converter needs it; it comes with FFmpeg.", false, () => Winget("ffprobe", "Gyan.FFmpeg"));
            SetToolRow("js", jsPath, "", js.Contains("not found") ? js.Replace(" (not found)", "") + " isn't here. YouTube downloads need a runtime." : js == "none" ? "Switched off below. YouTube downloads may fail." : "Missing. YouTube downloads need Deno, Node.js or Bun.",
                js == "Deno" && FromWinget(Tools.Deno), () => Winget("js", "DenoLand.Deno"));
            if (Tools.HasFfmpeg && Tools.Ffprobe != null && string.Equals(Path.GetDirectoryName(Tools.Ffprobe), Tools.FfmpegDir, StringComparison.OrdinalIgnoreCase) && _toolBusy != "ffprobe") _toolRows["ffprobe"].R.Hint("In the same folder as FFmpeg.");
            if (jsPath != null && _toolBusy != "js") _toolRows["js"].R.Hint(js + "  ·  " + Place(jsPath));
            if (js == "none") _toolRows["js"].B.Visibility = Visibility.Collapsed;
        }

        static string Place(string path) { return Tools.Bundled(path) ? "Comes with SOURDOH" : path; }

        void SetToolRow(string id, string path, string version, string missing, bool canUpdate, Action run)
        {
            ToolRow t = _toolRows[id];
            bool busy = _toolBusy == id, ok = path != null;
            t.Run = run;
            t.R.Icon.Text = ok ? "\uE73E" : "\uE7BA";
            Res(t.R.Icon, TextBlock.ForegroundProperty, ok ? "Ok" : "Warn");
            t.R.Hint(busy ? _toolText : ok ? (version.Length > 0 ? version + "  ·  " : "") + Place(path) : missing);
            string err; _toolError.TryGetValue(id, out err);
            t.R.Error(busy ? null : err ?? (id == "ytdlp" && ok ? Tools.YtDlpProblem : null));
            t.Bar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            t.Bar.IsIndeterminate = busy && _toolPct < 0;
            if (_toolPct >= 0) t.Bar.Value = _toolPct;
            string label = ok ? "Update" : "Install";
            t.B.Style = (Style)Br(ok ? "RowButton" : "RowPrimary");
            bool stop = busy && id == "ytdlp" && !ok;       // a download can be stopped; an installer or yt-dlp's own update can't
            t.B.Content = stop ? "Cancel" : busy ? (ok ? "Updating…" : "Installing…") : label;
            t.B.IsEnabled = _toolBusy == null || stop && !_toolCancel;
            t.B.Visibility = ok && !canUpdate ? Visibility.Collapsed : Visibility.Visible;
            t.B.ToolTip = null;
            AutomationProperties.SetName(t.B, label + " " + t.R.Title.Text);
        }

        void Winget(string id, string package)
        {
            if (!HasWinget)
            {
                _toolError[id] = "Windows' installer (winget) is missing, so SOURDOH can't install this. Its download page is open in your browser.";
                Shell.Open(package == "DenoLand.Deno" ? "https://deno.com" : "https://ffmpeg.org/download.html");
                UpdateToolRows(); return;
            }
            bool had = id == "ffmpeg" ? Tools.HasFfmpeg : id == "ffprobe" ? Tools.Ffprobe != null : Tools.Deno != null;
            RunTool(id, "Starting…", line =>
            {
                string last = "";
                RunResult r = Tools.WingetInstall(package, l => { string c = CleanLine(l); if (c != null) { last = c; line(c); } });
                if (id != "js") Encoders.Reset();
                bool there = id == "ffmpeg" ? Tools.HasFfmpeg : id == "ffprobe" ? Tools.Ffprobe != null : Tools.Deno != null;
                // winget's codes for "nothing newer" and "already installed"
                if (r.ExitCode == 0 || r.ExitCode == unchecked((int)0x8A15002B) || r.ExitCode == unchecked((int)0x8A150061))
                    return there ? null : "It was installed, but SOURDOH can't find it. Restart SOURDOH, or pick the file below.";
                return (r.TimedOut ? "This took too long and was stopped." : r.StdErr.Length > 0 ? r.StdErr : last.Length > 0 ? last : "The installer stopped with code " + r.ExitCode + ".") + (had && there ? " The version you have still works." : "");
            });
        }

        static string InstallYtDlp(Action<string> line)
        {
            if (Tools.DownloadYtdlp(line, () => _toolCancel)) return null;
            return _toolCancel ? "" : !string.IsNullOrEmpty(Tools.DownloadError) ? Tools.DownloadError : "The download failed. Check your connection.";
        }

        static string UpdateYtDlp(Action<string> line)
        {
            string err = null;
            RunResult r = Tools.UpdateYtdlp(l => { string c = CleanLine(l); if (c == null) return; if (c.StartsWith("ERROR", StringComparison.OrdinalIgnoreCase)) err = c.Substring(c.IndexOf(' ') + 1); else line(c); });
            if (r.ExitCode == 0) return null;
            return err ?? (r.TimedOut ? "This took too long and was stopped." : r.StdErr.Length > 0 ? r.StdErr : "The update stopped with code " + r.ExitCode + ".");
        }

        // installers draw bars and spinners into their output: keep only readable lines
        internal static string CleanLine(string l)
        {
            l = Regex.Replace(l ?? "", @"\x1B\[[0-9;?]*[A-Za-z]", "").Trim();
            int cr = l.LastIndexOf('\r'); if (cr >= 0) l = l.Substring(cr + 1).Trim();
            l = Regex.Replace(l, "[\u2580-\u259F]+", "").Trim();
            return l.Length < 3 || !l.Any(char.IsLetterOrDigit) ? null : l;
        }

        internal static double PercentOf(string l)
        {
            Match m = Regex.Match(l, @"(\d{1,3}(?:\.\d+)?)\s*%");
            if (m.Success) return Math.Min(100, U.ToNum(m.Groups[1].Value));
            m = Regex.Match(l, @"([\d.]+)\s*([KMG]?)B\s*/\s*([\d.]+)\s*([KMG]?)B");
            if (!m.Success) return -1;
            Func<string, double> f = u => u == "G" ? 1048576 : u == "M" ? 1024 : u == "K" ? 1 : 1 / 1024.0;
            double all = U.ToNum(m.Groups[3].Value) * f(m.Groups[4].Value);
            return all <= 0 ? -1 : Math.Min(100, 100 * U.ToNum(m.Groups[1].Value) * f(m.Groups[2].Value) / all);
        }

        static void ToolsPageChanged() { if (AppCore.Main != null) AppCore.Main.UpdateToolRows(); }

        // runs work off the UI thread; it returns null when it went well, otherwise what went wrong
        void RunTool(string id, string start, Func<Action<string>, string> work)
        {
            if (_toolBusy != null) return;
            if (Downloads.Count("running") > 0 || Converter.Running > 0) { _toolError[id] = "Something is still running. Try again when it has finished."; UpdateToolRows(); return; }
            _toolCancel = false; _toolBusy = id; _toolText = start; _toolPct = -1; _toolError.Remove(id);
            string name = _toolRows[id].R.Title.Text, before = id == "ytdlp" ? Tools.YtDlpVersion : "";
            UpdateToolRows();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err;
                try
                {
                    err = work(l =>
                    {
                        Log.Write(name + ": " + l);
                        UiThread.Post(() => { if (_toolBusy != id) return; _toolText = l; double p = PercentOf(l); _toolPct = p; ToolsPageChanged(); });
                    });
                }
                catch (Exception ex) { err = ex.Message; }
                if (err != null) Log.Write(name + ": " + err, "warn");
                UiThread.Post(() =>
                {
                    _toolBusy = null;
                    if (!string.IsNullOrEmpty(err)) _toolError[id] = err;        // "": cancelled
                    Conf.SaveSoon();
                    ToolsPageChanged();
                    if (AppCore.Main != null && err == null) AppCore.Main.Toast(before.Length > 0 && before == Tools.YtDlpVersion ? "yt-dlp is already the newest version" : name + " is ready", 4000);
                });
            });
        }

        static void RelocateTools()
        {
            Encoders.Reset();
            ThreadPool.QueueUserWorkItem(_ => { try { Tools.Locate(); Tools.LoadVersionsAsync(); } catch (Exception ex) { Log.Write("Looking for the tools: " + ex.Message, "warn"); } });
        }

        // ---------------------------------------------------------------- Performance / Advanced extras
        void BuildMemoryRow()
        {
            StackPanel card = Sec("Memory");
            SRow m = MakeRow("\uE950", "In use now", "", RowBtn("Free memory", () => { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); Native.TrimMemory(); UpdateMemoryReadout(); }));
            _memText = m.Sub;
            m.Sub.Visibility = Visibility.Visible;
            AddRow(card, m);
            UpdateMemoryReadout();
        }

        void UpdateMemoryReadout()
        {
            if (_memText == null) return;
            try { using (Process p = Process.GetCurrentProcess()) { string t = U.FormatBytes(p.WorkingSet64) + ", with the window open"; if (_memText.Text != t) _memText.Text = t; } }
            catch { }
        }

        void BuildSettingsFileRows()
        {
            StackPanel c = Sec("Settings file");
            AddRow(c, MakeRow("\uEDE1", "Export settings", "One file with every setting, preset and shortcut.", RowBtn("Export…", ExportSettings)));
            AddRow(c, MakeRow("\uE8B5", "Import settings", "Replaces the settings you have now. A copy of them is kept in the data folder.", RowBtn("Import…", ImportSettings)));
            AddRow(c, MakeRow("\uE777", "Reset all settings", "Your queue, history and files stay.", RowBtn("Reset…", ResetSettings)));
        }

        void ExportSettings()
        {
            Microsoft.Win32.SaveFileDialog d = new Microsoft.Win32.SaveFileDialog { FileName = "sourdoh-settings.json", Filter = "JSON|*.json" };
            if (d.ShowDialog(W) != true) return;
            try { Conf.Save(); File.Copy(AppPaths.SettingsFile, d.FileName, true); Toast("Settings exported"); }
            catch (Exception ex) { Toast("Export failed: " + ex.Message, 5000); }
        }

        void ImportSettings()
        {
            Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog { Filter = "JSON|*.json" };
            if (d.ShowDialog(W) != true) return;
            try
            {
                if (!IsSettingsFile(File.ReadAllText(d.FileName))) throw new FormatException("this isn't a SOURDOH settings file.");
                Conf.Save(); File.Copy(AppPaths.SettingsFile, AppPaths.SettingsFile + ".before-import", true);
                File.Copy(d.FileName, AppPaths.SettingsFile, true);
                Conf.Load(); ApplyEverything(); Toast(Conf.Problem ?? "Settings imported", Conf.Problem != null ? 8000 : 3200);
            }
            catch (Exception ex) { Toast("Import failed: " + ex.Message, 5000); }
        }

        // any JSON object would load as "all defaults", so ask for sections only SOURDOH writes
        internal static bool IsSettingsFile(string json)
        {
            Hash h; try { h = Json.Parse(json) as Hash; } catch { return false; }
            return h != null && new[] { "General", "Download", "Network", "UI" }.Count(k => h.ContainsKey(k) && h[k] is Hash) >= 3;
        }

        void ResetSettings()
        {
            if (Ask("Reset all settings?", "Settings, presets, converter setups and shortcuts go back to their defaults. Your queue, history and files stay. A copy of the settings is kept in the data folder.", new[] { "Reset", "Cancel" }) != "Reset") return;
            Conf.Save(); try { File.Copy(AppPaths.SettingsFile, AppPaths.SettingsFile + ".before-reset", true); File.Delete(AppPaths.SettingsFile); } catch { }
            Conf.Load(); Conf.Save(); ApplyEverything(); Toast("Settings reset");
        }

        void ApplyEverything()
        {
            _pendingEdit = null;
            Tools.Locate(); Tools.LoadVersionsAsync(); Encoders.Reset();
            AppCore.ApplyIntegration(); AppCore.RegisterGlobalHotkeys(); AppCore.ApplyClipboardWatch(); Bridge.Start(); Downloads.UpdateTickerInterval();
            Disp().BeginInvoke(new Action(() => AppCore.ReloadMain("settings")));
        }

        // ---------------------------------------------------------------- About
        static string InstallState { get { return AppPaths.Installed ? "Installed" : "Not installed"; } }

        const string Online = "\uE8A7";         // the button opens a web page

        // icon and text of a button; an icon that says "opens a web page" stands behind the text
        static void Label(Button b, string text, string icon = null)
        {
            TextBlock t = new TextBlock { Text = text };
            if (icon == null) b.Content = text;
            else
            {
                TextBlock i = new TextBlock { Text = icon, Style = (Style)Br("Ico"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
                bool after = icon == Online;
                i.Margin = after ? T(8, 1, 0, 0) : T(0, 1, 8, 0);
                StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(after ? t : i); sp.Children.Add(after ? i : t);
                b.Content = sp;
            }
            AutomationProperties.SetName(b, text);
        }

        Button LabelBtn(string text, string icon, Action click, string name = null)
        {
            Button b = RowBtn(text, click);
            Label(b, text, icon);
            if (name != null) AutomationProperties.SetName(b, name);
            return b;
        }

        // logo, name and one line; the coffee button sits on the right, or under the text where there's no room
        Border AboutHero()
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition()); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.Children.Add(Res(new Image { Width = 72, Height = 72, Margin = T(0, 0, 24, 0) }, Image.SourceProperty, "Logo"));
            StackPanel names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = T(0, 0, 16, 0) };
            names.Children.Add(new TextBlock { Text = "SOURDOH", FontSize = 20, FontWeight = FontWeights.SemiBold });
            names.Children.Add(new TextBlock { Text = "by Suraj.az", FontSize = 14, Margin = T(0, 2, 0, 0) });
            names.Children.Add(new TextBlock { Text = "Download video and audio, and convert media files", Style = (Style)Br("RowSub"), Margin = T(0, 6, 0, 0) });
            Grid.SetColumn(names, 1); g.Children.Add(names);
            Button coffee = new Button { Style = (Style)Br("Ghost"), Padding = T(0, 0, 0, 0), ToolTip = "Opens buymeacoffee.com in your browser", Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
            using (Stream png = typeof(MainUi).Assembly.GetManifestResourceStream("coffee.png"))
                coffee.Content = new Image { Source = System.Windows.Media.Imaging.BitmapFrame.Create(png, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad), Width = 180, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode((Image)coffee.Content, BitmapScalingMode.HighQuality);
            AutomationProperties.SetName(coffee, "Buy me a coffee");
            coffee.Click += (s, e) => Shell.Open(Updates.Coffee);
            Grid.SetColumn(coffee, 2); g.Children.Add(coffee);
            g.SizeChanged += (s, e) =>
            {
                bool under = g.ActualWidth < 500;
                if (!e.WidthChanged || Grid.GetRow(coffee) == (under ? 1 : 0)) return;
                Grid.SetRow(coffee, under ? 1 : 0); Grid.SetColumn(coffee, under ? 1 : 2);
                coffee.HorizontalAlignment = under ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
                coffee.Margin = T(0, under ? 14 : 0, 0, 0);
            };
            return new Border { Style = (Style)Br("CardBorder"), Padding = T(28, 26, 24, 26), Child = g };
        }

        void BuildAboutPage()
        {
            setPanel.Children.Add(AboutHero());

            StackPanel c = Sec("Updates");
            _upGo = RowBtn("Check for updates", UpdateButton);
            _upRow = MakeRow("\uE895", "", "", _upGo);
            _upBar = new ProgressBar { Height = 3, Margin = T(0, 8, 16, 2), Visibility = Visibility.Collapsed };
            _upRow.Text.Children.Insert(2, _upBar);
            AddRow(c, _upRow);
            Button copy = null;
            copy = LabelBtn("Copy version", "\uE8C8", () =>
            {
                AppCore.SetClipboard(VersionText());
                Label(copy, "Copied", "\uE73E");
                DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
                t.Tick += (s, e) => { t.Stop(); Label(copy, "Copy version", "\uE8C8"); };
                t.Start();
            });
            AddRow(c, MakeRow("\uE946", "Version " + AppPaths.Version, "Copies it with the versions of yt-dlp, FFmpeg and Windows, for a problem report.", copy));
            _upNews = RowBtn("Changelog", () => { if (Updates.Version.Length > 0) Shell.Open(Updates.Project + "/releases/tag/v" + Updates.Version); else ShowSettingsPage("changelog"); });
            _upNewsRow = MakeRow("\uE81C", "", "", _upNews);
            AddRow(c, _upNewsRow);
            if (Updates.Supported && Updates.CanInstall)
            {
                AddRow(c, ScheduleRow());
                AddRow(c, SettingRow(new SDef { Page = "about", Section = "Updates", Path = "Updates.Install", Kind = "bool", Icon = "\uE896", Label = "Install updates automatically", Needs = "Updates.Auto",
                    Hint = "SOURDOH waits until its window is closed and nothing is running.", After = Updates.ScheduleChanged }));
            }

            c = Sec("Help");
            _guideBtn = RowBtn("Open Guide", () => ShowSettingsPage("guide"));
            AddRow(c, MakeRow("\uE82D", "Guide", "Shortcuts, tips, and what to try when a download fails.", _guideBtn));

            c = Sec("Source code");
            AddRow(c, MakeRow("\uE943", "SOURDOH on GitHub", "Free and open source under the GNU General Public License v3.0.", LabelBtn("Open GitHub", Online, () => Shell.Open(Updates.Project))));
            AddRow(c, MakeRow("\uEBE8", "Report a problem", "Opens a new issue on GitHub. Nothing is sent until you submit it.", LabelBtn("New issue", Online, () => Shell.Open(Updates.Project + "/issues/new"))));

            c = Sec("Troubleshooting");
            AddRow(c, MakeRow("\uE90F", "Updates & tools", "Check yt-dlp, FFmpeg and the JavaScript runtime.", RowBtn("Open", () => ShowSettingsPage("tools"), "Open Updates & tools")));
            AddRow(c, MakeRow("\uE9F9", "Log folder", AppPaths.Logs, RowBtn("Open folder", () => Shell.Open(AppPaths.Logs), "Open log folder")));
            AddRow(c, MakeRow("\uE8B7", "Settings, queue and history", AppPaths.Data, RowBtn("Open folder", () => Shell.Open(AppPaths.Data), "Open data folder")));
            AddRow(c, MakeRow("\uE777", "Reset all settings", "Every setting goes back to its default. Your queue, history and files stay.", RowBtn("Reset…", ResetSettings, "Reset all settings")));
            if (AppPaths.Installed) AddRow(c, MakeRow("\uE74D", "Uninstall SOURDOH", "Files you downloaded stay where they are.", RowBtn("Uninstall…", () => RunSelf("--uninstall"), "Uninstall SOURDOH")));

            c = Sec("Built on");
            string lic = Path.Combine(AppPaths.ExeDir, "licenses");
            bool here = Directory.Exists(lic);
            AddRow(c, MakeRow("\uE8F1", "yt-dlp, FFmpeg and Deno", "These free programs come with SOURDOH and do much of the work. Each keeps its own license.",
                LabelBtn("Licenses", here ? null : Online, () => Shell.Open(here ? lic : Updates.Project + "/blob/main/THIRD-PARTY.md"))));
            UpdateAboutPage();
        }

        // one list for two settings: whether (Updates.Auto) and how often (Updates.Every)
        SRow ScheduleRow()
        {
            SDef auto = new SDef { Path = "Updates.Auto", Kind = "bool", After = Updates.ScheduleChanged }, every = new SDef { Path = "Updates.Every", Kind = "choice" };
            _upEvery = Calm(new ComboBox { Width = 148 });       // as wide as the buttons above it
            Cb.Fill(_upEvery, "off", "Off", "day", "Daily", "week", "Weekly", "month", "Monthly");
            Cb.Sel(_upEvery, U.ToBool(Get(auto.Path)) ? U.Str(Get(every.Path)) : "off");
            AutomationProperties.SetName(_upEvery, "Check for updates automatically");
            _upEvery.SelectionChanged += (s, e) =>
            {
                string v = Cb.Val(_upEvery); bool on = v != "off", was = U.ToBool(Get(auto.Path));
                if (on) Put(every, v);
                if (on != was) Put(auto, on); else Updates.ScheduleChanged();      // the row below comes and goes with it
            };
            return MakeRow("\uE895", "Check for updates automatically", "SOURDOH only asks GitHub for the newest version number.", _upEvery);
        }

        SRow _upRow, _upNewsRow; Button _upGo, _upNews, _guideBtn; ProgressBar _upBar; ComboBox _upEvery;
        RadioButton _aboutNav; System.Windows.Shapes.Ellipse _aboutDot;

        internal void OpenSettingsPage(string page) { ShowSettingsPage(page); }

        void UpdateButton()
        {
            bool newer = Updates.Version.Length > 0;
            if (Updates.Step != UpdateStep.Idle) { Updates.Cancel(); return; }
            if (!Updates.Supported) { Shell.Open(Updates.Project + "/releases"); return; }
            if (!newer || Updates.Error.Length > 0 && !Updates.Updating) { Updates.Check(false); return; }
            if (!Updates.CanInstall) { Shell.Open(Updates.Project + "/releases/tag/v" + Updates.Version); return; }
            int conv = Converter.Running;
            if (conv > 0 && Ask("Update now?", "SOURDOH restarts for the update, and that stops " + (conv == 1 ? "the running conversion" : conv + " running conversions") + ". Downloads go on where they stopped, and the files stay in the converter's list.", new[] { "Update now", "Not now" }) != "Update now") return;
            Updates.Install(false);
        }

        // what is known about updates: the dot in the navigation and, on the About page, the status with the one thing to do about it
        internal void UpdateAboutPage()
        {
            Updates.Load();
            bool newer = Updates.Version.Length > 0;
            if (_aboutDot != null) { Show(_aboutDot, newer); AutomationProperties.SetName(_aboutNav, newer ? "About, an update is available" : "About"); }
            if (_upRow == null) return;
            UpdateStep st = Updates.Step;
            bool busy = st != UpdateStep.Idle, load = st == UpdateStep.Downloading && Updates.Done > 0 && Updates.Size > 0, failed = !busy && Updates.Error.Length > 0, sup = Updates.Supported, primary = false;
            string last = Updates.LastCheck(), name = "SOURDOH " + Updates.Version, size = Updates.Size > 0 ? U.FormatBytes(Updates.Size) : "", icon, title, sub, label, mark = null;
            const string restart = "SOURDOH closes for a moment and opens again when it's done.";
            if (!sup) { icon = "\uE896"; title = "New versions"; sub = "This build doesn't update itself. New versions are published on GitHub."; label = "Releases"; mark = Online; }
            else if (st == UpdateStep.Checking) { icon = "\uE895"; title = "Checking for updates…"; sub = last.Length > 0 ? last : "Asking GitHub for the newest version."; label = "Cancel"; }
            else if (st == UpdateStep.Downloading) { icon = "\uE896"; title = "Downloading " + (newer ? name : "the update"); sub = load ? U.FormatBytes(Updates.Done) + " of " + size : "Connecting to GitHub…"; label = "Cancel"; }
            else if (st == UpdateStep.Installing) { icon = "\uE896"; title = "Installing " + name; sub = restart; label = "Cancel"; }
            else if (failed) { icon = "\uE783"; title = Updates.Updating ? "Couldn't update SOURDOH" : "Couldn't check for updates"; sub = Updates.Error; label = "Try again"; }
            else if (newer && Updates.CanInstall) { icon = "\uE896"; title = name + " is available"; sub = (size.Length > 0 ? size + ". " : "") + restart; label = "Update now"; primary = true; }
            else if (newer) { icon = "\uE896"; title = name + " is available"; sub = "This copy isn't installed. Get the new version from GitHub."; label = "Download"; mark = Online; primary = true; }
            else if (last.Length > 0) { icon = "\uE73E"; title = "SOURDOH is up to date"; sub = last; label = "Check for updates"; }
            else { icon = "\uE895"; title = "Look for a new version"; sub = "SOURDOH hasn't checked yet."; label = "Check for updates"; }
            Set(_upRow.Icon, icon); Set(_upRow.Title, title); _upRow.Hint(sub);
            Show(_upBar, busy);
            _upBar.IsIndeterminate = busy && !load;
            if (load) _upBar.Value = 100.0 * Updates.Done / Updates.Size;
            if (AutomationProperties.GetName(_upGo) != label || !(_upGo.Content is string) != (mark != null)) Label(_upGo, label, mark);
            _upGo.Style = (Style)Br(primary ? "RowPrimary" : "RowButton");
            Show(_upGo, st != UpdateStep.Installing);
            Set(_upNewsRow.Title, "What's new in " + (newer ? Updates.Version : AppPaths.Version));
            _upNewsRow.Hint(newer ? "See what changed before you update." : "See what changed in each version.");
            if (_upNews.Content is string != !newer) Label(_upNews, "Changelog", newer ? Online : null);
            _guideBtn.Style = (Style)Br(primary ? "RowButton" : "RowPrimary");      // one button on the page stands out
        }

        static string VersionText()
        {
            return "SOURDOH " + AppPaths.Version + " (" + InstallState.ToLowerInvariant() + ")\r\nyt-dlp " + (Tools.HasYtDlp ? Tools.YtDlpVersion : "not installed") + "\r\nFFmpeg " + (Tools.HasFfmpeg ? Tools.FfmpegVersion : "not installed") +
                "\r\nJavaScript runtime: " + Tools.JsRuntimeName() + "\r\nWindows " + Environment.OSVersion.Version;
        }

        void RunSelf(string arg)
        {
            try { Process.Start(AppPaths.Exe, arg); } catch (Exception ex) { Toast("This couldn't be started: " + ex.Message, 5000); }
        }
    }
}
