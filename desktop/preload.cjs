// Preload for the game window. The page runs sandboxed, so this is CommonJS and
// only bridges what a web page cannot do itself: fullscreen, the interface
// size (page zoom), quitting, updates and how an exported save went. The page
// sees it as window.wareflowDesktop (src/game/desktop.ts); nothing else of
// Electron or Node reaches the page.
const { contextBridge, ipcRenderer } = require('electron');

const info = ipcRenderer.sendSync('wareflow:info');

contextBridge.exposeInMainWorld('wareflowDesktop', {
  version: String(info?.version ?? ''),
  canInstallUpdates: info?.canInstallUpdates === true,
  getState: () => ipcRenderer.invoke('wareflow:state'),
  setFullscreen: (on) => ipcRenderer.send('wareflow:fullscreen', on === true),
  setZoom: (factor) => ipcRenderer.send('wareflow:zoom', Number(factor)),
  quit: () => ipcRenderer.send('wareflow:quit'),
  checkForUpdate: (auto) => ipcRenderer.invoke('wareflow:update-check', auto === true),
  installUpdate: () => ipcRenderer.send('wareflow:update-install'),
  onState: (callback) => {
    const listener = (_event, state) => callback(state);
    ipcRenderer.on('wareflow:state', listener);
    return () => ipcRenderer.removeListener('wareflow:state', listener);
  },
  onUpdate: (callback) => {
    const listener = (_event, status) => callback(status);
    ipcRenderer.on('wareflow:update-status', listener);
    return () => ipcRenderer.removeListener('wareflow:update-status', listener);
  },
  onExportDone: (callback) => {
    const listener = (_event, result) => callback(result);
    ipcRenderer.on('wareflow:export-done', listener);
    return () => ipcRenderer.removeListener('wareflow:export-done', listener);
  },
});
