using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Threading;

namespace SOURDOH
{
    // Tiny HTTP API on 127.0.0.1 for the browser extension. Only browser-extension origins (or non-browser local
    // tools) are accepted; web pages are refused, and each new extension must be approved once.
    public static class Bridge
    {
        static TcpListener _listener;
        static Thread _thread;
        public static int Port { get; private set; }
        public static string Error { get; private set; }
        public static bool Running { get { return _listener != null; } }
        public static DateTime LastContact = DateTime.MinValue;
        public static string LastOrigin;
        public static event Action StateChanged;
        public static Func<string, bool> AskTrust;          // set by the app; runs on the UI thread
        // what the download engine knows: why the queue is waiting (or null), and the earlier download of a link whose file still exists (or null)
        public static Func<string> HoldReason = () => null;
        public static Func<string, HistoryItem> FindKnown = url =>
        {
            string id = ThumbCache.YoutubeId(url);
            return History.Items.FirstOrDefault(h => !string.IsNullOrEmpty(h.File) && (h.Url == url || (id != null && ThumbCache.YoutubeId(h.Url) == id)) && File.Exists(h.File));
        };
        const int MaxClients = 32, MaxBody = 1048576, ReadSeconds = 8;
        class Refusal { public DateTime Until; public int Times; }
        static readonly Dictionary<string, ManualResetEvent> Pending = new Dictionary<string, ManualResetEvent>();
        static readonly Dictionary<string, Refusal> Refused = new Dictionary<string, Refusal>();
        static int _clients, _retries;
        static Timer _retry;

        public static void Start()
        {
            Stop();
            Hash b = Conf.S.H("Bridge");
            if (!b.B("Enabled")) { Error = null; Raise(); return; }
            Port = b.I("Port", 41717);
            _retries = 0;
            Listen(true);
        }

        static bool Listen(bool first)
        {
            string was = Error;
            try
            {
                TcpListener l = new TcpListener(IPAddress.Loopback, Port);
                l.ExclusiveAddressUse = true;
                l.Start(64);
                // .NET lets every program started from here inherit the port: after an update, the new SOURDOH found it taken by itself and the extension got no answer
                N.SetHandleInformation(l.Server.Handle, 1, 0);
                _listener = l; Error = null;
                _thread = new Thread(() => Loop(l)) { IsBackground = true, Name = "bridge" };
                _thread.Start();
                Log.Write("Browser bridge listening on 127.0.0.1:" + Port);
            }
            catch (Exception ex)
            {
                _listener = null;
                SocketException se = ex as SocketException;
                string why = se != null && se.SocketErrorCode == SocketError.AddressAlreadyInUse ? "is used by another program (or another copy of SOURDOH)"
                    : se != null && se.SocketErrorCode == SocketError.AccessDenied ? "is reserved by Windows or another program" : "is unavailable (" + ex.Message.TrimEnd('.') + ")";
                Error = "Port " + Port + " " + why + ". SOURDOH keeps trying; if this stays, pick another port here and in the extension's options.";
                if (first) Log.Write(Error, "warn");
                // try again on its own: after 5 s, then less and less often, up to every 5 minutes
                int wait = Math.Min(300, 5 << Math.Min(6, _retries++));
                if (_retry != null) _retry.Dispose();
                _retry = new Timer(_ => UiThread.Post(() => { if (_listener == null && Error != null) Listen(false); }), null, wait * 1000, Timeout.Infinite);
            }
            if (first || was != Error) Raise();
            return _listener != null;
        }

        public static void Stop()
        {
            if (_retry != null) { _retry.Dispose(); _retry = null; }
            Error = null;
            TcpListener l = _listener; _listener = null;
            if (l != null) { try { l.Stop(); } catch { } }
        }

        static void Raise() { Action a = StateChanged; if (a != null) UiThread.Post(a); }

