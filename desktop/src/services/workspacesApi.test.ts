import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { resetApiToken } from './apiAuth';
import { BASE_URL } from './http';
import { workspacesApi } from './workspacesApi';

type FetchMock = ReturnType<typeof vi.fn<typeof fetch>>;

function stubFetch(): FetchMock {
  const mock = vi.fn<typeof fetch>(async () => new Response('{}', { status: 200 }));
  vi.stubGlobal('fetch', mock);
  return mock;
}

function call(mock: FetchMock, index = 0) {
  const [url, init] = mock.mock.calls[index];
  return {
    url: String(url),
    method: init?.method ?? 'GET',
    body: init?.body ? JSON.parse(String(init.body)) : undefined
  };
}

beforeEach(() => {
  resetApiToken();
});

afterEach(() => {
  vi.unstubAllGlobals();
});

describe('workspacesApi', () => {
  it('creates a workspace from folders and manages its roots', async () => {
    const fetchMock = stubFetch();

    await workspacesApi.create(['/work/api', '/work/mobil'], 'shop');
    await workspacesApi.addRoot('ws 1', '/work/web');
    await workspacesApi.removeRoot('ws 1', 'root/2');

    expect(call(fetchMock, 0)).toEqual({
      url: `${BASE_URL}/workspaces`,
      method: 'POST',
      body: { name: 'shop', paths: ['/work/api', '/work/mobil'] }
    });
    expect(call(fetchMock, 1)).toEqual({
      url: `${BASE_URL}/workspaces/ws%201/roots`,
      method: 'POST',
      body: { path: '/work/web' }
    });
    expect(call(fetchMock, 2)).toMatchObject({ url: `${BASE_URL}/workspaces/ws%201/roots/root%2F2`, method: 'DELETE' });
  });

  it('addresses tree, file and search by workspace id and optional root id', async () => {
    const fetchMock = stubFetch();

    await workspacesApi.getTree('ws1');
    await workspacesApi.getTree('ws1', 'r2');
    await workspacesApi.readFile('ws1', 'mobil:src/App.tsx');
    await workspacesApi.writeFile('ws1', 'src/a.cs', 'code', 'r1');
    await workspacesApi.searchCode('ws1', 'Order Controller', 'r2');

    expect(call(fetchMock, 0).url).toBe(`${BASE_URL}/workspace/tree?workspaceId=ws1`);
    expect(call(fetchMock, 1).url).toBe(`${BASE_URL}/workspace/tree?workspaceId=ws1&rootId=r2`);
    expect(call(fetchMock, 2).url).toBe(`${BASE_URL}/workspace/file?workspaceId=ws1&path=mobil%3Asrc%2FApp.tsx`);
    expect(call(fetchMock, 3)).toEqual({
      url: `${BASE_URL}/workspace/file`,
      method: 'PUT',
      body: { workspaceId: 'ws1', rootId: 'r1', path: 'src/a.cs', content: 'code' }
    });
    expect(call(fetchMock, 4).url).toBe(
      `${BASE_URL}/workspace/search?workspaceId=ws1&rootId=r2&query=Order%20Controller`
    );
  });
});
