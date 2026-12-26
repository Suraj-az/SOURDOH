using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SOURDOH
{
    public partial class MainUi
    {
        internal ListBox TestConvList { get { return lstConv; } }
        internal ListBox TestHistList { get { return lstHistory; } }
        internal TextBox TestHistFilter { get { return txtHistFilter; } }
        internal string TestConvertButton { get { RefreshConvert(); return txtConvertBtn.Text + (btnConvert.IsEnabled ? "" : " (off)"); } }
        internal string TestRunBar { get { RefreshConvert(); return txtCvStatus.Text + " | " + txtCvDetail.Text; } }
        internal string TestScope { get { return txtAnalysisScope.Text; } }
        internal string TestNotes { get { IEnumerable<Note> n = icNotes.ItemsSource as IEnumerable<Note>; return n == null ? "" : string.Join(" / ", n.Select(x => x.Level + ": " + x.Text)); } }
        internal string TestSetupState { get { return ((ComboBoxItem)cmbSetup.SelectedItem).Content + " | " + txtSetupHint.Text + " | reset " + btnSetupReset.IsEnabled + " save " + btnSetupSave.IsEnabled + " delete " + btnSetupDelete.IsEnabled; } }
        internal void TestPickSetup(string id) { Cb.Sel(cmbSetup, id); }
        internal void TestResetSetup() { btnSetupReset.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); }
        internal void TestStoreSetup(string name) { StoreSetup(name); }
        internal void TestQuality(double v) { sldQuality.Value = v; }
        internal void TestTrim(string a, string b) { txtTrimStart.Text = a; txtTrimEnd.Text = b; }
        internal string TestTrimState { get { return txtStTrim.Text + " | " + txtTrimHint.Text; } }
        internal void TestStart() { StartConvert(); }
        internal bool TestStarting { get { return _cvStarting; } }
        internal void TestRetry(ConvItem it) { RetryConv(new[] { it }); }
        internal string TestMenu(bool history)
        {
            ContextMenu m = new ContextMenu();
            if (history) FillHistMenu(m, (HistoryItem)lstHistory.SelectedItem); else FillConvMenu(m, (ConvItem)lstConv.SelectedItem);
            return string.Join(", ", m.Items.OfType<MenuItem>().Where(x => x.IsEnabled).Select(x => x.Header));
        }

        // texts and controls that stick out of the area they were given (page: "convert" or "history")
        internal List<string> TestClipped(string page)
        {
            List<string> bad = new List<string>();
            Grid g = PageGrid(page); g.UpdateLayout();
            Walk(g, g, new Rect(0, 0, g.ActualWidth, g.ActualHeight), bad);
            return bad;
        }

        static void Walk(DependencyObject d, Grid page, Rect area, List<string> bad)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                FrameworkElement f = VisualTreeHelper.GetChild(d, i) as FrameworkElement;
                if (f == null) { DependencyObject c = VisualTreeHelper.GetChild(d, i); Walk(c, page, area, bad); continue; }
                if (!f.IsVisible || f is System.Windows.Controls.Primitives.ScrollBar) continue;
                Rect a = area;
                if (f is ScrollContentPresenter) { Point o = f.TranslatePoint(new Point(), page); a = new Rect(o.X, -100000, f.ActualWidth, 200000); }
                TextBlock t = f as TextBlock;
                bool control = f is Button || f is ComboBox || f is CheckBox || f is TextBox || f is Slider || f is System.Windows.Controls.Primitives.ToggleButton;
                if ((t != null && t.Text.Length > 0) || control)
                {
                    Rect r = new Rect(f.TranslatePoint(new Point(), page), new Size(f.ActualWidth, f.ActualHeight));
                    string name = t != null ? "“" + U.Trunc(t.Text, 50) + "”" : f.GetType().Name + " " + f.Name;
                    if (r.Left < a.Left - 1 || r.Right > a.Right + 1 || r.Top < a.Top - 1 || r.Bottom > a.Bottom + 1) bad.Add(name + " leaves the page: " + r);
                    else
                    {
                        Geometry clip = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(f);
                        if (clip != null && (clip.Bounds.Width < f.ActualWidth - 1 || clip.Bounds.Height < f.ActualHeight - 1)) bad.Add(name + " is cut: " + clip.Bounds.Size + " of " + f.ActualWidth + "×" + f.ActualHeight);
                        else if (t != null && t.TextWrapping == TextWrapping.NoWrap && t.TextTrimming != TextTrimming.None && string.IsNullOrEmpty(t.ToolTip as string) && !(t.Parent is DockPanel && t.Name.StartsWith("txtSt")))
                        {
                            FormattedText ft = new FormattedText(t.Text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(t.FontFamily, t.FontStyle, t.FontWeight, t.FontStretch), t.FontSize, Brushes.Black, null, TextFormattingMode.Ideal, 1.0);
                            if (ft.Width > t.ActualWidth + 2) bad.Add(name + " is shortened without a tooltip");
                        }
                    }
                }
                Walk(f, page, a, bad);
            }
        }

        internal static ConvItem DemoConv(string path, string kind, string v, int w, int h, double dur, double mb, string audio)
        {
            ProbeInfo p = new ProbeInfo { Path = path, Kind = kind, Size = (long)(mb * 1048576), Duration = dur, VCodec = v, W = w, H = h, Fps = kind == "video" ? 23.976 : 0, HasVideo = kind != "audio", HasAudio = audio.Length > 0, ACodec = audio, ARate = 48000, AChannels = 2, AStreams = 1, ABitrate = audio.Length > 0 ? 192000 : 0, PixFmt = "yuv420p" };
            if (dur > 0) p.Bitrate = p.Size * 8.0 / dur;
            if (p.HasAudio) p.Audio.Add(new AudioTrack { Codec = p.ACodec, Rate = p.ARate, Channels = p.AChannels, Bitrate = p.ABitrate });
            return new ConvItem { Path = path, Probe = p, Info = p.Summary, KindIcon = kind == "image" ? "\uEB9F" : kind == "audio" ? "\uE8D6" : "\uE714", Status = "ready", StatusText = "Ready", Indeterminate = false };
        }

        static void State(ConvItem it, string status, string text, double progress, string info) { it.Status = status; it.StatusText = text; it.Progress = progress; if (info != null) it.Info = info; it.Output = Path.ChangeExtension(it.Path, ".out.mp4"); }

        // One step of a screenshot: "convert:files+size+bottom". Invented files, nothing runs.
        internal void TestScene(string step)
        {
            int eq = step.IndexOf('='); string arg = eq > 0 ? step.Substring(eq + 1) : ""; if (eq > 0) step = step.Substring(0, eq);
            Cv["AutoMeasure"] = false;
            switch (step)
            {
                case "files":
                case "work":
                    Converter.Items.Clear();
                    Converter.Items.Add(DemoConv(@"D:\Footage\Harbour\Beacon_SH010_v02.mkv", "video", "av1", 3840, 2160, 634, 903, "opus"));
                    Converter.Items.Add(DemoConv(@"D:\Footage\Harbour\Interview with the lighthouse keeper, second take, camera B (final, really final, export 3).mov", "video", "prores", 1920, 1080, 75, 1650, "pcm_s16le"));
                    Converter.Items.Add(DemoConv(@"D:\Footage\Harbour\Dunes_SH020_v03.webm", "video", "vp9", 1280, 720, 3725, 410, "opus"));
                    Converter.Items.Add(DemoConv(@"D:\Music\Night drive.flac", "audio", "", 0, 0, 241, 31, "flac"));
                    Converter.Items.Add(DemoConv(@"D:\Stills\Lanterns.png", "image", "png", 4032, 3024, 0, 18, ""));
                    Converter.Items.Add(DemoConv(@"D:\Footage\Harbour\Orbit_SH050_v01.mp4", "video", "h264", 1920, 1080, 12, 9, "aac"));
                    if (step == "work")
                    {
                        State(Converter.Items[0], "done", "Done", 100, "→ Beacon_SH010_v02.mp4  ·  412.0 MB (46% of the original)");
                        State(Converter.Items[1], "running", "Converting", 37, "2.4× real time  ·  0:21 left");
                        State(Converter.Items[2], "queued", "Queued", 0, "→ Dunes_SH020_v03.mp4");
                        State(Converter.Items[3], "skipped", "Skipped", 0, "Not convertible to MP4");
                        State(Converter.Items[4], "error", "Can't read", 0, "Not a media file FFmpeg can read: D:\\Stills\\Lanterns.png: Invalid data found when processing input, the header is damaged or the download never finished");
                        State(Converter.Items[5], "failed", "Failed", 12, "No space left on device");
                    }
                    break;
                case "odd": ConvItem odd = DemoConv(@"D:\Footage\Harbour\Odd.mkv", "video", "av1", 1920, 1080, 60, 40, "opus"); odd.Probe.Audio.Clear(); Converter.Items.Add(odd); break;
                case "many": Converter.Items.Clear(); for (int i = 0; i < 500; i++) Converter.Items.Add(DemoConv(@"D:\Footage\Batch\clip_" + (i + 1).ToString("000") + ".mkv", "video", "av1", 1920, 1080, 60 + i, 40 + i % 9, "opus")); break;
                case "empty": Converter.Items.Clear(); History.Items.Clear(); break;
                case "paused": foreach (ConvItem i in Converter.Items.Where(x => x.Status == "running")) { i.Suspended = true; i.StatusText = "Paused"; } break;
                case "pick": lstConv.UnselectAll(); foreach (string n in arg.Split('.')) lstConv.SelectedItems.Add(Converter.Items[int.Parse(n)]); break;
                case "set": foreach (string kv in arg.Split('&')) { string[] x = kv.Split('*'); double d; Cv[x[0]] = x[1] == "true" ? (object)true : double.TryParse(x[1], out d) && x[0] != "Res" ? (object)d : x[1]; } LoadCvToUi(); CvChanged(); break;
                case "cmd": txtCommand.Visibility = Visibility.Visible; break;
                case "details": _cvDetailsOpen = true; LayoutConvert(); break;
                case "open": foreach (Expander x in new[] { expCvPicture, expCvSound, expCvTrim, expCvOutput }) x.IsExpanded = true; break;
                case "scroll": cvScroll2().ScrollToVerticalOffset(U.ToNum(arg, 0)); break;
                case "notes": cvDetails.ScrollToEnd(); break;
                case "history":
                    History.Items.Clear();
                    string[] names = { "Big Buck Bunny 60fps 4K - Official Blender Foundation Short Film", "Me at the zoo", "COSTA RICA IN 4K 60fps HDR (ULTRA HD), the complete director's cut with commentary and a title nobody could ever read in one go", "Lofi hip hop radio", "How to sharpen a knife" };
                    int count = (int)U.ToNum(arg, 14); DateTime at = DateTime.Now.AddMinutes(-4);
                    for (int i = 0; i < count; i++)
                    {
                        History.Items.Add(new HistoryItem { Title = names[i % 5] + (i >= 5 ? " " + (i + 1) : ""), Url = "https://www.youtube.com/watch?v=" + i.ToString("00000000000"), File = i % 4 == 1 ? "C:\\nope\\gone.mp4" : AppPaths.Exe, Channel = i % 5 == 1 ? "jawed" : "Blender", Preset = i % 3 == 0 ? "Best quality MP4" : "MP3 audio (320 kbps)", Size = 798000L * (i + 3), Duration = 19 + i * 7, Date = at });
                        at = at.AddHours(i < 4 ? -2 : -9);
                    }
                    break;
                case "find": txtHistFilter.Text = arg; break;
                case "hpick": lstHistory.SelectedItem = _histRows.OfType<HistoryItem>().Skip((int)U.ToNum(arg, 0)).First(); break;
                case "hend": lstHistory.ScrollIntoView(_histRows.Last()); break;
            }
        }
        ScrollViewer cvScroll2() { return (ScrollViewer)W.FindName("cvScroll"); }
    }

    public static partial class Tests
    {
// Convert and History pages in a real window (on the hidden desktop the test runs on)
        static void TestUi2(string work)
        {
            Section("ui: convert and history pages");
            if (Application.Current == null) { new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; }
            UiRes.Load(Application.Current); Themes.Apply();
            string dir = Path.Combine(work, "ui2"); Directory.CreateDirectory(dir);
            Converter.Items.Clear(); History.Items.Clear();
            Conf.S["ConvSetups"] = new List<object>(); Conf.S["Convert"] = Conf.Defaults().H("Convert");
            Hash cv = Conf.S.H("Convert"); cv["AutoMeasure"] = false; cv["TrimStart"] = "0:10";

            // ---- without a window
            string media = Path.Combine(dir, "media"), sub = Path.Combine(media, "b sub"); Directory.CreateDirectory(sub);
            foreach (string f in new[] { "2.mp4", "1.mkv", "notes.txt", "b sub\\3.PNG" }) File.WriteAllText(Path.Combine(media, f), "x");
            bool more;
            List<string> got = MainUi.CollectMedia(new[] { media, Path.Combine(media, "notes.txt"), "Z:\\nope\\gone.mp4" }, 100, out more);
            Check("folders give their media files in order, files named directly are taken as they are", string.Join(",", got.Select(Path.GetFileName)) == "1.mkv,2.mp4,3.PNG,notes.txt" && !more, string.Join(",", got.Select(Path.GetFileName)));
            MainUi.CollectMedia(new[] { media }, 2, out more); Check("a huge folder stops at the limit and says so", more);
            Check("pasted paths", string.Join("|", MainUi.PathsFromText("\"C:\\a b\\x.mp4\"\r\nhello\r\n\\\\nas\\v\\y.mkv")) == "C:\\a b\\x.mp4|\\\\nas\\v\\y.mkv");
            DateTime today = new DateTime(2026, 11, 13);
            Check("day names", string.Join(",", new[] { today, today.AddDays(-1), today.AddDays(-2), new DateTime(2025, 11, 12) }.Select(d => HistDay.Name(d, today))) == "Today,Yesterday,11 November,12 November 2025");

            int handlers = Handlers(Converter.Items), histHandlers = Handlers(History.Items);
            MainUi m = new MainUi();
            m.W.WindowStartupLocation = WindowStartupLocation.Manual; m.W.Left = -30000; m.W.Top = -30000; m.W.ShowActivated = false;
            Action settle = () => { Stopwatch w = Stopwatch.StartNew(); PumpUntil(() => w.ElapsedMilliseconds > 450, 2000); };
            m.W.Width = 1060; m.W.Height = 640; m.W.Show(); m.GoTo("convert"); settle();
            Check("a trim from the last session is not applied to new files", Conf.S.H("Convert").S("TrimStart") == "");

            // ---- nothing cut off: every format, the smallest window, a scaled interface and a big window
            List<string> cut = new List<string>();
            foreach (string size in new[] { "1060x640x1", "1060x640x1.25", "1280x840x1", "1920x1080x1" })
            {
                string[] x = size.Split('x'); m.W.Width = U.ToNum(x[0], 0); m.W.Height = U.ToNum(x[1], 0); Conf.S.H("UI")["Scale"] = U.ToNum(x[2], 1); m.ApplyScale();
                m.GoTo("convert"); m.TestScene("work"); m.TestScene("open"); settle(); cut.AddRange(m.TestClipped("convert").Select(c => size + " work: " + c));
                m.TestScene("files"); m.TestScene("set=RateMode*size"); settle(); cut.AddRange(m.TestClipped("convert").Select(c => size + " size: " + c));
                m.TestScene("set=RateMode*quality");
                foreach (string t in new[] { "v-hevc", "v-prores", "r-mkv", "g-gif", "a-flac", "i-jpg", "i-webp", "i-png" })
                {
                    m.TestScene("set=Target*" + t); m.W.UpdateLayout(); cut.AddRange(m.TestClipped("convert").Select(c => size + " " + t + ": " + c));
                }
                m.TestScene("set=Target*v-h264"); m.TestScene("details"); settle(); cut.AddRange(m.TestClipped("convert").Select(c => size + " details: " + c));
                m.TestScene("history"); m.GoTo("history"); settle(); cut.AddRange(m.TestClipped("history").Select(c => size + " history: " + c));
            }
            cut = cut.Distinct().ToList();
            Check("nothing is cut off on the two pages in any size and format", cut.Count == 0, string.Join("\n        ", cut.Take(25)));
            Conf.S.H("UI")["Scale"] = 1.0; m.ApplyScale(); m.W.Width = 1280; m.W.Height = 840;

            // ---- what Convert will do
            m.GoTo("convert"); m.TestScene("files"); settle();
            Check("the button counts the files that can become the format", m.TestConvertButton == "Convert 4 files" && m.TestRunBar.Contains("4 of 6 files to H.264"), m.TestConvertButton + " | " + m.TestRunBar);
            Check("and the card above agrees with it", !m.TestVerdict.Contains("Can't convert") && m.TestScope.Contains("2 can't become H.264"), m.TestVerdict + " | " + m.TestScope);
            m.TestScene("odd"); settle();
            Check("one file that can't be worked out leaves the others alone", !m.TestVerdict.Contains("Can't convert") && m.TestScope.Contains("1 couldn't be worked out"), m.TestVerdict + " | " + m.TestScope);
            m.TestScene("files"); settle();
            m.TestScene("pick=0.1"); settle();
            Check("a selection narrows it down", m.TestConvertButton == "Convert 2 selected" && m.TestRunBar.StartsWith("2 of 6 files selected"), m.TestConvertButton + " | " + m.TestRunBar);
            m.TestScene("pick=3"); settle();
            Check("a selection that can't be converted never falls back to the other files", m.TestConvertButton == "Convert (off)" && m.TestRunBar.Contains("can't become H.264"), m.TestConvertButton + " | " + m.TestRunBar);
            Check("the notes say why", m.TestVerdict.StartsWith("Can't convert") && m.TestNotes.Contains("audio file"), m.TestVerdict + " | " + m.TestNotes);
            m.TestScene("work"); settle();
            Check("running files are left alone", m.TestConvertButton == "Convert" && m.TestRunBar.StartsWith("Converting 1 of 2"), m.TestConvertButton + " | " + m.TestRunBar);

            // ---- presets
            Conf.S["Convert"] = Conf.Defaults().H("Convert"); Conf.S.H("Convert")["AutoMeasure"] = false; Conf.S.H("Convert")["Suffix"] = "_x"; m.GoTo("convert");
            Check("the defaults are the standard preset", m.TestSetupState.StartsWith("Standard |") && m.TestSetupState.Contains("reset False"), m.TestSetupState);
            string builtin = ConvSetups.All().First(c => ConvSetups.Builtin(c.Id) && !MainUi.SameSetup(Conf.S.H("Convert"), c.Options)).Id;
            m.TestPickSetup(builtin);
            Check("picking a preset applies it and leaves the output settings alone", MainUi.SameSetup(Conf.S.H("Convert"), ConvSetups.All().First(c => c.Id == builtin).Options) && Conf.S.H("Convert").S("Suffix") == "_x" && m.TestSetupState.Contains("delete False"), m.TestSetupState);
            m.TestPickSetup("standard"); m.TestQuality(-1);
            Check("the slider's right end is the best quality", Conf.S.H("Convert").I("Quality") == 1, m.TestSetupState);
            m.TestStoreSetup("Mine"); Check("a saved preset is selected and can be deleted", m.TestSetupState.StartsWith("Mine |") && m.TestSetupState.Contains("delete True"), m.TestSetupState);
            m.TestQuality(-4); Check("a change is named", m.TestSetupState.StartsWith("Custom | Changed from “Mine”"), m.TestSetupState);
            m.TestResetSetup(); Check("Reset goes back to the preset", m.TestSetupState.StartsWith("Mine |") && Conf.S.H("Convert").I("Quality") == 1, m.TestSetupState);
            m.TestPickSetup("standard");

            // ---- trim
            m.TestTrim("abc", ""); Check("a trim that isn't a time is reported", m.TestTrimState.StartsWith("Check the times | “abc”"), m.TestTrimState);
            m.TestTrim("2:00", "1:00"); Check("an end before the start is reported", m.TestTrimState.Contains("has to come after"), m.TestTrimState);
            m.TestTrim("0:30", "1:10"); Check("a trim shows on the folded section", m.TestTrimState.StartsWith("0:30 – 1:10"), m.TestTrimState);
            m.TestTrim("", "");

            // ---- real files
            if (Tools.HasFfmpeg)
            {
                string wav = Ff(dir, "tone.wav", "-f", "lavfi", "-i", "sine=frequency=440:duration=2"), png = Ff(dir, "dot.png", "-f", "lavfi", "-i", "color=red:s=32x32", "-frames:v", "1");
                Converter.Items.Clear(); Converter.Init();
                Conf.S.H("Convert")["Target"] = "a-mp3"; m.GoTo("convert");
                string bad = Path.Combine(dir, "broken.mp4"); File.WriteAllText(bad, "nothing");
                m.AddConvertPaths(new[] { wav, bad });
                PumpUntil(() => Converter.Items.Count == 2 && Converter.Items.All(i => i.Status != "probing"), 15000); settle();
                Check("an unreadable file says so and doesn't stop the others", Converter.Items[1].Status == "error" && m.TestConvertButton == "Convert", Converter.Items[1].Info + " | " + m.TestConvertButton);
                m.TestStart(); PumpUntil(() => !m.TestStarting && Converter.Items[0].Status != "ready" && Converter.Items[0].Status != "queued" && Converter.Items[0].Status != "running", 20000); settle();
                Check("Convert converts", Converter.Items[0].Status == "done" && File.Exists(Path.Combine(dir, "tone_x.mp3")), Converter.Items[0].Status + " " + Converter.Items[0].Info);
                Check("the run bar sums up", m.TestRunBar.StartsWith("1 converted"), m.TestRunBar);
                File.Copy(wav, bad, true); m.TestRetry(Converter.Items[1]);
                PumpUntil(() => Converter.Items.All(i => i.Status != "probing"), 15000);
                Check("Try again reads a repaired file, in the same place", Converter.Items.Count == 2 && Converter.Items[1].Path == bad && Converter.Items[1].Status == "ready", Converter.Items[1].Status);
                ConvItem again = Converter.Items[1]; again.Options = Conf.S.H("Convert").Copy(); again.Options["Target"] = "a-flac"; again.Status = "failed";
                m.TestRetry(again); PumpUntil(() => again.Status == "done" || again.Status == "failed", 20000);
                Check("Try again uses the settings the file had", again.Status == "done" && again.Output.EndsWith(".flac"), again.Output + " " + again.Info);

                // 500 files at once: the window has to keep answering
                string batch = Path.Combine(dir, "batch"); Directory.CreateDirectory(batch);
                for (int i = 0; i < 500; i++) File.Copy(png, Path.Combine(batch, "p" + i.ToString("000") + ".png"), true);
                Converter.Items.Clear(); Conf.S.H("Convert")["Target"] = "i-jpg"; m.GoTo("convert");
                double worst = 0; Stopwatch beat = Stopwatch.StartNew(), all = Stopwatch.StartNew();
                System.Windows.Threading.DispatcherTimer t2 = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(15) };
                t2.Tick += (s, e) => { worst = Math.Max(worst, beat.Elapsed.TotalMilliseconds); beat.Restart(); }; t2.Start();
                m.AddConvertPaths(new[] { batch });
                PumpUntil(() => Converter.Items.Count == 500 && Converter.Items.All(i => i.Status == "ready"), 60000);
                double read = all.Elapsed.TotalSeconds; settle(); settle();
                m.TestConvList.SelectAll(); settle(); m.TestConvList.UnselectAll(); settle(); t2.Stop();
                Check("500 files are added without freezing the window", Converter.Items.Count == 500 && worst < 400 && m.TestConvertButton == "Convert all 500", "read in " + U.F(read, "0.0") + " s, longest pause " + U.F(worst, "0") + " ms, " + m.TestConvertButton);
                Check("only the rows on screen exist", Realized(m.TestConvList) < 40, Realized(m.TestConvList) + " rows");
            }

            // ---- history
            m.GoTo("history"); History.Items.Clear(); settle();
            for (int i = 0; i < 5; i++) History.Items.Add(H("Clip " + i, DateTime.Today.AddHours(-i * 12), i == 1 ? Path.Combine(dir, "gone.mp4") : AppPaths.Exe));
            Check("grouped by day, newest first", Days(m) == "Today: Clip 0; Yesterday: Clip 1, Clip 2; " + HistDay.Name(DateTime.Today.AddDays(-2), DateTime.Today) + ": Clip 3, Clip 4", Days(m));
            settle(); PumpUntil(() => History.Items[1].Missing, 4000);
            Check("a missing file is found in the background", History.Items[1].Missing && !History.Items[0].Missing);
            m.TestHistList.SelectedItem = History.Items[2];
            HistoryItem fresh = H("Fresh", DateTime.Now, AppPaths.Exe); History.Items.Insert(0, fresh);
            Check("a finished download goes on top and the selection stays", Days(m).StartsWith("Today: Fresh, Clip 0") && ((HistoryItem)m.TestHistList.SelectedItem).Title == "Clip 2", Days(m));
            Check("the row menu", m.TestMenu(true) == "Open, Show in folder, Convert, Download again, Open on the Download page, Copy link, Copy file path, Remove from history", m.TestMenu(true));
            History.Items.Remove(fresh); History.Items.RemoveAt(0);
            Check("an empty day disappears", Days(m).StartsWith("Yesterday: Clip 1"), Days(m));
            m.TestHistFilter.Text = "clip 4"; Check("search", Days(m).EndsWith(": Clip 4") && !Days(m).Contains("Clip 3"), Days(m));
            m.TestHistFilter.Text = "";
            History.Items.Clear(); for (int i = 0; i < 5000; i++) History.Items.Add(H("Entry " + i, DateTime.Now.AddHours(-i), AppPaths.Exe));
            Stopwatch sw = Stopwatch.StartNew(); m.TestHistFilter.Text = "entry"; m.W.UpdateLayout(); double ms = sw.Elapsed.TotalMilliseconds;
            m.TestHistList.ScrollIntoView(m.TestHistList.Items[m.TestHistList.Items.Count - 1]); m.W.UpdateLayout();
            Check("5,000 entries: searching is instant and only the rows on screen exist", ms < 500 && Realized(m.TestHistList) < 60, U.F(ms, "0") + " ms, " + Realized(m.TestHistList) + " rows");

            m.ForceClose(); settle();
            Check("a closed window lets go of the lists", Handlers(Converter.Items) == handlers && Handlers(History.Items) == histHandlers, Handlers(Converter.Items) + "/" + handlers + " " + Handlers(History.Items) + "/" + histHandlers);
            Converter.Items.Clear(); History.Items.Clear();
            Conf.S["Convert"] = Conf.Defaults().H("Convert"); Conf.S["ConvSetups"] = new List<object>();
        }

        static HistoryItem H(string title, DateTime at, string file) { return new HistoryItem { Title = title, Url = "https://example.com/" + title.Replace(" ", ""), File = file, Channel = "Tester", Preset = "Best quality MP4", Size = 1000000, Duration = 60, Date = at }; }

        static string Days(MainUi m)
        {
            string r = "";
            foreach (object o in m.TestHistList.Items) r += o is HistDay ? (r.Length > 0 ? "; " : "") + ((HistDay)o).Text + ": " : (r.EndsWith(": ") ? "" : ", ") + ((HistoryItem)o).Title;
            return r;
        }

        static int Realized(ListBox lb) { VirtualizingStackPanel p = MainUi.FindChild<VirtualizingStackPanel>(lb); return p == null ? -1 : p.Children.Count; }

        static int Handlers(object collection)
        {
            Type t = collection.GetType(); System.Reflection.FieldInfo f = null;
            while (t != null && f == null) { f = t.GetField("CollectionChanged", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic); t = t.BaseType; }
            Delegate d = f == null ? null : (Delegate)f.GetValue(collection);
            // the window's own handlers; list views hold on weakly and go with it
            return d == null ? 0 : d.GetInvocationList().Count(x => x.Target is MainUi);
        }
    }
}
