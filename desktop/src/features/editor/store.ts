import { create } from 'zustand';
import { apiClient } from '../../services/apiClient';
import { errorMessage } from '../../shared/helpers/errors';
import { showToast } from '../../shared/stores/toastStore';
import type { PendingDiffChange } from '../../types/api';
import { useWorkspaceStore } from '../explorer/store';
import { useSettingsStore } from '../settings/store';
import { detectLanguage } from './language';
import type { DiffView, InlineEditResult, JumpToLine, OpenEditorFile } from './types';

const ws = () => useWorkspaceStore.getState().workspacePath;
const refresh = () => useWorkspaceStore.getState().refresh();

export interface EditorState {
  openFiles: OpenEditorFile[];
  activeFilePath: string | null;
  jumpToLine: JumpToLine | null;
  selectedCode: string;
  activeDiffView: DiffView | null;
  pendingDiffs: PendingDiffChange[];

  /** Opens (or focuses) a file tab and optionally jumps to a line. */
  openFile: (relativePath: string, lineNumber?: number) => Promise<void>;
  selectTab: (path: string) => void;
  closeTab: (path: string) => void;
  changeFileContent: (path: string, content: string) => void;
  saveFile: (relativePath: string) => Promise<void>;
  setSelectedCode: (code: string) => void;
  showDiffView: (view: DiffView) => void;
  closeDiffView: () => void;
  inspectPendingDiff: (diff: PendingDiffChange) => void;
  acceptDiff: (id: string) => Promise<void>;
  rejectDiff: (id: string) => Promise<void>;
  acceptAllDiffs: () => Promise<void>;
  rejectAllDiffs: () => Promise<void>;
  applyCodeBlock: (code: string) => void;
  runInlineEdit: (instruction: string, snippet: string) => Promise<InlineEditResult | null>;
  reloadCleanFilesFromDisk: (workspacePath: string) => Promise<void>;
  /** Drops tabs for a deleted path (file or everything under a folder). */
  forgetPath: (relativePath: string) => void;
  renameOpenFile: (oldRelativePath: string, newRelativePath: string) => void;
  resetForWorkspace: () => void;
}

