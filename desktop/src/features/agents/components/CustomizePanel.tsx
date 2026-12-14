import React from 'react';
import { SidebarPanel } from '../../../shared/ui/SidebarPanel';
import { RulesSection } from './RulesSection';
import { SkillsSection } from './SkillsSection';

export const CustomizePanel: React.FC = () => (
  <SidebarPanel title="Rules & Skills (SKILL.md)">
    <div className="sidebar-body" style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
      <RulesSection />
      <SkillsSection />
    </div>
  </SidebarPanel>
);
