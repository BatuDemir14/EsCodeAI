import React from 'react';
import { PERMISSION_MODE_HINT, PERMISSION_MODE_LABEL, normalizePermissionMode } from '../../chat/permissionModes';
import type { PermissionMode } from '../../../types/permissions';
import { useSettingsStore } from '../store';
import type { SettingsSectionProps } from '../types';

const SEPARATOR = '::';
const MODES: PermissionMode[] = ['ask', 'accept_edits', 'auto'];

/** Permission modes (issue #55): the mode new chats start in and the optional evaluator model of Auto mode. */
export const PermissionModeSettings: React.FC<SettingsSectionProps> = ({ draft, updateSetting }) => {
  const providers = useSettingsStore((s) => s.providers);
  const mode = normalizePermissionMode(draft.defaultPermissionMode);
  const selectedEvaluator = draft.permissionEvaluatorModelId
    ? `${draft.permissionEvaluatorProviderId ?? ''}${SEPARATOR}${draft.permissionEvaluatorModelId}`
    : '';

  return (
    <>
      <div className="setting-row">
        <div>
          <strong>Varsayılan İzin Kipi</strong>
          <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
            Yeni sohbetler bu kiple başlar; her sohbetin kipi yazma kutusundan (Shift+Tab) değiştirilir ve sohbetle
            saklanır. {PERMISSION_MODE_HINT[mode]}
          </div>
        </div>
        <select
          className="select-field"
          aria-label="Varsayılan izin kipi"
          value={mode}
          onChange={(e) => updateSetting('defaultPermissionMode', e.target.value as PermissionMode)}
        >
          {MODES.map((m) => (
            <option key={m} value={m}>
              {PERMISSION_MODE_LABEL[m]}
            </option>
          ))}
        </select>
      </div>

      <div className="setting-row">
        <div>
          <strong>Otomatik Kip Değerlendirici Modeli</strong>
          <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
            Otomatik kipte, yalnızca politika gereği sorulan eylemleri (ör. bilinmeyen terminal komutu, MCP aracı, web
            adresi) bu model kullanıcının isteğiyle birlikte değerlendirir. Seçilmezse, hata verirse ya da zaman aşımına
            uğrarsa eylem sorulur. Silme, korumalı dosyalar ve çalışma alanı dışı her zaman sorulur.
          </div>
        </div>
        <select
          className="select-field"
          aria-label="Değerlendirici modeli"
          value={selectedEvaluator}
          onChange={async (e) => {
            const [providerId, ...model] = e.target.value.split(SEPARATOR);
            const modelId = model.join(SEPARATOR);
            await updateSetting('permissionEvaluatorProviderId', modelId ? providerId : null);
            await updateSetting('permissionEvaluatorModelId', modelId || null);
          }}
        >
          <option value="">Değerlendirici yok (her zaman sor)</option>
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
          <strong>Değerlendirici Zaman Aşımı (sn)</strong>
          <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
            Değerlendirici bu sürede yanıt vermezse eylem sorulur (1-30, varsayılan 10).
          </div>
        </div>
        <input
          className="input-field"
          type="number"
          aria-label="Değerlendirici zaman aşımı"
          min={1}
          max={30}
          style={{ width: 80 }}
          value={draft.permissionEvaluatorTimeoutSeconds ?? 10}
          onChange={(e) =>
            updateSetting('permissionEvaluatorTimeoutSeconds', Math.min(30, Math.max(1, Number(e.target.value) || 10)))
          }
        />
      </div>
    </>
  );
};
