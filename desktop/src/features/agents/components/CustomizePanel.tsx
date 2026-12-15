import React from 'react';
import { SidebarPanel } from '../../../shared/ui/SidebarPanel';
import { CommandsList } from '../../customize/components/CommandsList';
import { HooksList } from '../../customize/components/HooksList';
import { RulesList } from '../../customize/components/RulesList';
import { SkillsList } from '../../customize/components/SkillsList';
import { McpSection } from '../../mcp/components/McpSection';

/**
 * The customisation panel: rules, skills, slash commands, hooks and MCP servers as compact grouped lists. The lists
 * re-read their files on every workspace refresh, so what the agent creates appears here once the change lands.
 */
export const CustomizePanel: React.FC = () => (
  <SidebarPanel title="Kurallar, Skill'ler ve Hook'lar">
    <div className="sidebar-body cz-panel">
      <RulesList />
      <SkillsList />
      <CommandsList />
      <HooksList />
      <McpSection />
    </div>
  </SidebarPanel>
);
