import type { HookEvent, HookSource } from './hooks';

/** Where a skill comes from: stored in the app (`user`) or a `SKILL.md` file of the open project (`workspace`). */
export interface SkillOrigin {
  source?: 'user' | 'workspace';
  /** Workspace-relative path of the SKILL.md (first root); null for stored skills. */
  filePath?: string | null;
}

/** Body of `POST /api/hooks/entries`: adds a hook, or replaces the one with `replaceKey`. */
export interface HookEntrySave {
  source: HookSource;
  workspaceRoot?: string | null;
  replaceKey?: string | null;
  event: HookEvent;
  matcher?: string | null;
  command: string;
  args?: string[] | null;
  shell?: boolean;
  cwd?: string | null;
  timeoutSeconds?: number | null;
  env?: Record<string, string> | null;
}

export interface HookEntrySaved {
  key: string;
  /** True for a project hook file: its hooks stay off until the changed file is approved again. */
  needsApproval: boolean;
}
