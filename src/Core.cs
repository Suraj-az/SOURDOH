using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SOURDOH
{
    public class Bindable : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        protected void Raise(string p) { PropertyChangedEventHandler h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs(p)); }
        protected bool Set<T>(ref T field, T value, string name)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value; Raise(name); return true;
        }
    }

    public static class UiThread
    {
        public static Dispatcher D;
        public static void Post(Action a) { if (D == null) { a(); return; } D.BeginInvoke(a, DispatcherPriority.Background); }
        public static void Run(Action a) { if (D == null || D.CheckAccess()) a(); else D.Invoke(a); }
        public static bool IsUi { get { return D == null || D.CheckAccess(); } }
    }

    public static class Fmt
    {
        public static string Speed(double bps) { if (double.IsNaN(bps) || bps <= 0) return ""; return U.FormatBytes(bps) + "/s"; }
        public static string Eta(double secs)
        {
            if (double.IsNaN(secs) || secs < 0 || secs > 864000) return "";
            TimeSpan t = TimeSpan.FromSeconds(Math.Round(secs));
            return t.TotalHours >= 1 ? string.Format("{0}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds) : string.Format("{0}:{1:00}", t.Minutes, t.Seconds);
        }
        public static string Clock(double secs)
        {
            if (double.IsNaN(secs) || secs <= 0) return "";
            TimeSpan t = TimeSpan.FromSeconds(Math.Round(secs));
            return t.TotalHours >= 1 ? string.Format("{0}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds) : string.Format("{0}:{1:00}", t.Minutes, t.Seconds);
        }
        public static double ParseTime(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length == 0) return double.NaN;
            double total = 0;
            string[] parts = s.Split(':');
            if (parts.Length > 3) return double.NaN;
            foreach (string p in parts)
            {
                double v = U.ToNum(p, double.NaN);
                if (double.IsNaN(v) || v < 0) return double.NaN;
                total = total * 60 + v;
            }
            return total;
        }
        public static string Count(double n)
        {
            if (n >= 1e9) return U.F(n / 1e9, "0.#") + "B";
            if (n >= 1e6) return U.F(n / 1e6, "0.#") + "M";
            if (n >= 1e3) return U.F(n / 1e3, "0.#") + "K";
            return U.F(n, "0");
        }
    }

    // ---------------------------------------------------------------------------------------------
    //  Thumbnails: downloaded off the UI thread, decoded small, cached on disk
    // ---------------------------------------------------------------------------------------------
    public static class ThumbCache
    {
        const int MaxImage = 12 * 1024 * 1024;
        static readonly Dictionary<string, WeakReference> Mem = new Dictionary<string, WeakReference>();
        // a few threads of our own: hundreds of playlist entries must not fill the thread pool with waiting work
        static readonly Queue<Action> Work = new Queue<Action>();
        static int _workers;

        static void Enqueue(Action a)
        {
            lock (Work)
            {
                Work.Enqueue(a);
                if (_workers >= 3) return;
                _workers++;
            }
            new Thread(() =>
            {
                while (true)
                {
                    Action w;
                    lock (Work) { if (Work.Count == 0) { _workers--; return; } w = Work.Dequeue(); }
                    try { w(); } catch { }
                }
            }) { IsBackground = true, Name = "thumbnails", Priority = ThreadPriority.BelowNormal }.Start();
        }

        public static string YoutubeId(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            var m = System.Text.RegularExpressions.Regex.Match(url, @"(?:youtube(?:-nocookie)?\.com/(?:watch\?(?:.*&)?v=|shorts/|live/|embed/|v/)|youtu\.be/)([A-Za-z0-9_-]{11})(?![A-Za-z0-9_-])");
            return m.Success ? m.Groups[1].Value : null;
        }

        public static string BestUrl(string videoId, string fallback, bool large)
        {
            if (!string.IsNullOrEmpty(videoId) && videoId.Length == 11) return "https://i.ytimg.com/vi/" + videoId + (large ? "/hqdefault.jpg" : "/mqdefault.jpg");
            return fallback;
        }

        // the cached download of a thumbnail, if it has been loaded at this width
        public static string CachedFile(string url, int width)
        {
            if (string.IsNullOrEmpty(url)) return null;
            string file = Path.Combine(AppPaths.Thumbs, U.Sha1Hex(url + "|" + width, 16) + ".img");
            return File.Exists(file) ? file : null;
        }

        public static void Load(string url, int width, Action<ImageSource> done)
        {
            if (string.IsNullOrEmpty(url) || done == null) return;
            string key = U.Sha1Hex(url + "|" + width, 16);
            ImageSource hit = FromMemory(key);
            if (hit != null) { done(hit); return; }
            Enqueue(() =>
            {
                ImageSource again = FromMemory(key);   // another row asked for the same picture meanwhile
                if (again != null) { UiThread.Post(() => done(again)); return; }
                string file = Path.Combine(AppPaths.Thumbs, key + ".img");
                byte[] data = null;
                bool cached = File.Exists(file);
                try
                {
                    if (cached) data = File.ReadAllBytes(file);
                    else if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) data = Fetch(url);
                    else if (File.Exists(url)) data = File.ReadAllBytes(url);
                }
                catch { data = null; }
                if (data == null || data.Length == 0) return;
                BitmapImage bmp = Decode(data, width);
                if (bmp == null) { if (cached) U.TryDelete(file); return; }   // half-written: download it again next time
                if (!cached && url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) { try { File.WriteAllBytes(file, data); } catch { } }
                lock (Mem)
                {
                    if (Mem.Count > 500) foreach (string k in Mem.Where(kv => !kv.Value.IsAlive).Select(kv => kv.Key).ToList()) Mem.Remove(k);
                    Mem[key] = new WeakReference(bmp);
                }
                UiThread.Post(() => done(bmp));
            });
        }

        static ImageSource FromMemory(string key)
        {
            lock (Mem) { WeakReference w; return Mem.TryGetValue(key, out w) ? w.Target as ImageSource : null; }
        }

        static byte[] Fetch(string url)
        {
            HttpWebRequest req = Net.Request(url, "Mozilla/5.0 (Windows NT 10.0; Win64; x64) SOURDOH/" + AppPaths.Version);
            req.Timeout = 15000; req.ReadWriteTimeout = 15000;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (WebResponse r = req.GetResponse())
            using (Stream s = r.GetResponseStream())
            using (MemoryStream ms = new MemoryStream())
            {
                byte[] buf = new byte[32768]; int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0) { ms.Write(buf, 0, n); if (ms.Length > MaxImage) return null; }
                return ms.ToArray();
            }
        }

        static BitmapImage Decode(byte[] data, int width)
        {
            try
            {
                BitmapImage b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                b.DecodePixelWidth = width;
                b.StreamSource = new MemoryStream(data);
                b.EndInit();
                b.Freeze();
                return b;
            }
            catch { return null; }
        }

        // old pictures go after 45 days, and the folder never keeps more than 150 MB; runs in the background
        public static void Cleanup() { Enqueue(() => Trim(AppPaths.Thumbs, 45, 150L * 1024 * 1024)); }

        internal static void Trim(string dir, int days, long maxBytes)
        {
            try
            {
                List<FileInfo> files = new DirectoryInfo(dir).GetFiles().OrderByDescending(f => f.LastWriteTimeUtc).ToList();
                long sum = 0; DateTime old = DateTime.UtcNow.AddDays(-days);
                foreach (FileInfo f in files)
                {
                    sum += f.Length;
                    if (sum > maxBytes || (f.LastWriteTimeUtc < old && f.LastAccessTimeUtc < old)) U.TryDelete(f.FullName);
                }
            }
            catch { }
        }
    }

    // ---------------------------------------------------------------------------------------------
    //  Web requests made by SOURDOH itself (thumbnails, yt-dlp.exe)
    // ---------------------------------------------------------------------------------------------
    public static class Net
    {
        public static HttpWebRequest Request(string url, string agent)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = agent;
            string p = Conf.S.H("Network").S("Proxy").Trim();
            if (p.Length > 0 && p.IndexOf("://", StringComparison.Ordinal) < 0) p = "http://" + p;
            Uri u;
            if (p.StartsWith("http", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(p, UriKind.Absolute, out u))
            {
                WebProxy w = new WebProxy(new Uri(u.Scheme + "://" + u.Host + ":" + u.Port));
                string[] up = u.UserInfo.Split(new[] { ':' }, 2);
                if (u.UserInfo.Length > 0) w.Credentials = new NetworkCredential(Uri.UnescapeDataString(up[0]), up.Length > 1 ? Uri.UnescapeDataString(up[1]) : "");
                req.Proxy = w;
            }
            return req;
        }

        // .NET can't use these; yt-dlp can
        public static bool SocksProxy { get { return Conf.S.H("Network").S("Proxy").Trim().StartsWith("socks", StringComparison.OrdinalIgnoreCase); } }
    }

    // ---------------------------------------------------------------------------------------------
    //  A list kept in a JSON file: written to a temporary file first, with the previous copy as .bak
    // ---------------------------------------------------------------------------------------------
    public static class JsonStore
    {
        static readonly object L = new object();
        // files another program kept locked at the start: the list in memory is empty then, and saving it would wipe out the real one
        static readonly HashSet<string> Locked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public static bool Unread(string path) { lock (L) return Locked.Contains(path); }
        internal static int Patience = 3000;

        static string Text(string path)
        {
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                try { string t = File.ReadAllText(path); lock (L) Locked.Remove(path); return t; }
                catch (Exception ex)
                {
                    if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
                    if (sw.ElapsedMilliseconds < Patience) { System.Threading.Thread.Sleep(100); continue; }   // a virus scanner or a backup
                    lock (L) Locked.Add(path);
                    throw;
                }
            }
        }

        public static void Write(string path, string text)
        {
            lock (L)
            {
                if (Locked.Contains(path)) throw new IOException("the file couldn't be read at the start, so it stays as it is until SOURDOH starts again");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string tmp = path + ".tmp", bak = path + ".bak";
                byte[] b = new System.Text.UTF8Encoding(false).GetBytes(text);
                using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None)) { fs.Write(b, 0, b.Length); fs.Flush(true); }
                if (!File.Exists(path)) { File.Move(tmp, path); return; }
                try { File.Replace(tmp, path, bak, true); }
                catch (IOException) { File.Copy(tmp, path, true); U.TryDelete(tmp); }   // e.g. a network folder without Replace
            }
        }

        // the saved list; a damaged file falls back to the previous copy, then to whatever can still be read from it
        public static List<object> Read(string path)
        {
            string bak = path + ".bak";
            if (File.Exists(path))
            {
                string text = Text(path);
                List<object> l = Parse(text);
                if (l != null) return l;
                string kept = Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + ".bad.json");
                try { File.Copy(path, kept, true); } catch { }
                l = File.Exists(bak) ? Parse(File.ReadAllText(bak)) : null;
                string from = "the previous copy";
                if (l == null) { l = Salvage(text); from = "what was still readable"; }
                Log.Write(Path.GetFileName(path) + " was damaged; restored " + l.Count + " entries from " + from + ". The damaged file is kept as " + Path.GetFileName(kept) + ".", "warn");
                return l;
            }
            return (File.Exists(bak) ? Parse(File.ReadAllText(bak)) : null) ?? new List<object>();
        }

        static List<object> Parse(string text) { try { return Json.Parse(text) as List<object>; } catch { return null; } }

        // complete objects at the start of a cut-off list
        internal static List<object> Salvage(string text)
        {
            List<object> r = new List<object>();
            int depth = 0, start = -1; bool str = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (str) { if (c == '\\') i++; else if (c == '"') str = false; continue; }
                if (c == '"') str = true;
                else if (c == '{') { if (depth++ == 0) start = i; }
                else if (c == '}' && depth > 0 && --depth == 0) { try { Hash h = Json.Parse(text.Substring(start, i - start + 1)) as Hash; if (h != null) r.Add(h); } catch { } }
            }
            return r;
        }

        public static void Forget(string path) { lock (L) U.TryDelete(path + ".bak"); }
    }

    // ---------------------------------------------------------------------------------------------
    //  History of finished downloads
    // ---------------------------------------------------------------------------------------------
    public class HistoryItem : Bindable
    {
        public string Title { get; set; }
        public string Url { get; set; }
        public string File { get; set; }
        public string Channel { get; set; }
        public string ThumbUrl { get; set; }
        public string Preset { get; set; }
        public string What { get; set; }   // the options in words, to tell two downloads of one video apart
        internal string Extra;             // Presets.Extras; null in entries made by 1.0.1 and earlier
        public long Size { get; set; }
        public double Duration { get; set; }
        public DateTime Date { get; set; }
        string _key; internal string Key { get { return _key ?? (_key = YtInfo.UrlKey(Url)); } }
        ImageSource _thumb; public ImageSource Thumb { get { return _thumb; } set { Set(ref _thumb, value, "Thumb"); } }
        bool _missing; public bool Missing { get { return _missing; } set { Set(ref _missing, value, "Missing"); } }
        public string Sub
        {
            get
            {
                List<string> p = new List<string>();
                if (!string.IsNullOrEmpty(Channel)) p.Add(Channel);
                if (!string.IsNullOrEmpty(Preset)) p.Add(Preset);
                if (Size > 0) p.Add(U.FormatBytes(Size));
                if (Duration > 0) p.Add(Fmt.Clock(Duration));
                return string.Join("  ·  ", p);
            }
        }
        public string When
        {
            get
            {
                TimeSpan a = DateTime.Now - Date;
                if (a.TotalMinutes < 1) return "just now";
                if (a.TotalHours < 1) return (int)a.TotalMinutes + " min ago";
                if (Date.Date == DateTime.Today) return "today " + Date.ToString("HH:mm");
                if (Date.Date == DateTime.Today.AddDays(-1)) return "yesterday " + Date.ToString("HH:mm");
                return Date.ToString("d MMM yyyy");
            }
        }

        public Hash ToHash()
        {
            return new Hash { { "Title", Title }, { "Url", Url }, { "File", File }, { "Channel", Channel }, { "ThumbUrl", ThumbUrl }, { "Preset", Preset }, { "What", What ?? "" }, { "Extra", Extra },
                              { "Size", (double)Size }, { "Duration", Duration }, { "Date", Date.ToString("o") } };
        }
        public static HistoryItem From(Hash h)
        {
            DateTime d; DateTime.TryParse(h.S("Date"), null, System.Globalization.DateTimeStyles.RoundtripKind, out d);
            return new HistoryItem { Title = h.S("Title"), Url = h.S("Url"), File = h.S("File"), Channel = h.S("Channel"), ThumbUrl = h.S("ThumbUrl"), Preset = h.S("Preset"), What = h.S("What"), Extra = h["Extra"] as string,
                                     Size = (long)h.D("Size"), Duration = h.D("Duration"), Date = d };
        }
    }

    public static class History
    {
        public static readonly ObservableCollection<HistoryItem> Items = new ObservableCollection<HistoryItem>();
        static DispatcherTimer _save;
        // the same list for other threads, which may not read Items
        internal static volatile HistoryItem[] All = new HistoryItem[0];
        static bool _loading;
        static History() { Items.CollectionChanged += (s, e) => { if (!_loading) All = Items.ToArray(); }; }

        public static void Load()
        {
            try
            {
                _loading = true;
                foreach (object o in JsonStore.Read(AppPaths.HistoryFile)) { Hash h = o as Hash; if (h != null) Items.Add(HistoryItem.From(h)); }
            }
            catch (Exception ex) { Log.Write("History could not be read: " + ex.Message, "warn"); }
            finally { _loading = false; All = Items.ToArray(); }
        }

        public static void Add(HistoryItem it)
        {
            // the same video in the same file again: one entry, not two
            HistoryItem old = string.IsNullOrEmpty(it.File) ? null : Items.FirstOrDefault(x => string.Equals(x.File, it.File, StringComparison.OrdinalIgnoreCase) && x.Key == it.Key);
            if (old != null) Items.Remove(old);
            Items.Insert(0, it);
            int max = Math.Max(50, Math.Min(100000, Conf.S.H("Advanced").I("HistoryMax", 1000)));
            while (Items.Count > max) Items.RemoveAt(Items.Count - 1);
            SaveSoon();
        }

        public static void Remove(HistoryItem it) { Items.Remove(it); SaveSoon(); }
        public static void Clear() { Items.Clear(); Save(); JsonStore.Forget(AppPaths.HistoryFile); }

        // the newest earlier download of the same video whose file is still there (pictures and subtitles don't count), or null
        public static HistoryItem FindUrl(string url)
        {
            string key = YtInfo.UrlKey(url);
            if (key.Length == 0) return null;
            foreach (HistoryItem h in Items)
            {
                if (h.Key != key || string.IsNullOrEmpty(h.File)) continue;
                int dot = h.File.LastIndexOf('.');
                string ext = dot < 0 ? "" : h.File.Substring(dot).ToLowerInvariant();
                if (Array.IndexOf(SideExts, ext) >= 0) continue;
                if (File.Exists(h.File)) return h;
            }
            return null;
        }
        static readonly string[] SideExts = { ".jpg", ".jpeg", ".png", ".webp", ".srt", ".vtt", ".ass", ".lrc", ".ttml", ".json3" };

        // what is known about a file name: which video it came from, or null

        public static void SaveSoon()
        {
            if (_save == null) { _save = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; _save.Tick += (s, e) => Save(); }
            if (!_save.IsEnabled) _save.Start();
        }

        public static void Save()
        {
            if (_save != null) _save.Stop();
            try { JsonStore.Write(AppPaths.HistoryFile, Json.Write(Items.Select(i => (object)i.ToHash()).ToList())); }
            catch (Exception ex) { Log.Write("History could not be saved: " + ex.Message, "warn"); }
        }
    }
}
