// Starts the SOURDOH app through a sourdoh:// link, waits until it answers, hands over what was asked for and closes its tab.
const $ = id => document.getElementById(id);
const send = m => new Promise(res => chrome.runtime.sendMessage(m, r => { void chrome.runtime.lastError; res(r || { ok: false, error: "The extension was restarted. Close this tab and try again." }); }));
const id = new URLSearchParams(location.search).get("id") || "";
const WAIT = 20000;
let job = null, running = 0;

function say(title, text, buttons) {
  $("title").textContent = document.title = title; $("text").textContent = text;
  $("busy").hidden = !!buttons || title.startsWith("Done"); $("buttons").hidden = !buttons;
  if (buttons) { $("plain").hidden = buttons !== "unreachable" || !job || job.action === "show"; $("again").focus(); }
}
function openLink(link) { location.href = link; }
function done(title, text) { say(title, text); setTimeout(() => window.close(), 1200); }

async function start() {
  const mine = ++running;
  say("Starting SOURDOH…", "If your browser asks, choose Open.");
  await new Promise(r => setTimeout(r, 150));   // a link followed while the page still loads would cut the loading short
  openLink("sourdoh://show");
  const until = Date.now() + WAIT;
  while (Date.now() < until && mine === running) {
    await new Promise(r => setTimeout(r, 600));
    const s = await sourdohStatus();
    if (mine !== running) return;
    if (s.state === "untrusted" && job && job.action !== "show") say("Choose Allow in SOURDOH", "It's asking whether this extension may send downloads.");
    if (s.state === "ok" || s.state === "untrusted") return hand(mine);
    if (s.state === "foreign") return say("Another program is in the way", "Something else uses the port SOURDOH and this extension talk through. Set the same free port in both.", "unreachable");
  }
  if (mine === running) say("SOURDOH isn't answering", "Is it installed on this PC, with the browser extension turned on in its settings and the same port as in the options here?", "unreachable");
}

async function hand(mine) {
  const r = await send({ type: "deliver", id });
  if (mine !== running) return;
  if (!r.ok) return say("That didn't work", r.error || "SOURDOH couldn't take the link.", "failed");
  if (r.waiting) return say("Choose Allow in SOURDOH", "The download starts right after. You can close this tab.");
  if (!job || r.gone || job.action === "show") return done("Done", "SOURDOH is running.");
  done("Done", job.action === "open" ? "The link is open in SOURDOH." : "The download is in SOURDOH" + (r.preset ? " · " + r.preset : "") + ".");
}

$("again").onclick = start;
$("options").onclick = () => chrome.runtime.openOptionsPage();
// the link itself carries the download: works even when the app's extension connection is off (without your login, though)
$("plain").onclick = async () => {
  running++;
  const s = await sourdohSettings(), url = s.cleanUrls ? sourdohCleanUrl(job.url, job.action === "open") : job.url, preset = job.preset || s.defaultPreset;
  openLink("sourdoh://" + job.action + "?url=" + encodeURIComponent(url) + (job.action === "download" && preset ? "&preset=" + encodeURIComponent(preset) : ""));
  chrome.storage.session.remove("launch:" + id);
  done("Done", "The link was passed to SOURDOH.");
};

async function look() { sourdohLook(await sourdohSettings(), await chrome.storage.local.get(["appTheme", "appAccent"])); }
chrome.storage.onChanged.addListener((c, area) => { if (area === "local" && (c.appTheme || c.appAccent)) look(); });

(async () => {
  look();
  job = id ? await send({ type: "launchInfo", id }) : null;
  if (job && !job.action) job = null;
  if (job && job.url) { $("what").hidden = false; $("what").textContent = job.title || job.url.replace(/^https?:\/\/(www\.)?/, ""); }
  start();
})();
