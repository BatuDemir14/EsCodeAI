import React, { useState } from 'react';
import Editor, { DiffEditor } from '@monaco-editor/react';
import {
  Check,
  CheckCheck,
  Code2,
  FileDiff,
  Save,
  ShieldAlert,
  Sparkles,
  Terminal as TerminalIcon,
  Wand2,
  X,
  ChevronUp,
  ChevronDown,
  Maximize2,
  Minimize2
} from 'lucide-react';
import type { AuditLogEntry, PendingDiffChange } from '../types/api';

export interface OpenEditorFile {
  relativePath: string;
  content: string;
  savedContent: string;
}

interface EditorAndDiffPaneProps {
  theme: 'dark' | 'light';
  workspacePath: string;
  openFiles: OpenEditorFile[];
  activeFilePath: string | null;
  onSelectTab: (path: string) => void;
  onCloseTab: (path: string) => void;
  onChangeFileContent: (path: string, newContent: string) => void;
  onSaveFile: (path: string) => Promise<void>;
  onSelectedCodeChange: (selected: string) => void;
  onRunInlineEdit: (instruction: string, selectedCode: string) => Promise<{ replacementCode: string; explanation: string } | null>;
  activeDiffView: {
    title: string;
    original: string;
    modified: string;
    language: string;
    pendingDiffId?: string;
  } | null;
  onCloseDiffView: () => void;
  pendingDiffs: PendingDiffChange[];
  onInspectPendingDiff: (diff: PendingDiffChange) => void;
  onAcceptDiff: (id: string) => Promise<void>;
  onRejectDiff: (id: string) => Promise<void>;
  onAcceptAllDiffs: () => Promise<void>;
  onRejectAllDiffs: () => Promise<void>;
  showBottomDock: boolean;
  bottomDockHeight: number;
  isBottomDockMaximized: boolean;
  isResizingBottomDock: boolean;
  onStartResizeBottomDock: (e: React.MouseEvent) => void;
  onResetBottomDockHeight: () => void;
  onToggleMaximizeBottomDock: () => void;
  onToggleBottomDock: () => void;
  terminalHistory: string;
  onRunTerminalCommand: (cmd: string) => Promise<void>;
  auditLogs: AuditLogEntry[];
}

export function detectLanguage(filePath: string): string {
  const ext = filePath.split('.').pop()?.toLowerCase() ?? '';
  const map: Record<string, string> = {
    ts: 'typescript',
    tsx: 'typescript',
    js: 'javascript',
    jsx: 'javascript',
    cs: 'csharp',
    py: 'python',
    json: 'json',
    md: 'markdown',
    html: 'html',
    css: 'css',
    sql: 'sql',
    yml: 'yaml',
    yaml: 'yaml',
    xml: 'xml',
    csproj: 'xml',
    sh: 'shell',
    ps1: 'powershell'
  };
  return map[ext] || 'plaintext';
}

