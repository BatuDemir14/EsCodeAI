import { getApiToken } from './apiAuth';

export const BASE_URL = 'http://127.0.0.1:5188/api';

/**
 * The one place that talks to the backend: adds the session token (`Authorization: Bearer ...`) and the JSON
 * content type to every request, streaming ones included. The token only ever travels in this header.
 */
export async function apiFetch(path: string, init?: RequestInit): Promise<Response> {
  const headers = new Headers(init?.headers);
  if (!headers.has('Content-Type')) headers.set('Content-Type', 'application/json');
  const token = await getApiToken();
  if (token) headers.set('Authorization', `Bearer ${token}`);
  return fetch(`${BASE_URL}${path}`, { ...init, headers });
}

export async function requestJson<T>(path: string, init?: RequestInit): Promise<T> {
  const res = await apiFetch(path, init);

  if (!res.ok) {
    let errText = `HTTP ${res.status}`;
    try {
      const errObj = await res.json();
      errText = errObj.error || JSON.stringify(errObj);
    } catch {
      errText = await res.text();
    }
    throw new Error(errText);
  }

  if (res.status === 204) {
    return undefined as T;
  }
  return res.json() as Promise<T>;
}
