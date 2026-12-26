using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Media;

namespace SOURDOH
{
    public class FormatRow : Bindable
    {
        public string Id { get; set; }
        public string Ext { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public double Fps { get; set; }
        public string VCodec { get; set; }
        public string ACodec { get; set; }
        public double Tbr { get; set; }
        public double Abr { get; set; }
        public double Size { get; set; }
        public bool SizeApprox { get; set; }
        public string Note { get; set; }
        public string Range { get; set; }
        public string Proto { get; set; }
        public string Lang { get; set; }
        public bool HasVideo { get { return !string.IsNullOrEmpty(VCodec) && VCodec != "none"; } }
        public bool HasAudio { get { return !string.IsNullOrEmpty(ACodec) && ACodec != "none"; } }
        public string Kind { get { return HasVideo && HasAudio ? "Video + audio" : HasVideo ? "Video" : "Audio"; } }
        public string ResText
        {
            get
            {
                if (!HasVideo) return "audio";
                string r = Height > 0 ? Height + "p" : (Width > 0 ? Width + "w" : "?");
                if (Fps > 30.5) r += U.F(Math.Round(Fps), "0");
                if (!string.IsNullOrEmpty(Range) && Range != "SDR") r += " " + Range;
                return r;
            }
        }
        public string CodecText
        {
            get
            {
                List<string> p = new List<string>();
                if (HasVideo) p.Add(ShortCodec(VCodec));
                if (HasAudio) p.Add(ShortCodec(ACodec));
                return string.Join(" + ", p);
            }
        }
        public string BitrateText { get { double b = HasVideo ? Tbr : (Abr > 0 ? Abr : Tbr); return b > 0 ? U.F(Math.Round(b), "0") + " kbps" : ""; } }
        public string SizeText { get { return Size > 0 ? (SizeApprox ? "≈ " : "") + U.FormatBytes(Size) : ""; } }
        public string Extra { get { List<string> p = new List<string>(); if (!string.IsNullOrEmpty(Note)) p.Add(Note); if (!string.IsNullOrEmpty(Lang)) p.Add(Lang); if (Proto != null && Proto.Contains("m3u8")) p.Add("HLS"); return string.Join(" · ", p); } }

        public static string ShortCodec(string c)
        {
            if (string.IsNullOrEmpty(c) || c == "none") return "";
            string l = c.ToLowerInvariant();
            if (l.StartsWith("avc1") || l.StartsWith("h264")) return "H.264";
            if (l.StartsWith("av01")) return "AV1";
            if (l.StartsWith("vp09") || l.StartsWith("vp9")) return "VP9";
            if (l.StartsWith("hev1") || l.StartsWith("hvc1") || l.StartsWith("h265") || l.StartsWith("hevc")) return "H.265";
            if (l.StartsWith("mp4a")) return "AAC";
            if (l.StartsWith("opus")) return "Opus";
            if (l.StartsWith("vorbis")) return "Vorbis";
            if (l.StartsWith("ac-3") || l == "ac3") return "AC3";
            if (l.StartsWith("ec-3") || l == "eac3") return "E-AC3";
            if (l.StartsWith("mp3")) return "MP3";
            return c.Split('.')[0];
        }
    }

    public class PlaylistEntry : Bindable
    {
        public int Index { get; set; }
        public string Url { get; set; }
        public string Id { get; set; }
        public string Title { get; set; }
        public double Duration { get; set; }
        public bool IsPlaylist { get; set; }
        public string DurationText { get { return IsPlaylist ? "playlist" : Fmt.Clock(Duration); } }
        bool _sel = true; public bool Selected { get { return _sel; } set { Set(ref _sel, value, "Selected"); } }
    }

    public class MediaInfo
    {
        public string Url, Id, Title, Uploader, Channel, Thumbnail, WebUrl, Extractor, Description, JsonPath, LiveStatus, UploadDate;
        public double Duration, Views, Likes;
        public int MaxHeight, Chapters; public double MaxFps; public bool Hdr, IsPlaylist, UsedLogin;
        public List<FormatRow> Formats = new List<FormatRow>();
        public List<string> SubLangs = new List<string>(), AutoLangs = new List<string>();
        public string PlaylistTitle; public List<PlaylistEntry> Entries = new List<PlaylistEntry>();
        public bool HasPlaylistParam;
        public string Warning;   // something to tell the user although the link works (e.g. no JavaScript runtime for YouTube), or null

