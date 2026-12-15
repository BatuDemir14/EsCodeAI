import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { useSettingsStore } from '../../settings/store';
import { makeModel, makeProvider } from '../../../test/factories';
import type { AgentErrorInfo } from '../../../types/api';
import { retryStatusText } from './retryStatusText';
import { StreamErrorCard } from './StreamErrorCard';

const error: AgentErrorInfo = {
  kind: 'RateLimit',
  userMessage: 'Model sağlayıcısının istek limiti doldu. 4 kez denendi.',
  detail: 'LLM API Error (429): [{ "error": { "code": 429, "status": "RESOURCE_EXHAUSTED" } }]'
};

describe('StreamErrorCard', () => {
  it('shows the short message and keeps the raw provider detail collapsed under "Ayrıntı"', () => {
    render(<StreamErrorCard error={error} onRetry={() => undefined} />);

    expect(screen.getByRole('alert')).toHaveAttribute('data-kind', 'RateLimit');
    expect(screen.getByText(error.userMessage)).toBeVisible();
    const details = screen.getByText('Ayrıntı').closest('details');
    expect(details).not.toBeNull();
    expect(details).not.toHaveAttribute('open');
    expect(details).toHaveTextContent('RESOURCE_EXHAUSTED');
  });

  it('opens the detail on demand', async () => {
    render(<StreamErrorCard error={error} onRetry={() => undefined} />);

    await userEvent.click(screen.getByText('Ayrıntı'));

    expect(screen.getByText('Ayrıntı').closest('details')).toHaveAttribute('open');
  });

  it('omits the detail section when there is no detail', () => {
    render(<StreamErrorCard error={{ ...error, detail: '' }} onRetry={() => undefined} />);

    expect(screen.queryByText('Ayrıntı')).not.toBeInTheDocument();
  });

  it('"Tekrar dene" calls onRetry', async () => {
    const onRetry = vi.fn();
    render(<StreamErrorCard error={error} onRetry={onRetry} />);

    await userEvent.click(screen.getByRole('button', { name: /Tekrar dene/ }));

    expect(onRetry).toHaveBeenCalledTimes(1);
  });
});

describe('retryStatusText', () => {
  it('names the reason, the wait and the attempt', () => {
    expect(retryStatusText({ attempt: 2, maxAttempts: 4, delaySeconds: 1, kind: 'Overloaded' })).toBe(
      'Model sağlayıcısı yoğun, 1 sn sonra yeniden denenecek (deneme 2/4)…'
    );
    expect(retryStatusText({ attempt: 4, maxAttempts: 4, delaySeconds: 12.4, kind: 'RateLimit' })).toBe(
      'İstek limiti doldu, 12 sn sonra yeniden denenecek (deneme 4/4)…'
    );
  });

  it('offers "Listeyi yenile" for a retired model and refreshes the provider list', async () => {
    const discoverModels = vi
      .fn()
      .mockResolvedValue(
        makeProvider({ id: 'gemini', models: [makeModel('gemini-3.5-flash-lite'), makeModel('gemini-flash-latest')] })
      );
    useSettingsStore.setState({ discoverModels });
    const retired: AgentErrorInfo = {
      kind: 'ModelUnavailable',
      userMessage:
        "Model artık kullanılamıyor: gemini-2.5-flash. Model Studio'da listeyi yenileyip başka bir model seçin.",
      detail: 'LLM API Error (404): no longer available to new users',
      providerId: 'gemini',
      modelId: 'gemini-2.5-flash'
    };
    render(<StreamErrorCard error={retired} onRetry={() => undefined} />);

    await userEvent.click(screen.getByRole('button', { name: /Listeyi yenile/ }));

    expect(discoverModels).toHaveBeenCalledWith('gemini');
    expect(await screen.findByRole('status')).toHaveTextContent('Liste yenilendi: 2 model.');
  });

  it('has no refresh button for other errors', () => {
    render(<StreamErrorCard error={error} onRetry={() => undefined} />);

    expect(screen.queryByRole('button', { name: /Listeyi yenile/ })).toBeNull();
  });
});
