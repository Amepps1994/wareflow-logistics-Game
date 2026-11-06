/**
 * Electron entry for the world screenshots (scripts/world-shots.mjs): opens the development build in a
 * 1920×1080 window on the fast GPU with a fresh profile, loads the saved game, pauses it, and for each shot
 * sets the camera, the hour, the weather and the roof through the development handle (window.__wf), waits for
 * the world to settle and saves a screenshot. Without the HUD the panels are display: none, so the camera
 * frames the whole window (useHudLayout measures no insets). Development only; never touches %APPDATA%\WareFlow.
 *
 *   SHOTS_URL      the development server
 *   SHOTS_SAVE     the saved game to load
 *   SHOTS_OUT      folder for <name>.png
 *   SHOTS_LIST     a JSON file: [{ name, x, z, zoom, yaw, hour, weather, cutaway, run?, prep? }]
 *                  (run: seconds played before the shot; prep: JavaScript run in the page first, `wf` in scope)
 *   SHOTS_QUALITY  ultra | high | balanced | low
 *   SHOTS_HUD      non-empty keeps the HUD
 *   SHOTS_PROFILE  the profile folder
 *   SHOTS_SIZE     the window's size in CSS pixels (1920x1080)
 *   SHOTS_CLIP     seconds: record each shot as frames of the game running at 1x instead of one picture
 *   SHOTS_EVERY    ms between those frames (500)
 *   SHOTS_HITCH    a number: time that many Operations presses (the frames after each, the WebGL programs) instead
 *                  of taking the shots, and write hitch.json
 *   SHOTS_TOGGLES  a number: before the shots, press the Operations view that many times (on and off), a few frames
 *                  apart, and print what the renderer holds before and after (WebGL geometries, textures, programs,
 *                  draw calls, the JS heap): a leak check for the view
 */
import { app, BrowserWindow, nativeImage } from 'electron';
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import path from 'node:path';

const URL_ = process.env.SHOTS_URL ?? 'http://localhost:5199/';
const SAVE = readFileSync(process.env.SHOTS_SAVE ?? '', 'utf8');
const OUT = path.resolve(process.env.SHOTS_OUT ?? '.');
const LIST = JSON.parse(readFileSync(process.env.SHOTS_LIST ?? '', 'utf8'));
const QUALITY = process.env.SHOTS_QUALITY ?? 'high';
const HUD = !!process.env.SHOTS_HUD;
const [WIN_W, WIN_H] = (process.env.SHOTS_SIZE ?? '1920x1080').split('x').map(Number);
const CLIP = Number(process.env.SHOTS_CLIP ?? 0);
const EVERY = Number(process.env.SHOTS_EVERY ?? 500);
const HITCH = Number(process.env.SHOTS_HITCH ?? 0);
/** Other localStorage keys to seed (development switches), as JSON. */
const LOCAL = process.env.SHOTS_LOCAL || '{}';
/** A matched A/B: page code run before each shot (A) and before its second picture (B), the same paused moment. */
const AB = process.env.SHOTS_AB ? JSON.parse(process.env.SHOTS_AB) : null;

/**
 * In the page: from the default view, the game running at 1x, press the Operations view `n` times, 1.6 s apart, and
 * for each press the frames drawn in the 1.2 s after it and what WebGL holds before and after.
 */
