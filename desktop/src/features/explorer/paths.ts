import type { WorkspaceNode } from '../../types/api';

const EDGE_SLASHES = /^[\\/]+|[\\/]+$/g;

/**
 * Path helpers of the explorer. `multiRoot` says that paths are `rootName:relative/path` addresses, where
 * the folder of a root is `rootName:`; without it a path is a plain relative path and `''` is the folder.
 */

/** Strips leading / trailing slashes a user may type into an inline name input. */
export function cleanEntryName(name: string): string {
  return name.replace(EDGE_SLASHES, '');
}

/** `rootName:` of an address, or '' when the text has no root prefix. */
function rootPrefix(path: string): string {
  const colon = path.indexOf(':');
  return colon > 0 && !path.slice(0, colon).includes('/') ? path.slice(0, colon + 1) : '';
}

export function joinRelativePath(parentDirRel: string, name: string, multiRoot = false): string {
  if (!parentDirRel) return name;
  if (multiRoot && rootPrefix(parentDirRel) === parentDirRel) return `${parentDirRel}${name}`;
  return `${parentDirRel}/${name}`;
}

export function parentDirOf(relativePath: string, multiRoot = false): string {
  const idx = relativePath.lastIndexOf('/');
  if (idx >= 0) return relativePath.slice(0, idx);
  return multiRoot ? rootPrefix(relativePath) : '';
}

/** Folder that new entries should be created in when `node` is selected. */
export function targetFolderForNode(node: WorkspaceNode, multiRoot = false): string {
  return node.isDirectory ? node.relativePath : parentDirOf(node.relativePath, multiRoot);
}

/** New relative path after renaming the last segment; null when the name is empty or unchanged. */
export function renamedPath(oldRel: string, newName: string, multiRoot = false): string | null {
  const clean = cleanEntryName(newName);
  if (!clean) return null;
  const next = joinRelativePath(parentDirOf(oldRel, multiRoot), clean, multiRoot);
  return next === oldRel ? null : next;
}
