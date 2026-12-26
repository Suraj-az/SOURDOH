// The panel: shows what is known at once (cached presets, last connection), then asks the app and keeps itself current while open.
const $ = id => document.getElementById(id);
const send = m => new Promise(res => chrome.runtime.sendMessage(m, r => { const e = chrome.runtime.lastError; res(r || { ok: false, error: e ? "The extension was restarted. Try again." : "That didn't work." }); }));
const hook = new URLSearchParams(location.search);   // test hook: ?url=…&title=… describes the page instead of the active tab

let S = sourdohOptions(), tab = null, conn = "checking", ready = true, usualPort = 0, anyway = false;
let presets = { presets: SOURDOH_FALLBACK_PRESETS, def: "mp4" }, chosen = "", presetsShown = "", themeId = "";
let known = null, knownFor = "", busy = false, pairing = false, paused = false, timer = 0, round = 0, drawn = false;

// ---------------------------------------------------------------- the page in the active tab
async function readTab() {
  if (hook.has("url")) return { id: -1, url: hook.get("url"), title: hook.get("title") || "", status: hook.get("status") || "complete" };
  const [t] = await chrome.tabs.query({ active: true, currentWindow: true });
  return t || { id: -1, url: "" };
}
async function look() { sourdohLook(S, await chrome.storage.local.get(["appTheme", "appAccent"])); }
chrome.storage.onChanged.addListener((c, area) => { if (area === "local" && (c.appTheme || c.appAccent)) look(); });

const pageUrl = () => tab && (tab.url || tab.pendingUrl) || "";
const from = () => tab ? { tabId: tab.id, incognito: !!tab.incognito } : null;

function pageKind() {
  const url = pageUrl();
  if (!sourdohUrl(url)) return tab && tab.status === "loading" && (!url || url === "about:blank") ? "loading" : "blocked";
  if (anyway) return "video";
  if (!sourdohInScope(url, S.contextScope)) return "scope";
  return sourdohPageKind(url);
}

// ---------------------------------------------------------------- drawing
const STATUS = { checking: ["", "Connecting…"], ok: ["ok", "Ready"], untrusted: ["warn", "Not connected"], offline: ["err", "Not running"], slow: ["warn", "Not answering"], foreign: ["err", "Wrong port"], port: ["warn", "Wrong port"] };
const EMPTY = {
  loading: ["This page is still loading", "The video shows up here as soon as it's there."],
  blocked: ["Nothing to download here", "Open a video in this tab, or paste a link below."],
  scope: ["This site isn't on the list", "SOURDOH knows 1,750+ sites, so it may still work."],
  none: ["No video on this page", "Open the video itself, or paste a link below."]
};

function banner() {
  switch (conn) {
    case "untrusted": return { title: pairing ? "Choose Allow in SOURDOH" : "Connect to SOURDOH", text: pairing ? "It's asking whether this extension may send downloads." : "SOURDOH asks you once whether this extension may send downloads.", go: pairing ? "Waiting…" : "Connect", big: true };
    case "offline": return { title: "SOURDOH isn't running", text: S.launchIfClosed ? "Download starts it for you." : "Start it to download.", go: "Start" };
    case "slow": return { title: "SOURDOH isn't answering", text: "It may be busy. This panel keeps trying." };
    case "foreign": return { title: "Another program uses port " + S.port, text: "Set the same free port here and in SOURDOH › Settings › Browser extension.", go: "Options" };
    case "port": return { title: "SOURDOH is on port " + usualPort, text: "This extension is set to port " + S.port + ".", go: "Use " + usualPort };
  }
  return ready ? null : { title: "yt-dlp isn't installed yet", text: "Open SOURDOH once to set it up.", go: "Open" };
}

