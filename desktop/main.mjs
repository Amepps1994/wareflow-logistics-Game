/**
 * Desktop shell (Electron main process): runs the built game from `dist/` in a
 * window of its own, so it installs and launches like any Windows game with
 * no browser or Node.js needed. The page is the same build the browser gets.
 *
 * The game is served from `wareflow://game/` rather than `file://`, which
 * gives it a fixed origin (saves in localStorage persist between launches)
 * and lets it fetch its sound samples. Links to other sites open in the
 * default browser; the game window never navigates away from the game.
 *
 * The window comes back where it was left (size, position, maximized or
 * fullscreen) along with the interface size, which Ctrl+= / Ctrl+- / Ctrl+0
 * change like a browser's zoom. A small preload bridge (preload.cjs) lets the
 * game's Settings and menus do the same, and quit. Exported saves go through
 * a Save dialog that starts in Documents. Once per launch the installed app
 * asks GitHub for the latest release, so the title screen can say when a
 * newer version is out (it never downloads or installs anything itself).
 *
 * WAREFLOW_SMOKE_TEST=<folder> runs a self-check instead of a normal session:
 * it keeps its data in that folder, writes `result.json` there once the game
 * is up, and quits (see scripts/desktop-smoke.mjs).
 */
import { app, BrowserWindow, ipcMain, Menu, net, protocol, screen, shell } from 'electron';
import { readFileSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const DIST = path.join(HERE, '..', 'dist');
const SCHEME = 'wareflow';
const ORIGIN = `${SCHEME}://game`;
const APP_ID = 'io.github.amepps1994.wareflow';
const SMOKE_DIR = process.env.WAREFLOW_SMOKE_TEST;
/** Interface sizes (page zoom), the same list as ZOOM_STEPS in src/game/desktop.ts. */
const ZOOM_STEPS = [0.8, 0.9, 1, 1.1, 1.25];
/** Where releases are published (.github/workflows/windows.yml makes one for every v* tag). */
const RELEASES_API = 'https://api.github.com/repos/Amepps1994/wareflow-logistics-Game/releases/latest';
// run from source, WAREFLOW_UPDATE_FEED=<url> stands in for GitHub so the notice can be tried out
const UPDATE_FEED = app.isPackaged ? null : process.env.WAREFLOW_UPDATE_FEED || null;

// Only the game's own files; inline styles for React's style props, data: for small inlined assets.
const CSP = [
  "default-src 'self'",
  "script-src 'self'",
  "style-src 'self' 'unsafe-inline'",
  "img-src 'self' data: blob:",
  "font-src 'self' data:",
  "media-src 'self' blob:",
  "connect-src 'self'",
  "object-src 'none'",
  "base-uri 'none'",
].join('; ');

protocol.registerSchemesAsPrivileged([
  { scheme: SCHEME, privileges: { standard: true, secure: true, supportFetchAPI: true } },
]);

if (SMOKE_DIR) app.setPath('userData', path.resolve(SMOKE_DIR));

// on laptops with two GPUs, draw with the fast one rather than the power-saving one
if (process.platform === 'win32') app.commandLine.appendSwitch('force_high_performance_gpu');

/** File under dist/ for a game URL, or null if it points anywhere else. */
function gameFile(url) {
  const { host, pathname } = new URL(url);
  if (host !== 'game') return null;
  const file = path.resolve(DIST, decodeURIComponent(pathname).replace(/^\/+/, '') || 'index.html');
  const rel = path.relative(DIST, file);
  return rel && !rel.startsWith('..') && !path.isAbsolute(rel) ? file : null;
}

async function serve(request) {
  let file = null;
  try {
    file = gameFile(request.url);
  } catch {
    /* malformed URL */
  }
  if (!file) return new Response('Not found', { status: 404 });
  try {
    const res = await net.fetch(pathToFileURL(file).toString());
    if (!file.endsWith('.html')) return res;
    const headers = new Headers(res.headers);
    headers.set('Content-Type', 'text/html; charset=utf-8');
    headers.set('Content-Security-Policy', CSP);
    return new Response(res.body, { status: res.status, headers });
  } catch {
    return new Response('Not found', { status: 404 });
  }
}

function openExternal(url) {
  if (/^https?:\/\//i.test(url)) void shell.openExternal(url);
}

const stateFile = () => path.join(app.getPath('userData'), 'window-state.json');

/** Where the window was left last time, if that still fits on a connected display. */
function loadWindowState() {
  let saved;
  try {
    saved = JSON.parse(readFileSync(stateFile(), 'utf8'));
  } catch {
    return null;
  }
  const b = saved?.bounds;
  const valid = b && [b.x, b.y, b.width, b.height].every(Number.isFinite) && b.width >= 400 && b.height >= 300;
  // the title bar has to land on a screen, or the window could open where nobody can reach it
  const onScreen =
    valid &&
    screen.getAllDisplays().some(({ workArea: a }) => b.x + b.width - 120 > a.x && b.x + 120 < a.x + a.width && b.y >= a.y - 8 && b.y + 40 <= a.y + a.height);
  return {
    bounds: onScreen ? b : null,
    maximized: saved.maximized !== false,
    fullscreen: saved.fullscreen === true,
    zoom: clampZoom(saved.zoom),
  };
}

function saveWindowState(win, bounds) {
  try {
    const state = { bounds, maximized: win.isMaximized(), fullscreen: win.isFullScreen(), zoom: win.webContents.getZoomFactor() };
    writeFileSync(stateFile(), JSON.stringify(state));
  } catch {
    /* not worth failing a quit over */
  }
}

function clampZoom(z) {
  return Number.isFinite(z) ? Math.min(ZOOM_STEPS.at(-1), Math.max(ZOOM_STEPS[0], z)) : 1;
}

/** The next interface size up (dir 1) or down (-1) from the current one. */
function stepZoom(current, dir) {
  const i = ZOOM_STEPS.findIndex((z) => z >= current - 0.001);
  const at = i < 0 ? ZOOM_STEPS.length - 1 : i;
  const exact = Math.abs(ZOOM_STEPS[at] - current) < 0.001;
  const next = dir > 0 ? (exact ? at + 1 : at) : at - 1;
  return ZOOM_STEPS[Math.min(ZOOM_STEPS.length - 1, Math.max(0, next))];
}

/** "v1.10.2" → [1, 10, 2]; null for anything else (pre-releases included). */
function parseVersion(v) {
  const m = /^v?(\d+)\.(\d+)\.(\d+)$/.exec(String(v ?? '').trim());
  return m ? m.slice(1).map(Number) : null;
}

const isNewer = (a, b) => a[0] - b[0] || a[1] - b[1] || a[2] - b[2];

let updateCheck = null;

/** The latest release if it is newer than this copy; null when up to date, offline, or on any error. Asked once per launch. */
function checkForUpdate() {
  const feed = UPDATE_FEED ?? (app.isPackaged && !SMOKE_DIR ? RELEASES_API : null);
  if (!feed) return Promise.resolve(null);
  updateCheck ??= (async () => {
    try {
      const res = await net.fetch(feed, {
        headers: { Accept: 'application/vnd.github+json', 'User-Agent': `WareFlow/${app.getVersion()}` },
        signal: AbortSignal.timeout(10_000),
      });
      if (!res.ok) return null;
      const release = await res.json();
      const latest = parseVersion(release?.tag_name);
      const current = parseVersion(app.getVersion());
      const url = typeof release?.html_url === 'string' && release.html_url.startsWith('https://github.com/') ? release.html_url : null;
      return latest && current && url && isNewer(latest, current) > 0 ? { version: latest.join('.'), url } : null;
    } catch {
      return null;
    }
  })();
  return updateCheck;
}

const windowState = (win) => ({ fullscreen: win.isFullScreen(), zoom: win.webContents.getZoomFactor() });
const tellPage = (win) => win.webContents.send('wareflow:state', windowState(win));

function setZoom(win, factor) {
  win.webContents.setZoomFactor(clampZoom(factor));
  tellPage(win);
}

function createWindow() {
  const saved = SMOKE_DIR ? null : loadWindowState();
  const win = new BrowserWindow({
    ...(saved?.bounds ?? { width: 1600, height: 900 }),
    minWidth: 1024,
    minHeight: 600,
    show: false,
    title: 'WareFlow: Logistics Command',
    backgroundColor: '#e9eef8', // --world-bg, so the window never flashes white
    icon: path.join(HERE, 'icon.png'),
    webPreferences: {
      preload: path.join(HERE, 'preload.cjs'),
      contextIsolation: true,
      nodeIntegration: false,
      sandbox: true,
      spellcheck: false,
      devTools: !app.isPackaged,
      zoomFactor: saved?.zoom ?? 1,
    },
  });

  win.once('ready-to-show', () => {
    // first launch: maximized; after that, as it was left
    if (!saved || saved.maximized) win.maximize();
    if (saved?.fullscreen) win.setFullScreen(true);
    win.show();
  });
  // the size and place it has when neither maximized nor fullscreen, to come back to
  let normalBounds = win.getBounds();
  const remember = () => {
    if (!win.isMaximized() && !win.isFullScreen() && !win.isMinimized()) normalBounds = win.getBounds();
  };
  win.on('resize', remember);
  win.on('move', remember);
  win.on('close', () => {
    if (!SMOKE_DIR) saveWindowState(win, normalBounds);
  });
  win.on('enter-full-screen', () => tellPage(win));
  win.on('leave-full-screen', () => tellPage(win));

  // F11 or Alt+Enter: fullscreen. Ctrl+= / Ctrl+- / Ctrl+0: interface size. F12: developer tools when run from source.
  win.webContents.on('before-input-event', (event, input) => {
    if (input.type !== 'keyDown') return;
    const zoomKey = input.control && !input.alt && !input.meta;
    if (input.key === 'F11' || (input.alt && input.key === 'Enter')) {
      event.preventDefault();
      win.setFullScreen(!win.isFullScreen());
    } else if (zoomKey && (input.key === '=' || input.key === '+' || input.code === 'NumpadAdd')) {
      event.preventDefault();
      setZoom(win, stepZoom(win.webContents.getZoomFactor(), 1));
    } else if (zoomKey && (input.key === '-' || input.key === '_' || input.code === 'NumpadSubtract')) {
      event.preventDefault();
      setZoom(win, stepZoom(win.webContents.getZoomFactor(), -1));
    } else if (zoomKey && (input.key === '0' || input.code === 'Numpad0')) {
      event.preventDefault();
      setZoom(win, 1);
    } else if (input.key === 'F12' && !app.isPackaged) {
      event.preventDefault();
      win.webContents.toggleDevTools();
    }
  });

  win.webContents.setWindowOpenHandler(({ url }) => {
    openExternal(url);
    return { action: 'deny' };
  });
  // an exported save: a Save dialog that starts in Documents, for a .json file
  win.webContents.session.on('will-download', (_event, item) => {
    item.setSaveDialogOptions({
      title: 'Export saved game',
      defaultPath: path.join(app.getPath('documents'), item.getFilename()),
      filters: [{ name: 'WareFlow save', extensions: ['json'] }],
    });
  });
  win.webContents.on('will-navigate', (event) => {
    if (event.url.startsWith(`${ORIGIN}/`)) return;
    event.preventDefault();
    openExternal(event.url);
  });

  if (SMOKE_DIR) smokeTest(win);
  void win.loadURL(`${ORIGIN}/index.html`);
  return win;
}

/** In the page: wait for the title screen, then check WebGL, fonts, sound files and saves. */
const PROBE = `(async () => {
  const until = async (ok, ms) => {
    for (const end = Date.now() + ms; !ok(); ) {
      if (Date.now() > end) return false;
      await new Promise((r) => setTimeout(r, 100));
    }
    return true;
  };
  const rendered = await until(() => (document.getElementById('root')?.childElementCount ?? 0) > 0, 20000);
  const canvas = document.querySelector('canvas');
  const webgl = !!canvas && !!canvas.getContext('webgl2');
  const fonts = (await document.fonts.load('800 16px Barlow')).length > 0
    && (await document.fonts.load('600 16px "Barlow Semi Condensed"')).length > 0;
  const sample = await fetch('./audio/click.mp3');
  const audio = sample.ok && (await sample.arrayBuffer()).byteLength > 0;
  const previousRuns = Number(localStorage.getItem('wareflow.smoke') ?? 0);
  localStorage.setItem('wareflow.smoke', String(previousRuns + 1));
  const bridge = typeof window.wareflowDesktop?.getState === 'function' ? await window.wareflowDesktop.getState() : null;
  const quit = !!document.querySelector('[data-desktop-quit]');
  // the self-check never asks GitHub, so the answer is null when the handler is there
  const update = typeof window.wareflowDesktop?.checkForUpdate === 'function' ? await window.wareflowDesktop.checkForUpdate() : 'missing';
  return { url: location.href, title: document.title, rendered, webgl, fonts, audio, previousRuns, bridge, quit, update };
})()`;

function smokeTest(win) {
  const errors = [];
  let done = false;
  const finish = (result) => {
    if (done) return;
    done = true;
    clearTimeout(timeout);
    writeFileSync(path.join(app.getPath('userData'), 'result.json'), JSON.stringify({ ...result, errors }, null, 2));
    app.quit();
  };
  const timeout = setTimeout(() => finish({ error: 'timed out waiting for the game' }), 60_000);
  win.webContents.on('console-message', (event) => {
    if (event.level === 'error') errors.push(event.message);
  });
  win.webContents.on('did-fail-load', (_event, code, description, url) => errors.push(`${description} (${code}) ${url}`));
  win.webContents.once('did-finish-load', () => {
    win.webContents.executeJavaScript(PROBE).then(finish, (err) => finish({ error: String(err) }));
  });
}

if (!app.requestSingleInstanceLock()) {
  // the game is already open: one copy at a time, so two windows never overwrite each other's save
  app.quit();
} else {
  let win = null;
  app.on('second-instance', () => {
    if (!win) return;
    if (win.isMinimized()) win.restore();
    win.focus();
  });
  app.on('window-all-closed', () => app.quit());
  if (process.platform === 'win32') app.setAppUserModelId(APP_ID);
  if (process.platform !== 'darwin') Menu.setApplicationMenu(null);

  // the page's bridge (preload.cjs): only the game's own page may use it
  const fromGame = (event) => event.senderFrame?.url.startsWith(`${ORIGIN}/`) && BrowserWindow.fromWebContents(event.sender);
  ipcMain.handle('wareflow:state', (event) => {
    const w = fromGame(event);
    return w ? windowState(w) : null;
  });
  ipcMain.on('wareflow:fullscreen', (event, on) => {
    const w = fromGame(event);
    if (w) w.setFullScreen(on === true);
  });
  ipcMain.on('wareflow:zoom', (event, factor) => {
    const w = fromGame(event);
    if (w) setZoom(w, Number(factor));
  });
  ipcMain.on('wareflow:quit', (event) => {
    if (fromGame(event)) app.quit();
  });
  ipcMain.handle('wareflow:update', (event) => (fromGame(event) ? checkForUpdate() : null));

  // not a top-level await: Electron only gets ready once this module has finished loading
  void app.whenReady().then(() => {
    protocol.handle(SCHEME, serve);
    win = createWindow();
  });
}
