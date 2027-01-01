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
    // Motion: new content fades in and rises 8 px, the bar of the selected tab slides over. "subtle" only fades, "off" is instant, and
    // Windows' own "Animation effects" switch turns everything off.
    // WPF moves things on the same thread that builds and lays out a page, and its clocks run on while that work takes place. Started together,
    // the first (and fastest) part of a movement is never seen. So the new content is laid out and drawn first, and everything starts together
    // in the frame after that. Meanwhile and while it moves, the content is one ready picture (BitmapCache): a frame costs next to nothing
    // and keeps up with a fast monitor. When it's done nothing is left: no clock, no picture, no work per frame.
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

        static double Seconds { get { string l = Level; return l == "max" ? 0.25 : l == "subtle" ? 0.12 : 0; } }

        static readonly IEasingFunction Soft = Frozen(new PowerEase { Power = 2.4, EasingMode = EasingMode.EaseOut });
        static IEasingFunction Frozen(EasingFunctionBase e) { e.Freeze(); return e; }

        static DoubleAnimation To(double from, double to, double seconds)
        {
            return new DoubleAnimation(from, to, new Duration(TimeSpan.FromSeconds(seconds))) { EasingFunction = Soft };
        }

        // an element on its way in
        sealed class Entry
        {
            public UIElement El; public double Rise, Seconds; public Action Start;
            TimeSpan _seen = TimeSpan.MinValue; int _frames; bool _waits;

            public void Begin()
            {
                El.Opacity = 0.01;      // as good as invisible, but WPF already draws it
                El.CacheMode = Picture(El);
                _waits = true;
                CompositionTarget.Rendering += Frame;
            }

            void Frame(object s, EventArgs e)
            {
                TimeSpan now = ((RenderingEventArgs)e).RenderingTime;
                if (now == _seen) return;
                _seen = now;
                if (++_frames < 2) return;      // the first frame lays the content out and draws it
                Leave();
                Action start = Start; Start = null;
                if (start != null) start();
                DoubleAnimation a = To(0, 1, Seconds);
                a.Completed += (o, x) => { if (El.GetValue(EntryProperty) == this) Rest(El); };
                if (Rise > 0)
                {
                    TranslateTransform t = new TranslateTransform(0, Rise);
                    El.RenderTransform = t;
                    t.BeginAnimation(TranslateTransform.YProperty, To(Rise, 0, Seconds));
                }
                El.BeginAnimation(UIElement.OpacityProperty, a);
            }

            public void Leave() { if (_waits) CompositionTarget.Rendering -= Frame; _waits = false; }
        }

        static readonly DependencyProperty EntryProperty = DependencyProperty.RegisterAttached("Entry", typeof(object), typeof(Anim), new PropertyMetadata(null));

        // null where a picture of it wouldn't help
        static BitmapCache Picture(UIElement el)
        {
            Size z = el.RenderSize;
            PresentationSource src = PresentationSource.FromVisual(el);
            if (RenderCapability.Tier >> 16 == 0 || RenderOptions.ProcessRenderMode == System.Windows.Interop.RenderMode.SoftwareOnly) return null;     // without a graphics card, copying the picture costs more than drawing
            if (src == null || src.RootVisual == null || z.Width > 4000 || z.Height > 2600) return null;
            double scale = 1;       // interface size; WPF adds the monitor's own scaling
            try { scale = Math.Abs(((MatrixTransform)Flat(el.TransformToAncestor(src.RootVisual))).Matrix.M11); } catch { }
            return new BitmapCache(scale > 0.1 && scale < 8 ? scale : 1);
        }

        static Transform Flat(GeneralTransform g) { Transform t = g as Transform; return new MatrixTransform(t == null ? Matrix.Identity : t.Value); }

        // start: runs in the frame in which the movement begins, for whatever moves along
        public static void Enter(UIElement el, double rise = 8, Action start = null)
        {
            if (el == null) return;
            Rest(el);
            double s = Seconds;
            if (s <= 0 || !el.IsVisible) { if (start != null) start(); return; }
            Entry e = new Entry { El = el, Rise = Level == "max" ? rise : 0, Seconds = s, Start = start };
            el.SetValue(EntryProperty, e);
            e.Begin();
        }

        // where every movement ends: fully there, and nothing left of it
        public static void Rest(UIElement el)
        {
            Entry e = el.GetValue(EntryProperty) as Entry;
            if (e != null)
            {
                e.Leave();
                el.ClearValue(EntryProperty);
                el.RenderTransform = Transform.Identity;
                el.CacheMode = null;
            }
            el.BeginAnimation(UIElement.OpacityProperty, null);
            el.Opacity = 1;
        }

        public static bool Busy(UIElement el) { return el.GetValue(EntryProperty) != null; }

        public static void FadeOut(UIElement el, Action done)
        {
            double s = Seconds;
            if (s <= 0) { if (done != null) done(); return; }
            DoubleAnimation a = To(el.Opacity, 0, s);
            if (done != null) a.Completed += (o, e) => done();
            el.BeginAnimation(UIElement.OpacityProperty, a);
        }

        // sets a rectangle of a drawing in motion, from wherever it is now
        internal static void Slide(RectangleGeometry g, Rect to, bool animate)
        {
            double s = animate ? Seconds : 0;
            Rect from = g.Rect;
            if (s <= 0 || from == to) { g.BeginAnimation(RectangleGeometry.RectProperty, null); g.Rect = to; return; }
            RectAnimation a = new RectAnimation(from, to, new Duration(TimeSpan.FromSeconds(s))) { EasingFunction = Soft };
            a.Completed += (o, e) => { if (g.Rect == to) { g.BeginAnimation(RectangleGeometry.RectProperty, null); g.Rect = to; } };     // not when it was sent elsewhere meanwhile
            g.BeginAnimation(RectangleGeometry.RectProperty, a);
        }
    }

    // The small accent bar of the selected navigation item, which slides from one to the next. The box behind the item doesn't: on its way it
    // would cross other names and their hover boxes. A rectangle in a drawing moves without any layout and can stand between two pixels, so
    // slow movements don't step.
    public sealed class NavMark : FrameworkElement
    {
        static readonly DependencyProperty BarFillProperty = DependencyProperty.Register("BarFill", typeof(Brush), typeof(NavMark), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        readonly RectangleGeometry _bar = new RectangleGeometry { RadiusX = 1.5, RadiusY = 1.5 };
        readonly bool _vertical;
        FrameworkElement _on; Rect _to = Rect.Empty;

        // area: holds the items and nothing else; the bar goes behind them
        public NavMark(Panel area, bool vertical)
        {
            _vertical = vertical;
            IsHitTestVisible = false; SnapsToDevicePixels = false; UseLayoutRounding = false; Visibility = Visibility.Hidden;
            SetResourceReference(BarFillProperty, "Accent");
            area.Children.Insert(0, this);
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawGeometry((Brush)GetValue(BarFillProperty), null, _bar);
        }

        // an item that changes its size (a number appears beside its name) moves the ones after it too
        public void Follow(FrameworkElement item) { item.SizeChanged += (s, e) => { if (_on != null) Go(_on, _bar.HasAnimatedProperties); }; }

        public void Go(FrameworkElement item, bool animate = true)
        {
            _on = item;
            UIElement area = VisualTreeHelper.GetParent(this) as UIElement;
            if (item == null) { Visibility = Visibility.Hidden; _to = Rect.Empty; return; }
            if (area == null || item.ActualWidth < 1 || !item.IsVisible) return;      // Follow places it once there is something to see
            Point p = item.TranslatePoint(new Point(0, 0), area);
            Rect to = new Rect(p.X, p.Y, item.ActualWidth, item.ActualHeight);
            if (to == _to && Visibility == Visibility.Visible) return;
            if (_to.IsEmpty) animate = false;
            _to = to; Visibility = Visibility.Visible;
            Anim.Slide(_bar, _vertical ? new Rect(0, to.Y + (to.Height - 16) / 2, 3, 16) : new Rect(to.X + (to.Width - 16) / 2, to.Bottom - 3, 16, 3), animate);
        }

        internal Rect TestBar { get { return _bar.Rect; } }
        internal bool TestMoving { get { return _bar.HasAnimatedProperties; } }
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
        // the number belongs to the file, not to a folder before it: "%(uploader)s/%(title)s" → "%(uploader)s/01 - %(title)s"
        public static string Numbered(string template, string number)
        {
            int at = 0, depth = 0;
            for (int i = 0; i < template.Length; i++)
            {
                char c = template[i];
                if (c == '(' && i > 0 && (template[i - 1] == '%' || depth > 0)) depth++; else if (c == ')' && depth > 0) depth--;
                else if (depth == 0 && (c == '/' || c == '\\')) at = i + 1;
            }
            return template.Substring(0, at) + number + template.Substring(at);
        }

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
