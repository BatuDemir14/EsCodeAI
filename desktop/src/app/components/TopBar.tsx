import React from 'react';
import {
  Cpu,
  FolderOpen,
  MessageSquare,
  PanelBottom,
  PanelLeft,
  Settings,
  Sparkles,
  Wifi,
  WifiOff
} from 'lucide-react';
import { useWorkspaceStore } from '../../features/explorer/store';
import { useSettingsStore } from '../../features/settings/store';
import { pressable } from '../../shared/helpers/a11y';
import { useToastStore } from '../../shared/stores/toastStore';
import { useLayoutStore } from '../layoutStore';

export const TopBar: React.FC = () => {
  const workspacePath = useWorkspaceStore((s) => s.workspacePath);
  const workspaceName = useWorkspaceStore((s) => s.workspaceName);
  const roots = useWorkspaceStore((s) => s.roots);
  const multiRoot = roots.length > 1;
  const openFolderPicker = useWorkspaceStore((s) => s.openFolderPicker);
  const backendConnected = useSettingsStore((s) => s.backendConnected);
  const toastMsg = useToastStore((s) => s.message);
  const layout = useLayoutStore.getState();

  return (
    <header className="topbar">
      <div className="topbar-left">
        <div className="brand-pill">
          <Sparkles size={14} />
          <span>EsCode</span>
        </div>
        <button className="menu-btn" onClick={openFolderPicker}>
          File · Open Folder
        </button>
        <button
          className="menu-btn"
          onClick={layout.toggleSidebar}
          title="Sol Paneli Aç / Kapat"
          aria-label="Sol Paneli Aç / Kapat"
        >
          <PanelLeft size={13} /> Sol Panel
        </button>
        <button
          className="menu-btn"
          onClick={layout.toggleBottomDock}
          title="Terminali Aç / Kapat"
          aria-label="Terminali Aç / Kapat"
        >
          <PanelBottom size={13} /> Terminal
        </button>
        <button
          className="menu-btn"
          onClick={layout.toggleChatPane}
          title="Sağ Chat Panelini Aç / Kapat"
          aria-label="Sağ Chat Panelini Aç / Kapat"
        >
          <MessageSquare size={13} /> Agent Chat
        </button>
        <button className="menu-btn" onClick={() => layout.openSettings('models')}>
          <Cpu size={13} /> Model Studio
        </button>
        <button className="menu-btn" onClick={() => layout.openSettings('general')}>
          <Settings size={13} /> Settings
        </button>
      </div>

      <div className="topbar-center">
        <div
          className="workspace-pill"
          {...pressable(() => void openFolderPicker())}
          title={multiRoot ? roots.map((r) => `${r.name}: ${r.path}`).join('\n') : 'Click to switch workspace folder'}
        >
          <FolderOpen size={13} color="#e3b341" />
          <span>
            {multiRoot
              ? `${workspaceName || roots[0].name} (${roots.length} klasör: ${roots.map((r) => r.name).join(', ')})`
              : workspacePath || 'Select Workspace Folder...'}
          </span>
        </div>
      </div>

      <div className="topbar-right">
        {toastMsg && (
          <span
            className="chip"
            role="status"
            title={toastMsg}
            style={{
              borderColor: 'var(--accent)',
              color: 'var(--text-primary)',
              maxWidth: 'min(520px, 45vw)',
              overflow: 'hidden',
              textOverflow: 'ellipsis',
              whiteSpace: 'nowrap',
              display: 'inline-block'
            }}
          >
            {/* Git errors span several lines; the first one says what happened, the rest is in the tooltip. */}
            {toastMsg.split('\n').find((l) => l.trim()) ?? toastMsg}
          </span>
        )}
        <span className="chip" title=".NET 10 SOLID API Backend Status">
          {backendConnected ? (
            <>
              <Wifi size={11} color="var(--success)" /> API Online
            </>
          ) : (
            <>
              <WifiOff size={11} color="var(--danger)" /> API Offline
            </>
          )}
        </span>
      </div>
    </header>
  );
};
