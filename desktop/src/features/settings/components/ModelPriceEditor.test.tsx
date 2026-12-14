import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../../services/apiClient';
import { makeModel, makeProvider } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import { useLayoutStore } from '../../../app/layoutStore';
import { ModelPriceEditor } from './ModelPriceEditor';

const provider = makeProvider({
  id: 'cloud',
  models: [makeModel('model-a', { inputPricePerMTok: 3, outputPricePerMTok: 15 }), makeModel('model-b')]
});

async function open() {
  await userEvent.click(screen.getByRole('button', { name: /Model fiyatları/ }));
}

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

describe('ModelPriceEditor', () => {
  it('shows the stored prices and leaves unknown ones empty', async () => {
    render(<ModelPriceEditor provider={provider} />);
    await open();

    expect(screen.getByLabelText('model-a Giriş fiyatı (USD / 1M token)')).toHaveValue('3');
    expect(screen.getByLabelText('model-a Çıkış fiyatı (USD / 1M token)')).toHaveValue('15');
    expect(screen.getByLabelText('model-a Önbellekten okuma fiyatı (USD / 1M token)')).toHaveValue('');
    expect(screen.getByLabelText('model-b Giriş fiyatı (USD / 1M token)')).toHaveValue('');
  });

  it('saves an edited price with the provider', async () => {
    const saveProvider = vi.spyOn(apiClient, 'saveProvider').mockResolvedValue(provider);
    vi.spyOn(apiClient, 'getProviders').mockResolvedValue([provider]);
    render(<ModelPriceEditor provider={provider} />);
    await open();

    await userEvent.type(screen.getByLabelText('model-b Önbellekten okuma fiyatı (USD / 1M token)'), '0,3');
    await userEvent.tab();

    expect(saveProvider).toHaveBeenCalledOnce();
    const [savedRaw, rawApiKey] = saveProvider.mock.calls[0];
    const saved = savedRaw as unknown as typeof provider;
    expect(rawApiKey).toBeNull();
    expect(saved.models[1]).toMatchObject({ id: 'model-b', cachedInputPricePerMTok: 0.3 });
    expect(saved.models[0]).toEqual(provider.models[0]);
  });

  it('clearing a price stores it as unknown', async () => {
    const saveProvider = vi.spyOn(apiClient, 'saveProvider').mockResolvedValue(provider);
    vi.spyOn(apiClient, 'getProviders').mockResolvedValue([provider]);
    render(<ModelPriceEditor provider={provider} />);
    await open();

    await userEvent.clear(screen.getByLabelText('model-a Giriş fiyatı (USD / 1M token)'));
    await userEvent.tab();

    expect((saveProvider.mock.calls[0][0] as unknown as typeof provider).models[0].inputPricePerMTok).toBeNull();
  });

  it('does not save text that is not a price, or an unchanged value', async () => {
    const saveProvider = vi.spyOn(apiClient, 'saveProvider').mockResolvedValue(provider);
    render(<ModelPriceEditor provider={provider} />);
    await open();

    const input = screen.getByLabelText('model-b Giriş fiyatı (USD / 1M token)');
    await userEvent.type(input, 'ucuz');
    await userEvent.tab();
    expect(input).toHaveAttribute('aria-invalid', 'true');

    await userEvent.click(screen.getByLabelText('model-a Giriş fiyatı (USD / 1M token)'));
    await userEvent.tab();

    expect(saveProvider).not.toHaveBeenCalled();
  });

  it('starts expanded when opened from the chat header price link', () => {
    useLayoutStore.getState().openSettings('models', 'prices');
    render(<ModelPriceEditor provider={provider} />);

    expect(screen.getByRole('button', { name: /Model fiyatları/ })).toHaveAttribute('aria-expanded', 'true');
    expect(screen.getByLabelText('model-a Giriş fiyatı (USD / 1M token)')).toBeVisible();
  });
});
