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
 * WAREFLOW_SMOKE_TEST=<folder> runs a self-check instead of a normal session:
 * it keeps its data in that folder, writes `result.json` there once the game
 * is up, and quits (see scripts/desktop-smoke.mjs).
 */
import { app, BrowserWindow, Menu, net, protocol, shell } from 'electron';
import { writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const DIST = path.join(HERE, '..', 'dist');
const SCHEME = 'wareflow';
const ORIGIN = `${SCHEME}://game`;
const APP_ID = 'io.github.amepps1994.wareflow';
const SMOKE_DIR = process.env.WAREFLOW_SMOKE_TEST;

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

function createWindow() {
  const win = new BrowserWindow({
    width: 1600,
    height: 900,
    minWidth: 1024,
    minHeight: 600,
    show: false,
    title: 'WareFlow: Logistics Command',
    backgroundColor: '#e9eef8', // --world-bg, so the window never flashes white
    icon: path.join(HERE, 'icon.png'),
    webPreferences: {
      contextIsolation: true,
      nodeIntegration: false,
      sandbox: true,
      spellcheck: false,
      devTools: !app.isPackaged,
    },
  });

  win.once('ready-to-show', () => {
    win.maximize();
    win.show();
  });

  // F11 or Alt+Enter: fullscreen. F12: developer tools when run from source.
  win.webContents.on('before-input-event', (event, input) => {
    if (input.type !== 'keyDown') return;
    if (input.key === 'F11' || (input.alt && input.key === 'Enter')) {
      event.preventDefault();
      win.setFullScreen(!win.isFullScreen());
    } else if (input.key === 'F12' && !app.isPackaged) {
      event.preventDefault();
      win.webContents.toggleDevTools();
    }
  });

  win.webContents.setWindowOpenHandler(({ url }) => {
    openExternal(url);
    return { action: 'deny' };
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
  return { url: location.href, title: document.title, rendered, webgl, fonts, audio, previousRuns };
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

  // not a top-level await: Electron only gets ready once this module has finished loading
  void app.whenReady().then(() => {
    protocol.handle(SCHEME, serve);
    win = createWindow();
  });
}