function render() {
  const [dot, text] = STATUS[conn], b = banner(), kind = pageKind(), url = pageUrl();
  $("dot").className = "dot " + dot; put($("status"), text);
  $("banner").hidden = !b;
  if (b) { put($("bannerTitle"), b.title); put($("bannerText"), b.text); $("bannerGo").hidden = !b.go; put($("bannerGo"), b.go || ""); $("banner").classList.toggle("big", !!b.big); $("bannerGo").classList.toggle("primary", !!b.big); $("bannerGo").disabled = pairing; }

  const usable = conn === "ok" || conn === "checking" || conn === "offline" || conn === "slow", canSend = usable && conn !== "slow" && (conn !== "offline" || S.launchIfClosed);
  const video = kind === "video", list = kind === "list";
  $("page").hidden = !usable || !(video || list);
  $("empty").hidden = !usable || video || list;
  $("presetBox").hidden = $("actions").hidden = $("page").hidden;
  $("pasteForm").hidden = !usable;
  if (!$("page").hidden) {
    put($("siteName"), sourdohSiteName(url) + (list ? " · playlist or channel" : ""));
    put($("pageTitle"), sourdohCleanTitle(tab.title, url) || url.replace(/^https?:\/\/(www\.)?/, ""));
    $("pageTitle").title = $("pageTitle").textContent;
    // a private window's icon isn't fetched again from this (normal) context
    const icon = !tab.incognito && /^(https?:|data:image\/)/.test(tab.favIconUrl || "") ? tab.favIconUrl : "icons/icon32.png";
    if ($("favicon").getAttribute("src") !== icon) $("favicon").src = icon;
    put($("dl"), list ? "Choose videos in SOURDOH" : known ? "Download again" : "Download");
    put($("openApp"), list ? "Download all" : "Open in SOURDOH");
    $("openApp").title = list ? "Downloads every video in it with the preset above" : "Choose quality, clips, subtitles and more in the app";
    $("dl").disabled = $("openApp").disabled = busy || !canSend;
    $("known").hidden = !known;
    if (known) $("knownOpen").hidden = $("knownReveal").hidden = !known.exists;   // moved or deleted since
    if (known) { put($("knownText"), "Downloaded " + niceDate(known.date) + (known.exists ? "" : ", moved or deleted since")); $("knownText").title = known.title; }
  }
  if (!$("empty").hidden) { const e = EMPTY[kind]; put($("emptyTitle"), e[0]); put($("emptyText"), e[1]); $("anyway").hidden = kind !== "none" && kind !== "scope"; }
  $("paste").disabled = !canSend;
  $("pasteGo").disabled = busy || !canSend;
  if (conn !== "ok") $("jobsBox").hidden = true;
  drawPresets();
  if (!drawn) { drawn = true; document.body.style.visibility = ""; }
}

function put(el, text) { if (el.textContent !== text) el.textContent = text; }
function setIcon(use, name) { use.setAttribute("href", "#i-" + name); }

function note(kind, text) {
  const n = $("note");
  n.hidden = !text; n.className = "note " + kind;
  n.firstElementChild.style.display = kind === "busy" ? "none" : "";
  setIcon(n.querySelector("use"), kind === "ok" ? "ok" : "warn");
  put(n.lastElementChild, text || "");
}

function niceDate(v) {
  const d = new Date(typeof v === "number" ? v : String(v || ""));
  if (isNaN(d)) return "before";
  const day = x => new Date(x.getFullYear(), x.getMonth(), x.getDate()).getTime(), ago = Math.round((day(new Date()) - day(d)) / 86400000);
  return ago === 0 ? "today" : ago === 1 ? "yesterday" : d.toLocaleDateString("en-GB", { day: "numeric", month: "short", year: "numeric" });
}