        static void Loop(TcpListener l)
        {
            while (true)
            {
                TcpClient c;
                try { c = l.AcceptTcpClient(); }
                catch
                {
                    if (_listener != l) return;   // stopped on purpose
                    Thread.Sleep(200);            // a client that hung up while connecting must not end the bridge
                    continue;
                }
                if (Interlocked.Increment(ref _clients) > MaxClients) { Interlocked.Decrement(ref _clients); try { c.Close(); } catch { } continue; }
                // its own thread: a client that dawdles, or a question to the user, never takes one of the app's worker threads
                try
                {
                    new Thread(() =>
                    {
                        try { Handle(c); }
                        catch (IOException) { }                 // the other side went away
                        catch (Exception ex) { Log.Write("Bridge request failed: " + ex.Message, "warn"); }
                        finally { try { c.Close(); } catch { } Interlocked.Decrement(ref _clients); }
                    }, 262144) { IsBackground = true, Name = "bridge-client" }.Start();
                }
                catch { Interlocked.Decrement(ref _clients); try { c.Close(); } catch { } }
            }
        }

        // runs on the UI thread, but doesn't wait forever for it
        static void OnUi(Action a)
        {
            if (UiThread.IsUi) { a(); return; }
            Exception err = null;
            DispatcherOperation op = UiThread.D.BeginInvoke(new Action(() => { try { if (Ipc.Closing) throw new TimeoutException("SOURDOH is closing."); a(); } catch (Exception ex) { err = ex; } }), DispatcherPriority.Normal);
            if (op.Wait(TimeSpan.FromSeconds(10)) != DispatcherOperationStatus.Completed)
            {
                if (op.Abort()) throw new TimeoutException("SOURDOH is busy. Try again in a moment.");
                op.Wait();   // already at it (a long list): see it through, so the answer is true
            }
            if (err != null) throw err;
        }

        class Req { public int Bad; public string Method, Path, Query = ""; public Dictionary<string, string> H = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); public string Body = ""; }

        // reads one request within ReadSeconds in total. null = nothing usable came; Bad = the status to answer with
        static Req Read(Socket sock, NetworkStream s)
        {
            Stopwatch sw = Stopwatch.StartNew();
            Func<byte[], int, int, int> read = (b, at, n) =>
            {
                int left = ReadSeconds * 1000 - (int)sw.ElapsedMilliseconds;
                if (left <= 0) throw new IOException("too slow");
                sock.ReceiveTimeout = left;
                return s.Read(b, at, n);
            };
            byte[] buf = new byte[16384]; int len = 0, headEnd = -1;
            while (headEnd < 0)
            {
                if (len >= buf.Length) return new Req { Bad = 431 };
                int n = read(buf, len, buf.Length - len);
                if (n <= 0) return null;
                len += n;
                for (int i = Math.Max(0, len - n - 3); i + 3 < len; i++) if (buf[i] == 13 && buf[i + 1] == 10 && buf[i + 2] == 13 && buf[i + 3] == 10) { headEnd = i; break; }
            }
            string head = Encoding.ASCII.GetString(buf, 0, headEnd);
            string[] lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
            string[] rl = lines[0].Split(' ');
            if (rl.Length != 3 || !rl[2].StartsWith("HTTP/", StringComparison.Ordinal)) return new Req { Bad = 400 };
            Req r = new Req { Method = rl[0].ToUpperInvariant() };
            int q = rl[1].IndexOf('?');
            r.Path = q >= 0 ? rl[1].Substring(0, q) : rl[1]; r.Query = q >= 0 ? rl[1].Substring(q + 1) : "";
            for (int i = 1; i < lines.Length; i++) { int c = lines[i].IndexOf(':'); if (c > 0) r.H[lines[i].Substring(0, c).Trim()] = lines[i].Substring(c + 1).Trim(); }
            int clen = 0; string cl; if (r.H.TryGetValue("Content-Length", out cl) && (!int.TryParse(cl, out clen) || clen < 0)) { r.Bad = 400; return r; }
            if (r.H.ContainsKey("Transfer-Encoding")) { r.Bad = 400; return r; }
            if (clen > MaxBody) { r.Bad = 413; return r; }   // a site's cookies can run to tens of KB, never this much
            byte[] body = new byte[clen];
            int have = Math.Min(clen, len - (headEnd + 4));
            Array.Copy(buf, headEnd + 4, body, 0, Math.Max(0, have));
            while (have < clen) { int n = read(body, have, clen - have); if (n <= 0) return null; have += n; }   // hung up half-way: do nothing
            r.Body = Encoding.UTF8.GetString(body, 0, have);
            return r;
        }

