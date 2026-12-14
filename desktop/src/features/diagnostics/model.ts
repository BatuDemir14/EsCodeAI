import type {
  DiagnosticSeverity,
  DiagnosticsSnapshot,
  DiagnosticsStreamEvent,
  FileDiagnostic,
  LanguageServerStatus
} from '../../types/diagnostics';

/** Diagnostics of one root: root-relative path (forward slashes) → diagnostics. Files without any are absent. */
export type RootDiagnostics = Record<string, FileDiagnostic[]>;

export interface DiagnosticsData {
  /** Keyed by the root path as the workspace store knows it. */
  files: Record<string, RootDiagnostics>;
  servers: Record<string, LanguageServerStatus[]>;
}

export interface DiagnosticCounts {
  errors: number;
  warnings: number;
}

const trimPath = (p: string) => p.replace(/[/\\]+$/, '').toLowerCase();

/** The open root path a backend `workspacePath` names (case and trailing separators ignored), if any. */
export function matchRootPath(openRootPaths: readonly string[], workspacePath: string): string | undefined {
  const wanted = trimPath(workspacePath ?? '');
  return openRootPaths.find((p) => trimPath(p) === wanted);
}

/** Root-relative path in the form the editor uses: forward slashes, no leading `./` or slash. */
export function normalizeRel(path: string): string {
  return (path ?? '').replace(/\\/g, '/').replace(/^\.\//, '').replace(/^\/+/, '');
}

function withFile(root: RootDiagnostics | undefined, rel: string, diagnostics: FileDiagnostic[]): RootDiagnostics {
  const next = { ...root };
  if (diagnostics.length > 0) next[rel] = diagnostics;
  else delete next[rel];
  return next;
}

/**
 * Applies one stream event. Events of a folder that is not open are ignored; an empty diagnostics list clears
 * the file. Returns the same object when nothing changed.
 */
export function reduceStreamEvent(
  data: DiagnosticsData,
  evt: DiagnosticsStreamEvent,
  openRootPaths: readonly string[]
): DiagnosticsData {
  const rootPath = matchRootPath(openRootPaths, evt?.workspacePath);
  if (!rootPath) return data;
  if (evt.type === 'diagnostics') {
    const rel = normalizeRel(evt.path);
    if (!rel) return data;
    const diagnostics = Array.isArray(evt.diagnostics) ? evt.diagnostics : [];
    if (diagnostics.length === 0 && !data.files[rootPath]?.[rel]) return data;
    return { ...data, files: { ...data.files, [rootPath]: withFile(data.files[rootPath], rel, diagnostics) } };
  }
  if (evt.type === 'status') {
    return { ...data, servers: { ...data.servers, [rootPath]: Array.isArray(evt.servers) ? evt.servers : [] } };
  }
  return data;
}

/** Replaces the diagnostics of a root with a snapshot. With `onlyPath`, only that file is replaced. */
export function applySnapshot(
  data: DiagnosticsData,
  rootPath: string,
  snapshot: DiagnosticsSnapshot,
  onlyPath?: string
): DiagnosticsData {
  const incoming: RootDiagnostics = {};
  for (const f of snapshot?.files ?? []) {
    const rel = normalizeRel(f.path);
    if (rel && Array.isArray(f.diagnostics) && f.diagnostics.length > 0) incoming[rel] = f.diagnostics;
  }
  if (onlyPath === undefined) return { ...data, files: { ...data.files, [rootPath]: incoming } };
  const rel = normalizeRel(onlyPath);
  return { ...data, files: { ...data.files, [rootPath]: withFile(data.files[rootPath], rel, incoming[rel] ?? []) } };
}

/** Drops everything known about the roots that are not in `keep`. */
export function retainRoots(data: DiagnosticsData, keep: readonly string[]): DiagnosticsData {
  const pick = <T>(rec: Record<string, T>) =>
    Object.fromEntries(Object.entries(rec).filter(([k]) => keep.includes(k))) as Record<string, T>;
  return { files: pick(data.files), servers: pick(data.servers) };
}

export function countDiagnostics(diagnostics: readonly FileDiagnostic[]): DiagnosticCounts {
  let errors = 0;
  let warnings = 0;
  for (const d of diagnostics) {
    if (d.severity === 'error') errors++;
    else if (d.severity === 'warning') warnings++;
  }
  return { errors, warnings };
}

/** Errors and warnings of every file of the given roots (all roots when omitted). */
export function countAll(files: DiagnosticsData['files'], rootPaths?: readonly string[]): DiagnosticCounts {
  const total = { errors: 0, warnings: 0 };
  for (const [rootPath, root] of Object.entries(files)) {
    if (rootPaths && !rootPaths.includes(rootPath)) continue;
    for (const list of Object.values(root)) {
      const c = countDiagnostics(list);
      total.errors += c.errors;
      total.warnings += c.warnings;
    }
  }
  return total;
}

const SEVERITY_RANK: Record<DiagnosticSeverity, number> = { error: 0, warning: 1, information: 2, hint: 3 };

/** Most severe first, then by position. */
export function sortDiagnostics(diagnostics: readonly FileDiagnostic[]): FileDiagnostic[] {
  return [...diagnostics].sort(
    (a, b) =>
      (SEVERITY_RANK[a.severity] ?? 4) - (SEVERITY_RANK[b.severity] ?? 4) || a.line - b.line || a.column - b.column
  );
}

/** Files of a root that have diagnostics, sorted by path. */
export function filesOfRoot(root: RootDiagnostics | undefined): { rel: string; diagnostics: FileDiagnostic[] }[] {
  return Object.entries(root ?? {})
    .filter(([, list]) => list.length > 0)
    .sort(([a], [b]) => a.localeCompare(b))
    .map(([rel, diagnostics]) => ({ rel, diagnostics: sortDiagnostics(diagnostics) }));
}
