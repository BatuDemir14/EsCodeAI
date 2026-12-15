import type { LlmModelInfo } from '../../types/api';

export type PriceField =
  'inputPricePerMTok' | 'outputPricePerMTok' | 'cachedInputPricePerMTok' | 'cacheWriteInputPricePerMTok';

export const PRICE_FIELDS: readonly { field: PriceField; label: string }[] = [
  { field: 'inputPricePerMTok', label: 'Giriş' },
  { field: 'outputPricePerMTok', label: 'Çıkış' },
  { field: 'cachedInputPricePerMTok', label: 'Önbellekten okuma' },
  { field: 'cacheWriteInputPricePerMTok', label: 'Önbelleğe yazma' }
];

/**
 * Parses a price typed by the user (USD per million tokens). Empty text means "price unknown" (null);
 * anything that is not a non-negative number is rejected (undefined). A decimal comma is accepted.
 */
export function parsePrice(text: string): number | null | undefined {
  const trimmed = text.trim();
  if (trimmed === '') return null;
  if (!/^\d+([.,]\d+)?$/.test(trimmed)) return undefined;
  const value = Number(trimmed.replace(',', '.'));
  return Number.isFinite(value) ? value : undefined;
}

/** Returns the model list with one price of one model replaced. */
export function withModelPrice(
  models: readonly LlmModelInfo[],
  modelId: string,
  field: PriceField,
  price: number | null
): LlmModelInfo[] {
  return models.map((m) => (m.id === modelId ? { ...m, [field]: price } : m));
}
