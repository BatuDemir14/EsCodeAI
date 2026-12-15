import { pathToFileURL } from 'node:url';
import { describe, expect, it } from 'vitest';
import {
  backendEnv,
  isLoopbackHttpUrl,
  isTrustedRendererUrl,
  MIN_TOKEN_LENGTH,
  resolveSessionToken,
  TOKEN_ENV
} from '../../electron/sessionToken.cjs';

// Where a packaged app's page lives on this platform, in a folder with a space and Turkish characters.
const DIST_INDEX =
  process.platform === 'win32'
    ? 'C:\\Users\\Müşteri İş\\AppData\\Local\\Programs\\EsCode AI IDE\\resources\\app.asar\\dist\\index.html'
    : '/Users/Müşteri İş/Applications/EsCode AI IDE.app/Contents/Resources/app.asar/dist/index.html';
const DIST_URL = pathToFileURL(DIST_INDEX).href;
const DEV_ORIGINS = ['http://127.0.0.1:5175', 'http://localhost:5175'];
const dev = { distIndexPath: DIST_INDEX, devServerOrigins: DEV_ORIGINS, isPackaged: false };
const packaged = { ...dev, isPackaged: true };

describe('Electron session token', () => {
  it('generates a fresh 256-bit token per launch when the launcher supplied none', () => {
    const first = resolveSessionToken({});
    const second = resolveSessionToken({});

    expect(first).toMatch(/^[0-9a-f]{64}$/);
    expect(second).not.toBe(first);
  });

  it('reuses the token a launcher script put in the environment', () => {
    const supplied = 'launcher-token-0123456789abcdef0123456789abcdef';

    expect(resolveSessionToken({ [TOKEN_ENV]: `  ${supplied}  ` })).toBe(supplied);
  });

  it('refuses a weak supplied token without echoing it', () => {
    expect(() => resolveSessionToken({ [TOKEN_ENV]: 'hunter2' })).toThrow(String(MIN_TOKEN_LENGTH));
    expect(() => resolveSessionToken({ [TOKEN_ENV]: 'hunter2' })).not.toThrow(/hunter2/);
  });

  it('hands the token to the backend through its environment only', () => {
    const env = backendEnv({ PATH: '/usr/bin' }, 'abc');

    expect(TOKEN_ENV).toBe('ESCODE_API_TOKEN');
    expect(env).toEqual({ PATH: '/usr/bin', ESCODE_API_TOKEN: 'abc' });
  });
});

describe('isTrustedRendererUrl', () => {
  it('trusts the packaged index.html, with or without a hash', () => {
    expect(isTrustedRendererUrl(DIST_URL, packaged)).toBe(true);
    expect(isTrustedRendererUrl(`${DIST_URL}#/settings`, packaged)).toBe(true);
  });

  it('compares the page path without regard to case on Windows only', () => {
    const url = new URL(DIST_URL);
    url.pathname = decodeURIComponent(url.pathname).toUpperCase();
    expect(isTrustedRendererUrl(url.href, { ...packaged, platform: 'win32' })).toBe(true);
    expect(isTrustedRendererUrl(url.href, { ...packaged, platform: 'linux' })).toBe(false);
  });

  it('trusts the dev server only when the app is not packaged', () => {
    expect(isTrustedRendererUrl('http://127.0.0.1:5175/', dev)).toBe(true);
    expect(isTrustedRendererUrl('http://localhost:5175/index.html', dev)).toBe(true);
    expect(isTrustedRendererUrl('http://127.0.0.1:5175/', packaged)).toBe(false);
  });

  it.each([
    'https://example.com/',
    'http://127.0.0.1:5175.example.com/',
    'http://127.0.0.1:9999/',
    'https://127.0.0.1:5175/',
    'file:///tmp/evil.html',
    `${DIST_URL}/../evil.html`,
    'data:text/html,<script></script>',
    'about:blank',
    'not a url',
    ''
  ])('does not trust %s', (url) => {
    expect(isTrustedRendererUrl(url, dev)).toBe(false);
  });
});

describe('isLoopbackHttpUrl', () => {
  it.each(['http://127.0.0.1:5188', 'http://localhost:5188', 'http://[::1]:5188'])('accepts %s', (url) => {
    expect(isLoopbackHttpUrl(url)).toBe(true);
  });

  it.each([
    'http://example.com:5188',
    'http://127.0.0.1.example.com',
    'https://127.0.0.1:5188',
    'http://0.0.0.0:5188',
    ''
  ])('rejects %s', (url) => {
    expect(isLoopbackHttpUrl(url)).toBe(false);
  });
});
