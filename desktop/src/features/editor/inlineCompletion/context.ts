import type { InlineCompletionSnippet } from '../../../types/completion';
import { isBlockedPath } from './rules';

export const PREFIX_LINES = 150;
export const SUFFIX_LINES = 50;
export const MAX_SNIPPETS = 2;
const SNIPPET_LINES = 30;
const SNIPPET_CHARS = 1000;

export interface CursorWindow {
  /** First line of the prefix (1-based). */
  startLine: number;
  /** Last line of the suffix (1-based). */
  endLine: number;
}

/** The lines sent around the cursor: the last 150 before it (cursor line included) and the next 50. */
export function cursorWindow(cursorLine: number, lineCount: number): CursorWindow {
  return {
    startLine: Math.max(1, cursorLine - PREFIX_LINES + 1),
    endLine: Math.min(lineCount, cursorLine + SUFFIX_LINES)
  };
}

/** Short excerpts (first lines) of other open tabs; secret files and the current file are left out. */
export function openTabSnippets(
  files: ReadonlyArray<{ relativePath: string; content: string }>,
  currentPath: string
): InlineCompletionSnippet[] {
  return files
    .filter((f) => f.relativePath !== currentPath && !isBlockedPath(f.relativePath) && !f.content.includes('\0'))
    .slice(0, MAX_SNIPPETS)
    .map((f) => ({
      filePath: f.relativePath,
      content: f.content.split('\n').slice(0, SNIPPET_LINES).join('\n').slice(0, SNIPPET_CHARS)
    }))
    .filter((s) => s.content.trim().length > 0);
}
