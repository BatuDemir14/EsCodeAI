import React, { useState } from 'react';
import { ExternalLink, GitBranch, Pencil, Pin, PinOff, Trash2 } from 'lucide-react';
import { pressable } from '../../../shared/helpers/a11y';
import { formatRelativeTime } from '../../../shared/helpers/time';
import type { ChatSession } from '../../../types/api';
import { useChatStore } from '../store';
import { tabWithSession } from '../tabs/tabAccess';
import { RenameInput } from './RenameInput';

interface HistoryItemProps {
  session: ChatSession;
  isCurrent: boolean;
  onOpened: () => void;
}

/** One row of the history: open (here or in a new tab), rename, pin and delete. */
export const HistoryItem: React.FC<HistoryItemProps> = ({ session, isCurrent, onOpened }) => {
  const [renaming, setRenaming] = useState(false);
  const chat = useChatStore.getState();
  const open = () => {
    void chat.selectSession(session.id);
    onOpened();
  };
  const openInNewTab = () => {
    // A chat that is already open in a tab is shown there instead of a second time.
    if (!tabWithSession(useChatStore.getState(), session.id)) chat.openTab();
    void chat.selectSession(session.id);
    onOpened();
  };
  const stop = (action: () => void) => (e: React.MouseEvent) => {
    e.stopPropagation();
    action();
  };

  return (
    <li className={`chat-history-item ${isCurrent ? 'active' : ''}`} data-testid={`history-item-${session.id}`}>
      <div
        style={{ overflow: 'hidden', flex: 1 }}
        {...(renaming ? {} : pressable(open))}
        aria-label={renaming ? undefined : `Sohbeti aç: ${session.title}`}
        aria-current={isCurrent ? 'true' : undefined}
      >
        {renaming ? (
          <RenameInput
            initial={session.title}
            onSave={async (title) => {
              const ok = await chat.renameSession(session.id, title);
              if (ok) setRenaming(false);
              return ok;
            }}
            onCancel={() => setRenaming(false)}
          />
        ) : (
          <div className="chat-history-title">
            {session.isPinned && <Pin size={11} aria-hidden="true" className="chat-history-pin-mark" />}
            {session.forkedFromSessionId && <GitBranch size={11} aria-label="Dal" />}
            <span>{session.title}</span>
          </div>
        )}
        <div style={{ fontSize: 11, color: '#71717a', marginTop: 2 }}>
          {session.activeModeId.toUpperCase()} · {formatRelativeTime(session.updatedAtUtc)}
        </div>
      </div>

      <div className="chat-history-actions">
        <button className="icon-btn" title="Yeni sekmede aç" aria-label="Yeni sekmede aç" onClick={stop(openInNewTab)}>
          <ExternalLink size={12} />
        </button>
        <button
          className="icon-btn"
          title="Yeniden adlandır"
          aria-label="Yeniden adlandır"
          onClick={stop(() => setRenaming(true))}
        >
          <Pencil size={12} />
        </button>
        <button
          className="icon-btn"
          title={session.isPinned ? 'Sabitlemeyi kaldır' : 'Sabitle'}
          aria-label={session.isPinned ? 'Sabitlemeyi kaldır' : 'Sabitle'}
          aria-pressed={!!session.isPinned}
          onClick={stop(() => void chat.togglePinned(session.id))}
        >
          {session.isPinned ? <PinOff size={12} /> : <Pin size={12} />}
        </button>
        <button
          className="icon-btn"
          style={{ color: '#a1a1aa' }}
          title="Sohbeti Sil"
          aria-label="Sohbeti Sil"
          onClick={stop(() => void chat.deleteSession(session.id))}
        >
          <Trash2 size={13} />
        </button>
      </div>
    </li>
  );
};
