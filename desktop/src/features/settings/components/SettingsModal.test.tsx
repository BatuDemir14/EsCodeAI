import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../../services/apiClient';
import { completionApi } from '../../../services/completionApi';
import { makeModel, makeProvider, makeSettings } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import { useSettingsStore } from '../store';
import { SettingsModal } from './SettingsModal';

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
  vi.spyOn(completionApi, 'getCompletionUsage').mockRejectedValue(new Error('offline'));
});

describe('SettingsModal', () => {
  it('keeps both values when one control saves two settings in a row (provider, then model)', async () => {
    const save = vi.spyOn(apiClient, 'saveSettings').mockImplementation(async (s) => s);
    const settings = makeSettings();
    useSettingsStore.setState({
      settings,
      providers: [makeProvider({ id: 'local', name: 'LM Studio', models: [makeModel('tiny')] })]
    });
    render(<SettingsModal initialCategory="general" settings={settings} onClose={vi.fn()} />);

    fireEvent.change(screen.getByLabelText('Tamamlama modeli'), { target: { value: 'local::tiny' } });

    await waitFor(() => expect(save).toHaveBeenCalledTimes(2));
    expect(save).toHaveBeenLastCalledWith(
      expect.objectContaining({ inlineCompletionProviderId: 'local', inlineCompletionModelId: 'tiny' })
    );
  });
});