        public string ThumbLarge { get { return ThumbCache.BestUrl(Extractor == "Youtube" ? Id : null, Thumbnail, true); } }
        public string ThumbSmall { get { return ThumbCache.BestUrl(Extractor == "Youtube" ? Id : null, Thumbnail, false); } }
    }

    public static class YtInfo
    {
        // full links, and links of the big sites copied without "https://"
        static readonly Regex UrlRx = new Regex(@"https?://[^\s""'<>]+|(?<![\w@./:=-])(?:(?:www|m|music|vm|clips)\.)?(?:youtube\.com|youtu\.be|instagram\.com|facebook\.com|fb\.watch|x\.com|twitter\.com|tiktok\.com|twitch\.tv|soundcloud\.com|vimeo\.com|reddit\.com|dailymotion\.com|bilibili\.com)/[^\s""'<>]+", RegexOptions.IgnoreCase);

        public static List<string> ExtractUrls(string text)
        {
            List<string> r = new List<string>();
            foreach (Match m in UrlRx.Matches(text ?? ""))
            {
                string u = m.Value;
                while (u.Length > 0)
                {
                    char c = u[u.Length - 1];
                    bool cut = c == '.' || c == ',' || c == ';' || c == '!' || c == ']' && u.IndexOf('[') < 0 || c == ')' && u.Count(x => x == ')') > u.Count(x => x == '(');   // Song_(live) keeps its bracket
                    if (!cut) break;
                    u = u.Substring(0, u.Length - 1);
                }
                if (!u.StartsWith("http", StringComparison.OrdinalIgnoreCase)) u = "https://" + u;
                if (!r.Contains(u)) r.Add(u);
            }
            return r;
        }

        static readonly Regex Tracking = new Regex(@"^(utm_.*|fbclid|gclid|gbraid|wbraid|dclid|msclkid|igsh|igshid|si|feature|ref|ref_src|ref_url|pp|ab_channel|mibextid|rdid|share_.*|sharer.*|is_from_webapp|sender_device|sender_web_id|_r|_t|spm_id_from|vd_source|gad_source|mc_cid|mc_eid|cmpid|sfnsn|web_id)$", RegexOptions.IgnoreCase);

        // the same text for every link to the same video: youtu.be = youtube.com/watch, tracking parameters don't count ("" = not a link)
        public static string UrlKey(string url)
        {
            string yt = ThumbCache.YoutubeId(url);
            if (yt != null) return "youtube:" + yt;
            Uri u;
            if (!Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out u) || !u.Scheme.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return "";
            string host = Regex.Replace(u.Host.ToLowerInvariant().TrimEnd('.'), @"^(www|m|mobile|old|web)\.", ""), path = u.AbsolutePath.TrimEnd('/');
            if (host == "twitter.com") host = "x.com";
            Match m = host == "x.com" ? Regex.Match(path, @"/status/(\d+)") : host == "instagram.com" ? Regex.Match(path, @"/(?:p|reels?|tv)/([\w-]{8,})") : host == "tiktok.com" ? Regex.Match(path, @"/video/(\d+)") : Match.Empty;
            if (m.Success) return host + ":" + m.Groups[1].Value;
            IEnumerable<string> q = u.Query.TrimStart('?').Split('&').Where(p => p.Length > 0 && !Tracking.IsMatch(p.Split('=')[0])).OrderBy(p => p, StringComparer.Ordinal);
            string query = string.Join("&", q), frag = u.Fragment.StartsWith("#/", StringComparison.Ordinal) || u.Fragment.StartsWith("#!", StringComparison.Ordinal) ? u.Fragment : "";
            return host + (u.IsDefaultPort ? "" : ":" + u.Port) + path + (query.Length > 0 ? "?" + query : "") + frag;
        }

        public static bool IsYoutube(string url) { return Regex.IsMatch(url ?? "", @"^https?://([a-z0-9-]+\.)?(youtube\.com|youtu\.be|youtube-nocookie\.com)/", RegexOptions.IgnoreCase); }

