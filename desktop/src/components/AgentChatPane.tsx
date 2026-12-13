import React, { useEffect, useMemo, useRef, useState } from 'react';
import {
  ArrowRight,
  AtSign,
  Brain,
  Check,
  ChevronDown,
  ChevronRight,
  ChevronUp,
  Code2,
  Copy,
  FileCode2,
  FileDiff,
  MoreVertical,
  PanelLeft,
  PanelRightClose,
  Paperclip,
  Play,
  Plus,
  RotateCcw,
  Search,
  Settings2,
  Sparkles,
  Square,
  Terminal,
  ThumbsDown,
  ThumbsUp,
  Trash2,
  Wrench,
  X,
  Zap
} from 'lucide-react';
import type {
  AgentSkill,
  ChatMessage,
  ChatSession,
  ModeProfile,
  PendingDiffChange,
  PendingTerminalApproval,
  ProviderViewDto,
  ToolExecutionRecord
} from '../types/api';

interface AgentChatPaneProps {
  width: number;
  isExpandedWide: boolean;
  onToggleExpandWide: () => void;
  onCollapse: () => void;
  workspacePath: string;
  sessions: ChatSession[];
  activeSession: ChatSession | null;
  onSelectSession: (id: string) => void;
  onNewSession: () => void;
  onDeleteSession: (id: string) => void;
  onDeleteAllSessions: () => Promise<void>;
  modes: ModeProfile[];
  selectedModeId: string;
  onSelectMode: (modeId: string) => void;
  providers: ProviderViewDto[];
  selectedProviderId: string;
  selectedModelId: string;
  onSelectProviderAndModel: (providerId: string, modelId: string) => void;
  onOpenModelStudio: () => void;
  activeFilePath: string | null;
  selectedCode: string;
  skills: AgentSkill[];
  pendingDiffs: PendingDiffChange[];
  isStreaming: boolean;
  streamingReasoning: string;
  streamingText: string;
  streamingTools: ToolExecutionRecord[];
  streamingDiffs: PendingDiffChange[];
  queuedPrompts: string[];
  onSendMessage: (
    prompt: string,
    attachedFiles: string[],
    overrideModeId?: string,
    planToExecute?: string,
    approvedPlanPath?: string
  ) => void;
  onStopStream: () => void;
  pendingTerminalApprovals: PendingTerminalApproval[];
  onResolveTerminalApproval: (
    approvalId: string,
    decision: 'approve' | 'allow_always' | 'reject'
  ) => Promise<void>;
  onBuildPlan: (relativePath: string) => Promise<void>;
  onInspectDiff: (diff: PendingDiffChange) => void;
  onOpenFileInEditor: (relativePath: string) => void;
  onAcceptDiff: (id: string) => Promise<void>;
  onRejectDiff: (id: string) => Promise<void>;
  onAcceptAllDiffs: () => Promise<void>;
  onRejectAllDiffs: () => Promise<void>;
  onApplyCodeBlockToEditor: (code: string) => void;
  externalPromptInsert: string;
  onClearExternalPromptInsert: () => void;
}

function formatRelativeTime(isoUtc: string): string {
  if (!isoUtc) return 'just now';
  const diffSec = Math.max(0, Math.floor((Date.now() - new Date(isoUtc).getTime()) / 1000));
  if (diffSec < 45) return 'just now';
  if (diffSec < 3600) return `${Math.floor(diffSec / 60)}m ago`;
  if (diffSec < 86400) return `${Math.floor(diffSec / 3600)}h ago`;
  return `${Math.floor(diffSec / 86400)}d ago`;
}

function describeToolLive(tool: ToolExecutionRecord): { verb: string; target: string } {
  let target = '';
  try {
    const p = JSON.parse(tool.argumentsJson || '{}');
    target = p.path || p.command || p.query || '';
  } catch {
    target = '';
  }

  switch (tool.toolName) {
    case 'write_file':
    case 'edit_file':
      return { verb: 'Editing', target: target || 'file' };
    case 'batch_write_files': {
      let countLabel = 'files';
      try {
        const parsed = JSON.parse(tool.argumentsJson || '{}');
        if (Array.isArray(parsed.files) && parsed.files.length > 0) {
          countLabel = `${parsed.files.length} files`;
        }
      } catch {}
      return { verb: 'Writing', target: countLabel };
    }
    case 'save_plan':
      return { verb: 'Saved Plan', target: target || 'plans/' };
    case 'update_plan':
      return { verb: 'Completed Plan', target: target || 'plans/' };
    case 'read_file':
      return { verb: 'Reading', target: target || 'file' };
    case 'list_directory':
      return { verb: 'Exploring', target: target || 'workspace' };
    case 'search_code':
      return { verb: 'Searching', target: target || 'codebase' };
    case 'run_terminal':
      return { verb: 'Running', target: target.slice(0, 28) || 'terminal' };
    case 'verify_changes':
      return { verb: 'Verifying', target: 'build & syntax' };
    default:
      return { verb: 'Running', target: tool.toolName };
  }
}

/** Closed-by-default Code Block so code never dumps raw open lines in Chat */
const CollapsibleCodeBlock: React.FC<{
  lang: string;
  code: string;
  streaming?: boolean;
  onApplyCode: (code: string) => void;
}> = ({ lang, code, streaming, onApplyCode }) => {
  const [expanded, setExpanded] = useState(false);
  const [copied, setCopied] = useState(false);
  const lineCount = useMemo(() => Math.max(1, code.split('\n').length), [code]);

  return (
    <div className="code-block-wrap">
      <div className="code-block-head" onClick={() => setExpanded((v) => !v)}>
        <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
          {expanded ? <ChevronDown size={13} /> : <ChevronRight size={13} />}
          <Code2 size={13} color="#4da3ff" />
          <span style={{ fontWeight: 600, color: '#e4e4e7' }}>{lang || 'code'}</span>
          <span style={{ fontSize: 11, color: '#71717a' }}>
            · {lineCount} satır {streaming ? '(yazılıyor...)' : ''}
          </span>
        </div>

        <div style={{ display: 'flex', gap: 6 }} onClick={(e) => e.stopPropagation()}>
          <button
            className="icon-btn"
            style={{ fontSize: 11, gap: 3, padding: '2px 6px' }}
            onClick={() => {
              navigator.clipboard.writeText(code);
              setCopied(true);
              setTimeout(() => setCopied(false), 1400);
            }}
          >
            {copied ? <Check size={11} color="var(--success)" /> : <Copy size={11} />}
            {copied ? 'Copied' : 'Copy'}
          </button>
          <button
            className="icon-btn"
            style={{ fontSize: 11, gap: 3, padding: '2px 6px', color: '#4da3ff' }}
            onClick={() => onApplyCode(code)}
          >
            Apply
          </button>
        </div>
      </div>
      {expanded && <pre className="code-block-pre">{code}</pre>}
    </div>
  );
};

const FILE_EXT_REGEX = /^[A-Za-z0-9_\-./\\]+\.(html|htm|css|scss|js|jsx|ts|tsx|cs|py|json|md|sql|yml|yaml|xml)$/i;

