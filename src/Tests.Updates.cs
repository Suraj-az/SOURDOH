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
    // the updater against a pretend GitHub on this PC, with a key made for the run
    public static partial class Tests
    {
        sealed class PretendGitHub : IDisposable
        {
            readonly TcpListener _l = new TcpListener(IPAddress.Loopback, 0);
            public readonly List<string> Seen = new List<string>();
            public Func<string, string, int, bool> Before;                 // path, Range, number of requests so far; true: drop the connection
            public readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>();
            public Func<string, int> Status = p => 200;
            public int BreakAfter = -1; public bool Ranges = true; public int DelayMs;
            volatile bool _end;
            public string Url { get { return "http://127.0.0.1:" + ((IPEndPoint)_l.LocalEndpoint).Port; } }

            public PretendGitHub() { _l.Start(); new Thread(Loop) { IsBackground = true }.Start(); }
            void Loop() { while (!_end) { try { TcpClient c = _l.AcceptTcpClient(); ThreadPool.QueueUserWorkItem(_ => { try { using (c) Serve(c); } catch { } }); } catch { return; } } }

            void Serve(TcpClient c)
            {
                NetworkStream s = c.GetStream();
                StringBuilder sb = new StringBuilder(); int b;
                while (sb.Length < 16384 && !sb.ToString().EndsWith("\r\n\r\n") && (b = s.ReadByte()) >= 0) sb.Append((char)b);
                string[] lines = sb.ToString().Split(new[] { "\r\n" }, StringSplitOptions.None);
                string path = lines[0].Split(' ')[1], range = lines.Where(l => l.StartsWith("Range:", StringComparison.OrdinalIgnoreCase)).Select(l => l.Substring(6).Trim()).FirstOrDefault();
                int n; lock (Seen) { Seen.Add(path + (range != null ? " " + range : "")); n = Seen.Count; }
                if (DelayMs > 0) Thread.Sleep(DelayMs);
                if (Before != null && Before(path, range, n)) return;
                int code = Status(path); byte[] body;
                if (code == 200 && !Files.TryGetValue(path, out body)) code = 404;
                body = code == 200 ? Files[path] : new byte[0];
                int from = 0;
                if (code == 200 && range != null && Ranges) { from = int.Parse(range.Substring(6).TrimEnd('-')); code = 206; }
                byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 " + code + " X\r\nContent-Length: " + (body.Length - from) + "\r\n" + (code == 206 ? "Content-Range: bytes " + from + "-" + (body.Length - 1) + "/" + body.Length + "\r\n" : "") + "Connection: close\r\n\r\n");
                s.Write(head, 0, head.Length);
                int len = body.Length - from; if (BreakAfter >= 0 && path.EndsWith(".exe")) len = Math.Min(len, BreakAfter);
                for (int i = 0; i < len; i += 65536) s.Write(body, from + i, Math.Min(65536, len - i));
                s.Flush();
            }
            public void Dispose() { _end = true; _l.Stop(); }
        }

        static string Hex(byte[] b, int from, int n) { return BitConverter.ToString(b, from, n).Replace("-", "").ToLowerInvariant(); }

        static string Describe(CngKey key, string version, byte[] setup, string first = "sourdoh-update 1", string size = null)
        {
            string hash; using (SHA256 sha = SHA256.Create()) hash = Hex(sha.ComputeHash(setup), 0, 32);
            string body = first + "\nversion " + version + "\nsize " + (size ?? setup.Length.ToString(U.Inv)) + "\nsha256 " + hash + "\n";
            using (ECDsaCng ec = new ECDsaCng(key)) using (SHA256 sha = SHA256.Create())
                return body + "signature " + Hex(ec.SignHash(sha.ComputeHash(Encoding.ASCII.GetBytes(body))), 0, 64) + "\n";
        }

        static void TestUpdates(string work)
        {
            Section("updates");
            string b0 = Updates.Base, a0 = Updates.Api, k0 = Updates.Key;
            CngKeyCreationParameters cp = new CngKeyCreationParameters { ExportPolicy = CngExportPolicies.AllowPlaintextExport };
            using (CngKey key = CngKey.Create(CngAlgorithm.ECDsaP256, null, cp))
            using (CngKey other = CngKey.Create(CngAlgorithm.ECDsaP256, null, cp))
            using (PretendGitHub gh = new PretendGitHub())
                try
                {
                    string pub = Hex(key.Export(CngKeyBlobFormat.EccPublicBlob), 8, 64);
                    byte[] setup = new byte[3000000]; new Random(5).NextBytes(setup);
                    string good = Describe(key, "9.8.7", setup);

                    // ---- the description
                    Release r = Release.Read(good, pub);
                    Check("a signed description is read", r != null && r.Version == "9.8.7" && r.Size == setup.Length && r.File == "SOURDOHSetup-9.8.7.exe");
                    var bad = new Dictionary<string, string> {
                        { "another key", Describe(other, "9.8.7", setup) }, { "changed version", good.Replace("9.8.7", "9.8.8") }, { "changed size", good.Replace("size 3000000", "size 3000001") },
                        { "a line more", good + "x\n" }, { "no last line end", good.TrimEnd('\n') }, { "Windows line ends", good.Replace("\n", "\r\n") }, { "a space more", good.Replace("size ", "size  ") },
                        { "another program", Describe(key, "9.8.7", setup, "pluto-update 1") }, { "a later format", Describe(key, "9.8.7", setup, "sourdoh-update 2") },
                        { "leading zero", Describe(key, "9.08.7", setup) }, { "four numbers", Describe(key, "9.8.7.1", setup) }, { "size zero", Describe(key, "9.8.7", setup, "sourdoh-update 1", "0") },
                        { "two gigabytes", Describe(key, "9.8.7", setup, "sourdoh-update 1", "2147483648") }, { "nothing", "" }, { "a web page", "<html>Sign in to this Wi-Fi</html>" }, { "too long", good + new string('x', 5000) } };
                    string passed = string.Join(", ", bad.Where(x => Release.Read(x.Value, pub) != null).Select(x => x.Key));
                    Check("anything else is refused (" + bad.Count + " kinds)", passed.Length == 0, passed);
                    Check("without a key nothing is accepted", Release.Read(good, "") == null && Release.Read(good, new string('0', 128)) == null);
                    Check("versions compare by number", Release.Compare("1.10.0", "1.9.9") > 0 && Release.Compare("1.0.0", "1.0.0") == 0 && Release.Compare("0.9.9", "1.0.0") < 0 && Release.Compare("nonsense", "0.0.1") < 0);

                    // ---- looking
                    Updates.Base = gh.Url; Updates.Api = gh.Url + "/api"; Updates.Key = pub; Updates.PauseUnit = 20;
                    const string txt = "/latest/download/sourdoh-update.txt", exe = "/download/v9.8.7/SOURDOHSetup-9.8.7.exe";
                    Func<bool> no = () => false; string err;
                    Action reset = () => { gh.Files.Clear(); lock (gh.Seen) gh.Seen.Clear(); gh.Before = null; gh.Status = p => 200; gh.BreakAfter = -1; gh.Ranges = true; gh.DelayMs = 0; };
                    gh.Files[txt] = Encoding.ASCII.GetBytes(good);
                    r = Updates.Lookup(no, out err);
                    Check("the newest release is found with one request", r != null && r.Version == "9.8.7" && gh.Seen.Count == 1, err);
                    reset(); gh.Files[txt] = Encoding.ASCII.GetBytes(good); gh.Before = (p, q, n) => n == 1;
                    Check("a dropped connection is tried again", Updates.Lookup(no, out err) != null && gh.Seen.Count == 2, err);
                    reset(); gh.Status = p => p == txt ? 503 : 200;
                    gh.Files["/api/latest"] = Encoding.UTF8.GetBytes("{\"assets\":[{\"url\":\"https://elsewhere.example/1\",\"name\":\"sourdoh-update.txt\"},{\"url\":\"" + gh.Url + "/api/assets/42\",\"name\":\"sourdoh-update.txt\"}]}");
                    gh.Files["/api/assets/42"] = Encoding.ASCII.GetBytes(good);
                    Check("GitHub's API helps out, and only its own addresses count", Updates.Lookup(no, out err) != null && gh.Seen.Last() == "/api/assets/42", err);
                    reset(); Updates.Lookup(no, out err); Check("no release yet", err == "There is no published release yet.", err);
                    reset(); gh.Status = p => 429; Updates.Lookup(no, out err); Check("rate limit is named", err.Contains("limiting"), err);
                    reset(); gh.Status = p => 500; Updates.Lookup(no, out err); Check("a problem at GitHub is named", err.Contains("error 500"), err);
                    reset(); gh.Files[txt] = Encoding.ASCII.GetBytes(bad["another key"]); r = Updates.Lookup(no, out err); Check("a wrong signature is ignored", r == null && err.Contains("isn't signed"), err);
                    reset(); gh.DelayMs = 4000; int t0 = Environment.TickCount; Updates.Lookup(() => Environment.TickCount - t0 > 300, out err);
                    Check("cancelling is quick and silent", err == "" && Environment.TickCount - t0 < 2000, (Environment.TickCount - t0) + " ms");

                    // ---- downloading
                    Release rel = Release.Read(good, pub);
                    reset(); gh.Files[exe] = setup; long top = 0; string dir;
                    using (Updates.Package p = Updates.Package.Get(rel, d => top = d, no, out err))
                    {
                        Check("the setup is downloaded and checked", p != null && top == setup.Length && File.ReadAllBytes(p.Path).SequenceEqual(setup), err);
                        dir = p == null ? "" : Path.GetDirectoryName(p.Path);
                        bool locked = false; try { using (File.OpenWrite(p.Path)) { } } catch (IOException) { locked = true; }
                        Check("nobody can change it before it runs", locked);
                    }
                    Check("and it is removed when it isn't used", !Directory.Exists(dir));
                    reset(); gh.Files[exe] = setup; gh.BreakAfter = 1200000;
                    using (Updates.Package p = Updates.Package.Get(rel, null, no, out err)) Check("a download that breaks off goes on where it stopped", p != null && gh.Seen.Count == 3 && gh.Seen[1].Contains("bytes=1200000-"), err + " " + string.Join(" | ", gh.Seen));
                    reset(); gh.Files[exe] = setup; gh.Ranges = false; gh.BreakAfter = 1200000; gh.Before = (p, q, n) => { if (n == 2) gh.BreakAfter = -1; return false; };
                    using (Updates.Package p = Updates.Package.Get(rel, null, no, out err)) Check("a server that can't resume starts over", p != null, err);
                    byte[] forged = (byte[])setup.Clone(); forged[1500000] ^= 1;
                    reset(); gh.Files[exe] = forged;
                    using (Updates.Package p = Updates.Package.Get(rel, null, no, out err)) Check("a changed file is refused", p == null && err.Contains("isn't the one"), err);
                    reset(); gh.Files[exe] = setup.Concat(new byte[10]).ToArray();
                    using (Updates.Package p = Updates.Package.Get(rel, null, no, out err)) Check("a longer file is refused", p == null && err.Contains("isn't the one"), err);
                    reset(); Updates.Package.Get(rel, null, no, out err); Check("a missing file ends with a reason", !string.IsNullOrEmpty(err), err);
                    string root = Path.Combine(AppPaths.Temp, "update");
                    Check("no leftovers", Directory.GetDirectories(root).Length == 0);
                    Directory.CreateDirectory(Path.Combine(root, "old")); File.WriteAllText(Path.Combine(root, "old", "SOURDOHSetup-1.0.0.exe"), "x"); Updates.CleanDownloads();
                    Check("setups of earlier updates are tidied up", !Directory.Exists(Path.Combine(root, "old")));

                    // ---- what the About page is told
                    Updates.ResetForTest();
                    reset(); gh.Files[txt] = Encoding.ASCII.GetBytes(good);
                    Updates.Check(false); PumpUntil(() => Updates.Step == UpdateStep.Idle, 5000);
                    Check("a check finds the new version and remembers it", Updates.Version == "9.8.7" && Conf.S.H("Updates").S("Available") == "9.8.7|3000000" && Updates.LastCheck().StartsWith("Last checked today"), Updates.Error);
                    Updates.ResetForTest(); reset(); gh.Status = p => 500; Updates.Check(true); PumpUntil(() => Updates.Step == UpdateStep.Idle, 5000);
                    Check("an automatic check fails without a word, and keeps what is known", Updates.Error == "" && Updates.Version == "9.8.7");
                    Updates.Check(false); PumpUntil(() => Updates.Step == UpdateStep.Idle, 5000); Check("the button says why it failed", Updates.Error.Contains("error 500"), Updates.Error);
                    reset(); gh.Files[txt] = Encoding.ASCII.GetBytes(Describe(key, "0.9.0", setup)); Updates.Check(false); PumpUntil(() => Updates.Step == UpdateStep.Idle, 5000);
                    Check("an older release is no update", Updates.Version == "" && Conf.S.H("Updates").S("Available") == "" && Updates.Error == "");
                    DateTime now = new DateTime(2026, 5, 5, 12, 0, 0);
                    Check("once a day, also after the clock was changed", Updates.Due("", "day", now) && !Updates.Due("2026-05-04 12:01", "day", now) && Updates.Due("2026-05-04 12:00", "day", now) && Updates.Due("2026-05-06 09:00", "month", now));
                    Check("once a week", !Updates.Due("2026-04-28 12:01", "week", now) && Updates.Due("2026-04-28 12:00", "week", now));
                    Check("once a month, by the calendar", !Updates.Due("2026-04-05 12:01", "month", now) && Updates.Due("2026-04-05 12:00", "month", now) && Updates.Due("2026-01-31 08:00", "month", new DateTime(2026, 2, 28, 8, 0, 0)));

                    // ---- by itself
                    bool wasIn = AppPaths.Installed; Hash u = Conf.S.H("Updates");
                    Func<string, bool> asks = last =>
                    {
                        Updates.ResetForTest(); reset(); gh.Files[txt] = Encoding.ASCII.GetBytes(Describe(key, "0.9.0", setup)); u["Last"] = last; u["Available"] = "";
                        Updates.Tick(); PumpUntil(() => Updates.Step == UpdateStep.Idle, 5000);
                        return gh.Seen.Count > 0;
                    };
                    try
                    {
                        AppPaths.Installed = true;
                        string d2 = DateTime.Now.AddDays(-2).ToString("yyyy-MM-dd HH:mm", U.Inv), d9 = DateTime.Now.AddDays(-9).ToString("yyyy-MM-dd HH:mm", U.Inv);
                        u["Auto"] = true; u["Every"] = "day"; bool day = asks(d2);
                        u["Every"] = "week"; bool week = !asks(d2) && asks(d9);
                        u["Every"] = "month"; bool month = !asks(d9) && asks("");
                        u["Auto"] = false; bool off = !asks("");
                        Check("it looks as often as chosen, and not at all when switched off", day && week && month && off, day + " " + week + " " + month + " " + off);
                    }
                    finally { AppPaths.Installed = wasIn; u["Auto"] = true; u["Every"] = "day"; u["Last"] = ""; }

                    // ---- the choices of earlier builds
                    string sf = AppPaths.SettingsFile, tmp = Path.Combine(work, "old-updates.json"); Hash keep = Conf.S; string got = "";
                    try
                    {
                        AppPaths.SettingsFile = tmp;
                        foreach (string mode in new[] { "off", "auto", "notify" })
                        {
                            File.WriteAllText(tmp, "{\"Updates\":{\"Mode\":\"" + mode + "\"}}"); Conf.Load();
                            Hash n = Conf.S.H("Updates"); got += n.B("Auto") + "," + n.B("Install") + "," + n.S("Every") + "," + n.ContainsKey("Mode") + " ";
                        }
                    }
                    finally { AppPaths.SettingsFile = sf; Conf.S = keep; }
                    Check("earlier choices are kept", got == "False,False,day,False True,True,day,False True,False,day,False ", got);
                    Check("a wrong call to put an update in place changes nothing", Updates.Apply(new[] { "--apply-update" }) == 2 && Updates.Apply(new[] { "--apply-update", Path.Combine(work, "nothing.exe"), "1" }) == 3);
                }
                finally { Updates.Base = b0; Updates.Api = a0; Updates.Key = k0; Updates.PauseUnit = 500; Updates.ResetForTest(); }
        }
    }
}
