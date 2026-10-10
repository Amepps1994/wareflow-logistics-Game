// Preload for the game window. The page runs sandboxed, so this is CommonJS and
// only bridges what a web page cannot do itself: fullscreen, the interface
// size (page zoom) and quitting. The page sees it as window.wareflowDesktop
// (src/game/desktop.ts); nothing else of Electron or Node reaches the page.
const { contextBridge, ipcRenderer } = require('electron');

contextBridge.exposeInMainWorld('wareflowDesktop', {
  getState: () => ipcRenderer.invoke('wareflow:state'),
  setFullscreen: (on) => ipcRenderer.send('wareflow:fullscreen', on === true),
  setZoom: (factor) => ipcRenderer.send('wareflow:zoom', Number(factor)),
  quit: () => ipcRenderer.send('wareflow:quit'),
  onState: (callback) => {
    const listener = (_event, state) => callback(state);
    ipcRenderer.on('wareflow:state', listener);
    return () => ipcRenderer.removeListener('wareflow:state', listener);
  },
});
