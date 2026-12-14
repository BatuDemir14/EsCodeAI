import React, { useEffect, useState } from 'react';
import { completionApi } from '../../../services/completionApi';
import { shortcutLabel } from '../../../shared/helpers/platform';
import type { InlineCompletionUsage } from '../../../types/completion';
import { useSettingsStore } from '../../settings/store';
import type { SettingsSectionProps } from '../../settings/types';
import { DEFAULT_DEBOUNCE_MS } from '../inlineCompletion/controller';

const SEPARATOR = '::';

export function formatCompletionUsage(usage: InlineCompletionUsage): string {
  const tokens = usage.promptTokens + usage.completionTokens;
  const cost = usage.estimatedCostUsd > 0 ? ` · tahmini $${usage.estimatedCostUsd.toFixed(4)}` : '';
  const unpriced = usage.unpricedCalls > 0 ? ` (${usage.unpricedCalls} çağrının fiyatı bilinmiyor)` : '';
  return `${usage.requests} istek · ${tokens} token${cost}${unpriced}`;
}

/** Inline completion: on/off (off by default), a separate model, the typing pause and this run's usage. */
export const InlineCompletionSettings: React.FC<SettingsSectionProps> = ({ draft, updateSetting }) => {
  const providers = useSettingsStore((s) => s.providers);
  const [usage, setUsage] = useState<InlineCompletionUsage | null>(null);
  const selected = draft.inlineCompletionModelId
    ? `${draft.inlineCompletionProviderId ?? ''}${SEPARATOR}${draft.inlineCompletionModelId}`
    : '';

  useEffect(() => {
    let alive = true;
    completionApi
      .getCompletionUsage()
      .then((u) => {
        if (alive) setUsage(u);
      })
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, []);

  return (
    <>
      <div className="setting-row">
        <div>
          <strong>Satır İçi Kod Tamamlama</strong>
          <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
            Yazmaya ara verdiğinizde imlecin çevresindeki kod (önceki 150, sonraki 50 satır ve açık sekmelerden kısa
            parçalar) tamamlama modeline gönderilir; öneri soluk metin olarak görünür. Tab ile kabul, Esc ile reddet,{' '}
            {shortcutLabel('Ctrl')}+→ ile kelime kelime kabul. .env ve anahtar dosyaları hiç gönderilmez.
          </div>
        </div>
        <input
          type="checkbox"
          aria-label="Satır içi kod tamamlama"
          checked={draft.inlineCompletionEnabled ?? false}
          onChange={(e) => updateSetting('inlineCompletionEnabled', e.target.checked)}
        />
      </div>

      <div className="setting-row">
        <div>
          <strong>Tamamlama Modeli</strong>
          <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
            Sohbet modelinden ayrı seçilebilir; hızlı ve küçük bir model önerilir. Ücretli bir model her duraksamada
            ücretlendirilir.
          </div>
        </div>
        <select
          className="select-field"
          aria-label="Tamamlama modeli"
          value={selected}
          onChange={async (e) => {
            const [providerId, ...model] = e.target.value.split(SEPARATOR);
            const modelId = model.join(SEPARATOR);
            await updateSetting('inlineCompletionProviderId', modelId ? providerId : null);
            await updateSetting('inlineCompletionModelId', modelId || null);
          }}
        >
          <option value="">Varsayılan sohbet modeli</option>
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

      <div className="setting-row">
        <div>
          <strong>Bekleme Süresi (ms)</strong>
          <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
            Son tuş vuruşundan sonra istek atılmadan önce beklenen süre.
            {usage && <div>Bu oturumdaki tamamlama kullanımı: {formatCompletionUsage(usage)}</div>}
          </div>
        </div>
        <input
          className="input-field"
          type="number"
          aria-label="Tamamlama bekleme süresi"
          min={100}
          max={2000}
          step={50}
          style={{ width: 80 }}
          value={draft.inlineCompletionDebounceMs ?? DEFAULT_DEBOUNCE_MS}
          onChange={(e) =>
            updateSetting(
              'inlineCompletionDebounceMs',
              Math.min(2000, Math.max(100, Number(e.target.value) || DEFAULT_DEBOUNCE_MS))
            )
          }
        />
      </div>
    </>
  );
};
