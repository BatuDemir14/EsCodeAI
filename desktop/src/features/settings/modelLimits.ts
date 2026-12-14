import type { LlmModelInfo } from '../../types/api';

/** Window assumed for a model nobody told us about (same as the backend's KnownModelLimits). */
export const DEFAULT_CONTEXT_WINDOW = 32768;
export const DEFAULT_MAX_OUTPUT_TOKENS = 4096;

export type LimitField = 'contextWindow' | 'maxOutputTokens';

export const LIMIT_FIELDS: readonly { field: LimitField; label: string; min: number }[] = [
  { field: 'contextWindow', label: 'Bağlam penceresi', min: 1024 },
  { field: 'maxOutputTokens', label: 'En fazla çıktı', min: 128 }
];

/** Parses a token count typed by the user; anything but a whole number of at least `min` is rejected (undefined). */
export function parseTokenLimit(text: string, min: number): number | undefined {
  const trimmed = text.trim().replace(/[.,_\s]/g, '');
  if (!/^\d+$/.test(trimmed)) return undefined;
  const value = Number(trimmed);
  return Number.isSafeInteger(value) && value >= min ? value : undefined;
}

/** The model list with one limit of one model replaced and marked as set by the user. */
export function withModelLimit(
  models: readonly LlmModelInfo[],
  modelId: string,
  field: LimitField,
  value: number
): LlmModelInfo[] {
  return models.map((m) => (m.id === modelId ? { ...m, [field]: value, limitsUserSet: true } : m));
}

/**
 * The model list with one model's limits handed back to the backend: the generic defaults and no user mark, so
 * the documented limits of a known model are filled in again when the provider is saved.
 */
export function withDefaultLimits(models: readonly LlmModelInfo[], modelId: string): LlmModelInfo[] {
  return models.map((m) =>
    m.id === modelId
      ? {
          ...m,
          contextWindow: DEFAULT_CONTEXT_WINDOW,
          maxOutputTokens: DEFAULT_MAX_OUTPUT_TOKENS,
          limitsUserSet: false
        }
      : m
  );
}

/** "1048576" -> "1.048.576" (Turkish digit grouping). */
export function formatTokens(value: number): string {
  return value.toLocaleString('tr-TR');
}
