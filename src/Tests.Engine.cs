using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace SOURDOH
{
    public static partial class Tests
    {
        // queue order, downloads, yt-dlp arguments, history, tools   (SOURDOH_TEST_ONLY=engine)
        // Nothing here needs the internet: a small stand-in for yt-dlp is compiled on the spot, and a local web server plays GitHub.
        static void TestEngine(string work, bool offline)
        {
            string dir = Path.Combine(work, "engine"); Directory.CreateDirectory(dir);
            string realYt = Tools.YtDlp;
            Hash keep = Conf.S;
            Conf.S = Conf.S.Copy();
            string queueFile = AppPaths.QueueFile, historyFile = AppPaths.HistoryFile;
            AppPaths.QueueFile = Path.Combine(dir, "queue.json"); AppPaths.HistoryFile = Path.Combine(dir, "history.json");
            Conf.S.H("Download")["Folder"] = Path.Combine(dir, "dl");
            Conf.S.H("Download")["MinFreeGB"] = 0;
            Conf.S.H("UI")["Thumbs"] = false;
            Downloads.Jobs.Clear(); History.Items.Clear();
            try
            {
                EngineLinks();
                EngineQuietHours();
                EngineArgs(dir);
                EngineErrors();
                EngineStore(dir);
                EngineOldQueue();
                string fake = BuildFakeYtdlp(dir);
                if (fake != null) { Tools.YtDlp = fake; EngineQueue(dir); EngineHolds(dir); EngineCollisions(dir); EngineExit(dir); }
                EngineInstall(dir, fake);
                Tools.YtDlp = realYt;
                if (realYt != null && Tools.HasFfmpeg) EngineReal(dir);
                else Note("the checks with the real yt-dlp were left out (yt-dlp or FFmpeg not found)");
            }
            finally
            {
                foreach (DlJob j in Downloads.Jobs.ToList()) Downloads.Remove(j);
                Downloads.Save(); History.Save();
                AppPaths.QueueFile = queueFile; AppPaths.HistoryFile = historyFile;
                QuietHours.Clock = () => DateTime.Now;
                Downloads.DriveKind = root => new DriveInfo(root).DriveType; Downloads.FreeSpace = Native.FreeSpace; Downloads.OnBattery = Native.OnBattery;
                Downloads.NetworkUp = System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable;
                Conf.S = keep; History.Items.Clear();
                Tools.Locate();
                Environment.SetEnvironmentVariable("FAKE_YTDLP", null);
            }
        }

        static void EngineLinks()
        {
            Section("engine: links and history");
            Func<string, string> k = YtInfo.UrlKey;
            Check("youtu.be = watch = shorts, tracking ignored", k("https://youtu.be/jNQXAC9IVRw?si=abc&t=3") == k("https://www.youtube.com/watch?v=jNQXAC9IVRw&list=PL1&index=2") && k("https://m.youtube.com/shorts/jNQXAC9IVRw") == k("https://youtu.be/jNQXAC9IVRw") && k("https://youtu.be/jNQXAC9IVRw") != k("https://youtu.be/jNQXAC9IVRx"));
            Check("tracking parameters and www don't matter, real ones do", k("https://www.vimeo.com/123/?utm_source=x&fbclid=1") == k("https://vimeo.com/123") && k("https://e.com/v?id=1&b=2") == k("https://e.com/v?b=2&id=1&utm_medium=q") && k("https://e.com/v?id=1") != k("https://e.com/v?id=2"));
            Check("X, Instagram and TikTok posts", k("https://twitter.com/a/status/123?s=20") == k("https://x.com/b/status/123/video/1") && k("https://www.instagram.com/reel/CabcdefGHIJ/?igsh=1") == k("https://www.instagram.com/user/p/CabcdefGHIJ/") && k("https://www.tiktok.com/@a/video/99?_r=1") == k("https://m.tiktok.com/@b/video/99"));
            Check("not a link", k("") == "" && k(null) == "" && k("hello") == "" && History.FindUrl("hello") == null);
            List<string> u = YtInfo.ExtractUrls("a youtube.com/watch?v=jNQXAC9IVRw, (see https://en.wikipedia.org/wiki/Song_(live)) netflix.com/x me@x.com/y https://youtu.be/abc.");
            Check("links are found without https:// and keep their brackets", u.Count == 3 && u[0] == "https://youtube.com/watch?v=jNQXAC9IVRw" && u[1] == "https://en.wikipedia.org/wiki/Song_(live)" && u[2] == "https://youtu.be/abc", string.Join(" | ", u));

            string real = AppPaths.Exe;
            History.Add(new HistoryItem { Title = "gone", Url = "https://youtu.be/jNQXAC9IVRw", File = @"C:\nope\a.mp4", Date = DateTime.Now });
            Check("FindUrl skips files that are gone", History.FindUrl("https://www.youtube.com/watch?v=jNQXAC9IVRw") == null);
            History.Add(new HistoryItem { Title = "here", Url = "https://youtu.be/jNQXAC9IVRw?si=1", File = real, Date = DateTime.Now });
            HistoryItem hit = History.FindUrl("https://www.youtube.com/watch?v=jNQXAC9IVRw&feature=share");
            Check("FindUrl finds the same video by another link", hit != null && hit.Title == "here");
            History.Add(new HistoryItem { Title = "again", Url = "https://youtu.be/jNQXAC9IVRw", File = real, Date = DateTime.Now });
            Check("the same file twice is one history entry", History.Items.Count(x => x.File == real) == 1 && History.Items[0].Title == "again");
            History.Items.Clear();
            Check("site folders", Sites.FolderName("https://youtu.be/x") == "YouTube" && Sites.FolderName("https://twitter.com/a") == "X" && Sites.FolderName("https://media.example.org/v") == "example.org" && Sites.FolderName("http://127.0.0.1:80/x") == "127.0.0.1" && Sites.FolderName("nonsense") == "Other sites");
        }

        static void EngineQuietHours()
        {
            Section("engine: quiet hours");
            Func<string, DateTime> at = s => DateTime.Parse("2026-12-25 " + s, U.Inv);
            Check("inside a window", QuietHours.Inside(at("03:00"), "01:00", "07:00") && QuietHours.Inside(at("01:00"), "01:00", "07:00") && !QuietHours.Inside(at("07:00"), "01:00", "07:00") && !QuietHours.Inside(at("12:00"), "01:00", "07:00"));
            Check("a window across midnight", QuietHours.Inside(at("23:30"), "23:00", "07:00") && QuietHours.Inside(at("06:59"), "23:00", "07:00") && !QuietHours.Inside(at("22:59"), "23:00", "07:00") && !QuietHours.Inside(at("07:00"), "23:00", "07:00"));
            Check("unreadable or equal times never block", QuietHours.Inside(at("12:00"), "soon", "07:00") && QuietHours.Inside(at("12:00"), "", "") && QuietHours.Inside(at("12:00"), "01:00", "25:00") && QuietHours.Inside(at("12:00"), "05:00", "05:00"));
            TimeSpan t; bool ok = QuietHours.Parse("1:05", out t) && t == new TimeSpan(1, 5, 0);
            ok &= QuietHours.Parse("11 pm", out t) && t.Hours == 23 && QuietHours.Parse("12:30 am", out t) && t == new TimeSpan(0, 30, 0) && QuietHours.Parse("24:00", out t) && t == TimeSpan.Zero && !QuietHours.Parse("1:5", out t) && !QuietHours.Parse("13 pm", out t);
            Check("times people type", ok);
            double b; Func<string, string> r = s => { double x; return QuietHours.Rate(s, out x); };
            Check("speeds people type", r("500K") == "500K" && r("2 MB/s") == "2M" && r("1,5m") == "1.5M" && r("") == null && r("0") == null && r("fast") == null && QuietHours.Rate("2M", out b) == "2M" && b == 2097152);
            Hash d = Conf.S.H("Download"), n = Conf.S.H("Network");
            d["QuietOn"] = true; d["QuietFrom"] = "01:00"; d["QuietTo"] = "07:00"; d["QuietLimit"] = "";
            QuietHours.Clock = () => at("12:00");
            Check("outside, no limit: wait", QuietHours.Hold == "Waiting for quiet hours (01:00)", QuietHours.Hold);
            d["QuietLimit"] = "500K"; n["RateLimit"] = "2M";
            Check("outside, with a limit: slower instead", QuietHours.Hold == null && QuietHours.RateFor(false) == "500K" && QuietHours.RateFor(true) == "2M");
            n["RateLimit"] = "100K";
            Check("the lower of the two limits counts", QuietHours.RateFor(false) == "100K" && !QuietHours.Slows);
            n["RateLimit"] = "";
            QuietHours.Clock = () => at("02:00");
            Check("inside: full speed", QuietHours.Hold == null && QuietHours.RateFor(false) == "");
            d["QuietLimit"] = ""; d["QuietOn"] = false; QuietHours.Clock = () => DateTime.Now;
            Check("switched off: no effect", !QuietHours.Restricted);
        }

        static List<string> ArgsFor(Hash o, string folder = @"C:\x", string template = null, string url = "https://e.com/v") { return DlArgs.Build(new DlJob { Url = url, Options = o, Folder = folder, Template = template }, @"C:\t\100%\m.txt", "d.txt"); }
        static string After(List<string> a, string key) { int i = a.IndexOf(key); return i < 0 || i + 1 >= a.Count ? null : a[i + 1]; }

        static void EngineArgs(string dir)
        {
            Section("engine: yt-dlp arguments");
            Hash o = Conf.DefaultOptions();
            List<string> plain = ArgsFor(o);
            Check("nothing new unless asked", !plain.Contains("--split-chapters") && !plain.Any(x => x.Contains("loudnorm")) && !plain.Contains("-r"));
            Check("% in a path is not read as a template", plain.Contains(@"C:\t\100%%\m.txt"));
            Check("covers don't break WebM downloads", After(plain, "--remux-video") == "webm>mkv/avi>mkv/flv>mkv/3gp>mkv");
            bool had = Tools.HasFfmpeg; string ff = Tools.Ffmpeg; if (!had) Tools.Ffmpeg = @"C:\ff\ffmpeg.exe";
            o["SplitChapters"] = true; o["KeyframeCuts"] = true;
            List<string> sp = ArgsFor(o);
            Check("split chapters", sp.Contains("--split-chapters") && sp.Any(x => x.StartsWith("chapter:")) && sp.Count(x => x == "--force-keyframes-at-cuts") == 1);
            Tools.Ffmpeg = ff;
            Hash a = Conf.DefaultOptions(); a["Mode"] = "audio"; a["AudioFormat"] = "mp3"; a["AudioQuality"] = "320"; a["Normalize"] = true;
            string pp = After(ArgsFor(a), "--postprocessor-args");
            Check("even loudness while converting to MP3", pp == "ExtractAudio+ffmpeg_o:-c:a libmp3lame -b:a 320k -af loudnorm=I=-14:TP=-1.5:LRA=11 -ar 48000", pp);
            a["AudioFormat"] = "m4a"; a["AudioQuality"] = "best";
            List<string> m4 = ArgsFor(a);
            Check("even loudness for M4A picks the best source", !m4.Contains("acodec:aac") && After(m4, "--audio-quality") == "256K" && After(m4, "--postprocessor-args").Contains("-c:a aac -b:a 256k"));
            a["AudioFormat"] = "best";
            Check("original format stays untouched", DlArgs.Loudness(a) == null && !ArgsFor(a).Any(x => x.Contains("loudnorm")));
            Hash v = Conf.DefaultOptions(); v["Normalize"] = true;
            Check("even loudness is for audio downloads only", DlArgs.Loudness(v) == null);
            string deep = @"C:\" + new string('d', 180), t1 = DlArgs.FitTemplate(Conf.DefaultTemplate, @"C:\Users\someone\Downloads"), t2 = DlArgs.FitTemplate("%(title)s.%(ext)s", deep), t3 = DlArgs.FitTemplate("%(title)s [%(id)s].%(ext)s", @"C:\x");
            Check("long titles are cut to fit deep folders", t1 == Conf.DefaultTemplate && t2 == "%(title).24s.%(ext)s" && t3.StartsWith("%(title).1") && t3.EndsWith("s [%(id)s].%(ext)s"), t2 + "  " + t3);
            Hash cap = Conf.DefaultOptions(); cap["MaxFps"] = "30"; List<string> cp = ArgsFor(cap);
            Check("a frame rate limit doesn't cost resolution", After(cp, "-f") == "bv*[fps<=?30]+ba/b[fps<=?30]/bv*+ba/b" && !After(cp, "-S").Contains("fps"), After(cp, "-f") + " " + After(cp, "-S"));
            Check("yt-dlp never works in the user's folder", plain[plain.IndexOf("-P") + 1].StartsWith(@"C:\x\.sourdoh-tmp-") && plain[plain.IndexOf("-P") + 1].EndsWith(@"\out"));
            Check("$ and % in folder names", DlArgs.PathArg(@"C:\A$$AP 100% it's $$ x") == @"C:\A$$$$AP 100%% it's $$ x" && DlArgs.PathArg(@"C:\'a$' $b") == @"C:\'a$' $$b", DlArgs.PathArg(@"C:\A$$AP 100% it's $$ x"));
            Check("playlist numbers go to the file, not to its folder", Naming.Numbered("%(uploader)s/%(title)s.%(ext)s", "01 - ") == "%(uploader)s/01 - %(title)s.%(ext)s" && Naming.Numbered("%(a/b)s.%(ext)s", "01 - ") == "01 - %(a/b)s.%(ext)s");
            Conf.S.H("Download")["Template"] = "%(uploader)s/%(title)s"; Check("a file name without an ending gets one", Conf.Template == "%(uploader)s/%(title)s.%(ext)s"); Conf.S.H("Download")["Template"] = "";

            Hash d = Conf.S.H("Download"); string home = @"D:\Videos";
            d["SiteFolders"] = true;
            Func<string, string, string> sf = (f, u) => Downloads.SiteFolder(f, home, u);
            Check("a folder per site", sf(home, "https://youtu.be/x") == @"D:\Videos\YouTube" && sf(@"D:\Videos\My list", "https://youtu.be/x") == @"D:\Videos\YouTube\My list" && sf(@"D:\Videos\YouTube\My list", "https://youtu.be/x") == @"D:\Videos\YouTube\My list" && sf(@"E:\Else", "https://youtu.be/x") == @"E:\Else" && Downloads.SiteFolder("D:\\", "D:\\", "https://vimeo.com/1") == @"D:\Vimeo");
            d["SiteFolders"] = false;
            Check("site folders off", sf(home, "https://youtu.be/x") == home);
        }

        static void EngineErrors()
        {
            Section("engine: messages");
            Func<string, string> f = YtInfo.FriendlyError;
            Check("no internet", f("ERROR: [generic] x: Unable to download webpage: Failed to resolve 'a.b' ([Errno 11001] getaddrinfo failed)").Contains("internet connection"));
            Check("disk full", f("ERROR: unable to write data: [Errno 28] No space left on device").Contains("drive is full"));
            string old = YtInfo.LastError("Usage: yt-dlp.exe [OPTIONS]\n\nyt-dlp.exe: error: no such option: --js-runtimes\n");
            Check("an old yt-dlp is named as the cause", old == "ERROR: no such option: --js-runtimes" && f(old).Contains("too old"), f(old));
            Conf.S.H("Advanced")["ExtraYtdlp"] = "--bad-option 3";
            Check("a typo in the extra arguments is named as the cause", f("ERROR: no such option: --bad-option").Contains("Extra yt-dlp arguments"));
            Conf.S.H("Advanced")["ExtraYtdlp"] = "";
            Check("a page message isn't mistaken for an age limit", !f("ERROR: [x] 1: This webpage is restricted").Contains("Age-restricted") && f("ERROR: [youtube] x: Sign in to confirm your age. This video may be inappropriate for some users.").Contains("Age-restricted"));
            string joined = string.Join("\n", new[] { "http error 403", "http error 429", "ffmpeg not found", "no supported javascript runtime", "login required", "unable to extract x; please report this issue on https://github.com/yt-dlp/yt-dlp/issues", "[TikTok] 1: blocked", "drm protected" }.Select(x => f("ERROR: " + x)));
            Check("no message points to a page that doesn't exist", !joined.Contains("Settings › Tools") && !joined.Contains("github.com"), null);
            Check("what is retried", Downloads.Transient("ERROR: unable to download video data: HTTP Error 403: Forbidden") && Downloads.Transient("ERROR: Read timed out.") && !Downloads.Transient("ERROR: unable to download video data: HTTP Error 404: Not Found") && !Downloads.Transient("ERROR: Private video"));
            Check("yt-dlp versions", Tools.VersionDate("2026.12.12") == new DateTime(2026, 12, 12) && Tools.VersionDate("2026.12.12.233031").Day == 12 && Tools.VersionDate("Python 3.11") == DateTime.MinValue);
            Check("a wrong or old yt-dlp is noticed", Tools.Diagnose("hello", DateTime.Now) != null && Tools.Diagnose("2025.01.01", new DateTime(2026, 1, 1)).Contains("months old") && Tools.Diagnose("2026.12.12", new DateTime(2026, 12, 25)) == null);
            string deno = Tools.Deno, node = Tools.Node, bun = Tools.Bun, ver = Tools.YtDlpVersion;
            Tools.Deno = Tools.Bun = null; Tools.Node = @"C:\none\node.exe"; Tools.YtDlpVersion = "2025.06.30";
            bool omitted = Tools.JsRuntimeArgs().Count == 0; Tools.YtDlpVersion = "2026.12.12";
            Check("the JavaScript option is only given to versions that know it", omitted && Tools.JsRuntimeArgs().LastOrDefault() == (Tools.OnPath("node.exe") ? "node" : @"node:C:\none\node.exe"), string.Join(" ", Tools.JsRuntimeArgs()));
            Tools.Node = null;
            Check("a missing JavaScript runtime is explained", Tools.JsRuntimeMissing && f("ERROR: [youtube] abc: Requested format is not available").Contains("JavaScript runtime"));
            Tools.Deno = deno; Tools.Node = node; Tools.Bun = bun; Tools.YtDlpVersion = ver;
        }

        static void EngineStore(string dir)
        {
            Section("engine: damaged files");
            string p = Path.Combine(dir, "store.json"), one = Json.Write(new List<object> { new Hash { { "Url", "a}\"{" } }, new Hash { { "Url", "b" }, { "O", new Hash { { "x", 1 } } } }, new Hash { { "Url", "c" } } });
            JsonStore.Write(p, "[]"); JsonStore.Write(p, one);
            Check("list round-trip with a previous copy", JsonStore.Read(p).Count == 3 && File.ReadAllText(p + ".bak") == "[]" && !File.Exists(p + ".tmp"));
            File.Delete(p + ".bak");
            File.WriteAllText(p, one.Substring(0, one.IndexOf("\"c\"")));
            List<object> l = JsonStore.Read(p);
            Check("a cut-off file gives back its complete entries", l.Count == 2 && ((Hash)l[0]).S("Url") == "a}\"{" && File.Exists(Path.Combine(dir, "store.bad.json")), l.Count + " entries");
            JsonStore.Forget(p); File.WriteAllText(p + ".bak", one); File.WriteAllBytes(p, new byte[500]);
            Check("a file of zeros falls back to the previous copy", JsonStore.Read(p).Count == 3);
            File.Delete(p);
            Check("a missing file uses the previous copy", JsonStore.Read(p).Count == 3);
            JsonStore.Forget(p);
            Check("nothing saved yet", JsonStore.Read(p).Count == 0);
            // another program has the file open at the start
            JsonStore.Write(p, one); JsonStore.Patience = 300; bool threw = false, kept = false;
            using (new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.None)) { try { JsonStore.Read(p); } catch (IOException) { threw = true; } }
            try { JsonStore.Write(p, "[]"); } catch (IOException) { kept = true; }
            Check("a list that couldn't be read is never overwritten", threw && kept && JsonStore.Unread(p) && File.ReadAllText(p) == one && JsonStore.Read(p).Count == 3 && !JsonStore.Unread(p));
            FileStream hold = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.None); JsonStore.Patience = 3000;
            ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(400); hold.Dispose(); });
            Check("a file that is locked for a moment is read a little later", JsonStore.Read(p).Count == 3);
            File.Delete(p); JsonStore.Forget(p);
            History.Items.Clear();
            History.Add(new HistoryItem { Title = "x", Url = "https://e.com/1", File = @"C:\a", Date = DateTime.Now }); History.Save(); History.Save();
            History.Clear();
            Check("clearing the history leaves no copy behind", !File.Exists(AppPaths.HistoryFile + ".bak") && !File.ReadAllText(AppPaths.HistoryFile).Contains("e.com"));
            string td = Path.Combine(dir, "thumbs"); Directory.CreateDirectory(td);
            for (int i = 0; i < 6; i++) { string t = Path.Combine(td, i + ".img"); File.WriteAllBytes(t, new byte[1000]); File.SetLastWriteTimeUtc(t, DateTime.UtcNow.AddMinutes(-i)); }
            ThumbCache.Trim(td, 45, 3500);
            Check("the thumbnail cache is capped, newest kept", string.Join("", Directory.GetFiles(td).Select(Path.GetFileNameWithoutExtension).OrderBy(x => x)) == "012");
        }

        static Hash OldJob(string id, string status, DateTime added) { return new Hash { { "Id", id }, { "Url", "https://e.com/" + id }, { "Title", id }, { "Status", status }, { "Folder", @"C:\x" }, { "Options", Conf.DefaultOptions() }, { "Added", added.ToString("o") } }; }
        static string Ids() { return string.Join(" ", Downloads.Jobs.Select(j => j.Id)); }

        static void EngineOldQueue()
        {
            Section("engine: saved queues");
            DateTime t = DateTime.Now.AddHours(-3);
            List<object> old = new List<object> { OldJob("a", "done", t), OldJob("p1", "queued", t.AddMinutes(5)), OldJob("p2", "queued", t.AddMinutes(5).AddMilliseconds(40)), OldJob("p3", "paused", t.AddMinutes(5).AddMilliseconds(90)), OldJob("z", "failed", t.AddMinutes(9)) };
            File.WriteAllText(AppPaths.QueueFile, Json.Write(old));
            Downloads.Jobs.Clear();
            Downloads.Init();
            Check("a queue saved by 1.2 opens newest first, playlists stay together", Ids() == "z p1 p2 p3 a", Ids());
            Check("its starting order is kept", string.Join(" ", Downloads.Jobs.OrderBy(j => j.Order).Select(j => j.Id)) == "a p1 p2 p3 z");
            Check("nothing starts by itself unless asked", Downloads.Jobs.All(j => j.Status != "queued"));
            Downloads.Save();
            string before = Ids();
            Downloads.Jobs.Clear(); Downloads.Init();
            Check("the new order survives saving and loading", Ids() == before && Downloads.Jobs.First(j => j.Id == "a").Order < Downloads.Jobs.First(j => j.Id == "z").Order, Ids());
            Downloads.Jobs.Clear();
            Conf.S.H("General")["ResumeOnStart"] = true;
            List<object> now = new List<object> { OldJob("q", "queued", t), OldJob("p", "paused", t) }; ((Hash)now[0])["Order"] = 4; ((Hash)now[1])["Order"] = 3;
            File.WriteAllText(AppPaths.QueueFile, Json.Write(now));
            Downloads.SetPaused(true); Downloads.Init();
            Check("resume at start: unfinished ones, not those paused by hand", Downloads.Jobs[0].Status == "queued" && Downloads.Jobs[1].Status == "paused");
            Conf.S.H("General")["ResumeOnStart"] = false;
            File.WriteAllText(AppPaths.QueueFile, "[ { \"Id\": \"ok\", \"Url\": \"https://e.com/1\", \"Order\": 1, \"Status\": \"wat\" }, 5, null, { \"Url\": \"\" }, { \"Url\": \"https://e.com/2\", \"Options\": 7 ");
            File.Delete(AppPaths.QueueFile + ".bak");
            Downloads.Jobs.Clear(); Downloads.Init();
            Check("a damaged queue gives back what it can", Downloads.Jobs.Count == 1 && Downloads.Jobs[0].Status == "paused");
            Downloads.Jobs.Clear(); Downloads.SetPaused(false);
        }

        // ------------------------------------------------------------------------------------------------ the queue with a stand-in yt-dlp
        const string FakeSource = @"
