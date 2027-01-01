using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Threading;

namespace SOURDOH
{
    public class DlJob : Bindable
    {
        public string Id = Guid.NewGuid().ToString("N").Substring(0, 12);
        public long Order;                   // whose turn it is: the lowest waiting number starts first, wherever the row is shown
        public string Url, VideoId, Folder, Template, ThumbUrl, PresetName;
        public string TempDir { get { return string.IsNullOrEmpty(Folder) ? null : Folder.TrimEnd('\\') + "\\.sourdoh-tmp-" + Id; } }
        public Hash Options;
        public DateTime Added = DateTime.Now, Finished;
        public double Duration, TotalApprox;
        public readonly List<string> LogTail = new List<string>();
        public string LogFile;
        internal ChildProc Proc;
        internal string StopReason;          // while a stop is in flight: pause, cancel, remove, hold (waits by itself) or speed (restarts with another limit)
        internal int AutoRetries;            // automatic retries after transient server errors
        internal bool LoginRetry;            // use the login the browser extension sent (the site asked for one)
        internal string LoginFile;           // its temporary cookies.txt while yt-dlp runs
        internal readonly List<string> Dests = new List<string>();
        internal bool IgnoreQuiet;           // "download now": don't wait for quiet hours
        internal bool SlowRun;               // this run uses the quiet-hours limit
        internal bool IsLive, Held, Redo;
        internal string Replace;            // "download again": the file the new copy takes the place of
        // yt-dlp finishes here, away from the user's files; the result moves to Folder at the end
        internal string OutDir { get { return TempDir == null ? null : TempDir + "\\out"; } }
        internal string WaitWhy;             // found by the worker (a network folder is away); valid until NotBefore
        internal DateTime NotBefore;         // an automatic retry waits a moment
        internal Thread Worker;
        internal volatile Task Cleaning;     // its temp folder is being deleted
        string _key; internal string Key { get { return _key ?? (_key = YtInfo.UrlKey(Url)); } }

        string _title = "", _channel = "", _status = "queued", _statusText = "Queued", _info = "", _error = "", _out = "", _speed = "", _eta = "", _size = "";
        double _progress; bool _indet, _thumbAsked; ImageSource _thumb;
        public string Title { get { return _title; } set { if (Set(ref _title, value ?? "", "Title")) Raise("DisplayTitle"); } }
        public string DisplayTitle { get { return _title.Length > 0 ? _title : Url; } }
        public string Channel { get { return _channel; } set { if (Set(ref _channel, value ?? "", "Channel")) Raise("Sub"); } }
        public string Sub { get { string d = Presets.Describe(Options ?? new Hash()); return _channel.Length > 0 ? _channel + "  ·  " + d : d; } }
        public string Status { get { return _status; } set { if (Set(ref _status, value, "Status")) { Raise("IsActive"); Raise("CanPause"); Raise("CanResume"); Raise("CanRetry"); Raise("IsDone"); } } }
        public string StatusText { get { return _statusText; } set { Set(ref _statusText, value, "StatusText"); } }
        public string Info { get { return _info; } set { Set(ref _info, value, "Info"); } }
        public string Error { get { return _error; } set { Set(ref _error, value ?? "", "Error"); } }
        public string OutputFile { get { return _out; } set { Set(ref _out, value ?? "", "OutputFile"); } }
        public string SpeedText { get { return _speed; } set { Set(ref _speed, value, "SpeedText"); } }
        public string EtaText { get { return _eta; } set { Set(ref _eta, value, "EtaText"); } }
        public string SizeText { get { return _size; } set { Set(ref _size, value, "SizeText"); } }
        public double Progress { get { return _progress; } set { Set(ref _progress, value, "Progress"); } }
        public bool Indeterminate { get { return _indet; } set { Set(ref _indet, value, "Indeterminate"); } }
        // loaded when a row first shows it, so a queue of hundreds doesn't fetch hundreds of pictures at once
        public ImageSource Thumb { get { if (_thumb == null && !_thumbAsked) { _thumbAsked = true; LoadThumb(); } return _thumb; } set { Set(ref _thumb, value, "Thumb"); } }
        public bool IsActive { get { return _status == "running"; } }
        public bool IsDone { get { return _status == "done"; } }
        public bool CanPause { get { return _status == "running" || _status == "queued"; } }
        public bool CanResume { get { return _status == "paused"; } }
        public bool CanRetry { get { return _status == "failed" || _status == "cancelled" || _status == "skipped"; } }
        public bool Finishedish { get { return _status == "done" || _status == "failed" || _status == "cancelled" || _status == "skipped"; } }

        // values written by the worker thread, copied to the bound properties by the UI ticker
        internal readonly object Sync = new object();
        public double SpeedVal; internal double NSpeedVal;
        internal bool Dirty; internal double NProgress; internal bool NIndet; internal string NInfo = "", NSpeed = "", NEta = "", NSize = "", NTitle, NChannel, NThumb, NStatus;

        public void AddLog(string line)
        {
            lock (LogTail) { LogTail.Add(line); if (LogTail.Count > 400) LogTail.RemoveRange(0, LogTail.Count - 400); }
        }

        public void LoadThumb()
        {
            if (_thumb != null || !Conf.S.H("UI").B("Thumbs")) return;
            string url = ThumbCache.BestUrl(VideoId, ThumbUrl, false);
            if (!string.IsNullOrEmpty(url)) ThumbCache.Load(url, 192, img => Thumb = img);
        }

        public Hash ToHash()
        {
            // a download that was busy continues by itself next time; one that was paused by hand stays paused
            string st = _status == "running" ? "queued" : _status == "queued" && Downloads.QueuePaused ? "paused" : _status;
            List<object> dests; lock (Dests) dests = Dests.Cast<object>().ToList();
            return new Hash { { "Id", Id }, { "Order", Order }, { "Url", Url }, { "VideoId", VideoId ?? "" }, { "Title", _title }, { "Channel", _channel }, { "Folder", Folder ?? "" }, { "Template", Template ?? "" },
                              { "ThumbUrl", ThumbUrl ?? "" }, { "Preset", PresetName ?? "" }, { "Options", Options }, { "Status", st }, { "Error", _error }, { "Output", _out },
                              { "Duration", Duration }, { "Progress", st == "done" ? 100.0 : _progress }, { "Added", Added.ToString("o") }, { "Dests", dests } };
        }

        static readonly string[] Known = { "queued", "paused", "done", "failed", "cancelled", "skipped" };
        public static DlJob From(Hash h)
        {
            DlJob j = new DlJob();
            j.Id = h.S("Id").Length > 0 ? h.S("Id") : j.Id; j.Url = h.S("Url"); j.VideoId = h.S("VideoId"); j._title = h.S("Title"); j._channel = h.S("Channel");
            j.Folder = h.S("Folder"); j.Template = h.S("Template"); j.ThumbUrl = h.S("ThumbUrl"); j.PresetName = h.S("Preset");
            Hash o = Conf.DefaultOptions(); foreach (var kv in h.H("Options")) o[kv.Key] = kv.Value; j.Options = o;
            j._status = h.S("Status");
            if (Array.IndexOf(Known, j._status) < 0) j._status = "paused";
            j.Order = (long)h.D("Order");
            j._error = h.S("Error"); j._out = h.S("Output"); j.Duration = h.D("Duration"); j._progress = h.D("Progress");
            DateTime d; if (DateTime.TryParse(h.S("Added"), null, System.Globalization.DateTimeStyles.RoundtripKind, out d)) j.Added = d;
            List<object> ds = h["Dests"] as List<object>; if (ds != null) foreach (object x in ds) j.Dests.Add(U.Str(x));
            j._statusText = Downloads.StatusLabel(j._status, j._error);
            return j;
        }
    }

    // ---------------------------------------------------------------------------------------------
    //  yt-dlp command line
    // ---------------------------------------------------------------------------------------------
    public static class DlArgs
    {
        public const string ProgressTemplate = "download:SOURDOH|%(progress.status)s|%(progress.downloaded_bytes)s|%(progress.total_bytes)s|%(progress.total_bytes_estimate)s|%(progress.speed)s|%(progress.eta)s|%(progress.fragment_index)s|%(progress.fragment_count)s|%(info.vcodec)s|%(info.acodec)s";
        public const string PpTemplate = "postprocess:SOURDOHPP|%(progress.status)s|%(progress.postprocessor)s";
        public const string MetaTemplate = "video:%(.{id,filename,format_id,title,uploader,channel,duration,thumbnail,webpage_url,filesize_approx,format,resolution,ext,height,fps,vcodec,acodec,is_live})j";

        // the format-selection part (also used to preview what will be picked)
        public static List<string> Selection(Hash o)
        {
            List<string> a = new List<string>();
            string mode = o.S("Mode"), custom = o.S("CustomFormat").Trim();
            if (mode == "audio")
            {
                a.Add("-f"); a.Add(custom.Length > 0 ? custom : "ba/b");
                string af = o.S("AudioFormat");
                // with even loudness the sound is encoded again anyway, so the best source wins over a matching one
                if (custom.Length > 0 || Loudness(o) != null) return a;
                if (af == "m4a" || af == "aac") { a.Add("-S"); a.Add("acodec:aac"); }
                else if (af == "opus") { a.Add("-S"); a.Add("acodec:opus"); }
                return a;
            }
            if (mode != "video" && mode != "videoonly") return a;
            string cont = o.S("Container");
            if (custom.Length > 0) { a.Add("-f"); a.Add(custom); }
            else
            {
                // a limit, not a wish: sorting by it would take 720p60 before 1080p30. Without anything below it, the best there is.
                string mf = o.S("MaxFps"), cap = mf == "60" || mf == "30" ? "[fps<=?" + mf + "]" : null;
                a.Add("-f"); a.Add(mode == "videoonly" ? (cap == null ? "" : "bv" + cap + "/b" + cap + "/") + "bv/b" : (cap == null ? "" : "bv*" + cap + "+ba/b" + cap + "/") + "bv*+ba/b");
                List<string> sort = new List<string>();
                string codec = o.S("Codec");
                if (codec == "h264") sort.Add("vcodec:h264");
                else if (codec == "vp9") sort.Add("vcodec:vp9");
                else if (codec == "av1") sort.Add("vcodec:av01");
                else if (codec == "h265") sort.Add("vcodec:h265");
                if (Conf.S.H("Download").B("PreferSdr")) sort.Add("hdr:sdr");
                string q = o.S("Quality");
                sort.Add(q == "best" || q.Length == 0 ? "res" : "res:" + q);
                if (cont == "mp4" || cont == "mov") sort.Add("acodec:aac");
                else if (cont == "webm") sort.Add("acodec:opus");
                a.Add("-S"); a.Add(string.Join(",", sort));
            }
            if (cont == "auto" || cont.Length == 0) { if (mode == "video") { a.Add("--merge-output-format"); a.Add("mp4/mkv"); } }
            else
            {
                if (mode == "video") { a.Add("--merge-output-format"); a.Add(cont); }
                a.Add("--remux-video"); a.Add(cont);
            }
            return a;
        }

