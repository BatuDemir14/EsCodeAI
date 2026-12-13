/**
 * The per-launch API session token. The backend rejects every request without it (401).
 *
 * - Electron: the main process generates the token, starts the backend with it and hands it over through the
 *   preload bridge (`window.escodeDesktop.getApiToken`). This is the only source in a packaged build.
 * - Plain browser against the Vite dev server: start the backend with `ESCODE_API_TOKEN=<value>` and the dev
 *   server with `VITE_ESCODE_API_TOKEN=<same value>`. `import.meta.env.DEV` is a compile-time `false` in
 *   production builds, so that branch (and the variable) is removed from the bundle.
 */
let cachedToken: string | null = null;

async function loadToken(): Promise<string> {
  const fromBridge = await window.escodeDesktop?.getApiToken?.();
  if (fromBridge) return fromBridge;
  if (import.meta.env.DEV) return import.meta.env.VITE_ESCODE_API_TOKEN ?? '';
  return '';
}

/** Resolves the token once and reuses it; an empty result is not cached so a later call can try again. */
export async function getApiToken(): Promise<string> {
  if (cachedToken) return cachedToken;
  const token = await loadToken();
  if (token) cachedToken = token;
  return token;
}

/** Test hook: forget the cached token. */
export function resetApiToken(): void {
  cachedToken = null;
}
