using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SOURDOH
{
    public partial class MainUi
    {
        [X] ColumnDefinition colCvPanel;
        [X] ListBox lstConv;
        [X] Border cvList, cardAnalysis, verdictBadge, swBackground;
        [X] WrapPanel cvActions;
        [X] ScrollViewer cvDetails;
        [X] ProgressBar pbConv;
        [X] TextBlock txtCvCount, txtQualityName, txtSpeedName, txtImgQ, txtPngLevel, txtAudioQLabel, txtVerdict, txtAnalysisScope, txtEstTime, txtEstTimeSub, txtEstSize, txtEstSizeSub,
                      txtEstEncoder, txtEstEncoderSub, txtEstOut, txtCvStatus, txtCvDetail, txtCvPct, txtConvertBtn, txtCvPause, icoCvPause, txtCvStop, txtSetupHint, txtCvLocked, txtTargetHint,
                      txtTrimHint, txtStPicture, txtStSound, txtStTrim, txtStOutput;
        [X] Button btnCvAdd, btnCvAddFolder, btnCvSelect, btnCvRetry, btnCvRemove, btnCvClear, btnCvClearAll, cvEmpty, btnOutFolder, btnMeasure, btnCopyCmd, btnCvCmd, btnCvDetails, btnCvPause, btnCvCancel, btnConvert,
                   btnSetupReset, btnSetupSave, btnSetupDelete;
        [X] ComboBox cmbSetup, cmbTarget, cmbEncoder, cmbCvRes, cmbCvFps, cmbCvAudio, cmbTonemap, cmbProres, cmbGifFps, cmbGifWidth, cmbCvAudioQ, cmbImgResize, cmbConflict;
        [X] ToggleButton segRateQ, segRateSize, segRateKbps;
        [X] Slider sldQuality, sldSpeed, sldImgQuality, sldPngLevel;
        [X] StackPanel pnlCvVideo, pnlRate, pnlQuality, pnlTargetMB, pnlKbps, pnlCvImage, pnlImgQuality, pnlPngLevel, pnlBackground, pnlProres, pnlEncoder, pnlSpeed, pnlCvGif, pnlCvAudio, pnlCvTrack;
        [X] Grid pnlOutFolder;
        [X] TextBox txtTargetMB, txtKbps, txtBackground, txtTrimStart, txtTrimEnd, txtOutFolder, txtSuffix, txtCommand;
        [X] CheckBox chkTenBit, chkDeinterlace, chkHwDecode, chkFaststart, chkGifLoop, chkWebpLossless, chkKeepMeta, chkDeleteSource, chkSizeScale, chkCvNormalize;
        [X] UniformGrid segSizes;
        [X] RadioButton rbOutSame, rbOutCustom;
        [X] ItemsControl icNotes;
        [X] Expander expCvPicture, expCvSound, expCvTrim, expCvOutput;

        static readonly double[] SizePicks = { 10, 16, 25, 50, 100, 500 };
        static readonly string[] QualityNames = { "Visually lossless", "High", "Balanced", "Small", "Tiny" };
        static readonly string[] QualityWords = { "visually lossless", "high quality", "balanced quality", "small file", "tiny file" };
        static readonly string[] SpeedNames = { "Fastest", "Fast", "Balanced", "Slow", "Slowest" };
        // these belong to the files at hand or to the output folder, not to a preset
        static readonly string[] NotInSetup = { "TrimStart", "TrimEnd", "OutMode", "OutFolder", "Suffix", "Conflict", "DeleteSource", "AutoMeasure" };
        static readonly Dictionary<string, string> TargetHints = new Dictionary<string, string> {
            { "g-gif", "Short clips without sound that loop" }, { "a-mp3", "Plays on everything" }, { "a-aac", "Sounds better than MP3 at the same size" }, { "a-opus", "Best sound in small files" },
            { "i-jpg", "For photos, opens everywhere" }, { "i-webp", "Smaller than JPEG, made for the web" }, { "i-avif", "The smallest images, for newer apps" } };

        // the running batch lives as long as the app, so a window reopened from the tray picks it up
        static readonly HashSet<ConvItem> _batch = new HashSet<ConvItem>();
        static bool _batchLive; static DateTime _batchStart; static string _batchResult, _setupId;

        bool _cvLoading = true, _measuring, _cvClosed, _cvDetailsOpen, _cvUpdatePending, _cvStarting, _cvAdding, _setupLoading, _anMeasure;
        int _measureGen, _anGen;
        string _audioQKey = "Mp3", _measureSig = "", _anScope = "";
        DispatcherTimer _anTimer;

        Hash Cv { get { return Conf.S.H("Convert"); } }
        IntPtr Hwnd { get { return new System.Windows.Interop.WindowInteropHelper(W).Handle; } }
        static Visibility Vis(bool on) { return on ? Visibility.Visible : Visibility.Collapsed; }

        void InitConvert()
        {
            // a trim belongs to the files it was typed for: never carry one over to the next session
            if (Converter.Items.Count == 0) { Cv["TrimStart"] = ""; Cv["TrimEnd"] = ""; }
            lstConv.ItemsSource = Converter.Items;
            cmbTarget.Items.Clear();
            string group = null;
            foreach (ConvTarget t in Targets.All)
            {
                if (t.Group != group) { group = t.Group; Cb.Header(cmbTarget, group.ToUpperInvariant()); }
                Cb.Add(cmbTarget, t.Id, ShortTarget(t));
                ((ComboBoxItem)cmbTarget.Items[cmbTarget.Items.Count - 1]).ToolTip = TargetHint(t);
            }
            FillEncoderCombo();
            Cb.Fill(cmbCvRes, "orig", "Original", "2160", "4K (2160p)", "1440", "1440p", "1080", "1080p", "720", "720p", "480", "480p", "360", "360p");
            Cb.Fill(cmbCvFps, "orig", "Original", "60", "60 fps", "50", "50 fps", "30", "30 fps", "25", "25 fps", "24", "24 fps");
            Cb.Fill(cmbCvAudio, "auto", "Automatic", "copy", "Keep as it is", "aac320", "AAC 320 kbps", "aac256", "AAC 256 kbps", "aac192", "AAC 192 kbps", "aac128", "AAC 128 kbps", "opus160", "Opus 160 kbps", "opus128", "Opus 128 kbps", "opus96", "Opus 96 kbps", "none", "No sound");
            Cb.Fill(cmbTonemap, "auto", "Automatic (when needed)", "on", "Always", "off", "Never");
            Cb.Fill(cmbProres, "proxy", "Proxy", "lt", "LT", "422", "422", "hq", "422 HQ", "4444", "4444 (keeps transparency)");
            Cb.Fill(cmbGifFps, "10", "10 fps", "12", "12 fps", "15", "15 fps", "20", "20 fps", "25", "25 fps", "30", "30 fps");
            Cb.Fill(cmbGifWidth, "320", "320 px", "480", "480 px", "640", "640 px", "800", "800 px", "1080", "1080 px", "orig", "Original");
            Cb.Fill(cmbImgResize, "orig", "Original", "75%", "75%", "50%", "50%", "25%", "25%", "3840", "Up to 3840 px", "2560", "Up to 2560 px", "1920", "Up to 1920 px", "1280", "Up to 1280 px", "800", "Up to 800 px", "512", "Up to 512 px", "256", "Up to 256 px");
            Cb.Fill(cmbConflict, "rename", "Keep both (add a number)", "overwrite", "Replace it", "skip", "Skip the file");

            BindCv(cmbTarget, "Target"); BindCv(cmbEncoder, "Encoder"); BindCv(cmbCvRes, "Res"); BindCv(cmbCvFps, "Fps"); BindCv(cmbCvAudio, "Audio"); BindCv(cmbTonemap, "Tonemap");
            BindCv(cmbProres, "Prores"); BindCv(cmbGifFps, "GifFps"); BindCv(cmbGifWidth, "GifWidth"); BindCv(cmbImgResize, "ImgResize"); BindCv(cmbConflict, "Conflict");
            cmbCvAudioQ.SelectionChanged += (s, e) => { if (_cvLoading) return; Cv[_audioQKey] = Cb.Val(cmbCvAudioQ); CvChanged(); };
            foreach (var kv in new Dictionary<CheckBox, string> { { chkTenBit, "TenBit" }, { chkDeinterlace, "Deinterlace" }, { chkHwDecode, "HwDecode" }, { chkFaststart, "Faststart" }, { chkGifLoop, "GifLoop" }, { chkCvNormalize, "Normalize" },
                     { chkWebpLossless, "WebpLossless" }, { chkKeepMeta, "KeepMeta" }, { chkDeleteSource, "DeleteSource" }, { chkSizeScale, "SizeAutoScale" } })
            {
                CheckBox c = kv.Key; string key = kv.Value;
                c.Click += (s, e) => { if (_cvLoading) return; Cv[key] = c.IsChecked == true; CvChanged(); };
            }
            foreach (var kv in new Dictionary<TextBox, string> { { txtTargetMB, "TargetMB" }, { txtKbps, "Kbps" }, { txtBackground, "Background" }, { txtTrimStart, "TrimStart" },
                     { txtTrimEnd, "TrimEnd" }, { txtOutFolder, "OutFolder" }, { txtSuffix, "Suffix" } })
            {
                TextBox t = kv.Key; string key = kv.Value; bool num = key == "TargetMB" || key == "Kbps";
                t.TextChanged += (s, e) =>
                {
                    if (_cvLoading) return;
                    if (num) { double v = U.ToNum(t.Text, double.NaN); if (key == "TargetMB") SyncSizePicks(); if (double.IsNaN(v) || v <= 0) return; Cv[key] = v; }
                    else Cv[key] = t.Text.Trim();
                    CvChanged();
                };
                // an unusable number goes back to the one in effect
                if (num) t.LostFocus += (s, e) => { double v = U.ToNum(t.Text, double.NaN); if (double.IsNaN(v) || v <= 0) { t.Text = U.F(Cv.D(key)); SyncSizePicks(); } };
            }
            foreach (Slider sl in new[] { sldQuality, sldSpeed, sldImgQuality, sldPngLevel })
            {
                // Quality counts from 1 (best) to 5, the slider runs from small to best
                Slider x = sl; string key = x == sldQuality ? "Quality" : x == sldSpeed ? "Speed" : x == sldImgQuality ? "ImgQuality" : "PngLevel"; int sign = x == sldQuality ? -1 : 1;
                x.ValueChanged += (s, e) => { UpdateSliderLabels(); if (_cvLoading) return; Cv[key] = sign * (int)Math.Round(x.Value); CvChanged(); };
            }
            foreach (double mb in SizePicks)
            {
                double v = mb;
                ToggleButton b = new ToggleButton { Style = (Style)Br("Seg"), Content = U.F(v), ToolTip = U.F(v) + " MB" };
                b.Click += (s, e) => { txtTargetMB.Text = U.F(v); SyncSizePicks(); };
                segSizes.Children.Add(b);
            }
            foreach (ToggleButton tb in new[] { segRateQ, segRateSize, segRateKbps })
            {
                ToggleButton x = tb;
                x.Click += (s, e) => { Cv["RateMode"] = x == segRateSize ? "size" : x == segRateKbps ? "kbps" : "quality"; LoadCvToUi(); CvChanged(); };
            }
            rbOutSame.Checked += (s, e) => { if (_cvLoading) return; Cv["OutMode"] = "same"; CvChanged(); };
            rbOutCustom.Checked += (s, e) => { if (_cvLoading) return; Cv["OutMode"] = "custom"; if (Cv.S("OutFolder").Length == 0) { Cv["OutFolder"] = Conf.S.H("Download").S("Folder"); txtOutFolder.Text = Cv.S("OutFolder"); } CvChanged(); };
            btnOutFolder.Click += (s, e) => { string f = Dialogs.PickFolder(Hwnd, "Output folder", txtOutFolder.Text); if (f != null) { txtOutFolder.Text = f; rbOutCustom.IsChecked = true; } };

            InitSetups();

            btnCvAdd.Click += (s, e) => AddConvertFiles();
            cvEmpty.Click += (s, e) => AddConvertFiles();
            btnCvAddFolder.Click += (s, e) => { string f = Dialogs.PickFolder(Hwnd, "Add every media file in a folder", null); if (f != null) AddConvertPaths(new[] { f }); };
            btnCvSelect.Click += (s, e) => { if (lstConv.SelectedItems.Count == lstConv.Items.Count) lstConv.UnselectAll(); else lstConv.SelectAll(); lstConv.Focus(); };
            btnCvRetry.Click += (s, e) => RetryConv(Converter.Items.Where(i => i.Status == "failed" || i.Status == "error"));
            btnCvRemove.Click += (s, e) => RemoveSelectedConv();
            btnCvClear.Click += (s, e) => { foreach (ConvItem it in Converter.Items.Where(i => i.Status == "done" || i.Status == "skipped" || i.Status == "cancelled").ToList()) Converter.Remove(it); };
            btnCvClearAll.Click += (s, e) => ClearConvList();
            lstConv.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnConvButton));
            lstConv.SelectionChanged += (s, e) => { UpdateConvertButtons(); AnalyzeSoon(); };
            lstConv.MouseDoubleClick += (s, e) => { ConvItem it = RowOf(e.OriginalSource) as ConvItem; if (it != null) OpenConv(it); };
            lstConv.MouseLeftButtonDown += (s, e) => lstConv.UnselectAll();   // a click on the empty part of the list
            lstConv.ContextMenu = new ContextMenu();
            lstConv.ContextMenuOpening += (s, e) => { ConvItem it = lstConv.SelectedItem as ConvItem; if (it == null) { e.Handled = true; return; } lstConv.ContextMenu.Items.Clear(); FillConvMenu(lstConv.ContextMenu, it); };
            W.KeyDown += OnConvertKey;

            btnMeasure.Click += (s, e) => MeasureNow();
            btnCopyCmd.Click += (s, e) => { AppCore.SetClipboard(txtCommand.Text); Toast("Command copied"); };
            btnCvCmd.Click += (s, e) => { txtCommand.Visibility = Vis(txtCommand.Visibility != Visibility.Visible); if (txtCommand.Visibility == Visibility.Visible) txtCommand.BringIntoView(); };
            btnCvDetails.Click += (s, e) => { _cvDetailsOpen = !_cvDetailsOpen; LayoutConvert(); };
            btnConvert.Click += (s, e) => StartConvert();
            btnCvPause.Click += (s, e) => { Converter.PauseAll(Converter.Items.Any(i => i.Status == "running" && !i.Suspended)); RefreshConvert(); };
            // waiting files first, so stopping the running one doesn't start the next
            btnCvCancel.Click += (s, e) => { foreach (ConvItem it in Converter.Items.Where(i => i.Status == "queued").Concat(Converter.Items.Where(i => i.Status == "running")).ToList()) Converter.Cancel(it); };
            Converter.Items.CollectionChanged += OnConvCollection;
            pageConvert.SizeChanged += (s, e) => LayoutConvert();

            _anTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _anTimer.Tick += (s, e) => { _anTimer.Stop(); RunAnalysis(true); };
            LoadCvToUi();
            RefreshConvert();
        }

        // called when the window closes: everything that outlives it has to let go
        void CleanupConvert()
        {
            _cvClosed = true;
            Converter.Items.CollectionChanged -= OnConvCollection;
            _anTimer.Stop();
            _anGen++;
            CancelMeasure();
            lstConv.ItemsSource = null;
        }

        void OnConvCollection(object s, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) { UpdateConvertButtons(); AnalyzeSoon(); }
        void OnConvProbed(ConvItem it) { AnalyzeSoon(); UpdateConvertButtons(); }
        void OnEncodersReady() { FillEncoderCombo(); UpdateOptionTexts(); AnalyzeSoon(); }

        void OnConvertShown()
        {
            if (Tools.HasFfmpeg) Encoders.DetectAsync();
            LoadCvToUi();   // Settings may have changed something meanwhile
            RefreshConvert();
            AnalyzeSoon();
        }

        // ---------------------------------------------------------------- options
        void BindCv(ComboBox cb, string key)
        {
            cb.SelectionChanged += (s, e) =>
            {
                if (_cvLoading) return;
                string v = Cb.Val(cb); if (v.Length == 0) return;
                Cv[key] = key == "GifFps" ? (object)(int)U.ToNum(v, 15) : v;
                if (key == "Target") LoadCvToUi();
                CvChanged();
            };
        }

        void FillEncoderCombo()
        {
            bool was = _cvLoading; _cvLoading = true;
            string cur = Cv.S("Encoder");
            cmbEncoder.Items.Clear();
            List<string> gpus = Encoders.GpuVendors.ToList();
            Cb.Add(cmbEncoder, "auto", "Automatic" + (Encoders.Detected ? (gpus.Count > 0 ? " (" + Encoders.VendorLabel(gpus[0]) + " graphics card)" : " (processor)") : ""));
            Cb.Add(cmbEncoder, "cpu", "Processor (smallest files, slower)");
            foreach (string v in new[] { "nvenc", "qsv", "amf" })
            {
                bool ok = gpus.Contains(v);
                if (!Encoders.Detected || ok || cur == v) Cb.Add(cmbEncoder, v, VendorEncoder(v) + (!Encoders.Detected ? " (checking…)" : ok ? "" : " (not on this PC)"));
            }
            Cb.Sel(cmbEncoder, cur);
            _cvLoading = was;
        }

        static string VendorEncoder(string v) { return Encoders.VendorLabel(v) + (v == "nvenc" ? " NVENC" : v == "qsv" ? " Quick Sync" : " AMF"); }

        internal static string ShortTarget(ConvTarget t) { int i = t.Label.IndexOf(" ("); return i > 0 ? t.Label.Substring(0, i) : t.Label; }

        static string TargetHint(ConvTarget t)
        {
            string h; if (TargetHints.TryGetValue(t.Id, out h)) return h + ".";
            int i = t.Label.IndexOf(" ("); if (i < 0) return "";
            h = t.Label.Substring(i + 2).TrimEnd(')');
            return char.ToUpperInvariant(h[0]) + h.Substring(1) + ".";
        }

        void LoadCvToUi()
        {
            _cvLoading = true;
            Hash c = Cv;
            Cb.Sel(cmbTarget, c.S("Target")); Cb.Sel(cmbEncoder, c.S("Encoder")); Cb.Sel(cmbCvRes, c.S("Res")); Cb.Sel(cmbCvFps, c.S("Fps")); Cb.Sel(cmbCvAudio, c.S("Audio"));
            Cb.Sel(cmbTonemap, c.S("Tonemap")); Cb.Sel(cmbProres, c.S("Prores")); Cb.Sel(cmbGifFps, c.I("GifFps", 15).ToString()); Cb.Sel(cmbGifWidth, c.S("GifWidth"));
            Cb.Sel(cmbImgResize, c.S("ImgResize")); Cb.Sel(cmbConflict, c.S("Conflict"));
            chkTenBit.IsChecked = c.B("TenBit"); chkDeinterlace.IsChecked = c.B("Deinterlace"); chkHwDecode.IsChecked = c.B("HwDecode"); chkFaststart.IsChecked = c.B("Faststart"); chkGifLoop.IsChecked = c.B("GifLoop"); chkCvNormalize.IsChecked = c.B("Normalize");
            chkWebpLossless.IsChecked = c.B("WebpLossless"); chkKeepMeta.IsChecked = c.B("KeepMeta"); chkDeleteSource.IsChecked = c.B("DeleteSource"); chkSizeScale.IsChecked = c.B("SizeAutoScale");
            txtTargetMB.Text = U.F(c.D("TargetMB", 25)); SyncSizePicks(); txtKbps.Text = U.F(c.D("Kbps", 4000)); txtBackground.Text = c.S("Background");
            txtTrimStart.Text = c.S("TrimStart"); txtTrimEnd.Text = c.S("TrimEnd"); txtOutFolder.Text = c.S("OutFolder"); txtSuffix.Text = c.S("Suffix");
            sldQuality.Value = -c.I("Quality", 3); sldSpeed.Value = c.I("Speed", 3); sldImgQuality.Value = c.I("ImgQuality", 90); sldPngLevel.Value = c.I("PngLevel", 6);
            string rm = c.S("RateMode");
            segRateSize.IsChecked = rm == "size"; segRateKbps.IsChecked = rm == "kbps"; segRateQ.IsChecked = rm != "size" && rm != "kbps";
            if (c.S("OutMode") == "custom") rbOutCustom.IsChecked = true; else rbOutSame.IsChecked = true;
            ConvTarget t = Targets.Get(c.S("Target"));
            switch (t.Family)
            {
                case "mp3": _audioQKey = "Mp3"; txtAudioQLabel.Text = "Quality"; Cb.Fill(cmbCvAudioQ, "v0", "Best (about 245 kbps, V0)", "v2", "Good (about 190 kbps, V2)", "320", "320 kbps", "256", "256 kbps", "192", "192 kbps", "128", "128 kbps"); break;
                case "aac": _audioQKey = "Aac"; txtAudioQLabel.Text = "Bitrate"; Cb.Fill(cmbCvAudioQ, "320", "320 kbps", "256", "256 kbps", "192", "192 kbps", "160", "160 kbps", "128", "128 kbps", "96", "96 kbps"); break;
                case "opus": _audioQKey = "Opus"; txtAudioQLabel.Text = "Bitrate"; Cb.Fill(cmbCvAudioQ, "256", "256 kbps", "192", "192 kbps", "160", "160 kbps (recommended)", "128", "128 kbps", "96", "96 kbps", "64", "64 kbps (speech)"); break;
                case "flac": _audioQKey = "Flac"; txtAudioQLabel.Text = "Compression (never loses quality)"; Cb.Fill(cmbCvAudioQ, "0", "Fastest (0)", "5", "Standard (5)", "8", "Smaller (8)", "12", "Smallest (12)"); break;
                case "wav": _audioQKey = "Wav"; txtAudioQLabel.Text = "Bit depth"; Cb.Fill(cmbCvAudioQ, "16", "16-bit (CD)", "24", "24-bit", "32f", "32-bit float"); break;
                default: cmbCvAudioQ.Items.Clear(); break;
            }
            if (cmbCvAudioQ.Items.Count > 0) Cb.Sel(cmbCvAudioQ, c.S(_audioQKey));
            _cvLoading = false;
            UpdateSliderLabels();
            UpdateCvVisibility();
            UpdateOptionTexts();
            SyncSetup();
        }

        static string Level(string[] names, double v) { return names[Math.Max(1, Math.Min(names.Length, (int)Math.Round(v))) - 1]; }

        void UpdateSliderLabels()
        {
            if (txtQualityName == null) return;
            txtQualityName.Text = Level(QualityNames, -sldQuality.Value);
            txtSpeedName.Text = Level(SpeedNames, sldSpeed.Value);
            txtImgQ.Text = ((int)Math.Round(sldImgQuality.Value)).ToString();
            txtPngLevel.Text = ((int)Math.Round(sldPngLevel.Value)).ToString();
        }

        void SyncSizePicks()
        {
            double v = U.ToNum(txtTargetMB.Text, -1);
            for (int i = 0; i < segSizes.Children.Count && i < SizePicks.Length; i++) ((ToggleButton)segSizes.Children[i]).IsChecked = Math.Abs(SizePicks[i] - v) < 0.001;
        }

        // only what has an effect on the chosen format is on screen
        void UpdateCvVisibility()
        {
            ConvTarget t = Targets.Get(Cv.S("Target"));
            string rm = Cv.S("RateMode");
            bool video = t.Kind == "video", editing = t.Family == "prores" || t.Family == "dnxhr";
            pnlCvVideo.Visibility = expCvPicture.Visibility = Vis(video);
            pnlCvGif.Visibility = Vis(t.Kind == "gif");
            pnlCvAudio.Visibility = Vis(t.Kind == "audio");
            pnlCvImage.Visibility = Vis(t.Kind == "image");
            expCvSound.Visibility = Vis(video || t.Kind == "audio");
            pnlCvTrack.Visibility = Vis(video);
            chkCvNormalize.IsEnabled = !(video && Cv.S("Audio") == "none");
            expCvTrim.Visibility = Vis(t.Kind != "image");
            pnlRate.Visibility = Vis(!editing);
            pnlQuality.Visibility = Vis(!editing && rm != "size" && rm != "kbps");
            pnlTargetMB.Visibility = Vis(!editing && rm == "size");
            pnlKbps.Visibility = Vis(!editing && rm == "kbps");
            pnlProres.Visibility = Vis(t.Family == "prores");
            pnlEncoder.Visibility = Vis(t.Family == "h264" || t.Family == "hevc" || t.Family == "av1");
            pnlSpeed.Visibility = Vis(!editing);
            chkTenBit.Visibility = Vis(t.Family == "hevc" || t.Family == "av1" || t.Family == "vp9");
            chkFaststart.Visibility = Vis(t.Ext == "mp4" || t.Ext == "mov");
            chkWebpLossless.Visibility = Vis(t.Family == "webp");
            pnlImgQuality.Visibility = Vis(t.Family == "jpg" || (t.Family == "webp" && !Cv.B("WebpLossless")) || t.Family == "avif");
            pnlPngLevel.Visibility = Vis(t.Family == "png");
            pnlBackground.Visibility = Vis(t.Family == "jpg" || t.Family == "avif");
            pnlOutFolder.Visibility = Vis(Cv.S("OutMode") == "custom");
        }

        // the line under the format, the state at the right of each folded section, and what's wrong with a typed value
        void UpdateOptionTexts()
        {
            Hash c = Cv;
            ConvTarget t = Targets.Get(c.S("Target"));
            txtTargetHint.Text = TargetHint(t); txtTargetHint.Visibility = Vis(txtTargetHint.Text.Length > 0);
            string enc = c.S("Encoder");
            txtStPicture.Text = t.Family == "prores" || t.Family == "dnxhr" ? "" : (pnlEncoder.Visibility != Visibility.Visible || enc == "auto" ? "Automatic" : enc == "cpu" ? "Processor" : Encoders.VendorLabel(enc)) + "  ·  " + Level(SpeedNames, c.I("Speed", 3)).ToLowerInvariant() + " speed";
            ComboBoxItem au = cmbCvAudio.SelectedItem as ComboBoxItem;
            bool even = c.B("Normalize") && chkCvNormalize.IsEnabled;
            txtStSound.Text = t.Kind == "video" ? (au == null ? "" : (string)au.Content) + (even ? "  ·  evened out" : "") : even ? "Evened out" : "Unchanged";

            string from = c.S("TrimStart"), to = c.S("TrimEnd");
            double a = Fmt.ParseTime(from), b = Fmt.ParseTime(to);
            bool badA = from.Length > 0 && double.IsNaN(a), badB = to.Length > 0 && double.IsNaN(b), reversed = !badA && !badB && to.Length > 0 && b <= (double.IsNaN(a) ? 0 : a);
            txtTrimHint.Text = badA || badB ? "“" + (badA ? from : to) + "” isn't a time. Type 1:30 or 90." : reversed ? "The end has to come after the start." : "Type 1:30 or 90 (seconds). Applies to every file you convert.";
            SetFg(txtTrimHint, badA || badB || reversed ? "Err" : "Faint");
            SetEdge(txtTrimStart, badA); SetEdge(txtTrimEnd, badB || reversed);
            txtStTrim.Text = badA || badB || reversed ? "Check the times" : double.IsNaN(a) && double.IsNaN(b) ? "Whole file" : (a > 0 ? Fmt.Clock(a) : "Start") + " – " + (double.IsNaN(b) ? "end" : Fmt.Clock(b));
            SetFg(txtStTrim, badA || badB || reversed ? "Err" : txtStTrim.Text == "Whole file" ? "Faint" : "AccentHi");

            string dir = c.S("OutFolder").Trim();
            bool custom = c.S("OutMode") == "custom" && dir.Length > 0, badDir = custom && !Rooted(dir), kill = c.B("DeleteSource");
            SetEdge(txtOutFolder, badDir);
            txtStOutput.Text = badDir ? "Check the folder" : (custom ? FolderName(dir) : "Original's folder") + (kill ? "  ·  deletes originals" : "");
            SetFg(txtStOutput, badDir ? "Err" : kill ? "Warn" : "Faint");

            string bg = c.S("Background"); Color col = Colors.White; bool badBg = false;
            if (bg.Length > 0) { badBg = !System.Text.RegularExpressions.Regex.IsMatch(bg, "^#?[0-9a-fA-F]{6}$"); if (!badBg) col = (Color)ColorConverter.ConvertFromString("#" + bg.TrimStart('#')); }
            SetEdge(txtBackground, badBg);
            swBackground.Background = new SolidColorBrush(col);
        }

        static bool Rooted(string dir) { try { return Path.IsPathRooted(dir) && Path.GetFullPath(dir).Length > 2; } catch { return false; } }
        static string FolderName(string dir) { try { string n = Path.GetFileName(dir.TrimEnd('\\', '/')); return n.Length > 0 ? n : dir; } catch { return dir; } }
        static void SetFg(TextBlock t, string brush) { t.SetResourceReference(TextBlock.ForegroundProperty, brush); }
        static void SetEdge(TextBox t, bool bad) { if (bad) t.SetResourceReference(Control.BorderBrushProperty, "Err"); else t.ClearValue(Control.BorderBrushProperty); }

        void CvChanged()
        {
            UpdateCvVisibility();
            UpdateOptionTexts();
            SyncSetup();
            Conf.SaveSoon();
            UpdateConvertButtons();
            AnalyzeSoon();
        }

        // ---------------------------------------------------------------- presets (saved setups)
        void InitSetups()
        {
            FillSetups();
            cmbSetup.SelectionChanged += (s, e) =>
            {
                if (_setupLoading) return;
                string id = Cb.Val(cmbSetup);
                if (id == StdSetup) { _setupId = id; ApplySetup(new Hash()); return; }
                ConvSetup c = ConvSetups.All().FirstOrDefault(x => x.Id == id);
                if (c != null) { _setupId = id; ApplySetup(c.Options); }
            };
            btnSetupReset.Click += (s, e) => { ConvSetup c = ConvSetups.All().FirstOrDefault(x => x.Id == _setupId); ApplySetup(c == null ? new Hash() : c.Options); };
            btnSetupSave.Click += (s, e) => SaveSetup();
            btnSetupDelete.Click += (s, e) =>
            {
                ConvSetup c = ConvSetups.All().FirstOrDefault(x => x.Id == _setupId);
                if (c == null || ConvSetups.Builtin(c.Id) || Ask("Delete this preset?", "“" + c.Name + "” is removed from the list. The current settings stay as they are.", new[] { "Delete", "Cancel" }) != "Delete") return;
                ConvSetups.Delete(c.Id); _setupId = null; FillSetups(); SyncSetup();
            };
        }

        const string StdSetup = "standard";   // the converter's own defaults

        void FillSetups()
        {
            _setupLoading = true;
            cmbSetup.Items.Clear();
            // shown in the closed box when the settings match no preset
            cmbSetup.Items.Add(new ComboBoxItem { Content = "Custom", Tag = "", Visibility = Visibility.Collapsed });
            Cb.Add(cmbSetup, StdSetup, "Standard");
            List<ConvSetup> all = ConvSetups.All();
            bool mine = all.Any(x => !ConvSetups.Builtin(x.Id));
            if (mine) Cb.Header(cmbSetup, "YOUR PRESETS");
            foreach (ConvSetup c in all.Where(x => !ConvSetups.Builtin(x.Id))) Cb.Add(cmbSetup, c.Id, c.Name);
            if (mine) Cb.Header(cmbSetup, "BUILT IN");
            foreach (ConvSetup c in all.Where(x => ConvSetups.Builtin(x.Id))) Cb.Add(cmbSetup, c.Id, c.Name);
            _setupLoading = false;
        }

        // everything a preset decides; a key it doesn't name has its standard value
        static Hash SetupValues(Hash options)
        {
            Hash r = new Hash(), d = Conf.Defaults().H("Convert");
            foreach (var kv in d) if (!NotInSetup.Contains(kv.Key)) r[kv.Key] = options.ContainsKey(kv.Key) ? options[kv.Key] : kv.Value;
            return r;
        }

        internal static bool SameSetup(Hash current, Hash options) { return SetupValues(options).All(kv => U.Str(current[kv.Key]) == U.Str(kv.Value)); }

        void ApplySetup(Hash options)
        {
            foreach (var kv in SetupValues(options)) Cv[kv.Key] = kv.Value;
            LoadCvToUi();
            CvChanged();
        }

        void SyncSetup()
        {
            List<ConvSetup> all = ConvSetups.All();
            all.Insert(0, new ConvSetup { Id = StdSetup, Name = "Standard", Options = new Hash() });
            ConvSetup last = all.FirstOrDefault(x => x.Id == _setupId);
            ConvSetup hit = last != null && SameSetup(Cv, last.Options) ? last : all.FirstOrDefault(x => SameSetup(Cv, x.Options));
            if (hit != null) _setupId = hit.Id;
            _setupLoading = true;
            object want = cmbSetup.Items.Cast<ComboBoxItem>().FirstOrDefault(x => x.IsEnabled && (string)x.Tag == (hit == null ? "" : hit.Id));
            if (cmbSetup.SelectedItem != want) cmbSetup.SelectedItem = want;
            _setupLoading = false;
            txtSetupHint.Text = (hit == null && last != null ? "Changed from “" + last.Name + "”: " : "") + DescribeSetup(Cv) + ".";
            btnSetupReset.IsEnabled = hit == null;
            btnSetupReset.ToolTip = "Back to " + (last != null ? "“" + last.Name + "”" : "the standard settings");
            btnSetupSave.IsEnabled = hit == null;
            btnSetupDelete.IsEnabled = hit != null && hit.Id != StdSetup && !ConvSetups.Builtin(hit.Id);
        }

        static string DescribeSetup(Hash o)
        {
            ConvTarget t = Targets.Get(o.S("Target"));
            List<string> p = new List<string> { ShortTarget(t) };
            if (t.Kind == "video")
            {
                string rm = o.S("RateMode"), res = o.S("Res"), fps = o.S("Fps");
                if (t.Family != "prores" && t.Family != "dnxhr") p.Add(rm == "size" ? "under " + U.F(o.D("TargetMB")) + " MB" : rm == "kbps" ? U.F(o.D("Kbps")) + " kbps" : Level(QualityWords, o.I("Quality", 3)));
                if (U.ToNum(res, 0) > 0) p.Add("up to " + res + "p");
                if (U.ToNum(fps, 0) > 0) p.Add("up to " + fps + " fps");
                if (o.S("Audio") == "none") p.Add("no sound");
            }
            if (t.Kind == "image" && o.S("ImgResize") != "orig" && o.S("ImgResize").Length > 0) p.Add(o.S("ImgResize").EndsWith("%") ? o.S("ImgResize") + " size" : "up to " + o.S("ImgResize") + " px");
            if (o.B("Normalize") && (t.Kind == "audio" || (t.Kind == "video" && o.S("Audio") != "none"))) p.Add("even volume");
            return string.Join(", ", p);
        }

        void SaveSetup()
        {
            ConvSetup last = ConvSetups.All().FirstOrDefault(x => x.Id == _setupId && !ConvSetups.Builtin(x.Id));
            string name = Prompt("Save as a preset", "Keeps the format, quality, picture and sound settings. Trim and output folder are not part of it.", last == null ? "" : last.Name);
            name = (name ?? "").Trim();
            if (name.Length == 0) return;
            ConvSetup same = ConvSetups.All().FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.CurrentCultureIgnoreCase));
            if (same != null && ConvSetups.Builtin(same.Id)) { Toast("“" + same.Name + "” is a built-in preset. Pick another name."); return; }
            if (same != null && Ask("Replace this preset?", "There is already a preset called “" + same.Name + "”.", new[] { "Replace", "Cancel" }) != "Replace") return;
            StoreSetup(name);
            Toast("Preset “" + name + "” saved");
        }

        void StoreSetup(string name)
        {
            ConvSetup now = ConvSetups.Save(name, SetupValues(Cv));   // the same name replaces the earlier one
            _setupId = now == null ? null : now.Id;
            FillSetups(); SyncSetup();
        }

        // ---------------------------------------------------------------- adding files
        void AddConvertFiles()
        {
            Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog
            {
                Multiselect = true, Title = "Add files to convert",
                Filter = "Media files|" + string.Join(";", MediaExt.Select(x => "*" + x)) + "|All files|*.*"
            };
            if (d.ShowDialog(W) == true) AddConvertPaths(d.FileNames);
        }

        const int MaxAdd = 2000;

        // files and whole folders; the disk is read in the background and the rows arrive in small groups, so big folders don't freeze the window
        internal void AddConvertPaths(IEnumerable<string> paths)
        {
            List<string> todo = paths.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
            if (todo.Count == 0) return;
            _cvAdding = true; RefreshConvert();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                bool more;
                List<string> files = CollectMedia(todo, MaxAdd, out more);
                UiThread.Post(() => AddChunk(files, 0, more, Converter.Items.Count));
            });
        }

        void AddChunk(List<string> files, int from, bool more, int before)
        {
            int end = Math.Min(files.Count, from + 25);
            for (int i = from; i < end; i++) Converter.Add(files[i]);
            if (end < files.Count) { UiThread.D.BeginInvoke(DispatcherPriority.Background, new Action(() => AddChunk(files, end, more, before))); return; }
            _cvAdding = false;
            if (_cvClosed) return;
            RefreshConvert();
            if (files.Count == 0) Toast("No video, audio or image files there.");
            else if (more) Toast("Added the first " + U.FormatInt(MaxAdd) + " files.");
            else if (Converter.Items.Count <= before) Toast(files.Count == 1 ? "That file is already in the list." : "Those files are already in the list.");
        }

        // folders are searched for media files (a folder that can't be read is skipped); files named directly are always taken
        internal static List<string> CollectMedia(IEnumerable<string> paths, int max, out bool more)
        {
            more = false;
            List<string> r = new List<string>();
            foreach (string p in paths)
            {
                if (File.Exists(p)) { if (r.Count >= max) { more = true; return r; } r.Add(p); continue; }
                if (!Directory.Exists(p)) continue;
                Stack<string> dirs = new Stack<string>(); dirs.Push(p);
                while (dirs.Count > 0)
                {
                    string d = dirs.Pop();
                    try
                    {
                        foreach (string f in Directory.GetFiles(d).Where(IsMedia).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase))
                        {
                            if (r.Count >= max) { more = true; return r; }
                            r.Add(f);
                        }
                        // junctions and links can lead back up: don't follow them
                        foreach (string sub in Directory.GetDirectories(d).OrderByDescending(x => x, StringComparer.CurrentCultureIgnoreCase))
                            if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) == 0) dirs.Push(sub);
                    }
                    catch { }
                }
            }
            return r;
        }

        internal static List<string> PathsFromText(string text)
        {
            return (text ?? "").Split('\r', '\n').Select(x => x.Trim().Trim('"')).Where(x => x.Length > 2 && x.Length < 1000 && (x[1] == ':' || x.StartsWith("\\\\"))).ToList();
        }

        void PasteFiles()
        {
            List<string> l = new List<string>(); string text = "";
            try
            {
                if (Clipboard.ContainsFileDropList()) l = Clipboard.GetFileDropList().Cast<string>().ToList();
                else if (Clipboard.ContainsText()) { text = Clipboard.GetText(); l = PathsFromText(text); }
            }
            catch { }
            if (l.Count > 0) AddConvertPaths(l);
            else Toast(YtInfo.ExtractUrls(text).Count > 0 ? "That's a link. Paste it on the Download page." : "Copy files in Explorer first, then paste them here.");
        }

        // ---------------------------------------------------------------- the list
        void OnConvertKey(object s, KeyEventArgs e)
        {
            if (_page != "convert" || e.Handled || Keyboard.FocusedElement is TextBoxBase) return;
            bool ctrl = Keyboard.Modifiers == ModifierKeys.Control, plain = Keyboard.Modifiers == ModifierKeys.None;
            if (ctrl && e.Key == Key.V) { PasteFiles(); e.Handled = true; }
            else if (ctrl && e.Key == Key.A && lstConv.IsVisible) { lstConv.SelectAll(); lstConv.Focus(); e.Handled = true; }
            else if (ctrl && e.Key == Key.E && lstConv.SelectedItem != null) { RevealConv((ConvItem)lstConv.SelectedItem); e.Handled = true; }
            else if (plain && e.Key == Key.Escape && _cvDetailsOpen) { _cvDetailsOpen = false; LayoutConvert(); e.Handled = true; }
            else if (plain && e.Key == Key.Escape && lstConv.SelectedItems.Count > 0) { lstConv.UnselectAll(); e.Handled = true; }
            else if (plain && e.Key == Key.Return && e.OriginalSource is ListBoxItem && lstConv.SelectedItem != null) { OpenConv((ConvItem)lstConv.SelectedItem); e.Handled = true; }
        }

        // the row a double-click landed on; null for its buttons, the scroll bar and the empty space
        static object RowOf(object source)
        {
            DependencyObject d = source as DependencyObject;
            while (d != null)
            {
                if (d is ButtonBase || d is ScrollBar) return null;
                ListBoxItem i = d as ListBoxItem; if (i != null) return i.DataContext;
                d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            }
            return null;
        }

        static string ConvFile(ConvItem it) { return it.Status == "done" && File.Exists(it.Output) ? it.Output : it.Path; }

        void OpenConv(ConvItem it)
        {
            string f = ConvFile(it);
            if (File.Exists(f)) Shell.Open(f); else Toast("The file was moved or deleted.");
        }

        static void RevealConv(ConvItem it) { Shell.Reveal(ConvFile(it)); }

        void OnConvButton(object sender, RoutedEventArgs e)
        {
            Button b = e.OriginalSource as Button;
            if (b == null) return;
            ConvItem it = b.DataContext as ConvItem;
            string act = b.Tag as string;
            if (it == null || act == null) return;
            e.Handled = true;
            switch (act)
            {
                case "pause": Converter.TogglePause(it); break;
                case "cancel": Converter.Cancel(it); break;
                case "retry": RetryConv(new[] { it }); break;
                case "open": OpenConv(it); break;
                case "reveal": RevealConv(it); break;
                case "remove": Converter.Remove(it); break;
            }
            UpdateConvertButtons();
        }

        List<ConvItem> SelectedConv() { return lstConv.SelectedItems.Cast<ConvItem>().ToList(); }

        void FillConvMenu(ContextMenu m, ConvItem it)
        {
            List<ConvItem> sel = SelectedConv();
            bool one = sel.Count == 1;
            string n = one ? "" : " (" + sel.Count + ")";
            if (it.Status == "done") m.Items.Add(Mi("Open the converted file", "\uE768", () => OpenConv(it), one));
            m.Items.Add(Mi("Open the original", "\uE8A7", () => { if (File.Exists(it.Path)) Shell.Open(it.Path); else Toast("The file was moved or deleted."); }, one));
            m.Items.Add(Mi("Show in folder", "\uE838", () => RevealConv(it), one));
            m.Items.Add(new Separator());
            List<ConvItem> again = sel.Where(i => i.Status == "failed" || i.Status == "error" || i.Status == "cancelled").ToList();
            if (again.Count > 0) m.Items.Add(Mi("Try again" + n, "\uE72C", () => RetryConv(again)));
            m.Items.Add(Mi("Convert with the current settings" + n, "\uE8AB", StartConvert, btnConvert.IsEnabled));
            m.Items.Add(Mi("Stop" + n, "\uE71A", () => { foreach (ConvItem x in sel.OrderBy(i => i.Status == "queued" ? 0 : 1)) Converter.Cancel(x); }, sel.Any(i => i.Status == "running" || i.Status == "queued")));
            m.Items.Add(new Separator());
            if (one && (it.Status == "failed" || it.Status == "error")) m.Items.Add(Mi("Copy the error", "\uE8C8", () => { AppCore.SetClipboard(it.Name + "\r\n" + it.Info); Toast("Error copied"); }));
            m.Items.Add(Mi("Copy the file path" + n, "\uE8C8", () => { AppCore.SetClipboard(string.Join("\r\n", sel.Select(ConvFile))); Toast("Copied"); }));
            m.Items.Add(Mi("Remove from the list" + n, "\uE711", RemoveSelectedConv, sel.Any(i => i.Status != "running")));
        }

        // failed files run again with the settings they had; files that couldn't be read are read again
        void RetryConv(IEnumerable<ConvItem> items)
        {
            foreach (ConvItem it in items.ToList())
            {
                int at = Converter.Items.IndexOf(it);
                if (at < 0 || it.Status == "running" || it.Status == "queued") continue;
                if (it.Probe == null)
                {
                    Converter.Remove(it);
                    ConvItem again = Converter.Add(it.Path);
                    if (again == null) { Toast(it.Name + " was moved or deleted."); continue; }
                    int now = Converter.Items.IndexOf(again);
                    if (now > at) Converter.Items.Move(now, at);
                    continue;
                }
                Hash o = (it.Options ?? Cv).Copy();
                if (it.Options != null) o["DeleteSource"] = it.DeleteSource;
                Converter.Queue(new[] { it }, o);
            }
            RefreshConvert();
        }

        void RemoveSelectedConv()
        {
            List<ConvItem> sel = SelectedConv(), go = sel.Where(i => i.Status != "running").ToList();
            if (sel.Count > 0 && go.Count == 0) { Toast("Stop the conversion before you remove the file."); return; }
            int at = go.Count > 0 ? Converter.Items.IndexOf(go[0]) : 0;
            foreach (ConvItem it in go) Converter.Remove(it);
            // keep the keyboard where it was
            if (lstConv.IsKeyboardFocusWithin && Converter.Items.Count > 0) { lstConv.SelectedIndex = Math.Min(at, Converter.Items.Count - 1); FocusRow(lstConv, lstConv.SelectedItem); }
        }

        static void FocusRow(ListBox lb, object item)
        {
            if (item == null) return;
            lb.ScrollIntoView(item); lb.UpdateLayout();
            ListBoxItem c = lb.ItemContainerGenerator.ContainerFromItem(item) as ListBoxItem;
            if (c != null) c.Focus(); else lb.Focus();
        }

        void ClearConvList()
        {
            int waiting = Converter.Items.Count(i => i.Status == "queued");
            if (waiting > 0 && Ask("Clear the list?", waiting + " file" + U.S(waiting) + " " + U.Plural(waiting, "is", "are") + " still waiting to be converted.", new[] { "Clear list", "Cancel" }) != "Clear list") return;
            foreach (ConvItem it in Converter.Items.Where(i => i.Status != "running").ToList()) Converter.Remove(it);
            if (Converter.Items.Count == 0 && (Cv.S("TrimStart").Length > 0 || Cv.S("TrimEnd").Length > 0)) { Cv["TrimStart"] = ""; Cv["TrimEnd"] = ""; LoadCvToUi(); CvChanged(); }
        }

        // ---------------------------------------------------------------- layout and run bar
        // In a low window the details fold to one line and open in place of the list, like Cobalt's.
        void LayoutConvert()
        {
            double w = pageConvert.ActualWidth, h = pageConvert.ActualHeight;
            if (w <= 0 || h <= 0) return;
            double panel = Math.Max(344, Math.Min(400, w * .42)), left = w - panel - 16;
            if (Math.Abs(colCvPanel.Width.Value - panel) > 0.5) colCvPanel.Width = new GridLength(panel);
            bool files = Converter.Items.Count > 0, compact = h < 600;
            if (!compact || !files) _cvDetailsOpen = false;
            bool full = !compact || _cvDetailsOpen;
            cvList.Visibility = Vis(!_cvDetailsOpen);
            cardAnalysis.Visibility = Vis(files);
            Grid.SetRow(cardAnalysis, _cvDetailsOpen ? 1 : 2);
            cardAnalysis.Margin = T(0, _cvDetailsOpen ? 0 : 12, 0, 0);
            cardAnalysis.MaxHeight = compact ? double.PositiveInfinity : h * .41;
            cvDetails.Visibility = btnCopyCmd.Visibility = btnCvCmd.Visibility = Vis(full);
            btnCvDetails.Visibility = Vis(compact);
            btnCvDetails.Content = _cvDetailsOpen ? "Back" : "Details";
            txtCvPause.Visibility = txtCvStop.Visibility = Vis(left >= 560);
            ShowScope();
        }

        // the folded card still tells time and size
        void ShowScope()
        {
            bool folded = cvDetails.Visibility != Visibility.Visible && txtEstTime.Text != "—" && txtEstTime.Text.Length > 0;
            txtAnalysisScope.Text = folded ? txtEstTime.Text + "  ·  " + txtEstSize.Text + (_anScope.Length > 0 ? "  ·  " + _anScope : "") : _anScope;
        }

        // Many things can change at once (500 files being read): one update covers them all.
        void UpdateConvertButtons()
        {
            if (btnConvert == null || _cvClosed || _cvUpdatePending) return;
            _cvUpdatePending = true;
            W.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { _cvUpdatePending = false; if (!_cvClosed) RefreshConvert(); }));
        }

        void RefreshConvert()
        {
            if (btnConvert == null || _cvClosed) return;
            int run = 0, moving = 0, queued = 0, reading = 0, failed = 0, finished = 0, total = Converter.Items.Count; double bytes = 0;
            List<ConvItem> active = new List<ConvItem>();
            foreach (ConvItem i in Converter.Items)
            {
                if (i.Probe != null) bytes += i.Probe.Size;
                switch (i.Status)
                {
                    case "running": run++; if (!i.Suspended) moving++; active.Add(i); break;
                    case "queued": queued++; active.Add(i); break;
                    case "probing": reading++; break;
                    case "failed": case "error": failed++; break;
                    case "done": case "skipped": case "cancelled": finished++; break;
                }
            }
            if (active.Count > 0)
            {
                if (!_batchLive) { _batch.Clear(); _batchLive = true; _batchStart = DateTime.Now; _batchResult = null; }
                foreach (ConvItem i in active) _batch.Add(i);
            }
            else if (_batchLive)
            {
                _batchLive = false;
                int ok = _batch.Count(i => i.Status == "done"), bad = _batch.Count(i => i.Status == "failed"), off = _batch.Count(i => i.Status == "cancelled");
                List<string> r = new List<string>();
                if (ok > 0) r.Add(ok + " converted"); if (bad > 0) r.Add(bad + " failed"); if (off > 0) r.Add(off + " stopped");
                _batchResult = string.Join("  ·  ", r);
                _batch.Clear();
            }

            int sel = lstConv.SelectedItems.Count, open = OpenItems().Count, n = ConvertCandidates().Count;
            Hash o = Cv;
            bool ff = Tools.HasFfmpeg;
            txtConvertBtn.Text = _cvStarting ? "Checking…" : sel > 0 ? (n > 1 ? "Convert " + n + " selected" : n == 1 && total > 1 ? "Convert selected" : "Convert") : n > 1 ? "Convert " + (n == total ? "all " + n : n + " files") : "Convert";
            btnConvert.IsEnabled = n > 0 && ff && !_cvStarting;
            btnCvPause.IsEnabled = run > 0; btnCvCancel.IsEnabled = active.Count > 0;
            bool paused = run > 0 && moving == 0;
            txtCvPause.Text = paused ? "Resume" : "Pause"; icoCvPause.Text = paused ? "\uE768" : "\uE769";
            System.Windows.Automation.AutomationProperties.SetName(btnCvPause, txtCvPause.Text);

            if (_batchLive)
            {
                List<ConvItem> on = active.Where(i => i.Status == "running").ToList();
                int over = _batch.Count - active.Count;
                double pct = _batch.Count == 0 ? 0 : _batch.Sum(i => i.Status == "running" ? i.Progress : i.Status == "queued" || i.Status == "probing" ? 0 : 100) / _batch.Count;
                txtCvStatus.Text = paused ? "Paused" : _batch.Count == 1 ? "Converting" : "Converting " + Math.Min(over + 1, _batch.Count) + " of " + _batch.Count;
                txtCvDetail.Text = on.Count == 1 ? on[0].Name + (string.IsNullOrEmpty(on[0].Info) ? "" : "  ·  " + on[0].Info) : on.Count > 1 ? string.Join(", ", on.Select(i => i.Name)) : "Starting…";
                txtCvPct.Text = U.F(Math.Floor(pct), "0") + "%  ·  " + U.FormatDur(DateTime.Now - _batchStart) + " elapsed";
                pbConv.Value = pct;
            }
            else
            {
                txtCvPct.Text = ""; pbConv.Value = _batchResult != null && n == 0 ? 100 : 0;
                txtCvStatus.Text = !ff ? "FFmpeg is missing" : _cvAdding ? "Looking for files…" : reading > 0 ? "Reading " + reading + " file" + U.S(reading) + "…" : sel > 0 && total > 1 ? sel + " of " + total + " files selected"
                    : !string.IsNullOrEmpty(_batchResult) ? _batchResult : n > 0 ? n + " file" + U.S(n) + " ready" : "Ready";
                txtCvDetail.Text = !ff ? "Set it up in Settings › Updates & tools to convert files." : total == 0 ? "Add files, pick a format, then press Convert." : n > 0 ? WhatConvertDoes(o, n, open, sel > 0)
                    : open > 0 ? (open == 1 ? "This file" : "These files") + " can't become " + ShortTarget(Targets.Get(o.S("Target"))) + ". Pick another format."
                    : reading > 0 ? "One moment." : sel > 0 ? "Nothing in the selection can be converted." : failed > 0 ? "Some files can't be read. Point at the red text for the reason." : "Double-click a file to open it.";
            }

            txtCvCount.Text = total == 0 ? "" : total + " file" + U.S(total) + (bytes > 0 ? "  ·  " + U.FormatBytes(bytes) : "") + (sel > 0 ? "  ·  " + sel + " selected" : "");
            cvEmpty.Visibility = Vis(total == 0);
            cvActions.Visibility = Vis(total > 0);
            btnCvSelect.Content = sel == total && total > 0 ? "Select none" : "Select all";
            btnCvRetry.Visibility = Vis(failed > 0);
            btnCvRemove.IsEnabled = sel > 0;
            btnCvClear.IsEnabled = finished > 0;
            btnCvClearAll.IsEnabled = total > run;
            txtCvLocked.Visibility = Vis(active.Count > 0);
            if (cardAnalysis.Visibility != Vis(total > 0) || (_cvDetailsOpen && total == 0)) LayoutConvert();
        }

        static string WhatConvertDoes(Hash o, int n, int open, bool selected)
        {
            ConvTarget t = Targets.Get(o.S("Target"));
            string what = n < open ? n + " of " + open + (selected ? " selected" : "") + " files" : selected ? "the selected file" + U.S(n) : n == 1 ? "the file" : "all " + n + " files";
            return (t.Kind == "remux" ? "Moves " + what + " into " + t.Ext.ToUpperInvariant() + " without re-encoding" : "Converts " + what + " to " + ShortTarget(t)) + (o.B("DeleteSource") ? ", then deletes the original" + U.S(n) : "") + (n < open ? ". The rest can't become that." : ".");
        }

        // With a selection only those files are meant, otherwise every file that hasn't been converted yet.
        // Files that can't become the chosen format are left alone, ready for another one.
        List<ConvItem> ConvertCandidates()
        {
            ConvTarget t = Targets.Get(Cv.S("Target"));
            return OpenItems().Where(i => Targets.Applies(t, i.Probe)).ToList();
        }

        List<ConvItem> OpenItems()
        {
            if (lstConv.SelectedItems.Count > 0) return lstConv.SelectedItems.Cast<ConvItem>().Where(i => i.Probe != null && i.Status != "running" && i.Status != "queued").ToList();
            return Converter.Items.Where(i => i.Probe != null && (i.Status == "ready" || i.Status == "failed" || i.Status == "cancelled" || i.Status == "skipped")).ToList();
        }

        List<ConvItem> AnalysisItems()
        {
            if (lstConv.SelectedItems.Count > 0) return lstConv.SelectedItems.Cast<ConvItem>().Where(i => i.Probe != null).ToList();
            return OpenItems();
        }

        void StartConvert()
        {
            List<ConvItem> items = ConvertCandidates();
            if (items.Count == 0 || _cvStarting) return;
            Hash o = Cv.Copy();
            CancelMeasure();
            _cvStarting = true; RefreshConvert();
            AnView.Compute(items, o, v =>
            {
                _cvStarting = false;
                if (_cvClosed) return;
                RefreshConvert();
                FinishStart(v, o);
            });
        }

        void FinishStart(AnView v, Hash o)
        {
            if (v.Applicable == 0) { Toast(v.Rows.Count == 1 ? v.Rows[0].An.Headline : "None of these files can become " + ShortTarget(v.Target) + ".", 4500); return; }
            List<string> problems = v.Rows.Where(r => r.An.Applicable).SelectMany(r => r.An.Notes).Where(n => n.Level == "bad" || n.Level == "pointless").Select(n => n.Text).Distinct().ToList();
            if (problems.Count > 0)
            {
                string msg = string.Join("\n\n", problems.Take(4)) + (problems.Count > 4 ? "\n\nAnd " + (problems.Count - 4) + " more." : "");
                if (Ask("Convert anyway?", msg, new[] { "Convert anyway", "Cancel" }) != "Convert anyway") return;
            }
            if (o.B("DeleteSource") && Ask("Delete the original" + U.S(v.Applicable) + " afterwards?", (v.Applicable == 1 ? "The original file is" : "The " + v.Applicable + " original files are each") + " deleted once the conversion has succeeded. You can turn this off under Output.", new[] { "Convert and delete", "Cancel" }) != "Convert and delete") return;
            if (_cvClosed) return;
            int queued = Converter.Queue(v.Rows.Select(r => r.Item).Where(i => Converter.Items.Contains(i)).ToList(), o);
            lstConv.UnselectAll();
            RefreshConvert();
            int skipped = v.Rows.Count - queued;
            if (queued == 0) Toast("Nothing to convert: the files already exist.");
            else if (skipped > 0) Toast(queued + " file" + U.S(queued) + " queued, " + skipped + " skipped");
        }

        // ---------------------------------------------------------------- before you convert
        class AnRow { public ConvItem Item; public ProbeInfo Probe; public Measurement M; public Analysis An; public string Sig; }

        class AnView
        {
            public List<AnRow> Rows = new List<AnRow>(); public Hash O; public ConvTarget Target; public List<Note> Notes = new List<Note>();
            public double Size, Time, SrcSize; public int Applicable, Unclear, Measured, NeedMeasure, Parallel = 1; public string Sig = "";

            // Looks at every file off the UI thread (it checks the disk for each), then hands the result to the UI thread.
            public static void Compute(List<ConvItem> items, Hash o, Action<AnView> done)
            {
                AnView v = new AnView { O = o, Target = Targets.Get(o.S("Target")) };
                foreach (ConvItem it in items) v.Rows.Add(new AnRow { Item = it, Probe = it.Probe, M = it.Measured });
                HashSet<string> reserved = new HashSet<string>(Converter.Items.Where(i => (i.Status == "queued" || i.Status == "running") && i.Output != null).Select(i => i.Output.ToLowerInvariant()));
                int parallel = Converter.AtOnce(v.Target.Kind == "image");
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try { v.Fill(reserved, parallel); }
                    catch (Exception ex)
                    {
                        Log.Write("Converter analysis failed: " + ex, "warn");
                        foreach (AnRow r in v.Rows) if (r.An == null) r.An = new Analysis { Verdict = "bad", Headline = ex.Message, Applicable = false };
                    }
                    UiThread.Post(() => { foreach (AnRow r in v.Rows) r.Item.LastAnalysis = r.An; done(v); });
                });
            }

            void Fill(HashSet<string> reserved, int parallel)
            {
                double rs = 0, ms = 0, rt = 0, mt = 0;   // rough and measured totals of the measured files
                List<double[]> roughs = new List<double[]>();
                foreach (AnRow r in Rows)
                {
                    r.Sig = ConvAnalyze.Signature(r.Probe, O);
                    if (r.M != null && r.M.Sig != r.Sig) r.M = null;
                    // one odd file must not take the others with it
                    try { r.An = ConvAnalyze.Analyze(r.Probe, O, Target, r.M, reserved); }
                    catch (Exception ex)
                    {
                        Log.Write("Converter analysis of " + r.Item.Name + " failed: " + ex, "warn");
                        r.An = new Analysis { Verdict = "bad", Headline = "SOURDOH couldn't work out this file.", Applicable = false }; r.An.Add("bad", r.An.Headline); Unclear++;
                    }
                    if (!r.An.Applicable) continue;
                    Applicable++; SrcSize += r.Probe.Size;
                    double es = Math.Max(0, r.An.EstSize), et = Math.Max(0, r.An.EstTime);
                    if (r.An.Measured)
                    {
                        Measured++; Size += es; Time += et;
                        if (r.M == null) continue;
                        Analysis rough = ConvAnalyze.Analyze(r.Probe, O, Target, null, null);
                        if (rough.EstSize > 0) { rs += rough.EstSize; ms += es; }
                        if (rough.EstTime > 0) { rt += rough.EstTime; mt += et; }
                    }
                    else { roughs.Add(new[] { es, et }); if (Target.Kind != "remux") NeedMeasure++; }
                }
                // unmeasured files borrow the correction learned from the measured ones
                foreach (double[] r in roughs) { Size += r[0] * (rs > 0 ? ms / rs : 1); Time += r[1] * (rt > 0 ? mt / rt : 1); }
                Parallel = Math.Max(1, Math.Min(parallel, Applicable));
                if (Parallel > 1) Time = Time / Parallel * 1.15;
                Sig = string.Join("|", Rows.Select(r => r.Sig));

                // the same remark about several files is one line; the size rows already say how much smaller it gets
                Dictionary<string, int> count = new Dictionary<string, int>(); List<Note> order = new List<Note>();
                foreach (Note n in Rows.SelectMany(r => r.An.Notes))
                {
                    if (n.Level == "ok" && n.Text.StartsWith("About ") && n.Text.EndsWith("smaller than the source.")) continue;
                    int c; if (!count.TryGetValue(n.Text, out c)) order.Add(n);
                    count[n.Text] = c + 1;
                }
                Notes = order.OrderBy(n => n.Level == "bad" ? 0 : n.Level == "pointless" ? 1 : n.Level == "warn" ? 2 : n.Level == "ok" ? 3 : 4).ThenByDescending(n => count[n.Text]).Take(Rows.Count > 1 ? 6 : 9)
                    .Select(n => count[n.Text] < Rows.Count ? new Note(n.Level, count[n.Text] + " of " + Rows.Count + " files: " + n.Text) : n).ToList();
            }
        }

        // only while the page is on screen: nobody waits for an estimate they can't see
        void AnalyzeSoon() { if (_anTimer != null && !_cvClosed && _page == "convert") { _anTimer.Stop(); _anTimer.Start(); } }

        void RunAnalysis(bool measure)
        {
            if (_cvClosed || txtVerdict == null) return;
            List<ConvItem> items = AnalysisItems();
            int gen = ++_anGen;
            _anMeasure |= measure;   // survives when a newer run replaces this one
            if (items.Count == 0) { CancelMeasure(); ShowNoAnalysis(); return; }
            AnView.Compute(items, Cv.Copy(), v => { if (gen != _anGen || _cvClosed) return; bool m = _anMeasure; _anMeasure = false; ShowAnalysis(v, m); });
        }

        void ShowNoAnalysis()
        {
            verdictBadge.Visibility = Visibility.Collapsed; txtVerdict.Text = "—";
            _anScope = Converter.Items.Any(i => i.Status == "probing") ? "Reading the files…" : lstConv.SelectedItems.Count > 0 ? "This file can't be read." : "Nothing left to convert. Select a file to convert it again.";
            foreach (TextBlock t in new[] { txtEstTime, txtEstSize, txtEstEncoder, txtEstOut }) t.Text = "—";
            foreach (TextBlock t in new[] { txtEstTimeSub, txtEstSizeSub, txtEstEncoderSub }) t.Text = "";
            icNotes.ItemsSource = null; txtCommand.Text = "";
            btnMeasure.IsEnabled = btnCopyCmd.IsEnabled = btnCvCmd.IsEnabled = false;
            ShowScope();
        }

        void ShowAnalysis(AnView v, bool measure)
        {
            ConvTarget t = v.Target;
            // a test encode of other settings or files is of no use any more
            if (_measuring && _measureSig != v.Sig) CancelMeasure();
            AnRow first = v.Rows.FirstOrDefault(r => r.An.Applicable) ?? v.Rows[0];
            // files that can't become this format are left out, so they don't spoil the verdict on the others
            List<int> marks = v.Rows.Where(r => r.An.Applicable || v.Applicable == 0).Select(r => r.An.Verdict == "bad" ? 3 : r.An.Verdict == "pointless" ? 2 : r.An.Verdict == "caution" ? 1 : 0).ToList();
            int worst = marks.Max(); bool mixed = worst > 0 && marks.Any(x => x < worst); if (mixed) worst = 1;
            verdictBadge.Visibility = Visibility.Visible;
            verdictBadge.SetResourceReference(Border.BackgroundProperty, worst == 3 ? "ErrSoft" : worst >= 1 ? "WarnSoft" : "OkSoft");
            SetFg(txtVerdict, worst == 3 ? "Err" : worst >= 1 ? "Warn" : "Ok");
            txtVerdict.Text = v.Applicable == 0 ? "Can't convert" : worst == 3 ? "Not recommended" : worst == 2 ? "Not worth it" : mixed ? "Check the notes" : worst == 1 ? "Works, with caveats" : "Good to go";
            int n = v.Rows.Count;
            _anScope = (n == 1 ? v.Rows[0].Item.Name : lstConv.SelectedItems.Count > 0 ? n + " selected files" : n + " files") + (n > 1 && v.Applicable + v.Unclear < n ? "  ·  " + (n - v.Applicable - v.Unclear) + " can't become " + ShortTarget(t) : "") + (v.Unclear > 0 ? "  ·  " + v.Unclear + " couldn't be worked out" : "");

            bool any = v.Applicable > 0;
            txtEstTime.Text = !any ? "—" : v.Time < 1 ? "Under a second" : "≈ " + U.FormatDur(v.Time);
            txtEstSize.Text = !any ? "—" : "≈ " + U.FormatBytes(v.Size);
            string state = t.Kind == "remux" ? "copied, not re-encoded" : v.NeedMeasure == 0 ? "measured with a short test" : _measuring ? "rough guess, measuring…" : v.Measured > 0 ? v.Measured + " of " + v.Applicable + " files measured" : "rough guess";
            if (n == 1 && first.M != null && first.An.Measured && first.M.Speed > 0 && t.Kind != "image") state = U.F(first.M.Speed, first.M.Speed < 10 ? "0.0" : "0") + "× real time, measured";
            txtEstTimeSub.Text = !any ? "" : state + (v.Parallel > 1 ? ", " + v.Parallel + " at once" : "");
            double change = v.SrcSize > 0 ? v.Size / v.SrcSize - 1 : 0;
            txtEstSizeSub.Text = !any || v.SrcSize <= 0 ? "" : "from " + U.FormatBytes(v.SrcSize) + (Math.Abs(change) < 0.005 ? ", about the same" : change > 1 ? ", " + U.F(change + 1, change < 9 ? "0.0" : "0") + "× bigger" : ", " + U.F(Math.Abs(change) * 100, "0") + "% " + (change > 0 ? "bigger" : "smaller"));
            string enc, sub; DescribeEncoder(first.An, v.O, t, out enc, out sub);
            txtEstEncoder.Text = any ? enc : "—"; txtEstEncoderSub.Text = any ? sub : "";
            txtEstOut.Text = !any || first.An.OutPath.Length == 0 ? "—" : v.Applicable == 1 ? first.An.OutPath : v.O.S("OutMode") == "custom" ? Path.GetDirectoryName(first.An.OutPath) : "Next to each original";
            icNotes.ItemsSource = v.Notes;
            txtCommand.Text = first.An.Plan != null ? first.An.Plan.Command : "";
            btnCopyCmd.IsEnabled = btnCvCmd.IsEnabled = txtCommand.Text.Length > 0;
            btnMeasure.IsEnabled = any && t.Kind != "remux";
            ShowScope();

            if (measure && Cv.B("AutoMeasure") && Tools.HasFfmpeg && Converter.Running == 0 && !_measuring)
            {
                // a file whose test already failed with these settings isn't tried over and over
                List<AnRow> todo = v.Rows.Where(r => r.An.Applicable && !r.An.Measured && r.M == null).Take(4).ToList();
                if (todo.Count > 0) StartMeasure(todo, v);
            }
        }

        void DescribeEncoder(Analysis a, Hash o, ConvTarget t, out string name, out string sub)
        {
            string enc = a.Plan == null ? "" : a.Plan.Encoder ?? "";
            sub = "";
            switch (enc)
            {
                case "libx264": name = "x264"; break;
                case "libx265": name = "x265"; break;
                case "libsvtav1": name = "SVT-AV1"; break;
                case "libaom-av1": name = "libaom AV1"; break;
                case "libvpx-vp9": name = "libvpx VP9"; break;
                case "prores_ks": name = "ProRes " + o.S("Prores").ToUpperInvariant(); sub = "processor"; break;
                case "dnxhd": name = "DNxHR HQ"; sub = "processor"; break;
                case "copy": name = "None"; sub = "picture and sound are copied"; break;
                case "gif": name = "GIF"; sub = o.I("GifFps", 15) + " fps, " + (o.S("GifWidth") == "orig" ? "original width" : "up to " + o.S("GifWidth") + " px wide"); break;
                default: name = Encoders.IsGpu(enc) ? VendorEncoder(enc.Substring(enc.LastIndexOf('_') + 1)) : enc.Length > 0 ? enc.ToUpperInvariant() : "—"; break;
            }
            if (t.Kind == "video" && t.Family != "prores" && t.Family != "dnxhr")
            {
                string rm = o.S("RateMode");
                sub = (Encoders.IsGpu(enc) ? "graphics card" : "processor") + ", " + (rm == "size" ? "under " + U.F(o.D("TargetMB"), "0.#") + " MB" : rm == "kbps" ? U.F(o.D("Kbps"), "0") + " kbps" : Level(QualityWords, o.I("Quality", 3))) + (a.Plan != null && a.Plan.TwoPass ? ", two passes" : "");
            }
            else if (t.Kind == "audio") { ComboBoxItem q = cmbCvAudioQ.SelectedItem as ComboBoxItem; name = Codecs.Nice(t.Family); sub = q == null ? "" : (string)q.Content; }
            else if (t.Kind == "image") { name = t.Family == "jpg" ? "JPEG" : ShortTarget(t); sub = t.Family == "png" || t.Family == "bmp" || t.Family == "tiff" || (t.Family == "webp" && o.B("WebpLossless")) ? "lossless" : "quality " + o.I("ImgQuality", 90); }
        }

        void CancelMeasure() { _measureGen++; _measuring = false; _measureSig = ""; }

        void MeasureNow()
        {
            if (!Tools.HasFfmpeg) { Toast("Set up FFmpeg in Settings › Updates & tools first."); return; }
            if (Converter.Running > 0) { Toast("Wait until the conversion is done: it would slow the test down."); return; }
            List<ConvItem> items = AnalysisItems();
            if (items.Count == 0) return;
            foreach (ConvItem it in items) it.Measured = null;
            CancelMeasure();
            int gen = ++_anGen;
            AnView.Compute(items, Cv.Copy(), v =>
            {
                if (gen != _anGen || _cvClosed) return;
                List<AnRow> todo = v.Rows.Where(r => r.An.Applicable && !r.An.Measured).Take(12).ToList();
                if (todo.Count > 0) StartMeasure(todo, v);
                ShowAnalysis(v, false);
            });
        }

        // encodes a short sample of each file with these exact settings, one after the other
        void StartMeasure(List<AnRow> rows, AnView v)
        {
            int gen = ++_measureGen;
            _measuring = true; _measureSig = v.Sig;
            txtEstTimeSub.Text = "rough guess, measuring…";
            Hash o = v.O; ConvTarget t = v.Target;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                foreach (AnRow r in rows)
                {
                    if (gen != _measureGen) return;
                    Measurement m = ConvAnalyze.Measure(r.Probe, o, t, () => gen != _measureGen || Converter.Running > 0);
                    if (gen != _measureGen) return;
                    ConvItem it = r.Item;
                    // a test that was interrupted says nothing
                    if (m.Ok || m.Error != null) UiThread.Post(() => { if (gen != _measureGen) return; it.Measured = m; RunAnalysis(false); });
                }
                UiThread.Post(() => { if (gen != _measureGen) return; CancelMeasure(); RunAnalysis(false); });
            });
        }
    }
}