// ---------------------------------------------------------------- presets
function drawPresets() {
  const c = sourdohPresetChoice(presets.presets, presets.def, S);
  if (!c.list.some(x => x.id === chosen)) chosen = c.def;
  const sig = JSON.stringify([c.list, c.def]), box = $("presets");
  if (sig !== presetsShown) {
    presetsShown = sig;
    const hadFocus = box.contains(document.activeElement);
    box.classList.toggle("many", c.list.length > 10);
    box.replaceChildren(...c.list.map(x => {
      const b = document.createElement("button"), m = x.name.match(/^(.*\S)\s*\(([^()]*)\)$/);
      b.type = "button"; b.className = "preset"; b.dataset.id = x.id; b.setAttribute("role", "radio");
      b.title = (x.hint || x.name) + (x.id === c.def ? "\nDefault preset" : "");
      const t = document.createElement("span"); t.className = "ellipsis"; t.textContent = m ? m[1] : x.name; b.append(t);
      if (m) { const d = document.createElement("small"); d.className = "ellipsis"; d.textContent = m[2]; b.append(d); }
      return b;
    }));
    markPreset();
    if (hadFocus) box.querySelector("[tabindex='0']").focus();
    else { const on = box.querySelector("[aria-checked=true]"); if (on && c.list.length > 10) on.scrollIntoView({ block: "nearest" }); }
  } else markPreset();
}
function markPreset() { for (const b of $("presets").children) { const on = b.dataset.id === chosen; b.setAttribute("aria-checked", on); b.tabIndex = on ? 0 : -1; } }
function choose(b, focus) {
  if (!b) return;
  chosen = b.dataset.id; markPreset();
  if (focus) b.focus();
  // remembered until the default preset itself changes
  chrome.storage.local.set({ lastPreset: { id: chosen, def: sourdohPresetChoice(presets.presets, presets.def, S).def } });
}
$("presets").addEventListener("click", e => choose(e.target.closest(".preset")));
$("presets").addEventListener("dblclick", e => { if (e.target.closest(".preset")) $("dl").click(); });
$("presets").addEventListener("keydown", e => {
  const all = Array.from($("presets").children), i = all.indexOf(document.activeElement), cols = 2;
  const to = { ArrowRight: i + 1, ArrowLeft: i - 1, ArrowDown: i + cols, ArrowUp: i - cols, Home: 0, End: all.length - 1 }[e.key];
  if (e.key === "Enter") { e.preventDefault(); $("dl").click(); return; }
  if (i < 0 || to === undefined) return;
  e.preventDefault();
  if (to >= 0 && to < all.length) choose(all[to], true);
});

// ---------------------------------------------------------------- downloads list
const STATE = { queued: "Queued", running: "Downloading", paused: "Paused", done: "Done", failed: "Failed", cancelled: "Cancelled", skipped: "Skipped" };
const BUTTONS = {
  running: [["pause", "Pause", "pause"], ["cancel", "Cancel", "stop"]], queued: [["pause", "Pause", "pause"], ["cancel", "Cancel", "stop"]],
  paused: [["resume", "Resume", "play"], ["cancel", "Cancel", "stop"]], done: [["open", "Open the file", "play"], ["reveal", "Show in folder", "folder"]],
  failed: [["retry", "Try again", "retry"]], cancelled: [["retry", "Try again", "retry"]], skipped: [["retry", "Try again", "retry"]]
};
const rows = new Map();

function iconButton(action, label, icon, id) {
  const b = document.createElement("button"); b.className = "icon"; b.dataset.action = action; b.title = label; b.setAttribute("aria-label", label);
  const NS = "http://www.w3.org/2000/svg", v = document.createElementNS(NS, "svg"), u = document.createElementNS(NS, "use");
  v.setAttribute("aria-hidden", "true"); setIcon(u, icon); v.append(u); b.append(v);
  b.onclick = async () => {
    b.disabled = true;
    const r = await sourdohApi("/api/action", { id, action }, 8000);
    b.disabled = false;
    if (!r.ok) note("err", r.error || "That didn't work.");
    poll();
  };
  return b;
}

