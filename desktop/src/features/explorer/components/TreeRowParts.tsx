import React, { useState } from 'react';
import { FilePlus, Folder, FolderPlus, MessageSquarePlus, Pencil, Trash2 } from 'lucide-react';
import type { WorkspaceNode } from '../../../types/api';
import type { CreateKind, TreeController } from '../types';
import { renderExplorerFileIcon } from './fileIcons';

/** Inline text input used to rename a tree entry (Enter commits, Escape cancels, blur commits). */
export const RenameInput: React.FC<{
  initialName: string;
  onSubmit: (name: string) => void;
  onCancel: () => void;
}> = ({ initialName, onSubmit, onCancel }) => {
  const [draftName, setDraftName] = useState(initialName);
  return (
    <input
      className="explorer-inline-input"
      autoFocus
      aria-label="Rename"
      value={draftName}
      onClick={(e) => e.stopPropagation()}
      onChange={(e) => setDraftName(e.target.value)}
      onBlur={() => onSubmit(draftName)}
      onKeyDown={(e) => {
        e.stopPropagation();
        if (e.key === 'Enter') {
          e.preventDefault();
          onSubmit(draftName);
        } else if (e.key === 'Escape') {
          e.preventDefault();
          onCancel();
        }
      }}
    />
  );
};

/** Inline "new file / new folder" row rendered as the first child of its target folder. */
export const InlineCreateRow: React.FC<{
  kind: CreateKind;
  paddingLeft: number;
  onSubmit: (name: string) => void;
  onCancel: () => void;
}> = ({ kind, paddingLeft, onSubmit, onCancel }) => {
  const [createDraft, setCreateDraft] = useState('');
  return (
    <div className="explorer-inline-row" style={{ paddingLeft }}>
      {kind === 'folder' ? (
        <Folder size={13.5} color="#e3b341" style={{ flexShrink: 0 }} />
      ) : (
        renderExplorerFileIcon(createDraft || 'file.ts')
      )}
      <input
        className="explorer-inline-input"
        autoFocus
        aria-label={kind === 'file' ? 'New file name' : 'New folder name'}
        placeholder={kind === 'file' ? 'NewFile.tsx' : 'NewFolder'}
        value={createDraft}
        onChange={(e) => setCreateDraft(e.target.value)}
        onBlur={() => onSubmit(createDraft)}
        onKeyDown={(e) => {
          if (e.key === 'Enter') {
            e.preventDefault();
            onSubmit(createDraft);
          } else if (e.key === 'Escape') {
            e.preventDefault();
            onCancel();
          }
        }}
      />
    </div>
  );
};

type ActionsProps = { node: WorkspaceNode; ctl: TreeController };

export const DirectoryRowActions: React.FC<ActionsProps> = ({ node, ctl }) => (
  <span className="tree-hover-actions" role="presentation" onClick={(e) => e.stopPropagation()}>
    <button
      className="tree-action-btn"
      title="New File inside folder"
      aria-label="New File inside folder"
      onClick={() => ctl.onStartInlineCreate(node.relativePath, 'file')}
    >
      <FilePlus size={12} />
    </button>
    <button
      className="tree-action-btn"
      title="New Folder inside folder"
      aria-label="New Folder inside folder"
      onClick={() => ctl.onStartInlineCreate(node.relativePath, 'folder')}
    >
      <FolderPlus size={12} />
    </button>
    <button
      className="tree-action-btn"
      title="Rename (F2)"
      aria-label="Rename (F2)"
      onClick={() => ctl.onStartRename(node.relativePath)}
    >
      <Pencil size={11} />
    </button>
    <button
      className="tree-action-btn"
      title="Delete folder"
      aria-label="Delete folder"
      onClick={() => {
        if (window.confirm(`Delete folder '${node.relativePath}' and its contents?`)) {
          ctl.onDeletePath(node.relativePath);
        }
      }}
    >
      <Trash2 size={11} />
    </button>
  </span>
);

export const FileRowActions: React.FC<ActionsProps> = ({ node, ctl }) => (
  <span className="tree-hover-actions" role="presentation" onClick={(e) => e.stopPropagation()}>
    <button
      className="tree-action-btn"
      title="Add to Chat (@file)"
      aria-label="Add to Chat (@file)"
      onClick={() => ctl.onAddPathToChat(node.relativePath)}
    >
      <MessageSquarePlus size={11.5} />
    </button>
    <button
      className="tree-action-btn"
      title="Rename (F2)"
      aria-label="Rename (F2)"
      onClick={() => ctl.onStartRename(node.relativePath)}
    >
      <Pencil size={11} />
    </button>
    <button
      className="tree-action-btn"
      title="Delete file"
      aria-label="Delete file"
      onClick={() => {
        if (window.confirm(`Delete '${node.relativePath}'?`)) {
          ctl.onDeletePath(node.relativePath);
        }
      }}
    >
      <Trash2 size={11} />
    </button>
  </span>
);
