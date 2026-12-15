import React from 'react';
import type { ProviderViewDto } from '../../../types/api';
import { useSettingsStore } from '../store';

/** Fallback model for overloaded calls and the free-tier switch of one provider. */
export const ProviderOptions: React.FC<{ provider: ProviderViewDto }> = ({ provider: p }) => {
  const save = (patch: Partial<ProviderViewDto>) =>
    void useSettingsStore.getState().saveProvider({ ...p, ...patch }, null);

  return (
    <div style={{ display: 'flex', gap: 12, alignItems: 'center', flexWrap: 'wrap', fontSize: 12 }}>
      <label style={{ display: 'flex', gap: 6, alignItems: 'center' }}>
        Yoğunlukta yedek model
        <select
          className="input-field"
          style={{ padding: '2px 6px', fontSize: 11.5 }}
          aria-label="Yoğunlukta yedek model"
          title="Model 503 (yoğun) hatasını tekrar denemelerden sonra da verirse istek bir kez bu modelle yinelenir."
          value={p.fallbackModel ?? ''}
          onChange={(e) => save({ fallbackModel: e.target.value || null })}
        >
          <option value="">Kapalı</option>
          {p.models
            .filter((m) => !m.isUnavailable)
            .map((m) => (
              <option key={m.id} value={m.id}>
                {m.id}
              </option>
            ))}
        </select>
      </label>
      <label
        style={{ display: 'flex', gap: 4, alignItems: 'center' }}
        title="Ücretsiz katmanda maliyet 0 gösterilir; işaretli değilse liste fiyatı kullanılır."
      >
        <input
          type="checkbox"
          checked={p.isFreeTier ?? false}
          onChange={(e) => save({ isFreeTier: e.target.checked })}
        />
        Ücretsiz katman
      </label>
    </div>
  );
};
