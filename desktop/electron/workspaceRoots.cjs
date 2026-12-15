// Decides which folders the interactive terminal may start in: only roots of workspaces the user has opened
// (the backend's workspace registry), or a folder below one. Kept free of Electron imports for unit tests.
const fs = require('fs');
const path = require('path');

/** Resolves symlinks so a link inside a workspace cannot point the terminal somewhere else. */
function realDirectory(candidate, { realpath = fs.realpathSync.native, stat = fs.statSync } = {}) {
  if (typeof candidate !== 'string' || !candidate.trim() || candidate.includes('\0')) return null;
  if (!path.isAbsolute(candidate)) return null;
  try {
    const real = realpath(candidate);
    return stat(real).isDirectory() ? real : null;
  } catch {
    return null;
  }
}

function isSameOrInside(child, parent, platform) {
  const p = platform === 'win32' ? path.win32 : path.posix;
  const fold = (value) => (platform === 'win32' ? value.toLowerCase() : value);
  const relative = p.relative(fold(parent), fold(child));
  return relative === '' || (!relative.startsWith('..') && !p.isAbsolute(relative));
}

/**
 * Returns the real path of `cwd` when it is an existing directory inside one of `roots`, otherwise null.
 */
function resolveAllowedCwd(cwd, roots, { platform = process.platform, ...io } = {}) {
  const real = realDirectory(cwd, io);
  if (!real) return null;
  for (const root of roots) {
    const realRoot = realDirectory(root, io);
    if (realRoot && isSameOrInside(real, realRoot, platform)) return real;
  }
  return null;
}

/** Root folders from `GET /api/workspaces` and the active folder from `GET /api/settings`. */
function collectRoots(workspaces, settings) {
  const roots = [];
  for (const workspace of Array.isArray(workspaces) ? workspaces : []) {
    for (const root of Array.isArray(workspace && workspace.roots) ? workspace.roots : []) {
      if (root && typeof root.path === 'string' && root.path) roots.push(root.path);
    }
  }
  const active = settings && settings.activeWorkspacePath;
  if (typeof active === 'string' && active) roots.push(active);
  return [...new Set(roots)];
}

/**
 * Asks the backend (with the session token, over loopback) which folders are open.
 * `getJson(path)` resolves to the parsed body or rejects; an unreachable backend means no folder is allowed.
 */
async function fetchWorkspaceRoots(getJson) {
  const [workspaces, settings] = await Promise.all([
    getJson('/api/workspaces').catch(() => []),
    getJson('/api/settings').catch(() => null)
  ]);
  return collectRoots(workspaces, settings);
}

module.exports = { resolveAllowedCwd, collectRoots, fetchWorkspaceRoots };
