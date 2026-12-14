import { createRequire } from 'node:module';
import { EventEmitter } from 'node:events';
import { describe, expect, it, vi } from 'vitest';

const { createUpdateController } = createRequire(import.meta.url)('./updateController.cjs');

class FakeUpdater extends EventEmitter {
  constructor() {
    super();
    this.feeds = [];
    this.checks = 0;
    this.installs = [];
    this.nextCheck = () => {};
  }
  setFeedURL(feed) {
    this.feeds.push(feed);
  }
  async checkForUpdates() {
    this.checks++;
    this.nextCheck(this);
    return null;
  }
  async downloadUpdate() {
    this.downloads = (this.downloads || 0) + 1;
    this.emit('download-progress', { percent: 41.6 });
    this.emit('update-downloaded', { version: '1.2.0' });
  }
  quitAndInstall(isSilent, forceRunAfter) {
    this.installs.push({ isSilent, forceRunAfter });
  }
}

const SIGNED_WIN = { platform: 'win32', winPublisherConfigured: true, winSigned: true };

function setup({ environment = {}, enabled = true, jobs = async () => 0, confirm = async () => true, feed } = {}) {
  const updater = new FakeUpdater();
  let prefs = { updatesEnabled: enabled };
  const published = [];
  const prepareForInstall = vi.fn(async () => {});
  const confirms = [];
  const controller = createUpdateController({
    loadUpdater: () => updater,
    environment: () => ({ isPackaged: true, env: {}, ...SIGNED_WIN, ...environment }),
    preferences: { read: () => prefs, write: (patch) => (prefs = { ...prefs, ...patch }) },
    countActiveJobs: jobs,
    confirmInstall: async (info) => {
      confirms.push(info);
      return confirm(info);
    },
    prepareForInstall,
    publish: (s) => published.push(s),
    ...(feed ? { feed } : {})
  });
  return { updater, controller, published, prepareForInstall, confirms, prefs: () => prefs };
}

async function availableUpdate(ctx) {
  ctx.updater.nextCheck = (u) => u.emit('update-available', { version: '1.2.0' });
  await ctx.controller.checkNow();
}

async function readyUpdate(ctx) {
  await availableUpdate(ctx);
  expect(await ctx.controller.download()).toEqual({ ok: true });
}

