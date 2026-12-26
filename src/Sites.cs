using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace SOURDOH
{
    // Major platforms and how they behave with yt-dlp. Checked on 18 Nov 2026 with yt-dlp 2026.10.26
    // against public videos (no login). yt-dlp itself knows about 1,750+ sites.
    public class Site
    {
        public string Name, Status, Note;   // Status: works | login | blocked
        public Site(string name, string status, string note) { Name = name; Status = status; Note = note; }
    }

    public static class Sites
    {
        public const string Tagline = "YouTube · Instagram · Facebook · X · TikTok · Twitch · SoundCloud · Vimeo · Reddit · 1,750+ more";

        public static readonly Site[] All = {
            new Site("YouTube", "works", "videos, Shorts, live, playlists, channels, YouTube Music"),
            new Site("Instagram", "works", "public posts; reels and stories often need your login"),
            new Site("Facebook", "works", "public videos and reels"),
            new Site("X / Twitter", "works", "video posts"),
            new Site("Twitch", "works", "clips and past broadcasts"),
            new Site("SoundCloud", "works", "tracks and playlists"),
            new Site("Dailymotion", "works", null),
            new Site("Bilibili", "works", null),
            new Site("Pinterest", "works", "video pins"),
            new Site("LinkedIn", "works", "video posts"),
            new Site("Bandcamp", "works", "tracks and albums"),
            new Site("Mixcloud", "works", null),
            new Site("Streamable", "works", null),
            new Site("Vimeo", "login", "embedded players work; vimeo.com pages now need your login"),
            new Site("Reddit", "login", "Reddit requires a signed-in session for video"),
            new Site("TikTok", "works", "some countries and networks block it; then it needs a proxy or VPN (Settings › Network)") };

        static readonly Regex Major = new Regex(@"^https?://([a-z0-9-]+\.)*(youtube\.com|youtu\.be|youtube-nocookie\.com|instagram\.com|facebook\.com|fb\.watch|x\.com|twitter\.com|tiktok\.com|twitch\.tv|soundcloud\.com|vimeo\.com|reddit\.com|redd\.it|dailymotion\.com|dai\.ly|bilibili\.com|b23\.tv|pinterest\.[a-z.]+|pin\.it|linkedin\.com|bandcamp\.com|mixcloud\.com|streamable\.com|threads\.(net|com)|kick\.com|rumble\.com|tumblr\.com|bsky\.app)(/|$)", RegexOptions.IgnoreCase);

        // folder names for "a folder per site"; other sites get their domain
        static readonly string[] Folders = { "youtube.com|YouTube", "instagram.com|Instagram", "facebook.com|Facebook", "x.com|X", "tiktok.com|TikTok", "twitch.tv|Twitch", "soundcloud.com|SoundCloud",
            "vimeo.com|Vimeo", "reddit.com|Reddit", "dailymotion.com|Dailymotion", "bilibili.com|Bilibili", "pinterest.com|Pinterest", "linkedin.com|LinkedIn", "bandcamp.com|Bandcamp", "mixcloud.com|Mixcloud",
            "streamable.com|Streamable", "threads.net|Threads", "kick.com|Kick", "rumble.com|Rumble", "tumblr.com|Tumblr", "bsky.app|Bluesky", "archive.org|Internet Archive" };

        public static string FolderName(string url)
        {
            string key = BrowserLogin.SiteKey(url);
            if (string.IsNullOrEmpty(key)) return "Other sites";
            if (key.StartsWith("pinterest.", StringComparison.Ordinal)) key = "pinterest.com";
            foreach (string f in Folders) { int i = f.IndexOf('|'); if (f.Substring(0, i) == key) return f.Substring(i + 1); }
            return U.SafeFileName(key);
        }

        public static bool IsMajor(string url) { return Major.IsMatch(url ?? ""); }

        public static string Names(string status) { return string.Join(", ", All.Where(s => s.Status == status).Select(s => s.Name)); }
    }
}
