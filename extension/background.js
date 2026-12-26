// SOURDOH extension service worker: sends downloads to the app, owns the right-click menu and the shortcut.
// Chrome stops it after about 30 idle seconds, so nothing here lives in variables: everything is read from storage.
importScripts("defaults.js", "app.js");

// ---------------------------------------------------------------- feedback
async function notify(text, kind) {
  if ((await sourdohSettings()).feedback === "none") return;
  chrome.notifications.create("sourdoh-" + kind + "-" + Date.now(), { type: "basic", iconUrl: chrome.runtime.getURL("icons/icon128.png"), title: "SOURDOH", message: text }, () => void chrome.runtime.lastError);
}

chrome.notifications.onClicked.addListener(id => {
  chrome.notifications.clear(id);
  if (id.startsWith("sourdoh-")) sourdohApi("/api/show", { page: id.startsWith("sourdoh-ok") ? "queue" : "" });
});

// ---------------------------------------------------------------- the login for a link
// The site's cookies, read only when sending and only where allowed (the major sites, or every site once granted).
// from: { tabId, incognito } of the window the link comes from. A private window uses its own cookies, never the normal ones.
async function siteCookies(url, from) {
  const site = sourdohCookieDomain(url);
  if (!site || !(await sourdohSettings()).sendLogin) return undefined;
  try {
    const where = { domain: site };
    if (from && from.incognito) {
      const stores = await chrome.cookies.getAllCookieStores();
      const own = stores.find(x => x.tabIds.includes(from.tabId)) || stores.find(x => x.id !== "0");
      if (!own || own.id === "0") return undefined;
      where.storeId = own.id;
    }
    const list = await chrome.cookies.getAll(where);
    // partitioned cookies (CHIPS): only those set while visiting the site itself, not the ones its embeds got on other sites (Chrome 119+)
    try {
      const own = await chrome.cookies.getAll(Object.assign({ partitionKey: { topLevelSite: "https://" + site } }, where));
      const key = c => c.name + "\n" + c.domain + "\n" + c.path, have = new Set(list.map(key));
      for (const c of own) if (!have.has(key(c)) && !(c.partitionKey && c.partitionKey.hasCrossSiteAncestor)) { have.add(key(c)); list.push(c); }
    } catch (e) { }
    const out = list.filter(c => sourdohCookieFits(c, url))
      .map(c => ({ d: c.domain, h: !!c.hostOnly, p: c.path, s: !!c.secure, x: c.session ? 0 : Math.floor(c.expirationDate || 0), n: c.name, v: c.value, o: !!c.httpOnly }));
    return out.length && JSON.stringify(out).length < 700000 ? out : undefined;   // SOURDOH takes requests up to 1 MB
  } catch (e) { return undefined; }
}

// ---------------------------------------------------------------- actions
// o: { action: "download" | "open", url, preset, title, from, say }   say: show a notification (menu and shortcut)
async function sendToApp(o) {
  const s = await sourdohSettings();
  if (!sourdohUrl(o.url)) return { ok: false, error: "That isn't a web link." };
  const url = s.cleanUrls ? sourdohCleanUrl(o.url, o.action === "open") : o.url;
  const now = await sourdohStatus();   // also makes sure it is SOURDOH that gets the cookies, not another program on that port
  if (now.state === "offline") return { ok: false, offline: true, error: "SOURDOH isn't running." };
  if (now.state === "foreign") return { ok: false, foreign: true, error: "Another program is using port " + s.port + ". Set the same free port here and in SOURDOH." };
  if (now.state === "slow") return { ok: false, timeout: true, error: "SOURDOH didn't answer in time. Try again in a moment." };
  const ask = now.state === "untrusted";
  if (ask && o.say) await notify("SOURDOH is asking whether to allow this extension. Choose Allow to go on.", "warn");
  const cookies = await siteCookies(url, o.from);
  const r = o.action === "open" ? await sourdohApi("/api/open", { url, cookies }, 25000)
    : await sourdohApi("/api/download", { url, preset: o.preset || s.defaultPreset || "", title: o.title || "", cookies, quiet: true }, 25000);   // quiet: the extension does the telling
  // SOURDOH holds the request until you have answered its question, then carries on by itself
  if (r.timeout && ask) return { ok: true, waiting: true };
  return r;
}

