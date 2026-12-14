import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { resetApiToken } from './apiAuth';
import { DEFAULT_API_BASE_URL, getApiBaseUrl, isLoopbackBackendUrl, resetApiBaseUrl } from './backendUrl';
import { requestJson } from './http';

const TOKEN = 'vitest-session-token-0123456789abcdef0123456789abcdef';

function stubBridge(url: string | null) {
  window.escodeDesktop = {
    isElectron: true,
    openDirectoryDialog: async () => null,
    getBackendUrl: async () => url as string,
    getApiToken: async () => TOKEN
  };
}

beforeEach(() => {
  resetApiBaseUrl();
  resetApiToken();
});

afterEach(() => {
  delete window.escodeDesktop;
  vi.unstubAllGlobals();
});

describe('backend URL', () => {
  it('uses the port the Electron main process chose, and sends the token only there', async () => {
    const fetchMock = vi.fn<typeof fetch>(async () => new Response('{}', { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);
    stubBridge('http://127.0.0.1:53102');

    await requestJson('/settings');

    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(fetchMock.mock.calls[0][0]).toBe('http://127.0.0.1:53102/api/settings');
    expect(String(fetchMock.mock.calls[0][0])).not.toContain(':5188');
  });

  it('falls back to the default only outside Electron', async () => {
    expect(await getApiBaseUrl()).toBe(DEFAULT_API_BASE_URL);
  });

  it('never falls back to 5188 in Electron when the URL is missing or not loopback', async () => {
    const fetchMock = vi.fn<typeof fetch>();
    vi.stubGlobal('fetch', fetchMock);
    for (const url of [null, 'http://example.com:5188', 'https://127.0.0.1:5188', 'http://user:pw@127.0.0.1:1']) {
      resetApiBaseUrl();
      stubBridge(url);
      await expect(requestJson('/settings')).rejects.toThrow(/backend adresi/);
    }
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it('recognises loopback backend URLs', () => {
    expect(isLoopbackBackendUrl('http://127.0.0.1:5188')).toBe(true);
    expect(isLoopbackBackendUrl('http://localhost:61000/')).toBe(true);
    expect(isLoopbackBackendUrl('http://127.0.0.1:5188/api?x=1')).toBe(false);
    expect(isLoopbackBackendUrl('not a url')).toBe(false);
  });
});
