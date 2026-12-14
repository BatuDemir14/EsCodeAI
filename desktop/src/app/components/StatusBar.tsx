import React from 'react';
import { Bot, Cpu, FileDiff, GitBranch } from 'lucide-react';
import { useChatStore } from '../../features/chat/store';
import { InlineCompletionStatus } from '../../features/editor/components/InlineCompletionStatus';
import { useEditorStore } from '../../features/editor/store';
import { isMultiRoot, tryLocate } from '../../features/explorer/roots';
import { useWorkspaceRoots } from '../../features/explorer/store';
import { selectRepoOfRoot, useGitStore } from '../../features/git/store';
import { useSettingsStore } from '../../features/settings/store';
import { pressable } from '../../shared/helpers/a11y';
import { useLayoutStore } from '../layoutStore';

export const StatusBar: React.FC = () => {
  const repos = useGitStore((s) => s.repos);
  const activeFilePath = useEditorStore((s) => s.activeFilePath);
  const roots = useWorkspaceRoots();
  // The repository of the file being edited; with no file open, the first root's.
  const activeRoot = tryLocate(roots, activeFilePath)?.root ?? roots[0];
  const repo = selectRepoOfRoot(repos, activeRoot?.path);
  const pendingCount = useEditorStore((s) => s.pendingDiffs.length);
  const selectedModeId = useChatStore((s) => s.selectedModeId);
  const sessionTokenTotal = useChatStore((s) => s.sessionTokenTotal);
  const selectedModelId = useSettingsStore((s) => s.selectedModelId);
  const openSettings = useLayoutStore((s) => s.openSettings);
  const changeCount = repo?.changes.length ?? 0;

  return (
    <footer className="statusbar">
      <div className="status-group">
        <span
          className="status-item"
          title={activeRoot ? `${activeRoot.name}: ${activeRoot.path}` : undefined}
          aria-label={
            isMultiRoot(roots) && activeRoot
              ? `Project ${activeRoot.name}, branch ${repo?.isRepo ? repo.branch : 'none'}`
              : undefined
          }
        >
          <GitBranch size={12} color="var(--accent)" />
          {isMultiRoot(roots) && activeRoot ? `${activeRoot.name} · ` : ''}
          {repo?.isRepo ? repo.branch : 'no-git'}
          {changeCount > 0 ? ` (${changeCount} changed)` : ''}
        </span>
        <span className="status-item">
          <FileDiff size={12} />
          Pending Review: {pendingCount}
        </span>
      </div>

      <div className="status-group">
        <span className="status-item" style={{ cursor: 'pointer' }} {...pressable(() => openSettings('modes'))}>
          <Bot size={12} color="var(--accent)" />
          Mode: <strong>{selectedModeId.toUpperCase()}</strong>
        </span>
        <span className="status-item" style={{ cursor: 'pointer' }} {...pressable(() => openSettings('models'))}>
          <Cpu size={12} color="var(--purple)" />
          Model: <strong>{selectedModelId}</strong>
        </span>
        <InlineCompletionStatus />
        <span className="status-item">Tokens: {sessionTokenTotal}</span>
      </div>
    </footer>
  );
};
