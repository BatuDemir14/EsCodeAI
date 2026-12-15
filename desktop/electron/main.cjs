const { app, BrowserWindow, ipcMain, dialog, Menu, session } = require('electron');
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
const { resolveBackendCommand, resolvePackagedBackend } = require('./backendLauncher.cjs');
const { pickBackendPort, LOOPBACK } = require('./backendPort.cjs');
const { startBackend, startWithRetries, stopBackend, killBackendNow } = require('./backendProcess.cjs');
const { probeOwnedBackend } = require('./backendProof.cjs');
const { mainWindowWebPreferences, isPermissionAllowed, isNavigationAllowed } = require('./windowSecurity.cjs');
const { userDataOverride } = require('./appPaths.cjs');
const { createPtyManager, loadNodePty } = require('./ptyManager.cjs');
const { registerPtyIpc } = require('./ptyIpc.cjs');
const { runPtySelfTest } = require('./ptySelfTest.cjs');
const { fetchWorkspaceRoots, resolveAllowedCwd } = require('./workspaceRoots.cjs');
const { registerExportIpc } = require('./exportSave.cjs');
const { setUpUpdates } = require('./updater/setUpUpdates.cjs');

// ESCODE_DATA_DIR moves the backend's data; Electron's own profile and logs follow it (must happen before `ready`).
const userDataDir = userDataOverride(process.env);
if (userDataDir) {
  app.setPath('userData', userDataDir);
  app.setAppLogsPath(path.join(userDataDir, 'logs'));
  // An isolated profile stays out of the user's login Keychain too (Chromium's macOS "Safe Storage" key).
  if (process.platform === 'darwin') app.commandLine.appendSwitch('use-mock-keychain');
}

// A packaged app always starts its own bundled backend on a port it chooses; ESCODE_API_URL (reuse a backend a
// launcher script started) is a source-checkout feature only.
const IS_PACKAGED = app.isPackaged;
let backendUrl = IS_PACKAGED ? null : process.env.ESCODE_API_URL || 'http://127.0.0.1:5188';
if (backendUrl && !isLoopbackHttpUrl(backendUrl)) {
  // The session token must never leave this machine.
  throw new Error(`ESCODE_API_URL must be an http loopback address, got: ${backendUrl}`);
}
const DEV_SERVER_URL = 'http://127.0.0.1:5175';
const DEV_SERVER_ORIGINS = [DEV_SERVER_URL, 'http://localhost:5175'];
const DIST_INDEX = path.join(__dirname, '..', 'dist', 'index.html');

// Per-launch API token. A launcher script that already started the backend passes the same value in
// ESCODE_API_TOKEN; otherwise it is generated here and handed to the backend we spawn (a packaged app makes a new
// one for every start attempt). It is kept in memory only and removed from our own environment so nothing else we
// start inherits it. It is sent only to a backend that proved it holds it (`verifiedBackendUrl`, backendProof.cjs).
let apiToken = resolveSessionToken(IS_PACKAGED ? {} : process.env);
let verifiedBackendUrl = null;
delete process.env[TOKEN_ENV];

let backendProcess = null;
let mainWindow = null;
let updates = null;

// Interactive terminal sessions of this launch. They live only in this process's memory and die with it.
const nodePty = loadNodePty();
const ptyManager = nodePty.pty ? createPtyManager({ pty: nodePty.pty }) : null;
let shutdownDone = false;

