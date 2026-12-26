using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Threading;

namespace SOURDOH
{
    // ---------------------------------------------------------------------------------------------
    //  Updates of SOURDOH itself.
    //  Every release on GitHub carries SOURDOHSetup-<version>.exe and sourdoh-update.txt, which is exactly these lines:
    //      sourdoh-update 1
    //      version 1.1.0
    //      size 1234567
    //      sha256 <64 hex digits>
    //      signature <128 hex digits>      ECDSA P-256 over the SHA-256 of everything above this line
    //  Looking for an update reads only that text. Nothing about this PC is sent.
    // ---------------------------------------------------------------------------------------------
    public sealed class Release
    {
        public string Version, Sha256;
        public long Size;
        public string File { get { return "SOURDOHSetup-" + Version + ".exe"; } }

        public const int MaxText = 4096;
        const long MaxSetup = 1L << 30;
        static readonly Regex Form = new Regex(@"\A(?<body>sourdoh-update 1\nversion (?<v>[0-9.]{5,17})\nsize (?<n>[0-9]{1,10})\nsha256 (?<h>[0-9a-f]{64})\n)signature (?<s>[0-9a-f]{128})\n\z", RegexOptions.CultureInvariant);

        // null unless the text has exactly this form and carries a valid signature
        public static Release Read(string text, string key)
        {
            if (text == null || text.Length > MaxText) return null;
            Match m = Form.Match(text);
            if (!m.Success || !Signed(m.Groups["body"].Value, m.Groups["s"].Value, key)) return null;
            Release r = new Release { Version = m.Groups["v"].Value, Size = long.Parse(m.Groups["n"].Value, U.Inv), Sha256 = m.Groups["h"].Value };
            return Parse(r.Version) == null || r.Size <= 0 || r.Size > MaxSetup ? null : r;
        }

        static bool Signed(string body, string signature, string key)
        {
            byte[] xy = Bytes(key, 64), sig = Bytes(signature, 64);
            if (xy == null || sig == null) return false;
            byte[] blob = new byte[72];
            Buffer.BlockCopy(new byte[] { 0x45, 0x43, 0x53, 0x31, 32, 0, 0, 0 }, 0, blob, 0, 8);    // "ECS1", 32 bytes a number
            Buffer.BlockCopy(xy, 0, blob, 8, 64);
            try
            {
                using (CngKey k = CngKey.Import(blob, CngKeyBlobFormat.EccPublicBlob))
                using (ECDsaCng ec = new ECDsaCng(k))
                using (SHA256 sha = SHA256.Create())
                    return ec.VerifyHash(sha.ComputeHash(Encoding.ASCII.GetBytes(body)), sig);
            }
            catch (CryptographicException) { return false; }
        }

        static byte[] Bytes(string hex, int n)
        {
            if (hex == null || hex.Length != n * 2 || !Regex.IsMatch(hex, @"\A[0-9a-f]+\z")) return null;
            byte[] b = new byte[n];
            for (int i = 0; i < n; i++) b[i] = byte.Parse(hex.Substring(i * 2, 2), NumberStyles.AllowHexSpecifier, U.Inv);
            return b;
        }

        // "1.2.0": three numbers without signs, spaces or leading zeros
        static int[] Parse(string s)
        {
            Match m = Regex.Match(s ?? "", @"\A(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\z");
            if (!m.Success) return null;
            int[] v = { int.Parse(m.Groups[1].Value, U.Inv), int.Parse(m.Groups[2].Value, U.Inv), int.Parse(m.Groups[3].Value, U.Inv) };
            return v.Any(x => x > 65535) ? null : v;
        }

        public static int Compare(string a, string b)
        {
            int[] x = Parse(a) ?? new int[3], y = Parse(b) ?? new int[3];
            for (int i = 0; i < 3; i++) if (x[i] != y[i]) return x[i] < y[i] ? -1 : 1;
            return 0;
        }
    }

