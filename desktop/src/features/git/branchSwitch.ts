import { create } from 'zustand';

/**
 * A branch switch git refused because local changes would be overwritten. The panel then offers to stash them under a
 * name the user chooses and switch; nothing happens unless the user accepts.
 */
export interface BlockedBranchSwitch {
  rootPath: string;
  from: string;
  to: string;
  createNew: boolean;
  /** Files git named as in the way (may be empty when git did not list them). */
  files: string[];
}

interface BranchSwitchState {
  blocked: BlockedBranchSwitch | null;
  setBlocked: (blocked: BlockedBranchSwitch | null) => void;
}

export const useBranchSwitchStore = create<BranchSwitchState>((set) => ({
  blocked: null,
  setBlocked: (blocked) => set({ blocked })
}));

const BLOCKED_PATTERNS = [
  'would be overwritten by checkout',
  'would be overwritten by switch',
  'commit your changes or stash them',
  'would be removed by checkout'
];

/** True when git refused a checkout only because of local changes (the case a stash solves). */
export function isBlockedByLocalChanges(message: string): boolean {
  const lower = message.toLowerCase();
  return BLOCKED_PATTERNS.some((p) => lower.includes(p));
}

/** The file names git lists (indented lines) in a "would be overwritten" refusal. */
export function blockingFiles(message: string): string[] {
  return message
    .replace(/\r\n/g, '\n')
    .split('\n')
    .filter((line) => /^\s+\S/.test(line))
    .map((line) => line.trim())
    .filter((line) => !/^(please|aborting)/i.test(line));
}

/** Suggested stash name: where the changes came from and when, so the user can find them later. */
export function defaultStashName(from: string, to: string, now: Date = new Date()): string {
  const pad = (n: number) => String(n).padStart(2, '0');
  const stamp = `${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())} ${pad(now.getHours())}:${pad(now.getMinutes())}`;
  return `${from || 'branch'} → ${to} öncesi (${stamp})`;
}
