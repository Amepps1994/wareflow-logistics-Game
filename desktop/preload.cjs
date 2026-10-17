// Preload for the game window. The page runs sandboxed, so this is CommonJS and
// only bridges what a web page cannot do itself: fullscreen, the interface
// size (page zoom), quitting, writing saves to disk at once, updates and how an
// exported save went. The page
// sees it as window.wareflowDesktop (src/game/desktop.ts); nothing else of
// Electron or Node reaches the page. A copy that does not update itself (the
// Steam build) gets no update calls, so Settings shows no update switches.
const { contextBridge, ipcRenderer } = require('electron');

const info = ipcRenderer.sendSync('wareflow:info');

const updates = {
  checkForUpdate: (auto) => ipcRenderer.invoke('wareflow:update-check', auto === true),
  installUpdate: () => ipcRenderer.send('wareflow:update-install'),
  setUpdatePrefs: (prefs) => ipcRenderer.send('wareflow:update-prefs', { check: prefs?.check !== false, auto: prefs?.auto !== false }),
  onUpdate: (callback) => {
    const listener = (_event, status) => callback(status);
    ipcRenderer.on('wareflow:update-status', listener);
    return () => ipcRenderer.removeListener('wareflow:update-status', listener);
  },
};

contextBridge.exposeInMainWorld('wareflowDesktop', {
  version: String(info?.version ?? ''),
  canInstallUpdates: info?.canInstallUpdates === true,
  devTools: info?.devTools === true,
  getState: () => ipcRenderer.invoke('wareflow:state'),
  setFullscreen: (on) => ipcRenderer.send('wareflow:fullscreen', on === true),
  setZoom: (factor) => ipcRenderer.send('wareflow:zoom', Number(factor)),
  quit: () => ipcRenderer.send('wareflow:quit'),
  // after each save, so a game killed moments later still has it (src/game/desktop.ts flushSaves)
  flushStorage: () => ipcRenderer.send('wareflow:flush-storage'),
  ...(info?.updates === true ? updates : {}),
  onState: (callback) => {
    const listener = (_event, state) => callback(state);
    ipcRenderer.on('wareflow:state', listener);
    return () => ipcRenderer.removeListener('wareflow:state', listener);
  },
  onExportDone: (callback) => {
    const listener = (_event, result) => callback(result);
    ipcRenderer.on('wareflow:export-done', listener);
    return () => ipcRenderer.removeListener('wareflow:export-done', listener);
  },
});