/** Formats inline bold (**...**), inline code (`...`), and clickable blue </> file chips */
function renderInlineFormatted(
  line: string,
  knownFiles: Set<string>,
  onOpenFile: (relPath: string) => void
): React.ReactNode[] {
  const tokens = line.split(/(\*\*[^*]+\*\*|`[^`]+`)/g);
  return tokens.map((tok, i) => {
    if (tok.startsWith('**') && tok.endsWith('**') && tok.length > 4) {
      return <strong key={i} style={{ color: '#f4f4f5' }}>{tok.slice(2, -2)}</strong>;
    }
    if (tok.startsWith('`') && tok.endsWith('`') && tok.length > 2) {
      const inner = tok.slice(1, -1).trim();
      if (knownFiles.has(inner.toLowerCase()) || FILE_EXT_REGEX.test(inner)) {
        return (
          <span
            key={i}
            className="md-file-link"
            onClick={() => onOpenFile(inner)}
            title={`Editörde aç: ${inner}`}
          >
            <span style={{ color: '#f97316', fontSize: 11 }}>&lt;/&gt;</span>
            {inner}
          </span>
        );
      }
      return <code key={i} className="md-inline-code">{inner}</code>;
    }
    return <React.Fragment key={i}>{tok}</React.Fragment>;
  });
}

const RichMarkdownBlock: React.FC<{
  text: string;
  knownFiles: Set<string>;
  onOpenFile: (relPath: string) => void;
}> = ({ text, knownFiles, onOpenFile }) => {
  const lines = text.replaceAll('[[PLAN_COMPLETE]]', '').replace(/\r\n/g, '\n').split('\n');
  const elements: React.ReactNode[] = [];
  let listItems: React.ReactNode[] = [];

  const flushList = (keyPrefix: string) => {
    if (listItems.length > 0) {
      elements.push(<ul key={`ul-${keyPrefix}`}>{listItems}</ul>);
      listItems = [];
    }
  };

  lines.forEach((rawLine, idx) => {
    const trimmed = rawLine.trim();
    if (!trimmed) {
      flushList(String(idx));
      return;
    }

    if (/^#{1,4}\s+/.test(trimmed)) {
      flushList(String(idx));
      const clean = trimmed.replace(/^#{1,4}\s+/, '');
      elements.push(<h3 key={`h-${idx}`}>{renderInlineFormatted(clean, knownFiles, onOpenFile)}</h3>);
      return;
    }

    if (/^[-*•]\s+/.test(trimmed)) {
      const itemText = trimmed.replace(/^[-*•]\s+/, '');
      listItems.push(<li key={`li-${idx}`}>{renderInlineFormatted(itemText, knownFiles, onOpenFile)}</li>);
      return;
    }

    flushList(String(idx));
    elements.push(<p key={`p-${idx}`}>{renderInlineFormatted(rawLine, knownFiles, onOpenFile)}</p>);
  });

  flushList('end');
  return <div className="md-prose">{elements}</div>;
};

const MessageContentRenderer: React.FC<{
  content: string;
  isLive?: boolean;
  knownFiles: Set<string>;
  onOpenFile: (relPath: string) => void;
  onApplyCode: (code: string) => void;
}> = ({ content, isLive, knownFiles, onOpenFile, onApplyCode }) => {
  if (!content) return null;

  const segments: { type: 'text' | 'code'; text: string; lang?: string; unclosed?: boolean }[] = [];
  let cursor = 0;

  while (cursor < content.length) {
    const startFence = content.indexOf('```', cursor);
    if (startFence === -1) {
      segments.push({ type: 'text', text: content.slice(cursor) });
      break;
    }
    if (startFence > cursor) {
      segments.push({ type: 'text', text: content.slice(cursor, startFence) });
    }
    const afterStart = startFence + 3;
    const endFence = content.indexOf('```', afterStart);

    if (endFence === -1) {
      const rawInner = content.slice(afterStart);
      const nl = rawInner.indexOf('\n');
      const lang = nl >= 0 ? rawInner.slice(0, nl).trim() : 'code';
      const code = nl >= 0 ? rawInner.slice(nl + 1) : '';
      segments.push({ type: 'code', lang, text: code, unclosed: true });
      break;
    } else {
      const rawInner = content.slice(afterStart, endFence);
      const nl = rawInner.indexOf('\n');
      const lang = nl >= 0 ? rawInner.slice(0, nl).trim() : 'code';
      const code = nl >= 0 ? rawInner.slice(nl + 1) : rawInner;
      segments.push({ type: 'code', lang, text: code });
      cursor = endFence + 3;
    }
  }

  return (
    <div>
      {segments.map((seg, idx) => {
        if (seg.type === 'code') {
          return (
            <CollapsibleCodeBlock
              key={idx}
              lang={seg.lang || 'code'}
              code={seg.text}
              streaming={Boolean(isLive && seg.unclosed)}
              onApplyCode={onApplyCode}
            />
          );
        }
        if (!seg.text.trim()) return null;
        return (
          <RichMarkdownBlock
            key={idx}
            text={seg.text}
            knownFiles={knownFiles}
            onOpenFile={onOpenFile}
          />
        );
      })}
    </div>
  );
};

