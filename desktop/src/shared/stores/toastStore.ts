import { create } from 'zustand';

export const TOAST_DURATION_MS = 3500;
/** Long messages (errors) stay longer so they can be read. */
export const LONG_TOAST_DURATION_MS = 8000;

interface ToastState {
  message: string | null;
  showToast: (message: string) => void;
}

export const useToastStore = create<ToastState>((set) => ({
  message: null,
  showToast: (message) => {
    set({ message });
    const duration = message.length > 80 || message.includes('\n') ? LONG_TOAST_DURATION_MS : TOAST_DURATION_MS;
    // An older toast's timer must not hide a newer message early.
    setTimeout(() => set((s) => (s.message === message ? { message: null } : s)), duration);
  }
}));

/** Shows a transient message in the top bar. */
export function showToast(message: string): void {
  useToastStore.getState().showToast(message);
}
