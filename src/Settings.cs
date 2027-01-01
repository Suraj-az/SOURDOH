using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;

namespace SOURDOH
{
    public static class AppPaths
    {
        public static string Exe, ExeDir, Data, Logs, Temp, Thumbs, SettingsFile, QueueFile, HistoryFile, ConvertQueueFile;
        public static bool Installed;
        public const string AppName = "SOURDOH";
        public static string Version { get { Version v = Assembly.GetExecutingAssembly().GetName().Version; return v.Major + "." + v.Minor + "." + v.Build; } }

        public static void Init()
        {
            Exe = Assembly.GetEntryAssembly().Location;
            ExeDir = Path.GetDirectoryName(Exe);
            string over = Environment.GetEnvironmentVariable("SOURDOH_DATA");
            if (!string.IsNullOrEmpty(over)) Data = over;
            else Data = Setup.DefaultData;
            Installed = Setup.IsInstalledCopy(Exe);
            Logs = Path.Combine(Data, "logs");
            string own = !string.IsNullOrEmpty(over) ? over : Setup.Sandbox;   // test copies never share the real one's temporary files
            Temp = Path.Combine(Path.GetTempPath(), AppName + (string.IsNullOrEmpty(own) ? "" : "-" + U.Sha1Hex(own, 6)));
            Thumbs = Path.Combine(Data, "thumbs");
            SettingsFile = Path.Combine(Data, "settings.json");
            QueueFile = Path.Combine(Data, "queue.json");
            ConvertQueueFile = Path.Combine(Data, "convert-queue.json");
            HistoryFile = Path.Combine(Data, "history.json");
            foreach (string d in new[] { Data, Logs, Temp, Thumbs }) { try { Directory.CreateDirectory(d); } catch { } }
        }

        // test runs (SOURDOH_DATA, or a setup sandbox) save beside their own data, never into the real Downloads folder
        public static string DefaultDownloads()
        {
            string test = Environment.GetEnvironmentVariable("SOURDOH_DATA");
            if (string.IsNullOrEmpty(test)) test = Setup.Sandbox;
            if (string.IsNullOrEmpty(test)) return SystemDownloads();
            test = Path.Combine(Path.GetFullPath(test), "Downloads");
            try { Directory.CreateDirectory(test); } catch { }
            return test;
        }

