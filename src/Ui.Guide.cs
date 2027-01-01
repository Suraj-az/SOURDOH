using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace SOURDOH
{
    // Settings > Guide and Changelog.
    // {Network.Proxy} in a text is a link to that setting, {page:tools} to a page, {key:dl.paste} and {global:clip.download} show the current keys.
    // Names come from the settings themselves, so the guide can't mention one that doesn't exist (the self-test checks it).
    public partial class MainUi
    {
        internal class GuideSection
        {
            public string Title, Where; public string[][] Items;
            public GuideSection(string title, string where, params string[][] items) { Title = title; Where = where; Items = items; }
        }

        static string[] G(string title, string text) { return new[] { title, text }; }

        internal static readonly GuideSection[] Guide = {
            new GuideSection("Downloading", "Download page",
                G("One video", "Paste a link and press Fetch to see the video and its formats, then Download. The line above the button says what you will get, and how big it is."),
                G("Without looking first", "Download works without Fetch too. Paste several links, separated by spaces or lines, and each becomes a download of its own."),
                G("From anywhere", "Copy a link in any program and press {global:clip.download}: it downloads with your default preset. {global:clip.open} opens it in SOURDOH instead, so you can choose."),
                G("The default preset", "The star beside the presets sets it. The browser extension, the clipboard shortcuts and sourdoh:// links use it."),
                G("Drag and drop", "Drop a link on the window to read it, or media files to convert them."),
                G("Already downloaded", "SOURDOH tells you when you downloaded a video before and the file is still there."),
                G("Clipboard watcher", "Turn on {General.ClipboardWatch} and copying a video link is enough. You choose what happens then.")),
            new GuideSection("Quality and formats", "Download page",
                G("Quality is a ceiling", "Up to 1080p takes the best version at or below 1080p, so a video that only exists in 720p still downloads."),
                G("A codec comes first", "With H.264 preferred, YouTube stops at 1080p, because it has no larger H.264. For 4K that opens in any editor, choose Best quality and convert to H.264 after downloading."),
                G("Automatic format", "Gives an MP4 when the video fits in one, otherwise an MKV. The picture is never encoded again just for the file type."),
                G("One exact stream", "Open All formats, click a video row, then Ctrl-click an audio row. Clear the choice to go back to the preset."),
                G("Frame rate", "Up to 30 fps can lower the resolution: YouTube has most 60 fps videos in 30 fps only in small sizes."),
                G("HDR", "{Download.PreferSdr} is on, because HDR looks gray in most editors. Turn it off to keep HDR."),
                G("Chapters", "One file per chapter, under More options, cuts a video into its chapters."),
                G("Even loudness", "Even out the volume, under More options, brings quiet and loud audio downloads to the same level. The converter can do it too."),
                G("Sponsor segments", "Turn on {Download.SponsorBlockUi}, then choose under More options whether to mark or cut them.")),
            new GuideSection("Playlists and channels", "Download page",
                G("A link with a playlist", "Only the video downloads. Show the playlist, under the preview, lists the rest."),
                G("Channels", "The main page of a channel lists Videos, Shorts and Live. Double-click one to open it."),
                G("Picking videos", "All and None act on the rows you see, so filter by title first."),
                G("Only what's new", "Turn on {Download.Archive}. Run the same playlist again later and only the new videos download."),
                G("Folders and numbers", "{Download.PlaylistFolder} and {Download.PlaylistNumbers} are on. {Download.SiteFolders} sorts everything by site.")),
            new GuideSection("The queue", "Queue page",
                G("Order", "New downloads appear at the top, and still start in the order you added them. Right-click a waiting one to start it next."),
                G("Pause and resume", "A paused download keeps what it has and goes on from there, also after a restart."),
                G("When you exit", "Downloads pause, and files you haven't converted yet stay in the list. Turn on {General.ResumeOnStart} to go on by themselves the next time."),
                G("Quiet hours", "With {Download.QuietOn}, downloads run at full speed between two times, such as 01:00 to 07:00. Outside them they wait, or run slowly if you set {Download.QuietLimit}."),
                G("Low disk space", "Downloads wait when the drive has less room than {Download.MinFreeGB} says, and go on when there is space again."),
                G("Cancel", "Deletes the unfinished files. Turn off {Download.DeletePartial} to keep them.")),
            new GuideSection("When a download fails", "Queue page",
                G("Update yt-dlp first", "Sites change often and new versions fix it within days: {page:tools}. {Tools.Channel} set to Nightly gets fixes sooner."),
                G("Sign in to confirm", "Private, members-only and age-restricted videos need your login. Send the link from the browser extension while you're signed in there, or choose {Network.CookiesBrowser}."),
                G("Too many requests", "Wait a while. For long playlists, lower {Download.Concurrent} and raise {Network.SleepRequests}."),
                G("Not available in your country", "Set {Network.Proxy} or use a VPN. TikTok is blocked on some networks, and this helps there too."),
                G("Read the log", "Select the download and press {key:q.log}. {Download.VerboseLog} adds what yt-dlp's developers ask for."),
                G("Fetch fails", "Download anyway skips the preview and lets yt-dlp try with your options.")),
            new GuideSection("Converting", "Convert page",
                G("The estimate", "SOURDOH encodes a few seconds from the middle of the file with your exact choices, and works out time and size from that. Expect them within 10 to 15 %."),
                G("Not worth it", "Means the result can't be better than the file you have. To change only the file type, such as MKV to MP4, pick a Remux target: it takes seconds and loses nothing."),
                G("Fit a size", "Pick a size such as 10 MB and SOURDOH chooses the bitrate. If the picture wouldn't hold up it lowers the resolution, and it encodes again if the result is still too big."),
                G("Graphics card or CPU", "Graphics cards are many times faster but make files 15 to 25 % larger for the same look. Use the CPU for files you keep, the card for quick shares."),
                G("Setups", "Save the choices you use often and pick them again later. A few are built in, such as one for 10 MB on Discord."),
                G("Old recordings", "Video from TV, DVDs and old camcorders is often interlaced, which shows as stripes in motion. SOURDOH removes them."),
                G("HDR", "Becomes normal color when the result is 8-bit. Keep 10-bit with HEVC or AV1 to keep HDR."),
                G("Images", "Colors, date, place and camera are kept in JPEG, PNG and WebP. AVIF and TIFF keep the colors only. Transparent areas get the background color when the new type has no transparency."),
                G("From Explorer", "Right-click media files and choose Convert with SOURDOH, once {General.ExplorerMenu} is on.")),
            new GuideSection("Browser extension", "Chrome, Edge, Brave, Vivaldi, Opera",
                G("Installing", "{page:browser} shows the three steps. The extension comes with SOURDOH."),
                G("Using it", "Pin it to the toolbar and click it on a video page. Download starts right away, Open in SOURDOH lets you choose first. It wears the theme and accent color you chose here."),
                G("Shortcuts", "Alt\u00A0+\u00A0Shift\u00A0+\u00A0S opens the panel, Alt\u00A0+\u00A0Shift\u00A0+\u00A0D downloads the page you're on. Change them at chrome://extensions/shortcuts."),
                G("Your login", "The extension can send your login for the one site you download from. SOURDOH keeps it in memory and by default uses it only when the site asks: {Network.ExtLogin}."),
                G("Every site", "The right-click menu covers the major sites. The extension's options turn it on for all of them."),
                G("SOURDOH is closed", "The extension starts it. Your browser asks once whether that's all right.")),
            new GuideSection("Speed, CPU and memory", "Settings",
                G("CPU limit", "{Performance.DlCpuCap} is a hard limit: 50 % means half of the whole processor, for yt-dlp and everything it starts."),
                G("Priority", "Only decides who goes first when the CPU is busy. Below normal keeps a game or editor in front smooth."),
                G("Cores", "Fewer cores keep a laptop cooler and quieter."),
                G("In the tray", "SOURDOH gives its memory back and does nothing until you need it.")),
            new GuideSection("File names", "Settings",
                G("Default name", "{Download.Template} takes text and yt-dlp fields: %(title)s, %(uploader)s, %(upload_date>%Y-%m-%d)s, %(height)sp, %(id)s."),
                G("Folders", "A / makes a folder: %(uploader)s/%(title)s.%(ext)s gives every channel its own."),
                G("Long titles", "%(title).150B stops at 150 bytes, which keeps paths short enough for Windows."),
                G("One download", "Type a name in the File name box on the Download page. The line under it shows the name the file will get.")),
            new GuideSection("Installing and moving", "SOURDOH.exe",
                G("What is installed", "SOURDOH, its browser extension, yt-dlp, FFmpeg and Deno, in one folder of your user account. It is in the Start menu and in Windows' list of apps."),
                G("Something is missing", "An antivirus program sometimes removes yt-dlp. Open SOURDOHSetup again: it puts back what is missing and keeps your settings."),
                G("Updating", "SOURDOH looks for a new version every day, week or month, as you choose in {page:about}. One click there installs it, or let it install updates by itself. Settings, queue and history stay, and downloads go on afterwards."),
                G("After an update", "Press the reload arrow of the extension on the browser's extensions page."),
                G("Another PC", "{page:advanced} exports and imports your settings, presets and shortcuts as one file.")),
            new GuideSection("Links and commands", "For scripts and other apps",
                G("Command line", "SOURDOH.exe <link> opens a link, --quick <link> downloads it with the default preset, --tray starts hidden, and file names open in the converter. A SOURDOH that is running receives them."),
                G("sourdoh:// links", "sourdoh://download?url=<link>&preset=mp3 starts a download. Presets: best, mp4, h264, 1080, 720, mp3, m4a, audio, thumb, subs. Needs {Bridge.Protocol}."),
                G("Silent setup", "SOURDOH.exe --install --quiet with --desktop, --startup or --explorer, and --uninstall --quiet.")),
            new GuideSection("Sites", "About 1,750",
                G("Without a login", "{sites:works} work with public videos."),
                G("With your login", "{sites:login}, Instagram reels and stories, and everything private or age-restricted."),
                G("Not sure?", "Paste the link and press Fetch.")) };

        // ---------------------------------------------------------------- texts with links
        static readonly Regex TokenRx = new Regex(@"\{(?:(page|key|global|sites):)?([A-Za-z.]+)\}");

        // what a token shows; page and path say where it leads. null = it points at nothing (a mistake in the text)
        internal string TokenText(Match m, out string page, out string path)
        {
            page = path = null;
            string kind = m.Groups[1].Value, id = m.Groups[2].Value;
            if (kind == "page") { string n = PageName(id); if (n == null) return null; page = id; return "Settings › " + n; }
            if (kind == "sites") return Sites.Names(id);
            if (kind == "key") { if (!Actions().Any(a => a.Id == id)) return null; string k = HotkeyFor(id); page = "shortcuts"; return k.Length > 0 ? Solid(KeyText(k)) : "its shortcut (not set)"; }
            if (kind == "global") { string[] a = AppCore.GlobalActions.FirstOrDefault(x => x[0] == id); if (a == null) return null; string k = Conf.S.H("Global").S(id); page = "shortcuts"; return k.Length > 0 && Conf.S.H("Global").B("Enabled") ? Solid(KeyText(k)) : "the global shortcut (not set)"; }
            SDef d = Def(id); if (d == null) return null;
            path = id;
            return d.Label;
        }

        static string Solid(string keys) { return keys.Replace(' ', '\u00A0'); }     // a key combination stays on one line

        string PlainText(string text) { return TokenRx.Replace(text, m => { string p, q; return TokenText(m, out p, out q) ?? m.Value; }).Replace('\u00A0', ' '); }

        void AddText(TextBlock tb, string text, string[] terms)
        {
            int i = 0;
            foreach (Match m in TokenRx.Matches(text))
            {
                if (m.Index > i) AddMarked(tb.Inlines, text.Substring(i, m.Index - i), terms);
                i = m.Index + m.Length;
                string page, path, shown = TokenText(m, out page, out path) ?? m.Value;
                if (page == null && path == null) { AddMarked(tb.Inlines, shown, terms); continue; }
                Hyperlink h = new Hyperlink { TextDecorations = null, Focusable = true, Cursor = Cursors.Hand };
                h.SetResourceReference(TextElement.ForegroundProperty, "AccentHi");
                AddMarked(h.Inlines, shown, terms);
                h.MouseEnter += (s, e) => h.TextDecorations = TextDecorations.Underline;
                h.MouseLeave += (s, e) => h.TextDecorations = null;
                h.Click += (s, e) => { if (path != null) ShowSetting(path); else ShowSettingsPage(page); };
                tb.Inlines.Add(h);
            }
            if (i < text.Length) AddMarked(tb.Inlines, text.Substring(i), terms);
        }

        // found words get a soft background
        static void AddMarked(InlineCollection to, string text, string[] terms)
        {
            if (terms == null || terms.Length == 0) { to.Add(new Run(text)); return; }
            int i = 0;
            foreach (Match m in Regex.Matches(text, string.Join("|", terms.Select(Regex.Escape)), RegexOptions.IgnoreCase))
            {
                if (m.Length == 0) continue;
                if (m.Index > i) to.Add(new Run(text.Substring(i, m.Index - i)));
                Run r = new Run(m.Value);
                r.SetResourceReference(TextElement.BackgroundProperty, "AccentSoft"); r.SetResourceReference(TextElement.ForegroundProperty, "Text");
                to.Add(r);
                i = m.Index + m.Length;
            }
            if (i < text.Length) to.Add(new Run(text.Substring(i)));
        }

        // ---------------------------------------------------------------- the pages
        void BuildGuidePage()
        {
            foreach (GuideSection s in Guide) setPanel.Children.Add(GuideCard(s, s.Items, null));
        }

        int AddGuideResults(string[] terms)
        {
            int n = 0;
            foreach (GuideSection s in Guide)
            {
                string[][] items = s.Items.Where(i => Matches(s.Title + " " + i[0] + " " + PlainText(i[1]), terms)).ToArray();
                if (items.Length == 0) continue;
                if (n == 0) setPanel.Children.Add(SecTitle("Guide"));
                setPanel.Children.Add(GuideCard(s, items, terms));
                n += items.Length;
            }
            return n;
        }

        Border GuideCard(GuideSection s, IEnumerable<string[]> items, string[] terms)
        {
            StackPanel sp = new StackPanel();
            DockPanel head = new DockPanel { Margin = T(0, 0, 0, 4) };
            TextBlock where = Res(new TextBlock { Text = s.Where, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center }, TextBlock.ForegroundProperty, "Faint");
            DockPanel.SetDock(where, Dock.Right);
            head.Children.Add(where);
            head.Children.Add(new TextBlock { Text = s.Title, Style = (Style)Br("CardTitle"), FontSize = 15, Margin = T(0, 0, 0, 0) });
            sp.Children.Add(head);
            foreach (string[] it in items)
            {
                Grid g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(.45, GridUnitType.Star), MaxWidth = 210 }); g.ColumnDefinitions.Add(new ColumnDefinition());
                TextBlock name = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = T(0, 0, 16, 0) };
                AddMarked(name.Inlines, it[0], terms);
                TextBlock text = Res(new TextBlock { FontSize = 12.5, LineHeight = 19, TextWrapping = TextWrapping.Wrap }, TextBlock.ForegroundProperty, "Muted");
                AddText(text, it[1], terms);
                Grid.SetColumn(text, 1);
                g.Children.Add(name); g.Children.Add(text);
                sp.Children.Add(Res(new Border { BorderThickness = T(0, 1, 0, 0), Padding = T(0, 12, 0, 12), Child = g, Margin = T(0, sp.Children.Count == 1 ? 8 : 0, 0, 0) }, Border.BorderBrushProperty, "LineSoft"));
            }
            return new Border { Style = (Style)Br("CardBorder"), Padding = T(20, 18, 20, 6), Margin = T(0, 0, 0, 12), Child = sp };
        }

        // the same entries as CHANGELOG.md (the self-test compares them)
        internal static readonly string[][] Changes = {
            new[] { "1.0.2",
                "Downloading never touches a file you already have. On some sites, saving the MP3 of a video deleted the video saved earlier, and a second song with the same name changed the first one.",
                "Videos with the same name that download at the same time each get their own file. So do two parts of one video.",
                "Converted photos keep their color profile, so pictures from a phone no longer look pale. JPEG, WebP and PNG also keep the camera details and the place.",
                "Old TV and camcorder recordings lose their stripes. You can turn that off under Picture.",
                "Videos from an iPhone keep the place where they were filmed.",
                "Photos are converted several at once.",
                "Converting to the same format is no longer called pointless when the file gets much smaller.",
                "The convert list is still there after a restart. Unfinished conversions go on if you want them to.",
                "The PC doesn't go to sleep while something is downloading or converting.",
                "After an update, the browser extension works again at once. Until now it found no SOURDOH until the next restart.",
                "yt-dlp and update checks also run on time when SOURDOH stays open in the tray for days.",
                "With two people signed in to one PC, links and logins from the browser no longer reach the SOURDOH of the other one.",
                "When AV1 encoding fails, you now see the real reason.",
                "A frame rate limit no longer costs resolution.",
                "Plugging the PC in no longer starts downloads you paused yourself.",
                "Folder names with $ or % work, and playlist numbers go to the file instead of its folder.",
                "The queue and the history are safe when another program has their file open at the start." },
            new[] { "1.0.1",
                "The highlight of the selected tab stays in its place and no longer crosses the other names. Only the small line below it slides.",
                "Check for updates automatically is one list now: Off, Daily, Weekly or Monthly.",
                "A helper program can no longer stay behind when SOURDOH closes at the wrong moment. It kept its file locked, so uninstalling left it in the temporary folder." },
            new[] { "1.0.0",
                "Download video, audio, thumbnails and subtitles from about 1,750 sites, with presets, playlists and channels.",
                "A queue that pauses, goes on after a restart, keeps quiet hours and waits when the drive runs low.",
                "A converter that tells you time, size and whether it's worth it before you start.",
                "A browser extension that wears SOURDOH's theme and accent color.",
                "Looks for updates every day, week or month, as you choose in Settings › About. One click installs them, or they install by themselves.",
                "Installs for you alone, without admin rights. yt-dlp, FFmpeg and Deno come with it, so there is nothing else to set up." } };

        void BuildChangelogPage()
        {
            bool first = true;
            foreach (string[] v in Changes)
            {
                StackPanel sp = new StackPanel();
                DockPanel head = new DockPanel { Margin = T(0, 0, 0, 8) };
                if (first && (AppPaths.Version + ".").StartsWith(v[0] + "."))
                {
                    TextBlock mark = Res(new TextBlock { Text = "This version", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center }, TextBlock.ForegroundProperty, "Faint");
                    DockPanel.SetDock(mark, Dock.Right); head.Children.Add(mark);
                }
                head.Children.Add(new TextBlock { Text = "Version " + v[0], Style = (Style)Br("CardTitle"), FontSize = 15, Margin = T(0, 0, 0, 0) });
                sp.Children.Add(head);
                foreach (string item in v.Skip(1))
                {
                    Grid g = new Grid { Margin = T(0, 3, 0, 3) };
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) }); g.ColumnDefinitions.Add(new ColumnDefinition());
                    g.Children.Add(Res(new Border { Width = 4, Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = T(2, 8, 0, 0) }, Border.BackgroundProperty, "Faint"));
                    TextBlock t = Res(new TextBlock { Text = item, FontSize = 12.5, LineHeight = 19, TextWrapping = TextWrapping.Wrap }, TextBlock.ForegroundProperty, "Muted");
                    Grid.SetColumn(t, 1); g.Children.Add(t);
                    sp.Children.Add(g);
                }
                setPanel.Children.Add(new Border { Style = (Style)Br("CardBorder"), Margin = T(0, 0, 0, 12), Child = sp });
                first = false;
            }
        }
    }
}
