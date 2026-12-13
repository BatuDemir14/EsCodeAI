import React, { useCallback, useEffect, useRef, useState } from 'react';
import {
  Bot,
  Cpu,
  FileDiff,
  Files,
  FolderOpen,
  GitBranch,
  Layers,
  MessageSquare,
  PanelBottom,
  PanelLeft,
  PanelRightOpen,
  Search,
  Settings,
  Sliders,
  Sparkles,
  Wifi,
  WifiOff
} from 'lucide-react';
import { apiClient } from './services/apiClient';
import type {
  AgentJob,
  AgentSkill,
  AppSettings,
  AuditLogEntry,
  ChatSession,
  CustomRule,
  GitStatusSummary,
  McpServerConfig,
  ModeProfile,
  PendingDiffChange,
  PendingTerminalApproval,
  ProviderViewDto,
  ToolExecutionRecord,
  WorkspaceNode
} from './types/api';
import { SidebarPane, type SidebarTab } from './components/SidebarPane';
import {
  detectLanguage,
  EditorAndDiffPane,
  type OpenEditorFile
} from './components/EditorAndDiffPane';
import { AgentChatPane } from './components/AgentChatPane';
import {
  FolderBrowserModal,
  SettingsModal,
  type SettingsCategory
} from './components/SettingsModal';

