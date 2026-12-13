import { create } from 'zustand';

export const TOAST_DURATION_MS = 3500;

interface ToastState {
  message: string | null;
  showToast: (message: string) => void;
}

export const useToastStore = create<ToastState>((set) => ({
  message: null,
  showToast: (message) => {
    set({ message });
    setTimeout(() => set({ message: null }), TOAST_DURATION_MS);
  }
}));

/** Shows a transient message in the top bar. */
export function showToast(message: string): void {
  useToastStore.getState().showToast(message);
}