/** Closed-by-default "Worked for 15s >" / "Thinking for 2s" / "Editing tetris.html 22s >" trace */
const WorkTraceCollapsible: React.FC<{
  isLive?: boolean;
  elapsedSec: number;
  reasoning?: string | null;
  tools: ToolExecutionRecord[];
}> = ({ isLive, elapsedSec, reasoning, tools }) => {
  const [open, setOpen] = useState(false);
  const [openToolId, setOpenToolId] = useState<string | null>(null);

  const hasDetails = Boolean(reasoning || tools.length > 0);
  if (!isLive && !hasDetails && elapsedSec <= 0) return null;

  let headerNode: React.ReactNode;
  if (isLive) {
    const latestTool = tools.length > 0 ? tools[tools.length - 1] : null;
    if (latestTool) {
      const desc = describeToolLive(latestTool);
      headerNode = (
        <>
          <span className="status-verb">{desc.verb} {desc.target}</span>
          <span>{elapsedSec}s</span>
          {open ? <ChevronDown size={13} /> : <ChevronRight size={13} />}
        </>
      );
    } else {
      headerNode = (
        <>
          <span className="status-verb">Thinking</span>
          <span>for {elapsedSec}s</span>
          {hasDetails && (open ? <ChevronDown size={13} /> : <ChevronRight size={13} />)}
        </>
      );
    }
  } else {
    headerNode = (
      <>
        <span>Worked for {Math.max(1, elapsedSec)}s</span>
        {hasDetails && (open ? <ChevronDown size={13} /> : <ChevronRight size={13} />)}
      </>
    );
  }

  return (
    <div>
      <div
        className="work-status-trigger"
        onClick={() => hasDetails && setOpen((v) => !v)}
        title={hasDetails ? 'LLM düşünce sürecini ve yaptığı işlemleri görmek için tıkla' : undefined}
      >
        {headerNode}
      </div>

      {open && hasDetails && (
        <div className="work-trace-drawer">
          {reasoning && (
            <div>
              <div style={{ display: 'flex', alignItems: 'center', gap: 5, fontWeight: 600, color: '#a78bfa', marginBottom: 4 }}>
                <Brain size={12} /> Düşünce Süreci (Thinking)
              </div>
              <div style={{ whiteSpace: 'pre-wrap', maxHeight: 180, overflowY: 'auto', fontSize: 11.5, paddingLeft: 4, borderLeft: '2px solid rgba(167, 139, 250, 0.3)' }}>
                {reasoning}
              </div>
            </div>
          )}

          {tools.map((t) => {
            const desc = describeToolLive(t);
            const isToolExpanded = openToolId === t.callId;
            return (
              <div key={t.callId} style={{ borderTop: '1px solid rgba(255,255,255,0.05)', paddingTop: 5 }}>
                <div
                  style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', cursor: 'pointer' }}
                  onClick={() => setOpenToolId(isToolExpanded ? null : t.callId)}
                >
                  <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                    {isToolExpanded ? <ChevronDown size={11} /> : <ChevronRight size={11} />}
                    <Wrench size={11} color={t.allowed ? '#60a5fa' : '#f87171'} />
                    <span style={{ color: '#d4d4d8', fontWeight: 500 }}>{desc.verb}</span>
                    <span style={{ fontFamily: 'var(--font-mono)', fontSize: 11 }}>{desc.target}</span>
                  </div>
                  <span style={{ fontSize: 10.5, color: t.allowed ? '#4ade80' : '#f87171' }}>
                    {!t.allowed ? 'Blocked' : t.durationMs ? `${t.durationMs}ms` : '...'}
                  </span>
                </div>
                {isToolExpanded && (
                  <pre style={{ marginTop: 4, padding: 6, background: '#111215', borderRadius: 6, fontSize: 11, maxHeight: 140, overflow: 'auto', whiteSpace: 'pre-wrap' }}>
                    {`Args: ${t.argumentsJson}\n\n${t.resultContent || ''}`}
                  </pre>
                )}
              </div>
            );
          })}
        </div>
      )}
    </div>
  );
};

/** Turn Summary Card: "1 file changed +480 -0 >   [Review]" (Images 1 & 4) */
const TurnChangesSummaryCard: React.FC<{
  diffs: PendingDiffChange[];
  pendingDiffs: PendingDiffChange[];
  onInspectDiff: (d: PendingDiffChange) => void;
  onOpenFile: (relPath: string) => void;
  onAcceptDiff: (id: string) => Promise<void>;
  onRejectDiff: (id: string) => Promise<void>;
}> = ({ diffs, pendingDiffs, onInspectDiff, onOpenFile, onAcceptDiff, onRejectDiff }) => {
  const [expanded, setExpanded] = useState(false);
  if (!diffs || diffs.length === 0) return null;

  const resolvedDiffs = diffs.map((d) => {
    const live = pendingDiffs.find(
      (p) => p.id === d.id || p.relativePath.toLowerCase() === d.relativePath.toLowerCase()
    );
    return { snapshot: d, live };
  });

  const totalAdded = resolvedDiffs.reduce((acc, x) => acc + (x.live?.addedLines ?? x.snapshot.addedLines), 0);
  const totalRemoved = resolvedDiffs.reduce((acc, x) => acc + (x.live?.removedLines ?? x.snapshot.removedLines), 0);
  const primary = resolvedDiffs[0].live ?? resolvedDiffs[0].snapshot;

  return (
    <div className="turn-changes-card">
      <div className="turn-changes-header">
        <div
          style={{ display: 'flex', alignItems: 'center', gap: 7, cursor: 'pointer', fontSize: 12.5, color: '#a1a1aa' }}
          onClick={() => setExpanded((v) => !v)}
        >
          <span>{diffs.length} {diffs.length === 1 ? 'file' : 'files'} changed</span>
          <span style={{ color: '#4ade80', fontFamily: 'var(--font-mono)', fontWeight: 600 }}>+{totalAdded}</span>
          <span style={{ color: '#f87171', fontFamily: 'var(--font-mono)', fontWeight: 600 }}>-{totalRemoved}</span>
          {expanded ? <ChevronDown size={13} /> : <ChevronRight size={13} />}
        </div>

        <button
          className="review-pill-btn"
          onClick={() => onInspectDiff(primary)}
          title="Değişiklikleri editörde satır satır incele (Accept / Reject)"
        >
          <FileDiff size={13} /> Review
        </button>
      </div>

      {expanded && (
        <div style={{ borderTop: '1px solid rgba(255,255,255,0.06)', padding: '6px 10px', display: 'flex', flexDirection: 'column', gap: 5 }}>
          {resolvedDiffs.map(({ snapshot, live }) => {
            const target = live ?? snapshot;
            const isPending = Boolean(live && live.status === 0);
            return (
              <div key={snapshot.id} style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', fontSize: 12 }}>
                <div
                  style={{ display: 'flex', alignItems: 'center', gap: 6, cursor: 'pointer' }}
                  onClick={() => (isPending ? onInspectDiff(target) : onOpenFile(target.relativePath))}
                >
                  <FileCode2 size={13} color="#f59e0b" />
                  <span style={{ color: '#e4e4e7', fontWeight: 500 }}>{target.relativePath}</span>
                  <span style={{ color: '#4ade80', fontFamily: 'var(--font-mono)', fontSize: 11 }}>+{target.addedLines}</span>
                  <span style={{ color: '#f87171', fontFamily: 'var(--font-mono)', fontSize: 11 }}>-{target.removedLines}</span>
                </div>

                {isPending && (
                  <div style={{ display: 'flex', gap: 5 }}>
                    <button className="btn btn-success" style={{ padding: '1px 7px', fontSize: 11 }} onClick={() => onAcceptDiff(target.id)}>
                      Accept
                    </button>
                    <button className="btn btn-danger" style={{ padding: '1px 7px', fontSize: 11 }} onClick={() => onRejectDiff(target.id)}>
                      Reject
                    </button>
                  </div>
                )}
              </div>
            );
          })}
        </div>
      )}
    </div>
  );
};

