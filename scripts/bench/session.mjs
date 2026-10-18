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
 */
import { app, BrowserWindow, net, protocol, screen } from 'electron';
import { readFileSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const DIST = path.join(path.dirname(fileURLToPath(import.meta.url)), '..', '..', 'dist');
const DIR = path.resolve(process.env.WAREFLOW_BENCH_DIR ?? '.');
const SAVE = readFileSync(process.env.WAREFLOW_BENCH_SAVE ?? '', 'utf8');
const QUALITY = process.env.WAREFLOW_BENCH_QUALITY ?? 'high';
const MINUTES = Number(process.env.WAREFLOW_SESSION_MINUTES ?? 10);
const SPEED = process.env.WAREFLOW_SESSION_SPEED ?? '4';
const EVERY = Number(process.env.WAREFLOW_SESSION_EVERY ?? 30);

// as desktop/main.mjs
const CSP = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; font-src 'self' data:; media-src 'self' blob:; connect-src 'self'; object-src 'none'; base-uri 'none'";
protocol.registerSchemesAsPrivileged([{ scheme: 'wareflow', privileges: { standard: true, secure: true, supportFetchAPI: true } }]);
app.setPath('userData', DIR);
if (process.platform === 'win32') app.commandLine.appendSwitch('force_high_performance_gpu');
app.commandLine.appendSwitch('enable-unsafe-swiftshader');
app.commandLine.appendSwitch('disable-features', 'CalculateNativeWinOcclusion');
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
  localStorage.setItem('wareflow.settings', JSON.stringify({ graphics: ${JSON.stringify(QUALITY)}, frameCap: 0, showFps: false, dayNight: true, pauseInBackground: false, pauseForDecisions: false, sound: false, dayReport: false }));
  localStorage.setItem('wareflow.profile', JSON.stringify({ name: 'Bench', title: 'Manager', badge: 'blue', createdAt: new Date(0).toISOString() }));
  return true;
})()`;

/** Continue the saved game, set the speed, and count frames from now on (window.__session). */
const START = `(async () => {
  const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
  const until = async (ok, ms) => { for (const end = Date.now() + ms; !ok(); ) { if (Date.now() > end) return false; await sleep(100); } return true; };
  const button = (text) => [...document.querySelectorAll('button')].find((b) => b.textContent.includes(text));
  if (!(await until(() => button('Continue'), 20000))) return { error: 'no Continue button' };
  button('Continue').click();
  if (!(await until(() => !button('Continue') && document.querySelector('canvas'), 10000))) return { error: 'the game did not start' };
  await sleep(2000);
  window.dispatchEvent(new KeyboardEvent('keydown', { key: ${JSON.stringify(SPEED)}, code: 'Digit' + ${JSON.stringify(SPEED)}, bubbles: true }));
  const canvas = document.querySelector('canvas');
  const s = (window.__session = { frames: 0, lost: 0, restored: 0, worst: 0, last: performance.now() });
  canvas.addEventListener('webglcontextlost', () => s.lost++);
  canvas.addEventListener('webglcontextrestored', () => s.restored++);
  const tick = (now) => { s.frames++; s.worst = Math.max(s.worst, now - s.last); s.last = now; requestAnimationFrame(tick); };
  requestAnimationFrame(tick);
  let gl = null;
  try { const c = canvas.getContext('webgl2'); const d = c && c.getExtension('WEBGL_debug_renderer_info'); gl = c ? c.getParameter(d ? d.UNMASKED_RENDERER_WEBGL : c.RENDERER) : null; } catch {}
  return { gl, canvas: [canvas.width, canvas.height], dpr: devicePixelRatio };
})()`;

/** Frames and the worst frame since the last sample, the heap, and the site clock shown in the top bar. */
const SAMPLE = `(() => {
  const s = window.__session;
  const out = { frames: s.frames, worst: s.worst, lost: s.lost, restored: s.restored, heap: performance.memory?.usedJSHeapSize ?? null, heapTotal: performance.memory?.totalJSHeapSize ?? null, clock: document.querySelector('[data-hud="top"]')?.textContent.match(/\\d{2}:\\d{2}/)?.[0] ?? null, nodes: document.getElementsByTagName('*').length };
  s.frames = 0;
  s.worst = 0;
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
    if (info.error) return finish();
    const started = Date.now();
    for (let t = EVERY; t <= MINUTES * 60; t += EVERY) {
      await new Promise((r) => setTimeout(r, started + t * 1000 - Date.now()));
      const page = await win.webContents.executeJavaScript(SAMPLE);
      // working set, and on Windows private bytes too (an integrated GPU's allocations show up there)
      const memory = app.getAppMetrics().map((m) => ({ type: m.type, mb: Math.round(m.memory.workingSetSize / 1024), privateMb: m.memory.privateBytes === undefined ? null : Math.round(m.memory.privateBytes / 1024) }));
      samples.push({ t, fps: page.frames / EVERY, ...page, processes: memory, totalMb: memory.reduce((n, m) => n + m.mb, 0) });
    }
    finish();
  });
  win.once('ready-to-show', () => win.showInactive());
  void win.loadURL('wareflow://game/index.html');
});
