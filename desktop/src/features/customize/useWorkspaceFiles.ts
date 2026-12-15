import { useCallback } from 'react';
import { apiClient } from '../../services/apiClient';
import { useEditorStore } from '../editor/store';
import { useWorkspaceStore } from '../explorer/store';
import { firstRootAddress } from './customizeFiles';

/**
 * File operations of the customisation panel on the FIRST root of the open workspace (where the backend reads
 * project skills from): open in the editor, write, delete. Every change refreshes the workspace, which also
 * makes the lists reload.
 */
export function useWorkspaceFiles() {
  const roots = useWorkspaceStore((s) => s.roots);
  const workspacePath = useWorkspaceStore((s) => s.workspacePath);
  const workspaceId = useWorkspaceStore((s) => s.workspaceId);
  const rootPath = roots[0]?.path ?? workspacePath;

  const open = useCallback(
    (relativePath: string) => void useEditorStore.getState().openFile(firstRootAddress(roots, relativePath)),
    [roots]
  );

  const write = useCallback(
    async (relativePath: string, content: string) => {
      if (!rootPath) throw new Error('Önce bir çalışma alanı klasörü açın.');
      await apiClient.writeFile(rootPath, relativePath, content);
      await useWorkspaceStore.getState().refresh();
    },
    [rootPath]
  );

  const remove = useCallback(
    async (relativePath: string) => {
      if (!rootPath) return;
      await apiClient.deletePath(rootPath, relativePath);
      await useWorkspaceStore.getState().refresh();
    },
    [rootPath]
  );

  const exists = useCallback(
    async (relativePath: string) => {
      if (!rootPath) return false;
      try {
        await apiClient.readFile(rootPath, relativePath);
        return true;
      } catch {
        return false;
      }
    },
    [rootPath]
  );

  return { roots, rootPath, workspacePath, workspaceId, hasWorkspace: Boolean(rootPath), open, write, remove, exists };
}
