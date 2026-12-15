import { act, renderHook } from '@testing-library/react';
import { useState } from 'react';
import { describe, expect, it } from 'vitest';
import { useTabDraft } from './useTabDraft';

describe('useTabDraft', () => {
  it('keeps the unsent text of each tab across switches', () => {
    const { result, rerender } = renderHook(
      ({ tab }) => {
        const [prompt, setPrompt] = useState('');
        useTabDraft(tab, prompt, setPrompt);
        return { prompt, setPrompt };
      },
      { initialProps: { tab: 'a' } }
    );

    act(() => result.current.setPrompt('a için taslak'));
    rerender({ tab: 'b' });
    expect(result.current.prompt).toBe('');
    act(() => result.current.setPrompt('b için'));
    rerender({ tab: 'a' });
    expect(result.current.prompt).toBe('a için taslak');
    rerender({ tab: 'b' });
    expect(result.current.prompt).toBe('b için');
  });
});
