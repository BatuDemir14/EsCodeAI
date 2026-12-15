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

  it('streams a graph question: events in order, the final response returned, the abort signal passed on', async () => {
    const sse =
      'data: {"type":"context","handles":{"N1":"ws:src/a.ts"},"modelId":"gemini"}\n\n' +
      'data: {"type":"delta","text":"## Ö"}\n\ndata: {"type":"delta","text":"zet"}\n\n' +
      'data: {"type":"done","response":{"status":"ok","answer":null}}\n\n';
    const fetchMock = vi.fn<typeof fetch>(async () => new Response(sse, { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);
    const controller = new AbortController();
    const events: string[] = [];

    const response = await indexApi.askStream(
      { workspacePath: '/w' },
      { question: 'Ne?', query: 'a' },
      (e) => events.push(e.type === 'delta' ? `delta:${e.text}` : e.type),
      controller.signal
    );

    expect(events).toEqual(['context', 'delta:## Ö', 'delta:zet', 'done']);
    expect(response.status).toBe('ok');
    const [url, init] = fetchMock.mock.calls[0];
    expect(String(url)).toBe(`${BASE_URL}/index/graph/ask/stream`);
    expect(init?.signal).toBe(controller.signal);
    expect(JSON.parse(String(init?.body))).toEqual({ workspacePath: '/w', question: 'Ne?', query: 'a' });
  });

  it('fails a stream that ends without a final response', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn<typeof fetch>(async () => new Response('data: {"type":"delta","text":"x"}\n\n'))
    );

    await expect(indexApi.askStream({ workspacePath: '/w' }, { question: 'Ne?' }, () => undefined)).rejects.toThrow(
      'Yanıt akışı tamamlanmadan kesildi.'
    );
  });
});
