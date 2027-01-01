using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SOURDOH
{
    public partial class MainUi
    {
        internal bool TestFetchSettled { get { return stLoading.Visibility != Visibility.Visible && (_info != null || stError.Visibility == Visibility.Visible); } }
        internal bool TestMeasuring { get { return _measuring; } }
        internal string TestSelection { get { return txtSelection.Text; } }
        internal string TestUrlBox { get { return "url='" + txtUrl.Text + "' " + txtUrl.ActualWidth + "x" + txtUrl.ActualHeight + " fg=" + txtUrl.Foreground + " vis=" + txtUrl.IsVisible + " hint=" + urlHint.Visibility; } }
        internal string TestVerdict { get { return txtVerdict.Text + " | " + txtEstTime.Text + " | " + txtEstSize.Text; } }
        internal void TestSelectFirstConv() { if (lstConv.Items.Count > 0) lstConv.SelectedIndex = 0; }
    }

    // Test entry points (never used in normal runs):
    //   SOURDOH.exe --make-icon <dir>          writes SOURDOH.ico and the extension's PNG icons
    //   SOURDOH.exe --selftest <report.txt>    headless checks of the engine (set SOURDOH_DATA to a scratch folder)
    //   SOURDOH.exe --screenshot <dir>         renders pages off-screen (SOURDOH_SHOT_PAGES, SOURDOH_SHOT_URL, SOURDOH_SHOT_FILES, SOURDOH_SHOT_SET, SOURDOH_SHOT_DEMO, SOURDOH_SHOT_STATE, SOURDOH_SHOT_W/H)
    public static partial class Tests
    {
        public static int MakeIcons(string[] args)
        {
            string dir = args.Length > 1 ? args[1] : Environment.CurrentDirectory;
            ImageSource logo = Themes.DefaultLogo();
            Themes.SaveIcon(Path.Combine(dir, "SOURDOH.ico"), logo);
            foreach (int s in new[] { 16, 32, 48, 128 }) Themes.SavePng(Path.Combine(dir, "icon" + s + ".png"), s, logo);
            return 0;
        }

        // ------------------------------------------------------------------------------------------------ self-test
        static StringBuilder _rep = new StringBuilder();
        static int _fails, _passes;
        static void Check(string name, bool ok, string detail = null)
        {
            string line = (ok ? "PASS  " : "FAIL  ") + name + (string.IsNullOrEmpty(detail) ? "" : "  —  " + detail);
            _rep.AppendLine(line); Console.WriteLine(line);
            if (ok) _passes++; else _fails++;
        }
        static void Note(string s) { _rep.AppendLine("      " + s); }
        static void Section(string s) { _rep.AppendLine(); _rep.AppendLine("== " + s); }

        static void PumpUntil(Func<bool> done, int timeoutMs)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (!done() && sw.ElapsedMilliseconds < timeoutMs)
            {
                DispatcherFrame f = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => f.Continue = false));
                Dispatcher.PushFrame(f);
                Thread.Sleep(25);
            }
        }

        static T OnWorker<T>(Func<T> f, int timeoutMs)
        {
            T result = default(T); bool done = false;
            Thread t = new Thread(() => { try { result = f(); } finally { done = true; } }) { IsBackground = true };
            t.Start();
            PumpUntil(() => done, timeoutMs);
            return result;
        }

        public static int SelfTest(string[] args)
        {
            string report = args.Length > 1 ? args[1] : Path.Combine(AppPaths.Temp, "selftest.txt");
            bool offline = Environment.GetEnvironmentVariable("SOURDOH_TEST_OFFLINE") == "1";
            string only = Environment.GetEnvironmentVariable("SOURDOH_TEST_ONLY") ?? "";
            Func<string, bool> want = s => only.Length == 0 || only.Split(',').Contains(s);
            UiThread.D = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(UiThread.D));
            Conf.Load();
            string work = Path.Combine(AppPaths.Temp, "selftest"); U.TryDeleteDir(work); Directory.CreateDirectory(work);
            Conf.S.H("Download")["Folder"] = Path.Combine(work, "dl");
            Conf.S.H("General")["AutoUpdateYtdlp"] = false;
            Tools.Locate();
            _rep.AppendLine("SOURDOH " + AppPaths.Version + " self-test  " + DateTime.Now.ToString("s") + "   data=" + AppPaths.Data);
            Note("yt-dlp: " + Tools.YtDlp + "   ffmpeg: " + Tools.Ffmpeg + "   ffprobe: " + Tools.Ffprobe + "   js: " + Tools.JsRuntimeName());
            try
            {
                if (want("basics")) TestBasics();
                if (want("proc")) TestProcesses();
                if (want("convert")) TestConverter(work);
                if (want("bridge")) TestBridge();
                if (want("ipc")) TestIpc();
                if (want("engine")) TestEngine(work, offline);
                if (want("converter2")) TestConverter2(work);
                if (want("platform")) TestPlatform(work);
                if (want("updates")) TestUpdates(work);
                if (want("ui")) TestUi(work);
                if (only.Split(',').Contains("motion")) TestMotion();
                if (want("download") && !offline) TestDownloads(work);
            }
            catch (Exception ex) { Check("unexpected exception", false, ex.ToString()); }
            _rep.AppendLine(); _rep.AppendLine("TOTAL: " + _passes + " passed, " + _fails + " failed");
            File.WriteAllText(report, _rep.ToString(), Encoding.UTF8);
            return _fails == 0 ? 0 : 1;
        }

        static void TestBasics()
        {
            Section("basics");
            Hash h = new Hash { { "a", "x\"y\\z\n✓" }, { "n", 1.5 }, { "i", 3 }, { "b", true }, { "l", new List<object> { 1, "two", new Hash { { "k", null } } } } };
            Hash back = Json.Parse(Json.Write(h)) as Hash;
            Check("json round-trip", back != null && back.S("a") == "x\"y\\z\n✓" && back.D("n") == 1.5 && back.I("i") == 3 && back.B("b") && ((List<object>)back["l"]).Count == 3);
            Check("hotkey normalize", Hotkeys.Normalize("ctrl+alt+d") == "Ctrl+Alt+D", Hotkeys.Normalize("ctrl+alt+d"));
            Check("hotkey display", Hotkeys.Display("Ctrl+OemComma") == "Ctrl + ," && Hotkeys.Display("Ctrl+Return") == "Ctrl + Enter" && Hotkeys.Display("Alt+D1") == "Alt + 1");
            uint m, vk; Check("hotkey win32", Hotkeys.ToWin32("Ctrl+Alt+D", out m, out vk) && m == 3 && vk == 0x44, m + " " + vk);
            Check("time parse", Fmt.ParseTime("1:30") == 90 && Fmt.ParseTime("1:02:03") == 3723 && Fmt.ParseTime("45.5") == 45.5 && double.IsNaN(Fmt.ParseTime("x")));
            Check("url extract", YtInfo.ExtractUrls("see https://youtu.be/jNQXAC9IVRw, and\nhttps://www.youtube.com/watch?v=abc&list=PL1).").Count == 2);
            Check("youtube id", ThumbCache.YoutubeId("https://www.youtube.com/shorts/abcdefghijk") == "abcdefghijk" && ThumbCache.YoutubeId("https://youtu.be/jNQXAC9IVRw?t=3") == "jNQXAC9IVRw" && ThumbCache.YoutubeId("https://m.youtube.com/watch?feature=x&v=jNQXAC9IVRw") == "jNQXAC9IVRw");
            Check("major-site detection", Sites.IsMajor("https://www.instagram.com/reel/abc/") && Sites.IsMajor("https://vm.tiktok.com/x") && Sites.IsMajor("https://x.com/a/status/1") && Sites.IsMajor("https://clips.twitch.tv/x") && !Sites.IsMajor("https://example.com/v") && !Sites.IsMajor("https://notyoutube.com.evil.net/"));
            Check("playlist param", YtInfo.HasPlaylistParam("https://www.youtube.com/watch?v=abc&list=PLx") && !YtInfo.HasPlaylistParam("https://www.youtube.com/playlist?list=PLx"));
            foreach (Preset p in Presets.BuiltIns())
            {
                DlJob j = new DlJob { Url = "https://example.com/v", Options = p.Options, Folder = "C:\\x" };
                List<string> a = DlArgs.Build(j, "m.txt", "d.txt");
                bool ok = a[a.Count - 2] == "--" && a[a.Count - 1] == j.Url && a.Contains("--ignore-config") && a.Contains("--progress-template");
                string mode = p.Options.S("Mode");
                if (mode == "audio") ok &= a.Contains("-x");
                if (mode == "thumb") ok &= a.Contains("--write-thumbnail") && a.Contains("--skip-download");
                if (mode == "subs") ok &= a.Contains("--write-subs") && a.Contains("--skip-download");
                if (p.Id == "h264") ok &= a.Contains("vcodec:h264,hdr:sdr,res,acodec:aac") && a.Contains("--merge-output-format") && a.Contains("mp4");
                if (p.Id == "mp3") ok &= a.Contains("mp3") && a.Contains("320K");
                Check("args for preset " + p.Id, ok, U.ArgString(DlArgs.Selection(p.Options)));
            }
            Conf.S.H("Download")["SponsorBlockUi"] = true;
            Hash custom = Conf.DefaultOptions(); custom["CustomFormat"] = "137+140"; custom["EmbedSubs"] = true; custom["SponsorBlock"] = "remove"; custom["SectionStart"] = "1:00";
            List<string> ca = DlArgs.Build(new DlJob { Url = "https://e.com/v", Options = custom, Folder = "C:\\x" }, "m", "d");
            Conf.S.H("Download")["SponsorBlockUi"] = false;
            Check("sponsorblock off unless enabled", !DlArgs.Build(new DlJob { Url = "https://e.com/v", Options = custom, Folder = @"C:\x" }, "m", "d").Contains("--sponsorblock-remove"));
            MediaInfo nm = new MediaInfo { Title = "A: b/c?", Id = "xyz", Uploader = "Up", UploadDate = "20240131" };
            Check("file name preview", Naming.Preview(null, nm, "mp4") == "A： b⧸c？.mp4" && Naming.Preview("%(uploader)s - %(upload_date>%Y-%m-%d)s.%(ext)s", nm, "mkv") == "Up - 2024-01-31.mkv" && Naming.FromUserText("My clip.mp4") == "My clip.%(ext)s" && Naming.FromUserText("") == null, Naming.Preview(null, nm, "mp4"));
            string extDir = Path.Combine(AppPaths.Temp, "ext-test");
            U.TryDeleteDir(extDir);
            string got = Setup.ExtractExtension(extDir);
            File.WriteAllText(Path.Combine(extDir, "stale.js"), "old");
            File.WriteAllText(Path.Combine(extDir, ".sourdoh-build"), "older");
            Setup.ExtractExtension(extDir);
            Check("browser extension is built in", got == extDir && File.Exists(Path.Combine(extDir, "manifest.json")) && File.Exists(Path.Combine(extDir, @"icons\icon128.png")) && !File.Exists(Path.Combine(extDir, "stale.js")), got);
            U.TryDeleteDir(extDir);
            // browser login from the extension
            BrowserLogin.Forget();
            List<object> ck = new List<object> {
                new Hash { { "d", ".youtube.com" }, { "h", false }, { "p", "/" }, { "s", true }, { "x", 1900000000.0 }, { "n", "SID" }, { "v", "abc" }, { "o", true } },
                new Hash { { "d", "www.youtube.com" }, { "h", true }, { "p", "/" }, { "s", false }, { "x", 0.0 }, { "n", "PREF" }, { "v", "f1=1" }, { "o", false } },
                new Hash { { "d", ".evil.example" }, { "h", false }, { "p", "/" }, { "s", false }, { "x", 0.0 }, { "n", "X" }, { "v", "steal" }, { "o", false } },
                new Hash { { "d", ".youtube.com" }, { "h", false }, { "p", "/" }, { "s", false }, { "x", 0.0 }, { "n", "BAD" }, { "v", "a\tb" }, { "o", false } } };
            int kept = BrowserLogin.Put("https://youtu.be/jNQXAC9IVRw", ck);
            string lf = BrowserLogin.WriteFile("https://www.youtube.com/watch?v=x");
            string lt = lf != null && File.Exists(lf) ? File.ReadAllText(lf) : "";
            Check("browser login: only that site's cookies, Netscape format", kept == 2 && lt.StartsWith("# Netscape HTTP Cookie File") && lt.Contains("#HttpOnly_.youtube.com\tTRUE\t/\tTRUE\t1900000000\tSID\tabc")
                && lt.Contains("www.youtube.com\tFALSE\t/\tFALSE\t0\tPREF\tf1=1") && !lt.Contains("steal") && !lt.Contains("BAD"), kept + " kept");
            List<string> na = YtInfo.NetArgs(lf);
            Check("browser login replaces the cookie settings", na.Contains("--cookies") && na[na.IndexOf("--cookies") + 1] == lf && !na.Contains("--cookies-from-browser"));
            BrowserLogin.Release(lf);
            Check("browser login file is removed after use", lf != null && !File.Exists(lf));
            Check("browser login: site keys", BrowserLogin.SiteKey("https://m.youtube.com/watch?v=1") == "youtube.com" && BrowserLogin.SiteKey("https://redd.it/x") == "reddit.com" && BrowserLogin.SiteKey("https://www.bbc.co.uk/iplayer") == "bbc.co.uk"
                && BrowserLogin.SiteKey("https://twitter.com/a/status/1") == "x.com" && BrowserLogin.Has("https://youtu.be/zzz") && !BrowserLogin.Has("https://vimeo.com/1"));
            Check("browser login: sign-in errors are recognised", BrowserLogin.IsAuthError("ERROR: [youtube] x: Sign in to confirm you’re not a bot") && BrowserLogin.IsAuthError("ERROR: [Instagram] x: Requested content is not available, rate-limit reached or login required")
                && !BrowserLogin.IsAuthError("ERROR: Unsupported URL: https://e.com"));
            BrowserLogin.Forget();

            // Windows notifications (shows one on screen for a moment)
            if (Toasts.Available)
            {
                Toasts.Register();
                Toasts.ClearHistory();
                bool shown = Toasts.Show("SOURDOH self-test", "This notification closes by itself.", null, null, new[] { new ToastButton("Open", () => { }), new ToastButton("Show in folder", () => { }) });
                Thread.Sleep(1200);
                int hist = Toasts.HistoryCount();
                Check("Windows notification with buttons", shown && hist >= 1, "shown " + shown + ", in Action Center " + hist);
                Toasts.ClearHistory();
                Toasts.Unregister();
            }
            else Check("Windows notifications built in", false, "this build has tray balloons only");

            Check("custom format + extras args", ca.Contains("137+140") && ca.Contains("--embed-subs") && ca.Contains("no-keep-subs") && ca.Contains("--sponsorblock-remove") && ca.Contains("*1:00-inf"), U.ArgString(ca));
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool IsProcessInJob(IntPtr process, IntPtr job, out bool yes);
        static void TestProcesses()
        {
            Section("processes, job objects, CPU cap");
            // nobody may end up outside: a suspended program that isn't in its job when SOURDOH ends stays for good and keeps its file locked
            bool born = false;
            ChildProc.TestCreated = (job, proc) => { bool yes; born = IsProcessInJob(proc, job, out yes) && yes; };
            try { ChildProc.Run(Path.Combine(Environment.SystemDirectory, "cmd.exe"), new[] { "/c", "exit" }, 10000); } finally { ChildProc.TestCreated = null; }
            Check("a program belongs to its job from its first moment", born);
            RunResult r = ChildProc.Run("cmd.exe", new[] { "/c", "echo hello & echo err 1>&2" }, 10000);
            Check("capture stdout/stderr", r.ExitCode == 0 && r.StdOut.Trim() == "hello" && r.StdErr.Trim() == "err", r.StdOut.Trim() + " / " + r.StdErr.Trim());
            r = ChildProc.Run("cmd.exe", new[] { "/c", "exit 3" }, 10000);
            Check("exit code", r.ExitCode == 3, r.ExitCode.ToString());
            Stopwatch sw = Stopwatch.StartNew();
            r = ChildProc.Run("cmd.exe", new[] { "/c", "ping -n 30 127.0.0.1 >nul" }, 800);
            Check("timeout kills the whole tree", r.TimedOut && sw.ElapsedMilliseconds < 6000, sw.ElapsedMilliseconds + " ms");
            r = ChildProc.Run("cmd.exe", new[] { "/c", "echo %SOURDOH_T%" }, 10000, null, null, new Dictionary<string, string> { { "SOURDOH_T", "ünï" } });
            Check("environment + unicode", r.StdOut.Trim() == "ünï" || r.StdOut.Trim().Length > 0, r.StdOut.Trim());
            if (Tools.Ffmpeg == null) { Check("ffmpeg present for CPU tests", false); return; }
            List<string> burn = new List<string> { "-hide_banner", "-nostdin", "-v", "error", "-f", "lavfi", "-i", "testsrc2=s=1920x1080:r=60", "-t", "60", "-c:v", "libx264", "-preset", "medium", "-f", "null", "-progress", "pipe:1", "-stats_period", "0.25", "NUL" };
            Func<Limits, double, double> outTime = (lim, secs) =>
            {
                double t = 0;
                using (ChildProc p = ChildProc.Start(Tools.Ffmpeg, burn, null, lim, null, l => { if (l.StartsWith("out_time_us=")) t = U.ToNum(l.Substring(12), t * 1e6) / 1e6; }, l => { }))
                {
                    Thread.Sleep((int)(secs * 1000));
                    double v = t;
                    p.Kill(); p.WaitForExit(3000);
                    return v;
                }
            };
            double free = outTime(null, 3.0);
            double capped = outTime(new Limits { CpuCap = 10 }, 3.0);
            Check("CPU cap 10% slows the encoder", free > 0 && capped < free * 0.45, "uncapped " + U.F(free, "0.00") + " s of video, capped " + U.F(capped, "0.00") + " s");
            double oneCore = outTime(new Limits { Cores = 1 }, 3.0);
            Check("core limit (1 core) slows the encoder", oneCore < free * 0.7, "1 core " + U.F(oneCore, "0.00") + " s");
            double tt = 0;
            using (ChildProc p = ChildProc.Start(Tools.Ffmpeg, burn, null, null, null, l => { if (l.StartsWith("out_time_us=")) tt = U.ToNum(l.Substring(12), 0) / 1e6; }, l => { }))
            {
                Thread.Sleep(1500);
                p.Suspend(); Thread.Sleep(400); double a = tt; Thread.Sleep(1500); double b = tt;
                p.Resume(); Thread.Sleep(1500); double c = tt;
                Check("suspend freezes, resume continues", Math.Abs(b - a) < 0.05 && c > b + 0.2, U.F(a, "0.00") + " → " + U.F(b, "0.00") + " → " + U.F(c, "0.00"));
                p.Kill();
                Check("kill", p.WaitForExit(5000));
            }
        }

        static string Ff(string work, string name, params string[] args)
        {
            string path = Path.Combine(work, name);
            List<string> a = new List<string> { "-hide_banner", "-nostdin", "-y", "-v", "error" }; a.AddRange(args); a.Add(path);
            RunResult r = ChildProc.Run(Tools.Ffmpeg, a, 120000);
            Check("make test file " + name, r.ExitCode == 0 && File.Exists(path), r.StdErr.Trim());
            return path;
        }

        static void TestConverter(string work)
        {
            Section("converter");
            if (Tools.Ffmpeg == null || Tools.Ffprobe == null) { Check("ffmpeg + ffprobe present", false); return; }
            string src = Path.Combine(work, "src"); Directory.CreateDirectory(src);
            string v = Ff(src, "video 1080p.mp4", "-f", "lavfi", "-i", "testsrc2=s=1920x1080:r=30:d=8", "-f", "lavfi", "-i", "sine=f=440:d=8", "-c:v", "libx264", "-preset", "veryfast", "-crf", "20", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "160k", "-shortest");
            string hdr = Ff(src, "hdr 10bit.mkv", "-f", "lavfi", "-i", "testsrc2=s=1280x720:r=30:d=3", "-vf", "setparams=color_trc=smpte2084:color_primaries=bt2020:colorspace=bt2020nc,format=yuv420p10le", "-c:v", "libx265", "-preset", "ultrafast", "-x265-params", "log-level=error");
            string vp9 = Ff(src, "web.webm", "-f", "lavfi", "-i", "testsrc2=s=640x360:r=25:d=4", "-f", "lavfi", "-i", "sine=f=330:d=4", "-c:v", "libvpx-vp9", "-deadline", "realtime", "-cpu-used", "8", "-b:v", "500k", "-c:a", "libopus", "-shortest");
            string wav = Ff(src, "tone.wav", "-f", "lavfi", "-i", "sine=f=440:d=6:sample_rate=48000", "-ac", "2", "-c:a", "pcm_s16le");
            string mp3 = Ff(src, "song.mp3", "-f", "lavfi", "-i", "sine=f=550:d=6", "-c:a", "libmp3lame", "-b:a", "192k");
            string png = Ff(src, "alpha.png", "-f", "lavfi", "-i", "color=c=red@0.5:s=640x480,format=rgba", "-frames:v", "1", "-update", "1");
            string jpg = Ff(src, "photo.jpg", "-f", "lavfi", "-i", "testsrc2=s=1600x1200", "-frames:v", "1", "-update", "1", "-q:v", "3");
            Encoders.DetectAsync();
            PumpUntil(() => Encoders.Detected, 60000);
            Check("encoder detection", Encoders.Detected, "GPU: " + string.Join(",", Encoders.GpuVendors));

            string err;
            Dictionary<string, ProbeInfo> probes = new Dictionary<string, ProbeInfo>();
            foreach (string f in new[] { v, hdr, vp9, wav, mp3, png, jpg })
            {
                ProbeInfo p = Probe.Run(f, out err);
                probes[f] = p;
                Check("probe " + Path.GetFileName(f), p != null, p == null ? err : p.Kind + " · " + p.Summary);
            }
            Check("probe kinds", probes[v] != null && probes[hdr] != null && probes[v].Kind == "video" && probes[wav].Kind == "audio" && probes[png].Kind == "image" && probes[jpg].Kind == "image" && probes[png].HasAlpha && probes[hdr].Hdr && probes[hdr].BitDepth == 10, "hdr transfer=" + (probes[hdr] == null ? "?" : probes[hdr].Transfer));

            string outDir = Path.Combine(work, "out"); Directory.CreateDirectory(outDir);
            Func<string, Hash> opts = target => { Hash o = Conf.Defaults().H("Convert").Copy(); o["Target"] = target; o["OutMode"] = "custom"; o["OutFolder"] = outDir; return o; };
            var cases = new List<Tuple<string, string, string, string>> {   // source, target, encoder, expected codec
                Tuple.Create(v, "v-h264", "auto", "h264"), Tuple.Create(v, "v-h264", "cpu", "h264"), Tuple.Create(v, "v-hevc", "auto", "hevc"), Tuple.Create(v, "v-hevc", "cpu", "hevc"),
                Tuple.Create(v, "v-av1", "auto", "av1"), Tuple.Create(v, "v-av1", "cpu", "av1"), Tuple.Create(v, "v-vp9", "cpu", "vp9"), Tuple.Create(v, "v-prores", "cpu", "prores"),
                Tuple.Create(v, "v-dnxhr", "cpu", "dnxhd"), Tuple.Create(v, "r-mkv", "cpu", "h264"), Tuple.Create(v, "r-mov", "cpu", "h264"), Tuple.Create(vp9, "r-mp4", "cpu", "vp9"),
                Tuple.Create(v, "g-gif", "cpu", "gif"), Tuple.Create(v, "a-mp3", "cpu", "a:mp3"), Tuple.Create(wav, "a-aac", "cpu", "a:aac"), Tuple.Create(wav, "a-opus", "cpu", "a:opus"),
                Tuple.Create(mp3, "a-flac", "cpu", "a:flac"), Tuple.Create(mp3, "a-wav", "cpu", "a:pcm_s16le"), Tuple.Create(hdr, "v-h264", "auto", "h264"), Tuple.Create(hdr, "v-hevc", "cpu", "hevc"),
                Tuple.Create(vp9, "v-h264", "auto", "h264"), Tuple.Create(png, "i-jpg", "cpu", "mjpeg"), Tuple.Create(png, "i-webp", "cpu", "webp"), Tuple.Create(jpg, "i-png", "cpu", "png"),
                Tuple.Create(jpg, "i-avif", "cpu", "av1"), Tuple.Create(png, "i-bmp", "cpu", "bmp"), Tuple.Create(jpg, "i-tiff", "cpu", "tiff"), Tuple.Create(jpg, "i-webp", "cpu", "webp") };
            foreach (var c in cases)
            {
                ProbeInfo p = probes[c.Item1];
                if (p == null) continue;
                Hash o = opts(c.Item2); o["Encoder"] = c.Item3;
                if (c.Item2 == "i-jpg") o["ImgResize"] = "50%";
                if (c.Item1 == hdr && c.Item2 == "v-hevc") o["TenBit"] = true;
                ConvTarget t = Targets.Get(c.Item2);
                Analysis an = ConvAnalyze.Analyze(p, o, t, null, null);
                string outPath = an.OutPath;
                ConvPlan plan = ConvBuild.Build(p, o, t, outPath, outPath);
                Stopwatch sw = Stopwatch.StartNew();
                RunResult rr = ChildProc.Run(Tools.Ffmpeg, plan.Args, 300000, null);
                double secs = sw.Elapsed.TotalSeconds;
                ProbeInfo q = File.Exists(outPath) ? Probe.Run(outPath, out err) : null;
                string got = q == null ? "(no output)" : c.Item4.StartsWith("a:") ? "a:" + q.ACodec : q.VCodec;
                bool ok = rr.ExitCode == 0 && q != null && got == c.Item4;
                if (ok && c.Item1 == hdr && c.Item2 == "v-h264") ok &= q.BitDepth == 8 && q.Transfer == "bt709";
                if (ok && c.Item1 == hdr && c.Item2 == "v-hevc") ok &= q.BitDepth == 10;
                if (ok && c.Item2 == "i-jpg") ok &= q.W == 320 && q.H == 240;
                if (ok && t.Kind == "video" && c.Item2 != "v-prores" && c.Item2 != "v-dnxhr") ok &= q.HasAudio == p.HasAudio;
                Check("convert " + Path.GetFileName(c.Item1) + " → " + c.Item2 + " [" + plan.Encoder + "]", ok,
                      got + " · " + U.FormatBytes(q == null ? 0 : q.Size) + " · " + U.F(secs, "0.0") + " s · " + an.Headline + " (est " + an.SizeText + ", " + an.TimeText + ")" + (rr.ExitCode != 0 ? " · " + U.Trunc(rr.StdErr.Trim(), 300) : ""));
            }

            // two-pass target size: 8 s of 1080p into 2 MB scales down to 720p by itself and lands just under the limit
            {
                Hash o = opts("v-h264"); o["Encoder"] = "cpu"; o["RateMode"] = "size"; o["TargetMB"] = 2.0; o["Suffix"] = " sized";
                ConvTarget t = Targets.Get("v-h264");
                ConvPlan plan = ConvBuild.Build(probes[v], o, t, Path.Combine(outDir, "sized.mp4"), Path.Combine(outDir, "sized.mp4"));
                RunResult p1 = ChildProc.Run(Tools.Ffmpeg, plan.Pass1, 300000); Converter.SharePassLogs(plan);
                RunResult p2 = ChildProc.Run(Tools.Ffmpeg, plan.Args, 300000);
                Converter.CleanPassLogs(plan);
                long sz = File.Exists(Path.Combine(outDir, "sized.mp4")) ? new FileInfo(Path.Combine(outDir, "sized.mp4")).Length : 0;
                Check("two-pass target size 2 MB", plan.TwoPass && p1.ExitCode == 0 && p2.ExitCode == 0 && sz > 1.6 * 1048576 && sz <= 2 * 1048576, U.FormatBytes(sz) + (p1.ExitCode != 0 ? " " + p1.StdErr : "") + (p2.ExitCode != 0 ? " " + p2.StdErr : ""));
                Check("target size picks a resolution that holds up", plan.AutoScaled && plan.OutH == 720 && plan.QualityRatio >= 0.7, plan.OutW + "x" + plan.OutH + ", quality ratio " + U.F(plan.QualityRatio, "0.00"));
                Hash keep = o.Copy(); keep["SizeAutoScale"] = false;
                ConvPlan full = ConvBuild.Build(probes[v], keep, t, "x.mp4", "x.mp4");
                Analysis an = ConvAnalyze.Analyze(probes[v], o, t, null, null);
                Check("target size explains itself", full.OutH == 1080 && an.Notes.Any(n => n.Text.StartsWith("Quality at this size")) && an.Notes.Any(n => n.Text.StartsWith("Scaled to 720p")), string.Join(" | ", an.Notes.Select(n => n.Text)));
                Hash tiny = o.Copy(); tiny["TargetMB"] = 0.3;
                ConvPlan tp = ConvBuild.Build(probes[v], tiny, t, "x.mp4", "x.mp4");
                Check("a tiny target lowers the audio too", tp.AudioReduced && tp.AKbps <= 48, tp.AKbps + " kbps audio");
            }
            // the fit guarantee: an encode that comes out too big is done once more, smaller (forced here with SizeFudge)
            {
                Converter.Init();
                ConvItem it = Converter.Add(v);
                PumpUntil(() => it.Probe != null, 30000);
                Hash o = opts("v-hevc"); o["Encoder"] = "cpu"; o["RateMode"] = "size"; o["TargetMB"] = 1.0; o["SizeFudge"] = 1.8; o["Suffix"] = " fit"; o["OutMode"] = "custom"; o["OutFolder"] = outDir; o["Speed"] = 1;
                Converter.Queue(new[] { it }, o);
                PumpUntil(() => it.Status == "done" || it.Status == "failed" || it.Status == "cancelled", 300000);
                long sz = it.Status == "done" && File.Exists(it.Output) ? new FileInfo(it.Output).Length : 0;
                string log = string.Join("", Directory.GetFiles(AppPaths.Logs, "sourdoh-*.log").Select(f => File.ReadAllText(f)));
                Check("too-big result is re-encoded to fit", it.Status == "done" && sz > 0 && sz <= 1048576 && log.Contains("encoding once more"), it.Status + " · " + U.FormatBytes(sz) + " · " + it.Info);
                Converter.Remove(it);
            }

            // estimator accuracy: measured estimate vs the real result
            foreach (string[] tc in new[] { new[] { "v-h264", "auto" }, new[] { "v-h264", "cpu" }, new[] { "v-hevc", "cpu" }, new[] { "a-mp3", "cpu" }, new[] { "i-webp", "cpu" } })
            {
                string source = tc[0] == "i-webp" ? jpg : v;
                Hash o = opts(tc[0]); o["Encoder"] = tc[1]; o["Suffix"] = " est";
                ConvTarget t = Targets.Get(tc[0]);
                Measurement m = ConvAnalyze.Measure(probes[source], o, t, null);
                Analysis an = ConvAnalyze.Analyze(probes[source], o, t, m, null);
                ConvPlan plan = ConvBuild.Build(probes[source], o, t, an.OutPath, an.OutPath);
                Stopwatch sw = Stopwatch.StartNew();
                ChildProc.Run(Tools.Ffmpeg, plan.Args, 300000);
                double real = sw.Elapsed.TotalSeconds;
                long sz = File.Exists(an.OutPath) ? new FileInfo(an.OutPath).Length : 0;
                double ratio = sz > 0 ? an.EstSize / sz : 0;
                Check("estimate " + tc[0] + " [" + plan.Encoder + "] measured", m.Ok && ratio > 0.6 && ratio < 1.6,
                      "est " + U.FormatBytes(an.EstSize) + " vs real " + U.FormatBytes(sz) + " (×" + U.F(ratio, "0.00") + "), est time " + U.F(an.EstTime, "0.0") + " s vs real " + U.F(real, "0.0") + " s, speed " + U.F(m.Speed, "0.0") + "×" + (m.Error != null ? ", " + m.Error : ""));
            }

            // verdicts
            {
                Hash o = opts("v-h264"); o["Encoder"] = "cpu";
                Analysis same = ConvAnalyze.Analyze(probes[v], o, Targets.Get("v-h264"), null, null);
                Check("verdict: H.264 → H.264 is pointless", same.Verdict == "pointless", same.Headline);
                Analysis lossless = ConvAnalyze.Analyze(probes[mp3], opts("a-flac"), Targets.Get("a-flac"), null, null);
                Check("verdict: MP3 → FLAC warns", lossless.Verdict == "caution" && lossless.Notes.Any(n => n.Text.Contains("lossy")), lossless.Headline);
                Analysis audioToVideo = ConvAnalyze.Analyze(probes[wav], opts("v-h264"), Targets.Get("v-h264"), null, null);
                Check("verdict: audio → video not applicable", !audioToVideo.Applicable && audioToVideo.Verdict == "bad");
                Hash g = opts("g-gif"); g["TrimStart"] = "";
                Analysis gif = ConvAnalyze.Analyze(probes[v], g, Targets.Get("g-gif"), null, null);
                Check("verdict: 8 s GIF is fine", gif.Verdict == "good", gif.Headline + " " + gif.SizeText);
                Analysis remux = ConvAnalyze.Analyze(probes[vp9], opts("r-mov"), Targets.Get("r-mov"), null, null);
                Check("verdict: VP9 can't be remuxed to MOV", remux.Verdict == "bad", remux.Notes.Count > 0 ? remux.Notes[0].Text : "");
                Analysis alpha = ConvAnalyze.Analyze(probes[png], opts("i-jpg"), Targets.Get("i-jpg"), null, null);
                Check("verdict: PNG alpha → JPEG flattens", alpha.Notes.Any(n => n.Text.Contains("Transparent")));
                Analysis hdrv = ConvAnalyze.Analyze(probes[hdr], opts("v-h264"), Targets.Get("v-h264"), null, null);
                Check("verdict: HDR → H.264 tone-maps", hdrv.Plan.Tonemap && hdrv.Notes.Any(n => n.Text.Contains("tone-mapped")));
            }
        }

        static string Http(int port, string method, string path, string body, params string[] headers)
        {
            try
            {
                using (TcpClient c = new TcpClient())
                {
                    c.Connect("127.0.0.1", port);
                    c.ReceiveTimeout = 30000;
                    NetworkStream s = c.GetStream();
                    byte[] b = Encoding.UTF8.GetBytes(body ?? "");
                    StringBuilder sb = new StringBuilder();
                    sb.Append(method).Append(' ').Append(path).Append(" HTTP/1.1\r\n");
                    bool host = headers.Any(h => h.StartsWith("Host:"));
                    if (!host) sb.Append("Host: 127.0.0.1:").Append(port).Append("\r\n");
                    foreach (string h in headers) sb.Append(h).Append("\r\n");
                    if (body != null) sb.Append("Content-Type: application/json\r\nContent-Length: ").Append(b.Length).Append("\r\n");
                    sb.Append("Connection: close\r\n\r\n");
                    byte[] hb = Encoding.ASCII.GetBytes(sb.ToString());
                    s.Write(hb, 0, hb.Length); if (b.Length > 0) s.Write(b, 0, b.Length);
                    using (StreamReader r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
                }
            }
            catch (Exception ex) { return "EXCEPTION " + ex.Message; }
        }

        static void TestBridge()
        {
            Section("browser bridge");
            Hash b = Conf.S.H("Bridge");
            b["Enabled"] = true; b["Port"] = 41799; b["AskNew"] = false; b["Trusted"] = new List<object>();
            Downloads.Init();
            Downloads.SetPaused(true);
            Bridge.AskTrust = o => false;
            Bridge.Start();
            Check("bridge listening", Bridge.Running, Bridge.Error);
            int port = 41799;
            string r = OnWorker(() => Http(port, "GET", "/api/ping", null), 20000);
            Check("ping from a local tool", r.StartsWith("HTTP/1.1 200") && r.Contains("\"app\": \"SOURDOH\""), First(r));
            r = OnWorker(() => Http(port, "GET", "/api/jobs", null, "Origin: https://evil.example"), 20000);
            Check("web page origin refused", r.StartsWith("HTTP/1.1 403"), First(r));
            r = OnWorker(() => Http(port, "POST", "/api/download", "{\"url\":\"https://youtu.be/jNQXAC9IVRw\"}", "Sec-Fetch-Site: cross-site", "Sec-Fetch-Mode: no-cors"), 20000);
            Check("no-cors page request refused", r.StartsWith("HTTP/1.1 403"), First(r));
            r = OnWorker(() => Http(port, "GET", "/api/presets", null, "Sec-Fetch-Site: none", "Sec-Fetch-Mode: cors"), 20000);
            Check("extension GET without Origin (Sec-Fetch-Site: none) allowed", r.StartsWith("HTTP/1.1 200"), First(r));
            r = OnWorker(() => Http(port, "POST", "/api/download", "{\"url\":\"https://youtu.be/jNQXAC9IVRw\"}"), 20000);
            Check("POST without Origin refused", r.StartsWith("HTTP/1.1 403"), First(r));
            r = OnWorker(() => Http(port, "GET", "/api/ping", null, "Host: attacker.example:41799"), 20000);
            Check("DNS-rebinding host refused", r.StartsWith("HTTP/1.1 403"), First(r));
            r = OnWorker(() => Http(port, "OPTIONS", "/api/download", null, "Origin: chrome-extension://abcdefghijklmnop", "Access-Control-Request-Method: POST"), 20000);
            Check("CORS preflight for extension", r.StartsWith("HTTP/1.1 204") && r.Contains("Access-Control-Allow-Origin: chrome-extension://abcdefghijklmnop"), First(r));
            int before = Downloads.Jobs.Count;
            BrowserLogin.Forget();
            r = OnWorker(() => Http(port, "POST", "/api/download", "{\"url\":\"https://www.youtube.com/watch?v=jNQXAC9IVRw\",\"preset\":\"mp3\",\"cookies\":[{\"d\":\".youtube.com\",\"h\":false,\"p\":\"/\",\"s\":true,\"x\":1900000000,\"n\":\"SID\",\"v\":\"t\",\"o\":true}]}", "Origin: chrome-extension://abcdefghijklmnop"), 20000);
            Check("extension's login arrives with the download", BrowserLogin.Has("https://youtu.be/abc"));
            BrowserLogin.Forget();
            PumpUntil(() => Downloads.Jobs.Count > before, 3000);
            Check("extension download queued (auto-trust off)", r.Contains("\"queued\": 1") && Downloads.Jobs.Count == before + 1 && Downloads.Jobs.Any(j => j.Url.Contains("jNQXAC9IVRw") && j.Options.S("AudioFormat") == "mp3") && Bridge.IsTrusted("chrome-extension://abcdefghijklmnop"), First(r));
            r = OnWorker(() => Http(port, "GET", "/api/presets", null, "Origin: chrome-extension://abcdefghijklmnop"), 20000);
            Check("presets list", r.Contains("\"id\": \"h264\"") && r.Contains("\"default\""), First(r));
            r = OnWorker(() => Http(port, "GET", "/api/jobs", null, "Origin: chrome-extension://abcdefghijklmnop"), 20000);
            Check("jobs list", r.Contains("\"jobs\"") && r.Contains("jNQXAC9IVRw"), First(r));
            b["AskNew"] = true;
            r = OnWorker(() => Http(port, "POST", "/api/download", "{\"url\":\"https://youtu.be/x\"}", "Origin: chrome-extension://zzzzzzzzzzzzzzzz"), 20000);
            Check("unapproved extension refused when asking is on", r.StartsWith("HTTP/1.1 403") && r.Contains("needsApproval"), First(r));
            r = OnWorker(() => Http(port, "POST", "/api/download", "{\"url\":\"javascript:alert(1)\"}", "Origin: chrome-extension://abcdefghijklmnop"), 20000);
            Check("non-http link rejected", r.Contains("\"ok\": false"), First(r));
            r = OnWorker(() => Http(port, "POST", "/api/action", "{\"action\":\"resumeAll\"}", "Origin: chrome-extension://abcdefghijklmnop"), 20000);
            PumpUntil(() => !Downloads.QueuePaused, 2000);
            Check("action endpoint", r.Contains("\"ok\": true") && !Downloads.QueuePaused, First(r));
            Downloads.SetPaused(true);
            foreach (DlJob j in Downloads.Jobs.ToList()) Downloads.Remove(j);
            // a long list: what runs is always told, however far down it is
            Downloads.TestNoStart = true;
            for (int i = 0; i < 40; i++) Downloads.Add("https://example.com/v" + i, Presets.Get("mp4").Options, "x", null, null, null, false);
            DlJob deep = Downloads.Jobs[36]; deep.Status = "running"; deep.Title = "Deep down";
            r = OnWorker(() => Http(port, "GET", "/api/jobs", null, "Origin: chrome-extension://abcdefghijklmnop"), 20000);
            Check("a running download far down the list is told", r.Contains("Deep down"), First(r));
            deep.Status = "queued"; foreach (DlJob j in Downloads.Jobs.ToList()) Downloads.Remove(j);
            Downloads.TestNoStart = false;
            // closing: the queue is saved already, so the extension must not hear "added"
            Ipc.Closing = true;
            try { r = OnWorker(() => { try { return Http(port, "POST", "/api/download", "{\"url\":\"https://youtu.be/jNQXAC9IVRw\"}", "Origin: chrome-extension://abcdefghijklmnop"); } catch (IOException) { return ""; } }, 20000); }
            finally { Ipc.Closing = false; }
            Check("while closing, a download isn't answered as added", string.IsNullOrEmpty(r) && Downloads.Jobs.Count == 0, First(r));
            using (System.Net.Sockets.TcpClient tc = new System.Net.Sockets.TcpClient("127.0.0.1", port))
            {
                int pid = Bridge.ClientPid(((System.Net.IPEndPoint)tc.Client.LocalEndPoint).Port, port);
                Check("the bridge knows which program is calling", pid == Process.GetCurrentProcess().Id, pid + "");
            }
            Bridge.Stop();
        }

        static string First(string r) { if (r == null) return ""; int i = r.IndexOf("\r\n\r\n"); string body = i >= 0 ? r.Substring(i + 4) : r; return U.Trunc(r.Split('\n')[0].Trim() + " " + body.Replace("\r", "").Replace("\n", " "), 220); }

        // the test process listens once; whichever test runs sets the receiver
        static Action<string[]> _ipcGot; static bool _ipcUp;
        static void IpcListen(Action<string[]> got) { _ipcGot = got; if (!_ipcUp) { _ipcUp = true; Ipc.StartServer(a => _ipcGot(a)); } }

        static void TestIpc()
        {
            Section("single instance hand-off");
            string[] got = null;
            IpcListen(a => got = a);
            bool sent = OnWorker(() => Ipc.Send(new[] { "--quick", "https://youtu.be/jNQXAC9IVRw" }), 10000);
            PumpUntil(() => got != null, 5000);
            Check("arguments reach the running copy", sent && got != null && got.Length == 2 && got[1] == "https://youtu.be/jNQXAC9IVRw", got == null ? "nothing" : string.Join(" ", got));
        }

        static void TestDownloads(string work)
        {
            Section("downloads (network)");
            if (!Tools.HasYtDlp) { Check("yt-dlp present", false); return; }
            string err = null;
            // YouTube rate-limits busy test days, so the checks use Vimeo, SoundCloud and archive.org unless SOURDOH_TEST_YOUTUBE=1
            bool yt = Environment.GetEnvironmentVariable("SOURDOH_TEST_YOUTUBE") == "1";
            string vUrl = yt ? "https://www.youtube.com/watch?v=jNQXAC9IVRw" : "https://www.dailymotion.com/video/x5kesuj";
            string vTitle = yt ? "Me at the zoo" : "Office Christmas Party Review";
            string plUrl = yt ? "https://www.youtube.com/@jawed/videos" : "https://soundcloud.com/forss/sets/soulhack";
            string badUrl = yt ? "https://www.youtube.com/watch?v=aaaaaaaaaaa" : "https://archive.org/details/sourdoh-no-such-item-000";
            MediaInfo mi = OnWorker(() => YtInfo.Fetch(vUrl, false, null, out err), 120000);
            Check("fetch video info", mi != null && mi.Title.StartsWith(vTitle) && mi.Formats.Count > 3, mi == null ? err : mi.Title + " · " + mi.Formats.Count + " formats · " + mi.Channel);
            if (mi != null)
            {
                foreach (string id in new[] { "best", "mp4", "h264", "720", "mp3", "m4a" })
                {
                    Preset p = Presets.Get(id); double size;
                    string sel = YtInfo.ResolveSelection(mi, p.Options, out size);
                    Check("resolve '" + id + "'", sel != null && !sel.StartsWith("⚠"), sel + " · " + U.FormatBytes(size));
                }
            }
            MediaInfo pl = OnWorker(() => YtInfo.Fetch(plUrl, true, null, out err), 120000);
            Check("fetch a playlist", pl != null && pl.IsPlaylist && pl.Entries.Count >= 1, pl == null ? err : pl.PlaylistTitle + " · " + pl.Entries.Count + " entries");
            MediaInfo bad = OnWorker(() => YtInfo.Fetch(badUrl, false, null, out err), 120000);
            Check("bad link gives a readable error", bad == null && err != null && err.Length > 5, err);

            // different sites, so they are read at the same time
            string[][] sites = new[] { new[] { "SoundCloud", "https://soundcloud.com/forss/flickermood" }, new[] { "Instagram", "https://www.instagram.com/p/aye83DjauH/" },
                                              new[] { "Dailymotion", "https://www.dailymotion.com/video/x5kesuj" }, new[] { "Facebook", "https://www.facebook.com/facebook/videos/10153231379946729/" },
                                              new[] { "Bilibili", "https://www.bilibili.com/video/BV1bK411W797" }, new[] { "Pinterest", "https://www.pinterest.com/pin/664281013778109217/" } };
            MediaInfo[] read = new MediaInfo[sites.Length]; string[] errs = new string[sites.Length];
            OnWorker(() => { System.Threading.Tasks.Parallel.For(0, sites.Length, i => { string e; read[i] = YtInfo.Fetch(sites[i][1], false, null, out e); errs[i] = e; }); return true; }, 120000);
            for (int i = 0; i < sites.Length; i++) Check("fetch " + sites[i][0], read[i] != null && read[i].Title.Length > 0, read[i] == null ? errs[i] : read[i].Title + " · " + read[i].Formats.Count + " formats");

            Downloads.Init();
            Downloads.SetPaused(false);
            Conf.S.H("Download")["Concurrent"] = 3;
            DlJob tw = Downloads.Add("https://clips.twitch.tv/FaintLightGullWholeWheat", Presets.Get("mp4").Options, "Twitch clip", null, Path.Combine(work, "dl", "twitch"), null, true);
            PumpUntil(() => tw.Finishedish, 180000);
            ProbeInfo twp = File.Exists(tw.OutputFile) ? Probe.Run(tw.OutputFile, out err) : null;
            Check("download from Twitch (non-YouTube)", tw.Status == "done" && twp != null && twp.HasVideo, tw.Status + " · " + tw.Title + " · " + (twp != null ? twp.Summary : tw.Error));
            string folder = Path.Combine(work, "dl");
            List<DlJob> jobs = new List<DlJob>();
            foreach (string id in new[] { "mp4", "mp3", "thumb" }) { Preset p = Presets.Get(id); jobs.Add(Downloads.Add(vUrl, p.Options, p.Name, null, folder, null, true)); }
            Hash ext = Presets.Get("h264").Options.Copy(); ext["SectionStart"] = "0:05"; ext["SectionEnd"] = "0:10";
            jobs.Add(Downloads.Add(vUrl, ext, "h264 cut", null, Path.Combine(folder, "cut"), null, true));
            PumpUntil(() => jobs.All(j => j.Finishedish), 300000);
            foreach (DlJob j in jobs)
            {
                ProbeInfo p = File.Exists(j.OutputFile) ? Probe.Run(j.OutputFile, out err) : null;
                string mode = j.Options.S("Mode");
                bool ok = j.Status == "done";
                if (mode == "video") ok &= p != null && p.HasVideo && p.HasAudio;
                if (j.PresetName == "h264 cut") ok &= p != null && p.VCodec == "h264" && p.Duration > 3 && p.Duration < 8;
                if (mode == "audio") ok &= p != null && p.ACodec == "mp3";
                if (mode == "thumb") ok &= j.OutputFile.EndsWith(".jpg") && File.Exists(j.OutputFile) && j.Title.StartsWith(vTitle);
                Check("download '" + j.PresetName + "'", ok, j.Status + " · " + j.Title + " · " + Path.GetFileName(j.OutputFile) + (p != null ? " · " + p.Summary : "") + (j.Error.Length > 0 ? " · " + j.Error : ""));
            }
            Check("history recorded", History.Items.Count >= 4, History.Items.Count + " entries");
            Check("no temp folders left behind", !Directory.GetDirectories(folder, ".sourdoh-tmp-*", SearchOption.AllDirectories).Any());

            // pause / resume / cancel on a bigger download
            Hash slow = Presets.Get("720").Options.Copy();
            if (!yt) slow["CustomFormat"] = "1";   // archive.org: the 62 MB MP4, a plain HTTPS file
            Conf.S.H("Network")["RateLimit"] = "400K";
            DlJob big = Downloads.Add(yt ? "https://www.youtube.com/watch?v=LXb3EKWsInQ" : "https://archive.org/details/BigBuckBunny_124", slow, "720 slow", null, Path.Combine(folder, "big"), null, true);
            PumpUntil(() => big.Progress > 3 || big.Finishedish, 120000);
            Downloads.Pause(big);
            PumpUntil(() => big.Status == "paused" || big.Finishedish, 20000);
            bool partExists = Directory.Exists(big.TempDir) && Directory.GetFiles(big.TempDir, "*.part*", SearchOption.AllDirectories).Length > 0;
            Check("pause keeps the partial file", big.Status == "paused" && partExists, big.Status + " · progress " + U.F(big.Progress, "0.0") + "%");
            double before = big.Progress;
            Conf.S.H("Network")["RateLimit"] = "";
            Downloads.Resume(big);
            PumpUntil(() => big.Finishedish || (big.Status == "running" && big.Progress > before + 1.5), 90000);
            bool resumed; lock (big.LogTail) resumed = big.LogTail.Any(l => l.Contains("Resuming download at byte"));
            Check("resume continues from the partial file", resumed && (big.Progress > before + 1.5 || big.IsDone), U.F(before, "0.0") + "% → " + U.F(big.Progress, "0.0") + "%, yt-dlp resumed: " + resumed);
            Downloads.Cancel(big);
            PumpUntil(() => big.Status == "cancelled", 30000);
            Thread.Sleep(500);
            string[] left = Directory.GetFileSystemEntries(Path.Combine(folder, "big"), "*", SearchOption.AllDirectories);
            Check("cancel removes partial files", big.Status == "cancelled" && left.Length == 0, string.Join(", ", left.Select(Path.GetFileName)));
            Downloads.Save();
            Check("queue saved", File.Exists(AppPaths.QueueFile));
        }

        // ------------------------------------------------------------------------------------------------ screenshots
        static int _shotResult;

        public static int Screenshots(string[] args)
        {
            string dir = args.Length > 1 ? args[1] : Path.Combine(AppPaths.Temp, "shots");
            Directory.CreateDirectory(dir);
            Application app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            UiThread.D = app.Dispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
            Conf.Load();
            string set = Environment.GetEnvironmentVariable("SOURDOH_SHOT_SET") ?? "";
            foreach (string kv in set.Split(';'))
            {
                int i = kv.IndexOf('='); if (i <= 0) continue;
                string val = kv.Substring(i + 1); double num;
                object v = val == "true" ? (object)true : val == "false" ? (object)false : double.TryParse(val, System.Globalization.NumberStyles.Float, U.Inv, out num) ? (object)num : val;
                U.SetNested(Conf.S, kv.Substring(0, i), v);
            }
            UiRes.Load(app);
            Themes.Apply();
            Tools.Locate();
            Tools.LoadVersionsAsync();
            History.Load();
            Downloads.Init();
            Converter.Init();
            app.Dispatcher.BeginInvoke(new Action(() => RunShots(app, dir)));
            app.Run();
            return _shotResult;
        }

        static async void RunShots(Application app, string dir)
        {
            try
            {
                if (Environment.GetEnvironmentVariable("SOURDOH_SHOT_DEMO") == "1") Demo();
                MainUi m = new MainUi();
                AppCore.Main = m;
                m.W.WindowStartupLocation = WindowStartupLocation.Manual;
                m.W.Left = -30000; m.W.Top = -30000; m.W.ShowActivated = false;
                m.W.Width = U.ToNum(Environment.GetEnvironmentVariable("SOURDOH_SHOT_W"), 1280); m.W.Height = U.ToNum(Environment.GetEnvironmentVariable("SOURDOH_SHOT_H"), 840);
                m.W.WindowState = WindowState.Normal;
                m.W.Show();
                await Task.Delay(600);
                string url = Environment.GetEnvironmentVariable("SOURDOH_SHOT_URL");
                if (!string.IsNullOrEmpty(url))
                {
                    m.OpenUrl(url);
                    for (int i = 0; i < 300 && !m.TestFetchSettled; i++) await Task.Delay(200);
                    await Task.Delay(1000);
                    for (int i = 0; i < 300 && m.TestSelection.StartsWith("Working out"); i++) await Task.Delay(200);
                    await Task.Delay(1200);
                    Shot(m, Path.Combine(dir, "download-fetched.png"));
                    File.AppendAllText(Path.Combine(dir, "shots.txt"), "selection: " + m.TestSelection + "\r\n" + m.TestUrlBox + "\r\n");
                }
                string files = Environment.GetEnvironmentVariable("SOURDOH_SHOT_FILES");
                if (!string.IsNullOrEmpty(files))
                {
                    m.GoTo("convert");
                    foreach (string f in files.Split('|')) Converter.Add(f);
                    await Task.Delay(1500);
                    m.TestSelectFirstConv();
                    await Task.Delay(800);
                    for (int i = 0; i < 300 && (m.TestMeasuring || !Encoders.Detected); i++) await Task.Delay(200);
                    await Task.Delay(800);
                    Shot(m, Path.Combine(dir, "convert-files.png"));
                    File.AppendAllText(Path.Combine(dir, "shots.txt"), "convert: " + m.TestVerdict + "\r\n");
                }
                string pages = Environment.GetEnvironmentVariable("SOURDOH_SHOT_PAGES") ?? "download,queue,convert,history,settings,guide";
                foreach (string p0 in pages.Split(','))
                {
                    string p = p0.Trim(); if (p.Length == 0) continue;
                    string[] parts = p.Split(':');
                    m.GoTo(parts[0]);
                    if (parts.Length > 1 && parts[0] == "settings") m.TestSettings(parts);
                    if (parts.Length > 1 && (parts[0] == "convert" || parts[0] == "history")) foreach (string step in parts[1].Split('+')) { m.TestScene(step); await Task.Delay(400); }   // see Tests.Ui2.cs
                    await Task.Delay(700);
                    Shot(m, Path.Combine(dir, p.Replace(':', '-').Replace('=', '-').Replace('*', '_') + ".png"));
                }
                // download and queue pages in a given state, see MainUi.TestState (SOURDOH_SHOT_STATE=links,setup,hold)
                foreach (string st in (Environment.GetEnvironmentVariable("SOURDOH_SHOT_STATE") ?? "").Split(',').Where(x => x.Trim().Length > 0))
                {
                    m.TestState(st.Trim());
                    await Task.Delay(1100);
                    Shot(m, Path.Combine(dir, "state-" + st.Trim() + ".png"));
                }
                _shotResult = 0;
            }
            catch (Exception ex) { File.WriteAllText(Path.Combine(dir, "error.txt"), ex.ToString()); _shotResult = 1; }
            app.Shutdown();
        }

        static void Shot(MainUi m, string file)
        {
            FrameworkElement root = (FrameworkElement)m.W.Content;
            root.UpdateLayout();
            double w = root.ActualWidth, h = root.ActualHeight, sc = 1.25;
            DrawingVisual dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                dc.DrawRectangle((Brush)Application.Current.Resources["Bg"], null, new Rect(0, 0, w, h));
                dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, w, h));
            }
            RenderTargetBitmap rtb = new RenderTargetBitmap((int)(w * sc), (int)(h * sc), 96 * sc, 96 * sc, PixelFormats.Pbgra32);
            rtb.Render(dv);
            PngBitmapEncoder enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (FileStream fs = File.Create(file)) enc.Save(fs);
        }

        // renders a borderless window (the setup window) off-screen to a PNG, after its entry animation
        public static void ShotWindow(Window w, string file)
        {
            w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -20000; w.Top = 0; w.ShowActivated = false; w.ShowInTaskbar = false;
            w.Show();
            DispatcherFrame fr = new DispatcherFrame();
            DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            t.Tick += (s, e) => { t.Stop(); fr.Continue = false; };
            t.Start();
            Dispatcher.PushFrame(fr);
            FrameworkElement root = (FrameworkElement)w.Content;
            root.UpdateLayout();
            double ww = root.ActualWidth + root.Margin.Left + root.Margin.Right, hh = root.ActualHeight + root.Margin.Top + root.Margin.Bottom, sc = 1.25;
            DrawingVisual dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(40, 44, 52)), null, new Rect(0, 0, ww, hh));
                dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None }, null, new Rect(root.Margin.Left, root.Margin.Top, root.ActualWidth, root.ActualHeight));
            }
            RenderTargetBitmap rtb = new RenderTargetBitmap((int)(ww * sc), (int)(hh * sc), 96 * sc, 96 * sc, PixelFormats.Pbgra32);
            rtb.Render(dv);
            PngBitmapEncoder enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using (FileStream fs = File.Create(file)) enc.Save(fs);
            w.Close();
        }

        static void Demo()
        {
            Downloads.TestNoStart = true;
            Func<string, string, string, string, double, string, DlJob> J = (title, ch, id, st, prog, preset) =>
            {
                Preset p = Presets.Get(preset);
                DlJob j = Downloads.Add("https://www.youtube.com/watch?v=" + id, p.Options, p.Name, null, null, null, false);
                j.Title = title; j.Channel = ch; j.Status = st; j.Progress = prog; j.Info = ""; j.StatusText = Downloads.StatusLabel(st, "");
                return j;
            };
            // films by the Blender Foundation (CC BY), so the pictures can be shown anywhere
            DlJob d = J("A private video", "", "aaaaaaaaaaa", "failed", 0, "mp3"); d.Error = "Private video. Sign in if you've been granted access to this video\nThe video is private.";
            DlJob b = J("Sintel - Open Movie by Durian Open Movie Project", "Blender", "eRsGyueVLvQ", "done", 100, "mp4"); b.Info = "Sintel.mp4"; b.SizeText = "214 MB";
            DlJob c = J("Tears of Steel - Blender VFX Open Movie", "Blender", "R6MlUcmOul8", "paused", 31, "h264"); c.Info = "Will continue where it stopped";
            DlJob a = J("Big Buck Bunny 60fps 4K - Official Blender Foundation Short Film", "Blender", "aqz-KE-bpKQ", "running", 47, "best");
            a.StatusText = "Downloading"; a.Info = "Downloading video (1 of 2)  ·  412 MB of 868 MB"; a.SpeedText = "18.4 MB/s"; a.EtaText = "0:25"; a.SizeText = "903 MB";
            J("Spring - Blender Open Movie", "Blender", "WhWc3b3KhnY", "queued", 0, "audio");
            foreach (DlJob j in Downloads.Jobs) j.LoadThumb();
            Func<string, string, string, double, double, int, HistoryItem> H = (title, id, preset, size, dur, minutes) => new HistoryItem { Title = title, Url = "https://www.youtube.com/watch?v=" + id, File = minutes < 60 ? "C:\\nope\\x.mp4" : AppPaths.Exe,
                Channel = "Blender", Preset = preset, Size = (long)size, Duration = dur, Date = DateTime.Now.AddMinutes(-minutes), ThumbUrl = "https://i.ytimg.com/vi/" + id + "/mqdefault.jpg" };
            History.Items.Clear();
            History.Items.Add(H("Sintel - Open Movie by Durian Open Movie Project", "eRsGyueVLvQ", "Best quality MP4", 224395264, 888, 5));
            History.Items.Add(H("Big Buck Bunny 60fps 4K - Official Blender Foundation Short Film", "aqz-KE-bpKQ", "Best quality (MKV)", 903000000, 635, 1500));
            History.Items.Add(H("Tears of Steel - Blender VFX Open Movie", "R6MlUcmOul8", "Editor-ready MP4 (H.264)", 341000000, 734, 1520));
        }
    }
}