function jobText(j) {
  if (j.status === "running") {
    if (/^(Pausing|Cancelling)/.test(j.statusText || "")) return j.statusText;
    const p = j.progress > 0 ? Math.floor(j.progress) + "%" : "";
    return j.speed || (p && j.progress < 100) ? [p, j.speed, j.eta && j.eta + " left"].filter(Boolean).join(" · ") : j.info || j.statusText || "Starting…";
  }
  if (j.status === "failed") return (j.error || "Failed").split("\n")[0];
  if (j.status === "queued") return (j.statusText || "Queued") + (j.place > 0 ? j.place === 1 ? " · next in line" : " · number " + j.place + " in line" : "");
  return j.statusText || STATE[j.status] || "";
}

function drawJob(j, fresh) {
  let r = rows.get(j.id);
  if (!r) {
    const el = document.createElement("div"), mid = document.createElement("div"), t = document.createElement("div"), s = document.createElement("div"), bar = document.createElement("div"), fill = document.createElement("i"), btns = document.createElement("div");
    el.className = "job" + (fresh ? " rise" : ""); mid.className = "grow"; t.className = "t ellipsis"; bar.className = "bar"; bar.setAttribute("role", "progressbar"); btns.style.display = "flex";
    bar.append(fill); mid.append(t, s, bar); el.append(mid, btns);
    rows.set(j.id, r = { el, t, s, bar, fill, btns, status: "" });
  }
  put(r.t, j.title || ""); r.t.title = j.title || "";
  const text = jobText(j); put(r.s, text); r.s.title = j.status === "failed" ? j.error || "" : "";
  const pct = Math.max(0, Math.min(100, j.progress || 0));
  r.fill.style.width = pct + "%";
  r.bar.setAttribute("aria-valuenow", Math.round(pct)); r.bar.setAttribute("aria-label", j.title || "Download");
  if (r.status !== j.status) {   // buttons change only with the status, so focus and hover survive every refresh
    const focus = r.btns.contains(document.activeElement);
    r.status = j.status; r.s.className = "s ellipsis " + j.status; r.bar.hidden = !(j.status === "running" || (j.status === "paused" && pct > 0));
    r.btns.replaceChildren(...(BUTTONS[j.status] || []).map(b => iconButton(b[0], b[1], b[2], j.id)));
    if (focus && r.btns.firstChild) r.btns.firstChild.focus();
  }
  return r.el;
}

const MAX_ROWS = 8;
function drawJobs(r) {
  const all = Array.isArray(r.jobs) ? r.jobs : [], active = j => j.status === "running" || j.status === "queued";
  // the newest ones in the app's order; a running download is never left out
  const pick = new Set(all.slice(0, MAX_ROWS)), out = all.slice(MAX_ROWS).filter(j => j.status === "running");
  for (const j of out) { const drop = Array.from(pick).reverse().find(x => x.status !== "running"); if (!drop) break; pick.delete(drop); pick.add(j); }
  const jobs = all.filter(j => pick.has(j)), box = $("jobs"), first = $("jobsBox").hidden;
  jobs.forEach((j, i) => { const el = drawJob(j, !first); if (box.children[i] !== el) box.insertBefore(el, box.children[i] || null); });
  for (const [id, row] of rows) if (!jobs.some(j => j.id === id)) { row.el.remove(); rows.delete(id); }
  $("jobsBox").hidden = !jobs.length;
  put($("jobsTitle"), r.summary || "Downloads");
  paused = !!r.paused;
  $("pauseAll").hidden = !paused && !all.some(active);
  put($("pauseAll"), paused ? "Resume all" : "Pause all");
  const hold = typeof r.hold === "string" ? r.hold.trim() : "";
  $("hold").hidden = !hold; put($("hold").lastElementChild, hold); $("hold").title = hold;
  return all.some(active);
}