        static string Reason(int code)
        {
            switch (code) { case 200: return "OK"; case 204: return "No Content"; case 403: return "Forbidden"; case 404: return "Not Found"; case 413: return "Payload Too Large"; case 431: return "Request Header Fields Too Large"; }
            return "Bad Request";
        }

        static void Send(NetworkStream s, int code, string origin, object payload)
        {
            string body = payload == null ? "" : Json.Write(payload);
            byte[] b = Encoding.UTF8.GetBytes(body);
            StringBuilder h = new StringBuilder();
            h.Append("HTTP/1.1 ").Append(code).Append(' ').Append(Reason(code)).Append("\r\n");
            h.Append("Content-Type: application/json; charset=utf-8\r\nX-Content-Type-Options: nosniff\r\nCross-Origin-Resource-Policy: same-origin\r\nCache-Control: no-store\r\nConnection: close\r\n");
            if (origin != null) h.Append("Access-Control-Allow-Origin: ").Append(origin).Append("\r\nVary: Origin\r\nAccess-Control-Allow-Methods: GET, POST, OPTIONS\r\nAccess-Control-Allow-Headers: Content-Type\r\nAccess-Control-Allow-Private-Network: true\r\nAccess-Control-Max-Age: 600\r\n");
            h.Append("Content-Length: ").Append(b.Length).Append("\r\n\r\n");
            byte[] hb = Encoding.ASCII.GetBytes(h.ToString());
            s.Write(hb, 0, hb.Length); s.Write(b, 0, b.Length); s.Flush();
        }

        static readonly Regex ExtOrigin = new Regex(@"\A(chrome-extension|moz-extension|extension|safari-web-extension)://[A-Za-z0-9._-]{8,64}\z", RegexOptions.CultureInvariant);
        static bool IsExtensionOrigin(string o) { return o != null && ExtOrigin.IsMatch(o); }

        public static bool IsTrusted(string origin)
        {
            foreach (object o in (Conf.S.H("Bridge")["Trusted"] as List<object>) ?? new List<object>()) if (U.Str(o) == origin) return true;
            return false;
        }

        // replaces the list instead of changing it: the bridge's threads may be reading the old one
        public static void SetTrusted(string origin, bool on)
        {
            List<object> l = new List<object>((Conf.S.H("Bridge")["Trusted"] as List<object>) ?? new List<object>());
            l.RemoveAll(x => U.Str(x) == origin);
            if (on) l.Add(origin);
            Conf.S.H("Bridge")["Trusted"] = l;
            if (on) lock (Pending) Refused.Remove(origin);
            Conf.Save();
        }

        static bool EnsureTrusted(string origin)
        {
            if (IsTrusted(origin)) return true;
            if (!Conf.S.H("Bridge").B("AskNew")) { OnUi(() => SetTrusted(origin, true)); return true; }
            ManualResetEvent wait; bool owner = false;
            lock (Pending)
            {
                Refusal no;
                if (Refused.TryGetValue(origin, out no) && DateTime.UtcNow < no.Until) return false;
                if (!Pending.TryGetValue(origin, out wait))
                {
                    if (Pending.Count > 0) return false;   // one question at a time
                    wait = new ManualResetEvent(false); Pending[origin] = wait; owner = true;
                }
            }
            if (owner)
            {
                bool ok = false;
                try { UiThread.Run(() => { ok = AskTrust != null && AskTrust(origin); if (ok) SetTrusted(origin, true); }); }
                catch { ok = false; }
                lock (Pending)
                {
                    Pending.Remove(origin);
                    if (!ok)
                    {
                        // an extension that keeps asking after a No waits longer each time: 1, 10, 60 minutes
                        Refusal no;
                        if (!Refused.TryGetValue(origin, out no)) Refused[origin] = no = new Refusal();
                        no.Until = DateTime.UtcNow.AddMinutes(no.Times == 0 ? 1 : no.Times == 1 ? 10 : 60); no.Times++;
                    }
                }
                wait.Set();
                return ok;
            }
            wait.WaitOne(120000);
            return IsTrusted(origin);
        }

