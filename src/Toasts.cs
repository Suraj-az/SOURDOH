using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
#if WINRT
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;
#endif

namespace SOURDOH
{
    public class ToastButton
    {
        public string Label; public Action Run;
        public ToastButton(string label, Action run) { Label = label; Run = run; }
    }

    // Windows notifications with buttons. SOURDOH is a plain exe, so it registers its own AppUserModelID under HKCU.
    // Buttons go through sourdoh://toast links (they work even after SOURDOH restarted); the actions behind them live in memory only,
    // so a link can never ask SOURDOH to open an arbitrary file. Falls back to the tray balloon if notifications aren't available.
    public static class Toasts
    {
        public static string AumidFor(bool test) { return test ? "SOURDOH.Test" : "SOURDOH.Downloader"; }
        public static string Aumid { get { return AumidFor(Environment.GetEnvironmentVariable("SOURDOH_DATA") != null); } }
        static bool _broken; static int _failures;
        static readonly Dictionary<string, Action> Pending = new Dictionary<string, Action>();
        static readonly Queue<string> Order = new Queue<string>();

        public static bool Available
        {
            get
            {
#if WINRT
                return !_broken;
#else
                return false;
#endif
            }
        }

        // the name and icon Windows shows on SOURDOH's notifications
        public static void Register()
        {
            try
            {
                string icon = Path.Combine(AppPaths.Data, "notify-icon.png");
                ImageSource logo = Application.Current != null ? Application.Current.Resources["Logo"] as ImageSource : null;
                if (logo != null)
                {
                    BitmapSource bmp = Themes.LogoBitmap(96, logo);
                    PngBitmapEncoder enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(bmp));
                    using (FileStream fs = File.Create(icon)) enc.Save(fs);
                }
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Setup.ClassesBase + @"\AppUserModelId\" + Aumid))
                {
                    k.SetValue("DisplayName", "SOURDOH");
                    if (File.Exists(icon)) k.SetValue("IconUri", icon);
                    k.SetValue("IconBackgroundColor", "0");
                }
            }
            catch (Exception ex) { Log.Write("Notification registration: " + ex.Message, "warn"); }
        }

        public static void Unregister()
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(Setup.ClassesBase + @"\AppUserModelId\" + Aumid, false); } catch { }
        }

        // tag: a newer notification with the same tag replaces the older one
        public static bool Show(string title, string text, string image, Action body, ToastButton[] buttons, string tag = null)
        {
#if WINRT
            if (_broken) return false;
            try { ShowCore(Clean(title, 120), Clean(text, 300), image, body, buttons ?? new ToastButton[0], tag); _failures = 0; return true; }
            catch (Exception ex)
            {
                // one bad notification falls back to the balloon; only a repeated failure means Windows can't show them at all
                _broken = ++_failures >= 3;
                Log.Write("Windows notification: " + ex.Message + (_broken ? ". Using tray balloons from now on." : ""), "warn");
                return false;
            }
#else
            return false;
#endif
        }

        // video titles can hold characters XML forbids (control characters, half an emoji), and Windows refuses notifications over 5 KB
        public static string Clean(string s, int max)
        {
            StringBuilder sb = new StringBuilder();
            s = s ?? "";
            for (int i = 0; i < s.Length && sb.Length < max + 1; i++)
            {
                char c = s[i];
                if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { sb.Append(c).Append(s[++i]); continue; }
                if (char.IsSurrogate(c) || c == '\uFFFE' || c == '\uFFFF' || (c < ' ' && c != '\n')) continue;
                sb.Append(c);
            }
            return U.Trunc(sb.ToString(), max);
        }

        // sourdoh://toast?t=<token>&a=<body|b0|b1…>
        public static void Handle(string token, string action)
        {
            Action f = null;
            if (!string.IsNullOrEmpty(token)) lock (Pending) Pending.TryGetValue(token + "|" + action, out f);
            if (f != null) { try { f(); } catch (Exception ex) { Log.Write("Notification action: " + ex.Message, "warn"); } }
            else AppCore.ShowMain(null);   // from before a restart: just bring SOURDOH up
        }

        static bool ProtocolReady()
        {
            if (Environment.GetEnvironmentVariable("SOURDOH_DATA") != null || !Conf.S.H("Bridge").B("Protocol")) return false;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Setup.ProtocolKey + @"\shell\open\command"))
                    return k != null && U.Str(k.GetValue("")).IndexOf(AppPaths.Exe, StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch { return false; }
        }

        static string Esc(string s) { return System.Security.SecurityElement.Escape(s ?? "") ?? ""; }

