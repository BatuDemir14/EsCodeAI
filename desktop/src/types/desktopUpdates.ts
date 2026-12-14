/** Application update status, as the Electron main process reports it (electron/updater/updateController.cjs). */
export type UpdateState =
  'idle' | 'disabled' | 'checking' | 'available' | 'downloading' | 'ready' | 'up-to-date' | 'error';

export interface UpdateStatus {
  state: UpdateState;
  /** Why updates are off (`disabled`): development, test, disabled-in-settings, unsigned-mac, unsigned-win, linux-manual. */
  reason?: string;
  version?: string;
  percent?: number;
  message?: string;
}

export interface UpdateActionResult {
  ok: boolean;
  /** not-available, not-ready, agent-turn-running, background-jobs-running, declined, unsigned-*, … */
  reason?: string;
}

/** `window.escodeDesktop.updates`: the page reads the status and asks; the main process decides. */
export interface UpdatesBridge {
  getStatus: () => Promise<UpdateStatus>;
  isEnabled: () => Promise<boolean>;
  setEnabled: (enabled: boolean) => Promise<UpdateStatus>;
  /** First consent: download the update that was found. */
  download: () => Promise<UpdateActionResult>;
  /** Restart and install; `rendererBusy` = an agent turn is streaming in this window. */
  install: (rendererBusy: boolean) => Promise<UpdateActionResult>;
  onStatus: (listener: (status: UpdateStatus) => void) => () => void;
}
