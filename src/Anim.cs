using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace SOURDOH
{
    // Motion shared with Cobalt: new content fades in and rises 8 px in a sixth of a second. "subtle" only fades, "off" is instant,
    // and Windows' own "Animation effects" switch turns everything off.
    public static class Anim
    {
        public static string Level
        {
            get
            {
                if (!SystemParameters.ClientAreaAnimation) return "off";
                string l = Conf.S.H("UI").S("Animations");
                return l == "subtle" || l == "off" ? l : "max";
            }
        }

        static double Seconds { get { string l = Level; return l == "max" ? 0.167 : l == "subtle" ? 0.1 : 0; } }

        static DoubleAnimation To(double from, double to, double seconds)
        {
            return new DoubleAnimation(from, to, new Duration(TimeSpan.FromSeconds(seconds))) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        }

        public static void Enter(UIElement el, double rise = 8)
        {
            if (el == null) return;
            double s = Seconds;
            if (s <= 0) { el.BeginAnimation(UIElement.OpacityProperty, null); el.Opacity = 1; return; }
            el.BeginAnimation(UIElement.OpacityProperty, To(0, 1, s));
            if (rise <= 0 || Level != "max") return;
            TranslateTransform t = new TranslateTransform();
            el.RenderTransform = t;
            t.BeginAnimation(TranslateTransform.YProperty, To(rise, 0, s));
        }

        public static void FadeOut(UIElement el, Action done)
        {
            double s = Seconds;
            if (s <= 0) { if (done != null) done(); return; }
            DoubleAnimation a = To(el.Opacity, 0, s);
            if (done != null) a.Completed += (o, e) => done();
            el.BeginAnimation(UIElement.OpacityProperty, a);
        }

        // the small accent bar beside the selected navigation item slides to the new one
        public static void Glide(FrameworkElement bar, FrameworkElement item, bool vertical, bool animate = true)
        {
            UIElement area = bar == null ? null : VisualTreeHelper.GetParent(bar) as UIElement;
            if (area == null || item == null || item.ActualHeight < 1 || !item.IsVisible) return;
            Point at = item.TranslatePoint(new Point(0, 0), area);
            double to = vertical ? at.Y + (item.ActualHeight - bar.Height) / 2 : at.X + (item.ActualWidth - bar.Width) / 2;
            TranslateTransform move = bar.RenderTransform as TranslateTransform;
            bool first = move == null || move.IsFrozen;
            if (first) bar.RenderTransform = move = new TranslateTransform();
            DependencyProperty axis = vertical ? TranslateTransform.YProperty : TranslateTransform.XProperty;
            double from = vertical ? move.Y : move.X, s = animate ? Seconds : 0;
            bar.Visibility = Visibility.Visible;
            if (first || s <= 0) { move.BeginAnimation(axis, null); move.SetValue(axis, to); }
            else if (Math.Abs(from - to) > 0.1) move.BeginAnimation(axis, To(from, to, s));
        }
    }

    // Renders a yt-dlp output template the way yt-dlp would name the file (for the live preview)
    public static class Naming
    {
        static readonly Regex Field = new Regex(@"%\((?<f>[^)]*)\)(?<w>[-#0+ ]*\d*)(?:\.(?<p>\d+))?(?<t>[sdBjfUliq])");

        public static string Preview(string template, MediaInfo mi, string ext)
        {
            string tpl = string.IsNullOrWhiteSpace(template) ? Conf.Template : template;
            string result = Field.Replace(tpl, m => Render(m, mi, ext)).Replace("%%", "%");
            return result;
        }

        static string Render(Match m, MediaInfo mi, string ext)
        {
            string spec = m.Groups["f"].Value, def = "NA";
            int bar = spec.IndexOf('|'); if (bar >= 0) { def = spec.Substring(bar + 1); spec = spec.Substring(0, bar); }
            string fmt = null; int gt = spec.IndexOf('>'); if (gt >= 0) { fmt = spec.Substring(gt + 1); spec = spec.Substring(0, gt); }
            string val = null;
            foreach (string alt in spec.Split(','))
            {
                val = Value(alt.Trim(), mi, ext);
                if (!string.IsNullOrEmpty(val)) break;
            }
            if (string.IsNullOrEmpty(val)) val = def;
            if (fmt != null && val.Length == 8) { DateTime d; if (DateTime.TryParseExact(val, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) val = StrfTime(d, fmt); }
            string type = m.Groups["t"].Value, width = m.Groups["w"].Value;
            if (type == "d")
            {
                double n = U.ToNum(val, double.NaN);
                if (!double.IsNaN(n)) { int w = (int)U.ToNum(width.TrimStart('0', '-', '+', ' ', '#'), 0); val = ((long)n).ToString(new string('0', Math.Max(1, width.StartsWith("0") ? w : 1)), CultureInfo.InvariantCulture); }
            }
            val = Sanitize(val);
            if (m.Groups["p"].Success)
            {
                int p = int.Parse(m.Groups["p"].Value, CultureInfo.InvariantCulture);
                if (type == "B") { while (Encoding.UTF8.GetByteCount(val) > p && val.Length > 0) val = val.Substring(0, val.Length - 1); }
                else if (val.Length > p) val = val.Substring(0, p);
            }
            return val;
        }

        static string Value(string f, MediaInfo mi, string ext)
        {
            if (f == "ext") return ext;
            if (mi == null) { if (f == "title" || f == "fulltitle") return "Video title"; if (f == "uploader" || f == "channel") return "Channel"; if (f == "id") return "id"; return null; }
            switch (f)
            {
                case "title": case "fulltitle": return mi.Title;
                case "id": return mi.Id;
                case "uploader": return mi.Uploader;
                case "channel": return mi.Channel;
                case "upload_date": return mi.UploadDate;
                case "duration": return mi.Duration > 0 ? U.F(Math.Round(mi.Duration), "0") : null;
                case "height": return mi.MaxHeight > 0 ? mi.MaxHeight.ToString(CultureInfo.InvariantCulture) : null;
                case "extractor": case "extractor_key": return mi.Extractor;
                case "playlist_title": case "playlist": return mi.PlaylistTitle;
            }
            return null;
        }

        static string StrfTime(DateTime d, string f)
        {
            return f.Replace("%Y", d.ToString("yyyy")).Replace("%m", d.ToString("MM")).Replace("%d", d.ToString("dd")).Replace("%y", d.ToString("yy")).Replace("%B", d.ToString("MMMM", CultureInfo.InvariantCulture)).Replace("%b", d.ToString("MMM", CultureInfo.InvariantCulture));
        }

        // yt-dlp's Windows-safe replacements (full-width look-alikes)
        public static string Sanitize(string s)
        {
            if (s == null) return "";
            StringBuilder sb = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append('＂'); break; case '*': sb.Append('＊'); break; case ':': sb.Append('：'); break;
                    case '<': sb.Append('＜'); break; case '>': sb.Append('＞'); break; case '?': sb.Append('？'); break;
                    case '|': sb.Append('｜'); break; case '/': sb.Append('⧸'); break; case '\\': sb.Append('⧹'); break;
                    default: if (c >= 32) sb.Append(c); break;
                }
            }
            return sb.ToString().Trim();
        }

        // what the user typed in the File name box -> a yt-dlp template (plain text becomes a fixed name)
        public static string FromUserText(string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return null;
            text = Regex.Replace(text, @"\.(mp4|mkv|webm|mov|mp3|m4a|opus|flac|wav|ogg|jpg|jpeg|png|webp|srt|vtt)$", "", RegexOptions.IgnoreCase);
            if (text.Length == 0) return null;
            if (text.Contains("%(")) return text.Contains("%(ext)") ? text : text + ".%(ext)s";
            string safe = Sanitize(text).Replace("%", "%%");
            return safe.Length == 0 ? null : safe + ".%(ext)s";
        }
    }
}
