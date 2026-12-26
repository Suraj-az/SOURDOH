// Theme and accent of the extension's pages: the ones chosen in the SOURDOH app, or the extension's own.
// Loaded in <head>, so the last look is there before anything is drawn.
const sourdohHex = c => typeof c === "string" && /^#[0-9a-f]{6}$/i.test(c);
const sourdohRgb = c => [16, 8, 0].map(s => parseInt(c.slice(1), 16) >> s & 255);
function sourdohMix(a, b, t) { const y = sourdohRgb(b); return "#" + sourdohRgb(a).map((v, i) => Math.round(v + (y[i] - v) * t).toString(16).padStart(2, "0")).join(""); }
function sourdohContrast(a, b) {
  const lum = c => { const [r, g, u] = sourdohRgb(c).map(v => (v /= 255) <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4)); return 0.2126 * r + 0.7152 * g + 0.0722 * u; };
  const x = lum(a), y = lum(b); return (Math.max(x, y) + 0.05) / (Math.min(x, y) + 0.05);
}
// the colour, moved towards another one only as far as text needs to be readable on every one of these backgrounds
function sourdohReadable(color, towards, on) {
  let t = 0, c = color;
  while (t < 1 && on.some(b => sourdohContrast(c, b) < 4.5)) c = sourdohMix(color, towards, t += 0.04);
  return c;
}

const SOURDOH_BUILTIN = {   // midnight and daylight, as in ui.css
  dark: { bg: "#07080B", panel: "#0C0D11", card: "#111318", card2: "#181B22", field: "#0B0C10", text: "#ECEEF2" },
  light: { bg: "#F2F4F8", panel: "#FFFFFF", card: "#FFFFFF", card2: "#EEF1F6", field: "#F8F9FB", text: "#121826" }
};
const SOURDOH_VARS = { bg: "--bg", panel: "--panel", card: "--card", card2: "--card2", field: "--field", line: "--line", lineSoft: "--line-soft", hover: "--hover", text: "--text", muted: "--muted", faint: "--faint",
  ok: "--ok", warn: "--warn", err: "--err", accent: "--accent", accentFill: "--accent-fill", onAccent: "--on-accent", link: "--link" };

// s: the options; app: { appTheme, appAccent } as last told by SOURDOH
function sourdohLook(s, app) {
  app = app || {};
  const theme = s.theme === "app" && app.appTheme && app.appTheme.colors ? app.appTheme : null, vars = {}, own = s.accent === "custom" && sourdohHex(s.accentCustom);
  let mode = theme ? (theme.dark ? "dark" : "light") : s.theme === "dark" || s.theme === "light" ? s.theme : "";
  if (theme) for (const k of Object.keys(SOURDOH_VARS)) if (sourdohHex(theme.colors[k])) vars[k] = theme.colors[k];
  const dark = mode ? mode === "dark" : matchMedia("(prefers-color-scheme: dark)").matches, base = Object.assign({}, SOURDOH_BUILTIN[dark ? "dark" : "light"], vars);
  if (own || !vars.accent) {
    vars.accent = own ? s.accentCustom : sourdohHex(app.appAccent) ? app.appAccent : "#3B82F6";
    delete vars.accentFill; delete vars.onAccent;
  }
  // without the app's own fill: a little darker than the accent, and bright accents further until white text reads well
  if (!vars.accentFill) { vars.accentFill = sourdohReadable(sourdohMix(vars.accent, "#000000", 0.13), "#000000", ["#FFFFFF"]); vars.onAccent = "#FFFFFF"; }
  const under = [base.bg, base.card, base.panel];
  vars.link = sourdohReadable(sourdohMix(vars.accent, dark ? "#FFFFFF" : "#000000", dark ? 0.3 : 0.15), base.text, under);
  for (const k of ["muted", "ok", "warn", "err"]) if (vars[k]) vars[k] = sourdohReadable(vars[k], base.text, k === "muted" ? under.concat(base.field, base.card2) : under);
  sourdohPaint([mode, vars]);
  try { localStorage.setItem("look", JSON.stringify([mode, vars])); } catch (e) { }
}
function sourdohPaint([mode, vars]) {
  const root = document.documentElement;
  if (mode === "dark" || mode === "light") root.dataset.theme = mode; else delete root.dataset.theme;
  for (const k of Object.keys(SOURDOH_VARS)) if (sourdohHex(vars[k])) root.style.setProperty(SOURDOH_VARS[k], vars[k]); else root.style.removeProperty(SOURDOH_VARS[k]);
}
try { sourdohPaint(JSON.parse(localStorage.getItem("look"))); } catch (e) { }
