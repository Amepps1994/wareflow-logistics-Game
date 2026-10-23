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
 * a Save dialog that starts in Documents, and the page hears how that went.
 * Once per launch the game asks GitHub for the newest release; the installed
 * copy downloads it and installs it when the game quits (updates.mjs). The
 * Steam build (electron-builder.steam.yml) leaves that to Steam. If the page's
 * process dies or stops answering, a message offers a reload or quit.
 * Started with --dev-tools, the page offers its developer tools (the debug
 * panel), which a shipped game otherwise hides.
 *
 * WAREFLOW_SMOKE_TEST=<folder> runs a self-check instead of a normal session:
 * it keeps its data in that folder, writes `result.json` there once the game
 * is up, and quits (see scripts/desktop-smoke.mjs). With WAREFLOW_UPDATE_FEED
 * as well it then minimizes and waits for the update from that feed to
 * download, so it installs as the self-check quits
 * (scripts/desktop-update-test.mjs). With WAREFLOW_SMOKE_HOLD it stays open
 * instead of quitting, for the smoke test to end it the hard way.
 */
import { app, BrowserWindow, dialog, ipcMain, Menu, net, protocol, screen, shell } from 'electron';
import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { canInstallUpdates, checkForUpdate, installUpdate, setUpdatePrefs, setUpUpdates } from './updates.mjs';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const DIST = path.join(HERE, '..', 'dist');
const SCHEME = 'wareflow';
const ORIGIN = `${SCHEME}://game`;
const APP_ID = 'io.github.amepps1994.wareflow';
const SMOKE_DIR = process.env.WAREFLOW_SMOKE_TEST;
// with WAREFLOW_SMOKE_HOLD as well, the self-check stays open once it has written its result, to be killed
const SMOKE_HOLD = !!SMOKE_DIR && !!process.env.WAREFLOW_SMOKE_HOLD;
/** Interface sizes (page zoom), the same list as ZOOM_STEPS in src/game/desktop.ts. */
const ZOOM_STEPS = [0.8, 0.9, 1, 1.1, 1.25];
// run from source or in a self-check, WAREFLOW_UPDATE_FEED=<folder URL with latest.yml> stands in for GitHub
const UPDATE_FEED = !app.isPackaged || SMOKE_DIR ? process.env.WAREFLOW_UPDATE_FEED || null : null;
// the portable .exe runs from a temporary folder each time, so it has nothing to update in place
const PORTABLE = !!process.env.PORTABLE_EXECUTABLE_FILE;
// the debug panel (add cash, level up, finish tasks) only when asked for (src/game/devTools.ts)
const DEV_TOOLS = process.argv.includes('--dev-tools');

/**
 * Where this copy came from: 'steam' for the Steam build, whose packaged
 * package.json says so (electron-builder.steam.yml), or a copy the Steam client
 * started (it sets SteamAppId); otherwise 'github', the download from the
 * releases page.
 */
function distributionChannel() {
  try {
    if (JSON.parse(readFileSync(path.join(HERE, '..', 'package.json'), 'utf8')).wareflowChannel === 'steam') return 'steam';
  } catch {
    /* no package.json to read: not the Steam build */
  }
  const steamApp = process.env.SteamAppId;
  return steamApp && steamApp !== '0' ? 'steam' : 'github';
}
const CHANNEL = distributionChannel();
// Steam updates its own copy: the GitHub updater would install a second copy beside it whenever GitHub is ahead.
// Otherwise updates run from source (asking a stand-in feed, if any) and in a packaged copy that carries
// electron-builder's app-update.yml, which only the installer build writes
const UPDATES = CHANNEL !== 'steam' && (!!UPDATE_FEED || !app.isPackaged || existsSync(path.join(process.resourcesPath, 'app-update.yml')));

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
// where Chromium won't use the GPU for WebGL (no driver, a blocklisted one, a VM), draw in software
// rather than open to an empty window; "unsafe" is about untrusted web pages, and this page is the game's own
app.commandLine.appendSwitch('enable-unsafe-swiftshader');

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
    bounds: onScreen ? fitToDisplay(b) : null,
    maximized: saved.maximized !== false,
    fullscreen: saved.fullscreen === true,
    zoom: clampZoom(saved.zoom),
  };
}