// ---------------------------------------------------------------- keeping current (only while the panel is open and visible)
async function poll() {
  clearTimeout(timer);
  if (document.hidden) return;
  const mine = ++round;
  let wait = 2000;
  if (conn === "ok") {
    const r = await sourdohApi("/api/jobs");
    if (r.ok) wait = drawJobs(r) ? 1000 : 2500; else await connect();
    if (r.ok && r.themeId && r.themeId !== themeId) { themeId = r.themeId; await sourdohStatus(); }   // another theme was picked in the app
  } else if (!pairing) await connect();
  if (round === mine) timer = setTimeout(poll, wait);
}
document.addEventListener("visibilitychange", poll);

async function connect() {
  const st = await sourdohStatus(), before = conn;
  if (st.state === "offline" && before !== "offline" && before !== "port") usualPort = await sourdohFindPort();
  conn = st.state === "offline" && usualPort ? "port" : st.state;
  if (st.state === "ok" || st.state === "untrusted") {
    usualPort = 0; ready = st.ready;
  } else ready = true;
  if (conn !== before) chrome.storage.session.set({ conn }).catch(() => { });
  render();
  if (conn === "ok" && before !== "ok") {
    sourdohFetchPresets().then(p => { presets = p; render(); });
    lookUp();
    const r = await sourdohApi("/api/jobs");
    if (r.ok) drawJobs(r);
  }
}

// ---------------------------------------------------------------- about this page: signed in? downloaded before?
async function lookUp() {
  const url = pageUrl(), kind = pageKind();
  if (url === knownFor) return;
  knownFor = url; known = null; $("login").hidden = true;
  if (kind !== "video") return;
  if (S.sendLogin && !tab.incognito) signedIn(url).then(yes => { if (pageUrl() === url) $("login").hidden = !yes; });
  if (conn !== "ok") { knownFor = ""; return; }
  const r = await sourdohApi("/api/known", { url: sourdohCleanUrl(url, false) });   // null when it wasn't
  if (knownFor !== url) return;
  const k = r.ok && (r.known === true ? r : r.known);
  known = k && k.date ? { date: k.date, title: k.title || "", exists: k.exists !== false } : null;
  render();
}
async function signedIn(url) {
  const site = sourdohCookieDomain(url), is = SOURDOH_SIGNED_IN[site];
  if (!is) return false;
  try { return (await chrome.cookies.getAll({ domain: site })).some(c => is.test(c.name) && c.value); } catch (e) { return false; }
}
async function openKnown(action) {
  const r = await sourdohApi("/api/action", { action, url: sourdohCleanUrl(pageUrl(), false) }, 8000);
  if (!r.ok) note("err", r.error || "SOURDOH couldn't open the file.");
}

// ---------------------------------------------------------------- sending
async function go(action, url, title) {
  if (busy || !url) return false;
  busy = true; render(); note("busy", action === "open" ? "Opening in SOURDOH…" : "Sending…");
  const r = await send({ type: "send", action, url, title, preset: chosen, from: from() });
  busy = false; render();
  if (!r.ok) { note(r.needsApproval ? "warn" : "err", r.needsApproval ? "SOURDOH doesn't allow this extension yet." : r.error || "That didn't work."); if (r.needsApproval || r.offline) connect(); return false; }
  if (r.launched) window.close();
  else if (r.waiting) note("warn", "Choose Allow in SOURDOH, then it starts.");
  else if (action === "open") window.close();
  else { note("ok", "Added" + (r.preset ? " · " + r.preset : "")); poll(); }
  return true;
}
const pageDownload = () => go("download", pageUrl(), sourdohCleanTitle(tab.title, pageUrl())), pageOpen = () => go("open", pageUrl(), "");
$("dl").onclick = () => pageKind() === "list" ? pageOpen() : pageDownload();
$("openApp").onclick = () => pageKind() === "list" ? pageDownload() : pageOpen();
$("anyway").onclick = () => { anyway = true; knownFor = ""; render(); lookUp(); $("dl").focus(); };
$("knownOpen").onclick = () => openKnown("openKnown");
$("knownReveal").onclick = () => openKnown("revealKnown");