        public static string SystemDownloads()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders"))
                {
                    object v = k == null ? null : k.GetValue("{374DE290-123F-4565-9164-39C4925E467B}");
                    if (v != null) { string p = Environment.ExpandEnvironmentVariables(v.ToString()); if (Directory.Exists(p)) return p; }
                }
            }
            catch { }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
    }

    public static class Conf
    {
        public static Hash S = Defaults();
        public const string DefaultTemplate = "%(title).150B.%(ext)s";
        public static string Template { get { string t = S.H("Download").S("Template").Trim(); return t.Length == 0 ? DefaultTemplate : t.Contains("%(ext)") ? t : t + ".%(ext)s"; } }   // FFmpeg needs the ending
        public static event Action Saved;
        static System.Windows.Threading.DispatcherTimer _saveTimer;

        public static Hash DefaultOptions()
        {
            return new Hash {
                { "Mode", "video" }, { "Quality", "best" }, { "Codec", "any" }, { "Container", "auto" }, { "MaxFps", "any" }, { "PreferSdr", true },
                { "AudioFormat", "mp3" }, { "AudioQuality", "best" }, { "ThumbFormat", "jpg" },
                { "SubLangs", "en.*" }, { "SubFormat", "srt" }, { "AutoSubs", true }, { "EmbedSubs", false }, { "WriteSubs", false },
                { "EmbedMeta", true }, { "EmbedChapters", true }, { "EmbedThumb", true },
                { "SponsorBlock", "off" }, { "SponsorCats", "sponsor,selfpromo,interaction" },
                { "SectionStart", "" }, { "SectionEnd", "" }, { "KeyframeCuts", false },
                { "AfterDownload", "none" }, { "DeleteAfterConvert", false },
                { "WriteDescription", false }, { "WriteInfoJson", false }, { "LiveFromStart", false },
                { "SplitChapters", false }, { "Normalize", false },
                { "CustomFormat", "" }, { "CustomLabel", "" } };
        }

        public static Hash Defaults()
        {
            return new Hash {
                { "General", new Hash {
                    { "StartWithWindows", false }, { "StartHidden", true }, { "ExplorerMenu", false }, { "CloseToTray", true }, { "MinimizeToTray", false },
                    { "ReleaseMemory", true }, { "ClipboardWatch", false }, { "ClipboardAction", "notify" }, { "ClipboardAnySite", false },
                    { "Notify", "always" }, { "NotifyFailures", true }, { "ConfirmExit", true }, { "KeepAwake", true }, { "AutoUpdateYtdlp", true },
                    { "ResumeOnStart", false }, { "SingleClickTray", true }, { "TrayHintShown", false } } },
                { "Download", new Hash {
                    { "Folder", "" }, { "Template", "" }, { "PreferSdr", true }, { "SponsorBlockUi", false }, { "SponsorCats", "sponsor,selfpromo,interaction" }, { "PlaylistFolder", true }, { "PlaylistNumbers", true },
                    { "Concurrent", 2 }, { "Archive", false }, { "ArchiveFile", "" },
                    { "NoMtime", true }, { "Restrict", false }, { "Overwrite", false }, { "JumpToQueue", false }, { "DeletePartial", true },
                    { "DefaultPreset", "mp4" }, { "LastPreset", "mp4" }, { "VerboseLog", false }, { "HonorConfig", false }, { "SkipDuplicates", true },
                    // a folder per site; pause when the drive runs low (GB, 0 = off); quiet hours: outside QuietFrom-QuietTo wait, or run at QuietLimit
                    { "SiteFolders", false }, { "MinFreeGB", 5 }, { "QuietOn", false }, { "QuietFrom", "01:00" }, { "QuietTo", "07:00" }, { "QuietLimit", "" } } },
                { "Options", DefaultOptions() },
                { "Network", new Hash {
                    { "RateLimit", "" }, { "Proxy", "" }, { "CookiesBrowser", "" }, { "CookiesFile", "" }, { "ExtLogin", "needed" }, { "Retries", 10 },
                    { "Fragments", 4 }, { "SleepRequests", 0 }, { "ForceIpv4", false }, { "Impersonate", "" }, { "GeoBypass", "" } } },
                { "Performance", new Hash {
                    { "DlPriority", "BelowNormal" }, { "DlCpuCap", 0 }, { "DlCores", 0 },
                    { "CvPriority", "BelowNormal" }, { "CvCpuCap", 0 }, { "CvCores", 0 }, { "CvParallel", 1 },
                    { "FfThreads", 0 }, { "PauseOnBattery", false }, { "UiFps", 4 } } },
                { "UI", new Hash {
                    { "Mode", "dark" }, { "DarkTheme", "midnight" }, { "LightTheme", "daylight" }, { "Accent", "blue" },
                    { "Scale", 1.0 }, { "Animations", "full" }, { "Compact", false }, { "Thumbs", true }, { "Font", "Segoe UI Variable Text" },
                    { "LastPage", "download" }, { "WinW", 1180.0 }, { "WinH", 800.0 }, { "WinX", -99999.0 }, { "WinY", -99999.0 }, { "Maximized", false } } },
                { "Hotkeys", new Hash() },
                { "Global", new Hash {
                    { "Enabled", true }, { "clip.download", "Ctrl+Alt+D" }, { "clip.open", "Ctrl+Alt+O" }, { "app.toggle", "Ctrl+Alt+S" }, { "queue.pause", "" } } },
                { "Bridge", new Hash {
                    { "Enabled", true }, { "Port", 41717 }, { "AskNew", true }, { "Trusted", new List<object>() }, { "Protocol", true }, } },
                // Auto: look every day, week or month (Every) and say so; Install: also install while unused
                { "Updates", new Hash { { "Auto", true }, { "Every", "day" }, { "Install", false }, { "Last", "" }, { "Available", "" }, { "Notified", "" }, { "Pending", "" }, { "Resume", "" }, { "Tried", "" } } },
                { "Tools", new Hash {
                    { "YtDlp", "" }, { "Ffmpeg", "" }, { "Channel", "stable" }, { "LastUpdate", "" }, { "JsRuntime", "auto" } } },
                { "Advanced", new Hash { { "ExtraYtdlp", "" }, { "ExtraFfmpeg", "" }, { "KeepLogs", 30 }, { "HistoryMax", 1000 } } },
                { "Convert", new Hash {
                    { "Target", "v-h264" }, { "Encoder", "auto" }, { "Quality", 3 }, { "RateMode", "quality" }, { "TargetMB", 25 }, { "SizeAutoScale", true }, { "Kbps", 4000 },
                    { "Speed", 3 }, { "Res", "orig" }, { "Fps", "orig" }, { "Audio", "auto" }, { "TenBit", true }, { "Tonemap", "auto" },
                    { "HwDecode", false }, { "TrimStart", "" }, { "TrimEnd", "" }, { "KeepMeta", true }, { "Faststart", true }, { "Deinterlace", true },
                    { "Prores", "hq" }, { "GifFps", 15 }, { "GifWidth", "480" }, { "GifLoop", true },
                    { "Mp3", "v0" }, { "Aac", "256" }, { "Opus", "160" }, { "Flac", 5 }, { "Wav", "16" },
                    { "ImgQuality", 90 }, { "ImgResize", "orig" }, { "PngLevel", 6 }, { "WebpLossless", false }, { "Background", "#FFFFFF" },
                    { "OutMode", "same" }, { "OutFolder", "" }, { "Suffix", "" }, { "Conflict", "rename" }, { "AutoMeasure", true },
                    { "Normalize", false }, { "DeleteSource", false } } },
                { "ConvSetups", new List<object>() },
                { "Presets", new List<object>() } };
        }

        // what went wrong while loading or saving, in plain words, or null. The app shows it once.
        public static string Problem;
        public static event Action<string> Trouble;
        static bool _unreadable, _saveFailed;
        static readonly object FileLock = new object();

        public static void Load()
        {
            Hash d = Defaults(), f = null;
            _unreadable = false; Problem = null;
            try
            {
                string why;
                object o = ReadJson(AppPaths.SettingsFile, out why);
                f = o as Hash;
                if (f != null) MergeDeep(d, f);
                if (why != null)
                    Problem = f != null ? "Your settings file was damaged, so SOURDOH went back to the last good copy." : "Your settings file was damaged. SOURDOH started with the default settings and kept the old file as settings.bad.json.";
                if (why != null) Log.Write(Problem + " (" + why + ")", "warn");
            }
            catch (Exception ex)
            {
                // the file is there but can't be opened (locked, no permission): this run uses the defaults and must not overwrite it
                _unreadable = true;
                Problem = "Your settings can't be read right now (" + ex.Message.TrimEnd('.') + "). SOURDOH uses the defaults until you restart it, and leaves the file alone.";
                Log.Write(Problem, "warn");
            }
            Hash up = d.H("Updates");
            if (up.ContainsKey("Mode"))     // one choice of three in earlier builds
            {
                if (up.S("Mode") == "off") up["Auto"] = false; else if (up.S("Mode") == "auto") up["Install"] = true;
                up.Remove("Mode");
            }
            if (d.H("Download").S("Folder").Length == 0) d.H("Download")["Folder"] = AppPaths.DefaultDownloads();
            if (d.H("Download").S("Template").Trim() == DefaultTemplate) d.H("Download")["Template"] = "";   // older default: now implied by an empty box
            if (d.H("Download").S("ArchiveFile").Length == 0) d.H("Download")["ArchiveFile"] = Path.Combine(AppPaths.Data, "archive.txt");
            S = d;
        }

        // Keeps default keys (new versions add settings) and copies every saved value. Keys this version doesn't know are kept too, so
        // going back and forth between versions loses nothing. A value of the wrong kind is ignored and the default stays.
        static void MergeDeep(Hash target, Hash src)
        {
            foreach (var kv in src)
            {
                if (!target.ContainsKey(kv.Key)) { target[kv.Key] = kv.Value; continue; }
                Hash th = target[kv.Key] as Hash, sh = kv.Value as Hash;
                if (th != null)
                {
                    if (sh == null) continue;
                    if (th.Count == 0 || kv.Key == "Hotkeys") target[kv.Key] = sh; else MergeDeep(th, sh);
                }
                else if (Fits(target[kv.Key], kv.Value)) target[kv.Key] = kv.Value;
            }
        }

        static bool Fits(object def, object v)
        {
            if (def == null) return true;
            if (v == null) return false;
            if (def is List<object>) return v is List<object>;
            if (v is Hash || v is List<object>) return false;
            if (def is string) return true;
            if (def is bool) { string s = v as string; return s == null || new[] { "true", "false", "1", "0" }.Contains(s.Trim().ToLowerInvariant()); }
            return !(v is bool) && !double.IsNaN(U.ToNum(v, double.NaN));
        }

        public static void Save()
        {
            if (_saveTimer != null) _saveTimer.Stop();
            if (_unreadable) return;
            try
            {
                WriteAtomic(AppPaths.SettingsFile, Json.Write(S));
                _saveFailed = false;
                if (Saved != null) Saved();
            }
            catch (Exception ex)
            {
                Log.Write("Settings could not be saved: " + ex.Message, "warn");
                if (_saveFailed) return;   // say it once, not with every change
                _saveFailed = true;
                Action<string> t = Trouble; if (t != null) t("Your settings can't be saved: " + ex.Message);
            }
        }

        public static void SaveSoon()
        {
            if (_saveTimer == null)
            {
                _saveTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                _saveTimer.Tick += (s, e) => Save();
            }
            _saveTimer.Stop(); _saveTimer.Start();
        }

        public static void FlushPending() { if (_saveTimer != null && _saveTimer.IsEnabled) Save(); }

        // Writes the whole file under another name, forces it to disk and swaps it in; the version before stays as <name>.bak.
        public static void WriteAtomic(string path, string text)
        {
            lock (FileLock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string tmp = path + ".tmp", bak = path + ".bak";
                byte[] b = new UTF8Encoding(false).GetBytes(text);
                using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None)) { fs.Write(b, 0, b.Length); fs.Flush(true); }
                for (int i = 0; ; i++)
                {
                    try
                    {
                        if (!File.Exists(path)) { U.TryDelete(bak); File.Move(tmp, path); return; }
                        FileAttributes at = File.GetAttributes(path);
                        if ((at & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, at & ~FileAttributes.ReadOnly);
                        File.Replace(tmp, path, bak, true);
                        return;
                    }
                    catch (IOException)
                    {
                        // antivirus or a backup program has it open for a moment; some drives can't swap files at all
                        if (i < 5) { Thread.Sleep(40); continue; }
                        if (File.Exists(path)) File.Copy(path, bak, true);
                        File.Copy(tmp, path, true); U.TryDelete(tmp);
                        return;
                    }
                }
            }
        }

        // Reads a file WriteAtomic wrote. Damaged or half-written: the last good version (.bak) is used instead, the damaged one is kept
        // as <name>.bad.json and problem says why. null = there is no usable file. Throws if the file exists but can't be opened.
        public static object ReadJson(string path, out string problem)
        {
            problem = null;
            string bak = path + ".bak", tmp = path + ".tmp";
            if (!File.Exists(path))
            {
                if (!File.Exists(tmp)) return null;   // a leftover .tmp means the last save was cut off
                problem = "the last save was interrupted";
                return TryRead(tmp) ?? TryRead(bak);
            }
            for (int i = 0; ; i++)
            {
                try
                {
                    object v = Json.Parse(File.ReadAllText(path, Encoding.UTF8));
                    if (v is Hash || v is List<object>) return v;
                    throw new FormatException("no data in it");
                }
                catch (FormatException ex) { problem = ex.Message; break; }
                catch (IOException) { if (i >= 10) throw; }
                catch (UnauthorizedAccessException) { if (i >= 10) throw; }
                Thread.Sleep(100);
            }
            try { File.Copy(path, Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + ".bad.json"), true); } catch { }
            return TryRead(bak);
        }

        static object TryRead(string path)
        {
            try { object v = Json.Parse(File.ReadAllText(path, Encoding.UTF8)); return v is Hash || v is List<object> ? v : null; }
            catch { return null; }
        }

        public static Hash Opt(string section) { return S.H(section); }
    }

    // ---------------------------------------------------------------------------------------------
    //  Download presets: built-ins plus the user's own (Settings.Presets)
    // ---------------------------------------------------------------------------------------------
    public class Preset
    {
        public string Id, Name, Hint; public bool BuiltIn; public Hash Options;
        public override string ToString() { return Name; }
    }

    public static class Presets
    {
        static Preset P(string id, string name, string hint, params object[] kv)
        {
            Hash o = Conf.DefaultOptions();
            for (int i = 0; i + 1 < kv.Length; i += 2) o[(string)kv[i]] = kv[i + 1];
            return new Preset { Id = id, Name = name, Hint = hint, BuiltIn = true, Options = o };
        }

        public static List<Preset> BuiltIns()
        {
            return new List<Preset> {
                P("best", "Best quality (MKV)", "Highest resolution and best codec available (often AV1 or VP9), saved as MKV.", "Container", "mkv"),
                P("mp4", "Best quality MP4", "Highest resolution, MP4 container with AAC audio where available. Plays in most modern players.", "Container", "mp4"),
                P("h264", "Editor-ready MP4 (H.264)", "H.264 + AAC in MP4: imports into Premiere, Resolve and old devices. YouTube serves H.264 up to 1080p.", "Codec", "h264", "Container", "mp4"),
                P("1080", "1080p MP4", "Up to 1080p, MP4.", "Quality", "1080", "Container", "mp4"),
                P("720", "720p MP4", "Up to 720p, MP4. Small and quick.", "Quality", "720", "Container", "mp4"),
                P("mp3", "MP3 audio (320 kbps)", "Audio only, converted to MP3 at 320 kbps with cover art.", "Mode", "audio", "AudioFormat", "mp3", "AudioQuality", "320"),
                P("m4a", "M4A audio (original AAC)", "Audio only, YouTube's AAC stream as-is: no re-encoding, no quality loss.", "Mode", "audio", "AudioFormat", "m4a", "AudioQuality", "best"),
                P("audio", "Best audio (original format)", "Audio only in its original codec (usually Opus). Highest fidelity, no re-encoding.", "Mode", "audio", "AudioFormat", "best"),
                P("thumb", "Thumbnail (JPG)", "Just the video's thumbnail image.", "Mode", "thumb"),
                P("subs", "Subtitles only (SRT)", "Just the subtitles (including auto-generated ones) as SRT files.", "Mode", "subs") };
        }

        public static List<Preset> All()
        {
            List<Preset> l = BuiltIns();
            foreach (object o in (Conf.S["Presets"] as List<object>) ?? new List<object>())
            {
                Hash h = o as Hash;
                if (h == null || h.S("Id").Length == 0) continue;
                Hash opts = Conf.DefaultOptions();
                foreach (var kv in h.H("Options")) if (opts.ContainsKey(kv.Key)) opts[kv.Key] = kv.Value;
                l.Add(new Preset { Id = h.S("Id"), Name = h.S("Name"), Hint = "Your preset", Options = opts });
            }
            return l;
        }

        public static Preset Get(string id)
        {
            foreach (Preset p in All()) if (string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) return p;
            return null;
        }

        public static Preset SaveUser(string name, Hash options, string replaceId)
        {
            List<object> list = Conf.S["Presets"] as List<object>;
            if (list == null) { list = new List<object>(); Conf.S["Presets"] = list; }
            string id = replaceId;
            if (string.IsNullOrEmpty(id))
            {
                foreach (object o in list) { Hash h = o as Hash; if (h != null && string.Equals(h.S("Name"), name, StringComparison.OrdinalIgnoreCase)) id = h.S("Id"); }
            }
            Hash opt = options.Copy(); opt["CustomFormat"] = ""; opt["CustomLabel"] = "";
            Hash entry = new Hash { { "Id", string.IsNullOrEmpty(id) ? "u-" + Guid.NewGuid().ToString("N").Substring(0, 8) : id }, { "Name", name }, { "Options", opt } };
            int idx = list.FindIndex(o => o is Hash && ((Hash)o).S("Id") == entry.S("Id"));
            if (idx >= 0) list[idx] = entry; else list.Add(entry);
            Conf.Save();
            return Get(entry.S("Id"));
        }

        public static void Delete(string id)
        {
            List<object> list = Conf.S["Presets"] as List<object>;
            if (list == null) return;
            list.RemoveAll(o => o is Hash && ((Hash)o).S("Id") == id);
            if (Conf.S.H("Download").S("DefaultPreset") == id) Conf.S.H("Download")["DefaultPreset"] = "mp4";
            Conf.Save();
        }

        public static string Section(Hash o)
        {
            string a = o.S("SectionStart").Trim(), b = o.S("SectionEnd").Trim(), mode = o.S("Mode");
            return mode == "thumb" || mode == "subs" || a.Length + b.Length == 0 ? "" : (a.Length > 0 ? a : "0") + "-" + (b.Length > 0 ? b : "end");
        }

        // what Describe leaves out and still makes another file: two downloads are the same when both agree
        public static string Extras(Hash o)
        {
            string mode = o.S("Mode"), part = Section(o); List<string> l = new List<string>();
            if (mode == "thumb" || mode == "subs") return "";
            if (part.Length > 0) l.Add("section " + part);
            if (mode == "audio") { if (o.B("Normalize")) l.Add("loudness"); }
            else
            {
                if (o.S("MaxFps") == "30" || o.S("MaxFps") == "60") l.Add(o.S("MaxFps") + " fps");
                bool inside = o.B("EmbedSubs") && mode == "video", beside = o.B("WriteSubs");
                if (inside || beside) l.Add("subtitles " + (inside ? "in " : "") + (beside ? o.S("SubFormat") + " " : "") + o.S("SubLangs") + (o.B("AutoSubs") ? " auto" : ""));
            }
            if (o.B("SplitChapters")) l.Add("chapters");
            string sb = Conf.S.H("Download").B("SponsorBlockUi") ? o.S("SponsorBlock") : ""; if (sb == "mark" || sb == "remove") l.Add("sponsors " + sb);
            if (o.B("WriteDescription")) l.Add("description");
            if (o.B("WriteInfoJson")) l.Add("info");
            return string.Join(", ", l);
        }

        // one-line description of what a set of options downloads
        public static string Describe(Hash o)
        {
            string mode = o.S("Mode");
            if (o.S("CustomFormat").Length > 0) return "Custom: " + (o.S("CustomLabel").Length > 0 ? o.S("CustomLabel") : o.S("CustomFormat"));
            if (mode == "audio")
            {
                string f = o.S("AudioFormat"), q = o.S("AudioQuality");
                return "Audio · " + (f == "best" ? "original format" : f.ToUpperInvariant()) + (f == "best" || f == "wav" || f == "flac" || q == "best" ? "" : " " + q + " kbps");
            }
            if (mode == "thumb") return "Thumbnail · " + o.S("ThumbFormat").ToUpperInvariant();
            if (mode == "subs") return "Subtitles · " + o.S("SubLangs") + " · " + o.S("SubFormat").ToUpperInvariant();
            string res = o.S("Quality") == "best" ? "Best" : o.S("Quality") + "p";
            string codec = o.S("Codec") == "any" ? "" : " · " + CodecLabel(o.S("Codec"));
            string cont = o.S("Container") == "auto" ? "" : " · " + o.S("Container").ToUpperInvariant();
            return (mode == "videoonly" ? "Video only · " : "Video · ") + res + codec + cont;
        }

        public static string CodecLabel(string c)
        {
            switch (c) { case "h264": return "H.264"; case "vp9": return "VP9"; case "av1": return "AV1"; case "h265": return "H.265"; }
            return "Any codec";
        }
    }

    // ---------------------------------------------------------------------------------------------
    //  App log (file, one per day) - also used for crash reports
    // ---------------------------------------------------------------------------------------------
    public static class Log
    {
        const long MaxSize = 10 * 1024 * 1024;
        static readonly object L = new object();
        public static event Action<string, string> Line;

        public static void Write(string msg, string level = "info")
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + " [" + level + "] " + msg;
            lock (L)
            {
                try
                {
                    if (AppPaths.Logs != null)
                    {
                        FileInfo f = new FileInfo(Path.Combine(AppPaths.Logs, "sourdoh-" + DateTime.Now.ToString("yyyy-MM-dd") + ".log"));
                        if (!f.Exists) Directory.CreateDirectory(AppPaths.Logs);
                        if (!f.Exists || f.Length < MaxSize) File.AppendAllText(f.FullName, line + "\r\n", Encoding.UTF8);   // an error that repeats can't fill the drive
                    }
                }
                catch { }
            }
            Action<string, string> h = Line;
            if (h != null) { try { h(msg, level); } catch { } }
        }

        public static void Cleanup(int days)
        {
            if (days <= 0) return;
            try
            {
                foreach (string f in Directory.GetFiles(AppPaths.Logs))
                    if (File.GetLastWriteTime(f) < DateTime.Now.AddDays(-days)) U.TryDelete(f);
            }
            catch { }
        }
    }
}
