/** Outcome of one code index run. `processedFiles` counts only files whose content changed. */
export interface CodeIndexRun {
  scannedFiles: number;
  processedFiles: number;
  removedFiles: number;
  elapsedMs: number;
}

export type CodeIndexState = 'none' | 'queued' | 'indexing' | 'ready' | 'failed';

/** Code index of one workspace root. The index is stored in the app data folder, never in the project. */
export interface CodeIndexStatus {
  rootId: string;
  rootName: string;
  rootPath: string;
  exists: boolean;
  state: CodeIndexState;
  fileCount: number;
  symbolCount: number;
  edgeCount: number;
  lastUpdatedUtc: string | null;
  /** Only meaningful while `state` is `indexing`. */
  progressProcessed: number;
  progressTotal: number;
  error: string | null;
  warning: string | null;
  lastRun: CodeIndexRun | null;
}