// a pasted "youtube.com/watch?v=…" without https:// is a link too
function pastedLink() {
  const t = $("paste").value.trim(), m = t.match(/https?:\/\/[^\s"'<>]+/i);
  return m ? m[0] : /^[\w-]+(\.[\w-]+)+\/\S+$/.test(t) ? "https://" + t : "";
}
$("paste").oninput = () => { if (!$("note").hidden && !busy) note("", ""); };
$("pasteForm").onsubmit = async e => {
  e.preventDefault();
  const link = pastedLink();
  if (!link) { if ($("paste").value.trim()) note("warn", "That isn't a link."); $("paste").focus(); return; }
  if (await go("download", link, "")) { $("paste").value = ""; render(); }
};
document.addEventListener("paste", e => {   // Ctrl+V anywhere
  if (e.target === $("paste") || $("pasteForm").hidden || $("paste").disabled) return;
  const t = (e.clipboardData.getData("text") || "").trim();
  if (t) { e.preventDefault(); $("paste").value = t; $("paste").focus(); $("paste").oninput(); }
});
document.addEventListener("keydown", e => { if (e.key === "Enter" && document.activeElement === document.body && !$("actions").hidden) $("dl").click(); });

$("bannerGo").onclick = async () => {
  if (conn === "untrusted") {
    pairing = true; render();
    // the worker keeps asking when the panel closes; the panel itself waits as long as it is open
    const r = await sourdohPair();
    pairing = false;
    if (!r.ok) note("err", r.needsApproval ? "SOURDOH said no. Choose Connect to be asked again in a minute." : r.error || "Not connected.");
    else note("", "");
    await connect(); poll();
  } else if (conn === "offline") { await send({ type: "start", from: from() }); window.close(); }
  else if (conn === "foreign") chrome.runtime.openOptionsPage();
  else if (conn === "port") { await chrome.storage.sync.set({ port: usualPort }); S.port = usualPort; conn = "checking"; render(); await connect(); poll(); }
  else $("show").click();
};
$("show").onclick = async () => {
  if (conn === "ok" || conn === "untrusted") await sourdohApi("/api/show", { page: rows.size ? "queue" : "" }, 3000); else await send({ type: "start", from: from() });
  window.close();
};
$("opts").onclick = () => { chrome.runtime.openOptionsPage(); window.close(); };
$("pauseAll").onclick = async () => { await sourdohApi("/api/action", { action: paused ? "resumeAll" : "pauseAll" }, 8000); poll(); };
$("favicon").onerror = () => { if ($("favicon").getAttribute("src") !== "icons/icon32.png") { tab.favIconUrl = ""; $("favicon").src = "icons/icon32.png"; } };

// ---------------------------------------------------------------- start
document.body.style.visibility = "hidden";   // until the first complete picture, a few milliseconds
(async () => {
  const [stored, local, session, t, cached] = await Promise.all([chrome.storage.sync.get(null), chrome.storage.local.get(["appTheme", "appAccent", "lastPreset"]), chrome.storage.session.get("conn"), readTab(), sourdohCachedPresets()]);
  S = sourdohOptions(stored); tab = t; presets = cached;
  sourdohLook(S, local); themeId = local.appTheme ? local.appTheme.id : "";
  const def = sourdohPresetChoice(presets.presets, presets.def, S).def;
  chosen = local.lastPreset && local.lastPreset.def === def ? local.lastPreset.id : def;
  if (session.conn === "offline" || session.conn === "untrusted") conn = session.conn;   // no jump when nothing changed since last time
  render();
  lookUp();
  await connect();
  poll();
})();

// the page may still be loading, or change its address without loading (YouTube, Instagram)
if (!hook.has("url")) chrome.tabs.onUpdated.addListener((id, info, t) => {
  if (!tab || id !== tab.id || !("url" in info || "title" in info || "status" in info || "favIconUrl" in info)) return;
  if (t.url !== tab.url) anyway = false;
  tab = t; render(); lookUp();
});