    public enum UpdateStep { Idle, Checking, Downloading, Installing }

    public static class Updates
    {
        public const string Project = "https://github.com/Suraj-az/SOURDOH", Coffee = "https://buymeacoffee.com/suraj.az";
        const string TextFile = "sourdoh-update.txt";

        // where to look and whose signature counts; only the tests change these (from outside only inside a setup sandbox, see Setup.Sandbox)
        internal static string Base = Project + "/releases", Api = "https://api.github.com/repos/Suraj-az/SOURDOH/releases", Key = UpdateKey.Public;
        internal static string Current = null;                  // the version this copy takes itself for
        internal static int PauseUnit = 500;                    // milliseconds between tries

        // what the About page shows; changes only on the UI thread
        public static UpdateStep Step;
        public static bool Updating;                            // checking as part of an update, not just looking; stays with an error, for "Try again"
        public static string Version = "", Error = "";          // the newer version, "" when there is none
        public static long Size, Done;
        public static event Action Changed;

        static volatile bool _cancel;
        static bool _loaded;
        static DispatcherTimer _timer;

        static Hash C { get { return Conf.S.H("Updates"); } }
        static string Mine { get { return Current ?? AppPaths.Version; } }
        public static bool Supported { get { return Key.Length == 128; } }
        // a copy that is neither installed nor standalone has no fixed place to update
        public static bool CanInstall { get { return AppPaths.Installed || AppPaths.Portable; } }

        // ---------------------------------------------------------------- GitHub
        // A server doesn't always answer, so every request has several tries: the normal way, again without looking for a proxy, then through
        // GitHub's API (another address), and the normal way once more with patience. What comes back is checked against the signature, so
        // the way it came doesn't matter.
        enum Way { Normal, Direct, Api, Patient }
        const int Tries = 4;

        internal sealed class Trouble { public int Status; public bool Limited, Secure, Missing; }

        sealed class Reply { public int Status; public bool Resumed; }

        // GET. sink returns false to stop. Returns null, or what went wrong (for the log).
        static string Get(string url, string accept, long from, bool direct, int seconds, Func<bool> cancelled, Func<byte[], int, bool> sink, Reply reply, Trouble t)
        {
            HttpWebRequest req = null;
            try
            {
                req = Net.Request(url, "SOURDOH");
                // a proxy the user set in Settings is never bypassed
                if (direct && Conf.S.H("Network").S("Proxy").Trim().Length == 0) req.Proxy = null;
                req.Timeout = seconds * 1000; req.ReadWriteTimeout = Math.Max(30, seconds) * 1000;
                req.KeepAlive = false;
                if (accept != null) req.Accept = accept;
                if (from > 0) req.AddRange(from);
                HttpWebRequest r = req;
                using (new Timer(_ => { if (cancelled()) try { r.Abort(); } catch { } }, null, 150, 150))
                using (HttpWebResponse res = (HttpWebResponse)req.GetResponse())
                {
                    reply.Status = (int)res.StatusCode; reply.Resumed = res.StatusCode == HttpStatusCode.PartialContent;
                    if (url.StartsWith("https:", StringComparison.OrdinalIgnoreCase) && res.ResponseUri.Scheme != "https") return "sent on to an address without a secure connection";
                    if (reply.Status != 200 && reply.Status != 206) { t.Status = reply.Status; return "HTTP " + reply.Status; }
                    using (Stream s = res.GetResponseStream())
                    {
                        byte[] buf = new byte[65536]; long got = 0; int n;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0)
                        {
                            if (cancelled()) { req.Abort(); return "cancelled"; }
                            got += n;
                            if (!sink(buf, n)) { req.Abort(); return "stopped"; }
                        }
                        if (res.ContentLength >= 0 && got < res.ContentLength) return "it ended early";
                    }
                    return null;
                }
            }
            catch (WebException ex)
            {
                HttpWebResponse res = ex.Response as HttpWebResponse;
                if (res != null)
                {
                    int code = (int)res.StatusCode;
                    reply.Status = code;
                    if (code == 404) t.Missing = true; else t.Status = code;
                    if (code == 403 || code == 429) t.Limited = true;
                    res.Close();
                }
                if (ex.Status == WebExceptionStatus.TrustFailure || ex.Status == WebExceptionStatus.SecureChannelFailure) t.Secure = true;
                return cancelled() ? "cancelled" : ex.Message;
            }
            catch (Exception ex) { return cancelled() ? "cancelled" : ex.Message; }      // IOException: the connection broke off
        }

