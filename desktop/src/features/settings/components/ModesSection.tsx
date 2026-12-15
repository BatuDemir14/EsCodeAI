import React, { useState } from 'react';
import { Plus, Trash2 } from 'lucide-react';
import { useSettingsStore } from '../store';

/** Mode permission flags understood by the backend tool broker. */
const PERMISSION = { readFiles: 1, searchCode: 2, writeFiles: 4, terminal: 8, terminalMutating: 16, gitRead: 32 };

export function customModePermissions(allowWrite: boolean, allowTerminal: boolean): number {
  let perms = PERMISSION.readFiles | PERMISSION.searchCode | PERMISSION.gitRead;
  if (allowWrite) perms |= PERMISSION.writeFiles;
  if (allowTerminal) perms |= PERMISSION.terminal | PERMISSION.terminalMutating;
  return perms;
}

export const ModesSection: React.FC = () => {
  const modes = useSettingsStore((s) => s.modes);
  const store = useSettingsStore.getState();
  const [customModeName, setCustomModeName] = useState('');
  const [customModeDesc, setCustomModeDesc] = useState('');
  const [customModePrompt, setCustomModePrompt] = useState('');
  const [customModeAllowWrite, setCustomModeAllowWrite] = useState(false);
  const [customModeAllowTerm, setCustomModeAllowTerm] = useState(false);

  return (
    <>
      {modes.map((m) => (
        <div key={m.id} className="setting-card">
          <div className="setting-row">
            <div>
              <strong>{m.name}</strong> <span className="chip">{m.id}</span>{' '}
              {m.shortcut && <span className="chip">{m.shortcut}</span>}
            </div>
            {!m.isBuiltIn && (
              <button className="btn btn-danger" onClick={() => store.deleteCustomMode(m.id)}>
                <Trash2 size={12} /> Delete
              </button>
            )}
          </div>
          <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>{m.description}</div>
        </div>
      ))}

      <div className="setting-card" style={{ borderColor: 'var(--accent)' }}>
        <strong>Create Custom Mode</strong>
        <input
          className="input-field"
          placeholder="Mode Name (e.g. Security Auditor)"
          value={customModeName}
          onChange={(e) => setCustomModeName(e.target.value)}
        />
        <input
          className="input-field"
          placeholder="Short Description"
          value={customModeDesc}
          onChange={(e) => setCustomModeDesc(e.target.value)}
        />
        <textarea
          className="input-field"
          rows={3}
          placeholder="System prompt instructions for this mode..."
          value={customModePrompt}
          onChange={(e) => setCustomModePrompt(e.target.value)}
        />
        <div style={{ display: 'flex', gap: 16 }}>
          <label style={{ display: 'flex', gap: 6, alignItems: 'center' }}>
            <input
              type="checkbox"
              checked={customModeAllowWrite}
              onChange={(e) => setCustomModeAllowWrite(e.target.checked)}
            />
            Allow File Write
          </label>
          <label style={{ display: 'flex', gap: 6, alignItems: 'center' }}>
            <input
              type="checkbox"
              checked={customModeAllowTerm}
              onChange={(e) => setCustomModeAllowTerm(e.target.checked)}
            />
            Allow Terminal
          </label>
        </div>
        <button
          className="btn btn-primary"
          style={{ alignSelf: 'flex-start' }}
          onClick={async () => {
            if (!customModeName.trim() || !customModePrompt.trim()) return;
            await store.saveCustomMode({
              name: customModeName.trim(),
              description: customModeDesc.trim() || 'Custom user mode',
              systemPrompt: customModePrompt.trim(),
              permissions: customModePermissions(customModeAllowWrite, customModeAllowTerm)
            });
            setCustomModeName('');
            setCustomModeDesc('');
            setCustomModePrompt('');
          }}
        >
          <Plus size={13} /> Save Custom Mode
        </button>
      </div>
    </>
  );
};
