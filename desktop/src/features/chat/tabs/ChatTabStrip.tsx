import React, { useRef } from 'react';
import { Plus, X } from 'lucide-react';
import { useChatStore } from '../store';

interface TabSummary {
  id: string;
  title: string;
  state: 'streaming' | 'waiting' | 'idle';
}

const CLOSE_RUNNING_CONFIRM = 'Bu sekmede bir tur sürüyor. Sekmeyi kapatırsanız tur durdurulur. Devam edilsin mi?';

/** Chat tabs (issue #60): one per open chat; a running turn keeps streaming while another tab is shown. */
export const ChatTabStrip: React.FC = () => {
  const tabOrder = useChatStore((s) => s.tabOrder);
  const activeTabId = useChatStore((s) => s.activeTabId);
  const snapshots = useChatStore((s) => s.tabSnapshots);
  const activeTitle = useChatStore((s) => s.activeSession?.title);
  const activeStreaming = useChatStore((s) => s.isStreaming);
  const activeWaiting = useChatStore((s) => !!s.waitingTurn);
  const refs = useRef(new Map<string, HTMLDivElement>());
  const chat = useChatStore.getState();

  const tabs: TabSummary[] = tabOrder.map((id) => {
    const tab = id === activeTabId ? null : snapshots[id];
    const title = (id === activeTabId ? activeTitle : tab?.activeSession?.title) || 'Yeni Sohbet';
    const streaming = id === activeTabId ? activeStreaming : !!tab?.isStreaming;
    const waiting = id === activeTabId ? activeWaiting : !!tab?.waitingTurn;
    return { id, title, state: streaming ? 'streaming' : waiting ? 'waiting' : 'idle' };
  });

  const close = (tab: TabSummary) => {
    if (tab.state === 'streaming' && !window.confirm(CLOSE_RUNNING_CONFIRM)) return;
    chat.closeTab(tab.id);
  };

  const focusTab = (id: string) => {
    chat.activateTab(id);
    refs.current.get(id)?.focus();
  };

  const onKeyDown = (e: React.KeyboardEvent, tab: TabSummary, index: number) => {
    if (e.key === 'ArrowRight' || e.key === 'ArrowLeft') {
      e.preventDefault();
      const step = e.key === 'ArrowRight' ? 1 : -1;
      focusTab(tabOrder[(index + step + tabOrder.length) % tabOrder.length]);
    } else if (e.key === 'Home' || e.key === 'End') {
      e.preventDefault();
      focusTab(tabOrder[e.key === 'Home' ? 0 : tabOrder.length - 1]);
    } else if (e.key === 'Delete') {
      e.preventDefault();
      close(tab);
    }
  };

  return (
    <div className="chat-tab-strip">
      <div role="tablist" aria-label="Açık sohbetler" style={{ display: 'flex', gap: 2, minWidth: 0 }}>
        {tabs.map((tab, index) => {
          const selected = tab.id === activeTabId;
          const status =
            tab.state === 'streaming' ? ' (yanıt yazılıyor)' : tab.state === 'waiting' ? ' (sırada bekliyor)' : '';
          return (
            <div
              key={tab.id}
              ref={(el) => {
                if (el) refs.current.set(tab.id, el);
                else refs.current.delete(tab.id);
              }}
              role="tab"
              id={`chat-tab-${tab.id}`}
              aria-selected={selected}
              aria-label={`${tab.title}${status}`}
              tabIndex={selected ? 0 : -1}
              className="chat-tab"
              title={`${tab.title}${status}`}
              onClick={() => chat.activateTab(tab.id)}
              onKeyDown={(e) => onKeyDown(e, tab, index)}
              onAuxClick={(e) => {
                if (e.button === 1) close(tab);
              }}
            >
              {tab.state !== 'idle' && <span className="chat-tab-status" data-state={tab.state} aria-hidden="true" />}
              <span className="chat-tab-label">{tab.title}</span>
              <button
                className="chat-tab-close"
                tabIndex={-1}
                aria-label={`Sekmeyi kapat: ${tab.title}`}
                title="Sekmeyi kapat"
                onClick={(e) => {
                  e.stopPropagation();
                  close(tab);
                }}
              >
                <X size={11} />
              </button>
            </div>
          );
        })}
      </div>
      <button
        className="icon-btn chat-tab-new"
        aria-label="Yeni sohbet sekmesi"
        title="Yeni sohbet sekmesi"
        onClick={() => chat.openTab()}
      >
        <Plus size={13} />
      </button>
    </div>
  );
};
