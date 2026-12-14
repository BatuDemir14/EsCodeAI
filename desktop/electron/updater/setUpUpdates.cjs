// Wires the update controller to Electron: electron-updater, the preferences file, the job check, dialogs, IPC.
const { app, dialog } = require('electron');
const { createUpdateController } = require('./updateController.cjs');
const { countActiveJobs } = require('./updatePolicy.cjs');
const { registerUpdateIpc } = require('./updateIpc.cjs');
const { isDeveloperIdSigned } = require('./macSignature.cjs');
const { readPublisherNames, isAuthenticodeValid } = require('./winSignature.cjs');
const { createPreferencesStore } = require('../preferences.cjs');

function setUpUpdates({ ipcMain, isTrustedSender, publish, backendGetJson, prepareForInstall }) {
  const preferences = createPreferencesStore(app.getPath('userData'));
  const signing = { macSigned: false, winPublisherConfigured: false, winSigned: false };

  const controller = createUpdateController({
    // Required only once a check is allowed, so development runs and tests never load the updater.
    loadUpdater: () => require('electron-updater').autoUpdater,
    environment: () => ({
      isPackaged: app.isPackaged,
      env: process.env,
      platform: process.platform,
      ...signing
    }),
    preferences,
    countActiveJobs: async () => countActiveJobs(await backendGetJson('/api/agents/jobs')),
    // Second confirmation, after the user clicked "Yeniden başlat ve güncelle".
    confirmInstall: async ({ jobsUnknown }) => {
      const { response } = await dialog.showMessageBox({
        type: 'question',
        buttons: ['Yeniden başlat ve güncelle', 'Vazgeç'],
        defaultId: 1,
        cancelId: 1,
        message: 'EsCode şimdi kapanıp güncellenecek ve yeniden açılacak.',
        detail: jobsUnknown
          ? 'Arka plandaki ajan görevleri denetlenemedi; çalışan bir görev yarıda kalabilir. Yine de devam edilsin mi?'
          : 'Açık terminaller kapatılır. Devam edilsin mi?'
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
      if (app.isPackaged && process.platform === 'darwin') {
        signing.macSigned = await isDeveloperIdSigned(process.execPath);
      }
      if (app.isPackaged && process.platform === 'win32') {
        signing.winPublisherConfigured = readPublisherNames(process.resourcesPath).length > 0;
        signing.winSigned = signing.winPublisherConfigured && (await isAuthenticodeValid(process.execPath));
      }
      return controller.checkNow();
    }
  };
}

module.exports = { setUpUpdates };
