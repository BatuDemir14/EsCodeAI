import React, { useState } from 'react';
import { Activity, Check, Copy, FileCode2, History, Layers, Play, RotateCcw, ThumbsDown, ThumbsUp } from 'lucide-react';
import { formatRelativeTime } from '../../../shared/helpers/time';
import type { ChatMessage } from '../../../types/api';
import { ToolResultCards } from '../../codeGraph/components/ToolResultCards';
import { useEditorStore } from '../../editor/store';
import { useCheckpointStore } from '../checkpointStore';
import { ForkAction } from '../fork/ForkAction';
import { approvedPlanPathOf, lastUserMessage } from '../messages';
import { useChatStore } from '../store';
import { type InspectorTab, TurnInspectorDialog } from '../traces/TurnInspectorDialog';
import { DiffCard } from './DiffCard';
import { MessageContentRenderer } from './MessageContent';
import { WorkTraceCollapsible } from './WorkTrace';

/** "Rewind to here": offered on a user message that has a workspace checkpoint, never while a turn runs. */
const RewindAction: React.FC<{ msg: ChatMessage }> = ({ msg }) => {
  const checkpointId = useCheckpointStore((s) => (s.sessionId === msg.sessionId ? s.byMessageId[msg.id] : undefined));
  if (!checkpointId) return null;
  return (
    <button
      className="turn-footer-icon"
      style={{ display: 'inline-flex', alignItems: 'center', gap: 4, width: 'auto', padding: '2px 6px' }}
      title="Dosyaları (ve isterseniz sohbeti) bu mesaj gönderilmeden önceki duruma döndür"
      onClick={() => void useCheckpointStore.getState().openRestore(msg.sessionId, checkpointId)}
    >
      <History size={12} /> Buraya geri dön
    </button>
  );
};

const UserMessage: React.FC<{ msg: ChatMessage; isStreaming: boolean }> = ({ msg, isStreaming }) => (
  <div className="user-bubble-row" style={{ flexDirection: 'column', alignItems: 'flex-end', gap: 2 }}>
    <div className="user-bubble">
      {msg.contextReferences && msg.contextReferences.length > 0 && (
        <div style={{ display: 'flex', gap: 4, flexWrap: 'wrap', marginBottom: 4 }}>
          {msg.contextReferences.map((r) => (
            <span key={r} className="chip" style={{ fontSize: 10 }}>
              @{r}
            </span>
          ))}
        </div>
      )}
      <div style={{ whiteSpace: 'pre-wrap' }}>{msg.content}</div>
    </div>
    {!isStreaming && (
      <div style={{ display: 'flex', gap: 4 }}>
        <RewindAction msg={msg} />
        <ForkAction msg={msg} />
      </div>
    )}
  </div>
);

