using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;

namespace SOURDOH
{
    // Finds yt-dlp, FFmpeg/FFprobe and a JavaScript runtime (YouTube needs one to solve its player challenges). The setup puts all of them
    // into the bin folder beside SOURDOH.exe; other places are looked at when one is missing there, or when the user picked another copy.
    public static class Tools
    {
        public static string YtDlp, Ffmpeg, Ffprobe, Deno, Node, Bun;
        public static string YtDlpVersion = "", FfmpegVersion = "";
        public static event Action Changed;
        static int _versionsLoading;

        public const string MissingYtDlp = "yt-dlp is missing. Settings › Updates & tools gets it back.";
        public static bool HasYtDlp { get { return YtDlp != null; } }
        public static bool HasFfmpeg { get { return Ffmpeg != null; } }
        // one of the programs that came with SOURDOH
        public static bool Bundled(string path) { return path != null && string.Equals(Path.GetDirectoryName(path), Path.Combine(AppPaths.ExeDir, "bin"), StringComparison.OrdinalIgnoreCase); }
        public static string FfmpegDir { get { return Ffmpeg == null ? null : Path.GetDirectoryName(Ffmpeg); } }

        public static Dictionary<string, string> ChildEnv()
        {
            return new Dictionary<string, string> { { "PYTHONIOENCODING", "utf-8" }, { "PYTHONUTF8", "1" } };
        }

        public static void Locate()
        {
            Hash t = Conf.S.H("Tools");
            YtDlp = Find("yt-dlp.exe", t.S("YtDlp"), "yt-dlp.yt-dlp_");
            Ffmpeg = Find("ffmpeg.exe", t.S("Ffmpeg"), "Gyan.FFmpeg", "yt-dlp.FFmpeg", "BtbN.FFmpeg");
            Ffprobe = null;
            if (Ffmpeg != null) { string p = Path.Combine(Path.GetDirectoryName(Ffmpeg), "ffprobe.exe"); if (File.Exists(p)) Ffprobe = p; }
            if (Ffprobe == null) Ffprobe = Find("ffprobe.exe", "", "Gyan.FFmpeg", "yt-dlp.FFmpeg", "BtbN.FFmpeg");
            Deno = Find("deno.exe", "", "DenoLand.Deno");
            Node = Find("node.exe", "", "OpenJS.NodeJS");
            Bun = Find("bun.exe", "", "Oven-sh.Bun");
            Raise();
        }

        static void Raise() { Action a = Changed; if (a != null) UiThread.Post(() => { try { a(); } catch (Exception ex) { Log.Write("Tools changed handler: " + ex.Message, "warn"); } }); }

