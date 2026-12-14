import React, { useState } from 'react';
import type { ProviderViewDto } from '../../../types/api';
import { formatTokens, LIMIT_FIELDS, parseTokenLimit, withDefaultLimits, withModelLimit } from '../modelLimits';
import { useSettingsStore } from '../store';

/**
 * Per-model context window and output cap. The backend fills in documented limits of known models; a value
 * typed here wins over them (and is marked as set by the user).
 */
export const ModelLimitsEditor: React.FC<{ provider: ProviderViewDto }> = ({ provider: p }) => {
  const [open, setOpen] = useState(false);
  const [invalid, setInvalid] = useState('');
  if (p.models.length === 0) return null;

  const save = (models: ProviderViewDto['models']) =>
    void useSettingsStore.getState().saveProvider({ ...p, models }, null);

  return (
    <div>
      <button className="btn" aria-expanded={open} onClick={() => setOpen((v) => !v)}>
        Bağlam penceresi ve çıktı sınırı (token)
      </button>
      {open && (
        <div style={{ display: 'grid', gap: 6, marginTop: 6 }}>
          <div style={{ fontSize: 11, color: 'var(--text-muted)' }}>
            Giriş bütçesi ve sohbet özetleme bu pencereye göre hesaplanır. Bilinen modellerde (Gemini, Claude, GPT)
            resmi belgelerdeki değerler kullanılır; bilinmeyen modelde varsayılan {formatTokens(32768)} token kalır.
            Buraya girdiğiniz değer her zaman önceliklidir.
          </div>
          {p.models.map((m) => (
            <div key={m.id} style={{ display: 'flex', gap: 6, alignItems: 'center', flexWrap: 'wrap' }}>
              <span className="chip" style={{ minWidth: 150 }}>
                {m.id}
              </span>
              {LIMIT_FIELDS.map(({ field, label, min }) => (
                <input
                  key={`${field}:${m[field]}`}
                  className="input-field"
                  style={{
                    width: 128,
                    padding: '2px 7px',
                    fontSize: 11.5,
                    borderColor: invalid === `${m.id}:${field}` ? 'var(--danger)' : undefined
                  }}
                  inputMode="numeric"
                  title={`${label} (token, en az ${min})`}
                  aria-label={`${m.id} ${label} (token)`}
                  aria-invalid={invalid === `${m.id}:${field}`}
                  defaultValue={String(m[field])}
                  onBlur={(e) => {
                    const value = parseTokenLimit(e.target.value, min);
                    if (value === undefined) {
                      setInvalid(`${m.id}:${field}`);
                      return;
                    }
                    setInvalid('');
                    if (value !== m[field]) save(withModelLimit(p.models, m.id, field, value));
                  }}
                />
              ))}
              <span style={{ fontSize: 11, color: 'var(--text-muted)' }}>
                {m.limitsUserSet ? 'sizin değeriniz' : 'otomatik'}
              </span>
              {m.limitsUserSet && (
                <button className="btn" onClick={() => save(withDefaultLimits(p.models, m.id))}>
                  Otomatiğe dön
                </button>
              )}
            </div>
          ))}
        </div>
      )}
    </div>
  );
};
