/**
 * Electron entry for the long-session check (scripts/desktop-session.mjs): opens
 * the built game from dist/ as scripts/bench/main.mjs does, loads the busy
 * saved game, sets a game speed, and plays for a while, sampling every
 * WAREFLOW_SESSION_EVERY seconds the frame rate since the last sample, the
 * page's JavaScript heap, every Electron process's memory and the game clock.
 * Notes a lost WebGL context or a page that stops. Writes session.json to
 * WAREFLOW_BENCH_DIR. Development only; not part of the packaged app.
 *
 *   WAREFLOW_BENCH_DIR       folder for this run's profile data and session.json
 *   WAREFLOW_BENCH_SAVE      the save to load (scripts/bench-save.ts writes one)
 *   WAREFLOW_BENCH_QUALITY   ultra | high | balanced | low
 *   WAREFLOW_SESSION_MINUTES real minutes to play
 *   WAREFLOW_SESSION_SPEED   the speed key: 1 (1×), 2 (2×), 3 (4×) or 4 (8×)
 *   WAREFLOW_SESSION_EVERY   seconds between samples
 *   WAREFLOW_SESSION_SIZE    WxH: the window's content size (default: a maximized window's); with
 *                            --force-device-scale-factor=1 that is a screen of that resolution
 *   WAREFLOW_SESSION_SETTINGS JSON merged over the run's game settings (e.g. {"labels":"off"})
 *   WAREFLOW_SESSION_KEYS    keys pressed once the game runs, comma-separated (`space` pauses, `v` opens a page)
 *   WAREFLOW_SESSION_CLICK   a CSS selector clicked once after the keys (e.g. the heat map's button)
 *   WAREFLOW_BENCH_DIST      another build's dist/ folder to play (default: this checkout's)
 *   WAREFLOW_SESSION_ORBIT   1: the camera turns all the while (Q held a moment every few seconds)
 *   WAREFLOW_SESSION_HUD_MS  ms between HUD refreshes while the game runs (window.__wfHudMs; default the game's own)
 *   WAREFLOW_SESSION_HIDE_HUD 1: nothing of the page is drawn over the 3D view (the HUD still updates, unseen), as
 *                            the world screenshots hide it: tells the page's own drawing apart from the rest
 *   WAREFLOW_SESSION_NO_BLUR 1: the HUD is drawn as usual but without its frosted-glass blur (backdrop-filter)
 *   WAREFLOW_SESSION_GL_ATTRS JSON: extra WebGL context attributes for the game's canvas (window.__wfGlAttrs), e.g.
 *                            {"desynchronized":true}
 *   WAREFLOW_SESSION_CSS     a style sheet added to the page before the game starts (one CSS change at a time)
 *   WAREFLOW_SESSION_SHOTS   a folder: at the first and last sample, the page as Chromium composites it (capturePage)
 *                            and the window as Windows shows it (desktopCapturer), to check a run's frames by eye
 *
 * --disable-features given on the command line is merged with this script's own (CalculateNativeWinOcclusion).
 *
 * Each sample also has the 95th and 99th percentile frame times since the last, the DOM mutation records since the last
 * (how much of the page the HUD changed), and the WebGL work since the last
 * (bytes uploaded to textures and buffers; textures, buffers, programs and framebuffers made and deleted), counted by
 * wrapping the WebGL2 calls once the game runs (the game itself is unchanged).
 */
