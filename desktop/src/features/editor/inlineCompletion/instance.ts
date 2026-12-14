import { completionApi } from '../../../services/completionApi';
import { useSettingsStore } from '../../settings/store';
import { useEditorStore } from '../store';
import { DEFAULT_DEBOUNCE_MS, InlineCompletionController } from './controller';
import type { InlineCompletionEnvironment } from './provider';
import { useInlineCompletionStore } from './store';

/** The app's single completion controller, wired to the backend, the settings and the status bar. */
export const inlineCompletionController = new InlineCompletionController({
  fetchCompletion: completionApi.requestInlineCompletion,
  debounceMs: () => {
    const ms = useSettingsStore.getState().settings?.inlineCompletionDebounceMs ?? DEFAULT_DEBOUNCE_MS;
    return Math.min(2000, Math.max(100, ms));
  },
  onRequestStateChange: (inFlight) => useInlineCompletionStore.getState().setRequestInFlight(inFlight)
});

export const inlineCompletionEnvironment: InlineCompletionEnvironment = {
  isEnabled: () => useSettingsStore.getState().settings?.inlineCompletionEnabled === true,
  isDiffView: () => useEditorStore.getState().activeDiffView !== null,
  activeFilePath: () => useEditorStore.getState().activeFilePath,
  openFiles: () => useEditorStore.getState().openFiles
};
