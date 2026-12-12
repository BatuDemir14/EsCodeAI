import React, { useState } from 'react';
import {
  ChevronDown,
  ChevronRight,
  FileCode,
  FilePlus,
  Folder,
  FolderOpen,
  FolderPlus,
  GitBranch,
  GitCommit,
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
  onSearchCode: (query: string) => Promise<CodeSearchHit[]>;
  gitStatus: GitStatusSummary | null;
  onGitStage: (path: string) => Promise<void>;
  onGitStageAll: () => Promise<void>;
  onGitUnstage: (path: string) => Promise<void>;
  onGitDiscard: (path: string) => Promise<void>;
  onGitCommit: (msg: string) => Promise<void>;
  onGitGenerateCommitMsg: () => Promise<string>;
  onGitCheckout: (branch: string, createNew: boolean) => Promise<void>;
  onGitPush: () => Promise<void>;
  onGitPull: () => Promise<void>;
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

const TreeNodeItem: React.FC<{
  node: WorkspaceNode;
  depth: number;
  activeFilePath: string | null;
  onSelectFile: (rel: string) => void;
  onDeletePath: (rel: string) => void;
}> = ({ node, depth, activeFilePath, onSelectFile, onDeletePath }) => {
  const [expanded, setExpanded] = useState(depth < 2);

  if (node.isDirectory) {
    return (
      <div>
        {node.relativePath !== '' && (
          <div
            className="tree-row"
            style={{ paddingLeft: 6 + depth * 12 }}
            onClick={() => setExpanded((e) => !e)}
          >
            {expanded ? <ChevronDown size={13} /> : <ChevronRight size={13} />}
            {expanded ? <FolderOpen size={14} color="#e3b341" /> : <Folder size={14} color="#e3b341" />}
            <span className="tree-name">{node.name}</span>
            {node.hasPendingDiff && <span className="diff-dot" title="Contains pending AI diff" />}
          </div>
        )}
        {(expanded || node.relativePath === '') &&
          node.children.map((child) => (
            <TreeNodeItem
              key={child.relativePath || child.name}
              node={child}
              depth={node.relativePath === '' ? 0 : depth + 1}
              activeFilePath={activeFilePath}
              onSelectFile={onSelectFile}
              onDeletePath={onDeletePath}
            />
          ))}
      </div>
    );
  }

  const isSelected = activeFilePath === node.relativePath;
  return (
    <div
      className={`tree-row ${isSelected ? 'selected' : ''}`}
      style={{ paddingLeft: 16 + depth * 12 }}
      onClick={() => onSelectFile(node.relativePath)}
      title={node.relativePath}
    >
      <FileCode size={13} color="#6cb6ff" />
      <span className="tree-name">{node.name}</span>
      {node.hasPendingDiff && <span className="diff-dot" title="Pending AI diff review" />}
      {node.gitStatus && (
        <span className={`git-badge ${node.gitStatus}`}>{node.gitStatus}</span>
      )}
      <button
        className="icon-btn"
        style={{ padding: 1, opacity: 0.55 }}
        title="Delete file"
        onClick={(e) => {
          e.stopPropagation();
          if (window.confirm(`Delete '${node.relativePath}'?`)) {
            onDeletePath(node.relativePath);
          }
        }}
      >
        <Trash2 size={11} />
      </button>
    </div>
  );
};

export const SidebarPane: React.FC<SidebarPaneProps> = (props) => {
  const [newItemType, setNewItemType] = useState<'file' | 'folder' | null>(null);
  const [newItemPath, setNewItemPath] = useState('');

  const [searchQuery, setSearchQuery] = useState('');
  const [searchResults, setSearchResults] = useState<CodeSearchHit[]>([]);
  const [searching, setSearching] = useState(false);

  const [commitMessage, setCommitMessage] = useState('');
  const [generatingCommit, setGeneratingCommit] = useState(false);
  const [newBranchName, setNewBranchName] = useState('');
  const [showNewBranch, setShowNewBranch] = useState(false);

  const [newRuleName, setNewRuleName] = useState('');
  const [newRuleContent, setNewRuleContent] = useState('');
  const [newSkillSlash, setNewSkillSlash] = useState('');
  const [newSkillName, setNewSkillName] = useState('');
  const [newSkillBody, setNewSkillBody] = useState('');

  const handleCreateSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!newItemPath.trim()) return;
    if (newItemType === 'file') {
      await props.onCreateFile(newItemPath.trim());
    } else if (newItemType === 'folder') {
      await props.onCreateFolder(newItemPath.trim());
    }
    setNewItemPath('');
    setNewItemType(null);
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
    return (
      <div className="sidebar-pane" style={{ width: props.width }}>
        <div className="pane-header">
          <span>Explorer</span>
          <div style={{ display: 'flex', gap: 2 }}>
            <button className="icon-btn" title="New File" onClick={() => setNewItemType('file')}>
              <FilePlus size={14} />
            </button>
            <button className="icon-btn" title="New Folder" onClick={() => setNewItemType('folder')}>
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

        {newItemType && (
          <form onSubmit={handleCreateSubmit} style={{ padding: 8, borderBottom: '1px solid var(--border-subtle)', display: 'flex', gap: 4 }}>
            <input
              className="input-field"
              style={{ flex: 1 }}
              autoFocus
              placeholder={newItemType === 'file' ? 'src/NewFile.cs' : 'src/NewFolder'}
              value={newItemPath}
              onChange={(e) => setNewItemPath(e.target.value)}
            />
            <button type="submit" className="btn btn-primary" style={{ padding: '4px 8px' }}>Add</button>
            <button type="button" className="btn" style={{ padding: '4px 6px' }} onClick={() => setNewItemType(null)}>✕</button>
          </form>
        )}

        <div className="sidebar-body">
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
              onSelectFile={props.onSelectFile}
              onDeletePath={props.onDeletePath}
            />
          ) : (
            <div style={{ padding: 12, color: 'var(--text-muted)' }}>Loading workspace tree...</div>
          )}
        </div>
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
                  <button className="btn" style={{ flex: 1 }} onClick={props.onGitPull}>
                    <Download size={12} /> Pull
                  </button>
                  <button className="btn" style={{ flex: 1 }} onClick={props.onGitPush}>
                    <Upload size={12} /> Push
                  </button>
                  <button className="btn" onClick={props.onGitStageAll} title="Stage All">
                    + All
                  </button>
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
