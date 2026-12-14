// Where the desktop app keeps its own files. Kept free of Electron imports so it can be unit tested.
const path = require('path');

const DATA_DIR_ENV = 'ESCODE_DATA_DIR';

/**
 * Electron's own profile (preferences, Chromium caches, logs) normally lives in the per-user app folder chosen by
 * Electron. When ESCODE_DATA_DIR moves the backend's data (database, indexes, keys) somewhere else, Electron's
 * profile goes into `<ESCODE_DATA_DIR>/desktop` too, so one directory holds everything (portable setups, tests).
 * Returns null to keep Electron's default.
 */
function userDataOverride(env) {
  const raw = (env[DATA_DIR_ENV] || '').trim();
  if (!raw) return null;
  if (!path.isAbsolute(raw)) throw new Error(`${DATA_DIR_ENV} must be an absolute path, got: ${raw}`);
  return path.join(path.resolve(raw), 'desktop');
}

module.exports = { DATA_DIR_ENV, userDataOverride };
