import React, { useState } from 'react';
import {
  ChevronDown,
  ChevronRight,
  Copy,
  File,
  FileCode,
  FileJson,
  FilePlus,
  FileText,
  Folder,
  FolderOpen,
  FolderPlus,
  GitBranch,
  GitCommit,
  MessageSquarePlus,
  Pencil,
  Play,
  Plus,
  RefreshCw,
  RotateCcw,
  Search,
  Sparkles,
  Trash2,
  Upload,
  Download,
  Bot,
  XCircle,
  PanelLeftClose
} from 'lucide-react';
import type {
  AgentJob,
  AgentSkill,
  CodeSearchHit,
  CustomRule,
  GitStatusSummary,
  McpServerConfig,
  WorkspaceNode
} from '../types/api';

export type SidebarTab = 'explorer' | 'search' | 'git' | 'customize' | 'agents';

interface SidebarPaneProps {
  width: number;
  onCollapse: () => void;
  activeTab: SidebarTab;
  workspacePath: string;
  tree: WorkspaceNode | null;
  activeFilePath: string | null;
  onSelectFile: (relativePath: string) => void;
  onRefreshWorkspace: () => void;
  onOpenFolderPicker: () => void;
  onCreateFile: (relativePath: string) => Promise<void>;
  onCreateFolder: (relativePath: string) => Promise<void>;
  onDeletePath: (relativePath: string) => Promise<void>;
  onRenamePath: (oldRelativePath: string, newRelativePath: string) => Promise<void>;
  onAddPathToChat: (relativePath: string) => void;
  onSearchCode: (query: string) => Promise<CodeSearchHit[]>;
  gitStatus: GitStatusSummary | null;
  gitRemoteUrl: string;
  onGitStage: (path: string) => Promise<void>;
  onGitStageAll: () => Promise<void>;
  onGitUnstage: (path: string) => Promise<void>;
  onGitDiscard: (path: string) => Promise<void>;
  onGitCommit: (msg: string) => Promise<void>;
  onGitGenerateCommitMsg: () => Promise<string>;
  onGitCheckout: (branch: string, createNew: boolean) => Promise<void>;
  onGitPush: () => Promise<void>;
  onGitPull: () => Promise<void>;
  onGitFetch: () => Promise<void>;
  onGitSetRemote: (url: string) => Promise<void>;
  onGitStash: () => Promise<void>;
  onGitStashPop: () => Promise<void>;
  onGitInit: () => Promise<void>;
  onViewGitDiff: (path: string, staged: boolean) => Promise<void>;
  rules: CustomRule[];
  skills: AgentSkill[];
  mcpServers: McpServerConfig[];
  onSaveRule: (rule: Partial<CustomRule>) => Promise<void>;
  onDeleteRule: (id: string) => Promise<void>;
  onSaveSkill: (skill: Partial<AgentSkill>) => Promise<void>;
  onDeleteSkill: (id: string) => Promise<void>;
  onInvokeSkillInChat: (slashCmd: string) => void;
  agentJobs: AgentJob[];
  onCancelJob: (id: string) => Promise<void>;
}

function renderExplorerFileIcon(name: string) {
  const lower = name.toLowerCase();
  const ext = lower.includes('.') ? lower.split('.').pop() ?? '' : '';
  switch (ext) {
    case 'tsx':
    case 'jsx':
      return <FileCode size={13.5} color="#38bdf8" style={{ flexShrink: 0 }} />;
    case 'ts':
      return <FileCode size={13.5} color="#3b82f6" style={{ flexShrink: 0 }} />;
    case 'js':
    case 'mjs':
    case 'cjs':
      return <FileCode size={13.5} color="#facc15" style={{ flexShrink: 0 }} />;
    case 'cs':
    case 'csproj':
    case 'sln':
      return <FileCode size={13.5} color="#c084fc" style={{ flexShrink: 0 }} />;
    case 'json':
      return <FileJson size={13.5} color="#f59e0b" style={{ flexShrink: 0 }} />;
    case 'css':
    case 'scss':
      return <FileCode size={13.5} color="#f472b6" style={{ flexShrink: 0 }} />;
    case 'html':
      return <FileCode size={13.5} color="#fb923c" style={{ flexShrink: 0 }} />;
    case 'md':
    case 'txt':
      return <FileText size={13.5} color="#93c5fd" style={{ flexShrink: 0 }} />;
    case 'py':
      return <FileCode size={13.5} color="#34d399" style={{ flexShrink: 0 }} />;
    default:
      return <File size={13.5} color="#9ca3af" style={{ flexShrink: 0 }} />;
  }
}

interface InlineCreateState {
  parentDirRel: string;
  kind: 'file' | 'folder';
}

interface ContextMenuState {
  x: number;
  y: number;
  node: WorkspaceNode;
}