        static string GetText(string url, string accept, int max, bool direct, int seconds, Func<bool> cancelled, Reply reply, Trouble t, out string text)
        {
            text = null;
            using (MemoryStream ms = new MemoryStream())
            {
                string err = Get(url, accept, 0, direct, seconds, cancelled, (b, n) => { if (ms.Length + n > max) return false; ms.Write(b, 0, n); return true; }, reply, t);
                if (err == null) text = Encoding.UTF8.GetString(ms.ToArray());
                return err;
            }
        }

        // the address of a file in a release according to the API; release is "latest" or "tags/v1.2.0"
        static string ApiAddress(string release, string file, Func<bool> cancelled, Trouble t, out string err)
        {
            string text;
            err = GetText(Api + "/" + release, "application/vnd.github+json", 2 << 20, false, 10, cancelled, new Reply(), t, out text);
            if (err != null) return null;
            try
            {
                Hash h = Json.Parse(text) as Hash;
                List<object> assets = h == null ? null : h["assets"] as List<object>;
                foreach (Hash a in (assets ?? new List<object>()).OfType<Hash>())
                    if (a.S("name") == file && Regex.IsMatch(a.S("url"), @"\A" + Regex.Escape(Api) + @"/assets/[0-9]+\z")) return a.S("url");
            }
            catch (Exception ex) { err = "the API's answer can't be read: " + ex.Message; return null; }
            err = "the API lists no " + file;
            return null;
        }

        static string Fetch(int way, string normal, string release, string file, long from, Func<bool> cancelled, Func<byte[], int, bool> sink, Reply reply, Trouble t)
        {
            Way w = (Way)way;
            string url = normal;
            if (w == Way.Api) { string err; url = ApiAddress(release, file, cancelled, t, out err); if (url == null) return err; }
            return Get(url, w == Way.Api ? "application/octet-stream" : null, from, w == Way.Direct, w == Way.Patient ? 75 : 10, cancelled, sink, reply, t);
        }

        static bool Pause(int units, Func<bool> cancelled)      // false = cancelled
        {
            for (int ms = units * PauseUnit; ms > 0; ms -= 100) { if (cancelled()) return false; Thread.Sleep(Math.Min(100, ms)); }
            return !cancelled();
        }

        // what to tell the user. The internet is only to blame when Windows says there is none.
        static string Explain(Trouble t, bool download)
        {
            if (t.Limited) return "GitHub is limiting requests from your network. Try again in an hour.";
            if (t.Status != 0) return "GitHub had a problem (error " + t.Status + "). Try again in a few minutes.";
            if (t.Secure) return "Windows couldn't make a secure connection to GitHub. Check this PC's date and time, and any proxy or antivirus that filters the web.";
            bool online = true; try { online = NetworkInterface.GetIsNetworkAvailable(); } catch { }
            if (!online) return "This PC is offline. Connect to the internet and try again.";
            return download ? "GitHub stopped answering, so the download didn't finish. Your connection may be fine. Try again in a few minutes."
                            : "GitHub didn't answer after several tries. Your connection may be fine. Try again in a few minutes.";
        }

        const string Socks = "SOURDOH can't look for updates through a SOCKS proxy. Take the proxy out of Settings › Network for a moment, or get the new version from GitHub.";

