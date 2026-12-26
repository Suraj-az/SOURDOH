// Talks to the SOURDOH app on 127.0.0.1. Shared by the service worker, the popup, the options and the launch page.
async function sourdohSettings() { return sourdohOptions(await chrome.storage.sync.get(null)); }

// → the app's reply, or { ok: false, offline | timeout | foreign, error }
async function sourdohApi(path, body, timeoutMs, port) {
  if (!port) port = (await sourdohSettings()).port;
  const ctl = new AbortController(), timer = setTimeout(() => ctl.abort(), timeoutMs || 5000);
  let r;
  try {
    // always a POST, also for reading: only that carries the extension's Origin, and SOURDOH tells names and history to an approved extension only
    r = await fetch("http://127.0.0.1:" + port + path, { method: "POST", headers: { "Content-Type": "application/json" },
      body: JSON.stringify(body || {}), cache: "no-store", credentials: "omit", redirect: "error", signal: ctl.signal });
    const j = await r.json();
    if (!j || typeof j !== "object" || !("ok" in j)) throw new Error("not SOURDOH");
    j.http = r.status;
    return j;
  } catch (e) {
    if (ctl.signal.aborted) return { ok: false, timeout: true, error: "SOURDOH didn't answer in time." };
    if (r) return { ok: false, foreign: true, http: r.status, error: "Another program is using port " + port + "." };
    return { ok: false, offline: true, error: "SOURDOH isn't running." };
  } finally { clearTimeout(timer); }
}

// how things stand: ok | untrusted (not approved yet) | offline | slow (no answer) | foreign (something else on that port)
async function sourdohStatus(port) {
  const r = await sourdohApi("/api/ping", {}, 5000, port);
  if (!r.ok || r.app !== "SOURDOH") return { state: r.offline ? "offline" : r.timeout ? "slow" : "foreign" };
  if (!port) await sourdohRemember({ appAccent: r.accent || "", appTheme: sourdohTheme(r.theme) });   // open pages follow the change (storage.onChanged)
  return { state: r.trusted === false ? "untrusted" : "ok", version: r.version || "", ready: r.ready !== false, accent: r.accent || "" };
}

// the app's palette: { id, dark, colors: { bg: "#RRGGBB", … } }. Only real colours get through; null from an app that doesn't send one.
function sourdohTheme(t) {
  if (!t || typeof t !== "object" || !t.colors || typeof t.colors !== "object") return null;
  const colors = {};
  for (const [k, v] of Object.entries(t.colors)) if (/^[a-z]\w{1,20}$/i.test(k) && typeof v === "string" && /^#[0-9a-f]{6}$/i.test(v)) colors[k] = v;
  return colors.bg && colors.card && colors.text ? { id: String(t.id || "").slice(0, 60), dark: t.dark !== false, colors } : null;
}

// SOURDOH may still be on its usual port while the extension was set to another one
async function sourdohFindPort() {
  const port = (await sourdohSettings()).port, usual = SOURDOH_DEFAULTS.port;
  if (port === usual) return 0;
  const s = await sourdohStatus(usual);
  return s.state === "ok" || s.state === "untrusted" ? usual : 0;
}

// asks the app to approve this extension. The answer can take longer than a request may last, so look again until it is there.
async function sourdohPair(waitMs) {
  const until = Date.now() + (waitMs || 120000);
  const r = await sourdohApi("/api/pair", {}, 20000);
  if (r.ok || !r.timeout) return r;
  while (Date.now() < until) {
    const s = await sourdohStatus();
    if (s.state === "ok") return { ok: true };
    if (s.state === "offline" || s.state === "foreign") return { ok: false, offline: true, error: "SOURDOH isn't running." };
    await new Promise(res => setTimeout(res, 1000));
  }
  return { ok: false, error: "SOURDOH is still waiting for your answer." };
}

// ---------------------------------------------------------------- the last known state (shows at once, then refreshes)
async function sourdohRemember(values) {
  const old = await chrome.storage.local.get(Object.keys(values)), changed = {};
  for (const k of Object.keys(values)) if (JSON.stringify(old[k]) !== JSON.stringify(values[k])) changed[k] = values[k];
  if (Object.keys(changed).length) await chrome.storage.local.set(changed);
}

async function sourdohCachedPresets() {
  const l = await chrome.storage.local.get(["presets", "appDefault"]);
  return { presets: Array.isArray(l.presets) && l.presets.length ? l.presets : SOURDOH_FALLBACK_PRESETS, def: l.appDefault || "mp4", own: !!l.presets };
}

async function sourdohFetchPresets() {
  const r = await sourdohApi("/api/presets");
  if (r.ok && Array.isArray(r.presets) && r.presets.length) await sourdohRemember({ presets: r.presets, appDefault: r.default || "mp4" });
  return sourdohCachedPresets();
}
