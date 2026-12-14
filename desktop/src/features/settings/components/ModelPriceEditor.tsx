import React, { useState } from 'react';
import type { ProviderViewDto } from '../../../types/api';
import { parsePrice, PRICE_FIELDS, withModelPrice, type PriceField } from '../modelPrices';
import { useLayoutStore } from '../../../app/layoutStore';
import { useSettingsStore } from '../store';

/** Per-model prices (USD per million tokens) used for the session cost estimate in the chat header. */
export const ModelPriceEditor: React.FC<{ provider: ProviderViewDto }> = ({ provider: p }) => {
  // Opened from the chat header's "Fiyat tanımlı değil" link: start expanded.
  const [open, setOpen] = useState(() => useLayoutStore.getState().settingsFocus === 'prices');
  const [invalid, setInvalid] = useState('');
  if (p.models.length === 0) return null;

  const save = (modelId: string, field: PriceField, text: string) => {
    const key = `${modelId}:${field}`;
    const price = parsePrice(text);
    if (price === undefined) {
      setInvalid(key);
      return;
    }
    if (invalid === key) setInvalid('');
    const current = p.models.find((m) => m.id === modelId)?.[field] ?? null;
    if (current === price) return;
    void useSettingsStore
      .getState()
      .saveProvider({ ...p, models: withModelPrice(p.models, modelId, field, price) }, null);
  };

  return (
    <div id={`model-prices-${p.id}`}>
      <button className="btn" aria-expanded={open} onClick={() => setOpen((v) => !v)}>
        Model fiyatları (USD / 1M token)
      </button>
      {open && (
        <div style={{ display: 'grid', gap: 6, marginTop: 6 }}>
          <div style={{ fontSize: 11, color: 'var(--text-muted)' }}>
            Sohbet başlığındaki maliyet tahmini bu fiyatlarla hesaplanır. Giriş ve çıkış fiyatı boşsa
            {p.kind === 1 || p.baseUrl.includes('generativelanguage.googleapis.com')
              ? ' modelin yerleşik liste fiyatı (varsa) kullanılır; bilinmeyen modelde'
              : ''}{' '}
            yalnızca token sayısı gösterilir. Fiyatlar değişir; sağlayıcının güncel fiyat sayfasını kontrol edin.
          </div>
          {p.models.map((m) => (
            <div key={m.id} style={{ display: 'flex', gap: 6, alignItems: 'center', flexWrap: 'wrap' }}>
              <span className="chip" style={{ minWidth: 150 }}>
                {m.id}
              </span>
              {PRICE_FIELDS.map(({ field, label }) => (
                <input
                  key={`${field}:${m[field] ?? ''}`}
                  className="input-field"
                  style={{
                    width: 128,
                    padding: '2px 7px',
                    fontSize: 11.5,
                    borderColor: invalid === `${m.id}:${field}` ? 'var(--danger)' : undefined
                  }}
                  inputMode="decimal"
                  placeholder={label}
                  title={`${label} fiyatı — USD / 1M token (boş = bilinmiyor)`}
                  aria-label={`${m.id} ${label} fiyatı (USD / 1M token)`}
                  aria-invalid={invalid === `${m.id}:${field}`}
                  defaultValue={m[field] ?? ''}
                  onBlur={(e) => save(m.id, field, e.target.value)}
                />
              ))}
            </div>
          ))}
        </div>
      )}
    </div>
  );
};
