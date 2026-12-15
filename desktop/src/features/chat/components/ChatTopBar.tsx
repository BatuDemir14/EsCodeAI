import React from 'react';
import { MoreVertical, PanelLeft, PanelRightClose, Plus, Search } from 'lucide-react';
import { useLayoutStore } from '../../../app/layoutStore';
import { useChatStore } from '../store';
import { ContextUsageMeter } from './ContextUsageMeter';
import { ProjectRulesBadge } from './ProjectRulesBadge';
import { SessionUsageBadge } from './SessionUsageBadge';
import { ExportSessionButton } from '../traces/ExportSessionButton';
import { EditableSessionTitle } from '../history/EditableSessionTitle';
import { SHORTCUT_ARIA, SHORTCUT_LABELS } from '../shortcuts/chatShortcuts';
import { detectPlatform } from '../../../shared/helpers/platform';

interface ChatTopBarProps {
  searchInputRef: React.RefObject<HTMLInputElement | null>;
}

/** Chat header: history toggle, search, session title, loaded rule files, context usage, session cost and pane controls. */
export const ChatTopBar: React.FC<ChatTopBarProps> = ({ searchInputRef }) => {
  const sessions = useChatStore((s) => s.sessions);
  const showHistoryDrawer = useChatStore((s) => s.showHistory);
  const setShowHistoryDrawer = useChatStore((s) => s.setShowHistory);
  const platform = detectPlatform();
  const labels = SHORTCUT_LABELS[platform];
  const aria = SHORTCUT_ARIA[platform];
  const activeSession = useChatStore((s) => s.activeSession);
  const isExpandedWide = useLayoutStore((s) => s.chatWidth >= 620);
  const chat = useChatStore.getState();
  const layout = useLayoutStore.getState();
  const collapse = () => layout.setShowChatPane(false);

  return (
    <div className="chat-topbar-clean">
      <div style={{ display: 'flex', alignItems: 'center', gap: 6, overflow: 'hidden', flex: 1 }}>
        <button
          className="icon-btn"
          style={{ color: showHistoryDrawer ? '#f4f4f5' : '#8b8d97' }}
          title={`Sohbet Geçmişi (${sessions.length}) · ${labels.history}`}
          aria-label={`Sohbet Geçmişi (${sessions.length})`}
          aria-expanded={showHistoryDrawer}
          aria-keyshortcuts={aria.history}
          onClick={() => setShowHistoryDrawer((v) => !v)}
        >
          <PanelLeft size={15} />
        </button>
        <button
          className="icon-btn"
          style={{ color: '#8b8d97' }}
          title="Sohbet geçmişinde ara"
          aria-label="Sohbet geçmişinde ara"
          onClick={() => {
            setShowHistoryDrawer(true);
            setTimeout(() => searchInputRef.current?.focus(), 50);
          }}
        >
          <Search size={14} />
        </button>
        <EditableSessionTitle />
      </div>

      <div style={{ display: 'flex', alignItems: 'center', gap: 3, flexShrink: 0 }}>
        <ProjectRulesBadge />
        <ContextUsageMeter />
        <SessionUsageBadge />
        <ExportSessionButton sessionId={activeSession?.id} />
        <button
          className="icon-btn"
          title={isExpandedWide ? 'Normal Genişlik' : 'Chat Panelini Genişlet'}
          aria-label={isExpandedWide ? 'Normal Genişlik' : 'Chat Panelini Genişlet'}
          onClick={layout.toggleChatWide}
        >
          <MoreVertical size={14} />
        </button>
        <button
          className="icon-btn"
          title={`Yeni Sohbet · ${labels.newChat}`}
          aria-label="Yeni Sohbet"
          aria-keyshortcuts={aria.newChat}
          onClick={() => {
            setShowHistoryDrawer(false);
            chat.newChatTab();
          }}
        >
          <Plus size={16} />
        </button>
        <button
          className="icon-btn"
          title="Chat Panelini Kapat / Gizle"
          aria-label="Chat Panelini Kapat / Gizle"
          onClick={collapse}
        >
          <PanelRightClose size={15} />
        </button>
      </div>
    </div>
  );
};
