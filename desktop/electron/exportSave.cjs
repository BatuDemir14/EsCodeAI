// Saving a session export (issue #59). The page hands over the already redacted texts; the main process shows the
// save dialog, so the page never chooses a path, and writes only the file the user picked after validating it.
// Kept free of Electron imports so it can be unit tested.
const path = require('path');
const fs = require('fs');

const CHANNEL = 'export:saveSession';
const MAX_EXPORT_BYTES = 50 * 1024 * 1024;
const FORMATS = { '.json': 'json', '.md': 'markdown' };

/** A file name without path parts or odd characters; falls back to a fixed name. */
function sanitizeBaseName(name) {
  const cleaned = String(name || '')
    .replace(/[^A-Za-z0-9._-]/g, '-')
    .replace(/^[.-]+/, '')
    .slice(0, 80);
  return cleaned || 'escode-oturum';
}

/** The request as the page sent it, or null when it is not two strings under the size limit. */
function validateExportRequest(request) {
  if (!request || typeof request !== 'object') return null;
  const { fileBaseName, json, markdown } = request;
  if (typeof json !== 'string' || typeof markdown !== 'string') return null;
  if (Buffer.byteLength(json, 'utf8') > MAX_EXPORT_BYTES || Buffer.byteLength(markdown, 'utf8') > MAX_EXPORT_BYTES) {
    return null;
  }
  return { fileBaseName: sanitizeBaseName(fileBaseName), json, markdown };
}

function isInside(child, parent) {
  const rel = path.relative(parent, child);
  return rel === '' || (!!rel && !rel.startsWith('..') && !path.isAbsolute(rel));
}

/**
 * Checks the path the save dialog returned: absolute, a .json or .md file, its folder exists, it is not a link or a
 * folder, and it is not inside the app's own data folders (the database and keys live there).
 * Returns { target, format } or null.
 */
function resolveExportTarget(filePath, forbiddenDirs, fsImpl = fs) {
  if (typeof filePath !== 'string' || !path.isAbsolute(filePath)) return null;
  const target = path.resolve(filePath);
  const format = FORMATS[path.extname(target).toLowerCase()];
  if (!format) return null;
  let parent;
  try {
    parent = fsImpl.realpathSync(path.dirname(target));
  } catch {
    return null;
  }
  const real = path.join(parent, path.basename(target));
  for (const dir of forbiddenDirs.filter(Boolean)) {
    let forbidden = path.resolve(dir);
    try {
      forbidden = fsImpl.realpathSync(forbidden);
    } catch {
      // A folder that does not exist yet still may not be written to.
    }
    if (isInside(real, forbidden)) return null;
  }
  try {
    const stat = fsImpl.lstatSync(real);
    if (stat.isSymbolicLink() || !stat.isFile()) return null;
  } catch {
    // Does not exist yet: fine.
  }
  return { target: real, format };
}

/** Registers the one IPC call the export needs. */
function registerExportIpc({ ipcMain, dialog, getWindow, isTrustedSender, forbiddenDirs, fsImpl = fs }) {
  ipcMain.handle(CHANNEL, async (event, request) => {
    if (!isTrustedSender(event)) throw new Error('Export is not available to this page.');
    const valid = validateExportRequest(request);
    if (!valid) throw new Error('Geçersiz dışa aktarma isteği.');
    const result = await dialog.showSaveDialog(getWindow(), {
      title: 'Oturumu dışa aktar',
      defaultPath: `${valid.fileBaseName}.json`,
      filters: [
        { name: 'JSON (makine tarafından okunur)', extensions: ['json'] },
        { name: 'Markdown özeti', extensions: ['md'] }
      ]
    });
    if (result.canceled || !result.filePath) return null;
    const resolved = resolveExportTarget(result.filePath, forbiddenDirs(), fsImpl);
    if (!resolved)
      throw new Error('Bu konuma kaydedilemez: .json ya da .md uzantılı, uygulama verisi dışında bir dosya seçin.');
    fsImpl.writeFileSync(resolved.target, resolved.format === 'json' ? valid.json : valid.markdown, {
      encoding: 'utf8',
      mode: 0o600
    });
    return resolved.target;
  });
}

module.exports = {
  CHANNEL,
  MAX_EXPORT_BYTES,
  sanitizeBaseName,
  validateExportRequest,
  resolveExportTarget,
  registerExportIpc
};
