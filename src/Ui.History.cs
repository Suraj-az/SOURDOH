using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SOURDOH
{
    // the "Today" / "Yesterday" / "12 November" line between history rows
    public class HistDay
    {
        public DateTime Day; public string Text { get; set; }
        public HistDay(DateTime day) { Day = day; Text = Name(day, DateTime.Today); }

        public static string Name(DateTime day, DateTime today)
        {
            if (day == DateTime.MinValue.Date) return "Unknown date";
            if (day == today) return "Today";
            if (day == today.AddDays(-1)) return "Yesterday";
            return day.ToString(day.Year == today.Year ? "d MMMM" : "d MMMM yyyy", CultureInfo.GetCultureInfo("en-GB"));
        }
    }

    public partial class MainUi
    {
        [X] ListBox lstHistory;
        [X] TextBox txtHistFilter;
        [X] Button btnHistClear, btnHistEmpty;
        [X] TextBlock txtHistSum, txtHistEmpty, txtHistEmptySub;
        [X] StackPanel histEmpty;

        // Day lines and entries in one flat list: only the rows on screen exist, however long the history is.
        ObservableCollection<object> _histRows = new ObservableCollection<object>();
        DispatcherTimer _thumbTimer;
        DateTime _histToday;
        int _histChecks;
        readonly List<HistoryItem> _histThumbs = new List<HistoryItem>();

        class HistTemplates : DataTemplateSelector
        {
            public DataTemplate Day, Item;
            public override DataTemplate SelectTemplate(object o, DependencyObject c) { return o is HistDay ? Day : Item; }
        }
        class HistStyles : StyleSelector
        {
            public Style Day, Item;
            public override Style SelectStyle(object o, DependencyObject c) { return o is HistDay ? Day : Item; }
        }

        // ---------------------------------------------------------------- history
        void InitHistory()
        {
            lstHistory.ItemTemplateSelector = new HistTemplates { Day = (DataTemplate)pageHistory.Resources["HistDayTemplate"], Item = (DataTemplate)Br("HistTemplate") };
            lstHistory.ItemContainerStyleSelector = new HistStyles { Day = (Style)pageHistory.Resources["HistDayItem"], Item = (Style)Br("JobItem") };
            txtHistFilter.TextChanged += (s, e) => RebuildHistory();
            txtHistFilter.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape && txtHistFilter.Text.Length > 0) { txtHistFilter.Clear(); e.Handled = true; }
                else if (e.Key == Key.Down && _histRows.Count > 1) { lstHistory.SelectedItem = _histRows[1]; FocusRow(lstHistory, _histRows[1]); e.Handled = true; }
            };
            lstHistory.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnHistButton));
            lstHistory.MouseDoubleClick += (s, e) => { HistoryItem h = RowOf(e.OriginalSource) as HistoryItem; if (h != null) HistAction(h, "open"); };
            lstHistory.KeyDown += OnHistKey;
            lstHistory.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((s, e) => ThumbsSoon()));
            lstHistory.ContextMenu = new ContextMenu();
            lstHistory.ContextMenuOpening += (s, e) => { HistoryItem h = lstHistory.SelectedItem as HistoryItem; if (h == null) { e.Handled = true; return; } lstHistory.ContextMenu.Items.Clear(); FillHistMenu(lstHistory.ContextMenu, h); };
            btnHistClear.Click += (s, e) =>
            {
                int n = History.Items.Count;
                if (n > 0 && Ask("Clear the history?", (n == 1 ? "The entry is" : "All " + U.FormatInt(n) + " entries are") + " forgotten. Your downloaded files stay where they are.", new[] { "Clear history", "Cancel" }) == "Clear history") History.Clear();
            };
            btnHistEmpty.Click += (s, e) => { if (History.Items.Count > 0) { txtHistFilter.Clear(); txtHistFilter.Focus(); } else GoTo("download"); };
            History.Items.CollectionChanged += OnHistoryCollectionChanged;
            _thumbTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            _thumbTimer.Tick += (s, e) => { _thumbTimer.Stop(); LoadVisibleThumbs(); };
            RebuildHistory();
        }

        void CleanupPages()
        {
            History.Items.CollectionChanged -= OnHistoryCollectionChanged;
            _thumbTimer.Stop(); _histChecks++;
            // the entries outlive the window, their pictures needn't
            foreach (HistoryItem h in _histThumbs) h.Thumb = null;
            _histThumbs.Clear();
            lstQueue.ItemsSource = null; lstHistory.ItemsSource = null; lstFormats.ItemsSource = null; lstEntries.ItemsSource = null;
            CleanupConvert();
        }

        bool HistMatches(HistoryItem h)
        {
            string f = txtHistFilter.Text.Trim();
            return f.Length == 0 || new[] { h.Title, h.Channel, h.File, h.Url, h.Preset }.Any(x => x != null && x.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        void RebuildHistory()
        {
            _histToday = DateTime.Today;
            ObservableCollection<object> rows = new ObservableCollection<object>();
            DateTime day = DateTime.MaxValue;
            // newest first, whatever order the file was in
            foreach (HistoryItem h in History.Items.Where(HistMatches).OrderByDescending(x => x.Date))
            {
                if (h.Date.Date != day) { day = h.Date.Date; rows.Add(new HistDay(day)); }
                rows.Add(h);
            }
            _histRows = rows;
            lstHistory.ItemsSource = rows;
            UpdateHistHeader(); ThumbsSoon();
        }

        // one new or removed entry changes one row, so the list keeps its place and its selection
        void OnHistoryCollectionChanged(object s, NotifyCollectionChangedEventArgs e)
        {
            HistoryItem added = e.Action == NotifyCollectionChangedAction.Add && e.NewItems.Count == 1 ? (HistoryItem)e.NewItems[0] : null;
            if (_histToday != DateTime.Today) RebuildHistory();
            else if (added != null)
            {
                if (HistMatches(added))
                {
                    int at = 0;
                    while (at < _histRows.Count && !(_histRows[at] is HistDay && ((HistDay)_histRows[at]).Day <= added.Date.Date)) at++;
                    if (at == _histRows.Count || ((HistDay)_histRows[at]).Day != added.Date.Date) _histRows.Insert(at, new HistDay(added.Date.Date));
                    for (at++; at < _histRows.Count && _histRows[at] is HistoryItem && ((HistoryItem)_histRows[at]).Date > added.Date; ) at++;
                    _histRows.Insert(at, added);
                }
            }
            else if (e.Action == NotifyCollectionChangedAction.Remove)
            {
                foreach (object o in e.OldItems)
                {
                    int at = _histRows.IndexOf(o);
                    if (at < 0) continue;
                    _histRows.RemoveAt(at);
                    if (at > 0 && _histRows[at - 1] is HistDay && (at == _histRows.Count || _histRows[at] is HistDay)) _histRows.RemoveAt(at - 1);
                }
            }
            else RebuildHistory();
            UpdateHistHeader();
            if (_page == "history") ThumbsSoon();
        }

        void UpdateHistHeader()
        {
            int n = History.Items.Count, shown = _histRows.Count(o => o is HistoryItem);
            bool filtering = txtHistFilter.Text.Trim().Length > 0;
            txtHistSum.Text = n == 0 ? "Nothing yet" : filtering ? U.FormatInt(shown) + " of " + U.FormatInt(n) + " downloads" : U.FormatInt(n) + " download" + U.S(n) + "  ·  " + U.FormatBytes(History.Items.Sum(h => (double)h.Size));
            btnHistClear.IsEnabled = n > 0; txtHistFilter.IsEnabled = n > 0 || filtering;
            histEmpty.Visibility = Vis(shown == 0);
            txtHistEmpty.Text = n == 0 ? "No downloads yet" : "Nothing matches “" + U.Trunc(txtHistFilter.Text.Trim(), 40) + "”";
            txtHistEmptySub.Text = n == 0 ? "Everything you download shows up here, so you can find it again." : "Search looks at titles, channels, file names and links.";
            btnHistEmpty.Content = n == 0 ? "Paste a link" : "Clear search";
        }

        void OnHistoryShown() { if (_histToday != DateTime.Today) RebuildHistory(); RefreshHistoryMissing(); ThumbsSoon(); }

        // The disk is asked in the background: a sleeping or unplugged drive can take seconds to answer.
        void RefreshHistoryMissing()
        {
            List<KeyValuePair<HistoryItem, string>> look = VisibleItems(lstHistory).OfType<HistoryItem>().Where(h => !string.IsNullOrEmpty(h.File)).Select(h => new KeyValuePair<HistoryItem, string>(h, h.File)).ToList();
            if (look.Count == 0) return;
            int run = ++_histChecks;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                List<KeyValuePair<HistoryItem, bool>> r = new List<KeyValuePair<HistoryItem, bool>>();
                foreach (var kv in look) { if (run != _histChecks) return; r.Add(new KeyValuePair<HistoryItem, bool>(kv.Key, !Exists(kv.Value))); }
                UiThread.Post(() => { foreach (var kv in r) kv.Key.Missing = kv.Value; });
            });
        }

        static bool Exists(string f) { return !string.IsNullOrEmpty(f) && (File.Exists(f) || Directory.Exists(f)); }

        void ThumbsSoon() { if (_thumbTimer != null) { _thumbTimer.Stop(); _thumbTimer.Start(); } }

        // Only the rows on screen load their pictures, and rows long gone give theirs back: memory stays flat however far one scrolls.
        void LoadVisibleThumbs()
        {
            if (_page != "history") return;
            RefreshHistoryMissing();
            if (!Conf.S.H("UI").B("Thumbs")) return;
            List<HistoryItem> on = VisibleItems(lstHistory).OfType<HistoryItem>().ToList();
            foreach (HistoryItem h in on)
            {
                if (h.Thumb != null || string.IsNullOrEmpty(h.ThumbUrl) || _histThumbs.Contains(h)) continue;
                HistoryItem hh = h; _histThumbs.Add(h);
                ThumbCache.Load(h.ThumbUrl, 192, img => { if (_histThumbs.Contains(hh)) hh.Thumb = img; });
            }
            if (_histThumbs.Count > on.Count + 60)
                foreach (HistoryItem h in _histThumbs.Take(_histThumbs.Count - on.Count - 30).Where(x => !on.Contains(x)).ToList()) { _histThumbs.Remove(h); h.Thumb = null; }
        }

        static IEnumerable<object> VisibleItems(ListBox lb)
        {
            List<object> r = new List<object>();
            VirtualizingStackPanel panel = FindChild<VirtualizingStackPanel>(lb);
            if (panel == null) return r;
            foreach (UIElement c in panel.Children) { FrameworkElement fe = c as FrameworkElement; if (fe != null && fe.DataContext != null) r.Add(fe.DataContext); }
            return r;
        }

        public static T FindChild<T>(DependencyObject d) where T : DependencyObject
        {
            if (d == null) return null;
            int n = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++)
            {
                DependencyObject c = VisualTreeHelper.GetChild(d, i);
                T t = c as T; if (t != null) return t;
                T r = FindChild<T>(c); if (r != null) return r;
            }
            return null;
        }

        void OnHistButton(object sender, RoutedEventArgs e)
        {
            Button b = e.OriginalSource as Button;
            if (b == null) return;
            HistoryItem h = b.DataContext as HistoryItem;
            string act = b.Tag as string;
            if (h == null || act == null) return;
            e.Handled = true;
            if (act == "more")
            {
                if (!lstHistory.SelectedItems.Contains(h)) lstHistory.SelectedItem = h;
                ContextMenu m = new ContextMenu(); FillHistMenu(m, h);
                m.PlacementTarget = b; m.Placement = PlacementMode.Bottom; m.IsOpen = true;
                return;
            }
            HistAction(h, act);
        }

        void OnHistKey(object sender, KeyEventArgs e)
        {
            HistoryItem h = lstHistory.SelectedItem as HistoryItem;
            if (h == null || e.OriginalSource is ButtonBase) return;
            bool ctrl = Keyboard.Modifiers == ModifierKeys.Control, plain = Keyboard.Modifiers == ModifierKeys.None;
            if (plain && e.Key == Key.Return) HistAction(h, h.Missing ? "again" : "open");
            else if (plain && e.Key == Key.Delete) RemoveHist(SelectedHist());
            else if (plain && e.Key == Key.Escape) lstHistory.UnselectAll();
            else if (ctrl && e.Key == Key.C) CopyHistLinks(SelectedHist());
            else if (ctrl && e.Key == Key.E) HistAction(h, "reveal");
            else return;
            e.Handled = true;
        }

        List<HistoryItem> SelectedHist() { return lstHistory.SelectedItems.OfType<HistoryItem>().ToList(); }

        void FillHistMenu(ContextMenu m, HistoryItem h)
        {
            List<HistoryItem> sel = SelectedHist();
            if (!sel.Contains(h)) sel = new List<HistoryItem> { h };
            bool one = sel.Count == 1, there = !h.Missing;
            string n = one ? "" : " (" + sel.Count + ")";
            m.Items.Add(Mi("Open", "\uE768", () => HistAction(h, "open"), one && there));
            m.Items.Add(Mi("Show in folder", "\uE838", () => HistAction(h, "reveal"), one && there));
            m.Items.Add(Mi("Convert" + n, "\uE8AB", () => ConvertHist(sel), sel.Any(x => !x.Missing)));
            m.Items.Add(new Separator());
            m.Items.Add(Mi("Download again" + n, "\uE896", () => DownloadAgain(sel), sel.Any(x => !string.IsNullOrEmpty(x.Url))));
            m.Items.Add(Mi("Open on the Download page", "\uE71B", () => OpenUrl(h.Url), one && !string.IsNullOrEmpty(h.Url)));
            m.Items.Add(Mi("Copy link" + n, "\uE8C8", () => CopyHistLinks(sel), sel.Any(x => !string.IsNullOrEmpty(x.Url))));
            m.Items.Add(Mi("Copy file path" + n, "\uE8C8", () => { AppCore.SetClipboard(string.Join("\r\n", sel.Select(x => x.File))); Toast("Copied"); }, sel.Any(x => !string.IsNullOrEmpty(x.File))));
            m.Items.Add(new Separator());
            m.Items.Add(Mi("Remove from history" + n, "\uE711", () => RemoveHist(sel)));
        }

        void HistAction(HistoryItem h, string act)
        {
            switch (act)
            {
                case "open": if (Exists(h.File)) Shell.Open(h.File); else HistGone(h); break;
                case "reveal": if (Exists(h.File)) Shell.Reveal(h.File); else HistGone(h); break;
                case "convert": ConvertHist(new List<HistoryItem> { h }); break;
                case "again": DownloadAgain(new List<HistoryItem> { h }); break;
            }
        }

        void HistGone(HistoryItem h) { h.Missing = true; Toast("The file was moved or deleted."); }

        void ConvertHist(List<HistoryItem> sel)
        {
            List<string> files = sel.Select(x => x.File).Where(Exists).ToList();
            if (files.Count == 0) { foreach (HistoryItem h in sel) h.Missing = true; Toast("The file was moved or deleted."); return; }
            GoTo("convert"); AddConvertPaths(files);
        }

        void CopyHistLinks(List<HistoryItem> sel)
        {
            List<string> urls = sel.Select(x => x.Url).Where(x => !string.IsNullOrEmpty(x)).ToList();
            if (urls.Count == 0) return;
            AppCore.SetClipboard(string.Join("\r\n", urls)); Toast(urls.Count == 1 ? "Link copied" : urls.Count + " links copied");
        }

        // Straight into the queue with the preset it was downloaded with; the Download page when that preset is gone.
        void DownloadAgain(List<HistoryItem> sel)
        {
            List<Preset> presets = Presets.All();
            int added = 0; HistoryItem unknown = null;
            foreach (HistoryItem h in sel)
            {
                if (string.IsNullOrEmpty(h.Url)) continue;
                Preset p = presets.FirstOrDefault(x => x.Name == h.Preset);
                if (p == null) { unknown = unknown ?? h; if (sel.Count == 1) break; p = Presets.Get(Conf.S.H("Download").S("DefaultPreset")) ?? presets[0]; }
                string dir = null; try { dir = Path.GetDirectoryName(h.File); if (!Directory.Exists(dir)) dir = null; } catch { }
                if (Downloads.Add(h.Url, p.Options, p.Name, null, dir, null, true) != null) added++;
            }
            if (added == 0 && unknown != null) { OpenUrl(unknown.Url); return; }
            if (added > 0) Toast(added == 1 ? "Added to the queue" : added + " downloads added to the queue");
        }

        void RemoveHist(List<HistoryItem> sel)
        {
            if (sel.Count == 0) return;
            if (sel.Count > 10 && Ask("Remove " + sel.Count + " entries?", "They are forgotten. Your downloaded files stay where they are.", new[] { "Remove", "Cancel" }) != "Remove") return;
            bool keys = lstHistory.IsKeyboardFocusWithin;
            int at = _histRows.IndexOf(sel[0]);
            foreach (HistoryItem h in sel) History.Remove(h);
            if (!keys || _histRows.Count == 0) return;
            at = Math.Min(at, _histRows.Count - 1);
            if (_histRows[at] is HistDay) at = at + 1 < _histRows.Count ? at + 1 : at - 1;
            if (at >= 0 && _histRows[at] is HistoryItem) { lstHistory.SelectedItem = _histRows[at]; FocusRow(lstHistory, _histRows[at]); }
        }
    }
}
