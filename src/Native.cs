using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace SOURDOH
{
    // Limits applied to a child process tree through a Windows job object.
    public class Limits
    {
        public string Priority = "Normal";   // Idle, BelowNormal, Normal, AboveNormal, High
        public int CpuCap;                   // 0 = no cap, else 1..100 (% of the whole processor)
        public int Cores;                    // 0 = all cores, else use only the first N logical cores

        public static Limits From(Hash perf, string prefix)
        {
            Limits l = new Limits();
            l.Priority = perf.S(prefix + "Priority"); if (l.Priority.Length == 0) l.Priority = "Normal";
            l.CpuCap = Math.Max(0, Math.Min(100, perf.I(prefix + "CpuCap")));
            l.Cores = Math.Max(0, Math.Min(Environment.ProcessorCount, perf.I(prefix + "Cores")));
            return l;
        }
    }

    public class RunResult { public int ExitCode; public string StdOut = "", StdErr = ""; public bool TimedOut; public string StartError; }

    // A child process started suspended inside its own job object (so the whole tree - e.g. yt-dlp's
    // PyInstaller child and the ffmpeg it spawns - can be capped, frozen and killed together), then resumed.
    // It's in the job from its first moment: put there afterwards, it stayed behind, suspended for good, when SOURDOH ended in between.
    // Output is read on background threads and handed out line by line (UTF-8).
    public sealed class ChildProc : IDisposable
    {
        IntPtr _job, _proc;
        Thread _tOut, _tErr;
        public int Pid { get; private set; }
        public bool Killed { get; private set; }
        static readonly object CreateLock = new object();
        internal static Action<IntPtr, IntPtr> TestCreated;

        public static ChildProc Start(string exe, IList<string> args, string workDir, Limits limits, IDictionary<string, string> env,
                                      Action<string> onOut, Action<string> onErr)
        {
            ChildProc cp = new ChildProc();
            try { cp.Launch(exe, args, workDir, limits, env, onOut, onErr); }
            catch { cp.Dispose(); throw; }
            return cp;
        }

        // short helper runs (version checks, probes): captures everything, enforces a timeout
        public static RunResult Run(string exe, IList<string> args, int timeoutMs = 60000, Limits limits = null, string workDir = null, IDictionary<string, string> env = null)
        {
            RunResult r = new RunResult();
            StringBuilder o = new StringBuilder(), e = new StringBuilder();
            ChildProc p;
            try { p = Start(exe, args, workDir, limits, env, l => { lock (o) o.Append(l).Append('\n'); }, l => { lock (e) e.Append(l).Append('\n'); }); }
            catch (Exception ex) { r.ExitCode = -1; r.StartError = ex.Message; r.StdErr = ex.Message; return r; }
            using (p)
            {
                if (!p.WaitForExit(timeoutMs)) { p.Kill(); r.TimedOut = true; p.WaitForExit(3000); }
                p.WaitForOutput(3000);
                r.ExitCode = r.TimedOut ? -2 : p.ExitCode;
                lock (o) r.StdOut = o.ToString();
                lock (e) r.StdErr = e.ToString();
            }
            return r;
        }

        void Launch(string exe, IList<string> args, string workDir, Limits limits, IDictionary<string, string> env, Action<string> onOut, Action<string> onErr)
        {
            if (string.IsNullOrEmpty(exe)) throw new FileNotFoundException("No program path given.");
            _job = N.CreateJobObject(IntPtr.Zero, null);
            if (_job == IntPtr.Zero) throw new InvalidOperationException("CreateJobObject failed (" + Marshal.GetLastWin32Error() + ").");
            ApplyLimits(_job, limits);

            List<string> argv = new List<string>(); argv.Add(exe); if (args != null) argv.AddRange(args);
            StringBuilder cmd = new StringBuilder(U.ArgString(argv));
            if (cmd.Length > 32766) throw new InvalidOperationException("The command is too long for Windows (" + cmd.Length + " characters, the limit is 32,766). Shorten the extra arguments or the file names.");

            IntPtr outR, outW, errR = IntPtr.Zero, errW = IntPtr.Zero, nul;
            N.SECURITY_ATTRIBUTES sa = new N.SECURITY_ATTRIBUTES(); sa.nLength = Marshal.SizeOf(sa); sa.bInheritHandle = true;
            IntPtr envBlock = IntPtr.Zero, attr = IntPtr.Zero, handleArr = IntPtr.Zero, jobArr = IntPtr.Zero;
            N.PROCESS_INFORMATION pi;
            bool started = false, inJob = false;
            lock (CreateLock)
            {
                if (!N.CreatePipe(out outR, out outW, ref sa, 0)) throw new InvalidOperationException("CreatePipe failed.");
                N.SetHandleInformation(outR, 1, 0);
                bool sepErr = onErr != null;
                if (sepErr) { if (!N.CreatePipe(out errR, out errW, ref sa, 0)) { N.CloseHandle(outR); N.CloseHandle(outW); throw new InvalidOperationException("CreatePipe failed."); } N.SetHandleInformation(errR, 1, 0); }
                nul = N.CreateFile("NUL", 0x80000000u, 3, ref sa, 3, 0, IntPtr.Zero);
                List<IntPtr> inherit = new List<IntPtr> { outW };
                if (sepErr) inherit.Add(errW);
                if (nul != IntPtr.Zero && nul != new IntPtr(-1)) inherit.Add(nul);
                try
                {
                    N.STARTUPINFOEX si = new N.STARTUPINFOEX();
                    si.StartupInfo.cb = Marshal.SizeOf(typeof(N.STARTUPINFOEX));
                    si.StartupInfo.dwFlags = 0x100; // STARTF_USESTDHANDLES
                    si.StartupInfo.hStdInput = nul; si.StartupInfo.hStdOutput = outW; si.StartupInfo.hStdError = sepErr ? errW : outW;
                    // only these handles are inherited, so pipes of parallel jobs never leak into each other
                    IntPtr size = IntPtr.Zero;
                    N.InitializeProcThreadAttributeList(IntPtr.Zero, 2, 0, ref size);
                    attr = Marshal.AllocHGlobal(size);
                    if (!N.InitializeProcThreadAttributeList(attr, 2, 0, ref size)) throw new InvalidOperationException("InitializeProcThreadAttributeList failed.");
                    handleArr = Marshal.AllocHGlobal(IntPtr.Size * inherit.Count);
                    for (int i = 0; i < inherit.Count; i++) Marshal.WriteIntPtr(handleArr, i * IntPtr.Size, inherit[i]);
                    if (!N.UpdateProcThreadAttribute(attr, 0, (IntPtr)0x20002, handleArr, (IntPtr)(IntPtr.Size * inherit.Count), IntPtr.Zero, IntPtr.Zero))
                        throw new InvalidOperationException("UpdateProcThreadAttribute failed.");
                    jobArr = Marshal.AllocHGlobal(IntPtr.Size); Marshal.WriteIntPtr(jobArr, _job);
                    inJob = N.UpdateProcThreadAttribute(attr, 0, (IntPtr)0x2000D, jobArr, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero);   // PROC_THREAD_ATTRIBUTE_JOB_LIST
                    si.lpAttributeList = attr;
                    envBlock = BuildEnv(env);
                    uint flags = 0x4 | 0x08000000 | 0x80000 | 0x400; // SUSPENDED | NO_WINDOW | EXTENDED_STARTUPINFO | UNICODE_ENVIRONMENT
                    string cwd = !string.IsNullOrEmpty(workDir) && Directory.Exists(workDir) ? workDir : null;
                    if (!N.CreateProcess(null, cmd, IntPtr.Zero, IntPtr.Zero, true, flags, envBlock, cwd, ref si, out pi))
                    {
                        int err = Marshal.GetLastWin32Error();
                        throw new System.ComponentModel.Win32Exception(err, "Could not start " + Path.GetFileName(exe) + ": " + new System.ComponentModel.Win32Exception(err).Message);
                    }
                    started = true;
                    if (TestCreated != null) TestCreated(_job, pi.hProcess);
                }
                finally
                {
                    if (!started) { N.CloseHandle(outR); if (errR != IntPtr.Zero) N.CloseHandle(errR); }
                    N.CloseHandle(outW);
                    if (errW != IntPtr.Zero) N.CloseHandle(errW);
                    if (nul != IntPtr.Zero && nul != new IntPtr(-1)) N.CloseHandle(nul);
                    if (attr != IntPtr.Zero) { N.DeleteProcThreadAttributeList(attr); Marshal.FreeHGlobal(attr); }
                    if (handleArr != IntPtr.Zero) Marshal.FreeHGlobal(handleArr);
                    if (jobArr != IntPtr.Zero) Marshal.FreeHGlobal(jobArr);
                    if (envBlock != IntPtr.Zero) Marshal.FreeHGlobal(envBlock);
                }
            }
            _proc = pi.hProcess; Pid = pi.dwProcessId;
            if (!inJob && !N.AssignProcessToJobObject(_job, _proc)) Log.Write("Job object for " + Path.GetFileName(exe) + ": error " + Marshal.GetLastWin32Error(), "warn");
            // reading starts before the process runs, so nothing is lost
            _tOut = Reader(outR, onOut);
            if (errR != IntPtr.Zero) _tErr = Reader(errR, onErr);
            if (limits != null) { uint pc = PriorityClass(limits.Priority); if (pc != 0) N.SetPriorityClass(_proc, pc); }
            N.ResumeThread(pi.hThread);
            N.CloseHandle(pi.hThread);
        }

        static Thread Reader(IntPtr h, Action<string> sink)
        {
            Thread t = new Thread(() =>
            {
                try
                {
                    using (FileStream fs = new FileStream(new SafeFileHandle(h, true), FileAccess.Read, 4096, false))
                    using (StreamReader sr = new StreamReader(fs, new UTF8Encoding(false), false, 4096))
                    {
                        string line;
                        while ((line = sr.ReadLine()) != null) { if (sink != null) { try { sink(line); } catch { } } }
                    }
                }
                catch { }
            });
            t.IsBackground = true; t.Name = "child-output";
            t.Start();
            return t;
        }

        static IntPtr BuildEnv(IDictionary<string, string> extra)
        {
            if (extra == null || extra.Count == 0) return IntPtr.Zero;
            SortedDictionary<string, string> all = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (System.Collections.DictionaryEntry kv in Environment.GetEnvironmentVariables()) all[(string)kv.Key] = (string)kv.Value;
            foreach (var kv in extra) { if (kv.Value == null) all.Remove(kv.Key); else all[kv.Key] = kv.Value; }
            StringBuilder sb = new StringBuilder();
            foreach (var kv in all) { if (kv.Key.Length == 0 || kv.Key.IndexOf('=') > 0) continue; sb.Append(kv.Key).Append('=').Append(kv.Value).Append('\0'); }
            sb.Append('\0');
            return Marshal.StringToHGlobalUni(sb.ToString());
        }

        public static uint PriorityClass(string p)
        {
            switch ((p ?? "").ToLowerInvariant())
            {
                case "idle": return 0x40;
                case "belownormal": return 0x4000;
                case "normal": return 0x20;
                case "abovenormal": return 0x8000;
                case "high": return 0x80;
            }
            return 0;
        }

        static void ApplyLimits(IntPtr job, Limits l)
        {
            N.JOBOBJECT_EXTENDED_LIMIT_INFORMATION info = new N.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            info.BasicLimitInformation.LimitFlags = 0x2000; // KILL_ON_JOB_CLOSE: if SOURDOH dies, its children die with it
            if (l != null)
            {
                uint pc = PriorityClass(l.Priority);
                if (pc != 0) { info.BasicLimitInformation.LimitFlags |= 0x20; info.BasicLimitInformation.PriorityClass = pc; }
                if (l.Cores > 0 && l.Cores < Environment.ProcessorCount)
                {
                    ulong mask = 0;
                    for (int i = 0; i < Math.Min(l.Cores, 64); i++) mask |= 1UL << i;
                    info.BasicLimitInformation.LimitFlags |= 0x10;
                    info.BasicLimitInformation.Affinity = (UIntPtr)mask;
                }
            }
            int len = Marshal.SizeOf(typeof(N.JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
            IntPtr p = Marshal.AllocHGlobal(len);
            try { Marshal.StructureToPtr(info, p, false); N.SetInformationJobObject(job, 9, p, (uint)len); }
            finally { Marshal.FreeHGlobal(p); }
            if (l != null && l.CpuCap > 0 && l.CpuCap < 100)
            {
                N.JOBOBJECT_CPU_RATE_CONTROL_INFORMATION cr = new N.JOBOBJECT_CPU_RATE_CONTROL_INFORMATION();
                cr.ControlFlags = 0x1 | 0x4; // ENABLE | HARD_CAP
                cr.CpuRate = (uint)(l.CpuCap * 100);
                int len2 = Marshal.SizeOf(cr);
                IntPtr p2 = Marshal.AllocHGlobal(len2);
                try { Marshal.StructureToPtr(cr, p2, false); N.SetInformationJobObject(job, 15, p2, (uint)len2); }
                finally { Marshal.FreeHGlobal(p2); }
            }
        }

        public bool WaitForExit(int ms) { if (_proc == IntPtr.Zero) return true; return N.WaitForSingleObject(_proc, ms < 0 ? 0xFFFFFFFF : (uint)ms) == 0; }
        public void WaitForOutput(int ms)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(ms);
            if (_tOut != null) _tOut.Join(Math.Max(0, (int)(end - DateTime.UtcNow).TotalMilliseconds));
            if (_tErr != null) _tErr.Join(Math.Max(0, (int)(end - DateTime.UtcNow).TotalMilliseconds));
        }
        public int ExitCode { get { uint c; return _proc != IntPtr.Zero && N.GetExitCodeProcess(_proc, out c) ? (int)c : -1; } }

        // the queue kills and suspends from the UI thread while a worker thread may be disposing: the lock keeps closed handles from being used
        readonly object _use = new object();
        public void Kill() { Killed = true; lock (_use) { if (_job != IntPtr.Zero) N.TerminateJobObject(_job, 1); } }

        public void Suspend() { ForEachPid(h => N.NtSuspendProcess(h)); }
        public void Resume() { ForEachPid(h => N.NtResumeProcess(h)); }

        void ForEachPid(Action<IntPtr> act)
        {
            lock (_use)
            {
                if (_job == IntPtr.Zero) return;
                int cap = 256;
                int len = 8 + IntPtr.Size * cap;
                IntPtr buf = Marshal.AllocHGlobal(len);
                try
                {
                    uint ret;
                    if (!N.QueryInformationJobObject(_job, 3, buf, (uint)len, out ret)) return;
                    int n = Marshal.ReadInt32(buf, 4);
                    for (int i = 0; i < Math.Min(n, cap); i++)
                    {
                        long pid = IntPtr.Size == 8 ? Marshal.ReadInt64(buf, 8 + i * 8) : Marshal.ReadInt32(buf, 8 + i * 4);
                        IntPtr h = N.OpenProcess(0x0800, false, (int)pid);
                        if (h == IntPtr.Zero) continue;
                        try { act(h); } catch { }
                        N.CloseHandle(h);
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }

        public void Dispose()
        {
            lock (_use)
            {
                if (_proc != IntPtr.Zero) { N.CloseHandle(_proc); _proc = IntPtr.Zero; }
                if (_job != IntPtr.Zero) { N.CloseHandle(_job); _job = IntPtr.Zero; }
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    //  Tray icon (Shell_NotifyIcon) with a native popup menu, owned by a hidden helper window
    // ---------------------------------------------------------------------------------------------
    public class TrayIcon : IDisposable
    {
        public const int CallbackMsg = 0x8000 + 21;
        IntPtr _hwnd, _icon; bool _added; string _tip = "SOURDOH";
        bool _afterDouble;
        public event Action LeftClick, DoubleClick, RightClick, BalloonClick;
        public bool Added { get { return _added; } }

        public TrayIcon(IntPtr hwnd, IntPtr icon) { _hwnd = hwnd; _icon = icon; }

        N.NOTIFYICONDATA Data(uint flags)
        {
            N.NOTIFYICONDATA d = new N.NOTIFYICONDATA();
            d.cbSize = (uint)Marshal.SizeOf(typeof(N.NOTIFYICONDATA));
            d.hWnd = _hwnd; d.uID = 1; d.uFlags = flags; d.uCallbackMessage = CallbackMsg; d.hIcon = _icon; d.szTip = _tip;
            d.szInfo = ""; d.szInfoTitle = "";
            return d;
        }

        public void Show() { N.NOTIFYICONDATA d = Data(1 | 2 | 4); _added = N.Shell_NotifyIcon(0, ref d); }
        public void Hide() { if (!_added) return; N.NOTIFYICONDATA d = Data(0); N.Shell_NotifyIcon(2, ref d); _added = false; }
        // Explorer restarted, or the taskbar was rebuilt after a scaling change (then the old icon can still be there and adding would fail)
        public void Readd() { N.NOTIFYICONDATA d = Data(0); N.Shell_NotifyIcon(2, ref d); _added = false; Show(); }

        public void SetTip(string tip)
        {
            tip = U.Trunc(tip ?? "", 120);
            if (tip == _tip) return;
            _tip = tip;
            if (!_added) return;
            N.NOTIFYICONDATA d = Data(4); N.Shell_NotifyIcon(1, ref d);
        }

        public void Balloon(string title, string text, bool warn)
        {
            if (!_added) return;
            N.NOTIFYICONDATA d = Data(0x10);
            d.szInfoTitle = U.Trunc(title ?? "", 60); d.szInfo = U.Trunc(text ?? "", 250); d.dwInfoFlags = warn ? 2u : 4u; // WARNING : USER icon
            if (!warn) d.hBalloonIcon = _icon;
            N.Shell_NotifyIcon(1, ref d);
        }

        public bool Handle(int msg, IntPtr lParam)
        {
            if (msg != CallbackMsg) return false;
            int ev = (int)(lParam.ToInt64() & 0xFFFF);
            if (ev == 0x202 && _afterDouble) _afterDouble = false;   // the second release of a double-click isn't another click
            else if (ev == 0x202 && LeftClick != null) LeftClick();
            else if (ev == 0x203) { _afterDouble = true; if (DoubleClick != null) DoubleClick(); }
            else if (ev == 0x205 && RightClick != null) RightClick();
            else if (ev == 0x405 && BalloonClick != null) BalloonClick();
            return true;
        }

        public void Dispose() { Hide(); }

        // items: label, or "-" for a separator; prefix "!" = disabled, "*" = checked. returns the 1-based index picked, 0 for none
        public static int PopupMenu(IntPtr hwnd, IList<string> items)
        {
            IntPtr m = N.CreatePopupMenu();
            try
            {
                for (int i = 0; i < items.Count; i++)
                {
                    string s = items[i];
                    if (s == "-") { N.AppendMenu(m, 0x800, IntPtr.Zero, null); continue; }
                    uint f = 0;
                    while (s.Length > 0 && (s[0] == '!' || s[0] == '*')) { f |= s[0] == '!' ? 1u : 8u; s = s.Substring(1); }
                    N.AppendMenu(m, f, (IntPtr)(i + 1), s);
                }
                N.POINT pt; N.GetCursorPos(out pt);
                N.SetForegroundWindow(hwnd);
                int r = N.TrackPopupMenuEx(m, 0x100 | 0x2 | 0x80, pt.X, pt.Y, hwnd, IntPtr.Zero);
                N.PostMessage(hwnd, 0, IntPtr.Zero, IntPtr.Zero);
                return r;
            }
            finally { N.DestroyMenu(m); }
        }
    }

    public static class Native
    {
        public static void ResumeProcess(IntPtr h) { try { N.NtResumeProcess(h); } catch { } }

        public static void TrimMemory()
        {
            try { N.SetProcessWorkingSetSize(N.GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1)); } catch { }
        }

        public static IntPtr SmallAppIcon()
        {
            try
            {
                IntPtr[] large = new IntPtr[1], small = new IntPtr[1];
                if (N.ExtractIconEx(System.Reflection.Assembly.GetEntryAssembly().Location, 0, large, small, 1) > 0)
                {
                    if (large[0] != IntPtr.Zero) N.DestroyIcon(large[0]);
                    if (small[0] != IntPtr.Zero) return small[0];
                }
            }
            catch { }
            return N.LoadIcon(IntPtr.Zero, (IntPtr)32512);
        }

        public static void StyleTitleBar(IntPtr h, int caption, int text, bool dark)
        {
            try
            {
                int one = dark ? 1 : 0;
                N.DwmSetWindowAttribute(h, 20, ref one, 4);
                if (caption >= 0) N.DwmSetWindowAttribute(h, 35, ref caption, 4);
                if (text >= 0) N.DwmSetWindowAttribute(h, 36, ref text, 4);
            }
            catch { }
        }

        // makes native popup menus (tray menu) follow the dark/light theme on Windows 10 1903+ / 11
        public static void MenusDark(bool dark)
        {
            try { N.SetPreferredAppMode(dark ? 2 : 3); N.FlushMenuThemes(); } catch { }
        }

        public static bool RegisterHotKey(IntPtr hwnd, int id, uint mods, uint vk) { return N.RegisterHotKey(hwnd, id, mods | 0x4000, vk); }
        public static void UnregisterHotKey(IntPtr hwnd, int id) { N.UnregisterHotKey(hwnd, id); }
        public static bool ListenClipboard(IntPtr hwnd, bool on) { return on ? N.AddClipboardFormatListener(hwnd) : N.RemoveClipboardFormatListener(hwnd); }
        public static void KeepAwake(bool on) { try { N.SetThreadExecutionState(on ? 0x80000001u : 0x80000000u); } catch { } }   // ES_CONTINUOUS, with ES_SYSTEM_REQUIRED
        public static bool OnBattery() { N.SYSTEM_POWER_STATUS s; return N.GetSystemPowerStatus(out s) && s.ACLineStatus == 0; }
        // SW_RESTORE only for a minimised window: it would also shrink a maximised one
        public static void ForceForeground(IntPtr h) { if (N.IsIconic(h)) N.ShowWindow(h, 9); N.SetForegroundWindow(h); }
        // lets the running copy come to the front when this one, started by the user, hands over to it
        public static void PassForeground() { try { N.AllowSetForegroundWindow(-1); } catch { } }
        // free bytes where dir is (or will be), -1 if unknown
        public static long FreeSpace(string dir)
        {
            try
            {
                string d = Path.GetFullPath(dir);
                while (!Directory.Exists(d)) { string up = Path.GetDirectoryName(d); if (string.IsNullOrEmpty(up)) break; d = up; }
                ulong a, t, f; if (N.GetDiskFreeSpaceEx(d.TrimEnd('\\') + "\\", out a, out t, out f)) return (long)a;
            }
            catch { }
            return -1;
        }

        // a saved position can point at a monitor that is gone: a window whose title bar can't be reached moves to the main screen
        public static bool BringOnScreen(IntPtr h)
        {
            N.RECT r;
            if (h == IntPtr.Zero || N.IsIconic(h) || N.IsZoomed(h) || !N.GetWindowRect(h, out r)) return false;
            N.RECT bar = new N.RECT { L = r.L + 40, T = r.T + 4, R = Math.Max(r.L + 41, r.R - 40), B = r.T + 30 };
            if (N.MonitorFromRect(ref bar, 0) != IntPtr.Zero) return false;
            N.MONITORINFO mi = new N.MONITORINFO(); mi.cbSize = Marshal.SizeOf(typeof(N.MONITORINFO));
            N.POINT zero = new N.POINT();
            if (!N.GetMonitorInfo(N.MonitorFromPoint(zero, 1), ref mi)) return false;
            int w = Math.Min(r.R - r.L, mi.rcWork.R - mi.rcWork.L), t = Math.Min(r.B - r.T, mi.rcWork.B - mi.rcWork.T);
            return N.SetWindowPos(h, IntPtr.Zero, mi.rcWork.L + (mi.rcWork.R - mi.rcWork.L - w) / 2, mi.rcWork.T + (mi.rcWork.B - mi.rcWork.T - t) / 2, w, t, 0x14);   // NOZORDER | NOACTIVATE
        }

        // a message box that works even when WPF doesn't (crashes, problems before the window exists)
        public static bool Say(string title, string text, bool ask, bool error)
        {
            uint f = 0x10000u | 0x40000u | (ask ? 4u : 0u) | (error ? 0x10u : 0x40u);   // SETFOREGROUND | TOPMOST
            return N.MessageBox(IntPtr.Zero, text, title, f) == 6;
        }
    }

    // ---------------------------------------------------------------------------------------------
    //  Folder picker (IFileOpenDialog in folder mode)
    // ---------------------------------------------------------------------------------------------
    [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class FileOpenDialogRCW { }

    [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOpenDialog
    {
        [PreserveSig] int Show(IntPtr parent);
        void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
        void SetFileTypeIndex(uint iFileType);
        void GetFileTypeIndex(out uint piFileType);
        void Advise(IntPtr pfde, out uint pdwCookie);
        void Unadvise(uint dwCookie);
        void SetOptions(uint fos);
        void GetOptions(out uint pfos);
        void SetDefaultFolder(IShellItem psi);
        void SetFolder(IShellItem psi);
        void GetFolder(out IShellItem ppsi);
        void GetCurrentSelection(out IShellItem ppsi);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
        void GetResult(out IShellItem ppsi);
        void AddPlace(IShellItem psi, int fdap);
        void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
        void Close(int hr);
        void SetClientGuid(ref Guid guid);
        void ClearClientData();
        void SetFilter(IntPtr pFilter);
        void GetResults(out IntPtr ppenum);
        void GetSelectedItems(out IntPtr ppsai);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem ppsi);
        void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        void Compare(IShellItem psi, uint hint, out int piOrder);
    }

    public static class Dialogs
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string pszPath, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IShellItem ppv);

        public static string PickFolder(IntPtr owner, string title, string initial)
        {
            IFileOpenDialog dlg = (IFileOpenDialog)new FileOpenDialogRCW();
            try
            {
                uint opts; dlg.GetOptions(out opts);
                dlg.SetOptions(opts | 0x20u | 0x40u | 0x800u); // PICKFOLDERS | FORCEFILESYSTEM | PATHMUSTEXIST
                if (!string.IsNullOrEmpty(title)) dlg.SetTitle(title);
                if (!string.IsNullOrEmpty(initial) && Directory.Exists(initial))
                {
                    try { IShellItem f; SHCreateItemFromParsingName(initial, IntPtr.Zero, typeof(IShellItem).GUID, out f); if (f != null) dlg.SetFolder(f); } catch { }
                }
                if (dlg.Show(owner) != 0) return null;
                IShellItem one; dlg.GetResult(out one);
                if (one == null) return null;
                string p; one.GetDisplayName(0x80058000u, out p);
                return string.IsNullOrEmpty(p) ? null : p;
            }
            catch { return null; }
            finally { Marshal.ReleaseComObject(dlg); }
        }
    }

    // ---------------------------------------------------------------------------------------------
    //  P/Invoke declarations
    // ---------------------------------------------------------------------------------------------
    static class N
    {
        [StructLayout(LayoutKind.Sequential)] public struct SECURITY_ATTRIBUTES { public int nLength; public IntPtr lpSecurityDescriptor; public bool bInheritHandle; }

        [StructLayout(LayoutKind.Sequential)]
        public struct STARTUPINFO
        {
            public int cb; public IntPtr lpReserved, lpDesktop, lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }
        [StructLayout(LayoutKind.Sequential)] public struct STARTUPINFOEX { public STARTUPINFO StartupInfo; public IntPtr lpAttributeList; }
        [StructLayout(LayoutKind.Sequential)] public struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

        [StructLayout(LayoutKind.Sequential)]
        public struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit; public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize; public uint ActiveProcessLimit;
            public UIntPtr Affinity; public uint PriorityClass, SchedulingClass;
        }
        [StructLayout(LayoutKind.Sequential)] public struct IO_COUNTERS { public ulong a, b, c, d, e, f; }
        [StructLayout(LayoutKind.Sequential)]
        public struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation; public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }
        [StructLayout(LayoutKind.Sequential)] public struct JOBOBJECT_CPU_RATE_CONTROL_INFORMATION { public uint ControlFlags, CpuRate; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct NOTIFYICONDATA
        {
            public uint cbSize; public IntPtr hWnd; public uint uID, uFlags, uCallbackMessage; public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
            public uint dwState, dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
            public uint uVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
            public uint dwInfoFlags; public Guid guidItem; public IntPtr hBalloonIcon;
        }
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
        [StructLayout(LayoutKind.Sequential)] public struct SYSTEM_POWER_STATUS { public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag; public int BatteryLifeTime, BatteryFullLifeTime; }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern IntPtr CreateJobObject(IntPtr sa, string name);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool SetInformationJobObject(IntPtr job, int cls, IntPtr info, uint len);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool QueryInformationJobObject(IntPtr job, int cls, IntPtr info, uint len, out uint ret);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool AssignProcessToJobObject(IntPtr job, IntPtr proc);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool TerminateJobObject(IntPtr job, uint code);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool CreatePipe(out IntPtr r, out IntPtr w, ref SECURITY_ATTRIBUTES sa, int size);
        [DllImport("kernel32.dll")] public static extern bool ProcessIdToSessionId(int pid, out int session);
        [DllImport("iphlpapi.dll")] public static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int family, int kind, uint reserved);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool SetHandleInformation(IntPtr h, uint mask, uint flags);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern IntPtr CreateFile(string name, uint access, uint share, ref SECURITY_ATTRIBUTES sa, uint disp, uint flags, IntPtr tmpl);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attr, IntPtr val, IntPtr size, IntPtr prev, IntPtr retSize);
        [DllImport("kernel32.dll")] public static extern void DeleteProcThreadAttributeList(IntPtr list);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool CreateProcess(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string cwd, ref STARTUPINFOEX si, out PROCESS_INFORMATION pi);
        [DllImport("kernel32.dll")] public static extern uint ResumeThread(IntPtr h);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] public static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32.dll")] public static extern bool GetExitCodeProcess(IntPtr h, out uint code);
        [DllImport("kernel32.dll")] public static extern bool SetPriorityClass(IntPtr h, uint cls);
        [DllImport("kernel32.dll")] public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] public static extern bool SetProcessWorkingSetSize(IntPtr h, IntPtr min, IntPtr max);
        [DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint flags);
        [DllImport("kernel32.dll")] public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool GetDiskFreeSpaceEx(string dir, out ulong avail, out ulong total, out ulong free);
        [DllImport("ntdll.dll")] public static extern int NtSuspendProcess(IntPtr h);
        [DllImport("ntdll.dll")] public static extern int NtResumeProcess(IntPtr h);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern bool Shell_NotifyIcon(uint msg, ref NOTIFYICONDATA data);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern uint ExtractIconEx(string file, int index, IntPtr[] large, IntPtr[] small, uint n);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr LoadIcon(IntPtr inst, IntPtr name);
        [DllImport("user32.dll")] public static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool AppendMenu(IntPtr m, uint flags, IntPtr id, string text);
        [DllImport("user32.dll")] public static extern int TrackPopupMenuEx(IntPtr m, uint flags, int x, int y, IntPtr hwnd, IntPtr tpm);
        [DllImport("user32.dll")] public static extern bool DestroyMenu(IntPtr m);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int t, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromRect(ref RECT r, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT p, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO mi);
        [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("user32.dll")] public static extern bool ChangeWindowMessageFilterEx(IntPtr h, uint msg, uint action, IntPtr p);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int MessageBox(IntPtr h, string text, string title, uint flags);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] public static extern bool AddClipboardFormatListener(IntPtr h);
        [DllImport("user32.dll")] public static extern bool RemoveClipboardFormatListener(IntPtr h);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
        [DllImport("uxtheme.dll", EntryPoint = "#135")] public static extern int SetPreferredAppMode(int mode);
        [DllImport("uxtheme.dll", EntryPoint = "#136")] public static extern void FlushMenuThemes();
    }
}
