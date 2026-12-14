// Desktop-only preferences (not backend settings): a small JSON file in Electron's user-data folder.
// Kept free of Electron imports so it can be unit tested.
const fs = require('fs');
const path = require('path');

const FILE_NAME = 'desktop-preferences.json';
const DEFAULTS = Object.freeze({ updatesEnabled: true });

function createPreferencesStore(directory, { fsImpl = fs } = {}) {
  const file = path.join(directory, FILE_NAME);

  function read() {
    try {
      const parsed = JSON.parse(fsImpl.readFileSync(file, 'utf8'));
      return {
        updatesEnabled: typeof parsed.updatesEnabled === 'boolean' ? parsed.updatesEnabled : DEFAULTS.updatesEnabled
      };
    } catch {
      return { ...DEFAULTS };
    }
  }

  function write(patch) {
    const next = { ...read(), ...patch };
    fsImpl.mkdirSync(directory, { recursive: true });
    const temp = `${file}.tmp`;
    fsImpl.writeFileSync(temp, JSON.stringify(next, null, 2), { mode: 0o600 });
    fsImpl.renameSync(temp, file);
    return next;
  }

  return { file, read, write };
}

module.exports = { createPreferencesStore, PREFERENCES_FILE_NAME: FILE_NAME, DEFAULT_PREFERENCES: DEFAULTS };
