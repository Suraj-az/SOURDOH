using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SOURDOH
{
    public class ThemeBase
    {
        public string Key, Label, Bg, Panel, Card, Card2, Field, Line, LineSoft, Hover, Text, Muted, Faint; public bool Dark;
        public ThemeBase(string key, string label, bool dark, params string[] c)
        {
            Key = key; Label = label; Dark = dark;
            Bg = c[0]; Panel = c[1]; Card = c[2]; Card2 = c[3]; Field = c[4]; Line = c[5]; LineSoft = c[6]; Hover = c[7]; Text = c[8]; Muted = c[9]; Faint = c[10];
        }
    }

    public static class Themes
    {
        public static readonly Dictionary<string, ThemeBase> Bases = new Dictionary<string, ThemeBase>();
        public static readonly List<string> Order = new List<string>();
        public static readonly List<Tuple<string, string, string>> Accents = new List<Tuple<string, string, string>> {
            Tuple.Create("blue", "Blue", "#3B82F6"), Tuple.Create("violet", "Violet", "#7C5CFF"), Tuple.Create("sky", "Sky", "#0EA5E9"), Tuple.Create("teal", "Teal", "#14B8A6"),
            Tuple.Create("emerald", "Emerald", "#10B981"), Tuple.Create("lime", "Lime", "#65A30D"), Tuple.Create("amber", "Amber", "#F59E0B"), Tuple.Create("orange", "Orange", "#F97316"),
            Tuple.Create("red", "Red", "#EF4444"), Tuple.Create("rose", "Rose", "#F43F5E"), Tuple.Create("pink", "Pink", "#EC4899"), Tuple.Create("slate", "Slate", "#64748B") };

        static void T(ThemeBase t) { Bases[t.Key] = t; Order.Add(t.Key); }

        static Themes()
        {
            T(new ThemeBase("midnight", "Midnight", true, "#07080B", "#0C0D11", "#111318", "#181B22", "#0B0C10", "#262A33", "#1B1E25", "#1E222A", "#ECEEF2", "#9399A6", "#5F6573"));
            T(new ThemeBase("navy", "Cobalt night", true, "#0A1020", "#0E1628", "#121C31", "#18253F", "#0C1424", "#22324F", "#1A2741", "#1C2C4B", "#E6EDF8", "#8FA2C2", "#5D7092"));
            T(new ThemeBase("graphite", "Graphite", true, "#1A1A1D", "#202023", "#252528", "#2E2E32", "#1D1D20", "#3A3A40", "#303035", "#35353B", "#EDEDEF", "#A1A1AA", "#6E6E77"));
            T(new ThemeBase("ocean", "Deep ocean", true, "#061417", "#0A1C20", "#0E2328", "#142E34", "#08181C", "#1F3D44", "#183238", "#1A3940", "#E4F2F3", "#8FB3B8", "#5B7E83"));
            T(new ThemeBase("plum", "Plum", true, "#120B18", "#170F1F", "#1D1427", "#261A33", "#140D1B", "#36264A", "#2B1F3B", "#30223F", "#F0E9F6", "#A99BB8", "#6F6180"));
            T(new ThemeBase("forest", "Forest", true, "#0A120D", "#0E1812", "#121F17", "#18291F", "#0C150F", "#24392C", "#1C2E23", "#1F3427", "#E7F1EA", "#95AE9D", "#5F7A67"));
            T(new ThemeBase("mocha", "Mocha", true, "#15100D", "#1B1511", "#211A15", "#2A211B", "#17120F", "#3A2E25", "#30261F", "#352A22", "#F3ECE6", "#B3A396", "#7A6B5F"));
            T(new ThemeBase("oled", "Pure black", true, "#000000", "#050505", "#0B0B0C", "#141416", "#070708", "#232326", "#18181A", "#1A1A1D", "#F2F2F3", "#96969C", "#5C5C62"));
            T(new ThemeBase("daylight", "Daylight", false, "#F2F4F8", "#FFFFFF", "#FFFFFF", "#EEF1F6", "#F8F9FB", "#D5DBE5", "#E3E7EE", "#E8ECF3", "#121826", "#536076", "#8A93A5"));
            T(new ThemeBase("paper", "Paper", false, "#F7F4EE", "#FFFDF9", "#FFFDF9", "#F1ECE3", "#FBF9F5", "#E0D8CB", "#EAE4DA", "#F0EAE0", "#221C15", "#6B5F52", "#9C9183"));
            T(new ThemeBase("mist", "Mist", false, "#E9EDF1", "#F6F8FA", "#F8FAFB", "#E3E8ED", "#F1F4F6", "#CBD3DC", "#DAE0E6", "#DEE4EA", "#18202A", "#566270", "#8994A1"));
            T(new ThemeBase("blossom", "Blossom", false, "#F8F1F4", "#FFFAFC", "#FFFAFC", "#F3E7EC", "#FCF7F9", "#E6D3DB", "#EFE2E8", "#F2E5EB", "#24161C", "#6E5662", "#A08994"));
        }

        public static bool WindowsLight()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return k != null && Convert.ToInt32(k.GetValue("AppsUseLightTheme", 0)) == 1;
            }
            catch { return false; }
        }

        public static string ActiveKey(Hash ui, out bool light)
        {
            string mode = ui.S("Mode");
            light = mode == "light" || (mode == "system" && WindowsLight());
            string k = light ? ui.S("LightTheme") : ui.S("DarkTheme");
            ThemeBase b;
            if (!Bases.TryGetValue(k, out b) || b.Dark == light) k = light ? "daylight" : "midnight";
            return k;
        }

        public static int[] Rgb(string h) { h = h.TrimStart('#'); if (h.Length == 8) h = h.Substring(2); return new[] { Convert.ToInt32(h.Substring(0, 2), 16), Convert.ToInt32(h.Substring(2, 2), 16), Convert.ToInt32(h.Substring(4, 2), 16) }; }

        public static string Mix(string a, string b, double t)
        {
            int[] x = Rgb(a), y = Rgb(b);
            string r = "#";
            for (int i = 0; i < 3; i++) r += ((int)Math.Round(x[i] + (y[i] - x[i]) * t)).ToString("X2");
            return r;
        }

        public static string AccentHex(string a)
        {
            if (System.Text.RegularExpressions.Regex.IsMatch(a ?? "", "^#?[0-9a-fA-F]{6}$")) return "#" + a.TrimStart('#').ToUpperInvariant();
            foreach (var t in Accents) if (t.Item1 == a) return t.Item3;
            return Accents[0].Item3;
        }

        public static Dictionary<string, string> Palette(string baseKey, string accent, out bool dark)
        {
            ThemeBase b;
            if (!Bases.TryGetValue(baseKey, out b)) b = Bases["midnight"];
            string a = AccentHex(accent);
            dark = b.Dark;
            var p = new Dictionary<string, string> {
                { "Bg", b.Bg }, { "Panel", b.Panel }, { "Card", b.Card }, { "Card2", b.Card2 }, { "Field", b.Field }, { "Line", b.Line }, { "LineSoft", b.LineSoft },
                { "Hover", b.Hover }, { "Text", b.Text }, { "Muted", b.Muted }, { "Faint", b.Faint }, { "Accent", a }, { "OnAccent", "#FFFFFF" } };
            if (b.Dark)
            {
                p["AccentHi"] = Mix(a, "#FFFFFF", 0.3); p["AccentLo"] = Mix(a, "#000000", 0.25);
                p["AccentSoft"] = Mix(b.Card, a, 0.3); p["Sel"] = Mix(b.Card2, a, 0.35); p["NavSelText"] = "#FFFFFF";
                p["RowHover"] = Mix(b.Card, b.Text, 0.035); p["RowSel"] = Mix(b.Card, a, 0.15); p["RowSelLine"] = Mix(b.Card, a, 0.45);
                p["HoverLine"] = Mix(b.Line, a, 0.4); p["Tip"] = Mix(b.Card2, a, 0.08);
                p["Thumb"] = Mix(b.Card, b.Text, 0.15); p["ThumbHi"] = Mix(b.Card, b.Text, 0.28);
                p["ToastBg"] = Mix(b.Card2, a, 0.22); p["ToastLine"] = Mix(b.Card2, a, 0.45);
                p["CodeText"] = Mix(b.Text, a, 0.25); p["PreviewBg"] = Mix(b.Bg, "#000000", 0.45);
                p["Ok"] = "#34D399"; p["Warn"] = "#FBBF24"; p["Err"] = "#F87171";
                p["OkSoft"] = Mix(b.Card, "#34D399", 0.16); p["WarnSoft"] = Mix(b.Card, "#FBBF24", 0.14); p["ErrSoft"] = Mix(b.Card, "#F87171", 0.16); p["InfoSoft"] = Mix(b.Card, a, 0.14);
            }
            else
            {
                p["AccentHi"] = Mix(a, "#000000", 0.15); p["AccentLo"] = Mix(a, "#000000", 0.3);
                p["AccentSoft"] = Mix("#FFFFFF", a, 0.14); p["Sel"] = Mix("#FFFFFF", a, 0.16); p["NavSelText"] = Mix(a, "#000000", 0.4);
                p["RowHover"] = Mix(b.Card, b.Text, 0.03); p["RowSel"] = Mix("#FFFFFF", a, 0.08); p["RowSelLine"] = Mix("#FFFFFF", a, 0.4);
                p["HoverLine"] = Mix(b.Line, a, 0.45); p["Tip"] = "#FFFFFF";
                p["Thumb"] = Mix(b.Card, b.Text, 0.18); p["ThumbHi"] = Mix(b.Card, b.Text, 0.32);
                p["ToastBg"] = Mix("#FFFFFF", a, 0.12); p["ToastLine"] = Mix("#FFFFFF", a, 0.35);
                p["CodeText"] = Mix(b.Text, a, 0.4); p["PreviewBg"] = "#E3E7EE";
                p["Ok"] = "#059669"; p["Warn"] = "#B45309"; p["Err"] = "#DC2626";
                p["OkSoft"] = Mix("#FFFFFF", "#059669", 0.1); p["WarnSoft"] = Mix("#FFFFFF", "#D97706", 0.1); p["ErrSoft"] = Mix("#FFFFFF", "#DC2626", 0.09); p["InfoSoft"] = Mix("#FFFFFF", a, 0.09);
            }
            p["Overlay"] = "#E6" + b.Bg.TrimStart('#'); p["DropBg"] = "#26" + a.TrimStart('#');
            p["HoverOverlay"] = b.Dark ? "#14FFFFFF" : "#0C000000";
            p["AccentFill"] = Mix(a, "#000000", 0.13);   // dark enough for white text
            p["ViewerBg"] = b.Dark ? Mix(b.Bg, "#000000", 0.6) : "#1B1E24";
            p["LogText"] = Mix(b.Text, b.Muted, b.Dark ? 0.35 : 0.25);
            p["GradA"] = Mix(a, "#000000", 0.1); p["GradB"] = Mix(a, "#FFFFFF", 0.28);
            return p;
        }

        public static Color Col(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }
        public static SolidColorBrush Solid(string hex) { SolidColorBrush b = new SolidColorBrush(Col(hex)); b.Freeze(); return b; }

        public static LinearGradientBrush Grad(string a, string b)
        {
            LinearGradientBrush g = new LinearGradientBrush(Col(a), Col(b), new Point(0, 0), new Point(1, 1));
            g.Freeze();
            return g;
        }

        // Applies the palette to the application's resources (every DynamicResource follows)
        public static bool Apply()
        {
            Hash ui = Conf.S.H("UI");
            bool light;
            string key = ActiveKey(ui, out light);
            bool dark;
            Dictionary<string, string> pal = Palette(key, ui.S("Accent"), out dark);
            ResourceDictionary r = Application.Current.Resources;
            foreach (var kv in pal) r[kv.Key] = Solid(kv.Value);
            r["AccentGrad"] = Grad(pal["GradA"], pal["GradB"]);
            r["Logo"] = Logo((Brush)r["AccentGrad"]);
            string font = ui.S("Font");
            try { r["UiFont"] = new FontFamily(font.Length > 0 ? font + ", Segoe UI" : "Segoe UI"); } catch { r["UiFont"] = new FontFamily("Segoe UI"); }
            r["RowPad"] = ui.B("Compact") ? new Thickness(12, 6, 12, 6) : new Thickness(12, 11, 12, 11);
            r["ThumbW"] = ui.B("Compact") ? 57.0 : 80.0; r["ThumbH"] = ui.B("Compact") ? 32.0 : 45.0;
            Native.MenusDark(dark);
            return dark;
        }

        // The app mark: a rounded tile with a downward arrow flowing into a tray
        public static DrawingImage Logo(Brush grad)
        {
            DrawingGroup dg = new DrawingGroup();
            Action<Brush, string> add = (br, geo) => dg.Children.Add(new GeometryDrawing(br, null, Geometry.Parse(geo)));
            add(grad, "M60,0 H196 A60,60 0 0 1 256,60 V196 A60,60 0 0 1 196,256 H60 A60,60 0 0 1 0,196 V60 A60,60 0 0 1 60,0 Z");
            add(Solid("#40FFFFFF"), "M70,52 C70,40 80,34 92,34 H164 C176,34 186,40 186,52 V64 H70 Z");
            add(Solid("#FFFFFFFF"), "M110,60 H146 V128 H180 L128,184 L76,128 H110 Z");
            add(Solid("#E6FFFFFF"), "M58,196 H198 A12,12 0 0 1 210,208 V212 A12,12 0 0 1 198,224 H58 A12,12 0 0 1 46,212 V208 A12,12 0 0 1 58,196 Z");
            DrawingImage img = new DrawingImage(dg);
            img.Freeze();
            return img;
        }

        public static BitmapSource LogoBitmap(int size, ImageSource logo)
        {
            DrawingVisual dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen()) dc.DrawImage(logo, new Rect(0, 0, size, size));
            RenderTargetBitmap rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        public static ImageSource DefaultLogo() { return Logo(Grad(Mix("#3B82F6", "#000000", 0.05), Mix("#3B82F6", "#22D3EE", 0.55))); }

        public static void SavePng(string path, int size, ImageSource logo)
        {
            PngBitmapEncoder enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(LogoBitmap(size, logo)));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (FileStream fs = File.Create(path)) enc.Save(fs);
        }

        public static void SaveIcon(string path, ImageSource logo)
        {
            int[] sizes = { 256, 64, 48, 40, 32, 24, 20, 16 };
            List<byte[]> pngs = new List<byte[]>();
            foreach (int s in sizes)
            {
                PngBitmapEncoder enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(LogoBitmap(s, logo)));
                using (var ms = new MemoryStream()) { enc.Save(ms); pngs.Add(ms.ToArray()); }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var fs = File.Create(path))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write((ushort)0); bw.Write((ushort)1); bw.Write((ushort)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    byte b = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
                    bw.Write(b); bw.Write(b); bw.Write((byte)0); bw.Write((byte)0);
                    bw.Write((ushort)1); bw.Write((ushort)32); bw.Write((uint)pngs[i].Length); bw.Write((uint)offset);
                    offset += pngs[i].Length;
                }
                foreach (byte[] p in pngs) bw.Write(p);
            }
        }

        public static int ColorRef(string hex) { int[] c = Rgb(hex); return c[0] + (c[1] << 8) + (c[2] << 16); }

        // animation timings baked into the theme XAML
        public static string ThemeXaml(string xaml, string level)
        {
            // hover, switch, content, distance in units, pressed size, menu, menu start
            string[] v = level == "off" ? new[] { "0:0:0", "0:0:0", "0:0:0", "0", "1", "0:0:0", "1", "0" }
                       : level == "subtle" ? new[] { "0:0:0.08", "0:0:0.1", "0:0:0.12", "0", "1", "0:0:0.08", "0", "0" }
                       : new[] { "0:0:0.083", "0:0:0.15", "0:0:0.167", "8", "0.985", "0:0:0.1", "0", "-6" };
            string[] k = { "F", "M", "L", "SLIDE", "PRESS", "O", "FROM", "DROP" };
            for (int i = 0; i < k.Length; i++) xaml = xaml.Replace("{{" + k[i] + "}}", v[i]);
            return xaml;
        }
    }

    // ---------------------------------------------------------------------------------------------
    //  Keyboard shortcut strings ("Ctrl+Shift+K")
    // ---------------------------------------------------------------------------------------------
    public static class Hotkeys
    {
        public static string FromEvent(KeyEventArgs e)
        {
            Key k = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
            if (k == Key.LeftCtrl || k == Key.RightCtrl || k == Key.LeftAlt || k == Key.RightAlt || k == Key.LeftShift || k == Key.RightShift || k == Key.LWin || k == Key.RWin || k == Key.None || k == Key.DeadCharProcessed) return null;
            return Compose(Keyboard.Modifiers, k);
        }

        public static string Compose(ModifierKeys m, Key k)
        {
            List<string> p = new List<string>();
            if ((m & ModifierKeys.Control) != 0) p.Add("Ctrl");
            if ((m & ModifierKeys.Alt) != 0) p.Add("Alt");
            if ((m & ModifierKeys.Shift) != 0) p.Add("Shift");
            if ((m & ModifierKeys.Windows) != 0) p.Add("Win");
            p.Add(k == Key.Enter ? "Return" : k.ToString());
            return string.Join("+", p);
        }

        public static string Normalize(string s)
        {
            ModifierKeys m; Key k;
            return Parse(s, out m, out k) ? Compose(m, k) : "";
        }

        public static bool Parse(string s, out ModifierKeys m, out Key k)
        {
            m = ModifierKeys.None; k = Key.None;
            if (string.IsNullOrWhiteSpace(s)) return false;
            string[] parts = s.Split('+');
            for (int i = 0; i < parts.Length; i++)
            {
                string t = parts[i].Trim();
                if (t.Length == 0 && i == parts.Length - 1) t = "OemPlus";
                if (i < parts.Length - 1)
                {
                    if (t.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || t.Equals("Control", StringComparison.OrdinalIgnoreCase)) m |= ModifierKeys.Control;
                    else if (t.Equals("Alt", StringComparison.OrdinalIgnoreCase)) m |= ModifierKeys.Alt;
                    else if (t.Equals("Shift", StringComparison.OrdinalIgnoreCase)) m |= ModifierKeys.Shift;
                    else if (t.Equals("Win", StringComparison.OrdinalIgnoreCase)) m |= ModifierKeys.Windows;
                    else return false;
                }
                else
                {
                    if (t.Equals("Enter", StringComparison.OrdinalIgnoreCase)) t = "Return";
                    if (t.Length == 1 && char.IsDigit(t[0])) t = "D" + t;
                    try { k = (Key)Enum.Parse(typeof(Key), t, true); } catch { return false; }
                }
            }
            return k != Key.None;
        }

        public static string Display(string g)
        {
            if (string.IsNullOrEmpty(g)) return "";
            List<string> o = new List<string>();
            foreach (string p in g.Split('+'))
            {
                string t = p;
                switch (p)
                {
                    case "Return": t = "Enter"; break; case "Back": t = "Backspace"; break; case "Next": t = "PageDown"; break; case "Prior": t = "PageUp"; break;
                    case "OemComma": t = ","; break; case "OemPeriod": t = "."; break; case "OemPlus": t = "="; break; case "OemMinus": t = "-"; break;
                    case "OemQuestion": t = "/"; break; case "OemOpenBrackets": t = "["; break; case "OemCloseBrackets": t = "]"; break; case "Oem1": t = ";"; break;
                    case "OemQuotes": t = "'"; break; case "Oem5": t = "\\"; break; case "Oem3": t = "`"; break; case "Escape": t = "Esc"; break; case "Capital": t = "CapsLock"; break;
                    default: if (p.Length == 2 && p[0] == 'D' && char.IsDigit(p[1])) t = p.Substring(1); break;
                }
                o.Add(t);
            }
            return string.Join(" + ", o);
        }

        public static bool ToWin32(string g, out uint mods, out uint vk)
        {
            mods = 0; vk = 0;
            ModifierKeys m; Key k;
            if (!Parse(g, out m, out k)) return false;
            if ((m & ModifierKeys.Alt) != 0) mods |= 1;
            if ((m & ModifierKeys.Control) != 0) mods |= 2;
            if ((m & ModifierKeys.Shift) != 0) mods |= 4;
            if ((m & ModifierKeys.Windows) != 0) mods |= 8;
            vk = (uint)KeyInterop.VirtualKeyFromKey(k);
            return vk != 0;
        }
    }
}
