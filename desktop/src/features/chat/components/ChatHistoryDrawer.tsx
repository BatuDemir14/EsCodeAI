import React, { useMemo } from 'react';
import { Search, Trash2, X } from 'lucide-react';
import { useDraftState } from '../../../shared/hooks/useDraftState';
import { formatRelativeTime } from '../../../shared/helpers/time';
import type { ChatSession } from '../../../types/api';
import { useChatStore } from '../store';
import { pressable } from '../../../shared/helpers/a11y';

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

/** Expandable chat history: search, resume a session, delete one or all. */
export const ChatHistoryDrawer: React.FC<ChatHistoryDrawerProps> = ({ onClose, searchInputRef }) => {
  const sessions = useChatStore((s) => s.sessions);
  const activeSession = useChatStore((s) => s.activeSession);
  const chat = useChatStore.getState();
  const [historySearch, setHistorySearch] = useDraftState('chat.historySearch', '');
  const filteredSessions = useMemo(() => filterSessions(sessions, historySearch), [sessions, historySearch]);
  const setShowHistoryDrawer = (_open: false) => onClose();

  return (
    <div className="chat-history-drawer">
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
          <button className="icon-btn" aria-label="Sohbet geçmişini kapat" onClick={() => setShowHistoryDrawer(false)}>
            <X size={13} />
          </button>
        </div>
      </div>

      <div
        style={{
          display: 'flex',
          alignItems: 'center',
          gap: 6,
          background: '#111215',
          border: '1px solid rgba(255,255,255,0.09)',
          borderRadius: 7,
          padding: '5px 8px'
        }}
      >
        <Search size={12} color="#71717a" />
        <input
          ref={searchInputRef}
          style={{
            flex: 1,
            background: 'transparent',
            border: 'none',
            outline: 'none',
            fontSize: 12,
            color: '#f4f4f5'
          }}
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
            const isCurrent = s.id === activeSession?.id;
            return (
              <div
                key={s.id}
                className={`chat-history-item ${isCurrent ? 'active' : ''}`}
                {...pressable(() => {
                  void chat.selectSession(s.id);
                  setShowHistoryDrawer(false);
                })}
              >
                <div style={{ overflow: 'hidden', flex: 1 }}>
                  <div
                    style={{
                      fontWeight: 500,
                      fontSize: 12.5,
                      color: '#f4f4f5',
                      overflow: 'hidden',
                      textOverflow: 'ellipsis',
                      whiteSpace: 'nowrap'
                    }}
                  >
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
                  aria-label="Sohbeti Sil"
                  onClick={(e) => {
                    e.stopPropagation();
                    void chat.deleteSession(s.id);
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
  );
};
