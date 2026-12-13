import React, { useState } from 'react';
import {
  Bot,
  CheckCircle2,
  Cpu,
  FolderOpen,
  GitBranch,
  KeyRound,
  Plus,
  RefreshCw,
  ShieldCheck,
  Sliders,
  Trash2,
  X
} from 'lucide-react';
import type { AppSettings, ModeProfile, ProviderViewDto } from '../types/api';

export type SettingsCategory = 'general' | 'models' | 'agents' | 'modes' | 'git';

interface SettingsModalProps {
  initialCategory: SettingsCategory;
  settings: AppSettings;
  providers: ProviderViewDto[];
  modes: ModeProfile[];
  onClose: () => void;
  onSaveSettings: (next: AppSettings) => Promise<void>;
  onSaveProvider: (provider: Record<string, unknown>, rawApiKey?: string | null) => Promise<void>;
  onDeleteProvider: (id: string) => Promise<void>;
  onDiscoverModels: (id: string) => Promise<ProviderViewDto>;
  onTestProvider: (id: string, modelId?: string) => Promise<{ success: boolean; message: string; latencyMs: number }>;
  onSaveCustomMode: (mode: Partial<ModeProfile>) => Promise<void>;
  onDeleteCustomMode: (id: string) => Promise<void>;
}

