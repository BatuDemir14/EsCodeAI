import React, { useEffect, useRef, useState } from 'react';
import { ChevronDown } from 'lucide-react';
import type { ChatMessage } from '../../../types/api';
import { useCheckpointStore } from '../checkpointStore';
import { useChatStore } from '../store';
import { ForkNotice } from '../fork/ForkNotice';
import { WaitingTurnNotice } from '../tabs/WaitingTurnNotice';
import { ChatWelcome } from './ChatWelcome';
import { CompactionDivider } from './CompactionDivider';
import { LiveTurn } from './LiveTurn';
import { MessageItem } from './MessageItem';
import { PendingApprovalsDock } from './PendingApprovalsDock';
import { RestoreCheckpointDialog } from './RestoreCheckpointDialog';
import { RestoreUndoBar } from './RestoreUndoBar';
import { StreamErrorCard } from './StreamErrorCard';
import { TurnStopNotice } from './TurnStopNotice';

const NO_MESSAGES: ChatMessage[] = [];

interface MessageListProps {
  setPrompt: (prompt: string) => void;
  onBackgroundClick: () => void;
}

/** Scrollable message stream: welcome cards, history, the live turn and the scroll-to-bottom button. */
export const MessageList: React.FC<MessageListProps> = ({ setPrompt, onBackgroundClick }) => {
  const messages = useChatStore((s) => s.activeSession?.messages ?? NO_MESSAGES);
  const isStreaming = useChatStore((s) => s.isStreaming);
  const streamingToolCount = useChatStore((s) => s.streamingTools.length);
  const streamingDiffCount = useChatStore((s) => s.streamingDiffs.length);
  const approvalCount = useChatStore((s) => s.pendingTerminalApprovals.length);
  const queuedPrompts = useChatStore((s) => s.queuedPrompts);
  const streamError = useChatStore((s) => s.streamError);
  const stopReason = useChatStore((s) => s.stopReason);
  const selectedModeId = useChatStore((s) => s.selectedModeId);
  const sessionId = useChatStore((s) => s.activeSession?.id ?? '');
  const [showScrollBottom, setShowScrollBottom] = useState(false);
  const bottomRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    bottomRef.current?.scrollIntoView?.({ behavior: 'smooth' });
  }, [messages.length, isStreaming, streamingToolCount, streamingDiffCount, approvalCount, streamError, stopReason]);

  // Which user messages have a checkpoint: asked again whenever the session changes or a turn has ended.
  useEffect(() => {
    if (!isStreaming) void useCheckpointStore.getState().load(sessionId);
  }, [sessionId, isStreaming, messages.length]);

  return (
    <div style={{ position: 'relative', flex: 1, display: 'flex', flexDirection: 'column', overflow: 'hidden' }}>
      <div
        className="chat-messages"
        role="presentation"
        onScroll={(e) => {
          const el = e.currentTarget;
          const dist = el.scrollHeight - el.scrollTop - el.clientHeight;
          setShowScrollBottom(dist > 140);
        }}
        onClick={onBackgroundClick}
      >
        <ForkNotice />
        {messages.length === 0 && !isStreaming && <ChatWelcome setPrompt={setPrompt} />}

        {messages.map((msg) =>
          msg.role === 'summary' ? (
            <CompactionDivider key={msg.id} summary={msg} />
          ) : msg.isCompacted ? (
            // Summarised messages stay readable; they are only dimmed to show the model no longer gets them.
            <div
              key={msg.id}
              data-compacted="true"
              style={{ opacity: 0.62 }}
              title="Özetlendi: modele artık bu mesaj değil, özeti gönderiliyor"
            >
              <MessageItem msg={msg} isStreaming={isStreaming} />
            </div>
          ) : (
            <MessageItem key={msg.id} msg={msg} isStreaming={isStreaming} />
          )
        )}

        {/* Live Streaming Turn (with macOS pulse status indicator) */}
        {isStreaming && <LiveTurn />}

        {!isStreaming && streamError && (
          <StreamErrorCard error={streamError} onRetry={() => useChatStore.getState().retryLastTurn()} />
        )}

        {!isStreaming && !streamError && stopReason && messages.length > 0 && (
          <TurnStopNotice
            stopReason={stopReason}
            modeId={selectedModeId}
            onContinue={() => useChatStore.getState().sendMessage('Devam et', [])}
          />
        )}
        <RestoreUndoBar sessionId={sessionId} />

        <WaitingTurnNotice />
        {queuedPrompts.length > 0 && (
          <div className="work-trace-drawer" style={{ borderColor: 'rgba(234, 179, 8, 0.35)' }}>
            <span>
              Sırada bekleyen ({queuedPrompts.length}): {queuedPrompts[0]}
            </span>
          </div>
        )}

        {/* Approvals come last, right above the composer, so they are never hidden above a long answer. */}
        <PendingApprovalsDock />

        <div ref={bottomRef} />
      </div>
      <RestoreCheckpointDialog />
      {showScrollBottom && (
        <button
          className="scroll-bottom-fab"
          onClick={() => bottomRef.current?.scrollIntoView({ behavior: 'smooth' })}
          title="En son mesaja in"
          aria-label="En son mesaja in"
        >
          <ChevronDown size={12} /> En Alta İn
        </button>
      )}
    </div>
  );
};
