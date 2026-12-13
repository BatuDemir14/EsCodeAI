import React from 'react';
import { Copy, FilePlus, FolderPlus, MessageSquarePlus, Pencil, Trash2 } from 'lucide-react';
import { targetFolderForNode } from '../paths';
import type { ContextMenuState, CreateKind } from '../types';

interface ExplorerContextMenuProps {
  menu: ContextMenuState;
  onClose: () => void;
  onCreate: (parentDirRel: string, kind: CreateKind) => void;
  onAddPathToChat: (rel: string) => void;
  onRename: (rel: string) => void;
  onDeletePath: (rel: string) => void;
}

const itemLabelStyle: React.CSSProperties = { display: 'inline-flex', alignItems: 'center', gap: 7 };

export const ExplorerContextMenu: React.FC<ExplorerContextMenuProps> = ({
  menu,
  onClose,
  onCreate,
  onAddPathToChat,
  onRename,
  onDeletePath
}) => {
  const { node } = menu;
  const rel = node.relativePath;
  const create = (kind: CreateKind) => {
    onClose();
    onCreate(targetFolderForNode(node), kind);
  };

  return (
    <div
      className="explorer-context-menu"
      role="menu"
      tabIndex={-1}
      style={{ left: menu.x, top: menu.y }}
      onClick={(e) => e.stopPropagation()}
      onKeyDown={(e) => {
        if (e.key === 'Escape') onClose();
      }}
    >
      <button className="explorer-ctx-item" role="menuitem" onClick={() => create('file')}>
        <span style={itemLabelStyle}>
          <FilePlus size={13} /> New File...
        </span>
      </button>
      <button className="explorer-ctx-item" role="menuitem" onClick={() => create('folder')}>
        <span style={itemLabelStyle}>
          <FolderPlus size={13} /> New Folder...
        </span>
      </button>

      {rel !== '' && (
        <>
          <div className="explorer-ctx-sep" />
          {!node.isDirectory && (
            <button
              className="explorer-ctx-item"
              role="menuitem"
              onClick={() => {
                onClose();
                onAddPathToChat(rel);
              }}
            >
              <span style={itemLabelStyle}>
                <MessageSquarePlus size={13} /> Add to Chat (@)
              </span>
            </button>
          )}
          <button
            className="explorer-ctx-item"
            role="menuitem"
            onClick={() => {
              navigator.clipboard.writeText(rel);
              onClose();
            }}
          >
            <span style={itemLabelStyle}>
              <Copy size={13} /> Copy Relative Path
            </span>
          </button>
          <div className="explorer-ctx-sep" />
          <button
            className="explorer-ctx-item"
            role="menuitem"
            onClick={() => {
              onClose();
              onRename(rel);
            }}
          >
            <span style={itemLabelStyle}>
              <Pencil size={13} /> Rename
            </span>
            <span className="explorer-ctx-shortcut">F2</span>
          </button>
          <button
            className="explorer-ctx-item danger"
            role="menuitem"
            onClick={() => {
              onClose();
              if (window.confirm(`Delete ${node.isDirectory ? 'folder' : 'file'} '${rel}'?`)) {
                onDeletePath(rel);
              }
            }}
          >
            <span style={itemLabelStyle}>
              <Trash2 size={13} /> Delete
            </span>
          </button>
        </>
      )}
    </div>
  );
};
