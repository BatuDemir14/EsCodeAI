import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { resetApiToken } from './apiAuth';
import { BASE_URL } from './http';
import { indexApi } from './indexApi';

beforeEach(() => {
  resetApiToken();
});

afterEach(() => {
  vi.unstubAllGlobals();
});

describe('indexApi', () => {
  it('targets one project folder and unwraps its status', async () => {
    const fetchMock = vi.fn<typeof fetch>(
      async () => new Response(JSON.stringify([{ rootPath: '/work/my api', state: 'ready' }]), { status: 200 })
    );
    vi.stubGlobal('fetch', fetchMock);

    const status = await indexApi.status('/work/my api');
    await indexApi.build('/work/my api', true);
    await indexApi.remove('/work/my api');

    expect(status.state).toBe('ready');
    const calls = fetchMock.mock.calls.map(([url, init]) => ({
      url: String(url),
      method: init?.method ?? 'GET',
      body: init?.body ? JSON.parse(String(init.body)) : undefined
    }));
    expect(calls).toEqual([
      { url: `${BASE_URL}/index/status?workspacePath=%2Fwork%2Fmy%20api`, method: 'GET', body: undefined },
      { url: `${BASE_URL}/index/build`, method: 'POST', body: { workspacePath: '/work/my api', force: true } },
      { url: `${BASE_URL}/index?workspacePath=%2Fwork%2Fmy%20api`, method: 'DELETE', body: undefined }
    ]);
  });
});