async function run(o) {
  const s = await sourdohSettings();
  let r = await sendToApp(o);
  if (r.offline && s.launchIfClosed) { await launch(o); return { ok: true, launched: true }; }
  if (o.say) {
    if (r.ok && o.action === "download" && !r.waiting) await notify("Added to SOURDOH" + (r.preset ? " · " + r.preset : "") + (o.title ? "\n" + o.title : ""), "ok");
    else if (!r.ok) await notify(r.needsApproval ? "SOURDOH doesn't allow this extension yet. Open the SOURDOH panel and choose Connect." : r.error || "SOURDOH couldn't take the link.", "err");
  }
  if (r.ok && !r.waiting) sourdohFetchPresets();   // keeps the menu's preset names current
  return r;
}

// The app isn't running: a small tab starts it through a sourdoh:// link and then hands over what was asked for.
// The request waits in session storage (memory only), so the address never shows up in a tab's URL or in the history.
async function launch(o) {
  const id = crypto.randomUUID(), tab = { url: chrome.runtime.getURL("launch.html") + "?id=" + id, active: true };
  await chrome.storage.session.set({ ["launch:" + id]: o || { action: "show" } });
  const from = o && o.from;
  if (from && from.tabId >= 0 && !from.incognito) {   // next to the page, and back to it when the tab closes
    try { const t = await chrome.tabs.get(from.tabId); tab.openerTabId = t.id; tab.index = t.index + 1; tab.windowId = t.windowId; } catch (e) { }
  }
  await chrome.tabs.create(tab);
}

async function launchInfo(id) { const k = "launch:" + id; return (await chrome.storage.session.get(k))[k] || null; }

async function deliver(id) {
  const o = await launchInfo(id);
  if (!o) return { ok: true, gone: true };
  await chrome.storage.session.remove("launch:" + id);   // never sent twice
  if (o.action === "show") return { ok: true };
  const r = await sendToApp(Object.assign({}, o, { say: false }));
  if (!r.ok) await chrome.storage.session.set({ ["launch:" + id]: o });
  return r;
}

// ---------------------------------------------------------------- right-click menu
const ALL = ["http://*/*", "https://*/*"];
const YOUTUBE = ["*://*.youtube.com/*", "*://youtu.be/*", "*://*.youtube-nocookie.com/*"];
const YOUTUBE_LINKS = ["*://*.youtube.com/watch*", "*://*.youtube.com/shorts/*", "*://*.youtube.com/live/*", "*://*.youtube.com/clip/*", "*://*.youtube.com/playlist*", "*://*.youtube.com/redirect*", "*://youtu.be/*"];

let menuBuild = Promise.resolve();   // one rebuild at a time
function buildMenus() { return menuBuild = menuBuild.then(doBuildMenus).catch(() => { }); }

async function doBuildMenus() {
  await new Promise(res => chrome.contextMenus.removeAll(() => { void chrome.runtime.lastError; res(); }));   // the promise form needs Chrome 123
  const s = await sourdohSettings();
  if (!s.contextMenu) return;
  const p = await sourdohCachedPresets(), choice = sourdohPresetChoice(p.presets, p.def, s);
  const label = t => t.replace(/&/g, "&&");   // a single & would underline the next letter
  const add = o => chrome.contextMenus.create(o, () => void chrome.runtime.lastError);
  const links = s.contextScope === "all" ? ALL : s.contextScope === "youtube" ? YOUTUBE_LINKS : sourdohMatchPatterns();
  const pages = s.contextScope === "all" ? ALL : s.contextScope === "youtube" ? YOUTUBE : sourdohMatchPatterns();
  const groups = [
    { kind: "link", title: "Download link with SOURDOH", base: { contexts: ["link"], targetUrlPatterns: links } },
    { kind: "page", title: "Download with SOURDOH", base: { contexts: ["page", "video", "audio", "selection"], documentUrlPatterns: pages } }
  ];
  for (const g of groups) {
    const item = (id, title, more) => add(Object.assign({ id: g.kind + "|" + id, parentId: g.kind, title }, g.base, more));
    add(Object.assign({ id: g.kind, title: g.title }, g.base));
    item("dl|", "Download (" + label(choice.name) + ")");
    item("open|", "Open in SOURDOH…");
    item("sep|", undefined, { type: "separator" });
    for (const x of choice.list) item("dl|" + x.id, label(x.name));
  }
}