/**
 * The bounds pulled into the work area of the display they are on: a window
 * left on a larger monitor otherwise comes back with its right and bottom edges
 * off the smaller screen it opens on (Electron only shrinks it, never moves it).
 */
function fitToDisplay(b) {
  const a = screen.getDisplayMatching(b).workArea;
  const width = Math.min(b.width, a.width);
  const height = Math.min(b.height, a.height);
  return {
    width,
    height,
    x: Math.min(Math.max(b.x, a.x), a.x + a.width - width),
    y: Math.min(Math.max(b.y, a.y), a.y + a.height - height),
  };
}

function saveWindowState(win, bounds, maximized) {
  try {
    const state = { bounds, maximized, fullscreen: win.isFullScreen(), zoom: win.webContents.getZoomFactor() };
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
    backgroundColor: '#eef0ee', // --world-bg, so the window never flashes white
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

  // first launch: maximized; after that, as it was left. Shown once the page has painted, or after
  // 10 s regardless: a page whose process died or stalled before its first frame would otherwise
  // leave an invisible window holding the single-instance lock, so every later launch exits silently
  let shown = false;
  const show = () => {
    if (shown || win.isDestroyed()) return;
    shown = true;
    if (!saved || saved.maximized) win.maximize();
    if (saved?.fullscreen) win.setFullScreen(true);
    win.show();
  };
  win.once('ready-to-show', show);
  setTimeout(show, 10_000);
  // the size and place it has when neither maximized nor fullscreen, to come back to; and whether it
  // was maximized, as last seen while neither minimized nor fullscreen (Windows reports neither as maximized)
  let normalBounds = win.getBounds();
  let maximized = !saved || saved.maximized;
  const remember = () => {
    if (win.isMinimized() || win.isFullScreen()) return;
    maximized = win.isMaximized();
    if (!maximized) normalBounds = win.getBounds();
  };
  win.on('resize', remember);
  win.on('move', remember);
  win.on('maximize', remember);
  win.on('unmaximize', remember);
  win.on('close', () => {
    if (!SMOKE_DIR) saveWindowState(win, normalBounds, maximized);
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
  // an exported save: a Save dialog that starts in Documents, for a .json file. Electron has no
  // download bar, so the page is told how it went (written, cancelled or interrupted) and says
  // where the file went or that it failed
  win.webContents.session.on('will-download', (_event, item) => {
    item.setSaveDialogOptions({
      title: 'Export saved game',
      defaultPath: path.join(app.getPath('documents'), item.getFilename()),
      filters: [{ name: 'WareFlow save', extensions: ['json'] }],
    });
    item.once('done', (_e, state) => {
      if (!win.isDestroyed()) win.webContents.send('wareflow:export-done', { state, file: state === 'completed' ? item.getSavePath() : '' });
    });
  });
  win.webContents.on('will-navigate', (event) => {
    if (event.url.startsWith(`${ORIGIN}/`)) return;
    event.preventDefault();
    openExternal(event.url);
  });

  if (SMOKE_DIR) smokeTest(win);
  else recover(win, show);
  void win.loadURL(`${ORIGIN}/index.html`);
  return { win, show };
}

/**
 * A page whose process has died (out of memory, a graphics driver fault,
 * security software) or stopped answering (a stuck loop) would leave a blank
 * or frozen window: say so instead and offer a fresh start. A game under way
 * autosaves every 30 s, so a reload loses little. A self-check reports rather
 * than asks (smokeTest).
 */
function recover(win, show) {
  // the title screen and a bankruptcy save nothing (useAutosave), and a reload lands on the title screen
  const AUTOSAVED = 'If you were playing, your game was autosaved within the last 30 seconds.';
  const ask = (options) => dialog.showMessageBox(win, { title: 'WareFlow', noLink: true, ...options });
  // by URL, not reload(): a page that died before its first commit (blocked at launch) has nothing to reload
  const reload = () => {
    void win.loadURL(`${ORIGIN}/index.html`);
  };
  // what to do once a page we ended ourselves (see the hang below) is gone
  let next = null;
  win.webContents.on('render-process-gone', (_event, { reason, exitCode }) => {
    if (win.isDestroyed() || reason === 'clean-exit') return;
    if (next) {
      const action = next;
      next = null;
      action();
      return;
    }
    show(); // a crash before the first frame left it hidden
    void ask({
      type: 'error',
      message: 'WareFlow stopped unexpectedly',
      detail: `${AUTOSAVED} Reload and press Continue to pick it up, or quit.\n\n(The game's page stopped: ${reason}, code ${exitCode}.)`,
      buttons: ['Reload', 'Quit'],
      defaultId: 0,
      cancelId: 1,
    }).then(({ response }) => {
      if (win.isDestroyed()) return;
      if (response === 0) reload();
      else app.quit();
    });
  });

  // Electron says so once the page has not answered for a while; give it a little longer (a slow PC
  // can stall that long compiling shaders), and the question goes away by itself if the page comes
  // back. Never reload on our own
  let grace = null;
  let open = null;
  win.on('unresponsive', () => {
    grace ??= setTimeout(() => {
      grace = null;
      open = new AbortController();
      void ask({
        type: 'warning',
        message: 'WareFlow is not responding',
        detail: `It may just be busy. ${AUTOSAVED} You can wait, reload the game and press Continue to pick it up, or quit.`,
        buttons: ['Wait', 'Reload', 'Quit'],
        defaultId: 0,
        cancelId: 0,
        signal: open.signal,
      }).then(({ response }) => {
        open = null;
        if (response === 0 || win.isDestroyed()) return;
        // a stuck page never answers a reload or a close: end its process (Electron's way out of
        // 'unresponsive'), then do as asked once it is gone
        next = response === 1 ? reload : () => app.quit();
        win.webContents.forcefullyCrashRenderer();
      });
    }, 10_000);
  });
  win.on('responsive', () => {
    clearTimeout(grace);
    grace = null;
    open?.abort();
  });
}

/** In the page: wait for the title screen, then check WebGL, fonts, sound files, saves and the bridge. */
const PROBE = `(async () => {
  const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
  const until = async (ok, ms) => {
    for (const end = Date.now() + ms; !ok(); ) {
      if (Date.now() > end) return false;
      await sleep(100);
    }
    return true;
  };
  const rendered = await until(() => (document.getElementById('root')?.childElementCount ?? 0) > 0, 20000);
  // the renderer adds the world view's canvas once the first screen is up; from Electron 45 that screen shows a few
  // hundred milliseconds before the canvas, so wait for it rather than look once
  await until(() => !!document.querySelector('canvas'), 20000);
  const canvas = document.querySelector('canvas');
  const webgl = !!canvas && !!canvas.getContext('webgl2');
  const fonts = (await document.fonts.load('800 16px Barlow')).length > 0
    && (await document.fonts.load('600 16px "Barlow Semi Condensed"')).length > 0;
  const sample = await fetch('./audio/click.mp3');
  const audio = sample.ok && (await sample.arrayBuffer()).byteLength > 0;
  const desktop = window.wareflowDesktop;
  const previousRuns = Number(localStorage.getItem('wareflow.smoke') ?? 0);
  localStorage.setItem('wareflow.smoke', String(previousRuns + 1));
  // as after every save, so a self-check killed straight after this (WAREFLOW_SMOKE_HOLD) keeps the count
  const flushed = typeof desktop?.flushStorage === 'function';
  if (flushed) desktop.flushStorage();
  const bridge = typeof desktop?.getState === 'function' ? await desktop.getState() : null;
  const quit = !!document.querySelector('[data-desktop-quit]');
  // without a stand-in feed a self-check never asks GitHub, so the answer is null when the handler is there
  const update = typeof desktop?.checkForUpdate === 'function' ? await desktop.checkForUpdate(true) : 'missing';
  return { url: location.href, title: document.title, version: desktop?.version, canInstallUpdates: desktop?.canInstallUpdates, rendered, webgl, fonts, audio, previousRuns, flushed, bridge, quit, update };
})()`;

function smokeTest(win) {
  const errors = [];
  // anything asked of the network (its own files come over wareflow:// and file://), in the page's session and any
  // other (electron-updater makes its own): none, so it starts and plays offline
  const network = [];
  const watch = (s) =>
    s.webRequest.onBeforeRequest((details, callback) => {
      if (/^(https?|wss?|ftp):/i.test(details.url)) network.push(details.url);
      callback({});
    });
  watch(win.webContents.session);
  app.on('session-created', watch);
  let done = false;
  const finish = (result) => {
    if (done) return;
    done = true;
    clearTimeout(timeout);
    // the packaged app carries electron-updater's settings (where to look for releases)
    const updateConfig = app.isPackaged ? existsSync(path.join(process.resourcesPath, 'app-update.yml')) : null;
    writeFileSync(path.join(app.getPath('userData'), 'result.json'), JSON.stringify({ ...result, updateConfig, channel: CHANNEL, updates: UPDATES, network, errors }, null, 2));
    // held open, the test ends the game as Task Manager would, to see what a hard stop keeps
    if (!SMOKE_HOLD) app.quit();
  };
  const timeout = setTimeout(() => finish({ error: 'timed out waiting for the game' }), UPDATE_FEED ? 900_000 : 60_000);
  win.webContents.on('console-message', (event) => {
    if (event.level === 'error') errors.push(event.message);
  });
  win.webContents.on('did-fail-load', (_event, code, description, url) => errors.push(`${description} (${code}) ${url}`));
  // a self-check never asks what to do (recover): a page that dies is its result
  win.webContents.on('render-process-gone', (_event, { reason, exitCode }) => {
    if (reason !== 'clean-exit') finish({ error: `the game's page stopped: ${reason}, code ${exitCode}` });
  });
  win.webContents.once('did-finish-load', () => {
    win.webContents.executeJavaScript(PROBE).then(
      async (result) => finish(UPDATE_FEED ? { ...result, update: await downloadedUpdate(win) } : result),
      (err) => finish({ error: String(err) }),
    );
  });
}

/** With a stand-in feed: the update once it has downloaded (or failed to), so it installs as the self-check quits. */
async function downloadedUpdate(win) {
  // a minimized window stops drawing: on a machine without a GPU (CI runners)
  // the software renderer otherwise takes the CPU the download needs
  if (win.isVisible()) win.minimize();
  else win.once('show', () => win.minimize());
  let update = await checkForUpdate(true);
  for (const end = Date.now() + 600_000; (update?.state === 'available' || update?.state === 'downloading') && Date.now() < end; ) {
    await new Promise((resolve) => setTimeout(resolve, 1000));
    update = await checkForUpdate(true);
  }
  return update;
}

if (!app.requestSingleInstanceLock()) {
  // the game is already open: one copy at a time, so two windows never overwrite each other's save
  app.quit();
} else {
  let win = null;
  let show = null; // createWindow's: brings the window up as it was left (maximized, fullscreen), once
  app.on('second-instance', () => {
    if (!win) return;
    show(); // still waiting for its first frame? up it comes now: focus() does nothing to a hidden window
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
  // a save just made goes to disk now: Chromium otherwise commits localStorage a few seconds later, and a game
  // ended in between (Task Manager, a forced shutdown) would come back without it
  ipcMain.on('wareflow:flush-storage', (event) => {
    if (fromGame(event)) event.sender.session.flushStorageData();
  });
  ipcMain.handle('wareflow:update-check', (event, auto) => (fromGame(event) ? checkForUpdate(auto === true) : null));
  ipcMain.on('wareflow:update-install', (event) => {
    if (fromGame(event)) installUpdate();
  });
  ipcMain.on('wareflow:update-prefs', (event, prefs) => {
    if (fromGame(event)) setUpdatePrefs(prefs);
  });
  // asked once as the page loads: nothing secret, so any frame may know it
  ipcMain.on('wareflow:info', (event) => {
    event.returnValue = { version: app.getVersion(), canInstallUpdates: canInstallUpdates(), updates: UPDATES, devTools: DEV_TOOLS };
  });

  // not a top-level await: Electron only gets ready once this module has finished loading
  void app.whenReady().then(() => {
    protocol.handle(SCHEME, serve);
    if (UPDATES) {
      setUpUpdates({
        feed: UPDATE_FEED,
        selfCheck: !!SMOKE_DIR,
        portable: PORTABLE,
        onChange: (status) => {
          if (win && !win.isDestroyed()) win.webContents.send('wareflow:update-status', status);
        },
      });
    }
    ({ win, show } = createWindow());
  });
}
