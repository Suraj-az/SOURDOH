using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace SOURDOH
{
    public partial class MainUi
    {
        internal string TestPage { get { return _page; } }
        internal string TestDlState { get { return _state; } }
        internal ListBox TestQueue { get { return lstQueue; } }
        internal string TestRun { get { return txtRunStatus.Text + " | " + txtRunDetail.Text + " | " + txtRunRight.Text + " | " + txtPauseAll.Text + (btnPauseAll.IsEnabled ? "" : " (off)") + (btnHold.Visibility == Visibility.Visible ? " | " + btnHold.Content : ""); } }

        internal static MediaInfo TestInfo(string url, int chapters)
        {
            MediaInfo mi = new MediaInfo { Url = url, Id = "aqz-KE-bpKQ", Title = "Big Buck Bunny 60fps 4K - Official Blender Foundation Short Film", Channel = "Blender", Uploader = "Blender", Extractor = "Youtube", Duration = 635, Views = 23400000,
                UploadDate = "20141110", MaxHeight = 2160, MaxFps = 60, Chapters = chapters, LiveStatus = "", PlaylistTitle = "", HasPlaylistParam = true,
                Description = "Three rodents amuse themselves by harassing creatures of the forest. However, when they mess with a bunny, he decides to teach them a lesson.\n\nThis film was made by the Blender Institute, part of the Blender Foundation." };
            mi.SubLangs.AddRange(new[] { "de", "en" });
            foreach (int h in new[] { 2160, 1440, 1080, 720, 480, 360 })
            {
                mi.Formats.Add(new FormatRow { Id = (h / 5).ToString(), Ext = "webm", Height = h, Fps = 60, VCodec = "vp9", ACodec = "none", Tbr = h * 8, Size = h * 300000.0, Note = h + "p60", Proto = "https", Range = "SDR" });
                mi.Formats.Add(new FormatRow { Id = (h / 5 + 1).ToString(), Ext = "mp4", Height = h, Fps = 60, VCodec = "avc1.640028", ACodec = h < 720 ? "mp4a.40.2" : "none", Tbr = h * 9, Size = h * 330000.0, SizeApprox = true, Note = h + "p60", Proto = "https", Range = "SDR" });
            }
            mi.Formats.Add(new FormatRow { Id = "251-drc", Ext = "webm", VCodec = "none", ACodec = "opus", Abr = 129, Tbr = 129, Size = 10200000, Note = "medium, DRC", Lang = "en", Proto = "https" });
            return mi;
        }

        // puts the download or queue page into one of the states that otherwise need a site, time or bad luck
        internal void TestState(string st)
        {
            string url = "https://www.youtube.com/watch?v=aqz-KE-bpKQ&list=PL1";
            string[] three = { "https://www.youtube.com/watch?v=aqz-KE-bpKQ", "https://vimeo.com/76979871", "https://soundcloud.com/some-artist/a-rather-long-name-for-a-track-that-goes-on-and-on-until-it-has-to-be-cut-off-somewhere" };
            if (st.StartsWith("readme-")) { TestReadme(st.Substring(7)); return; }      // Tests.Readme.cs
            bool queue = st.StartsWith("q-");
            GoTo(queue ? "queue" : "download");
            switch (st)
            {
                case "links": txtUrl.Text = string.Join(" ", three); break;
                case "setup": ShowState("setup"); break;
                case "setup-busy": SetupRun.Busy = true; SetupRun.Percent = 40; SetupRun.Text = "Downloading yt-dlp, 40%"; ShowState("setup"); UpdateSetup(); break;
                case "setup-error": SetupRun.Busy = false; SetupRun.Error = "It didn't work: The remote name could not be resolved: 'github.com'\nCheck the internet connection and try again."; ShowState("setup"); UpdateSetup(); break;
                case "loading": txtUrl.Text = three[0]; ShowState("loading"); break;
                case "error": SetupRun.Error = null; txtUrl.Text = three[0]; _fetchUrl = three[0]; ShowFetchError(YtInfo.FriendlyError("ERROR: [youtube] aqz-KE-bpKQ: Sign in to confirm you’re not a bot. Use --cookies-from-browser or --cookies for the authentication.")); break;
                case "video": case "video-nochapters": txtUrl.Text = url; _fetchUrl = url; ShowInfo(TestInfo(url, st == "video" ? 7 : 0)); break;
                case "more": expExtras.IsExpanded = true; optScroll.ScrollToTop(); break;
                case "more-end": optScroll.ScrollToEnd(); break;
                case "formats": expExtras.IsExpanded = false; expFormats.IsExpanded = true; optScroll.ScrollToVerticalOffset(200); break;
                case "audio": expExtras.IsExpanded = true; SetMode("audio"); break;
                case "subs": expExtras.IsExpanded = false; SetMode("subs"); break;
                case "playlist":
                    MediaInfo pl = new MediaInfo { Url = url, IsPlaylist = true, PlaylistTitle = "Open movies by the Blender Institute", Title = "", Channel = "Blender", Uploader = "Blender" };
                    for (int i = 1; i <= 40; i++) pl.Entries.Add(new PlaylistEntry { Index = i, Url = "https://www.youtube.com/watch?v=" + i, Title = i % 4 == 0 ? "A much longer title that doesn't fit in the column and has to be cut off at the end, number " + i : "Open movie number " + i, Duration = 100 + i * 37, Selected = i % 5 != 0 });
                    txtUrl.Text = url; _fetchUrl = url; ShowInfo(pl);
                    break;
                case "q-failed": { DlJob j = Downloads.Jobs.First(x => x.Status == "failed"); j.Error = YtInfo.FriendlyError("ERROR: [youtube] x: Sign in to confirm you’re not a bot. Use --cookies-from-browser or --cookies for the authentication. See https://github.com/yt-dlp/yt-dlp/wiki/FAQ for how to manually pass cookies"); lstQueue.UnselectAll(); lstQueue.SelectedItem = j; break; }
                case "q-done": lstQueue.UnselectAll(); lstQueue.SelectedItem = Downloads.Jobs.First(x => x.IsDone); break;
                case "q-multi": lstQueue.SelectAll(); break;
                case "q-none": lstQueue.UnselectAll(); break;
                case "q-hold": foreach (DlJob j in Downloads.Jobs.Where(x => x.Status == "running")) { j.Status = "queued"; j.StatusText = "Queued"; j.SpeedText = j.EtaText = ""; j.SpeedVal = 0; } Shim.TestHold = "Waiting for quiet hours (01:00)"; UpdateQueueHeader(); UpdateStatus(); break;
                case "q-space": Shim.TestHold = "Low disk space on C: 3.1 GB left, 5 GB is the limit"; UpdateQueueHeader(); UpdateStatus(); break;
                case "q-search": txtQueueFilter.Text = "zoo"; break;
                case "q-nomatch": txtQueueFilter.Text = "nothing like this"; break;
                case "q-many":
                    txtQueueFilter.Text = ""; Shim.TestHold = null;
                    for (int i = 0; i < 60; i++) Downloads.Jobs.Insert(0, new DlJob { Url = "https://example.com/" + i, Title = "Clip " + i + (i % 3 == 0 ? " with a very long title that says a lot about what happens in it, who made it and when it was filmed, so it can't fit" : ""), Channel = "Channel", Options = Conf.DefaultOptions(), Folder = Conf.S.H("Download").S("Folder"), Status = i % 2 == 0 ? "done" : "cancelled", StatusText = i % 2 == 0 ? "Done" : "Cancelled", Progress = i % 2 == 0 ? 100 : 0 });
                    lstQueue.SelectedIndex = 30; lstQueue.ScrollIntoView(lstQueue.SelectedItem); UpdateQueueHeader();
                    break;
                case "q-empty": Downloads.Jobs.Clear(); Shim.TestHold = null; UpdateQueueHeader(); UpdateStatus(); break;
                case "q-dialog": case "q-prompt": case "q-log":
                    {
                        DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                        t.Tick += (s, e) => { t.Stop(); Window d = Application.Current.Windows.Cast<Window>().First(w => w.Owner == W); Tests.Render((FrameworkElement)d.Content, st); d.Close(); };
                        t.Start();
                        DlJob j = Downloads.Jobs[0];
                        if (st == "q-dialog") RemoveJobs(new List<DlJob> { j, j });
                        else if (st == "q-prompt") Prompt("Save preset", "Name for these options. The browser extension and the context menu list your presets too.", "My preset");
                        else { for (int i = 0; i < 60; i++) j.AddLog("[download] line " + i + " of the log, long enough to show how wide lines are handled in the log window, which has its own horizontal scroll bar"); ShowJobLog(j); }
                        break;
                    }
                case "q-menu":
                    {
                        DlJob j = Downloads.Jobs.First(x => x.Status == "queued"); lstQueue.UnselectAll(); lstQueue.SelectedItem = j;
                        ContextMenu m = new ContextMenu { PlacementTarget = lstQueue, Placement = PlacementMode.Relative, HorizontalOffset = 200, VerticalOffset = 100 };
                        FillQueueMenu(m, j); m.IsOpen = true;
                        DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
                        t.Tick += (s, e) => { t.Stop(); Tests.Render(m, st); m.IsOpen = false; };
                        t.Start();
                        break;
                    }
            }
        }

        // every option control set, read back from _opt, and shown again from it
        internal string TestOptionsRoundTrip()
        {
            List<string> bad = new List<string>();
            Hash before = _opt.Copy();
            foreach (var kv in _optChecks)
            {
                bool to = !_opt.B(kv.Value);
                kv.Key.IsChecked = to; kv.Key.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                if (_opt.B(kv.Value) != to) bad.Add(kv.Value + " not stored");
            }
            foreach (var kv in _optCombos)
            {
                ComboBoxItem last = kv.Key.Items.Cast<ComboBoxItem>().Last();
                kv.Key.SelectedItem = last;
                if (_opt.S(kv.Value) != (string)last.Tag) bad.Add(kv.Value + " not stored");
            }
            foreach (var kv in _optTexts) { kv.Key.Text = "1:3" + kv.Value.Length % 10; if (_opt.S(kv.Value) != kv.Key.Text) bad.Add(kv.Value + " not stored"); }
            foreach (string k in Conf.DefaultOptions().Keys) if (k != "CustomFormat" && k != "CustomLabel" && k != "Mode" && k != "PreferSdr" && k != "SponsorCats" && !_optChecks.ContainsValue(k) && !_optCombos.ContainsValue(k) && !_optTexts.ContainsValue(k)) bad.Add(k + " has no control");
            Hash changed = _opt.Copy();
            _opt = before; LoadOptsToUi();
            foreach (var kv in _optChecks) if (kv.Key.IsChecked != before.B(kv.Value)) bad.Add(kv.Value + " not shown");
            _opt = changed.Copy(); LoadOptsToUi();
            foreach (var kv in _optCombos) if (Cb.Val(kv.Key) != changed.S(kv.Value)) bad.Add(kv.Value + " not shown");
            if (Json.Write(_opt) != Json.Write(changed)) bad.Add("showing the options changed them");
            Hash saved = Conf.S.H("Options");
            foreach (string k in changed.Keys) if (Json.Write(saved[k]) != Json.Write(changed[k])) bad.Add(k + " not saved");
            _opt = before; LoadOptsToUi(); SaveWorkingOptions();
            return string.Join(", ", bad);
        }

        internal string TestLinkAndNames()
        {
            List<string> bad = new List<string>();
            string a = "https://www.youtube.com/watch?v=aaaaaaaaaaa", b = "https://www.youtube.com/watch?v=bbbbbbbbbbb";
            txtUrl.Text = a; _fetchUrl = a; ShowInfo(TestInfo(a, 0));
            if (_state != "video" || chkSplitChapters.IsEnabled || txtNoChapters.Visibility != Visibility.Visible) bad.Add("no chapters: the option should be off with a reason");
            ShowInfo(TestInfo(a, 4));
            if (!chkSplitChapters.IsEnabled || txtNoChapters.Visibility == Visibility.Visible) bad.Add("chapters: the option should be on");
            txtUrl.Text = b;
            if (_info != null || _state == "video") bad.Add("the preview of the old link stayed");
            txtUrl.Text = a + " " + b;
            if (Tools.HasYtDlp && (_state != "links" || txtLinkCount.Text != "2 links" || txtDownloadBtn.Text != "Download 2 links")) bad.Add("two links: " + _state + " / " + txtLinkCount.Text + " / " + txtDownloadBtn.Text);
            txtTemplate.Text = "Holiday";
            if (ItemTemplate(1, 2) != "Holiday 01.%(ext)s" || ItemTemplate(2, 2) != "Holiday 02.%(ext)s" || ItemTemplate(1, 1) != "Holiday.%(ext)s") bad.Add("names " + ItemTemplate(1, 2) + " / " + ItemTemplate(1, 1));
            txtTemplate.Text = "%(uploader)s - %(title)s";
            if (ItemTemplate(2, 2) != "%(uploader)s - %(title)s.%(ext)s") bad.Add("field names " + ItemTemplate(2, 2));
            txtTemplate.Text = ""; txtUrl.Text = "";
            return string.Join(", ", bad);
        }

        internal string TestTools(Func<Action<string>, bool> install)
        {
            SetupRun.Install = install;
            ShowState(Resting());
            string st = _state + (btnSetup.IsVisible ? " button" : "");
            InstallTools();
            return st + " " + (pnlSetupBusy.Visibility == Visibility.Visible ? "busy" : "");
        }
        internal static void TestRealInstall() { SetupRun.Install = l => Tools.DownloadYtdlp(l, () => _toolCancel); }
        internal static bool TestInstalling { get { return SetupRun.Busy; } }
        internal string TestSetupError { get { return txtSetupError.Visibility == Visibility.Visible ? txtSetupError.Text : ""; } }
    }

    public static partial class Tests
    {
        // a dialog or menu next to the page pictures
        internal static void Render(FrameworkElement el, string name)
        {
            double w = el.ActualWidth + 40, h = el.ActualHeight + 40;
            DrawingVisual dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                dc.DrawRectangle((Brush)Application.Current.Resources["Bg"], null, new Rect(0, 0, w, h));
                dc.DrawRectangle(new VisualBrush(el) { Stretch = Stretch.None }, null, new Rect(20, 20, el.ActualWidth, el.ActualHeight));
            }
            System.Windows.Media.Imaging.RenderTargetBitmap r = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(w * 1.25), (int)(h * 1.25), 120, 120, PixelFormats.Pbgra32);
            r.Render(dv);
            System.Windows.Media.Imaging.PngBitmapEncoder enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(r));
            using (FileStream fs = File.Create(Path.Combine(Environment.GetCommandLineArgs()[2], "popup-" + name + ".png"))) enc.Save(fs);
        }

        // an application with the styles, as the real start-up makes it
        static void UiApp()
        {
            if (Application.Current != null) return;
            Application app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            UiThread.D = app.Dispatcher;
            UiRes.Load(app);
            Themes.Apply();
        }

        static void Settle(int ms = 150)
        {
            DateTime until = DateTime.UtcNow.AddMilliseconds(ms);
            PumpUntil(() => DateTime.UtcNow >= until, ms + 2000);
        }

        static MainUi OpenUi()
        {
            MainUi m = new MainUi();
            AppCore.Main = m;
            m.W.WindowStartupLocation = WindowStartupLocation.Manual;
            m.W.Left = -30000; m.W.Top = -30000; m.W.Width = 1280; m.W.Height = 840; m.W.ShowActivated = false; m.W.ShowInTaskbar = false;
            m.W.Show();
            Settle();
            return m;
        }

        static DlJob UiJob(string title, string status)
        {
            DlJob j = new DlJob { Url = "https://example.com/" + title, Title = title, Options = Conf.DefaultOptions(), Folder = Conf.S.H("Download").S("Folder"), Status = status, StatusText = Downloads.StatusLabel(status, "") };
            Downloads.Jobs.Add(j);
            return j;
        }

        // window, pages, settings schema   (SOURDOH_TEST_ONLY=ui)
        static void TestUi(string work)
        {
            Section("ui");
            UiApp();
            Conf.S.H("UI")["LastPage"] = "download";
            string ytdlp = Tools.YtDlp;
            Downloads.Jobs.Clear(); Downloads.SetPaused(false);   // sections before this one leave the queue paused
            MainUi m = OpenUi();
            Check("the window opens", m.W.IsVisible && m.TestPage == "download");

            StringBuilder binding = new StringBuilder();
            foreach (string p in new[] { "queue", "convert", "history", "settings", "download" })
            {
                m.GoTo(p); Settle(60);
                Grid g = (Grid)m.W.FindName("page" + char.ToUpperInvariant(p[0]) + p.Substring(1));
                if (m.TestPage != p || !g.IsVisible || g.ActualHeight < 200) binding.Append(p + " ");
            }
            Check("every page shows", binding.Length == 0, binding.ToString());

            List<string> nameless = new List<string>();
            foreach (string p in new[] { "pageDownload", "pageQueue" })
            {
                foreach (Button b in Logical<Button>((DependencyObject)m.W.FindName(p)))
                {
                    string c = b.Content as string;
                    if (c != null && c.Length == 1 && System.Windows.Automation.AutomationProperties.GetName(b).Length == 0) nameless.Add(b.Name);
                }
                foreach (Control c in Logical<Control>((DependencyObject)m.W.FindName(p)).Where(x => x is ComboBox || x is TextBox))
                    if (System.Windows.Automation.AutomationProperties.GetName(c).Length == 0) nameless.Add(c.Name);
            }
            Check("icon buttons and fields have names for screen readers", nameless.Count == 0, string.Join(" ", nameless));

            string opts = m.TestOptionsRoundTrip();
            Check("options go from controls to settings and back", opts.Length == 0, opts);
            string link = m.TestLinkAndNames();
            Check("link box: preview, several links, file names", link.Length == 0, link);

            // queue: selection
            m.GoTo("queue");
            Downloads.Jobs.Clear();
            DlJob a = UiJob("one", "done"), b2 = UiJob("two", "paused"), c3 = UiJob("three", "failed"), d4 = UiJob("four", "done");
            Settle();
            ListBox q = m.TestQueue;
            q.UnselectAll(); q.SelectedItems.Add(b2); q.SelectedItems.Add(c3);
            b2.Progress = 40; b2.Info = "x"; Downloads.Jobs.Insert(0, new DlJob { Url = "https://example.com/new", Title = "new", Options = Conf.DefaultOptions(), Folder = work, Status = "done" });
            Downloads.Jobs.Move(3, 1);
            Settle();
            Check("the selection survives refreshes, new rows and moves", q.SelectedItems.Count == 2 && q.SelectedItems.Contains(b2) && q.SelectedItems.Contains(c3), string.Join(",", q.SelectedItems.Cast<DlJob>().Select(j => j.Title)));
            TextBox filter = (TextBox)m.W.FindName("txtQueueFilter");
            filter.Text = "thr"; Settle(60);
            Check("the search narrows the list and keeps what it still shows selected", q.Items.Count == 1 && q.SelectedItems.Contains(c3), q.Items.Count + "");
            filter.Text = ""; Settle(60);
            Border det = (Border)m.W.FindName("pnlDetails");
            q.UnselectAll(); Settle(60);
            bool hid = det.Visibility == Visibility.Collapsed;
            q.SelectedItem = c3; Settle(60);
            bool shown = det.Visibility == Visibility.Visible;
            m.W.Height = 640; Settle(100);
            Check("the details card shows for a selection, not without one or in a small window", hid && shown && det.Visibility == Visibility.Collapsed);
            m.W.Height = 840; Settle(60);

            // run bar
            Check("run bar: paused downloads left from last time offer Resume all", m.TestRun.StartsWith("1 paused") && m.TestRun.Contains("Resume all") && !m.TestRun.Contains("(off)"), m.TestRun);
            DlJob r1 = UiJob("r1", "running"), r2 = UiJob("r2", "queued"), r3 = UiJob("r3", "queued");
            r1.Progress = 50; r1.SpeedVal = 2e6; r1.SpeedText = "2 MB/s";
            QueueRun.Update(); m.GoTo("queue"); Settle(60);
            Check("run bar: 1 of 3", m.TestRun.StartsWith("Downloading 1 of 3") && m.TestRun.Contains("16%") && m.TestRun.Contains("Pause all"), m.TestRun);
            r1.Status = "done"; r1.Progress = 100; r1.SpeedVal = 0; r2.Status = "running";
            QueueRun.Update(); m.GoTo("queue"); Settle(60);
            Check("run bar: 2 of 3 after the first", m.TestRun.StartsWith("Downloading 2 of 3") && m.TestRun.Contains("33%"), m.TestRun);
            r2.Status = "queued"; Shim.TestHold = "Waiting for quiet hours (01:00)";
            QueueRun.Update(); m.GoTo("queue"); Settle(60);
            Check("run bar: says why it waits and offers to start", m.TestRun.StartsWith("Waiting | Waiting for quiet hours (01:00)") && m.TestRun.EndsWith("Start now anyway"), m.TestRun);
            Shim.TestHold = null;
            r2.Status = r3.Status = "failed"; QueueRun.Update(); m.GoTo("queue"); Settle(60);
            Downloads.Jobs.Clear(); QueueRun.Update(); m.GoTo("queue"); Settle(60);
            Check("run bar: at rest", m.TestRun.StartsWith("Ready") && QueueRun.Progress < 0, m.TestRun);

            // yt-dlp missing: installed from the page itself
            m.GoTo("download");
            Tools.YtDlp = null;
            string st = m.TestTools(line => { line("Downloading yt-dlp.exe… 50%"); System.Threading.Thread.Sleep(100); Tools.YtDlp = Path.Combine(work, "yt-dlp.exe"); return true; });
            Check("without yt-dlp the page offers to install it", st == "setup button busy", st);
            PumpUntil(() => !MainUi.TestInstalling && m.TestDlState != "setup", 5000);
            Check("and goes on when it's there", m.TestDlState == "empty", m.TestDlState);
            Tools.YtDlp = ytdlp;
            MainUi.TestRealInstall();

            // closing to the tray and opening again
            Check("the window lands on the page it had", ReopenPage(m) == "queue");
            Downloads.Jobs.Add(UiJob("kept", "done"));
            Downloads.Jobs.RemoveAt(Downloads.Jobs.Count - 1);
            List<WeakReference> old = new List<WeakReference>();
            for (int i = 0; i < 3; i++) OpenAndClose(old);
            for (int i = 0; i < 20 && old.Count(w => w.IsAlive) > 0; i++) { Settle(100); GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
            Check("closed windows are given back to memory", old.Count(w => w.IsAlive) == 0, old.Count(w => w.IsAlive) + " of " + old.Count + " still held");
            Downloads.Jobs.Clear();
            TestNavMark();
            TestUi2(work);
            TestUi3(work);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static string ReopenPage(MainUi m)
        {
            m.GoTo("queue");
            m.ForceClose(); Settle();
            MainUi n = OpenUi();
            string p = n.TestPage;
            n.ForceClose(); Settle();
            return p;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void OpenAndClose(List<WeakReference> refs)
        {
            MainUi m = OpenUi();
            foreach (string p in new[] { "queue", "convert", "history", "settings", "download" }) { m.GoTo(p); Settle(40); }
            m.TestQueue.SelectedIndex = 0;
            m.Toast("bye");
            refs.Add(new WeakReference(m)); refs.Add(new WeakReference(m.W));
            m.ForceClose(); Settle(60);
        }

        static IEnumerable<T> Logical<T>(DependencyObject d) where T : DependencyObject
        {
            foreach (object o in LogicalTreeHelper.GetChildren(d))
            {
                DependencyObject c = o as DependencyObject;
                if (c == null) continue;
                T t = c as T; if (t != null) yield return t;
                foreach (T x in Logical<T>(c)) yield return x;
            }
        }
    }
}
