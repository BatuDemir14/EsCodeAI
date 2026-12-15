import { useLayoutStore } from '../app/layoutStore';
import { useAgentsStore } from '../features/agents/store';
import { useCheckpointStore } from '../features/chat/checkpointStore';
import { useChatStore } from '../features/chat/store';
import { resetWorkspaceGate } from '../features/chat/tabs/workspaceGate';
import { useCodeGraphAskStore } from '../features/codeGraph/ask/store';
import { useCodeGraphStore } from '../features/codeGraph/store';
import { stopCodeIndexPolling, useCodeIndexStore } from '../features/codeIndex/store';
import { useDiagnosticsStore } from '../features/diagnostics/store';
import { useInlineCompletionStore } from '../features/editor/inlineCompletion/store';
import { useMarkdownViewStore } from '../features/editor/markdownView';
import { useEditorStore } from '../features/editor/store';
import { useWorkspaceStore } from '../features/explorer/store';
import { useBranchSwitchStore } from '../features/git/branchSwitch';
import { useGitBulkStore } from '../features/git/bulkStore';
import { useGitErrorStore } from '../features/git/errorStore';
import { useGitStore } from '../features/git/store';
import { useSettingsStore } from '../features/settings/store';
import { useAgentTerminalStore } from '../features/terminal/agentTerminalStore';
import { usePtyTabsStore } from '../features/terminal/ptyStore';
import { useTerminalStore } from '../features/terminal/store';
import { resetDraftState } from '../shared/hooks/useDraftState';
import { useToastStore } from '../shared/stores/toastStore';

const stores = [
  useLayoutStore,
  useAgentsStore,
  useChatStore,
  useCheckpointStore,
  useCodeIndexStore,
  useCodeGraphStore,
  useCodeGraphAskStore,
  useDiagnosticsStore,
  useEditorStore,
  useMarkdownViewStore,
  useInlineCompletionStore,
  useWorkspaceStore,
  useGitStore,
  useBranchSwitchStore,
  useGitBulkStore,
  useGitErrorStore,
  useSettingsStore,
  useTerminalStore,
  usePtyTabsStore,
  useAgentTerminalStore,
  useToastStore
];

/** Restores every Zustand store to its initial state so tests stay independent. */
export function resetStores(): void {
  for (const store of stores) {
    (store as { setState: (state: unknown, replace: true) => void }).setState(store.getInitialState(), true);
  }
  resetDraftState();
  stopCodeIndexPolling();
  resetWorkspaceGate();
}
