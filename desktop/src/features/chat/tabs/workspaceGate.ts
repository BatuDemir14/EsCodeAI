/**
 * Keeps turns of different chat tabs from running on the same workspace folders at the same time (issue #60).
 *
 * The backend lets two turns share a folder (only a checkpoint restore excludes them, see ISessionTurnTracker),
 * but two agents writing the same files at once would interleave their edits and each turn's checkpoint would
 * capture the other's half-done work. So the desktop starts a second turn on a folder that another tab's turn is
 * using only after that turn has ended; turns on other folders run side by side.
 */

/** Folders each running turn uses, by tab id. */
const running = new Map<string, string[]>();

/** Compares folders the way the file systems that ignore case do; a false match only makes a turn wait. */
function normalizeRoot(path: string): string {
  return path.replace(/\\/g, '/').replace(/\/+$/, '').toLowerCase();
}

/** The folders a turn in the given workspace touches: every root, or the single open folder. */
export function turnRoots(workspace: { workspacePath: string; roots: { path: string }[] }): string[] {
  const paths = workspace.roots.length > 0 ? workspace.roots.map((r) => r.path) : [workspace.workspacePath];
  return paths.filter((p) => p.trim().length > 0).map(normalizeRoot);
}

interface OpenWorkspace {
  workspaceId: string;
  workspacePath: string;
}

/** Key a tab's chat is bound to: the stored workspace, or the open folder before it has a record. '' for none. */
export function workspaceKey(workspace: OpenWorkspace): string {
  if (workspace.workspaceId) return `id:${workspace.workspaceId}`;
  return workspace.workspacePath ? `path:${normalizeRoot(workspace.workspacePath)}` : '';
}

/**
 * Whether a tab bound to `key` may run a turn in the open workspace. Either identity counts, so a folder that later
 * gets a workspace record (or a workspace whose first root changes) keeps its tabs.
 */
export function belongsTo(key: string, workspace: OpenWorkspace): boolean {
  if (!key) return true;
  const current = workspaceKey(workspace);
  if (!current) return true;
  return key === current || (!!workspace.workspacePath && key === `path:${normalizeRoot(workspace.workspacePath)}`);
}

/** Id of another tab whose running turn uses one of `roots`, or null when the turn may start. */
export function blockingTab(tabId: string, roots: string[]): string | null {
  for (const [other, otherRoots] of running) {
    if (other !== tabId && otherRoots.some((r) => roots.includes(r))) return other;
  }
  return null;
}

/** Records a starting turn. */
export function claimRoots(tabId: string, roots: string[]): void {
  running.set(tabId, roots);
}

/** Forgets the tab's turn once it has ended. */
export function releaseRoots(tabId: string): void {
  running.delete(tabId);
}

/** Forgets every running turn (for tests, which reset the stores between cases). */
export function resetWorkspaceGate(): void {
  running.clear();
}
