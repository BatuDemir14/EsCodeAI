import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { makeModel, makeProvider, makeSettings } from '../../../test/factories';
import { resetStores } from '../../../test/resetStores';
import { useSettingsStore } from '../store';
import { PermissionModeSettings } from './PermissionModeSettings';

beforeEach(() => {
  resetStores();
  useSettingsStore.setState({
    providers: [makeProvider({ id: 'anthropic', name: 'Anthropic', models: [makeModel('claude-haiku')] })]
  });
});

describe('PermissionModeSettings', () => {
  it('defaults to Sor, no evaluator and a 10 s timeout', () => {
    render(<PermissionModeSettings draft={makeSettings()} updateSetting={vi.fn()} />);

    expect(screen.getByLabelText('Varsayılan izin kipi')).toHaveValue('ask');
    expect(screen.getByLabelText('Değerlendirici modeli')).toHaveValue('');
    expect(screen.getByRole('option', { name: 'Değerlendirici yok (her zaman sor)' })).toBeInTheDocument();
    expect(screen.getByLabelText('Değerlendirici zaman aşımı')).toHaveValue(10);
  });

  it('stores the default mode, the evaluator model and a clamped timeout', async () => {
    const updateSetting = vi.fn().mockResolvedValue(undefined);
    render(<PermissionModeSettings draft={makeSettings()} updateSetting={updateSetting} />);

    fireEvent.change(screen.getByLabelText('Varsayılan izin kipi'), { target: { value: 'auto' } });
    fireEvent.change(screen.getByLabelText('Değerlendirici modeli'), { target: { value: 'anthropic::claude-haiku' } });
    fireEvent.change(screen.getByLabelText('Değerlendirici zaman aşımı'), { target: { value: '90' } });

    await waitFor(() => expect(updateSetting).toHaveBeenCalledWith('permissionEvaluatorModelId', 'claude-haiku'));
    expect(updateSetting).toHaveBeenCalledWith('defaultPermissionMode', 'auto');
    expect(updateSetting).toHaveBeenCalledWith('permissionEvaluatorProviderId', 'anthropic');
    expect(updateSetting).toHaveBeenCalledWith('permissionEvaluatorTimeoutSeconds', 30);
  });
});
