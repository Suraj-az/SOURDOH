using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace SOURDOH
{
    public static partial class Tests
    {
        // How smooth switching tabs is   (SOURDOH_TEST_ONLY=motion; not part of a full run, because its numbers depend on the PC).
        // Counts the frames WPF gets to draw. Windows doesn't show what a graphics card draws on a hidden desktop and WPF then waits for it, so
        // this draws in software: slower than the real thing, but in step with the monitor and the same for every version.
        sealed class Frame { public double At, Clock, X, Fade; }

        static void Loop(int ms)
        {
            DispatcherFrame f = new DispatcherFrame();
            DispatcherTimer t = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += (s, e) => { t.Stop(); f.Continue = false; };
            t.Start();
            Dispatcher.PushFrame(f);
        }

        static List<Frame> Record(Func<double> where, UIElement fades, Action click, int ms, out double clicked)
        {
            List<Frame> l = new List<Frame>(); Stopwatch sw = Stopwatch.StartNew(); TimeSpan last = TimeSpan.MinValue; double at = 0;
            EventHandler h = (s, e) =>
            {
                TimeSpan now = ((RenderingEventArgs)e).RenderingTime;
                if (now == last) return;        // the same frame, laid out again
                last = now;
                l.Add(new Frame { At = sw.Elapsed.TotalMilliseconds, Clock = now.TotalMilliseconds, X = where(), Fade = fades.Opacity });
            };
            CompositionTarget.Rendering += h;
            Loop(120);
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => { at = sw.Elapsed.TotalMilliseconds; click(); }));
            Loop(ms);
            CompositionTarget.Rendering -= h;
            clicked = at;
            return l;
        }

        static double Pct(List<double> l, double p) { l.Sort(); return l.Count == 0 ? 0 : l[Math.Min(l.Count - 1, (int)(l.Count * p))]; }

        static void MotionDemo()
        {
            Downloads.Jobs.Clear();
            for (int i = 0; i < 40; i++) UiJob("A film with a longer title, number " + i, i % 3 == 0 ? "done" : i % 3 == 1 ? "paused" : "failed");
            History.Items.Clear();
            for (int i = 0; i < 300; i++) History.Items.Add(new HistoryItem { Title = "Film " + i, Url = "https://example.com/" + i, File = "C:\\nope\\" + i + ".mp4", Channel = "Blender", Preset = "Best quality", Size = 3000000 + i, Duration = 60 + i, Date = DateTime.Now.AddHours(-i * 3), ThumbUrl = "" });
            Converter.Items.Clear();
            for (int i = 0; i < 12; i++) Converter.Items.Add(MainUi.DemoConv(@"D:\Footage\Batch\clip_" + i + ".mkv", "video", "av1", 1920, 1080, 60 + i, 40, "opus"));
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern int GetDeviceCaps(IntPtr dc, int what);
        static double Hertz() { IntPtr dc = GetDC(IntPtr.Zero); int hz = GetDeviceCaps(dc, 116); ReleaseDC(IntPtr.Zero, dc); return hz > 1 ? hz : 60; }

        static readonly string[] Tour = { "queue", "convert", "history", "settings", "download" };
        static RadioButton Tab(MainUi m, string p) { return (RadioButton)m.W.FindName("nav" + char.ToUpperInvariant(p[0]) + p.Substring(1)); }
        static Grid PageOf(MainUi m, string p) { return (Grid)m.W.FindName("page" + char.ToUpperInvariant(p[0]) + p.Substring(1)); }

        static void TestMotion()
        {
            Section("motion");
            UiApp();
            RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
            Conf.S.H("UI")["LastPage"] = "download";
            MotionDemo();
            MainUi m = OpenUi();
            Func<double> bar = () => m.TestMark.TestBar.X;
            double hz = Hertz(), period = 1000 / hz;
            Loop(2500);
            List<double> all = new List<double>(), wait = new List<double>(), jump = new List<double>(), whole = new List<double>(); int missed = 0;
            for (int round = 0; round < 6; round++)
            {
                string per = "";
                foreach (string p in Tour)
                {
                    RadioButton rb = Tab(m, p); double clicked;
                    List<Frame> l = Record(bar, PageOf(m, p), () => rb.IsChecked = true, 650, out clicked);
                    double x0 = l[0].X, x1 = l[l.Count - 1].X, worst = 0;
                    int first = l.FindIndex(f => Math.Abs(f.X - x0) > 0.01), end = l.FindIndex(f => Math.Abs(f.X - x1) < 0.01 && f.At > clicked);
                    if (first < 1 || end < first) { Note(p + ": nothing moved"); continue; }
                    wait.Add(l[first].At - clicked); jump.Add(100 * Math.Abs(l[first].X - x0) / Math.Abs(x1 - x0)); whole.Add(end - first + 1);
                    for (int i = first + 1; i <= end; i++) { double d = l[i].Clock - l[i - 1].Clock; all.Add(d); missed += Math.Max(0, (int)Math.Round(d / period) - 1); worst = Math.Max(worst, d); }
                    per += p + " " + U.F(wait[wait.Count - 1], "0") + "/" + U.F(jump[jump.Count - 1], "0") + "%/" + U.F(whole[whole.Count - 1], "0") + "  ";
                }
                Note((round == 0 ? "first visits" : "round " + (round + 1)) + ": wait ms / first step / frames: " + per);
            }
            Note("monitor " + U.F(hz, "0") + " Hz; between frames: median " + U.F(Pct(all, 0.5), "0.0") + " ms, p95 " + U.F(Pct(all, 0.95), "0.0") + ", longest " + U.F(Pct(all, 1), "0.0") + "; refreshes without a new frame " + missed + " of " + (missed + all.Count));
            Note("click to first movement: median " + U.F(Pct(wait, 0.5), "0") + " ms, worst " + U.F(Pct(wait, 1), "0") + "; first step: median " + U.F(Pct(jump, 0.5), "0") + " %, worst " + U.F(Pct(jump, 1), "0") + " %; frames a movement: median " + U.F(Pct(whole, 0.5), "0") + ", fewest " + U.F(Pct(whole, 0), "0"));
            Check("tabs were switched and measured", wait.Count > 20, wait.Count + " switches");
            m.ForceClose(); Settle();
        }

        // the box and the bar of the selected tab, and what a movement leaves behind   (part of the ui section)
        static void TestNavMark()
        {
            Conf.S.H("UI")["LastPage"] = "download";
            object level = Conf.S.H("UI")["Animations"]; Conf.S.H("UI")["Animations"] = "full";
            MainUi m = OpenUi();
            NavMark top = m.TestMark, side = m.TestSetMark;
            Func<FrameworkElement, UIElement, Rect> at = (el, area) => new Rect(el.TranslatePoint(new Point(0, 0), area), new Size(el.ActualWidth, el.ActualHeight));
            Func<string, bool> over = p => { Rect r = at(Tab(m, p), (UIElement)VisualTreeHelper.GetParent(top)); return Near(top.TestBar, new Rect(r.X + r.Width / 2 - 8, r.Bottom - 3, 16, 3)) && top.IsVisible; };
            // the boxes that aren't as they should be: full on the selected item, which has no hover box then, and none on the others
            Func<IEnumerable<RadioButton>, RadioButton, string> wrong = (all, on) => string.Concat(all.Where(r => Math.Abs(Part(r, "Sel").Opacity - (r == on ? 1 : 0)) > 0.001 || Part(r, "Hover").IsVisible == (r == on))
                .Select(r => AutomationProperties.GetName(r) + " " + U.F(Part(r, "Sel").Opacity, "0.00") + " "));
            Func<string, string> tabs = p => wrong(Tour.Select(x => Tab(m, x)), Tab(m, p));
            Func<string, bool> still = p => !top.TestMoving && !side.TestMoving && !Anim.Busy(PageOf(m, p));
            Func<string, string> left = p => { Grid g = PageOf(m, p); return g.HasAnimatedProperties || g.CacheMode != null || g.Opacity != 1 || g.RenderTransform.Value != Matrix.Identity ? p + " " : ""; };
            PumpUntil(() => tabs("download").Length == 0, 3000);
            Check("the bar and the box are on the page the window opens with", over("download") && tabs("download").Length == 0, top.TestBar + " " + tabs("download"));

            string bad = "", rest = "", box = "", late = "";
            foreach (string p in Tour)
            {
                double at0 = -1; EventHandler h = (o, e) => { if (at0 < 0) at0 = Part(Tab(m, p), "Sel").Opacity; };
                CompositionTarget.Rendering += h;
                Tab(m, p).IsChecked = true;
                PumpUntil(() => at0 >= 0, 6000); CompositionTarget.Rendering -= h;
                if (at0 < 0.49) late += p + " " + U.F(at0, "0.00") + " ";
                PumpUntil(() => still(p) && tabs(p).Length == 0, 6000);
                if (!over(p) || m.TestPage != p) bad += p + " " + top.TestBar + " ";
                box += tabs(p);
                foreach (string x in Tour) rest += left(x);
            }
            Check("the bar ends exactly under every tab", bad.Length == 0, bad);
            Check("one box, on the selected tab, and never a hover box on top of it", box.Length == 0, box);
            Check("the box is on a new tab with the first frame", late.Length == 0, late);
            Check("a movement leaves no clock, picture or offset behind", rest.Length == 0, rest);

            if (Anim.Level != "off")
            {
                double x0 = top.TestBar.X;
                Tab(m, "settings").IsChecked = true;
                PumpUntil(() => top.TestBar.X > x0 + 1 || still("settings"), 6000);
                top.Go(Tab(m, "convert")); double now = top.TestBar.X;      // on its way, sent somewhere else
                top.Go(Tab(m, "queue")); double after = top.TestBar.X;
                Tab(m, "queue").IsChecked = true;
                PumpUntil(() => still("queue"), 6000);
                Check("a click on the way turns it around without a jump", Math.Abs(now - after) < 60 && over("queue"), U.F(now, "0.0") + " then " + U.F(after, "0.0") + ", ends at " + top.TestBar);
            }

            Tab(m, "history").IsChecked = true; PumpUntil(() => still("history"), 6000);
            Border badge = (Border)m.W.FindName("queueBadge"); double was = top.TestBar.X;
            badge.Visibility = Visibility.Visible; ((TextBlock)m.W.FindName("queueBadgeText")).Text = "888"; Settle(200); PumpUntil(() => still("history"), 6000);
            bool moved = top.TestBar.X > was + 5 && over("history");
            badge.Visibility = Visibility.Collapsed; Settle(200); PumpUntil(() => still("history"), 6000);
            Check("it follows when a number appears in front of it", moved && over("history"), was + " " + top.TestBar);
            Conf.S.H("UI")["Scale"] = 1.4; m.ApplyScale(); m.W.Width = 1100; Settle(200);
            bool scaled = over("history");
            Conf.S.H("UI")["Scale"] = 1.0; m.ApplyScale(); m.W.Width = 1280; Settle(200);
            Check("and stays right at another size of the window and the interface", scaled && over("history"));

            Tab(m, "settings").IsChecked = true; PumpUntil(() => still("settings"), 6000);
            Panel nav = (Panel)m.W.FindName("setNav"); bad = "";
            foreach (string id in new[] { "about", "network", "general" })
            {
                m.ShowSettingsPage(id); PumpUntil(() => false, 40);
                ScrollViewer sv = (ScrollViewer)m.W.FindName("setScroll");
                UIElement view = (UIElement)sv.Template.FindName("PART_ScrollContentPresenter", sv);
                PumpUntil(() => !Anim.Busy(view) && !side.TestMoving, 6000);
                RadioButton rb = nav.Children.Cast<RadioButton>().First(r => (string)r.Tag == id);
                Rect to = at(rb, (UIElement)VisualTreeHelper.GetParent(side));
                PumpUntil(() => wrong(nav.Children.Cast<RadioButton>(), rb).Length == 0, 3000);
                if (!Near(side.TestBar, new Rect(0, to.Y + (to.Height - 16) / 2, 3, 16)) || !side.IsVisible || view.CacheMode != null || view.Opacity != 1) bad += id + " " + side.TestBar + " ";
                bad += wrong(nav.Children.Cast<RadioButton>(), rb);
            }
            Check("the settings pages do the same", bad.Length == 0, bad);
            TextBox find = (TextBox)m.W.FindName("txtSetSearch");
            find.Text = "proxy"; Settle(100); PumpUntil(() => wrong(nav.Children.Cast<RadioButton>(), null).Length == 0, 3000);
            bool hidden = side.Visibility == Visibility.Hidden && wrong(nav.Children.Cast<RadioButton>(), null).Length == 0;
            find.Text = ""; Settle(100);
            Check("search results belong to no page, so the bar and the box are gone meanwhile", hidden && side.IsVisible);

            Conf.S.H("UI")["Animations"] = "off";
            Tab(m, "convert").IsChecked = true;
            Check("without animations everything is there at once", over("convert") && !top.TestMoving && left("convert").Length == 0 && !Anim.Busy(PageOf(m, "convert")));
            Conf.S.H("UI")["Animations"] = level;
            m.ForceClose(); Settle();

            Conf.S.H("UI")["LastPage"] = "download";
            m = OpenUi();
            // a list gets its inner parts with its first layout
            Func<bool> ready = () => new[] { "lstQueue", "lstConv", "lstHistory", "setScroll" }.All(n => VisualTreeHelper.GetChildrenCount((DependencyObject)m.W.FindName(n)) > 0);
            bool before = ready();
            for (int i = 0; i < 100 && !ready(); i++) Loop(150);      // this work waits for a moment without any other
            Check("pages nobody opened yet are laid out ahead, and stay closed", !before && ready() && Tour.All(p => (p == "download") == PageOf(m, p).IsVisible), before + " " + ready());
            m.ForceClose(); Settle();
        }

        static FrameworkElement Part(RadioButton r, string name) { return (FrameworkElement)r.Template.FindName(name, r); }
        static bool Near(Rect a, Rect b) { return Math.Abs(a.X - b.X) < 0.6 && Math.Abs(a.Y - b.Y) < 0.6 && Math.Abs(a.Width - b.Width) < 0.6 && Math.Abs(a.Height - b.Height) < 0.6; }
    }
}
