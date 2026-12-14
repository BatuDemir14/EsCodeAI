/**
 * Where the backend API is. In Electron the main process chose the port (5188, or another free one when 5188 is
 * taken) and hands the URL over through the preload bridge; a plain browser against the Vite dev server uses the
 * default. The session token is only ever sent to this URL, so a program that sits on 5188 while the app's own
 * backend runs elsewhere never sees it.
 */
export const DEFAULT_API_BASE_URL = 'http://127.0.0.1:5188/api';

let cachedBaseUrl: string | null = null;

/** True for `http://127.0.0.1|localhost:<port>` without credentials, path or query. */
export function isLoopbackBackendUrl(raw: string): boolean {
  try {
    const url = new URL(raw);
    return (
      url.protocol === 'http:' &&
      ['127.0.0.1', 'localhost'].includes(url.hostname) &&
      !url.username &&
      !url.password &&
      (url.pathname === '/' || url.pathname === '') &&
      !url.search
    );
  } catch {
    return false;
  }
}

/** Resolves the API base URL once (`…/api`). In Electron, a missing or non-loopback URL is an error, never 5188. */
export async function getApiBaseUrl(): Promise<string> {
  if (cachedBaseUrl) return cachedBaseUrl;
  const bridge = window.escodeDesktop;
  if (!bridge?.isElectron) return DEFAULT_API_BASE_URL;
  const fromBridge = await bridge.getBackendUrl();
  if (!fromBridge || !isLoopbackBackendUrl(fromBridge)) {
    throw new Error('EsCode backend adresi alınamadı.');
  }
  cachedBaseUrl = `${new URL(fromBridge).origin}/api`;
  return cachedBaseUrl;
}

/** Test hook: forget the cached URL. */
export function resetApiBaseUrl(): void {
  cachedBaseUrl = null;
}