/** GET a JSON document from our own backend with the session token. */
function backendGetJson(apiPath) {
  return new Promise((resolve, reject) => {
    if (!backendUrl || backendUrl !== verifiedBackendUrl) return reject(new Error('backend not verified'));
    const req = http.get(`${backendUrl}${apiPath}`, { headers: { Authorization: `Bearer ${apiToken}` } }, (res) => {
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
  isPackaged: IS_PACKAGED
});
const isTrustedUrl = (url) => isTrustedRendererUrl(url, trustedPageOptions());

/** True only for the top frame of our own window while it shows our own page. */
function isTrustedSender(event) {
  const frame = event.senderFrame;
  return Boolean(
    mainWindow &&
    !mainWindow.isDestroyed() &&
    event.sender === mainWindow.webContents &&
    frame === mainWindow.webContents.mainFrame &&
    isTrustedUrl(frame.url)
  );
}

/**
 * Resolves to { up, authorized }: is a backend listening, and does it hold our token? The probe carries a challenge
 * and no token; only a backend that answers it correctly becomes `verifiedBackendUrl`.
 */
async function probeBackend() {
  const url = backendUrl;
  const token = apiToken;
  const state = await probeOwnedBackend(url, token);
  if (state.owned && url === backendUrl && token === apiToken) verifiedBackendUrl = url;
  return { up: state.up, authorized: state.owned };
}

/** Source checkout: reuse a backend that accepts our token, or start one with `dotnet`. False if the API is unusable. */
async function ensureDevBackendStarted() {
  const existing = await probeBackend();
  if (existing.up) return existing.authorized;

  const backendRoot = path.resolve(__dirname, '..', '..', 'backend', 'EsCode.Api');
  const launch = resolveBackendCommand({ backendRoot, backendUrl });

  if (launch) {
    backendProcess = spawn(launch.command, launch.args, {
      cwd: backendRoot,
      windowsHide: true,
      stdio: 'ignore',
      env: backendEnv({ ...process.env, ...launch.env, ESCODE_PARENT_PID: String(process.pid) }, apiToken)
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

/** Output of the bundled backend goes to `<logs>/backend.log`, readable by this user only. */
function openBackendLog() {
  try {
    const dir = app.getPath('logs');
    fs.mkdirSync(dir, { recursive: true, mode: 0o700 });
    const file = path.join(dir, 'backend.log');
    return { file, fd: fs.openSync(file, 'w', 0o600) };
  } catch {
    return { file: null, fd: null };
  }
}

/**
 * Packaged app: start the bundled self-contained backend on 5188, or on another free loopback port when 5188 is
 * taken, with a fresh token, packaged-only CORS and our pid (it stops itself if we die). Throws with a message for
 * the error dialog when it cannot be started.
 */
async function startPackagedBackend() {
  const log = openBackendLog();
  const stdio = log.fd === null ? 'ignore' : ['ignore', log.fd, log.fd];
  try {
    const started = await startWithRetries({
      pickPort: (attempt) => pickBackendPort({ preferred: attempt === 0 ? 5188 : 0 }),
      makeToken: () => resolveSessionToken({}),
      launchFor: (url) => resolvePackagedBackend({ resourcesPath: process.resourcesPath, backendUrl: url }),
      start: ({ launch, url, token }) => {
        backendUrl = url;
        apiToken = token;
        verifiedBackendUrl = null;
        const env = backendEnv(
          {
            ...process.env,
            ESCODE_PACKAGED_APP: '1',
            ESCODE_PARENT_PID: String(process.pid),
            ASPNETCORE_ENVIRONMENT: 'Production'
          },
          token
        );
        return startBackend({ launch, env, spawn, probe: probeBackend, stdio });
      }
    });
    backendProcess = started.child;
    backendProcess.once('exit', () => {
      backendProcess = null;
      verifiedBackendUrl = null;
    });
  } catch (err) {
    backendUrl = null;
    verifiedBackendUrl = null;
    const where = log.file ? `\n\nAyrıntılar: ${log.file}` : '';
    const missing = err && err.reason === 'missing' ? `: ${path.join(process.resourcesPath, 'backend')}` : '';
    throw new Error(`${err && err.message ? err.message : 'Backend başlatılamadı.'}${missing}${where}`);
  } finally {
    if (log.fd !== null) fs.closeSync(log.fd);
  }
}

function installApplicationMenu() {
  // macOS routes Cmd+C / Cmd+V / Cmd+Q through the application menu, so it needs a standard one.
  Menu.setApplicationMenu(
    process.platform === 'darwin'
      ? Menu.buildFromTemplate([{ role: 'appMenu' }, { role: 'editMenu' }, { role: 'windowMenu' }])
      : null
  );
}

function createMainWindow() {
  mainWindow = new BrowserWindow({
    width: 1520,
    height: 940,
    minWidth: 1080,
    minHeight: 680,
    backgroundColor: '#0e1116',
    title: 'EsCode AI IDE',
    webPreferences: mainWindowWebPreferences(path.join(__dirname, 'preload.cjs'))
  });

  // Terminal output is untrusted text: nothing it prints (or anything else) may open another window or replace
  // the app page.
  mainWindow.webContents.setWindowOpenHandler(() => ({ action: 'deny' }));
  mainWindow.webContents.on('will-navigate', (event, url) => {
    if (!isNavigationAllowed(url, isTrustedUrl)) event.preventDefault();
  });
  mainWindow.webContents.on('will-attach-webview', (event) => event.preventDefault());
  // Sessions belong to one page load: a reload, a navigation or a crashed renderer ends them.
  if (ptyManager) {
    mainWindow.webContents.on('did-navigate', () => ptyManager.disposeAll());
    mainWindow.webContents.on('render-process-gone', () => ptyManager.disposeAll());
    mainWindow.on('closed', () => ptyManager.disposeAll());
  }
  mainWindow.on('closed', () => (mainWindow = null));
  watchPageForLaunchInfo(mainWindow.webContents);

  if (IS_PACKAGED || process.env.ESCODE_USE_DIST === '1') {
    if (fs.existsSync(DIST_INDEX)) mainWindow.loadFile(DIST_INDEX);
    else if (!IS_PACKAGED) mainWindow.loadURL(DEV_SERVER_URL);
    return;
  }
  http
    .get(DEV_SERVER_URL, () => mainWindow.loadURL(DEV_SERVER_URL))
    .on('error', () => {
      if (fs.existsSync(DIST_INDEX)) mainWindow.loadFile(DIST_INDEX);
      else mainWindow.loadURL(DEV_SERVER_URL);
    });
}

ipcMain.handle('dialog:openDirectory', async () => {
  const result = await dialog.showOpenDialog(mainWindow, {
    properties: ['openDirectory', 'createDirectory']
  });
  if (result.canceled || !result.filePaths.length) return null;
  return result.filePaths[0];
});

ipcMain.handle('backend:getUrl', () => backendUrl);

// The token only goes to the top frame of our own window while it shows our own page.
// A backend that is still starting (or has not proved that it holds the token) gets nothing yet: the page receives
// an empty token, which it does not cache, and asks again later.
ipcMain.handle('backend:getApiToken', async (event) => {
  if (!isTrustedSender(event)) throw new Error('API token is not available to this page.');
  if (backendUrl && backendUrl !== verifiedBackendUrl) await probeBackend();
  const served = Boolean(backendUrl && backendUrl === verifiedBackendUrl);
  if (served && !launchInfo.tokenServed) writeLaunchInfo({ tokenServed: true });
  return served ? apiToken : '';
});

/** Delivers an event to the app's own page only. */
function sendToPage(channel, ...args) {
  const contents = mainWindow && !mainWindow.isDestroyed() ? mainWindow.webContents : null;
  if (!contents || contents.isDestroyed()) return;
  if (!isTrustedUrl(contents.getURL())) return;
  contents.send(channel, ...args);
}

// Session export (issue #59): save dialog here, never a path chosen by the page; app data folders are refused.
registerExportIpc({
  ipcMain,
  dialog,
  getWindow: () => mainWindow,
  isTrustedSender,
  forbiddenDirs: () => [
    app.getPath('userData'),
    path.join(app.getPath('appData'), 'EsCode'),
    process.env.ESCODE_DATA_DIR
  ]
});

registerPtyIpc({
  ipcMain,
  manager: ptyManager,
  unavailableReason: nodePty.error,
  isTrustedSender,
  resolveCwd: async (cwd) => resolveAllowedCwd(cwd, await fetchWorkspaceRoots(backendGetJson)),
  send: sendToPage
});

/** Hangs up every terminal (whole process trees) and stops the backend we started; safe to call twice. */
async function shutDownChildren() {
  if (ptyManager && ptyManager.count() > 0) await ptyManager.closeAll().catch(() => {});
  const child = backendProcess;
  backendProcess = null;
  await stopBackend(child);
}

/**
 * For the packaged smoke test only (ESCODE_LAUNCH_INFO_FILE, scripts/smoke-packaged.mjs): where the backend
 * listens, its pid, whether it proved it holds our token, whether the page loaded and any CSP violations it logged.
 * Never the token.
 */
const launchInfo = {};
function writeLaunchInfo(extra) {
  const file = process.env.ESCODE_LAUNCH_INFO_FILE;
  if (!file || !path.isAbsolute(file)) return;
  Object.assign(launchInfo, extra, {
    backendUrl,
    backendPid: backendProcess ? backendProcess.pid : null,
    appPid: process.pid,
    version: app.getVersion()
  });
  try {
    fs.writeFileSync(file, JSON.stringify(launchInfo), { mode: 0o600 });
  } catch {
    // diagnostics only
  }
}

function watchPageForLaunchInfo(contents) {
  if (!process.env.ESCODE_LAUNCH_INFO_FILE) return;
  const cspViolations = [];
  contents.on('console-message', (_event, _level, message) => {
    if (/Content Security Policy/i.test(String(message))) {
      cspViolations.push(String(message).slice(0, 300));
      writeLaunchInfo({ cspViolations });
    }
  });
  contents.on('did-finish-load', () =>
    writeLaunchInfo({ pageLoaded: contents.getURL().startsWith('file:'), cspViolations })
  );
  contents.on('did-fail-load', (_e, code, description) =>
    writeLaunchInfo({ pageLoaded: false, loadError: `${code} ${description}` })
  );
}

app.whenReady().then(async () => {
  installApplicationMenu();
  // Only the app page may write to the clipboard; every other permission is denied for every page.
  session.defaultSession.setPermissionRequestHandler((contents, permission, callback) =>
    callback(isPermissionAllowed(permission, contents ? contents.getURL() : '', isTrustedUrl))
  );
  session.defaultSession.setPermissionCheckHandler((contents, permission) =>
    isPermissionAllowed(permission, contents ? contents.getURL() : '', isTrustedUrl)
  );

  if (IS_PACKAGED) {
    try {
      await startPackagedBackend();
    } catch (err) {
      dialog.showErrorBox('EsCode başlatılamadı', `Yerel EsCode sunucusu (backend) başlatılamadı.\n\n${err.message}`);
      app.quit();
      return;
    }
  } else if (!(await ensureDevBackendStarted())) {
    dialog.showErrorBox(
      'EsCode backend rejected this session',
      `Something is already answering on ${backendUrl}, but it could not prove that it holds this session's ` +
        `token, so the token was not sent to it and this window cannot use it.\n\n` +
        `Stop that backend and start EsCode again, or start both with the same ${TOKEN_ENV} value.`
    );
    app.quit();
    return;
  }

  const health = await probeBackend();
  writeLaunchInfo({ authorized: health.authorized === true });
  createMainWindow();
  // Packaged smoke test only (scripts/smoke-packaged.mjs --check-pty): one terminal session in the data folder, on
  // its own manager (the window's sessions are closed when its page loads).
  if (process.env.ESCODE_LAUNCH_INFO_FILE && process.env.ESCODE_SMOKE_PTY === '1') {
    const manager = nodePty.pty ? createPtyManager({ pty: nodePty.pty }) : null;
    runPtySelfTest(manager, { cwd: app.getPath('userData') }).then((pty) =>
      writeLaunchInfo({ pty: manager ? pty : { ...pty, error: `${pty.error}: ${nodePty.error}` } })
    );
  }

  updates = setUpUpdates({
    ipcMain,
    isTrustedSender,
    publish: (status) => sendToPage('update:status', status),
    backendGetJson,
    prepareForInstall: async () => {
      shutdownDone = true;
      await shutDownChildren();
    }
  });
  updates.checkNow();
});

// macOS keeps the app (and its backend) running without windows until the user quits; the Dock icon reopens it.
app.on('window-all-closed', () => {
  if (process.platform !== 'darwin') app.quit();
});
app.on('activate', () => {
  if (!mainWindow && backendUrl) createMainWindow();
});

// Quitting: hang up every terminal and stop the backend (it stops its language servers and MCP servers), then
// quit for real. The synchronous kills in `will-quit` / `exit` are the backstop so that nothing outlives the app.
app.on('before-quit', (event) => {
  if (shutdownDone) return;
  event.preventDefault();
  shutdownDone = true;
  shutDownChildren().finally(() => app.quit());
});
app.on('will-quit', () => {
  if (ptyManager) ptyManager.disposeAll();
  killBackendNow(backendProcess);
});
process.on('exit', () => {
  if (ptyManager) ptyManager.disposeAll();
  killBackendNow(backendProcess);
});
for (const signal of ['SIGINT', 'SIGTERM']) process.on(signal, () => app.quit());
