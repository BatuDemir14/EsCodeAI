import React from 'react';
import { InlineCompletionSettings } from '../../editor/components/InlineCompletionSettings';
import { UpdateSettings } from '../../updates/UpdateSettings';
import type { SettingsSectionProps } from '../types';

export const GeneralSection: React.FC<SettingsSectionProps> = ({ draft, updateSetting }) => (
  <div className="setting-card">
    <div className="setting-row">
      <div>
        <strong>Color Theme</strong>
        <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
          Switch between Cursor Dark and Clean Light theme.
        </div>
      </div>
      <select
        className="select-field"
        value={draft.theme}
        onChange={(e) => updateSetting('theme', e.target.value as 'dark' | 'light')}
      >
        <option value="dark">Cursor Dark</option>
        <option value="light">Clean Light</option>
      </select>
    </div>

    <div className="setting-row">
      <div>
        <strong>Status Bar</strong>
        <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
          Display bottom Git, Model, Mode, and Pending Diff status bar.
        </div>
      </div>
      <input
        type="checkbox"
        checked={draft.showStatusBar}
        onChange={(e) => updateSetting('showStatusBar', e.target.checked)}
      />
    </div>

    <div className="setting-row">
      <div>
        <strong>Conversation Density</strong>
        <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
          Detail level for tool calls and reasoning traces.
        </div>
      </div>
      <select
        className="select-field"
        value={draft.conversationDensity}
        onChange={(e) => updateSetting('conversationDensity', e.target.value as 'detailed' | 'compact')}
      >
        <option value="detailed">Detailed</option>
        <option value="compact">Compact</option>
      </select>
    </div>

    <InlineCompletionSettings draft={draft} updateSetting={updateSetting} />

    <UpdateSettings />
  </div>
);
