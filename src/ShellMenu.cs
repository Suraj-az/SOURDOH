using System;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SOURDOH
{
    // "Convert with SOURDOH" on the right-click menu of media files, and SOURDOH under "Open with". Per-user (HKCU), nothing global.
    // On Windows 11 classic entries sit under "Show more options" (Shift+F10); the compact menu is reserved for packaged apps.
    public static class ShellMenu
    {
        const string Verb = "SOURDOH.Convert", ProgId = "SOURDOH.Media", Version = "3";
        static string Classes { get { return Setup.ClassesBase; } }

        [DllImport("shell32.dll")] static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

        static string[] Exts { get { return MainUi.MediaExt.Where(e => e != ".ico").ToArray(); } }
        static string Command(string exe) { return "\"" + exe + "\" \"%1\""; }

        public static bool IsOn(string exe)
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Classes + @"\" + ProgId))
                return k != null && U.Str(k.GetValue("SourdohMenu")) == Version && U.Str(k.GetValue("SourdohExe")).Equals(exe, StringComparison.OrdinalIgnoreCase);
        }

        // the exe these entries start, whatever version wrote them; null = there are none
        public static string Owner
        {
            get { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Classes + @"\" + ProgId)) return k == null ? null : U.Str(k.GetValue("SourdohExe")); }
        }

        public static void Apply(bool on, string exe)
        {
            try
            {
                if (on) { if (!IsOn(exe)) { Write(exe); Changed(); } }
                else
                {
                    // another copy's entries (a standalone SOURDOH next to the installed one) are left alone
                    string o = Owner;
                    if (o != null && (o.Equals(exe, StringComparison.OrdinalIgnoreCase) || !System.IO.File.Exists(o))) { Remove(); Changed(); }
                }
            }
            catch (Exception ex) { Log.Write("Explorer menu: " + ex.Message, "warn"); }
        }

        static void Write(string exe)
        {
            string icon = "\"" + exe + "\",0";
            foreach (string ext in Exts)
            {
                using (RegistryKey v = Registry.CurrentUser.CreateSubKey(Classes + @"\SystemFileAssociations\" + ext + @"\shell\" + Verb))
                {
                    v.SetValue("MUIVerb", "Convert with SOURDOH");
                    v.SetValue("Icon", icon);
                    v.SetValue("MultiSelectModel", "Player");   // without it Explorer hides the entry when more than 15 files are selected
                    using (RegistryKey c = v.CreateSubKey("command")) c.SetValue("", Command(exe));
                }
                using (RegistryKey ow = Registry.CurrentUser.CreateSubKey(Classes + @"\" + ext + @"\OpenWithProgids")) ow.SetValue(ProgId, new byte[0], RegistryValueKind.None);
            }
            using (RegistryKey p = Registry.CurrentUser.CreateSubKey(Classes + @"\" + ProgId))
            {
                p.SetValue("", "Media file");
                using (RegistryKey di = p.CreateSubKey("DefaultIcon")) di.SetValue("", icon);
                using (RegistryKey o = p.CreateSubKey(@"shell\open"))
                {
                    o.SetValue("FriendlyAppName", "SOURDOH");
                    using (RegistryKey c = o.CreateSubKey("command")) c.SetValue("", Command(exe));
                }
                p.SetValue("SourdohExe", exe);
                p.SetValue("SourdohMenu", Version);   // written last: marks a complete registration
            }
            using (RegistryKey a = Registry.CurrentUser.CreateSubKey(Classes + @"\Applications\SOURDOH.exe"))
            {
                a.SetValue("FriendlyAppName", "SOURDOH");
                using (RegistryKey c = a.CreateSubKey(@"shell\open\command")) c.SetValue("", Command(exe));
                using (RegistryKey st = a.CreateSubKey("SupportedTypes")) foreach (string ext in Exts) st.SetValue(ext, "");
            }
        }

        public static void Remove()
        {
            foreach (string ext in Exts)
            {
                string sfa = Classes + @"\SystemFileAssociations\" + ext;
                try { Registry.CurrentUser.DeleteSubKeyTree(sfa + @"\shell\" + Verb, false); } catch { }
                try { using (RegistryKey ow = Registry.CurrentUser.OpenSubKey(Classes + @"\" + ext + @"\OpenWithProgids", true)) if (ow != null) ow.DeleteValue(ProgId, false); } catch { }
                foreach (string k in new[] { sfa + @"\shell", sfa, Classes + @"\" + ext + @"\OpenWithProgids", Classes + @"\" + ext }) DropIfEmpty(k);
            }
            try { Registry.CurrentUser.DeleteSubKeyTree(Classes + @"\" + ProgId, false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(Classes + @"\Applications\SOURDOH.exe", false); } catch { }
        }

        // keys that only existed for our entries go too; anything another program keeps there stays
        static void DropIfEmpty(string key)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(key)) if (k == null || k.SubKeyCount > 0 || k.ValueCount > 0) return;
                Registry.CurrentUser.DeleteSubKey(key, false);
            }
            catch { }
        }

        static void Changed() { try { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); } catch { } }   // SHCNE_ASSOCCHANGED
    }
}