        // the newest release; null and err ("" when it was cancelled)
        internal static Release Lookup(Func<bool> cancelled, out string err)
        {
            Trouble t = new Trouble();
            bool forged = false;
            if (Net.SocksProxy) { err = Socks; return null; }
            for (int i = 0; i < Tries; i++)
            {
                if (i > 0 && !Pause(i, cancelled)) { err = ""; return null; }
                string text = null;
                using (MemoryStream ms = new MemoryStream())
                {
                    err = Fetch(i, Base + "/latest/download/" + TextFile, "latest", TextFile, 0, cancelled,
                        (b, n) => { if (ms.Length + n > Release.MaxText) return false; ms.Write(b, 0, n); return true; }, new Reply(), t);
                    if (err == null) text = Encoding.ASCII.GetString(ms.ToArray());
                }
                if (text != null)
                {
                    Release r = Release.Read(text, Key);
                    if (r != null) { if (i > 0) Log.Write("Updates: GitHub answered at try " + (i + 1)); err = null; return r; }
                    forged = true; err = "the release description doesn't carry a valid signature";
                }
                if (cancelled()) { err = ""; return null; }
                Log.Write("Updates: looking, try " + (i + 1) + ": " + err, "warn");
            }
            err = forged ? "GitHub's answer isn't signed by SOURDOH, so it was ignored. Try again later." : t.Missing ? "There is no published release yet." : Explain(t, false);
            return null;
        }

        // ---------------------------------------------------------------- the download
        static string Folder { get { return Path.Combine(AppPaths.Temp, "update"); } }

        // A downloaded and checked setup. Its file stays open, so nobody can change it before it runs.
        internal sealed class Package : IDisposable
        {
            public string Path; string _dir; FileStream _lock; public bool Started;

            const string Wrong = "The downloaded file isn't the one SOURDOH expected, so it was deleted. Try again later.", NoRoom = "Couldn't save the download. Check the free space on your drive.";

            // null and err ("" when it was cancelled)
            public static Package Get(Release r, Action<long> progress, Func<bool> cancelled, out string err)
            {
                Package p = new Package();
                try { err = p.Download(r, progress, cancelled); }
                catch (Exception ex) { Log.Write("Updates: " + ex.Message, "error"); err = NoRoom; }
                if (err == null) return p;
                p.Dispose();
                return null;
            }

            string Download(Release r, Action<long> progress, Func<bool> cancelled)
            {
                if (Net.SocksProxy) return Socks;
                Directory.CreateDirectory(Folder);
                if ((File.GetAttributes(Folder) & FileAttributes.ReparsePoint) != 0) return "Couldn't create a folder for the download.";
                _dir = System.IO.Path.Combine(Folder, Guid.NewGuid().ToString("N").Substring(0, 12));
                Directory.CreateDirectory(_dir);
                Path = System.IO.Path.Combine(_dir, r.File);
                long done = 0; Exception disk = null; bool tooBig = false; Trouble t = new Trouble();
                // A download that breaks off goes on where it stopped. It ends after several failures in a row that brought nothing new.
                using (FileStream f = new FileStream(Path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    for (int failures = 0; done < r.Size && failures < Tries && disk == null && !tooBig; )
                    {
                        long from = done; bool first = true; Reply reply = new Reply();
                        string e = Fetch(failures, Base + "/download/v" + r.Version + "/" + r.File, "tags/v" + r.Version, r.File, from, cancelled, (b, n) =>
                        {
                            try
                            {
                                if (first && from > 0 && !reply.Resumed) { f.SetLength(0); done = 0; }      // it starts over
                                first = false;
                                if (done + n > r.Size) { tooBig = true; return false; }
                                f.Write(b, 0, n); done += n;
                            }
                            catch (IOException ex) { disk = ex; return false; }
                            if (progress != null) progress(done);
                            return true;
                        }, reply, t);
                        if (done == r.Size || cancelled()) break;
                        Log.Write("Updates: download at " + done + " of " + r.Size + " bytes, try " + (failures + 1) + ": " + (disk != null ? disk.Message : e ?? "it ended early"), "warn");
                        failures = done > from + (1 << 20) ? 0 : failures + 1;
                        if (disk != null || tooBig || failures >= Tries || !Pause(Math.Max(failures, 1), cancelled)) break;
                    }
                    if (disk == null) try { f.Flush(true); } catch (IOException ex) { disk = ex; }
                }
                if (cancelled()) return "";
                if (disk != null) return NoRoom;
                if (tooBig) return Wrong;
                if (done != r.Size) return Explain(t, true);
                _lock = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.Read);
                using (SHA256 sha = SHA256.Create())
                    if (_lock.Length != r.Size || BitConverter.ToString(sha.ComputeHash(_lock)).Replace("-", "").ToLowerInvariant() != r.Sha256) { Log.Write("Updates: the downloaded setup doesn't match its description", "error"); return Wrong; }
                return null;
            }

