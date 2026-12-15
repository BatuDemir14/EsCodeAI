import { create } from 'zustand';
import { errorMessage } from '../../shared/helpers/errors';
import { showToast } from '../../shared/stores/toastStore';

export interface GitErrorReport {
  title: string;
  detail: string;
}

interface GitErrorState {
  error: GitErrorReport | null;
  close: () => void;
}

/** A git error too long for a toast (they truncate), shown in a dialog by the Git panel. */
export const useGitErrorStore = create<GitErrorState>((set) => ({
  error: null,
  close: () => set({ error: null })
}));

/** Longer than this (or several lines) and the message goes to the dialog instead of a toast. */
export const TOAST_MAX_ERROR_LENGTH = 90;

/** Shows a git failure readably: a short one as a toast, a long or multi-line one (git's own output) in a dialog. */
export function reportGitError(title: string, err: unknown): void {
  const detail = errorMessage(err).trim() || 'Bilinmeyen hata';
  if (detail.length > TOAST_MAX_ERROR_LENGTH || detail.includes('\n')) {
    useGitErrorStore.setState({ error: { title, detail } });
    return;
  }
  showToast(`${title}: ${detail}`);
}
