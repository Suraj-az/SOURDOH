using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SOURDOH
{
    public static class Cb
    {
        public static void Fill(ComboBox cb, params string[] valueLabel)
        {
            cb.Items.Clear();
            for (int i = 0; i + 1 < valueLabel.Length; i += 2) cb.Items.Add(new ComboBoxItem { Content = valueLabel[i + 1], Tag = valueLabel[i] });
        }
        public static void Header(ComboBox cb, string text)
        {
            cb.Items.Add(new ComboBoxItem { Content = text, IsEnabled = false, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Padding = new Thickness(10, 9, 10, 3) });
        }
        public static void Add(ComboBox cb, string value, string label) { cb.Items.Add(new ComboBoxItem { Content = label, Tag = value }); }
        public static void Sel(ComboBox cb, string v)
        {
            foreach (object o in cb.Items) { ComboBoxItem it = o as ComboBoxItem; if (it != null && it.IsEnabled && string.Equals(it.Tag as string, v, StringComparison.OrdinalIgnoreCase)) { cb.SelectedItem = it; return; } }
            if (cb.SelectedIndex < 0) foreach (object o in cb.Items) { ComboBoxItem it = o as ComboBoxItem; if (it != null && it.IsEnabled && it.Tag != null) { cb.SelectedItem = it; return; } }
        }
        public static string Val(ComboBox cb) { ComboBoxItem it = cb.SelectedItem as ComboBoxItem; return it == null ? "" : (it.Tag as string ?? ""); }
    }

    public partial class MainUi
    {
        [X] TextBlock txtFilePreview, txtSites, txtLinkCount, txtLinksTitle, txtFetchHint, txtBefore, txtMoreSum, txtNoChapters, txtPlNone, txtSetupText, txtSetupState, txtSetupError;
        [X] StackPanel pnlMoreVideo, pnlMoreAudio, pnlMoreSubs, pnlSponsor, pnlSetupBusy, pnlSetupButtons, stSetup;
        [X] Border urlCard, linkCount, pnlBefore;
        [X] ItemsControl icLinks;
        [X] ProgressBar barSetup, barLoading;
        [X] TextBox txtUrl, txtSubLangs, txtSubLangsVideo, txtSecStart, txtSecEnd, txtFolder, txtTemplate, txtPlFilter;
        [X] TextBlock urlHint, txtEmptyKeys, txtLoading, txtFetchError, txtDur, txtTitle, txtChannel, txtDesc, txtPlTitle, txtPlInfo, txtPresetHint, txtCustom, txtSelection, txtSelectionSub, txtDownloadBtn;
        [X] Button btnPaste, btnFetch, btnCancelFetch, btnRetryFetch, btnErrDownload, btnLoadPlaylist, btnPlAll, btnPlNone, btnPlOpen, btnPresetDefault, btnPresetReset, btnPresetSave, btnPresetDelete, btnClearCustom,
                   btnFolder, btnOpenFolder, btnAddPaused, btnDownload, btnSetup, btnSetupOther, btnBeforeOpen, btnBeforeReveal;
        [X] StackPanel stEmpty, stLoading;
        [X] ScrollViewer stVideo, stError, optScroll;
        [X] DockPanel stPlaylist, stLinks;
        [X] Border thumbHost, durBadge, plBanner;
        [X] WrapPanel chips;
        [X] ListBox lstEntries, lstFormats;
        [X] ComboBox cmbPreset, cmbQuality, cmbCodec, cmbContainer, cmbMaxFps, cmbAudioFormat, cmbAudioQuality, cmbThumbFormat, cmbSubFormat, cmbSponsor, cmbAfter;
        [X] ToggleButton segVideo, segAudio, segVideoOnly, segThumb, segSubs;
        [X] Grid pnlVideoOpts, pnlAudioOpts, pnlSubsOpts, pnlThumbOpts;
        [X] CheckBox chkEmbedMeta, chkEmbedChapters, chkEmbedThumb, chkEmbedSubs, chkWriteSubs, chkAutoSubs, chkKeyframes, chkDeleteAfter, chkWriteDesc, chkWriteInfo, chkLiveStart, chkSplitChapters, chkNormalize;
        [X] Expander expExtras, expFormats;

        Hash _opt;
        MediaInfo _info;
        int _fetchId, _resolveId;
        bool _fetchCancel, _optLoading, _formatsLoading;
        string _presetId, _resolvedExt, _fetchUrl;
        HistoryItem _before;
        DispatcherTimer _resolveTimer, _beforeTimer;
        ICollectionView _entriesView;
        readonly Dictionary<ComboBox, string> _optCombos = new Dictionary<ComboBox, string>();
        readonly Dictionary<CheckBox, string> _optChecks = new Dictionary<CheckBox, string>();
        readonly Dictionary<TextBox, string> _optTexts = new Dictionary<TextBox, string>();

        void InitDownload()
        {
            Cb.Fill(cmbQuality, "best", "Best available", "2160", "Up to 4K (2160p)", "1440", "Up to 1440p", "1080", "Up to 1080p", "720", "Up to 720p", "480", "Up to 480p", "360", "Up to 360p", "240", "Up to 240p");
            Cb.Fill(cmbCodec, "any", "Best available", "h264", "Prefer H.264 (most compatible)", "vp9", "Prefer VP9", "av1", "Prefer AV1 (smallest)", "h265", "Prefer H.265 / HEVC");
            Cb.Fill(cmbContainer, "auto", "Automatic (MP4, or MKV if needed)", "mp4", "MP4", "mkv", "MKV", "webm", "WebM", "mov", "MOV");
            Cb.Fill(cmbMaxFps, "any", "Highest available", "60", "Up to 60 fps", "30", "Up to 30 fps");
            Cb.Fill(cmbAudioFormat, "best", "Original (no re-encoding)", "mp3", "MP3", "m4a", "M4A / AAC", "opus", "Opus", "flac", "FLAC (lossless container)", "wav", "WAV", "aac", "AAC (raw .aac)", "alac", "ALAC (Apple lossless)");
            Cb.Fill(cmbAudioQuality, "best", "Best (VBR)", "320", "320 kbps", "256", "256 kbps", "192", "192 kbps", "160", "160 kbps", "128", "128 kbps", "96", "96 kbps");
            Cb.Fill(cmbThumbFormat, "jpg", "JPG", "png", "PNG", "webp", "WebP", "original", "As provided");
            Cb.Fill(cmbSubFormat, "srt", "SRT", "vtt", "VTT", "ass", "ASS", "lrc", "LRC (lyrics)", "original", "As provided");
            Cb.Fill(cmbSponsor, "off", "Off", "mark", "Mark as chapters", "remove", "Cut them out");
            cmbAfter.Items.Clear();
            Cb.Add(cmbAfter, "none", "Keep it as it is");
            foreach (ConvTarget t in Targets.All.Where(x => x.Kind != "image")) Cb.Add(cmbAfter, t.Id, "Convert to " + t.Label.Split('(')[0].Trim());

            foreach (var kv in new Dictionary<ComboBox, string> { { cmbQuality, "Quality" }, { cmbCodec, "Codec" }, { cmbContainer, "Container" }, { cmbMaxFps, "MaxFps" }, { cmbAudioFormat, "AudioFormat" },
                     { cmbAudioQuality, "AudioQuality" }, { cmbThumbFormat, "ThumbFormat" }, { cmbSubFormat, "SubFormat" }, { cmbSponsor, "SponsorBlock" }, { cmbAfter, "AfterDownload" } })
            {
                ComboBox cb = kv.Key; string key = kv.Value;
                _optCombos[cb] = key;
                cb.SelectionChanged += (s, e) => { if (_optLoading) return; _opt[key] = Cb.Val(cb); OptChanged(key); };
            }
            foreach (var kv in new Dictionary<CheckBox, string> { { chkEmbedMeta, "EmbedMeta" }, { chkEmbedChapters, "EmbedChapters" }, { chkEmbedThumb, "EmbedThumb" },
                     { chkEmbedSubs, "EmbedSubs" }, { chkWriteSubs, "WriteSubs" }, { chkAutoSubs, "AutoSubs" }, { chkKeyframes, "KeyframeCuts" }, { chkDeleteAfter, "DeleteAfterConvert" },
                     { chkWriteDesc, "WriteDescription" }, { chkWriteInfo, "WriteInfoJson" }, { chkLiveStart, "LiveFromStart" }, { chkSplitChapters, "SplitChapters" }, { chkNormalize, "Normalize" } })
            {
                CheckBox c = kv.Key; string key = kv.Value;
                _optChecks[c] = key;
                c.Click += (s, e) => { if (_optLoading) return; _opt[key] = c.IsChecked == true; OptChanged(key); };
            }
            foreach (var kv in new Dictionary<TextBox, string> { { txtSubLangs, "SubLangs" }, { txtSubLangsVideo, "SubLangs" }, { txtSecStart, "SectionStart" }, { txtSecEnd, "SectionEnd" } })
            {
                TextBox t = kv.Key; string key = kv.Value;
                _optTexts[t] = key;
                t.TextChanged += (s, e) =>
                {
                    if (_optLoading) return;
                    _opt[key] = t.Text.Trim();
                    _optLoading = true;
                    foreach (var twin in _optTexts) if (twin.Value == key && twin.Key != t) twin.Key.Text = t.Text;   // the languages can be typed in two places
                    _optLoading = false;
                    OptChanged(key);
                };
            }
            foreach (ToggleButton seg in new[] { segVideo, segAudio, segVideoOnly, segThumb, segSubs })
            {
                ToggleButton sg = seg;
                sg.Click += (s, e) => { SetMode(sg == segAudio ? "audio" : sg == segVideoOnly ? "videoonly" : sg == segThumb ? "thumb" : sg == segSubs ? "subs" : "video"); };
            }

            FillPresets();
            Hash saved = Conf.S.H("Options");
            _presetId = Conf.S.H("Download").S("LastPreset");
            if (Presets.Get(_presetId) == null) _presetId = Conf.S.H("Download").S("DefaultPreset");
            _opt = Conf.DefaultOptions();
            foreach (var kv in saved) if (_opt.ContainsKey(kv.Key)) _opt[kv.Key] = kv.Value;
            _opt["CustomFormat"] = ""; _opt["CustomLabel"] = "";
            Preset startPreset = Presets.Get(_presetId);
            if (startPreset != null && Json.Write(_opt) == Json.Write(Conf.DefaultOptions())) { _opt = startPreset.Options.Copy(); _opt["CustomFormat"] = ""; _opt["CustomLabel"] = ""; }
            SelectPresetItem(_presetId);
            LoadOptsToUi();
            cmbPreset.SelectionChanged += (s, e) => { if (_optLoading) return; ComboBoxItem it = cmbPreset.SelectedItem as ComboBoxItem; if (it != null && it.Tag != null) ApplyPreset((string)it.Tag); };

            txtFolder.Text = Conf.S.H("Download").S("Folder");
            txtTemplate.Text = "";
            txtFolder.LostFocus += (s, e) => CommitFolder();
            txtFolder.KeyDown += (s, e) => { if (e.Key == Key.Enter) CommitFolder(); };
            txtTemplate.TextChanged += (s, e) => UpdateFilePreview();
            txtUrl.GotKeyboardFocus += (s, e) => urlCard.SetResourceReference(Border.BorderBrushProperty, "Accent");
            txtUrl.LostKeyboardFocus += (s, e) => urlCard.SetResourceReference(Border.BorderBrushProperty, "LineSoft");
            BuildSites();
            btnFolder.Click += (s, e) => { string f = Dialogs.PickFolder(new System.Windows.Interop.WindowInteropHelper(W).Handle, "Download folder", txtFolder.Text); if (f != null) { txtFolder.Text = f; CommitFolder(); } };
            btnOpenFolder.Click += (s, e) => { if (!CommitFolder()) return; try { Directory.CreateDirectory(txtFolder.Text); } catch { } Shell.Reveal(txtFolder.Text); };

            txtUrl.TextChanged += (s, e) => OnUrlChanged();
            txtUrl.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; Fetch(false); }
            };
            DataObject.AddPastingHandler(txtUrl, (s, e) =>
            {
                if (!e.DataObject.GetDataPresent(DataFormats.UnicodeText)) return;
                string t = e.DataObject.GetData(DataFormats.UnicodeText) as string ?? "";
                // one link into an empty box: read it right away, like the Paste button
                bool whole = txtUrl.SelectionLength == txtUrl.Text.Length;
                if (whole && YtInfo.ExtractUrls(t).Count == 1) Disp().BeginInvoke(new Action(() => { if (W != null && Tools.HasYtDlp && UrlsInBox().Count == 1) Fetch(false); }), DispatcherPriority.Input);
                if (t.IndexOf('\n') < 0 && t.IndexOf('\r') < 0) return;
                e.CancelCommand();
                List<string> urls = YtInfo.ExtractUrls(t);
                txtUrl.SelectedText = urls.Count > 0 ? string.Join(" ", urls) : t.Replace("\r", " ").Replace("\n", " ");
                txtUrl.CaretIndex = txtUrl.Text.Length;
            });
            btnPaste.Click += (s, e) => PasteAndFetch();
            btnFetch.Click += (s, e) => Fetch(false);
            btnCancelFetch.Click += (s, e) => { _fetchCancel = true; _fetchId++; ShowState(Resting()); };
            btnRetryFetch.Click += (s, e) => Fetch(false);
            btnErrDownload.Click += (s, e) => StartDownloads(false, true);
            btnLoadPlaylist.Click += (s, e) => Fetch(true);
            btnPlAll.Click += (s, e) => { foreach (PlaylistEntry x in VisibleEntries()) x.Selected = !x.IsPlaylist; UpdateDownloadButton(); };
            btnPlNone.Click += (s, e) => { foreach (PlaylistEntry x in VisibleEntries()) x.Selected = false; UpdateDownloadButton(); };
            btnPlOpen.Click += (s, e) => { PlaylistEntry x = lstEntries.SelectedItem as PlaylistEntry; if (x == null) { Toast("Select a row first."); return; } txtUrl.Text = x.Url; Fetch(true); };
            lstEntries.MouseDoubleClick += (s, e) => { PlaylistEntry x = lstEntries.SelectedItem as PlaylistEntry; if (x != null && x.IsPlaylist) { txtUrl.Text = x.Url; Fetch(true); } };
            txtPlFilter.TextChanged += (s, e) => { if (_entriesView != null) { _entriesView.Refresh(); Show(txtPlNone, _entriesView.IsEmpty); } };
            lstEntries.KeyDown += (s, e) => { PlaylistEntry x = lstEntries.SelectedItem as PlaylistEntry; if (x != null && e.Key == Key.Space && !(e.OriginalSource is CheckBox)) { x.Selected = !x.Selected; e.Handled = true; } };
            lstFormats.SelectionChanged += (s, e) => OnFormatPick();
            btnClearCustom.Click += (s, e) => ClearCustom(true);
            btnPresetSave.Click += (s, e) => SavePreset();
            btnPresetDelete.Click += (s, e) => DeletePreset();
            btnPresetReset.Click += (s, e) => ApplyPreset(_presetId);
            btnPresetDefault.Click += (s, e) =>
            {
                Conf.S.H("Download")["DefaultPreset"] = _presetId; Conf.Save();
                Preset p = Presets.Get(_presetId);
                FillPresets(); SelectPresetItem(_presetId); UpdatePresetUi();
                Toast("“" + (p == null ? _presetId : p.Name) + "” is now the default for the browser extension and shortcuts.", 4500);
            };
            btnDownload.Click += (s, e) => StartDownloads(false, false);
            btnAddPaused.Click += (s, e) => StartDownloads(true, false);

            _resolveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(380) };
            _resolveTimer.Tick += (s, e) => { _resolveTimer.Stop(); ResolveSelection(); };
            _beforeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _beforeTimer.Tick += (s, e) => { _beforeTimer.Stop(); LookForEarlier(); };
            btnBeforeOpen.Click += (s, e) => { if (_before != null && (File.Exists(_before.File) || Directory.Exists(_before.File))) Shell.Open(_before.File); else { Toast("The file was moved or deleted."); LookForEarlier(); } };
            btnBeforeReveal.Click += (s, e) => { if (_before != null) Shell.Reveal(_before.File); };
            btnSetup.Click += (s, e) => InstallTools();
            btnSetupOther.Click += (s, e) => { GoTo("settings"); ShowSettingsPage("tools"); };
            foreach (ComboBox cb in _optCombos.Keys) NoWheel(cb);
            NoWheel(cmbPreset);
            lstFormats.PreviewMouseWheel += (s, e) =>
            {
                ScrollViewer sv = FindChild<ScrollViewer>(lstFormats);
                if (sv == null || (e.Delta > 0 ? sv.VerticalOffset > 0 : sv.VerticalOffset < sv.ScrollableHeight - 0.5)) return;
                e.Handled = true; PassWheel(lstFormats, e);   // at its end the page goes on scrolling
            };
            ShowState(Resting());
            UpdateDownloadButton();
            UpdateSelectionText(null, 0);
        }

        void CleanupDownload()
        {
            _fetchCancel = true; _fetchId++; _resolveId++;
            _resolveTimer.Stop(); _beforeTimer.Stop();
            barLoading.IsIndeterminate = false; barSetup.IsIndeterminate = false;
            if (_entriesView != null) _entriesView.Filter = null;
        }

        // the wheel scrolls the page, it doesn't change a choice that happens to be under the pointer
        static void NoWheel(ComboBox cb) { cb.PreviewMouseWheel += (s, e) => { if (cb.IsDropDownOpen) return; e.Handled = true; PassWheel(cb, e); }; }
        static void PassWheel(UIElement from, MouseWheelEventArgs e)
        {
            UIElement up = VisualTreeHelper.GetParent(from) as UIElement;
            if (up != null) up.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = from });
        }

        void OnDownloadShown()
        {
            if (!txtFolder.IsKeyboardFocused) txtFolder.Text = Conf.S.H("Download").S("Folder");
            _beforeTimer.Start();
            Disp().BeginInvoke(new Action(() => { if (W != null && _page == "download" && txtUrl.Text.Length == 0) txtUrl.Focus(); }), DispatcherPriority.Input);
        }

        // ---------------------------------------------------------------- presets and options
        void FillPresets()
        {
            bool was = _optLoading; _optLoading = true;
            cmbPreset.Items.Clear();
            string def = Conf.S.H("Download").S("DefaultPreset");
            bool userHeader = false;
            foreach (Preset p in Presets.All())
            {
                if (!p.BuiltIn && !userHeader) { Cb.Header(cmbPreset, "Your presets"); userHeader = true; }
                cmbPreset.Items.Add(new ComboBoxItem { Content = p.Name + (p.Id == def ? "   ★" : ""), Tag = p.Id, ToolTip = p.Hint });
            }
            _optLoading = was;
        }

        void SelectPresetItem(string id) { bool was = _optLoading; _optLoading = true; Cb.Sel(cmbPreset, id); _optLoading = was; UpdatePresetUi(); }

        void ApplyPreset(string id)
        {
            Preset p = Presets.Get(id);
            if (p == null) return;
            _presetId = id;
            Conf.S.H("Download")["LastPreset"] = id;
            _opt = p.Options.Copy();
            _opt["CustomFormat"] = ""; _opt["CustomLabel"] = "";
            LoadOptsToUi();
            SaveWorkingOptions();
            ResolveSoon();
        }

        void LoadOptsToUi()
        {
            _optLoading = true;
            foreach (var kv in _optCombos) Cb.Sel(kv.Key, _opt.S(kv.Value));
            foreach (var kv in _optChecks) kv.Key.IsChecked = _opt.B(kv.Value);
            foreach (var kv in _optTexts) kv.Key.Text = _opt.S(kv.Value);
            _optLoading = false;
            UpdateModeUi();
            UpdatePresetUi();
            UpdateCustomText();
        }

        void SetMode(string mode)
        {
            if (_opt.S("Mode") != mode && _opt.S("CustomFormat").Length > 0) ClearCustom(false);
            _opt["Mode"] = mode;
            UpdateModeUi();
            OptChanged("Mode");
        }

        void UpdateModeUi()
        {
            string m = _opt.S("Mode");
            segVideo.IsChecked = m == "video"; segAudio.IsChecked = m == "audio"; segVideoOnly.IsChecked = m == "videoonly"; segThumb.IsChecked = m == "thumb"; segSubs.IsChecked = m == "subs";
            pnlVideoOpts.Visibility = m == "video" || m == "videoonly" ? Visibility.Visible : Visibility.Collapsed;
            pnlAudioOpts.Visibility = m == "audio" ? Visibility.Visible : Visibility.Collapsed;
            pnlThumbOpts.Visibility = m == "thumb" ? Visibility.Visible : Visibility.Collapsed;
            pnlSubsOpts.Visibility = m == "subs" ? Visibility.Visible : Visibility.Collapsed;
            pnlMoreVideo.Visibility = m == "video" || m == "videoonly" ? Visibility.Visible : Visibility.Collapsed;
            Show(pnlMoreAudio, m == "audio"); Show(pnlMoreSubs, m == "video" || m == "videoonly");
            pnlSponsor.Visibility = Conf.S.H("Download").B("SponsorBlockUi") ? Visibility.Visible : Visibility.Collapsed;
            bool media = m == "video" || m == "audio" || m == "videoonly";
            Show(expExtras, media);
            chkEmbedSubs.IsEnabled = m == "video";
            chkAutoSubs.IsEnabled = (_opt.B("EmbedSubs") && m == "video") || _opt.B("WriteSubs");
            chkKeyframes.IsEnabled = _opt.S("SectionStart").Length > 0 || _opt.S("SectionEnd").Length > 0;
            string af = _opt.S("AudioFormat");
            cmbAudioQuality.IsEnabled = !(af == "best" || af == "flac" || af == "wav" || af == "alac");
            chkDeleteAfter.IsEnabled = _opt.S("AfterDownload") != "none";
            chkEmbedThumb.IsEnabled = !(m == "audio" && af == "wav") && !(m != "audio" && _opt.S("Container") == "webm");
            bool noChapters = _info != null && !_info.IsPlaylist && _info.Chapters == 0;
            chkSplitChapters.IsEnabled = !noChapters;
            Show(txtNoChapters, noChapters);
            foreach (TextBox t in new[] { txtSecStart, txtSecEnd })
            {
                bool bad = t.Text.Trim().Length > 0 && double.IsNaN(Fmt.ParseTime(t.Text));
                if (bad) t.SetResourceReference(Control.BorderBrushProperty, "Err"); else t.ClearValue(Control.BorderBrushProperty);
            }
            Set(txtMoreSum, MoreSummary());
        }

        // what under More options differs from the defaults, so it needn't be opened to find out
        string MoreSummary()
        {
            Hash o = _opt; string m = o.S("Mode");
            List<string> p = new List<string>();
            if (m != "audio")
            {
                if (o.S("Codec") != "any") p.Add(Presets.CodecLabel(o.S("Codec")));
                if (o.S("MaxFps") != "any") p.Add("up to " + o.S("MaxFps") + " fps");
            }
            else if (o.B("Normalize")) p.Add("even volume");
            if (!o.B("EmbedMeta")) p.Add("no title and details");
            if (!o.B("EmbedThumb")) p.Add("no cover image");
            if (!o.B("EmbedChapters")) p.Add("no chapter marks");
            if (m == "video" && o.B("EmbedSubs")) p.Add("subtitles in the video");
            if (m != "audio" && o.B("WriteSubs")) p.Add("subtitle files");
            string a = o.S("SectionStart"), b = o.S("SectionEnd");
            if (a.Length + b.Length > 0) p.Add("only " + (a.Length > 0 ? a : "0:00") + " to " + (b.Length > 0 ? b : "the end"));
            if (o.B("SplitChapters")) p.Add("one file per chapter");
            if (Conf.S.H("Download").B("SponsorBlockUi") && o.S("SponsorBlock") != "off") p.Add(o.S("SponsorBlock") == "mark" ? "sponsors marked" : "sponsors cut out");
            ComboBoxItem after = cmbAfter.SelectedItem as ComboBoxItem;
            if (o.S("AfterDownload") != "none" && after != null) p.Add("then " + ((string)after.Content).Replace("Convert", "convert"));
            if (o.B("WriteDescription")) p.Add("description");
            if (o.B("WriteInfoJson")) p.Add("metadata file");
            if (o.B("LiveFromStart")) p.Add("live from the start");
            if (p.Count == 0) return "All at their defaults";
            string s = string.Join("  ·  ", p);
            return char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        void OptChanged(string key)
        {
            if (key == "Quality" || key == "Codec" || key == "MaxFps") { if (_opt.S("CustomFormat").Length > 0) ClearCustom(false); }
            UpdateModeUi();
            UpdatePresetUi();
            SaveWorkingOptions();
            _resolvedExt = null;
            ResolveSoon();
            UpdateDownloadButton();
            UpdateFilePreview();
        }

        void SaveWorkingOptions()
        {
            Hash o = _opt.Copy(); o["CustomFormat"] = ""; o["CustomLabel"] = "";
            Conf.S["Options"] = o;
            Conf.S.H("Download")["LastPreset"] = _presetId;
            Conf.SaveSoon();
        }

        bool Modified()
        {
            Preset p = Presets.Get(_presetId);
            if (p == null) return true;
            Hash a = _opt.Copy(), b = p.Options.Copy();
            foreach (Hash h in new[] { a, b }) { h.Remove("CustomFormat"); h.Remove("CustomLabel"); }
            return Json.Write(a) != Json.Write(b);
        }

        void UpdatePresetUi()
        {
            Preset p = Presets.Get(_presetId);
            bool mod = Modified();
            Set(txtPresetHint, p == null ? "" : mod ? "Changed from “" + p.Name + "”. Save keeps this as your own preset." : p.Hint);
            txtPresetHint.ToolTip = txtPresetHint.Text;
            btnPresetDelete.IsEnabled = p != null && !p.BuiltIn;
            btnPresetReset.IsEnabled = p != null && mod;
            bool isDef = Conf.S.H("Download").S("DefaultPreset") == _presetId;
            btnPresetDefault.Content = isDef ? "\uE735" : "\uE734";
            btnPresetDefault.ToolTip = isDef ? "This is the default preset: the browser extension and shortcuts use it" : "Make this the default preset for the browser extension and shortcuts";
            btnPresetDefault.SetResourceReference(Control.ForegroundProperty, isDef ? "Warn" : "Muted");
        }

        void SavePreset()
        {
            Preset cur = Presets.Get(_presetId);
            string name = Prompt("Save preset", "Name for these options. The browser extension and the context menu list your presets too.", cur != null && !cur.BuiltIn ? cur.Name : "");
            if (string.IsNullOrWhiteSpace(name)) return;
            name = name.Trim();
            Preset existing = Presets.All().FirstOrDefault(x => !x.BuiltIn && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (existing != null && Ask("Replace preset?", "A preset called “" + name + "” already exists. Replace it?", new[] { "Replace", "Cancel" }) != "Replace") return;
            Preset p = Presets.SaveUser(name, _opt, existing == null ? null : existing.Id);
            _presetId = p.Id;
            FillPresets(); SelectPresetItem(p.Id); SaveWorkingOptions();
            Toast("Preset “" + p.Name + "” saved");
        }

        void DeletePreset()
        {
            Preset p = Presets.Get(_presetId);
            if (p == null || p.BuiltIn) return;
            if (Ask("Delete preset?", "Delete “" + p.Name + "”? Your current options stay as they are.", new[] { "Delete", "Cancel" }) != "Delete") return;
            Presets.Delete(p.Id);
            _presetId = Conf.S.H("Download").S("DefaultPreset");
            FillPresets(); SelectPresetItem(_presetId); SaveWorkingOptions();
        }

        bool CommitFolder()
        {
            string f = txtFolder.Text.Trim().Trim('"'), old = Conf.S.H("Download").S("Folder");
            bool ok = false;
            try { ok = f.Length > 0 && Path.IsPathRooted(f) && f.IndexOfAny(new[] { '*', '?', '<', '>', '|', '"' }) < 0; f = ok ? Path.GetFullPath(f) : f; } catch { ok = false; }
            if (!ok) { txtFolder.Text = old; if (f.Length > 0) Toast("Type a full path, for example D:\\Videos", 4500); return f.Length == 0; }
            if (txtFolder.Text != f) txtFolder.Text = f;
            if (f == old) return true;
            Conf.S.H("Download")["Folder"] = f; Conf.SaveSoon();
            UpdateSelectionText(null, 0);
            ResolveSoon();
            return true;
        }

        public void RefreshDownloadOptions() { UpdateModeUi(); UpdatePresetUi(); UpdateFilePreview(); ResolveSoon(); }

        // the best known sites; pointing at one tells what to know about it
        void BuildSites()
        {
            txtSites.Inlines.Clear();
            foreach (string n in new[] { "YouTube", "Instagram", "Facebook", "X", "TikTok", "Twitch", "SoundCloud", "Vimeo", "Reddit" })
            {
                Site site = Sites.All.FirstOrDefault(x => x.Name == n || x.Name.StartsWith(n + " "));
                System.Windows.Documents.Run r = new System.Windows.Documents.Run(n);
                if (site != null) r.ToolTip = site.Name + (site.Status == "login" ? ": needs your browser login" : site.Status == "blocked" ? ": blocked on this connection" : "") + (site.Note != null ? "\n" + site.Note : "");
                txtSites.Inlines.Add(r); txtSites.Inlines.Add(" · ");
            }
            txtSites.Inlines.Add("1,750+ sites");
        }

        // the name the file will get, shown live under the File name box
        void UpdateFilePreview()
        {
            if (txtFilePreview == null || _opt == null) return;
            MediaInfo mi = _info;
            string tpl = ItemTemplate(1, 1);
            if (mi != null && mi.IsPlaylist)
            {
                List<PlaylistEntry> picked = mi.Entries.Where(e => e.Selected && !e.IsPlaylist).ToList();
                PlaylistEntry first = picked.FirstOrDefault();
                tpl = ItemTemplate(first == null ? 1 : PlaylistNumber(first, 1), mi.Entries.Count);
                if (!FixedName() && Conf.S.H("Download").B("PlaylistNumbers") && first != null) tpl = Naming.Numbered(tpl ?? Conf.Template, Padded(first.Index, mi.Entries.Count) + " - ");
                mi = first == null ? null : new MediaInfo { Title = first.Title, Id = first.Id, Channel = mi.Channel, Uploader = mi.Uploader, PlaylistTitle = mi.PlaylistTitle };
            }
            else if (_state == "links") tpl = ItemTemplate(1, UrlsInBox().Count);
            string name = Naming.Preview(tpl, mi, PreviewExt());
            Set(txtFilePreview, "Saved as " + name);
            txtFilePreview.ToolTip = Path.Combine(Conf.S.H("Download").S("Folder"), name);
        }

        // a plain name instead of fields such as %(title)s
        bool FixedName() { return txtTemplate.Text.Trim().Length > 0 && !txtTemplate.Text.Contains("%("); }
        static string Padded(int n, int of) { return n.ToString(new string('0', Math.Max(2, of.ToString().Length))); }
        static int PlaylistNumber(PlaylistEntry e, int position) { return Conf.S.H("Download").B("PlaylistNumbers") ? e.Index : position; }

        // the file name for item n of several: one typed name for all would make them overwrite or skip each other, so they are numbered
        string ItemTemplate(int n, int of)
        {
            string t = Naming.FromUserText(txtTemplate.Text);
            if (t == null || of < 2 || !FixedName()) return t;
            const string ext = ".%(ext)s";
            return t.Substring(0, t.Length - ext.Length) + " " + Padded(n, of) + ext;
        }

        string PreviewExt()
        {
            string m = _opt.S("Mode");
            if (m == "audio") { string af = _opt.S("AudioFormat"); return af == "best" ? (_resolvedExt == "m4a" ? "m4a" : "opus") : af == "aac" || af == "alac" ? "m4a" : af; }
            if (m == "thumb") { string tf = _opt.S("ThumbFormat"); return tf == "original" ? "webp" : tf; }
            if (m == "subs") { string lang = _opt.S("SubLangs").Split(',')[0].Replace(".*", "").Trim(); return (lang.Length > 0 ? lang : "en") + "." + (_opt.S("SubFormat") == "original" ? "vtt" : _opt.S("SubFormat")); }
            if (_resolvedExt != null) return _resolvedExt;
            string c = _opt.S("Container");
            return c == "auto" || c.Length == 0 ? "mp4" : c;
        }

        // ---------------------------------------------------------------- fetching
        List<string> UrlsInBox() { return YtInfo.ExtractUrls(txtUrl.Text); }

        public void FillUrl(string url) { txtUrl.Text = url; }

        public void OpenUrl(string url)
        {
            GoTo("download");
            txtUrl.Text = url;
            Fetch(false);
        }

        void PasteAndFetch()
        {
            string t = null;
            try { t = Clipboard.ContainsText() ? Clipboard.GetText() : null; } catch { }
            List<string> urls = YtInfo.ExtractUrls(t ?? "");
            if (urls.Count == 0) { Toast("There is no link on the clipboard."); return; }
            TakeLinks(urls);
        }

        void TakeLinks(List<string> urls)
        {
            GoTo("download");
            txtUrl.Text = string.Join(" ", urls);
            txtUrl.CaretIndex = txtUrl.Text.Length;
            if (urls.Count == 1) Fetch(false);
        }

        // a preview belongs to its link: once the box holds another link (or several), it has to go
        void OnUrlChanged()
        {
            Show(urlHint, txtUrl.Text.Length == 0);
            List<string> urls = UrlsInBox();
            Show(linkCount, urls.Count > 1);
            Set(txtLinkCount, urls.Count + " links");
            btnFetch.IsEnabled = urls.Count < 2;
            if (urls.Count != 1 || urls[0] != _fetchUrl)
            {
                if (_state == "loading") { _fetchCancel = true; _fetchId++; }
                _fetchUrl = null;
                if (_state != Resting()) ShowState(Resting());
            }
            if (_state == "links") { icLinks.ItemsSource = urls; Set(txtLinksTitle, urls.Count + " links"); UpdateFilePreview(); }
            UpdateDownloadButton();
            _before = null; Show(pnlBefore, false);
            _beforeTimer.Stop(); _beforeTimer.Start();
        }

        void LookForEarlier()
        {
            if (W == null) return;
            List<string> urls = UrlsInBox();
            _before = urls.Count == 1 && _state != "playlist" ? Shim.FindUrl(urls[0]) : null;
            Show(pnlBefore, _before != null);
            if (_before != null) { Set(txtBefore, "You downloaded this " + When(_before.Date)); txtBefore.ToolTip = _before.File; }
        }

        void Fetch(bool wholePlaylist)
        {
            List<string> urls = UrlsInBox();
            if (urls.Count == 0) { Toast("Paste a link that starts with http:// or https://"); txtUrl.Focus(); return; }
            if (!Tools.HasYtDlp) { ShowState("setup"); return; }
            if (urls.Count > 1) return;
            string url = _fetchUrl = urls[0];
            int id = ++_fetchId; _fetchCancel = false;
            txtLoading.Text = wholePlaylist ? "Reading the playlist…\nA long one can take a minute." : "Reading the link…";
            ShowState("loading");
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err;
                MediaInfo mi = YtInfo.Fetch(url, wholePlaylist, () => _fetchCancel || id != _fetchId, out err);
                UiThread.Post(() =>
                {
                    if (id != _fetchId || W == null) return;
                    if (mi == null) { if (err != "cancelled") ShowFetchError(err); return; }
                    ShowInfo(mi);
                });
            });
        }

        void ShowFetchError(string err)
        {
            string[] p = (string.IsNullOrEmpty(err) ? "yt-dlp gave no reason." : err).Split(new[] { '\n' }, 2);
            Set(txtFetchError, p[0].Trim());
            Set(txtFetchHint, p.Length > 1 ? p[1].Trim() : "");
            Show(txtFetchHint, txtFetchHint.Text.Length > 0);
            ShowState("error");
        }

        string _state = "";

        // what the page shows when no link is being looked at
        string Resting() { return !Tools.HasYtDlp || SetupRun.Busy ? "setup" : UrlsInBox().Count > 1 ? "links" : "empty"; }

        void ShowState(string st)
        {
            bool changed = st != _state; _state = st;
            Show(stEmpty, st == "empty"); Show(stSetup, st == "setup"); Show(stLinks, st == "links"); Show(stLoading, st == "loading");
            Show(stError, st == "error"); Show(stVideo, st == "video"); Show(stPlaylist, st == "playlist");
            barLoading.IsIndeterminate = st == "loading";
            if (st != "video") Show(expFormats, false);
            if (st != "video" && st != "playlist") { _info = null; ClearCustom(false); UpdateSelectionText(null, 0); UpdateModeUi(); }
            if (st == "empty") Set(txtEmptyKeys, EmptyKeysHint());
            if (st == "links") { List<string> urls = UrlsInBox(); icLinks.ItemsSource = urls; Set(txtLinksTitle, urls.Count + " links"); }
            if (st == "setup") UpdateSetup();
            if (changed)
            {
                Anim.Enter(st == "empty" ? stEmpty : st == "setup" ? stSetup : st == "links" ? (UIElement)stLinks : st == "loading" ? stLoading : st == "error" ? stError : st == "video" ? (UIElement)stVideo : stPlaylist);
                if (st == "video") stVideo.ScrollToTop();
            }
            btnFetch.Style = (Style)Application.Current.FindResource(st == "video" || st == "playlist" ? typeof(Button) : (object)"Primary");   // from here on Download is the main thing to do
            _resolvedExt = null;
            UpdateDownloadButton();
            UpdateFilePreview();
        }

        // ---------------------------------------------------------------- the first run: yt-dlp isn't there yet
        // shared by every window, so closing to the tray in the middle doesn't start it twice
        internal static class SetupRun
        {
            public static bool Busy; public static double Percent = -1; public static string Text = "", Error;
            public static Func<Action<string>, bool> Install = l => Tools.DownloadYtdlp(l, () => _toolCancel);       // replaced in tests
        }

        void OnDownloadToolsChanged()
        {
            if (txtUrl == null || _state.Length == 0) return;
            if (_state == "setup" || _state == "empty" || _state == "links") { if (_state != Resting()) ShowState(Resting()); else if (_state == "setup") UpdateSetup(); }
        }

        void UpdateSetup()
        {
            Set(txtSetupText, "SOURDOH reads websites with yt-dlp, and its copy is missing. An antivirus program may have removed it. This gets it again from its official page on GitHub." + (Tools.HasFfmpeg || !Tools.HasWinget() ? "" : " FFmpeg, which joins picture and sound, is installed with it."));
            Show(pnlSetupBusy, SetupRun.Busy); Show(pnlSetupButtons, !SetupRun.Busy);
            barSetup.IsIndeterminate = SetupRun.Busy && SetupRun.Percent < 0;
            barSetup.Value = Math.Max(0, SetupRun.Percent);
            Set(txtSetupState, SetupRun.Text);
            Set(txtSetupError, SetupRun.Error ?? ""); Show(txtSetupError, SetupRun.Error != null);
            btnSetup.Content = SetupRun.Error != null ? "Try again" : "Install yt-dlp";
        }

        static void SetupStep(string text, double percent)
        {
            // Settings › Updates & tools shows the same run
            UiThread.Post(() => { _toolText = SetupRun.Text = text; _toolPct = SetupRun.Percent = percent; ToolsPageChanged(); MainUi m = AppCore.Main; if (m != null && m.W != null && m._state == "setup") m.UpdateSetup(); });
        }

        void InstallTools()
        {
            if (SetupRun.Busy) return;
            if (_toolBusy != null) { SetupRun.Error = "Something else is being installed in Settings › Updates & tools. Try again when it has finished."; UpdateSetup(); return; }
            _toolBusy = "ytdlp"; _toolError.Remove("ytdlp"); _toolPct = -1; _toolText = "Connecting to GitHub…";
            _toolCancel = false; SetupRun.Busy = true; SetupRun.Error = null; SetupRun.Percent = -1; SetupRun.Text = "Connecting to GitHub…";
            UpdateSetup();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                bool ok = false; string last = "";
                try
                {
                    ok = SetupRun.Install(l =>
                    {
                        last = l; Log.Write(l);
                        System.Text.RegularExpressions.Match m = Regex.Match(l, @"(\d+)%");
                        if (m.Success) SetupStep("Downloading yt-dlp, " + m.Groups[1].Value + "%", U.ToNum(m.Groups[1].Value));
                    });
                    if (!ok && !_toolCancel && Tools.HasWinget())
                    {
                        SetupStep("Trying Windows' own installer instead…", -1);
                        Tools.WingetInstall("yt-dlp.yt-dlp", l => Log.Write("winget: " + l));
                        ok = Tools.HasYtDlp;
                    }
                    if (ok && !Tools.HasFfmpeg && Tools.HasWinget())
                    {
                        SetupStep("Installing FFmpeg. This can take a few minutes…", -1);
                        Tools.WingetInstall("Gyan.FFmpeg", l => Log.Write("winget: " + l));
                    }
                }
                catch (Exception ex) { last = ex.Message; }
                UiThread.Post(() =>
                {
                    SetupRun.Busy = false;
                    SetupRun.Error = ok || _toolCancel ? null : string.IsNullOrEmpty(Tools.DownloadError) ? "It didn't work: " + last : Tools.DownloadError;
                    Conf.SaveSoon();
                    _toolBusy = null;
                    if (SetupRun.Error != null) _toolError["ytdlp"] = SetupRun.Error;
                    MainUi m = AppCore.Main;
                    if (m == null || m.W == null) return;
                    m.OnToolsChanged();
                    if (!ok) return;
                    m.Toast(Tools.HasFfmpeg ? "Ready to download" : "yt-dlp is ready. FFmpeg is still missing: Settings › Updates & tools installs it.", Tools.HasFfmpeg ? 3200 : 7000);
                    if (m._page == "download" && m.UrlsInBox().Count == 1) m.Fetch(false);
                });
            });
        }

        string EmptyKeysHint()
        {
            List<string> p = new List<string>();
            string b = HotkeyFor("dl.download");
            p.Add(KeyText("Ctrl+V") + "  paste");
            if (b.Length > 0) p.Add(KeyText(b) + "  download");
            return string.Join("      ", p);
        }

        static readonly HashSet<string> _warned = new HashSet<string>();

        void ShowInfo(MediaInfo mi)
        {
            _info = mi;
            if (!string.IsNullOrEmpty(mi.Warning) && _warned.Add(mi.Warning)) Toast(mi.Warning, 8000);     // once a session
            if (mi.IsPlaylist)
            {
                txtPlTitle.Text = mi.PlaylistTitle.Length > 0 ? mi.PlaylistTitle : "Playlist";
                int vids = mi.Entries.Count(e => !e.IsPlaylist), nested = mi.Entries.Count(e => e.IsPlaylist);
                double total = mi.Entries.Sum(e => e.Duration);
                txtPlInfo.Text = (mi.Channel.Length > 0 ? mi.Channel + "  ·  " : "") + vids + " video" + U.S(vids) + (nested > 0 ? "  ·  " + nested + " playlist" + U.S(nested) + " (double-click opens one)" : "") + (total > 0 ? "  ·  " + U.FormatDur(total) : "");
                foreach (PlaylistEntry e in mi.Entries) e.PropertyChanged += (s, a) => { if (a.PropertyName == "Selected") PicksChanged(); };
                _entriesView = CollectionViewSource.GetDefaultView(mi.Entries);
                _entriesView.Filter = o => { string f = txtPlFilter.Text.Trim(); return f.Length == 0 || ((PlaylistEntry)o).Title.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0; };
                txtPlFilter.Text = ""; Show(txtPlNone, false);
                lstEntries.ItemsSource = _entriesView;
                ShowState("playlist");
                _before = null; Show(pnlBefore, false);
                _info = mi;
                UpdateModeUi();
                UpdateFilePreview();
                UpdateSelectionText(null, 0);
                UpdateDownloadButton();
                return;
            }
            txtTitle.Text = mi.Title;
            txtChannel.Text = mi.Channel + (mi.Extractor.Length > 0 && mi.Extractor != "Youtube" ? "  ·  " + mi.Extractor : "");
            txtDur.Text = mi.LiveStatus == "is_live" ? "LIVE" : Fmt.Clock(mi.Duration);
            durBadge.Visibility = txtDur.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            chips.Children.Clear();
            if (mi.MaxHeight > 0) Chip((mi.MaxHeight >= 2160 ? "4K" : mi.MaxHeight >= 1440 ? "1440p" : mi.MaxHeight + "p") + (mi.MaxFps > 30.5 ? U.F(Math.Round(mi.MaxFps), "0") : ""));
            if (mi.Hdr) Chip("HDR");
            if (mi.Views > 0) Chip(Fmt.Count(mi.Views) + " views");
            if (mi.UploadDate.Length == 8) { DateTime d; if (DateTime.TryParseExact(mi.UploadDate, "yyyyMMdd", U.Inv, System.Globalization.DateTimeStyles.None, out d)) Chip(d.ToString("d MMM yyyy")); }
            if (mi.Chapters > 0) Chip(mi.Chapters + " chapter" + U.S(mi.Chapters));
            if (mi.SubLangs.Count > 0) Chip("Subtitles: " + (mi.SubLangs.Count <= 3 ? string.Join(", ", mi.SubLangs) : mi.SubLangs.Count + " languages"));
            else if (mi.AutoLangs.Count > 0) Chip("Auto-captions");
            if (mi.LiveStatus == "is_live") Chip("Live now"); else if (mi.LiveStatus == "is_upcoming") Chip("Upcoming");
            plBanner.Visibility = mi.HasPlaylistParam ? Visibility.Visible : Visibility.Collapsed;
            txtDesc.Text = mi.Description; Show(txtDesc, !string.IsNullOrEmpty(mi.Description));
            Show(txtChannel, txtChannel.Text.Length > 0);
            thumbHost.Background = null;
            MediaInfo cur = mi;
            ThumbCache.Load(mi.ThumbLarge, 640, img => { if (_info == cur && thumbHost != null) thumbHost.Background = new ImageBrush(img) { Stretch = Stretch.UniformToFill }; });
            _formatsLoading = true;
            lstFormats.ItemsSource = mi.Formats;
            lstFormats.SelectedItems.Clear();
            _formatsLoading = false;
            ClearCustom(false);
            expFormats.Visibility = mi.Formats.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            expFormats.Header = "All formats (" + mi.Formats.Count + ")";
            ShowState("video");
            _info = mi;
            UpdateModeUi();
            UpdateFilePreview();
            ResolveSoon();
            UpdateDownloadButton();
        }

        bool _picksPending;
        void PicksChanged()   // "All" on a long playlist changes hundreds at once
        {
            if (_picksPending) return;
            _picksPending = true;
            Disp().BeginInvoke(new Action(() => { _picksPending = false; if (W != null) { UpdateDownloadButton(); UpdateFilePreview(); } }), DispatcherPriority.DataBind);
        }

        void Chip(string text)
        {
            Border b = new Border { Style = (Style)Br("Chip") };
            b.Child = new TextBlock { Text = text, Style = (Style)Br("ChipText") };
            chips.Children.Add(b);
        }

        IEnumerable<PlaylistEntry> VisibleEntries()
        {
            if (_entriesView == null) return Enumerable.Empty<PlaylistEntry>();
            return _entriesView.Cast<PlaylistEntry>().ToList();
        }

        // ---------------------------------------------------------------- custom format pick
        void OnFormatPick()
        {
            if (_formatsLoading || _info == null) return;
            List<FormatRow> sel = lstFormats.SelectedItems.Cast<FormatRow>().ToList();
            if (sel.Count == 0) { ClearCustom(false); ResolveSoon(); return; }
            FormatRow v = sel.FirstOrDefault(f => f.HasVideo), a = sel.FirstOrDefault(f => f.HasAudio && !f.HasVideo);
            string spec, label;
            if (v != null && a != null && !v.HasAudio) { spec = v.Id + "+" + a.Id; label = v.ResText + " " + v.CodecText + " + " + a.CodecText + (a.Abr > 0 ? " " + U.F(Math.Round(a.Abr), "0") + "k" : ""); }
            else if (v != null) { spec = v.Id; label = v.ResText + " " + v.CodecText + (v.HasAudio ? "" : " (no sound)"); }
            else { spec = a.Id; label = a.CodecText + (a.Abr > 0 ? " " + U.F(Math.Round(a.Abr), "0") + "k" : "") + " audio"; }
            _opt["CustomFormat"] = spec; _opt["CustomLabel"] = label;
            string mode = _opt.S("Mode");
            if (v != null && mode != "video" && mode != "videoonly") { _opt["Mode"] = "video"; UpdateModeUi(); }
            if (v == null && mode != "audio") { _opt["Mode"] = "audio"; UpdateModeUi(); }
            UpdateCustomText();
            UpdatePresetUi();
            ResolveSoon();
        }

        void ClearCustom(bool resolve)
        {
            _opt["CustomFormat"] = ""; _opt["CustomLabel"] = "";
            if (lstFormats.SelectedItems.Count > 0) { _formatsLoading = true; lstFormats.SelectedItems.Clear(); _formatsLoading = false; }
            UpdateCustomText();
            if (resolve) ResolveSoon();
        }

        void UpdateCustomText()
        {
            string c = _opt.S("CustomFormat");
            Set(txtCustom, c.Length > 0 ? "Your pick: " + _opt.S("CustomLabel") : "Nothing picked, the preset decides.");
            btnClearCustom.IsEnabled = c.Length > 0;
        }

        // ---------------------------------------------------------------- what will be downloaded
        void ResolveSoon() { if (_resolveTimer != null) { _resolveTimer.Stop(); _resolveTimer.Start(); } }

        void ResolveSelection()
        {
            MediaInfo mi = _info;
            if (mi == null || mi.IsPlaylist) { UpdateSelectionText(null, 0); return; }
            int id = ++_resolveId;
            Hash o = _opt.Copy();
            txtSelection.Text = "Working out the exact formats…";
            ThreadPool.QueueUserWorkItem(_ =>
            {
                double size; string r = null;
                try { r = YtInfo.ResolveSelection(mi, o, out size); } catch (Exception ex) { size = 0; Log.Write("Format preview failed: " + ex.Message, "warn"); }
                UiThread.Post(() => { if (id == _resolveId && W != null) UpdateSelectionText(r, size); });
            });
        }

        void UpdateSelectionText(string resolved, double size)
        {
            string folder = Conf.S.H("Download").S("Folder");
            txtSelection.ToolTip = null;
            txtSelectionSub.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            if (_info != null && _info.IsPlaylist)
            {
                txtSelection.Text = Presets.Describe(_opt);
                txtSelectionSub.Text = "Each video, into " + (Conf.S.H("Download").B("PlaylistFolder") ? Path.Combine(folder, U.SafeFileName(_info.PlaylistTitle)) : folder);
                return;
            }
            if (resolved == null)
            {
                string m = _opt.S("Mode");
                txtSelection.Text = _info == null ? Presets.Describe(_opt) : m == "thumb" ? "Thumbnail" : m == "subs" ? "Subtitles · " + _opt.S("SubLangs") : Presets.Describe(_opt);
                txtSelectionSub.Text = _info == null && _state != "links" && m != "thumb" && m != "subs" ? "Fetch shows the exact format and size" : "Into " + folder;
                return;
            }
            string shown = Regex.Replace(resolved, @"\s+\[[^\]]+\]$", "");
            System.Text.RegularExpressions.Match em = Regex.Match(shown, @"→ (\w+)");
            if (em.Success && !resolved.StartsWith("⚠") && _opt.S("Mode") != "audio") { _resolvedExt = em.Groups[1].Value.ToLowerInvariant(); UpdateFilePreview(); }
            txtSelection.Text = shown;
            txtSelection.ToolTip = resolved;
            long free = Native.FreeSpace(folder);
            string warn = free >= 0 && size > 0 && size * 1.05 > free ? "  ·  not enough free space (" + U.FormatBytes(free) + " left)" : "";
            txtSelectionSub.Text = (size > 0 ? "≈ " + U.FormatBytes(size) + "  ·  " : "") + "Into " + folder + warn;
            txtSelectionSub.ToolTip = txtSelectionSub.Text;
            if (warn.Length > 0) txtSelectionSub.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
        }

        void UpdateDownloadButton()
        {
            if (txtDownloadBtn == null) return;
            int n;
            if (_info != null && _info.IsPlaylist && _state == "playlist")
            {
                n = _info.Entries.Count(e => e.Selected && !e.IsPlaylist);
                txtDownloadBtn.Text = "Download " + n + " video" + U.S(n);
                btnDownload.IsEnabled = btnAddPaused.IsEnabled = n > 0;
                return;
            }
            n = UrlsInBox().Count;
            txtDownloadBtn.Text = n > 1 ? "Download " + n + " links" : "Download";
            btnDownload.IsEnabled = btnAddPaused.IsEnabled = n > 0;
        }

        // ---------------------------------------------------------------- start
        void StartDownloads(bool paused, bool force)
        {
            if (!CommitFolder()) return;
            if (!Tools.HasYtDlp) { ShowState("setup"); Toast("Install yt-dlp first."); return; }
            string mode = _opt.S("Mode");
            if (mode != "thumb" && mode != "subs" && !TimesOk()) return;
            string folder = Conf.S.H("Download").S("Folder");
            Preset pr = Presets.Get(_presetId);
            string pname = pr == null ? null : (Modified() ? pr.Name + " (edited)" : pr.Name);
            HashSet<DlJob> had = new HashSet<DlJob>(Downloads.Jobs);
            List<DlJob> added = new List<DlJob>();
            int again = 0;
            Action<DlJob> took = j => { if (j == null) return; if (had.Add(j)) added.Add(j); else again++; };
            Shim.BeginBatch();
            try
            {
                if (_info != null && _info.IsPlaylist && _state == "playlist" && !force)
                {
                    Hash o = _opt.Copy(); o["CustomFormat"] = ""; o["CustomLabel"] = "";
                    Hash d = Conf.S.H("Download");
                    string f2 = d.B("PlaylistFolder") ? Path.Combine(folder, U.SafeFileName(_info.PlaylistTitle.Length > 0 ? _info.PlaylistTitle : "Playlist")) : folder;
                    int of = _info.Entries.Count, n = 0;
                    foreach (PlaylistEntry e in _info.Entries.Where(x => x.Selected && !x.IsPlaylist).ToList())
                    {
                        n++;
                        string t2 = ItemTemplate(PlaylistNumber(e, n), of);
                        if (!FixedName()) t2 = Naming.Numbered(t2 ?? Conf.Template, d.B("PlaylistNumbers") ? Padded(e.Index, of) + " - " : "");
                        DlJob j = Downloads.Add(e.Url, o, pname, null, f2, t2, !paused);
                        if (j != null) { if (j.Title.Length == 0) j.Title = e.Title; if (j.Duration <= 0) j.Duration = e.Duration; }
                        took(j);
                    }
                }
                else
                {
                    List<string> urls = UrlsInBox();
                    if (urls.Count == 0) { Toast("Paste a link first."); txtUrl.Focus(); return; }
                    for (int i = 0; i < urls.Count; i++)
                    {
                        bool useInfo = _info != null && !_info.IsPlaylist && urls.Count == 1 && _info.Url == urls[i] && !force;
                        Hash o = _opt.Copy();
                        if (!useInfo) { o["CustomFormat"] = ""; o["CustomLabel"] = ""; }
                        took(Downloads.Add(urls[i], o, pname, useInfo ? _info : null, folder, ItemTemplate(i + 1, urls.Count), !paused));
                    }
                }
            }
            finally { Shim.EndBatch(); }
            if (added.Count == 0) { Toast(again > 0 ? U.Plural(again, "This is", "These are") + " already in the queue." : "Nothing was added."); return; }
            txtTemplate.Text = "";
            lstQueue.SelectedItem = Downloads.Jobs.FirstOrDefault(added.Contains);
            int c = added.Count, running = added.Count(j => j.Status == "running");
            string what = c == 1 ? "Added to the queue" : c + " added to the queue";
            Toast(paused ? what + ". Start " + U.Plural(c, "it", "them") + " there when you like."
                : Downloads.QueuePaused ? what + ", which is paused."
                : !string.IsNullOrEmpty(Shim.HoldReason) ? what + ". " + Shim.HoldReason
                : running == c ? (c == 1 ? "Download started" : c + " downloads started") : what, 3200);
            if (Conf.S.H("Download").B("JumpToQueue")) GoTo("queue");
        }

        bool TimesOk()
        {
            string s0 = _opt.S("SectionStart"), s1 = _opt.S("SectionEnd");
            double a = Fmt.ParseTime(s0), b = Fmt.ParseTime(s1);
            TextBox bad = s0.Length > 0 && double.IsNaN(a) ? txtSecStart : s1.Length > 0 && double.IsNaN(b) ? txtSecEnd : !double.IsNaN(a) && !double.IsNaN(b) && b <= a ? txtSecEnd : null;
            if (bad == null) return true;
            expExtras.IsExpanded = true;
            W.UpdateLayout();
            bad.BringIntoView(); bad.Focus(); bad.SelectAll();
            Toast(!double.IsNaN(a) && !double.IsNaN(b) ? "The end has to come after the start." : "Type the time like 1:30, or in seconds like 90.", 4500);
            return false;
        }
    }
}
