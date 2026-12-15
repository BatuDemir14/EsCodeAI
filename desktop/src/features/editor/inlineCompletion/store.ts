import { create } from 'zustand';

/** Whether an inline completion request is on the wire (for the status bar). */
interface InlineCompletionState {
  requestInFlight: boolean;
  setRequestInFlight: (inFlight: boolean) => void;
}

export const useInlineCompletionStore = create<InlineCompletionState>((set) => ({
  requestInFlight: false,
  setRequestInFlight: (requestInFlight) => set({ requestInFlight })
}));
