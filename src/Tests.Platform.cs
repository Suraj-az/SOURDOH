using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace SOURDOH
{
    public static partial class Tests
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CommandLineToArgvW(string cmd, out int n);
        [DllImport("shcore.dll")] static extern int GetProcessDpiAwareness(IntPtr p, out int a);

        // settings, bridge, setup, Windows integration   (SOURDOH_TEST_ONLY=platform)
        static Dictionary<string, string> PaletteOf(string key, string accent) { bool dark; return Themes.Palette(key, accent, out dark); }
        static void TestPlatform(string work)
        {
            Section("platform");
            Hash saved = Conf.S; string file = AppPaths.SettingsFile;
            try { PlatformSettings(Path.Combine(work, "conf")); }
            finally { AppPaths.SettingsFile = file; Conf.S = saved; }
            PlatformHelpers(work);
            PlatformNotices();
            PlatformProcesses();
            PlatformIpc();
            PlatformBridge(work);
        }

        static void PlatformSettings(string dir)
        {
            Directory.CreateDirectory(dir);
            string f = AppPaths.SettingsFile = Path.Combine(dir, "settings.json");
            Conf.Load();
            Check("defaults: midnight, blue, bridge on", Conf.S.H("UI").S("DarkTheme") == "midnight" && Conf.S.H("UI").S("Accent") == "blue" && Conf.S.H("Bridge").I("Port") == 41717 && Conf.Problem == null);

            File.WriteAllText(f, "{\"UI\":{\"DarkTheme\":\"oled\",\"FutureUi\":5},\"NewSection\":{\"a\":[1,2]},\"General\":\"broken\",\"Bridge\":{\"Port\":\"abc\",\"Trusted\":7,\"AskNew\":\"false\"},\"Download\":{\"Concurrent\":[1],\"Folder\":null},\"Hotkeys\":{\"x\":\"Ctrl+X\"}}");
            Conf.Load();
            Check("old theme names survive", Conf.S.H("UI").S("DarkTheme") == "oled");
            Check("values of the wrong kind fall back to the default", Conf.S.H("General").B("CloseToTray") && Conf.S.H("Bridge").I("Port") == 41717 && Conf.S.H("Bridge")["Trusted"] is List<object> && !Conf.S.H("Bridge").B("AskNew") && Conf.S.H("Download").I("Concurrent") == 2 && Conf.S.H("Download").S("Folder").Length > 0);
            Conf.Save(); Conf.Load();
            Check("keys of a newer version are kept", Conf.S.H("UI").I("FutureUi") == 5 && ((List<object>)Conf.S.H("NewSection")["a"]).Count == 2 && Conf.S.H("Hotkeys").S("x") == "Ctrl+X");

            Conf.S.H("UI")["Accent"] = "green"; Conf.Save();
            Conf.S.H("UI")["Accent"] = "red"; Conf.Save();
            string good = File.ReadAllText(f);
            File.WriteAllText(f, good.Substring(0, good.Length / 2)); Conf.Load();
            Check("half-written settings: the last good copy is used", Conf.S.H("UI").S("Accent") == "green" && Conf.Problem != null && File.Exists(Path.Combine(dir, "settings.bad.json")), Conf.Problem);
            File.WriteAllBytes(f, new byte[5000]); Conf.Load();
            Check("zero-filled settings (power cut) are recovered", Conf.S.H("UI").S("Accent") == "green");
            File.WriteAllText(f + ".tmp", good); File.Delete(f); Conf.Load();
            Check("a save cut off between its steps is finished", Conf.S.H("UI").S("Accent") == "red");
            File.Delete(f + ".tmp"); Conf.Load();
            Check("deleted settings mean defaults, not the backup", Conf.S.H("UI").S("Accent") == "blue" && Conf.Problem == null);

            File.WriteAllText(f, good); File.SetAttributes(f, FileAttributes.ReadOnly);
            Conf.S.H("UI")["Accent"] = "teal"; Conf.Save(); Conf.Load();
            Check("a read-only settings file still saves", Conf.S.H("UI").S("Accent") == "teal");
            using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Conf.Load();
                Check("locked settings: defaults and a message", Conf.S.H("UI").S("Accent") == "blue" && Conf.Problem != null, Conf.Problem);
            }
            Conf.S.H("UI")["Accent"] = "pink"; Conf.Save(); Conf.Load();
            Check("settings that couldn't be read are never overwritten", Conf.S.H("UI").S("Accent") == "teal");

            string trouble = null; Action<string> h = m => trouble = m;
            Conf.Trouble += h; AppPaths.SettingsFile = Path.Combine(f, "x", "settings.json"); Conf.Save(); Conf.Trouble -= h; AppPaths.SettingsFile = f;
            Check("settings that can't be saved are reported", trouble != null, trouble);
        }

        static void PlatformHelpers(string work)
        {
            Func<string, bool> bad = j => { try { Json.Parse(j); return false; } catch (FormatException) { return true; } };
            Check("JSON: cut off, too deep and empty input is refused", bad("{\"a\":") && bad("{\"a\"") && bad("[1,") && bad("\"\\u12") && bad("") && bad(new string('[', 200000)) && bad(string.Concat(Enumerable.Repeat("{\"a\":", 50000))));
            Check("huge numbers don't turn negative", new Hash { { "p", 1e99 } }.I("p") == int.MaxValue && new Hash { { "p", double.NaN } }.I("p", 7) == 7);
            Check("extra arguments: quotes anywhere", string.Join("|", U.SplitArgs("--proxy=\"http://a b\" -x  \"C:\\My Folder\\\" \"\" \"say \"\"hi\"\"\" k='v'")) == "--proxy=http://a b|-x|C:\\My Folder\\||say \"hi\"|k='v'", string.Join("|", U.SplitArgs("--proxy=\"http://a b\" \"C:\\My Folder\\\"")));
            Check("safe file names", U.SafeFileName("a .") == "a" && U.SafeFileName("CON") == "_CON" && U.SafeFileName("nul.txt") == "_nul.txt" && U.SafeFileName("Console") == "Console" && U.SafeFileName(new string('x', 400)).Length <= 200 && U.SafeFileName("a:b") == "a_b");
            List<string> argv = new List<string> { @"C:\a b\x.exe", "", "plain", "with space", "q\"uote", @"end\", @"end space\", "a\\\"b", "日本 ✓ 🎬", "tab\there", "%PATH% & | ^" };
            int n; IntPtr p = CommandLineToArgvW(U.ArgString(argv), out n);
            List<string> back = Enumerable.Range(0, n).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(p, i * IntPtr.Size))).ToList();
            Check("command lines survive quotes, backslashes and Unicode", back.SequenceEqual(argv), string.Join("|", back));

            int aw; GetProcessDpiAwareness(IntPtr.Zero, out aw);
            Check("manifest: per-monitor scaling, real Windows version", aw == 2 && Environment.OSVersion.Version.Major >= 10, "awareness " + aw + ", " + Environment.OSVersion.Version);
            int tls = (int)ServicePointManager.SecurityProtocol;   // 0 = Windows chooses
            Check(".NET 4.8 behaviour: TLS 1.2 or newer", AppDomain.CurrentDomain.SetupInformation.TargetFrameworkName == ".NETFramework,Version=v4.8" && (tls == 0 || (tls & 0xC00) != 0 && (tls & 0x3F0) == 0), AppDomain.CurrentDomain.SetupInformation.TargetFrameworkName + ", " + ServicePointManager.SecurityProtocol);
            string deep = Path.Combine(work, new string('a', 120), new string('b', 120)); bool lp = false;
            try { Directory.CreateDirectory(deep); File.WriteAllText(Path.Combine(deep, "f.txt"), "x"); lp = File.Exists(Path.Combine(deep, "f.txt")); } catch (Exception ex) { Note(ex.Message); }
            using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\FileSystem"))
                Check("paths over 260 characters (where Windows allows them)", lp || U.ToNum(k.GetValue("LongPathsEnabled")) == 0, "worked: " + lp);
            Check("free space of a folder that doesn't exist yet", Native.FreeSpace(Path.Combine(work, "no", "such")) > 0 && Native.FreeSpace(@"?:\x") == -1);

            using (var off = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("off", 500, 400) { PositionX = -9000, PositionY = -7000, WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x80 }))
                Check("a window on a monitor that is gone comes back, a visible one stays put", Native.BringOnScreen(off.Handle) && !Native.BringOnScreen(off.Handle));

            // the installer's file swap
            string d = Path.Combine(work, "swap"); Directory.CreateDirectory(d);
            string src = Path.Combine(d, "new.exe"), dst = Path.Combine(d, "app.exe");
            File.WriteAllText(src, "new"); File.WriteAllText(dst, "old"); File.SetAttributes(dst, FileAttributes.ReadOnly);
            Setup.ReplaceExe(src, dst);
            Check("installing replaces a read-only exe and leaves nothing behind", File.ReadAllText(dst) == "new" && Directory.GetFiles(d).Length == 2);
            File.WriteAllText(src, "newer");
            using (new FileStream(dst, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete)) Setup.ReplaceExe(src, dst);   // like a running program
            Check("installing works while the old exe is still in use", File.ReadAllText(dst) == "newer");

            Check("test runs never save into the real Downloads folder", AppPaths.DefaultDownloads() == Path.Combine(Path.GetFullPath(AppPaths.Data), "Downloads") && AppPaths.DefaultDownloads() != AppPaths.SystemDownloads(), AppPaths.DefaultDownloads());

            // taking data along
            string a = Path.Combine(work, "from"), b = Path.Combine(work, "to"); Directory.CreateDirectory(Path.Combine(a, "bin")); Directory.CreateDirectory(b);
            File.WriteAllText(Path.Combine(a, "settings.json"), Json.Write(new Hash { { "Tools", new Hash { { "YtDlp", Path.Combine(a, @"bin\yt-dlp.exe") } } } }));
            File.WriteAllText(Path.Combine(a, "queue.json"), "[]"); File.WriteAllText(Path.Combine(a, "history.json"), "[1]"); File.WriteAllText(Path.Combine(b, "history.json"), "[2]");
            File.WriteAllText(Path.Combine(a, @"bin\yt-dlp.exe"), "tool");
            Setup.CopyData(a, b);
            Hash moved = Json.Parse(File.ReadAllText(Path.Combine(b, "settings.json"))) as Hash;
            Check("moving in: settings, queue and tools come along, nothing is overwritten", moved.H("Tools").S("YtDlp") == Path.Combine(b, @"bin\yt-dlp.exe") && File.Exists(Path.Combine(b, @"bin\yt-dlp.exe")) && File.Exists(Path.Combine(b, "queue.json")) && File.ReadAllText(Path.Combine(b, "history.json")) == "[2]");
            Check("Windows entries of another copy are recognised", AppCore.OtherCopy("\"" + dst + "\" --tray") && !AppCore.OtherCopy("\"" + AppPaths.Exe + "\"") && !AppCore.OtherCopy("\"C:\\gone\\SOURDOH.exe\"") && !AppCore.OtherCopy(""));
        }

        static void PlatformNotices()
        {
            NoticeGroup g = new NoticeGroup("download"); string text, folder; int failed;
            Check("a few downloads are announced one by one", !g.Hold(true, "a", "C:\\x", 0) && !g.Hold(true, "a", "C:\\x", 2) && g.Held == 0);
            for (int i = 11; i >= 0; i--) g.Hold(true, "Video " + i, "C:\\x", i);
            string t = g.Take(out text, out failed, out folder);
            Check("a batch becomes one notification", t == "12 downloads finished" && failed == 0 && folder == "C:\\x" && text.EndsWith("and 10 more") && g.Held == 0 && g.Take(out text, out failed, out folder) == null, t);
            g.Hold(true, "ok", "C:\\x", 5); g.Hold(false, "bad one", null, 1); g.Hold(true, "ok2", "C:\\y", 0);
            t = g.Take(out text, out failed, out folder);
            Check("the summary names what failed first", t == "2 downloads finished, 1 failed" && failed == 1 && folder == null && text.StartsWith("Failed: bad one"), t + " / " + text.Replace("\n", " / "));
            string c = Toasts.Clean("a\u0001b\u000B\uD83C\uDFAC\uD83D x\nnew", 100);
            Check("notification text: characters Windows refuses are dropped", c == "ab\uD83C\uDFAC x\nnew" && Toasts.Clean(new string('m', 9000), 120).Length == 120 && !char.IsHighSurrogate(U.Trunc("ab\uD83C\uDFACd", 4)[2]));
        }

        static void PlatformProcesses()
        {
            string err = null;
            try { ChildProc.Start("where.exe", new[] { new string('x', 40000) }, null, null, null, null, null).Dispose(); } catch (Exception ex) { err = ex.Message; }
            RunResult r = ChildProc.Run("where.exe", new[] { "/q", new string('x', 32000) }, 15000);
            Check("command line limit: 32,000 characters work, more gives a clear message", err != null && err.Contains("too long") && r.StartError == null, err);
            ChildProc.Run("cmd.exe", new[] { "/c", "exit" }, 10000);
            int before = Process.GetCurrentProcess().HandleCount;
            for (int i = 0; i < 40; i++) ChildProc.Run("cmd.exe", new[] { "/c", "echo x" }, 10000);
            GC.Collect(); GC.WaitForPendingFinalizers();
            int after = Process.GetCurrentProcess().HandleCount;
            Check("no handles leak from child processes", after - before < 25, before + " → " + after + " after 40 runs");
            // closing the job handle is what Windows does when SOURDOH is killed
            ChildProc p = ChildProc.Start("cmd.exe", new[] { "/c", "ping -n 60 127.0.0.1 >nul" }, null, null, null, null, null);
            Process w = Process.GetProcessById(p.Pid); IntPtr keep = w.Handle; p.Dispose();
            Check("children end with SOURDOH", w.WaitForExit(5000)); p.Kill();
        }

        static void PlatformIpc()
        {
            int got = 0;
            IpcListen(a => got += a.Count(x => x.StartsWith("C:")));
            Thread.Sleep(300);
            string pipe = "SOURDOH.Ipc." + Ipc.Suffix;
            List<System.IO.Pipes.NamedPipeClientStream> mute = new List<System.IO.Pipes.NamedPipeClientStream>();
            for (int i = 0; i < 4; i++) { var c = new System.IO.Pipes.NamedPipeClientStream(".", pipe, System.IO.Pipes.PipeDirection.InOut); c.Connect(3000); mute.Add(c); }
            Stopwatch sw = Stopwatch.StartNew(); int sent = 0;
            bool one = OnWorker(() => { for (int i = 0; i < 6; i++) if (Ipc.Send(new[] { "x" })) return true; return false; }, 25000);
            Check("clients that say nothing don't block the hand-over", one, sw.ElapsedMilliseconds + " ms");
            foreach (var c in mute) c.Dispose();
            got = 0; List<Thread> ts = new List<Thread>();
            for (int i = 0; i < 40; i++) { int k = i; Thread t = new Thread(() => { for (int n = 0; n < 5; n++) if (Ipc.Send(new[] { "C:\\Ünï\\file " + k + ".mp4" })) { Interlocked.Increment(ref sent); break; } }) { IsBackground = true }; ts.Add(t); t.Start(); }
            PumpUntil(() => got >= 40 && ts.All(t => !t.IsAlive), 20000);
            Check("40 files opened at once all arrive", sent == 40 && got == 40, sent + " sent, " + got + " arrived");
            using (var srv = new System.IO.Pipes.NamedPipeServerStream(pipe + ".hung", System.IO.Pipes.PipeDirection.InOut, 1))
            {
                sw.Restart();
                bool ok = OnWorker(() => Ipc.SendTo(pipe + ".hung", new[] { "x" }), 20000);
                Check("a copy that hangs doesn't hang the next one", !ok && sw.ElapsedMilliseconds < 10000, sw.ElapsedMilliseconds + " ms");
            }
            Ipc.Closing = true; bool late = OnWorker(() => Ipc.Send(new[] { "x" }), 15000); Ipc.Closing = false;
            Check("a copy that is exiting takes no more work", !late);
        }

        static void PlatformBridge(string work)
        {
            Section("platform: bridge");
            const int port = 41797; const string me = "Origin: chrome-extension://abcdefghijklmnop";
            Hash b = Conf.S.H("Bridge");
            b["Enabled"] = true; b["Port"] = port; b["AskNew"] = true; b["Trusted"] = new List<object> { "chrome-extension://abcdefghijklmnop" };
            Downloads.SetPaused(true);
            int asked = 0; Bridge.AskTrust = o => { asked++; return false; };
            Func<string, string, string, string[], string> call = (m, path, body, h) => OnWorker(() => Http(port, m, path, body, h), 30000);
            string[] mine = { me }, none = { };

            TcpListener block = new TcpListener(IPAddress.Loopback, port); block.ExclusiveAddressUse = true; block.Start();
            Bridge.Start();
            Check("port in use: a clear message", !Bridge.Running && Bridge.Error != null && Bridge.Error.Contains("another program"), Bridge.Error);
            block.Stop();
            PumpUntil(() => Bridge.Running, 9000);
            Check("the bridge comes back when the port is free", Bridge.Running && Bridge.Error == null);

            string r = call("POST", "/api/jobs", new string('x', 1200000), mine);
            Check("oversized request refused", r.StartsWith("HTTP/1.1 413"), First(r));
            r = call("POST", "/api/jobs", new string('[', 300000), mine);
            Check("deeply nested request refused", r.StartsWith("HTTP/1.1 400"), First(r));
            Check("made-up origins refused", call("POST", "/api/jobs", "{}", new[] { "Origin: chrome-extension://a b/<x>" }).StartsWith("HTTP/1.1 403") && call("POST", "/api/jobs", "{}", new[] { "Origin: null" }).StartsWith("HTTP/1.1 403"));

            List<TcpClient> slow = new List<TcpClient>();
            for (int i = 0; i < 12; i++) { TcpClient c = new TcpClient("127.0.0.1", port); byte[] x = Encoding.ASCII.GetBytes("GET /api/ping HT"); c.GetStream().Write(x, 0, x.Length); slow.Add(c); }
            Stopwatch sw = Stopwatch.StartNew();
            r = call("GET", "/api/ping", null, none);
            Check("clients that dawdle don't slow others down", r.StartsWith("HTTP/1.1 200") && sw.ElapsedMilliseconds < 2000, sw.ElapsedMilliseconds + " ms");
            int cut = OnWorker(() => { int n = 0; foreach (TcpClient c in slow) { c.ReceiveTimeout = 12000; try { if (c.GetStream().Read(new byte[10], 0, 10) == 0) n++; } catch (IOException ex) { SocketException se = ex.InnerException as SocketException; if (se != null && se.SocketErrorCode == SocketError.ConnectionReset) n++; } } return n; }, 20000);
            Check("they are cut off after a few seconds", cut == 12 && sw.ElapsedMilliseconds < 14000, cut + " of 12, " + sw.ElapsedMilliseconds + " ms");
            foreach (TcpClient c in slow) c.Close();
            int ok = 0; List<Thread> ts = new List<Thread>();
            for (int i = 0; i < 25; i++) { Thread t = new Thread(() => { if (Http(port, "POST", "/api/jobs", "{}", me).StartsWith("HTTP/1.1 200")) Interlocked.Increment(ref ok); }) { IsBackground = true }; ts.Add(t); t.Start(); }
            PumpUntil(() => ts.All(t => !t.IsAlive), 20000);
            Check("25 requests at once are answered", ok == 25, ok.ToString());

            // what others can see
            DlJob j = Downloads.Add("https://example.com/secret-video", Presets.Get("mp4").Options, "x", null, work, null, false);
            string seen = call("POST", "/api/jobs", "{}", mine), anon = call("GET", "/api/jobs", null, none);
            Check("only the approved extension sees what is downloaded", seen.Contains("secret-video") && anon.StartsWith("HTTP/1.1 200") && anon.Contains(j.Id) && !anon.Contains("secret-video"));
            Bridge.HoldReason = () => "Waiting for quiet hours (01:00)";
            r = call("POST", "/api/jobs", "{}", mine); Bridge.HoldReason = () => null;
            Check("jobs say why the queue waits", r.Contains("\"hold\": \"Waiting for quiet hours (01:00)\"") && seen.Contains("\"hold\": null"));

            // the app's look
            Hash ui = Conf.S.H("UI"), was = ui.Copy();
            Func<string, Hash> body2 = x => Json.Parse(x.Substring(x.IndexOf("\r\n\r\n") + 4)) as Hash;
            ui["Mode"] = "dark"; ui["DarkTheme"] = "midnight"; ui["Accent"] = "#12AB34";
            Hash th = body2(call("POST", "/api/ping", "{}", mine)).H("theme"), col = th.H("colors");
            Check("ping carries the theme", th.S("id") == "midnight|12AB34" && th.B("dark") && col.Count == 19 && col.S("accent") == "#12AB34" && PaletteOf("midnight", "#12AB34").All(x => !col.ContainsKey(char.ToLowerInvariant(x.Key[0]) + x.Key.Substring(1)) || col.S(char.ToLowerInvariant(x.Key[0]) + x.Key.Substring(1)) == x.Value) && col.Values.All(x => System.Text.RegularExpressions.Regex.IsMatch(U.Str(x), "^#[0-9A-Fa-f]{6}$")), string.Join(" ", col.Select(x => x.Key + x.Value)));
            Check("the theme isn't worked out again for every request", ReferenceEquals(Bridge.Theme(), Bridge.Theme()));
            ui["Mode"] = "light"; ui["LightTheme"] = "daylight";
            string id1 = body2(call("POST", "/api/jobs", "{}", mine)).S("themeId"); th = body2(call("POST", "/api/ping", "{}", mine)).H("theme");
            Check("a theme change shows at once", id1 == "daylight|12AB34" && th.S("id") == id1 && !th.B("dark"), id1);
            ui["Mode"] = "system";
            Check("following Windows", body2(call("GET", "/api/jobs", null, none)).S("themeId") == (Themes.WindowsLight() ? "daylight" : "midnight") + "|12AB34");
            foreach (var kv in was) ui[kv.Key] = kv.Value;

            string v = Path.Combine(work, "known clip.mp4"), exe = Path.Combine(work, "known.exe"); File.WriteAllText(v, "x"); File.WriteAllText(exe, "x");
            History.Items.Insert(0, new HistoryItem { Title = "Me at the zoo", Url = "https://www.youtube.com/watch?v=jNQXAC9IVRw", File = v, Preset = "MP4", Date = DateTime.Now });
            History.Items.Insert(0, new HistoryItem { Title = "odd", Url = "https://e.com/odd", File = exe, Date = DateTime.Now });
            string q = "/api/known?url=" + Uri.EscapeDataString("https://youtu.be/jNQXAC9IVRw");
            r = call("POST", q, "{}", mine);
            Check("known: an earlier download is recognised", r.Contains("Me at the zoo") && r.Contains("known clip.mp4") && !r.Contains(Path.GetFileName(work) + "\\\\"), First(r));
            Check("known: also with the link in the body, and null for a new one", call("POST", "/api/known", "{\"url\":\"https://www.youtube.com/watch?v=jNQXAC9IVRw\"}", mine).Contains("Me at the zoo") && call("POST", "/api/known", "{\"url\":\"https://e.com/new\"}", mine).Contains("\"known\": null"));
            Check("known: says nothing to anyone else", call("GET", q, null, none).Contains("\"known\": null"));
            List<string> opened = new List<string>(); var openWas = Bridge.OpenFile; Bridge.OpenFile = (f, rev) => opened.Add((rev ? "show " : "open ") + Path.GetFileName(f));
            Func<string, string> act = body => call("POST", "/api/action", body, mine);
            bool good = act("{\"action\":\"openKnown\",\"url\":\"https://youtu.be/jNQXAC9IVRw\"}").Contains("\"ok\": true") && act("{\"action\":\"revealKnown\",\"url\":\"https://youtu.be/jNQXAC9IVRw\"}").Contains("\"ok\": true");
            act("{\"action\":\"openKnown\",\"url\":\"https://e.com/odd\"}");
            bool refused = act("{\"action\":\"openKnown\",\"url\":\"C:\\\\Windows\\\\System32\\\\calc.exe\",\"file\":\"C:\\\\Windows\\\\System32\\\\calc.exe\"}").Contains("\"ok\": false") && act("{\"action\":\"openKnown\",\"url\":\"https://e.com/none\",\"path\":\"C:\\\\x\"}").Contains("\"ok\": false");
            Bridge.OpenFile = openWas;
            Check("openKnown opens files from the history only, programs just in their folder", good && refused && string.Join(",", opened) == "open known clip.mp4,show known clip.mp4,show known.exe", string.Join(",", opened));
            History.Items.RemoveAt(0); History.Items.RemoveAt(0);

            // approval
            string[] other = { "Origin: chrome-extension://zyxwvutsrqponmlk" };
            r = call("POST", "/api/jobs", "{}", other);
            Check("looking doesn't bring up the question", r.StartsWith("HTTP/1.1 403") && r.Contains("needsApproval") && asked == 0);
            call("POST", "/api/show", "{}", other); call("POST", "/api/show", "{}", other);
            Check("a refused extension can't keep asking", asked == 1, asked + " questions");
            r = call("POST", "/api/open", "{\"url\":\"file:///C:/Windows/win.ini\"}", mine);
            Check("open takes web links only", r.Contains("\"ok\": false"), First(r));
            Downloads.Remove(j);
            Bridge.Stop();
        }
    }
}
