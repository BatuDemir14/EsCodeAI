const { contextBridge, ipcRenderer } = require('electron');

/** Subscribes to a main-process event; the listener never sees the IPC event object. Returns an unsubscribe. */
function subscribe(channel, listener) {
  const handler = (_event, ...args) => listener(...args);
  ipcRenderer.on(channel, handler);
  return () => ipcRenderer.removeListener(channel, handler);
}

contextBridge.exposeInMainWorld('escodeDesktop', {
  isElectron: true,
  openDirectoryDialog: () => ipcRenderer.invoke('dialog:openDirectory'),
  getBackendUrl: () => ipcRenderer.invoke('backend:getUrl'),
  getApiToken: () => ipcRenderer.invoke('backend:getApiToken'),
  // Interactive terminal (PTY in the main process). Only these calls cross the bridge; ipcRenderer itself does not.
  pty: {
    isAvailable: () => ipcRenderer.invoke('pty:available'),
    create: (options) => ipcRenderer.invoke('pty:create', options),
    kill: (id) => ipcRenderer.invoke('pty:kill', id),
    write: (id, data) => ipcRenderer.send('pty:write', id, data),
    resize: (id, cols, rows) => ipcRenderer.send('pty:resize', id, cols, rows),
    ack: (id, chars) => ipcRenderer.send('pty:ack', id, chars),
    onData: (listener) => subscribe('pty:data', listener),
    onExit: (listener) => subscribe('pty:exit', listener)
  },
  // Session export (issue #59): the main process shows the save dialog and writes the picked .json or .md file.
  exportFiles: {
    save: (request) => ipcRenderer.invoke('export:saveSession', request)
  },
  // Application updates. The page can read the status, toggle the setting and ask to install a downloaded update;
  // where updates come from is fixed in the main process.
  updates: {
    getStatus: () => ipcRenderer.invoke('update:getStatus'),
    isEnabled: () => ipcRenderer.invoke('update:getEnabled'),
    setEnabled: (enabled) => ipcRenderer.invoke('update:setEnabled', enabled),
    download: () => ipcRenderer.invoke('update:download'),
    install: (rendererBusy) => ipcRenderer.invoke('update:install', { rendererBusy: rendererBusy === true }),
    onStatus: (listener) => subscribe('update:status', listener)
  }
});