        // Even loudness (-14 LUFS, like the streaming services) needs the sound to be encoded again. "Original format" promises
        // an untouched copy, so nothing is done there. Returns the FFmpeg output options, or null when it doesn't apply.
        public static List<string> Loudness(Hash o)
        {
            if (!o.B("Normalize") || o.S("Mode") != "audio") return null;
            string af = o.S("AudioFormat"), q = o.S("AudioQuality");
            bool best = q == "best" || q.Length == 0;
            List<string> a = new List<string> { "-c:a" };
            switch (af)
            {
                case "mp3": a.Add("libmp3lame"); a.Add(best ? "-q:a" : "-b:a"); a.Add(best ? "0" : q + "k"); break;
                case "m4a": case "aac": a.Add("aac"); a.Add("-b:a"); a.Add(best ? "256k" : q + "k"); break;
                case "opus": a.Add("libopus"); a.Add("-b:a"); a.Add(best ? "192k" : q + "k"); break;
                case "vorbis": a.Add("libvorbis"); a.Add(best ? "-q:a" : "-b:a"); a.Add(best ? "8" : q + "k"); break;
                case "flac": a.Add("flac"); break;
                case "alac": a.Add("alac"); break;
                case "wav": a.Add("pcm_s16le"); break;
                default: return null;
            }
            a.AddRange(new[] { "-af", "loudnorm=I=-14:TP=-1.5:LRA=11", "-ar", "48000" });   // the filter works at 192 kHz; go back to normal
            return a;
        }

        public static bool NeedsFfmpeg(Hash o)
        {
            string mode = o.S("Mode");
            return mode == "thumb" ? o.S("ThumbFormat") != "original" : mode == "subs" ? o.S("SubFormat") != "original" : true;
        }

        // Windows still limits a path to 260 characters for many programs: shorten the title part when the folder is deep
        public static string FitTemplate(string template, string folder)
        {
            return Regex.Replace(template, @"%\((title|fulltitle)\)(?:\.(\d+)B|s)", m =>
            {
                // the temp folder's name and yt-dlp's longest ending (".f137.mp4.part-Frag12345.part") have to fit as well
                int room = 259 - (folder ?? "").Length - 27 - 30 - (template.Length - m.Length);
                int want = m.Groups[2].Success ? (int)U.ToNum(m.Groups[2].Value, 150) : 200;
                return "%(" + m.Groups[1].Value + ")." + Math.Max(24, Math.Min(want, room)) + (m.Groups[2].Success ? "B" : "s");
            });
        }

        // yt-dlp fills in %NAME% and $NAME in folders, except between apostrophes: a playlist called "A$$AP" would land in "A$AP"
        internal static string PathArg(string p)
        {
            StringBuilder b = new StringBuilder();
            for (int i = 0; i < p.Length; i++)
            {
                char c = p[i];
                if (c == '\'') { int e = p.IndexOf('\'', i + 1); if (e < 0) e = p.Length - 1; b.Append(p, i, e - i + 1); i = e; continue; }
                if (c == '%' || c == '$') b.Append(c);
                b.Append(c);
            }
            return b.ToString();
        }

        public static List<string> Build(DlJob j, string metaFile, string doneFile)
        {
            Hash o = j.Options, d = Conf.S.H("Download"), n = Conf.S.H("Network"), perf = Conf.S.H("Performance");
            string mode = o.S("Mode");
            List<string> a = YtInfo.BaseArgs();
            a.AddRange(new[] { "--newline", "--progress", "--no-playlist", "--progress-template", ProgressTemplate, "--progress-template", PpTemplate,
                               "--print-to-file", MetaTemplate, metaFile.Replace("%", "%%"), "--print-to-file", "after_move:%(filepath)j", doneFile.Replace("%", "%%") });
            // Never straight into the user's folder: yt-dlp takes a file of the same name there for its own. Saving the sound of a video that is
            // already there as Clip.mp4 would make the MP3 from it and then delete it, and a second song called "Home" would be tagged into the first.
            a.Add("-P"); a.Add(PathArg(j.OutDir ?? j.Folder));
            if (j.TempDir != null) { a.Add("-P"); a.Add("temp:" + PathArg(j.TempDir)); }
            a.Add("-o"); a.Add(FitTemplate(string.IsNullOrWhiteSpace(j.Template) ? Conf.Template : j.Template, j.Folder));
            if (Tools.HasFfmpeg) { a.Add("--ffmpeg-location"); a.Add(Tools.FfmpegDir); }
            if (d.B("NoMtime")) a.Add("--no-mtime");
            if (d.B("Restrict")) a.Add("--restrict-filenames");
            if (d.B("Archive") && d.S("ArchiveFile").Length > 0) { a.Add("--download-archive"); a.Add(d.S("ArchiveFile")); }
            int retries = n.I("Retries", 10); a.Add("-R"); a.Add(retries.ToString()); a.Add("--fragment-retries"); a.Add(retries.ToString());
            int frags = n.I("Fragments", 4); if (frags > 1) { a.Add("-N"); a.Add(Math.Min(frags, 32).ToString()); }
            string rate = QuietHours.RateFor(j.IgnoreQuiet); if (rate.Length > 0) { a.Add("-r"); a.Add(rate); }
            a.AddRange(YtInfo.NetArgs(j.LoginFile));
            int thr = perf.I("FfThreads"); if (thr > 0) { a.Add("--postprocessor-args"); a.Add("ffmpeg:-threads " + thr); }
            if (d.B("VerboseLog")) a.Add("--verbose");
            a.AddRange(Selection(o));

            string cont = o.S("Container");
            bool video = mode == "video" || mode == "videoonly";
            if (mode == "audio")
            {
                a.Add("-x");
                string af = o.S("AudioFormat");
                if (af != "best" && af.Length > 0) { a.Add("--audio-format"); a.Add(af); }
                string aq = o.S("AudioQuality");
                List<string> loud = Loudness(o);
                bool vbr = aq == "best" || aq.Length == 0;
                a.Add("--audio-quality"); a.Add(!vbr ? aq + "K" : loud != null && loud[2] == "-b:a" ? loud[3].ToUpperInvariant() : "0");
                if (loud != null) { a.Add("--postprocessor-args"); a.Add("ExtractAudio+ffmpeg_o:" + (thr > 0 ? "-threads " + thr + " " : "") + string.Join(" ", loud)); }
                if (o.B("EmbedThumb") && af != "wav") a.Add("--embed-thumbnail");
            }
            else if (mode == "thumb")
            {
                a.Add("--skip-download"); a.Add("--write-thumbnail");
                if (o.S("ThumbFormat") != "original") { a.Add("--convert-thumbnails"); a.Add(o.S("ThumbFormat")); }
            }
            else if (mode == "subs")
            {
                a.Add("--skip-download"); a.Add("--write-subs");
                if (o.B("AutoSubs")) a.Add("--write-auto-subs");
                a.Add("--sub-langs"); a.Add(o.S("SubLangs").Length > 0 ? o.S("SubLangs") : "en.*");
                if (o.S("SubFormat") != "original") { a.Add("--convert-subs"); a.Add(o.S("SubFormat")); }
            }
            if (video)
            {
                if (o.B("EmbedThumb") && cont != "webm")
                {
                    a.Add("--embed-thumbnail");
                    // these containers can't hold a cover picture, and yt-dlp would call the whole download failed
                    if (cont == "auto" || cont.Length == 0) { a.Add("--remux-video"); a.Add("webm>mkv/avi>mkv/flv>mkv/3gp>mkv"); }
                }
                bool embed = o.B("EmbedSubs") && mode == "video", write = o.B("WriteSubs");
                if (embed || write)
                {
                    a.Add("--write-subs");
                    if (o.B("AutoSubs")) a.Add("--write-auto-subs");
                    a.Add("--sub-langs"); a.Add(o.S("SubLangs").Length > 0 ? o.S("SubLangs") : "en.*");
                    if (embed) { a.Add("--embed-subs"); if (!write) { a.Add("--compat-options"); a.Add("no-keep-subs"); } }
                    if (write && o.S("SubFormat") != "original") { a.Add("--convert-subs"); a.Add(o.S("SubFormat")); }
                }
            }
            if (video || mode == "audio")
            {
                if (o.B("EmbedMeta")) a.Add("--embed-metadata");
                if (o.B("EmbedChapters")) a.Add("--embed-chapters");
                // SponsorBlock only applies when it's switched on in Settings › Downloads
                string sb = d.B("SponsorBlockUi") ? o.S("SponsorBlock") : "off", cats = d.S("SponsorCats").Trim().Length > 0 ? d.S("SponsorCats").Trim() : "sponsor";
                if (sb == "mark") { a.Add("--sponsorblock-mark"); a.Add(cats); }
                else if (sb == "remove") { a.Add("--sponsorblock-remove"); a.Add(cats); }
                string s0 = o.S("SectionStart").Trim(), s1 = o.S("SectionEnd").Trim();
                if (s0.Length > 0 || s1.Length > 0)
                {
                    a.Add("--download-sections"); a.Add("*" + (s0.Length > 0 ? s0 : "0") + "-" + (s1.Length > 0 ? s1 : "inf"));
                }
                bool split = o.B("SplitChapters") && Tools.HasFfmpeg;
                if (split)
                {
                    // the whole file is kept; the chapters go into a folder named after the video
                    a.Add("--split-chapters");
                    a.Add("-o"); a.Add("chapter:%(title).80B/%(section_number)02d - %(section_title).80B.%(ext)s");
                }
                if (o.B("KeyframeCuts") && (split || s0.Length > 0 || s1.Length > 0)) a.Add("--force-keyframes-at-cuts");
                if (o.B("WriteDescription")) a.Add("--write-description");
                if (o.B("WriteInfoJson")) a.Add("--write-info-json");
                if (o.B("LiveFromStart")) a.Add("--live-from-start");
            }
            List<string> extra = U.SplitArgs(Conf.S.H("Advanced").S("ExtraYtdlp")).ToList();
            // pictures and subtitles that are only there to be embedded: what yt-dlp leaves of them goes with the temp folder
            if (j.TempDir != null && a.Contains("--embed-thumbnail") && !extra.Any(x => x.StartsWith("--write-", StringComparison.Ordinal) && x.EndsWith("thumbnail", StringComparison.Ordinal))) { a.Add("-P"); a.Add("thumbnail:" + PathArg(j.TempDir)); }
            if (j.TempDir != null && a.Contains("no-keep-subs")) { a.Add("-P"); a.Add("subtitle:" + PathArg(j.TempDir)); }
            a.AddRange(extra);
            a.Add("--"); a.Add(j.Url);
            return a;
        }
    }

