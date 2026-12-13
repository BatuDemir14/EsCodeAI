import React from 'react';
import { Bot, Cpu, FileDiff, GitBranch } from 'lucide-react';
import { useChatStore } from '../../features/chat/store';
import { useEditorStore } from '../../features/editor/store';
import { useGitStore } from '../../features/git/store';
import { useSettingsStore } from '../../features/settings/store';
import { pressable } from '../../shared/helpers/a11y';
import { useLayoutStore } from '../layoutStore';

export const StatusBar: React.FC = () => {
  const gitStatus = useGitStore((s) => s.gitStatus);
  const pendingCount = useEditorStore((s) => s.pendingDiffs.length);
  const selectedModeId = useChatStore((s) => s.selectedModeId);
  const sessionTokenTotal = useChatStore((s) => s.sessionTokenTotal);
  const selectedModelId = useSettingsStore((s) => s.selectedModelId);
  const openSettings = useLayoutStore((s) => s.openSettings);
  const changeCount = gitStatus?.changes.length ?? 0;

  return (
    <footer className="statusbar">
      <div className="status-group">
        <span className="status-item">
          <GitBranch size={12} color="var(--accent)" />
          {gitStatus?.isGitRepo ? gitStatus.currentBranch : 'no-git'}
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
        <span className="status-item">Tokens: {sessionTokenTotal}</span>
      </div>
    </footer>
  );
};
