using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Microsoft.Win32;

namespace SOURDOH
{
    // The app used to be called SARDO (up to 1.1). An installed SARDO is offered as an update: SOURDOH stops it, takes over its
    // settings, queue, history and downloaded tools, and removes the old program, shortcuts and Windows entries.
    // The old data folder is left in place as a backup.
    public static class Legacy
    {
        const string Old = "SARDO";
        static string Sb { get { return Setup.Sandbox; } }
        public static string Dir { get { return Sb != null ? Path.Combine(Sb, "Programs", Old) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Old); } }
        public static string Exe { get { return Path.Combine(Dir, Old + ".exe"); } }
        public static string Data { get { return Sb != null ? Path.Combine(Sb, "AppData", Old) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Old); } }
        static string Keys { get { return @"Software\SARDO-Sandbox\" + System.IO.Path.GetFileName(Sb.TrimEnd('\\')); } }
        static string RunKey { get { return Sb != null ? Keys + @"\Run" : @"Software\Microsoft\Windows\CurrentVersion\Run"; } }
        static string ProtocolKey { get { return Sb != null ? Keys + @"\Classes\sardo" : @"Software\Classes\sardo"; } }
        static string UninstallKey { get { return Sb != null ? Keys + @"\Uninstall\SARDO" : @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SARDO"; } }
        public static string StartMenuLink { get { return Path.Combine(Path.GetDirectoryName(Setup.StartMenuLink), Old + ".lnk"); } }
        public static string DesktopLink { get { return Path.Combine(Path.GetDirectoryName(Setup.DesktopLink), Old + ".lnk"); } }

        public static bool Installed { get { return File.Exists(Exe); } }
        public static bool HasData { get { return File.Exists(Path.Combine(Data, "settings.json")); } }

        public static bool StartupOn
        {
            get
            {
                try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && U.Str(k.GetValue(Old)).IndexOf(Exe, StringComparison.OrdinalIgnoreCase) >= 0; }
                catch { return false; }
            }
        }

        // the old app's single-instance names (same per-user suffix as ours)
        static string MutexName { get { return "Local\\" + Old + ".Instance." + Ipc.Suffix; } }
        static string PipeName { get { return Old + ".Ipc." + Ipc.Suffix; } }

        public static bool Running
        {
            get { Mutex m; if (Mutex.TryOpenExisting(MutexName, out m)) { m.Dispose(); return true; } return false; }
        }

        public static bool Stop()
        {
            if (!Running) return true;
            Ipc.SendTo(PipeName, new[] { "--exit" });
            for (int i = 0; i < 100; i++)
            {
                if (!Running) { Thread.Sleep(500); return true; }
                Thread.Sleep(200);
            }
            return false;
        }

        // settings, queue, history and archive (paths inside move to the new folder), plus tools SARDO downloaded
        public static void MigrateData()
        {
            if (!HasData || File.Exists(Path.Combine(Setup.DefaultData, "settings.json"))) return;
            Setup.CopyData(Data, Setup.DefaultData);
            Log.Write("Settings, queue and history taken over from " + Data);
        }

        // after SOURDOH is installed: the old program, its shortcuts and its Windows entries go
        public static void Remove()
        {
            U.TryDelete(StartMenuLink);
            U.TryDelete(DesktopLink);
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                    if (k != null && U.Str(k.GetValue(Old)).IndexOf(Exe, StringComparison.OrdinalIgnoreCase) >= 0) k.DeleteValue(Old, false);
            }
            catch { }
            try
            {
                string cmd = "";
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(ProtocolKey + @"\shell\open\command")) if (k != null) cmd = U.Str(k.GetValue(""));
                if (cmd.IndexOf(Exe, StringComparison.OrdinalIgnoreCase) >= 0) Registry.CurrentUser.DeleteSubKeyTree(ProtocolKey, false);
            }
            catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
            for (int i = 0; i < 20 && Directory.Exists(Dir); i++)
            {
                try { Directory.Delete(Dir, true); } catch { Thread.Sleep(250); }
            }
            if (Directory.Exists(Dir))
            {
                // still locked: finish a moment later
                try
                {
                    Process.Start(new ProcessStartInfo("cmd.exe", "/d /c ping -n 6 127.0.0.1 >nul & rd /s /q \"" + Dir.TrimEnd('\\') + "\"")
                    { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Path.GetTempPath() });
                }
                catch { }
            }
            Log.Write("Removed the old SARDO from " + Dir);
        }
    }
}