    // ---------------------------------------------------------------------------------------------
    //  Quiet hours: downloads run at full speed between two times of day; outside them they wait, or run slower
    // ---------------------------------------------------------------------------------------------
    public static class QuietHours
    {
        internal static Func<DateTime> Clock = () => DateTime.Now;

        // "01:00", "1:00", "1.30", "7", "11 pm"
        public static bool Parse(string s, out TimeSpan t)
        {
            t = TimeSpan.Zero;
            Match m = Regex.Match(s ?? "", @"^\s*(\d{1,2})(?:[:.](\d{2}))?\s*(am|pm)?\s*$", RegexOptions.IgnoreCase);
            if (!m.Success) return false;
            int h = int.Parse(m.Groups[1].Value), min = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
            string ap = m.Groups[3].Value.ToLowerInvariant();
            if (ap.Length > 0) { if (h < 1 || h > 12) return false; h = h % 12 + (ap == "pm" ? 12 : 0); }
            if (h == 24 && min == 0) h = 0;
            if (h > 23 || min > 59) return false;
            t = new TimeSpan(h, min, 0);
            return true;
        }

        // is "now" inside the window? 23:00 to 07:00 crosses midnight; equal times mean the whole day.
        // Times that can't be read count as inside: a typo must never leave the queue waiting for good.
        public static bool Inside(DateTime now, string from, string to)
        {
            TimeSpan a, b, n = now.TimeOfDay;
            if (!Parse(from, out a) || !Parse(to, out b) || a == b) return true;
            return a < b ? n >= a && n < b : n >= a || n < b;
        }

        public static bool Restricted { get { Hash d = Conf.S.H("Download"); return d.B("QuietOn") && !Inside(Clock(), d.S("QuietFrom"), d.S("QuietTo")); } }
        // the speed allowed outside the window, or null = wait
        public static string Limit { get { double b; return Rate(Conf.S.H("Download").S("QuietLimit"), out b); } }

        // downloads run slower than usual now
        public static bool Slows { get { return Restricted && RateFor(false) != RateFor(true); } }

        // why nothing starts now, or null
        public static string Hold { get { if (!Restricted || Limit != null) return null; TimeSpan t; Parse(Conf.S.H("Download").S("QuietFrom"), out t); return "Waiting for quiet hours (" + t.ToString(@"hh\:mm") + ")"; } }

        // "500K", "2 MB/s", "1,5M" → what yt-dlp takes ("500K", "2M", "1.5M") and the bytes per second; null = no limit or not a speed
        public static string Rate(string s, out double bytes)
        {
            bytes = 0;
            Match m = Regex.Match(s ?? "", @"^\s*(\d+(?:[.,]\d+)?)\s*([kmg]?)(?:i?b)?(?:/s|ps)?\s*$", RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            string u = m.Groups[2].Value.ToUpperInvariant();
            double v = U.ToNum(m.Groups[1].Value, 0);
            bytes = v * (u == "K" ? 1024.0 : u == "M" ? 1048576.0 : u == "G" ? 1073741824.0 : 1);
            return v <= 0 ? null : U.F(v, "0.###") + u;
        }

        // the -r value for a download that starts now ("" = none): the limit in Settings › Network, and outside the window the lower of the two
        public static string RateFor(bool ignoreQuiet)
        {
            double net, quiet;
            string raw = Conf.S.H("Network").S("RateLimit").Trim(), a = Rate(raw, out net) ?? (raw == "0" ? "" : raw);   // something else goes to yt-dlp as typed, which explains what's wrong
            if (ignoreQuiet || !Restricted) return a;
            string b = Rate(Conf.S.H("Download").S("QuietLimit"), out quiet);
            return b == null || net > 0 && net <= quiet ? a : b;
        }
    }

    // ---------------------------------------------------------------------------------------------
    //  Download queue. The list shows the newest first; downloads start in the order they were added (DlJob.Order).
    // ---------------------------------------------------------------------------------------------
    public static class Downloads
    {
        public static readonly ObservableCollection<DlJob> Jobs = new ObservableCollection<DlJob>();
        public static event Action Changed;                 // anything that affects the summary (counts, speed)
        public static event Action<DlJob> Finished;         // a job ended (done/failed/cancelled/skipped)
        static bool _paused, _closing, _pumping, _pumpAgain, _toolsHooked, _offline;
        static int _batch, _batchPos, _cleaning, _saveNo, _saved;
        static long _nextOrder = 1;
        static DlJob _next;
        static DispatcherTimer _ticker, _save, _watch;
        static readonly object SaveLock = new object();
        static readonly HashSet<string> Low = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // drives that ran low; they need a little extra before the queue goes on
        static readonly Regex FormatsRx = new Regex(@"^\[info\] [^:]+: Downloading (\d+) format\(s\): (\S+)");

        // replaced by the tests
        internal static Func<string, DriveType> DriveKind = root => new DriveInfo(root).DriveType;
        internal static Func<string, long> FreeSpace = Native.FreeSpace;
        internal static Func<bool> OnBattery = Native.OnBattery;
        internal static Func<bool> NetworkUp = System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable;

        public static bool QueuePaused { get { return _paused; } }
        // null, or why waiting downloads don't start (quiet hours, low disk space, missing yt-dlp …)
        public static string HoldReason { get; private set; }
        // the last Add returned a download that was already in the queue
        public static bool LastAddWasDuplicate { get; private set; }

        public static string StatusLabel(string st, string err)
        {
            switch (st)
            {
                case "queued": return "Queued";
                case "running": return "Starting…";
                case "paused": return "Paused";
                case "done": return "Done";
                case "failed": return "Failed";
                case "cancelled": return "Cancelled";
                case "skipped": return "Skipped";
            }
            return st;
        }

        public static void Init()
        {
            _closing = false;
            if (_ticker != null) _ticker.Stop();
            _ticker = new DispatcherTimer(DispatcherPriority.Background);
            _ticker.Tick += (s, e) => Tick();
            UpdateTickerInterval();
            if (!_toolsHooked) { _toolsHooked = true; Tools.Changed += () => { if (Jobs.Any(j => j.Status == "queued")) Pump(); }; }   // yt-dlp was just installed
            Load();
            SweepLater();
        }

        public static void UpdateTickerInterval()
        {
            int fps = Math.Max(1, Math.Min(20, Conf.S.H("Performance").I("UiFps", 4)));
            if (_ticker != null) _ticker.Interval = TimeSpan.FromMilliseconds(1000.0 / fps);
        }

        static void Tick()
        {
            bool any = false;
            foreach (DlJob j in Jobs)
            {
                if (j.Status != "running") continue;
                any = true;
                lock (j.Sync)
                {
                    if (!j.Dirty) continue;
                    j.Dirty = false;
                    if (j.NStatus != null && j.StopReason == null) j.StatusText = j.NStatus;
                    j.Progress = j.NProgress; j.SpeedVal = j.NSpeedVal; j.Indeterminate = j.NIndet; j.Info = j.NInfo; j.SpeedText = j.NSpeed; j.EtaText = j.NEta; j.SizeText = j.NSize;
                    TakeMeta(j);
                }
            }
            RaiseChanged();
            if (!any) _ticker.Stop();
        }

        // title, channel and thumbnail the worker found (call with j.Sync held)
        static void TakeMeta(DlJob j)
        {
            if (j.NTitle != null) { j.Title = j.NTitle; j.NTitle = null; }
            if (j.NChannel != null) { j.Channel = j.NChannel; j.NChannel = null; }
            if (j.NThumb != null) { if (string.IsNullOrEmpty(j.ThumbUrl)) { j.ThumbUrl = j.NThumb; j.LoadThumb(); } j.NThumb = null; }
        }

        static void RaiseChanged() { if (_batch > 0) return; Action a = Changed; if (a != null) a(); }

        public static int Count(string status) { return Jobs.Count(j => j.Status == status); }

        public static string Summary(out double progress)
        {
            List<DlJob> run = Jobs.Where(j => j.Status == "running").ToList();
            int q = Count("queued");
            progress = run.Count == 0 ? -1 : run.Average(j => j.Progress);
            if (run.Count == 0) return q == 0 ? "" : _paused ? q + " waiting (queue paused)" : HoldReason != null ? q + " waiting" : q + " queued";
            string s = run.Count == 1 ? "Downloading 1" : "Downloading " + run.Count;
            if (q > 0) s += " · " + q + (HoldReason != null ? " waiting" : " queued");
            return s;
        }

        // ---------------------------------------------------------------- adding
        // Adding many at once: the group goes to the top in its own order (item 1 above item 2), and saving, counting and starting
        // happen once at the end. Always call EndBatch (try/finally).
        public static void BeginBatch() { if (_batch++ == 0) _batchPos = 0; }
        public static void EndBatch()
        {
            if (_batch == 0 || --_batch > 0) return;
            SaveSoon(); Pump();
        }

        public static DlJob Add(string url, Hash options, string presetName, MediaInfo info, string folder, string template, bool start)
        {
            LastAddWasDuplicate = false;
            url = (url ?? "").Trim();
            if (url.Length == 0) return null;
            string home = Conf.S.H("Download").S("Folder").Trim();
            if (home.Length == 0) home = AppPaths.DefaultDownloads();
            folder = SiteFolder(string.IsNullOrWhiteSpace(folder) ? home : folder.Trim(), home, url);
            DlJob j = new DlJob { Url = url, Options = options.Copy(), PresetName = presetName, Folder = folder, Template = template };
            if (Conf.S.H("Download").B("SkipDuplicates"))
            {
                string sig = null;
                foreach (DlJob x in Jobs)
                {
                    if (x.Status != "queued" && x.Status != "running" && x.Status != "paused") continue;
                    if (x.Url != url && (j.Key.Length == 0 || x.Key != j.Key) || !string.Equals(x.Folder, folder, StringComparison.OrdinalIgnoreCase)) continue;
                    if (Json.Write(x.Options) != (sig ?? (sig = Json.Write(options)))) continue;
                    LastAddWasDuplicate = true;
                    if (start && x.Status == "paused") { x.Status = "queued"; x.StatusText = "Queued"; x.Info = ""; SaveSoon(); if (_batch == 0) Pump(); }
                    return x;
                }
            }
            j.VideoId = ThumbCache.YoutubeId(url);
            if (info != null && info.UsedLogin) j.LoginRetry = true;
            if (info != null && !info.IsPlaylist)
            {
                j.Title = info.Title; j.Channel = info.Channel; j.Duration = info.Duration; if (!string.IsNullOrEmpty(info.Id) && info.Extractor == "Youtube") j.VideoId = info.Id;
                j.ThumbUrl = info.Thumbnail;
            }
            if (!start) { j.Status = "paused"; j.StatusText = "Waiting"; j.Info = "Press ▶ to start"; }
            j.Order = _nextOrder++;
            Jobs.Insert(_batch > 0 ? Math.Min(_batchPos++, Jobs.Count) : 0, j);
            if (_batch > 0) return j;
            SaveSoon(); Pump();
            return j;
        }

