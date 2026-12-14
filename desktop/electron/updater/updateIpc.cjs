// IPC surface of the updater. Like the terminal, every channel answers only the app's own page.
// Kept free of Electron imports so the checks can be unit tested with a fake ipcMain.

const UPDATE_CHANNELS = {
  getStatus: 'update:getStatus',
  getEnabled: 'update:getEnabled',
  setEnabled: 'update:setEnabled',
  download: 'update:download',
  install: 'update:install',
  status: 'update:status'
};

/**
 * @param {object} deps
 * @param {{ handle: Function }} deps.ipcMain
 * @param {object} deps.controller  createUpdateController() result
 * @param {(event: object) => boolean} deps.isTrustedSender
 */
function registerUpdateIpc({ ipcMain, controller, isTrustedSender }) {
  const requireTrusted = (event) => {
    if (!isTrustedSender(event)) throw new Error('Updates are not available to this page.');
  };

  ipcMain.handle(UPDATE_CHANNELS.getStatus, (event) => {
    requireTrusted(event);
    return controller.getStatus();
  });
  ipcMain.handle(UPDATE_CHANNELS.getEnabled, (event) => {
    requireTrusted(event);
    return controller.isEnabled();
  });
  ipcMain.handle(UPDATE_CHANNELS.setEnabled, (event, enabled) => {
    requireTrusted(event);
    if (typeof enabled !== 'boolean') throw new Error('enabled must be a boolean.');
    return controller.setEnabled(enabled);
  });
  // First consent: the user clicked "İndir" for the update that was found.
  ipcMain.handle(UPDATE_CHANNELS.download, (event) => {
    requireTrusted(event);
    return controller.download();
  });
  // The page only says whether a chat turn is streaming; the feed, the file and the version are never its choice.
  ipcMain.handle(UPDATE_CHANNELS.install, (event, options) => {
    requireTrusted(event);
    const rendererBusy = Boolean(options && typeof options === 'object' && options.rendererBusy === true);
    return controller.install({ rendererBusy });
  });
}

module.exports = { registerUpdateIpc, UPDATE_CHANNELS };
