import React from 'react';
import { AgentsPanel } from '../../features/agents/components/AgentsPanel';
import { CustomizePanel } from '../../features/agents/components/CustomizePanel';
import { ExplorerPanel } from '../../features/explorer/components/ExplorerPanel';
import { SearchPanel } from '../../features/explorer/components/SearchPanel';
import { GitPanel } from '../../features/git/components/GitPanel';
import { useLayoutStore } from '../layoutStore';

/** Left sidebar: renders the panel that belongs to the active activity-bar tab. */
export const SidebarPane: React.FC = () => {
  const activeTab = useLayoutStore((s) => s.sidebarTab);
  switch (activeTab) {
    case 'explorer':
      return <ExplorerPanel />;
    case 'search':
      return <SearchPanel />;
    case 'git':
      return <GitPanel />;
    case 'customize':
      return <CustomizePanel />;
    default:
      return <AgentsPanel />;
  }
};
