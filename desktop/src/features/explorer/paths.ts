import type { WorkspaceNode } from '../../types/api';

const EDGE_SLASHES = /^[\\/]+|[\\/]+$/g;

/** Strips leading / trailing slashes a user may type into an inline name input. */
export function cleanEntryName(name: string): string {
  return name.replace(EDGE_SLASHES, '');
}

export function joinRelativePath(parentDirRel: string, name: string): string {
  return parentDirRel ? `${parentDirRel}/${name}` : name;
}

export function parentDirOf(relativePath: string): string {
  const idx = relativePath.lastIndexOf('/');
  return idx >= 0 ? relativePath.slice(0, idx) : '';
}

/** Folder that new entries should be created in when `node` is selected. */
export function targetFolderForNode(node: WorkspaceNode): string {
  return node.isDirectory ? node.relativePath : parentDirOf(node.relativePath);
}

/** New relative path after renaming the last segment; null when the name is empty or unchanged. */
export function renamedPath(oldRel: string, newName: string): string | null {
  const clean = cleanEntryName(newName);
  if (!clean) return null;
  const next = joinRelativePath(parentDirOf(oldRel), clean);
  return next === oldRel ? null : next;
}
