/** Workspace checkpoints: see `/api/chat/sessions/{id}/checkpoints`. */

export interface CheckpointRoot {
  rootId?: string | null;
  rootName: string;
  rootPath: string;
  commitHash: string;
  fileCount: number;
}

export interface Checkpoint {
  id: string;
  sessionId: string;
  /** The user message the snapshot was taken before. */
  messageId: string;
  /** 'turn': before a user message. 'pre-restore': the state right before a restore (used to undo it). */
  kind: 'turn' | 'pre-restore';
  createdAtUtc: string;
  fileCount: number;
  roots: CheckpointRoot[];
}

export interface CheckpointList {
  available: boolean;
  unavailableReason?: string | null;
  checkpoints: Checkpoint[];
}

export type CheckpointChange = 'modify' | 'delete' | 'recreate';

export interface CheckpointFileChange {
  /** Relative to its root, forward slashes. */
  path: string;
  change: CheckpointChange;
}

export interface CheckpointSkippedFile {
  path: string;
  reason: string;
}

export interface CheckpointRootChanges {
  rootName: string;
  rootPath: string;
  files: CheckpointFileChange[];
  skipped: CheckpointSkippedFile[];
}

/** What a restore started now would do; computed by the backend from the real difference. */
export interface CheckpointPreview {
  checkpoint: Checkpoint;
  roots: CheckpointRootChanges[];
  messagesToDelete: number;
  pendingDiffsToCancel: number;
  chatRestoreAvailable: boolean;
}

export type CheckpointRestoreMode = 'files' | 'filesAndChat';

export type CheckpointOutcome =
  'Ok' | 'NotFound' | 'Busy' | 'Unavailable' | 'RolledBack' | 'PartiallyRestored' | 'Failed';

export interface CheckpointRestoreResult {
  status: CheckpointOutcome;
  message?: string | null;
  roots?: CheckpointRootChanges[] | null;
  /** Restoring this checkpoint undoes the restore; null when no file changed. */
  undoCheckpointId?: string | null;
  deletedMessageIds?: string[] | null;
  restoredPrompt?: string | null;
  cancelledDiffIds?: string[] | null;
}
