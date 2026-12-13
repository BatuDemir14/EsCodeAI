export const BASE_URL = 'http://127.0.0.1:5188/api';

export async function requestJson<T>(path: string, init?: RequestInit): Promise<T> {
  const res = await fetch(`${BASE_URL}${path}`, {
    ...init,
    headers: {
      'Content-Type': 'application/json',
      ...(init?.headers ?? {})
    }
  });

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
