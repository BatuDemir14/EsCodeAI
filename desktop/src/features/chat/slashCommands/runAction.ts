import { showToast } from '../../../shared/stores/toastStore';
import { useCodeIndexStore } from '../../codeIndex/store';
import { workspaceRoots } from '../../explorer/store';
import { useSettingsStore } from '../../settings/store';
import { buildModelOptions } from '../modelOptions';
import { useChatStore } from '../store';
import type { ActionCommandName } from './registry';

/** Moves keyboard focus to one of the composer's selects (model / mode) so the user can pick from it. */
function focusSelect(label: string): void {
  document.querySelector<HTMLSelectElement>(`select[aria-label="${label}"]`)?.focus();
}

function selectMode(args: string): void {
  const modes = useSettingsStore.getState().modes;
  if (!args) {
    focusSelect('Çalışma Modu');
    return;
  }
  const q = args.toLowerCase();
  const mode = modes.find((m) => m.id.toLowerCase() === q) ?? modes.find((m) => m.name.toLowerCase() === q);
  if (!mode) {
    showToast(`'${args}' adında bir mod yok. Modlar: ${modes.map((m) => m.id).join(', ')}`);
    return;
  }
  useChatStore.getState().setSelectedModeId(mode.id);
  showToast(`Mod: ${mode.name}`);
}

function selectModel(args: string): void {
  const settings = useSettingsStore.getState();
  if (!args) {
    focusSelect('Aktif LLM Modeli');
    return;
  }
  const q = args.toLowerCase();
  const options = buildModelOptions(settings.providers);
  const option =
    options.find((o) => o.modelId.toLowerCase() === q) ?? options.find((o) => o.modelId.toLowerCase().includes(q));
  if (!option) {
    showToast(`'${args}' ile eşleşen etkin bir model yok.`);
    return;
  }
  settings.selectProviderAndModel(option.providerId, option.modelId);
  showToast(`Model: ${option.modelId}`);
}

function buildIndex(): void {
  const roots = workspaceRoots();
  if (roots.length === 0) {
    showToast('İndekslemek için önce bir proje klasörü açın.');
    return;
  }
  const index = useCodeIndexStore.getState();
  for (const root of roots) void index.build(root.path, false);
  showToast('Kod indeksi arka planda oluşturuluyor.');
}

/**
 * Runs an app command through the action that already exists for it (new chat, compaction, mode / model
 * selection, index build). `/help` asks the composer to show the full command menu.
 */
export function runActionCommand(name: ActionCommandName, args: string, showMenu: () => void): void {
  const chat = useChatStore.getState();
  switch (name) {
    case 'clear':
      chat.newSession();
      return;
    case 'compact':
      if (!chat.activeSession) {
        showToast('Özetlenecek bir sohbet yok.');
        return;
      }
      void chat.compactSession();
      return;
    case 'mode':
      selectMode(args);
      return;
    case 'model':
      selectModel(args);
      return;
    case 'index':
      buildIndex();
      return;
    case 'help':
      showMenu();
      return;
  }
}
