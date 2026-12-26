const $ = id => document.getElementById(id);
const FIELDS = ["port", "launchIfClosed", "defaultPreset", "cleanUrls", "sendLogin", "contextMenu", "contextScope", "feedback", "theme", "accent", "accentCustom"];
const SCOPES = { major: "YouTube, Instagram, Facebook, X, TikTok, Twitch, SoundCloud, Vimeo, Reddit and more.", youtube: "YouTube and YouTube Music.", all: "yt-dlp knows 1,750+ sites, and tries any other page too." };
let S = sourdohOptions(), app = {}, savedTimer = 0, checking = 0;

function flash(text) { $("saved").textContent = text; $("saved").classList.add("on"); clearTimeout(savedTimer); savedTimer = setTimeout(() => $("saved").classList.remove("on"), 1400); }

async function save(key, value) {
  S[key] = value;
  try { await chrome.storage.sync.set({ [key]: value }); flash("Saved"); }
  catch (e) { flash("That couldn't be saved. Try again in a moment."); }   // Chrome limits how often synced options may change
  if (key === "port") check();
  look();
}

function look() {
  sourdohLook(S, app);
  $("accentCustom").hidden = S.accent !== "custom";
  $("scopeHint").textContent = SCOPES[S.contextScope];
}

function bind() {
  for (const k of FIELDS) {
    const el = $(k);
    if (el.type === "checkbox") { el.checked = !!S[k]; el.onchange = () => save(k, el.checked); }
    else if (el.type === "number") { el.value = S[k]; el.onchange = () => { const v = Math.round(+el.value); if (v >= 1024 && v <= 65535) save(k, v); else { el.value = S[k]; flash("The port is a number from 1024 to 65535."); } }; }
    else {
      el.value = S[k]; el.onchange = () => save(k, el.value);
      if (el.type === "color") el.oninput = () => { S[k] = el.value; look(); };   // saved once, when the picker closes
    }
  }
  look();
}

function fillPresets(p) {
  const list = p.presets, sel = $("defaultPreset"), nameOf = id => (list.find(x => x.id === id) || {}).name;
  const opt = (value, text) => { const o = document.createElement("option"); o.value = value; o.textContent = text; return o; };
  const items = [opt("", "App default: " + (nameOf(p.def) || "set in SOURDOH")), ...list.map(x => opt(x.id, x.name))];
  if (S.defaultPreset && !nameOf(S.defaultPreset)) items.push(opt(S.defaultPreset, "A deleted preset"));
  sel.replaceChildren(...items); sel.value = S.defaultPreset;
  $("presetList").replaceChildren(...list.map(x => {
    const b = document.createElement("button"), t = document.createElement("span"); b.type = "button"; b.title = x.hint || x.name;
    b.insertAdjacentHTML("beforeend", '<svg viewBox="0 0 16 16" aria-hidden="true"><path d="m3 8.5 3.2 3.2L13 4.8"/></svg>');
    t.className = "ellipsis"; t.textContent = x.name; b.prepend(t);
    b.setAttribute("aria-pressed", S.menuPresets.includes(x.id));
    b.onclick = () => {
      const on = b.getAttribute("aria-pressed") !== "true"; b.setAttribute("aria-pressed", on);
      const now = new Set(S.menuPresets.filter(id => nameOf(id))); if (on) now.add(x.id); else now.delete(x.id);   // forgets deleted presets too
      save("menuPresets", Array.from(now)); shownHint();
    };
    return b;
  }));
  shownHint(p.own);
}
let ownList = true;
function shownHint(own) {
  if (own !== undefined) ownList = own;
  $("shownHint").textContent = (S.menuPresets.length ? "The panel and the menu show these and the default." : "All of them, until you pick some.") + (ownList ? "" : " Start SOURDOH once to list your own.");
}

