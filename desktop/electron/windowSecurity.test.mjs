import { createRequire } from 'node:module';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { describe, expect, it } from 'vitest';

const require = createRequire(import.meta.url);
const { mainWindowWebPreferences, isPermissionAllowed, isNavigationAllowed } = require('./windowSecurity.cjs');
const { userDataOverride } = require('./appPaths.cjs');
const { createPreferencesStore } = require('./preferences.cjs');

const trusted = (url) => url === 'file:///app/dist/index.html';

describe('main window security', () => {
  it('runs the renderer sandboxed with context isolation and without Node.js', () => {
    const prefs = mainWindowWebPreferences('/app/electron/preload.cjs');
    expect(prefs).toMatchObject({
      preload: '/app/electron/preload.cjs',
      contextIsolation: true,
      sandbox: true,
      nodeIntegration: false,
      nodeIntegrationInWorker: false,
      nodeIntegrationInSubFrames: false,
      webSecurity: true,
      allowRunningInsecureContent: false,
      webviewTag: false
    });
    expect(prefs).not.toHaveProperty('enableRemoteModule');
  });

  it('grants only clipboard writes, and only to the app page', () => {
    expect(isPermissionAllowed('clipboard-sanitized-write', 'file:///app/dist/index.html', trusted)).toBe(true);
    expect(isPermissionAllowed('clipboard-sanitized-write', 'https://example.com/', trusted)).toBe(false);
    for (const permission of ['media', 'geolocation', 'notifications', 'clipboard-read', 'openExternal']) {
      expect(isPermissionAllowed(permission, 'file:///app/dist/index.html', trusted)).toBe(false);
    }
  });

  it('allows navigation only to the app page', () => {
    expect(isNavigationAllowed('file:///app/dist/index.html', trusted)).toBe(true);
    expect(isNavigationAllowed('https://example.com/', trusted)).toBe(false);
    expect(isNavigationAllowed('file:///etc/passwd', trusted)).toBe(false);
  });
});

describe('userDataOverride', () => {
  it('keeps Electron’s default without ESCODE_DATA_DIR', () => {
    expect(userDataOverride({})).toBeNull();
    expect(userDataOverride({ ESCODE_DATA_DIR: '  ' })).toBeNull();
  });

  it('moves Electron’s profile below ESCODE_DATA_DIR', () => {
    const root = path.resolve('/tmp/escode-isolated');
    expect(userDataOverride({ ESCODE_DATA_DIR: root })).toBe(path.join(root, 'desktop'));
  });

  it('rejects a relative directory', () => {
    expect(() => userDataOverride({ ESCODE_DATA_DIR: 'relative/dir' })).toThrow(/absolute/);
  });
});

describe('preferences store', () => {
  it('defaults to updates enabled and persists a change', () => {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'escode-prefs-'));
    try {
      const store = createPreferencesStore(dir);
      expect(store.read()).toEqual({ updatesEnabled: true });
      store.write({ updatesEnabled: false });
      expect(createPreferencesStore(dir).read()).toEqual({ updatesEnabled: false });
    } finally {
      fs.rmSync(dir, { recursive: true, force: true });
    }
  });

  it('falls back to defaults for a corrupt or foreign file', () => {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'escode-prefs-'));
    try {
      const store = createPreferencesStore(dir);
      fs.writeFileSync(store.file, '{not json');
      expect(store.read()).toEqual({ updatesEnabled: true });
      fs.writeFileSync(store.file, JSON.stringify({ updatesEnabled: 'no' }));
      expect(store.read()).toEqual({ updatesEnabled: true });
    } finally {
      fs.rmSync(dir, { recursive: true, force: true });
    }
  });
});