        // Settings › Downloads › a folder per site: <save folder>\YouTube\<playlist>. Folders outside the save folder are left alone.
        internal static string SiteFolder(string folder, string home, string url)
        {
            if (!Conf.S.H("Download").B("SiteFolders")) return folder;
            string root = home.TrimEnd('\\', '/'), f = folder.TrimEnd('\\', '/');
            bool same = string.Equals(f, root, StringComparison.OrdinalIgnoreCase);
            if (!same && !f.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) return folder;
            string rest = same ? "" : f.Substring(root.Length + 1), site = Sites.FolderName(url);
            if (string.Equals(rest, site, StringComparison.OrdinalIgnoreCase) || rest.StartsWith(site + "\\", StringComparison.OrdinalIgnoreCase)) return folder;   // "download again" passes the final folder
            return Path.Combine(root + "\\", site, rest);
        }

        // ---------------------------------------------------------------- scheduling
        // starts what may start; safe to call from anywhere on the UI thread, also while it is already running
        public static void Pump()
        {
            if (_closing || _batch > 0) return;
            if (_pumping) { _pumpAgain = true; return; }
            _pumping = true;
            try { do { _pumpAgain = false; PumpOnce(); } while (_pumpAgain); }
            finally { _pumping = false; }
            UpdateWatch();
            RaiseChanged();
        }

        internal static bool TestNoStart;       // the demo queue for pictures: nothing really starts

        static void PumpOnce()
        {
            string hold = null;
            List<DlJob> waiting = Jobs.Where(j => j.Status == "queued").OrderBy(j => j.Order).ThenBy(j => j.Added).ToList();
            if (waiting.Count > 0 && !_paused && !TestNoStart)
            {
                string all = !Tools.HasYtDlp ? Tools.MissingYtDlp : OnBatteryHold ? "Waiting until the PC is plugged in (Settings › Performance)" : OfflineHold(), quiet = QuietHours.Hold;
                int max = Math.Max(1, Math.Min(16, Conf.S.H("Download").I("Concurrent", 2))), running = Count("running");
                Dictionary<string, string> drives = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (DlJob j in waiting)
                {
                    string why = all ?? (j.IgnoreQuiet ? null : quiet) ?? (!Tools.HasFfmpeg && DlArgs.NeedsFfmpeg(j.Options) ? "FFmpeg is missing. Install it in Settings › Updates & tools." : null) ?? DriveHold(j.Folder, drives)
                              ?? (j.NotBefore > DateTime.UtcNow ? j.WaitWhy : null);
                    if (why != null)
                    {
                        if (hold == null) hold = why;
                        if (!j.Held || j.Info != why) { j.Held = true; j.StatusText = "Waiting"; j.Info = why; }
                        continue;
                    }
                    if (j.Held) { j.Held = false; j.StatusText = "Queued"; j.Info = ""; }
                    if (running >= max || j.NotBefore > DateTime.UtcNow) continue;
                    Start(j);
                    if (j.Status == "running") running++;
                }
            }
            HoldReason = hold;
        }

        static bool OnBatteryHold { get { return Conf.S.H("Performance").B("PauseOnBattery") && OnBattery(); } }

        static string OfflineHold()
        {
            if (!_offline) return null;
            if (NetworkUp()) { _offline = false; return null; }
            return "No internet connection. Downloads go on when it's back.";
        }

        // null, or why nothing can be saved in this folder now. Network folders are checked by the worker thread instead (they can take seconds to answer).
        static string DriveHold(string folder, Dictionary<string, string> seen)
        {
            string root = null, why = null;
            try { root = Path.GetPathRoot(folder); } catch { }
            if (string.IsNullOrEmpty(root) || root.Length > 3 || root[0] == '\\') return null;
            if (seen != null && seen.TryGetValue(root, out why)) return why;
            try
            {
                DriveType t = DriveKind(root);
                if (t != DriveType.Network) why = SpaceHold(root, t == DriveType.NoRootDirectory ? -1 : FreeSpace(root));
            }
            catch { }
            if (seen != null) seen[root] = why;
            return why;
        }

        static string SpaceHold(string root, long free)
        {
            string name = root.TrimEnd('\\');
            if (free < 0) return "The drive " + name + " isn't connected. Downloads go on when it's back.";
            double limit = Math.Max(0, Conf.S.H("Download").D("MinFreeGB")), gb = free / 1073741824.0;
            lock (Low)
            {
                double need = Low.Contains(root) ? Math.Max(limit, 0.25) + 0.25 : limit;
                if (gb >= need) { Low.Remove(root); return null; }
                Low.Add(root);
            }
            return "Low disk space on " + name + " (" + U.FormatBytes(free) + " free" + (limit > 0 ? ", the limit is " + U.F(limit) + " GB in Settings › Downloads)" : ")");
        }

        // Looks again every 30 seconds, only while something waits for a condition or a running download could meet one. Stopped otherwise.
        static void UpdateWatch()
        {
            bool running = Jobs.Any(j => j.Status == "running");
            Hash d = Conf.S.H("Download");
            bool need = !_closing && (HoldReason != null && !_paused || running && (d.B("QuietOn") || d.D("MinFreeGB") > 0 || Conf.S.H("Performance").B("PauseOnBattery")));
            if (!need) { if (_watch != null) _watch.Stop(); return; }
            if (_watch == null) { _watch = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) }; _watch.Tick += (s, e) => Recheck(); }
            if (!_watch.IsEnabled) _watch.Start();
        }

        // Checks battery, disk space and quiet hours again (timer; also call it when the power source changes).
        // Quiet hours and downloads that already run:
        //  - with a limit set, they restart at the new speed when the window opens or closes and go on from their partial file;
        //  - without one, they are allowed to finish when the window closes: only new downloads wait. Stopping halfway would throw away work on sites that can't resume.
        // Live streams are never interrupted, because a stopped recording can't be continued.
        public static void Recheck()
        {
            bool battery = OnBatteryHold, slow = QuietHours.Slows, closed = QuietHours.Hold != null;
            Dictionary<string, string> drives = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (DlJob j in Jobs.Where(x => x.Status == "running" && x.StopReason == null).ToList())
            {
                if (battery) { StopJob(j, "hold", "Waiting…"); continue; }
                if (j.IsLive) continue;
                if (DriveHold(j.Folder, drives) != null) { StopJob(j, "hold", "Waiting…"); continue; }
                bool wantSlow = slow && !j.IgnoreQuiet, loading;
                lock (j.Sync) loading = j.NStatus == "Downloading" && !j.NIndet && j.NProgress < 98;
                if (j.SlowRun != wantSlow && loading && !(closed && !j.IgnoreQuiet)) StopJob(j, "speed", "Changing speed…");
            }
            Pump();
        }

        static void StopJob(DlJob j, string reason, string text)
        {
            j.StopReason = reason; j.StatusText = text;
            lock (j.Sync) { ChildProc p = j.Proc; if (p != null) p.Kill(); }
        }

        static void Enqueue(DlJob j) { j.Status = "queued"; j.StatusText = "Queued"; j.Info = ""; j.Error = ""; j.AutoRetries = 0; j.NotBefore = DateTime.MinValue; j.Held = false; }

        public static void SetPaused(bool p)
        {
            _paused = p;
            if (p) { foreach (DlJob j in Jobs.Where(x => x.Status == "running").ToList()) Pause(j); }
            else { foreach (DlJob j in Jobs.Where(x => x.Status == "paused").ToList()) Enqueue(j); }
            SaveSoon(); Pump();
        }

        public static void Pause(DlJob j)
        {
            if (j.Status == "queued") { j.Status = "paused"; j.StatusText = "Paused"; j.Info = ""; j.Held = false; SaveSoon(); Pump(); return; }
            if (j.Status == "running") StopJob(j, "pause", "Pausing…");
        }

        public static void Resume(DlJob j)
        {
            if (j.Status != "paused") return;
            Enqueue(j);
            _paused = false;
            SaveSoon(); Pump();
        }

        // first in line, before everything else that waits (a paused or failed download is queued again)
        public static void StartNext(DlJob j)
        {
            if (j.CanRetry) Retry(j, false);
            else if (j.Status == "paused") Enqueue(j);
            if (j.Status != "queued") return;
            foreach (DlJob x in Jobs) if (x != j && x.Status == "queued" && x.Order <= j.Order) j.Order = x.Order - 1;
            if (_next != null && _next != j && _next.Status == "queued" && _next.StatusText == "Next") _next.StatusText = "Queued";
            _next = j;
            if (!j.Held) j.StatusText = "Next";
            SaveSoon(); Pump();
        }

        // the same, and quiet hours don't apply to this download
        public static void StartNow(DlJob j) { j.IgnoreQuiet = true; _paused = false; StartNext(j); }

        public static void Cancel(DlJob j)
        {
            if (j.Status == "running") { StopJob(j, "cancel", "Cancelling…"); return; }
            if (j.Status == "queued" || j.Status == "paused")
            {
                if (Conf.S.H("Download").B("DeletePartial")) CleanLater(j);
                j.Status = "cancelled"; j.StatusText = "Cancelled"; j.Info = ""; j.Held = false; SaveSoon(); Pump();
            }
        }

        public static void Retry(DlJob j) { Retry(j, true); }

        static void Retry(DlJob j, bool pump)
        {
            if (!j.CanRetry && j.Status != "done") return;
            // "download again" on a finished download means a fresh copy, not "it's already there"
            j.Redo = j.Status == "done" && File.Exists(j.OutputFile); j.Replace = j.Redo ? j.OutputFile : null;
            Enqueue(j); j.Progress = 0; j.OutputFile = "";
            if (pump) { SaveSoon(); Pump(); }
        }

