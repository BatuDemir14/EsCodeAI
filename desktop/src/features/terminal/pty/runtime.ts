/** What a mounted terminal view offers to the dock header (which lives in another part of the tree). */
export interface TerminalHandle {
  getSelection: () => string;
  /** Last command and its output (see `lastCommandText`). */
  getLastCommandOutput: () => string;
  focus: () => void;
}

const handles = new Map<string, TerminalHandle>();

/** Registry of the mounted terminal views, by tab id. Holds UI handles only, never session ids. */
export const terminalRuntime = {
  register(tabId: string, handle: TerminalHandle): () => void {
    handles.set(tabId, handle);
    return () => {
      if (handles.get(tabId) === handle) handles.delete(tabId);
    };
  },
  get: (tabId: string): TerminalHandle | undefined => handles.get(tabId)
};