export const SettingsModal: React.FC<SettingsModalProps> = (props) => {
  const [category, setCategory] = useState<SettingsCategory>(props.initialCategory);
  const [search, setSearch] = useState('');
  const [draftSettings, setDraftSettings] = useState<AppSettings>(props.settings);

  // Model Studio state
  const [apiKeyInputs, setApiKeyInputs] = useState<Record<string, string>>({});
  const [modelAddInputs, setModelAddInputs] = useState<Record<string, string>>({});
  const [testResults, setTestResults] = useState<Record<string, string>>({});
  const [busyProviderId, setBusyProviderId] = useState<string | null>(null);

  // New Provider form
  const [showNewProvider, setShowNewProvider] = useState(false);
  const [newProvName, setNewProvName] = useState('');
  const [newProvKind, setNewProvKind] = useState(0);
  const [newProvUrl, setNewProvUrl] = useState('http://127.0.0.1:1234/v1');
  const [newProvModel, setNewProvModel] = useState('');
  const [newProvKey, setNewProvKey] = useState('');

  // Custom Mode form
  const [customModeName, setCustomModeName] = useState('');
  const [customModeDesc, setCustomModeDesc] = useState('');
  const [customModePrompt, setCustomModePrompt] = useState('');
  const [customModeAllowWrite, setCustomModeAllowWrite] = useState(false);
  const [customModeAllowTerm, setCustomModeAllowTerm] = useState(false);
  const [allowlistPrefixInput, setAllowlistPrefixInput] = useState('');

  const updateSetting = async <K extends keyof AppSettings>(key: K, value: AppSettings[K]) => {
    const updated = { ...draftSettings, [key]: value };
    setDraftSettings(updated);
    await props.onSaveSettings(updated);
  };

  return (
    <div className="modal-backdrop" onClick={props.onClose}>
      <div className="settings-modal" onClick={(e) => e.stopPropagation()}>
        {/* Left Navigation (Cursor Settings Style) */}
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
            </h2>
            <button className="icon-btn" onClick={props.onClose}>
              <X size={18} />
            </button>
          </div>

          {/* GENERAL */}
          {(category === 'general' || search) && (
            <div className="setting-card">
              <div className="setting-row">
                <div>
                  <strong>Color Theme</strong>
                  <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>Switch between Cursor Dark and Clean Light theme.</div>
                </div>
                <select
                  className="select-field"
                  value={draftSettings.theme}
                  onChange={(e) => updateSetting('theme', e.target.value as 'dark' | 'light')}
                >
                  <option value="dark">Cursor Dark</option>
                  <option value="light">Clean Light</option>
                </select>
              </div>

              <div className="setting-row">
                <div>
                  <strong>Status Bar</strong>
                  <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>Display bottom Git, Model, Mode, and Pending Diff status bar.</div>
                </div>
                <input
                  type="checkbox"
                  checked={draftSettings.showStatusBar}
                  onChange={(e) => updateSetting('showStatusBar', e.target.checked)}
                />
              </div>

              <div className="setting-row">
                <div>
                  <strong>Conversation Density</strong>
                  <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>Detail level for tool calls and reasoning traces.</div>
                </div>
                <select
                  className="select-field"
                  value={draftSettings.conversationDensity}
                  onChange={(e) => updateSetting('conversationDensity', e.target.value as 'detailed' | 'compact')}
                >
                  <option value="detailed">Detailed</option>
                  <option value="compact">Compact</option>
                </select>
              </div>
            </div>
          )}

          {/* MODEL STUDIO */}
          {(category === 'models' || search) && (
            <>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                <span style={{ color: 'var(--text-secondary)', fontSize: 12.5 }}>
                  Connect Local servers (LM Studio <code>http://127.0.0.1:1234/v1</code>, Ollama, vLLM) or Paid APIs (OpenAI, Anthropic Claude, OpenRouter). API keys are encrypted at rest via Windows DPAPI.
                </span>
                <button className="btn btn-primary" onClick={() => setShowNewProvider((v) => !v)}>
                  <Plus size={13} /> Add Provider
                </button>
              </div>

              {showNewProvider && (
                <div className="setting-card" style={{ borderColor: 'var(--accent)' }}>
                  <strong>New LLM Provider</strong>
                  <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 8 }}>
                    <input
                      className="input-field"
                      placeholder="Provider Name (e.g. DeepSeek / OpenRouter / Local vLLM)"
                      value={newProvName}
                      onChange={(e) => setNewProvName(e.target.value)}
                    />
                    <select
                      className="select-field"
                      value={newProvKind}
                      onChange={(e) => setNewProvKind(Number(e.target.value))}
                    >
                      <option value={0}>OpenAI-Compatible (/v1/chat/completions)</option>
                      <option value={1}>Anthropic Claude (/v1/messages)</option>
                    </select>
                    <input
                      className="input-field"
                      placeholder="Base URL (e.g. http://127.0.0.1:1234/v1)"
                      value={newProvUrl}
                      onChange={(e) => setNewProvUrl(e.target.value)}
                    />
                    <input
                      className="input-field"
                      placeholder="Default Model ID (e.g. google/gemma-4-12b-qat)"
                      value={newProvModel}
                      onChange={(e) => setNewProvModel(e.target.value)}
                    />
                  </div>
                  <input
                    className="input-field"
                    type="password"
                    placeholder="API Key (leave blank for local LM Studio / Ollama)"
                    value={newProvKey}
                    onChange={(e) => setNewProvKey(e.target.value)}
                  />
                  <div style={{ display: 'flex', gap: 8 }}>
                    <button
                      className="btn btn-primary"
                      onClick={async () => {
                        if (!newProvName.trim() || !newProvUrl.trim()) return;
                        await props.onSaveProvider(
                          {
                            name: newProvName.trim(),
                            kind: newProvKind,
                            baseUrl: newProvUrl.trim(),
                            isLocal: newProvUrl.includes('127.0.0.1') || newProvUrl.includes('localhost'),
                            isEnabled: true,
                            defaultModel: newProvModel.trim(),
                            models: newProvModel.trim()
                              ? [{ id: newProvModel.trim(), displayName: newProvModel.trim(), contextWindow: 32768, maxOutputTokens: 4096, supportsTools: true, supportsStreaming: true }]
                              : []
                          },
                          newProvKey
                        );
                        setShowNewProvider(false);
                        setNewProvName('');
                        setNewProvKey('');
                      }}
                    >
                      Save Provider
                    </button>
                    <button className="btn" onClick={() => setShowNewProvider(false)}>Cancel</button>
                  </div>
                </div>
              )}

              {props.providers.map((p) => (
                <div key={p.id} className="setting-card">
                  <div className="setting-row">
                    <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                      <strong>{p.name}</strong>
                      <span className="chip">{p.kind === 1 ? 'Anthropic API' : 'OpenAI-Compatible'}</span>
                      {p.isLocal && <span className="chip" style={{ color: 'var(--success)' }}>Local</span>}
                    </div>
                    <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                      <label style={{ display: 'flex', alignItems: 'center', gap: 4, fontSize: 12 }}>
                        <input
                          type="checkbox"
                          checked={p.isEnabled}
                          onChange={(e) => props.onSaveProvider({ ...p, isEnabled: e.target.checked }, null)}
                        />
                        Enabled
                      </label>
                      <button
                        className="icon-btn"
                        title="Delete provider"
                        onClick={() => props.onDeleteProvider(p.id)}
                      >
                        <Trash2 size={13} />
                      </button>
                    </div>
                  </div>

                  <div style={{ display: 'grid', gridTemplateColumns: '1.4fr 1fr', gap: 8 }}>
                    <div>
                      <div style={{ fontSize: 11, color: 'var(--text-muted)', marginBottom: 3 }}>Endpoint Base URL</div>
                      <input
                        className="input-field"
                        style={{ width: '100%' }}
                        defaultValue={p.baseUrl}
                        onBlur={(e) => {
                          if (e.target.value !== p.baseUrl) {
                            props.onSaveProvider({ ...p, baseUrl: e.target.value }, null);
                          }
                        }}
                      />
                    </div>
                    <div>
                      <div style={{ fontSize: 11, color: 'var(--text-muted)', marginBottom: 3 }}>Default Model ID</div>
                      <input
                        className="input-field"
                        style={{ width: '100%' }}
                        defaultValue={p.defaultModel}
                        onBlur={(e) => {
                          if (e.target.value !== p.defaultModel) {
                            props.onSaveProvider({ ...p, defaultModel: e.target.value }, null);
                          }
                        }}
                      />
                    </div>
                  </div>

                  {/* Encrypted API Key Row */}
                  <div style={{ display: 'flex', gap: 6, alignItems: 'center' }}>
                    <KeyRound size={14} color="var(--text-muted)" />
                    <input
                      className="input-field"
                      type="password"
                      style={{ flex: 1 }}
                      placeholder={p.hasApiKey ? `Stored Encrypted (${p.maskedApiKey}) — enter new key to replace` : 'API Key (not required for local LM Studio)'}
                      value={apiKeyInputs[p.id] ?? ''}
                      onChange={(e) => setApiKeyInputs((prev) => ({ ...prev, [p.id]: e.target.value }))}
                    />
                    <button
                      className="btn"
                      onClick={async () => {
                        await props.onSaveProvider(p as unknown as Record<string, unknown>, apiKeyInputs[p.id] ?? '');
                        setApiKeyInputs((prev) => ({ ...prev, [p.id]: '' }));
                        setTestResults((prev) => ({ ...prev, [p.id]: 'API key encrypted & saved via DPAPI.' }));
                      }}
                    >
                      Save Key
                    </button>
                    <button
                      className="btn"
                      disabled={busyProviderId === p.id}
                      onClick={async () => {
                        setBusyProviderId(p.id);
                        try {
                          const updated = await props.onDiscoverModels(p.id);
                          setTestResults((prev) => ({
                            ...prev,
                            [p.id]: `Discovered ${updated.models.length} model(s): ${updated.models.map((m) => m.id).join(', ')}`
                          }));
                        } catch (err: unknown) {
                          setTestResults((prev) => ({ ...prev, [p.id]: String(err) }));
                        } finally {
                          setBusyProviderId(null);
                        }
                      }}
                    >
                      <RefreshCw size={12} /> Fetch Models
                    </button>
                    <button
                      className="btn btn-primary"
                      disabled={busyProviderId === p.id}
                      onClick={async () => {
                        setBusyProviderId(p.id);
                        try {
                          const res = await props.onTestProvider(p.id, p.defaultModel);
                          setTestResults((prev) => ({
                            ...prev,
                            [p.id]: `${res.success ? '✓' : '✕'} ${res.message} (${res.latencyMs}ms)`
                          }));
                        } finally {
                          setBusyProviderId(null);
                        }
                      }}
                    >
                      <CheckCircle2 size={12} /> Test Connection
                    </button>
                  </div>

                  {testResults[p.id] && (
                    <div style={{ fontSize: 12, color: testResults[p.id].startsWith('✕') || testResults[p.id].includes('Error') ? 'var(--danger)' : 'var(--success)' }}>
                      {testResults[p.id]}
                    </div>
                  )}

                  {/* Registered Models List + Manual Add */}
                  <div style={{ display: 'flex', gap: 5, flexWrap: 'wrap', alignItems: 'center' }}>
                    {p.models.map((m) => (
                      <span key={m.id} className="chip">
                        {m.id}
                        <X
                          size={10}
                          style={{ cursor: 'pointer' }}
                          onClick={() =>
                            props.onSaveProvider(
                              { ...p, models: p.models.filter((x) => x.id !== m.id) },
                              null
                            )
                          }
                        />
                      </span>
                    ))}
                    <input
                      className="input-field"
                      style={{ width: 190, padding: '2px 7px', fontSize: 11.5 }}
                      placeholder="+ Add model ID..."
                      value={modelAddInputs[p.id] ?? ''}
                      onChange={(e) => setModelAddInputs((prev) => ({ ...prev, [p.id]: e.target.value }))}
                      onKeyDown={(e) => {
                        if (e.key === 'Enter' && (modelAddInputs[p.id] ?? '').trim()) {
                          const mid = modelAddInputs[p.id].trim();
                          props.onSaveProvider(
                            {
                              ...p,
                              defaultModel: p.defaultModel || mid,
                              models: [
                                ...p.models.filter((x) => x.id !== mid),
                                { id: mid, displayName: mid, providerId: p.id, contextWindow: 32768, maxOutputTokens: 4096, supportsTools: true, supportsStreaming: true }
                              ]
                            },
                            null
                          );
                          setModelAddInputs((prev) => ({ ...prev, [p.id]: '' }));
                        }
                      }}
                    />
                  </div>
                </div>
              ))}
            </>
          )}

          {/* AGENTS & SECURITY */}
          {(category === 'agents' || search) && (
            <div className="setting-card">
              <div className="setting-row">
                <div>
                  <strong>Allow Agent File Creation & Modification</strong>
                  <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
                    Enforced directly in <code>DefaultDenyToolBroker</code>. Turning this off blocks <code>write_file</code> and <code>edit_file</code> across all modes.
                  </div>
                </div>
                <input
                  type="checkbox"
                  checked={draftSettings.allowAgentFileWrite}
                  onChange={(e) => updateSetting('allowAgentFileWrite', e.target.checked)}
                />
              </div>

              <div className="setting-row">
                <div>
                  <strong>Allow Agent Terminal Execution</strong>
                  <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
                    Enforced directly in <code>DefaultDenyToolBroker</code>. Turning this off blocks <code>run_terminal</code> immediately.
                  </div>
                </div>
                <input
                  type="checkbox"
                  checked={draftSettings.allowAgentTerminal}
                  onChange={(e) => updateSetting('allowAgentTerminal', e.target.checked)}
                />
              </div>

              <div className="setting-row">
                <div>
                  <strong>Terminal Komutu Onay Politikası (Approval Gate)</strong>
                  <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
                    Agent veya otomatik doğrulayıcı terminalde paket kurma, derleme ve test komutu çalıştırmadan önce chat üzerinden onay alınmasını kontrol eder.
                  </div>
                </div>
                <select
                  className="select-field"
                  value={draftSettings.terminalApprovalPolicy || 'ask'}
                  onChange={(e) =>
                    updateSetting(
                      'terminalApprovalPolicy',
                      e.target.value as 'ask' | 'auto_build' | 'auto_all'
                    )
                  }
                >
                  <option value="ask">Her Komutta Onay İste (Önerilen)</option>
                  <option value="auto_build">Build &amp; Test Otomatik, Kurulum/Diğerleri Onaylı</option>
                  <option value="auto_all">Tüm Güvenli Komutlara Otomatik İzin Ver</option>
                </select>
              </div>

              <div style={{ display: 'flex', flexDirection: 'column', gap: 6, paddingTop: 4 }}>
                <div>
                  <strong style={{ fontSize: 13 }}>Otomatik İzin Verilen Komut Ön Ekleri (Allowlist)</strong>
                  <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
                    Onay politikası &ldquo;Onay İste&rdquo; modundayken bile soru sormadan doğrudan çalıştırılacak güvenilir komut ön ekleri (örn. <code>npm run build</code>, <code>dotnet test</code>).
                  </div>
                </div>
                <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap', alignItems: 'center' }}>
                  {(draftSettings.commandAllowlist ?? []).map((prefix) => (
                    <span key={prefix} className="chip" style={{ display: 'inline-flex', alignItems: 'center', gap: 5 }}>
                      <code>{prefix}</code>
                      <X
                        size={11}
                        style={{ cursor: 'pointer' }}
                        onClick={() =>
                          updateSetting(
                            'commandAllowlist',
                            (draftSettings.commandAllowlist ?? []).filter((p) => p !== prefix)
                          )
                        }
                      />
                    </span>
                  ))}
                  <input
                    className="input-field"
                    style={{ width: 230, padding: '3px 8px', fontSize: 12 }}
                    placeholder="+ Ön ek ekle (örn. npm install)..."
                    value={allowlistPrefixInput}
                    onChange={(e) => setAllowlistPrefixInput(e.target.value)}
                    onKeyDown={(e) => {
                      if (e.key === 'Enter' && allowlistPrefixInput.trim()) {
                        const clean = allowlistPrefixInput.trim();
                        const current = draftSettings.commandAllowlist ?? [];
                        if (!current.includes(clean)) {
                          updateSetting('commandAllowlist', [...current, clean]);
                        }
                        setAllowlistPrefixInput('');
                      }
                    }}
                  />
                </div>
              </div>

              <div className="setting-row">
                <div>
                  <strong>Max Tool Iterations per Turn</strong>
                  <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>Initial tool-call budget (dynamically extended up to 120 while productive).</div>
                </div>
                <input
                  className="input-field"
                  type="number"
                  min={4}
                  max={40}
                  style={{ width: 80 }}
                  value={draftSettings.maxToolIterations}
                  onChange={(e) => updateSetting('maxToolIterations', Number(e.target.value))}
                />
              </div>

              <div className="setting-row">
                <div>
                  <strong>Max Output Tokens</strong>
                  <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>Generous token budget (recommended 4096+ for reasoning models like Gemma 4).</div>
                </div>
                <input
                  className="input-field"
                  type="number"
                  min={256}
                  max={32768}
                  style={{ width: 100 }}
                  value={draftSettings.defaultMaxTokens}
                  onChange={(e) => updateSetting('defaultMaxTokens', Number(e.target.value))}
                />
              </div>
            </div>
          )}

          {/* MODES */}
          {(category === 'modes' || search) && (
            <>
              {props.modes.map((m) => (
                <div key={m.id} className="setting-card">
                  <div className="setting-row">
                    <div>
                      <strong>{m.name}</strong> <span className="chip">{m.id}</span>{' '}
                      {m.shortcut && <span className="chip">{m.shortcut}</span>}
                    </div>
                    {!m.isBuiltIn && (
                      <button className="btn btn-danger" onClick={() => props.onDeleteCustomMode(m.id)}>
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
                    <input type="checkbox" checked={customModeAllowWrite} onChange={(e) => setCustomModeAllowWrite(e.target.checked)} />
                    Allow File Write
                  </label>
                  <label style={{ display: 'flex', gap: 6, alignItems: 'center' }}>
                    <input type="checkbox" checked={customModeAllowTerm} onChange={(e) => setCustomModeAllowTerm(e.target.checked)} />
                    Allow Terminal
                  </label>
                </div>
                <button
                  className="btn btn-primary"
                  style={{ alignSelf: 'flex-start' }}
                  onClick={async () => {
                    if (!customModeName.trim() || !customModePrompt.trim()) return;
                    let perms = 1 | 2 | 32; // ReadFiles | SearchCode | GitRead
                    if (customModeAllowWrite) perms |= 4;
                    if (customModeAllowTerm) perms |= 8 | 16;
                    await props.onSaveCustomMode({
                      name: customModeName.trim(),
                      description: customModeDesc.trim() || 'Custom user mode',
                      systemPrompt: customModePrompt.trim(),
                      permissions: perms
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
          )}

          {/* GIT & DIFF REVIEW */}
          {(category === 'git' || search) && (
            <div className="setting-card">
              <div className="setting-row">
                <div>
                  <strong>Apply Agent Edits Immediately with Rollback Checkpoint</strong>
                  <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
                    When enabled (Cursor style), Agent writes files to disk so builds/tests can run immediately while keeping an exact SHA-256 original backup so Reject reverts cleanly. When disabled, edits stay staged off-disk until you click Accept.
                  </div>
                </div>
                <input
                  type="checkbox"
                  checked={draftSettings.applyChangesImmediatelyWithCheckpoint}
                  onChange={(e) => updateSetting('applyChangesImmediatelyWithCheckpoint', e.target.checked)}
                />
              </div>
            </div>
          )}
        </div>
      </div>
    </div>
  );
};

export const FolderBrowserModal: React.FC<{
  initialPath: string;
  onSelectFolder: (fullPath: string) => void;
  onClose: () => void;
  browseApi: (path?: string) => Promise<{
    currentPath: string;
    parentPath?: string | null;
    directories: { name: string; fullPath: string }[];
    drives: { name: string; fullPath: string }[];
  }>;
}> = ({ initialPath, onSelectFolder, onClose, browseApi }) => {
  const [currentPath, setCurrentPath] = useState(initialPath);
  const [parentPath, setParentPath] = useState<string | null | undefined>(null);
  const [dirs, setDirs] = useState<{ name: string; fullPath: string }[]>([]);
  const [drives, setDrives] = useState<{ name: string; fullPath: string }[]>([]);
  const [manualInput, setManualInput] = useState(initialPath);

  const loadDir = async (target?: string) => {
    const res = await browseApi(target);
    setCurrentPath(res.currentPath);
    setManualInput(res.currentPath);
    setParentPath(res.parentPath);
    setDirs(res.directories);
    setDrives(res.drives);
  };

  React.useEffect(() => {
    loadDir(initialPath || undefined);
  }, []);

  return (
    <div className="modal-backdrop" onClick={onClose}>
      <div
        className="setting-card"
        style={{ width: 560, maxHeight: '80vh', background: 'var(--bg-surface)', boxShadow: '0 20px 50px rgba(0,0,0,0.6)' }}
        onClick={(e) => e.stopPropagation()}
      >
        <div className="setting-row">
          <strong style={{ fontSize: 15, display: 'flex', alignItems: 'center', gap: 6 }}>
            <FolderOpen size={16} color="var(--accent)" /> Select Workspace Folder
          </strong>
          <button className="icon-btn" onClick={onClose}><X size={16} /></button>
        </div>

        <div style={{ display: 'flex', gap: 5, flexWrap: 'wrap' }}>
          {drives.map((d) => (
            <button key={d.fullPath} className="chip" style={{ cursor: 'pointer' }} onClick={() => loadDir(d.fullPath)}>
              {d.name}
            </button>
          ))}
          {parentPath && (
            <button className="chip" style={{ cursor: 'pointer' }} onClick={() => loadDir(parentPath)}>
              ↑ Up One Level
            </button>
          )}
        </div>

        <div style={{ display: 'flex', gap: 6 }}>
          <input
            className="input-field"
            style={{ flex: 1 }}
            value={manualInput}
            onChange={(e) => setManualInput(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Enter') loadDir(manualInput);
            }}
          />
          <button className="btn" onClick={() => loadDir(manualInput)}>Go</button>
          <button className="btn btn-primary" onClick={() => onSelectFolder(manualInput || currentPath)}>
            Open Workspace
          </button>
        </div>

        <div style={{ maxHeight: 300, overflowY: 'auto', border: '1px solid var(--border-subtle)', borderRadius: 7, padding: 6 }}>
          {dirs.map((d) => (
            <div
              key={d.fullPath}
              className="tree-row"
              onClick={() => loadDir(d.fullPath)}
              onDoubleClick={() => onSelectFolder(d.fullPath)}
            >
              <FolderOpen size={13} color="#e3b341" />
              <span className="tree-name">{d.name}</span>
            </div>
          ))}
        </div>
      </div>
    </div>
  );
};
