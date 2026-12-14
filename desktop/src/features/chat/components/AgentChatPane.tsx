import React, { useEffect, useRef, useState } from 'react';
import { useLayoutStore } from '../../../app/layoutStore';
import { useAgentsStore } from '../../agents/store';
import { useEditorStore } from '../../editor/store';
import { useSettingsStore } from '../../settings/store';
import { mergePromptInsert } from '../composerText';
import { useChatStore } from '../store';
import { thinkingModelKey } from '../thinking';
import { ChangesDockTray } from './ChangesDockTray';
import { ChatComposer } from './ChatComposer';
import { ChatHistoryDrawer } from './ChatHistoryDrawer';
import { ChatTopBar } from './ChatTopBar';
import { MessageList } from './MessageList';

/** Right-hand agent chat pane: header, history, message stream, pending changes and the composer. */
export const AgentChatPane: React.FC = () => {
  const width = useLayoutStore((s) => s.chatWidth);
  const externalPromptInsert = useChatStore((s) => s.externalPromptInsert);
  const isStreaming = useChatStore((s) => s.isStreaming);
  const selectedModeId = useChatStore((s) => s.selectedModeId);
  const providers = useSettingsStore((s) => s.providers);
  const modes = useSettingsStore((s) => s.modes);
  const selectedProviderId = useSettingsStore((s) => s.selectedProviderId);
  const selectedModelId = useSettingsStore((s) => s.selectedModelId);
  const thinkingLevel = useChatStore((s) => s.thinkingLevel);
  const thinkingUnsupported = useChatStore((s) =>
    s.thinkingUnsupportedModels.includes(thinkingModelKey(selectedProviderId, selectedModelId))
  );
  const activeFilePath = useEditorStore((s) => s.activeFilePath);
  const skills = useAgentsStore((s) => s.skills);

  const [prompt, setPrompt] = useState('');
  const [showHistoryDrawer, setShowHistoryDrawer] = useState(false);
  const [showPlusMenu, setShowPlusMenu] = useState(false);
  const searchInputRef = useRef<HTMLInputElement>(null);

  useEffect(() => {
    if (!externalPromptInsert) return;
    setPrompt((prev) => mergePromptInsert(prev, externalPromptInsert));
    useChatStore.getState().clearExternalPromptInsert();
  }, [externalPromptInsert]);

  return (
    <div className="chat-pane" style={{ width }}>
      <ChatTopBar
        showHistoryDrawer={showHistoryDrawer}
        setShowHistoryDrawer={setShowHistoryDrawer}
        searchInputRef={searchInputRef}
      />

      {showHistoryDrawer && (
        <ChatHistoryDrawer onClose={() => setShowHistoryDrawer(false)} searchInputRef={searchInputRef} />
      )}

      <MessageList setPrompt={setPrompt} onBackgroundClick={() => showPlusMenu && setShowPlusMenu(false)} />

      <ChangesDockTray />

      <ChatComposer
        prompt={prompt}
        onPromptChange={setPrompt}
        showMenu={showPlusMenu}
        onShowMenuChange={setShowPlusMenu}
        activeFilePath={activeFilePath}
        skills={skills}
        onSend={(text, attachedFiles) => useChatStore.getState().sendMessage(text, attachedFiles)}
        providers={providers}
        selectedProviderId={selectedProviderId}
        selectedModelId={selectedModelId}
        onSelectModel={(pid, mid) => useSettingsStore.getState().selectProviderAndModel(pid, mid)}
        modes={modes}
        selectedModeId={selectedModeId}
        onSelectMode={(modeId) => useChatStore.getState().setSelectedModeId(modeId)}
        thinkingLevel={thinkingLevel}
        onSelectThinking={(level) => useChatStore.getState().setThinkingLevel(level)}
        thinkingUnsupported={thinkingUnsupported}
        onOpenModelStudio={() => useLayoutStore.getState().openSettings('models')}
        isStreaming={isStreaming}
        onStop={() => useChatStore.getState().stopStream()}
      />
    </div>
  );
};
