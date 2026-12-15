import React, { useState } from 'react';
import { CheckCircle2, KeyRound, RefreshCw, Trash2 } from 'lucide-react';
import type { ProviderViewDto } from '../../../types/api';
import { useSettingsStore } from '../store';
import {
  PROVIDER_KIND_LCW_GPT,
  PROVIDER_KINDS,
  providerKindLabel,
  providerKindOption,
  withProviderKindHint
} from '../providerKindLabel';
import { ModelChip } from './ModelChip';
import { ModelLimitsEditor } from './ModelLimitsEditor';
import { ModelPriceEditor } from './ModelPriceEditor';
import { ProviderOptions } from './ProviderOptions';

export const ProviderCard: React.FC<{ provider: ProviderViewDto }> = ({ provider: p }) => {
  const store = useSettingsStore.getState();
  const [apiKey, setApiKey] = useState('');
  const [modelAdd, setModelAdd] = useState('');
  const [testResult, setTestResult] = useState('');
  const [busy, setBusy] = useState(false);

  return (
    <div className="setting-card">
      <div className="setting-row">
        <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
          <strong>{p.name}</strong>
          <span className="chip" data-testid="provider-kind-chip">
            {providerKindLabel(p.kind)}
          </span>
          {p.isLocal && (
            <span className="chip" style={{ color: 'var(--success)' }}>
              Local
            </span>
          )}
        </div>
        <div style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
          <label style={{ display: 'flex', alignItems: 'center', gap: 4, fontSize: 12 }}>
            API Türü
            <select
              className="input-field"
              style={{ padding: '2px 6px', fontSize: 11.5 }}
              aria-label="API Türü"
              value={p.kind}
              onChange={(e) => store.saveProvider({ ...p, kind: Number(e.target.value) }, null)}
            >
              {PROVIDER_KINDS.map((k) => (
                <option key={k.value} value={k.value}>
                  {k.label}
                </option>
              ))}
            </select>
          </label>
          <label style={{ display: 'flex', alignItems: 'center', gap: 4, fontSize: 12 }}>
            <input
              type="checkbox"
              checked={p.isEnabled}
              onChange={(e) => store.saveProvider({ ...p, isEnabled: e.target.checked }, null)}
            />
            Enabled
          </label>
          <button
            className="icon-btn"
            title="Delete provider"
            aria-label="Delete provider"
            onClick={() => store.deleteProvider(p.id)}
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
                store.saveProvider({ ...p, baseUrl: e.target.value }, null);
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
                store.saveProvider({ ...p, defaultModel: e.target.value }, null);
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
          placeholder={
            p.hasApiKey
              ? `Stored Encrypted (${p.maskedApiKey}) — enter new key to replace`
              : p.kind === PROVIDER_KIND_LCW_GPT
                ? providerKindOption(p.kind).keyPlaceholder
                : 'API Key (not required for local LM Studio)'
          }
          value={apiKey}
          onChange={(e) => setApiKey(e.target.value)}
        />
        <button
          className="btn"
          onClick={async () => {
            await store.saveProvider(p as unknown as Record<string, unknown>, apiKey);
            setApiKey('');
            setTestResult('API key encrypted & saved via DPAPI.');
          }}
        >
          Save Key
        </button>
        <button
          className="btn"
          disabled={busy}
          onClick={async () => {
            setBusy(true);
            try {
              const updated = await store.discoverModels(p.id);
              setTestResult(
                `Discovered ${updated.models.length} model(s): ${updated.models.map((m) => m.id).join(', ')}`
              );
            } catch (err: unknown) {
              setTestResult(withProviderKindHint(p.kind, String(err)));
            } finally {
              setBusy(false);
            }
          }}
        >
          <RefreshCw size={12} /> Fetch Models
        </button>
        <button
          className="btn btn-primary"
          disabled={busy}
          onClick={async () => {
            setBusy(true);
            try {
              const res = await store.testProvider(p.id, p.defaultModel);
              const message = res.success ? res.message : withProviderKindHint(p.kind, res.message);
              setTestResult(`${res.success ? '✓' : '✕'} ${message} (${res.latencyMs}ms)`);
            } finally {
              setBusy(false);
            }
          }}
        >
          <CheckCircle2 size={12} /> Test Connection
        </button>
      </div>

      {testResult && (
        <div
          style={{
            fontSize: 12,
            whiteSpace: 'pre-wrap',
            color: testResult.startsWith('✕') || testResult.includes('Error') ? 'var(--danger)' : 'var(--success)'
          }}
        >
          {testResult}
        </div>
      )}

      {/* Registered Models List + Manual Add */}
      <div style={{ display: 'flex', gap: 5, flexWrap: 'wrap', alignItems: 'center' }}>
        {p.models.map((m) => (
          <ModelChip
            key={m.id}
            model={m}
            onRemove={() => store.saveProvider({ ...p, models: p.models.filter((x) => x.id !== m.id) }, null)}
            onClearUnavailable={() =>
              store.saveProvider(
                {
                  ...p,
                  models: p.models.map((x) =>
                    x.id === m.id ? { ...x, isUnavailable: false, unavailableReason: null } : x
                  )
                },
                null
              )
            }
          />
        ))}
        <input
          className="input-field"
          style={{ width: 190, padding: '2px 7px', fontSize: 11.5 }}
          placeholder="+ Add model ID..."
          value={modelAdd}
          onChange={(e) => setModelAdd(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Enter' && modelAdd.trim()) {
              const mid = modelAdd.trim();
              store.saveProvider(
                {
                  ...p,
                  defaultModel: p.defaultModel || mid,
                  models: [
                    ...p.models.filter((x) => x.id !== mid),
                    {
                      id: mid,
                      displayName: mid,
                      providerId: p.id,
                      contextWindow: 32768,
                      maxOutputTokens: 4096,
                      supportsTools: true,
                      supportsStreaming: true
                    }
                  ]
                },
                null
              );
              setModelAdd('');
            }
          }}
        />
      </div>

      <ProviderOptions provider={p} />
      <ModelLimitsEditor provider={p} />
      <ModelPriceEditor provider={p} />
    </div>
  );
};
