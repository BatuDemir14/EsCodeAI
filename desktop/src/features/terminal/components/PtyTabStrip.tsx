import React, { useState } from 'react';
import { Bot, MessageSquarePlus, Plus, Terminal as TerminalIcon, X } from 'lucide-react';
import { showToast } from '../../../shared/stores/toastStore';
import { useChatStore } from '../../chat/store';
import { useWorkspaceRoots } from '../../explorer/store';
import { terminalChatSnippet } from '../pty/lastCommand';
import { terminalRuntime } from '../pty/runtime';
import { AGENT_TAB_ID, MAX_PTY_TABS, usePtyTabsStore } from '../ptyStore';
import type { PtyTab } from '../ptyStore';

const STATUS_HINT: Record<PtyTab['status'], string> = {
  starting: 'başlatılıyor',
  running: 'çalışıyor',
  exited: 'sonlandı',
  failed: 'başlatılamadı'
};

/** Tabs of the interactive terminal: switch, rename (double click or F2), close, add, and the Agent tab. */
export const PtyTabStrip: React.FC<{ onActivate: () => void }> = ({ onActivate }) => {
  const tabs = usePtyTabsStore((s) => s.tabs);
  const activeTabId = usePtyTabsStore((s) => s.activeTabId);
  const store = usePtyTabsStore.getState();
  const roots = useWorkspaceRoots();
  const multiRoot = roots.length > 1;
  const [pickedRootId, setPickedRootId] = useState('');
  const pickedRoot = roots.find((r) => r.id === pickedRootId) ?? roots[0];
  const [renaming, setRenaming] = useState<{ id: string; draft: string } | null>(null);
  const activeShell = tabs.find((t) => t.id === activeTabId);

  const activate = (id: string) => {
    store.setActiveTab(id);
    onActivate();
  };
  const addTerminal = () => {
    if (!pickedRoot) return showToast('Terminal açmak için önce bir klasör açın.');
    if (store.addTab(pickedRoot) === null) return showToast(`En fazla ${MAX_PTY_TABS} terminal açılabilir.`);
    onActivate();
  };
  const commitRename = () => {
    if (renaming) store.renameTab(renaming.id, renaming.draft);
    setRenaming(null);
  };
  const addLastOutputToChat = () => {
    const text = activeShell ? (terminalRuntime.get(activeShell.id)?.getLastCommandOutput() ?? '') : '';
    if (!text.trim()) return showToast('Sohbete eklenecek terminal çıktısı yok.');
    useChatStore.getState().insertIntoPrompt(terminalChatSnippet(text));
  };
  const addLabel = multiRoot && pickedRoot ? `Yeni Terminal Ekle (+): ${pickedRoot.name}` : 'Yeni Terminal Ekle (+)';

  return (
    <div className="pty-tab-strip">
      <div role="tablist" aria-label="Terminal sekmeleri" className="pty-tabs">
        {tabs.map((tab) => {
          const active = tab.id === activeTabId;
          return (
            <div key={tab.id} className={`pty-tab ${active ? 'active' : ''}`}>
              {renaming?.id === tab.id ? (
                <input
                  className="pty-tab-rename"
                  aria-label={`${tab.name} sekmesini yeniden adlandır`}
                  value={renaming.draft}
                  maxLength={40}
                  autoFocus
                  onFocus={(e) => e.currentTarget.select()}
                  onChange={(e) => setRenaming({ id: tab.id, draft: e.target.value })}
                  onBlur={commitRename}
                  onKeyDown={(e) => {
                    if (e.key === 'Enter') commitRename();
                    if (e.key === 'Escape') setRenaming(null);
                  }}
                />
              ) : (
                <button
                  role="tab"
                  aria-selected={active}
                  className="pty-tab-btn"
                  title={`${tab.name} · ${tab.rootName} (${STATUS_HINT[tab.status]}). Yeniden adlandırmak için çift tıklayın veya F2.`}
                  onClick={() => activate(tab.id)}
                  onDoubleClick={() => setRenaming({ id: tab.id, draft: tab.name })}
                  onKeyDown={(e) => {
                    if (e.key === 'F2') setRenaming({ id: tab.id, draft: tab.name });
                  }}
                >
                  <TerminalIcon size={10} aria-hidden="true" />
                  <span className={tab.status === 'exited' || tab.status === 'failed' ? 'pty-tab-ended' : ''}>
                    {tab.name}
                  </span>
                  {multiRoot && <span className="pty-tab-root"> · {tab.rootName}</span>}
                </button>
              )}
              <button
                className="pty-tab-close"
                title={`${tab.name} terminalini kapat`}
                aria-label={`${tab.name} terminalini kapat`}
                onClick={() => store.closeTab(tab.id)}
              >
                <X size={10} />
              </button>
            </div>
          );
        })}
        <div className={`pty-tab ${activeTabId === AGENT_TAB_ID ? 'active' : ''}`}>
          <button
            role="tab"
            aria-selected={activeTabId === AGENT_TAB_ID}
            className="pty-tab-btn"
            title="Ajanın çalıştırdığı komutların çıktısı (salt okunur)"
            onClick={() => activate(AGENT_TAB_ID)}
          >
            <Bot size={10} aria-hidden="true" />
            Agent
          </button>
        </div>
      </div>
      {multiRoot && (
        <select
          className="select-field"
          style={{ fontSize: 11, padding: '1px 4px', maxWidth: 130 }}
          title="Yeni terminalin açılacağı proje klasörü"
          aria-label="Yeni terminalin açılacağı proje klasörü"
          value={pickedRoot?.id ?? ''}
          onChange={(e) => setPickedRootId(e.target.value)}
        >
          {roots.map((r) => (
            <option key={r.id} value={r.id}>
              {r.name}
            </option>
          ))}
        </select>
      )}
      <button className="icon-btn" onClick={addTerminal} title={addLabel} aria-label={addLabel}>
        <Plus size={13} />
      </button>
      <button
        className="icon-btn"
        onClick={addLastOutputToChat}
        disabled={!activeShell}
        title="Son komutun çıktısını sohbete ekle"
        aria-label="Son komutun çıktısını sohbete ekle"
      >
        <MessageSquarePlus size={13} />
      </button>
    </div>
  );
};
