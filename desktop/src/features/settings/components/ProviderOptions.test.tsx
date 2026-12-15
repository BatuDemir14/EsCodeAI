import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../../services/apiClient';
import { makeModel, makeProvider } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import type { ProviderViewDto } from '../../../types/api';
import { ModelChip } from './ModelChip';
import { ProviderOptions } from './ProviderOptions';

const provider = makeProvider({
  id: 'gemini',
  isLocal: false,
  models: [
    makeModel('gemini-flash-latest'),
    makeModel('gemini-3.5-flash-lite'),
    makeModel('gemini-2.5-flash', { isUnavailable: true, unavailableReason: 'no longer available to new users' })
  ]
});

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

describe('ProviderOptions', () => {
  it('offers the usable models as fallback and saves the choice', async () => {
    const saveProvider = vi.spyOn(apiClient, 'saveProvider').mockResolvedValue(provider);
    vi.spyOn(apiClient, 'getProviders').mockResolvedValue([provider]);
    render(<ProviderOptions provider={provider} />);

    const select = screen.getByLabelText('Yoğunlukta yedek model');
    expect(screen.queryByRole('option', { name: 'gemini-2.5-flash' })).toBeNull();
    await userEvent.selectOptions(select, 'gemini-3.5-flash-lite');

    expect((saveProvider.mock.calls[0][0] as unknown as ProviderViewDto).fallbackModel).toBe('gemini-3.5-flash-lite');
  });

  it('turning the fallback off stores null, and the free-tier box is saved', async () => {
    const saveProvider = vi.spyOn(apiClient, 'saveProvider').mockResolvedValue(provider);
    vi.spyOn(apiClient, 'getProviders').mockResolvedValue([provider]);
    render(<ProviderOptions provider={{ ...provider, fallbackModel: 'gemini-flash-latest' }} />);

    await userEvent.selectOptions(screen.getByLabelText('Yoğunlukta yedek model'), 'Kapalı');
    await userEvent.click(screen.getByLabelText('Ücretsiz katman'));

    expect((saveProvider.mock.calls[0][0] as unknown as ProviderViewDto).fallbackModel).toBeNull();
    expect((saveProvider.mock.calls[1][0] as unknown as ProviderViewDto).isFreeTier).toBe(true);
  });
});

describe('ModelChip', () => {
  it('marks an unavailable model and lets the user clear the mark', async () => {
    const onClear = vi.fn();
    render(<ModelChip model={provider.models[2]} onRemove={() => undefined} onClearUnavailable={onClear} />);

    const chip = screen.getByText('gemini-2.5-flash');
    expect(chip).toHaveAttribute('data-unavailable', 'true');
    expect(chip.title).toContain('no longer available to new users');
    await userEvent.click(screen.getByRole('button', { name: 'gemini-2.5-flash kullanılamıyor işaretini kaldır' }));
    expect(onClear).toHaveBeenCalledOnce();
  });

  it('shows a usable model without the mark', () => {
    render(<ModelChip model={provider.models[0]} onRemove={() => undefined} onClearUnavailable={() => undefined} />);

    expect(screen.getByText('gemini-flash-latest')).not.toHaveAttribute('data-unavailable');
    expect(screen.queryByText(/kullanılamıyor/)).toBeNull();
  });
});
