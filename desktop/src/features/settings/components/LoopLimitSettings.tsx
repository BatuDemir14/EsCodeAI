import React from 'react';
import type { AppSettings } from '../../../types/api';
import type { SettingsSectionProps } from '../types';

type LimitKey =
  | 'maxModelRoundsPerTurn'
  | 'maxToolCallsPerTurn'
  | 'maxRepeatedToolCalls'
  | 'maxNoProgressRounds'
  | 'maxDeniedToolCalls';

interface LimitField {
  key: LimitKey;
  label: string;
  help: string;
  min: number;
  max: number;
  fallback: number;
}

/** Same ranges and defaults as TurnLimits in the backend, which clamps whatever is stored. */
export const LOOP_LIMIT_FIELDS: LimitField[] = [
  {
    key: 'maxModelRoundsPerTurn',
    label: 'Tur Başına En Fazla Model Adımı',
    help: 'Bir turda modele en fazla kaç kez gidilebileceği. Sınıra ulaşıldığında tur açıklamayla durdurulur.',
    min: 1,
    max: 500,
    fallback: 120
  },
  {
    key: 'maxToolCallsPerTurn',
    label: 'Tur Başına En Fazla Araç Çağrısı',
    help: 'Bir turda çalıştırılabilecek toplam araç çağrısı sayısı.',
    min: 1,
    max: 5000,
    fallback: 300
  },
  {
    key: 'maxRepeatedToolCalls',
    label: 'Aynı Araç Çağrısı Tekrar Sınırı',
    help: 'Aynı araç aynı parametrelerle bu kadar kez çağrılırsa (art arda veya dönüşümlü) tur durdurulur.',
    min: 2,
    max: 20,
    fallback: 3
  },
  {
    key: 'maxNoProgressRounds',
    label: 'İlerlemesiz Tur Sınırı',
    help: 'Art arda bu kadar araç turunda yeni bir sonuç çıkmazsa tur durdurulur.',
    min: 2,
    max: 50,
    fallback: 5
  },
  {
    key: 'maxDeniedToolCalls',
    label: 'Reddedilen Araç Çağrısı Sınırı',
    help: 'Bir turda kipin izin vermediği bu kadar araç çağrısı yapılırsa tur durdurulur (örn. Plan kipinde dosya yazma).',
    min: 1,
    max: 100,
    fallback: 8
  }
];

function clamp(field: LimitField, raw: string): number {
  const value = Math.trunc(Number(raw));
  if (!Number.isFinite(value) || raw.trim() === '') return field.fallback;
  return Math.min(field.max, Math.max(field.min, value));
}

/** Loop protection limits of an agent turn (all modes). */
export const LoopLimitSettings: React.FC<SettingsSectionProps> = ({ draft, updateSetting }) => (
  <>
    {LOOP_LIMIT_FIELDS.map((field) => (
      <div className="setting-row" key={field.key}>
        <div>
          <strong>{field.label}</strong>
          <div style={{ fontSize: 12, color: 'var(--text-secondary)' }}>
            {field.help} Varsayılan: {field.fallback}.
          </div>
        </div>
        <input
          className="input-field"
          type="number"
          aria-label={field.label}
          min={field.min}
          max={field.max}
          style={{ width: 80 }}
          value={(draft[field.key] as AppSettings[LimitKey] | undefined) ?? field.fallback}
          onChange={(e) => updateSetting(field.key, clamp(field, e.target.value))}
        />
      </div>
    ))}
  </>
);
