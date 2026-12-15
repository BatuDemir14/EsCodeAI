import type { CodeSearchHit, PendingDiffChange, WorkspaceNode, WorkspaceRoot } from '../../types/api';

/**
 * File addresses of the open workspace.
 *
 * With one root a file is its plain relative path, exactly as before. With several roots it is
 * `rootName:relative/path`, the same form the agent and the backend use, so a path can be passed between
 * the explorer, the editor and the chat without translation.
 */
export interface FileLocation {
  root: WorkspaceRoot;
  /** Path relative to `root`; empty for the root folder itself. */
  rel: string;
}

export const isMultiRoot = (roots: readonly WorkspaceRoot[]): boolean => roots.length > 1;

function folderName(path: string): string {
  return (
    path
      .replace(/[/\\]+$/, '')
      .split(/[/\\]/)
      .pop() ?? ''
  );
}

/** The roots to work with: the stored ones, or the single opened folder when no workspace record is known. */
export function effectiveRoots(roots: readonly WorkspaceRoot[], workspacePath: string): WorkspaceRoot[] {
  if (roots.length > 0) return [...roots];
  return workspacePath ? [{ id: '', name: folderName(workspacePath), path: workspacePath }] : [];
}

function findRootByName(roots: readonly WorkspaceRoot[], name: string): WorkspaceRoot | undefined {
  const wanted = name.toLowerCase();
  return roots.find((r) => r.name.toLowerCase() === wanted);
}

const samePath = (a: string, b: string): boolean =>
  a.replace(/[/\\]+$/, '').toLowerCase() === b.replace(/[/\\]+$/, '').toLowerCase();

/** Address of a file of `root`: prefixed with the root name only when several roots are open. */
export function addressOf(roots: readonly WorkspaceRoot[], root: WorkspaceRoot, rel: string): string {
  return isMultiRoot(roots) ? `${root.name}:${rel}` : rel;
}

/**
 * Resolves an address to its root. Throws when no folder is open, or when the address of a multi-root
 * workspace names no open root (a path is never guessed into another project).
 */
export function locate(roots: readonly WorkspaceRoot[], address: string): FileLocation {
  if (roots.length === 0) throw new Error('No workspace folder is open.');
  if (!isMultiRoot(roots)) return { root: roots[0], rel: address };

  const colon = address.indexOf(':');
  const root = colon > 0 ? findRootByName(roots, address.slice(0, colon)) : undefined;
  if (!root) {
    throw new Error(`'${address}' does not name a workspace folder (${roots.map((r) => r.name).join(', ')}).`);
  }
  return { root, rel: address.slice(colon + 1) };
}

/** Like `locate`, but null instead of an error. */
export function tryLocate(roots: readonly WorkspaceRoot[], address: string | null | undefined): FileLocation | null {
  if (!address) return null;
  try {
    return locate(roots, address);
  } catch {
    return null;
  }
}

/** Last path segment of an address, without the root prefix. */
export function fileName(roots: readonly WorkspaceRoot[], address: string): string {
  const rel = tryLocate(roots, address)?.rel ?? address;
  return rel.split('/').pop() ?? rel;
}

/** Address of the file a diff belongs to. The diff itself keeps its root-relative path. */
export function diffAddress(roots: readonly WorkspaceRoot[], diff: PendingDiffChange): string {
  if (!isMultiRoot(roots)) return diff.relativePath;
  const root =
    roots.find((r) => r.id !== '' && r.id === diff.rootId) ??
    (diff.rootName ? findRootByName(roots, diff.rootName) : undefined) ??
    roots.find((r) => samePath(r.path, diff.workspacePath));
  return root ? `${root.name}:${diff.relativePath}` : diff.relativePath;
}

/** Root a diff belongs to, or undefined when it is from a folder that is no longer open. */
export function diffRoot(roots: readonly WorkspaceRoot[], diff: PendingDiffChange): WorkspaceRoot | undefined {
  return (
    roots.find((r) => r.id !== '' && r.id === diff.rootId) ?? roots.find((r) => samePath(r.path, diff.workspacePath))
  );
}

/** Rewrites the root-relative path of each hit to its address (hits come tagged with their root). */
export function addressHits(roots: readonly WorkspaceRoot[], hits: CodeSearchHit[]): CodeSearchHit[] {
  if (!isMultiRoot(roots)) return hits;
  return hits.map((hit) => (hit.rootName ? { ...hit, relativePath: `${hit.rootName}:${hit.relativePath}` } : hit));
}

function addressNode(node: WorkspaceNode, prefix: string): WorkspaceNode {
  return {
    ...node,
    relativePath: `${prefix}${node.relativePath}`,
    children: node.children.map((child) => addressNode(child, prefix))
  };
}

/**
 * Turns the container tree of a multi-root workspace (one child per root, paths relative to their root) into
 * a tree whose paths are addresses. A root node keeps its `rootId` and gets the path `rootName:`.
 */
export function addressTree(container: WorkspaceNode): WorkspaceNode {
  return {
    ...container,
    relativePath: '',
    children: container.children.map((root) => addressNode(root, `${root.name}:`))
  };
}

/** True for the node of a workspace root (or of the single opened folder): it has no row of its own. */
export function isRootNode(node: WorkspaceNode): boolean {
  return node.relativePath === '' || Boolean(node.rootId);
}