const HITCH_PROBE = (n) => `(async () => {
  const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
  const wf = window.__wf;
  const gl = wf.renderer.renderer;
  const held = () => ({ programs: gl.info.programs?.length ?? 0, textures: gl.info.memory.textures, geometries: gl.info.memory.geometries });
  // which programs and textures a press brings in for the first time (what the first press waits for)
  const programKeys = () => new Set((gl.info.programs ?? []).map((p) => String(p.cacheKey)));
  const sceneOf = () => { let o = wf.renderer.warehouse?.group; while (o?.parent) o = o.parent; return o; };
  const pending = () => { const out = new Map(); sceneOf()?.traverse((o) => { for (const m of [].concat(o.material ?? [])) for (const k of ['map', 'alphaMap', 'emissiveMap']) { const t = m[k]; if (t && !gl.properties.get(t).__webglTexture) out.set(t.uuid, (t.name || t.source?.data?.width + 'x' + t.source?.data?.height) + ' on ' + (o.name || o.parent?.name || o.type)); } }); return out; };
  wf.game.getState().setSpeed(1);
  const frames = [];
  let last = performance.now();
  let run = true;
  const tick = (t) => { frames.push(t - last); last = t; if (run) requestAnimationFrame(tick); };
  requestAnimationFrame(tick);
  await sleep(2500);
  const out = [];
  for (let i = 0; i < ${n}; i++) {
    const before = held();
    const keys0 = programKeys();
    const tex0 = pending();
    frames.length = 0;
    const t0 = performance.now();
    wf.ui.getState().requestCamera({ kind: 'operations' });
    await sleep(1200);
    const f = frames.slice().sort((a, b) => a - b);
    const tex1 = pending();
    const newPrograms = [...programKeys()].filter((k) => !keys0.has(k));
    const uploaded = [...tex0].filter(([id]) => !tex1.has(id)).map(([, what]) => what);
    out.push({ press: i + 1, on: wf.ui.getState().operations, newPrograms, uploaded, frames: f.length, maxMs: Math.round(f[f.length - 1] * 10) / 10, p95Ms: Math.round(f[Math.floor(f.length * 0.95)] * 10) / 10, medianMs: Math.round(f[Math.floor(f.length / 2)] * 10) / 10, before, after: held(), at: Math.round(t0) });
    await sleep(400);
  }
  run = false;
  wf.game.getState().setSpeed(0);
  return JSON.stringify(out);
})()`;
const SETTINGS = { graphics: QUALITY, labels: HUD ? 'smart' : 'off', frameCap: 0, showFps: false, dayNight: true, weather: true, pauseInBackground: false, pauseForDecisions: false, sound: false, dayReport: false, reducedMotion: false };

app.setPath('userData', process.env.SHOTS_PROFILE ?? path.join(OUT, '.profile'));
if (process.platform === 'win32') app.commandLine.appendSwitch('force_high_performance_gpu');
app.commandLine.appendSwitch('disable-features', 'CalculateNativeWinOcclusion');

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

const SEED = `(() => {
  localStorage.clear();
  localStorage.setItem('wareflow.save', ${JSON.stringify(SAVE)});
  localStorage.setItem('wareflow.settings', ${JSON.stringify(JSON.stringify(SETTINGS))});
  localStorage.setItem('wareflow.profile', JSON.stringify({ name: 'Shots', title: 'Manager', badge: 'blue', createdAt: new Date(0).toISOString() }));
  for (const [k, v] of Object.entries(${LOCAL})) localStorage.setItem(k, v);
  return true;
})()`;

const START = `(async () => {
  const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
  const until = async (ok, ms) => { for (const end = Date.now() + ms; !ok(); ) { if (Date.now() > end) return false; await sleep(100); } return true; };
  const button = (text) => [...document.querySelectorAll('button')].find((b) => b.textContent.includes(text));
  if (!(await until(() => button('Continue'), 30000))) return 'no Continue button';
  button('Continue').click();
  if (!(await until(() => window.__wf && window.__wf.game.getState().started, 20000))) return 'the game did not start';
  window.__wf.game.getState().setSpeed(0);
  ${HUD ? '' : `const st = document.createElement('style'); st.textContent = '[data-hud] { display: none !important; } body * { visibility: hidden !important; } canvas.wf-canvas { visibility: visible !important; }'; document.head.appendChild(st);`}
  // the first frames compile the scene's shaders and upload its meshes, which can hold the picture for a few seconds
  // on a loaded PC: the first shot waits for frames to come again (a camera pose to settle takes ~2.6 s after that)
  let frames = 0;
  const count = () => { frames++; if (frames < 30) requestAnimationFrame(count); };
  requestAnimationFrame(count);
  await until(() => frames >= 30, 15000);
  await sleep(1500);
  return 'ok';
})()`;

