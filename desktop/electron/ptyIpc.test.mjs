import { createRequire } from 'node:module';
import { describe, expect, it, vi } from 'vitest';

const { CHANNELS, registerPtyIpc } = createRequire(import.meta.url)('./ptyIpc.cjs');

const ID = 'a'.repeat(32);
const trusted = { trusted: true };
const foreign = { trusted: false };

function setup({ withManager = true } = {}) {
  const handlers = {};
  const listeners = {};
  const ipcMain = {
    handle: (channel, fn) => (handlers[channel] = fn),
    on: (channel, fn) => (listeners[channel] = fn)
  };
  const subscribers = {};
  const manager = {
    create: vi.fn(() => ({ id: ID, pid: 123, shell: 'zsh' })),
    kill: vi.fn(async () => true),
    write: vi.fn(),
    resize: vi.fn(),
    ack: vi.fn(),
    onData: (fn) => (subscribers.data = fn),
    onExit: (fn) => (subscribers.exit = fn)
  };
  const send = vi.fn();
  const resolveCwd = vi.fn(async (cwd) => (cwd === '/ws' ? '/real/ws' : null));
  registerPtyIpc({
    ipcMain,
    manager: withManager ? manager : null,
    unavailableReason: 'no native build',
    isTrustedSender: (event) => event.trusted === true,
    resolveCwd,
    send
  });
  return { handlers, listeners, manager, send, resolveCwd, subscribers };
}

describe('registerPtyIpc', () => {
  it('rejects every request/response channel for a page that is not the app', async () => {
    const { handlers, manager, resolveCwd } = setup();
    expect(() => handlers[CHANNELS.available](foreign)).toThrow(/not available/);
    await expect(handlers[CHANNELS.create](foreign, { cwd: '/ws' })).rejects.toThrow(/not available/);
    await expect(handlers[CHANNELS.kill](foreign, ID)).rejects.toThrow(/not available/);
    expect(resolveCwd).not.toHaveBeenCalled();
    expect(manager.create).not.toHaveBeenCalled();
    expect(manager.kill).not.toHaveBeenCalled();
  });

  it('drops input, resize and ack messages from a page that is not the app', () => {
    const { listeners, manager } = setup();
    listeners[CHANNELS.write](foreign, ID, 'rm -rf ~\r');
    listeners[CHANNELS.resize](foreign, ID, 80, 24);
    listeners[CHANNELS.ack](foreign, ID, 10);
    expect(manager.write).not.toHaveBeenCalled();
    expect(manager.resize).not.toHaveBeenCalled();
    expect(manager.ack).not.toHaveBeenCalled();
  });

  it('creates a session only in an allowed folder and never returns the pid', async () => {
    const { handlers, manager } = setup();
    await expect(handlers[CHANNELS.create](trusted, { cwd: '/etc' })).rejects.toThrow(/open workspace folder/);
    await expect(handlers[CHANNELS.create](trusted, null)).rejects.toThrow(/open workspace folder/);
    expect(manager.create).not.toHaveBeenCalled();

    const session = await handlers[CHANNELS.create](trusted, { cwd: '/ws', cols: 90, rows: 20, shell: '/bin/evil' });
    expect(session).toEqual({ id: ID, shell: 'zsh', cwd: '/real/ws' });
    // The renderer cannot choose the shell, and the shell starts in the resolved (real) path.
    expect(manager.create).toHaveBeenCalledWith({ cwd: '/real/ws', cols: 90, rows: 20 });
  });

  it('forwards trusted input, resize, ack and kill, and ignores malformed session ids', async () => {
    const { handlers, listeners, manager } = setup();
    listeners[CHANNELS.write](trusted, ID, 'ls\r');
    listeners[CHANNELS.resize](trusted, ID, 100, 30);
    listeners[CHANNELS.ack](trusted, ID, 42);
    expect(manager.write).toHaveBeenCalledWith(ID, 'ls\r');
    expect(manager.resize).toHaveBeenCalledWith(ID, 100, 30);
    expect(manager.ack).toHaveBeenCalledWith(ID, 42);
    expect(await handlers[CHANNELS.kill](trusted, ID)).toBe(true);

    for (const bad of ['short', 123, null, { id: ID }, `${ID}0`]) {
      listeners[CHANNELS.write](trusted, bad, 'ls\r');
      expect(await handlers[CHANNELS.kill](trusted, bad)).toBe(false);
    }
    expect(manager.write).toHaveBeenCalledTimes(1);
    expect(manager.kill).toHaveBeenCalledTimes(1);
  });

  it('relays output and exit events to the page', () => {
    const { subscribers, send } = setup();
    subscribers.data(ID, 'hello');
    subscribers.exit(ID, { exitCode: 0, signal: 0 });
    expect(send.mock.calls).toEqual([
      [CHANNELS.data, ID, 'hello'],
      [CHANNELS.exit, ID, { exitCode: 0, signal: 0 }]
    ]);
  });

  it('reports "unavailable" and refuses to create when node-pty could not be loaded', async () => {
    const { handlers, listeners } = setup({ withManager: false });
    expect(handlers[CHANNELS.available](trusted)).toEqual({ available: false, reason: 'no native build' });
    await expect(handlers[CHANNELS.create](trusted, { cwd: '/ws' })).rejects.toThrow(/not supported/);
    expect(await handlers[CHANNELS.kill](trusted, ID)).toBe(false);
    expect(() => listeners[CHANNELS.write](trusted, ID, 'ls\r')).not.toThrow();
  });
});
