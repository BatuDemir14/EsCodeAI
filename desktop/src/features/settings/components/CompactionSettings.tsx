import React from 'react';
import { useSettingsStore } from '../store';
import type { SettingsSectionProps } from '../types';

const SEPARATOR = '::';

/** Settings for summarising long chats: on/off, the threshold and an optional (cheaper) summary model. */
export const CompactionSettings: React.FC<SettingsSectionProps> = ({ draft, updateSetting }) => {
  const providers = useSettingsStore((s) => s.providers);
  const selected = draft.compactionModelId
    ? `${draft.compactionProviderId ?? ''}${SEPARATOR}${draft.compactionModelId}`
    : '';

  return (
    <>
      <div className="setting-row">
        <div>
          <strong>Uzun Sohbetleri Otomatik Özetle</strong>
          <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
            Bağlam dolduğunda en eski mesajlar modelle özetlenir. Mesajlar silinmez ve sohbette görünmeye devam eder;
            modele yalnızca özet gönderilir. Kapalıyken eski mesajlar yalnızca kırpılır.
          </div>
        </div>
        <input
          type="checkbox"
          aria-label="Uzun sohbetleri otomatik özetle"
          checked={draft.autoCompactEnabled ?? true}
          onChange={(e) => updateSetting('autoCompactEnabled', e.target.checked)}
        />
      </div>

      <div className="setting-row">
        <div>
          <strong>Özetleme Eşiği (%)</strong>
          <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
            Modelin giriş bütçesinin bu oranı aşıldığında yeni tur başlamadan önce özetleme yapılır.
          </div>
        </div>
        <input
          className="input-field"
          type="number"
          aria-label="Özetleme eşiği"
          min={10}
          max={100}
          style={{ width: 80 }}
          value={draft.compactionThresholdPercent ?? 80}
          onChange={(e) =>
            updateSetting('compactionThresholdPercent', Math.min(100, Math.max(10, Number(e.target.value) || 80)))
          }
        />
      </div>

      <div className="setting-row">
        <div>
          <strong>Özetleme Modeli</strong>
          <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
            Özeti yazan model. Daha ucuz bir model seçilebilir; özet çağrısının token ve maliyeti sohbet toplamına
            eklenir.
          </div>
        </div>
        <select
          className="select-field"
          aria-label="Özetleme modeli"
          value={selected}
          onChange={async (e) => {
            const [providerId, ...model] = e.target.value.split(SEPARATOR);
            const modelId = model.join(SEPARATOR);
            await updateSetting('compactionProviderId', modelId ? providerId : null);
            await updateSetting('compactionModelId', modelId || null);
          }}
        >
          <option value="">Oturumun modeli (varsayılan)</option>
          {providers
            .filter((p) => p.isEnabled)
            .flatMap((p) =>
              p.models.map((m) => (
                <option key={`${p.id}${SEPARATOR}${m.id}`} value={`${p.id}${SEPARATOR}${m.id}`}>
                  {p.name} · {m.displayName || m.id}
                </option>
              ))
            )}
        </select>
      </div>
    </>
  );
};