export const EditorAndDiffPane: React.FC<EditorAndDiffPaneProps> = (props) => {
  const [dockTab, setDockTab] = useState<'terminal' | 'diffs' | 'audit'>('terminal');
  const [terminalCmd, setTerminalCmd] = useState('');
  const [runningCmd, setRunningCmd] = useState(false);

  const [showInlineBar, setShowInlineBar] = useState(false);
  const [inlinePrompt, setInlinePrompt] = useState('');
  const [inlineBusy, setInlineBusy] = useState(false);
  const [currentSelection, setCurrentSelection] = useState('');
  const [sideBySideDiff, setSideBySideDiff] = useState(false);

  const activeFile = props.openFiles.find((f) => f.relativePath === props.activeFilePath) ?? null;
  const activePendingDiff = activeFile
    ? props.pendingDiffs.find((d) => d.relativePath === activeFile.relativePath && d.status === 0)
    : undefined;

  const monacoTheme = props.theme === 'light' ? 'light' : 'vs-dark';

  const handleTerminalSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!terminalCmd.trim() || runningCmd) return;
    const cmd = terminalCmd.trim();
    setTerminalCmd('');
    setRunningCmd(true);
    try {
      await props.onRunTerminalCommand(cmd);
    } finally {
      setRunningCmd(false);
    }
  };

  const handleInlineSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!inlinePrompt.trim() || !activeFile || inlineBusy) return;
    setInlineBusy(true);
    try {
      const targetSnippet = currentSelection || activeFile.content;
      const res = await props.onRunInlineEdit(inlinePrompt.trim(), targetSnippet);
      if (res) {
        const updated = currentSelection
          ? activeFile.content.replace(currentSelection, res.replacementCode)
          : res.replacementCode;
        props.onChangeFileContent(activeFile.relativePath, updated);
        setShowInlineBar(false);
        setInlinePrompt('');
      }
    } finally {
      setInlineBusy(false);
    }
  };

  return (
    <div className="center-pane">
      {/* Editor Multi-Tab Bar */}
      <div className="editor-tabs">
        {props.openFiles.map((f) => {
          const isDirty = f.content !== f.savedContent;
          const isActive = !props.activeDiffView && f.relativePath === props.activeFilePath;
          const baseName = f.relativePath.split('/').pop() ?? f.relativePath;
          return (
            <div
              key={f.relativePath}
              className={`editor-tab ${isActive ? 'active' : ''}`}
              onClick={() => {
                props.onCloseDiffView();
                props.onSelectTab(f.relativePath);
              }}
              title={f.relativePath}
            >
              <Code2 size={13} color="#6cb6ff" />
              <span>{baseName}</span>
              {isDirty && <span style={{ color: 'var(--warning)', fontWeight: 700 }}>●</span>}
              <button
                className="icon-btn"
                style={{ padding: 1 }}
                onClick={(e) => {
                  e.stopPropagation();
                  props.onCloseTab(f.relativePath);
                }}
              >
                <X size={12} />
              </button>
            </div>
          );
        })}

        {props.activeDiffView && (
          <div className="editor-tab active">
            <FileDiff size={13} color="var(--accent)" />
            <span>Diff: {props.activeDiffView.title}</span>
            <button className="icon-btn" style={{ padding: 1 }} onClick={props.onCloseDiffView}>
              <X size={12} />
            </button>
          </div>
        )}
      </div>

      {/* Breadcrumb & Review Control Bar */}
      {(activeFile || props.activeDiffView) && (
        <div className="breadcrumb-bar">
          <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
            <span>{props.activeDiffView ? props.activeDiffView.title : activeFile?.relativePath}</span>
            {activePendingDiff && !props.activeDiffView && (
              <span className="chip" style={{ borderColor: 'var(--accent)', color: 'var(--accent)' }}>
                AI Change (+{activePendingDiff.addedLines} / -{activePendingDiff.removedLines})
              </span>
            )}
          </div>

          <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
            {activeFile && !props.activeDiffView && (
              <>
                <button
                  className="btn"
                  style={{ padding: '3px 8px' }}
                  onClick={() => setShowInlineBar((v) => !v)}
                  title="AI Inline Edit (Ctrl+K)"
                >
                  <Wand2 size={12} color="var(--purple)" /> Inline Edit (Ctrl+K)
                </button>
                <button
                  className="btn"
                  style={{ padding: '3px 8px' }}
                  onClick={() => props.onSaveFile(activeFile.relativePath)}
                  title="Save File (Ctrl+S)"
                >
                  <Save size={12} /> Save
                </button>
              </>
            )}

            {activePendingDiff && !props.activeDiffView && (
              <button
                className="btn"
                style={{ padding: '3px 8px' }}
                onClick={() => props.onInspectPendingDiff(activePendingDiff)}
              >
                <FileDiff size={12} /> Compare Diff
              </button>
            )}

            {props.activeDiffView && (
              <button
                className="btn"
                style={{ padding: '3px 8px' }}
                onClick={() => setSideBySideDiff((v) => !v)}
                title="Satır İçi (Inline) veya Yan Yana (Side-by-Side) Diff görünümü"
              >
                <FileDiff size={12} /> {sideBySideDiff ? 'Inline Diff' : 'Yan Yana Diff'}
              </button>
            )}

            {(activePendingDiff || props.activeDiffView?.pendingDiffId) && (
              <>
                <button
                  className="btn btn-success"
                  style={{ padding: '3px 8px' }}
                  onClick={() =>
                    props.onAcceptDiff((props.activeDiffView?.pendingDiffId || activePendingDiff?.id)!)
                  }
                >
                  <Check size={12} /> Onayla (Kabul Et)
                </button>
                <button
                  className="btn btn-danger"
                  style={{ padding: '3px 8px' }}
                  onClick={() =>
                    props.onRejectDiff((props.activeDiffView?.pendingDiffId || activePendingDiff?.id)!)
                  }
                >
                  <X size={12} /> Geri Al
                </button>
              </>
            )}

            {props.pendingDiffs.length > 1 && (
              <>
                <button className="btn btn-success" style={{ padding: '3px 8px' }} onClick={props.onAcceptAllDiffs}>
                  <CheckCheck size={12} /> Tümünü Onayla ({props.pendingDiffs.length})
                </button>
                <button className="btn btn-danger" style={{ padding: '3px 8px' }} onClick={props.onRejectAllDiffs}>
                  Tümünü Geri Al
                </button>
              </>
            )}
          </div>
        </div>
      )}

      {/* Ctrl+K AI Inline Edit Bar */}
      {showInlineBar && activeFile && !props.activeDiffView && (
        <form className="inline-edit-bar" onSubmit={handleInlineSubmit}>
          <Sparkles size={14} color="var(--purple)" />
          <input
            className="input-field"
            style={{ flex: 1 }}
            autoFocus
            placeholder={
              currentSelection
                ? 'Describe how to transform the selected code...'
                : 'Describe how to transform this file...'
            }
            value={inlinePrompt}
            onChange={(e) => setInlinePrompt(e.target.value)}
          />
          <button type="submit" className="btn btn-primary" disabled={inlineBusy}>
            {inlineBusy ? 'Transforming...' : 'Generate'}
          </button>
          <button type="button" className="btn" onClick={() => setShowInlineBar(false)}>
            Cancel
          </button>
        </form>
      )}

      {/* Main Monaco Viewport */}
      <div className="editor-viewport">
        {props.activeDiffView ? (
          <DiffEditor
            height="100%"
            theme={monacoTheme}
            language={props.activeDiffView.language}
            original={props.activeDiffView.original}
            modified={props.activeDiffView.modified}
            options={{
              readOnly: true,
              renderSideBySide: sideBySideDiff,
              minimap: { enabled: true },
              fontSize: 13.5,
              fontFamily: 'Cascadia Code, JetBrains Mono, Consolas, monospace',
              scrollBeyondLastLine: false,
              renderIndicators: true
            }}
          />
        ) : activeFile ? (
          <Editor
            height="100%"
            theme={monacoTheme}
            path={activeFile.relativePath}
            language={detectLanguage(activeFile.relativePath)}
            value={activeFile.content}
            onChange={(val) => props.onChangeFileContent(activeFile.relativePath, val ?? '')}
            onMount={(editor, monaco) => {
              editor.onDidChangeCursorSelection(() => {
                const sel = editor.getSelection();
                const model = editor.getModel();
                if (sel && model) {
                  const text = model.getValueInRange(sel);
                  setCurrentSelection(text);
                  props.onSelectedCodeChange(text);
                }
              });
              editor.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.KeyS, () => {
                props.onSaveFile(activeFile.relativePath);
              });
              editor.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.KeyK, () => {
                setShowInlineBar((v) => !v);
              });
            }}
            options={{
              minimap: { enabled: true },
              fontSize: 13.5,
              fontFamily: 'Cascadia Code, JetBrains Mono, Consolas, monospace',
              automaticLayout: true,
              scrollBeyondLastLine: false,
              smoothScrolling: true,
              tabSize: 2
            }}
          />
        ) : (
          <div className="empty-editor">
            <Sparkles size={34} color="var(--accent)" />
            <div style={{ fontSize: 16, fontWeight: 700, color: 'var(--text-primary)' }}>
              EsCode AI IDE · SOLID Clean Architecture
            </div>
            <div style={{ maxWidth: 460, lineHeight: 1.6 }}>
              Select a file from the Explorer on the left, or prompt the AI Agent on the right using your local LM Studio (<code>google/gemma-4-12b-qat</code>) or cloud API models to write, refactor, debug, and review code.
            </div>
            <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap', justifyContent: 'center' }}>
              <span className="chip">Ctrl+S Save File</span>
              <span className="chip">Ctrl+K Inline AI Edit</span>
              <span className="chip">@Git / @file Context</span>
              <span className="chip">/solid-api Slash Skills</span>
            </div>
          </div>
        )}
      </div>

      {/* Bottom Dock: Terminal, Pending Diffs, Security Audit */}
      {props.showBottomDock ? (
        <>
          <div
            className={`pane-resizer-y ${props.isResizingBottomDock ? 'dragging' : ''}`}
            onMouseDown={props.onStartResizeBottomDock}
            onDoubleClick={props.onResetBottomDockHeight}
            title="Sürükleyerek Terminal yüksekliğini ayarla (Sıfırlamak için çift tıkla)"
          />
          <div className="bottom-dock" style={{ height: props.bottomDockHeight }}>
            <div className="dock-tabs">
              <div style={{ display: 'flex', gap: 4 }}>
                <button
                  className={`dock-tab-btn ${dockTab === 'terminal' ? 'active' : ''}`}
                  onClick={() => setDockTab('terminal')}
                >
                  <TerminalIcon size={12} style={{ marginRight: 5, verticalAlign: 'middle' }} />
                  Terminal
                </button>
                <button
                  className={`dock-tab-btn ${dockTab === 'diffs' ? 'active' : ''}`}
                  onClick={() => setDockTab('diffs')}
                >
                  <FileDiff size={12} style={{ marginRight: 5, verticalAlign: 'middle' }} />
                  Pending Review ({props.pendingDiffs.length})
                </button>
                <button
                  className={`dock-tab-btn ${dockTab === 'audit' ? 'active' : ''}`}
                  onClick={() => setDockTab('audit')}
                >
                  <ShieldAlert size={12} style={{ marginRight: 5, verticalAlign: 'middle' }} />
                  Tool Broker Audit ({props.auditLogs.length})
                </button>
              </div>
              <div style={{ display: 'flex', alignItems: 'center', gap: 3 }}>
                <button
                  className="icon-btn"
                  onClick={props.onToggleMaximizeBottomDock}
                  title={props.isBottomDockMaximized ? 'Normal Yüksekliğe Dön' : 'Terminali Yükselt / Büyüt'}
                >
                  {props.isBottomDockMaximized ? <Minimize2 size={12} /> : <Maximize2 size={12} />}
                </button>
                <button className="icon-btn" onClick={props.onToggleBottomDock} title="Terminali Daralt / Gizle">
                  <ChevronDown size={14} />
                </button>
              </div>
            </div>

          {dockTab === 'terminal' && (
            <>
              <div className="terminal-output">
                {props.terminalHistory || `EsCode Integrated PowerShell Terminal\nWorkspace: ${props.workspacePath || '(none)'}\n`}
              </div>
              <form className="terminal-input-row" onSubmit={handleTerminalSubmit}>
                <span style={{ fontFamily: 'var(--font-mono)', color: 'var(--accent)', fontWeight: 700 }}>PS&gt;</span>
                <input
                  className="input-field"
                  style={{ flex: 1, fontFamily: 'var(--font-mono)', background: 'transparent', border: 'none' }}
                  placeholder="Enter PowerShell / dotnet / git / npm command..."
                  value={terminalCmd}
                  onChange={(e) => setTerminalCmd(e.target.value)}
                  disabled={runningCmd}
                />
                <button type="submit" className="btn btn-primary" style={{ padding: '3px 10px' }} disabled={runningCmd}>
                  {runningCmd ? 'Running...' : 'Run'}
                </button>
              </form>
            </>
          )}

          {dockTab === 'diffs' && (
            <div style={{ flex: 1, overflowY: 'auto', padding: 10, display: 'flex', flexDirection: 'column', gap: 6 }}>
              {props.pendingDiffs.length === 0 ? (
                <div style={{ color: 'var(--text-muted)' }}>No pending AI code changes waiting for review.</div>
              ) : (
                props.pendingDiffs.map((d) => (
                  <div key={d.id} className="setting-row tool-pill" style={{ margin: 0 }}>
                    <div
                      style={{ cursor: 'pointer', display: 'flex', alignItems: 'center', gap: 8 }}
                      onClick={() => props.onInspectPendingDiff(d)}
                    >
                      <FileDiff size={14} color="var(--accent)" />
                      <strong>{d.relativePath}</strong>
                      <span style={{ color: 'var(--success)' }}>+{d.addedLines}</span>
                      <span style={{ color: 'var(--danger)' }}>-{d.removedLines}</span>
                      {d.isNewFile && <span className="chip">NEW</span>}
                    </div>
                    <div style={{ display: 'flex', gap: 6 }}>
                      <button className="btn" style={{ padding: '2px 8px' }} onClick={() => props.onInspectPendingDiff(d)}>
                        View Diff
                      </button>
                      <button className="btn btn-success" style={{ padding: '2px 8px' }} onClick={() => props.onAcceptDiff(d.id)}>
                        Accept
                      </button>
                      <button className="btn btn-danger" style={{ padding: '2px 8px' }} onClick={() => props.onRejectDiff(d.id)}>
                        Reject
                      </button>
                    </div>
                  </div>
                ))
              )}
            </div>
          )}

          {dockTab === 'audit' && (
            <div style={{ flex: 1, overflowY: 'auto', padding: 10, fontFamily: 'var(--font-mono)', fontSize: 11.5 }}>
              {props.auditLogs.map((log) => (
                <div key={log.id} style={{ padding: '3px 0', borderBottom: '1px solid var(--border-subtle)', display: 'flex', gap: 10 }}>
                  <span style={{ color: 'var(--text-muted)' }}>
                    {new Date(log.timestampUtc).toLocaleTimeString()}
                  </span>
                  <span style={{ color: log.allowed ? 'var(--success)' : 'var(--danger)', fontWeight: 700 }}>
                    {log.allowed ? 'ALLOW' : 'DENY'}
                  </span>
                  <span style={{ color: 'var(--accent)' }}>[{log.category}:{log.action}]</span>
                  {log.modeId && <span style={{ color: 'var(--purple)' }}>({log.modeId})</span>}
                  <span style={{ color: 'var(--text-secondary)' }}>{log.details}</span>
                </div>
              ))}
            </div>
          )}
          </div>
        </>
      ) : (
        <div className="collapsed-dock-bar">
          <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
            <button
              className="menu-btn"
              style={{ padding: '2px 6px', fontSize: 11.5 }}
              onClick={() => {
                setDockTab('terminal');
                props.onToggleBottomDock();
              }}
            >
              <TerminalIcon size={12} /> Terminal
            </button>
            <button
              className="menu-btn"
              style={{ padding: '2px 6px', fontSize: 11.5 }}
              onClick={() => {
                setDockTab('diffs');
                props.onToggleBottomDock();
              }}
            >
              <FileDiff size={12} /> Pending Review ({props.pendingDiffs.length})
            </button>
            <button
              className="menu-btn"
              style={{ padding: '2px 6px', fontSize: 11.5 }}
              onClick={() => {
                setDockTab('audit');
                props.onToggleBottomDock();
              }}
            >
              <ShieldAlert size={12} /> Audit ({props.auditLogs.length})
            </button>
          </div>
          <button className="icon-btn" onClick={props.onToggleBottomDock} title="Terminali Genişlet">
            <ChevronUp size={14} />
          </button>
        </div>
      )}
    </div>
  );
};