        public static void Remove(DlJob j)
        {
            if (j.Status == "running") StopJob(j, "remove", "Cancelling…");
            else if (j.Status != "done") CleanLater(j);
            Jobs.Remove(j); SaveSoon(); Pump();
        }

        public static void ClearFinished()
        {
            foreach (DlJob j in Jobs.Where(x => x.Status == "done" || x.Status == "cancelled" || x.Status == "skipped").ToList())
            {
                if (j.Status == "cancelled") CleanLater(j);   // partial files kept by "Delete partial files" being off
                Jobs.Remove(j);
            }
            SaveSoon(); RaiseChanged();
        }

        // swaps the row with its neighbour, and their turns with it
        public static void Move(DlJob j, int delta)
        {
            int i = Jobs.IndexOf(j), k = i + delta;
            if (i < 0 || k < 0 || k >= Jobs.Count) return;
            long o = Jobs[k].Order; Jobs[k].Order = j.Order; j.Order = o;
            Jobs.Move(i, k); SaveSoon();
        }

        // stops every running job, leaving it resumable (used on exit)
        public static void StopAllForExit()
        {
            _closing = true;
            if (_watch != null) _watch.Stop();
            List<DlJob> run = Jobs.Where(x => x.Status == "running").ToList();
            foreach (DlJob j in run) StopJob(j, "pause", "Paused");
            Save();   // they are saved as unfinished; Status stays "running" so a second save says the same
            // give the workers a moment to let go of their files, so no login file or half-deleted folder stays behind
            DateTime until = DateTime.UtcNow.AddSeconds(2);
            foreach (DlJob j in run) { Thread w = j.Worker; if (w != null) w.Join(Math.Max(0, (int)(until - DateTime.UtcNow).TotalMilliseconds)); }
            while (Thread.VolatileRead(ref _cleaning) > 0 && DateTime.UtcNow < until) Thread.Sleep(30);
            BrowserLogin.Cleanup();
        }

