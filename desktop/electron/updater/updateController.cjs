// Drives electron-updater for the main process. Kept free of Electron imports: the updater, the persistence, the
// job check and the dialogs are injected, so the gating logic is unit tested with fakes.
const { UPDATE_SOURCE, assertTrustedFeed, installBlockReason, updateCheckBlockReason } = require('./updatePolicy.cjs');

/**
 * Status sent to the renderer (`update:status`):
 * { state: 'disabled' | 'idle' | 'checking' | 'available' | 'downloading' | 'ready' | 'up-to-date' | 'error',
 *   reason?, version?, percent?, message? }
 */
function createUpdateController({
  loadUpdater, // () => electron-updater's autoUpdater; only called once a check is allowed
  environment, // () => ({ isPackaged, env, platform, isAppImage, macSigned })
  preferences, // { read(): { updatesEnabled }, write(patch) }
  countActiveJobs, // async () => number (throws when the backend cannot tell)
  confirmUnknownJobs, // async () => boolean
  prepareForInstall, // async () => void: stop terminals and the backend before the installer runs
  publish = () => {},
  feed = UPDATE_SOURCE
}) {
  let status = { state: 'idle' };
  let updater = null;

  const set = (next) => {
    status = next;
    publish(status);
  };

  function blockReason() {
    return updateCheckBlockReason({ ...environment(), enabled: preferences.read().updatesEnabled });
  }

  function configure() {
    if (updater) return;
    const trusted = assertTrustedFeed(feed);
    updater = loadUpdater();
    updater.setFeedURL({ ...trusted });
    updater.autoDownload = true; // download in the background ...
    updater.autoInstallOnAppQuit = false; // ... but install only when the user asks for it
    updater.allowDowngrade = false;
    updater.allowPrerelease = false;
    updater.fullChangelog = false;
    updater.logger = null;

    updater.on('checking-for-update', () => set({ state: 'checking' }));
    updater.on('update-available', (info) => set({ state: 'available', version: info && info.version }));
    updater.on('update-not-available', () => set({ state: 'up-to-date' }));
    updater.on('download-progress', (p) =>
      set({ state: 'downloading', version: status.version, percent: Math.round((p && p.percent) || 0) })
    );
    updater.on('update-downloaded', (info) => set({ state: 'ready', version: info && info.version }));
    updater.on('error', (err) => set({ state: 'error', message: messageOf(err) }));
  }

  /** Checks once (at start-up) unless a policy forbids it; never throws. */
  async function checkNow() {
    const reason = blockReason();
    if (reason) {
      set({ state: 'disabled', reason });
      return status;
    }
    try {
      configure();
      await updater.checkForUpdates();
    } catch (err) {
      set({ state: 'error', message: messageOf(err) });
    }
    return status;
  }

  async function setEnabled(enabled) {
    preferences.write({ updatesEnabled: Boolean(enabled) });
    if (!enabled) {
      // A download that already finished stays installable on request; nothing new is fetched.
      if (status.state !== 'ready') set({ state: 'disabled', reason: 'disabled-in-settings' });
      return status;
    }
    if (status.state === 'disabled' || status.state === 'idle') return checkNow();
    return status;
  }

  /**
   * Installs a downloaded update, which quits and restarts the app. Refused while the renderer reports an agent
   * turn in progress or the backend reports agent jobs that have not finished.
   */
  async function install({ rendererBusy = false } = {}) {
    let activeJobs = null;
    if (status.state === 'ready' && updater && !rendererBusy) {
      try {
        activeJobs = await countActiveJobs();
      } catch {
        activeJobs = null;
      }
    }
    const reason = installBlockReason({
      ready: status.state === 'ready' && updater !== null,
      rendererBusy,
      activeJobs
    });
    if (reason === 'jobs-unknown') {
      if (!(await confirmUnknownJobs())) return { ok: false, reason };
    } else if (reason) {
      return { ok: false, reason };
    }
    await prepareForInstall();
    updater.quitAndInstall(false, true);
    return { ok: true };
  }

  return {
    checkNow,
    setEnabled,
    install,
    getStatus: () => status,
    isEnabled: () => preferences.read().updatesEnabled
  };
}

function messageOf(err) {
  return err && err.message ? String(err.message).slice(0, 300) : 'Bilinmeyen hata';
}

module.exports = { createUpdateController };
