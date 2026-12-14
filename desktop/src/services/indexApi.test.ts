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

  it('asks for the graph of a workspace or a folder with only the given options', async () => {
    const fetchMock = vi.fn<typeof fetch>(
      async () => new Response(JSON.stringify({ query: 'ödeme', layers: [], edges: [] }), { status: 200 })
    );
    vi.stubGlobal('fetch', fetchMock);

    const graph = await indexApi.graph(
      { workspaceId: 'ws-1' },
      { query: 'ödeme sistemi', depth: 3, maxNodes: 150, direction: 'both' }
    );
    await indexApi.graph({ workspacePath: '/work/my api' }, { nodeId: 'api:src/a b.ts' });

    expect(graph.query).toBe('ödeme');
    const urls = fetchMock.mock.calls.map(([url, init]) => `${init?.method ?? 'GET'} ${String(url)}`);
    expect(urls).toEqual([
      `GET ${BASE_URL}/index/graph?workspaceId=ws-1&query=${encodeURIComponent('ödeme').replace(/%20/g, '+')}+sistemi&depth=3&maxNodes=150&direction=both`,
      `GET ${BASE_URL}/index/graph?workspacePath=%2Fwork%2Fmy+api&nodeId=api%3Asrc%2Fa+b.ts`
    ]);
  });
});
