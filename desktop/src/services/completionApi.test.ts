import { afterEach, describe, expect, it, vi } from 'vitest';
import { completionApi } from './completionApi';
import { BASE_URL } from './http';

afterEach(() => vi.unstubAllGlobals());

describe('completionApi', () => {
  it('posts the context and passes the abort signal to fetch', async () => {
    const fetchMock = vi.fn<typeof fetch>(
      async () => new Response(JSON.stringify({ completion: 'x', status: 'ok' }), { status: 200 })
    );
    vi.stubGlobal('fetch', fetchMock);
    const abort = new AbortController();

    const res = await completionApi.requestInlineCompletion(
      { filePath: 'a.ts', prefix: 'p', suffix: 's' },
      abort.signal
    );

    expect(res).toEqual({ completion: 'x', status: 'ok' });
    const [url, init] = fetchMock.mock.calls[0];
    expect(url).toBe(`${BASE_URL}/completion/inline`);
    expect(init?.method).toBe('POST');
    expect(init?.signal).toBe(abort.signal);
    expect(JSON.parse(String(init?.body))).toEqual({ filePath: 'a.ts', prefix: 'p', suffix: 's' });
  });
});
