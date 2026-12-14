// Wires the update controller to Electron: electron-updater, the preferences file, the job check, dialogs, IPC.
const { app, dialog } = require('electron');
const { createUpdateController } = require('./updateController.cjs');
const { countActiveJobs } = require('./updatePolicy.cjs');
const { registerUpdateIpc } = require('./updateIpc.cjs');
const { isDeveloperIdSigned } = require('./macSignature.cjs');
const { createPreferencesStore } = require('../preferences.cjs');

function setUpUpdates({ ipcMain, isTrustedSender, publish, backendGetJson, prepareForInstall }) {
  const preferences = createPreferencesStore(app.getPath('userData'));
  let macSigned = false;

  const controller = createUpdateController({
    // Required only once a check is allowed, so development runs and tests never load the updater.
    loadUpdater: () => require('electron-updater').autoUpdater,
    environment: () => ({
      isPackaged: app.isPackaged,
      env: process.env,
      platform: process.platform,
      isAppImage: Boolean(process.env.APPIMAGE),
      macSigned
    }),
    preferences,
    countActiveJobs: async () => countActiveJobs(await backendGetJson('/api/agents/jobs')),
    confirmUnknownJobs: async () => {
      const { response } = await dialog.showMessageBox({
        type: 'question',
        buttons: ['Yeniden başlat ve güncelle', 'Vazgeç'],
        defaultId: 1,
        cancelId: 1,
        message: 'Arka plandaki ajan görevleri denetlenemedi.',
        detail: 'Uygulama yeniden başlatılırsa çalışan bir görev yarıda kalabilir. Yine de güncellensin mi?'
      });
      return response === 0;
    },
    prepareForInstall,
    publish
  });

  registerUpdateIpc({ ipcMain, controller, isTrustedSender });

  return {
    controller,
    async checkNow() {
      if (app.isPackaged && process.platform === 'darwin') macSigned = await isDeveloperIdSigned(process.execPath);
      return controller.checkNow();
    }
  };
}

module.exports = { setUpUpdates };