const TreeNodeItem: React.FC<{
  node: WorkspaceNode;
  depth: number;
  activeFilePath: string | null;
  selectedPath: string | null;
  renamingPath: string | null;
  inlineCreate: InlineCreateState | null;
  onSelectNode: (node: WorkspaceNode) => void;
  onOpenContextMenu: (e: React.MouseEvent, node: WorkspaceNode) => void;
  onStartInlineCreate: (parentDirRel: string, kind: 'file' | 'folder') => void;
  onCommitInlineCreate: (parentDirRel: string, kind: 'file' | 'folder', name: string) => Promise<void>;
  onCancelInlineCreate: () => void;
  onStartRename: (rel: string) => void;
  onCommitRename: (oldRel: string, newName: string) => Promise<void>;
  onCancelRename: () => void;
  onDeletePath: (rel: string) => void;
  onAddPathToChat: (rel: string) => void;
}> = (p) => {
  const { node, depth } = p;
  const [expanded, setExpanded] = useState(depth < 2);
  const [draftName, setDraftName] = useState(node.name);
  const [createDraft, setCreateDraft] = useState('');
  const submittingRef = React.useRef(false);

  const isRenaming = p.renamingPath === node.relativePath && node.relativePath !== '';
  const isCreatingInsideHere =
    node.isDirectory && p.inlineCreate && p.inlineCreate.parentDirRel === node.relativePath;

  React.useEffect(() => {
    if (isCreatingInsideHere && !expanded) {
      setExpanded(true);
    }
  }, [isCreatingInsideHere, expanded]);

  React.useEffect(() => {
    if (isRenaming) setDraftName(node.name);
  }, [isRenaming, node.name]);

  React.useEffect(() => {
    if (isCreatingInsideHere) setCreateDraft('');
  }, [isCreatingInsideHere, p.inlineCreate?.kind]);

  const submitRenameOnce = async () => {
    if (submittingRef.current) return;
    const trimmed = draftName.trim();
    if (!trimmed || trimmed === node.name) {
      p.onCancelRename();
      return;
    }
    submittingRef.current = true;
    try {
      await p.onCommitRename(node.relativePath, trimmed);
    } finally {
      submittingRef.current = false;
    }
  };

  const submitCreateOnce = async () => {
    if (!p.inlineCreate || submittingRef.current) return;
    const trimmed = createDraft.trim();
    if (!trimmed) {
      p.onCancelInlineCreate();
      return;
    }
    submittingRef.current = true;
    try {
      await p.onCommitInlineCreate(p.inlineCreate.parentDirRel, p.inlineCreate.kind, trimmed);
      setCreateDraft('');
    } finally {
      submittingRef.current = false;
    }
  };

  if (node.isDirectory) {
    const isAiFolder = node.name === '.ai';
    const isDirSelected = p.selectedPath === node.relativePath && node.relativePath !== '';
    const childDepth = node.relativePath === '' ? 0 : depth + 1;

    return (
      <div>
        {node.relativePath !== '' && (
          <div
            className={`tree-row ${isDirSelected ? 'selected' : ''}`}
            style={{ paddingLeft: 6 + depth * 13 }}
            tabIndex={0}
            onClick={() => {
              p.onSelectNode(node);
              if (!isRenaming) setExpanded((e) => !e);
            }}
            onContextMenu={(e) => p.onOpenContextMenu(e, node)}
            onKeyDown={(e) => {
              if (e.key === 'F2' && !isRenaming) {
                e.preventDefault();
                p.onStartRename(node.relativePath);
              }
            }}
          >
            {expanded ? <ChevronDown size={13} style={{ flexShrink: 0 }} /> : <ChevronRight size={13} style={{ flexShrink: 0 }} />}
            {expanded ? (
              <FolderOpen size={14} color={isAiFolder ? '#a855f7' : '#e3b341'} style={{ flexShrink: 0 }} />
            ) : (
              <Folder size={14} color={isAiFolder ? '#a855f7' : '#e3b341'} style={{ flexShrink: 0 }} />
            )}

            {isRenaming ? (
              <input
                className="explorer-inline-input"
                autoFocus
                value={draftName}
                onClick={(e) => e.stopPropagation()}
                onChange={(e) => setDraftName(e.target.value)}
                onBlur={submitRenameOnce}
                onKeyDown={(e) => {
                  e.stopPropagation();
                  if (e.key === 'Enter') {
                    e.preventDefault();
                    submitRenameOnce();
                  } else if (e.key === 'Escape') {
                    e.preventDefault();
                    p.onCancelRename();
                  }
                }}
              />
            ) : (
              <>
                <span className="tree-name">{node.name}</span>
                {node.hasPendingDiff && <span className="diff-dot" title="Contains pending AI diff" />}
                <span className="tree-hover-actions" onClick={(e) => e.stopPropagation()}>
                  <button
                    className="tree-action-btn"
                    title="New File inside folder"
                    onClick={() => p.onStartInlineCreate(node.relativePath, 'file')}
                  >
                    <FilePlus size={12} />
                  </button>
                  <button
                    className="tree-action-btn"
                    title="New Folder inside folder"
                    onClick={() => p.onStartInlineCreate(node.relativePath, 'folder')}
                  >
                    <FolderPlus size={12} />
                  </button>
                  <button
                    className="tree-action-btn"
                    title="Rename (F2)"
                    onClick={() => p.onStartRename(node.relativePath)}
                  >
                    <Pencil size={11} />
                  </button>
                  <button
                    className="tree-action-btn"
                    title="Delete folder"
                    onClick={() => {
                      if (window.confirm(`Delete folder '${node.relativePath}' and its contents?`)) {
                        p.onDeletePath(node.relativePath);
                      }
                    }}
                  >
                    <Trash2 size={11} />
                  </button>
                </span>
              </>
            )}
          </div>
        )}

        {(expanded || node.relativePath === '') && (
          <div className="tree-children-group">
            {node.relativePath !== '' && (
              <span className="tree-indent-guide" style={{ left: 12 + depth * 13 }} />
            )}

            {isCreatingInsideHere && p.inlineCreate && (
              <div className="explorer-inline-row" style={{ paddingLeft: 18 + childDepth * 13 }}>
                {p.inlineCreate.kind === 'folder' ? (
                  <Folder size={13.5} color="#e3b341" style={{ flexShrink: 0 }} />
                ) : (
                  renderExplorerFileIcon(createDraft || 'file.ts')
                )}
                <input
                  className="explorer-inline-input"
                  autoFocus
                  placeholder={p.inlineCreate.kind === 'file' ? 'NewFile.tsx' : 'NewFolder'}
                  value={createDraft}
                  onChange={(e) => setCreateDraft(e.target.value)}
                  onBlur={submitCreateOnce}
                  onKeyDown={(e) => {
                    if (e.key === 'Enter') {
                      e.preventDefault();
                      submitCreateOnce();
                    } else if (e.key === 'Escape') {
                      e.preventDefault();
                      p.onCancelInlineCreate();
                    }
                  }}
                />
              </div>
            )}

            {node.children.map((child) => (
              <TreeNodeItem
                key={child.relativePath || child.name}
                {...p}
                node={child}
                depth={childDepth}
              />
            ))}
          </div>
        )}
      </div>
    );
  }

  const isSelected = p.activeFilePath === node.relativePath || p.selectedPath === node.relativePath;
  return (
    <div
      className={`tree-row ${isSelected ? 'selected' : ''}`}
      style={{ paddingLeft: 18 + depth * 13 }}
      tabIndex={0}
      onClick={() => p.onSelectNode(node)}
      onContextMenu={(e) => p.onOpenContextMenu(e, node)}
      onKeyDown={(e) => {
        if (e.key === 'F2' && !isRenaming) {
          e.preventDefault();
          p.onStartRename(node.relativePath);
        }
      }}
      title={node.relativePath}
    >
      {renderExplorerFileIcon(node.name)}

      {isRenaming ? (
        <input
          className="explorer-inline-input"
          autoFocus
          value={draftName}
          onClick={(e) => e.stopPropagation()}
          onChange={(e) => setDraftName(e.target.value)}
          onBlur={submitRenameOnce}
          onKeyDown={(e) => {
            e.stopPropagation();
            if (e.key === 'Enter') {
              e.preventDefault();
              submitRenameOnce();
            } else if (e.key === 'Escape') {
              e.preventDefault();
              p.onCancelRename();
            }
          }}
        />
      ) : (
        <>
          <span className="tree-name">{node.name}</span>
          {node.hasPendingDiff && <span className="diff-dot" title="Pending AI diff review" />}
          {node.gitStatus && <span className={`git-badge ${node.gitStatus}`}>{node.gitStatus}</span>}
          <span className="tree-hover-actions" onClick={(e) => e.stopPropagation()}>
            <button
              className="tree-action-btn"
              title="Add to Chat (@file)"
              onClick={() => p.onAddPathToChat(node.relativePath)}
            >
              <MessageSquarePlus size={11.5} />
            </button>
            <button
              className="tree-action-btn"
              title="Rename (F2)"
              onClick={() => p.onStartRename(node.relativePath)}
            >
              <Pencil size={11} />
            </button>
            <button
              className="tree-action-btn"
              title="Delete file"
              onClick={() => {
                if (window.confirm(`Delete '${node.relativePath}'?`)) {
                  p.onDeletePath(node.relativePath);
                }
              }}
            >
              <Trash2 size={11} />
            </button>
          </span>
        </>
      )}
    </div>
  );
};

