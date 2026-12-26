// Settings, sites and links. Shared by the service worker, the popup, the options and the launch page.
var SOURDOH_DEFAULTS = {
  port: 41717,
  defaultPreset: "",          // "" = the default preset chosen in the SOURDOH app
  contextMenu: true,
  contextScope: "major",      // major (YouTube, Instagram, Facebook, X, TikTok, Twitch…) | youtube | all
  menuPresets: [],            // preset ids shown in the popup and menus; empty = all
  feedback: "notification",   // notification | none (for the right-click menu and shortcut)
  theme: "app",               // app (the theme chosen in SOURDOH) | system | dark | light
  accent: "app",              // app (use SOURDOH's accent colour) | custom
  accentCustom: "#3B82F6",
  launchIfClosed: true,       // start SOURDOH through a sourdoh:// link when it isn't running
  cleanUrls: true,            // drop playlist, timestamp and tracking parameters
  sendLogin: true             // send the site's cookies with a download, so sign-in-only videos work
};

// stored options → complete, valid options (anything unknown becomes the default)
function sourdohOptions(stored) {
  var s = Object.assign({}, SOURDOH_DEFAULTS, stored || {});
  var pick = function (k, allowed) { if (allowed.indexOf(s[k]) < 0) s[k] = SOURDOH_DEFAULTS[k]; };
  pick("contextScope", ["major", "youtube", "all"]);
  pick("feedback", ["notification", "none"]);
  pick("theme", ["app", "system", "dark", "light"]);
  pick("accent", ["app", "custom"]);
  s.port = parseInt(s.port, 10);
  if (!(s.port >= 1024 && s.port <= 65535)) s.port = SOURDOH_DEFAULTS.port;
  if (!Array.isArray(s.menuPresets)) s.menuPresets = [];
  if (!/^#[0-9a-f]{6}$/i.test(s.accentCustom)) s.accentCustom = SOURDOH_DEFAULTS.accentCustom;
  if (typeof s.defaultPreset !== "string") s.defaultPreset = "";
  return s;
}

// Built-in presets (used until the app has listed the real ones)
var SOURDOH_FALLBACK_PRESETS = [
  { id: "best", name: "Best quality (MKV)" }, { id: "mp4", name: "Best quality MP4" }, { id: "h264", name: "Editor-ready MP4 (H.264)" },
  { id: "1080", name: "1080p MP4" }, { id: "720", name: "720p MP4" }, { id: "mp3", name: "MP3 audio (320 kbps)" },
  { id: "m4a", name: "M4A audio (original AAC)" }, { id: "audio", name: "Best audio (original format)" },
  { id: "thumb", name: "Thumbnail (JPG)" }, { id: "subs", name: "Subtitles only (SRT)" }
];

// the presets to offer, and which one is the default. A hidden or deleted default never leaves the list without a choice.
function sourdohPresetChoice(all, appDefault, s) {
  var list = all && all.length ? all : SOURDOH_FALLBACK_PRESETS;
  var has = function (id) { return list.some(function (x) { return x.id === id; }); };
  var def = s.defaultPreset && has(s.defaultPreset) ? s.defaultPreset : has(appDefault) ? appDefault : has("mp4") ? "mp4" : list[0].id;
  var shown = s.menuPresets.length ? list.filter(function (x) { return x.id === def || s.menuPresets.indexOf(x.id) >= 0; }) : list;
  return { list: shown, def: def, name: list.filter(function (x) { return x.id === def; })[0].name };
}

// ---------------------------------------------------------------- sites
// the major video platforms (host suffix → display name)
var SOURDOH_SITES = {
  "youtube.com": "YouTube", "youtu.be": "YouTube", "youtube-nocookie.com": "YouTube", "instagram.com": "Instagram", "facebook.com": "Facebook", "fb.watch": "Facebook",
  "x.com": "X", "twitter.com": "X", "tiktok.com": "TikTok", "twitch.tv": "Twitch", "soundcloud.com": "SoundCloud", "vimeo.com": "Vimeo", "reddit.com": "Reddit",
  "redd.it": "Reddit", "dailymotion.com": "Dailymotion", "dai.ly": "Dailymotion", "bilibili.com": "Bilibili", "b23.tv": "Bilibili", "pinterest.com": "Pinterest",
  "pin.it": "Pinterest", "linkedin.com": "LinkedIn", "bandcamp.com": "Bandcamp", "mixcloud.com": "Mixcloud", "streamable.com": "Streamable", "threads.net": "Threads",
  "threads.com": "Threads", "kick.com": "Kick", "rumble.com": "Rumble", "tumblr.com": "Tumblr", "bsky.app": "Bluesky"
};
var SOURDOH_MAJOR_HOSTS = Object.keys(SOURDOH_SITES);

function sourdohUrl(url) { try { var u = new URL(url); return /^https?:$/.test(u.protocol) ? u : null; } catch (e) { return null; } }

function sourdohHostMatch(url) {
  var u = sourdohUrl(url);
  if (!u) return null;
  var h = u.hostname.toLowerCase();
  return SOURDOH_MAJOR_HOSTS.filter(function (m) { return h === m || h.endsWith("." + m); })[0] || null;
}

function sourdohSiteName(url) {
  var m = sourdohHostMatch(url), u = sourdohUrl(url);
  return m ? SOURDOH_SITES[m] : u ? u.hostname.replace(/^www\./, "") : "";
}

function sourdohMatchPatterns() {
  return SOURDOH_MAJOR_HOSTS.map(function (h) { return "*://*." + h + "/*"; });   // "*." covers the bare host too
}

// may this page be sent, given the "Sites" option?
function sourdohInScope(url, scope) {
  if (!sourdohUrl(url)) return false;
  return scope === "all" || (scope === "youtube" ? sourdohSiteName(url) === "YouTube" : sourdohHostMatch(url) !== null);
}

// What each site's addresses are: a video (or post, track, live stream), a list (playlist, channel) or neither (feeds, search).
// Only used to guide: "Try this page anyway" is always there.
var SOURDOH_PAGES = {
  "YouTube": { video: /^\/(shorts|live|clip|embed|v|e)\/./, list: /^\/(@.|(channel|c|user)\/.)/ },
  "Instagram": { video: /^\/([^\/]+\/)?(p|reel|reels|tv)\/(?!audio\/)[^\/]+|^\/stories\/./ },
  "Facebook": { video: /^\/(reel\/.|share\/.|story\.php|permalink\.php|video\.php|.+\/(videos|posts|permalink)\/.)/ },
  "X": { video: /\/status\/\d|^\/i\/(broadcasts|spaces)\/./ },
  "TikTok": { video: /\/(video|photo)\/\d|^\/t\/.|^\/embed\/.|^\/@[^\/]+\/live/, list: /^\/@[^\/]+\/?$/ },
  "Twitch": { list: /^\/[^\/]+\/(videos|clips)\/?$/, none: /^\/((directory|search|settings|downloads|turbo|subscriptions|wallet|drops|inventory|friends|p|jobs)(\/|$)|$)/, rest: "video" },
  "SoundCloud": { none: /^\/((discover|search|you|stream|feed|charts|upload|settings|messages|notifications|pages|people)(\/|$)|$)/,
    list: /^\/[^\/]+\/?$|^\/[^\/]+\/(sets\/.|(tracks|albums|sets|reposts|likes|popular-tracks|toptracks)\/?$)/, rest: "video" },
  "Vimeo": { video: /\/\d{5,}/, list: /^\/(showcase|album|channels|groups|ondemand)\/./ },
  "Reddit": { video: /\/comments\/.|\/s\/./ },
  "Dailymotion": { video: /^\/(embed\/)?video\/.|^\/player/, list: /^\/playlist\/./ },
  "Bilibili": { video: /^\/(video|bangumi\/play|audio|cheese\/play)\/./ },
  "Pinterest": { video: /^\/pin\/./ },
  "LinkedIn": { video: /^\/(posts|feed\/update|events|learning|embed\/feed)\/./ },
  "Bandcamp": { video: /^\/(track\/.|EmbeddedPlayer)/, list: /^\/(album\/.|music\/?$)/ },
  "Mixcloud": { none: /^\/((discover|search|settings|upload|dashboard|categories)(\/|$)|$)/, list: /^\/[^\/]+\/?$/, rest: "video" },
  "Streamable": { none: /^\/((login|signup|settings|upload|pricing)(\/|$)|$)/, rest: "video" },
  "Threads": { video: /\/post\/./ },
  "Kick": { none: /^\/((browse|following|category|categories|search|settings)(\/|$)|$)/, list: /^\/[^\/]+\/(videos|clips)\/?$/, rest: "video" },
  "Rumble": { video: /^\/(v[0-9a-z]+[-.]|embed\/.|shorts\/.)/, list: /^\/(c|user|playlists)\/./ },
  "Tumblr": { none: /^\/((dashboard|explore|search|settings|inbox|tagged)(\/|$)|$)/, rest: "video" },
  "Bluesky": { video: /^\/profile\/[^\/]+\/post\/./ }
};

function sourdohPageKind(url) {
  var u = sourdohUrl(url);
  if (!u) return "none";
  var host = sourdohHostMatch(url), h = u.hostname.toLowerCase(), p = u.pathname, root = p === "/" || p === "", q = u.searchParams;
  if (!host) return root && !u.search && u.hash.length < 3 ? "none" : "video";
  // short links and players: anything after the host is a video
  if (/^(youtu\.be|fb\.watch|redd\.it|dai\.ly|b23\.tv|pin\.it)$/.test(host) || /^(vm|vt)\.tiktok\.com$|^on\.soundcloud\.com$/.test(h)) return root ? "none" : "video";
  if (/^(player|clips)\.twitch\.tv$|^w\.soundcloud\.com$|^player\.vimeo\.com$|^live\.bilibili\.com$/.test(h)) return root && !u.search ? "none" : "video";
  if (h === "space.bilibili.com") return root ? "none" : "list";
  var site = SOURDOH_SITES[host];
  if (site === "YouTube") {
    if (/^\/watch\/?$/.test(p)) return q.get("v") ? "video" : "none";
    if (/^\/playlist\/?$/.test(p) || /^\/embed\/videoseries/.test(p)) return q.get("list") ? "list" : "none";
  }
  if (site === "Facebook" && /^\/watch\/?/.test(p) && (q.get("v") || /^\/watch\/live/.test(p))) return "video";
  if (site === "Bandcamp" && root && !/^(www\.|daily\.)?bandcamp\.com$/.test(h)) return "list";   // an artist's page
  var r = SOURDOH_PAGES[site];
  if (r.none && r.none.test(p)) return "none";
  if (r.video && r.video.test(p)) return "video";
  if (r.list && r.list.test(p)) return "list";
  return r.rest || "none";
}

// "(3) Video - YouTube" → "Video"
function sourdohCleanTitle(title, url) {
  var t = String(title || "").replace(/^\(\d+\+?\)\s+/, "").trim();
  var site = sourdohSiteName(url).replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
  if (site) t = t.replace(new RegExp("\\s+[|/•·\\-–—]\\s+" + site + "\\s*$", "i"), "");
  return t.toLowerCase() === sourdohSiteName(url).toLowerCase() ? "" : t.slice(0, 300);
}

// ---------------------------------------------------------------- clean links
// "the page we are leaving to" wrappers some sites put around links
function sourdohUnwrap(url) {
  var u = sourdohUrl(url);
  if (!u) return url;
  var h = u.hostname.replace(/^www\./, ""), t = null;
  if (h === "youtube.com" && u.pathname === "/redirect") t = u.searchParams.get("q");
  else if (/^lm?\.(facebook|instagram|threads)\.(com|net)$/.test(h)) t = u.searchParams.get("u");
  else if (h === "out.reddit.com") t = u.searchParams.get("url");
  else if (/^google\.[a-z.]+$/.test(h) && u.pathname === "/url") t = u.searchParams.get("q") || u.searchParams.get("url");
  return t && sourdohUrl(t) ? t : url;
}

var SOURDOH_TRACKING = /^(utm_\w+|fbclid|gclid|gbraid|wbraid|dclid|msclkid|yclid|twclid|ttclid|mc_cid|mc_eid|_ga|_gl|igsh|igshid|ref_src|ref_url|mibextid|rdid|share_id|share_url|__cft__.*|__tn__|__xts__.*|spm_id_from|from_spmid|vd_source|share_source|share_medium)$/i;
// parameters that mean nothing to the video itself, per site
var SOURDOH_NOISE = {
  "X": /^(s|t)$/, "TikTok": /^(is_from_webapp|sender_device|sender_web_id|web_id|refer|referer_\w+|_r|_t|q|lang)$/, "SoundCloud": /^(si|in|in_system_playlist)$/,
  "Vimeo": /^(share|fl|fe)$/, "Reddit": /^(rdt|context)$/, "Dailymotion": /^(playlist|autoplay|mute)$/, "LinkedIn": /^(rcm|trk|lipi)$/, "Instagram": /^(hl|utm_\w+)$/
};

function sourdohCleanUrl(url, keepList) {
  url = sourdohUnwrap(url);
  var u = sourdohUrl(url);
  if (!u) return url;
  var site = sourdohSiteName(url), p = u.pathname, q = u.searchParams;
  if (site === "YouTube") {
    var base = u.hostname.toLowerCase() === "music.youtube.com" ? "https://music.youtube.com/" : "https://www.youtube.com/";   // YouTube Music has formats of its own
    var list = q.get("list"), tail = keepList && list ? "&list=" + encodeURIComponent(list) : "";
    var short = sourdohHostMatch(url) === "youtu.be" && p.split("/")[1];
    if (short) return "https://www.youtube.com/watch?v=" + encodeURIComponent(short) + tail;
    if (/^\/watch\/?$/.test(p) && q.get("v")) return base + "watch?v=" + encodeURIComponent(q.get("v")) + tail;
    if (/^\/(playlist|embed\/videoseries)/.test(p) && list) return base + "playlist?list=" + encodeURIComponent(list);
    if (p === "/embed/live_stream" && q.get("channel")) return "https://www.youtube.com/channel/" + encodeURIComponent(q.get("channel")) + "/live";
    var m = p.match(/^\/(shorts|live|embed|v|e)\/([A-Za-z0-9_-]{6,})/);
    if (m) return m[1] === "shorts" ? "https://www.youtube.com/shorts/" + m[2] : "https://www.youtube.com/watch?v=" + m[2] + tail;
  }
  var noise = SOURDOH_NOISE[site], drop = Array.from(q.keys()).filter(function (k) { return SOURDOH_TRACKING.test(k) || (noise && noise.test(k)); });
  if (!drop.length) return url;   // unchanged, byte for byte
  drop.forEach(function (k) { q.delete(k); });
  return u.href;
}

// ---------------------------------------------------------------- logins
// the domain whose cookies belong to a link (short links and old names map to the real site)
var SOURDOH_COOKIE_ALIAS = { "youtu.be": "youtube.com", "youtube-nocookie.com": "youtube.com", "redd.it": "reddit.com", "fb.watch": "facebook.com",
  "dai.ly": "dailymotion.com", "b23.tv": "bilibili.com", "pin.it": "pinterest.com", "twitter.com": "x.com", "threads.net": "threads.com" };
function sourdohCookieDomain(url) {
  var u = sourdohUrl(url);
  if (!u) return null;
  var h = u.hostname.toLowerCase().replace(/\.$/, "");
  if (/^[\d.]+$|:|^[^.]+$/.test(h)) return h;   // an address or a machine name
  var p = h.split(".");
  var sld = p.length >= 3 && p[p.length - 1].length === 2 && ["co", "com", "net", "org", "ac", "gov", "edu", "ne", "or", "go"].indexOf(p[p.length - 2]) >= 0;
  var d = p.slice(p.length <= 2 ? 0 : p.length - (sld ? 3 : 2)).join(".");
  return SOURDOH_COOKIE_ALIAS[d] || d;
}

// Does this cookie belong with a download of this link? On the major sites every cookie of that site does (their video servers are
// sibling hosts); anywhere else only what the browser itself would send there, so user-pages.example never gets a neighbour's cookies.
function sourdohCookieFits(cookie, url) {
  var d = String(cookie.domain || "").replace(/^\./, "").toLowerCase(), site = sourdohCookieDomain(url), u = sourdohUrl(url);
  if (!d || !site || !u) return false;
  if (sourdohHostMatch(url)) return d === site || d.endsWith("." + site);
  var h = u.hostname.toLowerCase();
  return h === d || (!cookie.hostOnly && h.endsWith("." + d));
}

// the cookie that means "signed in" on the sites where that is known
var SOURDOH_SIGNED_IN = { "youtube.com": /^(LOGIN_INFO|__Secure-3PAPISID|SAPISID)$/, "instagram.com": /^sessionid$/, "facebook.com": /^c_user$/, "x.com": /^auth_token$/, "tiktok.com": /^sessionid$/,
  "twitch.tv": /^auth-token$/, "reddit.com": /^reddit_session$/, "soundcloud.com": /^oauth_token$/, "bilibili.com": /^SESSDATA$/, "linkedin.com": /^li_at$/, "threads.com": /^sessionid$/ };
