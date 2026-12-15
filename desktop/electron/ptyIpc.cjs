// IPC surface of the interactive terminal. Every channel checks that the caller is the app's own page (the same
// rule that guards the API token); a navigated window, a sub-frame or any other webContents gets nothing.
// Kept free of Electron imports so the checks can be unit tested with a fake ipcMain.

const CHANNELS = {
  available: 'pty:available',
  create: 'pty:create',
  kill: 'pty:kill',
  write: 'pty:write',
  resize: 'pty:resize',
  ack: 'pty:ack',
  data: 'pty:data',
  exit: 'pty:exit'
};

const SESSION_ID = /^[0-9a-f]{32}$/;

/**
 * @param {object} deps
 * @param {{ handle: Function, on: Function }} deps.ipcMain
 * @param {object | null} deps.manager  createPtyManager() result, or null when node-pty could not be loaded
 * @param {string} [deps.unavailableReason]
 * @param {(event: object) => boolean} deps.isTrustedSender
 * @param {(cwd: unknown) => Promise<string | null>} deps.resolveCwd  real path of an allowed folder, or null
 * @param {(channel: string, ...args: unknown[]) => void} deps.send  delivers an event to the app's page
 */
function registerPtyIpc({ ipcMain, manager, unavailableReason, isTrustedSender, resolveCwd, send }) {
  const requireTrusted = (event) => {
    if (!isTrustedSender(event)) throw new Error('The terminal is not available to this page.');
  };
  const validId = (id) => typeof id === 'string' && SESSION_ID.test(id);

  ipcMain.handle(CHANNELS.available, (event) => {
    requireTrusted(event);
    return manager
      ? { available: true }
      : { available: false, reason: unavailableReason || 'node-pty is not installed for this platform.' };
  });

  ipcMain.handle(CHANNELS.create, async (event, options) => {
    requireTrusted(event);
    if (!manager) throw new Error('The interactive terminal is not supported on this installation.');
    const { cwd, cols, rows } = options && typeof options === 'object' ? options : {};
    const allowedCwd = await resolveCwd(cwd);
    if (!allowedCwd) throw new Error('The terminal can only be opened inside an open workspace folder.');
    const session = manager.create({ cwd: allowedCwd, cols, rows });
    return { id: session.id, shell: session.shell, cwd: allowedCwd };
  });

  ipcMain.handle(CHANNELS.kill, async (event, id) => {
    requireTrusted(event);
    return validId(id) && manager ? manager.kill(id) : false;
  });

  // Fire-and-forget channels: an untrusted or malformed message is dropped.
  ipcMain.on(CHANNELS.write, (event, id, data) => {
    if (manager && isTrustedSender(event) && validId(id)) manager.write(id, data);
  });
  ipcMain.on(CHANNELS.resize, (event, id, cols, rows) => {
    if (manager && isTrustedSender(event) && validId(id)) manager.resize(id, cols, rows);
  });
  ipcMain.on(CHANNELS.ack, (event, id, chars) => {
    if (manager && isTrustedSender(event) && validId(id)) manager.ack(id, chars);
  });

  if (manager) {
    manager.onData((id, data) => send(CHANNELS.data, id, data));
    manager.onExit((id, info) => send(CHANNELS.exit, id, info));
  }
}

module.exports = { CHANNELS, registerPtyIpc };
