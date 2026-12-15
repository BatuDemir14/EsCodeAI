import type { PermissionMode } from '../../types/permissions';
import { useSettingsStore } from '../settings/store';

/** What the composer's permission picker shows: a permission mode, or the read-only Plan work mode. */
export type PermissionPickerValue = PermissionMode | 'plan';

/** Shift+Tab order, as in Claude Code: Sor → Düzenlemeleri kabul et → Otomatik → Plan → Sor. */
export const PERMISSION_PICKER_ORDER: readonly PermissionPickerValue[] = ['ask', 'accept_edits', 'auto', 'plan'];

export const PERMISSION_MODE_LABEL: Record<PermissionPickerValue, string> = {
  ask: 'Sor',
  accept_edits: 'Düzenlemeleri kabul et',
  auto: 'Otomatik',
  plan: 'Plan'
};

export const PERMISSION_MODE_HINT: Record<PermissionPickerValue, string> = {
  ask: 'Dosya düzenlemeleri incelemeye düşer; terminal, MCP ve web eylemleri sorulur.',
  accept_edits:
    'Çalışma alanındaki dosya oluşturma ve hedefli düzenlemeler sormadan uygulanır; terminal ve dış eylemler sorulur.',
  auto: 'Ajan onay için durmaz: her eylem güvenlik değerlendiricisinden geçer, riskli olanlar yine sorulur. Silme, korumalı dosyalar ve çalışma alanı dışı her zaman sorulur.',
  plan: 'Salt okunur: ajan yalnızca okur ve plan yazar.'
};

/** Turkish names of the permission layer's verdicts and deciders in the turn trace. */
export const PERMISSION_VERDICT_LABEL: Record<string, string> = {
  allowed: 'izin verildi',
  asked: 'soruldu',
  refused: 'reddedildi'
};

export const PERMISSION_DECIDER_LABEL: Record<string, string> = {
  rules: 'kurallar',
  evaluator: 'değerlendirici',
  allowlist: 'izin listesi'
};

export function normalizePermissionMode(value: unknown): PermissionMode {
  return value === 'accept_edits' || value === 'auto' ? value : 'ask';
}

/** Mode a new chat session starts in: the settings default (Ayarlar > Agents & Security), else Sor. */
export function defaultPermissionMode(): PermissionMode {
  return normalizePermissionMode(useSettingsStore.getState().settings?.defaultPermissionMode);
}

/** The picker value for the current work mode and permission mode: Plan wins, since it is read-only. */
export function pickerValueFor(modeId: string, permissionMode: PermissionMode): PermissionPickerValue {
  return modeId === 'plan' ? 'plan' : permissionMode;
}

export function nextPickerValue(current: PermissionPickerValue): PermissionPickerValue {
  const index = PERMISSION_PICKER_ORDER.indexOf(current);
  return PERMISSION_PICKER_ORDER[(index + 1) % PERMISSION_PICKER_ORDER.length];
}