export const AgentChatPane: React.FC<AgentChatPaneProps> = (props) => {
  const [prompt, setPrompt] = useState('');
  const [attachedFiles, setAttachedFiles] = useState<string[]>([]);
  const [pastedImages, setPastedImages] = useState<{ id: string; name: string; dataUrl: string }[]>([]);
  const [thinkingLevel, setThinkingLevel] = useState<'off' | 'low' | 'medium' | 'high'>('medium');
  const [composerHeight, setComposerHeight] = useState<number>(64);
  const [showHistoryDrawer, setShowHistoryDrawer] = useState(false);
  const [historySearch, setHistorySearch] = useState('');
  const [showPlusMenu, setShowPlusMenu] = useState(false);
  const [dockFilesOpen, setDockFilesOpen] = useState(false);
  const [liveElapsedSec, setLiveElapsedSec] = useState(1);
  const [copiedMsgId, setCopiedMsgId] = useState<string | null>(null);
  const [showScrollBottom, setShowScrollBottom] = useState(false);

  const searchInputRef = useRef<HTMLInputElement>(null);
  const messagesWrapRef = useRef<HTMLDivElement>(null);
  const bottomRef = useRef<HTMLDivElement>(null);

  // Live elapsed second counter during streaming ("Thinking for 2s" / "Editing tetris.html 22s >")
  useEffect(() => {
    if (!props.isStreaming) {
      setLiveElapsedSec(1);
      return;
    }
    const started = Date.now();
    setLiveElapsedSec(1);
    const timer = setInterval(() => {
      setLiveElapsedSec(Math.max(1, Math.floor((Date.now() - started) / 1000)));
    }, 1000);
    return () => clearInterval(timer);
  }, [props.isStreaming]);

  useEffect(() => {
    if (props.externalPromptInsert) {
      const ins = props.externalPromptInsert;
      const formatted =
        ins.includes('\n') || ins.startsWith('```') || ins.startsWith('@')
          ? ins
          : `/${ins} `;
      setPrompt((prev) => (prev ? `${prev}${ins.startsWith('@') ? ' ' : '\n'}${formatted}` : formatted));
      props.onClearExternalPromptInsert();
    }
  }, [props.externalPromptInsert]);

  useEffect(() => {
    bottomRef.current?.scrollIntoView({ behavior: 'smooth' });
  }, [
    props.activeSession?.messages.length,
    props.isStreaming,
    props.streamingTools.length,
    props.streamingDiffs.length,
    props.pendingTerminalApprovals.length
  ]);

  const handleSend = () => {
    const trimmed = prompt.trim();
    if (!trimmed && pastedImages.length === 0) return;
    const imageNote = pastedImages.length > 0
      ? `\n\n[Ekli Görsel(ler): ${pastedImages.map((img) => img.name).join(', ')}]`
      : '';
    props.onSendMessage(`${trimmed}${imageNote}`.trim(), attachedFiles);
    setPrompt('');
    setAttachedFiles([]);
    setPastedImages([]);
    setShowPlusMenu(false);
  };

  const allModelOptions: {
    providerId: string;
    providerName: string;
    modelId: string;
    label: string;
    supportsVision: boolean;
    supportsTools: boolean;
  }[] = [];
  for (const p of props.providers.filter((x) => x.isEnabled)) {
    if (p.models.length > 0) {
      for (const m of p.models) {
        allModelOptions.push({
          providerId: p.id,
          providerName: p.name,
          modelId: m.id,
          label: m.id,
          supportsVision: m.supportsVision,
          supportsTools: m.supportsTools
        });
      }
    } else if (p.defaultModel) {
      allModelOptions.push({
        providerId: p.id,
        providerName: p.name,
        modelId: p.defaultModel,
        label: p.defaultModel,
        supportsVision: false,
        supportsTools: true
      });
    }
  }
  const activeModelMeta = allModelOptions.find(
    (o) => o.providerId === props.selectedProviderId && o.modelId === props.selectedModelId
  );

  const messages: ChatMessage[] = props.activeSession?.messages ?? [];

  const filteredSessions = useMemo(() => {
    const q = historySearch.trim().toLowerCase();
    if (!q) return props.sessions;
    return props.sessions.filter(
      (s) =>
        s.title.toLowerCase().includes(q) ||
        s.activeModeId.toLowerCase().includes(q) ||
        (s.modelId || '').toLowerCase().includes(q)
    );
  }, [props.sessions, historySearch]);

  return (
    <div className="chat-pane" style={{ width: props.width }}>
      {/* Clean Minimalist Top Header Bar (Exact match to Images 1-5) */}
      <div className="chat-topbar-clean">
        <div style={{ display: 'flex', alignItems: 'center', gap: 6, overflow: 'hidden', flex: 1 }}>
          <button
            className="icon-btn"
            style={{ color: showHistoryDrawer ? '#f4f4f5' : '#8b8d97' }}
            title={`Sohbet Geçmişi (${props.sessions.length})`}
            onClick={() => setShowHistoryDrawer((v) => !v)}
          >
            <PanelLeft size={15} />
          </button>
          <button
            className="icon-btn"
            style={{ color: '#8b8d97' }}
            title="Sohbet geçmişinde ara"
            onClick={() => {
              setShowHistoryDrawer(true);
              setTimeout(() => searchInputRef.current?.focus(), 50);
            }}
          >
            <Search size={14} />
          </button>
          <span className="chat-title-text">
            {props.activeSession?.title || 'Yeni Sohbet'}
          </span>
        </div>

        <div style={{ display: 'flex', alignItems: 'center', gap: 3, flexShrink: 0 }}>
          <button
            className="icon-btn"
            title={props.isExpandedWide ? 'Normal Genişlik' : 'Chat Panelini Genişlet'}
            onClick={props.onToggleExpandWide}
          >
            <MoreVertical size={14} />
          </button>
          <button
            className="icon-btn"
            title="Yeni Sohbet (+)"
            onClick={() => {
              setShowHistoryDrawer(false);
              props.onNewSession();
            }}
          >
            <Plus size={16} />
          </button>
          <button
            className="icon-btn"
            title="Chat Panelini Kapat / Gizle"
            onClick={props.onCollapse}
          >
            <PanelRightClose size={15} />
          </button>
        </div>
      </div>

      {/* Expandable Chat History Drawer (Search, Resume Context, Delete Single or All) */}
      {showHistoryDrawer && (
        <div className="chat-history-drawer">
          <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between' }}>
            <span style={{ fontSize: 12, fontWeight: 600, color: '#e4e4e7' }}>
              Geçmiş Sohbetler ({props.sessions.length})
            </span>
            <div style={{ display: 'flex', gap: 6 }}>
              {props.sessions.length > 0 && (
                <button
                  className="reject-all-link"
                  style={{ fontSize: 11, padding: '2px 6px' }}
                  onClick={async () => {
                    if (window.confirm('Tüm sohbet geçmişini silmek istediğinize emin misiniz?')) {
                      await props.onDeleteAllSessions();
                    }
                  }}
                >
                  Tümünü Sil
                </button>
              )}
              <button className="icon-btn" onClick={() => setShowHistoryDrawer(false)}>
                <X size={13} />
              </button>
            </div>
          </div>

          <div style={{ display: 'flex', alignItems: 'center', gap: 6, background: '#111215', border: '1px solid rgba(255,255,255,0.09)', borderRadius: 7, padding: '5px 8px' }}>
            <Search size={12} color="#71717a" />
            <input
              ref={searchInputRef}
              style={{ flex: 1, background: 'transparent', border: 'none', outline: 'none', fontSize: 12, color: '#f4f4f5' }}
              placeholder="Eski sohbetlerde ara..."
              value={historySearch}
              onChange={(e) => setHistorySearch(e.target.value)}
            />
          </div>

          <div className="chat-history-list">
            {filteredSessions.length === 0 ? (
              <div style={{ fontSize: 12, color: '#71717a', padding: '10px 4px', textAlign: 'center' }}>
                Kayıtlı sohbet bulunamadı.
              </div>
            ) : (
              filteredSessions.map((s) => {
                const isCurrent = s.id === props.activeSession?.id;
                return (
                  <div
                    key={s.id}
                    className={`chat-history-item ${isCurrent ? 'active' : ''}`}
                    onClick={() => {
                      props.onSelectSession(s.id);
                      setShowHistoryDrawer(false);
                    }}
                  >
                    <div style={{ overflow: 'hidden', flex: 1 }}>
                      <div style={{ fontWeight: 500, fontSize: 12.5, color: '#f4f4f5', overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
                        {s.title}
                      </div>
                      <div style={{ fontSize: 11, color: '#71717a', marginTop: 2 }}>
                        {s.activeModeId.toUpperCase()} · {formatRelativeTime(s.updatedAtUtc)}
                      </div>
                    </div>

                    <button
                      className="icon-btn"
                      style={{ color: '#a1a1aa' }}
                      title="Sohbeti Sil"
                      onClick={(e) => {
                        e.stopPropagation();
                        props.onDeleteSession(s.id);
                      }}
                    >
                      <Trash2 size={13} />
                    </button>
                  </div>
                );
              })
            )}
          </div>
        </div>
      )}

      {/* Messages Stream */}
      <div style={{ position: 'relative', flex: 1, display: 'flex', flexDirection: 'column', overflow: 'hidden' }}>
      <div
        ref={messagesWrapRef}
        className="chat-messages"
        onScroll={(e) => {
          const el = e.currentTarget;
          const dist = el.scrollHeight - el.scrollTop - el.clientHeight;
          setShowScrollBottom(dist > 140);
        }}
        onClick={() => showPlusMenu && setShowPlusMenu(false)}
      >
        {messages.length === 0 && !props.isStreaming && (
          <div className="chat-welcome-wrap">
            <div style={{ width: 42, height: 42, borderRadius: 13, background: 'rgba(10, 132, 255, 0.14)', border: '1px solid rgba(10, 132, 255, 0.28)', display: 'flex', alignItems: 'center', justifyContent: 'center' }}>
              <Sparkles size={20} color="#0a84ff" />
            </div>
            <div style={{ fontSize: 14, fontWeight: 600, color: '#f5f5f7' }}>
              Bugün ne inşa edelim?
            </div>
            <div className="chat-welcome-grid">
              <button
                className="chat-quick-card"
                onClick={() => {
                  props.onSelectMode('plan');
                  setPrompt('Projeyi incele, mimariyi analiz et ve adım adım geliştirme planı çıkar.');
                }}
              >
                <span style={{ fontSize: 12, fontWeight: 600, color: '#e5e5ea' }}>Projeyi Planla</span>
                <span style={{ fontSize: 11, color: '#8e8e93' }}>Plan modunda mimari yol haritası çıkar</span>
              </button>
              <button
                className="chat-quick-card"
                onClick={() => {
                  props.onSelectMode('agent');
                  props.onSendMessage('Projeyi derleyip test et, bulduğun tüm hataları düzelt ve çalıştığını doğrula.', [], 'agent');
                }}
              >
                <span style={{ fontSize: 12, fontWeight: 600, color: '#e5e5ea' }}>Hataları Bul &amp; Çöz</span>
                <span style={{ fontSize: 11, color: '#8e8e93' }}>Build/test çalıştırıp hataları otomatik onar</span>
              </button>
              <button
                className="chat-quick-card"
                onClick={() => {
                  props.onSelectMode('agent');
                  setPrompt('Yeni bir özellik ekle: ');
                }}
              >
                <span style={{ fontSize: 12, fontWeight: 600, color: '#e5e5ea' }}>Kod / UI Geliştir</span>
                <span style={{ fontSize: 11, color: '#8e8e93' }}>Dosyaları doğrudan projeye yazdır</span>
              </button>
              <button
                className="chat-quick-card"
                onClick={() => {
                  props.onSelectMode('ask');
                  props.onSendMessage('@Git değişikliklerini incele, olası bug ve iyileştirme noktalarını özetle.', [], 'ask');
                }}
              >
                <span style={{ fontSize: 12, fontWeight: 600, color: '#e5e5ea' }}>@Git Kod İnceleme</span>
                <span style={{ fontSize: 11, color: '#8e8e93' }}>Değişiklikleri hızlıca gözden geçir</span>
              </button>
            </div>
          </div>
        )}

        {messages.map((msg) => {
          if (msg.role === 'user') {
            return (
              <div key={msg.id} className="user-bubble-row">
                <div className="user-bubble">
                  {msg.contextReferences && msg.contextReferences.length > 0 && (
                    <div style={{ display: 'flex', gap: 4, flexWrap: 'wrap', marginBottom: 4 }}>
                      {msg.contextReferences.map((r) => (
                        <span key={r} className="chip" style={{ fontSize: 10 }}>@{r}</span>
                      ))}
                    </div>
                  )}
                  <div style={{ whiteSpace: 'pre-wrap' }}>{msg.content}</div>
                </div>
              </div>
            );
          }

          const knownFiles = new Set<string>(
            (msg.createdDiffs ?? []).map((d) => d.relativePath.toLowerCase())
          );
          const planRecord = msg.toolCalls?.find((tool) => tool.toolName === 'save_plan' && tool.success);
          let approvedPlanPath: string | undefined;
          try {
            approvedPlanPath = planRecord ? JSON.parse(planRecord.argumentsJson).path : undefined;
          } catch {
            approvedPlanPath = undefined;
          }

          return (
            <div key={msg.id} className="assistant-turn">
              {/* "Worked for 15s >" Collapsible Thinking + Tool trace */}
              <WorkTraceCollapsible
                elapsedSec={msg.durationSeconds ?? 6}
                reasoning={msg.reasoningContent}
                tools={msg.toolCalls ?? []}
              />

              {/* Clean Markdown Prose + Closed Code Blocks */}
              <MessageContentRenderer
                content={msg.content}
                knownFiles={knownFiles}
                onOpenFile={props.onOpenFileInEditor}
                onApplyCode={props.onApplyCodeBlockToEditor}
              />

              {/* "1 file changed +480 -0 >   [Review]" */}
              {msg.createdDiffs && msg.createdDiffs.length > 0 && (
                <TurnChangesSummaryCard
                  diffs={msg.createdDiffs}
                  pendingDiffs={props.pendingDiffs}
                  onInspectDiff={props.onInspectDiff}
                  onOpenFile={props.onOpenFileInEditor}
                  onAcceptDiff={props.onAcceptDiff}
                  onRejectDiff={props.onRejectDiff}
                />
              )}

              {/* Plan Mode Execution Actions: 1-Click Build Plan + Open Plan in Editor */}
              {msg.modeId === 'plan' && !props.isStreaming && (
                <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
                  <button
                    className="accept-all-pill"
                    style={{ display: 'inline-flex', alignItems: 'center', gap: 6, padding: '6px 13px' }}
                    onClick={() => {
                      if (approvedPlanPath) {
                        props.onBuildPlan(approvedPlanPath);
                      } else {
                        props.onSelectMode('agent');
                        props.onSendMessage(
                          'Planı onayladım. Yeniden plan yazmadan doğrudan proje kaynak kod dosyalarını oluşturarak tüm görevleri tamamla.',
                          [],
                          'agent',
                          msg.content
                        );
                      }
                    }}
                    title="Tekrar onay sormadan doğrudan Agent modunda kodlamaya başla"
                  >
                    <Play size={12} /> Planı Şimdi Uygula (Build Plan)
                  </button>

                  {approvedPlanPath && (
                    <button
                      className="btn"
                      style={{ display: 'inline-flex', alignItems: 'center', gap: 5, padding: '5px 11px' }}
                      onClick={() => props.onOpenFileInEditor(approvedPlanPath!)}
                      title="Plan Markdown dosyasını editörde aç ve incele/düzenle"
                    >
                      <FileCode2 size={12} /> Planı Aç ve Oku
                    </button>
                  )}
                </div>
              )}

              {/* One-click Resume if a turn ever paused on safety ceiling */}
              {msg.modeId !== 'plan' &&
                !props.isStreaming &&
                msg.content.includes('Maksimum güvenlik tur sınırına ulaşıldı') && (
                  <div>
                    <button
                      className="accept-all-pill"
                      style={{ display: 'inline-flex', alignItems: 'center', gap: 5, padding: '5px 12px' }}
                      onClick={() =>
                        props.onSendMessage(
                          'Kaldığın yerden devam et ve eksik kalan tüm dosya ve fazları eksiksiz tamamla.',
                          [],
                          'agent'
                        )
                      }
                    >
                      <Play size={12} /> Kaldığı Yerden Devam Et
                    </button>
                  </div>
                )}

              {/* Subtle Action Footer: Copy, Retry, Thumbs, Relative Time */}
              <div className="turn-footer-bar">
                <button
                  className="turn-footer-icon"
                  title="Yanıtı Kopyala"
                  onClick={() => {
                    navigator.clipboard.writeText(msg.content);
                    setCopiedMsgId(msg.id);
                    setTimeout(() => setCopiedMsgId(null), 1300);
                  }}
                >
                  {copiedMsgId === msg.id ? <Check size={13} color="#4ade80" /> : <Copy size={13} />}
                </button>
                <button
                  className="turn-footer-icon"
                  title="Yeniden Çalıştır"
                  onClick={() => {
                    const lastUser = [...messages].reverse().find((x) => x.role === 'user');
                    if (lastUser) props.onSendMessage(lastUser.content, []);
                  }}
                >
                  <RotateCcw size={13} />
                </button>
                <button className="turn-footer-icon" title="Faydalı">
                  <ThumbsUp size={13} />
                </button>
                <button className="turn-footer-icon" title="Geliştirilmeli">
                  <ThumbsDown size={13} />
                </button>
                <span style={{ marginLeft: 2 }}>{formatRelativeTime(msg.createdAtUtc)}</span>
              </div>
            </div>
          );
        })}

        {/* Live Streaming Turn (with macOS pulse status indicator) */}
        {props.isStreaming && (
          <div className="assistant-turn">
            <div style={{ display: 'inline-flex', alignItems: 'center', gap: 7, fontSize: 11.5, color: '#aeaeb2' }}>
              <span className="live-pulse-dot" />
              <span>
                {props.streamingTools.length > 0 && !props.streamingText
                  ? 'Araç çalıştırılıyor…'
                  : props.streamingText
                    ? 'Yanıt yazılıyor…'
                    : 'Düşünüyor…'}
              </span>
            </div>
            <WorkTraceCollapsible
              isLive
              elapsedSec={liveElapsedSec}
              reasoning={props.streamingReasoning}
              tools={props.streamingTools}
            />

            {props.pendingTerminalApprovals.map((req) => (
              <div
                key={req.approvalId}
                style={{
                  background: '#191a1f',
                  border: '1px solid rgba(234, 179, 8, 0.45)',
                  borderRadius: 10,
                  padding: '11px 13px',
                  margin: '8px 0',
                  display: 'flex',
                  flexDirection: 'column',
                  gap: 8,
                  boxShadow: '0 8px 24px rgba(0, 0, 0, 0.35)'
                }}
              >
                <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 8 }}>
                  <span style={{ display: 'inline-flex', alignItems: 'center', gap: 6, fontSize: 12.5, fontWeight: 600, color: '#fde047' }}>
                    <Terminal size={14} color="#facc15" /> Terminal Komutu Onayı Bekleniyor
                  </span>
                  <span className="chip" style={{ fontSize: 10.5, color: '#a1a1aa' }}>
                    {req.reason}
                  </span>
                </div>

                <div
                  style={{
                    background: '#101114',
                    border: '1px solid rgba(255,255,255,0.08)',
                    borderRadius: 7,
                    padding: '8px 10px',
                    fontFamily: 'var(--font-mono)',
                    fontSize: 12,
                    color: '#f4f4f5',
                    overflowX: 'auto',
                    whiteSpace: 'pre-wrap',
                    wordBreak: 'break-all'
                  }}
                >
                  {req.command}
                </div>

                {req.workingDirectory && (
                  <div style={{ fontSize: 11, color: '#8b8d97' }}>
                    Klasör: <code>{req.workingDirectory}</code>
                  </div>
                )}

                <div style={{ display: 'flex', alignItems: 'center', gap: 7, flexWrap: 'wrap', marginTop: 2 }}>
                  <button
                    className="accept-all-pill"
                    style={{ display: 'inline-flex', alignItems: 'center', gap: 5, padding: '5px 11px' }}
                    onClick={() => props.onResolveTerminalApproval(req.approvalId, 'approve')}
                  >
                    <Check size={12} /> Çalıştır (Onayla)
                  </button>

                  <button
                    className="btn"
                    style={{
                      display: 'inline-flex',
                      alignItems: 'center',
                      gap: 5,
                      padding: '5px 10px',
                      borderColor: 'rgba(59, 130, 246, 0.45)',
                      color: '#93c5fd'
                    }}
                    title="Ayarlardaki Terminal Onay Politikasını 'Tüm Güvenli Komutlara Otomatik İzin Ver' olarak günceller"
                    onClick={() => props.onResolveTerminalApproval(req.approvalId, 'allow_always')}
                  >
                    <Zap size={12} /> Her Zaman İzin Ver
                  </button>

                  <button
                    className="btn btn-danger"
                    style={{ display: 'inline-flex', alignItems: 'center', gap: 5, padding: '5px 10px' }}
                    onClick={() => props.onResolveTerminalApproval(req.approvalId, 'reject')}
                  >
                    <X size={12} /> Reddet
                  </button>
                </div>
              </div>
            ))}

            <MessageContentRenderer
              content={props.streamingText}
              isLive
              knownFiles={new Set(props.streamingDiffs.map((d) => d.relativePath.toLowerCase()))}
              onOpenFile={props.onOpenFileInEditor}
              onApplyCode={props.onApplyCodeBlockToEditor}
            />

            {props.streamingDiffs.length > 0 && (
              <TurnChangesSummaryCard
                diffs={props.streamingDiffs}
                pendingDiffs={props.streamingDiffs}
                onInspectDiff={props.onInspectDiff}
                onOpenFile={props.onOpenFileInEditor}
                onAcceptDiff={props.onAcceptDiff}
                onRejectDiff={props.onRejectDiff}
              />
            )}
          </div>
        )}

        {props.queuedPrompts.length > 0 && (
          <div className="work-trace-drawer" style={{ borderColor: 'rgba(234, 179, 8, 0.35)' }}>
            <span>Sırada bekleyen ({props.queuedPrompts.length}): {props.queuedPrompts[0]}</span>
          </div>
        )}

        <div ref={bottomRef} />
      </div>
      {showScrollBottom && (
        <button
          className="scroll-bottom-fab"
          onClick={() => bottomRef.current?.scrollIntoView({ behavior: 'smooth' })}
          title="En son mesaja in"
        >
          <ChevronDown size={12} /> En Alta İn
        </button>
      )}
      </div>

      {/* Docked "N Files With Changes [Reject all] [Accept all]" Tray Above Composer (Images 1 & 4) */}
      {props.pendingDiffs.length > 0 && (
        <div className="changes-dock-tray">
          {dockFilesOpen &&
            props.pendingDiffs.map((d) => {
              const fullPathDisplay = props.workspacePath
                ? `${props.workspacePath.replace(/[/\\]+$/, '')}\\${d.relativePath.replace(/\//g, '\\')}`
                : d.relativePath;
              return (
                <div
                  key={d.id}
                  className="changes-dock-file-row"
                  onClick={() => props.onInspectDiff(d)}
                  title="Değişiklikleri editörde incelemek için tıkla"
                >
                  <span style={{ color: '#f59e0b', fontSize: 13, lineHeight: 1 }}>⊡</span>
                  <span style={{ color: '#4ade80', fontFamily: 'var(--font-mono)', fontSize: 11.5 }}>
                    +{d.addedLines}
                  </span>
                  <span style={{ color: '#f87171', fontFamily: 'var(--font-mono)', fontSize: 11.5 }}>
                    -{d.removedLines}
                  </span>
                  <strong style={{ color: '#f4f4f5', fontWeight: 600 }}>
                    {d.relativePath.split('/').pop()}
                  </strong>
                  <span style={{ color: '#71717a', fontSize: 11.5, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap', flex: 1 }}>
                    {fullPathDisplay}
                  </span>
                  <button
                    className="icon-btn"
                    style={{ color: '#4ade80', padding: 2 }}
                    title="Accept file"
                    onClick={(e) => {
                      e.stopPropagation();
                      props.onAcceptDiff(d.id);
                    }}
                  >
                    <Check size={13} />
                  </button>
                  <button
                    className="icon-btn"
                    style={{ color: '#f87171', padding: 2 }}
                    title="Reject & Revert file"
                    onClick={(e) => {
                      e.stopPropagation();
                      props.onRejectDiff(d.id);
                    }}
                  >
                    <X size={13} />
                  </button>
                </div>
              );
            })}

          <div className="changes-dock-footer">
            <div
              style={{ display: 'flex', alignItems: 'center', gap: 6, cursor: 'pointer', color: '#e4e4e7', fontWeight: 500 }}
              onClick={() => setDockFilesOpen((v) => !v)}
            >
              <FileDiff size={13} color="#a1a1aa" />
              <span>
                {props.pendingDiffs.length} {props.pendingDiffs.length === 1 ? 'File' : 'Files'} With Changes
              </span>
              {dockFilesOpen ? <ChevronUp size={13} color="#71717a" /> : <ChevronDown size={13} color="#71717a" />}
            </div>

            <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
              <button className="reject-all-link" onClick={props.onRejectAllDiffs}>
                Reject all
              </button>
              <button className="accept-all-pill" onClick={props.onAcceptAllDiffs}>
                Accept all
              </button>
            </div>
          </div>
        </div>
      )}

      {/* Sleek Bottom Composer Box (Exact match to Images 1-4 + Preserved "+" Actions Popover) */}
      <div className="composer-outer">
        {showPlusMenu && (
          <div className="composer-plus-menu">
            <div style={{ fontSize: 10.5, fontWeight: 700, color: '#71717a', padding: '3px 8px' }}>
              BAĞLAM & AKSİYONLAR (@ / /)
            </div>
            {props.activeFilePath && (
              <div
                className="tree-row"
                onClick={() => {
                  const fp = props.activeFilePath!;
                  if (!attachedFiles.includes(fp)) setAttachedFiles((prev) => [...prev, fp]);
                  setShowPlusMenu(false);
                }}
              >
                <Paperclip size={12} color="#60a5fa" />
                <span className="tree-name">Aktif Dosya: {props.activeFilePath.split('/').pop()}</span>
              </div>
            )}
            <div
              className="tree-row"
              onClick={() => {
                setPrompt((p) => (p.includes('@Git') ? p : `@Git ${p}`));
                setShowPlusMenu(false);
              }}
            >
              <AtSign size={12} color="#4ade80" />
              <span className="tree-name">@Git Değişikliklerini Ekle</span>
            </div>
            {props.skills.map((sk) => (
              <div
                key={sk.id}
                className="tree-row"
                onClick={() => {
                  setPrompt((p) => `/${sk.slashCommand} ${p}`);
                  setShowPlusMenu(false);
                }}
              >
                <Sparkles size={12} color="#a78bfa" />
                <span className="tree-name">/{sk.slashCommand} · {sk.name}</span>
              </div>
            ))}
          </div>
        )}

        <div
          className="composer-card"
          onDragOver={(e) => {
            e.preventDefault();
          }}
          onDrop={(e) => {
            e.preventDefault();
            const files = Array.from(e.dataTransfer.files || []);
            files.forEach((file, idx) => {
              if (!file.type.startsWith('image/')) return;
              const reader = new FileReader();
              reader.onload = () => {
                const dataUrl = typeof reader.result === 'string' ? reader.result : '';
                if (dataUrl) {
                  setPastedImages((prev) => [
                    ...prev,
                    { id: `${Date.now()}-drop-${idx}`, name: file.name || `image-${prev.length + 1}.png`, dataUrl }
                  ]);
                }
              };
              reader.readAsDataURL(file);
            });
          }}
        >
          <div
            title="Yazı alanını büyütmek/küçültmek için yukarı veya aşağı sürükleyin"
            onMouseDown={(e) => {
              e.preventDefault();
              const startY = e.clientY;
              const startH = composerHeight;
              document.body.classList.add('resizing-row');
              const onMove = (ev: MouseEvent) => {
                const next = Math.min(340, Math.max(52, startH + (startY - ev.clientY)));
                setComposerHeight(next);
              };
              const onUp = () => {
                document.body.classList.remove('resizing-row');
                window.removeEventListener('mousemove', onMove);
                window.removeEventListener('mouseup', onUp);
              };
              window.addEventListener('mousemove', onMove);
              window.addEventListener('mouseup', onUp);
            }}
            style={{
              height: 7,
              marginTop: -6,
              marginBottom: 2,
              cursor: 'ns-resize',
              display: 'flex',
              alignItems: 'center',
              justifyContent: 'center'
            }}
          >
            <span style={{ width: 34, height: 3, borderRadius: 99, background: 'rgba(255,255,255,0.16)' }} />
          </div>

          {(attachedFiles.length > 0 || pastedImages.length > 0) && (
            <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap', alignItems: 'center' }}>
              {attachedFiles.map((f) => (
                <span key={f} className="chip" style={{ fontSize: 11 }}>
                  @{f.split('/').pop()}
                  <X
                    size={10}
                    style={{ cursor: 'pointer' }}
                    onClick={() => setAttachedFiles((prev) => prev.filter((x) => x !== f))}
                  />
                </span>
              ))}
              {pastedImages.map((img) => (
                <span key={img.id} className="chip" style={{ fontSize: 11, gap: 5, padding: '2px 6px' }}>
                  <img
                    src={img.dataUrl}
                    alt={img.name}
                    style={{ width: 18, height: 18, objectFit: 'cover', borderRadius: 3 }}
                  />
                  {img.name}
                  <X
                    size={10}
                    style={{ cursor: 'pointer' }}
                    onClick={() => setPastedImages((prev) => prev.filter((x) => x.id !== img.id))}
                  />
                </span>
              ))}
            </div>
          )}

          <textarea
            className="composer-textarea"
            style={{ height: composerHeight, minHeight: 52, maxHeight: 340, resize: 'none' }}
            placeholder="Ask anything, @ to mention, / for actions (Ctrl+V ile görsel yapıştır)"
            value={prompt}
            onChange={(e) => setPrompt(e.target.value)}
            onPaste={(e) => {
              const items = e.clipboardData?.items;
              if (!items) return;
              for (let i = 0; i < items.length; i++) {
                const item = items[i];
                if (item.type.startsWith('image/')) {
                  const file = item.getAsFile();
                  if (!file) continue;
                  const reader = new FileReader();
                  reader.onload = () => {
                    const dataUrl = typeof reader.result === 'string' ? reader.result : '';
                    if (dataUrl) {
                      setPastedImages((prev) => [
                        ...prev,
                        {
                          id: `${Date.now()}-${i}`,
                          name: file.name || `pasted-image-${prev.length + 1}.png`,
                          dataUrl
                        }
                      ]);
                    }
                  };
                  reader.readAsDataURL(file);
                }
              }
            }}
            onKeyDown={(e) => {
              if (e.key === 'Enter' && !e.shiftKey) {
                e.preventDefault();
                handleSend();
              }
            }}
          />

          <div className="composer-toolbar">
            <div style={{ display: 'flex', alignItems: 'center', gap: 5, flexWrap: 'wrap' }}>
              <button
                className="icon-btn"
                style={{
                  color: '#d1d1d6',
                  background: 'rgba(255,255,255,0.06)',
                  borderRadius: '50%',
                  width: 26,
                  height: 26
                }}
                title="Bağlam (@dosya, @Git) ve /skill aksiyonları ekle"
                onClick={() => setShowPlusMenu((v) => !v)}
              >
                <Plus size={14} />
              </button>

              <div className="composer-pill-group">
                <Sparkles size={12} color="#0a84ff" />
                <select
                  className="ghost-select"
                  style={{ maxWidth: 158 }}
                  value={`${props.selectedProviderId}::${props.selectedModelId}`}
                  onChange={(e) => {
                    const [pid, mid] = e.target.value.split('::');
                    if (pid && mid) props.onSelectProviderAndModel(pid, mid);
                  }}
                  title="Aktif LLM Modeli"
                >
                  {allModelOptions.map((opt) => (
                    <option key={`${opt.providerId}::${opt.modelId}`} value={`${opt.providerId}::${opt.modelId}`}>
                      {opt.label}
                    </option>
                  ))}
                </select>
              </div>

              <div className="composer-pill-group" title="Thinking / Reasoning Seviyesi">
                <Brain size={11} color="#bf5af2" />
                <select
                  className="ghost-select"
                  style={{ color: '#d9a7ff', fontSize: 11 }}
                  value={thinkingLevel}
                  onChange={(e) => setThinkingLevel(e.target.value as 'off' | 'low' | 'medium' | 'high')}
                >
                  <option value="off">Off</option>
                  <option value="low">Low</option>
                  <option value="medium">Medium</option>
                  <option value="high">High</option>
                </select>
              </div>

              <span
                className="chip"
                style={{
                  fontSize: 10.5,
                  fontWeight: 500,
                  padding: '2px 8px',
                  background: activeModelMeta?.supportsVision ? 'rgba(10, 132, 255, 0.15)' : 'rgba(255, 255, 255, 0.04)',
                  color: activeModelMeta?.supportsVision ? '#64d2ff' : '#8e8e93',
                  borderColor: activeModelMeta?.supportsVision ? 'rgba(100, 210, 255, 0.35)' : 'rgba(255, 255, 255, 0.08)'
                }}
                title={activeModelMeta?.supportsVision ? 'Bu model görsel okumayı (Vision) destekliyor' : 'Bu model yalnızca metin (Vision kapalı)'}
              >
                {activeModelMeta?.supportsVision ? '👁 Vision' : 'Text'}
              </span>

              <div className="composer-pill-group" title="Çalışma Modu (Agent / Plan / Debug / Multitask / Ask)">
                <select
                  className="ghost-select"
                  style={{ color: '#aeaeb2', fontSize: 11 }}
                  value={props.selectedModeId}
                  onChange={(e) => props.onSelectMode(e.target.value)}
                >
                  {props.modes.map((m) => (
                    <option key={m.id} value={m.id}>
                      {m.name}
                    </option>
                  ))}
                </select>
              </div>

              <button
                className="icon-btn"
                style={{ color: '#8e8e93' }}
                title="Model Studio & API Ayarları"
                onClick={props.onOpenModelStudio}
              >
                <Settings2 size={13} />
              </button>
            </div>

            {props.isStreaming ? (
              <button
                className="send-circle-btn stop"
                onClick={props.onStopStream}
                title="Durdur (Stop)"
              >
                <Square size={11} fill="#ef4444" />
              </button>
            ) : (
              <button
                className={`send-circle-btn ${prompt.trim() ? 'ready' : ''}`}
                onClick={handleSend}
                disabled={!prompt.trim()}
                title="Gönder (Enter)"
              >
                <ArrowRight size={15} />
              </button>
            )}
          </div>
        </div>
      </div>
    </div>
  );
};