using System; using System.IO; using System.Text; using System.Text.RegularExpressions; using System.Threading;
static class P {
  static int Main(string[] a) {
    Console.OutputEncoding = new UTF8Encoding(false);
    if (a.Length > 0 && a[0] == ""--version"") { Console.WriteLine(""2026.12.12""); return 0; }
    string url = a[a.Length - 1], home = """", temp = """", tpl = """", meta = """", done = """", rate = """", what = """"; bool audio = false, subs = false;
    for (int i = 0; i < a.Length - 1; i++) {
      if (a[i] == ""-P"") { if (a[i + 1].StartsWith(""temp:"")) temp = a[i + 1].Substring(5); else if (a[i + 1].IndexOf(':') < 2) home = a[i + 1]; }
      if (a[i] == ""-o"" && !a[i + 1].StartsWith(""chapter:"")) tpl = a[i + 1];
      if (a[i] == ""--print-to-file"") { if (a[i + 1].StartsWith(""video:"")) meta = a[i + 2]; else done = a[i + 2]; }
      if (a[i] == ""-r"") rate = a[i + 1];
      if (a[i] == ""--download-sections"" || a[i] == ""-S"" && a[i + 1].Contains(""res:"")) what += "" "" + a[i + 1];
            if (a[i] == ""-x"") audio = true;
      if (a[i] == ""--write-subs"") subs = true;
    }
    Uri u = new Uri(url); string[] s = Uri.UnescapeDataString(u.AbsolutePath).Trim('/').Split('/'); string act = s[0], title = s[1], id = s.Length > 2 ? s[2] : title;
    string log = Environment.GetEnvironmentVariable(""FAKE_YTDLP"");
    using (Mutex one = new Mutex(false, ""FakeYtdlp"")) { one.WaitOne(); using (FileStream fs = new FileStream(log, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { byte[] b = Encoding.UTF8.GetBytes(title + ""|"" + rate + ""|"" + (Directory.GetFiles(temp).Length > 0 ? ""cont"" : ""new"") + ""\n""); fs.Write(b, 0, b.Length); } one.ReleaseMutex(); }
    int n = 0; string cnt = log + ""."" + id; try { n = int.Parse(File.ReadAllText(cnt)); } catch { } File.WriteAllText(cnt, (n + 1).ToString());
    if (act == ""usage"") { Console.WriteLine(""\nyt-dlp.exe: error: no such option: --js-runtimes""); return 2; }
    if (act == ""gone"") { Console.WriteLine(""ERROR: [x] 1: Private video""); return 1; }
    if (act == ""flaky"" && n < 1) { Console.WriteLine(""ERROR: unable to download video data: HTTP Error 403: Forbidden""); return 1; }
    if (act == ""offline"" && n < 1) { Console.WriteLine(""ERROR: [x] 1: Unable to download webpage: Failed to resolve 'x' ([Errno 11001] getaddrinfo failed)""); return 1; }
    if (act == ""full"" && n < 1) { Console.WriteLine(""ERROR: unable to write data: [Errno 28] No space left on device""); return 1; }
    string name = Regex.Replace(tpl, @""%\(title\)\.\d+[Bs]"", title).Replace(""%(id)s"", id).Replace(""%(ext)s"", audio ? ""mp3"" : ""mp4""), name0 = name.Substring(0, name.Length - 4);
    File.WriteAllText(meta, ""{\""title\"":\"""" + title + ""\"",\""channel\"":\""Chan\"",\""filesize_approx\"":1000,\""id\"":\"""" + id + ""\"",\""format_id\"":\""18\"",\""height\"":720,\""ext\"":\""webm\"",\""filename\"":\"""" + Path.Combine(home, name0 + "".webm"").Replace(""\\"", ""\\\\"") + ""\""}\n"", new UTF8Encoding(false));
    if (act == ""nosubs"") { Console.WriteLine(""[info] There are no subtitles for the requested languages""); return 0; }
    string file = Path.Combine(home, name);
    if (File.Exists(file)) Console.WriteLine(""[download] "" + file + "" has already been downloaded"");
    else {
      string part = Path.Combine(temp, name + "".part""); Directory.CreateDirectory(Path.GetDirectoryName(part)); File.AppendAllText(part, ""x"");
      Console.WriteLine(""[download] Destination: "" + Path.Combine(temp, name));
      int steps = act == ""slow"" ? 400 : 2;
      for (int i = 1; i <= steps; i++) { Console.WriteLine(""SOURDOH|downloading|"" + (i * 1000 / steps) + ""|1000|NA|500|1|NA|NA|h264|aac""); if (act == ""slow"") Thread.Sleep(50); }
      Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllText(file, id + what); File.Delete(part);
      if (subs) File.WriteAllText(file.Substring(0, file.Length - 4) + "".en.srt"", id);
    }
    File.AppendAllText(done, ""\"""" + file.Replace(""\\"", ""\\\\"") + ""\""\n"", new UTF8Encoding(false));
    return 0;
  }
}";

        static string BuildFakeYtdlp(string dir)
        {
            string exe = Path.Combine(dir, "fake", "yt-dlp.exe"); Directory.CreateDirectory(Path.GetDirectoryName(exe));
            using (Microsoft.CSharp.CSharpCodeProvider cs = new Microsoft.CSharp.CSharpCodeProvider())
            {
                var r = cs.CompileAssemblyFromSource(new System.CodeDom.Compiler.CompilerParameters(new[] { "System.dll" }, exe) { GenerateExecutable = true }, FakeSource);
                Check("stand-in for yt-dlp compiled", !r.Errors.HasErrors && File.Exists(exe), r.Errors.Count > 0 ? r.Errors[0].ToString() : null);
                return r.Errors.HasErrors ? null : exe;
            }
        }

        static string _fakeLog;
        static void FakeLog(string dir, string name) { _fakeLog = Path.Combine(dir, name + ".log"); foreach (string f in Directory.GetFiles(dir, name + ".log*")) File.Delete(f); Environment.SetEnvironmentVariable("FAKE_YTDLP", _fakeLog); }
        static List<string[]> Starts() { try { using (StreamReader r = new StreamReader(new FileStream(_fakeLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))) return r.ReadToEnd().Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('|')).ToList(); } catch { return new List<string[]>(); } }
        static string StartedTitles() { return string.Join(" ", Starts().Select(s => s[0])); }
        static DlJob Fake(string path, string folder = null, bool start = true, Hash o = null) { return Downloads.Add("https://fake.test/" + path, o ?? Conf.DefaultOptions(), "test", null, folder, null, start); }
        static string Titles() { return string.Join(" ", Downloads.Jobs.Select(j => j.Url.Substring(j.Url.LastIndexOf('/') + 1))); }
        static void ClearQueue() { foreach (DlJob j in Downloads.Jobs.ToList()) Downloads.Remove(j); PumpUntil(() => false, 100); }

        static void EngineQueue(string dir)
        {
            Section("engine: queue order");
            string ff = Tools.Ffmpeg; if (ff == null) Tools.Ffmpeg = @"C:\ff\ffmpeg.exe";
            Downloads.Jobs.Clear(); Conf.S.H("Download")["Concurrent"] = 1;
            FakeLog(dir, "order");
            Downloads.SetPaused(true);
            Fake("ok/A");
            Downloads.BeginBatch();
            try { foreach (string x in new[] { "B1", "B2", "B3" }) Fake("ok/" + x); } finally { Downloads.EndBatch(); }
            Fake("ok/C"); DlJob d = Fake("ok/D");
            Check("newest first, a batch keeps its own order", Titles() == "D C B1 B2 B3 A", Titles());
            Check("a paused queue has no other reason to wait", Downloads.HoldReason == null);
            Downloads.StartNext(d);
            Check("start next doesn't move the row", Titles() == "D C B1 B2 B3 A" && d.StatusText == "Next");
            Downloads.SetPaused(false);
            PumpUntil(() => Downloads.Jobs.All(j => j.Finishedish), 30000);
            Check("started first come, first served, after the one put first", StartedTitles() == "D A B1 B2 B3 C", StartedTitles());
            Check("all done, with title, channel, file and history", Downloads.Jobs.All(j => j.IsDone && j.Channel == "Chan" && File.Exists(j.OutputFile)) && History.Items.Count == 6, string.Join(" ", Downloads.Jobs.Select(j => j.Status + ":" + j.Error)));
            Check("no temporary folders left", Directory.GetDirectories(Conf.S.H("Download").S("Folder"), ".sourdoh-tmp-*").Length == 0);
            ClearQueue();

            Downloads.SetPaused(true);
            DlJob m1 = Fake("ok/M1"), m2 = Fake("ok/M2");
            Downloads.Move(m1, -1);
            Check("moving a row moves its turn too", Titles() == "M1 M2" && m2.Order < m1.Order);
            DlJob dup = Fake("ok/M2?utm_source=x"), other = Fake("ok/M2", Path.Combine(dir, "other"));
            Check("the same link is added once, another folder is no duplicate", dup == m2 && other != m2 && Downloads.Jobs.Count == 3);
            ClearQueue();

            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew(); int changes = 0; Action count = () => changes++;
            Downloads.Changed += count;
            Downloads.BeginBatch();
            try { for (int i = 1; i <= 1500; i++) Fake("ok/n" + i); } finally { Downloads.EndBatch(); }
            Downloads.Changed -= count;
            long add = sw.ElapsedMilliseconds; sw.Restart(); Downloads.Save(); long save = sw.ElapsedMilliseconds;
            Check("1,500 entries at once", Downloads.Jobs.Count == 1500 && Downloads.Jobs[0].Url.EndsWith("/n1") && changes == 1 && add < 3000, "added in " + add + " ms, saved in " + save + " ms, " + changes + " screen update");
            Downloads.Jobs.Clear(); Downloads.Init();
            Check("nothing unfinished is dropped when saving", Downloads.Jobs.Count == 1500 && Downloads.Jobs[1499].Url.EndsWith("/n1500"));
            Downloads.Jobs.Clear(); Downloads.SetPaused(false);

            Section("engine: failures");
            FakeLog(dir, "fail");
            Conf.S.H("Download")["Concurrent"] = 4;
            DlJob flaky = Fake("flaky/F"), gone = Fake("gone/G"), usage = Fake("usage/U");
            Hash so = Conf.DefaultOptions(); so["Mode"] = "subs";
            DlJob nosubs = Fake("nosubs/S", null, true, so);
            PumpUntil(() => Downloads.Jobs.All(j => j.Finishedish), 30000);
            Check("a refused stream is tried again", flaky.IsDone && Starts().Count(s => s[0] == "F") == 2, flaky.Status + " " + flaky.Error);
            Check("a private video fails once, with a reason", gone.Status == "failed" && gone.Error.Contains("private") && Starts().Count(s => s[0] == "G") == 1, gone.Error);
            Check("an outdated yt-dlp gives a readable error", usage.Status == "failed" && usage.Error.Contains("Updates & tools"), usage.Error);
            Check("no subtitles is said, not called done", nosubs.Status == "failed" && nosubs.Error.Contains("no subtitles"), nosubs.Error);
            ClearQueue();

            DlJob jp = Fake("ok/日本語のとても長い動画タイトル ünï – “q”", Path.Combine(dir, "名前"));
            PumpUntil(() => jp.Finishedish, 15000);
            Check("non-Latin titles and folders", jp.IsDone && File.Exists(jp.OutputFile) && jp.Title.StartsWith("日本語"), jp.OutputFile + " " + jp.Error);
            DlJob bad = Fake("ok/X", dir + "\\a|b");
            PumpUntil(() => bad.Finishedish, 15000);
            Check("a folder that can't be made", bad.Status == "failed" && bad.Error.Contains("folder"), bad.Error);
            ClearQueue();

            FakeLog(dir, "pause");
            DlJob slow = Fake("slow/P");
            PumpUntil(() => slow.Progress > 3, 15000);
            Check("status says it's downloading", slow.StatusText == "Downloading", slow.StatusText);
            Downloads.Pause(slow); PumpUntil(() => slow.Status == "paused", 10000);
            Check("pause keeps the partial file", slow.Status == "paused" && Directory.Exists(slow.TempDir) && Directory.GetFiles(slow.TempDir).Length == 1);
            Downloads.Resume(slow); PumpUntil(() => Starts().Count == 2, 15000);
            Check("resume continues in the same folder", Starts().Count == 2 && Starts()[1][2] == "cont");
            PumpUntil(() => slow.Progress > 3, 15000);
            Downloads.Cancel(slow); PumpUntil(() => slow.Status == "cancelled", 10000); PumpUntil(() => !Directory.Exists(slow.TempDir), 5000);
            Check("cancel removes the partial files", slow.Status == "cancelled" && !Directory.Exists(slow.TempDir));
            Conf.S.H("Download")["DeletePartial"] = false;
            Downloads.Retry(slow); PumpUntil(() => slow.Progress > 3 && slow.Status == "running", 15000);
            Downloads.Cancel(slow); PumpUntil(() => slow.Status == "cancelled", 10000); PumpUntil(() => false, 300);
            Check("or keeps them when told to", Directory.Exists(slow.TempDir));
            Conf.S.H("Download")["DeletePartial"] = true;
            Downloads.ClearFinished(); PumpUntil(() => !Directory.Exists(slow.TempDir), 5000);
            Check("clearing the list removes them", Downloads.Jobs.Count == 0 && !Directory.Exists(slow.TempDir));
            Tools.Ffmpeg = ff;
        }

        static void EngineHolds(string dir)
        {
            Section("engine: reasons to wait");
            string ff = Tools.Ffmpeg, yt = Tools.YtDlp; Tools.Ffmpeg = ff ?? @"C:\ff\ffmpeg.exe";
            Hash d = Conf.S.H("Download"); d["Concurrent"] = 1;
            FakeLog(dir, "hold");
            Tools.YtDlp = null;
            DlJob a = Fake("ok/H1");
            Check("without yt-dlp the queue waits and says why", a.Status == "queued" && Downloads.HoldReason == Tools.MissingYtDlp && a.Info == Tools.MissingYtDlp, Downloads.HoldReason);
            Tools.YtDlp = yt; Downloads.Pump(); PumpUntil(() => a.Finishedish, 10000);
            Check("and goes on once it's there", a.IsDone && Downloads.HoldReason == null);

            Tools.Ffmpeg = null; a = Fake("ok/H2");
            Check("the same for FFmpeg", a.Status == "queued" && Downloads.HoldReason.StartsWith("FFmpeg is missing"));
            Tools.Ffmpeg = ff ?? @"C:\ff\ffmpeg.exe"; Downloads.Pump(); PumpUntil(() => a.Finishedish, 10000);

            d["QuietOn"] = true; d["QuietFrom"] = "01:00"; d["QuietTo"] = "07:00"; d["QuietLimit"] = "";
            DateTime day = DateTime.Today; QuietHours.Clock = () => day.AddHours(12);
            a = Fake("ok/Q1"); DlJob b = Fake("ok/Q2");
            Check("quiet hours hold the queue", a.Status == "queued" && Downloads.HoldReason == "Waiting for quiet hours (01:00)" && a.StatusText == "Waiting", Downloads.HoldReason);
            double prog; Check("the summary says waiting", Downloads.Summary(out prog) == "2 waiting");
            Downloads.StartNow(b); PumpUntil(() => b.Finishedish, 10000);
            Check("one can be started anyway", b.IsDone && a.Status == "queued");
            QuietHours.Clock = () => day.AddHours(1); Downloads.Recheck(); PumpUntil(() => a.Finishedish, 10000);
            Check("the window opens and the queue starts", a.IsDone && Downloads.HoldReason == null);
            a = Fake("slow/Q3"); PumpUntil(() => a.Progress > 2, 10000);
            QuietHours.Clock = () => day.AddHours(8); Downloads.Recheck(); PumpUntil(() => false, 400);
            Check("a running download may finish when the window closes", a.Status == "running" && a.StopReason == null);
            d["QuietLimit"] = "500K"; Downloads.Recheck(); PumpUntil(() => Starts().Count(s => s[0] == "Q3") == 2, 10000);
            Check("with a limit it goes on slower, from its partial file", Starts().Last()[1] == "500K" && Starts().Last()[2] == "cont", string.Join("|", Starts().Last()));
            PumpUntil(() => a.StatusText == "Downloading", 10000);
            QuietHours.Clock = () => day.AddHours(2); Downloads.Recheck(); PumpUntil(() => Starts().Count(s => s[0] == "Q3") == 3, 10000);
            Check("and back to full speed when the window opens", Starts().Last()[1] == "" && Starts().Last()[0] == "Q3");
            d["QuietOn"] = false; d["QuietLimit"] = ""; QuietHours.Clock = () => DateTime.Now;

            PumpUntil(() => a.StatusText == "Downloading", 10000);
            d["MinFreeGB"] = 5; long free = 4L << 30; Downloads.FreeSpace = p => free; Downloads.DriveKind = p => DriveType.Fixed;
            Downloads.Recheck(); PumpUntil(() => a.Status == "queued", 10000);
            Check("low disk space pauses and explains", a.Status == "queued" && Downloads.HoldReason.StartsWith("Low disk space on ") && Downloads.HoldReason.Contains("the limit is 5 GB"), Downloads.HoldReason);
            free = (5L << 30) + 1000; Downloads.Recheck();
            Check("a few freed bytes don't make it start and stop", a.Status == "queued");
            free = 6L << 30; Downloads.Recheck();
            Check("goes on when there is room", a.Status == "running" && Downloads.HoldReason == null);
            Downloads.Remove(a); PumpUntil(() => !Directory.Exists(a.TempDir), 10000);
            Check("a removed download leaves nothing behind", !Directory.Exists(a.TempDir));
            Downloads.DriveKind = p => DriveType.NoRootDirectory; a = Fake("ok/N1");
            Check("a drive that isn't there", a.Status == "queued" && Downloads.HoldReason.Contains("isn't connected"), Downloads.HoldReason);
            Downloads.DriveKind = p => DriveType.Fixed; Downloads.Pump(); PumpUntil(() => a.Finishedish, 10000);
            d["MinFreeGB"] = 0; free = 100L << 20;
            a = Fake("full/D1"); PumpUntil(() => a.Status == "queued" && Downloads.HoldReason != null, 10000);
            Check("a full drive holds the queue instead of failing it", a.Status == "queued" && Downloads.HoldReason.StartsWith("Low disk space"), a.Status + " " + Downloads.HoldReason);
            free = 50L << 30; PumpUntil(() => { Downloads.Pump(); return a.Finishedish; }, 15000);
            Check("and finishes it later", a.IsDone, a.Status + " " + a.Error);

            bool net = false; Downloads.NetworkUp = () => net;
            a = Fake("offline/O1"); PumpUntil(() => Downloads.HoldReason != null, 10000);
            Check("no internet: wait", a.Status == "queued" && Downloads.HoldReason.StartsWith("No internet connection"), Downloads.HoldReason);
            net = true; Downloads.Recheck(); PumpUntil(() => a.Finishedish, 10000);
            Check("back online: go on", a.IsDone);
            Conf.S.H("Performance")["PauseOnBattery"] = true; bool bat = true; Downloads.OnBattery = () => bat;
            a = Fake("ok/B1"); Check("on battery", a.Status == "queued" && Downloads.HoldReason.Contains("plugged in"));
            bat = false; Downloads.Recheck(); PumpUntil(() => a.Finishedish, 10000);
            Check("plugged in again", a.IsDone);
            Conf.S.H("Performance")["PauseOnBattery"] = false;
            Downloads.DriveKind = root => new DriveInfo(root).DriveType; Downloads.FreeSpace = Native.FreeSpace;
            ClearQueue(); Tools.Ffmpeg = ff;
        }

        static void EngineCollisions(string dir)
        {
            Section("engine: files that are already there");
            string ff = Tools.Ffmpeg; Tools.Ffmpeg = ff ?? @"C:\ff\ffmpeg.exe";
            string f = Path.Combine(dir, "same"); FakeLog(dir, "same"); History.Items.Clear();
            Func<DlJob, DlJob> wait = j => { PumpUntil(() => j.Finishedish, 15000); return j; };
            DlJob a = wait(Fake("ok/Intro/id1", f)), b = wait(Fake("ok/Intro/id2", f));
            Check("two videos with the same title become two files", b.IsDone && b.OutputFile.EndsWith("Intro [id2].mp4") && File.ReadAllText(a.OutputFile) == "id1" && File.ReadAllText(b.OutputFile) == "id2", b.OutputFile);
            Hash o = Conf.DefaultOptions(); o["Quality"] = "720";
            DlJob c = wait(Fake("ok/Intro/id1", f, true, o));
            Check("another quality of the same video too", c.OutputFile.EndsWith("Intro (720p).mp4") && File.Exists(c.OutputFile), c.OutputFile);
            Downloads.ClearFinished();
            DlJob e = wait(Fake("ok/Intro/id1", f));
            Check("the same again is recognised", e.IsDone && e.Info.StartsWith("Already there") && Directory.GetFiles(f).Length == 3, e.Info);
            File.WriteAllText(e.OutputFile, "old"); Downloads.Retry(e); wait(e);
            Check("“download again” fetches a fresh copy", e.IsDone && File.ReadAllText(e.OutputFile) == "id1");
            Conf.S.H("Download")["Overwrite"] = true;
            File.WriteAllText(e.OutputFile, "old"); Downloads.ClearFinished();
            DlJob g = wait(Fake("ok/Intro/id1", f));
            Check("overwrite replaces the file", g.IsDone && File.ReadAllText(g.OutputFile) == "id1");
            Conf.S.H("Download")["Overwrite"] = false;

            // whatever is there stays as it is, also what SOURDOH didn't save
            string q = Path.Combine(dir, "mine"); Directory.CreateDirectory(q); string own = Path.Combine(q, "Clip.mp3"); File.WriteAllText(own, "the user's own");
            Hash mp3 = Conf.DefaultOptions(); mp3["Mode"] = "audio"; File.WriteAllText(Path.Combine(q, "Clip.webm"), "the video");
            DlJob h = wait(Fake("ok/Clip/c1", q, true, mp3));
            Check("a file of the user's with that name is never touched", h.IsDone && h.OutputFile.EndsWith("Clip [c1].mp3") && File.ReadAllText(own) == "the user's own" && File.ReadAllText(Path.Combine(q, "Clip.webm")) == "the video", h.OutputFile);
            Downloads.ClearFinished(); h = wait(Fake("ok/Clip/c1", q, true, mp3));
            Check("a file with a longer name is recognised too", h.IsDone && h.Info.StartsWith("Already there") && h.OutputFile.EndsWith("Clip [c1].mp3"), h.Info);
            File.WriteAllText(h.OutputFile, "old"); Downloads.Retry(h); wait(h);
            Check("“download again” replaces its own file, not the other one", h.OutputFile.EndsWith("Clip [c1].mp3") && File.ReadAllText(h.OutputFile) == "c1" && File.ReadAllText(own) == "the user's own" && Directory.GetFiles(q).Length == 3, h.OutputFile);
            File.WriteAllText(h.OutputFile, "playing");
            using (new FileStream(h.OutputFile, FileMode.Open, FileAccess.Read, FileShare.Read)) { Downloads.Retry(h); wait(h); }
            Check("a file that is being played isn't lost, the new one goes beside it", h.IsDone && File.Exists(h.OutputFile) && Directory.GetFiles(q).Length == 4, h.OutputFile + " " + h.Error);

            Conf.S.H("Download")["Concurrent"] = 4; q = Path.Combine(dir, "together");
            List<DlJob> four = Enumerable.Range(1, 4).Select(i => Fake("slow/Intro/t" + i, q)).ToList(); PumpUntil(() => four.All(x => x.Finishedish), 45000);
            Check("four videos with one title at the same time: four files", four.All(x => x.IsDone && File.Exists(x.OutputFile) && File.ReadAllText(x.OutputFile) == x.Url.Substring(x.Url.LastIndexOf('/') + 1)) && Directory.GetFiles(q).Length == 4, string.Join(", ", Directory.GetFiles(q).Select(Path.GetFileName)));
            Conf.S.H("Download")["Concurrent"] = 1;

            Hash s1 = Conf.DefaultOptions(), s2 = Conf.DefaultOptions(); s1["SectionEnd"] = "1:00"; s2["SectionStart"] = "2:00"; s2["SectionEnd"] = "3:00"; q = Path.Combine(dir, "parts");
            a = wait(Fake("ok/Part/p1", q, true, s1)); b = wait(Fake("ok/Part/p1", q, true, s2)); Downloads.ClearFinished(); c = wait(Fake("ok/Part/p1", q, true, s2));
            Check("two parts of one video are two files", a.OutputFile.EndsWith("Part.mp4") && b.OutputFile.EndsWith("Part [2.00-3.00].mp4") && c.Info.StartsWith("Already there") && c.OutputFile == b.OutputFile, b.OutputFile + " / " + c.Info);

            Hash sub = Conf.DefaultOptions(); sub["WriteSubs"] = true; q = Path.Combine(dir, "subs");
            a = wait(Fake("ok/Film/f1", q, true, sub)); b = wait(Fake("ok/Film/f2", q, true, sub));
            Check("subtitles keep the name of their video", File.Exists(Path.Combine(q, "Film.en.srt")) && File.Exists(Path.Combine(q, "Film [f2].mp4")) && File.ReadAllText(Path.Combine(q, "Film [f2].en.srt")) == "f2", string.Join(", ", Directory.GetFiles(q).Select(Path.GetFileName)));
            a = wait(Fake("ok/Chan/x1", q)); a = wait(Downloads.Add("https://fake.test/ok/Sub/x2", Conf.DefaultOptions(), "test", null, q, "deep/%(title).150B.%(ext)s", true));
            Check("folders in the file name are made", a.OutputFile == Path.Combine(q, "deep", "Sub.mp4") && File.Exists(a.OutputFile), a.OutputFile);
            Check("no temporary folders are left", Directory.GetDirectories(dir, ".sourdoh-tmp-*", SearchOption.AllDirectories).Length == 0);
            ClearQueue(); Tools.Ffmpeg = ff;
        }

        static void EngineExit(string dir)
        {
            Section("engine: closing while downloading");
            string ff = Tools.Ffmpeg; Tools.Ffmpeg = ff ?? @"C:\ff\ffmpeg.exe";
            FakeLog(dir, "exit");
            BrowserLogin.Put("https://fake.test/x", new List<object> { new Hash { { "d", ".fake.test" }, { "p", "/" }, { "n", "SID" }, { "v", "1" } } });
            Conf.S.H("Network")["ExtLogin"] = "always";
            DlJob a = Fake("slow/E1"); DlJob b = Fake("ok/E2");
            PumpUntil(() => a.Progress > 2, 15000);
            string login = a.LoginFile;
            Check("the login is handed over as a file", login != null && File.Exists(login));
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            Downloads.StopAllForExit(); Downloads.Save();
            Check("closing is quick and leaves no login file or process", !File.Exists(login) && a.Proc == null && sw.ElapsedMilliseconds < 3000, sw.ElapsedMilliseconds + " ms");
            Conf.S.H("Network")["ExtLogin"] = "needed"; BrowserLogin.Forget();
            Conf.S.H("General")["ResumeOnStart"] = true;
            PumpUntil(() => false, 300);
            Downloads.Jobs.Clear(); Downloads.Init();
            Check("both are waiting after the next start", Downloads.Jobs.Count == 2 && Downloads.Jobs.All(j => j.Status == "queued"), string.Join(" ", Downloads.Jobs.Select(j => j.Status)));
            Downloads.Pump(); PumpUntil(() => Starts().Count == 2, 10000);
            Check("and the first one goes on where it was", Starts().Count == 2 && Starts()[1][0] == "E1" && Starts()[1][2] == "cont", StartedTitles());
            Conf.S.H("General")["ResumeOnStart"] = false;
            ClearQueue(); Tools.Ffmpeg = ff;
        }

        // ------------------------------------------------------------------------------------------------ installing yt-dlp
        // answers GET requests from a table; "cut" closes the connection halfway, "hang" never answers
        class MiniServer : IDisposable
        {
            readonly TcpListener _l = new TcpListener(IPAddress.Loopback, 0);
            public readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>();
            public string Mode = ""; public int Requests;
            public string Url { get { return "http://127.0.0.1:" + ((IPEndPoint)_l.LocalEndpoint).Port + "/"; } }
            public MiniServer()
            {
                _l.Start();
                new Thread(() => { try { while (true) { TcpClient c = _l.AcceptTcpClient(); ThreadPool.QueueUserWorkItem(_ => Serve(c)); } } catch { } }) { IsBackground = true }.Start();
            }
            void Serve(TcpClient c)
            {
                try
                {
                    using (c)
                    {
                        NetworkStream s = c.GetStream(); StreamReader r = new StreamReader(s, Encoding.ASCII);
                        string first = r.ReadLine(), l, range = null; while (!string.IsNullOrEmpty(l = r.ReadLine())) if (l.StartsWith("Range: bytes=", StringComparison.OrdinalIgnoreCase)) range = l.Substring(13);
                        Interlocked.Increment(ref Requests);
                        string[] q = first.Split(' '); string path = q[1].TrimStart('/').Split('?')[0];
                        if (Mode == "hang") { Thread.Sleep(20000); return; }
                        byte[] b; bool ok = Files.TryGetValue(path, out b); if (!ok) b = new byte[0];
                        int from = 0; if (ok && range != null) int.TryParse(range.Split('-')[0], out from);
                        string type = path.EndsWith(".mp3") ? "audio/mpeg" : path.EndsWith(".mp4") || path.EndsWith(".m4a") ? "video/mp4" : path.EndsWith(".webm") ? "video/webm" : "application/octet-stream";
                        string head = "HTTP/1.1 " + (!ok ? "404 Not Found" : range != null ? "206 Partial Content" : "200 OK") + "\r\nContent-Type: " + type + "\r\nAccept-Ranges: bytes\r\n" + (ok && range != null ? "Content-Range: bytes " + from + "-" + (b.Length - 1) + "/" + b.Length + "\r\n" : "") + "Content-Length: " + (b.Length - from) + "\r\nConnection: close\r\n\r\n";
                        byte[] h = Encoding.ASCII.GetBytes(head); s.Write(h, 0, h.Length);
                        if (q[0] != "HEAD") s.Write(b, from, Mode == "cut" && b.Length > 5000 ? (b.Length - from) / 2 : b.Length - from);
                        s.Flush();
                    }
                }
                catch { }
            }
            public void Dispose() { _l.Stop(); }
        }

        static void EngineInstall(string dir, string fake)
        {
            Section("engine: installing yt-dlp");
            if (fake == null) return;
            string data = AppPaths.Data, src = Tools.YtDlpSource; AppPaths.Data = Path.Combine(dir, "data"); Directory.CreateDirectory(AppPaths.Data);
            string dest = Path.Combine(AppPaths.Data, "bin", "yt-dlp.exe"), asset = Environment.Is64BitOperatingSystem ? "yt-dlp.exe" : "yt-dlp_x86.exe";
            object ownPath = Conf.S.H("Tools")["YtDlp"];
            using (MiniServer web = new MiniServer())
            {
                try
                {
                    Tools.YtDlpSource = web.Url;
                    byte[] exe = File.ReadAllBytes(fake); Array.Resize(ref exe, 3000000);   // padded, so progress is reported in steps
                    string sum; using (SHA256 sha = SHA256.Create()) sum = BitConverter.ToString(sha.ComputeHash(exe)).Replace("-", "").ToLowerInvariant();
                    string sums = new string('0', 64) + "  yt-dlp\n" + sum + "  " + asset + "\n" + new string('1', 64) + "  yt-dlp.exe.other\n";
                    List<string> said = new List<string>(); Action<string> say = s => { lock (said) said.Add(s); };
                    web.Files[asset] = exe; web.Files["SHA2-256SUMS"] = Encoding.ASCII.GetBytes(sums.Replace(sum, new string('a', 64)));
                    bool ok = OnWorker(() => Tools.DownloadYtdlp(say), 30000);
                    Check("a file that doesn't match its checksum is refused", !ok && Tools.DownloadError.Contains("checksum") && !File.Exists(dest) && !File.Exists(dest + ".download"), Tools.DownloadError);
                    web.Files["SHA2-256SUMS"] = Encoding.ASCII.GetBytes(sums); web.Mode = "cut";
                    ok = OnWorker(() => Tools.DownloadYtdlp(say), 30000);
                    Check("a broken connection is noticed", !ok && Tools.DownloadError.Length > 0 && !File.Exists(dest) && !File.Exists(dest + ".download"), Tools.DownloadError);
                    web.Mode = "hang"; bool stop = false; System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                    new Timer(_ => stop = true, null, 500, Timeout.Infinite);
                    ok = OnWorker(() => Tools.DownloadYtdlp(say, () => stop), 30000);
                    Check("cancel works while the server is silent", !ok && Tools.DownloadError == "" && sw.ElapsedMilliseconds < 4000, sw.ElapsedMilliseconds + " ms");
                    web.Mode = ""; web.Files.Remove(asset);
                    ok = OnWorker(() => Tools.DownloadYtdlp(say), 30000);
                    Check("a server error is explained", !ok && Tools.DownloadError.Contains("404"), Tools.DownloadError);
                    web.Files[asset] = exe; lock (said) said.Clear();
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)); File.WriteAllText(dest, "broken old copy");
                    ok = OnWorker(() => Tools.DownloadYtdlp(say), 30000);
                    Check("yt-dlp is installed, checked and used", ok && File.Exists(dest) && new FileInfo(dest).Length == exe.Length && Tools.YtDlpVersion == "2026.12.12" && Tools.YtDlpProblem == null, Tools.DownloadError + " " + Tools.YtDlpVersion);
                    lock (said) Check("with progress on the way", said.Count(s => s.Contains("%")) >= 5 && said.Last().Contains("saved to"), string.Join(" · ", said.Take(6)));
                    Check("TLS 1.2 or newer", ServicePointManager.SecurityProtocol == 0 || (ServicePointManager.SecurityProtocol & SecurityProtocolType.Tls12) != 0);
                    Conf.S.H("Network")["Proxy"] = "user:p%40ss@10.0.0.1:8080";
                    WebProxy px = Net.Request(web.Url, "x").Proxy as WebProxy;
                    Check("the proxy setting is used", px != null && px.Address.ToString() == "http://10.0.0.1:8080/" && ((NetworkCredential)px.Credentials).Password == "p@ss");
                    Conf.S.H("Network")["Proxy"] = "";
                    Check("update errors in plain words", Tools.UpdateError("ERROR: You installed yt-dlp with pip", 100).Contains("pip") && Tools.UpdateError("ERROR: Unable to write to C:\\x; try running as administrator", 100).Contains("replacing") && Tools.UpdateError(null, 3).Contains("3"));
                }
                finally { AppPaths.Data = data; Tools.YtDlpSource = src; Conf.S.H("Tools")["YtDlp"] = ownPath; Conf.S.H("Network")["Proxy"] = ""; }
            }
        }

        // ------------------------------------------------------------------------------------------------ the real yt-dlp against a local server
        static void EngineReal(string dir)
        {
            Section("engine: the real yt-dlp, local files");
            Tools.LoadVersionsAsync();
            string src = Path.Combine(dir, "media"), dl = Path.Combine(dir, "real"); Directory.CreateDirectory(src);
            string meta = Path.Combine(src, "ch.txt");
            File.WriteAllText(meta, ";FFMETADATA1\n[CHAPTER]\nTIMEBASE=1/1\nSTART=0\nEND=4\ntitle=One\n[CHAPTER]\nTIMEBASE=1/1\nSTART=4\nEND=8\ntitle=Two\n");
            string quiet = Ff(src, "quiet.mp3", "-f", "lavfi", "-i", "sine=f=440:d=6", "-af", "volume=-20dB", "-c:a", "libmp3lame", "-b:a", "128k");
            string web = Ff(src, "clip.webm", "-f", "lavfi", "-i", "testsrc2=s=320x180:r=25:d=8", "-f", "lavfi", "-i", "sine=f=330:d=8", "-af", "volume=-20dB", "-c:v", "libvpx", "-deadline", "realtime", "-c:a", "libopus", "-shortest");
            Conf.S.H("Download")["Concurrent"] = 4; History.Items.Clear();
            using (MiniServer s = new MiniServer())
            {
                foreach (string f in new[] { quiet, web }) s.Files[Path.GetFileName(f)] = File.ReadAllBytes(f);
                Hash v = Conf.DefaultOptions(), mp3 = Conf.DefaultOptions(); mp3["Mode"] = "audio"; mp3["AudioFormat"] = "mp3"; mp3["Normalize"] = true;
                Hash split = Conf.DefaultOptions(); split["SplitChapters"] = true;
                Hash opus = Conf.DefaultOptions(); opus["Mode"] = "audio"; opus["AudioFormat"] = "opus"; opus["Normalize"] = true;
                DlJob a = Downloads.Add(s.Url + "clip.webm", v, "webm", null, Path.Combine(dl, "a"), null, true), b = Downloads.Add(s.Url + "quiet.mp3", mp3, "mp3 same", null, Path.Combine(dl, "b"), null, true),
                      c = Downloads.Add(s.Url + "clip.webm", mp3, "mp3 conv", null, Path.Combine(dl, "c"), null, true), d = Downloads.Add(s.Url + "clip.webm", split, "split", null, Path.Combine(dl, "d"), null, true),
                      e = Downloads.Add(s.Url + "clip.webm", opus, "opus", null, Path.Combine(dl, "e"), null, true), g = Downloads.Add(s.Url + "missing.webm", v, "404", null, Path.Combine(dl, "g"), null, true);
                PumpUntil(() => Downloads.Jobs.All(j => j.Finishedish), 120000);
                Func<DlJob, string> say = j => j.Status + " · " + Path.GetFileName(j.OutputFile) + " · " + j.Info + " · " + j.Error.Replace("\n", " / ");
                Check("a WebM download", a.IsDone && File.Exists(a.OutputFile) && a.Error.Length == 0, say(a));
                Check("even loudness when the file already is an MP3", b.IsDone && b.Error.Length == 0 && Loud(b.OutputFile) > Loud(quiet) + 10, say(b) + " · " + U.F(Loud(quiet), "0.0") + " → " + U.F(Loud(b.OutputFile), "0.0") + " LUFS");
                Check("even loudness while converting", c.IsDone && c.Error.Length == 0 && Loud(c.OutputFile) > Loud(web) + 10, say(c) + " · " + U.F(Loud(web), "0.0") + " → " + U.F(Loud(c.OutputFile), "0.0") + " LUFS");
                Check("even loudness when only the container would change", e.IsDone && e.Error.Length == 0 && Loud(e.OutputFile) > Loud(web) + 10, say(e) + " · " + U.F(Loud(e.OutputFile), "0.0") + " LUFS");
                Check("splitting a video without chapters", d.IsDone && d.Info.StartsWith("No chapters"), say(d));
                string had = a.OutputFile; long len = new FileInfo(had).Length; File.WriteAllText(Path.ChangeExtension(had, ".jpg"), "mine"); File.WriteAllText(Path.ChangeExtension(had, ".webm"), "mine");
                DlJob again = Downloads.Add(s.Url + "clip.webm", mp3, "mp3 of it", null, Path.GetDirectoryName(had), null, true); PumpUntil(() => again.Finishedish, 60000);
                Check("the MP3 of a video that is there already: the video stays", again.IsDone && again.OutputFile.EndsWith(".mp3") && File.Exists(again.OutputFile) && File.Exists(had) && new FileInfo(had).Length == len && File.ReadAllText(Path.ChangeExtension(had, ".jpg")) == "mine" && File.ReadAllText(Path.ChangeExtension(had, ".webm")) == "mine", say(again) + " · " + string.Join(", ", Directory.GetFiles(Path.GetDirectoryName(had)).Select(Path.GetFileName)));
                DlJob twice = Downloads.Add(s.Url + "clip.webm?x=1", mp3, "same name", null, Path.GetDirectoryName(had), null, true); PumpUntil(() => twice.Finishedish, 60000);
                Check("another song with the same name gets its own file", twice.IsDone && twice.OutputFile != again.OutputFile && File.Exists(again.OutputFile) && File.Exists(twice.OutputFile), say(twice));
                Downloads.ClearFinished(); DlJob same = Downloads.Add(s.Url + "clip.webm", mp3, "again", null, Path.GetDirectoryName(had), null, true); PumpUntil(() => same.Finishedish, 60000);
                Check("yt-dlp stops when the file is there already", same.IsDone && same.Info.StartsWith("Already there") && same.OutputFile == again.OutputFile, say(same));
                Check("a missing page fails with a reason", g.Status == "failed" && g.Error.Contains("404"), say(g));
                Check("no temporary folders or job files left", Directory.GetDirectories(dl, ".sourdoh-tmp-*", SearchOption.AllDirectories).Length <= 1 && Directory.GetFiles(Path.Combine(AppPaths.Temp, "jobs")).Length == 0);
                string err; MediaInfo mi = null; string er2 = null;
                mi = OnWorker(() => { MediaInfo m = YtInfo.Fetch(s.Url + "clip.webm", false, null, out err); er2 = err; return m; }, 60000);
                Check("reading a link", mi != null && mi.Formats.Count > 0, mi == null ? er2 : mi.Title);
            }
            ClearQueue();
            // real chapters: yt-dlp takes them from a saved info file, with the same options SOURDOH gives it
            Hash so = Conf.DefaultOptions(); so["SplitChapters"] = true; so["EmbedThumb"] = false; string sd = Path.Combine(dl, "chapters"); Directory.CreateDirectory(sd);
            using (MiniServer s = new MiniServer())
            {
                s.Files["clip.webm"] = File.ReadAllBytes(web);
                string info = Path.Combine(src, "i.info.json");
                File.WriteAllText(info, Json.Write(new Hash { { "id", "x1" }, { "title", "Two parts" }, { "ext", "webm" }, { "url", s.Url + "clip.webm" }, { "extractor", "generic" }, { "extractor_key", "Generic" }, { "webpage_url", s.Url + "clip.webm" }, { "duration", 8 },
                    { "chapters", new List<object> { new Hash { { "start_time", 0 }, { "end_time", 4 }, { "title", "One" } }, new Hash { { "start_time", 4 }, { "end_time", 8 }, { "title", "Two" } } } } }));
                DlJob cj = new DlJob { Url = "x", Options = so, Folder = sd }; sd = cj.OutDir; List<string> args = DlArgs.Build(cj, Path.Combine(src, "m.txt"), Path.Combine(src, "d.txt"));
                args.RemoveRange(args.Count - 2, 2); args.Add("--load-info-json"); args.Add(info);
                RunResult r = OnWorker(() => ChildProc.Run(Tools.YtDlp, args, 60000, null, null, Tools.ChildEnv()), 60000);
                string[] parts = Directory.GetFiles(sd, "*", SearchOption.AllDirectories).Select(x => x.Substring(sd.Length + 1)).OrderBy(x => x).ToArray();
                Check("one file per chapter, in a folder named after the video", r.ExitCode == 0 && parts.Contains(@"Two parts\01 - One.webm") && parts.Contains(@"Two parts\02 - Two.webm") && parts.Contains("Two parts.webm"), string.Join(", ", parts) + " " + YtInfo.LastError(r.StdErr + r.StdOut));
                // embedding must not take (and delete) a picture and subtitles the user saved before
                string cover = Ff(src, "cover.jpg", "-f", "lavfi", "-i", "color=red:s=320x180", "-frames:v", "1"), keep = Path.Combine(dl, "keep"); Directory.CreateDirectory(keep);
                s.Files["cover.jpg"] = File.ReadAllBytes(cover); s.Files["en.srt"] = Encoding.UTF8.GetBytes("1\n00:00:01,000 --> 00:00:03,000\nHello\n");
                foreach (string f in new[] { "Kept.jpg", "Kept.en.srt" }) File.WriteAllText(Path.Combine(keep, f), "mine");
                File.WriteAllText(info, Json.Write(new Hash { { "id", "x2" }, { "title", "Kept" }, { "ext", "webm" }, { "url", s.Url + "clip.webm" }, { "extractor", "generic" }, { "extractor_key", "Generic" }, { "webpage_url", s.Url + "clip.webm" }, { "duration", 8 },
                    { "thumbnails", new List<object> { new Hash { { "id", "0" }, { "url", s.Url + "cover.jpg" } } } }, { "subtitles", new Hash { { "en", new List<object> { new Hash { { "ext", "srt" }, { "url", s.Url + "en.srt" } } } } } } }));
                Hash emb = Conf.DefaultOptions(); emb["Container"] = "mkv"; emb["EmbedThumb"] = true; emb["EmbedSubs"] = true; emb["WriteSubs"] = false;
                DlJob ej = new DlJob { Url = "x", Options = emb, Folder = keep }; args = DlArgs.Build(ej, Path.Combine(src, "m.txt"), Path.Combine(src, "d.txt"));
                args.RemoveRange(args.Count - 2, 2); args.Add("--load-info-json"); args.Add(info);
                r = OnWorker(() => ChildProc.Run(Tools.YtDlp, args, 60000, null, null, Tools.ChildEnv()), 60000);
                string got = OnWorker(() => ChildProc.Run(Tools.Ffprobe, new[] { "-v", "error", "-show_entries", "stream=codec_name", "-of", "csv=p=0", Path.Combine(ej.OutDir, "Kept.mkv") }, 20000).StdOut, 30000);
                Check("a picture and subtitles saved earlier survive embedding", r.ExitCode == 0 && new[] { "Kept.jpg", "Kept.en.srt" }.All(f => File.Exists(Path.Combine(keep, f)) && File.ReadAllText(Path.Combine(keep, f)) == "mine") && got.Contains("mjpeg") && got.Contains("subrip"),
                      string.Join(", ", Directory.GetFiles(keep, "*", SearchOption.AllDirectories).Select(Path.GetFileName)) + " · " + got.Replace("\r\n", " ") + " · " + U.Trunc(r.StdErr, 300));
            }
        }

        // integrated loudness in LUFS
        static double Loud(string file)
        {
            if (string.IsNullOrEmpty(file) || !File.Exists(file)) return -99;
            RunResult r = ChildProc.Run(Tools.Ffmpeg, new[] { "-hide_banner", "-nostdin", "-i", file, "-af", "ebur128", "-f", "null", "NUL" }, 30000);
            var m = System.Text.RegularExpressions.Regex.Matches(r.StdErr, @"I:\s+(-?[\d.]+) LUFS");
            return m.Count == 0 ? -99 : U.ToNum(m[m.Count - 1].Groups[1].Value, -99);
        }
    }
}
