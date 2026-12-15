import React, { useCallback, useEffect, useState } from 'react';
import { FolderOpen, X } from 'lucide-react';
import { useLayoutStore } from '../../../app/layoutStore';
import { apiClient } from '../../../services/apiClient';
import { pressable } from '../../../shared/helpers/a11y';
import { useEscapeKey } from '../../../shared/hooks/useEscapeKey';
import { useWorkspaceStore } from '../../explorer/store';
import type { FolderEntry } from '../types';

/** Built-in folder picker used when the native Electron dialog is not available. */
export const FolderBrowserModal: React.FC = () => {
  const [initialPath] = useState(() => useWorkspaceStore.getState().workspacePath);
  const onClose = () => useLayoutStore.getState().setShowFolderBrowser(false);
  useEscapeKey(onClose);
  // 'add' puts the folder next to the open ones; 'open' replaces the workspace with it.
  const addMode = useWorkspaceStore((s) => s.folderPickerMode === 'add');
  const title = addMode ? "Workspace'e Klasör Ekle" : 'Select Workspace Folder';
  const onSelectFolder = (fullPath: string) => {
    const workspace = useWorkspaceStore.getState();
    void (addMode ? workspace.addFolder(fullPath) : workspace.switchWorkspace(fullPath));
  };
  const [currentPath, setCurrentPath] = useState(initialPath);
  const [parentPath, setParentPath] = useState<string | null | undefined>(null);
  const [dirs, setDirs] = useState<FolderEntry[]>([]);
  const [drives, setDrives] = useState<FolderEntry[]>([]);
  const [manualInput, setManualInput] = useState(initialPath);

  const loadDir = useCallback(async (target?: string) => {
    const res = await apiClient.browseFolders(target);
    setCurrentPath(res.currentPath);
    setManualInput(res.currentPath);
    setParentPath(res.parentPath);
    setDirs(res.directories);
    setDrives(res.drives);
  }, []);

  useEffect(() => {
    void loadDir(initialPath || undefined);
  }, [loadDir, initialPath]);

  return (
    <div
      className="modal-backdrop"
      role="presentation"
      onClick={(e) => {
        if (e.target === e.currentTarget) onClose();
      }}
    >
      <div
        className="setting-card"
        style={{
          width: 560,
          maxHeight: '80vh',
          background: 'var(--bg-surface)',
          boxShadow: '0 20px 50px rgba(0,0,0,0.6)'
        }}
        role="dialog"
        aria-modal="true"
        aria-label={title}
      >
        <div className="setting-row">
          <strong style={{ fontSize: 15, display: 'flex', alignItems: 'center', gap: 6 }}>
            <FolderOpen size={16} color="var(--accent)" /> {title}
          </strong>
          <button className="icon-btn" aria-label="Close" onClick={onClose}>
            <X size={16} />
          </button>
        </div>

        <div style={{ display: 'flex', gap: 5, flexWrap: 'wrap' }}>
          {drives.map((d) => (
            <button key={d.fullPath} className="chip" style={{ cursor: 'pointer' }} onClick={() => loadDir(d.fullPath)}>
              {d.name}
            </button>
          ))}
          {parentPath && (
            <button className="chip" style={{ cursor: 'pointer' }} onClick={() => loadDir(parentPath)}>
              ↑ Up One Level
            </button>
          )}
        </div>

        <div style={{ display: 'flex', gap: 6 }}>
          <input
            className="input-field"
            style={{ flex: 1 }}
            value={manualInput}
            onChange={(e) => setManualInput(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Enter') loadDir(manualInput);
            }}
          />
          <button className="btn" onClick={() => loadDir(manualInput)}>
            Go
          </button>
          <button className="btn btn-primary" onClick={() => onSelectFolder(manualInput || currentPath)}>
            {addMode ? 'Klasörü Ekle' : 'Open Workspace'}
          </button>
        </div>

        <div
          style={{
            maxHeight: 300,
            overflowY: 'auto',
            border: '1px solid var(--border-subtle)',
            borderRadius: 7,
            padding: 6
          }}
        >
          {dirs.map((d) => (
            <div
              key={d.fullPath}
              className="tree-row"
              {...pressable(() => void loadDir(d.fullPath))}
              onDoubleClick={() => onSelectFolder(d.fullPath)}
            >
              <FolderOpen size={13} color="#e3b341" />
              <span className="tree-name">{d.name}</span>
            </div>
          ))}
        </div>
      </div>
    </div>
  );
};
