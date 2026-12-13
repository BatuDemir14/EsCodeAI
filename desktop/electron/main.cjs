const { app, BrowserWindow, ipcMain, dialog, Menu } = require('electron');
const path = require('path');
const fs = require('fs');
const http = require('http');
const { spawn } = require('child_process');

const BACKEND_URL = process.env.ESCODE_API_URL || 'http://127.0.0.1:5188';
let backendProcess = null;
let mainWindow = null;

function checkBackendHealth() {
  return new Promise((resolve) => {
    const req = http.get(`${BACKEND_URL}/api/health`, (res) => {
      resolve(res.statusCode === 200);
    });
    req.on('error', () => resolve(false));
    req.setTimeout(1500, () => {
      req.destroy();
      resolve(false);
    });
  });
}

async function ensureBackendStarted() {
  const alreadyUp = await checkBackendHealth();
  if (alreadyUp) return;

  const backendRoot = path.resolve(__dirname, '..', '..', 'backend', 'EsCode.Api');
  const builtExe = path.join(backendRoot, 'bin', 'Debug', 'net10.0', 'EsCode.Api.exe');

  if (fs.existsSync(builtExe)) {
    backendProcess = spawn(builtExe, ['--urls', BACKEND_URL], {
      cwd: backendRoot,
      windowsHide: true,
      stdio: 'ignore'
    });
  } else if (fs.existsSync(path.join(backendRoot, 'EsCode.Api.csproj'))) {
    backendProcess = spawn(
      'dotnet',
      ['run', '--project', path.join(backendRoot, 'EsCode.Api.csproj'), '--urls', BACKEND_URL],
      {
        cwd: backendRoot,
        windowsHide: true,
        stdio: 'ignore'
      }
    );
  }

  for (let i = 0; i < 30; i++) {
    if (await checkBackendHealth()) break;
    await new Promise((r) => setTimeout(r, 400));
  }
}

function createMainWindow() {
  Menu.setApplicationMenu(null);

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

  const devServerUrl = 'http://127.0.0.1:5175';
  const distIndex = path.join(__dirname, '..', 'dist', 'index.html');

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

app.whenReady().then(async () => {
  await ensureBackendStarted();
  createMainWindow();
});

app.on('window-all-closed', () => {
  if (backendProcess) {
    try {
      backendProcess.kill();
    } catch {}
    backendProcess = null;
  }
  if (process.platform !== 'darwin') {
    app.quit();
  }
});