        // ---------------------------------------------------------------- running
        static void Start(DlJob j)
        {
            j.Status = "running"; j.StatusText = "Starting…"; j.Error = ""; j.Info = "Contacting the site…"; j.Indeterminate = true; j.StopReason = null; j.Held = false; j.WaitWhy = null;
            j.SpeedText = ""; j.EtaText = "";
            lock (j.Sync) { j.Dirty = false; j.NIndet = true; j.NInfo = "Contacting the site…"; j.NProgress = j.Progress; j.NSpeed = ""; j.NEta = ""; j.NSize = ""; j.NSpeedVal = 0; j.NStatus = null; }
            try
            {
                string jobDir = Path.Combine(AppPaths.Temp, "jobs");
                string meta = Path.Combine(jobDir, j.Id + ".meta.txt"), done = Path.Combine(jobDir, j.Id + ".done.txt");
                string lm = BrowserLogin.Mode;
                BrowserLogin.Release(j.LoginFile); j.LoginFile = null;
                if (lm != "never" && (lm == "always" || j.LoginRetry) && BrowserLogin.Has(j.Url)) j.LoginFile = BrowserLogin.WriteFile(j.Url);
                j.SlowRun = !j.IgnoreQuiet && QuietHours.Slows;
                List<string> args = DlArgs.Build(j, meta, done);
                bool overwrite = Conf.S.H("Download").B("Overwrite") || j.Redo;
                j.LogFile = Path.Combine(AppPaths.Logs, "download-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + j.Id.Substring(0, Math.Min(6, j.Id.Length)) + ".log");
                if (_ticker != null && !_ticker.IsEnabled) _ticker.Start();
                j.Worker = new Thread(() =>
                {
                    try { Run(j, args, meta, done, overwrite); }
                    catch (Exception ex)
                    {
                        Log.Write("Download worker: " + ex, "error");
                        BrowserLogin.Release(j.LoginFile); j.LoginFile = null;
                        string msg = ex.Message; UiThread.Post(() => Finish(j, "failed", msg, null));
                    }
                }) { IsBackground = true, Name = "download-" + j.Id };
                j.Worker.Start();
                SaveSoon();
            }
            catch (Exception ex) { Log.Write("Download start: " + ex, "error"); BrowserLogin.Release(j.LoginFile); j.LoginFile = null; Finish(j, "failed", ex.Message, null); }
        }

        class RunState
        {
            public int Streams = 1, StreamNo; public string CurKey; public double DoneBytes, CurTotal, CurDl;
            public string LastError; public bool Skipped, MetaRead, NotConverted, NoChapters, NoJs;
            public bool Fresh;               // a new copy is wanted, whatever is there
            public string Id = "", Format = "", Height = "", Stem;   // Stem: the name in the user's folder, without its ending
            public string Had;               // the same download, finished earlier and still there
        }

        // null when everything is ready, otherwise the reason; wait = the queue should hold on rather than give up
        static string Prepare(DlJob j, string jobDir, out bool wait)
        {
            wait = false;
            Task t = j.Cleaning; if (t != null) { try { t.Wait(10000); } catch { } j.Cleaning = null; }
            string root = null; try { root = Path.GetPathRoot(j.Folder); } catch { }
            bool net = !string.IsNullOrEmpty(root) && (root[0] == '\\' || root.Length <= 3 && SafeKind(root) == DriveType.Network);
            if (net)
            {
                if (!Directory.Exists(root)) { wait = true; return "The network folder " + root.TrimEnd('\\') + " can't be reached. Downloads go on when it's back."; }
                long free = FreeSpace(j.Folder);
                string low = free < 0 ? null : SpaceHold(root, free);
                if (low != null) { wait = true; return low; }
            }
            try { Directory.CreateDirectory(j.Folder); }
            catch (Exception ex) { return "The folder “" + j.Folder + "” can't be created: " + ex.Message.Trim() + " Pick another folder on the Download page."; }
            try { DirectoryInfo td = Directory.CreateDirectory(j.TempDir); td.Attributes |= FileAttributes.Hidden; }
            catch (Exception ex) { return "SOURDOH can't write to “" + j.Folder + "”: " + ex.Message.Trim(); }
            Directory.CreateDirectory(jobDir);
            return null;
        }

        static DriveType SafeKind(string root) { try { return DriveKind(root); } catch { return DriveType.Unknown; } }

        static void Run(DlJob j, List<string> args, string metaFile, string doneFile, bool overwrite)
        {
            RunState st = new RunState { Fresh = overwrite };
            bool wait;
            string problem = Prepare(j, Path.GetDirectoryName(metaFile), out wait);
            if (problem != null)
            {
                BrowserLogin.Release(j.LoginFile); j.LoginFile = null;
                UiThread.Post(() =>
                {
                    if (j.StopReason != null) { Stopped(j, j.StopReason); return; }
                    if (!wait) { Finish(j, "failed", problem, null); return; }
                    j.WaitWhy = problem; Again(j, "Waiting", problem, 60);
                });
                return;
            }
            U.TryDelete(metaFile); U.TryDelete(doneFile);
            StreamWriter log = null;
            try { log = new StreamWriter(j.LogFile, false, new UTF8Encoding(false)); log.WriteLine("yt-dlp " + U.ArgString(args)); log.WriteLine(); } catch { log = null; }
            int exit = -1; string startErr = null;
            try
            {
                using (ChildProc p = ChildProc.Start(Tools.YtDlp, args, j.Folder, Limits.From(Conf.S.H("Performance"), "Dl"), Tools.ChildEnv(), line => OnLine(j, st, line, log, metaFile), null))
                {
                    lock (j.Sync) { j.Proc = p; if (j.StopReason != null || st.Had != null) p.Kill(); }
                    p.WaitForExit(-1);
                    p.WaitForOutput(8000);
                    exit = p.ExitCode;
                    lock (j.Sync) j.Proc = null;
                }
            }
            catch (Exception ex) { startErr = ex.Message; }
            BrowserLogin.Release(j.LoginFile); j.LoginFile = null;
            if (!st.MetaRead) ReadMeta(j, st, metaFile);
            string final = null;
            try
            {
                if (File.Exists(doneFile))
                {
                    foreach (string l in File.ReadAllLines(doneFile, Encoding.UTF8))
                    {
                        if (l.Trim().Length == 0) continue;
                        try { object v = Json.Parse(l); if (v is string) final = (string)v; } catch { final = l.Trim().Trim('"'); }
                    }
                }
            }
            catch { }
            string mode = j.Options.S("Mode"), note = null;
            bool side = mode == "thumb" || mode == "subs";
            string stuck = null;
            if (st.Had != null) { final = st.Had; exit = 0; startErr = null; }
            else if (startErr == null && (exit == 0 || final != null && File.Exists(final)))
            {
                if (exit == 0 && st.NotConverted && final != null && DlArgs.Loudness(j.Options) != null) note = EvenOut(j, final, log);
                try
                {
                    final = Place(j, st, final, side, log);
                    if (Directory.Exists(j.OutDir) && Directory.GetFiles(j.OutDir, "*", SearchOption.AllDirectories).Length > 0) throw new IOException("some files are still in " + j.OutDir);   // never thrown away
                }
                catch (Exception ex) { stuck = "The finished file couldn't be moved to “" + j.Folder + "”: " + ex.Message.Trim(); WriteLog(log, ex.ToString()); }
            }
            if (log != null) { try { log.WriteLine(); log.WriteLine("exit code " + exit); log.Dispose(); } catch { } }
            U.TryDelete(metaFile); U.TryDelete(doneFile);
            string reason = j.StopReason;
            if (exit == 0 && stuck == null || reason == "remove") CleanTemp(j);
            else if (reason == "cancel" && Conf.S.H("Download").B("DeletePartial")) DeletePartials(j);
            UiThread.Post(() =>
            {
                lock (j.Sync) TakeMeta(j);
                reason = j.StopReason;   // it may have changed (pause, then cancel) while the process was ending
                if (reason == "remove") { CleanLater(j); return; }
                if (startErr != null || stuck != null) { Finish(j, "failed", startErr ?? stuck, null); return; }
                if (exit != 0 && reason != null) { Stopped(j, reason); return; }
                if (exit == 0)
                {
                    if (st.Skipped) { Finish(j, "skipped", null, null); return; }
                    if (mode == "subs" && final == null) { Finish(j, "failed", "This video has no subtitles in the languages you chose (" + (j.Options.S("SubLangs").Length > 0 ? j.Options.S("SubLangs") : "en.*") + ").", null); return; }
                    if (mode == "thumb" && final == null) { Finish(j, "failed", "The site has no thumbnail for this video.", null); return; }
                    if (note == null && st.NoJs) note = Tools.JsRuntimeMissing ? Tools.JsRuntimeHint : "YouTube held back some qualities. Update yt-dlp and the JavaScript runtime (Settings › Updates & tools).";
                    Finish(j, "done", null, final, note);
                    if (st.Had != null) j.Info = "Already there: " + Path.GetFileName(j.OutputFile);
                    else if (st.NoChapters && j.Options.B("SplitChapters")) j.Info = "No chapters to split  ·  " + j.Info;
                    return;
                }
                string err = st.LastError != null ? YtInfo.FriendlyError(st.LastError) : "yt-dlp stopped with exit code " + exit + ".";
                if (final != null && File.Exists(final)) { Finish(j, "done", null, final, "Finished with a warning: " + err.Split('\n')[0]); return; }
                if (!j.LoginRetry && BrowserLogin.Mode == "needed" && BrowserLogin.Has(j.Url) && BrowserLogin.IsAuthError(st.LastError))
                {
                    // the site wants a signed-in session and the extension sent one: try once more with it
                    j.LoginRetry = true;
                    Log.Write("Retrying with the browser login for " + BrowserLogin.SiteKey(j.Url) + ": " + st.LastError);
                    Again(j, "Signing in", "The site asked for a login — trying again with your browser's login…", 0);
                    return;
                }
                bool offline = YtInfo.IsNetworkError(st.LastError), full = YtInfo.IsDiskFull(st.LastError);
                if (offline && !NetworkUp()) { _offline = true; Again(j, "Waiting", "", 0); return; }
                if (full && j.AutoRetries < 2)
                {
                    // the rest of the queue would fail the same way: hold it until there is room again
                    j.AutoRetries++;
                    try { lock (Low) Low.Add(Path.GetPathRoot(j.Folder)); } catch { }
                    Again(j, "Waiting", err.Split('\n')[0], 5);
                    return;
                }
                if (Transient(st.LastError) && j.AutoRetries < 2)
                {
                    // YouTube sometimes refuses a stream URL (403) or the connection drops; a fresh extraction usually works,
                    // and the partial file in the job's temp folder is resumed
                    j.AutoRetries++;
                    Log.Write("Auto-retry " + j.AutoRetries + " for " + j.Url + ": " + st.LastError);
                    bool refused = st.LastError.Contains("403");
                    Again(j, "Retrying (" + j.AutoRetries + " of 2)", refused ? "The server refused the stream — trying again with fresh links…" : "The connection failed — trying again…", 1.5 * j.AutoRetries);
                    return;
                }
                Finish(j, "failed", err, null);
            });
        }

        // back into the queue, keeping its turn and its partial file; starts again after some seconds
        static void Again(DlJob j, string status, string info, double seconds)
        {
            lock (j.Sync) j.Proc = null;
            j.StopReason = null;
            j.Status = "queued"; j.StatusText = status; j.Info = info; j.SpeedText = ""; j.EtaText = ""; j.SpeedVal = 0; j.Indeterminate = false;
            j.NotBefore = seconds > 0 ? DateTime.UtcNow.AddSeconds(seconds - 0.05) : DateTime.MinValue;
            SaveSoon();
            if (seconds > 0)
            {
                DispatcherTimer delay = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
                delay.Tick += (s, e) => { delay.Stop(); Pump(); };
                delay.Start();
            }
            Pump();
        }

        // the process was stopped on purpose
        static void Stopped(DlJob j, string reason)
        {
            if (reason == "hold" || reason == "speed") Again(j, "Queued", "Will continue where it stopped", 0);
            else if (reason == "remove") CleanLater(j);
            else Finish(j, reason == "cancel" ? "cancelled" : "paused", null, null);
        }

        // what SOURDOH puts behind a name that is taken: " [id]", " (720p)", " (2)"
        static readonly Regex TagsRx = new Regex(@"^(?: \[[^\]]*\]| \([^)]*\))*$");
        static string NoEnd(string file) { return file.Substring(0, file.Length - Path.GetExtension(file).Length); }

        // the folder yt-dlp really finished in, from a path it told: it writes some names in its own way (slashes, a dot at the end)
        static string Within(DlJob j, string file)
        {
            string mark = "\\.sourdoh-tmp-" + j.Id + "\\out\\"; int i = file == null ? -1 : file.Replace('/', '\\').IndexOf(mark, StringComparison.OrdinalIgnoreCase);
            return i < 0 ? null : file.Substring(0, i + mark.Length - 1).Replace('/', '\\');
        }

        // the same video with the same options, saved under this name earlier and still there; or null
        static string Existing(DlJob j, string stem)
        {
            string what = Presets.Describe(j.Options), extra = Presets.Extras(j.Options);
            bool section = extra.StartsWith("section ", StringComparison.Ordinal);
            foreach (HistoryItem h in History.All)
            {
                if (string.IsNullOrEmpty(h.File) || h.Key != j.Key || !string.IsNullOrEmpty(h.What) && h.What != what || (h.Extra == null ? section : h.Extra != extra)) continue;   // up to 1.0.1 the extras weren't noted
                string s = NoEnd(h.File);
                if (j.Options.S("Mode") == "subs") s = Regex.Replace(s, @"\.[\w-]+$", "");   // the language
                if (s.StartsWith(stem, StringComparison.OrdinalIgnoreCase) && TagsRx.IsMatch(s.Substring(stem.Length)) && File.Exists(h.File)) return h.File;
            }
            return null;
        }

        static readonly object PlaceLock = new object();   // two downloads that end together must not pick the same name

        // Moves what yt-dlp finished to the user's folder and returns where the main file is now. A file that is already there stays, unless it is to be
        // replaced: the new one then gets a longer name, and subtitles and the like keep the name of their video.
        static string Place(DlJob j, RunState st, string final, bool side, StreamWriter log)
        {
            string from = Within(j, final) ?? j.OutDir;
            if (final != null) final = final.Replace('/', '\\');
            if (from == null || !Directory.Exists(from)) return final;
            bool inside = final != null && final.StartsWith(from + "\\", StringComparison.OrdinalIgnoreCase);   // extra arguments may have sent it elsewhere
            string result = inside ? null : final, tag = "", own = inside ? NoEnd(final) : null; bool over = Conf.S.H("Download").B("Overwrite");
            lock (PlaceLock)
            {
                foreach (string f in Directory.GetFiles(from, "*", SearchOption.AllDirectories).OrderBy(x => string.Equals(x, final, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(x => x, StringComparer.OrdinalIgnoreCase).ToList())
                {
                    bool main = inside && string.Equals(f, final, StringComparison.OrdinalIgnoreCase), mine = own != null && f.StartsWith(own + ".", StringComparison.OrdinalIgnoreCase);
                    string rel = f.Substring(from.Length + 1), end = mine ? f.Substring(own.Length) : Path.GetExtension(f);
                    if (side && !mine) { Match m = Regex.Match(Path.GetFileName(f), @"\.[\w-]+\.\w+$"); if (m.Success && j.Options.S("Mode") == "subs") end = m.Value; }
                    string stem = rel.Substring(0, rel.Length - end.Length), t = mine ? tag : "";
                    int cut = stem.IndexOf('\\');
                    if (!mine && !side && tag.Length > 0 && cut > 0) stem = stem.Substring(0, cut) + tag + stem.Substring(cut);   // the chapters of a video with a longer name
                    string b = Path.Combine(j.Folder, stem), to = b + t + end;
                    if (main && j.Replace != null && Path.GetExtension(j.Replace).Equals(end, StringComparison.OrdinalIgnoreCase) && j.Replace.StartsWith(b, StringComparison.OrdinalIgnoreCase) && TagsRx.IsMatch(NoEnd(j.Replace).Substring(Math.Min(b.Length, NoEnd(j.Replace).Length))))
                    { to = j.Replace; tag = NoEnd(to).Substring(b.Length); over = true; }
                    else if (side && j.Redo) over = true;
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    string old = null;
                    if (File.Exists(to) && !(over && (old = Away(j, to)) != null))
                    {
                        if (SameFile(f, to)) { U.TryDelete(f); if (main) { st.Had = to; result = to; } else if (side) { st.Had = to; result = to; } continue; }
                        if (main || side) { t = Tag(j, st, to); if (main) tag = t; }
                        to = b + t + end;
                        for (int n = 2; File.Exists(to); n++) { to = b + t + " (" + n + ")" + end; if (main) tag = t + " (" + n + ")"; }
                    }
                    WriteLog(log, "→ " + to);
                    try { Move(f, to); }
                    catch { if (old != null && !File.Exists(to)) { try { Move(old, to); } catch (Exception ex) { Log.Write("The file that was there is now " + old + ": " + ex.Message, "error"); } } throw; }
                    if (main || side && SideEnds.Contains(Path.GetExtension(to).ToLowerInvariant())) result = to;
                }
            }
            return result;
        }
        static readonly string[] SideEnds = { ".jpg", ".png", ".webp", ".jpeg", ".srt", ".vtt", ".ass", ".lrc", ".ttml", ".json3" };

        static void Move(string from, string to)
        {
            for (int i = 0; ; i++)
            {
                try { File.Move(from, to); return; }
                catch (IOException) { if (i == 20 || !File.Exists(from)) throw; }              // a virus scanner looks at it first
                catch (UnauthorizedAccessException) { if (i == 20) throw; }
                Thread.Sleep(250);
            }
        }

        // makes room for a file that replaces this one; the old one goes with the temp folder. Null when a player has it open.
        static string Away(DlJob j, string file)
        {
            string to = Path.Combine(j.TempDir, "old-" + Guid.NewGuid().ToString("N"));
            try { File.SetAttributes(file, FileAttributes.Normal); File.Move(file, to); return to; }
            catch (Exception ex) { Log.Write(file + " can't be replaced: " + ex.Message, "warn"); return null; }
        }

        static bool SameFile(string a, string b)
        {
            try
            {
                if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
                using (FileStream x = File.OpenRead(a)) using (FileStream y = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    byte[] p = new byte[1 << 16], q = new byte[1 << 16];
                    while (true)
                    {
                        int n = x.Read(p, 0, p.Length), m = 0;
                        if (n == 0) return true;
                        while (m < n) { int k = y.Read(q, m, n - m); if (k == 0) return false; m += k; }
                        for (int i = 0; i < n; i++) if (p[i] != q[i]) return false;
                    }
                }
            }
            catch { return false; }
        }

        // what tells this download from the file that has its name
        static string Tag(DlJob j, RunState st, string taken)
        {
            HistoryItem h = History.All.FirstOrDefault(x => string.Equals(x.File, taken, StringComparison.OrdinalIgnoreCase));
            string mode = j.Options.S("Mode"), id = st.Id.Length == 0 ? "" : " [" + U.SafeFileName(st.Id) + "]";
            if (h == null || h.Key != j.Key || mode == "subs" || mode == "thumb") return id;
            string part = Presets.Section(j.Options);
            if (part.Length > 0) return " [" + U.SafeFileName(part.Replace(':', '.')) + "]";
            return mode == "audio" ? (st.Format.Length > 0 ? " [" + U.SafeFileName(st.Format) + "]" : id) : st.Height.Length > 0 ? " (" + st.Height + "p)" : id;
        }

        // Even loudness for a file yt-dlp left as it was because it already had the chosen format. Returns a warning, or null.
        static string EvenOut(DlJob j, string file, StreamWriter log)
        {
            List<string> loud = DlArgs.Loudness(j.Options);
            if (!Tools.HasFfmpeg || !File.Exists(file)) return "The loudness was left as it was: FFmpeg is missing.";
            lock (j.Sync) { j.NInfo = "Evening out the loudness…"; j.NStatus = "Finishing"; j.NIndet = true; j.NSpeed = ""; j.NEta = ""; j.Dirty = true; }
            string ext = Path.GetExtension(file).ToLowerInvariant(), tmp = Path.Combine(j.TempDir, "loudness" + ext), keep = Path.Combine(j.TempDir, "original" + ext);
            List<string> a = new List<string> { "-hide_banner", "-nostdin", "-y", "-v", "error", "-i", file, "-map", ext == ".opus" || ext == ".ogg" ? "0:a" : "0", "-map_metadata", "0", "-c", "copy" };
            a.AddRange(loud);
            int thr = Conf.S.H("Performance").I("FfThreads"); if (thr > 0) { a.Add("-threads"); a.Add(thr.ToString()); }
            a.Add(tmp);
            try
            {
                Directory.CreateDirectory(j.TempDir);
                WriteLog(log, "ffmpeg " + U.ArgString(a));
                int exit;
                using (ChildProc p = ChildProc.Start(Tools.Ffmpeg, a, null, Limits.From(Conf.S.H("Performance"), "Dl"), null, l => WriteLog(log, l), null))
                {
                    lock (j.Sync) { j.Proc = p; if (j.StopReason != null) p.Kill(); }
                    p.WaitForExit(-1); p.WaitForOutput(3000); exit = p.ExitCode;
                    lock (j.Sync) j.Proc = null;
                }
                if (exit != 0 || !File.Exists(tmp)) return "The loudness was left as it was (see the log).";
                File.Move(file, keep);
                try { File.Move(tmp, file); } catch { File.Move(keep, file); throw; }
                return null;
            }
            catch (Exception ex) { WriteLog(log, ex.Message); return "The loudness was left as it was: " + ex.Message; }
        }

        static void OnLine(DlJob j, RunState st, string line, StreamWriter log, string metaFile)
        {
            if (line.StartsWith("SOURDOH|", StringComparison.Ordinal))
            {
                string[] f = line.Split('|');
                if (f.Length < 11) return;
                if (!st.MetaRead) ReadMeta(j, st, metaFile);
                string status = f[1];
                double dl = Num(f[2]), total = Num(f[3]), est = Num(f[4]), speed = Num(f[5]), eta = Num(f[6]), fi = Num(f[7]), fc = Num(f[8]);
                if (double.IsNaN(total)) total = est;
                string key = f[9] + "|" + f[10];
                if (key != st.CurKey)
                {
                    if (st.CurKey != null) st.DoneBytes += Math.Max(st.CurTotal, st.CurDl);
                    st.CurKey = key; st.StreamNo++; st.CurTotal = 0; st.CurDl = 0;
                }
                if (!double.IsNaN(dl)) st.CurDl = dl;
                if (!double.IsNaN(total)) st.CurTotal = total;
                if (status == "finished") st.CurTotal = st.CurDl;
                double frac;
                bool known = st.CurTotal > 0 || !double.IsNaN(fi) && fc > 0;   // a live stream has no end to count towards
                double streamFrac = st.CurTotal > 0 ? Math.Min(1, st.CurDl / st.CurTotal) : known ? Math.Min(1, fi / fc) : 0;
                int streams = Math.Max(st.Streams, st.StreamNo);
                if (j.TotalApprox > 0 && streams > 1) frac = Math.Min(1, (st.DoneBytes + st.CurDl) / Math.Max(j.TotalApprox, st.DoneBytes + st.CurTotal));
                else frac = ((st.StreamNo - 1) + streamFrac) / streams;
                bool vid = f[9] != "none" && f[9] != "NA", aud = f[10] != "none" && f[10] != "NA";
                string what = j.IsLive ? "Recording the live stream" : vid && aud ? "Downloading" : vid ? "Downloading video" : aud ? "Downloading audio" : "Downloading";
                if (streams > 1 && !j.IsLive) what += " (" + Math.Min(st.StreamNo, streams) + " of " + streams + ")";
                string size = st.CurTotal > 0 ? U.FormatBytes(st.CurDl) + " of " + U.FormatBytes(st.CurTotal) : (st.CurDl > 0 ? U.FormatBytes(st.CurDl) : "");
                lock (j.Sync)
                {
                    j.NStatus = j.IsLive ? "Recording" : "Downloading";
                    j.NProgress = Math.Min(99.5, frac * 100); j.NIndet = !known; j.NInfo = what + (size.Length > 0 ? "  ·  " + size : "");
                    j.NSpeed = status == "finished" ? "" : Fmt.Speed(speed); j.NSpeedVal = status == "finished" || double.IsNaN(speed) ? 0 : speed; j.NEta = status == "finished" ? "" : Fmt.Eta(eta);
                    double tot = j.TotalApprox > 0 ? Math.Max(j.TotalApprox, st.DoneBytes + st.CurTotal) : st.DoneBytes + st.CurTotal;
                    j.NSize = tot > 0 ? U.FormatBytes(tot) : ""; j.Dirty = true;
                }
                return;
            }
            if (line.StartsWith("SOURDOHPP|", StringComparison.Ordinal))
            {
                string[] f = line.Split('|');
                if (f.Length >= 3 && f[1] == "started")
                {
                    string stage = StageName(f[2]);
                    if (stage != null) lock (j.Sync) { j.NStatus = "Finishing"; j.NInfo = stage + "…"; j.NIndet = true; j.NSpeed = ""; j.NSpeedVal = 0; j.NEta = ""; j.NProgress = Math.Max(j.NProgress, 99.5); j.Dirty = true; }
                }
                WriteLog(log, line);
                return;
            }
            WriteLog(log, line);
            j.AddLog(line);
            if (!st.MetaRead && line.StartsWith("[download] ", StringComparison.Ordinal)) ReadMeta(j, st, metaFile);   // before the first bytes: it may be there already
            Match m = FormatsRx.Match(line);
            if (m.Success) { st.Streams = Math.Max(1, m.Groups[2].Value.Split('+').Length); return; }
            if (line.StartsWith("[download] Destination: ", StringComparison.Ordinal)) { lock (j.Dests) j.Dests.Add(line.Substring(24).Trim()); return; }
            if (line.Contains("has already been recorded in the archive")) { st.Skipped = true; return; }
            string err = YtInfo.UsageError(line);
            if (err.StartsWith("ERROR:", StringComparison.Ordinal)) { st.LastError = err; return; }
            if (line.StartsWith("[ExtractAudio] Not converting audio", StringComparison.Ordinal)) { st.NotConverted = true; return; }
            if (line.StartsWith("[SplitChapters] Chapter information is unavailable", StringComparison.Ordinal) || line.StartsWith("[SplitChapters] There are no chapters", StringComparison.Ordinal)) { st.NoChapters = true; return; }
            if (line.StartsWith("WARNING:", StringComparison.Ordinal)) { if (line.IndexOf("supported JavaScript runtime", StringComparison.OrdinalIgnoreCase) >= 0) st.NoJs = true; return; }
            if (line.StartsWith("[youtube]", StringComparison.Ordinal) || line.StartsWith("[info]", StringComparison.Ordinal) || line.StartsWith("[generic]", StringComparison.Ordinal))
            {
                string msg = line.Contains("Extracting URL") ? "Reading the page…" : line.Contains("JS challenge") ? "Solving YouTube's player challenge…" : line.Contains("Downloading") && line.Contains("thumbnail") ? "Fetching the thumbnail…" : null;
                if (msg != null) lock (j.Sync) { j.NInfo = msg; j.Dirty = true; }
            }
        }

        static void WriteLog(StreamWriter log, string line)
        {
            if (log == null) return;
            try { lock (log) log.WriteLine(line); } catch { }
        }

        internal static bool Transient(string err)
        {
            if (string.IsNullOrEmpty(err)) return false;
            string l = err.ToLowerInvariant();
            if (l.Contains("http error 404") || l.Contains("http error 410") || l.Contains("certificate_verify_failed") || YtInfo.IsDiskFull(err)) return false;
            return l.Contains("http error 403") || l.Contains("http error 5") || l.Contains("timed out") || l.Contains("connection reset") || l.Contains("connection aborted")
                || l.Contains("incompleteread") || l.Contains("remote end closed") || l.Contains("did not get any data blocks") || l.Contains("ssl:") || l.Contains("unable to download video data")
                || l.Contains("forcibly closed") || YtInfo.IsNetworkError(err);
        }

        static double Num(string s) { if (s == null || s == "NA" || s == "None" || s.Length == 0) return double.NaN; return U.ToNum(s, double.NaN); }

        static void ReadMeta(DlJob j, RunState st, string metaFile)
        {
            try
            {
                if (!File.Exists(metaFile)) return;
                string text;
                using (FileStream fs = new FileStream(metaFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader sr = new StreamReader(fs, Encoding.UTF8)) text = sr.ReadToEnd();
                string first = text.Split('\n').FirstOrDefault(l => l.Trim().StartsWith("{"));
                if (first == null) return;
                Hash h = Json.Parse(first) as Hash;
                if (h == null) return;
                st.MetaRead = true;
                st.Id = h.S("id"); st.Format = h.S("format_id"); st.Height = h.D("height") > 0 ? U.F(h.D("height"), "0") : "";
                string name = h.S("filename").Replace('/', '\\'), end = "." + h.S("ext"), o = Within(j, name);
                if (o != null) { name = name.Substring(o.Length + 1); st.Stem = Path.Combine(j.Folder, name.EndsWith(end, StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - end.Length) : name); }
                if (!st.Fresh && st.Stem != null && (st.Had = Existing(j, st.Stem)) != null) lock (j.Sync) { j.NInfo = "Already downloaded"; j.Dirty = true; if (j.Proc != null) j.Proc.Kill(); }
                j.TotalApprox = h.D("filesize_approx");
                j.IsLive = h.B("is_live");
                if (h.D("duration") > 0) j.Duration = h.D("duration");
                lock (j.Sync)
                {
                    if (h.S("title").Length > 0) j.NTitle = h.S("title");
                    string ch = h.S("channel").Length > 0 ? h.S("channel") : h.S("uploader");
                    if (ch.Length > 0) j.NChannel = ch;
                    if (h.S("thumbnail").Length > 0) j.NThumb = h.S("thumbnail");
                    j.Dirty = true;
                }
            }
            catch { }
        }

        static string StageName(string pp)
        {
            switch (pp)
            {
                case "Merger": case "FFmpegMerger": return "Merging video and audio";
                case "ExtractAudio": case "FFmpegExtractAudio": return "Converting audio";
                case "EmbedThumbnail": return "Embedding the thumbnail";
                case "Metadata": case "FFmpegMetadata": return "Writing metadata";
                case "EmbedSubtitle": case "FFmpegEmbedSubtitle": return "Embedding subtitles";
                case "SponsorBlock": return "Fetching SponsorBlock segments";
                case "ModifyChapters": return "Cutting segments";
                case "VideoRemuxer": case "FFmpegVideoRemuxer": return "Remuxing";
                case "VideoConvertor": case "FFmpegVideoConvertor": return "Converting video";
                case "ThumbnailsConvertor": case "FFmpegThumbnailsConvertor": return "Converting the thumbnail";
                case "SubtitlesConvertor": case "FFmpegSubtitlesConvertor": return "Converting subtitles";
                case "MoveFiles": case "MoveFilesAfterDownload": return "Finishing";
                case "Concat": case "FFmpegConcat": return "Joining parts";
                case "SplitChapters": case "FFmpegSplitChapters": return "Splitting chapters";
            }
            if (pp.StartsWith("Fixup", StringComparison.Ordinal) || pp.StartsWith("FFmpegFixup", StringComparison.Ordinal)) return "Fixing up the file";
            return pp;
        }

        static void Finish(DlJob j, string status, string error, string file, string warning = null)
        {
            lock (j.Sync) { j.Proc = null; j.NSpeedVal = 0; }
            j.StopReason = null; j.Held = false; if (status != "paused") { j.Redo = false; j.Replace = null; }
            j.Status = status; j.Error = error ?? warning ?? "";
            j.SpeedText = ""; j.EtaText = ""; j.Indeterminate = false; j.SpeedVal = 0;
            if (status == "done")
            {
                j.Progress = 100; j.Finished = DateTime.Now; j.IgnoreQuiet = false;
                if (file != null) j.OutputFile = file;
                long size = 0;
                try { if (File.Exists(j.OutputFile)) size = new FileInfo(j.OutputFile).Length; } catch { }
                j.SizeText = size > 0 ? U.FormatBytes(size) : j.SizeText;
                j.StatusText = warning != null ? "Done (with warning)" : "Done";
                j.Info = File.Exists(j.OutputFile) ? Path.GetFileName(j.OutputFile) : (j.Options.S("Mode") == "thumb" ? "Thumbnail saved" : j.Options.S("Mode") == "subs" ? "Subtitles saved" : "");
                History.Add(new HistoryItem { Title = j.DisplayTitle, Url = j.Url, File = j.OutputFile, Channel = j.Channel, ThumbUrl = ThumbCache.BestUrl(j.VideoId, j.ThumbUrl, false), Preset = j.PresetName ?? Presets.Describe(j.Options), What = Presets.Describe(j.Options), Extra = Presets.Extras(j.Options), Size = size, Duration = j.Duration, Date = DateTime.Now });
                string after = j.Options.S("AfterDownload");
                if (after.Length > 0 && after != "none" && File.Exists(j.OutputFile)) Converter.EnqueueAfterDownload(j.OutputFile, after, j.Options.B("DeleteAfterConvert"));
            }
            else if (status == "paused") { j.StatusText = "Paused"; j.Info = "Will continue where it stopped"; }
            else if (status == "cancelled") { j.StatusText = "Cancelled"; j.Info = ""; j.Progress = 0; }
            else if (status == "skipped") { j.StatusText = "Skipped"; j.Info = "Already in the download archive"; j.Progress = 100; }
            else { j.StatusText = "Failed"; j.Info = ""; }
            SaveSoon();
            Pump();
            if (status != "paused") { Action<DlJob> f = Finished; if (f != null) f(j); }
        }

        // ---------------------------------------------------------------- temporary files
        static void CleanTemp(DlJob j)
        {
            string t = j.TempDir;
            if (t == null) return;
            for (int i = 0; i < 5; i++) { if (!Directory.Exists(t)) return; try { Directory.Delete(t, true); return; } catch { Thread.Sleep(150); } }
        }

        static void DeletePartials(DlJob j)
        {
            CleanTemp(j);
            List<string> ds; lock (j.Dests) ds = j.Dests.ToList();
            foreach (string d in ds)
            {
                try
                {
                    U.TryDelete(d + ".part"); U.TryDelete(d + ".ytdl");
                    if (Regex.IsMatch(Path.GetFileName(d), @"\.f[\w-]+\.\w+$")) U.TryDelete(d);
                    string dir = Path.GetDirectoryName(d);
                    if (Directory.Exists(dir)) foreach (string f in Directory.GetFiles(dir, Path.GetFileName(d) + ".part-Frag*")) U.TryDelete(f);
                }
                catch { }
            }
        }

        // off the UI thread: a folder with thousands of fragments, or one an antivirus still holds, takes a while
        static void CleanLater(DlJob j)
        {
            Interlocked.Increment(ref _cleaning);
            j.Cleaning = Task.Factory.StartNew(() => { try { DeletePartials(j); } catch { } finally { Interlocked.Decrement(ref _cleaning); } });
        }

        // leftovers of crashed runs: old job and info files, and temp folders of downloads that left the queue over a month ago
        static void SweepLater()
        {
            HashSet<string> keep = new HashSet<string>(Jobs.Where(j => j.TempDir != null).Select(j => j.TempDir), StringComparer.OrdinalIgnoreCase);
            List<string> folders = Jobs.Select(j => j.Folder).Concat(new[] { Conf.S.H("Download").S("Folder") }).Where(f => !string.IsNullOrEmpty(f) && f[0] != '\\').Distinct(StringComparer.OrdinalIgnoreCase).Take(50).ToList();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                foreach (string d in new[] { "jobs", "info", "notify" })
                {
                    try { string p = Path.Combine(AppPaths.Temp, d); if (Directory.Exists(p)) foreach (string f in Directory.GetFiles(p)) if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-2)) U.TryDelete(f); } catch { }
                }
                foreach (string f in folders)
                {
                    try { if (Directory.Exists(f)) foreach (string t in Directory.GetDirectories(f, ".sourdoh-tmp-*")) if (!keep.Contains(t) && Directory.GetLastWriteTimeUtc(t) < DateTime.UtcNow.AddDays(-30)) U.TryDeleteDir(t); } catch { }
                }
            });
        }