async function check() {
  const mine = ++checking, say = (dot, short, title, hint) => { $("dot").className = "dot " + dot; $("connText").textContent = short; $("connTitle").textContent = title; $("connHint").textContent = hint; };
  $("test").disabled = true;
  const r = await sourdohStatus();
  if (mine !== checking) return;
  $("test").disabled = false; $("pair").hidden = r.state !== "untrusted"; $("test").hidden = r.state === "untrusted";
  if (r.state === "ok") {
    say("ok", "Connected", "Connected to SOURDOH " + r.version, r.ready ? "The extension talks only to the SOURDOH app on this PC." : "yt-dlp isn't installed yet. Open SOURDOH once to set it up.");
    const p = await sourdohFetchPresets(); if (mine === checking) fillPresets(p);
  }
  else if (r.state === "untrusted") say("warn", "Not connected", "SOURDOH " + r.version + " doesn't know this extension yet", "Choose Connect here, then Allow in SOURDOH.");
  else if (r.state === "slow") say("warn", "Not answering", "SOURDOH isn't answering", "It may be busy. Check again in a moment.");
  else if (r.state === "foreign") say("err", "Wrong port", "Another program uses port " + S.port, "Set the same free port here and in SOURDOH › Settings › Browser extension.");
  else {
    say("err", "Not running", "SOURDOH isn't running", "Or it uses another port than " + S.port + ".");
    const usual = await sourdohFindPort();
    if (usual && mine === checking) say("warn", "Wrong port", "SOURDOH answers on port " + usual, "Change the port below to " + usual + " to connect.");
  }
}

// the login can be read on the major sites from the start; every other site needs this one-time grant
const EVERY = { origins: ["*://*/*"] };
async function loginScope() {
  const all = await chrome.permissions.contains(EVERY);
  $("loginAllHint").textContent = all ? "Allowed on every site." : "Works on the major sites. Allow every site to cover the rest.";
  $("loginAll").textContent = all ? "Major sites only" : "Allow every site";
  $("loginAll").onclick = async () => {
    try { await (all ? chrome.permissions.remove(EVERY) : chrome.permissions.request(EVERY)); } catch (e) { flash(String(e.message || e)); }
    loginScope();
  };
}

async function showKeys() {
  const all = await chrome.commands.getAll(), box = $("keys"), key = name => (all.find(c => c.name === name) || {}).shortcut || "";
  const part = (k, text) => { const e = document.createElement("kbd"); e.textContent = k || "not set"; return [e, " " + text]; };
  box.replaceChildren(...part(key("_execute_action"), "opens the panel"), "  ·  ", ...part(key("download-current"), "downloads this tab"));
}

$("test").onclick = check;
$("pair").onclick = async () => {
  $("pair").disabled = true; $("connTitle").textContent = "Choose Allow in SOURDOH"; $("connHint").textContent = "It's asking whether this extension may send downloads.";
  const r = await sourdohPair();
  $("pair").disabled = false; await check();
  if (!r.ok) $("connHint").textContent = r.needsApproval ? "SOURDOH said no. You can ask again in a minute." : r.error || "Not connected.";
};
$("shortcuts").onclick = () => chrome.tabs.create({ url: "chrome://extensions/shortcuts" });

let sure = 0;
$("reset").onclick = async () => {
  if (!sure) { $("reset").textContent = "Click again to reset"; sure = setTimeout(() => { sure = 0; $("reset").textContent = "Reset all options"; }, 3000); return; }
  clearTimeout(sure); sure = 0; $("reset").textContent = "Reset all options";
  await chrome.storage.sync.clear(); await chrome.storage.local.remove("lastPreset");
  S = sourdohOptions(); bind(); fillPresets(await sourdohCachedPresets()); check(); flash("All options are back to normal");
};

(async () => {
  const [s, l, p] = await Promise.all([sourdohSettings(), chrome.storage.local.get(["appTheme", "appAccent"]), sourdohCachedPresets()]);
  S = s; app = l;
  $("version").textContent = "Extension " + chrome.runtime.getManifest().version;
  bind(); fillPresets(p); loginScope(); showKeys(); check();
})();
window.addEventListener("focus", () => { showKeys(); sourdohStatus(); });   // back from the shortcuts page, or from picking a theme in the app
chrome.storage.onChanged.addListener((c, area) => {
  if (area === "local" && (c.appTheme || c.appAccent)) chrome.storage.local.get(["appTheme", "appAccent"]).then(l => { app = l; look(); });
});
