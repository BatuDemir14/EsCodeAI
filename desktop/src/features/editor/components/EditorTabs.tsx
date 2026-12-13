import React from 'react';
import { Code2, FileDiff, X } from 'lucide-react';
import { useEditorStore } from '../store';

/** Multi-tab bar of open files plus the transient diff tab. */
export const EditorTabs: React.FC = () => {
  const openFiles = useEditorStore((s) => s.openFiles);
  const activeFilePath = useEditorStore((s) => s.activeFilePath);
  const activeDiffView = useEditorStore((s) => s.activeDiffView);
  const editor = useEditorStore.getState();
  const selectTab = (path: string) => {
    editor.closeDiffView();
    editor.selectTab(path);
  };

  return (
    <div className="editor-tabs">
      {openFiles.map((f) => {
        const isDirty = f.content !== f.savedContent;
        const isActive = !activeDiffView && f.relativePath === activeFilePath;
        const baseName = f.relativePath.split('/').pop() ?? f.relativePath;
        return (
          <div
            key={f.relativePath}
            className={`editor-tab ${isActive ? 'active' : ''}`}
            role="tab"
            aria-selected={isActive}
            tabIndex={0}
            onClick={() => selectTab(f.relativePath)}
            onKeyDown={(e) => {
              if (e.target === e.currentTarget && (e.key === 'Enter' || e.key === ' ')) {
                e.preventDefault();
                selectTab(f.relativePath);
              }
            }}
            title={f.relativePath}
          >
            <Code2 size={13} color="#6cb6ff" />
            <span>{baseName}</span>
            {isDirty && <span style={{ color: 'var(--warning)', fontWeight: 700 }}>●</span>}
            <button
              className="icon-btn"
              style={{ padding: 1 }}
              aria-label={`Close ${baseName}`}
              onClick={(e) => {
                e.stopPropagation();
                editor.closeTab(f.relativePath);
              }}
            >
              <X size={12} />
            </button>
          </div>
        );
      })}

      {activeDiffView && (
        <div className="editor-tab active">
          <FileDiff size={13} color="var(--accent)" />
          <span>Diff: {activeDiffView.title}</span>
          <button
            className="icon-btn"
            style={{ padding: 1 }}
            aria-label="Close diff view"
            onClick={editor.closeDiffView}
          >
            <X size={12} />
          </button>
        </div>
      )}
    </div>
  );
};
