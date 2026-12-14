import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { webSearchApi } from '../../../services/webSearchApi';
import type { WebSearchSettings as Settings } from '../../../types/webSearch';
import { WebSearchSettings } from './WebSearchSettings';

const off: Settings = {
  provider: 'none',
  enabled: false,
  providersWithKey: [],
  availableProviders: ['brave', 'tavily']
};

beforeEach(() => {
  vi.restoreAllMocks();
});

describe('WebSearchSettings', () => {
  it('is off by default and says what is sent to the provider', async () => {
    vi.spyOn(webSearchApi, 'getSettings').mockResolvedValue(off);
    render(<WebSearchSettings />);

    await waitFor(() => expect(screen.getByLabelText('Web arama sağlayıcısı')).toHaveValue('none'));
    expect(screen.getByText('Kapalı', { selector: 'strong' })).toBeInTheDocument();
    expect(screen.getByText(/sağlayıcıya her aramada onay sorulmadan gönderilir/)).toBeInTheDocument();
    expect(screen.queryByLabelText('Web arama API anahtarı')).not.toBeInTheDocument();
  });

  it('sends the key once, clears the field and never shows the key again', async () => {
    vi.spyOn(webSearchApi, 'getSettings').mockResolvedValue(off);
    const save = vi
      .spyOn(webSearchApi, 'saveSettings')
      .mockResolvedValue({ ...off, provider: 'brave', enabled: true, providersWithKey: ['brave'] });
    render(<WebSearchSettings />);
    await waitFor(() => expect(screen.getByLabelText('Web arama sağlayıcısı')).not.toBeDisabled());

    fireEvent.change(screen.getByLabelText('Web arama sağlayıcısı'), { target: { value: 'brave' } });
    fireEvent.change(screen.getByLabelText('Web arama API anahtarı'), { target: { value: ' secret-key ' } });
    fireEvent.click(screen.getByRole('button', { name: 'Kaydet' }));

    await waitFor(() => expect(save).toHaveBeenCalledWith({ provider: 'brave', apiKey: 'secret-key' }));
    await waitFor(() => expect(screen.getByLabelText('Web arama API anahtarı')).toHaveValue(''));
    expect(screen.getByText(/Açık · Brave Search/)).toBeInTheDocument();
    expect(screen.getByLabelText('Web arama API anahtarı')).toHaveAttribute(
      'placeholder',
      expect.stringMatching(/Kayıtlı anahtar var/)
    );
    expect(document.body.textContent).not.toContain('secret-key');
  });

  it('keeps the saved key when saving without typing one, and can delete it', async () => {
    const on: Settings = { ...off, provider: 'tavily', enabled: true, providersWithKey: ['tavily'] };
    vi.spyOn(webSearchApi, 'getSettings').mockResolvedValue(on);
    const save = vi.spyOn(webSearchApi, 'saveSettings').mockResolvedValue(on);
    render(<WebSearchSettings />);
    await waitFor(() => expect(screen.getByLabelText('Web arama sağlayıcısı')).toHaveValue('tavily'));

    fireEvent.click(screen.getByRole('button', { name: 'Kaydet' }));
    await waitFor(() => expect(save).toHaveBeenCalledWith({ provider: 'tavily', apiKey: null }));

    fireEvent.click(screen.getByRole('button', { name: 'Anahtarı Sil' }));
    await waitFor(() => expect(save).toHaveBeenLastCalledWith({ provider: 'tavily', apiKey: '' }));
  });

  it('shows a load error instead of failing silently', async () => {
    vi.spyOn(webSearchApi, 'getSettings').mockRejectedValue(new Error('offline'));
    render(<WebSearchSettings />);

    expect(await screen.findByText(/Web arama ayarları yüklenemedi: offline/)).toBeInTheDocument();
  });
});
