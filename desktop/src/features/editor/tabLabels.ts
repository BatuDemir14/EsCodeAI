import { isMultiRoot, tryLocate } from '../explorer/roots';
import type { WorkspaceRoot } from '../../types/api';

export interface TabLabel {
  /** File name shown on the tab. */
  name: string;
  /** Root name shown next to it when another open tab has the same file name; otherwise null. */
  rootName: string | null;
}

/**
 * Labels for the open tabs, keyed by tab path. In a multi-root workspace two open files with the same name
 * (for example `README.md` of two projects) also show which root they belong to.
 */
export function tabLabels(paths: readonly string[], roots: readonly WorkspaceRoot[]): Map<string, TabLabel> {
  const multi = isMultiRoot(roots);
  const parts = paths.map((path) => {
    const loc = multi ? tryLocate(roots, path) : null;
    const rel = loc?.rel ?? path;
    return { path, name: rel.split('/').pop() ?? rel, rootName: loc?.root.name ?? null };
  });

  const counts = new Map<string, number>();
  for (const p of parts) counts.set(p.name, (counts.get(p.name) ?? 0) + 1);

  return new Map(
    parts.map((p) => [p.path, { name: p.name, rootName: (counts.get(p.name) ?? 0) > 1 ? p.rootName : null }])
  );
}
