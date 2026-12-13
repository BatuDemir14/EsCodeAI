import React from 'react';
import type { SettingsSectionProps } from '../types';

export const GitSection: React.FC<SettingsSectionProps> = ({ draft, updateSetting }) => (
  <div className="setting-card">
    <div className="setting-row">
      <div>
        <strong>Apply Agent Edits Immediately with Rollback Checkpoint</strong>
        <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
          When enabled (Cursor style), Agent writes files to disk so builds/tests can run immediately while keeping an
          exact SHA-256 original backup so Reject reverts cleanly. When disabled, edits stay staged off-disk until you
          click Accept.
        </div>
      </div>
      <input
        type="checkbox"
        checked={draft.applyChangesImmediatelyWithCheckpoint}
        onChange={(e) => updateSetting('applyChangesImmediatelyWithCheckpoint', e.target.checked)}
      />
    </div>
  </div>
);
