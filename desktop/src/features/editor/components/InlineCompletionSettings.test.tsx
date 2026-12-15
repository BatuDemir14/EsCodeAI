import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { completionApi } from '../../../services/completionApi';
import { makeModel, makeProvider, makeSettings } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import { useSettingsStore } from '../../settings/store';
import { formatCompletionUsage, InlineCompletionSettings } from './InlineCompletionSettings';

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
  vi.spyOn(completionApi, 'getCompletionUsage').mockResolvedValue({
    requests: 3,
    failures: 0,
    promptTokens: 900,
    completionTokens: 60,
    estimatedCostUsd: 0.00123,
    unpricedCalls: 1
  });
  useSettingsStore.setState({
    providers: [makeProvider({ id: 'local', name: 'LM Studio', models: [makeModel('qwen-coder-1.5b')] })]
  });
});

describe('InlineCompletionSettings', () => {
  it('is off by default, uses the chat model and a 300 ms pause, and shows usage apart from chat', async () => {
    render(<InlineCompletionSettings draft={makeSettings()} updateSetting={vi.fn()} />);

    expect(screen.getByLabelText('Satır içi kod tamamlama')).not.toBeChecked();
    expect(screen.getByLabelText('Tamamlama modeli')).toHaveValue('');
    expect(screen.getByLabelText('Tamamlama bekleme süresi')).toHaveValue(300);
    expect(await screen.findByText(/3 istek · 960 token · tahmini \$0\.0012/)).toBeInTheDocument();
  });

  it('stores the switch, a separate model and a bounded pause', async () => {
    const updateSetting = vi.fn().mockResolvedValue(undefined);
    render(<InlineCompletionSettings draft={makeSettings()} updateSetting={updateSetting} />);

    fireEvent.click(screen.getByLabelText('Satır içi kod tamamlama'));
    expect(updateSetting).toHaveBeenCalledWith('inlineCompletionEnabled', true);

    fireEvent.change(screen.getByLabelText('Tamamlama modeli'), { target: { value: 'local::qwen-coder-1.5b' } });
    await waitFor(() => expect(updateSetting).toHaveBeenCalledWith('inlineCompletionModelId', 'qwen-coder-1.5b'));
    expect(updateSetting).toHaveBeenCalledWith('inlineCompletionProviderId', 'local');

    fireEvent.change(screen.getByLabelText('Tamamlama bekleme süresi'), { target: { value: '5' } });
    expect(updateSetting).toHaveBeenLastCalledWith('inlineCompletionDebounceMs', 100);
  });

  it('formats usage without a price when none is known', () => {
    expect(
      formatCompletionUsage({
        requests: 1,
        failures: 0,
        promptTokens: 10,
        completionTokens: 2,
        estimatedCostUsd: 0,
        unpricedCalls: 1
      })
    ).toBe('1 istek · 12 token (1 çağrının fiyatı bilinmiyor)');
  });
});
