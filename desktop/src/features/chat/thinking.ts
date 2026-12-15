import { readJson, writeJson } from '../../shared/helpers/storage';
import type { ThinkingLevel } from './types';

export const THINKING_LEVEL_STORAGE_KEY = 'escode.thinkingLevel.v1';
export const THINKING_LEVELS: readonly ThinkingLevel[] = ['off', 'low', 'medium', 'high'];
/** Off keeps the request exactly as it was before the selector was wired to the backend. */
export const DEFAULT_THINKING_LEVEL: ThinkingLevel = 'off';

export function isThinkingLevel(value: unknown): value is ThinkingLevel {
  return typeof value === 'string' && (THINKING_LEVELS as readonly string[]).includes(value);
}

export function readThinkingLevel(): ThinkingLevel {
  const stored = readJson<unknown>(THINKING_LEVEL_STORAGE_KEY, null);
  return isThinkingLevel(stored) ? stored : DEFAULT_THINKING_LEVEL;
}

export function writeThinkingLevel(level: ThinkingLevel): void {
  writeJson(THINKING_LEVEL_STORAGE_KEY, level);
}

export function thinkingModelKey(providerId: string, modelId: string): string {
  return `${providerId}::${modelId}`;
}

/** The level that is actually sent: always 'off' for a model known to reject the thinking parameter. */
export function effectiveThinkingLevel(
  selected: ThinkingLevel,
  unsupportedModels: readonly string[],
  modelKey: string
): ThinkingLevel {
  return unsupportedModels.includes(modelKey) ? 'off' : selected;
}