        // a watch URL that also carries a playlist (watch?v=..&list=..)
        public static bool HasPlaylistParam(string url) { return Regex.IsMatch(url ?? "", @"[?&]list=[A-Za-z0-9_-]+") && Regex.IsMatch(url ?? "", @"[?&]v=|youtu\.be/"); }

        public static List<string> NetArgs() { return NetArgs(null); }

        // loginFile: a cookies.txt from the browser extension, used instead of the cookie settings
        public static List<string> NetArgs(string loginFile)
        {
            Hash n = Conf.S.H("Network");
            List<string> a = new List<string>();
            if (loginFile != null) { a.Add("--cookies"); a.Add(loginFile); }
            else if (n.S("CookiesFile").Length > 0) { a.Add("--cookies"); a.Add(n.S("CookiesFile")); }
            else if (n.S("CookiesBrowser").Length > 0) { a.Add("--cookies-from-browser"); a.Add(n.S("CookiesBrowser")); }
            if (n.S("Proxy").Length > 0) { a.Add("--proxy"); a.Add(n.S("Proxy")); }
            if (n.B("ForceIpv4")) a.Add("-4");
            if (n.S("Impersonate").Length > 0) { a.Add("--impersonate"); a.Add(n.S("Impersonate")); }
            if (n.S("GeoBypass").Length > 0) { a.Add("--xff"); a.Add(n.S("GeoBypass")); }
            if (n.D("SleepRequests") > 0) { a.Add("--sleep-requests"); a.Add(U.F(n.D("SleepRequests"))); }
            a.AddRange(Tools.JsRuntimeArgs());
            return a;
        }

        public static List<string> BaseArgs()
        {
            List<string> a = new List<string>();
            if (!Conf.S.H("Download").B("HonorConfig")) a.Add("--ignore-config");
            // without this yt-dlp writes to a pipe in the ANSI code page, which garbles non-Latin titles and file names
            a.Add("--encoding"); a.Add("utf-8");
            return a;
        }

        // Reads everything about a URL. Playlists come back flat (entries only); a watch URL with &list= gets the single video.
        public static MediaInfo Fetch(string url, bool wholePlaylist, Func<bool> cancelled, out string error)
        {
            // with a login from the browser extension: always, or only after the site asked for one
            string mode = BrowserLogin.Mode;
            bool has = mode != "never" && BrowserLogin.Has(url);
            if (has && mode == "always") return FetchWithLogin(url, wholePlaylist, cancelled, out error);
            MediaInfo mi = FetchOnce(url, wholePlaylist, cancelled, null, out error);
            if (mi == null && has && error != "cancelled" && BrowserLogin.IsAuthError(error))
            {
                Log.Write("Fetch needs a login; trying again with the browser's login for " + BrowserLogin.SiteKey(url));
                string e2; MediaInfo m2 = FetchWithLogin(url, wholePlaylist, cancelled, out e2);
                if (m2 != null) { error = null; return m2; }
            }
            return mi;
        }

        static MediaInfo FetchWithLogin(string url, bool wholePlaylist, Func<bool> cancelled, out string error)
        {
            string f = BrowserLogin.WriteFile(url);
            try { MediaInfo mi = FetchOnce(url, wholePlaylist, cancelled, f, out error); if (mi != null) mi.UsedLogin = f != null; return mi; }
            finally { BrowserLogin.Release(f); }
        }

