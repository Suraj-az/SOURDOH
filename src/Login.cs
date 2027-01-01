using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SOURDOH
{
    // Browser logins handed over by the extension: the cookies of one site, kept in memory only.
    // yt-dlp gets them as a temporary cookies.txt that exists only while it runs.
    public static class BrowserLogin
    {
        class Entry { public string Text; public int Count; public DateTime At; }
        static readonly Dictionary<string, Entry> Jar = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        static readonly TimeSpan Keep = TimeSpan.FromHours(24);   // downloads may wait for the night (quiet hours)

        // short links and old names → the domain whose cookies count
        static readonly Dictionary<string, string> Alias = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "youtu.be", "youtube.com" }, { "youtube-nocookie.com", "youtube.com" }, { "redd.it", "reddit.com" }, { "fb.watch", "facebook.com" },
            { "dai.ly", "dailymotion.com" }, { "b23.tv", "bilibili.com" }, { "pin.it", "pinterest.com" }, { "twitter.com", "x.com" }, { "threads.net", "threads.com" } };

        // "when needed" (default): try without, retry with the login after a sign-in error. "always" / "never".
        public static string Mode { get { string m = Conf.S.H("Network").S("ExtLogin"); return m.Length == 0 ? "needed" : m; } }

        public static string SiteKey(string url)
        {
            try
            {
                Uri uri = new Uri(url);
                string h = uri.Host.ToLowerInvariant().TrimEnd('.');
                if (uri.HostNameType == UriHostNameType.IPv4 || uri.HostNameType == UriHostNameType.IPv6) return h;
                string[] p = h.Split('.');
                bool sld = p.Length >= 3 && p[p.Length - 1].Length == 2 && new[] { "co", "com", "net", "org", "ac", "gov", "edu", "ne", "or", "go" }.Contains(p[p.Length - 2]);   // bbc.co.uk
                string d = p.Length <= 2 ? h : string.Join(".", p.Skip(p.Length - (sld ? 3 : 2)));
                string a; return Alias.TryGetValue(d, out a) ? a : d;
            }
            catch { return null; }
        }

        // cookies as the extension sends them: { d: domain, h: hostOnly, p: path, s: secure, x: expiry (0 = session), n: name, v: value, o: httpOnly }
        public static int Put(string url, List<object> cookies)
        {
            string key = SiteKey(url);
            if (key == null || cookies == null || cookies.Count == 0) return 0;
            StringBuilder sb = new StringBuilder("# Netscape HTTP Cookie File\n");
            int n = 0;
            foreach (object o in cookies)
            {
                Hash c = o as Hash; if (c == null) continue;
                string dom = c.S("d").Trim(), name = c.S("n"), val = c.S("v"), path = c.S("p");
                if (dom.Length == 0 || name.Length == 0 || name.IndexOfAny(new[] { '\t', '\n', '\r' }) >= 0 || val.IndexOfAny(new[] { '\t', '\n', '\r' }) >= 0 || dom.IndexOfAny(new[] { '\t', '\n', '\r', ' ' }) >= 0) continue;
                bool hostOnly = c.B("h");
                string d = hostOnly ? dom.TrimStart('.') : (dom.StartsWith(".") ? dom : "." + dom);
                // only cookies that belong to this site
                string bare = d.TrimStart('.').ToLowerInvariant();
                if (!(bare == key || bare.EndsWith("." + key))) continue;
                long exp = (long)Math.Max(0, c.D("x"));
                sb.Append(c.B("o") ? "#HttpOnly_" : "").Append(d).Append('\t').Append(hostOnly ? "FALSE" : "TRUE").Append('\t').Append(path.Length > 0 ? path : "/").Append('\t')
                  .Append(c.B("s") ? "TRUE" : "FALSE").Append('\t').Append(exp).Append('\t').Append(name).Append('\t').Append(val).Append('\n');
                n++;
            }
            if (n == 0) return 0;
            lock (Jar) Jar[key] = new Entry { Text = sb.ToString(), Count = n, At = DateTime.UtcNow };
            return n;
        }

        public static bool Has(string url)
        {
            string key = SiteKey(url); if (key == null) return false;
            lock (Jar)
            {
                Entry e;
                if (!Jar.TryGetValue(key, out e)) return false;
                if (DateTime.UtcNow - e.At > Keep) { Jar.Remove(key); return false; }
                return true;
            }
        }

        public static IEnumerable<string> Sites { get { lock (Jar) return Jar.Where(kv => DateTime.UtcNow - kv.Value.At <= Keep).Select(kv => kv.Key + " (" + kv.Value.Count + ")").ToList(); } }
        public static void Forget() { lock (Jar) Jar.Clear(); }

        // a private cookies.txt for one yt-dlp run; delete it with Release
        public static string WriteFile(string url)
        {
            string key = SiteKey(url); Entry e;
            lock (Jar) { if (key == null || !Jar.TryGetValue(key, out e)) return null; }
            try
            {
                string dir = Path.Combine(AppPaths.Temp, "login");
                DirectoryInfo di = Directory.CreateDirectory(dir);
                di.Attributes |= FileAttributes.Hidden;
                string f = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".txt");
                File.WriteAllText(f, e.Text, new UTF8Encoding(false));
                return f;
            }
            catch (Exception ex) { Log.Write("Login file: " + ex.Message, "warn"); return null; }
        }

        public static void Release(string file) { if (file != null) U.TryDelete(file); }

        // leftovers from a crash
        public static void Cleanup() { U.TryDeleteDir(Path.Combine(AppPaths.Temp, "login")); }

        // errors that a signed-in session fixes
        public static bool IsAuthError(string e)
        {
            if (string.IsNullOrEmpty(e)) return false;
            string l = e.ToLowerInvariant();
            return l.Contains("sign in to confirm") || l.Contains("not a bot") || l.Contains("login required") || l.Contains("log in") || l.Contains("logged in") || l.Contains("logged-in")
                || l.Contains("authentication") || l.Contains("members-only") || l.Contains("join this channel") || l.Contains("age-restricted") || l.Contains("confirm your age")
                || l.Contains("inappropriate for some users") || l.Contains("private video") || l.Contains("granted access") || l.Contains("empty media response")
                || l.Contains("rate-limit reached") || l.Contains("requested content is not available") || l.Contains("use --cookies");
        }
    }
}
