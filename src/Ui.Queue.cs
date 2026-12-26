using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SOURDOH
{
    // What the queue is working through right now: every download that took part since the queue last came to rest.
    // Kept outside the window, so "3 of 5" is still right after the window was closed to the tray and opened again.
    public static class QueueRun
    {
        static readonly HashSet<DlJob> Set = new HashSet<DlJob>();
        static bool _hooked, _over = true;

        public static int Total, Running, Ended, Failed;
        public static double Progress, Speed, Eta;       // Progress: -1 while nothing is under way. Eta: NaN when it can't be known

        public static void Hook()
        {
            if (!_hooked) { _hooked = true; Downloads.Changed += Update; }
            Update();
        }

        public static void Update()
        {
            List<DlJob> jobs = Downloads.Jobs.ToList();
            bool active = jobs.Any(j => j.Status == "running" || j.Status == "queued");
            if (active && _over) { Set.Clear(); _over = false; }
            foreach (DlJob j in jobs) if (j.Status == "running" || j.Status == "queued") Set.Add(j);
            Set.IntersectWith(jobs);
            if (!active && !Set.Any(j => j.Status == "paused")) _over = true;
            bool paused = Downloads.QueuePaused;
            List<DlJob> run = Set.Where(j => j.Status != "cancelled" && (j.Status != "paused" || paused)).ToList();
            List<DlJob> now = run.Where(j => j.Status == "running").ToList();
            Total = run.Count; Running = now.Count;
            Ended = run.Count(j => j.Status == "done" || j.Status == "failed" || j.Status == "skipped");
            Failed = run.Count(j => j.Status == "failed");
            Speed = now.Sum(j => j.SpeedVal);
            Progress = Running == 0 && !active ? -1 : Total == 0 ? 0 : run.Average(j => j.Status == "failed" || j.Status == "skipped" ? 100 : j.Progress);
            Eta = double.NaN;
            if (Running > 0 && !run.Any(j => j.Status == "queued" || j.Status == "paused"))
            {
                double most = 0;
                foreach (DlJob j in now)
                {
                    double left = j.TotalApprox > 0 && j.SpeedVal > 0 ? j.TotalApprox * (1 - j.Progress / 100) / j.SpeedVal : Fmt.ParseTime(j.EtaText);
                    if (double.IsNaN(left)) { most = double.NaN; break; }
                    most = Math.Max(most, left);
                }
                Eta = most;
            }
        }
    }

    public partial class MainUi
    {
        [X] ListBox lstQueue;
        [X] TextBox txtQueueFilter;
        [X] ComboBox cmbParallel;
        [X] Button btnQueueAdd, btnPauseAll, btnClearDone, btnQueueFolder, btnHold, btnQueueClearFilter, btnDetOpen, btnDetReveal, btnDetCopy, btnDetLog, btnDetRetry;
        [X] TextBlock txtPauseAll, icoPauseAll, txtQueueSum, txtQueueEmptyHint, txtRunStatus, txtRunRight, txtRunDetail, txtDetName, txtDetPath, txtDetInfo, txtDetHint;
        [X] StackPanel queueEmpty, queueNoMatch;
        [X] Border pnlDetails, detThumb;
        [X] WrapPanel pnlDetChips;
        [X] ProgressBar barRun;

        ICollectionView _queueView;
        string _detChips, _detThumbUrl;
        bool _parallelLoading;

        void InitQueue()
        {
            QueueRun.Hook();
            _queueView = new CollectionViewSource { Source = Downloads.Jobs }.View;
            _queueView.Filter = QueueMatches;
            lstQueue.ItemsSource = _queueView;
            lstQueue.SelectedIndex = -1;
            txtQueueFilter.TextChanged += (s, e) => { _queueView.Refresh(); UpdateQueueHeader(); };
            txtQueueFilter.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape && txtQueueFilter.Text.Length > 0) { txtQueueFilter.Text = ""; e.Handled = true; }
                else if (e.Key == Key.Down && lstQueue.Items.Count > 0) { FocusJob(lstQueue.SelectedItem as DlJob ?? (DlJob)lstQueue.Items[0]); e.Handled = true; }
            };
            btnQueueClearFilter.Click += (s, e) => { txtQueueFilter.Text = ""; txtQueueFilter.Focus(); };
            lstQueue.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnQueueButton));
            lstQueue.MouseDoubleClick += (s, e) => { DlJob j = JobUnder(e.OriginalSource); if (j != null && e.ChangedButton == MouseButton.Left) QueueAction(j, j.IsDone ? "open" : "log"); };
            lstQueue.MouseLeftButtonDown += (s, e) => { if (JobUnder(e.OriginalSource) == null) lstQueue.UnselectAll(); };   // a click on the empty part of the list
            lstQueue.KeyDown += (s, e) => { if (e.Key == Key.Escape && lstQueue.SelectedItems.Count > 0) { lstQueue.UnselectAll(); e.Handled = true; } };
            lstQueue.SelectionChanged += (s, e) =>
            {
                bool was = pnlDetails.Visibility == Visibility.Visible;
                UpdateDetails();
                // the card takes room from the list: keep the row that was just picked in sight
                if (!was && pnlDetails.Visibility == Visibility.Visible) { DlJob j = lstQueue.SelectedItem as DlJob; if (j != null) Disp().BeginInvoke(new Action(() => { if (W != null && lstQueue.Items.Contains(j)) lstQueue.ScrollIntoView(j); }), DispatcherPriority.Loaded); }
            };
            lstQueue.ContextMenu = new ContextMenu();
            lstQueue.ContextMenuOpening += (s, e) => { DlJob j = lstQueue.SelectedItem as DlJob; if (j == null) { e.Handled = true; return; } lstQueue.ContextMenu.Items.Clear(); FillQueueMenu(lstQueue.ContextMenu, j); };
            for (int i = 1; i <= 8; i++) Cb.Add(cmbParallel, i.ToString(), i.ToString());
            cmbParallel.SelectionChanged += (s, e) => { if (_parallelLoading) return; Conf.S.H("Download")["Concurrent"] = (int)U.ToNum(Cb.Val(cmbParallel), 2); Conf.SaveSoon(); Downloads.Pump(); };
            NoWheel(cmbParallel);
            btnQueueAdd.Click += (s, e) => { GoTo("download"); txtUrl.Focus(); txtUrl.SelectAll(); };
            btnPauseAll.Click += (s, e) => TogglePauseAll();
            btnHold.Click += (s, e) => HoldAction();
            btnClearDone.Click += (s, e) => Downloads.ClearFinished();
            btnQueueFolder.Click += (s, e) => { string f = Conf.S.H("Download").S("Folder"); try { Directory.CreateDirectory(f); } catch { } Shell.Reveal(f); };
            btnDetOpen.Click += (s, e) => OnDetails("open");
            btnDetReveal.Click += (s, e) => OnDetails("reveal");
            btnDetLog.Click += (s, e) => OnDetails("log");
            btnDetRetry.Click += (s, e) => OnDetails("retry");
            btnDetCopy.Click += (s, e) => CopyLinks(SelectedJobs(null));
            pageQueue.SizeChanged += (s, e) => UpdateDetails();
            UpdateQueueHeader();
        }

        bool QueueMatches(object o)
        {
            string f = txtQueueFilter.Text.Trim();
            if (f.Length == 0) return true;
            DlJob j = (DlJob)o;
            return (j.DisplayTitle + " " + j.Channel + " " + j.Url + " " + Downloads.StatusLabel(j.Status, "")).IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static DlJob JobUnder(object source)
        {
            DependencyObject d = source as DependencyObject;
            while (d != null)
            {
                if (d is ButtonBase || d is ScrollBar) return null;
                ListBoxItem it = d as ListBoxItem;
                if (it != null) return it.DataContext as DlJob;
                d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return null;
        }

        void OnQueueShown()
        {
            // the number may have been changed in Settings, where it goes higher than here
            string n = Math.Max(1, Conf.S.H("Download").I("Concurrent", 2)).ToString();
            _parallelLoading = true;
            if (!cmbParallel.Items.Cast<ComboBoxItem>().Any(i => (string)i.Tag == n)) Cb.Add(cmbParallel, n, n);
            Cb.Sel(cmbParallel, n);
            _parallelLoading = false;
            if (lstQueue.SelectedItem == null)
            {
                DlJob j = lstQueue.Items.Cast<DlJob>().FirstOrDefault(x => x.Status == "running") ?? lstQueue.Items.Cast<DlJob>().FirstOrDefault();
                if (j != null) { lstQueue.SelectedItem = j; lstQueue.ScrollIntoView(j); }
            }
            UpdateQueueHeader();
        }

        void FocusJob(DlJob j)
        {
            lstQueue.SelectedItem = j;
            lstQueue.ScrollIntoView(j);
            lstQueue.UpdateLayout();
            ListBoxItem it = lstQueue.ItemContainerGenerator.ContainerFromItem(j) as ListBoxItem;
            if (it != null) it.Focus(); else lstQueue.Focus();
        }

        // ---------------------------------------------------------------- summary, run bar, details
        static string Set(TextBlock t, string text) { if (t.Text != text) t.Text = text; return text; }
        static void Show(UIElement el, bool on) { Visibility v = on ? Visibility.Visible : Visibility.Collapsed; if (el.Visibility != v) el.Visibility = v; }

        void UpdateQueueHeader()
        {
            if (txtQueueSum == null) return;
            int all = Downloads.Jobs.Count, run = Downloads.Count("running"), q = Downloads.Count("queued"), p = Downloads.Count("paused"), d = Downloads.Count("done"), f = Downloads.Count("failed");
            int shown = txtQueueFilter.Text.Trim().Length == 0 ? all : lstQueue.Items.Count;
            List<string> parts = new List<string>();
            if (all > 0) parts.Add((shown < all ? shown + " of " : "") + all + " download" + U.S(all));
            if (run > 0) parts.Add(run + " running"); if (q > 0) parts.Add(q + " waiting"); if (p > 0) parts.Add(p + " paused"); if (d > 0) parts.Add(d + " done"); if (f > 0) parts.Add(f + " failed");
            Set(txtQueueSum, string.Join("  ·  ", parts));
            Show(queueEmpty, all == 0);
            Show(queueNoMatch, all > 0 && shown == 0);
            if (all == 0)
            {
                string g = Conf.S.H("Global").B("Enabled") ? Conf.S.H("Global").S("clip.download") : "";
                Set(txtQueueEmptyHint, "Add a link here, or right-click a video in your browser with the SOURDOH extension." + (g.Length > 0 ? " Copying a link anywhere and pressing " + Hotkeys.Display(g) + " works too." : ""));
            }
            UpdateRunBar(run, q, p, d, f);
            UpdateDetails();
        }

        void UpdateRunBar(int run, int q, int p, int d, int f)
        {
            bool paused = Downloads.QueuePaused;
            string hold = Shim.HoldReason, status, detail, right = "";
            double value = Math.Max(0, QueueRun.Progress);
            bool held = !paused && !string.IsNullOrEmpty(hold) && q > 0;
            if (run > 0)
            {
                int at = Math.Min(QueueRun.Total, QueueRun.Ended + run);
                status = QueueRun.Total > 1 ? "Downloading " + at + " of " + QueueRun.Total : "Downloading";
                List<DlJob> now = Downloads.Jobs.Where(j => j.Status == "running").ToList();
                detail = now.Count == 1 ? now[0].DisplayTitle + (now[0].Info.Length > 0 ? "  ·  " + now[0].Info : "") : string.Join("  ·  ", now.Select(j => U.Trunc(j.DisplayTitle, 60)));
                if (held) detail = hold + "  ·  " + detail;
                List<string> r = new List<string> { U.F(Math.Floor(value), "0") + "%" };
                if (QueueRun.Speed > 0) r.Add(Fmt.Speed(QueueRun.Speed));
                string eta = QueueRun.Eta > 0 ? Fmt.Eta(QueueRun.Eta) : "";
                if (eta.Length > 0) r.Add(eta + " left");
                right = string.Join("  ·  ", r);
            }
            else if (paused) { status = "Paused"; detail = q + p > 0 ? (q + p) + " download" + U.S(q + p) + U.Plural(q + p, " waits", " wait") + " until you resume." : "New downloads wait until you resume."; }
            else if (held) { status = "Waiting"; detail = hold; }
            else if (q > 0) { status = "Starting"; detail = q + " waiting"; }
            else if (p > 0) { status = p + " paused"; detail = "Resume all continues where " + U.Plural(p, "it", "they") + " stopped."; }
            else if (f > 0) { status = f + " failed"; detail = "Select " + U.Plural(f, "it", "one") + " to see what went wrong."; value = 0; }
            else if (d > 0) { status = "All done"; detail = d + " download" + U.S(d) + " finished"; value = 100; }
            else { status = "Ready"; detail = "Add a link to start downloading."; value = 0; }
            Set(txtRunStatus, status); Set(txtRunDetail, detail); Set(txtRunRight, right);
            barRun.Value = value;

            bool pause = CanPauseAll();
            Set(txtPauseAll, pause || (p == 0 && !paused) ? "Pause all" : "Resume all");
            Set(icoPauseAll, pause || (p == 0 && !paused) ? "\uE769" : "\uE768");
            btnPauseAll.IsEnabled = pause || p > 0 || paused;
            btnClearDone.IsEnabled = Downloads.Jobs.Any(j => j.Status == "done" || j.Status == "cancelled" || j.Status == "skipped");
            string[] can = held ? HoldChoice(hold) : null;
            Show(btnHold, can != null);
            if (can != null && !can[1].Equals(btnHold.Content)) { btnHold.Content = can[1]; btnHold.ToolTip = can[2]; }
        }

        // what can be done about the reason the queue waits: action, button, tooltip. Null when only waiting helps (no connection, drive not connected)
        internal static string[] HoldChoice(string hold)
        {
            if (string.IsNullOrEmpty(hold)) return null;
            if (hold.IndexOf("quiet hours", StringComparison.OrdinalIgnoreCase) >= 0) return new[] { "start", "Start now anyway", "Quiet hours don't apply to the downloads that wait now" };
            if (hold.IndexOf("disk space", StringComparison.OrdinalIgnoreCase) >= 0) return new[] { "folder", "Open folder", "Make room in the download folder. The queue goes on by itself." };
            if (hold.StartsWith("yt-dlp", StringComparison.OrdinalIgnoreCase)) return new[] { "ytdlp", "Install yt-dlp", "Opens the Download page, which installs it" };
            if (hold.StartsWith("FFmpeg", StringComparison.OrdinalIgnoreCase)) return new[] { "tools", "Install FFmpeg", "Opens Settings, which installs it" };
            if (hold.IndexOf("plugged in", StringComparison.OrdinalIgnoreCase) >= 0) return new[] { "performance", "Change this", "Opens the setting that waits for the charger" };
            return null;
        }

        void HoldAction()
        {
            string[] can = HoldChoice(Shim.HoldReason);
            if (can == null) return;
            switch (can[0])
            {
                case "start": foreach (DlJob j in Downloads.Jobs.Where(x => x.Status == "queued").OrderByDescending(x => x.Added).ToList()) Shim.StartNow(j); UpdateQueueHeader(); break;
                case "folder": Shell.Reveal(Conf.S.H("Download").S("Folder")); break;
                case "ytdlp": GoTo("download"); break;
                default: GoTo("settings"); ShowSettingsPage(can[0]); break;
            }
        }

        internal static bool CanPauseAll() { return !Downloads.QueuePaused && (Downloads.Count("running") > 0 || Downloads.Count("queued") > 0); }

        // pauses while anything runs or waits; otherwise continues whatever is paused (also what was left paused by the last session)
        internal static void TogglePauseAll() { Downloads.SetPaused(CanPauseAll()); }

        void UpdateDetails()
        {
            if (pnlDetails == null) return;
            List<DlJob> sel = lstQueue.SelectedItems.Cast<DlJob>().ToList();
            bool show = sel.Count > 0 && pageQueue.ActualHeight >= 540;
            Show(pnlDetails, show);
            if (!show) return;
            DlJob j = sel[0];
            bool one = sel.Count == 1;
            Set(txtDetName, one ? j.DisplayTitle : sel.Count + " downloads selected");
            string file = j.OutputFile;
            Set(txtDetPath, !one ? "" : file.Length > 0 ? file : "Saves to " + j.Folder);
            btnDetOpen.IsEnabled = one && j.IsDone;
            btnDetReveal.IsEnabled = btnDetLog.IsEnabled = one;

            List<string> c = new List<string>();
            if (one)
            {
                c.AddRange(Presets.Describe(j.Options ?? new Hash()).Split(new[] { " · " }, StringSplitOptions.RemoveEmptyEntries));
                if (j.Channel.Length > 0) c.Insert(0, U.Trunc(j.Channel, 32));
                if (j.Duration > 0) c.Add(Fmt.Clock(j.Duration));
                if (j.SizeText.Length > 0) c.Add(j.SizeText);
                string a = j.Options.S("SectionStart"), b = j.Options.S("SectionEnd");
                if (a.Length + b.Length > 0) c.Add((a.Length > 0 ? a : "0:00") + " – " + (b.Length > 0 ? b : "end"));
            }
            else foreach (var g in sel.GroupBy(x => x.Status)) c.Add(g.Count() + " " + Downloads.StatusLabel(g.Key, "").TrimEnd('…').ToLowerInvariant().Replace("starting", "running").Replace("queued", "waiting"));
            string sig = string.Join("|", c);
            if (sig != _detChips)
            {
                _detChips = sig;
                pnlDetChips.Children.Clear();
                foreach (string t in c) pnlDetChips.Children.Add(new Border { Style = (Style)Br("Chip"), Child = new TextBlock { Text = t, Style = (Style)Br("ChipText") } });
            }

            string info = "", hint = "", brush = "Text";
            if (one)
            {
                if (j.Error.Length > 0)
                {
                    int nl = j.Error.IndexOf('\n');
                    info = nl < 0 ? j.Error : j.Error.Substring(0, nl).Trim(); hint = nl < 0 ? "" : j.Error.Substring(nl + 1).Trim();
                    brush = j.Status == "failed" ? "Err" : "Warn";
                }
                else if (j.Status == "done") { info = "Finished" + (j.Finished > DateTime.MinValue ? " " + When(j.Finished) : ""); brush = "Muted"; }
                else { info = j.Info.Length > 0 ? j.Info : j.StatusText; brush = "Muted"; }
            }
            Set(txtDetInfo, info); Set(txtDetHint, hint);
            Show(txtDetHint, hint.Length > 0);
            txtDetInfo.SetResourceReference(TextBlock.ForegroundProperty, brush);
            Show(btnDetRetry, one && j.CanRetry);

            string url = Conf.S.H("UI").B("Thumbs") ? ThumbCache.BestUrl(j.VideoId, j.ThumbUrl, true) ?? "" : "";
            if (url != _detThumbUrl)
            {
                _detThumbUrl = url;
                detThumb.Background = null;
                if (url.Length > 0) ThumbCache.Load(url, 448, img => { if (W != null && _detThumbUrl == url) detThumb.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill }; });
            }
        }

        // "today at 14:05", "yesterday at 9:12", "on 12 Nov"
        internal static string When(DateTime t)
        {
            int days = (DateTime.Today - t.Date).Days;
            if (days == 0) return "today at " + t.ToString("t");
            if (days == 1) return "yesterday at " + t.ToString("t");
            return "on " + t.ToString(t.Year == DateTime.Today.Year ? "d MMM" : "d MMM yyyy");
        }

        // ---------------------------------------------------------------- actions
        void OnDetails(string act) { DlJob j = lstQueue.SelectedItem as DlJob; if (j != null) QueueAction(j, act); }

        void OnQueueButton(object sender, RoutedEventArgs e)
        {
            Button b = e.OriginalSource as Button;
            if (b == null) return;
            DlJob j = b.DataContext as DlJob;
            string act = b.Tag as string;
            if (j == null || act == null) return;
            e.Handled = true;
            if (act == "more")
            {
                if (!lstQueue.SelectedItems.Contains(j)) lstQueue.SelectedItem = j;
                ContextMenu m = new ContextMenu { PlacementTarget = b, Placement = PlacementMode.Bottom };
                FillQueueMenu(m, j);
                m.IsOpen = true;
                return;
            }
            QueueAction(j, act);
        }

        List<DlJob> SelectedJobs(DlJob fallback)
        {
            List<DlJob> l = lstQueue.SelectedItems.Cast<DlJob>().ToList();
            if (fallback != null && !l.Contains(fallback)) return new List<DlJob> { fallback };
            return l;
        }

        void QueueAction(DlJob j, string act)
        {
            switch (act)
            {
                case "pause": Downloads.Pause(j); break;
                case "resume": Downloads.Resume(j); break;
                case "retry": Downloads.Retry(j); break;
                case "cancel": Downloads.Cancel(j); break;
                case "open":
                    if (File.Exists(j.OutputFile) || (j.IsDone && Directory.Exists(j.OutputFile))) Shell.Open(j.OutputFile);
                    else Toast(j.IsDone ? "The file was moved or deleted." : "This download isn't finished yet.");
                    break;
                case "reveal": Shell.Reveal(j.OutputFile.Length > 0 ? j.OutputFile : j.Folder); break;
                case "log": ShowJobLog(j); break;
            }
        }

        void CopyLinks(List<DlJob> sel)
        {
            if (sel.Count == 0) return;
            AppCore.SetClipboard(string.Join("\r\n", sel.Select(x => x.Url)));
            Toast(sel.Count == 1 ? "Link copied" : sel.Count + " links copied");
        }

        // waiting downloads go first in line, in the order they have in the list
        void DownloadNext(List<DlJob> sel)
        {
            List<DlJob> wait = sel.Where(CanGoNext).ToList();
            for (int i = wait.Count - 1; i >= 0; i--) Shim.StartNext(wait[i]);
            if (wait.Count > 0 && wait[0].Status == "queued") Toast(wait.Count == 1 ? "This one downloads next" : "These " + wait.Count + " download next");
        }
        static bool CanGoNext(DlJob j) { return j.Status == "queued" || j.Status == "paused"; }

        void ShowJobLog(DlJob j)
        {
            string text;
            try { text = j.LogFile != null && File.Exists(j.LogFile) ? ReadShared(j.LogFile) : null; } catch { text = null; }
            if (text == null) { lock (j.LogTail) text = string.Join("\r\n", j.LogTail); }
            if (text.Trim().Length == 0) text = j.Status == "queued" || j.Status == "paused" ? "This download hasn't started yet." : "There is no log for this download any more.";
            ShowText("Log of " + U.Trunc(j.DisplayTitle, 70), text, j.LogFile);
        }

        static string ReadShared(string f)
        {
            using (FileStream fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (fs.Length > 400000) fs.Seek(-400000, SeekOrigin.End);   // only the end of a very long log
                using (StreamReader r = new StreamReader(fs)) return r.ReadToEnd();
            }
        }

        MenuItem Mi(string header, string icon, Action a, bool enabled = true)
        {
            MenuItem m = new MenuItem { Header = header, IsEnabled = enabled };
            if (icon != null) m.Icon = new TextBlock { Text = icon, Style = (Style)Br("Ico"), FontSize = 13 };
            m.Click += (s, e) => a();
            return m;
        }

        void FillQueueMenu(ContextMenu m, DlJob j)
        {
            List<DlJob> sel = SelectedJobs(j);
            bool multi = sel.Count > 1, file = File.Exists(j.OutputFile);
            string n = multi ? " (" + sel.Count + ")" : "";
            MenuItem open = Mi("Open", "\uE768", () => QueueAction(j, "open"), !multi && file); open.FontWeight = FontWeights.SemiBold;
            if (!multi && file) m.Items.Add(open);
            m.Items.Add(Mi("Show in folder", "\uE838", () => QueueAction(j, "reveal"), !multi));
            if (sel.Any(x => File.Exists(x.OutputFile))) m.Items.Add(Mi("Send to the converter" + n, "\uE8AB", () => { GoTo("convert"); AddConvertPaths(sel.Select(x => x.OutputFile).Where(File.Exists).ToList()); }));
            m.Items.Add(new Separator());
            // only what fits these downloads right now
            if (sel.Any(x => x.CanPause)) m.Items.Add(Mi("Pause" + n, "\uE769", () => { foreach (DlJob x in sel) Downloads.Pause(x); }));
            if (sel.Any(x => x.CanResume)) m.Items.Add(Mi("Resume" + n, "\uE768", () => { foreach (DlJob x in sel) Downloads.Resume(x); }));
            if (sel.Any(CanGoNext)) m.Items.Add(Mi("Download next" + n, "\uE74A", () => DownloadNext(sel)));
            if (sel.Any(x => x.Finishedish)) m.Items.Add(Mi((sel.All(x => x.CanRetry) ? "Try again" : "Download again") + n, "\uE72C", () => { foreach (DlJob x in sel) Downloads.Retry(x); }));
            m.Items.Add(Mi("Download as…", "\uE8FD", () => PickPresetFor(sel)));
            if (sel.Any(x => x.Status == "running" || x.Status == "queued" || x.Status == "paused")) m.Items.Add(Mi("Cancel" + n, "\uE711", () => { foreach (DlJob x in sel) Downloads.Cancel(x); }));
            m.Items.Add(new Separator());
            m.Items.Add(Mi("Copy link" + n, "\uE8C8", () => CopyLinks(sel)));
            if (!multi && file) m.Items.Add(Mi("Copy file path", "\uE8C8", () => { AppCore.SetClipboard(j.OutputFile); Toast("Path copied"); }));
            m.Items.Add(Mi("Open in the browser", "\uE774", () => Shell.Open(j.Url), !multi));
            m.Items.Add(Mi("Open on the Download page", "\uE896", () => OpenUrl(j.Url), !multi));
            m.Items.Add(Mi("Show log", "\uE756", () => ShowJobLog(j), !multi));
            m.Items.Add(new Separator());
            m.Items.Add(Mi("Remove from the list" + n, "\uE711", () => RemoveJobs(sel)));
            if (sel.Any(x => File.Exists(x.OutputFile))) m.Items.Add(Mi("Delete file" + (multi ? "s" : "") + "…", "\uE74D", () => DeleteFiles(sel)));
        }

        // a second menu at the pointer with every preset
        void PickPresetFor(List<DlJob> sel)
        {
            ContextMenu m = new ContextMenu { PlacementTarget = lstQueue, Placement = PlacementMode.MousePoint };
            foreach (Preset p in Presets.All())
            {
                Preset pp = p;
                m.Items.Add(Mi(p.Name, null, () =>
                {
                    Shim.BeginBatch();
                    try { foreach (DlJob x in sel) Downloads.Add(x.Url, pp.Options, pp.Name, null, x.Folder, x.Template, true); }
                    finally { Shim.EndBatch(); }
                    Toast((sel.Count == 1 ? "Added as " : sel.Count + " added as ") + pp.Name);
                }));
            }
            Disp().BeginInvoke(new Action(() => { if (W != null) m.IsOpen = true; }), DispatcherPriority.Input);
        }

        void DeleteFiles(List<DlJob> sel)
        {
            List<DlJob> files = sel.Where(x => File.Exists(x.OutputFile)).ToList();
            if (files.Count == 0) return;
            string what = files.Count == 1 ? "“" + U.Trunc(Path.GetFileName(files[0].OutputFile), 80) + "” goes" : files.Count + " files go";
            if (Ask("Delete " + (files.Count == 1 ? "this file?" : files.Count + " files?"), what + " to the Recycle Bin and " + U.Plural(files.Count, "leaves", "leave") + " the list.", new[] { "Delete", "Cancel" }) != "Delete") return;
            List<DlJob> gone = new List<DlJob>();
            foreach (DlJob x in files)
            {
                try { Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(x.OutputFile, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin); } catch (Exception ex) { Log.Write("Delete failed: " + ex.Message, "warn"); }
                if (!File.Exists(x.OutputFile)) gone.Add(x);
            }
            RemoveKeepingPlace(gone);
            if (gone.Count < files.Count) Toast(U.Plural(files.Count - gone.Count, "A file is", (files.Count - gone.Count) + " files are") + " in use and couldn't be deleted.", 5000);
        }

        void RemoveSelectedJobs() { RemoveJobs(lstQueue.SelectedItems.Cast<DlJob>().ToList()); }

        void RemoveJobs(List<DlJob> sel)
        {
            if (sel.Count == 0) return;
            int running = sel.Count(x => x.Status == "running");
            if (running > 0 && Ask("Stop and remove?", running == 1 ? "This download is still running. It stops and what it has so far is thrown away." : running + " downloads are still running. They stop and what they have so far is thrown away.", new[] { "Remove", "Cancel" }) != "Remove") return;
            RemoveKeepingPlace(sel);
        }

        // the row that moves up takes the selection and the focus, so Delete can be pressed again
        void RemoveKeepingPlace(List<DlJob> sel)
        {
            if (sel.Count == 0) return;
            bool focus = lstQueue.IsKeyboardFocusWithin;
            List<DlJob> rows = lstQueue.Items.Cast<DlJob>().ToList();
            int at = rows.IndexOf(sel[0]);
            foreach (DlJob x in sel) { int i = rows.IndexOf(x); if (i >= 0 && i < at) at = i; }
            foreach (DlJob x in sel) Downloads.Remove(x);
            if (lstQueue.Items.Count == 0) { if (focus) btnQueueAdd.Focus(); return; }
            DlJob next = (DlJob)lstQueue.Items[Math.Max(0, Math.Min(at, lstQueue.Items.Count - 1))];
            if (focus) FocusJob(next); else if (lstQueue.SelectedItem == null) lstQueue.SelectedItem = next;
        }
    }
}