            public void Dispose()
            {
                if (_lock != null) _lock.Dispose();
                _lock = null;
                if (Started) return;        // the setup runs from there; CleanDownloads removes it later
                for (int i = 0; _dir != null && Directory.Exists(_dir) && i < 20; i++) { if (i > 0) Thread.Sleep(100); U.TryDelete(Path); try { Directory.Delete(_dir); } catch { } }     // a virus scanner may still have it open
            }
        }

        // setups of earlier updates; one that is still running stays
        internal static void CleanDownloads()
        {
            try
            {
                if (!Directory.Exists(Folder) || (File.GetAttributes(Folder) & FileAttributes.ReparsePoint) != 0) return;
                foreach (string d in Directory.GetDirectories(Folder))
                {
                    if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue;
                    foreach (string f in Directory.GetFiles(d, "SOURDOHSetup-*.exe")) U.TryDelete(f);
                    try { Directory.Delete(d); } catch { }
                }
            }
            catch (Exception ex) { Log.Write("Updates: tidying up: " + ex.Message, "warn"); }
        }

        // ---------------------------------------------------------------- looking and installing
        internal static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            string[] a = C.S("Available").Split('|'); long n;
            if (a.Length != 2 || Release.Compare(a[0], Mine) <= 0) return;      // found by an earlier check, and still newer than this one
            Version = a[0]; Size = long.TryParse(a[1], out n) ? n : 0;
        }

        static void Raise() { Action c = Changed; if (c != null) c(); }

        static bool Begin(UpdateStep step)
        {
            Load();
            if (Step != UpdateStep.Idle) return false;
            Step = step; Error = ""; Done = 0; Updating = step != UpdateStep.Checking; _cancel = false;
            Raise();
            return true;
        }

        static void End(string error) { Step = UpdateStep.Idle; Updating = Updating && !string.IsNullOrEmpty(error); Done = 0; Error = error ?? ""; Raise(); }

        // on the UI thread: writes down the answer; false when there's nothing newer
        static bool Note(Release r)
        {
            bool newer = Release.Compare(r.Version, Mine) > 0;
            C["Last"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm", U.Inv);
            C["Available"] = newer ? r.Version + "|" + r.Size : "";
            Conf.SaveSoon();
            Version = newer ? r.Version : ""; Size = newer ? r.Size : 0;
            Log.Write("Updates: newest release " + r.Version + (newer ? ", an update" : ""));
            return newer;
        }

        static Thread Work(Action a)
        {
            Thread t = new Thread(() => { try { a(); } catch (Exception ex) { Log.Write("Updates: " + ex, "error"); UiThread.Post(() => End("Something went wrong: " + ex.Message)); } }) { IsBackground = true, Name = "update", Priority = ThreadPriority.BelowNormal };
            t.Start();
            return t;
        }

        // automatic: without a word when it fails, and one notification for each new version
        public static void Check(bool automatic)
        {
            if (!Supported || !Begin(UpdateStep.Checking)) return;
            Work(() =>
            {
                string err; Release r = Lookup(() => _cancel, out err);
                UiThread.Post(() =>
                {
                    bool newer = r != null && Note(r);
                    End(automatic ? "" : err);
                    if (!automatic || !newer) return;
                    if (C.B("Install") && Unnoticed) Tick(); else Announce();
                });
            });
        }

        public static void Cancel() { _cancel = true; }

        public static void Install(bool automatic)
        {
            if (!Supported || !CanInstall || !Begin(UpdateStep.Downloading)) return;
            bool wasHidden = AppCore.Main == null || !AppCore.Main.W.IsVisible;
            Work(() =>
            {
                string err; bool go = false;
                Release r = Lookup(() => _cancel, out err);
                if (r == null) { UiThread.Post(() => End(automatic ? "" : err)); return; }
                UiThread.Run(() => { go = Note(r); Raise(); });
                if (!go) { UiThread.Post(() => End("")); return; }      // it was taken back meanwhile
                if (!CanWrite(AppPaths.ExeDir)) { UiThread.Post(() => End("SOURDOH can't change files in its own folder, " + AppPaths.ExeDir + ". Move it to a folder of yours, or get the new version from GitHub.")); return; }
                int told = 0;
                using (Package p = Package.Get(r, done =>
                {
                    int now = Environment.TickCount;
                    if (now - told < 100 && done < r.Size) return;
                    told = now; UiThread.Post(() => { if (Step == UpdateStep.Downloading) { Done = done; Raise(); } });
                }, () => _cancel, out err))
                {
                    if (p == null) { UiThread.Post(() => End(automatic ? "" : err)); return; }
                    // an automatic update only happens while nobody would notice; that may have changed during the download
                    UiThread.Run(() =>
                    {
                        go = !_cancel && (!automatic || Unnoticed);
                        if (!go) return;
                        Step = UpdateStep.Installing; Raise();
                        C["Pending"] = r.Version;
                        C["Resume"] = string.Join(",", Downloads.Jobs.Where(j => j.Status == "running" || j.Status == "queued" && !Downloads.QueuePaused).Select(j => j.Id));
                        Conf.Save();
                    });
                    if (!go) { UiThread.Post(() => End("")); return; }
                    err = Start(p, wasHidden);
                    if (err != null) UiThread.Run(() => { C["Pending"] = ""; C["Resume"] = ""; Conf.Save(); End(err); });
                    else UiThread.Post(() => AppCore.Exit(true));
                }
            });
        }

        static bool CanWrite(string dir)
        {
            string f = System.IO.Path.Combine(dir, ".sourdoh-write-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try { using (new FileStream(f, FileMode.CreateNew, FileAccess.Write, FileShare.None, 16, FileOptions.DeleteOnClose)) { } return true; }
            catch (Exception ex) { Log.Write("Updates: " + ex.Message, "warn"); return false; }
        }

        // ---------------------------------------------------------------- handing over to the new version
        // The old copy starts the new exe with --apply-update <this exe> <process id> [--tray]. The new one checks that it fits, says so
        // through an event, waits until the old copy has closed (its queue is saved, downloads go on afterwards), takes its place and starts.
        static string EventName(int pid) { return @"Local\SOURDOH-update-" + pid; }

        static string Start(Package p, bool hidden)
        {
            const string no = "Windows didn't let the update start. Download it from GitHub and run it yourself.";
            int me = Process.GetCurrentProcess().Id;
            using (EventWaitHandle ready = new EventWaitHandle(false, EventResetMode.ManualReset, EventName(me)))
            {
                List<string> a = new List<string> { "--apply-update", AppPaths.Exe, me.ToString(U.Inv) };
                if (hidden) a.Add("--tray");
                Process s;
                try { s = Process.Start(new ProcessStartInfo(p.Path, U.ArgString(a.ToArray())) { UseShellExecute = false, WorkingDirectory = Folder }); }
                catch (Exception ex) { Log.Write("Updates: starting the setup: " + ex.Message, "error"); return no; }
                p.Started = true;
                using (s)
                    for (int i = 0; i < 300; i++)       // a virus scanner may look at it first
                    {
                        if (ready.WaitOne(100)) return null;
                        if (!s.HasExited) continue;
                        Log.Write("Updates: the setup ended with " + s.ExitCode, "error");
                        p.Started = false;
                        return "The update didn't start and nothing was changed (code " + s.ExitCode + "). Get the new version from GitHub instead.";
                    }
                return no;
            }
        }

        // runs in the new exe, before the program itself starts
        internal static int Apply(string[] args)
        {
            int pid; string target;
            if (args.Length < 3 || !int.TryParse(args[2], NumberStyles.None, U.Inv, out pid)) return 2;
            try { target = System.IO.Path.GetFullPath(args[1]); } catch { return 2; }
            string me = Setup.ThisExe, dir = System.IO.Path.GetDirectoryName(target);
            bool installed = string.Equals(target, System.IO.Path.GetFullPath(Setup.InstallExe), StringComparison.OrdinalIgnoreCase);
            if (!installed)
            {
                if (!Setup.IsPortableCopy(target)) return 3;
                AppPaths.Logs = System.IO.Path.Combine(dir, "data", "logs");
            }
            if (!Fits(me, target)) { Log.Write("Update: " + me + " doesn't fit " + target, "error"); return 4; }
            Process old = null;
            try { old = Process.GetProcessById(pid); if (!string.Equals(old.MainModule.FileName, target, StringComparison.OrdinalIgnoreCase)) old = null; } catch { old = null; }
            if (old == null) return 5;
            using (old)
            {
                try { using (EventWaitHandle ready = EventWaitHandle.OpenExisting(EventName(pid))) ready.Set(); } catch (Exception ex) { Log.Write("Update: " + ex.Message, "error"); return 6; }
                if (!old.WaitForExit(60000)) { Log.Write("Update: SOURDOH didn't close, nothing was changed", "error"); return 7; }
            }
            string err = null;
            try
            {
                // null: shortcuts, start-up entry and right-click menu stay as they are
                if (installed) err = Setup.Install(me, new InstallOptions { Desktop = null, Startup = null, Explorer = null });
                else { Setup.ReplaceExe(me, target); Log.Write("Updated " + target + " to " + AppPaths.Version); }
            }
            catch (Exception ex) { err = ex.Message; }
            if (err != null) Log.Write("Update: " + err, "error");
            // whichever version is there now goes on; it says how the update went (see Started)
            try { Setup.Launch(target, args.Contains("--tray") ? new[] { "--tray" } : new string[0]); } catch (Exception ex) { Log.Write("Update: starting SOURDOH: " + ex.Message, "error"); return 8; }
            return err == null ? 0 : 1;
        }

        static bool Fits(string setup, string target)
        {
            try
            {
                FileVersionInfo n = FileVersionInfo.GetVersionInfo(setup), o = FileVersionInfo.GetVersionInfo(target);
                Func<FileVersionInfo, string> v = i => i.FileMajorPart + "." + i.FileMinorPart + "." + i.FileBuildPart;
                return n.ProductName == "SOURDOH" && o.ProductName == "SOURDOH" && Release.Compare(v(n), v(o)) > 0;
            }
            catch { return false; }
        }

        // ---------------------------------------------------------------- by itself
        // nothing runs and the window is closed: nobody notices a restart
        static bool Unnoticed { get { return (AppCore.Main == null || !AppCore.Main.W.IsVisible) && Downloads.Count("running") == 0 && Downloads.Count("queued") == 0 && Converter.Running == 0; } }

        internal static bool Due(string last, string every, DateTime now)
        {
            DateTime t;
            if (!DateTime.TryParseExact(last, "yyyy-MM-dd HH:mm", U.Inv, DateTimeStyles.None, out t) || now < t) return true;
            return now >= (every == "month" ? t.AddMonths(1) : t.AddDays(every == "week" ? 7 : 1));
        }

        // the schedule was changed in Settings: a check that is due now doesn't wait for the next round
        internal static void ScheduleChanged()
        {
            if (_timer == null) return;
            _timer.Stop(); _timer.Interval = TimeSpan.FromSeconds(2); _timer.Start();
        }

        // once at start-up, on the UI thread
        public static void Started()
        {
            if (Setup.Sandbox != null)
            {
                string b = Environment.GetEnvironmentVariable("SOURDOH_UPDATE_BASE"), k = Environment.GetEnvironmentVariable("SOURDOH_UPDATE_KEY");
                if (!string.IsNullOrEmpty(b)) { Base = b; Api = b + "/api"; }
                if (!string.IsNullOrEmpty(k)) Key = k;
            }
            Load();
            string pending = C.S("Pending"), resume = C.S("Resume");
            if (pending.Length > 0)
            {
                C["Pending"] = ""; C["Resume"] = ""; Conf.SaveSoon();
                foreach (string id in resume.Split(',').Where(x => x.Length > 0))
                {
                    DlJob j = Downloads.Jobs.FirstOrDefault(x => x.Id == id);
                    if (j != null && j.Status == "paused") Downloads.Resume(j);
                }
                if (pending == Mine) AppCore.Notify("SOURDOH was updated", "Version " + Mine + " is installed. Click to see what's new.", false, "changelog", null, false);
                else AppCore.Notify("SOURDOH wasn't updated", "Version " + Mine + " is still here. You can try again in Settings › About.", true, "about", null, false);
            }
            if (Environment.GetEnvironmentVariable("SOURDOH_DATA") != null) return;     // test runs look for nothing by themselves
            ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(15000); CleanDownloads(); });
            _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(20) };
            _timer.Tick += (s, e) => { _timer.Interval = TimeSpan.FromMinutes(10); Tick(); };
            _timer.Start();
        }

        internal static void Tick()
        {
            if (!C.B("Auto") || !Supported || !CanInstall || Step != UpdateStep.Idle || Net.SocksProxy) return;
            if (Due(C.S("Last"), C.S("Every"), DateTime.Now)) { Check(true); return; }
            // one try a day, so a failing one doesn't go on all day
            string today = DateTime.Now.ToString("yyyy-MM-dd", U.Inv);
            if (!C.B("Install") || Version.Length == 0 || !Unnoticed || C.S("Tried") == today) return;
            C["Tried"] = today; Conf.SaveSoon();
            Install(true);
        }

        static void Announce()
        {
            if (Version.Length == 0 || C.S("Notified") == Version) return;
            C["Notified"] = Version; Conf.SaveSoon();
            AppCore.Notify("SOURDOH " + Version + " is available", C.B("Install") ? "It installs itself while SOURDOH waits in the tray. Click to update now." : "Click to see what's new and update.", false, "about", null, false);
        }

        public static string LastCheck()
        {
            DateTime t;
            if (!DateTime.TryParseExact(C.S("Last"), "yyyy-MM-dd HH:mm", U.Inv, DateTimeStyles.None, out t)) return "";
            return "Last checked " + (t.Date == DateTime.Today ? "today" : t.Date == DateTime.Today.AddDays(-1) ? "yesterday" : "on " + t.ToString("d MMMM yyyy")) + " at " + t.ToString("t") + ".";
        }

        internal static void ResetForTest() { Step = UpdateStep.Idle; Version = Error = ""; Size = Done = 0; Updating = false; _loaded = false; _cancel = false; }
    }
}
