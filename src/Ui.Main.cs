using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace SOURDOH
{
    [AttributeUsage(AttributeTargets.Field)] public class XAttribute : Attribute { }

    // embedded XAML
    public static class UiRes
    {
        public static string Text(string name)
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (StreamReader r = new StreamReader(s)) return r.ReadToEnd();
        }

        static ResourceDictionary _theme;
        public static void Load(Application app)
        {
            ResourceDictionary d = (ResourceDictionary)XamlReader.Parse(Themes.ThemeXaml(Text("Theme.xaml"), Conf.S.H("UI").S("Animations")));
            if (_theme != null) app.Resources.MergedDictionaries.Remove(_theme);
            app.Resources.MergedDictionaries.Add(d);
            _theme = d;
        }

        public static T Parse<T>(string name) where T : class { return XamlReader.Parse(Text(name)) as T; }
    }

    public partial class MainUi
    {
        public Window W;
        bool _forceClose, _loading = true, _toTray, _wasMaximized, _corePending;
        DispatcherTimer _toastTimer, _statusTimer;
        string _page = "download";

        [X] Grid navArea, root, scaleRoot, pages, pageDownload, pageQueue, pageConvert, pageHistory, pageSettings;
        [X] RadioButton navDownload, navQueue, navConvert, navHistory, navSettings;
        [X] Border queueBadge, convBadge, toast, dropOverlay;
        [X] TextBlock queueBadgeText, convBadgeText, txtToolsPill, txtStatus, txtStatusRight, txtToast, txtDrop;
        [X] Button btnToolsPill, btnStatus;
        [X] Ellipse toolsDot, statusDot;
        [X] ProgressBar statusBar;

        public MainUi()
        {
            W = UiRes.Parse<Window>("Main.xaml");
            Bind(this, W);
            W.Icon = Themes.LogoBitmap(64, (ImageSource)Application.Current.Resources["Logo"]);
            ApplyScale();
            RestoreWindowState();
            W.SourceInitialized += (s, e) => StyleTitle();
            W.Closing += OnClosing;
            W.Closed += OnClosed;
            W.StateChanged += (s, e) =>
            {
                if (W.WindowState != WindowState.Minimized) _wasMaximized = W.WindowState == WindowState.Maximized;
                else if (Conf.S.H("General").B("MinimizeToTray")) HideToTray();
            };
            W.PreviewKeyDown += OnPreviewKeyDown;
            W.DragEnter += OnDragOver; W.DragOver += OnDragOver; W.DragLeave += OnDragLeave; W.Drop += OnDrop;
            W.Activated += (s, e) => { if (_page == "history") RefreshHistoryMissing(); };

            foreach (RadioButton rb in new[] { navDownload, navQueue, navConvert, navHistory, navSettings })
                rb.Checked += (s, e) => { if (!_loading && !_navQuiet) ShowPage(PageOf((RadioButton)s)); };
            btnStatus.Click += (s, e) => GoTo(_statusPage);
            _navMark = new NavMark(navArea, false);
            foreach (string p in PageNames) _navMark.Follow(NavOf(p));
            W.ContentRendered += (s, e) => WarmPages();
            btnToolsPill.Click += (s, e) => { if (!Tools.HasYtDlp) GoTo("download"); else { GoTo("settings"); ShowSettingsPage("tools"); } };   // the Download page installs yt-dlp in place

            InitDownload();
            InitQueue();
            InitConvert();
            InitHistory();
            InitSettings();
            UpdateHotkeyMap();

            Downloads.Changed += OnCoreChanged;
            Converter.Changed += OnCoreChanged;
            Tools.Changed += OnToolsChanged;
            Bridge.StateChanged += OnBridgeChanged;
            Encoders.Ready += OnEncodersReady;
            Converter.Probed += OnConvProbed;

            _statusTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
            _statusTimer.Tick += (s, e) => UpdateStatus();

            OnToolsChanged();
            OnCoreChanged();
            string last = Conf.S.H("UI").S("LastPage");
            _loading = false;
            GoTo(last == "settings" || last == "guide" || last.Length == 0 ? "download" : last);
            NameControls(W);
        }

        // screen readers: an icon button is read by its tooltip, a field by the label above it
        internal static void NameControls(DependencyObject parent)
        {
            string label = null;
            foreach (object o in LogicalTreeHelper.GetChildren(parent))
            {
                FrameworkElement el = o as FrameworkElement;
                if (el == null) continue;
                TextBlock t = el as TextBlock;
                if (t != null) { if (t.Text.Length > 1) label = t.Text; continue; }
                if (AutomationProperties.GetName(el).Length == 0)
                {
                    Button b = el as Button;
                    string glyph = b == null ? null : b.Content as string, tip = el.ToolTip as string;
                    if (glyph != null && glyph.Length == 1 && tip != null) AutomationProperties.SetName(el, tip.Split(new[] { "   (" }, StringSplitOptions.None)[0]);
                    else if (label != null && (el is ComboBox || el is TextBox || el is Slider)) AutomationProperties.SetName(el, label);
                }
                NameControls(el);
            }
        }

        // binds [X] fields to the named elements of the loaded XAML
        static void Bind(object target, FrameworkElement rootEl)
        {
            foreach (FieldInfo f in target.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
            {
                if (f.GetCustomAttributes(typeof(XAttribute), false).Length == 0) continue;
                object o = rootEl.FindName(f.Name);
                if (o == null) throw new InvalidOperationException("XAML element '" + f.Name + "' is missing.");
                f.SetValue(target, o);
            }
        }

        public static Thickness T(double l, double t, double r, double b) { return new Thickness(l, t, r, b); }
        public static object Br(string key) { return Application.Current.TryFindResource(key); }

        // ---------------------------------------------------------------- window lifecycle
        public bool IsVisibleAndActive { get { return W != null && W.IsVisible && W.WindowState != WindowState.Minimized && W.IsActive; } }

        public void ShowAndActivate()
        {
            if (!W.IsVisible) W.Show();
            if (W.WindowState == WindowState.Minimized) W.WindowState = _wasMaximized ? WindowState.Maximized : WindowState.Normal;
            W.Activate();
            IntPtr h = new WindowInteropHelper(W).Handle;
            if (h != IntPtr.Zero) Native.ForceForeground(h);
            if (!W.IsActive) { W.Topmost = true; W.Topmost = false; W.Activate(); }
            if (!_statusTimer.IsEnabled) _statusTimer.Start();
        }

        public void HideToTray()
        {
            SaveWindowState();
            MaybeTrayHint();
            if (Conf.S.H("General").B("ReleaseMemory")) { _toTray = true; W.Close(); }   // even when the X button is set to exit
            else { W.Hide(); _statusTimer.Stop(); }
        }

        void MaybeTrayHint()
        {
            Hash g = Conf.S.H("General");
            if (g.B("TrayHintShown")) return;
            g["TrayHintShown"] = true; Conf.SaveSoon();
            AppCore.Notify("SOURDOH is still running", "It waits in the tray, using almost no resources. Right-click the tray icon to exit.", false, null, null, false);
        }

        public void ForceClose() { _forceClose = true; try { W.Close(); } catch { } }

        void OnClosing(object s, System.ComponentModel.CancelEventArgs e)
        {
            if (_forceClose || _toTray || AppCore.Exiting) return;
            SaveWindowState();
            Hash g = Conf.S.H("General");
            if (!g.B("CloseToTray")) { e.Cancel = true; Disp().BeginInvoke(new Action(() => AppCore.Exit(false))); return; }
            MaybeTrayHint();
            if (!g.B("ReleaseMemory")) { e.Cancel = true; W.Hide(); _statusTimer.Stop(); }
        }

        void OnClosed(object s, EventArgs e)
        {
            _statusTimer.Stop();
            if (_toastTimer != null) _toastTimer.Stop();
            if (_warmTimer != null) _warmTimer.Stop();
            Downloads.Changed -= OnCoreChanged;
            Converter.Changed -= OnCoreChanged;
            Tools.Changed -= OnToolsChanged;
            Bridge.StateChanged -= OnBridgeChanged;
            Encoders.Ready -= OnEncodersReady;
            Converter.Probed -= OnConvProbed;
            Converter.Items.CollectionChanged -= OnConvCollection;   // this one kept every closed window in memory
            CleanupDownload();
            LetGo(lstQueue); LetGo(lstHistory);
            CleanupPages();
            W = null;   // late answers from worker threads check this
            AppCore.MainClosed();
        }

        // a view of one of the app's own lists stays subscribed to it, and with its filter keeps the closed window alive
        static void LetGo(ListBox lb)
        {
            CollectionView v = lb.ItemsSource as CollectionView;
            lb.ItemsSource = null;
            if (v == null) return;
            v.Filter = null;
            v.DetachFromSourceCollection();
        }

        static Dispatcher Disp() { return Application.Current.Dispatcher; }

        void StyleTitle()
        {
            try
            {
                IntPtr h = new WindowInteropHelper(W).Handle;
                ResourceDictionary r = Application.Current.Resources;
                Color panel = ((SolidColorBrush)r["Panel"]).Color, text = ((SolidColorBrush)r["Text"]).Color;
                bool dark = (panel.R * 0.3 + panel.G * 0.59 + panel.B * 0.11) < 128;
                Native.StyleTitleBar(h, panel.R + (panel.G << 8) + (panel.B << 16), text.R + (text.G << 8) + (text.B << 16), dark);
            }
            catch { }
        }

        public void OnThemeChanged()
        {
            StyleTitle();
            W.Icon = Themes.LogoBitmap(64, (ImageSource)Application.Current.Resources["Logo"]);
            if (_page == "settings") OnSettingsTheme();
        }

        public void ApplyScale()
        {
            double sc = Math.Max(0.8, Math.Min(1.6, Conf.S.H("UI").D("Scale", 1)));
            scaleRoot.LayoutTransform = Math.Abs(sc - 1) < 0.001 ? null : new ScaleTransform(sc, sc);
        }

        void RestoreWindowState()
        {
            Hash ui = Conf.S.H("UI");
            double x = ui.D("WinX", -99999), y = ui.D("WinY", -99999);
            bool first = x < -90000;   // never placed yet: the size from Main.xaml, as far as the screen allows
            double w = first ? W.Width : ui.D("WinW", W.Width), h = first ? W.Height : ui.D("WinH", W.Height);
            W.Width = Math.Max(W.MinWidth, Math.Min(w, first ? SystemParameters.WorkArea.Width - 40 : SystemParameters.VirtualScreenWidth));
            W.Height = Math.Max(W.MinHeight, Math.Min(h, first ? SystemParameters.WorkArea.Height - 40 : SystemParameters.VirtualScreenHeight));
            if (x > -10000 && y > -10000 && x < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 80 && y < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 60
                && x + W.Width > SystemParameters.VirtualScreenLeft + 80 && y > SystemParameters.VirtualScreenTop - 10)
            { W.WindowStartupLocation = WindowStartupLocation.Manual; W.Left = x; W.Top = y; }
            if (ui.B("Maximized")) { _wasMaximized = true; W.WindowState = WindowState.Maximized; }
        }

        public void SaveWindowState()
        {
            if (W == null) return;
            Hash ui = Conf.S.H("UI");
            Rect r = W.WindowState == WindowState.Normal ? new Rect(W.Left, W.Top, W.ActualWidth, W.ActualHeight) : W.RestoreBounds;
            if (r.Width > 100 && r.Height > 100 && !double.IsInfinity(r.Left)) { ui["WinX"] = r.Left; ui["WinY"] = r.Top; ui["WinW"] = r.Width; ui["WinH"] = r.Height; }
            ui["Maximized"] = W.WindowState == WindowState.Maximized || (W.WindowState == WindowState.Minimized && _wasMaximized);
            ui["LastPage"] = _page;
            Conf.SaveSoon();
        }

        // ---------------------------------------------------------------- navigation
        static readonly string[] PageNames = { "download", "queue", "convert", "history", "settings" };
        RadioButton NavOf(string p) { switch (p) { case "queue": return navQueue; case "convert": return navConvert; case "history": return navHistory; case "settings": return navSettings; } return navDownload; }
        bool _navQuiet;
        string PageOf(RadioButton rb) { return rb == navQueue ? "queue" : rb == navConvert ? "convert" : rb == navHistory ? "history" : rb == navSettings ? "settings" : "download"; }
        Grid PageGrid(string p) { switch (p) { case "queue": return pageQueue; case "convert": return pageConvert; case "history": return pageHistory; case "settings": return pageSettings; } return pageDownload; }

        public void GoTo(string page)
        {
            if (page == "guide")        // a page of the settings
            {
                if (_page == "settings") { ShowSettingsPage("guide"); return; }
                _setPage = "guide"; txtSetSearch.Clear(); page = "settings";
            }
            if (Array.IndexOf(PageNames, page) < 0) page = "download";
            RadioButton rb = NavOf(page);
            if (rb.IsChecked != true) { _navQuiet = true; rb.IsChecked = true; _navQuiet = false; }
            ShowPage(page);
        }

        NavMark _navMark;
        internal NavMark TestMark { get { return _navMark; } }
        internal NavMark TestSetMark { get { return _setMark; } }
        DispatcherTimer _warmTimer; int _switched;

        void ShowPage(string page)
        {
            bool other = PageGrid(page).Visibility != Visibility.Visible;
            _page = page; _switched = Environment.TickCount;
            foreach (string p in PageNames)
            {
                Grid g = PageGrid(p);
                if (p != page && g.Visibility == Visibility.Visible) Anim.Rest(g);
                g.Visibility = p == page ? Visibility.Visible : Visibility.Collapsed;
            }
            // the page is filled before anything moves
            if (page == "queue") OnQueueShown();
            UpdateToolsPill();
            Conf.S.H("UI")["LastPage"] = page;
            if (page == "convert") OnConvertShown();
            if (page == "history") OnHistoryShown();
            if (page == "settings") OnSettingsShown();
            if (page == "download") OnDownloadShown();
            Action mark = () => { if (W != null) _navMark.Go(NavOf(_page)); };
            if (other) Anim.Enter(PageGrid(page), 8, mark); else if (!Anim.Busy(PageGrid(page))) mark();
        }

        // The first layout of a page takes several times as long as later ones. While nothing else happens, the pages nobody has opened yet get
        // theirs, one at a time, so that opening them is as quick as going back to one.
        void WarmPages()
        {
            if (_warmTimer != null) return;
            Queue<string> todo = new Queue<string>(PageNames.Where(p => PageGrid(p).Visibility != Visibility.Visible));
            _warmTimer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromMilliseconds(350) };
            _warmTimer.Tick += (s, e) =>
            {
                if (W == null || todo.Count == 0) { _warmTimer.Stop(); return; }
                if (!W.IsVisible || W.WindowState == WindowState.Minimized || Environment.TickCount - _switched < 700 || Mouse.LeftButton == MouseButtonState.Pressed) return;
                string p = todo.Dequeue(); Grid g = PageGrid(p);
                if (g.Visibility != Visibility.Collapsed || g.IsMeasureValid && g.ActualWidth > 1) return;     // opened meanwhile
                if (p == "settings" && _builtPage == null && _setPage == "general") RebuildSettingsPage();
                g.Visibility = Visibility.Hidden;
                W.UpdateLayout();
                g.Visibility = Visibility.Collapsed;
            };
            _warmTimer.Start();
        }

        // ---------------------------------------------------------------- toasts and dialogs
        public void Toast(string msg, int ms = 3200)
        {
            if (Environment.GetEnvironmentVariable("SOURDOH_SHOT_DEMO") == "1") return;   // not in the way of a picture
            if (W == null) return;
            txtToast.Text = msg;
            toast.Visibility = Visibility.Visible;
            Anim.Enter(toast);
            if (_toastTimer == null)
            {
                _toastTimer = new DispatcherTimer();
                _toastTimer.Tick += (s, e) => { _toastTimer.Stop(); Anim.FadeOut(toast, () => toast.Visibility = Visibility.Collapsed); };
            }
            _toastTimer.Stop(); _toastTimer.Interval = TimeSpan.FromMilliseconds(ms); _toastTimer.Start();
        }

        Window MakeDialog(string title, string text, out StackPanel buttons, out TextBox input, out TextBox log)
        {
            Window d = UiRes.Parse<Window>("Dialog.xaml");
            ((TextBlock)d.FindName("dlgTitle")).Text = title; d.Title = title;
            d.MaxHeight = SystemParameters.WorkArea.Height; ((ScrollViewer)d.FindName("dlgScroll")).MaxHeight = Math.Max(120, SystemParameters.WorkArea.Height * 0.5);
            ((TextBlock)d.FindName("dlgText")).Text = text ?? "";
            if (string.IsNullOrEmpty(text)) ((ScrollViewer)d.FindName("dlgScroll")).Visibility = Visibility.Collapsed;
            buttons = (StackPanel)d.FindName("dlgButtons"); input = (TextBox)d.FindName("dlgInput"); log = (TextBox)d.FindName("dlgLog");
            if (W != null && W.IsVisible) d.Owner = W; else d.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            d.MouseLeftButtonDown += (s, e) => { try { d.DragMove(); } catch { } };
            Window dd = d;
            d.KeyDown += (s, e) => { if (e.Key == Key.Escape) dd.Close(); };
            double sc = Math.Max(0.8, Math.Min(1.6, Conf.S.H("UI").D("Scale", 1)));
            if (Math.Abs(sc - 1) > 0.001) ((FrameworkElement)d.Content).LayoutTransform = new ScaleTransform(sc, sc);
            return d;
        }

        public string Ask(string title, string text, string[] buttons)
        {
            StackPanel bp; TextBox inp, log;
            Window d = MakeDialog(title, text, out bp, out inp, out log);
            string result = null;
            for (int i = 0; i < buttons.Length; i++)
            {
                string label = buttons[i];
                Button b = new Button { Content = label, Margin = T(8, 0, 0, 0), Padding = T(16, 7, 16, 7), MinWidth = 84 };
                // a button that destroys something is red, and Enter means Cancel
                bool danger = label == "Delete" || label == "Remove" || label == "Clear" || label == "Reset";
                if (i == 0) { b.Style = (Style)Br(danger ? "Danger" : "Primary"); b.IsDefault = !danger; }
                if (i == buttons.Length - 1 && buttons.Length > 1) { b.IsCancel = true; if (buttons.Length == 2 && ((Button)bp.Children[0]).IsDefault == false) { b.IsDefault = true; d.Loaded += (s, e) => b.Focus(); } }
                b.Click += (s, e) => { result = label; d.Close(); };
                bp.Children.Add(b);
            }
            d.ShowDialog();
            return result;
        }

        public string Prompt(string title, string text, string initial)
        {
            StackPanel bp; TextBox inp, log;
            Window d = MakeDialog(title, text, out bp, out inp, out log);
            inp.Visibility = Visibility.Visible; inp.Text = initial ?? ""; inp.SelectAll();
            AutomationProperties.SetName(inp, title);
            string result = null;
            Button ok = new Button { Content = "OK", Style = (Style)Br("Primary"), Padding = T(16, 7, 16, 7), MinWidth = 84, IsDefault = true };
            Button cancel = new Button { Content = "Cancel", Margin = T(8, 0, 0, 0), Padding = T(16, 7, 16, 7), MinWidth = 84, IsCancel = true };
            ok.Click += (s, e) => { result = inp.Text; d.Close(); };
            cancel.Click += (s, e) => d.Close();
            bp.Children.Add(ok); bp.Children.Add(cancel);
            d.Loaded += (s, e) => inp.Focus();
            d.ShowDialog();
            return result;
        }

        public void ShowText(string title, string text, string sub = null)
        {
            StackPanel bp; TextBox inp, log;
            Window d = MakeDialog(title, sub, out bp, out inp, out log);
            d.Width = Math.Min(980, SystemParameters.WorkArea.Width - 40);
            log.Visibility = Visibility.Visible; log.Text = text; log.Height = Math.Max(200, Math.Min(460, SystemParameters.WorkArea.Height - 260));
            AutomationProperties.SetName(log, title);
            Button copy = new Button { Content = "Copy", Padding = T(16, 7, 16, 7), MinWidth = 84 };
            Button close = new Button { Content = "Close", Style = (Style)Br("Primary"), Margin = T(8, 0, 0, 0), Padding = T(16, 7, 16, 7), MinWidth = 84, IsCancel = true, IsDefault = true };
            copy.Click += (s, e) => { AppCore.SetClipboard(text); Toast("Copied"); };
            close.Click += (s, e) => d.Close();
            bp.Children.Add(copy); bp.Children.Add(close);
            d.Loaded += (s, e) => { log.ScrollToEnd(); };
            d.ShowDialog();
        }

        // ---------------------------------------------------------------- status bar, badges, tools pill
        // the engine reports every small step; the window catches up once per batch
        void OnCoreChanged()
        {
            if (_corePending) return;
            _corePending = true;
            Disp().BeginInvoke(new Action(() =>
            {
                _corePending = false;
                if (W == null) return;
                Badge(queueBadge, queueBadgeText, Downloads.Count("queued") + Downloads.Count("running"));
                Badge(convBadge, convBadgeText, Converter.Items.Count(i => i.Status == "queued" || i.Status == "running"));
                UpdateStatus();
                if (_page == "queue") UpdateQueueHeader();
                UpdateConvertButtons();
            }), DispatcherPriority.DataBind);
        }

        static void Badge(Border b, TextBlock t, int n)
        {
            Show(b, n > 0);
            if (n > 0) Set(t, n > 999 ? "999+" : n.ToString());
        }

        string _statusPage = "queue";

        // one short line at the right of the header, and the progress along its lower edge; both only while there is something to say
        void UpdateStatus()
        {
            if (W == null) return;
            int run = Downloads.Count("running"), wait = Downloads.Count("queued"), conv = Converter.Running, cq = Converter.Items.Count(i => i.Status == "queued");
            string hold = Shim.HoldReason, dot = "Accent", tip = "Show the queue";
            List<string> parts = new List<string>();
            if (run > 0) parts.Add("Downloading " + (QueueRun.Total > 1 ? Math.Min(QueueRun.Total, QueueRun.Ended + run) + " of " + QueueRun.Total : ""));
            else if (Downloads.QueuePaused) { parts.Add("Downloads paused"); dot = "Warn"; }
            else if (wait > 0 && !string.IsNullOrEmpty(hold)) { parts.Add(wait + " waiting"); dot = "Warn"; tip = hold; }
            else if (wait > 0) parts.Add(wait + " waiting");
            if (conv + cq > 0) { parts.Add("Converting" + (conv + cq > 1 ? " " + (conv + cq) : "")); if (conv > 0) dot = "Accent"; }
            _statusPage = run + wait > 0 || conv + cq == 0 ? "queue" : "convert";
            if (_statusPage == "convert") tip = "Show the converter";
            Show(btnStatus, parts.Count > 0);
            Set(txtStatus, string.Join("  ·  ", parts.Select(x => x.Trim())));
            if (!tip.Equals(btnStatus.ToolTip)) btnStatus.ToolTip = tip;
            statusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, dot);
            Set(txtStatusRight, run > 0 && QueueRun.Speed > 0 ? Fmt.Speed(QueueRun.Speed) : "");
            Show(txtStatusRight, txtStatusRight.Text.Length > 0);

            double p = run > 0 ? QueueRun.Progress : conv > 0 ? Converter.Items.Where(i => i.Status == "running").Average(i => i.Progress) : -1;
            Show(statusBar, p > 0);
            if (p > 0) statusBar.Value = p;
            if (_page == "settings" && _setPage == "performance") UpdateMemoryReadout();
            if (_page == "settings" && _setPage == "browser") UpdateContactLine();
        }

        // the Download page itself offers to install yt-dlp, so the button in the header only shows on the other pages
        void UpdateToolsPill()
        {
            bool yt = !Tools.HasYtDlp, ff = !Tools.HasFfmpeg;
            Show(btnToolsPill, yt ? _page != "download" : ff);
            Set(txtToolsPill, yt ? "Install yt-dlp" : "Install FFmpeg");
            toolsDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, yt ? "Err" : "Warn");
        }

        void OnToolsChanged()
        {
            UpdateToolsPill();
            OnDownloadToolsChanged();
            if (_page == "settings" && _setPage == "tools") UpdateToolRows();
        }

        void OnBridgeChanged() { if (_page == "settings" && _setPage == "browser") UpdateContactLine(); }

        // ---------------------------------------------------------------- drag & drop
        public static readonly string[] MediaExt = { ".mp4", ".mkv", ".webm", ".mov", ".avi", ".m4v", ".flv", ".wmv", ".ts", ".m2ts", ".mts", ".mpg", ".mpeg", ".3gp", ".ogv", ".gif",
                                              ".mp3", ".m4a", ".aac", ".opus", ".ogg", ".oga", ".flac", ".wav", ".wma", ".aiff", ".aif", ".alac", ".ac3", ".mka", ".weba",
                                              ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".tif", ".tiff", ".avif", ".heic", ".heif", ".jxl", ".jfif", ".tga", ".ico" };
        public static bool IsMedia(string f) { return MediaExt.Contains(Path.GetExtension(f).ToLowerInvariant()); }

        static string DropText(IDataObject d)
        {
            try { return d.GetData(DataFormats.UnicodeText) as string ?? d.GetData(DataFormats.Text) as string ?? ""; } catch { return ""; }
        }

        void OnDragOver(object s, DragEventArgs e)
        {
            string label = null;
            if (e.Data.GetDataPresent(DataFormats.FileDrop)) label = "Drop to convert";
            else
            {
                int n = YtInfo.ExtractUrls(DropText(e.Data)).Count;
                if (n > 0) label = n == 1 ? "Drop the link to download" : "Drop " + n + " links to download";
            }
            e.Effects = label == null ? DragDropEffects.None : (e.AllowedEffects & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : e.AllowedEffects & DragDropEffects.Link;
            if (label != null) Set(txtDrop, label);
            Show(dropOverlay, label != null);
            e.Handled = true;
        }

        // also raised when the pointer moves from one control to the next: only leaving the window counts
        void OnDragLeave(object s, DragEventArgs e)
        {
            Point p = e.GetPosition(root);
            if (p.X <= 0 || p.Y <= 0 || p.X >= root.ActualWidth || p.Y >= root.ActualHeight) Show(dropOverlay, false);
        }

        void OnDrop(object s, DragEventArgs e)
        {
            Show(dropOverlay, false);
            e.Handled = true;
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] files = null;
                try { files = e.Data.GetData(DataFormats.FileDrop) as string[]; } catch { }
                if (files != null) AddDropped(files);
                return;
            }
            List<string> urls = YtInfo.ExtractUrls(DropText(e.Data));
            if (urls.Count > 0) TakeLinks(urls);
        }

        // folders are searched away from the window: a big one can take a while
        void AddDropped(string[] files)
        {
            if (files.Any(Directory.Exists)) Toast("Looking for media files…");
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                List<string> add = new List<string>(), links = new List<string>();
                int other = 0;
                foreach (string f in files)
                {
                    try
                    {
                        if (Directory.Exists(f)) FindMedia(f, add);
                        else if (IsMedia(f)) add.Add(f);
                        else if (f.EndsWith(".url", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                        {
                            if (new FileInfo(f).Length < 1000000) links.AddRange(YtInfo.ExtractUrls(File.ReadAllText(f)));
                        }
                        else other++;
                    }
                    catch (Exception ex) { Log.Write("Dropped " + f + ": " + ex.Message, "warn"); }
                }
                UiThread.Post(() =>
                {
                    if (W == null) return;
                    if (add.Count > 0) { GoTo("convert"); AddConvertPaths(add); }
                    else if (links.Count > 0) TakeLinks(links.Distinct().ToList());
                    else Toast(other == 1 && files.Length == 1 ? "SOURDOH can't convert this kind of file." : "No media files found.");
                });
            });
        }

        // one folder that can't be read doesn't end the search
        static void FindMedia(string dir, List<string> add)
        {
            if (add.Count >= 2000) return;
            try
            {
                add.AddRange(Directory.GetFiles(dir).Where(IsMedia));
                foreach (string d in Directory.GetDirectories(dir)) if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) == 0) FindMedia(d, add);
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }

        // ---------------------------------------------------------------- keyboard
        void OnPreviewKeyDown(object s, KeyEventArgs e)
        {
            bool capturing = _capture != null || _captureGlobal != null;
            if (!capturing)
            {
                // Enter and Space belong to the button that has the focus, not to the selected row behind it
                if ((e.Key == Key.Enter || e.Key == Key.Space) && Keyboard.Modifiers == ModifierKeys.None && Keyboard.FocusedElement is ButtonBase) return;
                if (_page == "download" && IsPaste(e) && !(Keyboard.FocusedElement is TextBoxBase)) { PasteAndFetch(); e.Handled = true; return; }
            }
            if (InvokeHotkey(e)) e.Handled = true;
        }

        static bool IsPaste(KeyEventArgs e)
        {
            return (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control) || (e.Key == Key.Insert && Keyboard.Modifiers == ModifierKeys.Shift);
        }
    }
}