        static MediaInfo FetchOnce(string url, bool wholePlaylist, Func<bool> cancelled, string loginFile, out string error)
        {
            error = null;
            if (!Tools.HasYtDlp) { error = Tools.MissingYtDlp; return null; }
            List<string> a = BaseArgs();
            a.AddRange(new[] { "-J", "--flat-playlist", "--no-warnings" });
            if (!wholePlaylist) a.Add("--no-playlist");
            a.AddRange(NetArgs(loginFile));
            a.Add("--"); a.Add(url);
            StringBuilder outSb = new StringBuilder(), errSb = new StringBuilder();
            ChildProc p;
            try { p = ChildProc.Start(Tools.YtDlp, a, null, Limits.From(Conf.S.H("Performance"), "Dl"), Tools.ChildEnv(), l => outSb.Append(l).Append('\n'), l => { lock (errSb) errSb.Append(l).Append('\n'); }); }
            catch (Exception ex) { error = ex.Message; return null; }
            using (p)
            {
                DateTime limit = DateTime.UtcNow.AddSeconds(wholePlaylist ? 600 : 150);   // a channel with thousands of videos takes minutes
                while (!p.WaitForExit(200))
                {
                    if (cancelled != null && cancelled()) { p.Kill(); error = "cancelled"; return null; }
                    if (DateTime.UtcNow > limit) { p.Kill(); error = "yt-dlp took too long to answer."; return null; }
                }
                p.WaitForOutput(15000);
                // a playlist with a few unreadable entries ends with an error code but still has its list
                if (outSb.Length == 0 || p.ExitCode != 0 && outSb[0] != '{')
                {
                    string e; lock (errSb) e = errSb.ToString();
                    error = FriendlyError(LastError(e) ?? "yt-dlp could not read this link (exit code " + p.ExitCode + ").");
                    return null;
                }
            }
            Hash j;
            try { j = Json.Parse(outSb.ToString()) as Hash; }
            catch (Exception ex) { error = "yt-dlp returned data SOURDOH could not read: " + ex.Message; return null; }
            if (j == null) { error = "yt-dlp returned no data."; return null; }
            MediaInfo mi = Parse(j);
            mi.Url = url;
            mi.HasPlaylistParam = !wholePlaylist && HasPlaylistParam(url);
            if (IsYoutube(url) && Tools.JsRuntimeMissing) mi.Warning = Tools.JsRuntimeHint;
            if (!mi.IsPlaylist)
            {
                try
                {
                    string dir = Path.Combine(AppPaths.Temp, "info"); Directory.CreateDirectory(dir);
                    mi.JsonPath = Path.Combine(dir, U.Sha1Hex(url, 12) + ".info.json");
                    File.WriteAllText(mi.JsonPath, outSb.ToString(), new UTF8Encoding(false));
                }
                catch { mi.JsonPath = null; }
            }
            return mi;
        }

