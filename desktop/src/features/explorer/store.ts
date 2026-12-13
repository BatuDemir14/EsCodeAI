import { create } from 'zustand';
import { useLayoutStore } from '../../app/layoutStore';
import { apiClient } from '../../services/apiClient';
import { errorMessage } from '../../shared/helpers/errors';
import { showToast } from '../../shared/stores/toastStore';
import type { AuditLogEntry, CodeSearchHit, WorkspaceNode } from '../../types/api';
import { useAgentsStore } from '../agents/store';
import { useChatStore } from '../chat/store';
import { useEditorStore } from '../editor/store';
import { useGitStore } from '../git/store';

/** Flattens a workspace tree into the relative paths of all files (directories excluded). */
export function listWorkspaceFiles(tree: WorkspaceNode | null): string[] {
  const out: string[] = [];
  const walk = (n: WorkspaceNode | null) => {
    if (!n) return;
    if (!n.isDirectory && n.relativePath) out.push(n.relativePath);
    for (const ch of n.children || []) walk(ch);
  };
  walk(tree);
  return out;
}

export interface WorkspaceState {
  workspacePath: string;
  tree: WorkspaceNode | null;
  auditLogs: AuditLogEntry[];

  setWorkspacePath: (path: string) => void;
  /** Reloads tree, git status, pending diffs, audit log, skills and agent jobs for a workspace. */
  refresh: (wsPath?: string) => Promise<void>;
  switchWorkspace: (newPath: string) => Promise<void>;
  openFolderPicker: () => Promise<void>;
  createFile: (relativePath: string) => Promise<void>;
  createFolder: (relativePath: string) => Promise<void>;
  deletePath: (relativePath: string) => Promise<void>;
  renamePath: (oldRelativePath: string, newRelativePath: string) => Promise<void>;
  searchCode: (query: string) => Promise<CodeSearchHit[]>;
}

export const useWorkspaceStore = create<WorkspaceState>((set, get) => ({
  workspacePath: '',
  tree: null,
  auditLogs: [],

  setWorkspacePath: (workspacePath) => set({ workspacePath }),

  refresh: async (wsPathArg) => {
    const wsPath = wsPathArg ?? get().workspacePath;
    if (!wsPath) return;
    try {
      const [tree, gitStatus, pendingDiffs, auditLogs, skills, agentJobs, rem] = await Promise.all([
        apiClient.getTree(wsPath),
        apiClient.getGitStatus(wsPath),
        apiClient.getDiffs(wsPath, 0),
        apiClient.getAuditLogs(60),
        apiClient.getSkills(wsPath),
        apiClient.getAgentJobs(),
        apiClient.gitGetRemote(wsPath).catch(() => ({ remoteUrl: '' }))
      ]);
      set({ tree, auditLogs });
      useGitStore.setState({ gitStatus, gitRemoteUrl: rem.remoteUrl || '' });
      useEditorStore.setState({ pendingDiffs });
      useAgentsStore.setState({ skills, agentJobs });

      // Reload open files from disk if not dirty (so agent changes appear live in Monaco)
      await useEditorStore.getState().reloadCleanFilesFromDisk(wsPath);
    } catch (err: unknown) {
      showToast(`Workspace load error: ${errorMessage(err)}`);
    }
  },

  switchWorkspace: async (newPath) => {
    set({ workspacePath: newPath });
    useEditorStore.getState().resetForWorkspace();
    useLayoutStore.getState().setShowFolderBrowser(false);
    await get().refresh(newPath);
    const sessions = await apiClient.getChatSessions(newPath);
    useChatStore.setState({ sessions, activeSession: null });
    showToast(`Opened workspace: ${newPath}`);
  },

  openFolderPicker: async () => {
    if (window.escodeDesktop?.isElectron) {
      const picked = await window.escodeDesktop.openDirectoryDialog();
      if (picked) {
        await get().switchWorkspace(picked);
      }
      return;
    }
    useLayoutStore.getState().setShowFolderBrowser(true);
  },

  createFile: async (rel) => {
    const { workspacePath } = get();
    await apiClient.writeFile(workspacePath, rel, '');
    await get().refresh(workspacePath);
    await useEditorStore.getState().openFile(rel);
  },
  createFolder: async (rel) => {
    const { workspacePath } = get();
    await apiClient.createFolder(workspacePath, rel);
    await get().refresh(workspacePath);
  },
  deletePath: async (rel) => {
    const { workspacePath } = get();
    await apiClient.deletePath(workspacePath, rel);
    useEditorStore.getState().forgetPath(rel);
    await get().refresh(workspacePath);
  },
  renamePath: async (oldRel, newRel) => {
    const { workspacePath } = get();
    await apiClient.renamePath(workspacePath, oldRel, newRel);
    useEditorStore.getState().renameOpenFile(oldRel, newRel);
    await get().refresh(workspacePath);
    showToast(`Renamed to ${newRel}`);
  },
  searchCode: (query) => {
    const { workspacePath } = get();
    return workspacePath ? apiClient.searchCode(workspacePath, query) : Promise.resolve([]);
  }
}));
