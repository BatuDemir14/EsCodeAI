import React, { useEffect, useRef } from 'react';
import { useChatStore } from '../store';
import { ApprovalPrompt } from './ApprovalPrompt';

/**
 * The agent's pending approvals (terminal commands, MCP calls, web fetches, guarded edits) at the very end of the
 * conversation, right above the composer: where the user is looking while the turn runs, like Claude Code's permission
 * prompt. Rendered after the live turn's text and diffs, never above them, and scrolled into view whenever a new
 * approval arrives so a long streamed answer cannot push it out of sight.
 */
export const PendingApprovalsDock: React.FC = () => {
  const approvals = useChatStore((s) => s.pendingTerminalApprovals);
  const dockRef = useRef<HTMLDivElement>(null);
  const lastCount = useRef(0);

  useEffect(() => {
    if (approvals.length > lastCount.current) {
      dockRef.current?.scrollIntoView?.({ behavior: 'smooth', block: 'end' });
    }
    lastCount.current = approvals.length;
  }, [approvals.length]);

  if (approvals.length === 0) return null;

  return (
    <div ref={dockRef} className="pending-approvals-dock" role="region" aria-label="Onay bekleyen işlemler">
      {approvals.map((req) => (
        <ApprovalPrompt
          key={req.approvalId}
          approval={req}
          onResolve={(decision) => void useChatStore.getState().resolveTerminalApproval(req.approvalId, decision)}
        />
      ))}
    </div>
  );
};