import { app, BrowserWindow, desktopCapturer, net, protocol, screen } from 'electron';
import { readFileSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const DIST = process.env.WAREFLOW_BENCH_DIST ? path.resolve(process.env.WAREFLOW_BENCH_DIST) : path.join(path.dirname(fileURLToPath(import.meta.url)), '..', '..', 'dist');
const CLICK = process.env.WAREFLOW_SESSION_CLICK ?? '';
const DIR = path.resolve(process.env.WAREFLOW_BENCH_DIR ?? '.');
const SAVE = readFileSync(process.env.WAREFLOW_BENCH_SAVE ?? '', 'utf8');
const QUALITY = process.env.WAREFLOW_BENCH_QUALITY ?? 'high';
const MINUTES = Number(process.env.WAREFLOW_SESSION_MINUTES ?? 10);
const SPEED = process.env.WAREFLOW_SESSION_SPEED ?? '4';
const EVERY = Number(process.env.WAREFLOW_SESSION_EVERY ?? 30);
const OVERRIDES = process.env.WAREFLOW_SESSION_SETTINGS ? JSON.parse(process.env.WAREFLOW_SESSION_SETTINGS) : {};
const KEYS = (process.env.WAREFLOW_SESSION_KEYS ?? '').split(',').filter(Boolean).map((k) => (k === 'space' ? ' ' : k));
const ORBIT = process.env.WAREFLOW_SESSION_ORBIT === '1';
const HUD_MS = Number(process.env.WAREFLOW_SESSION_HUD_MS || 0);
const HIDE_HUD = process.env.WAREFLOW_SESSION_HIDE_HUD === '1';
const NO_BLUR = process.env.WAREFLOW_SESSION_NO_BLUR === '1';
const GL_ATTRS = process.env.WAREFLOW_SESSION_GL_ATTRS ? JSON.parse(process.env.WAREFLOW_SESSION_GL_ATTRS) : null;
const CSS = process.env.WAREFLOW_SESSION_CSS ?? '';
const SHOTS = process.env.WAREFLOW_SESSION_SHOTS ?? '';

// as desktop/main.mjs
const CSP = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; font-src 'self' data:; media-src 'self' blob:; connect-src 'self'; object-src 'none'; base-uri 'none'";
protocol.registerSchemesAsPrivileged([{ scheme: 'wareflow', privileges: { standard: true, secure: true, supportFetchAPI: true } }]);
app.setPath('userData', DIR);
if (process.platform === 'win32') app.commandLine.appendSwitch('force_high_performance_gpu');
app.commandLine.appendSwitch('enable-unsafe-swiftshader');
// with any features turned off on the command line (a second --disable-features would replace the first)
const offFeatures = app.commandLine.getSwitchValue('disable-features');
app.commandLine.appendSwitch('disable-features', ['CalculateNativeWinOcclusion', ...(offFeatures ? offFeatures.split(',') : [])].join(','));
// performance.memory reports real heap sizes rather than rounded ones
app.commandLine.appendSwitch('enable-precise-memory-info');

async function serve(request) {
  const { pathname } = new URL(request.url);
  const file = path.join(DIST, decodeURIComponent(pathname).replace(/^\/+/, '') || 'index.html');
  const res = await net.fetch(pathToFileURL(file).toString());
  if (!file.endsWith('.html')) return res;
  const headers = new Headers(res.headers);
  headers.set('Content-Security-Policy', CSP);
  return new Response(res.body, { status: res.status, headers });
}

const SEED = `(() => {
  localStorage.clear();
  localStorage.setItem('wareflow.save', ${JSON.stringify(SAVE)});
  localStorage.setItem('wareflow.settings', JSON.stringify({ graphics: ${JSON.stringify(QUALITY)}, frameCap: 0, showFps: false, dayNight: true, pauseInBackground: false, pauseForDecisions: false, sound: false, dayReport: false, ...${JSON.stringify(OVERRIDES)} }));
  localStorage.setItem('wareflow.profile', JSON.stringify({ name: 'Bench', title: 'Manager', badge: 'blue', createdAt: new Date(0).toISOString() }));
  return true;
})()`;

/** Continue the saved game, set the speed, and count frames from now on (window.__session). */
const START = `(async () => {
  const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
  const until = async (ok, ms) => { for (const end = Date.now() + ms; !ok(); ) { if (Date.now() > end) return false; await sleep(100); } return true; };
  const button = (text) => [...document.querySelectorAll('button')].find((b) => b.textContent.includes(text));
  if (${HUD_MS} > 0) window.__wfHudMs = ${HUD_MS};
  if (${JSON.stringify(GL_ATTRS)}) window.__wfGlAttrs = ${JSON.stringify(GL_ATTRS)};
  if (${JSON.stringify(CSS)}) { const st = document.createElement('style'); st.textContent = ${JSON.stringify(CSS)}; document.head.appendChild(st); }
  if (!(await until(() => button('Continue'), 20000))) return { error: 'no Continue button' };
  button('Continue').click();
  if (!(await until(() => !button('Continue') && document.querySelector('canvas'), 10000))) return { error: 'the game did not start' };
  await sleep(2000);
  window.dispatchEvent(new KeyboardEvent('keydown', { key: ${JSON.stringify(SPEED)}, code: 'Digit' + ${JSON.stringify(SPEED)}, bubbles: true }));
  const canvas = document.querySelector('canvas');
  const s = (window.__session = { frames: 0, lost: 0, restored: 0, worst: 0, last: performance.now(), deltas: [] });
  canvas.addEventListener('webglcontextlost', () => s.lost++);
  canvas.addEventListener('webglcontextrestored', () => s.restored++);
  const tick = (now) => { s.frames++; s.worst = Math.max(s.worst, now - s.last); s.deltas.push(now - s.last); s.last = now; requestAnimationFrame(tick); };
  // how much of the page changes: DOM mutation records (text, nodes, attributes) since the last sample
  s.mutations = 0;
  new MutationObserver((list) => { s.mutations += list.length; }).observe(document.body, { subtree: true, childList: true, characterData: true, attributes: true });
  requestAnimationFrame(tick);
  // WebGL work from here on: bytes uploaded, and objects made and deleted (the prototype is looked up at every call)
  const work = (window.__gl = { texBytes: 0, bufBytes: 0, tex: [0, 0], buf: [0, 0], prog: [0, 0], fb: [0, 0], sizes: {} });
  const P = WebGL2RenderingContext.prototype;
  const wrap = (name, f) => { const o = P[name]; P[name] = function (...a) { f(a); return o.apply(this, a); }; };
  const srcBytes = (src) => (src && typeof src === 'object' ? (src.byteLength ?? ((src.width ?? 0) * (src.height ?? 0) * 4)) : 0);
  wrap('texImage2D', (a) => { work.texBytes += a.length >= 9 ? (a[8] ? srcBytes(a[8]) : a[3] * a[4] * 4) : srcBytes(a[5]); });
  wrap('texSubImage2D', (a) => { work.texBytes += a.length >= 9 ? srcBytes(a[8]) : srcBytes(a[6]); });
  wrap('texImage3D', (a) => { work.texBytes += a[9] ? srcBytes(a[9]) : a[3] * a[4] * a[5] * 4; });
  wrap('texStorage2D', (a) => { work.texBytes += a[3] * a[4] * 4; });
  wrap('bufferData', (a) => { work.bufBytes += typeof a[1] === 'number' ? a[1] : srcBytes(a[1]); });
  wrap('bufferSubData', (a) => { const n = srcBytes(a[2]); work.bufBytes += n; work.sizes[n] = (work.sizes[n] ?? 0) + 1; });
  for (const [made, gone, key] of [['createTexture', 'deleteTexture', 'tex'], ['createBuffer', 'deleteBuffer', 'buf'], ['createProgram', 'deleteProgram', 'prog'], ['createFramebuffer', 'deleteFramebuffer', 'fb']]) {
    wrap(made, () => work[key][0]++);
    wrap(gone, () => work[key][1]++);
  }
  // keys for the run's conditions (pause, a page open), then the camera turning if asked
  for (const k of ${JSON.stringify(KEYS)}) {
    window.dispatchEvent(new KeyboardEvent('keydown', { key: k, bubbles: true }));
    window.dispatchEvent(new KeyboardEvent('keyup', { key: k, bubbles: true }));
    await sleep(500);
  }
  let clicked = null;
  if (${JSON.stringify(CLICK)}) {
    const el = document.querySelector(${JSON.stringify(CLICK)});
    clicked = !!el;
    el?.click();
    await sleep(500);
  }
  if (${ORBIT}) {
    setInterval(() => {
      window.dispatchEvent(new KeyboardEvent('keydown', { key: 'q', code: 'KeyQ', bubbles: true }));
      setTimeout(() => window.dispatchEvent(new KeyboardEvent('keyup', { key: 'q', code: 'KeyQ', bubbles: true })), 1500);
    }, 4000);
  }
  let gl = null;
  let attrs = null;
  try { const c = canvas.getContext('webgl2'); const d = c && c.getExtension('WEBGL_debug_renderer_info'); gl = c ? c.getParameter(d ? d.UNMASKED_RENDERER_WEBGL : c.RENDERER) : null; attrs = c ? c.getContextAttributes() : null; } catch {}
  return { gl, attrs, canvas: [canvas.width, canvas.height], dpr: devicePixelRatio, clicked };
})()`;

/** Frames and the worst frame since the last sample, the heap, and the site clock shown in the top bar. */
const SAMPLE = `(() => {
  const s = window.__session;
  const d = s.deltas.sort((a, b) => a - b);
  const q = (p) => (d.length ? d[Math.min(d.length - 1, Math.floor(p * d.length))] : null);
  const g = window.__gl;
  const out = { frames: s.frames, worst: s.worst, p95: q(0.95), p99: q(0.99), lost: s.lost, restored: s.restored, mutations: s.mutations, hudMs: window.__wfHudMs ?? null, heap: performance.memory?.usedJSHeapSize ?? null, heapTotal: performance.memory?.totalJSHeapSize ?? null, clock: document.querySelector('[data-hud="top"]')?.textContent.match(/\\d{2}:\\d{2}/)?.[0] ?? null, nodes: document.getElementsByTagName('*').length, gl: g ? JSON.parse(JSON.stringify(g)) : null };
  s.frames = 0;
  s.worst = 0;
  s.deltas = [];
  s.mutations = 0;
  if (g) Object.assign(g, { texBytes: 0, bufBytes: 0, tex: [0, 0], buf: [0, 0], prog: [0, 0], fb: [0, 0], sizes: {} });
  return out;
})()`;

app.whenReady().then(() => {
  protocol.handle('wareflow', serve);
  const { workArea } = screen.getPrimaryDisplay();
  const size = /^(\d+)x(\d+)$/.exec(process.env.WAREFLOW_SESSION_SIZE ?? '');
  const bounds = size ? { x: workArea.x, y: workArea.y, width: Number(size[1]), height: Number(size[2]), useContentSize: true } : workArea;
  const win = new BrowserWindow({ ...bounds, show: false, focusable: false, skipTaskbar: true, backgroundColor: '#eef0ee', webPreferences: { sandbox: true, contextIsolation: true, backgroundThrottling: false } });
  const errors = [];
  win.webContents.on('console-message', (e) => {
    if (e.level === 'error') errors.push(e.message.slice(0, 300));
  });
  const samples = [];
  let info = null;
  let gone = null;
  const finish = (extra = {}) => {
    writeFileSync(path.join(DIR, 'session.json'), JSON.stringify({ quality: QUALITY, minutes: MINUTES, speed: SPEED, every: EVERY, ...info, ...extra, gone, samples, errors: errors.slice(0, 20) }, null, 2));
    app.quit();
  };
  win.webContents.on('render-process-gone', (_e, d) => {
    gone = d;
    finish({ error: `the page stopped: ${d.reason}` });
  });
  setTimeout(() => finish({ error: 'timed out' }), (MINUTES * 60 + 120) * 1000);
  let seeded = false;
  win.webContents.on('did-finish-load', async () => {
    if (!seeded) {
      seeded = true;
      await win.webContents.executeJavaScript(SEED);
      win.webContents.reload();
      return;
    }
    info = await win.webContents.executeJavaScript(START);
    if (HIDE_HUD) await win.webContents.insertCSS('body * { visibility: hidden !important; } canvas { visibility: visible !important; }');
    if (NO_BLUR) await win.webContents.insertCSS('* { backdrop-filter: none !important; -webkit-backdrop-filter: none !important; }');
    if (info.error) return finish();
    const started = Date.now();
    for (let t = EVERY; t <= MINUTES * 60; t += EVERY) {
      await new Promise((r) => setTimeout(r, started + t * 1000 - Date.now()));
      const page = await win.webContents.executeJavaScript(SAMPLE);
      // working set, and on Windows private bytes too (an integrated GPU's allocations show up there)
      const memory = app.getAppMetrics().map((m) => ({ type: m.type, mb: Math.round(m.memory.workingSetSize / 1024), privateMb: m.memory.privateBytes === undefined ? null : Math.round(m.memory.privateBytes / 1024) }));
      samples.push({ t, fps: page.frames / EVERY, ...page, processes: memory, totalMb: memory.reduce((n, m) => n + m.mb, 0) });
      if (SHOTS && (t === EVERY || t + EVERY > MINUTES * 60)) {
        writeFileSync(path.join(SHOTS, `page-${t}.png`), (await win.webContents.capturePage()).toPNG());
        const id = win.getMediaSourceId();
        const mine = (await desktopCapturer.getSources({ types: ['window'], thumbnailSize: { width: 1920, height: 1080 } })).find((x) => x.id === id);
        if (mine) writeFileSync(path.join(SHOTS, `window-${t}.png`), mine.thumbnail.toPNG());
      }
    }
    finish();
  });
  win.once('ready-to-show', () => win.showInactive());
  void win.loadURL('wareflow://game/index.html');
});
