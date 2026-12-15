import { useEscapeKey } from '../../../shared/hooks/useEscapeKey';
import React, { useRef, useState } from 'react';
import { Bot, Cpu, GitBranch, ShieldCheck, Sliders, Webhook, X } from 'lucide-react';
import type { AppSettings } from '../../../types/api';
import { HooksSection } from '../../hooks/components/HooksSection';
import { useSettingsStore } from '../store';
import type { SettingsCategory } from '../types';
import { AgentsSecuritySection } from './AgentsSecuritySection';
import { GeneralSection } from './GeneralSection';
import { GitSection } from './GitSection';
import { ModelStudioSection } from './ModelStudioSection';
import { ModesSection } from './ModesSection';

export interface SettingsModalProps {
  initialCategory: SettingsCategory;
  settings: AppSettings;
  onClose: () => void;
}

/** Settings & Model Studio dialog. Loaded lazily (see App). */
export const SettingsModal: React.FC<SettingsModalProps> = ({ initialCategory, settings, onClose }) => {
  const [category, setCategory] = useState<SettingsCategory>(initialCategory);
  useEscapeKey(onClose);
  const [search, setSearch] = useState('');
  const [draft, setDraft] = useState<AppSettings>(settings);
  // Two updates in a row (e.g. provider then model) must build on each other, not on the render's draft.
  const latestDraft = useRef<AppSettings>(settings);

  const updateSetting = async <K extends keyof AppSettings>(key: K, value: AppSettings[K]) => {
    const updated = { ...latestDraft.current, [key]: value };
    latestDraft.current = updated;
    setDraft(updated);
    await useSettingsStore.getState().saveSettings(updated);
  };
  const shows = (cat: SettingsCategory) => category === cat || Boolean(search);

  return (
    <div
      className="modal-backdrop"
      role="presentation"
      onClick={(e) => {
        if (e.target === e.currentTarget) onClose();
      }}
    >
      <div className="settings-modal" role="dialog" aria-modal="true" aria-label="EsCode Settings">
        <div className="settings-nav">
          <div style={{ fontWeight: 700, fontSize: 14, padding: '2px 8px 10px', color: 'var(--text-primary)' }}>
            EsCode Settings
          </div>
          <input
            className="input-field"
            style={{ marginBottom: 8 }}
            placeholder="Search settings..."
            value={search}
            onChange={(e) => setSearch(e.target.value)}
          />

          <button
            className={`settings-nav-btn ${category === 'general' ? 'active' : ''}`}
            onClick={() => setCategory('general')}
          >
            <Sliders size={15} /> General & Layout
          </button>
          <button
            className={`settings-nav-btn ${category === 'models' ? 'active' : ''}`}
            onClick={() => setCategory('models')}
          >
            <Cpu size={15} /> Models (Model Studio)
          </button>
          <button
            className={`settings-nav-btn ${category === 'agents' ? 'active' : ''}`}
            onClick={() => setCategory('agents')}
          >
            <ShieldCheck size={15} /> Agents & Security
          </button>
          <button
            className={`settings-nav-btn ${category === 'modes' ? 'active' : ''}`}
            onClick={() => setCategory('modes')}
          >
            <Bot size={15} /> Operating Modes
          </button>
          <button
            className={`settings-nav-btn ${category === 'git' ? 'active' : ''}`}
            onClick={() => setCategory('git')}
          >
            <GitBranch size={15} /> Git & Diff Review
          </button>
          <button
            className={`settings-nav-btn ${category === 'hooks' ? 'active' : ''}`}
            onClick={() => setCategory('hooks')}
          >
            <Webhook size={15} /> Hook'lar
          </button>
        </div>

        {/* Right Content */}
        <div className="settings-content">
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
            <h2 style={{ margin: 0, fontSize: 18 }}>
              {category === 'general' && 'General & IDE Layout'}
              {category === 'models' && 'Model Studio · Local & Paid LLM APIs'}
              {category === 'agents' && 'Agents, Tool Broker Permissions & Sandbox'}
              {category === 'modes' && 'Built-in & Custom Modes'}
              {category === 'git' && 'Git, Checkpoints & Review Controls'}
              {category === 'hooks' && "Hook'lar · Araç Öncesi/Sonrası Komutlar"}
            </h2>
            <button className="icon-btn" aria-label="Close settings" onClick={onClose}>
              <X size={18} />
            </button>
          </div>

          {shows('general') && <GeneralSection draft={draft} updateSetting={updateSetting} />}
          {shows('models') && <ModelStudioSection />}
          {shows('agents') && <AgentsSecuritySection draft={draft} updateSetting={updateSetting} />}
          {shows('modes') && <ModesSection />}
          {shows('git') && <GitSection draft={draft} updateSetting={updateSetting} />}
          {shows('hooks') && <HooksSection />}
        </div>
      </div>
    </div>
  );
};

export default SettingsModal;
