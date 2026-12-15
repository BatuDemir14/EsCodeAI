import React, { useMemo } from 'react';
import { Search, X } from 'lucide-react';
import { useDraftState } from '../../../shared/hooks/useDraftState';
import type { ChatSession } from '../../../types/api';
import { groupSessions } from '../history/historyGroups';
import { HistoryItem } from '../history/HistoryItem';
import { useChatStore } from '../store';

/** Filters sessions by title, mode id or model id (case-insensitive). */
export function filterSessions(sessions: ChatSession[], query: string): ChatSession[] {
  const q = query.trim().toLowerCase();
  if (!q) return sessions;
  return sessions.filter(
    (s) =>
      s.title.toLowerCase().includes(q) ||
      s.activeModeId.toLowerCase().includes(q) ||
      (s.modelId || '').toLowerCase().includes(q)
  );
}

interface ChatHistoryDrawerProps {
  onClose: () => void;
  searchInputRef: React.RefObject<HTMLInputElement | null>;
}

/** Expandable chat history: search, pinned and date groups, resume, rename, pin and delete sessions. */
export const ChatHistoryDrawer: React.FC<ChatHistoryDrawerProps> = ({ onClose, searchInputRef }) => {
  const sessions = useChatStore((s) => s.sessions);
  const activeSession = useChatStore((s) => s.activeSession);
  const chat = useChatStore.getState();
  const [historySearch, setHistorySearch] = useDraftState('chat.historySearch', '');
  const groups = useMemo(() => groupSessions(filterSessions(sessions, historySearch)), [sessions, historySearch]);

  return (
    <div className="chat-history-drawer" role="region" aria-label="Sohbet geçmişi">
      <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between' }}>
        <span style={{ fontSize: 12, fontWeight: 600, color: '#e4e4e7' }}>Geçmiş Sohbetler ({sessions.length})</span>
        <div style={{ display: 'flex', gap: 6 }}>
          {sessions.length > 0 && (
            <button
              className="reject-all-link"
              style={{ fontSize: 11, padding: '2px 6px' }}
              onClick={async () => {
                if (window.confirm('Tüm sohbet geçmişini silmek istediğinize emin misiniz?')) {
                  await chat.deleteAllSessions();
                }
              }}
            >
              Tümünü Sil
            </button>
          )}
          <button className="icon-btn" aria-label="Sohbet geçmişini kapat" onClick={onClose}>
            <X size={13} />
          </button>
        </div>
      </div>

      <div className="chat-history-search">
        <Search size={12} color="#71717a" aria-hidden="true" />
        <input
          ref={searchInputRef}
          aria-label="Eski sohbetlerde ara"
          placeholder="Eski sohbetlerde ara..."
          value={historySearch}
          onChange={(e) => setHistorySearch(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Escape') onClose();
          }}
        />
      </div>

      <div className="chat-history-list">
        {groups.length === 0 ? (
          <div style={{ fontSize: 12, color: '#71717a', padding: '10px 4px', textAlign: 'center' }}>
            Kayıtlı sohbet bulunamadı.
          </div>
        ) : (
          groups.map((group) => (
            <section key={group.id} aria-labelledby={`history-group-${group.id}`} className="chat-history-group">
              <h3 id={`history-group-${group.id}`} className="chat-history-group-title">
                {group.label}
              </h3>
              <ul className="chat-history-group-list">
                {group.sessions.map((s) => (
                  <HistoryItem key={s.id} session={s} isCurrent={s.id === activeSession?.id} onOpened={onClose} />
                ))}
              </ul>
            </section>
          ))
        )}
      </div>
    </div>
  );
};
