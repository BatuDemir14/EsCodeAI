import { useSettingsStore } from '../settings/store';
import type { PermissionPickerValue } from './permissionModes';
import { useChatStore } from './store';

/**
 * Applies a choice of the composer's permission picker (issue #55). Plan switches the work mode to the read-only Plan
 * mode and keeps the permission mode for later; any other choice sets the permission mode and leaves Plan for the
 * default work mode (Agent unless the settings name another).
 */
export function selectPermissionPickerValue(value: PermissionPickerValue): void {
  const chat = useChatStore.getState();
  if (value === 'plan') {
    chat.setSelectedModeId('plan');
    return;
  }
  if (chat.selectedModeId === 'plan') {
    const fallback = useSettingsStore.getState().settings?.defaultModeId;
    chat.setSelectedModeId(fallback && fallback !== 'plan' ? fallback : 'agent');
  }
  chat.setPermissionMode(value);
}
