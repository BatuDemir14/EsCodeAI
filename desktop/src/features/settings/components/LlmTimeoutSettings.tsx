import React from 'react';
import type { SettingsSectionProps } from '../types';

export const FIRST_BYTE_TIMEOUT = { min: 15, max: 600, fallback: 120 } as const;

/** Clamps a typed value to 15-600 s; empty or invalid text gives the 120 s default (same as the backend). */
export function clampFirstByteTimeout(raw: string): number {
  const value = Math.trunc(Number(raw));
  if (raw.trim() === '' || !Number.isFinite(value)) return FIRST_BYTE_TIMEOUT.fallback;
  return Math.min(FIRST_BYTE_TIMEOUT.max, Math.max(FIRST_BYTE_TIMEOUT.min, value));
}

/** How long a model call may wait for the provider's first byte before it fails. */
export const LlmTimeoutSettings: React.FC<SettingsSectionProps> = ({ draft, updateSetting }) => (
  <div className="setting-row">
    <div>
      <strong>Model Yanıtı Bekleme Süresi (sn)</strong>
      <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
        Sağlayıcı bu süre içinde yanıt vermeye başlamazsa çağrı ağ hatasıyla biter. Düşünme seviyesi seçili turlarda
        süre düşük için 1,5, orta için 2, yüksek için 3 katına çıkar (en fazla 600 sn). Aralık 15–600, varsayılan:{' '}
        {FIRST_BYTE_TIMEOUT.fallback}.
      </div>
    </div>
    <input
      className="input-field"
      type="number"
      aria-label="Model Yanıtı Bekleme Süresi (sn)"
      min={FIRST_BYTE_TIMEOUT.min}
      max={FIRST_BYTE_TIMEOUT.max}
      style={{ width: 80 }}
      value={draft.llmFirstByteTimeoutSeconds ?? FIRST_BYTE_TIMEOUT.fallback}
      onChange={(e) => void updateSetting('llmFirstByteTimeoutSeconds', clampFirstByteTimeout(e.target.value))}
    />
  </div>
);
