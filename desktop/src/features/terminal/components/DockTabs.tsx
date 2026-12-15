import React, { useState } from 'react';
import {
  ChevronDown,
  CircleAlert,
  FileDiff,
  Maximize2,
  Minimize2,
  Plus,
  ShieldAlert,
  Terminal as TerminalIcon,
  Trash2
} from 'lucide-react';
import { isDockMaximized } from '../../../app/layoutMath';
import { useLayoutStore } from '../../../app/layoutStore';
import { useChatStore } from '../../chat/store';
import { useProblemCounts } from '../../diagnostics/hooks';
import { useEditorStore } from '../../editor/store';
import { useWorkspaceRoots, useWorkspaceStore } from '../../explorer/store';
import { useTerminalStore } from '../store';
import type { DockTab } from '../types';
import type { TerminalMode } from '../usePtyMode';
import { PtyTabStrip } from './PtyTabStrip';

interface DockTabsProps {
  dockTab: DockTab;
  setDockTab: (tab: DockTab) => void;
  selectedTerminalText: string;
  setSelectedTerminalText: (text: string) => void;
  /** `pty`: tabs of the interactive terminal. Otherwise the chips of the single-command terminal. */
  terminalMode?: TerminalMode;
}

/** Header row of the bottom dock: tab buttons, terminal instance chips and window controls. */
export const DockTabs: React.FC<DockTabsProps> = ({
  dockTab,
  setDockTab,
  selectedTerminalText,
  setSelectedTerminalText,
  terminalMode = 'legacy'
}) => {
  const pendingDiffs = useEditorStore((s) => s.pendingDiffs);
  const auditLogs = useWorkspaceStore((s) => s.auditLogs);
  const problems = useProblemCounts();
  const instances = useTerminalStore((s) => s.instances);
  const activeTermId = useTerminalStore((s) => s.activeTermId);
  const isMaximized = useLayoutStore((s) => isDockMaximized(s.bottomDockHeight, window.innerHeight));
  const layout = useLayoutStore.getState();
  const terminal = useTerminalStore.getState();
  const addToChat = (text: string) => useChatStore.getState().insertIntoPrompt(text);
  const roots = useWorkspaceRoots();
  const multiRoot = roots.length > 1;
  const [pickedRootId, setPickedRootId] = useState('');
  // With several roots a new terminal opens in the picked project folder.
  const pickedRoot = roots.find((r) => r.id === pickedRootId) ?? roots[0];
  const addTerminal = () => {
    terminal.addTerminal(multiRoot ? pickedRoot : undefined);
    setDockTab('terminal');
  };

  return (
    <div className="dock-tabs">
      <div style={{ display: 'flex', gap: 4 }}>
        <button
          className={`dock-tab-btn ${dockTab === 'terminal' ? 'active' : ''}`}
          onClick={() => setDockTab('terminal')}
        >
          <TerminalIcon size={12} style={{ marginRight: 5, verticalAlign: 'middle' }} />
          Terminal
        </button>
        <button className={`dock-tab-btn ${dockTab === 'diffs' ? 'active' : ''}`} onClick={() => setDockTab('diffs')}>
          <FileDiff size={12} style={{ marginRight: 5, verticalAlign: 'middle' }} />
          Pending Review ({pendingDiffs.length})
        </button>
        <button className={`dock-tab-btn ${dockTab === 'audit' ? 'active' : ''}`} onClick={() => setDockTab('audit')}>
          <ShieldAlert size={12} style={{ marginRight: 5, verticalAlign: 'middle' }} />
          Tool Broker Audit ({auditLogs.length})
        </button>
        <button
          className={`dock-tab-btn ${dockTab === 'problems' ? 'active' : ''}`}
          onClick={() => setDockTab('problems')}
        >
          <CircleAlert size={12} style={{ marginRight: 5, verticalAlign: 'middle' }} />
          Sorunlar ({problems.errors + problems.warnings})
        </button>
      </div>
      <div style={{ display: 'flex', alignItems: 'center', gap: 4 }}>
        {dockTab === 'terminal' && selectedTerminalText && (
          <button
            className="btn btn-primary"
            style={{ padding: '2px 8px', fontSize: 11, marginRight: 4 }}
            title="Seçili terminal çıktısını Chat kutusuna ekle"
            aria-label="Seçili terminal çıktısını Chat kutusuna ekle"
            onClick={() => {
              addToChat(
                `\`\`\`terminal\n${selectedTerminalText}\n\`\`\`\nBu terminal çıktısındaki sorunu çözebilir misin?`
              );
              setSelectedTerminalText('');
            }}
          >
            + Add to Chat
          </button>
        )}
        {terminalMode === 'pty' && dockTab === 'terminal' && <PtyTabStrip onActivate={() => setDockTab('terminal')} />}
        {terminalMode === 'legacy' && dockTab === 'terminal' && (
          <>
            <div style={{ display: 'flex', alignItems: 'center', gap: 2, marginRight: 4 }}>
              {instances.map((t) => (
                <button
                  key={t.id}
                  className={`chip ${activeTermId === t.id ? 'active' : ''}`}
                  style={{
                    cursor: 'pointer',
                    fontSize: 11,
                    padding: '2px 7px',
                    borderColor: activeTermId === t.id ? 'var(--accent)' : 'var(--border-subtle)',
                    color: activeTermId === t.id ? 'var(--text-primary)' : 'var(--text-secondary)'
                  }}
                  onClick={() => terminal.setActiveTerm(t.id)}
                >
                  <TerminalIcon size={10} style={{ marginRight: 4 }} />
                  {t.name}
                </button>
              ))}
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
            <button
              className="icon-btn"
              onClick={addTerminal}
              title={multiRoot && pickedRoot ? `Yeni Terminal Ekle (+): ${pickedRoot.name}` : 'Yeni Terminal Ekle (+)'}
              aria-label={
                multiRoot && pickedRoot ? `Yeni Terminal Ekle (+): ${pickedRoot.name}` : 'Yeni Terminal Ekle (+)'
              }
            >
              <Plus size={13} />
            </button>
            {instances.length > 1 && (
              <button
                className="icon-btn"
                onClick={() => terminal.closeTerminal(activeTermId)}
                title="Aktif Terminali Kapat / Sil"
                aria-label="Aktif Terminali Kapat / Sil"
              >
                <Trash2 size={12} />
              </button>
            )}
          </>
        )}
        <button
          className="icon-btn"
          onClick={layout.toggleDockMaximized}
          title={isMaximized ? 'Normal Yüksekliğe Dön' : 'Terminali Yükselt / Büyüt'}
          aria-label={isMaximized ? 'Normal Yüksekliğe Dön' : 'Terminali Yükselt / Büyüt'}
        >
          {isMaximized ? <Minimize2 size={12} /> : <Maximize2 size={12} />}
        </button>
        <button
          className="icon-btn"
          onClick={layout.toggleBottomDock}
          title="Terminali Daralt / Gizle"
          aria-label="Terminali Daralt / Gizle"
        >
          <ChevronDown size={14} />
        </button>
      </div>
    </div>
  );
};
