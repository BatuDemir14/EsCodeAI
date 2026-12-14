import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../../services/apiClient';
import { makeSettings } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import { useSettingsStore } from '../../settings/store';
import { useInlineCompletionStore } from '../inlineCompletion/store';
import { InlineCompletionStatus } from './InlineCompletionStatus';

beforeEach(() => {
  vi.restoreAllMocks();
  resetStores();
});

describe('InlineCompletionStatus', () => {
  it('shows off by default, on, and a running request', () => {
    useSettingsStore.setState({ settings: makeSettings() });
    const { rerender } = render(<InlineCompletionStatus />);
    expect(screen.getByLabelText('Satır içi tamamlama: Kapalı')).toBeInTheDocument();

    useSettingsStore.setState({ settings: makeSettings({ inlineCompletionEnabled: true }) });
    rerender(<InlineCompletionStatus />);
    expect(screen.getByLabelText('Satır içi tamamlama: Açık')).toBeInTheDocument();

    useInlineCompletionStore.setState({ requestInFlight: true });
    rerender(<InlineCompletionStatus />);
    expect(screen.getByLabelText('Satır içi tamamlama: İstek sürüyor…')).toBeInTheDocument();
  });

  it('switches the feature on and off with one click', async () => {
    const save = vi.spyOn(apiClient, 'saveSettings').mockImplementation(async (s) => s);
    useSettingsStore.setState({ settings: makeSettings() });
    render(<InlineCompletionStatus />);

    fireEvent.click(screen.getByLabelText('Satır içi tamamlama: Kapalı'));
    await waitFor(() => expect(screen.getByLabelText('Satır içi tamamlama: Açık')).toBeInTheDocument());
    expect(save).toHaveBeenLastCalledWith(expect.objectContaining({ inlineCompletionEnabled: true }));

    fireEvent.click(screen.getByLabelText('Satır içi tamamlama: Açık'));
    await waitFor(() => expect(screen.getByLabelText('Satır içi tamamlama: Kapalı')).toBeInTheDocument());
    expect(save).toHaveBeenLastCalledWith(expect.objectContaining({ inlineCompletionEnabled: false }));
  });
});
