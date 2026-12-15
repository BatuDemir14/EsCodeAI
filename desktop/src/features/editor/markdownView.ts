import { create } from 'zustand';
import { isMarkdownPath, isPlanPath } from './language';

/** How an open Markdown file is shown: rendered (`preview`) or as editable text in Monaco (`source`). */
export type MarkdownViewMode = 'preview' | 'source';

interface MarkdownViewState {
  /** Choices the user made per open file; files without one use {@link defaultMarkdownViewMode}. */
  modes: Record<string, MarkdownViewMode>;
  setMode: (path: string, mode: MarkdownViewMode) => void;
}

export const useMarkdownViewStore = create<MarkdownViewState>((set) => ({
  modes: {},
  setMode: (path, mode) => set((s) => ({ modes: { ...s.modes, [path]: mode } }))
}));

/** `api:plans/x.md` (an address in a multi-root workspace) -> `plans/x.md`; a drive letter path is kept. */
const ROOT_PREFIX = /^[^:/\\]+:(?![/\\])/;

/** Agent plans open rendered, like a document to read and approve; other Markdown files open as source. */
export function defaultMarkdownViewMode(path: string): MarkdownViewMode {
  return isPlanPath(path.replace(ROOT_PREFIX, '')) ? 'preview' : 'source';
}

/** View mode of a file: null for non-Markdown files, else the user's choice or the default. */
export function markdownViewModeOf(path: string, modes: Record<string, MarkdownViewMode>): MarkdownViewMode | null {
  if (!isMarkdownPath(path)) return null;
  return modes[path] ?? defaultMarkdownViewMode(path);
}

/** Hook form of {@link markdownViewModeOf} for the active file (null when there is none). */
export function useMarkdownViewMode(path: string | undefined): MarkdownViewMode | null {
  return useMarkdownViewStore((s) => (path ? markdownViewModeOf(path, s.modes) : null));
}
