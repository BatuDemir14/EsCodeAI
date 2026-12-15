import React, { useState } from 'react';
import { X } from 'lucide-react';
import type { SettingsSectionProps } from '../types';
import { CompactionSettings } from './CompactionSettings';
import { LlmTimeoutSettings } from './LlmTimeoutSettings';
import { TraceSettings } from './TraceSettings';
import { LoopLimitSettings } from './LoopLimitSettings';
import { PermissionModeSettings } from './PermissionModeSettings';
import { WebFetchDomainSettings } from './WebFetchDomainSettings';

export const AgentsSecuritySection: React.FC<SettingsSectionProps> = ({ draft, updateSetting }) => {
  const [allowlistPrefixInput, setAllowlistPrefixInput] = useState('');

  return (
    <div className="setting-card">
      <div className="setting-row">
        <div>
          <strong>Allow Agent File Creation & Modification</strong>
          <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
            Enforced directly in <code>DefaultDenyToolBroker</code>. Turning this off blocks <code>write_file</code> and{' '}
            <code>edit_file</code> across all modes.
          </div>
        </div>
        <input
          type="checkbox"
          checked={draft.allowAgentFileWrite}
          onChange={(e) => updateSetting('allowAgentFileWrite', e.target.checked)}
        />
      </div>

      <div className="setting-row">
        <div>
          <strong>Allow Agent Terminal Execution</strong>
          <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
            Enforced directly in <code>DefaultDenyToolBroker</code>. Turning this off blocks <code>run_terminal</code>{' '}
            immediately.
          </div>
        </div>
        <input
          type="checkbox"
          checked={draft.allowAgentTerminal}
          onChange={(e) => updateSetting('allowAgentTerminal', e.target.checked)}
        />
      </div>

      <PermissionModeSettings draft={draft} updateSetting={updateSetting} />

      <div className="setting-row">
        <div>
          <strong>Terminal Komutu Onay Politikası (Approval Gate)</strong>
          <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
            &ldquo;Sor&rdquo; ve &ldquo;Düzenlemeleri kabul et&rdquo; kiplerinde agent veya otomatik doğrulayıcı
            terminalde paket kurma, derleme ve test komutu çalıştırmadan önce chat üzerinden onay alınmasını kontrol
            eder. Otomatik kipte bilinen derleme/test komutları sormadan çalışır.
          </div>
        </div>
        <select
          className="select-field"
          value={draft.terminalApprovalPolicy || 'ask'}
          onChange={(e) => updateSetting('terminalApprovalPolicy', e.target.value as 'ask' | 'auto_build' | 'auto_all')}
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
            Onay politikası &ldquo;Onay İste&rdquo; modundayken bile soru sormadan doğrudan çalıştırılacak güvenilir
            komut ön ekleri (örn. <code>npm run build</code>, <code>dotnet test</code>).
          </div>
        </div>
        <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap', alignItems: 'center' }}>
          {(draft.commandAllowlist ?? []).map((prefix) => (
            <span key={prefix} className="chip" style={{ display: 'inline-flex', alignItems: 'center', gap: 5 }}>
              <code>{prefix}</code>
              <X
                size={11}
                style={{ cursor: 'pointer' }}
                onClick={() =>
                  updateSetting(
                    'commandAllowlist',
                    (draft.commandAllowlist ?? []).filter((p) => p !== prefix)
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
                const current = draft.commandAllowlist ?? [];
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
          <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
            Initial model round budget of a turn. Extended while the agent is still writing files, up to the round limit
            below; read-only modes (Plan, Ask) stop at this budget and answer with what they found.
          </div>
        </div>
        <input
          className="input-field"
          type="number"
          min={4}
          max={40}
          style={{ width: 80 }}
          value={draft.maxToolIterations}
          onChange={(e) => updateSetting('maxToolIterations', Number(e.target.value))}
        />
      </div>

      <div className="setting-row">
        <div>
          <strong>Max Output Tokens</strong>
          <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
            Generous token budget (recommended 4096+ for reasoning models like Gemma 4).
          </div>
        </div>
        <input
          className="input-field"
          type="number"
          min={256}
          max={32768}
          style={{ width: 100 }}
          value={draft.defaultMaxTokens}
          onChange={(e) => updateSetting('defaultMaxTokens', Number(e.target.value))}
        />
      </div>

      <LoopLimitSettings draft={draft} updateSetting={updateSetting} />

      <LlmTimeoutSettings draft={draft} updateSetting={updateSetting} />

      <CompactionSettings draft={draft} updateSetting={updateSetting} />

      <WebFetchDomainSettings draft={draft} updateSetting={updateSetting} />

      <TraceSettings draft={draft} updateSetting={updateSetting} />
    </div>
  );
};
