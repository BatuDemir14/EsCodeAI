import React, { useState } from 'react';
import { useSettingsStore } from '../store';
import { PROVIDER_KIND_LCW_GPT, PROVIDER_KINDS, providerKindOption } from '../providerKindLabel';

export const NewProviderForm: React.FC<{ onDone: () => void }> = ({ onDone }) => {
  const store = useSettingsStore.getState();
  const setShowNewProvider = (_show: false) => onDone();
  const [newProvName, setNewProvName] = useState('');
  const [newProvKind, setNewProvKind] = useState(0);
  const [newProvUrl, setNewProvUrl] = useState('http://127.0.0.1:1234/v1');
  const [newProvModel, setNewProvModel] = useState('');
  const [newProvKey, setNewProvKey] = useState('');
  const kindOption = providerKindOption(newProvKind);

  const changeKind = (kind: number) => {
    // Swap the prefilled URL only while the user has not typed their own.
    if (newProvUrl.trim() === '' || newProvUrl === kindOption.defaultUrl) {
      setNewProvUrl(providerKindOption(kind).defaultUrl);
    }
    setNewProvKind(kind);
  };

  return (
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
          aria-label="API Türü"
          value={newProvKind}
          onChange={(e) => changeKind(Number(e.target.value))}
        >
          {PROVIDER_KINDS.map((k) => (
            <option key={k.value} value={k.value}>
              {k.label}
            </option>
          ))}
        </select>
        <input
          className="input-field"
          aria-label="Base URL"
          placeholder={kindOption.urlPlaceholder}
          value={newProvUrl}
          onChange={(e) => setNewProvUrl(e.target.value)}
        />
        <input
          className="input-field"
          aria-label="Default Model ID"
          placeholder={kindOption.modelPlaceholder}
          value={newProvModel}
          onChange={(e) => setNewProvModel(e.target.value)}
        />
      </div>
      <input
        className="input-field"
        type="password"
        aria-label="API Key"
        placeholder={kindOption.keyPlaceholder}
        value={newProvKey}
        onChange={(e) => setNewProvKey(e.target.value)}
      />
      <div style={{ display: 'flex', gap: 8 }}>
        <button
          className="btn btn-primary"
          onClick={async () => {
            if (!newProvName.trim() || !newProvUrl.trim()) return;
            await store.saveProvider(
              {
                name: newProvName.trim(),
                kind: newProvKind,
                baseUrl: newProvUrl.trim(),
                isLocal:
                  newProvKind !== PROVIDER_KIND_LCW_GPT &&
                  (newProvUrl.includes('127.0.0.1') || newProvUrl.includes('localhost')),
                isEnabled: true,
                defaultModel: newProvModel.trim(),
                models: newProvModel.trim()
                  ? [
                      {
                        id: newProvModel.trim(),
                        displayName: newProvModel.trim(),
                        contextWindow: 32768,
                        maxOutputTokens: 4096,
                        supportsTools: true,
                        supportsStreaming: true
                      }
                    ]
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
        <button className="btn" onClick={() => setShowNewProvider(false)}>
          Cancel
        </button>
      </div>
    </div>
  );
};
