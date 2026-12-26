using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace SOURDOH
{
    public partial class MainUi
    {
        // screenshots: settings:<page>[:<scroll in pixels, or end>], settings:search=<words>, settings:show=<setting>, settings:demo,
        // settings:about=<idle, uptodate, available, downloading, failed, checking or installing>
        internal void TestSettings(string[] parts)
        {
            if (parts[1].StartsWith("search=")) txtSetSearch.Text = parts[1].Substring(7);
            else if (parts[1].StartsWith("show=")) ShowSetting(parts[1].Substring(5));
            else if (parts[1] == "demo")
            {
                // a tool being installed and one that failed
                Encoders.DetectAsync();
                ShowSettingsPage("tools");
                _toolBusy = "ytdlp"; _toolText = "Downloading yt-dlp.exe… 40%"; _toolPct = 40;
                _toolError["js"] = "Installer failed with exit code 1603: another installation is already running. Close it and try again.";
                UpdateToolRows();
                _toolBusy = null;
            }
            else if (parts[1].StartsWith("about=")) TestAbout(parts[1].Substring(6));
            else ShowSettingsPage(parts[1]);
            if (parts.Length < 3) return;
            setScroll.UpdateLayout();
            if (parts[2] == "end") setScroll.ScrollToEnd(); else setScroll.ScrollToVerticalOffset(U.ToNum(parts[2]));
        }

        // the About page of an installed copy in a given state; key: any 128 digits make this build one that updates itself
        internal string TestAbout(string state)
        {
            AppPaths.Installed = true; if (Updates.Key.Length != 128) Updates.Key = new string('0', 128);
            Updates.ResetForTest();
            Conf.S.H("Updates")["Last"] = state == "idle" ? "" : DateTime.Now.Date.AddHours(9).AddMinutes(5).ToString("yyyy-MM-dd HH:mm", U.Inv);
            Conf.S.H("Updates")["Available"] = "";
            bool offer = state != "idle" && state != "uptodate" && state != "checking" && state != "failed";
            Updates.Load();
            if (offer) { Updates.Version = "9.8.7"; Updates.Size = 96L << 20; }
            if (state == "checking") Updates.Step = UpdateStep.Checking;
            if (state == "installing") Updates.Step = UpdateStep.Installing;
            if (state == "downloading") { Updates.Step = UpdateStep.Downloading; Updates.Done = 41L << 20; }
            if (state == "failed" || state == "notupdated") Updates.Error = "GitHub didn't answer after several tries. Your connection may be fine. Try again in a few minutes.";
            if (state == "notupdated") Updates.Updating = true;
            ShowSettingsPage("about");
            return string.Join("|", ((int)_upRow.Icon.Text[0]).ToString("X4"), _upRow.Title.Text, _upGo.Visibility == Visibility.Visible ? AutomationProperties.GetName(_upGo) : "-", _upBar.Visibility == Visibility.Visible ? "bar" : "",
                _aboutDot.Visibility == Visibility.Visible ? "dot" : "", _upNewsRow.Title.Text);
        }
        internal string TestSchedule(bool? on, string every)
        {
            if (on.HasValue && _upAuto.IsChecked != on) { _upAuto.IsChecked = on; _upAuto.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); }
            if (every != null) Cb.Sel(_upEvery, every);
            Hash u = Conf.S.H("Updates");
            return u.B("Auto") + "|" + u.S("Every") + "|" + (_upEvery.Visibility == Visibility.Visible) + "|" + TestRowShown("Updates.Install");
        }

        internal string[] TestSetPages { get { return SetPages.Select(p => p[0]).ToArray(); } }
        internal List<string[]> TestSchema { get { return _schema.Select(d => new[] { d.Path, d.Page, d.Label, d.Kind, d.Needs }).ToList(); } }
        internal string TestPlace { get { return _page + ":" + _setPage; } }
        internal int TestRows { get { return _rows.Count; } }
        internal int TestCards { get { return setPanel.Children.Count; } }
        internal bool TestRowShown(string path) { SRow r = _rows.FirstOrDefault(x => x.D != null && x.D.Path == path); return r != null && r.Box.Visibility == Visibility.Visible; }
        internal void TestPut(string path, object v) { Put(Def(path), v); }
        internal string TestTitle { get { return ((TextBlock)setPanel.Children[0]).Text; } }
        internal void TestLeaveSettings() { txtSetSearch.Clear(); GoTo("download"); }
        internal List<string> TestClashes(string keys, string id) { return Clashes(keys, Actions().First(a => a.Id == id), null); }

        // types into the box of a setting without leaving it
        internal void TestType(string path, string text) { ((TextBox)_rows.First(x => x.D != null && x.D.Path == path).Ctl).Text = text; }
        internal string TestError(string path) { return _rows.First(x => x.D != null && x.D.Path == path).Err.Text; }
        internal void TestSaveEdit() { SaveEdit(); }
        // picks a shortcut's button on the page, then presses keys
        internal string TestCapture(string id, string keys)
        {
            ActionDef a = Actions().First(x => x.Id == id);
            Button b = (Button)((StackPanel)_rows.First(r => r.Title.Text == a.Label).Ctl).Children[1];
            StartCapture(b, a, null);
            string during = (string)b.Content;
            if (keys == null) ShowSettingsPage("general"); else CompleteHotkeyCapture(keys);
            return during + "|" + (_captureBtn == null) + "|" + HotkeyFor(id);
        }

        internal int TestSearch(string q)
        {
            txtSetSearch.Text = "";
            setPanel.Children.Clear(); _rows.Clear();
            return BuildSearchResults(q);
        }

        internal List<string> TestBadGuideLinks()
        {
            List<string> bad = new List<string>();
            foreach (GuideSection s in Guide)
                foreach (string[] i in s.Items)
                    foreach (Match m in Regex.Matches(i[1], @"\{[^}]*\}"))
                    {
                        string p, q; Match t = TokenRx.Match(m.Value);
                        if (!t.Success || string.IsNullOrEmpty(TokenText(t, out p, out q))) bad.Add(s.Title + ": " + m.Value);
                    }
            return bad;
        }
    }

    public static partial class Tests
    {
        static void TestUi3(string work)
        {
            Section("settings, guide, shortcuts");
            Application app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            UiRes.Load(app); Themes.Apply();
            MainUi m = new MainUi();
            try
            {
                Hash def = Conf.Defaults();
                List<string[]> schema = m.TestSchema;
                string[] missing = schema.Where(d => U.GetNested(def, d[0]) == null).Select(d => d[0]).ToArray();
                Check("every setting on the pages exists in the defaults", missing.Length == 0, string.Join(", ", missing));
                string[] twice = schema.GroupBy(d => d[0]).Where(g => g.Count() > 1).Select(g => g.Key).ToArray();
                Check("no setting appears twice", twice.Length == 0, schema.Count + " settings" + (twice.Length > 0 ? ", twice: " + string.Join(", ", twice) : ""));
                string[] needs = schema.Where(d => d[4] != null && !(U.GetNested(def, d[4]) is bool)).Select(d => d[0]).ToArray();
                Check("dependent settings depend on a switch", needs.Length == 0, string.Join(", ", needs));
                Check("the corners setting is gone, the new ones are there", !schema.Any(d => d[0] == "UI.Radius") &&
                    new[] { "Download.SiteFolders", "Download.MinFreeGB", "Download.QuietOn", "Download.QuietFrom", "Download.QuietTo", "Download.QuietLimit" }.All(p => schema.Any(d => d[0] == p)));
                // settings that exist but have no place in the pages: either they live on another page, or they are bookkeeping
                HashSet<string> elsewhere = new HashSet<string> { "General.TrayHintShown", "Download.LastPreset", "UI.Mode", "UI.DarkTheme", "UI.LightTheme", "UI.Accent", "UI.Animations", "UI.LastPage",
                    "UI.WinW", "UI.WinH", "UI.WinX", "UI.WinY", "UI.Maximized", "Bridge.Trusted", "Tools.LastUpdate" };
                List<string> lost = new List<string>();
                foreach (string sec in new[] { "General", "Download", "Network", "Performance", "UI", "Bridge", "Tools", "Advanced" })
                    foreach (string k in def.H(sec).Keys) if (!elsewhere.Contains(sec + "." + k) && !schema.Any(d => d[0] == sec + "." + k)) lost.Add(sec + "." + k);
                Check("every setting has a place", lost.Count == 0, string.Join(", ", lost));

                m.GoTo("settings");
                foreach (string p in m.TestSetPages)
                {
                    string err = null;
                    try { m.ShowSettingsPage(p); } catch (Exception ex) { err = ex.Message; }
                    Check("settings page builds: " + p, err == null && m.TestCards > 1, err ?? m.TestTitle + ", " + m.TestRows + " rows");
                }
                m.GoTo("download"); m.GoTo("guide");
                Check("the guide opens inside Settings", m.TestPlace == "settings:guide" && m.TestTitle == "Guide", m.TestPlace);
                m.GoTo("queue"); m.GoTo("guide"); m.GoTo("settings");
                Check("going to Settings keeps its page", m.TestPlace == "settings:guide", m.TestPlace);
                m.ShowSettingsPage("nonsense");
                Check("an unknown settings page falls back", m.TestPlace == "settings:general", m.TestPlace);

                foreach (string q in new[] { "proxy", "quiet hours", "theme", "cookies", "ffmpeg", "uninstall", "CPU limit", "playlist", "Ctrl + L", "sponsor", "animations", "logs", "drive" })
                    Check("search finds “" + q + "”", m.TestSearch(q) > 0);
                Check("search finds nothing for nonsense", m.TestSearch("zxqwv") == 0);
                m.TestSearch("speed the rest of the day");
                Check("a dependent setting brings its switch", !m.TestRowShown("Download.QuietLimit") && m.TestRowShown("Download.QuietOn"));

                m.ShowSettingsPage("downloads");
                bool before = m.TestRowShown("Download.QuietFrom");
                m.TestPut("Download.QuietOn", true);
                Check("switching quiet hours on shows its times", !before && m.TestRowShown("Download.QuietFrom") && m.TestRowShown("Download.QuietLimit"));
                m.TestPut("Download.QuietOn", false);
                Check("and off hides them", !m.TestRowShown("Download.QuietFrom"));

                m.ShowSettingsPage("network");
                m.TestType("Network.RateLimit", "5 MB/s"); m.ShowSettingsPage("general");
                Check("text typed before leaving the page is saved", Conf.S.H("Network").S("RateLimit") == "5M", Conf.S.H("Network").S("RateLimit"));
                m.ShowSettingsPage("network");
                m.TestType("Network.RateLimit", "fast"); m.TestSaveEdit();
                Check("wrong text is explained and not saved", Conf.S.H("Network").S("RateLimit") == "5M" && m.TestError("Network.RateLimit").StartsWith("Not saved"), m.TestError("Network.RateLimit"));
                Conf.S.H("Network")["RateLimit"] = "";

                m.ShowSettingsPage("shortcuts");
                Check("Esc keeps the old keys", m.TestCapture("app.find", "Escape") == "Press keys…|True|Ctrl+F");
                Check("leaving the page ends the capture", m.TestCapture("app.find", null) == "Press keys…|True|Ctrl+F");
                m.ShowSettingsPage("shortcuts");
                Check("new keys are taken", m.TestCapture("app.find", "Ctrl+Shift+F9") == "Press keys…|True|Ctrl+Shift+F9" && Conf.S.H("Hotkeys").S("app.find") == "Ctrl+Shift+F9");
                Check("the default keys leave nothing behind", m.TestCapture("app.find", "Ctrl+F") == "Press keys…|True|Ctrl+F" && !Conf.S.H("Hotkeys").ContainsKey("app.find"));

                // ---- About
                bool wasIn = AppPaths.Installed; string k0 = Updates.Key;
                try
                {
                    string now = AppPaths.Version;
                    var want = new Dictionary<string, string> {
                        { "idle", "E895|Look for a new version|Check for updates|||What's new in " + now }, { "uptodate", "E73E|SOURDOH is up to date|Check for updates|||What's new in " + now },
                        { "checking", "E895|Checking for updates…|Cancel|bar||What's new in " + now }, { "available", "E896|SOURDOH 9.8.7 is available|Update now||dot|What's new in 9.8.7" },
                        { "downloading", "E896|Downloading SOURDOH 9.8.7|Cancel|bar|dot|What's new in 9.8.7" }, { "installing", "E896|Installing SOURDOH 9.8.7|-|bar|dot|What's new in 9.8.7" },
                        { "failed", "E783|Couldn't check for updates|Try again|||What's new in " + now }, { "notupdated", "E783|Couldn't update SOURDOH|Try again||dot|What's new in 9.8.7" } };
                    foreach (var w in want) { string got = m.TestAbout(w.Key); Check("About says how it is: " + w.Key, got == w.Value, got); }
                    m.TestAbout("uptodate");
                    string s1 = m.TestSchedule(null, null), s2 = m.TestSchedule(null, "week"), s3 = m.TestSchedule(false, null), s4 = m.TestSchedule(true, "month");
                    Check("the update schedule: every day at first", s1 == "True|day|True|True", s1);
                    Check("weekly and monthly can be chosen", s2 == "True|week|True|True" && s4 == "True|month|True|True", s2 + "  " + s4);
                    Check("switched off, how often and installing are hidden", s3 == "False|week|False|False", s3);
                    m.TestSchedule(null, "day");
                }
                finally { AppPaths.Installed = wasIn; Updates.Key = k0; Updates.ResetForTest(); Conf.S.H("Updates")["Last"] = ""; m.UpdateAboutPage(); }
                Check("search finds the update schedule", m.TestSearch("weekly") > 0 && m.TestSearch("report a problem") > 0);

                List<string> bad = m.TestBadGuideLinks();
                Check("the guide only mentions settings that exist", bad.Count == 0, string.Join("; ", bad));
                List<string> labels = schema.Select(d => d[2]).ToList();
                string[] said = MainUi.Guide.SelectMany(s => s.Items).SelectMany(i => Regex.Matches(i[1], @"Settings › [^.,;:]+").Cast<Match>().Select(x => x.Value)).ToArray();
                Check("the guide has no hand-written setting names", said.Length == 0, string.Join("; ", said));

                Check("times are read", MainUi.CheckValue("time", "1:00", 0, 0)[0] == "01:00" && MainUi.CheckValue("time", "7", 0, 0)[0] == "07:00" && MainUi.CheckValue("time", "23.30", 0, 0)[0] == "23:30" &&
                    MainUi.CheckValue("time", "11 pm", 0, 0)[0] == "23:00" && MainUi.CheckValue("time", "12am", 0, 0)[0] == "00:00" && MainUi.CheckValue("time", "24:00", 0, 0)[0] == "00:00" && MainUi.CheckValue("time", "0130", 0, 0)[0] == "01:30");
                Check("wrong times are refused", new[] { "", "25:00", "7:75", "night", "13 pm", "1:2:3", "-1" }.All(x => MainUi.CheckValue("time", x, 0, 0)[0] == null));
                Check("speeds are read", MainUi.CheckValue("rate", "5 MB/s", 0, 0)[0] == "5M" && MainUi.CheckValue("rate", "800k", 0, 0)[0] == "800K" && MainUi.CheckValue("rate", "1,5M", 0, 0)[0] == "1.5M" && MainUi.CheckValue("rate", "", 0, 0)[0] == "" && MainUi.CheckValue("rate", "0", 0, 0)[0] == "");
                Check("wrong speeds are refused", new[] { "fast", "5", "-3M", "5 apples" }.All(x => MainUi.CheckValue("rate", x, 0, 0)[0] == null));
                Check("numbers keep to their range", MainUi.CheckValue("int", "12", 0, 100)[0] == "12" && MainUi.CheckValue("int", "101", 0, 100)[0] == null && MainUi.CheckValue("int", "x", 0, 100)[0] == null && MainUi.CheckValue("num", "0,5", 0, 60)[0] == "0.5");
                Check("countries and segments", MainUi.CheckValue("country", "us", 0, 0)[0] == "US" && MainUi.CheckValue("country", "USA", 0, 0)[0] == null && MainUi.CheckValue("cats", "sponsor, intro", 0, 0)[0] == "sponsor,intro" && MainUi.CheckValue("cats", "ads", 0, 0)[0] == null);

                Check("key names are readable", MainUi.KeyText("Ctrl+Next") == "Ctrl + Page Down" && MainUi.KeyText("Alt+D1") == "Alt + 1" && MainUi.KeyText("Ctrl+NumPad5") == "Ctrl + Num 5" && MainUi.KeyText("Ctrl+Oem6") == "Ctrl + ]" && MainUi.KeyText("Return") == "Enter" && MainUi.KeyText("") == "");
                Check("a shortcut clash is found", m.TestClashes("Ctrl+P", "dl.download").Count == 1 && m.TestClashes("Ctrl+Return", "cv.convert").Count == 0 && m.TestClashes("Ctrl+Alt+D", "dl.download").Count == 1 && m.TestClashes("Ctrl+Shift+F9", "dl.download").Count == 0);
                Check("keys that can't work are refused", MainUi.KeyProblem("Tab", false, "global") != null && MainUi.KeyProblem("D", true, null) != null && MainUi.KeyProblem("Shift+D", true, null) != null && MainUi.KeyProblem("Delete", false, "global") != null &&
                    MainUi.KeyProblem("Delete", false, "queue") == null && MainUi.KeyProblem("Ctrl+Alt+D", true, null) == null && MainUi.KeyProblem("F5", false, "global") == null);

                Check("installer output is cleaned", MainUi.CleanLine("  \u2588\u2588\u2592\u2592  12.0 MB / 48.0 MB ") == "12.0 MB / 48.0 MB" && MainUi.CleanLine(" - ") == null && MainUi.CleanLine("\u001b[32mFound FFmpeg\u001b[0m") == "Found FFmpeg");
                Check("installer progress is read", Math.Abs(MainUi.PercentOf("12.0 MB / 48.0 MB") - 25) < 0.01 && MainUi.PercentOf("Downloading yt-dlp.exe… 40%") == 40 && MainUi.PercentOf("Starting package install") == -1);
                Check("only a settings file can be imported", MainUi.IsSettingsFile(Json.Write(def)) && !MainUi.IsSettingsFile("{\"a\":1}") && !MainUi.IsSettingsFile("[]") && !MainUi.IsSettingsFile("nonsense"));

                string md = Path.Combine(AppPaths.ExeDir, "CHANGELOG.md");
                if (File.Exists(md))
                {
                    string text = File.ReadAllText(md);
                    string[] gone = MainUi.Changes.SelectMany(v => v.Skip(1).Concat(new[] { "## " + v[0] })).Where(x => !text.Contains(x)).ToArray();
                    int items = Regex.Matches(text, @"^- ", RegexOptions.Multiline).Count, shown = MainUi.Changes.Sum(v => v.Length - 1);
                    Check("CHANGELOG.md and the Changelog page agree", gone.Length == 0 && items == shown, items + " / " + shown + (gone.Length > 0 ? ", missing: " + gone[0] : ""));
                }
                m.TestLeaveSettings();
            }
            finally { m.ForceClose(); }
        }
    }
}
