// Session-token helpers for the Electron main process. Kept free of Electron imports so they can be unit tested.
const crypto = require('crypto');
const { pathToFileURL } = require('url');

/** Environment variable that carries the per-launch API token to the backend (and from a launcher script to us). */
const TOKEN_ENV = 'ESCODE_API_TOKEN';
const MIN_TOKEN_LENGTH = 32;

/**
 * The token for this launch: the one a launcher script already put in the environment (it started the backend
 * with the same value), otherwise 32 fresh random bytes. Never written to disk, a URL or a log.
 */
function resolveSessionToken(env) {
  const supplied = (env[TOKEN_ENV] || '').trim();
  if (!supplied) return crypto.randomBytes(32).toString('hex');
  if (supplied.length < MIN_TOKEN_LENGTH) {
    throw new Error(`${TOKEN_ENV} must be at least ${MIN_TOKEN_LENGTH} characters of random data.`);
  }
  return supplied;
}

/** Environment for the backend child process: the parent's, plus the token. */
function backendEnv(env, token) {
  return { ...env, [TOKEN_ENV]: token };
}

/**
 * Only the app's own page may read the token: the packaged index.html, or the Vite dev server when the app is
 * not packaged. A window that was navigated anywhere else gets nothing.
 */
function isTrustedRendererUrl(rawUrl, { distIndexPath, devServerOrigins, isPackaged }) {
  let url;
  try {
    url = new URL(rawUrl);
  } catch {
    return false;
  }
  if (url.protocol === 'file:') {
    return url.pathname === pathToFileURL(distIndexPath).pathname;
  }
  return !isPackaged && devServerOrigins.includes(url.origin);
}

/** The token is only ever sent to a backend on this machine. */
function isLoopbackHttpUrl(rawUrl) {
  try {
    const url = new URL(rawUrl);
    return url.protocol === 'http:' && ['127.0.0.1', 'localhost', '[::1]'].includes(url.hostname);
  } catch {
    return false;
  }
}

module.exports = {
  isLoopbackHttpUrl,
  TOKEN_ENV,
  MIN_TOKEN_LENGTH,
  resolveSessionToken,
  backendEnv,
  isTrustedRendererUrl
};
