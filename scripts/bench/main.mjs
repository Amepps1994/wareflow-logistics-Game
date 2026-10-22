/**
 * Electron entry for the desktop benchmark (scripts/desktop-bench.mjs): opens
 * the built game from dist/ the way the desktop app does (same scheme, CSP and
 * GPU switches), loads a saved game, plays it at 1x for a warm-up and then
 * counts frames, and writes bench.json to WAREFLOW_BENCH_DIR. Development
 * only; it is not part of the packaged app.
 *
 *   WAREFLOW_BENCH_DIR      folder for this run's profile data and bench.json
 *   WAREFLOW_BENCH_SAVE     the save to load (scripts/bench-save.ts writes one)
 *   WAREFLOW_BENCH_QUALITY  ultra | high | balanced | low
 *   WAREFLOW_BENCH_SECONDS  measured seconds (after WAREFLOW_BENCH_WARMUP)
 *   WAREFLOW_BENCH_SETTINGS more settings as JSON, e.g. {"upscaler":"fsr","renderScale":67}
 *   WAREFLOW_BENCH_LOCAL    other localStorage keys to seed, as JSON (development switches)
 *   WAREFLOW_BENCH_DIST     another build's dist/ folder to time (default: this checkout's)
 *   WAREFLOW_BENCH_CLICK    a CSS selector clicked once the game is on screen, before the warm-up (e.g. the heat
 *                           map's button), so a view or overlay can be timed; several, separated by ||, are clicked in
 *                           turn; bench.json says whether they were all found. A continued game brings its own saved
 *                           settings (the roof's among them) over WAREFLOW_BENCH_SETTINGS, so the roof is opened with
 *                           its button: button[aria-label^="Roof: automatic"]
 */