        // The port belongs to the whole PC: with two people signed in, the browser of one would hand its links and logins to the SOURDOH of the other.
        static bool OtherUser(TcpClient c)
        {
            try
            {
                int from = ((IPEndPoint)c.Client.RemoteEndPoint).Port, to = ((IPEndPoint)c.Client.LocalEndPoint).Port, theirs, mine, pid = ClientPid(from, to);
                if (pid <= 0 || !N.ProcessIdToSessionId(pid, out theirs) || !N.ProcessIdToSessionId(System.Diagnostics.Process.GetCurrentProcess().Id, out mine) || theirs == mine) return false;
                Log.Write("Bridge: a request from another user of this PC was turned away", "warn");
                return true;
            }
            catch { return false; }
        }

        // the program at the other end of a connection on this PC, 0 = unknown
        internal static int ClientPid(int from, int to)
        {
            int size = 0; N.GetExtendedTcpTable(IntPtr.Zero, ref size, false, 2, 4, 0);   // IPv4, connections with their process
            for (int again = 0; again < 4; again++)
            {
                size += 4096;
                IntPtr mem = System.Runtime.InteropServices.Marshal.AllocHGlobal(size);
                try
                {
                    uint e = N.GetExtendedTcpTable(mem, ref size, false, 2, 4, 0);
                    if (e == 122) continue;   // it grew meanwhile
                    if (e != 0) return 0;
                    int n = System.Runtime.InteropServices.Marshal.ReadInt32(mem);
                    for (int i = 0; i < n; i++)
                    {
                        int row = 4 + i * 24, lp = System.Runtime.InteropServices.Marshal.ReadInt32(mem, row + 8), rp = System.Runtime.InteropServices.Marshal.ReadInt32(mem, row + 16);
                        if (((lp & 0xFF) << 8 | lp >> 8 & 0xFF) == from && ((rp & 0xFF) << 8 | rp >> 8 & 0xFF) == to) return System.Runtime.InteropServices.Marshal.ReadInt32(mem, row + 20);
                    }
                    return 0;
                }
                finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(mem); }
            }
            return 0;
        }

        static void Handle(TcpClient c)
        {
            c.SendTimeout = 10000;
            NetworkStream s = c.GetStream();
            Req r;
            try { r = Read(c.Client, s); }
            catch (IOException) { return; }   // too slow, or gone
            if (r == null || OtherUser(c)) return;
            if (r.Bad != 0)
            {
                Send(s, r.Bad, null, new Hash { { "ok", false }, { "error", r.Bad == 413 ? "That request is too big." : "bad request" } });
                // read what is still on its way for a moment, or Windows resets the connection and the answer is lost
                try { c.Client.Shutdown(SocketShutdown.Send); c.Client.ReceiveTimeout = 500; byte[] sink = new byte[65536]; for (int i = 0; i < 64 && s.Read(sink, 0, sink.Length) > 0; i++) { } } catch { }
                return;
            }
            string origin; r.H.TryGetValue("Origin", out origin);
            string host; r.H.TryGetValue("Host", out host);
            bool ext = IsExtensionOrigin(origin);
            string corsOrigin = ext ? origin : null;
            // DNS-rebinding and web-page protection
            if (host == null || !(host == "127.0.0.1:" + Port || host == "localhost:" + Port || host == "127.0.0.1" || host == "localhost")) { Send(s, 403, null, new Hash { { "ok", false }, { "error", "bad host" } }); return; }
            // Web pages always send Origin (POST / CORS) or Sec-Fetch-Site: same-site / cross-site (no-cors). An extension's own
            // GET carries no Origin and Sec-Fetch-Site: none, which a web page can never produce; tools like curl send neither.
            string sfs; r.H.TryGetValue("Sec-Fetch-Site", out sfs);
            bool fromBrowser = origin != null || (sfs != null && !sfs.Equals("none", StringComparison.OrdinalIgnoreCase));
            if (fromBrowser && !ext) { Send(s, 403, null, new Hash { { "ok", false }, { "error", "Only the SOURDOH browser extension may use this API." } }); return; }
            if (r.Method == "OPTIONS") { Send(s, 204, corsOrigin, null); return; }
            if (origin == null && r.Method != "GET") { Send(s, 403, null, new Hash { { "ok", false }, { "error", "Requests that change something must come from the extension." } }); return; }
            string path = r.Path;
            // the extension's panel polls about once a second: only the first contact or a different extension is news
            bool news = LastContact == DateTime.MinValue || (ext && !string.Equals(LastOrigin, origin, StringComparison.OrdinalIgnoreCase));
            LastContact = DateTime.Now; if (ext) LastOrigin = origin;
            if (news) Raise();
            if (r.Path == "/api/ping") { Send(s, 200, corsOrigin, Ping(origin, ext)); return; }
            // looking (the panel's list, the presets) never brings up the question, sending something does
            bool asks = path != "/api/jobs" && path != "/api/presets" && path != "/api/known";
            if (ext && !(asks ? EnsureTrusted(origin) : IsTrusted(origin) || !Conf.S.H("Bridge").B("AskNew"))) { Send(s, 403, corsOrigin, new Hash { { "ok", false }, { "error", "This extension isn't allowed yet. Approve it in SOURDOH (Settings › Browser)." }, { "needsApproval", true } }); return; }
            Hash body = null;
            if (r.Body.Trim().Length > 0) { try { body = Json.Parse(r.Body) as Hash; } catch { Send(s, 400, corsOrigin, new Hash { { "ok", false }, { "error", "bad json" } }); return; } }
            if (body == null) body = new Hash();
            Hash res;
            try { res = Route(r, body, ext); }
            catch (Exception ex) { res = new Hash { { "ok", false }, { "error", ex.Message } }; }
            if (Ipc.Closing && res != null && !res.B("ok")) return;   // the queue is already saved. Without an answer the extension starts SOURDOH again and sends the link there
            if (res == null) { Send(s, 404, corsOrigin, new Hash { { "ok", false }, { "error", "not found" } }); return; }
            Send(s, 200, corsOrigin, res);
        }

        public static Action<string, bool> OpenFile = (file, reveal) => { if (reveal) Shell.Reveal(file); else Shell.Open(file); };
        // only media opens in its program; anything else is shown in its folder
        static void OpenResult(string file, bool reveal) { OpenFile(file, reveal || !MainUi.IsMedia(file)); }

        // the look of the app, for the extension's panel. The id is worked out fresh each time (Windows may switch between light and dark),
        // the colours only when it changes.
        static Hash _theme;
        static readonly string[] ThemeColors = { "Bg", "Panel", "Card", "Card2", "Field", "Line", "LineSoft", "Hover", "Text", "Muted", "Faint", "Accent", "AccentHi", "AccentFill", "AccentSoft", "OnAccent", "Ok", "Warn", "Err" };
        static string ThemeId(out string key, out string accent)
        {
            bool light; key = Themes.ActiveKey(Conf.S.H("UI"), out light); accent = Themes.AccentHex(Conf.S.H("UI").S("Accent"));
            return key + "|" + accent.TrimStart('#');
        }
        internal static Hash Theme()
        {
            string key, accent, id = ThemeId(out key, out accent);
            if (_theme != null && _theme.S("id") == id) return _theme;
            bool dark; Dictionary<string, string> p = Themes.Palette(key, accent, out dark);
            Hash c = new Hash();
            foreach (string n in ThemeColors) { string v; c[char.ToLowerInvariant(n[0]) + n.Substring(1)] = p.TryGetValue(n, out v) ? v : p["Accent"]; }
            return _theme = new Hash { { "id", id }, { "dark", dark }, { "colors", c } };
        }

        static Hash Ping(string origin, bool ext)
        {
            Hash h = new Hash { { "ok", true }, { "app", "SOURDOH" }, { "version", AppPaths.Version }, { "ready", Tools.HasYtDlp } };
            if (ext) h["trusted"] = IsTrusted(origin) || !Conf.S.H("Bridge").B("AskNew");   // with asking off, any extension is accepted on first use
            OnUi(() => { h["accent"] = Themes.AccentHex(Conf.S.H("UI").S("Accent")); if (ext) h["theme"] = Theme(); });
            return h;
        }

        static bool IsWeb(string u) { return u.Length <= 8192 && (u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)); }

        // named: the request carries the origin of an approved extension. Without one (GET only) it can be any extension or local program.
        static Hash Route(Req r, Hash body, bool named)
        {
            Hash res = null;
            if (r.Path == "/api/pair" && r.Method == "POST") return new Hash { { "ok", true }, { "trusted", true } };
            if (r.Path == "/api/presets")
            {
                OnUi(() =>
                {
                    List<object> l = Presets.All().Select(p => (object)new Hash { { "id", p.Id }, { "name", p.Name }, { "hint", p.Hint ?? "" }, { "builtin", p.BuiltIn }, { "mode", p.Options.S("Mode") } }).ToList();
                    res = new Hash { { "ok", true }, { "presets", l }, { "default", Conf.S.H("Download").S("DefaultPreset") } };
                });
                return res;
            }
            if (r.Path == "/api/download" && r.Method == "POST")
            {
                List<string> urls = new List<string>();
                if (body.S("url").Length > 0) urls.Add(body.S("url"));
                List<object> many = body["urls"] as List<object>; if (many != null) foreach (object o in many) urls.Add(U.Str(o));
                urls = urls.Where(IsWeb).Distinct().Take(200).ToList();
                if (urls.Count == 0) return new Hash { { "ok", false }, { "error", "No http(s) link was sent." } };
                string preset = body.S("preset"), title = urls.Count == 1 ? U.Trunc(body.S("title").Trim(), 300) : null;
                int nc = BrowserLogin.Put(urls[0], body["cookies"] as List<object>);
                if (nc > 0) Log.Write("Browser login for " + BrowserLogin.SiteKey(urls[0]) + " received (" + nc + " cookies, kept in memory)");
                OnUi(() =>
                {
                    int n = 0; string pname = null;
                    Downloads.BeginBatch();
                    try
                    {
                    foreach (string u in urls) { DlJob j = AppCore.QuickDownload(u, preset, urls.Count == 1 && !body.B("quiet"), title); if (j != null) { n++; pname = j.PresetName; } }
                    }
                    finally { Downloads.EndBatch(); }
                    res = new Hash { { "ok", n > 0 }, { "queued", n }, { "preset", pname ?? "" } };
                    if (n == 0) res["error"] = "Nothing was queued.";
                });
                return res;
            }
            if (r.Path == "/api/open" && r.Method == "POST")
            {
                string u = body.S("url");
                if (u.Length > 0 && !IsWeb(u)) return new Hash { { "ok", false }, { "error", "No http(s) link was sent." } };
                BrowserLogin.Put(u, body["cookies"] as List<object>);
                OnUi(() => AppCore.OpenUrl(u));
                return new Hash { { "ok", true } };
            }
            if (r.Path == "/api/show" && r.Method == "POST") { OnUi(() => AppCore.ShowMain(body.S("page"))); return new Hash { { "ok", true } }; }
            if (r.Path == "/api/jobs")
            {
                OnUi(() =>
                {
                    List<DlJob> line = Downloads.Jobs.Where(x => x.Status == "queued").OrderBy(x => x.Order).ThenBy(x => x.Added).ToList();
                    // what is being downloaded is nobody's business but the approved extension's: anyone else sees progress without names
                    List<object> l = Downloads.Jobs.Where((x, i) => i < 30 || x.Status == "running" || (line.Count > 0 && x == line[0])).Select(j => (object)new Hash {
                        { "id", j.Id }, { "title", named ? j.DisplayTitle : "Reload the SOURDOH extension to see the name" }, { "status", j.Status }, { "statusText", j.StatusText }, { "place", line.IndexOf(j) + 1 }, { "progress", Math.Round(j.Progress, 1) },
                        { "speed", j.SpeedText }, { "eta", j.EtaText }, { "info", named ? j.Info : "" }, { "error", named ? j.Error : "" }, { "sub", named ? j.Sub : "" } }).ToList();
                    double p; string sum = Downloads.Summary(out p), k, a;
                    res = new Hash { { "ok", true }, { "jobs", l }, { "summary", sum }, { "paused", Downloads.QueuePaused }, { "hold", HoldReason() }, { "themeId", ThemeId(out k, out a) } };
                });
                return res;
            }
            if (r.Path == "/api/known")
            {
                string u = body.S("url");
                foreach (string kv in r.Query.Split('&')) if (u.Length == 0 && kv.StartsWith("url=", StringComparison.Ordinal)) u = Uri.UnescapeDataString(kv.Substring(4).Replace('+', ' '));
                res = new Hash { { "ok", true }, { "known", null } };
                if (!named || !IsWeb(u)) return res;   // which videos were downloaded is for the approved extension only
                OnUi(() =>
                {
                    HistoryItem h = FindKnown(u);
                    if (h != null) res["known"] = new Hash { { "title", h.Title ?? "" }, { "date", h.Date.ToString("o") }, { "preset", h.Preset ?? "" }, { "file", Path.GetFileName(h.File) }, { "exists", true } };
                });
                return res;
            }
            if (r.Path == "/api/action" && r.Method == "POST")
            {
                string id = body.S("id"), act = body.S("action");
                OnUi(() =>
                {
                    if (act == "pauseAll") { Downloads.SetPaused(true); res = new Hash { { "ok", true } }; return; }
                    if (act == "resumeAll") { Downloads.SetPaused(false); res = new Hash { { "ok", true } }; return; }
                    if (act == "openKnown" || act == "revealKnown")
                    {
                        // the link is looked up in the history here; a path sent by the client is never used
                        HistoryItem h = IsWeb(body.S("url")) ? FindKnown(body.S("url")) : null;
                        if (h == null) { res = new Hash { { "ok", false }, { "error", "The file isn't there any more." } }; return; }
                        OpenResult(h.File, act == "revealKnown");
                        res = new Hash { { "ok", true } }; return;
                    }
                    DlJob j = Downloads.Jobs.FirstOrDefault(x => x.Id == id);
                    if (j == null) { res = new Hash { { "ok", false }, { "error", "No such download." } }; return; }
                    switch (act)
                    {
                        case "pause": Downloads.Pause(j); break;
                        case "resume": Downloads.Resume(j); break;
                        case "cancel": Downloads.Cancel(j); break;
                        case "retry": Downloads.Retry(j); break;
                        case "open":
                            if (!File.Exists(j.OutputFile)) { res = new Hash { { "ok", false }, { "error", "The file was moved or deleted." } }; return; }
                            OpenResult(j.OutputFile, false); break;
                        case "reveal": Shell.Reveal(j.OutputFile.Length > 0 ? j.OutputFile : j.Folder); break;
                        default: res = new Hash { { "ok", false }, { "error", "Unknown action." } }; return;
                    }
                    res = new Hash { { "ok", true } };
                });
                return res;
            }
            return null;
        }
    }

    // ---------------------------------------------------------------------------------------------
    //  Single instance: a second launch hands its arguments to the running copy
    // ---------------------------------------------------------------------------------------------
    public static class Ipc
    {
        public static string Suffix
        {
            get
            {
                string d = Environment.GetEnvironmentVariable("SOURDOH_DATA") ?? Environment.GetEnvironmentVariable("SOURDOH_SETUP_SANDBOX");
                return Environment.UserName + "-" + Process.GetCurrentProcess().SessionId + (string.IsNullOrEmpty(d) ? "" : "-" + U.Sha1Hex(d, 6));
            }
        }
        public static string MutexName { get { return "Local\\SOURDOH.Instance." + Suffix; } }
        static string PipeName { get { return "SOURDOH.Ipc." + Suffix; } }

        // set while SOURDOH exits: a new copy that hands over now is not answered, so it waits and starts itself instead of losing its files
        public static volatile bool Closing;

        // several listeners, because opening many files at once starts one SOURDOH for each
        public static void StartServer(Action<string[]> onArgs)
        {
            for (int i = 0; i < Servers; i++) new Thread(() => Serve(onArgs)) { IsBackground = true, Name = "ipc" }.Start();
        }
        const int Servers = 4, MaxLine = 1048576;

        static void Serve(Action<string[]> onArgs)
        {
            bool logged = false;
            while (true)
            {
                try
                {
                    using (NamedPipeServerStream srv = new NamedPipeServerStream(PipeName, PipeDirection.InOut, Servers, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
                    {
                        srv.WaitForConnection();
                        NamedPipeServerStream x = srv;
                        using (new Timer(_ => { try { x.Dispose(); } catch { } }, null, 5000, Timeout.Infinite))   // a client that says nothing
                        {
                            string line = ReadLine(srv);
                            if (Closing || line == null) continue;
                            List<object> l = null;
                            try { l = Json.Parse(line) as List<object>; } catch { }
                            string[] args = l == null ? new string[0] : l.Select(U.Str).ToArray();
                            byte[] ok = Encoding.UTF8.GetBytes("ok\n");
                            srv.Write(ok, 0, ok.Length); srv.Flush();
                            UiThread.Post(() => onArgs(args));
                            try { srv.WaitForPipeDrain(); } catch { }
                        }
                    }
                    logged = false;
                }
                catch (Exception ex) { if (!logged && !(ex is ObjectDisposedException)) Log.Write("IPC: " + ex.Message, "warn"); logged = true; Thread.Sleep(300); }
            }
        }

        static string ReadLine(Stream s)
        {
            using (MemoryStream m = new MemoryStream())
            {
                byte[] b = new byte[4096]; int n;
                while ((n = s.Read(b, 0, b.Length)) > 0)
                {
                    int e = Array.IndexOf(b, (byte)10, 0, n);
                    m.Write(b, 0, e >= 0 ? e : n);
                    if (e >= 0) return Encoding.UTF8.GetString(m.ToArray());
                    if (m.Length > MaxLine) return null;
                }
            }
            return null;
        }

        public static bool Send(string[] args) { return SendTo(PipeName, args); }

        // false if nobody listens or there is no answer in time (a copy that hangs)
        public static bool SendTo(string pipe, string[] args)
        {
            try
            {
                Native.PassForeground();
                using (NamedPipeClientStream c = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous))
                {
                    c.Connect(3000);
                    using (new Timer(_ => { try { c.Dispose(); } catch { } }, null, 6000, Timeout.Infinite))
                    {
                        byte[] b = Encoding.UTF8.GetBytes(Json.Write(args.Cast<object>().ToList()).Replace("\r\n", " ").Replace("\n", " ") + "\n");
                        c.Write(b, 0, b.Length); c.Flush();
                        return ReadLine(c) == "ok";
                    }
                }
            }
            catch { return false; }
        }
    }
}
