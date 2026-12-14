import { beforeEach, describe, expect, it } from 'vitest';
import {
  DEFAULT_THINKING_LEVEL,
  effectiveThinkingLevel,
  readThinkingLevel,
  THINKING_LEVEL_STORAGE_KEY,
  thinkingModelKey,
  writeThinkingLevel
} from './thinking';

beforeEach(() => localStorage.clear());

describe('thinking level', () => {
  it('defaults to off, so an untouched selector leaves the request unchanged', () => {
    expect(DEFAULT_THINKING_LEVEL).toBe('off');
    expect(readThinkingLevel()).toBe('off');
  });

  it('remembers the chosen level and ignores a corrupted stored value', () => {
    writeThinkingLevel('high');
    expect(readThinkingLevel()).toBe('high');

    localStorage.setItem(THINKING_LEVEL_STORAGE_KEY, JSON.stringify('maximum'));
    expect(readThinkingLevel()).toBe('off');
  });

  it('sends off for a model that rejected the parameter, the selection for every other model', () => {
    const unsupported = [thinkingModelKey('local', 'gemma')];

    expect(effectiveThinkingLevel('high', unsupported, thinkingModelKey('local', 'gemma'))).toBe('off');
    expect(effectiveThinkingLevel('high', unsupported, thinkingModelKey('local', 'qwen'))).toBe('high');
    expect(effectiveThinkingLevel('low', [], thinkingModelKey('local', 'gemma'))).toBe('low');
  });
});