        // ---------------------------------------------------------------- persistence
        // at most one save every 1.5 seconds (5 with a long queue), written off the UI thread
        public static void SaveSoon()
        {
            if (_batch > 0) return;
            if (_save == null) { _save = new DispatcherTimer(); _save.Tick += (s, e) => { _save.Stop(); int n = ++_saveNo; List<object> l = Snapshot(); ThreadPool.QueueUserWorkItem(_ => Write(l, n)); }; }
            if (_save.IsEnabled) return;
            _save.Interval = TimeSpan.FromSeconds(Jobs.Count > 300 ? 5 : 1.5);
            _save.Start();
        }

        // everything unfinished, and the newest 1000 finished ones
        static List<object> Snapshot() { int done = 0; return Jobs.Where(j => !j.Finishedish || done++ < 1000).Select(j => (object)j.ToHash()).ToList(); }

        static void Write(List<object> list, int no)
        {
            lock (SaveLock)
            {
                if (no < _saved) return;   // a newer state is already on disk
                try { JsonStore.Write(AppPaths.QueueFile, Json.Write(list)); _saved = no; }
                catch (Exception ex) { Log.Write("Queue could not be saved: " + ex.Message, "warn"); }
            }
        }

        public static void Save()
        {
            if (_save != null) _save.Stop();
            Write(Snapshot(), ++_saveNo);
        }