/** Resolves once the page has drawn 20 more frames (at most 15 s). */
const FRAMES = `new Promise((done) => { let n = 0; const t = setTimeout(done, 15000); const tick = () => { if (++n >= 20) { clearTimeout(t); done(true); } else requestAnimationFrame(tick); }; requestAnimationFrame(tick); })`;

const POSE = (s) => `(() => {
  const wf = window.__wf;
  const r = wf.renderer;
  wf.ui.getState().select(null);
  wf.ui.getState().updateSettings({ cutaway: ${JSON.stringify(s.cutaway)} });
  r.debugHour = ${s.hour};
  r.debugWeather = ${JSON.stringify(s.weather)};
  const rain = ${s.weather === 'rain' ? 1 : 0};
  r.look = { overcast: 0, rain, fog: 0, snow: 0, heat: 0 };
  r.wet = rain;
  r.lying = 0;
  const rig = r.rig;
  rig.follow = null;
  // a shot starts outside the Operations view (a shot's prep may turn it on from this pose)
  r.ops?.end();
  rig.target.set(${s.x}, 0, ${s.z});
  rig.desired.set(${s.x}, 0, ${s.z});
  rig.zoom = rig.desiredZoom = ${s.zoom};
  rig.yaw = rig.desiredYaw = ${s.yaw};
  rig.apply();
  ${s.prep ?? ''}
  return true;
})()`;

