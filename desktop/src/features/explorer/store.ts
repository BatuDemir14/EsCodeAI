import { useMemo } from 'react';
import { create } from 'zustand';
import { useLayoutStore } from '../../app/layoutStore';
import { apiClient } from '../../services/apiClient';
import { workspacesApi } from '../../services/workspacesApi';
import { errorMessage } from '../../shared/helpers/errors';
import { showToast } from '../../shared/stores/toastStore';
import type {
  AuditLogEntry,
  ChatSession,
  CodeSearchHit,
  GitRootStatus,
  GitStatusSummary,
  Workspace,
  WorkspaceNode,
  WorkspaceRoot
} from '../../types/api';
import { useAgentsStore } from '../agents/store';
import { useChatStore } from '../chat/store';
import { useEditorStore } from '../editor/store';
import { useGitStore } from '../git/store';
import { useSettingsStore } from '../settings/store';
import { addressHits, addressOf, addressTree, effectiveRoots, isMultiRoot, locate, tryLocate } from './roots';
import type { FileLocation } from './roots';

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

/** Which action the built-in folder browser performs with the picked folder. */
export type FolderPickerMode = 'open' | 'add';

export interface WorkspaceState {
  /** Path of the first root; empty when no folder is open. */
  workspacePath: string;
  /** Id of the stored workspace; empty until the backend has told us. */
  workspaceId: string;
  workspaceName: string;
  /** The project folders that are open together. One entry for a plain single folder. */
  roots: WorkspaceRoot[];
  /** One root: that folder's tree. Several roots: a container whose children are the root trees, with address paths. */
  tree: WorkspaceNode | null;
  auditLogs: AuditLogEntry[];
  folderPickerMode: FolderPickerMode;

  setWorkspacePath: (path: string) => void;
  /** Shows a stored workspace (all of its roots) and loads it. */
  openWorkspace: (workspace: Workspace) => Promise<void>;
  /** Reloads tree, git status, pending diffs, audit log, skills and agent jobs for a workspace. */
  refresh: (wsPath?: string) => Promise<void>;
  switchWorkspace: (newPath: string) => Promise<void>;
  openFolderPicker: () => Promise<void>;
  /** Asks for a folder and adds it to the open workspace as another root. */
  addFolderPicker: () => Promise<void>;
  addFolder: (path: string) => Promise<void>;
  /** Takes a root out of the workspace. The folder on disk is not touched. */
  removeRoot: (rootId: string) => Promise<void>;
  /** Chat sessions of the open workspace. */
  listChatSessions: () => Promise<ChatSession[]>;
  createFile: (relativePath: string) => Promise<void>;
  createFolder: (relativePath: string) => Promise<void>;
  deletePath: (relativePath: string) => Promise<void>;
  renamePath: (oldRelativePath: string, newRelativePath: string) => Promise<void>;
  searchCode: (query: string) => Promise<CodeSearchHit[]>;
}

type RootsSource = Pick<WorkspaceState, 'roots' | 'workspacePath'>;

/** The open roots; a single opened folder counts as one root even before its workspace record is known. */
export function selectRoots(s: RootsSource): WorkspaceRoot[] {
  return effectiveRoots(s.roots, s.workspacePath);
}

/** The open roots, for components (stable between renders while the workspace does not change). */
export function useWorkspaceRoots(): WorkspaceRoot[] {
  const roots = useWorkspaceStore((s) => s.roots);
  const workspacePath = useWorkspaceStore((s) => s.workspacePath);
  return useMemo(() => effectiveRoots(roots, workspacePath), [roots, workspacePath]);
}

export const workspaceRoots = (): WorkspaceRoot[] => selectRoots(useWorkspaceStore.getState());

/** Root and root-relative path of a file address of the open workspace. Throws for an unknown root. */
export const locateFile = (address: string): FileLocation => locate(workspaceRoots(), address);

function toRootStatus(root: WorkspaceRoot, status: GitStatusSummary, remoteUrl: string): GitRootStatus {
  return {
    rootId: root.id,
    rootName: root.name,
    rootPath: root.path,
    isRepo: status.isGitRepo,
    branch: status.currentBranch,
    ahead: status.ahead,
    behind: status.behind,
    changes: status.changes,
    branches: status.branches,
    recentCommits: status.recentCommits,
    remoteUrl
  };
}