        public static MediaInfo Parse(Hash j)
        {
            MediaInfo m = new MediaInfo();
            m.Id = j.S("id"); m.Title = j.S("title"); m.Uploader = j.S("uploader"); m.Channel = j.S("channel");
            if (m.Channel.Length == 0) m.Channel = m.Uploader;
            m.Thumbnail = j.S("thumbnail"); m.WebUrl = j.S("webpage_url"); m.Extractor = j.S("extractor_key");
            m.Duration = j.D("duration"); m.Views = j.D("view_count"); m.Likes = j.D("like_count");
            m.LiveStatus = j.S("live_status"); m.UploadDate = j.S("upload_date");
            string desc = j.S("description"); m.Description = desc.Length > 600 ? desc.Substring(0, 600) + "…" : desc;
            List<object> ch = j["chapters"] as List<object>; m.Chapters = ch == null ? 0 : ch.Count;
            if (j.S("_type") == "playlist")
            {
                m.IsPlaylist = true; m.PlaylistTitle = m.Title;
                List<object> ents = j["entries"] as List<object> ?? new List<object>();
                int i = 0;
                foreach (object o in ents)
                {
                    Hash e = o as Hash; if (e == null) continue;
                    i++;
                    string u = e.S("url"); if (!u.StartsWith("http", StringComparison.OrdinalIgnoreCase)) u = e.S("webpage_url");
                    if (!u.StartsWith("http", StringComparison.OrdinalIgnoreCase) && e.S("ie_key") == "Youtube" && e.S("id").Length == 11) u = "https://www.youtube.com/watch?v=" + e.S("id");
                    if (u.Length == 0) continue;
                    bool nested = e.S("_type") == "playlist" || e.S("ie_key") == "YoutubeTab";
                    m.Entries.Add(new PlaylistEntry { Index = i, Url = u, Id = e.S("id"), Title = e.S("title").Length > 0 ? e.S("title") : u, Duration = e.D("duration"), IsPlaylist = nested, Selected = !nested && !Regex.IsMatch(e.S("title"), @"^\[(Private|Deleted) video\]$") });
                }
                if (m.Thumbnail.Length == 0)
                {
                    List<object> th = j["thumbnails"] as List<object>;
                    if (th != null && th.Count > 0) { Hash last = th[th.Count - 1] as Hash; if (last != null) m.Thumbnail = last.S("url"); }
                }
                return m;
            }
            foreach (object o in (j["formats"] as List<object>) ?? new List<object>())
            {
                Hash f = o as Hash; if (f == null) continue;
                string note = f.S("format_note"), ext = f.S("ext");
                if (ext == "mhtml" || note.IndexOf("storyboard", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                FormatRow r = new FormatRow
                {
                    Id = f.S("format_id"), Ext = ext, Width = f.I("width"), Height = f.I("height"), Fps = f.D("fps"),
                    VCodec = f.S("vcodec"), ACodec = f.S("acodec"), Tbr = f.D("tbr"), Abr = f.D("abr"), Note = note, Range = f.S("dynamic_range"),
                    Proto = f.S("protocol"), Lang = f.S("language")
                };
                if (r.VCodec.Length == 0 && r.ACodec.Length == 0) { r.VCodec = "unknown"; r.ACodec = "unknown"; }
                double sz = f.D("filesize");
                if (sz > 0) r.Size = sz; else { r.Size = f.D("filesize_approx"); r.SizeApprox = true; }
                if (!r.HasVideo && !r.HasAudio) continue;
                m.Formats.Add(r);
                if (r.HasVideo) { m.MaxHeight = Math.Max(m.MaxHeight, r.Height); m.MaxFps = Math.Max(m.MaxFps, r.Fps); if (!string.IsNullOrEmpty(r.Range) && r.Range != "SDR") m.Hdr = true; }
            }
            m.Formats = m.Formats.OrderByDescending(f => f.HasVideo ? 1 : 0).ThenByDescending(f => f.Height).ThenByDescending(f => f.Fps).ThenByDescending(f => f.Tbr > 0 ? f.Tbr : f.Abr).ToList();
            Hash subs = j["subtitles"] as Hash; if (subs != null) m.SubLangs = subs.Keys.Where(k => k != "live_chat").OrderBy(k => k).ToList();
            Hash auto = j["automatic_captions"] as Hash; if (auto != null) m.AutoLangs = auto.Keys.ToList();
            return m;
        }

        // Asks yt-dlp (offline, from the saved info JSON) which formats a set of options would pick.
        public static string ResolveSelection(MediaInfo mi, Hash opt, out double size)
        {
            size = 0;
            if (mi == null || mi.JsonPath == null || !File.Exists(mi.JsonPath) || !Tools.HasYtDlp) return null;
            string mode = opt.S("Mode");
            if (mode == "thumb" || mode == "subs") return null;
            List<string> a = BaseArgs();
            a.AddRange(new[] { "--load-info-json", mi.JsonPath, "-s", "--no-warnings", "-O", "%(format_id)s\t%(resolution)s\t%(fps)s\t%(vcodec)s\t%(acodec)s\t%(filesize,filesize_approx)s\t%(ext)s\t%(dynamic_range)s\t%(abr)s" });
            a.AddRange(DlArgs.Selection(opt));
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            RunResult r = ChildProc.Run(Tools.YtDlp, a, 45000, null, null, Tools.ChildEnv());
            if (r.ExitCode != 0) { Log.Write("Format preview: yt-dlp exit " + r.ExitCode + " after " + sw.ElapsedMilliseconds + " ms: " + U.Trunc((r.StdErr + " " + r.StdOut).Trim(), 400), "warn"); string e = LastError(r.StdErr) ?? LastError(r.StdOut); return e == null ? null : "⚠ " + FriendlyError(e); }
            string line = r.StdOut.Split('\n').Select(x => x.Trim()).LastOrDefault(x => x.Contains("\t"));
            if (line == null) return null;
            string[] f = line.Split('\t');
            if (f.Length < 9) return null;
            size = U.ToNum(f[5], 0);
            StringBuilder sb = new StringBuilder();
            string vc = FormatRow.ShortCodec(f[3]), ac = FormatRow.ShortCodec(f[4]);
            if (mode == "audio")
            {
                sb.Append(ac.Length > 0 ? ac : "audio");
                double abr = U.ToNum(f[8], 0); if (abr > 0) sb.Append(" ").Append(U.F(Math.Round(abr), "0")).Append(" kbps");
                string af = opt.S("AudioFormat");
                sb.Append(af == "best" ? " (kept as-is)" : " → " + af.ToUpperInvariant());
            }
            else
            {
                string res = f[1]; Match hm = Regex.Match(res, @"x(\d+)$");
                string fps = U.ToNum(f[2], 0) > 30.5 ? U.F(Math.Round(U.ToNum(f[2], 0)), "0") : "";
                sb.Append(hm.Success ? hm.Groups[1].Value + "p" + fps : res);
                if (f[7].Length > 0 && f[7] != "SDR" && f[7] != "NA") sb.Append(" ").Append(f[7]);
                sb.Append(" · ").Append(vc);
                if (ac.Length > 0) sb.Append(" + ").Append(ac);
                string ext = f[6].ToLowerInvariant(), cont = opt.S("Container");
                if (opt.B("EmbedThumb") && (cont == "auto" || cont.Length == 0) && (ext == "webm" || ext == "avi" || ext == "flv" || ext == "3gp")) ext = "mkv";   // see DlArgs.Build
                sb.Append(" → ").Append(ext.ToUpperInvariant());
            }
            sb.Append("   [").Append(f[0]).Append("]");
            return sb.ToString();
        }

        public static string LastError(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string[] lines = text.Split('\n');
            for (int i = lines.Length - 1; i >= 0; i--) { string l = UsageError(lines[i].Trim()); if (l.StartsWith("ERROR:", StringComparison.Ordinal)) return l; }
            return null;
        }

        // "yt-dlp.exe: error: no such option: --x" (an old yt-dlp, or a typo in the extra arguments) in the form of the other errors
        public static string UsageError(string line) { return Regex.Replace(line, @"^\S*yt-dlp\S*: error: ", "ERROR: "); }

        public static bool IsNetworkError(string e)
        {
            string l = (e ?? "").ToLowerInvariant();
            return l.Contains("getaddrinfo") || l.Contains("failed to resolve") || l.Contains("name resolution") || l.Contains("network is unreachable") || l.Contains("unreachable network")
                || l.Contains("unreachable host") || l.Contains("errno 11001") || l.Contains("winerror 10051") || l.Contains("winerror 10065");
        }

        public static bool IsDiskFull(string e)
        {
            string l = (e ?? "").ToLowerInvariant();
            return l.Contains("no space left on device") || l.Contains("errno 28") || l.Contains("winerror 112") || l.Contains("not enough space on the disk");
        }

        public static string FriendlyError(string e)
        {
            if (string.IsNullOrEmpty(e)) return "Unknown error.";
            string raw = e;
            string s = Regex.Replace(e, @"^ERROR:\s*", "");
            s = Regex.Replace(s, @"^\[[^\]]+\]\s*[^:]{1,40}:\s*", "");
            string hint = null, l = raw.ToLowerInvariant();
            bool youtube = l.Contains("[youtube");
            if (l.Contains("no such option"))
                hint = U.SplitArgs(Conf.S.H("Advanced").S("ExtraYtdlp")).Any(x => x.StartsWith("-", StringComparison.Ordinal) && l.Contains(x.Split('=')[0].ToLowerInvariant()))
                    ? "Check “Extra yt-dlp arguments” in Settings › Advanced." : "This yt-dlp is too old for SOURDOH. Update it in Settings › Updates & tools.";
            else if (IsDiskFull(raw)) hint = "The drive is full. Free some space, then try again; the download continues where it stopped.";
            else if (IsNetworkError(raw)) hint = "The site can't be reached. Check your internet connection" + (Conf.S.H("Network").S("Proxy").Length > 0 ? " and the proxy in Settings › Network." : ".");
            else if (l.Contains("proxy") && (l.Contains("unable to connect") || l.Contains("connection refused") || l.Contains("407") || l.Contains("socks"))) hint = "The proxy doesn't answer. Check it in Settings › Network.";
            else if (l.Contains("being used by another process") || l.Contains("winerror 32")) hint = "The file is open in another program. Close it there and try again.";
            else if (l.Contains("errno 13") || l.Contains("permission denied") || l.Contains("access is denied")) hint = "Windows didn't allow writing there. Pick another folder, or check “Controlled folder access” in Windows Security.";
            else if (l.Contains("file name too long") || l.Contains("filename too long") || l.Contains("winerror 206")) hint = "The file name is too long for this folder. Use a shorter folder or file name.";
            else if (l.Contains("sign in to confirm your age") || l.Contains("age-restricted") || l.Contains("age restricted") || l.Contains("confirm your age") || l.Contains("inappropriate for some users"))
                hint = "Age-restricted: it needs the login of someone old enough. Send it from the SOURDOH browser extension while you're signed in, or pick a browser in Settings › Network › Sign-in.";
            else if (l.Contains("sign in to confirm") || l.Contains("not a bot")) hint = "YouTube wants a signed-in session. Send it from the SOURDOH browser extension while you're signed in to YouTube (it passes your login along), or wait a while and update yt-dlp.";
            else if (l.Contains("private video")) hint = "The video is private.";
            else if (l.Contains("members-only") || l.Contains("join this channel")) hint = "Members-only video: use cookies from a browser where you are a member.";
            else if (Regex.IsMatch(l, @"\bdrm\b")) hint = "This video is copy-protected (DRM) and can't be downloaded.";
            else if (l.Contains("available in your country") || l.Contains("geo restrict") || l.Contains("geo-restrict") || l.Contains("not available from your location")) hint = "The site doesn't offer this video in your country. A proxy in another country can help (Settings › Network).";
            else if (youtube && Tools.JsRuntimeMissing && (l.Contains("requested format is not available") || l.Contains("only images are available") || l.Contains("403"))) hint = Tools.JsRuntimeHint;
            else if (l.Contains("requested format is not available")) hint = "That format/quality doesn't exist for this video. Pick another quality or preset.";
            else if (l.Contains("http error 403") || l.Contains("forbidden")) hint = "The server refused the download. Update yt-dlp (Settings › Updates & tools) and try again.";
            else if (l.Contains("http error 429") || l.Contains("too many requests")) hint = "Rate-limited by the site. Wait a while, download fewer at the same time, or add a request delay (Settings › Network).";
            else if (l.Contains("unsupported url")) hint = "yt-dlp doesn't support this site or page.";
            else if (l.Contains("ffmpeg") && (l.Contains("not found") || l.Contains("not installed"))) hint = "FFmpeg is needed. Install it from Settings › Updates & tools.";
            else if (l.Contains("unable to extract") || l.Contains("please report this issue")) hint = "The site probably changed. Update yt-dlp (Settings › Updates & tools) and try again.";
            else if (l.Contains("http error 404") || l.Contains("http error 410")) hint = "The page doesn't exist any more, or the link is incomplete.";
            else if (l.Contains("live event will begin") || l.Contains("premieres in")) hint = "This live stream or premiere hasn't started yet.";
            else if (l.Contains("cookie") && (l.Contains("could not copy") || l.Contains("decrypt") || l.Contains("database"))) hint = "Couldn't read that browser's cookies (Chrome/Edge lock them while running). Close the browser, use Firefox, or export a cookies.txt file.";
            else if (l.Contains("javascript runtime") || l.Contains("js runtime") || l.Contains("n challenge")) hint = "YouTube needs a JavaScript runtime. Install Deno, or pick another one, in Settings › Updates & tools.";
            else if (l.Contains("authentication is required") || l.Contains("only works when logged-in") || l.Contains("login required") || l.Contains("empty media response") || l.Contains("log in") || l.Contains("logged in"))
                hint = "This site only shows the video to signed-in users. Send it from the SOURDOH browser extension while you're signed in there (it passes your login along), or pick a browser in Settings › Network › Sign-in.";
            else if (l.Contains("[tiktok]") || s.ToLowerInvariant().Contains("tiktok")) hint = "TikTok blocks some countries and networks. If tiktok.com doesn't open in your browser either, set a proxy in Settings › Network.";
            // yt-dlp's long "please report this issue on ..." tail helps nobody here
            s = Regex.Replace(s, @"[;.]?\s*please report this issue on .*$", ".", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            return hint == null ? s : s + "\n" + hint;
        }
    }
}
