import React from 'react';
import { Copy, FilePlus, FolderMinus, FolderPlus, MessageSquarePlus, Pencil, Trash2 } from 'lucide-react';
import { targetFolderForNode } from '../paths';
import { isRootNode } from '../roots';
import type { ContextMenuState, CreateKind } from '../types';

interface ExplorerContextMenuProps {
  menu: ContextMenuState;
  onClose: () => void;
  onCreate: (parentDirRel: string, kind: CreateKind) => void;
  onAddPathToChat: (rel: string) => void;
  onRename: (rel: string) => void;
  onDeletePath: (rel: string) => void;
  /** Paths are `rootName:relative/path` addresses (several roots are open). */
  multiRoot?: boolean;
  /** Offered on the node of a workspace root when more than one root is open. */
  onRemoveRoot?: (rootId: string) => void;
}

const itemLabelStyle: React.CSSProperties = { display: 'inline-flex', alignItems: 'center', gap: 7 };

export const ExplorerContextMenu: React.FC<ExplorerContextMenuProps> = ({
  menu,
  onClose,
  onCreate,
  onAddPathToChat,
  onRename,
  onDeletePath,
  multiRoot = false,
  onRemoveRoot
}) => {
  const { node } = menu;
  const rel = node.relativePath;
  const create = (kind: CreateKind) => {
    onClose();
    onCreate(targetFolderForNode(node, multiRoot), kind);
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

      {node.rootId && onRemoveRoot && (
        <>
          <div className="explorer-ctx-sep" />
          <button
            className="explorer-ctx-item danger"
            role="menuitem"
            onClick={() => {
              onClose();
              onRemoveRoot(node.rootId!);
            }}
          >
            <span style={itemLabelStyle}>
              <FolderMinus size={13} /> Klasörü workspace'ten çıkar
            </span>
          </button>
        </>
      )}

      {!isRootNode(node) && (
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