/** Keeps open tabs pointing at the same files after the set of roots (and with it the address form) changed. */
function remapOpenTabs(before: WorkspaceRoot[], after: WorkspaceRoot[]): void {
  useEditorStore.getState().remapOpenFiles((address) => {
    const loc = tryLocate(before, address);
    const root = loc && after.find((r) => r.id === loc.root.id);
    return loc && root ? addressOf(after, root, loc.rel) : null;
  });
}

export const useWorkspaceStore = create<WorkspaceState>((set, get) => {
  /** Stores the workspace and tells the settings store, so a later settings save keeps it as the active one. */
  const applyWorkspace = (workspace: Workspace) => {
    const workspacePath = workspace.roots[0]?.path ?? '';
    // The tree of one folder and the tree of several roots have different shapes: drop a stale one.
    const shapeChanged = isMultiRoot(get().roots) !== isMultiRoot(workspace.roots);
    set({
      workspaceId: workspace.id,
      workspaceName: workspace.name,
      roots: workspace.roots,
      workspacePath,
      ...(shapeChanged ? { tree: null } : {})
    });
    useSettingsStore.getState().noteActiveWorkspace(workspace.id, workspacePath);
  };

  /** One folder: the calls the app has always made, against that folder. */
  const refreshSingle = async (wsPath: string) => {
    const [tree, gitStatus, pendingDiffs, auditLogs, skills, agentJobs, rem] = await Promise.all([
      apiClient.getTree(wsPath),
      apiClient.getGitStatus(wsPath),
      apiClient.getDiffs(wsPath, 0),
      apiClient.getAuditLogs(60),
      apiClient.getSkills(wsPath),
      apiClient.getAgentJobs(),
      apiClient.gitGetRemote(wsPath).catch(() => ({ remoteUrl: '' }))
    ]);
    const root = effectiveRoots(get().roots, wsPath)[0];
    set({ tree, auditLogs });
    useGitStore.setState({ repos: [toRootStatus(root, gitStatus, rem.remoteUrl || '')] });
    useEditorStore.setState({ pendingDiffs });
    useAgentsStore.setState((s) => ({ skills, agentJobs, customizationRevision: s.customizationRevision + 1 }));
  };

  /** Several roots: one tree and one Git status per root, pending diffs of every root. */
  const refreshMulti = async (workspaceId: string, roots: WorkspaceRoot[]) => {
    const [container, repos, diffLists, auditLogs, skills, agentJobs] = await Promise.all([
      workspacesApi.getTree(workspaceId),
      apiClient.getGitStatusAll(workspaceId),
      Promise.all(roots.map((r) => apiClient.getDiffs(r.path, 0))),
      apiClient.getAuditLogs(60),
      apiClient.getSkills(roots[0].path),
      apiClient.getAgentJobs()
    ]);
    const seen = new Set<string>();
    const pendingDiffs = diffLists.flat().filter((d) => !seen.has(d.id) && seen.add(d.id));
    set({ tree: addressTree(container), auditLogs });
    useGitStore.setState({ repos });
    useEditorStore.setState({ pendingDiffs });
    useAgentsStore.setState((s) => ({ skills, agentJobs, customizationRevision: s.customizationRevision + 1 }));
  };

  return {
    workspacePath: '',
    workspaceId: '',
    workspaceName: '',
    roots: [],
    tree: null,
    auditLogs: [],
    folderPickerMode: 'open',

    setWorkspacePath: (workspacePath) => set({ workspacePath, workspaceId: '', workspaceName: '', roots: [] }),

    openWorkspace: async (workspace) => {
      applyWorkspace(workspace);
      await get().refresh();
    },

    refresh: async (wsPathArg) => {
      const { workspaceId, roots, workspacePath } = get();
      const wsPath = wsPathArg ?? workspacePath;
      if (!wsPath) return;
      try {
        if (workspaceId && isMultiRoot(roots)) {
          await refreshMulti(workspaceId, roots);
        } else {
          await refreshSingle(wsPath);
        }
        // Reload open files from disk if not dirty (so agent changes appear live in Monaco)
        await useEditorStore.getState().reloadCleanFilesFromDisk(wsPath);
      } catch (err: unknown) {
        showToast(`Workspace load error: ${errorMessage(err)}`);
      }
    },

    switchWorkspace: async (newPath) => {
      // The backend maps the folder to its own single-root workspace and remembers it as the active one.
      const workspace = await workspacesApi.open(newPath).catch(() => null);
      if (workspace && workspace.roots.length > 0) {
        applyWorkspace(workspace);
      } else {
        set({ workspacePath: newPath, workspaceId: '', workspaceName: '', roots: [] });
      }
      useEditorStore.getState().resetForWorkspace();
      useLayoutStore.getState().setShowFolderBrowser(false);
      await get().refresh(newPath);
      const sessions = await apiClient.getChatSessions(newPath);
      useChatStore.getState().resetForWorkspace(sessions);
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
      set({ folderPickerMode: 'open' });
      useLayoutStore.getState().setShowFolderBrowser(true);
    },

    addFolderPicker: async () => {
      if (window.escodeDesktop?.isElectron) {
        const picked = await window.escodeDesktop.openDirectoryDialog();
        if (picked) {
          await get().addFolder(picked);
        }
        return;
      }
      set({ folderPickerMode: 'add' });
      useLayoutStore.getState().setShowFolderBrowser(true);
    },

    addFolder: async (path) => {
      useLayoutStore.getState().setShowFolderBrowser(false);
      if (!get().workspacePath) {
        await get().switchWorkspace(path);
        return;
      }
      try {
        if (!get().workspaceId) {
          applyWorkspace(await workspacesApi.open(get().workspacePath));
        }
        const before = get().roots;
        const workspace = await workspacesApi.addRoot(get().workspaceId, path);
        remapOpenTabs(before, workspace.roots);
        applyWorkspace(workspace);
        await get().refresh();
        useChatStore.setState({ sessions: await get().listChatSessions() });
        showToast(`Klasör workspace'e eklendi: ${workspace.roots[workspace.roots.length - 1]?.name ?? path}`);
      } catch (err: unknown) {
        showToast(`Klasör eklenemedi: ${errorMessage(err)}`);
      }
    },

    removeRoot: async (rootId) => {
      const { workspaceId, roots } = get();
      const root = roots.find((r) => r.id === rootId);
      if (!workspaceId || !root || roots.length <= 1) return;
      try {
        const workspace = await workspacesApi.removeRoot(workspaceId, rootId);
        remapOpenTabs(roots, workspace.roots);
        applyWorkspace(workspace);
        await get().refresh();
        showToast(`Klasör workspace'ten çıkarıldı: ${root.name}`);
      } catch (err: unknown) {
        showToast(`Klasör çıkarılamadı: ${errorMessage(err)}`);
      }
    },

    listChatSessions: () => {
      const { workspaceId, roots, workspacePath } = get();
      return workspaceId && isMultiRoot(roots)
        ? apiClient.getChatSessionsForWorkspace(workspaceId)
        : apiClient.getChatSessions(workspacePath);
    },

    createFile: async (address) => {
      const { root, rel } = locateFile(address);
      await apiClient.writeFile(root.path, rel, '');
      await get().refresh();
      await useEditorStore.getState().openFile(address);
    },
    createFolder: async (address) => {
      const { root, rel } = locateFile(address);
      await apiClient.createFolder(root.path, rel);
      await get().refresh();
    },
    deletePath: async (address) => {
      const { root, rel } = locateFile(address);
      // A root folder is taken out of the workspace with removeRoot; it is never deleted from disk here.
      if (!rel) return;
      await apiClient.deletePath(root.path, rel);
      useEditorStore.getState().forgetPath(address);
      await get().refresh();
    },
    renamePath: async (oldAddress, newAddress) => {
      const from = locateFile(oldAddress);
      const to = locateFile(newAddress);
      if (!from.rel || !to.rel || from.root.path !== to.root.path) return;
      await apiClient.renamePath(from.root.path, from.rel, to.rel);
      useEditorStore.getState().renameOpenFile(oldAddress, newAddress);
      await get().refresh();
      showToast(`Renamed to ${newAddress}`);
    },
    searchCode: async (query) => {
      const { workspaceId, roots, workspacePath } = get();
      if (!workspacePath) return [];
      return workspaceId && isMultiRoot(roots)
        ? addressHits(roots, await workspacesApi.searchCode(workspaceId, query))
        : apiClient.searchCode(workspacePath, query);
    }
  };
});
