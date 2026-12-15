import type { PendingTerminalApproval } from './api';

/** One protection rule that stopped an agent action (issue #52). */
export interface GuardRuleHit {
  /** Stable code, e.g. `manifest-change`, `terminal-delete`, `sql-forbidden`. */
  rule: string;
  /** What the rule protects, in Turkish. */
  text: string;
  /** What exactly triggered it (changed field, command, SQL statement). */
  details: string[];
}

/** Why a guarded approval (`edit`, `delete`, or a terminal command with database details) was asked for. */
export interface ApprovalGuardInfo {
  rules: GuardRuleHit[];
  /** For an edit: removed (`-`) and added (`+`) lines. */
  changedLines: string[];
  /** For an edit: the file's workspace address. */
  path?: string | null;
  /** Prominent warning (recursive/wildcard deletion, UPDATE without WHERE, large deletion). */
  warning?: string | null;
}

/** A pending approval as the stream sends it, including the guard details of issue #52. */
export type GuardedApproval = PendingTerminalApproval & { guard?: ApprovalGuardInfo | null };
