import React from 'react';
import { ChevronDown, ChevronRight, FolderMinus, GitBranch } from 'lucide-react';
import { useDraftState } from '../../../shared/hooks/useDraftState';
import type { GitRootStatus, WorkspaceNode } from '../../../types/api';
import type { TreeController } from '../types';
import { TreeNodeItem } from './TreeNodeItem';

interface RootSectionProps {
  /** Tree node of the root; its `rootId` names the root and its paths are addresses. */
  node: WorkspaceNode;
  repo: GitRootStatus | undefined;
  ctl: TreeController;
  onRemove: (rootId: string) => void;
}

/** One project folder of a multi-root workspace: a collapsible heading (name, branch) above its file tree. */
export const RootSection: React.FC<RootSectionProps> = ({ node, repo, ctl, onRemove }) => {
  const rootId = node.rootId ?? node.name;
  const [collapsed, setCollapsed] = useDraftState(`explorer.rootCollapsed:${rootId}`, false);
  const treeId = `explorer-root-${rootId}`;
  // A "new file / folder" row inside this root must be visible even when the section is collapsed.
  const creatingHere = ctl.inlineCreate?.parentDirRel.startsWith(node.relativePath) ?? false;
  const open = !collapsed || creatingHere;

  return (
    <section className="root-section" aria-label={`Project ${node.name}`}>
      <div className="root-section-header" onContextMenu={(e) => ctl.onOpenContextMenu(e, node)}>
        <button
          type="button"
          className="root-section-toggle"
          aria-expanded={open}
          aria-controls={treeId}
          title={node.rootPath ?? node.name}
          onClick={() => {
            ctl.onSelectNode(node);
            setCollapsed((v) => !v);
          }}
        >
          {open ? <ChevronDown size={13} /> : <ChevronRight size={13} />}
          <span className="root-section-name">{node.name}</span>
          {repo?.isRepo && (
            <span className="root-branch" title={`Branch: ${repo.branch}`}>
              <GitBranch size={11} /> {repo.branch}
            </span>
          )}
          {node.hasPendingDiff && <span className="diff-dot" title="Contains pending AI diff" />}
        </button>
        <button
          type="button"
          className="tree-action-btn"
          title="Klasörü workspace'ten çıkar"
          aria-label={`Klasörü workspace'ten çıkar: ${node.name}`}
          onClick={() => {
            if (window.confirm(`'${node.name}' klasörü workspace'ten çıkarılsın mı? Diskteki dosyalara dokunulmaz.`)) {
              onRemove(rootId);
            }
          }}
        >
          <FolderMinus size={12} />
        </button>
      </div>
      {open && (
        <div id={treeId}>
          <TreeNodeItem node={node} depth={0} ctl={ctl} />
        </div>
      )}
    </section>
  );
};