app.whenReady().then(async () => {
  const win = new BrowserWindow({ width: WIN_W, height: WIN_H, useContentSize: true, show: false, focusable: false, skipTaskbar: true, backgroundColor: '#ffffff', webPreferences: { contextIsolation: true, backgroundThrottling: false } });
  const errors = [];
  win.webContents.on('console-message', (e) => {
    if (e.level === 'error') errors.push(String(e.message).slice(0, 300));
  });
  win.once('ready-to-show', () => win.showInactive());
  try {
    await win.loadURL(URL_);
    await win.webContents.executeJavaScript(SEED, true);
    await win.loadURL(URL_);
    const started = await win.webContents.executeJavaScript(START, true);
    if (started !== 'ok') throw new Error(started);
    const gl = await win.webContents.executeJavaScript(`(() => { const c = document.querySelector('canvas'); const g = c.getContext('webgl2'); const d = g.getExtension('WEBGL_debug_renderer_info'); return g.getParameter(d ? d.UNMASKED_RENDERER_WEBGL : g.RENDERER) + ' · ' + c.width + 'x' + c.height; })()`, true);
    console.log(`drawing with ${gl}, ${QUALITY}`);
    const toggles = Number(process.env.SHOTS_TOGGLES ?? 0);
    if (toggles > 0) {
      const info = `(() => { const r = window.__wf.renderer.renderer; const m = r.info.memory; return JSON.stringify({ geometries: m.geometries, textures: m.textures, programs: r.info.programs?.length ?? 0, calls: r.info.render.calls, heapMB: Math.round((performance.memory?.usedJSHeapSize ?? 0) / 1048576) }); })()`;
      await win.webContents.executeJavaScript(POSE({ x: -21, z: -8, zoom: 1.12, yaw: Math.PI / 4, hour: 11, weather: 'clear', cutaway: 'auto' }), true);
      await sleep(2500);
      console.log(`before ${toggles} presses: ${await win.webContents.executeJavaScript(info, true)}`);
      for (let i = 0; i < toggles; i++) {
        await win.webContents.executeJavaScript(`window.__wf.ui.getState().requestCamera({ kind: 'operations' })`, true);
        await sleep(i % 2 ? 250 : 400);
      }
      await sleep(2500);
      const on = await win.webContents.executeJavaScript(`window.__wf.ui.getState().operations`, true);
      console.log(`after ${toggles} presses (Operations view ${on ? 'on' : 'off'}): ${await win.webContents.executeJavaScript(info, true)}`);
    }
    if (HITCH > 0) {
      await win.webContents.executeJavaScript(POSE({ x: -21, z: -8, zoom: 1.12, yaw: Math.PI / 4, hour: 11, weather: 'clear', cutaway: 'auto' }), true);
      const res = await win.webContents.executeJavaScript(HITCH_PROBE(HITCH), true);
      writeFileSync(path.join(OUT, 'hitch.json'), res);
      console.log(`hitch: ${res}`);
    }
    for (const s of HITCH > 0 ? [] : LIST) {
      await win.webContents.executeJavaScript(POSE(s), true);
      // what comes into view is uploaded on its first frames (a stall on a loaded PC): wait for frames to come again,
      // then the roof, the doors and the weather ease in over a second or two
      await win.webContents.executeJavaScript(FRAMES, true);
      await sleep(s.weather === 'clear' ? 2600 : 4000);
      if (s.run) {
        // let the game play a few seconds so vehicles are caught mid-move, then hold it for the shot
        await win.webContents.executeJavaScript(`window.__wf.game.getState().setSpeed(2)`, true);
        await sleep(s.run * 1000);
        await win.webContents.executeJavaScript(`window.__wf.game.getState().setSpeed(0)`, true);
        await sleep(300);
      }
      if (CLIP > 0) {
        // the game running at 1x, a frame every EVERY ms: what moves, and in what order
        const dir = path.join(OUT, `${s.name}-frames`);
        mkdirSync(dir, { recursive: true });
        await win.webContents.executeJavaScript(`window.__wf.game.getState().setSpeed(1)`, true);
        const t0 = Date.now();
        for (let k = 0; Date.now() - t0 < CLIP * 1000; k++) {
          const next = t0 + k * EVERY;
          if (next > Date.now()) await sleep(next - Date.now());
          const img = await win.webContents.capturePage();
          writeFileSync(path.join(dir, `${String(k).padStart(4, '0')}.png`), img.toPNG());
        }
        await win.webContents.executeJavaScript(`window.__wf.game.getState().setSpeed(0)`, true);
        console.log(`${s.name}-frames/ (${CLIP}s every ${EVERY}ms)`);
        continue;
      }
      if (AB) {
        await win.webContents.executeJavaScript(AB.a, true);
        await sleep(400);
      }
      const img = await win.webContents.capturePage();
      writeFileSync(path.join(OUT, `${s.name}.png`), img.toPNG());
      console.log(`${s.name}.png`);
      if (AB) {
        await win.webContents.executeJavaScript(AB.b, true);
        await sleep(400);
        writeFileSync(path.join(OUT, `${s.name}-b.png`), (await win.webContents.capturePage()).toPNG());
        console.log(`${s.name}-b.png`);
      }
      if (s.motion) {
        // what moves: two frames a moment apart with the game running at 1x, and the pixels that changed between them
        // in white (the moving loads, and the rollers turning under them where they turn)
        await win.webContents.executeJavaScript(`window.__wf.game.getState().setSpeed(1)`, true);
        await sleep(400);
        const a = await win.webContents.capturePage();
        await sleep(s.motion * 1000);
        const b = await win.webContents.capturePage();
        await win.webContents.executeJavaScript(`window.__wf.game.getState().setSpeed(0)`, true);
        const pa = a.toBitmap();
        const pb = b.toBitmap();
        const { width, height } = a.getSize();
        const diff = Buffer.alloc(pa.length);
        let changed = 0;
        for (let i = 0; i < pa.length; i += 4) {
          const d = Math.abs(pa[i] - pb[i]) + Math.abs(pa[i + 1] - pb[i + 1]) + Math.abs(pa[i + 2] - pb[i + 2]);
          const on = d > 24 ? 255 : 0;
          if (on) changed++;
          diff[i] = diff[i + 1] = diff[i + 2] = on;
          diff[i + 3] = 255;
        }
        writeFileSync(path.join(OUT, `${s.name}-motion.png`), nativeImage.createFromBitmap(diff, { width, height }).toPNG());
        console.log(`${s.name}-motion.png: ${changed} pixels changed in ${s.motion}s`);
      }
    }
  } catch (err) {
    console.log(`failed: ${err}`);
    process.exitCode = 1;
  }
  if (errors.length) console.log(`console errors:\n  ${[...new Set(errors)].slice(0, 10).join('\n  ')}`);
  app.quit();
});