export const SidebarPane: React.FC<SidebarPaneProps> = (props) => {
  const [selectedExplorerPath, setSelectedExplorerPath] = useState<string | null>(null);
  const [selectedFolderRel, setSelectedFolderRel] = useState<string>('');
  const [inlineCreate, setInlineCreate] = useState<InlineCreateState | null>(null);
  const [renamingPath, setRenamingPath] = useState<string | null>(null);
  const [ctxMenu, setCtxMenu] = useState<ContextMenuState | null>(null);

  const [searchQuery, setSearchQuery] = useState('');
  const [searchResults, setSearchResults] = useState<CodeSearchHit[]>([]);
  const [searching, setSearching] = useState(false);

  const [commitMessage, setCommitMessage] = useState('');
  const [generatingCommit, setGeneratingCommit] = useState(false);
  const [newBranchName, setNewBranchName] = useState('');
  const [showNewBranch, setShowNewBranch] = useState(false);
  const [showRemoteBox, setShowRemoteBox] = useState(false);
  const [remoteUrlInput, setRemoteUrlInput] = useState('');

  const [newRuleName, setNewRuleName] = useState('');
  const [newRuleContent, setNewRuleContent] = useState('');
  const [newSkillSlash, setNewSkillSlash] = useState('');
  const [newSkillName, setNewSkillName] = useState('');
  const [newSkillBody, setNewSkillBody] = useState('');

  React.useEffect(() => {
    if (!ctxMenu) return;
    const close = () => setCtxMenu(null);
    window.addEventListener('click', close);
    window.addEventListener('blur', close);
    return () => {
      window.removeEventListener('click', close);
      window.removeEventListener('blur', close);
    };
  }, [ctxMenu]);

  const handleCommitInlineCreate = async (parentDirRel: string, kind: 'file' | 'folder', name: string) => {
    const cleanName = name.replace(/^[\\/]+|[\\/]+$/g, '');
    const fullRel = parentDirRel ? `${parentDirRel}/${cleanName}` : cleanName;
    setInlineCreate(null);
    if (!cleanName) return;
    if (kind === 'file') {
      await props.onCreateFile(fullRel);
    } else {
      await props.onCreateFolder(fullRel);
    }
  };

  const handleCommitRename = async (oldRel: string, newName: string) => {
    const clean = newName.replace(/^[\\/]+|[\\/]+$/g, '');
    setRenamingPath(null);
    if (!clean) return;
    const slashIdx = oldRel.lastIndexOf('/');
    const parent = slashIdx >= 0 ? oldRel.slice(0, slashIdx) : '';
    const nextRel = parent ? `${parent}/${clean}` : clean;
    if (nextRel === oldRel) return;
    await props.onRenamePath(oldRel, nextRel);
  };

  const handleSearch = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!searchQuery.trim() || !props.workspacePath) return;
    setSearching(true);
    try {
      const hits = await props.onSearchCode(searchQuery.trim());
      setSearchResults(hits);
    } finally {
      setSearching(false);
    }
  };

  const statusLabels = ['Pending', 'Running', 'Waiting', 'Paused', 'Completed', 'Failed', 'Cancelled'];

  if (props.activeTab === 'explorer') {
    const getParentFolderForNode = (n: WorkspaceNode): string => {
      if (n.isDirectory) return n.relativePath;
      const idx = n.relativePath.lastIndexOf('/');
      return idx >= 0 ? n.relativePath.slice(0, idx) : '';
    };

    return (
      <div className="sidebar-pane" style={{ width: props.width }}>
        <div className="pane-header">
          <span>Explorer</span>
          <div style={{ display: 'flex', gap: 2 }}>
            <button
              className="icon-btn"
              title={selectedFolderRel ? `New File in '${selectedFolderRel}'` : 'New File'}
              onClick={() => setInlineCreate({ parentDirRel: selectedFolderRel, kind: 'file' })}
            >
              <FilePlus size={14} />
            </button>
            <button
              className="icon-btn"
              title={selectedFolderRel ? `New Folder in '${selectedFolderRel}'` : 'New Folder'}
              onClick={() => setInlineCreate({ parentDirRel: selectedFolderRel, kind: 'folder' })}
            >
              <FolderPlus size={14} />
            </button>
            <button className="icon-btn" title="Open Workspace Folder" onClick={props.onOpenFolderPicker}>
              <FolderOpen size={14} />
            </button>
            <button className="icon-btn" title="Refresh" onClick={props.onRefreshWorkspace}>
              <RefreshCw size={14} />
            </button>
            <button className="icon-btn" title="Daralt / Gizle (Sol Panel)" onClick={props.onCollapse}>
              <PanelLeftClose size={14} />
            </button>
          </div>
        </div>

        <div
          className="sidebar-body"
          onClick={(e) => {
            if (e.target === e.currentTarget) {
              setSelectedExplorerPath(null);
              setSelectedFolderRel('');
            }
          }}
          onContextMenu={(e) => {
            if (e.target === e.currentTarget && props.tree) {
              e.preventDefault();
              setCtxMenu({ x: e.clientX, y: e.clientY, node: props.tree });
            }
          }}
        >
          {!props.workspacePath ? (
            <div style={{ padding: 14, color: 'var(--text-muted)', textAlign: 'center' }}>
              <p>No workspace opened.</p>
              <button className="btn btn-primary" onClick={props.onOpenFolderPicker}>
                <FolderOpen size={13} /> Open Folder
              </button>
            </div>
          ) : props.tree ? (
            <TreeNodeItem
              node={props.tree}
              depth={0}
              activeFilePath={props.activeFilePath}
              selectedPath={selectedExplorerPath}
              renamingPath={renamingPath}
              inlineCreate={inlineCreate}
              onSelectNode={(n) => {
                setSelectedExplorerPath(n.relativePath);
                setSelectedFolderRel(getParentFolderForNode(n));
                if (!n.isDirectory) {
                  props.onSelectFile(n.relativePath);
                }
              }}
              onOpenContextMenu={(e, n) => {
                e.preventDefault();
                e.stopPropagation();
                setSelectedExplorerPath(n.relativePath);
                setSelectedFolderRel(getParentFolderForNode(n));
                setCtxMenu({
                  x: Math.min(e.clientX, window.innerWidth - 210),
                  y: Math.min(e.clientY, window.innerHeight - 230),
                  node: n
                });
              }}
              onStartInlineCreate={(parentDirRel, kind) => setInlineCreate({ parentDirRel, kind })}
              onCommitInlineCreate={handleCommitInlineCreate}
              onCancelInlineCreate={() => setInlineCreate(null)}
              onStartRename={(rel) => setRenamingPath(rel)}
              onCommitRename={handleCommitRename}
              onCancelRename={() => setRenamingPath(null)}
              onDeletePath={props.onDeletePath}
              onAddPathToChat={props.onAddPathToChat}
            />
          ) : (
            <div style={{ padding: 12, color: 'var(--text-muted)' }}>Loading workspace tree...</div>
          )}
        </div>

        {ctxMenu && (
          <div
            className="explorer-context-menu"
            style={{ left: ctxMenu.x, top: ctxMenu.y }}
            onClick={(e) => e.stopPropagation()}
          >
            <button
              className="explorer-ctx-item"
              onClick={() => {
                const parent = getParentFolderForNode(ctxMenu.node);
                setCtxMenu(null);
                setInlineCreate({ parentDirRel: parent, kind: 'file' });
              }}
            >
              <span style={{ display: 'inline-flex', alignItems: 'center', gap: 7 }}>
                <FilePlus size={13} /> New File...
              </span>
            </button>
            <button
              className="explorer-ctx-item"
              onClick={() => {
                const parent = getParentFolderForNode(ctxMenu.node);
                setCtxMenu(null);
                setInlineCreate({ parentDirRel: parent, kind: 'folder' });
              }}
            >
              <span style={{ display: 'inline-flex', alignItems: 'center', gap: 7 }}>
                <FolderPlus size={13} /> New Folder...
              </span>
            </button>

            {ctxMenu.node.relativePath !== '' && (
              <>
                <div className="explorer-ctx-sep" />
                {!ctxMenu.node.isDirectory && (
                  <button
                    className="explorer-ctx-item"
                    onClick={() => {
                      const rel = ctxMenu.node.relativePath;
                      setCtxMenu(null);
                      props.onAddPathToChat(rel);
                    }}
                  >
                    <span style={{ display: 'inline-flex', alignItems: 'center', gap: 7 }}>
                      <MessageSquarePlus size={13} /> Add to Chat (@)
                    </span>
                  </button>
                )}
                <button
                  className="explorer-ctx-item"
                  onClick={() => {
                    navigator.clipboard.writeText(ctxMenu.node.relativePath);
                    setCtxMenu(null);
                  }}
                >
                  <span style={{ display: 'inline-flex', alignItems: 'center', gap: 7 }}>
                    <Copy size={13} /> Copy Relative Path
                  </span>
                </button>
                <div className="explorer-ctx-sep" />
                <button
                  className="explorer-ctx-item"
                  onClick={() => {
                    const rel = ctxMenu.node.relativePath;
                    setCtxMenu(null);
                    setRenamingPath(rel);
                  }}
                >
                  <span style={{ display: 'inline-flex', alignItems: 'center', gap: 7 }}>
                    <Pencil size={13} /> Rename
                  </span>
                  <span className="explorer-ctx-shortcut">F2</span>
                </button>
                <button
                  className="explorer-ctx-item danger"
                  onClick={() => {
                    const rel = ctxMenu.node.relativePath;
                    const isDir = ctxMenu.node.isDirectory;
                    setCtxMenu(null);
                    if (window.confirm(`Delete ${isDir ? 'folder' : 'file'} '${rel}'?`)) {
                      props.onDeletePath(rel);
                    }
                  }}
                >
                  <span style={{ display: 'inline-flex', alignItems: 'center', gap: 7 }}>
                    <Trash2 size={13} /> Delete
                  </span>
                </button>
              </>
            )}
          </div>
        )}
      </div>
    );
  }

  if (props.activeTab === 'search') {
    return (
      <div className="sidebar-pane" style={{ width: props.width }}>
        <div className="pane-header">
          <span>Codebase Search</span>
          <button className="icon-btn" title="Daralt / Gizle (Sol Panel)" onClick={props.onCollapse}>
            <PanelLeftClose size={14} />
          </button>
        </div>
        <div className="sidebar-body" style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
          <form onSubmit={handleSearch} style={{ display: 'flex', gap: 5 }}>
            <input
              className="input-field"
              style={{ flex: 1 }}
              placeholder="Search symbols or text..."
              value={searchQuery}
              onChange={(e) => setSearchQuery(e.target.value)}
            />
            <button type="submit" className="btn btn-primary" disabled={searching}>
              <Search size={13} />
            </button>
          </form>
          <div style={{ fontSize: 11, color: 'var(--text-muted)' }}>
            {searching ? 'Searching...' : `${searchResults.length} match(es)`}
          </div>
          {searchResults.map((hit, idx) => (
            <div
              key={`${hit.relativePath}-${hit.lineNumber}-${idx}`}
              className="tool-pill"
              style={{ cursor: 'pointer' }}
              onClick={() => props.onSelectFile(hit.relativePath)}
            >
              <div style={{ fontWeight: 600, color: 'var(--accent)', fontSize: 11.5 }}>
                {hit.relativePath}:{hit.lineNumber}
              </div>
              <div style={{ fontFamily: 'var(--font-mono)', fontSize: 11, color: 'var(--text-secondary)', overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
                {hit.linePreview}
              </div>
            </div>
          ))}
        </div>
      </div>
    );
  }

  if (props.activeTab === 'git') {
    const gs = props.gitStatus;
    const staged = gs?.changes.filter((c) => c.isStaged) ?? [];
    const unstaged = gs?.changes.filter((c) => !c.isStaged) ?? [];

    return (
      <div className="sidebar-pane" style={{ width: props.width }}>
        <div className="pane-header">
          <span>Source Control (Git)</span>
          <div style={{ display: 'flex', gap: 2 }}>
            <button className="icon-btn" onClick={props.onRefreshWorkspace} title="Refresh Git">
              <RefreshCw size={14} />
            </button>
            <button className="icon-btn" title="Daralt / Gizle (Sol Panel)" onClick={props.onCollapse}>
              <PanelLeftClose size={14} />
            </button>
          </div>
        </div>
        <div className="sidebar-body" style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
          {!gs?.isGitRepo ? (
            <div className="setting-card">
              <div style={{ color: 'var(--text-secondary)' }}>Current folder is not a Git repository.</div>
              <button className="btn btn-primary" onClick={props.onGitInit}>
                <GitBranch size={13} /> Initialize Git Repository
              </button>
            </div>
          ) : (
            <>
              <div style={{ display: 'flex', gap: 5, alignItems: 'center' }}>
                <GitBranch size={14} color="var(--accent)" />
                <select
                  className="select-field"
                  style={{ flex: 1 }}
                  value={gs.currentBranch}
                  onChange={(e) => props.onGitCheckout(e.target.value, false)}
                >
                  {gs.branches.length === 0 && <option value={gs.currentBranch}>{gs.currentBranch || 'main'}</option>}
                  {gs.branches.map((b) => (
                    <option key={b} value={b}>{b}</option>
                  ))}
                </select>
                <button className="btn" title="New Branch" onClick={() => setShowNewBranch((s) => !s)}>
                  <Plus size={13} />
                </button>
              </div>

              {showNewBranch && (
                <div style={{ display: 'flex', gap: 4 }}>
                  <input
                    className="input-field"
                    style={{ flex: 1 }}
                    placeholder="feature/my-branch"
                    value={newBranchName}
                    onChange={(e) => setNewBranchName(e.target.value)}
                  />
                  <button
                    className="btn btn-primary"
                    onClick={async () => {
                      if (newBranchName.trim()) {
                        await props.onGitCheckout(newBranchName.trim(), true);
                        setNewBranchName('');
                        setShowNewBranch(false);
                      }
                    }}
                  >
                    Create
                  </button>
                </div>
              )}

              <div style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
                <textarea
                  className="input-field"
                  rows={3}
                  placeholder="Commit message (or generate with AI)..."
                  value={commitMessage}
                  onChange={(e) => setCommitMessage(e.target.value)}
                />
                <div style={{ display: 'flex', gap: 5 }}>
                  <button
                    className="btn"
                    style={{ flex: 1 }}
                    disabled={generatingCommit}
                    onClick={async () => {
                      setGeneratingCommit(true);
                      try {
                        const msg = await props.onGitGenerateCommitMsg();
                        setCommitMessage(msg);
                      } finally {
                        setGeneratingCommit(false);
                      }
                    }}
                  >
                    <Sparkles size={13} color="var(--purple)" />
                    {generatingCommit ? 'Generating...' : 'AI Message'}
                  </button>
                  <button
                    className="btn btn-primary"
                    style={{ flex: 1 }}
                    disabled={!commitMessage.trim()}
                    onClick={async () => {
                      await props.onGitCommit(commitMessage.trim());
                      setCommitMessage('');
                    }}
                  >
                    <GitCommit size={13} /> Commit
                  </button>
                </div>
                <div style={{ display: 'flex', gap: 5 }}>
                  <button className="btn" style={{ flex: 1, fontSize: 11.5 }} onClick={props.onGitFetch} title="Uzak depoyu güncelle (git fetch)">
                    <RefreshCw size={11} /> Fetch
                  </button>
                  <button className="btn" style={{ flex: 1, fontSize: 11.5 }} onClick={props.onGitPull}>
                    <Download size={11} /> Pull{gs.behind > 0 ? ` ↓${gs.behind}` : ''}
                  </button>
                  <button className="btn" style={{ flex: 1, fontSize: 11.5 }} onClick={props.onGitPush}>
                    <Upload size={11} /> Push{gs.ahead > 0 ? ` ↑${gs.ahead}` : ''}
                  </button>
                </div>

                <div style={{ display: 'flex', gap: 5 }}>
                  <button className="btn" style={{ flex: 1, fontSize: 11 }} onClick={props.onGitStageAll} title="Stage All Changes">
                    + Stage All
                  </button>
                  <button className="btn" style={{ flex: 1, fontSize: 11 }} onClick={props.onGitStash} title="Değişiklikleri geçici sakla (git stash)">
                    Stash
                  </button>
                  <button className="btn" style={{ flex: 1, fontSize: 11 }} onClick={props.onGitStashPop} title="Saklanan değişiklikleri geri al (git stash pop)">
                    Pop
                  </button>
                </div>

                <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
                  <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', fontSize: 11, color: 'var(--text-muted)' }}>
                    <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }} title={props.gitRemoteUrl || 'Remote bağlı değil'}>
                      origin: <code>{props.gitRemoteUrl || '(bağlı değil)'}</code>
                    </span>
                    <button
                      className="icon-btn"
                      style={{ fontSize: 10.5, padding: '1px 5px' }}
                      onClick={() => {
                        setRemoteUrlInput(props.gitRemoteUrl || '');
                        setShowRemoteBox((v) => !v);
                      }}
                    >
                      {props.gitRemoteUrl ? 'Değiştir' : '+ Bağla'}
                    </button>
                  </div>
                  {showRemoteBox && (
                    <div style={{ display: 'flex', gap: 4 }}>
                      <input
                        className="input-field"
                        style={{ flex: 1, fontSize: 11.5 }}
                        placeholder="https://github.com/user/repo.git"
                        value={remoteUrlInput}
                        onChange={(e) => setRemoteUrlInput(e.target.value)}
                      />
                      <button
                        className="btn btn-primary"
                        style={{ padding: '3px 8px', fontSize: 11.5 }}
                        onClick={async () => {
                          if (!remoteUrlInput.trim()) return;
                          await props.onGitSetRemote(remoteUrlInput.trim());
                          setShowRemoteBox(false);
                        }}
                      >
                        Kaydet
                      </button>
                    </div>
                  )}
                </div>
              </div>

              {staged.length > 0 && (
                <div>
                  <div style={{ fontSize: 11, fontWeight: 700, color: 'var(--text-muted)', marginBottom: 4 }}>
                    STAGED CHANGES ({staged.length})
                  </div>
                  {staged.map((f) => (
                    <div key={`st-${f.relativePath}`} className="tree-row" onClick={() => props.onViewGitDiff(f.relativePath, true)}>
                      <span className={`git-badge ${f.displayStatus}`}>{f.displayStatus}</span>
                      <span className="tree-name">{f.relativePath}</span>
                      <button className="icon-btn" title="Unstage" onClick={(e) => { e.stopPropagation(); props.onGitUnstage(f.relativePath); }}>
                        -
                      </button>
                    </div>
                  ))}
                </div>
              )}

              <div>
                <div style={{ fontSize: 11, fontWeight: 700, color: 'var(--text-muted)', marginBottom: 4 }}>
                  CHANGES ({unstaged.length})
                </div>
                {unstaged.length === 0 && <div style={{ fontSize: 12, color: 'var(--text-muted)' }}>Working tree clean</div>}
                {unstaged.map((f) => (
                  <div key={`un-${f.relativePath}`} className="tree-row" onClick={() => props.onViewGitDiff(f.relativePath, false)}>
                    <span className={`git-badge ${f.displayStatus}`}>{f.displayStatus}</span>
                    <span className="tree-name">{f.relativePath}</span>
                    <button className="icon-btn" title="Stage" onClick={(e) => { e.stopPropagation(); props.onGitStage(f.relativePath); }}>
                      <Plus size={12} />
                    </button>
                    <button
                      className="icon-btn"
                      title="Discard changes"
                      onClick={(e) => {
                        e.stopPropagation();
                        if (window.confirm(`Discard uncommitted changes in '${f.relativePath}'?`)) {
                          props.onGitDiscard(f.relativePath);
                        }
                      }}
                    >
                      <RotateCcw size={11} />
                    </button>
                  </div>
                ))}
              </div>

              {gs.recentCommits.length > 0 && (
                <div>
                  <div style={{ fontSize: 11, fontWeight: 700, color: 'var(--text-muted)', marginBottom: 4 }}>
                    RECENT COMMITS
                  </div>
                  {gs.recentCommits.slice(0, 6).map((c) => (
                    <div key={c.hash} className="tool-pill" style={{ padding: '4px 7px' }}>
                      <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: 10.5, color: 'var(--accent)' }}>
                        <span>{c.hash}</span>
                        <span>{c.relativeDate}</span>
                      </div>
                      <div style={{ fontSize: 11.5, color: 'var(--text-primary)' }}>{c.message}</div>
                    </div>
                  ))}
                </div>
              )}
            </>
          )}
        </div>
      </div>
    );
  }

  if (props.activeTab === 'customize') {
    return (
      <div className="sidebar-pane" style={{ width: props.width }}>
        <div className="pane-header">
          <span>Rules & Skills (SKILL.md)</span>
          <button className="icon-btn" title="Daralt / Gizle (Sol Panel)" onClick={props.onCollapse}>
            <PanelLeftClose size={14} />
          </button>
        </div>
        <div className="sidebar-body" style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
          <div>
            <div style={{ fontSize: 11, fontWeight: 700, color: 'var(--text-muted)', marginBottom: 6 }}>
              ACTIVE CODING RULES ({props.rules.length})
            </div>
            {props.rules.map((r) => (
              <div key={r.id} className="tool-pill">
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                  <strong>{r.name}</strong>
                  <div style={{ display: 'flex', gap: 4 }}>
                    <input
                      type="checkbox"
                      checked={r.isEnabled}
                      onChange={(e) => props.onSaveRule({ ...r, isEnabled: e.target.checked })}
                    />
                    <button className="icon-btn" onClick={() => props.onDeleteRule(r.id)}>
                      <Trash2 size={11} />
                    </button>
                  </div>
                </div>
                <div style={{ color: 'var(--text-secondary)', marginTop: 3 }}>{r.content}</div>
              </div>
            ))}
            <div style={{ display: 'flex', flexDirection: 'column', gap: 4, marginTop: 6 }}>
              <input
                className="input-field"
                placeholder="New rule title (e.g. Clean Architecture)"
                value={newRuleName}
                onChange={(e) => setNewRuleName(e.target.value)}
              />
              <textarea
                className="input-field"
                rows={2}
                placeholder="Always inject interfaces and write XML docs..."
                value={newRuleContent}
                onChange={(e) => setNewRuleContent(e.target.value)}
              />
              <button
                className="btn"
                onClick={async () => {
                  if (!newRuleName.trim() || !newRuleContent.trim()) return;
                  await props.onSaveRule({ name: newRuleName.trim(), scope: 'global', content: newRuleContent.trim(), isEnabled: true });
                  setNewRuleName('');
                  setNewRuleContent('');
                }}
              >
                <Plus size={12} /> Add Rule
              </button>
            </div>
          </div>

          <div>
            <div style={{ fontSize: 11, fontWeight: 700, color: 'var(--text-muted)', marginBottom: 6 }}>
              SLASH SKILLS ({props.skills.length})
            </div>
            {props.skills.map((s) => (
              <div key={s.id} className="tool-pill">
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                  <span style={{ color: 'var(--accent)', fontWeight: 700 }}>/{s.slashCommand}</span>
                  <div style={{ display: 'flex', gap: 4 }}>
                    <button className="btn" style={{ padding: '1px 6px', fontSize: 10.5 }} onClick={() => props.onInvokeSkillInChat(s.slashCommand)}>
                      <Play size={10} /> Use
                    </button>
                    {!s.id.startsWith('ws-skill-') && (
                      <button className="icon-btn" onClick={() => props.onDeleteSkill(s.id)}>
                        <Trash2 size={11} />
                      </button>
                    )}
                  </div>
                </div>
                <div style={{ fontWeight: 600, marginTop: 2 }}>{s.name}</div>
                <div style={{ color: 'var(--text-secondary)', fontSize: 11 }}>{s.description}</div>
              </div>
            ))}

            <div style={{ display: 'flex', flexDirection: 'column', gap: 4, marginTop: 6 }}>
              <input
                className="input-field"
                placeholder="slash-command (e.g. sql-optimize)"
                value={newSkillSlash}
                onChange={(e) => setNewSkillSlash(e.target.value)}
              />
              <input
                className="input-field"
                placeholder="Skill Title"
                value={newSkillName}
                onChange={(e) => setNewSkillName(e.target.value)}
              />
              <textarea
                className="input-field"
                rows={2}
                placeholder="Step-by-step SKILL.md instructions..."
                value={newSkillBody}
                onChange={(e) => setNewSkillBody(e.target.value)}
              />
              <button
                className="btn"
                onClick={async () => {
                  if (!newSkillSlash.trim() || !newSkillBody.trim()) return;
                  await props.onSaveSkill({
                    slashCommand: newSkillSlash.trim(),
                    name: newSkillName.trim() || newSkillSlash.trim(),
                    description: 'Custom procedural skill',
                    instructionsMarkdown: newSkillBody.trim(),
                    isEnabled: true
                  });
                  setNewSkillSlash('');
                  setNewSkillName('');
                  setNewSkillBody('');
                }}
              >
                <Plus size={12} /> Add Skill
              </button>
            </div>
          </div>
        </div>
      </div>
    );
  }

  return (
    <div className="sidebar-pane" style={{ width: props.width }}>
      <div className="pane-header">
        <span>Multi-Agent Manager</span>
        <button className="icon-btn" title="Daralt / Gizle (Sol Panel)" onClick={props.onCollapse}>
          <PanelLeftClose size={14} />
        </button>
      </div>
      <div className="sidebar-body" style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
        {props.agentJobs.length === 0 ? (
          <div style={{ color: 'var(--text-muted)', padding: 10 }}>
            No agent jobs executed yet. Run a task in Agent or Multitask mode to monitor sub-agents live.
          </div>
        ) : (
          props.agentJobs.map((job) => (
            <div key={job.id} className="setting-card" style={{ padding: 10, gap: 6 }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                <div style={{ display: 'flex', alignItems: 'center', gap: 5, fontWeight: 600 }}>
                  <Bot size={13} color="var(--accent)" />
                  <span>{job.name}</span>
                </div>
                <span className="chip">{statusLabels[job.status] ?? 'Unknown'}</span>
              </div>
              <div style={{ fontSize: 11, color: 'var(--text-muted)' }}>
                Role: {job.role} · Model: {job.modelId} · Tokens: {job.totalTokens}
              </div>
              {job.modifiedFiles.length > 0 && (
                <div style={{ fontSize: 11, color: 'var(--success)' }}>
                  Modified: {job.modifiedFiles.join(', ')}
                </div>
              )}
              {job.logs.length > 0 && (
                <div style={{ fontSize: 10.5, fontFamily: 'var(--font-mono)', color: 'var(--text-secondary)', maxHeight: 70, overflowY: 'auto' }}>
                  {job.logs.slice(-4).map((l, i) => <div key={i}>{l}</div>)}
                </div>
              )}
              {job.status === 1 && (
                <button className="btn btn-danger" style={{ alignSelf: 'flex-start', padding: '2px 8px' }} onClick={() => props.onCancelJob(job.id)}>
                  <XCircle size={12} /> Cancel Agent
                </button>
              )}
            </div>
          ))
        )}
      </div>
    </div>
  );
};