describe('update controller', () => {
  it('does not touch the updater in development', async () => {
    const ctx = setup({ environment: { isPackaged: false } });
    const status = await ctx.controller.checkNow();
    expect(status).toEqual({ state: 'disabled', reason: 'development' });
    expect(ctx.updater.checks).toBe(0);
    expect(ctx.updater.feeds).toEqual([]);
  });

  it('does not check under tests', async () => {
    const ctx = setup({ environment: { env: { VITEST: 'true' } } });
    await ctx.controller.checkNow();
    expect(ctx.updater.checks).toBe(0);
  });

  it('does not check when the user turned updates off', async () => {
    const ctx = setup({ enabled: false });
    expect((await ctx.controller.checkNow()).reason).toBe('disabled-in-settings');
    expect(ctx.updater.checks).toBe(0);
  });

  it.each([
    ['unsigned Windows build', { platform: 'win32', winSigned: false }, 'unsigned-win'],
    ['Windows build without publisher name', { platform: 'win32', winPublisherConfigured: false }, 'unsigned-win'],
    ['unsigned macOS build', { platform: 'darwin', macSigned: false }, 'unsigned-mac'],
    ['Linux', { platform: 'linux' }, 'linux-manual']
  ])('does not even check on an %s', async (_name, environment, reason) => {
    const ctx = setup({ environment });
    expect(await ctx.controller.checkNow()).toEqual({ state: 'disabled', reason });
    expect(ctx.updater.checks).toBe(0);
    expect(ctx.updater.feeds).toEqual([]);
  });

  it('configures a no-download-before-consent, no-downgrade updater on the fixed GitHub feed', async () => {
    const ctx = setup();
    await ctx.controller.checkNow();
    expect(ctx.updater.feeds).toEqual([{ provider: 'github', owner: 'emresoyleriz', repo: 'EsCodeAI' }]);
    expect(ctx.updater.autoDownload).toBe(false);
    expect(ctx.updater.autoInstallOnAppQuit).toBe(false);
    expect(ctx.updater.allowDowngrade).toBe(false);
    expect(ctx.updater.allowPrerelease).toBe(false);
    expect(ctx.updater.checks).toBe(1);
  });

  it('refuses a feed other than the project releases and reports an error instead of checking', async () => {
    const ctx = setup({ feed: { provider: 'generic', url: 'http://evil.example.com/' } });
    const status = await ctx.controller.checkNow();
    expect(status.state).toBe('error');
    expect(ctx.updater.checks).toBe(0);
    expect(ctx.updater.feeds).toEqual([]);
  });

  it('does not download before the user agrees', async () => {
    const ctx = setup();
    await availableUpdate(ctx);
    expect(ctx.controller.getStatus()).toEqual({ state: 'available', version: '1.2.0' });
    expect(ctx.updater.downloads).toBeUndefined();
    expect(await ctx.controller.install()).toEqual({ ok: false, reason: 'not-ready' });
  });

  it('refuses a download when nothing is available', async () => {
    const ctx = setup();
    expect(await ctx.controller.download()).toEqual({ ok: false, reason: 'not-available' });
  });

  it('reports available, downloading and ready to the renderer', async () => {
    const ctx = setup();
    await readyUpdate(ctx);
    expect(ctx.updater.downloads).toBe(1);
    expect(ctx.published.map((s) => s.state)).toEqual(['available', 'downloading', 'downloading', 'ready']);
    expect(ctx.published[2]).toMatchObject({ version: '1.2.0', percent: 42 });
    expect(ctx.controller.getStatus()).toEqual({ state: 'ready', version: '1.2.0' });
  });

  it('never installs before the update is downloaded', async () => {
    const ctx = setup();
    expect(await ctx.controller.install()).toEqual({ ok: false, reason: 'not-ready' });
    expect(ctx.updater.installs).toEqual([]);
  });

  it('installs only after a second confirmation, after stopping the backend, and restarts the app', async () => {
    const ctx = setup();
    await readyUpdate(ctx);
    expect(ctx.updater.installs).toEqual([]);

    expect(await ctx.controller.install()).toEqual({ ok: true });
    expect(ctx.confirms).toEqual([{ jobsUnknown: false }]);
    expect(ctx.prepareForInstall).toHaveBeenCalledTimes(1);
    expect(ctx.updater.installs).toEqual([{ isSilent: false, forceRunAfter: true }]);
  });

  it('refuses to restart while an agent turn runs in the UI', async () => {
    const ctx = setup();
    await readyUpdate(ctx);
    expect(await ctx.controller.install({ rendererBusy: true })).toEqual({ ok: false, reason: 'agent-turn-running' });
    expect(ctx.updater.installs).toEqual([]);
    expect(ctx.prepareForInstall).not.toHaveBeenCalled();
  });

  it('refuses to restart while background agent jobs run', async () => {
    const ctx = setup({ jobs: async () => 2 });
    await readyUpdate(ctx);
    expect(await ctx.controller.install()).toEqual({ ok: false, reason: 'background-jobs-running' });
    expect(ctx.updater.installs).toEqual([]);
  });

  it('does not install when the user declines the second confirmation', async () => {
    const ctx = setup({ confirm: async () => false });
    await readyUpdate(ctx);
    expect(await ctx.controller.install()).toEqual({ ok: false, reason: 'declined' });
    expect(ctx.updater.installs).toEqual([]);
    expect(ctx.prepareForInstall).not.toHaveBeenCalled();
  });

  it('asks the user when the backend cannot report its jobs', async () => {
    const declined = setup({ jobs: async () => Promise.reject(new Error('down')), confirm: async () => false });
    await readyUpdate(declined);
    expect(await declined.controller.install()).toEqual({ ok: false, reason: 'declined' });
    expect(declined.confirms).toEqual([{ jobsUnknown: true }]);
    expect(declined.updater.installs).toEqual([]);

    const accepted = setup({ jobs: async () => Promise.reject(new Error('down')), confirm: async () => true });
    await readyUpdate(accepted);
    expect(await accepted.controller.install()).toEqual({ ok: true });
  });

  it('turning updates off stops further checks; turning them on checks again', async () => {
    const ctx = setup({ enabled: false });
    await ctx.controller.checkNow();
    expect(ctx.updater.checks).toBe(0);

    await ctx.controller.setEnabled(true);
    expect(ctx.prefs().updatesEnabled).toBe(true);
    expect(ctx.updater.checks).toBe(1);

    const status = await ctx.controller.setEnabled(false);
    expect(ctx.prefs().updatesEnabled).toBe(false);
    expect(status).toEqual({ state: 'disabled', reason: 'disabled-in-settings' });
  });

  it('turns updater errors into a status instead of throwing', async () => {
    const ctx = setup();
    ctx.updater.checkForUpdates = async () => {
      throw new Error('net::ERR_INTERNET_DISCONNECTED');
    };
    const status = await ctx.controller.checkNow();
    expect(status).toEqual({ state: 'error', message: 'net::ERR_INTERNET_DISCONNECTED' });
  });
});
