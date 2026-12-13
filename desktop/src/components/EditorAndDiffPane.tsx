import React, { useState } from 'react';
import Editor, { DiffEditor } from '@monaco-editor/react';
import {
  Check,
  CheckCheck,
  Code2,
  FileDiff,
  Play,
  Save,
  ShieldAlert,
  Sparkles,
  Terminal as TerminalIcon,
  Wand2,
  X,
  ChevronUp,
  ChevronDown,
  Maximize2,
  Minimize2,
  Plus,
  Square,
  Trash2
} from 'lucide-react';
import type { AuditLogEntry, CodeSearchHit, PendingDiffChange } from '../types/api';
import { apiClient } from '../services/apiClient';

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
  onBuildPlan: (path: string) => Promise<void>;
  isStreaming: boolean;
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
  onAddToChat?: (snippet: string) => void;
  jumpToLine?: { path: string; line: number; seq: number } | null;
  onGoToLocation?: (relativePath: string, lineNumber?: number) => Promise<void>;
  onSearchSymbol?: (symbol: string) => Promise<CodeSearchHit[]>;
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
  const [cmdHistory, setCmdHistory] = useState<string[]>(() => {
    try {
      const saved = JSON.parse(localStorage.getItem('escode.terminal.history.v1') || '[]');
      return Array.isArray(saved) ? saved : [];
    } catch {
      return [];
    }
  });
  const [historyIdx, setHistoryIdx] = useState<number>(-1);
  const [terminalInstances, setTerminalInstances] = useState<
    { id: string; name: string; output: string; running: boolean; abortCtrl?: AbortController }[]
  >([{ id: 'term-1', name: 'powershell 1', output: '', running: false }]);
  const [activeTermId, setActiveTermId] = useState('term-1');
  const [selectedTerminalText, setSelectedTerminalText] = useState('');
  const terminalOutputRef = React.useRef<HTMLDivElement>(null);
  const activeTerm = terminalInstances.find((t) => t.id === activeTermId) ?? terminalInstances[0];
  const runningCmd = activeTerm?.running ?? false;

  const [showInlineBar, setShowInlineBar] = useState(false);
  const [inlinePrompt, setInlinePrompt] = useState('');
  const [inlineBusy, setInlineBusy] = useState(false);
  const [currentSelection, setCurrentSelection] = useState('');
  const [selectionRange, setSelectionRange] = useState<{ startLine: number; endLine: number } | null>(null);
  const [sideBySideDiff, setSideBySideDiff] = useState(false);
  const [symbolRefsModal, setSymbolRefsModal] = useState<{ symbol: string; hits: CodeSearchHit[] } | null>(null);
  const monacoEditorRef = React.useRef<any>(null);

  const activeFile = props.openFiles.find((f) => f.relativePath === props.activeFilePath) ?? null;
  const activePlanPath = activeFile?.relativePath.replace(/\\/g, '/');
  const isPlanFile = Boolean(activePlanPath && /^plans\/.+\.md$/i.test(activePlanPath));
  const activePendingDiff = activeFile
    ? props.pendingDiffs.find((d) => d.relativePath === activeFile.relativePath && d.status === 0)
    : undefined;

  const monacoTheme = props.theme === 'light' ? 'light' : 'vs-dark';

  React.useEffect(() => {
    const j = props.jumpToLine;
    if (!j || !monacoEditorRef.current || !activeFile) return;
    if (j.path.replace(/\\/g, '/') === activeFile.relativePath.replace(/\\/g, '/')) {
      const ed = monacoEditorRef.current;
      ed.revealLineInCenter(j.line);
      ed.setPosition({ lineNumber: j.line, column: 1 });
      ed.focus();
    }
  }, [props.jumpToLine, activeFile?.relativePath]);

  const handleGoToDefinition = async () => {
    const ed = monacoEditorRef.current;
    if (!ed || !props.onSearchSymbol || !props.onGoToLocation) return;
    const pos = ed.getPosition();
    const model = ed.getModel();
    if (!pos || !model) return;
    const word = model.getWordAtPosition(pos)?.word;
    if (!word) return;

    const hits = await props.onSearchSymbol(word);
    if (hits.length === 0) return;

    const declRegex = new RegExp(`\\b(class|interface|record|struct|enum|type|function|const|let|var|def|export\\s+(?:default\\s+)?(?:function|class|const|interface|type))\\s+${word}\\b`);
    const best = hits.find((h) => declRegex.test(h.linePreview)) ?? hits[0];
    await props.onGoToLocation(best.relativePath, best.lineNumber);
  };

  const handleFindAllReferences = async () => {
    const ed = monacoEditorRef.current;
    if (!ed || !props.onSearchSymbol) return;
    const pos = ed.getPosition();
    const model = ed.getModel();
    if (!pos || !model) return;
    const word = model.getWordAtPosition(pos)?.word;
    if (!word) return;

    const hits = await props.onSearchSymbol(word);
    setSymbolRefsModal({ symbol: word, hits });
  };

  const appendTermOutput = (termId: string, chunk: string) => {
    const clean = chunk.replace(/\x1b\[[0-9;]*[a-zA-Z]/g, '');
    setTerminalInstances((prev) =>
      prev.map((t) => (t.id === termId ? { ...t, output: t.output + clean } : t))
    );
    requestAnimationFrame(() => {
      if (terminalOutputRef.current) {
        terminalOutputRef.current.scrollTop = terminalOutputRef.current.scrollHeight;
      }
    });
  };

  const handleTerminalSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    const cmd = terminalCmd.trim();
    if (!cmd || runningCmd || !activeTerm) return;

    const termId = activeTerm.id;
    setCmdHistory((prev) => {
      const next = prev[prev.length - 1] === cmd ? prev : [...prev, cmd].slice(-100);
      try { localStorage.setItem('escode.terminal.history.v1', JSON.stringify(next)); } catch {}
      return next;
    });
    setHistoryIdx(-1);
    setTerminalCmd('');

    if (cmd.toLowerCase() === 'cls' || cmd.toLowerCase() === 'clear') {
      setTerminalInstances((prev) => prev.map((t) => (t.id === termId ? { ...t, output: '' } : t)));
      return;
    }

    const ctrl = new AbortController();
    setTerminalInstances((prev) =>
      prev.map((t) =>
        t.id === termId
          ? {
              ...t,
              running: true,
              abortCtrl: ctrl,
              output: t.output + `PS ${props.workspacePath || '.'}> ${cmd}\n`
            }
          : t
      )
    );

    try {
      await apiClient.streamTerminal(
        props.workspacePath,
        cmd,
        (evt) => {
          if (evt.text) appendTermOutput(termId, evt.text);
          if (evt.type === 'exit' && evt.exitCode !== undefined && evt.exitCode !== 0) {
            appendTermOutput(termId, `[Exit ${evt.exitCode}]\n`);
          }
        },
        ctrl.signal
      );
    } catch (err: unknown) {
      if (!(err instanceof DOMException && err.name === 'AbortError')) {
        appendTermOutput(termId, `Error: ${err instanceof Error ? err.message : String(err)}\n`);
      }
    } finally {
      setTerminalInstances((prev) =>
        prev.map((t) => (t.id === termId ? { ...t, running: false, abortCtrl: undefined } : t))
      );
    }
  };

  const handleStopTerminal = () => {
    if (!activeTerm) return;
    activeTerm.abortCtrl?.abort();
    appendTermOutput(activeTerm.id, '\n^C [Durduruldu]\n');
    setTerminalInstances((prev) =>
      prev.map((t) => (t.id === activeTerm.id ? { ...t, running: false, abortCtrl: undefined } : t))
    );
  };

  const handleAddTerminal = () => {
    const nextNum = terminalInstances.length + 1;
    const newTerm = { id: `term-${Date.now()}`, name: `powershell ${nextNum}`, output: '', running: false };
    setTerminalInstances((prev) => [...prev, newTerm]);
    setActiveTermId(newTerm.id);
    setDockTab('terminal');
  };

  const handleCloseTerminal = (id: string) => {
    const target = terminalInstances.find((t) => t.id === id);
    target?.abortCtrl?.abort();
    if (terminalInstances.length <= 1) return;
    const remaining = terminalInstances.filter((t) => t.id !== id);
    setTerminalInstances(remaining);
    if (activeTermId === id && remaining.length > 0) {
      setActiveTermId(remaining[remaining.length - 1].id);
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
            {activeFile && !props.activeDiffView && currentSelection.trim() && props.onAddToChat && (
              <button
                className="btn btn-primary"
                style={{ padding: '3px 8px', fontSize: 11.5 }}
                title="Seçili kodu satır numarasıyla birlikte Chat'e ekle"
                onClick={() => {
                  const rangeTag = selectionRange
                    ? ` (L${selectionRange.startLine}-L${selectionRange.endLine})`
                    : '';
                  const lang = detectLanguage(activeFile.relativePath);
                  props.onAddToChat?.(
                    `@${activeFile.relativePath}${rangeTag}\n\`\`\`${lang}\n${currentSelection}\n\`\`\`\n`
                  );
                }}
              >
                + Add to Chat{selectionRange ? ` (L${selectionRange.startLine}-${selectionRange.endLine})` : ''}
              </button>
            )}

            {activePendingDiff && !props.activeDiffView && (
              <span className="chip" style={{ borderColor: 'var(--accent)', color: 'var(--accent)' }}>
                AI Change (+{activePendingDiff.addedLines} / -{activePendingDiff.removedLines})
              </span>
            )}
          </div>

          <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
            {activeFile && !props.activeDiffView && (
              <>
                {isPlanFile && (
                  <button
                    className="btn btn-success"
                    style={{ padding: '3px 8px' }}
                    disabled={props.isStreaming}
                    onClick={() => props.onBuildPlan(activePlanPath!)}
                    title="Açık Markdown planını kaynak alıp Agent modunda uygula"
                  >
                    <Play size={12} /> Build Plan
                  </button>
                )}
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

            {activeFile && !props.activeDiffView && currentSelection.trim() && props.onAddToChat && (
              <button
                className="btn btn-primary"
                style={{ padding: '3px 8px', fontSize: 11.5 }}
                title="Seçili kodu satır numarasıyla birlikte Chat'e ekle"
                onClick={() => {
                  const rangeTag = selectionRange
                    ? ` (L${selectionRange.startLine}-L${selectionRange.endLine})`
                    : '';
                  const lang = detectLanguage(activeFile.relativePath);
                  props.onAddToChat?.(
                    `@${activeFile.relativePath}${rangeTag}\n\`\`\`${lang}\n${currentSelection}\n\`\`\`\n`
                  );
                }}
              >
                + Add to Chat{selectionRange ? ` (L${selectionRange.startLine}-${selectionRange.endLine})` : ''}
              </button>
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
              monacoEditorRef.current = editor;
              editor.onDidChangeCursorSelection(() => {
                const sel = editor.getSelection();
                const model = editor.getModel();
                if (sel && model) {
                  const text = model.getValueInRange(sel);
                  setCurrentSelection(text);
                  setSelectionRange(
                    text.trim() ? { startLine: sel.startLineNumber, endLine: sel.endLineNumber } : null
                  );
                  props.onSelectedCodeChange(text);
                }
              });
              editor.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.KeyS, () => {
                props.onSaveFile(activeFile.relativePath);
              });
              editor.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.KeyK, () => {
                setShowInlineBar((v) => !v);
              });
              // Visual Studio / VS Code Shortcuts: F12 Go to Definition, Shift+F12 Find All References, Shift+Alt+F Format
              editor.addAction({
                id: 'escode.goToDefinition',
                label: 'Go to Definition (F12)',
                keybindings: [monaco.KeyCode.F12],
                contextMenuGroupId: 'navigation',
                contextMenuOrder: 1,
                run: () => { void handleGoToDefinition(); }
              });
              editor.addAction({
                id: 'escode.findAllReferences',
                label: 'Find All References (Shift+F12)',
                keybindings: [monaco.KeyMod.Shift | monaco.KeyCode.F12],
                contextMenuGroupId: 'navigation',
                contextMenuOrder: 2,
                run: () => { void handleFindAllReferences(); }
              });
              editor.addCommand(monaco.KeyMod.Shift | monaco.KeyMod.Alt | monaco.KeyCode.KeyF, () => {
                void editor.getAction('editor.action.formatDocument')?.run();
              });
              editor.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.KeyG, () => {
                void editor.getAction('editor.action.gotoLine')?.run();
              });

              if (props.jumpToLine && props.jumpToLine.path.replace(/\\/g, '/') === activeFile.relativePath.replace(/\\/g, '/')) {
                editor.revealLineInCenter(props.jumpToLine.line);
                editor.setPosition({ lineNumber: props.jumpToLine.line, column: 1 });
              }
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
            <Sparkles size={36} color="var(--accent)" style={{ opacity: 0.9 }} />
            <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap', justifyContent: 'center', marginTop: 6 }}>
              <span className="chip">Ctrl+P Quick Open</span>
              <span className="chip">F12 Go to Definition</span>
              <span className="chip">Shift+F12 References</span>
              <span className="chip">Ctrl+K Inline AI Edit</span>
              <span className="chip">Ctrl+S Save</span>
            </div>
          </div>
        )}
      </div>

      {/* Shift+F12 Find All References Peek Modal */}
      {symbolRefsModal && (
        <div className="quick-open-overlay" onClick={() => setSymbolRefsModal(null)}>
          <div className="quick-open-box" onClick={(e) => e.stopPropagation()}>
            <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', padding: '10px 14px', borderBottom: '1px solid rgba(255,255,255,0.1)' }}>
              <span style={{ fontSize: 13, fontWeight: 600, color: '#f5f5f7' }}>
                Referanslar: <code>{symbolRefsModal.symbol}</code> ({symbolRefsModal.hits.length})
              </span>
              <button className="icon-btn" onClick={() => setSymbolRefsModal(null)}>
                <X size={14} />
              </button>
            </div>
            <div className="quick-open-list">
              {symbolRefsModal.hits.length === 0 ? (
                <div style={{ padding: 14, color: 'var(--text-muted)', textAlign: 'center', fontSize: 12 }}>
                  Referans bulunamadı.
                </div>
              ) : (
                symbolRefsModal.hits.map((h, i) => (
                  <div
                    key={`${h.relativePath}-${h.lineNumber}-${i}`}
                    className="quick-open-item"
                    onClick={async () => {
                      setSymbolRefsModal(null);
                      await props.onGoToLocation?.(h.relativePath, h.lineNumber);
                    }}
                  >
                    <div style={{ overflow: 'hidden', flex: 1 }}>
                      <div style={{ fontWeight: 600, color: '#64d2ff', fontSize: 12 }}>
                        {h.relativePath}:{h.lineNumber}
                      </div>
                      <div style={{ fontFamily: 'var(--font-mono)', fontSize: 11, color: '#aeaeb2', overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
                        {h.linePreview}
                      </div>
                    </div>
                  </div>
                ))
              )}
            </div>
          </div>
        </div>
      )}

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
              <div style={{ display: 'flex', alignItems: 'center', gap: 4 }}>
                {dockTab === 'terminal' && selectedTerminalText && props.onAddToChat && (
                  <button
                    className="btn btn-primary"
                    style={{ padding: '2px 8px', fontSize: 11, marginRight: 4 }}
                    title="Seçili terminal çıktısını Chat kutusuna ekle"
                    onClick={() => {
                      props.onAddToChat?.(`\`\`\`terminal\n${selectedTerminalText}\n\`\`\`\nBu terminal çıktısındaki sorunu çözebilir misin?`);
                      setSelectedTerminalText('');
                    }}
                  >
                    + Add to Chat
                  </button>
                )}
                {dockTab === 'terminal' && (
                  <>
                    <div style={{ display: 'flex', alignItems: 'center', gap: 2, marginRight: 4 }}>
                      {terminalInstances.map((t) => (
                        <button
                          key={t.id}
                          className={`chip ${activeTermId === t.id ? 'active' : ''}`}
                          style={{
                            cursor: 'pointer',
                            fontSize: 11,
                            padding: '2px 7px',
                            borderColor: activeTermId === t.id ? 'var(--accent)' : 'var(--border-subtle)',
                            color: activeTermId === t.id ? 'var(--text-primary)' : 'var(--text-secondary)'
                          }}
                          onClick={() => setActiveTermId(t.id)}
                        >
                          <TerminalIcon size={10} style={{ marginRight: 4 }} />
                          {t.name}
                        </button>
                      ))}
                    </div>
                    <button className="icon-btn" onClick={handleAddTerminal} title="Yeni Terminal Ekle (+)">
                      <Plus size={13} />
                    </button>
                    {terminalInstances.length > 1 && (
                      <button
                        className="icon-btn"
                        onClick={() => handleCloseTerminal(activeTermId)}
                        title="Aktif Terminali Kapat / Sil"
                      >
                        <Trash2 size={12} />
                      </button>
                    )}
                  </>
                )}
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
              <div
                ref={terminalOutputRef}
                className="terminal-output"
                style={{ whiteSpace: 'pre-wrap' }}
                onMouseUp={() => {
                  const sel = window.getSelection()?.toString().trim() ?? '';
                  setSelectedTerminalText(sel);
                }}
              >
                {activeTerm?.output || `EsCode Integrated PowerShell Terminal (${activeTerm?.name})\nWorkspace: ${props.workspacePath || '(none)'}\n`}
              </div>
              <form className="terminal-input-row" onSubmit={handleTerminalSubmit}>
                <span style={{ fontFamily: 'var(--font-mono)', color: 'var(--accent)', fontWeight: 700 }}>PS&gt;</span>
                <input
                  className="input-field"
                  style={{ flex: 1, fontFamily: 'var(--font-mono)', background: 'transparent', border: 'none' }}
                  placeholder="Enter PowerShell / dotnet / git / npm command (↑↓ geçmiş, cls temizle)..."
                  value={terminalCmd}
                  onChange={(e) => setTerminalCmd(e.target.value)}
                  onKeyDown={(e) => {
                    if (e.key === 'ArrowUp') {
                      if (cmdHistory.length === 0) return;
                      e.preventDefault();
                      const nextIdx = historyIdx === -1 ? cmdHistory.length - 1 : Math.max(0, historyIdx - 1);
                      setHistoryIdx(nextIdx);
                      setTerminalCmd(cmdHistory[nextIdx]);
                    } else if (e.key === 'ArrowDown') {
                      if (historyIdx === -1) return;
                      e.preventDefault();
                      if (historyIdx >= cmdHistory.length - 1) {
                        setHistoryIdx(-1);
                        setTerminalCmd('');
                      } else {
                        const nextIdx = historyIdx + 1;
                        setHistoryIdx(nextIdx);
                        setTerminalCmd(cmdHistory[nextIdx]);
                      }
                    }
                  }}
                  disabled={runningCmd}
                />
                {runningCmd ? (
                  <button
                    type="button"
                    className="btn btn-danger"
                    style={{ padding: '3px 10px', display: 'inline-flex', alignItems: 'center', gap: 4 }}
                    onClick={handleStopTerminal}
                    title="Çalışan komutu durdur"
                  >
                    <Square size={10} fill="currentColor" /> Durdur
                  </button>
                ) : (
                  <button type="submit" className="btn btn-primary" style={{ padding: '3px 10px' }}>
                    Run
                  </button>
                )}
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
