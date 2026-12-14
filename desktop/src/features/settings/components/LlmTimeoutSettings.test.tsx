import { render, screen } from '@testing-library/react';
import { fireEvent } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import type { AppSettings } from '../../../types/api';
import { clampFirstByteTimeout, LlmTimeoutSettings } from './LlmTimeoutSettings';

describe('LlmTimeoutSettings', () => {
  it('shows the 120 s default when the setting is missing and saves a clamped value', () => {
    const updateSetting = vi.fn().mockResolvedValue(undefined);
    render(<LlmTimeoutSettings draft={{} as AppSettings} updateSetting={updateSetting} />);

    const input = screen.getByLabelText('Model Yanıtı Bekleme Süresi (sn)');
    expect(input).toHaveValue(120);
    fireEvent.change(input, { target: { value: '900' } });

    expect(updateSetting).toHaveBeenCalledWith('llmFirstByteTimeoutSeconds', 600);
  });

  it('clamps to 15-600 and falls back to 120', () => {
    expect(clampFirstByteTimeout('5')).toBe(15);
    expect(clampFirstByteTimeout('240')).toBe(240);
    expect(clampFirstByteTimeout('')).toBe(120);
    expect(clampFirstByteTimeout('abc')).toBe(120);
  });
});
