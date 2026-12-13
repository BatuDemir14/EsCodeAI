const { contextBridge, ipcRenderer } = require('electron');

contextBridge.exposeInMainWorld('escodeDesktop', {
  isElectron: true,
  openDirectoryDialog: () => ipcRenderer.invoke('dialog:openDirectory'),
  getBackendUrl: () => ipcRenderer.invoke('backend:getUrl'),
  getApiToken: () => ipcRenderer.invoke('backend:getApiToken')
});