const AssistantMessage: React.FC<{ msg: ChatMessage; isStreaming: boolean }> = ({ msg, isStreaming }) => {
  const pendingDiffs = useEditorStore((s) => s.pendingDiffs);
  const [copied, setCopied] = useState(false);
  const [inspector, setInspector] = useState<InspectorTab | null>(null);
  const editor = useEditorStore.getState();
  const store = useChatStore.getState();
  const chat = {
    ...store,
    activeSessionMessages: () => useChatStore.getState().activeSession?.messages ?? []
  };
  const openFile = (path: string) => void editor.openFile(path);
  const applyCode = editor.applyCodeBlock;
  const knownFiles = new Set<string>((msg.createdDiffs ?? []).map((d) => d.relativePath.toLowerCase()));
  const approvedPlanPath = approvedPlanPathOf(msg);

  return (
    <div className="assistant-turn">
      {/* "Worked for 15s >" Collapsible Thinking + Tool trace */}
      <WorkTraceCollapsible
        elapsedSec={msg.durationSeconds ?? 6}
        reasoning={msg.reasoningContent}
        tools={msg.toolCalls ?? []}
      />

      {/* Results that are more than text: the code graph card */}
      <ToolResultCards tools={msg.toolCalls ?? []} />

      {/* Clean Markdown Prose + Closed Code Blocks */}
      <MessageContentRenderer
        content={msg.content}
        knownFiles={knownFiles}
        onOpenFile={openFile}
        onApplyCode={applyCode}
      />

      {/* "1 file changed +480 -0 >   [Review]" */}
      {msg.createdDiffs && msg.createdDiffs.length > 0 && (
        <DiffCard
          diffs={msg.createdDiffs}
          pendingDiffs={pendingDiffs}
          onInspectDiff={editor.inspectPendingDiff}
          onOpenFile={openFile}
          onAcceptDiff={editor.acceptDiff}
          onRejectDiff={editor.rejectDiff}
        />
      )}

      {/* Plan Mode Execution Actions: 1-Click Build Plan + Open Plan in Editor */}
      {msg.modeId === 'plan' && !isStreaming && (
        <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
          <button
            className="accept-all-pill"
            style={{ display: 'inline-flex', alignItems: 'center', gap: 6, padding: '6px 13px' }}
            onClick={() => {
              if (approvedPlanPath) {
                chat.buildPlan(approvedPlanPath);
              } else {
                chat.setSelectedModeId('agent');
                chat.sendMessage(
                  'Planı onayladım. Yeniden plan yazmadan doğrudan proje kaynak kod dosyalarını oluşturarak tüm görevleri tamamla.',
                  [],
                  'agent',
                  msg.content
                );
              }
            }}
            title="Tekrar onay sormadan doğrudan Agent modunda kodlamaya başla"
            aria-label="Tekrar onay sormadan doğrudan Agent modunda kodlamaya başla"
          >
            <Play size={12} /> Planı Şimdi Uygula (Build Plan)
          </button>

          {approvedPlanPath && (
            <button
              className="btn"
              style={{ display: 'inline-flex', alignItems: 'center', gap: 5, padding: '5px 11px' }}
              onClick={() => openFile(approvedPlanPath!)}
              title="Plan Markdown dosyasını editörde aç ve incele/düzenle"
              aria-label="Plan Markdown dosyasını editörde aç ve incele/düzenle"
            >
              <FileCode2 size={12} /> Planı Aç ve Oku
            </button>
          )}
        </div>
      )}

      {/* One-click Resume if a turn ever paused on safety ceiling */}
      {msg.modeId !== 'plan' && !isStreaming && msg.content.includes('Maksimum güvenlik tur sınırına ulaşıldı') && (
        <div>
          <button
            className="accept-all-pill"
            style={{ display: 'inline-flex', alignItems: 'center', gap: 5, padding: '5px 12px' }}
            onClick={() =>
              chat.sendMessage(
                'Kaldığın yerden devam et ve eksik kalan tüm dosya ve fazları eksiksiz tamamla.',
                [],
                'agent'
              )
            }
          >
            <Play size={12} /> Kaldığı Yerden Devam Et
          </button>
        </div>
      )}

      {/* Subtle Action Footer: Copy, Retry, Thumbs, Relative Time */}
      <div className="turn-footer-bar">
        <button
          className="turn-footer-icon"
          title="Yanıtı Kopyala"
          aria-label="Yanıtı Kopyala"
          onClick={() => {
            navigator.clipboard.writeText(msg.content);
            setCopied(true);
            setTimeout(() => setCopied(false), 1300);
          }}
        >
          {copied ? <Check size={13} color="#4ade80" /> : <Copy size={13} />}
        </button>
        <button
          className="turn-footer-icon"
          title="Yeniden Çalıştır"
          aria-label="Yeniden Çalıştır"
          onClick={() => {
            const lastUser = lastUserMessage(chat.activeSessionMessages());
            if (lastUser) chat.sendMessage(lastUser.content, []);
          }}
        >
          <RotateCcw size={13} />
        </button>
        <button className="turn-footer-icon" title="Faydalı" aria-label="Faydalı">
          <ThumbsUp size={13} />
        </button>
        <button className="turn-footer-icon" title="Geliştirilmeli" aria-label="Geliştirilmeli">
          <ThumbsDown size={13} />
        </button>
        {!isStreaming && (
          <>
            <button
              className="turn-footer-icon"
              title="Tur izi: model ve araç çağrıları, süreler, tokenlar, kararlar"
              aria-label="Tur izi"
              onClick={() => setInspector('trace')}
            >
              <Activity size={13} />
            </button>
            <button
              className="turn-footer-icon"
              title="Bağlam: bu turda modele gidenlerin dağılımı"
              aria-label="Bağlam"
              onClick={() => setInspector('context')}
            >
              <Layers size={13} />
            </button>
          </>
        )}
        <span style={{ marginLeft: 2 }}>{formatRelativeTime(msg.createdAtUtc)}</span>
      </div>
      {inspector && (
        <TurnInspectorDialog messageId={msg.id} initialTab={inspector} onClose={() => setInspector(null)} />
      )}
    </div>
  );
};

interface MessageItemProps {
  msg: ChatMessage;
  isStreaming: boolean;
}

/** One chat message. Memoised so streaming updates do not re-render the whole history. */
export const MessageItem = React.memo<MessageItemProps>(function MessageItem({ msg, isStreaming }) {
  return msg.role === 'user' ? (
    <UserMessage msg={msg} isStreaming={isStreaming} />
  ) : (
    <AssistantMessage msg={msg} isStreaming={isStreaming} />
  );
});
