import { describe, expect, it } from 'vitest';
import { buildOutgoingPrompt, clampComposerHeight, mergePromptInsert } from './composerText';

describe('buildOutgoingPrompt', () => {
  it('returns null for an empty draft without images', () => {
    expect(buildOutgoingPrompt('   \n ', [])).toBeNull();
  });

  it('trims the prompt and appends the attached image names', () => {
    const images = [{ id: '1', name: 'a.png', dataUrl: 'data:' }];
    expect(buildOutgoingPrompt('  bak  ', images)).toBe('bak\n\n[Ekli Görsel(ler): a.png]');
    expect(buildOutgoingPrompt('', images)).toBe('[Ekli Görsel(ler): a.png]');
  });
});

describe('mergePromptInsert', () => {
  it('turns a plain word into a slash command', () => {
    expect(mergePromptInsert('', 'review')).toBe('/review ');
  });

  it('keeps @mentions and code blocks as they are and joins them to the draft', () => {
    expect(mergePromptInsert('fix', '@src/a.ts')).toBe('fix @src/a.ts');
    expect(mergePromptInsert('fix', '```ts\nx\n```')).toBe('fix\n```ts\nx\n```');
  });
});

describe('clampComposerHeight', () => {
  it('keeps the height between 52 and 340 px', () => {
    expect(clampComposerHeight(10)).toBe(52);
    expect(clampComposerHeight(200)).toBe(200);
    expect(clampComposerHeight(999)).toBe(340);
  });
});