export const App: React.FC = () => {
  const [backendConnected, setBackendConnected] = useState(false);
  const [settings, setSettings] = useState<AppSettings | null>(null);
  const [providers, setProviders] = useState<ProviderViewDto[]>([]);
  const [modes, setModes] = useState<ModeProfile[]>([]);

  const [workspacePath, setWorkspacePath] = useState('');
  const [tree, setTree] = useState<WorkspaceNode | null>(null);
  const [gitStatus, setGitStatus] = useState<GitStatusSummary | null>(null);
  const [gitRemoteUrl, setGitRemoteUrl] = useState('');
  const [pendingDiffs, setPendingDiffs] = useState<PendingDiffChange[]>([]);
  const [auditLogs, setAuditLogs] = useState<AuditLogEntry[]>([]);

  const [rules, setRules] = useState<CustomRule[]>([]);
  const [skills, setSkills] = useState<AgentSkill[]>([]);
  const [mcpServers, setMcpServers] = useState<McpServerConfig[]>([]);
  const [agentJobs, setAgentJobs] = useState<AgentJob[]>([]);

  // Layout & Resizable Panel Dimensions (persisted in localStorage)
  const [sidebarTab, setSidebarTab] = useState<SidebarTab>('explorer');
  const [showSidebar, setShowSidebar] = useState<boolean>(() => {
    try { return JSON.parse(localStorage.getItem('escode.layout.v1') || '{}').showSidebar ?? true; } catch { return true; }
  });
  const [showChatPane, setShowChatPane] = useState<boolean>(() => {
    try { return JSON.parse(localStorage.getItem('escode.layout.v1') || '{}').showChatPane ?? true; } catch { return true; }
  });
  const [showBottomDock, setShowBottomDock] = useState<boolean>(() => {
    try { return JSON.parse(localStorage.getItem('escode.layout.v1') || '{}').showBottomDock ?? true; } catch { return true; }
  });
  const [sidebarWidth, setSidebarWidth] = useState<number>(() => {
    try { return JSON.parse(localStorage.getItem('escode.layout.v1') || '{}').sidebarWidth ?? 270; } catch { return 270; }
  });
  const [chatWidth, setChatWidth] = useState<number>(() => {
    try { return JSON.parse(localStorage.getItem('escode.layout.v1') || '{}').chatWidth ?? 430; } catch { return 430; }
  });
  const [bottomDockHeight, setBottomDockHeight] = useState<number>(() => {
    try { return JSON.parse(localStorage.getItem('escode.layout.v1') || '{}').bottomDockHeight ?? 230; } catch { return 230; }
  });
  const [activeDragTarget, setActiveDragTarget] = useState<'sidebar' | 'chat' | 'dock' | null>(null);
  const prevChatWidthRef = useRef<number>(430);
  const prevDockHeightRef = useRef<number>(230);

  useEffect(() => {
    try {
      localStorage.setItem(
        'escode.layout.v1',
        JSON.stringify({
          showSidebar,
          showChatPane,
          showBottomDock,
          sidebarWidth,
          chatWidth,
          bottomDockHeight
        })
      );
    } catch {}
  }, [showSidebar, showChatPane, showBottomDock, sidebarWidth, chatWidth, bottomDockHeight]);

  const startResize = useCallback(
    (target: 'sidebar' | 'chat' | 'dock', e: React.MouseEvent) => {
      e.preventDefault();
      const startX = e.clientX;
      const startY = e.clientY;
      const startSidebarW = sidebarWidth;
      const startChatW = chatWidth;
      const startDockH = bottomDockHeight;

      setActiveDragTarget(target);
      document.body.classList.add(target === 'dock' ? 'resizing-row' : 'resizing-col');

      const onMouseMove = (ev: MouseEvent) => {
        if (target === 'sidebar') {
          const maxSidebar = Math.max(240, window.innerWidth - (showChatPane ? chatWidth : 0) - 280);
          const next = Math.min(maxSidebar, Math.max(175, startSidebarW + (ev.clientX - startX)));
          setSidebarWidth(next);
        } else if (target === 'chat') {
          const maxChat = Math.max(320, window.innerWidth - (showSidebar ? sidebarWidth : 0) - 270);
          const next = Math.min(maxChat, Math.max(270, startChatW - (ev.clientX - startX)));
          setChatWidth(next);
        } else if (target === 'dock') {
          const maxDock = Math.max(180, window.innerHeight - 170);
          const next = Math.min(maxDock, Math.max(100, startDockH - (ev.clientY - startY)));
          setBottomDockHeight(next);
        }
      };

      const onMouseUp = () => {
        setActiveDragTarget(null);
        document.body.classList.remove('resizing-col', 'resizing-row');
        window.removeEventListener('mousemove', onMouseMove);
        window.removeEventListener('mouseup', onMouseUp);
      };

      window.addEventListener('mousemove', onMouseMove);
      window.addEventListener('mouseup', onMouseUp);
    },
    [sidebarWidth, chatWidth, bottomDockHeight, showChatPane, showSidebar]
  );

  const [settingsModalCat, setSettingsModalCat] = useState<SettingsCategory | null>(null);
  const [showFolderBrowser, setShowFolderBrowser] = useState(false);

  // Editor states
  const [openFiles, setOpenFiles] = useState<OpenEditorFile[]>([]);
  const [activeFilePath, setActiveFilePath] = useState<string | null>(null);
  const [jumpToLine, setJumpToLine] = useState<{ path: string; line: number; seq: number } | null>(null);
  const [showQuickOpen, setShowQuickOpen] = useState(false);
  const [quickOpenQuery, setQuickOpenQuery] = useState('');
  const [selectedCode, setSelectedCode] = useState('');
  const [activeDiffView, setActiveDiffView] = useState<{
    title: string;
    original: string;
    modified: string;
    language: string;
    pendingDiffId?: string;
  } | null>(null);
  const [terminalHistory, setTerminalHistory] = useState('');

  // Chat & Streaming states
  const [sessions, setSessions] = useState<ChatSession[]>([]);
  const [activeSession, setActiveSession] = useState<ChatSession | null>(null);
  const [selectedModeId, setSelectedModeId] = useState('agent');
  const [selectedProviderId, setSelectedProviderId] = useState('local-lmstudio');
  const [selectedModelId, setSelectedModelId] = useState('google/gemma-4-12b-qat');

  const [isStreaming, setIsStreaming] = useState(false);
  const [streamingReasoning, setStreamingReasoning] = useState('');
  const [streamingText, setStreamingText] = useState('');
  const [streamingTools, setStreamingTools] = useState<ToolExecutionRecord[]>([]);
  const [streamingDiffs, setStreamingDiffs] = useState<PendingDiffChange[]>([]);
  const [pendingTerminalApprovals, setPendingTerminalApprovals] = useState<PendingTerminalApproval[]>([]);
  const [queuedPrompts, setQueuedPrompts] = useState<string[]>([]);
  const [sessionTokenTotal, setSessionTokenTotal] = useState(0);
  const [externalPromptInsert, setExternalPromptInsert] = useState('');
  const [toastMsg, setToastMsg] = useState<string | null>(null);

  const abortRef = useRef<AbortController | null>(null);
  const openFilesRef = useRef<OpenEditorFile[]>([]);
  openFilesRef.current = openFiles;

  const showToast = (msg: string) => {
    setToastMsg(msg);
    setTimeout(() => setToastMsg(null), 3500);
  };

  const refreshWorkspaceState = useCallback(async (wsPath: string) => {
    if (!wsPath) return;
    try {
      const [wsTree, gs, diffs, audits, sks, jobs, rem] = await Promise.all([
        apiClient.getTree(wsPath),
        apiClient.getGitStatus(wsPath),
        apiClient.getDiffs(wsPath, 0),
        apiClient.getAuditLogs(60),
        apiClient.getSkills(wsPath),
        apiClient.getAgentJobs(),
        apiClient.gitGetRemote(wsPath).catch(() => ({ remoteUrl: '' }))
      ]);
      setTree(wsTree);
      setGitStatus(gs);
      setGitRemoteUrl(rem.remoteUrl || '');
      setPendingDiffs(diffs);
      setAuditLogs(audits);
      setSkills(sks);
      setAgentJobs(jobs);

      // Reload open files from disk if not dirty (so agent changes appear live in Monaco!)
      const currentOpen = openFilesRef.current;
      if (currentOpen.length > 0) {
        const refreshed = await Promise.all(
          currentOpen.map(async (f) => {
            if (f.content !== f.savedContent) return f;
            try {
              const disk = await apiClient.readFile(wsPath, f.relativePath);
              return { ...f, content: disk.content, savedContent: disk.content };
            } catch {
              return f;
            }
          })
        );
        setOpenFiles(refreshed);
      }
    } catch (err: unknown) {
      showToast(`Workspace load error: ${err instanceof Error ? err.message : String(err)}`);
    }
  }, []);

  useEffect(() => {
    (async () => {
      try {
        await apiClient.checkHealth();
        setBackendConnected(true);

        const [st, provs, mds, rls, mcps] = await Promise.all([
          apiClient.getSettings(),
          apiClient.getProviders(),
          apiClient.getModes(),
          apiClient.getRules(),
          apiClient.getMcpServers()
        ]);

        setSettings(st);
        setProviders(provs);
        setModes(mds);
        setRules(rls);
        setMcpServers(mcps);

        let savedLastModel: { providerId?: string; modelId?: string } | null = null;
        try {
          savedLastModel = JSON.parse(localStorage.getItem('escode.lastModel.v1') || 'null');
        } catch {}

        const initialProviderId = savedLastModel?.providerId || st.defaultProviderId || provs[0]?.id || 'local-lmstudio';
        const initialModelId = savedLastModel?.modelId || st.defaultModelId || provs[0]?.defaultModel || 'google/gemma-4-12b-qat';

        setSelectedModeId(st.defaultModeId || 'agent');
        setSelectedProviderId(initialProviderId);
        setSelectedModelId(initialModelId);

        // Auto-discover LM Studio loaded models silently on startup without overwriting user's saved last model
        const lmProv = provs.find((p) => p.id === 'local-lmstudio');
        if (lmProv) {
          apiClient.discoverModels('local-lmstudio').then((updated) => {
            setProviders((prev) => prev.map((x) => (x.id === updated.id ? updated : x)));
            if (!savedLastModel?.modelId && !st.defaultModelId && updated.defaultModel) {
              setSelectedModelId(updated.defaultModel);
            }
          }).catch(() => {});
        }

        if (st.activeWorkspacePath) {
          setWorkspacePath(st.activeWorkspacePath);
          await refreshWorkspaceState(st.activeWorkspacePath);
          const sessList = await apiClient.getChatSessions(st.activeWorkspacePath);
          setSessions(sessList);
          if (sessList.length > 0) {
            const full = await apiClient.getChatSession(sessList[0].id);
            setActiveSession(full);
          }
        }
      } catch {
        setBackendConnected(false);
      }
    })();
  }, [refreshWorkspaceState]);

  const handleOpenFolderPicker = async () => {
    if (window.escodeDesktop?.isElectron) {
      const picked = await window.escodeDesktop.openDirectoryDialog();
      if (picked) {
        await switchWorkspace(picked);
      }
      return;
    }
    setShowFolderBrowser(true);
  };

  const switchWorkspace = async (newPath: string) => {
    setWorkspacePath(newPath);
    setOpenFiles([]);
    setActiveFilePath(null);
    setActiveDiffView(null);
    setShowFolderBrowser(false);
    await refreshWorkspaceState(newPath);
    const sessList = await apiClient.getChatSessions(newPath);
    setSessions(sessList);
    setActiveSession(null);
    showToast(`Opened workspace: ${newPath}`);
  };

  const handleSelectFile = async (relativePath: string, lineNumber?: number) => {
    if (!workspacePath) return;
    setActiveDiffView(null);
    const existing = openFiles.find((f) => f.relativePath === relativePath);
    if (existing) {
      setActiveFilePath(relativePath);
      if (lineNumber && lineNumber > 0) {
        setJumpToLine({ path: relativePath, line: lineNumber, seq: Date.now() });
      }
      return;
    }

    try {
      const res = await apiClient.readFile(workspacePath, relativePath);
      setOpenFiles((prev) => [
        ...prev,
        { relativePath, content: res.content, savedContent: res.content }
      ]);
      setActiveFilePath(relativePath);
      if (lineNumber && lineNumber > 0) {
        setJumpToLine({ path: relativePath, line: lineNumber, seq: Date.now() });
      }
    } catch (err: unknown) {
      showToast(err instanceof Error ? err.message : String(err));
    }
  };

  // Global VS Code Ctrl+P Quick Open File Palette
  useEffect(() => {
    const onGlobalKeyDown = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && !e.shiftKey && e.key.toLowerCase() === 'p') {
        e.preventDefault();
        setQuickOpenQuery('');
        setShowQuickOpen((v) => !v);
      } else if (e.key === 'Escape' && showQuickOpen) {
        setShowQuickOpen(false);
      }
    };
    window.addEventListener('keydown', onGlobalKeyDown);
    return () => window.removeEventListener('keydown', onGlobalKeyDown);
  }, [showQuickOpen]);

  const allWorkspaceFiles = React.useMemo(() => {
    const out: string[] = [];
    const walk = (n: WorkspaceNode | null) => {
      if (!n) return;
      if (!n.isDirectory && n.relativePath) out.push(n.relativePath);
      for (const ch of n.children || []) walk(ch);
    };
    walk(tree);
    return out;
  }, [tree]);

  const quickOpenMatches = React.useMemo(() => {
    const q = quickOpenQuery.trim().toLowerCase();
    if (!q) return allWorkspaceFiles.slice(0, 30);
    return allWorkspaceFiles
      .filter((p) => p.toLowerCase().includes(q))
      .slice(0, 30);
  }, [allWorkspaceFiles, quickOpenQuery]);

  const handleSaveFile = async (relativePath: string) => {
    const file = openFiles.find((f) => f.relativePath === relativePath);
    if (!file || !workspacePath) return;
    await apiClient.writeFile(workspacePath, relativePath, file.content);
    setOpenFiles((prev) =>
      prev.map((f) => (f.relativePath === relativePath ? { ...f, savedContent: f.content } : f))
    );
    await refreshWorkspaceState(workspacePath);
    showToast(`Saved ${relativePath}`);
  };

  const executeChatTurn = useCallback(
    async (
      userPrompt: string,
      attachedFiles: string[],
      overrideModeId?: string,
      planToExecute?: string,
      approvedPlanPath?: string
    ) => {
      const modeToUse = overrideModeId || selectedModeId;
      setIsStreaming(true);
      setStreamingReasoning('');
      setStreamingText('');
      setStreamingTools([]);
      setStreamingDiffs([]);
      setPendingTerminalApprovals([]);

      const sessionId = activeSession?.id || '';
      const controller = new AbortController();
      abortRef.current = controller;

      let resolvedSessionId = sessionId;
      const activeOpenFile = activeFilePath
        ? openFilesRef.current.find((f) => f.relativePath === activeFilePath)
        : undefined;

      // Frame-batched (requestAnimationFrame) text buffers to prevent per-token React re-renders
      let bufferedReasoning = '';
      let bufferedDelta = '';
      let rafScheduled = false;
      const flushUiTextBuffers = () => {
        rafScheduled = false;
        if (bufferedReasoning) {
          const rChunk = bufferedReasoning;
          bufferedReasoning = '';
          setStreamingReasoning((prev) => prev + rChunk);
        }
        if (bufferedDelta) {
          const dChunk = bufferedDelta;
          bufferedDelta = '';
          setStreamingText((prev) => prev + dChunk);
        }
      };
      const scheduleUiTextFlush = () => {
        if (!rafScheduled) {
          rafScheduled = true;
          requestAnimationFrame(flushUiTextBuffers);
        }
      };

      try {
        await apiClient.streamChatTurn(
          {
            sessionId,
            userPrompt,
            modeId: modeToUse,
            providerId: selectedProviderId,
            modelId: selectedModelId,
            workspacePath,
            activeFilePath,
            activeFileContent: activeOpenFile?.content ?? null,
            selectedCode: selectedCode || null,
            attachedFiles,
            planToExecute,
            approvedPlanPath
          },
          (evt) => {
            if (evt.type === 'session' && evt.text) {
              resolvedSessionId = evt.text;
              setActiveSession((prev) =>
                prev && prev.id === evt.text
                  ? prev
                  : {
                      id: evt.text!,
                      title: userPrompt.slice(0, 44),
                      workspacePath,
                      activeModeId: modeToUse,
                      providerId: selectedProviderId,
                      modelId: selectedModelId,
                      createdAtUtc: new Date().toISOString(),
                      updatedAtUtc: new Date().toISOString(),
                      messages: prev?.messages ?? []
                    }
              );
            } else if (evt.type === 'reasoning' && evt.text) {
              bufferedReasoning += evt.text;
              scheduleUiTextFlush();
            } else if (evt.type === 'delta' && evt.text) {
              bufferedDelta += evt.text;
              scheduleUiTextFlush();
            } else if (evt.type === 'tool_start' && evt.tool) {
              flushUiTextBuffers();
              setStreamingTools((prev) => [...prev, evt.tool!]);
            } else if (evt.type === 'tool_result' && evt.tool) {
              flushUiTextBuffers();
              setStreamingTools((prev) =>
                prev.map((t) => (t.callId === evt.tool!.callId ? evt.tool! : t))
              );
            } else if (evt.type === 'diff_created' && evt.diff) {
              const newDiff = evt.diff;
              setStreamingDiffs((prev) => {
                const idx = prev.findIndex((x) => x.id === newDiff.id);
                if (idx >= 0) {
                  const copy = [...prev];
                  copy[idx] = newDiff;
                  return copy;
                }
                return [...prev, newDiff];
              });

              // Refresh workspace state without navigating the editor. The user can open a change
              // explicitly from the change list or the Review action.
              if (workspacePath) {
                refreshWorkspaceState(workspacePath);
              }
            } else if (evt.type === 'terminal_approval' && evt.approval) {
              flushUiTextBuffers();
              const incoming = evt.approval;
              setPendingTerminalApprovals((prev) =>
                prev.some((a) => a.approvalId === incoming.approvalId) ? prev : [...prev, incoming]
              );
            } else if (evt.type === 'subagent' && evt.subAgent) {
              setAgentJobs((prev) => {
                const idx = prev.findIndex((j) => j.id === evt.subAgent!.id);
                if (idx >= 0) {
                  const next = [...prev];
                  next[idx] = evt.subAgent!;
                  return next;
                }
                return [evt.subAgent!, ...prev];
              });
            } else if (evt.type === 'usage') {
              const added = (evt.promptTokens ?? 0) + (evt.completionTokens ?? 0);
              setSessionTokenTotal((prev) => prev + added);
            } else if (evt.type === 'error' && evt.text) {
              showToast(`Agent Error: ${evt.text}`);
            }
          },
          controller.signal
        );
      } catch (err: unknown) {
        if (!(err instanceof DOMException && err.name === 'AbortError')) {
          showToast(`Stream Error: ${err instanceof Error ? err.message : String(err)}`);
        }
      } finally {
        setIsStreaming(false);
        setPendingTerminalApprovals([]);
        abortRef.current = null;
        if (resolvedSessionId) {
          try {
            const fullSession = await apiClient.getChatSession(resolvedSessionId);
            setActiveSession(fullSession);
            const list = await apiClient.getChatSessions(workspacePath);
            setSessions(list);
          } catch {}
        }
        if (workspacePath) {
          await refreshWorkspaceState(workspacePath);
        }
      }
    },
    [
      activeFilePath,
      activeSession?.id,
      refreshWorkspaceState,
      selectedCode,
      selectedModeId,
      selectedModelId,
      selectedProviderId,
      workspacePath
    ]
  );

  // Drain queued prompts automatically when agent finishes
  useEffect(() => {
    if (!isStreaming && queuedPrompts.length > 0) {
      const [nextPrompt, ...rest] = queuedPrompts;
      setQueuedPrompts(rest);
      executeChatTurn(nextPrompt, []);
    }
  }, [isStreaming, queuedPrompts, executeChatTurn]);

  const handleSendMessage = (
    prompt: string,
    attachedFiles: string[],
    overrideModeId?: string,
    planToExecute?: string,
    approvedPlanPath?: string
  ) => {
    if (isStreaming) {
      setQueuedPrompts((prev) => [...prev, prompt]);
      return;
    }
    executeChatTurn(prompt, attachedFiles, overrideModeId, planToExecute, approvedPlanPath);
  };

  const handleBuildPlan = async (relativePath: string) => {
    const normalizedPath = relativePath.replace(/\\/g, '/');
    if (!/^plans\/.+\.md$/i.test(normalizedPath)) {
      showToast('Yalnızca plans/ içindeki Markdown planları build edilebilir.');
      return;
    }

    const selectedPlan = openFiles.find((file) => file.relativePath.replace(/\\/g, '/') === normalizedPath);
    if (selectedPlan && selectedPlan.content !== selectedPlan.savedContent) {
      await handleSaveFile(normalizedPath);
    }

    setSelectedModeId('agent');
    executeChatTurn(
      `Planı onayladım (${normalizedPath}). Yeniden plan oluşturmadan ve tekrar onay istemeden doğrudan proje kaynak kod dosyalarını oluşturarak tüm görevleri eksiksiz tamamla.`,
      [],
      'agent',
      undefined,
      normalizedPath
    );
  };

  const handleInspectPendingDiff = (diff: PendingDiffChange) => {
    setActiveDiffView({
      title: `${diff.relativePath} (+${diff.addedLines} / -${diff.removedLines})`,
      original: diff.originalContent,
      modified: diff.proposedContent,
      language: detectLanguage(diff.relativePath),
      pendingDiffId: diff.status === 0 ? diff.id : undefined
    });
  };

  const handleAcceptDiff = async (id: string) => {
    try {
      const accepted = await apiClient.acceptDiff(id);
      if (activeDiffView?.pendingDiffId === id) {
        setActiveDiffView(null);
      }
      await refreshWorkspaceState(workspacePath);
      showToast(`Accepted changes in ${accepted.relativePath}`);
    } catch (err: unknown) {
      showToast(err instanceof Error ? err.message : String(err));
    }
  };

  const handleRejectDiff = async (id: string) => {
    try {
      const rejected = await apiClient.rejectDiff(id);
      if (activeDiffView?.pendingDiffId === id) {
        setActiveDiffView(null);
      }
      setOpenFiles((prev) => prev.filter((f) => f.relativePath !== rejected.relativePath));
      await refreshWorkspaceState(workspacePath);
      showToast(`Reverted ${rejected.relativePath} to checkpoint`);
    } catch (err: unknown) {
      showToast(err instanceof Error ? err.message : String(err));
    }
  };

  const theme = settings?.theme ?? 'dark';

  return (
    <div className="ide-shell" data-theme={theme}>
      {/* Top Menu Bar */}
      <header className="topbar">
        <div className="topbar-left">
          <div className="brand-pill">
            <Sparkles size={14} />
            <span>EsCode</span>
          </div>
          <button className="menu-btn" onClick={handleOpenFolderPicker}>
            File · Open Folder
          </button>
          <button className="menu-btn" onClick={() => setShowSidebar((v) => !v)} title="Sol Paneli Aç / Kapat">
            <PanelLeft size={13} /> Sol Panel
          </button>
          <button className="menu-btn" onClick={() => setShowBottomDock((v) => !v)} title="Terminali Aç / Kapat">
            <PanelBottom size={13} /> Terminal
          </button>
          <button className="menu-btn" onClick={() => setShowChatPane((v) => !v)} title="Sağ Chat Panelini Aç / Kapat">
            <MessageSquare size={13} /> Agent Chat
          </button>
          <button className="menu-btn" onClick={() => setSettingsModalCat('models')}>
            <Cpu size={13} /> Model Studio
          </button>
          <button className="menu-btn" onClick={() => setSettingsModalCat('general')}>
            <Settings size={13} /> Settings
          </button>
        </div>

        <div className="topbar-center">
          <div className="workspace-pill" onClick={handleOpenFolderPicker} title="Click to switch workspace folder">
            <FolderOpen size={13} color="#e3b341" />
            <span>{workspacePath || 'Select Workspace Folder...'}</span>
          </div>
        </div>

        <div className="topbar-right">
          {toastMsg && (
            <span className="chip" style={{ borderColor: 'var(--accent)', color: 'var(--text-primary)' }}>
              {toastMsg}
            </span>
          )}
          <span className="chip" title=".NET 10 SOLID API Backend Status">
            {backendConnected ? (
              <>
                <Wifi size={11} color="var(--success)" /> API Online
              </>
            ) : (
              <>
                <WifiOff size={11} color="var(--danger)" /> API Offline
              </>
            )}
          </span>
        </div>
      </header>

      {/* Main 3-Pane IDE Area */}
      <div className="ide-main">
        {/* Left Activity Bar */}
        <nav className="activity-bar">
          <div className="activity-group">
            <button
              className={`activity-icon ${showSidebar && sidebarTab === 'explorer' ? 'active' : ''}`}
              title="Workspace Explorer (Gizlemek için aktif sekmeye tekrar tıkla)"
              onClick={() => {
                if (showSidebar && sidebarTab === 'explorer') {
                  setShowSidebar(false);
                } else {
                  setSidebarTab('explorer');
                  setShowSidebar(true);
                }
              }}
            >
              <Files size={18} />
            </button>
            <button
              className={`activity-icon ${showSidebar && sidebarTab === 'search' ? 'active' : ''}`}
              title="Codebase Search"
              onClick={() => {
                if (showSidebar && sidebarTab === 'search') {
                  setShowSidebar(false);
                } else {
                  setSidebarTab('search');
                  setShowSidebar(true);
                }
              }}
            >
              <Search size={18} />
            </button>
            <button
              className={`activity-icon ${showSidebar && sidebarTab === 'git' ? 'active' : ''}`}
              title="Source Control (Git)"
              onClick={() => {
                if (showSidebar && sidebarTab === 'git') {
                  setShowSidebar(false);
                } else {
                  setSidebarTab('git');
                  setShowSidebar(true);
                }
              }}
            >
              <GitBranch size={18} />
              {(gitStatus?.changes.length ?? 0) > 0 && (
                <span className="badge-count">{gitStatus!.changes.length}</span>
              )}
            </button>
            <button
              className={`activity-icon ${showSidebar && sidebarTab === 'customize' ? 'active' : ''}`}
              title="Rules & Skills (SKILL.md)"
              onClick={() => {
                if (showSidebar && sidebarTab === 'customize') {
                  setShowSidebar(false);
                } else {
                  setSidebarTab('customize');
                  setShowSidebar(true);
                }
              }}
            >
              <Sliders size={18} />
            </button>
            <button
              className={`activity-icon ${showSidebar && sidebarTab === 'agents' ? 'active' : ''}`}
              title="Multi-Agent Manager"
              onClick={() => {
                if (showSidebar && sidebarTab === 'agents') {
                  setShowSidebar(false);
                } else {
                  setSidebarTab('agents');
                  setShowSidebar(true);
                }
              }}
            >
              <Layers size={18} />
              {agentJobs.some((j) => j.status === 1) && <span className="badge-count">●</span>}
            </button>
          </div>

          <div className="activity-group">
            <button
              className="activity-icon"
              title="Model Studio (Local & Paid APIs)"
              onClick={() => setSettingsModalCat('models')}
            >
              <Cpu size={18} />
            </button>
            <button
              className="activity-icon"
              title="EsCode Settings"
              onClick={() => setSettingsModalCat('general')}
            >
              <Settings size={18} />
            </button>
          </div>
        </nav>

        {/* Left Sidebar Pane + Vertical Drag Resizer */}
        {showSidebar && (
          <>
            <SidebarPane
              width={sidebarWidth}
              onCollapse={() => setShowSidebar(false)}
              activeTab={sidebarTab}
            workspacePath={workspacePath}
            tree={tree}
            activeFilePath={activeFilePath}
            onSelectFile={handleSelectFile}
            onRefreshWorkspace={() => refreshWorkspaceState(workspacePath)}
            onOpenFolderPicker={handleOpenFolderPicker}
            onCreateFile={async (rel) => {
              await apiClient.writeFile(workspacePath, rel, '');
              await refreshWorkspaceState(workspacePath);
              await handleSelectFile(rel);
            }}
            onCreateFolder={async (rel) => {
              await apiClient.createFolder(workspacePath, rel);
              await refreshWorkspaceState(workspacePath);
            }}
            onDeletePath={async (rel) => {
              await apiClient.deletePath(workspacePath, rel);
              setOpenFiles((prev) => prev.filter((f) => f.relativePath !== rel && !f.relativePath.startsWith(`${rel}/`)));
              if (activeFilePath === rel || activeFilePath?.startsWith(`${rel}/`)) setActiveFilePath(null);
              await refreshWorkspaceState(workspacePath);
            }}
            onRenamePath={async (oldRel, newRel) => {
              await apiClient.renamePath(workspacePath, oldRel, newRel);
              setOpenFiles((prev) =>
                prev.map((f) => (f.relativePath === oldRel ? { ...f, relativePath: newRel } : f))
              );
              if (activeFilePath === oldRel) setActiveFilePath(newRel);
              await refreshWorkspaceState(workspacePath);
              showToast(`Renamed to ${newRel}`);
            }}
            onAddPathToChat={(rel) => {
              setShowChatPane(true);
              setExternalPromptInsert(`@${rel} `);
            }}
            onSearchCode={(q) => apiClient.searchCode(workspacePath, q)}
            gitStatus={gitStatus}
            gitRemoteUrl={gitRemoteUrl}
            onGitStage={async (p) => { await apiClient.gitStage(workspacePath, p); await refreshWorkspaceState(workspacePath); }}
            onGitStageAll={async () => { await apiClient.gitStageAll(workspacePath); await refreshWorkspaceState(workspacePath); }}
            onGitUnstage={async (p) => { await apiClient.gitUnstage(workspacePath, p); await refreshWorkspaceState(workspacePath); }}
            onGitDiscard={async (p) => { await apiClient.gitDiscard(workspacePath, p); await refreshWorkspaceState(workspacePath); }}
            onGitCommit={async (msg) => {
              try {
                const res = await apiClient.gitCommit(workspacePath, msg);
                showToast(res.output || 'Committed changes');
                await refreshWorkspaceState(workspacePath);
              } catch (err: unknown) {
                showToast(`Commit hatası: ${err instanceof Error ? err.message : String(err)}`);
              }
            }}
            onGitGenerateCommitMsg={async () => {
              const res = await apiClient.gitGenerateCommitMessage(workspacePath, selectedProviderId, selectedModelId);
              return res.message;
            }}
            onGitCheckout={async (branch, createNew) => {
              try {
                const res = await apiClient.gitCheckout(workspacePath, branch, createNew);
                showToast(res.output || `Switched to ${branch}`);
                await refreshWorkspaceState(workspacePath);
              } catch (err: unknown) {
                showToast(`Branch hatası: ${err instanceof Error ? err.message : String(err)}`);
              }
            }}
            onGitPush={async () => {
              try {
                const res = await apiClient.gitPush(workspacePath);
                showToast(res.output || 'Pushed to remote');
                await refreshWorkspaceState(workspacePath);
              } catch (err: unknown) {
                showToast(`Push hatası: ${err instanceof Error ? err.message : String(err)}`);
              }
            }}
            onGitPull={async () => {
              try {
                const res = await apiClient.gitPull(workspacePath);
                showToast(res.output || 'Pulled from remote');
                await refreshWorkspaceState(workspacePath);
              } catch (err: unknown) {
                showToast(`Pull hatası: ${err instanceof Error ? err.message : String(err)}`);
              }
            }}
            onGitFetch={async () => {
              try {
                const res = await apiClient.gitFetch(workspacePath);
                showToast(res.output || 'Fetched remote');
                await refreshWorkspaceState(workspacePath);
              } catch (err: unknown) {
                showToast(`Fetch hatası: ${err instanceof Error ? err.message : String(err)}`);
              }
            }}
            onGitSetRemote={async (url) => {
              try {
                const res = await apiClient.gitSetRemote(workspacePath, url);
                showToast(res.output || 'Remote updated');
                await refreshWorkspaceState(workspacePath);
              } catch (err: unknown) {
                showToast(`Remote hatası: ${err instanceof Error ? err.message : String(err)}`);
              }
            }}
            onGitStash={async () => {
              try {
                const res = await apiClient.gitStash(workspacePath);
                showToast(res.output || 'Changes stashed');
                await refreshWorkspaceState(workspacePath);
              } catch (err: unknown) {
                showToast(`Stash hatası: ${err instanceof Error ? err.message : String(err)}`);
              }
            }}
            onGitStashPop={async () => {
              try {
                const res = await apiClient.gitStashPop(workspacePath);
                showToast(res.output || 'Stash applied');
                await refreshWorkspaceState(workspacePath);
              } catch (err: unknown) {
                showToast(`Stash Pop hatası: ${err instanceof Error ? err.message : String(err)}`);
              }
            }}
            onGitInit={async () => {
              await apiClient.gitInit(workspacePath);
              await refreshWorkspaceState(workspacePath);
              showToast('Initialized Git repository');
            }}
            onViewGitDiff={async (path, staged) => {
              const [{ diff }, currentFile] = await Promise.all([
                apiClient.getGitDiff(workspacePath, path, staged),
                apiClient.readFile(workspacePath, path).catch(() => ({ content: '' }))
              ]);
              setActiveDiffView({
                title: `Git Diff: ${path}`,
                original: diff || '(No diff preview available)',
                modified: currentFile.content,
                language: detectLanguage(path)
              });
            }}
            rules={rules}
            skills={skills}
            mcpServers={mcpServers}
            onSaveRule={async (r) => {
              await apiClient.saveRule(r);
              setRules(await apiClient.getRules());
            }}
            onDeleteRule={async (id) => {
              await apiClient.deleteRule(id);
              setRules(await apiClient.getRules());
            }}
            onSaveSkill={async (s) => {
              await apiClient.saveSkill(s);
              setSkills(await apiClient.getSkills(workspacePath));
            }}
            onDeleteSkill={async (id) => {
              await apiClient.deleteSkill(id);
              setSkills(await apiClient.getSkills(workspacePath));
            }}
            onInvokeSkillInChat={(slash) => {
              setShowChatPane(true);
              setExternalPromptInsert(slash);
            }}
            agentJobs={agentJobs}
            onCancelJob={async (id) => {
              await apiClient.cancelAgentJob(id);
              setAgentJobs(await apiClient.getAgentJobs());
            }}
          />
            <div
              className={`pane-resizer-x ${activeDragTarget === 'sidebar' ? 'dragging' : ''}`}
              onMouseDown={(e) => startResize('sidebar', e)}
              onDoubleClick={() => setSidebarWidth(270)}
              title="Sürükleyerek Sol Panel genişliğini ayarla (Sıfırlamak için çift tıkla)"
            />
          </>
        )}

        {/* Center Editor + Diff Viewer + Terminal */}
        <EditorAndDiffPane
          theme={theme}
          workspacePath={workspacePath}
          openFiles={openFiles}
          activeFilePath={activeFilePath}
          onSelectTab={setActiveFilePath}
          onCloseTab={(path) => {
            setOpenFiles((prev) => {
              const next = prev.filter((f) => f.relativePath !== path);
              if (activeFilePath === path) {
                setActiveFilePath(next.length > 0 ? next[next.length - 1].relativePath : null);
              }
              return next;
            });
          }}
          onChangeFileContent={(path, newContent) => {
            setOpenFiles((prev) =>
              prev.map((f) => (f.relativePath === path ? { ...f, content: newContent } : f))
            );
          }}
          onSaveFile={handleSaveFile}
          onBuildPlan={handleBuildPlan}
          isStreaming={isStreaming}
          onSelectedCodeChange={setSelectedCode}
          onRunInlineEdit={async (instruction, snippet) => {
            if (!activeFilePath) return null;
            const activeFile = openFiles.find((f) => f.relativePath === activeFilePath);
            const res = await apiClient.inlineEdit({
              workspacePath,
              relativeFilePath: activeFilePath,
              selectedCode: snippet,
              fullFileContent: activeFile?.content ?? '',
              instruction,
              providerId: selectedProviderId,
              modelId: selectedModelId
            });
            if (!res.success) {
              showToast(res.error || 'Inline edit failed');
              return null;
            }
            showToast(res.explanation);
            return { replacementCode: res.replacementCode, explanation: res.explanation };
          }}
          activeDiffView={activeDiffView}
          onCloseDiffView={() => setActiveDiffView(null)}
          pendingDiffs={pendingDiffs}
          onInspectPendingDiff={handleInspectPendingDiff}
          onAcceptDiff={handleAcceptDiff}
          onRejectDiff={handleRejectDiff}
          onAcceptAllDiffs={async () => {
            const res = await apiClient.acceptAllDiffs(workspacePath);
            setActiveDiffView(null);
            await refreshWorkspaceState(workspacePath);
            showToast(`Accepted ${res.count} file diff(s)`);
          }}
          onRejectAllDiffs={async () => {
            const res = await apiClient.rejectAllDiffs(workspacePath);
            setActiveDiffView(null);
            await refreshWorkspaceState(workspacePath);
            showToast(`Reverted ${res.count} file diff(s)`);
          }}
          showBottomDock={showBottomDock}
          bottomDockHeight={bottomDockHeight}
          isBottomDockMaximized={bottomDockHeight >= Math.max(420, window.innerHeight * 0.55)}
          isResizingBottomDock={activeDragTarget === 'dock'}
          onStartResizeBottomDock={(e) => startResize('dock', e)}
          onResetBottomDockHeight={() => setBottomDockHeight(230)}
          onToggleMaximizeBottomDock={() => {
            const maxTarget = Math.max(440, Math.floor(window.innerHeight * 0.62));
            if (bottomDockHeight >= maxTarget - 30) {
              setBottomDockHeight(prevDockHeightRef.current || 230);
            } else {
              prevDockHeightRef.current = bottomDockHeight;
              setBottomDockHeight(maxTarget);
            }
          }}
          onToggleBottomDock={() => setShowBottomDock((v) => !v)}
          terminalHistory={terminalHistory}
          onRunTerminalCommand={async (cmd) => {
            if (!workspacePath) {
              showToast('Open a workspace folder first');
              return;
            }
            setTerminalHistory((prev) => `${prev}\nPS ${workspacePath}> ${cmd}\n`);
            try {
              const res = await apiClient.runTerminal(workspacePath, cmd);
              const out = [res.stdOut, res.stdErr].filter(Boolean).join('\n');
              setTerminalHistory(
                (prev) => `${prev}${out}\n[Exit ${res.exitCode} · ${res.durationMs}ms]\n`
              );
              await refreshWorkspaceState(workspacePath);
            } catch (err: unknown) {
              setTerminalHistory(
                (prev) => `${prev}Error: ${err instanceof Error ? err.message : String(err)}\n`
              );
            }
          }}
          onAddToChat={(snippet) => {
            setShowChatPane(true);
            setExternalPromptInsert(snippet);
          }}
          jumpToLine={jumpToLine}
          onGoToLocation={handleSelectFile}
          onSearchSymbol={(sym) => (workspacePath ? apiClient.searchCode(workspacePath, sym) : Promise.resolve([]))}
          auditLogs={auditLogs}
        />

        {/* Right AI Agent Chat Panel + Vertical Drag Resizer (or Collapsed Strip) */}
        {showChatPane ? (
          <>
            <div
              className={`pane-resizer-x ${activeDragTarget === 'chat' ? 'dragging' : ''}`}
              onMouseDown={(e) => startResize('chat', e)}
              onDoubleClick={() => setChatWidth(430)}
              title="Sürükleyerek Chat Paneli genişliğini ayarla (Sıfırlamak için çift tıkla)"
            />
            <AgentChatPane
              width={chatWidth}
              isExpandedWide={chatWidth >= 620}
              onToggleExpandWide={() => {
                const wideTarget = Math.min(760, Math.max(580, Math.floor(window.innerWidth * 0.48)));
                if (chatWidth >= 600) {
                  setChatWidth(prevChatWidthRef.current || 430);
                } else {
                  prevChatWidthRef.current = chatWidth;
                  setChatWidth(wideTarget);
                }
              }}
              onCollapse={() => setShowChatPane(false)}
              workspacePath={workspacePath}
              sessions={sessions}
            activeSession={activeSession}
            onSelectSession={async (id) => {
              const full = await apiClient.getChatSession(id);
              setActiveSession(full);
              setSelectedModeId(full.activeModeId || 'agent');
            }}
            onNewSession={() => setActiveSession(null)}
            onDeleteSession={async (id) => {
              await apiClient.deleteChatSession(id);
              const list = await apiClient.getChatSessions(workspacePath);
              setSessions(list);
              if (activeSession?.id === id) {
                setActiveSession(list.length > 0 ? await apiClient.getChatSession(list[0].id) : null);
              }
            }}
            onDeleteAllSessions={async () => {
              await Promise.all(sessions.map((s) => apiClient.deleteChatSession(s.id)));
              setSessions([]);
              setActiveSession(null);
              showToast('Tüm sohbet geçmişi silindi');
            }}
            modes={modes}
            selectedModeId={selectedModeId}
            onSelectMode={setSelectedModeId}
            providers={providers}
            selectedProviderId={selectedProviderId}
            selectedModelId={selectedModelId}
            onSelectProviderAndModel={(pid, mid) => {
              setSelectedProviderId(pid);
              setSelectedModelId(mid);
              try {
                localStorage.setItem('escode.lastModel.v1', JSON.stringify({ providerId: pid, modelId: mid }));
              } catch {}
              if (settings) {
                const updatedSettings = { ...settings, defaultProviderId: pid, defaultModelId: mid };
                setSettings(updatedSettings);
                apiClient.saveSettings(updatedSettings).catch(() => {});
              }
            }}
            onOpenModelStudio={() => setSettingsModalCat('models')}
            activeFilePath={activeFilePath}
            selectedCode={selectedCode}
            skills={skills}
            pendingDiffs={pendingDiffs}
            isStreaming={isStreaming}
            streamingReasoning={streamingReasoning}
            streamingText={streamingText}
            streamingTools={streamingTools}
            streamingDiffs={streamingDiffs}
            queuedPrompts={queuedPrompts}
            onSendMessage={handleSendMessage}
            onStopStream={() => abortRef.current?.abort()}
            pendingTerminalApprovals={pendingTerminalApprovals}
            onResolveTerminalApproval={async (approvalId, decision) => {
              try {
                await apiClient.resolveTerminalApproval(approvalId, decision);
                setPendingTerminalApprovals((prev) => prev.filter((a) => a.approvalId !== approvalId));
                if (decision === 'allow_always') {
                  const updatedSettings = await apiClient.getSettings();
                  setSettings(updatedSettings);
                  showToast('Terminal onay politikası "Her Zaman İzin Ver" olarak güncellendi.');
                }
              } catch (err: unknown) {
                showToast(err instanceof Error ? err.message : String(err));
              }
            }}
            onBuildPlan={handleBuildPlan}
            onInspectDiff={handleInspectPendingDiff}
            onOpenFileInEditor={handleSelectFile}
            onAcceptDiff={handleAcceptDiff}
            onRejectDiff={handleRejectDiff}
            onAcceptAllDiffs={async () => {
              const res = await apiClient.acceptAllDiffs(workspacePath);
              setActiveDiffView(null);
              await refreshWorkspaceState(workspacePath);
              showToast(`Accepted ${res.count} file diff(s)`);
            }}
            onRejectAllDiffs={async () => {
              const res = await apiClient.rejectAllDiffs(workspacePath);
              setActiveDiffView(null);
              await refreshWorkspaceState(workspacePath);
              showToast(`Reverted ${res.count} file diff(s)`);
            }}
            onApplyCodeBlockToEditor={(code) => {
              if (!activeFilePath) {
                showToast('Open a file in the editor first to apply snippet');
                return;
              }
              setOpenFiles((prev) =>
                prev.map((f) => (f.relativePath === activeFilePath ? { ...f, content: code } : f))
              );
              showToast(`Applied snippet to ${activeFilePath}`);
            }}
            externalPromptInsert={externalPromptInsert}
            onClearExternalPromptInsert={() => setExternalPromptInsert('')}
          />
          </>
        ) : (
          <div className="collapsed-chat-strip">
            <button
              className="icon-btn"
              title="AI Agent Chat Panelini Genişlet"
              onClick={() => setShowChatPane(true)}
            >
              <PanelRightOpen size={16} color="var(--accent)" />
            </button>
          </div>
        )}
      </div>

      {/* Bottom Status Bar */}
      {(settings?.showStatusBar ?? true) && (
        <footer className="statusbar">
          <div className="status-group">
            <span className="status-item">
              <GitBranch size={12} color="var(--accent)" />
              {gitStatus?.isGitRepo ? gitStatus.currentBranch : 'no-git'}
              {(gitStatus?.changes.length ?? 0) > 0 ? ` (${gitStatus!.changes.length} changed)` : ''}
            </span>
            <span className="status-item">
              <FileDiff size={12} />
              Pending Review: {pendingDiffs.length}
            </span>
          </div>

          <div className="status-group">
            <span className="status-item" style={{ cursor: 'pointer' }} onClick={() => setSettingsModalCat('modes')}>
              <Bot size={12} color="var(--accent)" />
              Mode: <strong>{selectedModeId.toUpperCase()}</strong>
            </span>
            <span className="status-item" style={{ cursor: 'pointer' }} onClick={() => setSettingsModalCat('models')}>
              <Cpu size={12} color="var(--purple)" />
              Model: <strong>{selectedModelId}</strong>
            </span>
            <span className="status-item">Tokens: {sessionTokenTotal}</span>
          </div>
        </footer>
      )}

      {/* Settings & Model Studio Modal */}
      {settingsModalCat && settings && (
        <SettingsModal
          initialCategory={settingsModalCat}
          settings={settings}
          providers={providers}
          modes={modes}
          onClose={() => setSettingsModalCat(null)}
          onSaveSettings={async (next) => {
            const saved = await apiClient.saveSettings(next);
            setSettings(saved);
          }}
          onSaveProvider={async (prov, rawKey) => {
            await apiClient.saveProvider(prov, rawKey);
            setProviders(await apiClient.getProviders());
          }}
          onDeleteProvider={async (id) => {
            await apiClient.deleteProvider(id);
            setProviders(await apiClient.getProviders());
          }}
          onDiscoverModels={async (id) => {
            const updated = await apiClient.discoverModels(id);
            setProviders(await apiClient.getProviders());
            return updated;
          }}
          onTestProvider={(id, mid) => apiClient.testProvider(id, mid)}
          onSaveCustomMode={async (m) => {
            await apiClient.saveMode(m);
            setModes(await apiClient.getModes());
          }}
          onDeleteCustomMode={async (id) => {
            await apiClient.deleteMode(id);
            setModes(await apiClient.getModes());
          }}
        />
      )}

      {/* Built-in Folder Browser Modal (fallback when outside Electron dialog) */}
      {showFolderBrowser && (
        <FolderBrowserModal
          initialPath={workspacePath}
          onSelectFolder={switchWorkspace}
          onClose={() => setShowFolderBrowser(false)}
          browseApi={(p) => apiClient.browseFolders(p)}
        />
      )}

      {/* VS Code Ctrl+P Quick Open File Palette */}
      {showQuickOpen && (
        <div className="quick-open-overlay" onClick={() => setShowQuickOpen(false)}>
          <div className="quick-open-box" onClick={(e) => e.stopPropagation()}>
            <input
              className="quick-open-input"
              autoFocus
              placeholder="Dosya adına göre hızlı aç (Ctrl+P)..."
              value={quickOpenQuery}
              onChange={(e) => setQuickOpenQuery(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === 'Enter' && quickOpenMatches.length > 0) {
                  e.preventDefault();
                  const target = quickOpenMatches[0];
                  setShowQuickOpen(false);
                  void handleSelectFile(target);
                } else if (e.key === 'Escape') {
                  setShowQuickOpen(false);
                }
              }}
            />
            <div className="quick-open-list">
              {quickOpenMatches.length === 0 ? (
                <div style={{ padding: 12, color: 'var(--text-muted)', textAlign: 'center', fontSize: 12 }}>
                  Eşleşen dosya bulunamadı.
                </div>
              ) : (
                quickOpenMatches.map((rel, i) => (
                  <div
                    key={rel}
                    className={`quick-open-item ${i === 0 ? 'active' : ''}`}
                    onClick={() => {
                      setShowQuickOpen(false);
                      void handleSelectFile(rel);
                    }}
                  >
                    <span style={{ fontWeight: 500 }}>{rel.split('/').pop()}</span>
                    <span style={{ fontSize: 11, color: '#8e8e93', overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
                      {rel}
                    </span>
                  </div>
                ))
              )}
            </div>
          </div>
        </div>
      )}
    </div>
  );
};
