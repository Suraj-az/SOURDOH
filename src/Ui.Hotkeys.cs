using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace SOURDOH
{
    public partial class MainUi
    {
        class ActionDef
        {
            public string Id, Group, Label, Keys, Scope; public Action Run;
            public ActionDef(string id, string group, string label, string keys, string scope, Action run) { Id = id; Group = group; Label = label; Keys = keys; Scope = scope; Run = run; }
        }

        List<ActionDef> _actions;
        Dictionary<string, List<ActionDef>> _hotkeyMap = new Dictionary<string, List<ActionDef>>();
        ActionDef _capture; string _captureGlobal; Button _captureBtn; object _captureOld;   // the shortcut waiting for new keys

        static void Click(Button b) { if (b != null && b.IsEnabled && b.IsVisible) b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }

        List<ActionDef> Actions()
        {
            if (_actions != null) return _actions;
            _actions = new List<ActionDef> {
                new ActionDef("nav.download", "Go to", "Download", "Ctrl+D1", "global", () => GoTo("download")),
                new ActionDef("nav.queue", "Go to", "Queue", "Ctrl+D2", "global", () => GoTo("queue")),
                new ActionDef("nav.convert", "Go to", "Convert", "Ctrl+D3", "global", () => GoTo("convert")),
                new ActionDef("nav.history", "Go to", "History", "Ctrl+D4", "global", () => GoTo("history")),
                new ActionDef("nav.settings", "Go to", "Settings", "Ctrl+OemComma", "global", () => GoTo("settings")),
                new ActionDef("nav.guide", "Go to", "Guide", "F1", "global", () => GoTo("guide")),
                new ActionDef("app.find", "General", "Search on this page", "Ctrl+F", "global", FocusSearch),
                new ActionDef("app.hide", "General", "Hide to the tray", "Ctrl+W", "global", HideToTray),
                new ActionDef("app.quit", "General", "Exit SOURDOH", "Ctrl+Q", "global", () => AppCore.Exit(false)),
                new ActionDef("app.theme", "General", "Switch light / dark", "Ctrl+Shift+L", "global", ToggleLightDark),
                new ActionDef("app.zoomIn", "General", "Bigger interface", "Ctrl+OemPlus", "global", () => Zoom(0.1)),
                new ActionDef("app.zoomOut", "General", "Smaller interface", "Ctrl+OemMinus", "global", () => Zoom(-0.1)),
                new ActionDef("app.zoomReset", "General", "Reset interface size", "Ctrl+D0", "global", () => Zoom(0)),
                new ActionDef("dl.focus", "Download", "Focus the link box", "Ctrl+L", "global", () => { GoTo("download"); txtUrl.Focus(); txtUrl.SelectAll(); }),
                new ActionDef("dl.paste", "Download", "Paste a link and read it", "Ctrl+Shift+V", "global", () => { GoTo("download"); PasteAndFetch(); }),
                new ActionDef("dl.download", "Download", "Download with the current options", "Ctrl+Return", "download", () => Click(btnDownload)),
                new ActionDef("dl.paused", "Download", "Add to queue (without starting)", "Ctrl+Shift+Return", "download", () => Click(btnAddPaused)),
                new ActionDef("dl.video", "Download", "Mode: video", "Alt+D1", "download", () => SetMode("video")),
                new ActionDef("dl.audio", "Download", "Mode: audio only", "Alt+D2", "download", () => SetMode("audio")),
                new ActionDef("dl.videoonly", "Download", "Mode: video without sound", "Alt+D3", "download", () => SetMode("videoonly")),
                new ActionDef("dl.thumb", "Download", "Mode: thumbnail", "Alt+D4", "download", () => SetMode("thumb")),
                new ActionDef("dl.subs", "Download", "Mode: subtitles", "Alt+D5", "download", () => SetMode("subs")),
                new ActionDef("dl.preset", "Download", "Save options as a preset", "Ctrl+S", "download", SavePreset),
                new ActionDef("q.pauseAll", "Queue", "Pause / resume all downloads", "Ctrl+P", "global", () => TogglePauseAll()),
                new ActionDef("q.open", "Queue", "Open the selected file", "Return", "queue", () => { DlJob j = lstQueue.SelectedItem as DlJob; if (j != null) QueueAction(j, "open"); }),
                new ActionDef("q.reveal", "Queue", "Show the selected file in its folder", "Ctrl+E", "queue", () => { DlJob j = lstQueue.SelectedItem as DlJob; if (j != null) QueueAction(j, "reveal"); }),
                new ActionDef("q.retry", "Queue", "Retry / resume selected", "Ctrl+R", "queue", () => { foreach (DlJob j in lstQueue.SelectedItems.Cast<DlJob>().ToList()) { if (j.CanResume) Downloads.Resume(j); else Downloads.Retry(j); } }),
                new ActionDef("q.pause", "Queue", "Pause / resume selected", "Space", "queue", () => { foreach (DlJob j in lstQueue.SelectedItems.Cast<DlJob>().ToList()) { if (j.CanResume) Downloads.Resume(j); else if (j.CanPause) Downloads.Pause(j); } }),
                new ActionDef("q.log", "Queue", "Show the log of the selected download", "Ctrl+I", "queue", () => { DlJob j = lstQueue.SelectedItem as DlJob; if (j != null) ShowJobLog(j); }),
                new ActionDef("q.remove", "Queue", "Remove selected", "Delete", "queue", RemoveSelectedJobs),
                new ActionDef("q.clear", "Queue", "Clear finished", "Ctrl+Shift+Delete", "queue", Downloads.ClearFinished),
                new ActionDef("q.next", "Queue", "Download the selected next", "Alt+Up", "queue", () => DownloadNext(lstQueue.SelectedItems.Cast<DlJob>().ToList())),
                new ActionDef("cv.add", "Converter", "Add files", "Ctrl+O", "global", () => { GoTo("convert"); AddConvertFiles(); }),
                new ActionDef("cv.convert", "Converter", "Convert", "Ctrl+Return", "convert", () => Click(btnConvert)),
                new ActionDef("cv.measure", "Converter", "Measure with a test encode", "Ctrl+M", "convert", () => Click(btnMeasure)),
                new ActionDef("cv.remove", "Converter", "Remove selected files", "Delete", "convert", RemoveSelectedConv),
            };
            return _actions;
        }

        void FocusSearch()
        {
            TextBox t = _page == "queue" ? txtQueueFilter : _page == "history" ? txtHistFilter : _page == "settings" ? txtSetSearch : _page == "download" ? (stPlaylist.Visibility == Visibility.Visible ? txtPlFilter : txtUrl) : null;
            if (t != null) { t.Focus(); t.SelectAll(); }
        }

        void ToggleLightDark()
        {
            Hash ui = Conf.S.H("UI");
            bool light; Themes.ActiveKey(ui, out light);
            ui["Mode"] = light ? "dark" : "light";
            Conf.SaveSoon(); AppCore.ApplyTheme();
        }

        void Zoom(double d)
        {
            Hash ui = Conf.S.H("UI");
            double s = d == 0 ? 1 : Math.Round(Math.Max(0.8, Math.Min(1.6, ui.D("Scale", 1) + d)), 2);
            ui["Scale"] = s; Conf.SaveSoon(); ApplyScale();
            if (_page == "settings" && _setPage == "appearance") RebuildSettingsPage();
            Toast("Interface size " + U.F(s * 100, "0") + "%", 1400);
        }

        internal string HotkeyFor(string id)
        {
            Hash o = Conf.S.H("Hotkeys");
            if (o.ContainsKey(id)) return o.S(id);
            ActionDef a = Actions().FirstOrDefault(x => x.Id == id);
            return a == null ? "" : Hotkeys.Normalize(a.Keys);
        }

        void UpdateHotkeyMap()
        {
            Dictionary<string, List<ActionDef>> map = new Dictionary<string, List<ActionDef>>();
            foreach (ActionDef a in Actions())
            {
                string g = HotkeyFor(a.Id);
                if (g.Length == 0) continue;
                List<ActionDef> l;
                if (!map.TryGetValue(g, out l)) { l = new List<ActionDef>(); map[g] = l; }
                l.Add(a);
            }
            _hotkeyMap = map;
            Tip(btnDownload, "Download with the current options", "dl.download");
            Tip(btnAddPaused, "Add to the queue without starting it", "dl.paused");
            Tip(btnPaste, "Paste from the clipboard and read the link", "dl.paste");
            Tip(btnConvert, "Convert", "cv.convert");
            Tip(btnMeasure, "Encode a short sample with these exact settings to measure speed and size", "cv.measure");
            Tip(btnCvAdd, "Add files", "cv.add");
            Tip(btnPresetSave, "Save the current options as a preset", "dl.preset");
            Tip(btnPauseAll, "Pause or resume every download", "q.pauseAll");
            if (txtEmptyKeys != null) txtEmptyKeys.Text = EmptyKeysHint();
        }

        void Tip(FrameworkElement el, string text, string id) { if (el == null) return; string g = HotkeyFor(id); el.ToolTip = g.Length > 0 ? text + "   (" + KeyText(g) + ")" : text; }

        bool ScopeActive(string scope)
        {
            if (scope == "download") return _page == "download";
            if (scope == "queue") return _page == "queue";
            if (scope == "convert") return _page == "convert";
            return true;
        }

        static readonly HashSet<string> EditKeys = new HashSet<string> { "Ctrl+A", "Ctrl+C", "Ctrl+V", "Ctrl+X", "Ctrl+Z", "Ctrl+Y", "Ctrl+Left", "Ctrl+Right", "Ctrl+Back", "Ctrl+Delete", "Ctrl+Home", "Ctrl+End",
                                                                         "Ctrl+Shift+Left", "Ctrl+Shift+Right", "Ctrl+Shift+Home", "Ctrl+Shift+End", "Ctrl+Insert", "Shift+Insert", "Shift+Delete" };

        static readonly string[] Repeatable = { "app.zoomIn", "app.zoomOut" };

        bool InvokeHotkey(KeyEventArgs ev)
        {
            string g = Hotkeys.FromEvent(ev);
            if (g == null) return false;
            if (_captureBtn != null) { if (!ev.IsRepeat) CompleteHotkeyCapture(g); return true; }   // a repeat is the Enter that opened the capture
            object focus = Keyboard.FocusedElement;
            bool typing = focus is TextBoxBase || focus is PasswordBox || (focus is ComboBox && ((ComboBox)focus).IsDropDownOpen) || focus is ComboBoxItem;
            bool modifier = g.StartsWith("Ctrl+") || g.StartsWith("Alt+") || (g.Length >= 2 && g[0] == 'F' && char.IsDigit(g[1]));
            if (typing && (!modifier || EditKeys.Contains(g))) return false;
            // Enter and Space belong to a focused button; they are shortcuts only on the rows of the queue
            if ((g == "Return" || g == "Space") && !(_page == "queue" && lstQueue.IsKeyboardFocusWithin && !(focus is ButtonBase))) return false;
            if (g == "Delete" && !((_page == "queue" && lstQueue.IsKeyboardFocusWithin) || (_page == "convert" && lstConv.IsKeyboardFocusWithin))) return false;
            List<ActionDef> list;
            if (!_hotkeyMap.TryGetValue(g, out list)) return false;
            foreach (ActionDef a in list)
            {
                if (!ScopeActive(a.Scope)) continue;
                if (ev.IsRepeat && Array.IndexOf(Repeatable, a.Id) < 0) return true;   // a held key must not toggle or start things over and over
                try { a.Run(); } catch (Exception ex) { Log.Write("Shortcut '" + a.Label + "' failed: " + ex.Message, "warn"); }
                return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- key names
        // "Ctrl+Shift+D1" as people read it: Ctrl + Shift + 1
        internal static string KeyText(string g)
        {
            ModifierKeys m; Key k;
            if (string.IsNullOrEmpty(g)) return "";
            if (!Hotkeys.Parse(g, out m, out k)) return Hotkeys.Display(g);
            string name;
            if (k >= Key.NumPad0 && k <= Key.NumPad9) name = "Num " + (k - Key.NumPad0);
            else switch (k)
            {
                case Key.Add: name = "Num +"; break;
                case Key.Subtract: name = "Num -"; break;
                case Key.Multiply: name = "Num *"; break;
                case Key.Divide: name = "Num /"; break;
                case Key.Decimal: name = "Num ."; break;
                case Key.OemPlus: name = "="; break;
                case Key.OemMinus: name = "-"; break;
                case Key.OemComma: name = ","; break;
                case Key.OemPeriod: name = "."; break;
                case Key.OemQuestion: name = "/"; break;
                case Key.OemOpenBrackets: name = "["; break;
                case Key.Oem6: name = "]"; break;
                case Key.Oem1: name = ";"; break;
                case Key.OemQuotes: name = "'"; break;
                case Key.Oem3: name = "`"; break;
                case Key.Oem5: case Key.OemBackslash: name = "\\"; break;
                case Key.Return: name = "Enter"; break;
                case Key.Back: name = "Backspace"; break;
                case Key.Escape: name = "Esc"; break;
                case Key.Next: name = "Page Down"; break;
                case Key.PageUp: name = "Page Up"; break;
                case Key.Capital: name = "Caps Lock"; break;
                case Key.Snapshot: name = "Print Screen"; break;
                case Key.Scroll: name = "Scroll Lock"; break;
                case Key.NumLock: name = "Num Lock"; break;
                case Key.Apps: name = "Menu"; break;
                case Key.MediaPlayPause: name = "Play/Pause"; break;
                case Key.MediaNextTrack: name = "Next track"; break;
                case Key.MediaPreviousTrack: name = "Previous track"; break;
                default: name = k >= Key.D0 && k <= Key.D9 ? (k - Key.D0).ToString() : k.ToString(); break;
            }
            string mods = ((m & ModifierKeys.Control) != 0 ? "Ctrl + " : "") + ((m & ModifierKeys.Alt) != 0 ? "Alt + " : "") + ((m & ModifierKeys.Shift) != 0 ? "Shift + " : "") + ((m & ModifierKeys.Windows) != 0 ? "Win + " : "");
            return mods + name;
        }

        // ---------------------------------------------------------------- Settings > Shortcuts
        static string ScopeNote(string scope) { return scope == "download" ? "on the Download page" : scope == "queue" ? "on the Queue page" : scope == "convert" ? "on the Convert page" : null; }

        void BuildShortcutsPage(StackPanel host)
        {
            StackPanel card = Sec("In every app");
            Hash gl = Conf.S.H("Global");
            CheckBox en = new CheckBox { Style = (Style)Br("RowSwitch"), IsChecked = gl.B("Enabled") };
            en.Click += (s, e) => { gl["Enabled"] = en.IsChecked == true; Conf.Save(); AppCore.RegisterGlobalHotkeys(); RebuildSettingsPage(); };
            AddRow(card, MakeRow("\uE765", "Global shortcuts", "Work anywhere, also while SOURDOH is in the tray. Copy a video link, press the shortcut, done.", en));
            if (gl.B("Enabled")) foreach (string[] a in AppCore.GlobalActions) AddRow(card, GlobalKeyRow(a[0], a[1]));

            string group = null;
            foreach (ActionDef a in Actions())
            {
                if (a.Group != group) { group = a.Group; card = Sec(group); }
                AddRow(card, KeyRow(a, a.Scope == "global" || a.Group == "Queue" ? null : "Only " + ScopeNote(a.Scope)));
            }
            AddRow(Sec("Defaults"), MakeRow("\uE777", "Reset the shortcuts", "Every shortcut goes back to its default, the global ones too.", RowBtn("Reset…", () =>
            {
                if (Ask("Reset the shortcuts?", "Every shortcut goes back to its default.", new[] { "Reset", "Cancel" }) != "Reset") return;
                Conf.S["Hotkeys"] = new Hash(); Conf.S["Global"] = Conf.Defaults().H("Global");
                Conf.Save(); AppCore.RegisterGlobalHotkeys(); UpdateHotkeyMap(); RebuildSettingsPage(); Toast("Shortcuts reset");
            })));
        }

        // search: shortcuts whose name or keys match
        int AddShortcutResults(string[] terms)
        {
            List<SRow> rows = new List<SRow>();
            foreach (string[] a in AppCore.GlobalActions) if (Matches("Shortcuts global " + a[1] + " " + KeyText(Conf.S.H("Global").S(a[0])), terms)) rows.Add(GlobalKeyRow(a[0], a[1]));
            foreach (ActionDef a in Actions()) if (Matches("Shortcuts " + a.Group + " " + a.Label + " " + KeyText(HotkeyFor(a.Id)), terms)) rows.Add(KeyRow(a, ScopeNote(a.Scope) == null ? null : "Only " + ScopeNote(a.Scope)));
            if (rows.Count == 0) return 0;
            StackPanel card = Sec("Shortcuts");
            foreach (SRow r in rows) AddRow(card, r);
            return rows.Count;
        }

        SRow GlobalKeyRow(string id, string label)
        {
            Hash gl = Conf.S.H("Global");
            string def = Conf.Defaults().H("Global").S(id), now = gl.S(id);
            SRow r = KeyRow(label, null, now, btn => StartCapture(btn, null, id), now == def ? null : (Action)(() => { gl[id] = def; Conf.Save(); AppCore.RegisterGlobalHotkeys(); RebuildSettingsPage(); }), def);
            string shown = Hotkeys.Display(now);
            if (now.Length > 0 && AppCore.GlobalHotkeyErrors.Any(x => x.StartsWith(shown + " ", StringComparison.Ordinal))) r.Error("Another program already uses these keys. Pick others.");
            return r;
        }

        SRow KeyRow(ActionDef a, string note)
        {
            bool custom = Conf.S.H("Hotkeys").ContainsKey(a.Id);
            return KeyRow(a.Label, note, HotkeyFor(a.Id), btn => StartCapture(btn, a, null), custom ? (Action)(() => { Conf.S.H("Hotkeys").Remove(a.Id); Conf.Save(); UpdateHotkeyMap(); RebuildSettingsPage(); }) : null, Hotkeys.Normalize(a.Keys));
        }

        SRow KeyRow(string label, string note, string combo, Action<Button> capture, Action reset, string def)
        {
            Button btn = new Button { Content = combo.Length > 0 ? KeyText(combo) : "Not set", Width = 170, Height = 30, Padding = T(8, 0, 8, 0), ToolTip = "Click, then press the new keys" };
            System.Windows.Automation.AutomationProperties.SetName(btn, label + ": " + (combo.Length > 0 ? KeyText(combo) : "not set"));
            if (combo.Length == 0) Res(btn, Control.ForegroundProperty, "Faint");
            btn.Click += (s, e) => capture(btn);
            Button r = IconButton("\uE7A7", "Back to " + (def.Length > 0 ? KeyText(def) : "not set"), () => { if (reset != null) reset(); });
            if (reset == null) r.Visibility = Visibility.Hidden;
            r.Margin = T(0, 0, 4, 0);
            SRow row = MakeRow(null, label, note, new StackPanel { Orientation = Orientation.Horizontal, Children = { r, btn } });
            row.G.MinHeight = 32; row.Box.Padding = T(16, 6, 16, 6);
            return row;
        }

        void StartCapture(Button btn, ActionDef a, string globalId)
        {
            bool same = _captureBtn == btn;
            CancelCapture();
            if (same) return;       // a second click on the same button stops it
            // Windows would run a global shortcut instead of passing its keys on, so they rest while keys are being picked
            for (int id = 100; id < 100 + AppCore.GlobalActions.Length; id++) if (AppCore.HelperHwnd != IntPtr.Zero) Native.UnregisterHotKey(AppCore.HelperHwnd, id);
            btn.Focus();
            _capture = a; _captureGlobal = globalId; _captureBtn = btn; _captureOld = btn.Content;
            btn.Content = "Press keys…";
            Res(btn, Control.BorderBrushProperty, "Accent");
            btn.LostKeyboardFocus += OnCaptureLost;
        }

        void OnCaptureLost(object s, KeyboardFocusChangedEventArgs e) { CancelCapture(); }

        // Esc, a click somewhere else, another page or another window: the old keys stay
        void CancelCapture()
        {
            Button b = _captureBtn;
            if (b == null) return;
            _capture = null; _captureGlobal = null; _captureBtn = null;
            b.LostKeyboardFocus -= OnCaptureLost;
            b.Content = _captureOld;
            b.ClearValue(Control.BorderBrushProperty);
            AppCore.RegisterGlobalHotkeys();
        }

        // why these keys can't be used, or null
        internal static string KeyProblem(string g, bool global, string scope)
        {
            if (g == "Tab" || g == "Shift+Tab" || g == "Alt+F4" || g == "Ctrl+Shift+Escape") return KeyText(g) + " belongs to Windows. Pick other keys.";
            bool modifier = g.StartsWith("Ctrl+") || g.StartsWith("Alt+") || g.StartsWith("Win+") || (g.StartsWith("Shift+") && g.Substring(6).Length > 1);
            if (global) return modifier ? null : "A global shortcut needs Ctrl, Alt or Win, otherwise it would block normal typing.";
            if ((g == "Return" || g == "Space") && scope != "queue") return KeyText(g) + " only works on the Queue page. Add Ctrl or Alt.";
            if (g == "Delete" && scope != "queue" && scope != "convert") return "Delete only works on the Queue and Convert pages. Add Ctrl or Alt.";
            return null;
        }

        // the shortcuts that react to the same keys at the same time (two pages may share keys)
        List<string> Clashes(string g, ActionDef mine, string gid)
        {
            List<string> l = new List<string>();
            foreach (string[] a in AppCore.GlobalActions) if (a[0] != gid && Conf.S.H("Global").B("Enabled") && Conf.S.H("Global").S(a[0]) == g) l.Add(a[1]);
            foreach (ActionDef a in Actions())
                if (a != mine && HotkeyFor(a.Id) == g && (mine == null || a.Scope == "global" || mine.Scope == "global" || a.Scope == mine.Scope)) l.Add(a.Label);
            return l;
        }

        void CompleteHotkeyCapture(string g)
        {
            ActionDef mine = _capture; string gid = _captureGlobal;
            CancelCapture();
            if (g == "Escape") return;
            if (g == "Back") { AssignKeys("", mine, gid); return; }
            string problem = KeyProblem(g, gid != null, mine == null ? null : mine.Scope);
            if (problem != null) { Toast(problem, 4500); return; }
            List<string> others = Clashes(g, mine, gid);
            if (others.Count == 0) { AssignKeys(g, mine, gid); return; }
            Disp().BeginInvoke(new Action(() =>     // not from inside the key event
            {
                string label = mine != null ? mine.Label : AppCore.GlobalActions.First(a => a[0] == gid)[1];
                if (Ask(KeyText(g) + " is taken", "“" + string.Join("” and “", others) + "” uses it. Use it for “" + label + "” instead? The other one is then without a shortcut.", new[] { "Use it here", "Cancel" }) == "Use it here") AssignKeys(g, mine, gid);
            }));
        }

        void AssignKeys(string g, ActionDef mine, string gid)
        {
            Hash gl = Conf.S.H("Global"), hk = Conf.S.H("Hotkeys");
            if (g.Length > 0)
            {
                foreach (string[] a in AppCore.GlobalActions) if (a[0] != gid && gl.S(a[0]) == g) gl[a[0]] = "";
                foreach (ActionDef a in Actions())
                    if (a != mine && HotkeyFor(a.Id) == g && (mine == null || a.Scope == "global" || mine.Scope == "global" || a.Scope == mine.Scope)) hk[a.Id] = "";
            }
            if (gid != null) gl[gid] = g;
            else if (g == Hotkeys.Normalize(mine.Keys)) hk.Remove(mine.Id);
            else hk[mine.Id] = g;
            Conf.Save(); AppCore.RegisterGlobalHotkeys(); UpdateHotkeyMap(); RebuildSettingsPage();
        }
    }
}
