import { createRequire } from 'node:module';
import { describe, expect, it } from 'vitest';

const { registerUpdateIpc, UPDATE_CHANNELS } = createRequire(import.meta.url)('./updateIpc.cjs');

function setup(trusted = true) {
  const handlers = new Map();
  const calls = [];
  const controller = {
    getStatus: () => ({ state: 'ready', version: '1.2.0' }),
    isEnabled: () => true,
    setEnabled: async (v) => calls.push(['setEnabled', v]),
    download: async (...args) => calls.push(['download', ...args]),
    install: async (o) => {
      calls.push(['install', o]);
      return { ok: true };
    }
  };
  registerUpdateIpc({
    ipcMain: { handle: (channel, fn) => handlers.set(channel, fn) },
    controller,
    isTrustedSender: () => trusted
  });
  return { invoke: (channel, ...args) => handlers.get(channel)({}, ...args), calls };
}

describe('update IPC', () => {
  it('answers the app page', async () => {
    const ipc = setup();
    expect(await ipc.invoke(UPDATE_CHANNELS.getStatus)).toEqual({ state: 'ready', version: '1.2.0' });
    expect(await ipc.invoke(UPDATE_CHANNELS.getEnabled)).toBe(true);
  });

  it('refuses every channel to any other page', () => {
    const ipc = setup(false);
    for (const channel of [
      UPDATE_CHANNELS.getStatus,
      UPDATE_CHANNELS.setEnabled,
      UPDATE_CHANNELS.download,
      UPDATE_CHANNELS.install
    ]) {
      expect(() => ipc.invoke(channel, true)).toThrow(/not available/);
    }
    expect(ipc.calls).toEqual([]);
  });

  it('passes only the busy flag to install, nothing else the page sends', async () => {
    const ipc = setup();
    await ipc.invoke(UPDATE_CHANNELS.install, { rendererBusy: true, url: 'http://evil.example.com/x.exe' });
    await ipc.invoke(UPDATE_CHANNELS.install, 'yes');
    expect(ipc.calls).toEqual([
      ['install', { rendererBusy: true }],
      ['install', { rendererBusy: false }]
    ]);
  });

  it('starts a download without passing anything the page sends', async () => {
    const ipc = setup();
    await ipc.invoke(UPDATE_CHANNELS.download, { url: 'https://evil.example.com/x.exe' });
    expect(ipc.calls).toEqual([['download']]);
  });

  it('validates the setting value', () => {
    const ipc = setup();
    expect(() => ipc.invoke(UPDATE_CHANNELS.setEnabled, 'false')).toThrow(/boolean/);
  });
});