// what was clicked: the link, a link in the selected text, the player's own frame, the media file, or the page
function clickedUrl(info, kind) {
  if (kind === "link") return info.linkUrl;
  const sel = (info.selectionText || "").match(/https?:\/\/[^\s"'<>]+/);
  if (sel) return sel[0].replace(/[).,;:!?\]]+$/, "");
  if (info.frameUrl && info.frameUrl !== info.pageUrl && sourdohHostMatch(info.frameUrl) && sourdohPageKind(info.frameUrl) === "video") return info.frameUrl;
  const page = info.pageUrl || "", media = info.srcUrl || "";
  // on a page yt-dlp knows, the page is the better source; elsewhere the file itself (not a blob: made by the player)
  if (sourdohUrl(media) && !sourdohHostMatch(page)) return media;
  return page;
}

chrome.contextMenus.onClicked.addListener(async (info, tab) => {
  const [kind, action, ...rest] = String(info.menuItemId).split("|"), preset = rest.join("|");
  const url = clickedUrl(info, kind);
  if (!url || (action !== "dl" && action !== "open")) return;
  const samePage = tab && url === info.pageUrl;
  await runGuided({ action: action === "open" ? "open" : "download", url, preset, title: samePage ? sourdohCleanTitle(tab.title, url) : "",
    from: tab ? { tabId: tab.id, incognito: !!tab.incognito } : null, say: true }, !!samePage && !preset);
});

// whole pages: feeds and search results hold no video, and a channel is better chosen from in the app
async function runGuided(o, isPage) {
  if (isPage && o.action === "download") {
    const kind = sourdohPageKind(o.url);
    if (kind === "none" && sourdohHostMatch(o.url)) return notify("There's no video on this page. Open the video first, or right-click a link to it.", "warn");
    if (kind === "list") o.action = "open";
  }
  return run(o);
}

// ---------------------------------------------------------------- keyboard shortcut
chrome.commands.onCommand.addListener(async (command, tab) => {
  if (command !== "download-current") return;
  if (!tab) [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  const url = tab && tab.url || "";
  if (!sourdohUrl(url)) return notify("Open a video page first.", "warn");
  if (!sourdohInScope(url, (await sourdohSettings()).contextScope)) return notify("This site isn't on SOURDOH's list. Choose Every site in the extension's options to use the shortcut here.", "warn");
  await runGuided({ action: "download", url, title: sourdohCleanTitle(tab.title, url), from: { tabId: tab.id, incognito: !!tab.incognito }, say: true }, true);
});

// ---------------------------------------------------------------- messages from the extension's own pages
const MESSAGES = {
  send: m => run({ action: m.action === "open" ? "open" : "download", url: m.url, preset: m.preset, title: m.title, from: m.from, say: false }),
  start: async m => { await launch({ action: "show", from: m.from }); return { ok: true }; },
  launchInfo: m => launchInfo(m.id),
  deliver: m => deliver(m.id),
  pair: () => sourdohPair(25000)
};
chrome.runtime.onMessage.addListener((m, sender, reply) => {
  const f = m && Object.prototype.hasOwnProperty.call(MESSAGES, m.type) && MESSAGES[m.type];
  if (!f || sender.id !== chrome.runtime.id) return false;
  Promise.resolve(f(m)).then(reply, e => reply({ ok: false, error: String(e && e.message || e) }));
  return true;
});

// ---------------------------------------------------------------- keeping the menu right
chrome.storage.onChanged.addListener((changes, area) => {
  const keys = area === "sync" ? ["contextMenu", "contextScope", "menuPresets", "defaultPreset"] : area === "local" ? ["presets", "appDefault"] : [];
  if (keys.some(k => k in changes)) buildMenus();
});

chrome.runtime.onInstalled.addListener(async () => {
  // tidy what is stored: names no longer used, values that have a new name
  await chrome.storage.sync.remove(["clickAction", "showButton", "buttonStyle", "buttonLabel", "showOnShorts", "thumbButtons"]);
  await chrome.storage.local.remove(["presetsAt", "popupPreset"]);
  const old = await chrome.storage.sync.get(["feedback", "theme"]);
  if (old.feedback === "toast") await chrome.storage.sync.set({ feedback: "notification" });
  if (old.theme === "auto") await chrome.storage.sync.set({ theme: "app" });
  await buildMenus();
  await sourdohFetchPresets();
});
chrome.runtime.onStartup.addListener(async () => { await buildMenus(); await sourdohFetchPresets(); });
