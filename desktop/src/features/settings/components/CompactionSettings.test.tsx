import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { makeModel, makeProvider, makeSettings } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import { useSettingsStore } from '../store';
import { CompactionSettings } from './CompactionSettings';

beforeEach(() => {
  resetStores();
  useSettingsStore.setState({
    providers: [
      makeProvider({ id: 'anthropic', name: 'Anthropic', models: [makeModel('claude-haiku')] }),
      makeProvider({ id: 'off', name: 'Disabled', isEnabled: false, models: [makeModel('hidden')] })
    ]
  });
});

describe('CompactionSettings', () => {
  it('defaults to the session model, 80 % and automatic summarising on', () => {
    render(<CompactionSettings draft={makeSettings()} updateSetting={vi.fn()} />);

    expect(screen.getByLabelText('Uzun sohbetleri otomatik özetle')).toBeChecked();
    expect(screen.getByLabelText('Özetleme eşiği')).toHaveValue(80);
    expect(screen.getByLabelText('Özetleme modeli')).toHaveValue('');
    expect(screen.queryByRole('option', { name: /hidden/ })).not.toBeInTheDocument();
  });

  it('stores a separate summary model, and clears it when the session model is chosen again', async () => {
    const updateSetting = vi.fn().mockResolvedValue(undefined);
    render(<CompactionSettings draft={makeSettings()} updateSetting={updateSetting} />);

    fireEvent.change(screen.getByLabelText('Özetleme modeli'), { target: { value: 'anthropic::claude-haiku' } });
    await waitFor(() => expect(updateSetting).toHaveBeenCalledWith('compactionModelId', 'claude-haiku'));
    expect(updateSetting).toHaveBeenCalledWith('compactionProviderId', 'anthropic');

    fireEvent.change(screen.getByLabelText('Özetleme modeli'), { target: { value: '' } });
    await waitFor(() => expect(updateSetting).toHaveBeenCalledWith('compactionModelId', null));
    expect(updateSetting).toHaveBeenCalledWith('compactionProviderId', null);
  });

  it('keeps the threshold between 10 and 100', () => {
    const updateSetting = vi.fn();
    render(
      <CompactionSettings draft={makeSettings({ compactionThresholdPercent: 70 })} updateSetting={updateSetting} />
    );

    fireEvent.change(screen.getByLabelText('Özetleme eşiği'), { target: { value: '500' } });
    fireEvent.change(screen.getByLabelText('Özetleme eşiği'), { target: { value: '3' } });

    expect(updateSetting.mock.calls).toEqual([
      ['compactionThresholdPercent', 100],
      ['compactionThresholdPercent', 10]
    ]);
  });
});
