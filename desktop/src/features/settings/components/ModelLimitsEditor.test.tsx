import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../../services/apiClient';
import { makeModel, makeProvider } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import type { ProviderViewDto } from '../../../types/api';
import { parseTokenLimit } from '../modelLimits';
import { ModelLimitsEditor } from './ModelLimitsEditor';

const provider = makeProvider({
  id: 'gemini',
  models: [
    makeModel('gemini-3.6-flash', { contextWindow: 1_048_576, maxOutputTokens: 65_536 }),
    makeModel('my-model', { contextWindow: 50_000, maxOutputTokens: 2000, limitsUserSet: true })
  ]
});

async function open() {
  await userEvent.click(screen.getByRole('button', { name: /Bağlam penceresi/ }));
}

function savedProvider(spy: { mock: { calls: unknown[][] } }): ProviderViewDto {
  return spy.mock.calls[0][0] as ProviderViewDto;
}

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

describe('ModelLimitsEditor', () => {
  it('shows each model window and whether the user set it', async () => {
    render(<ModelLimitsEditor provider={provider} />);
    await open();

    expect(screen.getByLabelText('gemini-3.6-flash Bağlam penceresi (token)')).toHaveValue('1048576');
    expect(screen.getByLabelText('gemini-3.6-flash En fazla çıktı (token)')).toHaveValue('65536');
    expect(screen.getByText('otomatik')).toBeInTheDocument();
    expect(screen.getByText('sizin değeriniz')).toBeInTheDocument();
  });

  it('saves an edited window marked as set by the user', async () => {
    const saveProvider = vi.spyOn(apiClient, 'saveProvider').mockResolvedValue(provider);
    vi.spyOn(apiClient, 'getProviders').mockResolvedValue([provider]);
    render(<ModelLimitsEditor provider={provider} />);
    await open();

    const input = screen.getByLabelText('gemini-3.6-flash Bağlam penceresi (token)');
    await userEvent.clear(input);
    await userEvent.type(input, '200.000');
    await userEvent.tab();

    expect(saveProvider).toHaveBeenCalledOnce();
    expect(savedProvider(saveProvider).models[0]).toMatchObject({ contextWindow: 200_000, limitsUserSet: true });
    expect(savedProvider(saveProvider).models[1]).toEqual(provider.models[1]);
  });

  it('rejects a value that is not a token count', async () => {
    const saveProvider = vi.spyOn(apiClient, 'saveProvider').mockResolvedValue(provider);
    render(<ModelLimitsEditor provider={provider} />);
    await open();

    const input = screen.getByLabelText('my-model Bağlam penceresi (token)');
    await userEvent.clear(input);
    await userEvent.type(input, '12');
    await userEvent.tab();

    expect(input).toHaveAttribute('aria-invalid', 'true');
    expect(saveProvider).not.toHaveBeenCalled();
  });

  it('"Otomatiğe dön" hands the limits back to the documented defaults', async () => {
    const saveProvider = vi.spyOn(apiClient, 'saveProvider').mockResolvedValue(provider);
    vi.spyOn(apiClient, 'getProviders').mockResolvedValue([provider]);
    render(<ModelLimitsEditor provider={provider} />);
    await open();

    await userEvent.click(screen.getByRole('button', { name: 'Otomatiğe dön' }));

    expect(savedProvider(saveProvider).models[1]).toMatchObject({
      contextWindow: 32768,
      maxOutputTokens: 4096,
      limitsUserSet: false
    });
  });

  it('parses grouped numbers and enforces the minimum', () => {
    expect(parseTokenLimit('1.048.576', 1024)).toBe(1_048_576);
    expect(parseTokenLimit(' 32768 ', 1024)).toBe(32768);
    expect(parseTokenLimit('512', 1024)).toBeUndefined();
    expect(parseTokenLimit('abc', 1)).toBeUndefined();
    expect(parseTokenLimit('', 1)).toBeUndefined();
  });
});
