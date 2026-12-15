import { create } from 'zustand';
import { useLayoutStore } from '../../app/layoutStore';
import { apiClient } from '../../services/apiClient';
import { errorMessage, isAbortError } from '../../shared/helpers/errors';
import { showToast } from '../../shared/stores/toastStore';
import type { AgentStreamEvent, ChatSession } from '../../types/api';
import { useAgentsStore } from '../agents/store';
import { useEditorStore } from '../editor/store';
import { useWorkspaceStore } from '../explorer/store';
import { useSettingsStore } from '../settings/store';
import { useAgentTerminalStore } from '../terminal/agentTerminalStore';
import { applyCompaction } from './compaction';
import { createStreamTextBatcher } from './streamBatcher';
import {
  beginStream,
  initialStreamState,
  reduceStreamEvent,
  resolveActiveSession,
  toErrorInfo,
  type ChatStreamState
} from './streamReducer';
import { effectiveThinkingLevel, readThinkingLevel, thinkingModelKey, writeThinkingLevel } from './thinking';
import { defaultPermissionMode, normalizePermissionMode } from './permissionModes';
import type { PermissionMode } from '../../types/permissions';
import type { TerminalApprovalDecision, ThinkingLevel } from './types';

const PLAN_PATH_PATTERN = /^plans\/.+\.md$/i;

/** Controller of the turn that is currently streaming (not serialisable, so kept outside the store). */
let activeAbortController: AbortController | null = null;

type TurnArgs = [
  userPrompt: string,
  attachedFiles: string[],
  overrideModeId?: string,
  planToExecute?: string,
  approvedPlanPath?: string
];

export interface ChatState extends ChatStreamState {
  sessions: ChatSession[];
  activeSession: ChatSession | null;
  selectedModeId: string;
  /** Permission mode of the open session, or of the next new one (issue #55). */
  permissionMode: PermissionMode;
  isStreaming: boolean;
  queuedPrompts: string[];
  externalPromptInsert: string;
  /** Arguments of the most recent turn, so a failed turn can be sent again unchanged. */
  lastTurn: TurnArgs | null;
  /** Thinking / reasoning level sent with every turn (remembered across restarts). */
  thinkingLevel: ThinkingLevel;
  /** `provider::model` keys the backend reported as rejecting the thinking parameter (until restart). */
  thinkingUnsupportedModels: string[];

  setThinkingLevel: (level: ThinkingLevel) => void;
  setSelectedModeId: (modeId: string) => void;
  /** Changes the permission mode; an open session stores it right away. */
  setPermissionMode: (mode: PermissionMode) => void;
  /** Reveals the chat pane and hands a snippet / @reference / slash command to the composer. */
  insertIntoPrompt: (text: string) => void;
  clearExternalPromptInsert: () => void;
  selectSession: (id: string) => Promise<void>;
  newSession: () => void;
  deleteSession: (id: string) => Promise<void>;
  deleteAllSessions: () => Promise<void>;
  /** Sends a prompt, or queues it when a turn is already streaming. */
  sendMessage: (
    prompt: string,
    attachedFiles: string[],
    overrideModeId?: string,
    planToExecute?: string,
    approvedPlanPath?: string
  ) => void;
  executeTurn: (
    userPrompt: string,
    attachedFiles: string[],
    overrideModeId?: string,
    planToExecute?: string,
    approvedPlanPath?: string
  ) => Promise<void>;
  /** Re-sends the user message of the turn that failed. No-op while streaming or when nothing was sent. */
  retryLastTurn: () => void;
  dismissStreamError: () => void;
  /** Starts the next queued prompt; returns false when the queue is empty or a turn is running. */
  drainQueue: () => boolean;
  stopStream: () => void;
  /** Asks the backend to summarise the oldest messages of the open session now. No-op while a turn is running. */
  compactSession: () => Promise<void>;
  resolveTerminalApproval: (approvalId: string, decision: TerminalApprovalDecision) => Promise<void>;
  buildPlan: (relativePath: string) => Promise<void>;
}