import { app, BrowserWindow, net, protocol, screen } from 'electron';
import { readFileSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const DIST = process.env.WAREFLOW_BENCH_DIST ? path.resolve(process.env.WAREFLOW_BENCH_DIST) : path.join(path.dirname(fileURLToPath(import.meta.url)), '..', '..', 'dist');
const CLICK = process.env.WAREFLOW_BENCH_CLICK ?? '';
const DIR = path.resolve(process.env.WAREFLOW_BENCH_DIR ?? '.');
const SAVE = readFileSync(process.env.WAREFLOW_BENCH_SAVE ?? '', 'utf8');
const QUALITY = process.env.WAREFLOW_BENCH_QUALITY ?? 'high';
const SECONDS = Number(process.env.WAREFLOW_BENCH_SECONDS ?? 15);
const WARMUP = Number(process.env.WAREFLOW_BENCH_WARMUP ?? 8);
const SETTINGS = { graphics: QUALITY, frameCap: 0, showFps: false, dayNight: true, pauseInBackground: false, pauseForDecisions: false, sound: false, dayReport: false, ...JSON.parse(process.env.WAREFLOW_BENCH_SETTINGS || '{}') };

// as desktop/main.mjs
const CSP = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; font-src 'self' data:; media-src 'self' blob:; connect-src 'self'; object-src 'none'; base-uri 'none'";

protocol.registerSchemesAsPrivileged([{ scheme: 'wareflow', privileges: { standard: true, secure: true, supportFetchAPI: true } }]);
app.setPath('userData', DIR);
// as desktop/main.mjs
if (process.platform === 'win32') app.commandLine.appendSwitch('force_high_performance_gpu');
app.commandLine.appendSwitch('enable-unsafe-swiftshader');
// keep drawing at full rate while other windows cover it, so the benchmark can run behind them
app.commandLine.appendSwitch('disable-features', 'CalculateNativeWinOcclusion');

async function serve(request) {
  const { pathname } = new URL(request.url);
  const file = path.join(DIST, decodeURIComponent(pathname).replace(/^\/+/, '') || 'index.html');
  const res = await net.fetch(pathToFileURL(file).toString());
  if (!file.endsWith('.html')) return res;
  const headers = new Headers(res.headers);
  headers.set('Content-Security-Policy', CSP);
  return new Response(res.body, { status: res.status, headers });
}

/** First load: put the save and the settings in place, then reload so the game starts with them. */
const SEED = `(() => {
  localStorage.clear();
  localStorage.setItem('wareflow.save', ${JSON.stringify(SAVE)});
  localStorage.setItem('wareflow.settings', ${JSON.stringify(JSON.stringify(SETTINGS))});
  localStorage.setItem('wareflow.profile', JSON.stringify({ name: 'Bench', title: 'Manager', badge: 'blue', createdAt: new Date(0).toISOString() }));
  for (const [k, v] of Object.entries(${process.env.WAREFLOW_BENCH_LOCAL || '{}'})) localStorage.setItem(k, v);
  return true;
})()`;

/**
 * WAREFLOW_BENCH_PROBE=1: what each frame did, for a frame-time investigation (post-v1.16 M1), in its own runs (the
 * wrappers cost a little): the time the page's animation-frame callbacks took (the game's frame: simulation, layers,
 * the draw's WebGL calls), WebGL calls by kind with the bytes sent to buffers and textures, shaders compiled and
 * programs linked, and DOM mutations. Kept per frame, by the frame's timestamp, so a late frame can be lined up with
 * what it (or the frame before it) sent. The game's own phase marks are added when it keeps them (window.__wfProbe,
 * seeded with --local={"wareflow.dev.probe":"1"}).
 */
const PROBE = process.env.WAREFLOW_BENCH_PROBE === '1';
const PROBE_SETUP = `{
  const probe = (window.__benchProbe = { frames: [], cur: null, sizes: {} });
  const blank = (t) => ({ t, js: 0, cb: 0, sub: 0, subBytes: 0, data: 0, dataBytes: 0, tex: 0, texBytes: 0, compile: 0, link: 0, draws: 0, mut: 0, sync: 0 });
  const at = (t) => {
    if (!probe.cur || probe.cur.t !== t) {
      probe.cur = blank(t);
      probe.frames.push(probe.cur);
    }
    return probe.cur;
  };
  const raf = window.requestAnimationFrame.bind(window);
  window.requestAnimationFrame = (cb) => raf((t) => {
    if (cb.__bench) return cb(t);
    const f = at(t);
    const s = performance.now();
    try { return cb(t); } finally { f.js += performance.now() - s; f.cb++; }
  });
  const bytes = (src) => (src && typeof src === 'object' ? (src.byteLength ?? ((src.width ?? 0) * (src.height ?? 0) * 4)) : 0);
  const P = WebGL2RenderingContext.prototype;
  const wrap = (name, f) => { const o = P[name]; if (!o) return; P[name] = function (...a) { if (probe.cur) f(probe.cur, a); return o.apply(this, a); }; };
  wrap('bufferSubData', (f, a) => {
    const n = a.length >= 5 && a[4] ? a[4] * (a[2].BYTES_PER_ELEMENT ?? 1) : bytes(a[2]);
    f.sub++;
    f.subBytes += n;
    probe.sizes[n] = (probe.sizes[n] ?? 0) + 1;
  });
  wrap('bufferData', (f, a) => { f.data++; f.dataBytes += typeof a[1] === 'number' ? a[1] : bytes(a[1]); });
  for (const n of ['texImage2D', 'texSubImage2D', 'texImage3D', 'texSubImage3D', 'texStorage2D', 'compressedTexImage2D']) wrap(n, (f, a) => { f.tex++; f.texBytes += bytes(a.find((x) => x && typeof x === 'object')); });
  wrap('compileShader', (f) => { f.compile++; });
  wrap('linkProgram', (f) => { f.link++; });
  for (const n of ['drawElements', 'drawElementsInstanced', 'drawArrays', 'drawArraysInstanced', 'drawRangeElements']) wrap(n, (f) => { f.draws++; });
  for (const n of ['readPixels', 'finish', 'clientWaitSync', 'getBufferSubData']) wrap(n, (f) => { f.sync++; });
  new MutationObserver((list) => { if (probe.cur) probe.cur.mut += list.length; }).observe(document.body, { subtree: true, childList: true, characterData: true, attributes: true });
}`;

const MEASURE = `(async () => {
  const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
  const until = async (ok, ms) => { for (const end = Date.now() + ms; !ok(); ) { if (Date.now() > end) return false; await sleep(100); } return true; };
  const button = (text) => [...document.querySelectorAll('button')].find((b) => b.textContent.includes(text));
  if (!(await until(() => button('Continue'), 20000))) return { error: 'no Continue button' };
  button('Continue').click();
  if (!(await until(() => !button('Continue') && document.querySelector('canvas'), 10000))) return { error: 'the game did not start' };
  const canvas = document.querySelector('canvas');
  let clicked = null;
  // several selectors separated by || are clicked in turn (e.g. the roof button, then the heat map's)
  for (const sel of ${JSON.stringify(CLICK)}.split('||').filter(Boolean)) {
    await sleep(1000);
    const el = document.querySelector(sel);
    clicked = (clicked ?? true) && !!el;
    el?.click();
  }
  // a development probe run in the page before the warm-up (WAREFLOW_BENCH_EVAL), e.g. to hide a part of the scene
  ${process.env.WAREFLOW_BENCH_EVAL ? process.env.WAREFLOW_BENCH_EVAL : ''}
  ${PROBE ? PROBE_SETUP : ''}
  await sleep(${WARMUP * 1000});
  if (window.__benchProbe) {
    window.__benchProbe.frames.length = 0;
    window.__benchProbe.sizes = {};
  }
  const times = [];
  const heap = [];
  let last = performance.now();
  const end = last + ${SECONDS * 1000};
  await new Promise((done) => {
    const tick = (now) => {
      times.push(now - last);
      if (${process.env.WAREFLOW_BENCH_TIMES ? 'true' : 'false'}) heap.push(performance.memory ? Math.round(performance.memory.usedJSHeapSize / 1024) : 0);
      last = now;
      if (now < end) requestAnimationFrame(tick); else done();
    };
    tick.__bench = true;
    requestAnimationFrame(tick);
  });
  const sorted = [...times].sort((a, b) => a - b);
  const pct = (p) => sorted[Math.min(sorted.length - 1, Math.floor(sorted.length * p))];
  const total = times.reduce((a, b) => a + b, 0);
  let gl = null;
  try { const c = canvas.getContext('webgl2'); const d = c && c.getExtension('WEBGL_debug_renderer_info'); gl = c ? c.getParameter(d ? d.UNMASKED_RENDERER_WEBGL : c.RENDERER) : null; } catch {}
  const wf = window.__wfBench ? window.__wfBench() : null;
  // the share of frames that took more than one and a half times the median (a missed frame shows as about twice)
  const slow = times.filter((t) => t > pct(0.5) * 1.5).length / times.length;
  return { frames: times.length, fps: (times.length * 1000) / total, p50: pct(0.5), p95: pct(0.95), p99: pct(0.99), worst: sorted.at(-1), slow, times: ${process.env.WAREFLOW_BENCH_TIMES ? 'times.map((t) => Math.round(t * 100) / 100)' : 'undefined'}, heap: ${process.env.WAREFLOW_BENCH_TIMES ? 'heap' : 'undefined'}, canvas: [canvas.width, canvas.height], dpr: devicePixelRatio, gl, renderer: wf, clicked, probe: window.__benchProbe ? window.__benchProbe.frames.map(({ t, ...f }) => ({ t: Math.round(t * 100) / 100, ...f, js: Math.round(f.js * 100) / 100 })) : undefined, phases: window.__wfProbe ? window.__wfProbe.take() : undefined, uploadSizes: window.__benchProbe ? window.__benchProbe.sizes : undefined };
})()`;

app.whenReady().then(() => {
  protocol.handle('wareflow', serve);
  const { workArea } = screen.getPrimaryDisplay();
  const win = new BrowserWindow({ ...workArea, show: false, focusable: false, skipTaskbar: true, backgroundColor: '#eef0ee', webPreferences: { sandbox: true, contextIsolation: true, backgroundThrottling: false } });
  const errors = [];
  win.webContents.on('console-message', (e) => {
    if (e.level === 'error' || e.level === 'warning') errors.push(`${e.level}: ${e.message}`.slice(0, 400));
  });
  let seeded = false;
  const finish = (result) => {
    writeFileSync(path.join(DIR, 'bench.json'), JSON.stringify({ quality: QUALITY, ...result, errors: errors.slice(0, 20), gpu: app.getGPUFeatureStatus() }, null, 2));
    app.quit();
  };
  setTimeout(() => finish({ error: 'timed out' }), (WARMUP + SECONDS + 60) * 1000);
  win.webContents.on('did-finish-load', () => {
    if (!seeded) {
      seeded = true;
      void win.webContents.executeJavaScript(SEED).then(() => win.webContents.reload());
      return;
    }
    win.webContents.executeJavaScript(MEASURE).then(
      async (result) => {
        // what the view looked like at the end, to compare renderers and settings by eye
        if (!result.error) writeFileSync(path.join(DIR, 'shot.png'), (await win.webContents.capturePage()).toPNG());
        finish(result);
      },
      (err) => finish({ error: String(err) }),
    );
  });
  // the size of a maximized window, shown without taking focus from the player's other windows
  win.once('ready-to-show', () => win.showInactive());
  void win.loadURL('wareflow://game/index.html');
});
