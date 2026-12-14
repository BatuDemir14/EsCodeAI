export type TerminalApprovalDecision = 'approve' | 'allow_session' | 'allow_always' | 'reject';

export type ThinkingLevel = 'off' | 'low' | 'medium' | 'high';

export interface PastedImage {
  id: string;
  name: string;
  dataUrl: string;
}

/** Sends a chat turn. `overrideModeId`, `planToExecute` and `approvedPlanPath` are used by plan execution. */
export type SendMessage = (
  prompt: string,
  attachedFiles: string[],
  overrideModeId?: string,
  planToExecute?: string,
  approvedPlanPath?: string
) => void;
