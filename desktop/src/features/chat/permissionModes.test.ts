import { beforeEach, describe, expect, it, vi } from 'vitest';
import { apiClient } from '../../services/apiClient';
import { makeSettings } from '../../test/factories';
import { resetStores } from '../../test/resetStores';
import { useSettingsStore } from '../settings/store';
import { selectPermissionPickerValue } from './permissionModeActions';
import { defaultPermissionMode, nextPickerValue, normalizePermissionMode, pickerValueFor } from './permissionModes';
import { useChatStore } from './store';

beforeEach(() => {
  resetStores();
  vi.restoreAllMocks();
});

describe('permission modes (issue #55)', () => {
  it('cycles in Claude Code order and wraps around', () => {
    expect(nextPickerValue('ask')).toBe('accept_edits');
    expect(nextPickerValue('accept_edits')).toBe('auto');
    expect(nextPickerValue('auto')).toBe('plan');
    expect(nextPickerValue('plan')).toBe('ask');
  });

  it('shows Plan while the work mode is Plan, the permission mode otherwise', () => {
    expect(pickerValueFor('plan', 'auto')).toBe('plan');
    expect(pickerValueFor('agent', 'auto')).toBe('auto');
  });

  it('unknown values fail closed to Sor', () => {
    expect(normalizePermissionMode('bypass')).toBe('ask');
    expect(normalizePermissionMode(undefined)).toBe('ask');
    expect(normalizePermissionMode('accept_edits')).toBe('accept_edits');
  });

  it('a new session starts in the default mode from the settings', () => {
    useSettingsStore.setState({ settings: makeSettings({ defaultPermissionMode: 'auto' }) });
    expect(defaultPermissionMode()).toBe('auto');

    useChatStore.setState({ permissionMode: 'ask' });
    useChatStore.getState().newSession();
    expect(useChatStore.getState().permissionMode).toBe('auto');
  });

  it('opening a session restores its stored mode', async () => {
    vi.spyOn(apiClient, 'getChatSession').mockResolvedValue({
      id: 's1',
      title: 't',
      workspacePath: '',
      activeModeId: 'agent',
      permissionMode: 'accept_edits',
      createdAtUtc: '',
      updatedAtUtc: '',
      messages: []
    });

    await useChatStore.getState().selectSession('s1');

    expect(useChatStore.getState().permissionMode).toBe('accept_edits');
  });

  it('a choice is stored with the open session right away', () => {
    const put = vi.spyOn(apiClient, 'setSessionPermissionMode').mockResolvedValue({ id: 's1', permissionMode: 'auto' });
    useChatStore.setState({
      activeSession: {
        id: 's1',
        title: 't',
        workspacePath: '',
        activeModeId: 'agent',
        createdAtUtc: '',
        updatedAtUtc: '',
        messages: []
      }
    });

    selectPermissionPickerValue('auto');

    expect(useChatStore.getState().permissionMode).toBe('auto');
    expect(put).toHaveBeenCalledWith('s1', 'auto');
  });

  it('Plan switches the work mode and keeps the permission mode; leaving Plan returns to the default work mode', () => {
    vi.spyOn(apiClient, 'setSessionPermissionMode').mockResolvedValue({ id: 'x', permissionMode: 'ask' });
    useChatStore.setState({ selectedModeId: 'agent', permissionMode: 'auto' });

    selectPermissionPickerValue('plan');
    expect(useChatStore.getState()).toMatchObject({ selectedModeId: 'plan', permissionMode: 'auto' });

    selectPermissionPickerValue('ask');
    expect(useChatStore.getState()).toMatchObject({ selectedModeId: 'agent', permissionMode: 'ask' });
  });

  it('every turn sends the permission mode of the session', async () => {
    const stream = vi.spyOn(apiClient, 'streamChatTurn').mockResolvedValue(undefined);
    useChatStore.setState({ permissionMode: 'auto' });

    await useChatStore.getState().executeTurn('run the tests', []);

    expect(stream.mock.calls[0][0]).toMatchObject({ permissionMode: 'auto' });
  });
});