        static IEnumerable<string> PathDirs()
        {
            string p = (Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Process) ?? "") + ";" +
                       (Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? "") + ";" +
                       (Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine) ?? "");
            // not on network shares: one that can't be reached would hold up the start for many seconds
            return p.Split(';').Select(d => Environment.ExpandEnvironmentVariables(d.Trim().Trim('"')).TrimEnd('\\')).Where(d => d.Length > 0 && !d.StartsWith("\\\\")).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        // on the PATH this process (and so yt-dlp) has; a tool installed a minute ago is only on the user's PATH in the registry
        public static bool OnPath(string exeName)
        {
            foreach (string d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')) { try { if (d.Trim().Length > 0 && File.Exists(Path.Combine(d.Trim().Trim('"'), exeName))) return true; } catch { } }
            return false;
        }

        static string Find(string exeName, string over, params string[] wingetPrefixes)
        {
            if (!string.IsNullOrWhiteSpace(over))
            {
                over = Environment.ExpandEnvironmentVariables(over.Trim().Trim('"'));
                if (File.Exists(over)) return Path.GetFullPath(over);
                string inDir = Path.Combine(over, exeName);
                if (File.Exists(inDir)) return Path.GetFullPath(inDir);
                string inBin = Path.Combine(over, "bin", exeName);
                if (File.Exists(inBin)) return Path.GetFullPath(inBin);
            }
            foreach (string c in new[] { Path.Combine(AppPaths.ExeDir, "bin", exeName), Path.Combine(AppPaths.ExeDir, exeName), Path.Combine(AppPaths.Data, "bin", exeName) })
                if (File.Exists(c)) return c;
            foreach (string d in PathDirs()) { try { string c = Path.Combine(d, exeName); if (File.Exists(c)) return c; } catch { } }
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string link = Path.Combine(local, @"Microsoft\WinGet\Links", exeName);
            if (File.Exists(link)) return link;
            string pk = Path.Combine(local, @"Microsoft\WinGet\Packages");
            if (Directory.Exists(pk))
            {
                foreach (string pre in wingetPrefixes)
                {
                    try
                    {
                        foreach (string dir in Directory.GetDirectories(pk, pre + "*"))
                        {
                            string hit = SearchDown(dir, exeName, 3);
                            if (hit != null) return hit;
                        }
                    }
                    catch { }
                }
            }
            foreach (string c in new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"scoop\shims", exeName), Path.Combine(@"C:\ProgramData\chocolatey\bin", exeName) })
                if (File.Exists(c)) return c;
            return null;
        }

        static string SearchDown(string dir, string name, int depth)
        {
            string c = Path.Combine(dir, name);
            if (File.Exists(c)) return c;
            if (depth <= 0) return null;
            try { foreach (string d in Directory.GetDirectories(dir)) { string r = SearchDown(d, name, depth - 1); if (r != null) return r; } } catch { }
            return null;
        }

        // the --js-runtimes argument yt-dlp needs (null = its default, which is Deno on PATH)
        public static List<string> JsRuntimeArgs()
        {
            string pref = Conf.S.H("Tools").S("JsRuntime");
            List<string> r = new List<string>();
            if (pref == "none") return r;
            DateTime v = VersionDate(YtDlpVersion);
            if (v != DateTime.MinValue && v < new DateTime(2025, 11, 1)) return r;   // older versions stop at an option they don't know
            Func<string, string, List<string>> make = (name, path) => { if (path == null) return null; return new List<string> { "--js-runtimes", OnPath(name + ".exe") ? name : name + ":" + path }; };
            List<string> pick = null;
            if (pref == "deno") pick = make("deno", Deno);
            else if (pref == "node") pick = make("node", Node);
            else if (pref == "bun") pick = make("bun", Bun);
            else
            {
                if (Deno != null) { if (!OnPath("deno.exe")) pick = make("deno", Deno); else return r; }
                else if (Node != null) pick = make("node", Node);
                else if (Bun != null) pick = make("bun", Bun);
            }
            return pick ?? r;
        }

        // true when YouTube will offer fewer formats because yt-dlp has nothing to run its JavaScript with
        public static bool JsRuntimeMissing
        {
            get
            {
                string pref = Conf.S.H("Tools").S("JsRuntime");
                if (pref == "node" && Node != null || pref == "bun" && Bun != null) return false;
                if (pref == "none" || pref == "deno" || pref == "node" || pref == "bun") return Deno == null;   // Deno is yt-dlp's own default
                return Deno == null && Node == null && Bun == null;
            }
        }
        public const string JsRuntimeHint = "YouTube needs a JavaScript runtime for all its qualities, and none was found. Install Deno in Settings › Updates & tools.";

        // "2026.12.12" or a nightly "2026.12.12.233031" → its date
        public static DateTime VersionDate(string v)
        {
            Match m = Regex.Match(v ?? "", @"^(\d{4})\.(\d{1,2})\.(\d{1,2})(\.|$)");
            DateTime d;
            return m.Success && DateTime.TryParse(m.Groups[1].Value + "-" + m.Groups[2].Value.PadLeft(2, '0') + "-" + m.Groups[3].Value.PadLeft(2, '0'), U.Inv, System.Globalization.DateTimeStyles.None, out d) ? d : DateTime.MinValue;
        }

        // null, or what is wrong with the yt-dlp in use (not yt-dlp at all, or months old)
        public static string YtDlpProblem { get; private set; }

        internal static string Diagnose(string version, DateTime now)
        {
            DateTime d = VersionDate(version);
            if (d == DateTime.MinValue) return "This file doesn't answer like yt-dlp" + (string.IsNullOrEmpty(version) ? "." : " (it says “" + U.Trunc(version, 40) + "”).") + " Pick another one, or clear the box to let SOURDOH find it.";
            int days = (int)(now - d).TotalDays;
            return days > 90 ? "yt-dlp is " + days / 30 + " months old. Sites change often; update it if downloads fail." : null;
        }

        public static string JsRuntimeName()
        {
            string pref = Conf.S.H("Tools").S("JsRuntime");
            if (pref == "none") return "none";
            if (pref == "deno") return Deno != null ? "Deno" : "Deno (not found)";
            if (pref == "node") return Node != null ? "Node.js" : "Node.js (not found)";
            if (pref == "bun") return Bun != null ? "Bun" : "Bun (not found)";
            return Deno != null ? "Deno" : Node != null ? "Node.js" : Bun != null ? "Bun" : "none found";
        }

        public static void LoadVersionsAsync()
        {
            if (Interlocked.Exchange(ref _versionsLoading, 1) == 1) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    ReadYtDlpVersion();
                    if (Ffmpeg != null)
                    {
                        string v = FirstLine(ChildProc.Run(Ffmpeg, new[] { "-hide_banner", "-version" }, 15000).StdOut);
                        Match m = Regex.Match(v, @"version\s+(\S+)");
                        FfmpegVersion = m.Success ? m.Groups[1].Value : v;
                    }
                    else FfmpegVersion = "";
                }
                catch (Exception ex) { Log.Write("Version check failed: " + ex.Message, "warn"); }
                finally { Interlocked.Exchange(ref _versionsLoading, 0); }
                Raise();
            });
        }

        static void ReadYtDlpVersion()
        {
            string exe = YtDlp;
            if (exe == null) { YtDlpVersion = ""; YtDlpProblem = null; return; }
            RunResult r = ChildProc.Run(exe, new[] { "--version" }, 60000, null, null, ChildEnv());   // the first start after an install is slow
            YtDlpVersion = FirstLine(r.StdOut);
            YtDlpProblem = r.TimedOut ? null : r.StartError != null ? "yt-dlp doesn't start: " + r.StartError : Diagnose(YtDlpVersion, DateTime.Now);
        }

        static string FirstLine(string s) { s = (s ?? "").Trim(); int i = s.IndexOf('\n'); return (i >= 0 ? s.Substring(0, i) : s).Trim(); }

        static int _updating;
        public static bool Updating { get { return _updating != 0; } }

        public static RunResult UpdateYtdlp(Action<string> line)
        {
            if (YtDlp == null) return new RunResult { ExitCode = -1, StdErr = "yt-dlp was not found." };
            if (Interlocked.Exchange(ref _updating, 1) == 1) return new RunResult { ExitCode = -1, StdErr = "An update is already running." };
            try
            {
                string ch = Conf.S.H("Tools").S("Channel"), last = null, proxy = Conf.S.H("Network").S("Proxy").Trim();
                List<string> a = new List<string> { "--ignore-config", "--update-to", ch == "nightly" ? "nightly" : ch == "master" ? "master" : "stable" };
                if (proxy.Length > 0) { a.Add("--proxy"); a.Add(proxy); }
                RunResult r = RunLines(YtDlp, a, l => { if (l.StartsWith("ERROR:", StringComparison.Ordinal)) last = l; if (line != null) line(l); }, 180000);
                if (r.TimedOut) r.StdErr = "The update took too long. Check your internet connection.";
                else if (r.ExitCode != 0 && r.StdErr.Length == 0) r.StdErr = UpdateError(last, r.ExitCode);
                // a failed check (no internet yet) is tried again at the next start
                if (r.ExitCode == 0) UiThread.Post(() => { Conf.S.H("Tools")["LastUpdate"] = DateTime.Now.ToString("yyyy-MM-dd"); });
                ReadYtDlpVersion();
                Raise();
                return r;
            }
            finally { Interlocked.Exchange(ref _updating, 0); }
        }

        internal static string UpdateError(string line, int exit)
        {
            string l = (line ?? "").ToLowerInvariant();
            if (l.Contains("pip") || l.Contains("package manager") || l.Contains("third-party")) return "This yt-dlp was installed by another program (pip or a package manager) and has to be updated there.";
            if (l.Contains("permission") || l.Contains("access is denied") || l.Contains("unable to write")) return "Windows didn't allow replacing yt-dlp.exe. It may be in a protected folder, or in use by a download.";
            if (YtInfo.IsNetworkError(line)) return "GitHub can't be reached. Check your internet connection.";
            return line == null ? "yt-dlp ended with exit code " + exit + "." : Regex.Replace(line, @"^ERROR:\s*", "");
        }

        public static bool HasWinget() { return Find("winget.exe", "") != null; }

        public static RunResult WingetInstall(string pkg, Action<string> line)
        {
            string w = Find("winget.exe", "");
            if (w == null) return new RunResult { ExitCode = -1, StdErr = "winget is not available on this PC." };
            RunResult r = RunLines(w, new List<string> { "install", "--id", pkg, "-e", "--source", "winget", "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity" }, line, 900000);
            Locate();
            LoadVersionsAsync();
            return r;
        }

        static RunResult RunLines(string exe, List<string> args, Action<string> line, int timeout)
        {
            RunResult r = new RunResult();
            try
            {
                using (ChildProc p = ChildProc.Start(exe, args, null, null, ChildEnv(), l => { if (line != null && l.Trim().Length > 0) line(l); }, null))
                {
                    if (!p.WaitForExit(timeout)) { p.Kill(); r.TimedOut = true; }
                    p.WaitForOutput(3000);
                    r.ExitCode = p.ExitCode;
                }
            }
            catch (Exception ex) { r.ExitCode = -1; r.StdErr = ex.Message; if (line != null) line(ex.Message); }
            return r;
        }

        // where the official single-file yt-dlp.exe comes from (tests point this at a local server)
        internal static string YtDlpSource = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/";
        // why the last DownloadYtdlp returned false ("" = it was cancelled)
        public static string DownloadError { get; private set; }
        static int _downloading;

        // the official yt-dlp.exe from GitHub into SOURDOH's own bin folder: checked against the published SHA-256 before it is used
        public static bool DownloadYtdlp(Action<string> line, Func<bool> cancelled = null)
        {
            if (Interlocked.Exchange(ref _downloading, 1) == 1) { DownloadError = "yt-dlp is already being downloaded."; return false; }
            string dir = Path.Combine(AppPaths.Data, "bin");
            string dest = Path.Combine(dir, "yt-dlp.exe"), tmp = dest + ".download";
            string asset = Environment.Is64BitOperatingSystem ? "yt-dlp.exe" : "yt-dlp_x86.exe";
            Action<string> say = s => { if (line != null) line(s); };
            DownloadError = null;
            try
            {
                Directory.CreateDirectory(dir);
                long free = Native.FreeSpace(dir);
                if (free >= 0 && free < 100L * 1024 * 1024) throw new IOException("There isn't enough free space on " + Path.GetPathRoot(Path.GetFullPath(dir)) + ".");
                for (int attempt = 1; ; attempt++)
                {
                    say("Contacting GitHub…");
                    string sums = Text(YtDlpSource + "SHA2-256SUMS", cancelled);
                    Match m = Regex.Match(sums, @"^([0-9a-fA-F]{64})\s+\*?" + Regex.Escape(asset) + @"\s*$", RegexOptions.Multiline);
                    if (!m.Success) throw new IOException("GitHub's list of checksums could not be read.");
                    string hash = Save(YtDlpSource + asset, tmp, say, cancelled);
                    if (string.Equals(hash, m.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) break;
                    // a new release can come out between the two requests; twice in a row means something altered the file
                    if (attempt == 2) throw new IOException("The downloaded file doesn't match the checksum published by yt-dlp, so it was thrown away.");
                }
                say("Installing yt-dlp…");
                if (File.Exists(dest))
                {
                    string old = dest + ".old";
                    U.TryDelete(old);
                    try { File.Delete(dest); } catch { File.Move(dest, old); }   // a running exe can be renamed, not deleted
                }
                File.Move(tmp, dest);
                UiThread.Run(() => { Conf.S.H("Tools")["YtDlp"] = ""; Conf.S.H("Tools")["LastUpdate"] = DateTime.Now.ToString("yyyy-MM-dd"); });
                Locate();
                ReadYtDlpVersion();
                if (!File.Exists(dest)) throw new IOException("yt-dlp.exe disappeared right after the download. An antivirus program may have removed it.");
                if (YtDlpProblem != null && VersionDate(YtDlpVersion) == DateTime.MinValue)
                {
                    U.TryDelete(dest); Locate();
                    throw new IOException("yt-dlp was downloaded but doesn't run on this PC. An antivirus program may be blocking it.");
                }
                LoadVersionsAsync();
                Raise();
                say("yt-dlp " + YtDlpVersion + " saved to " + dest);
                return true;
            }
            catch (OperationCanceledException) { DownloadError = ""; say("Download cancelled."); return false; }
            catch (Exception ex)
            {
                DownloadError = Explain(ex);
                Log.Write("yt-dlp download: " + ex.Message, "warn");
                say("Download failed: " + DownloadError);
                return false;
            }
            finally { U.TryDelete(tmp); Interlocked.Exchange(ref _downloading, 0); }
        }

        static HttpWebRequest Ask(string url)
        {
            HttpWebRequest req = Net.Request(url, "SOURDOH/" + AppPaths.Version);
            req.Timeout = 30000; req.ReadWriteTimeout = 30000;
            return req;
        }

        // closes the connection as soon as the user cancels, also while the server is silent
        static IDisposable Watch(HttpWebRequest req, Func<bool> cancelled)
        {
            return new Timer(_ => { try { if (cancelled != null && cancelled()) req.Abort(); } catch { } }, null, 200, 200);
        }

        static string Text(string url, Func<bool> cancelled)
        {
            HttpWebRequest req = Ask(url);
            try
            {
                using (Watch(req, cancelled))
                using (WebResponse resp = req.GetResponse())
                using (StreamReader r = new StreamReader(resp.GetResponseStream()))
                {
                    char[] buf = new char[65536]; int n = r.ReadBlock(buf, 0, buf.Length);
                    return new string(buf, 0, n);
                }
            }
            catch (WebException) { if (cancelled != null && cancelled()) throw new OperationCanceledException(); throw; }
        }

        // downloads to a file and returns its SHA-256
        static string Save(string url, string file, Action<string> say, Func<bool> cancelled)
        {
            HttpWebRequest req = Ask(url);
            try
            {
                using (Watch(req, cancelled))
                using (WebResponse resp = req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                using (FileStream fs = File.Create(file))
                using (SHA256 sha = SHA256.Create())
                {
                    long total = resp.ContentLength, got = 0; byte[] buf = new byte[81920]; int n, last = -1;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0)
                    {
                        if (cancelled != null && cancelled()) throw new OperationCanceledException();
                        fs.Write(buf, 0, n); sha.TransformBlock(buf, 0, n, null, 0); got += n;
                        if (got > 300L * 1024 * 1024) throw new IOException("The server sent something far bigger than yt-dlp.");
                        int step = total > 0 ? (int)(got * 100 / total) / 5 : (int)(got / (2 * 1024 * 1024));
                        if (step != last) { last = step; say("Downloading yt-dlp… " + (total > 0 ? step * 5 + "%" : U.FormatBytes(got))); }
                    }
                    if (total > 0 && got < total) throw new IOException("The connection was cut off before the download finished.");
                    sha.TransformFinalBlock(buf, 0, 0);
                    return BitConverter.ToString(sha.Hash).Replace("-", "");
                }
            }
            catch (Exception ex)
            {
                if (ex is OperationCanceledException || cancelled != null && cancelled()) throw new OperationCanceledException();
                throw;
            }
        }

        static string Explain(Exception ex)
        {
            WebException w = ex as WebException;
            if (w == null) return ex is UnauthorizedAccessException ? "Windows didn't allow writing to " + Path.Combine(AppPaths.Data, "bin") + "." : ex.Message;
            HttpWebResponse r = w.Response as HttpWebResponse;
            string s;
            if (r != null) s = (int)r.StatusCode == 407 ? "The proxy asks for a user name and password (Settings › Network)." : "GitHub answered with error " + (int)r.StatusCode + ". Try again in a few minutes.";
            else if (w.Status == WebExceptionStatus.NameResolutionFailure) s = "GitHub can't be reached. Check your internet connection.";
            else if (w.Status == WebExceptionStatus.ProxyNameResolutionFailure) s = "The proxy in Settings › Network can't be reached.";
            else if (w.Status == WebExceptionStatus.Timeout) s = "GitHub didn't answer in time. Check your internet connection.";
            else if (w.Status == WebExceptionStatus.TrustFailure || w.Status == WebExceptionStatus.SecureChannelFailure) s = "A secure connection to GitHub couldn't be made. Check the PC's date and time, and any antivirus or proxy that inspects traffic.";
            else s = "The connection to GitHub failed (" + w.Message.TrimEnd('.') + ").";
            return Net.SocksProxy ? s + " SOCKS proxies only work for downloads, not for this step." : s;
        }
    }
}
