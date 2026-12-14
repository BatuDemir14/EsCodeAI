import React, { useState } from 'react';
import { useSettingsStore } from '../store';

export const NewProviderForm: React.FC<{ onDone: () => void }> = ({ onDone }) => {
  const store = useSettingsStore.getState();
  const setShowNewProvider = (_show: false) => onDone();
  const [newProvName, setNewProvName] = useState('');
  const [newProvKind, setNewProvKind] = useState(0);
  const [newProvUrl, setNewProvUrl] = useState('http://127.0.0.1:1234/v1');
  const [newProvModel, setNewProvModel] = useState('');
  const [newProvKey, setNewProvKey] = useState('');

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
        <select className="select-field" value={newProvKind} onChange={(e) => setNewProvKind(Number(e.target.value))}>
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
            await store.saveProvider(
              {
                name: newProvName.trim(),
                kind: newProvKind,
                baseUrl: newProvUrl.trim(),
                isLocal: newProvUrl.includes('127.0.0.1') || newProvUrl.includes('localhost'),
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
