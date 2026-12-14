const { app, BrowserWindow, ipcMain, dialog, Menu } = require('electron');
const path = require('path');
const fs = require('fs');
const http = require('http');
const { spawn } = require('child_process');
const {
  TOKEN_ENV,
  resolveSessionToken,
  backendEnv,
  isTrustedRendererUrl,
  isLoopbackHttpUrl
} = require('./sessionToken.cjs');
const { resolveBackendCommand } = require('./backendLauncher.cjs');
const { createPtyManager, loadNodePty } = require('./ptyManager.cjs');
const { registerPtyIpc } = require('./ptyIpc.cjs');
const { fetchWorkspaceRoots, resolveAllowedCwd } = require('./workspaceRoots.cjs');

const BACKEND_URL = process.env.ESCODE_API_URL || 'http://127.0.0.1:5188';
if (!isLoopbackHttpUrl(BACKEND_URL)) {
  // The session token must never leave this machine.
  throw new Error(`ESCODE_API_URL must be an http loopback address, got: ${BACKEND_URL}`);
}
const DEV_SERVER_URL = 'http://127.0.0.1:5175';
const DEV_SERVER_ORIGINS = [DEV_SERVER_URL, 'http://localhost:5175'];
const DIST_INDEX = path.join(__dirname, '..', 'dist', 'index.html');

// Per-launch API token. A launcher script that already started the backend passes the same value in
// ESCODE_API_TOKEN; otherwise it is generated here and handed to the backend we spawn. It is kept in memory
// only and removed from our own environment so nothing else we start inherits it.
const API_TOKEN = resolveSessionToken(process.env);
delete process.env[TOKEN_ENV];

let backendProcess = null;
let mainWindow = null;

// Interactive terminal sessions of this launch. They live only in this process's memory and die with it.
const nodePty = loadNodePty();
const ptyManager = nodePty.pty ? createPtyManager({ pty: nodePty.pty }) : null;
let quitAfterTerminalsClosed = false;

/** GET a JSON document from our own backend with the session token. */
function backendGetJson(apiPath) {
  return new Promise((resolve, reject) => {
    const req = http.get(`${BACKEND_URL}${apiPath}`, { headers: { Authorization: `Bearer ${API_TOKEN}` } }, (res) => {
      let body = '';
      res.setEncoding('utf8');
      res.on('data', (chunk) => (body += chunk));
      res.on('end', () => {
        if (res.statusCode !== 200) return reject(new Error(`HTTP ${res.statusCode}`));
        try {
          resolve(JSON.parse(body));
        } catch (err) {
          reject(err);
        }
      });
    });
    req.on('error', reject);
    req.setTimeout(3000, () => req.destroy(new Error('timeout')));
  });
}

const trustedPageOptions = () => ({
  distIndexPath: DIST_INDEX,
  devServerOrigins: DEV_SERVER_ORIGINS,
  isPackaged: app.isPackaged
});

/** True only for the top frame of our own window while it shows our own page. */
function isTrustedSender(event) {
  const frame = event.senderFrame;
  return Boolean(
    mainWindow &&
    !mainWindow.isDestroyed() &&
    event.sender === mainWindow.webContents &&
    frame === mainWindow.webContents.mainFrame &&
    isTrustedRendererUrl(frame.url, trustedPageOptions())
  );
}

/** Resolves to { up, authorized }: is a backend listening, and does it accept our token? */
function probeBackend() {
  return new Promise((resolve) => {
    const down = { up: false, authorized: false };
    const req = http.get(`${BACKEND_URL}/api/health`, { headers: { Authorization: `Bearer ${API_TOKEN}` } }, (res) => {
      let body = '';
      res.setEncoding('utf8');
      res.on('data', (chunk) => (body += chunk));
      res.on('end', () => {
        if (res.statusCode !== 200) return resolve(down);
        try {
          resolve({ up: true, authorized: JSON.parse(body).authorized === true });
        } catch {
          resolve({ up: true, authorized: false });
        }
      });
    });
    req.on('error', () => resolve(down));
    req.setTimeout(1500, () => {
      req.destroy();
      resolve(down);
    });
  });
}

/** Starts the backend unless one that accepts our token is already running. Returns false if the API is unusable. */
async function ensureBackendStarted() {
  const existing = await probeBackend();
  if (existing.up) return existing.authorized;

  const backendRoot = path.resolve(__dirname, '..', '..', 'backend', 'EsCode.Api');
  const launch = resolveBackendCommand({ backendRoot, backendUrl: BACKEND_URL });

  if (launch) {
    backendProcess = spawn(launch.command, launch.args, {
      cwd: backendRoot,
      windowsHide: true,
      stdio: 'ignore',
      env: backendEnv({ ...process.env, ...launch.env }, API_TOKEN)
    });
    backendProcess.on('error', () => {
      backendProcess = null;
    });
  }

  for (let i = 0; i < 30; i++) {
    const state = await probeBackend();
    if (state.up) return state.authorized;
    await new Promise((r) => setTimeout(r, 400));
  }
  // Still starting (first `dotnet run` can be slow); the UI retries on its own, as before.
  return true;
}