export const useEditorStore = create<EditorState>((set, get) => ({
  openFiles: [],
  activeFilePath: null,
  jumpToLine: null,
  selectedCode: '',
  activeDiffView: null,
  pendingDiffs: [],

  openFile: async (relativePath, lineNumber) => {
    const workspacePath = ws();
    if (!workspacePath) return;
    set({ activeDiffView: null });
    const jump = () => {
      if (lineNumber && lineNumber > 0) {
        set({ jumpToLine: { path: relativePath, line: lineNumber, seq: Date.now() } });
      }
    };
    if (get().openFiles.some((f) => f.relativePath === relativePath)) {
      set({ activeFilePath: relativePath });
      jump();
      return;
    }
    try {
      const res = await apiClient.readFile(workspacePath, relativePath);
      set((s) => ({
        openFiles: [...s.openFiles, { relativePath, content: res.content, savedContent: res.content }],
        activeFilePath: relativePath
      }));
      jump();
    } catch (err: unknown) {
      showToast(errorMessage(err));
    }
  },

  selectTab: (path) => set({ activeFilePath: path }),

  closeTab: (path) =>
    set((s) => {
      const openFiles = s.openFiles.filter((f) => f.relativePath !== path);
      if (s.activeFilePath !== path) return { openFiles };
      return {
        openFiles,
        activeFilePath: openFiles.length > 0 ? openFiles[openFiles.length - 1].relativePath : null
      };
    }),

  changeFileContent: (path, content) =>
    set((s) => ({ openFiles: s.openFiles.map((f) => (f.relativePath === path ? { ...f, content } : f)) })),

  saveFile: async (relativePath) => {
    const workspacePath = ws();
    const file = get().openFiles.find((f) => f.relativePath === relativePath);
    if (!file || !workspacePath) return;
    await apiClient.writeFile(workspacePath, relativePath, file.content);
    set((s) => ({
      openFiles: s.openFiles.map((f) => (f.relativePath === relativePath ? { ...f, savedContent: f.content } : f))
    }));
    await refresh();
    showToast(`Saved ${relativePath}`);
  },

  setSelectedCode: (selectedCode) => set({ selectedCode }),
  showDiffView: (activeDiffView) => set({ activeDiffView }),
  closeDiffView: () => set({ activeDiffView: null }),

  inspectPendingDiff: (diff) =>
    set({
      activeDiffView: {
        title: `${diff.relativePath} (+${diff.addedLines} / -${diff.removedLines})`,
        original: diff.originalContent,
        modified: diff.proposedContent,
        language: detectLanguage(diff.relativePath),
        pendingDiffId: diff.status === 0 ? diff.id : undefined
      }
    }),

  acceptDiff: async (id) => {
    try {
      const accepted = await apiClient.acceptDiff(id);
      if (get().activeDiffView?.pendingDiffId === id) set({ activeDiffView: null });
      await refresh();
      showToast(`Accepted changes in ${accepted.relativePath}`);
    } catch (err: unknown) {
      showToast(errorMessage(err));
    }
  },

  rejectDiff: async (id) => {
    try {
      const rejected = await apiClient.rejectDiff(id);
      if (get().activeDiffView?.pendingDiffId === id) set({ activeDiffView: null });
      set((s) => ({ openFiles: s.openFiles.filter((f) => f.relativePath !== rejected.relativePath) }));
      await refresh();
      showToast(`Reverted ${rejected.relativePath} to checkpoint`);
    } catch (err: unknown) {
      showToast(errorMessage(err));
    }
  },

  acceptAllDiffs: async () => {
    const res = await apiClient.acceptAllDiffs(ws());
    set({ activeDiffView: null });
    await refresh();
    showToast(`Accepted ${res.count} file diff(s)`);
  },

  rejectAllDiffs: async () => {
    const res = await apiClient.rejectAllDiffs(ws());
    set({ activeDiffView: null });
    await refresh();
    showToast(`Reverted ${res.count} file diff(s)`);
  },

  applyCodeBlock: (code) => {
    const { activeFilePath } = get();
    if (!activeFilePath) {
      showToast('Open a file in the editor first to apply snippet');
      return;
    }
    get().changeFileContent(activeFilePath, code);
    showToast(`Applied snippet to ${activeFilePath}`);
  },

  runInlineEdit: async (instruction, snippet) => {
    const { activeFilePath, openFiles } = get();
    if (!activeFilePath) return null;
    const activeFile = openFiles.find((f) => f.relativePath === activeFilePath);
    const { selectedProviderId, selectedModelId } = useSettingsStore.getState();
    const res = await apiClient.inlineEdit({
      workspacePath: ws(),
      relativeFilePath: activeFilePath,
      selectedCode: snippet,
      fullFileContent: activeFile?.content ?? '',
      instruction,
      providerId: selectedProviderId,
      modelId: selectedModelId
    });
    if (!res.success) {
      showToast(res.error || 'Inline edit failed');
      return null;
    }
    showToast(res.explanation);
    return { replacementCode: res.replacementCode, explanation: res.explanation };
  },

  reloadCleanFilesFromDisk: async (workspacePath) => {
    const currentOpen = get().openFiles;
    if (currentOpen.length === 0) return;
    const refreshed = await Promise.all(
      currentOpen.map(async (f) => {
        if (f.content !== f.savedContent) return f;
        try {
          const disk = await apiClient.readFile(workspacePath, f.relativePath);
          return { ...f, content: disk.content, savedContent: disk.content };
        } catch {
          return f;
        }
      })
    );
    set({ openFiles: refreshed });
  },

  forgetPath: (rel) =>
    set((s) => ({
      openFiles: s.openFiles.filter((f) => f.relativePath !== rel && !f.relativePath.startsWith(`${rel}/`)),
      activeFilePath: s.activeFilePath === rel || s.activeFilePath?.startsWith(`${rel}/`) ? null : s.activeFilePath
    })),

  renameOpenFile: (oldRel, newRel) =>
    set((s) => ({
      openFiles: s.openFiles.map((f) => (f.relativePath === oldRel ? { ...f, relativePath: newRel } : f)),
      activeFilePath: s.activeFilePath === oldRel ? newRel : s.activeFilePath
    })),

  resetForWorkspace: () => set({ openFiles: [], activeFilePath: null, activeDiffView: null })
}));