#if WINRT
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ShowCore(string title, string text, string image, Action body, ToastButton[] buttons, string tag)
        {
            string token = Guid.NewGuid().ToString("N").Substring(0, 12);
            bool proto = ProtocolReady();
            string kind = proto ? "protocol" : "foreground";
            Func<string, string> arg = name => proto ? "sourdoh://toast?t=" + token + "&a=" + name : "t=" + token + "&a=" + name;
            lock (Pending)
            {
                if (body != null) Remember(token + "|body", body);
                for (int i = 0; i < buttons.Length; i++) Remember(token + "|b" + i, buttons[i].Run);
            }
            StringBuilder x = new StringBuilder();
            x.Append("<toast launch=\"").Append(Esc(arg("body"))).Append("\" activationType=\"").Append(kind).Append("\">");
            x.Append("<visual><binding template=\"ToastGeneric\"><text>").Append(Esc(title)).Append("</text>");
            if (!string.IsNullOrEmpty(text)) x.Append("<text>").Append(Esc(text)).Append("</text>");
            if (!string.IsNullOrEmpty(image) && File.Exists(image)) x.Append("<image placement=\"hero\" src=\"").Append(Esc(new Uri(image).AbsoluteUri)).Append("\"/>");
            x.Append("</binding></visual>");
            if (buttons.Length > 0)
            {
                x.Append("<actions>");
                for (int i = 0; i < buttons.Length && i < 5; i++)
                    x.Append("<action content=\"").Append(Esc(buttons[i].Label)).Append("\" arguments=\"").Append(Esc(arg("b" + i))).Append("\" activationType=\"").Append(kind).Append("\"/>");
                x.Append("</actions>");
            }
            x.Append("</toast>");
            XmlDocument doc = new XmlDocument();
            doc.LoadXml(x.ToString());
            ToastNotification n = new ToastNotification(doc);
            if (!string.IsNullOrEmpty(tag)) n.Tag = tag;
            if (!proto)
            {
                // without sourdoh:// links the click comes back as an event, while SOURDOH runs
                n.Activated += new Windows.Foundation.TypedEventHandler<ToastNotification, object>((s, o) =>
                {
                    ToastActivatedEventArgs a = o as ToastActivatedEventArgs;
                    if (a == null) return;
                    string q = a.Arguments ?? "";
                    string t = Part(q, "t"), ac = Part(q, "a");
                    UiThread.Post(() => Handle(t, ac));
                });
            }
            ToastNotificationManager.CreateToastNotifier(Aumid).Show(n);
        }

        // for the self-test
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int HistoryCount() { return ToastNotificationManager.History.GetHistory(Aumid).Count; }
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void ClearHistory() { ToastNotificationManager.History.Clear(Aumid); }
#else
        public static int HistoryCount() { return -1; }
        public static void ClearHistory() { }
#endif

        static void Remember(string key, Action a)
        {
            Pending[key] = a; Order.Enqueue(key);
            while (Order.Count > 400) Pending.Remove(Order.Dequeue());
        }

        static string Part(string q, string name)
        {
            foreach (string kv in q.Split('&')) { int i = kv.IndexOf('='); if (i > 0 && kv.Substring(0, i) == name) return Uri.UnescapeDataString(kv.Substring(i + 1)); }
            return "";
        }

        // a downloaded thumbnail as a file Windows can show (JPEG or PNG from the cache), or null
        public static string ThumbFile(string url)
        {
            try
            {
                string f = ThumbCache.CachedFile(url, 192);
                if (f == null) return null;
                byte[] head = new byte[4];
                using (FileStream fs = File.OpenRead(f)) fs.Read(head, 0, 4);
                string ext = head[0] == 0xFF && head[1] == 0xD8 ? ".jpg" : head[0] == 0x89 && head[1] == 0x50 ? ".png" : null;
                if (ext == null) return null;
                string dir = Path.Combine(AppPaths.Temp, "notify"); Directory.CreateDirectory(dir);
                string dest = Path.Combine(dir, Path.GetFileNameWithoutExtension(f) + ext);
                if (!File.Exists(dest)) File.Copy(f, dest, true);
                return dest;
            }
            catch { return null; }
        }
    }

    // When a big batch finishes, one notification sums it up instead of one for each file.
    public class NoticeGroup
    {
        public class Note { public bool Ok; public string Title, Folder; }
        const int Few = 3;   // fewer others still going: each one is announced on its own
        readonly List<Note> _held = new List<Note>();
        readonly string _noun;
        public NoticeGroup(string noun) { _noun = noun; }   // "download", "conversion"
        public int Held { get { return _held.Count; } }

        // busy = how many others are still running or waiting. True: held for the summary. False: announce it now.
        public bool Hold(bool ok, string title, string folder, int busy)
        {
            if (_held.Count == 0 && busy < Few) return false;
            _held.Add(new Note { Ok = ok, Title = title, Folder = folder });
            return true;
        }

        // the summary of what was held, which is empty again afterwards; folder: where all of it went, or null
        public string Take(out string text, out int failed, out string folder)
        {
            int ok = _held.Count(n => n.Ok);
            failed = _held.Count - ok; folder = null; text = "";
            if (_held.Count == 0) return null;
            string title = ok == 0 ? failed + " " + _noun + U.S(failed) + " failed" : ok + " " + _noun + U.S(ok) + " finished" + (failed > 0 ? ", " + failed + " failed" : "");
            List<Note> order = _held.OrderBy(n => n.Ok).ToList();   // the failed ones first
            text = string.Join("\n", order.Take(order.Count > 3 ? 2 : 3).Select(n => (n.Ok ? "" : "Failed: ") + U.Trunc((n.Title ?? "").Replace('\n', ' '), 60)));
            if (order.Count > 3) text += "\nand " + (order.Count - 2) + " more";
            List<string> dirs = _held.Where(n => n.Ok && !string.IsNullOrEmpty(n.Folder)).Select(n => n.Folder).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (dirs.Count == 1) folder = dirs[0];
            _held.Clear();
            return title;
        }
    }
}