        static void Load()
        {
            try
            {
                List<Hash> l = JsonStore.Read(AppPaths.QueueFile).OfType<Hash>().Where(h => h.S("Url").Length > 0).ToList();
                bool resume = Conf.S.H("General").B("ResumeOnStart"), old = l.Count > 0 && !l.Any(h => h.ContainsKey("Order"));
                List<DlJob> jobs = l.Select(DlJob.From).ToList();
                if (old) jobs = FromOldQueue(jobs);
                HashSet<string> have = new HashSet<string>(Jobs.Select(j => j.Id));
                foreach (DlJob j in jobs)
                {
                    if (!have.Add(j.Id)) continue;
                    if (j.Status == "queued" && !resume) { j.Status = "paused"; j.StatusText = "Paused"; }
                    if (old && j.Status == "paused" && resume) { j.Status = "queued"; j.StatusText = "Queued"; }   // older versions saved busy downloads as paused
                    Jobs.Add(j);
                    _nextOrder = Math.Max(_nextOrder, j.Order + 1);
                }
            }
            catch (Exception ex) { Log.Write("Queue could not be read: " + ex.Message, "warn"); }
        }

        // Up to 1.2 the list was oldest first and its order was also the starting order (entries have no Order yet).
        // Turned around for the new display; entries added within a second of each other were one playlist and stay together.
        internal static List<DlJob> FromOldQueue(List<DlJob> oldest)
        {
            List<List<DlJob>> groups = new List<List<DlJob>>();
            long n = 1; DlJob last = null;
            foreach (DlJob j in oldest)
            {
                j.Order = n++;
                if (last == null || Math.Abs((j.Added - last.Added).TotalSeconds) > 1) groups.Add(new List<DlJob>());
                groups[groups.Count - 1].Add(j);
                last = j;
            }
            groups.Reverse();
            return groups.SelectMany(g => g).ToList();
        }
    }
}