function createMainWindow() {
  // macOS routes Cmd+C / Cmd+V / Cmd+Q through the application menu, so it needs a minimal one.
  Menu.setApplicationMenu(
    process.platform === 'darwin'
      ? Menu.buildFromTemplate([{ role: 'appMenu' }, { role: 'editMenu' }, { role: 'windowMenu' }])
      : null
  );

  mainWindow = new BrowserWindow({
    width: 1520,
    height: 940,
    minWidth: 1080,
    minHeight: 680,
    backgroundColor: '#0e1116',
    title: 'EsCode AI IDE',
    webPreferences: {
      preload: path.join(__dirname, 'preload.cjs'),
      contextIsolation: true,
      nodeIntegration: false
    }
  });

  // Terminal output is untrusted text: nothing it prints (or anything else) may open another window.
  mainWindow.webContents.setWindowOpenHandler(() => ({ action: 'deny' }));
  // Sessions belong to one page load: a reload, a navigation or a crashed renderer ends them.
  if (ptyManager) {
    mainWindow.webContents.on('did-navigate', () => ptyManager.disposeAll());
    mainWindow.webContents.on('render-process-gone', () => ptyManager.disposeAll());
    mainWindow.on('closed', () => ptyManager.disposeAll());
  }

  const devServerUrl = DEV_SERVER_URL;
  const distIndex = DIST_INDEX;

  if (!app.isPackaged && process.env.ESCODE_USE_DIST !== '1') {
    http
      .get(devServerUrl, () => {
        mainWindow.loadURL(devServerUrl);
      })
      .on('error', () => {
        if (fs.existsSync(distIndex)) {
          mainWindow.loadFile(distIndex);
        } else {
          mainWindow.loadURL(devServerUrl);
        }
      });
  } else if (fs.existsSync(distIndex)) {
    mainWindow.loadFile(distIndex);
  } else {
    mainWindow.loadURL(devServerUrl);
  }
}

ipcMain.handle('dialog:openDirectory', async () => {
  const result = await dialog.showOpenDialog(mainWindow, {
    properties: ['openDirectory', 'createDirectory']
  });
  if (result.canceled || !result.filePaths.length) return null;
  return result.filePaths[0];
});

ipcMain.handle('backend:getUrl', () => BACKEND_URL);

// The token only goes to the top frame of our own window while it shows our own page.
ipcMain.handle('backend:getApiToken', (event) => {
  if (!isTrustedSender(event)) throw new Error('API token is not available to this page.');
  return API_TOKEN;
});

registerPtyIpc({
  ipcMain,
  manager: ptyManager,
  unavailableReason: nodePty.error,
  isTrustedSender,
  resolveCwd: async (cwd) => resolveAllowedCwd(cwd, await fetchWorkspaceRoots(backendGetJson)),
  send: (channel, ...args) => {
    const contents = mainWindow && !mainWindow.isDestroyed() ? mainWindow.webContents : null;
    if (!contents || contents.isDestroyed()) return;
    if (!isTrustedRendererUrl(contents.getURL(), trustedPageOptions())) return;
    contents.send(channel, ...args);
  }
});

app.whenReady().then(async () => {
  const usable = await ensureBackendStarted();
  if (!usable) {
    dialog.showErrorBox(
      'EsCode backend rejected this session',
      `A backend is already running on ${BACKEND_URL}, but it was started with a different session token ` +
        `(or without one), so this window cannot talk to it.\n\n` +
        `Stop that backend and start EsCode again, or start both with the same ${TOKEN_ENV} value.`
    );
    app.quit();
    return;
  }
  createMainWindow();
});

app.on('window-all-closed', () => {
  if (backendProcess) {
    try {
      backendProcess.kill();
    } catch {}
    backendProcess = null;
  }
  // There is no dock "activate" handler that reopens a window, so the app also quits on macOS.
  app.quit();
});

// Quitting: hang up every terminal (whole process trees) first, then quit; the synchronous kill in
// `will-quit` / `exit` is the backstop so that no shell or dev server outlives the app.
app.on('before-quit', (event) => {
  if (!ptyManager || quitAfterTerminalsClosed || ptyManager.count() === 0) return;
  event.preventDefault();
  quitAfterTerminalsClosed = true;
  ptyManager.closeAll().finally(() => app.quit());
});
app.on('will-quit', () => ptyManager && ptyManager.disposeAll());
process.on('exit', () => ptyManager && ptyManager.disposeAll());
