import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from './apiClient';
import { getApiToken, resetApiToken } from './apiAuth';
import { apiFetch, BASE_URL, requestJson } from './http';
import { resetApiBaseUrl } from './backendUrl';

const TOKEN = 'vitest-session-token-0123456789abcdef0123456789abcdef';

type FetchMock = ReturnType<typeof vi.fn<typeof fetch>>;

function stubFetch(): FetchMock {
  const mock = vi.fn<typeof fetch>(async () => new Response('{}', { status: 200 }));
  vi.stubGlobal('fetch', mock);
  return mock;
}

function stubBridge(getApiToken: () => Promise<string>) {
  window.escodeDesktop = {
    isElectron: true,
    openDirectoryDialog: async () => null,
    getBackendUrl: async () => 'http://127.0.0.1:5188',
    getApiToken
  };
}

function sentHeaders(mock: FetchMock, call = 0): Headers {
  return new Headers(mock.mock.calls[call][1]?.headers);
}

beforeEach(() => {
  resetApiToken();
  resetApiBaseUrl();
});

afterEach(() => {
  delete window.escodeDesktop;
  vi.unstubAllGlobals();
  vi.unstubAllEnvs();
});

describe('apiFetch', () => {
  it('adds the bearer token from the Electron bridge and keeps it out of the URL', async () => {
    const fetchMock = stubFetch();
    stubBridge(async () => TOKEN);

    await requestJson('/settings');

    expect(fetchMock.mock.calls[0][0]).toBe(`${BASE_URL}/settings`);
    expect(sentHeaders(fetchMock).get('Authorization')).toBe(`Bearer ${TOKEN}`);
    expect(sentHeaders(fetchMock).get('Content-Type')).toBe('application/json');
    expect(String(fetchMock.mock.calls[0][0])).not.toContain(TOKEN);
  });

  it('asks the bridge once and reuses the token', async () => {
    const fetchMock = stubFetch();
    const bridge = vi.fn(async () => TOKEN);
    stubBridge(bridge);

    await requestJson('/settings');
    await requestJson('/modes');

    expect(bridge).toHaveBeenCalledTimes(1);
    expect(sentHeaders(fetchMock, 1).get('Authorization')).toBe(`Bearer ${TOKEN}`);
  });

  it('keeps caller headers, method, body and abort signal', async () => {
    const fetchMock = stubFetch();
    stubBridge(async () => TOKEN);
    const controller = new AbortController();

    await apiFetch('/terminal/stream', {
      method: 'POST',
      body: '{"a":1}',
      signal: controller.signal,
      headers: { 'X-Test': '1' }
    });

    const init = fetchMock.mock.calls[0][1];
    expect(init?.method).toBe('POST');
    expect(init?.body).toBe('{"a":1}');
    expect(init?.signal).toBe(controller.signal);
    expect(sentHeaders(fetchMock).get('X-Test')).toBe('1');
    expect(sentHeaders(fetchMock).get('Authorization')).toBe(`Bearer ${TOKEN}`);
  });

  it('uses VITE_ESCODE_API_TOKEN on the dev server when there is no Electron bridge', async () => {
    const fetchMock = stubFetch();
    vi.stubEnv('VITE_ESCODE_API_TOKEN', TOKEN);

    await requestJson('/settings');

    expect(sentHeaders(fetchMock).get('Authorization')).toBe(`Bearer ${TOKEN}`);
  });

  it('sends no Authorization header when no token is available, and retries the lookup next time', async () => {
    const fetchMock = stubFetch();

    await requestJson('/settings');
    expect(sentHeaders(fetchMock).has('Authorization')).toBe(false);
    expect(await getApiToken()).toBe('');

    stubBridge(async () => TOKEN);
    await requestJson('/settings');
    expect(sentHeaders(fetchMock, 1).get('Authorization')).toBe(`Bearer ${TOKEN}`);
  });

  it('surfaces the backend error message of a 401', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => new Response('{"error":"Missing or invalid API session token."}', { status: 401 }))
    );

    await expect(requestJson('/settings')).rejects.toThrow('Missing or invalid API session token.');
  });
});

describe('apiClient', () => {
  it('sends the Authorization header on every request of every endpoint, streaming included', async () => {
    const fetchMock = stubFetch();
    stubBridge(async () => TOKEN);
    const names = Object.keys(apiClient) as (keyof typeof apiClient)[];
    expect(names.length).toBeGreaterThan(30);

    const silent: string[] = [];
    for (const name of names) {
      const before = fetchMock.mock.calls.length;
      const call = apiClient[name] as (...args: unknown[]) => Promise<unknown>;
      // Endpoint wrappers only build a URL and a body, so placeholder arguments are enough to make them call fetch.
      await call({ id: 'x' }, 'b', () => undefined).catch(() => undefined);
      if (fetchMock.mock.calls.length === before) silent.push(name);
    }

    expect(silent).toEqual([]);
    expect(names).toContain('streamTerminal');
    expect(names).toContain('streamChatTurn');
    fetchMock.mock.calls.forEach(([url, init]) => {
      expect(new Headers(init?.headers).get('Authorization'), String(url)).toBe(`Bearer ${TOKEN}`);
      expect(String(url)).not.toContain(TOKEN);
    });
  });
});