export const useChatStore = create<ChatState>((set, get) => ({
  ...initialStreamState,
  sessions: [],
  activeSession: null,
  selectedModeId: 'agent',
  permissionMode: 'ask',
  isStreaming: false,
  queuedPrompts: [],
  externalPromptInsert: '',
  lastTurn: null,
  thinkingLevel: readThinkingLevel(),
  thinkingUnsupportedModels: [],

  setThinkingLevel: (thinkingLevel) => {
    writeThinkingLevel(thinkingLevel);
    set({ thinkingLevel });
  },
  setSelectedModeId: (selectedModeId) => set({ selectedModeId }),
  setPermissionMode: (permissionMode) => {
    set({ permissionMode });
    const id = get().activeSession?.id;
    if (id) void apiClient.setSessionPermissionMode(id, permissionMode).catch(() => undefined);
  },
  insertIntoPrompt: (text) => {
    useLayoutStore.getState().setShowChatPane(true);
    set({ externalPromptInsert: text });
  },
  clearExternalPromptInsert: () => set({ externalPromptInsert: '' }),

  selectSession: async (id) => {
    const full = await apiClient.getChatSession(id);
    set({
      activeSession: full,
      selectedModeId: full.activeModeId || 'agent',
      permissionMode: normalizePermissionMode(full.permissionMode ?? defaultPermissionMode()),
      streamError: null,
      stopReason: null,
      contextUsage: null,
      liveTodos: null
    });
  },
  newSession: () =>
    set({
      activeSession: null,
      permissionMode: defaultPermissionMode(),
      streamError: null,
      stopReason: null,
      contextUsage: null,
      liveTodos: null
    }),
  deleteSession: async (id) => {
    await apiClient.deleteChatSession(id);
    const list = await useWorkspaceStore.getState().listChatSessions();
    set({ sessions: list });
    if (get().activeSession?.id === id) {
      set({ activeSession: list.length > 0 ? await apiClient.getChatSession(list[0].id) : null });
    }
  },
  deleteAllSessions: async () => {
    await Promise.all(get().sessions.map((s) => apiClient.deleteChatSession(s.id)));
    set({ sessions: [], activeSession: null });
    showToast('Tüm sohbet geçmişi silindi');
  },

  sendMessage: (prompt, attachedFiles, overrideModeId, planToExecute, approvedPlanPath) => {
    if (get().isStreaming) {
      set((s) => ({ queuedPrompts: [...s.queuedPrompts, prompt] }));
      return;
    }
    void get().executeTurn(prompt, attachedFiles, overrideModeId, planToExecute, approvedPlanPath);
  },

  retryLastTurn: () => {
    const { isStreaming, lastTurn } = get();
    if (isStreaming || !lastTurn) return;
    void get().executeTurn(...lastTurn);
  },
  dismissStreamError: () => set({ streamError: null }),

  drainQueue: () => {
    const { isStreaming, queuedPrompts } = get();
    if (isStreaming || queuedPrompts.length === 0) return false;
    const [nextPrompt, ...rest] = queuedPrompts;
    set({ queuedPrompts: rest });
    void get().executeTurn(nextPrompt, []);
    return true;
  },

  executeTurn: async (userPrompt, attachedFiles, overrideModeId, planToExecute, approvedPlanPath) => {
    const modeToUse = overrideModeId || get().selectedModeId;
    const sessionId = get().activeSession?.id || '';
    set((s) => ({
      ...beginStream(s, sessionId),
      isStreaming: true,
      lastTurn: [userPrompt, attachedFiles, overrideModeId, planToExecute, approvedPlanPath]
    }));

    const controller = new AbortController();
    activeAbortController = controller;

    const workspace = useWorkspaceStore.getState();
    const workspacePath = workspace.workspacePath;
    const { selectedProviderId, selectedModelId } = useSettingsStore.getState();
    const { activeFilePath, openFiles, selectedCode } = useEditorStore.getState();
    const activeOpenFile = activeFilePath ? openFiles.find((f) => f.relativePath === activeFilePath) : undefined;
    const modelKey = thinkingModelKey(selectedProviderId, selectedModelId);
    const thinkingLevel = effectiveThinkingLevel(get().thinkingLevel, get().thinkingUnsupportedModels, modelKey);

    const apply = (evt: AgentStreamEvent) => set((s) => reduceStreamEvent(s, evt));
    const batcher = createStreamTextBatcher(apply);

    const onEvent = (evt: AgentStreamEvent) => {
      if (evt.type === 'reasoning' || evt.type === 'delta') {
        if (evt.text) batcher.push(evt);
        return;
      }
      if (evt.type === 'tool_start' || evt.type === 'tool_result' || evt.type === 'terminal_approval') {
        batcher.flush();
      }
      if ((evt.type === 'tool_start' || evt.type === 'tool_result') && evt.tool) {
        // Mirrored into the read-only "Agent" terminal tab; the agent still runs through the backend tool.
        useAgentTerminalStore.getState().record(evt.tool);
      }
      apply(evt);

      if (evt.type === 'session' && evt.text) {
        const id = evt.text;
        set((s) => ({
          activeSession: resolveActiveSession(s.activeSession, id, {
            userPrompt,
            workspacePath,
            modeId: modeToUse,
            providerId: selectedProviderId,
            modelId: selectedModelId,
            nowIso: new Date().toISOString()
          })
        }));
      } else if (evt.type === 'diff_created' && evt.diff) {
        // Refresh workspace state without navigating the editor. The user can open a change
        // explicitly from the change list or the Review action.
        if (workspacePath) void workspace.refresh(workspacePath);
      } else if (evt.type === 'subagent' && evt.subAgent) {
        useAgentsStore.getState().upsertJob(evt.subAgent);
      } else if (evt.type === 'compaction' && evt.compaction) {
        // Older messages stay on screen (flagged); the summary appears between them and the recent ones.
        const result = evt.compaction;
        set((s) => ({
          activeSession: s.activeSession
            ? { ...s.activeSession, messages: applyCompaction(s.activeSession.messages, result) }
            : s.activeSession
        }));
      } else if (evt.type === 'compaction_failed' && evt.text) {
        showToast(evt.text);
      } else if (evt.type === 'notice' && evt.text) {
        // One-off information from the backend (e.g. the model fell back to the text tool protocol).
        showToast(evt.text);
      } else if (evt.type === 'thinking_unsupported') {
        // The model rejected the thinking parameter: the backend already answered without it. Remember the
        // model so the selector is shown disabled and later turns do not send the parameter again.
        set((s) => ({
          thinkingUnsupportedModels: s.thinkingUnsupportedModels.includes(modelKey)
            ? s.thinkingUnsupportedModels
            : [...s.thinkingUnsupportedModels, modelKey]
        }));
        if (evt.text) showToast(evt.text);
      }
      // `error` events are rendered as a card in the chat (see StreamErrorCard), never as a raw toast.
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
          // Several roots: the turn runs against the whole workspace and file paths are rootName:path addresses.
          workspaceId: workspace.roots.length > 1 ? workspace.workspaceId : null,
          activeFilePath,
          activeFileContent: activeOpenFile?.content ?? null,
          selectedCode: selectedCode || null,
          attachedFiles,
          planToExecute,
          approvedPlanPath,
          thinkingLevel,
          permissionMode: get().permissionMode
        },
        onEvent,
        controller.signal
      );
    } catch (err: unknown) {
      if (!isAbortError(err)) {
        set({
          streamError: {
            ...toErrorInfo(errorMessage(err), 'Network'),
            userMessage: 'EsCode arka ucuyla bağlantı kesildi. Tekrar deneyebilirsiniz.'
          }
        });
      }
    } finally {
      set({ isStreaming: false, pendingTerminalApprovals: [], retryStatus: null, isCompacting: false });
      activeAbortController = null;
      const resolvedSessionId = get().resolvedSessionId;
      if (resolvedSessionId) {
        try {
          const fullSession = await apiClient.getChatSession(resolvedSessionId);
          // The reloaded session contains this turn's usage, so the live copy is dropped.
          set({ activeSession: fullSession, turnUsage: null });
          set({ sessions: await workspace.listChatSessions() });
        } catch {
          // session reload is best-effort; the streamed turn stays on screen
        }
      }
      if (workspacePath) {
        await workspace.refresh(workspacePath);
      }
    }
  },

  stopStream: () => activeAbortController?.abort(),

  compactSession: async () => {
    const { activeSession, isStreaming, isCompacting } = get();
    if (!activeSession || isStreaming || isCompacting) return;
    set({ isCompacting: true });
    try {
      const result = await apiClient.compactChatSession(activeSession.id);
      if (result.status !== 'Compacted') {
        showToast(result.message || 'Sohbet özetlenemedi.');
        return;
      }
      const reloaded = await apiClient.getChatSession(activeSession.id);
      if (get().activeSession?.id !== activeSession.id) return;
      set({
        activeSession: reloaded,
        contextUsage:
          result.contextUsedTokens && result.contextLimitTokens
            ? { usedTokens: result.contextUsedTokens, limitTokens: result.contextLimitTokens }
            : null
      });
      showToast(`Önceki ${result.summary?.compactedMessageCount ?? 0} mesaj özetlendi.`);
    } catch (err: unknown) {
      showToast(errorMessage(err));
    } finally {
      set({ isCompacting: false });
    }
  },

  resolveTerminalApproval: async (approvalId, decision) => {
    const kind = get().pendingTerminalApprovals.find((a) => a.approvalId === approvalId)?.kind;
    try {
      await apiClient.resolveTerminalApproval(approvalId, decision);
      set((s) => ({
        pendingTerminalApprovals: s.pendingTerminalApprovals.filter((a) => a.approvalId !== approvalId)
      }));
      if (decision === 'allow_always') {
        await useSettingsStore.getState().reloadSettings();
        if (kind === 'web')
          showToast('Ana makine her zaman izinli web adreslerine eklendi (Ayarlar > Agents & Security).');
        else showToast('Terminal onay politikası "Her Zaman İzin Ver" olarak güncellendi.');
      }
    } catch (err: unknown) {
      showToast(errorMessage(err));
    }
  },

  buildPlan: async (relativePath) => {
    const normalizedPath = relativePath.replace(/\\/g, '/');
    if (!PLAN_PATH_PATTERN.test(normalizedPath)) {
      showToast('Yalnızca plans/ içindeki Markdown planları build edilebilir.');
      return;
    }

    const editor = useEditorStore.getState();
    const selectedPlan = editor.openFiles.find((file) => file.relativePath.replace(/\\/g, '/') === normalizedPath);
    if (selectedPlan && selectedPlan.content !== selectedPlan.savedContent) {
      await editor.saveFile(normalizedPath);
    }

    set({ selectedModeId: 'agent' });
    void get().executeTurn(
      `Planı onayladım (${normalizedPath}). Yeniden plan oluşturmadan ve tekrar onay istemeden doğrudan proje kaynak kod dosyalarını oluşturarak tüm görevleri eksiksiz tamamla.`,
      [],
      'agent',
      undefined,
      normalizedPath
    );
  }
}));
