/**
 * Electron entry for the UI check (scripts/ui-qa.mjs): serves the built dist/ from wareflow://game/ as the
 * desktop app does, in an offscreen window of an exact size and a fresh profile, plays the scenario's steps
 * (clicks by label, keys, waits) and at each "shot" saves a screenshot and an audit of the page: text under
 * 11.5 px, clipped text, controls under 24×24 px or off screen, HUD panels past the window's edge, and each
 * text's contrast with its background (translucent panels composited over the world colour; text over a
 * gradient or the 3D view is counted as unmeasured). Development only; never touches %APPDATA%\WareFlow.
 *
 *   UIQA_DIST       the built game (dist/)
 *   UIQA_OUT        folder for the screenshots and results-<scenario>.json
 *   UIQA_SCENARIOS  a JSON file: [{ name, w, h, uiScale, steps: [[kind, arg, waitMs], ...] }]
 *   UIQA_DPI        a device scale factor, for Windows display scaling (1.25, 1.5)
 */
import { app, BrowserWindow, net, protocol } from 'electron';
import { mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { pathToFileURL } from 'node:url';

const DIST = path.resolve(process.env.UIQA_DIST ?? 'dist');
const OUT = path.resolve(process.env.UIQA_OUT ?? '.');
const SCENARIOS = JSON.parse(readFileSync(process.env.UIQA_SCENARIOS ?? '', 'utf8'));
// a fresh profile; scripts/ui-qa.mjs deletes it once this process has exited and let go of its files
const PROFILE = process.env.UIQA_PROFILE ?? mkdtempSync(path.join(tmpdir(), 'wareflow-uiqa-'));

protocol.registerSchemesAsPrivileged([{ scheme: 'wareflow', privileges: { standard: true, secure: true, supportFetchAPI: true } }]);
app.setPath('userData', PROFILE);
app.commandLine.appendSwitch('enable-unsafe-swiftshader');
if (process.env.UIQA_DPI) app.commandLine.appendSwitch('force-device-scale-factor', process.env.UIQA_DPI);

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

const AUDIT = `(() => {
  const vw = innerWidth, vh = innerHeight;
  const visible = (el) => {
    const r = el.getBoundingClientRect();
    if (r.width < 1 || r.height < 1) return false;
    const cs = getComputedStyle(el);
    if (cs.visibility === 'hidden' || cs.display === 'none' || Number(cs.opacity) === 0) return false;
    return r.right > 0 && r.bottom > 0 && r.left < vw && r.top < vh;
  };
  const label = (el) => (el.getAttribute('aria-label') || el.textContent || el.getAttribute('title') || el.tagName).trim().replace(/\\s+/g, ' ').slice(0, 60);
  const parse = (c) => { const m = c.match(/rgba?\\(([^)]+)\\)/); if (!m) return null; const p = m[1].split(/[ ,\\/]+/).filter(Boolean).map(Number); return { r: p[0], g: p[1], b: p[2], a: p.length > 3 ? p[3] : 1 }; };
  const lum = ({ r, g, b }) => { const f = (v) => { v /= 255; return v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; }; return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b); };
  const hex = ({ r, g, b }) => '#' + [r, g, b].map((v) => Math.round(v).toString(16).padStart(2, '0')).join('');
  const bgOf = (el) => {
    const layers = [];
    for (let e = el; e; e = e.parentElement) {
      const cs = getComputedStyle(e);
      if (cs.backgroundImage && cs.backgroundImage !== 'none') return null;
      const c = parse(cs.backgroundColor);
      if (c && c.a > 0) { layers.push(c); if (c.a >= 0.99) break; }
    }
    if (!layers.length) return null;
    let base = { r: 238, g: 240, b: 238 };
    for (const c of layers.reverse()) base = { r: c.r * c.a + base.r * (1 - c.a), g: c.g * c.a + base.g * (1 - c.a), b: c.b * c.a + base.b * (1 - c.a) };
    return base;
  };
  const uniq = (a) => { const seen = new Set(); return a.filter((x) => { const k = JSON.stringify(x); if (seen.has(k)) return false; seen.add(k); return true; }); };
  const small = [], clipped = [], lowContrast = [];
  let unmeasured = 0;
  const texts = [...document.querySelectorAll('body *')].filter((el) => [...el.childNodes].some((n) => n.nodeType === 3 && n.textContent.trim()) && visible(el));
  for (const el of texts) {
    const cs = getComputedStyle(el);
    const px = parseFloat(cs.fontSize);
    if (px < 11.5) small.push({ px: Math.round(px * 10) / 10, text: label(el) });
    if ((el.scrollWidth > el.clientWidth + 1 && (cs.overflow.includes('hidden') || cs.textOverflow === 'ellipsis')) || (el.scrollHeight > el.clientHeight + 2 && cs.overflowY === 'hidden' && el.clientHeight > 0)) clipped.push({ text: label(el), ellipsis: cs.textOverflow === 'ellipsis' || cs.webkitLineClamp !== 'none' });
    const fg = parse(cs.color);
    if (!fg) continue;
    const bg = bgOf(el);
    if (!bg) { unmeasured++; continue; }
    const L1 = lum(fg), L2 = lum(bg);
    const ratio = (Math.max(L1, L2) + 0.05) / (Math.min(L1, L2) + 0.05);
    const large = px >= 24 || (Number(cs.fontWeight) >= 700 && px >= 18.66);
    if (ratio < (large ? 3 : 4.5) && fg.a > 0.5) lowContrast.push({ ratio: Math.round(ratio * 100) / 100, px, fg: hex(fg), bg: hex(bg), text: label(el) });
  }
  const hudOverflow = [...document.querySelectorAll('[data-hud]')].filter(visible).map((el) => ({ hud: el.getAttribute('data-hud'), r: el.getBoundingClientRect() })).filter(({ r }) => r.bottom > vh + 1 || r.right > vw + 1 || r.left < -1).map(({ hud, r }) => ({ hud, rect: [r.left, r.top, r.right, r.bottom].map(Math.round) }));
  // HUD controls only: the 3D view's own picking targets (rack slots) are not buttons a player aims for
  const controls = [...document.querySelectorAll('[data-hud] button, [data-hud] a[href], [data-hud] input, [data-hud] select, [role=dialog] button, [role=dialog] input')].filter(visible);
  const tiny = [], offscreen = [];
  for (const el of controls) {
    const r = el.getBoundingClientRect();
    if (r.width < 24 || r.height < 24) tiny.push({ w: Math.round(r.width), h: Math.round(r.height), text: label(el) });
    if (r.left < -1 || r.top < -1 || r.right > vw + 1 || r.bottom > vh + 1) offscreen.push({ text: label(el) });
  }
  return { viewport: [vw, vh], dpr: devicePixelRatio, texts: texts.length, controls: controls.length, contrastUnmeasured: unmeasured, small: uniq(small), clipped: uniq(clipped), tinyControls: uniq(tiny), offscreenControls: uniq(offscreen), hudOverflow, lowContrast: uniq(lowContrast) };
})()`;

/** The file under dist/ for a game URL, never outside it (as desktop/main.mjs serves it). */
function serve(request) {
  const { host, pathname } = new URL(request.url);
  const file = path.resolve(DIST, decodeURIComponent(pathname).replace(/^\/+/, '') || 'index.html');
  const rel = path.relative(DIST, file);
  if (host !== 'game' || !rel || rel.startsWith('..') || path.isAbsolute(rel)) return new Response('Not found', { status: 404 });
  return net.fetch(pathToFileURL(file).toString());
}

async function run(sc) {
  const win = new BrowserWindow({ width: sc.w, height: sc.h, useContentSize: true, show: false, frame: false, backgroundColor: '#eef0ee', webPreferences: { contextIsolation: true, sandbox: true, offscreen: true, backgroundThrottling: false } });
  const log = { name: sc.name, size: [sc.w, sc.h], uiScale: sc.uiScale, steps: [] };
  const js = (code) => win.webContents.executeJavaScript(code, true);
  await win.loadURL('wareflow://game/index.html');
  await js(`localStorage.setItem('wareflow.settings', JSON.stringify(${JSON.stringify({ uiScale: sc.uiScale, ...(sc.settings ?? {}) })}))`);
  await win.loadURL('wareflow://game/index.html');
  // an offscreen window can come out a few pixels off the size asked for
  const [iw, ih] = await js('[innerWidth, innerHeight]');
  if (iw !== sc.w || ih !== sc.h) {
    const [cw, ch] = win.getContentSize();
    win.setContentSize(cw + sc.w - iw, ch + sc.h - ih);
  }
  await sleep(1500);
  for (const [kind, arg, wait] of sc.steps) {
    if (kind === 'click') {
      const ok = await js(`(() => { const want = ${JSON.stringify(arg)}; const el = [...document.querySelectorAll('button, [role=button], [role=tab], a')].find((e) => (e.textContent || '').trim().replace(/\\s+/g, ' ').startsWith(want) || e.getAttribute('aria-label') === want); if (el) el.click(); return !!el; })()`);
      log.steps.push({ click: arg, ok });
    } else if (kind === 'key') {
      for (const type of ['keyDown', 'char', 'keyUp']) if (type !== 'char' || arg.length === 1) win.webContents.sendInputEvent({ type, keyCode: arg });
    } else if (kind === 'shot') {
      await sleep(400);
      const img = await win.webContents.capturePage();
      writeFileSync(path.join(OUT, `${sc.name}--${arg}.png`), img.toPNG());
      log.steps.push({ shot: arg, audit: await js(AUDIT) });
    }
    await sleep(wait ?? (kind === 'shot' ? 0 : 600));
  }
  win.destroy();
  return log;
}

app.whenReady().then(async () => {
  protocol.handle('wareflow', serve);
  const results = { dpi: process.env.UIQA_DPI ?? '1', scenarios: [] };
  for (const sc of SCENARIOS) {
    try {
      results.scenarios.push(await run(sc));
    } catch (err) {
      results.scenarios.push({ name: sc.name, error: String(err) });
    }
  }
  writeFileSync(path.join(OUT, `results-${SCENARIOS.map((s) => s.name).join('+')}.json`), JSON.stringify(results, null, 2));
  app.quit();
});
