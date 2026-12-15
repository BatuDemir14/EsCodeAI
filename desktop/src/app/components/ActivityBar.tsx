import React from 'react';
import { Cpu, Files, GitBranch, Layers, Search, Settings, Sliders, Waypoints, type LucideIcon } from 'lucide-react';
import { useAgentsStore } from '../../features/agents/store';
import { useCodeGraphStore } from '../../features/codeGraph/store';
import { useGitStore } from '../../features/git/store';
import { useLayoutStore, type SidebarTab } from '../layoutStore';

const TABS: { tab: SidebarTab; title: string; Icon: LucideIcon }[] = [
  { tab: 'explorer', title: 'Workspace Explorer (Gizlemek için aktif sekmeye tekrar tıkla)', Icon: Files },
  { tab: 'search', title: 'Codebase Search', Icon: Search },
  { tab: 'git', title: 'Source Control (Git)', Icon: GitBranch },
  { tab: 'customize', title: "Kurallar, Skill'ler, Komutlar ve Hook'lar", Icon: Sliders },
  { tab: 'agents', title: 'Multi-Agent Manager', Icon: Layers }
];

export const ActivityBar: React.FC = () => {
  const showSidebar = useLayoutStore((s) => s.showSidebar);
  const sidebarTab = useLayoutStore((s) => s.sidebarTab);
  const activateSidebarTab = useLayoutStore((s) => s.activateSidebarTab);
  const openSettings = useLayoutStore((s) => s.openSettings);
  const gitChangeCount = useGitStore((s) => s.repos.reduce((sum, r) => sum + r.changes.length, 0));
  const hasRunningAgent = useAgentsStore((s) => s.agentJobs.some((j) => j.status === 1));

  return (
    <nav className="activity-bar" aria-label="Activity bar">
      <div className="activity-group">
        {TABS.map(({ tab, title, Icon }) => {
          const active = showSidebar && sidebarTab === tab;
          return (
            <button
              key={tab}
              className={`activity-icon ${active ? 'active' : ''}`}
              title={title}
              aria-label={title}
              aria-pressed={active}
              onClick={() => activateSidebarTab(tab)}
            >
              <Icon size={18} />
              {tab === 'git' && gitChangeCount > 0 && <span className="badge-count">{gitChangeCount}</span>}
              {tab === 'agents' && hasRunningAgent && <span className="badge-count">●</span>}
            </button>
          );
        })}
        <button
          className="activity-icon"
          title="Kod Grafiği"
          aria-label="Kod Grafiği"
          aria-haspopup="dialog"
          onClick={() => useCodeGraphStore.getState().openView()}
        >
          <Waypoints size={18} />
        </button>
      </div>

      <div className="activity-group">
        <button
          className="activity-icon"
          title="Model Studio (Local & Paid APIs)"
          aria-label="Model Studio (Local & Paid APIs)"
          onClick={() => openSettings('models')}
        >
          <Cpu size={18} />
        </button>
        <button
          className="activity-icon"
          title="EsCode Settings"
          aria-label="EsCode Settings"
          onClick={() => openSettings('general')}
        >
          <Settings size={18} />
        </button>
      </div>
    </nav>
  );
};
