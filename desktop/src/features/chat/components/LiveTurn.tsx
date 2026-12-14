import React, { useEffect, useState } from 'react';
import { ToolResultCards } from '../../codeGraph/components/ToolResultCards';
import { HookRunLines } from '../../hooks/components/HookRunLines';
import { useEditorStore } from '../../editor/store';
import { useChatStore } from '../store';
import { ApprovalPrompt } from './ApprovalPrompt';
import { DiffCard } from './DiffCard';
import { MessageContentRenderer } from './MessageContent';
import { retryStatusText } from './retryStatusText';
import { WorkTraceCollapsible } from './WorkTrace';

/** Seconds since streaming started (at least 1), ticking once per second. */
function useLiveElapsedSeconds(): number {
  const [liveElapsedSec, setLiveElapsedSec] = useState(1);
  useEffect(() => {
    const started = Date.now();
    const timer = setInterval(() => {
      setLiveElapsedSec(Math.max(1, Math.floor((Date.now() - started) / 1000)));
    }, 1000);
    return () => clearInterval(timer);
  }, []);
  return liveElapsedSec;
}

/** The assistant turn that is currently streaming: status line, work trace, approvals, text and diffs. */
export const LiveTurn: React.FC = () => {
  const streamingTools = useChatStore((s) => s.streamingTools);
  const streamingText = useChatStore((s) => s.streamingText);
  const streamingReasoning = useChatStore((s) => s.streamingReasoning);
  const streamingDiffs = useChatStore((s) => s.streamingDiffs);
  const pendingTerminalApprovals = useChatStore((s) => s.pendingTerminalApprovals);
  const retryStatus = useChatStore((s) => s.retryStatus);
  const isCompacting = useChatStore((s) => s.isCompacting);
  const hookRuns = useChatStore((s) => s.hookRuns);
  const chat = useChatStore.getState();
  const editor = useEditorStore.getState();
  const openFile = (path: string) => void editor.openFile(path);
  const applyCode = editor.applyCodeBlock;
  const liveElapsedSec = useLiveElapsedSeconds();

  return (
    <div className="assistant-turn">
      <div style={{ display: 'inline-flex', alignItems: 'center', gap: 7, fontSize: 11.5, color: '#aeaeb2' }}>
        <span className="live-pulse-dot" />
        <span role="status" data-retrying={retryStatus ? 'true' : undefined}>
          {retryStatus
            ? retryStatusText(retryStatus)
            : isCompacting
              ? 'Önceki mesajlar özetleniyor…'
              : streamingTools.length > 0 && !streamingText
                ? 'Araç çalıştırılıyor…'
                : streamingText
                  ? 'Yanıt yazılıyor…'
                  : 'Düşünüyor…'}
        </span>
      </div>
      <WorkTraceCollapsible isLive elapsedSec={liveElapsedSec} reasoning={streamingReasoning} tools={streamingTools} />
      <ToolResultCards tools={streamingTools} />
      <HookRunLines runs={hookRuns} />

      {pendingTerminalApprovals.map((req) => (
        <ApprovalPrompt
          key={req.approvalId}
          approval={req}
          onResolve={(decision) => void chat.resolveTerminalApproval(req.approvalId, decision)}
        />
      ))}

      <MessageContentRenderer
        content={streamingText}
        isLive
        knownFiles={new Set(streamingDiffs.map((d) => d.relativePath.toLowerCase()))}
        onOpenFile={openFile}
        onApplyCode={applyCode}
      />

      {streamingDiffs.length > 0 && (
        <DiffCard
          diffs={streamingDiffs}
          pendingDiffs={streamingDiffs}
          onInspectDiff={editor.inspectPendingDiff}
          onOpenFile={openFile}
          onAcceptDiff={editor.acceptDiff}
          onRejectDiff={editor.rejectDiff}
        />
      )}
    </div>
  );
};
